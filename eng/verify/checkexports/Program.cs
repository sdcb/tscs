// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go,
// grammarchecks.go, links.go, types.go, and compiler/program.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: real multi-file Go differential verifier for the
// Checker/ExportChecking slice using ProgramGraph, Binder, and the shared link stores.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Binder;
using TypeScriptCS.Checker;
using TypeScriptCS.Compiler.Graph;
using TypeScriptCS.Core;
using TypeScriptCS.Module;
using TypeScriptCS.TsOptions.Config;
using TypeScriptCS.TsOptions.Projects;
using TypeScriptCS.TsPath;
using TypeScriptCS.Vfs;
using TypeScriptCS.Vfs.OsVfs;
using AstApi = TypeScriptCS.Ast.Ast;
using BinderApi = TypeScriptCS.Binder.Binder;
using CheckerApi = TypeScriptCS.Checker.Checker;
using CheckerProgram = TypeScriptCS.Checker.Program;
using CheckerType = TypeScriptCS.Checker.Type;
using Diagnostic = TypeScriptCS.Ast.Diagnostic;
using ParserApi = TypeScriptCS.Parser.Parser;
using TsPathHelpers = TypeScriptCS.TsPath.TsPath;

namespace CheckExportsVerifier;

internal sealed record OracleRequest(string Id, string Config, string Root);

internal sealed record OracleResponse(string Id, string Error, string[] Lines);

internal sealed record DifferentialCase(
    string Id,
    string Config,
    Dictionary<string, string> Files);

internal sealed record CaseRun(
    DifferentialCase Case,
    string Root,
    CheckerProgram Program,
    CheckerApi Checker,
    string[] Lines);

internal static class Program
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = false,
    };

    private static async Task<int> Main(string[] args)
    {
        try
        {
            Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            string repositoryRoot = FindRepositoryRoot();
            string upstreamInternal = ResolveUpstreamInternal(args, repositoryRoot);
            string upstreamRoot = Directory.GetParent(upstreamInternal)?.FullName
                ?? throw new DirectoryNotFoundException("Upstream internal directory has no parent.");

            DifferentialCase[] cases = BuildCases();
            string fixtureRoot = Path.Combine(
                Path.GetTempPath(),
                "tscs-checkexports-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
            Directory.CreateDirectory(fixtureRoot);
            try
            {
                var requests = new List<OracleRequest>(cases.Length);
                var runs = new Dictionary<string, CaseRun>(StringComparer.Ordinal);
                var csharpSnapshots = new List<OracleResponse>(cases.Length);
                foreach (DifferentialCase item in cases)
                {
                    string caseRoot = Path.Combine(fixtureRoot, "cases", item.Id);
                    CreateFixture(caseRoot, item.Config, item.Files);
                    var request = new OracleRequest(
                        item.Id,
                        "tsconfig.json",
                        caseRoot.Replace('\\', '/'));
                    requests.Add(request);
                    CaseRun run = RunCSharp(item, request);
                    runs.Add(item.Id, run);
                    csharpSnapshots.Add(new OracleResponse(item.Id, string.Empty, run.Lines));
                }

                List<OracleResponse> goSnapshots = await RunGoOracleAsync(
                    repositoryRoot,
                    upstreamInternal,
                    upstreamRoot,
                    fixtureRoot,
                    requests);
                CompareSnapshots(csharpSnapshots, goSnapshots);
                VerifyDiagnosticCoverage(runs);
                VerifySymbolAndLinkState(runs);
                int boundaries = VerifyExplicitBoundaries(fixtureRoot);

                Console.WriteLine(
                    $"PASS check exports: {cases.Length.ToString(CultureInfo.InvariantCulture)} " +
                    $"multi-file Go differential cases " +
                    $"({csharpSnapshots.Sum(static snapshot => snapshot.Lines.Length).ToString(CultureInfo.InvariantCulture)} observations), " +
                    $"{boundaries.ToString(CultureInfo.InvariantCulture)} explicit boundary checks, " +
                    "identity and alias-reference assertions.");
                return 0;
            }
            finally
            {
                TryDeleteDirectory(fixtureRoot);
            }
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
    }

    private static DifferentialCase[] BuildCases()
    {
        Dictionary<string, string> reexportFiles = NewFiles(
            ("globals.ts", "const globalValue = 1;\n"),
            ("values.ts", """
                const localValue = 1;
                export { localValue as exposed };
                export const alpha = 1;
                export interface Shape { x: number; }
                export type Alias = string;
                """),
            ("default.ts", "const rootDefault = 2;\nexport default rootDefault;\n"),
            ("bridge.ts", """
                export { alpha as renamed, Shape, Alias, exposed } from "./values";
                export { default as defaultBridge } from "./default";
                export * from "./values";
                export * as ns from "./values";
                """),
            ("import-reexport.ts", """
                import { alpha as importedAlpha } from "./values";
                export { importedAlpha as localAlias };
                """),
            ("main.ts", """
                /* 中文😀 */
                export { renamed as finalName, defaultBridge, ns, absent } from "./bridge";
                export { globalValue };
                export { undefined, globalThis };
                export { localMissing };
                export * from "./missing-module";
                export { nope } from "./missing-module";
                """));

        Dictionary<string, string> assignmentFiles = NewFiles(
            ("target.ts", """
                export const value = 1;
                export type OnlyType = string;
                """),
            ("default-id.ts", """
                import { value } from "./target";
                export default value;
                """),
            ("equals-id.ts", """
                import { value } from "./target";
                export = value;
                """),
            ("default-expression.ts", "export default 42;\n"),
            ("default-missing.ts", "export default missingValue;\n"),
            ("equals-missing.ts", "export = missingEqualsValue;\n"),
            ("default-type.ts", """
                import { OnlyType } from "./target";
                export default OnlyType;
                """),
            ("equals-type.ts", """
                import { OnlyType } from "./target";
                export = OnlyType;
                """),
            ("mixed.ts", "const x = 1;\nexport const y = 2;\nexport = x;\n"),
            ("duplicates.ts", "export var duplicate = 1;\nexport var duplicate = 2;\n"),
            ("merged.ts", "export type Merged = string;\nexport const Merged = 1;\n"),
            ("main.ts", "export * from \"./target\";\n"));

        Dictionary<string, string> grammarFiles = NewFiles(
            ("target.ts", "export const value = 1;\n"),
            ("type-modifier.ts", "export type { type value } from \"./target\";\n"),
            ("namespace-export.ts", """
                namespace N {
                  const local = 1;
                  export { local };
                  export = local;
                }
                """),
            ("namespace-default.ts", """
                namespace N {
                  const local = 1;
                  export default local;
                }
                """),
            ("block-export.ts", "if (true) { export { value } from \"./target\"; }\n"),
            ("block-default.ts", "if (true) { export default 1; }\n"),
            ("modifiers.ts", "declare export { value } from \"./target\";\n"),
            ("ambient-relative.ts", "declare module \"pkg\" { export { value } from \"./target\"; }\n"),
            ("valid.ts", """
                export { value as alias } from "./target";
                export * as all from "./target";
                """));

        Dictionary<string, string> verbatimFiles = NewFiles(
            ("types.ts", """
                export interface Shape { x: number; }
                export type Alias = string;
                export const value = 1;
                export enum E { A }
                export const enum CE { A }
                """),
            ("main.ts", """
                export { value } from "./types";
                export { Shape } from "./types";
                export type { Alias } from "./types";
                """),
            ("local.cts", """
                import { value as importedValue } from "./types";
                export { importedValue };
                """),
            ("default-cjs.ts", "const v = 1;\nexport default v;\n"),
            ("equals-cjs.ts", "const v = 1;\nexport = v;\n"),
            ("aliases.ts", """
                import { Shape, value as actual } from "./types";
                export { Shape, actual };
                """));

        Dictionary<string, string> isolatedFiles = NewFiles(
            ("types.ts", """
                export interface Shape { x: number; }
                export type Alias = string;
                export const value = 1;
                """),
            ("main.ts", """
                export { Shape } from "./types";
                export { value } from "./types";
                import type { Shape as TypeShape } from "./types";
                export { TypeShape };
                import { Alias as ImportedAlias } from "./types";
                export { ImportedAlias };
                """));

        Dictionary<string, string> attributeFiles = NewFiles(
            ("target.ts", "export const value = 1;\n"),
            ("valid.ts", "export { value } from \"./target\" with { type: \"json\" };\n"),
            ("bad-value.ts", "export { value } from \"./target\" with { type: 1 };\n"),
            ("type-only.ts", """
                export type { value as ValueType } from "./target"
                  with { type: "json", "resolution-mode": "import" };
                """),
            ("resolution-invalid-type.ts", """
                export type { value as ValueType } from "./target"
                  with { "resolution-mode": "bad" };
                """),
            ("resolution-invalid-value.ts", """
                export { value } from "./target" with { "resolution-mode": "bad" };
                """),
            ("resolution-mode.ts", """
                export { value } from "./target" with { "resolution-mode": "import" };
                """));

        Dictionary<string, string> equalsStarFiles = NewFiles(
            ("only-equals.ts", "const value = 1;\nexport = value;\n"),
            ("left.ts", "export const clash = 1;\n"),
            ("right.ts", "export const clash = 2;\n"),
            ("ambiguous.ts", """
                export * from "./left";
                export * from "./right";
                """),
            ("star-equals.ts", "export * from \"./only-equals\";\n"),
            ("same-name.ts", """
                export { clash } from "./left";
                export { clash } from "./right";
                """),
            ("mixed.ts", "export const named = 1;\nconst value = 2;\nexport = value;\n"));

        Dictionary<string, string> erasableFiles = NewFiles(
            ("target.ts", "export const value = 1;\n"),
            ("equals.ts", "const v = 1;\nexport = v;\n"),
            ("default.ts", "const v = 1;\nexport default v;\n"),
            ("reexport.ts", "export { value } from \"./target\";\n"));

        Dictionary<string, string> commonJsAttributes = NewFiles(
            ("target.ts", "export const value = 1;\n"),
            ("main.ts", "export { value } from \"./target\" with { type: \"json\" };\n"));

        Dictionary<string, string> verbatimAssignments = NewFiles(
            ("types.ts", """
                export const value = 1;
                export type OnlyType = string;
                """),
            ("typebridge.ts", "export type { value as TypeValue } from \"./types\";\n"),
            ("default-type-alias.ts", """
                import { OnlyType } from "./types";
                export default OnlyType;
                """),
            ("equals-type-alias.ts", """
                import { OnlyType } from "./types";
                export = OnlyType;
                """),
            ("default-type-only-value.ts", """
                import { TypeValue } from "./typebridge";
                export default TypeValue;
                """),
            ("equals-type-only-value.ts", """
                import { TypeValue } from "./typebridge";
                export = TypeValue;
                """),
            ("default-value.ts", """
                import { value } from "./types";
                export default value;
                """),
            ("equals-value.ts", """
                import { value } from "./types";
                export = value;
                """));

        return
        [
            new DifferentialCase(
                "reexport-chain",
                MakeConfig("esnext", [.. reexportFiles.Keys], new Dictionary<string, object?>()),
                reexportFiles),
            new DifferentialCase(
                "assignments-conflicts",
                MakeConfig("esnext", [.. assignmentFiles.Keys], new Dictionary<string, object?>()),
                assignmentFiles),
            new DifferentialCase(
                "grammar-contexts",
                MakeConfig("esnext", [.. grammarFiles.Keys], new Dictionary<string, object?>()),
                grammarFiles),
            new DifferentialCase(
                "verbatim-commonjs",
                MakeConfig(
                    "commonjs",
                    [.. verbatimFiles.Keys],
                    new Dictionary<string, object?>
                    {
                        ["isolatedModules"] = true,
                        ["verbatimModuleSyntax"] = true,
                    }),
                verbatimFiles),
            new DifferentialCase(
                "isolated-esnext",
                MakeConfig(
                    "esnext",
                    [.. isolatedFiles.Keys],
                    new Dictionary<string, object?> { ["isolatedModules"] = true }),
                isolatedFiles),
            new DifferentialCase(
                "import-attributes",
                MakeConfig("esnext", [.. attributeFiles.Keys], new Dictionary<string, object?>()),
                attributeFiles),
            new DifferentialCase(
                "export-equals-and-stars",
                MakeConfig("esnext", [.. equalsStarFiles.Keys], new Dictionary<string, object?>()),
                equalsStarFiles),
            new DifferentialCase(
                "erasable-syntax",
                MakeConfig(
                    "esnext",
                    [.. erasableFiles.Keys],
                    new Dictionary<string, object?> { ["erasableSyntaxOnly"] = true }),
                erasableFiles),
            new DifferentialCase(
                "commonjs-attributes",
                MakeConfig("commonjs", [.. commonJsAttributes.Keys], new Dictionary<string, object?>()),
                commonJsAttributes),
            new DifferentialCase(
                "verbatim-assignments",
                MakeConfig(
                    "esnext",
                    [.. verbatimAssignments.Keys],
                    new Dictionary<string, object?> { ["verbatimModuleSyntax"] = true }),
                verbatimAssignments),
        ];
    }

    private static Dictionary<string, string> NewFiles(
        params (string Path, string Source)[] entries)
    {
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach ((string path, string source) in entries)
        {
            files.Add(path, source.Replace("\r\n", "\n", StringComparison.Ordinal));
        }

        return files;
    }

    private static string MakeConfig(
        string module,
        string[] files,
        Dictionary<string, object?> extraOptions)
    {
        var compilerOptions = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["target"] = "es2022",
            ["module"] = module,
            ["moduleResolution"] = "bundler",
            ["strict"] = true,
            ["noImplicitAny"] = false,
            ["noLib"] = true,
            ["noEmit"] = true,
        };
        foreach ((string key, object? value) in extraOptions)
        {
            compilerOptions[key] = value;
        }

        string config = JsonSerializer.Serialize(
            new Dictionary<string, object?>
            {
                ["compilerOptions"] = compilerOptions,
                ["files"] = files,
            },
            JsonOptions);
        return config + "\n";
    }

    private static void CreateFixture(
        string projectRoot,
        string config,
        IReadOnlyDictionary<string, string> files)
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

            File.WriteAllText(
                fullPath,
                contents,
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }

        File.WriteAllText(
            Path.Combine(projectRoot, "tsconfig.json"),
            config,
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    private static CaseRun RunCSharp(DifferentialCase item, OracleRequest request)
    {
        var lines = new List<string>();
        bool hasImportAttributes = item.Files.Values.Any(
            static source => source.Contains(" with {", StringComparison.Ordinal));
        (CheckerProgram program, CheckerApi checker) = hasImportAttributes
            ? LoadProgramWithManualImportEdges(request, item.Files)
            : LoadProgram(request);
        // Mirror the Go oracle hook: isolate export-checking diagnostics from
        // checker-construction global diagnostics before running this slice.
        checker.Diagnostics = new DiagnosticsCollection();
        SourceFile[] files = program.SourceFiles();
        var linkLines = new List<string>();
        for (int fileIndex = 0; fileIndex < files.Length; fileIndex++)
        {
            SourceFile file = files[fileIndex];
            bool CheckExports(Node node)
            {
                switch (node.Kind)
                {
                    case Kind.ExportDeclaration:
                        checker.CheckExportDeclaration(node);
                        return false;
                    case Kind.ExportAssignment:
                        checker.CheckExportAssignment(node);
                        return false;
                    default:
                        return node.ForEachChild(CheckExports);
                }
            }

            foreach (Node statement in file.Statements?.Nodes ?? [])
            {
                _ = CheckExports(statement);
            }

            if (AstApi.IsExternalOrCommonJSModule(file))
            {
                checker.CheckExternalModuleExports(file);
            }
        }

        Diagnostic[] diagnostics = checker.Diagnostics.GetDiagnostics();
        Emit(lines, "diagnostic.count", diagnostics.Length.ToString(CultureInfo.InvariantCulture));
        for (int index = 0; index < diagnostics.Length; index++)
        {
            Emit(
                lines,
                "diagnostic." + index.ToString(CultureInfo.InvariantCulture),
                DescribeDiagnostic(diagnostics[index], request.Root));
        }

        for (int fileIndex = 0; fileIndex < files.Length; fileIndex++)
        {
            SourceFile file = files[fileIndex];
            string filePath = Normalize(file.FileName.AsString(), request.Root);
            bool Visit(Node node)
            {
                Symbol? symbol = BinderApi.GetSymbol(node);
                if (symbol is not null && (symbol.Flags() & SymbolFlags.Alias) != 0)
                {
                    AliasSymbolLinks links = checker.AliasSymbolLinks.Get(symbol);
                    string value =
                        "referenced=" + (links.Referenced ? "true" : "false") +
                        ";flags=" + ((uint)symbol.Flags()).ToString(CultureInfo.InvariantCulture) +
                        ";target=" + DescribeSymbol(links.AliasTarget, request.Root) +
                        ";typeOnly=" + DescribeNode(links.TypeOnlyDeclaration, request.Root);
                    Emit(
                        linkLines,
                        "alias." + filePath + "@" +
                        node.Pos().ToString(CultureInfo.InvariantCulture) + ":" +
                        ((int)node.Kind).ToString(CultureInfo.InvariantCulture),
                        value);
                }

                if (node.Kind == Kind.ImportAttributes)
                {
                    TypeNodeLinks links = checker.TypeNodeLinks.Get(node);
                    CheckerType? type = links.ResolvedType;
                    string value = type is null
                        ? "-"
                        : ((uint)type.Flags()).ToString(CultureInfo.InvariantCulture) + "|" +
                          ((uint)type.ObjectFlags()).ToString(CultureInfo.InvariantCulture);
                    Emit(
                        linkLines,
                        "attributes." + filePath + "@" +
                        node.Pos().ToString(CultureInfo.InvariantCulture) + ":" +
                        node.End().ToString(CultureInfo.InvariantCulture),
                        value);
                }

                return node.ForEachChild(Visit);
            }

            foreach (Node statement in file.Statements?.Nodes ?? [])
            {
                _ = Visit(statement);
            }

            if (AstApi.IsExternalOrCommonJSModule(file) && file.Symbol is not null)
            {
                ModuleSymbolLinks links = checker.ModuleSymbolLinks.Get(file.Symbol);
                Emit(
                    linkLines,
                    "module." + filePath + ".exportsChecked",
                    links.ExportsChecked ? "true" : "false");
            }
        }

        linkLines.Sort(StringComparer.Ordinal);
        lines.AddRange(linkLines);

        return new CaseRun(item, request.Root, program, checker, [.. lines]);
    }

    private static (CheckerProgram Program, CheckerApi Checker) LoadProgram(OracleRequest request)
    {
        RootedDirectoryPath rootDirectory = TsPathHelpers.RootedDirectoryPathFromAbsolute(request.Root);
        ProgramGraph graph = ProgramGraphLoader.LoadFromConfigFile(
            rootDirectory.ResolveFile(request.Config),
            OsVfs.FS());
        var program = new CheckerProgram(graph);
        return (program, program.GetTypeChecker());
    }

    /// <summary>
    /// ProgramGraph currently rejects export declarations carrying import attributes while
    /// computing resolution modes. This verifier-only builder parses the real source files
    /// and supplies the already-known sibling edges directly, allowing the export-checking
    /// slice itself to be compared against Go until ProgramGraph owns that resolution mode.
    /// </summary>
    private static (CheckerProgram Program, CheckerApi Checker) LoadProgramWithManualImportEdges(
        OracleRequest request,
        IReadOnlyDictionary<string, string> sources)
    {
        RootedDirectoryPath rootDirectory = TsPathHelpers.RootedDirectoryPathFromAbsolute(request.Root);
        FS filesystem = GraphFileSystem.Wrap(OsVfs.FS());
        var host = new DefaultParseConfigHost(filesystem);
        (ParsedProjectCommandLine? commandLine, _) = ProjectLoader.GetParsedCommandLineOfConfigFile(
            rootDirectory.ResolveFile(request.Config),
            host);
        if (commandLine is null)
        {
            throw new InvalidDataException("Could not parse the attribute fixture tsconfig.");
        }

        CompilerOptions options = commandLine.CompilerOptions();
        CaseSensitivity caseSensitivity = filesystem.CaseSensitivity();
        var parsed = new List<ParsedSource>();
        foreach ((string relativePath, string source) in sources)
        {
            RootedFilePath fileName = rootDirectory.ResolveFile(relativePath);
            PathKey pathKey = caseSensitivity.PathKey(new RootedPath(fileName.AsString()));
            var metadata = new SourceFileMetaData
            {
                ImpliedNodeFormat = ProgramGraphModes.GetImpliedNodeFormatForFile(fileName, string.Empty),
            };
            var parseOptions = new SourceFileParseOptions
            {
                FileName = fileName,
                PathKey = pathKey,
                ExternalModuleIndicatorOptions = AstApi.GetExternalModuleIndicatorOptions(
                    fileName,
                    options,
                    metadata),
            };
            SourceFile file = ParserApi.ParseSourceFile(
                parseOptions,
                source,
                ProgramGraphModes.EnsureScriptKindFromFileName(fileName));
            parsed.Add(new ParsedSource(relativePath, fileName, pathKey, file, []));
        }

        foreach (ParsedSource source in parsed)
        {
            int edgeIndex = 0;
            bool Visit(Node node)
            {
                if (node.Kind is Kind.ExportDeclaration or Kind.ImportDeclaration or Kind.JSImportDeclaration)
                {
                    Node? specifier = AstApi.GetExternalModuleName(node);
                    if (specifier is StringLiteral stringLiteral)
                    {
                        ParsedSource? target = ResolveManualFixtureTarget(parsed, stringLiteral.Text);
                        var edge = new ProgramGraphEdge
                        {
                            Kind = ProgramGraphEdgeKind.Import,
                            Specifier = stringLiteral.Text,
                            Index = edgeIndex++,
                            ReferenceRange = specifier.Loc,
                            ResolutionMode = ModuleKind.None,
                            ResolvedModule = target is null
                                ? new ResolvedModule()
                                : new ResolvedModule
                                {
                                    ResolvedFileName = target.FileName,
                                    ResolvedPath = target.PathKey,
                                },
                            ResolvedFileName = target?.FileName ?? default,
                            ResolvedPath = target?.PathKey ?? default,
                            IsResolved = target is not null,
                            AddedToProgram = true,
                            Source = source.Node,
                            Target = target?.Node,
                        };
                        source.Edges.Add(edge);
                    }
                }

                return node.ForEachChild(Visit);
            }

            foreach (Node statement in source.File.Statements?.Nodes ?? [])
            {
                _ = Visit(statement);
            }
        }

        ProgramGraphNode[] nodes = parsed.Select((source, index) =>
        {
            var node = new ProgramGraphNode
            {
                FileName = source.FileName,
                PathKey = source.PathKey,
                SourceFile = source.File,
                IsLibFile = false,
                IsDefaultLib = false,
                LibIndex = null,
                ProgramIndex = index,
                Edges = [.. source.Edges],
            };
            source.Node = node;
            return node;
        }).ToArray();
        foreach (ParsedSource source in parsed)
        {
            if (source.Node is null)
            {
                continue;
            }

            foreach (ProgramGraphEdge edge in source.Node.Edges)
            {
                edge.Source = source.Node;
            }
        }

        var filesByPath = new Dictionary<PathKey, ProgramGraphNode>();
        foreach (ProgramGraphNode node in nodes)
        {
            filesByPath.Add(node.PathKey, node);
        }

        var graph = new ProgramGraph(
            commandLine,
            caseSensitivity,
            default,
            nodes,
            nodes,
            [],
            [],
            [],
            [],
            filesByPath,
            new Dictionary<PathKey, ModeAwareCache<ResolvedModule>>(),
            new Dictionary<PathKey, ModeAwareCache<ResolvedTypeReferenceDirective>>(),
            new HashSet<PathKey>(),
            new Dictionary<PathKey, RootedFilePath[]>(),
            [],
            [],
            [],
            null,
            [],
            nodes,
            null,
            []);
        var program = new CheckerProgram(graph);
        return (program, program.GetTypeChecker());
    }

    private static ParsedSource? ResolveManualFixtureTarget(
        List<ParsedSource> sources,
        string specifier)
    {
        if (!specifier.StartsWith("./", StringComparison.Ordinal))
        {
            return null;
        }

        string relative = specifier[2..];
        string[] extensions = [".ts", ".tsx", ".d.ts", ".js", ".jsx", ".mts", ".cts"];
        foreach (ParsedSource source in sources)
        {
            string normalized = source.RelativePath.Replace('\\', '/');
            if (normalized == relative)
            {
                return source;
            }

            foreach (string extension in extensions)
            {
                if (normalized == relative + extension)
                {
                    return source;
                }
            }
        }

        return null;
    }

    private sealed class ParsedSource
    {
        internal ParsedSource(
            string relativePath,
            RootedFilePath fileName,
            PathKey pathKey,
            SourceFile file,
            List<ProgramGraphEdge> edges)
        {
            RelativePath = relativePath;
            FileName = fileName;
            PathKey = pathKey;
            File = file;
            Edges = edges;
        }

        internal string RelativePath { get; }
        internal RootedFilePath FileName { get; }
        internal PathKey PathKey { get; }
        internal SourceFile File { get; }
        internal List<ProgramGraphEdge> Edges { get; }
        internal ProgramGraphNode? Node { get; set; }
    }

    private static void Emit(List<string> lines, string key, string value) =>
        lines.Add(key + "\t" + Escape(value));

    private static string Escape(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\r", "\\r", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal)
            .Replace("\t", "\\t", StringComparison.Ordinal);

    private static string DescribeDiagnostic(Diagnostic diagnostic, string root)
    {
        string fileName = diagnostic.File() is { } file
            ? Normalize(file.FileName.AsString(), root)
            : "-";
        string args = string.Join("\u001f", diagnostic.MessageArgs() ?? []);
        string related = string.Join(
            ";",
            (diagnostic.RelatedInformation() ?? []).Select(item => DescribeDiagnosticBrief(item, root)));
        return string.Join(
            "|",
            fileName,
            diagnostic.Pos().ToString(CultureInfo.InvariantCulture),
            diagnostic.End().ToString(CultureInfo.InvariantCulture),
            diagnostic.Len().ToString(CultureInfo.InvariantCulture),
            diagnostic.Code().ToString(CultureInfo.InvariantCulture),
            ((int)diagnostic.Category()).ToString(CultureInfo.InvariantCulture),
            diagnostic.MessageKey().Value,
            args,
            "chain=" + (diagnostic.MessageChain()?.Length ?? 0).ToString(CultureInfo.InvariantCulture),
            "related=" + related);
    }

    private static string DescribeDiagnosticBrief(Diagnostic diagnostic, string root)
    {
        string fileName = diagnostic.File() is { } file
            ? Normalize(file.FileName.AsString(), root)
            : "-";
        string args = string.Join("\u001f", diagnostic.MessageArgs() ?? []);
        return string.Join(
            ":",
            fileName,
            diagnostic.Pos().ToString(CultureInfo.InvariantCulture),
            diagnostic.End().ToString(CultureInfo.InvariantCulture),
            diagnostic.Len().ToString(CultureInfo.InvariantCulture),
            diagnostic.Code().ToString(CultureInfo.InvariantCulture),
            ((int)diagnostic.Category()).ToString(CultureInfo.InvariantCulture),
            diagnostic.MessageKey().Value,
            args);
    }

    private static string DescribeNode(Node? node, string root)
    {
        if (node is null)
        {
            return "-";
        }

        string fileName = "<none>";
        if (AstApi.GetSourceFileOfNode(node) is { } file)
        {
            fileName = Normalize(file.FileName.AsString(), root);
        }

        return string.Join(
            "@",
            fileName,
            node.Pos().ToString(CultureInfo.InvariantCulture) + ":" +
            node.End().ToString(CultureInfo.InvariantCulture) + ":" +
            ((int)node.Kind).ToString(CultureInfo.InvariantCulture));
    }

    private static string DescribeSymbol(Symbol? symbol, string root)
    {
        if (symbol is null)
        {
            return "-";
        }

        string declarations = string.Join(
            ",",
            (symbol.Declarations() ?? []).Select(declaration => DescribeNode(declaration, root)));
        return string.Join(
            "|",
            AstApi.EscapeSymbolName(symbol.Name()),
            ((uint)symbol.Flags()).ToString(CultureInfo.InvariantCulture),
            declarations,
            DescribeNode(symbol.ValueDeclaration(), root));
    }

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

    private static async Task<List<OracleResponse>> RunGoOracleAsync(
        string repositoryRoot,
        string upstreamInternal,
        string upstreamRoot,
        string fixtureRoot,
        List<OracleRequest> requests)
    {
        string oracleMainSource = Path.Combine(repositoryRoot, "eng", "verify", "checkexports", "oracle", "main.go");
        string oracleHookSource = Path.Combine(repositoryRoot, "eng", "verify", "checkexports", "oracle_hook.go");
        string goSumPath = Path.Combine(upstreamRoot, "go.sum");
        if (!File.Exists(oracleMainSource) || !File.Exists(oracleHookSource) || !File.Exists(goSumPath))
        {
            throw new FileNotFoundException("Required Go oracle sources or upstream go.sum were not found.");
        }

        string goDirectory = Path.Combine(fixtureRoot, "oracle-go");
        string overlayDirectory = Path.Combine(fixtureRoot, "oracle-overlay");
        Directory.CreateDirectory(goDirectory);
        Directory.CreateDirectory(overlayDirectory);
        File.Copy(oracleMainSource, Path.Combine(goDirectory, "main.go"));
        File.Copy(goSumPath, Path.Combine(goDirectory, "go.sum"));
        string backingHook = Path.Combine(overlayDirectory, "oracle_hook.go");
        File.Copy(oracleHookSource, backingHook);

        string goModule =
            "module github.com/microsoft/TypeScript/tsc/checkexportsoracle\n\n" +
            "go 1.27\n\n" +
            "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
            "replace github.com/microsoft/TypeScript/tsc => " +
            upstreamRoot.Replace('\\', '/') + "\n";
        await File.WriteAllTextAsync(
            Path.Combine(goDirectory, "go.mod"),
            goModule,
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        string virtualHook = Path.Combine(upstreamInternal, "checker", "zz_tscs_checkexports_oracle.go")
            .Replace('\\', '/');
        string overlayJson = JsonSerializer.Serialize(
            new Dictionary<string, object>
            {
                ["Replace"] = new Dictionary<string, string>
                {
                    [virtualHook] = backingHook.Replace('\\', '/'),
                },
            },
            JsonOptions);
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
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(180));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("The Go export oracle process exceeded 180 seconds.");
        }

        string stdout = await stdoutTask;
        string stderr = await stderrTask;
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                "The Go export oracle exited with code " +
                process.ExitCode.ToString(CultureInfo.InvariantCulture) + ": " + stderr);
        }

        return stdout;
    }

    private static void CompareSnapshots(
        IReadOnlyList<OracleResponse> csharpSnapshots,
        IReadOnlyList<OracleResponse> goSnapshots)
    {
        if (csharpSnapshots.Count != goSnapshots.Count)
        {
            throw new InvalidDataException("The C# and Go snapshot counts differ.");
        }

        for (int snapshotIndex = 0; snapshotIndex < csharpSnapshots.Count; snapshotIndex++)
        {
            OracleResponse actual = csharpSnapshots[snapshotIndex];
            OracleResponse expected = goSnapshots[snapshotIndex];
            if (!string.Equals(actual.Id, expected.Id, StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    $"Snapshot ID mismatch: C# '{actual.Id}', Go '{expected.Id}'.");
            }

            if (expected.Error.Length != 0)
            {
                throw new InvalidDataException($"Go oracle error in case '{expected.Id}': {expected.Error}");
            }

            int count = Math.Max(actual.Lines.Length, expected.Lines.Length);
            for (int index = 0; index < count; index++)
            {
                string? actualLine = index < actual.Lines.Length ? actual.Lines[index] : null;
                string? expectedLine = index < expected.Lines.Length ? expected.Lines[index] : null;
                if (!string.Equals(expectedLine, actualLine, StringComparison.Ordinal))
                {
                    throw new InvalidDataException(
                        $"Go export mismatch in case '{expected.Id}' at line " +
                        $"{(index + 1).ToString(CultureInfo.InvariantCulture)}.\n" +
                        $"Go: {expectedLine ?? "<missing>"}\nC#: {actualLine ?? "<missing>"}\n" +
                        "Go snapshot:\n" + string.Join("\n", expected.Lines) + "\n" +
                        "C# snapshot:\n" + string.Join("\n", actual.Lines));
                }
            }
        }
    }

    private static void VerifyDiagnosticCoverage(Dictionary<string, CaseRun> runs)
    {
        ExpectCodes(runs["reexport-chain"], 2305, 2307, 2661);
        ExpectCodes(runs["assignments-conflicts"], 2304, 2309, 2323);
        ExpectCodes(runs["grammar-contexts"], 1063, 1194, 1233, 1258, 1319, 2207, 2439);
        ExpectCodes(runs["isolated-esnext"], 1205);
        ExpectCodes(runs["verbatim-commonjs"], 1205, 1286, 1295);
        ExpectCodes(runs["import-attributes"], 1454, 2318, 2858);
        ExpectCodes(runs["export-equals-and-stars"], 2308, 2309, 2498);
        ExpectCodes(runs["erasable-syntax"], 1294);
        ExpectCodes(runs["commonjs-attributes"], 2823);
        ExpectCodes(runs["verbatim-assignments"], 1203, 1282, 1283, 1284, 1285);
    }

    private static void ExpectCodes(CaseRun run, params int[] expectedCodes)
    {
        HashSet<int> codes = run.Checker.Diagnostics.GetDiagnostics()
            .Select(static diagnostic => diagnostic.Code())
            .ToHashSet();
        foreach (int code in expectedCodes)
        {
            if (!codes.Contains(code))
            {
                throw new InvalidDataException(
                    $"Case '{run.Case.Id}' did not produce expected diagnostic TS{code}.");
            }
        }
    }

    private static void VerifySymbolAndLinkState(Dictionary<string, CaseRun> runs)
    {
        CaseRun chain = runs["reexport-chain"];
        Node bridgeRenamed = FindExportSpecifier(chain, "bridge.ts", "renamed");
        Node mainFinal = FindExportSpecifier(chain, "main.ts", "finalName");
        Node valuesAlpha = FindDeclaration(chain, "values.ts", Kind.VariableDeclaration, "alpha");
        Symbol bridgeSymbol = BinderApi.GetSymbol(bridgeRenamed)
            ?? throw new InvalidDataException("bridge renamed export has no symbol.");
        Symbol mainSymbol = BinderApi.GetSymbol(mainFinal)
            ?? throw new InvalidDataException("main finalName export has no symbol.");
        Symbol alphaSymbol = BinderApi.GetSymbol(valuesAlpha)
            ?? throw new InvalidDataException("values alpha declaration has no symbol.");
        if (!ReferenceEquals(chain.Checker.GetAliasedSymbol(bridgeSymbol), alphaSymbol) ||
            !ReferenceEquals(chain.Checker.GetAliasedSymbol(mainSymbol), alphaSymbol))
        {
            throw new InvalidDataException("Re-export chain did not preserve target symbol identity.");
        }

        Node imported = FindDeclaration(chain, "import-reexport.ts", Kind.ImportSpecifier, "importedAlpha");
        Node exported = FindExportSpecifier(chain, "import-reexport.ts", "localAlias");
        Symbol importedSymbol = BinderApi.GetSymbol(imported)
            ?? throw new InvalidDataException("Imported alias has no symbol.");
        Symbol exportedSymbol = BinderApi.GetSymbol(exported)
            ?? throw new InvalidDataException("Local re-export alias has no symbol.");
        if (!chain.Checker.AliasSymbolLinks.Get(importedSymbol).Referenced ||
            !chain.Checker.AliasSymbolLinks.Get(exportedSymbol).Referenced)
        {
            throw new InvalidDataException("Export alias reference links were not populated.");
        }

        SourceFile valuesFile = GetSourceFile(chain, "values.ts");
        if (!chain.Checker.ModuleSymbolLinks.Get(valuesFile.Symbol!).ExportsChecked)
        {
            throw new InvalidDataException("checkExternalModuleExports did not set ExportsChecked.");
        }

        CaseRun attributes = runs["import-attributes"];
        SourceFile validFile = GetSourceFile(attributes, "valid.ts");
        Node importAttributes = FindFirstNode(validFile, Kind.ImportAttributes)
            ?? throw new InvalidDataException("valid import-attributes fixture has no ImportAttributes node.");
        CheckerType? attributeType = attributes.Checker.TypeNodeLinks.TryGet(importAttributes)?.ResolvedType;
        if (attributeType is null ||
            (attributeType.ObjectFlags() & (ObjectFlags.ObjectLiteral | ObjectFlags.NonInferrableType)) !=
            (ObjectFlags.ObjectLiteral | ObjectFlags.NonInferrableType))
        {
            throw new InvalidDataException("ImportAttributes type links did not cache the object-literal type.");
        }

        CaseRun assignments = runs["assignments-conflicts"];
        Symbol defaultMissingTarget = AssertMissingExportAssignmentTarget(
            assignments,
            "default-missing.ts",
            "default-missing");
        Symbol equalsMissingTarget = AssertMissingExportAssignmentTarget(
            assignments,
            "equals-missing.ts",
            "equals-missing");
        if (!ReferenceEquals(defaultMissingTarget, equalsMissingTarget))
        {
            throw new InvalidDataException(
                "Missing export assignment targets did not share the checker's unknown symbol.");
        }
    }

    private static Symbol AssertMissingExportAssignmentTarget(
        CaseRun run,
        string fileName,
        string label)
    {
        Node assignment = FindFirstNode(GetSourceFile(run, fileName), Kind.ExportAssignment)
            ?? throw new InvalidDataException($"{label} fixture has no export assignment.");
        Symbol symbol = BinderApi.GetSymbol(assignment)
            ?? throw new InvalidDataException($"{label} export assignment has no bound symbol.");
        Symbol? target = run.Checker.AliasSymbolLinks.Get(symbol).AliasTarget;
        if (target is null ||
            target.Name() != "unknown" ||
            (target.Flags() & SymbolFlags.Property) == 0 ||
            !ReferenceEquals(run.Checker.GetImmediateAliasedSymbol(symbol), target))
        {
            throw new InvalidDataException(
                $"{label} export assignment did not resolve through expression checking to the unknown symbol.");
        }

        return target;
    }

    private static int VerifyExplicitBoundaries(string fixtureRoot)
    {
        int verified = 0;
        string importHelpersRoot = Path.Combine(fixtureRoot, "boundary-import-helpers");
        CreateFixture(
            importHelpersRoot,
            """
            {"compilerOptions":{"target":"es2022","module":"commonjs","moduleResolution":"bundler","strict":true,"noImplicitAny":false,"noLib":true,"noEmit":true,"importHelpers":true},"files":["types.ts","main.ts"]}
            """,
            NewFiles(
                ("types.ts", "export const value = 1;\n"),
                ("main.ts", "export * from \"./types\";\n")));
        ExpectBoundary(
            importHelpersRoot,
            "main.ts",
            "types.ts",
            "checkExternalEmitHelpers");
        verified++;

        string node16Root = Path.Combine(fixtureRoot, "boundary-node16");
        CreateFixture(
            node16Root,
            """
            {"compilerOptions":{"target":"es2022","module":"node16","moduleResolution":"node16","strict":true,"noImplicitAny":false,"noLib":true,"noEmit":true},"files":["types.ts","main.ts"]}
            """,
            NewFiles(
                ("types.ts", "export const value = 1;\n"),
                ("main.ts", "export * from \"./types\";\n")));
        ExpectBoundary(
            node16Root,
            "main.ts",
            "types.ts",
            "Package-json-sensitive implied node format metadata");
        verified++;
        return verified;
    }

    private static void ExpectBoundary(
        string root,
        string importingFile,
        string targetFile,
        string expectedMessage)
    {
        _ = targetFile;
        RootedDirectoryPath rootDirectory = TsPathHelpers.RootedDirectoryPathFromAbsolute(root);
        ProgramGraph graph = ProgramGraphLoader.LoadFromConfigFile(
            rootDirectory.ResolveFile("tsconfig.json"),
            OsVfs.FS());
        var program = new CheckerProgram(graph);
        CheckerApi checker = program.GetTypeChecker();
        SourceFile file = program.GetSourceFile(rootDirectory.ResolveFile(importingFile))
            ?? throw new InvalidDataException("Boundary source file was not loaded: " + importingFile);
        Node declaration = FindFirstNode(file, Kind.ExportDeclaration)
            ?? throw new InvalidDataException("Boundary fixture has no export declaration.");
        try
        {
            checker.CheckExportDeclaration(declaration);
        }
        catch (NotSupportedException exception) when (
            exception.Message.Contains(expectedMessage, StringComparison.Ordinal))
        {
            return;
        }

        throw new InvalidDataException(
            $"Boundary did not throw NotSupportedException containing '{expectedMessage}'.");
    }

    private static Node FindExportSpecifier(CaseRun run, string file, string name)
    {
        Node? found = null;
        bool Visit(Node node)
        {
            if (node.Kind == Kind.ExportSpecifier &&
                NodeAccessors.Name(node) is { } nodeName &&
                NodeAccessors.Text(nodeName) == name)
            {
                found = node;
                return true;
            }

            return node.ForEachChild(Visit);
        }

        _ = Visit(GetSourceFile(run, file));
        return found ?? throw new InvalidDataException(
            $"ExportSpecifier '{name}' was not found in {file}.");
    }

    private static Node FindDeclaration(CaseRun run, string file, Kind kind, string name)
    {
        SourceFile sourceFile = GetSourceFile(run, file);
        Node? found = null;
        bool Visit(Node node)
        {
            if (node.Kind == kind &&
                NodeAccessors.Name(node) is { } nodeName &&
                NodeAccessors.Text(nodeName) == name)
            {
                found = node;
                return true;
            }

            return node.ForEachChild(Visit);
        }

        _ = Visit(sourceFile);
        return found ?? throw new InvalidDataException(
            $"Declaration '{name}' ({kind}) was not found in {file}.");
    }

    private static Node? FindFirstNode(Node root, Kind kind)
    {
        Node? found = null;
        bool Visit(Node node)
        {
            if (node.Kind == kind)
            {
                found = node;
                return true;
            }

            return node.ForEachChild(Visit);
        }

        _ = Visit(root);
        return found;
    }

    private static SourceFile GetSourceFile(CaseRun run, string relativePath)
    {
        RootedDirectoryPath rootDirectory = TsPathHelpers.RootedDirectoryPathFromAbsolute(run.Root);
        return run.Program.GetSourceFile(rootDirectory.ResolveFile(relativePath))
            ?? throw new InvalidDataException("Source file was not loaded: " + relativePath);
    }

    private static string FindRepositoryRoot()
    {
        foreach (string start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            for (DirectoryInfo? directory = new(start); directory is not null; directory = directory.Parent)
            {
                if (File.Exists(Path.Combine(directory.FullName, "TypeScriptCS.slnx")) &&
                    Directory.Exists(Path.Combine(directory.FullName, "eng", "verify", "checkexports")))
                {
                    return directory.FullName;
                }
            }
        }

        throw new DirectoryNotFoundException("Could not locate the repository root.");
    }

    private static string ResolveUpstreamInternal(string[] args, string repositoryRoot)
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
                    $"Unknown or incomplete argument '{args[index]}'. Usage: CheckExportsVerifier [--upstream <tsc/internal>]");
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
