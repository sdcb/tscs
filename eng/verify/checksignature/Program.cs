// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// .reference/TypeScript/tsc/internal/checker/checker.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: standalone differential verifier for the TypeScriptCS
// Checker/SignatureChecking slice and its type-literal index-signature entry.
// It runs identical temporary projects through the real Program/Checker path and
// the pinned Go checker, then compares exact diagnostic fields and UTF-8 source
// ranges.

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
using AstApi = TypeScriptCS.Ast.Ast;
using CheckerApi = TypeScriptCS.Checker.Checker;
using CheckerProgram = TypeScriptCS.Checker.Program;
using Diagnostic = TypeScriptCS.Ast.Diagnostic;
using TsPathUtil = TypeScriptCS.TsPath.TsPath;

namespace CheckSignatureVerifier;

internal sealed record OracleRequest(string Id, string Config, string Root, string Mode = "signature");

internal sealed record OracleResponse(string Id, string Error, string[] Lines);

internal sealed record DifferentialCase(
    string Id,
    string Config,
    Dictionary<string, string> Files,
    string Mode = "signature");

internal static class Program
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = false,
    };

    private const string BaseConfig = """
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

    private const string NoImplicitAnyConfig = """
        {
          "compilerOptions": {
            "noLib": true,
            "strict": true,
            "noImplicitAny": true,
            "target": "es2022",
            "module": "esnext",
            "moduleResolution": "bundler"
          },
          "files": ["src/main.ts"]
        }
        """;

    private const string ErasableConfig = """
        {
          "compilerOptions": {
            "noLib": true,
            "strict": true,
            "noImplicitAny": false,
            "erasableSyntaxOnly": true,
            "target": "es2022",
            "module": "esnext",
            "moduleResolution": "bundler"
          },
          "files": ["src/main.ts"]
        }
        """;

    private static async Task<int> Main(string[] args)
    {
        string? temporaryDirectory = null;
        try
        {
            Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            string repositoryRoot = FindRepositoryRoot();
            string upstreamInternal = ResolveUpstreamInternal(repositoryRoot, args);
            string upstreamRoot = Directory.GetParent(upstreamInternal)?.FullName
                ?? throw new DirectoryNotFoundException("Upstream internal directory has no parent.");

            temporaryDirectory = Path.Combine(
                Path.GetTempPath(),
                "tscs-checksignature-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
            Directory.CreateDirectory(temporaryDirectory);
            string fixtureContainer = Path.Combine(temporaryDirectory, "fixtures");
            Directory.CreateDirectory(fixtureContainer);

            List<DifferentialCase> cases = BuildCases();
            var requests = new List<OracleRequest>(cases.Count);
            var csSnapshots = new List<OracleResponse>(cases.Count);
            int observationCount = 0;
            foreach (DifferentialCase fixture in cases)
            {
                string projectRoot = CreateFixture(Path.Combine(fixtureContainer, fixture.Id), fixture.Files);
                var request = new OracleRequest(
                    fixture.Id,
                    "tsconfig.json",
                    projectRoot.Replace('\\', '/'),
                    fixture.Mode);
                requests.Add(request);
                string[] lines = RunCSide(request);
                observationCount += lines.Length;
                csSnapshots.Add(new OracleResponse(fixture.Id, string.Empty, lines));
            }

            await File.WriteAllTextAsync(
                Path.Combine(temporaryDirectory, "requests.json"),
                JsonSerializer.Serialize(requests, JsonOptions),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            List<OracleResponse> goSnapshots = await RunGoOracleAsync(
                repositoryRoot,
                upstreamInternal,
                upstreamRoot,
                temporaryDirectory,
                requests);
            CompareSnapshots(csSnapshots, goSnapshots);
            ValidateCorpusSignals(csSnapshots);

            int unsupported = VerifyUnsupportedFailures(fixtureContainer);
            Console.WriteLine(
                $"PASS checker signature: {observationCount.ToString(CultureInfo.InvariantCulture)} " +
                "Go differential observations cover signature grammar, type parameters and " +
                "constraints/defaults, parameters, rest, this/new, initializers, parameter " +
                "properties, return types, noImplicitAny, nested function types, accessors, " +
                "generic type references, and type-literal index signature constraints and " +
                "duplicates; " +
                $"{unsupported.ToString(CultureInfo.InvariantCulture)} unsupported paths failed explicitly.");
            return 0;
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
        finally
        {
            if (temporaryDirectory is not null && Directory.Exists(temporaryDirectory))
            {
                Directory.Delete(temporaryDirectory, recursive: true);
            }
        }
    }

    private static List<DifferentialCase> BuildCases()
    {
        static string Source(params string[] lines) => string.Join('\n', lines) + "\n";
        static Dictionary<string, string> Files(string config, string source) =>
            new(StringComparer.Ordinal)
            {
                ["tsconfig.json"] = config,
                ["src/main.ts"] = source,
            };

        return
        [
            new("sig.emptyFunctionType", BaseConfig, Files(BaseConfig, Source("type F = () => void;"))),
            new("sig.callAndConstruct", BaseConfig, Files(BaseConfig, Source(
                "interface I { (value: string): number; new (value: string): I; }"))),
            new("sig.constructorType", BaseConfig, Files(BaseConfig, Source(
                "type C = new (value: string) => { x: number; };"))),
            new("sig.methodAndIndex", BaseConfig, Files(BaseConfig, Source(
                "interface I<T extends string = \"x\"> {",
                "  m(value: T, optional?: number): T;",
                "  [key: string]: number;",
                "}"))),
            new("sig.genericFunction", BaseConfig, Files(BaseConfig, Source(
                "function f<T extends string = \"x\">(value: T, flag?: boolean): T { return value; }"))),
            new("sig.grammarRestOptional", BaseConfig, Files(BaseConfig, Source(
                "type F = (...args?: any) => void;"))),
            new("sig.grammarRequiredAfterOptional", BaseConfig, Files(BaseConfig, Source(
                "type F = (x?: number, y: string) => void;"))),
            new("sig.nestedFunctionType", BaseConfig, Files(BaseConfig, Source(
                "type F = (x: number) => (y: string) => boolean;"))),
            new("sig.typeLiteralReturn", BaseConfig, Files(BaseConfig, Source(
                "type F = () => { x: string; };"))),
            new("sig.genericConstraintMismatch", BaseConfig, Files(BaseConfig, Source(
                "type F = <T extends string = number>() => T;"))),
            new("sig.requiredAfterOptional", BaseConfig, Files(BaseConfig, Source(
                "type F = <T = string, U>() => T;"))),
            new("sig.forwardDefault", BaseConfig, Files(BaseConfig, Source(
                "type F = <T = U, U = string>() => T;"))),
            new("sig.duplicateTypeParam", BaseConfig, Files(BaseConfig, Source(
                "type F = <T, T>() => T;"))),
            new("sig.reservedTypeParam", BaseConfig, Files(BaseConfig, Source(
                "type F = <string>() => string;"))),
            new("sig.thisNotFirst", BaseConfig, Files(BaseConfig, Source(
                "type F = (x: string, this: {}) => void;"))),
            new("sig.constructThis", BaseConfig, Files(BaseConfig, Source(
                "interface I { new (this: {}, x: string): I; }"))),
            new("sig.restNonArray", BaseConfig, Files(BaseConfig, Source(
                "type F = (...args: null) => void;"))),
            new("sig.restReadonlyArrayRelation", BaseConfig, Files(BaseConfig, Source(
                "interface Array<T> {}",
                "interface ReadonlyArray<T> {}",
                "type F = (...args: string[]) => void;"))),
            new("sig.parameterInitializerSignature", BaseConfig, Files(BaseConfig, Source(
                "type F = (x: number = 1) => void;"))),
            new("sig.parameterInitializerMismatch", BaseConfig, Files(BaseConfig, Source(
                "function f(x: number = \"a\"): void {}"))),
            new("sig.parameterPropertyOutsideConstructor", BaseConfig, Files(BaseConfig, Source(
                "class C { m(public x: string) {} }"))),
            new("sig.parameterPropertyConstructor", BaseConfig, Files(BaseConfig, Source(
                "class C { constructor(public x: string) {} }"))),
            new("sig.parameterPropertyConstructorName", BaseConfig, Files(BaseConfig, Source(
                "class C { constructor(public constructor: string) {} }"))),
            new("sig.parameterPropertyErasable", ErasableConfig, Files(ErasableConfig, Source(
                "class C { constructor(public x: string) {} }"))),
            new("sig.noImplicitAnySignatures", NoImplicitAnyConfig, Files(NoImplicitAnyConfig, Source(
                "interface I { (); new (); }"))),
            new("sig.noImplicitAnyIndex", NoImplicitAnyConfig, Files(NoImplicitAnyConfig, Source(
                "interface I { [key: string]; }"))),
            new("sig.generatorVoid", BaseConfig, Files(BaseConfig, Source(
                "function* g(): void {}"))),
            new("sig.genericTypeReferenceConstraint", BaseConfig, Files(BaseConfig, Source(
                "interface Box<T extends string> {}",
                "type F = (x: Box<number>) => void;"))),
            new("sig.accessors", BaseConfig, Files(BaseConfig, Source(
                "class C { get x(this: {}): number { return 1; } set x(this: {}, value: number) {} }"))),
            new("sig.typeLiteralIndexReturn", BaseConfig, Files(BaseConfig, Source(
                "type F = () => { [key: string]: number; };"))),
            new("sig.typeLiteralIndexReturnGrammar", BaseConfig, Files(BaseConfig, Source(
                "type F = () => { [key: boolean]: number; };"))),
            new("typeLiteral.indexValid", BaseConfig, Files(BaseConfig, Source(
                "type T = { x: number; [key: string]: number; };")), "typeLiteral"),
            new("typeLiteral.indexGrammar", BaseConfig, Files(BaseConfig, Source(
                "type T = { [key: boolean]: number; };")), "typeLiteral"),
            new("typeLiteral.indexLiteralKey", BaseConfig, Files(BaseConfig, Source(
                "type T = { [key: \"x\"]: number; };")), "typeLiteral"),
            new("typeLiteral.indexOptional", BaseConfig, Files(BaseConfig, Source(
                "type T = { [key?: string]: number; };")), "typeLiteral"),
            new("typeLiteral.indexNoReturn", NoImplicitAnyConfig, Files(NoImplicitAnyConfig, Source(
                "type T = { [key: string]; };")), "typeLiteral"),
            new("typeLiteral.propertyMismatch", BaseConfig, Files(BaseConfig, Source(
                "type T = { x: string; [key: string]: number; };")), "typeLiteral"),
            new("typeLiteral.numericPropertyMismatch", BaseConfig, Files(BaseConfig, Source(
                "type T = { 1: string; [key: number]: number; };")), "typeLiteral"),
            new("typeLiteral.indexMismatch", BaseConfig, Files(BaseConfig, Source(
                "type T = { [key: string]: number; [key: number]: string; };")), "typeLiteral"),
            new("typeLiteral.duplicateIndex", BaseConfig, Files(BaseConfig, Source(
                "type T = { [key: string]: number; [key: string]: string; };")), "typeLiteral"),
            new("typeLiteral.nestedIndexMismatch", BaseConfig, Files(BaseConfig, Source(
                "type T = { [key: string]: { x: string; [key: string]: number; } };")), "typeLiteral"),
        ];
    }

    private static string[] RunCSide(OracleRequest request)
    {
        var lines = new List<string>();
        try
        {
            if (request.Mode is not ("signature" or "typeLiteral"))
            {
                throw new ArgumentException($"Unknown checker mode '{request.Mode}'.");
            }

            (CheckerProgram program, CheckerApi checker) = LoadProgram(request);
            SourceFile[] files = program.SourceFiles();
            EmitInt(lines, "fileCount", files.Length);
            for (int fileIndex = 0; fileIndex < files.Length; fileIndex++)
            {
                SourceFile file = files[fileIndex];
                string prefix = "file." + fileIndex.ToString(CultureInfo.InvariantCulture);
                Emit(lines, prefix + ".path", Normalize(file.FileName.AsString(), request.Root));

                Diagnostic[]? diagnostics = null;
                if (request.Mode == "typeLiteral")
                {
                    var typeLiteralNodes = new List<Node>();
                    foreach (Node statement in file.Statements?.Nodes ?? [])
                    {
                        CollectTypeLiteralNodes(statement, typeLiteralNodes);
                    }

                    EmitInt(lines, prefix + ".typeLiteralCount", typeLiteralNodes.Count);
                    for (int index = 0; index < typeLiteralNodes.Count; index++)
                    {
                        Node node = typeLiteralNodes[index];
                        string item = prefix + ".typeLiteral." + index.ToString(CultureInfo.InvariantCulture);
                        EmitInt(lines, item + ".pos", node.Pos());
                        EmitInt(lines, item + ".end", node.End());
                        Emit(lines, item + ".kind", node.KindString());
                        diagnostics = checker.CheckTypeLiteralForSignatureCheckingAndGetDiagnostics(node);
                    }
                }
                else
                {
                    var signatureNodes = new List<Node>();
                    foreach (Node statement in file.Statements?.Nodes ?? [])
                    {
                        CollectSignatureNodes(statement, signatureNodes);
                    }

                    EmitInt(lines, prefix + ".signatureCount", signatureNodes.Count);
                    for (int index = 0; index < signatureNodes.Count; index++)
                    {
                        Node node = signatureNodes[index];
                        string item = prefix + ".signature." + index.ToString(CultureInfo.InvariantCulture);
                        EmitInt(lines, item + ".pos", node.Pos());
                        EmitInt(lines, item + ".end", node.End());
                        Emit(lines, item + ".kind", node.KindString());
                        diagnostics = checker.CheckSignatureDeclarationAndGetDiagnostics(node);
                    }
                }

                diagnostics ??= checker.Diagnostics.GetDiagnosticsForFile(file);
                EmitDiagnostics(lines, prefix + ".diagnostics", diagnostics, request.Root);
            }
        }
        catch (Exception exception)
        {
            throw new InvalidOperationException(
                $"C# signature fixture '{request.Id}' failed: {exception.Message}",
                exception);
        }

        return [.. lines];
    }

    private static void CollectSignatureNodes(Node node, List<Node> result)
    {
        if (AstApi.IsFunctionLikeKind(node.Kind))
        {
            result.Add(node);
            return;
        }

        _ = node.ForEachChild(child =>
        {
            CollectSignatureNodes(child, result);
            return false;
        });
    }

    private static void CollectTypeLiteralNodes(Node node, List<Node> result)
    {
        if (node.Kind == Kind.TypeLiteral)
        {
            result.Add(node);
            return;
        }

        _ = node.ForEachChild(child =>
        {
            CollectTypeLiteralNodes(child, result);
            return false;
        });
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

        Diagnostic[]? chain = diagnostic.MessageChain();
        EmitBool(lines, prefix + ".chain.nil", chain is null);
        if (chain is not null)
        {
            EmitInt(lines, prefix + ".chain.length", chain.Length);
            for (int index = 0; index < chain.Length; index++)
            {
                EmitDiagnostic(
                    lines,
                    prefix + ".chain." + index.ToString(CultureInfo.InvariantCulture),
                    chain[index],
                    normalizeRoot);
            }
        }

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

    private static int VerifyUnsupportedFailures(string fixtureContainer)
    {
        (string Id, string Source, string ExpectedToken, string? Config)[] cases =
        [
            ("bindingPattern", "interface I { m({x}: {x: number}): void; }", "binding-pattern parameters", null),
            ("untypedParameter", "interface I { m(x): void; }", "parameters without explicit type annotations", null),
            ("parameterDecorator", "class C { m(@dec x: number): void {} }", "parameter decorators", null),
            ("jsdocParameters", "interface I {\n/** @param x nope */\nm(x: number): void;\n}", "checkUnmatchedJSDocParameters", null),
            ("asyncReturn", "async function f(): number {}", "checkAsyncFunctionReturnType", null),
            ("generatorReturn", "function* g(): number {}", "checkGeneratorInstantiationAssignabilityToReturnType", null),
            ("arrowParameter", "const f = (this: {}) => 1;", "isContextSensitive expression analysis", null),
        ];

        foreach ((string id, string source, string expectedToken, string? config) in cases)
        {
            string projectRoot = CreateFixture(
                Path.Combine(fixtureContainer, "boundary-" + id),
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["tsconfig.json"] = config ?? BaseConfig,
                    ["src/main.ts"] = source,
                });
            var request = new OracleRequest(id, "tsconfig.json", projectRoot.Replace('\\', '/'));
            for (int attempt = 0; attempt < 2; attempt++)
            {
                ExpectUnsupported(() => RunUnsupportedCase(request), expectedToken, id);
            }
        }

        return cases.Length;
    }

    private static void RunUnsupportedCase(OracleRequest request)
    {
        (CheckerProgram program, CheckerApi checker) = LoadProgram(request);
        var signatureNodes = new List<Node>();
        foreach (Node statement in program.SourceFiles().Single().Statements?.Nodes ?? [])
        {
            CollectSignatureNodes(statement, signatureNodes);
        }

        foreach (Node node in signatureNodes)
        {
            checker.CheckSignatureDeclarationForSignatureChecking(node);
        }
    }

    private static void ExpectUnsupported(Action action, string expectedToken, string id)
    {
        try
        {
            action();
        }
        catch (NotSupportedException exception) when (
            exception.Message.Contains(expectedToken, StringComparison.Ordinal))
        {
            return;
        }
        catch (NotSupportedException exception)
        {
            throw new InvalidDataException(
                $"Boundary '{id}' threw an unexpected NotSupportedException: {exception.Message}",
                exception);
        }

        throw new InvalidDataException(
            $"Expected explicit NotSupportedException containing '{expectedToken}' for boundary '{id}'.");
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

    private static async Task<List<OracleResponse>> RunGoOracleAsync(
        string repositoryRoot,
        string upstreamInternal,
        string upstreamRoot,
        string temporaryDirectory,
        List<OracleRequest> requests)
    {
        string oracleMain = Path.Combine(repositoryRoot, "eng", "verify", "checksignature", "oracle", "main.go");
        string oracleHook = Path.Combine(repositoryRoot, "eng", "verify", "checksignature", "oracle_hook.go");
        string goSumPath = Path.Combine(upstreamRoot, "go.sum");
        if (!File.Exists(oracleMain) || !File.Exists(oracleHook) || !File.Exists(goSumPath))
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
        File.Copy(oracleHook, backingHook);

        await File.WriteAllTextAsync(
            Path.Combine(goDirectory, "go.mod"),
            "module github.com/microsoft/TypeScript/tsc/checksignatureoracle\n\n" +
            "go 1.27\n\n" +
            "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
            $"replace github.com/microsoft/TypeScript/tsc => {upstreamRoot.Replace('\\', '/')}\n",
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        string virtualHook = Path.Combine(upstreamInternal, "checker", "zz_tscs_checksignature_oracle.go")
            .Replace('\\', '/');
        string overlayJson = JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["Replace"] = new Dictionary<string, string>
            {
                [virtualHook] = backingHook.Replace('\\', '/'),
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
                        $"Go oracle mismatch in case '{actual.Id}' at line " +
                        $"{(index + 1).ToString(CultureInfo.InvariantCulture)}.\n" +
                        $"C#: {expectedLine ?? "<missing>"}\nGo: {actualLine ?? "<missing>"}");
                }
            }
        }
    }

    private static void ValidateCorpusSignals(IReadOnlyList<OracleResponse> snapshots)
    {
        var byId = snapshots.ToDictionary(static snapshot => snapshot.Id, StringComparer.Ordinal);
        string[] cleanCases =
        [
            "sig.emptyFunctionType",
            "sig.callAndConstruct",
            "sig.constructorType",
            "sig.methodAndIndex",
            "sig.genericFunction",
            "sig.nestedFunctionType",
            "sig.typeLiteralReturn",
            "sig.parameterPropertyConstructor",
            "sig.restReadonlyArrayRelation",
            "sig.typeLiteralIndexReturn",
            "typeLiteral.indexValid",
        ];
        foreach (string id in cleanCases)
        {
            OracleResponse snapshot = byId[id];
            int count = GetDiagnosticCount(snapshot.Lines);
            if (count != 0)
            {
                throw new InvalidDataException(
                    $"Clean signature fixture '{id}' produced {count.ToString(CultureInfo.InvariantCulture)} diagnostics.");
            }
        }

        var expectedCodes = new Dictionary<string, int[]>(StringComparer.Ordinal)
        {
            ["sig.genericConstraintMismatch"] = [2344],
            ["sig.grammarRestOptional"] = [1047],
            ["sig.grammarRequiredAfterOptional"] = [1016],
            ["sig.requiredAfterOptional"] = [2706],
            ["sig.forwardDefault"] = [2744],
            ["sig.duplicateTypeParam"] = [2300],
            ["sig.reservedTypeParam"] = [2368],
            ["sig.thisNotFirst"] = [2680],
            ["sig.constructThis"] = [2681],
            ["sig.restNonArray"] = [2370],
            ["sig.parameterInitializerSignature"] = [2371],
            ["sig.parameterInitializerMismatch"] = [2322],
            ["sig.parameterPropertyOutsideConstructor"] = [2369],
            ["sig.parameterPropertyConstructorName"] = [2398],
            ["sig.parameterPropertyErasable"] = [1294],
            ["sig.noImplicitAnySignatures"] = [7013, 7020],
            ["sig.noImplicitAnyIndex"] = [7062],
            ["sig.generatorVoid"] = [2505],
            ["sig.genericTypeReferenceConstraint"] = [2344],
            ["sig.accessors"] = [2784],
            ["sig.typeLiteralIndexReturnGrammar"] = [1268],
            ["typeLiteral.indexGrammar"] = [1268],
            ["typeLiteral.indexLiteralKey"] = [1337],
            ["typeLiteral.indexOptional"] = [1019],
            ["typeLiteral.indexNoReturn"] = [7062],
            ["typeLiteral.propertyMismatch"] = [2411],
            ["typeLiteral.numericPropertyMismatch"] = [2411],
            ["typeLiteral.indexMismatch"] = [2413],
            ["typeLiteral.duplicateIndex"] = [2374],
            ["typeLiteral.nestedIndexMismatch"] = [2411],
        };
        foreach ((string id, int[] codes) in expectedCodes)
        {
            OracleResponse snapshot = byId[id];
            for (int index = 0; index < codes.Length; index++)
            {
                if (!HasPrimaryDiagnosticCode(snapshot.Lines, codes[index]))
                {
                    throw new InvalidDataException(
                        $"Signature fixture '{id}' did not produce expected diagnostic TS{codes[index].ToString(CultureInfo.InvariantCulture)}.\n" +
                        string.Join('\n', snapshot.Lines));
                }
            }
        }

        var expectedCounts = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["typeLiteral.duplicateIndex"] = 2,
        };
        foreach ((string countId, int expectedCount) in expectedCounts)
        {
            OracleResponse countSnapshot = byId[countId];
            int actualCount = GetDiagnosticCount(countSnapshot.Lines);
            if (actualCount != expectedCount)
            {
                throw new InvalidDataException(
                    $"Signature fixture '{countId}' produced {actualCount.ToString(CultureInfo.InvariantCulture)} " +
                    $"diagnostics; expected {expectedCount.ToString(CultureInfo.InvariantCulture)}.");
            }
        }
    }

    private static int GetDiagnosticCount(string[] lines)
    {
        const string prefix = "file.0.diagnostics.count\t";
        string line = lines.FirstOrDefault(static item => item.StartsWith(prefix, StringComparison.Ordinal))
            ?? throw new InvalidDataException("Signature snapshot is missing its diagnostic count.");
        return int.Parse(line[prefix.Length..], NumberStyles.None, CultureInfo.InvariantCulture);
    }

    private static bool HasPrimaryDiagnosticCode(string[] lines, int expectedCode)
    {
        const string prefix = "file.0.diagnostics.";
        foreach (string line in lines)
        {
            int tab = line.IndexOf('\t', StringComparison.Ordinal);
            if (tab < 0 || !line.StartsWith(prefix, StringComparison.Ordinal))
            {
                continue;
            }

            string key = line[..tab];
            string remainder = key[prefix.Length..];
            int dot = remainder.IndexOf('.', StringComparison.Ordinal);
            if (dot <= 0 ||
                !int.TryParse(remainder[..dot], NumberStyles.None, CultureInfo.InvariantCulture, out _) ||
                !string.Equals(remainder[(dot + 1)..], "code", StringComparison.Ordinal))
            {
                continue;
            }

            if (int.TryParse(line[(tab + 1)..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int code) &&
                code == expectedCode)
            {
                return true;
            }
        }

        return false;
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

    private static string FindRepositoryRoot()
    {
        foreach (string start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            for (DirectoryInfo? directory = new(start); directory is not null; directory = directory.Parent)
            {
                if (File.Exists(Path.Combine(directory.FullName, "TypeScriptCS.slnx")) &&
                    Directory.Exists(Path.Combine(directory.FullName, "eng", "verify", "checksignature")))
                {
                    return directory.FullName;
                }
            }
        }

        throw new DirectoryNotFoundException("Could not locate the repository root.");
    }

    private static string ResolveUpstreamInternal(string repositoryRoot, string[] args)
    {
        string? explicitPath = null;
        for (int index = 0; index < args.Length; index++)
        {
            if (args[index] == "--upstream" && index + 1 < args.Length && explicitPath is null)
            {
                explicitPath = args[++index];
            }
            else
            {
                throw new ArgumentException(
                    $"Unknown or incomplete argument '{args[index]}'. Usage: --upstream <tsc/internal>");
            }
        }

        string[] candidates = explicitPath is not null
            ? [explicitPath]
            :
            [
                Path.Combine(Directory.GetParent(repositoryRoot)?.FullName ?? repositoryRoot, "upstream", "tsc", "internal"),
                Path.Combine(repositoryRoot, ".reference", "TypeScript", "tsc", "internal"),
            ];
        foreach (string candidate in candidates)
        {
            string fullPath = Path.GetFullPath(candidate);
            if (File.Exists(Path.Combine(fullPath, "checker", "checker.go")) &&
                File.Exists(Path.Combine(fullPath, "compiler", "program.go")))
            {
                return fullPath;
            }
        }

        throw new DirectoryNotFoundException(
            "Upstream internal directory not found. Pass --upstream <tsc/internal>; " +
            "for example --upstream .reference/TypeScript/tsc/internal.");
    }
}
