// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Mirrors the read-only semantics of upstream vfs/vfstest.MapFS used by the Go oracle.
// English documentation is part of the TypeScriptCS port.

using TypeScriptCS.TsPath;
using TypeScriptCS.Vfs;
using TsPathUtil = TypeScriptCS.TsPath.TsPath;
using VfsFileInfo = TypeScriptCS.Vfs.FileInfo;

namespace FileDiscoveryVerifier;

/// <summary>In-memory rooted filesystem with upstream-compatible lookup and entry order.</summary>
internal sealed class MemoryFS : FS
{
    private enum EntryKind
    {
        File,
        Directory,
        Symlink,
    }

    private sealed record Entry(
        EntryKind Kind,
        string OriginalPath,
        string? Content,
        string? SymlinkTarget);

    private readonly CaseSensitivity _caseSensitivity;
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);

    internal MemoryFS(
        IReadOnlyDictionary<string, string> files,
        IReadOnlyDictionary<string, string>? symlinks,
        CaseSensitivity caseSensitivity)
    {
        _caseSensitivity = caseSensitivity;
        var ordered = new List<(string Path, bool IsSymlink, string Value)>();
        foreach ((string path, string content) in files)
        {
            ordered.Add((NormalizeNoTrailing(path), false, content));
        }

        if (symlinks is not null)
        {
            foreach ((string path, string target) in symlinks)
            {
                ordered.Add((NormalizeNoTrailing(path), true, NormalizeNoTrailing(target)));
            }
        }

        ordered.Sort(static (left, right) => ComparePathsByParts(left.Path, right.Path));
        foreach ((string path, bool isSymlink, string value) in ordered)
        {
            EnsureParents(path);
            string canonical = Canonical(path);
            if (_entries.ContainsKey(canonical))
            {
                throw new InvalidOperationException("Duplicate canonical memory-FS path: " + path);
            }

            _entries[canonical] = new Entry(
                isSymlink ? EntryKind.Symlink : EntryKind.File,
                path,
                isSymlink ? null : value,
                isSymlink ? value : null);
        }
    }

    public CaseSensitivity CaseSensitivity() => _caseSensitivity;

    public bool FileExists(RootedFilePath path)
    {
        return TryResolve(NormalizeNoTrailing(path.AsString()), out string canonical, 0) &&
            _entries[canonical].Kind == EntryKind.File;
    }

    public bool ReadFile(RootedFilePath path, out string contents)
    {
        if (TryResolve(NormalizeNoTrailing(path.AsString()), out string canonical, 0) &&
            _entries[canonical] is { Kind: EntryKind.File, Content: not null } entry)
        {
            contents = entry.Content;
            return true;
        }

        contents = string.Empty;
        return false;
    }

    public bool DirectoryExists(RootedDirectoryPath path)
    {
        return TryResolve(NormalizeNoTrailing(path.AsString()), out string canonical, 0) &&
            _entries[canonical].Kind == EntryKind.Directory;
    }

    public Entries GetAccessibleEntries(RootedDirectoryPath path)
    {
        var files = new List<(string Canonical, string Name)>();
        var directories = new List<(string Canonical, string Name)>();
        var symlinkNames = new HashSet<string>(StringComparer.Ordinal);
        string normalized = NormalizeNoTrailing(path.AsString());
        if (!TryResolve(normalized, out string directoryCanonical, 0) ||
            _entries[directoryCanonical].Kind != EntryKind.Directory)
        {
            return new Entries { Symlinks = symlinkNames };
        }

        string prefix = directoryCanonical.EndsWith('/') ? directoryCanonical : directoryCanonical + "/";
        foreach ((string canonical, Entry entry) in _entries)
        {
            if (!canonical.StartsWith(prefix, StringComparison.Ordinal))
            {
                continue;
            }

            string remainder = canonical[prefix.Length..];
            if (remainder.Length == 0 || remainder.Contains('/'))
            {
                continue;
            }

            string name = TsPathUtil.GetBaseFileName(entry.OriginalPath);
            EntryKind resolvedKind = entry.Kind;
            if (entry.Kind == EntryKind.Symlink)
            {
                if (!TryResolve(entry.SymlinkTarget!, out string targetCanonical, 0))
                {
                    continue;
                }

                resolvedKind = _entries[targetCanonical].Kind;
                symlinkNames.Add(name);
            }

            if (resolvedKind == EntryKind.Directory)
            {
                directories.Add((canonical, name));
            }
            else if (resolvedKind == EntryKind.File)
            {
                files.Add((canonical, name));
            }
        }

        files.Sort(static (left, right) => StringComparer.Ordinal.Compare(left.Canonical, right.Canonical));
        directories.Sort(static (left, right) => StringComparer.Ordinal.Compare(left.Canonical, right.Canonical));
        return new Entries
        {
            Files = files.Select(static item => item.Name).ToArray(),
            Directories = directories.Select(static item => item.Name).ToArray(),
            Symlinks = symlinkNames,
        };
    }

    public RootedPath Realpath(RootedPath path)
    {
        string normalized = NormalizeNoTrailing(path.AsString());
        return TryResolve(normalized, out string canonical, 0)
            ? new RootedPath(_entries[canonical].OriginalPath)
            : new RootedPath(normalized);
    }

    public Exception? WriteFile(RootedFilePath path, string data) => throw new NotSupportedException();

    public Exception? AppendFile(RootedFilePath path, string data) => throw new NotSupportedException();

    public Exception? Remove(RootedPath path) => throw new NotSupportedException();

    public Exception? Chtimes(RootedPath path, DateTimeOffset aTime, DateTimeOffset mTime) =>
        throw new NotSupportedException();

    public VfsFileInfo? Stat(RootedPath path) => null;

    private void EnsureParents(string normalizedPath)
    {
        string current = TsPathUtil.GetDirectoryPath(normalizedPath);
        while (current.Length != 0)
        {
            EnsureDirectory(current);
            string parent = TsPathUtil.GetDirectoryPath(current);
            if (parent == current)
            {
                break;
            }

            current = parent;
        }
    }

    private void EnsureDirectory(string normalizedDirectory)
    {
        string canonical = Canonical(normalizedDirectory);
        if (!_entries.ContainsKey(canonical))
        {
            _entries[canonical] = new Entry(EntryKind.Directory, normalizedDirectory, null, null);
        }
    }

    private bool TryResolve(string normalizedPath, out string canonical, int depth)
    {
        if (depth > 64)
        {
            canonical = string.Empty;
            return false;
        }

        string key = Canonical(normalizedPath);
        if (_entries.TryGetValue(key, out Entry? entry))
        {
            if (entry.Kind != EntryKind.Symlink)
            {
                canonical = key;
                return true;
            }

            return TryResolve(entry.SymlinkTarget!, out canonical, depth + 1);
        }

        for (int index = key.Length - 1; index > 0; index--)
        {
            if (key[index] != '/')
            {
                continue;
            }

            string prefix = key[..index];
            if (!_entries.TryGetValue(prefix, out Entry? prefixEntry) ||
                prefixEntry.Kind != EntryKind.Symlink)
            {
                continue;
            }

            string suffix = normalizedPath[index..];
            return TryResolve(prefixEntry.SymlinkTarget! + suffix, out canonical, depth + 1);
        }

        canonical = string.Empty;
        return false;
    }

    private string Canonical(string normalizedPath)
        => _caseSensitivity.Canonicalize(normalizedPath);

    private static string NormalizeNoTrailing(string path)
    {
        string normalized = TsPathUtil.NormalizePath(path);
        int rootLength = TsPathUtil.GetRootLength(normalized);
        if (normalized.Length > rootLength && TsPathUtil.HasTrailingDirectorySeparator(normalized))
        {
            normalized = TsPathUtil.RemoveTrailingDirectorySeparator(normalized);
        }

        return normalized;
    }

    private static int ComparePathsByParts(string left, string right)
    {
        string[] leftParts = left.Split('/');
        string[] rightParts = right.Split('/');
        int shared = Math.Min(leftParts.Length, rightParts.Length);
        for (int index = 0; index < shared; index++)
        {
            int comparison = StringComparer.Ordinal.Compare(leftParts[index], rightParts[index]);
            if (comparison != 0)
            {
                return comparison;
            }
        }

        return StringComparer.Ordinal.Compare(left, right);
    }
}
