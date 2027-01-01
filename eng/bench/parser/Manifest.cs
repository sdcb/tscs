// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream paths: .reference/TypeScript/tsc/internal/core/scriptkind.go and
// .reference/TypeScript/tsc/internal/parser/parser.go.
// Apache-2.0 modifications: original locked-corpus manifest validation and parse
// option preparation for the C# parser benchmark.

using System.Security.Cryptography;
using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Scanner;
using TypeScriptCS.TsPath;

namespace ParserBenchmark;

internal sealed class ManifestEntry
{
    public int Id { get; init; }
    public string Corpus { get; init; } = string.Empty;
    public string Path { get; init; } = string.Empty;
    public string Sha256 { get; init; } = string.Empty;
    public byte[] Bytes { get; init; } = [];
}

internal static class InputManifest
{
    public const int ExpectedVueInputs = 125;
    public const int ExpectedHonoInputs = 157;
    public const int ExpectedAllInputs = ExpectedVueInputs + ExpectedHonoInputs;

    public static List<ManifestEntry> LoadAndValidate(string manifestDirectory, string vueRoot, string honoRoot)
    {
        string manifestRoot = System.IO.Path.GetFullPath(manifestDirectory);
        List<ManifestEntry> entries = [];
        LoadManifest(entries, "vue", vueRoot, System.IO.Path.Combine(manifestRoot, "vue.sha256"), 1, ExpectedVueInputs);
        LoadManifest(entries, "hono", honoRoot, System.IO.Path.Combine(manifestRoot, "hono.sha256"), 1 + ExpectedVueInputs, ExpectedHonoInputs);
        if (entries.Count != ExpectedAllInputs)
        {
            throw new InvalidDataException($"Locked corpus has {entries.Count} inputs, expected {ExpectedAllInputs}.");
        }

        return entries;
    }

    private static void LoadManifest(
        List<ManifestEntry> destination,
        string corpus,
        string root,
        string manifestPath,
        int firstId,
        int expectedCount)
    {
        string rootFullPath = System.IO.Path.GetFullPath(root);
        if (!Directory.Exists(rootFullPath))
        {
            throw new DirectoryNotFoundException($"{corpus} root is not a readable directory: {rootFullPath}");
        }

        string text = File.ReadAllText(manifestPath, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        if (text.EndsWith('\n'))
        {
            text = text[..^1];
        }

        if (text.Length == 0)
        {
            throw new InvalidDataException($"{corpus} manifest is empty.");
        }

        string[] lines = text.Split('\n');
        if (lines.Length != expectedCount)
        {
            throw new InvalidDataException($"{corpus} manifest has {lines.Length} entries, expected {expectedCount}.");
        }

        HashSet<string> seen = new(StringComparer.Ordinal);
        for (int index = 0; index < lines.Length; index++)
        {
            string line = lines[index].TrimEnd('\r');
            if (line.Length < 67 || line[64] != ' ' || line[65] != ' ')
            {
                throw new InvalidDataException($"{corpus} manifest line {index + 1} is malformed.");
            }

            string expectedHash = line[..64];
            if (!IsLowerHex64(expectedHash))
            {
                throw new InvalidDataException($"{corpus} manifest line {index + 1} has an invalid SHA-256 digest.");
            }

            string relativePath = line[66..];
            if (!IsSafeRelativePath(relativePath))
            {
                throw new InvalidDataException($"{corpus} manifest line {index + 1} has an unsafe relative path.");
            }

            if (!seen.Add(relativePath))
            {
                throw new InvalidDataException($"{corpus} manifest line {index + 1} duplicates {relativePath}.");
            }

            string fullPath = RootedFullPath(rootFullPath, relativePath);
            byte[] bytes = File.ReadAllBytes(fullPath);
            string actualHash = ComputeSha256Hex(bytes);
            if (!string.Equals(actualHash, expectedHash, StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    $"Locked input digest mismatch for {corpus}/{relativePath}: expected {expectedHash}, got {actualHash}.");
            }

            destination.Add(new ManifestEntry
            {
                Id = firstId + index,
                Corpus = corpus,
                Path = relativePath,
                Sha256 = expectedHash,
                Bytes = bytes,
            });
        }
    }

    public static bool IsLowerHex64(string value)
    {
        if (value.Length != 64)
        {
            return false;
        }

        foreach (char character in value)
        {
            if (!((character >= '0' && character <= '9') || (character >= 'a' && character <= 'f')))
            {
                return false;
            }
        }

        return true;
    }

    public static bool IsSafeRelativePath(string value)
    {
        if (value.Length == 0 || value[0] == '/' || value.Contains('\\') || value.Contains('\0'))
        {
            return false;
        }

        foreach (string segment in value.Split('/'))
        {
            if (segment.Length == 0 || segment == "." || segment == "..")
            {
                return false;
            }
        }

        return true;
    }

    public static string RootedFullPath(string root, string relativePosixPath)
    {
        if (!IsSafeRelativePath(relativePosixPath))
        {
            throw new InvalidDataException($"Unsafe relative path '{relativePosixPath}'.");
        }

        string rootFull = System.IO.Path.GetFullPath(root);
        string rootPrefix = rootFull.EndsWith(System.IO.Path.DirectorySeparatorChar)
            ? rootFull
            : rootFull + System.IO.Path.DirectorySeparatorChar;
        string relativeOs = relativePosixPath.Replace('/', System.IO.Path.DirectorySeparatorChar);
        string full = System.IO.Path.GetFullPath(System.IO.Path.Combine(rootFull, relativeOs));
        StringComparison comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        if (!full.StartsWith(rootPrefix, comparison))
        {
            throw new InvalidDataException($"Path '{relativePosixPath}' escapes its configured root.");
        }

        return full;
    }

    public static string ComputeSha256Hex(ReadOnlySpan<byte> bytes)
    {
        byte[] digest = SHA256.HashData(bytes);
        return Convert.ToHexString(digest).ToLowerInvariant();
    }

    public static string VirtualFileName(string relativePosixPath)
    {
        return "/parse-corpus/" + GetFileName(relativePosixPath);
    }

    private static string GetFileName(string relativePosixPath)
    {
        int slash = relativePosixPath.LastIndexOf('/');
        return slash >= 0 ? relativePosixPath[(slash + 1)..] : relativePosixPath;
    }

    public static SourceFileParseOptions CreateParseOptions(string relativePosixPath)
    {
        string virtualFileName = VirtualFileName(relativePosixPath);
        return new SourceFileParseOptions
        {
            FileName = new RootedFilePath(virtualFileName),
            PathKey = new PathKey(virtualFileName),
        };
    }

    public static ScriptKind GetScriptKind(string relativePosixPath)
    {
        string fileName = GetFileName(relativePosixPath);
        int dot = fileName.LastIndexOf('.');
        string extension = (dot >= 0 ? fileName[dot..] : string.Empty).ToLowerInvariant();
        return extension switch
        {
            ".js" or ".cjs" or ".mjs" => ScriptKind.JS,
            ".jsx" => ScriptKind.JSX,
            ".ts" or ".cts" or ".mts" => ScriptKind.TS,
            ".tsx" => ScriptKind.TSX,
            ".json" => ScriptKind.JSON,
            _ => ScriptKind.Unknown,
        };
    }

    public static string DecodeSource(byte[] bytes)
    {
        return ScannerUTF8.Decode(bytes);
    }
}
