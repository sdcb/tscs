// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7), .reference/TypeScript/tsc/internal/scanner/regexp.go.
// Apache-2.0 modifications: translated the Scanner-independent regular-expression flag type, flag tables, availability query, and decimal comparison helper to C#.

using System.Collections.Frozen;
using System.Text;
using TypeScriptCS.Core;

namespace TypeScriptCS.Scanner;

/// <summary>Specifies regular-expression literal flags using the upstream signed 32-bit bit layout.</summary>
[Flags]
internal enum RegularExpressionFlags : int
{
    /// <summary>No regular-expression flags.</summary>
    None = 0,

    /// <summary>The has-indices flag, <c>d</c>.</summary>
    HasIndices = 1 << 0,

    /// <summary>The global flag, <c>g</c>.</summary>
    Global = 1 << 1,

    /// <summary>The ignore-case flag, <c>i</c>.</summary>
    IgnoreCase = 1 << 2,

    /// <summary>The multiline flag, <c>m</c>.</summary>
    Multiline = 1 << 3,

    /// <summary>The dot-all flag, <c>s</c>.</summary>
    DotAll = 1 << 4,

    /// <summary>The Unicode flag, <c>u</c>.</summary>
    Unicode = 1 << 5,

    /// <summary>The Unicode Sets flag, <c>v</c>.</summary>
    UnicodeSets = 1 << 6,

    /// <summary>The sticky flag, <c>y</c>.</summary>
    Sticky = 1 << 7,

    /// <summary>The union of the <c>u</c> and <c>v</c> Unicode modes.</summary>
    AnyUnicodeMode = Unicode | UnicodeSets,

    /// <summary>The flags togglable by regular-expression pattern modifiers.</summary>
    Modifiers = IgnoreCase | Multiline | DotAll,
}

/// <summary>Provides Scanner-independent regular-expression flag tables and validation helpers from the upstream scanner package.</summary>
internal static partial class Regexp
{
    /// <summary>Maps the rune code of each regular-expression flag character to its flag bit.</summary>
    internal static readonly FrozenDictionary<int, RegularExpressionFlags> CharCodeToRegExpFlag =
        new Dictionary<int, RegularExpressionFlags>
        {
            ['d'] = RegularExpressionFlags.HasIndices,
            ['g'] = RegularExpressionFlags.Global,
            ['i'] = RegularExpressionFlags.IgnoreCase,
            ['m'] = RegularExpressionFlags.Multiline,
            ['s'] = RegularExpressionFlags.DotAll,
            ['u'] = RegularExpressionFlags.Unicode,
            ['v'] = RegularExpressionFlags.UnicodeSets,
            ['y'] = RegularExpressionFlags.Sticky,
        }.ToFrozenDictionary();

    /// <summary>Maps each target-gated regular-expression flag to the first script target that supports it.</summary>
    internal static readonly FrozenDictionary<RegularExpressionFlags, ScriptTarget> RegExpFlagToFirstAvailableLanguageVersion =
        new Dictionary<RegularExpressionFlags, ScriptTarget>
        {
            [RegularExpressionFlags.HasIndices] = ScriptTarget.ES2022,
            [RegularExpressionFlags.DotAll] = ScriptTarget.ES2018,
            [RegularExpressionFlags.UnicodeSets] = ScriptTarget.ES2024,
        }.ToFrozenDictionary();

    /// <summary>Looks up the flag associated with a rune code, matching the upstream Go map lookup.</summary>
    internal static bool TryGetRegularExpressionFlag(int charCode, out RegularExpressionFlags flag) =>
        CharCodeToRegExpFlag.TryGetValue(charCode, out flag);

    /// <summary>Looks up the flag associated with a Unicode scalar value.</summary>
    internal static bool TryGetRegularExpressionFlag(Rune ch, out RegularExpressionFlags flag) =>
        TryGetRegularExpressionFlag(ch.Value, out flag);

    /// <summary>Looks up the first script target that supports a target-gated regular-expression flag.</summary>
    internal static bool TryGetFirstAvailableLanguageVersion(
        RegularExpressionFlags flag,
        out ScriptTarget availableFrom) =>
        RegExpFlagToFirstAvailableLanguageVersion.TryGetValue(flag, out availableFrom);

    /// <summary>Returns true when a flag is usable for the supplied script target, matching the upstream availability check.</summary>
    internal static bool IsRegularExpressionFlagAvailable(
        RegularExpressionFlags flag,
        ScriptTarget languageVersion)
    {
        return !RegExpFlagToFirstAvailableLanguageVersion.TryGetValue(flag, out ScriptTarget availableFrom)
            || (int)languageVersion >= (int)availableFrom;
    }

    /// <summary>Compares two decimal digit strings after trimming leading zeroes, using UTF-8 byte length and lexicographic order.</summary>
    internal static int CompareDecimalStrings(string a, string b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);

        byte[] aBytes = Encoding.UTF8.GetBytes(TrimLeadingZeroes(a));
        byte[] bBytes = Encoding.UTF8.GetBytes(TrimLeadingZeroes(b));
        int lengthComparison = aBytes.Length.CompareTo(bBytes.Length);
        if (lengthComparison != 0)
        {
            return lengthComparison;
        }

        return Math.Sign(aBytes.AsSpan().SequenceCompareTo(bBytes));
    }

    private static string TrimLeadingZeroes(string value)
    {
        var start = 0;
        while (start < value.Length && value[start] == '0')
        {
            start++;
        }

        return start == value.Length ? "0" : value[start..];
    }
}
