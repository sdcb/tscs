// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7,
// .reference/TypeScript/tsc/internal/transformers/estransforms/logicalassignment.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated the logical-assignment downlevel visitor to C#.

using TypeScriptCS.Ast;
using TypeScriptCS.Transformer.Visitor;
using AstTools = TypeScriptCS.Ast.Ast;
using TransformerBase = TypeScriptCS.Transformer.Visitor.Transformer;

namespace TypeScriptCS.Transformer.ES;

/// <summary>Downlevels <c>||=</c>, <c>&amp;&amp;=</c>, and <c>??=</c> expressions.</summary>
internal sealed class LogicalAssignmentTransformer : TransformerBase
{
    /// <summary>Initializes the logical-assignment transform from shared transformer options.</summary>
    internal LogicalAssignmentTransformer(TransformOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        NewTransformer(Visit, options.Context);
    }

    /// <summary>Visits a node and transforms logical-assignment binary expressions.</summary>
    private Node? Visit(Node? input)
    {
        if (input is null)
        {
            return null;
        }

        // Upstream prunes subtrees with SubtreeFacts. Cached facts are not yet exposed by Core;
        // conservative traversal preserves identity when every child is unchanged.
        if (input.Kind == Kind.BinaryExpression)
        {
            return VisitBinaryExpression((BinaryExpression)input);
        }

        return Visitor!.VisitEachChild(input);
    }

    /// <summary>Transforms one logical-assignment expression into a short-circuit read and assignment.</summary>
    private Node? VisitBinaryExpression(BinaryExpression node)
    {
        Kind nonAssignmentOperator;
        switch (node.OperatorToken?.Kind)
        {
            case Kind.BarBarEqualsToken:
                nonAssignmentOperator = Kind.BarBarToken;
                break;
            case Kind.AmpersandAmpersandEqualsToken:
                nonAssignmentOperator = Kind.AmpersandAmpersandToken;
                break;
            case Kind.QuestionQuestionEqualsToken:
                nonAssignmentOperator = Kind.QuestionQuestionToken;
                break;
            default:
                return Visitor!.VisitEachChild(node);
        }

        Node left = AstTools.SkipOuterExpressions(
            Visitor!.VisitNode(node.Left)!,
            OuterExpressionKinds.Parentheses | OuterExpressionKinds.PartiallyEmittedExpressions);
        Node assignmentTarget = left;
        Node right = AstTools.SkipParentheses(Visitor.VisitNode(node.Right)!);

        if (AstTools.IsAccessExpression(left))
        {
            Node propertyAccessTarget = NodeAccessors.Expression(left)!;
            Node propertyAccessTargetAssignment = propertyAccessTarget;
            if (!TransformerUtilities.IsSimpleCopiableExpression(propertyAccessTarget))
            {
                throw ESExpressionUtilities.CreateTempVariableGap("Logical assignment");
            }

            if (AstTools.IsPropertyAccessExpression(left))
            {
                var propertyAccess = (PropertyAccessExpression)left;
                assignmentTarget = Factory!.NewPropertyAccessExpression(
                    propertyAccessTarget,
                    null,
                    propertyAccess.Name,
                    NodeFlags.None);
                left = Factory.NewPropertyAccessExpression(
                    propertyAccessTargetAssignment,
                    null,
                    propertyAccess.Name,
                    NodeFlags.None);
            }
            else
            {
                var elementAccess = (ElementAccessExpression)left;
                Node argumentExpression = elementAccess.ArgumentExpression!;
                if (!TransformerUtilities.IsSimpleCopiableExpression(argumentExpression))
                {
                    throw ESExpressionUtilities.CreateTempVariableGap("Logical assignment");
                }

                assignmentTarget = Factory!.NewElementAccessExpression(
                    propertyAccessTarget,
                    null,
                    argumentExpression,
                    NodeFlags.None);
                left = Factory.NewElementAccessExpression(
                    propertyAccessTargetAssignment,
                    null,
                    argumentExpression,
                    NodeFlags.None);
            }
        }

        return Factory!.NewBinaryExpression(
            null,
            left,
            null,
            Factory.NewToken(nonAssignmentOperator),
            Factory.NewParenthesizedExpression(
                ESExpressionUtilities.NewAssignmentExpression(Factory, assignmentTarget, right)));
    }
}
