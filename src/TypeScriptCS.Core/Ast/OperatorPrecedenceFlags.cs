// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: internal/ast/precedence.go.
// Apache-2.0 modifications: ported to C# as an int-backed flags enum; OperatorPrecedenceFlags member prefix removed.

using System;

namespace TypeScriptCS.Ast;

[Flags]
public enum OperatorPrecedenceFlags : int
{
    None = 0,
    NewWithoutArguments = 1 << 0,
    OptionalChain = 1 << 1,
}
