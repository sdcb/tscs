// Ported from microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/ls/lsconv/converters.go and internal/lsp/lsproto/lsp.go.
// Copyright (c) Microsoft Corporation.
// Licensed under the Apache License, Version 2.0.
// Modified for TypeScriptCS: file URI construction for watch relative patterns
// with Go PathEscape-equivalent UTF-8 percent encoding.
// Apache-2.0 modifications apply to this TypeScriptCS port.

using System.Text;
using TypeScriptCS.TsPath;
using TsPathUtil = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.Watch;

/// <summary>Builds document URIs for filesystem watch configurations.</summary>
internal static class WatchUri
{
    private const string BundledScheme = "bundled:///";

    internal static string FileNameToDocumentURI(RootedFilePath fileName)
        => PathToDocumentURI(fileName.AsPath());

    internal static string PathToDocumentURI(RootedPath rootedPath)
    {
        var path = rootedPath.AsString();
        if (path.StartsWith(BundledScheme, StringComparison.Ordinal))
        {
            return path;
        }

        if (rootedPath.IsDynamic())
        {
            return DynamicFileNameToDocumentURI(rootedPath);
        }

        var (volume, remainder, _) = TsPathUtil.SplitVolumePath(path);
        if (volume.Length != 0)
        {
            volume = "/" + ExtraEscape(volume);
        }

        if (remainder.StartsWith("//", StringComparison.Ordinal))
        {
            remainder = remainder[2..];
        }

        var parts = remainder.Split('/');
        for (var i = 0; i < parts.Length; i++)
        {
            parts[i] = ExtraEscape(GoPathEscape(parts[i]));
        }

        return "file://" + volume + string.Join('/', parts);
    }

    private static string DynamicFileNameToDocumentURI(RootedPath fileName)
    {
        var path = fileName.AsString();
        var encoded = TsPathUtil.IsEncodedDynamicFileName(path);
        var start = encoded ? TsPathUtil.DynamicURIFileNamePrefix.Length : 2;
        if (!TryCut(path[start..], '/', out var scheme, out var rest) || !TryCut(rest, '/', out var authority, out var uriPath))
        {
            throw new InvalidOperationException("invalid file name: " + path);
        }

        var hasAuthority = !string.Equals(authority, "ts-nul-authority", StringComparison.Ordinal);
        if (encoded)
        {
            authority = TsPathUtil.DecodeDynamicURIPathSegment(authority);
        }

        if (encoded && hasAuthority)
        {
            var (suffix, decodedNoPath) = TsPathUtil.DecodeDynamicURINoPath(uriPath);
            if (decodedNoPath)
            {
                return scheme + "://" + authority + suffix;
            }
        }

        if (encoded)
        {
            uriPath = TsPathUtil.DecodeDynamicURIPath(uriPath);
        }

        if (!hasAuthority)
        {
            return scheme + ":" + uriPath;
        }

        return scheme + "://" + authority + "/" + uriPath;
    }

    private static bool TryCut(string value, char separator, out string before, out string after)
    {
        var index = value.IndexOf(separator);
        if (index < 0)
        {
            before = value;
            after = string.Empty;
            return false;
        }

        before = value[..index];
        after = value[(index + 1)..];
        return true;
    }

    /// <summary>Matches Go net/url.PathEscape for a single path segment.</summary>
    private static string GoPathEscape(string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        var builder = new StringBuilder(bytes.Length);
        const string hex = "0123456789ABCDEF";
        foreach (var b in bytes)
        {
            if (IsPathSegmentByte(b))
            {
                builder.Append((char)b);
            }
            else
            {
                builder.Append('%');
                builder.Append(hex[b >> 4]);
                builder.Append(hex[b & 0xF]);
            }
        }

        return builder.ToString();
    }

    private static bool IsPathSegmentByte(byte value)
        => value is >= (byte)'a' and <= (byte)'z'
            or >= (byte)'A' and <= (byte)'Z'
            or >= (byte)'0' and <= (byte)'9'
            or (byte)'-' or (byte)'.' or (byte)'_' or (byte)'~';

    private static string ExtraEscape(string value)
    {
        StringBuilder? builder = null;
        for (var i = 0; i < value.Length; i++)
        {
            var escaped = value[i] switch
            {
                ':' => "%3A",
                '/' => "%2F",
                '?' => "%3F",
                '#' => "%23",
                '[' => "%5B",
                ']' => "%5D",
                '@' => "%40",
                '!' => "%21",
                '$' => "%24",
                '&' => "%26",
                '\'' => "%27",
                '(' => "%28",
                ')' => "%29",
                '*' => "%2A",
                '+' => "%2B",
                ',' => "%2C",
                ';' => "%3B",
                '=' => "%3D",
                ' ' => "%20",
                _ => null,
            };

            if (escaped is null)
            {
                builder?.Append(value[i]);
                continue;
            }

            if (builder is null)
            {
                builder = new StringBuilder(value.Length + 8);
                builder.Append(value, 0, i);
            }

            builder.Append(escaped);
        }

        return builder?.ToString() ?? value;
    }
}
