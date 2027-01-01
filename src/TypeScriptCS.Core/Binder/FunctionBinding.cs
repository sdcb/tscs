// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/binder/binder.go (function expression and arrow function binding).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated bindFunctionExpression to C# for TypeScriptCS;
// flow-slot publication, named-expression strict checks, async flags, and anonymous
// function symbol naming follow Go.

using TypeScriptCS.Ast;
using AstTools = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Binder;

internal sealed partial class Binder
{
    private void BindFunctionExpression(Node node)
    {
        if (!File!.IsDeclarationFile &&
            (node.Flags & NodeFlags.Ambient) == 0 &&
            IsAsyncFunction(node))
        {
            EmitFlags |= NodeFlags.HasAsyncFunctions;
        }

        SetFlowNode(node, CurrentFlow);
        var bindingName = AstTools.InternalSymbolNameFunction;
        if (node.Kind == Kind.FunctionExpression && NodeAccessors.Name(node) is { } name)
        {
            CheckStrictModeFunctionName(node);
            bindingName = NodeAccessors.Text(name);
        }

        BindAnonymousDeclaration(node, SymbolFlags.Function, bindingName);
    }
}
