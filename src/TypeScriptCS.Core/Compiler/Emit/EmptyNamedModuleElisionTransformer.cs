// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/transformers/tstransforms/importelision.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ports only the checker-independent removal of
// source-written empty named imports and exports from ImportElisionTransformer.

using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Printer.Emit;
using TypeScriptCS.Transformer.Visitor;

namespace TypeScriptCS.Compiler.Emit;

/// <summary>
/// Removes empty named imports and exports exactly where upstream ImportElision
/// removes them without consulting checker reference results.
/// </summary>
internal sealed class EmptyNamedModuleElisionTransformer
{
    private readonly NodeVisitor _visitor;

    /// <summary>Initializes the syntactic elision visitor for non-verbatim ESNext modules.</summary>
    internal EmptyNamedModuleElisionTransformer(
        CompilerOptions compilerOptions,
        EmitContext emitContext)
    {
        ArgumentNullException.ThrowIfNull(compilerOptions);
        ArgumentNullException.ThrowIfNull(emitContext);
        if (compilerOptions.VerbatimModuleSyntax.IsTrue())
        {
            throw new InvalidOperationException(
                "EmptyNamedModuleElisionTransformer should not be used with VerbatimModuleSyntax.");
        }

        _visitor = emitContext.NewNodeVisitor(Visit);
    }

    /// <summary>Visits a source file after type erasure and returns the updated tree.</summary>
    internal SourceFile TransformSourceFile(SourceFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        return _visitor.VisitSourceFile(file);
    }

    private Node? Visit(Node? input)
    {
        if (input is null)
        {
            return null;
        }

        switch (input.Kind)
        {
            case Kind.ImportDeclaration:
            {
                var importDeclaration = (ImportDeclaration)input;
                if (importDeclaration.ImportClause is ImportClause importClause &&
                    importClause.Name is null &&
                    importClause.NamedBindings is NamedImports { Elements.Nodes: not { Length: > 0 } })
                {
                    return null;
                }

                return input;
            }
            case Kind.ExportDeclaration:
            {
                var exportDeclaration = (ExportDeclaration)input;
                if (exportDeclaration.ExportClause is NamedExports { Elements.Nodes: not { Length: > 0 } })
                {
                    return null;
                }

                return input;
            }
            case Kind.SourceFile:
                return _visitor.VisitEachChild(input);
            default:
                return input;
        }
    }
}
