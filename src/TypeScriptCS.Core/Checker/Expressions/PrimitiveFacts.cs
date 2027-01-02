// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/checker/checker.go (getTypeFacts, getTypeFactsWorker,
// hasTypeFacts, and isZeroBigInt).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ports primitive, object, and union type-fact evaluation
// for TypeScriptCS using the shared structured-member resolver and relation checker.
// Intersection and constrained type facts resolve their shared base constraints
// before classification; unsupported mapped and conditional type constraints
// continue to fail explicitly.

using System;
using TypeScriptCS.JsNum;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    /// <summary>Returns the requested type facts for a primitive, object, or union type.</summary>
    internal TypeFacts GetTypeFacts(Type type, TypeFacts mask) => GetTypeFactsWorker(type, mask) & mask;

    /// <summary>Returns whether any requested type fact is present.</summary>
    internal bool HasTypeFacts(Type type, TypeFacts mask) => GetTypeFacts(type, mask) != 0;

    private TypeFacts GetTypeFactsWorker(Type type, TypeFacts callerOnlyNeeds)
    {
        TypeFlags flags = type.Flags();
        if ((flags & (TypeFlags.Intersection | TypeFlags.InstantiableNonPrimitive)) != 0 ||
            (flags & (TypeFlags.Index | TypeFlags.StringMapping)) != 0)
        {
            Type? constraint = GetBaseConstraintOfType(type);
            type = constraint ?? RequireInitializedType(UnknownType, nameof(UnknownType));
            flags = type.Flags();
        }

        if ((flags & (TypeFlags.String | TypeFlags.StringMapping)) != 0)
        {
            return StrictNullChecks ? TypeFacts.StringStrictFacts : TypeFacts.StringFacts;
        }

        if ((flags & (TypeFlags.StringLiteral | TypeFlags.TemplateLiteral)) != 0)
        {
            bool isEmpty = (flags & TypeFlags.StringLiteral) != 0 && GetStringLiteralValue(type).Length == 0;
            if (StrictNullChecks)
            {
                return isEmpty
                    ? TypeFacts.EmptyStringStrictFacts
                    : TypeFacts.NonEmptyStringStrictFacts;
            }

            return isEmpty ? TypeFacts.EmptyStringFacts : TypeFacts.NonEmptyStringFacts;
        }

        if ((flags & (TypeFlags.Number | TypeFlags.Enum)) != 0)
        {
            return StrictNullChecks ? TypeFacts.NumberStrictFacts : TypeFacts.NumberFacts;
        }

        if ((flags & TypeFlags.NumberLiteral) != 0)
        {
            bool isZero = GetNumberLiteralValue(type).Value == 0.0;
            if (StrictNullChecks)
            {
                return isZero ? TypeFacts.ZeroNumberStrictFacts : TypeFacts.NonZeroNumberStrictFacts;
            }

            return isZero ? TypeFacts.ZeroNumberFacts : TypeFacts.NonZeroNumberFacts;
        }

        if ((flags & TypeFlags.BigInt) != 0)
        {
            return StrictNullChecks ? TypeFacts.BigIntStrictFacts : TypeFacts.BigIntFacts;
        }

        if ((flags & TypeFlags.BigIntLiteral) != 0)
        {
            bool isZero = GetBigIntLiteralValue(type) == default(PseudoBigInt);
            if (StrictNullChecks)
            {
                return isZero ? TypeFacts.ZeroBigIntStrictFacts : TypeFacts.NonZeroBigIntStrictFacts;
            }

            return isZero ? TypeFacts.ZeroBigIntFacts : TypeFacts.NonZeroBigIntFacts;
        }

        if ((flags & TypeFlags.Boolean) != 0)
        {
            return StrictNullChecks ? TypeFacts.BooleanStrictFacts : TypeFacts.BooleanFacts;
        }

        if ((flags & TypeFlags.BooleanLike) != 0)
        {
            bool isFalse = ReferenceEquals(type, FalseType) || ReferenceEquals(type, RegularFalseType);
            if (StrictNullChecks)
            {
                return isFalse ? TypeFacts.FalseStrictFacts : TypeFacts.TrueStrictFacts;
            }

            return isFalse ? TypeFacts.FalseFacts : TypeFacts.TrueFacts;
        }

        if ((flags & TypeFlags.Object) != 0)
        {
            TypeFacts possibleFacts = StrictNullChecks
                ? TypeFacts.EmptyObjectStrictFacts |
                  TypeFacts.FunctionStrictFacts |
                  TypeFacts.ObjectStrictFacts
                : TypeFacts.EmptyObjectFacts |
                  TypeFacts.FunctionFacts |
                  TypeFacts.ObjectFacts;
            if ((callerOnlyNeeds & possibleFacts) == 0)
            {
                // If the caller does not care about any fact an object could produce,
                // return zero without resolving its members.
                return TypeFacts.None;
            }

            if ((type.ObjectFlags() & ObjectFlags.Anonymous) != 0 &&
                IsEmptyObjectTypeForFacts(type))
            {
                return StrictNullChecks
                    ? TypeFacts.EmptyObjectStrictFacts
                    : TypeFacts.EmptyObjectFacts;
            }

            if (IsFunctionObjectTypeForFacts(type))
            {
                return StrictNullChecks
                    ? TypeFacts.FunctionStrictFacts
                    : TypeFacts.FunctionFacts;
            }

            return StrictNullChecks
                ? TypeFacts.ObjectStrictFacts
                : TypeFacts.ObjectFacts;
        }

        if ((flags & TypeFlags.Void) != 0)
        {
            return TypeFacts.VoidFacts;
        }

        if ((flags & TypeFlags.Undefined) != 0)
        {
            return TypeFacts.UndefinedFacts;
        }

        if ((flags & TypeFlags.Null) != 0)
        {
            return TypeFacts.NullFacts;
        }

        if ((flags & TypeFlags.ESSymbolLike) != 0)
        {
            return StrictNullChecks ? TypeFacts.SymbolStrictFacts : TypeFacts.SymbolFacts;
        }

        if ((flags & TypeFlags.NonPrimitive) != 0)
        {
            return StrictNullChecks ? TypeFacts.ObjectStrictFacts : TypeFacts.ObjectFacts;
        }

        if ((flags & TypeFlags.Never) != 0)
        {
            return TypeFacts.None;
        }

        if ((flags & TypeFlags.Union) != 0)
        {
            TypeFacts facts = TypeFacts.None;
            Type[] types = type.Types() ?? [];
            for (int index = 0; index < types.Length; index++)
            {
                facts |= GetTypeFactsWorker(types[index], callerOnlyNeeds);
            }

            return facts;
        }

        if ((flags & TypeFlags.Intersection) != 0)
        {
            return GetIntersectionTypeFacts(type, callerOnlyNeeds);
        }

        return TypeFacts.UnknownFacts;
    }

    /// <summary>Ports upstream <c>getIntersectionTypeFacts</c>.</summary>
    private TypeFacts GetIntersectionTypeFacts(Type type, TypeFacts callerOnlyNeeds)
    {
        // When an intersection contains a primitive type, ignore object constituents
        // because they are presumably type tags. Some facts are ored and others anded.
        bool ignoreObjects = MaybeTypeOfKind(type, TypeFlags.Primitive);
        TypeFacts oredFacts = TypeFacts.None;
        TypeFacts andedFacts = TypeFacts.All;
        Type[] types = type.Types() ?? [];
        for (int index = 0; index < types.Length; index++)
        {
            Type constituent = types[index];
            if (!(ignoreObjects && (constituent.Flags() & TypeFlags.Object) != 0))
            {
                TypeFacts constituentFacts = GetTypeFactsWorker(constituent, callerOnlyNeeds);
                oredFacts |= constituentFacts;
                andedFacts &= constituentFacts;
            }
        }

        return (oredFacts & TypeFacts.OrFactsMask) |
               (andedFacts & TypeFacts.AndFactsMask);
    }

    /// <summary>Ports the object-type guard in upstream <c>isEmptyObjectType</c>.</summary>
    private bool IsEmptyObjectTypeForFacts(Type type) =>
        !IsGenericMappedType(type) &&
        !ReferenceEquals(type, AnyFunctionType) &&
        IsEmptyObjectTypeForRelation(type);

    /// <summary>Ports upstream <c>isFunctionObjectType</c> for type-fact selection.</summary>
    private bool IsFunctionObjectTypeForFacts(Type type)
    {
        if ((type.ObjectFlags() & ObjectFlags.EvolvingArray) != 0)
        {
            return false;
        }

        if ((GetSignaturesOfType(type, SignatureKind.Call)?.Length ?? 0) != 0 ||
            (GetSignaturesOfType(type, SignatureKind.Construct)?.Length ?? 0) != 0)
        {
            return true;
        }

        return GetPropertyOfObjectType(type, "bind") is not null &&
               GlobalFunctionType is not null &&
               IsTypeSubtypeOf(type, GlobalFunctionType);
    }
}
