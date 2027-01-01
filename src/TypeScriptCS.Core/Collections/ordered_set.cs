// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the Apache License, Version 2.0.
// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/collections/ordered_set.go.
// Modifications: C# port for TypeScriptCS; Apache-2.0.

namespace TypeScriptCS.Collections;

/// <summary>An insertion ordered set.</summary>
internal sealed class OrderedSet<T>
    where T : notnull
{
    private readonly OrderedMap<T, EmptyValue> _map;

    private readonly struct EmptyValue
    {
    }

    /// <summary>Creates an empty ordered set.</summary>
    internal OrderedSet()
    {
        _map = new OrderedMap<T, EmptyValue>();
    }

    /// <summary>Creates an empty ordered set with storage reserved for a size hint.</summary>
    internal OrderedSet(int sizeHint)
    {
        _map = OrderedMap<T, EmptyValue>.CreateWithSizeHint(sizeHint);
    }

    /// <summary>Creates an empty ordered set with storage reserved for a size hint.</summary>
    internal static OrderedSet<T> CreateWithSizeHint(int hint)
    {
        return new OrderedSet<T>(hint);
    }

    /// <summary>Adds a value to the set.</summary>
    internal void Add(T value)
    {
        _map.Set(value, default);
    }

    /// <summary>Returns true if the set contains the value.</summary>
    internal bool Has(T value)
    {
        return _map.Has(value);
    }

    /// <summary>Deletes a value from the set.</summary>
    internal bool Delete(T value)
    {
        var (_, deleted) = _map.Delete(value);
        return deleted;
    }

    /// <summary>Returns an iterator over values in insertion order.</summary>
    internal IEnumerable<T> Values()
    {
        return _map.Keys();
    }

    /// <summary>Removes all elements and retains allocated storage.</summary>
    internal void Clear()
    {
        _map.Clear();
    }

    /// <summary>Returns the number of elements in the set.</summary>
    internal int Size()
    {
        return _map.Size();
    }

    /// <summary>Returns a shallow clone of the set.</summary>
    internal OrderedSet<T> Clone()
    {
        return new OrderedSet<T>(_map.Clone());
    }

    private OrderedSet(OrderedMap<T, EmptyValue> map)
    {
        _map = map;
    }
}

/// <summary>Provides the Go-style factory functions for ordered sets.</summary>
internal static class OrderedSet
{
    /// <summary>Creates an empty ordered set with a size hint.</summary>
    internal static OrderedSet<T> NewOrderedSetWithSizeHint<T>(int hint)
        where T : notnull
    {
        return OrderedSet<T>.CreateWithSizeHint(hint);
    }
}
