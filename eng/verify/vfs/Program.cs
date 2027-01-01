// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/vfs/vfs.go, walkdir.go, vfs_test.go, and walkdir_test.go,
// plus Go standard-library io/fs FileMode and sentinel error behavior.
// Apache-2.0 modifications: standalone executable verifier for the real
// TypeScriptCS.Core Vfs slice and real TsPath dependency, using an in-memory
// FS test double.

using System.Text;
using TypeScriptCS.TsPath;
using TypeScriptCS.Vfs;
using VfsFileInfo = TypeScriptCS.Vfs.FileInfo;
using VfsFileMode = TypeScriptCS.Vfs.FileMode;

namespace VfsVerifier;

internal static class Program
{
    private static int _tests;
    private static int _checks;

    private static int Main()
    {
        var tests = new (string Name, Action Run)[]
        {
            ("FileMode bit layout and formatting", FileModeLayoutAndFormatting),
            ("Sentinel errors and Errors.Is", SentinelErrors),
            ("Case sensitivity and rooted path operations", CaseSensitivityAndPaths),
            ("Entries preserve nil versus empty", EntriesNilSemantics),
            ("WalkDir ordering and symlink filtering", WalkDirOrderingAndSymlinks),
            ("WalkDir does not follow a root symlink", WalkDirRootSymlink),
            ("WalkDir reports a root file symlink", WalkDirRootFileSymlink),
            ("WalkDir SkipDir and SkipAll semantics", WalkDirSkipSemantics),
            ("WalkDir missing root error handling", WalkDirMissingRoot),
            ("WalkDir uses symlink metadata without Realpath", WalkDirSymlinkMetadata),
            ("WalkDir entry Info semantics", WalkDirEntryInfo),
            ("WalkDir UTF-8 lexical ordering", WalkDirUtf8Ordering),
        };

        foreach ((string name, Action run) in tests)
        {
            try
            {
                run();
                _tests++;
                Console.WriteLine($"PASS {name}");
            }
            catch (Exception exception)
            {
                Console.Error.WriteLine($"FAIL {name}: {exception.Message}");
                return 1;
            }
        }

        Console.WriteLine($"PASS vfs: {_tests} tests, {_checks} assertions");
        return 0;
    }

    private static void FileModeLayoutAndFormatting()
    {
        Check((uint)VfsFileMode.Dir == 0x8000_0000u, "ModeDir value");
        Check((uint)VfsFileMode.Append == 0x4000_0000u, "ModeAppend value");
        Check((uint)VfsFileMode.Exclusive == 0x2000_0000u, "ModeExclusive value");
        Check((uint)VfsFileMode.Temporary == 0x1000_0000u, "ModeTemporary value");
        Check((uint)VfsFileMode.Symlink == 0x0800_0000u, "ModeSymlink value");
        Check((uint)VfsFileMode.Device == 0x0400_0000u, "ModeDevice value");
        Check((uint)VfsFileMode.NamedPipe == 0x0200_0000u, "ModeNamedPipe value");
        Check((uint)VfsFileMode.Socket == 0x0100_0000u, "ModeSocket value");
        Check((uint)VfsFileMode.Setuid == 0x0080_0000u, "ModeSetuid value");
        Check((uint)VfsFileMode.Setgid == 0x0040_0000u, "ModeSetgid value");
        Check((uint)VfsFileMode.CharDevice == 0x0020_0000u, "ModeCharDevice value");
        Check((uint)VfsFileMode.Sticky == 0x0010_0000u, "ModeSticky value");
        Check((uint)VfsFileMode.Irregular == 0x0008_0000u, "ModeIrregular value");
        Check((uint)VfsFileMode.Type == 0x8F28_0000u, "ModeType mask");
        Check((uint)VfsFileMode.Perm == 0x1FFu, "ModePerm mask");

        Check(VfsFileMode.Dir.IsDir(), "ModeDir.IsDir");
        Check(!VfsFileMode.Symlink.IsDir(), "ModeSymlink is not a directory");
        Check(VfsFileMode.None.IsRegular(), "ModeNone is regular");
        Check(VfsFileMode.Perm.IsRegular(), "permissions contain no type bits");
        Check(!VfsFileMode.Symlink.IsRegular(), "symlink is not regular");
        Check(((VfsFileMode)0x1EDu).Perm() == (VfsFileMode)0x1EDu, "Perm keeps low nine bits");
        Check(((VfsFileMode)0x8000_01FFu).Perm() == VfsFileMode.Perm, "Perm discards type bits");
        Check(((VfsFileMode)0x8000_0001u).Type() == VfsFileMode.Dir, "Type isolates type bits");

        Check(VfsFileMode.None.String() == "----------", "zero mode string");
        Check((VfsFileMode.Dir | (VfsFileMode)0x1EDu).String() == "drwxr-xr-x", "directory mode string");
        Check((VfsFileMode.Symlink | VfsFileMode.Perm).String() == "Lrwxrwxrwx", "symlink mode string");
        Check((VfsFileMode.Device | VfsFileMode.CharDevice).String() == "Dc---------", "device mode string");
        Check(((VfsFileMode)0x1B6u).String() == "-rw-rw-rw-", "regular permission string");
    }

    private static void SentinelErrors()
    {
        Check(Errors.ErrInvalid.Message == "invalid argument", "ErrInvalid message");
        Check(Errors.ErrPermission.Message == "permission denied", "ErrPermission message");
        Check(Errors.ErrExist.Message == "file already exists", "ErrExist message");
        Check(Errors.ErrNotExist.Message == "file does not exist", "ErrNotExist message");
        Check(Errors.ErrClosed.Message == "file already closed", "ErrClosed message");
        Check(Errors.SkipAll.Message == "skip everything and stop the walk", "SkipAll message");
        Check(Errors.SkipDir.Message == "skip this directory", "SkipDir message");
        Check(ReferenceEquals(Errors.ErrNotExist, Errors.ErrNotExist), "sentinel identity is stable");
        Check(Errors.Is(Errors.SkipDir, Errors.SkipDir), "direct sentinel match");
        Check(!Errors.Is(Errors.SkipDir, Errors.SkipAll), "distinct sentinels do not match");

        var wrapped = new VfsError("wrapped", Errors.SkipDir);
        Check(Errors.Is(wrapped, Errors.SkipDir), "inner exception match");
        var aggregate = new AggregateException(new InvalidOperationException(), Errors.SkipAll);
        Check(Errors.Is(aggregate, Errors.SkipAll), "aggregate exception match");
        Check(!Errors.Is(null, Errors.SkipDir), "nil never matches");
    }

    private static void CaseSensitivityAndPaths()
    {
        Check(CaseSensitivity.CaseInsensitive.IsCaseInsensitive(), "zero sensitivity is insensitive");
        Check(CaseSensitivity.CaseInsensitive.Value == 0, "case-insensitive numeric value");
        Check(CaseSensitivity.CaseSensitive.Value == 1, "case-sensitive numeric value");
        Check(CaseSensitivity.CaseSensitive.IsCaseSensitive(), "case-sensitive predicate");
        Check(CaseSensitivity.CaseInsensitive.ToString() == "false", "insensitive string");
        Check(CaseSensitivity.CaseSensitive.ToString() == "true", "sensitive string");
        Check(new CaseSensitivity(2).ToString() == "unknown", "unknown string");

        Check(CaseSensitivity.CaseSensitive.ComparePaths(new RootedPath("/root/A"), new RootedPath("/root/a")) < 0, "sensitive compare");
        Check(CaseSensitivity.CaseInsensitive.ComparePaths(new RootedPath("/root/A"), new RootedPath("/root/a")) == 0, "insensitive compare");
        Check(CaseSensitivity.CaseSensitive.ComparePaths(new RootedPath("C:/root"), new RootedPath("c:/root")) == 0, "roots compare insensitively");
        Check(CaseSensitivity.CaseInsensitive.ComparePaths(default, new RootedPath("/x")) == -1, "empty path sorts first");
        Check(CaseSensitivity.CaseInsensitive.ComparePaths(new RootedPath("/"), new RootedPath("C:/")) != 0, "different roots differ");

        const string dynamicRoot = "^/~ts-uri~/scheme/authority";
        Check(CaseSensitivity.CaseInsensitive.ComparePaths(new RootedPath(dynamicRoot), new RootedPath(dynamicRoot + "/")) == 0, "dynamic root canonical slash");
        Check(CaseSensitivity.CaseInsensitive.PathKey(new RootedPath(dynamicRoot)) ==
              CaseSensitivity.CaseSensitive.PathKey(new RootedPath(dynamicRoot + "/")), "dynamic path key is case-sensitive canonical");

        PathKey insensitiveKey = CaseSensitivity.CaseInsensitive.PathKey(new RootedPath("/Root/File.TS"));
        Check(insensitiveKey == CaseSensitivity.CaseInsensitive.PathKey(new RootedPath("/root/file.ts")), "insensitive keys match");
        Check(insensitiveKey.GetHashCode() == CaseSensitivity.CaseInsensitive.PathKey(new RootedPath("/root/file.ts")).GetHashCode(), "equal keys share hash");
        Check(CaseSensitivity.CaseSensitive.PathKey(new RootedPath("/Root/File.TS")) !=
              CaseSensitivity.CaseSensitive.PathKey(new RootedPath("/root/file.ts")), "sensitive keys preserve case");
        Check(CaseSensitivity.CaseInsensitive.Canonicalize("A\u0130B\u00C9") == "a\u0130b\u00E9", "Unicode filename lowering");

        RootedPath posix = new("/root/a.ts");
        (RootedDirectoryPath prefix, string relative) = new RootedFilePath(posix.AsString()).RootAndRelativePath();
        Check(prefix.AsString() == "/", "POSIX root prefix");
        Check(relative == "root/a.ts", "POSIX relative suffix");
        Check(posix.Directory().AsString() == "/root", "POSIX directory");
        Check(posix.BaseName() == "a.ts", "POSIX base name");
        Check(new RootedFilePath("C:/root/a.ts").RootAndRelativePath().Root.AsString() == "C:/", "DOS root prefix");
        Check(new RootedPath("/").BaseName() == string.Empty, "root has no base name");

        RootedDirectoryPath root = new("/root");
        Check(root.ResolveFile("a.ts").AsString() == "/root/a.ts", "resolve relative file");
        Check(root.ResolveDirectory("dir").AsString() == "/root/dir", "resolve relative directory");
        Check(root.ResolveFile("C:/foreign.ts").AsString() == "C:/foreign.ts", "rooted file replaces directory");
        Check(root.ResolveFile("../x.ts").AsString() == "/x.ts", "parent segment clamps at root");
        Check(root.ResolveFile("./dir/../x.ts").AsString() == "/root/x.ts", "dot segments normalize");
        Check(root.ResolveDirectory(".").AsString() == "/root", "dot resolves to directory");
        Check(new RootedDirectoryPath("/root/").ResolveFile("a.ts").AsString() == "/root/a.ts", "trailing slash does not double");
        CheckThrows<InvalidOperationException>(() => new RootedDirectoryPath("").ResolveFile("a.ts"), "empty base directory throws");
        CheckThrows<InvalidOperationException>(() => new RootedDirectoryPath("http://server/root").ResolveFile("a?query"), "URL query rejects");
    }

    private static void EntriesNilSemantics()
    {
        var zero = new Entries();
        Check(zero.Files is null, "zero Files is nil");
        Check(zero.Directories is null, "zero Directories is nil");
        Check(zero.Symlinks is null, "zero Symlinks is nil");

        var empty = new Entries
        {
            Files = [],
            Directories = [],
            Symlinks = new HashSet<string>(),
        };
        Check(empty.Files is not null && empty.Files.Length == 0, "empty Files stays non-nil");
        Check(empty.Directories is not null && empty.Directories.Length == 0, "empty Directories stays non-nil");
        Check(empty.Symlinks is not null && empty.Symlinks.Count == 0, "empty Symlinks means metadata available");
    }

    private static void WalkDirOrderingAndSymlinks()
    {
        var fileSystem = new MemoryFileSystem();
        fileSystem.AddFile("/root/a.ts");
        fileSystem.AddFile("/root/dir/b.ts");
        fileSystem.AddFile("/root/link/hidden.ts");
        fileSystem.AddFile("/target/hidden.ts");
        fileSystem.Realpaths["/root/link"] = new RootedPath("/target");
        fileSystem.Realpaths["/root/link/hidden.ts"] = new RootedPath("/target/hidden.ts");
        fileSystem.EntriesOverride = path =>
        {
            Entries entries = fileSystem.BaseEntries(path);
            entries.Symlinks = null;
            if (path.AsString() == "/root")
            {
                entries.Files = [.. entries.Files!, "C:/foreign.ts"];
            }

            return entries;
        };

        var paths = new List<string>();
        var names = new List<string>();
        var modes = new List<VfsFileMode>();
        Exception? error = Vfs.WalkDir(fileSystem, new RootedPath("/root"), (path, entry, err) =>
        {
            Check(err is null, "valid tree callback error is nil");
            Check(entry is not null, "valid tree callback entry is non-null");
            paths.Add(path.AsString());
            names.Add(entry!.Name());
            modes.Add(entry.Type());
            if ((entry.Type() & VfsFileMode.Symlink) != 0)
            {
                (VfsFileInfo? info, Exception? infoError) = entry.Info();
                Check(infoError is null && info is not null, "symlink Info succeeds");
                Check(info!.Mode() == VfsFileMode.Symlink, "symlink Info mode");
                Check(!info.IsDir(), "symlink Info is not a directory");
                Check(info.Size() == 0, "symlink Info size is zero");
                Check(info.ModTime() == DateTimeOffset.MinValue, "symlink Info zero time");
                Check(info.Sys() is null, "symlink Info has nil Sys");
                (VfsFileInfo? second, _) = entry.Info();
                Check(!ReferenceEquals(info, second), "each symlink Info creates a fresh wrapper");
            }

            return null;
        });

        Check(error is null, "WalkDir succeeds");
        Check(paths.SequenceEqual(["/root", "/root/a.ts", "/root/dir", "/root/dir/b.ts", "/root/link"]), "lexical traversal order");
        Check(names.SequenceEqual(["root", "a.ts", "dir", "b.ts", "link"]), "callback names");
        Check(modes.SequenceEqual([VfsFileMode.Dir, VfsFileMode.None, VfsFileMode.Dir, VfsFileMode.None, VfsFileMode.Symlink]), "callback modes");
        Check(!fileSystem.RealpathCalls.Contains("C:/foreign.ts"), "foreign-root entry is skipped before Realpath");
        Check(fileSystem.RealpathCalls.Contains("/root/link"), "nil symlink metadata uses Realpath");
    }

    private static void WalkDirRootSymlink()
    {
        var fileSystem = new MemoryFileSystem { SymlinkMetadataAvailable = false };
        fileSystem.AddFile("/root/link/hidden.ts");
        fileSystem.AddFile("/target/hidden.ts");
        fileSystem.Realpaths["/root/link"] = new RootedPath("/target");

        var paths = new List<string>();
        Exception? error = Vfs.WalkDir(fileSystem, new RootedPath("/root/link"), (path, entry, err) =>
        {
            Check(err is null, "root symlink callback has no error");
            Check(entry!.Type() == VfsFileMode.Symlink, "root symlink entry type");
            paths.Add(path.AsString());
            return null;
        });

        Check(error is null, "root symlink walk succeeds");
        Check(paths.SequenceEqual(["/root/link"]), "root symlink is not followed");
    }

    private static void WalkDirRootFileSymlink()
    {
        var fileSystem = new MemoryFileSystem { SymlinkMetadataAvailable = false };
        fileSystem.AddFile("/target/file.ts");
        fileSystem.StatOverride = path => path.AsString() == "/root/link.ts"
            ? fileSystem.BaseStat(new RootedPath("/target/file.ts"))
            : fileSystem.BaseStat(path);
        fileSystem.Realpaths["/root/link.ts"] = new RootedPath("/target/file.ts");

        int calls = 0;
        Exception? error = Vfs.WalkDir(fileSystem, new RootedPath("/root/link.ts"), (path, entry, err) =>
        {
            calls++;
            Check(err is null && entry is not null, "root file symlink is reported");
            Check(path.AsString() == "/root/link.ts", "root file symlink path");
            Check(entry!.Name() == "link.ts", "root file symlink base name");
            Check(entry.Type() == VfsFileMode.Symlink, "root file symlink type");
            (VfsFileInfo? info, Exception? infoError) = entry.Info();
            Check(infoError is null && info is not null, "root file symlink Info succeeds");
            Check(info!.Name() == "link.ts" && info.Mode() == VfsFileMode.Symlink, "root file symlink Info uses link name");
            return null;
        });

        Check(error is null, "root file symlink walk succeeds");
        Check(calls == 1, "root file symlink visited once");
    }

    private static void WalkDirSkipSemantics()
    {
        var directoryFs = new MemoryFileSystem();
        directoryFs.AddFile("/root/a/hidden.ts");
        directoryFs.AddFile("/root/b.ts");
        var paths = new List<string>();
        Exception? error = Vfs.WalkDir(directoryFs, new RootedPath("/root"), (path, _, err) =>
        {
            Check(err is null, "SkipDir callback error is nil");
            paths.Add(path.AsString());
            return path.AsString() == "/root/a" ? Errors.SkipDir : null;
        });
        Check(error is null, "SkipDir is consumed");
        Check(paths.SequenceEqual(["/root", "/root/a", "/root/b.ts"]), "SkipDir skips selected subtree");

        var allFs = new MemoryFileSystem();
        allFs.AddFile("/root/a.ts");
        allFs.AddFile("/root/b.ts");
        paths.Clear();
        error = Vfs.WalkDir(allFs, new RootedPath("/root"), (path, _, _) =>
        {
            paths.Add(path.AsString());
            return path.AsString() == "/root/a.ts" ? Errors.SkipAll : null;
        });
        Check(error is null, "SkipAll is consumed");
        Check(paths.SequenceEqual(["/root", "/root/a.ts"]), "SkipAll stops remaining traversal");

        error = Vfs.WalkDir(allFs, new RootedPath("/root"), (_, _, _) => new VfsError("wrapped", Errors.SkipAll));
        Check(error is null, "wrapped SkipAll is consumed");

        var rootFileFs = new MemoryFileSystem();
        rootFileFs.AddFile("/root.ts");
        error = Vfs.WalkDir(rootFileFs, new RootedPath("/root.ts"), (_, _, _) => Errors.SkipDir);
        Check(error is null, "SkipDir for root file is consumed");

        var rootDirFs = new MemoryFileSystem();
        rootDirFs.AddFile("/root/a.ts");
        paths.Clear();
        error = Vfs.WalkDir(rootDirFs, new RootedPath("/root"), (path, _, _) =>
        {
            paths.Add(path.AsString());
            return Errors.SkipDir;
        });
        Check(error is null && paths.SequenceEqual(["/root"]), "SkipDir for root directory consumes the walk");

        paths.Clear();
        error = Vfs.WalkDir(rootDirFs, new RootedPath("/root"), (path, _, _) =>
        {
            paths.Add(path.AsString());
            return path.AsString() == "/root/a.ts" ? Errors.SkipDir : null;
        });
        Check(error is null && paths.SequenceEqual(["/root", "/root/a.ts"]), "SkipDir on a file stops its parent's remaining entries");

        var failure = new InvalidOperationException("walk callback failure");
        paths.Clear();
        var errorFs = new MemoryFileSystem();
        errorFs.AddFile("/root/a/hidden.ts");
        errorFs.AddFile("/root/b.ts");
        error = Vfs.WalkDir(errorFs, new RootedPath("/root"), (path, _, err) =>
        {
            Check(err is null, "ordinary error callback receives no ambient error");
            paths.Add(path.AsString());
            return path.AsString() == "/root/a" ? failure : null;
        });
        Check(ReferenceEquals(error, failure), "ordinary callback error is propagated by identity");
        Check(paths.SequenceEqual(["/root", "/root/a"]), "ordinary callback error stops traversal");
    }

    private static void WalkDirMissingRoot()
    {
        var fileSystem = new MemoryFileSystem();
        foreach (Exception sentinel in new[] { Errors.SkipDir, Errors.SkipAll, new VfsError("wrapped", Errors.SkipAll) })
        {
            int calls = 0;
            Exception? error = Vfs.WalkDir(fileSystem, new RootedPath("/missing"), (path, entry, err) =>
            {
                calls++;
                Check(path.AsString() == "/missing", "missing root path");
                Check(entry is null, "missing root entry is nil");
                Check(ReferenceEquals(err, Errors.ErrNotExist), "missing root error is ErrNotExist");
                return sentinel;
            });
            Check(error is null && calls == 1, "missing root skip sentinel is consumed");
        }

        var failure = new InvalidOperationException("probe failure");
        Exception? propagated = Vfs.WalkDir(fileSystem, new RootedPath("/missing"), (_, _, err) =>
        {
            Check(ReferenceEquals(err, Errors.ErrNotExist), "callback can replace missing root error");
            return failure;
        });
        Check(ReferenceEquals(propagated, failure), "normal callback error is propagated by identity");

        Exception? returnedMissing = Vfs.WalkDir(fileSystem, new RootedPath("/missing"), (_, _, err) => err);
        Check(ReferenceEquals(returnedMissing, Errors.ErrNotExist), "returning ErrNotExist propagates it");
    }

    private static void WalkDirSymlinkMetadata()
    {
        var plainFs = new MemoryFileSystem();
        plainFs.AddFile("/root/dir/file.ts");
        Exception? error = Vfs.WalkDir(plainFs, new RootedPath("/root"), (_, _, err) => err);
        Check(error is null, "metadata walk succeeds");
        Check(plainFs.RealpathCalls.SequenceEqual(["/root", "/"]), "symlink metadata avoids nested Realpath calls");

        var linkFs = new MemoryFileSystem();
        linkFs.AddFile("/root/link/hidden.ts");
        linkFs.SymlinkPaths.Add("/root/link");
        var paths = new List<string>();
        error = Vfs.WalkDir(linkFs, new RootedPath("/root"), (path, entry, err) =>
        {
            Check(err is null, "metadata symlink callback has no error");
            paths.Add(path.AsString());
            if (path.AsString() == "/root/link")
            {
                Check(entry!.Type() == VfsFileMode.Symlink, "metadata marks entry as symlink");
            }

            return null;
        });
        Check(error is null, "metadata symlink walk succeeds");
        Check(paths.SequenceEqual(["/root", "/root/link"]), "metadata symlink is not followed");
        Check(linkFs.RealpathCalls.SequenceEqual(["/root", "/"]), "metadata symlink avoids child Realpath calls");
    }

    private static void WalkDirEntryInfo()
    {
        var fileSystem = new MemoryFileSystem();
        fileSystem.AddFile("/root/a.ts", "abc");
        VfsFileInfo? rootInfo = null;
        Exception? error = Vfs.WalkDir(fileSystem, new RootedPath("/root"), (path, entry, err) =>
        {
            Check(err is null, "Info callback has no error");
            (VfsFileInfo? info, Exception? infoError) = entry!.Info();
            Check(infoError is null && info is not null, "Info succeeds");
            if (path.AsString() == "/root")
            {
                rootInfo = info;
                (VfsFileInfo? again, _) = entry.Info();
                Check(ReferenceEquals(info, again), "root Info preserves original FileInfo identity");
            }
            else
            {
                Check(info!.Name() == "a.ts" && info.Size() == 3, "file Info comes from Stat");
                Check(info.Mode().Type() == VfsFileMode.None, "file Info type");
            }

            return null;
        });
        Check(error is null && rootInfo is not null, "Info walk succeeds");

        var missingInfoFs = new MemoryFileSystem();
        missingInfoFs.AddFile("/root/dir/file.ts");
        missingInfoFs.StatOverride = path => path.AsString() == "/root"
            ? missingInfoFs.BaseStat(path)
            : null;
        bool checkedMissing = false;
        error = Vfs.WalkDir(missingInfoFs, new RootedPath("/root"), (path, entry, err) =>
        {
            Check(err is null, "missing child Info walk callback error");
            if (path.AsString() == "/root/dir")
            {
                (VfsFileInfo? info, Exception? infoError) = entry!.Info();
                Check(info is null && ReferenceEquals(infoError, Errors.ErrNotExist), "missing Stat becomes ErrNotExist");
                checkedMissing = true;
            }

            return null;
        });
        Check(error is null && checkedMissing, "directory traversal does not depend on child Stat");
    }

    private static void WalkDirUtf8Ordering()
    {
        var fileSystem = new MemoryFileSystem();
        fileSystem.AddDirectory("/root/a");
        fileSystem.AddFile("/root/b.ts");
        fileSystem.AddFile("/root/\uE000.ts");
        fileSystem.AddFile("/root/\U00010000.ts");

        var paths = new List<string>();
        Exception? error = Vfs.WalkDir(fileSystem, new RootedPath("/root"), (path, _, err) =>
        {
            Check(err is null, "UTF-8 ordering callback error");
            paths.Add(path.AsString());
            return null;
        });

        Check(error is null, "UTF-8 ordering walk succeeds");
        Check(paths.SequenceEqual(["/root", "/root/a", "/root/b.ts", "/root/\uE000.ts", "/root/\U00010000.ts"]), "names sort by UTF-8 bytes");
    }

    private static void Check(bool condition, string description)
    {
        _checks++;
        if (!condition)
        {
            throw new InvalidOperationException(description);
        }
    }

    private static void CheckThrows<TException>(Action action, string description)
        where TException : Exception
    {
        _checks++;
        try
        {
            action();
        }
        catch (TException)
        {
            return;
        }
        catch (Exception exception)
        {
            throw new InvalidOperationException($"{description}: expected {typeof(TException).Name}, got {exception.GetType().Name}");
        }

        throw new InvalidOperationException($"{description}: expected {typeof(TException).Name}");
    }
}

internal sealed class MemoryFileSystem : FS
{
    private readonly Dictionary<string, DateTimeOffset> _modifiedTimes = new(StringComparer.Ordinal);

    public CaseSensitivity Sensitivity { get; set; } = TypeScriptCS.TsPath.CaseSensitivity.CaseSensitive;

    public Dictionary<string, string> Files { get; } = new(StringComparer.Ordinal);

    public HashSet<string> Directories { get; } = new(StringComparer.Ordinal);

    public HashSet<string> SymlinkPaths { get; } = new(StringComparer.Ordinal);

    public bool SymlinkMetadataAvailable { get; set; } = true;

    public Dictionary<string, RootedPath> Realpaths { get; } = new(StringComparer.Ordinal);

    public List<string> RealpathCalls { get; } = [];

    public Func<RootedPath, RootedPath>? RealpathOverride { get; set; }

    public Func<RootedPath, VfsFileInfo?>? StatOverride { get; set; }

    public Func<RootedDirectoryPath, Entries>? EntriesOverride { get; set; }

    public MemoryFileSystem AddFile(string path, string contents = "")
    {
        Files[path] = contents;
        _modifiedTimes[path] = DateTimeOffset.UnixEpoch;
        RootedDirectoryPath parent = new RootedFilePath(path).Directory();
        while (parent.AsString().Length > 0)
        {
            if (!Directories.Add(parent.AsString()))
            {
                break;
            }

            RootedDirectoryPath next = parent.AsPath().Directory();
            if (next == parent)
            {
                break;
            }

            parent = next;
        }

        return this;
    }

    public MemoryFileSystem AddDirectory(string path)
    {
        RootedDirectoryPath current = new(path);
        while (current.AsString().Length > 0)
        {
            if (!Directories.Add(current.AsString()))
            {
                break;
            }

            RootedDirectoryPath next = current.AsPath().Directory();
            if (next == current)
            {
                break;
            }

            current = next;
        }

        return this;
    }

    public CaseSensitivity CaseSensitivity() => Sensitivity;

    public bool FileExists(RootedFilePath path) => Files.ContainsKey(path.AsString());

    public bool ReadFile(RootedFilePath path, out string contents)
    {
        if (Files.TryGetValue(path.AsString(), out string? found))
        {
            contents = found;
            return true;
        }

        contents = string.Empty;
        return false;
    }

    public Exception? WriteFile(RootedFilePath path, string data)
    {
        AddFile(path.AsString(), data);
        return null;
    }

    public Exception? AppendFile(RootedFilePath path, string data)
    {
        Files[path.AsString()] = (Files.TryGetValue(path.AsString(), out string? existing) ? existing : string.Empty) + data;
        return null;
    }

    public Exception? Remove(RootedPath path)
    {
        string value = path.AsString();
        if (Files.Remove(value))
        {
            return null;
        }

        if (Directories.Contains(value))
        {
            string prefix = value.EndsWith('/') ? value : value + "/";
            foreach (string file in Files.Keys.Where(key => key.StartsWith(prefix, StringComparison.Ordinal)).ToArray())
            {
                Files.Remove(file);
            }

            Directories.RemoveWhere(directory => directory == value || directory.StartsWith(prefix, StringComparison.Ordinal));
            return null;
        }

        return Errors.ErrNotExist;
    }

    public Exception? Chtimes(RootedPath path, DateTimeOffset aTime, DateTimeOffset mTime)
    {
        _ = aTime;
        if (!Files.ContainsKey(path.AsString()) && !Directories.Contains(path.AsString()))
        {
            return Errors.ErrNotExist;
        }

        _modifiedTimes[path.AsString()] = mTime;
        return null;
    }

    public bool DirectoryExists(RootedDirectoryPath path) => Directories.Contains(path.AsString());

    public Entries GetAccessibleEntries(RootedDirectoryPath path) =>
        EntriesOverride is not null ? EntriesOverride(path) : BaseEntries(path);

    public VfsFileInfo? Stat(RootedPath path) =>
        StatOverride is not null ? StatOverride(path) : BaseStat(path);

    public RootedPath Realpath(RootedPath path)
    {
        RealpathCalls.Add(path.AsString());
        if (RealpathOverride is not null)
        {
            return RealpathOverride(path);
        }

        return Realpaths.TryGetValue(path.AsString(), out RootedPath realpath) ? realpath : path;
    }

    public Entries BaseEntries(RootedDirectoryPath directory)
    {
        string path = directory.AsString();
        string prefix = path.EndsWith('/') ? path : path + "/";
        var files = new HashSet<string>(StringComparer.Ordinal);
        var directories = new HashSet<string>(StringComparer.Ordinal);

        foreach (string file in Files.Keys)
        {
            if (file.StartsWith(prefix, StringComparison.Ordinal))
            {
                string remainder = file[prefix.Length..];
                if (remainder.Length > 0 && !remainder.Contains('/'))
                {
                    files.Add(remainder);
                }
            }
        }

        foreach (string child in Directories)
        {
            if (child == path || !child.StartsWith(prefix, StringComparison.Ordinal))
            {
                continue;
            }

            string remainder = child[prefix.Length..];
            int slash = remainder.IndexOf('/');
            string name = slash < 0 ? remainder : remainder[..slash];
            if (name.Length > 0)
            {
                directories.Add(name);
            }
        }

        HashSet<string>? symlinks = null;
        if (SymlinkMetadataAvailable)
        {
            symlinks = new HashSet<string>(StringComparer.Ordinal);
            foreach (string symlink in SymlinkPaths)
            {
                if (symlink.StartsWith(prefix, StringComparison.Ordinal))
                {
                    string remainder = symlink[prefix.Length..];
                    if (remainder.Length > 0 && !remainder.Contains('/'))
                    {
                        symlinks.Add(remainder);
                    }
                }
            }
        }

        return new Entries
        {
            Files = [.. files],
            Directories = [.. directories],
            Symlinks = symlinks,
        };
    }

    public VfsFileInfo? BaseStat(RootedPath path)
    {
        string value = path.AsString();
        if (Directories.Contains(value))
        {
            return new TestFileInfo(path.BaseName(), VfsFileMode.Dir | (VfsFileMode)0x1EDu, 0, DateTimeOffset.UnixEpoch);
        }

        if (Files.TryGetValue(value, out string? contents))
        {
            return new TestFileInfo(
                path.BaseName(),
                (VfsFileMode)0x1A4u,
                Encoding.UTF8.GetByteCount(contents),
                _modifiedTimes.GetValueOrDefault(value, DateTimeOffset.UnixEpoch));
        }

        return null;
    }
}

internal sealed class TestFileInfo : VfsFileInfo
{
    private readonly string _name;
    private readonly VfsFileMode _mode;
    private readonly long _size;
    private readonly DateTimeOffset _modTime;

    public TestFileInfo(string name, VfsFileMode mode, long size, DateTimeOffset modTime)
    {
        _name = name;
        _mode = mode;
        _size = size;
        _modTime = modTime;
    }

    public string Name() => _name;

    public long Size() => _size;

    public VfsFileMode Mode() => _mode;

    public DateTimeOffset ModTime() => _modTime;

    public bool IsDir() => _mode.IsDir();

    public object? Sys() => null;
}
