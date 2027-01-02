// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/vfs/osvfs/os.go, os_test.go, realpath_test.go, helpers_test.go,
// and tsc/internal/vfs/internal/internal.go.
// Apache-2.0 modifications: real host-file-system verification for the
// TypeScriptCS OsVfs implementation using only a unique scratch directory,
// plus an offline Go osvfs differential oracle for read semantics.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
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
            VerificationOptions options = ResolveOptions(args);
            string scratchRoot = options.ScratchRoot;
            string runDirectory = Path.Combine(
                scratchRoot,
                $"run-{DateTime.UtcNow:yyyyMMdd-HHmmssfff}-{Environment.ProcessId}");
            Directory.CreateDirectory(runDirectory);
            Console.WriteLine($"Scratch: {runDirectory}");

            var tests = new (string Name, Action<string> Run)[]
            {
                ("FS singleton and case sensitivity", SingletonAndCaseSensitivity),
                ("ReadFile decoding, Go parity, sharing, and failures", run => ReadFileDecodingAndFailures(run, options.Upstream)),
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

    private static void ReadFileDecodingAndFailures(string runDirectory, string upstream)
    {
        FS fs = OsVfs.FS();
        string directory = Path.Combine(runDirectory, "read");
        Directory.CreateDirectory(directory);
        var fixtures = new List<ReadFixture>();

        void AddBytes(string id, string fileName, byte[] bytes, string? expected = null, string mode = "read")
        {
            string path = Path.Combine(directory, fileName);
            File.WriteAllBytes(path, bytes);
            fixtures.Add(new ReadFixture(id, path, mode, expected));
        }

        const string plainText = "const caf\u00E9 = 1;\n";
        AddBytes("plain-utf8", "plain.ts", Utf8.GetBytes(plainText), plainText);
        AddBytes("utf8-bom", "utf8-bom.ts", [0xEF, 0xBB, 0xBF, .. Utf8.GetBytes("bom-utf8")], "bom-utf8");
        AddBytes("utf8-bom-only", "utf8-bom-only.ts", [0xEF, 0xBB, 0xBF], string.Empty);
        AddBytes(
            "utf8-double-bom",
            "utf8-double-bom.ts",
            [0xEF, 0xBB, 0xBF, 0xEF, 0xBB, 0xBF, (byte)'x'],
            "\uFEFFx");
        AddBytes("utf8-truncated-bom", "utf8-truncated-bom.ts", [0xEF, 0xBB], "\uFFFD\uFFFD");
        AddBytes("utf8-single-ff", "utf8-single-ff.ts", [0xFF], "\uFFFD");
        AddBytes("utf8-invalid-truncated-e2", "utf8-invalid-truncated-e2.ts", [0xE2, 0x82], "\uFFFD\uFFFD");
        AddBytes("utf8-invalid-truncated-f0", "utf8-invalid-truncated-f0.ts", [0xF0, 0x9F, 0x98], "\uFFFD\uFFFD\uFFFD");
        AddBytes("utf8-invalid-overlong", "utf8-invalid-overlong.ts", [0xC0, 0x80], "\uFFFD\uFFFD");
        AddBytes("utf8-invalid-surrogate", "utf8-invalid-surrogate.ts", [0xED, 0xA0, 0x80], "\uFFFD\uFFFD\uFFFD");
        AddBytes("utf8-invalid-out-of-range", "utf8-invalid-out-of-range.ts", [0xF4, 0x90, 0x80, 0x80], "\uFFFD\uFFFD\uFFFD\uFFFD");
        AddBytes(
            "utf8-invalid-mixed",
            "utf8-invalid-mixed.ts",
            [0x61, 0xE2, 0x82, 0x62, 0xC3, 0xA9, 0xE2, 0x82, 0xAC],
            "a\uFFFD\uFFFDb\u00E9\u20AC");
        AddBytes(
            "utf8-bom-invalid",
            "utf8-bom-invalid.ts",
            [0xEF, 0xBB, 0xBF, 0x80, 0xE2, 0x82],
            "\uFFFD\uFFFD\uFFFD");
        string unicodeBoundaries = "A\0\u007F\u0080\u07FF\u0800\uD7FF\uE000\uFFFF\U00010000\U0010FFFF\U0001F600";
        AddBytes("utf8-valid-boundaries", "utf8-valid-boundaries.ts", Utf8.GetBytes(unicodeBoundaries), unicodeBoundaries);

        const string utf16Text = "hello \u4E2D \U0001F600";
        AddBytes("utf16le", "utf16le.ts", [0xFF, 0xFE, .. Encoding.Unicode.GetBytes(utf16Text)], utf16Text);
        AddBytes("utf16be", "utf16be.ts", [0xFE, 0xFF, .. Encoding.BigEndianUnicode.GetBytes(utf16Text)], utf16Text);
        AddBytes("utf16le-bom-only", "utf16le-bom-only.ts", [0xFF, 0xFE], string.Empty);
        AddBytes("utf16be-bom-only", "utf16be-bom-only.ts", [0xFE, 0xFF], string.Empty);
        AddBytes("utf16le-odd", "utf16le-odd.ts", [0xFF, 0xFE, (byte)'A', 0x00, 0x7F], "A");
        AddBytes("utf16le-odd-empty", "utf16le-odd-empty.ts", [0xFF, 0xFE, 0x7F], string.Empty);
        ushort[] surrogateUnits = [0xD800, 0x0041, 0xDC00, 0xD800, 0xD800, 0xDBFF, 0xDFFF, 0xDC00];
        const string surrogateText = "\uFFFDA\uFFFD\uFFFD\uFFFD\U0010FFFF\uFFFD";
        AddBytes("utf16le-surrogates", "utf16le-surrogates.ts", Utf16BomUnits(bigEndian: false, surrogateUnits), surrogateText);
        AddBytes("utf16be-surrogates", "utf16be-surrogates.ts", Utf16BomUnits(bigEndian: true, surrogateUnits), surrogateText);

        AddBytes("empty", "empty.ts", [], string.Empty);
        AddBytes("single-nul", "single-nul.ts", [0x00], "\0");
        foreach (int size in new[] { 512, 513, 4096 })
        {
            byte[] pattern = AsciiPattern(size);
            AddBytes($"size-{size.ToString(CultureInfo.InvariantCulture)}", $"size-{size.ToString(CultureInfo.InvariantCulture)}.ts", pattern, Encoding.ASCII.GetString(pattern));
        }

        const string sharedText = "shared caf\u00E9";
        AddBytes("shared-read", "shared-read.ts", Utf8.GetBytes(sharedText), sharedText, mode: "shared-read");

        string missing = Path.Combine(directory, "missing.ts");
        fixtures.Add(new ReadFixture("missing", missing, "read", null));
        string directoryFixture = Path.Combine(directory, "directory");
        Directory.CreateDirectory(directoryFixture);
        fixtures.Add(new ReadFixture("directory", directoryFixture, "read", null));

        OracleRequest[] requests = [.. fixtures.Select(static fixture =>
            new OracleRequest(fixture.Id, fixture.Path, fixture.Mode))];
        IReadOnlyDictionary<string, OracleResponse> oracle = RunGoOracle(runDirectory, upstream, requests);
        Check(oracle.Count == fixtures.Count, "Go oracle returned one response per read case");

        foreach (ReadFixture fixture in fixtures)
        {
            Check(oracle.TryGetValue(fixture.Id, out OracleResponse? expected), $"Go oracle response exists for {fixture.Id}");
            bool ok;
            string contents;
            if (fixture.Mode == "shared-read")
            {
                using var holder = new FileStream(
                    fixture.Path,
                    System.IO.FileMode.Open,
                    System.IO.FileAccess.ReadWrite,
                    System.IO.FileShare.ReadWrite,
                    bufferSize: 1);
                ok = fs.ReadFile(FileRoot(fixture.Path), out contents);
            }
            else
            {
                ok = fs.ReadFile(FileRoot(fixture.Path), out contents);
            }

            Check(ok == expected!.Ok, $"{fixture.Id}: success matches Go oracle");
            if (!ok)
            {
                Check(contents.Length == 0, $"{fixture.Id}: failed read returns empty content");
                continue;
            }

            Check(StringCodeUnits(contents) == expected.Units, $"{fixture.Id}: UTF-16 code units match Go oracle");
            if (fixture.Expected is not null)
            {
                Check(contents == fixture.Expected, $"{fixture.Id}: expected decoded content");
            }
        }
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

    private static IReadOnlyDictionary<string, OracleResponse> RunGoOracle(
        string runDirectory,
        string upstream,
        IReadOnlyList<OracleRequest> requests)
    {
        string oracleSource = Path.Combine(AppContext.BaseDirectory, "oracle", "main.go");
        if (!File.Exists(oracleSource))
        {
            oracleSource = Path.Combine(Environment.CurrentDirectory, "eng", "verify", "osvfs", "oracle", "main.go");
        }

        if (!File.Exists(oracleSource))
        {
            throw new FileNotFoundException("Go oracle source was not found.", oracleSource);
        }

        string tscRoot = Path.GetFullPath(Path.Combine(upstream, ".."));
        string goSum = Path.Combine(tscRoot, "go.sum");
        if (!File.Exists(goSum))
        {
            throw new FileNotFoundException("Upstream go.sum was not found.", goSum);
        }

        string moduleDirectory = Path.Combine(runDirectory, "go-oracle");
        Directory.CreateDirectory(moduleDirectory);
        File.Copy(oracleSource, Path.Combine(moduleDirectory, "main.go"), overwrite: true);
        File.Copy(goSum, Path.Combine(moduleDirectory, "go.sum"), overwrite: true);

        string replacePath = tscRoot.Replace('\\', '/');
        string goMod =
            "module github.com/microsoft/TypeScript/tsc/verify/osvfs/oracle\n\n" +
            "go 1.27\n\n" +
            "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
            "replace github.com/microsoft/TypeScript/tsc => " + QuoteGoModPath(replacePath) + "\n";
        File.WriteAllText(Path.Combine(moduleDirectory, "go.mod"), goMod, new UTF8Encoding(false));

        var startInfo = new ProcessStartInfo
        {
            FileName = ResolveGoExecutable(),
            WorkingDirectory = moduleDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Utf8,
            StandardErrorEncoding = Utf8,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        startInfo.ArgumentList.Add("run");
        startInfo.ArgumentList.Add("-mod=mod");
        startInfo.ArgumentList.Add(".");
        startInfo.Environment["GOTOOLCHAIN"] = "go1.27.4";
        startInfo.Environment["GOWORK"] = "off";
        startInfo.Environment["GOPROXY"] = "off";
        startInfo.Environment["GOSUMDB"] = "off";
        startInfo.Environment["GOFLAGS"] = string.Empty;

        using var process = new Process { StartInfo = startInfo };
        if (!process.Start())
        {
            throw new InvalidOperationException("Unable to start the Go read oracle.");
        }

        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = process.StandardError.ReadToEndAsync();
        using (var writer = new StreamWriter(process.StandardInput.BaseStream, Utf8))
        {
            writer.Write(JsonSerializer.Serialize(requests, OsVfsJsonContext.Default.OracleRequestArray));
        }

        if (!process.WaitForExit(60_000))
        {
            process.Kill(entireProcessTree: true);
            process.WaitForExit();
            throw new TimeoutException("The Go read oracle exceeded 60 seconds.");
        }

        process.WaitForExit();
        string stdout = stdoutTask.GetAwaiter().GetResult();
        string stderr = stderrTask.GetAwaiter().GetResult();
        if (process.ExitCode != 0)
        {
            string detail = stderr.Trim();
            if (detail.Length > 2000)
            {
                detail = detail[..2000];
            }

            throw new InvalidOperationException(
                $"Go read oracle exited with code {process.ExitCode}:{Environment.NewLine}{detail}");
        }

        OracleResponse[]? responses = JsonSerializer.Deserialize(stdout, OsVfsJsonContext.Default.OracleResponseArray);
        if (responses is null)
        {
            throw new InvalidDataException("Go read oracle returned no response array.");
        }

        var byId = new Dictionary<string, OracleResponse>(StringComparer.Ordinal);
        foreach (OracleResponse response in responses)
        {
            if (!byId.TryAdd(response.Id, response))
            {
                throw new InvalidDataException($"Go read oracle returned duplicate id '{response.Id}'.");
            }
        }

        foreach (OracleRequest request in requests)
        {
            if (!byId.ContainsKey(request.Id))
            {
                throw new InvalidDataException($"Go read oracle omitted id '{request.Id}'.");
            }
        }

        return byId;
    }

    private static string ResolveGoExecutable()
    {
        if (Environment.GetEnvironmentVariable("TSCS_GO1274") is { Length: > 0 } configured)
        {
            return configured;
        }

        string? moduleCache = Environment.GetEnvironmentVariable("GOMODCACHE");
        if (string.IsNullOrWhiteSpace(moduleCache))
        {
            string? goPath = Environment.GetEnvironmentVariable("GOPATH");
            moduleCache = !string.IsNullOrWhiteSpace(goPath)
                ? Path.Combine(goPath, "pkg", "mod")
                : Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    "go",
                    "pkg",
                    "mod");
        }

        string architecture = RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 => "amd64",
            Architecture.X86 => "386",
            Architecture.Arm64 => "arm64",
            _ => RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant(),
        };
        string platform = (OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsLinux() ? "linux" : "darwin") +
            "-" + architecture;
        string executable = OperatingSystem.IsWindows() ? "go.exe" : "go";
        string cached = Path.Combine(
            moduleCache,
            "golang.org",
            "toolchain@v0.0.1-go1.27.4." + platform,
            "bin",
            executable);
        return File.Exists(cached) ? cached : "go";
    }

    private static string QuoteGoModPath(string path)
    {
        var builder = new StringBuilder(path.Length + 2);
        builder.Append('"');
        foreach (char character in path)
        {
            if (character is '\\' or '"')
            {
                builder.Append('\\');
            }

            builder.Append(character);
        }

        builder.Append('"');
        return builder.ToString();
    }

    private static byte[] Utf16BomUnits(bool bigEndian, params ushort[] units)
    {
        byte[] bytes = new byte[2 + (units.Length * 2)];
        bytes[0] = bigEndian ? (byte)0xFE : (byte)0xFF;
        bytes[1] = bigEndian ? (byte)0xFF : (byte)0xFE;
        for (int index = 0; index < units.Length; index++)
        {
            ushort unit = units[index];
            int offset = 2 + (index * 2);
            bytes[offset] = bigEndian ? (byte)(unit >> 8) : (byte)unit;
            bytes[offset + 1] = bigEndian ? (byte)unit : (byte)(unit >> 8);
        }

        return bytes;
    }

    private static byte[] AsciiPattern(int length)
    {
        byte[] bytes = new byte[length];
        for (int index = 0; index < bytes.Length; index++)
        {
            bytes[index] = (byte)('a' + (index % 26));
        }

        return bytes;
    }

    private static string StringCodeUnits(string value)
    {
        var builder = new StringBuilder(value.Length * 4);
        foreach (char character in value)
        {
            builder.Append(((int)character).ToString("X4", CultureInfo.InvariantCulture));
        }

        return builder.ToString();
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

    private static VerificationOptions ResolveOptions(string[] args)
    {
        string? scratch = null;
        string? upstream = null;
        for (int index = 0; index < args.Length; index++)
        {
            switch (args[index])
            {
                case "--scratch":
                    scratch = NextOptionValue(args, ref index);
                    break;
                case "--upstream":
                    upstream = NextOptionValue(args, ref index);
                    break;
                default:
                    throw new ArgumentException(
                        $"Unknown argument '{args[index]}'. Usage: [--scratch <directory>] [--upstream <tsc/internal>]");
            }
        }

        scratch ??= Path.Combine(Environment.CurrentDirectory, ".scratch", "osvfs");
        scratch = Path.GetFullPath(scratch);
        Directory.CreateDirectory(scratch);

        string? configuredUpstream = upstream ?? Environment.GetEnvironmentVariable("UPSTREAM_TSC_ROOT");
        configuredUpstream ??= Path.Combine(
            Environment.CurrentDirectory,
            ".reference",
            "TypeScript",
            "tsc",
            "internal");
        string resolvedUpstream = ValidateUpstream(configuredUpstream);
        return new VerificationOptions(scratch, resolvedUpstream);
    }

    private static string NextOptionValue(string[] args, ref int index)
    {
        if (index + 1 >= args.Length || string.IsNullOrWhiteSpace(args[index + 1]))
        {
            throw new ArgumentException($"Missing value for '{args[index]}'.");
        }

        return args[++index];
    }

    private static string ValidateUpstream(string configured)
    {
        string fullPath = Path.GetFullPath(configured);
        string[] candidates =
        [
            fullPath,
            Path.Combine(fullPath, "internal"),
            Path.Combine(fullPath, "tsc", "internal"),
        ];
        foreach (string candidate in candidates)
        {
            if (File.Exists(Path.Combine(candidate, "vfs", "osvfs", "os.go")) &&
                File.Exists(Path.Combine(candidate, "vfs", "internal", "internal.go")) &&
                File.Exists(Path.Combine(candidate, "..", "go.mod")))
            {
                return Path.GetFullPath(candidate);
            }
        }

        throw new DirectoryNotFoundException(
            "Upstream TypeScript v7.1.2 internal directory was not found: " + fullPath);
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

    private sealed record VerificationOptions(string ScratchRoot, string Upstream);

    private sealed record ReadFixture(string Id, string Path, string Mode, string? Expected);

    internal sealed record OracleRequest(
        [property: JsonPropertyName("id")] string Id,
        [property: JsonPropertyName("path")] string Path,
        [property: JsonPropertyName("mode")] string Mode);

    internal sealed record OracleResponse(
        [property: JsonPropertyName("id")] string Id,
        [property: JsonPropertyName("ok")] bool Ok,
        [property: JsonPropertyName("units")] string Units,
        [property: JsonPropertyName("error")] string? Error);
}

[JsonSerializable(typeof(Program.OracleRequest[]))]
[JsonSerializable(typeof(Program.OracleResponse[]))]
internal sealed partial class OsVfsJsonContext : JsonSerializerContext
{
}
