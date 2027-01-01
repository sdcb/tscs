// Derived from microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/stringutil/js_case.go.
// Modifications for TypeScriptCS: C# UTF-16 strings and UTF-8 byte widths.
// Licensed under the Apache License, Version 2.0.

using System.Text;

namespace TypeScriptCS.StringUtil;

internal static partial class StringUtil
{
    /// <summary>
    /// Converts a JavaScript string value to lower case using the locale-insensitive
    /// ECMAScript mapping, including the context-sensitive Final_Sigma mapping.
    /// </summary>
    /// <param name="str">The string to convert.</param>
    /// <returns>The lower-cased string. Lone UTF-16 surrogates are preserved.</returns>
    internal static string ToLowerJS(string str)
    {
        (string ascii, bool succeeded) = ToLowerASCII(str);
        if (succeeded)
        {
            return ascii;
        }

        StringBuilder builder = new StringBuilder(str.Length);
        // Tracks whether the most recent non-Case_Ignorable code point is cased,
        // mirroring the backward half of the Final_Sigma context without rescanning.
        bool casedBefore = false;
        for (int i = 0; i < str.Length;)
        {
            int rune = DecodeJSStringRuneAt(str, i, out int charCount);
            i += charCount;
            if (IsSurrogate(rune))
            {
                builder.Append((char)rune);
            }
            else if (SpecialCasingMappings.TryGetValue(rune, out SpecialCasingMapping mapping))
            {
                if (mapping.Condition == SpecialCasingCondition.FinalSigma && IsFinalSigmaContext(casedBefore, str, i))
                {
                    builder.Append(mapping.ConditionalLower);
                }
                else
                {
                    builder.Append(mapping.Lower);
                }
            }
            else
            {
                AppendRune(builder, rune);
            }

            if (!IsUnicodeCaseIgnorable(rune))
            {
                casedBefore = IsSigmaCased(rune);
            }
        }
        return builder.ToString();
    }

    /// <summary>
    /// Converts a JavaScript string value to upper case using the locale-insensitive
    /// ECMAScript mapping, including unconditional multi-code-point expansions.
    /// </summary>
    /// <param name="str">The string to convert.</param>
    /// <returns>The upper-cased string. Lone UTF-16 surrogates are preserved.</returns>
    internal static string ToUpperJS(string str)
    {
        (string ascii, bool succeeded) = ToUpperASCII(str);
        if (succeeded)
        {
            return ascii;
        }

        StringBuilder builder = new StringBuilder(str.Length);
        for (int i = 0; i < str.Length;)
        {
            int rune = DecodeJSStringRuneAt(str, i, out int charCount);
            if (IsSurrogate(rune))
            {
                builder.Append((char)rune);
            }
            else if (SpecialCasingMappings.TryGetValue(rune, out SpecialCasingMapping mapping))
            {
                builder.Append(mapping.Upper);
            }
            else
            {
                AppendRune(builder, rune);
            }
            i += charCount;
        }
        return builder.ToString();
    }

    private static (string Value, bool Ok) ToLowerASCII(string str)
    {
        bool needsMapping = false;
        for (int i = 0; i < str.Length; i++)
        {
            char ch = str[i];
            if (ch >= 0x80)
            {
                return (string.Empty, false);
            }
            needsMapping = needsMapping || ('A' <= ch && ch <= 'Z');
        }
        if (!needsMapping)
        {
            return (str, true);
        }

        char[] buffer = str.ToCharArray();
        for (int i = 0; i < buffer.Length; i++)
        {
            char ch = buffer[i];
            if ('A' <= ch && ch <= 'Z')
            {
                buffer[i] = (char)(ch + ('a' - 'A'));
            }
        }
        return (new string(buffer), true);
    }

    private static (string Value, bool Ok) ToUpperASCII(string str)
    {
        bool needsMapping = false;
        for (int i = 0; i < str.Length; i++)
        {
            char ch = str[i];
            if (ch >= 0x80)
            {
                return (string.Empty, false);
            }
            needsMapping = needsMapping || ('a' <= ch && ch <= 'z');
        }
        if (!needsMapping)
        {
            return (str, true);
        }

        char[] buffer = str.ToCharArray();
        for (int i = 0; i < buffer.Length; i++)
        {
            char ch = buffer[i];
            if ('a' <= ch && ch <= 'z')
            {
                buffer[i] = (char)(ch - ('a' - 'A'));
            }
        }
        return (new string(buffer), true);
    }

    // Final_Sigma requires a cased code point before the sigma and no cased code
    // point after it once Case_Ignorable code points are skipped. charOffset is
    // the UTF-16 index immediately following the sigma.
    private static bool IsFinalSigmaContext(bool casedBefore, string str, int charOffset)
    {
        return casedBefore && !HasSigmaCasedAfter(str, charOffset);
    }

    private static bool HasSigmaCasedAfter(string str, int charOffset)
    {
        for (int i = charOffset; i < str.Length;)
        {
            int rune = DecodeJSStringRuneAt(str, i, out int charCount);
            i += charCount;
            if (IsUnicodeCaseIgnorable(rune))
            {
                continue;
            }
            return IsSigmaCased(rune);
        }
        return false;
    }

    private static bool IsSigmaCased(int rune)
    {
        return IsInUnicodeRangeTable(UnicodeCasedRanges, rune);
    }

    private static bool IsUnicodeCaseIgnorable(int rune)
    {
        return IsInUnicodeRangeTable(UnicodeCaseIgnorableRanges, rune);
    }
}
