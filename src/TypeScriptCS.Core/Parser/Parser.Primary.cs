// Derived from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/parser/parser.go. Licensed under the Apache License, Version 2.0; modified for TypeScriptCS.

using TypeScriptCS.Ast;
using TypeScriptCS.Diagnostics;
using CoreLanguageVariant = TypeScriptCS.Core.LanguageVariant;
using ScannerClass = TypeScriptCS.Scanner.Scanner;
using ScannerUTF8 = TypeScriptCS.Scanner.ScannerUTF8;

namespace TypeScriptCS.Parser;

internal partial class Parser
{
    /// <summary>
    /// Parses a primary expression in the same branch order as the upstream parser.
    /// Syntax that depends on unintegrated parser slices fails explicitly.
    /// </summary>
    internal Node ParsePrimaryExpression()
    {
        switch (Token)
        {
            case Kind.NoSubstitutionTemplateLiteral:
                if ((Scanner.TokenFlags() & TokenFlags.IsInvalid) != 0)
                {
                    ReScanTemplateToken(false);
                }

                return ParseLiteralExpression();
            case Kind.NumericLiteral:
            case Kind.BigIntLiteral:
            case Kind.StringLiteral:
                return ParseLiteralExpression();
            case Kind.ThisKeyword:
            case Kind.SuperKeyword:
            case Kind.NullKeyword:
            case Kind.TrueKeyword:
            case Kind.FalseKeyword:
                return ParseKeywordExpression();
            case Kind.OpenParenToken:
                return ParseParenthesizedExpression();
            case Kind.OpenBracketToken:
                throw new NotSupportedException(
                    "Array literal parsing requires ParseDelimitedList and ParseArgumentOrArrayLiteralElement, which are not integrated yet.");
            case Kind.OpenBraceToken:
                throw new NotSupportedException(
                    "Object literal parsing requires ParseDelimitedList and ParseObjectLiteralElement, which are not integrated yet.");
            case Kind.AsyncKeyword:
                // Async arrow functions are parsed earlier in ParseAssignmentExpressionOrHigher.
                // `async [no LineTerminator here] function` starts an async function expression; otherwise it is an identifier.
                if (!LookAhead(current => current.NextTokenIsFunctionKeywordOnSameLine()))
                {
                    break;
                }

                throw new NotSupportedException(
                    "Async function expression parsing requires ParseFunctionExpression, which is not integrated yet.");
            case Kind.AtToken:
                throw new NotSupportedException(
                    "Decorated expression parsing requires ParseDecoratedExpression, which is not integrated yet.");
            case Kind.ClassKeyword:
                throw new NotSupportedException(
                    "Class expression parsing requires ParseClassExpression, which is not integrated yet.");
            case Kind.FunctionKeyword:
                throw new NotSupportedException(
                    "Function expression parsing requires ParseFunctionExpression, which is not integrated yet.");
            case Kind.NewKeyword:
                return ParseNewExpressionOrNewDotTarget();
            case Kind.SlashToken:
            case Kind.SlashEqualsToken:
                if (ReScanSlashToken() == Kind.RegularExpressionLiteral)
                {
                    return ParseLiteralExpression();
                }

                break;
            case Kind.TemplateHead:
                throw new NotSupportedException(
                    "Template expression parsing requires ParseTemplateExpression, which is not integrated yet.");
            case Kind.PrivateIdentifier:
                return ParsePrivateIdentifier();
        }

        return ParseIdentifierWithDiagnostic(DiagnosticMessages.ExpressionExpected, null);
    }

    /// <summary>
    /// Parses a parenthesized expression, preserving the upstream JSDoc decision point around FinishNode.
    /// Supported inner expressions are those handled by the primary/unary slice.
    /// </summary>
    internal Node ParseParenthesizedExpression()
    {
        int pos = NodePos();
        JSDocScannerInfo jsdoc = GetJSDocScannerInfo();
        ParseExpected(Kind.OpenParenToken);
        Node expression = ParsePrimarySliceExpressionAllowIn();
        ParseExpected(Kind.CloseParenToken);
        Node result = FinishNode(Factory.NewParenthesizedExpression(expression), pos);
        if (jsdoc != JSDocScannerInfo.None)
        {
            throw new NotSupportedException(
                "Attaching JSDoc trivia to a parenthesized expression requires WithJSDoc, which is not integrated yet.");
        }

        return result;
    }

    /// <summary>
    /// Parses an UpdateExpression or unary expression, handling the exponentiation-left-operand rule.
    /// </summary>
    internal Node ParseUnaryExpressionOrHigher()
    {
        if (IsUpdateExpression())
        {
            int pos = NodePos();
            Node updateExpression = ParseUpdateExpression();
            if (Token == Kind.AsteriskAsteriskToken)
            {
                throw new NotSupportedException(
                    "Exponentiation expression parsing requires ParseBinaryExpressionRest, which is not integrated yet.");
            }

            return updateExpression;
        }

        Kind unaryOperator = Token;
        Node simpleUnaryExpression = ParseSimpleUnaryExpression();
        if (Token == Kind.AsteriskAsteriskToken)
        {
            ReportInvalidExponentiationLeftOperand(simpleUnaryExpression, unaryOperator);
        }

        return simpleUnaryExpression;
    }

    /// <summary>
    /// Parses update-expression prefixes, JSX lookahead recovery, and postfix increment or decrement.
    /// </summary>
    internal Node ParseUpdateExpression()
    {
        int pos = NodePos();
        if (Token == Kind.PlusPlusToken || Token == Kind.MinusMinusToken)
        {
            Kind @operator = Token;
            NextToken();
            return FinishNode(Factory.NewPrefixUnaryExpression(@operator, ParseLeftHandSideExpressionOrHigher()), pos);
        }

        if (LanguageVariant == CoreLanguageVariant.JSX
            && Token == Kind.LessThanToken
            && LookAhead(current => current.NextTokenIsIdentifierOrKeywordOrGreaterThan()))
        {
            throw new NotSupportedException(
                "JSX element and fragment parsing requires ParseJsxElementOrSelfClosingElementOrFragment, which is not integrated yet.");
        }

        Node expression = ParseLeftHandSideExpressionOrHigher();
        if ((Token == Kind.PlusPlusToken || Token == Kind.MinusMinusToken) && !HasPrecedingLineBreak())
        {
            Kind @operator = Token;
            NextToken();
            return FinishNode(Factory.NewPostfixUnaryExpression(expression, @operator), pos);
        }

        return expression;
    }

    /// <summary>
    /// Parses the simple-unary forms before delegating update expressions to ParseUpdateExpression.
    /// </summary>
    internal Node ParseSimpleUnaryExpression()
    {
        switch (Token)
        {
            case Kind.PlusToken:
            case Kind.MinusToken:
            case Kind.TildeToken:
            case Kind.ExclamationToken:
                return ParsePrefixUnaryExpression();
            case Kind.DeleteKeyword:
                return ParseDeleteExpression();
            case Kind.TypeOfKeyword:
                return ParseTypeOfExpression();
            case Kind.VoidKeyword:
                return ParseVoidExpression();
            case Kind.LessThanToken:
                if (LanguageVariant == CoreLanguageVariant.JSX)
                {
                    throw new NotSupportedException(
                        "JSX element and fragment parsing requires ParseJsxElementOrSelfClosingElementOrFragment, which is not integrated yet.");
                }

                return ParseTypeAssertion();
            case Kind.AwaitKeyword:
                if (IsAwaitExpression())
                {
                    return ParseAwaitExpression();
                }

                break;
        }

        return ParseUpdateExpression();
    }

    /// <summary>
    /// Parses a prefix unary operator and its recursive operand.
    /// </summary>
    internal Node ParsePrefixUnaryExpression()
    {
        int pos = NodePos();
        Kind @operator = Token;
        NextToken();
        return FinishNode(Factory.NewPrefixUnaryExpression(@operator, ParseSimpleUnaryExpression()), pos);
    }

    /// <summary>
    /// Parses a delete expression.
    /// </summary>
    internal Node ParseDeleteExpression()
    {
        int pos = NodePos();
        NextToken();
        return FinishNode(Factory.NewDeleteExpression(ParseSimpleUnaryExpression()), pos);
    }

    /// <summary>
    /// Parses a typeof expression.
    /// </summary>
    internal Node ParseTypeOfExpression()
    {
        int pos = NodePos();
        NextToken();
        return FinishNode(Factory.NewTypeOfExpression(ParseSimpleUnaryExpression()), pos);
    }

    /// <summary>
    /// Parses a void expression.
    /// </summary>
    internal Node ParseVoidExpression()
    {
        int pos = NodePos();
        NextToken();
        return FinishNode(Factory.NewVoidExpression(ParseSimpleUnaryExpression()), pos);
    }

    /// <summary>
    /// Determines whether the current await token starts an await expression.
    /// </summary>
    internal bool IsAwaitExpression()
    {
        if (Token == Kind.AwaitKeyword)
        {
            if (InAwaitContext())
            {
                return true;
            }

            // Use the same heuristic as the upstream parser for await used as an identifier.
            return LookAhead(current => current.NextTokenIsIdentifierOrKeywordOrLiteralOnSameLine());
        }

        return false;
    }

    /// <summary>
    /// Parses an await expression and its recursive operand.
    /// </summary>
    internal Node ParseAwaitExpression()
    {
        int pos = NodePos();
        NextToken();
        return FinishNode(Factory.NewAwaitExpression(ParseSimpleUnaryExpression()), pos);
    }

    /// <summary>
    /// Fails explicitly until type parsing is integrated for type assertions.
    /// </summary>
    internal Node ParseTypeAssertion()
    {
        throw new NotSupportedException(
            "Type assertion parsing requires ParseType from the type-parser slice, which is not integrated yet.");
    }

    /// <summary>
    /// Parses a left-hand-side expression including import, super, member, and call productions.
    /// </summary>
    internal Node ParseLeftHandSideExpressionOrHigher()
    {
        int pos = NodePos();
        Node expression;
        if (Token == Kind.ImportKeyword)
        {
            if (LookAhead(current => current.NextTokenIsOpenParenOrLessThan()))
            {
                // Avoid eagerly consuming import declarations as dynamic import calls.
                SourceFlags |= NodeFlags.PossiblyContainsDynamicImport;
                expression = ParseKeywordExpression();
            }
            else if (LookAhead(current => current.NextTokenIsDot()))
            {
                NextToken(); // consume import
                NextToken(); // consume dot
                expression = FinishNode(Factory.NewMetaProperty(Kind.ImportKeyword, ParseImportMetaPropertyName()), pos);
                if (IsImportPhaseMetaProperty(expression))
                {
                    if (Token == Kind.OpenParenToken || Token == Kind.LessThanToken)
                    {
                        SourceFlags |= NodeFlags.PossiblyContainsDynamicImport;
                    }
                }
                else
                {
                    SourceFlags |= NodeFlags.PossiblyContainsImportMeta;
                }
            }
            else
            {
                expression = ParseMemberExpressionOrHigher();
            }
        }
        else if (Token == Kind.SuperKeyword)
        {
            expression = ParseSuperExpression();
        }
        else
        {
            expression = ParseMemberExpressionOrHigher();
        }

        return ParseCallExpressionRest(pos, expression);
    }

    /// <summary>
    /// Advances one token and checks whether it is an opening parenthesis or less-than token.
    /// </summary>
    internal bool NextTokenIsOpenParenOrLessThan()
    {
        NextToken();
        return Token == Kind.OpenParenToken || Token == Kind.LessThanToken;
    }

    /// <summary>
    /// Advances one token and checks whether it is a dot token.
    /// </summary>
    internal bool NextTokenIsDot()
    {
        return NextToken() == Kind.DotToken;
    }

    /// <summary>
    /// Parses the identifier name following import in a meta-property expression.
    /// </summary>
    internal Node ParseImportMetaPropertyName()
    {
        switch (Token)
        {
            case Kind.DeferKeyword:
            case Kind.SourceKeyword:
                if (CurrentImportPhaseModifier() == Kind.Unknown)
                {
                    ParseErrorAtCurrentToken(DiagnosticMessages.KeywordsCannotContainEscapeCharacters);
                }

                break;
        }

        return ParseIdentifierName();
    }

    /// <summary>
    /// Parses a super expression and enforces its grammar continuation checks.
    /// </summary>
    internal Node ParseSuperExpression()
    {
        int pos = NodePos();
        Node expression = ParseKeywordExpression();
        if (Token == Kind.LessThanToken)
        {
            throw new NotSupportedException(
                "Parsing type arguments on 'super' requires TryParseTypeArgumentsInExpression and ParseType, which are not integrated yet.");
        }

        if (Token == Kind.OpenParenToken || Token == Kind.DotToken || Token == Kind.OpenBracketToken)
        {
            return expression;
        }

        // If super was seen, it must be followed by an argument list or member access.
        ParseErrorAtCurrentToken(DiagnosticMessages.XSuperMustBeFollowedByAnArgumentListOrMemberAccess);
        return FinishNode(
            Factory.NewPropertyAccessExpression(
                expression,
                null,
                ParseRightSideOfDot(
                    allowIdentifierNames: true,
                    allowPrivateIdentifiers: true,
                    allowUnicodeEscapeSequenceInIdentifierName: true),
                NodeFlags.None),
            pos);
    }

    /// <summary>
    /// Parses a member expression starting from a primary expression.
    /// </summary>
    internal Node ParseMemberExpressionOrHigher()
    {
        int pos = NodePos();
        Node expression = ParsePrimaryExpression();
        return ParseMemberExpressionRest(pos, expression, allowOptionalChain: true);
    }

    /// <summary>
    /// Parses member-access, element-access, tagged-template, non-null, and type-argument continuations.
    /// </summary>
    internal Node ParseMemberExpressionRest(int pos, Node expression, bool allowOptionalChain)
    {
        while (true)
        {
            Node? questionDotToken = null;
            bool isPropertyAccess;
            if (allowOptionalChain && IsStartOfOptionalPropertyOrElementAccessChain())
            {
                questionDotToken = ParseExpectedToken(Kind.QuestionDotToken);
                isPropertyAccess = ParserUtilities.TokenIsIdentifierOrKeyword(Token);
            }
            else
            {
                isPropertyAccess = ParseOptional(Kind.DotToken);
            }

            if (isPropertyAccess)
            {
                expression = ParsePropertyAccessExpressionRest(pos, expression, questionDotToken);
                continue;
            }

            // In a decorator context, do not parse element access; it may be a computed property name.
            if ((questionDotToken is not null || !InDecoratorContext()) && ParseOptional(Kind.OpenBracketToken))
            {
                expression = ParseElementAccessExpressionRest(pos, expression, questionDotToken);
                continue;
            }

            if (IsTemplateStartOfTaggedTemplate())
            {
                throw new NotSupportedException(
                    "Tagged template parsing requires ParseTaggedTemplateRest and ParseTemplateExpression, which are not integrated yet.");
            }

            if (questionDotToken is null)
            {
                if (Token == Kind.ExclamationToken && !HasPrecedingLineBreak())
                {
                    NextToken();
                    expression = CheckPrimarySliceJSSyntax(
                        FinishNode(Factory.NewNonNullExpression(expression, NodeFlags.None), pos));
                    continue;
                }

                NodeList? typeArguments = TryParseTypeArgumentsInExpression();
                if (typeArguments is not null)
                {
                    expression = FinishNode(Factory.NewExpressionWithTypeArguments(expression, typeArguments), pos);
                    continue;
                }
            }

            return expression;
        }
    }

    /// <summary>
    /// Determines whether the current question-dot token starts an optional property or element access chain.
    /// </summary>
    internal bool IsStartOfOptionalPropertyOrElementAccessChain()
    {
        return Token == Kind.QuestionDotToken
            && LookAhead(current => current.NextTokenIsIdentifierOrKeywordOrOpenBracketOrTemplate());
    }

    /// <summary>
    /// Advances one token and checks whether it can follow a question-dot token in an optional chain.
    /// </summary>
    internal bool NextTokenIsIdentifierOrKeywordOrOpenBracketOrTemplate()
    {
        NextToken();
        return ParserUtilities.TokenIsIdentifierOrKeyword(Token)
            || Token == Kind.OpenBracketToken
            || IsTemplateStartOfTaggedTemplate();
    }

    /// <summary>
    /// Parses the name and optional-chain flags of a property access expression.
    /// </summary>
    internal Node ParsePropertyAccessExpressionRest(int pos, Node expression, Node? questionDotToken)
    {
        Node name = ParseRightSideOfDot(
            allowIdentifierNames: true,
            allowPrivateIdentifiers: true,
            allowUnicodeEscapeSequenceInIdentifierName: true);
        bool isOptionalChain = questionDotToken is not null || TryReparseOptionalChain(expression);
        Node propertyAccess = Factory.NewPropertyAccessExpression(
            expression,
            questionDotToken,
            name,
            isOptionalChain ? NodeFlags.OptionalChain : NodeFlags.None);
        if (isOptionalChain && name.Kind == Kind.PrivateIdentifier)
        {
            ParseErrorAtRange(
                new TypeScriptCS.Core.TextRange(ScannerClass.SkipTrivia(SourceText, name.Pos()), name.End()),
                DiagnosticMessages.AnOptionalChainCannotContainPrivateIdentifiers);
        }

        if (expression is ExpressionWithTypeArguments expressionWithTypeArguments
            && expressionWithTypeArguments.TypeArguments is not null)
        {
            NodeList typeArguments = expressionWithTypeArguments.TypeArguments;
            ParseErrorAtRange(
                new TypeScriptCS.Core.TextRange(
                    typeArguments.Pos() - 1,
                    ScannerClass.SkipTrivia(SourceText, typeArguments.End()) + 1),
                DiagnosticMessages.AnInstantiationExpressionCannotBeFollowedByAPropertyAccess);
        }

        return FinishNode(propertyAccess, pos);
    }

    /// <summary>
    /// Propagates optional-chain status from an expression through a chain of non-null wrappers.
    /// </summary>
    internal bool TryReparseOptionalChain(Node node)
    {
        if ((node.Flags & NodeFlags.OptionalChain) != 0)
        {
            return true;
        }

        if (node is NonNullExpression nonNullExpression)
        {
            Node expr = nonNullExpression.Expression!;
            while (expr is NonNullExpression nested && (expr.Flags & NodeFlags.OptionalChain) == 0)
            {
                expr = nested.Expression!;
            }

            if ((expr.Flags & NodeFlags.OptionalChain) != 0)
            {
                while (node is NonNullExpression wrapper)
                {
                    node.Flags |= NodeFlags.OptionalChain;
                    node = wrapper.Expression!;
                }

                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Parses an element access expression after its opening bracket has been consumed.
    /// </summary>
    internal Node ParseElementAccessExpressionRest(int pos, Node expression, Node? questionDotToken)
    {
        Node argumentExpression = CreateMissingIdentifier();
        if (Token == Kind.CloseBracketToken)
        {
            ParseErrorAt(NodePos(), NodePos(), DiagnosticMessages.AnElementAccessExpressionShouldTakeAnArgument);
        }
        else
        {
            argumentExpression = ParsePrimarySliceExpressionAllowIn();
        }

        ParseExpected(Kind.CloseBracketToken);
        bool isOptionalChain = questionDotToken is not null || TryReparseOptionalChain(expression);
        return FinishNode(
            Factory.NewElementAccessExpression(
                expression,
                questionDotToken,
                argumentExpression,
                isOptionalChain ? NodeFlags.OptionalChain : NodeFlags.None),
            pos);
    }

    /// <summary>
    /// Parses member, optional-call, and call continuations after an initial left-hand-side expression.
    /// </summary>
    internal Node ParseCallExpressionRest(int pos, Node expression)
    {
        while (true)
        {
            expression = ParseMemberExpressionRest(pos, expression, allowOptionalChain: true);
            NodeList? typeArguments = null;
            Node? questionDotToken = ParseOptionalToken(Kind.QuestionDotToken);
            if (questionDotToken is not null)
            {
                typeArguments = TryParseTypeArgumentsInExpression();
                if (IsTemplateStartOfTaggedTemplate())
                {
                    throw new NotSupportedException(
                        "Optional tagged template parsing requires ParseTaggedTemplateRest and ParseTemplateExpression, which are not integrated yet.");
                }
            }

            if (typeArguments is not null || Token == Kind.OpenParenToken)
            {
                // Type arguments are absorbed into a call expression when preceded by ExpressionWithTypeArguments.
                if (questionDotToken is null && expression is ExpressionWithTypeArguments expressionWithTypeArguments)
                {
                    typeArguments = expressionWithTypeArguments.TypeArguments;
                    expression = expressionWithTypeArguments.Expression!;
                }

                throw new NotSupportedException(
                    "Call expression parsing requires ParseArgumentList and ParseDelimitedList, which are not integrated yet.");
            }

            if (questionDotToken is not null)
            {
                // We parsed `?.` but failed to parse a following member, element, template, or call.
                ParseErrorAtCurrentToken(DiagnosticMessages.IdentifierExpected);
            }

            break;
        }

        return expression;
    }

    /// <summary>
    /// Parses a new expression or the new.target meta-property.
    /// </summary>
    internal Node ParseNewExpressionOrNewDotTarget()
    {
        int pos = NodePos();
        ParseExpected(Kind.NewKeyword);
        if (ParseOptional(Kind.DotToken))
        {
            Node name = ParseIdentifierName();
            return FinishNode(Factory.NewMetaProperty(Kind.NewKeyword, name), pos);
        }

        int expressionPos = NodePos();
        Node expression = ParseMemberExpressionRest(
            expressionPos,
            ParsePrimaryExpression(),
            allowOptionalChain: false);
        NodeList? typeArguments = null;
        if (expression is ExpressionWithTypeArguments expressionWithTypeArguments)
        {
            typeArguments = expressionWithTypeArguments.TypeArguments;
            expression = expressionWithTypeArguments.Expression!;
        }

        if (Token == Kind.QuestionDotToken)
        {
            ParseErrorAtCurrentToken(
                DiagnosticMessages.InvalidOptionalChainFromNewExpressionDidYouMeanToCall0,
                GetTextOfNodeFromSourceText(expression));
        }

        if (Token == Kind.OpenParenToken)
        {
            throw new NotSupportedException(
                "New-expression arguments require ParseArgumentList and ParseDelimitedList, which are not integrated yet.");
        }

        Node result = FinishNode(Factory.NewNewExpression(expression, typeArguments, null), pos);
        return CheckPrimarySliceJSSyntax(result);
    }

    /// <summary>
    /// Parses simple inner expressions until binary, conditional, assignment, and comma expression support is integrated.
    /// </summary>
    private Node ParsePrimarySliceExpressionAllowIn()
    {
        Node expression = ParseUnaryExpressionOrHigher();
        if (IsExpressionContinuationToken(Token))
        {
            throw new NotSupportedException(
                $"Expression continuation token '{Token}' requires ParseExpressionAllowIn from the binary-expression parser, which is not integrated yet.");
        }

        return expression;
    }

    /// <summary>
    /// Identifies tokens that continue an expression after a unary expression has been parsed.
    /// </summary>
    private static bool IsExpressionContinuationToken(Kind token)
    {
        switch (token)
        {
            case Kind.CommaToken:
            case Kind.QuestionToken:
            case Kind.EqualsGreaterThanToken:
            case Kind.EqualsEqualsToken:
            case Kind.ExclamationEqualsToken:
            case Kind.EqualsEqualsEqualsToken:
            case Kind.ExclamationEqualsEqualsToken:
            case Kind.LessThanToken:
            case Kind.LessThanEqualsToken:
            case Kind.GreaterThanToken:
            case Kind.GreaterThanEqualsToken:
            case Kind.PlusToken:
            case Kind.MinusToken:
            case Kind.AsteriskToken:
            case Kind.AsteriskAsteriskToken:
            case Kind.SlashToken:
            case Kind.PercentToken:
            case Kind.LessThanLessThanToken:
            case Kind.GreaterThanGreaterThanToken:
            case Kind.GreaterThanGreaterThanGreaterThanToken:
            case Kind.AmpersandToken:
            case Kind.BarToken:
            case Kind.CaretToken:
            case Kind.AmpersandAmpersandToken:
            case Kind.BarBarToken:
            case Kind.QuestionQuestionToken:
            case Kind.InKeyword:
            case Kind.InstanceOfKeyword:
            case Kind.AsKeyword:
            case Kind.SatisfiesKeyword:
            case Kind.EqualsToken:
            case Kind.PlusEqualsToken:
            case Kind.MinusEqualsToken:
            case Kind.AsteriskEqualsToken:
            case Kind.AsteriskAsteriskEqualsToken:
            case Kind.SlashEqualsToken:
            case Kind.PercentEqualsToken:
            case Kind.LessThanLessThanEqualsToken:
            case Kind.GreaterThanGreaterThanEqualsToken:
            case Kind.GreaterThanGreaterThanGreaterThanEqualsToken:
            case Kind.AmpersandEqualsToken:
            case Kind.BarEqualsToken:
            case Kind.BarBarEqualsToken:
            case Kind.AmpersandAmpersandEqualsToken:
            case Kind.QuestionQuestionEqualsToken:
            case Kind.CaretEqualsToken:
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// Advances one token and checks whether it is an identifier, keyword, or literal on the same line.
    /// </summary>
    internal bool NextTokenIsIdentifierOrKeywordOrLiteralOnSameLine()
    {
        NextToken();
        return (ParserUtilities.TokenIsIdentifierOrKeyword(Token)
                || Token == Kind.NumericLiteral
                || Token == Kind.BigIntLiteral
                || Token == Kind.StringLiteral)
            && !HasPrecedingLineBreak();
    }

    /// <summary>
    /// Advances one token and checks whether it is an identifier, keyword, or greater-than token.
    /// </summary>
    internal bool NextTokenIsIdentifierOrKeywordOrGreaterThan()
    {
        NextToken();
        return ParserUtilities.TokenIsIdentifierOrKeywordOrGreaterThan(Token);
    }

    /// <summary>
    /// Determines whether a meta-property node is an import defer or import source phase property.
    /// </summary>
    private static bool IsImportPhaseMetaProperty(Node node)
    {
        return node is MetaProperty metaProperty
            && metaProperty.KeywordToken == Kind.ImportKeyword
            && metaProperty.Name is Identifier identifier
            && (identifier.Text == "defer" || identifier.Text == "source");
    }

    /// <summary>
    /// Gets the UTF-8 source text of a node without leading trivia, matching the upstream scanner helper
    /// for diagnostics produced by this parser slice.
    /// </summary>
    private string GetTextOfNodeFromSourceText(Node node)
    {
        if (node.Pos() == node.End() && node.Pos() >= 0 && node.Kind != Kind.EndOfFile)
        {
            return string.Empty;
        }

        byte[] sourceBytes = ScannerUTF8.Encode(SourceText);
        int pos = ScannerClass.SkipTrivia(SourceText, node.Pos());
        return ScannerUTF8.Decode(sourceBytes.AsSpan(pos, node.End() - pos));
    }

    /// <summary>
    /// Reserves the upstream type-argument entry point and fails explicitly until type parsing is integrated.
    /// </summary>
    internal NodeList? TryParseTypeArgumentsInExpression()
    {
        // Type arguments must not be parsed in JavaScript files because of ambiguity with binary operators.
        if ((ContextFlags & NodeFlags.JavaScriptFile) != 0
            || (Token != Kind.LessThanToken && Token != Kind.LessThanLessThanToken))
        {
            return null;
        }

        throw new NotSupportedException(
            "Speculative type-argument parsing requires ParseDelimitedList, ParseType, and ReScanGreaterThanToken handling, which are not integrated yet.");
    }

    /// <summary>
    /// Applies the relevant checkJSSyntax rules for nodes created by the primary/unary slice.
    /// </summary>
    private Node CheckPrimarySliceJSSyntax(Node node)
    {
        if ((node.Flags & NodeFlags.JavaScriptFile) == 0
            || (node.Flags & (NodeFlags.JSDoc | NodeFlags.Reparsed)) != 0)
        {
            return node;
        }

        if (node.Kind == Kind.NonNullExpression)
        {
            ParseErrorAtRange(
                new TypeScriptCS.Core.TextRange(ScannerClass.SkipTrivia(SourceText, node.Pos()), node.End()),
                DiagnosticMessages.NonNullAssertionsCanOnlyBeUsedInTypeScriptFiles);
        }

        return node;
    }
}
