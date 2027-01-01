// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/compiler/program.go and checkerpool.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: adapts the upstream Program binding and cached Checker
// acquisition contract to the existing ProgramGraph and Binder slices.

using System.Diagnostics.CodeAnalysis;
using TypeScriptCS.Ast;
using TypeScriptCS.Compiler.Graph;
using TypeScriptCS.Core;
using TypeScriptCS.SpanMap;
using TypeScriptCS.TsOptions.Projects;
using TypeScriptCS.TsPath;
using AstApi = TypeScriptCS.Ast.Ast;
using BinderApi = TypeScriptCS.Binder.Binder;

namespace TypeScriptCS.Checker;

/// <summary>
/// Binds the loaded ProgramGraph into a minimal single-threaded compiler Program.
/// Source loading, path identity, and module resolution remain owned by ProgramGraph.
/// </summary>
internal sealed class Program
{
    private readonly ProgramGraph _graph;
    private readonly CompilerOptions _options;
    private readonly SourceFile[] _sourceFiles;
    private readonly Dictionary<PathKey, SourceFile> _filesByPath;
    private readonly object _checkerLock = new();
    private Checker? _typeChecker;

    /// <summary>Creates a Program view over an already completed ProgramGraph.</summary>
    internal Program(ProgramGraph graph)
    {
        ArgumentNullException.ThrowIfNull(graph);
        _graph = graph;
        _options = graph.CommandLine.CompilerOptions();
        _sourceFiles = graph.SourceFiles;
        _filesByPath = new Dictionary<PathKey, SourceFile>(graph.FilesByPath.Count);
        foreach ((PathKey path, ProgramGraphNode node) in graph.FilesByPath)
        {
            _filesByPath[path] = node.SourceFile;
        }
    }

    /// <summary>Gets the completed source-loading graph that backs this Program.</summary>
    internal ProgramGraph Graph => _graph;

    /// <summary>Gets the parsed project command line used to load the graph.</summary>
    internal ParsedProjectCommandLine CommandLine => _graph.CommandLine;

    /// <summary>Gets the path canonicalization policy used by this Program.</summary>
    internal CaseSensitivity CaseSensitivity => _graph.CaseSensitivity;

    /// <summary>Gets the maps from canonical and redirect path keys to their production source files.</summary>
    internal IReadOnlyDictionary<PathKey, SourceFile> FilesByPath => _filesByPath;

    /// <summary>Returns the project base directory.</summary>
    internal RootedDirectoryPath BaseDirectory() => _graph.CommandLine.BaseDirectory;

    /// <summary>Returns the current directory used by the checker host contract.</summary>
    internal RootedDirectoryPath GetCurrentDirectory() => BaseDirectory();

    /// <summary>Returns the compiler options owned by the parsed command line.</summary>
    internal CompilerOptions Options() => _options;

    /// <summary>Returns the production source files in upstream processed-file order.</summary>
    internal SourceFile[] SourceFiles() => _sourceFiles;

    /// <summary>Returns the production source files in upstream processed-file order.</summary>
    internal SourceFile[] GetSourceFiles() => _sourceFiles;

    /// <summary>Returns the canonical path key for a rooted file name.</summary>
    internal PathKey PathKeyForFileName(RootedFilePath fileName) =>
        _graph.CaseSensitivity.PathKey(new RootedPath(fileName.AsString()));

    /// <summary>Returns the loaded source file for a canonical or redirect path key, or null.</summary>
    internal SourceFile? GetSourceFileByPath(PathKey path) =>
        _filesByPath.TryGetValue(path, out SourceFile? sourceFile) ? sourceFile : null;

    /// <summary>Returns the loaded source file for a rooted name, or null.</summary>
    internal SourceFile? GetSourceFile(RootedFilePath fileName) =>
        GetSourceFileByPath(PathKeyForFileName(fileName));

    /// <summary>Binds every unbound source file in upstream file order.</summary>
    internal void BindSourceFiles()
    {
        for (int index = 0; index < _sourceFiles.Length; index++)
        {
            SourceFile file = _sourceFiles[index];
            if (!file.IsBound())
            {
                BinderApi.BindSourceFile(file);
            }
        }
    }

    /// <summary>Binds one source file once through the shared Binder entry point.</summary>
    internal void BindSourceFile(SourceFile sourceFile)
    {
        ArgumentNullException.ThrowIfNull(sourceFile);
        BinderApi.BindSourceFile(sourceFile);
    }

    /// <summary>
    /// Binds the requested file or every file and returns the sorted, deduplicated binder diagnostics.
    /// </summary>
    internal Diagnostic[] GetBindDiagnostics(SourceFile? sourceFile = null)
    {
        if (sourceFile is not null)
        {
            BinderApi.BindSourceFile(sourceFile);
            return sourceFile.BindDiagnostics() is { } diagnostics
                ? FilterAndSortDiagnostics(diagnostics)
                : [];
        }

        BindSourceFiles();
        var allDiagnostics = new List<Diagnostic>();
        for (int index = 0; index < _sourceFiles.Length; index++)
        {
            Diagnostic[]? diagnostics = _sourceFiles[index].BindDiagnostics();
            if (diagnostics is not null)
            {
                allDiagnostics.AddRange(diagnostics);
            }
        }

        return FilterAndSortDiagnostics(allDiagnostics);
    }

    /// <summary>
    /// Returns the cached checker for this Program. The single checker is created once,
    /// matching the first checker returned by the upstream single-threaded checker pool.
    /// </summary>
    internal Checker GetTypeChecker()
    {
        lock (_checkerLock)
        {
            _typeChecker ??= Checker.NewChecker(this);
            return _typeChecker;
        }
    }

    private static Diagnostic[] FilterAndSortDiagnostics(IEnumerable<Diagnostic> diagnostics)
    {
        var filtered = new List<Diagnostic>();
        foreach (Diagnostic diagnostic in diagnostics)
        {
            SourceFile? file = diagnostic.File();
            if (!diagnostic.ReportsUnnecessary() ||
                file is null ||
                file.SpanMap() is null ||
                diagnostic.Source().Length != 0)
            {
                filtered.Add(diagnostic);
                continue;
            }

            (_, Fidelity fidelity) = file.SpanMap()!.VirtualToOriginalSpan(diagnostic.Loc());
            if (fidelity != Fidelity.None)
            {
                filtered.Add(diagnostic);
            }
        }

        return SortAndDeduplicateDiagnostics(filtered.ToArray());
    }

    private static Diagnostic[] SortAndDeduplicateDiagnostics(Diagnostic[] diagnostics)
    {
        Diagnostic[] sorted = (Diagnostic[])diagnostics.Clone();
        Array.Sort(sorted, AstApi.CompareDiagnostics);
        return CompactAndMergeRelatedInfos(sorted);
    }

    private static Diagnostic[] CompactAndMergeRelatedInfos(Diagnostic[] diagnostics)
    {
        if (diagnostics.Length < 2)
        {
            return diagnostics;
        }

        int read = 0;
        int write = 0;
        while (read < diagnostics.Length)
        {
            Diagnostic diagnostic = diagnostics[read];
            int count = 1;
            while (read + count < diagnostics.Length &&
                   AstApi.EqualDiagnosticsNoRelatedInfo(diagnostic, diagnostics[read + count]))
            {
                count++;
            }

            if (count > 1)
            {
                var relatedInfos = new List<Diagnostic>();
                bool hasRelatedInfo = false;
                for (int index = 0; index < count; index++)
                {
                    Diagnostic[]? related = diagnostics[read + index].RelatedInformation();
                    if (related is { Length: > 0 })
                    {
                        hasRelatedInfo = true;
                        relatedInfos.AddRange(related);
                    }
                }

                if (hasRelatedInfo)
                {
                    Diagnostic[] relatedArray = relatedInfos.ToArray();
                    Array.Sort(relatedArray, AstApi.CompareDiagnostics);
                    var compacted = new List<Diagnostic>(relatedArray.Length);
                    for (int index = 0; index < relatedArray.Length; index++)
                    {
                        if (compacted.Count == 0 ||
                            !AstApi.EqualDiagnostics(compacted[^1], relatedArray[index]))
                        {
                            compacted.Add(relatedArray[index]);
                        }
                    }

                    diagnostic = diagnostic.Clone().SetRelatedInfo(compacted.ToArray());
                }
            }

            diagnostics[write++] = diagnostic;
            read += count;
        }

        if (write < diagnostics.Length)
        {
            Array.Clear(diagnostics, write, diagnostics.Length - write);
        }

        return diagnostics[..write];
    }
}
