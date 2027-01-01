// Derived from microsoft/TypeScript v7.1.2
// (715a8bf8d11b6ffac48be74167ea8caefa09e7a7), internal/jsnum/jsnum.go.
// Licensed under the Apache License, Version 2.0.
// Modified for TypeScriptCS.

using System.Globalization;
using System.Numerics;

namespace TypeScriptCS.JsNum;

/// <summary>
/// Represents a JavaScript-like number.
/// </summary>
/// <remarks>
/// Operations exposed by this type follow JavaScript number semantics. Other
/// operations should use this type's methods instead of relying on CLR
/// numeric conversions alone.
/// </remarks>
public readonly partial struct Number : IEquatable<Number>
{
    /// <summary>The largest integer that is exactly representable as a JavaScript number.</summary>
    public static readonly Number MaxSafeInteger = new((1L << 53) - 1);

    /// <summary>The smallest integer that is exactly representable as a JavaScript number.</summary>
    public static readonly Number MinSafeInteger = new(-MaxSafeInteger.Value);

    private const ulong NaNBits = 0x7FF8000000000001UL;

    /// <summary>Gets the IEEE 754 double-precision value.</summary>
    public double Value { get; }

    /// <summary>Initializes a number from an IEEE 754 double-precision value.</summary>
    public Number(double value)
    {
        Value = value;
    }

    /// <summary>Converts a double-precision value to a <see cref="Number"/>.</summary>
    public static implicit operator Number(double value) => new(value);

    /// <summary>Converts a <see cref="Number"/> to its double-precision value.</summary>
    public static implicit operator double(Number value) => value.Value;

    /// <summary>Returns the JavaScript NaN number with Go's canonical bit pattern.</summary>
    public static Number NaN() => new(BitConverter.UInt64BitsToDouble(NaNBits));

    /// <summary>Returns positive or negative infinity according to the sign argument.</summary>
    public static Number Inf(int sign) =>
        new(sign >= 0 ? double.PositiveInfinity : double.NegativeInfinity);

    /// <summary>Reports whether this number is NaN.</summary>
    public bool IsNaN() => double.IsNaN(Value);

    /// <summary>Reports whether this number is positive or negative infinity.</summary>
    public bool IsInf() => double.IsInfinity(Value);

    internal static bool IsNonFinite(double x)
    {
        // Equivalent to math.IsNaN(x) || math.IsInf(x, 0) in one operation.
        const ulong mask = 0x7FF0000000000000UL;
        return (BitConverter.DoubleToUInt64Bits(x) & mask) == mask;
    }

    // https://tc39.es/ecma262/2024/multipage/abstract-operations.html#sec-touint32
    internal uint ToUint32()
    {
        // The only difference between ToUint32 and ToInt32 is the interpretation of the bits.
        return unchecked((uint)ToInt32());
    }

    // https://tc39.es/ecma262/2024/multipage/abstract-operations.html#sec-toint32
    internal int ToInt32()
    {
        var x = Value;

        // Fast path: if the number is integral and in int32 range, it needs no mapping.
        if (x >= int.MinValue && x <= int.MaxValue)
        {
            var smi = (int)x;
            if ((double)smi == x)
            {
                return smi;
            }
        }

        // If number is not finite, return +0. Zero was covered by the test above.
        if (IsNonFinite(x))
        {
            return 0;
        }

        // Let int be truncate(ℝ(number)), then let int32bit be int modulo 2**32.
        x = Math.Truncate(x);
        x %= 4294967296.0;

        // If int32bit >= 2**31, return int32bit - 2**32; otherwise return int32bit.
        return unchecked((int)(long)x);
    }

    internal uint ToShiftCount() => ToUint32() & 31U;

    // https://tc39.es/ecma262/2024/multipage/ecmascript-data-types-and-values.html#sec-numeric-types-number-signedRightShift
    /// <summary>Performs a JavaScript signed right shift.</summary>
    public Number SignedRightShift(Number y)
    {
        var shift = (int)y.ToShiftCount();
        return new Number(ToInt32() >> shift);
    }

    // https://tc39.es/ecma262/2024/multipage/ecmascript-data-types-and-values.html#sec-numeric-types-number-unsignedRightShift
    /// <summary>Performs a JavaScript unsigned right shift.</summary>
    public Number UnsignedRightShift(Number y)
    {
        var shift = (int)y.ToShiftCount();
        return new Number(ToUint32() >> shift);
    }

    // https://tc39.es/ecma262/2024/multipage/ecmascript-data-types-and-values.html#sec-numeric-types-number-leftShift
    /// <summary>Performs a JavaScript left shift.</summary>
    public Number LeftShift(Number y)
    {
        var shift = (int)y.ToShiftCount();
        var result = unchecked((uint)ToInt32() << shift);
        return new Number(unchecked((int)result));
    }

    // https://tc39.es/ecma262/2024/multipage/ecmascript-data-types-and-values.html#sec-numeric-types-number-bitwiseNOT
    /// <summary>Performs a JavaScript bitwise NOT.</summary>
    public Number BitwiseNOT() => new(~ToInt32());

    // The following operations are implemented as number::bitwiseOp.

    // https://tc39.es/ecma262/2024/multipage/ecmascript-data-types-and-values.html#sec-numeric-types-number-bitwiseOR
    /// <summary>Performs a JavaScript bitwise OR.</summary>
    public Number BitwiseOR(Number y) => new(ToInt32() | y.ToInt32());

    // https://tc39.es/ecma262/2024/multipage/ecmascript-data-types-and-values.html#sec-numeric-types-number-bitwiseAND
    /// <summary>Performs a JavaScript bitwise AND.</summary>
    public Number BitwiseAND(Number y) => new(ToInt32() & y.ToInt32());

    // https://tc39.es/ecma262/2024/multipage/ecmascript-data-types-and-values.html#sec-numeric-types-number-bitwiseXOR
    /// <summary>Performs a JavaScript bitwise XOR.</summary>
    public Number BitwiseXOR(Number y) => new(ToInt32() ^ y.ToInt32());

    internal Number Trunc() => new(Math.Truncate(Value));

    /// <summary>Returns the largest integral value less than or equal to this number.</summary>
    public Number Floor() => new(Math.Floor(Value));

    /// <summary>Returns the absolute value of this number.</summary>
    public Number Abs() => new(Math.Abs(Value));

    internal static readonly Number NegativeZero =
        new(BitConverter.UInt64BitsToDouble(0x8000000000000000UL));

    // https://tc39.es/ecma262/2024/multipage/ecmascript-data-types-and-values.html#sec-numeric-types-number-remainder
    /// <summary>Computes the JavaScript remainder of dividing this number by <paramref name="d"/>.</summary>
    public Number Remainder(Number d)
    {
        if (IsNaN() || d.IsNaN())
        {
            return NaN();
        }
        if (IsInf())
        {
            return NaN();
        }
        if (d.IsInf())
        {
            return this;
        }
        if (d.Value == 0)
        {
            return NaN();
        }
        if (Value == 0)
        {
            return this;
        }
        return new Number(Value % d.Value);
    }

    // https://tc39.es/ecma262/2024/multipage/ecmascript-data-types-and-values.html#sec-numeric-types-number-exponentiate
    /// <summary>Raises this number to the specified exponent using JavaScript semantics.</summary>
    public Number Exponentiate(Number exponent)
    {
        if ((this == new Number(1) || this == new Number(-1)) && exponent.IsInf())
        {
            return NaN();
        }
        if (this == new Number(1) && exponent.IsNaN())
        {
            return NaN();
        }

        var b = Value;
        var e = exponent.Value;

        // For integral base and exponent where the result exceeds 53 bits,
        // Math.Pow can be off by multiple ULPs compared with JavaScript engines.
        // Use exact big-integer arithmetic followed by IEEE 754 rounding, matching
        // the Go implementation's 256-bit big.Float intermediate precision.
        // The upper bound is exclusive because long.MaxValue rounds to 2^63 as a double.
        if (b >= (double)long.MinValue && b < 9223372036854775808.0 && b == Math.Truncate(b) &&
            e >= 0 && e < 9223372036854775808.0 && e == Math.Truncate(e) && !double.IsInfinity(e))
        {
            var magnitude = e * GoMath.Log2(Math.Abs(b));
            if (magnitude > 53 && magnitude <= GoMath.Log2(double.MaxValue))
            {
                var result = BigIntegerPow(new BigInteger((long)b), new BigInteger((long)e));
                return new Number(BigIntegerToDoubleAt256BitPrecision(result));
            }
        }

        return new Number(GoMath.Pow(b, e));
    }

    private static BigInteger BigIntegerPow(BigInteger baseValue, BigInteger exponent)
    {
        var result = BigInteger.One;
        while (exponent > BigInteger.Zero)
        {
            if (!exponent.IsEven)
            {
                result *= baseValue;
            }
            exponent >>= 1;
            if (exponent > BigInteger.Zero)
            {
                baseValue *= baseValue;
            }
        }
        return result;
    }

    /// <summary>
    /// Mirrors math/big.Float.SetPrec(256).SetInt(value).Float64().
    /// </summary>
    private static double BigIntegerToDoubleAt256BitPrecision(BigInteger value)
    {
        if (value.IsZero)
        {
            return 0.0;
        }

        var negative = value.Sign < 0;
        var magnitude = BigInteger.Abs(value);
        var bitLength = magnitude.GetBitLength();

        if (bitLength > 256)
        {
            var shift = checked((int)(bitLength - 256));
            var significand = magnitude >> shift;
            var remainder = magnitude - (significand << shift);
            var halfway = BigInteger.One << (shift - 1);
            if (remainder > halfway || (remainder == halfway && !significand.IsEven))
            {
                significand += BigInteger.One;
            }
            magnitude = significand << shift;
        }

        return BigIntegerToDouble(negative ? -magnitude : magnitude);
    }

    /// <summary>
    /// Rounds a signed integer to IEEE 754 binary64 using round-to-nearest-even,
    /// matching math/big.Int.Float64.
    /// </summary>
    private static double BigIntegerToDouble(BigInteger value)
    {
        if (value.IsZero)
        {
            return 0.0;
        }

        var negative = value.Sign < 0;
        var magnitude = BigInteger.Abs(value);
        var bitLength = magnitude.GetBitLength();

        if (bitLength <= 53)
        {
            var exact = (double)(ulong)magnitude;
            return negative ? -exact : exact;
        }

        var shift = checked((int)(bitLength - 53));
        var significand = magnitude >> shift;
        var remainder = magnitude - (significand << shift);
        var halfway = BigInteger.One << (shift - 1);
        if (remainder > halfway || (remainder == halfway && !significand.IsEven))
        {
            significand += BigInteger.One;
            if (significand.GetBitLength() > 53)
            {
                significand >>= 1;
                shift++;
            }
        }

        if (shift >= 972)
        {
            return negative ? double.NegativeInfinity : double.PositiveInfinity;
        }

        var mask52 = (BigInteger.One << 52) - BigInteger.One;
        var bits = ((ulong)(shift + 1075) << 52) | (ulong)(significand & mask52);
        if (negative)
        {
            bits |= 0x8000000000000000UL;
        }
        return BitConverter.UInt64BitsToDouble(bits);
    }

    /// <inheritdoc />
    public bool Equals(Number other) => Value == other.Value;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is Number other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => Value.GetHashCode();

    /// <summary>IEEE 754 equality: NaN is unequal to every value, and signed zeros are equal.</summary>
    public static bool operator ==(Number left, Number right) => left.Value == right.Value;

    /// <summary>IEEE 754 inequality.</summary>
    public static bool operator !=(Number left, Number right) => left.Value != right.Value;
}
