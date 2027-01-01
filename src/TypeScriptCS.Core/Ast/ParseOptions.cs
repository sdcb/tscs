// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/ast/parseoptions.go and tsc/internal/ast/utilities.go (GetImpliedNodeFormatForEmitWorker).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated source-file parse options and external-module format detection to C#.

using TypeScriptCS.Core;
using TypeScriptCS.TsPath;
using TsPathHelpers = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.Ast;

/// <summary>Stores the path and module-detection options used to parse a source file.</summary>
internal struct SourceFileParseOptions
{
    /// <summary>Gets or sets the rooted source file path.</summary>
    internal RootedFilePath FileName { get; set; }

    /// <summary>Gets or sets the canonical path key for the source file.</summary>
    internal PathKey PathKey { get; set; }

    /// <summary>Gets or sets options controlling external module detection.</summary>
    internal ExternalModuleIndicatorOptions ExternalModuleIndicatorOptions { get; set; }
}

/// <summary>Controls how a parsed source file is identified as an external module.</summary>
internal struct ExternalModuleIndicatorOptions
{
    /// <summary>Indicates that JSX tags can mark a file as an external module.</summary>
    internal bool JSX { get; set; }

    /// <summary>Forces a non-declaration file to be treated as an external module.</summary>
    internal bool Force { get; set; }
}

internal static partial class Ast
{
    private static readonly string[] IsFileForcedToBeModuleByFormatExtensions =
        [TsPathHelpers.ExtensionCjs, TsPathHelpers.ExtensionCts, TsPathHelpers.ExtensionMjs, TsPathHelpers.ExtensionMts];

    /// <summary>Gets external-module detection options for the supplied file and compiler settings.</summary>
    internal static ExternalModuleIndicatorOptions GetExternalModuleIndicatorOptions(
        RootedFilePath fileName,
        CompilerOptions options,
        SourceFileMetaData metadata)
    {
        if (fileName.IsDeclarationFile())
        {
            return default;
        }

        switch (options.GetEmitModuleDetectionKind())
        {
            case ModuleDetectionKind.Force:
                // All non-declaration files are modules; declaration files still use normal detection.
                return new ExternalModuleIndicatorOptions { Force = true };
            case ModuleDetectionKind.Legacy:
                // Files are modules if they contain imports, exports, or import.meta.
                return default;
            case ModuleDetectionKind.Auto:
                // Node16/NodeNext ESM files are forced modules; React JSX modes can mark JSX tags as modules.
                return new ExternalModuleIndicatorOptions
                {
                    JSX = options.Jsx == JsxEmit.ReactJSX || options.Jsx == JsxEmit.ReactJSXDev,
                    Force = IsFileForcedToBeModuleByFormat(fileName, options, metadata),
                };
            default:
                return default;
        }
    }

    private static bool IsFileForcedToBeModuleByFormat(
        RootedFilePath fileName,
        CompilerOptions options,
        SourceFileMetaData metadata)
    {
        // Declaration files are excluded above for backwards compatibility.
        if (GetImpliedNodeFormatForEmitWorker(fileName, options.GetEmitModuleKind(), metadata) == ModuleKind.ESNext ||
            fileName.ExtensionIsOneOf(IsFileForcedToBeModuleByFormatExtensions))
        {
            return true;
        }

        return false;
    }

    /// <summary>Gets the implied node format used when emitting the supplied file.</summary>
    internal static ModuleKind GetImpliedNodeFormatForEmitWorker(
        RootedFilePath fileName,
        ModuleKind emitModuleKind,
        SourceFileMetaData sourceFileMetaData)
    {
        if ((int)ModuleKind.Node16 <= (int)emitModuleKind &&
            (int)emitModuleKind <= (int)ModuleKind.NodeNext)
        {
            return sourceFileMetaData.ImpliedNodeFormat;
        }

        if (sourceFileMetaData.ImpliedNodeFormat == ModuleKind.CommonJS &&
            (sourceFileMetaData.PackageJsonType == "commonjs" ||
                fileName.ExtensionIsOneOf([TsPathHelpers.ExtensionCjs, TsPathHelpers.ExtensionCts])))
        {
            return ModuleKind.CommonJS;
        }

        if (sourceFileMetaData.ImpliedNodeFormat == ModuleKind.ESNext &&
            (sourceFileMetaData.PackageJsonType == "module" ||
                fileName.ExtensionIsOneOf([TsPathHelpers.ExtensionMjs, TsPathHelpers.ExtensionMts])))
        {
            return ModuleKind.ESNext;
        }

        return ModuleKind.None;
    }
}

// SetExternalModuleIndicator and its tree-walking helpers still depend on modifier,
// import.meta, and SubtreeFacts helpers that are not yet present in TypeScriptCS.Core.
