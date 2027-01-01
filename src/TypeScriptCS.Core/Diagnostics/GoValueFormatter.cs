// Apache-2.0 modifications
// Ported from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/diagnostics/diagnostics.go and the Go fmt package's %v formatting rules.

using System.Collections;
using System.Globalization;
using System.Text;

namespace TypeScriptCS.Diagnostics;

internal static class GoValueFormatter
{
    internal static string Format(object? value)
    {
        return value switch
        {
            null => "<nil>",
            string text => text,
            bool boolean => boolean ? "true" : "false",
            sbyte number => number.ToString(CultureInfo.InvariantCulture),
            short number => number.ToString(CultureInfo.InvariantCulture),
            int number => number.ToString(CultureInfo.InvariantCulture),
            long number => number.ToString(CultureInfo.InvariantCulture),
            byte number => number.ToString(CultureInfo.InvariantCulture),
            ushort number => number.ToString(CultureInfo.InvariantCulture),
            uint number => number.ToString(CultureInfo.InvariantCulture),
            ulong number => number.ToString(CultureInfo.InvariantCulture),
            nint number => number.ToInt64().ToString(CultureInfo.InvariantCulture),
            nuint number => number.ToUInt64().ToString(CultureInfo.InvariantCulture),
            char character => ((int)character).ToString(CultureInfo.InvariantCulture),
            Rune rune => rune.Value.ToString(CultureInfo.InvariantCulture),
            float number => FormatSingle(number),
            double number => FormatDouble(number),
            decimal number => number.ToString(CultureInfo.InvariantCulture),
            Category category => FormatCategory(category),
            Key key => key.Value,
            Message message => message.Text,
            Enum enumValue => Convert.ToDecimal(enumValue, CultureInfo.InvariantCulture)
                .ToString("0", CultureInfo.InvariantCulture),
            Exception exception => exception.Message,
            IDictionary dictionary => FormatDictionary(dictionary),
            IEnumerable sequence => FormatSequence(sequence),
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture) ?? "<nil>",
            _ => value.ToString() ?? "<nil>",
        };
    }

    private static string FormatCategory(Category category)
    {
        return category switch
        {
            Category.Warning => "CategoryWarning",
            Category.Error => "CategoryError",
            Category.Suggestion => "CategorySuggestion",
            Category.Message => "CategoryMessage",
            _ => "Category(" + ((int)category).ToString(CultureInfo.InvariantCulture) + ")",
        };
    }

    private static string FormatSequence(IEnumerable sequence)
    {
        var builder = new StringBuilder("[");
        var first = true;
        foreach (var item in sequence)
        {
            if (!first)
            {
                builder.Append(' ');
            }

            builder.Append(Format(item));
            first = false;
        }

        builder.Append(']');
        return builder.ToString();
    }

    private static string FormatDictionary(IDictionary dictionary)
    {
        var entries = new List<DictionaryEntry>(dictionary.Count);
        foreach (DictionaryEntry entry in dictionary)
        {
            entries.Add(entry);
        }

        entries.Sort(static (left, right) => CompareMapKeys(left.Key, right.Key));
        var builder = new StringBuilder("map[");
        for (var index = 0; index < entries.Count; index++)
        {
            if (index > 0)
            {
                builder.Append(' ');
            }

            builder.Append(Format(entries[index].Key));
            builder.Append(':');
            builder.Append(Format(entries[index].Value));
        }

        builder.Append(']');
        return builder.ToString();
    }

    private static int CompareMapKeys(object? left, object? right)
    {
        if (left is string leftString && right is string rightString)
        {
            return string.CompareOrdinal(leftString, rightString);
        }

        if (left is bool leftBoolean && right is bool rightBoolean)
        {
            return leftBoolean.CompareTo(rightBoolean);
        }

        if (TryGetDecimal(left, out var leftDecimal) && TryGetDecimal(right, out var rightDecimal))
        {
            return leftDecimal.CompareTo(rightDecimal);
        }

        return string.CompareOrdinal(Format(left), Format(right));
    }

    private static bool TryGetDecimal(object? value, out decimal result)
    {
        switch (value)
        {
            case sbyte number: result = number; return true;
            case short number: result = number; return true;
            case int number: result = number; return true;
            case long number: result = number; return true;
            case byte number: result = number; return true;
            case ushort number: result = number; return true;
            case uint number: result = number; return true;
            case ulong number: result = number; return true;
            case char character: result = character; return true;
            case Enum enumValue:
                result = Convert.ToDecimal(enumValue, CultureInfo.InvariantCulture);
                return true;
            default:
                result = 0m;
                return false;
        }
    }

    private static string FormatSingle(float value)
    {
        if (float.IsNaN(value))
        {
            return "NaN";
        }

        if (float.IsPositiveInfinity(value))
        {
            return "+Inf";
        }

        if (float.IsNegativeInfinity(value))
        {
            return "-Inf";
        }

        var negative = BitConverter.SingleToInt32Bits(value) < 0;
        if (value == 0f)
        {
            return negative ? "-0" : "0";
        }

        return FormatShortest(value.ToString("G", CultureInfo.InvariantCulture), negative);
    }

    private static string FormatDouble(double value)
    {
        if (double.IsNaN(value))
        {
            return "NaN";
        }

        if (double.IsPositiveInfinity(value))
        {
            return "+Inf";
        }

        if (double.IsNegativeInfinity(value))
        {
            return "-Inf";
        }

        var negative = BitConverter.DoubleToInt64Bits(value) < 0;
        if (value == 0d)
        {
            return negative ? "-0" : "0";
        }

        return FormatShortest(value.ToString("G", CultureInfo.InvariantCulture), negative);
    }

    // Go's %v uses %g with precision -1: shortest round-trip digits, with %e
    // selected exactly when the decimal exponent is below -4 or at least 6.
    private static string FormatShortest(string formatted, bool negative)
    {
        var unsigned = formatted;
        if (unsigned.Length > 0 && unsigned[0] is '-' or '+')
        {
            unsigned = unsigned[1..];
        }

        var exponent = 0;
        var exponentIndex = unsigned.IndexOfAny('E', 'e');
        if (exponentIndex >= 0)
        {
            exponent = int.Parse(
                unsigned.AsSpan(exponentIndex + 1),
                NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture);
            unsigned = unsigned[..exponentIndex];
        }

        var decimalIndex = unsigned.IndexOf('.');
        string digits;
        int decimalPointPosition;
        if (decimalIndex >= 0)
        {
            digits = string.Concat(unsigned.AsSpan(0, decimalIndex), unsigned.AsSpan(decimalIndex + 1));
            decimalPointPosition = decimalIndex;
        }
        else
        {
            digits = unsigned;
            decimalPointPosition = unsigned.Length;
        }

        decimalPointPosition += exponent;
        var leadingZeros = 0;
        while (leadingZeros < digits.Length && digits[leadingZeros] == '0')
        {
            leadingZeros++;
        }

        digits = digits[leadingZeros..];
        decimalPointPosition -= leadingZeros;
        var significantLength = digits.Length;
        while (significantLength > 0 && digits[significantLength - 1] == '0')
        {
            significantLength--;
        }

        digits = digits[..significantLength];
        if (digits.Length == 0)
        {
            return negative ? "-0" : "0";
        }

        var builder = new StringBuilder();
        var scientificExponent = decimalPointPosition - 1;
        if (scientificExponent < -4 || scientificExponent >= 6)
        {
            AppendSign(builder, negative);
            builder.Append(digits[0]);
            if (digits.Length > 1)
            {
                builder.Append('.');
                builder.Append(digits.AsSpan(1));
            }

            builder.Append('e');
            builder.Append(scientificExponent < 0 ? '-' : '+');
            builder.Append(Math.Abs(scientificExponent).ToString("D2", CultureInfo.InvariantCulture));
            return builder.ToString();
        }

        AppendSign(builder, negative);
        if (decimalPointPosition <= 0)
        {
            builder.Append("0.");
            builder.Append('0', -decimalPointPosition);
            builder.Append(digits);
        }
        else if (decimalPointPosition >= digits.Length)
        {
            builder.Append(digits);
            builder.Append('0', decimalPointPosition - digits.Length);
        }
        else
        {
            builder.Append(digits, 0, decimalPointPosition);
            builder.Append('.');
            builder.Append(digits, decimalPointPosition, digits.Length - decimalPointPosition);
        }

        return builder.ToString();
    }

    private static void AppendSign(StringBuilder builder, bool negative)
    {
        if (negative)
        {
            builder.Append('-');
        }
    }
}
