// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/{compiler,checker,binder,transformers/tstransforms,printer}.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: offline byte and support-boundary verifier for the
// Compiler/RuntimeEmit stage over real Program, Binder, Checker, and Go emit.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Checker;
using TypeScriptCS.Compiler.Emit;
using TypeScriptCS.Compiler.Graph;
using TypeScriptCS.Compiler.RuntimeEmit;
using TypeScriptCS.Core;
using TypeScriptCS.Printer.Emit;
using TypeScriptCS.Printer.Writer;
using TypeScriptCS.Public.Checking;
using TypeScriptCS.Transformer.ModuleSyntax;
using TypeScriptCS.Transformer.TypeScript;
using TypeScriptCS.Transformer.Visitor;
using TypeScriptCS.TsOptions.Config;
using TypeScriptCS.TsOptions.Projects;
using TypeScriptCS.TsPath;
using CheckerProgram = TypeScriptCS.Checker.Program;
using PrinterClass = TypeScriptCS.Printer.Emit.Printer;
using WriterImpl = TypeScriptCS.Printer.Writer.TextWriter;

namespace RuntimeEmitVerifier;

internal static class Program
{
    private const string RequiredGoVersion = "go1.27.4";

    private static readonly JsonSerializerOptions WireJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false,
    };

    private static readonly (string Corpus, string RelativePath)[] LockedRuntimeCorpus =
    [
        ("vue", "packages/compiler-core/src/ast.ts"),
        ("vue", "packages/compiler-core/src/codegen.ts"),
        ("vue", "packages/compiler-core/src/compat/compatConfig.ts"),
        ("vue", "packages/compiler-core/src/errors.ts"),
        ("vue", "packages/compiler-core/src/options.ts"),
        ("vue", "packages/compiler-core/src/parser.ts"),
        ("vue", "packages/compiler-core/src/tokenizer.ts"),
        ("vue", "packages/compiler-core/src/utils.ts"),
        ("vue", "packages/reactivity/src/baseHandlers.ts"),
        ("vue", "packages/reactivity/src/computed.ts"),
        ("vue", "packages/reactivity/src/constants.ts"),
        ("vue", "packages/reactivity/src/dep.ts"),
        ("vue", "packages/reactivity/src/effect.ts"),
        ("vue", "packages/reactivity/src/effectScope.ts"),
        ("vue", "packages/reactivity/src/reactive.ts"),
        ("vue", "packages/reactivity/src/ref.ts"),
        ("vue", "packages/reactivity/src/watch.ts"),
        ("vue", "packages/runtime-core/src/compat/compatConfig.ts"),
        ("vue", "packages/runtime-core/src/componentOptions.ts"),
        ("vue", "packages/runtime-core/src/componentProps.ts"),
        ("vue", "packages/runtime-core/src/componentPublicInstance.ts"),
        ("vue", "packages/runtime-core/src/components/Teleport.ts"),
        ("vue", "packages/runtime-core/src/devtools.ts"),
        ("vue", "packages/runtime-core/src/enums.ts"),
        ("vue", "packages/runtime-core/src/errorHandling.ts"),
        ("vue", "packages/runtime-core/src/hydration.ts"),
        ("vue", "packages/runtime-core/src/index.ts"),
        ("vue", "packages/runtime-core/src/renderer.ts"),
        ("vue", "packages/runtime-core/src/scheduler.ts"),
        ("vue", "packages/shared/src/patchFlags.ts"),
        ("vue", "packages/shared/src/shapeFlags.ts"),
        ("vue", "packages/shared/src/slotFlags.ts"),
        ("hono", "src/jsx/base.ts"),
        ("hono", "src/jsx/intrinsic-elements.ts"),
        ("hono", "src/middleware/jwk/index.ts"),
        ("hono", "src/middleware/jwt/index.ts"),
        ("hono", "src/middleware/language/index.ts"),
        ("hono", "src/middleware/logger/index.ts"),
        ("hono", "src/middleware/request-id/index.ts"),
        ("hono", "src/middleware/secure-headers/index.ts"),
        ("hono", "src/middleware/timing/index.ts"),
        ("hono", "src/utils/jwt/jwa.ts"),
        ("hono", "src/utils/jwt/types.ts"),
    ];

    private static int Main(string[] args)
    {
        string? temporaryDirectory = null;
        try
        {
            string repositoryRoot = FindRepositoryRoot();
            Arguments parsed = ParseArguments(args);
            string internalRoot = ResolveUpstreamDirectory(repositoryRoot, parsed.Upstream);
            temporaryDirectory = PrepareOracleModule(repositoryRoot, internalRoot);

            List<EmitCase> cases = BuildCases(parsed, out int builtinCount, out int corpusCount);
            SupportTotals totals = VerifySupportDecisions(cases, builtinCount);

            List<LocalResult> localResults = new(cases.Count);
            List<string> commands = new(cases.Count);
            for (int index = 0; index < cases.Count; index++)
            {
                EmitCase emitCase = cases[index];
                localResults.Add(RunLocal(emitCase));
                var request = new OracleRequest(
                    index,
                    emitCase.LogicalPath,
                    Convert.ToBase64String(Encoding.UTF8.GetBytes(emitCase.Source)));
                commands.Add(JsonSerializer.Serialize(request, WireJson));
            }

            OracleResponse[] oracleResults = RunOracle(repositoryRoot, temporaryDirectory, commands);
            if (oracleResults.Length != cases.Count)
            {
                throw new InvalidOperationException(
                    $"Go oracle returned {oracleResults.Length} responses for {cases.Count} requests.");
            }

            long totalBytes = 0;
            for (int index = 0; index < cases.Count; index++)
            {
                EmitCase emitCase = cases[index];
                LocalResult local = localResults[index];
                OracleResponse oracle = oracleResults[index];
                if (oracle.Id != index)
                {
                    throw new InvalidOperationException(
                        $"Go oracle response id {oracle.Id} did not match request id {index}.");
                }

                ValidateOracle(oracle, emitCase.Name);
                byte[] goBytes = Convert.FromBase64String(oracle.OutputBase64 ?? string.Empty);
                byte[] localBytes = Encoding.UTF8.GetBytes(local.Output);
                if (!localBytes.AsSpan().SequenceEqual(goBytes))
                {
                    throw new InvalidOperationException(BuildMismatch(emitCase, localBytes, goBytes));
                }

                totalBytes += localBytes.Length;
            }

            string corpusDetail = corpusCount == 0
                ? "no corpus roots supplied"
                : $"{corpusCount} locked-corpus files (enum={totals.EnumFiles}, " +
                  $"namespace={totals.NamespaceFiles}, parameter-property={totals.ParameterFiles}, " +
                  $"elided={totals.NoStageFiles})";
            Console.WriteLine(
                $"PASS runtime emit: {cases.Count.ToString(CultureInfo.InvariantCulture)} Go byte differentials " +
                $"({builtinCount.ToString(CultureInfo.InvariantCulture)} built-in, {corpusDetail}), " +
                $"{totalBytes.ToString(CultureInfo.InvariantCulture)} UTF-8 output bytes, " +
                "real Program/Binder/Checker/EnumResolver paths, and support decisions verified.");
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

    private static List<EmitCase> BuildCases(Arguments arguments, out int builtinCount, out int corpusCount)
    {
        var cases = new List<EmitCase>
        {
            new(
                "builtin/enum-values",
                "/builtin/enum-values.ts",
                """
                export enum Direction {
                  Up,
                  Down = 10,
                  Left = Down + 2,
                  Alias = Left,
                  Neg = -1,
                  AfterNeg,
                }
                export enum Text { A = "a", B = "b" + "c" }
                export const total = Direction.Left + Direction.Up;
                """,
                RuntimeEmitFeatures.Enum),
            new(
                "builtin/enum-cross-references",
                "/builtin/enum-cross-references.ts",
                """
                enum First { A = 1, B = A + 2 }
                enum Second { X = First.B * 2, Y = Second.X + 1 }
                namespace Box {
                  export enum Kind { One, Two = One + 4 }
                  export const selected = Kind.Two;
                }
                console.log(First.B, Second.Y, Box.Kind.Two, Box.selected);
                """,
                RuntimeEmitFeatures.Enum | RuntimeEmitFeatures.Namespace),
            new(
                "builtin/namespace-exports",
                "/builtin/namespace-exports.ts",
                """
                namespace Outer.Inner {
                  export const n = 1;
                  export let m = n + 1;
                  export function f(): number { return m; }
                  export class C { value = f(); }
                  export enum E { A, B }
                }
                console.log(Outer.Inner.n, Outer.Inner.C, Outer.Inner.E.B);
                """,
                RuntimeEmitFeatures.Namespace | RuntimeEmitFeatures.Enum),
            new(
                "builtin/namespace-elision",
                "/builtin/namespace-elision.ts",
                """
                export namespace Types { export interface Shape { x: number } }
                declare namespace Ambient { const hidden: string; }
                declare module "virtual" { export const value: number; }
                export const value = 1;
                """,
                RuntimeEmitFeatures.None),
            new(
                "builtin/parameter-properties",
                "/builtin/parameter-properties.ts",
                """
                class Point {
                  constructor(
                    public x: number,
                    private readonly y = 2,
                    protected label?: string,
                  ) {
                    "use strict";
                    console.log(label, y);
                  }
                }
                new Point(1).x;
                """,
                RuntimeEmitFeatures.ParameterProperty),
            new(
                "builtin/parameter-properties-derived",
                "/builtin/parameter-properties-derived.ts",
                """
                class Base { constructor(public a: number) {} }
                class Derived extends Base {
                  constructor(public b: number, public readonly c = 3) {
                    const prefix = 1;
                    super(prefix + b);
                    console.log(b, c);
                  }
                }
                new Derived(2);
                """,
                RuntimeEmitFeatures.ParameterProperty),
            new(
                "builtin/const-enum-preserved",
                "/builtin/const-enum-preserved.ts",
                """
                const enum Hidden { A = 1, B = 2 }
                export const picked: Hidden.A = Hidden.A;
                """,
                RuntimeEmitFeatures.Enum),
            new(
                "builtin/internal-import-alias",
                "/builtin/internal-import-alias.ts",
                """
                namespace Values { export const n = 41; }
                import Alias = Values.n;
                console.log(Alias + 1);
                """,
                RuntimeEmitFeatures.Namespace | RuntimeEmitFeatures.InternalImportAlias),
            new(
                "builtin/unicode-comments",
                "/builtin/unicode-comments.ts",
                """
                /* 中文😀 */ export enum Unicode {
                  Alpha = 3, // 注释
                  Beta = Alpha + 1,
                }
                """,
                RuntimeEmitFeatures.Enum),
        };

        builtinCount = cases.Count;
        string? vueRoot = ResolveCorpusRoot(arguments.VueRoot, "TSCS_EMIT_CORPUS_VUE_ROOT");
        string? honoRoot = ResolveCorpusRoot(arguments.HonoRoot, "TSCS_EMIT_CORPUS_HONO_ROOT");
        foreach ((string corpus, string relativePath) in LockedRuntimeCorpus)
        {
            string? root = corpus == "vue" ? vueRoot : honoRoot;
            if (root is null)
            {
                continue;
            }

            string filePath = Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(filePath))
            {
                throw new FileNotFoundException($"Locked corpus file '{corpus}/{relativePath}' was not found.", filePath);
            }

            byte[] bytes = File.ReadAllBytes(filePath);
            string source = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true)
                .GetString(bytes);
            cases.Add(new EmitCase(
                $"corpus/{corpus}/{relativePath}",
                $"/corpus/{corpus}/{relativePath}",
                source,
                ExpectedFeatures: null));
        }

        corpusCount = cases.Count - builtinCount;
        return cases;
    }

    private static SupportTotals VerifySupportDecisions(List<EmitCase> cases, int builtinCount)
    {
        int enumFiles = 0;
        int namespaceFiles = 0;
        int parameterFiles = 0;
        int noStageFiles = 0;
        for (int index = 0; index < cases.Count; index++)
        {
            EmitCase emitCase = cases[index];
            CompilerOptions options = CreateOptions();
            SourceFile sourceFile = ParseOnly(emitCase.Source, emitCase.LogicalPath, options);
            RuntimeEmitSupportDecision decision = RuntimeEmitSupport.Analyze(sourceFile, options);
            if (!decision.CanRun)
            {
                throw new InvalidOperationException(
                    $"Support analysis rejected {emitCase.Name}: {decision.Reason}");
            }

            if (emitCase.ExpectedFeatures is { } expected && decision.Features != expected)
            {
                throw new InvalidOperationException(
                    $"Support features for {emitCase.Name} were {decision.Features}; expected {expected}.");
            }

            if (index >= builtinCount)
            {
                if ((decision.Features & RuntimeEmitFeatures.Enum) != 0)
                {
                    enumFiles++;
                }

                if ((decision.Features & RuntimeEmitFeatures.Namespace) != 0)
                {
                    namespaceFiles++;
                }

                if ((decision.Features & RuntimeEmitFeatures.ParameterProperty) != 0)
                {
                    parameterFiles++;
                }

                if (decision.Status == RuntimeEmitSupportStatus.NotRequired)
                {
                    noStageFiles++;
                }
            }
        }

        AssertSupportBlocked(
            "exported namespace destructuring",
            "namespace N { export const { a } = { a: 1 }; }",
            "binding-pattern");
        AssertOptionBoundary(
            "non-verbatim modules",
            "export const value = 1;",
            options => options.VerbatimModuleSyntax = Tristate.TSUnknown,
            "verbatimModuleSyntax");
        AssertOptionBoundary(
            "CommonJS modules",
            "export const value = 1;",
            options => options.Module = ModuleKind.CommonJS,
            "Module=ESNext");

        CompilerOptions tsxOptions = CreateOptions();
        tsxOptions.Jsx = JsxEmit.ReactJSX;
        SourceFile tsxFile = ParseOnly(
            "export enum E { A }\nconst view = <div />;\n",
            "/builtin/runtime.tsx",
            tsxOptions,
            ScriptKind.TSX);
        RuntimeEmitSupportDecision tsxDecision = RuntimeEmitSupport.Analyze(tsxFile, tsxOptions);
        if (tsxDecision.Status != RuntimeEmitSupportStatus.Supported ||
            (tsxDecision.Features & RuntimeEmitFeatures.Enum) == 0)
        {
            throw new InvalidOperationException(
                $"Expected supported TSX runtime decision, got {tsxDecision.Status}: {tsxDecision.Reason}");
        }

        return new SupportTotals(enumFiles, namespaceFiles, parameterFiles, noStageFiles);
    }

    private static void AssertSupportBlocked(string name, string source, string expectedText)
    {
        CompilerOptions options = CreateOptions();
        SourceFile file = ParseOnly(source, "/builtin/unsupported.ts", options);
        RuntimeEmitSupportDecision decision = RuntimeEmitSupport.Analyze(file, options);
        if (decision.Status != RuntimeEmitSupportStatus.Unsupported ||
            decision.Reason is null ||
            !decision.Reason.Contains(expectedText, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"Expected unsupported support decision for {name}, got {decision.Status}: {decision.Reason}");
        }

        bool threw = false;
        try
        {
            RuntimeEmitSupport.EnsureSupported(file, options);
        }
        catch (RuntimeEmitUnsupportedException)
        {
            threw = true;
        }

        if (!threw)
        {
            throw new InvalidOperationException($"EnsureSupported did not reject {name}.");
        }
    }

    private static void AssertOptionBoundary(
        string name,
        string source,
        Action<CompilerOptions> configure,
        string expectedText)
    {
        CompilerOptions options = CreateOptions();
        configure(options);
        SourceFile file = ParseOnly(source, "/builtin/option-boundary.ts", options);
        RuntimeEmitSupportDecision decision = RuntimeEmitSupport.Analyze(file, options);
        if (decision.Status != RuntimeEmitSupportStatus.Unsupported ||
            decision.Reason is null ||
            !decision.Reason.Contains(expectedText, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Expected option-boundary rejection for {name}, got {decision.Status}: {decision.Reason}");
        }
    }

    private static LocalResult RunLocal(EmitCase emitCase)
    {
        CompilerOptions options = CreateOptions();
        RootedFilePath sourcePath = new(emitCase.LogicalPath);
        SourceCheckFileSystem fs = CreateProjectFilesystem(sourcePath, emitCase.Source);
        RootedFilePath configPath = sourcePath.Directory().ResolveFile(sourcePath.BaseName() + ".runtime.json");
        var host = new DefaultParseConfigHost(fs);
        (ParsedProjectCommandLine? commandLine, Diagnostic[] loadingErrors) =
            ProjectLoader.GetParsedCommandLineOfConfigFile(configPath, host);
        if (commandLine is null || loadingErrors.Length != 0)
        {
            string detail = loadingErrors.Length == 0 ? "no parsed command line" : loadingErrors[0].ToString();
            throw new InvalidOperationException($"Failed to build program for {emitCase.Name}: {detail}");
        }

        ProgramGraph graph = ProgramGraphLoader.Load(commandLine, fs);
        var program = new CheckerProgram(graph);
        SourceFile sourceFile = program.GetSourceFile(sourcePath)
            ?? throw new InvalidOperationException($"Program did not load {emitCase.Name}.");
        Diagnostic[] syntaxDiagnostics = sourceFile.Diagnostics() ?? [];
        if (syntaxDiagnostics.Length != 0)
        {
            throw new InvalidOperationException(
                $"Local parser reported syntax diagnostics for {emitCase.Name}: {syntaxDiagnostics[0]}");
        }

        Checker checker = program.GetTypeChecker();
        if (!sourceFile.IsBound())
        {
            throw new InvalidOperationException($"Program.GetTypeChecker did not bind {emitCase.Name}.");
        }

        RuntimeEmitSupportDecision before = RuntimeEmitSupport.Analyze(sourceFile, options);
        if (!before.CanRun)
        {
            throw new InvalidOperationException($"RuntimeEmitSupport rejected {emitCase.Name}: {before.Reason}");
        }

        EmitContext emitContext = EmitContext.NewEmitContext();
        SourceFile transformed = new TypeEraserTransformer(options, emitContext)
            .TransformSourceFile(sourceFile);
        var stage = new RuntimeEmitStage(options, checker.EnumResolver, emitContext);
        RuntimeEmitSupportDecision after = stage.Analyze(transformed);
        if (!after.CanRun)
        {
            throw new InvalidOperationException(
                $"RuntimeEmitStage rejected type-erased {emitCase.Name}: {after.Reason}");
        }

        transformed = stage.TransformSourceFile(transformed);
        transformed = UseStrictTransformer.TransformSourceFile(
            transformed,
            options,
            ModuleKind.ESNext,
            emitContext);
        var moduleOptions = new TransformOptions
        {
            Context = emitContext,
            CompilerOptions = options,
            GetEmitModuleFormatOfFile = _ => ModuleKind.ESNext,
            CaseSensitivity = CaseSensitivity.CaseSensitive,
        };
        transformed = new ESModuleTransformer(moduleOptions).TransformSourceFile(transformed);

        var printerOptions = new PrinterOptions
        {
            RemoveComments = false,
            NewLine = NewLineKind.LF,
            NoEmitHelpers = false,
            SourceMap = false,
            InlineSourceMap = false,
            InlineSources = false,
            Target = ScriptTarget.ESNext,
        };
        PrinterClass printer = PrinterClass.NewPrinter(printerOptions, new PrintHandlers(), emitContext);
        EmitTextWriter writer = WriterImpl.NewTextWriter("\n", 0);
        printer.Write(transformed.AsNode(), transformed, writer, sourceMapGenerator: null);
        writer.WriteLine();
        return new LocalResult(writer.ToString() ?? string.Empty);
    }

    private static void ValidateOracle(OracleResponse oracle, string name)
    {
        if (!oracle.OK)
        {
            throw new InvalidOperationException($"Go oracle failed for {name}: {oracle.Error}");
        }

        if (oracle.Skipped || oracle.OutputCount != 1 || oracle.ByteLength < 0)
        {
            throw new InvalidOperationException(
                $"Go oracle for {name} produced skipped={oracle.Skipped}, outputs={oracle.OutputCount}.");
        }

        if (oracle.SyntaxDiagnostics.Length != 0)
        {
            throw new InvalidOperationException(
                $"Go syntax diagnostic for {name}: {oracle.SyntaxDiagnostics[0].Code} " +
                oracle.SyntaxDiagnostics[0].Message);
        }

        if (oracle.Diagnostics.Length != 0)
        {
            throw new InvalidOperationException(
                $"Go emit diagnostic for {name}: {oracle.Diagnostics[0].Code} " +
                oracle.Diagnostics[0].Message);
        }
    }

    private static string BuildMismatch(EmitCase emitCase, byte[] local, byte[] go)
    {
        int common = Math.Min(local.Length, go.Length);
        int offset = 0;
        while (offset < common && local[offset] == go[offset])
        {
            offset++;
        }

        string localText = Encoding.UTF8.GetString(local);
        string goText = Encoding.UTF8.GetString(go);
        return
            $"Byte mismatch for {emitCase.Name} at UTF-8 offset {offset} " +
            $"(local {local.Length} bytes, Go {go.Length} bytes).\n" +
            $"local: {Escape(localText)}\n" +
            $"go:    {Escape(goText)}";
    }

    private static string Escape(string text)
    {
        const int Limit = 1200;
        string clipped = text.Length <= Limit ? text : text[..Limit] + "…";
        return clipped
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\r", "\\r", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal)
            .Replace("\t", "\\t", StringComparison.Ordinal);
    }

    private static CompilerOptions CreateOptions() => new()
    {
        NoLib = Tristate.TSTrue,
        Target = ScriptTarget.ESNext,
        Module = ModuleKind.ESNext,
        NewLine = NewLineKind.LF,
        VerbatimModuleSyntax = Tristate.TSTrue,
    };

    private static SourceCheckFileSystem CreateProjectFilesystem(RootedFilePath sourcePath, string sourceText)
    {
        var fileSystem = new SourceCheckFileSystem();
        RootedFilePath configPath = sourcePath.Directory().ResolveFile(sourcePath.BaseName() + ".runtime.json");
        string configText =
            "{\n" +
            "  \"compilerOptions\": {\n" +
            "    \"noLib\": true,\n" +
            "    \"target\": \"esnext\",\n" +
            "    \"module\": \"esnext\",\n" +
            "    \"verbatimModuleSyntax\": true,\n" +
            "    \"types\": []\n" +
            "  },\n" +
            "  \"files\": [" + JsonSerializer.Serialize(sourcePath.BaseName()) + "]\n" +
            "}\n";
        fileSystem.AddFile(configPath, configText);
        fileSystem.AddFile(sourcePath, sourceText);
        return fileSystem;
    }

    private static SourceFile ParseOnly(
        string sourceText,
        string logicalPath,
        CompilerOptions options,
        ScriptKind scriptKind = ScriptKind.TS)
    {
        RootedFilePath fileName = new(logicalPath);
        var metadata = new SourceFileMetaData();
        var parseOptions = new SourceFileParseOptions
        {
            FileName = fileName,
            PathKey = CaseSensitivity.CaseSensitive.PathKey(fileName.AsPath()),
            ExternalModuleIndicatorOptions = Ast.GetExternalModuleIndicatorOptions(fileName, options, metadata),
        };
        return TypeScriptCS.Parser.Parser.ParseSourceFile(parseOptions, sourceText, scriptKind);
    }

    private static string? ResolveCorpusRoot(string? argument, string environmentName)
    {
        string? value = argument;
        if (string.IsNullOrWhiteSpace(value))
        {
            value = Environment.GetEnvironmentVariable(environmentName);
        }

        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        string root = Path.GetFullPath(value);
        if (!Directory.Exists(root))
        {
            throw new DirectoryNotFoundException($"Corpus root '{root}' does not exist.");
        }

        return root;
    }

    private static Arguments ParseArguments(string[] args)
    {
        var parsed = new Arguments();
        for (int index = 0; index < args.Length; index++)
        {
            if (index + 1 >= args.Length)
            {
                throw new ArgumentException($"Missing value for argument {args[index]}.");
            }

            string value = args[++index];
            switch (args[index - 1])
            {
                case "--upstream":
                    parsed.Upstream = value;
                    break;
                case "--vue-root":
                    parsed.VueRoot = value;
                    break;
                case "--hono-root":
                    parsed.HonoRoot = value;
                    break;
                default:
                    throw new ArgumentException(
                        $"Usage: RuntimeEmitVerifier [--upstream <tsc-root-or-internal>] " +
                        "[--vue-root <root>] [--hono-root <root>]");
            }
        }

        return parsed;
    }

    private static string FindRepositoryRoot()
    {
        string[] starts = [Directory.GetCurrentDirectory(), AppContext.BaseDirectory];
        foreach (string start in starts)
        {
            for (DirectoryInfo? directory = new(start); directory is not null; directory = directory.Parent)
            {
                if (File.Exists(Path.Combine(directory.FullName, "TypeScriptCS.slnx")) &&
                    Directory.Exists(Path.Combine(directory.FullName, "eng", "verify", "runtimeemit")))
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
               File.Exists(Path.Combine(internalDirectory, "compiler", "emitter.go")) &&
               File.Exists(Path.Combine(internalDirectory, "checker", "emitresolver.go")) &&
               File.Exists(Path.Combine(internalDirectory, "transformers", "tstransforms", "runtimesyntax.go"));
    }

    private static string PrepareOracleModule(string repositoryRoot, string internalRoot)
    {
        string temporaryDirectory = Path.Combine(
            repositoryRoot,
            ".scratch",
            "verify",
            "runtimeemit-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(temporaryDirectory);
        try
        {
            string tscRoot = Path.GetFullPath(Path.Combine(internalRoot, ".."));
            string normalizedRoot = tscRoot.Replace('\\', '/');
            string goMod =
                "module github.com/microsoft/TypeScript/tsc/runtimeemitoracle\n\n" +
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

    private static OracleResponse[] RunOracle(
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
            throw new TimeoutException("The Go runtime-emit oracle exceeded 180 seconds.");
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

        if (normalized.Length == 0)
        {
            return [];
        }

        string[] lines = normalized.Split('\n');
        var responses = new OracleResponse[lines.Length];
        for (int index = 0; index < lines.Length; index++)
        {
            responses[index] = JsonSerializer.Deserialize<OracleResponse>(lines[index], WireJson)
                ?? throw new InvalidOperationException("Go oracle returned a null response.");
        }

        return responses;
    }

    private sealed class Arguments
    {
        internal string? Upstream { get; set; }

        internal string? VueRoot { get; set; }

        internal string? HonoRoot { get; set; }
    }

    private sealed record EmitCase(
        string Name,
        string LogicalPath,
        string Source,
        RuntimeEmitFeatures? ExpectedFeatures);

    private sealed record LocalResult(string Output);

    private sealed record SupportTotals(
        int EnumFiles,
        int NamespaceFiles,
        int ParameterFiles,
        int NoStageFiles);

    private sealed record OracleRequest(int Id, string LogicalPath, string SourceBase64);

    private sealed class OracleResponse
    {
        public int Id { get; set; }

        public bool OK { get; set; }

        public string? Error { get; set; }

        public bool Skipped { get; set; }

        public int OutputCount { get; set; }

        public string? OutputBase64 { get; set; }

        public int ByteLength { get; set; }

        public OracleDiagnostic[] Diagnostics { get; set; } = [];

        public OracleDiagnostic[] SyntaxDiagnostics { get; set; } = [];
    }

    private sealed class OracleDiagnostic
    {
        public int Code { get; set; }

        public string Message { get; set; } = string.Empty;
    }
}
