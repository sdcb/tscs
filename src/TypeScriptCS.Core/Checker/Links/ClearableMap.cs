// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/checker/clearablemap.go and checker.go (CacheHashKey).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated the generation-cleared 128-bit-key map and cache key to C#.

using System.Diagnostics.CodeAnalysis;
using System.Numerics;

namespace TypeScriptCS.Checker;

/// <summary>Represents a 128-bit checker cache hash key split into low and high words.</summary>
internal readonly record struct CacheHashKey(ulong Lo, ulong Hi)
{
    /// <summary>Returns true when both 64-bit words are zero.</summary>
    internal bool IsZero() => Lo == 0 && Hi == 0;
}

/// <summary>
/// A hash table keyed by 128-bit keys that can be cleared in constant time. It is used for
/// short-lived caches that are cleared and reused many times: each entry records the generation
/// it was written in, and clearing starts a new one.
/// </summary>
internal struct ClearableMap<T>
{
    private Entry[]? _entries;
    private uint _generation;
    private int _count;
    private byte _shift;

    /// <summary>Gets the number of entries live in the current generation.</summary>
    internal int Count => _count;

    /// <summary>Gets the number of hash slots allocated by the table.</summary>
    internal int Capacity => _entries?.Length ?? 0;

    /// <summary>Gets the current generation marker.</summary>
    internal uint Generation => _generation;

    /// <summary>Gets the right-shift count used to reduce a hashed key to a table slot.</summary>
    internal byte Shift => _shift;

    /// <summary>Looks up a key, returning false when no entry is live in the current generation.</summary>
    internal bool Get(CacheHashKey key, [MaybeNullWhen(false)] out T value)
    {
        if (_count == 0)
        {
            value = default;
            return false;
        }

        Entry[] entries = _entries!;
        int mask = entries.Length - 1;
        for (int i = Slot(key); ; i = (i + 1) & mask)
        {
            ref Entry entry = ref entries[i];
            if (entry.Generation != _generation)
            {
                value = default;
                return false;
            }
            if (entry.Key == key)
            {
                value = entry.Value;
                return true;
            }
        }
    }

    /// <summary>Inserts or replaces an entry in the current generation.</summary>
    internal void Set(CacheHashKey key, T value)
    {
        if ((_count + 1) * 4 > (_entries?.Length ?? 0) * 3)
        {
            Grow();
        }

        Entry[] entries = _entries!;
        int mask = entries.Length - 1;
        for (int i = Slot(key); ; i = (i + 1) & mask)
        {
            ref Entry entry = ref entries[i];
            if (entry.Generation != _generation)
            {
                entry = new Entry { Key = key, Value = value, Generation = _generation };
                _count++;
                return;
            }
            if (entry.Key == key)
            {
                entry.Value = value;
                return;
            }
        }
    }

    /// <summary>Grows and rehashes the table, replacing all prior generation markers.</summary>
    private void Grow()
    {
        Entry[]? old = _entries;
        uint oldGeneration = _generation;
        int size = Math.Max((old?.Length ?? 0) * 2, 8);
        _entries = new Entry[size];
        _shift = (byte)(64 - BitOperations.TrailingZeroCount((uint)size));
        _generation = 1;
        _count = 0;
        if (old is not null)
        {
            for (int i = 0; i < old.Length; i++)
            {
                ref Entry entry = ref old[i];
                if (entry.Generation == oldGeneration)
                {
                    Set(entry.Key, entry.Value);
                }
            }
        }
    }

    /// <summary>Clears the map in constant time by advancing its generation marker.</summary>
    internal void Clear()
    {
        if (_count == 0)
        {
            return;
        }
        _count = 0;
        unchecked
        {
            _generation++;
        }
        if (_generation == 0)
        {
            if (_entries is not null)
            {
                Array.Clear(_entries, 0, _entries.Length);
            }
            _generation = 1;
        }
    }

    private int Slot(CacheHashKey key)
    {
        ulong hash = unchecked((key.Lo ^ key.Hi) * 0x9e3779b97f4a7c15UL);
        return (int)(hash >> _shift);
    }

    private struct Entry
    {
        internal CacheHashKey Key;
        internal T Value;
        internal uint Generation;
    }
}
