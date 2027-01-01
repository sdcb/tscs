// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/binder/binder.go (bindTryStatement).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated the try/catch/finally control-flow path to C#
// for TypeScriptCS; exception targets, return targets, finally reductions, and
// antecedent-list ordering are preserved from the Go implementation.

using System.Runtime.CompilerServices;
using TypeScriptCS.Ast;

[assembly: InternalsVisibleTo("BindTryVerifier")]

namespace TypeScriptCS.Binder;

internal sealed partial class Binder
{
    /// <summary>
    /// Binds the try, optional catch, and optional finally control-flow paths.
    /// </summary>
    /// <remarks>
    /// Mutations encountered in a try or catch region are recorded as possible exception
    /// sources. When a finally block exists, reduced-label flow nodes project the complete
    /// entry set for binding finally into distinct normal, return, and exception exit sets.
    /// </remarks>
    /// <param name="node">The <see cref="Kind.TryStatement"/> node to bind.</param>
    internal void BindTryStatement(Node node)
    {
        // We conservatively assume that *any* code in the try block can cause an exception, but we only need
        // to track code that causes mutations (because only mutations widen the possible control flow type of
        // a variable). The exceptionLabel is the target label for control flows that result from exceptions.
        // We add all mutation flow nodes as antecedents of this label such that we can analyze them as possible
        // antecedents of the start of catch or finally blocks. Furthermore, we add the current control flow to
        // represent exceptions that occur before any mutations.
        var statement = (TryStatement)node;
        var saveReturnTarget = CurrentReturnTarget;
        var saveExceptionTarget = CurrentExceptionTarget;
        var normalExitLabel = CreateBranchLabel();
        var returnLabel = CreateBranchLabel();
        var exceptionLabel = CreateBranchLabel();
        if (statement.FinallyBlock is not null)
        {
            CurrentReturnTarget = returnLabel;
        }

        AddAntecedent(exceptionLabel, CurrentFlow!);
        CurrentExceptionTarget = exceptionLabel;
        Bind(statement.TryBlock);
        AddAntecedent(normalExitLabel, CurrentFlow!);
        if (statement.CatchClause is not null)
        {
            // Start of catch clause is the target of exceptions from try block.
            CurrentFlow = FinishFlowLabel(exceptionLabel);
            // The currentExceptionTarget now represents control flows from exceptions in the catch clause.
            // Effectively, in a try-catch-finally, if an exception occurs in the try block, the catch block
            // acts like a second try block.
            exceptionLabel = CreateBranchLabel();
            AddAntecedent(exceptionLabel, CurrentFlow!);
            CurrentExceptionTarget = exceptionLabel;
            Bind(statement.CatchClause);
            AddAntecedent(normalExitLabel, CurrentFlow!);
        }

        CurrentReturnTarget = saveReturnTarget;
        CurrentExceptionTarget = saveExceptionTarget;
        if (statement.FinallyBlock is not null)
        {
            // Possible ways control can reach the finally block:
            // 1) Normal completion of try block of a try-finally or try-catch-finally
            // 2) Normal completion of catch block (following exception in try block) of a try-catch-finally
            // 3) Return in try or catch block of a try-finally or try-catch-finally
            // 4) Exception in try block of a try-finally
            // 5) Exception in catch block of a try-catch-finally
            // When analyzing a control flow graph that starts inside a finally block we want to consider all
            // five possibilities above. However, when analyzing a control flow graph that starts outside (past)
            // the finally block, we only want to consider the first two (if we're past a finally block then it
            // must have completed normally). Likewise, when analyzing a control flow graph from return statements
            // in try or catch blocks in an IIFE, we only want to consider the third. To make this possible, we
            // inject a ReduceLabel node into the control flow graph. This node contains an alternate reduced
            // set of antecedents for the pre-finally label. As control flow analysis passes by a ReduceLabel
            // node, the pre-finally label is temporarily switched to the reduced antecedent set.
            var finallyLabel = CreateBranchLabel();
            finallyLabel.Antecedents = CombineFlowLists(
                normalExitLabel.Antecedents,
                CombineFlowLists(exceptionLabel.Antecedents, returnLabel.Antecedents));
            CurrentFlow = finallyLabel;
            Bind(statement.FinallyBlock);
            if ((CurrentFlow!.Flags & FlowFlags.Unreachable) != 0)
            {
                // If the end of the finally block is unreachable, the end of the entire try statement is unreachable.
                CurrentFlow = UnreachableFlow;
            }
            else
            {
                // If we have an IIFE return target and return statements in the try or catch blocks, add a control
                // flow that goes back through the finally block and back through only the return statements.
                if (CurrentReturnTarget is not null && returnLabel.Antecedents is not null)
                {
                    AddAntecedent(
                        CurrentReturnTarget,
                        CreateReduceLabel(finallyLabel, returnLabel.Antecedents, CurrentFlow!));
                }

                // If we have an outer exception target (i.e. a containing try-finally or try-catch-finally), add a
                // control flow that goes back through the finally block and back through each possible exception source.
                if (CurrentExceptionTarget is not null && exceptionLabel.Antecedents is not null)
                {
                    AddAntecedent(
                        CurrentExceptionTarget,
                        CreateReduceLabel(finallyLabel, exceptionLabel.Antecedents, CurrentFlow!));
                }

                // If the end of the finally block is reachable, but the end of the try and catch blocks are not,
                // convert the current flow to unreachable. For example, 'try { return 1; } finally { ... }' should
                // result in an unreachable current control flow.
                if (normalExitLabel.Antecedents is not null)
                {
                    CurrentFlow = CreateReduceLabel(finallyLabel, normalExitLabel.Antecedents, CurrentFlow!);
                }
                else
                {
                    CurrentFlow = UnreachableFlow;
                }
            }
        }
        else
        {
            CurrentFlow = FinishFlowLabel(normalExitLabel);
        }
    }
}
