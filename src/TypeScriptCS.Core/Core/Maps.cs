// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7), .reference/TypeScript/tsc/internal/core/core.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated map diff and copy helpers from Go to C# for TypeScriptCS.

namespace TypeScriptCS.Core;

/// <summary>Provides faithful C# equivalents of the upstream generic map helpers.</summary>
public static class Maps
{
    /// <summary>Compares two maps and notifies added, removed, and changed entries.</summary>
    public static void DiffMaps<K, V>(
        IReadOnlyDictionary<K, V>? m1,
        IReadOnlyDictionary<K, V>? m2,
        Action<K, V>? onAdded,
        Action<K, V>? onRemoved,
        Action<K, V, V>? onChanged)
        where K : notnull
    {
        DiffMapsFunc(
            m1,
            m2,
            static (a, b) => EqualityComparer<V>.Default.Equals(a, b),
            onAdded,
            onRemoved,
            onChanged);
    }

    /// <summary>Compares maps using equalValues and notifies in upstream callback phases.</summary>
    public static void DiffMapsFunc<K, V1, V2>(
        IReadOnlyDictionary<K, V1>? m1,
        IReadOnlyDictionary<K, V2>? m2,
        Func<V1, V2, bool> equalValues,
        Action<K, V2>? onAdded,
        Action<K, V1>? onRemoved,
        Action<K, V1, V2>? onChanged)
        where K : notnull
    {
        if (onAdded is not null && m2 is not null)
        {
            foreach (KeyValuePair<K, V2> entry in m2)
            {
                if (m1 is null || !m1.ContainsKey(entry.Key))
                {
                    onAdded(entry.Key, entry.Value);
                }
            }
        }

        if (onChanged is null && onRemoved is null)
        {
            return;
        }

        if (m1 is not null)
        {
            foreach (KeyValuePair<K, V1> entry in m1)
            {
                if (m2 is not null && m2.TryGetValue(entry.Key, out V2? v2))
                {
                    if (onChanged is not null && !equalValues(entry.Value, v2!))
                    {
                        onChanged(entry.Key, entry.Value, v2!);
                    }
                }
                else
                {
                    onRemoved!(entry.Key, entry.Value);
                }
            }
        }
    }

    /// <summary>Copies src into dst, or clones src when dst is null.</summary>
    public static Dictionary<K, V>? CopyMapInto<K, V>(
        Dictionary<K, V>? dst,
        IReadOnlyDictionary<K, V>? src)
        where K : notnull
    {
        if (dst is null)
        {
            if (src is null)
            {
                return null;
            }

            Dictionary<K, V> clone = new(src.Count);
            foreach (KeyValuePair<K, V> entry in src)
            {
                clone[entry.Key] = entry.Value;
            }
            return clone;
        }

        if (src is not null)
        {
            foreach (KeyValuePair<K, V> entry in src)
            {
                dst[entry.Key] = entry.Value;
            }
        }
        return dst;
    }
}
