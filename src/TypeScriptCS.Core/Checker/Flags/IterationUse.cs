// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: internal/checker/checker.go.
// Apache-2.0 modifications: ported to C# as an uint-backed flags enum; IterationUse member prefix removed.

using System;

namespace TypeScriptCS.Checker;

[Flags]
public enum IterationUse : uint
{
    AllowsSyncIterablesFlag  = 1u << 0,
    AllowsAsyncIterablesFlag = 1u << 1,
    AllowsStringInputFlag    = 1u << 2,
    ForOfFlag                = 1u << 3,
    YieldStarFlag            = 1u << 4,
    SpreadFlag               = 1u << 5,
    DestructuringFlag        = 1u << 6,
    PossiblyOutOfBounds      = 1u << 7,
    // Spread, Destructuring, Array element assignment
    Element                  = AllowsSyncIterablesFlag,
    Spread                   = AllowsSyncIterablesFlag | SpreadFlag,
    Destructuring            = AllowsSyncIterablesFlag | DestructuringFlag,
    ForOf                    = AllowsSyncIterablesFlag | AllowsStringInputFlag | ForOfFlag,
    ForAwaitOf               = AllowsSyncIterablesFlag | AllowsAsyncIterablesFlag | AllowsStringInputFlag | ForOfFlag,
    YieldStar                = AllowsSyncIterablesFlag | YieldStarFlag,
    AsyncYieldStar           = AllowsSyncIterablesFlag | AllowsAsyncIterablesFlag | YieldStarFlag,
    GeneratorReturnType      = AllowsSyncIterablesFlag,
    AsyncGeneratorReturnType = AllowsAsyncIterablesFlag,
    CacheFlags               = AllowsSyncIterablesFlag | AllowsAsyncIterablesFlag | ForOfFlag,
}
