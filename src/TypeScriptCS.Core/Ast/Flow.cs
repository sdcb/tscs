// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/ast/flow.go; internal/ast/ast.go (flow data casts).
// Apache-2.0 modifications: translated control-flow nodes, synthetic flow data, casts, and constructors from Go to C#.

namespace TypeScriptCS.Ast;

/// <summary>Represents a node in the control-flow graph.</summary>
/// <remarks>Flow nodes have reference identity. Go's <c>FlowLabel</c> alias is represented by <see cref="FlowNode"/>.</remarks>
internal sealed class FlowNode
{
    /// <summary>Gets or sets the flow flags describing this node.</summary>
    public FlowFlags Flags { get; set; }

    /// <summary>Gets or sets the associated AST node, if any.</summary>
    public Node? Node { get; set; }

    /// <summary>Gets or sets the single antecedent for all flow nodes except labels.</summary>
    public FlowNode? Antecedent { get; set; }

    /// <summary>Gets or sets the linked list of antecedents for label flow nodes.</summary>
    public FlowList? Antecedents { get; set; }
}

/// <summary>Represents one cell in the linked list of label antecedents.</summary>
internal sealed class FlowList
{
    /// <summary>Gets or sets the flow node stored in this list cell.</summary>
    public FlowNode? Flow { get; set; }

    /// <summary>Gets or sets the next list cell, or <see langword="null"/> at the end of the list.</summary>
    public FlowList? Next { get; set; }
}

/// <summary>Synthetic AST node associated with <see cref="FlowFlags.SwitchClause"/> flow nodes.</summary>
internal sealed class FlowSwitchClauseData : Node
{
    /// <summary>Gets or sets the switch statement associated with the clause range.</summary>
    public Node? SwitchStatement { get; set; }

    /// <summary>Gets or sets the inclusive start index of the case or default clause range.</summary>
    public int ClauseStart { get; set; }

    /// <summary>Gets or sets the exclusive end index of the case or default clause range.</summary>
    public int ClauseEnd { get; set; }

    /// <summary>Determines whether the clause range is empty.</summary>
    public bool IsEmpty()
    {
        return ClauseStart == ClauseEnd;
    }
}

/// <summary>Synthetic AST node associated with <see cref="FlowFlags.ReduceLabel"/> flow nodes.</summary>
internal sealed class FlowReduceLabelData : Node
{
    /// <summary>Gets or sets the target flow label.</summary>
    public FlowNode? Target { get; set; }

    /// <summary>Gets or sets the temporary antecedent list used while reducing the label.</summary>
    public FlowList? Antecedents { get; set; }
}

internal abstract partial class Node
{
    /// <summary>Returns this node as <see cref="FlowSwitchClauseData"/> after checking its kind.</summary>
    /// <exception cref="InvalidOperationException">The node kind is not <see cref="Kind.FlowSwitchClauseData"/>.</exception>
    public FlowSwitchClauseData AsFlowSwitchClauseData()
    {
        if (Kind != TypeScriptCS.Ast.Kind.FlowSwitchClauseData)
        {
            throw new InvalidOperationException("Invalid node cast to FlowSwitchClauseData");
        }

        return (FlowSwitchClauseData)this;
    }

    /// <summary>Returns this node as <see cref="FlowReduceLabelData"/> after checking its kind.</summary>
    /// <exception cref="InvalidOperationException">The node kind is not <see cref="Kind.FlowReduceLabelData"/>.</exception>
    public FlowReduceLabelData AsFlowReduceLabelData()
    {
        if (Kind != TypeScriptCS.Ast.Kind.FlowReduceLabelData)
        {
            throw new InvalidOperationException("Invalid node cast to FlowReduceLabelData");
        }

        return (FlowReduceLabelData)this;
    }
}

internal static partial class Ast
{
    /// <summary>Creates a synthetic <see cref="FlowSwitchClauseData"/> node.</summary>
    /// <param name="switchStatement">The associated switch statement, if any.</param>
    /// <param name="clauseStart">The start index of the clause range, stored as a 32-bit signed integer.</param>
    /// <param name="clauseEnd">The end index of the clause range, stored as a 32-bit signed integer.</param>
    internal static Node NewFlowSwitchClauseData(Node? switchStatement, int clauseStart, int clauseEnd)
    {
        var data = new FlowSwitchClauseData
        {
            SwitchStatement = switchStatement,
            ClauseStart = clauseStart,
            ClauseEnd = clauseEnd,
        };
        data.InitializeForFactory(Kind.FlowSwitchClauseData);
        return data;
    }

    /// <summary>Creates a synthetic <see cref="FlowReduceLabelData"/> node.</summary>
    /// <param name="target">The target flow label, if any.</param>
    /// <param name="antecedents">The temporary antecedent list, if any.</param>
    internal static Node NewFlowReduceLabelData(FlowNode? target, FlowList? antecedents)
    {
        var data = new FlowReduceLabelData
        {
            Target = target,
            Antecedents = antecedents,
        };
        data.InitializeForFactory(Kind.FlowReduceLabelData);
        return data;
    }
}
