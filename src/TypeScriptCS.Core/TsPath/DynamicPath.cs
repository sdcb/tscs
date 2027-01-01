// Ported from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/tspath/dynamic.go.
// Copyright (c) Microsoft Corporation.
// Licensed under the Apache License, Version 2.0.
// Modified for TypeScriptCS: C# translation with strict UTF-8 validation and
// byte-identical hexadecimal payloads.

using System.Text;

namespace TypeScriptCS.TsPath;

public static partial class TsPath
{
    public const string DynamicURIFileNamePrefix = "^/~ts-uri~/";
    internal const string DynamicURIPathSegmentEscapePrefix = "~ts-uri-escape~";
    internal const string DynamicURIModuleSpecifierEscapePrefix = "~ts-uri-spec~";
    internal const string DynamicURINoPathEscapePrefix = "~ts-uri-no-path~";

    public static bool IsEncodedDynamicFileName(string path)
        => path.StartsWith(DynamicURIFileNamePrefix, StringComparison.Ordinal);

    internal static string CanonicalDynamicURIPath(string path)
    {
        if (IsEncodedDynamicFileName(path) &&
            GetRootLength(path) == PathText.ByteLength(path) &&
            !HasTrailingDirectorySeparator(path))
        {
            return path + DirectorySeparator;
        }

        return path;
    }

    public static string EncodeDynamicURIPath(string path)
        => EncodeDynamicURIPathRootAware(path, preserveFinalExtension: true);

    public static string EncodeDynamicURIPathWithSuffix(string path, string suffix)
    {
        if (suffix.Length == 0)
        {
            return EncodeDynamicURIPath(path);
        }

        var bytes = PathText.ToUtf8(path);
        var slash = PathText.LastIndexOfByte(bytes, (byte)'/');
        var before = string.Empty;
        if (slash != -1)
        {
            before = EncodeDynamicURIDirectoryPath(PathText.FromUtf8(bytes.AsSpan(0, slash))) + "/";
        }

        return before + ForceEncodeDynamicURIPathSegmentWithSuffix(PathText.FromUtf8(bytes.AsSpan(slash + 1)), suffix);
    }

    public static string EncodeDynamicURIDirectoryPath(string path)
        => EncodeDynamicURIPathRootAware(path, preserveFinalExtension: false);

    internal static string EncodeDynamicURIPathRootAware(string path, bool preserveFinalExtension)
    {
        var encoded = EncodeDynamicURIPathCore(path, preserveFinalExtension);
        if (!PathIsAbsolute(encoded))
        {
            return encoded;
        }

        var separator = encoded.IndexOf('/');
        if (separator < 0)
        {
            return ForceEncodeDynamicURIPathSegment(encoded, preserveFinalExtension);
        }

        return ForceEncodeDynamicURIPathSegment(encoded[..separator], preserveExtension: false) + "/" + encoded[(separator + 1)..];
    }

    public static string EncodeDynamicRelativeURIPath(string path)
        => EncodeDynamicRelativeURIPathCore(path, preserveFinalExtension: true);

    public static string EncodeDynamicRelativeURIDirectoryPath(string path)
        => EncodeDynamicRelativeURIPathCore(path, preserveFinalExtension: false);

    internal static string EncodeDynamicRelativeURIPathCore(string path, bool preserveFinalExtension)
        => EncodeDynamicURIPathRootAware(path, preserveFinalExtension);

    internal static string EncodeDynamicURIPathCore(string path, bool preserveFinalExtension)
    {
        if (!DynamicURIPathNeedsEncodingCore(path))
        {
            return path;
        }

        var builder = new StringBuilder(path.Length + DynamicURIPathSegmentEscapePrefix.Length);
        while (true)
        {
            var separator = path.IndexOf('/');
            var segment = separator < 0 ? path : path[..separator];
            var found = separator >= 0;
            builder.Append(EncodeDynamicURIPathSegmentCore(segment, preserveFinalExtension && !found));
            if (!found)
            {
                return builder.ToString();
            }

            builder.Append('/');
            path = path[(separator + 1)..];
        }
    }

    public static string ForceEncodeDynamicURIPathSegment(string segment, bool preserveExtension)
    {
        var extension = string.Empty;
        if (preserveExtension && segment is not "." and not "..")
        {
            (segment, extension) = SplitDynamicURIFileExtension(segment);
        }

        return DynamicURIPathSegmentEscapePrefix + PathText.HexEncode(Encoding.UTF8.GetBytes(segment)) + "~" + extension;
    }

    public static string EncodeDynamicModuleSpecifier(string specifier)
        => EncodeDynamicModuleSpecifierCore(specifier, preserveFinalExtension: true);

    public static string EncodeDynamicDirectorySpecifier(string specifier)
        => EncodeDynamicModuleSpecifierCore(specifier, preserveFinalExtension: false);

    internal static string EncodeDynamicModuleSpecifierCore(string specifier, bool preserveFinalExtension)
    {
        if (!specifier.Contains(DynamicURIPathSegmentEscapePrefix, StringComparison.Ordinal) &&
            !specifier.Contains(DynamicURIModuleSpecifierEscapePrefix, StringComparison.Ordinal))
        {
            return specifier;
        }

        var builder = new StringBuilder(specifier.Length + DynamicURIPathSegmentEscapePrefix.Length);
        while (true)
        {
            var separator = specifier.IndexOfAny(['/', '\\']);
            if (separator == -1)
            {
                builder.Append(EncodeDynamicModuleSpecifierSegment(specifier, preserveFinalExtension));
                return builder.ToString();
            }

            builder.Append(EncodeDynamicModuleSpecifierSegment(specifier[..separator], preserveExtension: false));
            builder.Append(specifier[separator]);
            specifier = specifier[(separator + 1)..];
        }
    }

    internal static string EncodeDynamicModuleSpecifierSegment(string segment, bool preserveExtension)
    {
        if (segment.StartsWith(DynamicURIModuleSpecifierEscapePrefix, StringComparison.Ordinal))
        {
            var encoded = segment[DynamicURIModuleSpecifierEscapePrefix.Length..];
            var physical = DynamicURIPathSegmentEscapePrefix + encoded;
            if (!string.Equals(DecodeDynamicURIPathSegment(physical), physical, StringComparison.Ordinal))
            {
                return physical;
            }
        }

        if (segment.StartsWith(DynamicURIPathSegmentEscapePrefix, StringComparison.Ordinal))
        {
            return ForceEncodeDynamicURIPathSegment(segment, preserveExtension);
        }

        return segment;
    }

    public static string DynamicURIPathToModuleSpecifier(string path)
    {
        if (!path.Contains(DynamicURIPathSegmentEscapePrefix, StringComparison.Ordinal))
        {
            return path;
        }

        var segments = path.Split('/');
        for (var i = 0; i < segments.Length; i++)
        {
            var segment = segments[i];
            if (segment.StartsWith(DynamicURIPathSegmentEscapePrefix, StringComparison.Ordinal) &&
                !string.Equals(DecodeDynamicURIPathSegment(segment), segment, StringComparison.Ordinal))
            {
                segments[i] = DynamicURIModuleSpecifierEscapePrefix + segment[DynamicURIPathSegmentEscapePrefix.Length..];
            }
        }

        return string.Join('/', segments);
    }

    public static string EncodeDynamicLogicalModuleSpecifier(string specifier)
    {
        if (specifier.Length == 0)
        {
            return string.Empty;
        }

        var trailingSeparator = HasTrailingDirectorySeparator(specifier);
        if (trailingSeparator)
        {
            specifier = RemoveTrailingDirectorySeparator(specifier);
        }

        var encoded = DynamicURIPathToModuleSpecifier(EncodeDynamicRelativeURIPath(specifier));
        return trailingSeparator ? encoded + DirectorySeparator : encoded;
    }

    internal static bool DynamicURIPathNeedsEncodingCore(string path)
    {
        while (true)
        {
            var separator = path.IndexOf('/');
            var segment = separator < 0 ? path : path[..separator];
            var found = separator >= 0;
            if (DynamicURIPathSegmentNeedsEncoding(segment))
            {
                return true;
            }

            if (!found)
            {
                return false;
            }

            path = path[(separator + 1)..];
        }
    }

    internal static string EncodeDynamicURIPathSegmentCore(string segment, bool preserveExtension)
        => DynamicURIPathSegmentNeedsEncoding(segment)
            ? ForceEncodeDynamicURIPathSegment(segment, preserveExtension)
            : segment;

    internal static bool DynamicURIPathSegmentNeedsEncoding(string segment)
        => segment.Length == 0 ||
            segment is "." or ".." ||
            segment.StartsWith(DynamicURIPathSegmentEscapePrefix, StringComparison.Ordinal) ||
            segment.StartsWith(DynamicURIModuleSpecifierEscapePrefix, StringComparison.Ordinal) ||
            segment.StartsWith(DynamicURINoPathEscapePrefix, StringComparison.Ordinal) ||
            segment.Contains('\\');

    public static string EncodeDynamicURINoPath(string suffix)
        => DynamicURINoPathEscapePrefix + PathText.HexEncode(Encoding.UTF8.GetBytes(suffix)) + "~";

    public static (string Value, bool Ok) DecodeDynamicURINoPath(string path)
    {
        if (!path.StartsWith(DynamicURINoPathEscapePrefix, StringComparison.Ordinal))
        {
            return (string.Empty, false);
        }

        var encoded = path[DynamicURINoPathEscapePrefix.Length..];
        var terminator = encoded.IndexOf('~');
        if (terminator < 0 || terminator != encoded.Length - 1)
        {
            return (string.Empty, false);
        }

        if (!PathText.TryHexDecode(encoded[..terminator], out var decodedBytes) ||
            !PathText.TryDecodeStrictUtf8(decodedBytes, out var decoded))
        {
            return (string.Empty, false);
        }

        return (decoded, true);
    }

    internal static string ForceEncodeDynamicURIPathSegmentWithSuffix(string segment, string suffix)
    {
        var (baseSegment, extension) = SplitDynamicURIFileExtension(segment);
        var payload = baseSegment + "\0" + suffix;
        return DynamicURIPathSegmentEscapePrefix +
            PathText.HexEncode(Encoding.UTF8.GetBytes(payload)) + "~" + extension;
    }

    internal static (string Base, string Extension) SplitDynamicURIFileExtension(string segment)
    {
        var bytes = PathText.ToUtf8(segment);
        var slash = PathText.LastIndexOfByte(bytes, (byte)'\\');
        var baseName = slash < 0 ? segment : PathText.FromUtf8(bytes.AsSpan(slash + 1));
        var extension = GetDeclarationFileExtension(baseName);
        if (extension.Length == 0)
        {
            extension = GetAnyExtensionFromPath(baseName, null, CaseSensitivity.CaseSensitive);
        }

        if (extension.Length != 0)
        {
            segment = segment[..^extension.Length];
        }

        return (segment, extension);
    }

    public static string DecodeDynamicURIPath(string path)
    {
        if (!path.Contains(DynamicURIPathSegmentEscapePrefix, StringComparison.Ordinal))
        {
            return path;
        }

        var segments = path.Split('/');
        for (var i = 0; i < segments.Length; i++)
        {
            segments[i] = DecodeDynamicURIPathSegment(segments[i]);
        }

        return string.Join('/', segments);
    }

    public static (string Value, bool Ok) TryDecodeDynamicURIPath(string path)
    {
        var segments = path.Split('/');
        for (var i = 0; i < segments.Length; i++)
        {
            var (decoded, ok) = TryDecodeDynamicURIPathSegment(segments[i]);
            if (!ok)
            {
                return (string.Empty, false);
            }

            segments[i] = decoded;
        }

        return (string.Join('/', segments), true);
    }

    public static (string Value, bool Ok) DecodeDynamicURIPathForDisk(string path)
    {
        var decoded = DecodeDynamicURIPath(path);
        if (PathIsAbsolute(decoded))
        {
            return (string.Empty, false);
        }

        var remaining = decoded;
        while (true)
        {
            var slash = remaining.IndexOf('/');
            var found = slash >= 0;
            var segment = found ? remaining[..slash] : remaining;
            if (segment.Length == 0)
            {
                return !found ? (decoded, true) : (string.Empty, false);
            }

            if (segment is "." or ".." || segment.Contains('\\'))
            {
                return (string.Empty, false);
            }

            if (!found)
            {
                return (decoded, true);
            }

            remaining = remaining[(slash + 1)..];
        }
    }

    public static string DecodeDynamicURIPathSegment(string segment)
    {
        var (decoded, ok) = TryDecodeDynamicURIPathSegment(segment);
        return ok ? decoded : segment;
    }

    public static (string Value, bool Ok) TryDecodeDynamicURIPathSegment(string segment)
    {
        if (!segment.StartsWith(DynamicURIPathSegmentEscapePrefix, StringComparison.Ordinal))
        {
            return DynamicURIPathSegmentNeedsEncoding(segment)
                ? (string.Empty, false)
                : (segment, true);
        }

        var encoded = segment[DynamicURIPathSegmentEscapePrefix.Length..];
        var terminator = encoded.IndexOf('~');
        if (terminator < 0)
        {
            return (string.Empty, false);
        }

        var hex = encoded[..terminator];
        var extension = encoded[(terminator + 1)..];
        if (!PathText.TryHexDecode(hex, out var decodedBytes) ||
            !PathText.TryDecodeStrictUtf8(decodedBytes, out var decoded))
        {
            return (string.Empty, false);
        }

        var nul = decoded.IndexOf('\0');
        if (nul >= 0)
        {
            return (decoded[..nul] + extension + decoded[(nul + 1)..], true);
        }

        return (decoded + extension, true);
    }
}
