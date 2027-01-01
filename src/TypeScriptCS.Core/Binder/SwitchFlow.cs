// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/binder/binder.go (bindSwitchStatement, bindCaseBlock, and
// bindCaseOrDefaultClause).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated switch, case-block, and case/default-clause
// flow binding to C# for TypeScriptCS; branch-label order, clause-range indices,
// flow identity checks, and fallthrough flow slots follow the upstream Go code.

using System.Runtime.CompilerServices;
using TypeScriptCS.Ast;

[assembly: InternalsVisibleTo("BindSwitchVerifier")]

namespace TypeScriptCS.Binder;

internal sealed partial class Binder
{
    /// <summary>
    /// Binds a switch statement's expression and case block, joins normal exits with
    /// breaks, and adds an empty clause-range flow for a switch without a default clause.
    /// </summary>
    /// <remarks>
    /// The statement dispatcher invokes this method for <see cref="Kind.SwitchStatement"/>.
    /// </remarks>
    private void BindSwitchStatement(Node node)
    {
        var statement = (SwitchStatement)node;
        var postSwitchLabel = CreateBranchLabel();
        Bind(statement.Expression);
        var saveBreakTarget = CurrentBreakTarget;
        var savePreSwitchCaseFlow = PreSwitchCaseFlow;
        CurrentBreakTarget = postSwitchLabel;
        PreSwitchCaseFlow = CurrentFlow;
        Bind(statement.CaseBlock);
        AddAntecedent(postSwitchLabel, CurrentFlow!);

        var caseBlock = (CaseBlock)statement.CaseBlock!;
        var hasDefault = false;
        var clauses = caseBlock.Clauses?.Nodes;
        if (clauses is not null)
        {
            foreach (var clause in clauses)
            {
                if (clause.Kind == Kind.DefaultClause)
                {
                    hasDefault = true;
                    break;
                }
            }
        }

        if (!hasDefault)
        {
            AddAntecedent(postSwitchLabel, CreateFlowSwitchClause(PreSwitchCaseFlow!, node, 0, 0));
        }

        CurrentBreakTarget = saveBreakTarget;
        PreSwitchCaseFlow = savePreSwitchCaseFlow;
        CurrentFlow = FinishFlowLabel(postSwitchLabel);
    }

    /// <summary>
    /// Binds each clause group, preserving empty-clause fallthrough and recording
    /// the reachable exit flow for every clause except the final one.
    /// </summary>
    private void BindCaseBlock(Node node)
    {
        var switchStatement = node.Parent!;
        var clauses = ((CaseBlock)node).Clauses?.Nodes ?? [];
        var switchExpression = ((SwitchStatement)switchStatement).Expression;
        var isNarrowingSwitch =
            switchExpression!.Kind == Kind.TrueKeyword || IsNarrowingExpression(switchExpression);
        var fallthroughFlow = UnreachableFlow!;

        for (var i = 0; i < clauses.Length; i++)
        {
            var clauseStart = i;
            while ((NodeAccessors.Statements(clauses[i])?.Length ?? 0) == 0 && i + 1 < clauses.Length)
            {
                if (ReferenceEquals(fallthroughFlow, UnreachableFlow))
                {
                    CurrentFlow = PreSwitchCaseFlow;
                }

                Bind(clauses[i]);
                i++;
            }

            var preCaseLabel = CreateBranchLabel();
            var preCaseFlow = PreSwitchCaseFlow!;
            if (isNarrowingSwitch)
            {
                preCaseFlow = CreateFlowSwitchClause(PreSwitchCaseFlow!, switchStatement, clauseStart, i + 1);
            }

            AddAntecedent(preCaseLabel, preCaseFlow);
            AddAntecedent(preCaseLabel, fallthroughFlow);
            CurrentFlow = FinishFlowLabel(preCaseLabel);

            var clause = clauses[i];
            Bind(clause);
            fallthroughFlow = CurrentFlow!;
            if ((CurrentFlow!.Flags & FlowFlags.Unreachable) == 0 && i != clauses.Length - 1)
            {
                NodeAccessors.CaseOrDefaultClauseData(clause)!.FallthroughFlowNode = CurrentFlow;
            }
        }
    }

    /// <summary>
    /// Binds a case expression against the pre-switch flow and then binds the clause's
    /// statements against the clause-entry flow. Default clauses bind only their statements.
    /// </summary>
    private void BindCaseOrDefaultClause(Node node)
    {
        var clause = NodeAccessors.CaseOrDefaultClauseData(node)!;
        if (node.Kind == Kind.CaseClause)
        {
            var saveCurrentFlow = CurrentFlow;
            CurrentFlow = PreSwitchCaseFlow;
            Bind(((CaseClause)node).Expression);
            CurrentFlow = saveCurrentFlow;
        }

        BindEach(clause.Statements?.Nodes);
    }
}
