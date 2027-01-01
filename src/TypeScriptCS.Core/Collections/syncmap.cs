// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the Apache License, Version 2.0.
// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/collections/syncmap.go.
// Modifications: C# port for TypeScriptCS; Apache-2.0.

using System.Collections.Concurrent;

namespace TypeScriptCS.Collections;

/// <summary>A concurrent map that distinguishes a stored null/default value from an absent key.</summary>
internal sealed class SyncMap<TKey, TValue>
    where TKey : notnull
{
    private sealed class Box
    {
        internal Box(TValue value)
        {
            Value = value;
        }

        internal TValue Value { get; }
    }

    private readonly ConcurrentDictionary<TKey, Box> _map = new();

    /// <summary>Loads a value and reports whether the key is present.</summary>
    internal (TValue Value, bool Ok) Load(TKey key)
    {
        if (_map.TryGetValue(key, out var box))
        {
            return (box.Value, true);
        }

        return (default!, false);
    }

    /// <summary>Stores a value, including null and value-type defaults.</summary>
    internal void Store(TKey key, TValue value)
    {
        _map[key] = new Box(value);
    }

    /// <summary>Loads an existing value or stores the supplied value and reports whether one existed.</summary>
    internal (TValue Value, bool Loaded) LoadOrStore(TKey key, TValue value)
    {
        var candidate = new Box(value);
        var actual = _map.GetOrAdd(key, candidate);
        return (actual.Value, !ReferenceEquals(actual, candidate));
    }

    /// <summary>Deletes a key.</summary>
    internal void Delete(TKey key)
    {
        _map.TryRemove(key, out _);
    }

    /// <summary>Removes all entries.</summary>
    internal void Clear()
    {
        _map.Clear();
    }

    /// <summary>Invokes <paramref name="callback"/> for entries until it returns false.</summary>
    internal void Range(Func<TKey, TValue, bool> callback)
    {
        foreach (var entry in _map)
        {
            if (!callback(entry.Key, entry.Value.Value))
            {
                return;
            }
        }
    }

    /// <summary>Returns an approximate entry count while the map may be changing concurrently.</summary>
    internal int Size()
    {
        var count = 0;
        Range((_, _) =>
        {
            count++;
            return true;
        });
        return count;
    }

    /// <summary>Copies the current entries into a new dictionary.</summary>
    internal Dictionary<TKey, TValue> ToMap()
    {
        var result = new Dictionary<TKey, TValue>(Size());
        foreach (var entry in _map)
        {
            result[entry.Key] = entry.Value.Value;
        }

        return result;
    }

    /// <summary>Returns an iterator over keys.</summary>
    internal IEnumerable<TKey> Keys()
    {
        foreach (var entry in _map)
        {
            yield return entry.Key;
        }
    }

    /// <summary>Returns an independent copy of the map.</summary>
    internal SyncMap<TKey, TValue> Clone()
    {
        var clone = new SyncMap<TKey, TValue>();
        foreach (var entry in _map)
        {
            clone.Store(entry.Key, entry.Value.Value);
        }

        return clone;
    }
}
