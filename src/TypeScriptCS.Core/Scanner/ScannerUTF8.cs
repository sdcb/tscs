// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/scanner and Go unicode/utf8 semantics.
// Apache-2.0 modifications for TypeScriptCS.

using System.Buffers;
using System.Text;
using System.Text.Unicode;

namespace TypeScriptCS.Scanner;

/// <summary>Provides byte-oriented UTF-8 helpers with Go-compatible decoding semantics.</summary>
internal static class ScannerUTF8
{
    internal const int RuneError = 0xFFFD;
    internal const int RuneSelf = 0x80;
    internal const int MaxRune = 0x10FFFF;

    private static readonly UTF8Encoding UTF8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false);

    /// <summary>
    /// Encodes text as UTF-8 bytes and replaces invalid UTF-16 sequences with U+FFFD.
    /// ASCII text is copied directly into an uninitialized right-sized byte array
    /// before falling back to the general encoder.
    /// </summary>
    internal static byte[] Encode(string text)
    {
        if (text.Length == 0)
        {
            return [];
        }

        if (Ascii.IsValid(text.AsSpan()))
        {
            byte[] ascii = GC.AllocateUninitializedArray<byte>(text.Length);
            OperationStatus status = Ascii.FromUtf16(text.AsSpan(), ascii, out int written);
            if (status == OperationStatus.Done && written == ascii.Length)
            {
                return ascii;
            }
        }

        return UTF8.GetBytes(text);
    }

    /// <summary>
    /// Decodes UTF-8 bytes using Go's one-byte invalid-sequence replacement convention.
    /// Valid UTF-8 avoids intermediate character buffers; invalid input retains the
    /// rune-by-rune Go replacement fallback.
    /// </summary>
    internal static string Decode(ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty)
        {
            return string.Empty;
        }

        if (Utf8.IsValid(bytes))
        {
            return UTF8.GetString(bytes);
        }

        StringBuilder result = new(bytes.Length);
        int pos = 0;
        while (pos < bytes.Length)
        {
            (int rune, int size) = DecodeRune(bytes[pos..]);
            AppendRune(result, rune);
            pos += size;
        }
        return result.ToString();
    }

    /// <summary>Appends a rune using Go's replacement behavior for invalid code points.</summary>
    internal static void AppendRune(StringBuilder builder, int rune)
    {
        if ((uint)rune <= 0xFFFF && !IsSurrogate(rune))
        {
            builder.Append((char)rune);
        }
        else if ((uint)rune <= MaxRune)
        {
            rune -= 0x10000;
            builder.Append((char)((rune >> 10) + 0xD800));
            builder.Append((char)((rune & 0x3FF) + 0xDC00));
        }
        else
        {
            builder.Append('\uFFFD');
        }
    }

    /// <summary>Converts one code point to a string with Go's invalid-rune replacement behavior.</summary>
    internal static string DecodeCodePoint(int rune)
    {
        if ((uint)rune <= 0xFFFF && !IsSurrogate(rune))
        {
            return ((char)rune).ToString();
        }
        if ((uint)rune <= MaxRune)
        {
            return char.ConvertFromUtf32(rune);
        }
        return "\uFFFD";
    }

    /// <summary>Decodes the first rune from bytes, matching Go's utf8.DecodeRune.</summary>
    internal static (int Rune, int Size) DecodeRune(ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty)
        {
            return (RuneError, 0);
        }

        int b0 = bytes[0];
        if (b0 < RuneSelf)
        {
            return (b0, 1);
        }
        if (b0 < 0xC2 || b0 > 0xF4)
        {
            return (RuneError, 1);
        }

        if (b0 < 0xE0)
        {
            if (bytes.Length < 2)
            {
                return (RuneError, 1);
            }
            int b1 = bytes[1];
            if (b1 < 0x80 || b1 > 0xBF)
            {
                return (RuneError, 1);
            }
            return (((b0 & 0x1F) << 6) | (b1 & 0x3F), 2);
        }

        if (b0 < 0xF0)
        {
            if (bytes.Length < 3)
            {
                return (RuneError, 1);
            }
            int b1 = bytes[1];
            int b2 = bytes[2];
            bool validSecond = b0 == 0xE0
                ? b1 >= 0xA0 && b1 <= 0xBF
                : b0 == 0xED
                    ? b1 >= 0x80 && b1 <= 0x9F
                    : b1 >= 0x80 && b1 <= 0xBF;
            if (!validSecond || b2 < 0x80 || b2 > 0xBF)
            {
                return (RuneError, 1);
            }
            return (((b0 & 0x0F) << 12) | ((b1 & 0x3F) << 6) | (b2 & 0x3F), 3);
        }

        if (bytes.Length < 4)
        {
            return (RuneError, 1);
        }
        {
            int b1 = bytes[1];
            int b2 = bytes[2];
            int b3 = bytes[3];
            bool validSecond = b0 == 0xF0
                ? b1 >= 0x90 && b1 <= 0xBF
                : b0 == 0xF4
                    ? b1 >= 0x80 && b1 <= 0x8F
                    : b1 >= 0x80 && b1 <= 0xBF;
            if (!validSecond || b2 < 0x80 || b2 > 0xBF || b3 < 0x80 || b3 > 0xBF)
            {
                return (RuneError, 1);
            }
            return (((b0 & 0x07) << 18) | ((b1 & 0x3F) << 12) | ((b2 & 0x3F) << 6) | (b3 & 0x3F), 4);
        }
    }

    /// <summary>Decodes the last rune from bytes, matching Go's utf8.DecodeLastRune.</summary>
    internal static (int Rune, int Size) DecodeLastRune(ReadOnlySpan<byte> bytes)
    {
        int end = bytes.Length;
        if (end == 0)
        {
            return (RuneError, 0);
        }

        int start = end - 1;
        int last = bytes[start];
        if (last < RuneSelf)
        {
            return (last, 1);
        }

        int limit = Math.Max(0, end - 4);
        for (start--; start >= limit; start--)
        {
            if ((bytes[start] & 0xC0) != 0x80)
            {
                break;
            }
        }
        if (start < 0)
        {
            start = 0;
        }

        (int rune, int size) = DecodeRune(bytes[start..end]);
        return start + size == end ? (rune, size) : (RuneError, 1);
    }

    /// <summary>Returns whether text starts with an ASCII literal.</summary>
    internal static bool StartsWithASCII(ReadOnlySpan<byte> bytes, string ascii)
    {
        if (bytes.Length < ascii.Length)
        {
            return false;
        }
        for (int i = 0; i < ascii.Length; i++)
        {
            if (bytes[i] != (byte)ascii[i])
            {
                return false;
            }
        }
        return true;
    }

    private static bool IsSurrogate(int rune)
    {
        return rune >= 0xD800 && rune <= 0xDFFF;
    }
}
