// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Upstream sources: .reference/TypeScript/tsc/internal/bundled/embed.go and
// .reference/TypeScript/tsc/internal/bundled/noembed.go.
// English documentation is part of the TypeScriptCS port.

using TypeScriptCS.Core.Bundled;
using TypeScriptCS.TsPath;
using TypeScriptCS.Vfs;
using VfsFileInfo = TypeScriptCS.Vfs.FileInfo;
using VfsFileMode = TypeScriptCS.Vfs.FileMode;

namespace TypeScriptCS.Compiler.Graph;

/// <summary>
/// Composes the host filesystem with embedded bundled resources at the
/// bundled:/// URL scheme, matching upstream bundled.WrapFS.
/// </summary>
internal static class GraphFileSystem
{
    internal static FS Wrap(FS fs)
    {
        ArgumentNullException.ThrowIfNull(fs);
#if NOEMBED
        return fs;
#else
        return new BundledWrappingFileSystem(fs);
#endif
    }

#if !NOEMBED
    private sealed class BundledWrappingFileSystem : FS
    {
        private readonly FS _inner;

        internal BundledWrappingFileSystem(FS inner)
        {
            _inner = inner;
        }

        public CaseSensitivity CaseSensitivity() => _inner.CaseSensitivity();

        public bool FileExists(RootedFilePath path)
        {
            if (Bundled.IsBundled(path.AsString()))
            {
                return BundledEmbeddedFileSystem.FileExists(path.AsString());
            }

            return _inner.FileExists(path);
        }

        public bool ReadFile(RootedFilePath path, out string contents)
        {
            if (Bundled.IsBundled(path.AsString()))
            {
                return BundledEmbeddedFileSystem.TryReadFile(path.AsString(), out contents);
            }

            return _inner.ReadFile(path, out contents);
        }

        public Exception? WriteFile(RootedFilePath path, string data)
        {
            if (Bundled.IsBundled(path.AsString()))
            {
                throw new NotSupportedException("Cannot write to the embedded bundled filesystem.");
            }

            return _inner.WriteFile(path, data);
        }

        public Exception? AppendFile(RootedFilePath path, string data)
        {
            if (Bundled.IsBundled(path.AsString()))
            {
                throw new NotSupportedException("Cannot append to the embedded bundled filesystem.");
            }

            return _inner.AppendFile(path, data);
        }

        public Exception? Remove(RootedPath path)
        {
            if (Bundled.IsBundled(path.AsString()))
            {
                throw new NotSupportedException("Cannot remove from the embedded bundled filesystem.");
            }

            return _inner.Remove(path);
        }

        public Exception? Chtimes(RootedPath path, DateTimeOffset aTime, DateTimeOffset mTime)
        {
            if (Bundled.IsBundled(path.AsString()))
            {
                throw new NotSupportedException("Cannot change times on the embedded bundled filesystem.");
            }

            return _inner.Chtimes(path, aTime, mTime);
        }

        public bool DirectoryExists(RootedDirectoryPath path)
        {
            if (Bundled.IsBundled(path.AsString()))
            {
                return BundledEmbeddedFileSystem.DirectoryExists(path.AsString());
            }

            return _inner.DirectoryExists(path);
        }

        public Entries GetAccessibleEntries(RootedDirectoryPath path)
        {
            if (!Bundled.IsBundled(path.AsString()))
            {
                return _inner.GetAccessibleEntries(path);
            }

            BundledEntries entries = BundledEmbeddedFileSystem.GetAccessibleEntries(path.AsString());
            return new Entries
            {
                Files = entries.Files?.ToArray(),
                Directories = entries.Directories?.ToArray(),
                Symlinks = entries.Symlinks is null
                    ? null
                    : new HashSet<string>(entries.Symlinks, StringComparer.Ordinal),
            };
        }

        public VfsFileInfo? Stat(RootedPath path)
        {
            if (!Bundled.IsBundled(path.AsString()))
            {
                return _inner.Stat(path);
            }

            BundledFileInfo? info = BundledEmbeddedFileSystem.Stat(path.AsString());
            return info is null ? null : new BundledInfoAdapter(info);
        }

        public RootedPath Realpath(RootedPath path)
        {
            if (Bundled.IsBundled(path.AsString()))
            {
                return path;
            }

            return _inner.Realpath(path);
        }
    }

    private sealed class BundledInfoAdapter : VfsFileInfo
    {
        private readonly BundledFileInfo _info;

        internal BundledInfoAdapter(BundledFileInfo info)
        {
            _info = info;
        }

        public string Name() => _info.Name;

        public long Size() => _info.Size;

        public VfsFileMode Mode() => (VfsFileMode)_info.Mode;

        public DateTimeOffset ModTime() => _info.ModTime();

        public bool IsDir() => _info.IsDir();

        public object? Sys() => null;
    }
#endif
}
