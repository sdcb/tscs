// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: internal/checker/mapper.go.
// Apache-2.0 modifications: ported to C# as a byte-backed enum; TypeMapperKind member prefix removed.

namespace TypeScriptCS.Checker;

public enum TypeMapperKind : byte
{
    Unknown       = 0,
    Simple        = 1,
    Array         = 2,
    ArrayToSingle = 3,
    Deferred      = 4,
    Function      = 5,
    Merged        = 6,
    Composite     = 7,
    Inference     = 8,
}
