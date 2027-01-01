// Apache-2.0 modifications
// Ported from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/diagnostics/diagnostics.go.

namespace TypeScriptCS.Diagnostics;

/// <summary>Identifies a diagnostic message by its stable upstream key.</summary>
public readonly struct Key : IEquatable<Key>
{
    private readonly string? _value;

    /// <summary>Initializes a diagnostic key.</summary>
    public Key(string? value)
    {
        _value = value;
    }

    /// <summary>Gets the stable key text; the default value is the empty string.</summary>
    public string Value => _value ?? string.Empty;

    /// <summary>Converts a string to a diagnostic key.</summary>
    public static implicit operator Key(string? value) => new(value);

    /// <summary>Converts a diagnostic key to its string value.</summary>
    public static explicit operator string(Key key) => key.Value;

    /// <inheritdoc />
    public bool Equals(Key other) => string.Equals(Value, other.Value, StringComparison.Ordinal);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is Key other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Value);

    /// <inheritdoc />
    public override string ToString() => Value;

    /// <summary>Tests two keys for ordinal equality.</summary>
    public static bool operator ==(Key left, Key right) => left.Equals(right);

    /// <summary>Tests two keys for ordinal inequality.</summary>
    public static bool operator !=(Key left, Key right) => !left.Equals(right);
}
