// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/scanner/utilities.go and core/core.go line-start logic.
// Apache-2.0 modifications for TypeScriptCS.

using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using StringUtilities = TypeScriptCS.StringUtil.StringUtil;

namespace TypeScriptCS.Scanner;

public partial class Scanner
{
    /// <summary>Returns whether a token kind is an identifier or keyword.</summary>
    internal static bool TokenIsIdentifierOrKeyword(Kind token)
    {
        return (short)token >= (short)Kind.Identifier;
    }

    // Normalizes JSDoc type source text by trimming line breaks, one leading asterisk marker,
    // and surrounding whitespace on every ECMAScript line.
    internal static string NormalizeJSDocTypeSourceText(string text)
    {
        byte[] bytes = ScannerUTF8.Encode(text);
        List<int> lineStarts = ComputeECMALineStarts(bytes);
        if (lineStarts.Count == 1)
        {
            return StripLeadingJSDocComment(text);
        }

        StringBuilder result = new(text.Length);
        const string newLine = "\n";
        for (int i = 0; i < lineStarts.Count; i++)
        {
            if (i > 0)
            {
                result.Append(newLine);
            }
            int lineEnd = i + 1 < lineStarts.Count ? lineStarts[i + 1] : bytes.Length;
            ReadOnlySpan<byte> lineBytes = bytes.AsSpan(lineStarts[i], lineEnd - lineStarts[i]);
            lineBytes = TrimRightLineBreaks(lineBytes);
            result.Append(StripLeadingJSDocComment(ScannerUTF8.Decode(lineBytes)));
        }
        return result.ToString();
    }

    internal static string StripLeadingJSDocComment(string line)
    {
        byte[] bytes = ScannerUTF8.Encode(line);
        int start = 0;
        while (start < bytes.Length)
        {
            (int ch, int size) = ScannerUTF8.DecodeRune(bytes.AsSpan(start));
            if (!StringUtilities.IsWhiteSpaceLike(ch))
            {
                break;
            }
            start += size;
        }
        if (start < bytes.Length && bytes[start] == (byte)'*')
        {
            start++;
        }
        while (start < bytes.Length)
        {
            (int ch, int size) = ScannerUTF8.DecodeRune(bytes.AsSpan(start));
            if (!StringUtilities.IsWhiteSpaceLike(ch))
            {
                break;
            }
            start += size;
        }
        return ScannerUTF8.Decode(bytes.AsSpan(start));
    }

    private static List<int> ComputeECMALineStarts(ReadOnlySpan<byte> text)
    {
        List<int> result = [];
        int textLength = text.Length;
        int pos = 0;
        int lineStart = 0;
        while (pos < textLength)
        {
            byte b = text[pos];
            if (b < ScannerUTF8.RuneSelf)
            {
                pos++;
                if (b == '\r')
                {
                    if (pos < textLength && text[pos] == '\n')
                    {
                        pos++;
                    }
                    result.Add(lineStart);
                    lineStart = pos;
                }
                else if (b == '\n')
                {
                    result.Add(lineStart);
                    lineStart = pos;
                }
            }
            else
            {
                (int ch, int size) = ScannerUTF8.DecodeRune(text[pos..]);
                pos += size;
                if (StringUtilities.IsLineBreak(ch))
                {
                    result.Add(lineStart);
                    lineStart = pos;
                }
            }
        }
        result.Add(lineStart);
        return result;
    }

    private static ReadOnlySpan<byte> TrimRightLineBreaks(ReadOnlySpan<byte> line)
    {
        while (!line.IsEmpty)
        {
            (int ch, int size) = ScannerUTF8.DecodeLastRune(line);
            if (!StringUtilities.IsLineBreak(ch))
            {
                break;
            }
            line = line[..^size];
        }
        return line;
    }

    /// <summary>Returns whether text is an identifier under the given language variant.</summary>
    public static bool IsIdentifierText(string name, LanguageVariant languageVariant)
    {
        byte[] bytes = ScannerUTF8.Encode(name);
        (int ch, int size) = ScannerUTF8.DecodeRune(bytes);
        if (!IsIdentifierStart(ch))
        {
            return false;
        }
        for (int i = size; i < bytes.Length;)
        {
            (ch, size) = ScannerUTF8.DecodeRune(bytes.AsSpan(i));
            if (!IsIdentifierPartEx(ch, languageVariant))
            {
                return false;
            }
            i += size;
        }
        return true;
    }

    /// <summary>Returns whether a JSX intrinsic name starts lowercase or contains a hyphen.</summary>
    public static bool IsIntrinsicJsxName(string name)
    {
        return name.Length != 0 &&
            (name[0] >= 'a' && name[0] <= 'z' || name.Contains('-', StringComparison.Ordinal));
    }
}
