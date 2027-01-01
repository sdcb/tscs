// Derived from microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/stringutil/compare.go and Go's unicode.SimpleFold tables.
// Modifications for TypeScriptCS: UTF-16 decoding, UTF-8 byte-order comparison,
// and explicit C# delegates while preserving Go string comparison semantics.
// Licensed under the Apache License, Version 2.0.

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
        GoUTF8RuneEnumerator enumeratorA = new(a);
        GoUTF8RuneEnumerator enumeratorB = new(b);
        while (true)
        {
            bool hasA = enumeratorA.MoveNext();
            bool hasB = enumeratorB.MoveNext();
            if (!hasA)
            {
                if (!hasB)
                {
                    return Comparison.Equal;
                }
                return Comparison.LessThan;
            }
            if (!hasB)
            {
                return Comparison.GreaterThan;
            }
            int lca = GoToLowerRune(enumeratorA.Current);
            int lcb = GoToLowerRune(enumeratorB.Current);
            if (lca != lcb)
            {
                return lca < lcb ? Comparison.LessThan : Comparison.GreaterThan;
            }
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
        if (!caseSensitive)
        {
            long prefixLength = GetUTF8ByteLength(prefix);
            long stringLength = GetUTF8ByteLength(s);
            if (prefixLength > stringLength)
            {
                return false;
            }
            byte[] stringBytes = EncodeUTF8Bytes(s);
            byte[] prefixBytes = EncodeUTF8Bytes(prefix);
            return EqualsFoldUTF8(stringBytes.AsSpan(0, prefixBytes.Length), prefixBytes);
        }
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
            if (cs != cp)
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
        if (!caseSensitive)
        {
            long suffixLength = GetUTF8ByteLength(suffix);
            long stringLength = GetUTF8ByteLength(s);
            if (suffixLength > stringLength)
            {
                return false;
            }
            byte[] stringBytes = EncodeUTF8Bytes(s);
            byte[] suffixBytes = EncodeUTF8Bytes(suffix);
            return EqualsFoldUTF8(stringBytes.AsSpan(stringBytes.Length - suffixBytes.Length), suffixBytes);
        }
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
            if (cs != cp)
            {
                return false;
            }
            si -= sSize;
            pi -= pSize;
        }
        return true;
    }

    private static bool EqualsFoldUTF8(ReadOnlySpan<byte> s, ReadOnlySpan<byte> t)
    {
        int sharedLength = Math.Min(s.Length, t.Length);
        int i = 0;
        for (; i < sharedLength; i++)
        {
            int sr = s[i];
            int tr = t[i];
            if ((sr | tr) >= 0x80)
            {
                goto HasUnicode;
            }
            if (tr == sr)
            {
                continue;
            }
            if (tr < sr)
            {
                (sr, tr) = (tr, sr);
            }
            if ('A' <= sr && sr <= 'Z' && tr == sr + ('a' - 'A'))
            {
                continue;
            }
            return false;
        }
        return s.Length == t.Length;

    HasUnicode:
        int si = i;
        int ti = i;
        while (si < s.Length)
        {
            if (ti >= t.Length)
            {
                return false;
            }
            int sr = DecodeUTF8Bytes(s.Slice(si), out int srSize);
            si += srSize;
            int tr = DecodeUTF8Bytes(t.Slice(ti), out int trSize);
            ti += trSize;
            if (tr == sr)
            {
                continue;
            }
            if (tr < sr)
            {
                (sr, tr) = (tr, sr);
            }
            if (tr < 0x80)
            {
                if ('A' <= sr && sr <= 'Z' && tr == sr + ('a' - 'A'))
                {
                    continue;
                }
                return false;
            }
            int r = GoSimpleFold(sr);
            while (r != sr && r < tr)
            {
                r = GoSimpleFold(r);
            }
            if (r == tr)
            {
                continue;
            }
            return false;
        }
        return ti == t.Length;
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
        GoUTF8RuneEnumerator enumeratorA = new(a);
        GoUTF8RuneEnumerator enumeratorB = new(b);
        while (enumeratorA.MoveNext())
        {
            if (!enumeratorB.MoveNext())
            {
                return false;
            }
            if (!GoRunesEqualFold(enumeratorA.Current, enumeratorB.Current))
            {
                return false;
            }
        }
        return !enumeratorB.MoveNext();
    }

    /// <summary>
    /// Reports whether two code points are equal under Go's simple Unicode case
    /// folding, matching <c>strings.EqualFold</c> without locale effects.
    /// </summary>
    /// <param name="a">The first code point.</param>
    /// <param name="b">The second code point.</param>
    /// <returns><see langword="true"/> when both code points occupy the same simple-fold orbit.</returns>
    internal static bool GoRunesEqualFold(int a, int b)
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

    /// <summary>Reports whether two runes are equal under Go's simple Unicode case folding.</summary>
    /// <param name="a">The first rune.</param>
    /// <param name="b">The second rune.</param>
    /// <returns><see langword="true"/> when both runes occupy the same simple-fold orbit.</returns>
    internal static bool GoRunesEqualFold(Rune a, Rune b)
    {
        return GoRunesEqualFold(a.Value, b.Value);
    }

    /// <summary>
    /// Returns the next code point in Go's <c>unicode.SimpleFold</c> orbit, or
    /// the input itself when it is not mapped.
    /// </summary>
    /// <param name="rune">The code point to fold.</param>
    /// <returns>The next simple-fold code point from the pinned Go Unicode tables.</returns>
    internal static int GoSimpleFold(int rune)
    {
        if (rune < 0 || rune > MaxRune || IsSurrogate(rune))
        {
            return rune;
        }
        return LookupGoCaseMapping(GoSimpleFoldMappings, rune);
    }

    /// <summary>Returns the next rune in Go's simple-fold orbit.</summary>
    /// <param name="rune">The rune to fold.</param>
    /// <returns>The next simple-fold rune from the pinned Go Unicode tables.</returns>
    internal static Rune GoSimpleFold(Rune rune)
    {
        return new Rune(GoSimpleFold(rune.Value));
    }

    /// <summary>
    /// Returns the minimum scalar in a Go simple-fold orbit. This is a reusable
    /// canonical key for path callers that previously computed fold keys locally.
    /// </summary>
    /// <param name="rune">The code point to canonicalize.</param>
    /// <returns>The smallest code point in the same simple-fold orbit.</returns>
    internal static int GoFoldKey(int rune)
    {
        if (rune < 0 || rune > MaxRune || IsSurrogate(rune))
        {
            return rune;
        }
        int minimum = rune;
        int current = GoSimpleFold(rune);
        while (current != rune)
        {
            if (current < minimum)
            {
                minimum = current;
            }
            current = GoSimpleFold(current);
        }
        return minimum;
    }

    /// <summary>Returns the minimum rune in a Go simple-fold orbit.</summary>
    /// <param name="rune">The rune to canonicalize.</param>
    /// <returns>The smallest rune in the same simple-fold orbit.</returns>
    internal static Rune GoFoldKey(Rune rune)
    {
        return new Rune(GoFoldKey(rune.Value));
    }

    /// <summary>
    /// Applies Go's simple lowercase mapping, including the U+0130 and U+0131
    /// behavior that differs from .NET invariant casing.
    /// </summary>
    /// <param name="rune">The code point to convert.</param>
    /// <returns>The mapped code point from the pinned Go Unicode tables.</returns>
    internal static int GoToLowerRune(int rune)
    {
        if (rune < 0 || rune > MaxRune || IsSurrogate(rune))
        {
            return rune;
        }
        return LookupGoCaseMapping(GoLowerCaseMappings, rune);
    }

    /// <summary>
    /// Applies Go's simple uppercase mapping, including the U+0130 and U+0131
    /// behavior that differs from .NET invariant casing.
    /// </summary>
    /// <param name="rune">The code point to convert.</param>
    /// <returns>The mapped code point from the pinned Go Unicode tables.</returns>
    internal static int GoToUpperRune(int rune)
    {
        if (rune < 0 || rune > MaxRune || IsSurrogate(rune))
        {
            return rune;
        }
        return LookupGoCaseMapping(GoUpperCaseMappings, rune);
    }

    /// <summary>
    /// Applies Go's simple lowercase mapping to a rune. Path code can use this
    /// shared function instead of maintaining a local copy.
    /// </summary>
    /// <param name="rune">The rune to convert.</param>
    /// <returns>The mapped rune from the pinned Go Unicode tables.</returns>
    internal static Rune GoToLower(Rune rune)
    {
        return new Rune(GoToLowerRune(rune.Value));
    }

    /// <summary>
    /// Applies Go's simple uppercase mapping to a rune. Path code can use this
    /// shared function instead of maintaining a local copy.
    /// </summary>
    /// <param name="rune">The rune to convert.</param>
    /// <returns>The mapped rune from the pinned Go Unicode tables.</returns>
    internal static Rune GoToUpper(Rune rune)
    {
        return new Rune(GoToUpperRune(rune.Value));
    }

    private static int LookupGoCaseMapping(GoCaseMapping[] mappings, int rune)
    {
        int lo = 0;
        int hi = mappings.Length;
        while (lo < hi)
        {
            int mid = (int)((uint)(lo + hi) >> 1);
            GoCaseMapping mapping = mappings[mid];
            if (mapping.From == rune)
            {
                return mapping.To;
            }
            if (rune < mapping.From)
            {
                hi = mid;
            }
            else
            {
                lo = mid + 1;
            }
        }
        return rune;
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
        GoUTF8RuneEnumerator enumerator = new(str);
        while (enumerator.MoveNext())
        {
            AppendRune(builder, GoToLowerRune(enumerator.Current));
        }
        return builder.ToString();
    }

    // Enumerates runes exactly as Go's range loop and utf8.DecodeRuneInString
    // decode the WTF-8 representation of a C# string. A lone UTF-16 surrogate
    // occupies three WTF-8 bytes, each of which Go decodes as RuneError.
    private struct GoUTF8RuneEnumerator
    {
        private readonly string _value;
        private int _index;
        private int _pendingInvalidBytes;

        public GoUTF8RuneEnumerator(string value)
        {
            _value = value;
            _index = 0;
            _pendingInvalidBytes = 0;
            Current = RuneError;
        }

        public int Current { get; private set; }

        public bool MoveNext()
        {
            if (_pendingInvalidBytes > 0)
            {
                _pendingInvalidBytes--;
                Current = RuneError;
                return true;
            }
            if (_index >= _value.Length)
            {
                return false;
            }
            int rune = DecodeJSStringRuneAt(_value, _index, out int charCount);
            _index += charCount;
            if (IsSurrogate(rune))
            {
                _pendingInvalidBytes = 2;
                Current = RuneError;
                return true;
            }
            Current = rune;
            return true;
        }
    }
}
