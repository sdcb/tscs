// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Upstream sources: .reference/TypeScript/tsc/internal/compiler/fileloader.go,
// .reference/TypeScript/tsc/internal/compiler/filesparser.go,
// .reference/TypeScript/tsc/internal/compiler/fileInclude.go, and
// .reference/TypeScript/tsc/internal/compiler/program.go.
// English documentation is part of the TypeScriptCS port.

using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Module;
using TypeScriptCS.TsOptions.Projects;
using TypeScriptCS.TsPath;

namespace TypeScriptCS.Compiler.Graph;

/// <summary>Identifies the upstream include reason that produced a graph edge.</summary>
internal enum ProgramGraphEdgeKind : byte
{
    /// <summary>A static, dynamic, synthetic, or augmentation module reference.</summary>
    Import = 0,

    /// <summary>A triple-slash path reference.</summary>
    ReferenceFile = 1,

    /// <summary>A triple-slash type reference directive.</summary>
    TypeReferenceDirective = 2,

    /// <summary>A triple-slash library reference directive.</summary>
    LibReferenceDirective = 3,

    /// <summary>A root file selected from the parsed tsconfig.</summary>
    RootFile = 4,

    /// <summary>A default or explicitly configured default-library file.</summary>
    LibFile = 5,

    /// <summary>A file selected by an automatic or explicit type directive.</summary>
    AutomaticTypeDirectiveFile = 6,
}

/// <summary>Describes one resolved or unresolved source reference in the graph.</summary>
internal sealed class ProgramGraphEdge
{
    /// <summary>Gets the upstream include reason kind.</summary>
    internal required ProgramGraphEdgeKind Kind { get; init; }

    /// <summary>Gets the module specifier or reference text.</summary>
    internal required string Specifier { get; init; }

    /// <summary>Gets the reference index within its kind, or -1 for synthetic imports.</summary>
    internal int Index { get; init; }

    /// <summary>Gets the UTF-8 byte range of the module specifier or reference in its containing file.</summary>
    internal TextRange ReferenceRange { get; init; }

    /// <summary>Gets whether the import was synthesized by the loader.</summary>
    internal bool IsSynthetic { get; init; }

    /// <summary>Gets whether this edge identifies the default library rather than an explicit library.</summary>
    internal bool IsDefaultLib { get; init; }

    /// <summary>Gets the resolution mode passed to the module or type-reference resolver.</summary>
    internal ModuleKind ResolutionMode { get; init; }

    /// <summary>Gets the upstream module resolution result when this is an import edge.</summary>
    internal ResolvedModule? ResolvedModule { get; init; }

    /// <summary>Gets the upstream type-reference resolution result when this is a type directive edge.</summary>
    internal ResolvedTypeReferenceDirective? ResolvedTypeReferenceDirective { get; init; }

    /// <summary>Gets the resolved rooted file name, or the zero path when unresolved.</summary>
    internal RootedFilePath ResolvedFileName { get; init; }

    /// <summary>Gets the resolved canonical path key, or the zero key when unresolved.</summary>
    internal PathKey ResolvedPath { get; init; }

    /// <summary>
    /// Gets the final path key after a project-reference parse redirect, or the
    /// zero key when <see cref="ResolvedPath"/> is used.
    /// </summary>
    internal PathKey TargetPathKey { get; set; }

    /// <summary>Gets whether resolution produced a file name.</summary>
    internal bool IsResolved { get; init; }

    /// <summary>Gets whether the module name was declared as an ambient module in the containing file.</summary>
    internal bool IsAmbientModule { get; init; }

    /// <summary>Gets whether the containing file cannot reference itself through this edge.</summary>
    internal bool IsSelfReference { get; init; }

    /// <summary>Gets whether resolution succeeded but compiler options excluded the file from the program.</summary>
    internal bool ExcludedByOptions { get; init; }

    /// <summary>Gets whether the loader queued a task for this edge.</summary>
    internal bool AddedToProgram { get; init; }

    /// <summary>Gets whether this edge participates in a strongly connected dependency cycle.</summary>
    internal bool IsCycle { get; set; }

    /// <summary>Gets the node containing this reference, or null for a root edge.</summary>
    internal ProgramGraphNode? Source { get; set; }

    /// <summary>Gets the canonical target node when the loader queued and collected the referenced file.</summary>
    internal ProgramGraphNode? Target { get; set; }
}

/// <summary>Represents one deduplicated source file in the loaded program graph.</summary>
internal sealed class ProgramGraphNode
{
    /// <summary>Gets the rooted file name used to parse this node's source file.</summary>
    internal required RootedFilePath FileName { get; init; }

    /// <summary>Gets the canonical path key used for deduplication.</summary>
    internal required PathKey PathKey { get; init; }

    /// <summary>Gets the real parsed production source file.</summary>
    internal required SourceFile SourceFile { get; init; }

    /// <summary>Gets whether this node was loaded as a default-library file.</summary>
    internal required bool IsLibFile { get; init; }

    /// <summary>Gets whether this node is the compiler's default library.</summary>
    internal required bool IsDefaultLib { get; init; }

    /// <summary>Gets the explicit library index, or null for a default library or non-library file.</summary>
    internal required int? LibIndex { get; init; }

    /// <summary>Gets the node's zero-based position in the upstream processed file order.</summary>
    internal int ProgramIndex { get; set; }

    /// <summary>Gets the minimum traversal depth at which the loader reached this file.</summary>
    internal int LowestDepth { get; set; }

    /// <summary>Gets whether this file was found by searching node_modules.</summary>
    internal bool FoundSearchingNodeModules => LowestDepth > 0;

    /// <summary>Gets whether this node belongs to a dependency cycle.</summary>
    internal bool IsInCycle { get; set; }

    /// <summary>Gets the index of the containing cycle in <see cref="ProgramGraph.Cycles"/>, or -1.</summary>
    internal int CycleIndex { get; set; } = -1;

    /// <summary>Gets every resolved and unresolved reference originating at this file in upstream order.</summary>
    internal required ProgramGraphEdge[] Edges { get; init; }

    /// <summary>Gets references that resolved to another collected node.</summary>
    internal ProgramGraphEdge[] Dependencies { get; set; } = Array.Empty<ProgramGraphEdge>();
}

/// <summary>Describes one strongly connected component that contains a dependency cycle.</summary>
internal sealed class ProgramGraphCycle
{
    /// <summary>Gets the zero-based cycle index in program file order.</summary>
    internal required int Index { get; init; }

    /// <summary>Gets the cycle members in upstream processed file order.</summary>
    internal required ProgramGraphNode[] Nodes { get; init; }

    /// <summary>Gets the edges whose endpoints both belong to this cycle.</summary>
    internal required ProgramGraphEdge[] Edges { get; init; }
}

/// <summary>Controls program graph construction.</summary>
internal sealed class ProgramGraphOptions
{
    /// <summary>
    /// Gets the rooted bundled-resource directory. The zero value selects
    /// <see cref="TypeScriptCS.Core.Bundled.Bundled.LibPath"/>.
    /// </summary>
    internal RootedDirectoryPath DefaultLibraryPath { get; init; }

    /// <summary>Gets the optional typings cache directory passed to the resolver.</summary>
    internal RootedDirectoryPath TypingsLocation { get; init; }

    /// <summary>Gets the optional project name passed to the resolver.</summary>
    internal string ProjectName { get; init; } = string.Empty;

    /// <summary>Gets the token checked before each file load and subtree traversal.</summary>
    internal CancellationToken CancellationToken { get; init; }
}

/// <summary>
/// Stores the first completed compiler stage: parsed tsconfig inputs, resolved and
/// linked production source files, include edges, cycles, and dependency order.
/// Binding, checking, emit, and updateProgram belong to later stages.
/// </summary>
internal sealed class ProgramGraph
{
    private readonly Dictionary<PathKey, ProgramGraphNode> _filesByPath;
    private readonly Dictionary<PathKey, ModeAwareCache<ResolvedModule>> _resolvedModules;
    private readonly Dictionary<PathKey, ModeAwareCache<ResolvedTypeReferenceDirective>> _typeResolutions;

    internal ProgramGraph(
        ParsedProjectCommandLine commandLine,
        CaseSensitivity caseSensitivity,
        RootedDirectoryPath defaultLibraryPath,
        ProgramGraphNode[] files,
        ProgramGraphNode[] rootFiles,
        ProgramGraphNode[] libraryFiles,
        ProgramGraphEdge[] rootEdges,
        ProgramGraphEdge[] libraryRootEdges,
        ProgramGraphEdge[] automaticTypeDirectiveEdges,
        Dictionary<PathKey, ProgramGraphNode> filesByPath,
        Dictionary<PathKey, ModeAwareCache<ResolvedModule>> resolvedModules,
        Dictionary<PathKey, ModeAwareCache<ResolvedTypeReferenceDirective>> typeResolutions,
        HashSet<PathKey> missingFiles,
        Dictionary<PathKey, RootedFilePath[]> redirectTargets,
        KeyValuePair<RootedFilePath, RootedFilePath>[] duplicateFileSpellings,
        Diagnostic[] configFileParsingDiagnostics,
        Diagnostic[] processingDiagnostics,
        Exception? moduleResolutionError,
        ProgramGraphCycle[] cycles,
        ProgramGraphNode[] dependencyOrder,
        ProjectReferenceMapper? projectReferenceMapper,
        Diagnostic[] projectReferenceDiagnostics)
    {
        CommandLine = commandLine;
        CaseSensitivity = caseSensitivity;
        DefaultLibraryPath = defaultLibraryPath;
        Files = files;
        RootFiles = rootFiles;
        LibraryFiles = libraryFiles;
        RootEdges = rootEdges;
        LibraryRootEdges = libraryRootEdges;
        AutomaticTypeDirectiveEdges = automaticTypeDirectiveEdges;
        _filesByPath = filesByPath;
        _resolvedModules = resolvedModules;
        _typeResolutions = typeResolutions;
        MissingFiles = missingFiles;
        RedirectTargets = redirectTargets;
        DuplicateFileSpellings = duplicateFileSpellings;
        ConfigFileParsingDiagnostics = configFileParsingDiagnostics;
        ProcessingDiagnostics = processingDiagnostics;
        ModuleResolutionError = moduleResolutionError;
        Cycles = cycles;
        DependencyOrder = dependencyOrder;
        ProjectReferenceMapper = projectReferenceMapper;
        ProjectReferenceDiagnostics = projectReferenceDiagnostics;
        HasCycles = cycles.Length != 0;
    }

    /// <summary>Gets the parsed configuration that produced this graph.</summary>
    internal ParsedProjectCommandLine CommandLine { get; }

    /// <summary>Gets the filesystem path canonicalization policy used by the loader.</summary>
    internal CaseSensitivity CaseSensitivity { get; }

    /// <summary>Gets the directory from which default library files were loaded.</summary>
    internal RootedDirectoryPath DefaultLibraryPath { get; }

    /// <summary>
    /// Gets all loaded files in upstream processedFiles order: sorted library files
    /// first, then source files in postorder task traversal.
    /// </summary>
    internal ProgramGraphNode[] Files { get; }

    /// <summary>Gets the successfully loaded root files in tsconfig file order.</summary>
    internal ProgramGraphNode[] RootFiles { get; }

    /// <summary>Gets the loaded library nodes in upstream default-library priority order.</summary>
    internal ProgramGraphNode[] LibraryFiles { get; }

    /// <summary>Gets root include edges in tsconfig file order, including unresolved roots.</summary>
    internal ProgramGraphEdge[] RootEdges { get; }

    /// <summary>Gets default and explicit library root edges in creation order.</summary>
    internal ProgramGraphEdge[] LibraryRootEdges { get; }

    /// <summary>Gets automatic type directive edges in resolver order.</summary>
    internal ProgramGraphEdge[] AutomaticTypeDirectiveEdges { get; }

    /// <summary>Gets every known path, including package-deduplication redirect aliases.</summary>
    internal IReadOnlyDictionary<PathKey, ProgramGraphNode> FilesByPath => _filesByPath;

    /// <summary>Gets per-file module resolutions keyed by module name and resolution mode.</summary>
    internal IReadOnlyDictionary<PathKey, ModeAwareCache<ResolvedModule>> ResolvedModules => _resolvedModules;

    /// <summary>Gets per-file type directive resolutions, including the synthetic automatic-directive file.</summary>
    internal IReadOnlyDictionary<PathKey, ModeAwareCache<ResolvedTypeReferenceDirective>> TypeResolutions => _typeResolutions;

    /// <summary>Gets canonical path keys for referenced files that could not be loaded.</summary>
    internal IReadOnlySet<PathKey> MissingFiles { get; }

    /// <summary>Gets package-deduplicated redirect spellings keyed by the canonical node path.</summary>
    internal IReadOnlyDictionary<PathKey, RootedFilePath[]> RedirectTargets { get; }

    /// <summary>Gets duplicate case-only spellings paired with the first spelling admitted to the graph.</summary>
    internal IReadOnlyList<KeyValuePair<RootedFilePath, RootedFilePath>> DuplicateFileSpellings { get; }

    /// <summary>Gets source syntax and project-loading diagnostics in upstream order.</summary>
    internal Diagnostic[] ConfigFileParsingDiagnostics { get; }

    /// <summary>Gets primary graph-stage include and reference diagnostics in collection order.</summary>
    internal Diagnostic[] ProcessingDiagnostics { get; }

    /// <summary>Gets the first error returned by a module resolver, or null.</summary>
    internal Exception? ModuleResolutionError { get; }

    /// <summary>Gets the project-reference mapper when loaded through the explicit project-reference entry.</summary>
    internal ProjectReferenceMapper? ProjectReferenceMapper { get; }

    /// <summary>Gets upstream project-reference validation diagnostics in traversal order.</summary>
    internal Diagnostic[] ProjectReferenceDiagnostics { get; }

    /// <summary>Gets strongly connected components that contain at least one cycle.</summary>
    internal ProgramGraphCycle[] Cycles { get; }

    /// <summary>Gets whether any dependency cycle was found.</summary>
    internal bool HasCycles { get; }

    /// <summary>
    /// Gets a deterministic dependency-first order over every loaded node. Dependencies
    /// precede dependent files; cycle members stay together in upstream file order.
    /// </summary>
    internal ProgramGraphNode[] DependencyOrder { get; }

    /// <summary>Gets the production source files in <see cref="Files"/> order.</summary>
    internal SourceFile[] SourceFiles
    {
        get
        {
            var result = new SourceFile[Files.Length];
            for (int index = 0; index < Files.Length; index++)
            {
                result[index] = Files[index].SourceFile;
            }

            return result;
        }
    }

    /// <summary>Returns the canonical node for a canonical or redirect path key.</summary>
    internal ProgramGraphNode? GetNode(PathKey path)
        => _filesByPath.TryGetValue(path, out ProgramGraphNode? node) ? node : null;

    /// <summary>Returns the canonical node for a rooted file name under this graph's case policy.</summary>
    internal ProgramGraphNode? GetNode(RootedFilePath fileName)
        => GetNode(CaseSensitivity.PathKey(new RootedPath(fileName.AsString())));

    /// <summary>Returns the loaded production source file for a rooted name, or null.</summary>
    internal SourceFile? GetSourceFile(RootedFilePath fileName)
        => GetNode(fileName)?.SourceFile;

    /// <summary>Returns whether a node was loaded as a library file.</summary>
    internal bool IsLibFile(ProgramGraphNode node) => node.IsLibFile;

    /// <summary>Fails explicitly when a caller requests work outside the source-loading stage.</summary>
    internal void RequireTypeChecker()
    {
        throw new NotSupportedException(
            "ProgramGraph implements source loading only; binding, type checking, and emit are not implemented.");
    }
}
