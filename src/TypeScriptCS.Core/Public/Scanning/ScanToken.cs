// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/scanner/scanner.go.
// Apache-2.0 modifications: immutable public snapshot of one scanned lexical token.

using TypeScriptCS.Ast;
using TypeScriptCS.Core;

namespace TypeScriptCS.Public.Scanning;

/// <summary>
/// Represents one lexical token and the diagnostics produced while scanning it.
/// </summary>
/// <remarks>
/// A token owns its text and diagnostics, so it remains safe to read after the producing
/// <see cref="SourceScanner"/> advances, resets, or is disposed.
/// </remarks>
public readonly struct ScanToken
{
    private readonly Kind _kind;
    private readonly TextRange _range;
    private readonly string? _text;
    private readonly ScanDiagnostic[]? _diagnostics;

    internal ScanToken(Kind kind, TextRange range, string text, ScanDiagnostic[]? diagnostics)
    {
        _kind = kind;
        _range = range;
        _text = text;
        _diagnostics = diagnostics;
    }

    /// <summary>
    /// Gets the token kind.
    /// </summary>
    public Kind Kind => _kind;

    /// <summary>
    /// Gets the token's half-open UTF-8 byte range in the original input.
    /// </summary>
    public TextRange Range => _range;

    /// <summary>
    /// Gets the source spelling of the token.
    /// </summary>
    /// <remarks>
    /// Invalid UTF-8 bytes are represented by U+FFFD in the string while <see cref="Range"/> retains the original
    /// byte offsets.
    /// </remarks>
    public string Text => _text ?? string.Empty;

    /// <summary>
    /// Gets the diagnostics reported while this token was scanned, in scanner emission order.
    /// </summary>
    public ReadOnlySpan<ScanDiagnostic> Diagnostics => _diagnostics is null ? default : _diagnostics;
}
