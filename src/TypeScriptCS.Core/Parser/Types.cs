// Derived from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/parser/types.go and internal/parser/parser.go. Licensed under the Apache License, Version 2.0; modified for TypeScriptCS.

namespace TypeScriptCS.Parser;

/// <summary>
/// Flags that control parser context and recovery behavior.
/// </summary>
[Flags]
internal enum ParseFlags : uint
{
    None = 0,
    Yield = 1 << 0,
    Await = 1 << 1,
    Type = 1 << 2,
    IgnoreMissingOpenBrace = 1 << 4,
    JSDoc = 1 << 5,
}

/// <summary>
/// Flags derived from the JSDoc trivia preceding the current token.
/// </summary>
[Flags]
internal enum JSDocScannerInfo : byte
{
    None = 0,
    HasJSDoc = 1 << 0,
    HasDeprecated = 1 << 1,
    HasSeeOrLink = 1 << 2,
}
