// Derived from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/parser/parser.go. Licensed under the Apache License, Version 2.0; modified for TypeScriptCS.
// Apache-2.0 modifications: C# partial-parser transcription with UTF-8 byte ranges and explicit
// NotSupportedException boundaries for type-syntax families outside this independently verified slice.

using TypeScriptCS.Ast;
using TypeScriptCS.Diagnostics;
using AstHelpers = TypeScriptCS.Ast.Ast;
using ScannerClass = TypeScriptCS.Scanner.Scanner;

namespace TypeScriptCS.Parser;

internal partial class Parser
{
    private const string UnsupportedTypeSliceMarker = "TSCS-UNSUPPORTED-PARSER-TYPES";

    /// <summary>
    /// Parses a TypeScript type, including conditional types and the full union/intersection precedence chain.
    /// </summary>
    internal Node ParseType()
    {
        NodeFlags saveContextFlags = ContextFlags;
        SetContextFlags(NodeFlags.TypeExcludesFlags, false);
        Node typeNode;
        if (IsStartOfFunctionTypeOrConstructorType())
        {
            typeNode = ParseFunctionOrConstructorType();
        }
        else
        {
            int pos = NodePos();
            typeNode = ParseUnionTypeOrHigher();
            if (!InDisallowConditionalTypesContext() && !HasPrecedingLineBreak() && ParseOptional(Kind.ExtendsKeyword))
            {
                // The type following 'extends' is not permitted to be another conditional type.
                Node extendsType = DoInContext(NodeFlags.DisallowConditionalTypesContext, true, p => p.ParseType());
                ParseExpected(Kind.QuestionToken);
                Node trueType = DoInContext(NodeFlags.DisallowConditionalTypesContext, false, p => p.ParseType());
                ParseExpected(Kind.ColonToken);
                Node falseType = DoInContext(NodeFlags.DisallowConditionalTypesContext, false, p => p.ParseType());
                typeNode = FinishNode(Factory.NewConditionalTypeNode(typeNode, extendsType, trueType, falseType), pos);
            }
        }

        ContextFlags = saveContextFlags;
        return typeNode;
    }

    /// <summary>
    /// Parses a union type or a higher-precedence type.
    /// </summary>
    internal Node ParseUnionTypeOrHigher()
    {
        return ParseUnionOrIntersectionType(Kind.BarToken, p => p.ParseIntersectionTypeOrHigher());
    }

    /// <summary>
    /// Parses an intersection type or a higher-precedence type.
    /// </summary>
    internal Node ParseIntersectionTypeOrHigher()
    {
        return ParseUnionOrIntersectionType(Kind.AmpersandToken, p => p.ParseTypeOperatorOrHigher());
    }

    /// <summary>
    /// Parses a left-recursive union or intersection list, including a leading operator error-recovery path.
    /// </summary>
    internal Node ParseUnionOrIntersectionType(Kind @operator, Func<Parser, Node> parseConstituentType)
    {
        int pos = NodePos();
        bool isUnionType = @operator == Kind.BarToken;
        bool hasLeadingOperator = ParseOptional(@operator);
        Node typeNode;
        if (hasLeadingOperator)
        {
            typeNode = ParseFunctionOrConstructorTypeToError(isUnionType, parseConstituentType);
        }
        else
        {
            typeNode = parseConstituentType(this);
        }

        if (Token == @operator || hasLeadingOperator)
        {
            var types = new List<Node>(8) { typeNode };
            while (ParseOptional(@operator))
            {
                types.Add(ParseFunctionOrConstructorTypeToError(isUnionType, parseConstituentType));
            }

            NodeList nodeList = NewNodeList(
                new TypeScriptCS.Core.TextRange(pos, NodePos()),
                types.ToArray());
            typeNode = CreateUnionOrIntersectionTypeNode(@operator, nodeList);
            FinishNode(typeNode, pos);
        }

        return typeNode;
    }

    /// <summary>
    /// Creates the union or intersection AST node selected by the supplied operator token.
    /// </summary>
    private Node CreateUnionOrIntersectionTypeNode(Kind @operator, NodeList types)
    {
        switch (@operator)
        {
            case Kind.BarToken:
                return Factory.NewUnionTypeNode(types);
            case Kind.AmpersandToken:
                return Factory.NewIntersectionTypeNode(types);
            default:
                throw new InvalidOperationException("Unhandled case in CreateUnionOrIntersectionTypeNode");
        }
    }

    /// <summary>
    /// Parses type operators and infer types, respecting qualified contextual-keyword names.
    /// </summary>
    internal Node ParseTypeOperatorOrHigher()
    {
        // A dot after a contextual type prefix starts a qualified name.
        if (IsContextualTypePrefixKeyword(Token) && LookAhead(p => p.NextTokenIsDotForTypes()))
        {
            return DoInContext(NodeFlags.DisallowConditionalTypesContext, false, p => p.ParsePostfixTypeOrHigher());
        }

        Kind @operator = Token;
        switch (@operator)
        {
            case Kind.KeyOfKeyword:
            case Kind.UniqueKeyword:
            case Kind.ReadonlyKeyword:
                return ParseTypeOperator(@operator);
            case Kind.InferKeyword:
                return ParseInferType();
        }

        return DoInContext(NodeFlags.DisallowConditionalTypesContext, false, p => p.ParsePostfixTypeOrHigher());
    }

    /// <summary>
    /// Parses a keyof, unique, or readonly type operator.
    /// </summary>
    internal Node ParseTypeOperator(Kind @operator)
    {
        int pos = NodePos();
        ParseExpected(@operator);
        return FinishNode(Factory.NewTypeOperatorNode(@operator, ParseTypeOperatorOrHigher()), pos);
    }

    /// <summary>
    /// Parses an infer type and its type-parameter declaration.
    /// </summary>
    internal Node ParseInferType()
    {
        int pos = NodePos();
        ParseExpected(Kind.InferKeyword);
        return FinishNode(Factory.NewInferTypeNode(ParseTypeParameterOfInferType()), pos);
    }

    /// <summary>
    /// Parses the type parameter introduced by an infer keyword.
    /// </summary>
    internal Node ParseTypeParameterOfInferType()
    {
        int pos = NodePos();
        Node name = ParseIdentifier();
        Node? constraint = TryParseConstraintOfInferType();
        return FinishNode(
            Factory.NewTypeParameterDeclaration(null, name, constraint, null, null),
            pos);
    }

    /// <summary>
    /// Speculatively parses an infer constraint unless it conflicts with a conditional type's question token.
    /// </summary>
    internal Node? TryParseConstraintOfInferType()
    {
        ParserState state = Mark();
        if (ParseOptional(Kind.ExtendsKeyword))
        {
            Node constraint = DoInContext(
                NodeFlags.DisallowConditionalTypesContext,
                true,
                p => p.ParseType());
            if (InDisallowConditionalTypesContext() || Token != Kind.QuestionToken)
            {
                return constraint;
            }
        }

        Rewind(state);
        return null;
    }

    /// <summary>
    /// Parses array types, indexed-access types, and postfix JSDoc nullability markers.
    /// </summary>
    internal Node ParsePostfixTypeOrHigher()
    {
        int pos = NodePos();
        Node typeNode = ParseNonArrayType();
        while (!HasPrecedingLineBreak())
        {
            switch (Token)
            {
                case Kind.ExclamationToken:
                    NextToken();
                    typeNode = FinishNode(Factory.NewJSDocNonNullableType(typeNode), pos);
                    break;
                case Kind.QuestionToken:
                    // If the next token is the start of a type, this begins a conditional type.
                    if (LookAhead(p => p.NextIsStartOfType()))
                    {
                        return typeNode;
                    }

                    NextToken();
                    typeNode = FinishNode(Factory.NewJSDocNullableType(typeNode), pos);
                    break;
                case Kind.OpenBracketToken:
                    ParseExpected(Kind.OpenBracketToken);
                    if (IsStartOfType(false))
                    {
                        Node indexType = ParseType();
                        ParseExpected(Kind.CloseBracketToken);
                        typeNode = FinishNode(Factory.NewIndexedAccessTypeNode(typeNode, indexType), pos);
                    }
                    else
                    {
                        ParseExpected(Kind.CloseBracketToken);
                        typeNode = FinishNode(Factory.NewArrayTypeNode(typeNode), pos);
                    }

                    break;
                default:
                    return typeNode;
            }
        }

        return typeNode;
    }

    /// <summary>
    /// Advances speculatively and tests whether the following token starts a type.
    /// </summary>
    internal bool NextIsStartOfType()
    {
        NextToken();
        return IsStartOfType(false);
    }

    /// <summary>
    /// Parses a type that cannot be followed directly by array or indexed-access postfix syntax.
    /// </summary>
    internal Node ParseNonArrayType()
    {
        switch (Token)
        {
            case Kind.AnyKeyword:
            case Kind.UnknownKeyword:
            case Kind.StringKeyword:
            case Kind.NumberKeyword:
            case Kind.BigIntKeyword:
            case Kind.SymbolKeyword:
            case Kind.BooleanKeyword:
            case Kind.UndefinedKeyword:
            case Kind.NeverKeyword:
            case Kind.ObjectKeyword:
            {
                ParserState state = Mark();
                Node keywordTypeNode = ParseKeywordTypeNode();
                // If followed by a dot, parse it as a dotted type reference instead.
                if (Token != Kind.DotToken)
                {
                    return keywordTypeNode;
                }

                Rewind(state);
                return ParseTypeReference();
            }
            case Kind.AsteriskEqualsToken:
                // Treat '*=' as '*' followed by a postfix '='.
                Scanner.ReScanAsteriskEqualsToken();
                goto case Kind.AsteriskToken;
            case Kind.AsteriskToken:
                return ParseJSDocAllType();
            case Kind.QuestionQuestionToken:
                // Treat '??' as a prefix '?' in a JSDoc type.
                Scanner.ReScanQuestionToken();
                goto case Kind.QuestionToken;
            case Kind.QuestionToken:
                return ParseJSDocNullableType();
            case Kind.ExclamationToken:
                return ParseJSDocNonNullableType();
            case Kind.NoSubstitutionTemplateLiteral:
            case Kind.StringLiteral:
            case Kind.NumericLiteral:
            case Kind.BigIntLiteral:
            case Kind.TrueKeyword:
            case Kind.FalseKeyword:
            case Kind.NullKeyword:
                return ParseLiteralTypeNode(false);
            case Kind.MinusToken:
                if (LookAhead(p => p.NextTokenIsNumericOrBigIntLiteral()))
                {
                    return ParseLiteralTypeNode(true);
                }

                return ParseTypeReference();
            case Kind.VoidKeyword:
                return ParseKeywordTypeNode();
            case Kind.ThisKeyword:
            {
                Node thisKeyword = ParseThisTypeNode();
                if (Token == Kind.IsKeyword && !HasPrecedingLineBreak())
                {
                    return ParseThisTypePredicate(thisKeyword);
                }

                return thisKeyword;
            }
            case Kind.TypeOfKeyword:
                if (LookAhead(p => p.NextIsStartOfTypeOfImportType()))
                {
                    return ParseImportType();
                }

                return ParseTypeQuery();
            case Kind.OpenBraceToken:
                if (LookAhead(p => p.NextIsStartOfMappedType()))
                {
                    return ParseMappedType();
                }

                return ParseTypeLiteral();
            case Kind.OpenBracketToken:
                return ParseTupleType();
            case Kind.OpenParenToken:
                return ParseParenthesizedType();
            case Kind.ImportKeyword:
                return ParseImportType();
            case Kind.AssertsKeyword:
                if (LookAhead(p => p.NextTokenIsIdentifierOrKeywordOnSameLineForTypes()))
                {
                    return ParseAssertsTypePredicate();
                }

                return ParseTypeReference();
            case Kind.TemplateHead:
                // Template literal types require the template-ast and literal-rescan slice.
                throw UnsupportedTypeSlice("template literal types", Token);
            default:
                return ParseTypeReference();
        }
    }

    /// <summary>
    /// Parses a keyword type token into a keyword-type AST node.
    /// </summary>
    internal Node ParseKeywordTypeNode()
    {
        int pos = NodePos();
        Node result = Factory.NewKeywordTypeNode(Token);
        NextToken();
        return FinishNode(result, pos);
    }

    /// <summary>
    /// Parses a this-type token.
    /// </summary>
    internal Node ParseThisTypeNode()
    {
        int pos = NodePos();
        NextToken();
        return FinishNode(Factory.NewThisTypeNode(), pos);
    }

    /// <summary>
    /// Parses the type side of a this-is type predicate.
    /// </summary>
    internal Node ParseThisTypePredicate(Node lhs)
    {
        NextToken();
        return FinishNode(Factory.NewTypePredicateNode(null, lhs, ParseType()), lhs.Pos());
    }

    /// <summary>
    /// Parses a JSDoc all type marker.
    /// </summary>
    internal Node ParseJSDocAllType()
    {
        int pos = NodePos();
        NextToken();
        return FinishNode(Factory.NewJSDocAllType(), pos);
    }

    /// <summary>
    /// Parses a prefix JSDoc non-nullable type.
    /// </summary>
    internal Node ParseJSDocNonNullableType()
    {
        int pos = NodePos();
        NextToken();
        return FinishNode(Factory.NewJSDocNonNullableType(ParseTypeOperatorOrHigher()), pos);
    }

    /// <summary>
    /// Parses a prefix JSDoc nullable type.
    /// </summary>
    internal Node ParseJSDocNullableType()
    {
        int pos = NodePos();
        // Skip the '?'.
        NextToken();
        return FinishNode(Factory.NewJSDocNullableType(ParseTypeOperatorOrHigher()), pos);
    }

    /// <summary>
    /// Parses a literal type, optionally negating a numeric or bigint literal with a leading minus.
    /// </summary>
    internal Node ParseLiteralTypeNode(bool negative)
    {
        int pos = NodePos();
        if (negative)
        {
            NextToken();
        }

        Node expression;
        if (Token == Kind.TrueKeyword || Token == Kind.FalseKeyword || Token == Kind.NullKeyword)
        {
            expression = ParseKeywordExpression();
        }
        else
        {
            expression = ParseLiteralExpression();
        }

        if (negative)
        {
            expression = FinishNode(Factory.NewPrefixUnaryExpression(Kind.MinusToken, expression), pos);
        }

        return FinishNode(Factory.NewLiteralTypeNode(expression), pos);
    }

    /// <summary>
    /// Parses a named type reference and its optional type-argument list.
    /// </summary>
    internal Node ParseTypeReference()
    {
        int pos = NodePos();
        Node typeName = ParseEntityNameOfTypeReference();
        NodeList? typeArguments = ParseTypeArgumentsOfTypeReference();
        return FinishNode(Factory.NewTypeReferenceNode(typeName, typeArguments), pos);
    }

    /// <summary>
    /// Parses the entity name of a type reference, allowing reserved words and reporting Type expected on failure.
    /// </summary>
    internal Node ParseEntityNameOfTypeReference()
    {
        return ParseEntityName(true, false, DiagnosticMessages.TypeExpected);
    }

    /// <summary>
    /// Parses an identifier followed by any number of dot-qualified names.
    /// </summary>
    internal Node ParseEntityName(bool allowReservedWords, bool allowPrivateName, Message? diagnosticMessage)
    {
        int pos = NodePos();
        Node entity;
        if (allowReservedWords)
        {
            entity = ParseIdentifierNameWithDiagnostic(diagnosticMessage);
        }
        else
        {
            entity = ParseIdentifierWithDiagnostic(diagnosticMessage, null);
        }

        while (ParseOptional(Kind.DotToken))
        {
            if (Token == Kind.LessThanToken)
            {
                // The entity is part of a JSDoc-style generic. The checker reports the gap before type arguments.
                break;
            }

            Node right = ParseRightSideOfDotForType(allowReservedWords, allowPrivateName, true);
            entity = FinishNode(Factory.NewQualifiedName(entity, right), pos);
        }

        return entity;
    }

    /// <summary>
    /// Parses the right-hand side of a qualified name for this type-parser slice.
    /// </summary>
    private Node ParseRightSideOfDotForType(
        bool allowIdentifierNames,
        bool allowPrivateIdentifiers,
        bool allowUnicodeEscapeSequenceInIdentifierName)
    {
        // Keywords are valid identifier names, but a line break followed by two names starts a new construct.
        if (HasPrecedingLineBreak()
            && ParserUtilities.TokenIsIdentifierOrKeyword(Token)
            && LookAhead(p => p.NextTokenIsIdentifierOrKeywordOnSameLineForTypes()))
        {
            ParseErrorAt(NodePos(), NodePos(), DiagnosticMessages.IdentifierExpected);
            return CreateMissingIdentifier();
        }

        if (Token == Kind.PrivateIdentifier)
        {
            Node node = ParsePrivateIdentifier();
            if (allowPrivateIdentifiers)
            {
                return node;
            }

            ParseErrorAt(NodePos(), NodePos(), DiagnosticMessages.IdentifierExpected);
            return CreateMissingIdentifier();
        }

        if (allowIdentifierNames)
        {
            if (allowUnicodeEscapeSequenceInIdentifierName)
            {
                return ParseIdentifierName();
            }

            return ParseIdentifierNameErrorOnUnicodeEscapeSequence();
        }

        bool saveHasAwaitIdentifier = StatementHasAwaitIdentifier;
        Node id = ParseIdentifier();
        StatementHasAwaitIdentifier = saveHasAwaitIdentifier;
        return id;
    }

    /// <summary>
    /// Parses type arguments immediately following a type-reference name unless a line break separates them.
    /// </summary>
    internal NodeList? ParseTypeArgumentsOfTypeReference()
    {
        if (!HasPrecedingLineBreak() && ReScanLessThanToken() == Kind.LessThanToken)
        {
            return ParseTypeArguments();
        }

        return null;
    }

    /// <summary>
    /// Parses an angle-bracketed type-argument list when the current token is less-than.
    /// </summary>
    internal NodeList? ParseTypeArguments()
    {
        if (Token == Kind.LessThanToken)
        {
            return ParseBracketedList(
                ParsingContext.TypeArguments,
                p => p.ParseType(),
                Kind.LessThanToken,
                Kind.GreaterThanToken);
        }

        return null;
    }

    /// <summary>
    /// Advances speculatively and tests whether typeof is followed by import.
    /// </summary>
    internal bool NextIsStartOfTypeOfImportType()
    {
        NextToken();
        return Token == Kind.ImportKeyword;
    }

    /// <summary>
    /// Parses an import type expression. Attribute clauses remain an explicit unsupported boundary in this slice.
    /// </summary>
    internal Node ParseImportType()
    {
        SourceFlags |= NodeFlags.PossiblyContainsDynamicImport;
        int pos = NodePos();
        bool isTypeOf = ParseOptional(Kind.TypeOfKeyword);
        ParseExpected(Kind.ImportKeyword);
        ParseExpected(Kind.OpenParenToken);
        Node typeNode = ParseType();
        if (Token == Kind.CommaToken)
        {
            throw UnsupportedTypeSlice("import-type attributes", Token);
        }

        ParseExpected(Kind.CloseParenToken);
        Node? qualifier = null;
        if (ParseOptional(Kind.DotToken))
        {
            qualifier = ParseEntityNameOfTypeReference();
        }

        NodeList? typeArguments = ParseTypeArgumentsOfTypeReference();
        return FinishNode(Factory.NewImportTypeNode(isTypeOf, typeNode, null, qualifier, typeArguments), pos);
    }

    /// <summary>
    /// Parses a typeof type query and optional same-line type arguments.
    /// </summary>
    internal Node ParseTypeQuery()
    {
        int pos = NodePos();
        ParseExpected(Kind.TypeOfKeyword);
        Node entityName = ParseEntityName(true, true, null);
        // Perform ASI so the next line's type arguments do not attach to this query.
        NodeList? typeArguments = null;
        if (!HasPrecedingLineBreak())
        {
            typeArguments = ParseTypeArguments();
        }

        return FinishNode(Factory.NewTypeQueryNode(entityName, typeArguments), pos);
    }

    /// <summary>
    /// Speculatively recognizes the start of a mapped type.
    /// </summary>
    internal bool NextIsStartOfMappedType()
    {
        NextToken();
        if (Token == Kind.PlusToken || Token == Kind.MinusToken)
        {
            return NextToken() == Kind.ReadonlyKeyword;
        }

        if (Token == Kind.ReadonlyKeyword)
        {
            NextToken();
        }

        return Token == Kind.OpenBracketToken
            && NextTokenIsIdentifier()
            && NextToken() == Kind.InKeyword;
    }

    /// <summary>
    /// Parses a mapped type, its key remapping, modifiers, value type, and optional trailing members.
    /// </summary>
    internal Node ParseMappedType()
    {
        int pos = NodePos();
        ParseExpected(Kind.OpenBraceToken);
        Node? readonlyToken = null;
        if (Token == Kind.ReadonlyKeyword || Token == Kind.PlusToken || Token == Kind.MinusToken)
        {
            readonlyToken = ParseTokenNode();
            if (readonlyToken.Kind != Kind.ReadonlyKeyword)
            {
                ParseExpected(Kind.ReadonlyKeyword);
            }
        }

        ParseExpected(Kind.OpenBracketToken);
        Node typeParameter = ParseMappedTypeParameter();
        Node? nameType = null;
        if (ParseOptional(Kind.AsKeyword))
        {
            nameType = ParseType();
        }

        ParseExpected(Kind.CloseBracketToken);
        Node? questionToken = null;
        if (Token == Kind.QuestionToken || Token == Kind.PlusToken || Token == Kind.MinusToken)
        {
            questionToken = ParseTokenNode();
            if (questionToken.Kind != Kind.QuestionToken)
            {
                ParseExpected(Kind.QuestionToken);
            }
        }

        Node? typeNode = ParseTypeAnnotationForTypes();
        ParseSemicolon();
        NodeList members = ParseList(ParsingContext.TypeMembers, p => p.ParseTypeMember());
        ParseExpected(Kind.CloseBraceToken);
        return FinishNode(
            Factory.NewMappedTypeNode(readonlyToken, typeParameter, nameType, questionToken, typeNode, members),
            pos);
    }

    /// <summary>
    /// Parses the key parameter of a mapped type.
    /// </summary>
    internal Node ParseMappedTypeParameter()
    {
        int pos = NodePos();
        Node name = ParseIdentifierName();
        ParseExpected(Kind.InKeyword);
        Node typeNode = ParseType();
        return FinishNode(
            Factory.NewTypeParameterDeclaration(null, name, typeNode, null, null),
            pos);
    }

    /// <summary>
    /// Parses an object type literal and its member list.
    /// </summary>
    internal Node ParseTypeLiteral()
    {
        int pos = NodePos();
        NodeList members = ParseObjectTypeMembers();
        return FinishNode(Factory.NewTypeLiteralNode(members), pos);
    }

    /// <summary>
    /// Parses the brace-delimited members of an object type and captures their UTF-8 range.
    /// </summary>
    internal NodeList ParseObjectTypeMembers()
    {
        if (ParseExpected(Kind.OpenBraceToken))
        {
            NodeList members = ParseList(ParsingContext.TypeMembers, p => p.ParseTypeMember());
            ParseExpected(Kind.CloseBraceToken);
            return members;
        }

        return CreateMissingList();
    }

    /// <summary>
    /// Parses a call signature, construct signature, accessor, index signature, property, or method signature.
    /// </summary>
    internal Node ParseTypeMember()
    {
        if (Token == Kind.OpenParenToken || Token == Kind.LessThanToken)
        {
            return ParseSignatureMember(Kind.CallSignature);
        }

        if (Token == Kind.NewKeyword && LookAhead(p => p.NextTokenIsOpenParenOrLessThanForTypes()))
        {
            return ParseSignatureMember(Kind.ConstructSignature);
        }

        int pos = NodePos();
        JSDocScannerInfo jsdoc = GetJSDocScannerInfo();
        ModifierList? modifiers = ParseModifiers();
        if (ParseContextualModifier(Kind.GetKeyword))
        {
            return ParseAccessorDeclaration(pos, jsdoc, modifiers, Kind.GetAccessor, ParseFlags.Type);
        }

        if (ParseContextualModifier(Kind.SetKeyword))
        {
            return ParseAccessorDeclaration(pos, jsdoc, modifiers, Kind.SetAccessor, ParseFlags.Type);
        }

        if (IsIndexSignature())
        {
            return ParseIndexSignatureDeclaration(pos, jsdoc, modifiers);
        }

        return ParsePropertyOrMethodSignature(pos, jsdoc, modifiers);
    }

    /// <summary>
    /// Advances speculatively and tests whether the next token opens a call signature or type parameter list.
    /// </summary>
    private bool NextTokenIsOpenParenOrLessThanForTypes()
    {
        NextToken();
        return Token == Kind.OpenParenToken || Token == Kind.LessThanToken;
    }

    /// <summary>
    /// Parses a call or construct signature member.
    /// </summary>
    internal Node ParseSignatureMember(Kind kind)
    {
        int pos = NodePos();
        JSDocScannerInfo jsdoc = GetJSDocScannerInfo();
        if (kind == Kind.ConstructSignature)
        {
            ParseExpected(Kind.NewKeyword);
        }

        NodeList? typeParameters = ParseTypeParameters();
        NodeList? parameters = ParseParameters(ParseFlags.Type);
        Node? typeNode = ParseReturnType(Kind.ColonToken, true);
        ParseTypeMemberSemicolon();
        Node result = kind == Kind.CallSignature
            ? Factory.NewCallSignatureDeclaration(typeParameters, parameters, typeNode)
            : Factory.NewConstructSignatureDeclaration(typeParameters, parameters, typeNode);
        FinishNode(result, pos);
        ApplyTypeJSDocForTypes(result, jsdoc);
        return result;
    }

    /// <summary>
    /// Parses a get or set accessor in a type-member context.
    /// </summary>
    internal Node ParseAccessorDeclaration(
        int pos,
        JSDocScannerInfo jsdoc,
        ModifierList? modifiers,
        Kind kind,
        ParseFlags flags)
    {
        Node name = ParsePropertyName();
        NodeList? typeParameters = ParseTypeParameters();
        NodeList? parameters = ParseParameters(ParseFlags.None);
        Node? returnType = ParseReturnType(Kind.ColonToken, false);
        Node? body = ParseFunctionBlockOrSemicolonForTypes(flags);
        Node result = kind == Kind.GetAccessor
            ? Factory.NewGetAccessorDeclaration(modifiers, name, typeParameters, parameters, returnType, null, body)
            : Factory.NewSetAccessorDeclaration(modifiers, name, typeParameters, parameters, returnType, null, body);
        FinishNode(result, pos);
        ApplyTypeJSDocForTypes(result, jsdoc);
        if ((flags & ParseFlags.Type) == 0)
        {
            CheckTypeJSSyntaxForTypes(result);
        }

        return result;
    }

    /// <summary>
    /// Consumes a type-member terminator when no accessor body is parsed.
    /// </summary>
    private Node? ParseFunctionBlockOrSemicolonForTypes(ParseFlags flags)
    {
        if (Token != Kind.OpenBraceToken && (flags & ParseFlags.Type) != 0)
        {
            ParseTypeMemberSemicolon();
            return null;
        }

        throw UnsupportedTypeSlice("accessor bodies in type members", Token);
    }

    /// <summary>
    /// Parses a property or method signature member.
    /// </summary>
    internal Node ParsePropertyOrMethodSignature(
        int pos,
        JSDocScannerInfo jsdoc,
        ModifierList? modifiers)
    {
        Node name = ParsePropertyName();
        Node? questionToken = ParseOptionalToken(Kind.QuestionToken);
        Node result;
        if (Token == Kind.OpenParenToken || Token == Kind.LessThanToken)
        {
            NodeList? typeParameters = ParseTypeParameters();
            NodeList? parameters = ParseParameters(ParseFlags.Type);
            Node? returnType = ParseReturnType(Kind.ColonToken, true);
            result = Factory.NewMethodSignatureDeclaration(
                modifiers,
                name,
                questionToken,
                typeParameters,
                parameters,
                returnType);
        }
        else
        {
            Node? typeNode = ParseTypeAnnotationForTypes();
            Node? initializer = ParseInitializerForTypes();
            result = Factory.NewPropertySignatureDeclaration(modifiers, name, questionToken, typeNode, initializer);
        }

        ParseTypeMemberSemicolon();
        FinishNode(result, pos);
        ApplyTypeJSDocForTypes(result, jsdoc);
        return result;
    }

    /// <summary>
    /// Parses a comma or semicolon terminator between type members.
    /// </summary>
    internal void ParseTypeMemberSemicolon()
    {
        if (ParseOptional(Kind.CommaToken))
        {
            return;
        }

        ParseSemicolon();
    }

    /// <summary>
    /// Determines whether the current open bracket begins an index signature rather than a computed property name.
    /// </summary>
    internal bool IsIndexSignature()
    {
        return Token == Kind.OpenBracketToken && LookAhead(p => p.NextIsUnambiguouslyIndexSignature());
    }

    /// <summary>
    /// Speculatively recognizes the parameter-like shape of an index signature.
    /// </summary>
    internal bool NextIsUnambiguouslyIndexSignature()
    {
        NextToken();
        if (Token == Kind.DotDotDotToken || Token == Kind.CloseBracketToken)
        {
            return true;
        }

        if (AstHelpers.IsModifierKind(Token))
        {
            NextToken();
            if (IsIdentifier())
            {
                return true;
            }
        }
        else if (!IsIdentifier())
        {
            return false;
        }
        else
        {
            NextToken();
        }

        if (Token == Kind.ColonToken || Token == Kind.CommaToken)
        {
            return true;
        }

        if (Token != Kind.QuestionToken)
        {
            return false;
        }

        NextToken();
        return Token == Kind.ColonToken || Token == Kind.CommaToken || Token == Kind.CloseBracketToken;
    }

    /// <summary>
    /// Parses an index signature declaration, its bracketed parameter, and its value type.
    /// </summary>
    internal Node ParseIndexSignatureDeclaration(
        int pos,
        JSDocScannerInfo jsdoc,
        ModifierList? modifiers)
    {
        NodeList? parameters = ParseBracketedList(
            ParsingContext.Parameters,
            p => p.ParseParameter(),
            Kind.OpenBracketToken,
            Kind.CloseBracketToken);
        Node? typeNode = ParseTypeAnnotationForTypes();
        ParseTypeMemberSemicolon();
        Node result = Factory.NewIndexSignatureDeclaration(modifiers, parameters, typeNode);
        FinishNode(result, pos);
        ApplyTypeJSDocForTypes(result, jsdoc);
        return result;
    }

    /// <summary>
    /// Parses a property name while preserving the statement await-identifier flag.
    /// </summary>
    internal Node ParsePropertyName()
    {
        bool saveHasAwaitIdentifier = StatementHasAwaitIdentifier;
        Node property = ParsePropertyNameWorker(true);
        StatementHasAwaitIdentifier = saveHasAwaitIdentifier;
        return property;
    }

    /// <summary>
    /// Parses a literal, computed, private, or identifier property name.
    /// </summary>
    internal Node ParsePropertyNameWorker(bool allowComputedPropertyNames)
    {
        if (Token == Kind.StringLiteral || Token == Kind.NumericLiteral || Token == Kind.BigIntLiteral)
        {
            return ParseLiteralExpression();
        }

        if (allowComputedPropertyNames && Token == Kind.OpenBracketToken)
        {
            return ParseComputedPropertyName();
        }

        if (Token == Kind.PrivateIdentifier)
        {
            return ParsePrivateIdentifier();
        }

        return ParseIdentifierName();
    }

    /// <summary>
    /// Parses a computed property name when expression parsing is integrated.
    /// </summary>
    internal Node ParseComputedPropertyName()
    {
        throw UnsupportedTypeSlice("computed property names without expression-parser integration", Token);
    }

    /// <summary>
    /// Parses a tuple type and its named, rest, and optional elements.
    /// </summary>
    internal Node ParseTupleType()
    {
        int pos = NodePos();
        NodeList? elements = ParseBracketedList(
            ParsingContext.TupleElementTypes,
            p => p.ParseTupleElementNameOrTupleElementType(),
            Kind.OpenBracketToken,
            Kind.CloseBracketToken);
        return FinishNode(Factory.NewTupleTypeNode(elements), pos);
    }

    /// <summary>
    /// Parses either a named tuple member or an ordinary tuple element type.
    /// </summary>
    internal Node ParseTupleElementNameOrTupleElementType()
    {
        if (LookAhead(p => p.ScanStartOfNamedTupleElement()))
        {
            int pos = NodePos();
            Node? dotDotDotToken = ParseOptionalToken(Kind.DotDotDotToken);
            Node name = ParseIdentifierName();
            Node? questionToken = ParseOptionalToken(Kind.QuestionToken);
            ParseExpected(Kind.ColonToken);
            Node typeNode = ParseTupleElementType();
            return FinishNode(Factory.NewNamedTupleMember(dotDotDotToken, name, questionToken, typeNode), pos);
        }

        return ParseTupleElementType();
    }

    /// <summary>
    /// Speculatively detects the identifier-colon shape of a named tuple member.
    /// </summary>
    internal bool ScanStartOfNamedTupleElement()
    {
        if (Token == Kind.DotDotDotToken)
        {
            return ParserUtilities.TokenIsIdentifierOrKeyword(NextToken()) && NextTokenIsColonOrQuestionColon();
        }

        return ParserUtilities.TokenIsIdentifierOrKeyword(Token) && NextTokenIsColonOrQuestionColon();
    }

    /// <summary>
    /// Checks whether the next one or two tokens form a colon or question-colon tuple member separator.
    /// </summary>
    internal bool NextTokenIsColonOrQuestionColon()
    {
        return NextToken() == Kind.ColonToken
            || Token == Kind.QuestionToken && NextToken() == Kind.ColonToken;
    }

    /// <summary>
    /// Parses a tuple element type, including rest and optional postfix forms.
    /// </summary>
    internal Node ParseTupleElementType()
    {
        int pos = NodePos();
        if (ParseOptional(Kind.DotDotDotToken))
        {
            return FinishNode(Factory.NewRestTypeNode(ParseType()), pos);
        }

        Node typeNode = ParseType();
        if (AstHelpers.IsJSDocNullableType(typeNode))
        {
            JSDocNullableType nullableType = (JSDocNullableType)typeNode;
            Node innerType = nullableType.Type!;
            if (typeNode.Pos() == innerType.Pos())
            {
                Node node = Factory.NewOptionalTypeNode(innerType);
                node.Flags = typeNode.Flags;
                node.Loc = typeNode.Loc;
                innerType.Parent = node;
                return node;
            }
        }

        return typeNode;
    }

    /// <summary>
    /// Parses a parenthesized type.
    /// </summary>
    internal Node ParseParenthesizedType()
    {
        int pos = NodePos();
        ParseExpected(Kind.OpenParenToken);
        Node typeNode = ParseType();
        ParseExpected(Kind.CloseParenToken);
        return FinishNode(Factory.NewParenthesizedTypeNode(typeNode), pos);
    }

    /// <summary>
    /// Parses an asserts type predicate.
    /// </summary>
    internal Node ParseAssertsTypePredicate()
    {
        int pos = NodePos();
        Node assertsModifier = ParseExpectedToken(Kind.AssertsKeyword);
        Node parameterName = Token == Kind.ThisKeyword ? ParseThisTypeNode() : ParseIdentifier();
        Node? typeNode = null;
        if (ParseOptional(Kind.IsKeyword))
        {
            typeNode = ParseType();
        }

        return FinishNode(Factory.NewTypePredicateNode(assertsModifier, parameterName, typeNode), pos);
    }

    /// <summary>
    /// Parses a function or constructor type, or reports a helpful union/intersection diagnostic.
    /// </summary>
    internal Node ParseFunctionOrConstructorTypeToError(bool isInUnionType, Func<Parser, Node> parseConstituentType)
    {
        if (IsStartOfFunctionTypeOrConstructorType())
        {
            Node typeNode = ParseFunctionOrConstructorType();
            Message diagnostic = typeNode.Kind == Kind.FunctionType
                ? isInUnionType
                    ? DiagnosticMessages.FunctionTypeNotationMustBeParenthesizedWhenUsedInAUnionType
                    : DiagnosticMessages.FunctionTypeNotationMustBeParenthesizedWhenUsedInAnIntersectionType
                : isInUnionType
                    ? DiagnosticMessages.ConstructorTypeNotationMustBeParenthesizedWhenUsedInAUnionType
                    : DiagnosticMessages.ConstructorTypeNotationMustBeParenthesizedWhenUsedInAnIntersectionType;
            ParseErrorAtRange(typeNode.Loc, diagnostic);
            return typeNode;
        }

        return parseConstituentType(this);
    }

    /// <summary>
    /// Determines whether the current token begins a function or constructor type.
    /// </summary>
    internal bool IsStartOfFunctionTypeOrConstructorType()
    {
        return Token == Kind.LessThanToken
            || Token == Kind.OpenParenToken && LookAhead(p => p.NextIsUnambiguouslyStartOfFunctionType())
            || Token == Kind.NewKeyword
            || Token == Kind.AbstractKeyword && LookAhead(p => p.NextTokenIsNewKeyword());
    }

    /// <summary>
    /// Parses a function or constructor type, including type parameters, parameters, and return type.
    /// </summary>
    internal Node ParseFunctionOrConstructorType()
    {
        int pos = NodePos();
        JSDocScannerInfo jsdoc = GetJSDocScannerInfo();
        ModifierList? modifiers = ParseModifiersForConstructorType();
        bool isConstructorType = ParseOptional(Kind.NewKeyword);
        if (modifiers is not null && !isConstructorType)
        {
            throw new InvalidOperationException("A function type cannot have modifiers.");
        }

        NodeList? typeParameters = ParseTypeParameters();
        NodeList? parameters = ParseParameters(ParseFlags.Type);
        Node? returnType = ParseReturnType(Kind.EqualsGreaterThanToken, false);
        Node result = isConstructorType
            ? Factory.NewConstructorTypeNode(modifiers, typeParameters, parameters, returnType)
            : Factory.NewFunctionTypeNode(typeParameters, parameters, returnType);
        FinishNode(result, pos);
        ApplyTypeJSDocForTypes(result, jsdoc);
        return result;
    }

    /// <summary>
    /// Parses an optional angle-bracketed type parameter list.
    /// </summary>
    internal NodeList? ParseTypeParameters()
    {
        if (Token == Kind.LessThanToken)
        {
            return ParseBracketedList(
                ParsingContext.TypeParameters,
                p => p.ParseTypeParameter(),
                Kind.LessThanToken,
                Kind.GreaterThanToken);
        }

        return null;
    }

    /// <summary>
    /// Parses a type parameter with modifiers, an optional constraint, and an optional default type.
    /// </summary>
    internal Node ParseTypeParameter()
    {
        int pos = NodePos();
        ModifierList? modifiers = ParseModifiersEx(
            allowDecorators: false,
            permitConstAsModifier: true,
            stopOnStartOfClassStaticBlock: false);
        Node name = ParseIdentifier();
        Node? constraint = null;
        Node? expression = null;
        if (ParseOptional(Kind.ExtendsKeyword))
        {
            if (IsStartOfType(false) || !IsStartOfExpression())
            {
                constraint = ParseType();
            }
            else
            {
                throw UnsupportedTypeSlice("expression constraints in type parameter lists", Token);
            }
        }

        Node? defaultType = null;
        if (ParseOptional(Kind.EqualsToken))
        {
            defaultType = ParseType();
        }

        return FinishNode(
            Factory.NewTypeParameterDeclaration(modifiers, name, constraint, expression, defaultType),
            pos);
    }

    /// <summary>
    /// Parses a parenthesized formal parameter list.
    /// </summary>
    internal NodeList? ParseParameters(ParseFlags flags)
    {
        if (ParseExpected(Kind.OpenParenToken))
        {
            NodeList? parameters = ParseParametersWorker(flags, true);
            ParseExpected(Kind.CloseParenToken);
            return parameters;
        }

        return CreateMissingList();
    }

    /// <summary>
    /// Parses a comma-delimited parameter list under the requested Yield/Await flags.
    /// </summary>
    internal NodeList? ParseParametersWorker(ParseFlags flags, bool allowAmbiguity)
    {
        bool inAwaitContext = (ContextFlags & NodeFlags.AwaitContext) != NodeFlags.None;
        NodeFlags saveContextFlags = ContextFlags;
        SetContextFlags(NodeFlags.YieldContext, (flags & ParseFlags.Yield) != 0);
        SetContextFlags(NodeFlags.AwaitContext, (flags & ParseFlags.Await) != 0);
        NodeList? parameters = ParseDelimitedListCore(ParsingContext.Parameters, p =>
        {
            Node? parameter = p.ParseParameterEx(inAwaitContext, allowAmbiguity);
            if (parameter is not null && (flags & ParseFlags.Type) == 0)
            {
                CheckTypeJSSyntaxForTypes(parameter);
            }

            return parameter;
        });
        ContextFlags = saveContextFlags;
        return parameters;
    }

    /// <summary>
    /// Parses one parameter with ambiguity checks enabled.
    /// </summary>
    internal Node ParseParameter()
    {
        return ParseParameterEx(false, true)!;
    }

    /// <summary>
    /// Parses a parameter in the outer Await context while applying decorators and modifiers before that context changes.
    /// </summary>
    internal Node? ParseParameterEx(bool inOuterAwaitContext, bool allowAmbiguity)
    {
        int pos = NodePos();
        JSDocScannerInfo jsdoc = GetJSDocScannerInfo();
        NodeFlags saveContextFlags = ContextFlags;
        SetContextFlags(NodeFlags.AwaitContext, inOuterAwaitContext);
        ModifierList? modifiers;
        try
        {
            modifiers = ParseModifiersEx(
                allowDecorators: true,
                permitConstAsModifier: false,
                stopOnStartOfClassStaticBlock: false);
        }
        catch (NotSupportedException exception) when (exception.Message.Contains("Decorator expressions", StringComparison.Ordinal))
        {
            throw UnsupportedTypeSlice("parameter decorators", Token);
        }

        ContextFlags = saveContextFlags;
        Node result;
        if (Token == Kind.ThisKeyword)
        {
            result = Factory.NewParameterDeclaration(
                modifiers,
                null,
                CreateIdentifier(true),
                null,
                ParseTypeAnnotationForTypes(),
                null);
            if (modifiers is not null)
            {
                ParseErrorAtRange(
                    modifiers.Nodes![0].Loc,
                    DiagnosticMessages.NeitherDecoratorsNorModifiersMayBeAppliedToThisParameters);
            }

            FinishNode(result, pos);
            ApplyTypeJSDocForTypes(result, jsdoc);
            return result;
        }

        Node? dotDotDotToken = ParseOptionalToken(Kind.DotDotDotToken);
        if (!allowAmbiguity && !IsParameterNameStart())
        {
            return null;
        }

        if (Token == Kind.OpenBracketToken || Token == Kind.OpenBraceToken)
        {
            throw UnsupportedTypeSlice("destructuring parameters", Token);
        }

        Node name = ParseNameOfParameterForTypes(modifiers);
        Node? questionToken = ParseOptionalToken(Kind.QuestionToken);
        Node? typeNode = ParseTypeAnnotationForTypes();
        Node? initializer = ParseInitializerForTypes();
        result = Factory.NewParameterDeclaration(
            modifiers,
            dotDotDotToken,
            name,
            questionToken,
            typeNode,
            initializer);
        FinishNode(result, pos);
        ApplyTypeJSDocForTypes(result, jsdoc);
        return result;
    }

    /// <summary>
    /// Parses a parameter name and advances past a modifier token that could not become a name.
    /// </summary>
    private Node ParseNameOfParameterForTypes(ModifierList? modifiers)
    {
        Node name = ParseIdentifierOrPatternWithDiagnostic(
            DiagnosticMessages.PrivateIdentifiersCannotBeUsedAsParameters);
        if (
            name.Loc.Len() == 0
            && modifiers is null
            && AstHelpers.IsModifierKind(Token))
        {
            NextToken();
        }

        return name;
    }

    /// <summary>
    /// Parses a colon-prefixed type annotation using the type parser in this slice.
    /// </summary>
    private Node? ParseTypeAnnotationForTypes()
    {
        if (ParseOptional(Kind.ColonToken))
        {
            return ParseType();
        }

        return null;
    }

    /// <summary>
    /// Parses an optional equals-token initializer through the mainline assignment-expression integration seam.
    /// </summary>
    private Node? ParseInitializerForTypes()
    {
        if (Token != Kind.EqualsToken)
        {
            return null;
        }

        if (ParseAssignmentExpressionOrHigherHook is null)
        {
            throw UnsupportedTypeSlice("parameter and property initializers", Token);
        }

        return ParseInitializer();
    }

    /// <summary>
    /// Parses an optional colon or arrow return type.
    /// </summary>
    internal Node? ParseReturnType(Kind returnToken, bool isType)
    {
        if (ShouldParseReturnType(returnToken, isType))
        {
            return DoInContext(
                NodeFlags.DisallowConditionalTypesContext,
                false,
                p => p.ParseTypeOrTypePredicate());
        }

        return null;
    }

    /// <summary>
    /// Consumes the return-type introducer and reports whether a return type follows.
    /// </summary>
    internal bool ShouldParseReturnType(Kind returnToken, bool isType)
    {
        if (returnToken == Kind.EqualsGreaterThanToken)
        {
            ParseExpected(returnToken);
            return true;
        }

        if (ParseOptional(Kind.ColonToken))
        {
            return true;
        }

        if (isType && Token == Kind.EqualsGreaterThanToken)
        {
            // Type positions must use a colon; parse the following type after reporting the recoverable mistake.
            ParseErrorAtCurrentToken(DiagnosticMessages.X0Expected, ScannerClass.TokenToString(Kind.ColonToken));
            NextToken();
            return true;
        }

        return false;
    }

    /// <summary>
    /// Parses a return type, speculatively recognizing identifier-is type predicates.
    /// </summary>
    internal Node ParseTypeOrTypePredicate()
    {
        if (IsIdentifier())
        {
            ParserState state = Mark();
            int pos = NodePos();
            Node id = ParseIdentifier();
            if (Token == Kind.IsKeyword && !HasPrecedingLineBreak())
            {
                NextToken();
                return FinishNode(Factory.NewTypePredicateNode(null, id, ParseType()), pos);
            }

            Rewind(state);
        }

        return ParseType();
    }

    /// <summary>
    /// Advances speculatively and tests whether the next token is the new keyword.
    /// </summary>
    internal bool NextTokenIsNewKeyword()
    {
        return NextToken() == Kind.NewKeyword;
    }

    /// <summary>
    /// Speculatively distinguishes a function type from any other parenthesized construct.
    /// </summary>
    internal bool NextIsUnambiguouslyStartOfFunctionType()
    {
        NextToken();
        if (Token == Kind.CloseParenToken || Token == Kind.DotDotDotToken)
        {
            // ( ) or ( ...
            return true;
        }

        if (SkipParameterStart())
        {
            if (Token == Kind.ColonToken
                || Token == Kind.CommaToken
                || Token == Kind.QuestionToken
                || Token == Kind.EqualsToken)
            {
                // ( xxx :, ( xxx ,, ( xxx ?, or ( xxx =
                return true;
            }

            if (Token == Kind.CloseParenToken && NextToken() == Kind.EqualsGreaterThanToken)
            {
                // ( xxx ) =>
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Skips a speculative parameter prefix and reports whether it starts like a parameter.
    /// </summary>
    internal bool SkipParameterStart()
    {
        if (AstHelpers.IsModifierKind(Token))
        {
            // Reuse the mainline modifier parser so speculative modifier nodes and factory counts match upstream.
            ParseModifiers();
        }

        ParseOptional(Kind.DotDotDotToken);
        if (IsIdentifier() || Token == Kind.ThisKeyword)
        {
            NextToken();
            return true;
        }

        if (Token == Kind.OpenBracketToken || Token == Kind.OpenBraceToken)
        {
            return SkipBalancedBindingPatternInLookAhead();
        }

        return false;
    }

    /// <summary>
    /// Advances speculatively and tests whether the next token is a dot while parsing type syntax.
    /// </summary>
    private bool NextTokenIsDotForTypes()
    {
        return NextToken() == Kind.DotToken;
    }

    /// <summary>
    /// Advances speculatively and tests whether the next token is an identifier or keyword on the same line.
    /// </summary>
    private bool NextTokenIsIdentifierOrKeywordOnSameLineForTypes()
    {
        NextToken();
        return ParserUtilities.TokenIsIdentifierOrKeyword(Token) && !HasPrecedingLineBreak();
    }

    /// <summary>
    /// Skips a balanced bracket or brace binding-pattern shape while speculating on a function type.
    /// The shared binding-pattern parser belongs to another slice; this narrow probe creates no speculative nodes.
    /// </summary>
    private bool SkipBalancedBindingPatternInLookAhead()
    {
        var closingTokens = new Stack<Kind>();
        closingTokens.Push(Token == Kind.OpenBracketToken ? Kind.CloseBracketToken : Kind.CloseBraceToken);
        NextToken();
        while (Token != Kind.EndOfFile && closingTokens.Count != 0)
        {
            switch (Token)
            {
                case Kind.OpenBracketToken:
                    closingTokens.Push(Kind.CloseBracketToken);
                    break;
                case Kind.OpenBraceToken:
                    closingTokens.Push(Kind.CloseBraceToken);
                    break;
                case Kind.OpenParenToken:
                    closingTokens.Push(Kind.CloseParenToken);
                    break;
                case Kind.CloseBracketToken:
                case Kind.CloseBraceToken:
                case Kind.CloseParenToken:
                    if (closingTokens.Peek() == Token)
                    {
                        closingTokens.Pop();
                    }

                    break;
            }

            if (closingTokens.Count != 0)
            {
                NextToken();
            }
        }

        if (closingTokens.Count == 0)
        {
            NextToken();
            return true;
        }

        return false;
    }

    /// <summary>
    /// Applies deferred TypeScript JSDoc flags to a node produced by this slice.
    /// </summary>
    private void ApplyTypeJSDocForTypes(Node node, JSDocScannerInfo info)
    {
        if ((info & JSDocScannerInfo.HasJSDoc) == 0)
        {
            return;
        }

        if (!IsJavaScript())
        {
            node.Flags |= NodeFlags.HasJSDoc;
            if ((info & JSDocScannerInfo.HasDeprecated) != 0)
            {
                node.Flags |= NodeFlags.PossiblyContainsDeprecatedTag;
            }

            if ((info & JSDocScannerInfo.HasSeeOrLink) == 0)
            {
                return;
            }
        }

        throw UnsupportedTypeSlice("eager JSDoc parsing", Token);
    }

    /// <summary>
    /// Preserves the mainline JavaScript-syntax diagnostic boundary for type-derived nodes.
    /// </summary>
    private Node CheckTypeJSSyntaxForTypes(Node node)
    {
        if ((node.Flags & NodeFlags.JavaScriptFile) == 0
            || (node.Flags & (NodeFlags.JSDoc | NodeFlags.Reparsed)) != 0)
        {
            return node;
        }

        throw UnsupportedTypeSlice("JavaScript syntax checking for type-derived nodes", Token);
    }

    /// <summary>
    /// Creates the explicit unsupported-boundary exception for type syntax outside this verified slice.
    /// </summary>
    private NotSupportedException UnsupportedTypeSlice(string construct, Kind token)
    {
        return new NotSupportedException(
            $"{UnsupportedTypeSliceMarker}: {construct} are not implemented in Parser.Types (token {ScannerClass.TokenToString(token)} at UTF-8 byte {NodePos()}).");
    }
}
