// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/printer/printer.go (Tokens/Keywords, Literals, Names).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated token, literal, identifier, binding, and modifier emission to C#.

using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Printer.Literals;
using TypeScriptCS.Printer.Writer;
using AstTools = TypeScriptCS.Ast.Ast;
using ScannerClass = TypeScriptCS.Scanner.Scanner;

namespace TypeScriptCS.Printer.Emit;

internal sealed partial class Printer
{
    private int WriteTokenText(Kind token, WriteKind writeKind, int pos)
    {
        string tokenString = ScannerClass.TokenToString(token);
        WriteAs(tokenString, writeKind);
        if (EmitUtilities.PositionIsSynthesized(pos))
        {
            return pos;
        }

        return unchecked(pos + JsStringEncoding.GetByteLength(tokenString));
    }

    private int EmitToken(Kind token, int pos, WriteKind writeKind, Node contextNode)
    {
        return EmitTokenEx(token, pos, writeKind, contextNode, TokenEmitFlags.None);
    }

    private int EmitTokenEx(
        Kind token,
        int pos,
        WriteKind writeKind,
        Node contextNode,
        TokenEmitFlags flags)
    {
        PrinterState state = EnterToken(token, pos, contextNode, flags, out pos);
        pos = WriteTokenText(token, writeKind, pos);
        ExitToken(token, pos, contextNode, state);
        return pos;
    }

    private void EmitKeywordNode(Node? node)
    {
        EmitKeywordNodeEx(node, TokenEmitFlags.None);
    }

    private void EmitKeywordNodeEx(Node? node, TokenEmitFlags flags)
    {
        if (node is null)
        {
            return;
        }

        PrinterState state = EnterTokenNode(node, flags);
        WriteTokenText(node.Kind, WriteKind.Keyword, node.Pos());
        ExitTokenNode(node, state);
    }

    private void EmitPunctuationNode(Node? node)
    {
        EmitPunctuationNodeEx(node, TokenEmitFlags.None);
    }

    private void EmitPunctuationNodeEx(Node? node, TokenEmitFlags flags)
    {
        if (node is null)
        {
            return;
        }

        PrinterState state = EnterTokenNode(node, flags);
        WriteTokenText(node.Kind, WriteKind.Punctuation, node.Pos());
        ExitTokenNode(node, state);
    }

    private void EmitTokenNode(Node? node)
    {
        EmitTokenNodeEx(node, TokenEmitFlags.None);
    }

    private void EmitTokenNodeEx(Node? node, TokenEmitFlags flags)
    {
        if (node is null)
        {
            return;
        }

        if (AstTools.IsKeywordKind(node.Kind))
        {
            EmitKeywordNodeEx(node, flags);
        }
        else if (AstTools.IsPunctuationKind(node.Kind))
        {
            EmitPunctuationNodeEx(node, flags);
        }
        else
        {
            throw new InvalidOperationException("Unexpected TokenNode: " + node.KindString());
        }
    }

    private void EmitLiteral(Node node, GetLiteralTextFlags flags)
    {
        if (Options.NeverAsciiEscape)
        {
            flags |= GetLiteralTextFlags.NeverAsciiEscape;
        }

        if (Options.TerminateUnterminatedLiterals)
        {
            flags |= GetLiteralTextFlags.TerminateUnterminatedLiterals;
        }

        string text = GetLiteralTextOfNode(node, sourceFile: null, flags)!;
        Writer.WriteStringLiteral(text);
    }

    private void EmitNumericLiteral(NumericLiteral node)
    {
        PrinterState state = EnterNode(node);
        EmitLiteral(node, GetLiteralTextFlags.None);
        ExitNode(node, state);
    }

    private void EmitBigIntLiteral(BigIntLiteral node)
    {
        PrinterState state = EnterNode(node);
        EmitLiteral(node, GetLiteralTextFlags.None);
        ExitNode(node, state);
    }

    private void EmitStringLiteral(StringLiteral node)
    {
        PrinterState state = EnterNode(node);
        EmitLiteral(node, GetLiteralTextFlags.None);
        ExitNode(node, state);
    }

    private void EmitNoSubstitutionTemplateLiteral(NoSubstitutionTemplateLiteral node)
    {
        PrinterState state = EnterNode(node);
        EmitLiteral(node, GetLiteralTextFlags.None);
        ExitNode(node, state);
    }

    private void EmitRegularExpressionLiteral(RegularExpressionLiteral node)
    {
        PrinterState state = EnterNode(node);
        EmitLiteral(node, GetLiteralTextFlags.None);
        ExitNode(node, state);
    }

    private void EmitTemplateHead(TemplateHead node)
    {
        PrinterState state = EnterNode(node);
        EmitLiteral(node, GetLiteralTextFlags.None);
        ExitNode(node, state);
    }

    private void EmitTemplateMiddle(TemplateMiddle node)
    {
        PrinterState state = EnterNode(node);
        EmitLiteral(node, GetLiteralTextFlags.None);
        ExitNode(node, state);
    }

    private void EmitTemplateTail(TemplateTail node)
    {
        PrinterState state = EnterNode(node);
        EmitLiteral(node, GetLiteralTextFlags.None);
        ExitNode(node, state);
    }

    private void EmitTemplateMiddleTail(Node node)
    {
        switch (node.Kind)
        {
            case Kind.TemplateMiddle:
                EmitTemplateMiddle((TemplateMiddle)node);
                break;
            case Kind.TemplateTail:
                EmitTemplateTail((TemplateTail)node);
                break;
        }
    }

    private void EmitIdentifierText(Identifier node)
    {
        SourceFile? file = AstTools.GetSourceFileOfNode(node);
        if (file is not null && _currentSourceFile is not null &&
            !file.FileName.Equals(_currentSourceFile.FileName))
        {
            throw new InvalidOperationException("Identifier belongs to a different source file.");
        }

        string text = GetTextOfNode(node, includeTrivia: false);
        if (_idToSymbol.TryGetValue(node, out Symbol? symbol))
        {
            WriteSymbol(text, symbol);
        }
        else
        {
            Write(text);
        }

        EmitDisplayTypeArguments(node, _emitContext.DisplayTypeArguments(node));
    }

    private void EmitIdentifierName(Identifier node)
    {
        PrinterState state = EnterNode(node);
        EmitIdentifierText(node);
        ExitNode(node, state);
    }

    private void EmitIdentifierNameNode(Node? node)
    {
        if (node is null)
        {
            return;
        }

        EmitIdentifierName((Identifier)node);
    }

    private void EmitDisplayTypeArguments(Node parentNode, NodeList? typeArguments)
    {
        if (typeArguments is null)
        {
            return;
        }

        EmitList(
            node => EmitDisplayTypeArgument(node),
            parentNode,
            typeArguments,
            ListFormat.TypeArguments);
    }

    private void EmitDisplayTypeArgument(Node node)
    {
        if (node.Kind == Kind.TypeParameter)
        {
            EmitTypeParameter((TypeParameterDeclaration)node);
            return;
        }

        EmitTypeArgument(node);
    }

    private void EmitIdentifierReference(Identifier node)
    {
        PrinterState state = EnterNode(node);
        EmitIdentifierText(node);
        ExitNode(node, state);
    }

    private void EmitBindingIdentifier(Identifier node)
    {
        PrinterState state = EnterNode(node);
        EmitIdentifierText(node);
        ExitNode(node, state);
    }

    private void EmitLabelIdentifier(Identifier node)
    {
        PrinterState state = EnterNode(node);
        EmitIdentifierText(node);
        ExitNode(node, state);
    }

    private void EmitPrivateIdentifier(PrivateIdentifier node)
    {
        PrinterState state = EnterNode(node);
        Write(GetTextOfNode(node, includeTrivia: false));
        ExitNode(node, state);
    }

    private void EmitQualifiedName(QualifiedName node)
    {
        PrinterState state = EnterNode(node);
        EmitEntityName(node.Left!);
        WritePunctuation(".");
        EmitMemberName(node.Right);
        ExitNode(node, state);
    }

    private void EmitComputedPropertyName(ComputedPropertyName node)
    {
        PrinterState state = EnterNode(node);
        WritePunctuation("[");
        EmitExpression(node.Expression!, OperatorPrecedence.DisallowComma);
        WritePunctuation("]");
        ExitNode(node, state);
    }

    private void EmitEntityName(Node node)
    {
        switch (node.Kind)
        {
            case Kind.Identifier:
                EmitIdentifierReference((Identifier)node);
                break;
            case Kind.QualifiedName:
                EmitQualifiedName((QualifiedName)node);
                break;
            default:
                throw new InvalidOperationException("Unexpected EntityName: " + node.KindString());
        }
    }

    private void EmitBindingName(Node? node)
    {
        if (node is null)
        {
            return;
        }

        switch (node.Kind)
        {
            case Kind.Identifier:
                EmitBindingIdentifier((Identifier)node);
                break;
            case Kind.ObjectBindingPattern:
            case Kind.ArrayBindingPattern:
                EmitBindingPattern((BindingPattern)node);
                break;
            default:
                throw new InvalidOperationException("Unexpected BindingName: " + node.KindString());
        }
    }

    private void EmitPropertyName(Node? node)
    {
        if (node is null)
        {
            return;
        }

        WriteKind savedWriteKind = _writeKind;
        _writeKind = WriteKind.Property;
        switch (node.Kind)
        {
            case Kind.Identifier:
                EmitIdentifierName((Identifier)node);
                break;
            case Kind.PrivateIdentifier:
                EmitPrivateIdentifier((PrivateIdentifier)node);
                break;
            case Kind.StringLiteral:
                EmitStringLiteral((StringLiteral)node);
                break;
            case Kind.NoSubstitutionTemplateLiteral:
                EmitNoSubstitutionTemplateLiteral((NoSubstitutionTemplateLiteral)node);
                break;
            case Kind.NumericLiteral:
                EmitNumericLiteral((NumericLiteral)node);
                break;
            case Kind.BigIntLiteral:
                EmitBigIntLiteral((BigIntLiteral)node);
                break;
            case Kind.ComputedPropertyName:
                EmitComputedPropertyName((ComputedPropertyName)node);
                break;
            default:
                throw new InvalidOperationException("Unexpected PropertyName: " + node.KindString());
        }

        _writeKind = savedWriteKind;
    }

    private void EmitMemberName(Node? node)
    {
        if (node is null)
        {
            return;
        }

        switch (node.Kind)
        {
            case Kind.Identifier:
                EmitIdentifierName((Identifier)node);
                break;
            case Kind.PrivateIdentifier:
                EmitPrivateIdentifier((PrivateIdentifier)node);
                break;
            default:
                throw new InvalidOperationException("Unexpected MemberName: " + node.KindString());
        }
    }

    private void EmitModuleName(Node? node)
    {
        if (node is null)
        {
            return;
        }

        switch (node.Kind)
        {
            case Kind.Identifier:
                EmitBindingIdentifier((Identifier)node);
                break;
            case Kind.StringLiteral:
                EmitStringLiteral((StringLiteral)node);
                break;
            default:
                throw new InvalidOperationException("Unexpected ModuleName: " + node.KindString());
        }
    }

    private void EmitModuleExportName(Node? node)
    {
        if (node is null)
        {
            return;
        }

        switch (node.Kind)
        {
            case Kind.Identifier:
                EmitIdentifierName((Identifier)node);
                break;
            case Kind.StringLiteral:
                EmitStringLiteral((StringLiteral)node);
                break;
            default:
                throw new InvalidOperationException("Unexpected ModuleExportName: " + node.KindString());
        }
    }

    private void EmitImportAttributeName(Node node)
    {
        switch (node.Kind)
        {
            case Kind.Identifier:
                EmitIdentifierName((Identifier)node);
                break;
            case Kind.StringLiteral:
                EmitStringLiteral((StringLiteral)node);
                break;
            default:
                throw new InvalidOperationException("Unexpected ImportAttributeName: " + node.KindString());
        }
    }

    private void EmitNestedModuleName(Node? node)
    {
        if (node is null)
        {
            return;
        }

        switch (node.Kind)
        {
            case Kind.Identifier:
                EmitIdentifierName((Identifier)node);
                break;
            case Kind.StringLiteral:
                EmitStringLiteral((StringLiteral)node);
                break;
            default:
                throw new InvalidOperationException("Unexpected ModuleName: " + node.KindString());
        }
    }

    private void EmitBindingPattern(BindingPattern node)
    {
        if (node.Kind == Kind.ObjectBindingPattern)
        {
            EmitObjectBindingPattern(node);
        }
        else
        {
            EmitArrayBindingPattern(node);
        }
    }

    private void EmitObjectBindingPattern(BindingPattern node)
    {
        PrinterState state = EnterNode(node);
        WritePunctuation("{");
        EmitList(EmitBindingElementNode, node, node.Elements, ListFormat.ObjectBindingPatternElements);
        WritePunctuation("}");
        ExitNode(node, state);
    }

    private void EmitArrayBindingPattern(BindingPattern node)
    {
        PrinterState state = EnterNode(node);
        WritePunctuation("[");
        EmitList(EmitBindingElementNode, node, node.Elements, ListFormat.ArrayBindingPatternElements);
        WritePunctuation("]");
        ExitNode(node, state);
    }

    private void EmitBindingElement(BindingElement node)
    {
        PrinterState state = EnterNode(node);
        EmitTokenNode(node.DotDotDotToken);
        if (node.PropertyName is not null)
        {
            EmitPropertyName(node.PropertyName);
            WritePunctuation(":");
            WriteSpace();
        }

        if (node.Name is not null)
        {
            EmitBindingName(node.Name);
            EmitInitializer(node.Initializer, node.Name.End(), node);
        }

        ExitNode(node, state);
    }

    private void EmitBindingElementNode(Node node)
    {
        EmitBindingElement((BindingElement)node);
    }

    private int EmitModifierList(Node parentNode, ModifierList? modifiers, bool allowDecorators)
    {
        Node[]? modifierNodes = modifiers?.Nodes;
        if (modifiers is null || modifierNodes is null || modifierNodes.Length == 0)
        {
            return parentNode.Pos();
        }

        if (modifierNodes.All(node => node is not null && EmitUtilities.IsModifier(node)))
        {
            EmitList(EmitKeywordNodeForList, parentNode, modifiers, ListFormat.Modifiers);
        }
        else if (modifierNodes.All(node => node is not null && node.Kind == Kind.Decorator))
        {
            if (!allowDecorators)
            {
                return parentNode.Pos();
            }

            EmitList(EmitModifierLikeForList, parentNode, modifiers, ListFormat.Decorators);
        }
        else
        {
            Handlers.OnBeforeEmitNodeList?.Invoke(modifiers);
            const int ModeNone = 0;
            const int ModeModifiers = 1;
            const int ModeDecorators = 2;
            int lastMode = ModeNone;
            int mode = ModeNone;
            int start = 0;
            int pos = 0;
            while (start < modifierNodes.Length)
            {
                while (pos < modifierNodes.Length)
                {
                    Node lastModifier = modifierNodes[pos]!;
                    mode = lastModifier.Kind == Kind.Decorator ? ModeDecorators : ModeModifiers;
                    if (lastMode == ModeNone)
                    {
                        lastMode = mode;
                    }
                    else if (mode != lastMode)
                    {
                        break;
                    }

                    pos++;
                }

                TextRange textRange = new(-1, -1);
                if (start == 0)
                {
                    textRange = new TextRange(modifiers.Pos(), textRange.End);
                }

                if (pos == modifierNodes.Length - 1)
                {
                    textRange = new TextRange(textRange.Pos, modifiers.End());
                }

                if (allowDecorators || lastMode == ModeModifiers)
                {
                    Node[] slice = new Node[pos - start];
                    Array.Copy(modifierNodes, start, slice, 0, slice.Length);
                    EmitListItems(
                        EmitModifierLikeForList,
                        parentNode,
                        slice,
                        lastMode == ModeModifiers ? ListFormat.Modifiers : ListFormat.Decorators,
                        hasTrailingComma: false,
                        textRange);
                }

                start = pos;
                lastMode = mode;
                pos++;
            }

            Handlers.OnAfterEmitNodeList?.Invoke(modifiers);
        }

        return EmitUtilities.GreatestEnd(parentNode.Pos(), modifiers.Nodes is { Length: > 0 } ? modifiers.Nodes[^1] : null);
    }

    private void EmitKeywordNodeForList(Node node)
    {
        EmitKeywordNode(node);
    }

    private void EmitModifierLikeForList(Node node)
    {
        EmitModifierLike(node);
    }

    private void EmitDecorator(Decorator node)
    {
        PrinterState state = EnterNode(node);
        WritePunctuation("@");
        EmitExpression(node.Expression!, OperatorPrecedence.LeftHandSide);
        ExitNode(node, state);
    }

    private void EmitModifierLike(Node node)
    {
        switch (node.Kind)
        {
            case Kind.Decorator:
                EmitDecorator((Decorator)node);
                break;
            default:
                if (EmitUtilities.IsModifier(node))
                {
                    EmitKeywordNode(node);
                }
                else
                {
                    throw new InvalidOperationException("Unhandled ModifierLike: " + node.KindString());
                }

                break;
        }
    }
}
