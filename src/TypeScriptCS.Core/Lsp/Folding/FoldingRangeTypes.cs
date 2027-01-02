// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/lsp/lsproto/lsp_generated.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated FoldingRange, FoldingRangeKind,
// FoldingRangeResponse, and the client capability values consumed by folding.go.

namespace TypeScriptCS.Lsp.Folding;

/// <summary>Identifies a standardized folding-range kind using the protocol string value.</summary>
internal readonly struct FoldingRangeKind : IEquatable<FoldingRangeKind>
{
    private readonly string? _value;

    /// <summary>Initializes a folding-range kind from its protocol string.</summary>
    internal FoldingRangeKind(string value)
    {
        _value = value;
    }

    /// <summary>Gets the protocol string, using the empty string for the zero value.</summary>
    internal string Value => _value ?? string.Empty;

    /// <summary>Folding range for a comment.</summary>
    internal static FoldingRangeKind Comment { get; } = new("comment");

    /// <summary>Folding range for an import or include group.</summary>
    internal static FoldingRangeKind Imports { get; } = new("imports");

    /// <summary>Folding range for a region marker.</summary>
    internal static FoldingRangeKind Region { get; } = new("region");

    /// <summary>Returns the protocol string value.</summary>
    public override string ToString() => Value;

    /// <summary>Converts the kind to its protocol string value.</summary>
    public static implicit operator string(FoldingRangeKind value) => value.Value;

    public bool Equals(FoldingRangeKind other) => string.Equals(Value, other.Value, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is FoldingRangeKind other && Equals(other);

    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Value);

    public static bool operator ==(FoldingRangeKind left, FoldingRangeKind right) => left.Equals(right);

    public static bool operator !=(FoldingRangeKind left, FoldingRangeKind right) => !left.Equals(right);
}

/// <summary>Represents one foldable line or character range.</summary>
internal sealed class FoldingRange
{
    /// <summary>Gets or sets the zero-based start line.</summary>
    internal uint StartLine { get; set; }

    /// <summary>Gets or sets the optional start character offset.</summary>
    internal uint? StartCharacter { get; init; }

    /// <summary>Gets or sets the zero-based end line.</summary>
    internal uint EndLine { get; set; }

    /// <summary>Gets or sets the optional end character offset.</summary>
    internal uint? EndCharacter { get; init; }

    /// <summary>Gets or inits the optional standardized kind.</summary>
    internal FoldingRangeKind? Kind { get; init; }

    /// <summary>Gets or inits the optional text shown when the range is collapsed.</summary>
    internal string? CollapsedText { get; set; }
}

/// <summary>Represents either folding ranges or a null response.</summary>
internal sealed class FoldingRangeResponse
{
    /// <summary>Gets or inits the protocol folding ranges.</summary>
    internal FoldingRange[]? FoldingRanges { get; init; }
}

/// <summary>Mirrors the resolved folding capability slice read by upstream folding.go.</summary>
internal sealed class FoldingRangeClientCapabilities
{
    /// <summary>Gets or inits whether the client folds complete lines only.</summary>
    internal bool LineFoldingOnly { get; init; }

    /// <summary>Gets or inits the client's folding range options.</summary>
    internal ClientFoldingRangeOptions FoldingRange { get; init; } = new();
}

/// <summary>Contains per-folding-range client capabilities.</summary>
internal sealed class ClientFoldingRangeOptions
{
    /// <summary>Gets or inits whether the client supports collapsed-text labels.</summary>
    internal bool CollapsedText { get; init; }
}
