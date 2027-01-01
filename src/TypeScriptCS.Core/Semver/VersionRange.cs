// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7), .reference/TypeScript/tsc/internal/semver/version_range.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated from Go to C# for TypeScriptCS while preserving Go regex, whitespace, and precedence semantics.

using System.Text;
using System.Text.RegularExpressions;

namespace TypeScriptCS.Semver;

/// <summary>Represents a parsed npm-style version range as a disjunction of comparator conjunctions.</summary>
internal readonly struct VersionRange
{
    // https://github.com/npm/node-semver#range-grammar
    //
    // range-set    ::= range ( logical-or range ) *
    // range        ::= hyphen | simple ( ' ' simple ) * | ”
    // logical-or   ::= ( ' ' ) * '||' ( ' ' ) *
    private static readonly Regex LogicalOrRegex = new(
        @"\|\|",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    // Go's regexp `\s` is ASCII whitespace, which excludes vertical tab.
    private static readonly Regex WhitespaceRegex = new(
        @"[\t\n\f\r ]+",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    // https://github.com/npm/node-semver#range-grammar
    //
    // partial      ::= xr ( '.' xr ( '.' xr qualifier ? )? )?
    // xr           ::= 'x' | 'X' | '*' | nr
    // nr           ::= '0' | ['1'-'9'] ( ['0'-'9'] ) *
    // qualifier    ::= ( '-' pre )? ( '+' build )?
    // pre          ::= parts
    // build        ::= parts
    // parts        ::= part ( '.' part ) *
    // part         ::= nr | [-0-9A-Za-z]+
    // RE2 simple folding for ASCII `[a-z]` additionally includes U+017F and U+212A.
    private static readonly Regex PartialRegex = CreateRegex(
        @"\A([x*0]|[1-9][0-9]*)(?:\.([x*0]|[1-9][0-9]*)(?:\.([x*0]|[1-9][0-9]*)(?:-([a-z\u017F\u212A0-9\-.]+))?(?:\+([a-z\u017F\u212A0-9\-.]+))?)?)?\z");

    // https://github.com/npm/node-semver#range-grammar
    //
    // hyphen       ::= partial ' - ' partial
    private static readonly Regex HyphenRegex = CreateRegex(
        @"\A[\t\n\f\r ]*([a-z\u017F\u212A0-9\-+.*]+)[\t\n\f\r ]+-[\t\n\f\r ]+([a-z\u017F\u212A0-9\-+.*]+)[\t\n\f\r ]*\z");

    // https://github.com/npm/node-semver#range-grammar
    //
    // simple       ::= primitive | partial | tilde | caret
    // primitive    ::= ( '<' | '>' | '>=' | '<=' | '=' ) partial
    // tilde        ::= '~' partial
    // caret        ::= '^' partial
    private static readonly Regex RangeRegex = CreateRegex(
        @"\A([~^<>=]|<=|>=)?[\t\n\f\r ]*([a-z\u017F\u212A0-9\-+.*]+)\z");

    private const string RangeLessThan = "<";
    private const string RangeLessThanEqual = "<=";
    private const string RangeEqual = "=";
    private const string RangeGreaterThanEqual = ">=";
    private const string RangeGreaterThan = ">";

    private readonly VersionComparator[][]? _alternatives;

    private VersionRange(VersionComparator[][]? alternatives)
    {
        _alternatives = alternatives;
    }

    /// <summary>Formats the range using the same canonical comparator syntax as upstream Go.</summary>
    public override string ToString()
    {
        var builder = new StringBuilder();
        FormatDisjunction(builder, _alternatives);
        return builder.ToString();
    }

    /// <summary>Tests whether the supplied version satisfies any alternative in the range.</summary>
    internal bool Test(Version? version)
    {
        return TestDisjunction(_alternatives, version);
    }

    /// <summary>Attempts to parse an npm-style version range and returns the Go zero value on failure.</summary>
    internal static (VersionRange Range, bool Ok) TryParseVersionRange(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        (VersionComparator[][]? alternatives, bool ok) = ParseAlternatives(text);
        return (new VersionRange(alternatives), ok);
    }

    private static void FormatDisjunction(StringBuilder builder, VersionComparator[][]? alternatives)
    {
        int originalLength = builder.Length;

        if (alternatives is not null)
        {
            for (int i = 0; i < alternatives.Length; i++)
            {
                if (i > 0)
                {
                    builder.Append(" || ");
                }
                FormatAlternative(builder, alternatives[i]);
            }
        }

        if (builder.Length == originalLength)
        {
            builder.Append('*');
        }
    }

    private static void FormatAlternative(StringBuilder builder, VersionComparator[] comparators)
    {
        for (int i = 0; i < comparators.Length; i++)
        {
            if (i > 0)
            {
                builder.Append(' ');
            }
            FormatComparator(builder, comparators[i]);
        }
    }

    private static void FormatComparator(StringBuilder builder, VersionComparator comparator)
    {
        builder.Append(comparator.Operator);
        builder.Append(comparator.Operand.ToString());
    }

    private static bool TestDisjunction(VersionComparator[][]? alternatives, Version? version)
    {
        // an empty disjunction is treated as "*" (all versions)
        if (alternatives is null || alternatives.Length == 0)
        {
            return true;
        }

        foreach (VersionComparator[] alternative in alternatives)
        {
            if (TestAlternative(alternative, version))
            {
                return true;
            }
        }

        return false;
    }

    private static bool TestAlternative(VersionComparator[] alternative, Version? version)
    {
        foreach (VersionComparator comparator in alternative)
        {
            if (!TestComparator(comparator, version))
            {
                return false;
            }
        }
        return true;
    }

    private static bool TestComparator(VersionComparator comparator, Version? version)
    {
        int comparison = Version.Compare(version, comparator.Operand);
        switch (comparator.Operator)
        {
            case RangeLessThan:
                return comparison < 0;
            case RangeLessThanEqual:
                return comparison <= 0;
            case RangeEqual:
                return comparison == 0;
            case RangeGreaterThanEqual:
                return comparison >= 0;
            case RangeGreaterThan:
                return comparison > 0;
            default:
                throw new InvalidOperationException("Unexpected operator: " + comparator.Operator);
        }
    }

    private static (VersionComparator[][]? Alternatives, bool Ok) ParseAlternatives(string text)
    {
        // strings.TrimSpace uses Unicode whitespace; internal splitting preserves Go's ASCII `\s`.
        text = TrimGoSpace(text);
        string[] ranges = LogicalOrRegex.Split(text);
        var alternatives = new List<VersionComparator[]>();

        foreach (string rangeText in ranges)
        {
            string r = TrimGoSpace(rangeText);
            if (r == "")
            {
                continue;
            }

            var comparators = new List<VersionComparator>();

            Match hyphenMatch = HyphenRegex.Match(r);
            if (hyphenMatch.Success)
            {
                (VersionComparator[]? parsedComparators, bool ok) = ParseHyphen(
                    hyphenMatch.Groups[1].Value,
                    hyphenMatch.Groups[2].Value);
                if (ok)
                {
                    comparators.AddRange(parsedComparators!);
                }
                else
                {
                    return (null, false);
                }
            }
            else
            {
                foreach (string rawSimple in WhitespaceRegex.Split(r))
                {
                    Match match = RangeRegex.Match(TrimGoSpace(rawSimple));
                    if (!match.Success)
                    {
                        return (null, false);
                    }

                    (VersionComparator[]? parsedComparators, bool ok) = ParseComparator(
                        match.Groups[1].Value,
                        match.Groups[2].Value);
                    if (ok)
                    {
                        comparators.AddRange(parsedComparators!);
                    }
                    else
                    {
                        return (null, false);
                    }
                }
            }

            alternatives.Add(comparators.ToArray());
        }

        return (alternatives.ToArray(), true);
    }

    private static (VersionComparator[]? Comparators, bool Ok) ParseHyphen(string left, string right)
    {
        (PartialVersion leftResult, bool leftOk) = ParsePartial(left);
        if (!leftOk)
        {
            return (null, false);
        }

        (PartialVersion rightResult, bool rightOk) = ParsePartial(right);
        if (!rightOk)
        {
            return (null, false);
        }

        var comparators = new List<VersionComparator>();
        if (!IsWildcard(leftResult.MajorStr))
        {
            // `MAJOR.*.*-...` gives us `>=MAJOR.0.0 ...`
            comparators.Add(new VersionComparator(RangeGreaterThanEqual, leftResult.Version!));
        }

        if (!IsWildcard(rightResult.MajorStr))
        {
            string comparatorOperator;
            Version operand = rightResult.Version!;

            if (IsWildcard(rightResult.MinorStr))
            {
                // `...-MAJOR.*.*` gives us `... <(MAJOR+1).0.0`
                operand = operand.IncrementMajor();
                comparatorOperator = RangeLessThan;
            }
            else if (IsWildcard(rightResult.PatchStr))
            {
                // `...-MAJOR.MINOR.*` gives us `... <MAJOR.(MINOR+1).0`
                operand = operand.IncrementMinor();
                comparatorOperator = RangeLessThan;
            }
            else
            {
                // `...-MAJOR.MINOR.PATCH` gives us `... <=MAJOR.MINOR.PATCH`
                comparatorOperator = RangeLessThanEqual;
            }

            comparators.Add(new VersionComparator(comparatorOperator, operand));
        }

        return (comparators.ToArray(), true);
    }

    private readonly struct PartialVersion
    {
        internal PartialVersion(Version version, string majorStr, string minorStr, string patchStr)
        {
            Version = version;
            MajorStr = majorStr;
            MinorStr = minorStr;
            PatchStr = patchStr;
        }

        internal Version? Version { get; }

        internal string MajorStr { get; }

        internal string MinorStr { get; }

        internal string PatchStr { get; }
    }

    // Produces a "partial" version
    private static (PartialVersion Result, bool Ok) ParsePartial(string text)
    {
        Match match = PartialRegex.Match(text);
        if (!match.Success)
        {
            return (default, false);
        }

        string majorStr = match.Groups[1].Value;
        string minorStr = match.Groups[2].Value;
        string patchStr = match.Groups[3].Value;
        string prereleaseStr = match.Groups[4].Value;
        string buildStr = match.Groups[5].Value;

        if (minorStr == "")
        {
            minorStr = "*";
        }
        if (patchStr == "")
        {
            patchStr = "*";
        }

        uint majorNumeric = 0;
        uint minorNumeric = 0;
        uint patchNumeric = 0;

        if (IsWildcard(majorStr))
        {
            majorNumeric = 0;
            minorNumeric = 0;
            patchNumeric = 0;
        }
        else
        {
            (majorNumeric, Exception? error) = Version.GetUintComponent(majorStr);
            if (error is not null)
            {
                return (default, false);
            }

            if (IsWildcard(minorStr))
            {
                minorNumeric = 0;
                patchNumeric = 0;
            }
            else
            {
                (minorNumeric, error) = Version.GetUintComponent(minorStr);
                if (error is not null)
                {
                    return (default, false);
                }

                if (IsWildcard(patchStr))
                {
                    patchNumeric = 0;
                }
                else
                {
                    (patchNumeric, error) = Version.GetUintComponent(patchStr);
                    if (error is not null)
                    {
                        return (default, false);
                    }
                }
            }
        }

        string[]? prerelease = null;
        if (prereleaseStr != "")
        {
            prerelease = prereleaseStr.Split('.');
        }

        string[]? build = null;
        if (buildStr != "")
        {
            build = buildStr.Split('.');
        }

        var result = new PartialVersion(
            new Version(majorNumeric, minorNumeric, patchNumeric, prerelease, build),
            majorStr,
            minorStr,
            patchStr);
        return (result, true);
    }

    private static (VersionComparator[]? Comparators, bool Ok) ParseComparator(string op, string text)
    {
        string comparatorOperator = op;

        (PartialVersion result, bool ok) = ParsePartial(text);
        if (!ok)
        {
            return (null, false);
        }

        VersionComparator[] comparatorsResult;

        if (!IsWildcard(result.MajorStr))
        {
            switch (comparatorOperator)
            {
                case "~":
                {
                    var first = new VersionComparator(RangeGreaterThanEqual, result.Version!);

                    Version secondVersion = IsWildcard(result.MinorStr)
                        ? result.Version!.IncrementMajor()
                        : result.Version!.IncrementMinor();

                    var second = new VersionComparator(RangeLessThan, secondVersion);
                    comparatorsResult = [first, second];
                    break;
                }

                case "^":
                {
                    var first = new VersionComparator(RangeGreaterThanEqual, result.Version!);

                    Version secondVersion;
                    if (result.Version!.Major > 0 || IsWildcard(result.MinorStr))
                    {
                        secondVersion = result.Version.IncrementMajor();
                    }
                    else if (result.Version.Minor > 0 || IsWildcard(result.PatchStr))
                    {
                        secondVersion = result.Version.IncrementMinor();
                    }
                    else
                    {
                        secondVersion = result.Version.IncrementPatch();
                    }
                    var second = new VersionComparator(RangeLessThan, secondVersion);
                    comparatorsResult = [first, second];
                    break;
                }

                case "<":
                case ">=":
                {
                    Version version = result.Version!;
                    if (IsWildcard(result.MinorStr) || IsWildcard(result.PatchStr))
                    {
                        version = version.WithPrerelease(["0"]);
                    }
                    comparatorsResult =
                    [
                        new VersionComparator(comparatorOperator, version),
                    ];
                    break;
                }

                case "<=":
                case ">":
                {
                    Version version = result.Version!;
                    if (IsWildcard(result.MinorStr))
                    {
                        if (comparatorOperator == RangeLessThanEqual)
                        {
                            comparatorOperator = RangeLessThan;
                        }
                        else
                        {
                            comparatorOperator = RangeGreaterThanEqual;
                        }

                        version = version.IncrementMajor();
                        version = version.WithPrerelease(["0"]);
                    }
                    else if (IsWildcard(result.PatchStr))
                    {
                        if (comparatorOperator == RangeLessThanEqual)
                        {
                            comparatorOperator = RangeLessThan;
                        }
                        else
                        {
                            comparatorOperator = RangeGreaterThanEqual;
                        }

                        version = version.IncrementMinor();
                        version = version.WithPrerelease(["0"]);
                    }

                    comparatorsResult =
                    [
                        new VersionComparator(comparatorOperator, version),
                    ];
                    break;
                }

                case "=":
                case "":
                {
                    // normalize empty string to `=`
                    comparatorOperator = RangeEqual;

                    if (IsWildcard(result.MinorStr) || IsWildcard(result.PatchStr))
                    {
                        Version originalVersion = result.Version!;

                        Version firstVersion = originalVersion.WithPrerelease(["0"]);

                        Version secondVersion = IsWildcard(result.MinorStr)
                            ? originalVersion.IncrementMajor()
                            : originalVersion.IncrementMinor();
                        secondVersion = secondVersion.WithPrerelease(["0"]);

                        comparatorsResult =
                        [
                            new VersionComparator(RangeGreaterThanEqual, firstVersion),
                            new VersionComparator(RangeLessThan, secondVersion),
                        ];
                    }
                    else
                    {
                        comparatorsResult =
                        [
                            new VersionComparator(comparatorOperator, result.Version!),
                        ];
                    }
                    break;
                }

                default:
                    throw new InvalidOperationException("Unexpected operator: " + comparatorOperator);
            }
        }
        else
        {
            if (comparatorOperator == "<" || comparatorOperator == ">")
            {
                comparatorsResult =
                [
                    // < 0.0.0-0
                    new VersionComparator(RangeLessThan, Version.VersionZero),
                ];
            }
            else
            {
                comparatorsResult = [];
            }
        }

        return (comparatorsResult, true);
    }

    private static bool IsWildcard(string text)
    {
        return text == "*" || text == "x" || text == "X";
    }

    private static Regex CreateRegex(string pattern)
    {
        return new Regex(
            pattern,
            RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.NonBacktracking);
    }

    private static string TrimGoSpace(string text)
    {
        int start = 0;
        int end = text.Length;
        while (start < end)
        {
            Rune.DecodeFromUtf16(text.AsSpan(start, end - start), out Rune rune, out int consumed);
            if (!Rune.IsWhiteSpace(rune))
            {
                break;
            }
            start += consumed;
        }
        while (end > start)
        {
            int previous = end - 1;
            if (char.IsLowSurrogate(text[previous]) && previous > start && char.IsHighSurrogate(text[previous - 1]))
            {
                previous--;
            }
            Rune.DecodeFromUtf16(text.AsSpan(previous, end - previous), out Rune rune, out _);
            if (!Rune.IsWhiteSpace(rune))
            {
                break;
            }
            end = previous;
        }
        return start == 0 && end == text.Length ? text : text[start..end];
    }

    private readonly struct VersionComparator
    {
        internal VersionComparator(string @operator, Version operand)
        {
            Operator = @operator;
            Operand = operand;
        }

        internal string Operator { get; }

        internal Version Operand { get; }
    }
}
