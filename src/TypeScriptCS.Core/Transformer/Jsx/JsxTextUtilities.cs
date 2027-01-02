// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/{transformers/jsxtransforms/jsx.go,scanner/scanner.go}.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translates JSX whitespace normalization, entity decoding,
// and ECMAScript UTF-16 source-position lookup while retaining UTF-8 byte widths.

using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Scanner;
using StringUtilities = TypeScriptCS.StringUtil.StringUtil;

namespace TypeScriptCS.Transformer.Jsx;

/// <summary>Implements the upstream JSX text whitespace and entity algorithms.</summary>
internal static class JsxTextUtilities
{
    /// <summary>Returns the zero-based line and UTF-16 character offset for a UTF-8 byte position.</summary>
    internal static (int Line, int Character) GetECMALineAndUTF16CharacterOfPosition(
        SourceFile sourceFile,
        int pos)
    {
        ECMALineStarts lineMap = sourceFile.ECMALineMap();
        (int line, _) = ECMALineStarts.PositionToLineAndByteOffset(pos, lineMap);
        int lineStart = lineMap[line].Value;
        byte[] bytes = ScannerUTF8.Encode(sourceFile.Text);
        int character = 0;
        for (int index = lineStart; index < pos;)
        {
            (int rune, int size) = ScannerUTF8.DecodeRune(bytes.AsSpan(index, pos - index));
            if (size == 0)
            {
                break;
            }

            character += rune >= 0x10000 ? 2 : 1;
            index += size;
        }

        return (line, character);
    }

    /// <summary>Trims JSX multiline whitespace and decodes entities using upstream byte semantics.</summary>
    internal static string FixupWhitespaceAndDecodeEntities(string text)
    {
        byte[] bytes = ScannerUTF8.Encode(text);
        var builder = new StringBuilder();
        bool initial = true;
        int firstNonWhitespace = 0;
        int lastNonWhitespaceEnd = -1;
        for (int i = 0; i < bytes.Length; i++)
        {
            (int rune, int size) = ScannerUTF8.DecodeRune(bytes.AsSpan(i));
            if (StringUtilities.IsLineBreak(rune))
            {
                if (firstNonWhitespace != -1 && lastNonWhitespaceEnd != -1)
                {
                    AddLineOfJsxText(
                        builder,
                        ScannerUTF8.Decode(bytes.AsSpan(firstNonWhitespace, lastNonWhitespaceEnd - firstNonWhitespace + 1)),
                        initial);
                    initial = false;
                }

                firstNonWhitespace = -1;
            }
            else if (!StringUtilities.IsWhiteSpaceSingleLine(rune))
            {
                lastNonWhitespaceEnd = i + size - 1;
                if (firstNonWhitespace == -1)
                {
                    firstNonWhitespace = i;
                }
            }

            if (size > 1)
            {
                i += size - 1;
            }
        }

        if (firstNonWhitespace != -1)
        {
            AddLineOfJsxText(
                builder,
                ScannerUTF8.Decode(bytes.AsSpan(firstNonWhitespace)),
                initial);
        }

        return builder.ToString();
    }

    /// <summary>Replaces supported named and numeric HTML entities while preserving other text.</summary>
    internal static string DecodeEntities(string text)
    {
        byte[] bytes = ScannerUTF8.Encode(text);
        int firstAmpersand = bytes.AsSpan().IndexOf((byte)'&');
        if (firstAmpersand < 0)
        {
            return text;
        }

        var result = new StringBuilder(bytes.Length);
        int start = 0;
        int relativeAmpersand = firstAmpersand;
        while (true)
        {
            AppendDecoded(bytes, start, relativeAmpersand, result);
            start += relativeAmpersand;

            int semi = bytes.AsSpan(start).IndexOf((byte)';');
            if (semi < 0)
            {
                break;
            }

            while (true)
            {
                if (semi <= 1)
                {
                    break;
                }

                int nested = bytes.AsSpan(start + 1, semi - 1).IndexOf((byte)'&');
                if (nested < 0)
                {
                    break;
                }

                int consumed = nested + 1;
                AppendDecoded(bytes, start, consumed, result);
                start += consumed;
                semi -= consumed;
            }

            string entity = ScannerUTF8.Decode(bytes.AsSpan(start + 1, semi - 1));
            (int decoded, bool ok) = DecodeEntity(entity);
            if (ok)
            {
                result.Append(StringUtilities.EncodeJSStringRune(decoded));
            }
            else
            {
                AppendDecoded(bytes, start, semi + 1, result);
            }

            start += semi + 1;
            if (start >= bytes.Length)
            {
                break;
            }

            relativeAmpersand = bytes.AsSpan(start).IndexOf((byte)'&');
            if (relativeAmpersand < 0)
            {
                break;
            }
        }

        if (start < bytes.Length)
        {
            AppendDecoded(bytes, start, bytes.Length - start, result);
        }

        return result.ToString();
    }

    /// <summary>Decodes one entity body into a rune using upstream numeric and named rules.</summary>
    internal static (int Rune, bool Valid) DecodeEntity(string entity)
    {
        if (entity.Length == 0)
        {
            return (0, false);
        }

        if (entity[0] == '#')
        {
            int index = 1;
            if (index >= entity.Length)
            {
                return (0, false);
            }

            int radix = 10;
            if (entity[index] == 'x')
            {
                radix = 16;
                index++;
            }

            if (index >= entity.Length)
            {
                return (0, false);
            }

            long parsed = 0;
            for (; index < entity.Length; index++)
            {
                int ch = entity[index];
                int digit;
                if (radix == 16)
                {
                    if (ch >= '0' && ch <= '9')
                    {
                        digit = ch - '0';
                    }
                    else if (ch >= 'a' && ch <= 'f')
                    {
                        digit = ch - 'a' + 10;
                    }
                    else if (ch >= 'A' && ch <= 'F')
                    {
                        digit = ch - 'A' + 10;
                    }
                    else
                    {
                        return (0, false);
                    }
                }
                else
                {
                    if (ch < '0' || ch > '9')
                    {
                        return (0, false);
                    }

                    digit = ch - '0';
                }

                if (parsed > (int.MaxValue - digit) / radix)
                {
                    return (0, false);
                }

                parsed = parsed * radix + digit;
            }

            return ((int)parsed, true);
        }

        return JsxEntities.Table.TryGetValue(entity, out int value) ? (value, true) : (0, false);
    }

    private static void AddLineOfJsxText(StringBuilder builder, string trimmedLine, bool isInitial)
    {
        string decoded = DecodeEntities(trimmedLine);
        if (!isInitial)
        {
            builder.Append(' ');
        }

        builder.Append(decoded);
    }

    private static void AppendDecoded(byte[] bytes, int start, int length, StringBuilder builder)
    {
        if (length != 0)
        {
            builder.Append(ScannerUTF8.Decode(bytes.AsSpan(start, length)));
        }
    }
}
