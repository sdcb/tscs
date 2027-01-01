// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/compiler/program.go, tsc/internal/project/parsecache.go,
// tsc/internal/ls/diagnostics.go, and tsc/internal/ls/lsconv/converters.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: standalone verification of snapshot-to-parser syntax diagnostics.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Lsp.Documents;
using TypeScriptCS.Lsp.Protocol;
using TypeScriptCS.Lsp.Syntax;
using TypeScriptCS.TsPath;
using TypeScriptCS.Vfs;
using AstFactory = TypeScriptCS.Ast.Ast;
using AstDiagnostic = TypeScriptCS.Ast.Diagnostic;
using LspDiagnostic = TypeScriptCS.Lsp.Protocol.Diagnostic;
using Position = TypeScriptCS.Lsp.Protocol.Position;
using Range = TypeScriptCS.Lsp.Protocol.Range;
using VfsFileInfo = TypeScriptCS.Vfs.FileInfo;

namespace TypeScriptCS.Verify.LSPSyntax;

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
            VerifyLifecycleAndCache(checks);
            VerifyEncodingRanges(checks);
            VerifyDiagnosticConversion(checks);
            int differential = VerifyAgainstGo(repositoryRoot, upstreamInternal, checks);
            Console.WriteLine(
                $"Verified {checks.Count} LSP syntax checks, including {differential} real Go differential fields, with {RequiredGoVersion}.");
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

        throw new ArgumentException("Usage: LSPSyntaxVerifier [--upstream <internal-directory>]");
    }

    private static string FindRepositoryRoot()
    {
        string[] starts = [Directory.GetCurrentDirectory(), AppContext.BaseDirectory];
        foreach (string start in starts)
        {
            for (DirectoryInfo? directory = new(start); directory is not null; directory = directory.Parent)
            {
                if (File.Exists(Path.Combine(directory.FullName, "TypeScriptCS.slnx")) &&
                    Directory.Exists(Path.Combine(directory.FullName, "eng", "verify", "lspsyntax")))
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
        if (!File.Exists(Path.Combine(candidate, "project", "parsecache.go")) &&
            File.Exists(Path.Combine(candidate, "internal", "project", "parsecache.go")))
        {
            candidate = Path.Combine(candidate, "internal");
        }

        string[] required =
        [
            Path.Combine(candidate, "project", "parsecache.go"),
            Path.Combine(candidate, "project", "snapshotfs.go"),
            Path.Combine(candidate, "compiler", "program.go"),
            Path.Combine(candidate, "ls", "lsconv", "converters.go"),
        ];
        if (required.Any(path => !File.Exists(path)))
        {
            throw new DirectoryNotFoundException(
                "Upstream internal directory must contain project, compiler, parser, and ls/lsconv sources: " + candidate);
        }

        return candidate;
    }

    private static void VerifyLifecycleAndCache(Checks checks)
    {
        var fileSystem = new MemoryFS(
            new Dictionary<string, string> { ["/src/a.ts"] = "const disk = 1;" },
            caseSensitive: false);
        var store = new DocumentSnapshotStore(fileSystem, PositionEncodingKind.UTF16);
        var syntax = new SyntacticDiagnosticService(store);
        const string path = "/src/a.ts";
        DocumentUri uri = FileUri(path);

        (_, DocumentSnapshot snapshot1, _) = store.ApplyChanges([Open(path, 1, "const x = ;")]);
        LspDiagnostic[] invalid = syntax.GetSyntacticDiagnostics(snapshot1, uri);
        checks.True(invalid.Length > 0, "invalid syntax produces diagnostics");
        checks.Equal(DiagnosticSeverity.Error, invalid[0].Severity, "syntax diagnostic severity");
        checks.Equal("ts", invalid[0].Source, "syntax diagnostic source");
        checks.True(invalid[0].Code is { Integer: not null }, "syntax diagnostic integer code");
        checks.True(invalid[0].Message.AsString().Length > 0, "syntax diagnostic message");
        checks.Equal(1, syntax.ParseCount, "initial parse count");
        _ = syntax.GetSyntacticDiagnostics(snapshot1, uri);
        checks.Equal(1, syntax.ParseCount, "same snapshot content reuses parse");

        (_, DocumentSnapshot snapshot2, _) = store.ApplyChanges([Change(path, 2, Whole("const x = 1;"))]);
        checks.Equal(0, syntax.GetSyntacticDiagnostics(snapshot2, uri).Length, "fixed version has no syntax diagnostics");
        checks.Equal(2, syntax.ParseCount, "new version parses new content");
        checks.True(syntax.GetSyntacticDiagnostics(snapshot1, uri).Length > 0, "old snapshot keeps old syntax diagnostics");

        (_, DocumentSnapshot snapshot3, _) = store.ApplyChanges([Save(path)]);
        checks.Equal(0, syntax.GetSyntacticDiagnostics(snapshot3, uri).Length, "save preserves diagnostics");
        checks.Equal(2, syntax.ParseCount, "identical save content reuses parse");

        (_, DocumentSnapshot snapshot4, _) = store.ApplyChanges([Change(path, 3, Whole("const y = ;"))]);
        checks.True(syntax.GetSyntacticDiagnostics(snapshot4, uri).Length > 0, "third version reports syntax error");
        checks.Equal(3, syntax.ParseCount, "third version parse count");

        (_, DocumentSnapshot snapshot5, _) = store.ApplyChanges([Close(path)]);
        checks.True(!snapshot5.IsOpenFile(new RootedFilePath(path)), "closed snapshot is not open");
        checks.True(snapshot5.GetFile(new RootedFilePath(path)) is { IsOverlay: false, Version: 0 }, "close reloads host file");
        checks.Equal(0, syntax.GetSyntacticDiagnostics(snapshot5, uri).Length, "close restores disk diagnostics");
        checks.Equal(4, syntax.ParseCount, "close parses restored disk content");
        checks.True(syntax.GetSyntacticDiagnostics(snapshot4, uri).Length > 0, "old open snapshot remains immutable");
        checks.True(snapshot4.IsOpenFile(new RootedFilePath(path)), "old snapshot remains open after close");

        (_, DocumentSnapshot snapshot6, _) = store.ApplyChanges([Open(path, 4, "const z = ;")]);
        LspDiagnostic[] reopened = syntax.GetSyntacticDiagnostics(snapshot6, uri);
        checks.True(reopened.Length > 0, "reopened version reports syntax error");
        checks.Equal(5, syntax.ParseCount, "reopen parses overlay content");
        RelatedFullDocumentDiagnosticReport report = syntax.GetFullDocumentDiagnosticReport(uri);
        checks.Equal(DocumentDiagnosticReportKind.Full, report.Kind, "full report kind");
        checks.Equal(reopened.Length, report.Items.Length, "full report items");
        checks.Throws<InvalidOperationException>(
            () => syntax.GetSyntacticDiagnostics(snapshot6, new DocumentUri("file:///src/missing.ts")),
            "missing syntax document throws");

        (_, DocumentSnapshot multiSnapshot, _) = store.ApplyChanges(
            [Open("/src/multi.ts", 1, "const { a b } = ;\r\nlet x: = ;")]);
        LspDiagnostic[] recovered = syntax.GetSyntacticDiagnostics(multiSnapshot, FileUri("/src/multi.ts"));
        checks.True(recovered.Length >= 2, "recovery fixture yields multiple syntax diagnostics");
        checks.True(
            recovered[0].Range.Start.Line < recovered[^1].Range.Start.Line,
            "syntax diagnostics sorted by file position across lines");
    }

    private static void VerifyEncodingRanges(Checks checks)
    {
        const string content = "const a = '😀'; const b = ;\r\n";
        const string path = "/src/unicode.ts";
        var utf16Store = new DocumentSnapshotStore(
            new MemoryFS(new Dictionary<string, string>(), caseSensitive: false),
            PositionEncodingKind.UTF16);
        var utf8Store = new DocumentSnapshotStore(
            new MemoryFS(new Dictionary<string, string>(), caseSensitive: false),
            PositionEncodingKind.UTF8);
        utf16Store.ApplyChanges([Open(path, 1, content)]);
        utf8Store.ApplyChanges([Open(path, 1, content)]);
        LspDiagnostic[] utf16 = new SyntacticDiagnosticService(utf16Store).GetSyntacticDiagnostics(FileUri(path));
        LspDiagnostic[] utf8 = new SyntacticDiagnosticService(utf8Store).GetSyntacticDiagnostics(FileUri(path));
        checks.True(utf16.Length > 0 && utf8.Length > 0, "both encodings produce syntax diagnostics");
        checks.Equal(utf16[0].Code, utf8[0].Code, "encoding preserves diagnostic code");
        checks.Equal(utf16[0].Range.Start.Line, utf8[0].Range.Start.Line, "encoding preserves diagnostic line");
        checks.Equal(utf8[0].Range.Start.Character, utf16[0].Range.Start.Character + 2u, "UTF-8 counts emoji as four bytes instead of two UTF-16 units");
    }

    private static void VerifyDiagnosticConversion(Checks checks)
    {
        const string path = "/src/convert.ts";
        var store = new DocumentSnapshotStore(
            new MemoryFS(new Dictionary<string, string>(), caseSensitive: false),
            PositionEncodingKind.UTF16);
        (_, DocumentSnapshot snapshot, _) = store.ApplyChanges([Open(path, 1, "const x = ;")]);
        var syntax = new SyntacticDiagnosticService(store);
        DocumentUri uri = FileUri(path);
        AstDiagnostic[] parsed = syntax.GetSyntacticDiagnostics(snapshot, uri, out SourceFile sourceFile);
        checks.True(parsed.Length > 0, "conversion fixture has parsed diagnostic");
        FileHandle handle = snapshot.GetFile(new RootedFilePath(path))!;
        Converters converters = Converters.NewConverters(PositionEncodingKind.UTF16, _ => handle.LSPLineMap());

        var related = AstFactory.NewDiagnostic(sourceFile, new TextRange(0, 5), DiagnosticMessages.IdentifierExpected);
        AstDiagnostic withRelated = parsed[0].Clone();
        withRelated.SetCategory(Category.Warning);
        withRelated.SetRelatedInfo([related]);
        LspDiagnostic converted = DiagnosticConversion.ToLSP(
            converters,
            withRelated,
            new DiagnosticConversionOptions
            {
                RelatedInformation = true,
                VisualStudio = true,
            });
        checks.Equal(DiagnosticSeverity.Warning, converted.Severity, "conversion warning severity");
        checks.Equal("TS" + withRelated.Code().ToString(CultureInfo.InvariantCulture), converted.Code?.String, "Visual Studio code");
        checks.Equal(uri, converted.RelatedInformation?[0].Location.Uri, "related information URI");
        checks.Equal(new Position(0, 5), converted.RelatedInformation?[0].Location.Range.End, "related information range");

        AstDiagnostic chained = AstFactory.NewDiagnostic(sourceFile, new TextRange(0, 1), DiagnosticMessages.ExpressionExpected)
            .AddMessageChain(AstFactory.NewDiagnostic(sourceFile, new TextRange(0, 1), DiagnosticMessages.IdentifierExpected));
        LspDiagnostic chainedConverted = DiagnosticConversion.ToLSP(converters, chained, default);
        checks.Equal("Expression expected.\n  Identifier expected.", chainedConverted.Message.AsString(), "flattened message chain");

        AstDiagnostic unused = AstFactory.NewDiagnosticFromSerialized(
            sourceFile,
            new TextRange(0, 1),
            6133,
            Category.Error,
            DiagnosticMessages.X0IsDeclaredButItsValueIsNeverRead.Key,
            ["x"],
            null,
            [related],
            reportsUnnecessary: true,
            reportsDeprecated: false,
            skippedOnNoEmit: false);
        LspDiagnostic tagged = DiagnosticConversion.ToLSP(
            converters,
            unused,
            new DiagnosticConversionOptions
            {
                ReportStyleChecksAsWarnings = true,
                RelatedInformation = true,
                TagValueSet = [DiagnosticTag.Deprecated, DiagnosticTag.Unnecessary],
            });
        checks.Equal(DiagnosticSeverity.Warning, tagged.Severity, "style diagnostic downgraded to warning");
        checks.SequenceEqual([DiagnosticTag.Unnecessary], tagged.Tags ?? [], "unnecessary tag selected");
        checks.Equal("'x' is declared but its value is never read.", tagged.Message.AsString(), "serialized message localization");
    }

    private static int VerifyAgainstGo(string repositoryRoot, string upstreamInternal, Checks checks)
    {
        ScenarioInput[] scenarios = BuildScenarios();
        ScenarioOutput[] local = scenarios.Select(BuildScenario).ToArray();
        OracleEnvelope oracle = RunOracle(repositoryRoot, upstreamInternal, scenarios);
        if (!oracle.GoVersion.StartsWith(RequiredGoVersion, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"Go oracle ran with {oracle.GoVersion}; expected {RequiredGoVersion}.");
        }

        if (oracle.Results.Length != local.Length)
        {
            throw new InvalidOperationException($"Go oracle returned {oracle.Results.Length} scenarios for {local.Length} requests.");
        }

        int fields = 0;
        for (int i = 0; i < local.Length; i++)
        {
            if (oracle.Results[i].Batches.Length != local[i].Batches.Length)
            {
                throw new InvalidOperationException($"Batch count mismatch for '{scenarios[i].Name}'.");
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
                        $"Go syntax mismatch for '{scenarios[i].Name}' batch {batchIndex}.{Environment.NewLine}" +
                        $"C#: {Truncate(localJson)}{Environment.NewLine}Go: {Truncate(oracleJson)}");
                }

                fields += 2;
                foreach (FileDiagnosticsOutput result in localBatch.Results)
                {
                    fields += 7 + result.Diagnostics.Length * 9;
                }
            }
        }

        checks.Add(fields);
        return fields;
    }

    private static ScenarioOutput BuildScenario(ScenarioInput scenario)
    {
        var fileSystem = new MemoryFS(scenario.InitialDisk, scenario.CaseSensitivity == "sensitive");
        var store = new DocumentSnapshotStore(fileSystem, new PositionEncodingKind(scenario.PositionEncoding));
        var syntax = new SyntacticDiagnosticService(store);
        var output = new ScenarioOutput
        {
            Name = scenario.Name,
            Batches = new BatchOutput[scenario.Batches.Length],
        };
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
                (_, DocumentSnapshot snapshot, _) = store.ApplyChanges(ToFileChanges(batch.Changes));
                output.Batches[batchIndex] = new BatchOutput
                {
                    Panicked = false,
                    Results = batch.Requests.Select(request => FileDiagnostics(syntax, snapshot, request)).ToArray(),
                };
            }
            catch (Exception)
            {
                output.Batches[batchIndex] = new BatchOutput { Panicked = true };
            }
        }

        return output;
    }

    private static FileDiagnosticsOutput FileDiagnostics(
        SyntacticDiagnosticService syntax,
        DocumentSnapshot snapshot,
        string requestUri)
    {
        var uri = new DocumentUri(requestUri);
        RootedFilePath fileName = uri.FileName();
        FileHandle? handle = snapshot.GetFile(fileName);
        if (handle is null)
        {
            return new FileDiagnosticsOutput { Uri = requestUri, Exists = false };
        }

        LspDiagnostic[] diagnostics = syntax.GetSyntacticDiagnostics(snapshot, uri);
        return new FileDiagnosticsOutput
        {
            Uri = requestUri,
            Exists = true,
            FileName = handle.FileName.AsString(),
            FileVersion = handle.Version,
            IsOpen = snapshot.IsOpenFile(fileName),
            Content = handle.Content,
            Diagnostics = diagnostics.Select(ToOutput).ToArray(),
        };
    }

    private static DiagnosticOutput ToOutput(LspDiagnostic diagnostic)
    {
        return new DiagnosticOutput
        {
            Range = new RangeInput
            {
                Start = ToInput(diagnostic.Range.Start),
                End = ToInput(diagnostic.Range.End),
            },
            Severity = diagnostic.Severity is { } severity ? (uint)severity : 0,
            Code = diagnostic.Code is { Integer: int integer } ? integer : null,
            CodeString = diagnostic.Code?.String,
            Source = diagnostic.Source ?? string.Empty,
            Message = diagnostic.Message.AsString(),
            Tags = diagnostic.Tags?.Select(static tag => (uint)tag).ToArray(),
            RelatedInformation = diagnostic.RelatedInformation?.Select(static item => new DiagnosticRelatedOutput
            {
                Uri = item.Location.Uri.Value,
                Range = new RangeInput
                {
                    Start = ToInput(item.Location.Range.Start),
                    End = ToInput(item.Location.Range.End),
                },
                Message = item.Message,
            }).ToArray(),
        };
    }

    private static ScenarioInput[] BuildScenarios()
    {
        const string index = "/src/index.ts";
        const string indexUri = "file:///src/index.ts";
        var scenarios = new List<ScenarioInput>
        {
            new()
            {
                Name = "syntax-utf16-versions-close",
                PositionEncoding = "utf-16",
                InitialDisk = new Dictionary<string, string> { [index] = "const disk = ;\r\n" },
                Batches =
                [
                    Batch([Open(index, 1, "const α = '😀';\r\nconst β = 2;\r\n")], requests: [indexUri]),
                    Batch([Change(index, 2,
                        Partial(new Position(0, 0), new Position(1, 0), "let = ;\r\n"))], requests: [indexUri]),
                    Batch([], requests: ["file:///src/./index.ts"]),
                    Batch([Change(index, 3,
                        Partial(new Position(0, 0), new Position(0, 7), "let ok = 1;"))], requests: [indexUri]),
                    Batch([Save(index)],
                        diskWrites: new Dictionary<string, string> { [index] = "let ok = 1;\r\nconst β = 2;\r\n" },
                        requests: [indexUri]),
                    Batch([Close(index)],
                        diskWrites: new Dictionary<string, string> { [index] = "const disk = ;\r\n" },
                        requests: [indexUri]),
                    Batch([Open(index, 4, "const again = 2;\r\n")], requests: [indexUri]),
                ],
            },
            BuildEncodingScenario("utf-16"),
            BuildEncodingScenario("utf-8"),
            new()
            {
                Name = "syntax-json-full-replace",
                PositionEncoding = "utf-16",
                InitialDisk = new Dictionary<string, string> { ["/src/data.json"] = "{\"disk\": }" },
                Batches =
                [
                    Batch([Open("/src/data.json", 1, "{\"ok\": 1}", "json")], requests: ["file:///src/data.json"]),
                    Batch([Change("/src/data.json", 2, Whole("{\"bad\": }"))], requests: ["file:///src/data.json"]),
                    Batch([Change("/src/data.json", 3, Whole("{\"fixed\": 2}"))], requests: ["file:///src/data.json"]),
                    Batch([Close("/src/data.json")],
                        diskWrites: new Dictionary<string, string> { ["/src/data.json"] = "{\"disk\": }" },
                        requests: ["file:///src/data.json"]),
                ],
            },
            new()
            {
                Name = "syntax-multifile-uri",
                PositionEncoding = "utf-16",
                Batches =
                [
                    Batch([Open("/src/a.ts", 1, "const a = ;")], requests:
                        ["file:///src/a.ts", "file:///src/./a.ts", "file:///src/missing.ts"]),
                    Batch([Open("/src/b.ts", 1, "const b = 2;")], requests:
                        ["file:///src/a.ts", "file:///src/b.ts"]),
                    Batch([Change("/src/a.ts", 2, Whole("const a = 3;"))], requests:
                        ["file:///src/a.ts", "file:///src/b.ts"]),
                ],
            },
        };

        const string recoveryInitial = "const { a b } = ; let x: = 2;";
        (Position recoveryStart, Position recoveryEnd) = FindUtf16Range(recoveryInitial, " let x: = 2;");
        scenarios.Add(new ScenarioInput
        {
            Name = "syntax-recovery-crossline",
            PositionEncoding = "utf-16",
            InitialDisk = new Dictionary<string, string> { ["/src/app.ts"] = recoveryInitial },
            Batches =
            [
                Batch([Open("/src/app.ts", 1, recoveryInitial)], requests: ["file:///src/app.ts"]),
                Batch([Change("/src/app.ts", 2,
                    Partial(recoveryStart, recoveryEnd, "\r\nlet x: = ;"))], requests: ["file:///src/app.ts"]),
            ],
        });

        scenarios.Add(new ScenarioInput
        {
            Name = "syntax-unicode-identifiers",
            PositionEncoding = "utf-16",
            Batches =
            [
                Batch([Open("/src/unicode.ts", 1, "const café = ;\r\nconst 名 = ;")], requests: ["file:///src/unicode.ts"]),
                Batch([Change("/src/unicode.ts", 2, Whole("const café = 1;\r\nconst 名 = 2;"))], requests: ["file:///src/unicode.ts"]),
            ],
        });

        return scenarios.ToArray();
    }

    private static ScenarioInput BuildEncodingScenario(string encoding)
    {
        const string path = "/src/unicode.ts";
        const string content = "const a = '😀'; const b = ;\r\n";
        return new ScenarioInput
        {
            Name = "syntax-positions-" + encoding,
            PositionEncoding = encoding,
            Batches =
            [
                Batch([Open(path, 1, content)], requests: ["file:///src/unicode.ts"]),
            ],
        };
    }

    private static BatchInput Batch(
        FileChange[]? changes = null,
        Dictionary<string, string>? diskWrites = null,
        string[]? requests = null)
    {
        return new BatchInput
        {
            Changes = changes?.Select(ToInput).ToArray(),
            DiskWrites = diskWrites,
            Requests = requests ?? [],
        };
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
            URI = new DocumentUri(input.Uri),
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
            _ => new TextDocumentContentChangePartialOrWholeDocument(),
        };
    }

    private static Range ToRange(RangeInput range)
    {
        return new Range(new Position(range.Start.Line, range.Start.Character), new Position(range.End.Line, range.End.Character));
    }

    private static FileChangeInput ToInput(FileChange change)
    {
        return new FileChangeInput
        {
            Kind = (int)change.Kind,
            Uri = change.URI.Value,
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
                Kind = "partial",
                Range = new RangeInput
                {
                    Start = ToInput(change.Partial.Range.Start),
                    End = ToInput(change.Partial.Range.End),
                },
                RangeLength = change.Partial.RangeLength,
                Text = change.Partial.Text,
            };
        }

        return new ContentChangeInput { Kind = "whole", WholeText = change.WholeDocument?.Text ?? string.Empty };
    }

    private static PositionInput ToInput(Position position)
    {
        return new PositionInput { Line = position.Line, Character = position.Character };
    }

    private static DocumentUri FileUri(string path) => Converters.FileNameToDocumentURI(new RootedFilePath(path));

    private static FileChange Open(string path, int version, string content, string languageKind = "typescript")
    {
        return new FileChange
        {
            Kind = FileChangeKind.Open,
            URI = FileUri(path),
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
            URI = FileUri(path),
            Version = version,
            Changes = changes,
        };
    }

    private static FileChange Save(string path) => new() { Kind = FileChangeKind.Save, URI = FileUri(path) };

    private static FileChange Close(string path) => new() { Kind = FileChangeKind.Close, URI = FileUri(path) };

    private static TextDocumentContentChangePartialOrWholeDocument Whole(string text)
    {
        return new TextDocumentContentChangePartialOrWholeDocument
        {
            WholeDocument = new TextDocumentContentChangeWholeDocument { Text = text },
        };
    }

    private static TextDocumentContentChangePartialOrWholeDocument Partial(Position start, Position end, string text)
    {
        return new TextDocumentContentChangePartialOrWholeDocument
        {
            Partial = new TextDocumentContentChangePartial
            {
                Range = new Range(start, end),
                Text = text,
            },
        };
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
            "lspsyntax-oracle",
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

        string oracleSource = Path.Combine(repositoryRoot, "eng", "verify", "lspsyntax", "oracle", "oracle_test.go");
        replacements[Path.GetFullPath(Path.Combine(projectDirectory, "lspsyntax_oracle_test.go"))] = Path.GetFullPath(oracleSource);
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
        startInfo.ArgumentList.Add("^TestLSPSyntaxOracle$");
        startInfo.ArgumentList.Add("-count=1");
        startInfo.ArgumentList.Add("./internal/project");
        startInfo.Environment["GOTOOLCHAIN"] = RequiredGoVersion;
        startInfo.Environment["GOWORK"] = "off";
        startInfo.Environment["GOPROXY"] = "off";
        startInfo.Environment["GOSUMDB"] = "off";
        startInfo.Environment["GOFLAGS"] = "-mod=readonly";
        startInfo.Environment["LSPSYNTAX_ORACLE_INPUT"] = requestPath;
        startInfo.Environment["LSPSYNTAX_ORACLE_OUTPUT"] = responsePath;

        using var process = new Process { StartInfo = startInfo };
        if (!process.Start())
        {
            throw new InvalidOperationException("Failed to start the Go syntax oracle.");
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
            throw new TimeoutException("Go syntax oracle did not finish within 120 seconds.");
        }

        string stdout = stdoutTask.GetAwaiter().GetResult();
        string stderr = stderrTask.GetAwaiter().GetResult();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"Go syntax oracle failed with exit code {process.ExitCode}.{Environment.NewLine}" +
                $"stdout: {Truncate(stdout)}{Environment.NewLine}stderr: {Truncate(stderr)}");
        }

        return JsonSerializer.Deserialize<OracleEnvelope>(File.ReadAllText(responsePath), JsonOptions)
            ?? throw new InvalidDataException("Go syntax oracle returned an empty JSON response.");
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

        internal void SequenceEqual<T>(IEnumerable<T> expected, IEnumerable<T> actual, string name)
        {
            Count++;
            T[] expectedArray = expected.ToArray();
            T[] actualArray = actual.ToArray();
            if (!expectedArray.SequenceEqual(actualArray))
            {
                throw new InvalidOperationException(
                    $"{name}: expected [{string.Join(",", expectedArray)}], got [{string.Join(",", actualArray)}]");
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
