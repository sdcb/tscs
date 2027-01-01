// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: internal/checker/relater.go (Relation).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ported the per-checker relation cache to C# while preserving
// cache entries, default results, lazy map allocation, and reference identity.

using System.Collections.Generic;

namespace TypeScriptCS.Checker;

/// <summary>Stores completed results for one checker relation.</summary>
internal sealed class Relation
{
    private Dictionary<CacheHashKey, RelationComparisonResult>? _results;

    /// <summary>Returns the cached result, or <see cref="RelationComparisonResult.None"/>.</summary>
    internal RelationComparisonResult Get(CacheHashKey key)
    {
        if (_results is null)
        {
            return RelationComparisonResult.None;
        }

        return _results.TryGetValue(key, out RelationComparisonResult result)
            ? result
            : RelationComparisonResult.None;
    }

    /// <summary>Stores a completed relation result, allocating the map lazily.</summary>
    internal void Set(CacheHashKey key, RelationComparisonResult result)
    {
        _results ??= new Dictionary<CacheHashKey, RelationComparisonResult>();
        _results[key] = result;
    }

    /// <summary>Returns the number of completed relation entries.</summary>
    internal int Size() => _results?.Count ?? 0;
}
