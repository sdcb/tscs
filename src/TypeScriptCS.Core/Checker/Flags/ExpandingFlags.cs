// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: internal/checker/relater.go.
// Apache-2.0 modifications: ported to C# as a byte-backed flags enum; ExpandingFlags member prefix removed.

using System;

namespace TypeScriptCS.Checker;

[Flags]
public enum ExpandingFlags : byte
{
    None   = 0,
    Source = 1 << 0,
    Target = 1 << 1,
    Both   = Source | Target,
}
