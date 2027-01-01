// Ported from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/tspath/source_map_location.go.
// Copyright (c) Microsoft Corporation.
// Licensed under the Apache License, Version 2.0.
// Modified for TypeScriptCS: C# text marshaling equivalent using UTF-8 bytes.

using System.Text;

namespace TypeScriptCS.TsPath;

/// <summary>
/// Slash-normalized source-map location. It may be relative, rooted, or URL-like;
/// the zero value means no map root was specified.
/// </summary>
public struct SourceMapLocation : IEquatable<SourceMapLocation>
{
    private string? value;

    public SourceMapLocation(string value)
    {
        this.value = value;
    }

    public string Value => value ?? string.Empty;

    public string AsString() => Value;

    public override string ToString() => Value;

    /// <summary>Decodes UTF-8 text and stores its slash-normalized form.</summary>
    public void UnmarshalText(ReadOnlySpan<byte> text)
    {
        value = TsPath.ToSourceMapLocation(Encoding.UTF8.GetString(text)).Value;
    }

    /// <summary>Encodes the normalized location as UTF-8 text bytes.</summary>
    public byte[] MarshalText() => Encoding.UTF8.GetBytes(Value);

    public bool IsRelative() => TsPath.GetRootLength(Value) == 0;

    public RootedDirectoryPath ResolveDirectory(
        RootedDirectoryPath relativeBase,
        RootedDirectoryPath currentDirectory)
    {
        if (Value.Length == 0)
        {
            throw new InvalidOperationException("Cannot resolve an empty source map root.");
        }

        return IsRelative()
            ? relativeBase.ResolveDirectory(Value)
            : TsPath.ToRootedDirectoryPath(Value, currentDirectory);
    }

    public bool Equals(SourceMapLocation other)
        => string.Equals(Value, other.Value, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is SourceMapLocation other && Equals(other);

    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Value);

    public static bool operator ==(SourceMapLocation left, SourceMapLocation right) => left.Equals(right);

    public static bool operator !=(SourceMapLocation left, SourceMapLocation right) => !left.Equals(right);
}

public static partial class TsPath
{
    public static SourceMapLocation ToSourceMapLocation(string path) => new(NormalizeSlashes(path));
}
