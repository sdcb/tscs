// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Upstream sources: .reference/TypeScript/tsc/internal/core/core.go,
// .reference/TypeScript/tsc/internal/ast/utilities.go, and
// .reference/TypeScript/tsc/internal/compiler/fileloader.go.
// English documentation is part of the TypeScriptCS port.

using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.TsPath;
using AstApi = TypeScriptCS.Ast.Ast;
using TsPathApi = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.Compiler.Graph;

/// <summary>Computes script kinds and resolution modes used while loading the graph.</summary>
internal static class ProgramGraphModes
{
    /// <summary>Returns the upstream script kind selected from a rooted file name.</summary>
    internal static ScriptKind GetScriptKindFromFileName(RootedFilePath fileName)
    {
        string extension = fileName.AnyExtension(null, CaseSensitivity.CaseSensitive);
        if (extension.Length != 0)
        {
            switch (extension.ToLowerInvariant())
            {
                case TsPathApi.ExtensionJs:
                case TsPathApi.ExtensionCjs:
                case TsPathApi.ExtensionMjs:
                    return ScriptKind.JS;
                case TsPathApi.ExtensionJsx:
                    return ScriptKind.JSX;
                case TsPathApi.ExtensionTs:
                case TsPathApi.ExtensionCts:
                case TsPathApi.ExtensionMts:
                    return ScriptKind.TS;
                case TsPathApi.ExtensionTsx:
                    return ScriptKind.TSX;
                case TsPathApi.ExtensionJson:
                    return ScriptKind.JSON;
            }
        }

        return ScriptKind.Unknown;
    }

    /// <summary>Returns the script kind selected from a file name, defaulting to TypeScript.</summary>
    internal static ScriptKind EnsureScriptKindFromFileName(RootedFilePath fileName)
    {
        ScriptKind kind = GetScriptKindFromFileName(fileName);
        return kind == ScriptKind.Unknown ? ScriptKind.TS : kind;
    }

    /// <summary>Returns the implied node module format for a rooted file name.</summary>
    internal static ModuleKind GetImpliedNodeFormatForFile(RootedFilePath fileName, string packageJsonType)
    {
        if (fileName.ExtensionIsOneOf(
            [TsPathApi.ExtensionDmts, TsPathApi.ExtensionMts, TsPathApi.ExtensionMjs]))
        {
            return ModuleKind.ESNext;
        }

        if (fileName.ExtensionIsOneOf(
            [TsPathApi.ExtensionDcts, TsPathApi.ExtensionCts, TsPathApi.ExtensionCjs]))
        {
            return ModuleKind.CommonJS;
        }

        if (fileName.ExtensionIsOneOf(
            [
                TsPathApi.ExtensionDts,
                TsPathApi.ExtensionTs,
                TsPathApi.ExtensionTsx,
                TsPathApi.ExtensionJs,
                TsPathApi.ExtensionJsx,
            ]))
        {
            return string.Equals(packageJsonType, "module", StringComparison.Ordinal)
                ? ModuleKind.ESNext
                : ModuleKind.CommonJS;
        }

        return ModuleKind.None;
    }

    /// <summary>Returns whether package-map-aware syntax selects a concrete resolution mode.</summary>
    internal static bool ImportSyntaxAffectsModuleResolution(CompilerOptions options)
    {
        ModuleResolutionKind moduleResolution = options.GetModuleResolutionKind();
        return (int)ModuleResolutionKind.Node16 <= (int)moduleResolution &&
                (int)moduleResolution <= (int)ModuleResolutionKind.NodeNext ||
            options.GetResolvePackageJsonExports() ||
            options.GetResolvePackageJsonImports();
    }

    /// <summary>Returns the resolution mode for a source-file type reference directive.</summary>
    internal static ModuleKind GetModeForTypeReferenceDirectiveInFile(
        FileReference reference,
        RootedFilePath fileName,
        SourceFileMetaData metadata,
        CompilerOptions options)
    {
        if (reference.ResolutionMode != ModuleKind.None)
        {
            return reference.ResolutionMode;
        }

        return GetDefaultResolutionModeForFile(fileName, metadata, options);
    }

    /// <summary>Returns the default resolution mode for a file under the supplied options.</summary>
    internal static ModuleKind GetDefaultResolutionModeForFile(
        RootedFilePath fileName,
        SourceFileMetaData metadata,
        CompilerOptions options)
    {
        return ImportSyntaxAffectsModuleResolution(options)
            ? AstApi.GetImpliedNodeFormatForEmitWorker(fileName, options.GetEmitModuleKind(), metadata)
            : ModuleKind.None;
    }

    /// <summary>Returns the resolution mode for one real module-specifier usage.</summary>
    internal static ModuleKind GetModeForUsageLocation(
        RootedFilePath fileName,
        SourceFileMetaData metadata,
        Node usage,
        CompilerOptions options)
    {
        Node? parent = usage.Parent;
        if (parent is ImportDeclaration { Attributes: not null } ||
            parent is ExportDeclaration { Attributes: not null } ||
            parent is JSDocImportTag { Attributes: not null })
        {
            throw new NotSupportedException(
                "Import attribute resolution mode overrides are not implemented in ProgramGraph.");
        }

        if (parent is not null &&
            (AstApi.IsRequireCall(parent, false) ||
             AstApi.IsExternalModuleReference(parent) &&
             parent.Parent is not null &&
             AstApi.IsImportEqualsDeclaration(parent.Parent)))
        {
            return ModuleKind.CommonJS;
        }

        ModuleKind fileEmitMode = GetEmitModuleFormatOfFileWorker(fileName, options, metadata);
        Node? call = WalkUpParenthesizedExpressions(parent);
        if (IsImportCall(call))
        {
            if (IsSourcePhaseImportCall(call!))
            {
                return ModuleKind.ESNext;
            }

            if (ShouldTransformImportCall(fileName, options, fileEmitMode))
            {
                return ModuleKind.CommonJS;
            }

            return ModuleKind.ESNext;
        }

        if (fileEmitMode == ModuleKind.CommonJS)
        {
            return ModuleKind.CommonJS;
        }

        if (fileEmitMode.IsNonNodeESM() || fileEmitMode == ModuleKind.Preserve)
        {
            return ModuleKind.ESNext;
        }

        return ModuleKind.None;
    }

    /// <summary>Returns the resolution mode for a loader-synthesized import declaration.</summary>
    internal static ModuleKind GetModeForSyntheticImport(
        RootedFilePath fileName,
        SourceFileMetaData metadata,
        CompilerOptions options)
    {
        ModuleKind fileEmitMode = GetEmitModuleFormatOfFileWorker(fileName, options, metadata);
        if (fileEmitMode == ModuleKind.CommonJS)
        {
            return ModuleKind.CommonJS;
        }

        if (fileEmitMode.IsNonNodeESM() || fileEmitMode == ModuleKind.Preserve)
        {
            return ModuleKind.ESNext;
        }

        return ModuleKind.None;
    }

    /// <summary>Returns the effective emit format for a source file.</summary>
    internal static ModuleKind GetEmitModuleFormatOfFileWorker(
        RootedFilePath fileName,
        CompilerOptions options,
        SourceFileMetaData metadata)
    {
        ModuleKind result = AstApi.GetImpliedNodeFormatForEmitWorker(
            fileName,
            options.GetEmitModuleKind(),
            metadata);
        return result != ModuleKind.None ? result : options.GetEmitModuleKind();
    }

    /// <summary>Returns whether a module-specifier node belongs to a source-phase import.</summary>
    internal static bool IsSourcePhaseImportDeclarationOrCall(Node? node)
    {
        if (node is null)
        {
            return false;
        }

        if (node is ImportDeclaration importDeclaration)
        {
            return importDeclaration.ImportClause is ImportClause clause &&
                clause.PhaseModifier == Kind.SourceKeyword;
        }

        return IsSourcePhaseImportCall(node);
    }

    /// <summary>Returns whether a node is an import.source(...) call.</summary>
    internal static bool IsSourcePhaseImportCall(Node node)
    {
        return node is CallExpression call && IsImportSourceMetaProperty(call.Expression);
    }

    private static bool IsImportSourceMetaProperty(Node? node)
    {
        return node is MetaProperty metaProperty &&
            metaProperty.KeywordToken == Kind.ImportKeyword &&
            metaProperty.Name is Identifier identifier &&
            string.Equals(identifier.Text, "source", StringComparison.Ordinal);
    }

    private static bool IsImportCall(Node? node)
    {
        return node is CallExpression call && call.Expression?.Kind == Kind.ImportKeyword;
    }

    private static Node? WalkUpParenthesizedExpressions(Node? node)
    {
        while (node is ParenthesizedExpression parenthesized)
        {
            node = parenthesized.Parent;
        }

        return node;
    }

    private static bool ShouldTransformImportCall(
        RootedFilePath fileName,
        CompilerOptions options,
        ModuleKind impliedNodeFormatForEmit)
    {
        _ = fileName;
        ModuleKind moduleKind = options.GetEmitModuleKind();
        if ((int)ModuleKind.Node16 <= (int)moduleKind &&
                (int)moduleKind <= (int)ModuleKind.NodeNext ||
            moduleKind == ModuleKind.Preserve)
        {
            return false;
        }

        return (int)impliedNodeFormatForEmit < (int)ModuleKind.ES2015;
    }

    /// <summary>Returns the JSX implicit import base selected from options and source pragmas.</summary>
    internal static string GetJSXImplicitImportBase(CompilerOptions options, SourceFile file)
    {
        Pragma? jsxImportSourcePragma = GetPragmaFromSourceFile(file, "jsximportsource");
        Pragma? jsxRuntimePragma = GetPragmaFromSourceFile(file, "jsxruntime");
        if (string.Equals(GetPragmaArgument(jsxRuntimePragma, "factory"), "classic", StringComparison.Ordinal))
        {
            return string.Empty;
        }

        if (options.Jsx == JsxEmit.ReactJSX ||
            options.Jsx == JsxEmit.ReactJSXDev ||
            options.JsxImportSource.Length != 0 ||
            jsxImportSourcePragma is not null ||
            string.Equals(GetPragmaArgument(jsxRuntimePragma, "factory"), "automatic", StringComparison.Ordinal))
        {
            string result = GetPragmaArgument(jsxImportSourcePragma, "factory");
            if (result.Length == 0)
            {
                result = options.JsxImportSource;
            }

            if (result.Length == 0)
            {
                result = "react";
            }

            return result;
        }

        return string.Empty;
    }

    /// <summary>Builds the synthetic JSX runtime module specifier from an import base.</summary>
    internal static string GetJSXRuntimeImport(string importBase, CompilerOptions options)
    {
        if (importBase.Length == 0)
        {
            return string.Empty;
        }

        return importBase + "/" + (options.Jsx == JsxEmit.ReactJSXDev ? "jsx-dev-runtime" : "jsx-runtime");
    }

    private static Pragma? GetPragmaFromSourceFile(SourceFile? file, string name)
    {
        Pragma? result = null;
        if (file?.Pragmas is { } pragmas)
        {
            for (int index = 0; index < pragmas.Length; index++)
            {
                if (string.Equals(pragmas[index].Name, name, StringComparison.Ordinal))
                {
                    result = pragmas[index];
                }
            }
        }

        return result;
    }

    private static string GetPragmaArgument(Pragma? pragma, string name)
    {
        if (pragma is { Args: { } args } && args.TryGetValue(name, out PragmaArgument argument))
        {
            return argument.Value;
        }

        return string.Empty;
    }
}
