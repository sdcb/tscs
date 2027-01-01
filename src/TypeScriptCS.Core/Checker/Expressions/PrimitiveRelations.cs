// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/checker/checker.go (maybeTypeOfKind,
// maybeTypeOfKindConsideringBaseConstraint, allTypesAssignableToKind,
// isTypeAssignableToKind) and internal/checker/relater.go (fresh-literal
// normalization and primitive branches of isTypeRelatedTo/isSimpleTypeRelatedTo).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ports the primitive and primitive-union relation subset needed by
// literal expressions; structured and generic relation branches fail explicitly for later slices.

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
    /// Returns whether a primitive or primitive-union source is assignable to a primitive target.
    /// The fresh-literal normalization and relation checks preserve upstream ordering.
    /// </summary>
    internal bool IsTypeAssignableTo(Type source, Type target)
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

        if (IsSimplePrimitiveAssignableTo(source, target))
        {
            return true;
        }

        if ((source.Flags() & TypeFlags.Union) != 0)
        {
            Type[] types = source.Types() ?? [];
            for (int index = 0; index < types.Length; index++)
            {
                if (!IsTypeAssignableTo(types[index], target))
                {
                    return false;
                }
            }

            return true;
        }

        if ((target.Flags() & TypeFlags.Union) != 0)
        {
            Type[] types = target.Types() ?? [];
            for (int index = 0; index < types.Length; index++)
            {
                if (IsTypeAssignableTo(source, types[index]))
                {
                    return true;
                }
            }

            return false;
        }

        return false;
    }

    private bool IsSimplePrimitiveAssignableTo(Type source, Type target)
    {
        TypeFlags sourceFlags = source.Flags();
        TypeFlags targetFlags = target.Flags();
        const TypeFlags unsupported =
            TypeFlags.Object | TypeFlags.Intersection | TypeFlags.Enum | TypeFlags.EnumLiteral |
            TypeFlags.Instantiable | TypeFlags.TemplateLiteral | TypeFlags.StringMapping;
        if ((sourceFlags & unsupported) != 0 || (targetFlags & unsupported) != 0)
        {
            throw new NotSupportedException(
                "Assignability for structured, enum, intersection, or instantiable types requires the relater slice.");
        }

        if (((sourceFlags | targetFlags) & ~TypeFlags.StructuredOrInstantiable) == 0)
        {
            return (targetFlags & TypeFlags.Union) != 0 && IsUnknownLikeUnionType(target);
        }

        if ((targetFlags & TypeFlags.Any) != 0 ||
            (sourceFlags & TypeFlags.Never) != 0 ||
            ReferenceEquals(source, WildcardType))
        {
            return true;
        }

        if ((targetFlags & TypeFlags.Unknown) != 0)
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

        if ((sourceFlags & TypeFlags.Any) != 0)
        {
            return true;
        }

        _ = IsUnknownLikeUnionType(target);
        return false;
    }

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
