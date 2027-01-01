// Ported from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/tspath/path.go and internal/stringutil/compare.go.
// Copyright (c) Microsoft Corporation.
// Licensed under the Apache License, Version 2.0.
// Modified for TypeScriptCS: C# translation and explicit UTF-8 byte semantics
// independent of the host operating system and process culture.

using System.Buffers;
using System.Text;

namespace TypeScriptCS.TsPath;

/// <summary>
/// Host-independent text primitives for path processing. Go indexes strings by
/// UTF-8 bytes; these helpers preserve those byte offsets while public values
/// remain ordinary .NET strings.
/// </summary>
internal static class PathText
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public static int ByteLength(string value) => Encoding.UTF8.GetByteCount(value);

    public static byte[] ToUtf8(string value) => Encoding.UTF8.GetBytes(value);

    public static string FromUtf8(ReadOnlySpan<byte> value) => Encoding.UTF8.GetString(value);

    public static byte[] SliceBytes(byte[] value, int start, int end)
    {
        if (start == end)
        {
            return [];
        }

        var result = new byte[end - start];
        Buffer.BlockCopy(value, start, result, 0, end - start);
        return result;
    }

    public static byte[] ConcatBytes(byte[] first, ReadOnlySpan<byte> second)
    {
        if (second.IsEmpty)
        {
            return first;
        }

        var result = new byte[first.Length + second.Length];
        Buffer.BlockCopy(first, 0, result, 0, first.Length);
        second.CopyTo(result.AsSpan(first.Length));
        return result;
    }

    public static string SliceUtf8(string value, int startByte, int endByte)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        return Encoding.UTF8.GetString(bytes.AsSpan(startByte, endByte - startByte));
    }

    public static int CharIndexFromUtf8ByteOffset(string value, int byteOffset)
    {
        if (byteOffset == 0)
        {
            return 0;
        }

        var consumedBytes = 0;
        var charIndex = 0;
        foreach (var rune in value.EnumerateRunes())
        {
            if (consumedBytes == byteOffset)
            {
                return charIndex;
            }

            consumedBytes += rune.Utf8SequenceLength;
            charIndex += rune.Utf16SequenceLength;
        }

        if (consumedBytes == byteOffset)
        {
            return charIndex;
        }

        throw new ArgumentOutOfRangeException(nameof(byteOffset), "UTF-8 byte offset is not on a path character boundary.");
    }

    public static int IndexOfByte(ReadOnlySpan<byte> value, byte target, int start = 0)
    {
        for (var i = start; i < value.Length; i++)
        {
            if (value[i] == target)
            {
                return i;
            }
        }

        return -1;
    }

    public static int LastIndexOfByte(ReadOnlySpan<byte> value, byte target, int endExclusive = -1)
    {
        if (endExclusive < 0 || endExclusive > value.Length)
        {
            endExclusive = value.Length;
        }

        for (var i = endExclusive - 1; i >= 0; i--)
        {
            if (value[i] == target)
            {
                return i;
            }
        }

        return -1;
    }

    public static int ByteIndexOfByte(string value, byte target, int startByte = 0)
        => IndexOfByte(Encoding.UTF8.GetBytes(value), target, startByte);

    public static int ByteLastIndexOfByte(string value, byte target, int endByteExclusive = -1)
        => LastIndexOfByte(Encoding.UTF8.GetBytes(value), target, endByteExclusive);

    public static int ByteIndexOf(string value, ReadOnlySpan<byte> needle, int startByte = 0)
        => IndexOfBytes(Encoding.UTF8.GetBytes(value), needle, startByte);

    public static int IndexOfBytes(ReadOnlySpan<byte> haystack, ReadOnlySpan<byte> needle, int startByte = 0)
    {
        if (needle.IsEmpty)
        {
            return startByte <= haystack.Length ? startByte : -1;
        }

        var last = haystack.Length - needle.Length;
        for (var i = startByte; i <= last; i++)
        {
            if (haystack.Slice(i, needle.Length).SequenceEqual(needle))
            {
                return i;
            }
        }

        return -1;
    }

    public static int ByteLastIndexOf(string value, ReadOnlySpan<byte> needle, int endByteExclusive)
        => LastIndexOfBytes(Encoding.UTF8.GetBytes(value), needle, endByteExclusive);

    public static int LastIndexOfBytes(ReadOnlySpan<byte> haystack, ReadOnlySpan<byte> needle, int endByteExclusive)
    {
        if (needle.IsEmpty)
        {
            return Math.Min(endByteExclusive, haystack.Length);
        }

        var end = Math.Min(endByteExclusive, haystack.Length);
        for (var i = end - needle.Length; i >= 0; i--)
        {
            if (haystack.Slice(i, needle.Length).SequenceEqual(needle))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>
    /// Compares valid Unicode strings in UTF-8 byte lexicographic order, which
    /// is also Unicode scalar-value order. This differs from UTF-16 ordinal
    /// order for supplementary characters relative to BMP code points.
    /// </summary>
    public static int CompareOrdinal(string left, string right)
    {
        if (string.Equals(left, right, StringComparison.Ordinal))
        {
            return 0;
        }

        var leftRunes = left.EnumerateRunes();
        var rightRunes = right.EnumerateRunes();
        while (true)
        {
            var hasLeft = leftRunes.MoveNext();
            var hasRight = rightRunes.MoveNext();
            if (!hasLeft || !hasRight)
            {
                return hasLeft ? 1 : hasRight ? -1 : 0;
            }

            var leftValue = leftRunes.Current.Value;
            var rightValue = rightRunes.Current.Value;
            if (leftValue != rightValue)
            {
                return leftValue < rightValue ? -1 : 1;
            }
        }
    }

    /// <summary>Matches Go stringutil.CompareStringsCaseInsensitive.</summary>
    public static int CompareCaseInsensitive(string left, string right)
    {
        if (string.Equals(left, right, StringComparison.Ordinal))
        {
            return 0;
        }

        var leftRunes = left.EnumerateRunes();
        var rightRunes = right.EnumerateRunes();
        while (true)
        {
            var hasLeft = leftRunes.MoveNext();
            var hasRight = rightRunes.MoveNext();
            if (!hasLeft || !hasRight)
            {
                return hasLeft ? 1 : hasRight ? -1 : 0;
            }

            var leftLower = GoToLower(leftRunes.Current).Value;
            var rightLower = GoToLower(rightRunes.Current).Value;
            if (leftLower != rightLower)
            {
                return leftLower < rightLower ? -1 : 1;
            }
        }
    }

    /// <summary>Matches Go strings.EqualFold for valid Unicode scalar values.</summary>
    public static bool EqualsCaseInsensitive(string left, string right)
    {
        if (string.Equals(left, right, StringComparison.Ordinal))
        {
            return true;
        }

        var leftRunes = left.EnumerateRunes();
        var rightRunes = right.EnumerateRunes();
        while (true)
        {
            var hasLeft = leftRunes.MoveNext();
            var hasRight = rightRunes.MoveNext();
            if (!hasLeft || !hasRight)
            {
                return !hasLeft && !hasRight;
            }

            if (FoldKey(leftRunes.Current.Value) == FoldKey(rightRunes.Current.Value))
            {
                continue;
            }

            return false;
        }
    }

    /// <summary>Matches Go unicode.ToLower, whose simple mapping folds U+0130 to i.</summary>
    public static Rune GoToLower(Rune rune)
        => rune.Value == 0x0130 ? new Rune('i') : Rune.ToLowerInvariant(rune);

    /// <summary>
    /// Returns the minimum scalar value in the simple case-fold orbit. The
    /// .NET invariant single-rune upper/lower mappings provide the same simple
    /// fold closure as Go unicode.SimpleFold without Turkish locale effects.
    /// </summary>
    internal static int FoldKey(int value)
    {
        // Orbits where Go's SimpleFold table connects characters that the .NET
        // invariant single-rune mappings keep separate.
        switch (value)
        {
            case 0x0345:
            case 0x0399:
            case 0x03B9:
            case 0x1FBE:
                return 0x0345;
            case 0x00B5:
            case 0x039C:
            case 0x03BC:
                return 0x00B5;
            case 0x1C88:
            case 0xA64A:
            case 0xA64B:
                return 0x1C88;
        }

        while (true)
        {
            var rune = new Rune(value);
            var next = Math.Min(
                value,
                Math.Min(Rune.ToLowerInvariant(rune).Value, Rune.ToUpperInvariant(rune).Value));
            if (next == value)
            {
                return value;
            }

            value = next;
        }
    }

    public static bool EqualsNormalized(string left, string right) => string.Equals(left, right, StringComparison.Ordinal);

    public static string TrimRuneCount(string value, int runeCount)
    {
        var skipped = 0;
        var charIndex = 0;
        while (skipped < runeCount && charIndex < value.Length)
        {
            Rune.DecodeFromUtf16(value.AsSpan(charIndex), out _, out var consumed);
            charIndex += consumed;
            skipped++;
        }

        return charIndex == 0 ? value : value[charIndex..];
    }

    public static int RuneCount(string value)
    {
        var count = 0;
        foreach (var _ in value.EnumerateRunes())
        {
            count++;
        }

        return count;
    }

    public static string ToLowerAscii(string value)
    {
        var needsLowering = false;
        foreach (var ch in value)
        {
            if (ch is >= 'A' and <= 'Z')
            {
                needsLowering = true;
                break;
            }
        }

        if (!needsLowering)
        {
            return value;
        }

        return string.Create(value.Length, value, static (span, source) =>
        {
            for (var i = 0; i < source.Length; i++)
            {
                var ch = source[i];
                span[i] = ch is >= 'A' and <= 'Z' ? (char)(ch + ('a' - 'A')) : ch;
            }
        });
    }

    public static string HexEncode(ReadOnlySpan<byte> value) => Convert.ToHexString(value).ToLowerInvariant();

    public static bool TryHexDecode(string value, out byte[] bytes)
    {
        try
        {
            bytes = Convert.FromHexString(value);
            return true;
        }
        catch (FormatException)
        {
            bytes = [];
            return false;
        }
    }

    public static bool TryDecodeStrictUtf8(byte[] bytes, out string value)
    {
        try
        {
            value = StrictUtf8.GetString(bytes);
            return true;
        }
        catch (DecoderFallbackException)
        {
            value = string.Empty;
            return false;
        }
    }
}
