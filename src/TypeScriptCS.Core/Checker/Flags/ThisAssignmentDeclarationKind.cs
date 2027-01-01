// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: internal/checker/checker.go.
// Apache-2.0 modifications: ported to C# as an int-backed enum; thisAssignmentDeclaration member prefix removed.

namespace TypeScriptCS.Checker;

internal enum ThisAssignmentDeclarationKind : int
{
    None        = 0,  // not (all) this.property assignments
    Typed       = 1,  // typed; use the type annotation
    Constructor = 2,  // at least one in the constructor; use control flow
    Method      = 3,  // methods only; look in base first, and if not found, union all declaration types plus undefined
}
