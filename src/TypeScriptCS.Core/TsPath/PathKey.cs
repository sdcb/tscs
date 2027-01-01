// Ported from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/tspath/pathkey.go.
// Copyright (c) Microsoft Corporation.
// Licensed under the Apache License, Version 2.0.
// Modified for TypeScriptCS: C# value type with zero-value sentinel and UTF-8
// byte boundary preservation.

namespace TypeScriptCS.TsPath;

/// <summary>
/// Canonical key for a rooted normalized path under a caller-selected case
/// policy. Keys are comparable only when built with the same policy.
/// </summary>
public readonly struct PathKey : IEquatable<PathKey>, IComparable<PathKey>
{
    private readonly string? value;

    public PathKey(string path)
    {
        value = path;
    }

    public string Value => value ?? string.Empty;

    public string AsString() => Value;

    public override string ToString() => Value;

    public PathKey Parent() => new(TsPath.GetDirectoryPathFromNormalized(Value));

    public PathKey RemoveTrailingDirectorySeparator()
        => new(TsPath.RemoveTrailingDirectorySeparator(Value));

    public string Extension() => TsPath.TryGetExtensionFromPath(Value);

    public bool ExtensionIsOneOf(IReadOnlyList<string> extensions) => TsPath.FileExtensionIsOneOf(Value, extensions);

    public bool HasJSFileExtension() => TsPath.HasJSFileExtension(Value);

    public string BaseName() => TsPath.GetBaseFileNameFromNormalized(Value);

    public bool IsDynamic() => TsPath.IsDynamicFileName(Value);

    public PathKey CaseInsensitiveKey()
        => TsPath.IsEncodedDynamicFileName(Value)
            ? this
            : new PathKey(TsPath.ToFileNameLowerCase(Value));

    public PathKey AppendCanonicalComponent(string component)
    {
        if (Value.Length == 0)
        {
            throw new InvalidOperationException("Cannot append a component to an empty path key.");
        }

        if (component.Length == 0 || component.IndexOfAny(['/', '\\']) >= 0 || component is "." or "..")
        {
            throw new InvalidOperationException("Invalid canonical path component.");
        }

        var result = TsPath.HasTrailingDirectorySeparator(Value)
            ? Value + component
            : Value + "/" + component;
        return TsPath.PathKeyFromCanonical(result);
    }

    public PathKey AppendCanonicalSuffix(string suffix)
    {
        if (Value.Length == 0 && suffix.Length != 0)
        {
            throw new InvalidOperationException("Cannot append a suffix to an empty path key.");
        }

        if (suffix.IndexOfAny(['/', '\\']) >= 0)
        {
            throw new InvalidOperationException("Path suffix must not contain a directory separator.");
        }

        return TsPath.PathKeyFromCanonical(Value + suffix);
    }

    public PathKey ReplaceCanonicalExtension(string oldExtension, string newExtension)
    {
        if (!Value.EndsWith(oldExtension, StringComparison.Ordinal) || oldExtension.Length == Value.Length)
        {
            throw new InvalidOperationException("Path key must end with the extension being replaced.");
        }

        if (newExtension.IndexOfAny(['/', '\\']) >= 0)
        {
            throw new InvalidOperationException("Extension must not contain a directory separator.");
        }

        return new PathKey(Value[..^oldExtension.Length] + newExtension);
    }

    public (PathKey Before, PathKey Through, bool Ok) SplitAtCanonicalComponent(string component)
    {
        if (component.Length == 0 || component.IndexOfAny(['/', '\\']) >= 0 || component is "." or "..")
        {
            throw new InvalidOperationException("Invalid canonical path component.");
        }

        var needle = PathText.ToUtf8("/" + component);
        var path = PathText.ToUtf8(Value);
        var rootLength = TsPath.GetRootLength(Value);
        if (rootLength == 0)
        {
            return (default, default, false);
        }

        for (var offset = rootLength - 1;;)
        {
            var index = PathText.IndexOfBytes(path, needle, offset);
            if (index == -1)
            {
                return (default, default, false);
            }

            var end = index + needle.Length;
            if (end == path.Length || path[end] == TsPath.DirectorySeparator)
            {
                var beforeEnd = Math.Max(index, rootLength);
                return (
                    new PathKey(PathText.FromUtf8(path.AsSpan(0, beforeEnd))),
                    new PathKey(PathText.FromUtf8(path.AsSpan(0, end))),
                    true);
            }

            offset = end;
        }
    }

    public bool ContainsLowercaseDirectorySequence(string sequence) => Value.Contains(sequence, StringComparison.Ordinal);

    /// <summary>Returns whether child is contained in or equal to this key.</summary>
    public bool ContainsPath(PathKey child)
    {
        if (Value.Length == 0)
        {
            return false;
        }

        var parent = Value;
        var childText = child.Value;
        var parentRootLength = TsPath.GetRootLength(parent);
        var childRootLength = TsPath.GetRootLength(childText);
        var parentRoot = PathText.SliceUtf8(parent, 0, parentRootLength);
        var childRoot = PathText.SliceUtf8(childText, 0, childRootLength);
        var dynamic = TsPath.IsEncodedDynamicFileName(parent) || TsPath.IsEncodedDynamicFileName(childText);
        if (dynamic)
        {
            if (parentRoot.EndsWith('/')) parentRoot = parentRoot[..^1];
            if (childRoot.EndsWith('/')) childRoot = childRoot[..^1];
        }

        var rootsEqual = dynamic
            ? string.Equals(parentRoot, childRoot, StringComparison.Ordinal)
            : PathText.EqualsCaseInsensitive(parentRoot, childRoot);
        if (!rootsEqual)
        {
            return false;
        }

        var parentRest = PathText.SliceUtf8(parent, parentRootLength, PathText.ByteLength(parent));
        var childRest = PathText.SliceUtf8(childText, childRootLength, PathText.ByteLength(childText));
        return string.Equals(parentRest, childRest, StringComparison.Ordinal) ||
            (PathText.ByteLength(childRest) > PathText.ByteLength(parentRest) &&
             childRest.StartsWith(parentRest, StringComparison.Ordinal) &&
             (parentRest.Length == 0 ||
              parentRest[^1] == '/' ||
              childRest[parentRest.Length] == '/'));
    }

    public (T Result, bool Ok) ForEachAncestorDirectory<T>(Func<PathKey, (T Result, bool Stop)> callback)
    {
        var current = this;
        while (true)
        {
            var (result, stop) = callback(current);
            if (stop)
            {
                return (result, true);
            }

            var parent = current.Parent();
            if (parent == current)
            {
                return (default!, false);
            }

            current = parent;
        }
    }

    public int CompareTo(PathKey other) => PathText.CompareOrdinal(Value, other.Value);

    public int CompareTo(object? obj) => obj switch
    {
        null => 1,
        PathKey other => CompareTo(other),
        _ => throw new ArgumentException("Object must be a PathKey.", nameof(obj)),
    };

    public bool Equals(PathKey other) => string.Equals(Value, other.Value, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is PathKey other && Equals(other);

    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Value);

    public static bool operator ==(PathKey left, PathKey right) => left.Equals(right);

    public static bool operator !=(PathKey left, PathKey right) => !left.Equals(right);
}

public static partial class TsPath
{
    public static PathKey PathKeyFromCanonical(string path)
    {
        var (result, ok) = TryPathKeyFromCanonical(path);
        return ok ? result : throw new InvalidOperationException("Path must be normalized.");
    }

    public static (PathKey PathKey, bool Ok) TryPathKeyFromCanonical(string path)
    {
        if (path.Length == 0)
        {
            return (default, true);
        }

        var (_, ok) = TryRootedPathFromNormalized(path);
        return ok ? (new PathKey(path), true) : (default, false);
    }
}
