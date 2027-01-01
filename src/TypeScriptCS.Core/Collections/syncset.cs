// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the Apache License, Version 2.0.
// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/collections/syncset.go.
// Modifications: C# port for TypeScriptCS; Apache-2.0.

namespace TypeScriptCS.Collections;

/// <summary>A concurrent set built on <see cref="SyncMap{TKey, TValue}"/>.</summary>
internal sealed class SyncSet<T>
    where T : notnull
{
    private readonly struct EmptyValue
    {
    }

    private readonly SyncMap<T, EmptyValue> _map = new();

    /// <summary>Returns true if the set contains the key.</summary>
    internal bool Has(T key)
    {
        var (_, ok) = _map.Load(key);
        return ok;
    }

    /// <summary>Adds a key if it is absent.</summary>
    internal void Add(T key)
    {
        AddIfAbsent(key);
    }

    /// <summary>Adds the key if absent and returns true only when it was newly inserted.</summary>
    internal bool AddIfAbsent(T key)
    {
        var (_, loaded) = _map.LoadOrStore(key, default);
        return !loaded;
    }

    /// <summary>Deletes a key.</summary>
    internal void Delete(T key)
    {
        _map.Delete(key);
    }

    /// <summary>Invokes <paramref name="callback"/> for keys until it returns false.</summary>
    internal void Range(Func<T, bool> callback)
    {
        _map.Range((key, _) => callback(key));
    }

    /// <summary>Returns an approximate key count while the set may be changing concurrently.</summary>
    internal int Size()
    {
        return _map.Size();
    }

    /// <summary>Returns true if no key was observed.</summary>
    internal bool IsEmpty()
    {
        var empty = true;
        _map.Range((_, _) =>
        {
            empty = false;
            return false;
        });
        return empty;
    }

    /// <summary>Copies the observed keys into a list.</summary>
    internal List<T> ToSlice()
    {
        var result = new List<T>(_map.Size());
        _map.Range((key, _) =>
        {
            result.Add(key);
            return true;
        });
        return result;
    }

    /// <summary>Returns an iterator over keys.</summary>
    internal IEnumerable<T> Keys()
    {
        foreach (var key in _map.Keys())
        {
            yield return key;
        }
    }
}
