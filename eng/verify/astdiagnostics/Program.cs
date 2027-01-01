// Apache-2.0 modifications
// Ported from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/ast/diagnostic.go and internal/ast/diagnostic_test.go.
// Offline differential verifier against the pinned upstream Go package.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.TsPath;
using AstApi = TypeScriptCS.Ast.Ast;
using Diagnostic = TypeScriptCS.Ast.Diagnostic;
using DiagnosticsCollection = TypeScriptCS.Ast.DiagnosticsCollection;
using RepopulateDiagnosticInfo = TypeScriptCS.Ast.RepopulateDiagnosticInfo;
using RepopulateDiagnosticKind = TypeScriptCS.Ast.RepopulateDiagnosticKind;

namespace AstDiagnosticsVerifier;

internal static class Program
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static async Task<int> Main(string[] args)
    {
        try
        {
            string upstreamInternal = ResolveUpstreamInternal(args);
            string upstreamRoot = Directory.GetParent(upstreamInternal)?.FullName
                ?? throw new InvalidDataException("Upstream internal directory has no parent.");
            object?[] expected = BuildResult();
            string expectedJson = JsonSerializer.Serialize(expected, JsonOptions);

            string oracleSource = await File.ReadAllTextAsync(
                Path.Combine(AppContext.BaseDirectory, "oracle.go"),
                Encoding.UTF8);
            string temporaryDirectory = Path.Combine(
                Path.GetTempPath(),
                "tscs-astdiagnostics-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
            Directory.CreateDirectory(temporaryDirectory);
            try
            {
                await File.WriteAllTextAsync(
                    Path.Combine(temporaryDirectory, "go.mod"),
                    BuildGoModule(upstreamRoot),
                    new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                File.Copy(
                    Path.Combine(upstreamRoot, "go.sum"),
                    Path.Combine(temporaryDirectory, "go.sum"));
                await File.WriteAllTextAsync(
                    Path.Combine(temporaryDirectory, "main.go"),
                    oracleSource,
                    new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

                string oracleOutput = await RunProcessAsync(
                    "go",
                    ["run", "-mod=mod", "."],
                    temporaryDirectory,
                    new Dictionary<string, string>
                    {
                        ["GOTOOLCHAIN"] = "go1.27.4",
                        ["GOWORK"] = "off",
                        ["GOPROXY"] = "off",
                    });
                string actualJson = oracleOutput.Trim();
                if (!string.Equals(expectedJson, actualJson, StringComparison.Ordinal))
                {
                    int mismatch = FirstDifference(expectedJson, actualJson);
                    throw new InvalidDataException(
                        $"Go oracle mismatch at character {mismatch.ToString(CultureInfo.InvariantCulture)}.\n" +
                        $"C#: {Clip(expectedJson, mismatch)}\nGo: {Clip(actualJson, mismatch)}");
                }
            }
            finally
            {
                Directory.Delete(temporaryDirectory, recursive: true);
            }

            const int corpusCount = 30;
            const int fileCorpusCount = 16;
            int pairCount = (corpusCount * corpusCount) + (fileCorpusCount * fileCorpusCount);
            Console.WriteLine(
                $"PASS {corpusCount + fileCorpusCount} diagnostic snapshots, {pairCount} equality/order pairs, " +
                "mutation/clone checks, and file/global collection checks match upstream Go.");
            return 0;
        }
        catch (Exception exception)
        {
            await Console.Error.WriteLineAsync(exception.Message);
            return 1;
        }
    }

    private static string ResolveUpstreamInternal(string[] args)
    {
        string? explicitPath = null;
        for (int index = 0; index < args.Length; index++)
        {
            if (args[index] == "--upstream" && index + 1 < args.Length)
            {
                explicitPath = args[++index];
            }
            else
            {
                throw new ArgumentException("Usage: --upstream <tsc/internal>");
            }
        }

        IEnumerable<string> candidates = explicitPath is not null
            ? [explicitPath]
            : [
                Path.Combine(Directory.GetCurrentDirectory(), "..", "upstream", "tsc", "internal"),
                Path.Combine(Directory.GetCurrentDirectory(), ".reference", "TypeScript", "tsc", "internal"),
            ];
        foreach (string candidate in candidates)
        {
            string fullPath = Path.GetFullPath(candidate);
            if (File.Exists(Path.Combine(fullPath, "ast", "diagnostic.go")) &&
                File.Exists(Path.Combine(fullPath, "ast", "diagnostic_test.go")) &&
                File.Exists(Path.Combine(fullPath, "diagnostics", "diagnostics.go")))
            {
                return fullPath;
            }
        }

        throw new DirectoryNotFoundException(
            "Upstream internal directory not found. Pass --upstream <tsc/internal>; " +
            "for example --upstream ../upstream/tsc/internal or --upstream .reference/TypeScript/tsc/internal.");
    }

    private static string BuildGoModule(string upstreamRoot)
    {
        return $"module github.com/microsoft/TypeScript/tsc/astdiagnosticsoracle\n\n" +
            $"go 1.27\n\n" +
            $"require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
            $"replace github.com/microsoft/TypeScript/tsc => {upstreamRoot.Replace('\\', '/')}\n";
    }

    private static async Task<string> RunProcessAsync(
        string fileName,
        IEnumerable<string> arguments,
        string workingDirectory,
        IReadOnlyDictionary<string, string> environment)
    {
        var startInfo = new ProcessStartInfo(fileName)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (string argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        foreach ((string key, string value) in environment)
        {
            startInfo.Environment[key] = value;
        }

        using Process process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Failed to start " + fileName);
        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        string stdout = await stdoutTask;
        string stderr = await stderrTask;
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"{fileName} exited with {process.ExitCode.ToString(CultureInfo.InvariantCulture)}: {stderr}");
        }

        return stdout;
    }

    private static object?[] BuildResult()
    {
        Diagnostic[] corpus = BuildCorpus();
        object?[] states = DiagnosticSlice(corpus);

        var pairs = new List<object?>(corpus.Length * corpus.Length);
        for (int i = 0; i < corpus.Length; i++)
        {
            for (int j = 0; j < corpus.Length; j++)
            {
                pairs.Add(new object?[]
                {
                    i,
                    j,
                    AstApi.EqualDiagnostics(corpus[i], corpus[j]),
                    AstApi.EqualDiagnosticsNoRelatedInfo(corpus[i], corpus[j]),
                    Math.Sign(AstApi.CompareDiagnostics(corpus[i], corpus[j])),
                });
            }
        }

        var checks = new List<object?>();
        Diagnostic relatedA = AstApi.NewCompilerDiagnostic(DiagnosticMessages.IdentifierExpected);
        Diagnostic relatedB = AstApi.NewCompilerDiagnostic(DiagnosticMessages.X0IsDeclaredHere, "beta");
        Diagnostic extra = AstApi.NewCompilerDiagnostic(DiagnosticMessages.X0Expected, "extra");

        Diagnostic mut = AstApi.NewDiagnostic(null,
                new TextRange(1, 3),
                DiagnosticMessages.CannotFindName0,
                "a")
            .SetExternalData("ext", "text");
        mut.SetLocation(new TextRange(4, 8));
        mut.SetCategory(Category.Suggestion);
        mut.SetSkippedOnNoEmit();
        var repopulate = new RepopulateDiagnosticInfo
        {
            Kind = RepopulateDiagnosticKind.ModeMismatch,
            ModuleReference = "mod",
            Mode = ModuleKind.ESNext,
            PackageName = "pkg",
        };
        mut.SetRepopulateInfo(repopulate);
        AddCheck(
            checks,
            "mutation-setters",
            mut.Pos() == 4 &&
            mut.End() == 8 &&
            mut.Len() == 4 &&
            mut.Loc() == new TextRange(4, 8) &&
            mut.Category() == Category.Suggestion &&
            mut.SkippedOnNoEmit() &&
            mut.Source() == "ext" &&
            mut.MessageText() == "text" &&
            ReferenceEquals(mut.RepopulateInfo(), repopulate));

        mut.AddMessageChain(null);
        mut.AddRelatedInfo(null);
        AddCheck(
            checks,
            "null-add-preserves-nil",
            mut.MessageChain() is null && mut.RelatedInformation() is null);

        mut.AddMessageChain(relatedA);
        mut.AddRelatedInfo(relatedB);
        AddCheck(
            checks,
            "add-allocates-one",
            mut.MessageChain() is { Length: 1 } &&
            ReferenceEquals(mut.MessageChain()![0], relatedA) &&
            mut.RelatedInformation() is { Length: 1 } &&
            ReferenceEquals(mut.RelatedInformation()![0], relatedB));

        Diagnostic clone = mut.Clone();
        AddCheck(checks, "clone-reference-distinct", !ReferenceEquals(clone, mut));
        AddCheck(
            checks,
            "clone-state-equal",
            string.Equals(SerializeSnapshot(mut), SerializeSnapshot(clone), StringComparison.Ordinal));
        AddCheck(
            checks,
            "clone-message-args-shared",
            ReferenceEquals(mut.MessageArgs(), clone.MessageArgs()));
        AddCheck(
            checks,
            "clone-chain-shared",
            ReferenceEquals(mut.MessageChain(), clone.MessageChain()));
        AddCheck(
            checks,
            "clone-related-shared",
            ReferenceEquals(mut.RelatedInformation(), clone.RelatedInformation()));
        AddCheck(
            checks,
            "clone-repopulate-shared",
            ReferenceEquals(mut.RepopulateInfo(), clone.RepopulateInfo()));

        clone.AddMessageChain(extra);
        AddCheck(
            checks,
            "clone-append-independent-chain",
            mut.MessageChain() is { Length: 1 } &&
            clone.MessageChain() is { Length: 2 } &&
            ReferenceEquals(clone.MessageChain()![1], extra));
        clone.SetRelatedInfo(Array.Empty<Diagnostic>());
        AddCheck(
            checks,
            "clone-replace-independent-related",
            mut.RelatedInformation() is { Length: 1 } &&
            clone.RelatedInformation() is not null &&
            clone.RelatedInformation()!.Length == 0);
        clone.RepopulateInfo()!.ModuleReference = "changed";
        AddCheck(
            checks,
            "clone-repopulate-pointer-mutation",
            mut.RepopulateInfo()!.ModuleReference == "changed");
        clone.SetCategory(Category.Message);
        clone.SetLocation(new TextRange(9, 10));
        AddCheck(
            checks,
            "clone-scalar-mutation-independent",
            mut.Category() == Category.Suggestion && mut.Loc() == new TextRange(4, 8));
        mut.MessageArgs()![0] = "changed-arg";
        AddCheck(
            checks,
            "clone-message-arg-mutation-shared",
            clone.MessageArgs()![0] == "changed-arg");

        Diagnostic nilChain = AstApi.NewCompilerDiagnostic(DiagnosticMessages.X0Expected, "nil");
        Diagnostic emptyChain = AstApi.NewCompilerDiagnostic(DiagnosticMessages.X0Expected, "nil")
            .SetMessageChain(Array.Empty<Diagnostic>())
            .SetRelatedInfo(Array.Empty<Diagnostic>());
        AddCheck(
            checks,
            "nil-versus-empty-states",
            nilChain.MessageChain() is null &&
            nilChain.RelatedInformation() is null &&
            emptyChain.MessageChain() is not null &&
            emptyChain.MessageChain()!.Length == 0 &&
            emptyChain.RelatedInformation() is not null &&
            emptyChain.RelatedInformation()!.Length == 0);
        AddCheck(
            checks,
            "nil-empty-sequences-equal",
            AstApi.EqualDiagnostics(nilChain, emptyChain));
        AddCheck(
            checks,
            "nil-empty-compare-zero",
            AstApi.CompareDiagnostics(nilChain, emptyChain) == 0);

        object?[] collections = BuildCollections(checks, relatedA, relatedB);
        object?[] fileBound = BuildFileBound(checks);
        object?[] values =
        [
            new object?[]
            {
                "repopulate",
                (int)RepopulateDiagnosticKind.ModeMismatch,
                (int)RepopulateDiagnosticKind.ModuleNotFound,
            },
            new object?[]
            {
                "resolution-mode",
                (int)ModuleKind.None,
                (int)ModuleKind.CommonJS,
                (int)ModuleKind.ESNext,
            },
            new object?[]
            {
                "category",
                (int)Category.Warning,
                (int)Category.Error,
                (int)Category.Suggestion,
                (int)Category.Message,
            },
        ];

        return
        [
            values,
            checks,
            states,
            pairs,
            new object?[]
            {
                SnapshotDiagnostic(mut),
                SnapshotDiagnostic(clone),
                SnapshotDiagnostic(nilChain),
                SnapshotDiagnostic(emptyChain),
            },
            collections,
            fileBound,
        ];
    }

    private static Diagnostic[] BuildCorpus()
    {
        Diagnostic relatedA = AstApi.NewCompilerDiagnostic(DiagnosticMessages.IdentifierExpected);
        Diagnostic relatedB = AstApi.NewCompilerDiagnostic(DiagnosticMessages.X0IsDeclaredHere, "beta");
        Diagnostic chainInner = AstApi.NewCompilerDiagnostic(DiagnosticMessages.CannotFindName0, "inner")
            .AddRelatedInfo(relatedA);
        Diagnostic chainSameCodeOtherLoc = AstApi.NewDiagnostic(null,
            new TextRange(200, 201),
            DiagnosticMessages.IdentifierExpected);
        Diagnostic chainArgA = AstApi.NewCompilerDiagnostic(DiagnosticMessages.X0Expected, "a");
        Diagnostic chainArgB = AstApi.NewCompilerDiagnostic(DiagnosticMessages.X0Expected, "b");
        Diagnostic chainNested = AstApi.NewCompilerDiagnostic(DiagnosticMessages.CannotFindName0, "n")
            .AddMessageChain(AstApi.NewCompilerDiagnostic(DiagnosticMessages.X0Expected, "x"));
        Diagnostic baseChain = AstApi.NewDiagnostic(null,
                new TextRange(70, 80),
                DiagnosticMessages.CannotFindName0,
                "base")
            .SetRelatedInfo([relatedA]);
        Key key1007 = DiagnosticMessages.TheParserExpectedToFindA1ToMatchThe0TokenHere.Key;
        Key key1003 = DiagnosticMessages.IdentifierExpected.Key;

        return
        [
            AstApi.NewDiagnostic(null, new TextRange(5, 10), DiagnosticMessages.CannotFindName0, "x", 42, true, false),
            AstApi.NewCompilerDiagnostic(DiagnosticMessages.IdentifierExpected),
            AstApi.NewDiagnostic(null, new TextRange(20, 22), DiagnosticMessages.X0IsDeclaredButItsValueIsNeverRead, "unused"),
            AstApi.NewDiagnostic(null, new TextRange(23, 27), DiagnosticMessages.X0IsDeprecated, "old"),
            AstApi.NewDiagnosticFromText(null,
                new TextRange(30, 34),
                -1,
                Category.Error,
                "ad hoc α",
                null,
                null,
                false,
                false),
            AstApi.NewDiagnosticFromText(null,
                new TextRange(35, 39),
                77,
                Category.Warning,
                "custom text",
                Array.Empty<Diagnostic>(),
                Array.Empty<Diagnostic>(),
                true,
                true),
            AstApi.NewDiagnosticFromSerialized(null,
                new TextRange(40, 50),
                1007,
                Category.Error,
                key1007,
                ["{", "}"],
                [chainInner],
                [relatedA, relatedB],
                true,
                true,
                true),
            AstApi.NewDiagnosticFromSerialized(null,
                new TextRange(40, 50),
                1007,
                Category.Error,
                key1007,
                ["{", "}"],
                null,
                null,
                false,
                false,
                false),
            AstApi.NewDiagnosticFromSerialized(null,
                new TextRange(40, 50),
                1007,
                Category.Error,
                key1007,
                ["{", "}"],
                Array.Empty<Diagnostic>(),
                Array.Empty<Diagnostic>(),
                false,
                false,
                false),
            AstApi.NewExternalDiagnostic(null, new TextRange(60, 61), "vue", Category.Warning, 1001, "mapper warning α"),
            AstApi.NewExternalDiagnostic(null, new TextRange(60, 61), "vue", Category.Warning, 1001, "mapper warning β"),
            AstApi.NewExternalDiagnostic(null, new TextRange(60, 61), "svelte", Category.Warning, 1001, "mapper warning α"),
            AstApi.NewExternalDiagnostic(null, new TextRange(60, 61), "vue", Category.Error, 1001, "mapper warning α"),
            AstApi.NewDiagnosticChain(baseChain, DiagnosticMessages.X0Expected, "end"),
            AstApi.NewDiagnosticChain(
                null,
                DiagnosticMessages.TheParserExpectedToFindA1ToMatchThe0TokenHere,
                "{",
                "}"),
            AstApi.NewDiagnosticFromText(null, new TextRange(90, 92), -1, Category.Error, "A\uE000", null, null, false, false),
            AstApi.NewDiagnosticFromText(null, new TextRange(90, 92), -1, Category.Error, "A\U00010000", null, null, false, false),
            AstApi.NewDiagnosticFromSerialized(null,
                new TextRange(90, 95),
                1003,
                Category.Error,
                key1003,
                ["a"],
                null,
                null,
                false,
                false,
                false),
            AstApi.NewDiagnosticFromSerialized(null,
                new TextRange(90, 95),
                1003,
                Category.Error,
                key1003,
                ["b"],
                null,
                null,
                false,
                false,
                false),
            AstApi.NewDiagnosticFromSerialized(null,
                new TextRange(90, 95),
                1003,
                Category.Error,
                key1003,
                ["a"],
                null,
                null,
                false,
                false,
                false),
            AstApi.NewDiagnosticFromSerialized(null,
                new TextRange(90, 95),
                1003,
                Category.Error,
                key1003,
                ["a"],
                [relatedA],
                null,
                false,
                false,
                false),
            AstApi.NewDiagnosticFromSerialized(null,
                new TextRange(90, 95),
                1003,
                Category.Error,
                key1003,
                ["a"],
                [chainSameCodeOtherLoc],
                null,
                false,
                false,
                false),
            AstApi.NewDiagnosticFromSerialized(null,
                new TextRange(90, 95),
                1003,
                Category.Error,
                key1003,
                ["a"],
                [chainArgA],
                null,
                false,
                false,
                false),
            AstApi.NewDiagnosticFromSerialized(null,
                new TextRange(90, 95),
                1003,
                Category.Error,
                key1003,
                ["a"],
                [chainArgB],
                null,
                false,
                false,
                false),
            AstApi.NewDiagnosticFromSerialized(null,
                new TextRange(90, 95),
                1003,
                Category.Error,
                key1003,
                ["a"],
                null,
                [relatedA],
                false,
                false,
                false),
            AstApi.NewDiagnosticFromSerialized(null,
                new TextRange(90, 95),
                1003,
                Category.Error,
                key1003,
                ["a"],
                null,
                [relatedB],
                false,
                false,
                false),
            AstApi.NewDiagnosticFromSerialized(null,
                new TextRange(90, 95),
                1003,
                Category.Error,
                key1003,
                ["a"],
                [chainNested],
                null,
                false,
                false,
                false),
            AstApi.NewDiagnostic(null, new TextRange(int.MinValue, int.MaxValue), DiagnosticMessages.IdentifierExpected),
            AstApi.NewDiagnostic(null, new TextRange(0, 0), DiagnosticMessages.IdentifierExpected),
            AstApi.NewDiagnosticFromText(null, new TextRange(30, 34), -1, Category.Error, "ad hoc α", null, null, false, false),
        ];
    }

    private static object?[] BuildFileBound(List<object?> checks)
    {
        SourceFile fileA1 = NewSourceFile("/src/a.ts", "/src/a.ts", "const α = 1;\nlet beta = 2;");
        SourceFile fileA2 = NewSourceFile("/src/a.ts", "/src/a.ts", "const α = 1;\nlet beta = 2;");
        SourceFile fileCapitalA = NewSourceFile("/src/A.ts", "/src/a.ts", "const upper = 3;");
        SourceFile fileB = NewSourceFile("/src/b.ts", "/src/b.ts", "let b = 4;");
        SourceFile fileC = NewSourceFile("/src/c.ts", "/src/c.ts", "let c = 5;");
        SourceFile fileAlias = NewSourceFile("/src/c.ts", "/alt/c.ts", "let c = 5;");
        Key key1003 = DiagnosticMessages.IdentifierExpected.Key;
        Key key2304 = DiagnosticMessages.CannotFindName0.Key;

        Diagnostic chainRelated = AstApi.NewDiagnostic(
            fileA1,
            new TextRange(2, 5),
            DiagnosticMessages.X0IsDeclaredHere,
            "outer");
        Diagnostic chainBase = AstApi.NewDiagnostic(
                fileA1,
                new TextRange(6, 9),
                DiagnosticMessages.CannotFindName0,
                "outer")
            .AddRelatedInfo(chainRelated);
        Diagnostic fileChain = AstApi.NewDiagnosticChain(chainBase, DiagnosticMessages.X0Expected, "inner");
        Diagnostic fAmsg = AstApi.NewDiagnostic(
            fileA1,
            new TextRange(6, 9),
            DiagnosticMessages.CannotFindName0,
            "α");
        Diagnostic fAserial = AstApi.NewDiagnosticFromSerialized(
            fileA1,
            new TextRange(2, 5),
            1003,
            Category.Error,
            key1003,
            null,
            null,
            null,
            false,
            false,
            false);
        Diagnostic fAserialEquiv = AstApi.NewDiagnosticFromSerialized(
            fileA2,
            new TextRange(2, 5),
            1003,
            Category.Error,
            key1003,
            null,
            null,
            null,
            false,
            false,
            false);
        Diagnostic fAserialArgs = AstApi.NewDiagnosticFromSerialized(
            fileA2,
            new TextRange(2, 5),
            1003,
            Category.Error,
            key1003,
            ["z"],
            null,
            null,
            false,
            false,
            false);
        Diagnostic fCap = AstApi.NewDiagnosticFromSerialized(
            fileCapitalA,
            new TextRange(2, 5),
            1003,
            Category.Error,
            key1003,
            null,
            null,
            null,
            false,
            false,
            false);
        Diagnostic fAexternal = AstApi.NewExternalDiagnostic(
            fileA1,
            new TextRange(0, 5),
            "vue",
            Category.Warning,
            2001,
            "mapped α");
        Diagnostic fAtext = AstApi.NewDiagnosticFromText(
            fileA1,
            new TextRange(10, 12),
            -1,
            Category.Error,
            "adhoc",
            null,
            null,
            false,
            false);
        Diagnostic fArelated = AstApi.NewDiagnostic(
                fileA1,
                new TextRange(6, 9),
                DiagnosticMessages.CannotFindName0,
                "α")
            .AddRelatedInfo(AstApi.NewDiagnostic(
                fileA1,
                new TextRange(2, 5),
                DiagnosticMessages.X0IsDeclaredHere,
                "α"));
        Diagnostic fB1 = AstApi.NewDiagnostic(
            fileB,
            new TextRange(0, 1),
            DiagnosticMessages.IdentifierExpected);
        Diagnostic fB2 = AstApi.NewDiagnostic(
            fileB,
            new TextRange(0, 1),
            DiagnosticMessages.CannotFindName0,
            "b");
        Diagnostic fB3 = AstApi.NewDiagnostic(
            fileB,
            new TextRange(0, 2),
            DiagnosticMessages.IdentifierExpected);
        Diagnostic global = AstApi.NewCompilerDiagnostic(DiagnosticMessages.IdentifierExpected);
        Diagnostic fAargsText = AstApi.NewDiagnostic(
            fileA1,
            new TextRange(0, 5),
            DiagnosticMessages.CannotFindName0,
            "const α");
        Diagnostic fC = AstApi.NewDiagnostic(
            fileC,
            new TextRange(0, 1),
            DiagnosticMessages.IdentifierExpected);
        Diagnostic fAlias = AstApi.NewDiagnostic(
            fileAlias,
            new TextRange(0, 1),
            DiagnosticMessages.IdentifierExpected);

        Diagnostic[] corpus =
        [
            fAmsg,
            fAserial,
            fAserialEquiv,
            fAserialArgs,
            fCap,
            fAexternal,
            fAtext,
            fArelated,
            fileChain,
            fB1,
            fB2,
            fB3,
            global,
            fAargsText,
            fC,
            fAlias,
        ];
        object?[] states = DiagnosticSlice(corpus);
        var pairs = new List<object?>(corpus.Length * corpus.Length);
        for (int i = 0; i < corpus.Length; i++)
        {
            for (int j = 0; j < corpus.Length; j++)
            {
                pairs.Add(new object?[]
                {
                    i,
                    j,
                    AstApi.EqualDiagnostics(corpus[i], corpus[j]),
                    AstApi.EqualDiagnosticsNoRelatedInfo(corpus[i], corpus[j]),
                    Math.Sign(AstApi.CompareDiagnostics(corpus[i], corpus[j])),
                });
            }
        }

        AddCheck(
            checks,
            "file-constructors-associate",
            ReferenceEquals(fAmsg.File(), fileA1) &&
            ReferenceEquals(fAserial.File(), fileA1) &&
            ReferenceEquals(fAexternal.File(), fileA1) &&
            ReferenceEquals(fAtext.File(), fileA1) &&
            ReferenceEquals(fCap.File(), fileCapitalA) &&
            ReferenceEquals(fB1.File(), fileB) &&
            global.File() is null);
        AddCheck(
            checks,
            "file-chain-preserves-file-and-related",
            ReferenceEquals(fileChain.File(), fileA1) &&
            ReferenceEquals(fileChain.RelatedInformation(), chainBase.RelatedInformation()) &&
            fileChain.MessageChain() is { Length: 1 } &&
            ReferenceEquals(fileChain.MessageChain()![0], chainBase));
        AddCheck(
            checks,
            "file-path-compare",
            AstApi.CompareDiagnostics(global, fAserial) < 0 &&
            AstApi.CompareDiagnostics(fCap, fAserial) < 0 &&
            AstApi.EqualDiagnostics(fAserial, fAserialEquiv) &&
            !AstApi.EqualDiagnostics(fAserial, fCap));
        AddCheck(
            checks,
            "file-pathkey-ignored-by-equality",
            AstApi.EqualDiagnostics(fC, fAlias) &&
            AstApi.CompareDiagnostics(fC, fAlias) == 0);

        Diagnostic[]? emptyFileQuery = new DiagnosticsCollection().GetDiagnosticsForFile(fileA1);
        AddCheck(checks, "file-empty-query-nil", emptyFileQuery is null);

        Diagnostic eqDiag = AstApi.NewDiagnostic(
            fileA1,
            new TextRange(0, 0),
            DiagnosticMessages.CannotFindName0,
            "x");
        var collectionE = new DiagnosticsCollection();
        Diagnostic addedE = collectionE.Add(eqDiag);
        Diagnostic[]? eqQuery = collectionE.GetDiagnosticsForFile(fileA2);
        Diagnostic? eqLookup = collectionE.Lookup(AstApi.NewDiagnostic(
            fileA2,
            new TextRange(0, 0),
            DiagnosticMessages.CannotFindName0,
            "x"));
        Diagnostic[]? eqGlobal = collectionE.GetGlobalDiagnostics();
        Diagnostic[] eqAll = collectionE.GetDiagnostics();
        AddCheck(
            checks,
            "file-equivalent-sourcefile",
            ReferenceEquals(addedE, eqDiag) &&
            eqQuery is { Length: 1 } &&
            ReferenceEquals(eqQuery[0], eqDiag) &&
            ReferenceEquals(eqLookup, eqDiag) &&
            eqGlobal is null &&
            eqAll is { Length: 1 } &&
            ReferenceEquals(eqAll[0], eqDiag));
        object?[] equivalentResult =
        [
            SnapshotDiagnostics(eqQuery),
            SnapshotNullableDiagnostic(eqLookup),
            SnapshotDiagnostics(eqGlobal),
            SnapshotDiagnostics(eqAll),
        ];

        var collectionF = new DiagnosticsCollection();
        Diagnostic a1 = AstApi.NewDiagnostic(
            fileA1,
            new TextRange(10, 12),
            DiagnosticMessages.CannotFindName0,
            "x");
        Diagnostic a2 = AstApi.NewDiagnosticFromSerialized(
            fileA2,
            new TextRange(10, 12),
            2304,
            Category.Error,
            key2304,
            ["x"],
            null,
            null,
            false,
            false,
            false);
        Diagnostic cap1 = AstApi.NewDiagnosticFromSerialized(
            fileCapitalA,
            new TextRange(0, 1),
            1003,
            Category.Error,
            key1003,
            null,
            null,
            null,
            false,
            false,
            false);
        Diagnostic aEarly = AstApi.NewDiagnostic(
            fileA1,
            new TextRange(2, 4),
            DiagnosticMessages.IdentifierExpected);
        Diagnostic b1 = fB1;
        Diagnostic bEnd = fB3;
        Diagnostic globalF = AstApi.NewCompilerDiagnostic(DiagnosticMessages.IdentifierExpected);
        collectionF.Add(a1);
        collectionF.Add(bEnd);
        collectionF.Add(globalF);
        collectionF.Add(b1);
        collectionF.Add(cap1);
        Diagnostic returnedA2 = collectionF.Add(a2);
        collectionF.Add(aEarly);
        Diagnostic[]? aQuery = collectionF.GetDiagnosticsForFile(fileA2);
        Diagnostic[]? bQuery = collectionF.GetDiagnosticsForFile(fileB);
        Diagnostic[]? unknownQuery = collectionF.GetDiagnosticsForFile(
            NewSourceFile("/src/unknown.ts", "/src/unknown.ts", string.Empty));
        Diagnostic? lookupA = collectionF.Lookup(a2);
        Diagnostic? lookupCap = collectionF.Lookup(AstApi.NewDiagnosticFromSerialized(
            fileCapitalA,
            new TextRange(10, 12),
            2304,
            Category.Error,
            key2304,
            ["x"],
            null,
            null,
            false,
            false,
            false));
        Diagnostic[]? globalFQuery = collectionF.GetGlobalDiagnostics();
        Diagnostic[] allFQuery = collectionF.GetDiagnostics();
        AddCheck(
            checks,
            "file-group-dedup",
            ReferenceEquals(returnedA2, a1) && aQuery is { Length: 3 });
        AddCheck(
            checks,
            "file-group-order",
            aQuery is { Length: 3 } &&
            ReferenceEquals(aQuery[0], cap1) &&
            ReferenceEquals(aQuery[1], aEarly) &&
            ReferenceEquals(aQuery[2], a1));
        AddCheck(
            checks,
            "file-second-order",
            bQuery is { Length: 2 } &&
            ReferenceEquals(bQuery[0], b1) &&
            ReferenceEquals(bQuery[1], bEnd));
        AddCheck(checks, "file-unknown-query-nil", unknownQuery is null);
        AddCheck(checks, "file-lookup-equivalent", ReferenceEquals(lookupA, a1));
        AddCheck(checks, "file-lookup-distinct-filename-nil", lookupCap is null);
        AddCheck(
            checks,
            "file-global-excludes-files",
            globalFQuery is { Length: 1 } && ReferenceEquals(globalFQuery[0], globalF));
        AddCheck(
            checks,
            "file-all-order",
            allFQuery is { Length: 6 } &&
            ReferenceEquals(allFQuery[0], globalF) &&
            ReferenceEquals(allFQuery[1], cap1) &&
            ReferenceEquals(allFQuery[2], aEarly) &&
            ReferenceEquals(allFQuery[3], a1) &&
            ReferenceEquals(allFQuery[4], b1) &&
            ReferenceEquals(allFQuery[5], bEnd));
        object?[] groupedResult =
        [
            SnapshotDiagnostics(aQuery),
            SnapshotDiagnostics(bQuery),
            SnapshotDiagnostics(unknownQuery),
            SnapshotNullableDiagnostic(lookupA),
            SnapshotNullableDiagnostic(lookupCap),
            SnapshotDiagnostics(globalFQuery),
            SnapshotDiagnostics(allFQuery),
            ReferenceEquals(returnedA2, a1),
        ];

        var collectionG = new DiagnosticsCollection();
        collectionG.Add(fC);
        collectionG.Add(fAlias);
        Diagnostic[]? cQuery = collectionG.GetDiagnosticsForFile(fileC);
        Diagnostic[]? aliasQuery = collectionG.GetDiagnosticsForFile(fileAlias);
        Diagnostic? aliasLookup = collectionG.Lookup(AstApi.NewDiagnostic(
            fileAlias,
            new TextRange(0, 1),
            DiagnosticMessages.IdentifierExpected));
        AddCheck(
            checks,
            "file-pathkey-buckets",
            cQuery is { Length: 1 } &&
            ReferenceEquals(cQuery[0], fC) &&
            aliasQuery is { Length: 1 } &&
            ReferenceEquals(aliasQuery[0], fAlias) &&
            ReferenceEquals(aliasLookup, fAlias));
        object?[] pathKeyResult =
        [
            SnapshotDiagnostics(cQuery),
            SnapshotDiagnostics(aliasQuery),
            SnapshotNullableDiagnostic(aliasLookup),
        ];

        var collectionH = new DiagnosticsCollection();
        Diagnostic[]? hBefore = collectionH.GetDiagnosticsForFile(fileB);
        collectionH.Add(bEnd);
        Diagnostic[]? hAfterEnd = collectionH.GetDiagnosticsForFile(fileB);
        collectionH.Add(b1);
        Diagnostic[]? hAfterB1 = collectionH.GetDiagnosticsForFile(fileB);
        Diagnostic[]? hClone = collectionH.GetDiagnosticsForFile(fileB);
        AddCheck(
            checks,
            "file-sorted-cache-invalidated",
            hBefore is null &&
            hAfterEnd is { Length: 1 } &&
            ReferenceEquals(hAfterEnd[0], bEnd) &&
            hAfterB1 is { Length: 2 } &&
            ReferenceEquals(hAfterB1[0], b1) &&
            ReferenceEquals(hAfterB1[1], bEnd) &&
            hClone is { Length: 2 });
        hClone![0] = null!;
        Diagnostic[]? hAfterCloneMutation = collectionH.GetDiagnosticsForFile(fileB);
        AddCheck(
            checks,
            "file-query-clone",
            hAfterCloneMutation is { Length: 2 } && ReferenceEquals(hAfterCloneMutation[0], b1));
        object?[] cacheResult =
        [
            SnapshotDiagnostics(hBefore),
            SnapshotDiagnostics(hAfterEnd),
            SnapshotDiagnostics(hAfterB1),
            SnapshotDiagnostics(hAfterCloneMutation),
        ];

        Diagnostic setDiag = AstApi.NewCompilerDiagnostic(DiagnosticMessages.IdentifierExpected);
        setDiag.SetFile(fileB);
        Diagnostic setClone = setDiag.Clone();
        setClone.SetFile(fileCapitalA);
        Diagnostic detached = setDiag.Clone();
        detached.SetFile(null);
        AddCheck(
            checks,
            "file-setfile-and-clone",
            ReferenceEquals(setDiag.File(), fileB) &&
            ReferenceEquals(setClone.File(), fileCapitalA) &&
            detached.File() is null);

        return
        [
            states,
            pairs,
            new object?[]
            {
                equivalentResult,
                groupedResult,
                pathKeyResult,
                cacheResult,
                SnapshotDiagnostic(setDiag),
                SnapshotDiagnostic(setClone),
                SnapshotDiagnostic(detached),
            },
        ];
    }

    private static object?[] BuildCollections(
        List<object?> checks,
        Diagnostic relatedA,
        Diagnostic relatedB)
    {
        var emptyCollection = new DiagnosticsCollection();
        Diagnostic[]? emptyGlobal = emptyCollection.GetGlobalDiagnostics();
        Diagnostic[] emptyAll = emptyCollection.GetDiagnostics();
        AddCheck(checks, "empty-global-nil", emptyGlobal is null);
        AddCheck(checks, "empty-all-non-nil", emptyAll is not null && emptyAll.Length == 0);

        Diagnostic first = AstApi.NewCompilerDiagnostic(DiagnosticMessages.CannotFindName0, "x")
            .AddRelatedInfo(AstApi.NewCompilerDiagnostic(DiagnosticMessages.X0IsDeclaredHere, "first"));
        Diagnostic second = AstApi.NewCompilerDiagnostic(DiagnosticMessages.CannotFindName0, "x")
            .AddRelatedInfo(AstApi.NewCompilerDiagnostic(DiagnosticMessages.X0IsDeclaredHere, "first"));
        Diagnostic different = AstApi.NewCompilerDiagnostic(DiagnosticMessages.CannotFindName0, "x")
            .AddRelatedInfo(AstApi.NewCompilerDiagnostic(DiagnosticMessages.X0IsDeclaredHere, "second"));
        var collectionA = new DiagnosticsCollection();
        Diagnostic returnedFirst = collectionA.Add(first);
        Diagnostic returnedSecond = collectionA.Add(second);
        Diagnostic returnedDifferent = collectionA.Add(different);
        AddCheck(
            checks,
            "collection-dedup-returns-first",
            ReferenceEquals(returnedFirst, first) && ReferenceEquals(returnedSecond, first));
        AddCheck(checks, "collection-distinct-returned", ReferenceEquals(returnedDifferent, different));
        returnedSecond.AddRelatedInfo(AstApi.NewCompilerDiagnostic(DiagnosticMessages.X0IsDeclaredHere, "third"));
        Diagnostic[]? globalA = collectionA.GetGlobalDiagnostics();
        AddCheck(checks, "collection-a-count", globalA is { Length: 2 });
        AddCheck(checks, "collection-a-canonical-mutated", first.RelatedInformation() is { Length: 2 });
        DiagnosisLookup(checks, collectionA, first);
        object?[] testA =
        [
            DiagnosticSlice(globalA),
            DiagnosticSlice(collectionA.GetDiagnostics()),
        ];

        Diagnostic adHocFirst = AstApi.NewCompilerDiagnostic(DiagnosticMessages.NewAdHocMessage("first"));
        Diagnostic adHocSecond = AstApi.NewCompilerDiagnostic(DiagnosticMessages.NewAdHocMessage("second"));
        Diagnostic adHocFirstCopy = AstApi.NewCompilerDiagnostic(DiagnosticMessages.NewAdHocMessage("first"));
        var collectionB = new DiagnosticsCollection();
        collectionB.Add(adHocFirst);
        collectionB.Add(adHocSecond);
        Diagnostic adHocCanonical = collectionB.Add(adHocFirstCopy);
        Diagnostic[]? globalB = collectionB.GetGlobalDiagnostics();
        AddCheck(
            checks,
            "collection-adhoc-canonical",
            ReferenceEquals(adHocCanonical, adHocFirst) && globalB is { Length: 2 });
        object?[] testB = [DiagnosticSlice(globalB)];

        Diagnostic d2 = AstApi.NewDiagnosticFromSerialized(null,
            new TextRange(100, 105),
            1003,
            Category.Error,
            DiagnosticMessages.IdentifierExpected.Key,
            ["b"],
            null,
            null,
            false,
            false,
            false);
        Diagnostic d1 = AstApi.NewDiagnosticFromSerialized(null,
            new TextRange(100, 105),
            1003,
            Category.Error,
            DiagnosticMessages.IdentifierExpected.Key,
            ["a"],
            null,
            null,
            false,
            false,
            false);
        Diagnostic d3 = AstApi.NewCompilerDiagnostic(DiagnosticMessages.IdentifierExpected);
        Diagnostic d4 = AstApi.NewDiagnosticFromSerialized(null,
            TextRange.UndefinedTextRange(),
            1003,
            Category.Error,
            DiagnosticMessages.IdentifierExpected.Key,
            null,
            null,
            null,
            false,
            false,
            false);
        var collectionC = new DiagnosticsCollection();
        collectionC.Add(d2);
        collectionC.Add(d1);
        Diagnostic returnedD3 = collectionC.Add(d3);
        Diagnostic returnedD4 = collectionC.Add(d4);
        Diagnostic[]? globalC = collectionC.GetGlobalDiagnostics();
        AddCheck(
            checks,
            "collection-collision-canonical",
            ReferenceEquals(returnedD3, d3) && ReferenceEquals(returnedD4, d3) && globalC is { Length: 3 });
        object?[] testC = [DiagnosticSlice(globalC)];

        Diagnostic stable1 = AstApi.NewDiagnosticFromSerialized(null,
            new TextRange(200, 201),
            1003,
            Category.Error,
            DiagnosticMessages.IdentifierExpected.Key,
            null,
            null,
            [relatedA],
            true,
            false,
            false);
        Diagnostic stable2 = AstApi.NewDiagnosticFromSerialized(null,
            new TextRange(200, 201),
            1003,
            Category.Error,
            DiagnosticMessages.IdentifierExpected.Key,
            null,
            null,
            [relatedB],
            false,
            true,
            false);
        var collectionD = new DiagnosticsCollection();
        collectionD.Add(stable1);
        collectionD.Add(stable2);
        stable1.SetRelatedInfo(null);
        stable2.SetRelatedInfo(null);
        Diagnostic[]? globalD = collectionD.GetGlobalDiagnostics();
        AddCheck(
            checks,
            "collection-stable-equal-pair",
            AstApi.EqualDiagnostics(stable1, stable2) && AstApi.CompareDiagnostics(stable1, stable2) == 0);
        AddCheck(
            checks,
            "collection-stable-insertion-order",
            globalD is { Length: 2 } &&
            ReferenceEquals(globalD[0], stable1) &&
            ReferenceEquals(globalD[1], stable2));
        object?[] testD = [DiagnosticSlice(globalD)];

        return
        [
            new object?[] { emptyGlobal is null, true, emptyAll?.Length ?? -1 },
            testA,
            testB,
            testC,
            testD,
        ];
    }

    private static void DiagnosisLookup(List<object?> checks, DiagnosticsCollection collection, Diagnostic first)
    {
        Diagnostic lookupCopy = AstApi.NewCompilerDiagnostic(DiagnosticMessages.CannotFindName0, "x")
            .AddRelatedInfo(AstApi.NewCompilerDiagnostic(DiagnosticMessages.X0IsDeclaredHere, "first"))
            .AddRelatedInfo(AstApi.NewCompilerDiagnostic(DiagnosticMessages.X0IsDeclaredHere, "third"));
        Diagnostic? found = collection.Lookup(lookupCopy);
        Diagnostic? missing = collection.Lookup(AstApi.NewCompilerDiagnostic(DiagnosticMessages.CannotFindName0, "x"));
        AddCheck(checks, "collection-lookup-canonical", ReferenceEquals(found, first));
        AddCheck(checks, "collection-lookup-missing", missing is null);
    }

    private static void AddCheck(List<object?> checks, string name, bool condition)
    {
        checks.Add(new object?[] { name, condition });
        if (!condition)
        {
            throw new InvalidDataException("C# verification check failed: " + name);
        }
    }

    private static object?[] SnapshotDiagnostic(Diagnostic diagnostic)
    {
        return
        [
            diagnostic.Pos(),
            diagnostic.End(),
            diagnostic.Len(),
            diagnostic.Code(),
            (int)diagnostic.Category(),
            Base64(diagnostic.Source()),
            Base64(diagnostic.MessageText()),
            Base64(diagnostic.MessageKey().Value),
            SnapshotStrings(diagnostic.MessageArgs()),
            SnapshotDiagnostics(diagnostic.MessageChain()),
            SnapshotDiagnostics(diagnostic.RelatedInformation()),
            diagnostic.ReportsUnnecessary(),
            diagnostic.ReportsDeprecated(),
            diagnostic.SkippedOnNoEmit(),
            SnapshotRepopulateInfo(diagnostic.RepopulateInfo()),
            Base64(diagnostic.Localize(null)),
            Base64(diagnostic.ToString()),
            SnapshotFile(diagnostic.File()),
        ];
    }

    private static object?[]? SnapshotNullableDiagnostic(Diagnostic? diagnostic)
    {
        return diagnostic is null ? null : SnapshotDiagnostic(diagnostic);
    }

    private static object? SnapshotFile(SourceFile? file)
    {
        if (file is null)
        {
            return null;
        }

        return new object?[]
        {
            Base64(file.FileName.AsString()),
            Base64(file.PathKey.AsString()),
            Base64(file.Text),
        };
    }

    private static SourceFile NewSourceFile(string fileName, string pathKey, string text)
    {
        var factory = new NodeFactory();
        return factory.NewSourceFile(
                new SourceFileParseOptions
                {
                    FileName = new RootedFilePath(fileName),
                    PathKey = new PathKey(pathKey),
                },
                text,
                null,
                null)
            .AsSourceFile();
    }

    private static object? SnapshotStrings(string[]? values)
    {
        if (values is null)
        {
            return null;
        }

        var result = new object?[values.Length];
        for (int i = 0; i < values.Length; i++)
        {
            result[i] = Base64(values[i]);
        }

        return result;
    }

    private static object? SnapshotDiagnostics(Diagnostic[]? diagnostics)
    {
        if (diagnostics is null)
        {
            return null;
        }

        var result = new object?[diagnostics.Length];
        for (int i = 0; i < diagnostics.Length; i++)
        {
            result[i] = SnapshotDiagnostic(diagnostics[i]);
        }

        return result;
    }

    private static object?[] DiagnosticSlice(Diagnostic[]? diagnostics)
    {
        if (diagnostics is null)
        {
            throw new InvalidDataException("Expected a non-null diagnostic slice.");
        }

        var result = new object?[diagnostics.Length];
        for (int i = 0; i < diagnostics.Length; i++)
        {
            result[i] = SnapshotDiagnostic(diagnostics[i]);
        }

        return result;
    }

    private static object? SnapshotRepopulateInfo(RepopulateDiagnosticInfo? info)
    {
        if (info is null)
        {
            return null;
        }

        return new object?[]
        {
            (int)info.Kind,
            Base64(info.ModuleReference),
            (int)info.Mode,
            Base64(info.PackageName),
        };
    }

    private static string Base64(string value)
    {
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(value));
    }

    private static string SerializeSnapshot(Diagnostic diagnostic)
    {
        return JsonSerializer.Serialize(SnapshotDiagnostic(diagnostic), JsonOptions);
    }

    private static int FirstDifference(string left, string right)
    {
        int length = Math.Min(left.Length, right.Length);
        for (int i = 0; i < length; i++)
        {
            if (left[i] != right[i])
            {
                return i;
            }
        }

        return length;
    }

    private static string Clip(string value, int index)
    {
        const int radius = 180;
        int start = Math.Max(0, index - radius);
        int length = Math.Min(value.Length - start, radius * 2);
        return value.Substring(start, length);
    }
}
