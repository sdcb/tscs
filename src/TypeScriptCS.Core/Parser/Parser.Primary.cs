// Derived from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/parser/parser.go. Licensed under the Apache License, Version 2.0; modified for TypeScriptCS.

using TypeScriptCS.Ast;
using TypeScriptCS.Diagnostics;
using AstHelpers = TypeScriptCS.Ast.Ast;
using CoreLanguageVariant = TypeScriptCS.Core.LanguageVariant;
using ScannerClass = TypeScriptCS.Scanner.Scanner;
using ScannerUTF8 = TypeScriptCS.Scanner.ScannerUTF8;

namespace TypeScriptCS.Parser;

internal partial class Parser
{
    private BinaryExpressionParseDependencies? _primaryBinaryDependencies;
    private AssignmentExpressionParseDependencies? _primaryAssignmentDependencies;
    private ObjectLiteralParseDependencies? _primaryObjectLiteralDependencies;
    private JsxParseDependencies? _primaryJsxDependencies;

    /// <summary>
    /// Gets JSX dependencies wired to the mainline expression, type-argument, and dotted-name parsers.
    /// </summary>
    private JsxParseDependencies PrimaryJsxDependencies =>
        _primaryJsxDependencies ??= new JsxParseDependencies(
            static parser => parser.ParseExpressionWithPrimaryDependencies(),
            static parser => parser.ParseTypeArguments(),
            static (parser, allowIdentifierNames, allowPrivateIdentifiers, allowUnicodeEscapeSequenceInIdentifierName) =>
                parser.ParseRightSideOfDot(
                    allowIdentifierNames,
                    allowPrivateIdentifiers,
                    allowUnicodeEscapeSequenceInIdentifierName));

    /// <summary>
    /// Gets object-literal dependencies wired to the mainline method and accessor parsers.
    /// </summary>
    private ObjectLiteralParseDependencies PrimaryObjectLiteralDependencies =>
        _primaryObjectLiteralDependencies ??= new ObjectLiteralParseDependencies(
            static (parser, pos, jsdoc, modifiers, kind, flags) =>
                parser.ParseAccessorDeclaration(pos, jsdoc, modifiers, kind, flags),
            static (parser, pos, jsdoc, modifiers, asteriskToken, name, postfixToken, diagnosticMessage) =>
                parser.ParseMethodDeclaration(
                    pos,
                    jsdoc,
                    modifiers,
                    asteriskToken,
                    name,
                    postfixToken,
                    diagnosticMessage));

    /// <summary>
    /// Gets the binary-expression dependencies wired to the real primary/unary parser and adjacent parser slices.
    /// </summary>
    private BinaryExpressionParseDependencies PrimaryBinaryDependencies =>
        _primaryBinaryDependencies ??= new BinaryExpressionParseDependencies(
            static parser => parser.ParseUnaryExpressionOrHigher(),
            static parser => parser.ParseType(),
            static (parser, node) => parser.CheckPrimarySliceJSSyntax(node),
            static (parser, node) => parser.CheckPrimaryCommonJSModuleIndicator(node));

    /// <summary>
    /// Gets the assignment-expression dependencies wired to the real mainline parser slices.
    /// </summary>
    private AssignmentExpressionParseDependencies PrimaryAssignmentDependencies =>
        _primaryAssignmentDependencies ??= new AssignmentExpressionParseDependencies(
            static (parser, precedence) => parser.ParseBinaryExpressionOrHigher(precedence, parser.PrimaryBinaryDependencies),
            static (parser, left, operatorToken, right, pos) => parser.MakeBinaryExpression(
                left,
                operatorToken,
                right,
                pos,
                parser.PrimaryBinaryDependencies.CheckCommonJSModuleIndicator),
            static parser => parser.NextTokenIsIdentifierOrKeywordOrLiteralOnSameLine(),
            static parser => parser.NextTokenIsIdentifier(),
            static parser => parser.IsStartOfExpression(),
            static parser => parser.IsStartOfStatement(),
            static parser => parser.ParseTypeParameters(),
            static (parser, flags, allowAmbiguity) => parser.ParsePrimaryParametersWorker(flags, allowAmbiguity),
            static (parser, returnToken, isType) => parser.ParseReturnType(returnToken, isType),
            static (parser, flags, diagnosticMessage) => parser.ParseFunctionBlock(flags, diagnosticMessage),
            static parser => parser.ParseModifiersForArrowFunction(),
            static parser => parser.CreateMissingList(),
            static list => IsMissingNodeList(list),
            static (parser, node, info) =>
            {
                _ = parser.WithJSDoc(node, info);
            },
            static (parser, node) => parser.CheckPrimarySliceJSSyntax(node));

    /// <summary>
    /// Delegates parameter-list parsing to the mainline type slice while allowing speculative
    /// parenthesized-expression parsing to fall back when an object or array literal follows an opening parenthesis.
    /// </summary>
    private NodeList? ParsePrimaryParametersWorker(ParseFlags flags, bool allowAmbiguity)
    {
        if (!allowAmbiguity && (Token == Kind.OpenBraceToken || Token == Kind.OpenBracketToken))
        {
            return null;
        }

        return ParseParametersWorker(flags, allowAmbiguity);
    }

    /// <summary>
    /// Ensures the template/type/variable hooks resolve to the real parser methods unless explicitly overridden.
    /// </summary>
    private void EnsurePrimaryIntegrationHooks()
    {
        ParseTypeHook ??= () => ParseType();
        ParseExpressionAllowInHook ??= () => ParseExpressionAllowInWithPrimaryDependencies();
        CheckJSSyntaxHook ??= CheckPrimarySliceJSSyntax;
        ParseAssignmentExpressionOrHigherHook ??= () => ParseAssignmentExpressionOrHigherWithPrimaryDependencies();
        if (ReferenceEquals(JsxDependencies, JsxParseDependencies.Default))
        {
            JsxDependencies = PrimaryJsxDependencies;
        }
    }

    /// <summary>
    /// Parses a comma-separated expression using the mainline assignment parser and primary dependencies.
    /// </summary>
    internal Node ParseExpressionWithPrimaryDependencies()
    {
        EnsurePrimaryIntegrationHooks();
        if (Token == Kind.LessThanToken && LanguageVariant != CoreLanguageVariant.JSX)
        {
            return ParseExpressionStartingWithTypeAssertion();
        }

        return RejectUnintegratedDestructuringArrow(ParseExpression(PrimaryAssignmentDependencies));
    }

    /// <summary>
    /// Parses an expression while allowing the in operator using the mainline assignment parser.
    /// </summary>
    internal Node ParseExpressionAllowInWithPrimaryDependencies()
    {
        EnsurePrimaryIntegrationHooks();
        if (Token == Kind.LessThanToken && LanguageVariant != CoreLanguageVariant.JSX)
        {
            return DoInContext(
                NodeFlags.DisallowInContext,
                false,
                static parser => parser.ParseExpressionWithPrimaryDependencies());
        }

        return RejectUnintegratedDestructuringArrow(ParseExpressionAllowIn(PrimaryAssignmentDependencies));
    }

    /// <summary>
    /// Parses an assignment expression using the mainline assignment parser and primary dependencies.
    /// </summary>
    internal Node ParseAssignmentExpressionOrHigherWithPrimaryDependencies()
    {
        EnsurePrimaryIntegrationHooks();
        if (Token == Kind.LessThanToken && LanguageVariant != CoreLanguageVariant.JSX)
        {
            return ParseAssignmentExpressionStartingWithTypeAssertion();
        }

        return RejectUnintegratedDestructuringArrow(
            ParseAssignmentExpressionOrHigher(PrimaryAssignmentDependencies));
    }

    /// <summary>
    /// Fails explicitly when speculative arrow parsing fell back to a parenthesized expression
    /// because the mainline parameter slice does not yet accept destructuring parameters.
    /// </summary>
    private Node RejectUnintegratedDestructuringArrow(Node expression)
    {
        if (Token == Kind.EqualsGreaterThanToken)
        {
            throw new NotSupportedException(
                "Destructuring arrow function parameter parsing is not integrated through the mainline parameter slice.");
        }

        return expression;
    }

    /// <summary>
    /// Parses a comma expression beginning with a TypeScript type assertion while avoiding generic-arrow lookahead.
    /// </summary>
    private Node ParseExpressionStartingWithTypeAssertion()
    {
        NodeFlags saveContextFlags = ContextFlags;
        ContextFlags &= ~NodeFlags.DecoratorContext;
        int pos = NodePos();
        Node expression = ParseAssignmentExpressionOrHigherWithPrimaryDependencies();
        while (true)
        {
            Node? operatorToken = ParseOptionalToken(Kind.CommaToken);
            if (operatorToken is null)
            {
                break;
            }

            expression = MakeBinaryExpression(
                expression,
                operatorToken,
                ParseAssignmentExpressionOrHigherWithPrimaryDependencies(),
                pos,
                PrimaryBinaryDependencies.CheckCommonJSModuleIndicator);
        }

        ContextFlags = saveContextFlags;
        return expression;
    }

    /// <summary>
    /// Parses the assignment/conditional remainder after an initial type-assertion binary operand.
    /// </summary>
    private Node ParseAssignmentExpressionStartingWithTypeAssertion()
    {
        int pos = NodePos();
        Node expression = ParseBinaryExpressionOrHigher(OperatorPrecedence.Lowest, PrimaryBinaryDependencies);
        if (AstHelpers.IsLeftHandSideExpressionKind(expression.Kind)
            && AstHelpers.IsAssignmentOperator(ReScanGreaterThanToken()))
        {
            return MakeBinaryExpression(
                expression,
                ParseTokenNode(),
                ParseAssignmentExpressionOrHigherWithPrimaryDependencies(),
                pos,
                PrimaryBinaryDependencies.CheckCommonJSModuleIndicator);
        }

        Node result = ParseConditionalExpressionRest(expression, pos, true, PrimaryAssignmentDependencies);
        if (Token == Kind.EqualsGreaterThanToken)
        {
            throw new NotSupportedException(
                "Generic arrow function parsing is not integrated through the primary type-assertion fallback.");
        }

        return result;
    }

    /// <summary>
    /// Parses a primary expression in the same branch order as the upstream parser.
    /// Syntax that depends on unintegrated parser slices fails explicitly.
    /// </summary>
    internal Node ParsePrimaryExpression()
    {
        EnsurePrimaryIntegrationHooks();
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
                return ParseArrayLiteralExpression();
            case Kind.OpenBraceToken:
                return ParseObjectLiteralExpression(PrimaryObjectLiteralDependencies);
            case Kind.AsyncKeyword:
                // Async arrow functions are parsed earlier in ParseAssignmentExpressionOrHigher.
                // `async [no LineTerminator here] function` starts an async function expression; otherwise it is an identifier.
                if (!LookAhead(current => current.NextTokenIsFunctionKeywordOnSameLine()))
                {
                    break;
                }

                return ParseFunctionExpression();
            case Kind.AtToken:
                throw new NotSupportedException(
                    "Decorated expression parsing requires ParseDecoratedExpression, which is not integrated yet.");
            case Kind.ClassKeyword:
                return ParseClassExpression();
            case Kind.FunctionKeyword:
                return ParseFunctionExpression();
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
                return ParseTemplateExpression(false);
            case Kind.PrivateIdentifier:
                return ParsePrivateIdentifier();
        }

        return ParseIdentifierWithDiagnostic(DiagnosticMessages.ExpressionExpected, null);
    }

    /// <summary>
    /// Parses a parenthesized expression, preserving the upstream JSDoc decision point around FinishNode.
    /// </summary>
    internal Node ParseParenthesizedExpression()
    {
        int pos = NodePos();
        JSDocScannerInfo jsdoc = GetJSDocScannerInfo();
        ParseExpected(Kind.OpenParenToken);
        Node expression = ParseExpressionAllowInWithPrimaryDependencies();
        ParseExpected(Kind.CloseParenToken);
        Node result = FinishNode(Factory.NewParenthesizedExpression(expression), pos);
        _ = WithJSDoc(result, jsdoc);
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
                return ParseBinaryExpressionRest(
                    AstHelpers.GetBinaryOperatorPrecedence(Token),
                    updateExpression,
                    pos,
                    PrimaryBinaryDependencies);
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
            EnsurePrimaryIntegrationHooks();
            return ParseJsxElementOrSelfClosingElementOrFragment(
                inExpressionContext: true,
                topInvalidNodePosition: -1,
                openingTag: null,
                mustBeUnary: false);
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
                    EnsurePrimaryIntegrationHooks();
                    return ParseJsxElementOrSelfClosingElementOrFragment(
                        inExpressionContext: true,
                        topInvalidNodePosition: -1,
                        openingTag: null,
                        mustBeUnary: true);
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
    /// Parses a TypeScript type assertion of the form <c>&lt;Type&gt;UnaryExpression</c>.
    /// </summary>
    internal Node ParseTypeAssertion()
    {
        System.Diagnostics.Debug.Assert(
            LanguageVariant != CoreLanguageVariant.JSX,
            "Type assertions should never be parsed in JSX; they should be parsed as comparisons or JSX elements/fragments.");
        int pos = NodePos();
        ParseExpected(Kind.LessThanToken);
        Node typeNode = ParseType();
        ParseExpected(Kind.GreaterThanToken);
        Node expression = ParseSimpleUnaryExpression();
        return FinishNode(Factory.NewTypeAssertion(typeNode, expression), pos);
    }

    /// <summary>
    /// Parses a function or generator expression using the mainline signature and function-block slices.
    /// </summary>
    internal Node ParseFunctionExpression()
    {
        EnsurePrimaryIntegrationHooks();
        NodeFlags saveContextFlags = ContextFlags;
        SetContextFlags(NodeFlags.DecoratorContext, false);
        int pos = NodePos();
        JSDocScannerInfo jsdoc = GetJSDocScannerInfo();
        ModifierList? modifiers = ParseModifiers();
        ParseExpected(Kind.FunctionKeyword);
        Node? asteriskToken = ParseOptionalToken(Kind.AsteriskToken);
        bool isGenerator = asteriskToken is not null;
        bool isAsync = ModifierListHasAsync(modifiers);
        ParseFlags signatureFlags =
            (isGenerator ? ParseFlags.Yield : ParseFlags.None)
            | (isAsync ? ParseFlags.Await : ParseFlags.None);

        Node? name;
        switch (isGenerator, isAsync)
        {
            case (true, true):
                name = DoInContext(
                    NodeFlags.YieldContext | NodeFlags.AwaitContext,
                    true,
                    static parser => parser.ParseOptionalBindingIdentifier());
                break;
            case (true, false):
                name = DoInContext(
                    NodeFlags.YieldContext,
                    true,
                    static parser => parser.ParseOptionalBindingIdentifier());
                break;
            case (false, true):
                name = DoInContext(
                    NodeFlags.AwaitContext,
                    true,
                    static parser => parser.ParseOptionalBindingIdentifier());
                break;
            default:
                name = ParseOptionalBindingIdentifier();
                break;
        }

        NodeList? typeParameters = ParseTypeParameters();
        NodeList? parameters = ParseParameters(signatureFlags);
        Node? returnType = ParseReturnType(Kind.ColonToken, false /*isType*/);
        Node body = ParseFunctionBlock(signatureFlags, null /*diagnosticMessage*/);
        ContextFlags = saveContextFlags;
        Node result = FinishNode(
            Factory.NewFunctionExpression(
                modifiers,
                asteriskToken,
                name,
                typeParameters,
                parameters,
                returnType,
                null /*fullSignature*/,
                body),
            pos);
        _ = WithJSDoc(result, jsdoc);
        _ = CheckPrimarySliceJSSyntax(result);
        return result;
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
            int startPos = NodePos();
            NodeList? typeArguments = TryParseTypeArgumentsInExpression();
            if (typeArguments is not null)
            {
                if (IsTemplateStartOfTaggedTemplate())
                {
                    // A template after `super<...>` recovers as a tagged template whose tag is a `super.` access.
                    ParseErrorAtCurrentToken(DiagnosticMessages.XSuperMustBeFollowedByAnArgumentListOrMemberAccess);
                    Node name = CreateMissingIdentifierAt(startPos);
                    Node access = FinishNodeWithEnd(
                        Factory.NewPropertyAccessExpression(expression, null, name, NodeFlags.None),
                        pos,
                        startPos);
                    return ParseTaggedTemplateRest(pos, access, null, typeArguments);
                }

                ParseErrorAt(startPos, NodePos(), DiagnosticMessages.XSuperMayNotUseTypeArguments);
                expression = FinishNode(Factory.NewExpressionWithTypeArguments(expression, typeArguments), pos);
            }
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
                EnsurePrimaryIntegrationHooks();
                // Absorb type arguments into the TemplateExpression when preceded by ExpressionWithTypeArguments.
                if (questionDotToken is null && expression is ExpressionWithTypeArguments original)
                {
                    expression = ParseTaggedTemplateRest(
                        pos,
                        original.Expression!,
                        questionDotToken,
                        original.TypeArguments);
                    UnparseExpressionWithTypeArguments(original.Expression, original.TypeArguments, expression);
                }
                else
                {
                    expression = ParseTaggedTemplateRest(pos, expression, questionDotToken, null);
                }

                continue;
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
            argumentExpression = ParseExpressionAllowInWithPrimaryDependencies();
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
                    EnsurePrimaryIntegrationHooks();
                    expression = ParseTaggedTemplateRest(pos, expression, questionDotToken, typeArguments);
                    continue;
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

                Node inner = expression;
                NodeList argumentList = ParseArgumentList();
                bool isOptionalChain = questionDotToken is not null || TryReparseOptionalChain(expression);
                expression = FinishNode(
                    Factory.NewCallExpression(
                        expression,
                        questionDotToken,
                        typeArguments,
                        argumentList,
                        isOptionalChain ? NodeFlags.OptionalChain : NodeFlags.None),
                    pos);
                expression = CheckPrimarySliceJSSyntax(expression);
                expression = CheckPrimaryCommonJSModuleIndicator(expression);
                UnparseExpressionWithTypeArguments(inner, typeArguments, expression);
                continue;
            }

            if (questionDotToken is not null)
            {
                // We parsed `?.` but failed to parse a following member, element, template, or call.
                ParseErrorAtCurrentToken(DiagnosticMessages.IdentifierExpected);
                Node name = CreateMissingIdentifier();
                expression = FinishNode(
                    Factory.NewPropertyAccessExpression(expression, questionDotToken, name, NodeFlags.OptionalChain),
                    pos);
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

        NodeList? argumentList = null;
        if (Token == Kind.OpenParenToken)
        {
            argumentList = ParseArgumentList();
        }

        Node result = FinishNode(Factory.NewNewExpression(expression, typeArguments, argumentList), pos);
        _ = CheckPrimarySliceJSSyntax(result);
        UnparseExpressionWithTypeArguments(expression, typeArguments, result);
        return result;
    }

    /// <summary>
    /// Parses an array literal using the real list and assignment-expression slices.
    /// </summary>
    internal Node ParseArrayLiteralExpression()
    {
        EnsurePrimaryIntegrationHooks();
        int pos = NodePos();
        int openBracketPosition = Scanner.TokenStart();
        bool openBracketParsed = ParseExpected(Kind.OpenBracketToken);
        bool multiLine = HasPrecedingLineBreak();
        NodeList? elements = ParseDelimitedList(
            ParsingContext.ArrayLiteralMembers,
            static parser => parser.ParseArgumentOrArrayLiteralElement());
        ParseExpectedMatchingBrackets(
            Kind.OpenBracketToken,
            Kind.CloseBracketToken,
            openBracketParsed,
            openBracketPosition);
        return FinishNode(Factory.NewArrayLiteralExpression(elements, multiLine), pos);
    }

    /// <summary>
    /// Parses an argument list using the real delimited-list and assignment-expression slices.
    /// </summary>
    internal NodeList ParseArgumentList()
    {
        EnsurePrimaryIntegrationHooks();
        ParseExpected(Kind.OpenParenToken);
        NodeList result = ParseDelimitedList(
                ParsingContext.ArgumentExpressions,
                static parser => parser.ParseArgumentExpression())
            ?? throw new InvalidOperationException("ParseArgumentList did not produce a node list.");
        ParseExpected(Kind.CloseParenToken);
        return result;
    }

    /// <summary>
    /// Parses one argument expression with disallow-in and decorator contexts cleared.
    /// </summary>
    internal Node ParseArgumentExpression()
    {
        return DoInContext(
            NodeFlags.DisallowInContext | NodeFlags.DecoratorContext,
            false,
            static parser => parser.ParseArgumentOrArrayLiteralElement());
    }

    /// <summary>
    /// Parses a spread element, omitted expression, or assignment expression in an argument or array position.
    /// </summary>
    internal Node ParseArgumentOrArrayLiteralElement()
    {
        switch (Token)
        {
            case Kind.DotDotDotToken:
                return ParseSpreadElement();
            case Kind.CommaToken:
                return FinishNode(Factory.NewOmittedExpression(), NodePos());
            default:
                return ParseAssignmentExpressionOrHigherWithPrimaryDependencies();
        }
    }

    /// <summary>
    /// Parses a spread element and its assignment-expression operand.
    /// </summary>
    internal Node ParseSpreadElement()
    {
        int pos = NodePos();
        ParseExpected(Kind.DotDotDotToken);
        Node expression = ParseAssignmentExpressionOrHigherWithPrimaryDependencies();
        return FinishNode(Factory.NewSpreadElement(expression), pos);
    }

    /// <summary>
    /// Reports an expected closing delimiter at the current token position.
    /// </summary>
    private void ParseExpectedMatchingBrackets(
        Kind openKind,
        Kind closeKind,
        bool openParsed,
        int openPosition)
    {
        if (Token == closeKind)
        {
            NextToken();
            return;
        }

        // Current diagnostics fail explicitly before related-information recovery can be attached.
        _ = ParseExpected(closeKind);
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
    /// Speculatively parses type arguments in expression position using the real type and list slices.
    /// </summary>
    internal NodeList? TryParseTypeArgumentsInExpression()
    {
        // Type arguments must not be parsed in JavaScript files because of ambiguity with binary operators.
        if ((ContextFlags & NodeFlags.JavaScriptFile) != 0
            || (Token != Kind.LessThanToken && Token != Kind.LessThanLessThanToken))
        {
            return null;
        }

        EnsurePrimaryIntegrationHooks();
        ParserState state = Mark();
        if (ReScanLessThanToken() == Kind.LessThanToken)
        {
            NextToken();
            NodeList? typeArguments = ParseDelimitedList(
                ParsingContext.TypeArguments,
                static parser => parser.ParseType());
            if (ReScanGreaterThanToken() == Kind.GreaterThanToken)
            {
                NextToken();
                if (CanFollowTypeArgumentsInExpression())
                {
                    return typeArguments;
                }
            }
        }

        Rewind(state);
        return null;
    }

    /// <summary>
    /// Determines whether the current token is allowed after a speculative type-argument list in an expression.
    /// </summary>
    private bool CanFollowTypeArgumentsInExpression()
    {
        switch (Token)
        {
            case Kind.OpenParenToken:
            case Kind.NoSubstitutionTemplateLiteral:
            case Kind.TemplateHead:
                return true;
            case Kind.LessThanToken:
            case Kind.GreaterThanToken:
            case Kind.PlusToken:
            case Kind.MinusToken:
                return false;
        }

        return HasPrecedingLineBreak() || IsBinaryOperator() || !IsStartOfExpression();
    }

    /// <summary>
    /// Applies checkJSSyntax rules for nodes created by the integrated expression parser.
    /// </summary>
    private Node CheckPrimarySliceJSSyntax(Node node)
    {
        if ((node.Flags & NodeFlags.JavaScriptFile) == 0
            || (node.Flags & (NodeFlags.JSDoc | NodeFlags.Reparsed)) != 0)
        {
            return node;
        }

        switch (node.Kind)
        {
            case Kind.Parameter:
                var parameter = (ParameterDeclaration)node;
                if (parameter.QuestionToken is not null
                    && (parameter.QuestionToken.Flags & NodeFlags.Reparsed) == 0
                    && parameter.QuestionToken.Kind == Kind.QuestionToken)
                {
                    ReportPrimaryJSError(
                        parameter.QuestionToken.Loc,
                        DiagnosticMessages.The0ModifierCanOnlyBeUsedInTypeScriptFiles,
                        "?");
                }

                if (parameter.Type is not null && (parameter.Type.Flags & NodeFlags.Reparsed) == 0)
                {
                    ReportPrimaryJSError(
                        parameter.Type.Loc,
                        DiagnosticMessages.TypeAnnotationsCanOnlyBeUsedInTypeScriptFiles);
                }

                if (parameter.Modifiers?.Nodes is { Length: > 0 })
                {
                    ReportPrimaryJSError(
                        parameter.Modifiers.Loc,
                        DiagnosticMessages.ParameterModifiersCanOnlyBeUsedInTypeScriptFiles);
                }

                break;
            case Kind.ArrowFunction:
                var arrow = (ArrowFunction)node;
                if (arrow.Body is null)
                {
                    ReportPrimaryJSError(
                        arrow.Loc,
                        DiagnosticMessages.SignatureDeclarationsCanOnlyBeUsedInTypeScriptFiles);
                }

                if (arrow.Type is not null && (arrow.Type.Flags & NodeFlags.Reparsed) == 0)
                {
                    ReportPrimaryJSError(
                        arrow.Type.Loc,
                        DiagnosticMessages.TypeAnnotationsCanOnlyBeUsedInTypeScriptFiles);
                }

                if (HasNonReparsedNode(arrow.TypeParameters))
                {
                    ReportPrimaryJSError(
                        arrow.TypeParameters!.Loc,
                        DiagnosticMessages.TypeParameterDeclarationsCanOnlyBeUsedInTypeScriptFiles);
                }

                CheckPrimaryJSModifiers(arrow.Modifiers);
                break;
            case Kind.NonNullExpression:
                ReportPrimaryJSError(
                    node.Loc,
                    DiagnosticMessages.NonNullAssertionsCanOnlyBeUsedInTypeScriptFiles);
                break;
            case Kind.AsExpression:
                ReportPrimaryJSError(
                    ((AsExpression)node).Type?.Loc ?? node.Loc,
                    DiagnosticMessages.TypeAssertionExpressionsCanOnlyBeUsedInTypeScriptFiles);
                break;
            case Kind.SatisfiesExpression:
                ReportPrimaryJSError(
                    ((SatisfiesExpression)node).Type?.Loc ?? node.Loc,
                    DiagnosticMessages.TypeSatisfactionExpressionsCanOnlyBeUsedInTypeScriptFiles);
                break;
            case Kind.CallExpression:
                CheckPrimaryJSTypeArguments(((CallExpression)node).TypeArguments);
                break;
            case Kind.NewExpression:
                CheckPrimaryJSTypeArguments(((NewExpression)node).TypeArguments);
                break;
            case Kind.ExpressionWithTypeArguments:
                CheckPrimaryJSTypeArguments(((ExpressionWithTypeArguments)node).TypeArguments);
                break;
            case Kind.TaggedTemplateExpression:
                CheckPrimaryJSTypeArguments(((TaggedTemplateExpression)node).TypeArguments);
                break;
        }

        return node;
    }

    /// <summary>
    /// Checks for non-matching optional-chain/module-indicator state in JavaScript files.
    /// </summary>
    private Node CheckPrimaryCommonJSModuleIndicator(Node node)
    {
        if (CommonJSModuleIndicator is not null
            || (node.Flags & NodeFlags.JavaScriptFile) == 0)
        {
            return node;
        }

        throw new NotSupportedException(
            "CheckCommonJSModuleIndicator is not integrated yet for JavaScript files.");
    }

    /// <summary>
    /// Reports one JavaScript-only syntax diagnostic with leading trivia skipped.
    /// </summary>
    private void ReportPrimaryJSError(
        TypeScriptCS.Core.TextRange loc,
        Message message,
        params object?[] args)
    {
        ParseErrorAtRange(
            new TypeScriptCS.Core.TextRange(ScannerClass.SkipTrivia(SourceText, loc.Pos), loc.End),
            message,
            args);
    }

    /// <summary>
    /// Checks whether a node list contains at least one non-reparsed node.
    /// </summary>
    private static bool HasNonReparsedNode(NodeList? list)
    {
        if (list?.Nodes is not null)
        {
            foreach (Node item in list.Nodes)
            {
                if ((item.Flags & NodeFlags.Reparsed) == 0)
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// Reports TypeScript-only type arguments used in a JavaScript expression.
    /// </summary>
    private void CheckPrimaryJSTypeArguments(NodeList? typeArguments)
    {
        if (HasNonReparsedNode(typeArguments))
        {
            ReportPrimaryJSError(
                typeArguments!.Loc,
                DiagnosticMessages.TypeArgumentsCanOnlyBeUsedInTypeScriptFiles);
        }
    }

    /// <summary>
    /// Reports TypeScript-only modifiers on an expression in a JavaScript file.
    /// </summary>
    private void CheckPrimaryJSModifiers(ModifierList? modifiers)
    {
        if (modifiers?.Nodes is null)
        {
            return;
        }

        foreach (Node modifier in modifiers.Nodes)
        {
            if ((modifier.Flags & NodeFlags.Reparsed) == 0
                && modifier.Kind != Kind.Decorator
                && (AstHelpers.ModifierToFlag(modifier.Kind) & ModifierFlags.JavaScript) == 0)
            {
                ReportPrimaryJSError(
                    modifier.Loc,
                    DiagnosticMessages.The0ModifierCanOnlyBeUsedInTypeScriptFiles,
                    ScannerClass.TokenToString(modifier.Kind));
            }
        }
    }
}
