// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: internal/checker/types.go.
// Apache-2.0 modifications: ported to C# as a sbyte-backed enum; Ternary member prefix removed.

namespace TypeScriptCS.Checker;

// Ternary values are defined such that
// x & y picks the lesser in the order False < Unknown < Maybe < True, and
// x | y picks the greater in the order False < Unknown < Maybe < True.
// Generally, Ternary.Maybe is used as the result of a relation that depends on itself, and
// Ternary.Unknown is used as the result of a variance check that depends on itself. We make
// a distinction because we don't want to cache circular variance check results.
public enum Ternary : sbyte
{
    False   = 0,
    Unknown = 1,
    Maybe   = 3,
    True    = -1,
}
