// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Real C# ProgramGraph probe for the locked Vue and Hono project corpora.
// English documentation is part of the TypeScriptCS port.

using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Compiler.Graph;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Module;
using TypeScriptCS.TsPath;
using TypeScriptCS.Vfs.OsVfs;
using TsPathUtil = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.GraphCorpusProbe;

internal sealed record ProbeRequest(string Label, string Root, string Config);

internal sealed record DiagnosticRecord(
    int Code,
    int Pos,
    int End,
    int Category,
    string Source,
    string MessageKey,
    string Message);

internal sealed record FileRecord(
    string FileName,
    string PathKey,
    int ScriptKind,
    bool IsDeclaration,
    bool IsLib,
    DiagnosticRecord[] Diagnostics,
    DiagnosticRecord[] JsDiagnostics,
    DiagnosticRecord[] JsdocDiagnostics);

internal sealed record ModuleResolutionRecord(
    string File,
    string Name,
    int Mode,
    string ResolvedFile,
    string ResolvedPath,
    string Extension,
    bool External,
    string PackageId);

internal sealed record TypeResolutionRecord(
    string File,
    string Name,
    int Mode,
    string ResolvedFile,
    string ResolvedPath,
    string OriginalPath,
    string PackageId,
    bool External,
    bool Primary);

internal sealed record Snapshot(
    string Label,
    bool Ok,
    string ErrorKind,
    string Error,
    DiagnosticRecord[] ConfigDiagnostics,
    int FileCount,
    FileRecord[] Files,
    ModuleResolutionRecord[] ModuleResolutions,
    TypeResolutionRecord[] TypeResolutions);

internal static class Program
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false,
    };

    private static int Main(string[] args)
    {
        ProbeRequest? request = ParseArguments(args);
        if (request is null)
        {
            return 2;
        }

        Snapshot snapshot;
        try
        {
            snapshot = Run(request);
        }
        catch (NotSupportedException exception)
        {
            snapshot = Failure(request.Label, "csharp_not_supported", exception.Message);
        }
        catch (Exception exception)
        {
            snapshot = Failure(
                request.Label,
                "csharp_exception",
                exception.GetType().Name + ": " + exception.Message);
        }

        Console.Out.WriteLine(JsonSerializer.Serialize(snapshot, JsonOptions));
        return 0;
    }

    private static ProbeRequest? ParseArguments(string[] args)
    {
        string label = string.Empty;
        string root = string.Empty;
        string config = "tsconfig.json";
        for (int index = 0; index < args.Length; index++)
        {
            switch (args[index])
            {
                case "--label" when index + 1 < args.Length:
                    label = args[++index];
                    break;
                case "--root" when index + 1 < args.Length:
                    root = args[++index];
                    break;
                case "--config" when index + 1 < args.Length:
                    config = args[++index];
                    break;
                default:
                    Console.Error.WriteLine(
                        "Usage: GraphCorpusProbe --label <label> --root <project-root> " +
                        "[--config <relative-config>]");
                    return null;
            }
        }

        if (label.Length == 0 || root.Length == 0 || config.Length == 0)
        {
            Console.Error.WriteLine("GraphCorpusProbe requires non-empty --label, --root, and --config.");
            return null;
        }

        return new ProbeRequest(label, root, config);
    }

    private static Snapshot Run(ProbeRequest request)
    {
        RootedDirectoryPath rootDirectory =
            TsPathUtil.RootedDirectoryPathFromAbsolute(request.Root);
        RootedFilePath configFileName = rootDirectory.ResolveFile(request.Config);
        ProgramGraph graph = ProgramGraphLoader.LoadFromConfigFile(configFileName, OsVfs.FS());

        var files = new FileRecord[graph.Files.Length];
        for (int index = 0; index < graph.Files.Length; index++)
        {
            ProgramGraphNode node = graph.Files[index];
            SourceFile source = node.SourceFile;
            files[index] = new FileRecord(
                Normalize(node.FileName.AsString(), request.Root),
                Normalize(node.PathKey.AsString(), request.Root),
                (int)source.ScriptKind,
                source.IsDeclarationFile,
                node.IsLibFile,
                ToDiagnostics(source.Diagnostics(), request.Root),
                ToDiagnostics(source.JSDiagnostics(), request.Root),
                ToDiagnostics(source.JSDocDiagnostics(), request.Root));
        }

        ModuleResolutionRecord[] moduleResolutions = CollectModuleResolutions(graph, request.Root);
        TypeResolutionRecord[] typeResolutions = CollectTypeResolutions(graph, request.Root);
        return new Snapshot(
            request.Label,
            true,
            string.Empty,
            string.Empty,
            ToDiagnostics(graph.ConfigFileParsingDiagnostics, request.Root),
            files.Length,
            files,
            moduleResolutions,
            typeResolutions);
    }

    private static ModuleResolutionRecord[] CollectModuleResolutions(
        ProgramGraph graph,
        string root)
    {
        var result = new List<ModuleResolutionRecord>();
        foreach (KeyValuePair<PathKey, ModeAwareCache<ResolvedModule>> containing in
                 graph.ResolvedModules.OrderBy(static entry => entry.Key.Value, StringComparer.Ordinal))
        {
            foreach (KeyValuePair<ModeAwareCacheKey, ResolvedModule> entry in containing.Value
                         .OrderBy(static item => item.Key.Name, StringComparer.Ordinal)
                         .ThenBy(static item => (int)item.Key.Mode))
            {
                ResolvedModule resolved = entry.Value;
                bool isResolved = resolved.IsResolved();
                result.Add(new ModuleResolutionRecord(
                    Normalize(containing.Key.AsString(), root),
                    entry.Key.Name,
                    (int)entry.Key.Mode,
                    isResolved ? Normalize(resolved.ResolvedFileName.AsString(), root) : string.Empty,
                    isResolved ? Normalize(resolved.ResolvedPath.AsString(), root) : string.Empty,
                    isResolved ? resolved.Extension : string.Empty,
                    isResolved && resolved.IsExternalLibraryImport,
                    resolved.PackageId.ToString()));
            }
        }

        return result.ToArray();
    }

    private static TypeResolutionRecord[] CollectTypeResolutions(
        ProgramGraph graph,
        string root)
    {
        var result = new List<TypeResolutionRecord>();
        foreach (KeyValuePair<PathKey, ModeAwareCache<ResolvedTypeReferenceDirective>> containing in
                 graph.TypeResolutions.OrderBy(static entry => entry.Key.Value, StringComparer.Ordinal))
        {
            foreach (KeyValuePair<ModeAwareCacheKey, ResolvedTypeReferenceDirective> entry in containing.Value
                         .OrderBy(static item => item.Key.Name, StringComparer.Ordinal)
                         .ThenBy(static item => (int)item.Key.Mode))
            {
                ResolvedTypeReferenceDirective resolved = entry.Value;
                bool isResolved = resolved.IsResolved();
                result.Add(new TypeResolutionRecord(
                    Normalize(containing.Key.AsString(), root),
                    entry.Key.Name,
                    (int)entry.Key.Mode,
                    isResolved ? Normalize(resolved.ResolvedFileName.AsString(), root) : string.Empty,
                    isResolved ? Normalize(resolved.ResolvedPath.AsString(), root) : string.Empty,
                    isResolved ? Normalize(resolved.OriginalPath.AsString(), root) : string.Empty,
                    resolved.PackageId.ToString(),
                    isResolved && resolved.IsExternalLibraryImport,
                    isResolved && resolved.Primary));
            }
        }

        return result.ToArray();
    }

    private static DiagnosticRecord[] ToDiagnostics(
        Diagnostic[]? diagnostics,
        string root)
    {
        if (diagnostics is null || diagnostics.Length == 0)
        {
            return Array.Empty<DiagnosticRecord>();
        }

        var result = new List<DiagnosticRecord>(diagnostics.Length);
        foreach (Diagnostic diagnostic in diagnostics)
        {
            if (diagnostic is null)
            {
                continue;
            }

            result.Add(new DiagnosticRecord(
                diagnostic.Code(),
                diagnostic.Pos(),
                diagnostic.End(),
                (int)diagnostic.Category(),
                Normalize(diagnostic.Source(), root),
                diagnostic.MessageKey().Value,
                Normalize(diagnostic.Localize(null), root)));
        }

        return result.ToArray();
    }

    private static Snapshot Failure(string label, string errorKind, string error)
    {
        return new Snapshot(
            label,
            false,
            errorKind,
            error,
            Array.Empty<DiagnosticRecord>(),
            0,
            Array.Empty<FileRecord>(),
            Array.Empty<ModuleResolutionRecord>(),
            Array.Empty<TypeResolutionRecord>());
    }

    private static string Normalize(string value, string root)
    {
        value = value.Replace('\\', '/');
        string normalizedRoot = root.Replace('\\', '/').TrimEnd('/');
        if (normalizedRoot.Length == 0)
        {
            return value;
        }

        int index;
        while ((index = value.IndexOf(normalizedRoot, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            value = value[..index] + "<ROOT>" + value[(index + normalizedRoot.Length)..];
        }

        return value;
    }
}
