// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/binder/binder.go (symbol publication and expando bookkeeping).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated to C# for TypeScriptCS; table insertion
// order, symbol identity, flag promotion, and declaration append order are preserved.

using TypeScriptCS.Ast;
using AstTools = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Binder;

internal sealed partial class Binder
{
    /// <summary>Adds a declaration to the late-bound assignment symbol kept in a symbol's exports table.</summary>
    internal void AddLateBoundAssignmentDeclarationToSymbol(Node node, Symbol symbol)
    {
        var exports = AstTools.GetExports(symbol, SymbolExtraArena);
        var assignmentSymbol = exports.Get(AstTools.InternalSymbolNameAssignmentDeclaration);
        if (assignmentSymbol is null)
        {
            assignmentSymbol = NewSymbol(SymbolFlags.None, AstTools.InternalSymbolNameAssignmentDeclaration);
            exports.Set(AstTools.InternalSymbolNameAssignmentDeclaration, assignmentSymbol);
        }

        var declarations = assignmentSymbol.Declarations();
        if (declarations is null)
        {
            assignmentSymbol.SetDeclarations(NewSingleDeclaration(node));
            return;
        }

        var appended = new Node[declarations.Length + 1];
        Array.Copy(declarations, appended, declarations.Length);
        appended[^1] = node;
        assignmentSymbol.SetDeclarations(appended);
    }

    /// <summary>
    /// Promotes type and namespace exports from a module with an <c>export=</c> symbol onto that symbol,
    /// marking it as a namespace module when at least one export is promoted.
    /// </summary>
    internal void BindCommonJSTypeExports(Symbol moduleSymbol)
    {
        var moduleExports = moduleSymbol.Exports();
        var exportEquals = moduleExports.Get(AstTools.InternalSymbolNameExportEquals);
        if (exportEquals is null)
        {
            return;
        }

        foreach (var (_, symbol) in moduleExports!.All())
        {
            if (symbol is not null &&
                symbol.Name() != AstTools.InternalSymbolNameExportEquals &&
                (symbol.Flags() & (SymbolFlags.Type | SymbolFlags.Namespace)) != 0)
            {
                AstTools.GetExports(exportEquals, SymbolExtraArena).Set(symbol.Name(), symbol);
                exportEquals.SetFlags(exportEquals.Flags() | SymbolFlags.NamespaceModule);
            }
        }
    }

    /// <summary>Records a deferred expando property assignment with its active binding containers.</summary>
    internal void BindExpandoPropertyAssignment(Node node)
    {
        ExpandoAssignments ??= new List<ExpandoAssignmentInfo>();
        ExpandoAssignments.Add(new ExpandoAssignmentInfo
        {
            Node = node,
            Container = Container,
            BlockScopeContainer = BlockScopeContainer,
        });
    }
}
