// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/binder/binder.go (label, conditional-branch, and flow-state helpers).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated to C# for TypeScriptCS; label order, state
// save/restore, and flow flag transitions are preserved.

using TypeScriptCS.Ast;
using AstTools = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Binder;

internal sealed partial class Binder
{
    /// <summary>Sets the continue target on the active labels while walking out through labeled statements.</summary>
    internal FlowNode SetContinueTarget(Node node, FlowNode target)
    {
        var label = ActiveLabelList;
        while (label is not null && node.Parent!.Kind == Kind.LabeledStatement)
        {
            label.ContinueTargetLabel = target;
            label = label.Next;
            node = node.Parent;
        }

        return target;
    }

    /// <summary>Runs an action with conditional branch targets installed, then restores the previous targets.</summary>
    internal void DoWithConditionalBranches(
        Func<Binder, Node?, bool> action,
        Node? value,
        FlowNode? trueTarget,
        FlowNode? falseTarget)
    {
        var savedTrueTarget = CurrentTrueTarget;
        var savedFalseTarget = CurrentFalseTarget;
        CurrentTrueTarget = trueTarget;
        CurrentFalseTarget = falseTarget;
        action(this, value);
        CurrentTrueTarget = savedTrueTarget;
        CurrentFalseTarget = savedFalseTarget;
    }

    /// <summary>Finds an active label by source name.</summary>
    internal ActiveLabel? FindActiveLabel(string name)
    {
        for (var label = ActiveLabelList; label is not null; label = label.Next)
        {
            if (label.Name == name)
            {
                return label;
            }
        }

        return null;
    }

    /// <summary>Routes the current flow to a break or continue target and makes the current path unreachable.</summary>
    internal void BindBreakOrContinueFlow(FlowNode? flowLabel)
    {
        if (flowLabel is not null)
        {
            AddAntecedent(flowLabel, CurrentFlow!);
            CurrentFlow = UnreachableFlow;
            HasFlowEffects = true;
        }
    }

    /// <summary>Determines whether a node, after skipping parentheses, is a logical or nullish assignment expression.</summary>
    internal static bool IsLogicalAssignmentExpression(Node node)
    {
        var expression = AstTools.SkipParentheses(node);
        return expression is not null &&
            AstTools.IsBinaryExpression(expression) &&
            AstTools.IsLogicalOrCoalescingAssignmentOperator(((BinaryExpression)expression).OperatorToken!.Kind);
    }

    /// <summary>Returns the receiver of a binary property assignment or the first argument of a helper call.</summary>
    internal static Node GetParentOfPropertyAssignment(Node node)
    {
        switch (node.Kind)
        {
            case Kind.BinaryExpression:
                return AstTools.GetExpression(((BinaryExpression)node).Left!)!;

            case Kind.CallExpression:
                return ((CallExpression)node).Arguments!.Nodes![0];

            default:
                throw new InvalidOperationException("Unhandled case in getParentOfPropertyAssignment");
        }
    }

    /// <summary>Determines whether a node is a generator function expression.</summary>
    internal static bool IsGeneratorFunctionExpression(Node node)
    {
        return AstTools.IsFunctionExpression(node) && ((FunctionExpression)node).AsteriskToken is not null;
    }

    /// <summary>Determines whether a node is an identifier named <c>eval</c> or <c>arguments</c>.</summary>
    internal static bool IsEvalOrArgumentsIdentifier(Node node)
    {
        if (AstTools.IsIdentifier(node))
        {
            var text = ((Identifier)node).Text;
            return text == "eval" || text == "arguments";
        }

        return false;
    }
}
