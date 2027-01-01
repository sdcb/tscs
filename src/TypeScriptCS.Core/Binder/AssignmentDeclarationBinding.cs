// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/binder/binder.go (CommonJS, expando, and this-property assignment binding).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated assignment-declaration, deferred expando,
// CommonJS indicator, and entity lookup helpers to C# for TypeScriptCS; container
// restoration, symbol table routing, declaration order, and TS/JS checks follow Go.

using TypeScriptCS.Ast;
using AstTools = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Binder;

internal sealed partial class Binder
{
    private void BindModuleExportsAssignment(Node node)
    {
        if (SetCommonJSModuleIndicator(node))
        {
            var container = File!.AsNode();
            var right = ((BinaryExpression)node).Right;
            var flags = right is not null && ExpressionIsAlias(right)
                ? SymbolFlags.Alias
                : SymbolFlags.Property;
            var containerSymbol = GetSymbol(container)!;
            var symbol = DeclareSymbol(
                AstTools.GetExports(containerSymbol, SymbolExtraArena),
                containerSymbol,
                node,
                flags,
                SymbolFlags.None);
            SetValueDeclaration(symbol, node);
        }
    }

    private void BindDeferredExpandoAssignments()
    {
        if (ExpandoAssignments is null)
        {
            return;
        }

        foreach (var info in ExpandoAssignments)
        {
            Container = info.Container;
            BlockScopeContainer = info.BlockScopeContainer;
            BindDeferredExpandoAssignment(info.Node!);
        }
    }

    private void BindDeferredExpandoAssignment(Node node)
    {
        var parent = GetParentOfPropertyAssignment(node);
        var symbol = LookupEntity(parent, BlockScopeContainer!);
        if (symbol is null)
        {
            symbol = LookupEntity(parent, Container!);
        }

        symbol = GetInitializerSymbol(symbol);
        if (symbol is null)
        {
            return;
        }

        if (HasDynamicName(node))
        {
            BindAnonymousDeclaration(node, SymbolFlags.Property | SymbolFlags.Assignment, AstTools.InternalSymbolNameComputed);
            AddLateBoundAssignmentDeclarationToSymbol(node, symbol);
        }
        else
        {
            // Only declare expandos when there are no non-expando declarations for that name.
            var exports = AstTools.GetExports(symbol, SymbolExtraArena);
            var existing = exports.Get(GetDeclarationName(node));
            if (existing is null || (existing.Flags() & SymbolFlags.Assignment) != 0)
            {
                DeclareSymbol(
                    exports,
                    symbol,
                    node,
                    SymbolFlags.Property | SymbolFlags.Assignment,
                    SymbolFlags.PropertyExcludes);
            }
        }
    }

    private void BindExportsOrObjectDefineProperty(Node node)
    {
        if (SetCommonJSModuleIndicator(node))
        {
            var container = File!.AsNode();
            var right = node.Kind == Kind.BinaryExpression
                ? ((BinaryExpression)node).Right
                : null;
            var flags = right is not null && ExpressionIsAlias(right)
                ? SymbolFlags.Alias
                : SymbolFlags.FunctionScopedVariable;
            var containerSymbol = GetSymbol(container)!;
            DeclareSymbol(
                AstTools.GetExports(containerSymbol, SymbolExtraArena),
                containerSymbol,
                node,
                flags,
                SymbolFlags.FunctionScopedVariableExcludes);
        }
    }

    private static Symbol? GetInitializerSymbol(Symbol? symbol)
    {
        if (symbol is null || symbol.ValueDeclaration() is null)
        {
            return null;
        }

        var declaration = symbol.ValueDeclaration()!;
        // For fn.xxx = ..., attach expando declarations to a function or const
        // function/arrow initializer. JS additionally admits class and empty-object initializers.
        if (declaration.Kind == Kind.FunctionDeclaration ||
            (AstTools.IsInJSFile(declaration) && declaration.Kind == Kind.ClassDeclaration))
        {
            return symbol;
        }

        if (declaration.Kind == Kind.VariableDeclaration &&
            ((declaration.Parent!.Flags & NodeFlags.Const) != 0 || AstTools.IsInJSFile(declaration)))
        {
            var initializer = ((VariableDeclaration)declaration).Initializer;
            if (IsExpandoInitializer(declaration, initializer))
            {
                return GetSymbol(initializer!);
            }
        }

        if (declaration.Kind == Kind.BinaryExpression && AstTools.IsInJSFile(declaration))
        {
            var initializer = ((BinaryExpression)declaration).Right;
            if (IsExpandoInitializer(declaration, initializer))
            {
                return GetSymbol(initializer!);
            }
        }

        return null;
    }

    private static bool IsExpandoInitializer(Node declaration, Node? initializer)
    {
        if (initializer is null)
        {
            return false;
        }

        if (initializer.Kind is Kind.FunctionExpression or Kind.ArrowFunction)
        {
            return true;
        }

        if (AstTools.IsInJSFile(initializer))
        {
            return initializer.Kind == Kind.ClassExpression ||
                (initializer.Kind == Kind.ObjectLiteralExpression &&
                    ((((ObjectLiteralExpression)initializer).Properties?.Nodes?.Length) ?? 0) == 0 &&
                    NodeAccessors.Type(declaration) is null);
        }

        return false;
    }

    private void BindThisPropertyAssignment(Node node)
    {
        if (!AstTools.IsInJSFile(node))
        {
            return;
        }

        var binary = (BinaryExpression)node;
        if ((binary.Left is PropertyAccessExpression leftAccess &&
                leftAccess.Name?.Kind == Kind.PrivateIdentifier) ||
            ThisContainer is null)
        {
            return;
        }

        var (classSymbol, symbolTable) = GetThisClassAndSymbolTable();
        if (symbolTable is not null)
        {
            if (HasDynamicName(node))
            {
                DeclareSymbolEx(
                    symbolTable,
                    classSymbol,
                    node,
                    SymbolFlags.Property,
                    SymbolFlags.None,
                    true,
                    true);
                AddLateBoundAssignmentDeclarationToSymbol(node, classSymbol!);
            }
            else
            {
                DeclareSymbolEx(
                    symbolTable,
                    classSymbol,
                    node,
                    SymbolFlags.Property | SymbolFlags.Assignment,
                    SymbolFlags.None,
                    true,
                    false);
            }
        }
        else if (ThisContainer.Kind != Kind.FunctionDeclaration &&
            ThisContainer.Kind != Kind.FunctionExpression)
        {
            throw new InvalidOperationException("Unhandled case in bindThisPropertyAssignment: " + ThisContainer.Kind);
        }
    }

    private (Symbol? ClassSymbol, SymbolTable? SymbolTable) GetThisClassAndSymbolTable()
    {
        if (ThisContainer is null)
        {
            return (null, null);
        }

        Symbol? classSymbol = null;
        SymbolTable? symbolTable = null;
        switch (ThisContainer.Kind)
        {
            case Kind.FunctionDeclaration:
            case Kind.FunctionExpression:
                break;

            case Kind.Constructor:
            case Kind.PropertyDeclaration:
            case Kind.MethodDeclaration:
            case Kind.GetAccessor:
            case Kind.SetAccessor:
            case Kind.ClassStaticBlockDeclaration:
                classSymbol = GetSymbol(ThisContainer.Parent!)!;
                symbolTable = IsStatic(ThisContainer)
                    ? AstTools.GetExports(classSymbol, SymbolExtraArena)
                    : AstTools.GetMembers(classSymbol, SymbolExtraArena);
                break;
        }

        return (classSymbol, symbolTable);
    }

    private Symbol? LookupEntity(Node node, Node container)
    {
        if (AstTools.IsIdentifier(node))
        {
            return LookupName(((Identifier)node).Text, container);
        }

        var expression = AstTools.GetExpression(node);
        if (expression!.Kind == Kind.ThisKeyword)
        {
            var (_, symbolTable) = GetThisClassAndSymbolTable();
            if (symbolTable is not null)
            {
                var name = AstTools.GetElementOrPropertyAccessName(node);
                if (name is not null)
                {
                    return symbolTable.Get(NodeAccessors.Text(name));
                }
            }

            return null;
        }

        var symbol = GetInitializerSymbol(LookupEntity(expression, container));
        if (symbol is not null && symbol.Exports() is not null)
        {
            var name = AstTools.GetElementOrPropertyAccessName(node);
            if (name is not null)
            {
                return symbol.Exports()!.Get(NodeAccessors.Text(name));
            }
        }

        return null;
    }

    private Symbol? LookupName(string name, Node container)
    {
        var localsContainer = NodeAccessors.LocalsContainerData(container);
        if (localsContainer is not null)
        {
            var local = localsContainer.Locals?.Get(name);
            if (local is not null)
            {
                return local.ExportSymbol() ?? local;
            }
        }

        var declaration = NodeAccessors.DeclarationData(container);
        if (declaration?.Symbol is not null)
        {
            return declaration.Symbol.Exports()?.Get(name);
        }

        return null;
    }

    private void BindCallExpression(Node node)
    {
        if (!SeenCommonJSModuleIndicator && AstTools.IsRequireCall(node, false))
        {
            SetCommonJSModuleIndicator(node);
        }
    }

    private bool SetCommonJSModuleIndicator(Node node)
    {
        _ = node;
        if (File!.CommonJSModuleIndicator is null)
        {
            return false;
        }

        if (!SeenCommonJSModuleIndicator)
        {
            SeenCommonJSModuleIndicator = true;
            if (File.ExternalModuleIndicator is null)
            {
                BindSourceFileAsExternalModule();
            }
        }

        return true;
    }

    private void DeclareCommonJSVariable(string name)
    {
        var locals = GetLocals(File!.AsNode());
        if (locals.Get(name) is not null)
        {
            return;
        }

        var symbol = NewSymbol(SymbolFlags.FunctionScopedVariable | SymbolFlags.ModuleExports, name);
        symbol.SetDeclarations(NewSingleDeclaration(File.AsNode()));
        symbol.SetValueDeclaration(symbol.Declarations()![0]);
        if (name == "module")
        {
            var exportsProperty = NewSymbol(SymbolFlags.ModuleExports | SymbolFlags.Property, "exports");
            exportsProperty.SetDeclarations(symbol.Declarations());
            exportsProperty.SetValueDeclaration(symbol.ValueDeclaration());
            exportsProperty.SetParent(symbol);
            symbol.SetMembers(SymbolTable.NewSymbolTableWithCapacity(1), SymbolExtraArena);
            symbol.Members()!.Set("exports", exportsProperty);
        }

        locals.Set(name, symbol);
    }
}
