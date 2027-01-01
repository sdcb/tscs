// Ported from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/tspath/rooted_path.go.
// Copyright (c) Microsoft Corporation.
// Licensed under the Apache License, Version 2.0.
// Modified for TypeScriptCS: C# instance methods and allocation-light lexical
// resolution paths with identical normalization results.

namespace TypeScriptCS.TsPath;

public readonly partial struct RootedDirectoryPath
{
    public RootedPath AsPath() => new(Value);

    public string BaseName() => AsPath().BaseName();

    public string[] Components() => TsPath.GetPathComponents(Value);

    public bool ContainsLowercaseDirectorySequence(string sequence) => Value.Contains(sequence, StringComparison.Ordinal);

    public RootedFilePath ResolveFile(string path)
    {
        if (Value.Length == 0)
        {
            throw new InvalidOperationException("Cannot resolve from an empty directory name.");
        }

        if (path.Length == 0)
        {
            return new RootedFilePath(Value);
        }

        if (TsPath.GetEncodedRootLength(path) == 0 && TsPath.HasURLRoot(Value) && path.IndexOfAny(['?', '#']) >= 0)
        {
            throw new InvalidOperationException("Relative URL path must not contain a query or fragment.");
        }

        if (TsPath.CanAppendPathWithoutNormalization(path))
        {
            return TsPath.RootedFilePathFromResolved(TsPath.AppendPathToDirectory(this, path));
        }

        if (TsPath.IsNormalizedSlashesRelativePath(path))
        {
            if (TsPath.AppendPathWithLeadingDotSegments(this, path, out var resolved))
            {
                return TsPath.RootedFilePathFromResolved(resolved);
            }

            return TsPath.RootedFilePathFromResolved(
                TsPath.GetNormalizedAbsolutePathFromNormalizedSlashes(TsPath.AppendPathToDirectory(this, path)));
        }

        return TsPath.ToRootedFilePath(path, this);
    }

    public RootedFilePath ResolveRelativeFile(RelativePath path)
    {
        if (Value.Length == 0)
        {
            throw new InvalidOperationException("Cannot resolve from an empty directory name.");
        }

        if (path.Value.Length == 0)
        {
            return new RootedFilePath(Value);
        }

        if (TsPath.HasURLRoot(Value) && path.Value.IndexOfAny(['?', '#']) >= 0)
        {
            throw new InvalidOperationException("Relative URL path must not contain a query or fragment.");
        }

        if (path.RequiresResolution())
        {
            return TsPath.ToRootedFilePath(path.Value, this);
        }

        return TsPath.RootedFilePathFromResolved(TsPath.AppendPathToDirectory(this, path.Value));
    }

    public RootedFilePath ResolveFileFromNormalizedRelative(string path)
    {
        if (Value.Length == 0)
        {
            throw new InvalidOperationException("Cannot resolve from an empty directory path.");
        }

        if (path.Length == 0)
        {
            throw new InvalidOperationException("Path must not be empty.");
        }

        if (TsPath.GetEncodedRootLength(path) == 0 && TsPath.HasURLRoot(Value) && path.IndexOfAny(['?', '#']) >= 0)
        {
            throw new InvalidOperationException("Relative URL path must not contain a query or fragment.");
        }

        if (TsPath.IsAnyDirectorySeparator(path[0]) ||
            !string.Equals(TsPath.NormalizeSlashes(path), path, StringComparison.Ordinal) ||
            TsPath.HasRelativePathSegment(path) ||
            TsPath.HasTrailingDirectorySeparator(path))
        {
            throw new InvalidOperationException("Path must be relative and normalized: " + path);
        }

        return TsPath.RootedFilePathFromResolved(TsPath.AppendPathToDirectory(this, path));
    }

    public RootedDirectoryPath ResolveRelativeDirectory(RelativePath path)
        => new(ResolveRelativeFile(path).Value);

    public RootedDirectoryPath ResolveDirectory(string path)
    {
        if (Value.Length == 0)
        {
            throw new InvalidOperationException("Cannot resolve from an empty directory name.");
        }

        if (path.Length == 0)
        {
            return this;
        }

        if (TsPath.GetEncodedRootLength(path) == 0 && TsPath.HasURLRoot(Value) && path.IndexOfAny(['?', '#']) >= 0)
        {
            throw new InvalidOperationException("Relative URL path must not contain a query or fragment.");
        }

        if (TsPath.CanAppendPathWithoutNormalization(path))
        {
            return new RootedDirectoryPath(TsPath.RootedFilePathFromResolved(TsPath.AppendPathToDirectory(this, path)).Value);
        }

        if (TsPath.IsNormalizedSlashesRelativePath(path))
        {
            if (TsPath.AppendPathWithLeadingDotSegments(this, path, out var resolved))
            {
                return new RootedDirectoryPath(TsPath.RootedFilePathFromResolved(resolved).Value);
            }

            return new RootedDirectoryPath(TsPath.RootedFilePathFromResolved(
                TsPath.GetNormalizedAbsolutePathFromNormalizedSlashes(TsPath.AppendPathToDirectory(this, path))).Value);
        }

        return TsPath.ToRootedDirectoryPath(path, this);
    }

    public (RootedDirectoryPath Path, bool Ok) TryResolveDirectory(string path)
    {
        if (TsPath.HasRootedURLSuffix(path) ||
            (TsPath.GetEncodedRootLength(path) == 0 && TsPath.HasURLRoot(Value) && path.IndexOfAny(['?', '#']) >= 0))
        {
            return (default, false);
        }

        return (ResolveDirectory(path), true);
    }

    public (T Result, bool Ok) ForEachAncestorDirectory<T>(Func<RootedDirectoryPath, (T Result, bool Stop)> callback)
    {
        var directory = this;
        while (true)
        {
            var (result, stop) = callback(directory);
            if (stop)
            {
                return (result, true);
            }

            var parent = new RootedDirectoryPath(TsPath.GetDirectoryPathFromNormalized(directory.Value));
            if (parent == directory)
            {
                return (default!, false);
            }

            directory = parent;
        }
    }
}

public static partial class TsPath
{
    public static T ForEachAncestorDirectoryPathStoppingAtGlobalCache<T>(
        RootedDirectoryPath globalCache,
        RootedDirectoryPath directory,
        Func<RootedDirectoryPath, (T Result, bool Stop)> callback)
    {
        var (result, _) = directory.ForEachAncestorDirectory(ancestor =>
        {
            var (innerResult, stop) = callback(ancestor);
            return (innerResult, stop || ancestor == globalCache);
        });
        return result;
    }

    internal static bool CanAppendPathWithoutNormalization(string path)
        => IsNormalizedSlashesRelativePath(path) &&
            !HasRelativePathSegment(path) &&
            !HasTrailingDirectorySeparator(path);

    internal static bool IsNormalizedSlashesRelativePath(string path)
        => path.Length != 0 &&
            GetEncodedRootLength(path) == 0 &&
            path.IndexOf('\\') < 0;

    internal static bool AppendPathWithLeadingDotSegments(
        RootedDirectoryPath directory,
        string path,
        out string resolved)
    {
        var currentDirectory = directory.Value;
        var rest = path;
        while (true)
        {
            if (rest.StartsWith("./", StringComparison.Ordinal))
            {
                rest = rest[2..];
            }
            else if (rest.StartsWith("../", StringComparison.Ordinal))
            {
                var parent = GetDirectoryPathFromNormalized(currentDirectory);
                if (string.Equals(parent, currentDirectory, StringComparison.Ordinal))
                {
                    resolved = string.Empty;
                    return false;
                }

                currentDirectory = parent;
                rest = rest[3..];
            }
            else
            {
                break;
            }
        }

        if (rest.Length == path.Length || !CanAppendPathWithoutNormalization(rest))
        {
            resolved = string.Empty;
            return false;
        }

        resolved = AppendPathToDirectory(new RootedDirectoryPath(currentDirectory), rest);
        return true;
    }

    internal static string AppendPathToDirectory(RootedDirectoryPath directory, string path)
        => HasTrailingDirectorySeparator(directory.Value)
            ? directory.Value + path
            : directory.Value + "/" + path;

    internal static int LastDirectorySeparator(string path)
    {
        for (var i = path.Length - 1; i >= 0; i--)
        {
            if (path[i] == DirectorySeparator)
            {
                return PathText.ByteLength(path[..i]);
            }
        }

        return -1;
    }

    public static (RootedDirectoryPath[]? Parents, HashSet<RootedDirectoryPath>? Ignored) GetCommonParentDirectories(
        IReadOnlyList<RootedDirectoryPath>? directories,
        int minComponents,
        Func<RootedDirectoryPath, string[]> getComponents,
        CaseSensitivity caseSensitivity)
    {
        if (minComponents < 1)
        {
            throw new InvalidOperationException("minComponents must be at least 1.");
        }

        if (directories is null || directories.Count == 0)
        {
            return (null, null);
        }

        if (directories.Count == 1)
        {
            if (ReducePathComponents(getComponents(directories[0])).Length < minComponents)
            {
                return (null, new HashSet<RootedDirectoryPath> { directories[0] });
            }

            return (directories.ToArray(), null);
        }

        var ignored = new HashSet<RootedDirectoryPath>();
        var pathComponents = new List<string[]>();
        foreach (var directory in directories)
        {
            var components = ReducePathComponents(getComponents(directory));
            if (components.Length < minComponents)
            {
                ignored.Add(directory);
            }
            else
            {
                pathComponents.Add(components);
            }
        }

        var results = GetCommonParentsWorker(pathComponents, minComponents, caseSensitivity);
        var parents = new RootedDirectoryPath[results.Count];
        for (var i = 0; i < results.Count; i++)
        {
            parents[i] = RootedDirectoryPathFromAbsolute(GetPathFromPathComponents(results[i]));
        }

        return (parents, ignored);
    }
}
