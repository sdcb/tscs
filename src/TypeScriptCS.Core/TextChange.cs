// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7), tsc/internal/core/textchange.go.
// Apache-2.0 modifications: translated from Go to C# for TypeScriptCS; string edits operate on UTF-8 byte offsets.

using System.Text;

namespace TypeScriptCS.Core;

/// <summary>Describes a replacement of a UTF-8 byte range with new text.</summary>
public readonly struct TextChange : IEquatable<TextChange>
{
    private readonly string? _newText;

    /// <summary>Initializes a change for the supplied range and replacement text.</summary>
    public TextChange(TextRange textRange, string newText)
    {
        TextRange = textRange;
        _newText = newText;
    }

    /// <summary>Gets the UTF-8 byte range replaced by this change.</summary>
    public TextRange TextRange { get; }

    /// <summary>Gets the replacement text; a default change has the empty string value.</summary>
    public string NewText => _newText ?? string.Empty;

    /// <summary>Gets the inclusive start offset promoted from the embedded range.</summary>
    public int Pos => TextRange.Pos;

    /// <summary>Gets the exclusive end offset promoted from the embedded range.</summary>
    public int End => TextRange.End;

    /// <summary>Returns the range length promoted from the embedded range.</summary>
    public int Len() => TextRange.Len();

    /// <summary>Returns the embedded range validity promoted from TextRange.</summary>
    public bool IsValid() => TextRange.IsValid();

    /// <summary>Tests half-open containment using the embedded range.</summary>
    public bool Contains(int pos) => TextRange.Contains(pos);

    /// <summary>Tests inclusive containment using the embedded range.</summary>
    public bool ContainsInclusive(int pos) => TextRange.ContainsInclusive(pos);

    /// <summary>Tests exclusive containment using the embedded range.</summary>
    public bool ContainsExclusive(int pos) => TextRange.ContainsExclusive(pos);

    /// <summary>Returns a range with a replaced start offset promoted from TextRange.</summary>
    public TextRange WithPos(int pos) => TextRange.WithPos(pos);

    /// <summary>Returns a range with a replaced end offset promoted from TextRange.</summary>
    public TextRange WithEnd(int end) => TextRange.WithEnd(end);

    /// <summary>Tests whether the embedded range is contained by another range.</summary>
    public bool ContainedBy(TextRange t2) => TextRange.ContainedBy(t2);

    /// <summary>Tests half-open overlap using the embedded range.</summary>
    public bool Overlaps(TextRange t2) => TextRange.Overlaps(t2);

    /// <summary>Tests touching or overlapping ranges using the embedded range.</summary>
    public bool Intersects(TextRange t2) => TextRange.Intersects(t2);

    /// <summary>Applies this change to text using UTF-8 byte offsets and returns the resulting string.</summary>
    public string ApplyTo(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        byte[] source = Encoding.UTF8.GetBytes(text);
        byte[] replacement = Encoding.UTF8.GetBytes(NewText);
        int pos = Pos;
        int end = End;

        ValidateSlice(source.Length, 0, pos);
        ValidateSlice(source.Length, end, source.Length);

        byte[] result = new byte[checked(pos + replacement.Length + (source.Length - end))];
        source.AsSpan(0, pos).CopyTo(result.AsSpan(0, pos));
        replacement.CopyTo(result.AsSpan(pos));
        source.AsSpan(end).CopyTo(result.AsSpan(pos + replacement.Length));

        return Encoding.UTF8.GetString(result);
    }

    /// <summary>Applies ordered, non-overlapping edits to text using UTF-8 byte offsets.</summary>
    public static string ApplyBulkEdits(string text, IReadOnlyList<TextChange> edits)
    {
        ArgumentNullException.ThrowIfNull(text);
        byte[] source = Encoding.UTF8.GetBytes(text);
        using MemoryStream builder = new(source.Length);
        int lastEnd = 0;
        if (edits is not null)
        {
            foreach (TextChange edit in edits)
            {
                int start = edit.Pos;
                if (start != lastEnd)
                {
                    WriteSlice(builder, source, lastEnd, start);
                }

                byte[] newText = Encoding.UTF8.GetBytes(edit.NewText);
                builder.Write(newText, 0, newText.Length);
                lastEnd = edit.End;
            }
        }

        WriteSlice(builder, source, lastEnd, source.Length);
        return Encoding.UTF8.GetString(builder.GetBuffer(), 0, checked((int)builder.Length));
    }

    private static void WriteSlice(MemoryStream builder, byte[] source, int low, int high)
    {
        ValidateSlice(source.Length, low, high);
        builder.Write(source, low, high - low);
    }

    private static void ValidateSlice(int length, int low, int high)
    {
        if (low < 0 || high < low || high > length)
        {
            throw new ArgumentOutOfRangeException(nameof(low), $"Slice bounds out of range [{low}:{high}] with length {length}.");
        }
    }

    public bool Equals(TextChange other) =>
        TextRange == other.TextRange && string.Equals(NewText, other.NewText, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is TextChange other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(TextRange, StringComparer.Ordinal.GetHashCode(NewText));

    public static bool operator ==(TextChange left, TextChange right) => left.Equals(right);

    public static bool operator !=(TextChange left, TextChange right) => !left.Equals(right);
}
