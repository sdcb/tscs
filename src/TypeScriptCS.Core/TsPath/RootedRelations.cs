// Ported from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/tspath/rooted_path.go and relative_path.go.
// Copyright (c) Microsoft Corporation.
// Licensed under the Apache License, Version 2.0.
// Modified for TypeScriptCS: C# value-type operations and UTF-8 offsets.

namespace TypeScriptCS.TsPath;

public readonly partial struct CaseSensitivity
{
    public (RelativePath Relative, bool Ok) RelativePathFromDirectory(
        RootedDirectoryPath directory,
        RootedFilePath fileName)
        => RelativePathFromPath(directory, fileName.AsPath());

    public (RelativePath Relative, bool Ok) RelativePathFromPath(
        RootedDirectoryPath directory,
        RootedPath rootedPath)
    {
        var path = TsPath.RelativePathFromNormalizedPaths(directory.Value, rootedPath.Value, this);
        return TsPath.GetEncodedRootLength(path) != 0
            ? (default, false)
            : (new RelativePath(path), true);
    }

    public (RelativePath Relative, bool Ok) RelativePathFromFile(RootedFilePath from, RootedFilePath to)
        => RelativePathFromFileToPath(from, to.AsPath());

    public (RelativePath Relative, bool Ok) RelativePathFromFileToPath(RootedFilePath from, RootedPath to)
        => RelativePathFromPath(from.Directory(), to);

    public RelativePath RelativePathFromRelativeDirectory(RelativePath directory, RelativePath fileName)
        => new(TsPath.RelativePathFromNormalizedPaths(directory.Value, fileName.Value, this));

    public (RootedDirectoryPath Before, RootedDirectoryPath Through, bool Ok) SplitFilePathAtComponent(
        RootedFilePath fileName,
        string component)
    {
        if (component.Length == 0 || component.IndexOfAny(['/', '\\']) >= 0 || component is "." or "..")
        {
            throw new InvalidOperationException("Invalid path component.");
        }

        var components = TsPath.GetPathComponents(fileName.Value);
        var effectiveSensitivity = TsPath.IsEncodedDynamicFileName(fileName.Value) ? CaseSensitive : this;
        for (var i = 1; i < components.Length; i++)
        {
            if (effectiveSensitivity.GetComparer()(components[i], component) == 0)
            {
                return (
                    new RootedDirectoryPath(TsPath.GetPathFromPathComponents(components[..i])),
                    new RootedDirectoryPath(TsPath.GetPathFromPathComponents(components[..(i + 1)])),
                    true);
            }
        }

        return (default, default, false);
    }

    public int CompareFilePaths(RootedFilePath a, RootedFilePath b)
        => ComparePaths(a.AsPath(), b.AsPath());

    public int ComparePaths(RootedPath a, RootedPath b)
        => CompareRootedText(a.Value, b.Value);

    public int CompareFileNameStems(FileNameStem a, FileNameStem b)
        => CompareRootedText(a.Value, b.Value);

    internal int CompareRootedText(string aString, string bString)
    {
        if (string.Equals(aString, bString, StringComparison.Ordinal))
        {
            return 0;
        }

        if (aString.Length == 0)
        {
            return -1;
        }

        if (bString.Length == 0)
        {
            return 1;
        }

        if (TsPath.IsEncodedDynamicFileName(aString) || TsPath.IsEncodedDynamicFileName(bString))
        {
            return PathText.CompareOrdinal(
                TsPath.CanonicalDynamicURIPath(aString),
                TsPath.CanonicalDynamicURIPath(bString));
        }

        var aRootLength = TsPath.GetRootLength(aString);
        var bRootLength = TsPath.GetRootLength(bString);
        var result = PathText.CompareCaseInsensitive(
            PathText.SliceUtf8(aString, 0, aRootLength),
            PathText.SliceUtf8(bString, 0, bRootLength));
        if (result != 0)
        {
            return result;
        }

        return GetComparer()(
            PathText.SliceUtf8(aString, aRootLength, PathText.ByteLength(aString)),
            PathText.SliceUtf8(bString, bRootLength, PathText.ByteLength(bString)));
    }

    public bool ContainsFilePath(RootedDirectoryPath parent, RootedFilePath child)
        => ContainsPath(parent, child.AsPath());

    public bool ContainsPath(RootedDirectoryPath parent, RootedPath child)
    {
        var (_, ok) = TrimContainedPath(parent.Value, child.Value);
        return ok;
    }

    public bool StartsWithDirectory(RootedFilePath fileName, RootedDirectoryPath directory)
    {
        var (relative, ok) = TrimContainedPath(directory.Value, fileName.Value);
        return ok && relative.Length != 0;
    }

    public (RelativePath Relative, bool Ok) RelativeFilePathFromDirectory(
        RootedDirectoryPath directory,
        RootedFilePath fileName)
        => RelativePathWithinDirectory(directory, fileName.AsPath());

    public (RelativePath Relative, bool Ok) RelativePathWithinDirectory(
        RootedDirectoryPath directory,
        RootedPath path)
    {
        var (relative, ok) = TrimContainedPath(directory.Value, path.Value);
        return ok ? (new RelativePath(relative), true) : (default, false);
    }

    internal (string Relative, bool Ok) TrimContainedPath(string parent, string child)
    {
        if (parent.Length == 0 || child.Length == 0)
        {
            return (string.Empty, false);
        }

        var parentRootLength = TsPath.GetRootLength(parent);
        var childRootLength = TsPath.GetRootLength(child);
        var parentRoot = PathText.SliceUtf8(parent, 0, parentRootLength);
        var childRoot = PathText.SliceUtf8(child, 0, childRootLength);
        var dynamic = TsPath.IsEncodedDynamicFileName(parent) || TsPath.IsEncodedDynamicFileName(child);
        var effectiveSensitivity = this;
        if (dynamic)
        {
            if (parentRoot.EndsWith('/')) parentRoot = parentRoot[..^1];
            if (childRoot.EndsWith('/')) childRoot = childRoot[..^1];
            effectiveSensitivity = CaseSensitive;
        }

        var rootsEqual = dynamic
            ? string.Equals(parentRoot, childRoot, StringComparison.Ordinal)
            : PathText.EqualsCaseInsensitive(parentRoot, childRoot);
        if (!rootsEqual)
        {
            return (string.Empty, false);
        }

        var parentRest = PathText.SliceUtf8(parent, parentRootLength, PathText.ByteLength(parent));
        var childRest = PathText.SliceUtf8(child, childRootLength, PathText.ByteLength(child));
        var (relative, ok) = effectiveSensitivity.TrimPrefix(childRest, parentRest);
        if (!ok ||
            (relative.Length != 0 &&
             !TsPath.HasTrailingDirectorySeparator(parent) &&
             PathText.ByteLength(parent) != parentRootLength &&
             relative[0] != '/'))
        {
            return (string.Empty, false);
        }

        return relative.StartsWith('/') ? (relative[1..], true) : (relative, true);
    }

    /// <summary>Returns the deepest directory containing every file, preserving first spelling.</summary>
    public RootedDirectoryPath CommonDirectoryOfFiles(IReadOnlyList<RootedFilePath> fileNames)
    {
        string[]? commonPathComponents = null;
        foreach (var fileName in fileNames)
        {
            var components = TsPath.GetPathComponents(fileName.Value);
            var pathComponents = components[..^1];
            if (commonPathComponents is null)
            {
                commonPathComponents = pathComponents;
                continue;
            }

            var sharedLength = Math.Min(commonPathComponents.Length, pathComponents.Length);
            var effectiveSensitivity = this;
            if (TsPath.IsEncodedDynamicFileName(fileName.Value) ||
                TsPath.IsEncodedDynamicFileName(TsPath.GetPathFromPathComponents(commonPathComponents)))
            {
                effectiveSensitivity = CaseSensitive;
                if (commonPathComponents[0].EndsWith('/')) commonPathComponents[0] = commonPathComponents[0][..^1];
                if (pathComponents[0].EndsWith('/')) pathComponents[0] = pathComponents[0][..^1];
            }

            for (var i = 0; i < sharedLength; i++)
            {
                if (!string.Equals(
                        effectiveSensitivity.Canonicalize(commonPathComponents[i]),
                        effectiveSensitivity.Canonicalize(pathComponents[i]),
                        StringComparison.Ordinal))
                {
                    if (i == 0)
                    {
                        return default;
                    }

                    commonPathComponents = commonPathComponents[..i];
                    break;
                }
            }

            if (pathComponents.Length < commonPathComponents.Length)
            {
                commonPathComponents = commonPathComponents[..pathComponents.Length];
            }
        }

        return commonPathComponents is null || commonPathComponents.Length == 0
            ? default
            : new RootedDirectoryPath(TsPath.GetPathFromPathComponents(commonPathComponents));
    }
}

public static partial class TsPath
{
    internal static string RelativePathFromNormalizedPaths(string from, string to, CaseSensitivity caseSensitivity)
    {
        var fromComponents = PathComponents(from, GetRootLength(from));
        var toComponents = PathComponents(to, GetRootLength(to));
        if (IsEncodedDynamicFileName(from) || IsEncodedDynamicFileName(to))
        {
            if (fromComponents[0].EndsWith('/')) fromComponents[0] = fromComponents[0][..^1];
            if (toComponents[0].EndsWith('/')) toComponents[0] = toComponents[0][..^1];
            if (!string.Equals(fromComponents[0], toComponents[0], StringComparison.Ordinal))
            {
                return to;
            }

            caseSensitivity = CaseSensitivity.CaseSensitive;
        }

        return GetPathFromPathComponents(GetPathComponentsRelativeTo(fromComponents, toComponents, caseSensitivity));
    }
}
