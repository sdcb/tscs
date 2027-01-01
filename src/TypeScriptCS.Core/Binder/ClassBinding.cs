// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/binder/binder.go (class-like declaration, property worker, and
// property/method/accessor binding).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated to C# for TypeScriptCS; prototype symbol
// creation, member-table selection, optional/accessor flags, and private names follow Go.

using TypeScriptCS.Ast;
using TypeScriptCS.Diagnostics;
using AstTools = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Binder;

internal sealed partial class Binder
{
    private void BindClassLikeDeclaration(Node node)
    {
        var name = NodeAccessors.Name(node);
        if ((node.Flags & NodeFlags.Ambient) == 0)
        {
            CheckStrictModeEvalOrArguments(node, name);
        }

        switch (node.Kind)
        {
            case Kind.ClassDeclaration:
                BindBlockScopedDeclaration(node, SymbolFlags.Class, SymbolFlags.ClassExcludes);
                break;

            case Kind.ClassExpression:
                var nameText = AstTools.InternalSymbolNameClass;
                if (name is not null)
                {
                    nameText = NodeAccessors.Text(name);
                }

                BindAnonymousDeclaration(node, SymbolFlags.Class, nameText);
                break;
        }

        var symbol = GetSymbol(node)!;
        var prototypeSymbol = NewSymbol(SymbolFlags.Property | SymbolFlags.Prototype, "prototype");
        var symbolExport = AstTools.GetExports(symbol, SymbolExtraArena).Get(prototypeSymbol.Name());
        if (symbolExport is not null)
        {
            ErrorOnNode(
                symbolExport.Declarations()![0],
                DiagnosticMessages.DuplicateIdentifier0,
                AstTools.SymbolName(prototypeSymbol));
        }

        AstTools.GetExports(symbol, SymbolExtraArena).Set(prototypeSymbol.Name(), prototypeSymbol);
        prototypeSymbol.SetParent(symbol);
    }

    private void BindPropertyWorker(Node node)
    {
        var isAutoAccessor = IsAutoAccessorPropertyDeclaration(node);
        var includes = isAutoAccessor ? SymbolFlags.Accessor : SymbolFlags.Property;
        var excludes = isAutoAccessor ? SymbolFlags.AccessorExcludes : SymbolFlags.PropertyExcludes;
        BindPropertyOrMethodOrAccessor(
            node,
            includes | GetOptionalSymbolFlagForNode(node),
            excludes);
    }

    private void BindPropertyOrMethodOrAccessor(Node node, SymbolFlags symbolFlags, SymbolFlags symbolExcludes)
    {
        if (!File!.IsDeclarationFile &&
            (node.Flags & NodeFlags.Ambient) == 0 &&
            IsAsyncFunction(node))
        {
            EmitFlags |= NodeFlags.HasAsyncFunctions;
        }

        if (CurrentFlow is not null && IsObjectLiteralOrClassExpressionMethodOrAccessor(node))
        {
            SetFlowNode(node, CurrentFlow);
        }

        if (HasDynamicName(node))
        {
            BindAnonymousDeclaration(node, symbolFlags, AstTools.InternalSymbolNameComputed);
        }
        else
        {
            DeclareSymbolAndAddToSymbolTable(node, symbolFlags, symbolExcludes);
        }
    }
}
