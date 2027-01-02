// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/astnav/tokens.go, tsc/internal/scanner/scanner.go,
// tsc/internal/ast/utilities.go, tsc/internal/ls/utilities.go,
// tsc/internal/ls/format.go, and tsc/internal/ls/completions.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated the AST-navigation, comment-enclosing,
// and line-end helpers required by folding.go, preserving UTF-8 byte offsets.

using TypeScriptCS.Ast;
using TypeScriptCS.Binder;
using TypeScriptCS.Core;
using TypeScriptCS.Scanner;
using AstTools = TypeScriptCS.Ast.Ast;
using BinderTools = TypeScriptCS.Binder.Binder;
using ScannerClass = TypeScriptCS.Scanner.Scanner;

namespace TypeScriptCS.Lsp.Folding;

/// <summary>Provides the focused syntax-navigation helpers consumed by folding ranges.</summary>
internal static class FoldingAstUtilities
{
    /// <summary>Returns JSDoc nodes associated with a node, resolving lazy JSDoc through the file cache.</summary>
    internal static Node[] GetJSDocNodes(SourceFile file, Node node)
    {
        if ((node.Flags & NodeFlags.HasJSDoc) == 0)
        {
            return [];
        }

        return file.ResolveJSDoc(node) ?? [];
    }

    /// <summary>Returns the first non-trivia UTF-8 byte offset of a node, mirroring scanner.GetTokenPosOfNode.</summary>
    internal static int GetStartOfNode(Node node, SourceFile file, bool includeJSDoc)
    {
        if (BinderTools.NodeIsMissing(node))
        {
            return node.Pos();
        }

        if (AstTools.IsJSDocKind(node.Kind) || node.Kind == Kind.JsxText)
        {
            return ScannerClass.SkipTriviaEx(
                file.Text,
                node.Pos(),
                new SkipTriviaOptions { StopAtComments = true });
        }

        if (includeJSDoc)
        {
            Node[] jsdocs = GetJSDocNodes(file, node);
            if (jsdocs.Length > 0)
            {
                return GetStartOfNode(jsdocs[0], file, includeJSDoc: false);
            }
        }

        return ScannerClass.SkipTriviaEx(
            file.Text,
            node.Pos(),
            new SkipTriviaOptions { InJSDoc = (node.Flags & NodeFlags.JSDoc) != 0 });
    }

    /// <summary>Returns the token position of a node, matching the shared ls helper.</summary>
    internal static int GetTokenPosOfNode(Node node, SourceFile file, bool includeJSDoc)
    {
        return GetStartOfNode(node, file, includeJSDoc);
    }

    /// <summary>Returns the zero-based ECMAScript line containing a UTF-8 byte position.</summary>
    internal static int GetECMALineOfPosition(SourceFile file, int position)
    {
        ECMALineStarts lineStarts = file.ECMALineMap();
        int low = 0;
        int high = lineStarts.Length - 1;
        while (low <= high)
        {
            int middle = low + ((high - low) >> 1);
            int value = lineStarts[middle].Value;
            if (value < position)
            {
                low = middle + 1;
            }
            else if (value > position)
            {
                high = middle - 1;
            }
            else
            {
                return middle;
            }
        }

        return low - 1;
    }

    /// <summary>Returns the exclusive end byte offset of the ECMAScript line containing a position.</summary>
    internal static int GetLineEndOfPosition(SourceFile file, int position)
    {
        int line = GetECMALineOfPosition(file, position);
        ECMALineStarts lineStarts = file.ECMALineMap();
        int lastCharPos = line + 1 >= lineStarts.Length
            ? file.End()
            : lineStarts[line + 1].Value - 1;
        SourceTextBytes fullBytes = SourceTextBytes.FromString(file.Text);
        if (lastCharPos > 0 &&
            lastCharPos < fullBytes.Length &&
            fullBytes[lastCharPos] == (byte)'\n' &&
            fullBytes[lastCharPos - 1] == (byte)'\r')
        {
            return lastCharPos - 1;
        }

        return lastCharPos;
    }

    /// <summary>Creates a scanner positioned at the first token at or after a UTF-8 byte offset.</summary>
    internal static ScannerClass GetScannerForSourceFile(SourceFile sourceFile, int position)
    {
        ScannerClass scanner = ScannerClass.NewScanner();
        scanner.SetText(sourceFile.Text);
        scanner.SetLanguageVariant(sourceFile.LanguageVariant);
        scanner.ResetPos(position);
        scanner.Scan();
        return scanner;
    }

    /// <summary>Returns the scanner token for navigation, rescanning JSX text where required.</summary>
    internal static Kind ScanNavigationToken(ScannerClass scanner, Node containingNode)
    {
        Kind token = scanner.Token();
        if (token == Kind.LessThanLessThanToken && IsJsxChild(containingNode))
        {
            return scanner.ReScanJsxToken(allowMultilineJsxText: true);
        }

        return token;
    }

    /// <summary>Returns whether a node is a JSX child node.</summary>
    internal static bool IsJsxChild(Node node)
    {
        return node.Kind is Kind.JsxElement
            or Kind.JsxExpression
            or Kind.JsxSelfClosingElement
            or Kind.JsxText
            or Kind.JsxFragment;
    }

    /// <summary>Returns whether a node is a non-whitespace token.</summary>
    internal static bool IsNonWhitespaceToken(Node node)
    {
        return AstTools.IsTokenKind(node.Kind) && !IsWhitespaceOnlyJsxText(node);
    }

    /// <summary>Returns whether a node is whitespace-only JSX text.</summary>
    internal static bool IsWhitespaceOnlyJsxText(Node node)
    {
        return node.Kind == Kind.JsxText && ((JsxText)node).ContainsOnlyTriviaWhiteSpaces;
    }

    /// <summary>Returns whether getTokenAtPosition should stop descending into a JSDoc child.</summary>
    private static bool ShouldSkipChild(Node node)
    {
        return node.Kind is Kind.JSDoc
            or Kind.JSDocText
            or Kind.JSDocTypeLiteral
            or Kind.JSDocSignature
            or Kind.JSDocLink
            or Kind.JSDocLinkCode
            or Kind.JSDocLinkPlain;
    }

    /// <summary>Returns whether a node is a valid preceding token, ignoring whitespace-only JSX text.</summary>
    private static bool IsValidPrecedingNode(Node node, SourceFile sourceFile)
    {
        if (node.Kind == Kind.EndOfFile)
        {
            return GetJSDocNodes(sourceFile, node).Length > 0;
        }

        int start = GetStartOfNode(node, sourceFile, includeJSDoc: false);
        int width = node.End() - start;
        return !(IsWhitespaceOnlyJsxText(node) || width == 0);
    }

    /// <summary>Visits JSDoc nodes and syntactic children in source order.</summary>
    private static bool VisitChildrenAndJSDoc(Node node, SourceFile sourceFile, Func<Node, bool> visitor)
    {
        foreach (Node jsdoc in GetJSDocNodes(sourceFile, node))
        {
            if (visitor(jsdoc))
            {
                return true;
            }
        }

        return node.ForEachChild(child => visitor(child));
    }

    /// <summary>Finds the first child node or intervening token of a specified kind.</summary>
    internal static Node? FindChildOfKind(Node containingNode, Kind kind, SourceFile sourceFile)
    {
        int lastNodePos = containingNode.Pos();
        ScannerClass scanner = GetScannerForSourceFile(sourceFile, lastNodePos);
        Node? foundChild = null;

        bool VisitNode(Node node)
        {
            if ((node.Flags & NodeFlags.Reparsed) != 0)
            {
                return false;
            }

            int startPos = lastNodePos;
            while (startPos < node.Pos())
            {
                Kind tokenKind = scanner.Token();
                int tokenEnd = scanner.TokenEnd();
                if (tokenKind == kind)
                {
                    int tokenFullStart = scanner.TokenFullStart();
                    TokenFlags flags = scanner.TokenFlags();
                    foundChild = sourceFile.GetOrCreateToken(
                        tokenKind,
                        tokenFullStart,
                        tokenEnd,
                        containingNode,
                        flags);
                    return true;
                }

                startPos = tokenEnd;
                scanner.Scan();
            }

            if (node.Kind == kind)
            {
                foundChild = node;
                return true;
            }

            lastNodePos = node.End();
            scanner.ResetPos(lastNodePos);
            return false;
        }

        VisitChildrenAndJSDoc(containingNode, sourceFile, VisitNode);
        if (foundChild is not null)
        {
            return foundChild;
        }

        int trailingStartPos = lastNodePos;
        while (trailingStartPos < containingNode.End())
        {
            Kind tokenKind = scanner.Token();
            int tokenEnd = scanner.TokenEnd();
            if (tokenKind == kind)
            {
                int tokenFullStart = scanner.TokenFullStart();
                TokenFlags flags = scanner.TokenFlags();
                return sourceFile.GetOrCreateToken(
                    tokenKind,
                    tokenFullStart,
                    tokenEnd,
                    containingNode,
                    flags);
            }

            trailingStartPos = tokenEnd;
            scanner.Scan();
        }

        return null;
    }

    /// <summary>Returns the token at a UTF-8 byte position, allowing positions in leading trivia.</summary>
    internal static Node GetTokenAtPosition(SourceFile sourceFile, int position)
    {
        Node? next = null;
        Node current = sourceFile.AsNode();
        int left = 0;
        Node? nodeAfterLeft = null;

        int TestNode(Node node)
        {
            if (node.End() < position ||
                node.End() == position &&
                node.Kind != Kind.EndOfFile &&
                (!AstTools.IsJSDocKind(node.Kind) || node.End() != sourceFile.EndOfFileToken!.End()))
            {
                return -1;
            }

            int nodePos = node.Pos();
            if (nodePos > position)
            {
                return 1;
            }

            return 0;
        }

        bool VisitNode(Node node)
        {
            if ((node.Flags & NodeFlags.Reparsed) != 0)
            {
                return false;
            }

            nodeAfterLeft ??= node;
            if (next is null)
            {
                int result = TestNode(node);
                switch (result)
                {
                    case -1:
                        if (!AstTools.IsJSDocKind(node.Kind))
                        {
                            left = node.End();
                        }

                        nodeAfterLeft = null;
                        break;
                    case 0:
                        next = node;
                        break;
                }
            }

            return false;
        }

        while (true)
        {
            VisitChildrenAndJSDoc(current, sourceFile, VisitNode);

            if (next is null)
            {
                if (AstTools.IsTokenKind(current.Kind) || ShouldSkipChild(current))
                {
                    return current;
                }

                ScannerClass scanner = GetScannerForSourceFile(sourceFile, left);
                int end = current.End();
                if (nodeAfterLeft is not null)
                {
                    end = nodeAfterLeft.Pos();
                }

                while (left < end)
                {
                    Kind token = ScanNavigationToken(scanner, current);
                    int tokenFullStart = scanner.TokenFullStart();
                    int tokenEnd = scanner.TokenEnd();
                    TokenFlags flags = scanner.TokenFlags();
                    if (tokenEnd > end)
                    {
                        break;
                    }

                    if (tokenFullStart <= position && position < tokenEnd)
                    {
                        if (token == Kind.Identifier || !AstTools.IsTokenKind(token))
                        {
                            if (AstTools.IsJSDocKind(current.Kind))
                            {
                                return current;
                            }

                            throw new InvalidOperationException(
                                $"Unexpected {token} in trivia of {current.Kind}.");
                        }

                        return sourceFile.GetOrCreateToken(token, tokenFullStart, tokenEnd, current, flags);
                    }

                    left = tokenEnd;
                    scanner.Scan();
                }

                return current;
            }

            current = next;
            left = current.Pos();
            nodeAfterLeft = null;
            next = null;
        }
    }

    /// <summary>Finds the rightmost valid token in a range, matching astnav.FindPrecedingTokenEx support.</summary>
    private static Node? FindRightmostValidToken(
        int endPos,
        SourceFile sourceFile,
        Node containingNode,
        int position,
        bool excludeJSDoc)
    {
        if (position == -1)
        {
            position = containingNode.End();
        }

        Node? Find(Node? node, int currentEndPos)
        {
            if (node is null)
            {
                return null;
            }

            if (IsNonWhitespaceToken(node))
            {
                return node;
            }

            Node? rightmostValidNode = null;
            var rightmostVisitedNodes = new List<Node>(1);
            bool hasChildren = false;

            bool ShouldVisitNode(Node candidate)
            {
                return !((candidate.Flags & NodeFlags.Reparsed) != 0 ||
                    candidate.End() > currentEndPos ||
                    GetStartOfNode(candidate, sourceFile, !excludeJSDoc) >= position);
            }

            bool VisitNode(Node candidate)
            {
                if ((candidate.Flags & NodeFlags.Reparsed) != 0)
                {
                    return false;
                }

                hasChildren = true;
                if (!ShouldVisitNode(candidate))
                {
                    return false;
                }

                rightmostVisitedNodes.Add(candidate);
                if (IsValidPrecedingNode(candidate, sourceFile))
                {
                    rightmostValidNode = candidate;
                    rightmostVisitedNodes.Clear();
                }

                return false;
            }

            VisitChildrenAndJSDoc(node, sourceFile, VisitNode);

            if (!ShouldSkipChild(node))
            {
                int startPos = rightmostValidNode is not null
                    ? rightmostValidNode.End()
                    : node.Pos();
                ScannerClass scanner = GetScannerForSourceFile(sourceFile, startPos);
                var tokens = new List<Node>();
                foreach (Node visitedNode in rightmostVisitedNodes)
                {
                    int limit = Math.Min(visitedNode.Pos(), position);
                    while (startPos < limit)
                    {
                        Kind token = ScanNavigationToken(scanner, node);
                        int tokenStart = scanner.TokenStart();
                        if (tokenStart >= limit)
                        {
                            break;
                        }

                        int tokenFullStart = scanner.TokenFullStart();
                        int tokenEnd = scanner.TokenEnd();
                        startPos = tokenEnd;
                        TokenFlags flags = scanner.TokenFlags();
                        tokens.Add(sourceFile.GetOrCreateToken(token, tokenFullStart, tokenEnd, node, flags));
                        scanner.Scan();
                    }

                    startPos = visitedNode.End();
                    scanner.ResetPos(startPos);
                    scanner.Scan();
                }

                int finalLimit = Math.Min(currentEndPos, position);
                while (startPos < finalLimit)
                {
                    Kind token = ScanNavigationToken(scanner, node);
                    int tokenStart = scanner.TokenStart();
                    if (tokenStart >= finalLimit)
                    {
                        break;
                    }

                    int tokenFullStart = scanner.TokenFullStart();
                    int tokenEnd = scanner.TokenEnd();
                    startPos = tokenEnd;
                    TokenFlags flags = scanner.TokenFlags();
                    tokens.Add(sourceFile.GetOrCreateToken(token, tokenFullStart, tokenEnd, node, flags));
                    scanner.Scan();
                }

                for (int i = tokens.Count - 1; i >= 0; i--)
                {
                    if (!IsWhitespaceOnlyJsxText(tokens[i]))
                    {
                        return tokens[i];
                    }
                }
            }

            if (!hasChildren)
            {
                return !ReferenceEquals(node, containingNode) ? node : null;
            }

            if (rightmostValidNode is not null)
            {
                currentEndPos = rightmostValidNode.End();
            }

            return Find(rightmostValidNode, currentEndPos);
        }

        return Find(containingNode, endPos);
    }

    /// <summary>Finds the rightmost token before a UTF-8 byte position.</summary>
    internal static Node? FindPrecedingToken(SourceFile sourceFile, int position)
    {
        return FindPrecedingTokenEx(sourceFile, position, startNode: null, excludeJSDoc: false);
    }

    /// <summary>Finds the preceding token, optionally restricting traversal and excluding JSDoc.</summary>
    internal static Node? FindPrecedingTokenEx(
        SourceFile sourceFile,
        int position,
        Node? startNode,
        bool excludeJSDoc)
    {
        Node? Find(Node node)
        {
            if (IsNonWhitespaceToken(node) && node.Kind != Kind.EndOfFile)
            {
                return node;
            }

            Node? foundChild = null;
            Node? prevChild = null;

            bool VisitNode(Node child)
            {
                if ((child.Flags & NodeFlags.Reparsed) != 0)
                {
                    return false;
                }

                if (foundChild is not null)
                {
                    return false;
                }

                if (position < child.End() && (prevChild is null || prevChild.End() <= position))
                {
                    foundChild = child;
                }
                else
                {
                    prevChild = child;
                }

                return false;
            }

            VisitChildrenAndJSDoc(node, sourceFile, VisitNode);

            if (foundChild is not null)
            {
                int start = GetStartOfNode(foundChild, sourceFile, includeJSDoc: !excludeJSDoc);
                bool lookInPreviousChild = start >= position || !IsValidPrecedingNode(foundChild, sourceFile);
                if (lookInPreviousChild)
                {
                    if (position >= foundChild.Pos())
                    {
                        Node? jsDoc = null;
                        Node[] nodeJSDoc = GetJSDocNodes(sourceFile, node);
                        for (int i = nodeJSDoc.Length - 1; i >= 0; i--)
                        {
                            if (nodeJSDoc[i].Pos() >= foundChild.Pos())
                            {
                                jsDoc = nodeJSDoc[i];
                                break;
                            }
                        }

                        if (jsDoc is not null)
                        {
                            if (!excludeJSDoc && position < jsDoc.End())
                            {
                                return Find(jsDoc);
                            }

                            return FindRightmostValidToken(jsDoc.End(), sourceFile, node, position, excludeJSDoc);
                        }

                        return FindRightmostValidToken(foundChild.Pos(), sourceFile, node, -1, excludeJSDoc);
                    }

                    return FindRightmostValidToken(foundChild.Pos(), sourceFile, node, position, excludeJSDoc);
                }

                return Find(foundChild);
            }

            if (position >= node.End())
            {
                return FindRightmostValidToken(node.End(), sourceFile, node, -1, excludeJSDoc);
            }

            return FindRightmostValidToken(node.End(), sourceFile, node, position, excludeJSDoc);
        }

        Node? result = Find(startNode ?? sourceFile.AsNode());
        if (result is not null && IsWhitespaceOnlyJsxText(result))
        {
            throw new InvalidOperationException("Expected a non-whitespace preceding token.");
        }

        return result;
    }

    /// <summary>Returns leading comment ranges attached to a node, excluding JSX text.</summary>
    private static IEnumerable<CommentRange> GetLeadingCommentRangesOfNode(Node node, SourceFile file)
    {
        if (node.Kind == Kind.JsxText)
        {
            return [];
        }

        return ScannerClass.GetLeadingCommentRanges(new NodeFactory(), file.Text, node.Pos());
    }

    /// <summary>Returns the comment range enclosing a position, matching getRangeOfEnclosingComment.</summary>
    private static CommentRange? GetRangeOfEnclosingComment(
        SourceFile file,
        int position,
        Node? precedingToken,
        Node tokenAtPosition)
    {
        Node? ancestor = tokenAtPosition;
        Node? jsdoc = null;
        while (ancestor is not null)
        {
            if (AstTools.IsJSDoc(ancestor))
            {
                jsdoc = ancestor;
                break;
            }

            ancestor = ancestor.Parent;
        }

        if (jsdoc is not null)
        {
            tokenAtPosition = jsdoc.Parent
                ?? throw new InvalidOperationException("JSDoc node has no parent token.");
        }

        int tokenStart = GetStartOfNode(tokenAtPosition, file, includeJSDoc: false);
        if (tokenStart <= position && position < tokenAtPosition.End())
        {
            return null;
        }

        if (precedingToken is not null)
        {
            foreach (CommentRange commentRange in ScannerClass.GetTrailingCommentRanges(
                         new NodeFactory(),
                         file.Text,
                         precedingToken.End()))
            {
                if (IsPositionInComment(commentRange, position, file))
                {
                    return commentRange;
                }
            }
        }

        foreach (CommentRange commentRange in GetLeadingCommentRangesOfNode(tokenAtPosition, file))
        {
            if (IsPositionInComment(commentRange, position, file))
            {
                return commentRange;
            }
        }

        return null;
    }

    private static bool IsPositionInComment(CommentRange commentRange, int position, SourceFile file)
    {
        int textLength = SourceTextBytes.FromString(file.Text).Length;
        return commentRange.TextRange.ContainsExclusive(position) ||
            position == commentRange.End &&
            (commentRange.Kind == Kind.SingleLineCommentTrivia || position == textLength);
    }

    /// <summary>Returns the enclosing comment range for a position, or null when outside comments.</summary>
    internal static CommentRange? IsInComment(SourceFile file, int position, Node tokenAtPosition)
    {
        return GetRangeOfEnclosingComment(file, position, FindPrecedingToken(file, position), tokenAtPosition);
    }

    /// <summary>Returns the source text of a node without leading trivia.</summary>
    internal static string GetTextOfNode(Node node)
    {
        SourceFile file = AstTools.GetSourceFileOfNode(node)
            ?? throw new InvalidOperationException("Node has no source file.");
        return BinderTools.GetSourceTextOfNodeFromSourceFile(file, node, includeTrivia: false);
    }
}
