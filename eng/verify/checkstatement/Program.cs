// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go and
// .reference/TypeScript/tsc/internal/checker/grammarchecks.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: standalone differential verifier for Checker/StatementChecking.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Checker;
using TypeScriptCS.Compiler.Graph;
using TypeScriptCS.Core;
using TypeScriptCS.TsPath;
using TypeScriptCS.Vfs.OsVfs;
using CheckerApi = TypeScriptCS.Checker.Checker;
using CheckerProgram = TypeScriptCS.Checker.Program;
using CheckerType = TypeScriptCS.Checker.Type;
using Diagnostic = TypeScriptCS.Ast.Diagnostic;
using TsPathUtil = TypeScriptCS.TsPath.TsPath;

namespace CheckStatementVerifier;

internal sealed record OracleRequest(string Id, string Config, string Root);

internal sealed record OracleResponse(string Id, string Error, string[] Lines);

internal sealed record DifferentialCase(
    string Id,
    string Config,
    Dictionary<string, string> Files,
    int[]? ExpectedDiagnosticCodes = null);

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
            "noImplicitAny": false,
            "target": "es2022",
            "module": "esnext",
            "moduleResolution": "bundler"
          },
          "files": ["src/main.ts"]
        }
        """;

    private const string NonStrictConfig = """
        {
          "compilerOptions": {
            "noLib": true,
            "strict": false,
            "noImplicitAny": false,
            "target": "es2022",
            "module": "none"
          },
          "files": ["src/main.ts"]
        }
        """;

    private const string FallthroughConfig = """
        {
          "compilerOptions": {
            "noLib": true,
            "strict": true,
            "noImplicitAny": false,
            "noFallthroughCasesInSwitch": true,
            "target": "es2022",
            "module": "esnext",
            "moduleResolution": "bundler"
          },
          "files": ["src/main.ts"]
        }
        """;

    private const string ArrayShape =
        "interface Array<T> { [index: number]: T; }\n" +
        "interface ReadonlyArray<T> { readonly [index: number]: T; }\n";

    private static async Task<int> Main(string[] args)
    {
        try
        {
            Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            string repositoryRoot = FindRepositoryRoot();
            string upstreamInternal = ParseArguments(repositoryRoot, args);
            string upstreamRoot = Directory.GetParent(upstreamInternal)?.FullName
                ?? throw new DirectoryNotFoundException("Upstream internal directory has no parent.");

            DifferentialCase[] cases = BuildCases();
            string temporaryDirectory = Path.Combine(
                Path.GetTempPath(),
                "tscs-checkstatement-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
            Directory.CreateDirectory(temporaryDirectory);
            try
            {
                string fixtureContainer = Path.Combine(temporaryDirectory, "cases");
                var csharpSnapshots = new List<OracleResponse>(cases.Length);
                var requests = new List<OracleRequest>(cases.Length);
                foreach (DifferentialCase item in cases)
                {
                    var files = new Dictionary<string, string>(item.Files, StringComparer.Ordinal)
                    {
                        ["tsconfig.json"] = item.Config,
                    };
                    string projectRoot = CreateFixture(
                        Path.Combine(fixtureContainer, item.Id),
                        files);
                    var request = new OracleRequest(
                        item.Id,
                        "tsconfig.json",
                        projectRoot.Replace('\\', '/'));
                    requests.Add(request);
                    try
                    {
                        csharpSnapshots.Add(new OracleResponse(item.Id, string.Empty, RunCSharp(request).ToArray()));
                    }
                    catch (Exception exception) when (
                        exception is InvalidOperationException or NotSupportedException)
                    {
                        throw new InvalidDataException(
                            $"C# oracle error in case '{item.Id}': {exception.Message}",
                            exception);
                    }
                }

                List<OracleResponse> goSnapshots = await RunGoOracleAsync(
                    repositoryRoot,
                    upstreamInternal,
                    upstreamRoot,
                    temporaryDirectory,
                    requests);
                CompareSnapshots(csharpSnapshots, goSnapshots);
                VerifyExpectedGoDiagnostics(goSnapshots, cases);
                int boundaryChecks = VerifyExplicitBoundaries(fixtureContainer);

                Console.WriteLine(
                    $"PASS check statement: {cases.Length.ToString(CultureInfo.InvariantCulture)} Go differential cases " +
                    $"({csharpSnapshots.Sum(static snapshot => snapshot.Lines.Length).ToString(CultureInfo.InvariantCulture)} observations) " +
                    $"and {boundaryChecks.ToString(CultureInfo.InvariantCulture)} explicit unsupported boundaries.");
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
                or InvalidOperationException
                or IOException
                or NotSupportedException
                or TimeoutException
                or UnauthorizedAccessException)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static DifferentialCase[] BuildCases() =>
    [
        new(
            "if-branches",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    "let a: number = 1;\n" +
                    "if (a > 0) { let x: string = a; } else { let y: boolean = \"no\"; }\n",
            },
            [2322, 2322]),
        new(
            "if-truthiness",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    "if (\"always\") {}\n" +
                    "if (0) {}\n" +
                    "if (2) {}\n" +
                    "if (\"\") {}\n" +
                    "if (null) {}\n" +
                    "if (true) {}\n" +
                    "if (1);\n",
            },
            [2872, 2872, 2873, 2873, 1313]),
        new(
            "object-truthy",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] = "if ({}) {}\n",
            },
            [2872]),
        new(
            "if-variable-truthiness",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    "let text: string = \"x\";\n" +
                    "if (text) { let bad: number = \"bad\"; }\n" +
                    "let flag = true;\n" +
                    "if (flag) {}\n",
            },
            [2322]),
        new(
            "loop-sequences",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    "while (true) { let bad: string = 1; break; }\n" +
                    "do { let bad: number = \"x\"; continue; } while (false);\n" +
                    "for (let i: number = \"bad\"; true; 1 + 2) { let bad: boolean = 3; break; }\n",
            },
            [2322, 2322, 2322, 2322]),
        new(
            "for-in-any",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    "declare const source: any;\n" +
                    "for (const key in source) { let ok: string = \"value\"; let bad: number = \"bad\"; }\n",
            },
            [2322]),
        new(
            "for-in-annotation",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    "declare const source: any;\n" +
                    "for (let key: string in source) {}\n",
            },
            [2404]),
        new(
            "for-of-array-tuple",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    ArrayShape +
                    "for (const value of [1, 2]) { let bad: string = 1; }\n" +
                    "for (let text of [\"a\", \"b\"]) { let ok: number = 1; }\n",
            },
            [2322]),
        new(
            "for-of-string",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    "for (const ch of \"ab\") { let bad: number = \"bad\"; }\n",
            },
            [2322]),
        new(
            "for-of-not-iterable",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] = ArrayShape + "for (const value of 1) {}\n",
            },
            [2495]),
        new(
            "for-of-union-noniterable",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    ArrayShape +
                    "declare const source: number | string;\n" +
                    "for (const value of source) {}\n",
            },
            [2461]),
        new(
            "for-of-union-primitive",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    ArrayShape +
                    "declare const source: number | boolean;\n" +
                    "for (const value of source) {}\n",
            },
            [2495]),
        new(
            "for-of-expressions",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    "let value: number = 0;\n" +
                    "for (value of \"a\") {}\n" +
                    "for (1 of \"a\") {}\n",
            },
            [2322, 2322, 2487]),
        new(
            "for-of-annotation",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    ArrayShape +
                    "for (const value: string of [1]) {}\n",
            },
            [2483]),
        new(
            "for-of-multiple",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    ArrayShape +
                    "for (let a, b of [1]) {}\n",
            },
            [1188]),
        new(
            "for-of-async-identifier",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    ArrayShape +
                    "let async = 1;\nfor (async of [1]) {}\n",
            },
            [1106]),
        new(
            "throw-cases",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    "throw 1;\nthrow missingValue;\n",
            },
            [2304]),
        new(
            "throw-linebreak",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] = "throw\n42;\n",
            },
            [1142]),
        new(
            "break-continue",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    "break;\n" +
                    "continue;\n" +
                    "outer: { continue outer; }\n" +
                    "label: while (true) { break label; }\n",
            },
            [1105, 1104, 1115]),
        new(
            "duplicate-label",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] = "a: { a: {} }\n",
            },
            [1114]),
        new(
            "switch-clauses",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    "switch (1) { default: break; default: break; case \"a\": break; }\n",
            },
            [1113, 2678]),
        new(
            "switch-fallthrough",
            FallthroughConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] = "switch (1) { case 1: let x = 1; case 2: break; }\n",
            },
            [7029, 2678]),
        new(
            "with-statement",
            NonStrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] = "with (1) {}\n",
            },
            [2410]),
        new(
            "try-catch-finally",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    "try { let bad: number = \"x\"; }\n" +
                    "catch (e: unknown) { let ok: unknown = e; let bad: string = e; }\n" +
                    "finally { let bad: string = 1; }\n",
            },
            [2322, 2322, 2322]),
        new(
            "catch-annotations",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    "try {} catch (e: string) {}\n" +
                    "try {} catch (f = 1) {}\n",
            },
            [1196, 1197]),
        new(
            "catch-redeclare",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    "try {} catch (e) { let e: number = 1; }\n",
            },
            [2492]),
        new(
            "labeled-loop-control",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    "outer: for (let i = 0; true; 1 + 2) {\n" +
                    "  inner: while (true) { continue outer; }\n" +
                    "}\n",
            },
            []),
        new(
            "utf8-byte-offsets",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    "// 中文注释😀\n" +
                    "let 标志: number = 1;\n" +
                    "if (标志) { let 错误: string = 标志; }\n" +
                    "throw 42;\n",
            },
            [2322]),
    ];

    private static List<string> RunCSharp(OracleRequest request)
    {
        var lines = new List<string>();
        (CheckerProgram program, CheckerApi checker) = LoadProgram(request);
        SourceFile[] files = program.SourceFiles();
        EmitInt(lines, "fileCount", files.Length);
        for (int index = 0; index < files.Length; index++)
        {
            SourceFile file = files[index];
            string prefix = "file." + index.ToString(CultureInfo.InvariantCulture);
            Emit(lines, prefix + ".path", Normalize(file.FileName.AsString(), request.Root));
            Diagnostic[]? first = checker.CheckStatementsAndGetDiagnostics(file);
            EmitDiagnostics(lines, prefix + ".first", first, request.Root);
            Diagnostic[]? second = checker.CheckStatementsAndGetDiagnostics(file);
            EmitDiagnostics(lines, prefix + ".second", second, request.Root);
            EmitInferredTypes(lines, prefix, checker, file);
        }

        return lines;
    }

    private static int VerifyExplicitBoundaries(string fixtureContainer)
    {
        (string Id, string Source, string ExpectedToken, string Config)[] cases =
        [
            ("for-in-binding-pattern", "declare const source: any;\nfor (const { x } in source) {}\n", "for-in binding-pattern variable declaration", StrictConfig),
            ("for-of-destructuring", ArrayShape + "let x: number = 0;\nfor ([x] of [[1]]) {}\n", "for-of destructuring assignment", StrictConfig),
            ("class-dispatch", "class C {}\n", "statement dispatch for KindClassDeclaration", StrictConfig),
        ];

        foreach ((string id, string source, string expectedToken, string config) in cases)
        {
            string projectRoot = CreateFixture(
                Path.Combine(fixtureContainer, "boundary-" + id),
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["tsconfig.json"] = config,
                    ["src/main.ts"] = source,
                });
            var request = new OracleRequest(id, "tsconfig.json", projectRoot.Replace('\\', '/'));
            (CheckerProgram program, CheckerApi checker) = LoadProgram(request);
            SourceFile file = program.SourceFiles().Single();
            try
            {
                _ = checker.CheckStatementsAndGetDiagnostics(file);
            }
            catch (NotSupportedException exception) when (
                exception.Message.Contains(expectedToken, StringComparison.Ordinal))
            {
                try
                {
                    _ = checker.CheckStatementsAndGetDiagnostics(file);
                }
                catch (NotSupportedException repeated) when (
                    repeated.Message.Contains(expectedToken, StringComparison.Ordinal))
                {
                    continue;
                }

                throw new InvalidDataException(
                    $"Boundary '{id}' did not repeat its explicit failure on retry.");
            }
            catch (NotSupportedException exception)
            {
                throw new InvalidDataException(
                    $"Boundary '{id}' raised an unexpected explicit failure: {exception.Message}",
                    exception);
            }

            throw new InvalidDataException(
                $"Expected NotSupportedException containing '{expectedToken}' for boundary '{id}'.");
        }

        return cases.Length;
    }

    private static List<VariableDeclaration> CollectInferredVariables(SourceFile file)
    {
        var declarations = new List<VariableDeclaration>();
        void Visit(Node node)
        {
            if (node is VariableDeclaration { Type: null } declaration)
            {
                declarations.Add(declaration);
            }

            _ = node.ForEachChild(child =>
            {
                Visit(child);
                return false;
            });
        }

        Visit(file.AsNode());
        return declarations;
    }

    private static void EmitInferredTypes(
        List<string> lines,
        string prefix,
        CheckerApi checker,
        SourceFile file)
    {
        List<VariableDeclaration> declarations = CollectInferredVariables(file);
        EmitInt(lines, prefix + ".inferred.count", declarations.Count);
        for (int index = 0; index < declarations.Count; index++)
        {
            VariableDeclaration declaration = declarations[index];
            string item = prefix + ".inferred." + index.ToString(CultureInfo.InvariantCulture);
            EmitInt(lines, item + ".pos", declaration.Pos());
            EmitInt(lines, item + ".end", declaration.End());
            Symbol symbol = declaration.Symbol
                ?? throw new InvalidOperationException("Unannotated variable declaration has no symbol.");
            CheckerType type = checker.GetTypeOfSymbol(symbol);
            Emit(lines, item + ".type", checker.TypeToString(type));
            EmitInt(lines, item + ".flags", unchecked((int)(uint)type.Flags()));
            EmitInt(lines, item + ".objectFlags", unchecked((int)(uint)type.ObjectFlags()));
            EmitInt(lines, item + ".kind", (byte)type.Kind());
        }
    }

    private static (CheckerProgram Program, CheckerApi Checker) LoadProgram(OracleRequest request)
    {
        RootedDirectoryPath rootDirectory = TsPathUtil.RootedDirectoryPathFromAbsolute(request.Root);
        RootedFilePath configFileName = rootDirectory.ResolveFile(request.Config);
        ProgramGraph graph = ProgramGraphLoader.LoadFromConfigFile(configFileName, OsVfs.FS());
        var program = new CheckerProgram(graph);
        CheckerApi checker = CheckerApi.NewChecker(program);
        return (program, checker);
    }

    private static void Emit(List<string> lines, string key, string value) =>
        lines.Add(key + "\t" + EscapeLine(value));

    private static void EmitBool(List<string> lines, string key, bool value) =>
        lines.Add(key + "\t" + (value ? "true" : "false"));

    private static void EmitInt(List<string> lines, string key, int value) =>
        lines.Add(key + "\t" + value.ToString(CultureInfo.InvariantCulture));

    private static void EmitStrings(List<string> lines, string prefix, string[]? values)
    {
        EmitBool(lines, prefix + ".nil", values is null);
        if (values is null)
        {
            return;
        }

        EmitInt(lines, prefix + ".length", values.Length);
        for (int index = 0; index < values.Length; index++)
        {
            Emit(lines, prefix + "." + index.ToString(CultureInfo.InvariantCulture), values[index]);
        }
    }

    private static void EmitDiagnostics(
        List<string> lines,
        string prefix,
        Diagnostic[]? diagnostics,
        string normalizeRoot)
    {
        EmitBool(lines, prefix + ".nil", diagnostics is null);
        EmitInt(lines, prefix + ".count", diagnostics?.Length ?? 0);
        if (diagnostics is null)
        {
            return;
        }

        for (int index = 0; index < diagnostics.Length; index++)
        {
            EmitDiagnostic(
                lines,
                prefix + "." + index.ToString(CultureInfo.InvariantCulture),
                diagnostics[index],
                normalizeRoot);
        }
    }

    private static void EmitDiagnostic(
        List<string> lines,
        string prefix,
        Diagnostic? diagnostic,
        string normalizeRoot)
    {
        EmitBool(lines, prefix + ".nil", diagnostic is null);
        if (diagnostic is null)
        {
            return;
        }

        string fileName = diagnostic.File() is { } file
            ? Normalize(file.FileName.AsString(), normalizeRoot)
            : "-";
        EmitInt(lines, prefix + ".code", diagnostic.Code());
        EmitInt(lines, prefix + ".category", (int)diagnostic.Category());
        EmitInt(lines, prefix + ".pos", diagnostic.Pos());
        EmitInt(lines, prefix + ".end", diagnostic.End());
        EmitInt(lines, prefix + ".len", diagnostic.Len());
        Emit(lines, prefix + ".key", diagnostic.MessageKey().Value);
        Emit(lines, prefix + ".text", diagnostic.ToString());
        Emit(lines, prefix + ".file", fileName);
        EmitBool(lines, prefix + ".skipped", diagnostic.SkippedOnNoEmit());
        EmitBool(lines, prefix + ".unnecessary", diagnostic.ReportsUnnecessary());
        EmitBool(lines, prefix + ".deprecated", diagnostic.ReportsDeprecated());
        EmitStrings(lines, prefix + ".args", diagnostic.MessageArgs());

        Diagnostic[]? related = diagnostic.RelatedInformation();
        EmitBool(lines, prefix + ".related.nil", related is null);
        if (related is not null)
        {
            EmitInt(lines, prefix + ".related.length", related.Length);
            for (int index = 0; index < related.Length; index++)
            {
                EmitDiagnostic(
                    lines,
                    prefix + ".related." + index.ToString(CultureInfo.InvariantCulture),
                    related[index],
                    normalizeRoot);
            }
        }
    }

    private static string EscapeLine(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\r", "\\r", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal)
            .Replace("\t", "\\t", StringComparison.Ordinal);

    private static string Normalize(string value, string normalizeRoot)
    {
        value = value.Replace('\\', '/');
        string root = normalizeRoot.Replace('\\', '/').TrimEnd('/');
        if (root.Length == 0)
        {
            return value;
        }

        while (true)
        {
            int index = value.IndexOf(root, StringComparison.OrdinalIgnoreCase);
            if (index < 0)
            {
                return value;
            }

            value = value[..index] + "<ROOT>" + value[(index + root.Length)..];
        }
    }

    private static string FindRepositoryRoot()
    {
        foreach (string start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            for (DirectoryInfo? directory = new(start); directory is not null; directory = directory.Parent)
            {
                if (File.Exists(Path.Combine(directory.FullName, "TypeScriptCS.slnx")) &&
                    Directory.Exists(Path.Combine(directory.FullName, "eng", "verify", "checkstatement")))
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
                    $"Unknown or incomplete argument '{args[index]}'. Usage: CheckStatementVerifier [--upstream <tsc/internal>]");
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

    private static string CreateFixture(string projectRoot, IReadOnlyDictionary<string, string> files)
    {
        Directory.CreateDirectory(projectRoot);
        foreach ((string relativePath, string contents) in files)
        {
            string fullPath = Path.Combine(projectRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            string? directory = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(fullPath, contents, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }

        return projectRoot;
    }

    private static async Task<List<OracleResponse>> RunGoOracleAsync(
        string repositoryRoot,
        string upstreamInternal,
        string upstreamRoot,
        string temporaryDirectory,
        List<OracleRequest> requests)
    {
        string oracleMain = Path.Combine(repositoryRoot, "eng", "verify", "checkstatement", "oracle", "main.go");
        string oracleHook = Path.Combine(repositoryRoot, "eng", "verify", "checkstatement", "oracle_hook.go");
        string oracleCompilerHook = Path.Combine(repositoryRoot, "eng", "verify", "checkstatement", "oracle_compiler_hook.go");
        string goSumPath = Path.Combine(upstreamRoot, "go.sum");
        if (!File.Exists(oracleMain) || !File.Exists(oracleHook) ||
            !File.Exists(oracleCompilerHook) || !File.Exists(goSumPath))
        {
            throw new FileNotFoundException("Required Go oracle sources or upstream go.sum were not found.");
        }

        string goDirectory = Path.Combine(temporaryDirectory, "oracle-go");
        string overlayDirectory = Path.Combine(temporaryDirectory, "oracle-overlay");
        Directory.CreateDirectory(goDirectory);
        Directory.CreateDirectory(overlayDirectory);
        File.Copy(oracleMain, Path.Combine(goDirectory, "main.go"));
        File.Copy(goSumPath, Path.Combine(goDirectory, "go.sum"));
        string backingHook = Path.Combine(overlayDirectory, "oracle_hook.go");
        string backingCompilerHook = Path.Combine(overlayDirectory, "oracle_compiler_hook.go");
        File.Copy(oracleHook, backingHook);
        File.Copy(oracleCompilerHook, backingCompilerHook);

        await File.WriteAllTextAsync(
            Path.Combine(goDirectory, "go.mod"),
            "module github.com/microsoft/TypeScript/tsc/checkstatementoracle\n\n" +
            "go 1.27\n\n" +
            "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
            $"replace github.com/microsoft/TypeScript/tsc => {upstreamRoot.Replace('\\', '/')}\n",
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        string virtualHook = Path.Combine(upstreamInternal, "checker", "zz_tscs_checkstatement_oracle.go")
            .Replace('\\', '/');
        string virtualCompilerHook = Path.Combine(upstreamInternal, "compiler", "zz_tscs_checkstatement_oracle.go")
            .Replace('\\', '/');
        string overlayJson = JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["Replace"] = new Dictionary<string, string>
            {
                [virtualHook] = backingHook.Replace('\\', '/'),
                [virtualCompilerHook] = backingCompilerHook.Replace('\\', '/'),
            },
        });
        await File.WriteAllTextAsync(
            Path.Combine(goDirectory, "overlay.json"),
            overlayJson,
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        string goCommand = Environment.GetEnvironmentVariable("TSCS_GO1274") is { Length: > 0 } resolvedGo
            ? resolvedGo
            : "go";
        string requestJson = JsonSerializer.Serialize(requests, JsonOptions);
        string output = await RunProcessAsync(
            goCommand,
            ["run", "-mod=mod", "-overlay", "overlay.json", "."],
            goDirectory,
            new Dictionary<string, string>
            {
                ["GOTOOLCHAIN"] = Path.IsPathRooted(goCommand) ? "local" : "go1.27.4",
                ["GOWORK"] = "off",
                ["GOPROXY"] = "off",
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

    private static void CompareSnapshots(
        IReadOnlyList<OracleResponse> expectedSnapshots,
        IReadOnlyList<OracleResponse> actualSnapshots)
    {
        if (expectedSnapshots.Count != actualSnapshots.Count)
        {
            throw new InvalidDataException("The C# and Go snapshot counts differ.");
        }

        for (int snapshotIndex = 0; snapshotIndex < expectedSnapshots.Count; snapshotIndex++)
        {
            OracleResponse expected = expectedSnapshots[snapshotIndex];
            OracleResponse actual = actualSnapshots[snapshotIndex];
            if (!string.Equals(expected.Id, actual.Id, StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    $"Snapshot ID mismatch: C# '{expected.Id}', Go '{actual.Id}'.");
            }

            if (actual.Error.Length != 0)
            {
                throw new InvalidDataException($"Go oracle error in case '{actual.Id}': {actual.Error}");
            }

            int count = Math.Max(expected.Lines.Length, actual.Lines.Length);
            for (int index = 0; index < count; index++)
            {
                string? expectedLine = index < expected.Lines.Length ? expected.Lines[index] : null;
                string? actualLine = index < actual.Lines.Length ? actual.Lines[index] : null;
                if (!string.Equals(expectedLine, actualLine, StringComparison.Ordinal))
                {
                    throw new InvalidDataException(
                        $"Go oracle mismatch in case '{expected.Id}' at line {(index + 1).ToString(CultureInfo.InvariantCulture)}.\n" +
                        $"C#: {expectedLine ?? "<missing>"}\nGo: {actualLine ?? "<missing>"}");
                }
            }
        }
    }

    private static void VerifyExpectedGoDiagnostics(
        IReadOnlyList<OracleResponse> goSnapshots,
        IReadOnlyList<DifferentialCase> cases)
    {
        for (int caseIndex = 0; caseIndex < cases.Count; caseIndex++)
        {
            DifferentialCase item = cases[caseIndex];
            if (item.ExpectedDiagnosticCodes is not { } expected)
            {
                continue;
            }

            int[] actual = ReadGoDiagnosticCodes(goSnapshots[caseIndex].Lines);
            if (!actual.AsSpan().SequenceEqual(expected))
            {
                throw new InvalidDataException(
                    $"Go diagnostic code mismatch in case '{item.Id}': " +
                    $"expected [{string.Join(", ", expected)}], actual [{string.Join(", ", actual)}].");
            }
        }
    }

    private static int[] ReadGoDiagnosticCodes(string[] lines)
    {
        const string prefix = "file.0.first.";
        const string codeMarker = ".code\t";
        var indexedCodes = new List<(int Index, int Code)>();
        foreach (string line in lines)
        {
            if (!line.StartsWith(prefix, StringComparison.Ordinal))
            {
                continue;
            }

            int marker = line.IndexOf(codeMarker, StringComparison.Ordinal);
            if (marker < 0)
            {
                continue;
            }

            string indexText = line[prefix.Length..marker];
            if (!int.TryParse(indexText, NumberStyles.None, CultureInfo.InvariantCulture, out int diagnosticIndex) ||
                !int.TryParse(line[(marker + codeMarker.Length)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out int code))
            {
                continue;
            }

            indexedCodes.Add((diagnosticIndex, code));
        }

        return [.. indexedCodes.OrderBy(static item => item.Index).Select(static item => item.Code)];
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
