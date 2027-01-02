// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Upstream sources: .reference/TypeScript/tsc/internal/compiler/fileloader.go,
// .reference/TypeScript/tsc/internal/compiler/filesparser.go,
// .reference/TypeScript/tsc/internal/compiler/host.go,
// .reference/TypeScript/tsc/internal/compiler/program.go,
// .reference/TypeScript/tsc/internal/tsoptions/enummaps.go, and
// .reference/TypeScript/tsc/internal/module/util.go.
// English documentation is part of the TypeScriptCS port.

using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Core.Bundled;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Module;
using TypeScriptCS.PackageJson;
using TypeScriptCS.TsOptions;
using TypeScriptCS.TsOptions.Config;
using TypeScriptCS.TsOptions.FileDiscovery;
using TypeScriptCS.TsOptions.Projects;
using TypeScriptCS.TsPath;
using TypeScriptCS.Vfs;
using TypeScriptCS.Vfs.OsVfs;
using AstApi = TypeScriptCS.Ast.Ast;
using ParserApi = TypeScriptCS.Parser.Parser;
using RegexpApi = TypeScriptCS.Scanner.Regexp;
using TsPathApi = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.Compiler.Graph;

/// <summary>
/// Loads the source-import stage of an upstream Program from a parsed tsconfig,
/// preserving task order, path identity, module resolutions, and include edges.
/// </summary>
internal static class ProgramGraphLoader
{
    /// <summary>Loads a graph from an already parsed project command line.</summary>
    internal static ProgramGraph Load(
        ParsedProjectCommandLine commandLine,
        FS fs,
        ProgramGraphOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(commandLine);
        ArgumentNullException.ThrowIfNull(fs);
        FS filesystem = GraphFileSystem.Wrap(fs);
        return new Builder(commandLine, filesystem, options ?? new ProgramGraphOptions()).Build();
    }

    /// <summary>
    /// Reads and parses a tsconfig project through ProjectLoader and builds its graph.
    /// An unreadable config returns null plus the config-read diagnostics.
    /// </summary>
    internal static (ProgramGraph? Graph, Diagnostic[] Errors) TryLoadFromConfigFile(
        RootedFilePath configFileName,
        FS fs,
        ProgramGraphOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(fs);
        FS filesystem = GraphFileSystem.Wrap(fs);
        var host = new DefaultParseConfigHost(filesystem);
        (ParsedProjectCommandLine? commandLine, Diagnostic[] errors) =
            ProjectLoader.GetParsedCommandLineOfConfigFile(configFileName, host);
        if (commandLine is null)
        {
            return (null, errors);
        }

        return (new Builder(commandLine, filesystem, options ?? new ProgramGraphOptions()).Build(), errors);
    }

    /// <summary>
    /// Loads a tsconfig project and throws when the configuration file itself cannot be read.
    /// </summary>
    internal static ProgramGraph LoadFromConfigFile(
        RootedFilePath configFileName,
        FS fs,
        ProgramGraphOptions? options = null)
    {
        (ProgramGraph? graph, Diagnostic[] errors) = TryLoadFromConfigFile(configFileName, fs, options);
        if (graph is not null)
        {
            return graph;
        }

        string message = errors.Length != 0
            ? errors[0].ToString()
            : "The project configuration could not be loaded.";
        throw new InvalidOperationException(message);
    }

    /// <summary>
    /// Explicit internal project-reference entry over an already parsed root config.
    /// The default Load entry keeps its original unsupported-reference behavior.
    /// </summary>
    internal static ProgramGraph LoadWithProjectReferences(
        ParsedProjectCommandLine commandLine,
        FS fs,
        bool useSourceOfProjectReference = false,
        ProgramGraphOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(commandLine);
        ArgumentNullException.ThrowIfNull(fs);
        FS filesystem = GraphFileSystem.Wrap(fs);
        return new Builder(
            commandLine,
            filesystem,
            options ?? new ProgramGraphOptions(),
            allowProjectReferences: true,
            useSourceOfProjectReference).Build();
    }

    /// <summary>
    /// Explicit internal project-reference entry that reads the root tsconfig
    /// through ProjectLoader before resolving referenced project configs.
    /// </summary>
    internal static ProgramGraph LoadWithProjectReferencesFromConfigFile(
        RootedFilePath configFileName,
        FS fs,
        bool useSourceOfProjectReference = false,
        ProgramGraphOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(fs);
        FS filesystem = GraphFileSystem.Wrap(fs);
        var host = new DefaultParseConfigHost(filesystem);
        (ParsedProjectCommandLine? commandLine, Diagnostic[] errors) =
            ProjectLoader.GetParsedCommandLineOfConfigFile(configFileName, host);
        if (commandLine is null)
        {
            string message = errors.Length != 0
                ? errors[0].ToString()
                : "The project configuration could not be loaded.";
            throw new InvalidOperationException(message);
        }

        return new Builder(
            commandLine,
            filesystem,
            options ?? new ProgramGraphOptions(),
            allowProjectReferences: true,
            useSourceOfProjectReference).Build();
    }

    private readonly record struct ReferenceDiagnostic(Message Message, string[] Args);

    private readonly record struct LibFileInfo(RootedFilePath Path, PathKey Key);

    private readonly record struct ModuleEntry(string ModuleName, Node? Node, bool IsSynthetic);

    private sealed class GraphTask
    {
        internal required RootedFilePath NormalizedFilePath { get; init; }

        internal required PathKey Path { get; init; }

        internal bool IsLibFile { get; init; }

        internal bool IsDefaultLib { get; init; }

        internal int? LibIndex { get; init; }

        internal bool IsAutomaticTypeDirective { get; init; }

        internal bool FailedLookup { get; init; }

        internal bool IncreaseDepth { get; init; }

        internal bool ElideOnDepth { get; init; }

        internal PackageId PackageId { get; init; }

        internal ProgramGraphEdge? IncludeEdge { get; init; }

        internal SourceFile? ReferenceSourceFile { get; init; }

        internal Diagnostic? FailedLookupDiagnostic { get; init; }

        internal GraphTask? RedirectTarget { get; set; }

        internal GraphTaskData? Data { get; set; }

        internal bool Loaded { get; set; }
    }

    private sealed class GraphTaskData
    {
        internal GraphTaskData(RootedFilePath normalizedFilePath, PathKey path)
        {
            NormalizedFilePath = normalizedFilePath;
            Path = path;
        }

        internal RootedFilePath NormalizedFilePath { get; }

        internal PathKey Path { get; }

        internal SourceFile? File { get; set; }

        internal SourceFileMetaData Metadata { get; set; }

        internal bool Loaded { get; set; }

        internal bool StartedSubTasks { get; set; }

        internal int LowestDepth { get; set; } = int.MaxValue;

        internal PackageId PackageId { get; set; }

        internal ModeAwareCache<ResolvedModule> ResolvedModules { get; } = new();

        internal ModeAwareCache<ResolvedTypeReferenceDirective> TypeResolutions { get; } = new();

        internal List<GraphTask> SubTasks { get; } = new();

        internal List<ProgramGraphEdge> Edges { get; } = new();

        internal List<Diagnostic> ProcessingDiagnostics { get; } = new();
    }

    private sealed class ResolutionHostImpl : ResolutionHost
    {
        private readonly FS _fs;
        private readonly RootedDirectoryPath _currentDirectory;

        internal ResolutionHostImpl(FS fs, RootedDirectoryPath currentDirectory)
        {
            _fs = fs;
            _currentDirectory = currentDirectory;
        }

        public FS FS() => _fs;

        public RootedDirectoryPath GetCurrentDirectory() => _currentDirectory;
    }

    private sealed class Builder
    {
        private readonly ParsedProjectCommandLine _config;
        private readonly FS _fs;
        private readonly CompilerOptions _options;
        private readonly ProgramGraphOptions _graphOptions;
        private readonly CancellationToken _cancellationToken;
        private readonly CaseSensitivity _caseSensitivity;
        private readonly RootedDirectoryPath _defaultLibraryPath;
        private DefaultResolver _resolver = null!;
        private readonly string[][] _supportedExtensions;
        private readonly string[][] _supportedExtensionsWithJson;
        private readonly int _maxNodeModuleJsDepth;
        private readonly bool _allowNonTsExtensions;
        private readonly bool _allowProjectReferences;
        private readonly bool _useSourceOfProjectReference;
        private ProjectReferenceMapper? _projectReferenceMapper;

        private readonly List<GraphTask> _rootTasks = new();
        private readonly List<GraphTask> _libRootTasks = new();
        private GraphTask? _automaticTypeDirectiveTask;
        private readonly List<ProgramGraphEdge> _rootEdges = new();
        private readonly List<ProgramGraphEdge> _libraryRootEdges = new();
        private readonly List<ProgramGraphEdge> _automaticTypeDirectiveEdges = new();

        private readonly Dictionary<PathKey, GraphTaskData> _taskDataByPath = new();
        private readonly Dictionary<string, LibFileInfo> _libFileCache = new(StringComparer.Ordinal);
        private readonly List<Diagnostic> _processingDiagnostics = new();
        private readonly HashSet<PathKey> _missingFiles = new();
        private readonly List<KeyValuePair<RootedFilePath, RootedFilePath>> _duplicateFileSpellings = new();
        private readonly HashSet<(PathKey CanonicalPath, string DuplicateSpelling)> _recordedDuplicateSpellings = new();
        private readonly Dictionary<PathKey, (PathKey Path, RootedFilePath FileName)>?
            _tasksSeenByNameIgnoreCase;
        private readonly Dictionary<PathKey, ProgramGraphNode> _filesByPath = new();
        private readonly Dictionary<PathKey, ModeAwareCache<ResolvedModule>> _resolvedModules = new();
        private readonly Dictionary<PathKey, ModeAwareCache<ResolvedTypeReferenceDirective>> _typeResolutions = new();
        private readonly Dictionary<PackageId, ProgramGraphNode> _packageIdToNode = new();
        private readonly Dictionary<PathKey, List<RootedFilePath>> _redirectTargets = new();
        private readonly List<ProgramGraphNode> _userNodes = new();
        private readonly List<ProgramGraphNode> _libNodes = new();

        private Exception? _moduleResolutionError;

        internal Builder(
            ParsedProjectCommandLine config,
            FS fs,
            ProgramGraphOptions graphOptions,
            bool allowProjectReferences = false,
            bool useSourceOfProjectReference = false)
        {
            _config = config;
            _fs = fs;
            _options = config.CompilerOptions();
            _graphOptions = graphOptions;
            _cancellationToken = graphOptions.CancellationToken;
            _caseSensitivity = fs.CaseSensitivity();
            _defaultLibraryPath = graphOptions.DefaultLibraryPath.Value.Length != 0
                ? graphOptions.DefaultLibraryPath
                : TsPathApi.RootedDirectoryPathFromNormalized(Bundled.LibPath());
            _supportedExtensions = SupportedExtensions.GetSupportedExtensions(_options);
            _supportedExtensionsWithJson =
                SupportedExtensions.GetSupportedExtensionsWithJsonIfResolveJsonModule(
                    _options,
                    _supportedExtensions);
            _maxNodeModuleJsDepth = _options.MaxNodeModuleJsDepth ?? 0;
            _allowNonTsExtensions = _options.AllowNonTsExtensions.IsTrue();
            _allowProjectReferences = allowProjectReferences;
            _useSourceOfProjectReference = useSourceOfProjectReference;
            _tasksSeenByNameIgnoreCase = _caseSensitivity.IsCaseSensitive()
                ? new Dictionary<PathKey, (PathKey Path, RootedFilePath FileName)>()
                : null;
        }

        internal ProgramGraph Build()
        {
            ValidateSupportedStage();
            if (_allowProjectReferences)
            {
                _projectReferenceMapper = ProjectReferenceMapper.Create(
                    _config,
                    _fs,
                    _useSourceOfProjectReference,
                    _cancellationToken);
            }

            ResolutionHost resolutionHost = new ResolutionHostImpl(_fs, _config.BaseDirectory);
            if (_projectReferenceMapper is not null)
            {
                resolutionHost = _projectReferenceMapper.WrapResolutionHost(resolutionHost);
            }

            _resolver = DefaultResolver.NewResolver(new ResolverOptions
            {
                Host = resolutionHost,
                CompilerOptions = _options,
                TypingsLocation = _graphOptions.TypingsLocation,
                ProjectName = _graphOptions.ProjectName,
            });
            AddRootFileTasks();
            AddLibraryRootTasks();
            AddAutomaticTypeDirectiveTask();

            foreach (GraphTask task in _rootTasks)
            {
                LoadTask(task, 0);
            }

            foreach (GraphTask task in _libRootTasks)
            {
                LoadTask(task, 0);
            }

            if (_automaticTypeDirectiveTask is not null)
            {
                LoadTask(_automaticTypeDirectiveTask, 0);
            }

            _cancellationToken.ThrowIfCancellationRequested();
            var seen = new Dictionary<PathKey, RootedFilePath>();
            CollectTasks(_rootTasks, seen);
            CollectTasks(_libRootTasks, seen);
            if (_automaticTypeDirectiveTask is not null)
            {
                CollectTasks([_automaticTypeDirectiveTask], seen);
            }

            ProgramGraphNode[] libraryFiles = SortLibraryNodes(_libNodes);
            var allFiles = new ProgramGraphNode[libraryFiles.Length + _userNodes.Count];
            Array.Copy(libraryFiles, allFiles, libraryFiles.Length);
            for (int index = 0; index < _userNodes.Count; index++)
            {
                allFiles[libraryFiles.Length + index] = _userNodes[index];
            }

            for (int index = 0; index < allFiles.Length; index++)
            {
                ProgramGraphNode node = allFiles[index];
                node.ProgramIndex = index;
                node.LowestDepth = _taskDataByPath[node.PathKey].LowestDepth;
            }

            LinkEdges(allFiles);
            ProgramGraphNode[] rootFiles = CollectRootNodes();
            (ProgramGraphCycle[] cycles, ProgramGraphNode[] dependencyOrder) = AnalyzeGraph(allFiles);

            var redirects = new Dictionary<PathKey, RootedFilePath[]>(_redirectTargets.Count);
            foreach (KeyValuePair<PathKey, List<RootedFilePath>> entry in _redirectTargets)
            {
                redirects[entry.Key] = entry.Value.ToArray();
            }

            return new ProgramGraph(
                _config,
                _caseSensitivity,
                _defaultLibraryPath,
                allFiles,
                rootFiles,
                libraryFiles,
                _rootEdges.ToArray(),
                _libraryRootEdges.ToArray(),
                _automaticTypeDirectiveEdges.ToArray(),
                _filesByPath,
                _resolvedModules,
                _typeResolutions,
                _missingFiles,
                redirects,
                _duplicateFileSpellings.ToArray(),
                _config.GetConfigFileParsingDiagnostics(),
                _processingDiagnostics.ToArray(),
                _moduleResolutionError,
                cycles,
                dependencyOrder,
                _projectReferenceMapper,
                _projectReferenceMapper?.VerifyProjectReferences() ?? Array.Empty<Diagnostic>());
        }

        private void ValidateSupportedStage()
        {
            if (_config.ProjectReferences() is { Length: > 0 } && !_allowProjectReferences)
            {
                throw new NotSupportedException(
                    "Project reference loading is not implemented in ProgramGraph.");
            }

            if (_options.LibReplacement.IsTrue())
            {
                throw new NotSupportedException(
                    "libReplacement resolution is not implemented in ProgramGraph.");
            }
        }

        private void AddRootFileTasks()
        {
            RootedFilePath[] rootFiles = _config.FileNames();
            for (int index = 0; index < rootFiles.Length; index++)
            {
                _cancellationToken.ThrowIfCancellationRequested();
                RootedFilePath rootFile = rootFiles[index];
                string referenceText = rootFile.AsString();
                (RootedFilePath resolvedFile, PathKey resolvedPath, ReferenceDiagnostic? diagnostic) =
                    GetSourceFileFromReference(rootFile, referenceText);
                ProgramGraphEdge edge = new()
                {
                    Kind = ProgramGraphEdgeKind.RootFile,
                    Specifier = referenceText,
                    Index = index,
                    ReferenceRange = new TextRange(-1, -1),
                    ResolvedFileName = resolvedFile,
                    ResolvedPath = resolvedPath,
                    IsResolved = diagnostic is null,
                    AddedToProgram = diagnostic is null,
                };
                _rootEdges.Add(edge);

                if (diagnostic is not null)
                {
                    _rootTasks.Add(new GraphTask
                    {
                        NormalizedFilePath = rootFile,
                        Path = _caseSensitivity.PathKey(new RootedPath(rootFile.AsString())),
                        FailedLookup = true,
                        FailedLookupDiagnostic = CompilerDiagnostic(
                            diagnostic.Value.Message,
                            diagnostic.Value.Args),
                    });
                }
                else
                {
                    _rootTasks.Add(new GraphTask
                    {
                        NormalizedFilePath = resolvedFile,
                        Path = resolvedPath,
                        IncludeEdge = edge,
                    });
                }
            }
        }

        private void AddLibraryRootTasks()
        {
            if (_config.FileNames().Length == 0 || _options.NoLib.IsTrue())
            {
                return;
            }

            if (_options.Lib is null)
            {
                string name = GetDefaultLibFileName(_options);
                AddLibraryRootTask(name, isDefaultLib: true, libIndex: null);
                return;
            }

            for (int index = 0; index < _options.Lib.Length; index++)
            {
                _cancellationToken.ThrowIfCancellationRequested();
                (string fileName, bool ok) = OptionMetadata.GetLibFileName(_options.Lib[index]);
                if (ok)
                {
                    AddLibraryRootTask(fileName, isDefaultLib: false, libIndex: index);
                }
            }
        }

        private void AddLibraryRootTask(string name, bool isDefaultLib, int? libIndex)
        {
            LibFileInfo lib = GetLibraryFile(name);
            ProgramGraphEdge edge = new()
            {
                Kind = ProgramGraphEdgeKind.LibFile,
                Specifier = name,
                Index = libIndex ?? -1,
                ReferenceRange = new TextRange(-1, -1),
                IsDefaultLib = isDefaultLib,
                ResolvedFileName = lib.Path,
                ResolvedPath = lib.Key,
                IsResolved = true,
                AddedToProgram = true,
            };
            _libraryRootEdges.Add(edge);
            _libRootTasks.Add(new GraphTask
            {
                NormalizedFilePath = lib.Path,
                Path = lib.Key,
                IsLibFile = true,
                IsDefaultLib = isDefaultLib,
                LibIndex = libIndex,
                IncludeEdge = edge,
            });
        }

        private void AddAutomaticTypeDirectiveTask()
        {
            if (_config.FileNames().Length == 0)
            {
                return;
            }

            RootedFilePath containingFile =
                _config.BaseDirectory.ResolveFile(ModuleUtil.InferredTypesContainingFile);
            _automaticTypeDirectiveTask = new GraphTask
            {
                NormalizedFilePath = containingFile,
                Path = _caseSensitivity.PathKey(containingFile.AsPath()),
                IsAutomaticTypeDirective = true,
            };
        }

        private LibFileInfo GetLibraryFile(string name)
        {
            if (_libFileCache.TryGetValue(name, out LibFileInfo cached))
            {
                return cached;
            }

            RootedFilePath path = _defaultLibraryPath.ResolveFile(name);
            var info = new LibFileInfo(
                path,
                _caseSensitivity.PathKey(new RootedPath(path.AsString())));
            _libFileCache[name] = info;
            return info;
        }

        private static string GetDefaultLibFileName(CompilerOptions options)
        {
            return OptionMetadata.TargetToLibMap.TryGetValue(options.GetEmitScriptTarget(), out string? name)
                ? name
                : "lib.d.ts";
        }

        private void LoadTask(GraphTask task, int depth)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            if (task.FailedLookup)
            {
                task.Loaded = true;
                return;
            }

            int requestedDepth = task.IncreaseDepth ? depth + 1 : depth;
            if (task.ElideOnDepth && requestedDepth > _maxNodeModuleJsDepth)
            {
                return;
            }

            if (_projectReferenceMapper is not null &&
                !task.IsAutomaticTypeDirective &&
                task.RedirectTarget is null)
            {
                (RootedFilePath redirectFile, PathKey redirectPath) =
                    _projectReferenceMapper.GetParseFileRedirect(
                        task.NormalizedFilePath,
                        task.Path);
                if (redirectFile.Value.Length != 0)
                {
                    var redirectedTask = new GraphTask
                    {
                        NormalizedFilePath = redirectFile,
                        Path = redirectPath,
                        IsLibFile = task.IsLibFile,
                        IsDefaultLib = task.IsDefaultLib,
                        LibIndex = task.LibIndex,
                        IncludeEdge = task.IncludeEdge,
                        ReferenceSourceFile = task.ReferenceSourceFile,
                    };
                    task.RedirectTarget = redirectedTask;
                    task.Loaded = true;
                    if (task.IncludeEdge is not null)
                    {
                        task.IncludeEdge.TargetPathKey = redirectPath;
                    }

                    LoadTask(redirectedTask, requestedDepth);
                    return;
                }
            }

            GraphTaskData data = GetOrCreateTaskData(task);
            task.Data = data;
            if (data.PackageId.Name.Length == 0 && task.PackageId.Name.Length != 0)
            {
                data.PackageId = task.PackageId;
            }

            int currentDepth = task.IncreaseDepth ? depth + 1 : depth;
            bool lowered = currentDepth < data.LowestDepth;
            if (lowered)
            {
                data.LowestDepth = currentDepth;
                data.StartedSubTasks = true;
            }

            if (task.ElideOnDepth && currentDepth > _maxNodeModuleJsDepth)
            {
                return;
            }

            if (!data.Loaded)
            {
                data.Loaded = true;
                if (task.IsAutomaticTypeDirective)
                {
                    LoadAutomaticTypeDirectives(task, data);
                }
                else
                {
                    LoadSourceFile(task, data);
                }
            }

            task.Loaded = true;
            if (lowered || !data.StartedSubTasks)
            {
                data.StartedSubTasks = true;
                int childDepth = data.LowestDepth;
                foreach (GraphTask child in data.SubTasks)
                {
                    LoadTask(child, childDepth);
                }
            }
        }

        private GraphTaskData GetOrCreateTaskData(GraphTask task)
        {
            if (_taskDataByPath.TryGetValue(task.Path, out GraphTaskData? existing))
            {
                return existing;
            }

            var created = new GraphTaskData(task.NormalizedFilePath, task.Path);
            _taskDataByPath.Add(task.Path, created);
            return created;
        }

        private void LoadAutomaticTypeDirectives(GraphTask task, GraphTaskData data)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            string[] names = DefaultResolver.GetAutomaticTypeDirectiveNames(
                _options,
                _config.BaseDirectory,
                _fs);
            RootedFilePath containingFile =
                _config.BaseDirectory.ResolveFile(ModuleUtil.InferredTypesContainingFile);
            _ = task;

            foreach (string name in names)
            {
                _cancellationToken.ThrowIfCancellationRequested();
                (ResolvedTypeReferenceDirective? result, _) = _resolver.ResolveTypeReferenceDirective(
                    name,
                    containingFile,
                    ModuleKind.None,
                    redirectedReference: null);
                ResolvedTypeReferenceDirective resolved = result ?? new ResolvedTypeReferenceDirective();
                data.TypeResolutions[new ModeAwareCacheKey(name, ModuleKind.None)] = resolved;

                ProgramGraphEdge edge = new()
                {
                    Kind = ProgramGraphEdgeKind.AutomaticTypeDirectiveFile,
                    Specifier = name,
                    Index = -1,
                    ReferenceRange = new TextRange(-1, -1),
                    ResolutionMode = ModuleKind.None,
                    ResolvedTypeReferenceDirective = resolved,
                    ResolvedFileName = resolved.ResolvedFileName,
                    ResolvedPath = resolved.ResolvedPath,
                    IsResolved = resolved.IsResolved(),
                    AddedToProgram = resolved.IsResolved(),
                };
                _automaticTypeDirectiveEdges.Add(edge);
                if (resolved.IsResolved())
                {
                    data.SubTasks.Add(new GraphTask
                    {
                        NormalizedFilePath = resolved.ResolvedFileName,
                        Path = resolved.ResolvedPath,
                        IncreaseDepth = resolved.IsExternalLibraryImport,
                        PackageId = resolved.PackageId,
                        IncludeEdge = edge,
                    });
                }
                else
                {
                    data.ProcessingDiagnostics.Add(CompilerDiagnostic(
                        DiagnosticMessages.CannotFindTypeDefinitionFileFor0,
                        [name]));
                }
            }
        }

        private void LoadSourceFile(GraphTask task, GraphTaskData data)
        {
            if (task.NormalizedFilePath.HasExtension() &&
                !_allowNonTsExtensions &&
                !IsSupportedExtension(task.Path))
            {
                Message message = task.Path.HasJSFileExtension()
                    ? DiagnosticMessages.File0IsAJavaScriptFileDidYouMeanToEnableTheAllowJsOption
                    : DiagnosticMessages.File0HasAnUnsupportedExtensionTheOnlySupportedExtensionsAre1;
                string[] args = message == DiagnosticMessages.File0IsAJavaScriptFileDidYouMeanToEnableTheAllowJsOption
                    ? [task.NormalizedFilePath.AsString()]
                    : [task.NormalizedFilePath.AsString(), SupportedExtensionList()];
                data.ProcessingDiagnostics.Add(CreateIncludeDiagnostic(task, message, args));
                return;
            }

            if (task.IsLibFile)
            {
                data.Metadata = new SourceFileMetaData
                {
                    ImpliedNodeFormat = ModuleKind.CommonJS,
                };
            }
            else
            {
                data.Metadata = LoadSourceFileMetaData(task.NormalizedFilePath);
            }

            if (!_fs.ReadFile(task.NormalizedFilePath, out string text))
            {
                return;
            }

            CompilerOptions optionsForFile = _projectReferenceMapper?.GetCompilerOptionsForFile(
                task.NormalizedFilePath,
                task.Path) ?? _options;
            var parseOptions = new SourceFileParseOptions
            {
                FileName = task.NormalizedFilePath,
                PathKey = task.Path,
                ExternalModuleIndicatorOptions = AstApi.GetExternalModuleIndicatorOptions(
                    task.NormalizedFilePath,
                    optionsForFile,
                    data.Metadata),
            };
            SourceFile file = ParserApi.ParseSourceFile(
                parseOptions,
                text,
                ProgramGraphModes.EnsureScriptKindFromFileName(task.NormalizedFilePath));
            data.File = file;
            ProgramGraphImports.Rebuild(file);

            if (!_options.NoResolve.IsTrue())
            {
                ResolveReferencedFiles(file, data);
                ResolveTypeReferenceDirectives(file, data);
            }

            if (!_options.NoLib.IsTrue())
            {
                ResolveLibReferenceDirectives(file, data);
            }

            ResolveImportsAndModuleAugmentations(file, data);
        }

        private SourceFileMetaData LoadSourceFileMetaData(RootedFilePath fileName)
        {
            InfoCacheEntry? packageJsonScope = _resolver.GetPackageScopeForPath(fileName.Directory());
            ModuleResolutionKind moduleResolution = _options.GetModuleResolutionKind();
            string packageJsonType = string.Empty;
            RootedDirectoryPath packageJsonDirectory = default;

            if (packageJsonScope is not null && packageJsonScope.Exists())
            {
                packageJsonDirectory = packageJsonScope.PackageDirectory.AsDirectoryPath();
                (string value, bool ok) = packageJsonScope.Contents!.Type.GetValue();
                if (ok &&
                    (!fileName.ExtensionIsOneOf(
                         [
                             TsPathApi.ExtensionMts,
                             TsPathApi.ExtensionCts,
                             TsPathApi.ExtensionMjs,
                             TsPathApi.ExtensionCjs,
                         ]) &&
                     ((int)ModuleResolutionKind.Node16 <= (int)moduleResolution &&
                          (int)moduleResolution <= (int)ModuleResolutionKind.NodeNext ||
                      fileName.ContainsLowercaseDirectorySequence("/node_modules/"))))
                {
                    packageJsonType = value;
                }
            }

            return new SourceFileMetaData
            {
                PackageJsonType = packageJsonType,
                PackageJsonDirectory = packageJsonDirectory,
                ImpliedNodeFormat = ProgramGraphModes.GetImpliedNodeFormatForFile(
                    fileName,
                    packageJsonType),
            };
        }

        private void ResolveReferencedFiles(SourceFile file, GraphTaskData data)
        {
            FileReference[] references = file.ReferencedFiles ?? Array.Empty<FileReference>();
            for (int index = 0; index < references.Length; index++)
            {
                _cancellationToken.ThrowIfCancellationRequested();
                FileReference reference = references[index];
                RootedFilePath normalizedFileName =
                    file.FileName.Directory().ResolveFile(reference.FileName);
                (RootedFilePath resolvedFile, PathKey resolvedPath, ReferenceDiagnostic? diagnostic) =
                    GetSourceFileFromReference(normalizedFileName, reference.FileName);
                bool selfReference = diagnostic is null && data.Path == resolvedPath;
                ProgramGraphEdge edge = new()
                {
                    Kind = ProgramGraphEdgeKind.ReferenceFile,
                    Specifier = reference.FileName,
                    Index = index,
                    ReferenceRange = reference.TextRange,
                    ResolvedFileName = resolvedFile,
                    ResolvedPath = resolvedPath,
                    IsResolved = diagnostic is null,
                    IsSelfReference = selfReference,
                    AddedToProgram = diagnostic is null && !selfReference,
                };
                data.Edges.Add(edge);

                if (diagnostic is not null)
                {
                    data.ProcessingDiagnostics.Add(FileDiagnostic(
                        file,
                        reference.TextRange,
                        diagnostic.Value.Message,
                        diagnostic.Value.Args));
                    continue;
                }

                if (selfReference)
                {
                    data.ProcessingDiagnostics.Add(FileDiagnostic(
                        file,
                        reference.TextRange,
                        DiagnosticMessages.AFileCannotHaveAReferenceToItself,
                        Array.Empty<string>()));
                    continue;
                }

                data.SubTasks.Add(new GraphTask
                {
                    NormalizedFilePath = resolvedFile,
                    Path = resolvedPath,
                    IncludeEdge = edge,
                    ReferenceSourceFile = file,
                });
            }
        }

        private void ResolveTypeReferenceDirectives(SourceFile file, GraphTaskData data)
        {
            (ParsedProjectCommandLine? redirect, RootedFilePath resolutionFileName) =
                _projectReferenceMapper?.GetRedirectForResolution(file.FileName, file.PathKey) ??
                (null, file.FileName);
            GraphResolvedProjectReference? redirectReference =
                redirect is null ? null : new GraphResolvedProjectReference(redirect);
            CompilerOptions optionsForFile = redirect?.CompilerOptions() ?? _options;
            FileReference[] references = file.TypeReferenceDirectives ?? Array.Empty<FileReference>();
            for (int index = 0; index < references.Length; index++)
            {
                _cancellationToken.ThrowIfCancellationRequested();
                FileReference reference = references[index];
                ModuleKind mode = ProgramGraphModes.GetModeForTypeReferenceDirectiveInFile(
                    reference,
                    file.FileName,
                    data.Metadata,
                    optionsForFile);
                (ResolvedTypeReferenceDirective? result, _) = _resolver.ResolveTypeReferenceDirective(
                    reference.FileName,
                    resolutionFileName,
                    mode,
                    redirectedReference: redirectReference);
                ResolvedTypeReferenceDirective resolved = result ?? new ResolvedTypeReferenceDirective();
                data.TypeResolutions[new ModeAwareCacheKey(reference.FileName, mode)] = resolved;
                ProgramGraphEdge edge = new()
                {
                    Kind = ProgramGraphEdgeKind.TypeReferenceDirective,
                    Specifier = reference.FileName,
                    Index = index,
                    ReferenceRange = reference.TextRange,
                    ResolutionMode = mode,
                    ResolvedTypeReferenceDirective = resolved,
                    ResolvedFileName = resolved.ResolvedFileName,
                    ResolvedPath = resolved.ResolvedPath,
                    IsResolved = resolved.IsResolved(),
                    AddedToProgram = resolved.IsResolved(),
                };
                data.Edges.Add(edge);

                if (resolved.IsResolved())
                {
                    data.SubTasks.Add(new GraphTask
                    {
                        NormalizedFilePath = resolved.ResolvedFileName,
                        Path = resolved.ResolvedPath,
                        IncreaseDepth = resolved.IsExternalLibraryImport,
                        PackageId = resolved.PackageId,
                        IncludeEdge = edge,
                        ReferenceSourceFile = file,
                    });
                }
                else
                {
                    data.ProcessingDiagnostics.Add(FileDiagnostic(
                        file,
                        reference.TextRange,
                        DiagnosticMessages.CannotFindTypeDefinitionFileFor0,
                        [reference.FileName]));
                }
            }
        }

        private void ResolveLibReferenceDirectives(SourceFile file, GraphTaskData data)
        {
            FileReference[] references = file.LibReferenceDirectives ?? Array.Empty<FileReference>();
            for (int index = 0; index < references.Length; index++)
            {
                _cancellationToken.ThrowIfCancellationRequested();
                FileReference reference = references[index];
                (string fileName, bool ok) = OptionMetadata.GetLibFileName(reference.FileName);
                if (ok)
                {
                    LibFileInfo lib = GetLibraryFile(fileName);
                    ProgramGraphEdge edge = new()
                    {
                        Kind = ProgramGraphEdgeKind.LibReferenceDirective,
                        Specifier = reference.FileName,
                        Index = index,
                        ReferenceRange = reference.TextRange,
                        ResolvedFileName = lib.Path,
                        ResolvedPath = lib.Key,
                        IsResolved = true,
                        AddedToProgram = true,
                    };
                    data.Edges.Add(edge);
                    data.SubTasks.Add(new GraphTask
                    {
                        NormalizedFilePath = lib.Path,
                        Path = lib.Key,
                        IsLibFile = true,
                        IncludeEdge = edge,
                        ReferenceSourceFile = file,
                    });
                    continue;
                }

                ProgramGraphEdge unresolved = new()
                {
                    Kind = ProgramGraphEdgeKind.LibReferenceDirective,
                    Specifier = reference.FileName,
                    Index = index,
                    ReferenceRange = reference.TextRange,
                    IsResolved = false,
                    AddedToProgram = false,
                };
                data.Edges.Add(unresolved);
                string libName = TsPathApi.ToFileNameLowerCase(reference.FileName);
                string unqualified = libName;
                if (unqualified.StartsWith("lib.", StringComparison.Ordinal))
                {
                    unqualified = unqualified["lib.".Length..];
                }

                if (unqualified.EndsWith(".d.ts", StringComparison.Ordinal))
                {
                    unqualified = unqualified[..^".d.ts".Length];
                }

                string suggestion = RegexpApi.GetSpellingSuggestionForStrings(
                    unqualified,
                    OptionMetadata.Libs);
                Message message = suggestion.Length != 0
                    ? DiagnosticMessages.CannotFindLibDefinitionFor0DidYouMean1
                    : DiagnosticMessages.CannotFindLibDefinitionFor0;
                data.ProcessingDiagnostics.Add(FileDiagnostic(
                    file,
                    reference.TextRange,
                    message,
                    [libName, suggestion]));
            }
        }

        private void ResolveImportsAndModuleAugmentations(SourceFile file, GraphTaskData data)
        {
            bool isJavaScriptFile = AstApi.IsSourceFileJS(file);
            bool isExternalModuleFile = AstApi.IsExternalModule(file);
            (ParsedProjectCommandLine? redirect, RootedFilePath resolutionFileName) =
                _projectReferenceMapper?.GetRedirectForResolution(file.FileName, file.PathKey) ??
                (null, file.FileName);
            GraphResolvedProjectReference? redirectReference =
                redirect is null ? null : new GraphResolvedProjectReference(redirect);
            CompilerOptions optionsForFile = redirect?.CompilerOptions() ?? _options;
            var moduleEntries = new List<ModuleEntry>(
                (file.Imports?.Length ?? 0) + (file.ModuleAugmentations?.Length ?? 0) + 2);

            if ((isJavaScriptFile ||
                 (!file.IsDeclarationFile &&
                  (optionsForFile.GetIsolatedModules() || isExternalModuleFile))) &&
                optionsForFile.ImportHelpers.IsTrue())
            {
                moduleEntries.Add(new ModuleEntry("tslib", null, IsSynthetic: true));
            }

            if (isJavaScriptFile || file.ScriptKind == ScriptKind.TSX)
            {
                string jsxImport = ProgramGraphModes.GetJSXRuntimeImport(
                    ProgramGraphModes.GetJSXImplicitImportBase(optionsForFile, file),
                    optionsForFile);
                if (jsxImport.Length != 0)
                {
                    moduleEntries.Add(new ModuleEntry(jsxImport, null, IsSynthetic: true));
                }
            }

            int importsStart = moduleEntries.Count;
            Node[] imports = file.Imports ?? Array.Empty<Node>();
            foreach (Node import in imports)
            {
                moduleEntries.Add(new ModuleEntry(string.Empty, import, IsSynthetic: false));
            }

            if (file.ModuleAugmentations is { } augmentations)
            {
                foreach (Node augmentation in augmentations)
                {
                    if (augmentation.Kind == Kind.StringLiteral)
                    {
                        moduleEntries.Add(new ModuleEntry(string.Empty, augmentation, IsSynthetic: false));
                    }
                }
            }

            for (int index = 0; index < moduleEntries.Count; index++)
            {
                _cancellationToken.ThrowIfCancellationRequested();
                ModuleEntry entry = moduleEntries[index];
                string moduleName = entry.IsSynthetic
                    ? entry.ModuleName
                    : entry.Node is null
                        ? string.Empty
                        : NodeAccessors.Text(entry.Node);
                if (moduleName.Length == 0 ||
                    (!entry.IsSynthetic &&
                     entry.Node?.Parent is not null &&
                     ProgramGraphModes.IsSourcePhaseImportDeclarationOrCall(entry.Node.Parent)))
                {
                    continue;
                }

                ModuleKind mode = entry.IsSynthetic || entry.Node is null
                    ? ProgramGraphModes.GetModeForSyntheticImport(file.FileName, data.Metadata, optionsForFile)
                    : ProgramGraphModes.GetModeForUsageLocation(
                        file.FileName,
                        data.Metadata,
                        entry.Node,
                        optionsForFile);
                TextRange referenceRange = entry.Node?.Loc ?? new TextRange(-1, -1);
                if (ContainsOrdinal(file.AmbientModuleNames, moduleName))
                {
                    var ambientResolution = new ResolvedModule();
                    data.ResolvedModules[new ModeAwareCacheKey(moduleName, mode)] = ambientResolution;
                    data.Edges.Add(new ProgramGraphEdge
                    {
                        Kind = ProgramGraphEdgeKind.Import,
                        Specifier = moduleName,
                        Index = index - importsStart,
                        ReferenceRange = referenceRange,
                        IsSynthetic = entry.IsSynthetic,
                        ResolutionMode = mode,
                        ResolvedModule = ambientResolution,
                        IsAmbientModule = true,
                    });
                    continue;
                }

                (ResolvedModule? resolverResult, _, Exception? error) = _resolver.ResolveModuleName(
                    moduleName,
                    resolutionFileName,
                    mode,
                    redirectedReference: redirectReference);
                if (error is not null && _moduleResolutionError is null)
                {
                    _moduleResolutionError = error;
                }

                ResolvedModule resolved = resolverResult ?? new ResolvedModule();
                data.ResolvedModules[new ModeAwareCacheKey(moduleName, mode)] = resolved;
                if (!resolved.IsResolved())
                {
                    data.Edges.Add(new ProgramGraphEdge
                    {
                        Kind = ProgramGraphEdgeKind.Import,
                        Specifier = moduleName,
                        Index = index - importsStart,
                        ReferenceRange = referenceRange,
                        IsSynthetic = entry.IsSynthetic,
                        ResolutionMode = mode,
                        ResolvedModule = resolved,
                        IsResolved = false,
                    });
                    continue;
                }

                bool isFromNodeModulesSearch = resolved.IsExternalLibraryImport;
                bool isProjectReferenceResolution =
                    _projectReferenceMapper?.GetRedirectParsedCommandLineForResolution(
                        resolved.ResolvedFileName,
                        resolved.ResolvedPath) is not null;
                bool isJsFile = !resolved.ResolvedUsingExtraExtensions &&
                    !resolved.ResolvedFileName.ExtensionIsOneOf(TsPathApi.SupportedTSExtensionsWithJsonFlat) &&
                    !isProjectReferenceResolution;
                bool isJsFileFromNodeModules = isFromNodeModulesSearch &&
                    isJsFile &&
                    resolved.ResolvedFileName.ContainsLowercaseDirectorySequence("/node_modules/");
                int importIndex = index - importsStart;
                bool shouldAddFile =
                    ModuleUtil.GetResolutionDiagnostic(optionsForFile, resolved, file) is null &&
                    !optionsForFile.NoResolve.IsTrue() &&
                    !(isJsFile && !optionsForFile.GetAllowJS()) &&
                    (importIndex < 0 ||
                     (importIndex < imports.Length &&
                      (AstApi.IsInJSFile(imports[importIndex]) ||
                       (imports[importIndex].Flags & NodeFlags.JSDoc) == 0)));
                ProgramGraphEdge edge = new()
                {
                    Kind = ProgramGraphEdgeKind.Import,
                    Specifier = moduleName,
                    Index = importIndex,
                    ReferenceRange = referenceRange,
                    IsSynthetic = entry.IsSynthetic,
                    ResolutionMode = mode,
                    ResolvedModule = resolved,
                    ResolvedFileName = resolved.ResolvedFileName,
                    ResolvedPath = resolved.ResolvedPath,
                    IsResolved = true,
                    ExcludedByOptions = !shouldAddFile,
                    AddedToProgram = shouldAddFile,
                };
                data.Edges.Add(edge);
                if (shouldAddFile)
                {
                    data.SubTasks.Add(new GraphTask
                    {
                        NormalizedFilePath = resolved.ResolvedFileName,
                        Path = resolved.ResolvedPath,
                        IncreaseDepth = isFromNodeModulesSearch,
                        ElideOnDepth = isJsFileFromNodeModules,
                        PackageId = resolved.PackageId,
                        IncludeEdge = edge,
                        ReferenceSourceFile = entry.IsSynthetic ? null : file,
                    });
                }
            }
        }

        private (RootedFilePath FileName, PathKey Path, ReferenceDiagnostic? Diagnostic)
            GetSourceFileFromReference(RootedFilePath fileName, string referenceText)
        {
            string diagnosticFileName = TsPathApi.NormalizeSlashes(referenceText);
            if (NativePath.IsNetworkPath(fileName.AsString()))
            {
                return (
                    default,
                    default,
                    new ReferenceDiagnostic(
                        DiagnosticMessages.NetworkPath0IsNotSupported,
                        [diagnosticFileName]));
            }

            if (fileName.HasExtension())
            {
                PathKey canonicalFileName = _caseSensitivity.PathKey(new RootedPath(fileName.AsString()));
                if (!_allowNonTsExtensions && !IsSupportedExtension(canonicalFileName))
                {
                    if (canonicalFileName.HasJSFileExtension())
                    {
                        return (
                            default,
                            default,
                            new ReferenceDiagnostic(
                                DiagnosticMessages.File0IsAJavaScriptFileDidYouMeanToEnableTheAllowJsOption,
                                [diagnosticFileName]));
                    }

                    return (
                        default,
                        default,
                        new ReferenceDiagnostic(
                            DiagnosticMessages.File0HasAnUnsupportedExtensionTheOnlySupportedExtensionsAre1,
                            [diagnosticFileName, SupportedExtensionList()]));
                }

                if (!_fs.FileExists(fileName))
                {
                    return (
                        default,
                        default,
                        new ReferenceDiagnostic(DiagnosticMessages.File0NotFound, [diagnosticFileName]));
                }

                return (fileName, canonicalFileName, null);
            }

            if (_allowNonTsExtensions && _fs.FileExists(fileName))
            {
                return (
                    fileName,
                    _caseSensitivity.PathKey(new RootedPath(fileName.AsString())),
                    null);
            }

            if (_allowNonTsExtensions)
            {
                return (
                    default,
                    default,
                    new ReferenceDiagnostic(DiagnosticMessages.File0NotFound, [diagnosticFileName]));
            }

            foreach (string extension in _supportedExtensions[0])
            {
                RootedFilePath candidate = fileName.AppendSuffix(extension);
                if (_fs.FileExists(candidate))
                {
                    return (
                        candidate,
                        _caseSensitivity.PathKey(new RootedPath(candidate.AsString())),
                        null);
                }
            }

            return (
                default,
                default,
                new ReferenceDiagnostic(
                    DiagnosticMessages.CouldNotResolveThePath0WithTheExtensionsColon1,
                    [diagnosticFileName, SupportedExtensionList()]));
        }

        private bool IsSupportedExtension(PathKey canonicalFileName)
        {
            foreach (string[] group in _supportedExtensionsWithJson)
            {
                if (canonicalFileName.ExtensionIsOneOf(group))
                {
                    return true;
                }
            }

            return false;
        }

        private string SupportedExtensionList()
        {
            return "'" + string.Join("', '", SupportedExtensions.Flatten(_supportedExtensions)) + "'";
        }

        private void CollectTasks(
            IEnumerable<GraphTask> tasks,
            Dictionary<PathKey, RootedFilePath> seen)
        {
            foreach (GraphTask task in tasks)
            {
                _cancellationToken.ThrowIfCancellationRequested();
                if (!task.Loaded)
                {
                    continue;
                }

                if (task.FailedLookup)
                {
                    if (task.FailedLookupDiagnostic is not null)
                    {
                        _processingDiagnostics.Add(task.FailedLookupDiagnostic);
                    }

                    _missingFiles.Add(task.Path);
                    continue;
                }

                if (task.RedirectTarget is not null)
                {
                    if (!seen.ContainsKey(task.Path))
                    {
                        seen.Add(task.Path, task.NormalizedFilePath);
                    }

                    CollectTasks([task.RedirectTarget], seen);
                    continue;
                }

                GraphTaskData data = task.Data!;
                if (seen.TryGetValue(task.Path, out RootedFilePath checkedName))
                {
                    if (data.File is not null &&
                        !string.Equals(
                            checkedName.AsString(),
                            task.NormalizedFilePath.AsString(),
                            StringComparison.Ordinal))
                    {
                        RecordDuplicateSpelling(task.Path, checkedName, task.NormalizedFilePath);
                    }

                    continue;
                }

                seen.Add(task.Path, task.NormalizedFilePath);
                if (_tasksSeenByNameIgnoreCase is not null)
                {
                    PathKey caseInsensitivePath = task.Path.CaseInsensitiveKey();
                    if (_tasksSeenByNameIgnoreCase.TryGetValue(
                        caseInsensitivePath,
                        out (PathKey Path, RootedFilePath FileName) existingCasing))
                    {
                        if (!string.Equals(
                            existingCasing.FileName.AsString(),
                            task.NormalizedFilePath.AsString(),
                            StringComparison.Ordinal))
                        {
                            RecordDuplicateSpelling(
                                existingCasing.Path,
                                existingCasing.FileName,
                                task.NormalizedFilePath);
                        }
                    }
                    else
                    {
                        _tasksSeenByNameIgnoreCase.Add(
                            caseInsensitivePath,
                            (task.Path, task.NormalizedFilePath));
                    }
                }

                if (data.PackageId.Name.Length != 0 &&
                    !_options.DeduplicatePackages.IsFalse() &&
                    _packageIdToNode.TryGetValue(data.PackageId, out ProgramGraphNode? existingPackageNode))
                {
                    _filesByPath[data.Path] = existingPackageNode;
                    if (!_redirectTargets.TryGetValue(existingPackageNode.PathKey, out List<RootedFilePath>? targets))
                    {
                        targets = new List<RootedFilePath>();
                        _redirectTargets.Add(existingPackageNode.PathKey, targets);
                    }

                    targets.Add(task.NormalizedFilePath);
                    continue;
                }

                ProgramGraphNode? node = null;
                if (data.File is not null)
                {
                    node = new ProgramGraphNode
                    {
                        FileName = data.NormalizedFilePath,
                        PathKey = data.Path,
                        SourceFile = data.File,
                        IsLibFile = task.IsLibFile,
                        IsDefaultLib = task.IsDefaultLib,
                        LibIndex = task.LibIndex,
                        Edges = data.Edges.ToArray(),
                    };
                    if (data.PackageId.Name.Length != 0 &&
                        !_options.DeduplicatePackages.IsFalse())
                    {
                        _packageIdToNode[data.PackageId] = node;
                    }
                }

                if (data.SubTasks.Count != 0)
                {
                    CollectTasks(data.SubTasks, seen);
                }

                if (task.IsAutomaticTypeDirective)
                {
                    _typeResolutions[data.Path] = data.TypeResolutions;
                    _processingDiagnostics.AddRange(data.ProcessingDiagnostics);
                    continue;
                }

                _processingDiagnostics.AddRange(data.ProcessingDiagnostics);
                if (data.File is null)
                {
                    _missingFiles.Add(data.Path);
                    continue;
                }

                node ??= new ProgramGraphNode
                {
                    FileName = data.NormalizedFilePath,
                    PathKey = data.Path,
                    SourceFile = data.File,
                    IsLibFile = task.IsLibFile,
                    IsDefaultLib = task.IsDefaultLib,
                    LibIndex = task.LibIndex,
                    Edges = data.Edges.ToArray(),
                };

                if (task.IsLibFile)
                {
                    _libNodes.Add(node);
                }
                else
                {
                    _userNodes.Add(node);
                }

                _filesByPath[data.Path] = node;
                _resolvedModules[data.Path] = data.ResolvedModules;
                _typeResolutions[data.Path] = data.TypeResolutions;
            }
        }

        private void RecordDuplicateSpelling(
            PathKey canonicalPath,
            RootedFilePath canonicalFileName,
            RootedFilePath duplicateFileName)
        {
            if (!_recordedDuplicateSpellings.Add(
                (canonicalPath, duplicateFileName.AsString())))
            {
                return;
            }

            _duplicateFileSpellings.Add(
                new KeyValuePair<RootedFilePath, RootedFilePath>(
                    canonicalFileName,
                    duplicateFileName));
        }

        private ProgramGraphNode[] SortLibraryNodes(List<ProgramGraphNode> libNodes)
        {
            if (libNodes.Count < 2)
            {
                return libNodes.ToArray();
            }

            return libNodes
                .Select((node, originalIndex) => new
                {
                    Node = node,
                    OriginalIndex = originalIndex,
                    Priority = GetDefaultLibFilePriority(node),
                })
                .OrderBy(item => item.Priority)
                .ThenBy(item => item.OriginalIndex)
                .Select(item => item.Node)
                .ToArray();
        }

        private int GetDefaultLibFilePriority(ProgramGraphNode node)
        {
            (RelativePath relative, bool ok) = node.FileName.RelativeTo(_defaultLibraryPath);
            if (ok && relative.AsString().Length != 0)
            {
                string baseName = node.FileName.BaseName();
                if (string.Equals(baseName, "lib.d.ts", StringComparison.Ordinal) ||
                    string.Equals(baseName, "lib.es6.d.ts", StringComparison.Ordinal))
                {
                    return 0;
                }

                string name = baseName;
                if (name.StartsWith("lib.", StringComparison.Ordinal))
                {
                    name = name["lib.".Length..];
                }

                if (name.EndsWith(".d.ts", StringComparison.Ordinal))
                {
                    name = name[..^".d.ts".Length];
                }

                int index = Array.IndexOf(OptionMetadata.Libs, name);
                if (index != -1)
                {
                    return index + 1;
                }
            }

            return OptionMetadata.Libs.Length + 2;
        }

        private void LinkEdges(ProgramGraphNode[] allFiles)
        {
            foreach (ProgramGraphNode node in allFiles)
            {
                foreach (ProgramGraphEdge edge in node.Edges)
                {
                    edge.Source = node;
                    edge.Target = edge.AddedToProgram &&
                        _filesByPath.TryGetValue(GetEdgeTargetPath(edge), out ProgramGraphNode? target)
                            ? target
                            : null;
                }

                node.Dependencies = node.Edges
                    .Where(static edge => edge.Target is not null)
                    .ToArray();
            }

            foreach (ProgramGraphEdge edge in _rootEdges)
            {
                edge.Target = edge.AddedToProgram &&
                    _filesByPath.TryGetValue(GetEdgeTargetPath(edge), out ProgramGraphNode? target)
                        ? target
                        : null;
            }

            foreach (ProgramGraphEdge edge in _libraryRootEdges)
            {
                edge.Target = edge.AddedToProgram &&
                    _filesByPath.TryGetValue(GetEdgeTargetPath(edge), out ProgramGraphNode? target)
                        ? target
                        : null;
            }

            foreach (ProgramGraphEdge edge in _automaticTypeDirectiveEdges)
            {
                edge.Target = edge.AddedToProgram &&
                    _filesByPath.TryGetValue(GetEdgeTargetPath(edge), out ProgramGraphNode? target)
                        ? target
                        : null;
            }
        }

        private static PathKey GetEdgeTargetPath(ProgramGraphEdge edge)
        {
            return edge.TargetPathKey.Value.Length != 0
                ? edge.TargetPathKey
                : edge.ResolvedPath;
        }

        private ProgramGraphNode[] CollectRootNodes()
        {
            var result = new List<ProgramGraphNode>(_rootEdges.Count);
            var seen = new HashSet<ProgramGraphNode>(ReferenceEqualityComparer.Instance);
            foreach (ProgramGraphEdge edge in _rootEdges)
            {
                if (edge.Target is not null && seen.Add(edge.Target))
                {
                    result.Add(edge.Target);
                }
            }

            return result.ToArray();
        }

        private static (ProgramGraphCycle[] Cycles, ProgramGraphNode[] DependencyOrder)
            AnalyzeGraph(ProgramGraphNode[] files)
        {
            int count = files.Length;
            var adjacency = new HashSet<int>[count];
            for (int index = 0; index < count; index++)
            {
                adjacency[index] = new HashSet<int>();
                foreach (ProgramGraphEdge edge in files[index].Dependencies)
                {
                    if (edge.Target is not null)
                    {
                        adjacency[index].Add(edge.Target.ProgramIndex);
                    }
                }
            }

            var discovery = new int[count];
            var lowLink = new int[count];
            var onStack = new bool[count];
            var componentOf = new int[count];
            Array.Fill(discovery, -1);
            Array.Fill(componentOf, -1);
            var stack = new System.Collections.Generic.Stack<int>(count);
            var componentMembers = new List<int>();
            int nextDiscovery = 0;

            void Visit(int vertex)
            {
                discovery[vertex] = nextDiscovery;
                lowLink[vertex] = nextDiscovery;
                nextDiscovery++;
                stack.Push(vertex);
                onStack[vertex] = true;

                foreach (int target in adjacency[vertex].Order())
                {
                    if (discovery[target] == -1)
                    {
                        Visit(target);
                        lowLink[vertex] = Math.Min(lowLink[vertex], lowLink[target]);
                    }
                    else if (onStack[target])
                    {
                        lowLink[vertex] = Math.Min(lowLink[vertex], discovery[target]);
                    }
                }

                if (lowLink[vertex] != discovery[vertex])
                {
                    return;
                }

                int component = componentMembers.Count;
                while (true)
                {
                    int member = stack.Pop();
                    onStack[member] = false;
                    componentOf[member] = component;
                    componentMembers.Add(member);
                    if (member == vertex)
                    {
                        break;
                    }
                }
            }

            for (int vertex = 0; vertex < count; vertex++)
            {
                if (discovery[vertex] == -1)
                {
                    Visit(vertex);
                }
            }

            int componentCount = componentMembers.Count;
            var membersByComponent = new List<int>[componentCount];
            var minimumIndex = new int[componentCount];
            var cyclicComponent = new bool[componentCount];
            for (int component = 0; component < componentCount; component++)
            {
                membersByComponent[component] = new List<int>();
                minimumIndex[component] = int.MaxValue;
            }

            for (int vertex = 0; vertex < count; vertex++)
            {
                int component = componentOf[vertex];
                membersByComponent[component].Add(vertex);
                minimumIndex[component] = Math.Min(minimumIndex[component], vertex);
                if (adjacency[vertex].Contains(vertex))
                {
                    cyclicComponent[component] = true;
                }
            }

            for (int component = 0; component < componentCount; component++)
            {
                if (membersByComponent[component].Count > 1)
                {
                    cyclicComponent[component] = true;
                }

                membersByComponent[component].Sort();
            }

            var cyclicComponents = new List<int>();
            for (int component = 0; component < componentCount; component++)
            {
                if (cyclicComponent[component])
                {
                    cyclicComponents.Add(component);
                }
            }

            cyclicComponents.Sort((left, right) => minimumIndex[left].CompareTo(minimumIndex[right]));
            var cycles = new ProgramGraphCycle[cyclicComponents.Count];
            var cycleIndexByComponent = new int[componentCount];
            Array.Fill(cycleIndexByComponent, -1);
            for (int index = 0; index < cyclicComponents.Count; index++)
            {
                int component = cyclicComponents[index];
                cycleIndexByComponent[component] = index;
                ProgramGraphNode[] nodes = membersByComponent[component]
                    .Select(vertex => files[vertex])
                    .ToArray();
                cycles[index] = new ProgramGraphCycle
                {
                    Index = index,
                    Nodes = nodes,
                    Edges = Array.Empty<ProgramGraphEdge>(),
                };
            }

            var cycleEdges = new List<ProgramGraphEdge>[cycles.Length];
            for (int index = 0; index < cycles.Length; index++)
            {
                cycleEdges[index] = new List<ProgramGraphEdge>();
            }

            foreach (ProgramGraphNode node in files)
            {
                int sourceComponent = componentOf[node.ProgramIndex];
                int cycleIndex = cycleIndexByComponent[sourceComponent];
                node.IsInCycle = cycleIndex >= 0;
                node.CycleIndex = cycleIndex;
                foreach (ProgramGraphEdge edge in node.Edges)
                {
                    bool isCycleEdge = false;
                    if (edge.Target is not null && edge.AddedToProgram)
                    {
                        int targetComponent = componentOf[edge.Target.ProgramIndex];
                        if (targetComponent == sourceComponent && cyclicComponent[sourceComponent])
                        {
                            isCycleEdge = true;
                            cycleEdges[cycleIndex].Add(edge);
                        }
                    }

                    edge.IsCycle = isCycleEdge;
                }
            }

            for (int index = 0; index < cycles.Length; index++)
            {
                ProgramGraphCycle cycle = cycles[index];
                cycles[index] = new ProgramGraphCycle
                {
                    Index = cycle.Index,
                    Nodes = cycle.Nodes,
                    Edges = cycleEdges[index].ToArray(),
                };
            }

            var componentDependencies = new HashSet<int>[componentCount];
            for (int component = 0; component < componentCount; component++)
            {
                componentDependencies[component] = new HashSet<int>();
            }

            for (int vertex = 0; vertex < count; vertex++)
            {
                int sourceComponent = componentOf[vertex];
                foreach (int target in adjacency[vertex])
                {
                    int targetComponent = componentOf[target];
                    if (targetComponent != sourceComponent)
                    {
                        componentDependencies[sourceComponent].Add(targetComponent);
                    }
                }
            }

            var componentOrder = Enumerable.Range(0, componentCount)
                .OrderBy(component => minimumIndex[component])
                .ToArray();
            var emitted = new bool[componentCount];
            var dependencyOrder = new List<ProgramGraphNode>(count);

            void EmitComponent(int component)
            {
                if (emitted[component])
                {
                    return;
                }

                emitted[component] = true;
                foreach (int dependency in componentDependencies[component].OrderBy(value => minimumIndex[value]))
                {
                    EmitComponent(dependency);
                }

                foreach (int vertex in membersByComponent[component])
                {
                    dependencyOrder.Add(files[vertex]);
                }
            }

            foreach (int component in componentOrder)
            {
                EmitComponent(component);
            }

            return (cycles, dependencyOrder.ToArray());
        }

        private Diagnostic CreateIncludeDiagnostic(GraphTask task, Message message, string[] args)
        {
            if (!task.IsLibFile &&
                task.ReferenceSourceFile is not null &&
                task.IncludeEdge is { IsSynthetic: false } edge &&
                edge.ReferenceRange.Pos >= 0)
            {
                return FileDiagnostic(task.ReferenceSourceFile, edge.ReferenceRange, message, args);
            }

            return CompilerDiagnostic(message, args);
        }

        private static Diagnostic CompilerDiagnostic(Message message, string[] args)
        {
            return AstApi.NewCompilerDiagnostic(message, ToObjects(args));
        }

        private static Diagnostic FileDiagnostic(
            SourceFile file,
            TextRange range,
            Message message,
            string[] args)
        {
            return AstApi.NewDiagnostic(file, range, message, ToObjects(args));
        }

        private static object?[] ToObjects(string[] args)
        {
            var result = new object?[args.Length];
            for (int index = 0; index < args.Length; index++)
            {
                result[index] = args[index];
            }

            return result;
        }

        private static bool ContainsOrdinal(string[]? values, string value)
        {
            if (values is null)
            {
                return false;
            }

            for (int index = 0; index < values.Length; index++)
            {
                if (string.Equals(values[index], value, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
