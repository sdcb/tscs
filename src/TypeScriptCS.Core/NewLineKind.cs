// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7), tsc/internal/core/options_generated.go.
// Apache-2.0 modifications: extracted the enum definition from Go to C# for TypeScriptCS.

namespace TypeScriptCS.Core;

/// <summary>Specifies the newline character sequence used for emitted text.</summary>
public enum NewLineKind : int
{
    None = 0,
    CRLF = 1,
    LF = 2,
}
