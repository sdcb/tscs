// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: internal/ast/functionflags.go.
// Apache-2.0 modifications: ported to C# as a uint-backed flags enum; FunctionFlags member prefix removed.

using System;

namespace TypeScriptCS.Ast;

[Flags]
public enum FunctionFlags : uint
{
    Normal = 0,
    Generator = 1u << 0,
    Async = 1u << 1,
    Invalid = 1u << 2,
    AsyncGenerator = Async | Generator,
}
