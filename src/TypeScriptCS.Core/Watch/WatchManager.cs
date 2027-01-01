// Ported from microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/execute/watchmanager/watchmanager.go and watchbackend.go.
// Copyright (c) Microsoft Corporation.
// Licensed under the Apache License, Version 2.0.
// Modified for TypeScriptCS: pure watch coverage, desired-directory
// resolution, reconciliation planning, and event accumulation without platform
// kernel bindings. Apache-2.0 modifications apply to this TypeScriptCS port.

using TypeScriptCS.Core;
using TypeScriptCS.TsPath;
using TypeScriptCS.Vfs;
using TsPathUtil = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.Watch;

/// <summary>One directory watch request after canonical keying.</summary>
internal readonly record struct DirWatchUpdate(PathKey Key, RootedDirectoryPath Dir, bool Recursive);

/// <summary>State retained for one active directory watch.</summary>
internal readonly record struct WatchedDirectory(RootedDirectoryPath Dir, bool Recursive);

/// <summary>
/// Accumulates desired directory watches and answers coverage queries. A
/// recursive watch covers descendants and is never downgraded by a later
/// non-recursive request for the same canonical directory.
/// </summary>
internal sealed class DirWatchSet
{
    private readonly CaseSensitivity caseSensitivity;
    private readonly Dictionary<PathKey, DirWatchUpdate> dirs = new();

    internal DirWatchSet(CaseSensitivity caseSensitivity)
    {
        this.caseSensitivity = caseSensitivity;
    }

    internal void Set(RootedDirectoryPath dir, bool recursive)
    {
        var key = caseSensitivity.PathKey(dir.AsPath());
        if (dirs.TryGetValue(key, out var existing))
        {
            dirs[key] = existing with { Recursive = existing.Recursive || recursive };
        }
        else
        {
            dirs[key] = new DirWatchUpdate(default, dir, recursive);
        }
    }

    internal bool Covered(RootedDirectoryPath dir)
    {
        var path = caseSensitivity.PathKey(dir.AsPath());
        if (dirs.ContainsKey(path))
        {
            return true;
        }

        while (true)
        {
            var parent = path.Parent();
            if (parent == path)
            {
                return false;
            }

            path = parent;
            if (dirs.TryGetValue(path, out var watch) && watch.Recursive)
            {
                return true;
            }
        }
    }

    internal Dictionary<RootedDirectoryPath, bool> Dirs()
    {
        var result = new Dictionary<RootedDirectoryPath, bool>(dirs.Count);
        foreach (var watch in dirs.Values)
        {
            result[watch.Dir] = watch.Recursive;
        }

        return result;
    }
}

/// <summary>Pure desired-directory resolution from the watch manager.</summary>
internal static class WatchDesiredDirs
{
    internal static Dictionary<RootedDirectoryPath, bool> ResolveDesiredDirs(
        IReadOnlyDictionary<RootedDirectoryPath, bool> desiredDirs,
        Func<RootedDirectoryPath, bool> dirExists,
        CaseSensitivity caseSensitivity)
    {
        var resolvedByPath = new Dictionary<PathKey, DirWatchUpdate>(desiredDirs.Count);
        foreach (var desired in desiredDirs)
        {
            var dir = desired.Key;
            var recursive = desired.Value;

            // Embedded and other non-disk paths exist in the VFS but cannot be watched.
            if (!TsPathUtil.IsRootedDiskPath(dir.AsString()))
            {
                continue;
            }

            var watchDir = dir;
            var watchRecursive = recursive;
            while (!dirExists(watchDir))
            {
                var parent = watchDir.AsPath().Directory();
                if (parent == watchDir)
                {
                    break;
                }

                watchDir = parent;
                watchRecursive = false;
            }

            if (!dirExists(watchDir) || (watchDir != dir && !WatchPath.CanWatchDirectory(watchDir)))
            {
                continue;
            }

            var key = caseSensitivity.PathKey(watchDir.AsPath());
            if (resolvedByPath.TryGetValue(key, out var existing))
            {
                resolvedByPath[key] = existing with { Recursive = existing.Recursive || watchRecursive };
            }
            else
            {
                resolvedByPath[key] = new DirWatchUpdate(key, watchDir, watchRecursive);
            }
        }

        var resolved = new Dictionary<RootedDirectoryPath, bool>(resolvedByPath.Count);
        foreach (var watch in resolvedByPath.Values)
        {
            resolved[watch.Dir] = watch.Recursive;
        }

        return resolved;
    }

    internal static Dictionary<RootedDirectoryPath, bool> ResolveDesiredDirs(
        IReadOnlyDictionary<RootedDirectoryPath, bool> desiredDirs,
        FS fs)
        => ResolveDesiredDirs(desiredDirs, fs.DirectoryExists, fs.CaseSensitivity());
}

/// <summary>Directory changes computed against the previous successful watch set.</summary>
internal sealed class WatchReconcilePlan
{
    internal List<DirWatchUpdate> Additions { get; } = [];

    internal List<DirWatchUpdate> Changes { get; } = [];

    internal List<DirWatchUpdate> CreateRequests { get; } = [];

    internal List<WatchedDirectory> Removals { get; } = [];
}

/// <summary>
/// Holds successful directory watches and computes ref-count-independent add,
/// remove, and recursive-level change operations for a backend.
/// </summary>
internal sealed class WatchReconciler
{
    private readonly CaseSensitivity caseSensitivity;
    private readonly Dictionary<PathKey, WatchedDirectory> watchedDirs = new();

    internal WatchReconciler(CaseSensitivity caseSensitivity)
    {
        this.caseSensitivity = caseSensitivity;
    }

    internal WatchReconcilePlan PlanReconcileWatches(IReadOnlyDictionary<RootedDirectoryPath, bool> desiredDirs)
    {
        var desiredByPath = new Dictionary<PathKey, DirWatchUpdate>(desiredDirs.Count);
        foreach (var desired in desiredDirs)
        {
            var key = caseSensitivity.PathKey(desired.Key.AsPath());
            if (desiredByPath.TryGetValue(key, out var existing))
            {
                desiredByPath[key] = existing with { Recursive = existing.Recursive || desired.Value };
            }
            else
            {
                desiredByPath[key] = new DirWatchUpdate(key, desired.Key, desired.Value);
            }
        }

        var plan = new WatchReconcilePlan();
        Maps.DiffMapsFunc(
            watchedDirs,
            desiredByPath,
            static (watched, desired) => watched.Recursive == desired.Recursive,
            (_, desired) => plan.Additions.Add(desired),
            (key, watched) =>
            {
                plan.Removals.Add(watched);
                watchedDirs.Remove(key);
            },
            (key, watched, desired) =>
            {
                plan.Removals.Add(watched);
                watchedDirs.Remove(key);
                plan.Changes.Add(desired);
            });

        plan.CreateRequests.AddRange(plan.Additions);
        plan.CreateRequests.AddRange(plan.Changes);

        // The upstream manager commits these entries after batch registration succeeds.
        // This portable state transition represents that successful outcome.
        foreach (var update in plan.CreateRequests)
        {
            watchedDirs[update.Key] = new WatchedDirectory(update.Dir, update.Recursive);
        }

        return plan;
    }

    internal bool IsPathUnderWatch(RootedPath path)
    {
        foreach (var watch in watchedDirs.Values)
        {
            if (caseSensitivity.ContainsPath(watch.Dir, path))
            {
                return true;
            }
        }

        return false;
    }

    internal Dictionary<RootedDirectoryPath, bool> WatchedDirs()
    {
        var result = new Dictionary<RootedDirectoryPath, bool>(watchedDirs.Count);
        foreach (var watch in watchedDirs.Values)
        {
            result[watch.Dir] = watch.Recursive;
        }

        return result;
    }
}

/// <summary>A rooted watch event accumulated across backend batches.</summary>
internal readonly record struct WatchEvent(RootedPath Path, EventKind Kind);

/// <summary>Collects the last event kind per path and a latched overflow flag.</summary>
internal sealed class WatchChangeAccumulator
{
    private readonly object mu = new();
    private Dictionary<RootedPath, EventKind>? changedPaths;
    private bool changedOverflow;

    /// <summary>Records events and reports whether a cycle should be signaled.</summary>
    internal bool Accumulate(IEnumerable<WatchEvent> events)
    {
        lock (mu)
        {
            var count = 0;
            foreach (var entry in events)
            {
                changedPaths ??= new Dictionary<RootedPath, EventKind>();
                changedPaths[entry.Path] = entry.Kind;
                count++;
            }

            return count > 0;
        }
    }

    internal void ForceOverflow()
    {
        lock (mu)
        {
            changedOverflow = true;
        }
    }

    internal (Dictionary<RootedPath, EventKind>? Changed, bool Overflow) Drain()
    {
        lock (mu)
        {
            var changed = changedPaths;
            var overflow = changedOverflow;
            changedPaths = null;
            changedOverflow = false;
            return (changed, overflow);
        }
    }
}
