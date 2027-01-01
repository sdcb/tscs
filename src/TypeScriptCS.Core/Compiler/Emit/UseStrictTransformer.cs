// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/transformers/estransforms/usestrict.go and .reference/TypeScript/tsc/internal/printer/factory.go (EnsureUseStrict).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated the prologue-only strict-mode stage so
// the guarded emitter can share its transform context with the real type eraser.

using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Printer.Emit;
using AstTools = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Compiler.Emit;

/// <summary>Applies the upstream <c>"use strict"</c> prologue insertion rule.</summary>
internal static class UseStrictTransformer
{
    /// <summary>Returns a source file whose statement list obeys upstream strict-mode insertion.</summary>
    internal static SourceFile TransformSourceFile(
        SourceFile node,
        CompilerOptions compilerOptions,
        ModuleKind format,
        EmitContext emitContext)
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(compilerOptions);
        ArgumentNullException.ThrowIfNull(emitContext);

        if (node.ScriptKind == ScriptKind.JSON)
        {
            return node;
        }

        bool isExternalModule = AstTools.IsExternalModule(node);
        ModuleKind moduleKind = compilerOptions.GetEmitModuleKind();
        if (isExternalModule &&
            (int)moduleKind >= (int)ModuleKind.ES2015 &&
            (moduleKind == ModuleKind.Preserve || (int)format >= (int)ModuleKind.ES2015))
        {
            return node;
        }

        NodeFactory factory = emitContext.Factory;
        NodeList statements = node.Statements ?? throw new InvalidOperationException("Source file has no statement list.");
        Node[] ensured = EnsureUseStrict(factory, statements.Nodes);
        NodeList statementList = factory.NewNodeList(ensured);
        statementList.Loc = statements.Loc;
        return factory.UpdateSourceFile(node, statementList, node.EndOfFileToken).AsSourceFile();
    }

    private static Node[] EnsureUseStrict(NodeFactory factory, Node[]? statements)
    {
        Node[] source = statements ?? [];
        foreach (Node statement in source)
        {
            if (AstTools.IsPrologueDirective(statement) &&
                statement is ExpressionStatement { Expression: StringLiteral { Text: "use strict" } })
            {
                return source;
            }

            break;
        }

        Node useStrictPrologue = factory.NewExpressionStatement(
            factory.NewStringLiteral("use strict", TokenFlags.None));
        Node[] result = new Node[source.Length + 1];
        result[0] = useStrictPrologue;
        Array.Copy(source, 0, result, 1, source.Length);
        return result;
    }
}
