// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: internal/ast/flow.go.
// Apache-2.0 modifications: ported to C# as a uint-backed flags enum; FlowFlags member prefix removed.

using System;

namespace TypeScriptCS.Ast;

[Flags]
public enum FlowFlags : uint
{
    Unreachable = 1u << 0,    // Unreachable code
    Start = 1u << 1,          // Start of flow graph
    BranchLabel = 1u << 2,    // Non-looping junction
    LoopLabel = 1u << 3,      // Looping junction
    Assignment = 1u << 4,     // Assignment
    TrueCondition = 1u << 5,  // Condition known to be true
    FalseCondition = 1u << 6, // Condition known to be false
    SwitchClause = 1u << 7,   // Switch statement clause
    ArrayMutation = 1u << 8,  // Potential array mutation
    Call = 1u << 9,           // Potential assertion call
    ReduceLabel = 1u << 10,   // Temporarily reduce antecedents of label
    Referenced = 1u << 11,    // Referenced as antecedent once
    Shared = 1u << 12,        // Referenced as antecedent more than once
    Label = BranchLabel | LoopLabel,
    Condition = TrueCondition | FalseCondition,
}
