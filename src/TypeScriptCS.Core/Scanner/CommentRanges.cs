// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7,
// tsc/internal/scanner/scanner.go (GetLeadingCommentRanges, GetTrailingCommentRanges,
// iterateCommentRanges).
// Apache-2.0 modifications: translated from Go to C# while retaining lazy iteration and UTF-8 byte offsets.

using TypeScriptCS.Ast;
using StringUtilities = TypeScriptCS.StringUtil.StringUtil;

namespace TypeScriptCS.Scanner;

public partial class Scanner
{
    private const int MaxASCII = 0x7F;

    /// <summary>
    /// Returns a lazy sequence of leading comment ranges at or after the supplied UTF-8 byte position.
    /// </summary>
    /// <param name="factory">The node factory retained for parity with the upstream signature.</param>
    /// <param name="text">The source text whose encoded UTF-8 bytes are scanned.</param>
    /// <param name="pos">The inclusive UTF-8 byte offset at which to begin scanning.</param>
    /// <returns>A lazy sequence of comment ranges in source order.</returns>
    internal static IEnumerable<CommentRange> GetLeadingCommentRanges(NodeFactory factory, string text, int pos)
    {
        return IterateCommentRanges(factory, text, pos, trailing: false);
    }

    /// <summary>
    /// Returns a lazy sequence of leading comment ranges in an immutable UTF-8 byte view.
    /// </summary>
    /// <param name="factory">The node factory retained for parity with the upstream signature.</param>
    /// <param name="text">The raw UTF-8 source bytes whose positions are scanned without copying.</param>
    /// <param name="pos">The inclusive UTF-8 byte offset at which to begin scanning.</param>
    /// <returns>A lazy sequence of comment ranges in source order.</returns>
    internal static IEnumerable<CommentRange> GetLeadingCommentRanges(NodeFactory factory, SourceTextBytes text, int pos)
    {
        return IterateCommentRanges(factory, text, pos, trailing: false);
    }

    /// <summary>
    /// Returns a lazy sequence of trailing comment ranges before the next CR or LF line break at or after the supplied position.
    /// </summary>
    /// <param name="factory">The node factory retained for parity with the upstream signature.</param>
    /// <param name="text">The source text whose encoded UTF-8 bytes are scanned.</param>
    /// <param name="pos">The inclusive UTF-8 byte offset at which to begin scanning.</param>
    /// <returns>A lazy sequence of comment ranges in source order.</returns>
    internal static IEnumerable<CommentRange> GetTrailingCommentRanges(NodeFactory factory, string text, int pos)
    {
        return IterateCommentRanges(factory, text, pos, trailing: true);
    }

    /// <summary>
    /// Returns a lazy sequence of trailing comment ranges in an immutable UTF-8 byte view.
    /// </summary>
    /// <param name="factory">The node factory retained for parity with the upstream signature.</param>
    /// <param name="text">The raw UTF-8 source bytes whose positions are scanned without copying.</param>
    /// <param name="pos">The inclusive UTF-8 byte offset at which to begin scanning.</param>
    /// <returns>A lazy sequence of comment ranges in source order.</returns>
    internal static IEnumerable<CommentRange> GetTrailingCommentRanges(NodeFactory factory, SourceTextBytes text, int pos)
    {
        return IterateCommentRanges(factory, text, pos, trailing: true);
    }

    /// <summary>
    /// Iterates over each comment range following the provided position. Single-line ranges include the leading
    /// double-slash characters but exclude the ending line break. Multi-line ranges include both delimiters.
    /// </summary>
    /// <param name="factory">The node factory retained for parity with the upstream signature.</param>
    /// <param name="text">The source text whose encoded UTF-8 bytes are scanned.</param>
    /// <param name="pos">The inclusive UTF-8 byte offset at which to begin scanning.</param>
    /// <param name="trailing">Whether collection starts immediately and stops at the next CR or LF line break.</param>
    /// <returns>A lazy sequence of comment ranges in source order.</returns>
    internal static IEnumerable<CommentRange> IterateCommentRanges(
        NodeFactory factory,
        string text,
        int pos,
        bool trailing)
    {
        // Encoding remains lazy until the first enumeration, matching the previous
        // iterator-body execution point.
        foreach (CommentRange commentRange in IterateCommentRanges(
                     factory,
                     SourceTextBytes.FromString(text),
                     pos,
                     trailing))
        {
            yield return commentRange;
        }
    }

    /// <summary>
    /// Iterates over each comment range in an immutable UTF-8 byte view.
    /// </summary>
    /// <param name="factory">The node factory retained for parity with the upstream signature.</param>
    /// <param name="text">The raw UTF-8 source bytes whose positions are scanned without copying.</param>
    /// <param name="pos">The inclusive UTF-8 byte offset at which to begin scanning.</param>
    /// <param name="trailing">Whether collection starts immediately and stops at the next CR or LF line break.</param>
    /// <returns>A lazy sequence of comment ranges in source order.</returns>
    internal static IEnumerable<CommentRange> IterateCommentRanges(
        NodeFactory factory,
        SourceTextBytes text,
        int pos,
        bool trailing)
    {
        // CommentRange is a value type whose existing constructor matches the upstream
        // NodeFactory.NewCommentRange method, so this file does not redeclare that member.
        _ = factory;

        int length = text.Length;
        int pendingPos = 0;
        int pendingEnd = 0;
        Kind pendingKind = default;
        bool pendingHasTrailingNewLine = false;
        bool hasPendingCommentRange = false;
        bool collecting = trailing;
        if (pos == 0)
        {
            collecting = true;
            if (IsShebangTrivia(text, pos))
            {
                pos = ScanShebangTrivia(text, pos);
            }
        }

        while (pos >= 0 && pos < length)
        {
            (int ch, int size) = ScannerUTF8.DecodeRune(text.AsSpan(pos));
            switch (ch)
            {
                case '\r':
                    if (pos + 1 < length && text[pos + 1] == (byte)'\n')
                    {
                        pos++;
                    }
                    goto case '\n';
                case '\n':
                    pos++;
                    if (trailing)
                    {
                        goto scanDone;
                    }

                    collecting = true;
                    if (hasPendingCommentRange)
                    {
                        pendingHasTrailingNewLine = true;
                    }

                    continue;
                case '\t':
                case '\v':
                case '\f':
                case ' ':
                    pos++;
                    continue;
                case '/':
                    byte nextChar = 0;
                    if (pos + 1 < length)
                    {
                        nextChar = text[pos + 1];
                    }
                    bool hasTrailingNewLine = false;
                    if (nextChar == (byte)'/' || nextChar == (byte)'*')
                    {
                        Kind kind;
                        if (nextChar == (byte)'/')
                        {
                            kind = Kind.SingleLineCommentTrivia;
                        }
                        else
                        {
                            kind = Kind.MultiLineCommentTrivia;
                        }

                        int startPos = pos;
                        pos += 2;
                        if (nextChar == (byte)'/')
                        {
                            while (pos < length)
                            {
                                (int c, int s) = ScannerUTF8.DecodeRune(text.AsSpan(pos));
                                if (StringUtilities.IsLineBreak(c))
                                {
                                    hasTrailingNewLine = true;
                                    break;
                                }
                                pos += s;
                            }
                        }
                        else
                        {
                            int i = text.AsSpan(pos).IndexOf("*/"u8);
                            if (i >= 0)
                            {
                                pos += i + 2;
                            }
                            else
                            {
                                pos = length;
                            }
                        }

                        if (collecting)
                        {
                            if (hasPendingCommentRange)
                            {
                                yield return new CommentRange(
                                    pendingKind,
                                    pendingPos,
                                    pendingEnd,
                                    pendingHasTrailingNewLine);
                            }

                            pendingPos = startPos;
                            pendingEnd = pos;
                            pendingKind = kind;
                            pendingHasTrailingNewLine = hasTrailingNewLine;
                            hasPendingCommentRange = true;
                        }

                        continue;
                    }
                    goto scanDone;
                default:
                    if (ch > MaxASCII && StringUtilities.IsWhiteSpaceLike(ch))
                    {
                        if (hasPendingCommentRange && StringUtilities.IsLineBreak(ch))
                        {
                            pendingHasTrailingNewLine = true;
                        }
                        pos += size;
                        continue;
                    }
                    goto scanDone;
            }
        }

    scanDone:
        if (hasPendingCommentRange)
        {
            yield return new CommentRange(
                pendingKind,
                pendingPos,
                pendingEnd,
                pendingHasTrailingNewLine);
        }
    }
}
