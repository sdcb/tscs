// Ported from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/tspath/extension.go.
// Copyright (c) Microsoft Corporation.
// Licensed under the Apache License, Version 2.0.
// Modified for TypeScriptCS: C# translation with unchanged extension order and
// exact casing behavior.

namespace TypeScriptCS.TsPath;

public static partial class TsPath
{
    public const string ExtensionTs = ".ts";
    public const string ExtensionTsx = ".tsx";
    public const string ExtensionDts = ".d.ts";
    public const string ExtensionJs = ".js";
    public const string ExtensionJsx = ".jsx";
    public const string ExtensionJson = ".json";
    public const string ExtensionTsBuildInfo = ".tsbuildinfo";
    public const string ExtensionMjs = ".mjs";
    public const string ExtensionMts = ".mts";
    public const string ExtensionDmts = ".d.mts";
    public const string ExtensionCjs = ".cjs";
    public const string ExtensionCts = ".cts";
    public const string ExtensionDcts = ".d.cts";

    public static readonly string[] SupportedDeclarationExtensions =
        [ExtensionDts, ExtensionDcts, ExtensionDmts];

    public static readonly string[] SupportedTSImplementationExtensions =
        [ExtensionTs, ExtensionTsx, ExtensionMts, ExtensionCts];

    internal static readonly string[] SupportedTSExtensionsForExtractExtension =
        [ExtensionDts, ExtensionDcts, ExtensionDmts, ExtensionTs, ExtensionTsx, ExtensionMts, ExtensionCts];

    public static readonly string[][] AllSupportedExtensions =
    [
        [ExtensionTs, ExtensionTsx, ExtensionDts, ExtensionJs, ExtensionJsx],
        [ExtensionCts, ExtensionDcts, ExtensionCjs],
        [ExtensionMts, ExtensionDmts, ExtensionMjs],
    ];

    public static readonly string[][] SupportedTSExtensions =
    [
        [ExtensionTs, ExtensionTsx, ExtensionDts],
        [ExtensionCts, ExtensionDcts],
        [ExtensionMts, ExtensionDmts],
    ];

    public static readonly string[] SupportedTSExtensionsFlat =
        [ExtensionTs, ExtensionTsx, ExtensionDts, ExtensionCts, ExtensionDcts, ExtensionMts, ExtensionDmts];

    public static readonly string[][] SupportedJSExtensions =
    [
        [ExtensionJs, ExtensionJsx],
        [ExtensionMjs],
        [ExtensionCjs],
    ];

    public static readonly string[] SupportedJSExtensionsFlat =
        [ExtensionJs, ExtensionJsx, ExtensionMjs, ExtensionCjs];

    public static readonly string[][] AllSupportedExtensionsWithJson =
        [.. AllSupportedExtensions, [ExtensionJson]];

    public static readonly string[][] SupportedTSExtensionsWithJson =
        [.. SupportedTSExtensions, [ExtensionJson]];

    public static readonly string[] SupportedTSExtensionsWithJsonFlat =
        [.. SupportedTSExtensionsFlat, ExtensionJson];

    public static readonly string[] ExtensionsNotSupportingExtensionlessResolution =
        [ExtensionMts, ExtensionDmts, ExtensionMjs, ExtensionCts, ExtensionDcts, ExtensionCjs];

    internal static readonly string[] ExtensionsToRemove =
    [
        ExtensionDts, ExtensionDmts, ExtensionDcts, ExtensionMjs, ExtensionMts,
        ExtensionCjs, ExtensionCts, ExtensionTs, ExtensionJs, ExtensionTsx,
        ExtensionJsx, ExtensionJson,
    ];

    public static bool ExtensionIsTs(string ext)
        => ext is ExtensionTs or ExtensionTsx or ExtensionDts or ExtensionMts or ExtensionDmts or ExtensionCts or ExtensionDcts ||
            (ext.Length >= 7 && ext.StartsWith(".d.", StringComparison.Ordinal) && ext.EndsWith(".ts", StringComparison.Ordinal));

    public static string RemoveFileExtension(string path)
    {
        foreach (var extension in ExtensionsToRemove)
        {
            if (path.EndsWith(extension, StringComparison.Ordinal))
            {
                return path[..^extension.Length];
            }
        }

        return path;
    }

    public static string RemoveAnyFileExtension(string path)
    {
        var withoutExtension = RemoveFileExtension(path);
        if (!string.Equals(withoutExtension, path, StringComparison.Ordinal))
        {
            return withoutExtension;
        }

        var extension = GetAnyExtensionFromPath(path, null, CaseSensitivity.CaseSensitive);
        return extension.Length != 0 ? RemoveExtension(path, extension) : path;
    }

    public static string TryGetExtensionFromPath(string path)
    {
        foreach (var extension in ExtensionsToRemove)
        {
            if (FileExtensionIs(path, extension))
            {
                return extension;
            }
        }

        return string.Empty;
    }

    public static string RemoveExtension(string path, string extension)
        => path[..^extension.Length];

    public static bool FileExtensionIsOneOf(string path, IReadOnlyList<string> extensions)
    {
        foreach (var extension in extensions)
        {
            if (FileExtensionIs(path, extension))
            {
                return true;
            }
        }

        return false;
    }

    public static string TryExtractTSExtension(string fileName)
    {
        foreach (var extension in SupportedTSExtensionsForExtractExtension)
        {
            if (FileExtensionIs(fileName, extension))
            {
                return extension;
            }
        }

        return string.Empty;
    }

    public static bool HasTSFileExtension(string path)
        => FileExtensionIsOneOf(path, SupportedTSExtensionsFlat);

    public static bool HasImplementationTSFileExtension(string path)
        => FileExtensionIsOneOf(path, SupportedTSImplementationExtensions) && !IsDeclarationFileName(path);

    public static bool HasJSFileExtension(string path)
        => FileExtensionIsOneOf(path, SupportedJSExtensionsFlat);

    public static bool HasJSONFileExtension(string path)
        => FileExtensionIs(path, ExtensionJson);

    public static bool IsDeclarationFileName(string fileName)
        => GetDeclarationFileExtension(fileName).Length != 0;

    public static bool ExtensionIsOneOf(string ext, IReadOnlyList<string> extensions)
    {
        foreach (var extension in extensions)
        {
            if (string.Equals(ext, extension, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    public static string GetDeclarationFileExtension(string fileName)
        => GetDeclarationFileExtensionFromNormalized(NormalizeSlashes(fileName));

    internal static string GetDeclarationFileExtensionFromNormalized(string fileName)
    {
        var baseFileName = GetBaseFileNameFromNormalized(fileName);
        foreach (var extension in SupportedDeclarationExtensions)
        {
            if (baseFileName.EndsWith(extension, StringComparison.Ordinal))
            {
                return extension;
            }
        }

        if (baseFileName.EndsWith(ExtensionTs, StringComparison.Ordinal))
        {
            var index = baseFileName.IndexOf(".d.", StringComparison.Ordinal);
            if (index >= 0)
            {
                return baseFileName[index..];
            }
        }

        return string.Empty;
    }

    public static string GetDeclarationEmitExtensionForPath(string path)
    {
        if (FileExtensionIsOneOf(path, [ExtensionMjs, ExtensionMts]))
        {
            return ExtensionDmts;
        }

        if (FileExtensionIsOneOf(path, [ExtensionCjs, ExtensionCts]))
        {
            return ExtensionDcts;
        }

        if (FileExtensionIsOneOf(path, [ExtensionTs, ExtensionTsx, ExtensionJs, ExtensionJsx]))
        {
            return ExtensionDts;
        }

        var extension = GetAnyExtensionFromPath(path, null, CaseSensitivity.CaseSensitive);
        return extension.Length != 0 ? ".d" + extension + ".ts" : ExtensionDts;
    }

    /// <summary>Changes an extension only when it is one of the provided extensions.</summary>
    public static string ChangeAnyExtension(
        string path,
        string extension,
        IReadOnlyList<string> extensions,
        CaseSensitivity caseSensitivity)
    {
        var pathExtension = GetAnyExtensionFromPath(path, extensions, caseSensitivity);
        if (pathExtension.Length == 0)
        {
            return path;
        }

        var result = path[..^pathExtension.Length];
        if (extension.Length == 0)
        {
            return result;
        }

        return extension.StartsWith('.') ? result + extension : result + "." + extension;
    }

    public static string ChangeExtension(string path, string newExtension)
        => ChangeAnyExtension(path, newExtension, ExtensionsToRemove, CaseSensitivity.CaseSensitive);

    /// <summary>
    /// Replaces a whole declaration extension starting at .d, preserving the
    /// same behavior as changeFullExtension in the Go implementation.
    /// </summary>
    public static string ChangeFullExtension(string path, string newExtension)
    {
        var declarationExtension = GetDeclarationFileExtension(path);
        if (declarationExtension.Length != 0)
        {
            var prefix = path[..^declarationExtension.Length];
            if (newExtension.Length == 0)
            {
                return prefix;
            }

            return prefix + (newExtension.StartsWith('.') ? newExtension : "." + newExtension);
        }

        return ChangeExtension(path, newExtension);
    }

    public static string[] GetPossibleOriginalInputExtensionForExtension(string path)
    {
        if (FileExtensionIsOneOf(path, [ExtensionDmts, ExtensionMjs, ExtensionMts]))
        {
            return [ExtensionMts, ExtensionMjs];
        }

        if (FileExtensionIsOneOf(path, [ExtensionDcts, ExtensionCjs, ExtensionCts]))
        {
            return [ExtensionCts, ExtensionCjs];
        }

        var extension = GetDeclarationFileExtension(path);
        if (extension.Length != 0 && !string.Equals(extension, ExtensionDts, StringComparison.Ordinal))
        {
            var inner = extension[3..^3];
            return ["." + inner];
        }

        return [ExtensionTsx, ExtensionTs, ExtensionJsx, ExtensionJs];
    }
}
