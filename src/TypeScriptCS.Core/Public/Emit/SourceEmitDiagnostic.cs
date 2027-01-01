// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/ast/diagnostic.go and diagnostics/diagnostics.go.
// Apache-2.0 modifications: immutable public snapshot of parser or emitter diagnostics with UTF-8 byte ranges.

using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;

namespace TypeScriptCS.Public.Emit;

/// <summary>
/// Describes one diagnostic reported while parsing or emitting a source file.
/// </summary>
/// <remarks>
/// <see cref="Range"/> uses half-open UTF-8 byte offsets into the original source text.
/// </remarks>
public readonly struct SourceEmitDiagnostic
{
    private readonly int _code;
    private readonly Category _category;
    private readonly TextRange _range;
    private readonly string? _message;

    internal SourceEmitDiagnostic(int code, Category category, TextRange range, string message)
    {
        _code = code;
        _category = category;
        _range = range;
        _message = message;
    }

    /// <summary>Gets the numeric TypeScript diagnostic code.</summary>
    public int Code => _code;

    /// <summary>Gets the diagnostic severity category.</summary>
    public Category Category => _category;

    /// <summary>Gets the diagnostic range as half-open UTF-8 byte offsets into the original source text.</summary>
    public TextRange Range => _range;

    /// <summary>Gets the formatted English diagnostic message.</summary>
    public string Message => _message ?? string.Empty;
}
