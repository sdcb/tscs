// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7,
// .reference/TypeScript/tsc/internal/transformers/estransforms/utilities.go and printer/factory.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated expression-only short-circuit, factory, and outer-wrapper helpers to C#.

using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Printer.Emit;
using AstTools = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Transformer.ES;

/// <summary>Provides shared expression construction helpers used by the ES downlevel transforms.</summary>
internal static class ESExpressionUtilities
{
    /// <summary>Creates the upstream non-null test used by nullish coalescing and optional chaining.</summary>
    internal static Node CreateNotNullCondition(EmitContext emitContext, Node left, Node right, bool invert)
    {
        Kind token = Kind.ExclamationEqualsEqualsToken;
        Kind op = Kind.AmpersandAmpersandToken;
        if (invert)
        {
            token = Kind.EqualsEqualsEqualsToken;
            op = Kind.BarBarToken;
        }

        NodeFactory factory = emitContext.Factory;
        return factory.NewBinaryExpression(
            null,
            factory.NewBinaryExpression(
                null,
                left,
                null,
                factory.NewToken(token),
                factory.NewKeywordExpression(Kind.NullKeyword)),
            null,
            factory.NewToken(op),
            factory.NewBinaryExpression(
                null,
                right,
                null,
                factory.NewToken(token),
                NewVoidZeroExpression(factory)));
    }

    /// <summary>Creates the upstream <c>void 0</c> expression using existing node factory primitives.</summary>
    internal static Node NewVoidZeroExpression(NodeFactory factory)
    {
        return factory.NewVoidExpression(factory.NewNumericLiteral("0", TokenFlags.None));
    }

    /// <summary>Creates a simple assignment expression using the existing binary-expression factory method.</summary>
    internal static Node NewAssignmentExpression(NodeFactory factory, Node left, Node right)
    {
        return factory.NewBinaryExpression(null, left, null, factory.NewToken(Kind.EqualsToken), right);
    }

    /// <summary>Creates a <c>true</c> keyword expression.</summary>
    internal static Node NewTrueExpression(NodeFactory factory)
    {
        return factory.NewKeywordExpression(Kind.TrueKeyword);
    }

    /// <summary>Creates a <c>this</c> keyword expression.</summary>
    internal static Node NewThisExpression(NodeFactory factory)
    {
        return factory.NewKeywordExpression(Kind.ThisKeyword);
    }

    /// <summary>Creates <c>target.call(thisArg, ...argumentsList)</c>, preserving optional-call flags.</summary>
    internal static Node NewFunctionCallCall(
        NodeFactory factory,
        Node target,
        Node? thisArg,
        Node[]? argumentsList)
    {
        if (thisArg is null)
        {
            throw new InvalidOperationException(
                "Attempted to construct function call call without this argument expression");
        }

        var args = new List<Node> { thisArg };
        if (argumentsList is not null)
        {
            args.AddRange(argumentsList);
        }

        return NewMethodCall(factory, target, factory.NewIdentifier("call"), args.ToArray());
    }

    /// <summary>Creates a method call while preserving whether the receiver is an optional call.</summary>
    private static Node NewMethodCall(NodeFactory factory, Node obj, Node methodName, Node[] argumentsList)
    {
        NodeFlags flags = AstTools.IsCallExpression(obj) && (obj.Flags & NodeFlags.OptionalChain) != 0
            ? NodeFlags.OptionalChain
            : NodeFlags.None;
        return factory.NewCallExpression(
            factory.NewPropertyAccessExpression(obj, null, methodName, NodeFlags.None),
            null,
            null,
            factory.NewNodeList(argumentsList),
            flags);
    }

    /// <summary>Restores non-ignorable outer expressions around a replacement inner expression.</summary>
    internal static Node RestoreOuterExpressions(
        EmitContext emitContext,
        Node? outerExpression,
        Node innerExpression,
        OuterExpressionKinds kinds)
    {
        if (outerExpression is not null &&
            AstTools.IsOuterExpression(outerExpression, kinds) &&
            !IsIgnorableParen(emitContext, outerExpression))
        {
            return UpdateOuterExpression(
                emitContext.Factory,
                outerExpression,
                RestoreOuterExpressions(
                    emitContext,
                    NodeAccessors.Expression(outerExpression),
                    innerExpression,
                    OuterExpressionKinds.All));
        }

        return innerExpression;
    }

    /// <summary>Determines whether a synthesized parenthesized wrapper can be discarded.</summary>
    private static bool IsIgnorableParen(EmitContext emitContext, Node node)
    {
        return AstTools.IsParenthesizedExpression(node) &&
            EmitUtilities.NodeIsSynthesized(node) &&
            EmitUtilities.RangeIsSynthesized(emitContext.SourceMapRange(node)) &&
            EmitUtilities.RangeIsSynthesized(emitContext.CommentRange(node));
    }

    /// <summary>Updates an outer expression node while preserving its concrete kind and metadata.</summary>
    private static Node UpdateOuterExpression(NodeFactory factory, Node outerExpression, Node expression)
    {
        switch (outerExpression.Kind)
        {
            case Kind.ParenthesizedExpression:
                return factory.UpdateParenthesizedExpression((ParenthesizedExpression)outerExpression, expression);
            case Kind.TypeAssertionExpression:
            {
                var assertion = (TypeAssertion)outerExpression;
                return factory.UpdateTypeAssertion(assertion, assertion.Type, expression);
            }
            case Kind.AsExpression:
            {
                var asExpression = (AsExpression)outerExpression;
                return factory.UpdateAsExpression(asExpression, expression, asExpression.Type);
            }
            case Kind.SatisfiesExpression:
            {
                var satisfies = (SatisfiesExpression)outerExpression;
                return factory.UpdateSatisfiesExpression(satisfies, expression, satisfies.Type);
            }
            case Kind.NonNullExpression:
                return factory.UpdateNonNullExpression(
                    (NonNullExpression)outerExpression,
                    expression,
                    outerExpression.Flags);
            case Kind.ExpressionWithTypeArguments:
            {
                var withTypeArguments = (ExpressionWithTypeArguments)outerExpression;
                return factory.UpdateExpressionWithTypeArguments(
                    withTypeArguments,
                    expression,
                    withTypeArguments.TypeArguments);
            }
            case Kind.PartiallyEmittedExpression:
                return factory.UpdatePartiallyEmittedExpression(
                    (PartiallyEmittedExpression)outerExpression,
                    expression);
            default:
                throw new InvalidOperationException(
                    "Unexpected outer expression kind: " + outerExpression.KindString());
        }
    }

    /// <summary>Creates the explicit error used where generated temporary names are required.</summary>
    internal static NotSupportedException CreateTempVariableGap(string transformName)
    {
        return new NotSupportedException(
            $"{transformName} temporary-variable rewriting requires printer NodeFactory.NewTempVariable "
            + "and EmitContext auto-generation metadata, which are not yet ported.");
    }
}
