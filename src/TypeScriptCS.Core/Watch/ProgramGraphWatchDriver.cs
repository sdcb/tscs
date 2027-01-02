// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Sources: .reference/TypeScript/tsc/internal/execute/watcher.go,
// .reference/TypeScript/tsc/internal/execute/watchmanager/watchmanager.go,
// .reference/TypeScript/tsc/internal/execute/incremental/program.go, and
// .reference/TypeScript/tsc/internal/execute/incremental/affectedfileshandler.go.
// English documentation is part of the TypeScriptCS port.

using TypeScriptCS.Ast;
using TypeScriptCS.Collections;
using TypeScriptCS.Compiler.Graph;
using TypeScriptCS.Core;
using TypeScriptCS.Incremental;
using TypeScriptCS.TsOptions.Config;
using TypeScriptCS.TsOptions.FileDiscovery;
using TypeScriptCS.TsOptions.Projects;
using TypeScriptCS.TsPath;
using TypeScriptCS.Vfs;
using TsPathUtil = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.Watch;

/// <summary>Classifies the result of one portable watch cycle.</summary>
internal enum ProgramWatchCycleStatus : byte
{
    /// <summary>No relevant event or configuration change required a rebuild.</summary>
    NoChange = 0,

    /// <summary>A new program graph and incremental snapshot were produced.</summary>
    Rebuilt = 1,

    /// <summary>The configuration could not be parsed; the previous program was retained.</summary>
    ConfigError = 2,
}

/// <summary>Describes the paths and state produced by one watch cycle.</summary>
internal sealed class ProgramWatchCycleResult
{
    /// <summary>Gets the cycle outcome.</summary>
    internal required ProgramWatchCycleStatus Status { get; init; }

    /// <summary>Gets the active program state after the cycle.</summary>
    internal required IncrementalGraphProgram Program { get; init; }

    /// <summary>Gets the canonical paths whose content, references, or global-scope status changed.</summary>
    internal PathKey[] ChangedFiles { get; init; } = [];

    /// <summary>Gets canonical paths removed from the program compared with the previous graph.</summary>
    internal PathKey[] DeletedFiles { get; init; } = [];

    /// <summary>Gets the sorted paths collected for incremental semantic diagnostics and emit.</summary>
    internal PathKey[] AffectedFiles { get; init; } = [];

    /// <summary>Gets configuration diagnostics when <see cref="Status"/> is ConfigError.</summary>
    internal Diagnostic[] Diagnostics { get; init; } = [];

    /// <summary>Gets whether the cycle reparsed the tsconfig and extended configurations.</summary>
    internal bool ConfigReloaded { get; init; }

    /// <summary>Gets whether this cycle reconstructed the full program graph.</summary>
    internal bool FullRebuild { get; init; }

    /// <summary>Gets the build-info emission result when persistence ran in this cycle.</summary>
    internal BuildInfoEmitResult? BuildInfoEmit { get; init; }
}

/// <summary>
/// Drives watch events through real VFS reloads, production ProgramGraph
/// construction, and the existing incremental snapshot and affected-file
/// handlers. Platform event delivery is intentionally external to this type.
/// </summary>
internal sealed class ProgramGraphWatchDriver
{
    private readonly object sync = new();
    private readonly RootedFilePath configFileName;
    private readonly FS fs;
    private readonly ProgramGraphOptions graphOptions;
    private readonly Func<SourceFile, string>? computeDtsSignature;
    private readonly WatchChangeAccumulator pendingEvents = new();
    private IncrementalGraphProgram program;
    private HashSet<RootedFilePath> configFilePaths = [];
    private Dictionary<RootedFilePath, DateTimeOffset?> configMtimes = [];
    private HashSet<PathKey> seenDirectories = [];
    private bool configHasErrors;
    private int fullBuilds;

    /// <summary>Gets the build-info result produced while initializing the driver, or null when unchanged.</summary>
    internal BuildInfoEmitResult? InitialBuildInfoEmit { get; }

    /// <summary>Loads the initial graph and clears pending emit state as if it had been consumed.</summary>
    /// <param name="configFileName">Rooted path of the project tsconfig file.</param>
    /// <param name="fs">Real or virtual filesystem read on every rebuild.</param>
    /// <param name="graphOptions">Optional graph construction settings.</param>
    /// <param name="computeDtsSignature">
    /// Optional declaration signature provider. When omitted, affected-file
    /// collection uses the upstream version fallback plus a conservative
    /// reverse-reference closure.
    /// </param>
    internal ProgramGraphWatchDriver(
        RootedFilePath configFileName,
        FS fs,
        ProgramGraphOptions? graphOptions = null,
        Func<SourceFile, string>? computeDtsSignature = null)
    {
        ArgumentNullException.ThrowIfNull(fs);
        this.configFileName = configFileName;
        this.fs = fs;
        this.graphOptions = graphOptions ?? new ProgramGraphOptions();
        this.computeDtsSignature = computeDtsSignature;

        (ProgramGraph? graph, Diagnostic[] errors) = ProgramGraphLoader.TryLoadFromConfigFile(
            configFileName,
            fs,
            this.graphOptions);
        if (graph is null)
        {
            throw new InvalidOperationException(
                errors.Length != 0 ? errors[0].ToString() : "The project configuration could not be loaded.");
        }

        IncrementalGraphHost host = CreateIncrementalHost(graph, CancellationToken.None);
        program = GraphIncrementalBuilder.BuildProgram(graph, host, hashWithText: false);
        ClearPendingAffectedFiles(program.Snapshot);
        InitialBuildInfoEmit = GraphIncrementalBuilder.EmitBuildInfo(program, host);
        UpdateTrackedState(graph);
        fullBuilds = 1;
    }

    /// <summary>Gets the active incremental program and snapshot.</summary>
    internal IncrementalGraphProgram Program => program;

    /// <summary>Gets the active program graph.</summary>
    internal ProgramGraph Graph => program.Graph;

    /// <summary>Gets the active incremental snapshot.</summary>
    internal Snapshot Snapshot => program.Snapshot;

    /// <summary>Gets the filesystem observed and written by the driver.</summary>
    internal FS FileSystem => fs;

    /// <summary>Gets the tsconfig path watched by this driver.</summary>
    internal RootedFilePath ConfigFileName => configFileName;

    /// <summary>Gets the number of full graph builds, including the initial build.</summary>
    internal int FullBuilds => fullBuilds;

    /// <summary>
    /// Routes raw filesystem watch events through the existing ignore filter and
    /// last-event-wins accumulator. Overflow forces a full rebuild on the next cycle.
    /// </summary>
    internal void OnWatchEvents(IEnumerable<WatchEvent> events, bool overflow = false)
    {
        ArgumentNullException.ThrowIfNull(events);
        var accepted = new List<WatchEvent>();
        foreach (WatchEvent item in events)
        {
            if (WatchPath.ShouldIgnoreWatchPath(item.Path))
            {
                continue;
            }

            accepted.Add(item);
        }

        if (accepted.Count != 0)
        {
            pendingEvents.Accumulate(accepted);
        }

        if (overflow)
        {
            pendingEvents.ForceOverflow();
        }
    }

    /// <summary>Computes recursive and non-recursive directories required for the active program.</summary>
    internal Dictionary<RootedDirectoryPath, bool> ComputeDesiredWatchDirectories()
    {
        ProgramGraph graph = program.Graph;
        CaseSensitivity caseSensitivity = graph.CaseSensitivity;
        var desiredDirs = new Dictionary<RootedDirectoryPath, bool>();

        if (graph.CommandLine.WildcardDirectories() is { } wildcardDirectories)
        {
            foreach (KeyValuePair<RootedDirectoryPath, bool> wildcard in wildcardDirectories)
            {
                RootedDirectoryPath realDir = TsPathUtil.RootedDirectoryPathFromPath(fs.Realpath(wildcard.Key.AsPath()));
                desiredDirs[realDir] = wildcard.Value;
            }
        }

        foreach (RootedFilePath configPath in configFilePaths)
        {
            RootedDirectoryPath directory = fs.Realpath(configPath.AsPath()).Directory();
            if (!desiredDirs.ContainsKey(directory))
            {
                desiredDirs[directory] = false;
            }
        }

        Dictionary<RootedDirectoryPath, bool> resolvedDirs = WatchDesiredDirs.ResolveDesiredDirs(desiredDirs, fs);
        var coverage = new DirWatchSet(caseSensitivity);
        foreach (KeyValuePair<RootedDirectoryPath, bool> resolved in resolvedDirs)
        {
            coverage.Set(resolved.Key, resolved.Value);
        }

        var rootFiles = new HashSet<PathKey>(
            graph.CommandLine.FileNames().Select(file => caseSensitivity.PathKey(new RootedPath(file.AsString()))));
        var seenPaths = new Dictionary<PathKey, RootedPath>();
        void AddSeen(RootedPath path)
        {
            PathKey key = caseSensitivity.PathKey(path);
            seenPaths.TryAdd(key, path);
        }

        foreach (ProgramGraphNode node in graph.FilesByPath.Values)
        {
            AddSeen(new RootedPath(node.FileName.AsString()));
        }

        foreach (PathKey missing in graph.MissingFiles)
        {
            AddSeen(new RootedPath(missing.Value));
        }

        foreach (RootedFilePath rootFile in graph.CommandLine.FileNames())
        {
            AddSeen(new RootedPath(rootFile.AsString()));
        }

        foreach (RootedFilePath configPath in configFilePaths)
        {
            AddSeen(new RootedPath(configPath.AsString()));
        }

        foreach (KeyValuePair<PathKey, RootedPath> seen in seenPaths)
        {
            RootedDirectoryPath directory = seen.Value.Directory();
            if (coverage.Covered(directory))
            {
                continue;
            }

            if (graph.FilesByPath.ContainsKey(seen.Key) ||
                rootFiles.Contains(seen.Key) ||
                WatchPath.CanWatchDirectory(directory))
            {
                coverage.Set(directory, false);
            }
        }

        return WatchDesiredDirs.ResolveDesiredDirs(coverage.Dirs(), fs);
    }

    /// <summary>
    /// Processes all pending watch events. Relevant source edits, creations,
    /// deletions, directory changes, and config changes rebuild the graph from
    /// the current VFS contents and collect the incremental affected file set.
    /// </summary>
    internal ProgramWatchCycleResult ProcessPendingCycle(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (sync)
        {
            cancellationToken.ThrowIfCancellationRequested();
            (Dictionary<RootedPath, EventKind>? changedPaths, bool overflow) = pendingEvents.Drain();
            var hasEvents = changedPaths is { Count: > 0 } || overflow;
            var reloadConfig = ConfigNeedsReload(changedPaths);

            if (reloadConfig)
            {
                return RebuildFromConfiguration(cancellationToken);
            }

            if (!hasEvents)
            {
                return NoChangeResult();
            }

            Dictionary<RootedPath, EventKind>? relevant = overflow
                ? changedPaths
                : FilterRelevantChanges(changedPaths);
            if (!overflow && relevant is not { Count: > 0 })
            {
                return NoChangeResult();
            }

            // The graph-stage port has no single-file ReuseProgram fast path, so
            // every relevant event uses the upstream full-build branch while
            // preserving the previous incremental snapshot.
            ParsedProjectCommandLine reloaded = program.Graph.CommandLine.ReloadFileNamesOfParsedCommandLine(fs);
            ProgramGraph graph = ProgramGraphLoader.Load(reloaded, fs, CreateGraphOptions(cancellationToken));
            return ApplyRebuild(graph, configReloaded: false, cancellationToken);
        }
    }

    private ProgramWatchCycleResult RebuildFromConfiguration(CancellationToken cancellationToken)
    {
        var parseHost = new DefaultParseConfigHost(fs);
        (ParsedProjectCommandLine? config, Diagnostic[] errors) =
            ProjectLoader.GetParsedCommandLineOfConfigFile(configFileName, parseHost);
        Diagnostic[] diagnostics = errors.Length != 0
            ? errors
            : config?.GetConfigFileParsingDiagnostics() ?? [];
        if (config is null || diagnostics.Length != 0)
        {
            configHasErrors = true;
            return new ProgramWatchCycleResult
            {
                Status = ProgramWatchCycleStatus.ConfigError,
                Program = program,
                Diagnostics = diagnostics,
                ConfigReloaded = true,
            };
        }

        ProgramGraph graph = ProgramGraphLoader.Load(config, fs, CreateGraphOptions(cancellationToken));
        return ApplyRebuild(graph, configReloaded: true, cancellationToken);
    }

    private ProgramGraphOptions CreateGraphOptions(CancellationToken cancellationToken)
        => new()
        {
            DefaultLibraryPath = graphOptions.DefaultLibraryPath,
            TypingsLocation = graphOptions.TypingsLocation,
            ProjectName = graphOptions.ProjectName,
            CancellationToken = cancellationToken,
        };

    private ProgramWatchCycleResult ApplyRebuild(
        ProgramGraph graph,
        bool configReloaded,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IncrementalGraphProgram oldProgram = program;
        IncrementalGraphHost host = CreateIncrementalHost(graph, cancellationToken);
        IncrementalGraphProgram newProgram = GraphIncrementalBuilder.CreateProgram(
            graph,
            oldProgram,
            host,
            hashWithText: false);

        PathKey[] changedFiles = newProgram.Snapshot.ChangedFilesSet.ToSlice().ToArray();
        var deletedFiles = new List<PathKey>();
        SnapshotTransitions.ForEachDeletedFile(
            oldProgram.Snapshot.FileInfos,
            newProgram.Snapshot.FileInfos,
            (path, _) =>
            {
                deletedFiles.Add(path);
                return true;
            });

        // Declaration emit is not part of the graph stage. Without a caller
        // supplied signature provider, AffectedFilesHandler uses the upstream
        // version fallback and this driver supplements it with a conservative
        // reverse-reference closure so reference-only changes cannot miss
        // consumers.
        HashSet<PathKey> pendingBeforeHandler = newProgram.Snapshot.AffectedFilesPendingEmit.Keys().ToHashSet();
        GraphIncrementalBuilder.CollectAffectedFiles(
            newProgram,
            computeDtsSignature ?? (static _ => string.Empty),
            cancellationToken);

        var affectedSet = new HashSet<PathKey>(newProgram.Snapshot.AffectedFilesPendingEmit.Keys());
        affectedSet.UnionWith(pendingBeforeHandler);
        if (computeDtsSignature is null)
        {
            AddConservativeAffectedFiles(graph, newProgram.Snapshot, changedFiles, pendingBeforeHandler, affectedSet);
        }

        PathKey[] affectedFiles = affectedSet.ToArray();
        ClearPendingAffectedFiles(newProgram.Snapshot);
        BuildInfoEmitResult? buildInfoEmit = GraphIncrementalBuilder.EmitBuildInfo(newProgram, host);
        Array.Sort(changedFiles, static (left, right) => left.CompareTo(right));
        deletedFiles.Sort(static (left, right) => left.CompareTo(right));
        Array.Sort(affectedFiles, static (left, right) => left.CompareTo(right));

        program = newProgram;
        configHasErrors = false;
        UpdateTrackedState(graph);
        fullBuilds++;
        return new ProgramWatchCycleResult
        {
            Status = ProgramWatchCycleStatus.Rebuilt,
            Program = newProgram,
            ChangedFiles = changedFiles,
            DeletedFiles = [.. deletedFiles],
            AffectedFiles = affectedFiles,
            ConfigReloaded = configReloaded,
            FullRebuild = true,
            BuildInfoEmit = buildInfoEmit,
        };
    }

    private IncrementalGraphHost CreateIncrementalHost(ProgramGraph graph, CancellationToken cancellationToken)
        => new()
        {
            FileSystem = fs,
            DefaultLibraryPath = graphOptions.DefaultLibraryPath.Value.Length != 0
                ? graphOptions.DefaultLibraryPath
                : graph.DefaultLibraryPath,
            TypingsLocation = graphOptions.TypingsLocation,
            ProjectName = graphOptions.ProjectName,
            CancellationToken = cancellationToken,
        };

    private static void AddConservativeAffectedFiles(
        ProgramGraph graph,
        Snapshot snapshot,
        IReadOnlyList<PathKey> changedFiles,
        IEnumerable<PathKey> pendingFiles,
        HashSet<PathKey> affected)
    {
        var seeds = new HashSet<PathKey>(changedFiles);
        seeds.UnionWith(pendingFiles);
        var seen = new HashSet<PathKey>();
        var queue = new Queue<PathKey>();
        foreach (PathKey seed in seeds)
        {
            ProgramGraphNode? node = graph.GetNode(seed);
            if (node is null)
            {
                continue;
            }

            var (info, ok) = snapshot.FileInfos.Load(seed);
            if (ok && info.AffectsGlobalScope)
            {
                foreach (ProgramGraphNode candidate in graph.Files)
                {
                    if (!candidate.IsLibFile)
                    {
                        affected.Add(candidate.PathKey);
                    }
                }

                continue;
            }

            queue.Enqueue(seed);
            while (queue.Count > 0)
            {
                PathKey current = queue.Dequeue();
                if (!seen.Add(current) || graph.GetNode(current) is null)
                {
                    continue;
                }

                affected.Add(current);
                if (snapshot.Options.IsolatedModules.IsTrue())
                {
                    continue;
                }

                foreach (PathKey referencing in snapshot.ReferencedMap.GetReferencedBy(current))
                {
                    queue.Enqueue(referencing);
                }
            }
        }
    }

    private ProgramWatchCycleResult NoChangeResult()
        => new()
        {
            Status = ProgramWatchCycleStatus.NoChange,
            Program = program,
        };

    private bool ConfigNeedsReload(Dictionary<RootedPath, EventKind>? changedPaths)
    {
        if (configHasErrors)
        {
            return true;
        }

        CaseSensitivity caseSensitivity = program.Graph.CaseSensitivity;
        if (changedPaths is not null)
        {
            var configKeys = new HashSet<PathKey>(
                configFilePaths.Select(path => caseSensitivity.PathKey(new RootedPath(path.AsString()))));
            foreach (RootedPath changed in changedPaths.Keys)
            {
                if (configKeys.Contains(caseSensitivity.PathKey(changed)))
                {
                    return true;
                }
            }
        }

        foreach (RootedFilePath configPath in configFilePaths)
        {
            DateTimeOffset? current = fs.Stat(configPath.AsPath())?.ModTime();
            if (!configMtimes.TryGetValue(configPath, out DateTimeOffset? recorded))
            {
                if (current is not null)
                {
                    return true;
                }
            }
            else if (current != recorded)
            {
                return true;
            }
        }

        return false;
    }

    private Dictionary<RootedPath, EventKind>? FilterRelevantChanges(
        Dictionary<RootedPath, EventKind>? changedPaths)
    {
        if (changedPaths is not { Count: > 0 })
        {
            return null;
        }

        var relevant = new Dictionary<RootedPath, EventKind>();
        ProgramGraph graph = program.Graph;
        CaseSensitivity caseSensitivity = graph.CaseSensitivity;
        ParsedProjectCommandLine config = graph.CommandLine;
        foreach (KeyValuePair<RootedPath, EventKind> change in changedPaths)
        {
            RootedPath path = change.Key;
            PathKey key = caseSensitivity.PathKey(path);
            if (graph.FilesByPath.ContainsKey(key) ||
                program.Snapshot.FileInfos.Load(key).Ok ||
                graph.MissingFiles.Contains(key) ||
                config.FilePaths().Has(key))
            {
                relevant[path] = change.Value;
                continue;
            }

            if (IsDirectoryChange(path, key))
            {
                RootedDirectoryPath directory = TsPathUtil.RootedDirectoryPathFromPath(path);
                if (seenDirectories.Contains(key) ||
                    (IsUnderConfiguredWatchDirectory(config, key) && !config.IsExcludedDirectory(directory)))
                {
                    relevant[path] = change.Value;
                }

                continue;
            }

            RootedFilePath file = TsPathUtil.RootedFilePathFromPath(path);
            if (fs.FileExists(file) &&
                IsSupportedWatchFile(config, file) &&
                PossiblyMatchesFileName(config, file))
            {
                relevant[path] = change.Value;
            }
        }

        return relevant.Count == 0 ? null : relevant;
    }

    private bool IsDirectoryChange(RootedPath path, PathKey key)
        => fs.DirectoryExists(TsPathUtil.RootedDirectoryPathFromPath(path)) || seenDirectories.Contains(key);

    private static bool IsUnderConfiguredWatchDirectory(ParsedProjectCommandLine config, PathKey directoryKey)
    {
        Dictionary<RootedDirectoryPath, bool>? wildcardDirectories = config.WildcardDirectories();
        if (wildcardDirectories is not { Count: > 0 })
        {
            return false;
        }

        foreach (RootedDirectoryPath directory in wildcardDirectories.Keys)
        {
            PathKey root = config.CaseSensitivity.PathKey(directory.AsPath());
            if (root.ContainsPath(directoryKey) || directoryKey.ContainsPath(root))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsSupportedWatchFile(ParsedProjectCommandLine config, RootedFilePath file)
    {
        string[][] extensions = SupportedExtensions.GetSupportedExtensionsWithJsonIfResolveJsonModule(
            config.CompilerOptions(),
            SupportedExtensions.GetSupportedExtensions(config.CompilerOptions()));
        return TsPathUtil.GetAnyExtensionFromPath(
            file.AsString(),
            SupportedExtensions.Flatten(extensions),
            config.CaseSensitivity).Length != 0;
    }

    private static bool PossiblyMatchesFileName(ParsedProjectCommandLine config, RootedFilePath file)
    {
        PathKey path = config.CaseSensitivity.PathKey(new RootedPath(file.AsString()));
        if (config.FilePaths().Has(path))
        {
            return true;
        }

        GlobReader.SpecMatcher? matcher = GlobReader.SpecMatcher.Create(
            config.ConfigFileSpecs.ValidatedIncludeSpecs,
            config.BaseDirectory,
            PatternUsage.Files,
            config.CaseSensitivity);
        if (matcher is null || !matcher.MatchFileName(file))
        {
            return false;
        }

        Dictionary<RootedDirectoryPath, bool>? wildcardDirectories = config.WildcardDirectories();
        if (wildcardDirectories is not { Count: > 0 })
        {
            return false;
        }

        PathKey parent = path.Parent();
        foreach (KeyValuePair<RootedDirectoryPath, bool> wildcard in wildcardDirectories)
        {
            PathKey directory = config.CaseSensitivity.PathKey(wildcard.Key.AsPath());
            if (wildcard.Value ? directory.ContainsPath(path) : directory == parent)
            {
                return true;
            }
        }

        return false;
    }

    private void UpdateTrackedState(ProgramGraph graph)
    {
        var paths = new HashSet<RootedFilePath> { configFileName };
        if (graph.CommandLine.ExtendedSourceFiles() is { } extended)
        {
            foreach (RootedFilePath path in extended)
            {
                paths.Add(path);
            }
        }

        configFilePaths = paths;
        var mtimes = new Dictionary<RootedFilePath, DateTimeOffset?>();
        foreach (RootedFilePath path in paths)
        {
            mtimes[path] = fs.Stat(path.AsPath())?.ModTime();
        }

        configMtimes = mtimes;

        var directories = new HashSet<PathKey>();
        CaseSensitivity caseSensitivity = graph.CaseSensitivity;

        void AddDirectory(RootedDirectoryPath directory)
        {
            PathKey key = caseSensitivity.PathKey(directory.AsPath());
            while (directories.Add(key))
            {
                PathKey parent = key.Parent();
                if (parent == key)
                {
                    break;
                }

                key = parent;
            }
        }

        foreach (ProgramGraphNode node in graph.FilesByPath.Values)
        {
            AddDirectory(node.FileName.Directory());
        }

        foreach (PathKey missing in graph.MissingFiles)
        {
            AddDirectory(new RootedPath(missing.Value).Directory());
        }

        foreach (RootedFilePath root in graph.CommandLine.FileNames())
        {
            AddDirectory(root.Directory());
        }

        foreach (RootedFilePath configPath in configFilePaths)
        {
            AddDirectory(configPath.Directory());
        }

        if (graph.CommandLine.WildcardDirectories() is { } wildcardDirectories)
        {
            foreach (RootedDirectoryPath directory in wildcardDirectories.Keys)
            {
                AddDirectory(directory);
            }
        }

        seenDirectories = directories;
    }

    private static void ClearPendingAffectedFiles(Snapshot snapshot)
    {
        foreach (PathKey path in snapshot.AffectedFilesPendingEmit.Keys().ToArray())
        {
            snapshot.AffectedFilesPendingEmit.Delete(path);
        }
    }
}
