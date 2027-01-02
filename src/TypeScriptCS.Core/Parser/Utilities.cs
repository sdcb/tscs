// Derived from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/parser/utilities.go. Licensed under the Apache License, Version 2.0; modified for TypeScriptCS.
// Apache-2.0 modifications: retain the original string overload and add an internal UTF-8
// byte-view overload so callers can reuse encoded source bytes without changing range order
// or byte offsets.

using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Scanner;
using AstHelpers = TypeScriptCS.Ast.Ast;
using ScannerClass = TypeScriptCS.Scanner.Scanner;
using ScannerUTF8 = TypeScriptCS.Scanner.ScannerUTF8;

namespace TypeScriptCS.Parser;

/// <summary>
/// Package-level helpers shared by the parser and JSDoc parser.
/// </summary>
internal static class ParserUtilities
{
    /// <summary>
    /// Gets the scanner language variant for a script kind.
    /// </summary>
    internal static LanguageVariant GetLanguageVariant(ScriptKind scriptKind)
    {
        switch (scriptKind)
        {
            case ScriptKind.TSX:
            case ScriptKind.JSX:
            case ScriptKind.JS:
            case ScriptKind.JSON:
                // .tsx and .jsx files are treated as jsx language variant.
                return LanguageVariant.JSX;
        }

        return LanguageVariant.Standard;
    }

    /// <summary>
    /// Returns whether a token kind is an identifier or keyword.
    /// </summary>
    internal static bool TokenIsIdentifierOrKeyword(Kind token)
    {
        return (int)token >= (int)Kind.Identifier;
    }

    /// <summary>
    /// Returns whether a token kind is an identifier, keyword, or greater-than token.
    /// </summary>
    internal static bool TokenIsIdentifierOrKeywordOrGreaterThan(Kind token)
    {
        return token == Kind.GreaterThanToken || TokenIsIdentifierOrKeyword(token);
    }

    /// <summary>
    /// Collects and filters the comment ranges that can contain JSDoc for a node.
    /// Positions in <paramref name="text"/> are UTF-8 byte offsets.
    /// </summary>
    /// <param name="f">The node factory retained for parity with the upstream signature.</param>
    /// <param name="commentRanges">Existing comment ranges to extend, or <see langword="null"/>.</param>
    /// <param name="node">The node whose JSDoc comment ranges are collected.</param>
    /// <param name="text">The source text whose encoded UTF-8 bytes are scanned.</param>
    /// <returns>The filtered comment ranges in upstream collection order.</returns>
    internal static List<CommentRange> GetJSDocCommentRanges(
        NodeFactory f,
        List<CommentRange>? commentRanges,
        Node node,
        string text)
    {
        return GetJSDocCommentRanges(
            f,
            commentRanges,
            node,
            SourceTextBytes.FromString(text));
    }

    /// <summary>
    /// Collects and filters the comment ranges that can contain JSDoc for a node.
    /// Positions in <paramref name="text"/> are UTF-8 byte offsets.
    /// </summary>
    /// <param name="f">The node factory retained for parity with the upstream signature.</param>
    /// <param name="commentRanges">Existing comment ranges to extend, or <see langword="null"/>.</param>
    /// <param name="node">The node whose JSDoc comment ranges are collected.</param>
    /// <param name="text">The immutable raw UTF-8 source bytes scanned without re-encoding.</param>
    /// <returns>The filtered comment ranges in upstream collection order.</returns>
    internal static List<CommentRange> GetJSDocCommentRanges(
        NodeFactory f,
        List<CommentRange>? commentRanges,
        Node node,
        SourceTextBytes text)
    {
        commentRanges ??= [];

        switch (node.Kind)
        {
            case Kind.Parameter:
            case Kind.TypeParameter:
            case Kind.FunctionExpression:
            case Kind.ArrowFunction:
            case Kind.ParenthesizedExpression:
            case Kind.VariableDeclaration:
            case Kind.ExportSpecifier:
                foreach (CommentRange commentRange in ScannerClass.GetTrailingCommentRanges(f, text, node.Pos()))
                {
                    commentRanges.Add(commentRange);
                }

                foreach (CommentRange commentRange in ScannerClass.GetLeadingCommentRanges(f, text, node.Pos()))
                {
                    commentRanges.Add(commentRange);
                }

                break;

            default:
                foreach (CommentRange commentRange in ScannerClass.GetLeadingCommentRanges(f, text, node.Pos()))
                {
                    commentRanges.Add(commentRange);
                }

                break;
        }

        // Keep if the comment starts with '/**' but not if it is '/**/'.
        commentRanges.RemoveAll(comment =>
        {
            int commentStart = comment.Pos;
            int commentLen = comment.End - commentStart;
            return comment.End > node.End()
                || commentLen < 4
                || text[commentStart + 1] != (byte)'*'
                || text[commentStart + 2] != (byte)'*'
                || text[commentStart + 3] == (byte)'/';
        });

        return commentRanges;
    }

    /// <summary>
    /// Returns whether a token kind is a keyword or punctuation token.
    /// </summary>
    internal static bool IsKeywordOrPunctuation(Kind token)
    {
        return AstHelpers.IsKeywordKind(token) || AstHelpers.IsPunctuationKind(token);
    }

    /// <summary>
    /// Returns whether UTF-8 source text begins with a JSDoc-like opening token.
    /// </summary>
    internal static bool IsJSDocLikeText(string text)
    {
        byte[] textBytes = ScannerUTF8.Encode(text);
        return textBytes.Length >= 4
            && textBytes[1] == '*'
            && textBytes[2] == '*'
            && textBytes[3] != '/';
    }
}
