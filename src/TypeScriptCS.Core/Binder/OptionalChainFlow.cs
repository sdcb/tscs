// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/binder/binder.go (optional-chain access, call, and non-null flow binding).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated optional-chain flow helpers to C# for TypeScriptCS;
// chain-root descent order, conditional target save/restore, antecedent placement, and
// flow-effect preservation follow Go.

using TypeScriptCS.Ast;
using AstTools = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Binder;

internal sealed partial class Binder
{
    private void BindAccessExpressionFlow(Node node)
    {
        if (AstTools.IsOptionalChain(node))
        {
            BindOptionalChainFlow(node);
        }
        else
        {
            BindEachChild(node);
        }
    }

    private void BindOptionalChainFlow(Node node)
    {
        if (IsTopLevelLogicalExpression(node))
        {
            var postExpressionLabel = CreateBranchLabel();
            var saveCurrentFlow = CurrentFlow;
            var saveHasFlowEffects = HasFlowEffects;
            BindOptionalChain(node, postExpressionLabel, postExpressionLabel);
            if (HasFlowEffects)
            {
                CurrentFlow = FinishFlowLabel(postExpressionLabel);
            }
            else
            {
                CurrentFlow = saveCurrentFlow;
            }

            HasFlowEffects = HasFlowEffects || saveHasFlowEffects;
        }
        else
        {
            BindOptionalChain(node, CurrentTrueTarget!, CurrentFalseTarget!);
        }
    }

    private void BindOptionalChain(Node node, FlowNode trueTarget, FlowNode falseTarget)
    {
        // For an optional chain, emulate a logical expression by descending to the
        // chain root, building the root condition, then binding each optional rest.
        FlowNode? preChainLabel = null;
        if (AstTools.IsOptionalChainRoot(node))
        {
            preChainLabel = CreateBranchLabel();
        }

        BindOptionalExpression(
            AstTools.GetExpression(node)!,
            preChainLabel ?? trueTarget,
            falseTarget);
        if (preChainLabel is not null)
        {
            CurrentFlow = FinishFlowLabel(preChainLabel);
        }

        DoWithConditionalBranches(
            static (binder, value) => binder.BindOptionalChainRest(value!),
            node,
            trueTarget,
            falseTarget);
        if (AstTools.IsOutermostOptionalChain(node))
        {
            AddAntecedent(
                trueTarget,
                CreateFlowCondition(FlowFlags.TrueCondition, CurrentFlow!, node));
            AddAntecedent(
                falseTarget,
                CreateFlowCondition(FlowFlags.FalseCondition, CurrentFlow!, node));
        }
    }

    private void BindOptionalExpression(Node node, FlowNode trueTarget, FlowNode falseTarget)
    {
        DoWithConditionalBranches(
            static (binder, value) => binder.Bind(value),
            node,
            trueTarget,
            falseTarget);
        if (!AstTools.IsOptionalChain(node) || AstTools.IsOutermostOptionalChain(node))
        {
            AddAntecedent(
                trueTarget,
                CreateFlowCondition(FlowFlags.TrueCondition, CurrentFlow!, node));
            AddAntecedent(
                falseTarget,
                CreateFlowCondition(FlowFlags.FalseCondition, CurrentFlow!, node));
        }
    }

    private bool BindOptionalChainRest(Node node)
    {
        switch (node.Kind)
        {
            case Kind.PropertyAccessExpression:
                var propertyAccess = (PropertyAccessExpression)node;
                Bind(propertyAccess.QuestionDotToken);
                Bind(propertyAccess.Name);
                break;

            case Kind.ElementAccessExpression:
                var elementAccess = (ElementAccessExpression)node;
                Bind(elementAccess.QuestionDotToken);
                Bind(elementAccess.ArgumentExpression);
                break;

            case Kind.CallExpression:
                var call = (CallExpression)node;
                Bind(call.QuestionDotToken);
                BindNodeList(call.TypeArguments);
                BindEach(call.Arguments?.Nodes);
                break;
        }

        return false;
    }

    private void BindNonNullExpressionFlow(Node node)
    {
        if (AstTools.IsOptionalChain(node))
        {
            BindOptionalChainFlow(node);
        }
        else
        {
            BindEachChild(node);
        }
    }
}
