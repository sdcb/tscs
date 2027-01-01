// Derived from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/parser/parser.go. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated template literals, template spans, template types,
// tagged-template parsing, and their parser integration seams to C# for TypeScriptCS.

using TypeScriptCS.Ast;
using TypeScriptCS.Diagnostics;
using CoreTextRange = TypeScriptCS.Core.TextRange;
using ScannerClass = TypeScriptCS.Scanner.Scanner;
using ScannerUtf8 = TypeScriptCS.Scanner.ScannerUTF8;

namespace TypeScriptCS.Parser;

/// <summary>
/// Parses template literal types, template expressions and spans, and tagged templates.
/// </summary>
internal partial class Parser
{
    /// <summary>
    /// Parses the interpolation expression after <c>${</c> when the expression-parser slice is supplied.
    /// The callback must implement upstream <c>parseExpressionAllowIn</c> semantics.
    /// </summary>
    internal Func<Node>? ParseExpressionAllowInHook;

    /// <summary>
    /// Applies the post-finish JavaScript syntax check to a tagged template when that parser slice is supplied.
    /// </summary>
    internal Func<Node, Node>? CheckJSSyntaxHook;

    /// <summary>
    /// Parses a template literal type, including its head and typed interpolation spans.
    /// </summary>
    internal Node ParseTemplateType()
    {
        int pos = NodePos();
        return FinishNode(
            Factory.NewTemplateLiteralTypeNode(
                ParseTemplateHead(false /*isTaggedTemplate*/),
                ParseTemplateTypeSpans()),
            pos);
    }

    /// <summary>
    /// Parses a template head, rescanning invalid untagged escape sequences before creating the node.
    /// </summary>
    internal Node ParseTemplateHead(bool isTaggedTemplate)
    {
        if (!isTaggedTemplate && (Scanner.TokenFlags() & TokenFlags.IsInvalid) != 0)
        {
            ReScanTemplateToken(false /*isTaggedTemplate*/);
        }

        int pos = NodePos();
        Node result = Factory.NewTemplateHead(
            Scanner.TokenValue(),
            GetTemplateLiteralRawText(2 /*endLength*/),
            Scanner.TokenFlags());
        NextToken();
        return FinishNode(result, pos);
    }

    /// <summary>
    /// Returns the raw template token text without its leading delimiter or closing delimiter.
    /// </summary>
    internal string GetTemplateLiteralRawText(int endLength)
    {
        ReadOnlySpan<byte> tokenText = Scanner.TokenTextBytes();
        if ((Scanner.TokenFlags() & TokenFlags.Unterminated) != 0)
        {
            endLength = 0;
        }

        return ScannerUtf8.Decode(tokenText[1..(tokenText.Length - endLength)]);
    }

    /// <summary>
    /// Parses all spans of a template literal type until the terminating template tail.
    /// </summary>
    internal NodeList ParseTemplateTypeSpans()
    {
        int pos = NodePos();
        var list = new List<Node>();
        while (true)
        {
            Node span = ParseTemplateTypeSpan();
            list.Add(span);
            if (((TemplateLiteralTypeSpan)span).Literal!.Kind != Kind.TemplateMiddle)
            {
                break;
            }
        }

        return NewNodeList(new CoreTextRange(pos, NodePos()), list.ToArray());
    }

    /// <summary>
    /// Parses one template literal type span, consisting of a type followed by a template middle or tail.
    /// </summary>
    internal Node ParseTemplateTypeSpan()
    {
        int pos = NodePos();
        return FinishNode(
            Factory.NewTemplateLiteralTypeSpan(
                ParseTypeForTemplate(),
                ParseLiteralOfTemplateSpan(false /*isTaggedTemplate*/)),
            pos);
    }

    /// <summary>
    /// Parses the template middle or tail following an interpolation expression or type.
    /// </summary>
    internal Node ParseLiteralOfTemplateSpan(bool isTaggedTemplate)
    {
        if (Token == Kind.CloseBraceToken)
        {
            ReScanTemplateToken(isTaggedTemplate);
            return ParseTemplateMiddleOrTail();
        }

        ParseErrorAtCurrentToken(DiagnosticMessages.X0Expected, ScannerClass.TokenToString(Kind.CloseBraceToken));
        return FinishNode(Factory.NewTemplateTail(string.Empty, string.Empty, TokenFlags.None), NodePos());
    }

    /// <summary>
    /// Creates a template middle or tail node from the current rescanned token and advances the scanner.
    /// </summary>
    internal Node ParseTemplateMiddleOrTail()
    {
        int pos = NodePos();
        Node result;
        if (Token == Kind.TemplateMiddle)
        {
            result = Factory.NewTemplateMiddle(
                Scanner.TokenValue(),
                GetTemplateLiteralRawText(2 /*endLength*/),
                Scanner.TokenFlags());
        }
        else
        {
            result = Factory.NewTemplateTail(
                Scanner.TokenValue(),
                GetTemplateLiteralRawText(1 /*endLength*/),
                Scanner.TokenFlags());
        }

        NextToken();
        return FinishNode(result, pos);
    }

    /// <summary>
    /// Parses the template portion of a tagged template whose tag has already been parsed.
    /// </summary>
    internal Node ParseTaggedTemplateRest(int pos, Node tag, Node? questionDotToken, NodeList? typeArguments)
    {
        Node template;
        if (Token == Kind.NoSubstitutionTemplateLiteral)
        {
            ReScanTemplateToken(true /*isTaggedTemplate*/);
            template = ParseLiteralExpression();
        }
        else
        {
            template = ParseTemplateExpression(true /*isTaggedTemplate*/);
        }

        bool isOptionalChain = questionDotToken is not null
            || (tag.Flags & NodeFlags.OptionalChain) != 0;
        Node result = FinishNode(
            Factory.NewTaggedTemplateExpression(
                tag,
                questionDotToken,
                typeArguments,
                template,
                isOptionalChain ? NodeFlags.OptionalChain : NodeFlags.None),
            pos);
        return CheckJSSyntaxForTemplate(result);
    }

    /// <summary>
    /// Parses a template expression beginning at its template head.
    /// </summary>
    internal Node ParseTemplateExpression(bool isTaggedTemplate)
    {
        int pos = NodePos();
        return FinishNode(
            Factory.NewTemplateExpression(
                ParseTemplateHead(isTaggedTemplate),
                ParseTemplateSpans(isTaggedTemplate)),
            pos);
    }

    /// <summary>
    /// Parses template spans in source order until the span whose literal is a template tail.
    /// </summary>
    internal NodeList ParseTemplateSpans(bool isTaggedTemplate)
    {
        int pos = NodePos();
        var list = new List<Node>();
        while (true)
        {
            Node span = ParseTemplateSpan(isTaggedTemplate);
            list.Add(span);
            if (((TemplateSpan)span).Literal!.Kind != Kind.TemplateMiddle)
            {
                break;
            }
        }

        return NewNodeList(new CoreTextRange(pos, NodePos()), list.ToArray());
    }

    /// <summary>
    /// Parses one template span, consisting of an interpolation expression and its following middle or tail.
    /// </summary>
    internal Node ParseTemplateSpan(bool isTaggedTemplate)
    {
        int pos = NodePos();
        Node expression = ParseExpressionAllowInForTemplate();
        Node literal = ParseLiteralOfTemplateSpan(isTaggedTemplate);
        return FinishNode(Factory.NewTemplateSpan(expression, literal), pos);
    }

    /// <summary>
    /// Reparents an expression and its type arguments after tagged-template or call absorption.
    /// </summary>
    internal void UnparseExpressionWithTypeArguments(Node? expression, NodeList? typeArguments, Node result)
    {
        // Force overwrite the Parent of the expression and type arguments to erase the fact that they
        // may have originally been parsed as an ExpressionWithTypeArguments and parented to such.
        if (expression is not null)
        {
            expression.Parent = result;
        }

        if (typeArguments?.Nodes is not null)
        {
            foreach (Node argument in typeArguments.Nodes)
            {
                argument.Parent = result;
            }
        }
    }

    /// <summary>
    /// Invokes the integrated expression parser for a template interpolation expression.
    /// </summary>
    private Node ParseExpressionAllowInForTemplate()
    {
        Func<Node> parseExpressionAllowIn = ParseExpressionAllowInHook
            ?? throw new NotSupportedException("ParseExpressionAllowIn is not integrated yet.");
        return parseExpressionAllowIn();
    }

    /// <summary>
    /// Invokes the integrated type parser for a template literal type span.
    /// </summary>
    private Node ParseTypeForTemplate()
    {
        Func<Node?> parseType = ParseTypeHook
            ?? throw new NotSupportedException("ParseType is not integrated yet.");
        return parseType()
            ?? throw new InvalidOperationException("ParseType returned null while parsing a template literal type.");
    }

    /// <summary>
    /// Invokes the integrated JavaScript syntax check after constructing a tagged template.
    /// </summary>
    private Node CheckJSSyntaxForTemplate(Node node)
    {
        Func<Node, Node> checkJSSyntax = CheckJSSyntaxHook
            ?? throw new NotSupportedException("CheckJSSyntax is not integrated yet.");
        return checkJSSyntax(node);
    }
}
