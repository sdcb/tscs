// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/printer/{printer.go,utilities.go} (Comments).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated comment ranges, detached comments, synthetic comments, and UTF-8 comment layout to C#.

using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Scanner;
using TypeScriptCS.Printer.Writer;
using AstTools = TypeScriptCS.Ast.Ast;
using ScannerClass = TypeScriptCS.Scanner.Scanner;
using StringUtilities = TypeScriptCS.StringUtil.StringUtil;
using WriterImpl = TypeScriptCS.Printer.Writer.TextWriter;

namespace TypeScriptCS.Printer.Emit;

internal sealed partial class Printer
{
    private readonly System.Collections.Generic.Stack<DetachedCommentsInfo> _detachedCommentsInfo = new();

    private CommentState? EmitCommentsBeforeNode(Node node)
    {
        if (!ShouldEmitComments(node))
        {
            return null;
        }

        EmitFlags emitFlags = _emitContext.EmitFlags(node);
        TextRange commentRange = _emitContext.CommentRange(node);
        int containerPos = _containerPos;
        int containerEnd = _containerEnd;
        int declarationListContainerEnd = _declarationListContainerEnd;

        EmitLeadingCommentsOfNode(node, emitFlags, commentRange);
        EmitLeadingSyntheticCommentsOfNode(node, emitFlags);
        if ((emitFlags & EmitFlags.NoNestedComments) != 0)
        {
            _commentsDisabled = true;
        }

        return new CommentState
        {
            EmitFlags = emitFlags,
            CommentRange = commentRange,
            ContainerPos = containerPos,
            ContainerEnd = containerEnd,
            DeclarationListContainerEnd = declarationListContainerEnd,
        };
    }

    private void EmitCommentsAfterNode(Node node, CommentState? state)
    {
        if (state is null)
        {
            return;
        }

        if ((state.EmitFlags & EmitFlags.NoNestedComments) != 0)
        {
            _commentsDisabled = false;
        }

        EmitTrailingSyntheticCommentsOfNode(node, state.EmitFlags);
        EmitTrailingCommentsOfNode(
            node,
            state.EmitFlags,
            state.CommentRange,
            state.ContainerPos,
            state.ContainerEnd,
            state.DeclarationListContainerEnd);

        Node? typeNode = _emitContext.GetTypeNode(node);
        if (typeNode is not null)
        {
            EmitTrailingCommentsOfNode(
                node,
                state.EmitFlags,
                typeNode.Loc,
                state.ContainerPos,
                state.ContainerEnd,
                state.DeclarationListContainerEnd);
        }
    }

    private CommentState? EmitCommentsBeforeToken(
        Kind token,
        int pos,
        Node contextNode,
        TokenEmitFlags flags,
        out int updatedPos)
    {
        _ = token;
        if ((flags & TokenEmitFlags.NoComments) != 0 || _commentsDisabled)
        {
            if (_currentSourceFile is not null && !EmitUtilities.PositionIsSynthesized(pos))
            {
                pos = ScannerClass.SkipTrivia(_currentSourceFile.Text, pos);
            }

            updatedPos = pos;
            return null;
        }

        int startPos = pos;
        if (_currentSourceFile is not null)
        {
            pos = ScannerClass.SkipTrivia(_currentSourceFile.Text, pos);
        }

        Node? parseNode = _emitContext.ParseNode(contextNode);
        bool isSimilarNode = parseNode is not null && parseNode.Kind == contextNode.Kind;
        if (!isSimilarNode)
        {
            updatedPos = pos;
            return null;
        }

        if (contextNode.Pos() != startPos)
        {
            bool indentLeading = (flags & TokenEmitFlags.IndentLeadingComments) != 0;
            bool needsIndent = indentLeading &&
                               _currentSourceFile is not null &&
                               !EmitUtilities.PositionsAreOnSameLine(startPos, pos, _currentSourceFile);
            IncreaseIndentIf(needsIndent);
            EmitLeadingComments(startPos, elided: false);
            DecreaseIndentIf(needsIndent);
        }

        updatedPos = pos;
        return new CommentState();
    }

    private void EmitCommentsAfterToken(Kind token, int pos, Node contextNode, CommentState? state)
    {
        _ = token;
        if (state is null)
        {
            return;
        }

        if (contextNode.End() != pos)
        {
            CommentSeparator separator = contextNode.Kind == Kind.JsxExpression
                ? CommentSeparator.None
                : CommentSeparator.Before;
            EmitTrailingComments(pos, separator);
        }
    }

    private CommentState? EmitDetachedCommentsBeforeStatementList(Node node, NodeList statements)
    {
        if (!ShouldEmitDetachedComments(node))
        {
            return null;
        }

        EmitFlags emitFlags = _emitContext.EmitFlags(node);
        int containerPos = _containerPos;
        int containerEnd = _containerEnd;
        int declarationListContainerEnd = _declarationListContainerEnd;
        TextRange detachedRange = statements.Loc;
        bool skipLeadingComments = EmitUtilities.PositionIsSynthesized(detachedRange.Pos) ||
                                   (emitFlags & EmitFlags.NoLeadingComments) != 0;
        if (!skipLeadingComments)
        {
            EmitDetachedCommentsAndUpdateCommentsInfo(detachedRange);
        }

        if ((emitFlags & EmitFlags.NoNestedComments) != 0)
        {
            _commentsDisabled = true;
        }

        return new CommentState
        {
            EmitFlags = emitFlags,
            CommentRange = detachedRange,
            ContainerPos = containerPos,
            ContainerEnd = containerEnd,
            DeclarationListContainerEnd = declarationListContainerEnd,
        };
    }

    private void EmitDetachedCommentsAfterStatementList(Node node, NodeList statements, CommentState? state)
    {
        _ = node;
        if (state is null)
        {
            return;
        }

        TextRange detachedRange = statements.Loc;
        bool skipTrailingComments = _commentsDisabled ||
                                    EmitUtilities.PositionIsSynthesized(detachedRange.End) ||
                                    (state.EmitFlags & EmitFlags.NoTrailingComments) != 0;
        if (!skipTrailingComments)
        {
            bool hasWrittenComment = EmitLeadingComments(detachedRange.End, elided: false);
            if (hasWrittenComment && !Writer.IsAtStartOfLine())
            {
                WriteLine();
            }
        }
    }

    private void EmitLeadingCommentsOfNode(Node node, EmitFlags emitFlags, TextRange commentRange)
    {
        int pos = commentRange.Pos;
        int end = commentRange.End;
        if ((!EmitUtilities.PositionIsSynthesized(pos) || !EmitUtilities.PositionIsSynthesized(end)) && pos != end)
        {
            bool skipLeadingComments = EmitUtilities.PositionIsSynthesized(pos) ||
                                       (emitFlags & EmitFlags.NoLeadingComments) != 0 ||
                                       node.Kind == Kind.JsxText;
            bool skipTrailingComments = EmitUtilities.PositionIsSynthesized(end) ||
                                        (emitFlags & EmitFlags.NoTrailingComments) != 0 ||
                                        node.Kind == Kind.JsxText;
            if (!skipLeadingComments)
            {
                EmitLeadingComments(pos, node.Kind == Kind.NotEmittedStatement);
            }

            if (!skipLeadingComments || (pos >= 0 && (emitFlags & EmitFlags.NoLeadingComments) != 0))
            {
                _containerPos = pos;
            }

            if (!skipTrailingComments || (end >= 0 && (emitFlags & EmitFlags.NoTrailingComments) != 0))
            {
                _containerEnd = end;
                if (node.Kind == Kind.VariableDeclarationList)
                {
                    _declarationListContainerEnd = end;
                }
            }
        }
    }

    private void EmitTrailingCommentsOfNode(
        Node node,
        EmitFlags emitFlags,
        TextRange commentRange,
        int containerPos,
        int containerEnd,
        int declarationListContainerEnd)
    {
        int pos = commentRange.Pos;
        int end = commentRange.End;
        bool skipTrailingComments = end < 0 ||
                                    (emitFlags & EmitFlags.NoTrailingComments) != 0 ||
                                    node.Kind == Kind.JsxText;
        if ((!EmitUtilities.PositionIsSynthesized(pos) || !EmitUtilities.PositionIsSynthesized(end)) && pos != end)
        {
            _containerPos = containerPos;
            _containerEnd = containerEnd;
            _declarationListContainerEnd = declarationListContainerEnd;
            if (!skipTrailingComments && node.Kind != Kind.NotEmittedStatement)
            {
                EmitTrailingComments(end, CommentSeparator.Before);
            }
        }
    }

    private void EmitLeadingSyntheticCommentsOfNode(Node node, EmitFlags emitFlags)
    {
        _ = emitFlags;
        SynthesizedComment[]? comments = _emitContext.GetSyntheticLeadingComments(node);
        if (comments is null)
        {
            return;
        }

        foreach (SynthesizedComment comment in comments)
        {
            EmitLeadingSynthesizedComment(comment);
        }
    }

    private void EmitLeadingSynthesizedComment(SynthesizedComment comment)
    {
        if (comment.HasLeadingNewLine || comment.Kind == Kind.SingleLineCommentTrivia)
        {
            Writer.WriteLine();
        }

        WriteSynthesizedComment(comment);
        if (comment.HasTrailingNewLine || comment.Kind == Kind.SingleLineCommentTrivia)
        {
            Writer.WriteLine();
        }
        else
        {
            Writer.WriteSpace(" ");
        }
    }

    private void EmitTrailingSyntheticCommentsOfNode(Node node, EmitFlags emitFlags)
    {
        _ = emitFlags;
        SynthesizedComment[]? comments = _emitContext.GetSyntheticTrailingComments(node);
        if (comments is null)
        {
            return;
        }

        foreach (SynthesizedComment comment in comments)
        {
            EmitTrailingSynthesizedComment(comment);
        }
    }

    private void EmitTrailingSynthesizedComment(SynthesizedComment comment)
    {
        if (comment.HasLeadingNewLine)
        {
            Writer.WriteLine();
        }
        else if (!Writer.IsAtStartOfLine())
        {
            Writer.WriteSpace(" ");
        }

        WriteSynthesizedComment(comment);
        if (comment.HasTrailingNewLine || comment.Kind == Kind.SingleLineCommentTrivia)
        {
            Writer.WriteLine();
        }
    }

    private static string FormatSynthesizedComment(SynthesizedComment comment)
    {
        return comment.Kind == Kind.MultiLineCommentTrivia
            ? "/*" + comment.Text + "*/"
            : "//" + comment.Text;
    }

    private void WriteSynthesizedComment(SynthesizedComment comment)
    {
        string text = FormatSynthesizedComment(comment);
        ECMALineStarts lineMap = default;
        if (comment.Kind == Kind.MultiLineCommentTrivia)
        {
            lineMap = ECMALineStarts.ComputeECMALineStarts(text);
        }

        WriteCommentRangeWorker(
            text,
            lineMap,
            comment.Kind,
            new TextRange(0, EmitUtilities.EncodeWTF8(text).Length));
    }

    private bool EmitLeadingComments(int pos, bool elided)
    {
        if (_commentsDisabled ||
            _currentSourceFile is null ||
            EmitUtilities.PositionIsSynthesized(pos) ||
            pos == _containerPos)
        {
            return false;
        }

        Tristate tripleSlash = Tristate.TSUnknown;
        if (!elided)
        {
            if (pos == 0 && _currentSourceFile.IsDeclarationFile)
            {
                tripleSlash = Tristate.TSFalse;
            }
        }
        else if (pos == 0)
        {
            tripleSlash = Tristate.TSTrue;
        }
        else
        {
            return false;
        }

        if (_detachedCommentsInfo.Count > 0)
        {
            DetachedCommentsInfo info = _detachedCommentsInfo.Peek();
            if (info.NodePos == pos)
            {
                _detachedCommentsInfo.Pop();
                pos = info.DetachedCommentEndPos;
            }
        }

        List<CommentRange> comments = [];
        foreach (CommentRange comment in ScannerClass.GetLeadingCommentRanges(
                     _emitContext.Factory,
                     _currentSourceFile.Text,
                     pos))
        {
            if (ShouldWriteComment(comment) && ShouldEmitCommentIfTripleSlash(comment, tripleSlash))
            {
                comments.Add(comment);
            }
        }

        if (comments.Count > 0 && ShouldEmitNewLineBeforeLeadingCommentOfPosition(pos, comments[0].Pos))
        {
            WriteLine();
        }

        return EmitComments(comments, CommentSeparator.After);
    }

    private bool ShouldEmitCommentIfTripleSlash(CommentRange comment, Tristate tripleSlash)
    {
        return tripleSlash switch
        {
            Tristate.TSTrue => IsTripleSlashComment(comment),
            Tristate.TSFalse => !IsTripleSlashComment(comment),
            _ => true,
        };
    }

    private bool ShouldEmitNewLineBeforeLeadingCommentOfPosition(int pos, int commentPos)
    {
        if (_currentSourceFile is null || pos == commentPos)
        {
            return false;
        }

        ECMALineStarts lineMap = _currentSourceFile.ECMALineMap();
        return ComputeLineOfPosition(lineMap, pos) != ComputeLineOfPosition(lineMap, commentPos);
    }

    private void EmitLeadingCommentsOfPosition(int pos)
    {
        if (_commentsDisabled || pos == -1)
        {
            return;
        }

        EmitLeadingComments(pos, elided: false);
    }

    private void EmitTrailingComments(int pos, CommentSeparator commentSeparator)
    {
        if (_commentsDisabled ||
            _currentSourceFile is null ||
            (_containerEnd != -1 && (pos == _containerEnd || pos == _declarationListContainerEnd)))
        {
            return;
        }

        List<CommentRange> comments = [];
        foreach (CommentRange comment in ScannerClass.GetTrailingCommentRanges(
                     _emitContext.Factory,
                     _currentSourceFile.Text,
                     pos))
        {
            if (ShouldWriteComment(comment))
            {
                comments.Add(comment);
            }
        }

        EmitComments(comments, commentSeparator);
    }

    private void EmitTrailingCommentsOfPosition(int pos, bool prefixSpace, bool forceNoNewline)
    {
        if (_commentsDisabled || _currentSourceFile is null)
        {
            return;
        }

        if (_containerEnd != -1 && (pos == _containerEnd || pos == _declarationListContainerEnd))
        {
            return;
        }

        List<CommentRange> comments = [];
        foreach (CommentRange comment in ScannerClass.GetTrailingCommentRanges(
                     _emitContext.Factory,
                     _currentSourceFile.Text,
                     pos))
        {
            comments.Add(comment);
        }

        if (comments.Count == 0)
        {
            return;
        }

        foreach (CommentRange comment in comments)
        {
            if (prefixSpace)
            {
                if (!ShouldWriteComment(comment))
                {
                    continue;
                }

                if (!Writer.IsAtStartOfLine())
                {
                    WriteSpace();
                }

                EmitComment(comment);
                if (comment.HasTrailingNewLine)
                {
                    WriteLine();
                }

                continue;
            }

            EmitComment(comment);
            if (forceNoNewline)
            {
                if (comment.Kind == Kind.SingleLineCommentTrivia)
                {
                    WriteLine();
                }
            }
            else if (comment.HasTrailingNewLine)
            {
                WriteLine();
            }
            else
            {
                WriteSpace();
            }
        }
    }

    private void EmitDetachedCommentsAndUpdateCommentsInfo(TextRange textRange)
    {
        if (_currentSourceFile is null)
        {
            return;
        }

        (DetachedCommentsInfo Result, bool HasResult) detached = EmitDetachedComments(textRange);
        if (detached.HasResult)
        {
            _detachedCommentsInfo.Push(detached.Result);
        }
    }

    private (DetachedCommentsInfo Result, bool HasResult) EmitDetachedComments(TextRange textRange)
    {
        if (_currentSourceFile is null)
        {
            return (default, false);
        }

        string text = _currentSourceFile.Text;
        ECMALineStarts lineMap = _currentSourceFile.ECMALineMap();
        List<CommentRange> leadingComments = [];
        if (_commentsDisabled)
        {
            if (textRange.Pos == 0)
            {
                foreach (CommentRange comment in ScannerClass.GetLeadingCommentRanges(
                             _emitContext.Factory,
                             text,
                             textRange.Pos))
                {
                    if (EmitUtilities.IsPinnedComment(text, comment))
                    {
                        leadingComments.Add(comment);
                    }
                }
            }
        }
        else
        {
            leadingComments.AddRange(ScannerClass.GetLeadingCommentRanges(
                _emitContext.Factory,
                text,
                textRange.Pos));
        }

        if (leadingComments.Count > 0)
        {
            List<CommentRange> detachedComments = [];
            CommentRange lastComment = default;
            for (int index = 0; index < leadingComments.Count; index++)
            {
                CommentRange comment = leadingComments[index];
                if (index > 0)
                {
                    int lastCommentLine = ComputeLineOfPosition(lineMap, lastComment.End);
                    int commentLine = ComputeLineOfPosition(lineMap, comment.Pos);
                    if (commentLine >= lastCommentLine + 2)
                    {
                        break;
                    }
                }

                detachedComments.Add(comment);
                lastComment = comment;
            }

            if (detachedComments.Count > 0)
            {
                int lastCommentLine = ComputeLineOfPosition(lineMap, detachedComments[^1].End);
                int nodeLine = ComputeLineOfPosition(lineMap, ScannerClass.SkipTrivia(text, textRange.Pos));
                if (nodeLine >= lastCommentLine + 2)
                {
                    List<CommentRange> commentsToEmit = [];
                    foreach (CommentRange comment in detachedComments)
                    {
                        if (ShouldWriteComment(comment))
                        {
                            commentsToEmit.Add(comment);
                        }
                    }

                    if (commentsToEmit.Count > 0)
                    {
                        if (ShouldEmitNewLineBeforeLeadingCommentOfPosition(textRange.Pos, commentsToEmit[0].Pos))
                        {
                            WriteLine();
                        }

                        EmitComments(commentsToEmit, CommentSeparator.After);
                    }

                    return (
                        new DetachedCommentsInfo(textRange.Pos, detachedComments[^1].End),
                        true);
                }
            }
        }

        return (default, false);
    }

    private bool EmitComments(List<CommentRange> comments, CommentSeparator commentSeparator)
    {
        bool interveningSeparator = false;
        if (comments.Count == 0)
        {
            return false;
        }

        if (commentSeparator == CommentSeparator.Before)
        {
            WriteSpace();
        }

        foreach (CommentRange comment in comments)
        {
            if (interveningSeparator)
            {
                WriteSpace();
                interveningSeparator = false;
            }

            EmitComment(comment);
            if (comment.Kind == Kind.SingleLineCommentTrivia ||
                comment.HasTrailingNewLine && commentSeparator != CommentSeparator.None)
            {
                WriteLine();
            }
            else
            {
                interveningSeparator = commentSeparator != CommentSeparator.None;
            }
        }

        if (interveningSeparator && commentSeparator == CommentSeparator.After)
        {
            WriteSpace();
        }

        return true;
    }

    private void EmitComment(CommentRange comment)
    {
        EmitPos(comment.Pos);
        WriteCommentRange(comment);
        EmitPos(comment.End);
    }

    private bool IsTripleSlashComment(CommentRange comment)
    {
        return _currentSourceFile is not null &&
               EmitUtilities.IsRecognizedTripleSlashComment(_currentSourceFile.Text, comment);
    }

    private void WriteCommentRange(CommentRange comment)
    {
        if (_currentSourceFile is null)
        {
            return;
        }

        WriteCommentRangeWorker(
            _currentSourceFile.Text,
            _currentSourceFile.ECMALineMap(),
            comment.Kind,
            comment.TextRange);
    }

    private void WriteCommentRangeWorker(string text, ECMALineStarts lineMap, Kind kind, TextRange loc)
    {
        byte[] bytes = EmitUtilities.EncodeWTF8(text);
        if (kind == Kind.MultiLineCommentTrivia)
        {
            int indentSize = WriterImpl.GetDefaultIndentSize();
            int firstLine = ComputeLineOfPosition(lineMap, loc.Pos);
            int lineCount = lineMap.Length;
            int firstCommentLineIndent = -1;
            int pos = loc.Pos;
            int currentLine = firstLine;
            for (; pos < loc.End; currentLine++)
            {
                int nextLineStart = currentLine + 1 == lineCount
                    ? bytes.Length + 1
                    : lineMap[currentLine + 1].Value;
                if (pos != loc.Pos)
                {
                    if (firstCommentLineIndent == -1)
                    {
                        firstCommentLineIndent = CalculateIndent(bytes, lineMap[firstLine].Value, loc.Pos);
                    }

                    int currentWriterIndentSpacing = Writer.GetIndent() * indentSize;
                    int spacesToEmit = currentWriterIndentSpacing - firstCommentLineIndent +
                                       CalculateIndent(bytes, pos, nextLineStart);
                    if (spacesToEmit > 0)
                    {
                        int numberOfSingleSpacesToEmit = spacesToEmit % indentSize;
                        string indentSizeSpaceString = WriterImpl.GetIndentString(
                            (spacesToEmit - numberOfSingleSpacesToEmit) / indentSize,
                            indentSize);
                        Writer.RawWrite(indentSizeSpaceString);
                        while (numberOfSingleSpacesToEmit > 0)
                        {
                            Writer.RawWrite(" ");
                            numberOfSingleSpacesToEmit--;
                        }
                    }
                    else
                    {
                        Writer.RawWrite(string.Empty);
                    }
                }

                int end = Math.Min(loc.End, nextLineStart);
                for (int scan = pos; scan < end;)
                {
                    (int ch, int size) = ScannerUTF8.DecodeRune(bytes.AsSpan(scan, end - scan));
                    if (size == 0)
                    {
                        break;
                    }

                    if (StringUtilities.IsLineBreak(ch))
                    {
                        end = scan;
                        break;
                    }

                    scan += size;
                }

                string currentLineText = TrimGoSpace(EmitUtilities.DecodeWTF8(bytes.AsSpan(pos, end - pos)));
                if (currentLineText.Length > 0)
                {
                    WriteComment(currentLineText);
                    if (end != loc.End)
                    {
                        WriteLine();
                    }
                }
                else
                {
                    Writer.WriteLineForce(true);
                }

                pos = nextLineStart;
            }
        }
        else
        {
            WriteComment(EmitUtilities.DecodeWTF8(bytes.AsSpan(loc.Pos, loc.Len())));
        }
    }

    private static int CalculateIndent(byte[] text, int pos, int end)
    {
        int currentLineIndent = 0;
        int indentSize = WriterImpl.GetDefaultIndentSize();
        while (pos < end && pos < text.Length)
        {
            (int ch, int size) = ScannerUTF8.DecodeRune(text.AsSpan(pos, Math.Min(end, text.Length) - pos));
            if (!StringUtilities.IsWhiteSpaceSingleLine(ch))
            {
                break;
            }

            if (ch == '\t')
            {
                currentLineIndent += indentSize - (currentLineIndent % indentSize);
            }
            else
            {
                currentLineIndent++;
            }

            pos += size;
        }

        return currentLineIndent;
    }

    private static string TrimGoSpace(string value)
    {
        int start = 0;
        int end = value.Length;
        while (start < end && IsGoSpace(value[start]))
        {
            start++;
        }

        while (end > start && IsGoSpace(value[end - 1]))
        {
            end--;
        }

        return value[start..end];
    }

    private static bool IsGoSpace(int ch)
    {
        return ch is '\t' or '\n' or '\v' or '\f' or '\r' or ' ' or
            0x0085 or 0x00A0 or 0x1680 or
            >= 0x2000 and <= 0x200A or
            0x2028 or 0x2029 or 0x202F or 0x205F or 0x3000;
    }

    private static int ComputeLineOfPosition(ECMALineStarts lineMap, int pos)
    {
        return ECMALineStarts.PositionToLineAndByteOffset(pos, lineMap).Line;
    }

    private bool ShouldEmitComments(Node node)
    {
        return !_commentsDisabled && node.Kind != Kind.SourceFile;
    }

    private bool HasCommentsAtPosition(int pos)
    {
        if (_currentSourceFile is null)
        {
            return false;
        }

        foreach (CommentRange comment in ScannerClass.GetTrailingCommentRanges(
                     _emitContext.Factory,
                     _currentSourceFile.Text,
                     pos + 1))
        {
            _ = comment;
            return true;
        }

        foreach (CommentRange comment in ScannerClass.GetLeadingCommentRanges(
                     _emitContext.Factory,
                     _currentSourceFile.Text,
                     pos + 1))
        {
            _ = comment;
            return true;
        }

        return false;
    }

    private bool ShouldWriteComment(CommentRange comment)
    {
        return !Options.OnlyPrintJSDocStyle ||
               (_currentSourceFile is not null &&
                (EmitUtilities.IsJSDocLikeText(_currentSourceFile.Text, comment) ||
                 EmitUtilities.IsPinnedComment(_currentSourceFile.Text, comment)));
    }

    private bool ShouldEmitDetachedComments(Node node)
    {
        if (node.Kind != Kind.SourceFile)
        {
            return true;
        }

        SourceFile file = (SourceFile)node;
        Node[]? statements = file.Statements?.Nodes;
        return statements is null ||
               statements.Length == 0 ||
               !AstTools.IsPrologueDirective(statements[0]) ||
               EmitUtilities.NodeIsSynthesized(statements[0]);
    }

    private enum CommentSeparator
    {
        None,
        Before,
        After,
    }

    private sealed class CommentState
    {
        internal EmitFlags EmitFlags { get; set; }

        internal TextRange CommentRange { get; set; }

        internal int ContainerPos { get; set; }

        internal int ContainerEnd { get; set; }

        internal int DeclarationListContainerEnd { get; set; }
    }

    private readonly record struct DetachedCommentsInfo(int NodePos, int DetachedCommentEndPos);
}
