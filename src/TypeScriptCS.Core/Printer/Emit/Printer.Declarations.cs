// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/printer/printer.go (Type Members, Declarations, Enum).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated interface, type alias, enum, type-member, and signature printing to C#.

using TypeScriptCS.Ast;

namespace TypeScriptCS.Printer.Emit;

internal sealed partial class Printer
{
    private void EmitPropertySignature(PropertySignatureDeclaration node)
    {
        PrinterState state = EnterNode(node);
        EmitModifierList(node, node.Modifiers, allowDecorators: false);
        EmitPropertyName(node.Name);
        EmitTokenNode(node.PostfixToken);
        EmitTypeAnnotation(node.Type);
        WriteTrailingSemicolon();
        ExitNode(node, state);
    }

    private void EmitMethodSignature(MethodSignatureDeclaration node)
    {
        PrinterState state = EnterNode(node);
        EmitModifierList(node, node.Modifiers, allowDecorators: false);
        EmitPropertyName(node.Name);
        EmitTokenNode(node.PostfixToken);
        bool indented = ShouldEmitIndented(node);
        IncreaseIndentIf(indented);
        EmitSignature(node);
        WriteTrailingSemicolon();
        DecreaseIndentIf(indented);
        ExitNode(node, state);
    }

    private void EmitCallSignature(CallSignatureDeclaration node)
    {
        PrinterState state = EnterNode(node);
        bool indented = ShouldEmitIndented(node);
        IncreaseIndentIf(indented);
        EmitSignature(node);
        WriteTrailingSemicolon();
        DecreaseIndentIf(indented);
        ExitNode(node, state);
    }

    private void EmitConstructSignature(ConstructSignatureDeclaration node)
    {
        PrinterState state = EnterNode(node);
        WriteKeyword("new");
        WriteSpace();
        bool indented = ShouldEmitIndented(node);
        IncreaseIndentIf(indented);
        EmitSignature(node);
        WriteTrailingSemicolon();
        DecreaseIndentIf(indented);
        ExitNode(node, state);
    }

    private void EmitParametersForIndexSignature(Node parentNode, NodeList? parameters)
    {
        EmitList(
            EmitParameterDeclarationNodeForList,
            parentNode,
            parameters,
            ListFormat.IndexSignatureParameters);
    }

    private void EmitIndexSignature(IndexSignatureDeclaration node)
    {
        PrinterState state = EnterNode(node);
        EmitModifierList(node, node.Modifiers, allowDecorators: false);
        bool indented = ShouldEmitIndented(node);
        IncreaseIndentIf(indented);
        EmitParametersForIndexSignature(node, node.Parameters);
        EmitTypeAnnotation(node.Type);
        WriteTrailingSemicolon();
        DecreaseIndentIf(indented);
        ExitNode(node, state);
    }

    private void EmitNotEmittedTypeElement(NotEmittedTypeElement node)
    {
        ExitNode(node, EnterNode(node));
    }

    private void EmitTypeElement(Node node)
    {
        switch (node.Kind)
        {
            case Kind.PropertySignature:
                EmitPropertySignature((PropertySignatureDeclaration)node);
                break;
            case Kind.MethodSignature:
                EmitMethodSignature((MethodSignatureDeclaration)node);
                break;
            case Kind.CallSignature:
                EmitCallSignature((CallSignatureDeclaration)node);
                break;
            case Kind.ConstructSignature:
                EmitConstructSignature((ConstructSignatureDeclaration)node);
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
            case Kind.NotEmittedTypeElement:
                EmitNotEmittedTypeElement((NotEmittedTypeElement)node);
                break;
            default:
                throw new InvalidOperationException("Unexpected TypeElement: " + node.KindString());
        }
    }

    private void EmitInterfaceDeclaration(InterfaceDeclaration node)
    {
        PrinterState state = EnterNode(node);
        EmitModifierList(node, node.Modifiers, allowDecorators: false);
        WriteKeyword("interface");
        WriteSpace();
        EmitBindingIdentifier((Identifier)node.Name!);
        EmitTypeParameters(node, node.TypeParameters);
        EmitList(EmitHeritageClauseNode, node, node.HeritageClauses, ListFormat.HeritageClauses);
        WriteSpace();
        WritePunctuation("{");
        EmitList(EmitTypeElement, node, node.Members, ListFormat.InterfaceMembers);
        WritePunctuation("}");
        ExitNode(node, state);
    }

    private void EmitTypeAliasDeclaration(TypeAliasDeclaration node)
    {
        PrinterState state = EnterNode(node);
        EmitModifierList(node, node.Modifiers, allowDecorators: false);
        WriteKeyword("type");
        WriteSpace();
        EmitBindingIdentifier((Identifier)node.Name!);
        EmitTypeParameters(node, node.TypeParameters);
        WriteSpace();
        WritePunctuation("=");
        WriteSpace();
        EmitTypeNodeOutsideExtends(node.Type!);
        WriteTrailingSemicolon();
        ExitNode(node, state);
    }

    private void EmitEnumDeclaration(EnumDeclaration node)
    {
        PrinterState state = EnterNode(node);
        EmitModifierList(node, node.Modifiers, allowDecorators: false);
        WriteKeyword("enum");
        WriteSpace();
        EmitBindingIdentifier((Identifier)node.Name!);
        WriteSpace();
        WritePunctuation("{");
        EmitList(EmitEnumMemberNode, node, node.Members, ListFormat.EnumMembers);
        WritePunctuation("}");
        ExitNode(node, state);
    }

    private void EmitEnumMember(EnumMember node)
    {
        PrinterState state = EnterNode(node);
        EmitPropertyName(node.Name);
        EmitInitializer(node.Initializer, node.Name!.End(), node);
        ExitNode(node, state);
    }

    private void EmitEnumMemberNode(Node node)
    {
        EmitEnumMember((EnumMember)node);
    }
}
