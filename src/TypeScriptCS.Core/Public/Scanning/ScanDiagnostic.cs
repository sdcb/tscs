// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/scanner/scanner.go and
// .reference/TypeScript/tsc/internal/diagnostics/diagnostics.go.
// Apache-2.0 modifications: immutable public snapshot of a scanner diagnostic.

using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;

namespace TypeScriptCS.Public.Scanning;

/// <summary>
/// Describes one diagnostic reported while scanning a token.
/// </summary>
/// <remarks>
/// Diagnostics are immutable snapshots. Their <see cref="Range"/> uses half-open UTF-8 byte offsets even when the
/// source contains invalid UTF-8 byte sequences.
/// </remarks>
public readonly struct ScanDiagnostic
{
    private readonly int _code;
    private readonly Category _category;
    private readonly TextRange _range;
    private readonly string? _message;

    internal ScanDiagnostic(int code, Category category, TextRange range, string message)
    {
        _code = code;
        _category = category;
        _range = range;
        _message = message;
    }

    /// <summary>
    /// Gets the numeric TypeScript diagnostic code.
    /// </summary>
    public int Code => _code;

    /// <summary>
    /// Gets the diagnostic severity category.
    /// </summary>
    public Category Category => _category;

    /// <summary>
    /// Gets the diagnostic range as half-open UTF-8 byte offsets into the original input.
    /// </summary>
    public TextRange Range => _range;

    /// <summary>
    /// Gets the English diagnostic message with scanner arguments already formatted.
    /// </summary>
    public string Message => _message ?? string.Empty;
}
