// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: internal/checker/types.go (TypeId and SignatureId).
// Apache-2.0 modifications: ported the package-local 32-bit IDs to C# structs.

using System;

namespace TypeScriptCS.Checker;

/// <summary>Identifies a checker type with an unsigned 32-bit counter value.</summary>
internal readonly record struct TypeId(uint Value) : IComparable<TypeId>
{
    /// <summary>Creates a type ID from its unsigned 32-bit value.</summary>
    public static explicit operator TypeId(uint value) => new(value);

    /// <summary>Returns the unsigned 32-bit value of a type ID.</summary>
    public static explicit operator uint(TypeId value) => value.Value;

    /// <inheritdoc />
    public int CompareTo(TypeId other) => Value.CompareTo(other.Value);

    public static bool operator <(TypeId left, TypeId right) => left.Value < right.Value;

    public static bool operator >(TypeId left, TypeId right) => left.Value > right.Value;

    public static bool operator <=(TypeId left, TypeId right) => left.Value <= right.Value;

    public static bool operator >=(TypeId left, TypeId right) => left.Value >= right.Value;
}

/// <summary>Identifies a checker signature with an unsigned 32-bit counter value.</summary>
internal readonly record struct SignatureId(uint Value) : IComparable<SignatureId>
{
    /// <summary>Creates a signature ID from its unsigned 32-bit value.</summary>
    public static explicit operator SignatureId(uint value) => new(value);

    /// <summary>Returns the unsigned 32-bit value of a signature ID.</summary>
    public static explicit operator uint(SignatureId value) => value.Value;

    /// <inheritdoc />
    public int CompareTo(SignatureId other) => Value.CompareTo(other.Value);

    public static bool operator <(SignatureId left, SignatureId right) => left.Value < right.Value;

    public static bool operator >(SignatureId left, SignatureId right) => left.Value > right.Value;

    public static bool operator <=(SignatureId left, SignatureId right) => left.Value <= right.Value;

    public static bool operator >=(SignatureId left, SignatureId right) => left.Value >= right.Value;
}
