// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7), .reference/TypeScript/tsc/internal/core/workgroup.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated from Go to C# for TypeScriptCS using tasks, monitors, and managed semaphores.

using System.Runtime.ExceptionServices;
using System.Threading;

namespace TypeScriptCS.Core;

/// <summary>Queues functions and runs them before waiting for all queued work to finish.</summary>
public interface WorkGroup
{
    /// <summary>Creates an unlimited, single-threaded, or limited parallel work group.</summary>
    static WorkGroup NewWorkGroup(int concurrency)
    {
        return concurrency switch
        {
            0 => new parallelWorkGroup(new UnlimitedSemaphore()),
            1 => new singleThreadedWorkGroup(),
            _ => new parallelWorkGroup(LimitedSemaphore.NewLimitedSemaphore(concurrency)),
        };
    }

    /// <summary>Returns the work group concurrency for single-threaded and parallel modes.</summary>
    static int WorkGroupConcurrency(bool singleThreaded) => singleThreaded ? 1 : 0;

    /// <summary>Queues a function to run immediately or during RunAndWait.</summary>
    void Queue(Action fn);

    /// <summary>Runs queued functions and blocks until all queued work has completed.</summary>
    void RunAndWait();
}

internal sealed class parallelWorkGroup : WorkGroup
{
    private readonly object _gate = new();
    private readonly Semaphore _semaphore;
    private int _pending;
    private bool _done;
    private Exception? _error;

    internal parallelWorkGroup(Semaphore semaphore)
    {
        _semaphore = semaphore;
    }

    public void Queue(Action fn)
    {
        lock (_gate)
        {
            if (_done)
            {
                throw new InvalidOperationException("Queue called after RunAndWait returned");
            }
            _pending++;
        }

        _ = Task.Run(async () =>
        {
            Action? release = null;
            try
            {
                if (_semaphore is LimitedSemaphore limited)
                {
                    release = await limited.AcquireAsync().ConfigureAwait(false);
                }
                else
                {
                    release = _semaphore.Acquire();
                }
                fn();
            }
            catch (Exception ex)
            {
                lock (_gate)
                {
                    _error ??= ex;
                }
            }
            finally
            {
                release?.Invoke();
                lock (_gate)
                {
                    _pending--;
                    if (_pending == 0)
                    {
                        Monitor.PulseAll(_gate);
                    }
                }
            }
        });
    }

    public void RunAndWait()
    {
        Exception? error;
        try
        {
            lock (_gate)
            {
                while (_pending > 0)
                {
                    Monitor.Wait(_gate);
                }
                error = _error;
            }
        }
        finally
        {
            lock (_gate)
            {
                _done = true;
            }
        }

        if (error is not null)
        {
            ExceptionDispatchInfo.Capture(error).Throw();
        }
    }
}

internal sealed class singleThreadedWorkGroup : WorkGroup
{
    private readonly object _gate = new();
    private readonly List<Action?> _fns = [];
    private bool _done;

    public void Queue(Action fn)
    {
        lock (_gate)
        {
            if (_done)
            {
                throw new InvalidOperationException("Queue called after RunAndWait returned");
            }
            _fns.Add(fn);
        }
    }

    public void RunAndWait()
    {
        try
        {
            while (true)
            {
                Action? fn;
                lock (_gate)
                {
                    int end = _fns.Count - 1;
                    if (end < 0)
                    {
                        return;
                    }
                    fn = _fns[end];
                    _fns.RemoveAt(end);
                }
                fn!();
            }
        }
        finally
        {
            lock (_gate)
            {
                _done = true;
            }
        }
    }
}

/// <summary>Runs functions in parallel with global concurrency limiting and waits for the first error.</summary>
public sealed class ThrottleGroup
{
    private readonly Semaphore _semaphore;
    private readonly object _gate = new();
    private readonly List<Task> _tasks = [];
    private Exception? _error;

    private ThrottleGroup(Semaphore semaphore)
    {
        _semaphore = semaphore;
    }

    /// <summary>Creates a throttle group for the supplied context and semaphore.</summary>
    /// <remarks>The upstream group creates a derived context but does not expose it to submitted functions.</remarks>
    public static ThrottleGroup NewThrottleGroup(CancellationToken context, Semaphore semaphore)
    {
        ArgumentNullException.ThrowIfNull(semaphore);
        _ = context;
        return new ThrottleGroup(semaphore);
    }

    /// <summary>Starts a function in a task after acquiring a semaphore slot and releases it on completion.</summary>
    public void Go(Func<Exception?> fn)
    {
        lock (_gate)
        {
            Task task = Task.Run(() =>
            {
                Action? release = null;
                try
                {
                    release = _semaphore.Acquire();
                    Exception? error = fn();
                    if (error is not null)
                    {
                        lock (_gate)
                        {
                            _error ??= error;
                        }
                    }
                }
                catch (Exception ex)
                {
                    lock (_gate)
                    {
                        _error ??= ex;
                    }
                }
                finally
                {
                    release?.Invoke();
                }
            });
            _tasks.Add(task);
        }
    }

    /// <summary>Waits for all started functions and returns the first error produced, if any.</summary>
    public Exception? Wait()
    {
        Task[] tasks;
        lock (_gate)
        {
            tasks = _tasks.ToArray();
        }

        Task.WaitAll(tasks);
        lock (_gate)
        {
            return _error;
        }
    }
}
