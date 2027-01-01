// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/printer/{printer.go,utilities.go}.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated list delimiting, source-newline preservation, and EOF-aware line layout to C#.

using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using AstTools = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Printer.Emit;

internal sealed partial class Printer
{
    private void WriteLineOrSpace(Node parentNode, Node prevChildNode, Node nextChildNode)
    {
        if (ShouldEmitOnSingleLine(parentNode))
        {
            WriteSpace();
        }
        else if (Options.PreserveSourceNewlines)
        {
            int lines = GetLinesBetweenNodes(parentNode, prevChildNode, nextChildNode);
            if (lines > 0)
            {
                WriteLineRepeat(lines);
            }
            else
            {
                WriteSpace();
            }
        }
        else
        {
            WriteLine();
        }
    }

    private void WriteLinesAndIndent(int lineCount, bool writeSpaceIfNotIndenting)
    {
        if (lineCount > 0)
        {
            IncreaseIndent();
            WriteLineRepeat(lineCount);
        }
        else if (writeSpaceIfNotIndenting)
        {
            WriteSpace();
        }
    }

    private bool WriteLineSeparatorsAndIndentBefore(Node node, Node parent)
    {
        if (Options.PreserveSourceNewlines)
        {
            int leadingNewlines = GetLeadingLineTerminatorCount(parent, node, ListFormat.None);
            if (leadingNewlines > 0)
            {
                WriteLinesAndIndent(leadingNewlines, writeSpaceIfNotIndenting: false);
                return true;
            }
        }

        return false;
    }

    private void WriteLineSeparatorsAfter(Node node, Node parent)
    {
        if (Options.PreserveSourceNewlines)
        {
            int trailingNewlines = GetClosingLineTerminatorCount(
                parent,
                node,
                ListFormat.None,
                new TextRange(-1, -1));
            if (trailingNewlines > 0)
            {
                WriteLineRepeat(trailingNewlines);
            }
        }
    }

    private int GetLinesBetweenNodes(Node parent, Node node1, Node node2)
    {
        if (ShouldElideIndentation(parent))
        {
            return 0;
        }

        parent = EmitUtilities.SkipSynthesizedParentheses(parent);
        node1 = EmitUtilities.SkipSynthesizedParentheses(node1);
        node2 = EmitUtilities.SkipSynthesizedParentheses(node2);

        if (ShouldEmitOnNewLine(node2, ListFormat.None))
        {
            return 1;
        }

        if (_currentSourceFile is not null &&
            !EmitUtilities.NodeIsSynthesized(parent) &&
            !EmitUtilities.NodeIsSynthesized(node1) &&
            !EmitUtilities.NodeIsSynthesized(node2))
        {
            if (Options.PreserveSourceNewlines)
            {
                return GetEffectiveLines(includeComments => EmitUtilities.GetLinesBetweenRangeEndAndRangeStart(
                    node1.Loc,
                    node2.Loc,
                    _currentSourceFile,
                    includeComments));
            }

            return EmitUtilities.RangeEndIsOnSameLineAsRangeStart(node1.Loc, node2.Loc, _currentSourceFile) ? 0 : 1;
        }

        return 0;
    }

    private int GetEffectiveLines(Func<bool, int> getLineDifference)
    {
        if (!Options.PreserveSourceNewlines)
        {
            throw new InvalidOperationException("Should not be called when preserveSourceNewlines is false.");
        }

        int lines = getLineDifference(true);
        return lines == 0 ? getLineDifference(false) : lines;
    }

    private int GetLeadingLineTerminatorCount(Node? parentNode, Node? firstChild, ListFormat format)
    {
        if ((format & ListFormat.PreserveLines) != 0 || Options.PreserveSourceNewlines)
        {
            if ((format & ListFormat.PreferNewLine) != 0)
            {
                return 1;
            }

            if (firstChild is null)
            {
                return parentNode is null ||
                       (_currentSourceFile is not null && EmitUtilities.RangeIsOnSingleLine(parentNode.Loc, _currentSourceFile))
                    ? 0
                    : 1;
            }

            if (_nextListElementPos > 0 && firstChild.Pos() == _nextListElementPos)
            {
                return 0;
            }

            if (firstChild.Kind == Kind.JsxText)
            {
                return 0;
            }

            if (_currentSourceFile is not null &&
                parentNode is not null &&
                !EmitUtilities.PositionIsSynthesized(parentNode.Pos()) &&
                !EmitUtilities.NodeIsSynthesized(firstChild) &&
                firstChild.Parent is null)
            {
                if (Options.PreserveSourceNewlines)
                {
                    return GetEffectiveLines(includeComments =>
                        EmitUtilities.GetLinesBetweenPositionAndPrecedingNonWhitespaceCharacter(
                            firstChild.Pos(),
                            parentNode.Pos(),
                            _currentSourceFile,
                            includeComments));
                }

                return EmitUtilities.RangeStartPositionsAreOnSameLine(parentNode.Loc, firstChild.Loc, _currentSourceFile)
                    ? 0
                    : 1;
            }

            if (ShouldEmitOnNewLine(firstChild, format))
            {
                return 1;
            }
        }

        return (format & ListFormat.MultiLine) != 0 ? 1 : 0;
    }

    private int GetSeparatingLineTerminatorCount(Node? previousNode, Node? nextNode, ListFormat format)
    {
        if ((format & ListFormat.PreserveLines) != 0 || Options.PreserveSourceNewlines)
        {
            if (previousNode is null || nextNode is null)
            {
                return 0;
            }

            if (nextNode.Kind == Kind.JsxText)
            {
                return 0;
            }

            if (_currentSourceFile is not null &&
                !EmitUtilities.NodeIsSynthesized(previousNode) &&
                !EmitUtilities.NodeIsSynthesized(nextNode))
            {
                if (Options.PreserveSourceNewlines &&
                    EmitUtilities.SiblingNodePositionsAreComparable(_emitContext, previousNode, nextNode))
                {
                    return GetEffectiveLines(includeComments =>
                        EmitUtilities.GetLinesBetweenRangeEndAndRangeStart(
                            previousNode.Loc,
                            nextNode.Loc,
                            _currentSourceFile,
                            includeComments));
                }

                if (!Options.PreserveSourceNewlines && OriginalNodesHaveSameParent(previousNode, nextNode))
                {
                    return EmitUtilities.RangeEndIsOnSameLineAsRangeStart(previousNode.Loc, nextNode.Loc, _currentSourceFile)
                        ? 0
                        : 1;
                }

                return (format & ListFormat.PreferNewLine) != 0 ? 1 : 0;
            }

            if (ShouldEmitOnNewLine(previousNode!, format) || ShouldEmitOnNewLine(nextNode, format))
            {
                return 1;
            }
        }
        else if (ShouldEmitOnNewLine(nextNode!, ListFormat.None))
        {
            return 1;
        }

        return (format & ListFormat.MultiLine) != 0 ? 1 : 0;
    }

    private bool OriginalNodesHaveSameParent(Node nodeA, Node nodeB)
    {
        nodeA = _emitContext.MostOriginal(nodeA)!;
        if (nodeA.Parent is null)
        {
            return false;
        }

        nodeB = _emitContext.MostOriginal(nodeB)!;
        return ReferenceEquals(nodeA.Parent, nodeB.Parent);
    }

    private int GetClosingLineTerminatorCount(
        Node? parentNode,
        Node? lastChild,
        ListFormat format,
        TextRange childrenTextRange)
    {
        if ((format & ListFormat.PreserveLines) != 0 || Options.PreserveSourceNewlines)
        {
            if ((format & ListFormat.PreferNewLine) != 0)
            {
                return 1;
            }

            if (lastChild is null)
            {
                return parentNode is null ||
                       (_currentSourceFile is not null && EmitUtilities.RangeIsOnSingleLine(parentNode.Loc, _currentSourceFile))
                    ? 0
                    : 1;
            }

            if (_currentSourceFile is not null &&
                parentNode is not null &&
                !EmitUtilities.PositionIsSynthesized(parentNode.Pos()) &&
                !EmitUtilities.NodeIsSynthesized(lastChild) &&
                (lastChild.Parent is null || ReferenceEquals(lastChild.Parent, parentNode)))
            {
                if (Options.PreserveSourceNewlines)
                {
                    int end = EmitUtilities.GreatestEnd(lastChild.End(), childrenTextRange);
                    return GetEffectiveLines(includeComments =>
                        EmitUtilities.GetLinesBetweenPositionAndNextNonWhitespaceCharacter(
                            end,
                            parentNode.End(),
                            _currentSourceFile,
                            includeComments));
                }

                return EmitUtilities.RangeEndPositionsAreOnSameLine(parentNode.Loc, lastChild.Loc, _currentSourceFile)
                    ? 0
                    : 1;
            }

            if (ShouldEmitOnNewLine(lastChild, format))
            {
                return 1;
            }
        }

        return (format & ListFormat.MultiLine) != 0 && (format & ListFormat.NoTrailingNewLine) == 0
            ? 1
            : 0;
    }

    private bool ShouldEmitIndented(Node node) => (_emitContext.EmitFlags(node) & EmitFlags.Indented) != 0;

    private bool ShouldElideIndentation(Node node) => (_emitContext.EmitFlags(node) & EmitFlags.NoIndentation) != 0;

    private bool ShouldEmitOnSingleLine(Node node) => (_emitContext.EmitFlags(node) & EmitFlags.SingleLine) != 0;

    private bool ShouldEmitOnMultipleLines(Node node) => (_emitContext.EmitFlags(node) & EmitFlags.MultiLine) != 0;

    private bool ShouldEmitOnNewLine(Node node, ListFormat format)
    {
        if ((_emitContext.EmitFlags(node) & EmitFlags.StartOnNewLine) != 0)
        {
            return true;
        }

        return (format & ListFormat.PreferNewLine) != 0;
    }

    private bool ShouldEmitIndirectCall(Node node) => (_emitContext.EmitFlags(node) & EmitFlags.IndirectCall) != 0;

    private bool ShouldEmitLeadingComments(Node? node) => node is null || (_emitContext.EmitFlags(node) & EmitFlags.NoLeadingComments) == 0;

    private bool ShouldEmitTrailingComments(Node? node) => node is null || (_emitContext.EmitFlags(node) & EmitFlags.NoTrailingComments) == 0;

    private bool ShouldAllowTrailingComma(Node node, NodeList? list)
    {
        if (_currentSourceFile is null || _currentSourceFile.ScriptKind == ScriptKind.JSON)
        {
            return false;
        }

        switch (node.Kind)
        {
            case Kind.ObjectLiteralExpression:
                return true;
            case Kind.ArrayLiteralExpression:
            case Kind.ArrowFunction:
            case Kind.Constructor:
            case Kind.GetAccessor:
            case Kind.SetAccessor:
            case Kind.TypeAliasDeclaration:
            case Kind.JSTypeAliasDeclaration:
            case Kind.FunctionType:
            case Kind.ConstructorType:
            case Kind.CallSignature:
            case Kind.ConstructSignature:
            case Kind.TaggedTemplateExpression:
            case Kind.ObjectBindingPattern:
            case Kind.ArrayBindingPattern:
            case Kind.NamedImports:
            case Kind.NamedExports:
            case Kind.ImportAttributes:
                return true;
            case Kind.ClassExpression:
            case Kind.ClassDeclaration:
            case Kind.InterfaceDeclaration:
                return ReferenceEquals(list, NodeAccessors.TypeParameterList(node));
            case Kind.FunctionDeclaration:
            case Kind.FunctionExpression:
            case Kind.MethodDeclaration:
            case Kind.CallExpression:
            case Kind.NewExpression:
                return true;
            default:
                return false;
        }
    }

    private void EmitList(Action<Node> emit, Node parentNode, NodeList? children, ListFormat format)
    {
        if (ShouldEmitOnMultipleLines(parentNode))
        {
            format |= ListFormat.PreferNewLine | ListFormat.Indented;
        }

        EmitListRange(emit, parentNode, children, format, start: -1, count: -1);
    }

    private void EmitListRange(
        Action<Node> emit,
        Node parentNode,
        NodeList? children,
        ListFormat format,
        int start,
        int count)
    {
        bool isNil = children is null;
        int length = children?.Nodes?.Length ?? 0;
        if (start < 0)
        {
            start = 0;
        }

        if (count < 0)
        {
            count = length - start;
        }

        if (isNil && (format & ListFormat.OptionalIfNil) != 0)
        {
            return;
        }

        bool isEmpty = isNil || start >= length || count <= 0;
        if (isEmpty && (format & ListFormat.OptionalIfEmpty) != 0)
        {
            Handlers.OnBeforeEmitNodeList?.Invoke(children);
            Handlers.OnAfterEmitNodeList?.Invoke(children);
            return;
        }

        if ((format & ListFormat.BracketsMask) != 0)
        {
            WritePunctuation(GetOpeningBracket(format));
            if (isEmpty && !isNil)
            {
                EmitTrailingComments(children!.Pos(), commentSeparatorBefore: true);
            }
        }

        Handlers.OnBeforeEmitNodeList?.Invoke(children);
        if (isEmpty)
        {
            if ((format & ListFormat.MultiLine) != 0 &&
                !(Options.PreserveSourceNewlines &&
                  (_currentSourceFile is null || EmitUtilities.RangeIsOnSingleLine(parentNode.Loc, _currentSourceFile))))
            {
                WriteLine();
            }
            else if ((format & ListFormat.SpaceBetweenBraces) != 0 && (format & ListFormat.NoSpaceIfEmpty) == 0)
            {
                WriteSpace();
            }
        }
        else
        {
            int end = Math.Min(start + count, length);
            Node[] childSlice = new Node[end - start];
            Array.Copy(children!.Nodes!, start, childSlice, 0, childSlice.Length);
            EmitListItems(
                emit,
                parentNode,
                childSlice,
                format,
                HasTrailingComma(parentNode, children),
                children.Loc);
        }

        Handlers.OnAfterEmitNodeList?.Invoke(children);
        if ((format & ListFormat.BracketsMask) != 0)
        {
            if (isEmpty && !isNil)
            {
                EmitLeadingComments(children!.End(), elided: false);
            }

            WritePunctuation(GetClosingBracket(format));
        }
    }

    private bool HasTrailingComma(Node parentNode, NodeList children)
    {
        if (!children.HasTrailingComma())
        {
            return false;
        }

        Node originalParent = _emitContext.MostOriginal(parentNode)!;
        if (ReferenceEquals(originalParent, parentNode))
        {
            return true;
        }

        if (originalParent.Kind != parentNode.Kind)
        {
            return false;
        }

        NodeList? originalList = children;
        switch (originalParent.Kind)
        {
            case Kind.ObjectLiteralExpression:
                originalList = NodeAccessors.PropertyList(originalParent);
                break;
            case Kind.ArrayLiteralExpression:
                originalList = NodeAccessors.ElementList(originalParent);
                break;
            case Kind.CallExpression:
            case Kind.NewExpression:
                if (ReferenceEquals(children, NodeAccessors.TypeArgumentList(parentNode)))
                {
                    originalList = NodeAccessors.TypeArgumentList(originalParent);
                }
                else if (ReferenceEquals(children, NodeAccessors.ArgumentList(parentNode)))
                {
                    originalList = NodeAccessors.ArgumentList(originalParent);
                }

                break;
            case Kind.Constructor:
            case Kind.MethodDeclaration:
            case Kind.GetAccessor:
            case Kind.SetAccessor:
            case Kind.FunctionDeclaration:
            case Kind.FunctionExpression:
            case Kind.ArrowFunction:
            case Kind.FunctionType:
            case Kind.ConstructorType:
            case Kind.CallSignature:
            case Kind.ConstructSignature:
                if (ReferenceEquals(children, NodeAccessors.TypeParameterList(parentNode)))
                {
                    originalList = NodeAccessors.TypeParameterList(originalParent);
                }
                else if (ReferenceEquals(children, NodeAccessors.ParameterList(parentNode)))
                {
                    originalList = NodeAccessors.ParameterList(originalParent);
                }

                break;
            case Kind.ClassDeclaration:
            case Kind.ClassExpression:
            case Kind.InterfaceDeclaration:
            case Kind.TypeAliasDeclaration:
            case Kind.JSTypeAliasDeclaration:
                if (ReferenceEquals(children, NodeAccessors.TypeParameterList(parentNode)))
                {
                    originalList = NodeAccessors.TypeParameterList(originalParent);
                }

                break;
            case Kind.ObjectBindingPattern:
            case Kind.ArrayBindingPattern:
            case Kind.NamedImports:
            case Kind.NamedExports:
                originalList = NodeAccessors.ElementList(originalParent);
                break;
            case Kind.ImportAttributes:
                originalList = NodeAccessors.ElementList(originalParent);
                break;
        }

        return originalList?.HasTrailingComma() ?? false;
    }

    private void WriteDelimiter(ListFormat format)
    {
        switch (format & ListFormat.DelimitersMask)
        {
            case ListFormat.None:
                break;
            case ListFormat.CommaDelimited:
                WritePunctuation(",");
                break;
            case ListFormat.BarDelimited:
                WriteSpace();
                WritePunctuation("|");
                break;
            case ListFormat.AsteriskDelimited:
                WriteSpace();
                WritePunctuation("*");
                WriteSpace();
                break;
            case ListFormat.AmpersandDelimited:
                WriteSpace();
                WritePunctuation("&");
                break;
        }
    }

    private void EmitListItems(
        Action<Node> emit,
        Node parentNode,
        Node[] children,
        ListFormat format,
        bool hasTrailingComma,
        TextRange childrenTextRange)
    {
        bool mayEmitInterveningComments = (format & ListFormat.NoInterveningComments) == 0;
        bool shouldEmitInterveningComments = mayEmitInterveningComments;

        int leadingLineTerminatorCount = 0;
        if (children.Length > 0)
        {
            leadingLineTerminatorCount = GetLeadingLineTerminatorCount(parentNode, children[0], format);
        }

        if (leadingLineTerminatorCount > 0)
        {
            WriteLineRepeat(leadingLineTerminatorCount);
            shouldEmitInterveningComments = false;
        }
        else if ((format & ListFormat.SpaceBetweenBraces) != 0)
        {
            WriteSpace();
        }

        if ((format & ListFormat.Indented) != 0)
        {
            IncreaseIndent();
        }

        int parentEnd = EmitUtilities.GreatestEnd(-1, parentNode);
        Node? previousSibling = null;
        bool shouldDecreaseIndentAfterEmit = false;
        foreach (Node child in children)
        {
            if ((format & ListFormat.AsteriskDelimited) != 0)
            {
                WriteLine();
                WriteDelimiter(format);
            }
            else if (previousSibling is not null)
            {
                if ((format & ListFormat.DelimitersMask) != 0 && previousSibling.End() != parentEnd)
                {
                    if (!_commentsDisabled && ShouldEmitTrailingComments(previousSibling))
                    {
                        EmitLeadingComments(previousSibling.End(), elided: false);
                    }
                }

                WriteDelimiter(format);
                int separatingLineTerminatorCount = GetSeparatingLineTerminatorCount(previousSibling, child, format);
                if (separatingLineTerminatorCount > 0)
                {
                    if ((format & (ListFormat.LinesMask | ListFormat.Indented)) == ListFormat.SingleLine)
                    {
                        IncreaseIndent();
                        shouldDecreaseIndentAfterEmit = true;
                    }

                    if (shouldEmitInterveningComments &&
                        (format & ListFormat.DelimitersMask) != 0 &&
                        !EmitUtilities.PositionIsSynthesized(child.Pos()) &&
                        ShouldEmitLeadingComments(child))
                    {
                        TextRange commentRange = _emitContext.CommentRange(child);
                        EmitTrailingCommentsOfPosition(
                            commentRange.Pos,
                            (format & ListFormat.SpaceBetweenSiblings) != 0,
                            forceNoNewline: true);
                    }

                    WriteLineRepeat(separatingLineTerminatorCount);
                    shouldEmitInterveningComments = false;
                }
                else if ((format & ListFormat.SpaceBetweenSiblings) != 0)
                {
                    WriteSpace();
                }
            }

            if (shouldEmitInterveningComments && ShouldEmitLeadingComments(child))
            {
                TextRange commentRange = _emitContext.CommentRange(child);
                EmitTrailingCommentsOfPosition(
                    commentRange.Pos,
                    prefixSpace: false,
                    forceNoNewline: false);
            }
            else
            {
                shouldEmitInterveningComments = mayEmitInterveningComments;
            }

            _nextListElementPos = child.Pos();
            emit(child);
            if (shouldDecreaseIndentAfterEmit)
            {
                DecreaseIndent();
                shouldDecreaseIndentAfterEmit = false;
            }

            previousSibling = child;
        }

        bool skipTrailingComments = _commentsDisabled || !ShouldEmitTrailingComments(previousSibling);
        bool emitTrailingComma = (hasTrailingComma || (previousSibling is not null && EmitUtilities.IsArrayHole(previousSibling))) &&
                                 (format & ListFormat.AllowTrailingComma) != 0 &&
                                 (format & ListFormat.CommaDelimited) != 0;
        if (emitTrailingComma)
        {
            if (previousSibling is not null && !skipTrailingComments)
            {
                EmitToken(Kind.CommaToken, previousSibling.End(), WriteKind.Punctuation, previousSibling);
            }
            else
            {
                WritePunctuation(",");
            }
        }

        if (previousSibling is not null &&
            parentEnd != previousSibling.End() &&
            (format & ListFormat.DelimitersMask) != 0 &&
            !skipTrailingComments)
        {
            int commentsPos = emitTrailingComma && childrenTextRange.End > 0
                ? childrenTextRange.End
                : previousSibling.End();
            EmitLeadingComments(commentsPos, elided: false);
        }

        if ((format & ListFormat.Indented) != 0)
        {
            DecreaseIndent();
        }

        Node? lastChild = children.Length > 0 ? children[^1] : null;
        int closingLineTerminatorCount = GetClosingLineTerminatorCount(
            parentNode,
            lastChild,
            format,
            childrenTextRange);
        if (closingLineTerminatorCount > 0)
        {
            WriteLineRepeat(closingLineTerminatorCount);
        }
        else if ((format & (ListFormat.SpaceAfterList | ListFormat.SpaceBetweenBraces)) != 0)
        {
            WriteSpace();
        }
    }

    private static string GetOpeningBracket(ListFormat format)
    {
        return (format & ListFormat.BracketsMask) switch
        {
            ListFormat.Braces => "{",
            ListFormat.Parenthesis => "(",
            ListFormat.AngleBrackets => "<",
            ListFormat.SquareBrackets => "[",
            _ => throw new InvalidOperationException("Unexpected bracket: " + (format & ListFormat.BracketsMask)),
        };
    }

    private static string GetClosingBracket(ListFormat format)
    {
        return (format & ListFormat.BracketsMask) switch
        {
            ListFormat.Braces => "}",
            ListFormat.Parenthesis => ")",
            ListFormat.AngleBrackets => ">",
            ListFormat.SquareBrackets => "]",
            _ => throw new InvalidOperationException("Unexpected bracket: " + (format & ListFormat.BracketsMask)),
        };
    }
}
