// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Upstream sources: internal/tsoptions/declarations_generated.go,
// internal/core/options_generated.go, internal/core/tristate.go
// English documentation is part of the TypeScriptCS port.

namespace TypeScriptCS.TsOptions;

/// <summary>
/// A width-preserving descriptor retained only for an upstream Core enum value whose real enum
/// type is not yet present in mainline Core (currently core.Tristate.TSUnknown). Available Core
/// enums are referenced directly instead. Equality and hashing use the upstream enum type and
/// numeric value, matching Go enum equality; the member spelling and bit width are provenance
/// metadata and do not participate in identity.
/// </summary>
internal readonly struct OptionEnumValue : IEquatable<OptionEnumValue>
{
    internal OptionEnumValue(string typeName, string memberName, long numericValue, int bitWidth)
    {
        TypeName = typeName;
        MemberName = memberName;
        NumericValue = numericValue;
        BitWidth = bitWidth;
    }

    internal string TypeName { get; }

    internal string MemberName { get; }

    internal long NumericValue { get; }

    internal int BitWidth { get; }

    public bool Equals(OptionEnumValue other) =>
        string.Equals(TypeName, other.TypeName, StringComparison.Ordinal) &&
        NumericValue == other.NumericValue;

    public override bool Equals(object? obj) =>
        obj is OptionEnumValue other && Equals(other);

    public override int GetHashCode() =>
        HashCode.Combine(StringComparer.Ordinal.GetHashCode(TypeName), NumericValue);

    public static bool operator ==(OptionEnumValue left, OptionEnumValue right) => left.Equals(right);

    public static bool operator !=(OptionEnumValue left, OptionEnumValue right) => !left.Equals(right);

    public override string ToString() => $"{TypeName}.{MemberName}";
}
