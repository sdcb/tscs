// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/printer/{textwriter.go,singlelinestringwriter.go,utilities.go}.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: provides C# UTF-16-to-WTF-8 width and rune decoding helpers used by the writer ports.

namespace TypeScriptCS.Printer.Writer;

/// <summary>Decodes C# strings with the UTF-8/WTF-8 byte-width conventions used by the Go compiler.</summary>
internal static class JsStringEncoding
{
    /// <summary>Returns whether <paramref name="ch"/> is a high UTF-16 surrogate.</summary>
    internal static bool IsHighSurrogate(char ch) => ch >= 0xD800 && ch <= 0xDBFF;

    /// <summary>Returns whether <paramref name="ch"/> is a low UTF-16 surrogate.</summary>
    internal static bool IsLowSurrogate(char ch) => ch >= 0xDC00 && ch <= 0xDFFF;

    /// <summary>Returns whether <paramref name="ch"/> is either half of a UTF-16 surrogate pair.</summary>
    internal static bool IsSurrogate(char ch) => ch >= 0xD800 && ch <= 0xDFFF;

    /// <summary>
    /// Decodes the JavaScript rune starting at <paramref name="index"/> and returns its
    /// WTF-8 byte width. A lone surrogate is treated as the three-byte sentinel used by Go.
    /// </summary>
    internal static int DecodeRune(string s, int index, out int charCount, out int byteCount)
    {
        char first = s[index];
        if (IsHighSurrogate(first) && index + 1 < s.Length && IsLowSurrogate(s[index + 1]))
        {
            charCount = 2;
            byteCount = 4;
            return 0x10000 + ((first - 0xD800) << 10) + (s[index + 1] - 0xDC00);
        }

        charCount = 1;
        if (first < 0x80)
        {
            byteCount = 1;
        }
        else if (first < 0x800)
        {
            byteCount = 2;
        }
        else
        {
            // Unpaired surrogates use the three-byte WTF-8 sentinel width in the Go string model.
            byteCount = 3;
        }

        return first;
    }

    /// <summary>Returns the UTF-8/WTF-8 byte length of a C# string.</summary>
    internal static int GetByteLength(string s)
    {
        int byteLength = 0;
        for (int index = 0; index < s.Length;)
        {
            DecodeRune(s, index, out int charCount, out int byteCount);
            byteLength = checked(byteLength + byteCount);
            index += charCount;
        }

        return byteLength;
    }
}
