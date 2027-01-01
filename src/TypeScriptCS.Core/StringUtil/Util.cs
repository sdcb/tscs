// Derived from microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/stringutil/util.go.
// Modifications for TypeScriptCS: C# UTF-16 strings, UTF-8 byte widths, and
// C# member naming while preserving lone-surrogate behavior.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;
using System.Text;

namespace TypeScriptCS.StringUtil;

internal static partial class StringUtil
{
    private const int RuneError = 0xFFFD;
    private const int MaxRune = 0x10FFFF;
    private const byte SurrogateUTF8Lead = 0xED;
    private const int SurrogateUTF8LeadBits = 0xD000;
    private const byte UTF8ContMarker = 0x80;
    private const byte UTF8ContMax = 0xBF;
    private const byte UTF8ContMask = 0x3F;
    private const byte SurrogateUTF8Byte1Min = 0xA0;
    private const byte SurrogateUTF8Byte1Max = 0xBF;
    private const string UpperHex = "0123456789ABCDEF";

    /// <summary>
    /// Reports whether a code point is single-line whitespace or a line break.
    /// </summary>
    /// <param name="ch">The Unicode code point to test.</param>
    /// <returns><see langword="true"/> for whitespace-like code points.</returns>
    internal static bool IsWhiteSpaceLike(int ch)
    {
        return IsWhiteSpaceSingleLine(ch) || IsLineBreak(ch);
    }

    /// <summary>
    /// Reports whether a code point is ECMAScript single-line whitespace.
    /// </summary>
    /// <remarks>
    /// U+0085 NEXT LINE is included even though it is not an ECMAScript line
    /// terminator, matching the upstream implementation.
    /// </remarks>
    /// <param name="ch">The Unicode code point to test.</param>
    /// <returns><see langword="true"/> for single-line whitespace.</returns>
    internal static bool IsWhiteSpaceSingleLine(int ch)
    {
        switch (ch)
        {
            case ' ':
            case '\t':
            case '\v':
            case '\f':
            case 0x0085:
            case 0x00A0:
            case 0x1680:
            case 0x2000:
            case 0x2001:
            case 0x2002:
            case 0x2003:
            case 0x2004:
            case 0x2005:
            case 0x2006:
            case 0x2007:
            case 0x2008:
            case 0x2009:
            case 0x200A:
            case 0x200B:
            case 0x202F:
            case 0x205F:
            case 0x3000:
            case 0xFEFF:
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// Reports whether a code point is an ECMAScript line terminator.
    /// </summary>
    /// <param name="ch">The Unicode code point to test.</param>
    /// <returns><see langword="true"/> for LF, CR, LS, or PS.</returns>
    internal static bool IsLineBreak(int ch)
    {
        return ch == '\n' || ch == '\r' || ch == 0x2028 || ch == 0x2029;
    }

    /// <summary>
    /// Reports whether a string contains an ECMAScript line terminator.
    /// </summary>
    /// <param name="s">The string to search.</param>
    /// <returns><see langword="true"/> when a line terminator is present.</returns>
    internal static bool ContainsLineBreak(string s)
    {
        for (int i = 0; i < s.Length; i++)
        {
            if (IsLineBreak(s[i]))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>Reports whether a code point is an ASCII decimal digit.</summary>
    /// <param name="ch">The code point to test.</param>
    /// <returns><see langword="true"/> for U+0030 through U+0039.</returns>
    internal static bool IsDigit(int ch)
    {
        return ch >= '0' && ch <= '9';
    }

    /// <summary>Reports whether a code point is an ASCII octal digit.</summary>
    /// <param name="ch">The code point to test.</param>
    /// <returns><see langword="true"/> for U+0030 through U+0037.</returns>
    internal static bool IsOctalDigit(int ch)
    {
        return ch >= '0' && ch <= '7';
    }

    /// <summary>Reports whether a code point is an ASCII hexadecimal digit.</summary>
    /// <param name="ch">The code point to test.</param>
    /// <returns><see langword="true"/> for 0-9, A-F, or a-f.</returns>
    internal static bool IsHexDigit(int ch)
    {
        return ch >= '0' && ch <= '9' || ch >= 'A' && ch <= 'F' || ch >= 'a' && ch <= 'f';
    }

    /// <summary>Reports whether a code point is an ASCII letter.</summary>
    /// <param name="ch">The code point to test.</param>
    /// <returns><see langword="true"/> for A-Z or a-z.</returns>
    internal static bool IsASCIILetter(int ch)
    {
        return ch >= 'A' && ch <= 'Z' || ch >= 'a' && ch <= 'z';
    }

    /// <summary>
    /// Splits text at CR, LF, CRLF, LS, and PS boundaries using the upstream
    /// rule that recognizes only CR and LF in split-line mode.
    /// </summary>
    /// <param name="text">The text to split.</param>
    /// <returns>The non-trailing segments; an empty input returns an empty array.</returns>
    internal static string[] SplitLines(string text)
    {
        int lineBreakCount = 0;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '\n')
            {
                lineBreakCount++;
            }
        }

        List<string> lines = new List<string>(lineBreakCount + 1);
        int start = 0;
        int pos = 0;
        while (pos < text.Length)
        {
            switch (text[pos])
            {
                case '\r':
                    if (pos + 1 < text.Length && text[pos + 1] == '\n')
                    {
                        lines.Add(text.Substring(start, pos - start));
                        pos += 2;
                        start = pos;
                        continue;
                    }
                    goto case '\n';
                case '\n':
                    lines.Add(text.Substring(start, pos - start));
                    pos++;
                    start = pos;
                    continue;
                default:
                    pos++;
                    continue;
            }
        }
        if (start < text.Length)
        {
            lines.Add(text.Substring(start));
        }
        return lines.ToArray();
    }

    /// <summary>
    /// Infers the common indentation width in UTF-8 bytes from non-empty lines.
    /// </summary>
    /// <param name="lines">The lines to inspect.</param>
    /// <returns>The indentation byte count, or zero when no non-empty line exists.</returns>
    internal static int GuessIndentation(string[] lines)
    {
        const int MaxSmiX86 = 0x3fff_ffff;
        int indentation = MaxSmiX86;
        foreach (string line in lines)
        {
            if (line.Length == 0)
            {
                continue;
            }
            int charIndex = 0;
            int byteOffset = 0;
            while (charIndex < line.Length && byteOffset < indentation)
            {
                int ch = DecodeScalarRuneAt(line, charIndex, out int charCount, out int utf8Size);
                if (!IsWhiteSpaceLike(ch))
                {
                    break;
                }
                byteOffset += utf8Size;
                charIndex += charCount;
            }
            if (byteOffset < indentation)
            {
                indentation = byteOffset;
            }
            if (indentation == 0)
            {
                return 0;
            }
        }
        return indentation == MaxSmiX86 ? 0 : indentation;
    }

    /// <summary>
    /// Implements ECMAScript encodeURI over the UTF-8 bytes of a string.
    /// </summary>
    /// <param name="s">The string to encode.</param>
    /// <returns>The percent-encoded URI string with uppercase hexadecimal digits.</returns>
    internal static string EncodeURI(string s)
    {
        StringBuilder builder = new StringBuilder(s.Length);
        Span<byte> bytes = stackalloc byte[4];
        for (int i = 0; i < s.Length;)
        {
            int rune = DecodeJSStringRuneAt(s, i, out int charCount);
            int byteCount = GetRuneUTF8ByteCount(rune);
            if (byteCount == 1)
            {
                bytes[0] = (byte)rune;
            }
            else if (byteCount == 2)
            {
                bytes[0] = (byte)(0xC0 | (rune >> 6));
                bytes[1] = (byte)(0x80 | (rune & 0x3F));
            }
            else if (byteCount == 3)
            {
                bytes[0] = (byte)(0xE0 | (rune >> 12));
                bytes[1] = (byte)(0x80 | ((rune >> 6) & 0x3F));
                bytes[2] = (byte)(0x80 | (rune & 0x3F));
            }
            else
            {
                bytes[0] = (byte)(0xF0 | (rune >> 18));
                bytes[1] = (byte)(0x80 | ((rune >> 12) & 0x3F));
                bytes[2] = (byte)(0x80 | ((rune >> 6) & 0x3F));
                bytes[3] = (byte)(0x80 | (rune & 0x3F));
            }
            AppendEncodedURIBytes(builder, bytes.Slice(0, byteCount));
            i += charCount;
        }
        return builder.ToString();
    }

    private static void AppendEncodedURIBytes(StringBuilder builder, ReadOnlySpan<byte> bytes)
    {
        for (int i = 0; i < bytes.Length; i++)
        {
            byte value = bytes[i];
            if (!ShouldEscapeForEncodeURI(value))
            {
                builder.Append((char)value);
            }
            else
            {
                builder.Append('%');
                builder.Append(UpperHex[value >> 4]);
                builder.Append(UpperHex[value & 0x0F]);
            }
        }
    }

    private static bool ShouldEscapeForEncodeURI(byte b)
    {
        if (b >= 'A' && b <= 'Z' || b >= 'a' && b <= 'z' || b >= '0' && b <= '9')
        {
            return false;
        }

        switch (b)
        {
            case (byte)';':
            case (byte)'/':
            case (byte)'?':
            case (byte)':':
            case (byte)'@':
            case (byte)'&':
            case (byte)'=':
            case (byte)'+':
            case (byte)'$':
            case (byte)',':
            case (byte)'#':
            case (byte)'-':
            case (byte)'_':
            case (byte)'.':
            case (byte)'!':
            case (byte)'~':
            case (byte)'*':
            case (byte)'\'':
            case (byte)'(':
            case (byte)')':
                return false;
            default:
                return true;
        }
    }

    private static int GetByteOrderMarkLength(string text)
    {
        // .NET strings represent a decoded UTF-8/UTF-16 BOM as U+FEFF.
        // Returning the upstream UTF-8 BOM width keeps the numeric contract.
        if (text.Length >= 1 && text[0] == '\uFEFF')
        {
            return 3;
        }
        return 0;
    }

    /// <summary>Removes a leading byte-order mark from a string.</summary>
    /// <param name="text">The input text.</param>
    /// <returns>The text without a leading U+FEFF, or the original string.</returns>
    internal static string RemoveByteOrderMark(string text)
    {
        int length = GetByteOrderMarkLength(text);
        if (length > 0)
        {
            return text.Substring(1);
        }
        return text;
    }

    /// <summary>Prepends a UTF-8 byte-order mark when no mark is present.</summary>
    /// <param name="text">The input text.</param>
    /// <returns>The text with a leading U+FEFF when it did not already have one.</returns>
    internal static string AddUTF8ByteOrderMark(string text)
    {
        if (GetByteOrderMarkLength(text) == 0)
        {
            return "\uFEFF" + text;
        }
        return text;
    }

    /// <summary>Removes matching single, double, or backtick quotes from a name.</summary>
    /// <param name="name">The possibly quoted name.</param>
    /// <returns>The name without one matching outer quote pair.</returns>
    internal static string StripQuotes(string name)
    {
        if (name.Length < 2)
        {
            return name;
        }
        int firstChar = DecodeScalarRuneAt(name, 0, out _, out _);
        int lastChar = DecodeScalarRuneBefore(name, name.Length, out _);
        if (firstChar == lastChar && (firstChar == '\'' || firstChar == '"' || firstChar == '`'))
        {
            return name.Substring(1, name.Length - 2);
        }
        return name;
    }

    private static string MatchSlashReplacer(string value)
    {
        return value.Substring(1);
    }

    /// <summary>Strips matching outer quotes and removes backslash escapes.</summary>
    /// <param name="str">The quoted or unquoted string.</param>
    /// <returns>The unquoted string with each backslash removed before a non-LF rune.</returns>
    internal static string UnquoteString(string str)
    {
        string inner = StripQuotes(str);
        int slash = inner.IndexOf('\\');
        if (slash < 0)
        {
            return inner;
        }

        StringBuilder builder = new StringBuilder(inner.Length);
        for (int i = 0; i < inner.Length;)
        {
            if (inner[i] == '\\' && i + 1 < inner.Length && inner[i + 1] != '\n')
            {
                builder.Append(MatchSlashReplacer(inner.Substring(i, 2)));
                i += 2;
            }
            else
            {
                builder.Append(inner[i]);
                i++;
            }
        }
        return builder.ToString();
    }

    /// <summary>Lower-cases the first Unicode scalar of a string using simple mapping.</summary>
    /// <param name="str">The string to convert.</param>
    /// <returns>The input with its first rune lower-cased.</returns>
    internal static string LowerFirstChar(string str)
    {
        if (str.Length == 0)
        {
            return str;
        }
        int rune = DecodeScalarRuneAt(str, 0, out int charCount, out _);
        int lower = GoToLowerRune(rune);
        StringBuilder builder = new StringBuilder(str.Length);
        AppendRune(builder, lower);
        builder.Append(str, charCount, str.Length - charCount);
        return builder.ToString();
    }

    /// <summary>Truncates a string after a maximum number of Unicode runes.</summary>
    /// <param name="str">The string to truncate.</param>
    /// <param name="maxLength">The maximum number of runes to retain.</param>
    /// <returns>The truncated string, or the original instance when no truncation is needed.</returns>
    internal static string TruncateByRunes(string str, int maxLength)
    {
        if (GetUTF8ByteLength(str) < maxLength)
        {
            return str;
        }
        if (maxLength <= 0)
        {
            return string.Empty;
        }
        int runeCount = 0;
        for (int i = 0; i < str.Length;)
        {
            runeCount++;
            if (runeCount > maxLength)
            {
                return str.Substring(0, i);
            }
            DecodeJSStringRuneAt(str, i, out int charCount);
            i += charCount;
        }
        return str;
    }

    /// <summary>The first code point in the low half of the UTF-16 surrogate range.</summary>
    internal const int SurrogateLowStart = 0xDC00;

    /// <summary>Reports whether a code point is a high UTF-16 surrogate.</summary>
    /// <param name="ch">The code point to test.</param>
    /// <returns><see langword="true"/> for U+D800 through U+DBFF.</returns>
    internal static bool IsHighSurrogate(int ch)
    {
        return IsSurrogate(ch) && ch < SurrogateLowStart;
    }

    /// <summary>Reports whether a code point is a low UTF-16 surrogate.</summary>
    /// <param name="ch">The code point to test.</param>
    /// <returns><see langword="true"/> for U+DC00 through U+DFFF.</returns>
    internal static bool IsLowSurrogate(int ch)
    {
        return IsSurrogate(ch) && ch >= SurrogateLowStart;
    }

    /// <summary>Reports whether a code point is in the UTF-16 surrogate range.</summary>
    /// <param name="ch">The code point to test.</param>
    /// <returns><see langword="true"/> for U+D800 through U+DFFF.</returns>
    internal static bool IsSurrogate(int ch)
    {
        return ch >= 0xD800 && ch <= 0xDFFF;
    }

    /// <summary>Combines a valid surrogate pair into a Unicode code point.</summary>
    /// <param name="high">The high surrogate.</param>
    /// <param name="low">The low surrogate.</param>
    /// <returns>The combined scalar, or U+FFFD when either input is invalid.</returns>
    internal static int SurrogatePairToCodePoint(int high, int low)
    {
        if (!IsHighSurrogate(high) || !IsLowSurrogate(low))
        {
            return RuneError;
        }
        return 0x10000 + ((high - 0xD800) << 10) + (low - 0xDC00);
    }

    /// <summary>Converts a supplementary code point to a UTF-16 surrogate pair.</summary>
    /// <param name="ch">The code point to convert.</param>
    /// <param name="high">Receives the high surrogate, or U+FFFD when invalid.</param>
    /// <param name="low">Receives the low surrogate, or U+FFFD when invalid.</param>
    internal static void CodePointToSurrogatePair(int ch, out int high, out int low)
    {
        if (ch < 0x10000 || ch > MaxRune)
        {
            high = RuneError;
            low = RuneError;
            return;
        }
        int value = ch - 0x10000;
        high = 0xD800 + (value >> 10);
        low = 0xDC00 + (value & 0x3FF);
    }

    /// <summary>Converts a supplementary code point to a UTF-16 surrogate pair.</summary>
    /// <param name="ch">The code point to convert.</param>
    /// <returns>The high and low surrogates, or two U+FFFD values when invalid.</returns>
    internal static (int High, int Low) CodePointToSurrogatePair(int ch)
    {
        CodePointToSurrogatePair(ch, out int high, out int low);
        return (high, low);
    }

    /// <summary>Encodes a rune as a JavaScript string value.</summary>
    /// <param name="ch">The Unicode code point to encode.</param>
    /// <returns>
    /// A C# string containing the scalar, a lone UTF-16 surrogate, or U+FFFD for an
    /// invalid code point.
    /// </returns>
    internal static string EncodeJSStringRune(int ch)
    {
        if (IsSurrogate(ch))
        {
            return new string((char)ch, 1);
        }
        if (ch < 0 || ch > MaxRune)
        {
            return "\uFFFD";
        }
        if (ch < 0x10000)
        {
            return new string((char)ch, 1);
        }
        CodePointToSurrogatePair(ch, out int high, out int low);
        return new string(new[] { (char)high, (char)low });
    }

    /// <summary>Decodes the leading JavaScript rune from a C# string.</summary>
    /// <param name="s">The string whose leading rune is decoded.</param>
    /// <param name="size">Receives the rune's UTF-8/WTF-8 byte width, or zero for empty input.</param>
    /// <returns>The decoded code point, preserving lone surrogates and returning U+FFFD when empty.</returns>
    internal static int DecodeJSStringRune(string s, out int size)
    {
        if (s.Length == 0)
        {
            size = 0;
            return RuneError;
        }
        int rune = DecodeJSStringRuneAt(s, 0, out _);
        size = GetRuneUTF8ByteCount(rune);
        return rune;
    }

    /// <summary>Decodes the leading JavaScript rune and its UTF-8/WTF-8 byte width.</summary>
    /// <param name="s">The string whose leading rune is decoded.</param>
    /// <returns>A tuple containing the code point and byte width.</returns>
    internal static (int Rune, int Size) DecodeJSStringRune(string s)
    {
        int rune = DecodeJSStringRune(s, out int size);
        return (rune, size);
    }

    /// <summary>Decodes the leading JavaScript rune from WTF-8 bytes.</summary>
    /// <param name="s">The byte span to decode.</param>
    /// <param name="size">Receives the consumed byte count, or zero for empty input.</param>
    /// <returns>The decoded code point, including the three-byte lone-surrogate sentinel.</returns>
    internal static int DecodeJSStringRune(ReadOnlySpan<byte> s, out int size)
    {
        if (s.Length >= 3 &&
            s[0] == SurrogateUTF8Lead &&
            s[1] >= SurrogateUTF8Byte1Min && s[1] <= SurrogateUTF8Byte1Max &&
            s[2] >= UTF8ContMarker && s[2] <= UTF8ContMax)
        {
            size = 3;
            return SurrogateUTF8LeadBits | (s[1] & UTF8ContMask) << 6 | (s[2] & UTF8ContMask);
        }
        return DecodeUTF8Bytes(s, out size);
    }

    /// <summary>Decodes the leading JavaScript rune and its consumed byte count.</summary>
    /// <param name="s">The WTF-8 byte span to decode.</param>
    /// <returns>A tuple containing the code point and consumed byte count.</returns>
    internal static (int Rune, int Size) DecodeJSStringRune(ReadOnlySpan<byte> s)
    {
        int rune = DecodeJSStringRune(s, out int size);
        return (rune, size);
    }

    /// <summary>
    /// Canonicalizes adjacent UTF-16 surrogate pairs in a JavaScript string value.
    /// </summary>
    /// <remarks>
    /// .NET strings already store a valid supplementary scalar as adjacent UTF-16
    /// surrogates, so the canonical string value is the same. Lone surrogates are
    /// copied unchanged, matching the upstream byte-level contract.
    /// </remarks>
    /// <param name="s">The string to canonicalize.</param>
    /// <returns>The canonical string, or the original instance when no surrogates occur.</returns>
    internal static string CombineSurrogatePairs(string s)
    {
        bool hasSurrogate = false;
        for (int i = 0; i < s.Length; i++)
        {
            if (IsSurrogate(s[i]))
            {
                hasSurrogate = true;
                break;
            }
        }
        if (!hasSurrogate)
        {
            return s;
        }

        StringBuilder builder = new StringBuilder(s.Length);
        for (int i = 0; i < s.Length;)
        {
            int rune = DecodeJSStringRuneAt(s, i, out int charCount);
            if (charCount == 2)
            {
                AppendRune(builder, rune);
            }
            else
            {
                builder.Append((char)rune);
            }
            i += charCount;
        }
        return builder.ToString();
    }

    private static int DecodeJSStringRuneAt(string s, int charOffset, out int charCount)
    {
        char first = s[charOffset];
        if (IsHighSurrogate(first) && charOffset + 1 < s.Length && IsLowSurrogate(s[charOffset + 1]))
        {
            charCount = 2;
            return 0x10000 + ((first - 0xD800) << 10) + (s[charOffset + 1] - 0xDC00);
        }
        charCount = 1;
        return first;
    }

    private static int DecodeScalarRuneAt(string s, int charOffset, out int charCount, out int utf8Size)
    {
        int rune = DecodeJSStringRuneAt(s, charOffset, out charCount);
        if (IsSurrogate(rune))
        {
            // Go's UTF-8 decoder treats each invalid encoded surrogate byte as
            // RuneError with size one; an unpaired UTF-16 code unit maps likewise.
            utf8Size = 1;
            return RuneError;
        }
        utf8Size = GetRuneUTF8ByteCount(rune);
        return rune;
    }

    private static int DecodeScalarRuneBefore(string s, int endExclusive, out int charCount)
    {
        if (endExclusive >= 2 && IsHighSurrogate(s[endExclusive - 2]) && IsLowSurrogate(s[endExclusive - 1]))
        {
            charCount = 2;
            return 0x10000 + ((s[endExclusive - 2] - 0xD800) << 10) + (s[endExclusive - 1] - 0xDC00);
        }
        charCount = 1;
        int rune = s[endExclusive - 1];
        return IsSurrogate(rune) ? RuneError : rune;
    }

    private static int GetRuneUTF8ByteCount(int rune)
    {
        if (IsSurrogate(rune))
        {
            return 3;
        }
        if (rune < 0x80)
        {
            return 1;
        }
        if (rune < 0x800)
        {
            return 2;
        }
        if (rune < 0x10000)
        {
            return 3;
        }
        return 4;
    }

    private static long GetUTF8ByteLength(string s)
    {
        long length = 0;
        for (int i = 0; i < s.Length;)
        {
            int rune = DecodeJSStringRuneAt(s, i, out int charCount);
            length += GetRuneUTF8ByteCount(rune);
            i += charCount;
        }
        return length;
    }

    private static byte[] EncodeUTF8Bytes(string s)
    {
        byte[] bytes = new byte[checked((int)GetUTF8ByteLength(s))];
        int offset = 0;
        for (int i = 0; i < s.Length;)
        {
            int rune = DecodeJSStringRuneAt(s, i, out int charCount);
            int byteCount = GetRuneUTF8ByteCount(rune);
            if (byteCount == 1)
            {
                bytes[offset] = (byte)rune;
            }
            else if (byteCount == 2)
            {
                bytes[offset] = (byte)(0xC0 | (rune >> 6));
                bytes[offset + 1] = (byte)(0x80 | (rune & 0x3F));
            }
            else if (byteCount == 3)
            {
                bytes[offset] = (byte)(0xE0 | (rune >> 12));
                bytes[offset + 1] = (byte)(0x80 | ((rune >> 6) & 0x3F));
                bytes[offset + 2] = (byte)(0x80 | (rune & 0x3F));
            }
            else
            {
                bytes[offset] = (byte)(0xF0 | (rune >> 18));
                bytes[offset + 1] = (byte)(0x80 | ((rune >> 12) & 0x3F));
                bytes[offset + 2] = (byte)(0x80 | ((rune >> 6) & 0x3F));
                bytes[offset + 3] = (byte)(0x80 | (rune & 0x3F));
            }
            offset += byteCount;
            i += charCount;
        }
        return bytes;
    }

    private static void AppendRune(StringBuilder builder, int rune)
    {
        if (rune < 0x10000)
        {
            builder.Append((char)rune);
            return;
        }
        CodePointToSurrogatePair(rune, out int high, out int low);
        builder.Append((char)high);
        builder.Append((char)low);
    }

    private static bool IsUTF8Continuation(byte value)
    {
        return (value & 0xC0) == 0x80;
    }

    private static int DecodeUTF8Bytes(ReadOnlySpan<byte> s, out int size)
    {
        if (s.Length == 0)
        {
            size = 0;
            return RuneError;
        }

        byte b0 = s[0];
        if (b0 < 0x80)
        {
            size = 1;
            return b0;
        }
        if (b0 >= 0xC2 && b0 <= 0xDF)
        {
            if (s.Length >= 2 && IsUTF8Continuation(s[1]))
            {
                size = 2;
                return ((b0 & 0x1F) << 6) | (s[1] & 0x3F);
            }
            size = 1;
            return RuneError;
        }
        if (b0 >= 0xE0 && b0 <= 0xEF)
        {
            if (s.Length >= 3 && IsUTF8Continuation(s[1]) && IsUTF8Continuation(s[2]) &&
                !(b0 == 0xE0 && s[1] < 0xA0) && !(b0 == 0xED && s[1] >= 0xA0))
            {
                size = 3;
                return ((b0 & 0x0F) << 12) | ((s[1] & 0x3F) << 6) | (s[2] & 0x3F);
            }
            size = 1;
            return RuneError;
        }
        if (b0 >= 0xF0 && b0 <= 0xF4)
        {
            if (s.Length >= 4 && IsUTF8Continuation(s[1]) && IsUTF8Continuation(s[2]) && IsUTF8Continuation(s[3]) &&
                !(b0 == 0xF0 && s[1] < 0x90) && !(b0 == 0xF4 && s[1] > 0x8F))
            {
                size = 4;
                return ((b0 & 0x07) << 18) | ((s[1] & 0x3F) << 12) | ((s[2] & 0x3F) << 6) | (s[3] & 0x3F);
            }
            size = 1;
            return RuneError;
        }
        size = 1;
        return RuneError;
    }
}
