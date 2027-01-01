// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: internal/ast/ast.go.
// Apache-2.0 modifications: ported the uint8 alias and constants to a byte-backed C# flags enum; PragmaKind prefix removed.

using System;

namespace TypeScriptCS.Ast;

[Flags]
public enum PragmaKindFlags : byte
{
    TripleSlashXML = 1 << 0,
    SingleLine = 1 << 1,
    MultiLine = 1 << 2,
    None = 0,
    All = TripleSlashXML | SingleLine | MultiLine,
    Default = All,
}
