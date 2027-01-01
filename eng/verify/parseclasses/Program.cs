// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/parser/parser.go and internal/ast/ast_generated.go.
// Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: original C# differential verifier for Parser/Parser.Classes.cs.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Parser;

namespace ParseClassesVerifier;

internal static class Program
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false,
    };

    private enum CaseMode
    {
        Valid,
        Diagnostic,
        Unsupported,
    }

    private sealed class TestCase
    {
        public required string Name { get; init; }
        public required string Source { get; init; }
        public CaseMode Mode { get; init; }
        public bool Expression { get; init; }
        public Kind? RootKind { get; init; }
        public string? ExpectedMessageFragment { get; init; }
        public int MinimumDiagnostics { get; init; } = 1;
    }

    private sealed record OracleInput(string Name, string Source, bool Expression);

    private sealed class OracleDiagnostic
    {
        public int Code { get; set; }
        public int Pos { get; set; }
        public int End { get; set; }
    }

    private sealed class SnapshotList
    {
        public int Pos { get; set; }
        public int End { get; set; }
        public SnapshotNode[]? Nodes { get; set; }
    }

    private sealed class SnapshotNode
    {
        public int Kind { get; set; }
        public int Pos { get; set; }
        public int End { get; set; }
        public long Flags { get; set; }
        public string? Text { get; set; }
        public long? TokenFlags { get; set; }
        public SnapshotNode? Left { get; set; }
        public SnapshotNode? Right { get; set; }
        public SnapshotList? Modifiers { get; set; }
        public SnapshotNode? Name { get; set; }
        public SnapshotList? TypeParameters { get; set; }
        public SnapshotList? HeritageClauses { get; set; }
        public SnapshotList? Members { get; set; }
        public int? Token { get; set; }
        public SnapshotList? Types { get; set; }
        public SnapshotNode? Expression { get; set; }
        public SnapshotList? TypeArguments { get; set; }
        public SnapshotNode? QuestionDotToken { get; set; }
        public SnapshotNode? PostfixToken { get; set; }
        public SnapshotNode? AsteriskToken { get; set; }
        public SnapshotList? Parameters { get; set; }
        public SnapshotNode? Type { get; set; }
        public SnapshotNode? Initializer { get; set; }
        public SnapshotNode? Body { get; set; }
        public SnapshotNode? TypeName { get; set; }
        public SnapshotNode? ElementType { get; set; }
        public SnapshotList? Statements { get; set; }
        public bool? MultiLine { get; set; }
    }

    private sealed class StateSnapshot
    {
        public int Token { get; set; }
        public int ScannerTokenStart { get; set; }
        public int ScannerTokenEnd { get; set; }
        public int ScannerTokenFullStart { get; set; }
        public long TokenFlags { get; set; }
        public long SourceFlags { get; set; }
        public long ContextFlags { get; set; }
        public long ParsingContexts { get; set; }
        public bool HasParseError { get; set; }
        public bool StatementHasAwaitIdentifier { get; set; }
        public int IdentifierCount { get; set; }
        public int NodeCount { get; set; }
        public int TextCount { get; set; }
        public int TreeCount { get; set; }
        public bool ParentsValid { get; set; }
    }

    private sealed class OracleCaseResult
    {
        public string Name { get; set; } = string.Empty;
        public SnapshotNode? Node { get; set; }
        public StateSnapshot? State { get; set; }
        public List<OracleDiagnostic> Diagnostics { get; set; } = [];
    }

    private sealed class DiagnosticSnapshot
    {
        public int Code { get; init; }
        public int Pos { get; init; }
        public int End { get; init; }
    }

    private sealed class CSharpResult
    {
        public string Status { get; init; } = string.Empty;
        public string Message { get; init; } = string.Empty;
        public SnapshotNode? Node { get; init; }
        public StateSnapshot? State { get; init; }
        public List<DiagnosticSnapshot> Diagnostics { get; init; } = [];
    }

    private static async Task<int> Main(string[] args)
    {
        try
        {
            (string internalDirectory, string oraclePath) = ParseArguments(args);
            TestCase[] cases = CreateCases();
            List<OracleCaseResult> oracle = await RunGoOracleAsync(internalDirectory, oraclePath, cases);
            VerifyResults(cases, oracle);
            int validCount = cases.Count(testCase => testCase.Mode == CaseMode.Valid);
            int diagnosticCount = cases.Count(testCase => testCase.Mode == CaseMode.Diagnostic);
            int unsupportedCount = cases.Count(testCase => testCase.Mode == CaseMode.Unsupported);
            await Console.Out.WriteLineAsync(
                $"PASS Parser.Classes: {validCount} clean Go-oracle AST/state comparisons (UTF-8 offsets, flags, parent identity), "
                + $"{diagnosticCount} full diagnostic-sequence/recovery parses, and {unsupportedCount} explicit neighboring-slice boundaries.");
            return 0;
        }
        catch (Exception exception)
        {
            await Console.Error.WriteLineAsync(exception.Message);
            return 1;
        }
    }

    private static (string InternalDirectory, string OraclePath) ParseArguments(string[] args)
    {
        string? internalDirectory = null;
        string? oraclePath = null;
        for (int index = 0; index < args.Length; index++)
        {
            switch (args[index])
            {
                case "--upstream":
                    if (index + 1 >= args.Length)
                    {
                        throw new ArgumentException("--upstream requires a path to tsc/internal.");
                    }

                    internalDirectory = args[++index];
                    break;
                case "--oracle":
                    if (index + 1 >= args.Length)
                    {
                        throw new ArgumentException("--oracle requires a path to class_oracle_test.go.");
                    }

                    oraclePath = args[++index];
                    break;
                default:
                    throw new ArgumentException(
                        $"Unknown argument '{args[index]}'. Usage: --upstream <tsc/internal> [--oracle <go test source>]");
            }
        }

        internalDirectory ??= Path.Combine(
            Directory.GetCurrentDirectory(),
            ".reference",
            "TypeScript",
            "tsc",
            "internal");
        oraclePath ??= Path.Combine(
            Directory.GetCurrentDirectory(),
            "eng",
            "verify",
            "parseclasses",
            "class_oracle_test.go");

        internalDirectory = Path.GetFullPath(internalDirectory);
        oraclePath = Path.GetFullPath(oraclePath);
        Require(Directory.Exists(internalDirectory), $"Upstream internal directory not found: {internalDirectory}");
        Require(
            File.Exists(Path.Combine(internalDirectory, "parser", "parser.go")),
            "Upstream parser/parser.go was not found under --upstream.");
        Require(File.Exists(oraclePath), $"Go oracle test source not found: {oraclePath}");
        string? tscRoot = Directory.GetParent(internalDirectory)?.FullName;
        Require(tscRoot is not null && File.Exists(Path.Combine(tscRoot, "go.mod")), "Upstream tsc/go.mod was not found.");
        return (internalDirectory, oraclePath);
    }

    private static TestCase[] CreateCases()
    {
        return
        [
            Valid("class-empty", "class C {}"),
            Valid("class-semicolon-elements", "class C { ; ; }"),
            Valid("class-fields-modifiers-types", "class C { x; y!: string; readonly z?: number; }"),
            Valid("class-field-initializers", "class C { x: string = \"hi\"; n = 42; }"),
            Valid("class-declare-member", "declare class C { declare x: string; }"),
            Valid("class-export-await-context", "export class C { x: T; }"),
            Valid("class-export-default-abstract", "export default abstract class C { abstract m(): void; }"),
            Valid("class-extends-implements", "class C extends Base implements I {}"),
            Valid("class-heritage-qualified", "class C extends ns.Base implements I.J {}"),
            Valid("class-heritage-qualified-generic", "class C extends ns.Base<A, B> implements I.J<C> {}"),
            Valid("class-heritage-multiple", "class C extends A, B implements I, J {}"),
            Valid("class-method-signatures", "class C { m(): void; async n(): Promise<void>; *g(): T; }"),
            Valid("class-method-body", "class C { m(): void {} }"),
            Valid("class-method-body-statement", "class C { m(): void { ; } }"),
            Valid("class-method-property-question", "class C { m?(): void; p?: T; }"),
            Valid("class-constructor-signatures", "class C { constructor(); \"constructor\"(): void; }"),
            Valid("class-constructor-body", "class C { constructor() {} }"),
            Valid("class-static-block", "class C { static {} }"),
            Valid("class-static-block-statement", "class C { static { ; } }"),
            Valid("class-property-name-forms", "class C { #priv: number; \"str\": boolean; 123: any; 1n: T; }"),
            Valid("class-contextual-keyword-names", "class C { static; get; set; async; readonly; public; }"),
            Valid("class-complex-field-type", "class C { value: A.B<C, D>[]; }"),
            Valid("class-static-async-generator-method", "class C { static async *m(): void; }"),
            Valid("class-member-modifier-combination", "class C { protected override readonly x?: T; }"),
            Valid("class-asi-field-separator", "class C { x: T\n y: U }"),
            Valid("class-await-name", "class await {}"),
            Valid("class-jsdoc-flags", "/** @deprecated */ class C { /** doc */ x: T; }"),
            Valid("class-utf8", "/*é*/ class É { 字段: 类型[] | null; }"),
            Valid("class-expression-anonymous", "class { x: number; }", expression: true, rootKind: Kind.ClassExpression),
            Valid("class-expression-named-heritage", "class Inner extends Base implements I {}", expression: true, rootKind: Kind.ClassExpression),
            Valid("class-expression-implements-disambiguation", "class implements I {}", expression: true, rootKind: Kind.ClassExpression),
            Valid("class-generic-type-parameters", "class C<T extends Base = Default> { value: T; }"),
            Valid("class-method-type-parameters", "class C { m<U>(x: U): U; }"),
            Valid("class-nonempty-parameters", "class C { m(x: T, y?: U): V; }"),
            Valid("class-parameter-initializer", "class C { m(x: T = 1): void; }"),
            Valid("class-return-type-predicate", "class C { isString(x: unknown): x is string; }"),
            Valid("class-index-signature", "class C { [key: string]: T; }"),
            Valid("class-constructor-parameters", "class C { constructor(x: T); }"),

            DiagnosticCase("diagnostic-missing-open-brace", "class C extends Base"),
            DiagnosticCase("diagnostic-typed-property-separator", "class C { x: number y: string; }"),
            DiagnosticCase("diagnostic-call-after-type-annotation", "class C { x: T (); }"),
            DiagnosticCase("diagnostic-missing-close-brace", "class C { x: number"),
            DiagnosticCase("diagnostic-initializer-separator", "class C { x = 1 y = 2 }"),
            DiagnosticCase("diagnostic-multiple-missing-separators", "class C { x: number y: string z = 1 }", minimumDiagnostics: 2),

            Unsupported("unsupported-accessors", "class C { get value(): string; set value(): void; }", "accessor bodies in type members"),
            Unsupported("unsupported-computed-property", "class C { [key]!: string; }", "computed property names"),
            Unsupported("unsupported-computed-method", "class C { [key](): void; }", "computed property names"),
            Unsupported("unsupported-computed-accessors", "class C { get [key](): string; set [key](): void; }", "computed property names"),
            Unsupported("unsupported-decorator", "class C { @dec x: T; }", "Decorator expressions"),
        ];
    }

    private static TestCase Valid(string name, string source, bool expression = false, Kind? rootKind = null)
    {
        return new TestCase
        {
            Name = name,
            Source = source,
            Mode = CaseMode.Valid,
            Expression = expression,
            RootKind = rootKind ?? Kind.ClassDeclaration,
        };
    }

    private static TestCase Unsupported(string name, string source, string messageFragment)
    {
        return new TestCase
        {
            Name = name,
            Source = source,
            Mode = CaseMode.Unsupported,
            RootKind = Kind.ClassDeclaration,
            ExpectedMessageFragment = messageFragment,
        };
    }

    private static TestCase DiagnosticCase(
        string name,
        string source,
        bool expression = false,
        int minimumDiagnostics = 1)
    {
        return new TestCase
        {
            Name = name,
            Source = source,
            Mode = CaseMode.Diagnostic,
            Expression = expression,
            RootKind = expression ? Kind.ClassExpression : Kind.ClassDeclaration,
            MinimumDiagnostics = minimumDiagnostics,
        };
    }

    private static async Task<List<OracleCaseResult>> RunGoOracleAsync(
        string internalDirectory,
        string oraclePath,
        TestCase[] cases)
    {
        string tscRoot = Directory.GetParent(internalDirectory)!.FullName;
        string temporaryDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-parseclasses-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(temporaryDirectory);
        try
        {
            string inputPath = Path.Combine(temporaryDirectory, "input.json");
            string outputPath = Path.Combine(temporaryDirectory, "output.json");
            string overlayPath = Path.Combine(temporaryDirectory, "overlay.json");
            string emptyTestPath = Path.Combine(temporaryDirectory, "parser_test.go");
            var input = cases.Select(testCase => new OracleInput(testCase.Name, testCase.Source, testCase.Expression)).ToArray();
            await File.WriteAllTextAsync(inputPath, JsonSerializer.Serialize(input, JsonOptions), new UTF8Encoding(false));
            await File.WriteAllTextAsync(emptyTestPath, "package parser_test\n", new UTF8Encoding(false));

            string parserDirectory = Path.Combine(internalDirectory, "parser");
            var replacements = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [Path.Combine(parserDirectory, "parser_test.go")] = emptyTestPath,
                [Path.Combine(parserDirectory, "zz_tscs_parseclasses_oracle_test.go")] = oraclePath,
            };
            var overlay = new Dictionary<string, object> { ["Replace"] = replacements };
            await File.WriteAllTextAsync(overlayPath, JsonSerializer.Serialize(overlay), new UTF8Encoding(false));

            string goExecutable = ResolveGoExecutable();
            var startInfo = new ProcessStartInfo
            {
                FileName = goExecutable,
                WorkingDirectory = tscRoot,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            startInfo.ArgumentList.Add("test");
            startInfo.ArgumentList.Add("-overlay");
            startInfo.ArgumentList.Add(overlayPath);
            startInfo.ArgumentList.Add("-run");
            startInfo.ArgumentList.Add("^TestTSCSClassOracle$");
            startInfo.ArgumentList.Add("-count=1");
            startInfo.ArgumentList.Add("./internal/parser");
            startInfo.Environment["CGO_ENABLED"] = "0";
            startInfo.Environment["GO111MODULE"] = "on";
            startInfo.Environment["GOTOOLCHAIN"] = Path.IsPathRooted(goExecutable) ? "local" : "go1.27.4";
            startInfo.Environment["GOWORK"] = "off";
            startInfo.Environment["GOPROXY"] = "off";
            startInfo.Environment["GOSUMDB"] = "off";
            startInfo.Environment["GOFLAGS"] = "-mod=readonly";
            startInfo.Environment["TSCS_CLASS_ORACLE_INPUT"] = inputPath;
            startInfo.Environment["TSCS_CLASS_ORACLE_OUTPUT"] = outputPath;

            using var process = new Process { StartInfo = startInfo };
            if (!process.Start())
            {
                throw new InvalidOperationException("Failed to start the Go class oracle process.");
            }

            Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
            Task<string> stderrTask = process.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(120));
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                throw new TimeoutException("The Go class oracle did not finish within 120 seconds.");
            }

            string stdout = await stdoutTask;
            string stderr = await stderrTask;
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"The Go class oracle failed with exit code {process.ExitCode}:{Environment.NewLine}{stderr}{stdout}");
            }

            Require(File.Exists(outputPath), "The Go class oracle did not emit its output file.");
            return JsonSerializer.Deserialize<List<OracleCaseResult>>(
                    await File.ReadAllTextAsync(outputPath),
                    JsonOptions)
                ?? throw new InvalidDataException("The Go class oracle emitted empty output.");
        }
        finally
        {
            Directory.Delete(temporaryDirectory, recursive: true);
        }
    }

    private static string ResolveGoExecutable()
    {
        string? configured = Environment.GetEnvironmentVariable("TSCS_GO1274");
        if (!string.IsNullOrEmpty(configured) && File.Exists(configured))
        {
            return configured;
        }

        string goOs = OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "darwin" : "linux";
        string goArch = RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 => "amd64",
            Architecture.Arm64 => "arm64",
            Architecture.X86 => "386",
            Architecture.Arm => "arm",
            _ => RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant(),
        };
        string executableName = OperatingSystem.IsWindows() ? "go.exe" : "go";
        string toolchainRelative = Path.Combine(
            "golang.org",
            $"toolchain@v0.0.1-go1.27.4.{goOs}-{goArch}",
            "bin",
            executableName);
        var moduleCaches = new List<string>();
        string? configuredCache = Environment.GetEnvironmentVariable("GOMODCACHE");
        if (!string.IsNullOrEmpty(configuredCache))
        {
            moduleCaches.Add(configuredCache);
        }

        string? goPath = Environment.GetEnvironmentVariable("GOPATH");
        if (!string.IsNullOrEmpty(goPath))
        {
            foreach (string root in goPath.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                moduleCaches.Add(Path.Combine(root, "pkg", "mod"));
            }
        }

        string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrEmpty(userProfile))
        {
            moduleCaches.Add(Path.Combine(userProfile, "go", "pkg", "mod"));
        }

        foreach (string cache in moduleCaches)
        {
            string candidate = Path.Combine(cache, toolchainRelative);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return "go";
    }

    private static void VerifyResults(TestCase[] cases, List<OracleCaseResult> oracle)
    {
        Require(oracle.Count == cases.Length, $"Oracle returned {oracle.Count} results for {cases.Length} cases.");
        for (int index = 0; index < cases.Length; index++)
        {
            TestCase testCase = cases[index];
            OracleCaseResult expected = oracle[index];
            Require(expected.Name == testCase.Name, $"Case order mismatch at {index}: {expected.Name} != {testCase.Name}.");
            CSharpResult actual = RunCSharpCase(testCase);

            switch (testCase.Mode)
            {
                case CaseMode.Valid:
                    VerifyValid(testCase, expected, actual);
                    break;
                case CaseMode.Diagnostic:
                    VerifyDiagnostic(testCase, expected, actual);
                    break;
                case CaseMode.Unsupported:
                    VerifyUnsupported(testCase, expected, actual);
                    break;
            }
        }
    }

    private static void VerifyValid(TestCase testCase, OracleCaseResult expected, CSharpResult actual)
    {
        VerifyCompletedParse(testCase, expected, actual);
        Require(expected.Diagnostics.Count == 0, $"{testCase.Name}: Go reported diagnostics for a valid case.");
        Require(actual.Diagnostics.Count == 0, $"{testCase.Name}: C# reported diagnostics for a valid case.");
    }

    private static void VerifyDiagnostic(TestCase testCase, OracleCaseResult expected, CSharpResult actual)
    {
        VerifyCompletedParse(testCase, expected, actual);
        Require(
            expected.Diagnostics.Count >= testCase.MinimumDiagnostics,
            $"{testCase.Name}: Go reported {expected.Diagnostics.Count} diagnostics, expected at least {testCase.MinimumDiagnostics}.");
        Require(actual.Diagnostics.Count != 0, $"{testCase.Name}: C# did not record any parser diagnostics.");
        VerifyDiagnosticsEqual(expected.Diagnostics, actual.Diagnostics, testCase.Name);
    }

    private static void VerifyCompletedParse(TestCase testCase, OracleCaseResult expected, CSharpResult actual)
    {
        Require(actual.Status == "ok", $"{testCase.Name}: C# parse failed with {actual.Status}: {actual.Message}");
        Require(expected.State is not null && expected.State.ParentsValid, $"{testCase.Name}: Go parent validation failed.");
        Require(
            testCase.RootKind is not null
                && expected.Node is not null
                && expected.Node.Kind == (int)(short)testCase.RootKind.Value,
            $"{testCase.Name}: Go root kind mismatch. Expected {testCase.RootKind}, got {expected.Node?.Kind}.");
        Require(actual.State is not null && actual.State.ParentsValid, $"{testCase.Name}: C# parent validation failed.");
        RequireJsonEqual(expected.Node, actual.Node, $"{testCase.Name} AST");
        try
        {
            RequireJsonEqual(expected.State, actual.State, $"{testCase.Name} parser state");
        }
        catch (InvalidDataException exception)
        {
            throw new InvalidDataException(
                $"{exception.Message} Go state={JsonSerializer.Serialize(expected.State, JsonOptions)} "
                + $"C# state={JsonSerializer.Serialize(actual.State, JsonOptions)}");
        }
    }

    private static void VerifyDiagnosticsEqual(
        IReadOnlyList<OracleDiagnostic> expected,
        IReadOnlyList<DiagnosticSnapshot> actual,
        string caseName)
    {
        string FormatExpected() => string.Join(", ", expected.Select(diagnostic => $"TS{diagnostic.Code}@{diagnostic.Pos}..{diagnostic.End}"));
        string FormatActual() => string.Join(", ", actual.Select(diagnostic => $"TS{diagnostic.Code}@{diagnostic.Pos}..{diagnostic.End}"));
        Require(
            expected.Count == actual.Count,
            $"{caseName}: diagnostic count mismatch. Go=[{FormatExpected()}], C#=[{FormatActual()}]");
        for (int index = 0; index < expected.Count; index++)
        {
            OracleDiagnostic expectedDiagnostic = expected[index];
            DiagnosticSnapshot actualDiagnostic = actual[index];
            Require(
                actualDiagnostic.Code == expectedDiagnostic.Code
                    && actualDiagnostic.Pos == expectedDiagnostic.Pos
                    && actualDiagnostic.End == expectedDiagnostic.End,
                $"{caseName}: diagnostic {index} mismatch. Go=TS{expectedDiagnostic.Code}@{expectedDiagnostic.Pos}..{expectedDiagnostic.End}, "
                + $"C#=TS{actualDiagnostic.Code}@{actualDiagnostic.Pos}..{actualDiagnostic.End}. "
                + $"Go=[{FormatExpected()}], C#=[{FormatActual()}]");
        }
    }

    private static void VerifyUnsupported(TestCase testCase, OracleCaseResult expected, CSharpResult actual)
    {
        Require(
            actual.Status == "unsupported",
            $"{testCase.Name}: expected explicit unsupported boundary, got {actual.Status}: {actual.Message}");
        Require(expected.Diagnostics.Count == 0, $"{testCase.Name}: Go reported diagnostics for an unsupported boundary input.");
        Require(
            testCase.RootKind is not null
                && expected.Node is not null
                && expected.Node.Kind == (int)(short)testCase.RootKind.Value,
            $"{testCase.Name}: Go root kind mismatch.");
        Require(
            testCase.ExpectedMessageFragment is not null
                && actual.Message.Contains(testCase.ExpectedMessageFragment, StringComparison.Ordinal),
            $"{testCase.Name}: unsupported message '{actual.Message}' lacks '{testCase.ExpectedMessageFragment}'.");
    }

    private static CSharpResult RunCSharpCase(TestCase testCase)
    {
        try
        {
            var parser = new Parser();
            parser.InitializeState(testCase.Source, ScriptKind.TS);
            parser.ParsingContexts = ParsingContexts.SourceElements;
            parser.CreateMissingListNodeListHook = parser.CreateMissingList;
            parser.ParsePropertyNameHook = parser.ParsePropertyName;
            parser.ParseTypeHook = parser.ParseType;
            parser.ParseAssignmentExpressionOrHigherHook = () => parser.ParseAssignmentExpressionOrHigher();
            parser.NextToken();

            Node node;
            if (testCase.Expression)
            {
                node = parser.ParseClassExpression();
            }
            else
            {
                int pos = parser.NodePos();
                JSDocScannerInfo jsdoc = parser.GetJSDocScannerInfo();
                ModifierList? modifiers = parser.ParseModifiers();
                node = parser.ParseClassDeclaration(pos, jsdoc, modifiers);
            }

            int treeCount = ValidateTree(node, null, new HashSet<Node>(ReferenceEqualityComparer.Instance));
            List<DiagnosticSnapshot> diagnostics = parser.ParseDiagnostics
                .Select(diagnostic => new DiagnosticSnapshot
                {
                    Code = diagnostic.Code(),
                    Pos = diagnostic.Pos(),
                    End = diagnostic.End(),
                })
                .ToList();
            return new CSharpResult
            {
                Status = "ok",
                Node = CreateNodeSnapshot(node),
                Diagnostics = diagnostics,
                State = new StateSnapshot
                {
                    Token = (int)(short)parser.Token,
                    ScannerTokenStart = parser.Scanner.TokenStart(),
                    ScannerTokenEnd = parser.Scanner.TokenEnd(),
                    ScannerTokenFullStart = parser.Scanner.TokenFullStart(),
                    TokenFlags = (long)parser.Scanner.TokenFlags(),
                    SourceFlags = (long)parser.SourceFlags,
                    ContextFlags = (long)parser.ContextFlags,
                    ParsingContexts = (int)parser.ParsingContexts,
                    HasParseError = parser.HasParseError,
                    StatementHasAwaitIdentifier = parser.StatementHasAwaitIdentifier,
                    IdentifierCount = parser.IdentifierCount,
                    NodeCount = parser.Factory.NodeCount(),
                    TextCount = parser.Factory.TextCount(),
                    TreeCount = treeCount,
                    ParentsValid = true,
                },
            };
        }
        catch (NotSupportedException exception)
        {
            return new CSharpResult { Status = "unsupported", Message = exception.Message };
        }
        catch (Exception exception)
        {
            return new CSharpResult { Status = "error", Message = exception.ToString() };
        }
    }

    private static int ValidateTree(Node node, Node? expectedParent, HashSet<Node> seen)
    {
        Require(!seen.Contains(node), "AST contains a repeated node instance.");
        Require(ReferenceEquals(node.Parent, expectedParent), $"Invalid parent for {node.Kind}.");
        seen.Add(node);
        int count = 1;
        node.ForEachChild(child =>
        {
            count += ValidateTree(child, node, seen);
            return false;
        });
        return count;
    }

    private static SnapshotList? CreateListSnapshot(NodeList? list)
    {
        if (list is null)
        {
            return null;
        }

        return new SnapshotList
        {
            Pos = list.Pos(),
            End = list.End(),
            Nodes = list.Nodes is null ? null : list.Nodes.Select(node => CreateNodeSnapshot(node)!).ToArray(),
        };
    }

    private static SnapshotNode? CreateNodeSnapshot(Node? node)
    {
        if (node is null)
        {
            return null;
        }

        var result = new SnapshotNode
        {
            Kind = (int)(short)node.Kind,
            Pos = node.Pos(),
            End = node.End(),
            Flags = (long)node.Flags,
        };

        switch (node)
        {
            case Identifier identifier:
                result.Text = identifier.Text;
                break;
            case PrivateIdentifier privateIdentifier:
                result.Text = privateIdentifier.Text;
                break;
            case StringLiteral stringLiteral:
                result.Text = stringLiteral.Text;
                result.TokenFlags = (long)stringLiteral.TokenFlags;
                break;
            case NumericLiteral numericLiteral:
                result.Text = numericLiteral.Text;
                result.TokenFlags = (long)numericLiteral.TokenFlags;
                break;
            case BigIntLiteral bigIntLiteral:
                result.Text = bigIntLiteral.Text;
                result.TokenFlags = (long)bigIntLiteral.TokenFlags;
                break;
            case QualifiedName qualifiedName:
                result.Left = CreateNodeSnapshot(qualifiedName.Left);
                result.Right = CreateNodeSnapshot(qualifiedName.Right);
                break;
            case ComputedPropertyName computedPropertyName:
                result.Expression = CreateNodeSnapshot(computedPropertyName.Expression);
                break;
            case TypeReferenceNode typeReferenceNode:
                result.TypeName = CreateNodeSnapshot(typeReferenceNode.TypeName);
                result.TypeArguments = CreateListSnapshot(typeReferenceNode.TypeArguments);
                break;
            case ArrayTypeNode arrayTypeNode:
                result.ElementType = CreateNodeSnapshot(arrayTypeNode.ElementType);
                break;
            case UnionTypeNode unionTypeNode:
                result.Types = CreateListSnapshot(unionTypeNode.Types);
                break;
            case ExpressionWithTypeArguments expressionWithTypeArguments:
                result.Expression = CreateNodeSnapshot(expressionWithTypeArguments.Expression);
                result.TypeArguments = CreateListSnapshot(expressionWithTypeArguments.TypeArguments);
                break;
            case PropertyAccessExpression propertyAccessExpression:
                result.Expression = CreateNodeSnapshot(propertyAccessExpression.Expression);
                result.QuestionDotToken = CreateNodeSnapshot(propertyAccessExpression.QuestionDotToken);
                result.Name = CreateNodeSnapshot(propertyAccessExpression.Name);
                break;
            case ClassDeclaration classDeclaration:
                result.Modifiers = CreateListSnapshot(classDeclaration.Modifiers);
                result.Name = CreateNodeSnapshot(classDeclaration.Name);
                result.TypeParameters = CreateListSnapshot(classDeclaration.TypeParameters);
                result.HeritageClauses = CreateListSnapshot(classDeclaration.HeritageClauses);
                result.Members = CreateListSnapshot(classDeclaration.Members);
                break;
            case ClassExpression classExpression:
                result.Modifiers = CreateListSnapshot(classExpression.Modifiers);
                result.Name = CreateNodeSnapshot(classExpression.Name);
                result.TypeParameters = CreateListSnapshot(classExpression.TypeParameters);
                result.HeritageClauses = CreateListSnapshot(classExpression.HeritageClauses);
                result.Members = CreateListSnapshot(classExpression.Members);
                break;
            case HeritageClause heritageClause:
                result.Token = (int)(short)heritageClause.Token;
                result.Types = CreateListSnapshot(heritageClause.Types);
                break;
            case ClassStaticBlockDeclaration staticBlock:
                result.Modifiers = CreateListSnapshot(staticBlock.Modifiers);
                result.Body = CreateNodeSnapshot(staticBlock.Body);
                break;
            case ConstructorDeclaration constructorDeclaration:
                result.Modifiers = CreateListSnapshot(constructorDeclaration.Modifiers);
                result.TypeParameters = CreateListSnapshot(constructorDeclaration.TypeParameters);
                result.Parameters = CreateListSnapshot(constructorDeclaration.Parameters);
                result.Type = CreateNodeSnapshot(constructorDeclaration.Type);
                result.Body = CreateNodeSnapshot(constructorDeclaration.Body);
                break;
            case GetAccessorDeclaration getAccessor:
                result.Modifiers = CreateListSnapshot(getAccessor.Modifiers);
                result.Name = CreateNodeSnapshot(getAccessor.Name);
                result.TypeParameters = CreateListSnapshot(getAccessor.TypeParameters);
                result.Parameters = CreateListSnapshot(getAccessor.Parameters);
                result.Type = CreateNodeSnapshot(getAccessor.Type);
                result.Body = CreateNodeSnapshot(getAccessor.Body);
                break;
            case SetAccessorDeclaration setAccessor:
                result.Modifiers = CreateListSnapshot(setAccessor.Modifiers);
                result.Name = CreateNodeSnapshot(setAccessor.Name);
                result.TypeParameters = CreateListSnapshot(setAccessor.TypeParameters);
                result.Parameters = CreateListSnapshot(setAccessor.Parameters);
                result.Type = CreateNodeSnapshot(setAccessor.Type);
                result.Body = CreateNodeSnapshot(setAccessor.Body);
                break;
            case MethodDeclaration methodDeclaration:
                result.Modifiers = CreateListSnapshot(methodDeclaration.Modifiers);
                result.AsteriskToken = CreateNodeSnapshot(methodDeclaration.AsteriskToken);
                result.Name = CreateNodeSnapshot(methodDeclaration.Name);
                result.PostfixToken = CreateNodeSnapshot(methodDeclaration.PostfixToken);
                result.TypeParameters = CreateListSnapshot(methodDeclaration.TypeParameters);
                result.Parameters = CreateListSnapshot(methodDeclaration.Parameters);
                result.Type = CreateNodeSnapshot(methodDeclaration.Type);
                result.Body = CreateNodeSnapshot(methodDeclaration.Body);
                break;
            case PropertyDeclaration propertyDeclaration:
                result.Modifiers = CreateListSnapshot(propertyDeclaration.Modifiers);
                result.Name = CreateNodeSnapshot(propertyDeclaration.Name);
                result.PostfixToken = CreateNodeSnapshot(propertyDeclaration.PostfixToken);
                result.Type = CreateNodeSnapshot(propertyDeclaration.Type);
                result.Initializer = CreateNodeSnapshot(propertyDeclaration.Initializer);
                break;
            case Block block:
                result.Statements = CreateListSnapshot(block.Statements);
                result.MultiLine = block.MultiLine;
                break;
            case ReturnStatement returnStatement:
                result.Expression = CreateNodeSnapshot(returnStatement.Expression);
                break;
        }

        return result;
    }

    private static void RequireJsonEqual<T>(T expected, T actual, string label)
    {
        JsonNode? expectedNode = JsonNode.Parse(JsonSerializer.Serialize(expected, JsonOptions));
        JsonNode? actualNode = JsonNode.Parse(JsonSerializer.Serialize(actual, JsonOptions));
        if (JsonNode.DeepEquals(expectedNode, actualNode))
        {
            return;
        }

        string? difference = FindDifference(expectedNode, actualNode, "$");
        throw new InvalidDataException($"{label} mismatch at {difference}.");
    }

    private static string? FindDifference(JsonNode? expected, JsonNode? actual, string path)
    {
        if (expected is null || actual is null)
        {
            return ReferenceEquals(expected, actual) || expected is null && actual is null
                ? null
                : $"{path}: expected {expected?.ToJsonString() ?? "null"}, got {actual?.ToJsonString() ?? "null"}";
        }

        if (expected is JsonObject expectedObject && actual is JsonObject actualObject)
        {
            foreach (string property in expectedObject.Select(pair => pair.Key).Union(actualObject.Select(pair => pair.Key)))
            {
                expectedObject.TryGetPropertyValue(property, out JsonNode? expectedValue);
                actualObject.TryGetPropertyValue(property, out JsonNode? actualValue);
                if ((expectedValue is null) != (actualValue is null))
                {
                    return $"{path}.{property}: expected {expectedValue?.ToJsonString() ?? "null"}, got {actualValue?.ToJsonString() ?? "null"}";
                }

                if (expectedValue is not null && actualValue is not null)
                {
                    string? nested = FindDifference(expectedValue, actualValue, $"{path}.{property}");
                    if (nested is not null)
                    {
                        return nested;
                    }
                }
            }

            return null;
        }

        if (expected is JsonArray expectedArray && actual is JsonArray actualArray)
        {
            if (expectedArray.Count != actualArray.Count)
            {
                return $"{path}: expected array length {expectedArray.Count}, got {actualArray.Count}";
            }

            for (int index = 0; index < expectedArray.Count; index++)
            {
                string? nested = FindDifference(expectedArray[index], actualArray[index], $"{path}[{index}]");
                if (nested is not null)
                {
                    return nested;
                }
            }

            return null;
        }

        return string.Equals(expected.ToJsonString(), actual.ToJsonString(), StringComparison.Ordinal)
            ? null
            : $"{path}: expected {expected.ToJsonString()}, got {actual.ToJsonString()}";
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidDataException(message);
        }
    }

}
