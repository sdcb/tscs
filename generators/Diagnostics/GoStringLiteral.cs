// Apache-2.0 modifications
// Ported from the Go source formatting consumed by microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7), internal/diagnostics/generate.go.

using System.Globalization;
using System.Text;

namespace TypeScriptCS.Generators.Diagnostics;

internal static class GoStringLiteral
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    internal static string Unescape(string literal, int lineNumber)
    {
        var bytes = new List<byte>(literal.Length);

        for (var index = 0; index < literal.Length;)
        {
            if (literal[index] != '\\')
            {
                var start = index;
                while (index < literal.Length && literal[index] != '\\')
                {
                    index++;
                }

                bytes.AddRange(StrictUtf8.GetBytes(literal.AsSpan(start, index - start).ToString()));
                continue;
            }

            if (++index >= literal.Length)
            {
                throw InvalidLiteral(lineNumber, "trailing backslash");
            }

            var escape = literal[index++];
            switch (escape)
            {
                case 'a': bytes.Add(0x07); break;
                case 'b': bytes.Add(0x08); break;
                case 'f': bytes.Add(0x0C); break;
                case 'n': bytes.Add(0x0A); break;
                case 'r': bytes.Add(0x0D); break;
                case 't': bytes.Add(0x09); break;
                case 'v': bytes.Add(0x0B); break;
                case '\\': bytes.Add(0x5C); break;
                case '"': bytes.Add(0x22); break;
                case '\'': bytes.Add(0x27); break;
                case 'x':
                    bytes.Add(checked((byte)ReadHex(literal, ref index, 2, lineNumber)));
                    break;
                case 'u':
                    AppendRune(bytes, ReadHex(literal, ref index, 4, lineNumber), lineNumber);
                    break;
                case 'U':
                    AppendRune(bytes, ReadHex(literal, ref index, 8, lineNumber), lineNumber);
                    break;
                default:
                    if (escape is >= '0' and <= '7')
                    {
                        if (index + 2 > literal.Length)
                        {
                            throw InvalidLiteral(lineNumber, "incomplete octal escape");
                        }

                        var value = (escape - '0') * 64 + ReadOctal(literal[index], lineNumber) * 8 + ReadOctal(literal[index + 1], lineNumber);
                        index += 2;
                        bytes.Add(checked((byte)value));
                    }
                    else
                    {
                        throw InvalidLiteral(lineNumber, $"unknown escape \\{escape}");
                    }
                    break;
            }
        }

        try
        {
            return StrictUtf8.GetString(bytes.ToArray());
        }
        catch (DecoderFallbackException exception)
        {
            throw InvalidLiteral(lineNumber, $"invalid UTF-8: {exception.Message}");
        }
    }

    private static int ReadHex(string literal, ref int index, int digits, int lineNumber)
    {
        if (index + digits > literal.Length)
        {
            throw InvalidLiteral(lineNumber, "incomplete hexadecimal escape");
        }

        var value = 0;
        for (var offset = 0; offset < digits; offset++)
        {
            var digit = literal[index + offset];
            int digitValue;
            if (digit is >= '0' and <= '9')
            {
                digitValue = digit - '0';
            }
            else if (digit is >= 'a' and <= 'f')
            {
                digitValue = digit - 'a' + 10;
            }
            else if (digit is >= 'A' and <= 'F')
            {
                digitValue = digit - 'A' + 10;
            }
            else
            {
                throw InvalidLiteral(lineNumber, "invalid hexadecimal escape");
            }

            value = checked(value * 16 + digitValue);
        }

        index += digits;
        return value;
    }

    private static int ReadOctal(char digit, int lineNumber)
    {
        if (digit is < '0' or > '7')
        {
            throw InvalidLiteral(lineNumber, "invalid octal escape");
        }

        return digit - '0';
    }

    private static void AppendRune(List<byte> bytes, int codePoint, int lineNumber)
    {
        if (!Rune.IsValid(codePoint))
        {
            throw InvalidLiteral(lineNumber, string.Create(CultureInfo.InvariantCulture, $"invalid Unicode code point U+{codePoint:X}"));
        }

        Span<byte> encoded = stackalloc byte[4];
        var count = new Rune(codePoint).EncodeToUtf8(encoded);
        for (var index = 0; index < count; index++)
        {
            bytes.Add(encoded[index]);
        }
    }

    private static FormatException InvalidLiteral(int lineNumber, string reason) =>
        new(string.Create(CultureInfo.InvariantCulture, $"Invalid Go string literal on line {lineNumber}: {reason}."));
}
