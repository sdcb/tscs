// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: internal/checker/checker.go.
// Apache-2.0 modifications: ported to C# as an uint-backed flags enum; MappedTypeModifiers member prefix removed.

using System;

namespace TypeScriptCS.Checker;

[Flags]
public enum MappedTypeModifiers : uint
{
    IncludeReadonly = 1u << 0,
    ExcludeReadonly = 1u << 1,
    IncludeOptional = 1u << 2,
    ExcludeOptional = 1u << 3,
}
