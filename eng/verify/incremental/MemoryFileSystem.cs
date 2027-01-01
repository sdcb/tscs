// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Minimal in-memory filesystem used only by the standalone incremental verifier.

using TypeScriptCS.TsPath;
using TypeScriptCS.Vfs;
using VfsFileInfo = TypeScriptCS.Vfs.FileInfo;
using VfsFileMode = TypeScriptCS.Vfs.FileMode;

namespace IncrementalVerifier;

internal sealed class MemoryFileSystem : FS
{
    private readonly Dictionary<string, string> _files;
    private readonly Dictionary<string, DateTimeOffset> _mtimes = new(StringComparer.Ordinal);
    private readonly CaseSensitivity _caseSensitivity;

    internal MemoryFileSystem(Dictionary<string, string> files, CaseSensitivity caseSensitivity)
    {
        _files = new Dictionary<string, string>(files, StringComparer.Ordinal);
        _caseSensitivity = caseSensitivity;
    }

    internal MemoryFileSystem Clone() => new(_files, _caseSensitivity);

    internal void SetText(string path, string text) => _files[path] = text;

    internal void Delete(string path) => _files.Remove(path);

    public CaseSensitivity CaseSensitivity() => _caseSensitivity;

    public bool FileExists(RootedFilePath path) => _files.ContainsKey(path.AsString());

    public bool ReadFile(RootedFilePath path, out string contents)
    {
        if (_files.TryGetValue(path.AsString(), out string? text))
        {
            contents = text;
            return true;
        }

        contents = string.Empty;
        return false;
    }

    public Exception? WriteFile(RootedFilePath path, string data)
    {
        _files[path.AsString()] = data;
        return null;
    }

    public Exception? AppendFile(RootedFilePath path, string data)
    {
        string key = path.AsString();
        _files[key] = (_files.TryGetValue(key, out string? existing) ? existing : string.Empty) + data;
        return null;
    }

    public Exception? Remove(RootedPath path)
    {
        string key = path.AsString();
        _files.Remove(key);
        string prefix = key.EndsWith('/') ? key : key + "/";
        foreach (string file in _files.Keys.Where(file => file.StartsWith(prefix, StringComparison.Ordinal)).ToArray())
        {
            _files.Remove(file);
        }

        return null;
    }

    public Exception? Chtimes(RootedPath path, DateTimeOffset aTime, DateTimeOffset mTime)
    {
        _mtimes[path.AsString()] = mTime;
        return null;
    }

    public bool DirectoryExists(RootedDirectoryPath path)
    {
        string directory = path.AsString();
        if (directory is "" or "/")
        {
            return true;
        }

        string prefix = directory.EndsWith('/') ? directory : directory + "/";
        return _files.Keys.Any(file => file.StartsWith(prefix, StringComparison.Ordinal));
    }

    public Entries GetAccessibleEntries(RootedDirectoryPath path)
    {
        string directory = path.AsString();
        string prefix = directory == "/" ? "/" : directory + "/";
        var files = new HashSet<string>(StringComparer.Ordinal);
        var directories = new HashSet<string>(StringComparer.Ordinal);
        foreach (string file in _files.Keys)
        {
            if (!file.StartsWith(prefix, StringComparison.Ordinal))
            {
                continue;
            }

            string remainder = file[prefix.Length..];
            int separator = remainder.IndexOf('/');
            if (separator < 0)
            {
                files.Add(remainder);
            }
            else
            {
                directories.Add(remainder[..separator]);
            }
        }

        return new Entries
        {
            Files = files.OrderBy(static name => name, StringComparer.Ordinal).ToArray(),
            Directories = directories.OrderBy(static name => name, StringComparer.Ordinal).ToArray(),
            Symlinks = new HashSet<string>(StringComparer.Ordinal),
        };
    }

    public VfsFileInfo? Stat(RootedPath path)
    {
        string key = path.AsString();
        if (_files.TryGetValue(key, out string? text))
        {
            return new MemoryFileInfo(key, !key.EndsWith('/'), text.Length, _mtimes.GetValueOrDefault(key, DateTimeOffset.UnixEpoch));
        }

        if (DirectoryExists(new RootedDirectoryPath(key)))
        {
            return new MemoryFileInfo(key, isDirectory: true, 0, _mtimes.GetValueOrDefault(key, DateTimeOffset.UnixEpoch));
        }

        return null;
    }

    public RootedPath Realpath(RootedPath path) => path;

    private sealed class MemoryFileInfo : VfsFileInfo
    {
        private readonly string _name;
        private readonly bool _isDirectory;
        private readonly long _size;
        private readonly DateTimeOffset _modTime;

        internal MemoryFileInfo(string name, bool isDirectory, long size, DateTimeOffset modTime)
        {
            _name = name;
            _isDirectory = isDirectory;
            _size = size;
            _modTime = modTime;
        }

        public string Name() => _name;
        public long Size() => _size;
        public VfsFileMode Mode() => _isDirectory ? VfsFileMode.Dir : VfsFileMode.None;
        public DateTimeOffset ModTime() => _modTime;
        public bool IsDir() => _isDirectory;
        public object? Sys() => null;
    }
}
