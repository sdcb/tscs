// Ported from microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/fswatch/watcher.go and
// internal/execute/watchmanager/watchbackend.go.
// Copyright (c) Microsoft Corporation.
// Licensed under the Apache License, Version 2.0.
// Modified for TypeScriptCS: portable path boundary, ignore, and watch-depth
// predicates using the shared TypeScriptCS.TsPath rooted path contracts.
// Apache-2.0 modifications apply to this TypeScriptCS port.

using TypeScriptCS.TsPath;
using TsPathUtil = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.Watch;

/// <summary>Portable watch-path predicates shared with the platform backends.</summary>
internal static class WatchPath
{
    internal static bool IsOsPathSeparator(char value)
        => value == '/' || (OperatingSystem.IsWindows() && value == '\\');

    internal static char OsPathSeparator => OperatingSystem.IsWindows() ? '\\' : '/';

    /// <summary>Returns true when <paramref name="path"/> is a directory or descendant of it.</summary>
    internal static bool IsInDirectoryOrSelf(string dir, string path)
    {
        if (dir.Length == 0)
        {
            return false;
        }

        if (string.Equals(path, dir, StringComparison.Ordinal))
        {
            return true;
        }

        if (!path.StartsWith(dir, StringComparison.Ordinal))
        {
            return false;
        }

        if (path.Length == dir.Length)
        {
            return false;
        }

        if (IsOsPathSeparator(dir[^1]))
        {
            return true;
        }

        return IsOsPathSeparator(path[dir.Length]);
    }

    /// <summary>Returns true when <paramref name="path"/> is an immediate child of <paramref name="dir"/>.</summary>
    internal static bool IsDirectChild(string dir, string path)
    {
        if (!path.StartsWith(dir, StringComparison.Ordinal))
        {
            return false;
        }

        if (path.Length == dir.Length)
        {
            return false;
        }

        var first = path[dir.Length];
        if (first != '/' && first != OsPathSeparator)
        {
            return false;
        }

        var rest = path[(dir.Length + 1)..];
        return rest.Length > 0 &&
            !rest.Contains('/') &&
            !rest.Contains(OsPathSeparator);
    }

    /// <summary>
    /// Replaces a matching directory prefix while preserving child spelling.
    /// Prefix matches must end at a path separator.
    /// </summary>
    internal static string RebasePath(string path, string from, string to)
    {
        if (string.Equals(from, to, StringComparison.Ordinal))
        {
            return path;
        }

        if (string.Equals(path, from, StringComparison.Ordinal))
        {
            return to;
        }

        if (!path.StartsWith(from, StringComparison.Ordinal))
        {
            return path;
        }

        var suffix = path[from.Length..];
        if (from.Length > 0 && IsOsPathSeparator(from[^1]))
        {
            return JoinPathSuffix(to, suffix);
        }

        if (suffix.Length == 0 || !IsOsPathSeparator(suffix[0]))
        {
            return path;
        }

        return JoinPathSuffix(to, suffix);
    }

    internal static string JoinPathSuffix(string root, string suffix)
    {
        if (suffix.Length == 0)
        {
            return root;
        }

        if (IsOsPathSeparator(suffix[0]))
        {
            if (root.Length > 0 && IsOsPathSeparator(root[^1]))
            {
                return root + suffix[1..];
            }

            return root + suffix;
        }

        if (root.Length > 0 && IsOsPathSeparator(root[^1]))
        {
            return root + suffix;
        }

        return root + OsPathSeparator + suffix;
    }

    /// <summary>Filters repository metadata and editor temporary paths before delivery.</summary>
    internal static bool ShouldIgnoreWatchPath(RootedPath path)
    {
        var text = path.AsString();
        return text.EndsWith("/.git", StringComparison.Ordinal) ||
            text.Contains("/.git/", StringComparison.Ordinal) ||
            text.Contains("/node_modules/.", StringComparison.Ordinal) ||
            text.Contains("/.#", StringComparison.Ordinal);
    }

    /// <summary>Returns whether an ancestor fallback is specific enough to watch.</summary>
    internal static bool CanWatchDirectory(RootedDirectoryPath dir)
    {
        var components = dir.Components();
        var length = components.Length;
        if (length <= 2)
        {
            return false;
        }

        var rootLength = PerceivedOsRootLengthForWatching(components);
        return length > rootLength + 1;
    }

    /// <summary>Computes the ancestor-fallback root depth used by the watch manager.</summary>
    internal static int PerceivedOsRootLengthForWatching(IReadOnlyList<string> components)
    {
        var length = components.Count;
        if (length <= 1)
        {
            return 1;
        }

        var root = components[0];
        var indexAfterOsRoot = 1;
        var isDosStyle = root.Length >= 2 && IsVolumeStart(root[0]) && root[1] == ':';

        if (!string.Equals(root, "/", StringComparison.Ordinal) && !isDosStyle && length > 1)
        {
            var candidate = components[1];
            if (candidate.Length >= 2 && IsVolumeStart(candidate[0]) && candidate.EndsWith('$'))
            {
                if (length == 2)
                {
                    return 2;
                }

                indexAfterOsRoot = 2;
                isDosStyle = true;
            }
        }

        if (isDosStyle && (indexAfterOsRoot >= length || !string.Equals(components[indexAfterOsRoot], "users", StringComparison.OrdinalIgnoreCase)))
        {
            return indexAfterOsRoot;
        }

        if (indexAfterOsRoot < length && string.Equals(components[indexAfterOsRoot], "workspaces", StringComparison.OrdinalIgnoreCase))
        {
            return indexAfterOsRoot + 1;
        }

        return indexAfterOsRoot + 2;
    }

    private static bool IsVolumeStart(char value)
        => value <= 0x7f && TsPathUtil.IsVolumeCharacter((byte)value);
}
