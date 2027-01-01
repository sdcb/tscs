// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7,
// .reference/TypeScript/tsc/internal/transformers/transformer.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated the transformer lifecycle and visitor attachment to C#.

using TypeScriptCS.Ast;
using TypeScriptCS.Printer.Emit;

namespace TypeScriptCS.Transformer.Visitor;

/// <summary>Owns the emit context, node factory, and visitor used by one transformation.</summary>
internal class Transformer
{
    private EmitContext? _emitContext;
    private NodeFactory? _factory;
    private NodeVisitor? _visitor;

    /// <summary>Initializes this transformer with a visit callback and an optional emit context.</summary>
    internal Transformer? NewTransformer(Func<Node?, Node?>? visit, EmitContext? emitContext = null)
    {
        if (_emitContext is not null)
        {
            throw new InvalidOperationException("Transformer already initialized");
        }

        emitContext ??= EmitContext.NewEmitContext();
        _emitContext = emitContext;
        _factory = emitContext.Factory;
        _visitor = emitContext.NewNodeVisitor(visit);
        return this;
    }

    /// <summary>Gets the emit context, or <see langword="null"/> before initialization.</summary>
    internal EmitContext? EmitContext => _emitContext;

    /// <summary>Gets the visitor attached to the emit context, or <see langword="null"/> before initialization.</summary>
    internal NodeVisitor? Visitor => _visitor;

    /// <summary>Gets the factory owned by the emit context, or <see langword="null"/> before initialization.</summary>
    internal NodeFactory? Factory => _factory;

    /// <summary>Transforms a source file through the attached visitor.</summary>
    internal SourceFile TransformSourceFile(SourceFile file)
    {
        return _visitor!.VisitSourceFile(file);
    }
}
