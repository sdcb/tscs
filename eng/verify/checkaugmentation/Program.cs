// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Real Go differential verifier for external module augmentation initialization.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Checker;
using TypeScriptCS.Compiler.Graph;
using TypeScriptCS.Vfs.OsVfs;
using AstApi = TypeScriptCS.Ast.Ast;
using CheckerProgram = TypeScriptCS.Checker.Program;
using TsPathHelpers = TypeScriptCS.TsPath.TsPath;

namespace CheckAugmentationVerifier;

internal sealed record Observation(
    string Id,
    string Kind,
    string File,
    string Name,
    int Occurrence);

internal sealed record CaseRequest(string Id, string Root, Observation[] Observations);

internal sealed record FixtureCase(
    string Id,
    Dictionary<string, string> Files,
    Observation[] Observations);

internal static class Program
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
    };

    private static async Task<int> Main(string[] args)
    {
        try
        {
            string upstreamInternal = ResolveUpstreamInternal(args);
            string fixtureRoot = Path.Combine(
                Path.GetTempPath(),
                "tscs-checkaugmentation-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
            Directory.CreateDirectory(fixtureRoot);
            try
            {
                FixtureCase[] cases = BuildCases();
                WriteFixture(fixtureRoot, cases);
                List<string> actual = RunCSharp(fixtureRoot, cases);
                List<string> expected = await RunGoOracleAsync(upstreamInternal, fixtureRoot);
                Compare(expected, actual);
                Console.WriteLine(
                    "ALL PASSED: external module augmentations " +
                    cases.Length.ToString(CultureInfo.InvariantCulture) +
                    " cases / " + actual.Count.ToString(CultureInfo.InvariantCulture) +
                    " observations matched Go");
                return 0;
            }
            finally
            {
                Directory.Delete(fixtureRoot, recursive: true);
            }
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception);
            return 1;
        }
    }

    private static FixtureCase[] BuildCases()
    {
        return
        [
            new FixtureCase(
                "basic-relative",
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["target.ts"] =
                        "export interface Shape { base: string; }\n" +
                        "export const value = 1;\n",
                    ["augment.ts"] =
                        "export {};\n" +
                        "declare module \"./target\" {\n" +
                        "  interface Shape { first: number; }\n" +
                        "  interface Added { flag: boolean; }\n" +
                        "}\n" +
                        "declare module \"./target\" {\n" +
                        "  interface Shape { second: boolean; }\n" +
                        "}\n",
                },
                [
                    new("target", "sourceFile", "target.ts", string.Empty, 0),
                    new("augment-first", "moduleDeclaration", "augment.ts", "./target", 0),
                    new("augment-second", "moduleDeclaration", "augment.ts", "./target", 1),
                ]),
            new FixtureCase(
                "ambient-target",
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["ambient.d.ts"] =
                        "declare module \"pkg\" {\n" +
                        "  export interface Shared { a: string; }\n" +
                        "  export const base: number;\n" +
                        "}\n",
                    ["augment.ts"] =
                        "export {};\n" +
                        "declare module \"pkg\" {\n" +
                        "  interface Shared { b: number; }\n" +
                        "  interface Extra { c: boolean; }\n" +
                        "}\n",
                },
                [
                    new("ambient", "moduleDeclaration", "ambient.d.ts", "pkg", 0),
                    new("augment", "moduleDeclaration", "augment.ts", "pkg", 0),
                ]),
            new FixtureCase(
                "multi-file-augment",
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["target.ts"] =
                        "export interface Shared { base: string; }\n",
                    ["first.ts"] =
                        "export {};\n" +
                        "declare module \"./target\" {\n" +
                        "  interface Shared { first: number; }\n" +
                        "  interface First { x: string; }\n" +
                        "}\n",
                    ["second.ts"] =
                        "export {};\n" +
                        "declare module \"./target\" {\n" +
                        "  interface Shared { second: boolean; }\n" +
                        "  interface Second { y: number; }\n" +
                        "}\n",
                },
                [
                    new("target", "sourceFile", "target.ts", string.Empty, 0),
                    new("first", "moduleDeclaration", "first.ts", "./target", 0),
                    new("second", "moduleDeclaration", "second.ts", "./target", 0),
                ]),
            new FixtureCase(
                "pattern-ambient",
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["wild.d.ts"] =
                        "declare module \"*.mod\" {\n" +
                        "  export interface Base { x: string; }\n" +
                        "}\n",
                    ["augment.ts"] =
                        "export {};\n" +
                        "declare module \"app.mod\" {\n" +
                        "  interface Base { y: number; }\n" +
                        "  interface Extra { z: boolean; }\n" +
                        "}\n",
                },
                [
                    new("pattern", "moduleDeclaration", "wild.d.ts", "*.mod", 0),
                    new("augment", "moduleDeclaration", "augment.ts", "app.mod", 0),
                ]),
            new FixtureCase(
                "export-star-target",
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["base.ts"] =
                        "export interface Shared { a: string; }\n" +
                        "export interface BaseOnly { x: number; }\n",
                    ["mid.ts"] =
                        "export * from \"./base\";\n" +
                        "export interface MidOnly { y: string; }\n",
                    ["augment.ts"] =
                        "export {};\n" +
                        "declare module \"./mid\" {\n" +
                        "  interface Shared { b: number; }\n" +
                        "  interface Added { c: boolean; }\n" +
                        "}\n",
                },
                [
                    new("base", "sourceFile", "base.ts", string.Empty, 0),
                    new("mid", "sourceFile", "mid.ts", string.Empty, 0),
                    new("augment", "moduleDeclaration", "augment.ts", "./mid", 0),
                ]),
            new FixtureCase(
                "alias-reexport-target",
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["origin.ts"] =
                        "export interface Box { origin: string; }\n",
                    ["target.ts"] =
                        "export { Box } from \"./origin\";\n",
                    ["augment.ts"] =
                        "export {};\n" +
                        "declare module \"./target\" {\n" +
                        "  interface Box { extra: number; }\n" +
                        "}\n",
                },
                [
                    new("origin", "sourceFile", "origin.ts", string.Empty, 0),
                    new("target", "sourceFile", "target.ts", string.Empty, 0),
                    new("augment", "moduleDeclaration", "augment.ts", "./target", 0),
                ]),
            new FixtureCase(
                "non-module-target",
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["ambient.d.ts"] =
                        "declare module \"nonmod\" {\n" +
                        "  const value: number;\n" +
                        "  export = value;\n" +
                        "}\n",
                    ["augment.ts"] =
                        "export {};\n" +
                        "declare module \"nonmod\" {\n" +
                        "  interface Extra { value: string; }\n" +
                        "}\n",
                },
                []),
            new FixtureCase(
                "missing-target",
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["augment.ts"] =
                        "export {};\n" +
                        "declare module \"./missing\" {\n" +
                        "  interface Extra { value: string; }\n" +
                        "}\n",
                },
                []),
        ];
    }

    private static void WriteFixture(string fixtureRoot, FixtureCase[] cases)
    {
        var requests = new List<CaseRequest>(cases.Length);
        foreach (FixtureCase item in cases)
        {
            string relativeRoot = "cases/" + item.Id;
            string caseRoot = Path.Combine(fixtureRoot, "cases", item.Id);
            Directory.CreateDirectory(caseRoot);
            foreach ((string path, string source) in item.Files)
            {
                string fullPath = Path.Combine(caseRoot, path);
                Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
                File.WriteAllText(
                    fullPath,
                    source.Replace("\r\n", "\n", StringComparison.Ordinal),
                    new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            }

            string config = JsonSerializer.Serialize(
                new Dictionary<string, object?>
                {
                    ["compilerOptions"] = new Dictionary<string, object?>
                    {
                        ["target"] = "es2022",
                        ["module"] = "esnext",
                        ["moduleResolution"] = "bundler",
                        ["strict"] = true,
                        ["noEmit"] = true,
                    },
                    ["files"] = item.Files.Keys.OrderBy(static value => value, StringComparer.Ordinal).ToArray(),
                },
                JsonOptions);
            File.WriteAllText(
                Path.Combine(caseRoot, "tsconfig.json"),
                config + "\n",
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            requests.Add(new CaseRequest(item.Id, relativeRoot, item.Observations));
        }

        File.WriteAllText(
            Path.Combine(fixtureRoot, "oracle-cases.json"),
            JsonSerializer.Serialize(requests, JsonOptions),
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    private static List<string> RunCSharp(string fixtureRoot, FixtureCase[] cases)
    {
        var lines = new List<string>();
        foreach (FixtureCase item in cases)
        {
            string root = Path.Combine(fixtureRoot, "cases", item.Id);
            try
            {
                RunCSharpCase(item, root, lines);
            }
            catch (Exception exception)
            {
                Emit(lines, item.Id, "ERROR", exception.GetType().Name + ": " + Normalize(exception.Message, root));
            }
        }

        return lines;
    }

    private static void RunCSharpCase(FixtureCase item, string root, List<string> lines)
    {
        TypeScriptCS.TsPath.RootedDirectoryPath rootDirectory =
            TsPathHelpers.RootedDirectoryPathFromAbsolute(root);
        ProgramGraph graph = ProgramGraphLoader.LoadFromConfigFile(
            rootDirectory.ResolveFile("tsconfig.json"),
            OsVfs.FS());
        var program = new CheckerProgram(graph);
        Checker checker = program.GetTypeChecker();
        Emit(lines, item.Id, "checker.created", "true");

        Diagnostic[] diagnostics = checker.Diagnostics.GetDiagnostics();
        Emit(lines, item.Id, "diagnostic.count", diagnostics.Length.ToString(CultureInfo.InvariantCulture));
        for (int index = 0; index < diagnostics.Length; index++)
        {
            Emit(lines, item.Id, "diagnostic." + index.ToString(CultureInfo.InvariantCulture), DescribeDiagnostic(diagnostics[index], root));
        }

        foreach (Observation observation in item.Observations)
        {
            Symbol? symbol = ResolveObservedSymbol(program, rootDirectory, observation);
            EmitSymbol(lines, checker, item.Id, "observation." + observation.Id, symbol, root);
        }
    }

    private static Symbol? ResolveObservedSymbol(
        CheckerProgram program,
        TypeScriptCS.TsPath.RootedDirectoryPath rootDirectory,
        Observation observation)
    {
        SourceFile? file = program.GetSourceFile(rootDirectory.ResolveFile(observation.File))
            ?? throw new InvalidDataException("Observed source file was not loaded: " + observation.File);
        if (observation.Kind == "sourceFile")
        {
            return file.Symbol;
        }

        if (observation.Kind != "moduleDeclaration")
        {
            throw new InvalidDataException("Unknown observation kind: " + observation.Kind);
        }

        Node? found = null;
        int occurrence = 0;
        bool Visit(Node node)
        {
            if (node.Kind == Kind.ModuleDeclaration &&
                NodeAccessors.Name(node) is { } nameNode &&
                NodeAccessors.Text(nameNode) == observation.Name)
            {
                if (occurrence == observation.Occurrence)
                {
                    found = node;
                    return true;
                }

                occurrence++;
            }

            return node.ForEachChild(child =>
            {
                Visit(child);
                return found is not null;
            });
        }

        file.AsNode().ForEachChild(Visit);
        if (found is null)
        {
            throw new InvalidDataException(
                "Module declaration observation was not found: " + observation.File + " " + observation.Name);
        }

        return NodeAccessors.DeclarationData(found)?.Symbol;
    }

    private static void EmitSymbol(
        List<string> lines,
        Checker checker,
        string caseId,
        string key,
        Symbol? symbol,
        string root)
    {
        Symbol? merged = checker.GetMergedSymbol(symbol);
        Emit(lines, caseId, key + ".symbol", DescribeSymbol(merged, root));
        if (merged is null)
        {
            Emit(lines, caseId, key + ".export.count", "0");
            return;
        }

        var exports = new List<Symbol>();
        foreach ((string name, Symbol? exportSymbol) in checker.GetExportsOfModule(merged).All())
        {
            if (!IsReservedMemberName(name) && exportSymbol is not null)
            {
                exports.Add(checker.GetMergedSymbol(exportSymbol) ?? exportSymbol);
            }
        }

        Emit(lines, caseId, key + ".export.count", exports.Count.ToString(CultureInfo.InvariantCulture));
        for (int index = 0; index < exports.Count; index++)
        {
            Emit(
                lines,
                caseId,
                key + ".export." + index.ToString(CultureInfo.InvariantCulture),
                DescribeSymbol(exports[index], root));
        }
    }

    private static string DescribeSymbol(Symbol? symbol, string root)
    {
        if (symbol is null)
        {
            return "nil";
        }

        string parent = "-";
        if (symbol.Parent() is { } parentSymbol)
        {
            parent = Escape(Normalize(AstApi.EscapeAllInternalSymbolNames(parentSymbol.Name()), root)) + ":" +
                ((uint)parentSymbol.Flags()).ToString(CultureInfo.InvariantCulture);
        }

        string declarations = symbol.Declarations() is { } nodes
            ? string.Join("|", nodes.Select(node => DescribeNode(node, root)))
            : string.Empty;
        return Escape(Normalize(AstApi.EscapeAllInternalSymbolNames(symbol.Name()), root)) +
            "|" + ((uint)symbol.Flags()).ToString(CultureInfo.InvariantCulture) +
            "|" + ((uint)symbol.CheckFlags()).ToString(CultureInfo.InvariantCulture) +
            "|" + parent +
            "|" + declarations +
            "|" + DescribeNode(symbol.ValueDeclaration(), root);
    }

    private static string DescribeNode(Node? node, string root)
    {
        if (node is null)
        {
            return "-";
        }

        SourceFile? file = AstApi.GetSourceFileOfNode(node);
        string fileName = file is null ? "<none>" : Normalize(file.FileName.AsString(), root);
        return fileName + ":" + ((int)node.Kind).ToString(CultureInfo.InvariantCulture) +
            ":" + node.Pos().ToString(CultureInfo.InvariantCulture) +
            ":" + node.End().ToString(CultureInfo.InvariantCulture);
    }

    private static string DescribeDiagnostic(Diagnostic diagnostic, string root)
    {
        string file = diagnostic.File() is null
            ? "-"
            : Normalize(diagnostic.File()!.FileName.AsString(), root);
        string args = diagnostic.MessageArgs() is { Length: > 0 } values
            ? string.Join(",", values.Select(value => Escape(Normalize(value, root))))
            : "-";
        string related = diagnostic.RelatedInformation() is { Length: > 0 } relatedValues
            ? string.Join(";", relatedValues.Select(value =>
            {
                string relatedFile = value.File() is null
                    ? "-"
                    : Normalize(value.File()!.FileName.AsString(), root);
                return relatedFile + "|" + value.Pos().ToString(CultureInfo.InvariantCulture) +
                    "|" + value.Len().ToString(CultureInfo.InvariantCulture) +
                    "|" + value.Code().ToString(CultureInfo.InvariantCulture);
            }))
            : "-";
        return file + "|" + diagnostic.Pos().ToString(CultureInfo.InvariantCulture) +
            "|" + diagnostic.Len().ToString(CultureInfo.InvariantCulture) +
            "|" + diagnostic.Code().ToString(CultureInfo.InvariantCulture) +
            "|" + ((int)diagnostic.Category()).ToString(CultureInfo.InvariantCulture) +
            "|" + Escape(diagnostic.MessageKey().Value) +
            "|" + args + "|" + related;
    }

    private static bool IsReservedMemberName(string name) =>
        name.Length >= 2 && name[0] == '\u00FE' && name[1] != '@' && name[1] != '#';

    private static void Emit(List<string> lines, string caseId, string key, string value) =>
        lines.Add(caseId + "\t" + key + "\t" + value);

    private static string Escape(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\t", "\\t", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal)
            .Replace("\r", "\\r", StringComparison.Ordinal);

    private static string Normalize(string value, string root)
    {
        value = value.Replace('\\', '/');
        string normalizedRoot = root.Replace('\\', '/').TrimEnd('/');
        if (normalizedRoot.Length == 0)
        {
            return value;
        }

        while (true)
        {
            int index = value.IndexOf(normalizedRoot, StringComparison.OrdinalIgnoreCase);
            if (index < 0)
            {
                return value;
            }

            value = value[..index] + "<ROOT>" + value[(index + normalizedRoot.Length)..];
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
            :
            [
                Path.Combine(Environment.CurrentDirectory, "..", "upstream", "tsc", "internal"),
                Path.Combine(Environment.CurrentDirectory, ".reference", "TypeScript", "tsc", "internal"),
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
            "Upstream internal directory not found. Pass --upstream <tsc/internal>.");
    }

    private static async Task<List<string>> RunGoOracleAsync(string upstreamInternal, string fixtureRoot)
    {
        string upstreamRoot = Directory.GetParent(upstreamInternal)?.FullName
            ?? throw new InvalidDataException("Upstream internal directory has no parent.");
        string goSumPath = Path.Combine(upstreamRoot, "go.sum");
        string mainPath = Path.Combine(AppContext.BaseDirectory, "oracle_main.go");
        string hookPath = Path.Combine(AppContext.BaseDirectory, "oracle_hook.go");
        if (!File.Exists(goSumPath) || !File.Exists(mainPath) || !File.Exists(hookPath))
        {
            throw new FileNotFoundException("Go oracle inputs were not found.");
        }

        string tempDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-checkaugmentation-go-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(tempDirectory);
        try
        {
            string overlayDirectory = Path.Combine(tempDirectory, "overlay");
            Directory.CreateDirectory(overlayDirectory);
            string tempHookPath = Path.Combine(overlayDirectory, "oracle_hook.go");
            File.Copy(hookPath, tempHookPath);
            File.Copy(mainPath, Path.Combine(tempDirectory, "main.go"));
            File.Copy(goSumPath, Path.Combine(tempDirectory, "go.sum"));
            await File.WriteAllTextAsync(
                Path.Combine(tempDirectory, "go.mod"),
                BuildGoModule(upstreamRoot),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            string virtualPath = Path.Combine(
                upstreamInternal,
                "checker",
                "zz_tscs_checkaugmentation_oracle.go").Replace('\\', '/');
            string backingPath = tempHookPath.Replace('\\', '/');
            await File.WriteAllTextAsync(
                Path.Combine(tempDirectory, "overlay.json"),
                "{\"Replace\":{\"" + EscapeJson(virtualPath) + "\":\"" + EscapeJson(backingPath) + "\"}}",
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            string goCommand = Environment.GetEnvironmentVariable("TSCS_GO1274") is { Length: > 0 } resolvedGo
                ? resolvedGo
                : "go";
            string output = await RunProcessAsync(
                goCommand,
                ["run", "-mod=mod", "-overlay", "overlay.json", ".", "--fixture-root", fixtureRoot],
                tempDirectory,
                new Dictionary<string, string>
                {
                    ["GOTOOLCHAIN"] = Path.IsPathRooted(goCommand) ? "local" : "go1.27.4",
                    ["GOWORK"] = "off",
                    ["GOPROXY"] = "off",
                    ["GOSUMDB"] = "off",
                });
            return output.Replace("\r\n", "\n", StringComparison.Ordinal)
                .TrimEnd('\n')
                .Split('\n')
                .ToList();
        }
        finally
        {
            Directory.Delete(tempDirectory, recursive: true);
        }
    }

    private static string BuildGoModule(string upstreamRoot) =>
        "module github.com/microsoft/TypeScript/tsc/checkaugmentationoracle\n\n" +
        "go 1.27\n\n" +
        "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
        "replace github.com/microsoft/TypeScript/tsc => " + upstreamRoot.Replace('\\', '/') + "\n";

    private static async Task<string> RunProcessAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        string workingDirectory,
        IReadOnlyDictionary<string, string> environment)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = fileName,
            WorkingDirectory = workingDirectory,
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
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("The Go augmentation oracle process exceeded 120 seconds.");
        }

        string stdout = await stdoutTask;
        string stderr = await stderrTask;
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                "The Go augmentation oracle exited with code " +
                process.ExitCode.ToString(CultureInfo.InvariantCulture) + ": " + stderr);
        }

        return stdout;
    }

    private static void Compare(IReadOnlyList<string> expected, IReadOnlyList<string> actual)
    {
        int count = Math.Max(expected.Count, actual.Count);
        for (int index = 0; index < count; index++)
        {
            string? expectedLine = index < expected.Count ? expected[index] : null;
            string? actualLine = index < actual.Count ? actual[index] : null;
            if (!string.Equals(expectedLine, actualLine, StringComparison.Ordinal))
            {
                Console.Error.WriteLine("--- Go observations ---");
                foreach (string line in expected)
                {
                    Console.Error.WriteLine(line);
                }
                Console.Error.WriteLine("--- C# observations ---");
                foreach (string line in actual)
                {
                    Console.Error.WriteLine(line);
                }
                throw new InvalidDataException(
                    "Go augmentation oracle mismatch at line " +
                    (index + 1).ToString(CultureInfo.InvariantCulture) + ".\nGo: " +
                    (expectedLine ?? "<missing>") + "\nC#: " + (actualLine ?? "<missing>"));
            }
        }
    }

    private static string EscapeJson(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal);
}
