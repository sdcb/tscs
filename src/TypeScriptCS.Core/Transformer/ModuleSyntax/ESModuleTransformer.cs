// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7,
// .reference/TypeScript/tsc/internal/transformers/moduletransforms/esmodule.go and utilities.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated the ES module syntax visitor for the ESNext slice to C#.

using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Transformer.Visitor;
using AstTools = TypeScriptCS.Ast.Ast;
using CoreSlice = TypeScriptCS.Core.Slice;
using TransformerBase = TypeScriptCS.Transformer.Visitor.Transformer;

namespace TypeScriptCS.Transformer.ModuleSyntax;

/// <summary>Transforms ES module declarations and module markers for ES module output kinds.</summary>
internal sealed class ESModuleTransformer : TransformerBase
{
    private readonly CompilerOptions _compilerOptions;
    private readonly Func<HasFileName, ModuleKind> _getEmitModuleFormatOfFile;
    private SourceFile? _currentSourceFile;

    /// <summary>Initializes the ES module syntax transform from shared transformer options.</summary>
    internal ESModuleTransformer(TransformOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _compilerOptions = options.CompilerOptions
            ?? throw new ArgumentNullException(nameof(options.CompilerOptions));
        _getEmitModuleFormatOfFile = options.GetEmitModuleFormatOfFile
            ?? (_ => _compilerOptions.GetEmitModuleKind());
        NewTransformer(Visit, options.Context);
    }

    /// <summary>Visits a node and applies ES module syntax transformations at module boundaries.</summary>
    private Node? Visit(Node? input)
    {
        if (input is null)
        {
            return null;
        }

        return input.Kind switch
        {
            Kind.SourceFile => VisitSourceFile(input.AsSourceFile()),
            Kind.ImportDeclaration => VisitImportDeclaration((ImportDeclaration)input),
            Kind.ImportEqualsDeclaration => VisitImportEqualsDeclaration((ImportEqualsDeclaration)input),
            Kind.ExportAssignment => VisitExportAssignment((ExportAssignment)input),
            Kind.ExportDeclaration => VisitExportDeclaration((ExportDeclaration)input),
            Kind.CallExpression => VisitCallExpression((CallExpression)input),
            _ => Visitor!.VisitEachChild(input),
        };
    }

    /// <summary>Visits source elements and restores the module marker with an empty export when needed.</summary>
    private Node VisitSourceFile(SourceFile node)
    {
        if (node.IsDeclarationFile ||
            !(AstTools.IsExternalModule(node) || _compilerOptions.GetIsolatedModules()))
        {
            return node.AsNode();
        }

        _currentSourceFile = node;
        SourceFile result = Visitor!.VisitEachChild(node)!.AsSourceFile();

        // Upstream attaches and reads emit helpers after visiting. This slice does not create emit helpers;
        // options that request external helper generation are rejected at the same call site below.
        ModuleKind fileModuleKind = _getEmitModuleFormatOfFile(node);
        _ = CreateExternalHelpersImportDeclarationIfNeeded(node, fileModuleKind);

        if (AstTools.IsExternalModule(result) &&
            _compilerOptions.GetEmitModuleKind() != ModuleKind.Preserve &&
            !CoreSlice.Some(result.Statements?.Nodes, AstTools.IsExternalModuleIndicator))
        {
            var statements = new List<Node>();
            if (result.Statements?.Nodes is { } existing)
            {
                statements.AddRange(existing);
            }

            statements.Add(CreateEmptyImports(Factory!));
            NodeList statementList = Factory!.NewNodeList(statements.ToArray());
            statementList.Loc = result.Statements!.Loc;
            result = Factory.UpdateSourceFile(result, statementList, node.EndOfFileToken).AsSourceFile();
        }

        _currentSourceFile = null;
        return result.AsNode();
    }

    /// <summary>Preserves runtime import declarations and rejects unsupported relative-extension rewriting.</summary>
    private Node VisitImportDeclaration(ImportDeclaration node)
    {
        if (!_compilerOptions.RewriteRelativeImportExtensions.IsTrue())
        {
            return node.AsNode();
        }

        Node? updatedModuleSpecifier = RewriteModuleSpecifier(node.ModuleSpecifier, _currentSourceFile);
        return Factory!.UpdateImportDeclaration(
            node,
            null,
            Visitor!.VisitNode(node.ImportClause),
            updatedModuleSpecifier,
            Visitor.VisitNode(node.Attributes));
    }

    /// <summary>Elides import-equals declarations for non-Node ES module output kinds.</summary>
    private Node? VisitImportEqualsDeclaration(ImportEqualsDeclaration node)
    {
        if ((int)_compilerOptions.GetEmitModuleKind() < (int)ModuleKind.Node16)
        {
            return null;
        }

        if (!AstTools.IsExternalModuleImportEqualsDeclaration(node.AsNode()))
        {
            throw new InvalidOperationException(
                "import= for internal module references should be handled in an earlier transformer.");
        }

        throw new NotSupportedException(
            "Node16 and Preserve import= rewriting requires generated require helpers that are not yet ported.");
    }

    /// <summary>Elides export-equals assignments for ES module output kinds other than Preserve.</summary>
    private Node? VisitExportAssignment(ExportAssignment node)
    {
        if (!node.IsExportEquals)
        {
            return Visitor!.VisitEachChild(node);
        }

        if (_compilerOptions.GetEmitModuleKind() != ModuleKind.Preserve)
        {
            return null;
        }

        throw new NotSupportedException(
            "Preserve export= rewriting requires the printer factory assignment helper that is not yet ported.");
    }

    /// <summary>Preserves runtime export declarations and handles the ESNext module specifier update path.</summary>
    private Node VisitExportDeclaration(ExportDeclaration node)
    {
        if (node.ModuleSpecifier is null)
        {
            return node.AsNode();
        }

        Node? updatedModuleSpecifier = RewriteModuleSpecifier(node.ModuleSpecifier, _currentSourceFile);
        if ((int)_compilerOptions.GetEmitModuleKind() > (int)ModuleKind.ES2015 ||
            node.ExportClause is null ||
            !AstTools.IsNamespaceExport(node.ExportClause))
        {
            return Factory!.UpdateExportDeclaration(
                node,
                null,
                false,
                node.ExportClause,
                updatedModuleSpecifier,
                Visitor!.VisitNode(node.Attributes));
        }

        throw new NotSupportedException(
            "ES2015 export * as namespace rewriting requires generated names that are not yet ported.");
    }

    /// <summary>Visits call expressions and preserves ordinary calls without relative-extension rewriting.</summary>
    private Node? VisitCallExpression(CallExpression node)
    {
        if (_compilerOptions.RewriteRelativeImportExtensions.IsTrue())
        {
            Node[]? arguments = node.Arguments?.Nodes;
            bool mayRewrite = !_compilerOptions.DisableDynamicImportExtensionRewriting.IsTrue() ||
                (arguments is { Length: > 0 } && AstTools.IsStringLiteralLike(arguments[0]));
            if (mayRewrite)
            {
                bool isImportCall = IsImportCall(node) && arguments is { Length: > 0 };
                bool isRequireCall = AstTools.IsInJSFile(node) &&
                    AstTools.IsRequireCall(node, false);
                if (isImportCall || isRequireCall)
                {
                    return VisitImportOrRequireCall(node);
                }
            }
        }

        return Visitor!.VisitEachChild(node);
    }

    /// <summary>Handles empty-argument calls directly and rejects module specifier rewriting.</summary>
    private Node? VisitImportOrRequireCall(CallExpression node)
    {
        if (node.Arguments?.Nodes is not { Length: > 0 })
        {
            return Visitor!.VisitEachChild(node);
        }

        throw new NotSupportedException(
            "Dynamic import and require extension rewriting requires content-mapper and output-path support.");
    }

    /// <summary>Rewrites a module specifier when relative-import rewriting is enabled.</summary>
    private Node? RewriteModuleSpecifier(Node? node, SourceFile? sourceFile)
    {
        _ = sourceFile;
        if (node is null || !AstTools.IsStringLiteralLike(node) ||
            !_compilerOptions.RewriteRelativeImportExtensions.IsTrue())
        {
            return node;
        }

        throw new NotSupportedException(
            "Relative import extension rewriting requires content-mapper and output-path support.");
    }

    /// <summary>Rejects external helper import generation while keeping the upstream call-site order.</summary>
    private Node? CreateExternalHelpersImportDeclarationIfNeeded(SourceFile sourceFile, ModuleKind fileModuleKind)
    {
        _ = fileModuleKind;
        if (_compilerOptions.ImportHelpers.IsTrue() && AstTools.IsExternalModule(sourceFile))
        {
            throw new NotSupportedException(
                "External helper import generation requires emit-helper and prologue support that is not yet ported.");
        }

        return null;
    }

    /// <summary>Creates the empty export declaration used to retain a source file's external-module marker.</summary>
    private static Node CreateEmptyImports(NodeFactory factory)
    {
        return factory.NewExportDeclaration(
            null,
            false,
            factory.NewNamedExports(factory.NewNodeList(null)),
            null,
            null);
    }

    /// <summary>Determines whether a call expression is an import call, including import phase meta-properties.</summary>
    private static bool IsImportCall(Node node)
    {
        if (!AstTools.IsCallExpression(node))
        {
            return false;
        }

        Node expression = NodeAccessors.Expression(node)!;
        return expression.Kind == Kind.ImportKeyword ||
            IsImportMetaProperty(expression, "defer") ||
            IsImportMetaProperty(expression, "source");
    }

    /// <summary>Determines whether a node is an import meta-property with the supplied name.</summary>
    private static bool IsImportMetaProperty(Node node, string name)
    {
        if (node.Kind != Kind.MetaProperty)
        {
            return false;
        }

        var metaProperty = (MetaProperty)node;
        return metaProperty.KeywordToken == Kind.ImportKeyword &&
            metaProperty.Name is Identifier identifier &&
            identifier.Text == name;
    }
}
