// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7), internal/sourcemap/util.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated from Go to C# for TypeScriptCS.

namespace TypeScriptCS.SourceMap;

/// <summary>Provides helpers for source map comments.</summary>
internal static class SourceMapUtil
{
    /// <summary>Tries to find the <c>sourceMappingURL</c> comment at the end of a file.</summary>
    internal static string TryGetSourceMappingURL(ECMALineInfo? lineInfo)
    {
        if (lineInfo is not null)
        {
            for (int index = lineInfo.LineCount() - 1; index >= 0; index--)
            {
                string line = lineInfo.LineText(index);
                line = TrimLeftUnicodeSpace(line);
                line = TrimRightLineBreak(line);
                if (line.Length == 0)
                {
                    continue;
                }
                if (line.Length < 4 ||
                    !line.StartsWith("//", StringComparison.Ordinal) ||
                    line[2] != '#' && line[2] != '@' ||
                    line[3] != ' ')
                {
                    break;
                }

                const string prefix = "sourceMappingURL=";
                ReadOnlySpan<char> candidate = line.AsSpan(4);
                if (candidate.StartsWith(prefix, StringComparison.Ordinal))
                {
                    return TrimRightUnicodeSpace(candidate[prefix.Length..].ToString());
                }
            }
        }
        return "";
    }

    private static string TrimLeftUnicodeSpace(string value)
    {
        int start = 0;
        while (start < value.Length && IsUnicodeSpace(value[start]))
        {
            start++;
        }
        return value[start..];
    }

    private static string TrimRightUnicodeSpace(string value)
    {
        int end = value.Length;
        while (end > 0 && IsUnicodeSpace(value[end - 1]))
        {
            end--;
        }
        return value[..end];
    }

    private static string TrimRightLineBreak(string value)
    {
        int end = value.Length;
        while (end > 0 && IsLineBreak(value[end - 1]))
        {
            end--;
        }
        return value[..end];
    }

    // Matches Go's unicode.IsSpace, including the Unicode White_Space property.
    private static bool IsUnicodeSpace(char ch)
    {
        switch (ch)
        {
            case '\t':
            case '\n':
            case '\v':
            case '\f':
            case '\r':
            case ' ':
            case '\u0085':
            case '\u00A0':
            case '\u1680':
            case '\u2028':
            case '\u2029':
            case '\u202F':
            case '\u205F':
            case '\u3000':
                return true;
            default:
                return ch >= '\u2000' && ch <= '\u200A';
        }
    }

    // Matches stringutil.IsLineBreak: LF, CR, line separator, and paragraph separator.
    private static bool IsLineBreak(char ch)
    {
        return ch is '\n' or '\r' or '\u2028' or '\u2029';
    }
}
