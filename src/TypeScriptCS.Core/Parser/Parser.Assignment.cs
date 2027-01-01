// Derived from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/parser/parser.go. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated assignment, conditional, comma, yield, and arrow-expression parsing to C#, with explicit delegates for neighboring parser slices.

using System.Diagnostics;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using AstHelpers = TypeScriptCS.Ast.Ast;
using CoreLanguageVariant = TypeScriptCS.Core.LanguageVariant;

namespace TypeScriptCS.Parser;

/// <summary>
/// Supplies the neighboring parser operations required by assignment-expression parsing.
/// Every callback is required so a missing parser slice fails at construction instead of
/// producing a synthetic result.
/// </summary>
internal sealed class AssignmentExpressionParseDependencies
{
    private string? _arrowCacheSourceText;
    private readonly Dictionary<(ScriptKind ScriptKind, LanguageVariant LanguageVariant, NodeFlags ContextFlags), HashSet<int>>
        _notParenthesizedArrowPositions = [];

    /// <summary>
    /// Initializes the callback set used while parsing assignment and arrow expressions.
    /// </summary>
    internal AssignmentExpressionParseDependencies(
        Func<Parser, OperatorPrecedence, Node> parseBinaryExpressionOrHigher,
        Func<Parser, Node, Node, Node, int, Node> makeBinaryExpression,
        Func<Parser, bool> nextTokenIsIdentifierOrKeywordOrLiteralOnSameLine,
        Func<Parser, bool> nextTokenIsIdentifier,
        Func<Parser, bool> isStartOfExpression,
        Func<Parser, bool> isStartOfStatement,
        Func<Parser, NodeList?> parseTypeParameters,
        Func<Parser, ParseFlags, bool, NodeList?> parseParametersWorker,
        Func<Parser, Kind, bool, Node?> parseReturnType,
        Func<Parser, ParseFlags, Message?, Node> parseFunctionBlock,
        Func<Parser, ModifierList?> parseModifiersForArrowFunction,
        Func<Parser, NodeList> createMissingList,
        Func<NodeList?, bool> isMissingNodeList,
        Action<Parser, Node, JSDocScannerInfo> withJSDoc,
        Func<Parser, Node, Node> checkJSSyntax)
    {
        ArgumentNullException.ThrowIfNull(parseBinaryExpressionOrHigher);
        ArgumentNullException.ThrowIfNull(makeBinaryExpression);
        ArgumentNullException.ThrowIfNull(nextTokenIsIdentifierOrKeywordOrLiteralOnSameLine);
        ArgumentNullException.ThrowIfNull(nextTokenIsIdentifier);
        ArgumentNullException.ThrowIfNull(isStartOfExpression);
        ArgumentNullException.ThrowIfNull(isStartOfStatement);
        ArgumentNullException.ThrowIfNull(parseTypeParameters);
        ArgumentNullException.ThrowIfNull(parseParametersWorker);
        ArgumentNullException.ThrowIfNull(parseReturnType);
        ArgumentNullException.ThrowIfNull(parseFunctionBlock);
        ArgumentNullException.ThrowIfNull(parseModifiersForArrowFunction);
        ArgumentNullException.ThrowIfNull(createMissingList);
        ArgumentNullException.ThrowIfNull(isMissingNodeList);
        ArgumentNullException.ThrowIfNull(withJSDoc);
        ArgumentNullException.ThrowIfNull(checkJSSyntax);

        ParseBinaryExpressionOrHigher = parseBinaryExpressionOrHigher;
        MakeBinaryExpression = makeBinaryExpression;
        NextTokenIsIdentifierOrKeywordOrLiteralOnSameLine = nextTokenIsIdentifierOrKeywordOrLiteralOnSameLine;
        NextTokenIsIdentifier = nextTokenIsIdentifier;
        IsStartOfExpression = isStartOfExpression;
        IsStartOfStatement = isStartOfStatement;
        ParseTypeParameters = parseTypeParameters;
        ParseParametersWorker = parseParametersWorker;
        ParseReturnType = parseReturnType;
        ParseFunctionBlock = parseFunctionBlock;
        ParseModifiersForArrowFunction = parseModifiersForArrowFunction;
        CreateMissingList = createMissingList;
        IsMissingNodeList = isMissingNodeList;
        WithJSDoc = withJSDoc;
        CheckJSSyntax = checkJSSyntax;
    }

    /// <summary>Gets the parser for a binary expression at or above the requested precedence.</summary>
    internal Func<Parser, OperatorPrecedence, Node> ParseBinaryExpressionOrHigher { get; }

    /// <summary>Gets the factory for a finished binary expression, including its CommonJS indicator check.</summary>
    internal Func<Parser, Node, Node, Node, int, Node> MakeBinaryExpression { get; }

    /// <summary>Gets the lookahead helper used by yield-expression disambiguation.</summary>
    internal Func<Parser, bool> NextTokenIsIdentifierOrKeywordOrLiteralOnSameLine { get; }

    /// <summary>Gets the lookahead helper used by parenthesized-arrow disambiguation.</summary>
    internal Func<Parser, bool> NextTokenIsIdentifier { get; }

    /// <summary>Gets the predicate that identifies a token that can start an expression.</summary>
    internal Func<Parser, bool> IsStartOfExpression { get; }

    /// <summary>Gets the predicate that identifies a token that can start a statement.</summary>
    internal Func<Parser, bool> IsStartOfStatement { get; }

    /// <summary>Gets the parser for an optional arrow-function type-parameter list.</summary>
    internal Func<Parser, NodeList?> ParseTypeParameters { get; }

    /// <summary>Gets the parser for an arrow-function parameter list.</summary>
    internal Func<Parser, ParseFlags, bool, NodeList?> ParseParametersWorker { get; }

    /// <summary>Gets the parser for an optional arrow-function return type and its leading colon.</summary>
    internal Func<Parser, Kind, bool, Node?> ParseReturnType { get; }

    /// <summary>Gets the parser for a function body block.</summary>
    internal Func<Parser, ParseFlags, Message?, Node> ParseFunctionBlock { get; }

    /// <summary>Gets the parser for the optional async modifier on an arrow function.</summary>
    internal Func<Parser, ModifierList?> ParseModifiersForArrowFunction { get; }

    /// <summary>Gets the parser operation that creates a distinguished missing node list.</summary>
    internal Func<Parser, NodeList> CreateMissingList { get; }

    /// <summary>Gets the predicate that recognizes a distinguished missing node list.</summary>
    internal Func<NodeList?, bool> IsMissingNodeList { get; }

    /// <summary>Gets the post-finish JSDoc attachment operation.</summary>
    internal Action<Parser, Node, JSDocScannerInfo> WithJSDoc { get; }

    /// <summary>Gets the post-finish JavaScript syntax check.</summary>
    internal Func<Parser, Node, Node> CheckJSSyntax { get; }

    /// <summary>
    /// Returns whether the current source text already recorded a failed speculative arrow parse at a position.
    /// The cache resets whenever the parser source text instance changes, matching the per-parse cache lifetime upstream.
    /// </summary>
    internal bool IsNotParenthesizedArrow(
        string sourceText,
        ScriptKind scriptKind,
        LanguageVariant languageVariant,
        NodeFlags contextFlags,
        int tokenPos)
    {
        SynchronizeArrowCache(sourceText);
        return GetNotParenthesizedArrowPositions(scriptKind, languageVariant, contextFlags).Contains(tokenPos);
    }

    /// <summary>
    /// Records a failed speculative parenthesized-arrow parse at a token position.
    /// </summary>
    internal void MarkNotParenthesizedArrow(
        string sourceText,
        ScriptKind scriptKind,
        LanguageVariant languageVariant,
        NodeFlags contextFlags,
        int tokenPos)
    {
        SynchronizeArrowCache(sourceText);
        GetNotParenthesizedArrowPositions(scriptKind, languageVariant, contextFlags).Add(tokenPos);
    }

    private void SynchronizeArrowCache(string sourceText)
    {
        if (!ReferenceEquals(_arrowCacheSourceText, sourceText))
        {
            _arrowCacheSourceText = sourceText;
            _notParenthesizedArrowPositions.Clear();
        }
    }

    private HashSet<int> GetNotParenthesizedArrowPositions(
        ScriptKind scriptKind,
        LanguageVariant languageVariant,
        NodeFlags contextFlags)
    {
        var key = (scriptKind, languageVariant, contextFlags);
        if (!_notParenthesizedArrowPositions.TryGetValue(key, out HashSet<int>? positions))
        {
            positions = [];
            _notParenthesizedArrowPositions.Add(key, positions);
        }

        return positions;
    }
}

internal partial class Parser
{
    /// <summary>
    /// Parses a comma-separated expression with binary and assignment expressions at the top level.
    /// </summary>
    internal Node ParseExpression(AssignmentExpressionParseDependencies dependencies)
    {
        ArgumentNullException.ThrowIfNull(dependencies);

        // Expression[in]:
        //      AssignmentExpression[in]
        //      Expression[in] , AssignmentExpression[in]

        // Clear the decorator context while parsing an expression, as it is unambiguous in that position.
        NodeFlags saveContextFlags = ContextFlags;
        ContextFlags &= ~NodeFlags.DecoratorContext;
        int pos = NodePos();
        Node expr = ParseAssignmentExpressionOrHigher(dependencies);
        while (true)
        {
            Node? operatorToken = ParseOptionalToken(Kind.CommaToken);
            if (operatorToken is null)
            {
                break;
            }

            expr = dependencies.MakeBinaryExpression(
                this,
                expr,
                operatorToken,
                ParseAssignmentExpressionOrHigher(dependencies),
                pos);
        }

        ContextFlags = saveContextFlags;
        return expr;
    }

    /// <summary>
    /// Parses an expression while allowing the <c>in</c> operator.
    /// </summary>
    internal Node ParseExpressionAllowIn(AssignmentExpressionParseDependencies dependencies)
    {
        ArgumentNullException.ThrowIfNull(dependencies);
        return DoInContext(NodeFlags.DisallowInContext, false, p => p.ParseExpression(dependencies));
    }

    /// <summary>
    /// Parses an assignment expression, allowing a return type in a nested arrow function.
    /// </summary>
    internal Node ParseAssignmentExpressionOrHigher(AssignmentExpressionParseDependencies dependencies)
    {
        ArgumentNullException.ThrowIfNull(dependencies);
        return ParseAssignmentExpressionOrHigherWorker(true, dependencies);
    }

    /// <summary>
    /// Parses assignment, conditional, yield, and arrow expressions, optionally admitting an arrow return type.
    /// </summary>
    internal Node ParseAssignmentExpressionOrHigherWorker(
        bool allowReturnTypeInArrowFunction,
        AssignmentExpressionParseDependencies dependencies)
    {
        ArgumentNullException.ThrowIfNull(dependencies);

        // AssignmentExpression[in,yield]:
        //      1) ConditionalExpression[?in,?yield]
        //      2) LeftHandSideExpression = AssignmentExpression[?in,?yield]
        //      3) LeftHandSideExpression AssignmentOperator AssignmentExpression[?in,?yield]
        //      4) ArrowFunctionExpression[?in,?yield]
        //      5) AsyncArrowFunctionExpression[in,yield,await]
        //      6) [+Yield] YieldExpression[?In]

        if (IsYieldExpression(dependencies))
        {
            return ParseYieldExpression(dependencies);
        }

        Node? arrowExpression = TryParseParenthesizedArrowFunctionExpression(allowReturnTypeInArrowFunction, dependencies);
        if (arrowExpression is not null)
        {
            return arrowExpression;
        }

        arrowExpression = TryParseAsyncSimpleArrowFunctionExpression(allowReturnTypeInArrowFunction, dependencies);
        if (arrowExpression is not null)
        {
            return arrowExpression;
        }

        int pos = NodePos();
        JSDocScannerInfo jsdoc = GetJSDocScannerInfo();
        Node expr = dependencies.ParseBinaryExpressionOrHigher(this, OperatorPrecedence.Lowest);

        // A single unparenthesized parameter is handled after the binary operand parser returns its identifier.
        if (expr.Kind == Kind.Identifier && Token == Kind.EqualsGreaterThanToken)
        {
            return ParseSimpleArrowFunctionExpression(
                pos,
                expr,
                allowReturnTypeInArrowFunction,
                jsdoc,
                null,
                dependencies);
        }

        // Rescan so token sequences such as > and >= merge before testing for a compound assignment.
        if (AstHelpers.IsLeftHandSideExpressionKind(expr.Kind)
            && AstHelpers.IsAssignmentOperator(ReScanGreaterThanToken()))
        {
            return dependencies.MakeBinaryExpression(
                this,
                expr,
                ParseTokenNode(),
                ParseAssignmentExpressionOrHigherWorker(allowReturnTypeInArrowFunction, dependencies),
                pos);
        }

        return ParseConditionalExpressionRest(expr, pos, allowReturnTypeInArrowFunction, dependencies);
    }

    /// <summary>
    /// Determines whether the current token starts a yield expression.
    /// </summary>
    internal bool IsYieldExpression(AssignmentExpressionParseDependencies dependencies)
    {
        ArgumentNullException.ThrowIfNull(dependencies);
        if (Token == Kind.YieldKeyword)
        {
            if (InYieldContext())
            {
                return true;
            }

            // Outside a yield context, recognize yield followed on the same line by an identifier or literal.
            return LookAhead(dependencies.NextTokenIsIdentifierOrKeywordOrLiteralOnSameLine);
        }

        return false;
    }

    /// <summary>
    /// Parses a yield expression with an optional asterisk and operand.
    /// </summary>
    internal Node ParseYieldExpression(AssignmentExpressionParseDependencies dependencies)
    {
        ArgumentNullException.ThrowIfNull(dependencies);
        int pos = NodePos();
        NextToken();
        Node result;
        if (!HasPrecedingLineBreak() && (Token == Kind.AsteriskToken || dependencies.IsStartOfExpression(this)))
        {
            result = Factory.NewYieldExpression(
                ParseOptionalToken(Kind.AsteriskToken),
                ParseAssignmentExpressionOrHigher(dependencies));
        }
        else
        {
            result = Factory.NewYieldExpression(null, null);
        }

        return FinishNode(result, pos);
    }

    /// <summary>
    /// Determines whether the current token definitely starts, definitely does not start, or may start a parenthesized arrow function.
    /// </summary>
    internal Tristate IsParenthesizedArrowFunctionExpression(AssignmentExpressionParseDependencies dependencies)
    {
        ArgumentNullException.ThrowIfNull(dependencies);
        if (Token == Kind.OpenParenToken || Token == Kind.LessThanToken || Token == Kind.AsyncKeyword)
        {
            ParserState state = Mark();
            Tristate result = NextIsParenthesizedArrowFunctionExpression(dependencies);
            Rewind(state);
            return result;
        }

        if (Token == Kind.EqualsGreaterThanToken)
        {
            // Recover a standalone arrow as an arrow function expression.
            return Tristate.TSTrue;
        }

        return Tristate.TSFalse;
    }

    /// <summary>
    /// Performs the lookahead that classifies a candidate parenthesized arrow function.
    /// </summary>
    internal Tristate NextIsParenthesizedArrowFunctionExpression(AssignmentExpressionParseDependencies dependencies)
    {
        ArgumentNullException.ThrowIfNull(dependencies);
        if (Token == Kind.AsyncKeyword)
        {
            NextToken();
            if (HasPrecedingLineBreak())
            {
                return Tristate.TSFalse;
            }

            if (Token != Kind.OpenParenToken && Token != Kind.LessThanToken)
            {
                return Tristate.TSFalse;
            }
        }

        Kind first = Token;
        Kind second = NextToken();
        if (first == Kind.OpenParenToken)
        {
            if (second == Kind.CloseParenToken)
            {
                // Simple cases: "() =>", "(): ", and "() {".
                Kind third = NextToken();
                switch (third)
                {
                    case Kind.EqualsGreaterThanToken:
                    case Kind.ColonToken:
                    case Kind.OpenBraceToken:
                        return Tristate.TSTrue;
                }

                return Tristate.TSFalse;
            }

            if (second == Kind.OpenBracketToken || second == Kind.OpenBraceToken)
            {
                return Tristate.TSUnknown;
            }

            if (second == Kind.DotDotDotToken)
            {
                return Tristate.TSTrue;
            }

            if (AstHelpers.IsModifierKind(second)
                && second != Kind.AsyncKeyword
                && LookAhead(dependencies.NextTokenIsIdentifier))
            {
                if (NextToken() == Kind.AsKeyword)
                {
                    return Tristate.TSFalse;
                }

                return Tristate.TSTrue;
            }

            if (!IsIdentifier() && second != Kind.ThisKeyword)
            {
                return Tristate.TSFalse;
            }

            switch (NextToken())
            {
                case Kind.ColonToken:
                    return Tristate.TSTrue;
                case Kind.QuestionToken:
                    NextToken();
                    if (Token == Kind.ColonToken
                        || Token == Kind.CommaToken
                        || Token == Kind.EqualsToken
                        || Token == Kind.CloseParenToken)
                    {
                        return Tristate.TSTrue;
                    }

                    return Tristate.TSFalse;
                case Kind.CommaToken:
                case Kind.EqualsToken:
                case Kind.CloseParenToken:
                    return Tristate.TSUnknown;
            }

            return Tristate.TSFalse;
        }

        Debug.Assert(first == Kind.LessThanToken);
        if (!IsIdentifier() && Token != Kind.ConstKeyword)
        {
            return Tristate.TSFalse;
        }

        if (LanguageVariant == CoreLanguageVariant.JSX)
        {
            bool isArrowFunctionInJsx = LookAhead(p =>
            {
                p.ParseOptional(Kind.ConstKeyword);
                Kind third = p.NextToken();
                if (third == Kind.ExtendsKeyword)
                {
                    Kind fourth = p.NextToken();
                    switch (fourth)
                    {
                        case Kind.EqualsToken:
                        case Kind.GreaterThanToken:
                        case Kind.SlashToken:
                            return false;
                    }

                    return true;
                }

                if (third == Kind.CommaToken || third == Kind.EqualsToken)
                {
                    return true;
                }

                return false;
            });

            return isArrowFunctionInJsx ? Tristate.TSTrue : Tristate.TSFalse;
        }

        return Tristate.TSUnknown;
    }

    /// <summary>
    /// Attempts to parse a parenthesized arrow function, rewinding when ambiguity is not resolved.
    /// </summary>
    internal Node? TryParseParenthesizedArrowFunctionExpression(
        bool allowReturnTypeInArrowFunction,
        AssignmentExpressionParseDependencies dependencies)
    {
        ArgumentNullException.ThrowIfNull(dependencies);
        Tristate tristate = IsParenthesizedArrowFunctionExpression(dependencies);
        if (tristate == Tristate.TSFalse)
        {
            return null;
        }

        if (tristate == Tristate.TSTrue)
        {
            return ParseParenthesizedArrowFunctionExpression(true, true, dependencies);
        }

        ParserState state = Mark();
        Node? result = ParsePossibleParenthesizedArrowFunctionExpression(allowReturnTypeInArrowFunction, dependencies);
        if (result is null)
        {
            Rewind(state);
        }

        return result;
    }

    /// <summary>
    /// Parses a parenthesized arrow function signature and body after lookahead has rejected the definitely-not-an-arrow case.
    /// </summary>
    internal Node? ParseParenthesizedArrowFunctionExpression(
        bool allowAmbiguity,
        bool allowReturnTypeInArrowFunction,
        AssignmentExpressionParseDependencies dependencies)
    {
        ArgumentNullException.ThrowIfNull(dependencies);
        int pos = NodePos();
        JSDocScannerInfo jsdoc = GetJSDocScannerInfo();
        ModifierList? modifiers = dependencies.ParseModifiersForArrowFunction(this);
        bool isAsync = ModifierListHasAsync(modifiers);
        ParseFlags signatureFlags = isAsync ? ParseFlags.Await : ParseFlags.None;

        // Arrow functions are never generators.
        NodeList? typeParameters = dependencies.ParseTypeParameters(this);
        NodeList? parameters;
        if (!ParseExpected(Kind.OpenParenToken))
        {
            if (!allowAmbiguity)
            {
                return null;
            }

            parameters = dependencies.CreateMissingList(this);
        }
        else
        {
            if (!allowAmbiguity)
            {
                NodeList? maybeParameters = dependencies.ParseParametersWorker(this, signatureFlags, allowAmbiguity);
                if (maybeParameters is null)
                {
                    return null;
                }

                parameters = maybeParameters;
            }
            else
            {
                parameters = dependencies.ParseParametersWorker(this, signatureFlags, allowAmbiguity);
            }

            if (!ParseExpected(Kind.CloseParenToken) && !allowAmbiguity)
            {
                return null;
            }
        }

        bool hasReturnColon = Token == Kind.ColonToken;
        Node? returnType = dependencies.ParseReturnType(this, Kind.ColonToken, false);
        if (returnType is not null
            && !allowAmbiguity
            && TypeHasArrowFunctionBlockingParseError(returnType, dependencies))
        {
            return null;
        }

        // Parenthesized arrow signatures can resemble other valid expressions. Without eager
        // signature parsing, only an arrow or an opening brace can unambiguously continue here.
        Node? unwrappedType = returnType;
        while (unwrappedType is not null && unwrappedType.Kind == Kind.ParenthesizedType)
        {
            unwrappedType = ((ParenthesizedTypeNode)unwrappedType).Type;
        }

        if (!allowAmbiguity
            && Token != Kind.EqualsGreaterThanToken
            && Token != Kind.OpenBraceToken)
        {
            return null;
        }

        Kind lastToken = Token;
        Node equalsGreaterThanToken = ParseExpectedToken(Kind.EqualsGreaterThanToken);
        Node body;
        if (lastToken == Kind.EqualsGreaterThanToken || lastToken == Kind.OpenBraceToken)
        {
            body = ParseArrowFunctionExpressionBody(isAsync, allowReturnTypeInArrowFunction, dependencies);
        }
        else
        {
            body = ParseIdentifier();
        }

        // A colon terminating the true side of a conditional expression cannot also be an arrow return type.
        if (!allowReturnTypeInArrowFunction && hasReturnColon)
        {
            if (Token != Kind.ColonToken)
            {
                return null;
            }
        }

        Node result = FinishNode(
            Factory.NewArrowFunction(
                modifiers,
                typeParameters,
                parameters,
                returnType,
                null,
                equalsGreaterThanToken,
                body),
            pos);
        dependencies.WithJSDoc(this, result, jsdoc);
        dependencies.CheckJSSyntax(this, result);
        return result;
    }

    /// <summary>
    /// Determines whether a parsed return type would prevent an ambiguous expression from being an arrow function.
    /// </summary>
    private static bool TypeHasArrowFunctionBlockingParseError(
        Node? node,
        AssignmentExpressionParseDependencies dependencies)
    {
        if (node is null)
        {
            return false;
        }

        switch (node.Kind)
        {
            case Kind.TypeReference:
                return IsAssignmentNodeMissing(((TypeReferenceNode)node).TypeName);
            case Kind.FunctionType:
            case Kind.ConstructorType:
                IFunctionOrConstructorTypeNodeBase functionType = (IFunctionOrConstructorTypeNodeBase)node;
                return dependencies.IsMissingNodeList(functionType.Parameters)
                    || TypeHasArrowFunctionBlockingParseError(functionType.Type, dependencies);
            case Kind.ParenthesizedType:
                return TypeHasArrowFunctionBlockingParseError(((ParenthesizedTypeNode)node).Type, dependencies);
        }

        return false;
    }

    /// <summary>
    /// Parses an arrow function body as either a block or an assignment expression.
    /// </summary>
    internal Node ParseArrowFunctionExpressionBody(
        bool isAsync,
        bool allowReturnTypeInArrowFunction,
        AssignmentExpressionParseDependencies dependencies)
    {
        ArgumentNullException.ThrowIfNull(dependencies);
        if (Token == Kind.OpenBraceToken)
        {
            return dependencies.ParseFunctionBlock(this, isAsync ? ParseFlags.Await : ParseFlags.None, null);
        }

        if (Token != Kind.SemicolonToken
            && Token != Kind.FunctionKeyword
            && Token != Kind.ClassKeyword
            && dependencies.IsStartOfStatement(this)
            && !IsStartOfExpressionStatement(dependencies))
        {
            return dependencies.ParseFunctionBlock(
                this,
                ParseFlags.IgnoreMissingOpenBrace | (isAsync ? ParseFlags.Await : ParseFlags.None),
                null);
        }

        NodeFlags saveContextFlags = ContextFlags;
        SetContextFlags(NodeFlags.AwaitContext, isAsync);
        SetContextFlags(NodeFlags.YieldContext, false);
        Node node = ParseAssignmentExpressionOrHigherWorker(allowReturnTypeInArrowFunction, dependencies);
        ContextFlags = saveContextFlags;
        return node;
    }

    /// <summary>
    /// Determines whether the current token can start an expression statement.
    /// </summary>
    internal bool IsStartOfExpressionStatement(AssignmentExpressionParseDependencies dependencies)
    {
        ArgumentNullException.ThrowIfNull(dependencies);
        return Token != Kind.OpenBraceToken
            && Token != Kind.FunctionKeyword
            && Token != Kind.ClassKeyword
            && Token != Kind.AtToken
            && dependencies.IsStartOfExpression(this);
    }

    /// <summary>
    /// Speculatively parses a parenthesized arrow function and caches failed token positions.
    /// </summary>
    internal Node? ParsePossibleParenthesizedArrowFunctionExpression(
        bool allowReturnTypeInArrowFunction,
        AssignmentExpressionParseDependencies dependencies)
    {
        ArgumentNullException.ThrowIfNull(dependencies);
        int tokenPos = Scanner.TokenStart();
        if (dependencies.IsNotParenthesizedArrow(SourceText, ScriptKind, LanguageVariant, ContextFlags, tokenPos))
        {
            return null;
        }

        Node? result = ParseParenthesizedArrowFunctionExpression(false, allowReturnTypeInArrowFunction, dependencies);
        if (result is null)
        {
            dependencies.MarkNotParenthesizedArrow(SourceText, ScriptKind, LanguageVariant, ContextFlags, tokenPos);
        }

        return result;
    }

    /// <summary>
    /// Attempts to parse an async arrow function with one unparenthesized binding identifier.
    /// </summary>
    internal Node? TryParseAsyncSimpleArrowFunctionExpression(
        bool allowReturnTypeInArrowFunction,
        AssignmentExpressionParseDependencies dependencies)
    {
        ArgumentNullException.ThrowIfNull(dependencies);
        if (Token == Kind.AsyncKeyword && LookAhead(p => p.NextIsUnParenthesizedAsyncArrowFunction()))
        {
            int pos = NodePos();
            JSDocScannerInfo jsdoc = GetJSDocScannerInfo();
            ModifierList? asyncModifier = dependencies.ParseModifiersForArrowFunction(this);
            Node expr = dependencies.ParseBinaryExpressionOrHigher(this, OperatorPrecedence.Lowest);
            return ParseSimpleArrowFunctionExpression(
                pos,
                expr,
                allowReturnTypeInArrowFunction,
                jsdoc,
                asyncModifier,
                dependencies);
        }

        return null;
    }

    /// <summary>
    /// Performs the lookahead for an async arrow whose single unparenthesized parameter is followed by <c>=&gt;</c>.
    /// </summary>
    internal bool NextIsUnParenthesizedAsyncArrowFunction()
    {
        if (Token == Kind.AsyncKeyword)
        {
            NextToken();
            if (HasPrecedingLineBreak() || Token == Kind.EqualsGreaterThanToken)
            {
                return false;
            }

            if (!IsIdentifier())
            {
                return false;
            }

            NextTokenWithoutCheck();
            return !HasPrecedingLineBreak() && Token == Kind.EqualsGreaterThanToken;
        }

        return false;
    }

    /// <summary>
    /// Parses a simple arrow function whose parameter is already parsed as an identifier expression.
    /// </summary>
    internal Node ParseSimpleArrowFunctionExpression(
        int pos,
        Node identifier,
        bool allowReturnTypeInArrowFunction,
        JSDocScannerInfo jsdoc,
        ModifierList? asyncModifier,
        AssignmentExpressionParseDependencies dependencies)
    {
        ArgumentNullException.ThrowIfNull(identifier);
        ArgumentNullException.ThrowIfNull(dependencies);
        Debug.Assert(Token == Kind.EqualsGreaterThanToken, "ParseSimpleArrowFunctionExpression requires an arrow token.");

        Node parameter = FinishNode(
            Factory.NewParameterDeclaration(null, null, identifier, null, null, null),
            identifier.Pos());
        NodeList parameters = NewNodeList(parameter.Loc, [parameter]);
        Node equalsGreaterThanToken = ParseExpectedToken(Kind.EqualsGreaterThanToken);
        Node body = ParseArrowFunctionExpressionBody(
            asyncModifier is not null,
            allowReturnTypeInArrowFunction,
            dependencies);
        Node result = FinishNode(
            Factory.NewArrowFunction(
                asyncModifier,
                null,
                parameters,
                null,
                null,
                equalsGreaterThanToken,
                body),
            pos);
        dependencies.WithJSDoc(this, result, jsdoc);
        return result;
    }

    /// <summary>
    /// Parses the question-mark, true branch, colon, and false branch following a conditional operand.
    /// </summary>
    internal Node ParseConditionalExpressionRest(
        Node leftOperand,
        int pos,
        bool allowReturnTypeInArrowFunction,
        AssignmentExpressionParseDependencies dependencies)
    {
        ArgumentNullException.ThrowIfNull(leftOperand);
        ArgumentNullException.ThrowIfNull(dependencies);
        Node? questionToken = ParseOptionalToken(Kind.QuestionToken);
        if (questionToken is null)
        {
            return leftOperand;
        }

        // The true branch explicitly allows 'in'; the outer context is restored before the false branch.
        NodeFlags saveContextFlags = ContextFlags;
        SetContextFlags(NodeFlags.DisallowInContext, false);
        Node trueExpression = ParseAssignmentExpressionOrHigherWorker(false, dependencies);
        ContextFlags = saveContextFlags;
        Node colonToken = ParseExpectedToken(Kind.ColonToken);
        Node falseExpression = IsAssignmentNodePresent(colonToken)
            ? ParseAssignmentExpressionOrHigherWorker(allowReturnTypeInArrowFunction, dependencies)
            : CreateMissingIdentifier();
        return FinishNode(
            Factory.NewConditionalExpression(
                leftOperand,
                questionToken,
                trueExpression,
                colonToken,
                falseExpression),
            pos);
    }

    private static bool ModifierListHasAsync(ModifierList? modifiers)
    {
        if (modifiers?.Nodes is null)
        {
            return false;
        }

        foreach (Node modifier in modifiers.Nodes)
        {
            if (modifier.Kind == Kind.AsyncKeyword)
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsAssignmentNodeMissing(Node? node)
    {
        return node is null
            || (node.Pos() == node.End() && node.Pos() >= 0 && node.Kind != Kind.EndOfFile);
    }

    private static bool IsAssignmentNodePresent(Node? node)
    {
        return !IsAssignmentNodeMissing(node);
    }
}
