// Derived from microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7), internal/semver/version_test.go
// and internal/semver/version_range_test.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated the upstream Go tests to run against TypeScriptCS.

using TypeScriptCS.Semver;
using Version = TypeScriptCS.Semver.Version;

namespace TypeScriptCS.Verify.Semver;

internal static class UpstreamTestCases
{
    private static readonly string LotsaOnes = new('1', 320);

    internal static readonly (string Input, uint Major, uint Minor, uint Patch, string[]? Prerelease, string[]? Build)[] TryParseCases =
    [
        ("1.2.3-pre.4+build.5", 1, 2, 3, ["pre", "4"], ["build", "5"]),
        ("1.2.3-pre.4", 1, 2, 3, ["pre", "4"], null),
        ("1.2.3+build.4", 1, 2, 3, null, ["build", "4"]),
        ("1.2.3", 1, 2, 3, null, null),
    ];

    internal static readonly (uint Major, uint Minor, uint Patch, string[]? Prerelease, string[]? Build, string Expected)[] VersionStringCases =
    [
        (1, 2, 3, ["pre", "4"], ["build", "5"], "1.2.3-pre.4+build.5"),
        (1, 2, 3, ["pre", "4"], ["build"], "1.2.3-pre.4+build"),
        (1, 2, 3, null, ["build"], "1.2.3+build"),
        (1, 2, 3, ["pre", "4"], null, "1.2.3-pre.4"),
        (1, 2, 3, null, ["build", "4"], "1.2.3+build.4"),
        (1, 2, 3, null, null, "1.2.3"),
    ];

    internal static readonly (string V1, string V2, int Want)[] CompareCases =
    [
        // https://semver.org/#spec-item-11
        // > Precedence is determined by the first difference when comparing each of these
        // > identifiers from left to right as follows: Major, minor, and patch versions are
        // > always compared numerically.
        ("1.0.0", "2.0.0", Version.ComparisonLessThan),
        ("1.0.0", "1.1.0", Version.ComparisonLessThan),
        ("1.0.0", "1.0.1", Version.ComparisonLessThan),
        ("2.0.0", "1.0.0", Version.ComparisonGreaterThan),
        ("1.1.0", "1.0.0", Version.ComparisonGreaterThan),
        ("1.0.1", "1.0.0", Version.ComparisonGreaterThan),
        ("1.0.0", "1.0.0", Version.ComparisonEqualTo),
        // https://semver.org/#spec-item-11
        // > When major, minor, and patch are equal, a pre-release version has lower
        // > precedence than a normal version.
        ("1.0.0", "1.0.0-pre", Version.ComparisonGreaterThan),
        ("1.0.1-pre", "1.0.0", Version.ComparisonGreaterThan),
        ("1.0.0-pre", "1.0.0", Version.ComparisonLessThan),
        // https://semver.org/#spec-item-11
        // > identifiers consisting of only digits are compared numerically
        ("1.0.0-0", "1.0.0-1", Version.ComparisonLessThan),
        ("1.0.0-1", "1.0.0-0", Version.ComparisonGreaterThan),
        ("1.0.0-2", "1.0.0-10", Version.ComparisonLessThan),
        ("1.0.0-10", "1.0.0-2", Version.ComparisonGreaterThan),
        ("1.0.0-0", "1.0.0-0", Version.ComparisonEqualTo),
        // https://semver.org/#spec-item-11
        // > identifiers with letters or hyphens are compared lexically in ASCII sort order.
        ("1.0.0-a", "1.0.0-b", Version.ComparisonLessThan),
        ("1.0.0-a-2", "1.0.0-a-10", Version.ComparisonGreaterThan),
        ("1.0.0-b", "1.0.0-a", Version.ComparisonGreaterThan),
        ("1.0.0-a", "1.0.0-a", Version.ComparisonEqualTo),
        ("1.0.0-A", "1.0.0-a", Version.ComparisonLessThan),
        // https://semver.org/#spec-item-11
        // > Numeric identifiers always have lower precedence than non-numeric identifiers.
        ("1.0.0-0", "1.0.0-alpha", Version.ComparisonLessThan),
        ("1.0.0-alpha", "1.0.0-0", Version.ComparisonGreaterThan),
        ("1.0.0-0", "1.0.0-0", Version.ComparisonEqualTo),
        ("1.0.0-alpha", "1.0.0-alpha", Version.ComparisonEqualTo),
        // https://semver.org/#spec-item-11
        // > A larger set of pre-release fields has a higher precedence than a smaller set, if all
        // > of the preceding identifiers are equal.
        ("1.0.0-alpha", "1.0.0-alpha.0", Version.ComparisonLessThan),
        ("1.0.0-alpha.0", "1.0.0-alpha", Version.ComparisonGreaterThan),
        // https://semver.org/#spec-item-11
        // > Precedence for two pre-release versions with the same major, minor, and patch version
        // > MUST be determined by comparing each dot separated identifier from left to right until
        // > a difference is found [...]
        ("1.0.0-a.0.b.1", "1.0.0-a.0.b.2", Version.ComparisonLessThan),
        ("1.0.0-a.0.b.1", "1.0.0-b.0.a.1", Version.ComparisonLessThan),
        ("1.0.0-a.0.b.2", "1.0.0-a.0.b.1", Version.ComparisonGreaterThan),
        ("1.0.0-b.0.a.1", "1.0.0-a.0.b.1", Version.ComparisonGreaterThan),
        // https://semver.org/#spec-item-11
        // > Build metadata does not figure into precedence
        ("1.0.0+build", "1.0.0", Version.ComparisonEqualTo),
        ("1.0.0+build.stuff", "1.0.0", Version.ComparisonEqualTo),
        ("1.0.0", "1.0.0+build", Version.ComparisonEqualTo),
        ("1.0.0+build", "1.0.0+stuff", Version.ComparisonEqualTo),
        // https://semver.org/#spec-item-11
        // Edge cases for numeric and lexical comparison of prerelease identifiers.
        ("1.0.0-alpha.99999", "1.0.0-alpha.100000", Version.ComparisonLessThan),
        ("1.0.0-alpha.beta", "1.0.0-alpha.alpha", Version.ComparisonGreaterThan),
    ];

    internal static readonly string[][] WildcardGroups =
    [
        ["", "*", "*.*", "*.*.*", "x", "x.x", "x.x.x", "X", "X.X", "X.X.X"],
        ["1", "1.*", "1.*.*", "1.x", "1.x.x", "1.X", "1.X.X"],
        ["1.2", "1.2.*", "1.2.x", "1.2.X"],
        ["x", "X", "*", "x.X.x", "X.x.*"],
    ];

    internal static readonly (string Range, string[] Good, string[] Bad)[] GoodBadCases =
    [
        ("1", ["1.0.0", "1.9.9", "1.0.0-pre", "1.0.0+build"], ["0.0.0", "2.0.0", "0.0.0-pre", "0.0.0+build"]),
        ("1.2", ["1.2.0", "1.2.9", "1.2.0-pre", "1.2.0+build"], ["1.1.0", "1.3.0", "1.1.0-pre", "1.1.0+build"]),
        ("1.2.3", ["1.2.3", "1.2.3+build"], ["1.2.2", "1.2.4", "1.2.2-pre", "1.2.2+build", "1.2.3-pre"]),
        ("1.2.3-pre", ["1.2.3-pre", "1.2.3-pre+build.stuff"], ["1.2.3", "1.2.3-pre.0", "1.2.3-pre.9", "1.2.3-pre.0+build", "1.2.3-pre.9+build", "1.2.3+build", "1.2.4"]),
        ("<3.8.0", ["3.6", "3.7"], ["3.8", "3.9", "4.0"]),
        ("<=3.8.0", ["3.6", "3.7", "3.8"], ["3.9", "4.0"]),
        (">3.8.0", ["3.9", "4.0"], ["3.6", "3.7", "3.8"]),
        (">=3.8.0", ["3.8", "3.9", "4.0"], ["3.6", "3.7"]),
        ("<3.8.0-0", ["3.6", "3.7"], ["3.8", "3.9", "4.0"]),
        ("<=3.8.0-0", ["3.6", "3.7"], ["3.8", "3.9", "4.0"]),
        (">=1.2.3-1" + LotsaOnes, ["1.2.3-1" + LotsaOnes, "1.2.3-11" + LotsaOnes + ".1", "1.2.3-1" + LotsaOnes + ".1+build"], ["1.2.3-" + LotsaOnes + ".1+build"]),
    ];

    internal static readonly (string Range, string Version, bool Expected)[] ComparatorCases =
    [
        // empty (matches everything)
        ("", "2.0.0", true),
        ("", "2.0.0-0", true),
        ("", "1.1.0", true),
        ("", "1.1.0-0", true),
        ("", "1.0.1", true),
        ("", "1.0.1-0", true),
        ("", "1.0.0", true),
        ("", "1.0.0-0", true),
        ("", "0.0.0", true),
        ("", "0.0.0-0", true),
        // wildcard major (matches everything)
        ("*", "2.0.0", true),
        ("*", "2.0.0-0", true),
        ("*", "1.1.0", true),
        ("*", "1.1.0-0", true),
        ("*", "1.0.1", true),
        ("*", "1.0.1-0", true),
        ("*", "1.0.0", true),
        ("*", "1.0.0-0", true),
        ("*", "0.0.0", true),
        ("*", "0.0.0-0", true),
        // wildcard minor
        ("1", "2.0.0", false),
        ("1", "2.0.0-0", false),
        ("1", "1.1.0", true),
        ("1", "1.1.0-0", true),
        ("1", "1.0.1", true),
        ("1", "1.0.1-0", true),
        ("1", "1.0.0", true),
        ("1", "1.0.0-0", true),
        ("1", "0.0.0", false),
        ("1", "0.0.0-0", false),
        // wildcard patch
        ("1.1", "2.0.0", false),
        ("1.1", "2.0.0-0", false),
        ("1.1", "1.1.0", true),
        ("1.1", "1.1.0-0", true),
        ("1.1", "1.0.1", false),
        ("1.1", "1.0.1-0", false),
        ("1.1", "1.0.0", false),
        ("1.1", "1.0.0-0", false),
        ("1.1", "0.0.0", false),
        ("1.1", "0.0.0-0", false),
        ("1.0", "2.0.0", false),
        ("1.0", "2.0.0-0", false),
        ("1.0", "1.1.0", false),
        ("1.0", "1.1.0-0", false),
        ("1.0", "1.0.1", true),
        ("1.0", "1.0.1-0", true),
        ("1.0", "1.0.0", true),
        ("1.0", "1.0.0-0", true),
        ("1.0", "0.0.0", false),
        ("1.0", "0.0.0-0", false),
        // exact
        ("1.1.0", "2.0.0", false),
        ("1.1.0", "2.0.0-0", false),
        ("1.1.0", "1.1.0", true),
        ("1.1.0", "1.1.0-0", false),
        ("1.1.0", "1.0.1", false),
        ("1.1.0", "1.0.1-0", false),
        ("1.1.0", "1.0.0-0", false),
        ("1.1.0", "1.0.0", false),
        ("1.1.0", "0.0.0", false),
        ("1.1.0", "0.0.0-0", false),
        ("1.1.0-0", "2.0.0", false),
        ("1.1.0-0", "2.0.0-0", false),
        ("1.1.0-0", "1.1.0", false),
        ("1.1.0-0", "1.1.0-0", true),
        ("1.1.0-0", "1.0.1", false),
        ("1.1.0-0", "1.0.1-0", false),
        ("1.1.0-0", "1.0.0-0", false),
        ("1.1.0-0", "1.0.0", false),
        ("1.1.0-0", "0.0.0", false),
        ("1.1.0-0", "0.0.0-0", false),
        ("1.0.1", "2.0.0", false),
        ("1.0.1", "2.0.0-0", false),
        ("1.0.1", "1.1.0", false),
        ("1.0.1", "1.1.0-0", false),
        ("1.0.1", "1.0.1", true),
        ("1.0.1", "1.0.1-0", false),
        ("1.0.1", "1.0.0-0", false),
        ("1.0.1", "1.0.0", false),
        ("1.0.1", "0.0.0", false),
        ("1.0.1", "0.0.0-0", false),
        ("1.0.1-0", "2.0.0", false),
        ("1.0.1-0", "2.0.0-0", false),
        ("1.0.1-0", "1.1.0", false),
        ("1.0.1-0", "1.1.0-0", false),
        ("1.0.1-0", "1.0.1", false),
        ("1.0.1-0", "1.0.1-0", true),
        ("1.0.1-0", "1.0.0-0", false),
        ("1.0.1-0", "1.0.0", false),
        ("1.0.1-0", "0.0.0", false),
        ("1.0.1-0", "0.0.0-0", false),
        ("1.0.0", "2.0.0", false),
        ("1.0.0", "2.0.0-0", false),
        ("1.0.0", "1.1.0", false),
        ("1.0.0", "1.1.0-0", false),
        ("1.0.0", "1.0.1", false),
        ("1.0.0", "1.0.1-0", false),
        ("1.0.0", "1.0.0-0", false),
        ("1.0.0", "1.0.0", true),
        ("1.0.0", "0.0.0", false),
        ("1.0.0", "0.0.0-0", false),
        ("1.0.0-0", "2.0.0", false),
        ("1.0.0-0", "2.0.0-0", false),
        ("1.0.0-0", "1.1.0", false),
        ("1.0.0-0", "1.1.0-0", false),
        ("1.0.0-0", "1.0.1", false),
        ("1.0.0-0", "1.0.1-0", false),
        ("1.0.0-0", "1.0.0", false),
        ("1.0.0-0", "1.0.0-0", true),
        // = wildcard major (matches everything)
        ("=*", "2.0.0", true),
        ("=*", "2.0.0-0", true),
        ("=*", "1.1.0", true),
        ("=*", "1.1.0-0", true),
        ("=*", "1.0.1", true),
        ("=*", "1.0.1-0", true),
        ("=*", "1.0.0", true),
        ("=*", "1.0.0-0", true),
        ("=*", "0.0.0", true),
        ("=*", "0.0.0-0", true),
        // = wildcard minor
        ("=1", "2.0.0", false),
        ("=1", "2.0.0-0", false),
        ("=1", "1.1.0", true),
        ("=1", "1.1.0-0", true),
        ("=1", "1.0.1", true),
        ("=1", "1.0.1-0", true),
        ("=1", "1.0.0", true),
        ("=1", "1.0.0-0", true),
        ("=1", "0.0.0", false),
        ("=1", "0.0.0-0", false),
        // = wildcard patch
        ("=1.1", "2.0.0", false),
        ("=1.1", "2.0.0-0", false),
        ("=1.1", "1.1.0", true),
        ("=1.1", "1.1.0-0", true),
        ("=1.1", "1.0.1", false),
        ("=1.1", "1.0.1-0", false),
        ("=1.1", "1.0.0", false),
        ("=1.1", "1.0.0-0", false),
        ("=1.1", "0.0.0", false),
        ("=1.1", "0.0.0-0", false),
        ("=1.0", "2.0.0", false),
        ("=1.0", "2.0.0-0", false),
        ("=1.0", "1.1.0", false),
        ("=1.0", "1.1.0-0", false),
        ("=1.0", "1.0.1", true),
        ("=1.0", "1.0.1-0", true),
        ("=1.0", "1.0.0", true),
        ("=1.0", "1.0.0-0", true),
        ("=1.0", "0.0.0", false),
        ("=1.0", "0.0.0-0", false),
        // = exact
        ("=1.1.0", "2.0.0", false),
        ("=1.1.0", "2.0.0-0", false),
        ("=1.1.0", "1.1.0", true),
        ("=1.1.0", "1.1.0-0", false),
        ("=1.1.0", "1.0.1", false),
        ("=1.1.0", "1.0.1-0", false),
        ("=1.1.0", "1.0.0-0", false),
        ("=1.1.0", "1.0.0", false),
        ("=1.1.0", "0.0.0", false),
        ("=1.1.0", "0.0.0-0", false),
        ("=1.1.0-0", "2.0.0", false),
        ("=1.1.0-0", "2.0.0-0", false),
        ("=1.1.0-0", "1.1.0", false),
        ("=1.1.0-0", "1.1.0-0", true),
        ("=1.1.0-0", "1.0.1", false),
        ("=1.1.0-0", "1.0.1-0", false),
        ("=1.1.0-0", "1.0.0-0", false),
        ("=1.1.0-0", "1.0.0", false),
        ("=1.1.0-0", "0.0.0", false),
        ("=1.1.0-0", "0.0.0-0", false),
        ("=1.0.1", "2.0.0", false),
        ("=1.0.1", "2.0.0-0", false),
        ("=1.0.1", "1.1.0", false),
        ("=1.0.1", "1.1.0-0", false),
        ("=1.0.1", "1.0.1", true),
        ("=1.0.1", "1.0.1-0", false),
        ("=1.0.1", "1.0.0-0", false),
        ("=1.0.1", "1.0.0", false),
        ("=1.0.1", "0.0.0", false),
        ("=1.0.1", "0.0.0-0", false),
        ("=1.0.1-0", "2.0.0", false),
        ("=1.0.1-0", "2.0.0-0", false),
        ("=1.0.1-0", "1.1.0", false),
        ("=1.0.1-0", "1.1.0-0", false),
        ("=1.0.1-0", "1.0.1", false),
        ("=1.0.1-0", "1.0.1-0", true),
        ("=1.0.1-0", "1.0.0-0", false),
        ("=1.0.1-0", "1.0.0", false),
        ("=1.0.1-0", "0.0.0", false),
        ("=1.0.1-0", "0.0.0-0", false),
        ("=1.0.0", "2.0.0", false),
        ("=1.0.0", "2.0.0-0", false),
        ("=1.0.0", "1.1.0", false),
        ("=1.0.0", "1.1.0-0", false),
        ("=1.0.0", "1.0.1", false),
        ("=1.0.0", "1.0.1-0", false),
        ("=1.0.0", "1.0.0-0", false),
        ("=1.0.0", "1.0.0", true),
        ("=1.0.0", "0.0.0", false),
        ("=1.0.0", "0.0.0-0", false),
        ("=1.0.0-0", "2.0.0", false),
        ("=1.0.0-0", "2.0.0-0", false),
        ("=1.0.0-0", "1.1.0", false),
        ("=1.0.0-0", "1.1.0-0", false),
        ("=1.0.0-0", "1.0.1", false),
        ("=1.0.0-0", "1.0.1-0", false),
        ("=1.0.0-0", "1.0.0", false),
        ("=1.0.0-0", "1.0.0-0", true),
        // > wildcard major (matches nothing)
        (">*", "2.0.0", false),
        (">*", "2.0.0-0", false),
        (">*", "1.1.0", false),
        (">*", "1.1.0-0", false),
        (">*", "1.0.1", false),
        (">*", "1.0.1-0", false),
        (">*", "1.0.0", false),
        (">*", "1.0.0-0", false),
        (">*", "0.0.0", false),
        (">*", "0.0.0-0", false),
        // > wildcard minor
        (">1", "2.0.0", true),
        (">1", "2.0.0-0", true),
        (">1", "1.1.0", false),
        (">1", "1.1.0-0", false),
        (">1", "1.0.1", false),
        (">1", "1.0.1-0", false),
        (">1", "1.0.0", false),
        (">1", "1.0.0-0", false),
        (">1", "0.0.0", false),
        (">1", "0.0.0-0", false),
        // > wildcard patch
        (">1.1", "2.0.0", true),
        (">1.1", "2.0.0-0", true),
        (">1.1", "1.1.0", false),
        (">1.1", "1.1.0-0", false),
        (">1.1", "1.0.1", false),
        (">1.1", "1.0.1-0", false),
        (">1.1", "1.0.0", false),
        (">1.1", "1.0.0-0", false),
        (">1.1", "0.0.0", false),
        (">1.1", "0.0.0-0", false),
        (">1.0", "2.0.0", true),
        (">1.0", "2.0.0-0", true),
        (">1.0", "1.1.0", true),
        (">1.0", "1.1.0-0", true),
        (">1.0", "1.0.1", false),
        (">1.0", "1.0.1-0", false),
        (">1.0", "1.0.0", false),
        (">1.0", "1.0.0-0", false),
        (">1.0", "0.0.0", false),
        (">1.0", "0.0.0-0", false),
        // > exact
        (">1.1.0", "2.0.0", true),
        (">1.1.0", "2.0.0-0", true),
        (">1.1.0", "1.1.0", false),
        (">1.1.0", "1.1.0-0", false),
        (">1.1.0", "1.0.1", false),
        (">1.1.0", "1.0.1-0", false),
        (">1.1.0", "1.0.0", false),
        (">1.1.0", "1.0.0-0", false),
        (">1.1.0", "0.0.0", false),
        (">1.1.0", "0.0.0-0", false),
        (">1.1.0-0", "2.0.0", true),
        (">1.1.0-0", "2.0.0-0", true),
        (">1.1.0-0", "1.1.0", true),
        (">1.1.0-0", "1.1.0-0", false),
        (">1.1.0-0", "1.0.1", false),
        (">1.1.0-0", "1.0.1-0", false),
        (">1.1.0-0", "1.0.0", false),
        (">1.1.0-0", "1.0.0-0", false),
        (">1.1.0-0", "0.0.0", false),
        (">1.1.0-0", "0.0.0-0", false),
        (">1.0.1", "2.0.0", true),
        (">1.0.1", "2.0.0-0", true),
        (">1.0.1", "1.1.0", true),
        (">1.0.1", "1.1.0-0", true),
        (">1.0.1", "1.0.1", false),
        (">1.0.1", "1.0.1-0", false),
        (">1.0.1", "1.0.0", false),
        (">1.0.1", "1.0.0-0", false),
        (">1.0.1", "0.0.0", false),
        (">1.0.1", "0.0.0-0", false),
        (">1.0.1-0", "2.0.0", true),
        (">1.0.1-0", "2.0.0-0", true),
        (">1.0.1-0", "1.1.0", true),
        (">1.0.1-0", "1.1.0-0", true),
        (">1.0.1-0", "1.0.1", true),
        (">1.0.1-0", "1.0.1-0", false),
        (">1.0.1-0", "1.0.0", false),
        (">1.0.1-0", "1.0.0-0", false),
        (">1.0.1-0", "0.0.0", false),
        (">1.0.1-0", "0.0.0-0", false),
        (">1.0.0", "2.0.0", true),
        (">1.0.0", "2.0.0-0", true),
        (">1.0.0", "1.1.0", true),
        (">1.0.0", "1.1.0-0", true),
        (">1.0.0", "1.0.1", true),
        (">1.0.0", "1.0.1-0", true),
        (">1.0.0", "1.0.0", false),
        (">1.0.0", "1.0.0-0", false),
        (">1.0.0", "0.0.0", false),
        (">1.0.0", "0.0.0-0", false),
        (">1.0.0-0", "2.0.0", true),
        (">1.0.0-0", "2.0.0-0", true),
        (">1.0.0-0", "1.1.0", true),
        (">1.0.0-0", "1.1.0-0", true),
        (">1.0.0-0", "1.0.1", true),
        (">1.0.0-0", "1.0.1-0", true),
        (">1.0.0-0", "1.0.0", true),
        (">1.0.0-0", "1.0.0-0", false),
        (">1.0.0-0", "0.0.0", false),
        (">1.0.0-0", "0.0.0-0", false),
        // >= wildcard major (matches everything)
        (">=*", "2.0.0", true),
        (">=*", "2.0.0-0", true),
        (">=*", "1.1.0", true),
        (">=*", "1.1.0-0", true),
        (">=*", "1.0.1", true),
        (">=*", "1.0.1-0", true),
        (">=*", "1.0.0", true),
        (">=*", "1.0.0-0", true),
        (">=*", "0.0.0", true),
        (">=*", "0.0.0-0", true),
        // >= wildcard minor
        (">=1", "2.0.0", true),
        (">=1", "2.0.0-0", true),
        (">=1", "1.1.0", true),
        (">=1", "1.1.0-0", true),
        (">=1", "1.0.1", true),
        (">=1", "1.0.1-0", true),
        (">=1", "1.0.0", true),
        (">=1", "1.0.0-0", true),
        (">=1", "0.0.0", false),
        (">=1", "0.0.0-0", false),
        // >= wildcard patch
        (">=1.1", "2.0.0", true),
        (">=1.1", "2.0.0-0", true),
        (">=1.1", "1.1.0", true),
        (">=1.1", "1.1.0-0", true),
        (">=1.1", "1.0.1", false),
        (">=1.1", "1.0.1-0", false),
        (">=1.1", "1.0.0", false),
        (">=1.1", "1.0.0-0", false),
        (">=1.1", "0.0.0", false),
        (">=1.1", "0.0.0-0", false),
        (">=1.0", "2.0.0", true),
        (">=1.0", "2.0.0-0", true),
        (">=1.0", "1.1.0", true),
        (">=1.0", "1.1.0-0", true),
        (">=1.0", "1.0.1", true),
        (">=1.0", "1.0.1-0", true),
        (">=1.0", "1.0.0", true),
        (">=1.0", "1.0.0-0", true),
        (">=1.0", "0.0.0", false),
        (">=1.0", "0.0.0-0", false),
        // >= exact
        (">=1.1.0", "2.0.0", true),
        (">=1.1.0", "2.0.0-0", true),
        (">=1.1.0", "1.1.0", true),
        (">=1.1.0", "1.1.0-0", false),
        (">=1.1.0", "1.0.1", false),
        (">=1.1.0", "1.0.1-0", false),
        (">=1.1.0", "1.0.0", false),
        (">=1.1.0", "1.0.0-0", false),
        (">=1.1.0", "0.0.0", false),
        (">=1.1.0", "0.0.0-0", false),
        (">=1.1.0-0", "2.0.0", true),
        (">=1.1.0-0", "2.0.0-0", true),
        (">=1.1.0-0", "1.1.0", true),
        (">=1.1.0-0", "1.1.0-0", true),
        (">=1.1.0-0", "1.0.1", false),
        (">=1.1.0-0", "1.0.1-0", false),
        (">=1.1.0-0", "1.0.0", false),
        (">=1.1.0-0", "1.0.0-0", false),
        (">=1.1.0-0", "0.0.0", false),
        (">=1.1.0-0", "0.0.0-0", false),
        (">=1.0.1", "2.0.0", true),
        (">=1.0.1", "2.0.0-0", true),
        (">=1.0.1", "1.1.0", true),
        (">=1.0.1", "1.1.0-0", true),
        (">=1.0.1", "1.0.1", true),
        (">=1.0.1", "1.0.1-0", false),
        (">=1.0.1", "1.0.0", false),
        (">=1.0.1", "1.0.0-0", false),
        (">=1.0.1", "0.0.0", false),
        (">=1.0.1", "0.0.0-0", false),
        (">=1.0.1-0", "2.0.0", true),
        (">=1.0.1-0", "2.0.0-0", true),
        (">=1.0.1-0", "1.1.0", true),
        (">=1.0.1-0", "1.1.0-0", true),
        (">=1.0.1-0", "1.0.1", true),
        (">=1.0.1-0", "1.0.1-0", true),
        (">=1.0.1-0", "1.0.0", false),
        (">=1.0.1-0", "1.0.0-0", false),
        (">=1.0.1-0", "0.0.0", false),
        (">=1.0.1-0", "0.0.0-0", false),
        (">=1.0.0", "2.0.0", true),
        (">=1.0.0", "2.0.0-0", true),
        (">=1.0.0", "1.1.0", true),
        (">=1.0.0", "1.1.0-0", true),
        (">=1.0.0", "1.0.1", true),
        (">=1.0.0", "1.0.1-0", true),
        (">=1.0.0", "1.0.0", true),
        (">=1.0.0", "1.0.0-0", false),
        (">=1.0.0", "0.0.0", false),
        (">=1.0.0", "0.0.0-0", false),
        (">=1.0.0-0", "2.0.0", true),
        (">=1.0.0-0", "2.0.0-0", true),
        (">=1.0.0-0", "1.1.0", true),
        (">=1.0.0-0", "1.1.0-0", true),
        (">=1.0.0-0", "1.0.1", true),
        (">=1.0.0-0", "1.0.1-0", true),
        (">=1.0.0-0", "1.0.0", true),
        (">=1.0.0-0", "1.0.0-0", true),
        (">=1.0.0-0", "0.0.0", false),
        (">=1.0.0-0", "0.0.0-0", false),
        // < wildcard major (matches nothing)
        ("<*", "2.0.0", false),
        ("<*", "2.0.0-0", false),
        ("<*", "1.1.0", false),
        ("<*", "1.1.0-0", false),
        ("<*", "1.0.1", false),
        ("<*", "1.0.1-0", false),
        ("<*", "1.0.0", false),
        ("<*", "1.0.0-0", false),
        ("<*", "0.0.0", false),
        ("<*", "0.0.0-0", false),
        // < wildcard minor
        ("<1", "2.0.0", false),
        ("<1", "2.0.0-0", false),
        ("<1", "1.1.0", false),
        ("<1", "1.1.0-0", false),
        ("<1", "1.0.1", false),
        ("<1", "1.0.1-0", false),
        ("<1", "1.0.0", false),
        ("<1", "1.0.0-0", false),
        ("<1", "0.0.0", true),
        ("<1", "0.0.0-0", true),
        // < wildcard patch
        ("<1.1", "2.0.0", false),
        ("<1.1", "2.0.0-0", false),
        ("<1.1", "1.1.0", false),
        ("<1.1", "1.1.0-0", false),
        ("<1.1", "1.0.1", true),
        ("<1.1", "1.0.1-0", true),
        ("<1.1", "1.0.0", true),
        ("<1.1", "1.0.0-0", true),
        ("<1.1", "0.0.0", true),
        ("<1.1", "0.0.0-0", true),
        ("<1.0", "2.0.0", false),
        ("<1.0", "2.0.0-0", false),
        ("<1.0", "1.1.0", false),
        ("<1.0", "1.1.0-0", false),
        ("<1.0", "1.0.1", false),
        ("<1.0", "1.0.1-0", false),
        ("<1.0", "1.0.0", false),
        ("<1.0", "1.0.0-0", false),
        ("<1.0", "0.0.0", true),
        ("<1.0", "0.0.0-0", true),
        // < exact
        ("<1.1.0", "2.0.0", false),
        ("<1.1.0", "2.0.0-0", false),
        ("<1.1.0", "1.1.0", false),
        ("<1.1.0", "1.1.0-0", true),
        ("<1.1.0", "1.0.1", true),
        ("<1.1.0", "1.0.1-0", true),
        ("<1.1.0", "1.0.0", true),
        ("<1.1.0", "1.0.0-0", true),
        ("<1.1.0", "0.0.0", true),
        ("<1.1.0", "0.0.0-0", true),
        ("<1.1.0-0", "2.0.0", false),
        ("<1.1.0-0", "2.0.0-0", false),
        ("<1.1.0-0", "1.1.0", false),
        ("<1.1.0-0", "1.1.0-0", false),
        ("<1.1.0-0", "1.0.1", true),
        ("<1.1.0-0", "1.0.1-0", true),
        ("<1.1.0-0", "1.0.0", true),
        ("<1.1.0-0", "1.0.0-0", true),
        ("<1.1.0-0", "0.0.0", true),
        ("<1.1.0-0", "0.0.0-0", true),
        ("<1.0.1", "2.0.0", false),
        ("<1.0.1", "2.0.0-0", false),
        ("<1.0.1", "1.1.0", false),
        ("<1.0.1", "1.1.0-0", false),
        ("<1.0.1", "1.0.1", false),
        ("<1.0.1", "1.0.1-0", true),
        ("<1.0.1", "1.0.0", true),
        ("<1.0.1", "1.0.0-0", true),
        ("<1.0.1", "0.0.0", true),
        ("<1.0.1", "0.0.0-0", true),
        ("<1.0.1-0", "2.0.0", false),
        ("<1.0.1-0", "2.0.0-0", false),
        ("<1.0.1-0", "1.1.0", false),
        ("<1.0.1-0", "1.1.0-0", false),
        ("<1.0.1-0", "1.0.1", false),
        ("<1.0.1-0", "1.0.1-0", false),
        ("<1.0.1-0", "1.0.0", true),
        ("<1.0.1-0", "1.0.0-0", true),
        ("<1.0.1-0", "0.0.0", true),
        ("<1.0.1-0", "0.0.0-0", true),
        ("<1.0.0", "2.0.0", false),
        ("<1.0.0", "2.0.0-0", false),
        ("<1.0.0", "1.1.0", false),
        ("<1.0.0", "1.1.0-0", false),
        ("<1.0.0", "1.0.1", false),
        ("<1.0.0", "1.0.1-0", false),
        ("<1.0.0", "1.0.0", false),
        ("<1.0.0", "1.0.0-0", true),
        ("<1.0.0", "0.0.0", true),
        ("<1.0.0", "0.0.0-0", true),
        ("<1.0.0-0", "2.0.0", false),
        ("<1.0.0-0", "2.0.0-0", false),
        ("<1.0.0-0", "1.1.0", false),
        ("<1.0.0-0", "1.1.0-0", false),
        ("<1.0.0-0", "1.0.1", false),
        ("<1.0.0-0", "1.0.1-0", false),
        ("<1.0.0-0", "1.0.0", false),
        ("<1.0.0-0", "1.0.0-0", false),
        ("<1.0.0-0", "0.0.0", true),
        ("<1.0.0-0", "0.0.0-0", true),
        // <= wildcard major (matches everything)
        ("<=*", "2.0.0", true),
        ("<=*", "2.0.0-0", true),
        ("<=*", "1.1.0", true),
        ("<=*", "1.1.0-0", true),
        ("<=*", "1.0.1", true),
        ("<=*", "1.0.1-0", true),
        ("<=*", "1.0.0", true),
        ("<=*", "1.0.0-0", true),
        ("<=*", "0.0.0", true),
        ("<=*", "0.0.0-0", true),
        // <= wildcard minor
        ("<=1", "2.0.0", false),
        ("<=1", "2.0.0-0", false),
        ("<=1", "1.1.0", true),
        ("<=1", "1.1.0-0", true),
        ("<=1", "1.0.1", true),
        ("<=1", "1.0.1-0", true),
        ("<=1", "1.0.0", true),
        ("<=1", "1.0.0-0", true),
        ("<=1", "0.0.0", true),
        ("<=1", "0.0.0-0", true),
        // <= wildcard patch
        ("<=1.1", "2.0.0", false),
        ("<=1.1", "2.0.0-0", false),
        ("<=1.1", "1.1.0", true),
        ("<=1.1", "1.1.0-0", true),
        ("<=1.1", "1.0.1", true),
        ("<=1.1", "1.0.1-0", true),
        ("<=1.1", "1.0.0", true),
        ("<=1.1", "1.0.0-0", true),
        ("<=1.1", "0.0.0", true),
        ("<=1.1", "0.0.0-0", true),
        ("<=1.0", "2.0.0", false),
        ("<=1.0", "2.0.0-0", false),
        ("<=1.0", "1.1.0", false),
        ("<=1.0", "1.1.0-0", false),
        ("<=1.0", "1.0.1", true),
        ("<=1.0", "1.0.1-0", true),
        ("<=1.0", "1.0.0", true),
        ("<=1.0", "1.0.0-0", true),
        ("<=1.0", "0.0.0", true),
        ("<=1.0", "0.0.0-0", true),
        // <= exact
        ("<=1.1.0", "2.0.0", false),
        ("<=1.1.0", "2.0.0-0", false),
        ("<=1.1.0", "1.1.0", true),
        ("<=1.1.0", "1.1.0-0", true),
        ("<=1.1.0", "1.0.1", true),
        ("<=1.1.0", "1.0.1-0", true),
        ("<=1.1.0", "1.0.0", true),
        ("<=1.1.0", "1.0.0-0", true),
        ("<=1.1.0", "0.0.0", true),
        ("<=1.1.0", "0.0.0-0", true),
        ("<=1.1.0-0", "2.0.0", false),
        ("<=1.1.0-0", "2.0.0-0", false),
        ("<=1.1.0-0", "1.1.0", false),
        ("<=1.1.0-0", "1.1.0-0", true),
        ("<=1.1.0-0", "1.0.1", true),
        ("<=1.1.0-0", "1.0.1-0", true),
        ("<=1.1.0-0", "1.0.0", true),
        ("<=1.1.0-0", "1.0.0-0", true),
        ("<=1.1.0-0", "0.0.0", true),
        ("<=1.1.0-0", "0.0.0-0", true),
        ("<=1.0.1", "2.0.0", false),
        ("<=1.0.1", "2.0.0-0", false),
        ("<=1.0.1", "1.1.0", false),
        ("<=1.0.1", "1.1.0-0", false),
        ("<=1.0.1", "1.0.1", true),
        ("<=1.0.1", "1.0.1-0", true),
        ("<=1.0.1", "1.0.0", true),
        ("<=1.0.1", "1.0.0-0", true),
        ("<=1.0.1", "0.0.0", true),
        ("<=1.0.1", "0.0.0-0", true),
        ("<=1.0.1-0", "2.0.0", false),
        ("<=1.0.1-0", "2.0.0-0", false),
        ("<=1.0.1-0", "1.1.0", false),
        ("<=1.0.1-0", "1.1.0-0", false),
        ("<=1.0.1-0", "1.0.1", false),
        ("<=1.0.1-0", "1.0.1-0", true),
        ("<=1.0.1-0", "1.0.0", true),
        ("<=1.0.1-0", "1.0.0-0", true),
        ("<=1.0.1-0", "0.0.0", true),
        ("<=1.0.1-0", "0.0.0-0", true),
        ("<=1.0.0", "2.0.0", false),
        ("<=1.0.0", "2.0.0-0", false),
        ("<=1.0.0", "1.1.0", false),
        ("<=1.0.0", "1.1.0-0", false),
        ("<=1.0.0", "1.0.1", false),
        ("<=1.0.0", "1.0.1-0", false),
        ("<=1.0.0", "1.0.0", true),
        ("<=1.0.0", "1.0.0-0", true),
        ("<=1.0.0", "0.0.0", true),
        ("<=1.0.0", "0.0.0-0", true),
        ("<=1.0.0-0", "2.0.0", false),
        ("<=1.0.0-0", "2.0.0-0", false),
        ("<=1.0.0-0", "1.1.0", false),
        ("<=1.0.0-0", "1.1.0-0", false),
        ("<=1.0.0-0", "1.0.1", false),
        ("<=1.0.0-0", "1.0.1-0", false),
        ("<=1.0.0-0", "1.0.0", false),
        ("<=1.0.0-0", "1.0.0-0", true),
        ("<=1.0.0-0", "0.0.0", true),
        ("<=1.0.0-0", "0.0.0-0", true),
        // https://github.com/microsoft/TypeScript/issues/50909
        (">4.8", "4.9.0-beta", true),
        (">=4.9", "4.9.0-beta", true),
        ("<4.9", "4.9.0-beta", false),
        ("<=4.8", "4.9.0-beta", false),
    ];

    internal static readonly (string Range, string Version, bool Expected)[] ConjunctionCases =
    [
        (">1.0.0 <2.0.0", "1.0.1", true),
        (">1.0.0 <2.0.0", "2.0.0", false),
        (">1.0.0 <2.0.0", "1.0.0", false),
        (">1 >2", "3.0.0", true),
    ];

    internal static readonly (string Range, string Version, bool Expected)[] DisjunctionCases =
    [
        (">1.0.0 || <1.0.0", "1.0.1", true),
        (">1.0.0 || <1.0.0", "0.0.1", true),
        (">1.0.0 || <1.0.0", "1.0.0", false),
        (">1.0.0 || <1.0.0", "0.0.0", true),
        (">=1.0.0 <2.0.0 || >=3.0.0 <4.0.0", "1.0.0", true),
        (">=1.0.0 <2.0.0 || >=3.0.0 <4.0.0", "2.0.0", false),
        (">=1.0.0 <2.0.0 || >=3.0.0 <4.0.0", "3.0.0", true),
    ];

    internal static readonly (string Range, string Version, bool Expected)[] HyphenCases =
    [
        ("1.0.0 - 2.0.0", "1.0.0", true),
        ("1.0.0 - 2.0.0", "1.0.1", true),
        ("1.0.0 - 2.0.0", "2.0.0", true),
        ("1.0.0 - 2.0.0", "2.0.1", false),
        ("1.0.0 - 2.0.0", "0.9.9", false),
        ("1.0.0 - 2.0.0", "3.0.0", false),
    ];

    internal static readonly (string Range, string Version, bool Expected)[] TildeCases =
    [
        ("~0", "0.0.0", true),
        ("~0", "0.1.0", true),
        ("~0", "0.1.2", true),
        ("~0", "0.1.9", true),
        ("~0", "1.0.0", false),
        ("~0.1", "0.1.0", true),
        ("~0.1", "0.1.2", true),
        ("~0.1", "0.1.9", true),
        ("~0.1", "0.2.0", false),
        ("~0.1.2", "0.1.2", true),
        ("~0.1.2", "0.1.9", true),
        ("~0.1.2", "0.2.0", false),
        ("~1.0.0", "1.0.0", true),
        ("~1.0.0", "1.0.1", true),
        ("~1", "1.0.0", true),
        ("~1", "1.2.0", true),
        ("~1", "1.2.3", true),
        ("~1", "0.0.0", false),
        ("~1", "2.0.0", false),
        ("~1.2", "1.2.0", true),
        ("~1.2", "1.2.3", true),
        ("~1.2", "1.1.0", false),
        ("~1.2", "1.3.0", false),
        ("~1.2.3", "1.2.3", true),
        ("~1.2.3", "1.2.9", true),
        ("~1.2.3", "1.1.0", false),
        ("~1.2.3", "1.3.0", false),
    ];

    internal static readonly (string Range, string Version, bool Expected)[] CaretCases =
    [
        ("^0", "0.0.0", true),
        ("^0", "0.1.0", true),
        ("^0", "0.9.0", true),
        ("^0", "0.1.2", true),
        ("^0", "0.1.9", true),
        ("^0", "1.0.0", false),
        ("^0.1", "0.1.0", true),
        ("^0.1", "0.1.2", true),
        ("^0.1", "0.1.9", true),
        ("^0.1.2", "0.1.2", true),
        ("^0.1.2", "0.1.9", true),
        ("^0.1.2", "0.0.0", false),
        ("^0.1.2", "0.2.0", false),
        ("^0.1.2", "1.0.0", false),
        ("^1", "1.0.0", true),
        ("^1", "1.2.0", true),
        ("^1", "1.2.3", true),
        ("^1", "1.9.0", true),
        ("^1", "0.0.0", false),
        ("^1", "2.0.0", false),
        ("^1.2", "1.2.0", true),
        ("^1.2", "1.2.3", true),
        ("^1.2", "1.9.0", true),
        ("^1.2", "1.1.0", false),
        ("^1.2", "2.0.0", false),
        ("^1.2.3", "1.2.3", true),
        ("^1.2.3", "1.9.0", true),
        ("^1.2.3", "1.2.2", false),
        ("^1.2.3", "2.0.0", false),
    ];

    internal static IEnumerable<string> AllRangeTexts()
    {
        foreach (string[] group in WildcardGroups)
        {
            foreach (string range in group)
            {
                yield return range;
            }
        }
        foreach ((string range, _, _) in GoodBadCases)
        {
            yield return range;
        }
        foreach ((string range, _, _) in ComparatorCases)
        {
            yield return range;
        }
        foreach ((string range, _, _) in ConjunctionCases)
        {
            yield return range;
        }
        foreach ((string range, _, _) in DisjunctionCases)
        {
            yield return range;
        }
        foreach ((string range, _, _) in HyphenCases)
        {
            yield return range;
        }
        foreach ((string range, _, _) in TildeCases)
        {
            yield return range;
        }
        foreach ((string range, _, _) in CaretCases)
        {
            yield return range;
        }
    }

    internal static IEnumerable<string> AllVersionTexts()
    {
        foreach ((string input, _, _, _, _, _) in TryParseCases)
        {
            yield return input;
        }
        foreach ((_, _, _, _, _, string expected) in VersionStringCases)
        {
            yield return expected;
        }
        foreach ((string left, string right, _) in CompareCases)
        {
            yield return left;
            yield return right;
        }
        foreach ((_, string[] good, string[] bad) in GoodBadCases)
        {
            foreach (string version in good)
            {
                yield return version;
            }
            foreach (string version in bad)
            {
                yield return version;
            }
        }
        foreach ((_, string version, _) in ComparatorCases.Concat(ConjunctionCases).Concat(DisjunctionCases).Concat(HyphenCases).Concat(TildeCases).Concat(CaretCases))
        {
            yield return version;
        }
    }
}

internal static class UpstreamTests
{
    public static void RunAll()
    {
        RunTryParseSemver();
        RunVersionString();
        RunVersionCompare();
        RunWildcardsHaveSameString();
        RunVersionRanges();
        RunPairCases(UpstreamTestCases.ComparatorCases, "comparators");
        RunPairCases(UpstreamTestCases.ConjunctionCases, "conjunctions");
        RunPairCases(UpstreamTestCases.DisjunctionCases, "disjunctions");
        RunPairCases(UpstreamTestCases.HyphenCases, "hyphens");
        RunPairCases(UpstreamTestCases.TildeCases, "tildes");
        RunPairCases(UpstreamTestCases.CaretCases, "carets");
    }

    private static void RunTryParseSemver()
    {
        foreach ((string input, uint major, uint minor, uint patch, string[]? prerelease, string[]? build) in UpstreamTestCases.TryParseCases)
        {
            (Version version, Exception? error) = Version.TryParseVersion(input);
            Expect(error is null, $"TryParseVersion({input}) returned {error?.Message}");
            Expect(version.Major == major && version.Minor == minor && version.Patch == patch, $"TryParseVersion({input}) numeric fields differed");
            Expect(SameStrings(version.Prerelease, prerelease), $"TryParseVersion({input}) prerelease differed");
            Expect(SameStrings(version.Build, build), $"TryParseVersion({input}) build differed");
        }
    }

    private static void RunVersionString()
    {
        foreach ((uint major, uint minor, uint patch, string[]? prerelease, string[]? build, string expected) in UpstreamTestCases.VersionStringCases)
        {
            var version = new Version(major, minor, patch, prerelease, build);
            Expect(version.ToString() == expected, $"Version.ToString() expected {expected}, got {version}");
        }
    }

    private static void RunVersionCompare()
    {
        foreach ((string leftText, string rightText, int expected) in UpstreamTestCases.CompareCases)
        {
            (Version left, Exception? leftError) = Version.TryParseVersion(leftText);
            (Version right, Exception? rightError) = Version.TryParseVersion(rightText);
            Expect(leftError is null, $"Compare left parse failed for {leftText}: {leftError?.Message}");
            Expect(rightError is null, $"Compare right parse failed for {rightText}: {rightError?.Message}");
            int actual = left.Compare(right);
            Expect(actual == expected, $"Compare({leftText}, {rightText}) expected {expected}, got {actual}");
        }
    }

    private static void RunWildcardsHaveSameString()
    {
        for (int groupIndex = 0; groupIndex < UpstreamTestCases.WildcardGroups.Length; groupIndex++)
        {
            string[] group = UpstreamTestCases.WildcardGroups[groupIndex];
            string? expected = null;
            foreach (string rangeText in group)
            {
                (VersionRange range, bool ok) = VersionRange.TryParseVersionRange(rangeText);
                Expect(ok, $"Wildcard range {rangeText} did not parse");
                string actual = range.ToString();
                expected ??= actual;
                Expect(actual == expected, $"Wildcard range {rangeText} formatted as {actual}, expected {expected}");
            }
        }
    }

    private static void RunVersionRanges()
    {
        foreach ((string rangeText, string[] good, string[] bad) in UpstreamTestCases.GoodBadCases)
        {
            (VersionRange range, bool ok) = VersionRange.TryParseVersionRange(rangeText);
            Expect(ok, $"Range {rangeText} did not parse");
            foreach (string text in good)
            {
                (Version version, Exception? error) = Version.TryParseVersion(text);
                Expect(error is null, $"Good version {text} did not parse: {error?.Message}");
                Expect(range.Test(version), $"{text} should be matched by range {rangeText}");
            }
            foreach (string text in bad)
            {
                (Version version, Exception? error) = Version.TryParseVersion(text);
                Expect(error is null, $"Bad version {text} did not parse: {error?.Message}");
                Expect(!range.Test(version), $"{text} should not be matched by range {rangeText}");
            }
        }
    }

    private static void RunPairCases((string Range, string Version, bool Expected)[] cases, string name)
    {
        foreach ((string rangeText, string versionText, bool expected) in cases)
        {
            (VersionRange range, bool ok) = VersionRange.TryParseVersionRange(rangeText);
            Expect(ok, $"{name} range {rangeText} did not parse");
            (Version version, Exception? error) = Version.TryParseVersion(versionText);
            Expect(error is null, $"{name} version {versionText} did not parse: {error?.Message}");
            bool actual = range.Test(version);
            Expect(actual == expected, $"{name}: version {versionText} in range {rangeText} expected {expected}, got {actual}");
        }
    }

    private static bool SameStrings(string[]? left, string[]? right)
    {
        if (left is null || right is null)
        {
            return left is null && right is null;
        }
        return left.SequenceEqual(right, StringComparer.Ordinal);
    }

    private static void Expect(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidDataException("Ported upstream semver test failed: " + message);
        }
    }
}
