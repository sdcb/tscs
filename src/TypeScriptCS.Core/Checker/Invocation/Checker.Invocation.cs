// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go
// (checkCallExpression, getResolvedSignature, resolveSignature, the ordinary-call
// diagnostic branch of resolveCall, resolveUntypedCall, and resolveErrorCall).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: connects parsed CallExpression nodes to the shared
// symbol, signature, call-candidate, relation, and diagnostics slices, preserving
// signature-link caching, fallback selection, any/error call resolution,
// return-type identity, and UTF-8 diagnostic ranges. Generic inference, spread
// arguments, optional calls, and complete non-callable-target diagnostics remain
// explicit boundaries.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;
using AstTools = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    private Signature? _resolvingSignature;
    private Signature? _anyCallSignature;

    /// <summary>Ports upstream <c>checkCallExpression</c> for ordinary calls.</summary>
    internal Type CheckCallExpression(Node node, CheckMode checkMode)
    {
        ArgumentNullException.ThrowIfNull(node);
        CallExpression call = RequireInvocationCallExpression(node);
        Signature signature = GetResolvedSignature(node, null, checkMode);
        if (ReferenceEquals(signature, GetResolvingSignature()))
        {
            return RequireInitializedType(SilentNeverType, nameof(SilentNeverType));
        }

        CheckDeprecatedSignatureForInvocation(signature);
        Type returnType = GetReturnTypeOfSignature(signature);
        if ((returnType.Flags() & TypeFlags.ESSymbolLike) != 0 && IsSymbolOrSymbolForCallForInvocation(node))
        {
            throw new NotSupportedException(
                "Global Symbol call unique-symbol freshness requires global Symbol-constructor resolution outside Checker/Invocation.");
        }

        if (call.QuestionDotToken is null &&
            call.Parent is { Kind: Kind.ExpressionStatement } &&
            (returnType.Flags() & TypeFlags.Void) != 0 &&
            GetTypePredicateOfSignature(signature) is not null)
        {
            throw new NotSupportedException(
                "Assertion-signature expression-statement diagnostics are outside Checker/Invocation.");
        }

        return returnType;
    }

    /// <summary>
    /// Ports upstream <c>getResolvedSignature</c>. Resolution is cached in the
    /// shared signature links; a request with a candidate output list reruns
    /// resolution so the caller receives the reordered candidates.
    /// </summary>
    internal Signature GetResolvedSignature(
        Node node,
        List<Signature>? candidatesOutArray,
        CheckMode checkMode)
    {
        _ = RequireInvocationCallExpression(node);
        EnsureNoTypePredicateSentinel();
        SignatureLinks links = SignatureLinks.Get(node);
        Signature resolvingSignature = GetResolvingSignature();
        Signature? cached = links.ResolvedSignature;
        if (cached is not null &&
            !ReferenceEquals(cached, resolvingSignature) &&
            candidatesOutArray is null)
        {
            return cached;
        }

        int saveResolutionStart = _resolutionStart;
        if (cached is null)
        {
            _resolutionStart = _typeResolutions?.Count ?? 0;
        }

        links.ResolvedSignature = resolvingSignature;
        var resolvedCandidates = candidatesOutArray ?? new List<Signature>();
        Signature result = ResolveOrdinaryCallExpression(
            node,
            resolvedCandidates,
            checkMode,
            out Signature[] callSignatures);
        _resolutionStart = saveResolutionStart;

        InvocationCallFailureState? failure = null;
        if (!ReferenceEquals(result, resolvingSignature) && candidatesOutArray is null)
        {
            failure = GetInvocationCallFailureState(node, resolvedCandidates, checkMode);
            if (failure is not null && resolvedCandidates.Count > 1)
            {
                result = GetCandidateForOverloadFailure(
                    node,
                    resolvedCandidates.ToArray(),
                    failure.Args,
                    hasCandidatesOutArray: false,
                    checkMode);
            }
        }

        if (!ReferenceEquals(result, resolvingSignature))
        {
            if (!ReferenceEquals(links.ResolvedSignature, resolvingSignature))
            {
                result = links.ResolvedSignature!;
            }

            links.ResolvedSignature = result;
            if (failure is not null)
            {
                ReportCallResolutionFailure(
                    node,
                    callSignatures,
                    failure);
            }
        }

        return result;
    }

    /// <summary>
    /// Resolves an ordinary call from its expression type into the shared call
    /// candidate and overload-resolution implementation.
    /// </summary>
    private Signature ResolveOrdinaryCallExpression(
        Node node,
        List<Signature> candidatesOutArray,
        CheckMode checkMode,
        out Signature[] callSignatures)
    {
        CallExpression call = RequireInvocationCallExpression(node);
        Node callee = call.Expression
            ?? throw new InvalidOperationException("Call expression has no callee.");
        Type functionType = CheckExpression(callee);
        callSignatures = (functionType.Flags() & TypeFlags.Object) != 0
            ? GetSignaturesOfType(functionType, SignatureKind.Call) ?? []
            : [];
        return ResolveCallExpressionFromFunctionType(
            node,
            functionType,
            candidatesOutArray,
            checkMode);
    }

    private Signature GetResolvingSignature()
    {
        return _resolvingSignature ??= NewSignature(
            SignatureFlags.None,
            null,
            null,
            null,
            null,
            RequireInitializedType(AnyType, nameof(AnyType)),
            null,
            0);
    }

    /// <summary>
    /// Ports upstream <c>resolveUntypedCall</c> for ordinary calls. Type arguments
    /// are checked first, followed by every argument in source order, and the
    /// cached checker-wide any signature is returned.
    /// </summary>
    internal Signature ResolveUntypedCall(Node node)
    {
        CallExpression call = RequireInvocationCallExpression(node);
        Node[]? typeArguments = NodeAccessors.TypeArguments(call);
        if (typeArguments is not null)
        {
            CheckSourceElements(typeArguments);
        }

        Node[] arguments = NodeAccessors.Arguments(call) ?? [];
        for (int index = 0; index < arguments.Length; index++)
        {
            _ = CheckExpression(arguments[index]);
        }

        return GetAnyCallSignature();
    }

    /// <summary>Ports upstream <c>resolveErrorCall</c> and returns the cached unknown signature.</summary>
    internal Signature ResolveErrorCall(Node node)
    {
        _ = ResolveUntypedCall(node);
        return GetUnknownCallSignature();
    }

    private Signature GetAnyCallSignature()
    {
        return _anyCallSignature ??= NewSignature(
            SignatureFlags.None,
            null,
            null,
            null,
            null,
            RequireInitializedType(AnyType, nameof(AnyType)),
            null,
            0);
    }

    /// <summary>
    /// Initializes the shared no-predicate sentinel used by signature flags when a
    /// caller has not already supplied one, matching upstream checker initialization.
    /// </summary>
    private void EnsureNoTypePredicateSentinel()
    {
        NoTypePredicate ??= TypePredicate.NewTypePredicate(
            TypePredicateKind.Identifier,
            "<<unresolved>>",
            0,
            RequireInitializedType(AnyType, nameof(AnyType)));
    }

    private static CallExpression RequireInvocationCallExpression(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (node.Kind != Kind.CallExpression)
        {
            throw new NotSupportedException(
                $"Call-like node kind '{node.KindString()}' is outside the Checker/Invocation ordinary-call slice.");
        }

        CallExpression call = NodeCasts.AsCallExpression(node);
        if (call.Expression is null)
        {
            throw new InvalidOperationException("Call expression has no callee.");
        }

        return call;
    }

    private static void CheckDeprecatedSignatureForInvocation(Signature signature)
    {
        if ((signature.FlagsValue & SignatureFlags.IsSignatureCandidateForOverloadFailure) != 0)
        {
            return;
        }

        if (signature.DeclarationValue is { } declaration &&
            (declaration.Flags & (NodeFlags.HasJSDoc | NodeFlags.PossiblyContainsDeprecatedTag)) != 0)
        {
            throw new NotSupportedException(
                "Deprecated-call suggestions are outside Checker/Invocation.");
        }
    }

    private static bool IsSymbolOrSymbolForCallForInvocation(Node node)
    {
        if (node is not CallExpression call || call.Expression is null)
        {
            return false;
        }

        Node left = call.Expression;
        if (left.Kind == Kind.PropertyAccessExpression &&
            NodeAccessors.Name(left) is { } propertyName &&
            NodeAccessors.Text(propertyName) == "for")
        {
            left = NodeAccessors.Expression(left)!;
        }

        return left.Kind == Kind.Identifier && NodeAccessors.Text(left) == "Symbol";
    }
}
