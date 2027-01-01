// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/printer/utilities.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated string, non-ASCII, and JSX attribute escaping with WTF-8 semantics.

using System.Globalization;
using System.Text;
using StringUtilities = TypeScriptCS.StringUtil.StringUtil;

namespace TypeScriptCS.Printer.Writer;

/// <summary>Flags controlling literal-text escaping, matching Go getLiteralTextFlags.</summary>
[Flags]
internal enum GetLiteralTextFlags : int
{
    None = 0,
    NeverAsciiEscape = 1 << 0,
    JsxAttributeEscape = 1 << 1,
    TerminateUnterminatedLiterals = 1 << 2,
    AllowNumericSeparator = 1 << 3,
}

/// <summary>The quote delimiter governing escaping, matching Go QuoteChar.</summary>
internal enum QuoteChar : int
{
    SingleQuote = '\'',
    DoubleQuote = '"',
    Backtick = '`',
}

/// <summary>Implements ECMAScript and JSX literal escaping used by the printer.</summary>
internal static class EscapeUtilities
{
    private static readonly Dictionary<int, string> JsxEscapedCharsMap = new()
    {
        ['"'] = "&quot;",
        ['\''] = "&apos;",
    };

    private static readonly Dictionary<int, string> EscapedCharsMap = new()
    {
        ['\t'] = "\\t",
        ['\v'] = "\\v",
        ['\f'] = "\\f",
        ['\b'] = "\\b",
        ['\r'] = "\\r",
        ['\n'] = "\\n",
        ['\\'] = "\\\\",
        ['"'] = "\\\"",
        ['\''] = "\\'",
        ['`'] = "\\`",
        ['$'] = "\\$",
        ['\u2028'] = "\\u2028",
        ['\u2029'] = "\\u2029",
        ['\u0085'] = "\\u0085",
    };

    private static void EncodeJsxCharacterEntity(StringBuilder builder, int charCode)
    {
        string hexCharCode = ((uint)charCode).ToString("X", CultureInfo.InvariantCulture);
        builder.Append("&#x");
        builder.Append(hexCharCode);
        builder.Append(';');
    }

    private static void EncodeUtf16EscapeSequence(StringBuilder builder, int charCode)
    {
        string hexCharCode = ((uint)charCode).ToString("X", CultureInfo.InvariantCulture);
        builder.Append("\\u");
        for (int index = hexCharCode.Length; index < 4; index++)
        {
            builder.Append('0');
        }

        builder.Append(hexCharCode);
    }

    /// <summary>Escapes text into an unquoted JavaScript literal body using the supplied flags.</summary>
    internal static void EscapeStringWorker(
        string s,
        QuoteChar quoteChar,
        GetLiteralTextFlags flags,
        StringBuilder builder)
    {
        int pos = 0;
        int index = 0;
        while (index < s.Length)
        {
            int ch = JsStringEncoding.DecodeRune(s, index, out int charCount, out int byteCount);
            _ = byteCount;

            bool escape = ch >= 0xD800 && ch <= 0xDFFF;

            if (ch == '\\')
            {
                if ((flags & GetLiteralTextFlags.JsxAttributeEscape) == 0)
                {
                    escape = true;
                }
            }
            else if (ch == '$')
            {
                if (quoteChar == QuoteChar.Backtick && index + 1 < s.Length && s[index + 1] == '{')
                {
                    escape = true;
                }
            }
            else if (ch == (int)quoteChar || ch == '\u2028' || ch == '\u2029' || ch == '\u0085' || ch == '\r')
            {
                escape = true;
            }
            else if (ch == '\n')
            {
                if (quoteChar != QuoteChar.Backtick)
                {
                    escape = true;
                }
            }
            else if (ch <= 0x1F ||
                     ((flags & GetLiteralTextFlags.NeverAsciiEscape) == 0 && ch > 0x7F))
            {
                escape = true;
            }

            if (escape)
            {
                if (pos < index)
                {
                    builder.Append(s, pos, index - pos);
                }

                if ((flags & GetLiteralTextFlags.JsxAttributeEscape) != 0)
                {
                    if (ch == 0)
                    {
                        builder.Append("&#0;");
                    }
                    else if (JsxEscapedCharsMap.TryGetValue(ch, out string? jsxMatch))
                    {
                        builder.Append(jsxMatch);
                    }
                    else
                    {
                        EncodeJsxCharacterEntity(builder, ch);
                    }
                }
                else if (ch == '\r' &&
                         quoteChar == QuoteChar.Backtick &&
                         index + 1 < s.Length &&
                         s[index + 1] == '\n')
                {
                    charCount++;
                    builder.Append("\\r\\n");
                }
                else if (ch > 0xFFFF)
                {
                    ch -= 0x10000;
                    EncodeUtf16EscapeSequence(builder, ((ch & 0b11111111110000000000) >> 10) + 0xD800);
                    EncodeUtf16EscapeSequence(builder, (ch & 0b00000000001111111111) + 0xDC00);
                }
                else if (ch >= 0xD800 && ch <= 0xDFFF)
                {
                    EncodeUtf16EscapeSequence(builder, ch);
                }
                else if (ch == 0)
                {
                    if (index + 1 < s.Length && StringUtilities.IsDigit(s[index + 1]))
                    {
                        builder.Append("\\x00");
                    }
                    else
                    {
                        builder.Append("\\0");
                    }
                }
                else if (EscapedCharsMap.TryGetValue(ch, out string? match))
                {
                    builder.Append(match);
                }
                else
                {
                    EncodeUtf16EscapeSequence(builder, ch);
                }

                pos = index + charCount;
            }

            index += charCount;
        }

        if (pos < index)
        {
            builder.Append(s, pos, index - pos);
        }
    }

    /// <summary>Escapes text for JavaScript output while preserving printable non-ASCII characters.</summary>
    internal static string EscapeString(string s, QuoteChar quoteChar)
    {
        ArgumentNullException.ThrowIfNull(s);
        StringBuilder builder = new(s.Length + 2);
        EscapeStringWorker(s, quoteChar, GetLiteralTextFlags.NeverAsciiEscape, builder);
        return builder.ToString();
    }

    /// <summary>Escapes all non-ASCII characters into Unicode escape sequences.</summary>
    internal static string EscapeNonAsciiString(string s, QuoteChar quoteChar)
    {
        ArgumentNullException.ThrowIfNull(s);
        StringBuilder builder = new(s.Length + 2);
        EscapeStringWorker(s, quoteChar, GetLiteralTextFlags.None, builder);
        return builder.ToString();
    }

    /// <summary>Escapes text for a JSX attribute value.</summary>
    internal static string EscapeJsxAttributeString(string s, QuoteChar quoteChar)
    {
        ArgumentNullException.ThrowIfNull(s);
        StringBuilder builder = new(s.Length + 2);
        EscapeStringWorker(
            s,
            quoteChar,
            GetLiteralTextFlags.JsxAttributeEscape | GetLiteralTextFlags.NeverAsciiEscape,
            builder);
        return builder.ToString();
    }
}
