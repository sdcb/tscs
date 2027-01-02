// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Upstream sources: .reference/TypeScript/tsc/internal/compiler/projectreferenceparser.go,
// .reference/TypeScript/tsc/internal/compiler/projectreferencefilemapper.go,
// .reference/TypeScript/tsc/internal/compiler/projectreferencedtsfakinghost.go,
// .reference/TypeScript/tsc/internal/tsoptions/parsedcommandline.go
// (ParseInputOutputNames), .reference/TypeScript/tsc/internal/outputpaths/commonsourcedirectory.go,
// and .reference/TypeScript/tsc/internal/compiler/program.go (verifyProjectReferences).
// English documentation is part of the TypeScriptCS port.

using TypeScriptCS.Ast;
using TypeScriptCS.Compiler.Emit;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Incremental;
using TypeScriptCS.Module;
using TypeScriptCS.TsOptions.Config;
using TypeScriptCS.TsOptions.Projects;
using TypeScriptCS.TsPath;
using TypeScriptCS.Vfs;
using AstApi = TypeScriptCS.Ast.Ast;
using TsPathApi = TypeScriptCS.TsPath.TsPath;
using VfsFileInfo = TypeScriptCS.Vfs.FileInfo;

namespace TypeScriptCS.Compiler.Graph;

/// <summary>Adapts a parsed referenced project config to the module resolver contract.</summary>
internal sealed class GraphResolvedProjectReference : ResolvedProjectReference
{
    internal GraphResolvedProjectReference(ParsedProjectCommandLine configuration)
    {
        Configuration = configuration;
    }

    internal ParsedProjectCommandLine Configuration { get; }

    public RootedFilePath ConfigName() => Configuration.ConfigName();

    public CompilerOptions? CompilerOptions() => Configuration.CompilerOptions();
}

/// <summary>Maps one referenced project source file to its declaration output and owning config.</summary>
internal sealed class SourceOutputAndProjectReference
{
    internal RootedFilePath Source { get; init; }

    internal PathKey SourcePath { get; init; }

    internal RootedFilePath OutputDts { get; init; }

    internal PathKey OutputDtsPath { get; init; }

    internal required ParsedProjectCommandLine Resolved { get; init; }
}

/// <summary>
/// Ports the upstream project-reference parse task graph, config-to-reference
/// mapper, source/output redirect tables, and validation checks.
/// </summary>
internal sealed class ProjectReferenceMapper
{
    private sealed class ParseTask
    {
        internal required RootedFilePath ConfigName { get; init; }

        internal required PathKey Path { get; init; }

        internal ParsedProjectCommandLine? Resolved { get; set; }

        internal Dictionary<PathKey, SourceOutputAndProjectReference> SourceReferences { get; } = new();

        internal Dictionary<PathKey, SourceOutputAndProjectReference> OutputReferences { get; } = new();

        internal List<ParseTask> SubTasks { get; } = new();
    }

    private readonly ParsedProjectCommandLine _rootConfig;
    private readonly FS _fs;
    private readonly CaseSensitivity _caseSensitivity;
    private readonly CancellationToken _cancellationToken;
    private readonly bool _useSourceOfProjectReference;
    private readonly List<ParseTask> _rootTasks = new();
    private readonly Dictionary<PathKey, ParseTask> _tasksByPath = new();
    private readonly Dictionary<PathKey, ParsedProjectCommandLine?> _configToProjectReference = new();
    private readonly Dictionary<PathKey, PathKey[]> _referencesInConfigFile = new();
    private readonly Dictionary<PathKey, SourceOutputAndProjectReference> _sourceToProjectReference = new();
    private readonly Dictionary<PathKey, SourceOutputAndProjectReference> _outputDtsToProjectReference = new();
    private readonly HashSet<PathKey> _dtsDirectories = new();

    private ProjectReferenceMapper(
        ParsedProjectCommandLine rootConfig,
        FS fs,
        bool useSourceOfProjectReference,
        CancellationToken cancellationToken)
    {
        _rootConfig = rootConfig;
        _fs = fs;
        _caseSensitivity = fs.CaseSensitivity();
        _cancellationToken = cancellationToken;
        _useSourceOfProjectReference = useSourceOfProjectReference &&
            !rootConfig.CompilerOptions().DisableSourceOfProjectReferenceRedirect.IsTrue();
    }

    internal static ProjectReferenceMapper Create(
        ParsedProjectCommandLine rootConfig,
        FS fs,
        bool useSourceOfProjectReference,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(rootConfig);
        ArgumentNullException.ThrowIfNull(fs);
        var mapper = new ProjectReferenceMapper(
            rootConfig,
            fs,
            useSourceOfProjectReference,
            cancellationToken);
        mapper.ParseAndInitialize();
        return mapper;
    }

    internal bool UseSourceOfProjectReference => _useSourceOfProjectReference;

    internal IReadOnlyDictionary<PathKey, ParsedProjectCommandLine?> ConfigToProjectReference =>
        _configToProjectReference;

    internal IReadOnlyDictionary<PathKey, PathKey[]> ReferencesInConfigFile =>
        _referencesInConfigFile;

    internal IReadOnlyDictionary<PathKey, SourceOutputAndProjectReference> SourceToProjectReferenceMap =>
        _sourceToProjectReference;

    internal IReadOnlyDictionary<PathKey, SourceOutputAndProjectReference> OutputDtsToProjectReferenceMap =>
        _outputDtsToProjectReference;

    internal IReadOnlySet<PathKey> DtsDirectories => _dtsDirectories;

    private PathKey RootConfigPath()
        => _rootConfig.ConfigFile?.SourceFile.PathKey ?? default;

    private void ParseAndInitialize()
    {
        RootedFilePath[] references = _rootConfig.ResolvedProjectReferencePaths() ?? Array.Empty<RootedFilePath>();
        foreach (RootedFilePath reference in references)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            _rootTasks.Add(CreateTask(reference));
        }

        var seen = new HashSet<ParseTask>(ReferenceEqualityComparer.Instance);
        _referencesInConfigFile[RootConfigPath()] = InitializeMapperWorker(_rootTasks, seen);
    }

    private ParseTask CreateTask(RootedFilePath configName)
    {
        _cancellationToken.ThrowIfCancellationRequested();
        PathKey path = _caseSensitivity.PathKey(new RootedPath(configName.AsString()));
        if (_tasksByPath.TryGetValue(path, out ParseTask? existing))
        {
            return existing;
        }

        var task = new ParseTask { ConfigName = configName, Path = path };
        _tasksByPath.Add(path, task);
        var host = new DefaultParseConfigHost(_fs);
        (ParsedProjectCommandLine? resolved, _) =
            ProjectLoader.GetParsedCommandLineOfConfigFilePath(configName, path, host);
        task.Resolved = resolved;
        if (resolved is null)
        {
            return task;
        }

        ParseInputOutputNames(resolved, task);
        RootedFilePath[]? subReferences = resolved.ResolvedProjectReferencePaths();
        if (subReferences is not null)
        {
            foreach (RootedFilePath subReference in subReferences)
            {
                _cancellationToken.ThrowIfCancellationRequested();
                task.SubTasks.Add(CreateTask(subReference));
            }
        }

        return task;
    }

    private void ParseInputOutputNames(ParsedProjectCommandLine config, ParseTask task)
    {
        CompilerOptions options = config.CompilerOptions();
        RootedDirectoryPath commonSourceDirectory = GetCommonSourceDirectory(config);
        foreach (RootedFilePath fileName in config.FileNames())
        {
            RootedFilePath outputDts = default;
            if (!fileName.IsDeclarationFile() &&
                !fileName.ExtensionIs(TsPathApi.ExtensionJson))
            {
                outputDts = GetOutputDeclarationFileNameWorker(
                    fileName,
                    options,
                    commonSourceDirectory,
                    config.CaseSensitivity);
            }

            var reference = new SourceOutputAndProjectReference
            {
                Source = fileName,
                SourcePath = config.CaseSensitivity.PathKey(fileName.AsPath()),
                OutputDts = outputDts,
                OutputDtsPath = outputDts.Value.Length != 0
                    ? config.CaseSensitivity.PathKey(outputDts.AsPath())
                    : default,
                Resolved = config,
            };
            if (outputDts.Value.Length != 0)
            {
                task.OutputReferences[reference.OutputDtsPath] = reference;
            }

            task.SourceReferences[reference.SourcePath] = reference;
        }
    }

    private static RootedDirectoryPath GetCommonSourceDirectory(ParsedProjectCommandLine config)
    {
        CompilerOptions options = config.CompilerOptions();
        if (options.RootDir.Value.Length != 0)
        {
            return options.RootDir;
        }

        if (options.ConfigFilePath.Value.Length != 0)
        {
            return options.ConfigFilePath.Directory();
        }

        var files = new List<RootedFilePath>();
        foreach (RootedFilePath fileName in config.FileNames())
        {
            if (!(options.NoEmitForJsFiles.IsTrue() && fileName.HasJSFileExtension()) &&
                !fileName.IsDeclarationFile())
            {
                files.Add(fileName);
            }
        }

        return config.CaseSensitivity.CommonDirectoryOfFiles(files);
    }

    private static RootedFilePath GetOutputDeclarationFileNameWorker(
        RootedFilePath inputFileName,
        CompilerOptions options,
        RootedDirectoryPath commonSourceDirectory,
        CaseSensitivity caseSensitivity)
    {
        RootedDirectoryPath outputDirectory = options.DeclarationDir.Value.Length != 0
            ? options.DeclarationDir
            : options.OutDir;
        RootedFilePath path = outputDirectory.Value.Length != 0
            ? OutputPathsCalculator.GetSourceFileNameInNewDir(
                inputFileName,
                outputDirectory,
                commonSourceDirectory,
                caseSensitivity)
            : inputFileName;
        return ChangeToDeclarationExtension(path);
    }

    private static RootedFilePath ChangeToDeclarationExtension(RootedFilePath path)
    {
        FileNameStem pathWithoutExtension = path.RemoveFileExtension();
        if (string.Equals(
            pathWithoutExtension.AsString(),
            path.AsString(),
            StringComparison.Ordinal))
        {
            string extension = path.AnyExtension(null, CaseSensitivity.CaseSensitive);
            if (extension.Length != 0)
            {
                pathWithoutExtension = path.RemoveExtension(extension);
            }
        }

        return pathWithoutExtension.AppendSuffix(path.DeclarationEmitExtension());
    }

    private PathKey[] InitializeMapperWorker(
        List<ParseTask> tasks,
        HashSet<ParseTask> seen)
    {
        if (tasks.Count == 0)
        {
            return Array.Empty<PathKey>();
        }

        var results = new List<PathKey>(tasks.Count);
        foreach (ParseTask task in tasks)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            results.Add(task.Path);
            if (!seen.Add(task))
            {
                continue;
            }

            _configToProjectReference[task.Path] = task.Resolved;
            if (task.Resolved is not null &&
                !ReferenceEquals(_rootConfig.ConfigFile, task.Resolved.ConfigFile))
            {
                foreach (KeyValuePair<PathKey, SourceOutputAndProjectReference> entry in task.SourceReferences)
                {
                    _sourceToProjectReference[entry.Key] = entry.Value;
                }

                foreach (KeyValuePair<PathKey, SourceOutputAndProjectReference> entry in task.OutputReferences)
                {
                    _outputDtsToProjectReference[entry.Key] = entry.Value;
                }

                if (_useSourceOfProjectReference)
                {
                    RootedDirectoryPath declarationDirectory = task.Resolved.CompilerOptions().DeclarationDir;
                    if (declarationDirectory.Value.Length == 0)
                    {
                        declarationDirectory = task.Resolved.CompilerOptions().OutDir;
                    }

                    if (declarationDirectory.Value.Length != 0)
                    {
                        _dtsDirectories.Add(_caseSensitivity.PathKey(declarationDirectory.AsPath()));
                    }
                }
            }

            PathKey[] referencesInConfig = InitializeMapperWorker(task.SubTasks, seen);
            _referencesInConfigFile[task.Path] = referencesInConfig;
        }

        return results.ToArray();
    }

    internal (RootedFilePath FileName, PathKey Path) GetParseFileRedirect(
        RootedFilePath fileName,
        PathKey path)
    {
        if (_useSourceOfProjectReference)
        {
            SourceOutputAndProjectReference? source = GetProjectReferenceFromOutputDts(path);
            if (source is not null)
            {
                return (source.Source, source.SourcePath);
            }
        }
        else
        {
            SourceOutputAndProjectReference? output = GetProjectReferenceFromSource(path);
            if (output is not null && output.OutputDts.Value.Length != 0)
            {
                return (output.OutputDts, output.OutputDtsPath);
            }
        }

        return (default, default);
    }

    internal (ParsedProjectCommandLine? Redirect, RootedFilePath FileName) GetRedirectForResolution(
        RootedFilePath fileName,
        PathKey path)
    {
        SourceOutputAndProjectReference? output = GetProjectReferenceFromSource(path);
        if (output is not null)
        {
            return (output.Resolved, output.Source);
        }

        SourceOutputAndProjectReference? fromDts = GetProjectReferenceFromOutputDts(path);
        if (fromDts is not null)
        {
            return (fromDts.Resolved, fromDts.Source);
        }

        return (null, fileName);
    }

    internal ParsedProjectCommandLine? GetRedirectParsedCommandLineForResolution(
        RootedFilePath fileName,
        PathKey path)
        => GetRedirectForResolution(fileName, path).Redirect;

    internal CompilerOptions GetCompilerOptionsForFile(RootedFilePath fileName, PathKey path)
    {
        (ParsedProjectCommandLine? redirect, _) = GetRedirectForResolution(fileName, path);
        return redirect?.CompilerOptions() ?? _rootConfig.CompilerOptions();
    }

    private SourceOutputAndProjectReference? GetProjectReferenceFromSource(PathKey path)
        => _sourceToProjectReference.TryGetValue(path, out SourceOutputAndProjectReference? output)
            ? output
            : null;

    private SourceOutputAndProjectReference? GetProjectReferenceFromOutputDts(PathKey path)
        => _outputDtsToProjectReference.TryGetValue(path, out SourceOutputAndProjectReference? output)
            ? output
            : null;

    internal ParsedProjectCommandLine?[] GetResolvedProjectReferences()
    {
        if (!_referencesInConfigFile.TryGetValue(RootConfigPath(), out PathKey[]? references))
        {
            return Array.Empty<ParsedProjectCommandLine?>();
        }

        var result = new ParsedProjectCommandLine?[references.Length];
        for (int index = 0; index < references.Length; index++)
        {
            _configToProjectReference.TryGetValue(references[index], out ParsedProjectCommandLine? config);
            result[index] = config;
        }

        return result;
    }

    internal ParsedProjectCommandLine? GetResolvedReferenceFor(PathKey path)
    {
        _configToProjectReference.TryGetValue(path, out ParsedProjectCommandLine? config);
        return config;
    }

    internal bool RangeResolvedProjectReference(
        Func<PathKey, ParsedProjectCommandLine?, ParsedProjectCommandLine, int, bool> callback)
    {
        if (_rootConfig.ProjectReferences() is not { Length: > 0 })
        {
            return false;
        }

        var seenReferences = new HashSet<PathKey>();
        PathKey rootConfigPath = RootConfigPath();
        seenReferences.Add(rootConfigPath);
        PathKey[]? references = _referencesInConfigFile.TryGetValue(rootConfigPath, out PathKey[]? found)
            ? found
            : null;
        return RangeResolvedReferenceWorker(
            references ?? Array.Empty<PathKey>(),
            callback,
            _rootConfig,
            seenReferences);
    }

    internal bool RangeResolvedProjectReferenceInChildConfig(
        ParsedProjectCommandLine? childConfig,
        Func<PathKey, ParsedProjectCommandLine?, ParsedProjectCommandLine, int, bool> callback)
    {
        if (childConfig?.ConfigFile is null)
        {
            return false;
        }

        var seenReferences = new HashSet<PathKey>();
        PathKey childPath = childConfig.ConfigFile.SourceFile.PathKey;
        seenReferences.Add(childPath);
        PathKey[]? references = _referencesInConfigFile.TryGetValue(childPath, out PathKey[]? found)
            ? found
            : null;
        return RangeResolvedReferenceWorker(
            references ?? Array.Empty<PathKey>(),
            callback,
            _rootConfig,
            seenReferences);
    }

    private bool RangeResolvedReferenceWorker(
        PathKey[] references,
        Func<PathKey, ParsedProjectCommandLine?, ParsedProjectCommandLine, int, bool> callback,
        ParsedProjectCommandLine parent,
        HashSet<PathKey> seenReferences)
    {
        for (int index = 0; index < references.Length; index++)
        {
            PathKey path = references[index];
            if (!seenReferences.Add(path))
            {
                continue;
            }

            _configToProjectReference.TryGetValue(path, out ParsedProjectCommandLine? config);
            if (!callback(path, config, parent, index))
            {
                return false;
            }

            if (_referencesInConfigFile.TryGetValue(path, out PathKey[]? childReferences) &&
                !RangeResolvedReferenceWorker(
                    childReferences,
                    callback,
                    config ?? parent,
                    seenReferences))
            {
                return false;
            }
        }

        return true;
    }

    internal Diagnostic[] VerifyProjectReferences()
    {
        var diagnostics = new List<Diagnostic>();
        string buildInfoFileName = _rootConfig.CompilerOptions().SuppressOutputPathCheck.IsTrue()
            ? string.Empty
            : BuildInfoPersistence.GetBuildInfoFileName(_rootConfig).AsString();

        void CreateDiagnosticForReference(
            ParsedProjectCommandLine parent,
            int index,
            Message message,
            params object?[] args)
        {
            Diagnostic? diagnostic = ProjectSyntax.CreateDiagnosticAtReferenceSyntax(
                parent,
                index,
                message,
                args);
            diagnostics.Add(diagnostic ?? AstApi.NewCompilerDiagnostic(message, args));
        }

        RangeResolvedProjectReference((_, config, parent, index) =>
        {
            ProjectReference reference = parent.ProjectReferences()![index];
            if (config is null)
            {
                CreateDiagnosticForReference(
                    parent,
                    index,
                    DiagnosticMessages.File0NotFound,
                    reference.Path.AsString());
                return true;
            }

            CompilerOptions referencedOptions = config.CompilerOptions();
            if (!referencedOptions.Composite.IsTrue() || referencedOptions.NoEmit.IsTrue())
            {
                if (parent.FileNames().Length > 0)
                {
                    if (!referencedOptions.Composite.IsTrue())
                    {
                        CreateDiagnosticForReference(
                            parent,
                            index,
                            DiagnosticMessages.ReferencedProject0MustHaveSettingCompositeColonTrue,
                            reference.Path.AsString());
                    }

                    if (referencedOptions.NoEmit.IsTrue())
                    {
                        CreateDiagnosticForReference(
                            parent,
                            index,
                            DiagnosticMessages.ReferencedProject0MayNotDisableEmit,
                            reference.Path.AsString());
                    }
                }
            }

            if (buildInfoFileName.Length != 0)
            {
                string referencedBuildInfo = BuildInfoPersistence.GetBuildInfoFileName(config).AsString();
                if (string.Equals(buildInfoFileName, referencedBuildInfo, StringComparison.Ordinal))
                {
                    CreateDiagnosticForReference(
                        parent,
                        index,
                        DiagnosticMessages.CannotWriteFile0BecauseItWillOverwriteTsbuildinfoFileGeneratedByReferencedProject1,
                        buildInfoFileName,
                        reference.Path.AsString());
                }
            }

            return true;
        });

        return diagnostics.ToArray();
    }

    internal ResolutionHost WrapResolutionHost(ResolutionHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        return _useSourceOfProjectReference && _outputDtsToProjectReference.Count != 0
            ? new ProjectReferenceDtsFakingResolutionHost(host, this, _caseSensitivity)
            : host;
    }

    internal SourceOutputAndProjectReference? GetProjectReferenceFromOutputDtsForHost(
        RootedFilePath fileName,
        PathKey path)
    {
        _ = fileName;
        return GetProjectReferenceFromOutputDts(path);
    }

    internal bool DirectoryExistsInDtsDirectories(PathKey directoryPath)
    {
        foreach (PathKey declarationDirectory in _dtsDirectories)
        {
            if (directoryPath.ContainsPath(declarationDirectory) ||
                declarationDirectory.ContainsPath(directoryPath))
            {
                return true;
            }
        }

        return false;
    }

    private sealed class ProjectReferenceDtsFakingResolutionHost : ResolutionHost
    {
        private readonly FS _fs;
        private readonly RootedDirectoryPath _currentDirectory;

        internal ProjectReferenceDtsFakingResolutionHost(
            ResolutionHost host,
            ProjectReferenceMapper mapper,
            CaseSensitivity caseSensitivity)
        {
            _fs = new ProjectReferenceDtsFakingFileSystem(host.FS(), mapper, caseSensitivity);
            _currentDirectory = host.GetCurrentDirectory();
        }

        public FS FS() => _fs;

        public RootedDirectoryPath GetCurrentDirectory() => _currentDirectory;
    }

    private sealed class ProjectReferenceDtsFakingFileSystem : FS
    {
        private readonly FS _inner;
        private readonly ProjectReferenceMapper _mapper;
        private readonly CaseSensitivity _caseSensitivity;

        internal ProjectReferenceDtsFakingFileSystem(
            FS inner,
            ProjectReferenceMapper mapper,
            CaseSensitivity caseSensitivity)
        {
            _inner = inner;
            _mapper = mapper;
            _caseSensitivity = caseSensitivity;
        }

        public CaseSensitivity CaseSensitivity() => _inner.CaseSensitivity();

        public bool FileExists(RootedFilePath path)
        {
            if (_inner.FileExists(path))
            {
                return true;
            }

            if (!path.IsDeclarationFile())
            {
                return false;
            }

            PathKey pathKey = _caseSensitivity.PathKey(new RootedPath(path.AsString()));
            SourceOutputAndProjectReference? source =
                _mapper.GetProjectReferenceFromOutputDtsForHost(path, pathKey);
            return source is not null && _inner.FileExists(source.Source);
        }

        public bool ReadFile(RootedFilePath path, out string contents)
            => _inner.ReadFile(path, out contents);

        public Exception? WriteFile(RootedFilePath path, string data)
            => throw new NotSupportedException("The project-reference faking filesystem is read-only.");

        public Exception? AppendFile(RootedFilePath path, string data)
            => throw new NotSupportedException("The project-reference faking filesystem is read-only.");

        public Exception? Remove(RootedPath path)
            => throw new NotSupportedException("The project-reference faking filesystem is read-only.");

        public Exception? Chtimes(RootedPath path, DateTimeOffset aTime, DateTimeOffset mTime)
            => throw new NotSupportedException("The project-reference faking filesystem is read-only.");

        public bool DirectoryExists(RootedDirectoryPath path)
        {
            if (_inner.DirectoryExists(path))
            {
                return true;
            }

            PathKey pathKey = _caseSensitivity.PathKey(new RootedPath(path.AsString()));
            return _mapper.DirectoryExistsInDtsDirectories(pathKey);
        }

        public Entries GetAccessibleEntries(RootedDirectoryPath path)
            => _inner.GetAccessibleEntries(path);

        public VfsFileInfo? Stat(RootedPath path) => _inner.Stat(path);

        public RootedPath Realpath(RootedPath path) => _inner.Realpath(path);
    }
}
