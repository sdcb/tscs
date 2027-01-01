// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: internal/checker/relater.go.
// Apache-2.0 modifications: ported to C# as an uint-backed flags enum; RelationComparisonResult member prefix removed.

using System;

namespace TypeScriptCS.Checker;

[Flags]
public enum RelationComparisonResult : uint
{
    None                = 0u,
    Succeeded           = 1u << 0,
    Failed              = 1u << 1,
    ReportsUnmeasurable = 1u << 3,
    ReportsUnreliable   = 1u << 4,
    ComplexityOverflow  = 1u << 5,
    ReportsMask         = ReportsUnmeasurable | ReportsUnreliable,
    Overflow            = ComplexityOverflow,
}
