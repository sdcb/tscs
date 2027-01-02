// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: .reference/TypeScript/tsc/internal/parser/jsdoc.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ports JSDoc comment parsing, comment text/link segmentation, tag dispatch,
// speculative state rollback, UTF-8 byte offsets, and bounded raw source views to the TypeScriptCS parser.

using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Diagnostics;
using AstHelpers = TypeScriptCS.Ast.Ast;
using ScannerClass = TypeScriptCS.Scanner.Scanner;
using ScannerUTF8 = TypeScriptCS.Scanner.ScannerUTF8;
using SourceTextBytes = TypeScriptCS.Scanner.SourceTextBytes;
using StringUtilities = TypeScriptCS.StringUtil.StringUtil;

namespace TypeScriptCS.Parser;

internal partial class Parser
{
    private static readonly UTF8Encoding JSDocUtf8Encoding = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false);

    private enum JSDocState : int
    {
        BeginningOfLine = 0,
        SawAsterisk = 1,
        SavingComments = 2,
        SavingBackticks = 3,
    }

    [Flags]
    private enum PropertyLikeParse : int
    {
        None = 0,
        Property = 1 << 0,
        Parameter = 1 << 1,
        CallbackParameter = 1 << 2,
    }

    private bool _parseDiagnosticsWasAllocated;

    static Parser()
    {
        AstHelpers.SetParseJSDocForNode(ParseJSDocForNode);
    }

    /// <summary>Gets whether the parser diagnostic slice is non-nil, preserving upstream empty-slice state.</summary>
    internal bool ParseDiagnosticsIsAllocated => _parseDiagnostics.Count > 0 || _parseDiagnosticsWasAllocated;

    /// <summary>Gets the JavaScript JSDoc diagnostics accumulated for the current parser instance.</summary>
    internal IReadOnlyList<Diagnostic> JSDocDiagnostics => _jsdocDiagnostics;

    /// <summary>
    /// Lazily parses JSDoc for a node in a TypeScript source file, matching upstream parseJSDocForNode.
    /// </summary>
    internal static Node[]? ParseJSDocForNode(SourceFile sourceFile, Node node)
    {
        Parser parser = CreateJSDocParser(sourceFile);
        List<CommentRange> ranges = ParserUtilities.GetJSDocCommentRanges(
            parser.Factory,
            commentRanges: null,
            node,
            sourceFile.Text);
        if (ranges.Count == 0)
        {
            return null;
        }

        var jsdoc = new List<Node>(ranges.Count);
        int pos = node.Pos();
        foreach (CommentRange comment in ranges)
        {
            Node? parsed = parser.ParseJSDocComment(node, comment.Pos, comment.End, pos);
            if (parsed is not null)
            {
                parsed.Parent = node;
                jsdoc.Add(parsed);
                pos = parsed.End();
            }
        }

        return jsdoc.ToArray();
    }

    /// <summary>
    /// Creates an initialized parser with the production hooks required for independent JSDoc parsing.
    /// </summary>
    internal static Parser CreateJSDocParser(SourceFile sourceFile)
    {
        var parser = new Parser
        {
            _sourceFileParseOptions = sourceFile.ParseOptions,
        };
        parser.InitializeState(sourceFile.Text, sourceFile.ScriptKind);
        parser.Scanner.SetOnError(parser.RecordScanError);
        parser.InitializeEntryParserHooks();
        return parser;
    }

    /// <summary>
    /// Parses a JSDoc type expression, optionally accepting an omitted outer brace pair.
    /// </summary>
    internal Node ParseJSDocTypeExpression(bool mayOmitBraces)
    {
        int pos = NodePos();
        bool hasBrace = mayOmitBraces
            ? ParseOptional(Kind.OpenBraceToken)
            : ParseExpected(Kind.OpenBraceToken);
        NodeFlags saveContextFlags = ContextFlags;
        SetContextFlags(NodeFlags.JSDoc, true);
        Node typeNode = ParseJSDocType();
        ContextFlags = saveContextFlags;
        if (hasBrace)
        {
            ParseExpectedJSDoc(Kind.CloseBraceToken);
        }

        return FinishNode(Factory.NewJSDocTypeExpression(typeNode), pos);
    }

    /// <summary>
    /// Parses the brace-delimited or bare entity name of a JSDoc name reference.
    /// </summary>
    internal Node ParseJSDocNameReference()
    {
        int pos = NodePos();
        bool hasBrace = ParseOptional(Kind.OpenBraceToken);
        Node? entityName = ParseJSDocLinkName();
        if (hasBrace)
        {
            ParseExpectedJSDoc(Kind.CloseBraceToken);
        }

        Scanner.ResetPos(Scanner.TokenFullStart());
        NextTokenJSDoc();
        return FinishNode(Factory.NewJSDocNameReference(entityName), pos);
    }

    /// <summary>
    /// Parses one JSDoc comment, temporarily trimming the closing delimiter and restoring parser and scanner state.
    /// </summary>
    internal Node? ParseJSDocComment(Node? parent, int start, int end, int fullStart)
    {
        _ = parent;
        SourceTextBytes sourceBytes = Scanner.SourceBytes();
        if (end == -1)
        {
            end = sourceBytes.Length;
        }

        if (!IsJSDocLikeText(sourceBytes, start))
        {
            return null;
        }

        int saveTextEnd = sourceBytes.Length;
        Kind saveToken = Token;
        NodeFlags saveContextFlags = ContextFlags;
        ParsingContexts saveParsingContexts = ParsingContexts;
        TypeScriptCS.Scanner.ScannerState saveScannerState = Scanner.Mark();
        int saveDiagnosticsLength = _parseDiagnostics.Count;
        bool saveHasParseError = HasParseError;
        bool saveHasAwaitIdentifier = StatementHasAwaitIdentifier;

        int lastNewline = sourceBytes.AsSpan(0, start).LastIndexOf((byte)'\n');
        int initialIndent = start + 4 - (lastNewline + 1);
        SourceTextBytes commentSourceBytes = sourceBytes.Slice(0, end - 2);
        Scanner.SetTextEnd(commentSourceBytes.Length);
        Scanner.ResetPos(start + 3);
        SetContextFlags(NodeFlags.JSDoc, true);
        ParsingContexts |= ParsingContexts.JSDocComment;

        Node comment = ParseJSDocCommentWorker(start, end, fullStart, initialIndent);
        if (_parseDiagnostics.Count > saveDiagnosticsLength)
        {
            _parseDiagnosticsWasAllocated = true;
        }

        if ((ContextFlags & NodeFlags.JavaScriptFile) != 0)
        {
            for (int i = saveDiagnosticsLength; i < _parseDiagnostics.Count; i++)
            {
                _jsdocDiagnostics.Add(_parseDiagnostics[i]);
            }
        }

        if (_parseDiagnostics.Count > saveDiagnosticsLength)
        {
            _parseDiagnostics.RemoveRange(saveDiagnosticsLength, _parseDiagnostics.Count - saveDiagnosticsLength);
        }

        Scanner.SetTextEnd(saveTextEnd);
        ParsingContexts = saveParsingContexts;
        ContextFlags = saveContextFlags;
        Scanner.Rewind(saveScannerState);
        Token = saveToken;
        HasParseError = saveHasParseError;
        StatementHasAwaitIdentifier = saveHasAwaitIdentifier;

        return comment;
    }

    /// <summary>
    /// Parses the body of a JSDoc comment into comment-text/link parts and tags.
    /// </summary>
    private Node ParseJSDocCommentWorker(int start, int end, int fullStart, int indent)
    {
        var tags = new List<Node>(1);
        int tagsPos = -1;
        int tagsEnd = -1;
        JSDocState state = JSDocState.SawAsterisk;
        int backtickCount = 0;
        bool inFencedCodeBlock = false;
        var commentParts = new List<Node>(1);
        var comments = new List<string>();
        int commentsPos = -1;
        int linkEnd = start;
        int margin = -1;

        void PushComment(string text)
        {
            if (margin == -1)
            {
                margin = indent;
            }

            comments.Add(text);
            indent += Utf8ByteLength(text);
        }

        NextTokenJSDoc();
        while (ParseOptionalJsdoc(Kind.WhitespaceTrivia))
        {
        }

        if (ParseOptionalJsdoc(Kind.NewLineTrivia))
        {
            state = JSDocState.BeginningOfLine;
            indent = 0;
        }

        while (true)
        {
            if (Token != Kind.BacktickToken && backtickCount > 0)
            {
                if (backtickCount >= 3)
                {
                    inFencedCodeBlock = !inFencedCodeBlock;
                }

                backtickCount = 0;
            }

            bool finished = false;
            switch (Token)
            {
                case Kind.AtToken:
                    if (inFencedCodeBlock || !Scanner.CanFollowJSDocAt())
                    {
                        state = inFencedCodeBlock
                            ? JSDocState.SavingBackticks
                            : JSDocState.SavingComments;
                        PushComment(Scanner.TokenText());
                        break;
                    }

                    RemoveTrailingWhitespace(comments);
                    if (commentsPos == -1)
                    {
                        commentsPos = NodePos();
                    }

                    Node tag = ParseTag(tags, indent);
                    if (tagsPos == -1)
                    {
                        tagsPos = tag.Pos();
                    }

                    tags.Add(tag);
                    tagsEnd = tag.End();
                    state = JSDocState.BeginningOfLine;
                    margin = -1;
                    break;
                case Kind.NewLineTrivia:
                    comments.Add(Scanner.TokenText());
                    state = JSDocState.BeginningOfLine;
                    indent = 0;
                    break;
                case Kind.AsteriskToken:
                {
                    string asterisk = Scanner.TokenText();
                    if (state == JSDocState.SawAsterisk)
                    {
                        state = JSDocState.SavingComments;
                        PushComment(asterisk);
                    }
                    else
                    {
                        if (state != JSDocState.BeginningOfLine)
                        {
                            throw new InvalidOperationException("State must be BeginningOfLine");
                        }

                        state = JSDocState.SawAsterisk;
                        indent += Utf8ByteLength(asterisk);
                    }

                    break;
                }
                case Kind.WhitespaceTrivia:
                {
                    if (state == JSDocState.SavingComments || state == JSDocState.SavingBackticks)
                    {
                        throw new InvalidOperationException(
                            "Whitespace must not come from the scanner while saving comment text");
                    }

                    string whitespace = Scanner.TokenText();
                    int whitespaceLength = Utf8ByteLength(whitespace);
                    if (margin > -1 && indent + whitespaceLength > margin)
                    {
                        int existingIndent = margin - indent;
                        if (existingIndent < 0)
                        {
                            existingIndent += whitespaceLength;
                        }

                        if (existingIndent < 0)
                        {
                            existingIndent = 0;
                        }

                        comments.Add(SliceUtf8(whitespace, existingIndent));
                    }

                    indent += whitespaceLength;
                    break;
                }
                case Kind.EndOfFile:
                    finished = true;
                    break;
                case Kind.JSDocCommentTextToken:
                    if (state != JSDocState.SavingBackticks)
                    {
                        state = inFencedCodeBlock
                            ? JSDocState.SavingBackticks
                            : JSDocState.SavingComments;
                    }

                    PushComment(Scanner.TokenValue());
                    break;
                case Kind.BacktickToken:
                    backtickCount++;
                    state = state == JSDocState.SavingBackticks
                        ? JSDocState.SavingComments
                        : JSDocState.SavingBackticks;
                    PushComment(Scanner.TokenText());
                    break;
                case Kind.OpenBraceToken:
                    if (inFencedCodeBlock)
                    {
                        state = JSDocState.SavingBackticks;
                        PushComment(Scanner.TokenText());
                        break;
                    }

                    state = JSDocState.SavingComments;
                    int commentEnd = Scanner.TokenFullStart();
                    int linkStart = Scanner.TokenEnd() - 1;
                    Node? link = ParseJSDocLink(linkStart);
                    if (link is not null)
                    {
                        if (linkEnd == start)
                        {
                            RemoveLeadingNewlines(comments);
                        }

                        Node jsdocText = FinishNodeWithEnd(
                            Factory.NewJSDocText(comments.ToArray()),
                            linkEnd,
                            commentEnd);
                        commentParts.Add(jsdocText);
                        commentParts.Add(link);
                        comments.Clear();
                        linkEnd = Scanner.TokenEnd();
                    }
                    else
                    {
                        PushComment(Scanner.TokenText());
                    }

                    break;
                default:
                    if (state != JSDocState.SavingBackticks)
                    {
                        state = inFencedCodeBlock
                            ? JSDocState.SavingBackticks
                            : JSDocState.SavingComments;
                    }

                    PushComment(Scanner.TokenText());
                    break;
            }

            if (finished)
            {
                break;
            }

            if (state == JSDocState.SavingComments || state == JSDocState.SavingBackticks)
            {
                NextJSDocCommentTextToken(state == JSDocState.SavingBackticks);
            }
            else
            {
                NextTokenJSDoc();
            }
        }

        if (commentsPos == -1)
        {
            commentsPos = Scanner.TokenFullStart();
        }

        if (comments.Count > 0)
        {
            comments[^1] = TrimEndBy(comments[^1], IsGoUnicodeSpace);
            Node jsdocText = FinishNodeWithEnd(
                Factory.NewJSDocText(comments.ToArray()),
                linkEnd,
                commentsPos);
            commentParts.Add(jsdocText);
        }

        if (commentParts.Count > 0 && tags.Count > 0 && commentsPos == -1)
        {
            throw new InvalidOperationException(
                "Having parsed tags implies that the end of the comment span should be set");
        }

        NodeList? tagsNodeList = null;
        if (tagsPos != -1)
        {
            tagsNodeList = NewNodeList(new TypeScriptCS.Core.TextRange(tagsPos, tagsEnd), tags.ToArray());
        }

        Node jsdocComment = Factory.NewJSDoc(
            NewNodeList(new TypeScriptCS.Core.TextRange(start, commentsPos), commentParts.ToArray()),
            tagsNodeList);
        return FinishNodeWithEnd(jsdocComment, fullStart, end);
    }

    private static void RemoveLeadingNewlines(List<string> comments)
    {
        int i = 0;
        while (i < comments.Count && ContainsOnlyNewlines(comments[i]))
        {
            i++;
        }

        if (i > 0)
        {
            comments.RemoveRange(0, i);
        }
    }

    private static bool ContainsOnlyNewlines(string value)
    {
        foreach (char ch in value)
        {
            if (ch != '\r' && ch != '\n')
            {
                return false;
            }
        }

        return true;
    }

    private static string TrimEndWhiteSpaceLike(string value)
    {
        return TrimEndBy(value, StringUtilities.IsWhiteSpaceLike);
    }

    private static void RemoveTrailingWhitespace(List<string> comments)
    {
        int end = comments.Count;
        for (int i = comments.Count - 1; i >= 0; i--)
        {
            string trimmed = TrimEndWhiteSpaceLike(comments[i]);
            if (trimmed.Length == 0)
            {
                end = i;
            }
            else
            {
                comments[i] = trimmed;
                break;
            }
        }

        if (end < comments.Count)
        {
            comments.RemoveRange(end, comments.Count - end);
        }
    }

    private bool IsNextNonwhitespaceTokenEndOfFile()
    {
        while (true)
        {
            NextTokenJSDoc();
            if (Token == Kind.EndOfFile)
            {
                return true;
            }

            if (Token != Kind.WhitespaceTrivia && Token != Kind.NewLineTrivia)
            {
                return false;
            }
        }
    }

    /// <summary>
    /// Skips JSDoc whitespace and line breaks unless only end-of-comment whitespace remains.
    /// </summary>
    internal void SkipWhitespace()
    {
        if ((Token == Kind.WhitespaceTrivia || Token == Kind.NewLineTrivia)
            && LookAhead(static parser => parser.IsNextNonwhitespaceTokenEndOfFile()))
        {
            return;
        }

        while (Token == Kind.WhitespaceTrivia || Token == Kind.NewLineTrivia)
        {
            NextTokenJSDoc();
        }
    }

    /// <summary>
    /// Skips JSDoc whitespace, newlines, and the leading asterisks of continued lines, returning line indentation text.
    /// </summary>
    internal string SkipWhitespaceOrAsterisk()
    {
        if ((Token == Kind.WhitespaceTrivia || Token == Kind.NewLineTrivia)
            && LookAhead(static parser => parser.IsNextNonwhitespaceTokenEndOfFile()))
        {
            return string.Empty;
        }

        bool precedingLineBreak = Scanner.HasPrecedingLineBreak();
        bool seenLineBreak = false;
        var indents = new List<string>(4);
        while ((precedingLineBreak && Token == Kind.AsteriskToken)
            || Token == Kind.WhitespaceTrivia
            || Token == Kind.NewLineTrivia)
        {
            indents.Add(Scanner.TokenText());
            if (Token == Kind.NewLineTrivia)
            {
                precedingLineBreak = true;
                seenLineBreak = true;
                indents.Clear();
            }
            else if (Token == Kind.AsteriskToken)
            {
                precedingLineBreak = false;
            }

            NextTokenJSDoc();
        }

        return seenLineBreak ? string.Concat(indents) : string.Empty;
    }

    /// <summary>
    /// Parses one JSDoc tag beginning at an at-sign and dispatches by tag name.
    /// </summary>
    private Node ParseTag(IReadOnlyList<Node>? tags, int margin)
    {
        if (Token != Kind.AtToken)
        {
            throw new InvalidOperationException("ParseTag should be called only at the start of a tag");
        }

        int start = Scanner.TokenStart();
        NextTokenJSDoc();
        Node tagName = ParseJSDocIdentifierName(DiagnosticMessages.IdentifierExpected);
        string indentText = SkipWhitespaceOrAsterisk();

        Node? tag;
        switch (NodeAccessors.Text(tagName))
        {
            case "implements":
                tag = ParseImplementsTag(start, tagName, margin, indentText);
                break;
            case "augments":
            case "extends":
                tag = ParseAugmentsTag(start, tagName, margin, indentText);
                break;
            case "public":
                tag = ParseSimpleTag(start, Factory.NewJSDocPublicTag, tagName, margin, indentText);
                break;
            case "private":
                tag = ParseSimpleTag(start, Factory.NewJSDocPrivateTag, tagName, margin, indentText);
                break;
            case "protected":
                tag = ParseSimpleTag(start, Factory.NewJSDocProtectedTag, tagName, margin, indentText);
                break;
            case "readonly":
                tag = ParseSimpleTag(start, Factory.NewJSDocReadonlyTag, tagName, margin, indentText);
                break;
            case "override":
                tag = ParseSimpleTag(start, Factory.NewJSDocOverrideTag, tagName, margin, indentText);
                break;
            case "deprecated":
                HasDeprecatedTag = true;
                tag = ParseSimpleTag(start, Factory.NewJSDocDeprecatedTag, tagName, margin, indentText);
                break;
            case "this":
                tag = ParseThisTag(start, tagName, margin, indentText);
                break;
            case "arg":
            case "argument":
            case "param":
                tag = ParseParameterOrPropertyTag(start, tagName, PropertyLikeParse.Parameter, margin);
                break;
            case "return":
            case "returns":
                tag = ParseReturnTag(tags, start, tagName, margin, indentText);
                break;
            case "template":
                tag = ParseTemplateTag(start, tagName, margin, indentText);
                break;
            case "type":
                tag = ParseTypeTag(tags, start, tagName, margin, indentText);
                break;
            case "typedef":
                tag = ParseTypedefTag(start, tagName, margin, indentText);
                break;
            case "callback":
                tag = ParseCallbackTag(start, tagName, margin, indentText);
                break;
            case "overload":
                tag = ParseOverloadTag(start, tagName, margin, indentText);
                break;
            case "satisfies":
                tag = ParseSatisfiesTag(start, tagName, margin, indentText);
                break;
            case "see":
                tag = ParseSeeTag(start, tagName, margin, indentText);
                break;
            case "exception":
            case "throws":
                tag = ParseThrowsTag(start, tagName, margin, indentText);
                break;
            case "import":
                tag = ParseImportTag(start, tagName, margin, indentText);
                break;
            default:
                tag = ParseUnknownTag(start, tagName, margin, indentText);
                break;
        }

        return tag ?? throw new InvalidOperationException("Tag should not be null");
    }

    /// <summary>
    /// Parses comments trailing a tag after its structured fields.
    /// </summary>
    private NodeList? ParseTrailingTagComments(int pos, int end, int margin, string indentText)
    {
        int indentTextLength = Utf8ByteLength(indentText);
        if (indentTextLength == 0)
        {
            margin += end - pos;
        }

        string? initialMargin = null;
        if (margin < indentTextLength)
        {
            initialMargin = SliceUtf8(indentText, margin);
        }

        return ParseTagComments(margin, initialMargin, hasInitialMargin: true);
    }

    /// <summary>
    /// Parses the free-form comment text belonging to a tag, splitting inline links into separate nodes.
    /// </summary>
    private NodeList? ParseTagComments(int indent, string? initialMargin, bool hasInitialMargin)
    {
        int commentsPos = NodePos();
        var comments = new List<string>();
        var parts = new List<Node>();
        int linkEnd = -1;
        JSDocState state = JSDocState.BeginningOfLine;
        int backtickCount = 0;
        bool inFencedCodeBlock = false;
        if (indent < 0)
        {
            throw new InvalidOperationException("Indent must be a natural number");
        }

        int margin = -1;
        void PushComment(string text)
        {
            if (margin == -1)
            {
                margin = indent;
            }

            comments.Add(text);
            indent += Utf8ByteLength(text);
        }

        if (hasInitialMargin)
        {
            if (!string.IsNullOrEmpty(initialMargin))
            {
                PushComment(initialMargin);
            }

            state = JSDocState.SawAsterisk;
        }

        Kind token = Token;
        while (true)
        {
            if (token != Kind.BacktickToken && backtickCount > 0)
            {
                if (backtickCount >= 3)
                {
                    inFencedCodeBlock = !inFencedCodeBlock;
                }

                backtickCount = 0;
            }

            bool finished = false;
            switch (token)
            {
                case Kind.NewLineTrivia:
                    state = JSDocState.BeginningOfLine;
                    comments.Add(Scanner.TokenText());
                    indent = 0;
                    break;
                case Kind.AtToken:
                    if (!inFencedCodeBlock && Scanner.CanFollowJSDocAt())
                    {
                        Scanner.ResetPos(Scanner.TokenEnd() - 1);
                        finished = true;
                        break;
                    }

                    state = inFencedCodeBlock
                        ? JSDocState.SavingBackticks
                        : JSDocState.SavingComments;
                    PushComment(Scanner.TokenText());
                    break;
                case Kind.EndOfFile:
                    finished = true;
                    break;
                case Kind.WhitespaceTrivia:
                {
                    if (state == JSDocState.SavingComments || state == JSDocState.SavingBackticks)
                    {
                        throw new InvalidOperationException(
                            "Whitespace must not come from the scanner while saving comment text");
                    }

                    string whitespace = Scanner.TokenText();
                    int whitespaceLength = Utf8ByteLength(whitespace);
                    if (margin > -1 && indent + whitespaceLength > margin)
                    {
                        comments.Add(SliceUtf8(whitespace, Math.Max(margin - indent, 0)));
                        state = inFencedCodeBlock
                            ? JSDocState.SavingBackticks
                            : JSDocState.SavingComments;
                    }

                    indent += whitespaceLength;
                    break;
                }
                case Kind.OpenBraceToken:
                    if (inFencedCodeBlock)
                    {
                        state = JSDocState.SavingBackticks;
                        PushComment(Scanner.TokenText());
                        break;
                    }

                    state = JSDocState.SavingComments;
                    int commentEnd = Scanner.TokenFullStart();
                    int linkStart = Scanner.TokenEnd() - 1;
                    Node? link = ParseJSDocLink(linkStart);
                    if (link is not null)
                    {
                        int commentStart = linkEnd > -1 ? linkEnd : commentsPos;
                        Node text = FinishNodeWithEnd(
                            Factory.NewJSDocText(comments.ToArray()),
                            commentStart,
                            commentEnd);
                        parts.Add(text);
                        parts.Add(link);
                        comments.Clear();
                        linkEnd = Scanner.TokenEnd();
                    }
                    else
                    {
                        PushComment(Scanner.TokenText());
                    }

                    break;
                case Kind.BacktickToken:
                    backtickCount++;
                    state = state == JSDocState.SavingBackticks
                        ? JSDocState.SavingComments
                        : JSDocState.SavingBackticks;
                    PushComment(Scanner.TokenText());
                    break;
                case Kind.JSDocCommentTextToken:
                    if (state != JSDocState.SavingBackticks)
                    {
                        state = inFencedCodeBlock
                            ? JSDocState.SavingBackticks
                            : JSDocState.SavingComments;
                    }

                    PushComment(Scanner.TokenValue());
                    break;
                case Kind.AsteriskToken:
                    if (state == JSDocState.BeginningOfLine)
                    {
                        state = JSDocState.SawAsterisk;
                        indent += 1;
                        break;
                    }

                    goto default;
                default:
                    if (state != JSDocState.SavingBackticks)
                    {
                        state = inFencedCodeBlock
                            ? JSDocState.SavingBackticks
                            : JSDocState.SavingComments;
                    }

                    PushComment(Scanner.TokenText());
                    break;
            }

            if (finished)
            {
                break;
            }

            token = state == JSDocState.SavingComments || state == JSDocState.SavingBackticks
                ? NextJSDocCommentTextToken(state == JSDocState.SavingBackticks)
                : NextTokenJSDoc();
        }

        RemoveLeadingNewlines(comments);
        RemoveTrailingWhitespace(comments);
        if (comments.Count > 0)
        {
            int commentStart = linkEnd > -1 ? linkEnd : commentsPos;
            Node text = FinishNode(Factory.NewJSDocText(comments.ToArray()), commentStart);
            parts.Add(text);
        }

        if (parts.Count > 0)
        {
            return NewNodeList(
                new TypeScriptCS.Core.TextRange(commentsPos, Scanner.TokenEnd()),
                parts.ToArray());
        }

        return null;
    }

    /// <summary>
    /// Parses an inline JSDoc link after its opening brace and restores state when it is ordinary comment text.
    /// </summary>
    private Node? ParseJSDocLink(int start)
    {
        ParserState state = Mark();
        (string linkType, bool ok) = ParseJSDocLinkPrefix();
        if (!ok)
        {
            Rewind(state);
            return null;
        }

        NextTokenJSDoc();
        SkipWhitespace();
        Node? name = ParseJSDocLinkName();
        List<string>? text = null;
        while (Token != Kind.CloseBraceToken && Token != Kind.NewLineTrivia && Token != Kind.EndOfFile)
        {
            (text ??= []).Add(Scanner.TokenText());
            NextTokenJSDoc();
        }

        Node create = linkType switch
        {
            "link" => Factory.NewJSDocLink(name, text?.ToArray()),
            "linkcode" => Factory.NewJSDocLinkCode(name, text?.ToArray()),
            _ => Factory.NewJSDocLinkPlain(name, text?.ToArray()),
        };
        return FinishNodeWithEnd(create, start, Scanner.TokenEnd());
    }

    /// <summary>
    /// Parses a JSDoc link target entity name, including qualified and private names.
    /// </summary>
    private Node? ParseJSDocLinkName()
    {
        if (ParserUtilities.TokenIsIdentifierOrKeyword(Token))
        {
            int pos = NodePos();
            Node name = ParseIdentifierName();
            while (ParseOptional(Kind.DotToken))
            {
                Node right = Token == Kind.PrivateIdentifier
                    ? CreateMissingIdentifier()
                    : ParseIdentifierName();
                name = FinishNode(Factory.NewQualifiedName(name, right), pos);
            }

            while (Token == Kind.PrivateIdentifier)
            {
                Scanner.ReScanHashToken();
                NextTokenJSDoc();
                name = FinishNode(Factory.NewQualifiedName(name, ParseIdentifier()), pos);
            }

            return name;
        }

        return null;
    }

    /// <summary>
    /// Recognizes the opening <c>{@link ...}</c>, <c>{@linkcode ...}</c>, or <c>{@linkplain ...}</c> prefix.
    /// </summary>
    private (string Kind, bool Ok) ParseJSDocLinkPrefix()
    {
        SkipWhitespaceOrAsterisk();
        if (Token == Kind.OpenBraceToken
            && NextTokenJSDoc() == Kind.AtToken
            && ParserUtilities.TokenIsIdentifierOrKeyword(NextTokenJSDoc()))
        {
            string kind = Scanner.TokenValue();
            if (IsJSDocLinkTag(kind))
            {
                return (kind, true);
            }
        }

        return ("NONE", false);
    }

    private static bool IsJSDocLinkTag(string kind)
    {
        return kind == "link" || kind == "linkcode" || kind == "linkplain";
    }

    /// <summary>
    /// Returns the UTF-8 byte length using the same replacement fallback as scanner source encoding.
    /// </summary>
    internal static int Utf8ByteLength(string value)
    {
        return JSDocUtf8Encoding.GetByteCount(value);
    }

    private static string SliceUtf8(string value, int start, int? end = null)
    {
        int byteLength = Utf8ByteLength(value);
        int actualEnd = end ?? byteLength;
        if ((uint)start > (uint)actualEnd || actualEnd > byteLength)
        {
            throw new ArgumentOutOfRangeException(nameof(start), "UTF-8 slice is outside the supplied text");
        }

        if (byteLength == value.Length)
        {
            return value[start..actualEnd];
        }

        byte[] bytes = ScannerUTF8.Encode(value);
        return ScannerUTF8.Decode(bytes.AsSpan(start, actualEnd - start));
    }

    private static bool IsJSDocLikeText(SourceTextBytes text, int start)
    {
        ReadOnlySpan<byte> bytes = text.AsSpan(start);
        return bytes.Length >= 4
            && bytes[1] == (byte)'*'
            && bytes[2] == (byte)'*'
            && bytes[3] != (byte)'/';
    }

    private static bool SourceTextStartsWithAtByte(SourceTextBytes text, int bytePos, ReadOnlySpan<byte> expectedAscii)
    {
        ReadOnlySpan<byte> bytes = text.AsSpan();
        return bytePos >= 0
            && bytePos <= bytes.Length
            && bytes[bytePos..].StartsWith(expectedAscii);
    }

    private static string TrimEndBy(string value, Func<int, bool> predicate)
    {
        int end = value.Length;
        while (end > 0)
        {
            int start = end - 1;
            if (start > 0 && char.IsLowSurrogate(value[start]) && char.IsHighSurrogate(value[start - 1]))
            {
                start--;
            }

            int codePoint = char.ConvertToUtf32(value, start);
            if (!predicate(codePoint))
            {
                break;
            }

            end = start;
        }

        return end == value.Length ? value : value[..end];
    }

    private static bool IsGoUnicodeSpace(int ch)
    {
        if (ch <= 0xFF)
        {
            return ch is '\t' or '\n' or '\v' or '\f' or '\r' or ' ' or 0x0085 or 0x00A0;
        }

        return ch == 0x1680
            || ch >= 0x2000 && ch <= 0x200A
            || ch == 0x2028
            || ch == 0x2029
            || ch == 0x202F
            || ch == 0x205F
            || ch == 0x3000;
    }
}
