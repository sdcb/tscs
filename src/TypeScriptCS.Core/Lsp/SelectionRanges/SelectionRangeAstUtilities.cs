// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/astnav/tokens.go (GetTouchingPropertyName and getTokenAtPosition)
// and tsc/internal/ls/selectionranges.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: focused token-navigation helpers for C# selection ranges.

using TypeScriptCS.Ast;
using TypeScriptCS.Scanner;
using AstTools = TypeScriptCS.Ast.Ast;
using ScannerClass = TypeScriptCS.Scanner.Scanner;

namespace TypeScriptCS.Lsp.SelectionRanges;

/// <summary>Provides token and syntax-child helpers used by selection-range expansion.</summary>
internal static class SelectionRangeAstUtilities
{
    /// <summary>Returns the touching property-name literal, keyword, or private identifier at a position.</summary>
    internal static Node GetTouchingPropertyName(SourceFile sourceFile, int position)
    {
        return GetTokenAtPosition(
            sourceFile,
            position,
            allowPositionInLeadingTrivia: false,
            node => AstTools.IsPropertyNameLiteral(node)
                || AstTools.IsKeywordKind(node.Kind)
                || AstTools.IsPrivateIdentifier(node))!;
    }

    /// <summary>Returns non-JSDoc syntax children, materializing intervening tokens from the scanner.</summary>
    internal static List<Node> GetChildrenFromNonJSDocNode(Node node, SourceFile sourceFile)
    {
        var childNodes = new List<Node>();
        node.ForEachChild(child =>
        {
            childNodes.Add(child);
            return false;
        });

        if (childNodes.Count == 0)
        {
            return [];
        }

        var children = new List<Node>();
        int pos = node.Pos();
        foreach (Node child in childNodes)
        {
            ScannerClass scanner = Folding.FoldingAstUtilities.GetScannerForSourceFile(sourceFile, pos);
            while (pos < child.Pos())
            {
                Kind token = scanner.Token();
                int tokenFullStart = scanner.TokenFullStart();
                int tokenEnd = scanner.TokenEnd();
                children.Add(sourceFile.GetOrCreateToken(
                    token,
                    tokenFullStart,
                    tokenEnd,
                    node,
                    scanner.TokenFlags()));
                pos = tokenEnd;
                scanner.Scan();
            }

            children.Add(child);
            pos = child.End();
        }

        ScannerClass trailingScanner = Folding.FoldingAstUtilities.GetScannerForSourceFile(sourceFile, pos);
        while (pos < node.End())
        {
            Kind token = trailingScanner.Token();
            int tokenFullStart = trailingScanner.TokenFullStart();
            int tokenEnd = trailingScanner.TokenEnd();
            children.Add(sourceFile.GetOrCreateToken(
                token,
                tokenFullStart,
                tokenEnd,
                node,
                trailingScanner.TokenFlags()));
            pos = tokenEnd;
            trailingScanner.Scan();
        }

        return children;
    }

    private static Node? GetTokenAtPosition(
        SourceFile sourceFile,
        int position,
        bool allowPositionInLeadingTrivia,
        Func<Node, bool>? includePrecedingTokenAtEndPosition)
    {
        Node? next = null;
        Node? prevSubtree = null;
        Node current = sourceFile.AsNode();
        int left = 0;
        Node? nodeAfterLeft = null;

        Node? GetIncludedPrecedingToken(Node subtree)
        {
            Node? child = Folding.FoldingAstUtilities.FindPrecedingTokenEx(
                sourceFile,
                position,
                subtree,
                excludeJSDoc: false);
            if (child is not null
                && child.End() == position
                && includePrecedingTokenAtEndPosition!(child))
            {
                return child;
            }

            return null;
        }

        int TestNode(Node node)
        {
            if (node.Kind != Kind.EndOfFile
                && node.End() == position
                && includePrecedingTokenAtEndPosition is not null
                && (node.Flags & NodeFlags.Reparsed) == 0)
            {
                if (prevSubtree is not null && GetIncludedPrecedingToken(prevSubtree) is not null)
                {
                    return 0;
                }

                prevSubtree = node;
            }

            if (node.End() < position
                || (node.End() == position
                    && node.Kind != Kind.EndOfFile
                    && (!AstTools.IsJSDocKind(node.Kind)
                        || node.End() != sourceFile.EndOfFileToken!.End())))
            {
                return -1;
            }

            int nodePos = allowPositionInLeadingTrivia
                ? node.Pos()
                : Folding.FoldingAstUtilities.GetTokenPosOfNode(node, sourceFile, includeJSDoc: true);
            return nodePos > position ? 1 : 0;
        }

        Node? VisitNode(Node? node)
        {
            if (node is null || (node.Flags & NodeFlags.Reparsed) != 0)
            {
                return node;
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

            return node;
        }

        NodeList? VisitNodeList(NodeList? nodeList)
        {
            if (nodeList?.Nodes is not { Length: > 0 })
            {
                return nodeList;
            }

            Node[] nodes = nodeList.Nodes;
            if (nodeAfterLeft is null)
            {
                foreach (Node node in nodes)
                {
                    if ((node.Flags & NodeFlags.Reparsed) == 0)
                    {
                        nodeAfterLeft = node;
                        break;
                    }
                }
            }

            if (next is null)
            {
                if (nodeList.End() == position && includePrecedingTokenAtEndPosition is not null)
                {
                    left = nodeList.End();
                    nodeAfterLeft = null;
                    for (int index = nodes.Length - 1; index >= 0; index--)
                    {
                        if ((nodes[index].Flags & NodeFlags.Reparsed) == 0)
                        {
                            prevSubtree = nodes[index];
                            break;
                        }
                    }
                }
                else if (nodeList.End() <= position)
                {
                    left = nodeList.End();
                    nodeAfterLeft = null;
                }
                else if (nodeList.Pos() <= position)
                {
                    (int index, bool match) = BinarySearchUniqueFunc(nodes, (middle, node) =>
                    {
                        if ((node.Flags & NodeFlags.Reparsed) != 0)
                        {
                            return 0;
                        }

                        int comparison = TestNode(node);
                        if (comparison < 0)
                        {
                            left = node.End();
                            nodeAfterLeft = null;
                            for (int nextIndex = middle + 1; nextIndex < nodes.Length; nextIndex++)
                            {
                                if ((nodes[nextIndex].Flags & NodeFlags.Reparsed) == 0)
                                {
                                    nodeAfterLeft = nodes[nextIndex];
                                    break;
                                }
                            }
                        }

                        return comparison;
                    });

                    if (match && (nodes[index].Flags & NodeFlags.Reparsed) != 0)
                    {
                        Node[] filtered = nodes.Where(static node => (node.Flags & NodeFlags.Reparsed) == 0).ToArray();
                        (index, match) = BinarySearchUniqueFunc(filtered, (middle, node) =>
                        {
                            int comparison = TestNode(node);
                            if (comparison < 0)
                            {
                                left = node.End();
                                nodeAfterLeft = middle + 1 < filtered.Length ? filtered[middle + 1] : null;
                            }

                            return comparison;
                        });
                        nodes = filtered;
                    }

                    if (match)
                    {
                        next = nodes[index];
                    }
                }
            }

            return nodeList;
        }

        var visitor = new NodeVisitor(
            visit: null,
            factory: null,
            hooks: new NodeVisitorHooks
            {
                VisitNode = (node, _) => VisitNode(node),
                VisitNodes = (nodes, _) => VisitNodeList(nodes),
            });

        while (true)
        {
            VisitEachChildAndJSDoc(current, sourceFile, visitor);
            if (prevSubtree is not null)
            {
                Node? child = GetIncludedPrecedingToken(prevSubtree);
                if (child is not null)
                {
                    return child;
                }

                prevSubtree = null;
            }

            if (next is null)
            {
                if (AstTools.IsTokenKind(current.Kind) || ShouldSkipChild(current))
                {
                    return current;
                }

                ScannerClass scanner = Folding.FoldingAstUtilities.GetScannerForSourceFile(sourceFile, left);
                int end = current.End();
                if (nodeAfterLeft is not null)
                {
                    end = nodeAfterLeft.Pos();
                }

                while (left < end)
                {
                    Kind token = Folding.FoldingAstUtilities.ScanNavigationToken(scanner, current);
                    int tokenFullStart = scanner.TokenFullStart();
                    int tokenStart = allowPositionInLeadingTrivia
                        ? tokenFullStart
                        : scanner.TokenStart();
                    int tokenEnd = scanner.TokenEnd();
                    TokenFlags flags = scanner.TokenFlags();
                    if (tokenEnd > end)
                    {
                        break;
                    }

                    if (tokenStart <= position && position < tokenEnd)
                    {
                        if (token == Kind.Identifier || !AstTools.IsTokenKind(token))
                        {
                            if (AstTools.IsJSDocKind(current.Kind))
                            {
                                return current;
                            }

                            throw new InvalidOperationException(
                                $"did not expect {current.KindString()} to have {token} in its trivia");
                        }

                        return sourceFile.GetOrCreateToken(
                            token,
                            tokenFullStart,
                            tokenEnd,
                            current,
                            flags);
                    }

                    if (includePrecedingTokenAtEndPosition is not null && tokenEnd == position)
                    {
                        Node previousToken = sourceFile.GetOrCreateToken(
                            token,
                            tokenFullStart,
                            tokenEnd,
                            current,
                            flags);
                        if (includePrecedingTokenAtEndPosition(previousToken))
                        {
                            return previousToken;
                        }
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

    private static void VisitEachChildAndJSDoc(Node node, SourceFile sourceFile, NodeVisitor visitor)
    {
        foreach (Node jsdoc in Folding.FoldingAstUtilities.GetJSDocNodes(sourceFile, node))
        {
            _ = visitor.VisitNodeWithHooks(jsdoc);
        }

        _ = node.VisitEachChild(visitor);
    }

    private static bool ShouldSkipChild(Node node)
    {
        if (node.Kind is Kind.JSDoc
            or Kind.JSDocText
            or Kind.JSDocTypeLiteral
            or Kind.JSDocSignature
            or Kind.JSDocLink
            or Kind.JSDocLinkCode
            or Kind.JSDocLinkPlain)
        {
            return true;
        }

        return (short)node.Kind >= (short)Kind.FirstJSDocTagNode
            && (short)node.Kind <= (short)Kind.LastJSDocTagNode;
    }

    private static (int Index, bool Match) BinarySearchUniqueFunc(
        Node[] nodes,
        Func<int, Node, int> compare)
    {
        int count = nodes.Length;
        if (count == 0)
        {
            return (0, false);
        }

        int low = 0;
        int high = count - 1;
        while (low <= high)
        {
            int middle = low + ((high - low) >> 1);
            int value = compare(middle, nodes[middle]);
            if (value < 0)
            {
                low = middle + 1;
            }
            else if (value > 0)
            {
                high = middle - 1;
            }
            else
            {
                return (middle, true);
            }
        }

        return (low, false);
    }
}
