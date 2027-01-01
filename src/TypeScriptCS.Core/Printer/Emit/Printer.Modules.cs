// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/printer/printer.go (Module declarations, import/export declarations, module references).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated import/export, module declarations, import attributes, and module references to C#.

using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using AstTools = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Printer.Emit;

internal sealed partial class Printer
{
    private void EmitModuleDeclaration(ModuleDeclaration node)
    {
        PrinterState state = EnterNode(node);
        EmitModifierList(node, node.Modifiers, allowDecorators: false);
        if (node.Keyword != Kind.GlobalKeyword)
        {
            WriteKeyword(node.Keyword == Kind.NamespaceKeyword ? "namespace" : "module");
            WriteSpace();
        }

        EmitModuleName(node.Name);
        Node? body = node.Body;
        while (body is not null && body.Kind == Kind.ModuleDeclaration)
        {
            ModuleDeclaration nested = (ModuleDeclaration)body;
            WritePunctuation(".");
            EmitNestedModuleName(nested.Name);
            body = nested.Body;
        }

        if (node.Attributes is not null)
        {
            WriteSpace();
            WriteKeyword("with");
            WriteSpace();
            EmitTypeNode(node.Attributes, TypePrecedence.NonArray);
        }

        if (body is null)
        {
            WriteTrailingSemicolon();
        }
        else
        {
            WriteSpace();
            EmitModuleBlock((ModuleBlock)body);
        }

        ExitNode(node, state);
    }

    private void EmitModuleBlock(ModuleBlock node)
    {
        PrinterState state = EnterNode(node);
        EmitToken(Kind.OpenBraceToken, node.Pos(), WriteKind.Punctuation, node);
        NodeList statements = NodeAccessors.StatementList(node)!;
        ListFormat format = IsEmptyBlock(node, statements) || ShouldEmitOnSingleLine(node)
            ? ListFormat.SingleLineBlockStatements
            : ListFormat.MultiLineBlockStatements;
        EmitList(EmitStatementForList, node, statements, format);
        EmitTokenEx(
            Kind.CloseBraceToken,
            statements.End(),
            WriteKind.Punctuation,
            node,
            (format & ListFormat.MultiLine) != 0 ? TokenEmitFlags.IndentLeadingComments : TokenEmitFlags.None);
        ExitNode(node, state);
    }

    private void EmitImportEqualsDeclaration(ImportEqualsDeclaration node)
    {
        PrinterState state = EnterNode(node);
        EmitModifierList(node, node.Modifiers, allowDecorators: false);
        int pos = EmitToken(
            Kind.ImportKeyword,
            EmitUtilities.GreatestEnd(node.Pos(), node.Modifiers),
            WriteKind.Keyword,
            node);
        WriteSpace();
        if (node.IsTypeOnly)
        {
            EmitToken(Kind.TypeKeyword, pos, WriteKind.Keyword, node);
            WriteSpace();
        }

        EmitBindingIdentifier((Identifier)node.Name!);
        WriteSpace();
        EmitToken(Kind.EqualsToken, node.Name!.End(), WriteKind.Punctuation, node);
        WriteSpace();
        EmitModuleReference(node.ModuleReference!);
        WriteTrailingSemicolon();
        ExitNode(node, state);
    }

    private void EmitModuleReference(Node node)
    {
        switch (node.Kind)
        {
            case Kind.Identifier:
                EmitIdentifierReference((Identifier)node);
                break;
            case Kind.QualifiedName:
                EmitQualifiedName((QualifiedName)node);
                break;
            case Kind.ExternalModuleReference:
                EmitExternalModuleReference((ExternalModuleReference)node);
                break;
            default:
                throw new InvalidOperationException("Unhandled ModuleReference: " + node.KindString());
        }
    }

    private void EmitExternalModuleReference(ExternalModuleReference node)
    {
        PrinterState state = EnterNode(node);
        WriteKeyword("require");
        WritePunctuation("(");
        EmitExpression(node.Expression!, OperatorPrecedence.DisallowComma);
        WritePunctuation(")");
        ExitNode(node, state);
    }

    private void EmitImportDeclaration(ImportDeclaration node)
    {
        PrinterState state = EnterNode(node);
        EmitModifierList(node, node.Modifiers, allowDecorators: false);
        EmitToken(
            Kind.ImportKeyword,
            EmitUtilities.GreatestEnd(node.Pos(), node.Modifiers),
            WriteKind.Keyword,
            node);
        WriteSpace();
        if (node.ImportClause is not null)
        {
            EmitImportClause((ImportClause)node.ImportClause);
            WriteSpace();
            EmitToken(Kind.FromKeyword, node.ImportClause.End(), WriteKind.Keyword, node);
            WriteSpace();
        }

        EmitExpression(node.ModuleSpecifier!, OperatorPrecedence.Lowest);
        if (node.Attributes is not null)
        {
            WriteSpace();
            EmitImportAttributes((ImportAttributes)node.Attributes);
        }

        WriteTrailingSemicolon();
        ExitNode(node, state);
    }

    private void EmitImportClause(ImportClause node)
    {
        PrinterState state = EnterNode(node);
        if (node.PhaseModifier != Kind.Unknown)
        {
            EmitToken(node.PhaseModifier, node.Pos(), WriteKind.Keyword, node);
            WriteSpace();
        }

        if (node.Name is not null)
        {
            EmitBindingIdentifier((Identifier)node.Name);
            if (node.NamedBindings is not null)
            {
                EmitToken(Kind.CommaToken, node.Name.End(), WriteKind.Punctuation, node);
                WriteSpace();
            }
        }

        EmitNamedImportBindings(node.NamedBindings);
        ExitNode(node, state);
    }

    private void EmitNamespaceImport(NamespaceImport node)
    {
        PrinterState state = EnterNode(node);
        int pos = EmitToken(Kind.AsteriskToken, node.Pos(), WriteKind.Punctuation, node);
        WriteSpace();
        EmitToken(Kind.AsKeyword, pos, WriteKind.Keyword, node);
        WriteSpace();
        EmitBindingIdentifier((Identifier)node.Name!);
        ExitNode(node, state);
    }

    private void EmitNamedImports(NamedImports node)
    {
        PrinterState state = EnterNode(node);
        WritePunctuation("{");
        EmitList(
            EmitImportSpecifierNode,
            node,
            node.Elements,
            ListFormat.NamedImportsOrExportsElements);
        WritePunctuation("}");
        ExitNode(node, state);
    }

    private void EmitNamedImportBindings(Node? node)
    {
        if (node is null)
        {
            return;
        }

        switch (node.Kind)
        {
            case Kind.NamespaceImport:
                EmitNamespaceImport((NamespaceImport)node);
                break;
            case Kind.NamedImports:
                EmitNamedImports((NamedImports)node);
                break;
            default:
                throw new InvalidOperationException("Unhandled NamedImportBindings: " + node.KindString());
        }
    }

    private void EmitImportSpecifier(ImportSpecifier node)
    {
        PrinterState state = EnterNode(node);
        if (node.IsTypeOnly)
        {
            WriteKeyword("type");
            WriteSpace();
        }

        if (node.PropertyName is not null)
        {
            EmitModuleExportName(node.PropertyName);
            WriteSpace();
            EmitToken(Kind.AsKeyword, node.PropertyName.End(), WriteKind.Keyword, node);
            WriteSpace();
        }

        EmitBindingIdentifier((Identifier)node.Name!);
        ExitNode(node, state);
    }

    private void EmitImportSpecifierNode(Node node)
    {
        EmitImportSpecifier((ImportSpecifier)node);
    }

    private void EmitExportAssignment(ExportAssignment node)
    {
        PrinterState state = EnterNode(node);
        int nextPos = EmitToken(Kind.ExportKeyword, node.Pos(), WriteKind.Keyword, node);
        WriteSpace();
        if (node.IsExportEquals)
        {
            EmitToken(Kind.EqualsToken, nextPos, WriteKind.Operator, node);
        }
        else
        {
            EmitToken(Kind.DefaultKeyword, nextPos, WriteKind.Keyword, node);
        }

        WriteSpace();
        if (node.IsExportEquals)
        {
            EmitExpression(node.Expression!, OperatorPrecedence.Assignment);
        }
        else
        {
            Node expr = AstTools.GetLeftmostExpression(node.Expression!, stopAtCallExpressions: false);
            if (expr.Kind == Kind.ClassExpression || expr.Kind == Kind.FunctionExpression)
            {
                EmitExpression(node.Expression!, OperatorPrecedence.Parentheses);
            }
            else
            {
                EmitExpression(node.Expression!, OperatorPrecedence.Assignment);
            }
        }

        WriteTrailingSemicolon();
        ExitNode(node, state);
    }

    private void EmitExportDeclaration(ExportDeclaration node)
    {
        PrinterState state = EnterNode(node);
        EmitModifierList(node, node.Modifiers, allowDecorators: false);
        int pos = EmitToken(Kind.ExportKeyword, node.Pos(), WriteKind.Keyword, node);
        WriteSpace();
        if (node.IsTypeOnly)
        {
            pos = EmitToken(Kind.TypeKeyword, pos, WriteKind.Keyword, node);
            WriteSpace();
        }

        if (node.ExportClause is not null)
        {
            EmitNamedExportBindings(node.ExportClause);
        }
        else
        {
            pos = EmitToken(Kind.AsteriskToken, pos, WriteKind.Punctuation, node);
        }

        if (node.ModuleSpecifier is not null)
        {
            WriteSpace();
            EmitToken(
                Kind.FromKeyword,
                EmitUtilities.GreatestEnd(pos, node.ExportClause),
                WriteKind.Keyword,
                node);
            WriteSpace();
            EmitExpression(node.ModuleSpecifier, OperatorPrecedence.Lowest);
        }

        if (node.Attributes is not null)
        {
            WriteSpace();
            EmitImportAttributes((ImportAttributes)node.Attributes);
        }

        WriteTrailingSemicolon();
        ExitNode(node, state);
    }

    private void EmitImportAttributes(ImportAttributes node)
    {
        PrinterState state = EnterNode(node);
        EmitToken(node.Token, node.Pos(), WriteKind.Keyword, node);
        WriteSpace();
        EmitList(EmitImportAttributeNode, node, node.Attributes, ListFormat.ImportAttributes);
        ExitNode(node, state);
    }

    private void EmitImportAttribute(ImportAttribute node)
    {
        PrinterState state = EnterNode(node);
        EmitImportAttributeName(node.Name!);
        WritePunctuation(":");
        WriteSpace();
        Node value = node.Value!;
        if ((_emitContext.EmitFlags(value) & EmitFlags.NoLeadingComments) == 0)
        {
            TextRange commentRange = _emitContext.CommentRange(value);
            EmitTrailingComments(commentRange.Pos, CommentSeparator.After);
        }

        EmitExpression(value, OperatorPrecedence.DisallowComma);
        ExitNode(node, state);
    }

    private void EmitImportAttributeNode(Node node)
    {
        EmitImportAttribute((ImportAttribute)node);
    }

    private void EmitNamespaceExportDeclaration(NamespaceExportDeclaration node)
    {
        PrinterState state = EnterNode(node);
        int pos = EmitToken(Kind.ExportKeyword, node.Pos(), WriteKind.Keyword, node);
        WriteSpace();
        pos = EmitToken(Kind.AsKeyword, pos, WriteKind.Keyword, node);
        WriteSpace();
        EmitToken(Kind.NamespaceKeyword, pos, WriteKind.Keyword, node);
        WriteSpace();
        EmitBindingIdentifier((Identifier)node.Name!);
        WriteTrailingSemicolon();
        ExitNode(node, state);
    }

    private void EmitNamespaceExport(NamespaceExport node)
    {
        PrinterState state = EnterNode(node);
        int pos = EmitToken(Kind.AsteriskToken, node.Pos(), WriteKind.Punctuation, node);
        WriteSpace();
        EmitToken(Kind.AsKeyword, pos, WriteKind.Keyword, node);
        WriteSpace();
        EmitModuleExportName(node.Name);
        ExitNode(node, state);
    }

    private void EmitNamedExports(NamedExports node)
    {
        PrinterState state = EnterNode(node);
        WritePunctuation("{");
        EmitList(
            EmitExportSpecifierNode,
            node,
            node.Elements,
            ListFormat.NamedImportsOrExportsElements);
        WritePunctuation("}");
        ExitNode(node, state);
    }

    private void EmitNamedExportBindings(Node node)
    {
        switch (node.Kind)
        {
            case Kind.NamespaceExport:
                EmitNamespaceExport((NamespaceExport)node);
                break;
            case Kind.NamedExports:
                EmitNamedExports((NamedExports)node);
                break;
            default:
                throw new InvalidOperationException("Unhandled NamedExportBindings: " + node.KindString());
        }
    }

    private void EmitExportSpecifier(ExportSpecifier node)
    {
        PrinterState state = EnterNode(node);
        if (node.IsTypeOnly)
        {
            WriteKeyword("type");
            WriteSpace();
        }

        if (node.PropertyName is not null)
        {
            EmitModuleExportName(node.PropertyName);
            WriteSpace();
            EmitToken(Kind.AsKeyword, node.PropertyName.End(), WriteKind.Keyword, node);
            WriteSpace();
        }

        EmitModuleExportName(node.Name);
        ExitNode(node, state);
    }

    private void EmitExportSpecifierNode(Node node)
    {
        EmitExportSpecifier((ExportSpecifier)node);
    }

    private void EmitTripleSlashDirectives(SourceFile node)
    {
        EmitDirective("path", node.ReferencedFiles);
        EmitDirective("types", node.TypeReferenceDirectives);
        EmitDirective("lib", node.LibReferenceDirectives);
    }

    private void EmitDirective(string kind, FileReference[]? references)
    {
        if (references is null)
        {
            return;
        }

        foreach (FileReference reference in references)
        {
            string resolutionMode = string.Empty;
            if (reference.ResolutionMode != ModuleKind.None)
            {
                resolutionMode = $"resolution-mode=\"{(reference.ResolutionMode == ModuleKind.ESNext ? "import" : "require")}\" ";
            }

            string preserve = reference.Preserve ? "preserve=\"true\" " : string.Empty;
            WriteComment($"/// <reference {kind}=\"{reference.FileName}\" {resolutionMode}{preserve}/>");
            WriteLine();
        }
    }
}
