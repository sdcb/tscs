// Ported from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/tspath/relative_path.go.
// Copyright (c) Microsoft Corporation.
// Licensed under the Apache License, Version 2.0.
// Modified for TypeScriptCS: C# value type with zero-value sentinel and
// unchanged normalization invariants.

namespace TypeScriptCS.TsPath;

/// <summary>
/// A slash-normalized, lexically normalized path without a root. Leading
/// parent components and a trailing separator are permitted.
/// </summary>
public readonly partial struct RelativePath : IEquatable<RelativePath>, IComparable<RelativePath>
{
    private readonly string? value;

    public RelativePath(string value)
    {
        this.value = value;
    }

    public string Value => value ?? string.Empty;

    public string AsString() => Value;

    public override string ToString() => Value;

    public ModuleSpecifier AsModuleSpecifier() => new(TsPath.EnsurePathIsNonModuleName(Value));

    public RelativePath ChangeExtension(string extension)
    {
        TsPath.ValidateFileExtension(extension);
        return new RelativePath(TsPath.ChangeExtension(Value, extension));
    }

    public string BaseName() => TsPath.GetBaseFileNameFromNormalized(Value);

    public bool IsParentRelative() => Value == ".." || Value.StartsWith("../", StringComparison.Ordinal);

    public bool HasTrailingDirectorySeparator() => TsPath.HasTrailingDirectorySeparator(Value);

    public RelativePath WithoutTrailingDirectorySeparator()
        => HasTrailingDirectorySeparator() ? new RelativePath(TsPath.RemoveTrailingDirectorySeparator(Value)) : this;

    public RelativePath WithTrailingDirectorySeparator()
        => Value.Length == 0 || HasTrailingDirectorySeparator() ? this : new RelativePath(Value + "/");

    internal bool RequiresResolution() => IsParentRelative() || HasTrailingDirectorySeparator();

    public int CompareTo(RelativePath other) => PathText.CompareOrdinal(Value, other.Value);

    public int CompareTo(object? obj) => obj switch
    {
        null => 1,
        RelativePath other => CompareTo(other),
        _ => throw new ArgumentException("Object must be a RelativePath.", nameof(obj)),
    };

    public bool Equals(RelativePath other) => string.Equals(Value, other.Value, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is RelativePath other && Equals(other);

    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Value);

    public static bool operator ==(RelativePath left, RelativePath right) => left.Equals(right);

    public static bool operator !=(RelativePath left, RelativePath right) => !left.Equals(right);
}

public static partial class TsPath
{
    public static RelativePath ToRelativePath(string path)
    {
        if (GetEncodedRootLength(path) != 0)
        {
            throw new InvalidOperationException("Relative path must not be rooted.");
        }

        return new RelativePath(NormalizePath(path));
    }

    public static RelativePath RelativePathFromNormalized(string path)
    {
        if (GetEncodedRootLength(path) != 0 ||
            !string.Equals(NormalizePath(path), path, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Relative path must be relative and normalized: " + path);
        }

        return new RelativePath(path);
    }
}
