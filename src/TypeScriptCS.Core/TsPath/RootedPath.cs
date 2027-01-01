// Ported from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/tspath/rooted_path.go.
// Copyright (c) Microsoft Corporation.
// Licensed under the Apache License, Version 2.0.
// Modified for TypeScriptCS: C# value types with zero-value sentinels, UTF-8
// offsets, and explicit construction boundaries.

namespace TypeScriptCS.TsPath;

/// <summary>
/// A rooted, slash-normalized, lexically normalized path that may represent a
/// file or directory. It preserves path casing.
/// </summary>
public readonly partial struct RootedPath : IEquatable<RootedPath>, IComparable<RootedPath>
{
    private readonly string? value;

    public RootedPath(string value)
    {
        this.value = value;
    }

    public string Value => value ?? string.Empty;

    public string AsString() => Value;

    public override string ToString() => Value;

    /// <summary>Returns the case-sensitive lexical ordering of normalized path text.</summary>
    public int Compare(RootedPath other) => PathText.CompareOrdinal(Value, other.Value);

    public int CompareTo(RootedPath other) => Compare(other);

    public int CompareTo(object? obj) => obj switch
    {
        null => 1,
        RootedPath other => Compare(other),
        _ => throw new ArgumentException("Object must be a RootedPath.", nameof(obj)),
    };

    public bool Equals(RootedPath other) => string.Equals(Value, other.Value, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is RootedPath other && Equals(other);

    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Value);

    public static bool operator ==(RootedPath left, RootedPath right) => left.Equals(right);

    public static bool operator !=(RootedPath left, RootedPath right) => !left.Equals(right);

    public static explicit operator RootedFilePath(RootedPath path) => new(path.Value);

    public static explicit operator RootedDirectoryPath(RootedPath path) => new(path.Value);
}

/// <summary>
/// A rooted path with file intent. It does not assert filesystem existence or kind.
/// </summary>
public readonly partial struct RootedFilePath : IEquatable<RootedFilePath>, IComparable<RootedFilePath>
{
    private readonly string? value;

    public RootedFilePath(string value)
    {
        this.value = value;
    }

    public string Value => value ?? string.Empty;

    public string AsString() => Value;

    public override string ToString() => Value;

    public int Compare(RootedFilePath other) => PathText.CompareOrdinal(Value, other.Value);

    public int CompareTo(RootedFilePath other) => Compare(other);

    public int CompareTo(object? obj) => obj switch
    {
        null => 1,
        RootedFilePath other => Compare(other),
        _ => throw new ArgumentException("Object must be a RootedFilePath.", nameof(obj)),
    };

    public bool Equals(RootedFilePath other) => string.Equals(Value, other.Value, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is RootedFilePath other && Equals(other);

    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Value);

    public static bool operator ==(RootedFilePath left, RootedFilePath right) => left.Equals(right);

    public static bool operator !=(RootedFilePath left, RootedFilePath right) => !left.Equals(right);

    public static explicit operator RootedPath(RootedFilePath path) => new(path.Value);

    public static explicit operator RootedDirectoryPath(RootedFilePath path) => new(path.Value);
}

/// <summary>
/// A rooted filename prefix. Removing an extension can leave a trailing
/// separator or a dot component, so this is not itself a normalized path.
/// </summary>
public readonly partial struct FileNameStem : IEquatable<FileNameStem>, IComparable<FileNameStem>
{
    private readonly string? value;

    public FileNameStem(string value)
    {
        this.value = value;
    }

    public string Value => value ?? string.Empty;

    public string AsString() => Value;

    public override string ToString() => Value;

    public int CompareTo(FileNameStem other) => PathText.CompareOrdinal(Value, other.Value);

    public int CompareTo(object? obj) => obj switch
    {
        null => 1,
        FileNameStem other => CompareTo(other),
        _ => throw new ArgumentException("Object must be a FileNameStem.", nameof(obj)),
    };

    public bool Equals(FileNameStem other) => string.Equals(Value, other.Value, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is FileNameStem other && Equals(other);

    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Value);

    public static bool operator ==(FileNameStem left, FileNameStem right) => left.Equals(right);

    public static bool operator !=(FileNameStem left, FileNameStem right) => !left.Equals(right);

    public static explicit operator RootedFilePath(FileNameStem stem) => new(stem.Value);

    public static explicit operator FileNameStem(RootedFilePath path) => new(path.Value);
}

/// <summary>
/// A rooted path with directory intent. It does not assert filesystem
/// existence, kind, or a trailing directory separator.
/// </summary>
public readonly partial struct RootedDirectoryPath : IEquatable<RootedDirectoryPath>, IComparable<RootedDirectoryPath>
{
    private readonly string? value;

    public RootedDirectoryPath(string value)
    {
        this.value = value;
    }

    public string Value => value ?? string.Empty;

    public string AsString() => Value;

    public override string ToString() => Value;

    public int Compare(RootedDirectoryPath other) => PathText.CompareOrdinal(Value, other.Value);

    public int CompareTo(RootedDirectoryPath other) => Compare(other);

    public int CompareTo(object? obj) => obj switch
    {
        null => 1,
        RootedDirectoryPath other => Compare(other),
        _ => throw new ArgumentException("Object must be a RootedDirectoryPath.", nameof(obj)),
    };

    public bool Equals(RootedDirectoryPath other) => string.Equals(Value, other.Value, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is RootedDirectoryPath other && Equals(other);

    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Value);

    public static bool operator ==(RootedDirectoryPath left, RootedDirectoryPath right) => left.Equals(right);

    public static bool operator !=(RootedDirectoryPath left, RootedDirectoryPath right) => !left.Equals(right);

    public static explicit operator RootedPath(RootedDirectoryPath path) => new(path.Value);

    public static explicit operator RootedFilePath(RootedDirectoryPath path) => new(path.Value);
}

public static partial class TsPath
{
    /// <summary>Resolves a path against the current directory and normalizes it.</summary>
    public static RootedPath ToRootedPath(string path, RootedDirectoryPath currentDirectory)
    {
        if (path.Length == 0)
        {
            throw new InvalidOperationException("Path must not be empty.");
        }

        if (HasRootedURLSuffix(path))
        {
            throw new InvalidOperationException("Path must not contain a URL query or fragment.");
        }

        if (GetEncodedRootLength(path) == 0 && HasURLRoot(currentDirectory.AsString()) && path.IndexOfAny(['?', '#']) >= 0)
        {
            throw new InvalidOperationException("Relative URL path must not contain a query or fragment.");
        }

        var normalized = GetNormalizedAbsolutePathFromDirectory(path, currentDirectory);
        if (GetEncodedRootLength(normalized) == 0 || HasRootedURLSuffix(normalized))
        {
            throw new InvalidOperationException("Path must be rooted.");
        }

        return new RootedPath(EnsureRootedPathRootSeparator(normalized));
    }

    public static RootedPath RootedPathFromAbsolute(string path)
    {
        var (result, ok) = TryRootedPathFromAbsolute(path);
        return ok ? result : throw new InvalidOperationException("Path must be absolute.");
    }

    public static (RootedPath Path, bool Ok) TryRootedPathFromAbsolute(string path)
    {
        if (HasRootedURLSuffix(path) || !PathIsAbsolute(path))
        {
            return (default, false);
        }

        return (new RootedPath(EnsureRootedPathRootSeparator(GetNormalizedAbsolutePath(path, default))), true);
    }

    internal static string EnsureRootedPathRootSeparator(string path)
    {
        if (GetRootLength(path) == PathText.ByteLength(path) && !HasTrailingDirectorySeparator(path))
        {
            return path + DirectorySeparator;
        }

        return path;
    }

    public static RootedPath RootedPathFromNormalized(string path)
    {
        var (result, ok) = TryRootedPathFromNormalized(path);
        return ok ? result : throw new InvalidOperationException("Path must be rooted and normalized: " + path);
    }

    public static (RootedPath Path, bool Ok) TryRootedPathFromNormalized(string path)
    {
        if (HasRootedURLSuffix(path))
        {
            return (default, false);
        }

        var bytes = PathText.ToUtf8(path);
        var rootLength = GetEncodedRootLength(path);
        if (rootLength < 0)
        {
            rootLength = ~rootLength;
        }

        if (path.Length == 0 ||
            rootLength == 0 ||
            path.Contains('\\') ||
            (rootLength < bytes.Length && bytes[rootLength] == '/') ||
            HasRelativePathSegment(PathText.SliceUtf8(path, rootLength, bytes.Length)) ||
            (bytes.Length == rootLength && !HasTrailingDirectorySeparator(path)) ||
            (bytes.Length > rootLength && HasTrailingDirectorySeparator(path)))
        {
            return (default, false);
        }

        return (new RootedPath(path), true);
    }

    internal static bool HasRootedURLSuffix(string path)
    {
        if (!HasURLRoot(path))
        {
            return false;
        }

        var schemeIndex = path.IndexOf(UrlSchemeSeparator, StringComparison.Ordinal);
        var afterScheme = path[(schemeIndex + UrlSchemeSeparator.Length)..];
        return afterScheme.IndexOfAny(['?', '#']) != -1;
    }

    internal static bool HasURLRoot(string path)
        => GetEncodedRootLength(path) < 0 && path.Contains(UrlSchemeSeparator, StringComparison.Ordinal);

    public static RootedFilePath ToRootedFilePath(string fileName, RootedDirectoryPath currentDirectory)
        => new(ToRootedPath(fileName, currentDirectory).Value);

    public static RootedFilePath RootedFilePathFromAbsolute(string fileName)
        => new(RootedPathFromAbsolute(fileName).Value);

    public static (RootedFilePath Path, bool Ok) TryRootedFilePathFromAbsolute(string fileName)
    {
        var (path, ok) = TryRootedPathFromAbsolute(fileName);
        return (new RootedFilePath(path.Value), ok);
    }

    public static RootedFilePath RootedFilePathFromNormalized(string fileName)
        => new(RootedPathFromNormalized(fileName).Value);

    public static (RootedFilePath Path, bool Ok) TryRootedFilePathFromNormalized(string fileName)
    {
        var (path, ok) = TryRootedPathFromNormalized(fileName);
        return (new RootedFilePath(path.Value), ok);
    }

    public static RootedDirectoryPath ToRootedDirectoryPath(string directory, RootedDirectoryPath currentDirectory)
        => new(ToRootedPath(directory, currentDirectory).Value);

    public static RootedDirectoryPath RootedDirectoryPathFromAbsolute(string directory)
        => new(RootedPathFromAbsolute(directory).Value);

    public static RootedDirectoryPath RootedDirectoryPathFromNormalized(string directory)
        => new(RootedPathFromNormalized(directory).Value);

    public static RootedFilePath RootedFilePathFromPath(RootedPath path) => new(path.Value);

    public static RootedDirectoryPath RootedDirectoryPathFromPath(RootedPath path) => new(path.Value);
}
