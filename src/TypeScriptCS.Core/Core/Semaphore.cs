// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7), .reference/TypeScript/tsc/internal/core/semaphore.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated from Go to C# for TypeScriptCS using SemaphoreSlim and cancellable waits.

using System.Threading;

namespace TypeScriptCS.Core;

/// <summary>Acquires concurrency slots and returns a release callback.</summary>
public interface Semaphore
{
    /// <summary>Blocks until a slot is acquired and returns its release callback.</summary>
    Action Acquire();

    /// <summary>Tries to acquire a slot until the supplied token is canceled.</summary>
    (Action Release, bool Acquired) TryAcquire(CancellationToken context);
}

/// <summary>A semaphore with no concurrency limit.</summary>
public sealed class UnlimitedSemaphore : Semaphore
{
    internal static readonly Action NoOpRelease = static () => { };

    /// <summary>Acquires an unlimited slot.</summary>
    public Action Acquire() => NoOpRelease;

    /// <summary>Always acquires immediately, even if the token is already canceled.</summary>
    public (Action Release, bool Acquired) TryAcquire(CancellationToken context) => (NoOpRelease, true);
}

/// <summary>A semaphore limiting concurrent acquisitions to a positive maximum.</summary>
public sealed class LimitedSemaphore : Semaphore
{
    private readonly SemaphoreSlim _semaphore;
    private readonly Action _release;

    /// <summary>Initializes a semaphore with the supplied positive concurrency limit.</summary>
    public LimitedSemaphore(int maxConcurrency)
    {
        if (maxConcurrency <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxConcurrency), "maxConcurrency must be positive");
        }
        _semaphore = new SemaphoreSlim(maxConcurrency, maxConcurrency);
        _release = ReleaseCore;
    }

    /// <summary>Creates a semaphore with the supplied positive concurrency limit.</summary>
    public static LimitedSemaphore NewLimitedSemaphore(int maxConcurrency) => new(maxConcurrency);

    /// <summary>Blocks until a slot is acquired and returns the shared release callback.</summary>
    public Action Acquire()
    {
        _semaphore.Wait();
        return _release;
    }

    /// <summary>Waits for a slot or token cancellation; cancellation returns a no-op callback and false.</summary>
    public (Action Release, bool Acquired) TryAcquire(CancellationToken context)
    {
        try
        {
            _semaphore.Wait(context);
            return (_release, true);
        }
        catch (OperationCanceledException)
        {
            return (UnlimitedSemaphore.NoOpRelease, false);
        }
    }

    internal async Task<Action> AcquireAsync()
    {
        await _semaphore.WaitAsync().ConfigureAwait(false);
        return _release;
    }

    private void ReleaseCore()
    {
        _semaphore.Release();
    }
}
