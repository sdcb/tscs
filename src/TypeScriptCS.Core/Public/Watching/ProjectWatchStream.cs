// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Sources: .reference/TypeScript/tsc/internal/execute/watcher.go,
// .reference/TypeScript/tsc/internal/execute/watchmanager/watchmanager.go,
// .reference/TypeScript/tsc/internal/execute/incremental/affectedfileshandler.go,
// .reference/TypeScript/tsc/internal/execute/incremental/program.go, and
// .reference/TypeScript/tsc/internal/diagnosticwriter/diagnosticwriter.go.
// Apache-2.0 modifications: public async change stream, deterministic path
// projection, configuration recovery tracking, and cancellable disposal over
// the production watch session. English documentation is part of the port.

using TypeScriptCS.Compiler.Graph;
using TypeScriptCS.Public.Projects;
using TypeScriptCS.TsPath;
using TypeScriptCS.Watch;

namespace TypeScriptCS.Public.Watching;

/// <summary>
/// Represents one running Windows project watch session as a cancellable,
/// single-consumer asynchronous stream of graph changes and configuration errors.
/// Dispose the stream or its enumerator to stop all native directory watches.
/// </summary>
public sealed class ProjectWatchStream : IAsyncEnumerable<ProjectWatchEvent>, IAsyncDisposable
{
    private static readonly IReadOnlyList<string> EmptyFiles = Array.Empty<string>();
    private static readonly IReadOnlyList<ProjectDiagnostic> EmptyDiagnostics = Array.Empty<ProjectDiagnostic>();

    private readonly object sync = new();
    private readonly DiskWatchSession session;
    private readonly CancellationToken lifetimeToken;
    private Dictionary<PathKey, string> pathsByKey;
    private IReadOnlyList<string> fileNames;
    private ProjectWatchEvent? initialEvent;
    private volatile bool configurationError;
    private volatile bool disposed;
    private bool enumeratorClaimed;
    private Task? disposeTask;

    internal ProjectWatchStream(
        ProgramGraphWatchDriver driver,
        DiskWatchSession session,
        string projectFileName,
        CancellationToken lifetimeToken)
    {
        this.session = session;
        this.lifetimeToken = lifetimeToken;
        ProjectFileName = projectFileName;
        (fileNames, pathsByKey) = SnapshotGraph(driver.Graph);
        if (driver.Graph.ConfigFileParsingDiagnostics.Length != 0)
        {
            configurationError = true;
            initialEvent = new ProjectWatchEvent(
                ProjectWatchEventKind.ConfigurationError,
                configurationReloaded: false,
                recoveredFromConfigurationError: false,
                fileNames,
                EmptyFiles,
                EmptyFiles,
                EmptyFiles,
                ProjectWatchDiagnostics.Snapshot(driver.Graph.ConfigFileParsingDiagnostics));
        }
    }

    /// <summary>Gets the rooted, normalized tsconfig path watched by this stream.</summary>
    public string ProjectFileName { get; }

    /// <summary>
    /// Gets an immutable snapshot of the current file graph in upstream program
    /// order. The graph is updated after each emitted rebuild and retains the
    /// current loaded graph throughout a configuration-error sequence.
    /// </summary>
    public IReadOnlyList<string> FileNames => Volatile.Read(ref fileNames);

    /// <summary>
    /// Gets whether the latest emitted cycle is a configuration error. A later
    /// successful rebuild clears this value and sets
    /// <see cref="ProjectWatchEvent.RecoveredFromConfigurationError"/>.
    /// </summary>
    public bool HasConfigurationError => configurationError;

    /// <summary>Gets whether this stream has begun or completed disposal.</summary>
    public bool IsDisposed => disposed;

    /// <summary>Gets the number of currently armed native directory watches.</summary>
    internal int ActiveWatchCount => session.ActiveWatchCount;

    /// <summary>Gets whether the underlying watch session is still running.</summary>
    internal bool IsRunning => session.IsRunning;

    /// <summary>Gets a task that completes after session cancellation and native cleanup.</summary>
    internal Task Completion => session.Completion;

    /// <summary>
    /// Returns the stream's only permitted asynchronous enumerator. Passing a
    /// token when requesting the enumerator cancels pending waits; disposing the
    /// enumerator also disposes this stream and releases all watches.
    /// </summary>
    public IAsyncEnumerator<ProjectWatchEvent> GetAsyncEnumerator(
        CancellationToken cancellationToken = default)
    {
        lock (sync)
        {
            ThrowIfDisposed();
            if (enumeratorClaimed)
            {
                throw new InvalidOperationException(
                    "ProjectWatchStream supports only one consumer enumeration.");
            }

            enumeratorClaimed = true;
            return new ProjectWatchEnumerator(this, cancellationToken);
        }
    }

    /// <summary>
    /// Stops the native watches and releases the watch session. The operation is
    /// idempotent and concurrent callers await the same cleanup completion.
    /// </summary>
    public ValueTask DisposeAsync()
    {
        Task task;
        lock (sync)
        {
            if (disposeTask is null)
            {
                disposed = true;
                disposeTask = DisposeCoreAsync();
            }

            task = disposeTask;
        }

        return new ValueTask(task);
    }

    internal async Task<ProgramWatchCycleResult> ReadCycleAsync(CancellationToken cancellationToken)
        => await session.WaitForCycleAsync(cancellationToken).ConfigureAwait(false);

    internal ProjectWatchEvent? TakeInitialEvent()
    {
        ProjectWatchEvent? result = initialEvent;
        initialEvent = null;
        return result;
    }

    internal ProjectWatchEvent CreateEvent(ProgramWatchCycleResult cycle)
    {
        GraphSnapshot current = SnapshotGraph(cycle.Program.Graph);
        IReadOnlyList<string> changedFiles = EmptyFiles;
        IReadOnlyList<string> deletedFiles = EmptyFiles;
        IReadOnlyList<string> affectedFiles = EmptyFiles;
        IReadOnlyList<ProjectDiagnostic> diagnostics = EmptyDiagnostics;
        bool recovered = false;

        switch (cycle.Status)
        {
            case ProgramWatchCycleStatus.ConfigError:
                configurationError = true;
                diagnostics = ProjectWatchDiagnostics.Snapshot(cycle.Diagnostics);
                fileNames = current.FileNames;
                pathsByKey = current.PathsByKey;
                break;

            case ProgramWatchCycleStatus.Rebuilt:
                recovered = configurationError;
                configurationError = false;
                changedFiles = ResolvePaths(cycle.ChangedFiles, current.PathsByKey, pathsByKey);
                deletedFiles = ResolvePaths(cycle.DeletedFiles, current.PathsByKey, pathsByKey);
                affectedFiles = ResolvePaths(cycle.AffectedFiles, current.PathsByKey, pathsByKey);
                fileNames = current.FileNames;
                pathsByKey = current.PathsByKey;
                break;

            default:
                throw new InvalidOperationException(
                    "A no-change watch cycle must not be exposed as a public event.");
        }

        return new ProjectWatchEvent(
            cycle.Status == ProgramWatchCycleStatus.ConfigError
                ? ProjectWatchEventKind.ConfigurationError
                : ProjectWatchEventKind.GraphChanged,
            cycle.ConfigReloaded,
            recovered,
            current.FileNames,
            changedFiles,
            deletedFiles,
            affectedFiles,
            diagnostics);
    }

    private async Task DisposeCoreAsync()
    {
        await session.DisposeAsync().ConfigureAwait(false);
    }

    private void ThrowIfDisposed()
    {
        if (disposed)
        {
            throw new ObjectDisposedException(nameof(ProjectWatchStream));
        }
    }

    private static IReadOnlyList<string> ResolvePaths(
        PathKey[] keys,
        Dictionary<PathKey, string> primary,
        Dictionary<PathKey, string> fallback)
    {
        if (keys.Length == 0)
        {
            return EmptyFiles;
        }

        var result = new string[keys.Length];
        for (int index = 0; index < keys.Length; index++)
        {
            PathKey key = keys[index];
            if (!primary.TryGetValue(key, out string? displayPath) &&
                !fallback.TryGetValue(key, out displayPath))
            {
                displayPath = key.Value;
            }

            result[index] = displayPath;
        }

        return Array.AsReadOnly(result);
    }

    private static GraphSnapshot SnapshotGraph(ProgramGraph graph)
    {
        ProgramGraphNode[] nodes = graph.Files;
        var names = new string[nodes.Length];
        var paths = new Dictionary<PathKey, string>(nodes.Length);
        for (int index = 0; index < nodes.Length; index++)
        {
            ProgramGraphNode node = nodes[index];
            string displayPath = node.FileName.AsString();
            names[index] = displayPath;
            paths[node.PathKey] = displayPath;
        }

        return new GraphSnapshot(Array.AsReadOnly(names), paths);
    }

    private readonly record struct GraphSnapshot(
        IReadOnlyList<string> FileNames,
        Dictionary<PathKey, string> PathsByKey);

    private sealed class ProjectWatchEnumerator : IAsyncEnumerator<ProjectWatchEvent>
    {
        private readonly ProjectWatchStream owner;
        private readonly CancellationToken enumerationToken;
        private ProjectWatchEvent? current;
        private int disposed;

        internal ProjectWatchEnumerator(ProjectWatchStream owner, CancellationToken enumerationToken)
        {
            this.owner = owner;
            this.enumerationToken = enumerationToken;
        }

        public ProjectWatchEvent Current => current!;

        public ValueTask<bool> MoveNextAsync()
        {
            if (Volatile.Read(ref disposed) != 0)
            {
                return ValueTask.FromResult(false);
            }

            return new ValueTask<bool>(MoveNextCoreAsync());
        }

        public async ValueTask DisposeAsync()
        {
            Volatile.Write(ref disposed, 1);
            await owner.DisposeAsync().ConfigureAwait(false);
        }

        private async Task<bool> MoveNextCoreAsync()
        {
            while (true)
            {
                if (owner.IsDisposed)
                {
                    throw new ObjectDisposedException(nameof(ProjectWatchStream));
                }

                if (owner.TakeInitialEvent() is { } initial)
                {
                    current = initial;
                    return true;
                }

                ProgramWatchCycleResult cycle;
                try
                {
                    cycle = await owner.ReadCycleAsync(enumerationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException exception) when (enumerationToken.IsCancellationRequested)
                {
                    throw new OperationCanceledException(
                        "The project watch wait was cancelled.",
                        exception,
                        enumerationToken);
                }
                catch (OperationCanceledException exception) when (owner.IsDisposed)
                {
                    throw new OperationCanceledException(
                        "The project watch stream was disposed.",
                        exception);
                }
                catch (OperationCanceledException exception)
                {
                    throw new OperationCanceledException(
                        "The project watch was cancelled.",
                        exception,
                        owner.lifetimeToken);
                }

                if (Volatile.Read(ref disposed) != 0)
                {
                    return false;
                }

                if (owner.IsDisposed)
                {
                    throw new OperationCanceledException("The project watch stream was disposed.");
                }

                if (cycle.Status == ProgramWatchCycleStatus.NoChange)
                {
                    continue;
                }

                current = owner.CreateEvent(cycle);
                return true;
            }
        }
    }
}
