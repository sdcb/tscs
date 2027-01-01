// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: internal/ast/tokenflags.go.
// Apache-2.0 modifications: ported to C# as an int-backed flags enum; TokenFlags member prefix removed.

using System;

namespace TypeScriptCS.Ast;

[Flags]
public enum TokenFlags : int
{
    None = 0,
    PrecedingLineBreak = 1 << 0,
    PrecedingJSDocComment = 1 << 1,
    Unterminated = 1 << 2,
    ExtendedUnicodeEscape = 1 << 3,          // For example: \u{10ffff}
    Scientific = 1 << 4,                     // For example: 10e2
    Octal = 1 << 5,                          // For example: 0777
    HexSpecifier = 1 << 6,                   // For example: 0x00000000
    BinarySpecifier = 1 << 7,                // For example: 0b0110010000000000
    OctalSpecifier = 1 << 8,                 // For example: 0o777
    ContainsSeparator = 1 << 9,              // For example: 0b1100_0101
    UnicodeEscape = 1 << 10,                 // For example: \u00a0
    ContainsInvalidEscape = 1 << 11,         // For example: \uhello
    HexEscape = 1 << 12,                     // For example: \xa0
    ContainsLeadingZero = 1 << 13,           // For example: 0888
    ContainsInvalidSeparator = 1 << 14,      // For example: 0_1
    PrecedingJSDocLeadingAsterisks = 1 << 15,
    SingleQuote = 1 << 16,                   // For example: 'abc'
    PrecedingJSDocWithDeprecated = 1 << 17, // Preceding JSDoc comment contains @deprecated
    PrecedingJSDocWithSeeOrLink = 1 << 18,  // Preceding JSDoc comment contains @see or @link
    BinaryOrOctalSpecifier = BinarySpecifier | OctalSpecifier,
    WithSpecifier = HexSpecifier | BinaryOrOctalSpecifier,
    StringLiteralFlags = Unterminated | HexEscape | UnicodeEscape | ExtendedUnicodeEscape | ContainsInvalidEscape | SingleQuote,
    NumericLiteralFlags = Scientific | Octal | ContainsLeadingZero | WithSpecifier | ContainsSeparator | ContainsInvalidSeparator,
    TemplateLiteralLikeFlags = Unterminated | HexEscape | UnicodeEscape | ExtendedUnicodeEscape | ContainsInvalidEscape,
    RegularExpressionLiteralFlags = Unterminated,
    IsInvalid = Octal | ContainsLeadingZero | ContainsInvalidSeparator | ContainsInvalidEscape,
}
