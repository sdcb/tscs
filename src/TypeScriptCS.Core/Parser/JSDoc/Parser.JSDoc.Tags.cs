// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: .reference/TypeScript/tsc/internal/parser/jsdoc.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ports JSDoc tag parsers, structured type/parameter/returns paths,
// typedef/callback/overload/template parsing, and JSDoc identifier/name parsing to C#.

using TypeScriptCS.Ast;
using TypeScriptCS.Diagnostics;
using AstHelpers = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Parser;

internal partial class Parser
{
    /// <summary>
    /// Parses an unrecognized tag name and its trailing comment text.
    /// </summary>
    private Node ParseUnknownTag(int start, Node tagName, int indent, string indentText)
    {
        return FinishNode(
            Factory.NewJSDocUnknownTag(
                tagName,
                ParseTrailingTagComments(start, NodePos(), indent, indentText)),
            start);
    }

    /// <summary>
    /// Parses a brace-delimited JSDoc type unless the brace opens an inline link instead.
    /// </summary>
    private Node? TryParseTypeExpression()
    {
        SkipWhitespaceOrAsterisk();
        if (Token == Kind.OpenBraceToken
            && LookAhead(parser =>
            {
                (_, bool ok) = parser.ParseJSDocLinkPrefix();
                return !ok;
            }))
        {
            return ParseJSDocTypeExpression(mayOmitBraces: false);
        }

        return null;
    }

    /// <summary>
    /// Parses a bracketed or bare parameter/property name with an optional default value.
    /// </summary>
    private (Node Name, bool IsBracketed) ParseBracketNameInPropertyAndParamTag(PropertyLikeParse target)
    {
        bool isBracketed = ParseOptionalJsdoc(Kind.OpenBracketToken);
        if (isBracketed)
        {
            SkipWhitespace();
        }

        bool isBackquoted = ParseOptionalJsdoc(Kind.BacktickToken);
        Node name = ParseJSDocEntityName(
            target == PropertyLikeParse.Parameter ? null : DiagnosticMessages.IdentifierExpected);
        if (isBackquoted)
        {
            ParseExpectedTokenJSDoc(Kind.BacktickToken);
        }

        if (isBracketed)
        {
            SkipWhitespace();
            if (ParseOptionalToken(Kind.EqualsToken) is not null)
            {
                ParseExpression();
            }

            ParseExpected(Kind.CloseBracketToken);
        }

        return (name, isBracketed);
    }

    /// <summary>
    /// Returns whether a type is <c>object</c>, <c>Object</c>, or an array recursively containing one of those types.
    /// </summary>
    private static bool IsObjectOrObjectArrayTypeReference(Node? node)
    {
        if (node is null)
        {
            return false;
        }

        switch (node.Kind)
        {
            case Kind.ObjectKeyword:
                return true;
            case Kind.ArrayType:
                return IsObjectOrObjectArrayTypeReference(((ArrayTypeNode)node).ElementType);
            default:
                if (node.Kind == Kind.TypeReference)
                {
                    var reference = (TypeReferenceNode)node;
                    return AstHelpers.IsIdentifier(reference.TypeName!)
                        && NodeAccessors.Text(reference.TypeName!) == "Object"
                        && reference.TypeArguments is null;
                }

                return false;
        }
    }

    /// <summary>
    /// Parses a JSDoc parameter or property tag, accepting either type-first or name-first forms.
    /// </summary>
    private Node ParseParameterOrPropertyTag(
        int start,
        Node tagName,
        PropertyLikeParse target,
        int indent)
    {
        Node? typeExpression = TryParseTypeExpression();
        bool isNameFirst = typeExpression is null;
        SkipWhitespaceOrAsterisk();

        (Node name, bool isBracketed) = ParseBracketNameInPropertyAndParamTag(target);
        string indentText = SkipWhitespaceOrAsterisk();

        if (isNameFirst)
        {
            typeExpression = TryParseTypeExpression();
        }

        NodeList? comment = ParseTrailingTagComments(start, NodePos(), indent, indentText);
        Node? nestedTypeLiteral = ParseNestedTypeLiteral(typeExpression, name, target, indent);
        if (nestedTypeLiteral is not null)
        {
            typeExpression = nestedTypeLiteral;
            isNameFirst = true;
        }

        Kind kind = target == PropertyLikeParse.Property
            ? Kind.JSDocPropertyTag
            : Kind.JSDocParameterTag;
        Node result = Factory.NewJSDocParameterOrPropertyTag(
            kind,
            tagName,
            name,
            isBracketed,
            typeExpression,
            isNameFirst,
            comment);
        return FinishNode(result, start);
    }

    /// <summary>
    /// Parses child parameter/property tags into a nested JSDoc type literal for object-like types.
    /// </summary>
    private Node? ParseNestedTypeLiteral(Node? typeExpression, Node? name, PropertyLikeParse target, int indent)
    {
        Node? innerType = typeExpression is null ? null : NodeAccessors.Type(typeExpression);
        if (typeExpression is not null && IsObjectOrObjectArrayTypeReference(innerType))
        {
            int pos = NodePos();
            List<Node>? children = null;
            while (true)
            {
                ParserState state = Mark();
                Node? child = ParseChildParameterOrPropertyTag(target, indent, name);
                if (child is null)
                {
                    Rewind(state);
                    break;
                }

                switch (child.Kind)
                {
                    case Kind.JSDocParameterTag:
                    case Kind.JSDocPropertyTag:
                        (children ??= []).Add(child);
                        break;
                    case Kind.JSDocTemplateTag:
                        ParseErrorAtRange(
                            NodeAccessors.TagName(child)!.Loc,
                            DiagnosticMessages.AJSDocTemplateTagMayNotFollowATypedefCallbackOrOverloadTag);
                        break;
                }
            }

            if (children is not null)
            {
                Node literal = FinishNode(
                    Factory.NewJSDocTypeLiteral(children.ToArray(), innerType!.Kind == Kind.ArrayType),
                    pos);
                return FinishNode(Factory.NewJSDocTypeExpression(literal), pos);
            }
        }

        return null;
    }

    /// <summary>
    /// Parses a <c>@return</c> or <c>@returns</c> tag and its optional type expression.
    /// </summary>
    private Node ParseReturnTag(
        IReadOnlyList<Node>? previousTags,
        int start,
        Node tagName,
        int indent,
        string indentText)
    {
        if (ContainsTagKind(previousTags, Kind.JSDocReturnTag))
        {
            ParseErrorAtRange(
                new TypeScriptCS.Core.TextRange(tagName.Pos(), Scanner.TokenStart()),
                DiagnosticMessages.X0TagAlreadySpecified,
                NodeAccessors.Text(tagName));
        }

        Node? typeExpression = TryParseTypeExpression();
        return FinishNode(
            Factory.NewJSDocReturnTag(
                tagName,
                typeExpression,
                ParseTrailingTagComments(start, NodePos(), indent, indentText)),
            start);
    }

    /// <summary>
    /// Parses a <c>@type</c> tag, optionally suppressing trailing comments for a nested type tag.
    /// </summary>
    private Node ParseTypeTag(
        IReadOnlyList<Node>? previousTags,
        int start,
        Node tagName,
        int indent,
        string indentText)
    {
        if (ContainsTagKind(previousTags, Kind.JSDocTypeTag))
        {
            ParseErrorAtRange(
                new TypeScriptCS.Core.TextRange(tagName.Pos(), Scanner.TokenStart()),
                DiagnosticMessages.X0TagAlreadySpecified,
                NodeAccessors.Text(tagName));
        }

        Node typeExpression = ParseJSDocTypeExpression(mayOmitBraces: true);
        NodeList? comments = null;
        if (indent != -1)
        {
            comments = ParseTrailingTagComments(start, NodePos(), indent, indentText);
        }

        return FinishNode(Factory.NewJSDocTypeTag(tagName, typeExpression, comments), start);
    }

    private static bool ContainsTagKind(IReadOnlyList<Node>? tags, Kind kind)
    {
        if (tags is null)
        {
            return false;
        }

        foreach (Node tag in tags)
        {
            if (tag.Kind == kind)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Parses a <c>@see</c> tag and its optional name reference.
    /// </summary>
    private Node ParseSeeTag(int start, Node tagName, int indent, string indentText)
    {
        bool hasNameReference = (IsIdentifier() && !SourceTextStartsWithAtByte(Scanner.SourceBytes(), Scanner.TokenEnd(), "://"u8))
            || Token == Kind.OpenBraceToken && LookAhead(static parser => parser.NextTokenIsIdentifierOrKeyword());
        Node? nameExpression = hasNameReference ? ParseJSDocNameReference() : null;
        NodeList? comments = ParseTrailingTagComments(start, NodePos(), indent, indentText);
        return FinishNode(Factory.NewJSDocSeeTag(tagName, nameExpression, comments), start);
    }

    /// <summary>
    /// Parses an <c>@implements</c> heritage type reference and trailing comment.
    /// </summary>
    private Node ParseImplementsTag(int start, Node tagName, int margin, string indentText)
    {
        Node className = ParseJSDocHeritageTypeReference();
        return FinishNode(
            Factory.NewJSDocImplementsTag(
                tagName,
                className,
                ParseTrailingTagComments(start, NodePos(), margin, indentText)),
            start);
    }

    /// <summary>
    /// Parses an <c>@augments</c> or <c>@extends</c> heritage type reference and trailing comment.
    /// </summary>
    private Node ParseAugmentsTag(int start, Node tagName, int margin, string indentText)
    {
        Node className = ParseJSDocHeritageTypeReference();
        return FinishNode(
            Factory.NewJSDocAugmentsTag(
                tagName,
                className,
                ParseTrailingTagComments(start, NodePos(), margin, indentText)),
            start);
    }

    /// <summary>
    /// Parses a <c>@satisfies</c> tag with a required brace-delimited type expression.
    /// </summary>
    private Node ParseSatisfiesTag(int start, Node tagName, int margin, string indentText)
    {
        Node typeExpression = ParseJSDocTypeExpression(mayOmitBraces: false);
        NodeList? comments = ParseTrailingTagComments(start, NodePos(), margin, indentText);
        return FinishNode(Factory.NewJSDocSatisfiesTag(tagName, typeExpression, comments), start);
    }

    /// <summary>
    /// Parses an <c>@throws</c> or <c>@exception</c> tag and its optional type expression.
    /// </summary>
    private Node ParseThrowsTag(int start, Node tagName, int margin, string indentText)
    {
        Node? typeExpression = TryParseTypeExpression();
        NodeList? comment = ParseTrailingTagComments(start, NodePos(), margin, indentText);
        return FinishNode(Factory.NewJSDocThrowsTag(tagName, typeExpression, comment), start);
    }

    /// <summary>
    /// Parses a JSDoc <c>@import</c> tag using the existing import clause, module specifier, and attributes parsers.
    /// </summary>
    private Node ParseImportTag(int start, Node tagName, int margin, string indentText)
    {
        int afterImportTagPos = Scanner.TokenFullStart();
        Node? identifier = null;
        if (IsIdentifier())
        {
            identifier = ParseIdentifier();
        }

        Node? importClause = TryParseImportClause(
            identifier,
            afterImportTagPos,
            Kind.TypeKeyword,
            skipJSDocLeadingAsterisks: true);
        Node moduleSpecifier = ParseModuleSpecifier();
        Node? attributes = TryParseImportAttributes();
        NodeList? comments = ParseTrailingTagComments(start, NodePos(), margin, indentText);
        return FinishNode(
            Factory.NewJSDocImportTag(tagName, importClause, moduleSpecifier, attributes, comments),
            start);
    }

    /// <summary>
    /// Parses a JSDoc heritage class reference, optionally surrounded by braces and type arguments.
    /// </summary>
    private Node ParseJSDocHeritageTypeReference()
    {
        bool usedBrace = ParseOptional(Kind.OpenBraceToken);
        int pos = NodePos();
        Node typeName = ParseJSDocIdentifierName(DiagnosticMessages.IdentifierExpected);
        while (ParseOptional(Kind.DotToken))
        {
            Node name = ParseJSDocIdentifierName(DiagnosticMessages.IdentifierExpected);
            typeName = FinishNode(Factory.NewQualifiedName(typeName, name), pos);
        }

        Scanner.SetSkipJSDocLeadingAsterisks(true);
        NodeList? typeArguments = ParseTypeArguments();
        Scanner.SetSkipJSDocLeadingAsterisks(false);
        Node node = FinishNode(Factory.NewTypeReferenceNode(typeName, typeArguments), pos);
        if (usedBrace)
        {
            SkipWhitespace();
            ParseExpected(Kind.CloseBraceToken);
        }

        return node;
    }

    /// <summary>
    /// Parses a tag consisting of a tag name and trailing comment.
    /// </summary>
    private Node ParseSimpleTag(
        int start,
        Func<Node, NodeList?, Node> createTag,
        Node tagName,
        int margin,
        string indentText)
    {
        return FinishNode(
            createTag(tagName, ParseTrailingTagComments(start, NodePos(), margin, indentText)),
            start);
    }

    /// <summary>
    /// Parses a <c>@this</c> tag with its optional type expression.
    /// </summary>
    private Node ParseThisTag(int start, Node tagName, int margin, string indentText)
    {
        Node typeExpression = ParseJSDocTypeExpression(mayOmitBraces: true);
        SkipWhitespace();
        Node result = Factory.NewJSDocThisTag(
            tagName,
            typeExpression,
            ParseTrailingTagComments(start, NodePos(), margin, indentText));
        return FinishNode(result, start);
    }

    /// <summary>
    /// Parses a dotted JSDoc type/namespace name as identifiers or nested module declarations.
    /// </summary>
    private Node? ParseJSDocTypeNameWithNamespace(bool nested)
    {
        int start = Scanner.TokenStart();
        if (!ParserUtilities.TokenIsIdentifierOrKeyword(Token))
        {
            return null;
        }

        Node typeNameOrNamespaceName = ParseJSDocIdentifierName(null);
        if (ParseOptionalJsdoc(Kind.DotToken))
        {
            Node? body = ParseJSDocTypeNameWithNamespace(nested: true);
            Node jsdocNamespaceNode = Factory.NewModuleDeclaration(
                modifiers: null,
                Kind.NamespaceKeyword,
                typeNameOrNamespaceName,
                attributes: null,
                body);
            if (nested)
            {
                jsdocNamespaceNode.Flags |= NodeFlags.NestedNamespace;
            }

            return FinishNode(jsdocNamespaceNode, start);
        }

        if (nested)
        {
            typeNameOrNamespaceName.Flags |= NodeFlags.IdentifierIsInJSDocNamespace;
        }

        return typeNameOrNamespaceName;
    }

    /// <summary>
    /// Parses a <c>@typedef</c> tag, including named type literals and nested property tags.
    /// </summary>
    private Node ParseTypedefTag(int start, Node tagName, int indent, string indentText)
    {
        Node? typeExpression = TryParseTypeExpression();
        SkipWhitespaceOrAsterisk();
        Node? fullName = ParseJSDocTypeNameWithNamespace(nested: false);
        if (fullName is null)
        {
            fullName = ParseJSDocIdentifierName(DiagnosticMessages.IdentifierExpected);
        }

        SkipWhitespace();
        NodeList? comment = ParseTagComments(indent, initialMargin: null, hasInitialMargin: false);

        int end = -1;
        bool hasChildren = false;
        if (typeExpression is null || IsObjectOrObjectArrayTypeReference(NodeAccessors.Type(typeExpression)))
        {
            JSDocTypeTag? childTypeTag = null;
            List<Node>? jsdocPropertyTags = null;
            while (true)
            {
                ParserState state = Mark();
                Node? child = ParseChildPropertyTag(indent);
                if (child is null)
                {
                    Rewind(state);
                    break;
                }

                hasChildren = true;
                switch (child.Kind)
                {
                    case Kind.JSDocTemplateTag:
                        ParseErrorAtRange(
                            NodeAccessors.TagName(child)!.Loc,
                            DiagnosticMessages.AJSDocTemplateTagMayNotFollowATypedefCallbackOrOverloadTag);
                        break;
                    case Kind.JSDocTypeTag:
                        if (childTypeTag is null)
                        {
                            childTypeTag = NodeCasts.AsJSDocTypeTag(child);
                        }
                        else
                        {
                            Diagnostic? lastError = ParseErrorAtCurrentToken(
                                DiagnosticMessages.AJSDocTypedefCommentMayNotContainMultipleTypeTags);
                            if (lastError is not null)
                            {
                                Diagnostic related = AstHelpers.NewDiagnostic(
                                    (SourceFile?)null,
                                    new TypeScriptCS.Core.TextRange(0, 0),
                                    DiagnosticMessages.TheTagWasFirstSpecifiedHere);
                                lastError.AddRelatedInfo(related);
                            }
                        }

                        break;
                    default:
                        (jsdocPropertyTags ??= []).Add(child);
                        break;
                }
            }

            if (hasChildren)
            {
                bool isArrayType = typeExpression is not null
                    && NodeAccessors.Type(typeExpression)?.Kind == Kind.ArrayType;
                Node jsdocTypeLiteral = Factory.NewJSDocTypeLiteral(
                    jsdocPropertyTags?.ToArray(),
                    isArrayType);
                if (childTypeTag?.TypeExpression is not null
                    && !IsObjectOrObjectArrayTypeReference(NodeAccessors.Type(childTypeTag.TypeExpression)))
                {
                    typeExpression = childTypeTag.TypeExpression;
                }
                else
                {
                    int pos = start;
                    if (jsdocPropertyTags is { Count: > 0 })
                    {
                        pos = jsdocPropertyTags[0].Pos();
                    }

                    typeExpression = FinishNode(jsdocTypeLiteral, pos);
                }

                end = typeExpression.End();
            }
        }

        if (end == -1)
        {
            if (hasChildren && typeExpression is not null)
            {
                end = typeExpression.End();
            }
            else if (comment is not null)
            {
                end = NodePos();
            }
            else if (fullName is not null)
            {
                end = fullName.End();
            }
            else if (typeExpression is not null)
            {
                end = typeExpression.End();
            }
            else
            {
                end = tagName.End();
            }
        }

        if (comment is null)
        {
            comment = ParseTrailingTagComments(start, end, indent, indentText);
        }

        Node typedefTag = FinishNodeWithEnd(
            Factory.NewJSDocTypedefTag(tagName, typeExpression, fullName, comment),
            start,
            end);
        if (typeExpression is not null)
        {
            typeExpression.Parent = typedefTag;
        }

        return typedefTag;
    }

    /// <summary>
    /// Parses child JSDoc parameter/property tags belonging to a callback signature.
    /// </summary>
    private NodeList ParseCallbackTagParameters(int indent)
    {
        int pos = NodePos();
        List<Node>? parameters = null;
        while (true)
        {
            ParserState state = Mark();
            Node? child = ParseChildParameterOrPropertyTag(
                PropertyLikeParse.CallbackParameter,
                indent,
                name: null);
            if (child is null)
            {
                Rewind(state);
                break;
            }

            if (child.Kind == Kind.JSDocTemplateTag)
            {
                ParseErrorAtRange(
                    NodeAccessors.TagName(child)!.Loc,
                    DiagnosticMessages.AJSDocTemplateTagMayNotFollowATypedefCallbackOrOverloadTag);
            }
            else
            {
                (parameters ??= []).Add(child);
            }
        }

        return NewNodeList(
            new TypeScriptCS.Core.TextRange(pos, NodePos()),
            parameters?.ToArray());
    }

    /// <summary>
    /// Parses a callback signature, including parameter tags and a trailing return tag.
    /// </summary>
    private Node ParseJSDocSignature(int start, int indent)
    {
        NodeList parameters = ParseCallbackTagParameters(indent);
        Node? returnTag = null;
        ParserState state = Mark();
        if (ParseOptionalJsdoc(Kind.AtToken))
        {
            Node tag = ParseTag(tags: null, indent);
            if (tag.Kind == Kind.JSDocReturnTag)
            {
                returnTag = tag;
            }
        }

        if (returnTag is null)
        {
            Rewind(state);
        }

        return FinishNode(Factory.NewJSDocSignature(null, parameters, returnTag), start);
    }

    /// <summary>
    /// Parses a <c>@callback</c> tag and its synthetic signature.
    /// </summary>
    private Node ParseCallbackTag(int start, Node tagName, int indent, string indentText)
    {
        Node? fullName = ParseJSDocTypeNameWithNamespace(nested: false);
        if (fullName is null)
        {
            fullName = ParseJSDocIdentifierName(DiagnosticMessages.IdentifierExpected);
        }

        SkipWhitespace();
        NodeList? comment = ParseTagComments(indent, initialMargin: null, hasInitialMargin: false);
        Node typeExpression = ParseJSDocSignature(NodePos(), indent);
        if (comment is null)
        {
            comment = ParseTrailingTagComments(start, NodePos(), indent, indentText);
        }

        int end = comment is not null ? NodePos() : typeExpression.End();
        return FinishNodeWithEnd(
            Factory.NewJSDocCallbackTag(tagName, typeExpression, fullName, comment),
            start,
            end);
    }

    /// <summary>
    /// Parses an <c>@overload</c> tag and its synthetic signature.
    /// </summary>
    private Node ParseOverloadTag(int start, Node tagName, int indent, string indentText)
    {
        SkipWhitespace();
        NodeList? comment = ParseTagComments(indent, initialMargin: null, hasInitialMargin: false);
        Node typeExpression = ParseJSDocSignature(start, indent);
        if (comment is null)
        {
            comment = ParseTrailingTagComments(start, NodePos(), indent, indentText);
        }

        int end = comment is not null ? NodePos() : typeExpression.End();
        return FinishNodeWithEnd(
            Factory.NewJSDocOverloadTag(tagName, typeExpression, comment),
            start,
            end);
    }

    private static bool TextsEqual(Node a, Node b)
    {
        while (!AstHelpers.IsIdentifier(a) || !AstHelpers.IsIdentifier(b))
        {
            if (!AstHelpers.IsIdentifier(a)
                && !AstHelpers.IsIdentifier(b)
                && NodeAccessors.Text(NodeCasts.AsQualifiedName(a).Right!) == NodeAccessors.Text(NodeCasts.AsQualifiedName(b).Right!))
            {
                a = NodeCasts.AsQualifiedName(a).Left!;
                b = NodeCasts.AsQualifiedName(b).Left!;
            }
            else
            {
                return false;
            }
        }

        return NodeAccessors.Text(a) == NodeAccessors.Text(b);
    }

    private Node? ParseChildPropertyTag(int indent)
    {
        return ParseChildParameterOrPropertyTag(PropertyLikeParse.Property, indent, name: null);
    }

    /// <summary>
    /// Scans forward through a JSDoc comment for the next child parameter/property tag.
    /// </summary>
    private Node? ParseChildParameterOrPropertyTag(PropertyLikeParse target, int indent, Node? name)
    {
        bool canParseTag = true;
        bool seenAsterisk = false;
        while (true)
        {
            switch (NextTokenJSDoc())
            {
                case Kind.AtToken:
                    if (canParseTag && Scanner.CanFollowJSDocAt())
                    {
                        Node? child = TryParseChildTag(target, indent);
                        Node? childName = child is null ? null : NodeAccessors.Name(child);
                        if (child is not null
                            && name is not null
                            && (child.Kind == Kind.JSDocParameterTag || child.Kind == Kind.JSDocPropertyTag)
                            && !NodeIsMissing(childName)
                            && (AstHelpers.IsIdentifier(childName!)
                                || !TextsEqual(name, NodeCasts.AsQualifiedName(childName!).Left!)))
                        {
                            return null;
                        }

                        return child;
                    }

                    seenAsterisk = false;
                    break;
                case Kind.NewLineTrivia:
                    canParseTag = true;
                    seenAsterisk = false;
                    break;
                case Kind.AsteriskToken:
                    if (seenAsterisk)
                    {
                        canParseTag = false;
                    }

                    seenAsterisk = true;
                    break;
                case Kind.Identifier:
                    canParseTag = false;
                    break;
                case Kind.EndOfFile:
                    return null;
            }
        }
    }

    /// <summary>
    /// Attempts to parse a child tag relevant to a typedef, callback, or overload.
    /// </summary>
    private Node? TryParseChildTag(PropertyLikeParse target, int indent)
    {
        if (Token != Kind.AtToken)
        {
            throw new InvalidOperationException("TryParseChildTag should only be called when at @");
        }

        int start = Scanner.TokenFullStart();
        NextTokenJSDoc();
        Node tagName = ParseJSDocIdentifierName(DiagnosticMessages.IdentifierExpected);
        string indentText = SkipWhitespaceOrAsterisk();
        PropertyLikeParse tagTarget = PropertyLikeParse.None;
        switch (NodeAccessors.Text(tagName))
        {
            case "type":
                if (target == PropertyLikeParse.Property)
                {
                    return ParseTypeTag(null, start, tagName, indent: -1, indentText: string.Empty);
                }

                break;
            case "prop":
            case "property":
                tagTarget = PropertyLikeParse.Property;
                break;
            case "arg":
            case "argument":
            case "param":
                tagTarget = PropertyLikeParse.Parameter | PropertyLikeParse.CallbackParameter;
                break;
            case "template":
                return ParseTemplateTag(start, tagName, indent, indentText);
            case "this":
                return ParseThisTag(start, tagName, indent, indentText);
            default:
                return null;
        }

        if ((target & tagTarget) == 0)
        {
            return null;
        }

        return ParseParameterOrPropertyTag(start, tagName, target, indent);
    }

    /// <summary>
    /// Parses one JSDoc template type parameter, including optional brackets, modifiers, and default.
    /// </summary>
    private Node? ParseTemplateTagTypeParameter()
    {
        int typeParameterPos = NodePos();
        bool isBracketed = ParseOptionalJsdoc(Kind.OpenBracketToken);
        if (isBracketed)
        {
            SkipWhitespace();
        }

        ModifierList? modifiers = ParseModifiersEx(
            allowDecorators: false,
            permitConstAsModifier: true,
            stopOnStartOfClassStaticBlock: false);
        Node name = ParseJSDocIdentifierName(
            DiagnosticMessages.UnexpectedTokenATypeParameterNameWasExpectedWithoutCurlyBraces);
        Node? defaultType = null;
        if (isBracketed)
        {
            SkipWhitespace();
            ParseExpected(Kind.EqualsToken);
            NodeFlags saveContextFlags = ContextFlags;
            SetContextFlags(NodeFlags.JSDoc, true);
            defaultType = ParseJSDocType();
            ContextFlags = saveContextFlags;
            ParseExpected(Kind.CloseBracketToken);
        }

        if (NodeIsMissing(name))
        {
            return null;
        }

        return FinishNode(
            Factory.NewTypeParameterDeclaration(modifiers, name, constraint: null, expression: null, defaultType),
            typeParameterPos);
    }

    /// <summary>
    /// Parses the comma-separated type parameter list of a <c>@template</c> tag.
    /// </summary>
    private NodeList ParseTemplateTagTypeParameters()
    {
        List<Node>? nodes = null;
        do
        {
            SkipWhitespace();
            Node? node = ParseTemplateTagTypeParameter();
            if (node is not null)
            {
                (nodes ??= []).Add(node);
            }

            SkipWhitespaceOrAsterisk();
        }
        while (ParseOptionalJsdoc(Kind.CommaToken));

        return new NodeList
        {
            Loc = new TypeScriptCS.Core.TextRange(0, 0),
            Nodes = nodes?.ToArray(),
        };
    }

    /// <summary>
    /// Parses a <c>@template</c> tag, including an optional constraint and type parameters.
    /// </summary>
    private Node ParseTemplateTag(int start, Node tagName, int indent, string indentText)
    {
        Node? constraint = null;
        if (Token == Kind.OpenBraceToken)
        {
            constraint = ParseJSDocTypeExpression(mayOmitBraces: false);
        }

        NodeList typeParameters = ParseTemplateTagTypeParameters();
        Node result = Factory.NewJSDocTemplateTag(
            tagName,
            constraint,
            typeParameters,
            ParseTrailingTagComments(start, NodePos(), indent, indentText));
        return FinishNode(result, start);
    }

    /// <summary>
    /// Consumes one JSDoc token when it matches the requested kind.
    /// </summary>
    private bool ParseOptionalJsdoc(Kind kind)
    {
        if (Token == kind)
        {
            NextTokenJSDoc();
            return true;
        }

        return false;
    }

    /// <summary>
    /// Parses a dotted JSDoc entity name, accepting and discarding postfix empty array brackets.
    /// </summary>
    private Node ParseJSDocEntityName(Message? diagnosticMessage)
    {
        Node entity = ParseJSDocIdentifierName(diagnosticMessage);
        if (ParseOptional(Kind.OpenBracketToken))
        {
            ParseExpected(Kind.CloseBracketToken);
        }

        while (ParseOptional(Kind.DotToken))
        {
            Node name = ParseJSDocIdentifierName(DiagnosticMessages.IdentifierExpected);
            if (ParseOptional(Kind.OpenBracketToken))
            {
                ParseExpected(Kind.CloseBracketToken);
            }

            int pos = entity.Pos();
            entity = FinishNode(Factory.NewQualifiedName(entity, name), pos);
        }

        return entity;
    }

    /// <summary>
    /// Parses one identifier or keyword in JSDoc token mode with upstream missing-name diagnostics.
    /// </summary>
    private Node ParseJSDocIdentifierName(Message? diagnosticMessage)
    {
        if (!ParserUtilities.TokenIsIdentifierOrKeyword(Token))
        {
            if (diagnosticMessage is not null)
            {
                ParseErrorAtCurrentToken(diagnosticMessage);
            }
            else if (IsReservedWord(Token))
            {
                ParseErrorAtCurrentToken(
                    DiagnosticMessages.IdentifierExpected0IsAReservedWordThatCannotBeUsedHere,
                    Scanner.TokenText());
            }

            return FinishNode(NewIdentifier(string.Empty), NodePos());
        }

        int pos = Scanner.TokenStart();
        int end = Scanner.TokenEnd();
        string text = Scanner.TokenValue();
        NextTokenJSDoc();
        return FinishNodeWithEnd(NewIdentifier(text), pos, end);
    }

    private static bool NodeIsMissing(Node? node)
    {
        return node is null
            || node.Loc.Pos == node.Loc.End
                && node.Loc.Pos >= 0
                && node.Kind != Kind.EndOfFile;
    }
}
