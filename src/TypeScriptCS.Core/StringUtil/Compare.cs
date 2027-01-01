// Derived from microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/stringutil/compare.go and Go's unicode.SimpleFold tables.
// Modifications for TypeScriptCS: UTF-16 decoding, UTF-8 byte-order comparison,
// and explicit C# delegates while preserving Go string comparison semantics.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;
using System.Text;

namespace TypeScriptCS.StringUtil;

/// <summary>Result of comparing two strings in UTF-8 byte order.</summary>
internal enum Comparison : int
{
    /// <summary>The first string sorts before the second string.</summary>
    LessThan = -1,

    /// <summary>The two strings compare equal.</summary>
    Equal = 0,

    /// <summary>The first string sorts after the second string.</summary>
    GreaterThan = 1,
}

internal static partial class StringUtil
{
    // Exceptions to the regular one-rune lower/upper mapping in Go's
    // unicode.SimpleFold. Values are identical for Unicode 15.0 and 15.1.
    private static readonly Dictionary<int, int> CaseOrbit = new Dictionary<int, int>
    {
        [0x004B] = 0x006B,
        [0x0053] = 0x0073,
        [0x006B] = 0x212A,
        [0x0073] = 0x017F,
        [0x00B5] = 0x039C,
        [0x00C5] = 0x00E5,
        [0x00DF] = 0x1E9E,
        [0x00E5] = 0x212B,
        [0x0130] = 0x0130,
        [0x0131] = 0x0131,
        [0x017F] = 0x0053,
        [0x01C4] = 0x01C5,
        [0x01C5] = 0x01C6,
        [0x01C6] = 0x01C4,
        [0x01C7] = 0x01C8,
        [0x01C8] = 0x01C9,
        [0x01C9] = 0x01C7,
        [0x01CA] = 0x01CB,
        [0x01CB] = 0x01CC,
        [0x01CC] = 0x01CA,
        [0x01F1] = 0x01F2,
        [0x01F2] = 0x01F3,
        [0x01F3] = 0x01F1,
        [0x0345] = 0x0399,
        [0x0392] = 0x03B2,
        [0x0395] = 0x03B5,
        [0x0398] = 0x03B8,
        [0x0399] = 0x03B9,
        [0x039A] = 0x03BA,
        [0x039C] = 0x03BC,
        [0x03A0] = 0x03C0,
        [0x03A1] = 0x03C1,
        [0x03A3] = 0x03C2,
        [0x03A6] = 0x03C6,
        [0x03A9] = 0x03C9,
        [0x03B2] = 0x03D0,
        [0x03B5] = 0x03F5,
        [0x03B8] = 0x03D1,
        [0x03B9] = 0x1FBE,
        [0x03BA] = 0x03F0,
        [0x03BC] = 0x00B5,
        [0x03C0] = 0x03D6,
        [0x03C1] = 0x03F1,
        [0x03C2] = 0x03C3,
        [0x03C3] = 0x03A3,
        [0x03C6] = 0x03D5,
        [0x03C9] = 0x2126,
        [0x03D0] = 0x0392,
        [0x03D1] = 0x03F4,
        [0x03D5] = 0x03A6,
        [0x03D6] = 0x03A0,
        [0x03F0] = 0x039A,
        [0x03F1] = 0x03A1,
        [0x03F4] = 0x0398,
        [0x03F5] = 0x0395,
        [0x0412] = 0x0432,
        [0x0414] = 0x0434,
        [0x041E] = 0x043E,
        [0x0421] = 0x0441,
        [0x0422] = 0x0442,
        [0x042A] = 0x044A,
        [0x0432] = 0x1C80,
        [0x0434] = 0x1C81,
        [0x043E] = 0x1C82,
        [0x0441] = 0x1C83,
        [0x0442] = 0x1C84,
        [0x044A] = 0x1C86,
        [0x0462] = 0x0463,
        [0x0463] = 0x1C87,
        [0x1C80] = 0x0412,
        [0x1C81] = 0x0414,
        [0x1C82] = 0x041E,
        [0x1C83] = 0x0421,
        [0x1C84] = 0x1C85,
        [0x1C85] = 0x0422,
        [0x1C86] = 0x042A,
        [0x1C87] = 0x0462,
        [0x1C88] = 0xA64A,
        [0x1E60] = 0x1E61,
        [0x1E61] = 0x1E9B,
        [0x1E9B] = 0x1E60,
        [0x1E9E] = 0x00DF,
        [0x1FBE] = 0x0345,
        [0x2126] = 0x03A9,
        [0x212A] = 0x004B,
        [0x212B] = 0x00C5,
        [0xA64A] = 0xA64B,
        [0xA64B] = 0x1C88,
    };

    /// <summary>Compares two strings using simple Unicode case folding.</summary>
    /// <param name="a">The first string.</param>
    /// <param name="b">The second string.</param>
    /// <returns><see langword="true"/> when the strings are equal under simple case folding.</returns>
    internal static bool EquateStringCaseInsensitive(string a, string b)
    {
        return EqualsFold(a, b);
    }

    /// <summary>Compares two strings for ordinal equality.</summary>
    /// <param name="a">The first string.</param>
    /// <param name="b">The second string.</param>
    /// <returns><see langword="true"/> when both strings have identical contents.</returns>
    internal static bool EquateStringCaseSensitive(string a, string b)
    {
        return a == b;
    }

    /// <summary>Selects an ordinal or case-insensitive string equality comparer.</summary>
    /// <param name="ignoreCase">Whether to ignore Unicode case.</param>
    /// <returns>The selected equality delegate.</returns>
    internal static Func<string, string, bool> GetStringEqualityComparer(bool ignoreCase)
    {
        if (ignoreCase)
        {
            return EquateStringCaseInsensitive;
        }
        return EquateStringCaseSensitive;
    }

    /// <summary>Compares strings after lower-casing each rune with Go's simple mapping.</summary>
    /// <param name="a">The first string.</param>
    /// <param name="b">The second string.</param>
    /// <returns>The comparison result in UTF-8 byte order.</returns>
    internal static Comparison CompareStringsCaseInsensitive(string a, string b)
    {
        if (a == b)
        {
            return Comparison.Equal;
        }
        int ia = 0;
        int ib = 0;
        while (true)
        {
            if (ia >= a.Length)
            {
                if (ib >= b.Length)
                {
                    return Comparison.Equal;
                }
                return Comparison.LessThan;
            }
            if (ib >= b.Length)
            {
                return Comparison.GreaterThan;
            }
            int ca = DecodeScalarRuneAt(a, ia, out int sa, out _);
            int cb = DecodeScalarRuneAt(b, ib, out int sb, out _);
            int lca = GoToLowerRune(ca);
            int lcb = GoToLowerRune(cb);
            if (lca != lcb)
            {
                return lca < lcb ? Comparison.LessThan : Comparison.GreaterThan;
            }
            ia += sa;
            ib += sb;
        }
    }

    /// <summary>Compares two strings in Go UTF-8 byte lexicographic order.</summary>
    /// <param name="a">The first string.</param>
    /// <param name="b">The second string.</param>
    /// <returns>The byte-order comparison result.</returns>
    internal static Comparison CompareStringsCaseSensitive(string a, string b)
    {
        if (a == b)
        {
            return Comparison.Equal;
        }
        int ia = 0;
        int ib = 0;
        while (ia < a.Length && ib < b.Length)
        {
            int ca = DecodeJSStringRuneAt(a, ia, out int sa);
            int cb = DecodeJSStringRuneAt(b, ib, out int sb);
            if (ca != cb)
            {
                return ca < cb ? Comparison.LessThan : Comparison.GreaterThan;
            }
            ia += sa;
            ib += sb;
        }
        if (ia < a.Length)
        {
            return Comparison.GreaterThan;
        }
        if (ib < b.Length)
        {
            return Comparison.LessThan;
        }
        return Comparison.Equal;
    }

    /// <summary>Selects an ordinal or case-insensitive comparison delegate.</summary>
    /// <param name="ignoreCase">Whether to ignore Unicode case.</param>
    /// <returns>The selected comparison delegate.</returns>
    internal static Func<string, string, Comparison> GetStringComparer(bool ignoreCase)
    {
        if (ignoreCase)
        {
            return CompareStringsCaseInsensitive;
        }
        return CompareStringsCaseSensitive;
    }

    /// <summary>Reports whether a string starts with a prefix.</summary>
    /// <param name="s">The string to inspect.</param>
    /// <param name="prefix">The prefix to seek.</param>
    /// <param name="caseSensitive">Whether comparison is case-sensitive.</param>
    /// <returns><see langword="true"/> when <paramref name="s"/> starts with <paramref name="prefix"/>.</returns>
    internal static bool HasPrefix(string s, string prefix, bool caseSensitive)
    {
        int si = 0;
        int pi = 0;
        while (pi < prefix.Length)
        {
            if (si >= s.Length)
            {
                return false;
            }
            int cs = DecodeJSStringRuneAt(s, si, out int sSize);
            int cp = DecodeJSStringRuneAt(prefix, pi, out int pSize);
            if (caseSensitive ? cs != cp : !RunesEqualFold(cs, cp))
            {
                return false;
            }
            si += sSize;
            pi += pSize;
        }
        return true;
    }

    /// <summary>Reports whether a string ends with a suffix.</summary>
    /// <param name="s">The string to inspect.</param>
    /// <param name="suffix">The suffix to seek.</param>
    /// <param name="caseSensitive">Whether comparison is case-sensitive.</param>
    /// <returns><see langword="true"/> when <paramref name="s"/> ends with <paramref name="suffix"/>.</returns>
    internal static bool HasSuffix(string s, string suffix, bool caseSensitive)
    {
        int si = s.Length;
        int pi = suffix.Length;
        while (pi > 0)
        {
            if (si <= 0)
            {
                return false;
            }
            int cs = DecodeJSStringRuneBefore(s, si, out int sSize);
            int cp = DecodeJSStringRuneBefore(suffix, pi, out int pSize);
            if (caseSensitive ? cs != cp : !RunesEqualFold(cs, cp))
            {
                return false;
            }
            si -= sSize;
            pi -= pSize;
        }
        return true;
    }

    /// <summary>
    /// Reports whether a string has the specified prefix and suffix without the
    /// two UTF-8 byte ranges overlapping.
    /// </summary>
    /// <param name="s">The string to inspect.</param>
    /// <param name="prefix">The required prefix.</param>
    /// <param name="suffix">The required suffix.</param>
    /// <param name="caseSensitive">Whether comparisons are case-sensitive.</param>
    /// <returns><see langword="true"/> when both parts match and do not overlap.</returns>
    internal static bool HasPrefixAndSuffixWithoutOverlap(string s, string prefix, string suffix, bool caseSensitive)
    {
        if (GetUTF8ByteLength(prefix) + GetUTF8ByteLength(suffix) > GetUTF8ByteLength(s))
        {
            return false;
        }
        return HasPrefix(s, prefix, caseSensitive) && HasSuffix(s, suffix, caseSensitive);
    }

    /// <summary>Breaks case-insensitive ties using a case-sensitive comparison.</summary>
    /// <param name="a">The first string.</param>
    /// <param name="b">The second string.</param>
    /// <returns>The case-insensitive result, or the case-sensitive result when equal.</returns>
    internal static Comparison CompareStringsCaseInsensitiveThenSensitive(string a, string b)
    {
        Comparison comparison = CompareStringsCaseInsensitive(a, b);
        if (comparison != Comparison.Equal)
        {
            return comparison;
        }
        return CompareStringsCaseSensitive(a, b);
    }

    /// <summary>
    /// Compares strings after lower-casing with Go's simple mapping, matching the
    /// ESLint-compatible ordering used by the upstream implementation.
    /// </summary>
    /// <param name="a">The first string.</param>
    /// <param name="b">The second string.</param>
    /// <returns>The comparison result in UTF-8 byte order.</returns>
    internal static Comparison CompareStringsCaseInsensitiveEslintCompatible(string a, string b)
    {
        if (a == b)
        {
            return Comparison.Equal;
        }
        return CompareStringsCaseSensitive(ToLowerGo(a), ToLowerGo(b));
    }

    private static bool EqualsFold(string a, string b)
    {
        if (a == b)
        {
            return true;
        }
        int ia = 0;
        int ib = 0;
        while (ia < a.Length)
        {
            if (ib >= b.Length)
            {
                return false;
            }
            int ra = DecodeJSStringRuneAt(a, ia, out int sa);
            int rb = DecodeJSStringRuneAt(b, ib, out int sb);
            if (!RunesEqualFold(ra, rb))
            {
                return false;
            }
            ia += sa;
            ib += sb;
        }
        return ib == b.Length;
    }

    private static bool RunesEqualFold(int a, int b)
    {
        if (a == b)
        {
            return true;
        }
        if (a > b)
        {
            int temp = a;
            a = b;
            b = temp;
        }
        // Now a is the smaller rune and b is the larger rune.
        int r = GoSimpleFold(a);
        while (r != a && r < b)
        {
            r = GoSimpleFold(r);
        }
        return r == b;
    }

    private static int GoSimpleFold(int rune)
    {
        if (rune < 0 || rune > MaxRune)
        {
            return rune;
        }
        if (rune < 0x80)
        {
            if (rune >= 'A' && rune <= 'Z')
            {
                return rune + ('a' - 'A');
            }
            if (rune == 'k')
            {
                return 0x212A;
            }
            if (rune == 's')
            {
                return 0x017F;
            }
            return rune >= 'a' && rune <= 'z' ? rune - ('a' - 'A') : rune;
        }
        if (CaseOrbit.TryGetValue(rune, out int folded))
        {
            return folded;
        }
        int lower = GoToLowerRune(rune);
        if (lower != rune)
        {
            return lower;
        }
        return GoToUpperRune(rune);
    }

    private static int GoToLowerRune(int rune)
    {
        if (rune >= 'A' && rune <= 'Z')
        {
            return rune + ('a' - 'A');
        }
        if (rune == 0x0130)
        {
            // Go's simple lowercase table maps LATIN CAPITAL LETTER I WITH DOT ABOVE
            // to U+0069; .NET invariant casing leaves this ambiguous rune unchanged.
            return 'i';
        }
        if (rune < 0 || rune > MaxRune || IsSurrogate(rune))
        {
            return rune;
        }
        return Rune.ToLowerInvariant(new Rune(rune)).Value;
    }

    private static int GoToUpperRune(int rune)
    {
        if (rune >= 'a' && rune <= 'z')
        {
            return rune - ('a' - 'A');
        }
        if (rune == 0x0131)
        {
            // Go's simple uppercase table maps LATIN SMALL LETTER DOTLESS I to
            // U+0049; .NET invariant casing leaves this ambiguous rune unchanged.
            return 'I';
        }
        if (rune < 0 || rune > MaxRune || IsSurrogate(rune))
        {
            return rune;
        }
        return Rune.ToUpperInvariant(new Rune(rune)).Value;
    }

    private static int DecodeJSStringRuneBefore(string s, int endExclusive, out int charCount)
    {
        if (endExclusive >= 2 && IsHighSurrogate(s[endExclusive - 2]) && IsLowSurrogate(s[endExclusive - 1]))
        {
            charCount = 2;
            return 0x10000 + ((s[endExclusive - 2] - 0xD800) << 10) + (s[endExclusive - 1] - 0xDC00);
        }
        charCount = 1;
        return s[endExclusive - 1];
    }

    private static string ToLowerGo(string str)
    {
        bool isASCII = true;
        bool hasUpper = false;
        for (int i = 0; i < str.Length; i++)
        {
            char ch = str[i];
            if (ch >= 0x80)
            {
                isASCII = false;
                break;
            }
            hasUpper = hasUpper || ('A' <= ch && ch <= 'Z');
        }
        if (isASCII)
        {
            if (!hasUpper)
            {
                return str;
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
            return new string(buffer);
        }

        StringBuilder builder = new StringBuilder(str.Length);
        for (int i = 0; i < str.Length;)
        {
            int rune = DecodeJSStringRuneAt(str, i, out int charCount);
            AppendRune(builder, GoToLowerRune(rune));
            i += charCount;
        }
        return builder.ToString();
    }
}
