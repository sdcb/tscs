// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7,
// .reference/TypeScript/tsc/internal/transformers/estransforms/nullishcoalescing.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated the nullish-coalescing downlevel visitor to C#.

using TypeScriptCS.Ast;
using TypeScriptCS.Transformer.Visitor;
using TransformerBase = TypeScriptCS.Transformer.Visitor.Transformer;

namespace TypeScriptCS.Transformer.ES;

/// <summary>Downlevels <c>??</c> expressions into null/undefined short-circuit conditionals.</summary>
internal sealed class NullishCoalescingTransformer : TransformerBase
{
    /// <summary>Initializes the nullish-coalescing transform from shared transformer options.</summary>
    internal NullishCoalescingTransformer(TransformOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        NewTransformer(Visit, options.Context);
    }

    /// <summary>Visits a node and transforms nullish coalescing binary expressions.</summary>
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

    /// <summary>Transforms one binary expression when its operator is <c>??</c>.</summary>
    private Node? VisitBinaryExpression(BinaryExpression node)
    {
        if (node.OperatorToken?.Kind != Kind.QuestionQuestionToken)
        {
            return Visitor!.VisitEachChild(node);
        }

        Node left = Visitor!.VisitNode(node.Left)!;
        Node right = left;
        if (!TransformerUtilities.IsSimpleCopiableExpression(left))
        {
            throw ESExpressionUtilities.CreateTempVariableGap("Nullish coalescing");
        }

        Node condition = ESExpressionUtilities.CreateNotNullCondition(EmitContext!, left, right, false);
        Node questionToken = Factory!.NewToken(Kind.QuestionToken);
        Node whenFalse = Visitor.VisitNode(node.Right)!;
        Node colonToken = Factory.NewToken(Kind.ColonToken);
        return Factory.NewConditionalExpression(condition, questionToken, right, colonToken, whenFalse);
    }
}
