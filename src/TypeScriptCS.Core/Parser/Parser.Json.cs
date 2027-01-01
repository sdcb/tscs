// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/parser/parser.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated the JSON/JSONC source-file path, literal and keyword
// expressions, object and array literal recovery, delimiter recovery, and JSON validation to
// C# for TypeScriptCS using UTF-8 byte offsets and the existing scanner and node factory.

using System.Runtime.CompilerServices;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using AstHelpers = TypeScriptCS.Ast.Ast;
using CoreLanguageVariant = TypeScriptCS.Core.LanguageVariant;
using ScannerClass = TypeScriptCS.Scanner.Scanner;

// Exact internals visibility for the standalone JSON parser verifier assembly.
[assembly: InternalsVisibleTo("JsonParserVerifier")]

namespace TypeScriptCS.Parser;

internal partial class Parser
{
    private static readonly BinaryExpressionParseDependencies JsonBinaryDependencies = new(
        static parser => parser.ParseJsonUnaryExpressionOrHigher(),
        static parser => parser.ParseType(),
        static (_, node) => node,
        static (_, node) => node);

    private readonly List<Diagnostic> _jsonParseDiagnostics = [];

    /// <summary>
    /// Parses the non-empty branch of upstream <c>parseJSONText</c>, including the shared literal
    /// expression parser, nested arrays and objects, top-level expression recovery, and EOF token.
    /// </summary>
    /// <param name="pos">The UTF-8 full-start offset of the first token.</param>
    /// <param name="statements">Receives the single source statement list.</param>
    /// <param name="eof">Receives the parsed end-of-file token.</param>
    internal void ParseNonEmptyJsonText(int pos, out NodeList statements, out Node eof)
    {
        Scanner.SetOnError(ScanJsonError);

        Node? singleExpression = null;
        List<Node>? expressions = null;
        while (Token != Kind.EndOfFile)
        {
            Node expression;
            switch (Token)
            {
                case Kind.OpenBracketToken:
                    expression = ParseJsonArrayLiteralExpression();
                    break;
                case Kind.TrueKeyword:
                case Kind.FalseKeyword:
                case Kind.NullKeyword:
                    expression = ParseJsonTokenNode();
                    break;
                case Kind.MinusToken:
                    if (LookAheadJson(static parser =>
                            parser.NextJsonToken() == Kind.NumericLiteral
                            && parser.NextJsonToken() != Kind.ColonToken))
                    {
                        expression = ParseJsonPrefixUnaryExpression();
                    }
                    else
                    {
                        expression = ParseJsonObjectLiteralExpression();
                    }

                    break;
                case Kind.NumericLiteral:
                case Kind.StringLiteral:
                    if (LookAheadJson(static parser => parser.NextJsonToken() != Kind.ColonToken))
                    {
                        expression = ParseJsonLiteralExpression();
                        break;
                    }

                    expression = ParseJsonObjectLiteralExpression();
                    break;
                default:
                    expression = ParseJsonObjectLiteralExpression();
                    break;
            }

            // Error recovery: collect multiple top-level expressions.
            if (singleExpression is not null || expressions is not null)
            {
                if (expressions is null)
                {
                    expressions = [singleExpression!, expression];
                    singleExpression = null;
                }
                else
                {
                    expressions.Add(expression);
                }
            }
            else
            {
                singleExpression = expression;
                if (Token != Kind.EndOfFile)
                {
                    JsonParseErrorAtCurrentToken(DiagnosticMessages.UnexpectedToken);
                }
            }
        }

        Node documentExpression;
        if (expressions is not null)
        {
            documentExpression = FinishNode(
                Factory.NewArrayLiteralExpression(
                    NewNodeList(new TextRange(pos, NodePos()), expressions.ToArray()),
                    multiLine: false),
                pos);
        }
        else
        {
            documentExpression = singleExpression
                ?? throw new InvalidOperationException("Non-empty JSON parsing produced no expression.");
        }

        Node statement = FinishNode(Factory.NewExpressionStatement(documentExpression), pos);
        statements = NewNodeList(new TextRange(pos, NodePos()), [statement]);
        eof = ParseJsonExpectedToken(Kind.EndOfFile);
    }

    /// <summary>Attaches the JSON syntax and validation diagnostics to the completed source file.</summary>
    /// <param name="result">The completed JSON source file.</param>
    internal void AttachJsonParseDiagnostics(SourceFile result)
    {
        if (_jsonParseDiagnostics.Count == 0)
        {
            return;
        }

        foreach (Diagnostic diagnostic in _jsonParseDiagnostics)
        {
            AttachJsonDiagnosticFile(diagnostic, result);
            _parseDiagnostics.Add(diagnostic);
        }

        result.SetDiagnostics(_parseDiagnostics.ToArray());
    }

    private static void AttachJsonDiagnosticFile(Diagnostic diagnostic, SourceFile file)
    {
        diagnostic.SetFile(file);
        Diagnostic[]? related = diagnostic.RelatedInformation();
        if (related is not null)
        {
            foreach (Diagnostic item in related)
            {
                AttachJsonDiagnosticFile(item, file);
            }
        }
    }

    private void ScanJsonError(Message message, int start, int length, params object?[]? args)
    {
        JsonParseErrorAtRange(new TextRange(start, start + length), message, args);
    }

    private Diagnostic? JsonParseErrorAt(int pos, int end, Message message, params object?[]? args)
    {
        return JsonParseErrorAtRange(new TextRange(pos, end), message, args);
    }

    private Diagnostic? JsonParseErrorAtCurrentToken(Message message, params object?[]? args)
    {
        return JsonParseErrorAtRange(Scanner.TokenRange(), message, args);
    }

    private Diagnostic? JsonParseErrorAtRange(TypeScriptCS.Core.TextRange loc, Message message, params object?[]? args)
    {
        // Do not report another error at the same position as the previous syntax error.
        Diagnostic? result = null;
        if (_jsonParseDiagnostics.Count == 0 || _jsonParseDiagnostics[^1].Pos() != loc.Pos)
        {
            result = AstHelpers.NewDiagnostic(null, loc, message, args);
            _jsonParseDiagnostics.Add(result);
        }

        HasParseError = true;
        return result;
    }

    private void AddJsonValidationDiagnostic(SourceFile sourceFile, TextRange loc, Message message)
    {
        _jsonParseDiagnostics.Add(AstHelpers.NewDiagnostic(sourceFile, loc, message));
    }

    private Kind NextJsonToken()
    {
        if (AstHelpers.IsKeyword(Token) && (Scanner.HasUnicodeEscape() || Scanner.HasExtendedUnicodeEscape()))
        {
            JsonParseErrorAtCurrentToken(DiagnosticMessages.KeywordsCannotContainEscapeCharacters);
        }

        Token = Scanner.Scan();
        return Token;
    }

    private Kind NextJsonTokenWithoutCheck()
    {
        Token = Scanner.Scan();
        return Token;
    }

    private bool LookAheadJson(Func<Parser, bool> callback)
    {
        ParserState state = Mark();
        int diagnosticCount = _jsonParseDiagnostics.Count;
        bool result = callback(this);
        Rewind(state);
        if (_jsonParseDiagnostics.Count > diagnosticCount)
        {
            _jsonParseDiagnostics.RemoveRange(diagnosticCount, _jsonParseDiagnostics.Count - diagnosticCount);
        }

        return result;
    }

    private bool ParseJsonOptional(Kind token)
    {
        if (Token == token)
        {
            NextJsonToken();
            return true;
        }

        return false;
    }

    private bool ParseJsonExpected(Kind kind)
    {
        if (Token == kind)
        {
            NextJsonToken();
            return true;
        }

        JsonParseErrorAtCurrentToken(DiagnosticMessages.X0Expected, ScannerClass.TokenToString(kind));
        return false;
    }

    private Node ParseJsonTokenNode()
    {
        int pos = NodePos();
        Kind kind = Token;
        NextJsonToken();
        return FinishNode(Factory.NewToken(kind), pos);
    }

    private Node? ParseJsonOptionalToken(Kind kind)
    {
        return Token == kind ? ParseJsonTokenNode() : null;
    }

    private Node ParseJsonExpectedToken(Kind kind)
    {
        Node? token = ParseJsonOptionalToken(kind);
        if (token is null)
        {
            JsonParseErrorAtCurrentToken(DiagnosticMessages.X0Expected, ScannerClass.TokenToString(kind));
            token = FinishNode(Factory.NewToken(kind), NodePos());
        }

        return token;
    }

    private static bool JsonNodeIsMissing(Node? node)
    {
        return node is null
            || node.Loc.Pos == node.Loc.End && node.Loc.Pos >= 0 && node.Kind != Kind.EndOfFile;
    }

    private void ParseJsonExpectedMatchingBrackets(
        Kind openKind,
        Kind closeKind,
        bool openParsed,
        int openPosition)
    {
        if (Token == closeKind)
        {
            NextJsonToken();
            return;
        }

        Diagnostic? lastError = JsonParseErrorAtCurrentToken(
            DiagnosticMessages.X0Expected,
            ScannerClass.TokenToString(closeKind));
        if (!openParsed || lastError is null)
        {
            return;
        }

        Diagnostic related = AstHelpers.NewDiagnostic(
            null,
            new TextRange(openPosition, openPosition),
            DiagnosticMessages.TheParserExpectedToFindA1ToMatchThe0TokenHere,
            ScannerClass.TokenToString(openKind),
            ScannerClass.TokenToString(closeKind));
        lastError.AddRelatedInfo(related);
    }

    private Node ParseJsonLiteralExpression()
    {
        int pos = NodePos();
        string text = Scanner.TokenValue();
        TokenFlags tokenFlags = Scanner.TokenFlags();
        Node result;
        switch (Token)
        {
            case Kind.StringLiteral:
                result = Factory.NewStringLiteral(text, tokenFlags);
                break;
            case Kind.NumericLiteral:
                result = Factory.NewNumericLiteral(text, tokenFlags);
                break;
            case Kind.BigIntLiteral:
                result = Factory.NewBigIntLiteral(text, tokenFlags);
                break;
            case Kind.RegularExpressionLiteral:
                result = Factory.NewRegularExpressionLiteral(text, tokenFlags);
                break;
            case Kind.NoSubstitutionTemplateLiteral:
                result = Factory.NewNoSubstitutionTemplateLiteral(text, tokenFlags);
                break;
            default:
                throw new InvalidOperationException("Unhandled case in ParseJsonLiteralExpression");
        }

        NextJsonToken();
        return FinishNode(result, pos);
    }

    private Node ParseJsonKeywordExpression()
    {
        int pos = NodePos();
        Node result = Factory.NewKeywordExpression(Token);
        NextJsonToken();
        return FinishNode(result, pos);
    }

    private Node ParseJsonPrivateIdentifier()
    {
        int pos = NodePos();
        string text = Scanner.TokenValue();
        NextJsonToken();
        return FinishNode(Factory.NewPrivateIdentifier(text), pos);
    }

    private Node CreateJsonMissingIdentifier()
    {
        int pos = NodePos();
        return FinishNodeWithEnd(NewIdentifier(string.Empty), pos, pos);
    }

    private Node ParseJsonIdentifierName()
    {
        return ParseJsonIdentifierNameWithDiagnostic(null);
    }

    private Node ParseJsonIdentifierNameWithDiagnostic(Message? diagnosticMessage)
    {
        return CreateJsonIdentifierWithDiagnostic(
            ParserUtilities.TokenIsIdentifierOrKeyword(Token),
            diagnosticMessage,
            privateIdentifierDiagnosticMessage: null);
    }

    private Node ParseJsonIdentifierWithDiagnostic(
        Message? diagnosticMessage,
        Message? privateIdentifierDiagnosticMessage)
    {
        return CreateJsonIdentifierWithDiagnostic(IsIdentifier(), diagnosticMessage, privateIdentifierDiagnosticMessage);
    }

    private Node CreateJsonIdentifierWithDiagnostic(
        bool isIdentifier,
        Message? diagnosticMessage,
        Message? privateIdentifierDiagnosticMessage)
    {
        if (isIdentifier)
        {
            int pos = Scanner.HasPrecedingJSDocLeadingAsterisks() ? Scanner.TokenStart() : NodePos();
            string text = Scanner.TokenValue();
            NextJsonTokenWithoutCheck();
            return FinishNode(NewIdentifier(text), pos);
        }

        if (Token == Kind.PrivateIdentifier)
        {
            if (privateIdentifierDiagnosticMessage is not null)
            {
                JsonParseErrorAtCurrentToken(privateIdentifierDiagnosticMessage);
            }
            else
            {
                JsonParseErrorAtCurrentToken(DiagnosticMessages.PrivateIdentifiersAreNotAllowedOutsideClassBodies);
            }

            return CreateJsonIdentifierWithDiagnostic(true, null, null);
        }

        bool reportAtCurrentPosition = Token == Kind.EndOfFile;
        if (diagnosticMessage is not null)
        {
            if (reportAtCurrentPosition)
            {
                int pos = Scanner.TokenFullStart();
                JsonParseErrorAt(pos, pos, diagnosticMessage);
            }
            else
            {
                JsonParseErrorAtCurrentToken(diagnosticMessage);
            }
        }
        else if (IsReservedWord(Token))
        {
            if (reportAtCurrentPosition)
            {
                int pos = Scanner.TokenFullStart();
                JsonParseErrorAt(
                    pos,
                    pos,
                    DiagnosticMessages.IdentifierExpected0IsAReservedWordThatCannotBeUsedHere,
                    Scanner.TokenText());
            }
            else
            {
                JsonParseErrorAtCurrentToken(
                    DiagnosticMessages.IdentifierExpected0IsAReservedWordThatCannotBeUsedHere,
                    Scanner.TokenText());
            }
        }
        else if (reportAtCurrentPosition)
        {
            int pos = Scanner.TokenFullStart();
            JsonParseErrorAt(pos, pos, DiagnosticMessages.IdentifierExpected);
        }
        else
        {
            JsonParseErrorAtCurrentToken(DiagnosticMessages.IdentifierExpected);
        }

        return CreateJsonMissingIdentifier();
    }

    private Node ParseJsonArrayLiteralExpression()
    {
        int pos = NodePos();
        int openBracketPosition = Scanner.TokenStart();
        bool openBracketParsed = ParseJsonExpected(Kind.OpenBracketToken);
        bool multiLine = HasPrecedingLineBreak();
        NodeList elements = ParseJsonDelimitedList(
            ParsingContext.ArrayLiteralMembers,
            static parser => parser.ParseJsonArgumentOrArrayLiteralElement());
        ParseJsonExpectedMatchingBrackets(
            Kind.OpenBracketToken,
            Kind.CloseBracketToken,
            openBracketParsed,
            openBracketPosition);
        return FinishNode(Factory.NewArrayLiteralExpression(elements, multiLine), pos);
    }

    private Node ParseJsonArgumentOrArrayLiteralElement()
    {
        switch (Token)
        {
            case Kind.DotDotDotToken:
                return ParseJsonSpreadElement();
            case Kind.CommaToken:
                return FinishNode(Factory.NewOmittedExpression(), NodePos());
            default:
                return ParseJsonAssignmentExpressionOrHigher();
        }
    }

    private Node ParseJsonSpreadElement()
    {
        int pos = NodePos();
        ParseJsonExpected(Kind.DotDotDotToken);
        Node expression = ParseJsonAssignmentExpressionOrHigher();
        return FinishNode(Factory.NewSpreadElement(expression), pos);
    }

    private Node ParseJsonObjectLiteralExpression()
    {
        int pos = NodePos();
        int openBracePosition = Scanner.TokenStart();
        bool openBraceParsed = ParseJsonExpected(Kind.OpenBraceToken);
        bool multiLine = HasPrecedingLineBreak();
        NodeList properties = ParseJsonDelimitedList(
            ParsingContext.ObjectLiteralMembers,
            static parser => parser.ParseJsonObjectLiteralElement());
        ParseJsonExpectedMatchingBrackets(
            Kind.OpenBraceToken,
            Kind.CloseBraceToken,
            openBraceParsed,
            openBracePosition);
        return FinishNode(Factory.NewObjectLiteralExpression(properties, multiLine), pos);
    }

    private Node ParseJsonObjectLiteralElement()
    {
        int pos = NodePos();
        JSDocScannerInfo jsdoc = GetJSDocScannerInfo();
        if (ParseJsonOptional(Kind.DotDotDotToken))
        {
            Node spreadExpression = ParseJsonAssignmentExpressionOrHigher();
            Node spread = FinishNode(Factory.NewSpreadAssignment(spreadExpression), pos);
            ApplyJsonWithJSDoc(spread, jsdoc);
            return spread;
        }

        ModifierList? modifiers = ParseModifiersEx(
            allowDecorators: true,
            permitConstAsModifier: false,
            stopOnStartOfClassStaticBlock: false);
        if (ParseContextualModifier(Kind.GetKeyword) || ParseContextualModifier(Kind.SetKeyword))
        {
            throw new NotSupportedException(
                "JSONC accessor-method parsing requires the neighboring parameter and statement parser slices.");
        }

        Node? asteriskToken = ParseJsonOptionalToken(Kind.AsteriskToken);
        bool tokenIsIdentifier = IsIdentifier();
        Node name = ParseJsonPropertyName();
        Node? postfixToken = ParseJsonOptionalToken(Kind.QuestionToken);
        if (postfixToken is null)
        {
            postfixToken = ParseJsonOptionalToken(Kind.ExclamationToken);
        }

        if (asteriskToken is not null || Token == Kind.OpenParenToken || Token == Kind.LessThanToken)
        {
            throw new NotSupportedException(
                "JSONC method parsing requires the neighboring parameter and statement parser slices.");
        }

        Node node;
        bool isShorthandPropertyAssignment = tokenIsIdentifier && Token != Kind.ColonToken;
        if (isShorthandPropertyAssignment)
        {
            Node? equalsToken = ParseJsonOptionalToken(Kind.EqualsToken);
            Node? initializer = null;
            if (equalsToken is not null)
            {
                initializer = ParseJsonAssignmentExpressionOrHigher();
            }

            node = Factory.NewShorthandPropertyAssignment(
                modifiers,
                name,
                postfixToken,
                typeNode: null,
                equalsToken,
                initializer);
        }
        else
        {
            ParseJsonExpected(Kind.ColonToken);
            Node initializer = DoInContext(
                NodeFlags.DisallowInContext,
                false,
                static parser => parser.ParseJsonAssignmentExpressionOrHigher());
            node = Factory.NewPropertyAssignment(
                modifiers,
                name,
                postfixToken,
                typeNode: null,
                initializer);
        }

        FinishNode(node, pos);
        ApplyJsonWithJSDoc(node, jsdoc);
        return node;
    }

    private void ApplyJsonWithJSDoc(Node node, JSDocScannerInfo jsdoc)
    {
        _ = WithJSDoc(node, jsdoc);
    }

    private Node ParseJsonPropertyName()
    {
        bool saveHasAwaitIdentifier = StatementHasAwaitIdentifier;
        Node property = ParseJsonPropertyNameWorker(allowComputedPropertyNames: true);
        StatementHasAwaitIdentifier = saveHasAwaitIdentifier;
        return property;
    }

    private Node ParseJsonPropertyNameWorker(bool allowComputedPropertyNames)
    {
        if (Token is Kind.StringLiteral or Kind.NumericLiteral or Kind.BigIntLiteral)
        {
            return ParseJsonLiteralExpression();
        }

        if (allowComputedPropertyNames && Token == Kind.OpenBracketToken)
        {
            return ParseJsonComputedPropertyName();
        }

        if (Token == Kind.PrivateIdentifier)
        {
            return ParseJsonPrivateIdentifier();
        }

        return ParseJsonIdentifierName();
    }

    private Node ParseJsonComputedPropertyName()
    {
        int pos = NodePos();
        ParseJsonExpected(Kind.OpenBracketToken);
        Node expression = ParseJsonExpressionAllowIn();
        ParseJsonExpected(Kind.CloseBracketToken);
        return FinishNode(Factory.NewComputedPropertyName(expression), pos);
    }

    private NodeList ParseJsonDelimitedList(ParsingContext kind, Func<Parser, Node> parseElement)
    {
        int pos = NodePos();
        ParsingContexts saveParsingContexts = ParsingContexts;
        ParsingContexts |= (ParsingContexts)(1 << (int)kind);
        var list = new List<Node>(16);
        while (true)
        {
            if (IsListElement(kind, false /*inErrorRecovery*/))
            {
                int startPos = NodePos();
                Node element = parseElement(this);
                list.Add(element);
                if (ParseJsonOptional(Kind.CommaToken))
                {
                    continue;
                }

                if (IsListTerminator(kind))
                {
                    break;
                }

                ParseJsonExpected(Kind.CommaToken);
                if ((kind == ParsingContext.ObjectLiteralMembers || kind == ParsingContext.ImportAttributes)
                    && Token == Kind.SemicolonToken
                    && !HasPrecedingLineBreak())
                {
                    NextJsonToken();
                }

                if (startPos == NodePos())
                {
                    NextJsonToken();
                }

                continue;
            }

            if (IsListTerminator(kind))
            {
                break;
            }

            if (JsonAbortParsingListOrMoveToNextToken(kind))
            {
                break;
            }
        }

        ParsingContexts = saveParsingContexts;
        return NewNodeList(
            new TextRange(pos, NodePos()),
            list.Count == 0 ? null : list.ToArray());
    }

    private bool JsonAbortParsingListOrMoveToNextToken(ParsingContext kind)
    {
        JsonParsingContextErrors(kind);
        if (IsInSomeJsonParsingContext())
        {
            return true;
        }

        NextJsonToken();
        return false;
    }

    private bool IsInSomeJsonParsingContext()
    {
        if (ParsingContexts == ParsingContexts.None)
        {
            throw new InvalidOperationException("Missing JSON parsing context.");
        }

        for (int kind = 0; kind < (int)ParsingContext.Count; kind++)
        {
            if ((ParsingContexts & (ParsingContexts)(1 << kind)) != 0)
            {
                var context = (ParsingContext)kind;
                if (IsListElement(context, true /*inErrorRecovery*/) || IsListTerminator(context))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private void JsonParsingContextErrors(ParsingContext context)
    {
        switch (context)
        {
            case ParsingContext.ObjectLiteralMembers:
                JsonParseErrorAtCurrentToken(DiagnosticMessages.PropertyAssignmentExpected);
                break;
            case ParsingContext.ArrayLiteralMembers:
                JsonParseErrorAtCurrentToken(DiagnosticMessages.ExpressionOrCommaExpected);
                break;
            default:
                throw new InvalidOperationException("Unhandled JSON parsing context error");
        }
    }

    private Node ParseJsonExpressionAllowIn()
    {
        return DoInContext(
            NodeFlags.DisallowInContext,
            false,
            static parser => parser.ParseJsonExpression());
    }

    private Node ParseJsonExpression()
    {
        NodeFlags saveContextFlags = ContextFlags;
        ContextFlags &= ~NodeFlags.DecoratorContext;
        int pos = NodePos();
        Node expression = ParseJsonAssignmentExpressionOrHigher();
        while (true)
        {
            Node? operatorToken = ParseJsonOptionalToken(Kind.CommaToken);
            if (operatorToken is null)
            {
                break;
            }

            Node right = ParseJsonAssignmentExpressionOrHigher();
            expression = FinishNode(
                Factory.NewBinaryExpression(null, expression, null, operatorToken, right),
                pos);
        }

        ContextFlags = saveContextFlags;
        return expression;
    }

    private Node ParseJsonAssignmentExpressionOrHigher()
    {
        if (Token == Kind.YieldKeyword
            && (InYieldContext()
                || LookAheadJson(static parser =>
                {
                    parser.NextJsonToken();
                    return (ParserUtilities.TokenIsIdentifierOrKeyword(parser.Token)
                            || parser.Token is Kind.NumericLiteral or Kind.BigIntLiteral or Kind.StringLiteral)
                        && !parser.HasPrecedingLineBreak();
                })))
        {
            return ParseJsonYieldExpression();
        }

        int pos = NodePos();
        Node expression = ParseJsonBinaryExpressionOrHigher(OperatorPrecedence.Lowest);
        if (Token == Kind.EqualsGreaterThanToken)
        {
            throw new NotSupportedException(
                "JSONC arrow-function value parsing requires the neighboring parameter and statement parser slices.");
        }

        if (AstHelpers.IsLeftHandSideExpressionKind(expression.Kind)
            && AstHelpers.IsAssignmentOperator(ReScanGreaterThanToken()))
        {
            Node operatorToken = ParseJsonTokenNode();
            Node right = ParseJsonAssignmentExpressionOrHigher();
            return MakeJsonBinaryExpression(expression, operatorToken, right, pos);
        }

        return ParseJsonConditionalExpressionRest(expression, pos);
    }

    private Node ParseJsonYieldExpression()
    {
        int pos = NodePos();
        NextJsonToken();
        Node? asteriskToken = null;
        Node? expression = null;
        if (!HasPrecedingLineBreak() && (Token == Kind.AsteriskToken || IsStartOfExpression()))
        {
            asteriskToken = ParseJsonOptionalToken(Kind.AsteriskToken);
            expression = ParseJsonAssignmentExpressionOrHigher();
        }

        return FinishNode(Factory.NewYieldExpression(asteriskToken, expression), pos);
    }

    private Node ParseJsonConditionalExpressionRest(Node leftOperand, int pos)
    {
        Node? questionToken = ParseJsonOptionalToken(Kind.QuestionToken);
        if (questionToken is null)
        {
            return leftOperand;
        }

        NodeFlags saveContextFlags = ContextFlags;
        SetContextFlags(NodeFlags.DisallowInContext, false);
        Node trueExpression = ParseJsonAssignmentExpressionOrHigher();
        ContextFlags = saveContextFlags;
        Node colonToken = ParseJsonExpectedToken(Kind.ColonToken);
        Node falseExpression = !JsonNodeIsMissing(colonToken)
            ? ParseJsonAssignmentExpressionOrHigher()
            : CreateJsonMissingIdentifier();
        return FinishNode(
            Factory.NewConditionalExpression(
                leftOperand,
                questionToken,
                trueExpression,
                colonToken,
                falseExpression),
            pos);
    }

    private Node ParseJsonBinaryExpressionOrHigher(OperatorPrecedence precedence)
    {
        return ParseBinaryExpressionOrHigher(precedence, JsonBinaryDependencies);
    }

    private Node MakeJsonBinaryExpression(Node left, Node operatorToken, Node right, int pos)
    {
        // JSON files are not JavaScript files for CommonJS module-indicator purposes.
        return FinishNode(Factory.NewBinaryExpression(null, left, null, operatorToken, right), pos);
    }

    private Node ParseJsonUnaryExpressionOrHigher()
    {
        if (IsUpdateExpression())
        {
            int pos = NodePos();
            Node updateExpression = ParseJsonUpdateExpression();
            if (Token == Kind.AsteriskAsteriskToken)
            {
                return ParseBinaryExpressionRest(
                    AstHelpers.GetBinaryOperatorPrecedence(Token),
                    updateExpression,
                    pos,
                    JsonBinaryDependencies);
            }

            return updateExpression;
        }

        Kind unaryOperator = Token;
        Node simpleUnaryExpression = ParseJsonSimpleUnaryExpression();
        if (Token == Kind.AsteriskAsteriskToken)
        {
            ReportJsonInvalidExponentiationLeftOperand(simpleUnaryExpression, unaryOperator);
        }

        return simpleUnaryExpression;
    }

    private Node ParseJsonSimpleUnaryExpression()
    {
        switch (Token)
        {
            case Kind.PlusToken:
            case Kind.MinusToken:
            case Kind.TildeToken:
            case Kind.ExclamationToken:
                return ParseJsonPrefixUnaryExpression();
            case Kind.DeleteKeyword:
            {
                int pos = NodePos();
                NextJsonToken();
                return FinishNode(Factory.NewDeleteExpression(ParseJsonSimpleUnaryExpression()), pos);
            }
            case Kind.TypeOfKeyword:
            {
                int pos = NodePos();
                NextJsonToken();
                return FinishNode(Factory.NewTypeOfExpression(ParseJsonSimpleUnaryExpression()), pos);
            }
            case Kind.VoidKeyword:
            {
                int pos = NodePos();
                NextJsonToken();
                return FinishNode(Factory.NewVoidExpression(ParseJsonSimpleUnaryExpression()), pos);
            }
            case Kind.LessThanToken:
                if (LanguageVariant == CoreLanguageVariant.JSX)
                {
                    return ParseJsxElementOrSelfClosingElementOrFragment(
                        inExpressionContext: true,
                        topInvalidNodePosition: -1,
                        openingTag: null,
                        mustBeUnary: true);
                }

                return ParseJsonTypeAssertion();
            case Kind.AwaitKeyword:
                if (IsJsonAwaitExpression())
                {
                    int pos = NodePos();
                    NextJsonToken();
                    return FinishNode(Factory.NewAwaitExpression(ParseJsonSimpleUnaryExpression()), pos);
                }

                break;
        }

        return ParseJsonUpdateExpression();
    }

    private bool IsJsonAwaitExpression()
    {
        if (Token != Kind.AwaitKeyword)
        {
            return false;
        }

        if (InAwaitContext())
        {
            return true;
        }

        return LookAheadJson(static parser =>
        {
            parser.NextJsonToken();
            return (ParserUtilities.TokenIsIdentifierOrKeyword(parser.Token)
                    || parser.Token is Kind.NumericLiteral or Kind.BigIntLiteral or Kind.StringLiteral)
                && !parser.HasPrecedingLineBreak();
        });
    }

    private Node ParseJsonTypeAssertion()
    {
        int pos = NodePos();
        ParseJsonExpected(Kind.LessThanToken);
        Node typeNode = ParseType();
        ParseJsonExpected(Kind.GreaterThanToken);
        Node expression = ParseJsonSimpleUnaryExpression();
        return FinishNode(Factory.NewTypeAssertion(typeNode, expression), pos);
    }

    private Node ParseJsonPrefixUnaryExpression()
    {
        int pos = NodePos();
        Kind @operator = Token;
        NextJsonToken();
        return FinishNode(
            Factory.NewPrefixUnaryExpression(@operator, ParseJsonSimpleUnaryExpression()),
            pos);
    }

    private Node ParseJsonUpdateExpression()
    {
        int pos = NodePos();
        if (Token is Kind.PlusPlusToken or Kind.MinusMinusToken)
        {
            Kind @operator = Token;
            NextJsonToken();
            return FinishNode(
                Factory.NewPrefixUnaryExpression(@operator, ParseJsonLeftHandSideExpressionOrHigher()),
                pos);
        }

        if (LanguageVariant == CoreLanguageVariant.JSX
            && Token == Kind.LessThanToken
            && LookAheadJson(static parser =>
            {
                parser.NextJsonToken();
                return ParserUtilities.TokenIsIdentifierOrKeywordOrGreaterThan(parser.Token);
            }))
        {
            return ParseJsxElementOrSelfClosingElementOrFragment(
                inExpressionContext: true,
                topInvalidNodePosition: -1,
                openingTag: null,
                mustBeUnary: false);
        }

        Node expression = ParseJsonLeftHandSideExpressionOrHigher();
        if (Token is Kind.PlusPlusToken or Kind.MinusMinusToken && !HasPrecedingLineBreak())
        {
            Kind @operator = Token;
            NextJsonToken();
            return FinishNode(Factory.NewPostfixUnaryExpression(expression, @operator), pos);
        }

        return expression;
    }

    private Node ParseJsonLeftHandSideExpressionOrHigher()
    {
        int pos = NodePos();
        Node expression;
        if (Token == Kind.ImportKeyword)
        {
            if (LookAheadJson(static parser =>
                {
                    Kind next = parser.NextJsonToken();
                    return next is Kind.OpenParenToken or Kind.LessThanToken;
                }))
            {
                SourceFlags |= NodeFlags.PossiblyContainsDynamicImport;
                expression = ParseJsonKeywordExpression();
            }
            else if (LookAheadJson(static parser => parser.NextJsonToken() == Kind.DotToken))
            {
                NextJsonToken();
                NextJsonToken();
                expression = FinishNode(
                    Factory.NewMetaProperty(Kind.ImportKeyword, ParseJsonIdentifierName()),
                    pos);
                SourceFlags |= NodeFlags.PossiblyContainsImportMeta;
            }
            else
            {
                expression = ParseJsonMemberExpressionOrHigher();
            }
        }
        else if (Token == Kind.SuperKeyword)
        {
            expression = ParseSuperExpression();
        }
        else
        {
            expression = ParseJsonMemberExpressionOrHigher();
        }

        return ParseCallExpressionRest(pos, expression);
    }

    private Node ParseJsonMemberExpressionOrHigher()
    {
        int pos = NodePos();
        Node expression = ParseJsonPrimaryExpression();
        return ParseMemberExpressionRest(pos, expression, allowOptionalChain: true);
    }

    private Node ParseJsonPrimaryExpression()
    {
        switch (Token)
        {
            case Kind.NoSubstitutionTemplateLiteral:
                if ((Scanner.TokenFlags() & TokenFlags.IsInvalid) != 0)
                {
                    ReScanTemplateToken(false);
                }

                return ParseJsonLiteralExpression();
            case Kind.NumericLiteral:
            case Kind.BigIntLiteral:
            case Kind.StringLiteral:
                return ParseJsonLiteralExpression();
            case Kind.ThisKeyword:
            case Kind.SuperKeyword:
            case Kind.NullKeyword:
            case Kind.TrueKeyword:
            case Kind.FalseKeyword:
                return ParseJsonKeywordExpression();
            case Kind.OpenParenToken:
                return ParseJsonParenthesizedExpression();
            case Kind.OpenBracketToken:
                return ParseJsonArrayLiteralExpression();
            case Kind.OpenBraceToken:
                return ParseJsonObjectLiteralExpression();
            case Kind.AsyncKeyword:
                if (!LookAheadJson(static parser =>
                        parser.NextJsonToken() == Kind.FunctionKeyword && !parser.HasPrecedingLineBreak()))
                {
                    break;
                }

                throw new NotSupportedException(
                    "JSONC function-expression parsing requires the neighboring statement parser slices.");
            case Kind.AtToken:
                throw new NotSupportedException(
                    "JSONC decorated-expression parsing requires the neighboring expression parser slices.");
            case Kind.ClassKeyword:
                throw new NotSupportedException(
                    "JSONC class-expression parsing requires the neighboring class parser slices.");
            case Kind.FunctionKeyword:
                throw new NotSupportedException(
                    "JSONC function-expression parsing requires the neighboring statement parser slices.");
            case Kind.NewKeyword:
                return ParseNewExpressionOrNewDotTarget();
            case Kind.SlashToken:
            case Kind.SlashEqualsToken:
                if (ReScanSlashToken() == Kind.RegularExpressionLiteral)
                {
                    return ParseJsonLiteralExpression();
                }

                break;
            case Kind.TemplateHead:
                throw new NotSupportedException(
                    "JSONC template-expression parsing requires the neighboring template parser slice.");
            case Kind.PrivateIdentifier:
                return ParseJsonPrivateIdentifier();
        }

        return ParseJsonIdentifierWithDiagnostic(DiagnosticMessages.ExpressionExpected, null);
    }

    private Node ParseJsonParenthesizedExpression()
    {
        int pos = NodePos();
        JSDocScannerInfo jsdoc = GetJSDocScannerInfo();
        ParseJsonExpected(Kind.OpenParenToken);
        Node expression = ParseJsonExpressionAllowIn();
        ParseJsonExpected(Kind.CloseParenToken);
        Node result = FinishNode(Factory.NewParenthesizedExpression(expression), pos);
        ApplyJsonWithJSDoc(result, jsdoc);
        return result;
    }

    private void ReportJsonInvalidExponentiationLeftOperand(Node expression, Kind unaryOperator)
    {
        int pos = ScannerClass.SkipTrivia(SourceText, expression.Pos());
        int end = expression.End();
        if (expression.Kind == Kind.TypeAssertionExpression)
        {
            JsonParseErrorAt(
                pos,
                end,
                DiagnosticMessages.ATypeAssertionExpressionIsNotAllowedInTheLeftHandSideOfAnExponentiationExpressionConsiderEnclosingTheExpressionInParentheses);
        }
        else
        {
            JsonParseErrorAt(
                pos,
                end,
                DiagnosticMessages.AnUnaryExpressionWithThe0OperatorIsNotAllowedInTheLeftHandSideOfAnExponentiationExpressionConsiderEnclosingTheExpressionInParentheses,
                ScannerClass.TokenToString(unaryOperator));
        }
    }

    private static TextRange GetJsonErrorSpanForNode(Parser parser, Node node)
    {
        int pos = node.Pos();
        if (!JsonNodeIsMissing(node))
        {
            pos = ScannerClass.SkipTrivia(parser.SourceText, pos);
        }

        return new TextRange(pos, node.End());
    }

    private void ValidateJsonValue(SourceFile sourceFile, Node? valueExpression)
    {
        if (valueExpression is null)
        {
            return;
        }

        switch (valueExpression.Kind)
        {
            case Kind.TrueKeyword:
            case Kind.FalseKeyword:
            case Kind.NullKeyword:
            case Kind.NumericLiteral:
                return;
            case Kind.StringLiteral:
                if (!IsJsonDoubleQuotedString(valueExpression))
                {
                    AddJsonValidationDiagnostic(
                        sourceFile,
                        GetJsonErrorSpanForNode(this, valueExpression),
                        DiagnosticMessages.StringLiteralWithDoubleQuotesExpected);
                }

                return;
            case Kind.PrefixUnaryExpression:
                if (valueExpression is PrefixUnaryExpression prefix
                    && prefix.Operator == Kind.MinusToken
                    && prefix.Operand?.Kind == Kind.NumericLiteral)
                {
                    return;
                }

                break;
            case Kind.ObjectLiteralExpression:
                ValidateJsonObjectLiteral(sourceFile, NodeCasts.AsObjectLiteralExpression(valueExpression));
                return;
            case Kind.ArrayLiteralExpression:
                Node[]? elements = NodeCasts.AsArrayLiteralExpression(valueExpression).Elements?.Nodes;
                if (elements is not null)
                {
                    foreach (Node element in elements)
                    {
                        ValidateJsonValue(sourceFile, element);
                    }
                }

                return;
        }

        AddJsonValidationDiagnostic(
            sourceFile,
            GetJsonErrorSpanForNode(this, valueExpression),
            DiagnosticMessages.PropertyValueCanOnlyBeStringLiteralNumericLiteralTrueFalseNullObjectLiteralOrArrayLiteral);
    }

    private static bool IsJsonDoubleQuotedString(Node node)
    {
        return AstHelpers.IsStringLiteral(node)
            && (((StringLiteral)node).TokenFlags & TokenFlags.SingleQuote) == 0;
    }

    private void ValidateJsonObjectLiteral(SourceFile sourceFile, ObjectLiteralExpression node)
    {
        Node[]? properties = node.Properties?.Nodes;
        if (properties is null)
        {
            return;
        }

        foreach (Node element in properties)
        {
            if (element.Kind != Kind.PropertyAssignment)
            {
                AddJsonValidationDiagnostic(
                    sourceFile,
                    GetJsonErrorSpanForNode(this, element),
                    DiagnosticMessages.PropertyAssignmentExpected);
                continue;
            }

            PropertyAssignment property = NodeCasts.AsPropertyAssignment(element);
            if (property.Name is not null && !IsJsonDoubleQuotedString(property.Name))
            {
                AddJsonValidationDiagnostic(
                    sourceFile,
                    GetJsonErrorSpanForNode(this, property.Name),
                    DiagnosticMessages.StringLiteralWithDoubleQuotesExpected);
            }

            ValidateJsonValue(sourceFile, property.Initializer);
        }
    }
}
