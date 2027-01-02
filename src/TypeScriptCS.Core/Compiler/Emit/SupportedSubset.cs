// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/compiler/emitter.go (getScriptTransformers and emit guards).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: defines the exact syntax, checker dependency, and
// option boundary of the type-erasure-plus-ESNext-module emit slice so missing
// transformers fail explicitly.

using TypeScriptCS.Ast;
using TypeScriptCS.Compiler.RuntimeEmit;
using TypeScriptCS.Core;
using AstTools = TypeScriptCS.Ast.Ast;
using TsPathApi = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.Compiler.Emit;

/// <summary>Rejects syntax and options that require transformers beyond this emit slice.</summary>
internal static class SupportedSubset
{
    /// <summary>Validates options that can affect the guarded JavaScript emit path.</summary>
    internal static void ValidateOptions(CompilerOptions options, EmitOnly emitOnly)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (emitOnly is not (EmitOnly.All or EmitOnly.OnlyJs))
        {
            throw new EmitUnsupportedException(
                $"EmitOnly.{emitOnly} is not supported; this slice emits JavaScript only.");
        }

        if (options.GetEmitScriptTarget() != ScriptTarget.ESNext)
        {
            throw new EmitUnsupportedException(
                "Only the ESNext emit target is supported; downlevel transformers are not available.");
        }

        if (options.GetEmitModuleKind() != ModuleKind.ESNext)
        {
            throw new EmitUnsupportedException(
                "Only ESNext module emit is supported; CommonJS and other module transformers are not available.");
        }

        if (options.OutFile.Value.Length != 0)
        {
            throw new EmitUnsupportedException("OutFile bundle emit is not supported.");
        }

        if (options.ExperimentalDecorators.IsTrue() || options.EmitDecoratorMetadata.IsTrue())
        {
            throw new EmitUnsupportedException("Decorator transforms are not supported.");
        }

        if (options.Jsx != JsxEmit.None && !options.GetJSXTransformEnabled())
        {
            throw new EmitUnsupportedException(
                $"JSX emit mode {options.Jsx} is not supported; use React, ReactJSX, or ReactJSXDev.");
        }

        if (options.RewriteRelativeImportExtensions.IsTrue())
        {
            throw new EmitUnsupportedException("Relative import extension rewriting is not supported.");
        }

        if (options.ImportHelpers.IsTrue())
        {
            throw new EmitUnsupportedException("ImportHelpers is not supported.");
        }

        if (options.IsIncremental() || options.Build.IsTrue() || options.TsBuildInfoFile.Value.Length != 0)
        {
            throw new EmitUnsupportedException("Incremental build info and --build emit are not supported.");
        }

        if (options.GetEmitDeclarations() ||
            options.EmitDeclarationOnly.IsTrue() ||
            options.DeclarationMap.IsTrue() ||
            options.IsolatedDeclarations.IsTrue())
        {
            throw new EmitUnsupportedException("Declaration emit and declaration maps are not supported.");
        }
    }

    /// <summary>Validates one source file against the exact syntax handled by this slice.</summary>
    internal static RuntimeEmitSupportDecision? ValidateSourceFile(SourceFile sourceFile, CompilerOptions options)
    {
        ArgumentNullException.ThrowIfNull(sourceFile);
        ArgumentNullException.ThrowIfNull(options);

        bool isTsxSource = sourceFile.ScriptKind == ScriptKind.TSX;
        if (sourceFile.ScriptKind != ScriptKind.TS && !isTsxSource)
        {
            throw new EmitUnsupportedException(
                $"Only ScriptKind.TS and ScriptKind.TSX source files are supported; found {sourceFile.ScriptKind}.");
        }

        if (isTsxSource)
        {
            if (!sourceFile.FileName.ExtensionIs(TsPathApi.ExtensionTsx))
            {
                throw new EmitUnsupportedException(
                    $"ScriptKind.TSX requires a .tsx file name; found '{sourceFile.FileName.AsString()}'.");
            }

            if (!options.GetJSXTransformEnabled())
            {
                throw new EmitUnsupportedException(
                    $"TSX source '{sourceFile.FileName.AsString()}' requires jsx to be react, react-jsx, or react-jsxdev.");
            }
        }
        else if (!sourceFile.FileName.ExtensionIs(TsPathApi.ExtensionTs) &&
                 !sourceFile.FileName.ExtensionIs(TsPathApi.ExtensionMts))
        {
            throw new EmitUnsupportedException(
                $"Only .ts, .mts, and .tsx source files are supported; found '{sourceFile.FileName.AsString()}'.");
        }

        if (sourceFile.CommonJSModuleIndicator is not null)
        {
            throw new EmitUnsupportedException(
                $"CommonJS module source '{sourceFile.FileName.AsString()}' is not supported by the ESNext module slice.");
        }

        RuntimeEmitSupportDecision? runtimeDecision = null;
        if (options.VerbatimModuleSyntax.IsTrue())
        {
            runtimeDecision = RuntimeEmitSupport.Analyze(sourceFile, options);
            if (!runtimeDecision.CanRun)
            {
                throw new EmitUnsupportedException(
                    runtimeDecision.Reason ?? "The source file requires an unsupported runtime-syntax transform.");
            }
        }

        ValidateUnsupportedSyntax(
            sourceFile,
            "source",
            allowJsx: isTsxSource && options.GetJSXTransformEnabled(),
            allowRuntimeSyntax: runtimeDecision is not null);
        ValidateModuleDependencyBoundary(sourceFile, options);
        return runtimeDecision;
    }

    /// <summary>Ensures the host selected an ES module output format rather than a missing module transformer.</summary>
    internal static void ValidateModuleFormat(ModuleKind format, SourceFile sourceFile)
    {
        ArgumentNullException.ThrowIfNull(sourceFile);
        if ((int)format < (int)ModuleKind.ES2015)
        {
            throw new EmitUnsupportedException(
                $"CommonJS, AMD, UMD, and System emit formats are not supported for '{sourceFile.FileName.AsString()}'.");
        }
    }

    /// <summary>Validates transformed syntax so unhandled TypeScript forms cannot reach the printer.</summary>
    internal static void ValidateTransformedSourceFile(SourceFile sourceFile)
    {
        ArgumentNullException.ThrowIfNull(sourceFile);
        ValidateUnsupportedSyntax(sourceFile, "transformed source", allowJsx: false, allowRuntimeSyntax: false);

        Walk(sourceFile, node =>
        {
            if (AstTools.IsTypeNodeKind(node.Kind))
            {
                throw new EmitUnsupportedException(
                    $"Type erasure left unsupported syntax node {node.KindString()} in '{sourceFile.FileName.AsString()}'.");
            }

            if (AstTools.HasSyntacticModifier(node, ModifierFlags.TypeScriptModifier))
            {
                throw new EmitUnsupportedException(
                    $"TypeScript modifier remains after transformation on {node.KindString()} in '{sourceFile.FileName.AsString()}'.");
            }

            switch (node)
            {
                case ImportEqualsDeclaration:
                    throw new EmitUnsupportedException(
                        $"import-equals syntax remains after ESNext module transformation in '{sourceFile.FileName.AsString()}'.");
                case NamespaceExportDeclaration:
                    throw new EmitUnsupportedException(
                        $"namespace export declaration remains after transformation in '{sourceFile.FileName.AsString()}'.");
                case ExportAssignment exportAssignment when exportAssignment.IsExportEquals:
                    throw new EmitUnsupportedException(
                        $"export-equals syntax remains after ESNext module transformation in '{sourceFile.FileName.AsString()}'.");
                case ImportDeclaration { ImportClause: ImportClause importClause }:
                    if (NodeAccessors.IsTypeOnly(importClause))
                    {
                        throw new EmitUnsupportedException(
                            $"Type-only import clause remains after transformation in '{sourceFile.FileName.AsString()}'.");
                    }

                    if (importClause.NamedBindings is NamedImports { Elements.Nodes: { } importElements })
                    {
                        foreach (Node element in importElements)
                        {
                            if (element is ImportSpecifier { IsTypeOnly: true })
                            {
                                throw new EmitUnsupportedException(
                                    $"Type-only import specifier remains after transformation in '{sourceFile.FileName.AsString()}'.");
                            }
                        }
                    }

                    break;
                case ImportSpecifier { IsTypeOnly: true }:
                    throw new EmitUnsupportedException(
                        $"Type-only import specifier remains after transformation in '{sourceFile.FileName.AsString()}'.");
                case ExportDeclaration exportDeclaration:
                    if (exportDeclaration.IsTypeOnly)
                    {
                        throw new EmitUnsupportedException(
                            $"Type-only export declaration remains after transformation in '{sourceFile.FileName.AsString()}'.");
                    }

                    if (exportDeclaration.ExportClause is NamedExports { Elements.Nodes: { } exportElements })
                    {
                        foreach (Node element in exportElements)
                        {
                            if (element is ExportSpecifier { IsTypeOnly: true })
                            {
                                throw new EmitUnsupportedException(
                                    $"Type-only export specifier remains after transformation in '{sourceFile.FileName.AsString()}'.");
                            }
                        }
                    }

                    break;
                case ExportSpecifier { IsTypeOnly: true }:
                    throw new EmitUnsupportedException(
                        $"Type-only export specifier remains after transformation in '{sourceFile.FileName.AsString()}'.");
            }
        });
    }

    private static void ValidateUnsupportedSyntax(
        SourceFile sourceFile,
        string context,
        bool allowJsx,
        bool allowRuntimeSyntax)
    {
        Walk(sourceFile, node =>
        {
            string? reason = node.Kind switch
            {
                Kind.EnumDeclaration or Kind.EnumMember => allowRuntimeSyntax ? null : "enum runtime transform",
                Kind.ModuleDeclaration => allowRuntimeSyntax ? null : "namespace runtime transform",
                Kind.NamespaceExportDeclaration => "namespace export declaration transform",
                Kind.Decorator => "decorator transform",
                Kind.JsxElement or Kind.JsxSelfClosingElement or Kind.JsxOpeningElement or Kind.JsxClosingElement or
                    Kind.JsxFragment or Kind.JsxOpeningFragment or Kind.JsxClosingFragment or Kind.JsxAttributes or
                    Kind.JsxAttribute or Kind.JsxSpreadAttribute or Kind.JsxExpression or Kind.JsxText or
                    Kind.JsxNamespacedName or Kind.JsxTextAllWhiteSpaces => allowJsx ? null : "JSX transform",
                _ => null,
            };

            if (reason is not null)
            {
                throw new EmitUnsupportedException(
                    $"{reason} is required by {node.KindString()} in {context} '{sourceFile.FileName.AsString()}'.");
            }

            if (AstTools.HasSyntacticModifier(node, ModifierFlags.Decorator))
            {
                throw new EmitUnsupportedException(
                    $"decorator syntax on {node.KindString()} requires an unimplemented transform in {context} '{sourceFile.FileName.AsString()}'.");
            }

            if (!allowRuntimeSyntax &&
                node.Kind == Kind.Parameter &&
                AstTools.HasSyntacticModifier(node, ModifierFlags.ParameterPropertyModifier))
            {
                throw new EmitUnsupportedException(
                    $"Parameter properties require the runtime-syntax transform in {context} '{sourceFile.FileName.AsString()}'.");
            }

            if (node.Kind == Kind.PropertyDeclaration &&
                AstTools.HasSyntacticModifier(node, ModifierFlags.Accessor))
            {
                throw new EmitUnsupportedException(
                    $"Auto-accessor fields require an unimplemented class-fields transform in {context} '{sourceFile.FileName.AsString()}'.");
            }

            if (node.Kind == Kind.VariableDeclarationList && (node.Flags & NodeFlags.Using) != 0)
            {
                throw new EmitUnsupportedException(
                    $"using declarations require an unimplemented transform in {context} '{sourceFile.FileName.AsString()}'.");
            }
        });
    }

    private static void ValidateModuleDependencyBoundary(SourceFile sourceFile, CompilerOptions options)
    {
        if (options.VerbatimModuleSyntax.IsTrue())
        {
            // With verbatimModuleSyntax enabled, upstream skips ImportElision
            // and const-enum inlining, so ESNext module syntax in this slice is
            // independent of checker-resolved references.
            return;
        }

        Walk(sourceFile, node =>
        {
            switch (node)
            {
                case ImportDeclaration importDeclaration:
                    ValidateNonVerbatimImportDeclaration(importDeclaration, sourceFile);
                    break;
                case ImportEqualsDeclaration importEquals:
                    if (!importEquals.IsTypeOnly)
                    {
                        throw CheckerRequired(
                            "a value import-equals declaration",
                            "verbatimModuleSyntax",
                            sourceFile);
                    }

                    break;
                case ExportDeclaration exportDeclaration:
                    ValidateNonVerbatimExportDeclaration(exportDeclaration, sourceFile);
                    break;
                case ExportAssignment:
                    throw CheckerRequired(
                        "an export assignment",
                        "verbatimModuleSyntax",
                        sourceFile);
            }
        });
    }

    private static void ValidateNonVerbatimImportDeclaration(
        ImportDeclaration importDeclaration,
        SourceFile sourceFile)
    {
        if (importDeclaration.ImportClause is not ImportClause importClause)
        {
            // Side-effect-only imports are preserved by upstream ImportElision.
            return;
        }

        if (NodeAccessors.IsTypeOnly(importClause))
        {
            return;
        }

        if (importClause.Name is not null)
        {
            throw CheckerRequired("a default import binding", "verbatimModuleSyntax", sourceFile);
        }

        if (importClause.NamedBindings is not NamedImports namedImports)
        {
            throw CheckerRequired("a namespace import binding", "verbatimModuleSyntax", sourceFile);
        }

        Node[]? elements = namedImports.Elements?.Nodes;
        if (elements is null || elements.Length == 0)
        {
            // Source-written import {} is removed by the checker-independent
            // empty-named-module elision stage before module syntax emission.
            return;
        }

        foreach (Node element in elements)
        {
            if (element is not ImportSpecifier { IsTypeOnly: true })
            {
                throw CheckerRequired("a value import specifier", "verbatimModuleSyntax", sourceFile);
            }
        }
    }

    private static void ValidateNonVerbatimExportDeclaration(
        ExportDeclaration exportDeclaration,
        SourceFile sourceFile)
    {
        if (exportDeclaration.IsTypeOnly || exportDeclaration.ExportClause is null)
        {
            return;
        }

        if (exportDeclaration.ExportClause is NamespaceExport)
        {
            return;
        }

        if (exportDeclaration.ExportClause is not NamedExports namedExports)
        {
            throw CheckerRequired("a value export clause", "verbatimModuleSyntax", sourceFile);
        }

        Node[]? elements = namedExports.Elements?.Nodes;
        if (elements is null || elements.Length == 0)
        {
            // Source-written export {} is removed by the checker-independent
            // empty-named-module elision stage before module syntax emission.
            return;
        }

        foreach (Node element in elements)
        {
            if (element is not ExportSpecifier { IsTypeOnly: true })
            {
                throw CheckerRequired("a value export specifier", "verbatimModuleSyntax", sourceFile);
            }
        }
    }

    private static EmitUnsupportedException CheckerRequired(
        string construct,
        string option,
        SourceFile sourceFile)
    {
        return new EmitUnsupportedException(
            $"ImportElision for {construct} in '{sourceFile.FileName.AsString()}' requires checker reference data; enable {option} to preserve or omit it without checker resolution.");
    }

    private static void Walk(Node node, Action<Node> inspect)
    {
        inspect(node);
        node.ForEachChild(child =>
        {
            Walk(child, inspect);
            return false;
        });
    }
}
