// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7), tsc/internal/core/scriptkind.go.
// Apache-2.0 modifications: translated from Go to C# for TypeScriptCS.

namespace TypeScriptCS.Core;

/// <summary>Identifies the source language kind of a script.</summary>
public enum ScriptKind : int
{
    Unknown = 0,
    JS = 1,
    JSX = 2,
    TS = 3,
    TSX = 4,

    // Value 5 is reserved (formerly ScriptKindExternal).

    JSON = 6,

    // Value 7 is reserved (formerly ScriptKindDeferred).
}
