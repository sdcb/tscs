// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/lsp/lsproto/lsp_generated.go and tsc/internal/lsp/lsproto/util.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated the Position, Range, TextEdit, and
// PositionEncodingKind protocol values and their comparisons from Go to C#.

using System.Text;

namespace TypeScriptCS.Lsp.Protocol;

/// <summary>Identifies how LSP character offsets count units within a line.</summary>
internal readonly struct PositionEncodingKind : IEquatable<PositionEncodingKind>
{
    private readonly string? _value;

    /// <summary>Initializes an encoding kind from its protocol string value.</summary>
    internal PositionEncodingKind(string value)
    {
        _value = value;
    }

    /// <summary>Gets the protocol string, using the empty string for the zero value.</summary>
    internal string Value => _value ?? string.Empty;

    /// <summary>Character offsets count UTF-8 code units (bytes).</summary>
    internal static PositionEncodingKind UTF8 { get; } = new("utf-8");

    /// <summary>Character offsets count UTF-16 code units, the default protocol encoding.</summary>
    internal static PositionEncodingKind UTF16 { get; } = new("utf-16");

    /// <summary>Character offsets count UTF-32 code units (Unicode scalar values).</summary>
    internal static PositionEncodingKind UTF32 { get; } = new("utf-32");

    /// <summary>Returns the protocol string value.</summary>
    public override string ToString() => Value;

    /// <summary>Converts the encoding kind to its protocol string value.</summary>
    public static implicit operator string(PositionEncodingKind value) => value.Value;

    public bool Equals(PositionEncodingKind other) => string.Equals(Value, other.Value, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is PositionEncodingKind other && Equals(other);

    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Value);

    public static bool operator ==(PositionEncodingKind left, PositionEncodingKind right) => left.Equals(right);

    public static bool operator !=(PositionEncodingKind left, PositionEncodingKind right) => !left.Equals(right);
}

/// <summary>Zero-based line and character position in a text document.</summary>
internal readonly struct Position : IEquatable<Position>, IComparable<Position>
{
    /// <summary>Initializes a position from unsigned 32-bit line and character offsets.</summary>
    internal Position(uint line, uint character)
    {
        Line = line;
        Character = character;
    }

    /// <summary>Gets the zero-based line number.</summary>
    internal uint Line { get; init; }

    /// <summary>Gets the zero-based character offset in the negotiated position encoding.</summary>
    internal uint Character { get; init; }

    /// <summary>Compares by line and then by character using unsigned 32-bit ordering.</summary>
    internal int Compare(Position other)
    {
        int lineComparison = ProtocolUtil.CompareUInt32(Line, other.Line);
        return lineComparison != 0 ? lineComparison : ProtocolUtil.CompareUInt32(Character, other.Character);
    }

    public int CompareTo(Position other) => Compare(other);

    public bool Equals(Position other) => Line == other.Line && Character == other.Character;

    public override bool Equals(object? obj) => obj is Position other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(Line, Character);

    public static bool operator ==(Position left, Position right) => left.Equals(right);

    public static bool operator !=(Position left, Position right) => !left.Equals(right);
}

/// <summary>Zero-based start and end positions in a text document.</summary>
internal readonly struct Range : IEquatable<Range>, IComparable<Range>
{
    /// <summary>Initializes a range from its start and end positions.</summary>
    internal Range(Position start, Position end)
    {
        Start = start;
        End = end;
    }

    /// <summary>Gets the inclusive start position.</summary>
    internal Position Start { get; init; }

    /// <summary>Gets the exclusive end position.</summary>
    internal Position End { get; init; }

    /// <summary>Compares start positions first and then end positions.</summary>
    internal int Compare(Range other)
    {
        int startComparison = Start.Compare(other.Start);
        return startComparison != 0 ? startComparison : End.Compare(other.End);
    }

    public int CompareTo(Range other) => Compare(other);

    public bool Equals(Range other) => Start.Equals(other.Start) && End.Equals(other.End);

    public override bool Equals(object? obj) => obj is Range other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(Start, End);

    public static bool operator ==(Range left, Range right) => left.Equals(right);

    public static bool operator !=(Range left, Range right) => !left.Equals(right);
}

/// <summary>Describes a replacement of a document range with new text.</summary>
internal readonly struct TextEdit : IEquatable<TextEdit>, IComparable<TextEdit>
{
    private readonly string? _newText;

    /// <summary>Initializes an edit from the replaced range and replacement text.</summary>
    internal TextEdit(Range range, string newText)
    {
        Range = range;
        _newText = newText;
    }

    /// <summary>Gets the range of the document to replace.</summary>
    internal Range Range { get; init; }

    /// <summary>Gets the inserted text; deletion uses the empty string.</summary>
    internal string NewText
    {
        get => _newText ?? string.Empty;
        init => _newText = value;
    }

    /// <summary>Compares ranges first and then replacement text in UTF-8 byte order, matching Go string ordering.</summary>
    internal int Compare(TextEdit other)
    {
        int rangeComparison = Range.Compare(other.Range);
        return rangeComparison != 0 ? rangeComparison : ProtocolUtil.CompareUtf8Strings(NewText, other.NewText);
    }

    public int CompareTo(TextEdit other) => Compare(other);

    public bool Equals(TextEdit other) => Range.Equals(other.Range) && string.Equals(NewText, other.NewText, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is TextEdit other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(Range, StringComparer.Ordinal.GetHashCode(NewText));

    public static bool operator ==(TextEdit left, TextEdit right) => left.Equals(right);

    public static bool operator !=(TextEdit left, TextEdit right) => !left.Equals(right);
}

/// <summary>Describes a document location as a URI and a protocol range.</summary>
internal readonly struct Location : IEquatable<Location>
{
    /// <summary>Gets or inits the target document URI.</summary>
    internal DocumentUri Uri { get; init; }

    /// <summary>Gets or inits the range within the target document.</summary>
    internal Range Range { get; init; }

    public bool Equals(Location other) => Uri.Equals(other.Uri) && Range.Equals(other.Range);

    public override bool Equals(object? obj) => obj is Location other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(Uri, Range);

    public static bool operator ==(Location left, Location right) => left.Equals(right);

    public static bool operator !=(Location left, Location right) => !left.Equals(right);
}

/// <summary>Provides the free comparison helpers from the upstream lsproto utility file.</summary>
internal static class ProtocolUtil
{
    /// <summary>Compares two positions by line and then character.</summary>
    internal static int ComparePositions(Position pos, Position other) => pos.Compare(other);

    /// <summary>Compares two ranges by start and then end position.</summary>
    internal static int CompareRanges(Range range, Range other) => range.Compare(other);

    /// <summary>Compares unsigned 32-bit values with the sign behavior of Go cmp.Compare.</summary>
    internal static int CompareUInt32(uint left, uint right)
    {
        return left < right ? -1 : left > right ? 1 : 0;
    }

    /// <summary>Compares strings lexicographically by their UTF-8 byte sequences.</summary>
    internal static int CompareUtf8Strings(string left, string right)
    {
        byte[] leftBytes = Encoding.UTF8.GetBytes(left);
        byte[] rightBytes = Encoding.UTF8.GetBytes(right);
        int commonLength = Math.Min(leftBytes.Length, rightBytes.Length);
        for (int i = 0; i < commonLength; i++)
        {
            if (leftBytes[i] < rightBytes[i])
            {
                return -1;
            }

            if (leftBytes[i] > rightBytes[i])
            {
                return 1;
            }
        }

        return leftBytes.Length < rightBytes.Length ? -1 : leftBytes.Length > rightBytes.Length ? 1 : 0;
    }
}
