// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7), tsc/internal/ast/ast.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated generic SourceFile data keys and one-shot cached cells for TypeScriptCS.

namespace TypeScriptCS.Ast;

/// <summary>Identifies one lazily cached value attached to a SourceFile.</summary>
internal sealed class SourceFileDataKey<T>
{
    internal SourceFileDataKey(ulong key)
    {
        Key = key;
    }

    internal ulong Key { get; }
}

internal static class SourceFileDataKeyCounter
{
    private static long _counter;

    internal static ulong Next()
    {
        return unchecked((ulong)Interlocked.Increment(ref _counter));
    }
}

internal static partial class Ast
{
    /// <summary>Creates a new unique SourceFile data key.</summary>
    public static SourceFileDataKey<T> NewSourceFileDataKey<T>()
    {
        return new SourceFileDataKey<T>(SourceFileDataKeyCounter.Next());
    }
}

internal sealed partial class SourceFile
{
    private readonly object _dataMu = new();
    private Dictionary<ulong, object>? _data;

    /// <summary>Gets or computes a cached value for the supplied data key.</summary>
    public T GetOrComputeData<T>(SourceFileDataKey<T>? key, Func<SourceFile, T> compute)
    {
        SourceFileDataCell<T> cell = GetDataCell(key);
        return cell.GetOrCompute(this, compute);
    }

    private SourceFileDataCell<T> GetDataCell<T>(SourceFileDataKey<T>? key)
    {
        if (key is null || key.Key == 0)
        {
            throw new InvalidOperationException("invalid SourceFileDataKey; use NewSourceFileDataKey");
        }

        lock (_dataMu)
        {
            _data ??= new Dictionary<ulong, object>();
            if (_data.TryGetValue(key.Key, out object? existing))
            {
                return (SourceFileDataCell<T>)existing;
            }

            var cell = new SourceFileDataCell<T>();
            _data[key.Key] = cell;
            return cell;
        }
    }

    private sealed class SourceFileDataCell<T>
    {
        private readonly object _mu = new();
        private bool _done;
        private T _value = default!;

        internal T GetOrCompute(SourceFile file, Func<SourceFile, T> compute)
        {
            lock (_mu)
            {
                if (!_done)
                {
                    try
                    {
                        _value = compute(file);
                    }
                    finally
                    {
                        _done = true;
                    }
                }

                return _value;
            }
        }
    }
}
