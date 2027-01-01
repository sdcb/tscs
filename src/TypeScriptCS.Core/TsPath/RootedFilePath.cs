// Ported from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/tspath/rooted_path.go.
// Copyright (c) Microsoft Corporation.
// Licensed under the Apache License, Version 2.0.
// Modified for TypeScriptCS: C# instance methods and UTF-8 byte boundaries.

using System.Text;

namespace TypeScriptCS.TsPath;

public readonly partial struct RootedPath
{
    public RootedDirectoryPath Directory()
    {
        var path = Value;
        var rootLength = TsPath.GetRootLength(path);
        var byteLength = PathText.ByteLength(path);
        if (rootLength == byteLength)
        {
            return new RootedDirectoryPath(path);
        }

        path = TsPath.RemoveTrailingDirectorySeparator(path);
        var lastSeparator = PathText.ByteLastIndexOfByte(path, (byte)'/');
        return new RootedDirectoryPath(PathText.SliceUtf8(path, 0, Math.Max(rootLength, lastSeparator)));
    }

    public string BaseName() => TsPath.GetBaseFileNameFromNormalized(Value);

    public bool IsDynamic() => TsPath.IsDynamicFileName(Value);

    public (RelativePath Relative, bool Ok) RelativeTo(RootedDirectoryPath directory)
    {
        var (relative, ok) = CaseSensitivity.CaseSensitive.TrimContainedPath(directory.Value, Value);
        return ok ? (new RelativePath(relative), true) : (default, false);
    }
}

public readonly partial struct RootedFilePath
{
    public RootedPath AsPath() => new(Value);

    public ModuleSpecifier AsModuleSpecifier() => new(Value);

    public RootedDirectoryPath Directory() => new RootedPath(Value).Directory();

    public string WithoutRoot()
    {
        var bytes = PathText.ToUtf8(Value);
        return PathText.FromUtf8(bytes.AsSpan(TsPath.GetRootLength(Value)));
    }

    public (RootedDirectoryPath Root, string RelativePath) RootAndRelativePath()
    {
        var bytes = PathText.ToUtf8(Value);
        var rootLength = TsPath.GetRootLength(Value);
        return (
            new RootedDirectoryPath(PathText.FromUtf8(bytes.AsSpan(0, rootLength))),
            PathText.FromUtf8(bytes.AsSpan(rootLength)));
    }

    /// <summary>
    /// Returns the prefix before a directory boundary. The index is a UTF-8 byte
    /// offset, matching Go string indexing and source byte positions.
    /// </summary>
    public RootedDirectoryPath DirectoryBefore(int index)
    {
        var bytes = PathText.ToUtf8(Value);
        var rootLength = TsPath.GetRootLength(Value);
        if (index < rootLength || index > bytes.Length || (index < bytes.Length && !TsPath.IsAnyDirectorySeparator(bytes[index])))
        {
            throw new InvalidOperationException("Directory boundary must be at a path separator.");
        }

        return new RootedDirectoryPath(PathText.FromUtf8(bytes.AsSpan(0, index)));
    }

    /// <summary>
    /// Returns the suffix after a separator at the UTF-8 byte index. The index
    /// addresses the separator byte itself.
    /// </summary>
    public string SuffixAfterSeparator(int index)
    {
        var bytes = PathText.ToUtf8(Value);
        if (index < 0 || index >= bytes.Length || !TsPath.IsAnyDirectorySeparator(bytes[index]))
        {
            throw new InvalidOperationException("Suffix boundary must be at a path separator.");
        }

        return PathText.FromUtf8(bytes.AsSpan(index + 1));
    }

    public RootedFilePath AppendSuffix(string suffix)
    {
        TsPath.ValidateFileNameSuffix(Value, suffix);
        var result = new RootedFilePath(Value + suffix);
        if (result.Value.Length != 0)
        {
            TsPath.RootedPathFromNormalized(result.Value);
        }

        return result;
    }

    public FileNameStem AsStem() => new(Value);

    public FileNameStem RemoveFileExtension() => new(TsPath.RemoveFileExtension(Value));

    public FileNameStem RemoveExtension(string extension)
    {
        TsPath.ValidateFileExtension(extension);
        if (!Value.EndsWith(extension, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("File name does not have extension: " + extension);
        }

        return new FileNameStem(TsPath.RemoveExtension(Value, extension));
    }

    public RootedFilePath ChangeExtension(string extension)
    {
        TsPath.ValidateFileExtension(extension);
        return TsPath.RootedFilePathFromExtensionMutation(TsPath.ChangeExtension(Value, extension));
    }

    public RootedFilePath ChangeFullExtension(string extension)
    {
        TsPath.ValidateFileExtension(extension);
        return TsPath.RootedFilePathFromExtensionMutation(TsPath.ChangeFullExtension(Value, extension));
    }

    public RootedFilePath ChangeAnyExtension(
        string extension,
        IReadOnlyList<string> extensions,
        CaseSensitivity caseSensitivity)
    {
        TsPath.ValidateFileExtension(extension);
        foreach (var candidate in extensions)
        {
            TsPath.ValidateFileExtension(candidate);
        }

        return TsPath.RootedFilePathFromExtensionMutation(
            TsPath.ChangeAnyExtension(Value, extension, extensions, caseSensitivity));
    }

    public string BaseName() => new RootedPath(Value).BaseName();

    public bool ExtensionIs(string extension) => TsPath.FileExtensionIs(Value, extension);

    public bool ExtensionIsOneOf(IReadOnlyList<string> extensions) => TsPath.FileExtensionIsOneOf(Value, extensions);

    public string Extension() => TsPath.TryGetExtensionFromPath(Value);

    public string AnyExtension(IReadOnlyList<string>? extensions, CaseSensitivity caseSensitivity)
        => extensions is { Count: > 0 }
            ? TsPath.GetAnyExtensionFromPath(Value, extensions, caseSensitivity)
            : TsPath.GetAnyExtensionFromNormalizedPath(Value);

    public string LongestExtension(IReadOnlyList<string>? extensions, CaseSensitivity caseSensitivity)
        => TsPath.GetLongestExtensionFromPath(Value, extensions, caseSensitivity);

    public bool HasExtension() => TsPath.GetBaseFileNameFromNormalized(Value).Contains('.');

    public bool HasImplementationTSFileExtension() => TsPath.HasImplementationTSFileExtension(Value);

    public bool HasTSFileExtension() => TsPath.HasTSFileExtension(Value);

    public string TryExtractTSExtension() => TsPath.TryExtractTSExtension(Value);

    public bool HasJSONFileExtension() => TsPath.HasJSONFileExtension(Value);

    public string DeclarationFileExtension() => TsPath.GetDeclarationFileExtensionFromNormalized(Value);

    public string DeclarationEmitExtension() => TsPath.GetDeclarationEmitExtensionForPath(Value);

    public string[] PossibleOriginalInputExtensions() => TsPath.GetPossibleOriginalInputExtensionForExtension(Value);

    public bool HasJSFileExtension() => TsPath.HasJSFileExtension(Value);

    public bool IsDynamic() => new RootedPath(Value).IsDynamic();

    public bool IsDeclarationFile() => TsPath.GetDeclarationFileExtensionFromNormalized(Value).Length != 0;

    public string[] Components() => TsPath.GetPathComponents(Value);

    /// <summary>Returns the root prefix length in UTF-8 bytes.</summary>
    public int RootLength() => TsPath.GetRootLength(Value);

    public (RelativePath Relative, bool Ok) RelativeTo(RootedDirectoryPath directory)
        => new RootedPath(Value).RelativeTo(directory);

    public (RootedDirectoryPath Before, RootedDirectoryPath Through, bool Ok) SplitAtComponent(string component)
    {
        if (component.Length == 0 || component.IndexOfAny(['/', '\\']) >= 0 || component is "." or "..")
        {
            throw new InvalidOperationException("Invalid path component.");
        }

        var needle = PathText.ToUtf8("/" + component);
        var path = PathText.ToUtf8(Value);
        var rootLength = RootLength();
        if (rootLength == 0)
        {
            return (default, default, false);
        }

        for (var offset = rootLength - 1;;)
        {
            var index = PathText.IndexOfBytes(path, needle, offset);
            if (index == -1)
            {
                return (default, default, false);
            }

            var end = index + needle.Length;
            if (end == path.Length || path[end] == TsPath.DirectorySeparator)
            {
                var beforeEnd = Math.Max(index, rootLength);
                return (
                    new RootedDirectoryPath(PathText.FromUtf8(path.AsSpan(0, beforeEnd))),
                    new RootedDirectoryPath(PathText.FromUtf8(path.AsSpan(0, end))),
                    true);
            }

            offset = end;
        }
    }

    public bool ContainsLowercaseDirectorySequence(string sequence) => Value.Contains(sequence, StringComparison.Ordinal);

    public (RootedDirectoryPath Before, RootedDirectoryPath Through, bool Ok) SplitAtLastComponent(string component)
    {
        if (component.Length == 0 || component.IndexOfAny(['/', '\\']) >= 0 || component is "." or "..")
        {
            throw new InvalidOperationException("Invalid path component.");
        }

        var needle = PathText.ToUtf8("/" + component);
        var path = PathText.ToUtf8(Value);
        for (var end = path.Length; end > 0;)
        {
            var index = PathText.LastIndexOfBytes(path, needle, end);
            if (index == -1)
            {
                return (default, default, false);
            }

            var componentEnd = index + needle.Length;
            if (index >= RootLength() - 1 && (componentEnd == path.Length || path[componentEnd] == TsPath.DirectorySeparator))
            {
                var beforeEnd = Math.Max(index, RootLength());
                return (
                    new RootedDirectoryPath(PathText.FromUtf8(path.AsSpan(0, beforeEnd))),
                    new RootedDirectoryPath(PathText.FromUtf8(path.AsSpan(0, componentEnd))),
                    true);
            }

            end = index;
        }

        return (default, default, false);
    }

    public int DirectorySeparatorCount() => Value.Count(static ch => ch == '/');
}

public readonly partial struct FileNameStem
{
    public RootedFilePath AppendSuffix(string suffix)
    {
        TsPath.ValidateFileNameSuffix(Value, suffix);
        var result = Value + suffix;
        return result.Length == 0
            ? new RootedFilePath(string.Empty)
            : TsPath.RootedFilePathFromNormalized(result);
    }
}

public static partial class TsPath
{
    internal static void ValidateFileNameSuffix(string prefix, string suffix)
    {
        if (prefix.Length == 0 && suffix.Length != 0)
        {
            throw new InvalidOperationException("Cannot append a suffix to an empty file name.");
        }

        if (suffix.IndexOfAny(['/', '\\']) >= 0)
        {
            throw new InvalidOperationException("File name suffix must not contain a directory separator.");
        }
    }

    internal static void ValidateFileExtension(string extension)
    {
        if (extension.IndexOfAny(['/', '\\']) >= 0)
        {
            throw new InvalidOperationException("File extension must not contain a directory separator.");
        }
    }

    internal static RootedFilePath RootedFilePathFromExtensionMutation(string path)
    {
        var baseName = GetBaseFileNameFromNormalized(path);
        if (baseName is "." or ".." ||
            (HasTrailingDirectorySeparator(path) && PathText.ByteLength(path) > GetRootLength(path)))
        {
            throw new InvalidOperationException("File extension change must preserve path normalization.");
        }

        return RootedFilePathFromResolved(path);
    }

    internal static RootedFilePath RootedFilePathFromResolved(string path)
    {
        if (HasRootedURLSuffix(path))
        {
            throw new InvalidOperationException("Path must not contain a URL query or fragment.");
        }

        return new RootedFilePath(path);
    }
}
