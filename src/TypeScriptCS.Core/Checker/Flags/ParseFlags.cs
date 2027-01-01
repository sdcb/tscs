// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: internal/checker/types.go.
// Apache-2.0 modifications: ported to C# as an uint-backed flags enum; ParseFlags member prefix removed.

using System;

namespace TypeScriptCS.Checker;

// ParseFlags
[Flags]
public enum ParseFlags : uint
{
    None                   = 0u,
    Yield                  = 1u << 0,
    Await                  = 1u << 1,
    Type                   = 1u << 2,
    IgnoreMissingOpenBrace = 1u << 4,
    JSDoc                  = 1u << 5,
}
