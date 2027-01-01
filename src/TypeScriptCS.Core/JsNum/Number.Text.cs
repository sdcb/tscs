// Derived from microsoft/TypeScript v7.1.2
// (715a8bf8d11b6ffac48be74167ea8caefa09e7a7), internal/jsnum/string.go.
// Licensed under the Apache License, Version 2.0.
// Modified for TypeScriptCS.

using System.Buffers;
using System.Globalization;
using System.Numerics;
using System.Text;

namespace TypeScriptCS.JsNum;

public readonly partial struct Number
{
    internal static readonly InvalidOperationException ErrUnknownPrefix = new("unknown number prefix");

    // https://tc39.es/ecma262/2024/multipage/ecmascript-data-types-and-values.html#sec-numeric-types-number-tostring
    /// <summary>Converts this number to its JavaScript string representation.</summary>
    public override string ToString()
    {
        if (IsNaN())
        {
            return "NaN";
        }
        if (IsInf())
        {
            return Value < 0 ? "-Infinity" : "Infinity";
        }

        // Fast path: for safe integers, directly convert to string.
        if (Value >= MinSafeInteger.Value && Value <= MaxSafeInteger.Value)
        {
            var i = (long)Value;
            if ((double)i == Value)
            {
                return i.ToString(CultureInfo.InvariantCulture);
            }
        }

        // Otherwise, match the Go json/v2 float64 formatting used by upstream.
        return FormatJsonNumber(Value);
    }

    private static string FormatJsonNumber(double value)
    {
        var negative = value < 0;
        var raw = Math.Abs(value).ToString("R", CultureInfo.InvariantCulture);

        var exponent = 0;
        var exponentIndex = raw.IndexOfAny(['E', 'e']);
        if (exponentIndex >= 0)
        {
            exponent = int.Parse(raw.AsSpan(exponentIndex + 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
            raw = raw[..exponentIndex];
        }

        var dotIndex = raw.IndexOf('.');
        string digits;
        var fractionalDigits = 0;
        if (dotIndex >= 0)
        {
            fractionalDigits = raw.Length - dotIndex - 1;
            digits = raw.Remove(dotIndex, 1);
        }
        else
        {
            digits = raw;
        }

        // n is the decimal point position in the ECMAScript Number::toString algorithm.
        var n = digits.Length - fractionalDigits + exponent;
        var leadingZeros = 0;
        while (leadingZeros < digits.Length && digits[leadingZeros] == '0')
        {
            leadingZeros++;
        }
        digits = digits[leadingZeros..];
        n -= leadingZeros;
        digits = digits.TrimEnd('0');

        var sign = negative ? "-" : string.Empty;
        var k = digits.Length;
        if (n > -6 && n <= 21)
        {
            if (k <= n)
            {
                return sign + digits + new string('0', n - k);
            }
            if (n > 0)
            {
                return sign + digits[..n] + "." + digits[n..];
            }
            return sign + "0." + new string('0', -n) + digits;
        }

        var scientificExponent = n - 1;
        var mantissa = k == 1 ? digits : digits[..1] + "." + digits[1..];
        var exponentSign = scientificExponent >= 0 ? "+" : string.Empty;
        return sign + mantissa + "e" + exponentSign + scientificExponent.ToString(CultureInfo.InvariantCulture);
    }

    // https://tc39.es/ecma262/2024/multipage/abstract-operations.html#sec-stringtonumber
    /// <summary>Converts a string to a number using JavaScript StringToNumber semantics.</summary>
    public static Number FromString(string s)
    {
        // The strategy mirrors upstream: validate the JavaScript grammar, then split
        // the literal into a form accepted by the runtime's correctly-rounded parser.
        s = TrimFunc(s, IsStrWhiteSpace);

        switch (s)
        {
            case "":
                return new Number(0);
            case "Infinity":
            case "+Infinity":
                return Inf(1);
            case "-Infinity":
                return Inf(-1);
        }

        foreach (var rune in s.EnumerateRunes())
        {
            if (!IsNumberRune(rune.Value))
            {
                return NaN();
            }
        }

        if (TryParseInt(s, out var integer))
        {
            return integer;
        }

        // Cut this off first so we can ensure -0 is returned as -0.
        var negative = s.StartsWith('-');
        if (negative)
        {
            s = s[1..];
        }
        else if (s.StartsWith('+'))
        {
            s = s[1..];
        }

        var first = DecodeFirstRune(s);
        if ((first < '0' || first > '9') && first != '.')
        {
            return NaN();
        }

        var f = ParseFloatString(s);
        if (double.IsNaN(f))
        {
            return NaN();
        }

        var sign = negative ? -1.0 : 1.0;
        return new Number(Math.CopySign(f, sign));
    }

    /// <summary>Reports whether name is the canonical string form of a number.</summary>
    public static bool IsNumericLiteralName(string name) => FromString(name).ToString() == name;

    internal static bool IsStrWhiteSpace(int r)
    {
        // This differs from stringutil.IsWhiteSpaceLike.
        // https://tc39.es/ecma262/2024/multipage/ecmascript-language-lexical-grammar.html#prod-LineTerminator
        // https://tc39.es/ecma262/2024/multipage/ecmascript-language-lexical-grammar.html#prod-WhiteSpace
        switch (r)
        {
            // LineTerminator
            case '\n':
            case '\r':
            case 0x2028:
            case 0x2029:
            // WhiteSpace
            case '\t':
            case '\v':
            case '\f':
            case 0xFEFF:
                return true;
        }

        // WhiteSpace
        if (r < 0 || r > 0x10FFFF || r is >= 0xD800 and <= 0xDFFF)
        {
            return false;
        }
        return CharUnicodeInfo.GetUnicodeCategory(r) == UnicodeCategory.SpaceSeparator;
    }

    internal static bool TryParseInt(string s, out Number value)
    {
        long i = 0;
        var parseSucceeded = false;
        var hasIntResult = false;

        if (s.Length > 2)
        {
            var prefix = s[..2];
            var rest = s[2..];
            switch (prefix)
            {
                case "0b":
                case "0B":
                    if (!IsAllBinaryDigits(rest))
                    {
                        value = NaN();
                        return true;
                    }
                    parseSucceeded = TryParseInt64Digits(rest, 2, out i);
                    hasIntResult = true;
                    break;
                case "0o":
                case "0O":
                    if (!IsAllOctalDigits(rest))
                    {
                        value = NaN();
                        return true;
                    }
                    parseSucceeded = TryParseInt64Digits(rest, 8, out i);
                    hasIntResult = true;
                    break;
                case "0x":
                case "0X":
                    if (!IsAllHexDigits(rest))
                    {
                        value = NaN();
                        return true;
                    }
                    parseSucceeded = TryParseInt64Digits(rest, 16, out i);
                    hasIntResult = true;
                    break;
            }
        }

        if (!hasIntResult)
        {
            // StringToNumber does not parse leading zeros as octal.
            s = TrimLeadingZeros(s);
            if (!IsAllDigits(s))
            {
                value = new Number(0);
                return false;
            }
            parseSucceeded = TryParseInt64Digits(s, 10, out i);
            hasIntResult = true;
        }

        if (hasIntResult && parseSucceeded)
        {
            value = new Number(i);
            return true;
        }

        // Use an arbitrary-precision integer for values beyond int64.
        if (!PseudoBigInt.TryParseBigIntBaseZero(s, out BigInteger bi))
        {
            value = NaN();
            return true;
        }

        value = new Number(BigIntegerToDouble(bi));
        return true;
    }

    private static bool TryParseInt64Digits(string digits, int radix, out long value)
    {
        if (digits.Length == 0)
        {
            value = 0;
            return false;
        }

        long result = 0;
        foreach (var c in digits)
        {
            var digit = c switch
            {
                >= '0' and <= '9' => c - '0',
                >= 'a' and <= 'f' => c - 'a' + 10,
                >= 'A' and <= 'F' => c - 'A' + 10,
                _ => -1,
            };
            if (digit < 0 || digit >= radix || result > (long.MaxValue - digit) / radix)
            {
                value = 0;
                return false;
            }
            result = (result * radix) + digit;
        }
        value = result;
        return true;
    }

    internal static double ParseFloatString(string s)
    {
        var hasDot = false;
        var hasExp = false;

        // <a>, <a>.<b>, <a>.<b>e<c>, or <a>e<c>.
        var dotIndex = s.IndexOf('.');
        string a;
        string b;
        string c;
        string rest;
        if (dotIndex >= 0)
        {
            hasDot = true;
            a = s[..dotIndex];
            rest = s[(dotIndex + 1)..];
            (b, c, hasExp) = CutAny(rest, "eE");
        }
        else
        {
            a = s;
            b = string.Empty;
            (a, c, hasExp) = CutAny(s, "eE");
        }

        var sb = new StringBuilder(a.Length + b.Length + c.Length + 3);

        if (a.Length == 0)
        {
            if (hasDot && b.Length == 0)
            {
                return double.NaN;
            }
            if (hasExp && c.Length == 0)
            {
                return double.NaN;
            }
            sb.Append('0');
        }
        else
        {
            a = TrimLeadingZeros(a);
            if (!IsAllDigits(a))
            {
                return double.NaN;
            }
            sb.Append(a);
        }

        if (hasDot)
        {
            sb.Append('.');
            if (b.Length == 0)
            {
                sb.Append('0');
            }
            else
            {
                b = TrimTrailingZeros(b);
                if (!IsAllDigits(b))
                {
                    return double.NaN;
                }
                sb.Append(b);
            }
        }

        if (hasExp)
        {
            sb.Append('e');

            var negative = c.StartsWith('-');
            if (negative)
            {
                c = c[1..];
                sb.Append('-');
            }
            else if (c.StartsWith('+'))
            {
                c = c[1..];
            }

            c = TrimLeadingZeros(c);
            if (!IsAllDigits(c))
            {
                return double.NaN;
            }
            sb.Append(c);
        }

        return StringToFloat64(sb.ToString());
    }

    private static (string Before, string After, bool Found) CutAny(string s, string cutset)
    {
        var i = s.IndexOfAny(cutset.ToCharArray());
        if (i >= 0)
        {
            return (s[..i], s[(i + 1)..], true);
        }
        return (s, string.Empty, false);
    }

    private static string TrimLeadingZeros(string s)
    {
        if (s.StartsWith('0'))
        {
            s = s.TrimStart('0');
            if (s.Length == 0)
            {
                return "0";
            }
        }
        return s;
    }

    private static string TrimTrailingZeros(string s)
    {
        if (s.EndsWith('0'))
        {
            s = s.TrimEnd('0');
            if (s.Length == 0)
            {
                return "0";
            }
        }
        return s;
    }

    private static double StringToFloat64(string s)
    {
        if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var f))
        {
            return f;
        }
        return double.NaN;
    }

    private static bool IsAllDigits(string s)
    {
        foreach (var rune in s.EnumerateRunes())
        {
            if (rune.Value is < '0' or > '9')
            {
                return false;
            }
        }
        return true;
    }

    private static bool IsAllBinaryDigits(string s)
    {
        foreach (var rune in s.EnumerateRunes())
        {
            if (rune.Value is not ('0' or '1'))
            {
                return false;
            }
        }
        return true;
    }

    private static bool IsAllOctalDigits(string s)
    {
        foreach (var rune in s.EnumerateRunes())
        {
            if (rune.Value is < '0' or > '7')
            {
                return false;
            }
        }
        return true;
    }

    private static bool IsAllHexDigits(string s)
    {
        foreach (var rune in s.EnumerateRunes())
        {
            if (rune.Value is not ((>= '0' and <= '9') or (>= 'A' and <= 'F') or (>= 'a' and <= 'f')))
            {
                return false;
            }
        }
        return true;
    }

    private static bool IsNumberRune(int r)
    {
        if (r is >= '0' and <= '9')
        {
            return true;
        }
        if (r is >= 'a' and <= 'f')
        {
            return true;
        }
        if (r is >= 'A' and <= 'F')
        {
            return true;
        }
        return r is '.' or '-' or '+' or 'x' or 'X' or 'o' or 'O';
    }

    private static string TrimFunc(string s, Func<int, bool> predicate)
    {
        var start = 0;
        var end = s.Length;
        while (start < end)
        {
            var status = Rune.DecodeFromUtf16(s.AsSpan(start, end - start), out var rune, out var consumed);
            if (status != OperationStatus.Done || !predicate(rune.Value))
            {
                break;
            }
            start += consumed;
        }
        while (end > start)
        {
            var status = Rune.DecodeLastFromUtf16(s.AsSpan(start, end - start), out var rune, out var consumed);
            if (status != OperationStatus.Done || !predicate(rune.Value))
            {
                break;
            }
            end -= consumed;
        }
        return s[start..end];
    }

    private static int DecodeFirstRune(string s)
    {
        if (s.Length == 0)
        {
            return 0xFFFD;
        }
        var status = Rune.DecodeFromUtf16(s, out var rune, out _);
        return status == OperationStatus.Done ? rune.Value : 0xFFFD;
    }
}
