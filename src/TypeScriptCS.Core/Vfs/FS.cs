// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/vfs/vfs.go.
// Apache-2.0 modifications: translated the Go filesystem contract, entries,
// directory entry, file information, and walk callback types to C# using the
// shared TypeScriptCS.TsPath rooted path and case-sensitivity contracts.

using TypeScriptCS.TsPath;

namespace TypeScriptCS.Vfs;

/// <summary>
/// A file system abstraction over rooted, normalized paths. Operations declare
/// whether they require a file, a directory, or either kind of path.
/// </summary>
public interface FS
{
    /// <summary>Returns whether path comparison is case-sensitive.</summary>
    CaseSensitivity CaseSensitivity();

    /// <summary>Returns true if the file exists.</summary>
    bool FileExists(RootedFilePath path);

    /// <summary>
    /// Reads the file specified by <paramref name="path"/> and returns its
    /// content. If the file cannot be read, returns false and an empty string.
    /// </summary>
    bool ReadFile(RootedFilePath path, out string contents);

    /// <summary>Writes <paramref name="data"/> to the file at <paramref name="path"/>.</summary>
    Exception? WriteFile(RootedFilePath path, string data);

    /// <summary>Appends <paramref name="data" /> to the file at <paramref name="path"/>, creating it if needed.</summary>
    Exception? AppendFile(RootedFilePath path, string data);

    /// <summary>Removes <paramref name="path"/> and all contents, returning the first error encountered.</summary>
    Exception? Remove(RootedPath path);

    /// <summary>Changes the access and modification times of the named path.</summary>
    Exception? Chtimes(RootedPath path, DateTimeOffset aTime, DateTimeOffset mTime);

    /// <summary>Returns true if the path is a directory.</summary>
    bool DirectoryExists(RootedDirectoryPath path);

    /// <summary>
    /// Returns the files and directories in the specified directory. Symbolic
    /// links, when reported through <see cref="Entries.Symlinks"/>, are followed
    /// for existence and stat queries by the file system implementation.
    /// </summary>
    Entries GetAccessibleEntries(RootedDirectoryPath path);

    /// <summary>Returns file information, or null when the path does not exist or cannot be stated.</summary>
    FileInfo? Stat(RootedPath path);

    /// <summary>
    /// Returns the real path, following symbolic links and correcting filename
    /// casing.
    /// </summary>
    RootedPath Realpath(RootedPath path);
}

/// <summary>Names returned for one accessible directory.</summary>
public struct Entries
{
    /// <summary>Gets or sets the file names; null and an empty array remain distinct, as in Go.</summary>
    public string[]? Files { get; set; }

    /// <summary>Gets or sets the directory names; null and an empty array remain distinct, as in Go.</summary>
    public string[]? Directories { get; set; }

    /// <summary>
    /// Gets or sets the names of entries in <see cref="Files"/> or
    /// <see cref="Directories"/> that are symbolic links. The keys are link
    /// names, not targets. Null means symlink metadata is unavailable.
    /// </summary>
    public HashSet<string>? Symlinks { get; set; }
}

/// <summary>Describes one directory entry without requiring a full stat operation.</summary>
public interface DirEntry
{
    /// <summary>Returns the final path element, not the full path.</summary>
    string Name();

    /// <summary>Returns whether the entry describes a directory.</summary>
    bool IsDir();

    /// <summary>Returns only the type bits from the entry's file mode.</summary>
    FileMode Type();

    /// <summary>
    /// Returns file information for the entry and an optional error. A symbolic
    /// link reports its own metadata. The two values correspond to the ordered
    /// Go return values: Info is null when Error is non-null.
    /// </summary>
    (FileInfo? Info, Exception? Error) Info();
}

/// <summary>Describes a file returned by <see cref="FS.Stat"/>.</summary>
public interface FileInfo
{
    /// <summary>Returns the base name of the file.</summary>
    string Name();

    /// <summary>Returns the length in bytes for regular files; other kinds are system-dependent.</summary>
    long Size();

    /// <summary>Returns the Go <c>io/fs.FileMode</c> bits.</summary>
    FileMode Mode();

    /// <summary>Returns the modification time, or <see cref="DateTimeOffset.MinValue"/> for the Go zero time.</summary>
    DateTimeOffset ModTime();

    /// <summary>Abbreviates <c>Mode().IsDir()</c>.</summary>
    bool IsDir();

    /// <summary>Returns the underlying data source, or null.</summary>
    object? Sys();
}

/// <summary>
/// Receives a rooted, normalized path, its entry, and an optional error. Returning
/// <see cref="Errors.SkipDir"/> skips the directory (or the remaining entries in
/// its parent for a non-directory); returning <see cref="Errors.SkipAll"/> stops
/// the walk without surfacing an error.</summary>
/// </summary>
public delegate Exception? WalkDirFunc(RootedPath path, DirEntry? d, Exception? err);
