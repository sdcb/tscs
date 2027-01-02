// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go
// (isSignatureApplicable, maybeAddMissingAwaitInfo, getThisArgumentOfCall,
// getThisArgumentType, and getEffectiveCheckNode).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ports argument applicability over the real Signature,
// Relations, and Expressions slices while sharing parameter-position and rest helpers
// with the Signatures slice. Spread, Promise awaited-type hints, and JSX applicability
// fail explicitly.

using System;
using System.Collections.Generic;
using TypeScriptCS.Ast;
using TypeScriptCS.Diagnostics;
using AstTools = TypeScriptCS.Ast.Ast;
using Diagnostic = TypeScriptCS.Ast.Diagnostic;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    /// <summary>
    /// Ports upstream <c>isSignatureApplicable</c> for ordinary calls: checks the explicit
    /// <c>this</c> type, then evaluates each argument with its parameter contextual type and
    /// tests it with the supplied relation.
    /// </summary>
    internal bool IsSignatureApplicable(
        Node node,
        Node[] args,
        Signature signature,
        Relation relation,
        CheckMode checkMode,
        bool reportErrors,
        List<Diagnostic>? diagnosticOutput)
    {
        _ = RequireOrdinaryCallNode(node);
        Type? thisType = GetThisTypeOfSignature(signature);
        if (thisType is not null &&
            !ReferenceEquals(thisType, RequireInitializedType(VoidType, nameof(VoidType))))
        {
            Node? thisArgumentNode = GetThisArgumentOfCall(node);
            Type thisArgumentType = GetThisArgumentType(thisArgumentNode);
            Node? thisErrorNode = reportErrors ? thisArgumentNode ?? node : null;
            Message thisHeadMessage =
                DiagnosticMessages.TheThisContextOfType0IsNotAssignableToMethodSThisOfType1;
            if (!CheckTypeRelatedToEx(
                    thisArgumentType,
                    thisType,
                    relation,
                    thisErrorNode,
                    thisHeadMessage,
                    diagnosticOutput))
            {
                return false;
            }
        }

        Message argumentHeadMessage =
            DiagnosticMessages.ArgumentOfType0IsNotAssignableToParameterOfType1;
        Type? restType = GetNonArrayRestType(signature);
        int argCount = restType is not null
            ? Math.Min(GetParameterCount(signature) - 1, args.Length)
            : args.Length;
        for (int index = 0; index < argCount; index++)
        {
            Node arg = args[index];
            if (AstTools.IsOmittedExpression(arg))
            {
                continue;
            }

            Type paramType = GetTypeAtPosition(signature, index);
            Type argType = CheckExpressionWithContextualType(arg, paramType, checkMode);
            Type checkArgType = (checkMode & CheckMode.SkipContextSensitive) != 0
                ? GetRegularTypeOfObjectLiteral(argType)
                : argType;
            Node effectiveCheckArgumentNode = GetEffectiveCheckNode(arg);
            Node? errorNode = reportErrors ? effectiveCheckArgumentNode : null;
            if (!CheckTypeRelatedToAndOptionallyElaborate(
                    checkArgType,
                    paramType,
                    relation,
                    errorNode,
                    effectiveCheckArgumentNode,
                    argumentHeadMessage,
                    diagnosticOutput))
            {
                MaybeAddMissingAwaitInfo(
                    errorNode,
                    checkArgType,
                    paramType,
                    relation,
                    reportErrors,
                    diagnosticOutput);
                return false;
            }
        }

        if (restType is not null)
        {
            throw new NotSupportedException(
                "Non-array rest parameter applicability requires getSpreadArgumentType, iterable typing, and tuple synthesis outside Checker/Calls.");
        }

        return true;
    }

    /// <summary>Returns the receiver expression node for method-style ordinary calls, or null for direct calls.</summary>
    internal Node? GetThisArgumentOfCall(Node node)
    {
        Node? expression = null;
        switch (node.Kind)
        {
            case Kind.BinaryExpression:
                return NodeCasts.AsBinaryExpression(node).Right;
            case Kind.CallExpression:
                expression = NodeCasts.AsCallExpression(node).Expression;
                break;
            case Kind.TaggedTemplateExpression:
                expression = NodeCasts.AsTaggedTemplateExpression(node).Tag;
                break;
            case Kind.Decorator when !LegacyDecorators:
                expression = NodeCasts.AsDecorator(node).Expression;
                break;
        }

        if (expression is not null)
        {
            Node callee = AstTools.SkipOuterExpressions(expression, OuterExpressionKinds.All);
            if (AstTools.IsAccessExpression(callee))
            {
                return NodeAccessors.Expression(callee);
            }
        }

        return null;
    }

    /// <summary>Checks and returns the receiver type for a call, using void when no receiver exists.</summary>
    internal Type GetThisArgumentType(Node? node)
    {
        if (node is null)
        {
            return RequireInitializedType(VoidType, nameof(VoidType));
        }

        if (node.Parent is { } parent && AstTools.IsOptionalChain(parent))
        {
            throw new NotSupportedException(
                "Optional-chain receiver types require optional-type removal outside Checker/Calls.");
        }

        return CheckExpression(node);
    }

    /// <summary>Skips parentheses and satisfies wrappers for argument checking, excluding JSDoc assertions in JS files.</summary>
    internal static Node GetEffectiveCheckNode(Node argument)
    {
        OuterExpressionKinds flags = AstTools.IsInJSFile(argument)
            ? OuterExpressionKinds.Parentheses |
              OuterExpressionKinds.Satisfies |
              OuterExpressionKinds.ExcludeJSDocTypeAssertion
            : OuterExpressionKinds.Parentheses | OuterExpressionKinds.Satisfies;
        return AstTools.SkipOuterExpressions(argument, flags);
    }

    /// <summary>
    /// Ports upstream <c>maybeAddMissingAwaitInfo</c> for the supported type domain. Promise and
    /// awaited types are outside the current Checker/Types slice, so no related information can
    /// be produced for supported signatures.
    /// </summary>
    private static void MaybeAddMissingAwaitInfo(
        Node? errorNode,
        Type source,
        Type target,
        Relation relation,
        bool reportErrors,
        List<Diagnostic>? diagnosticOutput)
    {
        _ = errorNode;
        _ = source;
        _ = target;
        _ = relation;
        if (!reportErrors || diagnosticOutput is not { Count: > 0 })
        {
            return;
        }
    }
}
