// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/binder/binder.go (conditional, loop, labeled, and logical flow binding).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated to C# for TypeScriptCS; branch-label creation,
// antecedent order, target save/restore, and flow-flag aggregation match upstream Go.

using TypeScriptCS.Ast;
using AstTools = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Binder;

internal sealed partial class Binder
{
    private void BindCondition(Node? node, FlowNode trueTarget, FlowNode falseTarget)
    {
        DoWithConditionalBranches(
            static (binder, value) => binder.Bind(value),
            node,
            trueTarget,
            falseTarget);
        if (node is null ||
            (!IsLogicalAssignmentExpression(node) &&
                !IsLogicalExpression(node) &&
                !(AstTools.IsOptionalChain(node) && AstTools.IsOutermostOptionalChain(node))))
        {
            AddAntecedent(
                trueTarget,
                CreateFlowCondition(FlowFlags.TrueCondition, CurrentFlow!, node));
            AddAntecedent(
                falseTarget,
                CreateFlowCondition(FlowFlags.FalseCondition, CurrentFlow!, node));
        }
    }

    private void BindIterativeStatement(Node node, FlowNode breakTarget, FlowNode continueTarget)
    {
        var saveBreakTarget = CurrentBreakTarget;
        var saveContinueTarget = CurrentContinueTarget;
        CurrentBreakTarget = breakTarget;
        CurrentContinueTarget = continueTarget;
        Bind(node);
        CurrentBreakTarget = saveBreakTarget;
        CurrentContinueTarget = saveContinueTarget;
    }

    private void BindWhileStatement(Node node)
    {
        var statement = (WhileStatement)node;
        var preWhileLabel = SetContinueTarget(node, CreateLoopLabel());
        var preBodyLabel = CreateBranchLabel();
        var postWhileLabel = CreateBranchLabel();
        AddAntecedent(preWhileLabel, CurrentFlow!);
        CurrentFlow = preWhileLabel;
        BindCondition(statement.Expression, preBodyLabel, postWhileLabel);
        CurrentFlow = FinishFlowLabel(preBodyLabel)!;
        BindIterativeStatement(statement.Statement!, postWhileLabel, preWhileLabel);
        AddAntecedent(preWhileLabel, CurrentFlow!);
        CurrentFlow = FinishFlowLabel(postWhileLabel);
    }

    private void BindDoStatement(Node node)
    {
        var statement = (DoStatement)node;
        var preDoLabel = CreateLoopLabel();
        var preConditionLabel = SetContinueTarget(node, CreateBranchLabel());
        var postDoLabel = CreateBranchLabel();
        AddAntecedent(preDoLabel, CurrentFlow!);
        CurrentFlow = preDoLabel;
        BindIterativeStatement(statement.Statement!, postDoLabel, preConditionLabel);
        AddAntecedent(preConditionLabel, CurrentFlow!);
        CurrentFlow = FinishFlowLabel(preConditionLabel)!;
        BindCondition(statement.Expression, preDoLabel, postDoLabel);
        CurrentFlow = FinishFlowLabel(postDoLabel);
    }

    private void BindForStatement(Node node)
    {
        var statement = (ForStatement)node;
        Bind(statement.Initializer);
        if (ReferenceEquals(CurrentFlow, UnreachableFlow))
        {
            Bind(statement.Condition);
            Bind(statement.Statement);
            Bind(statement.Incrementor);
            return;
        }

        var preLoopLabel = SetContinueTarget(node, CreateLoopLabel());
        var preBodyLabel = CreateBranchLabel();
        var preIncrementorLabel = CreateBranchLabel();
        var postLoopLabel = CreateBranchLabel();
        AddAntecedent(preLoopLabel, CurrentFlow!);
        CurrentFlow = preLoopLabel;
        BindCondition(statement.Condition, preBodyLabel, postLoopLabel);
        CurrentFlow = FinishFlowLabel(preBodyLabel)!;
        BindIterativeStatement(statement.Statement!, postLoopLabel, preIncrementorLabel);
        AddAntecedent(preIncrementorLabel, CurrentFlow!);
        CurrentFlow = FinishFlowLabel(preIncrementorLabel)!;
        Bind(statement.Incrementor);
        AddAntecedent(preLoopLabel, CurrentFlow!);
        CurrentFlow = FinishFlowLabel(postLoopLabel);
    }

    private void BindForInOrForOfStatement(Node node)
    {
        var statement = (ForInOrOfStatement)node;
        Bind(statement.Expression);
        if (ReferenceEquals(CurrentFlow, UnreachableFlow))
        {
            Bind(statement.Initializer);
            Bind(statement.Statement);
            return;
        }

        var preLoopLabel = SetContinueTarget(node, CreateLoopLabel());
        var postLoopLabel = CreateBranchLabel();
        AddAntecedent(preLoopLabel, CurrentFlow!);
        CurrentFlow = preLoopLabel;
        if (node.Kind == Kind.ForOfStatement)
        {
            Bind(statement.AwaitModifier);
        }

        AddAntecedent(postLoopLabel, CurrentFlow!);
        Bind(statement.Initializer);
        if (statement.Initializer is not null && statement.Initializer.Kind != Kind.VariableDeclarationList)
        {
            BindAssignmentTargetFlow(statement.Initializer);
        }

        BindIterativeStatement(statement.Statement!, postLoopLabel, preLoopLabel);
        AddAntecedent(preLoopLabel, CurrentFlow!);
        CurrentFlow = FinishFlowLabel(postLoopLabel);
    }

    private void BindIfStatement(Node node)
    {
        var statement = (IfStatement)node;
        var thenLabel = CreateBranchLabel();
        var elseLabel = CreateBranchLabel();
        var postIfLabel = CreateBranchLabel();
        BindCondition(statement.Expression, thenLabel, elseLabel);
        CurrentFlow = FinishFlowLabel(thenLabel)!;
        Bind(statement.ThenStatement);
        AddAntecedent(postIfLabel, CurrentFlow!);
        CurrentFlow = FinishFlowLabel(elseLabel)!;
        Bind(statement.ElseStatement);
        AddAntecedent(postIfLabel, CurrentFlow!);
        CurrentFlow = FinishFlowLabel(postIfLabel);
    }

    private void BindLabeledStatement(Node node)
    {
        var statement = (LabeledStatement)node;
        var postStatementLabel = CreateBranchLabel();
        ActiveLabelList = new ActiveLabel
        {
            Next = ActiveLabelList,
            Name = NodeAccessors.Text(statement.Label!),
            BreakTargetLabel = postStatementLabel,
            ContinueTargetLabel = null,
            Referenced = false,
        };
        Bind(statement.Label);
        Bind(statement.Statement);
        if (!ActiveLabelList.Referenced)
        {
            statement.Label!.Flags |= NodeFlags.Unreachable;
        }

        ActiveLabelList = ActiveLabelList.Next;
        AddAntecedent(postStatementLabel, CurrentFlow!);
        CurrentFlow = FinishFlowLabel(postStatementLabel);
    }

    private void BindConditionalExpressionFlow(Node node)
    {
        var expression = (ConditionalExpression)node;
        var trueLabel = CreateBranchLabel();
        var falseLabel = CreateBranchLabel();
        var postExpressionLabel = CreateBranchLabel();
        var saveCurrentFlow = CurrentFlow;
        var saveHasFlowEffects = HasFlowEffects;
        HasFlowEffects = false;
        BindCondition(expression.Condition, trueLabel, falseLabel);
        CurrentFlow = FinishFlowLabel(trueLabel)!;
        Bind(expression.QuestionToken);
        Bind(expression.WhenTrue);
        AddAntecedent(postExpressionLabel, CurrentFlow!);
        CurrentFlow = FinishFlowLabel(falseLabel)!;
        Bind(expression.ColonToken);
        Bind(expression.WhenFalse);
        AddAntecedent(postExpressionLabel, CurrentFlow!);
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

    private void BindLogicalLikeExpression(Node node, FlowNode trueTarget, FlowNode falseTarget)
    {
        var expression = (BinaryExpression)node;
        var preRightLabel = CreateBranchLabel();
        var operatorKind = expression.OperatorToken!.Kind;
        if (operatorKind is Kind.AmpersandAmpersandToken or Kind.AmpersandAmpersandEqualsToken)
        {
            BindCondition(expression.Left, preRightLabel, falseTarget);
        }
        else
        {
            BindCondition(expression.Left, trueTarget, preRightLabel);
        }

        CurrentFlow = FinishFlowLabel(preRightLabel);
        Bind(expression.OperatorToken);
        if (AstTools.IsLogicalOrCoalescingAssignmentOperator(operatorKind))
        {
            DoWithConditionalBranches(
                static (binder, value) => binder.Bind(value),
                expression.Right,
                trueTarget,
                falseTarget);
            BindAssignmentTargetFlow(expression.Left!);
            AddAntecedent(
                trueTarget,
                CreateFlowCondition(FlowFlags.TrueCondition, CurrentFlow!, node));
            AddAntecedent(
                falseTarget,
                CreateFlowCondition(FlowFlags.FalseCondition, CurrentFlow!, node));
        }
        else
        {
            BindCondition(expression.Right, trueTarget, falseTarget);
        }
    }
}
