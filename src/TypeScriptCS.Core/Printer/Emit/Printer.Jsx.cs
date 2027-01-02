// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/printer/printer.go (JSX).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated JSX elements, fragments, attributes, expressions, names, and raw text printing to C#.

using TypeScriptCS.Ast;
using TypeScriptCS.Core;

namespace TypeScriptCS.Printer.Emit;

internal sealed partial class Printer
{
    private void EmitJsxElement(JsxElement node)
    {
        PrinterState state = EnterNode(node);
        EmitJsxOpeningElement((JsxOpeningElement)node.OpeningElement!);
        EmitList(EmitJsxChild, node, node.Children, ListFormat.JsxElementOrFragmentChildren);
        EmitJsxClosingElement((JsxClosingElement)node.ClosingElement!);
        ExitNode(node, state);
    }

    private void EmitJsxSelfClosingElement(JsxSelfClosingElement node)
    {
        PrinterState state = EnterNode(node);
        WritePunctuation("<");
        EmitJsxTagName(node.TagName!);
        EmitTypeArguments(node, node.TypeArguments);
        WriteSpace();
        EmitJsxAttributes((JsxAttributes)node.Attributes!);
        WritePunctuation("/>");
        ExitNode(node, state);
    }

    private void EmitJsxFragment(JsxFragment node)
    {
        PrinterState state = EnterNode(node);
        EmitJsxOpeningFragment((JsxOpeningFragment)node.OpeningFragment!);
        EmitList(EmitJsxChild, node, node.Children, ListFormat.JsxElementOrFragmentChildren);
        EmitJsxClosingFragment((JsxClosingFragment)node.ClosingFragment!);
        ExitNode(node, state);
    }

    private void EmitJsxOpeningElement(JsxOpeningElement node)
    {
        PrinterState state = EnterNode(node);
        WritePunctuation("<");
        bool indented = WriteLineSeparatorsAndIndentBefore(node.TagName!, node);
        EmitJsxTagName(node.TagName!);
        EmitTypeArguments(node, node.TypeArguments);
        int propertyCount = ((JsxAttributes)node.Attributes!).Properties?.Nodes?.Length ?? 0;
        if (propertyCount > 0)
        {
            WriteSpace();
        }

        EmitJsxAttributes((JsxAttributes)node.Attributes);
        WriteLineSeparatorsAfter(node.Attributes!, node);
        DecreaseIndentIf(indented);
        WritePunctuation(">");
        ExitNode(node, state);
    }

    private void EmitJsxClosingElement(JsxClosingElement node)
    {
        PrinterState state = EnterNode(node);
        WritePunctuation("</");
        EmitJsxTagName(node.TagName!);
        WritePunctuation(">");
        ExitNode(node, state);
    }

    private void EmitJsxOpeningFragment(JsxOpeningFragment node)
    {
        PrinterState state = EnterNode(node);
        WritePunctuation("<");
        WritePunctuation(">");
        ExitNode(node, state);
    }

    private void EmitJsxClosingFragment(JsxClosingFragment node)
    {
        PrinterState state = EnterNode(node);
        WritePunctuation("</");
        WritePunctuation(">");
        ExitNode(node, state);
    }

    private void EmitJsxText(JsxText node)
    {
        PrinterState state = EnterNode(node);
        WriteLiteral(node.Text);
        ExitNode(node, state);
    }

    private void EmitJsxAttributes(JsxAttributes node)
    {
        PrinterState state = EnterNode(node);
        EmitList(EmitJsxAttributeLike, node, node.Properties, ListFormat.JsxElementAttributes);
        ExitNode(node, state);
    }

    private void EmitJsxAttribute(JsxAttribute node)
    {
        PrinterState state = EnterNode(node);
        EmitJsxAttributeName(node.Name!);
        if (node.Initializer is not null)
        {
            WritePunctuation("=");
            EmitJsxAttributeValue(node.Initializer);
        }

        ExitNode(node, state);
    }

    private void EmitJsxSpreadAttribute(JsxSpreadAttribute node)
    {
        PrinterState state = EnterNode(node);
        WritePunctuation("{...");
        EmitExpression(node.Expression!, OperatorPrecedence.Lowest);
        WritePunctuation("}");
        ExitNode(node, state);
    }

    private void EmitJsxAttributeLike(Node node)
    {
        switch (node.Kind)
        {
            case Kind.JsxAttribute:
                EmitJsxAttribute((JsxAttribute)node);
                break;
            case Kind.JsxSpreadAttribute:
                EmitJsxSpreadAttribute((JsxSpreadAttribute)node);
                break;
            default:
                throw new InvalidOperationException("Unhandled JsxAttributeLike: " + node.KindString());
        }
    }

    private void EmitJsxExpression(JsxExpression node)
    {
        PrinterState state = EnterNode(node);
        if (node.Expression is not null ||
            (!_commentsDisabled &&
             !EmitUtilities.NodeIsSynthesized(node) &&
             HasCommentsAtPosition(node.Pos())))
        {
            bool indented = _currentSourceFile is not null &&
                            !EmitUtilities.NodeIsSynthesized(node) &&
                            EmitUtilities.GetLinesBetweenPositions(
                                _currentSourceFile,
                                node.Pos(),
                                node.End()) != 0;
            IncreaseIndentIf(indented);
            int end = EmitToken(Kind.OpenBraceToken, node.Pos(), WriteKind.Punctuation, node);
            EmitTokenNode(node.DotDotDotToken);
            if (node.Expression is not null)
            {
                EmitExpression(node.Expression, OperatorPrecedence.DisallowComma);
            }

            EmitToken(
                Kind.CloseBraceToken,
                EmitUtilities.GreatestEnd(end, node.Expression, node.DotDotDotToken),
                WriteKind.Punctuation,
                node);
            DecreaseIndentIf(indented);
        }

        ExitNode(node, state);
    }

    private void EmitJsxNamespacedName(JsxNamespacedName node)
    {
        PrinterState state = EnterNode(node);
        EmitIdentifierName((Identifier)node.Namespace!);
        WritePunctuation(":");
        EmitIdentifierName((Identifier)node.Name!);
        ExitNode(node, state);
    }

    private void EmitJsxChild(Node node)
    {
        switch (node.Kind)
        {
            case Kind.JsxText:
                EmitJsxText((JsxText)node);
                break;
            case Kind.JsxExpression:
                EmitJsxExpression((JsxExpression)node);
                break;
            case Kind.JsxElement:
                EmitJsxElement((JsxElement)node);
                break;
            case Kind.JsxSelfClosingElement:
                EmitJsxSelfClosingElement((JsxSelfClosingElement)node);
                break;
            case Kind.JsxFragment:
                EmitJsxFragment((JsxFragment)node);
                break;
            default:
                throw new InvalidOperationException("Unhandled JsxChild: " + node.KindString());
        }
    }

    private void EmitJsxTagName(Node node)
    {
        switch (node.Kind)
        {
            case Kind.Identifier:
                EmitIdentifierReference((Identifier)node);
                break;
            case Kind.ThisKeyword:
                EmitKeywordExpression(node);
                break;
            case Kind.JsxNamespacedName:
                EmitJsxNamespacedName((JsxNamespacedName)node);
                break;
            case Kind.PropertyAccessExpression:
                EmitPropertyAccessExpression((PropertyAccessExpression)node);
                break;
            default:
                throw new InvalidOperationException("Unhandled JsxTagName: " + node.KindString());
        }
    }

    private void EmitJsxAttributeName(Node node)
    {
        switch (node.Kind)
        {
            case Kind.Identifier:
                EmitIdentifierName((Identifier)node);
                break;
            case Kind.JsxNamespacedName:
                EmitJsxNamespacedName((JsxNamespacedName)node);
                break;
            default:
                throw new InvalidOperationException("Unhandled JsxAttributeName: " + node.KindString());
        }
    }

    private void EmitJsxAttributeValue(Node node)
    {
        switch (node.Kind)
        {
            case Kind.StringLiteral:
                EmitStringLiteral((StringLiteral)node);
                break;
            case Kind.JsxExpression:
                EmitJsxExpression((JsxExpression)node);
                break;
            case Kind.JsxElement:
                EmitJsxElement((JsxElement)node);
                break;
            case Kind.JsxSelfClosingElement:
                EmitJsxSelfClosingElement((JsxSelfClosingElement)node);
                break;
            case Kind.JsxFragment:
                EmitJsxFragment((JsxFragment)node);
                break;
            default:
                EmitExpression(node, OperatorPrecedence.Lowest);
                break;
        }
    }
}
