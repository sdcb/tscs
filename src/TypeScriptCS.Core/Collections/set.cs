// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the Apache License, Version 2.0.
// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/collections/set.go.
// Modifications: C# port for TypeScriptCS; Apache-2.0.

using System.Diagnostics.CodeAnalysis;

namespace TypeScriptCS.Collections;

/// <summary>A set backed by a hash set.</summary>
internal sealed class Set<T>
    where T : notnull
{
    /// <summary>Gets or sets the backing hash set; null denotes an unallocated map.</summary>
    internal HashSet<T>? M { get; set; }

    /// <summary>Creates an unallocated empty set.</summary>
    internal Set()
    {
    }

    /// <summary>Creates an empty set with storage reserved for a size hint.</summary>
    internal Set(int sizeHint)
    {
        M = new HashSet<T>(sizeHint);
    }

    /// <summary>Creates an empty set with storage reserved for a size hint.</summary>
    internal static Set<T> CreateWithSizeHint(int hint)
    {
        return new Set<T>(hint);
    }

    /// <summary>Adds a key to the set.</summary>
    internal void Add(T key)
    {
        M ??= new HashSet<T>();
        M.Add(key);
    }

    /// <summary>Adds the key and returns true only if it was not already present.</summary>
    internal bool AddIfAbsent(T key)
    {
        if (this.Has(key))
        {
            return false;
        }

        Add(key);
        return true;
    }

    /// <summary>Compares set contents; an unallocated map equals an empty map.</summary>
    internal bool Equals(Set<T>? other)
    {
        return Equals(this, other);
    }

    /// <summary>Compares two sets, treating two nil sets as equal.</summary>
    internal static bool Equals(Set<T>? set, Set<T>? other)
    {
        if (ReferenceEquals(set, other))
        {
            return true;
        }

        if (set is null || other is null)
        {
            return false;
        }

        var thisCount = set.M?.Count ?? 0;
        if (thisCount != (other.M?.Count ?? 0))
        {
            return false;
        }

        return set.M is null || other.M is null || set.M.SetEquals(other.M);
    }

    /// <summary>Returns a shallow clone, or null for a nil set.</summary>
    internal static Set<T>? CloneCore(Set<T>? set)
    {
        if (set is null)
        {
            return null;
        }

        return new Set<T>
        {
            M = set.M is null ? null : new HashSet<T>(set.M),
        };
    }

    /// <summary>Deletes a key from the set.</summary>
    internal void Delete(T key)
    {
        M?.Remove(key);
    }
}

/// <summary>Provides the Go-style factory functions for sets.</summary>
internal static class Set
{
    /// <summary>Creates an empty set with a size hint.</summary>
    internal static Set<T> NewSetWithSizeHint<T>(int hint)
        where T : notnull
    {
        return Set<T>.CreateWithSizeHint(hint);
    }

    /// <summary>Creates a set containing the supplied items.</summary>
    internal static Set<T> NewSetFromItems<T>(params T[]? items)
        where T : notnull
    {
        var set = new Set<T>();
        if (items is null)
        {
            return set;
        }

        foreach (var item in items)
        {
            set.Add(item);
        }

        return set;
    }
}

/// <summary>Provides null-receiver-compatible operations for sets.</summary>
internal static class SetExtensions
{
    /// <summary>Returns true if the set contains the key.</summary>
    internal static bool Has<T>(this Set<T>? set, T key)
        where T : notnull
    {
        return set?.M is not null && set.M.Contains(key);
    }

    /// <summary>Returns the number of keys, or zero for a nil set.</summary>
    internal static int Len<T>(this Set<T>? set)
        where T : notnull
    {
        return set?.M?.Count ?? 0;
    }

    /// <summary>Returns the backing set, or null for an unallocated or nil set.</summary>
    internal static HashSet<T>? Keys<T>(this Set<T>? set)
        where T : notnull
    {
        return set?.M;
    }

    /// <summary>Clears a set; a nil set is left unchanged.</summary>
    internal static void Clear<T>(this Set<T>? set)
        where T : notnull
    {
        set?.M?.Clear();
    }

    /// <summary>Returns a shallow clone, or null for a nil set.</summary>
    [return: NotNullIfNotNull(nameof(set))]
    internal static Set<T>? Clone<T>(this Set<T>? set)
        where T : notnull
    {
        return Set<T>.CloneCore(set);
    }

    /// <summary>Adds all keys from <paramref name="other"/> to this set.</summary>
    internal static void Union<T>(this Set<T>? set, Set<T>? other)
        where T : notnull
    {
        if ((set?.M?.Count ?? 0) == 0 && (other?.M?.Count ?? 0) == 0)
        {
            return;
        }

        if (set is null)
        {
            throw new InvalidOperationException("cannot modify nil Set");
        }

        if (set.M is null)
        {
            set.M = other!.M is null ? null : new HashSet<T>(other.M);
            return;
        }

        if (other is null)
        {
            throw new NullReferenceException();
        }

        if (other.M is not null)
        {
            foreach (var key in other.M)
            {
                set.M.Add(key);
            }
        }
    }

    /// <summary>Returns a clone with all keys from <paramref name="other"/> added.</summary>
    [return: NotNullIfNotNull(nameof(set))]
    internal static Set<T>? UnionedWith<T>(this Set<T>? set, Set<T>? other)
        where T : notnull
    {
        if (set is null && other is null)
        {
            return null;
        }

        if (set is null)
        {
            var result = new Set<T>();
            result.M = new HashSet<T>(other!.M?.Count ?? 0);
            if (other.M is not null)
            {
                foreach (var key in other.M)
                {
                    result.M.Add(key);
                }
            }

            return result;
        }

        var cloned = Set<T>.CloneCore(set)!;
        if (other is not null)
        {
            if (cloned.M is null)
            {
                cloned.M = new HashSet<T>(other.M?.Count ?? 0);
            }

            if (other.M is not null)
            {
                foreach (var key in other.M)
                {
                    cloned.M.Add(key);
                }
            }
        }

        return cloned;
    }

    /// <summary>Returns true if every key in a non-null set is present in <paramref name="other"/>.</summary>
    internal static bool IsSubsetOf<T>(this Set<T>? set, Set<T>? other)
        where T : notnull
    {
        if (set?.M is null)
        {
            return true;
        }

        foreach (var key in set.M)
        {
            if (other is null || !other.Has(key))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Returns true if both non-null sets share a key.</summary>
    internal static bool Intersects<T>(this Set<T>? set, Set<T>? other)
        where T : notnull
    {
        if (set?.M is null || other?.M is null)
        {
            return false;
        }

        foreach (var key in set.M)
        {
            if (other.M.Contains(key))
            {
                return true;
            }
        }

        return false;
    }
}
