// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: tsc/internal/jsnum/string.go and tsc/internal/jsnum/pseudobigint.go.
// Apache-2.0 modifications: ported number parsing and pseudo-BigInt conversion to C#, using
// shortest-roundtrip .NET formatting with ECMAScript Number::toString layout for canonical number text.

using System.Globalization;
using System.Numerics;
using System.Text;
using StringUtilities = TypeScriptCS.StringUtil.StringUtil;

namespace TypeScriptCS.Scanner;

/// <summary>Provides the numeric conversions used by numeric and BigInt literal scanning.</summary>
internal static class JsNumber
{
    /// <summary>Converts a JavaScript numeric string to a binary64 value.</summary>
    internal static double FromString(string s)
    {
        s = TrimStrWhiteSpace(s);
        switch (s)
        {
            case "":
                return 0;
            case "Infinity":
            case "+Infinity":
                return double.PositiveInfinity;
            case "-Infinity":
                return double.NegativeInfinity;
        }

        foreach (char ch in s)
        {
            if (!IsNumberRune(ch))
            {
                return double.NaN;
            }
        }

        if (TryParseInt(s, out double integer))
        {
            return integer;
        }

        bool negative = s.StartsWith('-');
        if (negative)
        {
            s = s[1..];
        }
        else if (s.StartsWith('+'))
        {
            s = s[1..];
        }

        int first = s.Length > 0 ? s[0] : -1;
        if (!StringUtilities.IsDigit(first) && first != '.')
        {
            return double.NaN;
        }

        double value = ParseFloatString(s);
        if (double.IsNaN(value))
        {
            return double.NaN;
        }
        return Math.CopySign(value, negative ? -1.0 : 1.0);
    }

    /// <summary>Formats a binary64 value using ECMAScript Number::toString conventions.</summary>
    internal static string NumberToString(double number)
    {
        if (double.IsNaN(number))
        {
            return "NaN";
        }
        if (double.IsInfinity(number))
        {
            return number < 0 ? "-Infinity" : "Infinity";
        }
        if (number >= -9007199254740991.0 && number <= 9007199254740991.0)
        {
            long integer = (long)number;
            if ((double)integer == number)
            {
                return integer.ToString(CultureInfo.InvariantCulture);
            }
        }

        bool negative = number < 0;
        string raw = Math.Abs(number).ToString("R", CultureInfo.InvariantCulture);
        string mantissa = raw;
        int exponent = 0;
        int exponentIndex = raw.IndexOfAny(['E', 'e']);
        if (exponentIndex >= 0)
        {
            mantissa = raw[..exponentIndex];
            exponent = int.Parse(raw[(exponentIndex + 1)..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
        }

        int dot = mantissa.IndexOf('.');
        string digits;
        if (dot >= 0)
        {
            exponent -= mantissa.Length - dot - 1;
            digits = mantissa.Remove(dot, 1);
        }
        else
        {
            digits = mantissa;
        }

        int firstNonZero = 0;
        while (firstNonZero < digits.Length && digits[firstNonZero] == '0')
        {
            firstNonZero++;
        }
        if (firstNonZero == digits.Length)
        {
            return "0";
        }
        digits = digits[firstNonZero..];

        int trailingZeros = 0;
        while (trailingZeros < digits.Length && digits[digits.Length - 1 - trailingZeros] == '0')
        {
            trailingZeros++;
        }
        if (trailingZeros > 0)
        {
            digits = digits[..^trailingZeros];
            exponent += trailingZeros;
        }

        int digitCount = digits.Length;
        int decimalPoint = digitCount + exponent;
        string result;
        if (digitCount <= decimalPoint && decimalPoint <= 21)
        {
            result = digits + new string('0', decimalPoint - digitCount);
        }
        else if (0 < decimalPoint && decimalPoint <= 21)
        {
            result = digits[..decimalPoint] + "." + digits[decimalPoint..];
        }
        else if (-6 < decimalPoint && decimalPoint <= 0)
        {
            result = "0." + new string('0', -decimalPoint) + digits;
        }
        else
        {
            string exponentText = (decimalPoint - 1).ToString(CultureInfo.InvariantCulture);
            if (decimalPoint - 1 >= 0)
            {
                exponentText = "+" + exponentText;
            }
            result = digitCount == 1
                ? digits + "e" + exponentText
                : digits[..1] + "." + digits[1..] + "e" + exponentText;
        }
        return negative ? "-" + result : result;
    }

    /// <summary>Converts a scanned non-decimal BigInt token to canonical base-10 digits.</summary>
    internal static string ParsePseudoBigInt(string stringValue)
    {
        if (stringValue.EndsWith('n'))
        {
            stringValue = stringValue[..^1];
        }
        char prefix = stringValue.Length > 1 ? stringValue[1] : '\0';
        switch (prefix)
        {
            case 'b':
            case 'B':
            case 'o':
            case 'O':
            case 'x':
            case 'X':
                break;
            default:
                stringValue = stringValue.TrimStart('0');
                return stringValue.Length == 0 ? "0" : stringValue;
        }

        int index = 0;
        bool negative = false;
        if (stringValue.StartsWith('-'))
        {
            negative = true;
            index = 1;
        }
        if (stringValue.Length > index && stringValue[index] == '0')
        {
            index++;
        }
        int radix = 10;
        if (index < stringValue.Length)
        {
            char radixChar = stringValue[index];
            radix = radixChar switch
            {
                'b' or 'B' => 2,
                'o' or 'O' => 8,
                'x' or 'X' => 16,
                _ => 10,
            };
            if (radix != 10)
            {
                index++;
            }
        }
        BigInteger value = 0;
        for (; index < stringValue.Length; index++)
        {
            char ch = stringValue[index];
            int digit = ch <= '9' ? ch - '0' : (ch | 0x20) - 'a' + 10;
            if (digit < 0 || digit >= radix)
            {
                throw new FormatException("Failed to parse big int: \"" + stringValue + "\"");
            }
            value = value * radix + digit;
        }
        if (negative && value != 0)
        {
            value = -value;
        }
        return value.ToString(CultureInfo.InvariantCulture);
    }

    private static bool TryParseInt(string s, out double value)
    {
        int radix = 10;
        string digits = s;
        if (s.Length > 2)
        {
            string prefix = s[..2];
            string rest = s[2..];
            switch (prefix)
            {
                case "0b":
                case "0B":
                    if (!IsAllBinaryDigits(rest))
                    {
                        value = double.NaN;
                        return true;
                    }
                    radix = 2;
                    digits = rest;
                    break;
                case "0o":
                case "0O":
                    if (!IsAllOctalDigits(rest))
                    {
                        value = double.NaN;
                        return true;
                    }
                    radix = 8;
                    digits = rest;
                    break;
                case "0x":
                case "0X":
                    if (!IsAllHexDigits(rest))
                    {
                        value = double.NaN;
                        return true;
                    }
                    radix = 16;
                    digits = rest;
                    break;
                default:
                    digits = TrimLeadingZeros(s);
                    if (!IsAllDigits(digits))
                    {
                        value = 0;
                        return false;
                    }
                    break;
            }
        }
        else
        {
            digits = TrimLeadingZeros(s);
            if (!IsAllDigits(digits))
            {
                value = 0;
                return false;
            }
        }

        if (TryParseInt64(digits, radix, out long integer))
        {
            value = integer;
            return true;
        }
        BigInteger big = 0;
        foreach (char ch in digits)
        {
            int digit = ch <= '9' ? ch - '0' : (ch | 0x20) - 'a' + 10;
            big = big * radix + digit;
        }
        value = (double)big;
        return true;
    }

    private static bool TryParseInt64(string digits, int radix, out long value)
    {
        value = 0;
        foreach (char ch in digits)
        {
            int digit = ch <= '9' ? ch - '0' : (ch | 0x20) - 'a' + 10;
            if (value > (long.MaxValue - digit) / radix)
            {
                return false;
            }
            value = value * radix + digit;
        }
        return true;
    }

    private static double ParseFloatString(string s)
    {
        int dot = s.IndexOf('.');
        bool hasDot = dot >= 0;
        string a;
        string b = string.Empty;
        string c = string.Empty;
        bool hasExponent;
        if (hasDot)
        {
            a = s[..dot];
            string rest = s[(dot + 1)..];
            (b, c, hasExponent) = CutAny(rest);
        }
        else
        {
            (a, c, hasExponent) = CutAny(s);
        }

        StringBuilder builder = new(s.Length + 3);
        if (a.Length == 0)
        {
            if (hasDot && b.Length == 0)
            {
                return double.NaN;
            }
            if (hasExponent && c.Length == 0)
            {
                return double.NaN;
            }
            builder.Append('0');
        }
        else
        {
            a = TrimLeadingZeros(a);
            if (!IsAllDigits(a))
            {
                return double.NaN;
            }
            builder.Append(a);
        }

        if (hasDot)
        {
            builder.Append('.');
            if (b.Length == 0)
            {
                builder.Append('0');
            }
            else
            {
                b = TrimTrailingZeros(b);
                if (!IsAllDigits(b))
                {
                    return double.NaN;
                }
                builder.Append(b);
            }
        }

        if (hasExponent)
        {
            builder.Append('e');
            bool negative = c.StartsWith('-');
            if (negative)
            {
                builder.Append('-');
                c = c[1..];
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
            builder.Append(c);
        }

        return double.TryParse(
            builder.ToString(),
            NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent,
            CultureInfo.InvariantCulture,
            out double value)
            ? value
            : double.NaN;
    }

    private static (string Before, string After, bool Found) CutAny(string s)
    {
        int index = s.IndexOfAny(['e', 'E']);
        return index >= 0 ? (s[..index], s[(index + 1)..], true) : (s, string.Empty, false);
    }

    private static string TrimStrWhiteSpace(string s)
    {
        int start = 0;
        int end = s.Length;
        while (start < end)
        {
            Rune.DecodeFromUtf16(s.AsSpan(start, end - start), out Rune rune, out int consumed);
            if (!IsStrWhiteSpace(rune.Value))
            {
                break;
            }
            start += consumed;
        }
        while (end > start)
        {
            Rune.DecodeLastFromUtf16(s.AsSpan(start, end - start), out Rune rune, out int consumed);
            if (!IsStrWhiteSpace(rune.Value))
            {
                break;
            }
            end -= consumed;
        }
        return s[start..end];
    }

    private static bool IsStrWhiteSpace(int rune)
    {
        switch (rune)
        {
            case '\n':
            case '\r':
            case 0x2028:
            case 0x2029:
            case '\t':
            case '\v':
            case '\f':
            case 0xFEFF:
                return true;
        }
        return Rune.IsValid(rune) && Rune.GetUnicodeCategory(new Rune(rune)) == UnicodeCategory.SpaceSeparator;
    }

    private static string TrimLeadingZeros(string s)
    {
        if (!s.StartsWith('0'))
        {
            return s;
        }
        s = s.TrimStart('0');
        return s.Length == 0 ? "0" : s;
    }

    private static string TrimTrailingZeros(string s)
    {
        if (!s.EndsWith('0'))
        {
            return s;
        }
        s = s.TrimEnd('0');
        return s.Length == 0 ? "0" : s;
    }

    private static bool IsAllDigits(string s)
    {
        foreach (char ch in s)
        {
            if (!StringUtilities.IsDigit(ch))
            {
                return false;
            }
        }
        return true;
    }

    private static bool IsAllBinaryDigits(string s)
    {
        foreach (char ch in s)
        {
            if (ch != '0' && ch != '1')
            {
                return false;
            }
        }
        return true;
    }

    private static bool IsAllOctalDigits(string s)
    {
        foreach (char ch in s)
        {
            if (!StringUtilities.IsOctalDigit(ch))
            {
                return false;
            }
        }
        return true;
    }

    private static bool IsAllHexDigits(string s)
    {
        foreach (char ch in s)
        {
            if (!StringUtilities.IsHexDigit(ch))
            {
                return false;
            }
        }
        return true;
    }

    private static bool IsNumberRune(int rune)
    {
        if (StringUtilities.IsDigit(rune) || rune >= 'a' && rune <= 'f' || rune >= 'A' && rune <= 'F')
        {
            return true;
        }
        return rune is '.' or '-' or '+' or 'x' or 'X' or 'o' or 'O';
    }
}
