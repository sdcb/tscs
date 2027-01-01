// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/binder/binder.go (JSX attributes and attribute binding).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated bindJsxAttributes and bindJsxAttribute to C#
// for TypeScriptCS; anonymous object-literal symbol naming and attribute property
// declaration flags follow Go.

using TypeScriptCS.Ast;
using AstTools = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Binder;

internal sealed partial class Binder
{
    private void BindJsxAttributes(Node node)
    {
        BindAnonymousDeclaration(node, SymbolFlags.ObjectLiteral, AstTools.InternalSymbolNameJSXAttributes);
    }

    private void BindJsxAttribute(Node node, SymbolFlags symbolFlags, SymbolFlags symbolExcludes)
    {
        DeclareSymbolAndAddToSymbolTable(node, symbolFlags, symbolExcludes);
    }
}
