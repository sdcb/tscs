// Derived from the Go standard library math package (go1.26.2):
// pow.go, exp_amd64.s, log_amd64.s, log10.go, frexp.go, ldexp.go,
// modf.go, and bits.go.
//
// Copyright 2009 The Go Authors.
//
// Redistribution and use in source and binary forms, with or without
// modification, are permitted provided that the following conditions are met:
//   - Redistributions of source code must retain the above copyright notice,
//     this list of conditions and the following disclaimer.
//   - Redistributions in binary form must reproduce the above copyright
//     notice, this list of conditions and the following disclaimer in the
//     documentation and/or other materials provided with the distribution.
//   - Neither the name of Google LLC nor the names of its contributors may be
//     used to endorse or promote products derived from this software without
//     specific prior written permission.
//
// THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS"
// AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE
// IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE
// ARE DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT OWNER OR CONTRIBUTORS BE
// LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR
// CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF
// SUBSTITUTE GOODS OR SERVICES; LOSS OF USE, DATA, OR PROFITS; OR BUSINESS
// INTERRUPTION) HOWEVER CAUSED AND ON ANY THEORY OF LIABILITY, WHETHER IN
// CONTRACT, STRICT LIABILITY, OR TORT (INCLUDING NEGLIGENCE OR OTHERWISE)
// ARISING IN ANY WAY OUT OF THE USE OF THIS SOFTWARE, EVEN IF ADVISED OF THE
// POSSIBILITY OF SUCH DAMAGE.
//
// The ArchExp constants and method originate from SLEEF, placed in the
// public domain. Modified for TypeScriptCS inside the Apache-2.0 jsnum
// migration.

using System.Runtime.Intrinsics.X86;

namespace TypeScriptCS.JsNum;

/// <summary>
/// Internal ports of the Go math routines used by jsnum. Keeping these
/// routines here preserves the exact rounding behavior of Go's math.Pow.
/// </summary>
internal static class GoMath
{
    private const ulong PositiveInfinityBits = 0x7FF0000000000000UL;
    private const ulong NegativeInfinityBits = 0xFFF0000000000000UL;
    private const ulong SignMask = 0x8000000000000000UL;
    private const ulong MagnitudeMask = 0x7FFFFFFFFFFFFFFFUL;
    private const ulong FractionMask = 0x000FFFFFFFFFFFFFUL;
    private const ulong ExponentMask = 0x7FFUL;
    private const int ExponentShift = 52;
    private const int Bias = 1023;
    private const double Log2E = 1.4426950408889634073599246810018920;
    private const double SmallestNormal = 2.2250738585072014e-308;
    private const double Sqrt2Over2 = 0.70710678118654752440;

    private static readonly bool UseFma = Avx.IsSupported && Fma.IsSupported;

    private static readonly double LogLn2Hi = FromBits(0x3FE62E42FEE00000UL);
    private static readonly double LogLn2Lo = FromBits(0x3DEA39EF35793C76UL);
    private static readonly double LogL1 = FromBits(0x3FE5555555555593UL);
    private static readonly double LogL2 = FromBits(0x3FD999999997FA04UL);
    private static readonly double LogL3 = FromBits(0x3FD2492494229359UL);
    private static readonly double LogL4 = FromBits(0x3FCC71C51D8E78AFUL);
    private static readonly double LogL5 = FromBits(0x3FC7466496CB03DEUL);
    private static readonly double LogL6 = FromBits(0x3FC39A09D078C69FUL);
    private static readonly double LogL7 = FromBits(0x3FC2F112DF3E5244UL);

    private static double FromBits(ulong bits) => BitConverter.UInt64BitsToDouble(bits);

    private static ulong Bits(double value) => BitConverter.DoubleToUInt64Bits(value);

    private static double NaN() => FromBits(0x7FF8000000000001UL);

    private static double Inf(int sign) => sign >= 0 ? double.PositiveInfinity : double.NegativeInfinity;

    private static bool IsNaN(double value) => double.IsNaN(value);

    private static bool Signbit(double value) => (long)Bits(value) < 0;

    private static bool IsInf(double value, int sign)
    {
        if (sign == 0)
        {
            value = Abs(value);
        }
        else if (sign < 0)
        {
            value = -value;
        }
        return value > double.MaxValue;
    }

    private static double Abs(double value) => FromBits(Bits(value) & MagnitudeMask);

    private static (double Fraction, int Exponent) Normalize(double value)
    {
        if (Abs(value) < SmallestNormal)
        {
            return (value * 4503599627370496.0, -52);
        }
        return (value, 0);
    }

    private static (double Fraction, int Exponent) Frexp(double value)
    {
        if (value == 0)
        {
            return (value, 0);
        }
        if (IsInf(value, 0) || IsNaN(value))
        {
            return (value, 0);
        }

        int exp;
        (value, exp) = Normalize(value);
        var bits = Bits(value);
        exp += (int)((bits >> ExponentShift) & ExponentMask) - Bias + 1;
        bits &= ~(ExponentMask << ExponentShift);
        bits |= (ulong)(-1 + Bias) << ExponentShift;
        return (FromBits(bits), exp);
    }

    private static double Ldexp(double fraction, int exp)
    {
        if (fraction == 0)
        {
            return fraction;
        }
        if (IsInf(fraction, 0) || IsNaN(fraction))
        {
            return fraction;
        }

        int extraExponent;
        (fraction, extraExponent) = Normalize(fraction);
        exp += extraExponent;
        var bits = Bits(fraction);
        exp += (int)((bits >> ExponentShift) & ExponentMask) - Bias;
        if (exp < -1075)
        {
            return Math.CopySign(0.0, fraction);
        }
        if (exp > 1023)
        {
            return fraction < 0 ? Inf(-1) : Inf(1);
        }

        double scale = 1.0;
        if (exp < -1022)
        {
            exp += 53;
            scale = 1.0 / 9007199254740992.0;
        }
        bits &= ~(ExponentMask << ExponentShift);
        bits |= (ulong)(exp + Bias) << ExponentShift;
        return scale * FromBits(bits);
    }

    private static double Trunc(double value) => Math.Truncate(value);

    private static (double Integer, double Fraction) Modf(double value)
    {
        var integer = Trunc(value);
        var fraction = Math.CopySign(value - integer, value);
        return (integer, fraction);
    }

    private static bool IsOddInteger(double value)
    {
        if (Abs(value) >= 9007199254740992.0)
        {
            return false;
        }
        var (xi, xf) = Modf(value);
        return xf == 0 && (((long)xi) & 1L) == 1L;
    }

    private static double Sqrt(double value)
    {
        if (value == 0 || IsNaN(value) || IsInf(value, 1))
        {
            return value;
        }
        if (value < 0)
        {
            return NaN();
        }
        return Math.Sqrt(value);
    }

    // Port of math.archExp from exp_amd64.s.
    internal static double Exp(double x)
    {
        const double ArchLn2Upper = 0.69314718055966295651160180568695068359375;
        const double ArchLn2Lower = 0.28235290563031577122588448175013436025525412068e-12;
        const double ArchLog2E = 1.4426950408889634073599246810018920;
        const double Overflow = 7.09782712893384e+02;
        const double P1 = 1.6666666666666666667e-1;
        const double P2 = 4.1666666666666666667e-2;
        const double P3 = 8.3333333333333333333e-3;
        const double P4 = 1.3888888888888888889e-3;
        const double P5 = 1.9841269841269841270e-4;
        const double P6 = 2.4801587301587301587e-5;

        var bits = Bits(x);
        var magnitudeBits = bits & MagnitudeMask;
        if (magnitudeBits >= PositiveInfinityBits)
        {
            if (bits == NegativeInfinityBits)
            {
                return 0.0;
            }
            return x;
        }
        if (x > Overflow)
        {
            return double.PositiveInfinity;
        }

        var scaled = ArchLog2E * x;
        // CVTSD2SL uses the default MXCSR round-to-nearest-even mode.
        var exponent = (int)Math.Round(scaled, MidpointRounding.ToEven);
        var exponentDouble = (double)exponent;

        double x0;
        if (UseFma)
        {
            x0 = Math.FusedMultiplyAdd(-exponentDouble, ArchLn2Upper, x);
            x0 = Math.FusedMultiplyAdd(-exponentDouble, ArchLn2Lower, x0);
        }
        else
        {
            x0 = x - (ArchLn2Upper * exponentDouble);
            x0 -= ArchLn2Lower * exponentDouble;
        }

        x0 *= 0.0625;
        var x1 = P6;
        if (UseFma)
        {
            x1 = Math.FusedMultiplyAdd(x1, x0, P5);
            x1 = Math.FusedMultiplyAdd(x1, x0, P4);
            x1 = Math.FusedMultiplyAdd(x1, x0, P3);
            x1 = Math.FusedMultiplyAdd(x1, x0, P2);
            x1 = Math.FusedMultiplyAdd(x1, x0, P1);
            x1 = Math.FusedMultiplyAdd(x1, x0, 0.5);
            x1 = Math.FusedMultiplyAdd(x1, x0, 1.0);
        }
        else
        {
            x1 *= x0;
            x1 += P5;
            x1 *= x0;
            x1 += P4;
            x1 *= x0;
            x1 += P3;
            x1 *= x0;
            x1 += P2;
            x1 *= x0;
            x1 += P1;
            x1 *= x0;
            x1 += 0.5;
            x1 *= x0;
            x1 += 1.0;
        }
        x0 *= x1;

        if (UseFma)
        {
            for (var i = 0; i < 3; i++)
            {
                var factor = 2.0 + x0;
                x0 *= factor;
            }
            var lastFactor = 2.0 + x0;
            x0 = Math.FusedMultiplyAdd(x0, lastFactor, 1.0);
        }
        else
        {
            for (var i = 0; i < 4; i++)
            {
                var factor = 2.0 + x0;
                x0 *= factor;
            }
            x0 += 1.0;
        }

        var biasedExponent = exponent + 0x3FF;
        if (biasedExponent <= 0)
        {
            if (biasedExponent < -52)
            {
                return 0.0;
            }
            biasedExponent += 0x3FE;
            var firstScale = FromBits((ulong)(uint)biasedExponent << ExponentShift);
            x0 *= firstScale;
            var secondScale = FromBits(1UL << ExponentShift);
            return x0 * secondScale;
        }
        if (biasedExponent >= 0x7FF)
        {
            return double.PositiveInfinity;
        }
        var scale = FromBits((ulong)(uint)biasedExponent << ExponentShift);
        return x0 * scale;
    }

    // Port of math.archLog from log_amd64.s.
    internal static double Log(double x)
    {
        var bits = Bits(x);
        var magnitudeBits = bits & MagnitudeMask;
        if (magnitudeBits == 0)
        {
            return double.NegativeInfinity;
        }
        if ((long)bits < 0)
        {
            return NaN();
        }
        if (bits >= PositiveInfinityBits)
        {
            return x;
        }

        var fractionBits = (bits & FractionMask) | 0x3FE0000000000000UL;
        var exponent = (int)((bits >> ExponentShift) & ExponentMask) - 0x3FE;
        var f1 = FromBits(fractionBits);
        var k = (double)exponent;
        if (f1 < Sqrt2Over2)
        {
            exponent--;
            k -= 1.0;
            f1 *= 2.0;
        }

        var f = f1 - 1.0;
        var s = f / (2.0 + f);
        var s2 = s * s;
        var s4 = s2 * s2;

        var x6 = LogL7;
        x6 *= s4;
        x6 += LogL5;
        x6 *= s4;
        x6 += LogL3;
        x6 *= s4;
        x6 += LogL1;
        var t1 = s2 * x6;

        x6 = LogL6;
        x6 *= s4;
        x6 += LogL4;
        x6 *= s4;
        x6 += LogL2;
        var t2 = s4 * x6;

        var r = t1 + t2;
        var hfsq = (0.5 * f) * f;
        r += hfsq;
        var sTimesR = s * r;
        var kLn2Lo = k * LogLn2Lo;
        sTimesR += kLn2Lo;
        var correction = hfsq - sTimesR;
        correction -= f;
        var kLn2Hi = k * LogLn2Hi;
        return kLn2Hi - correction;
    }

    // Port of math.log2 in log10.go, using the Go Frexp/Log routines above.
    internal static double Log2(double x)
    {
        var (fraction, exp) = Frexp(x);
        if (fraction == 0.5)
        {
            return exp - 1;
        }
        return (Log(fraction) * Log2E) + exp;
    }

    // Port of math.Pow and math.pow in pow.go.
    internal static double Pow(double x, double y)
    {
        if (y == 0 || x == 1)
        {
            return 1;
        }
        if (y == 1)
        {
            return x;
        }
        if (IsNaN(x) || IsNaN(y))
        {
            return NaN();
        }
        if (x == 0)
        {
            if (y < 0)
            {
                if (Signbit(x) && IsOddInteger(y))
                {
                    return Inf(-1);
                }
                return Inf(1);
            }
            if (y > 0)
            {
                if (Signbit(x) && IsOddInteger(y))
                {
                    return x;
                }
                return 0;
            }
        }
        else if (IsInf(y, 0))
        {
            if (x == -1)
            {
                return 1;
            }
            if ((Abs(x) < 1) == IsInf(y, 1))
            {
                return 0;
            }
            return Inf(1);
        }
        else if (IsInf(x, 0))
        {
            if (IsInf(x, -1))
            {
                return Pow(1 / x, -y);
            }
            if (y < 0)
            {
                return 0;
            }
            if (y > 0)
            {
                return Inf(1);
            }
        }
        else if (y == 0.5)
        {
            return Sqrt(x);
        }
        else if (y == -0.5)
        {
            return 1 / Sqrt(x);
        }

        var (yi, yf) = Modf(Abs(y));
        if (yf != 0 && x < 0)
        {
            return NaN();
        }
        if (yi >= 9223372036854775808.0)
        {
            if (x == -1)
            {
                return 1;
            }
            if ((Abs(x) < 1) == (y > 0))
            {
                return 0;
            }
            return Inf(1);
        }

        var a1 = 1.0;
        var ae = 0;
        if (yf != 0)
        {
            if (yf > 0.5)
            {
                yf--;
                yi++;
            }
            a1 = Exp(yf * Log(x));
        }

        var (x1, xe) = Frexp(x);
        for (var i = (long)yi; i != 0; i >>= 1)
        {
            if (xe < -(1 << 12) || (1 << 12) < xe)
            {
                ae += xe;
                break;
            }
            if ((i & 1) == 1)
            {
                a1 *= x1;
                ae += xe;
            }
            x1 *= x1;
            xe <<= 1;
            if (x1 < 0.5)
            {
                x1 += x1;
                xe--;
            }
        }

        if (y < 0)
        {
            a1 = 1 / a1;
            ae = -ae;
        }
        return Ldexp(a1, ae);
    }
}
