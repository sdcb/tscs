// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: internal/checker/types.go.
// Apache-2.0 modifications: ported to C# as an uint-backed flags enum; AccessFlags member prefix removed.

using System;

namespace TypeScriptCS.Checker;

[Flags]
public enum AccessFlags : uint
{
    None                       = 0u,
    IncludeUndefined           = 1u << 0,
    NoIndexSignatures          = 1u << 1,
    Writing                    = 1u << 2,
    CacheSymbol                = 1u << 3,
    AllowMissing               = 1u << 4,
    ExpressionPosition         = 1u << 5,
    ReportDeprecated           = 1u << 6,
    SuppressNoImplicitAnyError = 1u << 7,
    Contextual                 = 1u << 8,
    Persistent                 = IncludeUndefined,
}
