// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/execute/tsc.go,
// .reference/TypeScript/tsc/internal/execute/tsc/emit.go,
// .reference/TypeScript/tsc/internal/compiler/program.go, and
// .reference/TypeScript/tsc/internal/diagnosticwriter/diagnosticwriter.go.
// Apache-2.0 modifications: public source-loading entry point and diagnostic
// snapshot conversion over the production ProgramGraph and OS file system.

using TypeScriptCS.Ast;
using TypeScriptCS.Compiler.Graph;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.TsPath;
using TypeScriptCS.Vfs;
using TypeScriptCS.Vfs.OsVfs;
using AstApi = TypeScriptCS.Ast.Ast;
using TsPathApi = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.Public.Projects;

/// <summary>
/// Lists the source files selected by one tsconfig project through the real
/// source-loading ProgramGraph. This stage parses sources and resolves their
/// references; it does not bind, type-check, or emit a compiling program.
/// </summary>
public static class ProjectFileLister
{
    /// <summary>
    /// Loads <paramref name="projectPath"/> with the host OS file system and
    /// returns the graph file order plus configuration, syntax, and graph diagnostics.
    /// </summary>
    /// <param name="projectPath">A tsconfig file or a directory containing tsconfig.json.</param>
    /// <param name="currentDirectory">The directory used to resolve a relative project path; the process directory when null.</param>
    public static ProjectFilesResult ListFiles(string projectPath, string? currentDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(projectPath);
        if (projectPath.Length == 0)
        {
            throw new ArgumentException("Project path must not be empty.", nameof(projectPath));
        }

        RootedDirectoryPath cwd = ResolveCurrentDirectory(currentDirectory);
        FS fs = OsVfs.FS();
        RootedPath rootedProject = TsPathApi.ToRootedPath(projectPath, cwd);
        RootedDirectoryPath projectDirectory = TsPathApi.RootedDirectoryPathFromPath(rootedProject);
        RootedFilePath configFileName;

        if (fs.DirectoryExists(projectDirectory))
        {
            configFileName = projectDirectory.ResolveFile("tsconfig.json");
            if (!fs.FileExists(configFileName))
            {
                return ResultWithDiagnostic(
                    ProjectFilesStatus.ConfigurationNotFound,
                    AstApi.NewCompilerDiagnostic(
                        DiagnosticMessages.CannotFindATsconfigJsonFileAtTheCurrentDirectoryColon0,
                        configFileName.AsString()));
            }
        }
        else
        {
            configFileName = TsPathApi.RootedFilePathFromPath(rootedProject);
            if (!fs.FileExists(configFileName))
            {
                return ResultWithDiagnostic(
                    ProjectFilesStatus.ConfigurationNotFound,
                    AstApi.NewCompilerDiagnostic(
                        DiagnosticMessages.TheSpecifiedPathDoesNotExistColon0,
                        rootedProject.AsString()));
            }
        }

        return LoadConfiguration(configFileName, fs);
    }

    /// <summary>
    /// Searches <paramref name="currentDirectory"/> and each ancestor for the nearest
    /// tsconfig.json, mirroring the Go CLI when no project option is supplied.
    /// </summary>
    /// <param name="currentDirectory">The directory where the search starts; the process directory when null.</param>
    public static ProjectFilesResult ListFilesFromCurrentDirectory(string? currentDirectory = null)
    {
        RootedDirectoryPath cwd = ResolveCurrentDirectory(currentDirectory);
        FS fs = OsVfs.FS();
        RootedFilePath configFileName = FindConfigFile(cwd, fs, "tsconfig.json");
        if (configFileName.Value.Length == 0)
        {
            return ResultWithDiagnostics(
                ProjectFilesStatus.ConfigurationSearchFailed,
                []);
        }

        return LoadConfiguration(configFileName, fs);
    }

    private static RootedDirectoryPath ResolveCurrentDirectory(string? currentDirectory)
    {
        string currentDirectoryText = currentDirectory ?? Directory.GetCurrentDirectory();
        return new RootedDirectoryPath(
            TsPathApi.GetNormalizedAbsolutePath(currentDirectoryText, default));
    }

    private static RootedFilePath FindConfigFile(
        RootedDirectoryPath searchPath,
        FS fs,
        string configName)
    {
        (RootedFilePath result, bool ok) = searchPath.ForEachAncestorDirectory(ancestor =>
        {
            RootedFilePath fullConfigName = ancestor.ResolveFile(configName);
            return (fullConfigName, fs.FileExists(fullConfigName));
        });
        return ok ? result : default;
    }

    private static ProjectFilesResult LoadConfiguration(RootedFilePath configFileName, FS fs)
    {
        (ProgramGraph? graph, Diagnostic[] readErrors) =
            ProgramGraphLoader.TryLoadFromConfigFile(configFileName, fs);
        if (graph is null)
        {
            return ResultWithDiagnostics(
                ProjectFilesStatus.ConfigurationUnreadable,
                SortAndDeduplicateDiagnostics(readErrors));
        }

        var diagnostics = new List<Diagnostic>();
        diagnostics.AddRange(graph.ConfigFileParsingDiagnostics);
        foreach (ProgramGraphNode node in graph.Files)
        {
            AddDiagnostics(diagnostics, node.SourceFile.Diagnostics());
            AddDiagnostics(diagnostics, node.SourceFile.JSDiagnostics());
        }

        foreach (Diagnostic diagnostic in graph.ProcessingDiagnostics)
        {
            diagnostics.Add(EnrichRootNotFoundDiagnostic(diagnostic, graph));
        }

        Diagnostic[] sortedDiagnostics = SortAndDeduplicateDiagnostics(diagnostics);
        var projectDiagnostics = new ProjectDiagnostic[sortedDiagnostics.Length];
        for (int index = 0; index < sortedDiagnostics.Length; index++)
        {
            projectDiagnostics[index] = SnapshotDiagnostic(sortedDiagnostics[index]);
        }

        var fileNames = new string[graph.Files.Length];
        for (int index = 0; index < graph.Files.Length; index++)
        {
            fileNames[index] = graph.Files[index].FileName.AsString();
        }

        return new ProjectFilesResult(
            ProjectFilesStatus.Loaded,
            Array.AsReadOnly(fileNames),
            Array.AsReadOnly(projectDiagnostics));
    }

    private static ProjectFilesResult ResultWithDiagnostic(
        ProjectFilesStatus status,
        Diagnostic diagnostic)
    {
        return ResultWithDiagnostics(status, [diagnostic]);
    }

    private static ProjectFilesResult ResultWithDiagnostics(
        ProjectFilesStatus status,
        Diagnostic[] diagnostics)
    {
        var snapshots = new ProjectDiagnostic[diagnostics.Length];
        for (int index = 0; index < diagnostics.Length; index++)
        {
            snapshots[index] = SnapshotDiagnostic(diagnostics[index]);
        }

        return new ProjectFilesResult(
            status,
            Array.Empty<string>(),
            Array.AsReadOnly(snapshots));
    }

    private static void AddDiagnostics(List<Diagnostic> target, Diagnostic[]? diagnostics)
    {
        if (diagnostics is { Length: > 0 })
        {
            target.AddRange(diagnostics);
        }
    }

    private static Diagnostic EnrichRootNotFoundDiagnostic(Diagnostic diagnostic, ProgramGraph graph)
    {
        if (diagnostic.Code() != DiagnosticMessages.File0NotFound.Code ||
            diagnostic.File() is not null ||
            diagnostic.MessageChain() is not null ||
            diagnostic.MessageArgs() is not { Length: 1 } args)
        {
            return diagnostic;
        }

        bool isMissingRoot = false;
        foreach (ProgramGraphEdge edge in graph.RootEdges)
        {
            if (!edge.IsResolved &&
                string.Equals(edge.Specifier, args[0], StringComparison.Ordinal))
            {
                isMissingRoot = true;
                break;
            }
        }

        if (!isMissingRoot)
        {
            return diagnostic;
        }

        Diagnostic reason = AstApi.NewCompilerDiagnostic(
            DiagnosticMessages.PartOfFilesListInTsconfigJson);
        Diagnostic explanation = AstApi.NewCompilerDiagnostic(
            DiagnosticMessages.TheFileIsInTheProgramBecauseColon);
        explanation.SetMessageChain([reason]);
        return diagnostic.Clone().SetMessageChain([explanation]);
    }

    private static Diagnostic[] SortAndDeduplicateDiagnostics(IReadOnlyList<Diagnostic> diagnostics)
    {
        if (diagnostics.Count == 0)
        {
            return [];
        }

        var sorted = new Diagnostic[diagnostics.Count];
        for (int index = 0; index < sorted.Length; index++)
        {
            sorted[index] = diagnostics[index];
        }

        Array.Sort(sorted, AstApi.CompareDiagnostics);
        var result = new List<Diagnostic>(sorted.Length);
        int start = 0;
        while (start < sorted.Length)
        {
            Diagnostic diagnostic = sorted[start];
            int end = start + 1;
            while (end < sorted.Length &&
                   AstApi.EqualDiagnosticsNoRelatedInfo(diagnostic, sorted[end]))
            {
                end++;
            }

            if (end - start > 1)
            {
                var related = new List<Diagnostic>();
                for (int index = start; index < end; index++)
                {
                    Diagnostic[]? relatedInformation = sorted[index].RelatedInformation();
                    if (relatedInformation is { Length: > 0 })
                    {
                        related.AddRange(relatedInformation);
                    }
                }

                if (related.Count > 0)
                {
                    Diagnostic[] uniqueRelated = SortAndDeduplicateDiagnostics(related);
                    diagnostic = diagnostic.Clone().SetRelatedInfo(uniqueRelated);
                }
            }

            result.Add(diagnostic);
            start = end;
        }

        return result.ToArray();
    }

    private static ProjectDiagnostic SnapshotDiagnostic(Diagnostic diagnostic)
    {
        SourceFile? file = diagnostic.File();
        int line = 0;
        int character = 0;
        if (file is not null)
        {
            ECMALineStarts lineStarts = file.ECMALineMap();
            (int lineIndex, _) = ECMALineStarts.PositionToLineAndByteOffset(
                diagnostic.Pos(),
                lineStarts);
            PositionMap positionMap = file.GetPositionMap();
            int position = positionMap.UTF8ToUTF16(diagnostic.Pos());
            int lineStart = positionMap.UTF8ToUTF16(lineStarts[lineIndex].Value);
            line = lineIndex;
            character = unchecked(position - lineStart);
        }

        return new ProjectDiagnostic(
            file?.FileName.AsString(),
            diagnostic.Pos(),
            diagnostic.End(),
            diagnostic.Code(),
            diagnostic.Category(),
            diagnostic.Source(),
            diagnostic.Localize(null),
            line,
            character,
            SnapshotMessageChain(diagnostic.MessageChain()));
    }

    private static IReadOnlyList<ProjectDiagnosticMessage> SnapshotMessageChain(
        Diagnostic[]? diagnostics)
    {
        if (diagnostics is not { Length: > 0 })
        {
            return Array.Empty<ProjectDiagnosticMessage>();
        }

        var result = new ProjectDiagnosticMessage[diagnostics.Length];
        for (int index = 0; index < diagnostics.Length; index++)
        {
            Diagnostic entry = diagnostics[index];
            result[index] = new ProjectDiagnosticMessage(
                entry.Localize(null),
                SnapshotMessageChain(entry.MessageChain()));
        }

        return Array.AsReadOnly(result);
    }
}
