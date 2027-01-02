// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Source: .reference/TypeScript/tsc/internal/fswatch/debounce.go.
// English documentation is part of the TypeScriptCS port.

namespace TypeScriptCS.Watch;

/// <summary>
/// Resettable-latch debouncer preserving the upstream 50 ms minimum coalescing
/// window and 500 ms maximum delay between callback batches.
/// </summary>
internal sealed class WatchDebouncer : IAsyncDisposable
{
    internal static readonly TimeSpan DefaultMinWaitTime = TimeSpan.FromMilliseconds(50);
    internal static readonly TimeSpan DefaultMaxWaitTime = TimeSpan.FromMilliseconds(500);

    private readonly object callbacksMu = new();
    private readonly Dictionary<object, Action> callbacks = new(ReferenceEqualityComparer.Instance);
    private DateTimeOffset lastTime = DateTimeOffset.MinValue;

    private readonly object latchMu = new();
    private TaskCompletionSource<bool>? waitSignal;
    private TaskCompletionSource<bool>? triggerSignal;
    private bool notified;

    private readonly TimeSpan minWaitTime;
    private readonly TimeSpan maxWaitTime;
    private readonly Func<DateTimeOffset> utcNow;
    private readonly Func<TimeSpan, CancellationToken, Task> delayAsync;
    private readonly CancellationTokenSource lifetimeCts = new();
    private readonly Task loopTask;
    private int stopped;

    internal WatchDebouncer(
        TimeSpan? minWaitTime = null,
        TimeSpan? maxWaitTime = null,
        Func<DateTimeOffset>? utcNow = null,
        Func<TimeSpan, CancellationToken, Task>? delayAsync = null)
    {
        this.minWaitTime = minWaitTime ?? DefaultMinWaitTime;
        this.maxWaitTime = maxWaitTime ?? DefaultMaxWaitTime;
        this.utcNow = utcNow ?? (static () => DateTimeOffset.UtcNow);
        this.delayAsync = delayAsync ?? (static (delay, token) => Task.Delay(delay, token));
        loopTask = Task.Run(RunLoopAsync);
    }

    internal void Add(object key, Action callback)
    {
        lock (callbacksMu)
        {
            callbacks[key] = callback;
        }
    }

    internal void Remove(object key)
    {
        lock (callbacksMu)
        {
            callbacks.Remove(key);
        }
    }

    internal void Trigger()
    {
        if (Volatile.Read(ref stopped) != 0)
        {
            return;
        }

        lock (latchMu)
        {
            if (Volatile.Read(ref stopped) != 0)
            {
                return;
            }

            if (!notified)
            {
                notified = true;
                WaitSignalLocked().TrySetResult(true);
            }

            TaskCompletionSource<bool> trigger = TriggerSignalLocked();
            trigger.TrySetResult(true);
            triggerSignal = NewSignal();
        }
    }

    internal void RequestStop()
    {
        if (Interlocked.Exchange(ref stopped, 1) != 0)
        {
            return;
        }

        lifetimeCts.Cancel();
        lock (latchMu)
        {
            WaitSignalLocked().TrySetCanceled();
            TriggerSignalLocked().TrySetCanceled();
        }
    }

    public async ValueTask DisposeAsync()
    {
        RequestStop();
        try
        {
            await loopTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            lifetimeCts.Dispose();
        }
    }

    private async Task RunLoopAsync()
    {
        CancellationToken token = lifetimeCts.Token;
        try
        {
            while (!token.IsCancellationRequested)
            {
                await LatchWaitAsync(token).ConfigureAwait(false);
                await NotifyIfReadyAsync(token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
    }

    private async Task NotifyIfReadyAsync(CancellationToken token)
    {
        bool fireNow;
        lock (callbacksMu)
        {
            DateTimeOffset now = utcNow();
            TimeSpan gap = now - lastTime;
            if (gap > maxWaitTime)
            {
                lastTime = now;
                fireNow = true;
            }
            else
            {
                fireNow = false;
            }
        }

        if (fireNow)
        {
            FireCallbacks(token);
            return;
        }

        await CoalesceWaitAsync(token).ConfigureAwait(false);
    }

    private async Task CoalesceWaitAsync(CancellationToken token)
    {
        TaskCompletionSource<bool> trigger;
        lock (latchMu)
        {
            trigger = TriggerSignalLocked();
        }

        using var delayCancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        Task delayTask = delayAsync(minWaitTime, delayCancellation.Token);
        Task triggerTask = trigger.Task.WaitAsync(token);
        Task completed = await Task.WhenAny(triggerTask, delayTask).ConfigureAwait(false);
        if (ReferenceEquals(completed, delayTask))
        {
            await delayTask.ConfigureAwait(false);
            FireCallbacks(token);
        }
        else
        {
            await triggerTask.ConfigureAwait(false);
            delayCancellation.Cancel();
        }
    }

    private void FireCallbacks(CancellationToken token)
    {
        Action[] snapshot;
        lock (callbacksMu)
        {
            lastTime = utcNow();
            snapshot = callbacks.Values.ToArray();
        }

        LatchReset();
        foreach (Action callback in snapshot)
        {
            if (token.IsCancellationRequested)
            {
                return;
            }

            callback();
        }
    }

    private async Task LatchWaitAsync(CancellationToken token)
    {
        TaskCompletionSource<bool> signal;
        lock (latchMu)
        {
            signal = WaitSignalLocked();
        }

        await signal.Task.WaitAsync(token).ConfigureAwait(false);
    }

    private void LatchReset()
    {
        lock (latchMu)
        {
            if (notified)
            {
                notified = false;
                waitSignal = NewSignal();
            }
        }
    }

    private TaskCompletionSource<bool> WaitSignalLocked()
        => waitSignal ??= NewSignal();

    private TaskCompletionSource<bool> TriggerSignalLocked()
        => triggerSignal ??= NewSignal();

    private static TaskCompletionSource<bool> NewSignal()
        => new(TaskCreationOptions.RunContinuationsAsynchronously);
}
