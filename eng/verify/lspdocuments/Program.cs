// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/project/overlayfs.go, tsc/internal/project/filechange.go, and
// tsc/internal/project/overlayfs_test.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: standalone verification and Go differential checks for document overlays.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using TypeScriptCS.Collections;
using TypeScriptCS.Core;
using TypeScriptCS.Lsp.Documents;
using TypeScriptCS.Lsp.Protocol;
using TypeScriptCS.TsPath;
using TypeScriptCS.Vfs;
using Position = TypeScriptCS.Lsp.Protocol.Position;
using Range = TypeScriptCS.Lsp.Protocol.Range;
using VfsFileInfo = TypeScriptCS.Vfs.FileInfo;

namespace TypeScriptCS.Verify.LSPDocuments;

internal static class Program
{
    private const string RequiredGoVersion = "go1.27.4";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private static int Main(string[] args)
    {
        try
        {
            string repositoryRoot = FindRepositoryRoot();
            string upstreamInternal = ResolveUpstreamInternal(repositoryRoot, ParseUpstreamArgument(args));
            var checks = new Checks();

            VerifyMetadata(checks);
            VerifySummaryHelpers(checks);
            VerifyUpstreamProcessChanges(checks);
            VerifyIncrementalChanges(checks);
            int differentialFields = VerifyAgainstGo(repositoryRoot, upstreamInternal, checks);

            Console.WriteLine(
                $"Verified {checks.Count} LSP document checks, including {differentialFields} real Go differential fields, with {RequiredGoVersion}.");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static string? ParseUpstreamArgument(string[] args)
    {
        if (args.Length == 0)
        {
            return null;
        }

        if (args.Length == 2 && args[0] == "--upstream")
        {
            return args[1];
        }

        throw new ArgumentException("Usage: LSPDocumentsVerifier [--upstream <internal-directory>]");
    }

    private static string FindRepositoryRoot()
    {
        string[] starts = [Directory.GetCurrentDirectory(), AppContext.BaseDirectory];
        foreach (string start in starts)
        {
            for (DirectoryInfo? directory = new(start); directory is not null; directory = directory.Parent)
            {
                if (File.Exists(Path.Combine(directory.FullName, "TypeScriptCS.slnx")) &&
                    Directory.Exists(Path.Combine(directory.FullName, "eng", "verify", "lspdocuments")))
                {
                    return directory.FullName;
                }
            }
        }

        throw new DirectoryNotFoundException("Could not locate the TypeScriptCS repository root.");
    }

    private static string ResolveUpstreamInternal(string repositoryRoot, string? requested)
    {
        string configured = requested
            ?? Environment.GetEnvironmentVariable("UPSTREAM_TSC_ROOT")
            ?? Path.Combine(repositoryRoot, ".reference", "TypeScript", "tsc", "internal");
        string candidate = Path.GetFullPath(configured);
        if (!File.Exists(Path.Combine(candidate, "project", "overlayfs.go")) &&
            File.Exists(Path.Combine(candidate, "internal", "project", "overlayfs.go")))
        {
            candidate = Path.Combine(candidate, "internal");
        }

        string[] required =
        [
            Path.Combine(candidate, "project", "overlayfs.go"),
            Path.Combine(candidate, "project", "filechange.go"),
            Path.Combine(candidate, "project", "overlayfs_test.go"),
            Path.Combine(candidate, "lsp", "lsproto", "lsp_generated.go"),
        ];
        if (required.Any(path => !File.Exists(path)))
        {
            throw new DirectoryNotFoundException(
                "Upstream internal directory must contain project/overlayfs.go and protocol sources: " + candidate);
        }

        return candidate;
    }

    private static void VerifyMetadata(Checks checks)
    {
        checks.Equal(ScriptKind.TS, DocumentMetadata.LanguageKindToScriptKind("typescript"), "typescript language kind");
        checks.Equal(ScriptKind.TSX, DocumentMetadata.LanguageKindToScriptKind("typescriptreact"), "typescriptreact language kind");
        checks.Equal(ScriptKind.JS, DocumentMetadata.LanguageKindToScriptKind("javascript"), "javascript language kind");
        checks.Equal(ScriptKind.JSX, DocumentMetadata.LanguageKindToScriptKind("javascriptreact"), "javascriptreact language kind");
        checks.Equal(ScriptKind.JSON, DocumentMetadata.LanguageKindToScriptKind("json"), "json language kind");
        checks.Equal(ScriptKind.Unknown, DocumentMetadata.LanguageKindToScriptKind("mts"), "unknown language kind");
        checks.Equal(ScriptKind.TS, DocumentMetadata.GetScriptKindFromFileName(new RootedFilePath("/test1.mts")), "mts extension fallback");
        checks.Equal(ScriptKind.TSX, DocumentMetadata.GetScriptKindFromFileName(new RootedFilePath("/TEST.TSX")), "case-insensitive extension fallback");
        checks.Equal(ScriptKind.JS, DocumentMetadata.GetScriptKindFromFileName(new RootedFilePath("/test.cjs")), "cjs extension");
        checks.Equal(ScriptKind.Unknown, DocumentMetadata.GetScriptKindFromFileName(new RootedFilePath("/script")), "extensionless unknown");
    }

    private static void VerifySummaryHelpers(Checks checks)
    {
        var summary = new FileChangeSummary
        {
            IncludesWatchChangeOutsideNodeModules = true,
        };
        var changed = new RootedFilePath("/changed.ts");
        var created = new RootedFilePath("/created.ts");
        var deleted = new RootedFilePath("/deleted.ts");
        var diskChanged = new RootedFilePath("/disk.ts");
        summary.Changed.Add(changed);
        summary.Created.Add(created);
        summary.Deleted.Add(deleted);
        summary.DiskChanged.Add(diskChanged);
        summary.Closed.Add(changed);
        summary.Opened = created;
        summary.Reopened = deleted;

        FileChangeSummary clone = summary.Clone();
        checks.Equal(summary.Opened, clone.Opened, "summary clone opened");
        checks.Equal(summary.Reopened, clone.Reopened, "summary clone reopened");
        checks.True(SetEquals(summary.Closed, clone.Closed), "summary clone closed");
        checks.True(SetEquals(summary.Changed, clone.Changed), "summary clone changed");
        checks.True(SetEquals(summary.Created, clone.Created), "summary clone created");
        checks.True(SetEquals(summary.Deleted, clone.Deleted), "summary clone deleted");
        checks.True(SetEquals(summary.DiskChanged, clone.DiskChanged), "summary clone disk changed");
        clone.Changed.Add(new RootedFilePath("/clone-only.ts"));
        checks.True(!summary.Changed.Has(new RootedFilePath("/clone-only.ts")), "summary clone sets are independent");
        checks.True(!summary.IsEmpty(), "summary with sets is not empty");

        var destination = new FileChangeSummary();
        destination.Merge(summary);
        checks.True(destination.Changed.Has(changed), "summary merge changed");
        checks.True(destination.Created.Has(created), "summary merge created");
        checks.True(destination.Deleted.Has(deleted), "summary merge deleted");
        checks.True(destination.DiskChanged.Has(diskChanged), "summary merge disk changed");
        checks.Equal(default, destination.Opened, "summary merge omits opened");
        checks.Equal(default, destination.Reopened, "summary merge omits reopened");
        checks.Equal(0, destination.Closed.Len(), "summary merge omits closed");
        checks.True(destination.IncludesWatchChangeOutsideNodeModules, "summary merge watch flag");

        var invalidate = new FileChangeSummary { InvalidateAll = true };
        checks.True(!invalidate.IsEmpty(), "invalidate-all summary is not empty");
        checks.True(invalidate.HasExcessiveWatchEvents(), "invalidate-all exceeds watch threshold");
        checks.True(invalidate.HasExcessiveNonCreateWatchEvents(), "invalidate-all exceeds non-create threshold");

        var manyWatch = new FileChangeSummary();
        for (int i = 0; i < 1001; i++)
        {
            manyWatch.Created.Add(new RootedFilePath($"/c{i}.ts"));
        }

        checks.True(manyWatch.HasExcessiveWatchEvents(), "1001 creates are excessive watch events");
        checks.True(!manyWatch.HasExcessiveNonCreateWatchEvents(), "creates do not count as non-create events");
        var manyChanges = new FileChangeSummary();
        for (int i = 0; i < 1001; i++)
        {
            manyChanges.Changed.Add(new RootedFilePath($"/m{i}.ts"));
        }

        checks.True(manyChanges.HasExcessiveWatchEvents(), "1001 changes exceed watch threshold");
        checks.True(manyChanges.HasExcessiveNonCreateWatchEvents(), "1001 changes exceed non-create threshold");
    }

    private static bool SetEquals(Set<RootedFilePath> expected, Set<RootedFilePath> actual)
    {
        HashSet<RootedFilePath>? expectedKeys = expected.Keys();
        HashSet<RootedFilePath>? actualKeys = actual.Keys();
        if (expectedKeys is null || actualKeys is null)
        {
            return expectedKeys is null && actualKeys is null;
        }

        return expectedKeys.SetEquals(actualKeys);
    }

    private static void VerifyUpstreamProcessChanges(Checks checks)
    {
        const string test1 = "/test1.ts";
        const string test2 = "/test2.ts";

        (DocumentOverlayStore Store, MemoryFS FileSystem) NewFixture()
        {
            var fileSystem = new MemoryFS(
                new Dictionary<string, string>
                {
                    [test1] = "// existing content",
                    [test2] = "// existing content",
                    ["/script"] = "// extensionless content",
                },
                caseSensitive: false);
            return (new DocumentOverlayStore(fileSystem, PositionEncodingKind.UTF16), fileSystem);
        }

        {
            var (store, _) = NewFixture();
            checks.Throws<InvalidOperationException>(
                () => store.ProcessChanges(
                [
                    Open(test1, 1, "const x = 1;"),
                    Open(test2, 1, "const y = 2;"),
                ]),
                "multiple opens should throw");
        }

        {
            var (store, _) = NewFixture();
            FileChangeSummary result = store.ProcessChanges(
            [
                new FileChange { Kind = FileChangeKind.WatchCreate, FileName = new RootedFilePath(test1) },
                new FileChange { Kind = FileChangeKind.WatchDelete, FileName = new RootedFilePath(test1) },
            ]);
            checks.True(result.IsEmpty(), "watch create then delete cancels");
        }

        {
            var (store, _) = NewFixture();
            var uri = new RootedFilePath(test1);
            FileChangeSummary result = store.ProcessChanges(
            [
                new FileChange { Kind = FileChangeKind.WatchDelete, FileName = uri },
                new FileChange { Kind = FileChangeKind.WatchCreate, FileName = uri },
            ]);
            checks.Equal(0, result.Created.Len(), "delete then create is not created");
            checks.Equal(0, result.Deleted.Len(), "delete then create is not deleted");
            checks.True(result.Changed.Has(uri), "delete then create becomes changed");
        }

        {
            var (store, _) = NewFixture();
            var uri = new RootedFilePath(test1);
            FileChangeSummary result = store.ProcessChanges(
            [
                new FileChange { Kind = FileChangeKind.WatchChange, FileName = uri },
                new FileChange { Kind = FileChangeKind.WatchChange, FileName = uri },
                new FileChange { Kind = FileChangeKind.WatchChange, FileName = uri },
            ]);
            checks.Equal(1, result.Changed.Len(), "watch changes deduplicated");
            checks.True(result.DiskChanged.Has(uri), "watch changes record disk change");
        }

        {
            var (store, fileSystem) = NewFixture();
            var uri = new RootedFilePath(test1);
            store.ProcessChanges([Open(test1, 1, "const x = 1;")]);
            fileSystem.WriteFile(uri, "const x = 1;");
            FileChangeSummary result = store.ProcessChanges(
                [new FileChange { Kind = FileChangeKind.Save, FileName = uri }]);
            checks.Equal(0, result.Changed.Len(), "save does not report changed overlay");
            checks.True(result.DiskChanged.Has(uri), "save records disk change");
            checks.True(!result.IsEmpty(), "save summary is not empty");
            FileHandle? handle = store.GetFile(uri);
            checks.True(handle is not null && handle.MatchesDiskText, "save marks overlay matching disk");
        }

        {
            var (store, fileSystem) = NewFixture();
            var uri = new RootedFilePath(test1);
            store.ProcessChanges([Open(test1, 1, "const x = 1;")]);
            fileSystem.WriteFile(uri, "const x = 1;");
            FileChangeSummary result = store.ProcessChanges(
            [
                new FileChange { Kind = FileChangeKind.Save, FileName = uri },
                Change(test1, 2, Whole("const x = 2;")),
            ]);
            checks.True(result.DiskChanged.Has(uri), "save followed by edit records disk change");
            FileHandle? handle = store.GetFile(uri);
            checks.Equal("const x = 2;", handle?.Content, "save followed by edit content");
            checks.Equal(2, handle?.Version, "save followed by edit version");
            checks.True(handle is not null && !handle.MatchesDiskText, "edit invalidates disk match");
        }

        foreach ((string name, FileChangeKind diskChange, FileChangeKind transition) in new[]
        {
            ("watch then open", FileChangeKind.WatchChange, FileChangeKind.Open),
            ("save then reopen", FileChangeKind.Save, FileChangeKind.Open),
            ("save then close", FileChangeKind.Save, FileChangeKind.Close),
        })
        {
            var (store, fileSystem) = NewFixture();
            var uri = new RootedFilePath(test1);
            const string savedContent = "const x = 1;";
            if (diskChange == FileChangeKind.Save)
            {
                store.ProcessChanges([Open(test1, 1, savedContent)]);
            }

            fileSystem.WriteFile(uri, savedContent);
            var transitionChange = new FileChange
            {
                Kind = transition,
                FileName = uri,
                Version = 2,
                Content = savedContent,
                LanguageKind = "typescript",
            };
            FileChangeSummary result = store.ProcessChanges(
            [
                new FileChange { Kind = diskChange, FileName = uri },
                transitionChange,
            ]);
            checks.True(result.DiskChanged.Has(uri), name + " records disk change");
            checks.Equal(0, result.Changed.Len(), name + " does not report changed overlay");
        }

        {
            var (store, _) = NewFixture();
            var uri = new RootedFilePath("/test1.mts");
            store.ProcessChanges([Open("/test1.mts", 1, "export const x = 1;", "mts")]);
            checks.Equal(ScriptKind.TS, store.GetFile(uri)?.Kind, "unknown language falls back to extension");
        }

        {
            var (store, _) = NewFixture();
            var uri = new RootedFilePath("/script");
            store.ProcessChanges([Open("/script", 1, "const x = 1;", "plaintext")]);
            checks.Equal(ScriptKind.Unknown, store.GetFile(uri)?.Kind, "extensionless overlay preserves unknown kind");
        }

        {
            var (store, _) = NewFixture();
            FileHandle? diskFile = store.GetFile(new RootedFilePath("/script"));
            checks.True(diskFile is not null, "host file is accessible through GetFile");
            checks.Equal(ScriptKind.Unknown, diskFile?.Kind, "extensionless disk file preserves unknown kind");
            checks.Equal(0, diskFile?.Version, "cached file version is zero");
            checks.True(diskFile is not null && diskFile.MatchesDiskText && !diskFile.IsOverlay, "cached file state");
        }

        {
            var (store, fileSystem) = NewFixture();
            var uri = new RootedFilePath(test1);
            store.ProcessChanges([Open(test1, 1, "const x = 1;")]);
            checks.True(store.GetFile(uri) is { MatchesDiskText: false }, "open overlay starts unmatched");
            fileSystem.WriteFile(uri, "const x = 1;");
            store.ProcessChanges([new FileChange { Kind = FileChangeKind.Save, FileName = uri }]);
            checks.True(store.GetFile(uri) is { MatchesDiskText: true }, "save restores match");
            fileSystem.WriteFile(uri, "const x = 2;");
            FileChangeSummary result = store.ProcessChanges(
                [new FileChange { Kind = FileChangeKind.WatchChange, FileName = uri }]);
            checks.Equal(0, result.Changed.Len(), "watch change on overlay is not a visible change");
            checks.True(result.DiskChanged.Has(uri), "watch change records disk change");
            checks.True(store.GetFile(uri) is { MatchesDiskText: false }, "watch change invalidates disk match");
        }

        foreach (bool saveFirst in new[] { true, false })
        {
            var (store, fileSystem) = NewFixture();
            var uri = new RootedFilePath(test1);
            const string overlayContent = "const value = 'overlay';";
            store.ProcessChanges([Open(test1, 1, overlayContent)]);
            fileSystem.WriteFile(uri, "const value = 'disk';");
            FileChange[] events = saveFirst
                ?
                [
                    new FileChange { Kind = FileChangeKind.Save, FileName = uri },
                    new FileChange { Kind = FileChangeKind.WatchCreate, FileName = uri },
                ]
                :
                [
                    new FileChange { Kind = FileChangeKind.WatchCreate, FileName = uri },
                    new FileChange { Kind = FileChangeKind.Save, FileName = uri },
                ];
            store.ProcessChanges(events);
            FileHandle? handle = store.GetFile(uri);
            checks.True(handle is not null && !handle.MatchesDiskText, "save/watch order keeps mismatch");
            checks.Equal(overlayContent, handle?.Content, "save/watch order preserves overlay content");
        }

        {
            var (store, _) = NewFixture();
            FileChangeSummary result = store.ProcessChanges(
                [new FileChange { Kind = FileChangeKind.Save, FileName = new RootedFilePath(test1) }]);
            checks.True(result.Changed.Has(new RootedFilePath(test1)), "save without overlay is disk change");
        }

        {
            var (store, _) = NewFixture();
            var uri = new RootedFilePath(test1);
            store.ProcessChanges([Open(test1, 1, "const x = 1;")]);
            store.ProcessChanges([new FileChange { Kind = FileChangeKind.Close, FileName = uri }]);
            checks.True(
                store.ProcessChanges([new FileChange { Kind = FileChangeKind.Close, FileName = uri }]).IsEmpty(),
                "duplicate close is empty");
            checks.True(
                store.ProcessChanges([Change(test1, 2, Whole("const x = 1;"))]).IsEmpty(),
                "change after close is ignored");
        }

        {
            var (store, _) = NewFixture();
            var uri = new RootedFilePath(test1);
            store.ProcessChanges([Open(test1, 1, "const x = 1;")]);
            FileChangeSummary result = store.ProcessChanges(
            [
                new FileChange { Kind = FileChangeKind.Close, FileName = uri },
                Open(test1, 0, "const x = 2;"),
            ]);
            checks.Equal(default, result.Opened, "close then open is not newly opened");
            checks.True(result.Changed.Has(uri), "close then open marks changed");
            checks.Equal("const x = 2;", store.GetFile(uri)?.Content, "close then open new content");
            checks.Equal(0, store.GetFile(uri)?.Version, "close then open new version");
        }
    }

    private static void VerifyIncrementalChanges(Checks checks)
    {
        const string uriText = "/test.ts";
        string initial = "const α = '😀';\r\nconst β = 2;";
        var fileSystem = new MemoryFS(new Dictionary<string, string>(), caseSensitive: false);
        var store = new DocumentOverlayStore(fileSystem, PositionEncodingKind.UTF16);
        store.ProcessChanges([Open(uriText, 1, initial)]);
        FileHandle before = store.GetFile(new RootedFilePath(uriText))!;
        checks.True(ReferenceEquals(before.LSPLineMap(), before.LSPLineMap()), "line map cached by identity");

        string current = initial;
        var sequential = new List<TextDocumentContentChangePartialOrWholeDocument>();
        (Position start, Position end) = FindUtf16Range(current, "α");
        sequential.Add(Partial(start, end, "alpha"));
        current = ReplaceFirst(current, "α", "alpha");
        (start, end) = FindUtf16Range(current, "😀");
        sequential.Add(Partial(start, end, "🚀"));
        current = ReplaceFirst(current, "😀", "🚀");
        (start, end) = FindUtf16Range(current, "β");
        sequential.Add(Partial(start, end, "beta"));
        current = ReplaceFirst(current, "β", "beta");

        FileChangeSummary changed = store.ProcessChanges(
            [Change(uriText, 2, sequential.ToArray())]);
        FileHandle after = store.GetFile(new RootedFilePath(uriText))!;
        checks.True(changed.Changed.Has(new RootedFilePath(uriText)), "sequential edit reports changed");
        checks.Equal(current, after.Content, "sequential UTF-16 edits use updated document");
        checks.Equal(2, after.Version, "sequential edit version");
        checks.True(!after.MatchesDiskText, "sequential edit invalidates disk match");
        checks.True(!ReferenceEquals(before, after), "content edit creates new overlay identity");
        checks.True(!ReferenceEquals(before.LSPLineMap(), after.LSPLineMap()), "content edit creates new line map");

        FileChangeSummary empty = store.ProcessChanges(
            [new FileChange { Kind = FileChangeKind.Change, FileName = new RootedFilePath(uriText), Version = 99, Changes = [] }]);
        checks.True(empty.Changed.Has(new RootedFilePath(uriText)), "empty change event still reports changed");
        checks.Equal(2, store.GetFile(new RootedFilePath(uriText))?.Version, "empty change event leaves version");
        checks.True(ReferenceEquals(after, store.GetFile(new RootedFilePath(uriText))), "empty change event preserves overlay");

        fileSystem.WriteFile(new RootedFilePath(uriText), current);
        store.ProcessChanges([new FileChange { Kind = FileChangeKind.Save, FileName = new RootedFilePath(uriText) }]);
        FileHandle saved = store.GetFile(new RootedFilePath(uriText))!;
        checks.True(saved.MatchesDiskText, "save matches disk before invalid-union check");
        var invalidUnion = new TextDocumentContentChangePartialOrWholeDocument();
        store.ProcessChanges([Change(uriText, 7, invalidUnion)]);
        FileHandle invalidUpdated = store.GetFile(new RootedFilePath(uriText))!;
        checks.True(ReferenceEquals(saved, invalidUpdated), "empty union preserves identity");
        checks.Equal(7, invalidUpdated.Version, "empty union still updates version");
        checks.True(!invalidUpdated.MatchesDiskText, "empty union invalidates disk match");

        store.ProcessChanges([Change(uriText, -5, Whole("const z = 3;"))]);
        checks.Equal("const z = 3;", store.GetFile(new RootedFilePath(uriText))?.Content, "negative version whole replacement");
        checks.Equal(-5, store.GetFile(new RootedFilePath(uriText))?.Version, "negative version preserved");

        FileChangeSummary closed = store.ProcessChanges(
            [new FileChange { Kind = FileChangeKind.Close, FileName = new RootedFilePath(uriText) }]);
        checks.True(closed.Closed.Has(new RootedFilePath(uriText)), "close invalidates overlay");
        checks.Equal(0, store.Overlays().Count, "overlay removed after close");
        checks.True(store.GetFile(new RootedFilePath(uriText)) is { IsOverlay: false }, "host file visible after close");

        string utf8Original = "const α = '😀';\r\nconst β = 2;";
        var utf8Store = new DocumentOverlayStore(
            new MemoryFS(new Dictionary<string, string>(), caseSensitive: false),
            PositionEncodingKind.UTF8);
        utf8Store.ProcessChanges([Open(uriText, 1, utf8Original)]);
        string utf8Current = utf8Original;
        var utf8Changes = new List<TextDocumentContentChangePartialOrWholeDocument>();
        (start, end) = FindUtf8Range(utf8Current, "α");
        utf8Changes.Add(Partial(start, end, "alpha"));
        utf8Current = ReplaceFirst(utf8Current, "α", "alpha");
        (start, end) = FindUtf8Range(utf8Current, "😀");
        utf8Changes.Add(Partial(start, end, "🚀"));
        utf8Current = ReplaceFirst(utf8Current, "😀", "🚀");
        (start, end) = FindUtf8Range(utf8Current, "\r\n");
        utf8Changes.Add(Partial(start, end, "\n"));
        utf8Current = ReplaceFirst(utf8Current, "\r\n", "\n");
        (start, end) = FindUtf8Range(utf8Current, "β");
        utf8Changes.Add(Partial(start, end, "beta"));
        utf8Current = ReplaceFirst(utf8Current, "β", "beta");
        utf8Store.ProcessChanges([Change(uriText, 2, utf8Changes.ToArray())]);
        checks.Equal(utf8Current, utf8Store.GetFile(new RootedFilePath(uriText))?.Content, "sequential UTF-8 CRLF changes");
        checks.Equal(2, utf8Store.GetFile(new RootedFilePath(uriText))?.Version, "UTF-8 change version");

        var caseStore = new DocumentOverlayStore(
            new MemoryFS(new Dictionary<string, string>(), caseSensitive: false),
            PositionEncodingKind.UTF16);
        caseStore.ProcessChanges([Open("/Case.ts", 1, "abc")]);
        FileChangeSummary caseSummary = caseStore.ProcessChanges(
            [Change("/case.ts", 2, Whole("aZc"))]);
        checks.True(caseSummary.Changed.Has(new RootedFilePath("/case.ts")), "summary keeps event path spelling");
        FileHandle? caseHandle = caseStore.GetFile(new RootedFilePath("/Case.ts"));
        checks.Equal("/Case.ts", caseHandle?.FileName.AsString(), "overlay keeps original path spelling");
        checks.Equal("aZc", caseHandle?.Content, "case-insensitive change reaches overlay");
        checks.Throws<InvalidOperationException>(
            () => caseStore.ProcessChanges(
            [
                new FileChange { Kind = FileChangeKind.Close, FileName = new RootedFilePath("/Case.ts") },
                Change("/Case.ts", 3, Whole("bad")),
            ]),
            "change after close event throws");
        checks.Throws<InvalidOperationException>(
            () => caseStore.ProcessChanges(
            [
                Open("/Case.ts", 4, "same"),
                new FileChange { Kind = FileChangeKind.Save, FileName = new RootedFilePath("/Case.ts") },
            ]),
            "event after open throws");
    }

    private static int VerifyAgainstGo(string repositoryRoot, string upstreamInternal, Checks checks)
    {
        ScenarioInput[] scenarios = BuildScenarios();
        ScenarioOutput[] local = scenarios.Select(BuildScenario).ToArray();
        OracleEnvelope oracle = RunOracle(repositoryRoot, upstreamInternal, scenarios);
        if (!oracle.GoVersion.StartsWith(RequiredGoVersion, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Go oracle ran with {oracle.GoVersion}; expected {RequiredGoVersion}.");
        }

        if (oracle.Results.Length != local.Length)
        {
            throw new InvalidOperationException(
                $"Go oracle returned {oracle.Results.Length} scenarios for {local.Length} requests.");
        }

        int fields = 0;
        for (int i = 0; i < local.Length; i++)
        {
            if (local[i].Batches.Length != oracle.Results[i].Batches.Length)
            {
                throw new InvalidOperationException($"Batch count mismatch for scenario '{scenarios[i].Name}'.");
            }

            for (int batchIndex = 0; batchIndex < local[i].Batches.Length; batchIndex++)
            {
                BatchOutput localBatch = local[i].Batches[batchIndex];
                BatchOutput oracleBatch = oracle.Results[i].Batches[batchIndex];
                string localJson = JsonSerializer.Serialize(localBatch, JsonOptions);
                string oracleJson = JsonSerializer.Serialize(oracleBatch, JsonOptions);
                if (!JsonNode.DeepEquals(JsonNode.Parse(localJson), JsonNode.Parse(oracleJson)))
                {
                    throw new InvalidOperationException(
                        $"Go differential mismatch for '{scenarios[i].Name}' batch {batchIndex}.{Environment.NewLine}" +
                        $"C#: {Truncate(localJson)}{Environment.NewLine}Go: {Truncate(oracleJson)}");
                }

                fields += 12 + localBatch.Overlays.Length * 7 + localBatch.Files.Length * 8;
            }
        }

        checks.Add(fields);
        return fields;
    }

    private static ScenarioOutput BuildScenario(ScenarioInput scenario)
    {
        var fileSystem = new MemoryFS(scenario.InitialDisk, scenario.CaseSensitivity == "sensitive");
        var store = new DocumentOverlayStore(fileSystem, new PositionEncodingKind(scenario.PositionEncoding));
        var result = new ScenarioOutput { Name = scenario.Name, Batches = new BatchOutput[scenario.Batches.Length] };
        for (int batchIndex = 0; batchIndex < scenario.Batches.Length; batchIndex++)
        {
            BatchInput batch = scenario.Batches[batchIndex];
            if (batch.DiskWrites is not null)
            {
                foreach ((string path, string content) in batch.DiskWrites)
                {
                    fileSystem.WriteFile(new RootedFilePath(path), content);
                }
            }

            try
            {
                FileChangeSummary summary = store.ProcessChanges(ToFileChanges(batch.Changes));
                result.Batches[batchIndex] = SnapshotBatch(store, batch.Inspect, panicked: false, summary);
            }
            catch (Exception)
            {
                result.Batches[batchIndex] = SnapshotBatch(store, batch.Inspect, panicked: true, new FileChangeSummary());
            }
        }

        return result;
    }

    private static BatchOutput SnapshotBatch(
        DocumentOverlayStore store,
        string[] inspect,
        bool panicked,
        FileChangeSummary summary)
    {
        var output = new BatchOutput
        {
            Panicked = panicked,
            Summary = new SummaryOutput
            {
                Opened = PathOrDefault(summary.Opened),
                Reopened = PathOrDefault(summary.Reopened),
                Closed = SortedPaths(summary.Closed),
                Changed = SortedPaths(summary.Changed),
                Created = SortedPaths(summary.Created),
                Deleted = SortedPaths(summary.Deleted),
                DiskChanged = SortedPaths(summary.DiskChanged),
                IncludesWatchChangeOutsideNodeModules = summary.IncludesWatchChangeOutsideNodeModules,
                InvalidateAll = summary.InvalidateAll,
                IsEmpty = summary.IsEmpty(),
            },
            Overlays = store.Overlays().Values
                .OrderBy(static overlay => overlay.FileName.AsString(), StringComparer.Ordinal)
                .Select(static overlay => new OverlayOutput
                {
                    FileName = overlay.FileName.AsString(),
                    Content = overlay.Content,
                    Version = overlay.Version,
                    Kind = (int)overlay.Kind,
                    MatchesDiskText = overlay.MatchesDiskText,
                    IsOverlay = overlay.IsOverlay,
                    LineStarts = overlay.LSPLineMap().LineStarts.Select(static start => start.Value).ToArray(),
                }).ToArray(),
            Files = inspect.Select(path =>
            {
                FileHandle? handle = store.GetFile(new RootedFilePath(path));
                if (handle is null)
                {
                    return new FileOutput { Exists = false };
                }

                return new FileOutput
                {
                    Exists = true,
                    FileName = handle.FileName.AsString(),
                    Content = handle.Content,
                    Version = handle.Version,
                    Kind = (int)handle.Kind,
                    MatchesDiskText = handle.MatchesDiskText,
                    IsOverlay = handle.IsOverlay,
                    LineStarts = handle.LSPLineMap().LineStarts.Select(static start => start.Value).ToArray(),
                };
            }).ToArray(),
        };
        return output;
    }

    private static List<FileChange>? ToFileChanges(FileChangeInput[]? inputs)
    {
        if (inputs is null)
        {
            return null;
        }

        return inputs.Select(input => new FileChange
        {
            Kind = (FileChangeKind)input.Kind,
            FileName = new RootedFilePath(input.FileName),
            Version = input.Version,
            Content = input.Content,
            LanguageKind = input.LanguageKind,
            Changes = input.Changes?.Select(ToContentChange).ToArray(),
        }).ToList();
    }

    private static TextDocumentContentChangePartialOrWholeDocument ToContentChange(ContentChangeInput input)
    {
        return input.Kind switch
        {
            "partial" => new TextDocumentContentChangePartialOrWholeDocument
            {
                Partial = new TextDocumentContentChangePartial
                {
                    Range = ToRange(input.Range),
                    RangeLength = input.RangeLength,
                    Text = input.Text,
                },
            },
            "whole" => new TextDocumentContentChangePartialOrWholeDocument
            {
                WholeDocument = new TextDocumentContentChangeWholeDocument { Text = input.WholeText },
            },
            "both" => new TextDocumentContentChangePartialOrWholeDocument
            {
                Partial = new TextDocumentContentChangePartial
                {
                    Range = ToRange(input.Range),
                    RangeLength = input.RangeLength,
                    Text = input.Text,
                },
                WholeDocument = new TextDocumentContentChangeWholeDocument { Text = input.WholeText },
            },
            _ => new TextDocumentContentChangePartialOrWholeDocument(),
        };
    }

    private static ScenarioInput[] BuildScenarios()
    {
        const string test1 = "/test1.ts";
        const string test2 = "/test2.ts";
        var scenarios = new List<ScenarioInput>();

        scenarios.Add(new ScenarioInput
        {
            Name = "upstream-lifecycle",
            InitialDisk = new Dictionary<string, string>
            {
                [test1] = "// existing content",
                [test2] = "// existing content",
                ["/script"] = "// extensionless content",
            },
            Batches =
            [
                Batch(Open(test1, 1, "const x = 1;")),
                BatchWithWrites(
                    new Dictionary<string, string> { [test1] = "const x = 1;" },
                    Save(test1)),
                Batch(
                    Save(test1),
                    Change(test1, 2, Whole("const x = 2;"))),
                BatchWithWrites(
                    new Dictionary<string, string> { [test1] = "const x = 2;" },
                    Watch(test1, FileChangeKind.WatchChange)),
                BatchWithInspect(
                    [test1, "/script"],
                    new FileChange { Kind = FileChangeKind.Close, FileName = new RootedFilePath(test1) }),
            ],
        });

        scenarios.Add(new ScenarioInput
        {
            Name = "watch-cancellation",
            InitialDisk = new Dictionary<string, string> { [test1] = "// existing content" },
            Batches =
            [
                Batch(Watch(test1, FileChangeKind.WatchCreate), Watch(test1, FileChangeKind.WatchDelete)),
                Batch(Watch(test1, FileChangeKind.WatchDelete), Watch(test1, FileChangeKind.WatchCreate)),
                Batch(
                    Watch(test1, FileChangeKind.WatchChange),
                    Watch(test1, FileChangeKind.WatchChange),
                    Watch(test1, FileChangeKind.WatchChange)),
                Batch(new FileChange { Kind = FileChangeKind.Save, FileName = new RootedFilePath(test1) }),
            ],
        });

        scenarios.Add(new ScenarioInput
        {
            Name = "reopen-and-save",
            InitialDisk = new Dictionary<string, string> { [test1] = "const x = 1;" },
            Batches =
            [
                Batch(Open(test1, 1, "const x = 1;")),
                BatchWithWrites(
                    new Dictionary<string, string> { [test1] = "const x = 1;" },
                    Save(test1),
                    Open(test1, 2, "const x = 1;")),
                BatchWithWrites(
                    new Dictionary<string, string> { [test1] = "const x = 2;" },
                    Save(test1),
                    Open(test1, 3, "const x = 2;")),
                BatchWithWritesAndInspect(
                    new Dictionary<string, string> { [test1] = "const x = 3;" },
                    [test1],
                    Save(test1),
                    new FileChange { Kind = FileChangeKind.Close, FileName = new RootedFilePath(test1) }),
                Batch(new FileChange { Kind = FileChangeKind.Save, FileName = new RootedFilePath(test2) }),
            ],
        });

        scenarios.Add(new ScenarioInput
        {
            Name = "language-kinds",
            Batches =
            [
                Batch(Open("/test1.mts", 1, "export const x = 1;", "mts")),
                Batch(Open("/test2.mts", 1, "export const x = 1;", "typescriptreact")),
                Batch(Open("/script", 1, "const x = 1;", "plaintext")),
                Inspect("/test1.mts", "/test2.mts", "/script"),
            ],
        });

        scenarios.Add(new ScenarioInput
        {
            Name = "close-reopen-and-panic",
            InitialDisk = new Dictionary<string, string> { [test1] = "disk" },
            Batches =
            [
                Batch(Open(test1, 1, "one")),
                Batch(
                    new FileChange { Kind = FileChangeKind.Close, FileName = new RootedFilePath(test1) },
                    Open(test1, 0, "two")),
                Batch(Open(test1, 3, "two"), Open(test2, 1, "other")),
                Batch(
                    new FileChange { Kind = FileChangeKind.Close, FileName = new RootedFilePath(test1) },
                    Change(test1, 4, Whole("bad"))),
                Batch(
                    Open("/new.ts", 1, "new"),
                    new FileChange { Kind = FileChangeKind.Save, FileName = new RootedFilePath("/new.ts") }),
            ],
        });

        scenarios.Add(BuildUtf16SequentialScenario());
        scenarios.Add(BuildUtf8SequentialScenario());
        scenarios.Add(BuildFullReplacementScenario());
        scenarios.Add(BuildVersionInvalidationScenario());
        scenarios.Add(BuildSurrogateScenario(useUtf8: false));
        scenarios.Add(BuildSurrogateScenario(useUtf8: true));
        scenarios.Add(BuildCrlfScenario());
        scenarios.Add(BuildCaseSensitivityScenario(caseSensitive: false));
        scenarios.Add(BuildCaseSensitivityScenario(caseSensitive: true));
        scenarios.Add(BuildMultiFileScenario());
        scenarios.Add(new ScenarioInput
        {
            Name = "range-length-and-inverted",
            Batches =
            [
                Batch(Open("/test.ts", 1, "abc")),
                Batch(Change("/test.ts", 2,
                    Partial(new Position(0, 2), new Position(0, 1), "X", rangeLength: 999))),
                Inspect("/test.ts"),
            ],
        });

        return scenarios.ToArray();
    }

    private static ScenarioInput BuildUtf16SequentialScenario()
    {
        const string path = "/test.ts";
        string initial = "const α = '😀';\r\nconst β = 2;";
        string current = initial;
        var changes = new List<ContentChangeInput>();
        (Position start, Position end) = FindUtf16Range(current, "α");
        changes.Add(PartialInput(start, end, "alpha"));
        current = ReplaceFirst(current, "α", "alpha");
        (start, end) = FindUtf16Range(current, "😀");
        changes.Add(PartialInput(start, end, "🚀"));
        current = ReplaceFirst(current, "😀", "🚀");
        (start, end) = FindUtf16Range(current, "β");
        changes.Add(PartialInput(start, end, "beta"));
        current = ReplaceFirst(current, "β", "beta");

        return new ScenarioInput
        {
            Name = "utf16-sequential",
            PositionEncoding = "utf-16",
            Batches =
            [
                Batch(Open(path, 1, initial)),
                Batch(Change(path, 2, changes.ToArray())),
                Inspect(path),
            ],
        };
    }

    private static ScenarioInput BuildUtf8SequentialScenario()
    {
        const string path = "/test.ts";
        string initial = "const α = '😀';\r\nconst β = 2;";
        string current = initial;
        var changes = new List<ContentChangeInput>();
        (Position start, Position end) = FindUtf8Range(current, "α");
        changes.Add(PartialInput(start, end, "alpha"));
        current = ReplaceFirst(current, "α", "alpha");
        (start, end) = FindUtf8Range(current, "😀");
        changes.Add(PartialInput(start, end, "🚀"));
        current = ReplaceFirst(current, "😀", "🚀");
        (start, end) = FindUtf8Range(current, "\r\n");
        changes.Add(PartialInput(start, end, "\n"));
        current = ReplaceFirst(current, "\r\n", "\n");
        (start, end) = FindUtf8Range(current, "β");
        changes.Add(PartialInput(start, end, "beta"));
        current = ReplaceFirst(current, "β", "beta");
        (start, end) = FindUtf8Range(current, "const ");
        changes.Add(PartialInput(start, end, "let "));

        return new ScenarioInput
        {
            Name = "utf8-sequential",
            PositionEncoding = "utf-8",
            Batches =
            [
                Batch(Open(path, 1, initial)),
                Batch(Change(path, 2, changes.ToArray())),
                Inspect(path),
            ],
        };
    }

    private static ScenarioInput BuildFullReplacementScenario()
    {
        const string path = "/test.ts";
        const string initial = "const α = '😀';\r\nconst β = 2;";
        var firstChanges = new List<ContentChangeInput>
        {
            PartialInput(FindUtf16Range(initial, "α"), "alpha"),
        };
        string current = ReplaceFirst(initial, "α", "alpha");
        firstChanges.Add(PartialInput(FindUtf16Range(current, "😀"), "🚀"));
        current = ReplaceFirst(current, "😀", "🚀");
        firstChanges.Add(PartialInput(FindUtf16Range(current, "β"), "beta"));
        current = ReplaceFirst(current, "β", "beta");

        var secondChanges = new List<ContentChangeInput>
        {
            PartialInput(new Position(0, 0), new Position(1, 0), "let x = 1;\r\n"),
        };
        current = "let x = 1;\r\nconst beta = 2;";
        secondChanges.Add(PartialInput(FindUtf16Range(current, "beta"), "b"));
        current = ReplaceFirst(current, "beta", "b");
        secondChanges.Add(WholeInput("let y = 2;\n"));
        secondChanges.Add(PartialInput(new Position(0, 0), new Position(0, 0), "// head\r\n"));

        return new ScenarioInput
        {
            Name = "full-replacement-order",
            PositionEncoding = "utf-16",
            Batches =
            [
                Batch(Open(path, 1, initial)),
                Batch(Change(path, 2, firstChanges.ToArray())),
                Batch(Change(path, 3, secondChanges.ToArray())),
                Batch(new FileChange { Kind = FileChangeKind.Change, FileName = new RootedFilePath(path), Version = 99, Changes = [] }),
                Inspect(path),
            ],
        };
    }

    private static ScenarioInput BuildVersionInvalidationScenario()
    {
        const string path = "/test1.ts";
        const string content = "disk text";
        return new ScenarioInput
        {
            Name = "versions-invalidation",
            InitialDisk = new Dictionary<string, string> { [path] = content },
            Batches =
            [
                Batch(Open(path, int.MinValue, content)),
                Batch(new FileChange { Kind = FileChangeKind.Change, FileName = new RootedFilePath(path), Version = int.MaxValue, Changes = [] }),
                Batch(Change(path, int.MaxValue, new TextDocumentContentChangePartialOrWholeDocument())),
                BatchWithWrites(
                    new Dictionary<string, string> { [path] = content },
                    Save(path)),
                BatchWithWrites(
                    new Dictionary<string, string> { [path] = "disk v2" },
                    Save(path)),
                Batch(Change(path, -1, Whole("disk v2"))),
                BatchWithWrites(
                    new Dictionary<string, string> { [path] = "disk v2" },
                    Watch(path, FileChangeKind.WatchChange)),
                BatchWithInspect(
                    [path],
                    new FileChange { Kind = FileChangeKind.Close, FileName = new RootedFilePath(path) }),
            ],
        };
    }

    private static ScenarioInput BuildSurrogateScenario(bool useUtf8)
    {
        const string path = "/test.ts";
        const string initial = "a😀b\r\nc";
        Position start;
        Position end;
        if (useUtf8)
        {
            (start, end) = FindUtf8Range(initial, "😀");
        }
        else
        {
            start = new Position(0, 2);
            end = new Position(0, 3);
        }

        return new ScenarioInput
        {
            Name = useUtf8 ? "utf8-surrogate" : "utf16-surrogate-snap",
            PositionEncoding = useUtf8 ? "utf-8" : "utf-16",
            Batches =
            [
                Batch(Open(path, 1, initial)),
                Batch(Change(path, 2, PartialInput(start, end, "X"))),
                Inspect(path),
            ],
        };
    }

    private static ScenarioInput BuildCrlfScenario()
    {
        const string path = "/test.ts";
        const string initial = "a\r\nb\rc\nd";
        string current = initial;
        (Position start, Position end) = FindUtf16Range(current, "\r\n");
        var first = new List<ContentChangeInput> { PartialInput(start, end, "\n") };
        current = ReplaceFirst(current, "\r\n", "\n");
        (start, end) = FindUtf16Range(current, "\r");
        first.Add(PartialInput(start, end, "\r\n"));

        return new ScenarioInput
        {
            Name = "crlf-sequential",
            PositionEncoding = "utf-16",
            Batches =
            [
                Batch(Open(path, 1, initial)),
                Batch(Change(path, 2, first.ToArray())),
                Batch(Change(path, 3, Whole("x\r\ny\r\n"))),
                Inspect(path),
            ],
        };
    }

    private static ScenarioInput BuildCaseSensitivityScenario(bool caseSensitive)
    {
        const string path = "/Case.ts";
        const string changedPath = "/case.ts";
        return new ScenarioInput
        {
            Name = caseSensitive ? "case-sensitive-paths" : "case-insensitive-paths",
            CaseSensitivity = caseSensitive ? "sensitive" : "insensitive",
            Batches =
            [
                Batch(Open(path, 1, "abc")),
                Batch(Change(changedPath, 2, Whole("aZc"))),
                Inspect(path, changedPath),
            ],
        };
    }

    private static ScenarioInput BuildMultiFileScenario()
    {
        return new ScenarioInput
        {
            Name = "multi-file-batch",
            Batches =
            [
                Batch(Open("/a.ts", 1, "a")),
                Batch(Open("/b.ts", 1, "b")),
                Batch(
                    Change("/a.ts", 2, Whole("A")),
                    Change("/b.ts", 2, Whole("B"))),
                Inspect("/a.ts", "/b.ts"),
            ],
        };
    }

    private static OracleEnvelope RunOracle(
        string repositoryRoot,
        string upstreamInternal,
        ScenarioInput[] scenarios)
    {
        string tscRoot = Directory.GetParent(upstreamInternal)?.FullName
            ?? throw new DirectoryNotFoundException("Upstream internal directory has no parent tsc root.");
        string projectDirectory = Path.Combine(upstreamInternal, "project");
        string runDirectory = Path.Combine(
            repositoryRoot,
            ".scratch",
            "lspdocuments-oracle",
            Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(runDirectory);

        string requestPath = Path.Combine(runDirectory, "requests.json");
        string responsePath = Path.Combine(runDirectory, "response.json");
        File.WriteAllText(
            requestPath,
            JsonSerializer.Serialize(new OracleRequest { Scenarios = scenarios }, JsonOptions),
            new UTF8Encoding(false));

        var replacements = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string existingTest in Directory.GetFiles(projectDirectory, "*_test.go"))
        {
            replacements[Path.GetFullPath(existingTest)] = string.Empty;
        }

        string oracleSource = Path.Combine(repositoryRoot, "eng", "verify", "lspdocuments", "oracle", "oracle_test.go");
        replacements[Path.GetFullPath(Path.Combine(projectDirectory, "lspdocuments_oracle_test.go"))] = Path.GetFullPath(oracleSource);
        string overlayPath = Path.Combine(runDirectory, "overlay.json");
        File.WriteAllText(
            overlayPath,
            JsonSerializer.Serialize(new { Replace = replacements }),
            new UTF8Encoding(false));

        string goExecutable = Environment.GetEnvironmentVariable("TSCS_GO1274") is { Length: > 0 } configured
            ? configured
            : "go";
        var startInfo = new ProcessStartInfo
        {
            FileName = goExecutable,
            WorkingDirectory = tscRoot,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        startInfo.ArgumentList.Add("test");
        startInfo.ArgumentList.Add("-overlay");
        startInfo.ArgumentList.Add(overlayPath);
        startInfo.ArgumentList.Add("-run");
        startInfo.ArgumentList.Add("^TestLSPDocumentsOracle$");
        startInfo.ArgumentList.Add("-count=1");
        startInfo.ArgumentList.Add("./internal/project");
        startInfo.Environment["GOTOOLCHAIN"] = RequiredGoVersion;
        startInfo.Environment["GOWORK"] = "off";
        startInfo.Environment["GOPROXY"] = "off";
        startInfo.Environment["GOSUMDB"] = "off";
        startInfo.Environment["GOFLAGS"] = "-mod=readonly";
        startInfo.Environment["LSPDOC_ORACLE_INPUT"] = requestPath;
        startInfo.Environment["LSPDOC_ORACLE_OUTPUT"] = responsePath;

        using var process = new Process { StartInfo = startInfo };
        if (!process.Start())
        {
            throw new InvalidOperationException("Failed to start the Go document oracle.");
        }

        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        try
        {
            process.WaitForExitAsync(timeout.Token).GetAwaiter().GetResult();
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("Go document oracle did not finish within 120 seconds.");
        }

        string stdout = stdoutTask.GetAwaiter().GetResult();
        string stderr = stderrTask.GetAwaiter().GetResult();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"Go document oracle failed with exit code {process.ExitCode}.{Environment.NewLine}" +
                $"stdout: {Truncate(stdout)}{Environment.NewLine}stderr: {Truncate(stderr)}");
        }

        if (!File.Exists(responsePath))
        {
            throw new InvalidDataException("Go document oracle did not write its response file.");
        }

        return JsonSerializer.Deserialize<OracleEnvelope>(File.ReadAllText(responsePath), JsonOptions)
            ?? throw new InvalidDataException("Go document oracle returned an empty JSON response.");
    }

    private static FileChange Open(string path, int version, string content, string languageKind = "typescript")
    {
        return new FileChange
        {
            Kind = FileChangeKind.Open,
            FileName = new RootedFilePath(path),
            Version = version,
            Content = content,
            LanguageKind = languageKind,
        };
    }

    private static FileChange Change(string path, int version, params TextDocumentContentChangePartialOrWholeDocument[] changes)
    {
        return new FileChange
        {
            Kind = FileChangeKind.Change,
            FileName = new RootedFilePath(path),
            Version = version,
            Changes = changes,
        };
    }

    private static FileChange Change(string path, int version, params ContentChangeInput[] changes)
    {
        return new FileChange
        {
            Kind = FileChangeKind.Change,
            FileName = new RootedFilePath(path),
            Version = version,
            Changes = changes.Select(ToContentChange).ToArray(),
        };
    }

    private static FileChange Save(string path)
    {
        return new FileChange { Kind = FileChangeKind.Save, FileName = new RootedFilePath(path) };
    }

    private static FileChange Watch(string path, FileChangeKind kind)
    {
        return new FileChange { Kind = kind, FileName = new RootedFilePath(path) };
    }

    private static TextDocumentContentChangePartialOrWholeDocument Partial(Position start, Position end, string text, uint? rangeLength = null)
    {
        return new TextDocumentContentChangePartialOrWholeDocument
        {
            Partial = new TextDocumentContentChangePartial
            {
                Range = new Range(start, end),
                RangeLength = rangeLength,
                Text = text,
            },
        };
    }

    private static TextDocumentContentChangePartialOrWholeDocument Whole(string text)
    {
        return new TextDocumentContentChangePartialOrWholeDocument
        {
            WholeDocument = new TextDocumentContentChangeWholeDocument { Text = text },
        };
    }

    private static ContentChangeInput PartialInput(Position start, Position end, string text, uint? rangeLength = null)
    {
        return new ContentChangeInput
        {
            Kind = "partial",
            Range = new RangeInput { Start = ToInput(start), End = ToInput(end) },
            RangeLength = rangeLength,
            Text = text,
        };
    }

    private static ContentChangeInput PartialInput((Position Start, Position End) positions, string text)
    {
        return PartialInput(positions.Start, positions.End, text);
    }

    private static ContentChangeInput WholeInput(string text)
    {
        return new ContentChangeInput { Kind = "whole", WholeText = text };
    }

    private static PositionInput ToInput(Position position)
    {
        return new PositionInput { Line = position.Line, Character = position.Character };
    }

    private static Range ToRange(RangeInput range)
    {
        return new Range(
            new Position(range.Start.Line, range.Start.Character),
            new Position(range.End.Line, range.End.Character));
    }

    private static BatchInput Batch(params FileChange[] changes)
    {
        return new BatchInput { Changes = changes.Select(ToInput).ToArray() };
    }

    private static BatchInput BatchWithWrites(Dictionary<string, string> diskWrites, params FileChange[] changes)
    {
        return new BatchInput { Changes = changes.Select(ToInput).ToArray(), DiskWrites = diskWrites };
    }

    private static BatchInput BatchWithInspect(string[] inspect, params FileChange[] changes)
    {
        return new BatchInput { Changes = changes.Select(ToInput).ToArray(), Inspect = inspect };
    }

    private static BatchInput BatchWithWritesAndInspect(
        Dictionary<string, string> diskWrites,
        string[] inspect,
        params FileChange[] changes)
    {
        return new BatchInput
        {
            Changes = changes.Select(ToInput).ToArray(),
            DiskWrites = diskWrites,
            Inspect = inspect,
        };
    }

    private static BatchInput Inspect(params string[] paths)
    {
        return new BatchInput { Inspect = paths };
    }

    private static FileChangeInput ToInput(FileChange change)
    {
        return new FileChangeInput
        {
            Kind = (int)change.Kind,
            FileName = change.FileName.AsString(),
            Version = change.Version,
            Content = change.Content,
            LanguageKind = change.LanguageKind,
            Changes = change.Changes?.Select(ToInput).ToArray(),
        };
    }

    private static ContentChangeInput ToInput(TextDocumentContentChangePartialOrWholeDocument change)
    {
        if (change.Partial is not null)
        {
            return new ContentChangeInput
            {
                Kind = change.WholeDocument is null ? "partial" : "both",
                Range = new RangeInput
                {
                    Start = ToInput(change.Partial.Range.Start),
                    End = ToInput(change.Partial.Range.End),
                },
                RangeLength = change.Partial.RangeLength,
                Text = change.Partial.Text,
                WholeText = change.WholeDocument?.Text ?? string.Empty,
            };
        }

        if (change.WholeDocument is not null)
        {
            return new ContentChangeInput { Kind = "whole", WholeText = change.WholeDocument.Text };
        }

        return new ContentChangeInput { Kind = "none" };
    }

    private static string PathOrDefault(RootedFilePath path) => path == default ? string.Empty : path.AsString();

    private static string[] SortedPaths(Set<RootedFilePath> set)
    {
        HashSet<RootedFilePath>? keys = set.Keys();
        return keys is null
            ? []
            : keys.Select(static path => path.AsString()).OrderBy(static path => path, StringComparer.Ordinal).ToArray();
    }

    private static string ReplaceFirst(string text, string oldValue, string newValue)
    {
        int index = text.IndexOf(oldValue, StringComparison.Ordinal);
        if (index < 0)
        {
            throw new InvalidOperationException($"Value '{oldValue}' was not found.");
        }

        return string.Concat(text.AsSpan(0, index), newValue, text.AsSpan(index + oldValue.Length));
    }

    private static (Position Start, Position End) FindUtf16Range(string text, string value)
    {
        int index = text.IndexOf(value, StringComparison.Ordinal);
        if (index < 0)
        {
            throw new InvalidOperationException($"Value '{value}' was not found.");
        }

        return (Utf16PositionAt(text, index), Utf16PositionAt(text, index + value.Length));
    }

    private static Position Utf16PositionAt(string text, int target)
    {
        int line = 0;
        int lineStart = 0;
        for (int i = 0; i < target; i++)
        {
            if (text[i] == '\r')
            {
                if (i + 1 < target && text[i + 1] == '\n')
                {
                    i++;
                }

                line++;
                lineStart = i + 1;
            }
            else if (text[i] == '\n')
            {
                line++;
                lineStart = i + 1;
            }
        }

        return new Position((uint)line, (uint)(target - lineStart));
    }

    private static (Position Start, Position End) FindUtf8Range(string text, string value)
    {
        byte[] source = Encoding.UTF8.GetBytes(text);
        byte[] needle = Encoding.UTF8.GetBytes(value);
        for (int index = 0; index <= source.Length - needle.Length; index++)
        {
            if (source.AsSpan(index, needle.Length).SequenceEqual(needle))
            {
                return (Utf8PositionAt(source, index), Utf8PositionAt(source, index + needle.Length));
            }
        }

        throw new InvalidOperationException($"Value '{value}' was not found.");
    }

    private static Position Utf8PositionAt(byte[] bytes, int target)
    {
        int line = 0;
        int lineStart = 0;
        for (int i = 0; i < target; i++)
        {
            if (bytes[i] == (byte)'\r')
            {
                if (i + 1 < target && bytes[i + 1] == (byte)'\n')
                {
                    i++;
                }

                line++;
                lineStart = i + 1;
            }
            else if (bytes[i] == (byte)'\n')
            {
                line++;
                lineStart = i + 1;
            }
        }

        return new Position((uint)line, (uint)(target - lineStart));
    }

    private static string Truncate(string value)
    {
        const int limit = 4000;
        return value.Length <= limit ? value : value[..limit] + "...";
    }

    private sealed class MemoryFS : FS
    {
        private readonly Dictionary<string, string> _files = new(StringComparer.Ordinal);
        private readonly CaseSensitivity _caseSensitivity;

        internal MemoryFS(Dictionary<string, string>? initial, bool caseSensitive)
        {
            _caseSensitivity = caseSensitive
                ? TypeScriptCS.TsPath.CaseSensitivity.CaseSensitive
                : TypeScriptCS.TsPath.CaseSensitivity.CaseInsensitive;
            if (initial is not null)
            {
                foreach ((string path, string content) in initial)
                {
                    _files[Key(new RootedFilePath(path))] = content;
                }
            }
        }

        public CaseSensitivity CaseSensitivity() => _caseSensitivity;

        public bool FileExists(RootedFilePath path) => _files.ContainsKey(Key(path));

        public bool ReadFile(RootedFilePath path, out string contents)
        {
            if (_files.TryGetValue(Key(path), out string? value) && value is not null)
            {
                contents = value;
                return true;
            }

            contents = string.Empty;
            return false;
        }

        public Exception? WriteFile(RootedFilePath path, string data)
        {
            _files[Key(path)] = data;
            return null;
        }

        public Exception? AppendFile(RootedFilePath path, string data)
        {
            string key = Key(path);
            _files[key] = (_files.TryGetValue(key, out string? current) ? current : string.Empty) + data;
            return null;
        }

        public Exception? Remove(RootedPath path)
        {
            _files.Remove(Key(path));
            return null;
        }

        public Exception? Chtimes(RootedPath path, DateTimeOffset aTime, DateTimeOffset mTime) => null;

        public bool DirectoryExists(RootedDirectoryPath path) => false;

        public Entries GetAccessibleEntries(RootedDirectoryPath path)
        {
            return new Entries
            {
                Files = Array.Empty<string>(),
                Directories = Array.Empty<string>(),
                Symlinks = new HashSet<string>(),
            };
        }

        public VfsFileInfo? Stat(RootedPath path) => null;

        public RootedPath Realpath(RootedPath path) => path;

        private string Key(RootedPath path) => _caseSensitivity.Canonicalize(path.AsString());

        private string Key(RootedFilePath path) => Key(path.AsPath());
    }

    private sealed class Checks
    {
        internal int Count { get; private set; }

        internal void Add(int count) => Count += count;

        internal void Equal<T>(T expected, T actual, string name)
        {
            Count++;
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
            {
                throw new InvalidOperationException($"{name}: expected {expected}, got {actual}");
            }
        }

        internal void True(bool condition, string name)
        {
            Count++;
            if (!condition)
            {
                throw new InvalidOperationException($"{name}: condition was false");
            }
        }

        internal void Throws<TException>(Action action, string name)
            where TException : Exception
        {
            Count++;
            try
            {
                action();
            }
            catch (TException)
            {
                return;
            }

            throw new InvalidOperationException($"{name}: expected {typeof(TException).Name}");
        }
    }
}
