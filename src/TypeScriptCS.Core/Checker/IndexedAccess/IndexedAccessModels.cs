// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go (propertiesTypes and
// indexedAccessTypes cache declarations), .reference/TypeScript/tsc/internal/checker/types.go
// (stringOrNumberType and noConstraintType).
// Apache-2.0 modifications: stores indexed-access cache keys in C# records while
// preserving the upstream type, include-flag, access-flag, and alias identity inputs.

namespace TypeScriptCS.Checker;

/// <summary>Cache key for <c>keyof</c> results over apparent properties and index signatures.</summary>
internal readonly record struct PropertiesTypesKey(
    TypeId TypeId,
    TypeFlags Include,
    bool IncludeOrigin);

internal partial class Checker
{
    /// <summary>Union of the primitive string and number types, matching <c>stringOrNumberType</c>.</summary>
    internal Type? StringOrNumberType;

    /// <summary>Caches <c>keyof</c> results computed from properties and index signatures.</summary>
    private Dictionary<PropertiesTypesKey, Type>? _propertiesTypes;

    /// <summary>Caches deferred indexed-access types by the upstream hash key.</summary>
    private Dictionary<CacheHashKey, Type>? _indexedAccessTypes;

    /// <summary>Sentinel marking a cached indexed-access constraint computation with no result.</summary>
    private Type? _indexedAccessNoConstraintType;

    /// <summary>Mapper replacing type parameters with the unique literal sentinel.</summary>
    private TypeMapper? _indexedAccessUniqueLiteralMapper;

    /// <summary>Tracks indexed-access constraint recursion for circularity protection.</summary>
    private readonly HashSet<Type> _indexedAccessConstraintStack =
        new(ReferenceEqualityComparer.Instance);

    /// <summary>Gets the number of cached property/key-set entries for verification.</summary>
    internal int PropertiesTypesCacheCount => _propertiesTypes?.Count ?? 0;

    /// <summary>Gets the number of cached deferred indexed-access entries for verification.</summary>
    internal int IndexedAccessTypeCacheCount => _indexedAccessTypes?.Count ?? 0;
}
