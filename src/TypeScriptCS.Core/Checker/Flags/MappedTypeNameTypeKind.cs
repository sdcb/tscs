// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: internal/checker/checker.go.
// Apache-2.0 modifications: ported to C# as an int-backed enum; MappedTypeNameTypeKind member prefix removed.

namespace TypeScriptCS.Checker;

public enum MappedTypeNameTypeKind : int
{
    None      = 0,
    Filtering = 1,
    Remapping = 2,
}
