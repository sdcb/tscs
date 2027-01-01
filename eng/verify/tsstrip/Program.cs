// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/{parser,printer,transformers/tstransforms}.
// Apache-2.0 modifications: offline byte and node-trace differential verifier
// for the TypeScript type-erasure transformer.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Printer.Emit;
using TypeScriptCS.Transformer.TypeScript;
using TypeScriptCS.TsPath;
using ParserClass = TypeScriptCS.Parser.Parser;

namespace TypeScriptTransformerTsStripVerifier;

internal static class Program
{
    private const string RequiredGoVersion = "go1.27.4";

    private static int Main(string[] args)
    {
        string? temporaryDirectory = null;
        try
        {
            string repositoryRoot = FindRepositoryRoot();
            string? requestedUpstream = ParseUpstreamArgument(args);
            string internalRoot = ResolveUpstreamDirectory(repositoryRoot, requestedUpstream);
            temporaryDirectory = PrepareOracleModule(repositoryRoot, internalRoot);

            IReadOnlyList<StripCase> cases = BuildCases();
            List<string> commands = new(cases.Count);
            List<string> expectedLines = new(cases.Count);
            foreach (StripCase stripCase in cases)
            {
                try
                {
                    expectedLines.Add(StripWithTypeScriptCS(stripCase));
                }
                catch (Exception exception)
                {
                    throw new InvalidOperationException(
                        $"TypeScriptCS transformer failed for {stripCase.Name}: {stripCase.Source}\n" +
                        exception.GetType().Name + ": " + exception.Message,
                        exception);
                }

                commands.Add(BuildCommand(stripCase));
            }

            string[] oracleLines = RunOracle(repositoryRoot, temporaryDirectory, commands);
            if (oracleLines.Length != cases.Count)
            {
                throw new InvalidOperationException(
                    $"Go oracle returned {oracleLines.Length} lines for {cases.Count} commands.");
            }

            int totalEmittedBytes = 0;
            int totalNodes = 0;
            int emittedCases = 0;
            int traceOnlyCases = 0;
            for (int index = 0; index < cases.Count; index++)
            {
                string actualLine = oracleLines[index].Trim();
                if (!string.Equals(expectedLines[index], actualLine, StringComparison.Ordinal))
                {
                    ThrowMismatch(cases[index], expectedLines[index], actualLine);
                }

                if (expectedLines[index].Contains('|', StringComparison.Ordinal))
                {
                    string[] parts = expectedLines[index].Split('|', 2);
                    totalEmittedBytes += parts[0].Length / 2;
                    totalNodes += parts[1].Length == 0 ? 0 : parts[1].Split(';').Length;
                    emittedCases++;
                }
                else
                {
                    totalNodes += expectedLines[index].Length == 0 ? 0 : expectedLines[index].Split(';').Length;
                    traceOnlyCases++;
                }
            }

            Console.WriteLine(
                $"PASS {emittedCases} single-pass real Go type-eraser byte differentials and " +
                $"{traceOnlyCases} trace-only branch differentials " +
                $"({totalEmittedBytes} emitted UTF-8 bytes, {totalNodes} transformed AST nodes compared).");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
        finally
        {
            if (temporaryDirectory is not null)
            {
                try
                {
                    if (Directory.Exists(temporaryDirectory))
                    {
                        Directory.Delete(temporaryDirectory, recursive: true);
                    }
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }
        }
    }

    private static string StripWithTypeScriptCS(StripCase stripCase)
    {
        SourceFile sourceFile = ParseSource(stripCase.Source, stripCase.ScriptKind);
        var originals = new HashSet<Node>(ReferenceEqualityComparer.Instance);
        CollectOriginal(sourceFile.AsNode(), originals);

        var compilerOptions = new CompilerOptions();
        if (stripCase.VerbatimModuleSyntax)
        {
            compilerOptions.VerbatimModuleSyntax = Tristate.TSTrue;
        }

        if (stripCase.ExperimentalDecorators)
        {
            compilerOptions.ExperimentalDecorators = Tristate.TSTrue;
        }

        if (stripCase.PreserveConstEnums)
        {
            compilerOptions.PreserveConstEnums = Tristate.TSTrue;
        }

        EmitContext emitContext = EmitContext.NewEmitContext();
        var transformer = new TypeEraserTransformer(compilerOptions, emitContext);
        SourceFile transformed = transformer.TransformSourceFile(sourceFile);

        var records = new List<string>();
        AppendTrace(transformed.AsNode(), emitContext, originals, records);
        string trace = string.Join(';', records);
        if (!stripCase.EmitOutput)
        {
            return trace;
        }

        var printer = new Printer(
            new PrinterOptions
            {
                NewLine = NewLineKind.LF,
                RemoveComments = stripCase.RemoveComments,
            },
            new PrintHandlers(),
            emitContext);
        string emitted = printer.Emit(transformed.AsNode(), transformed);
        VerifyExpectedOutput(stripCase, emitted);
        string outputHex = Convert.ToHexString(Encoding.UTF8.GetBytes(emitted)).ToLowerInvariant();
        return outputHex + "|" + trace;
    }

    private static void VerifyExpectedOutput(StripCase stripCase, string emitted)
    {
        if (stripCase.RequiredOutput is not null)
        {
            foreach (string fragment in stripCase.RequiredOutput)
            {
                if (!emitted.Contains(fragment, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        $"Expected TypeEraser boundary output for {stripCase.Name} to contain " +
                        $"{JsonSerializer.Serialize(fragment)}, but got {JsonSerializer.Serialize(emitted)}.");
                }
            }
        }

        if (stripCase.ForbiddenOutput is not null)
        {
            foreach (string fragment in stripCase.ForbiddenOutput)
            {
                if (emitted.Contains(fragment, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        $"Expected TypeEraser boundary output for {stripCase.Name} not to contain " +
                        $"{JsonSerializer.Serialize(fragment)}, but got {JsonSerializer.Serialize(emitted)}.");
                }
            }
        }
    }

    private static SourceFile ParseSource(string source, ScriptKind scriptKind)
    {
        string fileName = scriptKind switch
        {
            ScriptKind.JS => "/main.js",
            ScriptKind.JSX => "/main.jsx",
            ScriptKind.TSX => "/main.tsx",
            _ => "/main.ts",
        };
        return ParserClass.ParseSourceFile(
            new SourceFileParseOptions
            {
                FileName = new RootedFilePath(fileName),
                PathKey = new PathKey(fileName),
            },
            source,
            scriptKind);
    }

    private static void CollectOriginal(Node node, HashSet<Node> originals)
    {
        originals.Add(node);
        node.ForEachChild(child =>
        {
            CollectOriginal(child, originals);
            return false;
        });
    }

    private static void AppendTrace(
        Node node,
        EmitContext emitContext,
        HashSet<Node> originals,
        List<string> records)
    {
        string originalKind = emitContext.Original(node)?.KindString() ?? "-";
        string typeNodeText = emitContext.GetTypeNode(node) is { } typeNode
            ? $"{typeNode.KindString()}:{typeNode.Pos()}:{typeNode.End()}"
            : "-";
        int same = originals.Contains(node) ? 1 : 0;
        records.Add(string.Join(
            ':',
            node.KindString(),
            node.Pos().ToString(CultureInfo.InvariantCulture),
            node.End().ToString(CultureInfo.InvariantCulture),
            ((uint)node.Flags).ToString(CultureInfo.InvariantCulture),
            same.ToString(CultureInfo.InvariantCulture),
            originalKind,
            typeNodeText));
        node.ForEachChild(child =>
        {
            AppendTrace(child, emitContext, originals, records);
            return false;
        });
    }

    private static void ThrowMismatch(StripCase stripCase, string expectedLine, string actualLine)
    {
        if (stripCase.EmitOutput)
        {
            string[] expectedParts = expectedLine.Split('|', 2);
            string[] actualParts = actualLine.Split('|', 2);
            if (!string.Equals(expectedParts[0], actualParts[0], StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"Go type-eraser byte mismatch for {stripCase.Name}:\n" +
                    $"  source:   {JsonSerializer.Serialize(stripCase.Source)}\n" +
                    $"  C# bytes: {expectedParts[0]}\n" +
                    $"  Go bytes: {actualParts[0]}\n" +
                    $"  C# text:  {JsonSerializer.Serialize(DecodeHex(expectedParts[0]))}\n" +
                    $"  Go text:  {JsonSerializer.Serialize(DecodeHex(actualParts[0]))}");
            }
        }

        string expectedTraceText = expectedLine.Contains('|', StringComparison.Ordinal)
            ? expectedLine.Split('|', 2)[1]
            : expectedLine;
        string actualTraceText = actualLine.Contains('|', StringComparison.Ordinal)
            ? actualLine.Split('|', 2)[1]
            : actualLine;
        string[] expectedTrace = expectedTraceText.Split(';');
        string[] actualTrace = actualTraceText.Split(';');
        int mismatchIndex = 0;
        while (mismatchIndex < expectedTrace.Length &&
               mismatchIndex < actualTrace.Length &&
               string.Equals(expectedTrace[mismatchIndex], actualTrace[mismatchIndex], StringComparison.Ordinal))
        {
            mismatchIndex++;
        }

        string expectedRecord = mismatchIndex < expectedTrace.Length ? expectedTrace[mismatchIndex] : "<missing>";
        string actualRecord = mismatchIndex < actualTrace.Length ? actualTrace[mismatchIndex] : "<missing>";
        throw new InvalidOperationException(
            $"Go transformed-node trace mismatch for {stripCase.Name} at node {mismatchIndex}:\n" +
            $"  source:   {JsonSerializer.Serialize(stripCase.Source)}\n" +
            $"  C# count: {expectedTrace.Length}, Go count: {actualTrace.Length}\n" +
            $"  C# node:  {expectedRecord}\n" +
            $"  Go node:  {actualRecord}");
    }

    private static IReadOnlyList<StripCase> BuildCases()
    {
        return
        [
            new("variable annotation", "var x: number = 1;"),
            new("variable list annotations", "let a: string, b: boolean = false, c;"),
            new("type declarations before variable", "type T = number;\ninterface I { value: string }\nconst x: T = 1;"),
            new("ambient declarations", "declare var d: number;\ndeclare function f(x: string): void;\ndeclare class C {}\nlet live: string = \"ok\";"),
            new("angle type assertion", "const n = <number>value;"),
            new("as expression", "const s = value as string;"),
            new("non-null assertion", "const x = maybe!;"),
            new("satisfies expression", "const checked = value satisfies Shape;"),
            new("parenthesized as chain", "const r = (value as number).toFixed();"),
            new("parenthesized angle assertion", "const r = (<number>value).toFixed();"),
            new("nested type assertions", "const n = ((value as unknown) as number);"),
            new("const assertion", "const c = [1, 2] as const;"),
            new("generic runtime calls", "f<string>(x);\nnew Box<number>();\ntag<string>`body`;"),
            new("generic function with parameters", "function f<T>(this: void, a: number, b?: string): boolean { return true; }"),
            new("generic arrow function", "const f = <T>(x: T): T => x;"),
            new("function overload elision", "function f(x: string): string;\nfunction f(x: unknown) { return x; }"),
            new("class members and heritage", "class C<T> extends Base<T> implements I, J {\n    public x: number;\n    private y?: string = \"y\";\n    declare z: boolean;\n    static m<U>(a: U): U { return a; }\n    constructor(public a: number, readonly b: string) { super(); }\n    get v(): number { return 1; }\n}"),
            new("class expression", "const C = class Named<T> extends Base<T> implements I { public x: number; m(v: T): void {} };"),
            new("abstract class elision", "abstract class A { abstract get x(): number; abstract set x(v: number); abstract m(): void; } "),
            new("standalone overload", "function f(x: number): void;"),
            new("binary in operator", "const has = \"x\" in obj;"),
            new("utf8 identifier offsets", "const café: number = 1;"),
            new("parenthesized assertion expression", "const p = (x as number);"),
            new("optional chain non-null", "obj?.x!;"),
            new("object literal typed values", "const o = { value: input as string, check: input! };"),
            new("generic identity function", "function identity<T>(value: T): T { return value as T; }"),
            new("plain javascript identity", "var x = 1; x += 2;"),
            new("expression with type arguments", "F<T>;"),
            new("accessor bodies created", "class C { get m(): number; set m(v: number); }"),
            new("class constructor and method overloads", "class M { constructor(x: string); constructor(x: unknown) {} m(x: string): void; m(x: unknown): void {} }"),
            new("decorated abstract and declare fields", "class D { @dec abstract y: string; @dec declare x: number; }", ExperimentalDecorators: true),
            new("uninstantiated namespace elision", "namespace N { export interface I {} }"),
            new("namespace export elision", "export as namespace Library;"),
            new("prefix and postfix class fields", "class F { readonly a: number = 1; public static b?: string; protected c!: boolean; override m(): void {} }"),
            new("optional and rest parameters", "function g(a?: number, ...rest: string[]): void {}"),
            new("instantiated namespace", "namespace N { export const x: number = 1; }"),
            new("dotted instantiated namespace", "namespace A.B { export const x = 1; }"),
            new("type-only imports and mixed imports", "import \"side\";\nimport type { A } from \"m\";\nimport { type B, C } from \"n\";\nC();"),
            new("default import with type-only named bindings", "import D, { type A } from \"m\";\nD();"),
            new("verbatim module syntax empty bindings", "import { type A } from \"m\";\nexport { type B } from \"n\";", VerbatimModuleSyntax: true),
            new("import equals type elision", "import type X = require(\"m\");\nimport Y = require(\"n\");"),
            new("export declaration erasure", "export type { A } from \"m\";\nexport { type B, C } from \"n\";\nexport {};\nexport * from \"p\";"),
            new("const enum left for runtime transform", "const enum E { A = 1 }\nconst x = E.A;", RequiredOutput: ["const enum E"]),
            new("const enum preserve option member visit", "const enum E { A = 1 }\nconst x = E.A;", PreserveConstEnums: true, RequiredOutput: ["const enum E"]),
            new("jsx self-closing type arguments", "const node = <x<T> />;", ScriptKind: ScriptKind.TSX, EmitOutput: false),
            new("jsx opening element type arguments", "const node = <x<T>></x>;", ScriptKind: ScriptKind.TSX, EmitOutput: false),
            new("jsdoc export assignment type", "/** @type {import(\"./a\").Foo} */\nexport default foo;", ScriptKind: ScriptKind.JS),
            new("jsdoc wrapped nullable type", "const obj = {\n    /** @type {?number} */\n    p: null\n};", ScriptKind: ScriptKind.JS),
            new("multiline typed module", "import type { Config } from \"./config\";\nimport { type Logger, createLogger } from \"./logger\";\n\nexport interface ServiceOptions {\n    retries: number;\n    logger?: Logger;\n}\n\nexport type ServiceFactory<T extends object> = (options: ServiceOptions) => T;\n\nexport class Service<T extends object> {\n    private readonly logger: Logger;\n    constructor(private readonly options: ServiceOptions, source?: T) {\n        this.logger = createLogger(\"service\");\n    }\n\n    public create<U extends T>(input: U): U {\n        return input as U;\n    }\n}", RequiredOutput: ["constructor(private readonly options, source)", "create(input)", "return input;"], ForbiddenOutput: ["type Logger", "ServiceOptions", "as U"]),
            new("multiline generic function and assertions", "function map<T, U>(items: readonly T[], convert: (value: T, index: number) => U): U[] {\n    const output: U[] = [];\n    for (let index = 0; index < items.length; index++) {\n        const item = items[index] as T;\n        output.push(convert(item!, index) satisfies U);\n    }\n    return output as U[];\n}", RequiredOutput: ["function map(items, convert)", "convert(item, index)"], ForbiddenOutput: ["satisfies", "as T", "as U", ": U[]"]),
            new("multiline namespace and overloads", "export namespace MathTools {\n    export interface Point { x: number; y: number; }\n    export function normalize(value: number): number;\n    export function normalize(value: string): string;\n    export function normalize(value: number | string): number | string {\n        return value as number | string;\n    }\n    export const origin: Point = { x: 0, y: 0 };\n}", RequiredOutput: ["export namespace MathTools", "export function normalize(value)"], ForbiddenOutput: ["interface Point", "as number"]),
            new("multiline imports exports and assertions", "import DefaultThing, { type A, B as C } from \"pkg\";\nimport * as types from \"./types\";\nimport type * as OnlyTypes from \"./only-types\";\nexport type { A } from \"./types\";\nexport { type A as Alias, C } from \"./pkg\";\nexport const result: number = compute<number>(input!) as number;", RequiredOutput: ["import DefaultThing, { B as C } from \"pkg\";", "import * as types from \"./types\";", "export { C } from \"./pkg\";"], ForbiddenOutput: ["type A", "OnlyTypes", "Alias", "as number"]),
            new("multiline runtime enum syntax", "export enum Status {\n    Ready = 1,\n    Busy = 2\n}\nexport const enum Flag {\n    On = 1,\n    Off = 0\n}\nconst current: Status = Status.Ready;\nconst enabled = (current as number) > 0 satisfies boolean;", RequiredOutput: ["export enum Status", "export const enum Flag", "const current = Status.Ready", "const enabled = current > 0"], ForbiddenOutput: [": Status", "as number", "satisfies"]),
            new("multiline ambient declarations", "declare namespace External {\n    const value: number;\n}\ndeclare module \"virtual\" {\n    export function run<T>(input: T): T;\n}\nexport declare class AmbientOnly {\n    readonly id: string;\n}\nexport function live(value: number): number {\n    return value!;\n}", RequiredOutput: ["export function live(value)", "return value;"], ForbiddenOutput: ["declare namespace", "AmbientOnly", ": number"]),
            new("multiline abstract class and parameter properties", "abstract class Repository<T> implements Disposable {\n    abstract find(id: string): Promise<T>;\n    declare cache: Map<string, T>;\n    protected constructor(private readonly name: string) {}\n    async save(entity: T): Promise<void> {\n        await this.write(entity as T);\n    }\n}", RequiredOutput: ["class Repository", "constructor(private readonly name)", "async save(entity)", "await this.write(entity)"], ForbiddenOutput: ["abstract", "implements", "declare cache", "as T"]),
            new("multiline comments with erased declarations", "// keep leading runtime comment\nexport interface Removed {\n    id: string;\n}\n\n/** Exported value. */\nexport function identity<T>(value: T): T { // preserve trailing comment\n    return value as T;\n}\n", RemoveComments: false, RequiredOutput: ["/** Exported value. */", "export function identity(value)"], ForbiddenOutput: ["interface Removed", "// keep leading runtime comment", "// preserve trailing comment", "as T", ": T"]),
        ];
    }

    private static string BuildCommand(StripCase stripCase)
    {
        return string.Join(
            ' ',
            stripCase.EmitOutput ? "strip" : "trace",
            ((int)stripCase.ScriptKind).ToString(CultureInfo.InvariantCulture),
            BoolBit(stripCase.VerbatimModuleSyntax),
            BoolBit(stripCase.ExperimentalDecorators),
            BoolBit(stripCase.PreserveConstEnums),
            BoolBit(stripCase.RemoveComments),
            WireHex(stripCase.Source));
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

        throw new ArgumentException("Usage: TypeScriptTransformerTsStripVerifier [--upstream <tsc-root-or-internal>]");
    }

    private static string FindRepositoryRoot()
    {
        string[] starts = [Directory.GetCurrentDirectory(), AppContext.BaseDirectory];
        foreach (string start in starts)
        {
            for (DirectoryInfo? directory = new(start); directory is not null; directory = directory.Parent)
            {
                if (File.Exists(Path.Combine(directory.FullName, "TypeScriptCS.slnx")) &&
                    Directory.Exists(Path.Combine(directory.FullName, "eng", "verify", "tsstrip")))
                {
                    return directory.FullName;
                }
            }
        }

        throw new DirectoryNotFoundException("Could not locate the TypeScriptCS repository root.");
    }

    private static string ResolveUpstreamDirectory(string repositoryRoot, string? requestedUpstream)
    {
        string[] candidates = requestedUpstream is null
            ? [Path.Combine(repositoryRoot, ".reference", "TypeScript", "tsc", "internal")]
            : [requestedUpstream];
        foreach (string candidate in candidates)
        {
            foreach (string internalDirectory in CandidateInternalDirectories(candidate))
            {
                if (HasRequiredUpstreamFiles(internalDirectory))
                {
                    return Path.GetFullPath(internalDirectory);
                }
            }
        }

        throw new DirectoryNotFoundException("Could not locate the read-only upstream tsc/internal directory.");
    }

    private static IEnumerable<string> CandidateInternalDirectories(string candidate)
    {
        string fullPath = Path.GetFullPath(candidate);
        yield return fullPath;
        yield return Path.Combine(fullPath, "internal");
        yield return Path.Combine(fullPath, "tsc", "internal");
    }

    private static bool HasRequiredUpstreamFiles(string internalDirectory)
    {
        string tscRoot = Path.GetFullPath(Path.Combine(internalDirectory, ".."));
        return File.Exists(Path.Combine(tscRoot, "go.mod")) &&
               File.Exists(Path.Combine(tscRoot, "go.sum")) &&
               File.Exists(Path.Combine(internalDirectory, "printer", "printer.go")) &&
               File.Exists(Path.Combine(internalDirectory, "parser", "parser.go")) &&
               File.Exists(Path.Combine(internalDirectory, "transformers", "tstransforms", "typeeraser.go"));
    }

    private static string PrepareOracleModule(string repositoryRoot, string internalRoot)
    {
        string temporaryDirectory = Path.Combine(
            repositoryRoot,
            ".scratch",
            "verify",
            "tsstrip-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(temporaryDirectory);
        try
        {
            string tscRoot = Path.GetFullPath(Path.Combine(internalRoot, ".."));
            string normalizedRoot = tscRoot.Replace('\\', '/');
            string goMod =
                "module github.com/microsoft/TypeScript/tsc/tsstriporacle\n\n" +
                "go 1.27\n\n" +
                "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
                "replace github.com/microsoft/TypeScript/tsc => " + JsonSerializer.Serialize(normalizedRoot) + "\n";
            File.WriteAllText(Path.Combine(temporaryDirectory, "go.mod"), goMod, new UTF8Encoding(false));
            File.Copy(Path.Combine(tscRoot, "go.sum"), Path.Combine(temporaryDirectory, "go.sum"));
            File.Copy(
                Path.Combine(AppContext.BaseDirectory, "oracle", "main.go"),
                Path.Combine(temporaryDirectory, "main.go"));
            return temporaryDirectory;
        }
        catch
        {
            Directory.Delete(temporaryDirectory, recursive: true);
            throw;
        }
    }

    private static string ResolveGoExecutable()
    {
        string? configured = Environment.GetEnvironmentVariable("TSCS_GO1274");
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured))
        {
            return configured;
        }

        string? moduleCache = Environment.GetEnvironmentVariable("GOMODCACHE");
        if (string.IsNullOrWhiteSpace(moduleCache))
        {
            moduleCache = QueryGoModuleCache();
        }

        if (!string.IsNullOrWhiteSpace(moduleCache))
        {
            string cachedToolchain = Path.Combine(
                moduleCache,
                "golang.org",
                $"toolchain@v0.0.1-{RequiredGoVersion}.{GetGoPlatform()}",
                "bin",
                OperatingSystem.IsWindows() ? "go.exe" : "go");
            if (File.Exists(cachedToolchain))
            {
                return cachedToolchain;
            }
        }

        return "go";
    }

    private static string? QueryGoModuleCache()
    {
        try
        {
            ProcessStartInfo startInfo = new()
            {
                FileName = "go",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            startInfo.ArgumentList.Add("env");
            startInfo.ArgumentList.Add("GOMODCACHE");
            startInfo.Environment["GOTOOLCHAIN"] = "local";
            startInfo.Environment["GOWORK"] = "off";
            startInfo.Environment["GOPROXY"] = "off";
            using Process process = Process.Start(startInfo) ?? throw new InvalidOperationException();
            string output = process.StandardOutput.ReadToEnd().Trim();
            _ = process.StandardError.ReadToEnd();
            process.WaitForExit(10_000);
            return process.ExitCode == 0 && output.Length != 0 ? output : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static string GetGoPlatform()
    {
        string os = OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "darwin" : "linux";
        string architecture = RuntimeInformation.OSArchitecture switch
        {
            Architecture.X64 => "amd64",
            Architecture.Arm64 => "arm64",
            Architecture.X86 => "386",
            _ => RuntimeInformation.OSArchitecture.ToString().ToLowerInvariant(),
        };
        return $"{os}-{architecture}";
    }

    private static string[] RunOracle(
        string repositoryRoot,
        string temporaryDirectory,
        IReadOnlyList<string> commands)
    {
        _ = repositoryRoot;
        string goExecutable = ResolveGoExecutable();
        ProcessStartInfo startInfo = new()
        {
            FileName = goExecutable,
            WorkingDirectory = temporaryDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        startInfo.ArgumentList.Add("run");
        startInfo.ArgumentList.Add("-mod=mod");
        startInfo.ArgumentList.Add(".");
        startInfo.Environment["GOTOOLCHAIN"] = Path.IsPathRooted(goExecutable) ? "local" : RequiredGoVersion;
        startInfo.Environment["GOWORK"] = "off";
        startInfo.Environment["GOPROXY"] = "off";
        startInfo.Environment.Remove("GOSUMDB");

        using Process process = new() { StartInfo = startInfo };
        if (!process.Start())
        {
            throw new InvalidOperationException("Unable to start the Go oracle process.");
        }

        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = process.StandardError.ReadToEndAsync();
        try
        {
            foreach (string command in commands)
            {
                process.StandardInput.WriteLine(command);
            }
        }
        catch (IOException)
        {
        }
        finally
        {
            try
            {
                process.StandardInput.Close();
            }
            catch (IOException)
            {
            }
        }

        if (!process.WaitForExit(180_000))
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("The Go type-eraser oracle exceeded 180 seconds.");
        }

        string standardOutput = stdoutTask.GetAwaiter().GetResult();
        string standardError = stderrTask.GetAwaiter().GetResult();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"Go oracle exited with code {process.ExitCode}: {standardError.Trim()}");
        }

        string normalized = standardOutput.Replace("\r\n", "\n", StringComparison.Ordinal);
        if (normalized.EndsWith('\n'))
        {
            normalized = normalized[..^1];
        }

        return normalized.Length == 0 ? [] : normalized.Split('\n');
    }

    private static string DecodeHex(string hex)
    {
        try
        {
            return Encoding.UTF8.GetString(Convert.FromHexString(hex));
        }
        catch (Exception)
        {
            return "<invalid>";
        }
    }

    private static string BoolBit(bool value) => value ? "1" : "0";

    private static string WireHex(string value)
    {
        return Convert.ToHexString(Encoding.UTF8.GetBytes(value)).ToLowerInvariant();
    }
}

internal sealed record StripCase(
    string Name,
    string Source,
    bool VerbatimModuleSyntax = false,
    bool ExperimentalDecorators = false,
    bool PreserveConstEnums = false,
    bool EmitOutput = true,
    ScriptKind ScriptKind = ScriptKind.TS,
    bool RemoveComments = true,
    string[]? RequiredOutput = null,
    string[]? ForbiddenOutput = null);
