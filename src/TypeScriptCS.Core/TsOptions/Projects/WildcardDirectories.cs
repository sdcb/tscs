// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Upstream source: internal/tsoptions/wildcarddirectories.go.
// English documentation is part of the TypeScriptCS port.

using TypeScriptCS.Core;
using TypeScriptCS.TsOptions.FileDiscovery;
using TypeScriptCS.TsPath;
using TsPathUtil = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.TsOptions.Projects;

/// <summary>Computes watch directories from validated include and exclude patterns.</summary>
internal static class ProjectWildcardDirectories
{
    /// <summary>
    /// Returns directories containing wildcard patterns and whether each directory must be
    /// watched recursively, pruning child directories covered by a recursive parent.
    /// </summary>
    internal static Dictionary<RootedDirectoryPath, bool>? GetWildcardDirectories(
        PathPattern[] include,
        PathPattern[] exclude,
        RootedDirectoryPath currentDirectory,
        CaseSensitivity caseSensitivity)
    {
        if (include.Length == 0)
        {
            return null;
        }

        GlobReader.SpecMatcher? excludeMatcher = GlobReader.SpecMatcher.Create(
            exclude,
            currentDirectory,
            PatternUsage.Exclude,
            caseSensitivity);
        var wildcardDirectories = new Dictionary<RootedDirectoryPath, bool>();
        var wildcardKeyToPath = new Dictionary<PathKey, RootedDirectoryPath>();
        var recursiveKeys = new List<PathKey>();

        foreach (PathPattern file in include)
        {
            string spec = TsPathUtil.NormalizePath(
                TsPathUtil.CombinePaths(currentDirectory.AsString(), file.AsString()));
            if (excludeMatcher is not null && excludeMatcher.MatchString(spec))
            {
                continue;
            }

            WildcardDirectoryMatch? match = GetWildcardDirectoryFromSpec(spec);
            if (match is not null)
            {
                RootedDirectoryPath path = match.Value.Path;
                if (path.Value.Length == 0)
                {
                    path = TsPathUtil.RootedDirectoryPathFromNormalized(spec[..TsPathUtil.GetRootLength(spec)]);
                }

                PathKey key = caseSensitivity.PathKey(path.AsPath());
                bool recursive = match.Value.Recursive;
                bool existsPath = wildcardKeyToPath.TryGetValue(key, out RootedDirectoryPath existingPath);
                bool existingRecursive = existsPath && wildcardDirectories[existingPath];

                if (!existsPath || (!existingRecursive && recursive))
                {
                    RootedDirectoryPath pathToUse = existsPath ? existingPath : path;
                    wildcardDirectories[pathToUse] = recursive;
                    if (!existsPath)
                    {
                        wildcardKeyToPath[key] = path;
                    }

                    if (recursive)
                    {
                        recursiveKeys.Add(key);
                    }
                }
            }

            foreach (RootedDirectoryPath path in wildcardDirectories.Keys.ToArray())
            {
                PathKey key = caseSensitivity.PathKey(path.AsPath());
                foreach (PathKey recursiveKey in recursiveKeys)
                {
                    if (key != recursiveKey && recursiveKey.ContainsPath(key))
                    {
                        wildcardDirectories.Remove(path);
                    }
                }
            }
        }

        return wildcardDirectories;
    }

    private static WildcardDirectoryMatch? GetWildcardDirectoryFromSpec(string spec)
    {
        int firstWildcard = spec.IndexOfAny(['*', '?']);
        if (firstWildcard != -1)
        {
            int lastSeparatorBeforeWildcard = firstWildcard > 0
                ? spec.LastIndexOf(TsPathUtil.DirectorySeparator, firstWildcard - 1)
                : -1;
            if (lastSeparatorBeforeWildcard != -1)
            {
                string pathText = spec[..lastSeparatorBeforeWildcard];
                RootedDirectoryPath path = pathText.Length != 0
                    ? TsPathUtil.RootedDirectoryPathFromAbsolute(pathText)
                    : default;
                int lastSeparator = spec.LastIndexOf(TsPathUtil.DirectorySeparator);
                return new WildcardDirectoryMatch(
                    path,
                    firstWildcard < lastSeparator);
            }
        }

        int lastDirectorySeparator = spec.LastIndexOf(TsPathUtil.DirectorySeparator);
        if (lastDirectorySeparator >= 0)
        {
            string lastSegment = spec[(lastDirectorySeparator + 1)..];
            if (GlobReader.IsImplicitGlob(lastSegment))
            {
                return new WildcardDirectoryMatch(
                    TsPathUtil.RootedDirectoryPathFromAbsolute(
                        TsPathUtil.RemoveTrailingDirectorySeparator(spec)),
                    true);
            }
        }

        return null;
    }

    private readonly record struct WildcardDirectoryMatch(
        RootedDirectoryPath Path,
        bool Recursive);
}
