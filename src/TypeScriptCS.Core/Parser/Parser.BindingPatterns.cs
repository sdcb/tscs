// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/parser/parser.go. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated binding-pattern and binding-element parsing to a C# parser partial with internal delegates for adjacent parser slices.

using TypeScriptCS.Ast;

namespace TypeScriptCS.Parser;

/// <summary>
/// Parses array and object binding patterns and their elements.
/// </summary>
internal partial class Parser
{
    /// <summary>
    /// Overrides property-name parsing while parsing an object binding element when supplied.
    /// </summary>
    internal Func<Node>? ParsePropertyNameHook;

    /// <summary>
    /// Parses an array binding pattern using the neighboring list, pattern, and initializer delegates.
    /// </summary>
    internal Node ParseArrayBindingPatternCore()
    {
        int pos = NodePos();
        ParseExpected(Kind.OpenBracketToken);
        NodeFlags saveContextFlags = ContextFlags;
        SetContextFlags(NodeFlags.DisallowInContext, false);
        NodeList? elements = ParseDelimitedList(
            ParsingContext.ArrayBindingElements,
            static parser => parser.ParseArrayBindingElement());
        ContextFlags = saveContextFlags;
        ParseExpected(Kind.CloseBracketToken);
        return FinishNode(Factory.NewBindingPattern(Kind.ArrayBindingPattern, elements), pos);
    }

    /// <summary>
    /// Parses one array binding element, including elisions, rest tokens, patterns, and initializers.
    /// </summary>
    internal Node ParseArrayBindingElement()
    {
        int pos = NodePos();
        Node? dotDotDotToken = null;
        Node? name = null;
        Node? initializer = null;
        if (Token != Kind.CommaToken)
        {
            // These are all null for a missing element.
            dotDotDotToken = ParseOptionalToken(Kind.DotDotDotToken);
            name = ParseIdentifierOrPattern();
            initializer = ParseInitializer();
        }

        return FinishNode(Factory.NewBindingElement(dotDotDotToken, null /*propertyName*/, name, initializer), pos);
    }

    /// <summary>
    /// Parses an object binding pattern using the neighboring list, property-name, pattern, and initializer delegates.
    /// </summary>
    internal Node ParseObjectBindingPatternCore()
    {
        int pos = NodePos();
        ParseExpected(Kind.OpenBraceToken);
        NodeFlags saveContextFlags = ContextFlags;
        SetContextFlags(NodeFlags.DisallowInContext, false);
        NodeList? elements = ParseDelimitedList(
            ParsingContext.ObjectBindingElements,
            static parser => parser.ParseObjectBindingElement());
        ContextFlags = saveContextFlags;
        ParseExpected(Kind.CloseBraceToken);
        return FinishNode(Factory.NewBindingPattern(Kind.ObjectBindingPattern, elements), pos);
    }

    /// <summary>
    /// Parses one object binding element, including shorthand and renamed property bindings, rest tokens, patterns, and initializers.
    /// </summary>
    internal Node ParseObjectBindingElement()
    {
        int pos = NodePos();
        Node? dotDotDotToken = ParseOptionalToken(Kind.DotDotDotToken);
        bool tokenIsIdentifier = IsBindingIdentifier();
        Node? propertyName = ParsePropertyNameHook is { } parsePropertyName
            ? parsePropertyName()
            : ParseBindingPatternPropertyName();
        Node? name;
        if (tokenIsIdentifier && Token != Kind.ColonToken)
        {
            name = propertyName;
            propertyName = null;
        }
        else
        {
            ParseExpected(Kind.ColonToken);
            name = ParseIdentifierOrPattern();
        }

        Node? initializer = ParseInitializer();
        return FinishNode(Factory.NewBindingElement(dotDotDotToken, propertyName, name, initializer), pos);
    }

    /// <summary>
    /// Parses a property name for an object binding element without requiring an external property-name parser.
    /// </summary>
    private Node ParseBindingPatternPropertyName()
    {
        bool saveHasAwaitIdentifier = StatementHasAwaitIdentifier;
        Node propertyName = ParseBindingPatternPropertyNameWorker(allowComputedPropertyNames: true);
        StatementHasAwaitIdentifier = saveHasAwaitIdentifier;
        return propertyName;
    }

    /// <summary>
    /// Parses a literal, computed, private, or identifier property name for an object binding element.
    /// </summary>
    private Node ParseBindingPatternPropertyNameWorker(bool allowComputedPropertyNames)
    {
        if (Token is Kind.StringLiteral or Kind.NumericLiteral or Kind.BigIntLiteral)
        {
            return ParseLiteralExpression();
        }

        if (allowComputedPropertyNames && Token == Kind.OpenBracketToken)
        {
            return ParseBindingPatternComputedPropertyName();
        }

        if (Token == Kind.PrivateIdentifier)
        {
            return ParsePrivateIdentifier();
        }

        return ParseIdentifierName();
    }

    /// <summary>
    /// Fails explicitly for a computed binding property when no property-name parser override is supplied.
    /// </summary>
    private Node ParseBindingPatternComputedPropertyName()
    {
        throw new NotSupportedException(
            "ParsePropertyName is not integrated yet for computed property names.");
    }
}
