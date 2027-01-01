// Derived from microsoft/TypeScript v7.1.2
// (715a8bf8d11b6ffac48be74167ea8caefa09e7a7), internal/jsnum/pseudobigint.go.
// Licensed under the Apache License, Version 2.0.
// Modified for TypeScriptCS.

using System.Globalization;
using System.Numerics;
using System.Text;

namespace TypeScriptCS.JsNum;

/// <summary>
/// Represents a JavaScript-like bigint as a sign and a base-10 magnitude.
/// The default state of the struct represents zero.
/// </summary>
public readonly struct PseudoBigInt : IEquatable<PseudoBigInt>
{
    private readonly string? base10Value;

    /// <summary>True if the value is a non-zero negative number.</summary>
    public bool Negative { get; init; }

    /// <summary>
    /// The absolute value in base 10 with no leading zeros.
    /// Zero is represented by an empty string.
    /// </summary>
    public string Base10Value
    {
        get => base10Value ?? string.Empty;
        init => base10Value = string.IsNullOrEmpty(value) ? string.Empty : value;
    }

    /// <summary>Initializes a pseudo-bigint from its sign and base-10 magnitude.</summary>
    public PseudoBigInt(bool negative, string base10Value)
    {
        Negative = negative;
        this.base10Value = string.IsNullOrEmpty(base10Value) ? string.Empty : base10Value;
    }

    /// <summary>Creates a canonical pseudo-bigint by removing leading zeros.</summary>
    public static PseudoBigInt NewPseudoBigInt(string value, bool negative)
    {
        value = value.TrimStart('0');
        return new PseudoBigInt(negative && value.Length != 0, value);
    }

    /// <summary>Returns the canonical base-10 representation of this value.</summary>
    public override string ToString()
    {
        if (Base10Value.Length == 0)
        {
            return "0";
        }
        if (Negative)
        {
            return "-" + Base10Value;
        }
        return Base10Value;
    }

    /// <summary>Returns -1, 0, or 1 according to the sign of this value.</summary>
    public int Sign()
    {
        if (Base10Value.Length == 0)
        {
            return 0;
        }
        if (Negative)
        {
            return -1;
        }
        return 1;
    }

    /// <summary>Compares this value with another pseudo-bigint.</summary>
    public int Compare(PseudoBigInt other)
    {
        var c = CompareInts(Sign(), other.Sign());
        if (c != 0)
        {
            return c;
        }

        c = CompareInts(Utf8Length(Base10Value), Utf8Length(other.Base10Value));
        if (c == 0)
        {
            c = CompareUtf8Ordinal(Base10Value, other.Base10Value);
        }
        if (Negative)
        {
            c = -c;
        }
        return c;
    }

    /// <summary>Parses a valid signed bigint literal into a canonical pseudo-bigint.</summary>
    public static PseudoBigInt ParseValidBigInt(string text)
    {
        var negative = text.StartsWith('-');
        if (negative)
        {
            text = text[1..];
        }
        return NewPseudoBigInt(ParsePseudoBigInt(text), negative);
    }

    /// <summary>
    /// Parses a non-negative bigint literal (optionally ending in 'n') into
    /// its canonical base-10 magnitude.
    /// </summary>
    /// <exception cref="FormatException">The prefixed non-decimal literal is invalid.</exception>
    public static string ParsePseudoBigInt(string stringValue)
    {
        if (stringValue.EndsWith('n'))
        {
            stringValue = stringValue[..^1];
        }

        char b1 = '\0';
        if (Utf8Length(stringValue) > 1)
        {
            var bytes = Encoding.UTF8.GetBytes(stringValue);
            b1 = (char)bytes[1];
        }

        switch (b1)
        {
            case 'b':
            case 'B':
            case 'o':
            case 'O':
            case 'x':
            case 'X':
                // Not decimal.
                break;
            default:
                stringValue = stringValue.TrimStart('0');
                if (stringValue.Length == 0)
                {
                    return "0";
                }
                return stringValue;
        }

        if (!TryParseBigIntBaseZero(stringValue, out var bi))
        {
            throw new FormatException($"Failed to parse big int: \"{stringValue}\"");
        }
        return bi.ToString(CultureInfo.InvariantCulture);
    }

    internal static bool TryParseBigIntBaseZero(string text, out BigInteger value)
    {
        value = BigInteger.Zero;
        if (text.Length == 0)
        {
            return false;
        }

        var index = 0;
        var negative = false;
        if (text[0] is '+' or '-')
        {
            negative = text[0] == '-';
            index++;
            if (index == text.Length)
            {
                return false;
            }
        }

        var radix = 10;
        var hasDigit = false;
        var previousWasDigit = false;

        if (index < text.Length && text[index] == '0')
        {
            hasDigit = true;
            previousWasDigit = true;
            index++;
            if (index < text.Length)
            {
                switch (text[index])
                {
                    case 'b':
                    case 'B':
                        radix = 2;
                        hasDigit = false;
                        index++;
                        break;
                    case 'o':
                    case 'O':
                        radix = 8;
                        hasDigit = false;
                        index++;
                        break;
                    case 'x':
                    case 'X':
                        radix = 16;
                        hasDigit = false;
                        index++;
                        break;
                    default:
                        // A leading zero without b/o/x selects octal in Go's base-0 parser.
                        radix = 8;
                        break;
                }
            }
        }

        var invalidSeparator = false;
        var magnitude = BigInteger.Zero;
        for (; index < text.Length; index++)
        {
            var c = text[index];
            if (c == '_')
            {
                if (!previousWasDigit)
                {
                    invalidSeparator = true;
                }
                previousWasDigit = false;
                continue;
            }

            var digit = DigitValue(c);
            if (digit < 0 || digit >= radix)
            {
                return false;
            }

            previousWasDigit = true;
            hasDigit = true;
            magnitude = (magnitude * radix) + digit;
        }

        if (invalidSeparator || !previousWasDigit || !hasDigit)
        {
            return false;
        }

        value = negative ? -magnitude : magnitude;
        return true;
    }

    private static int DigitValue(char c)
    {
        if (c is >= '0' and <= '9')
        {
            return c - '0';
        }
        if (c is >= 'a' and <= 'z')
        {
            return c - 'a' + 10;
        }
        if (c is >= 'A' and <= 'Z')
        {
            return c - 'A' + 10;
        }
        return -1;
    }

    private static int CompareInts(int left, int right) => left < right ? -1 : left > right ? 1 : 0;

    private static int Utf8Length(string value) => Encoding.UTF8.GetByteCount(value);

    private static int CompareUtf8Ordinal(string left, string right)
    {
        var leftBytes = Encoding.UTF8.GetBytes(left);
        var rightBytes = Encoding.UTF8.GetBytes(right);
        var count = Math.Min(leftBytes.Length, rightBytes.Length);
        for (var i = 0; i < count; i++)
        {
            if (leftBytes[i] < rightBytes[i])
            {
                return -1;
            }
            if (leftBytes[i] > rightBytes[i])
            {
                return 1;
            }
        }
        return CompareInts(leftBytes.Length, rightBytes.Length);
    }

    /// <inheritdoc />
    public bool Equals(PseudoBigInt other) =>
        Negative == other.Negative && string.Equals(Base10Value, other.Base10Value, StringComparison.Ordinal);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is PseudoBigInt other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Negative, StringComparer.Ordinal.GetHashCode(Base10Value));

    /// <summary>Compares two pseudo-bigints by value.</summary>
    public static bool operator ==(PseudoBigInt left, PseudoBigInt right) => left.Equals(right);

    /// <summary>Compares two pseudo-bigints by value for inequality.</summary>
    public static bool operator !=(PseudoBigInt left, PseudoBigInt right) => !left.Equals(right);
}
