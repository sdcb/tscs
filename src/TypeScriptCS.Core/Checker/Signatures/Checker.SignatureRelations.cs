// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/relater.go
// (isSignatureAssignableTo, compareSignaturesRelated,
// compareTypePredicateRelatedTo, isTopSignature, getTypeAtPosition,
// tryGetTypeAtPosition, getRestOrAnyTypeAtPosition, getRestTypeAtPosition,
// getNonArrayRestType, getEffectiveRestType, sliceTupleType,
// getThisTypeOfSignature, isInstantiatedGenericParameter,
// getTypePredicateOfSignature, getUnionOrIntersectionTypePredicate,
// createTypePredicateFromTypePredicateNode, and instantiateTypePredicate),
// .reference/TypeScript/tsc/internal/checker/checker.go
// (getSingleSignature, getSingleCallSignature, createArrayType, and
// createArrayTypeEx), and
// .reference/TypeScript/tsc/internal/checker/printer.go
// (typePredicateToString for diagnostics).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ported signature assignability comparison, strict and
// bivariant variance, this/rest/optional handling, type-predicate relations, and
// signature-position helpers to C# for TypeScriptCS. Return type resolution is
// shared with the Symbols slice. Generic contextual signature instantiation and
// full signature printing fail explicitly.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.JsNum;
using AstTools = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Checker;

/// <summary>Compares two checker types and returns the upstream ternary relation result.</summary>
internal delegate Ternary TypeComparer(Type source, Type target, bool reportErrors);

/// <summary>Receives a diagnostic message and its ordered formatting arguments.</summary>
internal delegate void ErrorReporter(Message message, params object?[] args);

internal partial class Checker
{
    /// <summary>Returns whether source is assignable to target while optionally ignoring return types.</summary>
    internal bool IsSignatureAssignableTo(
        Signature source,
        Signature target,
        bool ignoreReturnTypes)
    {
        SignatureCheckMode checkMode = ignoreReturnTypes
            ? SignatureCheckMode.IgnoreReturnTypes
            : SignatureCheckMode.None;
        return CompareSignaturesRelated(
            source,
            target,
            checkMode,
            reportErrors: false,
            errorReporter: null,
            compareTypes: CompareTypesAssignableWorker,
            reportUnreliableMarkers: null) != Ternary.False;
    }

    /// <summary>Ports the upstream signature relation core with explicit ordering and variance modes.</summary>
    internal Ternary CompareSignaturesRelated(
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

        Type[]? sourceTypeParameters = source.TypeParameters();
        if (sourceTypeParameters is { Length: > 0 } &&
            !SameSignatureTypeReferences(sourceTypeParameters, target.TypeParameters()))
        {
            throw new NotSupportedException(
                "Generic signature contextual instantiation requires getCanonicalSignature and " +
                "instantiateSignatureInContextOf and is outside the Checker/Signatures slice.");
        }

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
                    related = CompareSignaturesRelated(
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
                            "SignatureToString diagnostics require the type-display signature builder and are " +
                            "outside the Checker/Signatures slice.");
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

    /// <summary>Compares source and target type predicates in the upstream order.</summary>
    internal Ternary CompareTypePredicateRelatedTo(
        TypePredicate source,
        TypePredicate target,
        bool reportErrors,
        ErrorReporter? errorReporter,
        TypeComparer compareTypes)
    {
        if (source.Kind() != target.Kind())
        {
            if (reportErrors)
            {
                ReportSignatureRelationError(
                    errorReporter,
                    DiagnosticMessages.AThisBasedTypeGuardIsNotCompatibleWithAParameterBasedTypeGuard);
                ReportSignatureRelationError(
                    errorReporter,
                    DiagnosticMessages.TypePredicate0IsNotAssignableTo1,
                    TypePredicateToString(source),
                    TypePredicateToString(target));
            }

            return Ternary.False;
        }

        if (source.Kind() is TypePredicateKind.Identifier or TypePredicateKind.AssertsIdentifier &&
            source.ParameterIndex() != target.ParameterIndex())
        {
            if (reportErrors)
            {
                ReportSignatureRelationError(
                    errorReporter,
                    DiagnosticMessages.Parameter0IsNotInTheSamePositionAsParameter1,
                    source.ParameterName(),
                    target.ParameterName());
                ReportSignatureRelationError(
                    errorReporter,
                    DiagnosticMessages.TypePredicate0IsNotAssignableTo1,
                    TypePredicateToString(source),
                    TypePredicateToString(target));
            }

            return Ternary.False;
        }

        Ternary related;
        if (ReferenceEquals(source.TypeData, target.TypeData))
        {
            related = Ternary.True;
        }
        else if (source.TypeData is not null && target.TypeData is not null)
        {
            related = compareTypes(source.TypeData, target.TypeData, reportErrors);
        }
        else
        {
            related = Ternary.False;
        }

        if (related == Ternary.False && reportErrors)
        {
            ReportSignatureRelationError(
                errorReporter,
                DiagnosticMessages.TypePredicate0IsNotAssignableTo1,
                TypePredicateToString(source),
                TypePredicateToString(target));
        }

        return related;
    }

    /// <summary>Returns whether a signature matches the upstream top-signature shape.</summary>
    internal bool IsTopSignature(Signature signature)
    {
        Type[]? typeParameters = signature.TypeParameters();
        Symbol[]? parameters = signature.ParametersData;
        if ((typeParameters?.Length ?? 0) == 0 &&
            (signature.ThisParameter() is null ||
             (GetTypeOfParameter(signature.ThisParameter()!).Flags() & TypeFlags.Any) != 0) &&
            (parameters?.Length ?? 0) == 1 &&
            SignatureHasRestParameter(signature))
        {
            Type paramType = GetTypeOfParameter(parameters![0]);
            Type restType = IsArrayType(paramType)
                ? GetTypeArguments(paramType)![0]
                : paramType;
            return (restType.Flags() & (TypeFlags.Any | TypeFlags.Never)) != 0 &&
                (GetReturnTypeOfSignature(signature).Flags() & TypeFlags.AnyOrUnknown) != 0;
        }

        return false;
    }

    /// <summary>Returns the parameter type at a fixed or rest position, or null when out of bounds.</summary>
    internal Type? TryGetTypeAtPosition(Signature signature, int pos)
    {
        Symbol[]? parameters = signature.ParametersData;
        int length = parameters?.Length ?? 0;
        int paramCount = length - (SignatureHasRestParameter(signature) ? 1 : 0);
        if (pos >= 0 && pos < paramCount)
        {
            return GetTypeOfParameter(parameters![pos]);
        }

        if (SignatureHasRestParameter(signature))
        {
            Type restType = GetTypeOfSymbol(parameters![paramCount]);
            int index = pos - paramCount;
            if (!IsTupleType(restType))
            {
                if (IsArrayType(restType))
                {
                    return GetElementTypeOfArrayType(restType);
                }

                if ((restType.Flags() & TypeFlags.Any) != 0)
                {
                    return restType;
                }

                throw new NotSupportedException(
                    "Indexed access for a non-array rest parameter type is outside the Checker/Signatures slice.");
            }

            TupleType target = restType.TargetTupleType()!;
            if ((target.CombinedFlags & ElementFlags.Variadic) != 0)
            {
                throw new NotSupportedException(
                    "Indexed access for variadic tuple rest parameters is outside the Checker/Signatures slice.");
            }

            if ((target.CombinedFlags & ElementFlags.Variable) != 0 || index < target.FixedLength())
            {
                Type[]? typeArguments = GetTypeArguments(restType);
                if (typeArguments is not null && index >= 0 && index < typeArguments.Length)
                {
                    Type element = typeArguments[index];
                    TupleElementInfo[]? elementInfos = target.ElementInfosData;
                    ElementFlags flags = elementInfos is not null && index < elementInfos.Length
                        ? elementInfos[index].FlagsData
                        : ElementFlags.Required;
                    if ((flags & ElementFlags.Variadic) != 0)
                    {
                        return GetElementTypeOfArrayType(element) ??
                            throw new NotSupportedException(
                                "Indexed access for a variadic tuple element requires an array element type.");
                    }

                    return element;
                }

                if ((target.CombinedFlags & ElementFlags.Variable) != 0 && index >= 0)
                {
                    Type? outOfStart = GetTupleElementTypeOutOfStartCount(
                        restType,
                        new Number(index),
                        undefinedLikeType: null);
                    if (outOfStart is not null)
                    {
                        return outOfStart;
                    }
                }
            }
        }

        return null;
    }

    /// <summary>Returns the parameter type at a position, substituting any for out-of-bounds positions.</summary>
    internal Type GetTypeAtPosition(Signature signature, int pos)
    {
        return TryGetTypeAtPosition(signature, pos) ??
            RequireInitializedType(AnyType, nameof(AnyType));
    }

    /// <summary>Returns the rest type at a position, converting any-array rest parameters to any.</summary>
    internal Type? GetRestOrAnyTypeAtPosition(Signature source, int pos)
    {
        Type? restType = GetRestTypeAtPosition(source, pos, false);
        if (restType is not null)
        {
            Type? elementType = GetElementTypeOfArrayType(restType);
            if (elementType is not null && (elementType.Flags() & TypeFlags.Any) != 0)
            {
                return RequireInitializedType(AnyType, nameof(AnyType));
            }
        }

        return restType;
    }

    /// <summary>Builds the tuple or array type representing a signature from a position onward.</summary>
    internal Type GetRestTypeAtPosition(Signature source, int pos, bool isReadonly)
    {
        int parameterCount = GetParameterCount(source);
        int minArgumentCount = GetMinArgumentCount(source);
        Type? restType = GetEffectiveRestType(source);
        if (restType is not null && pos >= parameterCount - 1)
        {
            if (pos == parameterCount - 1)
            {
                return restType;
            }

            return CreateArrayType(GetIndexedElementTypeForSignature(restType));
        }

        int length = parameterCount - pos;
        if (length <= 0)
        {
            return CreateEmptySignatureTuple();
        }

        var types = new Type[length];
        var infos = new TupleElementInfo[length];
        for (int index = 0; index < types.Length; index++)
        {
            ElementFlags flags;
            if (restType is null || index < types.Length - 1)
            {
                types[index] = GetTypeAtPosition(source, index + pos);
                flags = index + pos < minArgumentCount
                    ? ElementFlags.Required
                    : ElementFlags.Optional;
            }
            else
            {
                types[index] = restType;
                flags = ElementFlags.Variadic;
            }

            infos[index] = new TupleElementInfo(
                flags,
                GetNameableDeclarationAtPosition(source, index + pos));
        }

        return CreateTupleTypeEx(types, infos, isReadonly);
    }

    /// <summary>Returns the effective rest type when it is neither an array nor any.</summary>
    internal Type? GetNonArrayRestType(Signature signature)
    {
        Type? restType = GetEffectiveRestType(signature);
        if (restType is not null &&
            !IsArrayType(restType) &&
            (restType.Flags() & TypeFlags.Any) == 0)
        {
            return restType;
        }

        return null;
    }

    /// <summary>Returns the effective rest type after tuple slicing and any-array normalization.</summary>
    internal Type? GetEffectiveRestType(Signature signature)
    {
        if (SignatureHasRestParameter(signature))
        {
            Symbol[] parameters = signature.ParametersData!;
            Type restType = GetTypeOfSymbol(parameters[parameters.Length - 1]);
            if (!IsTupleType(restType))
            {
                if ((restType.Flags() & TypeFlags.Any) != 0)
                {
                    return RequireInitializedType(AnyArrayType, nameof(AnyArrayType));
                }

                return restType;
            }

            TupleType target = restType.TargetTupleType()!;
            if ((target.CombinedFlags & ElementFlags.Variadic) != 0)
            {
                throw new NotSupportedException(
                    "Variadic tuple rest parameters require generic tuple slicing outside the Checker/Signatures slice.");
            }

            if ((target.CombinedFlags & ElementFlags.Variable) != 0)
            {
                return SliceTupleType(restType, target.FixedLength(), 0);
            }
        }

        return null;
    }

    /// <summary>Slices a tuple reference by element range while preserving labels and flags.</summary>
    internal Type SliceTupleType(Type type, int index, int endSkipCount)
    {
        TupleType target = type.TargetTupleType()!;
        int endIndex = GetTypeReferenceArity(type) - Math.Max(endSkipCount, 0);
        if (index > target.FixedLength())
        {
            Type? restArrayType = GetRestArrayTypeOfTupleType(type);
            if (restArrayType is not null)
            {
                return restArrayType;
            }

            return CreateEmptySignatureTuple();
        }

        if (index >= endIndex)
        {
            return CreateEmptySignatureTuple();
        }

        Type[] typeArguments = GetTypeArguments(type) ?? [];
        TupleElementInfo[] elementInfos = target.ElementInfosData ?? [];
        return CreateTupleTypeEx(
            typeArguments[index..endIndex],
            elementInfos[index..endIndex],
            false);
    }

    /// <summary>Returns an array of the tuple's remaining rest element type when present.</summary>
    internal Type? GetRestArrayTypeOfTupleType(Type type)
    {
        Type? restType = GetRestTypeOfTupleType(type);
        return restType is not null ? CreateArrayType(restType) : null;
    }

    /// <summary>Creates a mutable global Array reference for the supplied element type.</summary>
    internal Type CreateArrayType(Type elementType) => CreateArrayTypeEx(elementType, false);

    /// <summary>Creates a global Array or ReadonlyArray reference for the supplied element type.</summary>
    internal Type CreateArrayTypeEx(Type elementType, bool isReadonly)
    {
        Type target = RequireInitializedType(
            isReadonly ? GlobalReadonlyArrayType : GlobalArrayType,
            isReadonly ? nameof(GlobalReadonlyArrayType) : nameof(GlobalArrayType));
        if (ReferenceEquals(target, EmptyGenericType))
        {
            return RequireInitializedType(EmptyObjectType, nameof(EmptyObjectType));
        }

        return CreateTypeReference(target, [elementType]);
    }

    /// <summary>Returns the explicit this type of a signature, or null when it has none.</summary>
    internal Type? GetThisTypeOfSignature(Signature signature)
    {
        return signature.ThisParameter() is { } thisParameter
            ? GetTypeOfSymbol(thisParameter)
            : null;
    }

    /// <summary>Returns whether the parameter at a position in a signature's target is generic.</summary>
    internal bool IsInstantiatedGenericParameter(Signature signature, int pos)
    {
        if (signature.Target() is null)
        {
            return false;
        }

        Type? type = TryGetTypeAtPosition(signature.Target()!, pos);
        return type is not null && IsGenericType(type);
    }

    /// <summary>Returns the single call signature of a property-free signature-only object type.</summary>
    internal Signature? GetSingleCallSignature(Type type)
    {
        if ((type.Flags() & TypeFlags.Object) == 0)
        {
            return null;
        }

        StructuredType resolved = ResolveStructuredTypeMembers(type);
        Signature[]? callSignatures = resolved.CallSignatures();
        Signature[]? constructSignatures = resolved.ConstructSignatures();
        if (!resolved.HasProperties() &&
            (resolved.GetIndexInfos()?.Length ?? 0) == 0 &&
            callSignatures is { Length: 1 } &&
            (constructSignatures?.Length ?? 0) == 0)
        {
            return callSignatures[0];
        }

        return null;
    }

    /// <summary>Resolves and caches a signature's type predicate, using the upstream sentinel encoding.</summary>
    internal TypePredicate? GetTypePredicateOfSignature(Signature signature)
    {
        if (signature.GetResolvedTypePredicate(this) is null)
        {
            if (signature.Target() is { } target)
            {
                TypePredicate? targetPredicate = GetTypePredicateOfSignature(target);
                if (targetPredicate is not null)
                {
                    signature.SetResolvedTypePredicate(
                        this,
                        InstantiateTypePredicate(targetPredicate, signature.Mapper));
                }
            }
            else if (signature.GetComposite() is { } composite)
            {
                signature.SetResolvedTypePredicate(
                    this,
                    GetUnionOrIntersectionTypePredicate(
                        composite.SignaturesData,
                        composite.IsUnionData));
            }
            else if (signature.DeclarationValue is { } declaration)
            {
                Node? typeNode = NodeAccessors.Type(declaration);
                if (typeNode is not null)
                {
                    if (AstTools.IsTypePredicateNode(typeNode))
                    {
                        signature.SetResolvedTypePredicate(
                            this,
                            CreateTypePredicateFromTypePredicateNode(typeNode, signature));
                    }
                }
                else if (AstTools.IsFunctionLikeDeclarationKind(declaration.Kind) &&
                         (signature.ResolvedReturnType is null ||
                          (signature.ResolvedReturnType.Flags() & TypeFlags.Boolean) != 0) &&
                         GetParameterCount(signature) > 0)
                {
                    throw new NotSupportedException(
                        "Inferring a type predicate from a function body is outside the Checker/Signatures slice.");
                }
            }

            if (signature.GetResolvedTypePredicate(this) is null)
            {
                signature.SetResolvedTypePredicate(this, NoTypePredicate);
            }
        }

        TypePredicate? predicate = signature.GetResolvedTypePredicate(this);
        if (predicate is not null && ReferenceEquals(predicate, NoTypePredicate))
        {
            return null;
        }

        return predicate;
    }

    /// <summary>Combines compatible constituent signatures into one this- or identifier-based predicate.</summary>
    internal TypePredicate? GetUnionOrIntersectionTypePredicate(
        Signature[]? signatures,
        bool isUnion)
    {
        if (signatures is null)
        {
            return null;
        }

        TypePredicate? last = null;
        var types = new List<Type>();
        for (int index = 0; index < signatures.Length; index++)
        {
            Signature signature = signatures[index];
            TypePredicate? predicate = GetTypePredicateOfSignature(signature);
            if (predicate is not null)
            {
                if (predicate.Kind() is not (TypePredicateKind.This or TypePredicateKind.Identifier) ||
                    (last is not null && !TypePredicateKindsMatch(last, predicate)))
                {
                    return null;
                }

                last = predicate;
                types.Add(predicate.TypeData!);
            }
            else
            {
                Type? returnType = isUnion ? GetReturnTypeOfSignature(signature) : null;
                if (!ReferenceEquals(returnType, FalseType) &&
                    !ReferenceEquals(returnType, RegularFalseType))
                {
                    return null;
                }
            }
        }

        if (last is null)
        {
            return null;
        }

        Type compositeType = isUnion
            ? GetUnionTypeEx(types.ToArray(), UnionReduction.Literal, null, null)
            : GetIntersectionType(types.ToArray());
        return TypePredicate.NewTypePredicate(
            last.Kind(),
            last.ParameterName(),
            last.ParameterIndex(),
            compositeType);
    }

    /// <summary>Creates a type predicate from a parsed TypePredicateNode and its parameter list.</summary>
    internal TypePredicate CreateTypePredicateFromTypePredicateNode(Node node, Signature signature)
    {
        TypePredicateNode predicateNode = NodeCasts.AsTypePredicateNode(node);
        Type? type = predicateNode.Type is not null
            ? GetTypeFromTypeNode(predicateNode.Type)
            : null;
        if (predicateNode.ParameterName is not null &&
            AstTools.IsThisTypeNode(predicateNode.ParameterName))
        {
            TypePredicateKind kind = predicateNode.AssertsModifier is not null
                ? TypePredicateKind.AssertsThis
                : TypePredicateKind.This;
            return TypePredicate.NewTypePredicate(kind, string.Empty, 0, type);
        }

        string name = NodeAccessors.Text(predicateNode.ParameterName!);
        int parameterIndex = -1;
        Symbol[]? parameters = signature.ParametersData;
        if (parameters is not null)
        {
            for (int index = 0; index < parameters.Length; index++)
            {
                if (parameters[index].Name() == name)
                {
                    parameterIndex = index;
                    break;
                }
            }
        }

        TypePredicateKind identifierKind = predicateNode.AssertsModifier is not null
            ? TypePredicateKind.AssertsIdentifier
            : TypePredicateKind.Identifier;
        return TypePredicate.NewTypePredicate(identifierKind, name, parameterIndex, type);
    }

    /// <summary>Instantiates a type predicate's type through a mapper, preserving identity when unchanged.</summary>
    internal TypePredicate InstantiateTypePredicate(TypePredicate predicate, TypeMapper? mapper)
    {
        Type? type = InstantiateType(predicate.TypeData, mapper);
        if (ReferenceEquals(type, predicate.TypeData))
        {
            return predicate;
        }

        return TypePredicate.NewTypePredicate(
            predicate.Kind(),
            predicate.ParameterName(),
            predicate.ParameterIndex(),
            type);
    }

    /// <summary>Formats a type predicate for diagnostics using the supported type-display path.</summary>
    internal string TypePredicateToString(TypePredicate predicate)
    {
        bool asserts = predicate.Kind() is TypePredicateKind.AssertsIdentifier or TypePredicateKind.AssertsThis;
        bool identifier = predicate.Kind() is TypePredicateKind.Identifier or TypePredicateKind.AssertsIdentifier;
        string result = asserts ? "asserts " : string.Empty;
        result += identifier ? predicate.ParameterName() : "this";
        if (predicate.TypeData is not null)
        {
            result += " is " + TypeToString(predicate.TypeData);
        }

        return result;
    }

    private Type GetNonNullableTypeForSignature(Type type)
    {
        if ((type.Flags() & TypeFlags.Object) != 0)
        {
            return type;
        }

        if ((type.Flags() & TypeFlags.Union) != 0)
        {
            Type[] types = type.Types() ?? [];
            for (int index = 0; index < types.Length; index++)
            {
                if ((types[index].Flags() & TypeFlags.Object) != 0)
                {
                    throw new NotSupportedException(
                        "Filtering nullable unions containing object types requires object type facts outside the Checker/Signatures slice.");
                }
            }
        }

        return GetNonNullableType(type);
    }

    private TypeFacts GetTypeFactsForSignatureParameter(Type type, TypeFacts mask)
    {
        if (mask != TypeFacts.IsUndefinedOrNull)
        {
            throw new ArgumentOutOfRangeException(nameof(mask));
        }

        // Upstream getTypeFactsWorker returns zero for object types before resolving members
        // when the caller only requests IsUndefinedOrNull.
        if ((type.Flags() & TypeFlags.Object) != 0)
        {
            return TypeFacts.None;
        }

        if ((type.Flags() & TypeFlags.Union) != 0)
        {
            Type[] types = type.Types() ?? [];
            bool containsObject = false;
            for (int index = 0; index < types.Length; index++)
            {
                containsObject |= (types[index].Flags() & TypeFlags.Object) != 0;
            }

            if (containsObject)
            {
                TypeFacts facts = TypeFacts.None;
                for (int index = 0; index < types.Length; index++)
                {
                    facts |= GetTypeFactsForSignatureParameter(types[index], mask);
                }

                return facts & mask;
            }
        }

        return GetTypeFacts(type, mask);
    }

    private Type GetIndexedElementTypeForSignature(Type type)
    {
        if (IsArrayType(type))
        {
            return GetElementTypeOfArrayType(type)!;
        }

        if ((type.Flags() & TypeFlags.Any) != 0)
        {
            return type;
        }

        if (IsTupleType(type))
        {
            Type? elementType = GetElementTypeOfSliceOfTupleType(
                type,
                0,
                0,
                false,
                false);
            if (elementType is not null)
            {
                return elementType;
            }
        }

        throw new NotSupportedException(
            "Indexed access for this rest parameter type is outside the Checker/Signatures slice.");
    }

    private static bool SameSignatureTypeReferences(Type[]? left, Type[]? right)
    {
        int leftLength = left?.Length ?? 0;
        int rightLength = right?.Length ?? 0;
        if (leftLength != rightLength)
        {
            return false;
        }

        for (int index = 0; index < leftLength; index++)
        {
            if (!ReferenceEquals(left![index], right![index]))
            {
                return false;
            }
        }

        return true;
    }

    private void EnsureSupportedRestTupleParameter(Signature signature)
    {
        if (!SignatureHasRestParameter(signature))
        {
            return;
        }

        Symbol[] parameters = signature.ParametersData!;
        Type restType = GetTypeOfSymbol(parameters[parameters.Length - 1]);
        if (restType.IsTupleType() &&
            (restType.TargetTupleType()!.CombinedFlags & ElementFlags.Variadic) != 0)
        {
            throw new NotSupportedException(
                "Variadic tuple rest parameters require generic tuple slicing outside the Checker/Signatures slice.");
        }
    }

    private Type CreateEmptySignatureTuple()
    {
        return RequireInitializedType(EmptyObjectType, nameof(EmptyObjectType));
    }

    private static bool TypePredicateKindsMatch(TypePredicate left, TypePredicate right)
    {
        return left.Kind() == right.Kind() && left.ParameterIndex() == right.ParameterIndex();
    }

    private static void ReportSignatureRelationError(
        ErrorReporter? errorReporter,
        Message message,
        params object?[] args)
    {
        if (errorReporter is null)
        {
            throw new InvalidOperationException(
                "An error reporter is required when signature relation errors are reported.");
        }

        errorReporter(message, args);
    }
}
