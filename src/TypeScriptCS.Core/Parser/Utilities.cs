// Derived from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/parser/utilities.go. Licensed under the Apache License, Version 2.0; modified for TypeScriptCS.

using TypeScriptCS.Ast;
using TypeScriptCS.Core;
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
    internal static List<CommentRange> GetJSDocCommentRanges(
        NodeFactory f,
        List<CommentRange>? commentRanges,
        Node node,
        string text)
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

        // Go indexes the source text by UTF-8 byte offset.
        byte[] textBytes = ScannerUTF8.Encode(text);

        // Keep if the comment starts with '/**' but not if it is '/**/'.
        commentRanges.RemoveAll(comment =>
        {
            int commentStart = comment.Pos;
            int commentLen = comment.End - commentStart;
            return comment.End > node.End()
                || commentLen < 4
                || textBytes[commentStart + 1] != '*'
                || textBytes[commentStart + 2] != '*'
                || textBytes[commentStart + 3] == '/';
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
