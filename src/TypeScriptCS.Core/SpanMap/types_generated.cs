// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the Apache License, Version 2.0.
// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/spanmap/types_generated.go.
// Modifications: C# port for TypeScriptCS; Apache-2.0.

using TypeScriptCS.Core;

namespace TypeScriptCS.SpanMap;

/// <summary>Describes the relationship between positions in a virtual span and its original span.</summary>
internal enum Kind : int
{
    /// <summary>The length-preserving segment whose interior positions map one-to-one.</summary>
    Verbatim = 0,

    /// <summary>The segment mapped as a whole; interior positions clamp to its endpoints.</summary>
    Atom = 1,

    /// <summary>The atom geometry whose virtual and original texts name the same logical entity.</summary>
    Alias = 2,
}

/// <summary>Describes the faithfulness of a mapped span to the original.</summary>
internal enum Fidelity : int
{
    /// <summary>The span is entirely within one verbatim segment and mapped precisely.</summary>
    Exact = 0,

    /// <summary>The span is within one atom segment and mapped to that atom's span.</summary>
    Atom = 1,

    /// <summary>The span crosses segment boundaries with mapped and clamped endpoints.</summary>
    Approximate = 2,

    /// <summary>The span is synthesized and has no original counterpart.</summary>
    None = 3,
}

/// <summary>
/// Describes a language-service feature bitmask. Diagnostics and exact edit mapping do not use
/// feature filtering. Named flags may be combined.
/// </summary>
[Flags]
internal enum Feature : int
{
    Hover = 1,
    SignatureHelp = 2,
    Completion = 4,
    Definition = 8,
    TypeDefinition = 16,
    Implementation = 32,
    References = 64,
    DocumentHighlights = 128,
    Rename = 256,
    CallHierarchy = 512,
    CodeActions = 1024,
    Formatting = 2048,
    InlayHints = 4096,
    SemanticTokens = 8192,
    FoldingRanges = 16384,
    SelectionRanges = 32768,
    LinkedEditing = 65536,
    AutoInsert = 131072,
    DocumentSymbols = 262144,
    CodeLens = 524288,
    None = 0,
    All = 1048575,
}

/// <summary>
/// Encodes [virtualStart, virtualLength, originalStart, originalLength, kind, features?] as a mutable
/// sequence matching the Go []int32 wire tuple.
/// </summary>
internal sealed class SegmentTuple : List<int>
{
    /// <summary>Creates an empty tuple.</summary>
    internal SegmentTuple()
    {
    }

    /// <summary>Creates a tuple copied from a sequence of signed 32-bit values.</summary>
    internal SegmentTuple(IEnumerable<int> values)
        : base(values)
    {
    }

    /// <summary>Creates a tuple from signed 32-bit values.</summary>
    internal SegmentTuple(params int[] values)
        : base(values)
    {
    }
}

// Segments must be ordered and disjoint in virtual space and within both texts. Verbatim segments
// must contain identical text.

/// <summary>Describes the mapping from a half-open virtual range to a half-open original range.</summary>
internal struct Segment : IEquatable<Segment>
{
    /// <summary>Gets or sets the inclusive virtual start offset.</summary>
    internal TextPos VirtualStart { get; set; }

    /// <summary>Gets or sets the exclusive virtual end offset.</summary>
    internal TextPos VirtualEnd { get; set; }

    /// <summary>Gets or sets the inclusive original start offset.</summary>
    internal TextPos OriginalStart { get; set; }

    /// <summary>Gets or sets the exclusive original end offset.</summary>
    internal TextPos OriginalEnd { get; set; }

    /// <summary>Gets or sets the segment mapping kind.</summary>
    internal Kind Kind { get; set; }

    /// <summary>Gets or sets the language-service feature participation mask.</summary>
    internal Feature Features { get; set; }

    public bool Equals(Segment other)
    {
        return VirtualStart == other.VirtualStart
            && VirtualEnd == other.VirtualEnd
            && OriginalStart == other.OriginalStart
            && OriginalEnd == other.OriginalEnd
            && Kind == other.Kind
            && Features == other.Features;
    }

    public override bool Equals(object? obj)
    {
        return obj is Segment other && Equals(other);
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(VirtualStart, VirtualEnd, OriginalStart, OriginalEnd, Kind, Features);
    }

    public static bool operator ==(Segment left, Segment right)
    {
        return left.Equals(right);
    }

    public static bool operator !=(Segment left, Segment right)
    {
        return !left.Equals(right);
    }
}

/// <summary>Describes a virtual projection of an original position and its mapping fidelity.</summary>
internal struct MappedPosition : IEquatable<MappedPosition>
{
    /// <summary>Gets or sets the virtual position.</summary>
    internal TextPos Position { get; set; }

    /// <summary>Gets or sets the mapping fidelity.</summary>
    internal Fidelity Fidelity { get; set; }

    public bool Equals(MappedPosition other)
    {
        return Position == other.Position && Fidelity == other.Fidelity;
    }

    public override bool Equals(object? obj)
    {
        return obj is MappedPosition other && Equals(other);
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(Position, Fidelity);
    }

    public static bool operator ==(MappedPosition left, MappedPosition right)
    {
        return left.Equals(right);
    }

    public static bool operator !=(MappedPosition left, MappedPosition right)
    {
        return !left.Equals(right);
    }
}

/// <summary>Describes a virtual projection of an original range and its mapping fidelity.</summary>
internal struct MappedSpan : IEquatable<MappedSpan>
{
    /// <summary>Gets or sets the virtual range.</summary>
    internal TextRange Span { get; set; }

    /// <summary>Gets or sets the mapping fidelity.</summary>
    internal Fidelity Fidelity { get; set; }

    public bool Equals(MappedSpan other)
    {
        return Span == other.Span && Fidelity == other.Fidelity;
    }

    public override bool Equals(object? obj)
    {
        return obj is MappedSpan other && Equals(other);
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(Span, Fidelity);
    }

    public static bool operator ==(MappedSpan left, MappedSpan right)
    {
        return left.Equals(right);
    }

    public static bool operator !=(MappedSpan left, MappedSpan right)
    {
        return !left.Equals(right);
    }
}
