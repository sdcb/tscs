// Ported from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/tspath/file_spec.go.
// Copyright (c) Microsoft Corporation.
// Licensed under the Apache License, Version 2.0.
// Modified for TypeScriptCS: C# value types preserving source text verbatim.

namespace TypeScriptCS.TsPath;

/// <summary>A file name as written in configuration, possibly relative or templated.</summary>
public readonly struct FileSpec : IEquatable<FileSpec>, IComparable<FileSpec>
{
    private readonly string? value;

    public FileSpec(string value)
    {
        this.value = value;
    }

    public string Value => value ?? string.Empty;

    public string AsString() => Value;

    public override string ToString() => AsString();

    public int CompareTo(FileSpec other) => PathText.CompareOrdinal(Value, other.Value);

    public int CompareTo(object? obj) => obj switch
    {
        null => 1,
        FileSpec other => CompareTo(other),
        _ => throw new ArgumentException("Object must be a FileSpec.", nameof(obj)),
    };

    public bool Equals(FileSpec other) => string.Equals(Value, other.Value, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is FileSpec other && Equals(other);

    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Value);

    public static bool operator ==(FileSpec left, FileSpec right) => left.Equals(right);

    public static bool operator !=(FileSpec left, FileSpec right) => !left.Equals(right);
}

/// <summary>A configuration include or exclude pattern, possibly with wildcards.</summary>
public readonly struct PathPattern : IEquatable<PathPattern>, IComparable<PathPattern>
{
    private readonly string? value;

    public PathPattern(string value)
    {
        this.value = value;
    }

    public string Value => value ?? string.Empty;

    public string AsString() => Value;

    public override string ToString() => AsString();

    public int CompareTo(PathPattern other) => PathText.CompareOrdinal(Value, other.Value);

    public int CompareTo(object? obj) => obj switch
    {
        null => 1,
        PathPattern other => CompareTo(other),
        _ => throw new ArgumentException("Object must be a PathPattern.", nameof(obj)),
    };

    public bool Equals(PathPattern other) => string.Equals(Value, other.Value, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is PathPattern other && Equals(other);

    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Value);

    public static bool operator ==(PathPattern left, PathPattern right) => left.Equals(right);

    public static bool operator !=(PathPattern left, PathPattern right) => !left.Equals(right);
}

public static partial class TsPath
{
    public static FileSpec ToFileSpec(string value) => new(value);

    public static PathPattern ToPathPattern(string value) => new(value);
}
