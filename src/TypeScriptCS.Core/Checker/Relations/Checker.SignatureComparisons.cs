// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/relater.go
// (compareSignaturesRelated contextual-instantiation path,
// compareSignaturesIdentical, compareTypePredicatesIdentical), and
// .reference/TypeScript/tsc/internal/checker/checker.go
// (getConstraintOrUnknownFromTypeParameter, getDefaultOrUnknownFromTypeParameter).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: adds the relation slice's contextual generic signature
// comparison and signature identity workers, reusing the existing checker signature
// helpers, type mapper, instantiation, constraint/default, and predicate utilities.

using System;
using TypeScriptCS.Ast;
using TypeScriptCS.Diagnostics;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    /// <summary>
    /// Dispatches relation signature comparisons. Non-generic comparisons and generic
    /// signatures sharing type parameters reuse the existing signature-relation core;
    /// generic source signatures with distinct type parameters first undergo the upstream
    /// canonicalization and contextual instantiation after the top/arity checks.
    /// </summary>
    internal Ternary CompareSignaturesRelatedForRelation(
        Signature source,
        Signature target,
        SignatureCheckMode checkMode,
        bool reportErrors,
        ErrorReporter? errorReporter,
        TypeComparer compareTypes,
        TypeMapper? reportUnreliableMarkers)
    {
        if (source.TypeParameters() is not { Length: > 0 } ||
            SameSignatureTypeReferences(source.TypeParameters(), target.TypeParameters()))
        {
            return CompareSignaturesRelated(
                source,
                target,
                checkMode,
                reportErrors,
                errorReporter,
                compareTypes,
                reportUnreliableMarkers);
        }

        return CompareSignaturesRelatedWithContextualInstantiation(
            source,
            target,
            checkMode,
            reportErrors,
            errorReporter,
            compareTypes,
            reportUnreliableMarkers);
    }

    /// <summary>
    /// Ports the generic contextual-instantiation path of compareSignaturesRelated with
    /// upstream ordering: top-signature and arity rejection precede canonicalization and
    /// instantiateSignatureInContextOf, followed by this, parameter, and return checks.
    /// </summary>
    private Ternary CompareSignaturesRelatedWithContextualInstantiation(
        Signature source,
        Signature target,
        SignatureCheckMode checkMode,
        bool reportErrors,
        ErrorReporter? errorReporter,
        TypeComparer compareTypes,
        TypeMapper? reportUnreliableMarkers)
    {
        if (ReferenceEquals(source, target))
        {
            return Ternary.True;
        }

        bool strictTopSignature = (checkMode & SignatureCheckMode.StrictTopSignature) != 0;
        if (!(strictTopSignature && IsTopSignature(source)) && IsTopSignature(target))
        {
            return Ternary.True;
        }

        if (strictTopSignature && IsTopSignature(source) && !IsTopSignature(target))
        {
            return Ternary.False;
        }

        EnsureSupportedRestTupleParameter(source);
        EnsureSupportedRestTupleParameter(target);
        int targetCount = GetParameterCount(target);
        bool sourceHasMoreParameters = false;
        if (!HasEffectiveRestParameter(target))
        {
            if ((checkMode & SignatureCheckMode.StrictArity) != 0)
            {
                sourceHasMoreParameters =
                    HasEffectiveRestParameter(source) || GetParameterCount(source) > targetCount;
            }
            else
            {
                sourceHasMoreParameters = GetMinArgumentCount(source) > targetCount;
            }
        }

        if (sourceHasMoreParameters)
        {
            if (reportErrors && (checkMode & SignatureCheckMode.StrictArity) == 0)
            {
                ReportSignatureRelationError(
                    errorReporter,
                    DiagnosticMessages.TargetSignatureProvidesTooFewArgumentsExpected0OrMoreButGot1,
                    GetMinArgumentCount(source),
                    targetCount);
            }

            return Ternary.False;
        }

        target = GetCanonicalSignature(target);
        source = InstantiateSignatureInContextOf(
            source,
            target,
            inferenceContext: null,
            compareTypes);

        int sourceCount = GetParameterCount(source);
        Type? sourceRestType = GetNonArrayRestType(source);
        Type? targetRestType = GetNonArrayRestType(target);
        if (sourceRestType is not null || targetRestType is not null)
        {
            _ = InstantiateType(sourceRestType ?? targetRestType, reportUnreliableMarkers);
        }

        Kind kind = target.DeclarationValue?.Kind ?? Kind.Unknown;
        bool strictVariance =
            (checkMode & SignatureCheckMode.Callback) == 0 &&
            StrictFunctionTypes &&
            kind != Kind.MethodDeclaration &&
            kind != Kind.MethodSignature &&
            kind != Kind.Constructor;

        Ternary result = Ternary.True;
        Type? sourceThisType = GetThisTypeOfSignature(source);
        if (sourceThisType is not null && !ReferenceEquals(sourceThisType, VoidType))
        {
            Type? targetThisType = GetThisTypeOfSignature(target);
            if (targetThisType is not null)
            {
                Ternary related = Ternary.False;
                if (!strictVariance)
                {
                    related = compareTypes(sourceThisType, targetThisType, false);
                }

                if (related == Ternary.False)
                {
                    related = compareTypes(targetThisType, sourceThisType, reportErrors);
                }

                if (related == Ternary.False)
                {
                    if (reportErrors)
                    {
                        ReportSignatureRelationError(
                            errorReporter,
                            DiagnosticMessages.TheThisTypesOfEachSignatureAreIncompatible);
                    }

                    return Ternary.False;
                }

                result &= related;
            }
        }

        int paramCount = sourceRestType is not null || targetRestType is not null
            ? Math.Min(sourceCount, targetCount)
            : Math.Max(sourceCount, targetCount);
        int restIndex = sourceRestType is not null || targetRestType is not null
            ? paramCount - 1
            : -1;

        for (int index = 0; index < paramCount; index++)
        {
            Type? sourceType = index == restIndex
                ? GetRestOrAnyTypeAtPosition(source, index)
                : TryGetTypeAtPosition(source, index);
            Type? targetType = index == restIndex
                ? GetRestOrAnyTypeAtPosition(target, index)
                : TryGetTypeAtPosition(target, index);
            if (sourceType is not null &&
                targetType is not null &&
                (!ReferenceEquals(sourceType, targetType) ||
                 (checkMode & SignatureCheckMode.StrictArity) != 0))
            {
                Signature? sourceSig = null;
                Signature? targetSig = null;
                if ((checkMode & SignatureCheckMode.Callback) == 0 &&
                    !IsInstantiatedGenericParameter(source, index))
                {
                    sourceSig = GetSingleCallSignature(GetNonNullableTypeForSignature(sourceType));
                }

                if ((checkMode & SignatureCheckMode.Callback) == 0 &&
                    !IsInstantiatedGenericParameter(target, index))
                {
                    targetSig = GetSingleCallSignature(GetNonNullableTypeForSignature(targetType));
                }

                bool callbacks =
                    sourceSig is not null &&
                    targetSig is not null &&
                    GetTypePredicateOfSignature(sourceSig) is null &&
                    GetTypePredicateOfSignature(targetSig) is null &&
                    GetTypeFactsForSignatureParameter(sourceType, TypeFacts.IsUndefinedOrNull) ==
                    GetTypeFactsForSignatureParameter(targetType, TypeFacts.IsUndefinedOrNull);

                Ternary related;
                if (callbacks)
                {
                    related = CompareSignaturesRelatedForRelation(
                        targetSig!,
                        sourceSig!,
                        (checkMode & SignatureCheckMode.StrictArity) |
                            (strictVariance
                                ? SignatureCheckMode.StrictCallback
                                : SignatureCheckMode.BivariantCallback),
                        reportErrors,
                        errorReporter,
                        compareTypes,
                        reportUnreliableMarkers);
                }
                else
                {
                    related = Ternary.False;
                    if ((checkMode & SignatureCheckMode.Callback) == 0 && !strictVariance)
                    {
                        related = compareTypes(sourceType, targetType, false);
                    }

                    if (related == Ternary.False)
                    {
                        related = compareTypes(targetType, sourceType, reportErrors);
                    }
                }

                if (related != Ternary.False &&
                    (checkMode & SignatureCheckMode.StrictArity) != 0 &&
                    index >= GetMinArgumentCount(source) &&
                    index < GetMinArgumentCount(target) &&
                    compareTypes(sourceType, targetType, false) != Ternary.False)
                {
                    related = Ternary.False;
                }

                if (related == Ternary.False)
                {
                    if (reportErrors)
                    {
                        ReportSignatureRelationError(
                            errorReporter,
                            DiagnosticMessages.TypesOfParameters0And1AreIncompatible,
                            GetParameterNameAtPosition(source, index),
                            GetParameterNameAtPosition(target, index));
                    }

                    return Ternary.False;
                }

                result &= related;
            }
        }

        if ((checkMode & SignatureCheckMode.IgnoreReturnTypes) == 0)
        {
            Type targetReturnType = GetNonCircularReturnTypeOfSignature(target);
            if (ReferenceEquals(targetReturnType, VoidType) || ReferenceEquals(targetReturnType, AnyType))
            {
                return result;
            }

            Type sourceReturnType = GetNonCircularReturnTypeOfSignature(source);
            TypePredicate? targetTypePredicate = GetTypePredicateOfSignature(target);
            if (targetTypePredicate is not null)
            {
                TypePredicate? sourceTypePredicate = GetTypePredicateOfSignature(source);
                if (sourceTypePredicate is not null)
                {
                    result &= CompareTypePredicateRelatedTo(
                        sourceTypePredicate,
                        targetTypePredicate,
                        reportErrors,
                        errorReporter,
                        compareTypes);
                }
                else if (targetTypePredicate.Kind() is TypePredicateKind.Identifier or TypePredicateKind.This)
                {
                    if (reportErrors)
                    {
                        throw new NotSupportedException(
                            "SignatureToString diagnostics require the type-display signature builder " +
                            "and are outside the Checker/Relations slice.");
                    }

                    return Ternary.False;
                }
            }
            else
            {
                Ternary related = Ternary.False;
                if ((checkMode & SignatureCheckMode.BivariantCallback) != 0)
                {
                    related = compareTypes(targetReturnType, sourceReturnType, false);
                }

                if (related == Ternary.False)
                {
                    related = compareTypes(sourceReturnType, targetReturnType, reportErrors);
                }

                result &= related;
                if (result == Ternary.False && reportErrors)
                {
                    bool noParameters =
                        (source.ParametersData?.Length ?? 0) == 0 &&
                        (target.ParametersData?.Length ?? 0) == 0;
                    Message message;
                    if (noParameters)
                    {
                        message = (source.Flags() & SignatureFlags.Construct) != 0
                            ? DiagnosticMessages.ConstructSignaturesWithNoArgumentsHaveIncompatibleReturnTypes0And1
                            : DiagnosticMessages.CallSignaturesWithNoArgumentsHaveIncompatibleReturnTypes0And1;
                    }
                    else
                    {
                        message = (source.Flags() & SignatureFlags.Construct) != 0
                            ? DiagnosticMessages.ConstructSignatureReturnTypes0And1AreIncompatible
                            : DiagnosticMessages.CallSignatureReturnTypes0And1AreIncompatible;
                    }

                    ReportSignatureRelationError(
                        errorReporter,
                        message,
                        TypeToString(sourceReturnType),
                        TypeToString(targetReturnType));
                }
            }
        }

        return result;
    }

    /// <summary>
    /// Ports compareSignaturesIdentical for the relater's identity relation. Parameter
    /// comparison is prescribed (target to source), generic constraints/defaults are
    /// mapped before erasure, and return predicates use identical predicate kinds.
    /// </summary>
    internal Ternary CompareSignaturesIdenticalForRelation(
        Signature source,
        Signature target,
        bool partialMatch,
        bool ignoreThisTypes,
        bool ignoreReturnTypes,
        Func<Type, Type, Ternary> compareTypes)
    {
        if (ReferenceEquals(source, target))
        {
            return Ternary.True;
        }

        if (!IsMatchingSignature(source, target, partialMatch))
        {
            return Ternary.False;
        }

        int sourceTypeParameterCount = source.TypeParameters()?.Length ?? 0;
        int targetTypeParameterCount = target.TypeParameters()?.Length ?? 0;
        if (sourceTypeParameterCount != targetTypeParameterCount)
        {
            return Ternary.False;
        }

        if (targetTypeParameterCount != 0)
        {
            Type[] sourceTypeParameters = source.TypeParameters()!;
            Type[] targetTypeParameters = target.TypeParameters()!;
            TypeMapper mapper = NewTypeMapper(sourceTypeParameters, targetTypeParameters);
            for (int index = 0; index < targetTypeParameterCount; index++)
            {
                Type sourceTypeParameter = sourceTypeParameters[index];
                Type targetTypeParameter = targetTypeParameters[index];
                if (ReferenceEquals(sourceTypeParameter, targetTypeParameter))
                {
                    continue;
                }

                Type sourceConstraint = InstantiateType(
                    GetConstraintOrUnknownFromTypeParameterForRelation(sourceTypeParameter),
                    mapper) ?? throw new InvalidOperationException("Source constraint instantiation returned null.");
                Type targetConstraint = GetConstraintOrUnknownFromTypeParameterForRelation(targetTypeParameter);
                if (compareTypes(sourceConstraint, targetConstraint) == Ternary.False)
                {
                    return Ternary.False;
                }

                Type sourceDefault = InstantiateType(
                    GetDefaultOrUnknownFromTypeParameterForRelation(sourceTypeParameter),
                    mapper) ?? throw new InvalidOperationException("Source default instantiation returned null.");
                Type targetDefault = GetDefaultOrUnknownFromTypeParameterForRelation(targetTypeParameter);
                if (compareTypes(sourceDefault, targetDefault) == Ternary.False)
                {
                    return Ternary.False;
                }
            }

            source = InstantiateSignatureEx(source, mapper, eraseTypeParameters: true);
        }

        Ternary result = Ternary.True;
        if (!ignoreThisTypes)
        {
            Type? sourceThisType = GetThisTypeOfSignature(source);
            if (sourceThisType is not null)
            {
                Type? targetThisType = GetThisTypeOfSignature(target);
                if (targetThisType is not null)
                {
                    Ternary related = compareTypes(sourceThisType, targetThisType);
                    if (related == Ternary.False)
                    {
                        return Ternary.False;
                    }

                    result &= related;
                }
            }
        }

        int targetParameterCount = GetParameterCount(target);
        for (int index = 0; index < targetParameterCount; index++)
        {
            Type sourceType = GetTypeAtPosition(source, index);
            Type targetType = GetTypeAtPosition(target, index);
            Ternary related = compareTypes(targetType, sourceType);
            if (related == Ternary.False)
            {
                return Ternary.False;
            }

            result &= related;
        }

        if (!ignoreReturnTypes)
        {
            TypePredicate? sourceTypePredicate = GetTypePredicateOfSignature(source);
            TypePredicate? targetTypePredicate = GetTypePredicateOfSignature(target);
            if (sourceTypePredicate is not null || targetTypePredicate is not null)
            {
                result &= CompareTypePredicatesIdenticalForRelation(
                    sourceTypePredicate,
                    targetTypePredicate,
                    compareTypes);
            }
            else
            {
                result &= compareTypes(
                    GetReturnTypeOfSignature(source),
                    GetReturnTypeOfSignature(target));
            }
        }

        return result;
    }

    /// <summary>Ports compareTypePredicatesIdentical with shared predicate-kind matching.</summary>
    internal Ternary CompareTypePredicatesIdenticalForRelation(
        TypePredicate? source,
        TypePredicate? target,
        Func<Type, Type, Ternary> compareTypes)
    {
        if (source is null || target is null || !TypePredicateKindsMatch(source, target))
        {
            return Ternary.False;
        }

        if (ReferenceEquals(source.TypeData, target.TypeData))
        {
            return Ternary.True;
        }

        if (source.TypeData is not null && target.TypeData is not null)
        {
            return compareTypes(source.TypeData, target.TypeData);
        }

        return Ternary.False;
    }

    private Type GetDefaultOrUnknownFromTypeParameterForRelation(Type type) =>
        GetDefaultFromTypeParameterForInference(type) ??
        RequireInitializedType(UnknownType, nameof(UnknownType));

    private Type GetConstraintOrUnknownFromTypeParameterForRelation(Type type) =>
        GetConstraintOfTypeParameterForInference(type) ??
        RequireInitializedType(UnknownType, nameof(UnknownType));

    /// <summary>Formats a non-public accessibility mask for constructor relation diagnostics.</summary>
    internal static string VisibilityToStringForRelation(ModifierFlags flags) =>
        flags == ModifierFlags.Private
            ? "private"
            : flags == ModifierFlags.Protected
                ? "protected"
                : "public";
}
