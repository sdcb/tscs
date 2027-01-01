// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the Apache License, Version 2.0.
// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/collections/cow.go.
// Modifications: C# port for TypeScriptCS; Apache-2.0.

namespace TypeScriptCS.Collections;

/// <summary>
/// A map that defers cloning an inherited backing map until the first mutation and
/// supports nested scopes sharing the parent's map for reads.
/// </summary>
internal sealed class CopyOnWriteMap<TKey, TValue>
    where TKey : notnull
{
    private Dictionary<TKey, TValue>? _map;
    private bool _owned;

    /// <summary>Returns the value for <paramref name="key"/> and whether it was present.</summary>
    internal (TValue Value, bool Found) Get(TKey key)
    {
        if (_map is not null && _map.TryGetValue(key, out var value))
        {
            return (value, true);
        }

        return (default!, false);
    }

    /// <summary>Reports whether <paramref name="key"/> is in the map.</summary>
    internal bool Has(TKey key)
    {
        return _map is not null && _map.ContainsKey(key);
    }

    /// <summary>Assigns a value, cloning inherited storage first when necessary.</summary>
    internal void Set(TKey key, TValue value)
    {
        EnsureOwned();
        _map![key] = value;
    }

    private void EnsureOwned()
    {
        if (_owned)
        {
            return;
        }

        _map = _map is null
            ? new Dictionary<TKey, TValue>()
            : new Dictionary<TKey, TValue>(_map);
        _owned = true;
    }

    /// <summary>
    /// Enters a scope and returns an action that restores this map to its current state.
    /// Mutations in the active scope clone inherited storage so the parent view is unchanged.
    /// </summary>
    internal Action EnterScope()
    {
        var savedMap = _map;
        var savedOwned = _owned;
        _owned = false;
        return () =>
        {
            _map = savedMap;
            _owned = savedOwned;
        };
    }
}

/// <summary>A copy-on-write set built on <see cref="CopyOnWriteMap{TKey, TValue}"/>.</summary>
internal sealed class CopyOnWriteSet<T>
    where T : notnull
{
    private readonly struct EmptyValue
    {
    }

    private readonly CopyOnWriteMap<T, EmptyValue> _map = new();

    /// <summary>Reports whether <paramref name="value"/> is in the set.</summary>
    internal bool Has(T value)
    {
        var (_, found) = _map.Get(value);
        return found;
    }

    /// <summary>Adds a value, cloning inherited storage first when necessary.</summary>
    internal void Add(T value)
    {
        _map.Set(value, default);
    }

    /// <summary>
    /// Enters a scope and returns an action that restores this set to its current state.
    /// Mutations in the active scope clone inherited storage so the parent view is unchanged.
    /// </summary>
    internal Action EnterScope()
    {
        return _map.EnterScope();
    }
}
