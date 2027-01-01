// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/checker/checker.go (maybeTypeOfKind,
// maybeTypeOfKindConsideringBaseConstraint, allTypesAssignableToKind,
// isTypeAssignableToKind) and internal/checker/relater.go (fresh-literal
// normalization and primitive branches of isTypeRelatedTo/isSimpleTypeRelatedTo).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ports primitive kind predicates and unknown-like union flag state,
// and routes assignability through the shared Checker/Relations pipeline.

using System;
using TypeScriptCS.Ast;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    /// <summary>Returns whether a type or any union/intersection constituent has the given kind.</summary>
    internal bool MaybeTypeOfKind(Type type, TypeFlags kind)
    {
        if ((type.Flags() & kind) != 0)
        {
            return true;
        }

        if ((type.Flags() & TypeFlags.UnionOrIntersection) != 0)
        {
            Type[] types = type.Types() ?? [];
            for (int index = 0; index < types.Length; index++)
            {
                if (MaybeTypeOfKind(types[index], kind))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// Checks a type kind after considering its base constraint. Base-constraint resolution for
    /// instantiable types belongs to the constraint slice and is rejected here.
    /// </summary>
    internal bool MaybeTypeOfKindConsideringBaseConstraint(Type type, TypeFlags kind)
    {
        if (MaybeTypeOfKind(type, kind))
        {
            return true;
        }

        if (HasConstraintDependentType(type))
        {
            throw new NotSupportedException(
                "Base-constraint kind checks require the checker constraint slice.");
        }

        return false;
    }

    private static bool HasConstraintDependentType(Type type)
    {
        if ((type.Flags() & (TypeFlags.Intersection | TypeFlags.Instantiable)) != 0)
        {
            return true;
        }

        if ((type.Flags() & TypeFlags.Union) != 0)
        {
            Type[] types = type.Types() ?? [];
            for (int index = 0; index < types.Length; index++)
            {
                if (HasConstraintDependentType(types[index]))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Returns whether every source union constituent is assignable to the given kind.</summary>
    internal bool AllTypesAssignableToKind(Type source, TypeFlags kind) =>
        AllTypesAssignableToKindEx(source, kind, strict: false);

    /// <summary>Returns whether every source constituent is assignable to a kind with optional strict exclusions.</summary>
    internal bool AllTypesAssignableToKindEx(Type source, TypeFlags kind, bool strict)
    {
        if ((source.Flags() & TypeFlags.Union) != 0)
        {
            Type[] types = source.Types() ?? [];
            for (int index = 0; index < types.Length; index++)
            {
                if (!AllTypesAssignableToKindEx(types[index], kind, strict))
                {
                    return false;
                }
            }

            return true;
        }

        return IsTypeAssignableToKindEx(source, kind, strict);
    }

    /// <summary>Returns whether a type is assignable to a primitive kind.</summary>
    internal bool IsTypeAssignableToKind(Type source, TypeFlags kind) =>
        IsTypeAssignableToKindEx(source, kind, strict: false);

    /// <summary>Returns whether a type is assignable to a kind, optionally excluding top/bottom values.</summary>
    internal bool IsTypeAssignableToKindEx(Type source, TypeFlags kind, bool strict)
    {
        if ((source.Flags() & kind) != 0)
        {
            return true;
        }

        if (strict &&
            (source.Flags() & (TypeFlags.AnyOrUnknown | TypeFlags.Void | TypeFlags.Undefined | TypeFlags.Null)) != 0)
        {
            return false;
        }

        return ((kind & TypeFlags.NumberLike) != 0 && IsTypeAssignableTo(source, NumberType!)) ||
               ((kind & TypeFlags.BigIntLike) != 0 && IsTypeAssignableTo(source, BigIntType!)) ||
               ((kind & TypeFlags.StringLike) != 0 && IsTypeAssignableTo(source, StringType!)) ||
               ((kind & TypeFlags.BooleanLike) != 0 && IsTypeAssignableTo(source, BooleanType!)) ||
               ((kind & TypeFlags.Void) != 0 && IsTypeAssignableTo(source, VoidType!)) ||
               ((kind & TypeFlags.Never) != 0 && IsTypeAssignableTo(source, NeverType!)) ||
               ((kind & TypeFlags.Null) != 0 && IsTypeAssignableTo(source, NullType!)) ||
               ((kind & TypeFlags.Undefined) != 0 && IsTypeAssignableTo(source, UndefinedType!)) ||
               ((kind & TypeFlags.ESSymbol) != 0 && IsTypeAssignableTo(source, ESSymbolType!)) ||
               ((kind & TypeFlags.NonPrimitive) != 0 && IsTypeAssignableTo(source, NonPrimitiveType!));
    }

    /// <summary>
    /// Returns whether a supported source is assignable to a supported target using the shared
    /// checker relation pipeline, preserving normalization, union allocation, and cache effects.
    /// </summary>
    internal bool IsTypeAssignableTo(Type source, Type target) =>
        IsTypeAssignableToRelation(source, target);

    /// <summary>
    /// Lazily marks a strict primitive union with the upstream unknown-like computed bits.
    /// Primitive unions contain no anonymous empty-object constituent, so only the flag side effect applies.
    /// </summary>
    internal bool IsUnknownLikeUnionType(Type type)
    {
        if (!StrictNullChecks || (type.Flags() & TypeFlags.Union) == 0)
        {
            return false;
        }

        if ((type.ObjectFlags() & ObjectFlags.IsUnknownLikeUnionComputed) == 0)
        {
            type.ObjectFlagsValue |= ObjectFlags.IsUnknownLikeUnionComputed;
            Type[] types = type.Types() ?? [];
            bool hasEmptyObject = false;
            for (int index = 0; index < types.Length; index++)
            {
                if ((types[index].Flags() & TypeFlags.Object) != 0)
                {
                    throw new NotSupportedException(
                        "Unknown-like union detection with object constituents requires structured-type membership.");
                }
            }

            if (types.Length >= 3 &&
                (types[0].Flags() & TypeFlags.Undefined) != 0 &&
                (types[1].Flags() & TypeFlags.Null) != 0 &&
                hasEmptyObject)
            {
                type.ObjectFlagsValue |= ObjectFlags.IsUnknownLikeUnion;
            }
        }

        return (type.ObjectFlags() & ObjectFlags.IsUnknownLikeUnion) != 0;
    }
}
