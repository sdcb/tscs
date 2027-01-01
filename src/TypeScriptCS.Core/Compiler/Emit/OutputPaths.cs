// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/outputpaths/outputpaths.go and commonsourcedirectory.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: ported the JavaScript and source-map output path
// calculation used by the guarded emit slice, with explicit rejection outside it.

using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.TsPath;
using AstTools = TypeScriptCS.Ast.Ast;
using TsPathApi = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.Compiler.Emit;

/// <summary>Stores the output paths available to one emitter.</summary>
internal sealed class OutputPaths
{
    /// <summary>Gets the rooted JavaScript output path, or the zero path when none is produced.</summary>
    internal RootedFilePath JsFilePath { get; init; }

    /// <summary>Gets the rooted source-map output path, or the zero path when none is produced.</summary>
    internal RootedFilePath SourceMapFilePath { get; init; }
}

/// <summary>Calculates JavaScript output paths with upstream extension and out-dir order.</summary>
internal static class OutputPathsCalculator
{
    /// <summary>Returns the output paths for a source file under the current guarded subset.</summary>
    internal static OutputPaths GetOutputPathsFor(
        SourceFile sourceFile,
        CompilerOptions options,
        EmitHost host,
        bool forceJs = false)
    {
        ArgumentNullException.ThrowIfNull(sourceFile);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(host);

        string contentMapper = sourceFile.ContentMapper();
        if (contentMapper.Length != 0)
        {
            throw new EmitUnsupportedException(
                $"Content-mapped source emission is not supported for '{sourceFile.FileName.AsString()}'.");
        }

        RootedFilePath fileName = sourceFile.FileName;
        RootedFilePath ownOutputFilePath = GetOwnEmitOutputFilePathForFileName(
            fileName,
            options,
            host,
            GetOutputExtensionForFileName(fileName, options.Jsx));
        bool isJsonFile = AstTools.IsJsonSourceFile(sourceFile);
        bool isJsonEmittedToSameLocation = isJsonFile &&
            host.CaseSensitivity.CompareFilePaths(fileName, ownOutputFilePath) == 0;

        RootedFilePath jsFilePath = default;
        RootedFilePath sourceMapFilePath = default;
        if ((forceJs || !options.EmitDeclarationOnly.IsTrue()) && !isJsonEmittedToSameLocation)
        {
            jsFilePath = ownOutputFilePath;
            if (!isJsonFile)
            {
                sourceMapFilePath = GetSourceMapFilePath(jsFilePath, options);
            }
        }

        return new OutputPaths
        {
            JsFilePath = jsFilePath,
            SourceMapFilePath = sourceMapFilePath,
        };
    }

    /// <summary>Maps a source file name to the JavaScript-family output extension.</summary>
    internal static string GetOutputExtensionForFileName(RootedFilePath fileName, JsxEmit jsx)
    {
        string text = fileName.AsString();
        if (TsPathApi.FileExtensionIs(text, TsPathApi.ExtensionJson))
        {
            return TsPathApi.ExtensionJson;
        }

        if (jsx == JsxEmit.Preserve &&
            TsPathApi.FileExtensionIsOneOf(text, [TsPathApi.ExtensionJsx, TsPathApi.ExtensionTsx]))
        {
            return TsPathApi.ExtensionJsx;
        }

        if (TsPathApi.FileExtensionIsOneOf(text, [TsPathApi.ExtensionMts, TsPathApi.ExtensionMjs]))
        {
            return TsPathApi.ExtensionMjs;
        }

        if (TsPathApi.FileExtensionIsOneOf(text, [TsPathApi.ExtensionCts, TsPathApi.ExtensionCjs]))
        {
            return TsPathApi.ExtensionCjs;
        }

        return TsPathApi.ExtensionJs;
    }

    /// <summary>Returns the source-map output path when a separate source map is requested.</summary>
    internal static RootedFilePath GetSourceMapFilePath(RootedFilePath jsFilePath, CompilerOptions options)
    {
        return options.SourceMap.IsTrue() && !options.InlineSourceMap.IsTrue()
            ? jsFilePath.AppendSuffix(".map")
            : default;
    }

    /// <summary>Relocates a source file into a new directory using its common-source-relative path.</summary>
    internal static RootedFilePath GetSourceFileNameInNewDir(
        RootedFilePath fileName,
        RootedDirectoryPath newDirPath,
        RootedDirectoryPath commonSourceDirectory,
        CaseSensitivity caseSensitivity)
    {
        if (string.Equals(fileName.AsString(), commonSourceDirectory.AsString(), StringComparison.Ordinal))
        {
            return fileName;
        }

        var (relativePath, ok) = caseSensitivity.RelativeFilePathFromDirectory(
            commonSourceDirectory,
            fileName);
        return ok ? newDirPath.ResolveRelativeFile(relativePath) : fileName;
    }

    private static RootedFilePath GetOwnEmitOutputFilePathForFileName(
        RootedFilePath fileName,
        CompilerOptions options,
        EmitHost host,
        string extension)
    {
        RootedFilePath emitOutputFilePath = options.OutDir.Value.Length != 0
            ? GetSourceFileNameInNewDir(
                fileName,
                options.OutDir,
                host.CommonSourceDirectory,
                host.CaseSensitivity)
            : fileName;
        return emitOutputFilePath.RemoveFileExtension().AppendSuffix(extension);
    }
}
