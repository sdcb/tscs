// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/ast/diagnostic.go and
// .reference/TypeScript/tsc/internal/diagnostics/diagnostics.go.
// Apache-2.0 modifications: immutable public snapshot of a syntax, semantic, or unsupported result.

using System.Collections.ObjectModel;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;

namespace TypeScriptCS.Public.Checking;

/// <summary>
/// Describes one diagnostic reported by the preview source checker.
/// </summary>
/// <remarks>
/// Diagnostics are immutable snapshots. <see cref="Range"/> is always a half-open UTF-8 byte range into the
/// original source text. Syntax and semantic entries carry their production TypeScript code; an unsupported
/// entry has no code and describes an explicit preview boundary.
/// </remarks>
public readonly struct SourceCheckDiagnostic
{
    private static readonly ReadOnlyCollection<SourceCheckDiagnostic> EmptyRelatedInformation =
        Array.AsReadOnly(Array.Empty<SourceCheckDiagnostic>());

    private readonly SourceCheckDiagnosticKind _kind;
    private readonly int? _code;
    private readonly Category _category;
    private readonly TextRange _range;
    private readonly string? _message;
    private readonly ReadOnlyCollection<SourceCheckDiagnostic>? _relatedInformation;

    internal SourceCheckDiagnostic(
        SourceCheckDiagnosticKind kind,
        int? code,
        Category category,
        TextRange range,
        string message,
        ReadOnlyCollection<SourceCheckDiagnostic>? relatedInformation = null)
    {
        _kind = kind;
        _code = code;
        _category = category;
        _range = range;
        _message = message;
        _relatedInformation = relatedInformation;
    }

    /// <summary>Gets whether this entry is a syntax, semantic, or unsupported result.</summary>
    public SourceCheckDiagnosticKind Kind => _kind;

    /// <summary>Gets the numeric TypeScript diagnostic code, or <see langword="null"/> for an unsupported entry.</summary>
    public int? Code => _code;

    /// <summary>Gets the diagnostic severity category.</summary>
    public Category Category => _category;

    /// <summary>Gets the half-open UTF-8 byte range in the original source text.</summary>
    public TextRange Range => _range;

    /// <summary>Gets the formatted English diagnostic message.</summary>
    public string Message => _message ?? string.Empty;

    /// <summary>Gets related production diagnostics in their upstream order.</summary>
    public IReadOnlyList<SourceCheckDiagnostic> RelatedInformation =>
        _relatedInformation ?? EmptyRelatedInformation;
}
