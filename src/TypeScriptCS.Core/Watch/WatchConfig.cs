// Ported from microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/project/watch.go with the WatchKind and watcher model fields from
// internal/lsp/lsproto/lsp_generated.go.
// Copyright (c) Microsoft Corporation.
// Licensed under the Apache License, Version 2.0.
// Modified for TypeScriptCS: internal watch-configuration records, glob
// aggregation, deduplication, reference counting, and rooted path filtering.
// Apache-2.0 modifications apply to this TypeScriptCS port.

using TypeScriptCS.Collections;
using TypeScriptCS.TsPath;
using TypeScriptCS.Vfs.OsVfs;
using TsPathUtil = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.Watch;

/// <summary>Event kinds requested from a filesystem watcher.</summary>
[Flags]
internal enum WatchKind : uint
{
    Create = 1,
    Change = 2,
    Delete = 4,
}

/// <summary>A glob relative to a base document URI.</summary>
internal sealed record RelativePattern(string? BaseUri, string Pattern);

/// <summary>Either a plain glob pattern or a relative pattern.</summary>
internal sealed record PatternOrRelativePattern(string? Pattern = null, RelativePattern? RelativePattern = null);

/// <summary>The watcher configuration fields used by the project watch registry.</summary>
internal sealed record FileSystemWatcher(PatternOrRelativePattern GlobPattern, WatchKind? Kind = null);

/// <summary>Minimum location depth for external recursive watchers.</summary>
internal static class WatchConfigConstants
{
    internal const int MinWatchLocationDepth = 2;
}

/// <summary>Computed workspace and external watch patterns plus ignored paths.</summary>
internal sealed class PatternsAndIgnored
{
    internal RootedDirectoryPath[]? DirectoriesOutsideWorkspace { get; init; }

    internal string[]? PatternsInsideWorkspace { get; init; }

    internal HashSet<RootedDirectoryPath>? Ignored { get; init; }
}

/// <summary>Deduplication key for a file system watcher configuration.</summary>
internal readonly record struct FileSystemWatcherKey(string Pattern, WatchKind Kind);

internal sealed class FileSystemWatcherValue
{
    internal int Count { get; set; }

    internal string ID { get; set; } = string.Empty;
}

/// <summary>Tracks watcher reference counts and pending registrations by key.</summary>
internal sealed class WatchRegistry
{
    private readonly object mu = new();
    private readonly Dictionary<FileSystemWatcherKey, FileSystemWatcherValue> entries = new();
    private readonly HashSet<string> pending = new(StringComparer.Ordinal);

    internal bool Acquire(FileSystemWatcher watcher, string id)
    {
        lock (mu)
        {
            var key = WatchConfig.ToFileSystemWatcherKey(watcher);
            if (!entries.TryGetValue(key, out var value))
            {
                value = new FileSystemWatcherValue { ID = id };
                entries[key] = value;
            }

            value.Count++;
            return value.Count == 1;
        }
    }

    internal (string ID, bool Removed) Release(FileSystemWatcher watcher)
    {
        lock (mu)
        {
            var key = WatchConfig.ToFileSystemWatcherKey(watcher);
            if (!entries.TryGetValue(key, out var value))
            {
                return (string.Empty, false);
            }

            if (value.Count <= 1)
            {
                entries.Remove(key);
                return (value.ID, true);
            }

            value.Count--;
            return (string.Empty, false);
        }
    }

    internal void MarkPending(string id)
    {
        lock (mu)
        {
            pending.Add(id);
        }
    }

    internal void ClearPending(string id)
    {
        lock (mu)
        {
            pending.Remove(id);
        }
    }

    internal bool IsPending(string id)
    {
        lock (mu)
        {
            return pending.Contains(id);
        }
    }
}

/// <summary>The watcher collections and identity returned for one watched input.</summary>
internal sealed record Watchers(
    string WatcherID,
    FileSystemWatcher[]? WorkspaceWatchers,
    FileSystemWatcher[]? OutsideWorkspaceWatchers,
    HashSet<RootedDirectoryPath>? IgnoredPaths);

/// <summary>Computes and caches file watcher globs for an input of type <typeparamref name="T"/>.</summary>
internal sealed class WatchedFiles<T>
{
    private static readonly object WatcherIDLock = new();
    private static ulong watcherID;

    private readonly object mu = new();
    private readonly string name;
    private readonly WatchKind watchKind;
    private readonly bool hasRelativePatternCapability;
    private readonly Func<T, PatternsAndIgnored> computeGlobPatterns;
    private T input = default!;
    private bool computed;
    private FileSystemWatcher[]? workspaceWatchers;
    private FileSystemWatcher[]? outsideWorkspaceWatchers;
    private HashSet<RootedDirectoryPath>? ignored;
    private ulong id;

    private WatchedFiles(
        string name,
        WatchKind watchKind,
        bool hasRelativePatternCapability,
        Func<T, PatternsAndIgnored> computeGlobPatterns,
        ulong id)
    {
        this.name = name;
        this.watchKind = watchKind;
        this.hasRelativePatternCapability = hasRelativePatternCapability;
        this.computeGlobPatterns = computeGlobPatterns;
        this.id = id;
    }

    private static ulong NextWatcherID()
    {
        lock (WatcherIDLock)
        {
            watcherID++;
            return watcherID;
        }
    }

    internal static WatchedFiles<T> NewWatchedFiles(
        string name,
        WatchKind watchKind,
        bool hasRelativePatternCapability,
        Func<T, PatternsAndIgnored> computeGlobPatterns)
        => new(name, watchKind, hasRelativePatternCapability, computeGlobPatterns, NextWatcherID());

    internal static WatchedFiles<RootedFilePath[]> NewWatchedFilesForPaths(
        string name,
        WatchKind watchKind,
        bool hasRelativePatternCapability,
        RootedDirectoryPath workspaceDirectory,
        CaseSensitivity caseSensitivity)
        => WatchedFiles<RootedFilePath[]>.NewWatchedFiles(
            name,
            watchKind,
            hasRelativePatternCapability,
            files =>
            {
                var patternsInside = new List<string>();
                var directoriesOutside = new List<RootedDirectoryPath>();
                var workspaceKey = caseSensitivity.PathKey(workspaceDirectory.AsPath());
                foreach (var fileName in files)
                {
                    if (workspaceKey.ContainsPath(caseSensitivity.PathKey(new RootedPath(fileName.AsString()))))
                    {
                        patternsInside.Add(fileName.AsString());
                    }
                    else
                    {
                        directoriesOutside.Add(fileName.Directory());
                    }
                }

                return new PatternsAndIgnored
                {
                    PatternsInsideWorkspace = patternsInside.Count == 0 ? null : [.. patternsInside],
                    DirectoriesOutsideWorkspace = directoriesOutside.Count == 0 ? null : [.. directoriesOutside],
                };
            });

    internal Watchers Watchers()
    {
        lock (mu)
        {
            if (!computed)
            {
                ComputeWatchersLocked();
                computed = true;
            }

            return new Watchers(
                $"{name} watcher {id}",
                workspaceWatchers,
                outsideWorkspaceWatchers,
                ignored is null ? null : new HashSet<RootedDirectoryPath>(ignored));
        }
    }

    private void ComputeWatchersLocked()
    {
        var result = computeGlobPatterns(input);
        var globs = (result.PatternsInsideWorkspace ?? []).Where(static path => !NativePath.IsNetworkPath(path)).ToList();
        globs.Sort(PathText.CompareOrdinal);
        var uniqueGlobs = CompactSorted(globs, StringComparer.Ordinal);

        var dirsOutside = (result.DirectoriesOutsideWorkspace ?? [])
            .Where(static dir => !NativePath.IsNetworkPath(dir.AsString()))
            .ToList();
        dirsOutside.Sort(static (left, right) => left.Compare(right));
        var uniqueDirs = CompactSorted(dirsOutside, EqualityComparer<RootedDirectoryPath>.Default);

        ignored = result.Ignored;
        var changed = false;

        var nextGlobs = uniqueGlobs.Count == 0 ? null : uniqueGlobs.ToArray();
        if (!EqualWorkspaceWatchers(workspaceWatchers, nextGlobs))
        {
            workspaceWatchers = nextGlobs?.Select(glob => new FileSystemWatcher(
                new PatternOrRelativePattern(Pattern: glob),
                watchKind)).ToArray();
            changed = true;
        }

        var nextDirs = uniqueDirs.Count == 0 ? null : uniqueDirs.ToArray();
        if (!EqualOutsideWatchers(outsideWorkspaceWatchers, nextDirs))
        {
            outsideWorkspaceWatchers = nextDirs?.Select(dir => WatchConfig.NewRecursiveDirectoryWatcher(
                dir,
                watchKind,
                hasRelativePatternCapability)).ToArray();
            changed = true;
        }

        if (changed)
        {
            id = NextWatcherID();
        }
    }

    private bool EqualOutsideWatchers(FileSystemWatcher[]? existing, RootedDirectoryPath[]? dirs)
    {
        if (existing is null || dirs is null)
        {
            return existing is null && dirs is null;
        }

        if (existing.Length != dirs.Length)
        {
            return false;
        }

        for (var i = 0; i < existing.Length; i++)
        {
            if (!string.Equals(
                    WatchConfig.FileSystemWatcherGlobString(existing[i]),
                    WatchConfig.RecursiveDirectoryGlobPattern(dirs[i], hasRelativePatternCapability),
                    StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    private static bool EqualWorkspaceWatchers(FileSystemWatcher[]? existing, string[]? globs)
    {
        if (existing is null || globs is null)
        {
            return existing is null && globs is null;
        }

        if (existing.Length != globs.Length)
        {
            return false;
        }

        for (var i = 0; i < existing.Length; i++)
        {
            if (!string.Equals(existing[i].GlobPattern.Pattern, globs[i], StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    private static List<TValue> CompactSorted<TValue>(List<TValue> values, IEqualityComparer<TValue> comparer)
    {
        if (values.Count == 0)
        {
            return values;
        }

        var result = new List<TValue>(values.Count) { values[0] };
        for (var i = 1; i < values.Count; i++)
        {
            if (!comparer.Equals(values[i - 1], values[i]))
            {
                result.Add(values[i]);
            }
        }

        return result;
    }

    internal string ID() => Watchers().WatcherID;

    internal string Name() => name;

    internal WatchKind WatchKind() => watchKind;

    internal WatchedFiles<T> Clone(T newInput)
    {
        lock (mu)
        {
            return new WatchedFiles<T>(
                name,
                watchKind,
                hasRelativePatternCapability,
                computeGlobPatterns,
                id: 0)
            {
                input = newInput,
                workspaceWatchers = workspaceWatchers,
                outsideWorkspaceWatchers = outsideWorkspaceWatchers,
            };
        }
    }
}

/// <summary>Portable glob, watcher, and key helpers from the project watch module.</summary>
internal static class WatchConfig
{
    internal static FileSystemWatcherKey ToFileSystemWatcherKey(FileSystemWatcher watcher)
    {
        var kind = watcher.Kind ?? (WatchKind.Create | WatchKind.Change | WatchKind.Delete);
        var pattern = string.Empty;
        if (watcher.GlobPattern.Pattern is not null)
        {
            pattern = watcher.GlobPattern.Pattern;
        }
        else if (watcher.GlobPattern.RelativePattern is not null)
        {
            var relative = watcher.GlobPattern.RelativePattern;
            if (relative.BaseUri is null)
            {
                throw new InvalidOperationException("workspace folder-based relative patterns not implemented");
            }

            pattern = relative.BaseUri + "/" + relative.Pattern;
        }

        return new FileSystemWatcherKey(pattern, kind);
    }

    internal static string FileSystemWatcherGlobString(FileSystemWatcher watcher)
    {
        if (watcher.GlobPattern.Pattern is not null)
        {
            return watcher.GlobPattern.Pattern;
        }

        if (watcher.GlobPattern.RelativePattern is not null)
        {
            var relative = watcher.GlobPattern.RelativePattern;
            if (relative.BaseUri is null)
            {
                throw new InvalidOperationException("workspace folder-based relative patterns not implemented");
            }

            return relative.BaseUri + "/" + relative.Pattern;
        }

        return string.Empty;
    }

    internal static Func<SyncMap<PathKey, RootedFilePath>?, PatternsAndIgnored> CreateResolutionLookupGlobMapper(
        RootedDirectoryPath workspaceDirectory,
        RootedDirectoryPath libDirectory,
        RootedDirectoryPath projectDirectory,
        CaseSensitivity caseSensitivity)
    {
        var workspaceDirectoryPath = caseSensitivity.PathKey(workspaceDirectory.AsPath());
        var projectDirectoryPath = caseSensitivity.PathKey(projectDirectory.AsPath());
        var libDirectoryPath = caseSensitivity.PathKey(libDirectory.AsPath());

        return data =>
        {
            HashSet<RootedDirectoryPath>? ignored = null;
            var seenDirs = new HashSet<PathKey>();
            var includeWorkspace = false;
            var includeRoot = false;
            var includeLib = false;
            var nodeModulesDirectories = new Dictionary<PathKey, RootedDirectoryPath>();
            var externalDirectories = new Dictionary<PathKey, RootedDirectoryPath>();

            if (data is not null)
            {
                data.Range((path, fileName) =>
                {
                    if (path.IsDynamic())
                    {
                        return true;
                    }

                    if (!seenDirs.Add(path.Parent()))
                    {
                        return true;
                    }

                    if (workspaceDirectoryPath.ContainsPath(path))
                    {
                        includeWorkspace = true;
                    }
                    else if (projectDirectoryPath.ContainsPath(path))
                    {
                        includeRoot = true;
                    }
                    else if (libDirectoryPath.ContainsPath(path))
                    {
                        includeLib = true;
                    }
                    else
                    {
                        var split = path.SplitAtCanonicalComponent("node_modules");
                        if (split.Ok)
                        {
                            var (_, presentationDirectory, presentationOk) = caseSensitivity.SplitFilePathAtComponent(
                                fileName,
                                "node_modules");
                            if (!presentationOk)
                            {
                                throw new InvalidOperationException("canonical node_modules path did not have a presentation component");
                            }

                            nodeModulesDirectories[split.Through] = presentationDirectory;
                        }
                        else
                        {
                            externalDirectories[path.Parent()] = fileName.Directory();
                        }
                    }

                    return true;
                });
            }

            var globs = new List<string>();
            if (includeWorkspace)
            {
                globs.Add(GetRecursiveGlobPattern(workspaceDirectory));
            }

            if (includeRoot)
            {
                globs.Add(GetRecursiveGlobPattern(projectDirectory));
            }

            if (includeLib)
            {
                globs.Add(GetRecursiveGlobPattern(libDirectory));
            }

            if (nodeModulesDirectories.Count > 0)
            {
                var nodeModulesGlobs = nodeModulesDirectories.Values
                    .Select(GetRecursiveGlobPattern)
                    .ToList();
                nodeModulesGlobs.Sort(PathText.CompareOrdinal);
                globs.AddRange(nodeModulesGlobs);
            }

            RootedDirectoryPath[]? outsideDirs = null;
            if (externalDirectories.Count > 0)
            {
                var (externalDirectoryParents, ignoredExternalDirs) = TsPathUtil.GetCommonParentDirectories(
                    [.. externalDirectories.Values],
                    WatchConfigConstants.MinWatchLocationDepth,
                    GetPathComponentsForWatching,
                    caseSensitivity);
                if (externalDirectoryParents is not null)
                {
                    Array.Sort(externalDirectoryParents, static (left, right) => left.Compare(right));
                    outsideDirs = externalDirectoryParents;
                }

                ignored = ignoredExternalDirs;
            }

            return new PatternsAndIgnored
            {
                DirectoriesOutsideWorkspace = outsideDirs,
                PatternsInsideWorkspace = globs.Count == 0 ? null : [.. globs],
                Ignored = ignored,
            };
        };
    }

    internal static PatternsAndIgnored GetTypingsLocationsGlobs(
        IReadOnlyList<RootedPath> typingsFiles,
        RootedDirectoryPath typingsLocation,
        RootedDirectoryPath workspaceDirectory,
        CaseSensitivity caseSensitivity)
    {
        var includeTypingsLocation = false;
        var includeWorkspace = false;
        var externalDirectories = new Dictionary<PathKey, RootedDirectoryPath>();
        var globs = new Dictionary<PathKey, string>();

        foreach (var fileName in typingsFiles)
        {
            if (caseSensitivity.ContainsPath(typingsLocation, fileName))
            {
                includeTypingsLocation = true;
            }
            else if (!caseSensitivity.ContainsPath(workspaceDirectory, fileName))
            {
                var directory = fileName.Directory();
                externalDirectories[caseSensitivity.PathKey(directory.AsPath())] = directory;
            }
            else
            {
                includeWorkspace = true;
            }
        }

        var (externalDirectoryParents, ignored) = TsPathUtil.GetCommonParentDirectories(
            [.. externalDirectories.Values],
            WatchConfigConstants.MinWatchLocationDepth,
            GetPathComponentsForWatching,
            caseSensitivity);
        if (externalDirectoryParents is not null)
        {
            Array.Sort(externalDirectoryParents, static (left, right) => left.Compare(right));
        }

        if (includeWorkspace)
        {
            globs[caseSensitivity.PathKey(workspaceDirectory.AsPath())] = GetRecursiveGlobPattern(workspaceDirectory);
        }

        if (includeTypingsLocation)
        {
            globs[caseSensitivity.PathKey(typingsLocation.AsPath())] = GetRecursiveGlobPattern(typingsLocation);
        }

        return new PatternsAndIgnored
        {
            DirectoriesOutsideWorkspace = externalDirectoryParents,
            PatternsInsideWorkspace = globs.Count == 0 ? null : [.. globs.Values],
            Ignored = ignored,
        };
    }

    internal static string[] GetPathComponentsForWatching(RootedDirectoryPath path)
    {
        var components = path.Components();
        var rootLength = PerceivedProjectOsRootLengthForWatching(components);
        if (rootLength <= 1)
        {
            return components;
        }

        var newRoot = TsPathUtil.CombinePaths(components[0], components[1..rootLength]);
        return [newRoot, .. components[rootLength..]];
    }

    private static int PerceivedProjectOsRootLengthForWatching(IReadOnlyList<string> pathComponents)
    {
        var length = pathComponents.Count;
        if (length <= 1)
        {
            return length;
        }

        if (pathComponents[0].StartsWith("//", StringComparison.Ordinal))
        {
            return 2;
        }

        if (pathComponents[0].Length == 3 &&
            pathComponents[0][0] <= 0x7f &&
            TsPathUtil.IsVolumeCharacter((byte)pathComponents[0][0]) &&
            pathComponents[0][1] == ':' &&
            pathComponents[0][2] == '/')
        {
            if (string.Equals(pathComponents[1], "users", StringComparison.OrdinalIgnoreCase))
            {
                return Math.Min(3, length);
            }

            return 1;
        }

        if (string.Equals(pathComponents[1], "home", StringComparison.Ordinal) ||
            string.Equals(pathComponents[1], "Users", StringComparison.OrdinalIgnoreCase))
        {
            return Math.Min(3, length);
        }

        return 1;
    }

    internal static string GetRecursiveGlobPattern(RootedDirectoryPath directory)
        => TsPathUtil.RemoveTrailingDirectorySeparator(directory.AsString()) + "/**/*";

    internal static string RecursiveDirectoryGlobPattern(RootedDirectoryPath directory, bool useRelativePattern)
    {
        if (useRelativePattern)
        {
            return WatchUri.FileNameToDocumentURI(TsPathUtil.RootedFilePathFromPath(directory.AsPath())) + "/**/*";
        }

        return GetRecursiveGlobPattern(directory);
    }

    internal static FileSystemWatcher NewRecursiveDirectoryWatcher(
        RootedDirectoryPath directory,
        WatchKind kind,
        bool useRelativePattern)
    {
        if (useRelativePattern)
        {
            var baseUri = WatchUri.FileNameToDocumentURI(TsPathUtil.RootedFilePathFromPath(directory.AsPath()));
            return new FileSystemWatcher(
                new PatternOrRelativePattern(RelativePattern: new RelativePattern(baseUri, "**/*")),
                kind);
        }

        var glob = GetRecursiveGlobPattern(directory);
        return new FileSystemWatcher(new PatternOrRelativePattern(Pattern: glob), kind);
    }
}
