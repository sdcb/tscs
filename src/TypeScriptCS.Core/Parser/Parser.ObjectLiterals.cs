// Derived from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/parser/parser.go. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated array/object literal, property, spread, shorthand,
// and computed-property parsing to a C# parser partial with UTF-8 byte offsets and explicit
// delegates for neighboring expression, accessor, and method parser slices.

using System.Runtime.CompilerServices;
using TypeScriptCS.Ast;
using TypeScriptCS.Diagnostics;

[assembly: InternalsVisibleTo("ObjectsVerifier")]

namespace TypeScriptCS.Parser;

/// <summary>
/// Parses an object-literal accessor declaration in a neighboring parser slice.
/// </summary>
internal delegate Node ObjectLiteralParseAccessorDeclaration(
    Parser parser,
    int pos,
    JSDocScannerInfo jsdoc,
    ModifierList? modifiers,
    Kind kind,
    ParseFlags flags);

/// <summary>
/// Parses an object-literal method declaration in a neighboring parser slice.
/// </summary>
internal delegate Node ObjectLiteralParseMethodDeclaration(
    Parser parser,
    int pos,
    JSDocScannerInfo jsdoc,
    ModifierList? modifiers,
    Node? asteriskToken,
    Node? name,
    Node? postfixToken,
    Message? diagnosticMessage);

/// <summary>
/// Supplies the neighboring expression, accessor, and method operations used while parsing
/// object and array literals. The expression path composes the ported assignment and binary
/// parsers with the real node factory and this slice's literal parsers.
/// </summary>
internal sealed class ObjectLiteralParseDependencies
{
    private readonly ObjectLiteralParseAccessorDeclaration _parseAccessorDeclaration;
    private readonly ObjectLiteralParseMethodDeclaration _parseMethodDeclaration;
    private readonly BinaryExpressionParseDependencies _binaryExpressionDependencies;
    private readonly AssignmentExpressionParseDependencies _assignmentExpressionDependencies;

    /// <summary>
    /// Initializes the object-literal dependency set with the neighboring declaration callbacks.
    /// </summary>
    /// <param name="parseAccessorDeclaration">Parses get and set accessors after their contextual modifier.</param>
    /// <param name="parseMethodDeclaration">Parses method declarations after their name has been parsed.</param>
    internal ObjectLiteralParseDependencies(
        ObjectLiteralParseAccessorDeclaration parseAccessorDeclaration,
        ObjectLiteralParseMethodDeclaration parseMethodDeclaration)
    {
        ArgumentNullException.ThrowIfNull(parseAccessorDeclaration);
        ArgumentNullException.ThrowIfNull(parseMethodDeclaration);

        _parseAccessorDeclaration = parseAccessorDeclaration;
        _parseMethodDeclaration = parseMethodDeclaration;

        _binaryExpressionDependencies = new BinaryExpressionParseDependencies(
            parser => ParseUnaryExpression(parser, this),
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
            static (parser, flags, allowAmbiguity) => parser.ParseParametersWorker(flags, allowAmbiguity),
            static (parser, returnToken, isType) => parser.ParseReturnType(returnToken, isType),
            UnsupportedArrowFunctionBlock,
            static parser => parser.ParseModifiersForArrowFunction(),
            static parser => parser.CreateMissingList(),
            static list => Parser.IsMissingNodeList(list),
            static (parser, node, info) => { parser.WithJSDoc(node, info); },
            CheckJSSyntax);
    }

    /// <summary>
    /// Creates dependency defaults whose expression paths are wired and whose accessor and
    /// method callbacks fail explicitly until the neighboring parser slices are connected.
    /// </summary>
    internal static ObjectLiteralParseDependencies CreateDefault()
    {
        return new ObjectLiteralParseDependencies(
            UnsupportedAccessorDeclaration,
            UnsupportedMethodDeclaration);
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
    /// Invokes the neighboring accessor parser with the upstream argument order.
    /// </summary>
    internal Node ParseAccessorDeclaration(
        Parser parser,
        int pos,
        JSDocScannerInfo jsdoc,
        ModifierList? modifiers,
        Kind kind,
        ParseFlags flags)
    {
        return _parseAccessorDeclaration(parser, pos, jsdoc, modifiers, kind, flags);
    }

    /// <summary>
    /// Invokes the neighboring method parser with the upstream argument order.
    /// </summary>
    internal Node ParseMethodDeclaration(
        Parser parser,
        int pos,
        JSDocScannerInfo jsdoc,
        ModifierList? modifiers,
        Node? asteriskToken,
        Node? name,
        Node? postfixToken,
        Message? diagnosticMessage)
    {
        return _parseMethodDeclaration(
            parser,
            pos,
            jsdoc,
            modifiers,
            asteriskToken,
            name,
            postfixToken,
            diagnosticMessage);
    }

    /// <summary>
    /// Dispatches unary expressions to the mainline Primary slice while intercepting array and
    /// object literal primaries so recursive literal parsing reuses this dependency set.
    /// </summary>
    private static Node ParseUnaryExpression(Parser parser, ObjectLiteralParseDependencies dependencies)
    {
        switch (parser.Token)
        {
            case Kind.OpenBracketToken:
                return parser.ParseArrayLiteralExpression(dependencies);
            case Kind.OpenBraceToken:
                return parser.ParseObjectLiteralExpression(dependencies);
        }

        return parser.ParseUnaryExpressionOrHigher();
    }

    /// <summary>
    /// Applies the neighboring JavaScript syntax gate used by binary and assignment expressions.
    /// </summary>
    private static Node CheckJSSyntax(Parser parser, Node node)
    {
        if ((node.Flags & NodeFlags.JavaScriptFile) == 0
            || (node.Flags & (NodeFlags.JSDoc | NodeFlags.Reparsed)) != 0)
        {
            return node;
        }

        throw new NotSupportedException("CheckJSSyntax is not integrated yet for JavaScript files.");
    }

    /// <summary>
    /// Applies the neighboring CommonJS module-indicator gate used by binary expressions.
    /// </summary>
    private static Node CheckCommonJSModuleIndicator(Parser parser, Node node)
    {
        if (parser.CommonJSModuleIndicator is not null
            || (node.Flags & NodeFlags.JavaScriptFile) == 0)
        {
            return node;
        }

        throw new NotSupportedException(
            "CheckCommonJSModuleIndicator is not integrated yet for JavaScript files.");
    }

    private static Node UnsupportedAccessorDeclaration(
        Parser parser,
        int pos,
        JSDocScannerInfo jsdoc,
        ModifierList? modifiers,
        Kind kind,
        ParseFlags flags)
    {
        throw new NotSupportedException(
            "ParseAccessorDeclaration is not integrated for object literal members. "
            + "Supply ObjectLiteralParseDependencies.ParseAccessorDeclaration from the accessor parser slice.");
    }

    private static Node UnsupportedMethodDeclaration(
        Parser parser,
        int pos,
        JSDocScannerInfo jsdoc,
        ModifierList? modifiers,
        Node? asteriskToken,
        Node? name,
        Node? postfixToken,
        Message? diagnosticMessage)
    {
        throw new NotSupportedException(
            "ParseMethodDeclaration is not integrated for object literal members. "
            + "Supply ObjectLiteralParseDependencies.ParseMethodDeclaration from the method parser slice.");
    }

    private static Node UnsupportedArrowFunctionBlock(Parser parser, ParseFlags flags, Message? diagnosticMessage)
    {
        throw new NotSupportedException(
            $"Arrow function body parsing at UTF-8 byte {parser.NodePos()} belongs to an adjacent function parser slice.");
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
        ParseExpected(Kind.OpenBracketToken);
        bool multiLine = HasPrecedingLineBreak();
        NodeList? elements = ParseDelimitedList(
            ParsingContext.ArrayLiteralMembers,
            parser => parser.ParseArgumentOrArrayLiteralElementCore(dependencies));
        // Closing-delimiter matching diagnostics are owned by the adjacent shared parser slice.
        ParseExpected(Kind.CloseBracketToken);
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
        ParseExpected(Kind.OpenBraceToken);
        bool multiLine = HasPrecedingLineBreak();
        NodeList? properties = ParseDelimitedList(
            ParsingContext.ObjectLiteralMembers,
            parser => parser.ParseObjectLiteralElementCore(dependencies));
        // Closing-delimiter matching diagnostics are owned by the adjacent shared parser slice.
        ParseExpected(Kind.CloseBraceToken);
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
    /// Parses one object-literal member using the supplied neighboring parser callbacks.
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
            if (dependencies is null)
            {
                return ThrowObjectLiteralAccessorNotIntegrated();
            }

            return dependencies.ParseAccessorDeclaration(
                this,
                pos,
                jsdoc,
                modifiers,
                Kind.GetAccessor,
                ParseFlags.None);
        }

        if (ParseContextualModifier(Kind.SetKeyword))
        {
            if (dependencies is null)
            {
                return ThrowObjectLiteralAccessorNotIntegrated();
            }

            return dependencies.ParseAccessorDeclaration(
                this,
                pos,
                jsdoc,
                modifiers,
                Kind.SetAccessor,
                ParseFlags.None);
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
            if (dependencies is null)
            {
                return ThrowObjectLiteralMethodNotIntegrated();
            }

            return dependencies.ParseMethodDeclaration(
                this,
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

    private static Node ThrowObjectLiteralAccessorNotIntegrated()
    {
        throw new NotSupportedException(
            "ParseAccessorDeclaration is not integrated for object literal members. "
            + "Supply ObjectLiteralParseDependencies.ParseAccessorDeclaration from the accessor parser slice.");
    }

    private static Node ThrowObjectLiteralMethodNotIntegrated()
    {
        throw new NotSupportedException(
            "ParseMethodDeclaration is not integrated for object literal members. "
            + "Supply ObjectLiteralParseDependencies.ParseMethodDeclaration from the method parser slice.");
    }
}
