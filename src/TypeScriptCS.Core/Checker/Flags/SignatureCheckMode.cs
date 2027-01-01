// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: internal/checker/relater.go.
// Apache-2.0 modifications: ported to C# as an uint-backed flags enum; SignatureCheckMode member prefix removed.

using System;

namespace TypeScriptCS.Checker;

[Flags]
public enum SignatureCheckMode : uint
{
    None               = 0u,
    BivariantCallback  = 1u << 0,
    StrictCallback     = 1u << 1,
    IgnoreReturnTypes  = 1u << 2,
    StrictArity        = 1u << 3,
    StrictTopSignature = 1u << 4,
    Callback           = BivariantCallback | StrictCallback,
}
