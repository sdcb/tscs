// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: internal/checker/checker.go (intersection construction,
// normalization, distributive union expansion, and cache).
// Apache-2.0 modifications: ported the primitive, literal, object, union,
// and intersection normalization pipeline, including constrained type-variable
// reduction against base constraints. Template matching still fails explicitly.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    private const int MaxCrossProductUnionSize = 100_000;
    private Dictionary<CacheHashKey, Type>? IntersectionTypeCache;

    /// <summary>Returns the number of cached intersection types.</summary>
    internal int IntersectionTypeCount() => IntersectionTypeCache?.Count ?? 0;

    /// <summary>Builds the upstream intersection cache key from constituents, flags, and alias.</summary>
    internal static CacheHashKey GetIntersectionKey(
        Type[] types,
        IntersectionFlags flags,
        TypeAlias? alias)
    {
        var builder = new KeyBuilder();
        builder.WriteTypes(types);
        if ((flags & IntersectionFlags.NoConstraintReduction) == 0)
        {
            builder.WriteAlias(alias);
        }
        else
        {
            builder.WriteByte((byte)'*');
        }

        return builder.Hash();
    }

    /// <summary>Intersects two nullable types, returning the other when one is null.</summary>
    internal Type? IntersectTypes(Type? type1, Type? type2)
    {
        if (type1 is null)
        {
            return type2;
        }

        if (type2 is null)
        {
            return type1;
        }

        return GetIntersectionType([type1, type2]);
    }

    /// <summary>Constructs or retrieves the canonical intersection type.</summary>
    internal Type GetIntersectionType(Type[]? types) =>
        GetIntersectionTypeEx(types, IntersectionFlags.None, null);

    /// <summary>Constructs or retrieves an intersection with supplied reduction flags and alias.</summary>
    internal Type GetIntersectionTypeEx(
        Type[]? types,
        IntersectionFlags flags,
        TypeAlias? alias)
    {
        RequirePrimitiveTypesInitialized();
        Type[] originalTypes = types ?? [];
        var typeSet = new List<Type>();
        TypeFlags includes = AddTypesToIntersection(typeSet, TypeFlags.None, originalTypes);
        ObjectFlags objectFlags = ObjectFlags.None;

        if ((includes & TypeFlags.Never) != 0)
        {
            return ContainsReference(typeSet, SilentNeverType!)
                ? RequireInitializedType(SilentNeverType, nameof(SilentNeverType))
                : RequireInitializedType(NeverType, nameof(NeverType));
        }

        bool disjoint =
            (StrictNullChecks &&
             (includes & TypeFlags.Nullable) != 0 &&
             (includes & (TypeFlags.Object | TypeFlags.NonPrimitive | TypeFlags.IncludesEmptyObject)) != 0) ||
            ((includes & TypeFlags.NonPrimitive) != 0 &&
             (includes & (TypeFlags.DisjointDomains & ~TypeFlags.NonPrimitive)) != 0) ||
            ((includes & TypeFlags.StringLike) != 0 &&
             (includes & (TypeFlags.DisjointDomains & ~TypeFlags.StringLike)) != 0) ||
            ((includes & TypeFlags.NumberLike) != 0 &&
             (includes & (TypeFlags.DisjointDomains & ~TypeFlags.NumberLike)) != 0) ||
            ((includes & TypeFlags.BigIntLike) != 0 &&
             (includes & (TypeFlags.DisjointDomains & ~TypeFlags.BigIntLike)) != 0) ||
            ((includes & TypeFlags.ESSymbolLike) != 0 &&
             (includes & (TypeFlags.DisjointDomains & ~TypeFlags.ESSymbolLike)) != 0) ||
            ((includes & TypeFlags.VoidLike) != 0 &&
             (includes & (TypeFlags.DisjointDomains & ~TypeFlags.VoidLike)) != 0);
        if (disjoint)
        {
            return RequireInitializedType(NeverType, nameof(NeverType));
        }

        if ((includes & (TypeFlags.TemplateLiteral | TypeFlags.StringMapping)) != 0 &&
            (includes & TypeFlags.StringLiteral) != 0)
        {
            throw new InvalidOperationException(
                "Template literal intersection reduction requires template matching and subtype relations.");
        }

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

        if (!StrictNullChecks && (includes & TypeFlags.Nullable) != 0)
        {
            if ((includes & TypeFlags.IncludesEmptyObject) != 0)
            {
                return RequireInitializedType(NeverType, nameof(NeverType));
            }

            if ((includes & TypeFlags.Undefined) != 0)
            {
                return RequireInitializedType(UndefinedType, nameof(UndefinedType));
            }

            return RequireInitializedType(NullType, nameof(NullType));
        }

        bool supertypeReduction =
            ((includes & TypeFlags.String) != 0 &&
             (includes & (TypeFlags.StringLiteral | TypeFlags.TemplateLiteral | TypeFlags.StringMapping)) != 0) ||
            ((includes & TypeFlags.Number) != 0 && (includes & TypeFlags.NumberLiteral) != 0) ||
            ((includes & TypeFlags.BigInt) != 0 && (includes & TypeFlags.BigIntLiteral) != 0) ||
            ((includes & TypeFlags.ESSymbol) != 0 && (includes & TypeFlags.UniqueESSymbol) != 0) ||
            ((includes & TypeFlags.Void) != 0 && (includes & TypeFlags.Undefined) != 0) ||
            ((includes & TypeFlags.IncludesEmptyObject) != 0 && (includes & TypeFlags.DefinitelyNonNullable) != 0);
        if (supertypeReduction && (flags & IntersectionFlags.NoSupertypeReduction) == 0)
        {
            typeSet = RemoveRedundantSupertypes(typeSet, includes);
        }

        if ((includes & TypeFlags.IncludesMissingType) != 0)
        {
            int undefinedIndex = IndexOfReference(typeSet, UndefinedType);
            if (undefinedIndex < 0)
            {
                throw new InvalidOperationException(
                    "Missing-type intersection lost its normalized undefined constituent.");
            }

            typeSet[undefinedIndex] = RequireInitializedType(MissingType, nameof(MissingType));
        }

        if (typeSet.Count == 0)
        {
            return RequireInitializedType(UnknownType, nameof(UnknownType));
        }

        if (typeSet.Count == 1)
        {
            return typeSet[0];
        }

        if (typeSet.Count == 2 && (flags & IntersectionFlags.NoConstraintReduction) == 0)
        {
            int typeVarIndex = 0;
            if ((typeSet[0].Flags() & TypeFlags.TypeVariable) == 0)
            {
                typeVarIndex = 1;
            }

            Type typeVariable = typeSet[typeVarIndex];
            Type primitiveType = typeSet[1 - typeVarIndex];
            if ((typeVariable.Flags() & TypeFlags.TypeVariable) != 0 &&
                (((primitiveType.Flags() & (TypeFlags.Primitive | TypeFlags.NonPrimitive)) != 0 &&
                  !IsGenericStringLikeType(primitiveType)) ||
                 (includes & TypeFlags.IncludesEmptyObject) != 0))
            {
                // T & P or P & T, where T is a type variable and P is a primitive,
                // the object type, or an empty object type. Reduce only when T's
                // base constraint is itself composed of those types.
                Type? constraint = GetBaseConstraintOfType(typeVariable);
                if (constraint is not null && EveryType(constraint, IsPrimitiveOrObjectOrEmptyType))
                {
                    if (IsTypeStrictSubtypeOf(constraint, primitiveType))
                    {
                        return typeVariable;
                    }

                    if (!((constraint.Flags() & TypeFlags.Union) != 0 &&
                          SomeType(constraint, constituent => IsTypeStrictSubtypeOf(constituent, primitiveType))))
                    {
                        if (!IsTypeStrictSubtypeOf(primitiveType, constraint))
                        {
                            return RequireInitializedType(NeverType, nameof(NeverType));
                        }
                    }

                    objectFlags = ObjectFlags.IsConstrainedTypeVariable;
                }
            }
        }

        CacheHashKey key = GetIntersectionKey(typeSet.ToArray(), flags, alias);
        IntersectionTypeCache ??= new Dictionary<CacheHashKey, Type>();
        if (IntersectionTypeCache.TryGetValue(key, out Type? result))
        {
            return result;
        }

        if ((includes & TypeFlags.Union) != 0)
        {
            (typeSet, bool reduced) = IntersectUnionsOfPrimitiveTypes(typeSet);
            if (reduced)
            {
                result = GetIntersectionTypeEx(typeSet.ToArray(), flags, alias);
            }
            else if (AllTypes(typeSet, IsUnionWithUndefined))
            {
                Type containedUndefinedType = AnyTypeMatches(typeSet, ContainsMissingType)
                    ? RequireInitializedType(MissingType, nameof(MissingType))
                    : RequireInitializedType(UndefinedType, nameof(UndefinedType));
                FilterTypes(typeSet, IsNotUndefinedType);
                Type remainingIntersection = GetIntersectionTypeEx(typeSet.ToArray(), flags, null);
                result = GetUnionTypeEx(
                    [remainingIntersection, containedUndefinedType],
                    UnionReduction.Literal,
                    alias,
                    null);
            }
            else if (AllTypes(typeSet, IsUnionWithNull))
            {
                FilterTypes(typeSet, IsNotNullType);
                Type remainingIntersection = GetIntersectionTypeEx(typeSet.ToArray(), flags, null);
                result = GetUnionTypeEx(
                    [remainingIntersection, RequireInitializedType(NullType, nameof(NullType))],
                    UnionReduction.Literal,
                    alias,
                    null);
            }
            else if (typeSet.Count >= 3 && originalTypes.Length > 2)
            {
                int middle = typeSet.Count / 2;
                Type left = GetIntersectionTypeEx(typeSet.GetRange(0, middle).ToArray(), flags, null);
                Type right = GetIntersectionTypeEx(typeSet.GetRange(middle, typeSet.Count - middle).ToArray(), flags, null);
                result = GetIntersectionTypeEx([left, right], flags, alias);
            }
            else
            {
                int crossProductSize = GetCrossProductUnionSize(typeSet);
                if (crossProductSize >= MaxCrossProductUnionSize)
                {
                    throw new InvalidOperationException(
                        "Intersection cross-product limit requires diagnostic reporting support.");
                }

                List<Type> constituents = GetCrossProductIntersections(typeSet, flags);
                Type? origin = null;
                if (constituents.Exists(IsIntersectionType) &&
                    GetConstituentCountOfTypes(constituents) > GetConstituentCountOfTypes(typeSet))
                {
                    origin = NewIntersectionType(ObjectFlags.None, typeSet.ToArray());
                }

                result = GetUnionTypeEx(constituents.ToArray(), UnionReduction.Literal, alias, origin);
            }
        }
        else
        {
            ObjectFlags propagatingFlags = GetPropagatingFlagsOfTypes(originalTypes, TypeFlags.Nullable);
            result = NewIntersectionType(objectFlags | propagatingFlags, typeSet.ToArray());
            result.AliasValue = alias;
        }

        IntersectionTypeCache[key] = result;
        return result;
    }

    /// <summary>Flattens nested intersections, regularizes literals, and preserves insertion order.</summary>
    private TypeFlags AddTypesToIntersection(
        List<Type> typeSet,
        TypeFlags includes,
        Type[] types)
    {
        for (int index = 0; index < types.Length; index++)
        {
            Type regular = GetRegularTypeOfLiteralType(types[index])
                ?? throw new InvalidOperationException("Intersection member mapped to no type.");
            includes = AddTypeToIntersection(typeSet, includes, regular);
        }

        return includes;
    }

    private TypeFlags AddTypeToIntersection(List<Type> typeSet, TypeFlags includes, Type type)
    {
        TypeFlags flags = type.Flags();
        if ((flags & TypeFlags.Intersection) != 0)
        {
            return AddTypesToIntersection(typeSet, includes, type.Types() ?? []);
        }

        if (IsEmptyAnonymousObjectType(type))
        {
            if ((includes & TypeFlags.IncludesEmptyObject) == 0)
            {
                includes |= TypeFlags.IncludesEmptyObject;
                typeSet.Add(type);
            }
        }
        else
        {
            if ((flags & TypeFlags.AnyOrUnknown) != 0)
            {
                if (ReferenceEquals(type, WildcardType))
                {
                    includes |= TypeFlags.IncludesWildcard;
                }

                if (IsErrorType(type))
                {
                    includes |= TypeFlags.IncludesError;
                }
            }
            else if (StrictNullChecks || (flags & TypeFlags.Nullable) == 0)
            {
                if (ReferenceEquals(type, MissingType))
                {
                    includes |= TypeFlags.IncludesMissingType;
                    type = RequireInitializedType(UndefinedType, nameof(UndefinedType));
                }

                if (!ContainsReference(typeSet, type))
                {
                    if ((type.Flags() & TypeFlags.Unit) != 0 && (includes & TypeFlags.Unit) != 0)
                    {
                        if ((flags & TypeFlags.EnumLiteral) != 0)
                        {
                            Type? literal = GetMatchingNonEnumLiteral(type);
                            if (literal is not null && ReplaceReference(typeSet, literal, type))
                            {
                                return includes | (flags & TypeFlags.IncludesMask);
                            }
                        }
                        else if ((flags & TypeFlags.StringOrNumberLiteral) != 0 &&
                                 (includes & TypeFlags.EnumLiteral) != 0)
                        {
                            for (int index = 0; index < typeSet.Count; index++)
                            {
                                if (ReferenceEquals(GetMatchingNonEnumLiteral(typeSet[index]), type))
                                {
                                    return includes;
                                }
                            }
                        }

                        includes |= TypeFlags.NonPrimitive;
                    }

                    typeSet.Add(type);
                }
            }

            includes |= flags & TypeFlags.IncludesMask;
        }

        return includes;
    }

    private List<Type> RemoveRedundantSupertypes(List<Type> types, TypeFlags includes)
    {
        for (int index = types.Count - 1; index >= 0; index--)
        {
            Type type = types[index];
            TypeFlags flags = type.Flags();
            bool remove =
                ((flags & TypeFlags.String) != 0 &&
                 (includes & (TypeFlags.StringLiteral | TypeFlags.TemplateLiteral | TypeFlags.StringMapping)) != 0) ||
                ((flags & TypeFlags.Number) != 0 && (includes & TypeFlags.NumberLiteral) != 0) ||
                ((flags & TypeFlags.BigInt) != 0 && (includes & TypeFlags.BigIntLiteral) != 0) ||
                ((flags & TypeFlags.ESSymbol) != 0 && (includes & TypeFlags.UniqueESSymbol) != 0) ||
                ((flags & TypeFlags.Void) != 0 && (includes & TypeFlags.Undefined) != 0) ||
                (IsEmptyAnonymousObjectType(type) && (includes & TypeFlags.DefinitelyNonNullable) != 0);
            if (remove)
            {
                types.RemoveAt(index);
            }
        }

        return types;
    }

    private (List<Type> Types, bool Reduced) IntersectUnionsOfPrimitiveTypes(List<Type> types)
    {
        int firstUnionIndex = types.FindIndex(IsPrimitiveUnion);
        if (firstUnionIndex < 0)
        {
            return (types, false);
        }

        var unionTypes = new List<Type> { types[firstUnionIndex] };
        for (int index = firstUnionIndex + 1; index < types.Count;)
        {
            Type type = types[index];
            if ((type.ObjectFlags() & ObjectFlags.PrimitiveUnion) != 0)
            {
                unionTypes.Add(type);
                types.RemoveAt(index);
            }
            else
            {
                index++;
            }
        }

        if (unionTypes.Count == 1)
        {
            return (types, false);
        }

        var checkedTypes = new List<Type>();
        var result = new List<Type>();
        foreach (Type union in unionTypes)
        {
            Type[] unionMembers = union.Types() ?? [];
            for (int memberIndex = 0; memberIndex < unionMembers.Length; memberIndex++)
            {
                Type type = unionMembers[memberIndex];
                if (!InsertType(checkedTypes, type) || !EachUnionContains(unionTypes, type))
                {
                    continue;
                }

                if (ReferenceEquals(type, UndefinedType) &&
                    result.Count != 0 &&
                    ReferenceEquals(result[0], MissingType))
                {
                    continue;
                }

                if (ReferenceEquals(type, MissingType) &&
                    result.Count != 0 &&
                    ReferenceEquals(result[0], UndefinedType))
                {
                    result[0] = RequireInitializedType(MissingType, nameof(MissingType));
                    continue;
                }

                InsertType(result, type);
            }
        }

        types[firstUnionIndex] = GetUnionTypeFromSortedList(
            result.ToArray(),
            ObjectFlags.PrimitiveUnion,
            null,
            null);
        return (types, true);
    }

    private bool EachUnionContains(List<Type> unionTypes, Type type)
    {
        Type? literal = GetMatchingNonEnumLiteral(type);
        for (int index = 0; index < unionTypes.Count; index++)
        {
            if (!UnionContainsType(unionTypes[index], type, matchSymbol: true) &&
                (literal is null || !ContainsType(unionTypes[index].Types() ?? [], literal)))
            {
                return false;
            }
        }

        return true;
    }

    private bool UnionContainsType(Type union, Type type, bool matchSymbol)
    {
        Type[] types = union.Types() ?? [];
        if (ContainsType(types, type))
        {
            return true;
        }

        if (ReferenceEquals(type, MissingType))
        {
            return ContainsType(types, UndefinedType!);
        }

        if (ReferenceEquals(type, UndefinedType))
        {
            return ContainsType(types, MissingType!);
        }

        Type? primitive = null;
        TypeFlags flags = type.Flags();
        if ((flags & TypeFlags.StringLiteral) != 0)
        {
            primitive = StringType;
        }
        else if ((flags & (TypeFlags.Enum | TypeFlags.NumberLiteral)) != 0)
        {
            primitive = NumberType;
        }
        else if ((flags & TypeFlags.BigIntLiteral) != 0)
        {
            primitive = BigIntType;
        }
        else if ((flags & TypeFlags.UniqueESSymbol) != 0 && matchSymbol)
        {
            primitive = ESSymbolType;
        }

        return primitive is not null && ContainsType(types, primitive);
    }

    private List<Type> GetCrossProductIntersections(List<Type> types, IntersectionFlags flags)
    {
        int count = GetCrossProductUnionSize(types);
        var intersections = new List<Type>();
        for (int combination = 0; combination < count; combination++)
        {
            Type[] constituents = (Type[])types.ToArray().Clone();
            int selection = combination;
            for (int index = types.Count - 1; index >= 0; index--)
            {
                if ((types[index].Flags() & TypeFlags.Union) == 0)
                {
                    continue;
                }

                Type[] sourceTypes = types[index].Types() ?? [];
                int length = sourceTypes.Length;
                constituents[index] = sourceTypes[selection % length];
                selection /= length;
            }

            Type intersection = GetIntersectionTypeEx(constituents, flags, null);
            if ((intersection.Flags() & TypeFlags.Never) == 0)
            {
                intersections.Add(intersection);
            }
        }

        return intersections;
    }

    private static int GetCrossProductUnionSize(List<Type> types)
    {
        int size = 1;
        for (int index = 0; index < types.Count; index++)
        {
            Type type = types[index];
            if ((type.Flags() & TypeFlags.Union) != 0)
            {
                int count = type.Types()?.Length ?? 0;
                if (count > 0 && size > int.MaxValue / count)
                {
                    return int.MaxValue;
                }

                size *= count;
            }
            else if ((type.Flags() & TypeFlags.Never) != 0)
            {
                return 0;
            }
        }

        return size;
    }

    private int GetConstituentCount(Type type)
    {
        if ((type.Flags() & TypeFlags.UnionOrIntersection) == 0 || type.AliasValue is not null)
        {
            return 1;
        }

        if ((type.Flags() & TypeFlags.Union) != 0 && type.AsUnionType().OriginData is not null)
        {
            return GetConstituentCount(type.AsUnionType().OriginData!);
        }

        return GetConstituentCountOfTypes((type.Types() ?? []).ToList());
    }

    private int GetConstituentCountOfTypes(List<Type> types)
    {
        int count = 0;
        for (int index = 0; index < types.Count; index++)
        {
            count += GetConstituentCount(types[index]);
        }

        return count;
    }

    private void FilterTypes(List<Type> types, Func<Type, bool> predicate)
    {
        for (int index = 0; index < types.Count; index++)
        {
            types[index] = FilterType(types[index], predicate);
        }
    }

    private Type FilterType(Type type, Func<Type, bool> predicate)
    {
        if ((type.Flags() & TypeFlags.Union) != 0)
        {
            Type[] types = type.Types() ?? [];
            int firstRemoved = -1;
            for (int index = 0; index < types.Length; index++)
            {
                if (!predicate(types[index]))
                {
                    firstRemoved = index;
                    break;
                }
            }

            if (firstRemoved < 0)
            {
                return type;
            }

            var filtered = new List<Type>();
            for (int index = 0; index < types.Length; index++)
            {
                if (index < firstRemoved || predicate(types[index]))
                {
                    filtered.Add(types[index]);
                }
            }

            Type? origin = type.AsUnionType().OriginData;
            Type? newOrigin = null;
            if (origin is not null && (origin.Flags() & TypeFlags.Union) != 0)
            {
                Type[] originTypes = origin.Types() ?? [];
                var originFiltered = new List<Type>();
                for (int index = 0; index < originTypes.Length; index++)
                {
                    Type originType = originTypes[index];
                    if ((originType.Flags() & TypeFlags.Union) != 0 || predicate(originType))
                    {
                        originFiltered.Add(originType);
                    }
                }

                if (originTypes.Length - originFiltered.Count == types.Length - filtered.Count)
                {
                    if (originFiltered.Count == 1)
                    {
                        return originFiltered[0];
                    }

                    newOrigin = NewUnionType(ObjectFlags.None, originFiltered.ToArray());
                }
            }

            return GetUnionTypeFromSortedList(
                filtered.ToArray(),
                type.ObjectFlags() & (ObjectFlags.PrimitiveUnion | ObjectFlags.ContainsIntersections),
                null,
                newOrigin);
        }

        if ((type.Flags() & TypeFlags.Never) != 0 || predicate(type))
        {
            return type;
        }

        return RequireInitializedType(NeverType, nameof(NeverType));
    }

    private bool ContainsMissingType(Type type) =>
        ReferenceEquals(type, MissingType) ||
        ((type.Flags() & TypeFlags.Union) != 0 &&
         type.Types() is { Length: > 0 } types &&
         ReferenceEquals(types[0], MissingType));

    private bool IsEmptyAnonymousObjectType(Type type)
    {
        if ((type.ObjectFlags() & ObjectFlags.Anonymous) == 0)
        {
            return false;
        }

        if ((type.ObjectFlags() & ObjectFlags.MembersResolved) != 0)
        {
            StructuredType structured = type.AsStructuredType()!;
            return !ReferenceEquals(type, AnyFunctionType) &&
                   !structured.HasProperties() &&
                   (structured.GetSignatures()?.Length ?? 0) == 0 &&
                   (structured.GetIndexInfos()?.Length ?? 0) == 0;
        }

        Symbol? symbol = type.SymbolValue;
        return symbol is not null &&
               (symbol.Flags() & SymbolFlags.TypeLiteral) != 0 &&
               GetMembersOfSymbol(symbol).Len() == 0;
    }

    /// <summary>Tests whether a constraint constituent is primitive, object, or an empty object.</summary>
    private bool IsPrimitiveOrObjectOrEmptyType(Type type) =>
        (type.Flags() & (TypeFlags.Primitive | TypeFlags.NonPrimitive)) != 0 ||
        IsEmptyAnonymousObjectType(type);

    private static bool IsPrimitiveUnion(Type type) =>
        (type.ObjectFlags() & ObjectFlags.PrimitiveUnion) != 0;

    private static bool IsIntersectionType(Type type) =>
        (type.Flags() & TypeFlags.Intersection) != 0;

    private static bool IsUnionWithUndefined(Type type)
    {
        if ((type.Flags() & TypeFlags.Union) == 0)
        {
            return false;
        }

        Type[] types = type.Types() ?? [];
        return types.Length > 0 && (types[0].Flags() & TypeFlags.Undefined) != 0;
    }

    private static bool IsUnionWithNull(Type type)
    {
        if ((type.Flags() & TypeFlags.Union) == 0)
        {
            return false;
        }

        Type[] types = type.Types() ?? [];
        return types.Length > 0 &&
               ((types[0].Flags() & TypeFlags.Null) != 0 ||
                (types.Length > 1 && (types[1].Flags() & TypeFlags.Null) != 0));
    }

    private static bool IsNotUndefinedType(Type type) =>
        (type.Flags() & TypeFlags.Undefined) == 0;

    private static bool IsNotNullType(Type type) =>
        (type.Flags() & TypeFlags.Null) == 0;

    private static bool AllTypes(List<Type> types, Func<Type, bool> predicate)
    {
        for (int index = 0; index < types.Count; index++)
        {
            if (!predicate(types[index]))
            {
                return false;
            }
        }

        return true;
    }

    private static bool AnyTypeMatches(List<Type> types, Func<Type, bool> predicate)
    {
        for (int index = 0; index < types.Count; index++)
        {
            if (predicate(types[index]))
            {
                return true;
            }
        }

        return false;
    }

    private static int IndexOfReference(List<Type> types, Type? target)
    {
        for (int index = 0; index < types.Count; index++)
        {
            if (ReferenceEquals(types[index], target))
            {
                return index;
            }
        }

        return -1;
    }

    private static bool ReplaceReference(List<Type> types, Type oldType, Type newType)
    {
        int index = IndexOfReference(types, oldType);
        if (index < 0)
        {
            return false;
        }

        types[index] = newType;
        return true;
    }
}
