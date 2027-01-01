// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/bundled/bundled_test.go, embed.go, and embed_generated.go.
// Apache-2.0 modifications: verifies the real Core assembly's embedded
// resources byte-for-byte against all 116 upstream bundled declaration files.

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using TypeScriptCS.Core.Bundled;

namespace BundledVerifier;

internal static class Program
{
    private const int ExpectedLibCount = 116;
    private static readonly UTF8Encoding StrictUtf8 = new(
        encoderShouldEmitUTF8Identifier: false,
        throwOnInvalidBytes: true);

    private static int Main(string[] args)
    {
        try
        {
            string upstreamBundledDirectory = ResolveUpstreamBundledDirectory(args);
            Verify(upstreamBundledDirectory);
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static string ResolveUpstreamBundledDirectory(string[] args)
    {
        string? upstream = null;
        for (int index = 0; index < args.Length; index++)
        {
            if (args[index] == "--upstream" && index + 1 < args.Length)
            {
                upstream = args[++index];
            }
            else
            {
                throw new ArgumentException(
                    $"Unknown argument '{args[index]}'. Usage: --upstream <tsc/internal/bundled>");
            }
        }

        upstream ??= Path.Combine(
            Directory.GetCurrentDirectory(),
            "..",
            "upstream",
            "tsc",
            "internal",
            "bundled");
        upstream = Path.GetFullPath(upstream);

        if (!Directory.Exists(Path.Combine(upstream, "libs")) &&
            Directory.Exists(Path.Combine(upstream, "bundled", "libs")))
        {
            upstream = Path.Combine(upstream, "bundled");
        }

        if (!Directory.Exists(Path.Combine(upstream, "libs")))
        {
            throw new DirectoryNotFoundException($"Upstream bundled libs directory not found under: {upstream}");
        }

        return upstream;
    }

    private static void Verify(string upstreamBundledDirectory)
    {
        string upstreamLibsDirectory = Path.Combine(upstreamBundledDirectory, "libs");
        var failures = new List<string>();

        if (!IsEmbedded(Bundled.Embedded))
        {
            failures.Add("Core was compiled with NOEMBED; embedded resources are unavailable.");
        }

        if (Bundled.LibPath() != "bundled:///libs")
        {
            failures.Add($"Unexpected bundled LibPath: {Bundled.LibPath()}");
        }

        if (BundledManifest.Files.Count != ExpectedLibCount)
        {
            failures.Add($"Manifest contains {BundledManifest.Files.Count} libs instead of {ExpectedLibCount}.");
        }

        if (BundledManifest.LibNames.Count != ExpectedLibCount)
        {
            failures.Add($"LibNames contains {BundledManifest.LibNames.Count} entries instead of {ExpectedLibCount}.");
        }

        string[] manifestNames = BundledManifest.Files.Select(static file => file.Name).ToArray();
        string[] sortedManifestNames = manifestNames.OrderBy(static name => name, StringComparer.Ordinal).ToArray();
        if (!manifestNames.SequenceEqual(sortedManifestNames, StringComparer.Ordinal))
        {
            failures.Add("BundledManifest.Files is not sorted by ordinal file name.");
        }

        if (!BundledManifest.LibNames.SequenceEqual(manifestNames, StringComparer.Ordinal))
        {
            failures.Add("BundledManifest.LibNames does not match BundledManifest.Files order.");
        }

        var manifestNameSet = manifestNames.ToHashSet(StringComparer.Ordinal);
        if (manifestNameSet.Count != manifestNames.Length)
        {
            failures.Add("BundledManifest.Files contains duplicate names.");
        }

        string[] upstreamEntries = Directory.GetFileSystemEntries(upstreamLibsDirectory);
        string[] upstreamNames = upstreamEntries
            .Select(Path.GetFileName)
            .Where(static name => name is not null)
            .Cast<string>()
            .OrderBy(static name => name, StringComparer.Ordinal)
            .ToArray();
        if (upstreamNames.Length != ExpectedLibCount)
        {
            failures.Add($"Upstream libs directory contains {upstreamNames.Length} entries instead of {ExpectedLibCount}.");
        }

        if (upstreamEntries.Any(Directory.Exists))
        {
            failures.Add("Upstream libs directory contains unexpected subdirectories.");
        }

        string[] missingUpstream = manifestNameSet.Except(upstreamNames, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        string[] extraUpstream = upstreamNames.Except(manifestNameSet, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        if (missingUpstream.Length != 0)
        {
            failures.Add($"Missing upstream files: {string.Join(", ", missingUpstream)}");
        }

        if (extraUpstream.Length != 0)
        {
            failures.Add($"Unexpected upstream files: {string.Join(", ", extraUpstream)}");
        }

        try
        {
            BundledEmbeddedResources.VerifyIntegrity();
        }
        catch (Exception exception)
        {
            failures.Add($"Embedded integrity check failed: {exception.Message}");
        }

        long verifiedBytes = 0;
        int verifiedCount = 0;
        foreach (BundledLibFile file in BundledManifest.Files)
        {
            string upstreamPath = Path.Combine(upstreamLibsDirectory, file.Name);
            if (!File.Exists(upstreamPath))
            {
                failures.Add($"{file.Name}: upstream file is missing.");
                continue;
            }

            byte[] upstreamBytes = File.ReadAllBytes(upstreamPath);
            string upstreamSha256 = Sha256(upstreamBytes);
            if (upstreamBytes.Length != file.ByteLength)
            {
                failures.Add($"{file.Name}: manifest length {file.ByteLength} differs from upstream length {upstreamBytes.Length}.");
            }

            if (!string.Equals(file.Sha256, upstreamSha256, StringComparison.Ordinal))
            {
                failures.Add($"{file.Name}: manifest SHA-256 {file.Sha256} differs from upstream {upstreamSha256}.");
            }

            if (!BundledEmbeddedResources.TryGetBytes(file.RelativePath, out ReadOnlyMemory<byte> embeddedBytes))
            {
                failures.Add($"{file.Name}: embedded resource was not found.");
                continue;
            }

            string embeddedSha256 = Sha256(embeddedBytes.Span);
            if (!embeddedBytes.Span.SequenceEqual(upstreamBytes))
            {
                failures.Add($"{file.Name}: embedded bytes differ from upstream ({embeddedSha256} != {upstreamSha256}).");
            }

            if (!BundledEmbeddedFileSystem.TryReadFile($"bundled:///libs/{file.Name}", out string text))
            {
                failures.Add($"{file.Name}: bundled filesystem read failed.");
            }
            else
            {
                byte[] decodedBytes = StrictUtf8.GetBytes(text);
                if (!decodedBytes.AsSpan().SequenceEqual(upstreamBytes))
                {
                    failures.Add($"{file.Name}: decoded bundled text differs from upstream bytes.");
                }
            }

            if (embeddedBytes.Length == upstreamBytes.Length &&
                string.Equals(embeddedSha256, upstreamSha256, StringComparison.Ordinal) &&
                string.Equals(file.Sha256, upstreamSha256, StringComparison.Ordinal))
            {
                verifiedCount++;
                verifiedBytes += upstreamBytes.Length;
            }
        }

        string upstreamNoticePath = Path.Combine(upstreamBundledDirectory, "CopyrightNotice.txt");
        if (!File.Exists(upstreamNoticePath))
        {
            failures.Add("Upstream CopyrightNotice.txt is missing.");
        }
        else
        {
            byte[] upstreamNotice = File.ReadAllBytes(upstreamNoticePath);
            ReadOnlyMemory<byte> embeddedNotice = BundledEmbeddedResources.GetCopyrightNoticeBytes();
            if (!embeddedNotice.Span.SequenceEqual(upstreamNotice))
            {
                failures.Add("Embedded CopyrightNotice.txt differs from upstream.");
            }
        }

        if (failures.Count != 0)
        {
            throw new InvalidDataException(
                $"Bundled verification failed with {failures.Count} error(s):{Environment.NewLine}" +
                string.Join(Environment.NewLine, failures));
        }

        if (verifiedCount != ExpectedLibCount)
        {
            throw new InvalidDataException(
                $"Verified {verifiedCount.ToString(CultureInfo.InvariantCulture)} of {ExpectedLibCount} bundled libs.");
        }

        Console.WriteLine(
            $"PASS bundled resources: {verifiedCount.ToString(CultureInfo.InvariantCulture)}/{ExpectedLibCount} " +
            $"files and CopyrightNotice.txt match upstream SHA-256 ({verifiedBytes.ToString(CultureInfo.InvariantCulture)} declaration bytes).");
    }

    private static string Sha256(ReadOnlySpan<byte> bytes)
    {
        Span<byte> digest = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(bytes, digest);
        return Convert.ToHexStringLower(digest);
    }

    private static bool IsEmbedded(bool embedded) => embedded;
}
