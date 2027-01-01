// Apache-2.0 modifications for the TypeScriptCS port.
// Minimal deterministic filesystem used by the command-line parser verifier.

using FS = TypeScriptCS.Vfs.FS;
using TypeScriptCS.TsPath;
using VfsEntries = TypeScriptCS.Vfs.Entries;
using VfsFileInfo = TypeScriptCS.Vfs.FileInfo;

namespace TypeScriptCS.CliOptions.Verify;

internal sealed class MemoryFileSystem : FS
{
    private readonly CaseSensitivity _sensitivity;

    internal MemoryFileSystem(
        CaseSensitivity sensitivity,
        params (string Path, string Contents)[] files)
    {
        _sensitivity = sensitivity;
        foreach (var file in files)
        {
            Files[file.Path] = file.Contents;
        }
    }

    internal Dictionary<string, string> Files { get; } = new(StringComparer.Ordinal);

    internal MemoryFileSystem Add(string path, string contents)
    {
        Files[path] = contents;
        return this;
    }

    public CaseSensitivity CaseSensitivity() => _sensitivity;

    public bool FileExists(RootedFilePath path) => Files.ContainsKey(path.AsString());

    public bool ReadFile(RootedFilePath path, out string contents)
    {
        if (Files.TryGetValue(path.AsString(), out var found))
        {
            contents = found;
            return true;
        }

        contents = string.Empty;
        return false;
    }

    public Exception? WriteFile(RootedFilePath path, string data)
    {
        Files[path.AsString()] = data;
        return null;
    }

    public Exception? AppendFile(RootedFilePath path, string data)
    {
        Files[path.AsString()] = Files.TryGetValue(path.AsString(), out var existing)
            ? existing + data
            : data;
        return null;
    }

    public Exception? Remove(RootedPath path) => null;

    public Exception? Chtimes(RootedPath path, DateTimeOffset aTime, DateTimeOffset mTime) => null;

    public bool DirectoryExists(RootedDirectoryPath path)
    {
        var prefix = path.AsString().TrimEnd('/') + "/";
        return Files.Keys.Any(file => file.StartsWith(prefix, StringComparison.Ordinal));
    }

    public VfsEntries GetAccessibleEntries(RootedDirectoryPath path) => new()
    {
        Files = Array.Empty<string>(),
        Directories = Array.Empty<string>(),
    };

    public VfsFileInfo? Stat(RootedPath path) => null;

    public RootedPath Realpath(RootedPath path) => path;
}
