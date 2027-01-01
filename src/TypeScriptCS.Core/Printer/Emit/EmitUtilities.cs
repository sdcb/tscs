// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/printer/{printer.go,utilities.go} and ast/utilities.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated emission predicates and UTF-8-aware source line helpers to C#.

using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Scanner;
using StringUtilities = TypeScriptCS.StringUtil.StringUtil;
using AstTools = TypeScriptCS.Ast.Ast;
using ScannerClass = TypeScriptCS.Scanner.Scanner;

namespace TypeScriptCS.Printer.Emit;

/// <summary>Provides translated printer helpers that depend only on AST nodes and source positions.</summary>
internal static class EmitUtilities
{
    internal static string GetNewLineCharacter(NewLineKind newLine)
    {
        return newLine == NewLineKind.CRLF ? "\r\n" : "\n";
    }

    internal static bool PositionIsSynthesized(int pos) => pos < 0;

    internal static bool NodeIsSynthesized(Node node)
    {
        return PositionIsSynthesized(node.Pos()) || PositionIsSynthesized(node.End());
    }

    internal static bool RangeIsSynthesized(TextRange loc)
    {
        return PositionIsSynthesized(loc.Pos) || PositionIsSynthesized(loc.End);
    }

    internal static bool IsNotPrologueDirective(Node node) => !AstTools.IsPrologueDirective(node);

    internal static bool IsModifier(Node node) => AstTools.IsModifierKind(node.Kind);

    internal static bool IsParseTreeNode(Node node) => (node.Flags & NodeFlags.Synthesized) == 0;

    internal static bool IsVarLet(Node node)
    {
        return (AstTools.GetCombinedNodeFlags(node) & NodeFlags.BlockScoped) == NodeFlags.Let;
    }

    internal static bool IsVarConst(Node node)
    {
        return (AstTools.GetCombinedNodeFlags(node) & NodeFlags.BlockScoped) == NodeFlags.Const;
    }

    internal static bool IsVarUsing(Node node)
    {
        return (AstTools.GetCombinedNodeFlags(node) & NodeFlags.BlockScoped) == NodeFlags.Using;
    }

    internal static bool IsVarAwaitUsing(Node node)
    {
        return (AstTools.GetCombinedNodeFlags(node) & NodeFlags.BlockScoped) == NodeFlags.AwaitUsing;
    }

    internal static bool RangeIsOnSingleLine(TextRange range, SourceFile sourceFile)
    {
        return RangeStartIsOnSameLineAsRangeEnd(range, range, sourceFile);
    }

    internal static bool RangeStartPositionsAreOnSameLine(TextRange range1, TextRange range2, SourceFile sourceFile)
    {
        return PositionsAreOnSameLine(
            GetStartPositionOfRange(range1, sourceFile, includeComments: false),
            GetStartPositionOfRange(range2, sourceFile, includeComments: false),
            sourceFile);
    }

    internal static bool RangeEndPositionsAreOnSameLine(TextRange range1, TextRange range2, SourceFile sourceFile)
    {
        return PositionsAreOnSameLine(range1.End, range2.End, sourceFile);
    }

    internal static bool RangeStartIsOnSameLineAsRangeEnd(TextRange range1, TextRange range2, SourceFile sourceFile)
    {
        return PositionsAreOnSameLine(
            GetStartPositionOfRange(range1, sourceFile, includeComments: false),
            range2.End,
            sourceFile);
    }

    internal static bool RangeEndIsOnSameLineAsRangeStart(TextRange range1, TextRange range2, SourceFile sourceFile)
    {
        return PositionsAreOnSameLine(
            range1.End,
            GetStartPositionOfRange(range2, sourceFile, includeComments: false),
            sourceFile);
    }

    internal static int GetStartPositionOfRange(TextRange range, SourceFile sourceFile, bool includeComments)
    {
        if (PositionIsSynthesized(range.Pos))
        {
            return -1;
        }

        return ScannerClass.SkipTriviaEx(
            sourceFile.Text,
            range.Pos,
            new SkipTriviaOptions { StopAtComments = includeComments });
    }

    internal static bool PositionsAreOnSameLine(int pos1, int pos2, SourceFile sourceFile)
    {
        return GetLinesBetweenPositions(sourceFile, pos1, pos2) == 0;
    }

    internal static int GetLinesBetweenPositions(SourceFile sourceFile, int pos1, int pos2)
    {
        if (pos1 == pos2)
        {
            return 0;
        }

        ECMALineStarts lineStarts = sourceFile.ECMALineMap();
        int lower = Math.Min(pos1, pos2);
        int upper = Math.Max(pos1, pos2);
        int lowerLine = ECMALineStarts.PositionToLineAndByteOffset(lower, lineStarts).Line;
        int upperLine = ECMALineStarts.PositionToLineAndByteOffset(upper, lineStarts).Line;
        return pos1 < pos2 ? upperLine - lowerLine : lowerLine - upperLine;
    }

    internal static int GetLinesBetweenRangeEndAndRangeStart(
        TextRange range1,
        TextRange range2,
        SourceFile sourceFile,
        bool includeSecondRangeComments)
    {
        int range2Start = GetStartPositionOfRange(range2, sourceFile, includeSecondRangeComments);
        return GetLinesBetweenPositions(sourceFile, range1.End, range2Start);
    }

    internal static int GetLinesBetweenPositionAndPrecedingNonWhitespaceCharacter(
        int pos,
        int stopPos,
        SourceFile sourceFile,
        bool includeComments)
    {
        int startPos = ScannerClass.SkipTriviaEx(
            sourceFile.Text,
            pos,
            new SkipTriviaOptions { StopAtComments = includeComments });
        int previousPos = GetPreviousNonWhitespacePosition(startPos, stopPos, sourceFile);
        return GetLinesBetweenPositions(sourceFile, previousPos >= 0 ? previousPos : stopPos, startPos);
    }

    internal static int GetLinesBetweenPositionAndNextNonWhitespaceCharacter(
        int pos,
        int stopPos,
        SourceFile sourceFile,
        bool includeComments)
    {
        int nextPos = ScannerClass.SkipTriviaEx(
            sourceFile.Text,
            pos,
            new SkipTriviaOptions { StopAtComments = includeComments });
        return GetLinesBetweenPositions(sourceFile, pos, stopPos < nextPos ? stopPos : nextPos);
    }

    private static int GetPreviousNonWhitespacePosition(int pos, int stopPos, SourceFile sourceFile)
    {
        byte[] bytes = ScannerUTF8.Encode(sourceFile.Text);
        for (; pos >= stopPos; pos--)
        {
            if ((uint)pos < (uint)bytes.Length && !StringUtilities.IsWhiteSpaceLike(bytes[pos]))
            {
                return pos;
            }
        }

        return -1;
    }

    internal static bool SiblingNodePositionsAreComparable(EmitContext emitContext, Node previousNode, Node nextNode)
    {
        if (nextNode.Pos() < previousNode.End())
        {
            return false;
        }

        previousNode = emitContext.MostOriginal(previousNode)!;
        nextNode = emitContext.MostOriginal(nextNode)!;
        Node? parent = previousNode.Parent;
        if (parent is null || !ReferenceEquals(parent, nextNode.Parent))
        {
            return false;
        }

        Node? previousSibling = null;
        bool adjacent = false;
        parent.ForEachChild(child =>
        {
            if (ReferenceEquals(child, previousNode))
            {
                previousSibling = child;
                return false;
            }

            if (ReferenceEquals(child, nextNode))
            {
                adjacent = previousSibling is not null;
                return true;
            }

            if (previousSibling is not null)
            {
                previousSibling = null;
            }

            return false;
        });
        return adjacent;
    }

    internal static Node SkipSynthesizedParentheses(Node node)
    {
        while (node.Kind == Kind.ParenthesizedExpression && NodeIsSynthesized(node))
        {
            node = ((ParenthesizedExpression)node).Expression!;
        }

        return node;
    }

    internal static bool IsNewExpressionWithoutArguments(Node node)
    {
        return node.Kind == Kind.NewExpression && ((NewExpression)node).Arguments is null;
    }

    internal static bool HasUnparenthesizedCallAtStartOfMemberChain(Node node)
    {
        while (true)
        {
            node = AstTools.SkipPartiallyEmittedExpressions(node);
            if (AstTools.GetExpressionPrecedence(node) < OperatorPrecedence.Member)
            {
                return false;
            }

            switch (node.Kind)
            {
                case Kind.CallExpression:
                    return true;
                case Kind.PropertyAccessExpression:
                case Kind.ElementAccessExpression:
                case Kind.ExpressionWithTypeArguments:
                    node = AstTools.GetExpression(node)!;
                    break;
                case Kind.TaggedTemplateExpression:
                    node = ((TaggedTemplateExpression)node).Tag!;
                    break;
                default:
                    return false;
            }
        }
    }

    internal static bool IsBinaryOperation(Node node, Kind token)
    {
        node = AstTools.SkipPartiallyEmittedExpressions(node);
        return node.Kind == Kind.BinaryExpression && ((BinaryExpression)node).OperatorToken!.Kind == token;
    }

    internal static bool IsSynthesizedForEmit(Node node)
    {
        return NodeIsSynthesized(node) || (node.Flags & NodeFlags.Synthesized) != 0;
    }

    internal static bool MixingBinaryOperatorsRequiresParentheses(Kind a, Kind b)
    {
        if (a == Kind.QuestionQuestionToken)
        {
            return b == Kind.AmpersandAmpersandToken || b == Kind.BarBarToken;
        }

        if (b == Kind.QuestionQuestionToken)
        {
            return a == Kind.AmpersandAmpersandToken || a == Kind.BarBarToken;
        }

        return false;
    }

    internal static bool IsImmediatelyInvokedFunctionExpressionOrArrowFunction(Node node)
    {
        node = AstTools.SkipPartiallyEmittedExpressions(node);
        if (node.Kind != Kind.CallExpression)
        {
            return false;
        }

        node = AstTools.SkipPartiallyEmittedExpressions(((CallExpression)node).Expression!);
        return node.Kind == Kind.FunctionExpression || node.Kind == Kind.ArrowFunction;
    }

    internal static int GreatestEnd(int end, params object?[] nodes)
    {
        for (int index = nodes.Length - 1; index >= 0; index--)
        {
            object? value = nodes[index];
            int nodeEnd;
            switch (value)
            {
                case Node node:
                    nodeEnd = node.End();
                    break;
                case NodeList list:
                    nodeEnd = list.End();
                    break;
                case TextRange range:
                    nodeEnd = range.End;
                    break;
                case null:
                    continue;
                default:
                    throw new InvalidOperationException("Unhandled end-bearing value: " + value.GetType().Name);
            }

            if (end < nodeEnd)
            {
                end = nodeEnd;
            }
        }

        return end;
    }

    internal static bool IsArrayHole(Node node)
    {
        return node.Kind == Kind.OmittedExpression ||
               (node.Kind == Kind.BindingElement && ((BindingElement)node).Name is null);
    }

    internal static bool IsJSDocLikeText(string text, CommentRange comment)
    {
        byte[] bytes = ScannerUTF8.Encode(text);
        return comment.Kind == Kind.MultiLineCommentTrivia &&
               comment.Len() >= 5 &&
               comment.Pos + 3 < bytes.Length &&
               bytes[comment.Pos + 2] == (byte)'*' &&
               bytes[comment.Pos + 3] != (byte)'/';
    }

    internal static bool IsPinnedComment(string text, CommentRange comment)
    {
        byte[] bytes = ScannerUTF8.Encode(text);
        return comment.Kind == Kind.MultiLineCommentTrivia &&
               comment.Len() > 5 &&
               comment.Pos + 2 < bytes.Length &&
               bytes[comment.Pos + 2] == (byte)'!';
    }
}
