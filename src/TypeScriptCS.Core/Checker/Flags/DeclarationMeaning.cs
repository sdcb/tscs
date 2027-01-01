// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: internal/checker/checker.go.
// Apache-2.0 modifications: ported to C# as an uint-backed flags enum; DeclarationMeaning member prefix removed.

using System;

namespace TypeScriptCS.Checker;

[Flags]
public enum DeclarationMeaning : uint
{
    GetAccessor                = 1u << 0,
    SetAccessor                = 1u << 1,
    PropertyAssignment         = 1u << 2,
    Method                     = 1u << 3,
    PrivateStatic              = 1u << 4,
    GetOrSetAccessor           = GetAccessor | SetAccessor,
    PropertyAssignmentOrMethod = PropertyAssignment | Method,
}
