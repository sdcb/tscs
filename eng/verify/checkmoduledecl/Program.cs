// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go and
// .reference/TypeScript/tsc/internal/checker/grammarchecks.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: real multi-file differential verifier for
// Checker/ModuleDeclarations, including diagnostics, module state, and
// import-attributes type cache observations.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Checker;
using TypeScriptCS.Compiler.Graph;
using TypeScriptCS.Core;
using TypeScriptCS.Vfs.OsVfs;
using AstApi = TypeScriptCS.Ast.Ast;
using CheckerApi = TypeScriptCS.Checker.Checker;
using CheckerProgram = TypeScriptCS.Checker.Program;
using CheckerType = TypeScriptCS.Checker.Type;
using Diagnostic = TypeScriptCS.Ast.Diagnostic;
using TsPathHelpers = TypeScriptCS.TsPath.TsPath;

namespace CheckModuleDeclVerifier;

internal sealed record CaseRequest(string Id, string Root);

internal sealed record FixtureCase(
    string Id,
    string Config,
    Dictionary<string, string> Files);

internal static class Program
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    private static async Task<int> Main(string[] args)
    {
        string? fixtureRoot = null;
        try
        {
            Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            string upstreamInternal = ResolveUpstreamInternal(args);
            fixtureRoot = Path.Combine(
                Path.GetTempPath(),
                "tscs-checkmoduledecl-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
            Directory.CreateDirectory(fixtureRoot);

            FixtureCase[] cases = BuildCases();
            List<CaseRequest> requests = WriteFixture(fixtureRoot, cases);
            List<string> actual = RunCSharp(fixtureRoot, cases);
            List<string> expected = await RunGoOracleAsync(upstreamInternal, fixtureRoot);
            Compare(expected, actual);
            int boundaryChecks = VerifyExplicitBoundaries(fixtureRoot);
            Console.WriteLine(
                "ALL PASSED: Checker/ModuleDeclarations " +
                cases.Length.ToString(CultureInfo.InvariantCulture) + " Go differential cases, " +
                actual.Count.ToString(CultureInfo.InvariantCulture) + " observations, " +
                boundaryChecks.ToString(CultureInfo.InvariantCulture) + " explicit boundaries");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception);
            return 1;
        }
        finally
        {
            if (fixtureRoot is not null)
            {
                TryDeleteDirectory(fixtureRoot);
            }
        }
    }

    private static string Config(
        string[] files,
        string extraOptions = "",
        string module = "esnext",
        string target = "es2022")
    {
        string fileList = string.Join(",", files.Select(static file => JsonSerializer.Serialize(file)));
        string moduleResolution = module == "commonjs" ? "node" : "bundler";
        string options = extraOptions.Length == 0 ? string.Empty : "," + extraOptions;
        return "{\"compilerOptions\":{" +
            "\"target\":\"" + target + "\"," +
            "\"module\":\"" + module + "\"," +
            "\"moduleResolution\":\"" + moduleResolution + "\"," +
            "\"strict\":true,\"noLib\":true,\"noEmit\":true" +
            options +
            "},\"files\":[" + fileList + "]}";
    }

    private static Dictionary<string, string> Files(params (string Name, string Text)[] files)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach ((string name, string text) in files)
        {
            result.Add(name, text);
        }

        return result;
    }

    private static FixtureCase[] BuildCases() =>
    [
        new(
            "namespace-basic",
            Config(["values.ts"]),
            Files(("values.ts", """
                namespace Values {
                  export const answer: number = 42;
                  export interface Shape { value: string; }
                  export type Alias = Shape | number;
                }
                namespace InvalidBody {
                  export const wrong: number = "bad";
                }
                namespace TypeOnly {
                  export interface Marker { readonly id: number; }
                }
                """))),

        new(
            "namespace-forms",
            Config(["forms.ts"]),
            Files(("forms.ts", """
                module Legacy { export const value: number = 1; }
                namespace Outer.Inner { export const x: number = 1; }
                namespace Outer { export interface Added { x: number; } }
                """))),

        new(
            "module-context",
            Config(["context.ts"]),
            Files(("context.ts", """
                namespace N { declare module "pkg" {} }
                function host() { namespace Illegal {} }
                if (true) { namespace IllegalTwo {} }
                """))),

        new(
            "ambient-modules",
            Config(["ambient.ts"]),
            Files(("ambient.ts", """
                declare module "pkg" { export const value: number; }
                declare module "./relative" {}
                declare module "outer" {
                  module "inner" {}
                }
                module "missing-declare" {}
                """))),

        new(
            "check-smoke-ambient-module-initializer",
            Config(["main.ts"]),
            Files(("main.ts", """
                declare namespace Values { const answer: number; }
                declare module "pkg" { export const value: number = 1; }
                """))),

        new(
            "global-augmentation",
            Config(["main.ts", "ambient.ts"]),
            Files(
                ("main.ts", """
                    export {};
                    declare global {
                      interface Window { custom: number; }
                    }
                    global {
                      interface Bad { missing: string; }
                    }
                    """),
                ("ambient.ts", """
                    declare global { interface ScriptGlobal { x: number; } }
                    """))),

        new(
            "erasable-namespace",
            Config(["main.ts"], "\"erasableSyntaxOnly\":true"),
            Files(("main.ts", """
                export {};
                namespace Runtime { export const value: number = 1; }
                namespace TypesOnly { export interface I { x: number; } }
                declare namespace AmbientRuntime { const value: number; }
                """))),

        new(
            "isolated-namespace",
            Config(["script.ts", "module.ts"], "\"isolatedModules\":true"),
            Files(
                ("script.ts", """
                    namespace ScriptName { export const value: number = 1; }
                    namespace ScriptTypes { export interface I { value: number; } }
                    """),
                ("module.ts", """
                    export {};
                    namespace LocalName { export const value: number = 1; }
                    """))),

        new(
            "preserve-const-enum-module",
            Config(["main.ts"], "\"isolatedModules\":true,\"preserveConstEnums\":true"),
            Files(("main.ts", """
                namespace Preserved { export const enum E { A = 1 } }
                """))),

        new(
            "verbatim-global",
            Config(["global.ts"], "\"isolatedModules\":true,\"verbatimModuleSyntax\":true"),
            Files(("global.ts", """
                namespace GlobalVerbatim { export const value: number = 1; }
                """))),

        new(
            "verbatim-commonjs",
            Config(["main.ts"], "\"verbatimModuleSyntax\":true", module: "commonjs"),
            Files(("main.ts", """
                export namespace ExportedNamespace { export const value: number = 1; }
                """))),

        new(
            "merge-order-forms",
            Config(["merge.ts"]),
            Files(("merge.ts", """
                namespace BeforeClass { export const x: number = 1; }
                class BeforeClass {}
                function BeforeFunction(): void {}
                namespace BeforeFunction { export const y: number = 2; }
                namespace AfterClass { export const z: number = 3; }
                class AfterClass {}
                declare function AmbientFunction(): void;
                namespace AmbientFunction { export const y: number = 1; }
                namespace BeforeAmbientClass { export const z: number = 1; }
                declare class BeforeAmbientClass {}
                """))),

        new(
            "merge-cross-file",
            Config(["class.ts", "namespace.ts"]),
            Files(
                ("class.ts", "class CrossMerge { value: number = 1; }\n"),
                ("namespace.ts", "namespace CrossMerge { export const x: number = 1; }\n"))),

        new(
            "augmentation-elements",
            Config(["target.ts", "apply.ts"], "\"noUncheckedSideEffectImports\":false"),
            Files(
                ("target.ts", "export const value = 1;\nexport interface Shape { x: number; }\n"),
                ("apply.ts", """
                    export {};
                    import { value } from "./target";
                    declare module "./target" {
                      export { value };
                      import "./target";
                      export const added: number;
                    }
                    declare global {
                      export {};
                      import "./target";
                    }
                    """))),

        new(
            "attributes-and-cache",
            Config(["globals.ts", "modules.ts"]),
            Files(
                ("globals.ts", "interface ImportAttributes { type: \"json\" | \"js\"; }\n"),
                ("modules.ts", """
                    declare module "pkg-ok" with { type: "json" } {}
                    declare module "pkg-also-ok" with { type: "js" } {}
                    declare module "pkg-syntax" with { readonly type: "json"; } {}
                    declare module "pkg-plain" {}
                    """))),

        new(
            "attributes-without-global",
            Config(["globals.ts", "modules.ts"]),
            Files(
                ("globals.ts", "interface String {}\n"),
                ("modules.ts", """
                    declare module "pkg" with { type: "json" } {}
                    declare module "pkg2" {}
                    """))),

        new(
            "augmentation-attributes",
            Config(["globals.ts", "target.ts", "main.ts"]),
            Files(
                ("globals.ts", "interface String {}\n"),
                ("target.ts", "export const value = 1;\n"),
                ("main.ts", "export {};\ndeclare module \"./target\" with { type: \"json\" } {}\n"))),

        new(
            "commonjs-collisions",
            Config(["main.ts"], module: "commonjs", target: "es2015"),
            Files(("main.ts", """
                export {};
                export namespace require { export const value: number = 1; }
                export namespace exports { export const value: number = 2; }
                export namespace Object { export const value: number = 3; }
                """))),

        new(
            "merged-exports",
            Config(["main.ts"]),
            Files(("main.ts", """
                export {};
                export namespace Mixed { export const a: number = 1; }
                namespace Mixed { export const b: number = 2; }
                """))),

        new(
            "unicode-keyword",
            Config(["main.ts"]),
            Files(("main.ts", "/* 中文😀 */ module 名字 { export const x: number = 1; }\n"))),
    ];

    private static List<CaseRequest> WriteFixture(string fixtureRoot, FixtureCase[] cases)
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
                string? directory = Path.GetDirectoryName(fullPath);
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                File.WriteAllText(
                    fullPath,
                    source.Replace("\r\n", "\n", StringComparison.Ordinal),
                    new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            }

            File.WriteAllText(
                Path.Combine(caseRoot, "tsconfig.json"),
                item.Config.Replace("\r\n", "\n", StringComparison.Ordinal),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            requests.Add(new CaseRequest(item.Id, relativeRoot));
        }

        File.WriteAllText(
            Path.Combine(fixtureRoot, "cases.json"),
            JsonSerializer.Serialize(requests, JsonOptions),
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return requests;
    }

    private static List<string> RunCSharp(string fixtureRoot, FixtureCase[] cases)
    {
        var lines = new List<string>();
        foreach (FixtureCase item in cases)
        {
            string root = Path.Combine(fixtureRoot, "cases", item.Id);
            var rootDirectory = TsPathHelpers.RootedDirectoryPathFromAbsolute(root);
            ProgramGraph graph = ProgramGraphLoader.LoadFromConfigFile(
                rootDirectory.ResolveFile("tsconfig.json"),
                OsVfs.FS());
            var program = new CheckerProgram(graph);
            CheckerApi checker = program.GetTypeChecker();
            checker.Diagnostics = new DiagnosticsCollection();
            int baseline = checker.Diagnostics.GetDiagnostics().Length;
            foreach (SourceFile file in checker.Files)
            {
                _ = checker.CheckModuleDeclarations(file);
            }

            Diagnostic[] diagnostics = checker.Diagnostics.GetDiagnostics();
            if (baseline > diagnostics.Length)
            {
                baseline = diagnostics.Length;
            }

            Emit(
                lines,
                item.Id,
                "diagnostic.count",
                (diagnostics.Length - baseline).ToString(CultureInfo.InvariantCulture));
            for (int index = baseline; index < diagnostics.Length; index++)
            {
                Emit(
                    lines,
                    item.Id,
                    "diagnostic." + (index - baseline).ToString(CultureInfo.InvariantCulture),
                    DescribeDiagnostic(diagnostics[index], root));
            }

            List<ModuleDeclaration> modules = CollectOutermostModules(checker);
            Emit(
                lines,
                item.Id,
                "module.count",
                modules.Count.ToString(CultureInfo.InvariantCulture));
            for (int index = 0; index < modules.Count; index++)
            {
                EmitModuleState(lines, item.Id, "module." + index.ToString(CultureInfo.InvariantCulture), modules[index], checker, root);
            }
        }

        return lines;
    }

    private static List<ModuleDeclaration> CollectOutermostModules(CheckerApi checker)
    {
        var modules = new List<ModuleDeclaration>();
        void Visit(Node node)
        {
            if (node.Kind == Kind.ModuleDeclaration)
            {
                modules.Add(NodeCasts.AsModuleDeclaration(node));
                return;
            }

            node.ForEachChild(child =>
            {
                Visit(child);
                return false;
            });
        }

        foreach (SourceFile file in checker.Files)
        {
            Node[]? statements = file.Statements?.Nodes;
            if (statements is null)
            {
                continue;
            }

            for (int index = 0; index < statements.Length; index++)
            {
                Visit(statements[index]);
            }
        }

        return modules;
    }

    private static void EmitModuleState(
        List<string> lines,
        string caseId,
        string prefix,
        ModuleDeclaration module,
        CheckerApi checker,
        string root)
    {
        SourceFile? file = AstApi.GetSourceFileOfNode(module);
        string fileName = file is null ? "<none>" : Normalize(file.FileName.AsString(), root);
        Node name = module.Name
            ?? throw new InvalidDataException("ModuleDeclaration has no name.");
        Emit(
            lines,
            caseId,
            prefix + ".node",
            fileName + "@" + module.Pos().ToString(CultureInfo.InvariantCulture) + ":" +
                module.End().ToString(CultureInfo.InvariantCulture) + ":" +
                ((int)module.Kind).ToString(CultureInfo.InvariantCulture) + ":" +
                Escape(NodeAccessors.Text(name)));

        Symbol? symbol = module.Symbol;
        if (symbol is null)
        {
            Emit(lines, caseId, prefix + ".symbol", "-");
            return;
        }

        Emit(
            lines,
            caseId,
            prefix + ".symbol.flags",
            ((uint)symbol.Flags()).ToString(CultureInfo.InvariantCulture));
        Emit(
            lines,
            caseId,
            prefix + ".declarations",
            (symbol.Declarations()?.Length ?? 0).ToString(CultureInfo.InvariantCulture));
        Emit(
            lines,
            caseId,
            prefix + ".state",
            ((int)AstApi.GetModuleInstanceState(module)).ToString(CultureInfo.InvariantCulture));

        CheckerType attributesType = checker.GetTypeOfModuleImportAttributes(symbol);
        CheckerType cachedAttributesType = checker.GetTypeOfModuleImportAttributes(symbol);
        string attributesSymbol = attributesType.SymbolValue is { } typeSymbol
            ? AstApi.EscapeSymbolName(typeSymbol.Name())
            : "-";
        Emit(
            lines,
            caseId,
            prefix + ".attributes.type",
            ((uint)attributesType.Flags()).ToString(CultureInfo.InvariantCulture) + "|" +
                ((uint)attributesType.ObjectFlags()).ToString(CultureInfo.InvariantCulture) + "|" +
                Escape(attributesSymbol));
        Emit(
            lines,
            caseId,
            prefix + ".attributes.cached",
            ReferenceEquals(attributesType, cachedAttributesType).ToString().ToLowerInvariant());
        Emit(
            lines,
            caseId,
            prefix + ".attributes.empty",
            ReferenceEquals(attributesType, checker.EmptyObjectType).ToString().ToLowerInvariant());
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

    private static int VerifyExplicitBoundaries(string fixtureRoot)
    {
        string root = Path.Combine(fixtureRoot, "boundaries");
        Directory.CreateDirectory(root);
        const string statementBoundary = "namespace Boundary { import fs = require(\"fs\"); }\n";
        AssertBoundary(
            Path.Combine(root, "statement"),
            Config(["main.ts"]),
            statementBoundary,
            "KindImportEqualsDeclaration");

        const string attributesBoundary = """
            interface ImportAttributes { type: "json" | "js"; }
            declare module "pkg" with { type: "number" } {}
            """;
        AssertBoundary(
            Path.Combine(root, "attributes"),
            Config(["main.ts"]),
            attributesBoundary,
            "structured object, generic, or JSX relation diagnostics");
        return 2;
    }

    private static void AssertBoundary(
        string root,
        string config,
        string source,
        string expectedMessage)
    {
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "main.ts"), source, new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(root, "tsconfig.json"), config, new UTF8Encoding(false));
        var rootDirectory = TsPathHelpers.RootedDirectoryPathFromAbsolute(root);
        ProgramGraph graph = ProgramGraphLoader.LoadFromConfigFile(
            rootDirectory.ResolveFile("tsconfig.json"),
            OsVfs.FS());
        var program = new CheckerProgram(graph);
        CheckerApi checker = program.GetTypeChecker();
        SourceFile file = checker.Files.Single();
        try
        {
            _ = checker.CheckModuleDeclarations(file);
        }
        catch (NotSupportedException exception) when (
            exception.Message.Contains(expectedMessage, StringComparison.Ordinal))
        {
            return;
        }

        throw new InvalidDataException(
            "Expected an explicit NotSupportedException for boundary '" + expectedMessage + "'.");
    }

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
                throw new ArgumentException("Usage: CheckModuleDeclVerifier --upstream <tsc/internal>");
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
                File.Exists(Path.Combine(fullPath, "compiler", "program.go")) &&
                File.Exists(Path.Combine(fullPath, "binder", "binder.go")))
            {
                return fullPath;
            }
        }

        throw new DirectoryNotFoundException(
            "Upstream internal directory not found. Pass --upstream <tsc/internal>.");
    }

    private static async Task<List<string>> RunGoOracleAsync(
        string upstreamInternal,
        string fixtureRoot)
    {
        string upstreamRoot = Directory.GetParent(upstreamInternal)?.FullName
            ?? throw new InvalidDataException("Upstream internal directory has no parent.");
        string goSumPath = Path.Combine(upstreamRoot, "go.sum");
        string hookPath = Path.Combine(AppContext.BaseDirectory, "oracle_hook.go");
        string mainPath = Path.Combine(AppContext.BaseDirectory, "oracle_main.go");
        if (!File.Exists(goSumPath) || !File.Exists(hookPath) || !File.Exists(mainPath))
        {
            throw new FileNotFoundException("Go oracle inputs were not found.");
        }

        string tempDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-checkmoduledecl-go-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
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
                "module github.com/microsoft/TypeScript/tsc/checkmoduledecloracle\n\n" +
                "go 1.27\n\n" +
                "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
                "replace github.com/microsoft/TypeScript/tsc => " + upstreamRoot.Replace('\\', '/') + "\n",
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            string virtualPath = Path.Combine(upstreamInternal, "checker", "zz_tscs_checkmoduledecl_oracle.go")
                .Replace('\\', '/');
            string backingPath = tempHookPath.Replace('\\', '/');
            await File.WriteAllTextAsync(
                Path.Combine(tempDirectory, "overlay.json"),
                JsonSerializer.Serialize(new Dictionary<string, object>
                {
                    ["Replace"] = new Dictionary<string, string>
                    {
                        [virtualPath] = backingPath,
                    },
                }),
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
            TryDeleteDirectory(tempDirectory);
        }
    }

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

        using Process process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Failed to start " + fileName);
        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(180));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException(fileName + " exceeded 180 seconds.");
        }

        string stdout = await stdoutTask;
        string stderr = await stderrTask;
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                fileName + " exited with " + process.ExitCode.ToString(CultureInfo.InvariantCulture) + ": " + stderr);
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
                    "Go module declaration oracle mismatch at line " +
                    (index + 1).ToString(CultureInfo.InvariantCulture) + ".\nGo: " +
                    (expectedLine ?? "<missing>") + "\nC#: " + (actualLine ?? "<missing>"));
            }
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
