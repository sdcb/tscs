// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/relater.go
// (signaturesRelatedTo, constructorVisibilitiesAreCompatible, signatureRelatedTo,
// signaturesIdenticalTo).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: wires checker call/construct signature relations into the
// TypeScriptCS relater, preserving wildcard, abstract-constructor, visibility, pairwise
// and overload-matrix order, identity comparison, strict-function-type variance, and
// relation-mode arity/top-signature rules. Diagnostic chain mutation remains owned by
// the relation elaboration slice; the callback leaves result computation intact.

using System;
using TypeScriptCS.Ast;
using TypeScriptCS.Diagnostics;

namespace TypeScriptCS.Checker;

internal sealed partial class Relater
{
    private Ternary SignaturesRelatedTo(
        Type source,
        Type target,
        SignatureKind kind,
        bool reportErrors,
        IntersectionState intersectionState)
    {
        if (ReferenceEquals(Relation, Checker.IdentityRelation))
        {
            return SignaturesIdenticalTo(source, target, kind);
        }

        // With respect to signatures, the anyFunctionType wildcard is a subtype of
        // every other function type.
        Type? anyFunctionType = Checker.AnyFunctionType;
        if (anyFunctionType is not null && ReferenceEquals(source, anyFunctionType))
        {
            return Ternary.True;
        }

        if (anyFunctionType is not null && ReferenceEquals(target, anyFunctionType))
        {
            return Ternary.False;
        }

        Checker.PrepareTupleMembersForRelation(source);
        Checker.PrepareTupleMembersForRelation(target);
        Signature[] sourceSignatures = Checker.GetSignaturesOfType(source, kind) ?? [];
        Signature[] targetSignatures = Checker.GetSignaturesOfType(target, kind) ?? [];
        if (kind == SignatureKind.Construct &&
            sourceSignatures.Length != 0 &&
            targetSignatures.Length != 0)
        {
            bool sourceIsAbstract = (sourceSignatures[0].FlagsValue & SignatureFlags.Abstract) != 0;
            bool targetIsAbstract = (targetSignatures[0].FlagsValue & SignatureFlags.Abstract) != 0;
            if (sourceIsAbstract && !targetIsAbstract)
            {
                // An abstract constructor type is not assignable to a non-abstract
                // constructor type, as it would otherwise be possible to new an abstract class.
                if (reportErrors)
                {
                    ReportSignatureRelationError(
                        DiagnosticMessages.CannotAssignAnAbstractConstructorTypeToANonAbstractConstructorType);
                }

                return Ternary.False;
            }

            if (!ConstructorVisibilitiesAreCompatible(
                    sourceSignatures[0],
                    targetSignatures[0],
                    reportErrors))
            {
                return Ternary.False;
            }
        }

        Ternary result = Ternary.True;
        bool sameInstantiatedSymbol =
            (source.ObjectFlags() & ObjectFlags.Instantiated) != 0 &&
            (target.ObjectFlags() & ObjectFlags.Instantiated) != 0 &&
            ReferenceEquals(source.SymbolValue, target.SymbolValue);
        bool sameReferenceTarget =
            (source.ObjectFlags() & ObjectFlags.Reference) != 0 &&
            (target.ObjectFlags() & ObjectFlags.Reference) != 0 &&
            ReferenceEquals(source.Target(), target.Target());

        if (sameInstantiatedSymbol || sameReferenceTarget)
        {
            // We have instantiations of the same anonymous type (typically the type of a
            // method). Compare signatures pairwise and erase known-identical type parameters.
            for (int index = 0; index < targetSignatures.Length; index++)
            {
                Ternary related = SignatureRelatedTo(
                    sourceSignatures[index],
                    targetSignatures[index],
                    erase: true,
                    reportErrors,
                    intersectionState);
                if (related == Ternary.False)
                {
                    return Ternary.False;
                }

                result &= related;
            }
        }
        else if (sourceSignatures.Length == 1 && targetSignatures.Length == 1)
        {
            // For simple functions, erase type parameters only for the comparable relation.
            bool eraseGenerics = ReferenceEquals(Relation, Checker.ComparableRelation);
            result = SignatureRelatedTo(
                sourceSignatures[0],
                targetSignatures[0],
                eraseGenerics,
                reportErrors,
                intersectionState);
        }
        else
        {
            for (int targetIndex = 0; targetIndex < targetSignatures.Length; targetIndex++)
            {
                Signature targetSignature = targetSignatures[targetIndex];
                // Only elaborate errors from the first failed target signature.
                bool shouldElaborateErrors = reportErrors;
                bool matched = false;
                for (int sourceIndex = 0; sourceIndex < sourceSignatures.Length; sourceIndex++)
                {
                    Ternary related = SignatureRelatedTo(
                        sourceSignatures[sourceIndex],
                        targetSignature,
                        erase: true,
                        shouldElaborateErrors,
                        intersectionState);
                    if (related != Ternary.False)
                    {
                        result &= related;
                        matched = true;
                        break;
                    }

                    shouldElaborateErrors = false;
                }

                if (!matched)
                {
                    if (shouldElaborateErrors)
                    {
                        throw new NotSupportedException(
                            "Signature relation no-match diagnostics require signatureToString and " +
                            "are outside the Checker/Relations slice.");
                    }

                    return Ternary.False;
                }
            }
        }

        return result;
    }

    private bool ConstructorVisibilitiesAreCompatible(
        Signature sourceSignature,
        Signature targetSignature,
        bool reportErrors)
    {
        if (sourceSignature.DeclarationValue is null || targetSignature.DeclarationValue is null)
        {
            return true;
        }

        ModifierFlags sourceAccessibility =
            sourceSignature.DeclarationValue.ModifierFlags() &
            ModifierFlags.NonPublicAccessibilityModifier;
        ModifierFlags targetAccessibility =
            targetSignature.DeclarationValue.ModifierFlags() &
            ModifierFlags.NonPublicAccessibilityModifier;

        // A public, protected and private signature is assignable to a private signature.
        if (targetAccessibility == ModifierFlags.Private)
        {
            return true;
        }

        // A public and protected signature is assignable to a protected signature.
        if (targetAccessibility == ModifierFlags.Protected &&
            sourceAccessibility != ModifierFlags.Private)
        {
            return true;
        }

        // Only a public signature is assignable to a public signature.
        if (targetAccessibility != ModifierFlags.Protected &&
            sourceAccessibility == ModifierFlags.None)
        {
            return true;
        }

        if (reportErrors)
        {
            ReportSignatureRelationError(
                DiagnosticMessages.CannotAssignA0ConstructorTypeToA1ConstructorType,
                Checker.VisibilityToStringForRelation(sourceAccessibility),
                Checker.VisibilityToStringForRelation(targetAccessibility));
        }

        return false;
    }

    // See signatureAssignableTo, compareSignaturesIdentical.
    private Ternary SignatureRelatedTo(
        Signature source,
        Signature target,
        bool erase,
        bool reportErrors,
        IntersectionState intersectionState)
    {
        SignatureCheckMode checkMode = SignatureCheckMode.None;
        if (ReferenceEquals(Relation, Checker.SubtypeRelation))
        {
            checkMode = SignatureCheckMode.StrictTopSignature;
        }
        else if (ReferenceEquals(Relation, Checker.StrictSubtypeRelation))
        {
            checkMode = SignatureCheckMode.StrictTopSignature | SignatureCheckMode.StrictArity;
        }

        if (erase)
        {
            source = Checker.GetErasedSignature(source);
            target = Checker.GetErasedSignature(target);
        }

        TypeComparer compareTypes = (sourceType, targetType, nestedReportErrors) =>
            CompareSignatureTypes(sourceType, targetType, nestedReportErrors, intersectionState);
        return Checker.CompareSignaturesRelatedForRelation(
            source,
            target,
            checkMode,
            reportErrors,
            ReportSignatureRelationError,
            compareTypes,
            reportUnreliableMarkers: null);
    }

    private Ternary SignaturesIdenticalTo(Type source, Type target, SignatureKind kind)
    {
        Signature[] sourceSignatures = Checker.GetSignaturesOfType(source, kind) ?? [];
        Signature[] targetSignatures = Checker.GetSignaturesOfType(target, kind) ?? [];
        if (sourceSignatures.Length != targetSignatures.Length)
        {
            return Ternary.False;
        }

        Ternary result = Ternary.True;
        for (int index = 0; index < sourceSignatures.Length; index++)
        {
            Ternary related = Checker.CompareSignaturesIdenticalForRelation(
                sourceSignatures[index],
                targetSignatures[index],
                partialMatch: false,
                ignoreThisTypes: false,
                ignoreReturnTypes: false,
                IsRelatedToSimple);
            if (related == Ternary.False)
            {
                return Ternary.False;
            }

            result &= related;
        }

        return result;
    }

    private static void ReportSignatureRelationError(Message message, params object?[] args)
    {
        // Error-chain accumulation is supplied by the relation elaboration slice. The
        // signature relation's ternary outcome is independent of this callback.
        _ = message;
        _ = args;
    }

    /// <summary>
    /// Relates signature parameter/return types through the relater, including the
    /// upstream exact-constraint shortcut for type parameters encountered while a
    /// generic source signature is contextually instantiated. The active relation stack
    /// delegates the constraint comparison to the source recursion direction.
    /// </summary>
    private Ternary CompareSignatureTypes(
        Type source,
        Type target,
        bool reportErrors,
        IntersectionState intersectionState)
    {
        if ((source.Flags() & TypeFlags.TypeParameter) != 0 &&
            !ReferenceEquals(source, target))
        {
            Type constraint = Checker.GetConstraintOfTypeParameterForInference(source) ??
                Checker.UnknownType ??
                throw new InvalidOperationException("Unknown type is not initialized.");
            if (ReferenceEquals(constraint, target))
            {
                return Ternary.True;
            }

            Ternary related = IsRelatedToEx(
                constraint,
                target,
                RecursionFlags.Source,
                reportErrors: false,
                intersectionState);
            return CacheSignatureRelation(source, target, related, intersectionState);
        }

        if ((target.Flags() & TypeFlags.TypeParameter) != 0 &&
            !ReferenceEquals(source, target))
        {
            if ((source.Flags() & TypeFlags.Never) != 0 ||
                ((source.Flags() & TypeFlags.Any) != 0 &&
                 (ReferenceEquals(Relation, Checker.AssignableRelation) ||
                  ReferenceEquals(Relation, Checker.ComparableRelation))))
            {
                return Ternary.True;
            }

            return CacheSignatureRelation(
                source,
                target,
                Ternary.False,
                intersectionState);
        }

        return IsRelatedToEx(
            source,
            target,
            RecursionFlags.Both,
            reportErrors,
            intersectionState);
    }

    /// <summary>
    /// Records a completed type-parameter comparison in the active relation cache.
    /// Upstream reaches these entries through recursiveTypeRelatedTo before entering the
    /// source type-variable constraint branch; caching here preserves later lookups and
    /// relation cache counts without widening the general relation slice.
    /// </summary>
    private Ternary CacheSignatureRelation(
        Type source,
        Type target,
        Ternary result,
        IntersectionState intersectionState)
    {
        (CacheHashKey key, _) = Checker.GetRelationKey(
            source,
            target,
            intersectionState,
            ReferenceEquals(Relation, Checker.IdentityRelation),
            ignoreConstraints: false);
        if (Relation.Get(key) == RelationComparisonResult.None)
        {
            Relation.Set(
                key,
                result == Ternary.False
                    ? RelationComparisonResult.Failed
                    : RelationComparisonResult.Succeeded);
            if (RelationCount > 0)
            {
                RelationCount--;
            }
        }

        return result;
    }
}
