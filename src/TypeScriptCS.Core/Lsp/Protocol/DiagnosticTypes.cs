// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/lsp/lsproto/lsp_generated.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated the diagnostic protocol values, unions,
// related information, and full document diagnostic report to C#.

namespace TypeScriptCS.Lsp.Protocol;

/// <summary>Identifies the severity of an LSP diagnostic.</summary>
internal enum DiagnosticSeverity : uint
{
    Error = 1,
    Warning = 2,
    Information = 3,
    Hint = 4,
}

/// <summary>Identifies additional metadata attached to an LSP diagnostic.</summary>
internal enum DiagnosticTag : uint
{
    Unnecessary = 1,
    Deprecated = 2,
}

/// <summary>Represents a diagnostic code that is either an integer or a string.</summary>
internal readonly struct IntegerOrString : IEquatable<IntegerOrString>
{
    /// <summary>Gets or inits the signed 32-bit numeric variant.</summary>
    internal int? Integer { get; init; }

    /// <summary>Gets or inits the string variant.</summary>
    internal string? String { get; init; }

    public bool Equals(IntegerOrString other) => Integer == other.Integer && string.Equals(String, other.String, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is IntegerOrString other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(Integer, String);

    public static bool operator ==(IntegerOrString left, IntegerOrString right) => left.Equals(right);

    public static bool operator !=(IntegerOrString left, IntegerOrString right) => !left.Equals(right);
}

/// <summary>Describes a markup content kind and value.</summary>
internal readonly struct MarkupContent
{
    /// <summary>Gets or inits the markup kind, such as plaintext or markdown.</summary>
    internal string Kind { get; init; }

    /// <summary>Gets or inits the markup text.</summary>
    internal string Value { get; init; }
}

/// <summary>Represents diagnostic message content as plain text or markup content.</summary>
internal readonly struct StringOrMarkupContent
{
    /// <summary>Gets or inits the plain string variant.</summary>
    internal string? String { get; init; }

    /// <summary>Gets or inits the markup content variant.</summary>
    internal MarkupContent? MarkupContent { get; init; }

    /// <summary>Returns the plain string, markup value, or emptiness, matching upstream AsString.</summary>
    internal string AsString() => String ?? MarkupContent?.Value ?? string.Empty;
}

/// <summary>Points from a diagnostic to a related location and message.</summary>
internal readonly struct DiagnosticRelatedInformation
{
    /// <summary>Gets or inits the related location.</summary>
    internal Location Location { get; init; }

    /// <summary>Gets or inits the related message.</summary>
    internal string Message { get; init; }
}

/// <summary>Describes a compiler or language-service diagnostic in LSP form.</summary>
internal sealed class Diagnostic
{
    /// <summary>Gets or inits the range at which the diagnostic applies.</summary>
    internal Range Range { get; init; }

    /// <summary>Gets or inits the diagnostic severity when provided.</summary>
    internal DiagnosticSeverity? Severity { get; init; }

    /// <summary>Gets or inits the diagnostic code when provided.</summary>
    internal IntegerOrString? Code { get; init; }

    /// <summary>Gets or inits the diagnostic source prefix when provided.</summary>
    internal string? Source { get; init; }

    /// <summary>Gets or inits the required human-readable message.</summary>
    internal StringOrMarkupContent Message { get; init; }

    /// <summary>Gets or inits optional diagnostic tags, preserving null versus an empty array.</summary>
    internal DiagnosticTag[]? Tags { get; init; }

    /// <summary>Gets or inits optional related information, preserving null versus an empty array.</summary>
    internal DiagnosticRelatedInformation[]? RelatedInformation { get; init; }
}

/// <summary>Identifies a full or unchanged document diagnostic report.</summary>
internal readonly struct DocumentDiagnosticReportKind : IEquatable<DocumentDiagnosticReportKind>
{
    private readonly string? _value;

    /// <summary>Initializes a report kind from its protocol string.</summary>
    internal DocumentDiagnosticReportKind(string value)
    {
        _value = value;
    }

    /// <summary>Gets the protocol string value.</summary>
    internal string Value => _value ?? string.Empty;

    internal static DocumentDiagnosticReportKind Full { get; } = new("full");

    internal static DocumentDiagnosticReportKind Unchanged { get; } = new("unchanged");

    public bool Equals(DocumentDiagnosticReportKind other) => string.Equals(Value, other.Value, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is DocumentDiagnosticReportKind other && Equals(other);

    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Value);

    public override string ToString() => Value;

    public static bool operator ==(DocumentDiagnosticReportKind left, DocumentDiagnosticReportKind right) => left.Equals(right);

    public static bool operator !=(DocumentDiagnosticReportKind left, DocumentDiagnosticReportKind right) => !left.Equals(right);
}

/// <summary>Represents a full document diagnostic report that may reference related documents.</summary>
internal sealed class RelatedFullDocumentDiagnosticReport
{
    /// <summary>Gets or inits the required literal report kind, defaulting to full.</summary>
    internal DocumentDiagnosticReportKind Kind { get; init; } = DocumentDiagnosticReportKind.Full;

    /// <summary>Gets or inits the optional result identifier.</summary>
    internal string? ResultId { get; init; }

    /// <summary>Gets or inits the required diagnostic items, preserving an empty array.</summary>
    internal Diagnostic[] Items { get; init; } = [];
}
