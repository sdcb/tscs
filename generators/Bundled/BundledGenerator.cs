#:property TargetFramework=net11.0
#:property Nullable=enable

// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/bundled/generate.go.
// Apache-2.0 modifications: C#/.NET file-based generator; adds deterministic
// JSON manifest and SHA-256 metadata, a read-only --check mode, and an explicit
// --import-from mode for synchronizing the upstream bundled resource directory.

using System.Security.Cryptography;
using System.Text;

return BundledGenerator.Run(args);

internal static class BundledGenerator
{
    private const string SourceRepository = "microsoft/TypeScript";
    private const string SourceVersion = "7.1.2";
    private const string SourceCommit = "715a8bf8d11b6ffac48be74167ea8caefa09e7a7";
    private const string SourceBundledDirectory = "tsc/internal/bundled";
    private const string LibsDirectoryName = "libs";
    private const string CopyrightNoticeFileName = "CopyrightNotice.txt";
    private const string LicenseFileName = "LICENSE.txt";
    private const string NoticeFileName = "NOTICE.txt";
    private const string ManifestFileName = "bundled-manifest.json";
    private const string HashesFileName = "bundled.sha256";
    private const string LibNamesFileName = "LibNames.Generated.cs";
    private const string ManifestCodeFileName = "BundledManifest.Generated.cs";
    private const string ResourcePrefix = "TypeScriptCS.Core.Bundled.libs.";

    private static readonly string[] KnownGeneratedFiles =
    [
        LibNamesFileName,
        ManifestCodeFileName,
        ManifestFileName,
        HashesFileName,
    ];

    internal static int Run(string[] args)
    {
        try
        {
            var options = ParseOptions(args);
            if (options.ShowHelp)
            {
                PrintUsage();
                return 0;
            }

            var repositoryRoot = options.RepositoryRoot is null
                ? FindRepositoryRoot(Environment.CurrentDirectory)
                : Path.GetFullPath(options.RepositoryRoot);
            var bundledDirectory = Path.Combine(repositoryRoot, "src", "TypeScriptCS.Core", "Bundled");

            if (options.ImportFrom is not null)
            {
                ImportResources(Path.GetFullPath(options.ImportFrom), bundledDirectory);
            }

            var snapshot = ReadSnapshot(bundledDirectory);
            var outputs = RenderOutputs(snapshot);

            return options.Check
                ? CheckOutputs(bundledDirectory, outputs)
                : WriteOutputs(bundledDirectory, outputs);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"bundled generator: {ex.Message}");
            return 1;
        }
    }

    private static GeneratorOptions ParseOptions(string[] args)
    {
        string? repositoryRoot = null;
        string? importFrom = null;
        var check = false;
        var showHelp = false;

        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--check":
                    check = true;
                    break;
                case "--help" or "-h":
                    showHelp = true;
                    break;
                case "--root":
                    repositoryRoot = RequireValue(args, ref i, "--root");
                    break;
                case "--import-from":
                    importFrom = RequireValue(args, ref i, "--import-from");
                    break;
                default:
                    throw new ArgumentException($"unknown argument: {args[i]}");
            }
        }

        if (check && importFrom is not null)
        {
            throw new ArgumentException("--check and --import-from cannot be combined");
        }

        return new GeneratorOptions(repositoryRoot, importFrom, check, showHelp);
    }

    private static string RequireValue(string[] args, ref int index, string option)
    {
        if (++index >= args.Length || string.IsNullOrEmpty(args[index]))
        {
            throw new ArgumentException($"{option} requires a path");
        }

        return args[index];
    }

    private static void PrintUsage()
    {
        Console.WriteLine("Usage: dotnet run generators/Bundled/BundledGenerator.cs -- [options]");
        Console.WriteLine("  --check              Verify generated files without writing them.");
        Console.WriteLine("  --root <path>        Use the repository rooted at <path>.");
        Console.WriteLine("  --import-from <dir>  Copy upstream internal/bundled resources, then generate.");
    }

    private static string FindRepositoryRoot(string startDirectory)
    {
        for (var directory = new DirectoryInfo(Path.GetFullPath(startDirectory));
             directory is not null;
             directory = directory.Parent)
        {
            var marker = Path.Combine(directory.FullName, ".git");
            if (Directory.Exists(marker) || File.Exists(marker))
            {
                return directory.FullName;
            }
        }

        throw new DirectoryNotFoundException($"could not find a repository root above {startDirectory}");
    }

    private static void ImportResources(string sourceBundledDirectory, string targetBundledDirectory)
    {
        var licenseDirectory = FindLicenseDirectory(sourceBundledDirectory);
        var licenseBytes = File.ReadAllBytes(Path.Combine(licenseDirectory, LicenseFileName));
        var noticeBytes = File.ReadAllBytes(Path.Combine(licenseDirectory, NoticeFileName));
        var source = ReadSnapshot(sourceBundledDirectory, licenseBytes, noticeBytes);

        var targetLibsDirectory = Path.Combine(targetBundledDirectory, LibsDirectoryName);
        Directory.CreateDirectory(targetLibsDirectory);

        var expectedNames = source.Libs.Select(static lib => lib.Name).ToHashSet(StringComparer.Ordinal);
        foreach (var existing in Directory.EnumerateFileSystemEntries(targetLibsDirectory))
        {
            var name = Path.GetFileName(existing);
            if (!expectedNames.Contains(name))
            {
                if (Directory.Exists(existing))
                {
                    throw new IOException($"unexpected directory in {targetLibsDirectory}: {name}");
                }

                File.Delete(existing);
            }
        }

        WriteBytesIfChanged(Path.Combine(targetBundledDirectory, CopyrightNoticeFileName), source.CopyrightNoticeBytes);
        WriteBytesIfChanged(Path.Combine(targetBundledDirectory, LicenseFileName), licenseBytes);
        WriteBytesIfChanged(Path.Combine(targetBundledDirectory, NoticeFileName), noticeBytes);
        foreach (var lib in source.Libs)
        {
            WriteBytesIfChanged(Path.Combine(targetLibsDirectory, lib.Name), lib.Bytes);
        }
    }

    private static string FindLicenseDirectory(string sourceBundledDirectory)
    {
        for (var directory = new DirectoryInfo(sourceBundledDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, LicenseFileName)) &&
                File.Exists(Path.Combine(directory.FullName, NoticeFileName)))
            {
                return directory.FullName;
            }
        }

        throw new FileNotFoundException(
            $"could not find {LicenseFileName} and {NoticeFileName} above {sourceBundledDirectory}");
    }

    private static SourceSnapshot ReadSnapshot(
        string bundledDirectory,
        byte[]? licenseBytes = null,
        byte[]? noticeBytes = null)
    {
        var libsDirectory = Path.Combine(bundledDirectory, LibsDirectoryName);
        if (!Directory.Exists(libsDirectory))
        {
            throw new DirectoryNotFoundException($"failed to read {libsDirectory}");
        }

        var copyrightBytes = ReadRequiredFile(Path.Combine(bundledDirectory, CopyrightNoticeFileName));
        licenseBytes ??= ReadRequiredFile(Path.Combine(bundledDirectory, LicenseFileName));
        noticeBytes ??= ReadRequiredFile(Path.Combine(bundledDirectory, NoticeFileName));
        var header = BuildCopyrightHeader(copyrightBytes, CopyrightNoticeFileName);

        var entries = new DirectoryInfo(libsDirectory)
            .EnumerateFileSystemInfos()
            .OrderBy(static entry => entry.Name, Utf8StringComparer.Instance)
            .ToArray();

        var libs = new List<LibSnapshot>(entries.Length);
        foreach (var entry in entries)
        {
            var name = entry.Name;
            if (entry is DirectoryInfo || !name.StartsWith("lib.", StringComparison.Ordinal) ||
                !name.EndsWith(".d.ts", StringComparison.Ordinal))
            {
                throw new InvalidDataException($"unexpected entry in {LibsDirectoryName}: {name}");
            }

            var bytes = ReadRequiredFile(entry.FullName);
            if (!bytes.AsSpan().StartsWith(header))
            {
                throw new InvalidDataException(
                    $"{LibsDirectoryName}/{name} must start with {CopyrightNoticeFileName}");
            }

            libs.Add(new LibSnapshot(name, bytes, Sha256(bytes)));
        }

        return new SourceSnapshot(
            copyrightBytes,
            licenseBytes,
            noticeBytes,
            libs);
    }

    private static byte[] ReadRequiredFile(string path)
    {
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"failed to read {path}", path);
        }

        return File.ReadAllBytes(path);
    }

    private static byte[] BuildCopyrightHeader(byte[] copyrightBytes, string copyrightFileName)
    {
        var trimmedLength = copyrightBytes.Length;
        while (trimmedLength > 0 && copyrightBytes[trimmedLength - 1] == (byte)'\n')
        {
            trimmedLength--;
        }

        var header = new byte[trimmedLength + 2];
        Buffer.BlockCopy(copyrightBytes, 0, header, 0, trimmedLength);
        header[trimmedLength] = (byte)'\n';
        header[trimmedLength + 1] = (byte)'\n';
        return header;
    }

    private static Dictionary<string, byte[]> RenderOutputs(SourceSnapshot snapshot)
    {
        var manifestJson = RenderManifestJson(snapshot);
        var outputs = new Dictionary<string, byte[]>(StringComparer.Ordinal)
        {
            [LibNamesFileName] = Utf8NoBom.GetBytes(RenderLibNamesCode(snapshot)),
            [ManifestCodeFileName] = Utf8NoBom.GetBytes(RenderManifestCode(snapshot)),
            [ManifestFileName] = manifestJson,
        };

        var hashInputs = new Dictionary<string, byte[]>(StringComparer.Ordinal)
        {
            [CopyrightNoticeFileName] = snapshot.CopyrightNoticeBytes,
            [LicenseFileName] = snapshot.LicenseBytes,
            [NoticeFileName] = snapshot.NoticeBytes,
            [ManifestFileName] = manifestJson,
        };
        foreach (var lib in snapshot.Libs)
        {
            hashInputs[$"{LibsDirectoryName}/{lib.Name}"] = lib.Bytes;
        }

        outputs[HashesFileName] = Utf8NoBom.GetBytes(RenderHashes(hashInputs));
        return outputs;
    }

    private static string RenderLibNamesCode(SourceSnapshot snapshot)
    {
        var code = new StringBuilder();
        AppendGeneratedHeader(code, "tsc/internal/bundled/libs_generated.go");
        code.Append("\nusing System.Collections.ObjectModel;\n\n");
        code.Append("namespace TypeScriptCS.Core.Bundled;\n\n");
        code.Append("internal static partial class BundledManifest\n{\n");
        code.Append("    /// <summary>All bundled lib files, sorted by ordinal file name.</summary>\n");
        code.Append("    internal static ReadOnlyCollection<string> LibNames { get; } = Array.AsReadOnly(new string[]\n    {\n");
        foreach (var lib in snapshot.Libs)
        {
            code.Append("        \"");
            code.Append(EscapeCSharpString(lib.Name));
            code.Append("\",\n");
        }

        code.Append("    });\n}\n");
        return code.ToString();
    }

    private static string RenderManifestCode(SourceSnapshot snapshot)
    {
        var code = new StringBuilder();
        AppendGeneratedHeader(code, "tsc/internal/bundled/generate.go and tsc/internal/bundled/embed_generated.go");
        code.Append("\nusing System.Collections.Frozen;\n");
        code.Append("using System.Collections.ObjectModel;\n\n");
        code.Append("namespace TypeScriptCS.Core.Bundled;\n\n");
        code.Append("internal static partial class BundledManifest\n{\n");
        code.Append($"    internal const string SourceVersion = \"{SourceVersion}\";\n");
        code.Append($"    internal const string SourceCommit = \"{SourceCommit}\";\n");
        code.Append($"    internal const string ResourcePrefix = \"{ResourcePrefix}\";\n");
        code.Append($"    internal const string CopyrightNoticeResourceName = \"TypeScriptCS.Core.Bundled.{CopyrightNoticeFileName}\";\n");
        code.Append($"    internal const string LicenseResourceName = \"TypeScriptCS.Core.Bundled.{LicenseFileName}\";\n");
        code.Append($"    internal const string NoticeResourceName = \"TypeScriptCS.Core.Bundled.{NoticeFileName}\";\n");
        code.Append($"    internal const string ManifestResourceName = \"TypeScriptCS.Core.Bundled.{ManifestFileName}\";\n");
        code.Append($"    internal const string HashesResourceName = \"TypeScriptCS.Core.Bundled.{HashesFileName}\";\n");
        code.Append($"    internal const int CopyrightNoticeByteLength = {snapshot.CopyrightNoticeBytes.Length};\n");
        code.Append($"    internal const string CopyrightNoticeSha256 = \"{Sha256(snapshot.CopyrightNoticeBytes)}\";\n");
        code.Append($"    internal const int LicenseByteLength = {snapshot.LicenseBytes.Length};\n");
        code.Append($"    internal const string LicenseSha256 = \"{Sha256(snapshot.LicenseBytes)}\";\n");
        code.Append($"    internal const int NoticeByteLength = {snapshot.NoticeBytes.Length};\n");
        code.Append($"    internal const string NoticeSha256 = \"{Sha256(snapshot.NoticeBytes)}\";\n");
        code.Append("\n    /// <summary>Metadata for every original bundled declaration file.</summary>\n");
        code.Append("    internal static ReadOnlyCollection<BundledLibFile> Files { get; } = Array.AsReadOnly(new BundledLibFile[]\n    {\n");
        foreach (var lib in snapshot.Libs)
        {
            var relativePath = $"{LibsDirectoryName}/{lib.Name}";
            var resourceName = ResourcePrefix + lib.Name;
            code.Append("        new(\"");
            code.Append(EscapeCSharpString(lib.Name));
            code.Append("\", \"");
            code.Append(EscapeCSharpString(relativePath));
            code.Append("\", \"");
            code.Append(EscapeCSharpString(resourceName));
            code.Append($"\", {lib.Bytes.Length}, \"{lib.Sha256}\"),\n");
        }

        code.Append("    });\n\n");
        code.Append("    internal static FrozenDictionary<string, BundledLibFile> FilesByName { get; } =\n");
        code.Append("        Files.ToFrozenDictionary(static file => file.Name, StringComparer.Ordinal);\n");
        code.Append("}\n");
        return code.ToString();
    }

    private static void AppendGeneratedHeader(StringBuilder code, string upstreamFile)
    {
        code.Append("// Code generated by generators/Bundled/BundledGenerator.cs; DO NOT EDIT.\n");
        code.Append($"// Source: {SourceRepository} v{SourceVersion} ({SourceCommit}), {upstreamFile}.\n");
        code.Append("// Apache-2.0 modifications: deterministic C# manifest for the .NET port.\n");
    }

    private static byte[] RenderManifestJson(SourceSnapshot snapshot)
    {
        var json = new StringBuilder();
        json.Append("{\n");
        json.Append("  \"schemaVersion\": 1,\n");
        json.Append("  \"source\": {\n");
        json.Append($"    \"repository\": {JsonString(SourceRepository)},\n");
        json.Append($"    \"version\": {JsonString(SourceVersion)},\n");
        json.Append($"    \"commit\": {JsonString(SourceCommit)},\n");
        json.Append($"    \"bundledDirectory\": {JsonString(SourceBundledDirectory)}\n");
        json.Append("  },\n");
        json.Append($"  \"libCount\": {snapshot.Libs.Count},\n");
        json.Append("  \"libs\": [\n");
        for (var i = 0; i < snapshot.Libs.Count; i++)
        {
            var lib = snapshot.Libs[i];
            var relativePath = $"{LibsDirectoryName}/{lib.Name}";
            json.Append("    {\n");
            json.Append($"      \"name\": {JsonString(lib.Name)},\n");
            json.Append($"      \"relativePath\": {JsonString(relativePath)},\n");
            json.Append($"      \"resourceName\": {JsonString(ResourcePrefix + lib.Name)},\n");
            json.Append($"      \"byteLength\": {lib.Bytes.Length},\n");
            json.Append($"      \"sha256\": \"{lib.Sha256}\"\n");
            json.Append(i + 1 == snapshot.Libs.Count ? "    }\n" : "    },\n");
        }

        json.Append("  ],\n");
        json.Append("  \"legal\": [\n");
        AppendLegalJson(json, CopyrightNoticeFileName, snapshot.CopyrightNoticeBytes, comma: true);
        AppendLegalJson(json, LicenseFileName, snapshot.LicenseBytes, comma: true);
        AppendLegalJson(json, NoticeFileName, snapshot.NoticeBytes, comma: false);
        json.Append("  ]\n");
        json.Append("}\n");
        return Utf8NoBom.GetBytes(json.ToString());
    }

    private static void AppendLegalJson(StringBuilder json, string name, byte[] bytes, bool comma)
    {
        json.Append("    {\n");
        json.Append($"      \"name\": {JsonString(name)},\n");
        json.Append($"      \"byteLength\": {bytes.Length},\n");
        json.Append($"      \"sha256\": \"{Sha256(bytes)}\"\n");
        json.Append(comma ? "    },\n" : "    }\n");
    }

    private static string RenderHashes(Dictionary<string, byte[]> inputs)
    {
        var hashes = new StringBuilder();
        foreach (var relativePath in inputs.Keys.OrderBy(static path => path, Utf8StringComparer.Instance))
        {
            hashes.Append(Sha256(inputs[relativePath]));
            hashes.Append("  ");
            hashes.Append(relativePath);
            hashes.Append('\n');
        }

        return hashes.ToString();
    }

    private static int WriteOutputs(string bundledDirectory, Dictionary<string, byte[]> outputs)
    {
        Directory.CreateDirectory(bundledDirectory);
        foreach (var name in KnownGeneratedFiles)
        {
            WriteBytesIfChanged(Path.Combine(bundledDirectory, name), outputs[name]);
        }

        return 0;
    }

    private static int WriteBytesIfChanged(string path, byte[] contents)
    {
        if (File.Exists(path))
        {
            var existing = File.ReadAllBytes(path);
            if (existing.AsSpan().SequenceEqual(contents))
            {
                return 0;
            }
        }

        File.WriteAllBytes(path, contents);
        return 1;
    }

    private static int CheckOutputs(string bundledDirectory, Dictionary<string, byte[]> outputs)
    {
        var differences = new List<string>();
        foreach (var name in KnownGeneratedFiles)
        {
            var path = Path.Combine(bundledDirectory, name);
            if (!File.Exists(path))
            {
                differences.Add($"missing: {name}");
            }
            else if (!File.ReadAllBytes(path).AsSpan().SequenceEqual(outputs[name]))
            {
                differences.Add($"out of date: {name}");
            }
        }

        foreach (var difference in differences)
        {
            Console.Error.WriteLine($"bundled generator: {difference}");
        }

        return differences.Count == 0 ? 0 : 1;
    }

    private static string JsonString(string value)
    {
        var escaped = new StringBuilder(value.Length + 2);
        escaped.Append('"');
        foreach (var ch in value)
        {
            switch (ch)
            {
                case '\\': escaped.Append("\\\\"); break;
                case '"': escaped.Append("\\\""); break;
                case '\b': escaped.Append("\\b"); break;
                case '\f': escaped.Append("\\f"); break;
                case '\n': escaped.Append("\\n"); break;
                case '\r': escaped.Append("\\r"); break;
                case '\t': escaped.Append("\\t"); break;
                default:
                    if (ch < ' ')
                    {
                        escaped.Append($"\\u{(int)ch:x4}");
                    }
                    else
                    {
                        escaped.Append(ch);
                    }
                    break;
            }
        }

        escaped.Append('"');
        return escaped.ToString();
    }

    private static string EscapeCSharpString(string value)
    {
        var escaped = new StringBuilder(value.Length);
        foreach (var ch in value)
        {
            switch (ch)
            {
                case '\\': escaped.Append("\\\\"); break;
                case '"': escaped.Append("\\\""); break;
                case '\r': escaped.Append("\\r"); break;
                case '\n': escaped.Append("\\n"); break;
                case '\t': escaped.Append("\\t"); break;
                default:
                    if (char.IsControl(ch))
                    {
                        escaped.Append($"\\u{(int)ch:x4}");
                    }
                    else
                    {
                        escaped.Append(ch);
                    }
                    break;
            }
        }

        return escaped.ToString();
    }

    private static string Sha256(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private sealed class Utf8StringComparer : IComparer<string>
    {
        internal static Utf8StringComparer Instance { get; } = new();

        public int Compare(string? x, string? y)
        {
            if (ReferenceEquals(x, y))
            {
                return 0;
            }

            if (x is null)
            {
                return -1;
            }

            if (y is null)
            {
                return 1;
            }

            return Utf8NoBom.GetBytes(x).AsSpan().SequenceCompareTo(Utf8NoBom.GetBytes(y));
        }
    }

    private sealed record GeneratorOptions(
        string? RepositoryRoot,
        string? ImportFrom,
        bool Check,
        bool ShowHelp);

    private sealed record LibSnapshot(string Name, byte[] Bytes, string Sha256);

    private sealed record SourceSnapshot(
        byte[] CopyrightNoticeBytes,
        byte[] LicenseBytes,
        byte[] NoticeBytes,
        IReadOnlyList<LibSnapshot> Libs);
}
