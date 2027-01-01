// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/printer/printer.go (Class elements and heritage clauses).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated JavaScript class expressions/declarations, fields, methods, and accessors to C#.

using TypeScriptCS.Ast;

namespace TypeScriptCS.Printer.Emit;

internal sealed partial class Printer
{
    private void EmitClassDeclaration(ClassDeclaration node)
    {
        PrinterState state = EnterNode(node);
        int pos = EmitModifierList(node, node.Modifiers, allowDecorators: true);
        EmitToken(Kind.ClassKeyword, pos, WriteKind.Keyword, node);
        if (node.Name is not null)
        {
            WriteSpace();
            EmitIdentifierName((Identifier)node.Name);
        }

        bool indented = ShouldEmitIndented(node);
        IncreaseIndentIf(indented);
        EmitTypeParameters(node, node.TypeParameters);
        EmitList(EmitHeritageClauseNode, node, node.HeritageClauses, ListFormat.ClassHeritageClauses);
        WriteSpace();
        WritePunctuation("{");
        EmitList(EmitClassElement, node, node.Members, ListFormat.ClassMembers);
        WritePunctuation("}");
        DecreaseIndentIf(indented);
        ExitNode(node, state);
    }

    private void EmitClassExpression(ClassExpression node)
    {
        PrinterState state = EnterNode(node);
        int pos = EmitModifierList(node, node.Modifiers, allowDecorators: true);
        EmitToken(Kind.ClassKeyword, pos, WriteKind.Keyword, node);
        if (node.Name is not null)
        {
            WriteSpace();
            EmitIdentifierName((Identifier)node.Name);
        }

        bool indented = ShouldEmitIndented(node);
        IncreaseIndentIf(indented);
        EmitTypeParameters(node, node.TypeParameters);
        EmitList(EmitHeritageClauseNode, node, node.HeritageClauses, ListFormat.ClassHeritageClauses);
        WriteSpace();
        WritePunctuation("{");
        EmitList(EmitClassElement, node, node.Members, ListFormat.ClassMembers);
        WritePunctuation("}");
        DecreaseIndentIf(indented);
        ExitNode(node, state);
    }

    private void EmitHeritageClause(HeritageClause node)
    {
        PrinterState state = EnterNode(node);
        WriteSpace();
        EmitToken(node.Token, node.Pos(), WriteKind.Keyword, node);
        WriteSpace();
        EmitList(EmitHeritageClauseElement, node, node.Types, ListFormat.HeritageClauseTypes);
        ExitNode(node, state);
    }

    private void EmitHeritageClauseNode(Node node)
    {
        EmitHeritageClause((HeritageClause)node);
    }

    private void EmitHeritageClauseElement(Node node)
    {
        switch (node.Kind)
        {
            case Kind.ExpressionWithTypeArguments:
                EmitExpressionWithTypeArguments((ExpressionWithTypeArguments)node);
                break;
            case Kind.TypeReference:
                EmitTypeReference((TypeReferenceNode)node);
                break;
            default:
                throw UnsupportedNode("heritage clause element", node);
        }
    }

    private void EmitExpressionWithTypeArguments(ExpressionWithTypeArguments node)
    {
        PrinterState state = EnterNode(node);
        EmitExpression(node.Expression!, OperatorPrecedence.Member);
        EmitTypeArguments(node, node.TypeArguments);
        ExitNode(node, state);
    }

    private void EmitPropertyDeclaration(PropertyDeclaration node)
    {
        PrinterState state = EnterNode(node);
        EmitModifierList(node, node.Modifiers, allowDecorators: true);
        EmitPropertyName(node.Name);
        EmitTokenNode(node.PostfixToken);
        EmitTypeAnnotation(node.Type);
        EmitInitializer(
            node.Initializer,
            EmitUtilities.GreatestEnd(node.Name!.End(), node.Type, node.PostfixToken),
            node);
        WriteTrailingSemicolon();
        ExitNode(node, state);
    }

    private void EmitMethodDeclaration(MethodDeclaration node)
    {
        PrinterState state = EnterNode(node);
        EmitModifierList(node, node.Modifiers, allowDecorators: true);
        EmitTokenNode(node.AsteriskToken);
        EmitPropertyName(node.Name);
        EmitTokenNode(node.PostfixToken);
        bool indented = ShouldEmitIndented(node);
        IncreaseIndentIf(indented);
        EmitSignature(node);
        EmitFunctionBodyNode(node.Body);
        DecreaseIndentIf(indented);
        ExitNode(node, state);
    }

    private void EmitClassStaticBlockDeclaration(ClassStaticBlockDeclaration node)
    {
        PrinterState state = EnterNode(node);
        WriteKeyword("static");
        EmitFunctionBodyNode(node.Body);
        ExitNode(node, state);
    }

    private void EmitConstructor(ConstructorDeclaration node)
    {
        PrinterState state = EnterNode(node);
        EmitModifierList(node, node.Modifiers, allowDecorators: false);
        WriteKeyword("constructor");
        bool indented = ShouldEmitIndented(node);
        IncreaseIndentIf(indented);
        EmitSignature(node);
        EmitFunctionBodyNode(node.Body);
        DecreaseIndentIf(indented);
        ExitNode(node, state);
    }

    private void EmitAccessorDeclaration(Kind token, Node node)
    {
        IAccessorDeclarationBase accessor = (IAccessorDeclarationBase)node;
        PrinterState state = EnterNode(node);
        int pos = EmitModifierList(node, accessor.Modifiers, allowDecorators: true);
        EmitToken(token, pos, WriteKind.Keyword, node);
        WriteSpace();
        EmitPropertyName(accessor.Name);
        bool indented = ShouldEmitIndented(node);
        IncreaseIndentIf(indented);
        EmitSignature(node);
        EmitFunctionBodyNode(accessor.Body);
        DecreaseIndentIf(indented);
        ExitNode(node, state);
    }

    private void EmitSemicolonClassElement(SemicolonClassElement node)
    {
        PrinterState state = EnterNode(node);
        WriteTrailingSemicolon();
        ExitNode(node, state);
    }

    private void EmitClassElement(Node node)
    {
        switch (node.Kind)
        {
            case Kind.PropertyDeclaration:
                EmitPropertyDeclaration((PropertyDeclaration)node);
                break;
            case Kind.MethodDeclaration:
                EmitMethodDeclaration((MethodDeclaration)node);
                break;
            case Kind.ClassStaticBlockDeclaration:
                EmitClassStaticBlockDeclaration((ClassStaticBlockDeclaration)node);
                break;
            case Kind.Constructor:
                EmitConstructor((ConstructorDeclaration)node);
                break;
            case Kind.GetAccessor:
                EmitAccessorDeclaration(Kind.GetKeyword, node);
                break;
            case Kind.SetAccessor:
                EmitAccessorDeclaration(Kind.SetKeyword, node);
                break;
            case Kind.IndexSignature:
                EmitIndexSignature((IndexSignatureDeclaration)node);
                break;
            case Kind.SemicolonClassElement:
                EmitSemicolonClassElement((SemicolonClassElement)node);
                break;
            case Kind.NotEmittedStatement:
                EmitNotEmittedStatement((NotEmittedStatement)node);
                break;
            case Kind.JSTypeAliasDeclaration:
                EmitTypeAliasDeclaration((TypeAliasDeclaration)node);
                break;
            default:
                throw UnsupportedNode("class element", node);
        }
    }
}
