// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/compiler/program.go,
// .reference/TypeScript/tsc/internal/checker/checker.go, and
// .reference/TypeScript/tsc/internal/ast/diagnostic.go.
// Apache-2.0 modifications: offline differential and boundary verifier for the preview
// public single-file source checker, including real Program/Binder identity checks.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Public.Checking;
using CheckerType = TypeScriptCS.Checker.Checker;
using CheckerValueType = TypeScriptCS.Checker.Type;
using ProgramType = TypeScriptCS.Checker.Program;
using TypeFlags = TypeScriptCS.Checker.TypeFlags;

namespace PublicCheckVerifier;

internal sealed record OracleRequest(string Id, string Root, string Config);

internal sealed record OracleResponse(string Id, string Error, string[] Lines);

internal sealed record CheckCase(
    string Id,
    string Source,
    SourceCheckStatus ExpectedStatus,
    bool CompareExactly,
    string? ExpectedGoStatus);

internal sealed record CSharpCaseResult(SourceCheckStatus Status, string[] Lines);

internal static class Program
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = false,
    };

    private const string StrictConfig = """
        {
          "compilerOptions": {
            "noLib": true,
            "strict": true,
            "target": "es2022",
            "module": "esnext",
            "moduleResolution": "bundler",
            "types": []
          },
          "files": ["src/main.ts"]
        }
        """;

    private static async Task<int> Main(string[] args)
    {
        try
        {
            Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            string repositoryRoot = FindRepositoryRoot();
            string upstreamInternal = ParseArguments(repositoryRoot, args);
            string upstreamRoot = Directory.GetParent(upstreamInternal)?.FullName
                ?? throw new DirectoryNotFoundException("Upstream internal directory has no parent.");

            CheckCase[] cases = BuildCases();
            string temporaryDirectory = Path.Combine(
                Path.GetTempPath(),
                "tscs-publiccheck-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
            Directory.CreateDirectory(temporaryDirectory);
            try
            {
                var requests = new List<OracleRequest>(cases.Length);
                var csharpResults = new List<CSharpCaseResult>(cases.Length);
                foreach (CheckCase item in cases)
                {
                    string projectRoot = CreateFixture(
                        Path.Combine(temporaryDirectory, "cases", item.Id),
                        item.Source);
                    requests.Add(new OracleRequest(
                        item.Id,
                        projectRoot.Replace('\\', '/'),
                        "tsconfig.json"));
                    csharpResults.Add(RunCSharp(item.Source));
                }

                List<OracleResponse> goResults = await RunGoOracleAsync(
                    repositoryRoot,
                    upstreamInternal,
                    upstreamRoot,
                    temporaryDirectory,
                    requests);
                int comparedDiagnostics = CompareResults(cases, csharpResults, goResults);
                int boundaryChecks = VerifyBoundaryBehavior(temporaryDirectory);

                Console.WriteLine(FormattableString.Invariant(
                    $"PASS public checking API ({cases.Length} real Go Program cases, {comparedDiagnostics} differential diagnostics, {boundaryChecks} boundary/contract checks, real Binder/Program identity)"));
                return 0;
            }
            finally
            {
                TryDeleteDirectory(temporaryDirectory);
            }
        }
        catch (Exception exception) when (
            exception is ArgumentException
            or InvalidDataException
            or IOException
            or InvalidOperationException
            or NotSupportedException
            or TimeoutException
            or UnauthorizedAccessException)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static CheckCase[] BuildCases() =>
    [
        new(
            "empty-source",
            string.Empty,
            SourceCheckStatus.Succeeded,
            CompareExactly: true,
            ExpectedGoStatus: null),
        new(
            "valid-annotated-locals",
            "let text: string = \"ok\";\n" +
            "const count: number = 42;\n" +
            "let flag: boolean = true;\n" +
            "let large: bigint = 1n;\n" +
            "let union: string | number = \"value\";\n" +
            "let nullable: string | null = null;\n" +
            "let truth: true = true;\n",
            SourceCheckStatus.Succeeded,
            CompareExactly: true,
            ExpectedGoStatus: null),
        new(
            "primitive-mismatches",
            "let first: string = 42;\n" +
            "let second: number = \"text\";\n" +
            "let third: boolean = \"yes\";\n" +
            "let fourth: bigint = 1;\n" +
            "let fifth: false = true;\n",
            SourceCheckStatus.SemanticErrors,
            CompareExactly: true,
            ExpectedGoStatus: null),
        new(
            "literal-assignment-errors",
            "let first: \"yes\" | \"no\" = \"yess\";\n" +
            "let second: 1 | 2 = 3;\n" +
            "let third: string | number = true;\n",
            SourceCheckStatus.SemanticErrors,
            CompareExactly: true,
            ExpectedGoStatus: null),
        new(
            "utf8-diagnostic-ranges",
            "// 中文注释😀\n" +
            "let 正确: string = \"🦀\";\n" +
            "let 值: number = \"错误\";\n" +
            "let counter: boolean = 123;\n",
            SourceCheckStatus.SemanticErrors,
            CompareExactly: true,
            ExpectedGoStatus: null),
        new(
            "binder-redeclaration",
            "let duplicate: number = 1;\n" +
            "let duplicate: string = \"a\";\n",
            SourceCheckStatus.SemanticErrors,
            CompareExactly: true,
            ExpectedGoStatus: null),
        new(
            "supported-expressions",
            "let goodParenthesized: number = (1);\n" +
            "let badParenthesized: string = (42);\n" +
            "let goodUnary: -1 = -1;\n" +
            "let goodConditional: string = true ? \"yes\" : \"no\";\n",
            SourceCheckStatus.SemanticErrors,
            CompareExactly: true,
            ExpectedGoStatus: null),
        new(
            "empty-statements-and-unicode-comments",
            ";\n// 注释😀\nconst answer: number = 42;\n;\n",
            SourceCheckStatus.Succeeded,
            CompareExactly: true,
            ExpectedGoStatus: null),
        new(
            "syntax-missing-expression",
            "let value: number = ;\nlet other: string = \"ok\";\n",
            SourceCheckStatus.SyntaxErrors,
            CompareExactly: true,
            ExpectedGoStatus: null),
        new(
            "syntax-unterminated-string",
            "const value: string = \"🦀",
            SourceCheckStatus.SyntaxErrors,
            CompareExactly: true,
            ExpectedGoStatus: null),
        new(
            "syntax-precedes-unsupported",
            "function broken( {\n",
            SourceCheckStatus.SyntaxErrors,
            CompareExactly: true,
            ExpectedGoStatus: null),
        new(
            "valid-unannotated-locals",
            "let x = 1;\n" +
            "const y = \"a\";\n" +
            "let template = `v${1}`;\n" +
            "const nullable = null;\n",
            SourceCheckStatus.Succeeded,
            CompareExactly: true,
            ExpectedGoStatus: null),
        new(
            "boundary-noimplicitany-auto-type-empty",
            "let x;\n",
            SourceCheckStatus.Unsupported,
            CompareExactly: false,
            ExpectedGoStatus: "success"),
        new(
            "boundary-noimplicitany-auto-type-null",
            "let x = null;\n",
            SourceCheckStatus.Unsupported,
            CompareExactly: false,
            ExpectedGoStatus: "success"),
        new(
            "boundary-noimplicitany-auto-type-undefined",
            "let x = undefined;\n",
            SourceCheckStatus.Unsupported,
            CompareExactly: false,
            ExpectedGoStatus: "success"),
        new(
            "boundary-noimplicitany-auto-array",
            "let x = [];\n",
            SourceCheckStatus.Unsupported,
            CompareExactly: false,
            ExpectedGoStatus: "success"),
        new(
            "boundary-function-declaration",
            "function f(): void {}\nlet x: number = 1;\n",
            SourceCheckStatus.Unsupported,
            CompareExactly: false,
            ExpectedGoStatus: "success"),
        new(
            "boundary-var-declaration",
            "var x: number = \"bad\";\n",
            SourceCheckStatus.Unsupported,
            CompareExactly: false,
            ExpectedGoStatus: "semantic"),
        new(
            "boundary-export-modifier",
            "export let x: number = 1;\n",
            SourceCheckStatus.Unsupported,
            CompareExactly: false,
            ExpectedGoStatus: "success"),
        new(
            "boundary-ts-ignore-directive",
            "// @ts-ignore\nlet x: number = \"bad\";\n",
            SourceCheckStatus.Unsupported,
            CompareExactly: false,
            ExpectedGoStatus: "success"),
        new(
            "boundary-ts-nocheck-directive",
            "// @ts-nocheck\nconst x: number = true;\n",
            SourceCheckStatus.Unsupported,
            CompareExactly: false,
            ExpectedGoStatus: "success"),
        new(
            "boundary-ts-check-directive",
            "// @ts-check\nconst x: number = 1;\n",
            SourceCheckStatus.Unsupported,
            CompareExactly: false,
            ExpectedGoStatus: "success"),
        new(
            "boundary-jsdoc",
            "/** docs */\nlet x: number = 1;\n",
            SourceCheckStatus.Succeeded,
            CompareExactly: true,
            ExpectedGoStatus: null),
        new(
            "jsdoc-inline-links",
            "/** See {@link x}, {@linkcode x}, and {@linkplain x}. */\n" +
            "let x: number = 1;\n",
            SourceCheckStatus.Succeeded,
            CompareExactly: true,
            ExpectedGoStatus: null),
        new(
            "jsdoc-tags",
            "/**\n" +
            " * @type {number}\n" +
            " * @see {@link x}\n" +
            " */\n" +
            "let x: number = 1;\n",
            SourceCheckStatus.Succeeded,
            CompareExactly: true,
            ExpectedGoStatus: null),
        new(
            "boundary-triple-slash-reference",
            "/// <reference path=\"./missing.ts\" />\nlet x: number = 1;\n",
            SourceCheckStatus.Unsupported,
            CompareExactly: false,
            ExpectedGoStatus: "semantic"),
        new(
            "boundary-semantic-before-unsupported",
            "let bad: number = \"x\";\nfunction f(): void {}\n",
            SourceCheckStatus.Unsupported,
            CompareExactly: false,
            ExpectedGoStatus: "semantic"),
        new(
            "boundary-object-literal-expression",
            "let value: string = { nested: 1 };\n",
            SourceCheckStatus.Unsupported,
            CompareExactly: false,
            ExpectedGoStatus: "semantic"),
    ];

    private static string CreateFixture(string projectRoot, string source)
    {
        Directory.CreateDirectory(projectRoot);
        string sourceDirectory = Path.Combine(projectRoot, "src");
        Directory.CreateDirectory(sourceDirectory);
        File.WriteAllText(
            Path.Combine(projectRoot, "tsconfig.json"),
            StrictConfig,
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        File.WriteAllText(
            Path.Combine(sourceDirectory, "main.ts"),
            source,
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return projectRoot;
    }

    private static CSharpCaseResult RunCSharp(string source)
    {
        SourceCheckResult result = SourceChecker.CheckSourceFile(
            source,
            "/__publiccheck__/src/main.ts",
            ScriptKind.TS);
        var lines = new List<string>();
        Emit(lines, "status", ToGoStatus(result.Status));
        EmitInt(lines, "diagnostics.count", result.Diagnostics.Count);
        for (int index = 0; index < result.Diagnostics.Count; index++)
        {
            SourceCheckDiagnostic diagnostic = result.Diagnostics[index];
            string prefix = "diagnostic." + index.ToString(CultureInfo.InvariantCulture);
            Emit(lines, prefix + ".code", diagnostic.Code?.ToString(CultureInfo.InvariantCulture) ?? "none");
            EmitInt(lines, prefix + ".category", (int)diagnostic.Category);
            EmitInt(lines, prefix + ".pos", diagnostic.Range.Pos);
            EmitInt(lines, prefix + ".end", diagnostic.Range.End);
            Emit(lines, prefix + ".message", diagnostic.Message);
            EmitInt(lines, prefix + ".related.count", diagnostic.RelatedInformation.Count);
            for (int relatedIndex = 0; relatedIndex < diagnostic.RelatedInformation.Count; relatedIndex++)
            {
                SourceCheckDiagnostic related = diagnostic.RelatedInformation[relatedIndex];
                string relatedPrefix = prefix + ".related." +
                    relatedIndex.ToString(CultureInfo.InvariantCulture);
                Emit(lines, relatedPrefix + ".code", related.Code?.ToString(CultureInfo.InvariantCulture) ?? "none");
                EmitInt(lines, relatedPrefix + ".category", (int)related.Category);
                EmitInt(lines, relatedPrefix + ".pos", related.Range.Pos);
                EmitInt(lines, relatedPrefix + ".end", related.Range.End);
                Emit(lines, relatedPrefix + ".message", related.Message);
            }
        }

        return new CSharpCaseResult(result.Status, lines.ToArray());
    }

    private static int CompareResults(
        IReadOnlyList<CheckCase> cases,
        IReadOnlyList<CSharpCaseResult> csharpResults,
        IReadOnlyList<OracleResponse> goResults)
    {
        if (cases.Count != csharpResults.Count || cases.Count != goResults.Count)
        {
            throw new InvalidDataException("Case result counts differ.");
        }

        int comparedDiagnostics = 0;
        for (int index = 0; index < cases.Count; index++)
        {
            CheckCase item = cases[index];
            CSharpCaseResult csharp = csharpResults[index];
            OracleResponse go = goResults[index];
            Check(string.Equals(item.Id, go.Id, StringComparison.Ordinal), "Go response id mismatch.");
            Check(go.Error.Length == 0, $"Go oracle error in '{item.Id}': {go.Error}");
            Check(
                csharp.Status == item.ExpectedStatus,
                $"{item.Id}: expected C# status {item.ExpectedStatus}, got {csharp.Status}.");

            string actualGoStatus = ReadStatus(go.Lines, item.Id);
            if (item.ExpectedGoStatus is not null)
            {
                Check(
                    string.Equals(actualGoStatus, item.ExpectedGoStatus, StringComparison.Ordinal),
                    $"{item.Id}: expected Go status {item.ExpectedGoStatus}, got {actualGoStatus}.");
            }
            else
            {
                Check(
                    string.Equals(actualGoStatus, ToGoStatus(item.ExpectedStatus), StringComparison.Ordinal),
                    $"{item.Id}: Go status {actualGoStatus} did not match {ToGoStatus(item.ExpectedStatus)}.");
            }

            if (item.CompareExactly)
            {
                Check(csharp.Lines.Length == go.Lines.Length, $"{item.Id}: snapshot line counts differ.");
                for (int lineIndex = 0; lineIndex < csharp.Lines.Length; lineIndex++)
                {
                    Check(
                        string.Equals(csharp.Lines[lineIndex], go.Lines[lineIndex], StringComparison.Ordinal),
                        $"{item.Id}: line {lineIndex + 1} differs.\n" +
                        $"C#: {csharp.Lines[lineIndex]}\nGo: {go.Lines[lineIndex]}");
                }

                comparedDiagnostics += CountDiagnostics(go.Lines);
            }
        }

        return comparedDiagnostics;
    }

    private static int CountDiagnostics(string[] lines)
    {
        foreach (string line in lines)
        {
            if (line.StartsWith("diagnostics.count\t", StringComparison.Ordinal))
            {
                return int.Parse(line[(line.IndexOf('\t') + 1)..], CultureInfo.InvariantCulture);
            }
        }

        throw new InvalidDataException("Diagnostic count was not emitted.");
    }

    private static string ReadStatus(string[] lines, string id)
    {
        foreach (string line in lines)
        {
            if (line.StartsWith("status\t", StringComparison.Ordinal))
            {
                return line[(line.IndexOf('\t') + 1)..];
            }
        }

        throw new InvalidDataException($"Go oracle emitted no status for '{id}'.");
    }

    private static int VerifyBoundaryBehavior(string temporaryDirectory)
    {
        int checks = 0;
        void BoundaryCheck(bool condition, string message)
        {
            Check(condition, message);
            checks++;
        }

        SourceCheckResult javascript = SourceChecker.CheckSourceFile(
            "const answer = 1;",
            "/__publiccheck__/script.js",
            ScriptKind.JS);
        BoundaryCheck(javascript.Status == SourceCheckStatus.Unsupported, "JavaScript must be unsupported.");
        BoundaryCheck(javascript.HasUnsupportedFeatures && !javascript.Succeeded, "Unsupported must not succeed.");
        BoundaryCheck(javascript.Diagnostics.Count == 1, "JavaScript should emit one unsupported diagnostic.");
        BoundaryCheck(javascript.Diagnostics[0].Kind == SourceCheckDiagnosticKind.Unsupported, "Wrong JS diagnostic kind.");
        BoundaryCheck(javascript.Diagnostics[0].Code is null, "Unsupported diagnostic must not invent a TS code.");
        BoundaryCheck(
            javascript.Diagnostics[0].Range == new TextRange(0, Encoding.UTF8.GetByteCount("const answer = 1;")),
            "Unsupported script kind range must cover the source.");
        BoundaryCheck(javascript.ProductionSourceFile is null && javascript.ProductionChecker is null, "JS must not bind.");

        SourceCheckResult unicodePath = SourceChecker.CheckSourceFile(
            "let 名字: number = 1;",
            "/__publiccheck__/目录/名字.ts",
            ScriptKind.TS);
        BoundaryCheck(
            unicodePath.Succeeded && unicodePath.FileName == "/__publiccheck__/目录/名字.ts",
            "UTF-8 virtual file names must round-trip through the in-memory project.");

        SourceCheckResult success = SourceChecker.CheckSourceFile(
            "const answer: number = 42;\n",
            "/__publiccheck__/pipeline.ts",
            ScriptKind.TS);
        BoundaryCheck(success.Succeeded && success.Diagnostics.Count == 0, "Valid source must succeed.");
        SourceFile? productionFile = success.ProductionSourceFile;
        CheckerType? productionChecker = success.ProductionChecker;
        BoundaryCheck(productionFile is not null && productionFile.IsBound(), "Success must use a bound SourceFile.");
        BoundaryCheck(productionChecker is not null, "Success must retain its real checker for the friend check.");
        BoundaryCheck(productionFile!.Locals.Len() > 0, "The real Binder must populate locals.");
        ProgramType? productionProgram = productionChecker!.Program;
        BoundaryCheck(productionProgram is not null, "Checker must belong to a real Program.");
        BoundaryCheck(
            productionProgram!.SourceFiles().Length == 1 &&
            ReferenceEquals(productionProgram.SourceFiles()[0], productionFile),
            "Checker Program must own the returned SourceFile.");
        BoundaryCheck(
            productionChecker.FileIndexMap.TryGetValue(productionFile, out int fileIndex) && fileIndex == 0,
            "Checker file index map must contain the Program SourceFile.");

        SourceCheckResult inferredLocals = SourceChecker.CheckSourceFile(
            "let x = 1;\nconst y = \"a\";\n",
            "/__publiccheck__/inferred.ts",
            ScriptKind.TS);
        BoundaryCheck(
            inferredLocals.Succeeded && inferredLocals.Diagnostics.Count == 0,
            "Strict noImplicitAny ordinary initialized locals must check successfully.");
        SourceFile? inferredFile = inferredLocals.ProductionSourceFile;
        CheckerType? inferredChecker = inferredLocals.ProductionChecker;
        BoundaryCheck(
            inferredFile is not null && inferredChecker is not null && inferredChecker.NoImplicitAny,
            "Inferred-locals check must retain its real strict checker.");
        Symbol? xSymbol = inferredFile?.Locals.Get("x");
        Symbol? ySymbol = inferredFile?.Locals.Get("y");
        BoundaryCheck(xSymbol is not null && ySymbol is not null, "Inferred locals must be bound.");
        CheckerValueType xType = inferredChecker!.GetTypeOfSymbol(xSymbol!);
        CheckerValueType yType = inferredChecker.GetTypeOfSymbol(ySymbol!);
        BoundaryCheck(
            (xType.Flags() & TypeFlags.Number) != 0 && ReferenceEquals(xType, inferredChecker.NumberType),
            "Strict noImplicitAny let x = 1 must infer number.");
        BoundaryCheck(
            (yType.Flags() & TypeFlags.StringLiteral) != 0 &&
            yType.AsLiteralType().ToString() == "\"a\"" &&
            ReferenceEquals(inferredChecker.ValueSymbolLinks.TryGet(ySymbol!)?.ResolvedType, yType),
            "Strict noImplicitAny const y = \"a\" must preserve its cached fresh literal type.");

        (string Source, string ExpectedToken)[] noImplicitAnyBoundaries =
        [
            ("let x;\n", "AutoType"),
            ("let x = null;\n", "AutoType"),
            ("let x = (null);\n", "AutoType"),
            ("let x = undefined;\n", "AutoType"),
            ("let x = [];\n", "AutoArrayType"),
            ("const x = [];\n", "AutoArrayType"),
        ];
        for (int index = 0; index < noImplicitAnyBoundaries.Length; index++)
        {
            (string source, string expectedToken) = noImplicitAnyBoundaries[index];
            SourceCheckResult unsupported = SourceChecker.CheckSourceFile(
                source,
                $"/__publiccheck__/noimplicitany-{index}.ts",
                ScriptKind.TS);
            BoundaryCheck(unsupported.Status == SourceCheckStatus.Unsupported, "noImplicitAny auto branches must be unsupported.");
            SourceCheckDiagnostic unsupportedDiagnostic = unsupported.Diagnostics[^1];
            BoundaryCheck(
                unsupportedDiagnostic.Kind == SourceCheckDiagnosticKind.Unsupported &&
                unsupportedDiagnostic.Code is null &&
                unsupportedDiagnostic.Message.Contains(expectedToken, StringComparison.Ordinal),
                $"noImplicitAny boundary must identify {expectedToken}.");
        }

        SourceCheckResult syntax = SourceChecker.CheckSourceFile(
            "let value: number = ;\nlet other: string = \"ok\";\n",
            "/__publiccheck__/syntax.ts",
            ScriptKind.TS);
        BoundaryCheck(syntax.HasSyntaxErrors && syntax.Diagnostics.All(static d => d.Kind == SourceCheckDiagnosticKind.Syntax),
            "Syntax result must contain only syntax diagnostics.");
        BoundaryCheck(
            syntax.ProductionSourceFile is not null && !syntax.ProductionSourceFile.IsBound() &&
            syntax.ProductionChecker is null,
            "Syntax result must stop before Binder and checker creation.");

        SourceCheckResult partial = SourceChecker.CheckSourceFile(
            "let bad: number = \"x\";\nfunction f(): void {}\n",
            "/__publiccheck__/partial.ts",
            ScriptKind.TS);
        BoundaryCheck(partial.Status == SourceCheckStatus.Unsupported, "Partial result must be Unsupported.");
        BoundaryCheck(partial.Diagnostics.Count == 2, "Partial result must preserve one semantic plus one unsupported diagnostic.");
        BoundaryCheck(
            partial.Diagnostics[0].Kind == SourceCheckDiagnosticKind.Semantic && partial.Diagnostics[0].Code == 2322,
            "Partial semantic diagnostic must be preserved.");
        SourceCheckDiagnostic last = partial.Diagnostics[^1];
        BoundaryCheck(last.Kind == SourceCheckDiagnosticKind.Unsupported && last.Code is null, "Unsupported entry must be last.");
        BoundaryCheck(
            last.Range == new TextRange(0, Encoding.UTF8.GetByteCount("let bad: number = \"x\";\nfunction f(): void {}\n")),
            "Checker-side unsupported range must cover the full source.");
        BoundaryCheck(last.Message.Contains("FunctionDeclaration", StringComparison.Ordinal), "Unsupported message must identify branch.");

        const string ignoreSource = "// @ts-ignore\nlet x: number = \"bad\";\n";
        SourceCheckResult ignore = SourceChecker.CheckSourceFile(
            ignoreSource,
            "/__publiccheck__/ignore.ts",
            ScriptKind.TS);
        BoundaryCheck(ignore.Status == SourceCheckStatus.Unsupported, "@ts-ignore must be unsupported.");
        BoundaryCheck(ignore.Diagnostics.Count == 1 && ignore.Diagnostics[0].Kind == SourceCheckDiagnosticKind.Unsupported,
            "@ts-ignore must emit one unsupported diagnostic.");
        BoundaryCheck(ignore.Diagnostics[0].Range == new TextRange(0, 13), "@ts-ignore directive range must be UTF-8 bytes.");
        BoundaryCheck(ignore.Diagnostics[0].Message.Contains("@ts-ignore", StringComparison.Ordinal), "Directive message must be readable.");

        const string noCheckSource = "// @ts-nocheck\nconst x: number = true;\n";
        SourceCheckResult noCheck = SourceChecker.CheckSourceFile(
            noCheckSource,
            "/__publiccheck__/nocheck.ts",
            ScriptKind.TS);
        BoundaryCheck(noCheck.Status == SourceCheckStatus.Unsupported, "@ts-nocheck must be unsupported.");
        BoundaryCheck(noCheck.Diagnostics.Count == 1 && noCheck.Diagnostics[0].Range == new TextRange(0, 14),
            "@ts-nocheck directive range must be UTF-8 bytes.");

        // Immutable, stable snapshots and repeatable results.
        const string badSource = "let 值: number = \"错误\";\n";
        SourceCheckResult first = SourceChecker.CheckSourceFile(badSource, "/__publiccheck__/repeat.ts", ScriptKind.TS);
        SourceCheckResult second = SourceChecker.CheckSourceFile(badSource, "/__publiccheck__/repeat.ts", ScriptKind.TS);
        BoundaryCheck(first.HasSemanticErrors && first.Diagnostics.Count == 1, "UTF-8 fixture must produce one semantic error.");
        BoundaryCheck(ReferenceEquals(first.Diagnostics, first.Diagnostics), "Diagnostic view must be stable.");
        BoundaryCheck(first.Diagnostics is not SourceCheckDiagnostic[], "Backing array must not be exposed.");
        BoundaryCheck(DiagnosticSummary(first) == DiagnosticSummary(second), "Concurrent-free repeated checks must agree.");
        BoundaryCheck(
            first.ProductionSourceFile is not null && second.ProductionSourceFile is not null &&
            !ReferenceEquals(first.ProductionSourceFile, second.ProductionSourceFile),
            "Each public call must construct a fresh production Program and SourceFile.");
        SourceCheckDiagnostic diag = first.Diagnostics[0];
        BoundaryCheck(diag.Code == 2322 && diag.Kind == SourceCheckDiagnosticKind.Semantic, "Wrong semantic diagnostic identity.");
        int nameByteOffset = Encoding.UTF8.GetByteCount("let ");
        int nameByteLength = Encoding.UTF8.GetByteCount("值");
        BoundaryCheck(
            diag.Range.Pos == nameByteOffset && diag.Range.End == nameByteOffset + nameByteLength,
            $"UTF-8 semantic diagnostic range was not measured in source bytes (actual {diag.Range.Pos}..{diag.Range.End}, expected {nameByteOffset}..{nameByteOffset + nameByteLength}).");
        ExpectThrows<NotSupportedException>(
            () => ((ICollection<SourceCheckDiagnostic>)first.Diagnostics).Add(default),
            "Diagnostic collection must be read-only.");
        BoundaryCheck(true, "Diagnostic collection rejected mutation.");

        // Null, path, kind, and extension validation mirror SourceParser's contract.
        ExpectThrows<ArgumentNullException>(
            () => SourceChecker.CheckSourceFile(null!, "/__publiccheck__/null.ts", ScriptKind.TS),
            "Null source must be rejected.");
        ExpectThrows<ArgumentNullException>(
            () => SourceChecker.CheckSourceFile(string.Empty, null!, ScriptKind.TS),
            "Null file name must be rejected.");
        ExpectThrows<InvalidOperationException>(
            () => SourceChecker.CheckSourceFile(string.Empty, "relative.ts", ScriptKind.TS),
            "Relative file name must be rejected.");
        ExpectThrows<InvalidOperationException>(
            () => SourceChecker.CheckSourceFile(string.Empty, "/a/../b.ts", ScriptKind.TS),
            "Non-normalized file name must be rejected.");
        ExpectThrows<InvalidOperationException>(
            () => SourceChecker.CheckSourceFile(string.Empty, "/__publiccheck__/unknown.ts", ScriptKind.Unknown),
            "Unknown script kind must be rejected.");
        ExpectThrows<ArgumentException>(
            () => SourceChecker.CheckSourceFile(string.Empty, "/__publiccheck__/mismatch.tsx", ScriptKind.TS),
            "Extension/script-kind mismatch must be rejected.");

        // The requested path must never be materialized on the host filesystem.
        string sideEffectDirectory = Path.Combine(temporaryDirectory, "must-not-exist");
        string sideEffectFile = Path.Combine(sideEffectDirectory, "input.ts").Replace('\\', '/');
        SourceCheckResult sideEffect = SourceChecker.CheckSourceFile(
            "const local: number = 1;",
            sideEffectFile,
            ScriptKind.TS);
        BoundaryCheck(sideEffect.Succeeded, "Virtual-path source should check successfully.");
        BoundaryCheck(
            !Directory.Exists(sideEffectDirectory) && !File.Exists(sideEffectFile),
            "SourceChecker created a host filesystem artifact.");

        return checks;
    }

    private static string DiagnosticSummary(SourceCheckResult result)
    {
        var builder = new StringBuilder();
        builder.Append(result.Status).Append('|');
        foreach (SourceCheckDiagnostic diagnostic in result.Diagnostics)
        {
            builder.Append(diagnostic.Kind)
                .Append(':').Append(diagnostic.Code)
                .Append(':').Append((int)diagnostic.Category)
                .Append(':').Append(diagnostic.Range.Pos)
                .Append(':').Append(diagnostic.Range.End)
                .Append(':').Append(diagnostic.Message)
                .Append('|');
        }

        return builder.ToString();
    }

    private static void ExpectThrows<TException>(Action action, string message)
        where TException : Exception
    {
        try
        {
            action();
        }
        catch (Exception exception) when (exception.GetType() == typeof(TException))
        {
            return;
        }

        throw new InvalidDataException(message);
    }

    private static string ToGoStatus(SourceCheckStatus status) => status switch
    {
        SourceCheckStatus.Succeeded => "success",
        SourceCheckStatus.SyntaxErrors => "syntax",
        SourceCheckStatus.SemanticErrors => "semantic",
        SourceCheckStatus.Unsupported => "unsupported",
        _ => throw new InvalidOperationException("Unhandled check status."),
    };

    private static void Emit(List<string> lines, string key, string value) =>
        lines.Add(key + "\t" + EscapeLine(value));

    private static void EmitInt(List<string> lines, string key, int value) =>
        lines.Add(key + "\t" + value.ToString(CultureInfo.InvariantCulture));

    private static string EscapeLine(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\r", "\\r", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal)
            .Replace("\t", "\\t", StringComparison.Ordinal);

    private static async Task<List<OracleResponse>> RunGoOracleAsync(
        string repositoryRoot,
        string upstreamInternal,
        string upstreamRoot,
        string temporaryDirectory,
        List<OracleRequest> requests)
    {
        string oracleMain = Path.Combine(repositoryRoot, "eng", "verify", "publiccheck", "oracle", "main.go");
        string goSumPath = Path.Combine(upstreamRoot, "go.sum");
        if (!File.Exists(oracleMain) || !File.Exists(goSumPath))
        {
            throw new FileNotFoundException("Required Go oracle source or upstream go.sum was not found.");
        }

        string goDirectory = Path.Combine(temporaryDirectory, "oracle-go");
        Directory.CreateDirectory(goDirectory);
        File.Copy(oracleMain, Path.Combine(goDirectory, "main.go"));
        File.Copy(goSumPath, Path.Combine(goDirectory, "go.sum"));
        await File.WriteAllTextAsync(
            Path.Combine(goDirectory, "go.mod"),
            "module github.com/microsoft/TypeScript/tsc/publiccheckoracle\n\n" +
            "go 1.27\n\n" +
            "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
            $"replace github.com/microsoft/TypeScript/tsc => {upstreamRoot.Replace('\\', '/')}\n",
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        string goCommand = Environment.GetEnvironmentVariable("TSCS_GO1274") is { Length: > 0 } resolvedGo
            ? resolvedGo
            : "go";
        string requestJson = JsonSerializer.Serialize(requests, JsonOptions);
        string output = await RunProcessAsync(
            goCommand,
            ["run", "-mod=mod", "."],
            goDirectory,
            new Dictionary<string, string>
            {
                ["GOTOOLCHAIN"] = Path.IsPathRooted(goCommand) ? "local" : "go1.27.4",
                ["GOWORK"] = "off",
                ["GOPROXY"] = "off",
                ["GOSUMDB"] = "off",
            },
            requestJson);

        OracleResponse[]? responses = JsonSerializer.Deserialize<OracleResponse[]>(output, JsonOptions);
        if (responses is null)
        {
            throw new InvalidDataException("The Go oracle returned an empty response.");
        }

        return [.. responses];
    }

    private static async Task<string> RunProcessAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        string workingDirectory,
        IReadOnlyDictionary<string, string> environment,
        string standardInput)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = fileName,
            WorkingDirectory = workingDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (string argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        foreach ((string key, string value) in environment)
        {
            startInfo.Environment[key] = value;
        }

        using var process = new Process { StartInfo = startInfo };
        if (!process.Start())
        {
            throw new InvalidOperationException("Unable to start the Go oracle process.");
        }

        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = process.StandardError.ReadToEndAsync();
        await process.StandardInput.WriteAsync(standardInput);
        process.StandardInput.Close();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("The Go oracle process exceeded 120 seconds.");
        }

        string stdout = await stdoutTask;
        string stderr = await stderrTask;
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"The Go oracle exited with code {process.ExitCode.ToString(CultureInfo.InvariantCulture)}: {stderr}");
        }

        return stdout;
    }

    private static string FindRepositoryRoot()
    {
        foreach (string start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            for (DirectoryInfo? directory = new(start); directory is not null; directory = directory.Parent)
            {
                if (File.Exists(Path.Combine(directory.FullName, "TypeScriptCS.slnx")) &&
                    Directory.Exists(Path.Combine(directory.FullName, "eng", "verify", "publiccheck")))
                {
                    return directory.FullName;
                }
            }
        }

        throw new DirectoryNotFoundException("Could not locate the repository root.");
    }

    private static string ParseArguments(string repositoryRoot, string[] args)
    {
        string? requestedUpstream = null;
        for (int index = 0; index < args.Length; index++)
        {
            if (args[index] == "--upstream" && index + 1 < args.Length)
            {
                requestedUpstream = args[++index];
            }
            else
            {
                throw new ArgumentException(
                    $"Unknown or incomplete argument '{args[index]}'. Usage: PublicCheckVerifier [--upstream <tsc/internal>]");
            }
        }

        string upstream = requestedUpstream ?? Path.Combine(
            Directory.GetParent(repositoryRoot)?.FullName ?? repositoryRoot,
            "upstream",
            "tsc",
            "internal");
        upstream = Path.GetFullPath(upstream);
        if (!File.Exists(Path.Combine(upstream, "compiler", "program.go")) ||
            !File.Exists(Path.Combine(upstream, "checker", "checker.go")))
        {
            throw new DirectoryNotFoundException(
                $"Upstream internal directory was not found: {upstream}");
        }

        return upstream;
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidDataException(message);
        }
    }

    private static void TryDeleteDirectory(string directory)
    {
        try
        {
            Directory.Delete(directory, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
