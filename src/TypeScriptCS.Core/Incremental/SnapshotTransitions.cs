// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Source: .reference/TypeScript/tsc/internal/execute/incremental/programtosnapshot.go
// and program.go.
// English documentation is part of the TypeScriptCS port.

using TypeScriptCS.Collections;
using TypeScriptCS.TsPath;

namespace TypeScriptCS.Incremental;

/// <summary>Contains snapshot transition helpers that do not require compiler Program state.</summary>
internal static class SnapshotTransitions
{
    /// <summary>Visits every old file path absent from the current map until the callback returns false.</summary>
    internal static void ForEachDeletedFile(
        SyncMap<PathKey, FileInfo> oldFileInfos,
        SyncMap<PathKey, FileInfo> newFileInfos,
        Func<PathKey, FileInfo, bool> onDeletedFile)
    {
        oldFileInfos.Range((filePath, oldInfo) =>
        {
            var (_, retained) = newFileInfos.Load(filePath);
            return retained || onDeletedFile(filePath, oldInfo);
        });
    }

    /// <summary>Reports whether the relative order of shared global-scope files changed.</summary>
    internal static bool GlobalFileOrderChanged(Snapshot oldSnapshot, Snapshot newSnapshot)
    {
        bool IsSharedGlobal(PathKey path)
        {
            var (oldInfo, oldOk) = oldSnapshot.FileInfos.Load(path);
            var (newInfo, newOk) = newSnapshot.FileInfos.Load(path);
            return oldOk && newOk && oldInfo.AffectsGlobalScope && newInfo.AffectsGlobalScope;
        }

        int oldIndex = 0;
        foreach (PathKey path in newSnapshot.FileOrder)
        {
            if (!IsSharedGlobal(path))
            {
                continue;
            }

            while (oldIndex < oldSnapshot.FileOrder.Length &&
                   !IsSharedGlobal(oldSnapshot.FileOrder[oldIndex]))
            {
                oldIndex++;
            }

            if (oldIndex == oldSnapshot.FileOrder.Length ||
                oldSnapshot.FileOrder[oldIndex] != path)
            {
                return true;
            }

            oldIndex++;
        }

        return false;
    }

    /// <summary>Sorts package.json paths and removes adjacent duplicate entries.</summary>
    internal static RootedFilePath[] NormalizePackageJsons(RootedFilePath[]? packageJsons)
    {
        if (packageJsons is null)
        {
            return [];
        }

        Array.Sort(packageJsons, static (left, right) => left.CompareTo(right));
        if (packageJsons.Length < 2)
        {
            return packageJsons;
        }

        for (int index = 0; index < packageJsons.Length; index++)
        {
            if (ContainsBefore(packageJsons, index, packageJsons[index]))
            {
                var result = new List<RootedFilePath>(packageJsons.Length - 1);
                for (int copy = 0; copy < index; copy++)
                {
                    result.Add(packageJsons[copy]);
                }

                for (int remainder = index + 1; remainder < packageJsons.Length; remainder++)
                {
                    RootedFilePath value = packageJsons[remainder];
                    if (!result.Contains(value))
                    {
                        result.Add(value);
                    }
                }

                return result.ToArray();
            }
        }

        return packageJsons;
    }

    private static bool ContainsBefore(RootedFilePath[] values, int end, RootedFilePath value)
    {
        for (int index = 0; index < end; index++)
        {
            if (values[index] == value)
            {
                return true;
            }
        }

        return false;
    }
}
