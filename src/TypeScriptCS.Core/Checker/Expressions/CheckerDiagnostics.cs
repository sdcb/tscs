// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: internal/checker/checker.go (truthiness, arithmetic operand,
// reference/assignment checks, and current-node state). Shared diagnostic storage,
// factories, and reporting live in Checker/Diagnostics.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: expression diagnostics report through the single shared
// Checker/Diagnostics state and Checker/TypeDisplay formatter.

using System;
using TypeScriptCS.Ast;
using TypeScriptCS.Diagnostics;
using AstHelpers = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Checker;

internal partial class Checker
{
    [Flags]
    private enum PredicateSemantics : uint
    {
        None = 0,
        Always = 1u << 0,
        Never = 1u << 1,
        Sometimes = Always | Never,
    }

    /// <summary>Node currently being checked, matching upstream checker state.</summary>
    internal Node? CurrentNode;

    /// <summary>Reports the upstream syntax-based truthiness errors and returns the operand type.</summary>
    internal Type CheckTruthinessOfType(Type type, Node node)
    {
        if ((type.Flags() & TypeFlags.Void) != 0)
        {
            _ = Error(node, DiagnosticMessages.AnExpressionOfTypeVoidCannotBeTestedForTruthiness);
            return type;
        }

        PredicateSemantics semantics = GetSyntacticTruthySemantics(node);
        if (semantics != PredicateSemantics.Sometimes)
        {
            _ = Error(
                node,
                semantics == PredicateSemantics.Always
                    ? DiagnosticMessages.ThisKindOfExpressionIsAlwaysTruthy
                    : DiagnosticMessages.ThisKindOfExpressionIsAlwaysFalsy);
        }

        return type;
    }

    private static PredicateSemantics GetSyntacticTruthySemantics(Node node)
    {
        node = AstHelpers.SkipOuterExpressions(node, OuterExpressionKinds.All);
        switch (node.Kind)
        {
            case Kind.NumericLiteral:
            {
                string text = NodeCasts.AsNumericLiteral(node).Text;
                return text is "0" or "1" ? PredicateSemantics.Sometimes : PredicateSemantics.Always;
            }
            case Kind.BigIntLiteral:
            case Kind.ArrayLiteralExpression:
            case Kind.ArrowFunction:
            case Kind.ClassExpression:
            case Kind.FunctionExpression:
            case Kind.JsxElement:
            case Kind.JsxSelfClosingElement:
            case Kind.ObjectLiteralExpression:
            case Kind.RegularExpressionLiteral:
                return PredicateSemantics.Always;
            case Kind.VoidExpression:
            case Kind.NullKeyword:
                return PredicateSemantics.Never;
            case Kind.NoSubstitutionTemplateLiteral:
            case Kind.StringLiteral:
                return LiteralText(node).Length != 0
                    ? PredicateSemantics.Always
                    : PredicateSemantics.Never;
            case Kind.ConditionalExpression:
            {
                ConditionalExpression conditional = NodeCasts.AsConditionalExpression(node);
                Node whenTrue = conditional.WhenTrue
                    ?? throw new InvalidOperationException("Conditional expression has no true branch.");
                Node whenFalse = conditional.WhenFalse
                    ?? throw new InvalidOperationException("Conditional expression has no false branch.");
                return GetSyntacticTruthySemantics(whenTrue) | GetSyntacticTruthySemantics(whenFalse);
            }
            default:
                // Identifier resolution for the upstream 'undefined' special case requires symbols.
                return PredicateSemantics.Sometimes;
        }
    }

    private static string LiteralText(Node node) => node switch
    {
        StringLiteral literal => literal.Text,
        NoSubstitutionTemplateLiteral literal => literal.Text,
        _ => throw new InvalidOperationException($"Node kind '{node.Kind}' has no literal text."),
    };

    /// <summary>Ports upstream <c>checkReferenceExpression</c> for supported expression nodes.</summary>
    internal bool CheckReferenceExpression(
        Node expression,
        Message invalidReferenceMessage,
        Message invalidOptionalChainMessage) =>
        CheckAssignmentReferenceExpression(
            expression,
            invalidReferenceMessage,
            invalidOptionalChainMessage);
}
