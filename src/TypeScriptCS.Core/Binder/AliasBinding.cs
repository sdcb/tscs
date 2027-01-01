// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/binder/binder.go (namespace export, import clause, export declaration,
// and export assignment binding).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated to C# for TypeScriptCS; export-target selection,
// alias/property flags, parent identity, and diagnostic ordering are preserved.

using TypeScriptCS.Ast;
using TypeScriptCS.Diagnostics;
using AstTools = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Binder;

internal sealed partial class Binder
{
    internal static bool ExpressionIsAlias(Node node)
    {
        return IsEntityNameExpression(node) || AstTools.IsClassExpression(node);
    }

    private void BindNamespaceExportDeclaration(Node node)
    {
        if (NodeAccessors.Modifiers(node) is not null)
        {
            ErrorOnNode(node, DiagnosticMessages.ModifiersCannotAppearHere);
        }

        if (node.Parent?.Kind != Kind.SourceFile)
        {
            ErrorOnNode(node, DiagnosticMessages.GlobalModuleExportsMayOnlyAppearAtTopLevel);
        }
        else if (!IsExternalModule((SourceFile)node.Parent))
        {
            ErrorOnNode(node, DiagnosticMessages.GlobalModuleExportsMayOnlyAppearInModuleFiles);
        }
        else if (!((SourceFile)node.Parent).IsDeclarationFile)
        {
            ErrorOnNode(node, DiagnosticMessages.GlobalModuleExportsMayOnlyAppearInDeclarationFiles);
        }
        else
        {
            File!.GlobalExports ??= SymbolTable.NewSymbolTable();
            DeclareSymbol(File.GlobalExports, File.Symbol, node, SymbolFlags.Alias, SymbolFlags.AliasExcludes);
        }
    }

    private void BindImportClause(Node node)
    {
        if (((ImportClause)node).Name is not null)
        {
            DeclareSymbolAndAddToSymbolTable(node, SymbolFlags.Alias, SymbolFlags.AliasExcludes);
        }
    }

    private void BindExportDeclaration(Node node)
    {
        var declaration = (ExportDeclaration)node;
        var containerSymbol = GetSymbol(Container!);
        if (containerSymbol is null)
        {
            BindAnonymousDeclaration(node, SymbolFlags.ExportStar, GetDeclarationName(node));
        }
        else if (declaration.ExportClause is null)
        {
            DeclareSymbol(
                AstTools.GetExports(containerSymbol, SymbolExtraArena),
                containerSymbol,
                node,
                SymbolFlags.ExportStar,
                SymbolFlags.None);
        }
        else if (AstTools.IsNamespaceExport(declaration.ExportClause))
        {
            DeclareSymbol(
                AstTools.GetExports(containerSymbol, SymbolExtraArena),
                containerSymbol,
                declaration.ExportClause,
                SymbolFlags.Alias,
                SymbolFlags.AliasExcludes);
        }
    }

    private void BindExportAssignment(Node node)
    {
        var assignment = (ExportAssignment)node;
        var containerSymbol = GetSymbol(Container!);
        if (containerSymbol is null && AstTools.IsExportAssignment(node))
        {
            BindAnonymousDeclaration(node, SymbolFlags.Value, GetDeclarationName(node));
            return;
        }

        var flags = assignment.Expression is not null && ExpressionIsAlias(assignment.Expression)
            ? SymbolFlags.Alias
            : SymbolFlags.Property;
        var symbol = DeclareSymbol(
            AstTools.GetExports(containerSymbol!, SymbolExtraArena),
            containerSymbol,
            node,
            flags,
            SymbolFlags.All);
        if (assignment.IsExportEquals)
        {
            SetValueDeclaration(symbol, node);
        }
    }
}
