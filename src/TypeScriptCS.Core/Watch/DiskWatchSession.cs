// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Sources: .reference/TypeScript/tsc/internal/execute/watcher.go,
// execute/watchmanager/watchmanager.go, and fswatch/watcher.go.
// English documentation is part of the TypeScriptCS port.

using System.Collections.Concurrent;
using TypeScriptCS.TsPath;

namespace TypeScriptCS.Watch;

/// <summary>
/// Owns a cancellable in-process disk watch session. Real platform events are
/// debounced, accumulated by ProgramGraphWatchDriver, processed by the
/// incremental graph rebuild, and followed by directory-watch reconciliation.
/// Disposal stops all native watches and background tasks.
/// </summary>
internal sealed class DiskWatchSession : IAsyncDisposable
{
    private readonly ProgramGraphWatchDriver driver;
    private readonly CancellationTokenSource lifetimeCts;
    private readonly CancellationTokenRegistration externalRegistration;
    private readonly WindowsWatchBackend backend;
    private readonly SemaphoreSlim cycleSignal = new(0, 1);
    private readonly SemaphoreSlim resultSignal = new(0);
    private readonly ConcurrentQueue<ProgramWatchCycleResult> completedCycles = new();
    private readonly ConcurrentDictionary<PathKey, byte> terminatedWatches = new();
    private readonly TaskCompletionSource<bool> stoppedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly object disposeMu = new();
    private readonly Task loopTask;
    private Task? disposeTask;
    private Exception? fatalError;
    private int stopRequested;

    private DiskWatchSession(
        ProgramGraphWatchDriver driver,
        CancellationToken cancellationToken,
        TimeSpan? minWaitTime,
        TimeSpan? maxWaitTime,
        Func<DateTimeOffset>? utcNow,
        Func<TimeSpan, CancellationToken, Task>? delayAsync)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new WatcherUnavailableException();
        }

        cancellationToken.ThrowIfCancellationRequested();
        this.driver = driver;
        lifetimeCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        externalRegistration = cancellationToken.Register(
            static state => ((DiskWatchSession)state!).RequestStop(),
            this);
        backend = new WindowsWatchBackend(
            driver.FileSystem,
            OnDirectoryEvents,
            minWaitTime,
            maxWaitTime,
            utcNow,
            delayAsync);
        try
        {
            backend.ReconcileWatches(driver.ComputeDesiredWatchDirectories(), lifetimeCts.Token);
        }
        catch
        {
            backend.DisposeAsync().AsTask().GetAwaiter().GetResult();
            externalRegistration.Dispose();
            lifetimeCts.Dispose();
            throw;
        }

        loopTask = Task.Run(RunLoopAsync);
    }

    /// <summary>Starts a watch session and arms all desired directory reads before returning.</summary>
    internal static DiskWatchSession Start(
        ProgramGraphWatchDriver driver,
        CancellationToken cancellationToken = default,
        TimeSpan? minWaitTime = null,
        TimeSpan? maxWaitTime = null,
        Func<DateTimeOffset>? utcNow = null,
        Func<TimeSpan, CancellationToken, Task>? delayAsync = null)
        => new(driver, cancellationToken, minWaitTime, maxWaitTime, utcNow, delayAsync);

    /// <summary>Gets a task that completes after cancellation and native watch cleanup.</summary>
    internal Task Completion => stoppedTcs.Task;

    /// <summary>Gets the number of active native directory reads.</summary>
    internal int ActiveWatchCount => backend.ActiveWatchCount;

    /// <summary>Gets whether the session loop and native watches are still active.</summary>
    internal bool IsRunning => !stoppedTcs.Task.IsCompleted;

    /// <summary>Waits for the next completed watch cycle.</summary>
    internal async Task<ProgramWatchCycleResult> WaitForCycleAsync(CancellationToken cancellationToken = default)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lifetimeCts.Token);
        while (true)
        {
            ThrowIfFatal();
            if (stoppedTcs.Task.IsCompleted)
            {
                throw new OperationCanceledException("Watch session stopped.", cancellationToken);
            }

            if (completedCycles.TryDequeue(out ProgramWatchCycleResult? result))
            {
                return result;
            }

            try
            {
                await resultSignal.WaitAsync(linked.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                ThrowIfFatal();
                if (stoppedTcs.Task.IsCompleted || lifetimeCts.IsCancellationRequested)
                {
                    throw new OperationCanceledException("Watch session stopped.", cancellationToken);
                }

                if (completedCycles.TryDequeue(out result))
                {
                    return result;
                }

                throw;
            }
        }
    }

    public ValueTask DisposeAsync()
    {
        Task task;
        lock (disposeMu)
        {
            disposeTask ??= DisposeCoreAsync();
            task = disposeTask;
        }

        return new ValueTask(task);
    }

    private async Task DisposeCoreAsync()
    {
        externalRegistration.Dispose();
        RequestStop();
        try
        {
            await loopTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }

        await backend.DisposeAsync().ConfigureAwait(false);
        cycleSignal.Dispose();
        resultSignal.Dispose();
        lifetimeCts.Dispose();
    }

    private async Task RunLoopAsync()
    {
        CancellationToken token = lifetimeCts.Token;
        try
        {
            while (true)
            {
                await cycleSignal.WaitAsync(token).ConfigureAwait(false);
                if (token.IsCancellationRequested)
                {
                    break;
                }

                ProgramWatchCycleResult result = driver.ProcessPendingCycle(token);
                if (result.Status == ProgramWatchCycleStatus.Rebuilt)
                {
                    foreach (PathKey key in terminatedWatches.Keys.ToArray())
                    {
                        if (terminatedWatches.TryRemove(key, out _))
                        {
                            backend.RemoveWatch(key);
                        }
                    }

                    try
                    {
                        backend.ReconcileWatches(driver.ComputeDesiredWatchDirectories(), token);
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch
                    {
                        driver.OnWatchEvents([], overflow: true);
                        ScheduleCycle();
                    }
                }

                completedCycles.Enqueue(result);
                resultSignal.Release();
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            fatalError = exception;
        }
        finally
        {
            backend.RequestStop();
            await backend.DisposeAsync().ConfigureAwait(false);
            stoppedTcs.TrySetResult(true);
            resultSignal.Release();
        }
    }

    private void OnDirectoryEvents(PathKey key, WatchEvent[] events, Exception? error)
    {
        if (Volatile.Read(ref stopRequested) != 0)
        {
            return;
        }

        bool overflow = false;
        if (error is WatchOverflowException)
        {
            overflow = true;
        }
        else if (error is WatchTerminatedException)
        {
            overflow = true;
            terminatedWatches[key] = 0;
        }
        else if (error is not null)
        {
            overflow = true;
        }

        driver.OnWatchEvents(events, overflow);
        ScheduleCycle();
    }

    private void ScheduleCycle()
    {
        if (Volatile.Read(ref stopRequested) != 0)
        {
            return;
        }

        try
        {
            cycleSignal.Release();
        }
        catch (SemaphoreFullException)
        {
        }
    }

    private void RequestStop()
    {
        if (Interlocked.Exchange(ref stopRequested, 1) != 0)
        {
            return;
        }

        try
        {
            lifetimeCts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }

        backend.RequestStop();
    }

    private void ThrowIfFatal()
    {
        if (fatalError is not null)
        {
            throw new InvalidOperationException("Watch session failed.", fatalError);
        }
    }
}
