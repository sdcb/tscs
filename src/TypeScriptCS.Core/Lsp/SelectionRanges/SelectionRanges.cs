// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/ls/selectionranges.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated selection-range expansion, mapped-type
// grouping, depth-limited parent-chain construction, and snapshot integration.

using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Lsp.Documents;
using TypeScriptCS.Lsp.Protocol;
using TypeScriptCS.Lsp.Syntax;
using TypeScriptCS.Scanner;
using TypeScriptCS.SpanMap;
using TypeScriptCS.TsPath;
using AstTools = TypeScriptCS.Ast.Ast;
using FoldingUtilities = TypeScriptCS.Lsp.Folding.FoldingAstUtilities;
using Kind = TypeScriptCS.Ast.Kind;
using Position = TypeScriptCS.Lsp.Protocol.Position;
using Range = TypeScriptCS.Lsp.Protocol.Range;
using ScannerClass = TypeScriptCS.Scanner.Scanner;

namespace TypeScriptCS.Lsp.SelectionRanges;

/// <summary>Builds smart selection ranges from immutable versioned document snapshots.</summary>
internal sealed class SelectionRangeService
{
    private const int MaxSelectionRangeDepth = 1000;

    private readonly DocumentSnapshotStore _documents;
    private readonly SyntacticDiagnosticService _syntax;

    /// <summary>Initializes a selection-range service over the supplied document snapshot store.</summary>
    internal SelectionRangeService(DocumentSnapshotStore documents)
    {
        _documents = documents;
        _syntax = new SyntacticDiagnosticService(documents);
    }

    /// <summary>Returns smart selection ranges for positions in the current snapshot.</summary>
    internal SelectionRangeResponse ProvideSelectionRanges(DocumentUri uri, Position[] positions)
    {
        return ProvideSelectionRanges(_documents.Current, uri, positions);
    }

    /// <summary>Returns smart selection ranges for positions in an explicit immutable snapshot.</summary>
    internal SelectionRangeResponse ProvideSelectionRanges(
        DocumentSnapshot snapshot,
        DocumentUri uri,
        Position[] positions)
    {
        _syntax.GetSyntacticDiagnostics(snapshot, uri, out SourceFile sourceFile);
        Converters converters = CreateConverters(snapshot, sourceFile);
        var results = new List<SelectionRange>(positions.Length);
        foreach (Position position in positions)
        {
            MappedPosition<SourceFile>[] mapped = converters.FromLSPPositionForSourceFile(
                sourceFile,
                position,
                Feature.SelectionRanges);
            if (mapped.Length != 1 || !mapped[0].Fidelity.IsSingleSegment())
            {
                return new SelectionRangeResponse { SelectionRanges = null };
            }

            SourceFile script = mapped[0].Script;
            Converters scriptConverters = CreateConverters(snapshot, script);
            SelectionRange? selectionRange = GetSmartSelectionRange(
                scriptConverters,
                script,
                (int)mapped[0].Position);
            if (selectionRange is not null)
            {
                results.Add(selectionRange);
            }
        }

        return new SelectionRangeResponse { SelectionRanges = results.ToArray() };
    }

    private static Converters CreateConverters(DocumentSnapshot snapshot, SourceFile primary)
    {
        SourceFile[] projections = [primary, .. primary.SupplementalSourceFiles() ?? []];
        return Converters.NewConverters(
            snapshot.PositionEncoding,
            requestedFileName =>
            {
                foreach (SourceFile projection in projections)
                {
                    if (projection.FileName == requestedFileName)
                    {
                        return snapshot.LSPLineMap(requestedFileName)
                            ?? LSPLineMap.ComputeLSPLineStarts(projection.Text);
                    }
                }

                return snapshot.LSPLineMap(requestedFileName)
                    ?? LSPLineMap.ComputeLSPLineStarts(primary.Text);
            });
    }

    private static List<Node> GetSelectionChildren(NodeFactory factory, Node node, SourceFile sourceFile)
    {
        if (!AstTools.IsMappedTypeNode(node))
        {
            return SelectionRangeAstUtilities.GetChildrenFromNonJSDocNode(node, sourceFile);
        }

        List<Node> children = SelectionRangeAstUtilities.GetChildrenFromNonJSDocNode(node, sourceFile);
        if (children.Count < 2)
        {
            return children;
        }

        Node openBraceToken = children[0];
        Node closeBraceToken = children[^1];
        if (openBraceToken.Kind != Kind.OpenBraceToken || closeBraceToken.Kind != Kind.CloseBraceToken)
        {
            return children;
        }

        var mappedType = (MappedTypeNode)node;
        children = children.GetRange(1, children.Count - 2);

        List<Node> groupedWithPlusMinusTokens = GroupChildren(factory, children, child =>
            ReferenceEquals(child, mappedType.ReadonlyToken)
            || child.Kind == Kind.ReadonlyKeyword
            || ReferenceEquals(child, mappedType.QuestionToken)
            || child.Kind == Kind.QuestionToken);

        List<Node> groupedWithBrackets = GroupChildren(factory, groupedWithPlusMinusTokens, child =>
            child.Kind == Kind.OpenBracketToken
            || child.Kind == Kind.TypeParameter
            || child.Kind == Kind.CloseBracketToken);

        return
        [
            openBraceToken,
            CreateSyntaxList(
                factory,
                SplitChildren(
                    factory,
                    groupedWithBrackets,
                    child => child.Kind == Kind.ColonToken,
                    separateTrailingSemicolon: false)),
            closeBraceToken,
        ];
    }

    private static List<Node> GroupChildren(NodeFactory factory, List<Node> children, Func<Node, bool> groupOn)
    {
        var result = new List<Node>();
        var group = new List<Node>();
        foreach (Node child in children)
        {
            if (groupOn(child))
            {
                group.Add(child);
            }
            else
            {
                if (group.Count > 0)
                {
                    result.Add(CreateSyntaxList(factory, group));
                    group = [];
                }

                result.Add(child);
            }
        }

        if (group.Count > 0)
        {
            result.Add(CreateSyntaxList(factory, group));
        }

        return result;
    }

    private static List<Node> SplitChildren(
        NodeFactory factory,
        List<Node> children,
        Func<Node, bool> pivotOn,
        bool separateTrailingSemicolon)
    {
        if (children.Count < 2)
        {
            return [.. children];
        }

        int splitTokenIndex = -1;
        for (int index = 0; index < children.Count; index++)
        {
            if (pivotOn(children[index]))
            {
                splitTokenIndex = index;
                break;
            }
        }

        if (splitTokenIndex == -1)
        {
            return [.. children];
        }

        List<Node> leftChildren = children.GetRange(0, splitTokenIndex);
        Node splitToken = children[splitTokenIndex];
        Node lastToken = children[^1];
        bool separateLastToken = separateTrailingSemicolon && lastToken.Kind == Kind.SemicolonToken;
        int rightEnd = children.Count - (separateLastToken ? 1 : 0);
        List<Node> rightChildren = children.GetRange(
            splitTokenIndex + 1,
            rightEnd - splitTokenIndex - 1);

        var result = new List<Node>(4);
        if (leftChildren.Count > 0)
        {
            result.Add(CreateSyntaxList(factory, leftChildren));
        }

        result.Add(splitToken);
        if (rightChildren.Count > 0)
        {
            result.Add(CreateSyntaxList(factory, rightChildren));
        }

        if (separateLastToken)
        {
            result.Add(lastToken);
        }

        return result;
    }

    private static Node CreateSyntaxList(NodeFactory factory, List<Node> children)
    {
        Node list = factory.NewSyntaxList(children.ToArray());
        list.Loc = new TextRange(children[0].Pos(), children[^1].End());
        return list;
    }

    private static SelectionRange? GetSmartSelectionRange(
        Converters converters,
        SourceFile sourceFile,
        int pos)
    {
        var factory = new NodeFactory();
        var ranges = new SelectionRangeBuilder(MaxSelectionRangeDepth - 1);
        SelectionRange? root = null;
        var lastRange = default(Range);
        SourceTextBytes sourceTextBytes = SourceTextBytes.FromString(sourceFile.Text);
        if (sourceFile.ContentMapper().Length == 0)
        {
            (Range fullRange, _) = converters.ToLSPRange(
                sourceFile,
                new TextRange(sourceFile.Pos(), sourceFile.End()));
            root = new SelectionRange { Range = fullRange };
            lastRange = fullRange;
        }

        bool NodeContainsPosition(Node? node)
        {
            if (node is null)
            {
                return false;
            }

            int start = FoldingUtilities.GetTokenPosOfNode(node, sourceFile, includeJSDoc: true);
            int end = node.End();
            return start <= pos && pos < end;
        }

        bool PositionShouldSnapToNode(Node node)
        {
            if (pos < node.End())
            {
                return true;
            }

            if (node.End() == pos)
            {
                Node touchingPropertyName = SelectionRangeAstUtilities.GetTouchingPropertyName(sourceFile, pos);
                return touchingPropertyName is not null && touchingPropertyName.Pos() < node.End();
            }

            return false;
        }

        void PushSelectionRange(int start, int end)
        {
            if (start == end)
            {
                return;
            }

            if (!(start <= pos && pos <= end))
            {
                return;
            }

            (Range lspRange, Fidelity fidelity) = converters.ToLSPRangeForFeature(
                sourceFile,
                new TextRange(start, end),
                Feature.SelectionRanges);
            if (fidelity == Fidelity.None)
            {
                return;
            }

            if (lastRange == lspRange)
            {
                return;
            }

            lastRange = lspRange;
            ranges.Push(lspRange);
        }

        void PushSelectionCommentRange(int start, int end)
        {
            PushSelectionRange(start, end);

            int commentPos = start;
            while (commentPos < end
                && commentPos < sourceTextBytes.Length
                && sourceTextBytes[commentPos] == (byte)'/')
            {
                commentPos++;
            }

            PushSelectionRange(commentPos, end);
        }

        bool PositionsAreOnSameLine(int first, int second)
        {
            if (first == second)
            {
                return true;
            }

            return FoldingUtilities.GetECMALineOfPosition(sourceFile, first)
                == FoldingUtilities.GetECMALineOfPosition(sourceFile, second);
        }

        static bool ShouldSkipNode(Node node, Node parent)
        {
            if (AstTools.IsBlock(node))
            {
                return true;
            }

            if (AstTools.IsTemplateSpan(node)
                || AstTools.IsTemplateHead(node)
                || AstTools.IsTemplateTail(node))
            {
                return true;
            }

            if (parent is not null
                && AstTools.IsVariableDeclarationList(node)
                && AstTools.IsVariableStatement(parent))
            {
                return true;
            }

            if (parent is not null
                && AstTools.IsVariableDeclaration(node)
                && parent is VariableDeclarationList declarationList)
            {
                Node[]? declarations = declarationList.Declarations?.Nodes;
                if (declarations is { Length: 1 })
                {
                    return true;
                }
            }

            return AstTools.IsJSDocTypeExpression(node)
                || AstTools.IsJSDocSignature(node)
                || AstTools.IsJSDocTypeLiteral(node);
        }

        Node? current = sourceFile.AsNode();
        while (current is not null)
        {
            Node? next = null;
            Node parent = current;

            Node? Visit(Node? node)
            {
                if (node is not null && next is null)
                {
                    CommentRange? foundComment = null;
                    foreach (CommentRange comment in ScannerClass.GetTrailingCommentRanges(
                        factory,
                        sourceFile.Text,
                        node.End()))
                    {
                        foundComment = comment;
                        break;
                    }

                    if (foundComment.HasValue && foundComment.Value.Kind == Kind.SingleLineCommentTrivia)
                    {
                        PushSelectionCommentRange(foundComment.Value.Pos, foundComment.Value.End);
                    }

                    if (NodeContainsPosition(node))
                    {
                        if (AstTools.IsBlock(node)
                            && AstTools.IsFunctionLikeDeclarationKind(parent.Kind))
                        {
                            int blockStart = FoldingUtilities.GetStartOfNode(node, sourceFile, includeJSDoc: false);
                            if (!PositionsAreOnSameLine(blockStart, node.End()))
                            {
                                PushSelectionRange(blockStart, node.End());
                            }
                        }

                        if (AstTools.IsTemplateSpan(parent))
                        {
                            var templateSpan = (TemplateSpan)parent;
                            if (templateSpan.Literal is not null)
                            {
                                int spanStart = node.Pos() - 2;
                                int spanEnd = FoldingUtilities.GetStartOfNode(
                                    templateSpan.Literal,
                                    sourceFile,
                                    includeJSDoc: false) + 1;
                                if (spanStart >= 0
                                    && spanEnd <= sourceTextBytes.Length
                                    && spanStart < spanEnd)
                                {
                                    PushSelectionRange(spanStart, spanEnd);
                                }
                            }
                        }

                        if (!ShouldSkipNode(node, parent))
                        {
                            int start = FoldingUtilities.GetStartOfNode(node, sourceFile, includeJSDoc: false);
                            int end = node.End();
                            PushSelectionRange(start, end);

                            if (AstTools.IsMappedTypeNode(node))
                            {
                                Node selectionParent = node;
                                while (true)
                                {
                                    Node? selectionChild = null;
                                    foreach (Node child in GetSelectionChildren(factory, selectionParent, sourceFile))
                                    {
                                        int childStart = FoldingUtilities.GetTokenPosOfNode(
                                            child,
                                            sourceFile,
                                            includeJSDoc: true);
                                        if (childStart > pos)
                                        {
                                            break;
                                        }

                                        if (PositionShouldSnapToNode(child))
                                        {
                                            PushSelectionRange(childStart, child.End());
                                            selectionChild = child;
                                            break;
                                        }
                                    }

                                    if (selectionChild is null || !AstTools.IsSyntaxList(selectionChild))
                                    {
                                        break;
                                    }

                                    selectionParent = selectionChild;
                                }
                            }

                            if (AstTools.IsStringLiteral(node)
                                || node.Kind == Kind.TemplateExpression
                                || node.Kind == Kind.NoSubstitutionTemplateLiteral)
                            {
                                if (start + 1 < end - 1)
                                {
                                    PushSelectionRange(start + 1, end - 1);
                                }
                            }
                        }

                        next = node;
                    }
                }

                return node;
            }

            NodeList? VisitNodes(NodeList? nodes, NodeVisitor visitor)
            {
                if (nodes?.Nodes is { Length: > 0 } nodeArray)
                {
                    bool shouldSkipList = parent is not null
                        && (AstTools.IsVariableDeclarationList(parent)
                            || AstTools.IsTemplateExpression(parent));
                    if (!shouldSkipList)
                    {
                        int start = FoldingUtilities.GetStartOfNode(
                            nodeArray[0],
                            sourceFile,
                            includeJSDoc: false);
                        int end = nodeArray[^1].End();
                        if (start <= pos && pos < end)
                        {
                            PushSelectionRange(start, end);
                        }
                    }
                }

                return visitor.VisitNodes(nodes);
            }

            foreach (Node jsdoc in FoldingUtilities.GetJSDocNodes(sourceFile, current))
            {
                Visit(jsdoc);
            }

            var visitor = new NodeVisitor(
                Visit,
                factory: null,
                hooks: new NodeVisitorHooks { VisitNodes = VisitNodes });
            _ = current.VisitEachChild(visitor);
            current = next;
        }

        return ranges.Build(root);
    }

    internal sealed class SelectionRangeBuilder
    {
        private readonly List<Range> _ranges;
        private int _oldestIndex;

        internal SelectionRangeBuilder(int capacity)
        {
            _ranges = new List<Range>(capacity);
        }

        internal void Push(Range selectionRange)
        {
            if (_ranges.Count < _ranges.Capacity)
            {
                _ranges.Add(selectionRange);
                return;
            }

            _ranges[_oldestIndex] = selectionRange;
            _oldestIndex = (_oldestIndex + 1) % _ranges.Count;
        }

        internal SelectionRange? Build(SelectionRange? result)
        {
            for (int index = 0; index < _ranges.Count; index++)
            {
                int currentIndex = (_oldestIndex + index) % _ranges.Count;
                result = new SelectionRange
                {
                    Range = _ranges[currentIndex],
                    Parent = result,
                };
            }

            return result;
        }
    }
}
