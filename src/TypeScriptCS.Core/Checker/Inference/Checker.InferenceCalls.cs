// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: internal/checker/checker.go (inferTypeArguments and the ordinary
// non-spread call-argument portion of generic call candidate resolution).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: connects inference to the existing Calls, Signatures,
// Types, Relations, and Expressions slices for ordinary generic calls. Simple
// contextual return inference is linked; binding-pattern contexts, JSX/JSDoc,
// spread arguments, and generic overload selection fail explicitly.

using System;
using TypeScriptCS.Ast;
using AstTools = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    /// <summary>
    /// Ports upstream <c>inferTypeArguments</c> for ordinary calls including
    /// contextual return inference. Non-array rest/spread and JSX arguments fail explicitly.
    /// </summary>
    internal Type[] InferTypeArguments(
        Node node,
        Signature signature,
        Node[] args,
        CheckMode checkMode,
        InferenceContext context)
    {
        _ = RequireOrdinaryCallNode(node);
        ArgumentNullException.ThrowIfNull(signature);
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(context);
        if (NodeAccessors.TypeArguments(node) is { Length: > 0 })
        {
            throw new NotSupportedException(
                "Explicit type-argument node resolution belongs to call instantiation and is outside Checker/Inference.");
        }

        if (node.Kind is not (Kind.Decorator or Kind.BinaryExpression))
        {
            InferFromContextualReturnType(node, signature, context);
        }

        Type? restType = GetNonArrayRestType(signature);
        if (restType is not null)
        {
            throw new NotSupportedException(
                "Non-array rest and tuple rest arguments require getSpreadArgumentType and iterable/tuple synthesis outside Checker/Inference.");
        }

        int argumentCount = args.Length;
        Type? thisType = GetThisTypeOfSignature(signature);
        if (thisType is not null && CouldContainTypeVariables(thisType))
        {
            Node? thisArgumentNode = GetThisArgumentOfCall(node);
            InferTypes(
                context.Inferences,
                GetThisArgumentType(thisArgumentNode),
                thisType,
                InferencePriority.None,
                contravariant: false);
        }

        for (int index = 0; index < argumentCount; index++)
        {
            Node argument = args[index];
            if (AstTools.IsOmittedExpression(argument))
            {
                continue;
            }

            Type parameterType = GetTypeAtPosition(signature, index);
            if (!CouldContainTypeVariables(parameterType))
            {
                continue;
            }

            Type argumentType = CheckExpressionWithContextualTypeForInference(
                argument,
                parameterType,
                context,
                checkMode);
            InferTypes(
                context.Inferences,
                argumentType,
                parameterType,
                InferencePriority.None,
                contravariant: false);
        }

        return GetInferredTypes(context);
    }

    private void InferFromContextualReturnType(
        Node node,
        Signature signature,
        InferenceContext context)
    {
        Type[]? signatureTypeParameters = signature.TypeParameters();
        bool skipBindingPatterns = true;
        if (signatureTypeParameters is not null)
        {
            for (int index = 0; index < signatureTypeParameters.Length; index++)
            {
                if (GetDefaultFromTypeParameterForInference(signatureTypeParameters[index]) is null)
                {
                    skipBindingPatterns = false;
                    break;
                }
            }
        }

        Type? contextualType = GetContextualType(node);
        if (contextualType is null)
        {
            return;
        }

        Type inferenceTargetType = GetReturnTypeOfSignature(signature);
        if (!CouldContainTypeVariables(inferenceTargetType))
        {
            return;
        }

        if (!skipBindingPatterns && HasBindingPatternParentForInference(node))
        {
            throw new NotSupportedException(
                "Contextual return inference from binding patterns requires ContextFlags.SkipBindingPatterns separation outside Checker/Inference.");
        }

        InferenceContext? outerContext = GetInferenceContext(node);
        InferenceContext? outerSnapshot = CloneInferenceContext(outerContext, InferenceFlags.NoDefault);
        TypeMapper? outerMapper = GetMapperFromContext(outerSnapshot);
        Type instantiatedType = outerMapper is null
            ? contextualType
            : InstantiateType(contextualType, outerMapper) ?? contextualType;
        Signature? contextualSignature = GetSingleCallSignature(instantiatedType);
        Type inferenceSourceType;
        if (contextualSignature is { } genericContextualSignature &&
            genericContextualSignature.TypeParameters() is { Length: > 0 } contextualTypeParameters)
        {
            Signature contextualInstantiation = GetSignatureInstantiationWithoutFillingInTypeArguments(
                genericContextualSignature,
                contextualTypeParameters);
            inferenceSourceType = GetOrCreateTypeFromSignature(contextualInstantiation);
        }
        else
        {
            inferenceSourceType = instantiatedType;
        }

        InferTypes(
            context.Inferences,
            inferenceSourceType,
            inferenceTargetType,
            InferencePriority.ReturnType,
            contravariant: false);

        InferenceContext returnContext = NewInferenceContext(
            signatureTypeParameters ?? [],
            signature,
            context.Flags,
            compareTypes: null);
        TypeMapper? outerReturnMapper = outerContext is null
            ? null
            : CreateOuterReturnMapper(outerContext);
        Type returnSourceType = outerReturnMapper is null
            ? contextualType
            : InstantiateType(contextualType, outerReturnMapper) ?? contextualType;
        InferTypes(
            returnContext.Inferences,
            returnSourceType,
            inferenceTargetType,
            InferencePriority.ReturnType,
            contravariant: false);
        bool hasCandidates = false;
        for (int index = 0; index < returnContext.Inferences.Length; index++)
        {
            if (HasInferenceCandidates(returnContext.Inferences[index]))
            {
                hasCandidates = true;
                break;
            }
        }

        context.ReturnMapper = hasCandidates
            ? GetMapperFromContext(CloneInferredPartOfContext(returnContext))
            : null;
    }

    private static bool HasBindingPatternParentForInference(Node node)
    {
        for (Node? current = node.Parent; current is not null; current = current.Parent)
        {
            if (current.Kind is Kind.BindingElement or Kind.ObjectBindingPattern or Kind.ArrayBindingPattern)
            {
                return true;
            }

            if (current.Kind is Kind.VariableStatement or Kind.Block or Kind.SourceFile)
            {
                break;
            }
        }

        return false;
    }

    private Type CheckExpressionWithContextualTypeForInference(
        Node node,
        Type contextualType,
        InferenceContext context,
        CheckMode checkMode)
    {
        PushContextualType(node, contextualType, isCache: false);
        PushInferenceContext(node, context);
        try
        {
            Type type = CheckExpressionEx(
                node,
                checkMode | CheckMode.Contextual | CheckMode.Inferential);
            context.IntraExpressionInferenceSites = null;
            if (MayBeLiteralType(type) &&
                IsLiteralOfContextualTypeForInference(type, contextualType))
            {
                type = GetRegularTypeOfLiteralTypeForContext(type);
            }

            return type;
        }
        finally
        {
            PopInferenceContext();
            PopContextualType();
        }
    }

    private bool IsLiteralOfContextualTypeForInference(Type candidateType, Type? contextualType)
    {
        if (contextualType is null)
        {
            return false;
        }

        if ((contextualType.Flags() & TypeFlags.UnionOrIntersection) != 0)
        {
            Type[] types = contextualType.Types() ?? [];
            for (int index = 0; index < types.Length; index++)
            {
                if (IsLiteralOfContextualTypeForInference(candidateType, types[index]))
                {
                    return true;
                }
            }

            return false;
        }

        if ((contextualType.Flags() & TypeFlags.InstantiableNonPrimitive) != 0)
        {
            Type constraint = GetBaseConstraintOfTypeForInference(contextualType) ??
                RequireInitializedType(UnknownType, nameof(UnknownType));
            return (MaybeTypeOfKind(constraint, TypeFlags.String) &&
                    MaybeTypeOfKind(candidateType, TypeFlags.StringLiteral)) ||
                   (MaybeTypeOfKind(constraint, TypeFlags.Number) &&
                    MaybeTypeOfKind(candidateType, TypeFlags.NumberLiteral)) ||
                   (MaybeTypeOfKind(constraint, TypeFlags.BigInt) &&
                    MaybeTypeOfKind(candidateType, TypeFlags.BigIntLiteral)) ||
                   (MaybeTypeOfKind(constraint, TypeFlags.ESSymbol) &&
                    MaybeTypeOfKind(candidateType, TypeFlags.UniqueESSymbol)) ||
                   IsLiteralOfContextualTypeForInference(candidateType, constraint);
        }

        TypeFlags flags = contextualType.Flags();
        return ((flags & (TypeFlags.StringLiteral |
                          TypeFlags.Index |
                          TypeFlags.TemplateLiteral |
                          TypeFlags.StringMapping)) != 0 &&
                MaybeTypeOfKind(candidateType, TypeFlags.StringLiteral)) ||
               ((flags & TypeFlags.NumberLiteral) != 0 &&
                MaybeTypeOfKind(candidateType, TypeFlags.NumberLiteral)) ||
               ((flags & TypeFlags.BigIntLiteral) != 0 &&
                MaybeTypeOfKind(candidateType, TypeFlags.BigIntLiteral)) ||
               ((flags & TypeFlags.BooleanLiteral) != 0 &&
                MaybeTypeOfKind(candidateType, TypeFlags.BooleanLiteral)) ||
               ((flags & TypeFlags.UniqueESSymbol) != 0 &&
                MaybeTypeOfKind(candidateType, TypeFlags.UniqueESSymbol));
    }

    /// <summary>
    /// Infers one ordinary generic call candidate, instantiates its real signature,
    /// and checks applicability through the existing Calls and Signatures slices.
    /// </summary>
    internal bool TryInferGenericCallCandidate(
        Node node,
        Signature signature,
        Node[] args,
        Relation relation,
        CheckMode checkMode,
        out InferredGenericCall? result,
        InferenceFlags flags = InferenceFlags.None)
    {
        _ = RequireOrdinaryCallNode(node);
        ArgumentNullException.ThrowIfNull(signature);
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(relation);
        Type[] typeParameters = signature.TypeParameters() ?? [];
        if (typeParameters.Length == 0)
        {
            throw new ArgumentException("Generic call inference requires at least one signature type parameter.", nameof(signature));
        }

        if (!HasCorrectArity(node, args, signature, signatureHelpTrailingComma: false))
        {
            result = null;
            return false;
        }

        InferenceFlags inferenceFlags = flags |
            (AstTools.IsInJSFile(node) ? InferenceFlags.AnyDefault : InferenceFlags.None);
        InferenceContext context = NewInferenceContext(typeParameters, signature, inferenceFlags, compareTypes: null);
        Type[] typeArguments = InferTypeArguments(
            node,
            signature,
            args,
            checkMode | CheckMode.SkipGenericFunctions,
            context);
        Signature instantiatedSignature = GetSignatureInstantiation(
            signature,
            typeArguments,
            signature.DeclarationValue is { } declaration && AstTools.IsInJSFile(declaration),
            context.InferredTypeParameters);
        bool applicable = IsSignatureApplicable(
            node,
            args,
            instantiatedSignature,
            relation,
            checkMode,
            reportErrors: false,
            diagnosticOutput: null);
        result = new InferredGenericCall(
            context,
            typeArguments,
            instantiatedSignature,
            applicable);
        return applicable;
    }
}
