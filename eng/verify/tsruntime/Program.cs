// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/{binder,checker,printer,transformers}.
// Apache-2.0 modifications: differential verifier for the enum/const-enum
// runtime-syntax transform using checker values supplied by the real Go oracle.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Printer.Emit;
using TypeScriptCS.Transformer.RuntimeTypeScript;
using TypeScriptCS.Transformer.TypeScript;
using TypeScriptCS.TsPath;
using AstTools = TypeScriptCS.Ast.Ast;
using BinderClass = TypeScriptCS.Binder.Binder;
using JsNumber = TypeScriptCS.JsNum.Number;
using ParserClass = TypeScriptCS.Parser.Parser;

namespace TypeScriptRuntimeVerifier;

internal static class Program
{
    private const string RequiredGoVersion = "go1.27.4";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private static int Main(string[] args)
    {
        string? temporaryDirectory = null;
        try
        {
            string repositoryRoot = FindRepositoryRoot();
            string? requestedUpstream = ParseUpstreamArgument(args);
            string internalRoot = ResolveUpstreamDirectory(repositoryRoot, requestedUpstream);
            temporaryDirectory = PrepareOracleModule(repositoryRoot, internalRoot);

            IReadOnlyList<EnumCase> cases = BuildCases();
            List<string> commands = new(cases.Count);
            foreach (EnumCase enumCase in cases)
            {
                commands.Add(BuildCommand(enumCase));
            }

            string[] oracleLines = RunOracle(temporaryDirectory, commands);
            if (oracleLines.Length != cases.Count)
            {
                throw new InvalidOperationException(
                    $"Go oracle returned {oracleLines.Length} lines for {cases.Count} commands.");
            }

            int totalEmittedBytes = 0;
            int totalNodes = 0;
            for (int index = 0; index < cases.Count; index++)
            {
                EnumCase enumCase = cases[index];
                string line = oracleLines[index].Trim();
                string[] oracleParts = line.Split('|', 3);
                if (oracleParts.Length != 3)
                {
                    throw new InvalidOperationException($"Invalid Go oracle response for {enumCase.Name}.");
                }

                CheckerData data = DecodeCheckerData(oracleParts[0]);
                (string outputHex, string trace) = TransformWithTypeScriptCS(enumCase, data);
                if (!string.Equals(outputHex, oracleParts[1], StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        $"Go enum runtime byte mismatch for {enumCase.Name}:\n" +
                        $"  source:   {JsonSerializer.Serialize(enumCase.Source)}\n" +
                        $"  C# bytes: {outputHex}\n" +
                        $"  Go bytes: {oracleParts[1]}\n" +
                        $"  C# text:  {JsonSerializer.Serialize(DecodeHex(outputHex))}\n" +
                        $"  Go text:  {JsonSerializer.Serialize(DecodeHex(oracleParts[1]))}");
                }

                if (!string.Equals(trace, oracleParts[2], StringComparison.Ordinal))
                {
                    ThrowTraceMismatch(enumCase, trace, oracleParts[2]);
                }

                totalEmittedBytes += outputHex.Length / 2;
                totalNodes += trace.Length == 0 ? 0 : trace.Split(';').Length;
            }

            VerifyExplicitBoundaries();
            Console.WriteLine(
                $"PASS {cases.Count} real Go checker-backed runtime-syntax byte and node differentials " +
                $"({totalEmittedBytes} emitted UTF-8 bytes, {totalNodes} transformed AST nodes compared) " +
                "and 2 explicit boundary rejections.");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception);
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

    private static (string OutputHex, string Trace) TransformWithTypeScriptCS(
        EnumCase enumCase,
        CheckerData checkerData)
    {
        SourceFile sourceFile = ParseSource(enumCase.Source);
        BinderClass.BindSourceFile(sourceFile);
        var originals = new HashSet<Node>(ReferenceEqualityComparer.Instance);
        CollectOriginal(sourceFile.AsNode(), originals);
        var containerNodes = new Dictionary<(int Pos, int End), Node>();
        CollectContainerNodes(sourceFile.AsNode(), containerNodes);

        var compilerOptions = new CompilerOptions();
        if (enumCase.PreserveConstEnums)
        {
            compilerOptions.PreserveConstEnums = Tristate.TSTrue;
        }

        if (enumCase.IsolatedModules)
        {
            compilerOptions.IsolatedModules = Tristate.TSTrue;
        }

        if (enumCase.Module != ModuleKind.None)
        {
            compilerOptions.Module = enumCase.Module;
        }

        var resolver = new OracleRuntimeSyntaxResolver(checkerData, containerNodes);
        EmitContext emitContext = EmitContext.NewEmitContext();
        var typeEraser = new TypeEraserTransformer(compilerOptions, emitContext);
        SourceFile erased = typeEraser.TransformSourceFile(sourceFile);
        var runtimeTransformer = new EnumRuntimeSyntaxTransformer(compilerOptions, resolver, emitContext);
        SourceFile transformed = runtimeTransformer.TransformSourceFile(erased);

        var printer = new Printer(
            new PrinterOptions
            {
                NewLine = NewLineKind.LF,
                RemoveComments = enumCase.RemoveComments,
            },
            new PrintHandlers(),
            emitContext);
        string emitted = printer.Emit(transformed.AsNode(), transformed);
        string outputHex = Convert.ToHexString(Encoding.UTF8.GetBytes(emitted)).ToLowerInvariant();

        var records = new List<string>();
        AppendTrace(transformed.AsNode(), emitContext, originals, records);
        return (outputHex, string.Join(';', records));
    }

    private static SourceFile ParseSource(string source)
    {
        const string fileName = "/main.ts";
        return ParserClass.ParseSourceFile(
            new SourceFileParseOptions
            {
                FileName = new RootedFilePath(fileName),
                PathKey = new PathKey(fileName),
            },
            source,
            ScriptKind.TS);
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

    private static void CollectContainerNodes(Node node, Dictionary<(int Pos, int End), Node> containers)
    {
        if (AstTools.IsEnumDeclaration(node) || AstTools.IsModuleDeclaration(node))
        {
            containers[(node.Pos(), node.End())] = node;
        }

        node.ForEachChild(child =>
        {
            CollectContainerNodes(child, containers);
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
        int same = originals.Contains(node) ? 1 : 0;
        TextRange comment = emitContext.CommentRange(node);
        TextRange sourceMap = emitContext.SourceMapRange(node);
        records.Add(string.Join(
            ':',
            node.KindString(),
            node.Pos().ToString(CultureInfo.InvariantCulture),
            node.End().ToString(CultureInfo.InvariantCulture),
            ((uint)node.Flags).ToString(CultureInfo.InvariantCulture),
            same.ToString(CultureInfo.InvariantCulture),
            originalKind,
            comment.Pos.ToString(CultureInfo.InvariantCulture),
            comment.End.ToString(CultureInfo.InvariantCulture),
            sourceMap.Pos.ToString(CultureInfo.InvariantCulture),
            sourceMap.End.ToString(CultureInfo.InvariantCulture),
            ((uint)emitContext.EmitFlags(node)).ToString(CultureInfo.InvariantCulture)));
        node.ForEachChild(child =>
        {
            AppendTrace(child, emitContext, originals, records);
            return false;
        });
    }

    private static CheckerData DecodeCheckerData(string encoded)
    {
        byte[] bytes = Convert.FromBase64String(encoded);
        return JsonSerializer.Deserialize<CheckerData>(bytes, JsonOptions)
            ?? throw new InvalidOperationException("Empty checker data from Go oracle.");
    }

    private static void ThrowTraceMismatch(EnumCase enumCase, string expected, string actual)
    {
        string[] expectedTrace = expected.Split(';');
        string[] actualTrace = actual.Split(';');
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
            $"Go enum runtime trace mismatch for {enumCase.Name} at node {mismatchIndex}:\n" +
            $"  source:   {JsonSerializer.Serialize(enumCase.Source)}\n" +
            $"  C# count: {expectedTrace.Length}, Go count: {actualTrace.Length}\n" +
            $"  C# node:  {expectedRecord}\n" +
            $"  Go node:  {actualRecord}");
    }

    private static void VerifyExplicitBoundaries()
    {
        var options = new CompilerOptions();

        EmitContext destructuringContext = EmitContext.NewEmitContext();
        SourceFile destructuringFile = new TypeEraserTransformer(options, destructuringContext).TransformSourceFile(
            ParseSource("namespace N { export const { a, b } = source; }"));
        try
        {
            new EnumRuntimeSyntaxTransformer(options, resolver: null, destructuringContext)
                .TransformSourceFile(destructuringFile);
            throw new InvalidOperationException("Exported namespace destructuring unexpectedly succeeded.");
        }
        catch (NotSupportedException exception) when (exception.Message.Contains("destructuring", StringComparison.Ordinal))
        {
        }

        EmitContext missingResolverContext = EmitContext.NewEmitContext();
        SourceFile enumFile = new TypeEraserTransformer(options, missingResolverContext).TransformSourceFile(
            ParseSource("enum E { A }"));
        try
        {
            new EnumRuntimeSyntaxTransformer(options, resolver: null, missingResolverContext)
                .TransformSourceFile(enumFile);
            throw new InvalidOperationException("Enum unexpectedly transformed without checker values.");
        }
        catch (InvalidOperationException exception) when (exception.Message.Contains("IRuntimeSyntaxResolver", StringComparison.Ordinal))
        {
        }
    }

    private static IReadOnlyList<EnumCase> BuildCases()
    {
        return
        [
            new("numeric auto values and reverse mapping", "enum Direction { Up, Down, Left = 10, Right }\nDirection.Down;"),
            new("string enum omits reverse mapping", "enum Color { Red = \"red\", Blue = \"blue\", Empty = \"\" }\nColor.Red;"),
            new("constant expressions", "enum Bits { Zero, One = 1, Neg = -3, Shift = 1 << 4, Mask = (~0), Sum = Neg + 5 }\nBits.Sum;"),
            new("member reference initializers", "enum Ref { A = 1, B = A + 2, C = B * 2 }\nRef.C;"),
            new("merged enum declarations", "enum Merged { A = 1 }\nenum Merged { B = A + 1, C }\nMerged.C;"),
            new("const enum erased by default", "const enum Hidden { A = 1, B = 2 }\nconst value: number = Hidden.A;"),
            new("const enum preserved option", "const enum Kept { A = 1, B = A + 4 }\nKept.B;", PreserveConstEnums: true),
            new("const enum preserved by isolated modules", "const enum Isolated { A = 7 }\nIsolated.A;", IsolatedModules: true),
            new("exported enum declaration", "export enum Exported { One = 1, Two }\nExported.Two;"),
            new("block scoped enum uses let", "function make() { enum Local { A, B = 5 } return Local.B; }"),
            new("literal member names", "enum Labels { \"with space\" = 1, 42 = 2, Normal = 3 }\nLabels.Normal;"),
            new("numeric formatting", "enum Numbers { Half = 1.5, Huge = 1e21, Negative = -2 }\nNumbers.Half;"),
            new("comments stay around enum closure", "// leading\nenum Commented { A = 1 } // trailing\nCommented.A;\n", RemoveComments: false),
            new("system module leading comments", "// leading\nenum SystemEnum { A = 1 }\nSystemEnum.A;\n", Module: ModuleKind.System, RemoveComments: false),
            new("empty enum closure", "enum Empty {}\nEmpty;"),
            new("special numeric values", "enum SpecialNumbers { Inf = 1 / 0, NegInf = -1 / 0, NaNValue = 0 / 0 }\nSpecialNumbers.Inf;"),
            new("unicode enum names and members", "enum Unicode { café = 1, \"你好\" = 2 }\nUnicode.café;"),
            new("ambient enum erased before runtime pass", "declare enum Ambient { A }\nAmbient.A;"),
            new("namespace local and exported declarations", "namespace Geometry {\n    const scale: number = 2;\n    export const width = 10;\n    export let height: number = 5;\n    const area = width * height;\n    export function compute(x: number): number { return x * scale + width + area; }\n    export class Shape { size: number = height; }\n    export enum Kind { Line, Box = 3 }\n    const localKind = Kind.Box;\n}"),
            new("exported variable comma assignments", "namespace V { export let a = 1, b = a + 1, c; export var u: number; }"),
            new("merged namespace declarations", "namespace Merged {\n    export const a = 1;\n}\nnamespace Merged {\n    export const b = a + 1;\n    export function get(): number { return b; }\n}"),
            new("nested explicit namespace export", "namespace Outer {\n    export namespace Inner {\n        export const value = 1;\n    }\n    const local = Inner.value;\n    export const result = local + Inner.value;\n}"),
            new("dotted namespace path", "namespace A.B.C {\n    export const value: number = 1;\n    export function get(): number { return value; }\n}"),
            new("merged dotted namespace paths", "namespace A.B { export const x = 1; }\nnamespace A.B { export const y = x + 1; }"),
            new("namespace local declarations only", "namespace Local { const hidden = 1; function helper(x: number) { return x + hidden; } class C { m(): number { return hidden; } } enum E { A } }"),
            new("namespace imports aliases and exports", "namespace Helpers { export namespace Tools { export const base = 2; } }\nnamespace Consumer {\n    import { X } from \"m\";\n    export { X };\n    import External = require(\"m\");\n    import Alias = Helpers.Tools;\n    export import PublicAlias = Helpers.Tools;\n    export const value = Alias.base + PublicAlias.base;\n}"),
            new("namespace local destructuring", "namespace N { const { a, b } = source; export const sum = a + b; }"),
            new("namespace comments around closure", "// leading\nnamespace Commented { export const x = 1; } // trailing\nCommented.x;\n", RemoveComments: false),
            new("namespace system module comments", "// leading\nnamespace Sys { export const x = 1; }\nSys.x;\n", Module: ModuleKind.System, RemoveComments: false),
            new("module keyword namespace", "module M { export const value: number = 1; export function get(): number { return value; } }"),
            new("non-exported nested namespace", "namespace Outer { namespace Hidden { export const value = 2; } export const result = Hidden.value; }"),
            new("type-only namespace elided before runtime", "namespace TypeOnly { export interface I { x: string } export type T = number; }\nnamespace Runtime { export const value = 1; }"),
            new("exported async function in namespace", "namespace Ops { export async function run<T>(x: T): Promise<T> { return x; } }"),
            new("exported derived class in namespace", "namespace A { export class Derived extends Base { static count: number = 1; method(value: number): number { return value; } } }"),
            new("merged nested namespace declarations", "namespace Root {\n    export namespace Child { export const a = 1; }\n    export namespace Child { export const b = a + 1; }\n}"),
            new("base class parameter properties and fields", "class Point {\n    public label: string = \"origin\";\n    constructor(public x: number, private y: number, readonly z: number = 1) {\n        x;\n        this.label = label;\n    }\n    sum(): number { return this.x + this.y + this.z; }\n}\nnew Point(1, 2);"),
            new("derived class parameter property after super", "class Base { constructor(public value: number) {} }\nclass Derived extends Base {\n    extra: number = 2;\n    constructor(value: number, public label: string) {\n        super(value);\n        this.extra += value;\n    }\n}\nnew Derived(1, \"d\");"),
            new("constructor prologue and statements before super", "class BeforeDerived extends Base {\n    constructor(public x: number) {\n        \"use strict\";\n        const before = 1;\n        super(x + before);\n        this.x += 1;\n    }\n}"),
            new("super inside try block", "class TryDerived extends Base {\n    constructor(public x: number) {\n        try {\n            super(x);\n            this.x += 1;\n        } catch (e) {\n            console.log(e);\n        }\n    }\n}"),
            new("class expression parameter properties", "const C = class Named {\n    constructor(public x: number, readonly y: string = \"y\") {}\n};"),
            new("derived constructor without parameter properties", "class RestDerived extends Base {\n    constructor(...args: any[]) {\n        super(...args);\n    }\n}"),
            new("super inside nested try blocks", "class NestedTry extends Base {\n    constructor(public x: number) {\n        try {\n            try {\n                super(x);\n            } finally {\n                this.x += 1;\n            }\n        } catch (e) {\n            console.log(e);\n        }\n    }\n}"),
            new("parenthesized super statement", "class ParenDerived extends Base {\n    constructor(public x: number) {\n        (super(x));\n        this.x += 1;\n    }\n}"),
        ];
    }

    private static string BuildCommand(EnumCase enumCase)
    {
        return string.Join(
            ' ',
            "enums",
            BoolBit(enumCase.PreserveConstEnums),
            BoolBit(enumCase.IsolatedModules),
            ((int)enumCase.Module).ToString(CultureInfo.InvariantCulture),
            BoolBit(enumCase.RemoveComments),
            WireHex(enumCase.Source));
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

        throw new ArgumentException("Usage: TypeScriptRuntimeVerifier [--upstream <tsc-root-or-internal>]");
    }

    private static string FindRepositoryRoot()
    {
        string[] starts = [Directory.GetCurrentDirectory(), AppContext.BaseDirectory];
        foreach (string start in starts)
        {
            for (DirectoryInfo? directory = new(start); directory is not null; directory = directory.Parent)
            {
                if (File.Exists(Path.Combine(directory.FullName, "TypeScriptCS.slnx")) &&
                    Directory.Exists(Path.Combine(directory.FullName, "eng", "verify", "tsruntime")))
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
               File.Exists(Path.Combine(internalDirectory, "transformers", "tstransforms", "runtimesyntax.go"));
    }

    private static string PrepareOracleModule(string repositoryRoot, string internalRoot)
    {
        string temporaryDirectory = Path.Combine(
            repositoryRoot,
            ".scratch",
            "verify",
            "tsruntime-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(temporaryDirectory);
        try
        {
            string tscRoot = Path.GetFullPath(Path.Combine(internalRoot, ".."));
            string normalizedRoot = tscRoot.Replace('\\', '/');
            string goMod =
                "module github.com/microsoft/TypeScript/tsc/tsruntimeoracle\n\n" +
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
        string temporaryDirectory,
        IReadOnlyList<string> commands)
    {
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

        if (!process.WaitForExit(240_000))
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("The Go enum runtime oracle exceeded 240 seconds.");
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

    private sealed class OracleRuntimeSyntaxResolver : IRuntimeSyntaxResolver
    {
        private readonly Dictionary<(int Pos, int End), RuntimeEnumMemberValue> _memberValues = new();
        private readonly Dictionary<(int Pos, int End), Node> _containers =
            new Dictionary<(int Pos, int End), Node>();

        internal OracleRuntimeSyntaxResolver(
            CheckerData checkerData,
            Dictionary<(int Pos, int End), Node> containerNodes)
        {
            foreach (MemberValueData member in checkerData.Members)
            {
                object? value = member.Kind switch
                {
                    "number" => new JsNumber(BitConverter.UInt64BitsToDouble(
                        ulong.Parse(member.NumberBits!, NumberStyles.HexNumber, CultureInfo.InvariantCulture))),
                    "string" => member.Text ?? string.Empty,
                    _ => null,
                };
                _memberValues[(member.Pos, member.End)] =
                    new RuntimeEnumMemberValue(value, member.IsSyntacticallyString);
            }

            foreach (ContainerData container in checkerData.Containers)
            {
                if (!containerNodes.TryGetValue((container.ContainerPos, container.ContainerEnd), out Node? node))
                {
                    throw new InvalidOperationException(
                        $"Go oracle reported an unknown checker container at {container.ContainerPos}..{container.ContainerEnd}.");
                }

                _containers[(container.Pos, container.End)] = node;
            }
        }

        public RuntimeEnumMemberValue GetEnumMemberValue(Node parseNode)
        {
            if (!_memberValues.TryGetValue((parseNode.Pos(), parseNode.End()), out RuntimeEnumMemberValue value))
            {
                throw new InvalidOperationException(
                    $"Go checker returned no enum value for member at {parseNode.Pos()}..{parseNode.End()}.");
            }

            return value;
        }

        public Node? GetReferencedExportContainer(Node location, bool prefixLocals)
        {
            _ = prefixLocals;
            return _containers.TryGetValue((location.Pos(), location.End()), out Node? container)
                ? container
                : null;
        }
    }
}

internal sealed record EnumCase(
    string Name,
    string Source,
    bool PreserveConstEnums = false,
    bool IsolatedModules = false,
    ModuleKind Module = ModuleKind.None,
    bool RemoveComments = true);

internal sealed record CheckerData(
    MemberValueData[] Members,
    ContainerData[] Containers);

internal sealed record MemberValueData(
    int Pos,
    int End,
    string Kind,
    string? NumberBits,
    string? Text,
    bool IsSyntacticallyString);

internal sealed record ContainerData(
    int Pos,
    int End,
    int ContainerPos,
    int ContainerEnd,
    string ContainerKind,
    string ContainerName);
