// Apache-2.0 modifications
// Ported from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/ast/diagnostic.go and internal/ast/diagnostic_test.go.
// Offline differential verifier against the pinned upstream Go package.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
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
            int pairCount = corpusCount * corpusCount;
            Console.WriteLine(
                $"PASS {corpusCount} diagnostic snapshots, {pairCount} equality/order pairs, " +
                "mutation/clone checks, and fileless collection checks match upstream Go.");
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

        Diagnostic mut = AstApi.NewDiagnostic(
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
        ];
    }

    private static Diagnostic[] BuildCorpus()
    {
        Diagnostic relatedA = AstApi.NewCompilerDiagnostic(DiagnosticMessages.IdentifierExpected);
        Diagnostic relatedB = AstApi.NewCompilerDiagnostic(DiagnosticMessages.X0IsDeclaredHere, "beta");
        Diagnostic chainInner = AstApi.NewCompilerDiagnostic(DiagnosticMessages.CannotFindName0, "inner")
            .AddRelatedInfo(relatedA);
        Diagnostic chainSameCodeOtherLoc = AstApi.NewDiagnostic(
            new TextRange(200, 201),
            DiagnosticMessages.IdentifierExpected);
        Diagnostic chainArgA = AstApi.NewCompilerDiagnostic(DiagnosticMessages.X0Expected, "a");
        Diagnostic chainArgB = AstApi.NewCompilerDiagnostic(DiagnosticMessages.X0Expected, "b");
        Diagnostic chainNested = AstApi.NewCompilerDiagnostic(DiagnosticMessages.CannotFindName0, "n")
            .AddMessageChain(AstApi.NewCompilerDiagnostic(DiagnosticMessages.X0Expected, "x"));
        Diagnostic baseChain = AstApi.NewDiagnostic(
                new TextRange(70, 80),
                DiagnosticMessages.CannotFindName0,
                "base")
            .SetRelatedInfo([relatedA]);
        Key key1007 = DiagnosticMessages.TheParserExpectedToFindA1ToMatchThe0TokenHere.Key;
        Key key1003 = DiagnosticMessages.IdentifierExpected.Key;

        return
        [
            AstApi.NewDiagnostic(new TextRange(5, 10), DiagnosticMessages.CannotFindName0, "x", 42, true, false),
            AstApi.NewCompilerDiagnostic(DiagnosticMessages.IdentifierExpected),
            AstApi.NewDiagnostic(new TextRange(20, 22), DiagnosticMessages.X0IsDeclaredButItsValueIsNeverRead, "unused"),
            AstApi.NewDiagnostic(new TextRange(23, 27), DiagnosticMessages.X0IsDeprecated, "old"),
            AstApi.NewDiagnosticFromText(
                new TextRange(30, 34),
                -1,
                Category.Error,
                "ad hoc α",
                null,
                null,
                false,
                false),
            AstApi.NewDiagnosticFromText(
                new TextRange(35, 39),
                77,
                Category.Warning,
                "custom text",
                Array.Empty<Diagnostic>(),
                Array.Empty<Diagnostic>(),
                true,
                true),
            AstApi.NewDiagnosticFromSerialized(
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
            AstApi.NewDiagnosticFromSerialized(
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
            AstApi.NewDiagnosticFromSerialized(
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
            AstApi.NewExternalDiagnostic(new TextRange(60, 61), "vue", Category.Warning, 1001, "mapper warning α"),
            AstApi.NewExternalDiagnostic(new TextRange(60, 61), "vue", Category.Warning, 1001, "mapper warning β"),
            AstApi.NewExternalDiagnostic(new TextRange(60, 61), "svelte", Category.Warning, 1001, "mapper warning α"),
            AstApi.NewExternalDiagnostic(new TextRange(60, 61), "vue", Category.Error, 1001, "mapper warning α"),
            AstApi.NewDiagnosticChain(baseChain, DiagnosticMessages.X0Expected, "end"),
            AstApi.NewDiagnosticChain(
                null,
                DiagnosticMessages.TheParserExpectedToFindA1ToMatchThe0TokenHere,
                "{",
                "}"),
            AstApi.NewDiagnosticFromText(new TextRange(90, 92), -1, Category.Error, "A\uE000", null, null, false, false),
            AstApi.NewDiagnosticFromText(new TextRange(90, 92), -1, Category.Error, "A\U00010000", null, null, false, false),
            AstApi.NewDiagnosticFromSerialized(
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
            AstApi.NewDiagnosticFromSerialized(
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
            AstApi.NewDiagnosticFromSerialized(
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
            AstApi.NewDiagnosticFromSerialized(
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
            AstApi.NewDiagnosticFromSerialized(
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
            AstApi.NewDiagnosticFromSerialized(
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
            AstApi.NewDiagnosticFromSerialized(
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
            AstApi.NewDiagnosticFromSerialized(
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
            AstApi.NewDiagnosticFromSerialized(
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
            AstApi.NewDiagnosticFromSerialized(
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
            AstApi.NewDiagnostic(new TextRange(int.MinValue, int.MaxValue), DiagnosticMessages.IdentifierExpected),
            AstApi.NewDiagnostic(new TextRange(0, 0), DiagnosticMessages.IdentifierExpected),
            AstApi.NewDiagnosticFromText(new TextRange(30, 34), -1, Category.Error, "ad hoc α", null, null, false, false),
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

        Diagnostic d2 = AstApi.NewDiagnosticFromSerialized(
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
        Diagnostic d1 = AstApi.NewDiagnosticFromSerialized(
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
        Diagnostic d4 = AstApi.NewDiagnosticFromSerialized(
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

        Diagnostic stable1 = AstApi.NewDiagnosticFromSerialized(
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
        Diagnostic stable2 = AstApi.NewDiagnosticFromSerialized(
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
        ];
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
