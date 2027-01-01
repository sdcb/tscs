// Apache-2.0 modifications for the TypeScriptCS tsconfig verification slice.
// English documentation is part of the TypeScriptCS port.

using TypeScriptCS.TsPath;
using TypeScriptCS.Vfs;
using VfsFileInfo = TypeScriptCS.Vfs.FileInfo;

namespace TypeScriptCS.TsconfigVerifier;

/// <summary>Small read-oriented in-memory filesystem implementing the real VFS contract.</summary>
internal sealed class TestFS : FS
{
    private readonly Dictionary<string, string> _files;
    private readonly CaseSensitivity _caseSensitivity;

    internal TestFS(
        IEnumerable<KeyValuePair<string, string>> files,
        CaseSensitivity? caseSensitivity = null)
    {
        _caseSensitivity = caseSensitivity ?? TypeScriptCS.TsPath.CaseSensitivity.CaseSensitive;
        _files = new Dictionary<string, string>(
            _caseSensitivity.IsCaseSensitive() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase);
        foreach ((string path, string text) in files)
        {
            _files[path] = text;
        }
    }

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

    public bool DirectoryExists(RootedDirectoryPath path)
    {
        string prefix = path.AsString().TrimEnd('/') + "/";
        return _files.Keys.Any(file => file.StartsWith(prefix, _caseSensitivity.IsCaseSensitive()
            ? StringComparison.Ordinal
            : StringComparison.OrdinalIgnoreCase));
    }

    public Exception? WriteFile(RootedFilePath path, string data) => throw new NotSupportedException();

    public Exception? AppendFile(RootedFilePath path, string data) => throw new NotSupportedException();

    public Exception? Remove(RootedPath path) => throw new NotSupportedException();

    public Exception? Chtimes(RootedPath path, DateTimeOffset aTime, DateTimeOffset mTime) =>
        throw new NotSupportedException();

    public Entries GetAccessibleEntries(RootedDirectoryPath path) => default;

    public VfsFileInfo? Stat(RootedPath path) => null;

    public RootedPath Realpath(RootedPath path) => path;
}
