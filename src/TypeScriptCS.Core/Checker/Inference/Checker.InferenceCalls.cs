// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: internal/checker/checker.go (inferTypeArguments and the ordinary
// non-spread call-argument portion of generic call candidate resolution).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: connects inference to the existing Calls, Signatures,
// Types, Relations, and Expressions slices for ordinary generic calls. Contextual
// return inference, JSX/JSDoc, spread arguments, and generic overload selection fail explicitly.

using System;
using TypeScriptCS.Ast;
using AstTools = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    /// <summary>
    /// Ports upstream <c>inferTypeArguments</c> for ordinary calls without contextual
    /// return inference or non-array rest/spread arguments.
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

        if (node.Kind is not (Kind.Decorator or Kind.BinaryExpression) &&
            GetContextualType(node) is not null &&
            CouldContainTypeVariables(GetReturnTypeOfSignature(signature)))
        {
            throw new NotSupportedException(
                "Contextual return-type inference requires outer return mappers and binding-pattern handling outside Checker/Inference.");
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

            Type argumentType = IsInferenceContextTypeParameter(context, parameterType)
                ? CheckExpressionEx(argument, checkMode)
                : CheckExpressionWithContextualType(argument, parameterType, checkMode);
            InferTypes(
                context.Inferences,
                argumentType,
                parameterType,
                InferencePriority.None,
                contravariant: false);
        }

        return GetInferredTypes(context);
    }

    private static bool IsInferenceContextTypeParameter(InferenceContext context, Type type)
    {
        for (int index = 0; index < context.Inferences.Length; index++)
        {
            if (ReferenceEquals(context.Inferences[index].TypeParameter, type))
            {
                return true;
            }
        }

        return false;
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

        InferenceContext context = NewInferenceContext(typeParameters, signature, flags, compareTypes: null);
        Type[] typeArguments = InferTypeArguments(node, signature, args, checkMode, context);
        Signature instantiatedSignature = CreateSignatureInstantiation(signature, typeArguments);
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
