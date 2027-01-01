// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the Apache License, Version 2.0.
// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/collections/multimap.go.
// Modifications: C# port for TypeScriptCS; Apache-2.0.

namespace TypeScriptCS.Collections;

/// <summary>Maps keys to lists of values in insertion order.</summary>
internal sealed class MultiMap<TKey, TValue>
    where TKey : notnull
{
    /// <summary>Gets or sets the backing map; null denotes an unallocated map.</summary>
    internal Dictionary<TKey, List<TValue>>? M { get; set; }

    /// <summary>Creates an unallocated empty multimap.</summary>
    internal MultiMap()
    {
    }

    /// <summary>Creates an empty multimap with storage reserved for a size hint.</summary>
    internal MultiMap(int sizeHint)
    {
        M = new Dictionary<TKey, List<TValue>>(sizeHint);
    }

    /// <summary>Creates an empty multimap with storage reserved for a size hint.</summary>
    internal static MultiMap<TKey, TValue> CreateWithSizeHint(int hint)
    {
        return new MultiMap<TKey, TValue>(hint);
    }

    /// <summary>Returns true when the key has at least one value.</summary>
    internal bool Has(TKey key)
    {
        return M is not null && M.ContainsKey(key);
    }

    /// <summary>Returns the values for a key, or null when the key is absent.</summary>
    internal List<TValue>? Get(TKey key)
    {
        if (M is null || !M.TryGetValue(key, out var values))
        {
            return null;
        }

        return values;
    }

    /// <summary>Appends a value for a key.</summary>
    internal void Add(TKey key, TValue value)
    {
        M ??= new Dictionary<TKey, List<TValue>>();
        if (!M.TryGetValue(key, out var values) || values is null)
        {
            values = new List<TValue>();
            M[key] = values;
        }

        values.Add(value);
    }

    /// <summary>Removes the first value equal to <paramref name="value"/> for a key.</summary>
    internal void Remove(TKey key, TValue value)
    {
        if (M is null || !M.TryGetValue(key, out var values) || values is null)
        {
            return;
        }

        var comparer = EqualityComparer<TValue>.Default;
        var index = -1;
        for (var i = 0; i < values.Count; i++)
        {
            if (comparer.Equals(values[i], value))
            {
                index = i;
                break;
            }
        }

        if (index < 0)
        {
            return;
        }

        if (values.Count == 1)
        {
            M.Remove(key);
        }
        else
        {
            values.RemoveAt(index);
        }
    }

    /// <summary>Removes a key and all its values.</summary>
    internal void RemoveAll(TKey key)
    {
        M?.Remove(key);
    }

    /// <summary>Returns the number of keys.</summary>
    internal int Len()
    {
        return M?.Count ?? 0;
    }

    /// <summary>Returns an iterator over the keys.</summary>
    internal IEnumerable<TKey> Keys()
    {
        return M is null ? Array.Empty<TKey>() : M.Keys;
    }

    /// <summary>Returns an iterator over the per-key value lists.</summary>
    internal IEnumerable<List<TValue>> Values()
    {
        return M is null ? Array.Empty<List<TValue>>() : M.Values;
    }

    /// <summary>Removes all keys and values.</summary>
    internal void Clear()
    {
        M?.Clear();
    }
}

/// <summary>Provides the Go-style factory functions for multimaps.</summary>
internal static class MultiMap
{
    /// <summary>Creates an empty multimap with a size hint.</summary>
    internal static MultiMap<TKey, TValue> NewMultiMapWithSizeHint<TKey, TValue>(int hint)
        where TKey : notnull
    {
        return MultiMap<TKey, TValue>.CreateWithSizeHint(hint);
    }

    /// <summary>Groups items by applying <paramref name="groupId"/> in source order.</summary>
    internal static MultiMap<TKey, TValue> GroupBy<TKey, TValue>(
        IEnumerable<TValue>? items,
        Func<TValue, TKey> groupId)
        where TKey : notnull
    {
        var result = new MultiMap<TKey, TValue>();
        if (items is null)
        {
            return result;
        }

        foreach (var item in items)
        {
            result.Add(groupId(item), item);
        }

        return result;
    }
}
