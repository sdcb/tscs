// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: internal/checker/types.go.
// Apache-2.0 modifications: ported to C# as an uint-backed flags enum; ElementFlags member prefix removed.

using System;

namespace TypeScriptCS.Checker;

// TupleType
[Flags]
public enum ElementFlags : uint
{
    None        = 0u,
    Required    = 1u << 0,  // T
    Optional    = 1u << 1,  // T?
    Rest        = 1u << 2,  // ...T[]
    Variadic    = 1u << 3,  // ...T
    Fixed       = Required | Optional,
    Variable    = Rest | Variadic,
    NonRequired = Optional | Rest | Variadic,
    NonRest     = Required | Optional | Variadic,
}
