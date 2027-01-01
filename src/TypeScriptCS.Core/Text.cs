// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7), tsc/internal/core/text.go.
// Apache-2.0 modifications: translated from Go to C# for TypeScriptCS.

namespace TypeScriptCS.Core;

/// <summary>Represents a signed 32-bit byte offset in UTF-8 source text.</summary>
public readonly struct TextPos : IEquatable<TextPos>, IComparable<TextPos>
{
    private readonly int _value;

    /// <summary>Initializes a position with the supplied signed 32-bit value.</summary>
    public TextPos(int value)
    {
        _value = value;
    }

    /// <summary>Gets the signed 32-bit value of this position.</summary>
    public int Value => _value;

    /// <summary>Converts an integer to a position, matching the upstream defined integer conversion.</summary>
    public static explicit operator TextPos(int value) => new(value);

    /// <summary>Converts a position to its signed 32-bit integer value.</summary>
    public static explicit operator int(TextPos value) => value._value;

    /// <summary>Adds two positions using wrapping 32-bit arithmetic.</summary>
    public static TextPos operator +(TextPos left, TextPos right) => unchecked(new TextPos(left._value + right._value));

    /// <summary>Subtracts two positions using wrapping 32-bit arithmetic.</summary>
    public static TextPos operator -(TextPos left, TextPos right) => unchecked(new TextPos(left._value - right._value));

    public static bool operator ==(TextPos left, TextPos right) => left._value == right._value;

    public static bool operator !=(TextPos left, TextPos right) => left._value != right._value;

    public static bool operator <(TextPos left, TextPos right) => left._value < right._value;

    public static bool operator <=(TextPos left, TextPos right) => left._value <= right._value;

    public static bool operator >(TextPos left, TextPos right) => left._value > right._value;

    public static bool operator >=(TextPos left, TextPos right) => left._value >= right._value;

    public bool Equals(TextPos other) => _value == other._value;

    public override bool Equals(object? obj) => obj is TextPos other && Equals(other);

    public override int GetHashCode() => _value;

    public int CompareTo(TextPos other) => _value.CompareTo(other._value);
}

/// <summary>Represents a range of UTF-8 byte offsets, with inclusive start and exclusive end.</summary>
public readonly struct TextRange : IEquatable<TextRange>
{
    private readonly TextPos _pos;
    private readonly TextPos _end;

    /// <summary>Initializes a range from signed 32-bit start and end offsets.</summary>
    public TextRange(int pos, int end)
    {
        _pos = (TextPos)pos;
        _end = (TextPos)end;
    }

    /// <summary>Gets the inclusive start offset.</summary>
    public int Pos => _pos.Value;

    /// <summary>Gets the exclusive end offset.</summary>
    public int End => _end.Value;

    /// <summary>Creates a range from start and end offsets.</summary>
    public static TextRange NewTextRange(int pos, int end) => new(pos, end);

    /// <summary>Creates the upstream undefined range at offsets (-1, -1).</summary>
    public static TextRange UndefinedTextRange() => new(-1, -1);

    /// <summary>Returns the range length using the upstream 32-bit TextPos subtraction.</summary>
    public int Len() => unchecked(_end.Value - _pos.Value);

    /// <summary>Returns true when either endpoint is non-negative, matching the upstream predicate.</summary>
    public bool IsValid() => _pos.Value >= 0 || _end.Value >= 0;

    /// <summary>Returns true when the position is inside the half-open range.</summary>
    public bool Contains(int pos) => pos >= _pos.Value && pos < _end.Value;

    /// <summary>Returns true when the position lies within the closed range.</summary>
    public bool ContainsInclusive(int pos) => pos >= _pos.Value && pos <= _end.Value;

    /// <summary>Returns true when the position lies strictly between both endpoints.</summary>
    public bool ContainsExclusive(int pos) => _pos.Value < pos && pos < _end.Value;

    /// <summary>Returns a copy with the supplied start offset and the current end offset.</summary>
    public TextRange WithPos(int pos) => new(pos, _end.Value);

    /// <summary>Returns a copy with the current start offset and the supplied end offset.</summary>
    public TextRange WithEnd(int end) => new(_pos.Value, end);

    /// <summary>Returns true when this range is fully contained by the supplied range.</summary>
    public bool ContainedBy(TextRange t2) => t2._pos <= _pos && t2._end >= _end;

    /// <summary>Returns true when the half-open ranges overlap.</summary>
    public bool Overlaps(TextRange t2)
    {
        int start = Math.Max(_pos.Value, t2._pos.Value);
        int end = Math.Min(_end.Value, t2._end.Value);
        return start < end;
    }

    /// <summary>Returns true when the ranges overlap or touch, matching the upstream inclusive comparison.</summary>
    // Similar to Overlaps, but treats touching ranges as intersecting.
    // For example, [0, 5) intersects [5, 10).
    public bool Intersects(TextRange t2)
    {
        int start = Math.Max(_pos.Value, t2._pos.Value);
        int end = Math.Min(_end.Value, t2._end.Value);
        return start <= end;
    }

    /// <summary>Compares two ranges by start offset and then by end offset; differences outside the C# int range saturate while preserving the sign.</summary>
    public static int CompareTextRanges(TextRange r1, TextRange r2)
    {
        int c = CompareOffsets(r1._pos.Value, r2._pos.Value);
        if (c != 0)
        {
            return c;
        }

        return CompareOffsets(r1._end.Value, r2._end.Value);
    }

    private static int CompareOffsets(int left, int right)
    {
        long difference = (long)left - right;
        if (difference > int.MaxValue)
        {
            return int.MaxValue;
        }

        if (difference < int.MinValue)
        {
            return int.MinValue;
        }

        return (int)difference;
    }

    public bool Equals(TextRange other) => _pos == other._pos && _end == other._end;

    public override bool Equals(object? obj) => obj is TextRange other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(_pos, _end);

    public static bool operator ==(TextRange left, TextRange right) => left.Equals(right);

    public static bool operator !=(TextRange left, TextRange right) => !left.Equals(right);
}
