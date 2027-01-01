// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/parser/parser.go and internal/ast/utilities.go.
// Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated JSX/TSX parser operations to a C# parser partial,
// with internal delegates for neighboring expression, type-argument, and identifier operations.

using TypeScriptCS.Ast;
using TypeScriptCS.Diagnostics;
using AstHelpers = TypeScriptCS.Ast.Ast;
using CoreTextRange = TypeScriptCS.Core.TextRange;
using ScannerClass = TypeScriptCS.Scanner.Scanner;
using ScannerUtf8 = TypeScriptCS.Scanner.ScannerUTF8;

namespace TypeScriptCS.Parser;

/// <summary>
/// Supplies neighboring parser operations used while parsing JSX elements and expressions.
/// The defaults reuse the integrated expression parser and fail explicitly only when a requested
/// syntax form belongs to an unintegrated neighboring parser slice.
/// </summary>
internal sealed class JsxParseDependencies
{
    /// <summary>
    /// Initializes the JSX parser dependency set.
    /// </summary>
    internal JsxParseDependencies(
        Func<Parser, Node> parseExpression,
        Func<Parser, NodeList?> parseTypeArguments,
        Func<Parser, bool, bool, bool, Node> parseRightSideOfDot)
    {
        ArgumentNullException.ThrowIfNull(parseExpression);
        ArgumentNullException.ThrowIfNull(parseTypeArguments);
        ArgumentNullException.ThrowIfNull(parseRightSideOfDot);

        ParseExpression = parseExpression;
        ParseTypeArguments = parseTypeArguments;
        ParseRightSideOfDot = parseRightSideOfDot;
    }

    /// <summary>Gets the shared dependencies backed by the current mainline parser slices.</summary>
    internal static JsxParseDependencies Default { get; } = new(
        ParseExpressionWithBinaryParser,
        ParseTypeArgumentsWithMainlineParser,
        ParseRightSideOfDotWithMainlineParser);

    /// <summary>Gets the parser used for JSX child and attribute expressions.</summary>
    internal Func<Parser, Node> ParseExpression { get; }

    /// <summary>Gets the parser used for TSX opening-element type arguments.</summary>
    internal Func<Parser, NodeList?> ParseTypeArguments { get; }

    /// <summary>Gets the parser used for the identifier following a dot in a JSX tag name.</summary>
    internal Func<Parser, bool, bool, bool, Node> ParseRightSideOfDot { get; }

    private static Node ParseExpressionWithBinaryParser(Parser parser)
    {
        // Reuse the integrated expression slice instead of duplicating assignment or conditional parsing here.
        return parser.ParseBinaryExpressionOrHigher(OperatorPrecedence.Comma);
    }

    private static NodeList? ParseTypeArgumentsWithMainlineParser(Parser parser)
    {
        if (parser.Token != Kind.LessThanToken)
        {
            return null;
        }

        throw new NotSupportedException(
            $"ParseTypeArguments is not integrated yet for token {parser.Token} at UTF-8 byte {parser.NodePos()}.");
    }

    private static Node ParseRightSideOfDotWithMainlineParser(
        Parser parser,
        bool allowIdentifierNames,
        bool allowPrivateIdentifiers,
        bool allowUnicodeEscapeSequenceInIdentifierName)
    {
        // This fallback mirrors parseRightSideOfDot until the shared expression parser supplies it.
        if (parser.HasPrecedingLineBreak()
            && ParserUtilities.TokenIsIdentifierOrKeyword(parser.Token)
            && parser.LookAhead(current =>
            {
                current.NextToken();
                return ParserUtilities.TokenIsIdentifierOrKeyword(current.Token) && !current.HasPrecedingLineBreak();
            }))
        {
            parser.ParseErrorAt(parser.NodePos(), parser.NodePos(), DiagnosticMessages.IdentifierExpected);
            return parser.CreateMissingIdentifier();
        }

        if (parser.Token == Kind.PrivateIdentifier)
        {
            Node node = parser.ParsePrivateIdentifier();
            if (allowPrivateIdentifiers)
            {
                return node;
            }

            parser.ParseErrorAt(parser.NodePos(), parser.NodePos(), DiagnosticMessages.IdentifierExpected);
            return parser.CreateMissingIdentifier();
        }

        if (allowIdentifierNames)
        {
            if (allowUnicodeEscapeSequenceInIdentifierName)
            {
                return parser.ParseIdentifierName();
            }

            return parser.ParseIdentifierNameErrorOnUnicodeEscapeSequence();
        }

        bool saveHasAwaitIdentifier = parser.StatementHasAwaitIdentifier;
        Node id = parser.ParseIdentifier();
        parser.StatementHasAwaitIdentifier = saveHasAwaitIdentifier;
        return id;
    }
}

/// <summary>
/// Parses JSX and TSX self-closing elements, elements, children, attributes, expressions, and fragments.
/// </summary>
internal partial class Parser
{
    /// <summary>
    /// Gets or sets the neighboring operations used by JSX parsing.
    /// </summary>
    internal JsxParseDependencies JsxDependencies { get; set; } = JsxParseDependencies.Default;

    /// <summary>
    /// Parses a JSX element, self-closing element, or fragment and preserves Go's sibling recovery shape.
    /// </summary>
    internal Node ParseJsxElementOrSelfClosingElementOrFragment(
        bool inExpressionContext,
        int topInvalidNodePosition,
        Node? openingTag,
        bool mustBeUnary)
    {
        int pos = NodePos();
        Node opening = ParseJsxOpeningOrSelfClosingElementOrOpeningFragment(inExpressionContext);
        Node result;
        switch (opening.Kind)
        {
            case Kind.JsxOpeningElement:
            {
                NodeList children = ParseJsxChildren(opening);
                Node? closingElement;
                Node? lastChild = children.Nodes is { Length: > 0 } childrenNodes
                    ? childrenNodes[^1]
                    : null;
                if (lastChild is not null
                    && lastChild.Kind == Kind.JsxElement
                    && !TagNamesAreEquivalent(
                        NodeCasts.AsJsxOpeningElement(NodeCasts.AsJsxElement(lastChild).OpeningElement!).TagName!,
                        NodeCasts.AsJsxClosingElement(NodeCasts.AsJsxElement(lastChild).ClosingElement!).TagName!)
                    && TagNamesAreEquivalent(
                        NodeCasts.AsJsxOpeningElement(opening).TagName!,
                        NodeCasts.AsJsxClosingElement(NodeCasts.AsJsxElement(lastChild).ClosingElement!).TagName!))
                {
                    // When an unclosed JsxOpeningElement incorrectly parses its parent's closing element,
                    // restructure (<div>(...<span>...</div>)) into (<div>(...<span>...</>)</div>).
                    JsxElement lastElement = NodeCasts.AsJsxElement(lastChild);
                    int end = lastElement.Children!.End();
                    Node missingIdentifier = FinishNodeWithEnd(NewIdentifier(string.Empty), end, end);
                    Node newClosingElement = FinishNodeWithEnd(
                        Factory.NewJsxClosingElement(missingIdentifier),
                        end,
                        end);
                    Node newLast = FinishNodeWithEnd(
                        Factory.NewJsxElement(
                            lastElement.OpeningElement,
                            lastElement.Children,
                            newClosingElement),
                        lastElement.OpeningElement!.Pos(),
                        end);

                    // Force parent pointers away from the discarded parse result.
                    if (lastElement.OpeningElement is not null)
                    {
                        lastElement.OpeningElement.Parent = newLast;
                    }

                    if (lastElement.Children is not null)
                    {
                        foreach (Node child in lastElement.Children.Nodes ?? [])
                        {
                            child.Parent = newLast;
                        }
                    }

                    newClosingElement.Parent = newLast;
                    Node[] existingChildren = children.Nodes ?? [];
                    children = NewNodeList(
                        new CoreTextRange(children.Pos(), newLast.End()),
                        [.. existingChildren[..^1], newLast]);
                    closingElement = lastElement.ClosingElement;
                }
                else
                {
                    closingElement = ParseJsxClosingElement(opening, inExpressionContext);
                    Node openingName = NodeCasts.AsJsxOpeningElement(opening).TagName!;
                    Node closingName = NodeCasts.AsJsxClosingElement(closingElement).TagName!;
                    if (!TagNamesAreEquivalent(openingName, closingName))
                    {
                        if (openingTag is not null
                            && AstHelpers.IsJsxOpeningElement(openingTag)
                            && TagNamesAreEquivalent(
                                closingName,
                                NodeCasts.AsJsxOpeningElement(openingTag).TagName!))
                        {
                            // Opening incorrectly matched its parent's closing tag: place the error on the opening.
                            ParseErrorAtRange(
                                openingName.Loc,
                                DiagnosticMessages.JSXElement0HasNoCorrespondingClosingTag,
                                GetJsxNodeTextFromSourceText(SourceText, openingName));
                        }
                        else
                        {
                            // Other opening/closing mismatches place the error on the closing tag.
                            ParseErrorAtRange(
                                closingName.Loc,
                                DiagnosticMessages.ExpectedCorrespondingJSXClosingTagFor0,
                                GetJsxNodeTextFromSourceText(SourceText, openingName));
                        }
                    }
                }

                result = FinishNode(Factory.NewJsxElement(opening, children, closingElement), pos);
                if (closingElement is not null)
                {
                    // Reset the parent from any possibly discarded parse result.
                    closingElement.Parent = result;
                }

                break;
            }
            case Kind.JsxOpeningFragment:
            {
                NodeList children = ParseJsxChildren(opening);
                Node closingFragment = ParseJsxClosingFragment(inExpressionContext);
                result = FinishNode(Factory.NewJsxFragment(opening, children, closingFragment), pos);
                break;
            }
            case Kind.JsxSelfClosingElement:
                // Nothing else remains for a self-closing element.
                result = opening;
                break;
            default:
                throw new InvalidOperationException("Unhandled case in ParseJsxElementOrSelfClosingElementOrFragment");
        }

        // Outside a unary context, a following '<' begins a sibling element in the same expression.
        // Preserve the formatter-friendly comma expression and report the Go diagnostic range.
        if (!mustBeUnary && inExpressionContext && Token == Kind.LessThanToken)
        {
            int topBadPos = topInvalidNodePosition;
            if (topBadPos < 0)
            {
                topBadPos = result.Pos();
            }

            Node invalidElement = ParseJsxElementOrSelfClosingElementOrFragment(
                inExpressionContext: true,
                topBadPos,
                openingTag: null,
                mustBeUnary: false);
            Node operatorToken = Factory.NewToken(Kind.CommaToken);
            operatorToken.Loc = new CoreTextRange(invalidElement.Pos(), invalidElement.Pos());
            ParseErrorAt(
                ScannerClass.SkipTrivia(SourceText, topBadPos),
                invalidElement.End(),
                DiagnosticMessages.JSXExpressionsMustHaveOneParentElement);
            result = FinishNode(
                Factory.NewBinaryExpression(null, result, null, operatorToken, invalidElement),
                pos);
        }

        return result;
    }

    /// <summary>
    /// Rescans and parses JSX children until a closing tag, conflict marker, or end of file.
    /// </summary>
    internal NodeList ParseJsxChildren(Node openingTag)
    {
        int pos = NodePos();
        ParsingContexts saveParsingContexts = ParsingContexts;
        ParsingContexts |= ParsingContexts.JsxChildren;
        List<Node>? list = null;
        while (true)
        {
            // Match Go: ReScanJsxToken updates the scanner token while Parser.Token remains synchronized
            // by the preceding ScanJsxToken/NextToken call.
            Kind currentToken = Scanner.ReScanJsxToken(true /*allowMultilineJsxText*/);
            Node? child = ParseJsxChild(openingTag, currentToken);
            if (child is null)
            {
                break;
            }

            list ??= [];
            list.Add(child);
            if (AstHelpers.IsJsxOpeningElement(openingTag)
                && child.Kind == Kind.JsxElement
                && !TagNamesAreEquivalent(
                    NodeCasts.AsJsxOpeningElement(NodeCasts.AsJsxElement(child).OpeningElement!).TagName!,
                    NodeCasts.AsJsxClosingElement(NodeCasts.AsJsxElement(child).ClosingElement!).TagName!)
                && TagNamesAreEquivalent(
                    NodeCasts.AsJsxOpeningElement(openingTag).TagName!,
                    NodeCasts.AsJsxClosingElement(NodeCasts.AsJsxElement(child).ClosingElement!).TagName!))
            {
                // Stop after a mismatched child like <div>...(<span></div>) so the closing tag reattaches higher.
                break;
            }
        }

        ParsingContexts = saveParsingContexts;
        return NewNodeList(
            new CoreTextRange(pos, NodePos()),
            list is null ? null : list.ToArray());
    }

    /// <summary>
    /// Parses one already-rescanned JSX child token into a child expression or returns null at a boundary.
    /// </summary>
    internal Node? ParseJsxChild(Node openingTag, Kind token)
    {
        switch (token)
        {
            case Kind.EndOfFile:
                if (AstHelpers.IsJsxOpeningFragment(openingTag))
                {
                    ParseErrorAtRange(
                        openingTag.Loc,
                        DiagnosticMessages.JSXFragmentHasNoCorrespondingClosingTag);
                }
                else
                {
                    Node tag = NodeCasts.AsJsxOpeningElement(openingTag).TagName!;
                    int start = Math.Min(ScannerClass.SkipTrivia(SourceText, tag.Pos()), tag.End());
                    ParseErrorAt(
                        start,
                        tag.End(),
                        DiagnosticMessages.JSXElement0HasNoCorrespondingClosingTag,
                        GetJsxNodeTextFromSourceText(SourceText, tag));
                }

                return null;
            case Kind.LessThanSlashToken:
            case Kind.ConflictMarkerTrivia:
                return null;
            case Kind.JsxText:
            case Kind.JsxTextAllWhiteSpaces:
                return ParseJsxText();
            case Kind.OpenBraceToken:
                return ParseJsxExpression(false /*inExpressionContext*/);
            case Kind.LessThanToken:
                return ParseJsxElementOrSelfClosingElementOrFragment(
                    inExpressionContext: false,
                    topInvalidNodePosition: -1,
                    openingTag,
                    mustBeUnary: false);
            default:
                throw new InvalidOperationException("Unhandled case in ParseJsxChild");
        }
    }

    /// <summary>
    /// Creates a JSX text node from the current scanner value and advances to the following JSX token.
    /// </summary>
    internal Node ParseJsxText()
    {
        int pos = NodePos();
        Node result = Factory.NewJsxText(
            Scanner.TokenValue(),
            Token == Kind.JsxTextAllWhiteSpaces);
        ScanJsxText();
        return FinishNode(result, pos);
    }

    /// <summary>
    /// Parses a brace-delimited JSX expression or child spread expression.
    /// </summary>
    internal Node? ParseJsxExpression(bool inExpressionContext)
    {
        int pos = NodePos();
        if (!ParseExpected(Kind.OpenBraceToken))
        {
            return null;
        }

        Node? dotDotDotToken = null;
        Node? expression = null;
        if (Token != Kind.CloseBraceToken)
        {
            if (!inExpressionContext)
            {
                dotDotDotToken = ParseOptionalToken(Kind.DotDotDotToken);
            }

            // Only an AssignmentExpression is valid here per the JSX specification, but parsing the
            // full expression gives grammar checking a better diagnostic for comma sequences.
            expression = JsxDependencies.ParseExpression(this);
        }

        if (inExpressionContext)
        {
            ParseExpected(Kind.CloseBraceToken);
        }
        else if (ParseExpectedWithoutAdvancing(Kind.CloseBraceToken))
        {
            ScanJsxText();
        }

        return FinishNode(Factory.NewJsxExpression(dotDotDotToken, expression), pos);
    }

    /// <summary>Advances to the next JSX text token using the scanner's JSX mode.</summary>
    internal Kind ScanJsxText()
    {
        Token = Scanner.ScanJsxToken();
        return Token;
    }

    /// <summary>Extends the current identifier token using the scanner's JSX identifier mode.</summary>
    internal Kind ScanJsxIdentifier()
    {
        Token = Scanner.ScanJsxIdentifier();
        return Token;
    }

    /// <summary>Scans the next JSX attribute value using the scanner's attribute-value mode.</summary>
    internal Kind ScanJsxAttributeValue()
    {
        Token = Scanner.ScanJsxAttributeValue();
        return Token;
    }

    /// <summary>
    /// Parses a JSX closing element and restores JSX-text scanning when it closes a child element.
    /// </summary>
    internal Node ParseJsxClosingElement(Node open, bool inExpressionContext)
    {
        int pos = NodePos();
        ParseExpected(Kind.LessThanSlashToken);
        Node tagName = ParseJsxElementName();
        if (ParseExpectedWithDiagnostic(Kind.GreaterThanToken, null, shouldAdvance: false))
        {
            // Manually advance the scanner to look for JSX text inside a matching parent element.
            if (inExpressionContext || !TagNamesAreEquivalent(
                NodeCasts.AsJsxOpeningElement(open).TagName!,
                tagName))
            {
                NextToken();
            }
            else
            {
                ScanJsxText();
            }
        }

        return FinishNode(Factory.NewJsxClosingElement(tagName), pos);
    }

    /// <summary>
    /// Parses a JSX opening element, self-closing element, or opening fragment through their shared prefix.
    /// </summary>
    internal Node ParseJsxOpeningOrSelfClosingElementOrOpeningFragment(bool inExpressionContext)
    {
        int pos = NodePos();
        ParseExpected(Kind.LessThanToken);
        if (Token == Kind.GreaterThanToken)
        {
            // Scan the first child token immediately so ParseJsxChildren observes the parser token state.
            ScanJsxText();
            return FinishNode(Factory.NewJsxOpeningFragment(), pos);
        }

        Node tagName = ParseJsxElementName();
        NodeList? typeArguments = null;
        if ((ContextFlags & NodeFlags.JavaScriptFile) == 0)
        {
            typeArguments = JsxDependencies.ParseTypeArguments(this);
        }

        Node attributes = ParseJsxAttributes();
        Node result;
        if (Token == Kind.GreaterThanToken)
        {
            // Scan immediately following text with JSX scanning to avoid ordinary-token diagnostics on illegal text characters.
            ScanJsxText();
            result = Factory.NewJsxOpeningElement(tagName, typeArguments, attributes);
        }
        else
        {
            ParseExpected(Kind.SlashToken);
            if (ParseExpectedWithoutAdvancing(Kind.GreaterThanToken))
            {
                if (inExpressionContext)
                {
                    NextToken();
                }
                else
                {
                    ScanJsxText();
                }
            }

            result = Factory.NewJsxSelfClosingElement(tagName, typeArguments, attributes);
        }

        return FinishNode(result, pos);
    }

    /// <summary>
    /// Parses a JSX element name, including namespaced names, 'this', and dotted property accesses.
    /// </summary>
    internal Node ParseJsxElementName()
    {
        int pos = NodePos();
        Node initialExpression = ParseJsxTagName();
        if (AstHelpers.IsJsxNamespacedName(initialExpression))
        {
            // `a:b.c` is invalid JSX; leave the dot available for attribute-level diagnostics.
            return initialExpression;
        }

        Node expression = initialExpression;
        while (ParseOptional(Kind.DotToken))
        {
            Node name = JsxDependencies.ParseRightSideOfDot(
                this,
                true /*allowIdentifierNames*/,
                false /*allowPrivateIdentifiers*/,
                false /*allowUnicodeEscapeSequenceInIdentifierName*/);
            expression = FinishNode(
                Factory.NewPropertyAccessExpression(expression, null, name, NodeFlags.None),
                pos);
        }

        return expression;
    }

    /// <summary>
    /// Parses the initial JSX tag name, including namespaced names and the special 'this' keyword.
    /// </summary>
    internal Node ParseJsxTagName()
    {
        int pos = NodePos();
        ScanJsxIdentifier();
        bool isThis = Token == Kind.ThisKeyword;
        Node tagName = ParseJsxIdentifierName();
        if (ParseOptional(Kind.ColonToken))
        {
            ScanJsxIdentifier();
            Node name = ParseJsxIdentifierName();
            return FinishNode(Factory.NewJsxNamespacedName(tagName, name), pos);
        }

        if (isThis)
        {
            Node result = Factory.NewKeywordExpression(Kind.ThisKeyword);
            return FinishNode(result, pos);
        }

        return tagName;
    }

    /// <summary>
    /// Parses a JSX identifier name, consuming an invalid private identifier into a missing identifier.
    /// </summary>
    internal Node ParseJsxIdentifierName()
    {
        if (Token == Kind.PrivateIdentifier)
        {
            ParseErrorAtCurrentToken(DiagnosticMessages.IdentifierExpected);
            NextToken();
            return CreateMissingIdentifier();
        }

        return ParseIdentifierNameErrorOnUnicodeEscapeSequence();
    }

    /// <summary>Parses the complete JSX attribute list in source order.</summary>
    internal Node ParseJsxAttributes()
    {
        int pos = NodePos();
        NodeList properties = ParseJsxAttributeList();
        return FinishNode(Factory.NewJsxAttributes(properties), pos);
    }

    /// <summary>Parses one JSX spread attribute or ordinary attribute.</summary>
    internal Node ParseJsxAttribute()
    {
        if (Token == Kind.OpenBraceToken)
        {
            return ParseJsxSpreadAttribute();
        }

        int pos = NodePos();
        Node name = ParseJsxAttributeName();
        Node? initializer = ParseJsxAttributeValue();
        return FinishNode(Factory.NewJsxAttribute(name, initializer), pos);
    }

    /// <summary>Parses a brace-and-dotdotdot JSX spread attribute using the expression dependency.</summary>
    internal Node ParseJsxSpreadAttribute()
    {
        int pos = NodePos();
        ParseExpected(Kind.OpenBraceToken);
        ParseExpected(Kind.DotDotDotToken);
        Node expression = JsxDependencies.ParseExpression(this);
        ParseExpected(Kind.CloseBraceToken);
        return FinishNode(Factory.NewJsxSpreadAttribute(expression), pos);
    }

    /// <summary>Parses an identifier or namespaced JSX attribute name.</summary>
    internal Node ParseJsxAttributeName()
    {
        int pos = NodePos();
        ScanJsxIdentifier();
        Node attrName = ParseJsxIdentifierName();
        if (ParseOptional(Kind.ColonToken))
        {
            ScanJsxIdentifier();
            Node name = ParseJsxIdentifierName();
            return FinishNode(Factory.NewJsxNamespacedName(attrName, name), pos);
        }

        return attrName;
    }

    /// <summary>
    /// Parses an optional equals-signed string, brace expression, or nested JSX element attribute value.
    /// </summary>
    internal Node? ParseJsxAttributeValue()
    {
        if (Token == Kind.EqualsToken)
        {
            if (ScanJsxAttributeValue() == Kind.StringLiteral)
            {
                return ParseLiteralExpression();
            }

            if (Token == Kind.OpenBraceToken)
            {
                return ParseJsxExpression(true /*inExpressionContext*/);
            }

            if (Token == Kind.LessThanToken)
            {
                // An attribute value must be a single JSX value, so disable sibling-element recovery.
                return ParseJsxElementOrSelfClosingElementOrFragment(
                    inExpressionContext: true,
                    topInvalidNodePosition: -1,
                    openingTag: null,
                    mustBeUnary: true);
            }

            ParseErrorAtCurrentToken(DiagnosticMessages.XOrJSXElementExpected);
        }

        return null;
    }

    /// <summary>Parses a JSX closing fragment and resumes JSX-text scanning for child fragments.</summary>
    internal Node ParseJsxClosingFragment(bool inExpressionContext)
    {
        int pos = NodePos();
        ParseExpected(Kind.LessThanSlashToken);
        if (ParseExpectedWithDiagnostic(
            Kind.GreaterThanToken,
            DiagnosticMessages.ExpectedCorrespondingClosingTagForJSXFragment,
            shouldAdvance: false))
        {
            // Manually advance to scan JSX text inside a parent element or fragment.
            if (inExpressionContext)
            {
                NextToken();
            }
            else
            {
                ScanJsxText();
            }
        }

        return FinishNode(Factory.NewJsxClosingFragment(), pos);
    }

    private NodeList ParseJsxAttributeList()
    {
        int pos = NodePos();
        ParsingContexts saveParsingContexts = ParsingContexts;
        ParsingContexts |= ParsingContexts.JsxAttributes;
        List<Node> list = [];
        while (!IsJsxAttributeListTerminator())
        {
            if (IsJsxAttributeListElement())
            {
                list.Add(ParseJsxAttribute());
                continue;
            }

            ParseErrorAtCurrentToken(DiagnosticMessages.IdentifierExpected);
            if (IsInSomeParsingContextAfterJsxAttributeError())
            {
                break;
            }

            NextToken();
        }

        ParsingContexts = saveParsingContexts;
        return NewNodeList(new CoreTextRange(pos, NodePos()), list.ToArray());
    }

    private bool IsJsxAttributeListElement()
    {
        return ParserUtilities.TokenIsIdentifierOrKeyword(Token) || Token == Kind.OpenBraceToken;
    }

    private bool IsJsxAttributeListTerminator()
    {
        return Token == Kind.EndOfFile || Token == Kind.GreaterThanToken || Token == Kind.SlashToken;
    }

    private bool IsInSomeParsingContextAfterJsxAttributeError()
    {
        if ((ParsingContexts & ParsingContexts.JsxChildren) != ParsingContexts.None)
        {
            return true;
        }

        if ((ParsingContexts & ~ParsingContexts.JsxAttributes) != ParsingContexts.None)
        {
            throw new NotSupportedException(
                "JSX attribute list recovery inside general outer parsing contexts requires the shared list parser.");
        }

        return false;
    }

    private static bool TagNamesAreEquivalent(Node lhs, Node rhs)
    {
        if (lhs.Kind != rhs.Kind)
        {
            return false;
        }

        switch (lhs.Kind)
        {
            case Kind.Identifier:
                return string.Equals(NodeAccessors.Text(lhs), NodeAccessors.Text(rhs), StringComparison.Ordinal);
            case Kind.ThisKeyword:
                return true;
            case Kind.JsxNamespacedName:
            {
                JsxNamespacedName left = NodeCasts.AsJsxNamespacedName(lhs);
                JsxNamespacedName right = NodeCasts.AsJsxNamespacedName(rhs);
                return string.Equals(
                        NodeAccessors.Text(left.Namespace!),
                        NodeAccessors.Text(right.Namespace!),
                        StringComparison.Ordinal)
                    && string.Equals(
                        NodeAccessors.Text(left.Name!),
                        NodeAccessors.Text(right.Name!),
                        StringComparison.Ordinal);
            }
            case Kind.PropertyAccessExpression:
            {
                PropertyAccessExpression left = (PropertyAccessExpression)lhs;
                PropertyAccessExpression right = (PropertyAccessExpression)rhs;
                return string.Equals(
                        NodeAccessors.Text(left.Name!),
                        NodeAccessors.Text(right.Name!),
                        StringComparison.Ordinal)
                    && TagNamesAreEquivalent(left.Expression!, right.Expression!);
            }
            default:
                throw new InvalidOperationException("Unhandled case in TagNamesAreEquivalent");
        }
    }

    private static string GetJsxNodeTextFromSourceText(string sourceText, Node node)
    {
        if (node.Pos() == node.End() && node.Pos() >= 0 && node.Kind != Kind.EndOfFile)
        {
            return string.Empty;
        }

        int pos = ScannerClass.SkipTrivia(sourceText, node.Pos());
        byte[] bytes = ScannerUtf8.Encode(sourceText);
        return ScannerUtf8.Decode(bytes.AsSpan(pos, node.End() - pos));
    }
}
