// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/vfs/osvfs/os.go, os_test.go, realpath_test.go, helpers_test.go,
// and tsc/internal/vfs/internal/internal.go.
// Apache-2.0 modifications: real host-file-system verification for the
// TypeScriptCS OsVfs implementation using only a unique scratch directory.

using System.Diagnostics;
using System.Text;
using TypeScriptCS.TsPath;
using TypeScriptCS.Vfs;
using TypeScriptCS.Vfs.OsVfs;
using TsPathApi = TypeScriptCS.TsPath.TsPath;
using VfsFileInfo = TypeScriptCS.Vfs.FileInfo;
using VfsFileMode = TypeScriptCS.Vfs.FileMode;

namespace OsVfsVerifier;

internal static class Program
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);
    private static int _tests;
    private static int _checks;

    private static int Main(string[] args)
    {
        try
        {
            string scratchRoot = ResolveScratchRoot(args);
            string runDirectory = Path.Combine(
                scratchRoot,
                $"run-{DateTime.UtcNow:yyyyMMdd-HHmmssfff}-{Environment.ProcessId}");
            Directory.CreateDirectory(runDirectory);
            Console.WriteLine($"Scratch: {runDirectory}");

            var tests = new (string Name, Action<string> Run)[]
            {
                ("FS singleton and case sensitivity", SingletonAndCaseSensitivity),
                ("ReadFile decoding and failures", ReadFileDecodingAndFailures),
                ("WriteFile, AppendFile, directories, and Stat", WriteAppendAndStat),
                ("Chtimes updates host timestamps", ChtimesUpdatesTimestamps),
                ("Symlink, junction, entries, and realpath semantics", LinkAndRealpathSemantics),
                ("Realpath corrects case on insensitive hosts", RealpathCaseCorrection),
                ("Network path access is rejected", NetworkPathAccessIsRejected),
                ("Remove and global cache location", RemoveAndCacheLocation),
            };

            foreach ((string name, Action<string> run) in tests)
            {
                try
                {
                    run(runDirectory);
                    _tests++;
                    Console.WriteLine($"PASS {name}");
                }
                catch (Exception exception)
                {
                    Console.Error.WriteLine($"FAIL {name}: {exception.Message}");
                    return 1;
                }
            }

            Console.WriteLine($"PASS osvfs: {_tests} tests, {_checks} assertions");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"FAIL osvfs setup: {exception.Message}");
            return 1;
        }
    }

    private static void SingletonAndCaseSensitivity(string runDirectory)
    {
        _ = runDirectory;
        FS first = OsVfs.FS();
        FS second = OsVfs.FS();
        Check(ReferenceEquals(first, second), "FS returns one shared instance");

        CaseSensitivity sensitivity = first.CaseSensitivity();
        Check(sensitivity.IsCaseSensitive() || sensitivity.IsCaseInsensitive(), "case sensitivity is defined");
        if (OperatingSystem.IsWindows())
        {
            Check(sensitivity.IsCaseInsensitive(), "Windows is case-insensitive");
        }
        else if (OperatingSystem.IsLinux())
        {
            Check(sensitivity.IsCaseSensitive(), "Linux is case-sensitive");
        }
    }

    private static void ReadFileDecodingAndFailures(string runDirectory)
    {
        FS fs = OsVfs.FS();
        string directory = Path.Combine(runDirectory, "read");
        Directory.CreateDirectory(directory);

        const string plainText = "const caf\u00E9 = 1;\n";
        string plainPath = Path.Combine(directory, "plain.ts");
        File.WriteAllBytes(plainPath, Utf8.GetBytes(plainText));
        Check(fs.ReadFile(FileRoot(plainPath), out string contents), "plain UTF-8 read succeeds");
        Check(contents == plainText, "plain UTF-8 content");

        byte[] utf8Bom = [0xEF, 0xBB, 0xBF, .. Utf8.GetBytes("bom-utf8")];
        string utf8BomPath = Path.Combine(directory, "utf8-bom.ts");
        File.WriteAllBytes(utf8BomPath, utf8Bom);
        Check(fs.ReadFile(FileRoot(utf8BomPath), out contents) && contents == "bom-utf8", "UTF-8 BOM stripped");

        const string utf16Text = "hello \u4E2D";
        string utf16LePath = Path.Combine(directory, "utf16le.ts");
        File.WriteAllBytes(utf16LePath, [0xFF, 0xFE, .. Encoding.Unicode.GetBytes(utf16Text)]);
        Check(fs.ReadFile(FileRoot(utf16LePath), out contents) && contents == utf16Text, "UTF-16LE BOM decoded");

        string utf16BePath = Path.Combine(directory, "utf16be.ts");
        File.WriteAllBytes(utf16BePath, [0xFE, 0xFF, .. Encoding.BigEndianUnicode.GetBytes(utf16Text)]);
        Check(fs.ReadFile(FileRoot(utf16BePath), out contents) && contents == utf16Text, "UTF-16BE BOM decoded");

        string oddUtf16LePath = Path.Combine(directory, "utf16le-odd.ts");
        File.WriteAllBytes(oddUtf16LePath, [0xFF, 0xFE, (byte)'A', 0x00, 0x7F]);
        Check(fs.ReadFile(FileRoot(oddUtf16LePath), out contents) && contents == "A", "odd trailing UTF-16 byte ignored");

        string emptyPath = Path.Combine(directory, "empty.ts");
        File.WriteAllBytes(emptyPath, []);
        Check(fs.ReadFile(FileRoot(emptyPath), out contents) && contents.Length == 0, "empty file succeeds");

        Check(!fs.ReadFile(FileRoot(Path.Combine(directory, "missing.ts")), out contents), "missing file fails");
        Check(contents.Length == 0, "failed read returns empty content");
        Check(!fs.ReadFile(FileRoot(directory), out contents), "directory read fails");
        Check(contents.Length == 0, "failed directory read returns empty content");
    }

    private static void WriteAppendAndStat(string runDirectory)
    {
        FS fs = OsVfs.FS();
        string directory = Path.Combine(runDirectory, "write", "deep");
        string file = Path.Combine(directory, "file.ts");

        Check(fs.WriteFile(FileRoot(file), "\u03B1") is null, "WriteFile creates missing directories");
        Check(File.ReadAllBytes(file).SequenceEqual(Utf8.GetBytes("\u03B1")), "WriteFile emits UTF-8 without BOM");
        Check(fs.AppendFile(FileRoot(file), "\u03B2") is null, "AppendFile succeeds");
        Check(fs.ReadFile(FileRoot(file), out string contents) && contents == "\u03B1\u03B2", "append content reads back");
        string appendedNewFile = Path.Combine(runDirectory, "write", "new", "appended.ts");
        Check(fs.AppendFile(FileRoot(appendedNewFile), "new") is null, "AppendFile creates missing file and directory");
        Check(fs.ReadFile(FileRoot(appendedNewFile), out contents) && contents == "new", "created append content reads back");

        Check(fs.FileExists(FileRoot(file)), "FileExists finds written file");
        Check(fs.DirectoryExists(DirRoot(directory)), "DirectoryExists finds created directory");
        Check(!fs.FileExists(FileRoot(directory)), "FileExists rejects directory");
        Check(!fs.DirectoryExists(DirRoot(file)), "DirectoryExists rejects regular file");
        Check(!fs.FileExists(FileRoot(Path.Combine(runDirectory, "missing.ts"))), "FileExists missing false");
        Check(!fs.DirectoryExists(DirRoot(Path.Combine(runDirectory, "missing-dir"))), "DirectoryExists missing false");

        VfsFileInfo? fileInfo = fs.Stat(PathRoot(file));
        Check(fileInfo is not null, "file Stat succeeds");
        Check(fileInfo!.Name() == "file.ts", "file Stat name");
        Check(fileInfo.Size() == 4, "file Stat byte size");
        Check(!fileInfo.IsDir(), "file Stat is not directory");
        Check(fileInfo.Mode().IsRegular(), "file Stat mode is regular");
        Check(fileInfo.Mode().Type() == VfsFileMode.None, "regular file has no type bits");
        Check(fileInfo.Sys() is not null, "file Stat exposes host metadata");

        VfsFileInfo? directoryInfo = fs.Stat(PathRoot(directory));
        Check(directoryInfo is not null && directoryInfo.IsDir(), "directory Stat is directory");
        Check(directoryInfo!.Name() == "deep" && directoryInfo.Mode().IsDir(), "directory Stat metadata");

        Check(fs.WriteFile(FileRoot(file), "reset") is null, "WriteFile truncates existing file");
        Check(fs.ReadFile(FileRoot(file), out contents) && contents == "reset", "truncated content reads back");
    }

    private static void ChtimesUpdatesTimestamps(string runDirectory)
    {
        FS fs = OsVfs.FS();
        string directory = Path.Combine(runDirectory, "times");
        Directory.CreateDirectory(directory);
        string file = Path.Combine(directory, "file.ts");
        Check(fs.WriteFile(FileRoot(file), "x") is null, "Chtimes setup file");

        DateTimeOffset access = new(2020, 1, 2, 3, 4, 5, TimeSpan.Zero);
        DateTimeOffset modification = new(2021, 2, 3, 4, 5, 6, TimeSpan.Zero);
        Check(fs.Chtimes(PathRoot(file), access, modification) is null, "Chtimes succeeds");
        Check(CloseEnough(File.GetLastWriteTimeUtc(file), modification.UtcDateTime), "host modification time updated");

        VfsFileInfo? stat = fs.Stat(PathRoot(file));
        Check(stat is not null && CloseEnough(stat.ModTime().UtcDateTime, modification.UtcDateTime), "Stat reports updated modification time");
        Check(fs.Chtimes(PathRoot(Path.Combine(directory, "missing.ts")), access, modification) is not null, "Chtimes missing path fails");
    }

    private static void LinkAndRealpathSemantics(string runDirectory)
    {
        FS fs = OsVfs.FS();
        string root = Path.Combine(runDirectory, "links");
        string target = Path.Combine(root, "target");
        string links = Path.Combine(root, "links");
        string targetFile1 = Path.Combine(target, "file1");
        string targetFile2 = Path.Combine(target, "file2");
        string targetDir1 = Path.Combine(target, "dir1");
        string targetDir2 = Path.Combine(target, "dir2");

        Directory.CreateDirectory(target);
        Directory.CreateDirectory(links);
        Directory.CreateDirectory(targetDir1);
        Directory.CreateDirectory(targetDir2);
        File.WriteAllText(targetFile1, "hello");
        File.WriteAllText(targetFile2, "world");
        File.WriteAllText(Path.Combine(targetDir1, "secret.ts"), "hidden");

        string linkDir1 = Path.Combine(links, "dir1");
        string linkDir2 = Path.Combine(links, "dir2");
        string linkFile1 = Path.Combine(links, "file1");
        string linkFile2 = Path.Combine(links, "file2");
        CreateDirectoryLink(targetDir1, linkDir1);
        CreateDirectoryLink(targetDir2, linkDir2);
        var createdFileLinks = new List<string>();
        if (TryCreateFileLink(targetFile1, linkFile1))
        {
            createdFileLinks.Add("file1");
        }

        if (TryCreateFileLink(targetFile2, linkFile2))
        {
            createdFileLinks.Add("file2");
        }

        bool fileLinksAvailable = createdFileLinks.Count == 2;

        Check(fs.DirectoryExists(DirRoot(linkDir1)), "directory link is accessible");
        Check(fs.Realpath(PathRoot(linkDir1)) == fs.Realpath(PathRoot(targetDir1)), "directory link realpath matches target");
        Check((fs.GetAccessibleEntries(DirRoot(linkDir1)).Files ?? []).Contains("secret.ts"), "directory link target is enumerated directly");

        if (createdFileLinks.Contains("file1"))
        {
            Check(fs.FileExists(FileRoot(linkFile1)), "file link is accessible");
            Check(fs.ReadFile(FileRoot(linkFile1), out string linkedContents) && linkedContents == "hello", "file link reads target");
            Check(fs.Realpath(PathRoot(linkFile1)) == fs.Realpath(PathRoot(targetFile1)), "file link realpath matches target");
            VfsFileInfo? linkedInfo = fs.Stat(PathRoot(linkFile1));
            Check(linkedInfo is not null && linkedInfo.Name() == "file1" && linkedInfo.Size() == 5, "Stat follows file link");
        }

        VfsFileInfo? linkedDirectoryInfo = fs.Stat(PathRoot(linkDir1));
        Check(linkedDirectoryInfo is not null && linkedDirectoryInfo.IsDir() && linkedDirectoryInfo.Name() == "dir1", "Stat follows directory link");

        Entries linkEntries = fs.GetAccessibleEntries(DirRoot(links));
        Check(linkEntries.Symlinks is not null, "link directory reports symlink metadata");
        Check((linkEntries.Directories ?? []).SequenceEqual(["dir1", "dir2"]), "link targets classify directories");
        if (fileLinksAvailable)
        {
            Check((linkEntries.Files ?? []).SequenceEqual(["file1", "file2"]), "link targets classify files");
            Check(linkEntries.Symlinks!.SetEquals(["dir1", "dir2", "file1", "file2"]), "all links are marked");
        }
        else
        {
            Check((linkEntries.Files ?? []).SequenceEqual(createdFileLinks), "available file links are classified");
            Check(linkEntries.Symlinks!.SetEquals(["dir1", "dir2", .. createdFileLinks]), "available links are marked");
        }

        Entries targetEntries = fs.GetAccessibleEntries(DirRoot(target));
        Check(targetEntries.Symlinks is not null && targetEntries.Symlinks.Count == 0, "target has empty symlink metadata");
        Check((targetEntries.Directories ?? []).SequenceEqual(["dir1", "dir2"]), "target directories sorted");
        Check((targetEntries.Files ?? []).SequenceEqual(["file1", "file2"]), "target files sorted");

        var walked = new List<(string Path, VfsFileMode Mode)>();
        Exception? walkError = Vfs.WalkDir(fs, PathRoot(links), (path, entry, err) =>
        {
            Check(err is null && entry is not null, "WalkDir callback receives valid entry");
            walked.Add((path.AsString(), entry!.Type()));
            return null;
        });
        Check(walkError is null, "WalkDir on link directory succeeds");
        Check(!walked.Any(item => item.Path.EndsWith("/secret.ts", StringComparison.Ordinal)), "WalkDir does not follow directory links");
        Check(walked.Count == 3 + createdFileLinks.Count, "WalkDir visits root and link entries only");
        Check(walked.Skip(1).All(item => item.Mode == VfsFileMode.Symlink), "WalkDir reports link entries as symlinks");

        var rootLinkWalk = new List<(string Path, VfsFileMode Mode)>();
        walkError = Vfs.WalkDir(fs, PathRoot(linkDir1), (path, entry, err) =>
        {
            Check(err is null && entry is not null, "root link callback receives entry");
            rootLinkWalk.Add((path.AsString(), entry!.Type()));
            return null;
        });
        Check(walkError is null && rootLinkWalk.Count == 1, "root link is not followed by WalkDir");
        Check(rootLinkWalk[0].Mode == VfsFileMode.Symlink, "root link is reported as symlink");

        Check(fs.Remove(PathRoot(linkDir1)) is null, "Remove deletes a directory link");
        Check(!Directory.Exists(linkDir1) && Directory.Exists(targetDir1) && File.Exists(Path.Combine(targetDir1, "secret.ts")), "directory link removal preserves target");
        if (createdFileLinks.Contains("file1"))
        {
            Check(fs.Remove(PathRoot(linkFile1)) is null, "Remove deletes a file link");
            Check(!File.Exists(linkFile1) && File.Exists(targetFile1), "file link removal preserves target");
        }

        Check(fs.Realpath(PathRoot(Path.Combine(root, "missing"))) == PathRoot(Path.Combine(root, "missing")), "Realpath returns original on failure");
    }

    private static void RealpathCaseCorrection(string runDirectory)
    {
        FS fs = OsVfs.FS();
        if (!fs.CaseSensitivity().IsCaseInsensitive())
        {
            return;
        }

        string directory = Path.Combine(runDirectory, "CaseDir");
        string file = Path.Combine(directory, "CaseFile.TS");
        Directory.CreateDirectory(directory);
        File.WriteAllText(file, "x");

        string lowerInput = file.ToLowerInvariant();
        RootedPath input = TsPathApi.RootedPathFromAbsolute(lowerInput);
        RootedPath actual = fs.Realpath(input);
        Check(actual.AsString().EndsWith("/CaseDir/CaseFile.TS", StringComparison.Ordinal), "Realpath returns on-disk casing");
        Check(actual != input, "Realpath changed incorrect casing");
    }

    private static void NetworkPathAccessIsRejected(string runDirectory)
    {
        if (OperatingSystem.IsWindows())
        {
            Console.WriteLine("NOTE network-path refusal uses POSIX // semantics; skipped on Windows");
            return;
        }

        FS fs = OsVfs.FS();
        string directory = Path.Combine(runDirectory, "network");
        Directory.CreateDirectory(directory);
        string existing = Path.Combine(directory, "a.txt");
        File.WriteAllText(existing, "a");
        string newFile = Path.Combine(directory, "b.txt");

        RootedDirectoryPath networkDir = TsPathApi.RootedDirectoryPathFromAbsolute("/" + directory);
        RootedFilePath networkFile = TsPathApi.RootedFilePathFromAbsolute("/" + existing);
        RootedFilePath networkNewFile = TsPathApi.RootedFilePathFromAbsolute("/" + newFile);

        Check(!fs.DirectoryExists(networkDir), "network DirectoryExists false");
        Check(!fs.FileExists(networkFile), "network FileExists false");
        Check(!fs.ReadFile(networkFile, out string contents) && contents.Length == 0, "network ReadFile false");
        Check(fs.Stat(networkFile.AsPath()) is null, "network Stat null");
        Entries entries = fs.GetAccessibleEntries(networkDir);
        Check((entries.Files?.Length ?? 0) == 0 && (entries.Directories?.Length ?? 0) == 0, "network entries empty");
        Check(fs.Realpath(networkFile.AsPath()) == networkFile.AsPath(), "network Realpath unchanged");
        Check(fs.WriteFile(networkNewFile, "b") is not null, "network WriteFile fails");
        Check(fs.AppendFile(networkNewFile, "b") is not null, "network AppendFile fails");
        Check(fs.Chtimes(networkFile.AsPath(), DateTimeOffset.UtcNow, DateTimeOffset.UtcNow) is not null, "network Chtimes fails");
        Check(fs.Remove(networkFile.AsPath()) is not null, "network Remove fails");
        Check(File.Exists(existing) && File.ReadAllText(existing) == "a" && !File.Exists(newFile), "network access leaves local files untouched");
    }

    private static void RemoveAndCacheLocation(string runDirectory)
    {
        FS fs = OsVfs.FS();
        string directory = Path.Combine(runDirectory, "remove");
        Directory.CreateDirectory(directory);
        string file = Path.Combine(directory, "file.ts");
        Check(fs.WriteFile(FileRoot(file), "x") is null, "Remove setup file");
        Check(fs.Remove(FileRoot(file).AsPath()) is null, "Remove deletes a file");
        Check(!File.Exists(file) && !fs.FileExists(FileRoot(file)), "removed file no longer exists");

        string readOnlyFile = Path.Combine(directory, "readonly.ts");
        Check(fs.WriteFile(FileRoot(readOnlyFile), "r") is null, "read-only setup file");
        File.SetAttributes(readOnlyFile, File.GetAttributes(readOnlyFile) | FileAttributes.ReadOnly);
        Check(fs.Remove(FileRoot(readOnlyFile).AsPath()) is null, "Remove deletes read-only file");
        Check(!File.Exists(readOnlyFile), "read-only file was removed");

        string emptyDirectory = Path.Combine(directory, "empty");
        Directory.CreateDirectory(emptyDirectory);
        Check(fs.Remove(DirRoot(emptyDirectory).AsPath()) is null, "Remove deletes an empty directory");
        Check(!Directory.Exists(emptyDirectory), "removed empty directory no longer exists");
        Check(fs.Remove(PathRoot(Path.Combine(directory, "missing"))) is null, "Remove missing path returns nil");
        Check(fs.Remove(default) is null, "Remove empty path returns nil");

        VerifyCacheLocation(runDirectory);
    }

    private static void VerifyCacheLocation(string runDirectory)
    {
        string cacheRoot = Path.Combine(runDirectory, "cache");
        string[] names = OperatingSystem.IsWindows()
            ? ["LocalAppData"]
            : OperatingSystem.IsMacOS() || OperatingSystem.IsIOS() || OperatingSystem.IsMacCatalyst()
                ? ["HOME"]
                : ["XDG_CACHE_HOME", "HOME"];
        var originals = names.ToDictionary(static name => name, Environment.GetEnvironmentVariable);
        try
        {
            foreach (string name in names)
            {
                Environment.SetEnvironmentVariable(name, null);
            }

            foreach (string name in names)
            {
                Environment.SetEnvironmentVariable(name, cacheRoot);
            }

            RootedDirectoryPath actual = TypeScriptCS.Vfs.OsVfs.OsVfs.GetGlobalTypingsCacheLocation();
            RootedDirectoryPath expected;
            if (OperatingSystem.IsWindows())
            {
                expected = TsPathApi.RootedDirectoryPathFromAbsolute(cacheRoot)
                    .ResolveDirectory("Microsoft/TypeScript")
                    .ResolveDirectory("7.1");
            }
            else if (OperatingSystem.IsMacOS() || OperatingSystem.IsIOS() || OperatingSystem.IsMacCatalyst())
            {
                expected = TsPathApi.RootedDirectoryPathFromAbsolute(cacheRoot)
                    .ResolveDirectory("Library/Caches")
                    .ResolveDirectory("typescript")
                    .ResolveDirectory("7.1");
            }
            else
            {
                expected = TsPathApi.RootedDirectoryPathFromAbsolute(cacheRoot)
                    .ResolveDirectory("typescript")
                    .ResolveDirectory("7.1");
            }

            Check(actual == expected, "global cache location uses host cache root");

            foreach (string name in names)
            {
                Environment.SetEnvironmentVariable(name, null);
            }

            Check(TypeScriptCS.Vfs.OsVfs.OsVfs.GetGlobalTypingsCacheLocation().AsString().Length == 0, "missing cache environment returns default");

            if (!OperatingSystem.IsWindows() && !OperatingSystem.IsMacOS() && !OperatingSystem.IsIOS() && !OperatingSystem.IsMacCatalyst())
            {
                Environment.SetEnvironmentVariable("XDG_CACHE_HOME", "relative");
                Check(TypeScriptCS.Vfs.OsVfs.OsVfs.GetGlobalTypingsCacheLocation().AsString().Length == 0, "relative XDG_CACHE_HOME is rejected");
            }
        }
        finally
        {
            foreach ((string name, string? value) in originals)
            {
                Environment.SetEnvironmentVariable(name, value);
            }
        }
    }

    private static void CreateDirectoryLink(string target, string link)
    {
        if (OperatingSystem.IsWindows())
        {
            var startInfo = new ProcessStartInfo("cmd.exe")
            {
                UseShellExecute = false,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                CreateNoWindow = true,
            };
            startInfo.ArgumentList.Add("/d");
            startInfo.ArgumentList.Add("/c");
            startInfo.ArgumentList.Add("mklink");
            startInfo.ArgumentList.Add("/J");
            startInfo.ArgumentList.Add(link);
            startInfo.ArgumentList.Add(target);
            using Process process = Process.Start(startInfo)!;
            string output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
            process.WaitForExit();
            Check(process.ExitCode == 0, $"create directory junction: {output.Trim()}");
            return;
        }

        Directory.CreateSymbolicLink(link, target);
    }

    private static bool TryCreateFileLink(string target, string link)
    {
        try
        {
            File.CreateSymbolicLink(link, target);
            return true;
        }
        catch (Exception exception) when (OperatingSystem.IsWindows() &&
                                          (exception is UnauthorizedAccessException or IOException))
        {
            Console.WriteLine("NOTE file symlink creation is unavailable on this Windows host");
            return false;
        }
    }

    private static RootedPath PathRoot(string nativePath) => TsPathApi.RootedPathFromAbsolute(nativePath);

    private static RootedFilePath FileRoot(string nativePath) => TsPathApi.RootedFilePathFromAbsolute(nativePath);

    private static RootedDirectoryPath DirRoot(string nativePath) => TsPathApi.RootedDirectoryPathFromAbsolute(nativePath);

    private static string ResolveScratchRoot(string[] args)
    {
        string? scratch = null;
        for (int index = 0; index < args.Length; index++)
        {
            if (args[index] == "--scratch" && index + 1 < args.Length)
            {
                scratch = args[++index];
            }
            else
            {
                throw new ArgumentException($"Unknown argument '{args[index]}'. Usage: [--scratch <directory>]");
            }
        }

        scratch ??= Path.Combine(Environment.CurrentDirectory, ".scratch", "osvfs");
        scratch = Path.GetFullPath(scratch);
        Directory.CreateDirectory(scratch);
        return scratch;
    }

    private static bool CloseEnough(DateTime actual, DateTime expected)
        => Math.Abs((actual - expected).TotalSeconds) <= 2;

    private static void Check(bool condition, string description)
    {
        _checks++;
        if (!condition)
        {
            throw new InvalidOperationException(description);
        }
    }
}
