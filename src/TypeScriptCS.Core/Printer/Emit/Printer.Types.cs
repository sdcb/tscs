// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/printer/printer.go (Types, Type parameters, Signature elements).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated TypeScript type-node precedence and printing to C#.

using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using AstTools = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Printer.Emit;

internal sealed partial class Printer
{
    private void EmitTypeParameter(TypeParameterDeclaration node)
    {
        PrinterState state = EnterNode(node);
        EmitModifierList(node, node.Modifiers, allowDecorators: false);
        EmitBindingIdentifier((Identifier)node.Name!);
        if (node.Constraint is not null)
        {
            WriteSpace();
            WriteKeyword("extends");
            WriteSpace();
            EmitTypeNodeOutsideExtends(node.Constraint);
        }

        if (node.DefaultType is not null)
        {
            WriteSpace();
            WriteOperator("=");
            WriteSpace();
            EmitTypeNodeOutsideExtends(node.DefaultType);
        }

        ExitNode(node, state);
    }

    private void EmitTypePredicateParameterName(Node node)
    {
        switch (node.Kind)
        {
            case Kind.Identifier:
                EmitIdentifierReference((Identifier)node);
                break;
            case Kind.ThisType:
                EmitThisType((ThisTypeNode)node);
                break;
            default:
                throw new InvalidOperationException("Unexpected TypePredicateParameterName: " + node.KindString());
        }
    }

    private void EmitTypePredicate(TypePredicateNode node)
    {
        PrinterState state = EnterNode(node);
        if (node.AssertsModifier is not null)
        {
            EmitTokenNode(node.AssertsModifier);
            WriteSpace();
        }

        EmitTypePredicateParameterName(node.ParameterName!);
        if (node.Type is not null)
        {
            WriteSpace();
            WriteKeyword("is");
            WriteSpace();
            EmitTypeNodeOutsideExtends(node.Type);
        }

        ExitNode(node, state);
    }

    private void EmitTypeReference(TypeReferenceNode node)
    {
        PrinterState state = EnterNode(node);
        EmitEntityName(node.TypeName!);
        EmitTypeArguments(node, node.TypeArguments);
        ExitNode(node, state);
    }

    private void EmitReturnType(Node? node)
    {
        if (node is null)
        {
            return;
        }

        WritePunctuation("=>");
        WriteSpace();
        if (_inExtends &&
            node.Kind == Kind.InferType &&
            ((TypeParameterDeclaration)((InferTypeNode)node).TypeParameter!).Constraint is not null)
        {
            EmitTypeNodePreservingExtends(node, TypePrecedence.Highest);
        }
        else
        {
            EmitTypeNodePreservingExtends(node, TypePrecedence.Lowest);
        }
    }

    private void EmitFunctionType(FunctionTypeNode node)
    {
        PrinterState state = EnterNode(node);
        bool indented = ShouldEmitIndented(node);
        IncreaseIndentIf(indented);
        EmitSignatureTypeArgumentsOrParameters(node);
        EmitParameters(node, node.Parameters);
        WriteSpace();
        EmitReturnType(node.Type);
        DecreaseIndentIf(indented);
        ExitNode(node, state);
    }

    private void EmitConstructorType(ConstructorTypeNode node)
    {
        PrinterState state = EnterNode(node);
        EmitModifierList(node, node.Modifiers, allowDecorators: false);
        WriteKeyword("new");
        WriteSpace();
        bool indented = ShouldEmitIndented(node);
        IncreaseIndentIf(indented);
        EmitSignatureTypeArgumentsOrParameters(node);
        EmitParameters(node, node.Parameters);
        WriteSpace();
        EmitReturnType(node.Type);
        DecreaseIndentIf(indented);
        ExitNode(node, state);
    }

    private void EmitTypeQuery(TypeQueryNode node)
    {
        PrinterState state = EnterNode(node);
        WriteKeyword("typeof");
        WriteSpace();
        EmitEntityName(node.ExprName!);
        EmitTypeArguments(node, node.TypeArguments);
        ExitNode(node, state);
    }

    private void EmitTypeLiteral(TypeLiteralNode node)
    {
        PrinterState state = EnterNode(node);
        WritePunctuation("{");
        ListFormat flags = ShouldEmitOnSingleLine(node)
            ? ListFormat.SingleLineTypeLiteralMembers
            : ListFormat.MultiLineTypeLiteralMembers;
        EmitList(EmitTypeElement, node, node.Members, flags | ListFormat.NoSpaceIfEmpty);
        WritePunctuation("}");
        ExitNode(node, state);
    }

    private void EmitArrayType(ArrayTypeNode node)
    {
        PrinterState state = EnterNode(node);
        EmitPostfixTypeOperand(node.ElementType!, node);
        WritePunctuation("[");
        WritePunctuation("]");
        ExitNode(node, state);
    }

    private void EmitPostfixTypeOperand(Node operand, Node parent)
    {
        if (EmitUtilities.IsParseTreeNode(parent) && operand.Kind == Kind.TypeQuery)
        {
            EmitTypeNode(operand, TypePrecedence.TypeOperator);
            return;
        }

        EmitTypeNode(operand, TypePrecedence.Postfix);
    }

    private void EmitTupleElementType(Node node)
    {
        EmitTypeNodeOutsideExtends(node);
    }

    private void EmitTupleType(TupleTypeNode node)
    {
        PrinterState state = EnterNode(node);
        EmitToken(Kind.OpenBracketToken, node.Pos(), WriteKind.Punctuation, node);
        ListFormat flags = ShouldEmitOnSingleLine(node)
            ? ListFormat.SingleLineTupleTypeElements
            : ListFormat.MultiLineTupleTypeElements;
        EmitList(EmitTupleElementType, node, node.Elements, flags | ListFormat.NoSpaceIfEmpty);
        EmitToken(Kind.CloseBracketToken, node.Elements!.End(), WriteKind.Punctuation, node);
        ExitNode(node, state);
    }

    private void EmitRestType(RestTypeNode node)
    {
        PrinterState state = EnterNode(node);
        WritePunctuation("...");
        EmitTypeNodeOutsideExtends(node.Type!);
        ExitNode(node, state);
    }

    private void EmitOptionalType(OptionalTypeNode node)
    {
        PrinterState state = EnterNode(node);
        EmitPostfixTypeOperand(node.Type!, node);
        WritePunctuation("?");
        ExitNode(node, state);
    }

    private void EmitNamedTupleMember(NamedTupleMember node)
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
        EmitTypeNodeOutsideExtends(node.Type!);
        ExitNode(node, state);
    }

    private void EmitUnionTypeConstituent(Node node)
    {
        EmitTypeNode(node, TypePrecedence.TypeOperator);
    }

    private void EmitUnionType(UnionTypeNode node)
    {
        PrinterState state = EnterNode(node);
        EmitList(EmitUnionTypeConstituent, node, node.Types, ListFormat.UnionTypeConstituents);
        ExitNode(node, state);
    }

    private void EmitIntersectionTypeConstituent(Node node)
    {
        EmitTypeNode(node, TypePrecedence.TypeOperator);
    }

    private void EmitIntersectionType(IntersectionTypeNode node)
    {
        PrinterState state = EnterNode(node);
        EmitList(EmitIntersectionTypeConstituent, node, node.Types, ListFormat.IntersectionTypeConstituents);
        ExitNode(node, state);
    }

    private void EmitConditionalType(ConditionalTypeNode node)
    {
        PrinterState state = EnterNode(node);
        EmitTypeNode(node.CheckType!, TypePrecedence.Union);
        WriteSpace();
        WriteKeyword("extends");
        WriteSpace();
        EmitTypeNodeInExtends(node.ExtendsType!);
        WriteSpace();
        WritePunctuation("?");
        WriteSpace();
        EmitTypeNodeOutsideExtends(node.TrueType!);
        WriteSpace();
        WritePunctuation(":");
        WriteSpace();
        EmitTypeNodeOutsideExtends(node.FalseType!);
        ExitNode(node, state);
    }

    private void EmitInferTypeParameter(TypeParameterDeclaration node)
    {
        PrinterState state = EnterNode(node);
        EmitBindingIdentifier((Identifier)node.Name!);
        if (node.Constraint is not null)
        {
            WriteSpace();
            WriteKeyword("extends");
            WriteSpace();
            EmitTypeNodeInExtends(node.Constraint);
        }

        ExitNode(node, state);
    }

    private void EmitInferType(InferTypeNode node)
    {
        PrinterState state = EnterNode(node);
        WriteKeyword("infer");
        WriteSpace();
        EmitInferTypeParameter((TypeParameterDeclaration)node.TypeParameter!);
        ExitNode(node, state);
    }

    private void EmitParenthesizedType(ParenthesizedTypeNode node)
    {
        PrinterState state = EnterNode(node);
        WritePunctuation("(");
        EmitTypeNodeOutsideExtends(node.Type!);
        WritePunctuation(")");
        ExitNode(node, state);
    }

    private void EmitThisType(ThisTypeNode node)
    {
        PrinterState state = EnterNode(node);
        WriteKeyword("this");
        ExitNode(node, state);
    }

    private void EmitTypeOperator(TypeOperatorNode node)
    {
        PrinterState state = EnterNode(node);
        EmitToken(node.Operator, node.Pos(), WriteKind.Keyword, node);
        WriteSpace();
        EmitTypeNode(
            node.Type!,
            node.Operator == Kind.ReadonlyKeyword ? TypePrecedence.Postfix : TypePrecedence.TypeOperator);
        ExitNode(node, state);
    }

    private void EmitIndexedAccessType(IndexedAccessTypeNode node)
    {
        PrinterState state = EnterNode(node);
        EmitPostfixTypeOperand(node.ObjectType!, node);
        WritePunctuation("[");
        EmitTypeNodeOutsideExtends(node.IndexType!);
        WritePunctuation("]");
        ExitNode(node, state);
    }

    private void EmitMappedTypeParameter(TypeParameterDeclaration node)
    {
        PrinterState state = EnterNode(node);
        EmitBindingIdentifier((Identifier)node.Name!);
        WriteSpace();
        WriteKeyword("in");
        WriteSpace();
        EmitTypeNodeOutsideExtends(node.Constraint!);
        ExitNode(node, state);
    }

    private void EmitMappedType(MappedTypeNode node)
    {
        PrinterState state = EnterNode(node);
        bool singleLine = ShouldEmitOnSingleLine(node);
        WritePunctuation("{");
        if (singleLine)
        {
            WriteSpace();
        }
        else
        {
            WriteLine();
            IncreaseIndent();
        }

        if (node.ReadonlyToken is not null)
        {
            EmitTokenNode(node.ReadonlyToken);
            if (node.ReadonlyToken.Kind != Kind.ReadonlyKeyword)
            {
                WriteKeyword("readonly");
            }

            WriteSpace();
        }

        WritePunctuation("[");
        EmitMappedTypeParameter((TypeParameterDeclaration)node.TypeParameter!);
        if (node.NameType is not null)
        {
            WriteSpace();
            WriteKeyword("as");
            WriteSpace();
            EmitTypeNodeOutsideExtends(node.NameType);
        }

        WritePunctuation("]");
        if (node.QuestionToken is not null)
        {
            EmitPunctuationNode(node.QuestionToken);
            if (node.QuestionToken.Kind != Kind.QuestionToken)
            {
                WritePunctuation("?");
            }
        }

        if (node.Type is not null)
        {
            WritePunctuation(":");
            WriteSpace();
            EmitTypeNodeOutsideExtends(node.Type);
        }

        WriteTrailingSemicolon();
        if (node.Members?.Nodes is { Length: > 0 })
        {
            if (singleLine)
            {
                WriteSpace();
            }
            else
            {
                WriteLine();
            }

            EmitList(EmitTypeElement, node, node.Members, ListFormat.PreserveLines);
        }

        if (singleLine)
        {
            WriteSpace();
        }
        else
        {
            WriteLine();
            DecreaseIndent();
        }

        WritePunctuation("}");
        ExitNode(node, state);
    }

    private void EmitLiteralType(LiteralTypeNode node)
    {
        PrinterState state = EnterNode(node);
        EmitExpression(node.Literal!, OperatorPrecedence.Comma);
        ExitNode(node, state);
    }

    private void EmitTemplateTypeSpan(TemplateLiteralTypeSpan node)
    {
        PrinterState state = EnterNode(node);
        EmitTypeNodeOutsideExtends(node.Type!);
        EmitTemplateMiddleTail(node.Literal!);
        ExitNode(node, state);
    }

    private void EmitTemplateTypeSpanNode(Node node)
    {
        EmitTemplateTypeSpan((TemplateLiteralTypeSpan)node);
    }

    private void EmitTemplateType(TemplateLiteralTypeNode node)
    {
        PrinterState state = EnterNode(node);
        EmitTemplateHead((TemplateHead)node.Head!);
        EmitList(EmitTemplateTypeSpanNode, node, node.TemplateSpans, ListFormat.TemplateExpressionSpans);
        ExitNode(node, state);
    }

    private void EmitImportTypeNodeAttributes(ImportAttributes node)
    {
        PrinterState state = EnterNode(node);
        WritePunctuation("{");
        WriteSpace();
        WriteKeyword(node.Token == Kind.AssertKeyword ? "assert" : "with");
        WritePunctuation(":");
        WriteSpace();
        EmitList(EmitImportAttributeNode, node, node.Attributes, ListFormat.ImportAttributes);
        WriteSpace();
        WritePunctuation("}");
        ExitNode(node, state);
    }

    private void EmitImportTypeNode(ImportTypeNode node)
    {
        PrinterState state = EnterNode(node);
        if (node.IsTypeOf)
        {
            WriteKeyword("typeof");
            WriteSpace();
        }

        WriteKeyword("import");
        WritePunctuation("(");
        EmitTypeNodeOutsideExtends(node.Argument!);
        if (node.Attributes is not null)
        {
            WritePunctuation(",");
            WriteSpace();
            EmitImportTypeNodeAttributes((ImportAttributes)node.Attributes);
        }

        WritePunctuation(")");
        if (node.Qualifier is not null)
        {
            WritePunctuation(".");
            EmitEntityName(node.Qualifier);
        }

        EmitTypeArguments(node, node.TypeArguments);
        ExitNode(node, state);
    }

    private void EmitTypeNodeInExtends(Node node)
    {
        bool savedInExtends = _inExtends;
        _inExtends = true;
        EmitTypeNodePreservingExtends(node, TypePrecedence.Lowest);
        _inExtends = savedInExtends;
    }

    private void EmitTypeNodeOutsideExtends(Node node)
    {
        bool savedInExtends = _inExtends;
        _inExtends = false;
        EmitTypeNodePreservingExtends(node, TypePrecedence.Lowest);
        _inExtends = savedInExtends;
    }

    private void EmitTypeNodePreservingExtends(Node node, TypePrecedence precedence)
    {
        EmitTypeNode(node, precedence);
    }

    private void EmitTypeNode(Node node, TypePrecedence precedence)
    {
        if (_inExtends && precedence <= TypePrecedence.Conditional)
        {
            precedence = TypePrecedence.Function;
        }

        bool savedInExtends = _inExtends;
        bool parens = AstTools.GetTypeNodePrecedence(node) < precedence;
        if (parens)
        {
            _inExtends = false;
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
            case Kind.TypePredicate:
                EmitTypePredicate((TypePredicateNode)node);
                break;
            case Kind.TypeReference:
                EmitTypeReference((TypeReferenceNode)node);
                break;
            case Kind.FunctionType:
                EmitFunctionType((FunctionTypeNode)node);
                break;
            case Kind.ConstructorType:
                EmitConstructorType((ConstructorTypeNode)node);
                break;
            case Kind.TypeQuery:
                EmitTypeQuery((TypeQueryNode)node);
                break;
            case Kind.TypeLiteral:
                EmitTypeLiteral((TypeLiteralNode)node);
                break;
            case Kind.ArrayType:
                EmitArrayType((ArrayTypeNode)node);
                break;
            case Kind.TupleType:
                EmitTupleType((TupleTypeNode)node);
                break;
            case Kind.OptionalType:
                EmitOptionalType((OptionalTypeNode)node);
                break;
            case Kind.RestType:
                EmitRestType((RestTypeNode)node);
                break;
            case Kind.UnionType:
                EmitUnionType((UnionTypeNode)node);
                break;
            case Kind.IntersectionType:
                EmitIntersectionType((IntersectionTypeNode)node);
                break;
            case Kind.ConditionalType:
                EmitConditionalType((ConditionalTypeNode)node);
                break;
            case Kind.InferType:
                EmitInferType((InferTypeNode)node);
                break;
            case Kind.ParenthesizedType:
                EmitParenthesizedType((ParenthesizedTypeNode)node);
                break;
            case Kind.ThisType:
                EmitThisType((ThisTypeNode)node);
                break;
            case Kind.TypeOperator:
                EmitTypeOperator((TypeOperatorNode)node);
                break;
            case Kind.IndexedAccessType:
                EmitIndexedAccessType((IndexedAccessTypeNode)node);
                break;
            case Kind.MappedType:
                EmitMappedType((MappedTypeNode)node);
                break;
            case Kind.LiteralType:
                EmitLiteralType((LiteralTypeNode)node);
                break;
            case Kind.NamedTupleMember:
                EmitNamedTupleMember((NamedTupleMember)node);
                break;
            case Kind.TemplateLiteralType:
                EmitTemplateType((TemplateLiteralTypeNode)node);
                break;
            case Kind.TemplateLiteralTypeSpan:
                EmitTemplateTypeSpan((TemplateLiteralTypeSpan)node);
                break;
            case Kind.ImportType:
                EmitImportTypeNode((ImportTypeNode)node);
                break;
            case Kind.JSDocAllType:
                EmitKeywordNode(node);
                break;
            case Kind.JSDocNonNullableType:
                EmitJSDocNonNullableType((JSDocNonNullableType)node);
                break;
            case Kind.JSDocNullableType:
                EmitJSDocNullableType((JSDocNullableType)node);
                break;
            case Kind.JSDocOptionalType:
                EmitJSDocOptionalType((JSDocOptionalType)node);
                break;
            case Kind.JSDocVariadicType:
                EmitJSDocVariadicType((JSDocVariadicType)node);
                break;
            default:
                throw new InvalidOperationException("Unhandled TypeNode: " + node.KindString());
        }

        if (parens)
        {
            WritePunctuation(")");
        }

        _inExtends = savedInExtends;
    }

    private void EmitJSDocNonNullableType(JSDocNonNullableType node)
    {
        PrinterState state = EnterNode(node);
        WritePunctuation("!");
        EmitTypeNode(node.Type!, TypePrecedence.NonArray);
        ExitNode(node, state);
    }

    private void EmitJSDocNullableType(JSDocNullableType node)
    {
        PrinterState state = EnterNode(node);
        WritePunctuation("?");
        EmitTypeNode(node.Type!, TypePrecedence.NonArray);
        ExitNode(node, state);
    }

    private void EmitJSDocOptionalType(JSDocOptionalType node)
    {
        PrinterState state = EnterNode(node);
        EmitTypeNode(node.Type!, TypePrecedence.JSDoc);
        WritePunctuation("=");
        ExitNode(node, state);
    }

    private void EmitJSDocVariadicType(JSDocVariadicType node)
    {
        PrinterState state = EnterNode(node);
        WritePunctuation("...");
        EmitTypeNode(node.Type!, TypePrecedence.JSDoc);
        ExitNode(node, state);
    }
}
