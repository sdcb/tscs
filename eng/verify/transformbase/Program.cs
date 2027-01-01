// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Apache-2.0 modifications: real-Go byte and node-trace verifier for the ESNext module syntax slice.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Printer.Emit;
using TypeScriptCS.Transformer.ModuleSyntax;
using TypeScriptCS.Transformer.Visitor;
using TypeScriptCS.TsPath;
using AstTools = TypeScriptCS.Ast.Ast;
using ParserClass = TypeScriptCS.Parser.Parser;

namespace TransformBaseVerifier;

internal static class Program
{
    private const string RequiredGoVersion = "go1.27.4";

    private static int Main(string[] args)
    {
        string? temporaryDirectory = null;
        try
        {
            string repositoryRoot = FindRepositoryRoot();
            string internalRoot = ResolveUpstreamDirectory(repositoryRoot, ParseUpstreamArgument(args));
            temporaryDirectory = PrepareOracleModule(repositoryRoot, internalRoot);

            VerifyModuleMarkerSemantics();
            VerifyExplicitGaps();

            IReadOnlyList<ModuleCase> cases = BuildCases();
            var actualLines = new List<string>(cases.Count);
            var commands = new List<string>(cases.Count);
            foreach (ModuleCase moduleCase in cases)
            {
                actualLines.Add(TransformWithTypeScriptCS(moduleCase));
                commands.Add(BuildCommand(moduleCase));
            }

            string[] oracleLines = RunOracle(temporaryDirectory, commands);
            if (oracleLines.Length != cases.Count)
            {
                throw new InvalidOperationException(
                    $"Go oracle returned {oracleLines.Length} lines for {cases.Count} commands.");
            }

            int totalBytes = 0;
            int totalNodes = 0;
            for (int index = 0; index < cases.Count; index++)
            {
                string actualLine = actualLines[index];
                string oracleLine = oracleLines[index].Trim();
                if (!string.Equals(actualLine, oracleLine, StringComparison.Ordinal))
                {
                    ThrowMismatch(cases[index], actualLine, oracleLine);
                }

                string[] parts = actualLine.Split('|', 2);
                totalBytes += parts[0].Length / 2;
                totalNodes += parts[1].Length == 0 ? 0 : parts[1].Split(';').Length;
                VerifyCaseOutput(cases[index], parts[0]);
            }

            Console.WriteLine(
                $"PASS transformbase ({cases.Count} real Go byte differentials, {totalBytes} emitted UTF-8 bytes, "
                + $"{totalNodes} transformed AST nodes, ESNext imports/exports/type-only/module markers, "
                + "and explicit dependency gaps checked).");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
        finally
        {
            if (temporaryDirectory is not null && Directory.Exists(temporaryDirectory))
            {
                try
                {
                    Directory.Delete(temporaryDirectory, recursive: true);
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

    private static string TransformWithTypeScriptCS(ModuleCase moduleCase)
    {
        SourceFile sourceFile = ParseSource(moduleCase.Source, moduleCase.ScriptKind);
        var originals = new HashSet<Node>(ReferenceEqualityComparer.Instance);
        CollectOriginal(sourceFile.AsNode(), originals);

        var compilerOptions = new CompilerOptions { Module = ModuleKind.ESNext };
        if (moduleCase.VerbatimModuleSyntax)
        {
            compilerOptions.VerbatimModuleSyntax = Tristate.TSTrue;
        }

        if (moduleCase.IsolatedModules)
        {
            compilerOptions.IsolatedModules = Tristate.TSTrue;
        }

        EmitContext emitContext = EmitContext.NewEmitContext();
        var options = new TransformOptions
        {
            CompilerOptions = compilerOptions,
            Context = emitContext,
            GetEmitModuleFormatOfFile = static _ => ModuleKind.ESNext,
        };
        var transformer = new ModuleSyntaxTransformer(options);
        SourceFile transformed = transformer.TransformSourceFile(sourceFile);

        var records = new List<string>();
        AppendTrace(transformed.AsNode(), emitContext, originals, records);
        string trace = string.Join(';', records);

        var printer = new Printer(
            new PrinterOptions
            {
                NewLine = NewLineKind.LF,
                RemoveComments = true,
            },
            new PrintHandlers(),
            emitContext);
        string emitted = printer.Emit(transformed.AsNode(), transformed);
        string outputHex = Convert.ToHexString(Encoding.UTF8.GetBytes(emitted)).ToLowerInvariant();
        return outputHex + "|" + trace;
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
        int same = originals.Contains(node) ? 1 : 0;
        records.Add(string.Join(
            ':',
            node.KindString(),
            node.Pos().ToString(CultureInfo.InvariantCulture),
            node.End().ToString(CultureInfo.InvariantCulture),
            ((uint)node.Flags).ToString(CultureInfo.InvariantCulture),
            same.ToString(CultureInfo.InvariantCulture),
            originalKind));
        node.ForEachChild(child =>
        {
            AppendTrace(child, emitContext, originals, records);
            return false;
        });
    }

    private static void VerifyCaseOutput(ModuleCase moduleCase, string outputHex)
    {
        string text = DecodeHex(outputHex);
        switch (moduleCase.Name)
        {
            case "runtime named import":
                Require(text.Contains("import { foo } from \"mod\";", StringComparison.Ordinal), moduleCase.Name);
                break;
            case "type-only import leaves empty export":
            case "inline type import leaves empty export":
            case "type-only re-export leaves empty export":
            case "inline type re-export leaves empty export":
            case "type star re-export leaves empty export":
            case "type namespace re-export leaves empty export":
            case "export import equals elided":
            case "type-only import keeps local value module":
            case "tsx type-only import":
                Require(text.Contains("export {};", StringComparison.Ordinal), moduleCase.Name);
                break;
            case "type-only import plus runtime export":
                Require(text.Contains("export const x = null;", StringComparison.Ordinal) &&
                    !text.Contains("import type", StringComparison.Ordinal), moduleCase.Name);
                break;
            case "verbatim inline type import":
                Require(text.Contains("import {} from \"mod\";", StringComparison.Ordinal), moduleCase.Name);
                break;
            case "verbatim inline type re-export":
                Require(text.Contains("export {} from \"mod\";", StringComparison.Ordinal), moduleCase.Name);
                break;
            case "mixed import drops type specifier":
                Require(text.Contains("value", StringComparison.Ordinal) &&
                    !text.Contains("type Foo", StringComparison.Ordinal), moduleCase.Name);
                break;
            case "global script has no module marker":
            case "isolated global script has no module marker":
                Require(!text.Contains("export {}", StringComparison.Ordinal), moduleCase.Name);
                break;
            case "only type declarations in script":
                Require(text.Length == 0, moduleCase.Name);
                break;
            case "import equals elided":
                Require(text.Contains("export {};", StringComparison.Ordinal), moduleCase.Name);
                Require(!text.Contains("require(", StringComparison.Ordinal), moduleCase.Name);
                break;
            case "export equals elided":
                Require(text.Contains("export {};", StringComparison.Ordinal), moduleCase.Name);
                Require(!text.Contains("export =", StringComparison.Ordinal), moduleCase.Name);
                break;
        }
    }

    private static void VerifyExplicitGaps()
    {
        ExpectNotSupported(
            "Relative import extension rewriting",
            () => RunGap("import \"./x.ts\";", ModuleKind.ESNext, options =>
                options.RewriteRelativeImportExtensions = Tristate.TSTrue));
        ExpectNotSupported(
            "Dynamic import and require extension rewriting",
            () => RunGap("export {};\nimport(\"./x.ts\");", ModuleKind.ESNext, options =>
                options.RewriteRelativeImportExtensions = Tristate.TSTrue));
        ExpectNotSupported(
            "External helper import generation",
            () => RunGap("export const x: number = 1;", ModuleKind.ESNext, options =>
                options.ImportHelpers = Tristate.TSTrue));
        ExpectNotSupported(
            "CommonJS, AMD, UMD, and System",
            () => RunGap("export const x = 1;", ModuleKind.ESNext, fileFormat: ModuleKind.CommonJS));
        ExpectNotSupported(
            "ES2015 export * as namespace",
            () => RunGap("export * as ns from \"mod\";", ModuleKind.ES2015));
        ExpectNotSupported(
            "Preserve export=",
            () => RunGap("export = value;", ModuleKind.Preserve));
        ExpectNotSupported(
            "Node16 and Preserve import=",
            () => RunGap("import x = require(\"mod\");", ModuleKind.Node16));
    }

    private static void VerifyModuleMarkerSemantics()
    {
        SourceFile typeOnlyInput = ParseSource("import type { Foo } from \"mod\";", ScriptKind.TS);
        SourceFile typeOnlyOutput = TransformSourceFile(
            typeOnlyInput,
            new CompilerOptions { Module = ModuleKind.ESNext });
        Require(AstTools.IsExternalModule(typeOnlyOutput), "type-only import module marker");
        Require(typeOnlyOutput.ExternalModuleIndicator is not null, "external module indicator retained");
        Node[] statements = typeOnlyOutput.Statements?.Nodes ?? Array.Empty<Node>();
        Require(statements.Length == 1 && statements[0] is ExportDeclaration, "synthetic empty export");
        var emptyExport = (ExportDeclaration)statements[0];
        Require(emptyExport.ModuleSpecifier is null && !emptyExport.IsTypeOnly &&
            emptyExport.ExportClause is NamedExports namedExports &&
            (namedExports.Elements?.Nodes?.Length ?? 0) == 0 &&
            (emptyExport.Flags & NodeFlags.Synthesized) != 0,
            "synthetic empty export shape");

        SourceFile scriptInput = ParseSource("const x: number = 1;", ScriptKind.TS);
        SourceFile scriptOutput = TransformSourceFile(
            scriptInput,
            new CompilerOptions { Module = ModuleKind.ESNext });
        Require(!AstTools.IsExternalModule(scriptOutput), "global script remains a script");
        Require(scriptOutput.Statements?.Nodes is [VariableStatement], "global script has no synthetic export");

        SourceFile runtimeInput = ParseSource("import { foo } from \"mod\";\nfoo();", ScriptKind.TS);
        Node originalImport = runtimeInput.Statements!.Nodes![0];
        SourceFile runtimeOutput = TransformSourceFile(
            runtimeInput,
            new CompilerOptions { Module = ModuleKind.ESNext });
        Require(ReferenceEquals(runtimeOutput.Statements!.Nodes![0], originalImport),
            "runtime import identity preserved");

        SourceFile defaultInput = ParseSource("export type { Foo } from \"mod\";", ScriptKind.TS);
        var defaultOptions = new TransformOptions
        {
            CompilerOptions = new CompilerOptions { Module = ModuleKind.ESNext },
            Context = EmitContext.NewEmitContext(),
        };
        SourceFile defaultOutput = new ModuleSyntaxTransformer(defaultOptions).TransformSourceFile(defaultInput);
        Require(defaultOutput.Statements?.Nodes is [ExportDeclaration], "default format fallback");
    }

    private static SourceFile TransformSourceFile(SourceFile sourceFile, CompilerOptions compilerOptions)
    {
        EmitContext emitContext = EmitContext.NewEmitContext();
        var options = new TransformOptions
        {
            CompilerOptions = compilerOptions,
            Context = emitContext,
            GetEmitModuleFormatOfFile = static _ => ModuleKind.ESNext,
        };
        return new ModuleSyntaxTransformer(options).TransformSourceFile(sourceFile);
    }

    private static void RunGap(
        string source,
        ModuleKind moduleKind,
        Action<CompilerOptions>? configure = null,
        ModuleKind? fileFormat = null)
    {
        var compilerOptions = new CompilerOptions { Module = moduleKind };
        configure?.Invoke(compilerOptions);
        EmitContext emitContext = EmitContext.NewEmitContext();
        var options = new TransformOptions
        {
            CompilerOptions = compilerOptions,
            Context = emitContext,
            GetEmitModuleFormatOfFile = _ => fileFormat ?? moduleKind,
        };

        var transformer = new ModuleSyntaxTransformer(options);
        _ = transformer.TransformSourceFile(ParseSource(source, ScriptKind.TS));
    }

    private static void ExpectNotSupported(string expectedMessagePart, Action action)
    {
        try
        {
            action();
        }
        catch (NotSupportedException exception)
        {
            if (exception.Message.Contains(expectedMessagePart, StringComparison.Ordinal))
            {
                return;
            }

            throw new InvalidOperationException(
                $"Expected NotSupportedException containing '{expectedMessagePart}', got '{exception.Message}'.");
        }

        throw new InvalidOperationException(
            $"Expected explicit NotSupportedException containing '{expectedMessagePart}'.");
    }

    private static IReadOnlyList<ModuleCase> BuildCases()
    {
        return
        [
            new("runtime named import", "import { foo } from \"mod\";\nfoo();"),
            new("runtime default and namespace imports", "import d, * as ns from \"mod\";\nd(ns);"),
            new("side-effect import", "import \"mod\";"),
            new("type-only import leaves empty export", "import type { Foo } from \"mod\";"),
            new("inline type import leaves empty export", "import { type Foo } from \"mod\";"),
            new("mixed import drops type specifier", "import { type Foo, value } from \"mod\";\nvalue();"),
            new("default import drops erased named bindings", "import d, { type Foo } from \"mod\";\nd();"),
            new("verbatim inline type import", "import { type Foo } from \"mod\";", VerbatimModuleSyntax: true),
            new("verbatim mixed import", "import d, { type Foo, value } from \"mod\";\nd(value);", VerbatimModuleSyntax: true),
            new("type-only re-export leaves empty export", "export type { Foo } from \"mod\";"),
            new("inline type re-export leaves empty export", "export { type Foo } from \"mod\";"),
            new("verbatim inline type re-export", "export { type Foo } from \"mod\";", VerbatimModuleSyntax: true),
            new("type star re-export leaves empty export", "export type * from \"mod\";"),
            new("type namespace re-export leaves empty export", "export type * as ns from \"mod\";"),
            new("mixed re-export keeps values", "export { type Foo, value } from \"mod\";"),
            new("runtime star and namespace re-exports", "export * from \"mod\";\nexport * as ns from \"other\";"),
            new("runtime re-export with attributes", "export { value } from \"./data.json\" with { type: \"json\" };"),
            new("runtime import with attributes", "import data from \"./data.json\" with { type: \"json\" };\ndata;"),
            new("export equals elided", "export = value;"),
            new("import equals elided", "import fs = require(\"fs\");"),
            new("export import equals elided", "export import fs = require(\"fs\");"),
            new("existing empty export", "export {};"),
            new("existing empty re-export", "export {} from \"mod\";"),
            new("runtime export default and declarations", "export default function f(): void {}\nexport class C {}\nexport const x: number = 1;"),
            new("global script has no module marker", "const x: number = 1;"),
            new("isolated global script has no module marker", "const x: number = 1;", IsolatedModules: true),
            new("type-only import keeps local value module", "import type { Foo } from \"mod\";\nconst x: Foo | null = null;"),
            new("only type declarations in script", "interface Foo { value: number }\ntype Bar = Foo;"),
            new("type-only import plus side-effect import", "import \"side\";\nimport type { Foo } from \"mod\";"),
            new("type-only import plus runtime export", "import type { Foo } from \"mod\";\nexport const x: Foo | null = null;"),
            new("string export name", "const value = 1;\nexport { value as \"public-name\" };"),
            new("utf8 module specifier and binding", "import { value } from \"./模.ts\";\nconst café: number = value as number;"),
            new("tsx type-only import", "import type { Props } from \"./props\";\nconst x: Props | null = null;", ScriptKind: ScriptKind.TSX),
            new("namespace export ESNext preserved", "export * as ns from \"mod\";"),
            new("dynamic import preserved", "import(\"./mod\");"),
            new("require call preserved in TS", "require(\"./mod\");"),
            new("import meta preserved", "const url: string = import.meta.url;"),
            new("export default expression", "export default value as number;"),
        ];
    }

    private static string BuildCommand(ModuleCase moduleCase)
    {
        return string.Join(
            ' ',
            "emit",
            ((int)moduleCase.ScriptKind).ToString(CultureInfo.InvariantCulture),
            moduleCase.VerbatimModuleSyntax ? "1" : "0",
            moduleCase.IsolatedModules ? "1" : "0",
            Convert.ToHexString(Encoding.UTF8.GetBytes(moduleCase.Source)).ToLowerInvariant());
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

        throw new ArgumentException("Usage: TransformBaseVerifier [--upstream <tsc-root-or-internal>]");
    }

    private static string FindRepositoryRoot()
    {
        foreach (string start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            for (DirectoryInfo? directory = new(start); directory is not null; directory = directory.Parent)
            {
                if (File.Exists(Path.Combine(directory.FullName, "TypeScriptCS.slnx")) &&
                    Directory.Exists(Path.Combine(directory.FullName, "eng", "verify", "transformbase")))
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
            string fullPath = Path.GetFullPath(candidate);
            foreach (string internalDirectory in new[]
            {
                fullPath,
                Path.Combine(fullPath, "internal"),
                Path.Combine(fullPath, "tsc", "internal"),
            })
            {
                if (HasRequiredUpstreamFiles(internalDirectory))
                {
                    return Path.GetFullPath(internalDirectory);
                }
            }
        }

        throw new DirectoryNotFoundException("Could not locate the read-only upstream tsc/internal directory.");
    }

    private static bool HasRequiredUpstreamFiles(string internalDirectory)
    {
        string tscRoot = Path.GetFullPath(Path.Combine(internalDirectory, ".."));
        return File.Exists(Path.Combine(tscRoot, "go.mod")) &&
            File.Exists(Path.Combine(internalDirectory, "transformers", "tstransforms", "typeeraser.go")) &&
            File.Exists(Path.Combine(internalDirectory, "transformers", "moduletransforms", "esmodule.go"));
    }

    private static string PrepareOracleModule(string repositoryRoot, string internalRoot)
    {
        string temporaryDirectory = Path.Combine(
            repositoryRoot,
            ".scratch",
            "verify",
            "transformbase-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(temporaryDirectory);
        try
        {
            string tscRoot = Path.GetFullPath(Path.Combine(internalRoot, ".."));
            string normalizedRoot = tscRoot.Replace('\\', '/');
            string goMod =
                "module github.com/microsoft/TypeScript/tsc/transformbaseoracle\n\n"
                + "go 1.27\n\n"
                + "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n"
                + "replace github.com/microsoft/TypeScript/tsc => " + JsonSerializer.Serialize(normalizedRoot) + "\n";
            File.WriteAllText(Path.Combine(temporaryDirectory, "go.mod"), goMod, new UTF8Encoding(false));
            string goSum = Path.Combine(tscRoot, "go.sum");
            if (File.Exists(goSum))
            {
                File.Copy(goSum, Path.Combine(temporaryDirectory, "go.sum"));
            }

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

        string platform = $"{GetGoOs()}-{GetGoArchitecture()}";
        string executableName = OperatingSystem.IsWindows() ? "go.exe" : "go";
        string relative = Path.Combine(
            "golang.org",
            $"toolchain@v0.0.1-{RequiredGoVersion}.{platform}",
            "bin",
            executableName);
        var caches = new List<string>();
        string? modCache = Environment.GetEnvironmentVariable("GOMODCACHE");
        if (!string.IsNullOrWhiteSpace(modCache))
        {
            caches.Add(modCache);
        }

        string? goPath = Environment.GetEnvironmentVariable("GOPATH");
        if (!string.IsNullOrWhiteSpace(goPath))
        {
            foreach (string root in goPath.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                caches.Add(Path.Combine(root, "pkg", "mod"));
            }
        }

        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(profile))
        {
            caches.Add(Path.Combine(profile, "go", "pkg", "mod"));
        }

        foreach (string cache in caches)
        {
            string candidate = Path.Combine(cache, relative);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return "go";
    }

    private static string GetGoOs()
    {
        return OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "darwin" : "linux";
    }

    private static string GetGoArchitecture()
    {
        return RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 => "amd64",
            Architecture.Arm64 => "arm64",
            Architecture.X86 => "386",
            Architecture.Arm => "arm",
            _ => RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant(),
        };
    }

    private static string[] RunOracle(string temporaryDirectory, IReadOnlyList<string> commands)
    {
        string goExecutable = ResolveGoExecutable();
        var startInfo = new ProcessStartInfo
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
        startInfo.Environment["CGO_ENABLED"] = "0";
        startInfo.Environment["GO111MODULE"] = "on";
        startInfo.Environment["GOPROXY"] = "off";
        startInfo.Environment["GOSUMDB"] = "off";
        startInfo.Environment["GOTOOLCHAIN"] = Path.IsPathRooted(goExecutable) ? "local" : RequiredGoVersion;
        startInfo.Environment["GOWORK"] = "off";

        using var process = new Process { StartInfo = startInfo };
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
        finally
        {
            process.StandardInput.Close();
        }

        if (!process.WaitForExit(180_000))
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("The Go module syntax oracle exceeded 180 seconds.");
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

    private static void ThrowMismatch(ModuleCase moduleCase, string actualLine, string oracleLine)
    {
        string[] actualParts = actualLine.Split('|', 2);
        string[] oracleParts = oracleLine.Split('|', 2);
        if (!string.Equals(actualParts[0], oracleParts[0], StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Go module-syntax byte mismatch for {moduleCase.Name}:\n"
                + $"  source:   {JsonSerializer.Serialize(moduleCase.Source)}\n"
                + $"  C# bytes: {actualParts[0]}\n"
                + $"  Go bytes: {oracleParts[0]}\n"
                + $"  C# text:  {JsonSerializer.Serialize(DecodeHex(actualParts[0]))}\n"
                + $"  Go text:  {JsonSerializer.Serialize(DecodeHex(oracleParts[0]))}");
        }

        string[] actualTrace = actualParts[1].Split(';');
        string[] oracleTrace = oracleParts[1].Split(';');
        int mismatchIndex = 0;
        while (mismatchIndex < actualTrace.Length && mismatchIndex < oracleTrace.Length &&
               string.Equals(actualTrace[mismatchIndex], oracleTrace[mismatchIndex], StringComparison.Ordinal))
        {
            mismatchIndex++;
        }

        throw new InvalidOperationException(
            $"Go transformed-node trace mismatch for {moduleCase.Name} at node {mismatchIndex}:\n"
            + $"  source:   {JsonSerializer.Serialize(moduleCase.Source)}\n"
            + $"  C# count: {actualTrace.Length}, Go count: {oracleTrace.Length}\n"
            + $"  C# node:  {(mismatchIndex < actualTrace.Length ? actualTrace[mismatchIndex] : "<missing>")}\n"
            + $"  Go node:  {(mismatchIndex < oracleTrace.Length ? oracleTrace[mismatchIndex] : "<missing>")}");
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

    private static void Require(bool condition, string name)
    {
        if (!condition)
        {
            throw new InvalidOperationException($"Module syntax sanity check failed for case '{name}'.");
        }
    }
}

internal sealed record ModuleCase(
    string Name,
    string Source,
    bool VerbatimModuleSyntax = false,
    bool IsolatedModules = false,
    ScriptKind ScriptKind = ScriptKind.TS);
