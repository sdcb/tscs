// Derived from microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7), internal/vfs.
// Apache-2.0 modifications: in-memory verifier filesystem with rooted path
// normalization, directory synthesis, lexical directory entries, and identity realpaths.

using TypeScriptCS.TsPath;
using TypeScriptCS.Vfs;
using TsPathApi = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.Verify.PackageResolution;

internal sealed class MemoryFileSystem : FS
{
    private readonly Dictionary<string, string> _files = new(StringComparer.Ordinal);
    private readonly HashSet<string> _directories = new(StringComparer.Ordinal) { "/" };
    private readonly Dictionary<string, string> _realPaths = new(StringComparer.Ordinal);

    internal MemoryFileSystem(
        IReadOnlyDictionary<string, string> files,
        IEnumerable<string>? directories = null,
        IReadOnlyDictionary<string, string>? realPaths = null)
    {
        foreach ((string path, string contents) in files)
        {
            string normalized = TsPathApi.RootedFilePathFromAbsolute(path).AsString();
            _files.Add(normalized, contents);
            AddParents(normalized);
        }

        if (directories is not null)
        {
            foreach (string directory in directories)
            {
                AddParents(TsPathApi.RootedDirectoryPathFromAbsolute(directory).AsString());
                _directories.Add(TsPathApi.RootedDirectoryPathFromAbsolute(directory).AsString());
            }
        }

        if (realPaths is not null)
        {
            foreach ((string path, string realPath) in realPaths)
            {
                _realPaths[TsPathApi.RootedPathFromAbsolute(path).AsString()] =
                    TsPathApi.RootedPathFromAbsolute(realPath).AsString();
            }
        }
    }

    public CaseSensitivity CaseSensitivity() => TypeScriptCS.TsPath.CaseSensitivity.CaseSensitive;

    public bool FileExists(RootedFilePath path)
        => _files.ContainsKey(TsPathApi.RootedFilePathFromAbsolute(path.AsString()).AsString());

    public bool ReadFile(RootedFilePath path, out string contents)
    {
        if (_files.TryGetValue(
            TsPathApi.RootedFilePathFromAbsolute(path.AsString()).AsString(),
            out string? found))
        {
            contents = found;
            return true;
        }

        contents = string.Empty;
        return false;
    }

    public Exception? WriteFile(RootedFilePath path, string data)
    {
        string normalized = TsPathApi.RootedFilePathFromAbsolute(path.AsString()).AsString();
        _files[normalized] = data;
        AddParents(normalized);
        return null;
    }

    public Exception? AppendFile(RootedFilePath path, string data)
    {
        string normalized = TsPathApi.RootedFilePathFromAbsolute(path.AsString()).AsString();
        _files[normalized] = (_files.TryGetValue(normalized, out string? existing) ? existing : string.Empty) + data;
        AddParents(normalized);
        return null;
    }

    public Exception? Remove(RootedPath path)
    {
        string normalized = TsPathApi.RootedPathFromNormalized(path.AsString()).AsString();
        _files.Remove(normalized);
        _directories.Remove(normalized);
        return null;
    }

    public Exception? Chtimes(RootedPath path, DateTimeOffset aTime, DateTimeOffset mTime) => null;

    public bool DirectoryExists(RootedDirectoryPath path)
        => _directories.Contains(TsPathApi.RootedDirectoryPathFromAbsolute(path.AsString()).AsString());

    public Entries GetAccessibleEntries(RootedDirectoryPath path)
    {
        string directory = TsPathApi.RootedDirectoryPathFromAbsolute(path.AsString()).AsString();
        string prefix = directory == "/" ? "/" : directory + "/";
        var files = new SortedSet<string>(StringComparer.Ordinal);
        var directories = new SortedSet<string>(StringComparer.Ordinal);

        void AddEntry(string key, SortedSet<string> target)
        {
            if (!key.StartsWith(prefix, StringComparison.Ordinal))
            {
                return;
            }

            string rest = key[prefix.Length..];
            if (rest.Length == 0)
            {
                return;
            }

            int slash = rest.IndexOf('/');
            target.Add(slash < 0 ? rest : rest[..slash]);
        }

        foreach (string file in _files.Keys)
        {
            AddEntry(file, files);
        }

        foreach (string childDirectory in _directories)
        {
            if (!string.Equals(childDirectory, directory, StringComparison.Ordinal))
            {
                AddEntry(childDirectory, directories);
            }
        }

        return new Entries
        {
            Files = files.ToArray(),
            Directories = directories.ToArray(),
            Symlinks = new HashSet<string>(StringComparer.Ordinal),
        };
    }

    public TypeScriptCS.Vfs.FileInfo? Stat(RootedPath path) => null;

    public RootedPath Realpath(RootedPath path)
    {
        string normalized = TsPathApi.RootedPathFromAbsolute(path.AsString()).AsString();
        return TsPathApi.RootedPathFromNormalized(
            _realPaths.TryGetValue(normalized, out string? realPath) ? realPath : normalized);
    }

    private void AddParents(string normalizedPath)
    {
        string? current = TsPathApi.GetDirectoryPathFromNormalized(normalizedPath);
        while (!string.IsNullOrEmpty(current))
        {
            if (!_directories.Add(current))
            {
                break;
            }

            if (current == "/")
            {
                break;
            }

            current = TsPathApi.GetDirectoryPathFromNormalized(current);
        }
    }
}
