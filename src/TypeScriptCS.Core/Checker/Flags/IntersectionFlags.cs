// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: internal/checker/checker.go.
// Apache-2.0 modifications: ported to C# as an uint-backed flags enum; IntersectionFlags member prefix removed.

using System;

namespace TypeScriptCS.Checker;

[Flags]
public enum IntersectionFlags : uint
{
    None                  = 0u,
    NoSupertypeReduction  = 1u << 0,
    NoConstraintReduction = 1u << 1,
}
