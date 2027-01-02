// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/printer/printer.go (type-node token layout and
// precedence) and internal/checker/printer.go (printer entry-point state).
// Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: adds the basic type-node dispatch to the existing
// TypeScriptCS Printer partial class. It reuses the already ported printer
// writer, comments, lists, tokens, keywords, literals, and expressions while
// preserving upstream type precedence, type-literal member layout, optional
// property markers, readonly modifiers, and synthesized UTF-8 positions.

using System;
using TypeScriptCS.Ast;
using TypeScriptCS.Printer.Writer;
using AstTools = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Printer.Emit;

internal sealed partial class Printer
{
    /// <summary>Writes one display type node through the real printer state machine.</summary>
    internal void WriteTypeDisplay(Node node, SourceFile? sourceFile, EmitTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(writer);

        SourceFile? savedCurrentSourceFile = _currentSourceFile;
        EmitTextWriter? savedWriter = _writer;
        System.Collections.Generic.Dictionary<string, Node>? savedUniqueHelperNames = _uniqueHelperNames;
        bool savedSourceMapsDisabled = _sourceMapsDisabled;

        _sourceMapsDisabled = true;
        SetSourceFile(sourceFile);
        if (Options.OmitTrailingSemicolon)
        {
            writer = TrailingSemicolonDeferringWriter.GetTrailingSemicolonDeferringWriter(writer);
        }

        _writer = writer;
        _writer.Clear();
        EmitDisplayTypeNode(node, TypePrecedence.Lowest);

        _currentSourceFile = savedCurrentSourceFile;
        _writer = savedWriter;
        _uniqueHelperNames = savedUniqueHelperNames;
        _sourceMapsDisabled = savedSourceMapsDisabled;
    }

    private void EmitDisplayTypeNode(Node node, TypePrecedence precedence)
    {
        bool parens = AstTools.GetTypeNodePrecedence(node) < precedence;
        if (parens)
        {
            WritePunctuation("(");
        }

        switch (node.Kind)
        {
            case Kind.AnyKeyword:
            case Kind.UnknownKeyword:
            case Kind.NumberKeyword:
            case Kind.BigIntKeyword:
            case Kind.ObjectKeyword:
            case Kind.BooleanKeyword:
            case Kind.StringKeyword:
            case Kind.SymbolKeyword:
            case Kind.VoidKeyword:
            case Kind.UndefinedKeyword:
            case Kind.NeverKeyword:
            case Kind.IntrinsicKeyword:
                EmitKeywordNode(node);
                break;
            case Kind.TypeReference:
                EmitDisplayTypeReference((TypeReferenceNode)node);
                break;
            case Kind.ArrayType:
                EmitDisplayArrayType((ArrayTypeNode)node);
                break;
            case Kind.TupleType:
                EmitDisplayTupleType((TupleTypeNode)node);
                break;
            case Kind.OptionalType:
                EmitDisplayOptionalType((OptionalTypeNode)node);
                break;
            case Kind.RestType:
                EmitDisplayRestType((RestTypeNode)node);
                break;
            case Kind.UnionType:
                EmitDisplayUnionType((UnionTypeNode)node);
                break;
            case Kind.IntersectionType:
                EmitDisplayIntersectionType((IntersectionTypeNode)node);
                break;
            case Kind.ParenthesizedType:
                EmitDisplayParenthesizedType((ParenthesizedTypeNode)node);
                break;
            case Kind.ThisType:
                EmitDisplayThisType((ThisTypeNode)node);
                break;
            case Kind.TypeOperator:
                EmitDisplayTypeOperator((TypeOperatorNode)node);
                break;
            case Kind.LiteralType:
                EmitDisplayLiteralType((LiteralTypeNode)node);
                break;
            case Kind.NamedTupleMember:
                EmitDisplayNamedTupleMember((NamedTupleMember)node);
                break;
            case Kind.TypeLiteral:
                EmitDisplayTypeLiteral((TypeLiteralNode)node);
                break;
            default:
                throw new NotSupportedException(
                    $"Printer/TypeDisplay does not implement type node '{node.KindString()}'.");
        }

        if (parens)
        {
            WritePunctuation(")");
        }
    }

    private void EmitDisplayTypeReference(TypeReferenceNode node)
    {
        PrinterState state = EnterNode(node);
        EmitEntityName(node.TypeName!);
        EmitTypeDisplayArguments(node, node.TypeArguments);
        ExitNode(node, state);
    }

    private void EmitTypeDisplayArguments(Node parentNode, NodeList? typeArguments)
    {
        if (typeArguments is null)
        {
            return;
        }

        EmitList(
            argument => EmitDisplayTypeNode(argument, TypePrecedence.Lowest),
            parentNode,
            typeArguments,
            ListFormat.TypeArguments);
    }

    private void EmitDisplayArrayType(ArrayTypeNode node)
    {
        PrinterState state = EnterNode(node);
        EmitDisplayTypeNode(node.ElementType!, TypePrecedence.Postfix);
        WritePunctuation("[");
        WritePunctuation("]");
        ExitNode(node, state);
    }

    private void EmitDisplayTupleElementType(Node node)
    {
        EmitDisplayTypeNode(node, TypePrecedence.Lowest);
    }

    private void EmitDisplayTupleType(TupleTypeNode node)
    {
        PrinterState state = EnterNode(node);
        EmitToken(Kind.OpenBracketToken, node.Pos(), WriteKind.Punctuation, node);
        ListFormat flags = ShouldEmitOnSingleLine(node)
            ? ListFormat.SingleLineTupleTypeElements
            : ListFormat.MultiLineTupleTypeElements;
        EmitList(
            EmitDisplayTupleElementType,
            node,
            node.Elements,
            flags | ListFormat.NoSpaceIfEmpty);
        EmitToken(
            Kind.CloseBracketToken,
            node.Elements!.End(),
            WriteKind.Punctuation,
            node);
        ExitNode(node, state);
    }

    private void EmitDisplayRestType(RestTypeNode node)
    {
        PrinterState state = EnterNode(node);
        WritePunctuation("...");
        EmitDisplayTypeNode(node.Type!, TypePrecedence.Lowest);
        ExitNode(node, state);
    }

    private void EmitDisplayOptionalType(OptionalTypeNode node)
    {
        PrinterState state = EnterNode(node);
        EmitDisplayTypeNode(node.Type!, TypePrecedence.Postfix);
        WritePunctuation("?");
        ExitNode(node, state);
    }

    private void EmitDisplayNamedTupleMember(NamedTupleMember node)
    {
        PrinterState state = EnterNode(node);
        EmitPunctuationNode(node.DotDotDotToken);
        EmitIdentifierName((Identifier)node.Name!);
        EmitPunctuationNode(node.QuestionToken);
        EmitToken(
            Kind.ColonToken,
            EmitUtilities.GreatestEnd(node.Name!.End(), node.QuestionToken),
            WriteKind.Punctuation,
            node);
        WriteSpace();
        EmitDisplayTypeNode(node.Type!, TypePrecedence.Lowest);
        ExitNode(node, state);
    }

    private void EmitDisplayTypeLiteral(TypeLiteralNode node)
    {
        PrinterState state = EnterNode(node);
        WritePunctuation("{");
        ListFormat flags = ShouldEmitOnSingleLine(node)
            ? ListFormat.SingleLineTypeLiteralMembers
            : ListFormat.MultiLineTypeLiteralMembers;
        EmitList(
            EmitDisplayTypeElement,
            node,
            node.Members,
            flags | ListFormat.NoSpaceIfEmpty);
        WritePunctuation("}");
        ExitNode(node, state);
    }

    private void EmitDisplayTypeElement(Node node)
    {
        if (node.Kind != Kind.PropertySignature)
        {
            throw new NotSupportedException(
                $"Printer/TypeDisplay does not implement type element '{node.KindString()}'.");
        }

        EmitDisplayPropertySignature((PropertySignatureDeclaration)node);
    }

    private void EmitDisplayPropertySignature(PropertySignatureDeclaration node)
    {
        PrinterState state = EnterNode(node);
        EmitModifierList(node, node.Modifiers, allowDecorators: false);
        EmitPropertyName(node.Name);
        EmitTokenNode(node.PostfixToken);
        if (node.Type is not null)
        {
            WritePunctuation(":");
            WriteSpace();
            EmitDisplayTypeNode(node.Type, TypePrecedence.Lowest);
        }

        WriteTrailingSemicolon();
        ExitNode(node, state);
    }

    private void EmitDisplayUnionTypeConstituent(Node node)
    {
        EmitDisplayTypeNode(node, TypePrecedence.TypeOperator);
    }

    private void EmitDisplayUnionType(UnionTypeNode node)
    {
        PrinterState state = EnterNode(node);
        EmitList(
            EmitDisplayUnionTypeConstituent,
            node,
            node.Types,
            ListFormat.UnionTypeConstituents);
        ExitNode(node, state);
    }

    private void EmitDisplayIntersectionTypeConstituent(Node node)
    {
        EmitDisplayTypeNode(node, TypePrecedence.TypeOperator);
    }

    private void EmitDisplayIntersectionType(IntersectionTypeNode node)
    {
        PrinterState state = EnterNode(node);
        EmitList(
            EmitDisplayIntersectionTypeConstituent,
            node,
            node.Types,
            ListFormat.IntersectionTypeConstituents);
        ExitNode(node, state);
    }

    private void EmitDisplayParenthesizedType(ParenthesizedTypeNode node)
    {
        PrinterState state = EnterNode(node);
        WritePunctuation("(");
        EmitDisplayTypeNode(node.Type!, TypePrecedence.Lowest);
        WritePunctuation(")");
        ExitNode(node, state);
    }

    private void EmitDisplayThisType(ThisTypeNode node)
    {
        PrinterState state = EnterNode(node);
        WriteKeyword("this");
        ExitNode(node, state);
    }

    private void EmitDisplayTypeOperator(TypeOperatorNode node)
    {
        PrinterState state = EnterNode(node);
        EmitToken(node.Operator, node.Pos(), WriteKind.Keyword, node);
        WriteSpace();
        EmitDisplayTypeNode(
            node.Type!,
            node.Operator == Kind.ReadonlyKeyword
                ? TypePrecedence.Postfix
                : TypePrecedence.TypeOperator);
        ExitNode(node, state);
    }

    private void EmitDisplayLiteralType(LiteralTypeNode node)
    {
        PrinterState state = EnterNode(node);
        EmitExpression(node.Literal!, OperatorPrecedence.Comma);
        ExitNode(node, state);
    }
}
