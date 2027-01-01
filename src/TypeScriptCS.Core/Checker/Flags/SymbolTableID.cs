// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: internal/checker/symbolaccessibility.go.
// Apache-2.0 modifications: ported to C# as an ulong-backed enum; stKind member prefix removed.

namespace TypeScriptCS.Checker;

// symbolTableID uniquely identifies a symbol table by encoding its source.
// The high 3 bits encode the kind, and the remaining bits encode the
// NodeId or SymbolId of the source.
internal enum SymbolTableID : ulong
{
    Locals          = 0UL << 61,
    Exports         = 1UL << 61,
    Members         = 2UL << 61,
    Globals         = 3UL << 61,
    ResolvedExports = 4UL << 61,  // resolved/derived exports from getExportsOfSymbol, distinct from raw sym.Exports

    // stKindMask extracts the kind bits from a symbolTableID.
    Mask            = ~(ulong)((1UL << 61) - 1UL),
}
