// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7), .reference/TypeScript/tsc/internal/semver/version.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated from Go to C# for TypeScriptCS while preserving Go regex and uint32 semantics.

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace TypeScriptCS.Semver;

/// <summary>Represents a semantic version with optional pre-release and build metadata.</summary>
internal sealed class Version
{
    // https://semver.org/#spec-item-2
    // > A normal version number MUST take the form X.Y.Z where X, Y, and Z are non-negative
    // > integers, and MUST NOT contain leading zeroes. X is the major version, Y is the minor
    // > version, and Z is the patch version. Each element MUST increase numerically.
    //
    // NOTE: We differ here in that we allow X and X.Y, with missing parts having the default
    // value of `0`.
    // Go's `$` is an end-of-text anchor, like `\z` in .NET; Go's `\d` is ASCII-only.
    // RE2 simple folding for ASCII `[a-z]` also includes U+017F (long s) and U+212A (Kelvin sign).
    private static readonly Regex VersionRegex = CreateRegex(
        @"\A(0|[1-9][0-9]*)(?:\.(0|[1-9][0-9]*)(?:\.(0|[1-9][0-9]*)(?:-([a-z\u017F\u212A0-9\-.]+))?(?:\+([a-z\u017F\u212A0-9\-.]+))?)?)?\z");

    // https://semver.org/#spec-item-9
    // > A pre-release version MAY be denoted by appending a hyphen and a series of dot separated
    // > identifiers immediately following the patch version. Identifiers MUST comprise only ASCII
    // > alphanumerics and hyphen [0-9A-Za-z-]. Identifiers MUST NOT be empty. Numeric identifiers
    // > MUST NOT include leading zeroes.
    internal static readonly Regex PrereleaseRegex = CreateRegex(
        @"\A(?:0|[1-9][0-9]*|[a-z\u017F\u212A\-][a-z\u017F\u212A0-9\-]*)(?:\.(?:0|[1-9][0-9]*|[a-zA-Z\u017F\u212A\-][a-zA-Z\u017F\u212A0-9\-]*))*\z");

    internal static readonly Regex PrereleasePartRegex = CreateRegex(
        @"\A(?:0|[1-9][0-9]*|[a-z\u017F\u212A\-][a-z\u017F\u212A0-9\-]*)\z");

    // https://semver.org/#spec-item-10
    // > Build metadata MAY be denoted by appending a plus sign and a series of dot separated
    // > identifiers immediately following the patch or pre-release version. Identifiers MUST
    // > comprise only ASCII alphanumerics and hyphen [0-9A-Za-z-]. Identifiers MUST NOT be empty.
    internal static readonly Regex BuildRegex = CreateRegex(
        @"\A[a-z\u017F\u212A0-9\-]+(?:\.[a-z\u017F\u212A0-9\-]+)*\z");

    internal static readonly Regex BuildPartRegex = CreateRegex(@"\A[a-z\u017F\u212A0-9\-]+\z");

    // https://semver.org/#spec-item-9
    // > Numeric identifiers MUST NOT include leading zeroes.
    private static readonly Regex NumericIdentifierRegex = new(
        @"\A(?:0|[1-9][0-9]*)\z",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    private readonly uint _major;
    private readonly uint _minor;
    private readonly uint _patch;
    private readonly string[]? _prerelease;
    private readonly string[]? _build;

    internal Version(
        uint major,
        uint minor = 0,
        uint patch = 0,
        string[]? prerelease = null,
        string[]? build = null)
    {
        _major = major;
        _minor = minor;
        _patch = patch;
        _prerelease = prerelease;
        _build = build;
    }

    internal static readonly Version VersionZero = new(0, 0, 0, ["0"]);

    internal const int ComparisonLessThan = -1;
    internal const int ComparisonEqualTo = 0;
    internal const int ComparisonGreaterThan = 1;

    internal uint Major => _major;

    internal uint Minor => _minor;

    internal uint Patch => _patch;

    internal string[]? Prerelease => _prerelease;

    internal string[]? Build => _build;

    /// <summary>Returns the next major version, clearing pre-release and build identifiers and wrapping uint32.</summary>
    internal Version IncrementMajor()
    {
        return new Version(unchecked(_major + 1));
    }

    /// <summary>Returns the next minor version, clearing pre-release and build identifiers and wrapping uint32.</summary>
    internal Version IncrementMinor()
    {
        return new Version(_major, unchecked(_minor + 1));
    }

    /// <summary>Returns the next patch version, clearing pre-release and build identifiers and wrapping uint32.</summary>
    internal Version IncrementPatch()
    {
        return new Version(_major, _minor, unchecked(_patch + 1));
    }

    internal Version WithPrerelease(string[]? prerelease)
    {
        return new Version(_major, _minor, _patch, prerelease, _build);
    }

    /// <summary>Compares this version with another version under semantic-version precedence.</summary>
    internal int Compare(Version? b)
    {
        return Compare(this, b);
    }

    /// <summary>Compares two potentially null versions, preserving Go nil-pointer receiver semantics.</summary>
    internal static int Compare(Version? a, Version? b)
    {
        // https://semver.org/#spec-item-11
        // > Precedence is determined by the first difference when comparing each of these
        // > identifiers from left to right as follows: Major, minor, and patch versions are
        // > always compared numerically.
        //
        // https://semver.org/#spec-item-11
        // > Precedence for two pre-release versions with the same major, minor, and patch version
        // > MUST be determined by comparing each dot separated identifier from left to right until
        // > a difference is found [...]
        //
        // https://semver.org/#spec-item-11
        // > Build metadata does not figure into precedence
        if (ReferenceEquals(a, b))
        {
            return ComparisonEqualTo;
        }
        if (a is null)
        {
            return ComparisonLessThan;
        }
        if (b is null)
        {
            return ComparisonGreaterThan;
        }

        int r = CompareUInt32(a._major, b._major);
        if (r != 0)
        {
            return r;
        }

        r = CompareUInt32(a._minor, b._minor);
        if (r != 0)
        {
            return r;
        }

        r = CompareUInt32(a._patch, b._patch);
        if (r != 0)
        {
            return r;
        }

        return ComparePreReleaseIdentifiers(a._prerelease, b._prerelease);
    }

    /// <summary>Compares pre-release identifier lists, treating a normal version as greater than a pre-release.</summary>
    internal static int ComparePreReleaseIdentifiers(string[]? left, string[]? right)
    {
        // https://semver.org/#spec-item-11
        // > When major, minor, and patch are equal, a pre-release version has lower precedence
        // > than a normal version.
        int leftLength = left?.Length ?? 0;
        int rightLength = right?.Length ?? 0;
        if (leftLength == 0)
        {
            if (rightLength == 0)
            {
                return ComparisonEqualTo;
            }
            return ComparisonGreaterThan;
        }
        else if (rightLength == 0)
        {
            return ComparisonLessThan;
        }

        // https://semver.org/#spec-item-11
        // > Precedence for two pre-release versions with the same major, minor, and patch version
        // > MUST be determined by comparing each dot separated identifier from left to right until
        // > a difference is found [...]
        int length = Math.Min(leftLength, rightLength);
        for (int i = 0; i < length; i++)
        {
            int comparison = ComparePreReleaseIdentifier(left![i], right![i]);
            if (comparison != 0)
            {
                return comparison;
            }
        }
        return CompareInt32(leftLength, rightLength);
    }

    /// <summary>Compares two pre-release identifiers using numeric precedence and Go UTF-8 byte ordering.</summary>
    internal static int ComparePreReleaseIdentifier(string left, string right)
    {
        // https://semver.org/#spec-item-11
        // > Precedence for two pre-release versions with the same major, minor, and patch version
        // > MUST be determined by comparing each dot separated identifier from left to right until
        // > a difference is found [...]
        int compareResult = CompareGoStrings(left, right);
        if (compareResult == 0)
        {
            return compareResult;
        }

        bool leftIsNumeric = NumericIdentifierRegex.IsMatch(left);
        bool rightIsNumeric = NumericIdentifierRegex.IsMatch(right);

        if (leftIsNumeric || rightIsNumeric)
        {
            // https://semver.org/#spec-item-11
            // > Numeric identifiers always have lower precedence than non-numeric identifiers.
            if (!rightIsNumeric)
            {
                return ComparisonLessThan;
            }
            if (!leftIsNumeric)
            {
                return ComparisonGreaterThan;
            }

            // https://semver.org/#spec-item-11
            // > identifiers consisting of only digits are compared numerically
            (uint leftAsNumber, Exception? leftError) = GetUintComponent(left);
            (uint rightAsNumber, Exception? rightError) = GetUintComponent(right);
            if (leftError is not null || rightError is not null)
            {
                // This should only happen in the event of an overflow.
                // If so, use the lengths or fall back to string comparison.
                int leftLength = Encoding.UTF8.GetByteCount(left);
                int rightLength = Encoding.UTF8.GetByteCount(right);
                int lengthCompare = CompareInt32(leftLength, rightLength);
                if (lengthCompare == 0)
                {
                    return compareResult;
                }
                else
                {
                    return lengthCompare;
                }
            }
            return CompareUInt32(leftAsNumber, rightAsNumber);
        }

        // https://semver.org/#spec-item-11
        // > identifiers with letters or hyphens are compared lexically in ASCII sort order.
        return compareResult;
    }

    /// <summary>Formats the version in semantic-version syntax.</summary>
    public override string ToString()
    {
        var builder = new StringBuilder();
        builder.Append(_major.ToString(CultureInfo.InvariantCulture));
        builder.Append('.');
        builder.Append(_minor.ToString(CultureInfo.InvariantCulture));
        builder.Append('.');
        builder.Append(_patch.ToString(CultureInfo.InvariantCulture));
        if (_prerelease is { Length: > 0 })
        {
            builder.Append('-');
            builder.Append(string.Join('.', _prerelease));
        }
        if (_build is { Length: > 0 })
        {
            builder.Append('+');
            builder.Append(string.Join('.', _build));
        }
        return builder.ToString();
    }

    /// <summary>Attempts to parse a semantic version and returns the same result-plus-error shape as upstream Go.</summary>
    internal static (Version Value, Exception? Error) TryParseVersion(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        uint major = 0;
        uint minor = 0;
        uint patch = 0;
        string[]? prerelease = null;
        string[]? build = null;

        Match match = VersionRegex.Match(text);
        if (!match.Success)
        {
            return (new Version(major, minor, patch, prerelease, build), new SemverParseError(text));
        }

        string majorStr = match.Groups[1].Value;
        string minorStr = match.Groups[2].Value;
        string patchStr = match.Groups[3].Value;
        string prereleaseStr = match.Groups[4].Value;
        string buildStr = match.Groups[5].Value;

        Exception? error;

        (major, error) = GetUintComponent(majorStr);
        if (error is not null)
        {
            return (new Version(major, minor, patch, prerelease, build), error);
        }

        if (minorStr != "")
        {
            (minor, error) = GetUintComponent(minorStr);
            if (error is not null)
            {
                return (new Version(major, minor, patch, prerelease, build), error);
            }
        }

        if (patchStr != "")
        {
            (patch, error) = GetUintComponent(patchStr);
            if (error is not null)
            {
                return (new Version(major, minor, patch, prerelease, build), error);
            }
        }

        if (prereleaseStr != "")
        {
            if (!PrereleaseRegex.IsMatch(prereleaseStr))
            {
                return (new Version(major, minor, patch, prerelease, build), new SemverParseError(text));
            }

            prerelease = prereleaseStr.Split('.');
        }
        if (buildStr != "")
        {
            if (!BuildRegex.IsMatch(buildStr))
            {
                return (new Version(major, minor, patch, prerelease, build), new SemverParseError(text));
            }

            build = buildStr.Split('.');
        }

        return (new Version(major, minor, patch, prerelease, build), null);
    }

    /// <summary>Parses a semantic version or throws the parse or range error returned by Go.</summary>
    internal static Version MustParse(string text)
    {
        (Version version, Exception? error) = TryParseVersion(text);
        if (error is not null)
        {
            throw error;
        }
        return version;
    }

    /// <summary>Parses one unsigned decimal component with Go strconv.ParseUint bit width 32 semantics.</summary>
    internal static (uint Value, Exception? Error) GetUintComponent(string text)
    {
        if (text.Length == 0)
        {
            return (0, new FormatException(
                "strconv.ParseUint: parsing " + GoQuote(text) + ": invalid syntax"));
        }

        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] is < '0' or > '9')
            {
                return (0, new FormatException(
                    "strconv.ParseUint: parsing " + GoQuote(text) + ": invalid syntax"));
            }
        }

        if (!uint.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out uint result))
        {
            return (uint.MaxValue, new OverflowException(
                "strconv.ParseUint: parsing " + GoQuote(text) + ": value out of range"));
        }
        return (result, null);
    }

    internal static int CompareUInt32(uint left, uint right) =>
        left < right ? ComparisonLessThan : left > right ? ComparisonGreaterThan : ComparisonEqualTo;

    private static int CompareInt32(int left, int right) =>
        left < right ? ComparisonLessThan : left > right ? ComparisonGreaterThan : ComparisonEqualTo;

    private static int CompareGoStrings(string left, string right)
    {
        if (string.Equals(left, right, StringComparison.Ordinal))
        {
            return ComparisonEqualTo;
        }

        byte[] leftBytes = Encoding.UTF8.GetBytes(left);
        byte[] rightBytes = Encoding.UTF8.GetBytes(right);
        int length = Math.Min(leftBytes.Length, rightBytes.Length);
        for (int i = 0; i < length; i++)
        {
            if (leftBytes[i] != rightBytes[i])
            {
                return leftBytes[i] < rightBytes[i] ? ComparisonLessThan : ComparisonGreaterThan;
            }
        }
        return CompareInt32(leftBytes.Length, rightBytes.Length);
    }

    private static Regex CreateRegex(string pattern)
    {
        return new Regex(
            pattern,
            RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.NonBacktracking);
    }

    /// <summary>Formats a Go-style double-quoted string for compatibility with upstream error messages.</summary>
    internal static string GoQuote(string text)
    {
        var builder = new StringBuilder(text.Length + 2);
        builder.Append('"');
        for (int index = 0; index < text.Length;)
        {
            Rune.DecodeFromUtf16(text.AsSpan(index), out Rune value, out int consumed);
            AppendQuotedRune(builder, value);
            index += consumed;
        }
        builder.Append('"');
        return builder.ToString();
    }

    private static void AppendQuotedRune(StringBuilder builder, Rune value)
    {
        int codePoint = value.Value;
        if (codePoint == '"' || codePoint == '\\')
        {
            builder.Append('\\');
            builder.Append((char)codePoint);
            return;
        }

        if (IsGoPrint(value))
        {
            builder.Append(value.ToString());
            return;
        }

        switch (codePoint)
        {
            case '\a':
                builder.Append("\\a");
                return;
            case '\b':
                builder.Append("\\b");
                return;
            case '\f':
                builder.Append("\\f");
                return;
            case '\n':
                builder.Append("\\n");
                return;
            case '\r':
                builder.Append("\\r");
                return;
            case '\t':
                builder.Append("\\t");
                return;
            case '\v':
                builder.Append("\\v");
                return;
        }

        if (codePoint < ' ' || codePoint == 0x7F)
        {
            builder.Append("\\x");
            builder.Append(codePoint.ToString("x2", CultureInfo.InvariantCulture));
        }
        else if (codePoint < 0x10000)
        {
            builder.Append("\\u");
            builder.Append(codePoint.ToString("x4", CultureInfo.InvariantCulture));
        }
        else
        {
            builder.Append("\\U");
            builder.Append(codePoint.ToString("x8", CultureInfo.InvariantCulture));
        }
    }

    private static bool IsGoPrint(Rune value)
    {
        if (value.Value == ' ')
        {
            return true;
        }

        return Rune.GetUnicodeCategory(value) switch
        {
            UnicodeCategory.UppercaseLetter or
            UnicodeCategory.LowercaseLetter or
            UnicodeCategory.TitlecaseLetter or
            UnicodeCategory.ModifierLetter or
            UnicodeCategory.OtherLetter or
            UnicodeCategory.NonSpacingMark or
            UnicodeCategory.SpacingCombiningMark or
            UnicodeCategory.EnclosingMark or
            UnicodeCategory.DecimalDigitNumber or
            UnicodeCategory.LetterNumber or
            UnicodeCategory.OtherNumber or
            UnicodeCategory.ConnectorPunctuation or
            UnicodeCategory.DashPunctuation or
            UnicodeCategory.OpenPunctuation or
            UnicodeCategory.ClosePunctuation or
            UnicodeCategory.InitialQuotePunctuation or
            UnicodeCategory.FinalQuotePunctuation or
            UnicodeCategory.OtherPunctuation or
            UnicodeCategory.MathSymbol or
            UnicodeCategory.CurrencySymbol or
            UnicodeCategory.ModifierSymbol or
            UnicodeCategory.OtherSymbol => true,
            _ => false,
        };
    }
}

/// <summary>Reports a version string rejected by semantic-version syntax or identifier validation.</summary>
internal sealed class SemverParseError : Exception
{
    internal SemverParseError(string origInput)
        : base("Could not parse version string from " + Version.GoQuote(origInput))
    {
        OrigInput = origInput;
    }

    internal string OrigInput { get; }
}
