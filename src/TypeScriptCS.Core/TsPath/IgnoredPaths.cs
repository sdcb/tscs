// Ported from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/tspath/ignoredpaths.go.
// Copyright (c) Microsoft Corporation.
// Licensed under the Apache License, Version 2.0.
// Modified for TypeScriptCS: C# translation with exact case-sensitive patterns.

namespace TypeScriptCS.TsPath;

public static partial class TsPath
{
    internal static readonly string[] IgnoredPaths =
    [
        "/node_modules/.",
        "/.git",
        ".#",
    ];

    internal static bool ContainsIgnoredPath(string path)
    {
        foreach (var pattern in IgnoredPaths)
        {
            if (path.Contains(pattern, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    public static bool ContainsIgnoredPath(RootedPath path) => ContainsIgnoredPath(path.AsString());

    public static bool ContainsIgnoredDirectory(RootedDirectoryPath directory)
        => ContainsIgnoredPath(directory.AsString());

    public static bool ContainsIgnoredPathKey(PathKey path) => ContainsIgnoredPath(path.AsString());
}
