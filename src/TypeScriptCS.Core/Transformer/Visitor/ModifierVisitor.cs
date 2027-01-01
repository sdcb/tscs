// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7,
// .reference/TypeScript/tsc/internal/transformers/modifiervisitor.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated modifier filtering and extraction to C#.

using TypeScriptCS.Ast;
using TypeScriptCS.Printer.Emit;
using AstTools = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Transformer.Visitor;

/// <summary>Drops modifier tokens that are not present in <see cref="AllowedModifiers"/>.</summary>
internal sealed class ModifierVisitor : Transformer
{
    /// <summary>Gets or sets the modifier flags that may remain in the output.</summary>
    internal ModifierFlags AllowedModifiers { get; set; }

    /// <summary>Returns a modifier when allowed, or removes it by returning <see langword="null"/>.</summary>
    internal Node? Visit(Node? node)
    {
        Node value = node!;
        ModifierFlags flags = AstTools.ModifierToFlag(value.Kind);
        if (flags != ModifierFlags.None && (flags & AllowedModifiers) == 0)
        {
            return null;
        }

        return value;
    }

    /// <summary>Filters <paramref name="modifiers"/> using the supplied emit context and allowed flags.</summary>
    internal static ModifierList? ExtractModifiers(
        EmitContext emitContext,
        ModifierList? modifiers,
        ModifierFlags allowed)
    {
        if (modifiers is null)
        {
            return null;
        }

        var transformer = new ModifierVisitor { AllowedModifiers = allowed };
        transformer.NewTransformer(transformer.Visit, emitContext);
        return transformer.Visitor!.VisitModifiers(modifiers);
    }
}
