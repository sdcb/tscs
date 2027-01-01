// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/lsp/lsproto/lsp.go and tsc/internal/ls/lsconv/converters.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated DocumentUri/URI normalization, path and
// file-name conversion, dynamic URI round-tripping, and JSON string decoding to C#.

using System.Buffers;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Core;
using TypeScriptCS.TsPath;
using TsPathUtil = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.Lsp.Protocol;

/// <summary>Represents an LSP document URI string.</summary>
internal readonly struct DocumentUri : IEquatable<DocumentUri>, IComparable<DocumentUri>
{
    private readonly string? _value;

    /// <summary>Initializes a document URI from its already normalized protocol string.</summary>
    internal DocumentUri(string value)
    {
        _value = value;
    }

    /// <summary>Gets the URI string, using the empty string for the zero value.</summary>
    internal string Value => _value ?? string.Empty;

    /// <summary>Returns the URI string.</summary>
    public override string ToString() => Value;

    /// <summary>Converts a string to a document URI.</summary>
    public static implicit operator DocumentUri(string value) => new(value);

    /// <summary>Converts a document URI to its string value.</summary>
    public static implicit operator string(DocumentUri value) => value.Value;

    /// <summary>Converts the URI to its rooted path representation.</summary>
    internal RootedPath Path() => ProtocolUri.DocumentUriToPath(Value);

    /// <summary>Converts the URI to a rooted file path.</summary>
    internal RootedFilePath FileName() => TsPathUtil.RootedFilePathFromPath(Path());

    /// <summary>Computes the canonical path key using the supplied case policy.</summary>
    internal PathKey PathKey(CaseSensitivity caseSensitivity) => caseSensitivity.PathKey(Path());

    /// <summary>Decodes a JSON string into a normalized document URI.</summary>
    internal static DocumentUri FromJson(ReadOnlySpan<byte> json) => new(ProtocolUri.UnmarshalJSON(json));

    public int CompareTo(DocumentUri other) => ProtocolUtil.CompareUtf8Strings(Value, other.Value);

    public bool Equals(DocumentUri other) => string.Equals(Value, other.Value, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is DocumentUri other && Equals(other);

    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Value);

    public static bool operator ==(DocumentUri left, DocumentUri right) => left.Equals(right);

    public static bool operator !=(DocumentUri left, DocumentUri right) => !left.Equals(right);
}

/// <summary>Represents an LSP URI string that is normalized but not converted to a path.</summary>
internal readonly struct URI : IEquatable<URI>, IComparable<URI>
{
    private readonly string? _value;

    /// <summary>Initializes a URI from its protocol string.</summary>
    internal URI(string value)
    {
        _value = value;
    }

    /// <summary>Gets the URI string, using the empty string for the zero value.</summary>
    internal string Value => _value ?? string.Empty;

    /// <summary>Returns the URI string.</summary>
    public override string ToString() => Value;

    /// <summary>Converts a string to a URI.</summary>
    public static implicit operator URI(string value) => new(value);

    /// <summary>Converts a URI to its string value.</summary>
    public static implicit operator string(URI value) => value.Value;

    /// <summary>Decodes a JSON string into a normalized URI.</summary>
    internal static URI FromJson(ReadOnlySpan<byte> json) => new(ProtocolUri.UnmarshalJSON(json));

    public int CompareTo(URI other) => ProtocolUtil.CompareUtf8Strings(Value, other.Value);

    public bool Equals(URI other) => string.Equals(Value, other.Value, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is URI other && Equals(other);

    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Value);

    public static bool operator ==(URI left, URI right) => left.Equals(right);

    public static bool operator !=(URI left, URI right) => !left.Equals(right);
}

/// <summary>Implements upstream URI normalization and path/dynamic-URI conversions.</summary>
internal static class ProtocolUri
{
    private const string HexDigits = "0123456789ABCDEF";
    private const string NulAuthority = "ts-nul-authority";
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>Decodes a JSON string token and applies the upstream DocumentUri normalization.</summary>
    internal static string UnmarshalJSON(ReadOnlySpan<byte> json)
    {
        var reader = new Utf8JsonReader(json);
        if (!reader.Read() || reader.TokenType != JsonTokenType.String)
        {
            throw new FormatException("invalid URI: expected a JSON string");
        }

        string? value = reader.GetString();
        if (reader.Read())
        {
            throw new FormatException("invalid URI: unexpected trailing JSON value");
        }

        return Normalize(value ?? string.Empty);
    }

    /// <summary>Applies the compatibility normalization performed by unmarshalURI.</summary>
    internal static string Normalize(string value)
    {
        GoURL parsed = GoURL.Parse(value);
        if (parsed.Scheme.Length == 0)
        {
            parsed.Scheme = "file";
        }

        if (parsed.Scheme == "file")
        {
            parsed.OmitHost = false;
            if (parsed.Opaque.Length != 0)
            {
                parsed.Path = Unescape(parsed.Opaque);
                parsed.RawPath = string.Empty;
                parsed.Opaque = string.Empty;
            }

            if (parsed.Path.Length == 0)
            {
                parsed.Path = "/";
            }
            else if (parsed.Path[0] != '/')
            {
                parsed.Path = "/" + parsed.Path;
            }

            if (parsed.Host.Length == 0 && parsed.Path.StartsWith("//", StringComparison.Ordinal))
            {
                throw new FormatException(
                    $"invalid URI {Quote(value)}: path cannot start with // without an authority");
            }
        }

        return parsed.String();
    }

    /// <summary>Converts a DocumentUri to its rooted path, matching DocumentUri.Path.</summary>
    internal static RootedPath DocumentUriToPath(string uri)
    {
        if (TypeScriptCS.Core.Bundled.Bundled.IsBundled(uri))
        {
            return TsPathUtil.RootedPathFromAbsolute(uri);
        }

        if (uri.StartsWith("file://", StringComparison.Ordinal))
        {
            GoURL parsed;
            try
            {
                parsed = GoURL.Parse(uri);
            }
            catch (FormatException)
            {
                throw new InvalidOperationException($"invalid file URI: {uri}");
            }

            if (parsed.Host.Length != 0)
            {
                return TsPathUtil.RootedPathFromAbsolute("//" + parsed.Host + parsed.Path);
            }

            return TsPathUtil.RootedPathFromAbsolute(FixWindowsURIPath(parsed.Path));
        }

        int colon = uri.IndexOf(':');
        if (colon < 0)
        {
            throw new InvalidOperationException($"invalid URI: {uri}");
        }

        string scheme = uri[..colon];
        string path = uri[(colon + 1)..];
        string suffix = string.Empty;
        int suffixStart = path.IndexOfAny(['?', '#']);
        if (suffixStart >= 0)
        {
            suffix = path[suffixStart..];
            path = path[..suffixStart];
        }

        string authority = NulAuthority;
        bool hasAuthority = false;
        bool hasPath = true;
        if (path.StartsWith("//", StringComparison.Ordinal))
        {
            hasAuthority = true;
            string rest = path[2..];
            int slash = rest.IndexOf('/');
            if (slash < 0)
            {
                authority = rest;
                path = string.Empty;
                hasPath = false;
            }
            else
            {
                authority = rest[..slash];
                path = rest[(slash + 1)..];
            }
        }

        string encodedAuthority = authority;
        if (hasAuthority)
        {
            encodedAuthority = authority == NulAuthority
                ? TsPathUtil.ForceEncodeDynamicURIPathSegment(authority, false)
                : TsPathUtil.EncodeDynamicURIPath(authority);
        }

        string encodedPath = hasPath
            ? TsPathUtil.EncodeDynamicURIPathWithSuffix(path, suffix)
            : TsPathUtil.EncodeDynamicURINoPath(suffix);
        return TsPathUtil.RootedPathFromNormalized(
            TsPathUtil.DynamicURIFileNamePrefix + scheme + "/" + encodedAuthority + "/" + encodedPath);
    }

    /// <summary>Converts a dynamic rooted file name to its protocol URI.</summary>
    internal static DocumentUri DynamicFileNameToDocumentURI(RootedPath fileName)
    {
        (DocumentUri uri, bool ok) = DynamicFileNameToDocumentURICore(fileName, strict: false);
        return ok ? uri : throw new InvalidOperationException("invalid file name: " + fileName.AsString());
    }

    /// <summary>Attempts to convert a dynamic rooted file name to its protocol URI.</summary>
    internal static (DocumentUri Uri, bool Ok) TryDynamicFileNameToDocumentURI(RootedPath fileName)
    {
        return DynamicFileNameToDocumentURICore(fileName, strict: true);
    }

    /// <summary>Creates a file or dynamic-document URI from a rooted path.</summary>
    internal static DocumentUri PathToDocumentURI(RootedPath rootedPath)
    {
        string path = rootedPath.AsString();
        if (TypeScriptCS.Core.Bundled.Bundled.IsBundled(path))
        {
            return new DocumentUri(path);
        }

        if (rootedPath.IsDynamic())
        {
            return DynamicFileNameToDocumentURI(rootedPath);
        }

        (string volume, string remainder, bool _) = TsPathUtil.SplitVolumePath(path);
        if (volume.Length != 0)
        {
            volume = "/" + ExtraEscape(volume);
        }

        if (remainder.StartsWith("//", StringComparison.Ordinal))
        {
            remainder = remainder[2..];
        }

        string[] parts = remainder.Split('/');
        for (int i = 0; i < parts.Length; i++)
        {
            parts[i] = ExtraEscape(GoPathEscape(parts[i]));
        }

        return new DocumentUri("file://" + volume + string.Join('/', parts));
    }

    private static (DocumentUri Uri, bool Ok) DynamicFileNameToDocumentURICore(RootedPath fileName, bool strict)
    {
        string path = fileName.AsString();
        bool encoded = TsPathUtil.IsEncodedDynamicFileName(path);
        int start = encoded ? TsPathUtil.DynamicURIFileNamePrefix.Length : 2;
        if (!TryCut(path[start..], '/', out string scheme, out string rest)
            || !TryCut(rest, '/', out string authority, out string uriPath)
            || (strict && scheme.Length == 0))
        {
            return (default, false);
        }

        bool hasAuthority = authority != NulAuthority;
        if (encoded)
        {
            if (strict)
            {
                (string decoded, bool ok) = TsPathUtil.TryDecodeDynamicURIPathSegment(authority);
                if (!ok)
                {
                    return (default, false);
                }

                authority = decoded;
            }
            else
            {
                authority = TsPathUtil.DecodeDynamicURIPathSegment(authority);
            }
        }

        if (encoded && hasAuthority)
        {
            (string suffix, bool decodedNoPath) = TsPathUtil.DecodeDynamicURINoPath(uriPath);
            if (decodedNoPath)
            {
                return (new DocumentUri(scheme + "://" + authority + suffix), true);
            }
        }

        if (encoded)
        {
            if (strict)
            {
                (string decoded, bool ok) = TsPathUtil.TryDecodeDynamicURIPath(uriPath);
                if (!ok)
                {
                    return (default, false);
                }

                uriPath = decoded;
            }
            else
            {
                uriPath = TsPathUtil.DecodeDynamicURIPath(uriPath);
            }
        }

        return !hasAuthority
            ? (new DocumentUri(scheme + ":" + uriPath), true)
            : (new DocumentUri(scheme + "://" + authority + "/" + uriPath), true);
    }

    private static bool TryCut(string value, char separator, out string before, out string after)
    {
        int index = value.IndexOf(separator);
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

    private static string FixWindowsURIPath(string path)
    {
        if (path.StartsWith("/", StringComparison.Ordinal)
            && path.Length >= 3
            && char.IsAsciiLetter(path[1])
            && path[2] == ':')
        {
            return path[1..];
        }

        return path;
    }

    private static string ExtraEscape(string value)
    {
        var builder = new StringBuilder(value.Length + 8);
        foreach (char character in value)
        {
            builder.Append(character switch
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
                _ => character.ToString(),
            });
        }

        return builder.ToString();
    }

    private static string GoPathEscape(string value)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(value);
        var builder = new StringBuilder(bytes.Length);
        foreach (byte valueByte in bytes)
        {
            if (IsPathSegmentByte(valueByte))
            {
                builder.Append((char)valueByte);
            }
            else
            {
                builder.Append('%');
                builder.Append(HexDigits[valueByte >> 4]);
                builder.Append(HexDigits[valueByte & 0xF]);
            }
        }

        return builder.ToString();
    }

    private static bool IsPathSegmentByte(byte value)
    {
        return value is >= (byte)'a' and <= (byte)'z'
            or >= (byte)'A' and <= (byte)'Z'
            or >= (byte)'0' and <= (byte)'9'
            or (byte)'-' or (byte)'.' or (byte)'_' or (byte)'~';
    }

    private static string Unescape(string value)
    {
        byte[] input = Encoding.UTF8.GetBytes(value);
        using var output = new MemoryStream(input.Length);
        for (int i = 0; i < input.Length; i++)
        {
            byte b = input[i];
            if (b == (byte)'%')
            {
                if (i + 2 >= input.Length || !TryHex(input[i + 1], out int high) || !TryHex(input[i + 2], out int low))
                {
                    throw new FormatException("invalid URL escape");
                }

                output.WriteByte((byte)((high << 4) | low));
                i += 2;
            }
            else
            {
                output.WriteByte(b);
            }
        }

        try
        {
            return StrictUtf8.GetString(output.GetBuffer(), 0, checked((int)output.Length));
        }
        catch (DecoderFallbackException)
        {
            throw new FormatException("invalid URL escape");
        }
    }

    private static bool TryHex(byte value, out int result)
    {
        if (value is >= (byte)'0' and <= (byte)'9')
        {
            result = value - (byte)'0';
            return true;
        }

        if (value is >= (byte)'a' and <= (byte)'f')
        {
            result = value - (byte)'a' + 10;
            return true;
        }

        if (value is >= (byte)'A' and <= (byte)'F')
        {
            result = value - (byte)'A' + 10;
            return true;
        }

        result = 0;
        return false;
    }

    private static string Quote(string value) => "\"" + value + "\"";

    private enum EscapeMode
    {
        Path,
        Fragment,
        Host,
    }

    private static string Escape(string value, EscapeMode mode)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(value);
        var builder = new StringBuilder(bytes.Length);
        foreach (byte b in bytes)
        {
            if (!ShouldEscape(b, mode))
            {
                builder.Append((char)b);
            }
            else
            {
                builder.Append('%');
                builder.Append(HexDigits[b >> 4]);
                builder.Append(HexDigits[b & 0xF]);
            }
        }

        return builder.ToString();
    }

    private static bool ShouldEscape(byte value, EscapeMode mode)
    {
        if (value is >= (byte)'a' and <= (byte)'z'
            or >= (byte)'A' and <= (byte)'Z'
            or >= (byte)'0' and <= (byte)'9'
            or (byte)'-' or (byte)'_' or (byte)'.' or (byte)'~')
        {
            return false;
        }

        if (mode == EscapeMode.Host)
        {
            return value is not ((byte)':' or (byte)'[' or (byte)']' or (byte)'!'
                or (byte)'$' or (byte)'&' or (byte)'\'' or (byte)'(' or (byte)')'
                or (byte)'*' or (byte)'+' or (byte)',' or (byte)';' or (byte)'=');
        }

        if (value is (byte)'!'
            or (byte)'$' or (byte)'&' or (byte)'\'' or (byte)'(' or (byte)')'
            or (byte)'*' or (byte)'+' or (byte)',' or (byte)';' or (byte)'='
            or (byte)':' or (byte)'@' or (byte)'/')
        {
            return false;
        }

        if (mode == EscapeMode.Fragment && value == (byte)'?')
        {
            return false;
        }

        if (mode == EscapeMode.Path && value == (byte)'?')
        {
            return true;
        }

        return true;
    }

    private sealed class GoURL
    {
        internal string Scheme { get; set; } = string.Empty;

        internal string Opaque { get; set; } = string.Empty;

        internal string UserInfo { get; set; } = string.Empty;

        internal string Host { get; set; } = string.Empty;

        internal string Path { get; set; } = string.Empty;

        internal string RawPath { get; set; } = string.Empty;

        internal string RawQuery { get; set; } = string.Empty;

        internal string Fragment { get; set; } = string.Empty;

        internal string RawFragment { get; set; } = string.Empty;

        internal bool ForceQuery { get; set; }

        internal bool OmitHost { get; set; }

        internal static GoURL Parse(string raw)
        {
            var url = new GoURL();
            string remainder = raw;
            int fragmentIndex = remainder.IndexOf('#');
            if (fragmentIndex >= 0)
            {
                string rawFragment = remainder[(fragmentIndex + 1)..];
                remainder = remainder[..fragmentIndex];
                url.Fragment = Unescape(rawFragment);
                url.RawFragment = rawFragment;
            }

            int queryIndex = remainder.IndexOf('?');
            if (queryIndex >= 0)
            {
                url.RawQuery = remainder[(queryIndex + 1)..];
                remainder = remainder[..queryIndex];
                url.ForceQuery = url.RawQuery.Length == 0;
            }

            int schemeEnd = FindSchemeEnd(remainder);
            if (schemeEnd >= 0)
            {
                url.Scheme = remainder[..schemeEnd];
                remainder = remainder[(schemeEnd + 1)..];
            }

            if (url.Scheme.Length != 0 && !remainder.StartsWith("//", StringComparison.Ordinal))
            {
                url.Opaque = remainder;
                return url;
            }

            if (remainder.StartsWith("//", StringComparison.Ordinal))
            {
                remainder = remainder[2..];
                int slash = remainder.IndexOf('/');
                string authority = slash >= 0 ? remainder[..slash] : remainder;
                remainder = slash >= 0 ? remainder[slash..] : string.Empty;
                ParseAuthority(url, authority);
            }

            url.SetPath(remainder);
            return url;
        }

        internal string String()
        {
            var builder = new StringBuilder();
            if (Scheme.Length != 0)
            {
                builder.Append(Scheme);
                builder.Append(':');
            }

            if (Opaque.Length != 0)
            {
                builder.Append(Opaque);
            }
            else
            {
                if (!OmitHost || Host.Length != 0 || UserInfo.Length != 0)
                {
                    if (Host.Length != 0 || Path.Length != 0 || UserInfo.Length != 0)
                    {
                        builder.Append("//");
                    }
                }

                if (UserInfo.Length != 0)
                {
                    builder.Append(UserInfo);
                    builder.Append('@');
                }

                if (Host.Length != 0)
                {
                    builder.Append(Escape(Host, EscapeMode.Host));
                }

                builder.Append(EscapedPath());
            }

            if (ForceQuery || RawQuery.Length != 0)
            {
                builder.Append('?');
                builder.Append(RawQuery);
            }

            if (Fragment.Length != 0)
            {
                builder.Append('#');
                builder.Append(RawFragment.Length != 0
                    && TryUnescape(RawFragment, out string decoded)
                    && string.Equals(decoded, Fragment, StringComparison.Ordinal)
                    ? RawFragment
                    : Escape(Fragment, EscapeMode.Fragment));
            }

            return builder.ToString();
        }

        private void SetPath(string rawPath)
        {
            Path = Unescape(rawPath);
            RawPath = string.Equals(Escape(Path, EscapeMode.Path), rawPath, StringComparison.Ordinal)
                ? string.Empty
                : rawPath;
        }

        private string EscapedPath()
        {
            if (RawPath.Length != 0
                && IsValidEncoded(RawPath, EscapeMode.Path)
                && TryUnescape(RawPath, out string decoded)
                && string.Equals(decoded, Path, StringComparison.Ordinal))
            {
                return RawPath;
            }

            return Escape(Path, EscapeMode.Path);
        }

        private static bool IsValidEncoded(string value, EscapeMode mode)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(value);
            for (int i = 0; i < bytes.Length; i++)
            {
                byte b = bytes[i];
                if (b == (byte)'%')
                {
                    if (i + 2 >= bytes.Length
                        || !TryHex(bytes[i + 1], out int _)
                        || !TryHex(bytes[i + 2], out int _))
                    {
                        return false;
                    }

                    i += 2;
                    continue;
                }

                if (ShouldEscape(b, mode))
                {
                    return false;
                }
            }

            return true;
        }

        private static void ParseAuthority(GoURL url, string authority)
        {
            int at = authority.LastIndexOf('@');
            string host = authority;
            if (at >= 0)
            {
                url.UserInfo = authority[..at];
                host = authority[(at + 1)..];
            }

            url.Host = Unescape(host);
        }

        private static int FindSchemeEnd(string value)
        {
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if (c == ':')
                {
                    if (i == 0)
                    {
                        throw new FormatException("missing protocol scheme");
                    }

                    if (!char.IsAsciiLetter(value[0]))
                    {
                        throw new FormatException("first path segment in URL cannot contain colon");
                    }

                    for (int j = 1; j < i; j++)
                    {
                        char schemeChar = value[j];
                        if (!char.IsAsciiLetterOrDigit(schemeChar) && schemeChar is not ('+' or '-' or '.'))
                        {
                            throw new FormatException("first path segment in URL cannot contain colon");
                        }
                    }

                    return i;
                }

                if (c == '/')
                {
                    return -1;
                }
            }

            return -1;
        }

        private static bool TryUnescape(string value, out string decoded)
        {
            try
            {
                decoded = Unescape(value);
                return true;
            }
            catch (FormatException)
            {
                decoded = string.Empty;
                return false;
            }
        }
    }
}
