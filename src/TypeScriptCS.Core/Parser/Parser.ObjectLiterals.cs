// Derived from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/parser/parser.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated array/object literal, property, spread, shorthand,
// computed-property, accessor, method, and arrow-body parsing to a C# parser partial with
// UTF-8 byte offsets and direct production parser calls.

using System.Runtime.CompilerServices;
using TypeScriptCS.Ast;
using TypeScriptCS.Diagnostics;
using AstHelpers = TypeScriptCS.Ast.Ast;

[assembly: InternalsVisibleTo("ObjectsVerifier")]

namespace TypeScriptCS.Parser;

/// <summary>
/// Supplies the expression operations used while parsing object and array literals. The expression
/// path composes the ported assignment and binary parsers with the real node factory and this
/// slice's literal parsers; function blocks, accessors, and methods call the production parser
/// methods directly.
/// </summary>
internal sealed class ObjectLiteralParseDependencies
{
    private readonly BinaryExpressionParseDependencies _binaryExpressionDependencies;
    private readonly AssignmentExpressionParseDependencies _assignmentExpressionDependencies;

    /// <summary>
    /// Initializes the object-literal expression dependencies. The optional parameters preserve
    /// source compatibility with the existing primary-parser construction call; member parsing
    /// always invokes the production accessor and method parsers directly.
    /// </summary>
    /// <param name="parseAccessorDeclaration">Obsolete forwarding placeholder retained for primary-parser construction compatibility.</param>
    /// <param name="parseMethodDeclaration">Obsolete forwarding placeholder retained for primary-parser construction compatibility.</param>
    internal ObjectLiteralParseDependencies(
        Func<Parser, int, JSDocScannerInfo, ModifierList?, Kind, ParseFlags, Node>? parseAccessorDeclaration = null,
        Func<Parser, int, JSDocScannerInfo, ModifierList?, Node?, Node?, Node?, Message?, Node>? parseMethodDeclaration = null)
    {
        _ = parseAccessorDeclaration;
        _ = parseMethodDeclaration;

        _binaryExpressionDependencies = new BinaryExpressionParseDependencies(
            static parser => parser.ParseUnaryExpressionOrHigher(),
            static parser => parser.ParseType(),
            CheckJSSyntax,
            CheckCommonJSModuleIndicator);

        _assignmentExpressionDependencies = new AssignmentExpressionParseDependencies(
            (parser, precedence) => parser.ParseBinaryExpressionOrHigher(precedence, _binaryExpressionDependencies),
            static (parser, left, operatorToken, right, pos) =>
                parser.MakeBinaryExpression(left, operatorToken, right, pos, CheckCommonJSModuleIndicator),
            static parser => parser.NextTokenIsIdentifierOrKeywordOrLiteralOnSameLine(),
            static parser => parser.NextTokenIsIdentifier(),
            static parser => parser.IsStartOfExpression(),
            static parser => parser.IsStartOfStatement(),
            static parser => parser.ParseTypeParameters(),
            ParseArrowParametersWorker,
            static (parser, returnToken, isType) => parser.ParseReturnType(returnToken, isType),
            static (parser, flags, diagnosticMessage) => parser.ParseFunctionBlock(flags, diagnosticMessage),
            static parser => parser.ParseModifiersForArrowFunction(),
            static parser => parser.CreateMissingList(),
            static list => Parser.IsMissingNodeList(list),
            static (parser, node, info) => { parser.WithJSDoc(node, info); },
            CheckJSSyntax);
    }

    /// <summary>
    /// Creates dependencies wired to the production function-block and expression parsers.
    /// </summary>
    internal static ObjectLiteralParseDependencies CreateDefault()
    {
        return new ObjectLiteralParseDependencies();
    }

    /// <summary>
    /// Parses an assignment expression through the ported assignment-expression parser.
    /// </summary>
    internal Node ParseAssignmentExpressionOrHigher(Parser parser)
    {
        ArgumentNullException.ThrowIfNull(parser);
        return parser.ParseAssignmentExpressionOrHigher(_assignmentExpressionDependencies);
    }

    /// <summary>
    /// Parses an <c>in</c>-allowing comma expression through the ported expression parser.
    /// </summary>
    internal Node ParseExpressionAllowIn(Parser parser)
    {
        ArgumentNullException.ThrowIfNull(parser);
        return parser.ParseExpressionAllowIn(_assignmentExpressionDependencies);
    }

    /// <summary>
    /// Parses arrow parameters while letting speculative parenthesized-expression parsing fall
    /// back when an object or array literal follows the opening parenthesis, matching the
    /// mainline Primary parameter adapter.
    /// </summary>
    private static NodeList? ParseArrowParametersWorker(Parser parser, ParseFlags flags, bool allowAmbiguity)
    {
        if (!allowAmbiguity && (parser.Token == Kind.OpenBraceToken || parser.Token == Kind.OpenBracketToken))
        {
            return null;
        }

        return parser.ParseParametersWorker(flags, allowAmbiguity);
    }

    /// <summary>
    /// Applies the production JavaScript syntax check used by binary and assignment expressions.
    /// </summary>
    private static Node CheckJSSyntax(Parser parser, Node node)
    {
        return parser.CheckJSSyntax(node);
    }

    /// <summary>
    /// Records the first CommonJS module indicator in a JavaScript file, following upstream order.
    /// </summary>
    private static Node CheckCommonJSModuleIndicator(Parser parser, Node node)
    {
        if (parser.CommonJSModuleIndicator is null
            && (node.Flags & NodeFlags.JavaScriptFile) != 0
            && IsCommonJSModuleIndicator(node))
        {
            if ((node.Flags & NodeFlags.JSDoc) == 0)
            {
                parser.CommonJSModuleIndicator = node;
            }
            else
            {
                parser.JSDocHasCommonJSConstruct = true;
            }
        }

        return node;
    }

    /// <summary>
    /// Determines whether a node is a CommonJS export assignment or a bare require call.
    /// </summary>
    private static bool IsCommonJSModuleIndicator(Node node)
    {
        switch (AstHelpers.GetAssignmentDeclarationKind(node))
        {
            case JSDeclarationKind.ModuleExports:
            case JSDeclarationKind.ExportsProperty:
            case JSDeclarationKind.ObjectDefinePropertyExports:
                return true;
        }

        return AstHelpers.IsRequireCall(node, requireStringLiteralLikeArgument: false);
    }
}

/// <summary>
/// Parses array and object literals, object-literal members, spread elements and assignments,
/// shorthand properties, and expression-aware computed property names while reusing the shared
/// property-name parser in Parser.Types.
/// </summary>
internal partial class Parser
{
    /// <summary>
    /// Parses a computed property name through the real mainline expression default.
    /// </summary>
    internal Node ParseComputedPropertyNameWithExpression()
    {
        return ParseComputedPropertyNameWithExpression(dependencies: null);
    }

    /// <summary>
    /// Parses a computed property name for an object-literal member. The shared
    /// <see cref="ParsePropertyName"/> owned by Parser.Types remains the entry point for all
    /// other property names; this uniquely named helper supplies expression-aware computed
    /// names without redefining the shared member.
    /// </summary>
    internal Node ParseComputedPropertyNameWithExpression(ObjectLiteralParseDependencies? dependencies)
    {
        // PropertyName [Yield]:
        //      LiteralPropertyName
        //      ComputedPropertyName[?Yield]
        int pos = NodePos();
        ParseExpected(Kind.OpenBracketToken);
        // Parse any expression, including a comma expression; the grammar checker reports
        // comma expressions where an assignment expression is required.
        Node expression = dependencies is null
            ? ParseExpressionAllowIn()
            : dependencies.ParseExpressionAllowIn(this);
        ParseExpected(Kind.CloseBracketToken);
        return FinishNode(Factory.NewComputedPropertyName(expression), pos);
    }

    /// <summary>
    /// Parses an object-literal property name, delegating ordinary names to the shared
    /// Parser.Types implementation and preserving await-identifier state for computed names.
    /// </summary>
    private Node ParseObjectLiteralPropertyName(ObjectLiteralParseDependencies? dependencies)
    {
        if (Token != Kind.OpenBracketToken)
        {
            return ParsePropertyName();
        }

        bool saveHasAwaitIdentifier = StatementHasAwaitIdentifier;
        Node property = ParseComputedPropertyNameWithExpression(dependencies);
        StatementHasAwaitIdentifier = saveHasAwaitIdentifier;
        return property;
    }

    /// <summary>
    /// Parses one array-literal element with the supplied object-literal expression dependencies.
    /// </summary>
    internal Node ParseArgumentOrArrayLiteralElement(ObjectLiteralParseDependencies dependencies)
    {
        ArgumentNullException.ThrowIfNull(dependencies);
        return ParseArgumentOrArrayLiteralElementCore(dependencies);
    }

    /// <summary>
    /// Implements array-literal element parsing for the explicit dependency path.
    /// </summary>
    private Node ParseArgumentOrArrayLiteralElementCore(ObjectLiteralParseDependencies dependencies)
    {
        switch (Token)
        {
            case Kind.DotDotDotToken:
                return ParseSpreadElementCore(dependencies);
            case Kind.CommaToken:
                return FinishNode(Factory.NewOmittedExpression(), NodePos());
        }

        return dependencies.ParseAssignmentExpressionOrHigher(this);
    }

    /// <summary>
    /// Parses a spread element using the supplied object-literal expression dependencies.
    /// </summary>
    internal Node ParseSpreadElement(ObjectLiteralParseDependencies dependencies)
    {
        ArgumentNullException.ThrowIfNull(dependencies);
        return ParseSpreadElementCore(dependencies);
    }

    /// <summary>
    /// Implements spread-element parsing for the explicit dependency path.
    /// </summary>
    private Node ParseSpreadElementCore(ObjectLiteralParseDependencies dependencies)
    {
        int pos = NodePos();
        ParseExpected(Kind.DotDotDotToken);
        Node expression = dependencies.ParseAssignmentExpressionOrHigher(this);
        return FinishNode(Factory.NewSpreadElement(expression), pos);
    }

    /// <summary>
    /// Parses an array literal using the supplied object-literal expression dependencies.
    /// </summary>
    internal Node ParseArrayLiteralExpression(ObjectLiteralParseDependencies dependencies)
    {
        ArgumentNullException.ThrowIfNull(dependencies);
        return ParseArrayLiteralExpressionCore(dependencies);
    }

    /// <summary>
    /// Implements array-literal parsing for the explicit dependency path; the mainline Primary
    /// slice owns the delegate-free array-literal entry point.
    /// </summary>
    private Node ParseArrayLiteralExpressionCore(ObjectLiteralParseDependencies dependencies)
    {
        int pos = NodePos();
        int openBracketPosition = Scanner.TokenStart();
        bool openBracketParsed = ParseExpected(Kind.OpenBracketToken);
        bool multiLine = HasPrecedingLineBreak();
        NodeList? elements = ParseDelimitedList(
            ParsingContext.ArrayLiteralMembers,
            parser => parser.ParseArgumentOrArrayLiteralElementCore(dependencies));
        ParseExpectedMatchingBrackets(
            Kind.OpenBracketToken,
            Kind.CloseBracketToken,
            openBracketParsed,
            openBracketPosition);
        return FinishNode(Factory.NewArrayLiteralExpression(elements, multiLine), pos);
    }

    /// <summary>
    /// Parses a braced object literal and records whether a line break follows its opener.
    /// </summary>
    internal Node ParseObjectLiteralExpression()
    {
        return ParseObjectLiteralExpressionCore(dependencies: null);
    }

    /// <summary>
    /// Parses an object literal using the supplied object-literal dependencies.
    /// </summary>
    internal Node ParseObjectLiteralExpression(ObjectLiteralParseDependencies dependencies)
    {
        ArgumentNullException.ThrowIfNull(dependencies);
        return ParseObjectLiteralExpressionCore(dependencies);
    }

    /// <summary>
    /// Parses an object literal through real mainline defaults or explicit dependencies.
    /// </summary>
    private Node ParseObjectLiteralExpressionCore(ObjectLiteralParseDependencies? dependencies)
    {
        int pos = NodePos();
        int openBracePosition = Scanner.TokenStart();
        bool openBraceParsed = ParseExpected(Kind.OpenBraceToken);
        bool multiLine = HasPrecedingLineBreak();
        NodeList? properties = ParseDelimitedList(
            ParsingContext.ObjectLiteralMembers,
            parser => parser.ParseObjectLiteralElementCore(dependencies));
        ParseExpectedMatchingBrackets(
            Kind.OpenBraceToken,
            Kind.CloseBraceToken,
            openBraceParsed,
            openBracePosition);
        return FinishNode(Factory.NewObjectLiteralExpression(properties, multiLine), pos);
    }

    /// <summary>
    /// Parses one object-literal member: spread assignment, accessor, method, shorthand
    /// property assignment, or ordinary property assignment.
    /// </summary>
    internal Node ParseObjectLiteralElement()
    {
        return ParseObjectLiteralElementCore(dependencies: null);
    }

    /// <summary>
    /// Parses one object-literal member using the supplied expression dependency set.
    /// </summary>
    internal Node ParseObjectLiteralElement(ObjectLiteralParseDependencies dependencies)
    {
        ArgumentNullException.ThrowIfNull(dependencies);
        return ParseObjectLiteralElementCore(dependencies);
    }

    /// <summary>
    /// Parses one object-literal member through real mainline defaults or explicit dependencies.
    /// </summary>
    private Node ParseObjectLiteralElementCore(ObjectLiteralParseDependencies? dependencies)
    {
        int pos = NodePos();
        JSDocScannerInfo jsdoc = GetJSDocScannerInfo();
        if (ParseOptional(Kind.DotDotDotToken))
        {
            Node expression = ParseObjectLiteralAssignmentExpressionOrHigher(dependencies);
            Node spread = FinishNode(Factory.NewSpreadAssignment(expression), pos);
            WithJSDoc(spread, jsdoc);
            return spread;
        }

        ModifierList? modifiers = ParseModifiersEx(
            allowDecorators: true,
            permitConstAsModifier: false,
            stopOnStartOfClassStaticBlock: false);
        if (ParseContextualModifier(Kind.GetKeyword))
        {
            return ParseAccessorDeclaration(pos, jsdoc, modifiers, Kind.GetAccessor, ParseFlags.None);
        }

        if (ParseContextualModifier(Kind.SetKeyword))
        {
            return ParseAccessorDeclaration(pos, jsdoc, modifiers, Kind.SetAccessor, ParseFlags.None);
        }

        Node? asteriskToken = ParseOptionalToken(Kind.AsteriskToken);
        bool tokenIsIdentifier = IsIdentifier();
        Node name = ParseObjectLiteralPropertyName(dependencies);

        // Optional property assignments and definite assertion postfix tokens are accepted by
        // the parser and diagnosed by the grammar checker.
        Node? postfixToken = ParseOptionalToken(Kind.QuestionToken);
        if (postfixToken is null)
        {
            postfixToken = ParseOptionalToken(Kind.ExclamationToken);
        }

        if (asteriskToken is not null || Token == Kind.OpenParenToken || Token == Kind.LessThanToken)
        {
            return ParseMethodDeclaration(
                pos,
                jsdoc,
                modifiers,
                asteriskToken,
                name,
                postfixToken,
                null /*diagnosticMessage*/);
        }

        // If the next token is an equals sign, this is CoverInitializedName and must retain
        // the shorthand property shape for later destructuring grammar checks.
        Node node;
        bool isShorthandPropertyAssignment = tokenIsIdentifier && Token != Kind.ColonToken;
        if (isShorthandPropertyAssignment)
        {
            Node? equalsToken = ParseOptionalToken(Kind.EqualsToken);
            Node? initializer = null;
            if (equalsToken is not null)
            {
                initializer = DoInContext(
                    NodeFlags.DisallowInContext,
                    false,
                    parser => parser.ParseObjectLiteralAssignmentExpressionOrHigher(dependencies));
            }

            node = Factory.NewShorthandPropertyAssignment(
                modifiers,
                name,
                postfixToken,
                null /*typeNode*/,
                equalsToken,
                initializer);
        }
        else
        {
            ParseExpected(Kind.ColonToken);
            Node initializer = DoInContext(
                NodeFlags.DisallowInContext,
                false,
                parser => parser.ParseObjectLiteralAssignmentExpressionOrHigher(dependencies));
            node = Factory.NewPropertyAssignment(
                modifiers,
                name,
                postfixToken,
                null /*typeNode*/,
                initializer);
        }

        FinishNode(node, pos);
        WithJSDoc(node, jsdoc);
        return node;
    }

    /// <summary>
    /// Parses an object-literal assignment expression through real mainline defaults when no
    /// explicit dependency set is supplied.
    /// </summary>
    private Node ParseObjectLiteralAssignmentExpressionOrHigher(ObjectLiteralParseDependencies? dependencies)
    {
        return dependencies is null
            ? ParseAssignmentExpressionOrHigher()
            : dependencies.ParseAssignmentExpressionOrHigher(this);
    }
}
