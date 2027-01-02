// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/checker/checker.go (union construction, sorting,
// reduction, and caches), internal/checker/utilities.go (CompareTypes).
// Apache-2.0 modifications: ported the primitive and literal union pipeline.
// Cache keys reuse the shared Checker.Links CacheHashKey storage and hash the
// upstream serialized byte stream with deterministic 128-bit FNV-1a until the
// external xxh3 digest is available. Type ordering follows upstream CompareTypes;
// unported template-reduction and subtype-reduction branches fail explicitly.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;
using TypeScriptCS.Ast;
using AstApi = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Checker;

/// <summary>Fast-path cache key for unioning two values where at least one is already a union.</summary>
internal readonly record struct UnionOfUnionKey(
    TypeId Id1,
    TypeId Id2,
    UnionReduction Reduction,
    CacheHashKey Alias);

/// <summary>Builds upstream cache-key byte streams in little-endian order.</summary>
internal sealed class KeyBuilder
{
    private readonly List<byte> _bytes = new(192);

    internal CacheHashKey Hash()
    {
        // Standard 128-bit FNV-1a offset basis and prime. The resulting low/high
        // words populate the shared CacheHashKey without redefining its contract.
        UInt128 hash = new UInt128(0x6c62272e07bb0142UL, 0x62b821756295c58dUL);
        UInt128 prime = new UInt128(0x0000000001000000UL, 0x000000000000013BUL);
        for (int index = 0; index < _bytes.Count; index++)
        {
            hash = unchecked((hash ^ _bytes[index]) * prime);
        }

        return new CacheHashKey((ulong)hash, (ulong)(hash >> 64));
    }

    internal void WriteByte(byte value) => _bytes.Add(value);

    internal void WriteString(string value)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(value);
        _bytes.AddRange(bytes);
    }

    internal void WriteUInt32(uint value)
    {
        Span<byte> buffer = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(buffer, value);
        for (int index = 0; index < buffer.Length; index++)
        {
            _bytes.Add(buffer[index]);
        }
    }

    internal void WriteUInt64(ulong value)
    {
        Span<byte> buffer = stackalloc byte[8];
        BinaryPrimitives.WriteUInt64LittleEndian(buffer, value);
        for (int index = 0; index < buffer.Length; index++)
        {
            _bytes.Add(buffer[index]);
        }
    }

    internal void WriteInt(int value) => WriteUInt64(unchecked((ulong)value));

    internal void WriteNodeId(NodeId id) => WriteUInt64((ulong)id);

    internal void WriteNode(Node? node)
    {
        if (node is not null)
        {
            WriteNodeId(AstApi.GetNodeId(node));
        }
    }

    internal void WriteSymbol(Symbol? symbol)
    {
        ulong id = symbol is null ? 0UL : (ulong)AstApi.GetSymbolId(symbol);
        WriteUInt64(id);
    }

    internal void WriteType(Type type) => WriteUInt32((uint)type.Id().Value);

    internal void WriteTypes(Type[]? types)
    {
        int length = types?.Length ?? 0;
        WriteInt(length);
        if (types is null)
        {
            return;
        }

        for (int index = 0; index < length; index++)
        {
            WriteType(types[index]);
        }
    }

    internal void WriteAlias(TypeAlias? alias)
    {
        if (alias is null)
        {
            WriteByte(0);
            return;
        }

        WriteByte(1);
        WriteSymbol(alias.Symbol());
        WriteTypes(alias.TypeArguments());
    }
}

internal partial class Checker
{
    private Dictionary<CacheHashKey, Type>? UnionTypeCache;
    private Dictionary<UnionOfUnionKey, Type>? UnionOfUnionTypeCache;

    /// <summary>Enumerates all interned union types in cache order.</summary>
    internal IEnumerable<Type> UnionTypes()
    {
        if (UnionTypeCache is null)
        {
            yield break;
        }

        foreach (Type type in UnionTypeCache.Values)
        {
            yield return type;
        }
    }

    /// <summary>Returns the number of cached union-of-union fast-path entries.</summary>
    internal int UnionOfUnionTypeCount() => UnionOfUnionTypeCache?.Count ?? 0;

    internal static CacheHashKey GetTypeListKey(Type[]? types)
    {
        var builder = new KeyBuilder();
        builder.WriteTypes(types);
        return builder.Hash();
    }

    internal static CacheHashKey GetAliasKey(TypeAlias? alias)
    {
        var builder = new KeyBuilder();
        builder.WriteAlias(alias);
        return builder.Hash();
    }

    internal static CacheHashKey GetUnionKey(Type[] types, Type? origin, TypeAlias? alias)
    {
        var builder = new KeyBuilder();
        if (origin is null)
        {
            builder.WriteTypes(types);
        }
        else if ((origin.Flags() & TypeFlags.Union) != 0)
        {
            builder.WriteByte((byte)'|');
            builder.WriteTypes(origin.Types());
        }
        else if ((origin.Flags() & TypeFlags.Intersection) != 0)
        {
            builder.WriteByte((byte)'&');
            builder.WriteTypes(origin.Types());
        }
        else if ((origin.Flags() & TypeFlags.Index) != 0)
        {
            builder.WriteByte((byte)'#');
            builder.WriteType(origin);
            builder.WriteByte((byte)'|');
            builder.WriteTypes(types);
        }
        else
        {
            throw new InvalidOperationException("Unhandled case in getUnionKey");
        }

        builder.WriteAlias(alias);
        return builder.Hash();
    }

    /// <summary>Constructs or retrieves the canonical literal-reduced union.</summary>
    internal Type GetUnionType(Type[]? types) =>
        GetUnionTypeEx(types, UnionReduction.Literal, null, null);

    /// <summary>Constructs or retrieves a union with the supplied reduction mode, alias, and origin.</summary>
    internal Type GetUnionTypeEx(
        Type[]? types,
        UnionReduction unionReduction,
        TypeAlias? alias,
        Type? origin)
    {
        RequirePrimitiveTypesInitialized();
        if (types is null || types.Length == 0)
        {
            return RequireInitializedType(NeverType, nameof(NeverType));
        }

        if (types.Length == 1)
        {
            return types[0];
        }

        if (types.Length == 2 &&
            origin is null &&
            ((types[0].Flags() & TypeFlags.Union) != 0 || (types[1].Flags() & TypeFlags.Union) != 0))
        {
            TypeId id1 = types[0].Id();
            TypeId id2 = types[1].Id();
            if (id1 > id2)
            {
                (id1, id2) = (id2, id1);
            }

            UnionOfUnionTypeCache ??= new Dictionary<UnionOfUnionKey, Type>();
            var key = new UnionOfUnionKey(id1, id2, unionReduction, GetAliasKey(alias));
            if (!UnionOfUnionTypeCache.TryGetValue(key, out Type? cached))
            {
                cached = GetUnionTypeWorker(types, unionReduction, alias, null);
                UnionOfUnionTypeCache[key] = cached;
            }

            return cached;
        }

        return GetUnionTypeWorker(types, unionReduction, alias, origin);
    }

    private Type GetUnionTypeWorker(
        Type[] types,
        UnionReduction unionReduction,
        TypeAlias? alias,
        Type? origin)
    {
        (Type[] typeSet, TypeFlags includes) = AddTypesToUnion(types);
        if (unionReduction != UnionReduction.None)
        {
            if ((includes & TypeFlags.AnyOrUnknown) != 0)
            {
                if ((includes & TypeFlags.Any) != 0)
                {
                    if ((includes & TypeFlags.IncludesWildcard) != 0)
                    {
                        return RequireInitializedType(WildcardType, nameof(WildcardType));
                    }

                    if ((includes & TypeFlags.IncludesError) != 0)
                    {
                        return RequireInitializedType(ErrorType, nameof(ErrorType));
                    }

                    return RequireInitializedType(AnyType, nameof(AnyType));
                }

                return RequireInitializedType(UnknownType, nameof(UnknownType));
            }

            if ((includes & TypeFlags.Undefined) != 0 &&
                typeSet.Length >= 2 &&
                ReferenceEquals(typeSet[0], UndefinedType) &&
                ReferenceEquals(typeSet[1], MissingType))
            {
                var withoutMissing = new Type[typeSet.Length - 1];
                withoutMissing[0] = typeSet[0];
                Array.Copy(typeSet, 2, withoutMissing, 1, typeSet.Length - 2);
                typeSet = withoutMissing;
            }

            if ((includes & (TypeFlags.Enum | TypeFlags.Literal | TypeFlags.UniqueESSymbol |
                             TypeFlags.TemplateLiteral | TypeFlags.StringMapping)) != 0 ||
                ((includes & TypeFlags.Void) != 0 && (includes & TypeFlags.Undefined) != 0))
            {
                typeSet = RemoveRedundantLiteralTypes(
                    typeSet,
                    includes,
                    (unionReduction & UnionReduction.Subtype) != 0);
            }

            if ((includes & TypeFlags.StringLiteral) != 0 &&
                (includes & (TypeFlags.TemplateLiteral | TypeFlags.StringMapping)) != 0)
            {
                throw new InvalidOperationException(
                    "Template literal union reduction requires the template-literal type slice.");
            }

            if ((includes & TypeFlags.IncludesConstrainedTypeVariable) != 0)
            {
                throw new InvalidOperationException(
                    "Constrained type-variable union reduction requires constraint resolution.");
            }

            if (unionReduction == UnionReduction.Subtype)
            {
                throw new InvalidOperationException(
                    "Subtype union reduction requires the relation checker.");
            }

            if (typeSet.Length == 0)
            {
                if ((includes & TypeFlags.Null) != 0)
                {
                    return (includes & TypeFlags.IncludesNonWideningType) != 0
                        ? RequireInitializedType(NullType, nameof(NullType))
                        : RequireInitializedType(NullWideningType, nameof(NullWideningType));
                }

                if ((includes & TypeFlags.Undefined) != 0)
                {
                    return (includes & TypeFlags.IncludesNonWideningType) != 0
                        ? RequireInitializedType(UndefinedType, nameof(UndefinedType))
                        : RequireInitializedType(UndefinedWideningType, nameof(UndefinedWideningType));
                }

                return RequireInitializedType(NeverType, nameof(NeverType));
            }
        }

        if (origin is null && (includes & TypeFlags.Union) != 0)
        {
            List<Type> namedUnions = AddNamedUnions([], types);
            var namedTypes = new HashSet<Type>();
            foreach (Type union in namedUnions)
            {
                Type[] unionTypes = union.Types() ?? [];
                for (int index = 0; index < unionTypes.Length; index++)
                {
                    namedTypes.Add(unionTypes[index]);
                }
            }

            var reducedTypes = new List<Type>();
            for (int index = 0; index < typeSet.Length; index++)
            {
                if (!namedTypes.Contains(typeSet[index]))
                {
                    reducedTypes.Add(typeSet[index]);
                }
            }

            if (alias is null && namedUnions.Count == 1 && reducedTypes.Count == 0)
            {
                return namedUnions[0];
            }

            int namedTypesCount = 0;
            for (int index = 0; index < namedUnions.Count; index++)
            {
                namedTypesCount += namedUnions[index].Types()?.Length ?? 0;
            }

            if (namedTypesCount + reducedTypes.Count == typeSet.Length)
            {
                for (int index = 0; index < namedUnions.Count; index++)
                {
                    InsertType(reducedTypes, namedUnions[index]);
                }

                origin = NewUnionType(ObjectFlags.None, reducedTypes.ToArray());
            }
        }

        ObjectFlags objectFlags = (includes & TypeFlags.NotPrimitiveUnion) != 0
            ? ObjectFlags.None
            : ObjectFlags.PrimitiveUnion;
        if ((includes & TypeFlags.Intersection) != 0)
        {
            objectFlags |= ObjectFlags.ContainsIntersections;
        }

        return GetUnionTypeFromSortedList(typeSet, objectFlags, alias, origin);
    }

    /// <summary>Creates or returns the cached union for an already sorted, deduplicated list.</summary>
    internal Type GetUnionTypeFromSortedList(
        Type[] types,
        ObjectFlags precomputedObjectFlags,
        TypeAlias? alias,
        Type? origin)
    {
        if (types.Length == 0)
        {
            return RequireInitializedType(NeverType, nameof(NeverType));
        }

        if (types.Length == 1)
        {
            return types[0];
        }

        CacheHashKey key = GetUnionKey(types, origin, alias);
        UnionTypeCache ??= new Dictionary<CacheHashKey, Type>();
        if (!UnionTypeCache.TryGetValue(key, out Type? type))
        {
            type = NewUnionType(
                precomputedObjectFlags | GetPropagatingFlagsOfTypes(types, TypeFlags.Nullable),
                types);
            type.AsUnionType().OriginData = origin;
            type.AliasValue = alias;
            if (types.Length == 2 &&
                (types[0].Flags() & TypeFlags.BooleanLiteral) != 0 &&
                (types[1].Flags() & TypeFlags.BooleanLiteral) != 0)
            {
                type.FlagsValue |= TypeFlags.Boolean;
            }

            UnionTypeCache[key] = type;
        }

        return type;
    }

    /// <summary>Flattens source unions, filters widened nullable types, sorts, and deduplicates.</summary>
    private (Type[] Types, TypeFlags Includes) AddTypesToUnion(Type[] sourceTypes)
    {
        TypeFlags includes = TypeFlags.None;
        var types = new List<Type>(sourceTypes.Length);

        void AddType(Type type)
        {
            TypeFlags flags = type.Flags();
            if ((flags & TypeFlags.Never) != 0)
            {
                return;
            }

            includes |= flags & TypeFlags.IncludesMask;
            if ((flags & TypeFlags.Instantiable) != 0)
            {
                includes |= TypeFlags.IncludesInstantiable;
            }

            if ((flags & TypeFlags.Intersection) != 0 &&
                (type.ObjectFlags() & ObjectFlags.IsConstrainedTypeVariable) != 0)
            {
                includes |= TypeFlags.IncludesConstrainedTypeVariable;
            }

            if (ReferenceEquals(type, WildcardType))
            {
                includes |= TypeFlags.IncludesWildcard;
            }

            if (IsErrorType(type))
            {
                includes |= TypeFlags.IncludesError;
            }

            if (!StrictNullChecks && (flags & TypeFlags.Nullable) != 0)
            {
                if ((type.ObjectFlags() & ObjectFlags.ContainsWideningType) == 0)
                {
                    includes |= TypeFlags.IncludesNonWideningType;
                }

                return;
            }

            types.Add(type);
        }

        Type? lastType = null;
        for (int index = 0; index < sourceTypes.Length; index++)
        {
            Type type = sourceTypes[index];
            if (!ReferenceEquals(type, lastType))
            {
                if ((type.Flags() & TypeFlags.Union) != 0)
                {
                    UnionType union = type.AsUnionType();
                    if (type.AliasValue is not null || union.OriginData is not null)
                    {
                        includes |= TypeFlags.Union;
                    }

                    Type[] constituents = union.TypesData ?? [];
                    for (int constituentIndex = 0; constituentIndex < constituents.Length; constituentIndex++)
                    {
                        AddType(constituents[constituentIndex]);
                    }
                }
                else
                {
                    AddType(type);
                }

                lastType = type;
            }
        }

        if (types.Count >= 2)
        {
            StableSortTypes(types);
            int unique = 1;
            for (int index = 1; index < types.Count; index++)
            {
                Type type = types[index];
                if (!ReferenceEquals(type, types[unique - 1]))
                {
                    types[unique] = type;
                    unique++;
                }
            }

            if (unique < types.Count)
            {
                types.RemoveRange(unique, types.Count - unique);
            }
        }

        return ([.. types], includes);
    }

    private List<Type> AddNamedUnions(List<Type> namedUnions, Type[] types)
    {
        for (int index = 0; index < types.Length; index++)
        {
            Type type = types[index];
            if ((type.Flags() & TypeFlags.Union) == 0)
            {
                continue;
            }

            UnionType union = type.AsUnionType();
            if (type.AliasValue is not null ||
                (union.OriginData is not null && (union.OriginData.Flags() & TypeFlags.Union) == 0))
            {
                if (!ContainsReference(namedUnions, type))
                {
                    namedUnions.Add(type);
                }
            }
            else if (union.OriginData is not null && (union.OriginData.Flags() & TypeFlags.Union) != 0)
            {
                AddNamedUnions(namedUnions, union.OriginData.Types() ?? []);
            }
        }

        return namedUnions;
    }

    private Type[] RemoveRedundantLiteralTypes(
        Type[] types,
        TypeFlags includes,
        bool reduceVoidUndefined)
    {
        var remaining = new List<Type>(types);
        for (int index = remaining.Count - 1; index >= 0; index--)
        {
            Type type = remaining[index];
            TypeFlags flags = type.Flags();
            bool remove =
                ((flags & (TypeFlags.StringLiteral | TypeFlags.TemplateLiteral | TypeFlags.StringMapping)) != 0 &&
                 (includes & TypeFlags.String) != 0) ||
                ((flags & TypeFlags.NumberLiteral) != 0 && (includes & TypeFlags.Number) != 0) ||
                ((flags & TypeFlags.BigIntLiteral) != 0 && (includes & TypeFlags.BigInt) != 0) ||
                ((flags & TypeFlags.UniqueESSymbol) != 0 && (includes & TypeFlags.ESSymbol) != 0) ||
                (reduceVoidUndefined && (flags & TypeFlags.Undefined) != 0 && (includes & TypeFlags.Void) != 0) ||
                (IsFreshLiteralType(type) &&
                 type.AsLiteralType().RegularTypeData is Type regular &&
                 ContainsType(remaining, regular));
            if (remove)
            {
                remaining.RemoveAt(index);
            }
        }

        return [.. remaining];
    }

    /// <summary>Returns propagating object flags from non-excluded union constituents.</summary>
    internal ObjectFlags GetPropagatingFlagsOfTypes(Type[] types, TypeFlags excludeKinds)
    {
        ObjectFlags result = ObjectFlags.None;
        for (int index = 0; index < types.Length; index++)
        {
            Type type = types[index];
            if ((type.Flags() & excludeKinds) == 0)
            {
                result |= type.ObjectFlags();
            }
        }

        return result & ObjectFlags.PropagatingFlags;
    }

    private bool IsErrorType(Type type) =>
        ReferenceEquals(type, ErrorType) ||
        ((type.Flags() & TypeFlags.Any) != 0 && type.AliasValue is not null);

    private void StableSortTypes(List<Type> types)
    {
        if (types.Count <= 1)
        {
            return;
        }

        Type[] source = [.. types];
        var buffer = new Type[source.Length];
        StableSort(source, buffer, 0, source.Length);
        for (int index = 0; index < source.Length; index++)
        {
            types[index] = source[index];
        }
    }

    private void StableSort(Type[] source, Type[] buffer, int start, int end)
    {
        if (end - start <= 1)
        {
            return;
        }

        int middle = start + ((end - start) >> 1);
        StableSort(source, buffer, start, middle);
        StableSort(source, buffer, middle, end);
        int left = start;
        int right = middle;
        int output = start;
        while (left < middle && right < end)
        {
            if (CompareTypes(source[left], source[right]) <= 0)
            {
                buffer[output++] = source[left++];
            }
            else
            {
                buffer[output++] = source[right++];
            }
        }

        while (left < middle)
        {
            buffer[output++] = source[left++];
        }

        while (right < end)
        {
            buffer[output++] = source[right++];
        }

        Array.Copy(buffer, start, source, start, end - start);
    }

    private bool ContainsReference(List<Type> types, Type target)
    {
        for (int index = 0; index < types.Count; index++)
        {
            if (ReferenceEquals(types[index], target))
            {
                return true;
            }
        }

        return false;
    }

    private bool ContainsType(IReadOnlyList<Type> sortedTypes, Type target) =>
        BinarySearchType(sortedTypes, target) >= 0;

    private bool InsertType(List<Type> sortedTypes, Type target)
    {
        int index = BinarySearchType(sortedTypes, target);
        if (index < 0)
        {
            sortedTypes.Insert(~index, target);
            return true;
        }

        return false;
    }

    /// <summary>Maps every constituent of a union and interns the result when it changes.</summary>
    internal Type? MapType(Type type, Func<Type, Type?> mapper) =>
        MapTypeEx(type, mapper, noReductions: false);

    /// <summary>Maps a type or union constituents, optionally suppressing union reductions.</summary>
    internal Type? MapTypeEx(Type type, Func<Type, Type?> mapper, bool noReductions)
    {
        if ((type.Flags() & TypeFlags.Never) != 0)
        {
            return type;
        }

        if ((type.Flags() & TypeFlags.Union) == 0)
        {
            return mapper(type);
        }

        UnionType union = type.AsUnionType();
        Type[]? types = union.TypesData;
        if (union.OriginData is not null && (union.OriginData.Flags() & TypeFlags.Union) != 0)
        {
            types = union.OriginData.Types();
        }

        if (types is null)
        {
            return type;
        }

        var mappedTypes = new List<Type>();
        bool changed = false;
        for (int index = 0; index < types.Length; index++)
        {
            Type source = types[index];
            Type? mapped = (source.Flags() & TypeFlags.Union) != 0
                ? MapTypeEx(source, mapper, noReductions)
                : mapper(source);
            if (!ReferenceEquals(mapped, source) && !changed)
            {
                changed = true;
                for (int prefixIndex = 0; prefixIndex < index; prefixIndex++)
                {
                    mappedTypes.Add(types[prefixIndex]);
                }
            }

            if (changed && mapped is not null)
            {
                mappedTypes.Add(mapped);
            }
        }

        if (!changed)
        {
            return type;
        }

        if (mappedTypes.Count == 0)
        {
            return null;
        }

        return GetUnionTypeEx(
            mappedTypes.ToArray(),
            noReductions ? UnionReduction.None : UnionReduction.Literal,
            null,
            null);
    }

    private int BinarySearchType(IReadOnlyList<Type> sortedTypes, Type target)
    {
        int low = 0;
        int high = sortedTypes.Count - 1;
        while (low <= high)
        {
            int middle = low + ((high - low) >> 1);
            int comparison = CompareTypes(sortedTypes[middle], target);
            if (comparison == 0)
            {
                return middle;
            }

            if (comparison < 0)
            {
                low = middle + 1;
            }
            else
            {
                high = middle - 1;
            }
        }

        return ~low;
    }

    /// <summary>Compares types using the upstream flag, name, and type-specific ordering.</summary>
    internal int CompareTypes(Type? t1, Type? t2)
    {
        if (ReferenceEquals(t1, t2))
        {
            return 0;
        }

        if (t1 is null)
        {
            return -1;
        }

        if (t2 is null)
        {
            return 1;
        }

        if (!ReferenceEquals(t1.Owner(), t2.Owner()))
        {
            throw new InvalidOperationException("Cannot compare types from different checkers");
        }

        int flagsComparison = GetSortOrderFlags(t1) - GetSortOrderFlags(t2);
        if (flagsComparison != 0)
        {
            return flagsComparison;
        }

        int nameComparison = CompareTypeNames(t1, t2);
        if (nameComparison != 0)
        {
            return nameComparison;
        }

        if ((t1.Flags() & (TypeFlags.Any | TypeFlags.Unknown | TypeFlags.String | TypeFlags.Number |
                           TypeFlags.Boolean | TypeFlags.BigInt | TypeFlags.ESSymbol | TypeFlags.Void |
                           TypeFlags.Undefined | TypeFlags.Null | TypeFlags.Never | TypeFlags.NonPrimitive)) != 0)
        {
            // Distinguished only by type IDs below.
        }
        else if ((t1.Flags() & TypeFlags.Object) != 0)
        {
            // Order instantiation expression types without relying on lazy symbol IDs.
            // Order other unnamed or identically named object types by symbol.
            if ((t1.ObjectFlags() & ObjectFlags.InstantiationExpressionType) != 0 &&
                (t2.ObjectFlags() & ObjectFlags.InstantiationExpressionType) != 0)
            {
                Node? declaration1 = null;
                Node? declaration2 = null;
                Node[]? declarations1 = t1.SymbolValue?.Declarations();
                Node[]? declarations2 = t2.SymbolValue?.Declarations();
                if (declarations1 is { Length: > 0 })
                {
                    declaration1 = declarations1[0];
                }

                if (declarations2 is { Length: > 0 })
                {
                    declaration2 = declarations2[0];
                }

                // A single instantiation expression can produce multiple types for union constituents,
                // so compare their source declarations before comparing the shared expression node.
                int comparison = CompareNodes(declaration1, declaration2);
                if (comparison != 0)
                {
                    return comparison;
                }

                comparison = CompareNodes(
                    t1.AsInstantiationExpressionType().Node,
                    t2.AsInstantiationExpressionType().Node);
                if (comparison != 0)
                {
                    return comparison;
                }
            }
            else
            {
                int symbolComparison = CompareSymbols(t1.SymbolValue, t2.SymbolValue);
                if (symbolComparison != 0)
                {
                    return symbolComparison;
                }
            }

            // When object types have the same or no symbol, order by kind.
            // Type references are ordered before other kinds.
            bool reference1 = (t1.ObjectFlags() & ObjectFlags.Reference) != 0;
            bool reference2 = (t2.ObjectFlags() & ObjectFlags.Reference) != 0;
            if (reference1 && reference2)
            {
                TypeReference r1 = t1.AsTypeReference()!;
                TypeReference r2 = t2.AsTypeReference()!;
                if ((r1.TargetData!.ObjectFlags() & ObjectFlags.Tuple) != 0 &&
                    (r2.TargetData!.ObjectFlags() & ObjectFlags.Tuple) != 0)
                {
                    int tupleComparison = CompareTupleTypes(
                        r1.TargetData.AsTupleType(),
                        r2.TargetData.AsTupleType());
                    if (tupleComparison != 0)
                    {
                        return tupleComparison;
                    }
                }

                if (r1.Node is null && r2.Node is null)
                {
                    int argumentsComparison = CompareTypeLists(
                        r1.ResolvedTypeArguments,
                        r2.ResolvedTypeArguments);
                    if (argumentsComparison != 0)
                    {
                        return argumentsComparison;
                    }
                }
                else
                {
                    // Deferred type references with the same target are ordered by the source
                    // location of the reference, then by their associated type mappers.
                    int comparison = CompareNodes(r1.Node, r2.Node);
                    if (comparison != 0)
                    {
                        return comparison;
                    }

                    comparison = CompareTypeMappers(
                        t1.AsObjectType()!.Mapper,
                        t2.AsObjectType()!.Mapper);
                    if (comparison != 0)
                    {
                        return comparison;
                    }
                }
            }
            else if (reference1)
            {
                return -1;
            }
            else if (reference2)
            {
                return 1;
            }
            else
            {
                // Order unnamed non-reference object types by kind and instantiation data.
                int comparison = (int)(t1.ObjectFlags() & ObjectFlags.ObjectTypeKindMask) -
                    (int)(t2.ObjectFlags() & ObjectFlags.ObjectTypeKindMask);
                if (comparison != 0)
                {
                    return comparison;
                }

                if ((t1.ObjectFlags() & ObjectFlags.ReverseMapped) != 0)
                {
                    ReverseMappedType r1 = t1.AsReverseMappedType();
                    ReverseMappedType r2 = t2.AsReverseMappedType();
                    comparison = CompareTypes(r1.Source, r2.Source);
                    if (comparison != 0)
                    {
                        return comparison;
                    }

                    comparison = CompareTypes(r1.MappedType, r2.MappedType);
                    if (comparison != 0)
                    {
                        return comparison;
                    }

                    comparison = CompareTypes(r1.ConstraintType, r2.ConstraintType);
                    if (comparison != 0)
                    {
                        return comparison;
                    }
                }

                TypeMapper? m1 = t1.AsObjectType()!.Mapper;
                TypeMapper? m2 = t2.AsObjectType()!.Mapper;
                if ((t1.ObjectFlags() & ObjectFlags.Mapped) != 0)
                {
                    // instantiateAnonymousType prepends a fresh type parameter mapping.
                    // Compare the effective instantiation, not the identity of that fresh parameter.
                    if (m1 is not null)
                    {
                        m1 = ((CompositeTypeMapper)m1).M2;
                    }

                    if (m2 is not null)
                    {
                        m2 = ((CompositeTypeMapper)m2).M2;
                    }
                }

                comparison = CompareTypeMappers(m1, m2);
                if (comparison != 0)
                {
                    return comparison;
                }
            }
        }
        else if ((t1.Flags() & TypeFlags.Union) != 0)
        {
            Type? origin1 = t1.AsUnionType().OriginData;
            Type? origin2 = t2.AsUnionType().OriginData;
            if (origin1 is null && origin2 is null)
            {
                int comparison = CompareTypeLists(t1.Types(), t2.Types());
                if (comparison != 0)
                {
                    return comparison;
                }
            }
            else if (origin1 is null)
            {
                return 1;
            }
            else if (origin2 is null)
            {
                return -1;
            }
            else
            {
                int comparison = CompareTypes(origin1, origin2);
                if (comparison != 0)
                {
                    return comparison;
                }
            }
        }
        else if ((t1.Flags() & TypeFlags.Intersection) != 0)
        {
            int comparison = CompareTypeLists(t1.Types(), t2.Types());
            if (comparison != 0)
            {
                return comparison;
            }
        }
        else if ((t1.Flags() & (TypeFlags.Enum | TypeFlags.EnumLiteral | TypeFlags.UniqueESSymbol)) != 0)
        {
            int comparison = CompareSymbols(t1.Symbol(), t2.Symbol());
            if (comparison != 0)
            {
                return comparison;
            }
        }
        else if ((t1.Flags() & TypeFlags.StringLiteral) != 0)
        {
            int comparison = string.CompareOrdinal(
                GetStringLiteralValue(t1),
                GetStringLiteralValue(t2));
            if (comparison != 0)
            {
                return comparison;
            }
        }
        else if ((t1.Flags() & TypeFlags.NumberLiteral) != 0)
        {
            int comparison = GetNumberLiteralValue(t1).Value.CompareTo(GetNumberLiteralValue(t2).Value);
            if (comparison != 0)
            {
                return comparison;
            }
        }
        else if ((t1.Flags() & TypeFlags.BigIntLiteral) != 0)
        {
            int comparison = GetBigIntLiteralValue(t1).Compare(GetBigIntLiteralValue(t2));
            if (comparison != 0)
            {
                return comparison;
            }
        }
        else if ((t1.Flags() & TypeFlags.BooleanLiteral) != 0)
        {
            bool value1 = GetBooleanLiteralValue(t1);
            bool value2 = GetBooleanLiteralValue(t2);
            if (value1 != value2)
            {
                return value1 ? 1 : -1;
            }
        }
        else if ((t1.Flags() & TypeFlags.TypeParameter) != 0)
        {
            int comparison = CompareSymbols(t1.Symbol(), t2.Symbol());
            if (comparison != 0)
            {
                return comparison;
            }
        }
        else if ((t1.Flags() & TypeFlags.Index) != 0)
        {
            int comparison = CompareTypes(t1.AsIndexType().TargetData, t2.AsIndexType().TargetData);
            if (comparison != 0)
            {
                return comparison;
            }

            comparison = (int)t1.AsIndexType().IndexFlags - (int)t2.AsIndexType().IndexFlags;
            if (comparison != 0)
            {
                return comparison;
            }
        }
        else if ((t1.Flags() & TypeFlags.IndexedAccess) != 0)
        {
            int comparison = CompareTypes(
                t1.AsIndexedAccessType().ObjectTypeData,
                t2.AsIndexedAccessType().ObjectTypeData);
            if (comparison != 0)
            {
                return comparison;
            }

            comparison = CompareTypes(
                t1.AsIndexedAccessType().IndexTypeData,
                t2.AsIndexedAccessType().IndexTypeData);
            if (comparison != 0)
            {
                return comparison;
            }
        }
        else if ((t1.Flags() & TypeFlags.Conditional) != 0)
        {
            ConditionalType conditional1 = t1.AsConditionalType();
            ConditionalType conditional2 = t2.AsConditionalType();
            int comparison = CompareNodes(
                conditional1.Root()!.Node(),
                conditional2.Root()!.Node());
            if (comparison != 0)
            {
                return comparison;
            }

            comparison = CompareTypeMappers(conditional1.Mapper, conditional2.Mapper);
            if (comparison != 0)
            {
                return comparison;
            }
        }
        else if ((t1.Flags() & TypeFlags.Substitution) != 0)
        {
            int comparison = CompareTypes(
                t1.AsSubstitutionType().BaseTypeData,
                t2.AsSubstitutionType().BaseTypeData);
            if (comparison != 0)
            {
                return comparison;
            }

            comparison = CompareTypes(
                t1.AsSubstitutionType().Constraint,
                t2.AsSubstitutionType().Constraint);
            if (comparison != 0)
            {
                return comparison;
            }
        }
        else if ((t1.Flags() & TypeFlags.TemplateLiteral) != 0)
        {
            int comparison = CompareStringLists(
                t1.AsTemplateLiteralType().TextsData,
                t2.AsTemplateLiteralType().TextsData);
            if (comparison != 0)
            {
                return comparison;
            }

            comparison = CompareTypeLists(
                t1.AsTemplateLiteralType().TypesData,
                t2.AsTemplateLiteralType().TypesData);
            if (comparison != 0)
            {
                return comparison;
            }
        }
        else if ((t1.Flags() & TypeFlags.StringMapping) != 0)
        {
            int comparison = CompareTypes(
                t1.AsStringMappingType().TargetData,
                t2.AsStringMappingType().TargetData);
            if (comparison != 0)
            {
                return comparison;
            }
        }

        long difference = (long)t1.Id().Value - t2.Id().Value;
        return difference == 0 ? 0 : difference < 0 ? -1 : 1;
    }

    private static int GetSortOrderFlags(Type type)
    {
        if ((type.Flags() & (TypeFlags.EnumLiteral | TypeFlags.Enum)) != 0 &&
            (type.Flags() & TypeFlags.Union) == 0)
        {
            return (int)TypeFlags.Enum;
        }

        return (int)type.Flags();
    }

    private int CompareTypeNames(Type t1, Type t2)
    {
        Symbol? s1 = GetTypeNameSymbol(t1);
        Symbol? s2 = GetTypeNameSymbol(t2);
        if (ReferenceEquals(s1, s2))
        {
            return CompareTypeLists(t1.Alias()?.TypeArguments(), t2.Alias()?.TypeArguments());
        }

        if (s1 is null)
        {
            return 1;
        }

        if (s2 is null)
        {
            return -1;
        }

        int comparison = string.CompareOrdinal(s1.Name(), s2.Name());
        return comparison != 0 ? comparison : CompareSymbols(s1, s2);
    }

    private static Symbol? GetTypeNameSymbol(Type type)
    {
        if (type.AliasValue is not null)
        {
            return type.AliasValue.Symbol();
        }

        if ((type.Flags() & (TypeFlags.TypeParameter | TypeFlags.StringMapping)) != 0 ||
            (type.ObjectFlags() & (ObjectFlags.ClassOrInterface | ObjectFlags.Reference)) != 0)
        {
            return type.SymbolValue;
        }

        return null;
    }

    private int CompareSymbols(Symbol? s1, Symbol? s2)
    {
        if (ReferenceEquals(s1, s2))
        {
            return 0;
        }

        if (s1 is null)
        {
            return 1;
        }

        if (s2 is null)
        {
            return -1;
        }

        Node[]? declarations1 = s1.Declarations();
        Node[]? declarations2 = s2.Declarations();
        bool hasDeclaration1 = declarations1 is { Length: > 0 };
        bool hasDeclaration2 = declarations2 is { Length: > 0 };
        if (hasDeclaration1 && hasDeclaration2)
        {
            int nodeComparison = CompareNodes(declarations1![0], declarations2![0]);
            if (nodeComparison != 0)
            {
                return nodeComparison;
            }
        }
        else if (hasDeclaration1)
        {
            return -1;
        }
        else if (hasDeclaration2)
        {
            return 1;
        }

        int nameComparison = string.CompareOrdinal(s1.Name(), s2.Name());
        if (nameComparison != 0)
        {
            return nameComparison;
        }

        ulong id1 = (ulong)AstApi.GetSymbolId(s1);
        ulong id2 = (ulong)AstApi.GetSymbolId(s2);
        return id1.CompareTo(id2);
    }

    private int CompareNodes(Node? n1, Node? n2)
    {
        if (ReferenceEquals(n1, n2))
        {
            return 0;
        }

        if (n1 is null)
        {
            return 1;
        }

        if (n2 is null)
        {
            return -1;
        }

        if (n1.Parent is not null && ReferenceEquals(n1.Parent, n2.Parent))
        {
            return n1.Pos() - n2.Pos();
        }

        SourceFile? file1 = AstApi.GetSourceFileOfNode(n1);
        SourceFile? file2 = AstApi.GetSourceFileOfNode(n2);
        if (!ReferenceEquals(file1, file2))
        {
            int fileIndex1 = file1 is not null && FileIndexMap.TryGetValue(file1, out int index1)
                ? index1
                : 0;
            int fileIndex2 = file2 is not null && FileIndexMap.TryGetValue(file2, out int index2)
                ? index2
                : 0;
            // Order by index of file in the containing program.
            return fileIndex1 - fileIndex2;
        }

        // In the same file, order by source position.
        return n1.Pos() - n2.Pos();
    }

    private int CompareTypeMappers(TypeMapper? m1, TypeMapper? m2)
    {
        if (ReferenceEquals(m1, m2))
        {
            return 0;
        }

        if (m1 is null)
        {
            return 1;
        }

        if (m2 is null)
        {
            return -1;
        }

        TypeMapperKind kind1 = ComparableMapperKind(m1.Kind());
        TypeMapperKind kind2 = ComparableMapperKind(m2.Kind());
        if (kind1 != kind2)
        {
            return (int)kind1 - (int)kind2;
        }

        switch (kind1)
        {
            case TypeMapperKind.Simple:
            {
                SimpleTypeMapper simple1 = (SimpleTypeMapper)m1;
                SimpleTypeMapper simple2 = (SimpleTypeMapper)m2;
                int comparison = CompareTypes(simple1.Source, simple2.Source);
                return comparison != 0 ? comparison : CompareTypes(simple1.Target, simple2.Target);
            }
            case TypeMapperKind.Array:
            {
                ArrayTypeMapper array1 = (ArrayTypeMapper)m1;
                ArrayTypeMapper array2 = (ArrayTypeMapper)m2;
                int comparison = CompareTypeLists(array1.Sources, array2.Sources);
                return comparison != 0 ? comparison : CompareTypeLists(array1.Targets, array2.Targets);
            }
            case TypeMapperKind.Merged:
            {
                MergedTypeMapper merged1 = (MergedTypeMapper)m1;
                MergedTypeMapper merged2 = (MergedTypeMapper)m2;
                int comparison = CompareTypeMappers(merged1.M1, merged2.M1);
                return comparison != 0 ? comparison : CompareTypeMappers(merged1.M2, merged2.M2);
            }
            default:
                return 0;
        }
    }

    // Only simple, array, and merged mappers have a structural ordering; all other
    // kinds compare as equal.
    private static TypeMapperKind ComparableMapperKind(TypeMapperKind kind) =>
        kind is TypeMapperKind.Simple or TypeMapperKind.Array or TypeMapperKind.Merged
            ? kind
            : TypeMapperKind.Unknown;

    private int CompareTypeLists(Type[]? s1, Type[]? s2)
    {
        int length1 = s1?.Length ?? 0;
        int length2 = s2?.Length ?? 0;
        if (length1 != length2)
        {
            return length1 - length2;
        }

        for (int index = 0; index < length1; index++)
        {
            int comparison = CompareTypes(s1![index], s2![index]);
            if (comparison != 0)
            {
                return comparison;
            }
        }

        return 0;
    }

    private static int CompareStringLists(string[]? s1, string[]? s2)
    {
        int length1 = s1?.Length ?? 0;
        int length2 = s2?.Length ?? 0;
        if (length1 != length2)
        {
            return length1 - length2;
        }

        for (int index = 0; index < length1; index++)
        {
            int comparison = string.CompareOrdinal(s1![index], s2![index]);
            if (comparison != 0)
            {
                return comparison;
            }
        }

        return 0;
    }

    private void RequirePrimitiveTypesInitialized()
    {
        if (AnyType is null)
        {
            throw new InvalidOperationException(
                "Primitive checker types must be initialized before union construction.");
        }
    }

    private static Type RequireInitializedType(Type? type, string name) =>
        type ?? throw new InvalidOperationException($"Checker type '{name}' is not initialized.");
}
