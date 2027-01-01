// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/binder/binder.go (flow construction and narrowing-expression helpers).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated control-flow node/list construction and
// narrowing classification to C# for TypeScriptCS; link order and flags are preserved.

using TypeScriptCS.Ast;
using AstTools = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Binder;

internal sealed partial class Binder
{
    /// <summary>Allocates a flow node with the supplied flags.</summary>
    internal FlowNode NewFlowNode(FlowFlags flags)
    {
        ref var result = ref FlowNodeArena.New();
        result = new FlowNode { Flags = flags };
        return result;
    }

    /// <summary>Allocates a flow node with the supplied flags, AST node, and antecedent.</summary>
    internal FlowNode NewFlowNodeEx(FlowFlags flags, Node? node, FlowNode? antecedent)
    {
        var result = NewFlowNode(flags);
        result.Node = node;
        result.Antecedent = antecedent;
        return result;
    }

    /// <summary>Allocates a loop label flow node.</summary>
    internal FlowNode CreateLoopLabel() => NewFlowNode(FlowFlags.LoopLabel);

    /// <summary>Allocates a branch label flow node.</summary>
    internal FlowNode CreateBranchLabel() => NewFlowNode(FlowFlags.BranchLabel);

    /// <summary>Allocates a reduce-label flow node carrying its synthetic data node.</summary>
    internal FlowNode CreateReduceLabel(FlowNode target, FlowList? antecedents, FlowNode antecedent)
    {
        return NewFlowNodeEx(FlowFlags.ReduceLabel, AstTools.NewFlowReduceLabelData(target, antecedents), antecedent);
    }

    /// <summary>Creates a condition flow node when the expression can narrow and the path is reachable.</summary>
    internal FlowNode CreateFlowCondition(FlowFlags flags, FlowNode antecedent, Node? expression)
    {
        if ((antecedent.Flags & FlowFlags.Unreachable) != 0)
        {
            return antecedent;
        }

        if (expression is null)
        {
            if ((flags & FlowFlags.TrueCondition) != 0)
            {
                return antecedent;
            }

            return UnreachableFlow!;
        }

        if (((expression.Kind == Kind.TrueKeyword && (flags & FlowFlags.FalseCondition) != 0) ||
                (expression.Kind == Kind.FalseKeyword && (flags & FlowFlags.TrueCondition) != 0)) &&
            !AstTools.IsExpressionOfOptionalChainRoot(expression) &&
            !IsNullishCoalesce(expression.Parent))
        {
            return UnreachableFlow!;
        }

        if (!IsNarrowingExpression(expression))
        {
            return antecedent;
        }

        SetFlowNodeReferenced(antecedent);
        return NewFlowNodeEx(flags, expression, antecedent);
    }

    /// <summary>Creates a mutation flow node and records it as an exception target antecedent.</summary>
    internal FlowNode CreateFlowMutation(FlowFlags flags, FlowNode antecedent, Node node)
    {
        SetFlowNodeReferenced(antecedent);
        HasFlowEffects = true;
        var result = NewFlowNodeEx(flags, node, antecedent);
        if (CurrentExceptionTarget is not null)
        {
            AddAntecedent(CurrentExceptionTarget, result);
        }

        return result;
    }

    /// <summary>Creates a switch-clause flow node with a synthetic clause range node.</summary>
    internal FlowNode CreateFlowSwitchClause(FlowNode antecedent, Node switchStatement, int clauseStart, int clauseEnd)
    {
        SetFlowNodeReferenced(antecedent);
        return NewFlowNodeEx(
            FlowFlags.SwitchClause,
            AstTools.NewFlowSwitchClauseData(switchStatement, clauseStart, clauseEnd),
            antecedent);
    }

    /// <summary>Creates a call flow node and marks that flow effects were observed.</summary>
    internal FlowNode CreateFlowCall(FlowNode antecedent, Node node)
    {
        SetFlowNodeReferenced(antecedent);
        HasFlowEffects = true;
        return NewFlowNodeEx(FlowFlags.Call, node, antecedent);
    }

    /// <summary>Allocates one flow-list cell.</summary>
    internal FlowList NewFlowList(FlowNode? head, FlowList? tail)
    {
        ref var result = ref FlowListArena.New();
        result = new FlowList { Flow = head, Next = tail };
        return result;
    }

    /// <summary>Copies <paramref name="head"/> before recursively linking it to <paramref name="tail"/>.</summary>
    internal FlowList? CombineFlowLists(FlowList? head, FlowList? tail)
    {
        if (head is null)
        {
            return tail;
        }

        return NewFlowList(head.Flow, CombineFlowLists(head.Next, tail));
    }

    /// <summary>Marks a flow node as referenced, then shared on every later reference.</summary>
    internal static void SetFlowNodeReferenced(FlowNode flow)
    {
        if ((flow.Flags & FlowFlags.Referenced) == 0)
        {
            flow.Flags |= FlowFlags.Referenced;
        }
        else
        {
            flow.Flags |= FlowFlags.Shared;
        }
    }

    /// <summary>Appends a reachable, distinct antecedent to a label in encounter order.</summary>
    internal void AddAntecedent(FlowNode label, FlowNode antecedent)
    {
        if ((antecedent.Flags & FlowFlags.Unreachable) != 0)
        {
            return;
        }

        FlowList? last = null;
        for (var list = label.Antecedents; list is not null; list = list.Next)
        {
            if (ReferenceEquals(list.Flow, antecedent))
            {
                return;
            }

            last = list;
        }

        if (last is null)
        {
            label.Antecedents = NewFlowList(antecedent, null);
        }
        else
        {
            last.Next = NewFlowList(antecedent, null);
        }

        SetFlowNodeReferenced(antecedent);
    }

    /// <summary>Collapses an empty or single-antecedent label to its final flow node.</summary>
    internal FlowNode? FinishFlowLabel(FlowNode label)
    {
        if (label.Antecedents is null)
        {
            return UnreachableFlow;
        }

        if (label.Antecedents.Next is null)
        {
            return label.Antecedents.Flow;
        }

        return label;
    }

    internal static bool IsNarrowingExpression(Node? expr)
    {
        if (expr is null)
        {
            return false;
        }

        switch (expr.Kind)
        {
            case Kind.Identifier:
            case Kind.ThisKeyword:
                return true;

            case Kind.PropertyAccessExpression:
            case Kind.ElementAccessExpression:
                return ContainsNarrowableReference(expr);

            case Kind.CallExpression:
                return HasNarrowableArgument(expr);

            case Kind.ParenthesizedExpression:
            case Kind.NonNullExpression:
            case Kind.TypeOfExpression:
                return IsNarrowingExpression(AstTools.GetExpression(expr));

            case Kind.BinaryExpression:
                return IsNarrowingBinaryExpression((BinaryExpression)expr);

            case Kind.PrefixUnaryExpression:
                var prefix = (PrefixUnaryExpression)expr;
                return prefix.Operator == Kind.ExclamationToken && IsNarrowingExpression(prefix.Operand);
        }

        return false;
    }

    internal static bool ContainsNarrowableReference(Node? expr)
    {
        if (IsNarrowableReference(expr))
        {
            return true;
        }

        if (expr is not null && (expr.Flags & NodeFlags.OptionalChain) != 0)
        {
            switch (expr.Kind)
            {
                case Kind.PropertyAccessExpression:
                case Kind.ElementAccessExpression:
                case Kind.CallExpression:
                case Kind.NonNullExpression:
                    return ContainsNarrowableReference(AstTools.GetExpression(expr));
            }
        }

        return false;
    }

    internal static bool IsNarrowableReference(Node? node)
    {
        if (node is null)
        {
            return false;
        }

        switch (node.Kind)
        {
            case Kind.Identifier:
            case Kind.ThisKeyword:
            case Kind.SuperKeyword:
            case Kind.MetaProperty:
                return true;

            case Kind.PropertyAccessExpression:
            case Kind.ParenthesizedExpression:
            case Kind.NonNullExpression:
                return IsNarrowableReference(AstTools.GetExpression(node));

            case Kind.ElementAccessExpression:
                var element = (ElementAccessExpression)node;
                return IsStringOrNumericLiteralLike(element.ArgumentExpression) ||
                    (IsEntityNameExpression(element.ArgumentExpression) && IsNarrowableReference(element.Expression));

            case Kind.BinaryExpression:
                var binary = (BinaryExpression)node;
                var operatorKind = binary.OperatorToken!.Kind;
                return (operatorKind == Kind.CommaToken && IsNarrowableReference(binary.Right)) ||
                    (AstTools.IsAssignmentOperator(operatorKind) &&
                        binary.Left is not null &&
                        AstTools.IsLeftHandSideExpressionKind(binary.Left.Kind));
        }

        return false;
    }

    internal static bool HasNarrowableArgument(Node expr)
    {
        var call = (CallExpression)expr;
        var arguments = call.Arguments?.Nodes;
        if (arguments is not null)
        {
            foreach (var argument in arguments)
            {
                if (argument is not null && ContainsNarrowableReference(argument))
                {
                    return true;
                }
            }
        }

        if (call.Expression is not null && AstTools.IsPropertyAccessExpression(call.Expression))
        {
            if (ContainsNarrowableReference(AstTools.GetExpression(call.Expression)))
            {
                return true;
            }
        }

        return false;
    }

    internal static bool IsNarrowingBinaryExpression(BinaryExpression expr)
    {
        switch (expr.OperatorToken!.Kind)
        {
            case Kind.EqualsToken:
            case Kind.BarBarEqualsToken:
            case Kind.AmpersandAmpersandEqualsToken:
            case Kind.QuestionQuestionEqualsToken:
                return ContainsNarrowableReference(expr.Left);

            case Kind.EqualsEqualsToken:
            case Kind.ExclamationEqualsToken:
            case Kind.EqualsEqualsEqualsToken:
            case Kind.ExclamationEqualsEqualsToken:
                var left = AstTools.SkipParentheses(expr.Left!);
                var right = AstTools.SkipParentheses(expr.Right!);
                return IsNarrowableOperand(left) || IsNarrowableOperand(right) ||
                    IsNarrowingTypeOfOperands(right, left) || IsNarrowingTypeOfOperands(left, right) ||
                    (IsBooleanLiteral(right) && IsNarrowingExpression(left) ||
                        IsBooleanLiteral(left) && IsNarrowingExpression(right));

            case Kind.InstanceOfKeyword:
                return IsNarrowableOperand(expr.Left);

            case Kind.InKeyword:
                return IsNarrowingExpression(expr.Right);

            case Kind.CommaToken:
                return IsNarrowingExpression(expr.Right);
        }

        return false;
    }

    internal static bool IsNarrowableOperand(Node? expr)
    {
        if (expr is null)
        {
            return false;
        }

        switch (expr.Kind)
        {
            case Kind.ParenthesizedExpression:
                return IsNarrowableOperand(AstTools.GetExpression(expr));

            case Kind.BinaryExpression:
                var binary = (BinaryExpression)expr;
                switch (binary.OperatorToken!.Kind)
                {
                    case Kind.EqualsToken:
                        return IsNarrowableOperand(binary.Left);

                    case Kind.CommaToken:
                        return IsNarrowableOperand(binary.Right);
                }

                break;
        }

        return ContainsNarrowableReference(expr);
    }

    internal static bool IsNarrowingTypeOfOperands(Node? expr1, Node? expr2)
    {
        return expr1 is not null &&
            AstTools.IsTypeOfExpression(expr1) &&
            IsNarrowableOperand(AstTools.GetExpression(expr1)) &&
            IsStringLiteralLike(expr2);
    }

    private static bool IsBooleanLiteral(Node? node)
    {
        return node is not null && (node.Kind == Kind.TrueKeyword || node.Kind == Kind.FalseKeyword);
    }

    private static bool IsStringLiteralLike(Node? node)
    {
        return node is not null && (node.Kind == Kind.StringLiteral || node.Kind == Kind.NoSubstitutionTemplateLiteral);
    }

    private static bool IsNullishCoalesce(Node? node)
    {
        return node is not null &&
            node.Kind == Kind.BinaryExpression &&
            ((BinaryExpression)node).OperatorToken is { Kind: Kind.QuestionQuestionToken };
    }
}
