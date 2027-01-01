// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/relater.go
// (primitive/union relation branches of isTypeRelatedTo), checker.go
// (isUniformUnionType, removeType, extractTypesOfKind, isUnitLikeType),
// and flow.go (replacePrimitivesWithLiterals, isCoercibleUnderDoubleEquals).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: supplies the primitive and primitive-union relation decisions
// needed by narrowing without duplicating the general relater. Structured, enum, template,
// and instantiable relations fail explicitly.

using System;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    private enum NarrowingRelation
    {
        Subtype,
        StrictSubtype,
        Comparable,
    }

    /// <summary>Returns whether two supported types are comparable in either direction.</summary>
    private bool AreTypesComparableForNarrowing(Type type1, Type type2) =>
        IsTypeRelatedForNarrowing(type1, type2, NarrowingRelation.Comparable) ||
        IsTypeRelatedForNarrowing(type2, type1, NarrowingRelation.Comparable);

    private bool IsTypeSubtypeForNarrowing(Type source, Type target) =>
        IsTypeRelatedForNarrowing(source, target, NarrowingRelation.Subtype);

    private bool IsTypeStrictSubtypeForNarrowing(Type source, Type target) =>
        IsTypeRelatedForNarrowing(source, target, NarrowingRelation.StrictSubtype);

    private bool IsTypeRelatedForNarrowing(Type source, Type target, NarrowingRelation relation)
    {
        if (IsFreshLiteralType(source))
        {
            source = source.AsLiteralType().RegularTypeData!;
        }

        if (IsFreshLiteralType(target))
        {
            target = target.AsLiteralType().RegularTypeData!;
        }

        if (ReferenceEquals(source, target))
        {
            return true;
        }

        if (relation == NarrowingRelation.Comparable &&
                (target.Flags() & TypeFlags.Never) == 0 &&
                IsSimpleTypeRelatedForNarrowing(target, source, relation) ||
            IsSimpleTypeRelatedForNarrowing(source, target, relation))
        {
            return true;
        }

        TypeFlags sourceFlags = source.Flags();
        TypeFlags targetFlags = target.Flags();
        RequireSupportedNarrowingRelationType(source);
        RequireSupportedNarrowingRelationType(target);

        if ((sourceFlags & TypeFlags.Union) != 0)
        {
            Type[] types = source.Types() ?? [];
            if (relation == NarrowingRelation.Comparable)
            {
                for (int index = 0; index < types.Length; index++)
                {
                    if (IsTypeRelatedForNarrowing(types[index], target, relation))
                    {
                        return true;
                    }
                }

                return false;
            }

            for (int index = 0; index < types.Length; index++)
            {
                if (!IsTypeRelatedForNarrowing(types[index], target, relation))
                {
                    return false;
                }
            }

            return true;
        }

        if ((targetFlags & TypeFlags.Union) != 0)
        {
            Type[] types = target.Types() ?? [];
            for (int index = 0; index < types.Length; index++)
            {
                if (IsTypeRelatedForNarrowing(source, types[index], relation))
                {
                    return true;
                }
            }

            return false;
        }

        return false;
    }

    private static void RequireSupportedNarrowingRelationType(Type type)
    {
        const TypeFlags unsupported =
            TypeFlags.Object | TypeFlags.Intersection | TypeFlags.Enum | TypeFlags.EnumLiteral |
            TypeFlags.Instantiable | TypeFlags.TemplateLiteral | TypeFlags.StringMapping;
        TypeFlags flags = type.Flags();
        if ((flags & unsupported) == 0)
        {
            return;
        }

        if ((flags & TypeFlags.Union) != 0 &&
            (flags & (TypeFlags.Object | TypeFlags.Intersection | TypeFlags.Instantiable)) == 0)
        {
            return;
        }

        throw new NotSupportedException(
            "Narrowing relations for structured, enum, template, mapping, intersection, and instantiable types require the general relater slice.");
    }

    private bool IsSimpleTypeRelatedForNarrowing(Type source, Type target, NarrowingRelation relation)
    {
        TypeFlags sourceFlags = source.Flags();
        TypeFlags targetFlags = target.Flags();
        RequireSupportedNarrowingRelationType(source);
        RequireSupportedNarrowingRelationType(target);
        if ((sourceFlags & TypeFlags.Union) != 0 || (targetFlags & TypeFlags.Union) != 0)
        {
            return false;
        }

        if ((targetFlags & TypeFlags.Any) != 0 ||
            (sourceFlags & TypeFlags.Never) != 0 ||
            ReferenceEquals(source, WildcardType))
        {
            return true;
        }

        if ((targetFlags & TypeFlags.Unknown) != 0 &&
            !(relation == NarrowingRelation.StrictSubtype && (sourceFlags & TypeFlags.Any) != 0))
        {
            return true;
        }

        if ((targetFlags & TypeFlags.Never) != 0)
        {
            return false;
        }

        if ((sourceFlags & TypeFlags.StringLike) != 0 && (targetFlags & TypeFlags.String) != 0 ||
            (sourceFlags & TypeFlags.NumberLike) != 0 && (targetFlags & TypeFlags.Number) != 0 ||
            (sourceFlags & TypeFlags.BigIntLike) != 0 && (targetFlags & TypeFlags.BigInt) != 0 ||
            (sourceFlags & TypeFlags.BooleanLike) != 0 && (targetFlags & TypeFlags.Boolean) != 0 ||
            (sourceFlags & TypeFlags.ESSymbolLike) != 0 && (targetFlags & TypeFlags.ESSymbol) != 0)
        {
            return true;
        }

        if ((sourceFlags & TypeFlags.Undefined) != 0 &&
            ((!StrictNullChecks && (targetFlags & TypeFlags.UnionOrIntersection) == 0) ||
             (targetFlags & (TypeFlags.Undefined | TypeFlags.Void)) != 0))
        {
            return true;
        }

        if ((sourceFlags & TypeFlags.Null) != 0 &&
            ((!StrictNullChecks && (targetFlags & TypeFlags.UnionOrIntersection) == 0) ||
             (targetFlags & TypeFlags.Null) != 0))
        {
            return true;
        }

        if (relation is NarrowingRelation.Subtype or NarrowingRelation.StrictSubtype)
        {
            return false;
        }

        if ((sourceFlags & TypeFlags.Any) != 0)
        {
            return true;
        }

        return false;
    }

    /// <summary>
    /// Mirrors the primitive-union fast path, including the lazy IsUniformEnum object-flag
    /// computation. Enum-like unions require enum parent symbol identity and fail explicitly.
    /// </summary>
    private bool IsUniformUnionTypeForNarrowing(Type type)
    {
        if ((type.ObjectFlags() & ObjectFlags.PrimitiveUnion) == 0)
        {
            return false;
        }

        if ((type.ObjectFlags() & ObjectFlags.IsUniformEnumComputed) == 0)
        {
            bool isUniform = ComputeIsUniformUnionTypeForNarrowing(type.Types() ?? []);
            type.ObjectFlagsValue |= ObjectFlags.IsUniformEnumComputed |
                (isUniform ? ObjectFlags.IsUniformEnum : ObjectFlags.None);
        }

        return (type.ObjectFlags() & ObjectFlags.IsUniformEnum) != 0;
    }

    private static bool ComputeIsUniformUnionTypeForNarrowing(Type[] types)
    {
        for (int index = 0; index < types.Length; index++)
        {
            if ((types[index].Flags() & TypeFlags.EnumLike) != 0)
            {
                throw new NotSupportedException(
                    "Uniform enum-union computation requires resolved enum parent symbols.");
            }
        }

        return true;
    }

    /// <summary>Removes one exact constituent using the upstream union-origin and sorted-list path.</summary>
    private Type RemoveTypeForNarrowing(Type type, Type targetType)
    {
        if ((type.Flags() & TypeFlags.Union) == 0)
        {
            return ReferenceEquals(type, targetType) ? NeverType! : type;
        }

        Type? origin = type.AsUnionType().OriginData;
        if (origin is not null &&
            (origin.Flags() & TypeFlags.Union) != 0 &&
            ContainsType(origin.Types() ?? [], targetType))
        {
            return FilterType(type, constituent => !ReferenceEquals(constituent, targetType));
        }

        Type[] types = type.Types() ?? [];
        if (types.Length == 2)
        {
            if (ReferenceEquals(targetType, types[0]))
            {
                return types[1];
            }

            if (ReferenceEquals(targetType, types[1]))
            {
                return types[0];
            }

            return type;
        }

        int index = BinarySearchType(types, targetType);
        if (index >= 0)
        {
            var filtered = new Type[types.Length - 1];
            Array.Copy(types, 0, filtered, 0, index);
            Array.Copy(types, index + 1, filtered, index, types.Length - index - 1);
            return GetUnionTypeFromSortedList(
                filtered,
                type.AsUnionType().ObjectFlagsValue &
                    (ObjectFlags.PrimitiveUnion | ObjectFlags.ContainsIntersections),
                null,
                null);
        }

        return type;
    }

    private Type ExtractTypesOfKindForNarrowing(Type type, TypeFlags kind) =>
        FilterType(type, (checker, constituent) => (constituent.Flags() & kind) != 0);

    /// <summary>
    /// Replaces primitive string/number/bigint constituents with compatible literal
    /// constituents from the comparison type, preserving the upstream mapping order.
    /// </summary>
    private Type ReplacePrimitivesWithLiteralsForNarrowing(Type typeWithPrimitives, Type typeWithLiterals)
    {
        if (MaybeTypeOfKind(
                typeWithPrimitives,
                TypeFlags.String | TypeFlags.TemplateLiteral | TypeFlags.Number | TypeFlags.BigInt) &&
            MaybeTypeOfKind(
                typeWithLiterals,
                TypeFlags.StringLiteral | TypeFlags.TemplateLiteral | TypeFlags.StringMapping |
                TypeFlags.NumberLiteral | TypeFlags.BigIntLiteral))
        {
            if (MaybeTypeOfKind(
                    typeWithPrimitives,
                    TypeFlags.TemplateLiteral | TypeFlags.StringMapping) ||
                MaybeTypeOfKind(
                    typeWithLiterals,
                    TypeFlags.TemplateLiteral | TypeFlags.StringMapping))
            {
                throw new NotSupportedException(
                    "Replacing template-literal or string-mapping constituents requires template pattern matching.");
            }

            return MapType(typeWithPrimitives, type =>
            {
                TypeFlags flags = type.Flags();
                if ((flags & TypeFlags.String) != 0)
                {
                    return ExtractTypesOfKindForNarrowing(
                        typeWithLiterals,
                        TypeFlags.String | TypeFlags.StringLiteral);
                }

                if ((flags & TypeFlags.Number) != 0)
                {
                    return ExtractTypesOfKindForNarrowing(
                        typeWithLiterals,
                        TypeFlags.Number | TypeFlags.NumberLiteral);
                }

                if ((flags & TypeFlags.BigInt) != 0)
                {
                    return ExtractTypesOfKindForNarrowing(
                        typeWithLiterals,
                        TypeFlags.BigInt | TypeFlags.BigIntLiteral);
                }

                return type;
            }) ?? throw new InvalidOperationException("Primitive-to-literal mapping returned null.");
        }

        return typeWithPrimitives;
    }

    private static bool IsCoercibleUnderDoubleEquals(Type source, Type target) =>
        (source.Flags() & (TypeFlags.Number | TypeFlags.String | TypeFlags.BooleanLiteral)) != 0 &&
        (target.Flags() & (TypeFlags.Number | TypeFlags.String | TypeFlags.Boolean)) != 0;

    private bool IsUnitLikeTypeForNarrowing(Type type)
    {
        type = GetBaseConstraintOrType(type);
        if ((type.Flags() & TypeFlags.Intersection) != 0)
        {
            Type[] types = type.Types() ?? [];
            for (int index = 0; index < types.Length; index++)
            {
                if (IsUnitType(types[index]))
                {
                    return true;
                }
            }

            return false;
        }

        return IsUnitType(type);
    }

    private bool SomeType(Type type, Func<Type, bool> predicate)
    {
        if ((type.Flags() & TypeFlags.Union) != 0)
        {
            Type[] types = type.Types() ?? [];
            for (int index = 0; index < types.Length; index++)
            {
                if (predicate(types[index]))
                {
                    return true;
                }
            }

            return false;
        }

        return predicate(type);
    }

    private bool EveryType(Type type, Func<Type, bool> predicate)
    {
        if ((type.Flags() & TypeFlags.Union) != 0)
        {
            Type[] types = type.Types() ?? [];
            for (int index = 0; index < types.Length; index++)
            {
                if (!predicate(types[index]))
                {
                    return false;
                }
            }

            return true;
        }

        return predicate(type);
    }
}
