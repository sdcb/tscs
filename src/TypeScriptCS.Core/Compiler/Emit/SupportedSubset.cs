// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/compiler/emitter.go (getScriptTransformers and emit guards).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: defines the exact syntax and option boundary of the
// type-erasure-plus-printer slice so later transformers fail explicitly.

using TypeScriptCS.Ast;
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

        if (options.GetEmitModuleDetectionKind() == ModuleDetectionKind.Force)
        {
            throw new EmitUnsupportedException(
                "Forced module detection requires the module transformer and is not supported.");
        }

        if (options.OutFile.Value.Length != 0)
        {
            throw new EmitUnsupportedException("OutFile bundle emit is not supported.");
        }

        if (options.GetIsolatedModules())
        {
            throw new EmitUnsupportedException("IsolatedModules and VerbatimModuleSyntax are not supported.");
        }

        if (options.ExperimentalDecorators.IsTrue() || options.EmitDecoratorMetadata.IsTrue())
        {
            throw new EmitUnsupportedException("Decorator transforms are not supported.");
        }

        if (options.Jsx != JsxEmit.None || options.GetJSXTransformEnabled())
        {
            throw new EmitUnsupportedException("JSX emit is not supported.");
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

        if (options.SourceMap.IsTrue() || options.InlineSourceMap.IsTrue() || options.InlineSources.IsTrue())
        {
            throw new EmitUnsupportedException("Source-map emit is not supported.");
        }
    }

    /// <summary>Validates one source file against the exact syntax handled by this slice.</summary>
    internal static void ValidateSourceFile(SourceFile sourceFile)
    {
        ArgumentNullException.ThrowIfNull(sourceFile);

        if (sourceFile.ScriptKind != ScriptKind.TS)
        {
            throw new EmitUnsupportedException(
                $"Only ScriptKind.TS source files are supported; found {sourceFile.ScriptKind}.");
        }

        if (!sourceFile.FileName.ExtensionIs(TsPathApi.ExtensionTs))
        {
            throw new EmitUnsupportedException(
                $"Only files with the .ts extension are supported; found '{sourceFile.FileName.AsString()}'.");
        }

        if (AstTools.IsExternalModule(sourceFile) || sourceFile.CommonJSModuleIndicator is not null)
        {
            throw new EmitUnsupportedException(
                $"Module source '{sourceFile.FileName.AsString()}' requires import elision or module emit, which are not implemented.");
        }

        ValidateSyntaxTree(sourceFile, "source");
    }

    /// <summary>Validates transformed syntax so unhandled TypeScript forms cannot reach the printer.</summary>
    internal static void ValidateTransformedSourceFile(SourceFile sourceFile)
    {
        ArgumentNullException.ThrowIfNull(sourceFile);
        ValidateSyntaxTree(sourceFile, "transformed source");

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
        });
    }

    private static void ValidateSyntaxTree(SourceFile sourceFile, string context)
    {
        Walk(sourceFile, node =>
        {
            string? reason = node.Kind switch
            {
                Kind.EnumDeclaration or Kind.EnumMember => "enum runtime transform",
                Kind.ModuleDeclaration => "namespace runtime transform",
                Kind.ImportDeclaration or Kind.ImportEqualsDeclaration or Kind.ExportDeclaration or Kind.ExportAssignment
                    => "import elision or module syntax transform",
                Kind.Decorator => "decorator transform",
                Kind.JsxElement or Kind.JsxSelfClosingElement or Kind.JsxOpeningElement or Kind.JsxClosingElement or
                    Kind.JsxFragment or Kind.JsxAttributes or Kind.JsxAttribute or Kind.JsxExpression or Kind.JsxText or
                    Kind.JsxNamespacedName or Kind.JsxTextAllWhiteSpaces => "JSX transform",
                _ => null,
            };

            if (reason is not null)
            {
                throw new EmitUnsupportedException(
                    $"{reason} is required by {node.KindString()} in {context} '{sourceFile.FileName.AsString()}'.");
            }

            if (AstTools.HasSyntacticModifier(node, ModifierFlags.Export | ModifierFlags.Decorator))
            {
                throw new EmitUnsupportedException(
                    $"export or decorator syntax on {node.KindString()} requires an unimplemented transform in {context} '{sourceFile.FileName.AsString()}'.");
            }

            if (node.Kind == Kind.Parameter &&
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

            if (node.Kind == Kind.MetaProperty && AstTools.IsImportMeta(node))
            {
                throw new EmitUnsupportedException(
                    $"import.meta requires module emit in {context} '{sourceFile.FileName.AsString()}'.");
            }
        });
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
