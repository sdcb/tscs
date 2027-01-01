// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7,
// .reference/TypeScript/tsc/internal/transformers/estransforms/optionalchain.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated the optional-chain downlevel visitor to C#.

using TypeScriptCS.Ast;
using TypeScriptCS.Transformer.Visitor;
using AstTools = TypeScriptCS.Ast.Ast;
using TransformerBase = TypeScriptCS.Transformer.Visitor.Transformer;

namespace TypeScriptCS.Transformer.ES;

/// <summary>Downlevels optional property, element, call, and delete chains into short-circuit conditionals.</summary>
internal sealed class OptionalChainTransformer : TransformerBase
{
    /// <summary>Initializes the optional-chain transform from shared transformer options.</summary>
    internal OptionalChainTransformer(TransformOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        NewTransformer(Visit, options.Context);
    }

    /// <summary>Visits a node and transforms optional chains at their outermost expressions.</summary>
    private Node? Visit(Node? input)
    {
        if (input is null)
        {
            return null;
        }

        // Upstream prunes subtrees with SubtreeFacts. Cached facts are not yet exposed by Core;
        // conservative traversal relies on factory update identity when no node changes.
        switch (input.Kind)
        {
            case Kind.CallExpression:
                return VisitCallExpression((CallExpression)input, false);
            case Kind.PropertyAccessExpression:
            case Kind.ElementAccessExpression:
                if ((input.Flags & NodeFlags.OptionalChain) != 0)
                {
                    return VisitOptionalExpression(input, false, false);
                }

                return Visitor!.VisitEachChild(input);
            case Kind.DeleteExpression:
                return VisitDeleteExpression((DeleteExpression)input);
            default:
                return Visitor!.VisitEachChild(input);
        }
    }

    /// <summary>Visits a call expression and handles optional calls and parenthesized optional callees.</summary>
    private Node? VisitCallExpression(CallExpression node, bool captureThisArg)
    {
        if ((node.Flags & NodeFlags.OptionalChain) != 0)
        {
            return VisitOptionalExpression(node, captureThisArg, false);
        }

        if (AstTools.IsParenthesizedExpression(node.Expression!))
        {
            Node unwrapped = AstTools.SkipParentheses(node.Expression!);
            if ((unwrapped.Flags & NodeFlags.OptionalChain) != 0)
            {
                Node expression = VisitParenthesizedExpression(
                    (ParenthesizedExpression)node.Expression!,
                    true,
                    false);
                NodeList? args = Visitor!.VisitNodes(node.Arguments);
                if (AstTools.IsSyntheticReferenceExpression(expression))
                {
                    var synthetic = (SyntheticReferenceExpression)expression;
                    Node res = ESExpressionUtilities.NewFunctionCallCall(
                        Factory!,
                        synthetic.Expression!,
                        synthetic.ThisArg,
                        args?.Nodes);
                    res.Loc = node.Loc;
                    EmitContext!.SetOriginal(res, node);
                    return res;
                }

                return Factory!.UpdateCallExpression(
                    node,
                    expression,
                    null,
                    null,
                    args,
                    node.Flags);
            }
        }

        return Visitor!.VisitEachChild(node);
    }

    /// <summary>Visits a parenthesized expression while propagating captured call receivers.</summary>
    private Node VisitParenthesizedExpression(
        ParenthesizedExpression node,
        bool captureThisArg,
        bool isDelete)
    {
        Node expr = VisitNonOptionalExpression(node.Expression!, captureThisArg, isDelete);
        if (AstTools.IsSyntheticReferenceExpression(expr))
        {
            var synthetic = (SyntheticReferenceExpression)expr;
            Node res = Factory!.NewSyntheticReferenceExpression(
                Factory.UpdateParenthesizedExpression(node, synthetic.Expression),
                synthetic.ThisArg);
            EmitContext!.SetOriginal(res, node);
            return res;
        }

        return Factory!.UpdateParenthesizedExpression(node, expr);
    }

    /// <summary>Visits a non-optional property or element access while optionally capturing its receiver.</summary>
    private Node VisitPropertyOrElementAccessExpression(Node node, bool captureThisArg, bool isDelete)
    {
        if ((node.Flags & NodeFlags.OptionalChain) != 0)
        {
            return VisitOptionalExpression(node, captureThisArg, isDelete);
        }

        Node expression = Visitor!.VisitNode(NodeAccessors.Expression(node))!;
        if (AstTools.IsSyntheticReferenceExpression(expression))
        {
            throw new InvalidOperationException(
                "Debug failure. Expected non-synthetic reference expression.");
        }

        Node? thisArg = null;
        if (captureThisArg)
        {
            if (!TransformerUtilities.IsSimpleCopiableExpression(expression))
            {
                throw ESExpressionUtilities.CreateTempVariableGap("Optional chaining receiver capture");
            }

            thisArg = expression;
        }

        if (node.Kind == Kind.PropertyAccessExpression)
        {
            var propertyAccess = (PropertyAccessExpression)node;
            expression = Factory!.UpdatePropertyAccessExpression(
                propertyAccess,
                expression,
                null,
                Visitor.VisitNode(propertyAccess.Name),
                propertyAccess.Flags);
        }
        else
        {
            var elementAccess = (ElementAccessExpression)node;
            expression = Factory!.UpdateElementAccessExpression(
                elementAccess,
                expression,
                null,
                Visitor.VisitNode(elementAccess.ArgumentExpression),
                elementAccess.Flags);
        }

        if (thisArg is not null)
        {
            Node res = Factory!.NewSyntheticReferenceExpression(expression, thisArg);
            EmitContext!.SetOriginal(res, node);
            return res;
        }

        return expression;
    }

    /// <summary>Visits a delete expression whose operand may contain an optional chain.</summary>
    private Node? VisitDeleteExpression(DeleteExpression node)
    {
        Node unwrapped = AstTools.SkipParentheses(node.Expression!);
        if ((unwrapped.Flags & NodeFlags.OptionalChain) != 0)
        {
            return VisitNonOptionalExpression(node.Expression!, false, true);
        }

        return Visitor!.VisitEachChild(node);
    }

    /// <summary>Visits the inner expression of an optional chain without unwrapping further optional links.</summary>
    private Node VisitNonOptionalExpression(Node node, bool captureThisArg, bool isDelete)
    {
        return node.Kind switch
        {
            Kind.ParenthesizedExpression => VisitParenthesizedExpression(
                (ParenthesizedExpression)node,
                captureThisArg,
                isDelete),
            Kind.ElementAccessExpression or Kind.PropertyAccessExpression => VisitPropertyOrElementAccessExpression(
                node,
                captureThisArg,
                isDelete),
            Kind.CallExpression => VisitCallExpression((CallExpression)node, captureThisArg)!,
            _ => Visitor!.VisitNode(node)!,
        };
    }

    /// <summary>Flattens one optional chain into its root expression and ordered access/call links.</summary>
    private static FlattenResult FlattenChain(Node chain)
    {
        if (IsNonNullChain(chain))
        {
            throw new InvalidOperationException("Debug failure. Expected non-null optional chain.");
        }

        var links = new List<Node> { chain };
        while (!AstTools.IsTaggedTemplateExpression(chain) && AstTools.GetQuestionDotToken(chain) is null)
        {
            chain = AstTools.SkipPartiallyEmittedExpressions(NodeAccessors.Expression(chain)!);
            if (IsNonNullChain(chain))
            {
                throw new InvalidOperationException("Debug failure. Expected non-null optional chain.");
            }

            links.Insert(0, chain);
        }

        return new FlattenResult(NodeAccessors.Expression(chain)!, links);
    }

    /// <summary>Determines whether a node is a non-null assertion inside an optional chain.</summary>
    private static bool IsNonNullChain(Node node)
    {
        return AstTools.IsNonNullExpression(node) && (node.Flags & NodeFlags.OptionalChain) != 0;
    }

    /// <summary>Determines whether a node is an optional call chain link.</summary>
    private static bool IsCallChain(Node node)
    {
        return AstTools.IsCallExpression(node) && (node.Flags & NodeFlags.OptionalChain) != 0;
    }

    /// <summary>Transforms the outermost expression of an optional chain into a short-circuit conditional.</summary>
    private Node VisitOptionalExpression(Node node, bool captureThisArg, bool isDelete)
    {
        FlattenResult flattened = FlattenChain(node);
        Node expression = flattened.Expression;
        List<Node> chain = flattened.Chain;

        Node left = VisitNonOptionalExpression(
            AstTools.SkipPartiallyEmittedExpressions(expression),
            IsCallChain(chain[0]),
            false);
        Node? leftThisArg = null;
        Node capturedLeft = left;
        if (AstTools.IsSyntheticReferenceExpression(left))
        {
            var synthetic = (SyntheticReferenceExpression)left;
            leftThisArg = synthetic.ThisArg;
            capturedLeft = synthetic.Expression!;
        }

        Node leftExpression = ESExpressionUtilities.RestoreOuterExpressions(
            EmitContext!,
            expression,
            capturedLeft,
            OuterExpressionKinds.PartiallyEmittedExpressions);
        if (!TransformerUtilities.IsSimpleCopiableExpression(capturedLeft))
        {
            throw ESExpressionUtilities.CreateTempVariableGap("Optional chaining");
        }

        Node rightExpression = capturedLeft;
        Node? thisArg = null;
        for (int index = 0; index < chain.Count; index++)
        {
            Node segment = chain[index];
            switch (segment.Kind)
            {
                case Kind.ElementAccessExpression:
                case Kind.PropertyAccessExpression:
                    if (index == chain.Count - 1 && captureThisArg)
                    {
                        if (!TransformerUtilities.IsSimpleCopiableExpression(rightExpression))
                        {
                            throw ESExpressionUtilities.CreateTempVariableGap(
                                "Optional chaining call receiver capture");
                        }

                        thisArg = rightExpression;
                    }

                    if (segment.Kind == Kind.ElementAccessExpression)
                    {
                        var elementAccess = (ElementAccessExpression)segment;
                        rightExpression = Factory!.NewElementAccessExpression(
                            rightExpression,
                            null,
                            Visitor!.VisitNode(elementAccess.ArgumentExpression),
                            NodeFlags.None);
                    }
                    else
                    {
                        var propertyAccess = (PropertyAccessExpression)segment;
                        rightExpression = Factory!.NewPropertyAccessExpression(
                            rightExpression,
                            null,
                            Visitor!.VisitNode(propertyAccess.Name),
                            NodeFlags.None);
                    }

                    break;
                case Kind.CallExpression:
                    if (index == 0 && leftThisArg is not null)
                    {
                        throw new NotSupportedException(
                            "Optional-chain call this-binding requires EmitContext auto-generation metadata "
                            + "that is not yet ported.");
                    }

                    var call = (CallExpression)segment;
                    rightExpression = Factory!.NewCallExpression(
                        rightExpression,
                        null,
                        null,
                        Visitor!.VisitNodes(call.Arguments),
                        NodeFlags.None);
                    break;
            }

            EmitContext!.SetOriginal(rightExpression, segment);
        }

        Node target;
        if (isDelete)
        {
            target = Factory!.NewConditionalExpression(
                ESExpressionUtilities.CreateNotNullCondition(
                    EmitContext!,
                    leftExpression,
                    capturedLeft,
                    true),
                Factory.NewToken(Kind.QuestionToken),
                ESExpressionUtilities.NewTrueExpression(Factory),
                Factory.NewToken(Kind.ColonToken),
                Factory.NewDeleteExpression(rightExpression));
        }
        else
        {
            target = Factory!.NewConditionalExpression(
                ESExpressionUtilities.CreateNotNullCondition(
                    EmitContext!,
                    leftExpression,
                    capturedLeft,
                    true),
                Factory.NewToken(Kind.QuestionToken),
                ESExpressionUtilities.NewVoidZeroExpression(Factory),
                Factory.NewToken(Kind.ColonToken),
                rightExpression);
        }

        target.Loc = node.Loc;
        if (thisArg is not null)
        {
            target = Factory.NewSyntheticReferenceExpression(target, thisArg);
        }

        EmitContext!.SetOriginal(target, node);
        return target;
    }

    private sealed record FlattenResult(Node Expression, List<Node> Chain);
}
