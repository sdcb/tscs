// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: internal/checker/types.go.
// Apache-2.0 modifications: ported to C# as an uint-backed flags enum; IndexFlags member prefix removed.

using System;

namespace TypeScriptCS.Checker;

// IndexFlags
[Flags]
public enum IndexFlags : uint
{
    None              = 0u,
    StringsOnly       = 1u << 0,
    NoIndexSignatures = 1u << 1,
    NoReducibleCheck  = 1u << 2,
}
