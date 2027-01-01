// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/checker/checker.go (getTypeFacts, getTypeFactsWorker,
// hasTypeFacts, and isZeroBigInt).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ports primitive and union type-fact evaluation for TypeScriptCS;
// member-based object facts and constraint resolution fail explicitly for later slices.

using System;
using TypeScriptCS.JsNum;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    /// <summary>Returns the requested type facts for a primitive or primitive-union type.</summary>
    internal TypeFacts GetTypeFacts(Type type, TypeFacts mask) => GetTypeFactsWorker(type, mask) & mask;

    /// <summary>Returns whether any requested type fact is present.</summary>
    internal bool HasTypeFacts(Type type, TypeFacts mask) => GetTypeFacts(type, mask) != 0;

    private TypeFacts GetTypeFactsWorker(Type type, TypeFacts callerOnlyNeeds)
    {
        TypeFlags flags = type.Flags();
        if ((flags & (TypeFlags.Intersection | TypeFlags.InstantiableNonPrimitive)) != 0 ||
            (flags & (TypeFlags.Index | TypeFlags.StringMapping)) != 0)
        {
            throw new NotSupportedException(
                "Intersection and instantiable type facts require constraint resolution.");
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
            throw new NotSupportedException(
                "Object type facts require structured-member resolution.");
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

        return TypeFacts.UnknownFacts;
    }
}
