// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: internal/checker/relater.go.
// Apache-2.0 modifications: ported to C# as an uint-backed flags enum; IntersectionState member prefix removed.

using System;

namespace TypeScriptCS.Checker;

[Flags]
public enum IntersectionState : uint
{
    None   = 0u,
    Source = 1u << 0,  // Source type is a constituent of an outer intersection
    Target = 1u << 1,  // Target type is a constituent of an outer intersection
}
