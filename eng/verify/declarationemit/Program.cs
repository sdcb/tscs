// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/{compiler/emitter.go,compiler/program.go,transformers/declarations}.
// Apache-2.0 modifications: differential verifier comparing the C# declaration
// transformer and shared Printer against real Go Program.Emit declaration output.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Binder;
using TypeScriptCS.Checker;
using TypeScriptCS.Core;
using TypeScriptCS.Printer.Emit;
using TypeScriptCS.Printer.Writer;
using TypeScriptCS.Transformer.Declarations;
using TypeScriptCS.Transformer.Visitor;
using TypeScriptCS.TsPath;
using AstTools = TypeScriptCS.Ast.Ast;
using BinderApi = TypeScriptCS.Binder.Binder;
using InternalParser = TypeScriptCS.Parser.Parser;
using PrinterClass = TypeScriptCS.Printer.Emit.Printer;
using TsPathApi = TypeScriptCS.TsPath.TsPath;
using WriterImpl = TypeScriptCS.Printer.Writer.TextWriter;

namespace DeclarationEmitVerifier;

internal static class Program
{
    private const string RequiredGoVersion = "go1.27.4";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false,
    };

    private static int Main(string[] args)
    {
        try
        {
            string repositoryRoot = FindRepositoryRoot();
            string? requestedUpstream = ParseUpstreamArgument(args);
            string internalRoot = ResolveUpstreamDirectory(repositoryRoot, requestedUpstream);
            string temporaryDirectory = PrepareOracleModule(repositoryRoot, internalRoot);
            try
            {
                return Run(repositoryRoot, temporaryDirectory);
            }
            finally
            {
                Directory.Delete(temporaryDirectory, recursive: true);
            }
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception);
            return 1;
        }
    }

    private static int Run(string repositoryRoot, string temporaryDirectory)
    {
        IReadOnlyList<DeclarationCase> successCases = BuildSuccessCases();
        IReadOnlyList<RejectionCase> rejectionCases = BuildRejectionCases();
        var requests = new List<OracleRequest>(successCases.Count + rejectionCases.Count);
        var localSuccess = new List<string>(successCases.Count);

        foreach (DeclarationCase testCase in successCases)
        {
            localSuccess.Add(EmitDeclaration(testCase.Source, testCase.FileName));
            requests.Add(new OracleRequest(testCase.FileName, testCase.Source));
        }

        foreach (RejectionCase testCase in rejectionCases)
        {
            NotSupportedException exception = ExpectException<NotSupportedException>(
                () => _ = EmitDeclaration(testCase.Source, testCase.FileName),
                "reject-" + testCase.Name);
            Require(
                exception.Message.Contains(testCase.ExpectedMessage, StringComparison.OrdinalIgnoreCase),
                "Rejection case '" + testCase.Name + "' did not mention '" + testCase.ExpectedMessage +
                "': " + exception.Message);
            requests.Add(new OracleRequest(testCase.FileName, testCase.Source));
        }

        IReadOnlyList<OracleResult> oracleResults = RunOracle(temporaryDirectory, requests);
        int totalBytes = 0;
        for (int index = 0; index < successCases.Count; index++)
        {
            DeclarationCase testCase = successCases[index];
            byte[] localBytes = Encoding.UTF8.GetBytes(localSuccess[index]);
            OracleResult oracle = oracleResults[index];
            Require(!oracle.Skipped, "Go Program.Emit unexpectedly skipped '" + testCase.Name + "'.");
            if (oracle.Diagnostics.Count != 0)
            {
                throw new InvalidOperationException(
                    "Go Program.Emit reported diagnostics for '" + testCase.Name + "': " +
                    oracle.Diagnostics[0].Message);
            }
            string expectedOutput = ExpectedDeclarationPath(testCase.FileName);
            Require(oracle.Files.Count == 1,
                "Go Program.Emit wrote " + oracle.Files.Count.ToString(CultureInfo.InvariantCulture) +
                " files for '" + testCase.Name + "'.");
            Require(string.Equals(oracle.Files[0].Name, expectedOutput, StringComparison.Ordinal),
                "Go Program.Emit output name mismatch for '" + testCase.Name + "': " + oracle.Files[0].Name);
            byte[] goBytes = Convert.FromHexString(oracle.Files[0].TextHex);
            if (!localBytes.AsSpan().SequenceEqual(goBytes))
            {
                throw new InvalidOperationException(BuildByteMismatch(testCase.Name, localBytes, goBytes));
            }

            totalBytes += goBytes.Length;
        }

        int oracleBoundaryCount = 0;
        for (int index = 0; index < rejectionCases.Count; index++)
        {
            OracleResult oracle = oracleResults[successCases.Count + index];
            Require(oracle.Files.Count == 1,
                "Go Program.Emit did not emit a declaration for boundary case '" + rejectionCases[index].Name + "'.");
            oracleBoundaryCount++;
        }

        int optionChecks = RunOptionRejections();
        int contractChecks = RunContractChecks(repositoryRoot);
        Console.WriteLine(
            "PASS " + successCases.Count.ToString(CultureInfo.InvariantCulture) +
            " real Go Program.Emit .d.ts byte differentials (" +
            totalBytes.ToString(CultureInfo.InvariantCulture) + " bytes), " +
            rejectionCases.Count.ToString(CultureInfo.InvariantCulture) +
            " explicit checker/unsupported rejections (" +
            oracleBoundaryCount.ToString(CultureInfo.InvariantCulture) + " nonempty Go emission boundaries), " +
            optionChecks.ToString(CultureInfo.InvariantCulture) + " option rejections, and " +
            contractChecks.ToString(CultureInfo.InvariantCulture) + " contract checks.");
        return 0;
    }

    private static IReadOnlyList<DeclarationCase> BuildSuccessCases()
    {
        return
        [
            new DeclarationCase(
                "ambient-variable",
                "/src/ambient-variable.ts",
                "declare const version: string;\n"),
            new DeclarationCase(
                "exported-typed-variables",
                "/src/variables.ts",
                "export const answer: number = 42;\nexport let label: string;\nexport var maybe: boolean | null;\n"),
            new DeclarationCase(
                "literal-typed-const",
                "/src/literal-const.ts",
                "export const exact: 1 = 1;\nexport declare const first: string, second: number;\n"),
            new DeclarationCase(
                "typed-function-implementation",
                "/src/function.ts",
                "export function add(left: number, right: number = 1): number { return left + right; }\n"),
            new DeclarationCase(
                "default-function-and-this-rest",
                "/src/signatures.ts",
                "export default function main(value: number): number { return value; }\n" +
                "export declare function collect(this: void, ...values: string[]): number;\n" +
                "export declare function assertString(value: unknown): asserts value is string;\n"),
            new DeclarationCase(
                "generic-ambient-function",
                "/src/identity.ts",
                "declare function identity<T extends string = string>(value: T): T;\n"),
            new DeclarationCase(
                "overloaded-functions",
                "/src/overloads.ts",
                "export function choose(value: string): string;\n" +
                "export function choose(value: number): number;\n" +
                "export function choose(value: string | number): string | number { return value; }\n"),
            new DeclarationCase(
                "interface-members-heritage",
                "/src/interface.ts",
                "interface Base<T> { base: T; }\n" +
                "export interface Box<T extends string = string> extends Base<T> {\n" +
                "    readonly value: T;\n" +
                "    optional?: boolean;\n" +
                "    method(input: T): T;\n" +
                "    (value: T): T;\n" +
                "    new (value: T): Box<T>;\n" +
                "    [key: string]: unknown;\n" +
                "}\n"),
            new DeclarationCase(
                "type-aliases",
                "/src/aliases.ts",
                "export type Result<T> = T | null;\n" +
                "export type Unwrap<T> = T extends Array<infer U> ? U : T;\n" +
                "export type Mapper = <T>(value: T, fallback?: T) => T | undefined;\n"),
            new DeclarationCase(
                "mapped-and-literal-types",
                "/src/composite-types.ts",
                "export type Copy<T> = { readonly [K in keyof T]?: T[K] };\n" +
                "export type Handler = {\n" +
                "    readonly name: string;\n" +
                "    (input: number): string;\n" +
                "};\n"),
            new DeclarationCase(
                "non-exported-unreferenced-elision",
                "/src/elision.ts",
                "interface Hidden { hidden: string; }\n" +
                "export interface Public { value: string; }\n"),
            new DeclarationCase(
                "referenced-unexported-overloads",
                "/src/referenced-overloads.ts",
                "function internalHelper(value: number): string;\n" +
                "function internalHelper(value: string): number;\n" +
                "function internalHelper(value: number | string): number | string { return value; }\n" +
                "export type Helper = typeof internalHelper;\n"),
            new DeclarationCase(
                "unicode-identifiers",
                "/src/unicode.ts",
                "export interface 模型<T> { 值: T; }\n" +
                "export declare function 取值<T>(模型参数: 模型<T>): T;\n"),
            new DeclarationCase(
                "jsdoc-and-import-type",
                "/src/jsdoc.ts",
                "/** 文档说明：保持 UTF-8 注释。 */\n" +
                "export declare function 累加(value: number): number;\n" +
                "export type Remote = import(\"./模型\").Shape<string>;\n"),
        ];
    }

    private static IReadOnlyList<RejectionCase> BuildRejectionCases()
    {
        return
        [
            new RejectionCase(
                "inferred-const",
                "/src/reject-const.ts",
                "export const inferred = 1;\n",
                "checker type inference"),
            new RejectionCase(
                "inferred-return",
                "/src/reject-return.ts",
                "export function inferred(value: number) { return value; }\n",
                "checker type inference"),
            new RejectionCase(
                "missing-parameter-type",
                "/src/reject-parameter.ts",
                "export function missingParameter(value) { return value; }\n",
                "checker type inference"),
            new RejectionCase(
                "untyped-let",
                "/src/reject-let.ts",
                "export let pending;\n",
                "checker type inference"),
            new RejectionCase(
                "class-declaration",
                "/src/reject-class.ts",
                "export class Box { value: number = 1; }\n",
                "outside the initial explicit-annotation declaration-emit slice"),
            new RejectionCase(
                "enum-declaration",
                "/src/reject-enum.ts",
                "export enum Color { Red, Blue }\n",
                "outside the initial explicit-annotation declaration-emit slice"),
            new RejectionCase(
                "namespace-declaration",
                "/src/reject-namespace.ts",
                "export namespace Util { export const x: number = 1; }\n",
                "outside the initial explicit-annotation declaration-emit slice"),
        ];
    }

    private static string EmitDeclaration(string source, string fileName)
    {
        RootedFilePath filePath = TsPathApi.RootedFilePathFromNormalized(fileName);
        RootedFilePath declarationPath = DeclarationPath(filePath);
        CompilerOptions options = CreateCompilerOptions();
        var metadata = new SourceFileMetaData();
        var parseOptions = new SourceFileParseOptions
        {
            FileName = filePath,
            PathKey = CaseSensitivity.CaseSensitive.PathKey(filePath.AsPath()),
            ExternalModuleIndicatorOptions = AstTools.GetExternalModuleIndicatorOptions(
                filePath,
                options,
                metadata),
        };
        SourceFile sourceFile = InternalParser.ParseSourceFile(parseOptions, source, ScriptKind.TS);
        if (sourceFile.Diagnostics() is { Length: > 0 } parseDiagnostics)
        {
            throw new InvalidOperationException(
                "Parser rejected verifier fixture '" + fileName + "': " + parseDiagnostics[0]);
        }

        BinderApi.BindSourceFile(sourceFile);
        EmitContext emitContext = EmitContext.NewEmitContext();
        var resolver = new VerificationResolver(emitContext, options);
        var host = new VerificationHost();
        var transformer = new DeclarationTransformer(host, resolver, options, declarationPath);
        SourceFile declaration = transformer.TransformSourceFile(sourceFile);
        return PrintDeclaration(declaration, emitContext, options);
    }

    private static string PrintDeclaration(
        SourceFile declaration,
        EmitContext emitContext,
        CompilerOptions options)
    {
        var printerOptions = new PrinterOptions
        {
            RemoveComments = options.RemoveComments.IsTrue(),
            NewLine = options.NewLine,
            NoEmitHelpers = true,
            Target = options.GetEmitScriptTarget(),
            SourceMap = false,
            InlineSourceMap = false,
            OnlyPrintJSDocStyle = true,
            OmitBraceSourceMapPositions = true,
        };
        PrinterClass printer = PrinterClass.NewPrinter(printerOptions, new PrintHandlers(), emitContext);
        EmitTextWriter writer = WriterImpl.NewTextWriter(
            options.NewLine.GetNewLineCharacter(),
            indentSize: 0);
        printer.Write(declaration.AsNode(), declaration, writer, sourceMapGenerator: null);
        writer.WriteLine();
        return writer.ToString() ?? string.Empty;
    }

    private static CompilerOptions CreateCompilerOptions()
    {
        return new CompilerOptions
        {
            NoLib = Tristate.TSTrue,
            Target = ScriptTarget.ESNext,
            Module = ModuleKind.ESNext,
            NewLine = NewLineKind.LF,
            Declaration = Tristate.TSTrue,
            EmitDeclarationOnly = Tristate.TSTrue,
        };
    }

    private static RootedFilePath DeclarationPath(RootedFilePath sourcePath)
    {
        return sourcePath.ChangeFullExtension(sourcePath.DeclarationEmitExtension());
    }

    private static string ExpectedDeclarationPath(string sourceFileName)
    {
        return DeclarationPath(TsPathApi.RootedFilePathFromNormalized(sourceFileName)).AsString();
    }

    private static int RunOptionRejections()
    {
        int checks = 0;
        foreach ((string name, Action<CompilerOptions> configure) in new (string, Action<CompilerOptions>)[]
        {
            ("isolatedDeclarations", options => options.IsolatedDeclarations = Tristate.TSTrue),
            ("stripInternal", options => options.StripInternal = Tristate.TSTrue),
            ("rewriteRelativeImportExtensions", options => options.RewriteRelativeImportExtensions = Tristate.TSTrue),
        })
        {
            RootedFilePath sourcePath = TsPathApi.RootedFilePathFromNormalized("/src/options.ts");
            RootedFilePath declarationPath = DeclarationPath(sourcePath);
            var metadata = new SourceFileMetaData();
            CompilerOptions options = CreateCompilerOptions();
            configure(options);
            var parseOptions = new SourceFileParseOptions
            {
                FileName = sourcePath,
                PathKey = CaseSensitivity.CaseSensitive.PathKey(sourcePath.AsPath()),
                ExternalModuleIndicatorOptions = AstTools.GetExternalModuleIndicatorOptions(
                    sourcePath,
                    options,
                    metadata),
            };
            SourceFile sourceFile = InternalParser.ParseSourceFile(
                parseOptions,
                "export const value: number = 1;\n",
                ScriptKind.TS);
            BinderApi.BindSourceFile(sourceFile);
            EmitContext context = EmitContext.NewEmitContext();
            var resolver = new VerificationResolver(context, options);
            var host = new VerificationHost();
            ExpectException<NotSupportedException>(
                () => _ = new DeclarationTransformer(host, resolver, options, declarationPath),
                "option-" + name);
            checks++;
        }

        return checks;
    }

    private static int RunContractChecks(string repositoryRoot)
    {
        int checks = 0;
        string path = "/src/contract.ts";
        string first = EmitDeclaration("export const value: number = 1;\n", path);
        string second = EmitDeclaration("export const value: number = 1;\n", path);
        Require(string.Equals(first, second, StringComparison.Ordinal), "Repeated declaration emit was nondeterministic.");
        Require(first.EndsWith("\n", StringComparison.Ordinal), "Declaration output did not end with LF.");
        checks += 2;

        string unicodePath = "/src/contract-unicode.ts";
        string unicode = EmitDeclaration("export interface 名字 { 值: string; }\n", unicodePath);
        Require(Encoding.UTF8.GetByteCount(unicode) > unicode.Length,
            "Unicode declaration output was not preserved as UTF-8 text.");
        Require(File.Exists(Path.Combine(repositoryRoot, "TypeScriptCS.slnx")), "Repository root check failed.");
        checks += 2;
        return checks;
    }

    private static TException ExpectException<TException>(Action action, string label)
        where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException exception)
        {
            return exception;
        }
        catch (Exception exception)
        {
            throw new InvalidOperationException(
                "Check '" + label + "' threw " + exception.GetType().Name +
                " instead of " + typeof(TException).Name + ": " + exception.Message,
                exception);
        }

        throw new InvalidOperationException(
            "Check '" + label + "' did not throw " + typeof(TException).Name + ".");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private static string BuildByteMismatch(string caseName, byte[] localBytes, byte[] goBytes)
    {
        int common = Math.Min(localBytes.Length, goBytes.Length);
        int offset = 0;
        while (offset < common && localBytes[offset] == goBytes[offset])
        {
            offset++;
        }

        static string Escape(string text)
        {
            return text.Replace("\\", "\\\\", StringComparison.Ordinal)
                .Replace("\r", "\\r", StringComparison.Ordinal)
                .Replace("\n", "\\n", StringComparison.Ordinal)
                .Replace("\t", "\\t", StringComparison.Ordinal);
        }

        return
            "UTF-8 byte mismatch for " + caseName + " at byte " + offset.ToString(CultureInfo.InvariantCulture) +
            " (local length " + localBytes.Length.ToString(CultureInfo.InvariantCulture) +
            ", go length " + goBytes.Length.ToString(CultureInfo.InvariantCulture) + ").\n" +
            "local: " + Escape(Encoding.UTF8.GetString(localBytes)) + "\n" +
            "go:    " + Escape(Encoding.UTF8.GetString(goBytes));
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

        throw new ArgumentException("Usage: DeclarationEmitVerifier [--upstream <tsc-root-or-internal>]");
    }

    private static string FindRepositoryRoot()
    {
        string[] starts = [Directory.GetCurrentDirectory(), AppContext.BaseDirectory];
        foreach (string start in starts)
        {
            for (DirectoryInfo? directory = new(start); directory is not null; directory = directory.Parent)
            {
                if (File.Exists(Path.Combine(directory.FullName, "TypeScriptCS.slnx")) &&
                    Directory.Exists(Path.Combine(directory.FullName, "eng", "verify", "declarationemit")))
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
            File.Exists(Path.Combine(internalDirectory, "compiler", "program.go")) &&
            File.Exists(Path.Combine(internalDirectory, "compiler", "emitter.go")) &&
            File.Exists(Path.Combine(internalDirectory, "transformers", "declarations", "transform.go"));
    }

    private static string PrepareOracleModule(string repositoryRoot, string internalRoot)
    {
        string temporaryDirectory = Path.Combine(
            repositoryRoot,
            ".scratch",
            "verify",
            "declarationemit-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(temporaryDirectory);

        string tscRoot = Path.GetFullPath(Path.Combine(internalRoot, ".."));
        string normalizedRoot = tscRoot.Replace('\\', '/');
        string goMod =
            "module github.com/microsoft/TypeScript/tsc/declarationemitoracle\n\n" +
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

    private static IReadOnlyList<OracleResult> RunOracle(
        string temporaryDirectory,
        IReadOnlyList<OracleRequest> requests)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = "go",
            WorkingDirectory = temporaryDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = new UTF8Encoding(false),
            StandardErrorEncoding = new UTF8Encoding(false),
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        startInfo.ArgumentList.Add("run");
        startInfo.ArgumentList.Add("-mod=mod");
        startInfo.ArgumentList.Add(".");
        startInfo.Environment["GOTOOLCHAIN"] = RequiredGoVersion;
        startInfo.Environment["GOWORK"] = "off";
        startInfo.Environment["GOPROXY"] = "off";
        startInfo.Environment["GOSUMDB"] = "off";

        using Process process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Could not start the Go oracle process.");
        Task<string> standardOutput = process.StandardOutput.ReadToEndAsync();
        Task<string> standardError = process.StandardError.ReadToEndAsync();
        foreach (OracleRequest request in requests)
        {
            process.StandardInput.WriteLine(JsonSerializer.Serialize(request, JsonOptions));
        }

        process.StandardInput.Close();
        process.WaitForExit();
        string output = standardOutput.GetAwaiter().GetResult();
        string error = standardError.GetAwaiter().GetResult();
        if (process.ExitCode != 0)
        {
            string detail = error.Trim();
            if (detail.Length > 4000)
            {
                detail = detail[..4000];
            }

            throw new InvalidOperationException(
                "Go declaration-emit oracle exited with code " +
                process.ExitCode.ToString(CultureInfo.InvariantCulture) + ": " + detail);
        }

        string[] lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length != requests.Count)
        {
            throw new InvalidOperationException(
                "Go oracle returned " + lines.Length.ToString(CultureInfo.InvariantCulture) +
                " results for " + requests.Count.ToString(CultureInfo.InvariantCulture) + " requests.");
        }

        var results = new List<OracleResult>(lines.Length);
        foreach (string line in lines)
        {
            OracleResult result = JsonSerializer.Deserialize<OracleResult>(line, JsonOptions)
                ?? throw new InvalidOperationException("Go oracle returned an empty JSON result.");
            results.Add(result);
        }

        return results;
    }

    private readonly record struct DeclarationCase(string Name, string FileName, string Source);

    private readonly record struct RejectionCase(
        string Name,
        string FileName,
        string Source,
        string ExpectedMessage);

    private sealed record OracleRequest(string FileName, string Text);

    private sealed record OracleDiagnostic(int Code, int Category, int Pos, int End, string Message);

    private sealed record OracleFile(string Name, string TextHex);

    private sealed record OracleResult(
        bool Skipped,
        List<OracleDiagnostic> Diagnostics,
        List<OracleFile> Files,
        List<string> EmittedFiles);
}

internal sealed class VerificationHost : IDeclarationEmitHost
{
    public CaseSensitivity CaseSensitivity => CaseSensitivity.CaseSensitive;

    public SourceFile? GetSourceFileFromReference(SourceFile origin, FileReference reference) => null;

    public DeclarationOutputPaths GetOutputPathsFor(SourceFile file, bool forceDtsPaths)
    {
        RootedFilePath declaration = file.FileName.ChangeFullExtension(file.FileName.DeclarationEmitExtension());
        RootedFilePath javaScript = file.FileName.ChangeExtension(".js");
        return new DeclarationOutputPaths(declaration, javaScript);
    }

    public bool SourceFileMayBeEmitted(SourceFile file, bool forceDtsEmit) => true;
}

internal sealed class VerificationResolver : IDeclarationEmitResolver
{
    private readonly CompilerOptions _options;

    public VerificationResolver(EmitContext emitContext, CompilerOptions options)
    {
        EmitContext = emitContext;
        _options = options;
    }

    public EmitContext EmitContext { get; }

    public bool SupportsTypeInference => false;

    public void PrecalculateDeclarationEmitVisibility(SourceFile file)
    {
    }

    private readonly HashSet<Node> _visibleDeclarations = new(ReferenceEqualityComparer.Instance);

    public ModifierFlags GetEffectiveDeclarationFlags(Node node, ModifierFlags flagsToCheck)
    {
        ModifierFlags flags = AstTools.GetCombinedModifierFlags(node);
        Node? parent = node.Parent;
        if (parent is not null &&
            parent.Kind is not (Kind.InterfaceDeclaration or Kind.ClassDeclaration or Kind.ClassExpression) &&
            (node.Flags & NodeFlags.Ambient) != 0)
        {
            flags |= ModifierFlags.Ambient;
        }

        return flags & flagsToCheck;
    }

    public bool IsDeclarationVisible(Node node)
    {
        switch (node.Kind)
        {
            case Kind.BindingElement:
                return node.Parent?.Parent is { } declaration && IsDeclarationVisible(declaration);
            case Kind.VariableDeclaration:
                if (node is VariableDeclaration { Name: BindingPattern { Elements.Nodes: { Length: 0 } } })
                {
                    return false;
                }

                return IsTopLevelDeclarationVisible(node);
            case Kind.FunctionDeclaration:
            case Kind.InterfaceDeclaration:
            case Kind.TypeAliasDeclaration:
                return IsTopLevelDeclarationVisible(node);
            case Kind.PropertyDeclaration:
            case Kind.PropertySignature:
            case Kind.MethodDeclaration:
            case Kind.MethodSignature:
                if ((GetEffectiveDeclarationFlags(
                        node,
                        ModifierFlags.Private | ModifierFlags.Protected) &
                    (ModifierFlags.Private | ModifierFlags.Protected)) != 0)
                {
                    return false;
                }

                return node.Parent is not null && IsDeclarationVisible(node.Parent);
            case Kind.SourceFile:
            case Kind.TypeParameter:
                return true;
            default:
                return true;
        }
    }

    public bool IsImplementationOfOverload(Node node)
    {
        if (node is not IFunctionLikeWithBodyBase { Body: { } body })
        {
            return false;
        }

        if (!Binder.NodeIsPresent(body) ||
            node.Kind is Kind.GetAccessor or Kind.SetAccessor)
        {
            return false;
        }

        Symbol? symbol = NodeAccessors.DeclarationData(node)?.Symbol;
        Node[]? declarations = symbol?.Declarations();
        return declarations is { Length: > 1 };
    }

    public bool IsExpandoFunctionDeclaration(Node node) => false;

    public bool IsLiteralConstDeclaration(Node node)
    {
        if (node.Kind is Kind.VariableDeclaration or Kind.Parameter or
            Kind.PropertyDeclaration or Kind.PropertySignature)
        {
            if (NodeAccessors.Type(node) is not null)
            {
                return false;
            }
        }

        throw new NotSupportedException(
            "Declaration emit requires checker type inference for literal const declarations.");
    }

    public bool IsOptionalParameter(Node node)
    {
        if (node is not ParameterDeclaration parameter)
        {
            return false;
        }

        return parameter.QuestionToken is not null || parameter.Initializer is not null;
    }

    public bool RequiresAddingImplicitUndefined(Node node, Symbol? symbol, Node? enclosingDeclaration)
    {
        if (_options.Strict.IsTrue() || _options.StrictNullChecks.IsTrue())
        {
            throw new NotSupportedException(
                "Implicit undefined inference requires the checker emit resolver.");
        }

        return false;
    }

    public bool IsLateBound(Node node) => false;

    public SymbolAccessibilityResult IsEntityNameVisible(Node entityName, Node? enclosingDeclaration)
    {
        List<Node> localDeclarations = FindTopLevelLocalDeclarations(entityName);
        if (localDeclarations.Count > 0)
        {
            var aliases = new List<Node>();
            foreach (Node localDeclaration in localDeclarations)
            {
                if (IsDeclarationVisible(localDeclaration))
                {
                    continue;
                }

                _visibleDeclarations.Add(localDeclaration);
                Node? statement = GetTopLevelStatement(localDeclaration);
                if (statement is not null && !aliases.Contains(statement))
                {
                    aliases.Add(statement);
                }
            }

            return new SymbolAccessibilityResult(
                SymbolAccessibility.Accessible,
                AliasesToMakeVisible: aliases.Count == 0 ? null : aliases.ToArray());
        }

        return new SymbolAccessibilityResult(SymbolAccessibility.NotResolved);
    }

    public Node? CreateTypeOfDeclaration(
        Node declaration,
        Node? enclosingDeclaration,
        NodeBuilderFlags flags)
    {
        throw new NotSupportedException(
            "Checker type inference (CreateTypeOfDeclaration) is unavailable in this slice.");
    }

    public Node? CreateReturnTypeOfSignatureDeclaration(
        Node signatureDeclaration,
        Node? enclosingDeclaration,
        NodeBuilderFlags flags)
    {
        throw new NotSupportedException(
            "Checker type inference (CreateReturnTypeOfSignatureDeclaration) is unavailable in this slice.");
    }

    public Node[]? CreateTypeParametersOfSignatureDeclaration(
        Node signatureDeclaration,
        Node? enclosingDeclaration,
        NodeBuilderFlags flags)
    {
        throw new NotSupportedException(
            "Checker type inference (CreateTypeParametersOfSignatureDeclaration) is unavailable in this slice.");
    }

    public Node? CreateLiteralConstValue(Node node)
    {
        throw new NotSupportedException(
            "Checker type inference (CreateLiteralConstValue) is unavailable in this slice.");
    }

    private bool IsTopLevelDeclarationVisible(Node node)
    {
        if ((AstTools.GetCombinedModifierFlags(node) & ModifierFlags.Export) != 0)
        {
            return true;
        }

        SourceFile? sourceFile = GetEnclosingSourceFile(node);
        if (sourceFile is null || !AstTools.IsExternalOrCommonJSModule(sourceFile))
        {
            return true;
        }

        return _visibleDeclarations.Contains(node);
    }

    private static Node? GetTopLevelStatement(Node node)
    {
        for (Node? current = node; current is not null; current = current.Parent)
        {
            if (current.Parent?.Kind == Kind.SourceFile)
            {
                return current;
            }
        }

        return null;
    }

    private static List<Node> FindTopLevelLocalDeclarations(Node entityName)
    {
        var results = new List<Node>();
        Node root = entityName;
        while (root is QualifiedName { Left: { } left })
        {
            root = left;
        }

        if (root.Kind != Kind.Identifier)
        {
            return results;
        }

        string name = NodeAccessors.Text(root);
        SourceFile? sourceFile = GetEnclosingSourceFile(entityName);
        Node[] statements = sourceFile?.Statements?.Nodes ?? [];
        foreach (Node statement in statements)
        {
            switch (statement)
            {
                case InterfaceDeclaration { Name: { } interfaceName }
                    when NodeAccessors.Text(interfaceName) == name:
                case TypeAliasDeclaration { Name: { } aliasName }
                    when NodeAccessors.Text(aliasName) == name:
                case FunctionDeclaration { Name: { } functionName }
                    when NodeAccessors.Text(functionName) == name:
                    results.Add(statement);
                    break;
                case VariableStatement { DeclarationList: VariableDeclarationList declarationList }:
                    foreach (Node declaration in declarationList.Declarations?.Nodes ?? [])
                    {
                        if (declaration is VariableDeclaration
                            {
                                Name: Identifier identifier,
                            } && NodeAccessors.Text(identifier) == name)
                        {
                            results.Add(declaration);
                        }
                    }

                    break;
            }
        }

        return results;
    }

    private static SourceFile? GetEnclosingSourceFile(Node node)
    {
        for (Node? current = node; current is not null; current = current.Parent)
        {
            if (current is SourceFile sourceFile)
            {
                return sourceFile;
            }
        }

        return null;
    }
}
