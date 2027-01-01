#if !NOEMBED
// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/bundled/embed.go and embed_generated.go.
// Apache-2.0 modifications: reads MSBuild manifest resources, verifies their
// generated length and SHA-256 metadata, and decodes text as strict UTF-8.

using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace TypeScriptCS.Core.Bundled;

internal static class BundledEmbeddedResources
{
    private static readonly UTF8Encoding StrictUtf8 = new(
        encoderShouldEmitUTF8Identifier: false,
        throwOnInvalidBytes: true);

    private static readonly ConcurrentDictionary<string, byte[]> BytesByRelativePath =
        new(StringComparer.Ordinal);

    private static readonly ConcurrentDictionary<string, string> TextByRelativePath =
        new(StringComparer.Ordinal);

    private static readonly ConcurrentDictionary<string, byte[]> ResourcesByName =
        new(StringComparer.Ordinal);

    internal static bool TryGetBytes(string relativePath, out ReadOnlyMemory<byte> contents)
    {
        if (!BundledManifest.TryGetFileByRelativePath(relativePath, out var file))
        {
            contents = ReadOnlyMemory<byte>.Empty;
            return false;
        }

        contents = BytesByRelativePath.GetOrAdd(relativePath, _ => LoadLib(file));
        return true;
    }

    internal static bool TryGetText(string relativePath, out string contents)
    {
        if (!TryGetBytes(relativePath, out var bytes))
        {
            contents = string.Empty;
            return false;
        }

        contents = TextByRelativePath.GetOrAdd(
            relativePath,
            _ => StrictUtf8.GetString(bytes.Span));
        return true;
    }

    internal static ReadOnlyMemory<byte> GetCopyrightNoticeBytes()
    {
        return GetLegalResource(
            BundledManifest.CopyrightNoticeResourceName,
            BundledManifest.CopyrightNoticeByteLength,
            BundledManifest.CopyrightNoticeSha256);
    }

    internal static ReadOnlyMemory<byte> GetLicenseBytes()
    {
        return GetLegalResource(
            BundledManifest.LicenseResourceName,
            BundledManifest.LicenseByteLength,
            BundledManifest.LicenseSha256);
    }

    internal static ReadOnlyMemory<byte> GetNoticeBytes()
    {
        return GetLegalResource(
            BundledManifest.NoticeResourceName,
            BundledManifest.NoticeByteLength,
            BundledManifest.NoticeSha256);
    }

    internal static ReadOnlyMemory<byte> GetManifestJsonBytes()
    {
        return GetResource(BundledManifest.ManifestResourceName);
    }

    internal static ReadOnlyMemory<byte> GetHashesBytes()
    {
        return GetResource(BundledManifest.HashesResourceName);
    }

    internal static void VerifyIntegrity()
    {
        _ = GetCopyrightNoticeBytes();
        _ = GetLicenseBytes();
        _ = GetNoticeBytes();
        _ = GetManifestJsonBytes();

        var hashesText = StrictUtf8.GetString(GetHashesBytes().Span);
        var expectedResources = new HashSet<string>(StringComparer.Ordinal)
        {
            BundledManifest.CopyrightNoticeResourceName,
            BundledManifest.LicenseResourceName,
            BundledManifest.NoticeResourceName,
            BundledManifest.ManifestResourceName,
        };
        foreach (var file in BundledManifest.Files)
        {
            expectedResources.Add(file.ResourceName);
        }

        var seenResources = new HashSet<string>(StringComparer.Ordinal);
        foreach (var rawLine in hashesText.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            if (rawLine.Length < 67 || rawLine[64] != ' ' || rawLine[65] != ' ')
            {
                throw new InvalidDataException("bundled: malformed entry in bundled.sha256");
            }

            var expectedHash = rawLine[..64];
            var relativePath = rawLine[66..];
            var resourceName = ResolveResourceName(relativePath);
            if (!expectedResources.Contains(resourceName) || !seenResources.Add(resourceName))
            {
                throw new InvalidDataException($"bundled: unexpected hash entry '{relativePath}'");
            }

            var bytes = BundledManifest.TryGetFileByRelativePath(relativePath, out var file)
                ? BytesByRelativePath.GetOrAdd(relativePath, _ => LoadLib(file))
                : GetResource(resourceName);
            if (!string.Equals(Sha256(bytes), expectedHash, StringComparison.Ordinal))
            {
                throw new InvalidDataException($"bundled: SHA-256 mismatch for '{relativePath}'");
            }
        }

        if (!seenResources.SetEquals(expectedResources))
        {
            throw new InvalidDataException("bundled: bundled.sha256 does not cover every bundled resource");
        }
    }

    private static string ResolveResourceName(string relativePath)
    {
        switch (relativePath)
        {
            case "CopyrightNotice.txt": return BundledManifest.CopyrightNoticeResourceName;
            case "LICENSE.txt": return BundledManifest.LicenseResourceName;
            case "NOTICE.txt": return BundledManifest.NoticeResourceName;
            case "bundled-manifest.json": return BundledManifest.ManifestResourceName;
            default:
                if (relativePath.StartsWith("libs/", StringComparison.Ordinal))
                {
                    return BundledManifest.ResourcePrefix + relativePath["libs/".Length..];
                }

                throw new InvalidDataException($"bundled: unexpected hash path '{relativePath}'");
        }
    }

    private static ReadOnlyMemory<byte> GetLegalResource(
        string resourceName,
        int expectedByteLength,
        string expectedSha256)
    {
        var bytes = GetResource(resourceName);
        Validate(bytes, resourceName, expectedByteLength, expectedSha256);
        return bytes;
    }

    private static byte[] LoadLib(BundledLibFile file)
    {
        var bytes = ReadManifestResource(file.ResourceName);
        Validate(bytes, file.ResourceName, file.ByteLength, file.Sha256);
        return bytes;
    }

    private static byte[] GetResource(string resourceName)
    {
        return ResourcesByName.GetOrAdd(resourceName, ReadManifestResource);
    }

    private static byte[] ReadManifestResource(string resourceName)
    {
        using var stream = typeof(BundledEmbeddedResources)
            .Assembly
            .GetManifestResourceStream(resourceName);
        if (stream is null)
        {
            throw new InvalidOperationException(
                $"bundled: embedded resource '{resourceName}' is missing; import Bundled.targets");
        }

        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    private static void Validate(
        ReadOnlyMemory<byte> bytes,
        string resourceName,
        int expectedByteLength,
        string expectedSha256)
    {
        if (bytes.Length != expectedByteLength)
        {
            throw new InvalidDataException(
                $"bundled: byte length mismatch for '{resourceName}'");
        }

        if (!string.Equals(Sha256(bytes.Span), expectedSha256, StringComparison.Ordinal))
        {
            throw new InvalidDataException($"bundled: SHA-256 mismatch for '{resourceName}'");
        }
    }

    private static string Sha256(ReadOnlySpan<byte> bytes)
    {
        Span<byte> digest = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(bytes, digest);
        return Convert.ToHexStringLower(digest);
    }
}
#endif
