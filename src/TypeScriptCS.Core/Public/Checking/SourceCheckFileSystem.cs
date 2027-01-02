// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/vfs/vfs.go.
// Apache-2.0 modifications: private read-only memory filesystem for side-effect-free preview checking.

using TypeScriptCS.TsPath;
using TypeScriptCS.Vfs;
using TsCaseSensitivity = TypeScriptCS.TsPath.CaseSensitivity;
using VfsFileInfo = TypeScriptCS.Vfs.FileInfo;

namespace TypeScriptCS.Public.Checking;

/// <summary>
/// Serves the synthetic single-file project entirely from memory and rejects every mutation.
/// </summary>
internal sealed class SourceCheckFileSystem : FS
{
    private readonly Dictionary<string, string> _files = new(StringComparer.Ordinal);

    internal void AddFile(RootedFilePath path, string contents)
    {
        _files.Add(path.AsString(), contents);
    }

    public TsCaseSensitivity CaseSensitivity() => TsCaseSensitivity.CaseSensitive;

    public bool FileExists(RootedFilePath path) => _files.ContainsKey(path.AsString());

    public bool ReadFile(RootedFilePath path, out string contents)
    {
        if (_files.TryGetValue(path.AsString(), out string? found))
        {
            contents = found;
            return true;
        }

        contents = string.Empty;
        return false;
    }

    public Exception? WriteFile(RootedFilePath path, string data) =>
        throw new NotSupportedException("The preview source checker filesystem is read-only.");

    public Exception? AppendFile(RootedFilePath path, string data) =>
        throw new NotSupportedException("The preview source checker filesystem is read-only.");

    public Exception? Remove(RootedPath path) =>
        throw new NotSupportedException("The preview source checker filesystem is read-only.");

    public Exception? Chtimes(RootedPath path, DateTimeOffset aTime, DateTimeOffset mTime) =>
        throw new NotSupportedException("The preview source checker filesystem is read-only.");

    public bool DirectoryExists(RootedDirectoryPath path)
    {
        string prefix = DirectoryPrefix(path);
        foreach (string fileName in _files.Keys)
        {
            if (fileName.StartsWith(prefix, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    public Entries GetAccessibleEntries(RootedDirectoryPath path)
    {
        string prefix = DirectoryPrefix(path);
        var files = new List<string>();
        var directories = new HashSet<string>(StringComparer.Ordinal);
        foreach (string fileName in _files.Keys)
        {
            if (!fileName.StartsWith(prefix, StringComparison.Ordinal))
            {
                continue;
            }

            string remainder = fileName[prefix.Length..];
            int separator = remainder.IndexOf('/');
            if (separator < 0)
            {
                if (remainder.Length != 0)
                {
                    files.Add(remainder);
                }
            }
            else if (separator > 0)
            {
                directories.Add(remainder[..separator]);
            }
        }

        files.Sort(StringComparer.Ordinal);
        string[] directoryNames = directories.ToArray();
        Array.Sort(directoryNames, StringComparer.Ordinal);
        return new Entries
        {
            Files = files.ToArray(),
            Directories = directoryNames,
            Symlinks = new HashSet<string>(StringComparer.Ordinal),
        };
    }

    public VfsFileInfo? Stat(RootedPath path) => null;

    public RootedPath Realpath(RootedPath path) => path;

    private static string DirectoryPrefix(RootedDirectoryPath path)
    {
        string value = path.AsString();
        return value.EndsWith('/') ? value : value + "/";
    }
}
