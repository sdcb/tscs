// Ported from microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/module/resolver.go.
// Copyright (c) Microsoft Corporation.
// Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: C# candidate value preserving UTF-8 boundary
// checks, dynamic-path encoding, directory intent, and lexical lookup order.

using System.Text;
using TypeScriptCS.TsPath;
using TsPathApi = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.Module;

/// <summary>
/// A rooted, normalized lookup location. Path omits any trailing separator;
/// DirectoryOnly preserves directory intent so file lookup is skipped.
/// </summary>
internal struct ResolutionCandidate
{
    internal RootedPath Path { get; set; }
    internal RootedDirectoryPath DirectoryPath { get; set; }
    internal bool DirectoryOnly { get; set; }

    /// <summary>Returns the path text with a trailing separator when directory intent is set.</summary>
    internal string AsString()
        => DirectoryOnly ? TsPathApi.EnsureTrailingDirectorySeparator(Path.AsString()) : Path.AsString();

    public override string ToString() => AsString();

    /// <summary>Returns the resolved directory variant of this candidate.</summary>
    internal RootedDirectoryPath AsDirectoryPath()
        => DirectoryPath.Value.Length != 0 ? DirectoryPath : TsPathApi.RootedDirectoryPathFromPath(Path);

    /// <summary>Returns the candidate's containing directory.</summary>
    internal RootedDirectoryPath Directory() => Path.Directory();

    /// <summary>Returns whether lookup is restricted to directory semantics.</summary>
    internal bool HasTrailingDirectorySeparator() => DirectoryOnly;

    /// <summary>Removes a recognized TypeScript or JavaScript file extension.</summary>
    internal FileNameStem RemoveFileExtension()
        => TsPathApi.RootedFilePathFromPath(Path).RemoveFileExtension();

    /// <summary>Removes the specified extension from the candidate file name.</summary>
    internal FileNameStem RemoveExtension(string extension)
        => TsPathApi.RootedFilePathFromPath(Path).RemoveExtension(extension);

    /// <summary>Resolves a path relative to this candidate's path interpreted as a directory.</summary>
    internal ResolutionCandidate Resolve(string path)
        => ResolutionUtilities.ResolutionCandidateFromDirectoryPath(TsPathApi.RootedDirectoryPathFromPath(Path), path);

    /// <summary>Returns whether this candidate lies strictly within the directory or is a directory-intent self match.</summary>
    internal bool HasDirectoryPrefix(RootedDirectoryPath directory)
    {
        var (relative, ok) = Path.RelativeTo(directory);
        return ok && (relative.Value.Length != 0 || DirectoryOnly);
    }

    /// <summary>Returns this candidate relative to a containing directory.</summary>
    internal RelativePath RelativeToDirectory(RootedDirectoryPath directory)
    {
        var (relative, ok) = Path.RelativeTo(directory);
        if (!ok)
        {
            throw new InvalidOperationException("resolution candidate must be within prefix");
        }
        return DirectoryOnly ? relative.WithTrailingDirectorySeparator() : relative;
    }

    /// <summary>Splits the recognized extension or the final dot suffix from the candidate.</summary>
    internal (FileNameStem Extensionless, string Extension) SplitExtension(IReadOnlyList<string>? extraExtensions)
    {
        var fileName = TsPathApi.RootedFilePathFromPath(Path);
        var extension = fileName.Extension();
        var extensionless = RemoveFileExtension();
        if (string.Equals(extensionless.AsString(), Path.AsString(), StringComparison.Ordinal))
        {
            extension = fileName.LongestExtension(extraExtensions, CaseSensitivity.CaseSensitive);
            if (extension.Length == 0)
            {
                var path = Path.AsString();
                extension = path[path.LastIndexOf('.')..];
            }
            extensionless = RemoveExtension(extension);
        }
        return (extensionless, extension);
    }
}

/// <summary>Implements candidate construction and pure resolution-path algorithms.</summary>
internal static class ResolutionUtilities
{
    /// <summary>Creates a candidate from an already rooted and normalized path.</summary>
    internal static ResolutionCandidate ResolutionCandidateFromNormalized(string path)
    {
        var directoryOnly = TsPathApi.HasTrailingDirectorySeparator(path);
        if (directoryOnly && PathText.ByteLength(path) > TsPathApi.GetRootLength(path))
        {
            path = TsPathApi.RemoveTrailingDirectorySeparator(path);
        }
        return new ResolutionCandidate
        {
            Path = TsPathApi.RootedPathFromNormalized(path),
            DirectoryOnly = directoryOnly,
        };
    }

    /// <summary>Resolves path components and creates a normalized candidate.</summary>
    internal static ResolutionCandidate ResolveResolutionCandidate(string path, params string[] paths)
        => ResolutionCandidateFromNormalized(TsPathApi.ResolvePath(path, paths));

    /// <summary>Creates a file candidate from a rooted directory path.</summary>
    internal static ResolutionCandidate ResolutionCandidateFromDirectory(RootedDirectoryPath directory)
        => new() { Path = directory.AsPath() };

    /// <summary>Creates a candidate from a rooted file path.</summary>
    internal static ResolutionCandidate ResolutionCandidateFromFileName(RootedFilePath fileName)
        => new() { Path = fileName.AsPath() };

    /// <summary>Resolves path below a directory while preserving encoded dynamic paths.</summary>
    internal static ResolutionCandidate ResolutionCandidateFromDirectoryPath(
        RootedDirectoryPath directory,
        string path)
    {
        var filePath = PathForDynamicResolution(directory, path, directoryOnly: false);
        var directoryPath = PathForDynamicResolution(directory, path, directoryOnly: true);
        return ResolutionCandidateFromEncodedPaths(
            directory,
            filePath,
            directoryPath,
            TsPathApi.HasTrailingDirectorySeparator(path));
    }

    /// <summary>Creates a dynamic logical candidate, treating an empty path as directory intent.</summary>
    internal static ResolutionCandidate ResolutionCandidateFromDynamicLogicalPath(
        RootedDirectoryPath directory,
        string path)
    {
        var empty = path.Length == 0;
        var directoryOnly = empty || TsPathApi.HasTrailingDirectorySeparator(path);
        if (path.Length != 0 && directoryOnly)
        {
            path = TsPathApi.RemoveTrailingDirectorySeparator(path);
        }
        if (empty)
        {
            return new ResolutionCandidate { Path = directory.AsPath(), DirectoryOnly = true };
        }
        return ResolutionCandidateFromEncodedPaths(
            directory,
            TsPathApi.EncodeDynamicRelativeURIPath(path),
            TsPathApi.EncodeDynamicRelativeURIDirectoryPath(path),
            directoryOnly);
    }

    /// <summary>Resolves a normalized relative disk path with the requested directory intent.</summary>
    internal static ResolutionCandidate ResolutionCandidateFromDiskLogicalPath(
        RootedDirectoryPath directory,
        string path,
        bool directoryOnly)
    {
        if (path.Length != 0 && directoryOnly)
        {
            path = TsPathApi.RemoveTrailingDirectorySeparator(path);
        }
        if (path.Length == 0)
        {
            return new ResolutionCandidate { Path = directory.AsPath(), DirectoryOnly = directoryOnly };
        }
        return new ResolutionCandidate
        {
            Path = directory.ResolveFileFromNormalizedRelative(path).AsPath(),
            DirectoryOnly = directoryOnly,
        };
    }

    /// <summary>Builds a candidate from distinct encoded file and directory logical paths.</summary>
    internal static ResolutionCandidate ResolutionCandidateFromEncodedPaths(
        RootedDirectoryPath directory,
        string filePath,
        string directoryPath,
        bool directoryOnly)
    {
        if (string.Equals(filePath, directoryPath, StringComparison.Ordinal))
        {
            return new ResolutionCandidate
            {
                Path = directory.ResolveFile(filePath).AsPath(),
                DirectoryOnly = directoryOnly,
            };
        }
        var resolvedDirectoryPath = directory.ResolveDirectory(directoryPath);
        if (directoryOnly)
        {
            return new ResolutionCandidate
            {
                Path = resolvedDirectoryPath.AsPath(),
                DirectoryOnly = true,
            };
        }
        var candidate = new ResolutionCandidate
        {
            Path = directory.ResolveFile(filePath).AsPath(),
        };
        if (resolvedDirectoryPath.AsPath() != candidate.Path)
        {
            candidate.DirectoryPath = resolvedDirectoryPath;
        }
        return candidate;
    }

    /// <summary>Encodes a relative specifier only when the source directory is a dynamic path.</summary>
    internal static string PathForDynamicResolution(
        RootedDirectoryPath directory,
        string path,
        bool directoryOnly)
    {
        if (TsPathApi.IsEncodedDynamicFileName(directory.AsString()) && !TsPathApi.PathIsAbsolute(path))
        {
            return directoryOnly
                ? TsPathApi.EncodeDynamicDirectorySpecifier(path)
                : TsPathApi.EncodeDynamicModuleSpecifier(path);
        }
        return path;
    }

    /// <summary>Creates a candidate from a relative path and a containing directory.</summary>
    internal static ResolutionCandidate ResolutionCandidateFromRelativePath(
        RootedDirectoryPath directory,
        RelativePath path)
    {
        var directoryOnly = path.Value.Length == 0 || path.HasTrailingDirectorySeparator();
        if (path.Value.Length != 0 && directoryOnly)
        {
            path = path.WithoutTrailingDirectorySeparator();
        }
        if (path.Value.Length == 0)
        {
            return new ResolutionCandidate { Path = directory.AsPath(), DirectoryOnly = true };
        }
        return new ResolutionCandidate
        {
            Path = directory.ResolveRelativeFile(path).AsPath(),
            DirectoryOnly = directoryOnly,
        };
    }

    /// <summary>Normalizes a module name for CommonJS lookup while preserving directory intent.</summary>
    internal static ResolutionCandidate NormalizePathForCJSResolution(
        RootedDirectoryPath containingDirectory,
        string moduleName)
    {
        var trimmedModuleName = moduleName.TrimEnd('/', '\\');
        var lastSeparator = trimmedModuleName.LastIndexOfAny(['/', '\\']);
        var lastPart = trimmedModuleName[(lastSeparator + 1)..];
        var candidate = ResolutionCandidateFromDirectoryPath(containingDirectory, moduleName);
        candidate.DirectoryOnly =
            trimmedModuleName.Length != moduleName.Length ||
            lastPart == "." ||
            lastPart == ".." ||
            TsPathApi.HasTrailingDirectorySeparator(candidate.Path.AsString());
        return candidate;
    }

    /// <summary>Returns whether name matches a target containing a non-trailing wildcard.</summary>
    internal static bool MatchesPatternWithTrailer(string target, string name)
    {
        if (target.EndsWith("*", StringComparison.Ordinal))
        {
            return false;
        }
        var starIndex = target.IndexOf('*');
        if (starIndex < 0)
        {
            return false;
        }
        var before = target[..starIndex];
        var after = target[(starIndex + 1)..];
        return name.StartsWith(before, StringComparison.Ordinal) &&
            name.EndsWith(after, StringComparison.Ordinal);
    }

    /// <summary>Returns true when extension is one of the supported extensions bits.</summary>
    internal static bool ExtensionIsOk(Extensions extensions, string extension)
    {
        return ((extensions & Extensions.JavaScript) != 0 &&
                (extension == TsPathApi.ExtensionJs ||
                 extension == TsPathApi.ExtensionJsx ||
                 extension == TsPathApi.ExtensionMjs ||
                 extension == TsPathApi.ExtensionCjs)) ||
            ((extensions & Extensions.TypeScript) != 0 &&
                (extension == TsPathApi.ExtensionTs ||
                 extension == TsPathApi.ExtensionTsx ||
                 extension == TsPathApi.ExtensionMts ||
                 extension == TsPathApi.ExtensionCts)) ||
            ((extensions & Extensions.Declaration) != 0 &&
                (extension == TsPathApi.ExtensionDts ||
                 extension == TsPathApi.ExtensionDmts ||
                 extension == TsPathApi.ExtensionDcts)) ||
            ((extensions & Extensions.Json) != 0 && extension == TsPathApi.ExtensionJson);
    }

    /// <summary>Returns the UTF-8 byte offset after scanning to the next slash, or the upstream fallback.</summary>
    internal static int MoveToNextDirectorySeparatorIfAvailable(
        string path,
        int prevSeparatorIndex,
        bool isFolder)
    {
        var bytes = Encoding.UTF8.GetBytes(path);
        var offset = prevSeparatorIndex + 1;
        var nextSeparatorIndex = -1;
        if (offset <= bytes.Length)
        {
            for (var index = offset; index < bytes.Length; index++)
            {
                if (bytes[index] == (byte)'/')
                {
                    nextSeparatorIndex = index;
                    break;
                }
            }
        }
        if (nextSeparatorIndex == -1)
        {
            return isFolder ? bytes.Length : prevSeparatorIndex;
        }
        return nextSeparatorIndex;
    }
}
