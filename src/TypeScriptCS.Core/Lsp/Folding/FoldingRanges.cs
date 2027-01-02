// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/ls/folding.go and tsc/internal/ls/utilities.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated node/comment/region outlining, line
// folding adjustment, sorting, deduplication, and range conversion to C#.

using System.Buffers;
using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Lsp.Documents;
using TypeScriptCS.Lsp.Protocol;
using TypeScriptCS.Lsp.Syntax;
using TypeScriptCS.Printer.Emit;
using TypeScriptCS.Scanner;
using TypeScriptCS.StringUtil;
using AstTools = TypeScriptCS.Ast.Ast;
using FoldingRange = TypeScriptCS.Lsp.Folding.FoldingRange;
using FoldingRangeKind = TypeScriptCS.Lsp.Folding.FoldingRangeKind;
using Position = TypeScriptCS.Lsp.Protocol.Position;
using Range = TypeScriptCS.Lsp.Protocol.Range;
using ScannerClass = TypeScriptCS.Scanner.Scanner;
using SpanFeature = TypeScriptCS.SpanMap.Feature;
using SpanFidelity = TypeScriptCS.SpanMap.Fidelity;
using StringUtilities = TypeScriptCS.StringUtil.StringUtil;

namespace TypeScriptCS.Lsp.Folding;

/// <summary>Builds syntax and region folding ranges from immutable document snapshots.</summary>
internal sealed class FoldingRangeService
{
    private const int MaxDepth = 40;
    private const string EmptyKindValue = "";

    private readonly DocumentSnapshotStore _documents;
    private readonly SyntacticDiagnosticService _syntax;

    /// <summary>Initializes a folding service over the supplied document store.</summary>
    internal FoldingRangeService(DocumentSnapshotStore documents)
    {
        _documents = documents;
        _syntax = new SyntacticDiagnosticService(documents);
    }

    /// <summary>Provides folding ranges for a URI from the current document snapshot.</summary>
    internal FoldingRangeResponse ProvideFoldingRange(
        DocumentUri uri,
        FoldingRangeClientCapabilities? capabilities = null,
        CancellationToken cancellationToken = default)
    {
        return ProvideFoldingRange(_documents.Current, uri, capabilities, cancellationToken);
    }

    /// <summary>Provides folding ranges from an explicit immutable document snapshot.</summary>
    internal FoldingRangeResponse ProvideFoldingRange(
        DocumentSnapshot snapshot,
        DocumentUri uri,
        FoldingRangeClientCapabilities? capabilities = null,
        CancellationToken cancellationToken = default)
    {
        capabilities ??= new FoldingRangeClientCapabilities();
        _syntax.GetSyntacticDiagnostics(snapshot, uri, out SourceFile sourceFile);
        SourceFile[] supplemental = sourceFile.SupplementalSourceFiles() ?? [];
        SourceFile[] projections = [sourceFile, .. supplemental];
        var ranges = new List<FoldingRange>();
        foreach (SourceFile projection in projections)
        {
            LSPLineMap lineMap = snapshot.LSPLineMap(projection.FileName)
                ?? LSPLineMap.ComputeLSPLineStarts(projection.Text);
            Converters converters = Converters.NewConverters(
                snapshot.PositionEncoding,
                requestedFileName => requestedFileName == projection.FileName
                    ? lineMap
                    : snapshot.LSPLineMap(requestedFileName) ?? lineMap);
            List<FoldingRange> projectionRanges = AddNodeOutliningSpans(
                cancellationToken,
                projection,
                converters,
                capabilities);
            projectionRanges.AddRange(AddRegionOutliningSpans(
                cancellationToken,
                projection,
                converters,
                capabilities));
            if (capabilities.LineFoldingOnly)
            {
                projectionRanges = AdjustFoldingEnd(projectionRanges, projection, converters);
            }

            ranges.AddRange(projectionRanges);
        }

        if (ranges.Count == 0)
        {
            return new FoldingRangeResponse { FoldingRanges = null };
        }

        FoldingRange[] sorted = ranges
            .OrderBy(static range => range, FoldingRangeOrderComparer.Instance)
            .ToArray();
        var seen = new HashSet<FoldingRangeKey>();
        var unique = new List<FoldingRange>(sorted.Length);
        foreach (FoldingRange range in sorted)
        {
            if (seen.Add(KeyForFoldingRange(range)))
            {
                unique.Add(range);
            }
        }

        return new FoldingRangeResponse { FoldingRanges = unique.ToArray() };
    }

    private readonly record struct FoldingRangeKey(
        uint StartLine,
        uint StartCharacter,
        uint EndLine,
        uint EndCharacter,
        FoldingRangeKind Kind,
        string CollapsedText,
        bool HasStartCharacter,
        bool HasEndCharacter,
        bool HasKind,
        bool HasCollapsedText);

    private static FoldingRangeKey KeyForFoldingRange(FoldingRange range)
    {
        return new FoldingRangeKey(
            range.StartLine,
            range.StartCharacter.GetValueOrDefault(),
            range.EndLine,
            range.EndCharacter.GetValueOrDefault(),
            range.Kind.GetValueOrDefault(),
            range.CollapsedText ?? string.Empty,
            range.StartCharacter.HasValue,
            range.EndCharacter.HasValue,
            range.Kind.HasValue,
            range.CollapsedText is not null);
    }

    private sealed class FoldingRangeOrderComparer : IComparer<FoldingRange>
    {
        internal static FoldingRangeOrderComparer Instance { get; } = new();

        public int Compare(FoldingRange? x, FoldingRange? y)
        {
            if (ReferenceEquals(x, y))
            {
                return 0;
            }

            if (x is null)
            {
                return -1;
            }

            if (y is null)
            {
                return 1;
            }

            int compare = x.StartLine.CompareTo(y.StartLine);
            if (compare != 0)
            {
                return compare;
            }

            compare = x.StartCharacter!.Value.CompareTo(y.StartCharacter!.Value);
            if (compare != 0)
            {
                return compare;
            }

            compare = x.EndLine.CompareTo(y.EndLine);
            return compare != 0
                ? compare
                : x.EndCharacter!.Value.CompareTo(y.EndCharacter!.Value);
        }
    }

    // adjustFoldingEnd mirrors VS Code's TypeScript extension workaround for vscode#47240.
    private static List<FoldingRange> AdjustFoldingEnd(
        List<FoldingRange> ranges,
        SourceFile sourceFile,
        Converters converters)
    {
        SourceTextBytes sourceBytes = SourceTextBytes.FromString(sourceFile.Text);
        var result = new List<FoldingRange>(ranges.Count);
        foreach (FoldingRange range in ranges)
        {
            if (range.EndCharacter is uint endCharacter && endCharacter > 0)
            {
                TypeScriptCS.Lsp.Protocol.MappedPosition<SourceFile>[] positions = converters.FromLSPPositionForSourceFile(
                    sourceFile,
                    new Position(range.EndLine, endCharacter),
                    SpanFeature.FoldingRanges);
                TypeScriptCS.Lsp.Protocol.MappedPosition<SourceFile>? position = null;
                foreach (TypeScriptCS.Lsp.Protocol.MappedPosition<SourceFile> candidate in positions)
                {
                    if (ReferenceEquals(candidate.Script, sourceFile) &&
                        candidate.Fidelity != SpanFidelity.None)
                    {
                        position = candidate;
                        break;
                    }
                }

                if (position is { } found &&
                    found.Position.Value > 0 &&
                    found.Position.Value <= sourceBytes.Length)
                {
                    int endOffset = found.Position.Value;
                    byte foldEndChar = sourceBytes[endOffset - 1];
                    if (foldEndChar is (byte)'}' or (byte)']' or (byte)')' or (byte)'`' or (byte)'>')
                    {
                        if (range.EndLine > range.StartLine)
                        {
                            bool adjustLine = false;
                            if (sourceFile.IsContentMapped())
                            {
                                SourceTextBytes originalBytes = SourceTextBytes.FromString(sourceFile.OriginalText());
                                Position end = new(range.EndLine, endCharacter);
                                int offset = converters.FromLSPRangeToOriginal(
                                    sourceFile,
                                    new Range(end, end)).End;
                                int nextPos = offset;
                                while (nextPos < originalBytes.Length)
                                {
                                    (int ch, int width) = ScannerUTF8.DecodeRune(originalBytes.AsSpan(nextPos));
                                    if (!StringUtilities.IsWhiteSpaceLike(ch))
                                    {
                                        adjustLine = true;
                                        break;
                                    }

                                    if (ch == '\r' || ch == '\n')
                                    {
                                        break;
                                    }

                                    nextPos += width;
                                }
                            }
                            else
                            {
                                Node tokenAfterFold = FoldingAstUtilities.GetTokenAtPosition(sourceFile, endOffset);
                                bool isJsxText = tokenAfterFold.Kind == Kind.JsxText;
                                int jsxStart = FoldingAstUtilities.GetStartOfNode(
                                    tokenAfterFold,
                                    sourceFile,
                                    includeJSDoc: false);
                                bool isJsxTextSameLine = isJsxText &&
                                    jsxStart >= endOffset &&
                                    !ContainsCarriageReturnOrLineFeed(sourceBytes, endOffset, jsxStart);
                                if (isJsxTextSameLine)
                                {
                                    adjustLine = true;
                                }
                                else
                                {
                                    int nextPos = endOffset;
                                    while (nextPos < sourceBytes.Length)
                                    {
                                        (int ch, int width) = ScannerUTF8.DecodeRune(sourceBytes.AsSpan(nextPos));
                                        if (!StringUtilities.IsWhiteSpaceLike(ch))
                                        {
                                            adjustLine = true;
                                            break;
                                        }

                                        if (ch == '\r' || ch == '\n')
                                        {
                                            break;
                                        }

                                        nextPos += width;
                                    }
                                }
                            }

                            if (adjustLine)
                            {
                                range.EndLine--;
                            }
                        }
                    }
                }
            }

            result.Add(range);
        }

        return result;
    }

    private static bool ContainsCarriageReturnOrLineFeed(SourceTextBytes bytes, int start, int end)
    {
        int safeEnd = Math.Min(end, bytes.Length);
        for (int i = start; i < safeEnd; i++)
        {
            if (bytes[i] == (byte)'\r' || bytes[i] == (byte)'\n')
            {
                return true;
            }
        }

        return false;
    }

    private List<FoldingRange> AddNodeOutliningSpans(
        CancellationToken cancellationToken,
        SourceFile sourceFile,
        Converters converters,
        FoldingRangeClientCapabilities capabilities)
    {
        int depthRemaining = MaxDepth;
        int current = 0;
        Node[] statements = sourceFile.Statements?.Nodes ?? [];
        int statementCount = statements.Length;
        var foldingRanges = new List<FoldingRange>(40);
        while (current < statementCount)
        {
            while (current < statementCount && !AstTools.IsAnyImportSyntax(statements[current]))
            {
                Append(foldingRanges, VisitNode(
                    cancellationToken,
                    statements[current],
                    depthRemaining,
                    sourceFile,
                    converters,
                    capabilities));
                current++;
            }

            if (current == statementCount)
            {
                break;
            }

            int firstImport = current;
            while (current < statementCount && AstTools.IsAnyImportSyntax(statements[current]))
            {
                Append(foldingRanges, VisitNode(
                    cancellationToken,
                    statements[current],
                    depthRemaining,
                    sourceFile,
                    converters,
                    capabilities));
                current++;
            }

            int lastImport = current - 1;
            if (lastImport != firstImport)
            {
                Node importKeyword = FoldingAstUtilities.FindChildOfKind(
                    statements[firstImport],
                    Kind.ImportKeyword,
                    sourceFile) ?? throw new InvalidOperationException("Import declaration has no import keyword.");
                FoldingRange? imports = CreateFoldingRangeFromBounds(
                    cancellationToken,
                    FoldingAstUtilities.GetStartOfNode(importKeyword, sourceFile, includeJSDoc: false),
                    statements[lastImport].End(),
                    FoldingRangeKind.Imports,
                    sourceFile,
                    converters,
                    capabilities);
                if (imports is not null)
                {
                    foldingRanges.Add(imports);
                }
            }
        }

        if (sourceFile.EndOfFileToken is not null)
        {
            Append(foldingRanges, VisitNode(
                cancellationToken,
                sourceFile.EndOfFileToken,
                depthRemaining,
                sourceFile,
                converters,
                capabilities));
        }

        return foldingRanges;
    }

    private readonly record struct RegionStart(int Position, string? CollapsedText);

    private List<FoldingRange> AddRegionOutliningSpans(
        CancellationToken cancellationToken,
        SourceFile sourceFile,
        Converters converters,
        FoldingRangeClientCapabilities capabilities)
    {
        var regions = new List<RegionStart>(40);
        var output = new List<FoldingRange>(40);
        ECMALineStarts lineStarts = sourceFile.ECMALineMap();
        SourceTextBytes textBytes = SourceTextBytes.FromString(sourceFile.Text);
        for (int lineIndex = 0; lineIndex < lineStarts.Length; lineIndex++)
        {
            int currentLineStart = lineStarts[lineIndex].Value;
            int lineEnd = FoldingAstUtilities.GetLineEndOfPosition(sourceFile, currentLineStart);
            string lineText = ScannerUTF8.Decode(textBytes.AsSpan(currentLineStart, lineEnd - currentLineStart));
            RegionDelimiterResult? result = ParseRegionDelimiter(lineText);
            if (result is null ||
                FoldingAstUtilities.IsInComment(
                    sourceFile,
                    currentLineStart,
                    FoldingAstUtilities.GetTokenAtPosition(sourceFile, currentLineStart)) is not null)
            {
                continue;
            }

            if (result.Value.IsStart)
            {
                int commentIndex = textBytes.AsSpan(currentLineStart, lineEnd - currentLineStart).IndexOf("//"u8);
                var region = new RegionStart(commentIndex + currentLineStart, null);
                if (SupportsCollapsedText(capabilities))
                {
                    string collapsedText = result.Value.Name.Length == 0 ? "#region" : result.Value.Name;
                    region = region with { CollapsedText = collapsedText };
                }

                regions.Add(region);
            }
            else if (regions.Count > 0)
            {
                RegionStart region = regions[^1];
                regions.RemoveAt(regions.Count - 1);
                (Range textRange, SpanFidelity fidelity) = CreateFoldingRangeFromBounds(
                    region.Position,
                    lineEnd,
                    sourceFile,
                    converters);
                if (fidelity == SpanFidelity.None)
                {
                    continue;
                }

                FoldingRange foldingRange = CreateFoldingRange(
                    cancellationToken,
                    textRange,
                    FoldingRangeKind.Region,
                    string.Empty,
                    capabilities);
                foldingRange.CollapsedText = region.CollapsedText;
                output.Add(foldingRange);
            }
        }

        return output;
    }

    private static List<FoldingRange>? VisitNode(
        CancellationToken cancellationToken,
        Node node,
        int depthRemaining,
        SourceFile sourceFile,
        Converters converters,
        FoldingRangeClientCapabilities capabilities)
    {
        if ((node.Flags & NodeFlags.Reparsed) != 0 ||
            depthRemaining == 0 ||
            cancellationToken.IsCancellationRequested)
        {
            return null;
        }

        var foldingRanges = new List<FoldingRange>(40);
        if ((!AstTools.IsBinaryExpression(node) && AstTools.IsDeclaration(node)) ||
            AstTools.IsVariableStatement(node) ||
            AstTools.IsReturnStatement(node) ||
            AstTools.IsCallExpression(node) ||
            AstTools.IsNewExpression(node) ||
            node.Kind == Kind.EndOfFile)
        {
            Append(foldingRanges, AddOutliningForLeadingCommentsForNode(
                cancellationToken,
                node,
                sourceFile,
                converters,
                capabilities));
        }

        if (AstTools.IsFunctionLikeKind(node.Kind) &&
            node.Parent is Node parent &&
            AstTools.IsBinaryExpression(parent) &&
            ((BinaryExpression)parent).Left is Node left &&
            AstTools.IsPropertyAccessExpression(left))
        {
            Append(foldingRanges, AddOutliningForLeadingCommentsForNode(
                cancellationToken,
                left,
                sourceFile,
                converters,
                capabilities));
        }

        if (AstTools.IsBlock(node))
        {
            NodeList? statements = ((Block)node).Statements;
            if (statements is not null)
            {
                Append(foldingRanges, AddOutliningForLeadingCommentsForPos(
                    cancellationToken,
                    statements.End(),
                    sourceFile,
                    converters,
                    capabilities));
            }
        }

        if (AstTools.IsModuleBlock(node))
        {
            NodeList? statements = ((ModuleBlock)node).Statements;
            if (statements is not null)
            {
                Append(foldingRanges, AddOutliningForLeadingCommentsForPos(
                    cancellationToken,
                    statements.End(),
                    sourceFile,
                    converters,
                    capabilities));
            }
        }

        if (AstTools.IsClassLike(node) || AstTools.IsInterfaceDeclaration(node))
        {
            NodeList? members = node.Kind switch
            {
                Kind.ClassDeclaration => ((ClassDeclaration)node).Members,
                Kind.ClassExpression => ((ClassExpression)node).Members,
                _ => ((InterfaceDeclaration)node).Members,
            };
            if (members is not null)
            {
                Append(foldingRanges, AddOutliningForLeadingCommentsForPos(
                    cancellationToken,
                    members.End(),
                    sourceFile,
                    converters,
                    capabilities));
            }
        }

        FoldingRange? span = GetOutliningSpanForNode(
            cancellationToken,
            node,
            sourceFile,
            converters,
            capabilities);
        if (span is not null)
        {
            foldingRanges.Add(span);
        }

        depthRemaining--;
        if (AstTools.IsCallExpression(node))
        {
            depthRemaining++;
            CallExpression call = (CallExpression)node;
            if (call.Expression is not null)
            {
                Append(foldingRanges, VisitNode(
                    cancellationToken,
                    call.Expression,
                    depthRemaining,
                    sourceFile,
                    converters,
                    capabilities));
            }

            depthRemaining--;
            foreach (Node argument in call.Arguments?.Nodes ?? [])
            {
                if (argument is not null)
                {
                    Append(foldingRanges, VisitNode(
                        cancellationToken,
                        argument,
                        depthRemaining,
                        sourceFile,
                        converters,
                        capabilities));
                }
            }

            foreach (Node typeArgument in call.TypeArguments?.Nodes ?? [])
            {
                if (typeArgument is not null)
                {
                    Append(foldingRanges, VisitNode(
                        cancellationToken,
                        typeArgument,
                        depthRemaining,
                        sourceFile,
                        converters,
                        capabilities));
                }
            }
        }
        else if (AstTools.IsIfStatement(node) &&
            ((IfStatement)node).ElseStatement is Node elseStatement &&
            AstTools.IsIfStatement(elseStatement))
        {
            IfStatement ifStatement = (IfStatement)node;
            if (ifStatement.Expression is not null)
            {
                Append(foldingRanges, VisitNode(
                    cancellationToken,
                    ifStatement.Expression,
                    depthRemaining,
                    sourceFile,
                    converters,
                    capabilities));
            }

            if (ifStatement.ThenStatement is not null)
            {
                Append(foldingRanges, VisitNode(
                    cancellationToken,
                    ifStatement.ThenStatement,
                    depthRemaining,
                    sourceFile,
                    converters,
                    capabilities));
            }

            depthRemaining++;
            Append(foldingRanges, VisitNode(
                cancellationToken,
                elseStatement,
                depthRemaining,
                sourceFile,
                converters,
                capabilities));
            depthRemaining--;
        }
        else
        {
            node.ForEachChild(child =>
            {
                Append(foldingRanges, VisitNode(
                    cancellationToken,
                    child,
                    depthRemaining,
                    sourceFile,
                    converters,
                    capabilities));
                return false;
            });
        }

        depthRemaining++;
        return foldingRanges;
    }

    private static List<FoldingRange>? AddOutliningForLeadingCommentsForNode(
        CancellationToken cancellationToken,
        Node node,
        SourceFile sourceFile,
        Converters converters,
        FoldingRangeClientCapabilities capabilities)
    {
        if (AstTools.IsJsxText(node))
        {
            return null;
        }

        return AddOutliningForLeadingCommentsForPos(
            cancellationToken,
            node.Pos(),
            sourceFile,
            converters,
            capabilities);
    }

    private static List<FoldingRange>? AddOutliningForLeadingCommentsForPos(
        CancellationToken cancellationToken,
        int pos,
        SourceFile sourceFile,
        Converters converters,
        FoldingRangeClientCapabilities capabilities)
    {
        var factory = new NodeFactory();
        var foldingRanges = new List<FoldingRange>(40);
        int firstSingleLineCommentStart = -1;
        int lastSingleLineCommentEnd = -1;
        int singleLineCommentCount = 0;
        FoldingRangeKind foldingRangeKindComment = FoldingRangeKind.Comment;
        SourceTextBytes sourceBytes = SourceTextBytes.FromString(sourceFile.Text);

        FoldingRange? CombineAndAddMultipleSingleLineComments()
        {
            if (singleLineCommentCount > 1)
            {
                return CreateFoldingRangeFromBounds(
                    cancellationToken,
                    firstSingleLineCommentStart,
                    lastSingleLineCommentEnd,
                    foldingRangeKindComment,
                    sourceFile,
                    converters,
                    capabilities);
            }

            return null;
        }

        foreach (CommentRange comment in ScannerClass.GetLeadingCommentRanges(factory, sourceFile.Text, pos))
        {
            int commentPos = comment.Pos;
            int commentEnd = comment.End;
            if (cancellationToken.IsCancellationRequested)
            {
                return null;
            }

            switch (comment.Kind)
            {
                case Kind.SingleLineCommentTrivia:
                    string commentText = ScannerUTF8.Decode(
                        sourceBytes.AsSpan(commentPos, commentEnd - commentPos));
                    if (ParseRegionDelimiter(commentText) is not null)
                    {
                        FoldingRange? comments = CombineAndAddMultipleSingleLineComments();
                        if (comments is not null)
                        {
                            foldingRanges.Add(comments);
                        }

                        singleLineCommentCount = 0;
                        break;
                    }

                    if (singleLineCommentCount == 0)
                    {
                        firstSingleLineCommentStart = commentPos;
                    }

                    lastSingleLineCommentEnd = commentEnd;
                    singleLineCommentCount++;
                    break;
                case Kind.MultiLineCommentTrivia:
                    FoldingRange? combined = CombineAndAddMultipleSingleLineComments();
                    if (combined is not null)
                    {
                        foldingRanges.Add(combined);
                    }

                    FoldingRange? commentRange = CreateFoldingRangeFromBounds(
                        cancellationToken,
                        commentPos,
                        commentEnd,
                        foldingRangeKindComment,
                        sourceFile,
                        converters,
                        capabilities);
                    if (commentRange is not null)
                    {
                        foldingRanges.Add(commentRange);
                    }

                    singleLineCommentCount = 0;
                    break;
                default:
                    throw new InvalidOperationException($"Unexpected comment trivia kind {comment.Kind}.");
            }
        }

        FoldingRange? addedComments = CombineAndAddMultipleSingleLineComments();
        if (addedComments is not null)
        {
            foldingRanges.Add(addedComments);
        }

        return foldingRanges;
    }

    private readonly record struct RegionDelimiterResult(bool IsStart, string Name);

    private static RegionDelimiterResult? ParseRegionDelimiter(string lineText)
    {
        lineText = TrimLeftUnicodeSpace(lineText);
        if (!lineText.StartsWith("//", StringComparison.Ordinal))
        {
            return null;
        }

        lineText = TrimUnicodeSpace(lineText[2..]);
        if (lineText.EndsWith("\r", StringComparison.Ordinal))
        {
            lineText = lineText[..^1];
        }

        if (!lineText.StartsWith("#", StringComparison.Ordinal))
        {
            return null;
        }

        lineText = lineText[1..];
        bool isStart = true;
        if (lineText.StartsWith("end", StringComparison.Ordinal))
        {
            isStart = false;
            lineText = lineText[3..];
        }

        if (!lineText.StartsWith("region", StringComparison.Ordinal))
        {
            return null;
        }

        lineText = lineText[6..];
        return new RegionDelimiterResult(isStart, TrimUnicodeSpace(lineText));
    }

    private static bool IsUnicodeSpace(int ch)
    {
        return ch is '\t' or '\n' or '\v' or '\f' or '\r' or ' ' or 0x0085 or 0x00A0 or 0x1680
            or (>= 0x2000 and <= 0x200A)
            or 0x2028 or 0x2029 or 0x202F or 0x205F or 0x3000;
    }

    private static string TrimLeftUnicodeSpace(string text)
    {
        int index = 0;
        while (index < text.Length)
        {
            OperationStatus status = Rune.DecodeFromUtf16(text.AsSpan(index), out Rune rune, out int consumed);
            if (status != OperationStatus.Done)
            {
                rune = Rune.ReplacementChar;
                consumed = 1;
            }

            if (!IsUnicodeSpace(rune.Value))
            {
                break;
            }

            index += consumed;
        }

        return index == 0 ? text : text[index..];
    }

    private static string TrimRightUnicodeSpace(string text)
    {
        int end = text.Length;
        while (end > 0)
        {
            int start = end - 1;
            if (char.IsLowSurrogate(text[start]) && start > 0 && char.IsHighSurrogate(text[start - 1]))
            {
                start--;
            }

            OperationStatus status = Rune.DecodeFromUtf16(text.AsSpan(start), out Rune rune, out int consumed);
            if (status != OperationStatus.Done || start + consumed != end)
            {
                rune = Rune.ReplacementChar;
            }

            if (!IsUnicodeSpace(rune.Value))
            {
                break;
            }

            end = start;
        }

        return end == text.Length ? text : text[..end];
    }

    private static string TrimUnicodeSpace(string text)
    {
        return TrimRightUnicodeSpace(TrimLeftUnicodeSpace(text));
    }

    private static FoldingRange? GetOutliningSpanForNode(
        CancellationToken cancellationToken,
        Node node,
        SourceFile sourceFile,
        Converters converters,
        FoldingRangeClientCapabilities capabilities)
    {
        switch (node.Kind)
        {
            case Kind.Block:
                if (node.Parent is not null && AstTools.IsFunctionLikeKind(node.Parent.Kind))
                {
                    return FunctionSpan(cancellationToken, node.Parent, node, sourceFile, converters, capabilities);
                }

                switch (node.Parent!.Kind)
                {
                    case Kind.DoStatement:
                    case Kind.ForInStatement:
                    case Kind.ForOfStatement:
                    case Kind.ForStatement:
                    case Kind.IfStatement:
                    case Kind.WhileStatement:
                    case Kind.WithStatement:
                    case Kind.CatchClause:
                        return SpanForNode(
                            cancellationToken,
                            node,
                            Kind.OpenBraceToken,
                            useFullStart: true,
                            sourceFile,
                            converters,
                            capabilities);
                    case Kind.TryStatement:
                        TryStatement tryStatement = (TryStatement)node.Parent;
                        if (ReferenceEquals(tryStatement.TryBlock, node))
                        {
                            return SpanForNode(
                                cancellationToken,
                                node,
                                Kind.OpenBraceToken,
                                useFullStart: true,
                                sourceFile,
                                converters,
                                capabilities);
                        }

                        if (ReferenceEquals(tryStatement.FinallyBlock, node))
                        {
                            FoldingRange? span = SpanForNode(
                                cancellationToken,
                                node,
                                Kind.OpenBraceToken,
                                useFullStart: true,
                                sourceFile,
                                converters,
                                capabilities);
                            if (span is not null)
                            {
                                return span;
                            }
                        }

                        goto default;
                    default:
                        (Range blockRange, SpanFidelity blockFidelity) = CreateLspRangeFromNodeForFeature(
                            node,
                            sourceFile,
                            converters,
                            SpanFeature.FoldingRanges);
                        if (blockFidelity == SpanFidelity.None)
                        {
                            return null;
                        }

                        return CreateFoldingRange(
                            cancellationToken,
                            blockRange,
                            new FoldingRangeKind(EmptyKindValue),
                            string.Empty,
                            capabilities);
                }
            case Kind.ModuleBlock:
                return SpanForNode(
                    cancellationToken,
                    node,
                    Kind.OpenBraceToken,
                    useFullStart: true,
                    sourceFile,
                    converters,
                    capabilities);
            case Kind.ClassDeclaration:
            case Kind.ClassExpression:
            case Kind.InterfaceDeclaration:
            case Kind.EnumDeclaration:
            case Kind.CaseBlock:
            case Kind.TypeLiteral:
            case Kind.ObjectBindingPattern:
                return SpanForNode(
                    cancellationToken,
                    node,
                    Kind.OpenBraceToken,
                    useFullStart: true,
                    sourceFile,
                    converters,
                    capabilities);
            case Kind.TupleType:
                return SpanForNode(
                    cancellationToken,
                    node,
                    Kind.OpenBracketToken,
                    useFullStart: !AstTools.IsTupleTypeNode(node.Parent!),
                    sourceFile,
                    converters,
                    capabilities);
            case Kind.CaseClause:
            case Kind.DefaultClause:
                return SpanForNodeArray(
                    cancellationToken,
                    NodeAccessors.StatementList(node),
                    sourceFile,
                    converters,
                    capabilities);
            case Kind.ObjectLiteralExpression:
                return SpanForNode(
                    cancellationToken,
                    node,
                    Kind.OpenBraceToken,
                    useFullStart: !AstTools.IsArrayLiteralExpression(node.Parent!) && !AstTools.IsCallExpression(node.Parent!),
                    sourceFile,
                    converters,
                    capabilities);
            case Kind.ArrayLiteralExpression:
                return SpanForNode(
                    cancellationToken,
                    node,
                    Kind.OpenBracketToken,
                    useFullStart: !AstTools.IsArrayLiteralExpression(node.Parent!) && !AstTools.IsCallExpression(node.Parent!),
                    sourceFile,
                    converters,
                    capabilities);
            case Kind.JsxElement:
            case Kind.JsxFragment:
                return SpanForJSXElement(cancellationToken, node, sourceFile, converters, capabilities);
            case Kind.JsxSelfClosingElement:
            case Kind.JsxOpeningElement:
                return SpanForJSXAttributes(cancellationToken, node, sourceFile, converters, capabilities);
            case Kind.TemplateExpression:
            case Kind.NoSubstitutionTemplateLiteral:
                return SpanForTemplateLiteral(cancellationToken, node, sourceFile, converters, capabilities);
            case Kind.ArrayBindingPattern:
                return SpanForNode(
                    cancellationToken,
                    node,
                    Kind.OpenBracketToken,
                    useFullStart: !AstTools.IsBindingElement(node.Parent!),
                    sourceFile,
                    converters,
                    capabilities);
            case Kind.ArrowFunction:
                return SpanForArrowFunction(cancellationToken, node, sourceFile, converters, capabilities);
            case Kind.CallExpression:
                return SpanForCallExpression(cancellationToken, node, sourceFile, converters, capabilities);
            case Kind.ParenthesizedExpression:
                return SpanForParenthesizedExpression(cancellationToken, node, sourceFile, converters, capabilities);
            case Kind.NamedImports:
            case Kind.NamedExports:
            case Kind.ImportAttributes:
                return SpanForImportExportElements(cancellationToken, node, sourceFile, converters, capabilities);
            default:
                return null;
        }
    }

    private static FoldingRange? SpanForImportExportElements(
        CancellationToken cancellationToken,
        Node node,
        SourceFile sourceFile,
        Converters converters,
        FoldingRangeClientCapabilities capabilities)
    {
        NodeList? elements = node.Kind switch
        {
            Kind.NamedImports => ((NamedImports)node).Elements,
            Kind.NamedExports => ((NamedExports)node).Elements,
            Kind.ImportAttributes => ((ImportAttributes)node).Attributes,
            _ => null,
        };
        if (elements?.Nodes is not { Length: > 0 })
        {
            return null;
        }

        Node? openToken = FoldingAstUtilities.FindChildOfKind(node, Kind.OpenBraceToken, sourceFile);
        Node? closeToken = FoldingAstUtilities.FindChildOfKind(node, Kind.CloseBraceToken, sourceFile);
        if (openToken is null ||
            closeToken is null ||
            EmitUtilities.PositionsAreOnSameLine(openToken.Pos(), closeToken.Pos(), sourceFile))
        {
            return null;
        }

        return RangeBetweenTokens(
            cancellationToken,
            openToken,
            closeToken,
            sourceFile,
            useFullStart: false,
            converters,
            capabilities);
    }

    private static FoldingRange? SpanForParenthesizedExpression(
        CancellationToken cancellationToken,
        Node node,
        SourceFile sourceFile,
        Converters converters,
        FoldingRangeClientCapabilities capabilities)
    {
        int start = FoldingAstUtilities.GetStartOfNode(node, sourceFile, includeJSDoc: false);
        if (EmitUtilities.PositionsAreOnSameLine(start, node.End(), sourceFile))
        {
            return null;
        }

        (Range textRange, SpanFidelity fidelity) = CreateFoldingRangeFromBounds(
            start,
            node.End(),
            sourceFile,
            converters);
        if (fidelity == SpanFidelity.None)
        {
            return null;
        }

        return CreateFoldingRange(
            cancellationToken,
            textRange,
            new FoldingRangeKind(EmptyKindValue),
            string.Empty,
            capabilities);
    }

    private static FoldingRange? SpanForCallExpression(
        CancellationToken cancellationToken,
        Node node,
        SourceFile sourceFile,
        Converters converters,
        FoldingRangeClientCapabilities capabilities)
    {
        CallExpression call = (CallExpression)node;
        if (call.Arguments?.Nodes is not { Length: > 0 })
        {
            return null;
        }

        Node? openToken = FoldingAstUtilities.FindChildOfKind(node, Kind.OpenParenToken, sourceFile);
        Node? closeToken = FoldingAstUtilities.FindChildOfKind(node, Kind.CloseParenToken, sourceFile);
        if (openToken is null ||
            closeToken is null ||
            EmitUtilities.PositionsAreOnSameLine(openToken.Pos(), closeToken.Pos(), sourceFile))
        {
            return null;
        }

        return RangeBetweenTokens(
            cancellationToken,
            openToken,
            closeToken,
            sourceFile,
            useFullStart: true,
            converters,
            capabilities);
    }

    private static FoldingRange? SpanForArrowFunction(
        CancellationToken cancellationToken,
        Node node,
        SourceFile sourceFile,
        Converters converters,
        FoldingRangeClientCapabilities capabilities)
    {
        ArrowFunction arrow = (ArrowFunction)node;
        Node body = arrow.Body ?? throw new InvalidOperationException("Arrow function has no body.");
        if (AstTools.IsBlock(body) ||
            body.Kind == Kind.ParenthesizedExpression ||
            EmitUtilities.PositionsAreOnSameLine(body.Pos(), body.End(), sourceFile))
        {
            return null;
        }

        (Range textRange, SpanFidelity fidelity) = CreateFoldingRangeFromBounds(
            body.Pos(),
            body.End(),
            sourceFile,
            converters);
        if (fidelity == SpanFidelity.None)
        {
            return null;
        }

        return CreateFoldingRange(
            cancellationToken,
            textRange,
            new FoldingRangeKind(EmptyKindValue),
            string.Empty,
            capabilities);
    }

    private static FoldingRange? SpanForTemplateLiteral(
        CancellationToken cancellationToken,
        Node node,
        SourceFile sourceFile,
        Converters converters,
        FoldingRangeClientCapabilities capabilities)
    {
        if (node.Kind == Kind.NoSubstitutionTemplateLiteral &&
            ((NoSubstitutionTemplateLiteral)node).Text.Length == 0)
        {
            return null;
        }

        return CreateFoldingRangeFromBounds(
            cancellationToken,
            FoldingAstUtilities.GetStartOfNode(node, sourceFile, includeJSDoc: false),
            node.End(),
            new FoldingRangeKind(EmptyKindValue),
            sourceFile,
            converters,
            capabilities);
    }

    private static FoldingRange? SpanForJSXElement(
        CancellationToken cancellationToken,
        Node node,
        SourceFile sourceFile,
        Converters converters,
        FoldingRangeClientCapabilities capabilities)
    {
        if (node.Kind == Kind.JsxElement)
        {
            JsxElement element = (JsxElement)node;
            Node opening = element.OpeningElement ?? throw new InvalidOperationException("JSX element has no opening element.");
            Node closing = element.ClosingElement ?? throw new InvalidOperationException("JSX element has no closing element.");
            (Range textRange, SpanFidelity fidelity) = CreateFoldingRangeFromBounds(
                FoldingAstUtilities.GetStartOfNode(opening, sourceFile, includeJSDoc: false),
                closing.End(),
                sourceFile,
                converters);
            if (fidelity == SpanFidelity.None)
            {
                return null;
            }

            Node tagNameNode = ((JsxOpeningElement)opening).TagName
                ?? throw new InvalidOperationException("JSX opening element has no tag name.");
            string tagName = FoldingAstUtilities.GetTextOfNode(tagNameNode);
            string bannerText = "<" + tagName + ">...</" + tagName + ">";
            return CreateFoldingRange(
                cancellationToken,
                textRange,
                new FoldingRangeKind(EmptyKindValue),
                bannerText,
                capabilities);
        }

        JsxFragment fragment = (JsxFragment)node;
        Node openingFragment = fragment.OpeningFragment
            ?? throw new InvalidOperationException("JSX fragment has no opening fragment.");
        Node closingFragment = fragment.ClosingFragment
            ?? throw new InvalidOperationException("JSX fragment has no closing fragment.");
        (Range fragmentRange, SpanFidelity fragmentFidelity) = CreateFoldingRangeFromBounds(
            FoldingAstUtilities.GetStartOfNode(openingFragment, sourceFile, includeJSDoc: false),
            closingFragment.End(),
            sourceFile,
            converters);
        if (fragmentFidelity == SpanFidelity.None)
        {
            return null;
        }

        return CreateFoldingRange(
            cancellationToken,
            fragmentRange,
            new FoldingRangeKind(EmptyKindValue),
            "<>...</>",
            capabilities);
    }

    private static FoldingRange? SpanForJSXAttributes(
        CancellationToken cancellationToken,
        Node node,
        SourceFile sourceFile,
        Converters converters,
        FoldingRangeClientCapabilities capabilities)
    {
        Node? attributesNode = node.Kind == Kind.JsxSelfClosingElement
            ? ((JsxSelfClosingElement)node).Attributes
            : ((JsxOpeningElement)node).Attributes;
        if (attributesNode is null ||
            ((JsxAttributes)attributesNode).Properties?.Nodes is not { Length: > 0 })
        {
            return null;
        }

        return CreateFoldingRangeFromBounds(
            cancellationToken,
            FoldingAstUtilities.GetStartOfNode(node, sourceFile, includeJSDoc: false),
            node.End(),
            new FoldingRangeKind(EmptyKindValue),
            sourceFile,
            converters,
            capabilities);
    }

    private static FoldingRange? SpanForNodeArray(
        CancellationToken cancellationToken,
        NodeList? statements,
        SourceFile sourceFile,
        Converters converters,
        FoldingRangeClientCapabilities capabilities)
    {
        if (statements?.Nodes is not { Length: > 0 })
        {
            return null;
        }

        (Range textRange, SpanFidelity fidelity) = CreateFoldingRangeFromBounds(
            statements.Pos(),
            statements.End(),
            sourceFile,
            converters);
        if (fidelity == SpanFidelity.None)
        {
            return null;
        }

        return CreateFoldingRange(
            cancellationToken,
            textRange,
            new FoldingRangeKind(EmptyKindValue),
            string.Empty,
            capabilities);
    }

    private static FoldingRange? SpanForNode(
        CancellationToken cancellationToken,
        Node node,
        Kind open,
        bool useFullStart,
        SourceFile sourceFile,
        Converters converters,
        FoldingRangeClientCapabilities capabilities)
    {
        Kind closeBrace = open == Kind.OpenBraceToken ? Kind.CloseBraceToken : Kind.CloseBracketToken;
        Node? openToken = FoldingAstUtilities.FindChildOfKind(node, open, sourceFile);
        Node? closeToken = FoldingAstUtilities.FindChildOfKind(node, closeBrace, sourceFile);
        if (openToken is not null && closeToken is not null)
        {
            return RangeBetweenTokens(
                cancellationToken,
                openToken,
                closeToken,
                sourceFile,
                useFullStart,
                converters,
                capabilities);
        }

        return null;
    }

    private static FoldingRange? RangeBetweenTokens(
        CancellationToken cancellationToken,
        Node openToken,
        Node closeToken,
        SourceFile sourceFile,
        bool useFullStart,
        Converters converters,
        FoldingRangeClientCapabilities capabilities)
    {
        (Range textRange, SpanFidelity fidelity) = useFullStart
            ? CreateFoldingRangeFromBounds(openToken.Pos(), closeToken.End(), sourceFile, converters)
            : CreateFoldingRangeFromBounds(
                FoldingAstUtilities.GetStartOfNode(openToken, sourceFile, includeJSDoc: false),
                closeToken.End(),
                sourceFile,
                converters);
        if (fidelity == SpanFidelity.None)
        {
            return null;
        }

        return CreateFoldingRange(
            cancellationToken,
            textRange,
            new FoldingRangeKind(EmptyKindValue),
            string.Empty,
            capabilities);
    }

    private static bool SupportsCollapsedText(FoldingRangeClientCapabilities capabilities)
    {
        return capabilities.FoldingRange?.CollapsedText ?? false;
    }

    private static FoldingRange CreateFoldingRange(
        CancellationToken cancellationToken,
        Range textRange,
        FoldingRangeKind foldingRangeKind,
        string collapsedText,
        FoldingRangeClientCapabilities capabilities)
    {
        _ = cancellationToken;
        FoldingRangeKind? kind = foldingRangeKind.Value.Length != 0 ? foldingRangeKind : null;
        var result = new FoldingRange
        {
            StartLine = textRange.Start.Line,
            StartCharacter = textRange.Start.Character,
            EndLine = textRange.End.Line,
            EndCharacter = textRange.End.Character,
            Kind = kind,
        };
        if (collapsedText.Length != 0 && SupportsCollapsedText(capabilities))
        {
            result.CollapsedText = collapsedText;
        }

        return result;
    }

    private static FoldingRange? CreateFoldingRangeFromBounds(
        CancellationToken cancellationToken,
        int pos,
        int end,
        FoldingRangeKind foldingRangeKind,
        SourceFile sourceFile,
        Converters converters,
        FoldingRangeClientCapabilities capabilities)
    {
        (Range textRange, SpanFidelity fidelity) = CreateFoldingRangeFromBounds(
            pos,
            end,
            sourceFile,
            converters);
        if (fidelity == SpanFidelity.None)
        {
            return null;
        }

        return CreateFoldingRange(
            cancellationToken,
            textRange,
            foldingRangeKind,
            string.Empty,
            capabilities);
    }

    private static (Range Range, SpanFidelity Fidelity) CreateFoldingRangeFromBounds(
        int start,
        int end,
        SourceFile sourceFile,
        Converters converters)
    {
        return converters.ToLSPRangeForFeature(
            sourceFile,
            new TextRange(start, end),
            SpanFeature.FoldingRanges);
    }

    private static (Range Range, SpanFidelity Fidelity) CreateLspRangeFromNodeForFeature(
        Node node,
        SourceFile sourceFile,
        Converters converters,
        SpanFeature feature)
    {
        int start = FoldingAstUtilities.GetTokenPosOfNode(node, sourceFile, includeJSDoc: false);
        return converters.ToLSPRangeForFeature(
            sourceFile,
            new TextRange(start, node.End()),
            feature);
    }

    private static FoldingRange? FunctionSpan(
        CancellationToken cancellationToken,
        Node node,
        Node body,
        SourceFile sourceFile,
        Converters converters,
        FoldingRangeClientCapabilities capabilities)
    {
        Node? openToken = TryGetFunctionOpenToken(node, body, sourceFile);
        Node? closeToken = FoldingAstUtilities.FindChildOfKind(body, Kind.CloseBraceToken, sourceFile);
        if (openToken is not null && closeToken is not null)
        {
            return RangeBetweenTokens(
                cancellationToken,
                openToken,
                closeToken,
                sourceFile,
                useFullStart: true,
                converters,
                capabilities);
        }

        return null;
    }

    private static Node? TryGetFunctionOpenToken(Node node, Node body, SourceFile sourceFile)
    {
        Node[] parameters = NodeAccessors.Parameters(node) ?? [];
        if (IsNodeArrayMultiLine(parameters, sourceFile))
        {
            Node? openParenToken = FoldingAstUtilities.FindChildOfKind(node, Kind.OpenParenToken, sourceFile);
            if (openParenToken is not null)
            {
                return openParenToken;
            }
        }

        return FoldingAstUtilities.FindChildOfKind(body, Kind.OpenBraceToken, sourceFile);
    }

    private static bool IsNodeArrayMultiLine(Node[] list, SourceFile sourceFile)
    {
        if (list.Length == 0)
        {
            return false;
        }

        return !EmitUtilities.PositionsAreOnSameLine(list[0].Pos(), list[^1].End(), sourceFile);
    }

    private static void Append(List<FoldingRange> target, List<FoldingRange>? source)
    {
        if (source is not null)
        {
            target.AddRange(source);
        }
    }
}
