// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: internal/checker/types.go.
// Apache-2.0 modifications: ported to C# as a byte-backed enum; ExhaustiveState member prefix removed.

namespace TypeScriptCS.Checker;

// Links for switch clauses
public enum ExhaustiveState : byte
{
    Unknown   = 0,  // Exhaustive state not computed
    Computing = 1,  // Exhaustive state computation in progress
    False     = 2,  // Switch statement is not exhaustive
    True      = 3,  // Switch statement is exhaustive
}
