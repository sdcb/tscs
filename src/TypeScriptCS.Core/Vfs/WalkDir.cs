// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/vfs/walkdir.go.
// Apache-2.0 modifications: translated WalkDir and its directory-entry and
// file-information wrappers to C#, retaining traversal order, visited-path
// identity, symlink handling, and SkipDir/SkipAll normalization using the
// shared TypeScriptCS.TsPath path operations and comparisons.

using TypeScriptCS.TsPath;
using TsPathApi = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.Vfs;

/// <summary>Provides the operations exported by the Go <c>vfs</c> package.</summary>
public static class Vfs
{
    /// <summary>
    /// Calls <paramref name="walkFn"/> for <paramref name="root"/> and each
    /// accessible descendant in lexical order. Symbolic links are reported but
    /// not followed. Directory read failures are indistinguishable from empty
    /// directories because <see cref="FS.GetAccessibleEntries"/> does not return
    /// errors. The <see cref="FileInfo"/> returned by <see cref="DirEntry.Info"/> for
    /// a symbolic link contains only its name and mode because <see cref="FS"/>
    /// does not provide lstat. Using <see cref="DirEntry.Info"/> requires the
    /// file system to implement <see cref="FS.Stat"/>.
    /// </summary>
    public static Exception? WalkDir(FS fileSystem, RootedPath root, WalkDirFunc walkFn)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(walkFn);

        RootedPath rootPath = root;
        FileInfo? rootInfo = fileSystem.Stat(rootPath);
        if (rootInfo is null)
        {
            return NormalizeWalkDirError(walkFn(rootPath, null, Errors.ErrNotExist));
        }

        CaseSensitivity caseSensitivity = fileSystem.CaseSensitivity();
        (RootedDirectoryPath rootPrefix, _) = TsPathApi.RootedFilePathFromPath(rootPath).RootAndRelativePath();

        bool SameRoot(RootedPath path)
        {
            (RootedDirectoryPath pathRoot, _) = TsPathApi.RootedFilePathFromPath(path).RootAndRelativePath();
            return caseSensitivity.ComparePaths(pathRoot.AsPath(), rootPrefix.AsPath()) == 0;
        }

        bool Equivalent(RootedPath left, RootedPath right) =>
            caseSensitivity.ComparePaths(left, right) == 0;

        PathKey Canonicalize(RootedPath path) => caseSensitivity.PathKey(path);

        var visited = new HashSet<PathKey>();

        Exception? Visit(RootedPath path, DirEntry entry, RootedPath realpath)
        {
            if (entry.IsDir())
            {
                PathKey canonicalRealpath = Canonicalize(realpath);
                if (!visited.Add(canonicalRealpath))
                {
                    return null;
                }
            }

            Exception? callbackError = walkFn(path, entry, null);
            if (callbackError is not null)
            {
                if (Errors.Is(callbackError, Errors.SkipDir) && entry.IsDir())
                {
                    return null;
                }

                return callbackError;
            }

            if (!entry.IsDir())
            {
                return null;
            }

            RootedDirectoryPath directory = TsPathApi.RootedDirectoryPathFromPath(path);
            Entries entries = fileSystem.GetAccessibleEntries(directory);
            var directories = new HashSet<string>(StringComparer.Ordinal);
            if (entries.Directories is not null)
            {
                foreach (string name in entries.Directories)
                {
                    directories.Add(name);
                }
            }

            var names = new List<string>((entries.Directories?.Length ?? 0) + (entries.Files?.Length ?? 0));
            if (entries.Directories is not null)
            {
                names.AddRange(entries.Directories);
            }

            if (entries.Files is not null)
            {
                names.AddRange(entries.Files);
            }

            Func<string, string, int> compareNames = CaseSensitivity.CaseSensitive.GetComparer();
            names.Sort((left, right) => compareNames(left, right));

            foreach (string name in names)
            {
                FileMode mode = 0;
                if (directories.Contains(name))
                {
                    mode = FileMode.Dir;
                }

                RootedPath childPath = mode.IsDir()
                    ? directory.ResolveDirectory(name).AsPath()
                    : directory.ResolveFile(name).AsPath();
                if (!SameRoot(childPath))
                {
                    continue;
                }

                RootedPath childRealpath = default;
                bool isSymlink = false;
                if (entries.Symlinks is not null)
                {
                    isSymlink = entries.Symlinks.Contains(name);
                    if (!isSymlink && mode.IsDir())
                    {
                        childRealpath = TsPathApi.RootedDirectoryPathFromPath(realpath).ResolveDirectory(name).AsPath();
                    }
                }
                else
                {
                    childRealpath = fileSystem.Realpath(childPath);
                    RootedDirectoryPath realDirectory = TsPathApi.RootedDirectoryPathFromPath(realpath);
                    RootedPath expectedRealpath = realDirectory.ResolveFile(name).AsPath();
                    if (mode.IsDir())
                    {
                        expectedRealpath = realDirectory.ResolveDirectory(name).AsPath();
                    }

                    isSymlink = !Equivalent(childRealpath, expectedRealpath);
                }

                if (isSymlink)
                {
                    mode = FileMode.Symlink;
                }

                var childEntry = new WalkDirEntry(fileSystem, childPath, name, mode);
                if (!mode.IsDir())
                {
                    Exception? childError = Visit(childPath, childEntry, default);
                    if (childError is not null)
                    {
                        if (Errors.Is(childError, Errors.SkipDir))
                        {
                            return null;
                        }

                        return childError;
                    }

                    continue;
                }

                if (childRealpath.AsString().Length == 0)
                {
                    childRealpath = fileSystem.Realpath(childPath);
                }

                Exception? directoryError = Visit(childPath, childEntry, childRealpath);
                if (directoryError is not null)
                {
                    if (Errors.Is(directoryError, Errors.SkipDir))
                    {
                        return null;
                    }

                    return directoryError;
                }
            }

            return null;
        }

        DirEntry rootEntry = FileInfoToDirEntry(rootInfo);
        RootedPath rootRealpath = fileSystem.Realpath(rootPath);
        if (rootPath != rootPrefix.AsPath())
        {
            RootedDirectoryPath parent = rootPath.Directory();
            RootedPath expectedRealpath = TsPathApi
                .RootedDirectoryPathFromPath(fileSystem.Realpath(parent.AsPath()))
                .ResolveDirectory(rootPath.BaseName())
                .AsPath();
            if (!Equivalent(rootRealpath, expectedRealpath))
            {
                rootEntry = new WalkDirEntry(fileSystem, rootPath, rootPath.BaseName(), FileMode.Symlink);
            }
        }

        return NormalizeWalkDirError(Visit(rootPath, rootEntry, rootRealpath));
    }

    private static Exception? NormalizeWalkDirError(Exception? error)
    {
        if (Errors.Is(error, Errors.SkipDir) || Errors.Is(error, Errors.SkipAll))
        {
            return null;
        }

        return error;
    }

    private static DirEntry FileInfoToDirEntry(FileInfo info)
    {
        return new FileInfoDirEntry(info);
    }

    private sealed class FileInfoDirEntry : DirEntry
    {
        private readonly FileInfo _info;

        internal FileInfoDirEntry(FileInfo info)
        {
            _info = info;
        }

        public string Name() => _info.Name();

        public bool IsDir() => _info.IsDir();

        public FileMode Type() => _info.Mode().Type();

        public (FileInfo? Info, Exception? Error) Info() => (_info, null);
    }

    private sealed class WalkDirEntry : DirEntry
    {
        private readonly FS _fileSystem;
        private readonly RootedPath _path;
        private readonly string _name;
        private readonly FileMode _mode;

        internal WalkDirEntry(FS fileSystem, RootedPath path, string name, FileMode mode)
        {
            _fileSystem = fileSystem;
            _path = path;
            _name = name;
            _mode = mode;
        }

        public string Name() => _name;

        public bool IsDir() => _mode.IsDir();

        public FileMode Type() => _mode.Type();

        public (FileInfo? Info, Exception? Error) Info()
        {
            if ((_mode & FileMode.Symlink) != 0)
            {
                return (new WalkDirFileInfo(_name, _mode), null);
            }

            FileInfo? info = _fileSystem.Stat(_path);
            if (info is null)
            {
                return (null, Errors.ErrNotExist);
            }

            return (info, null);
        }
    }

    private sealed class WalkDirFileInfo : FileInfo
    {
        private readonly string _name;
        private readonly FileMode _mode;

        internal WalkDirFileInfo(string name, FileMode mode)
        {
            _name = name;
            _mode = mode;
        }

        public string Name() => _name;

        public long Size() => 0;

        public FileMode Mode() => _mode;

        public DateTimeOffset ModTime() => DateTimeOffset.MinValue;

        public bool IsDir() => _mode.IsDir();

        public object? Sys() => null;
    }
}
