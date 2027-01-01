// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go
// (getAdjustedTypeWithFacts, removeNullableByIntersection, recombineUnknownType,
// and getGlobalNonNullableTypeInstantiation).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ports type-fact adjustment over the existing primitive type-fact
// and filtering implementation. Unknown-like unions and empty-object/global NonNullable
// instantiations fail explicitly until their owning checker slices are available.

using System;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    /// <summary>
    /// Filters a type by facts, applies strict-null unknown adjustment when represented,
    /// and performs the upstream nullable-removal adjustments for selected fact masks.
    /// </summary>
    internal Type GetAdjustedTypeWithFacts(Type type, TypeFacts facts)
    {
        if (StrictNullChecks && (type.Flags() & TypeFlags.Unknown) != 0)
        {
            throw new NotSupportedException(
                "Adjusting unknown with strict-null facts requires the checker unknown-like union and empty-object types.");
        }

        Type reduced = RecombineUnknownType(GetTypeWithFacts(type, facts));
        if (StrictNullChecks)
        {
            switch (facts)
            {
                case TypeFacts.NEUndefined:
                    return RemoveNullableByIntersection(
                        reduced,
                        TypeFacts.EQUndefined,
                        TypeFacts.EQNull,
                        TypeFacts.IsNull,
                        NullType!);
                case TypeFacts.NENull:
                    return RemoveNullableByIntersection(
                        reduced,
                        TypeFacts.EQNull,
                        TypeFacts.EQUndefined,
                        TypeFacts.IsUndefined,
                        UndefinedType!);
                case TypeFacts.NEUndefinedOrNull:
                case TypeFacts.Truthy:
                    return MapType(reduced, type =>
                    {
                        if (HasTypeFacts(type, TypeFacts.EQUndefinedOrNull))
                        {
                            return GetGlobalNonNullableTypeInstantiation(type);
                        }

                        return type;
                    }) ?? throw new InvalidOperationException("Adjusted type mapping returned null.");
            }
        }

        return reduced;
    }

    /// <summary>
    /// Removes nullable results that compare equal to one nullable kind by intersecting with
    /// the upstream empty-object shape. That shape belongs to the structured-type slice.
    /// </summary>
    private Type RemoveNullableByIntersection(
        Type type,
        TypeFacts targetFacts,
        TypeFacts otherFacts,
        TypeFacts otherIncludesFacts,
        Type otherType)
    {
        _ = otherFacts;
        _ = otherIncludesFacts;
        _ = otherType;
        TypeFacts facts = GetTypeFacts(
            type,
            TypeFacts.EQUndefined | TypeFacts.EQNull | TypeFacts.IsUndefined | TypeFacts.IsNull);
        if ((facts & targetFacts) == 0)
        {
            return type;
        }

        throw new NotSupportedException(
            "Intersection-based nullable removal requires the checker empty-object type.");
    }

    /// <summary>Returns the unknown singleton for the upstream unknown-like union result.</summary>
    private Type RecombineUnknownType(Type type)
    {
        // Strict unknown inputs are rejected above because the unknown-like union is not
        // part of the primitive slice. No other supported filtering result is that union.
        return type;
    }

    /// <summary>Instantiates the global NonNullable alias, or intersects with the empty object.</summary>
    private Type GetGlobalNonNullableTypeInstantiation(Type type)
    {
        _ = type;
        throw new NotSupportedException(
            "Removing nullable constituents from any, unknown, or instantiable types requires global NonNullable or empty-object types.");
    }
}
