// Ported from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/tspath/path.go.
// Copyright (c) Microsoft Corporation.
// Licensed under the Apache License, Version 2.0.
// Modified for TypeScriptCS: C# translation, UTF-8 offsets, and host-neutral
// path behavior.

using System.Text;
using StringUtilities = global::TypeScriptCS.StringUtil.StringUtil;

namespace TypeScriptCS.TsPath;

/// <summary>
/// Cross-platform path operations. Paths use forward slashes internally and
/// never delegate semantics to the host file system.
/// </summary>
/// <remarks>
/// <para><see cref="RootedPath"/> preserves normalized path text and casing and
/// branches into <see cref="RootedFilePath"/> and
/// <see cref="RootedDirectoryPath"/> for intended use. Rooted path types do not
/// assert that a file or directory exists.</para>
/// <para><see cref="CaseSensitivity"/> canonicalizes a rooted path into a
/// <see cref="PathKey"/> for comparison and lookup. Do not use a path key as a
/// rooted path. Use FromNormalized constructors only when input is already
/// rooted and normalized, and derive a key only when canonical identity is
/// needed.</para>
/// <para>Removing an extension produces a <see cref="FileNameStem"/> because the
/// resulting prefix may end in a separator or dot component. Append a final
/// suffix before treating it as a rooted file path.</para>
/// </remarks>
public static partial class TsPath
{
    public const char DirectorySeparator = '/';
    internal const string UrlSchemeSeparator = "://";

    internal static bool IsAnyDirectorySeparator(char value) => value is '/' or '\\';

    internal static bool IsAnyDirectorySeparator(byte value) => value is (byte)'/' or (byte)'\\';

    /// <summary>Determines whether a path starts with a URL scheme.</summary>
    public static bool IsUrl(string path) => GetEncodedRootLength(path) < 0;

    /// <summary>Determines whether a path is an absolute disk path.</summary>
    public static bool IsRootedDiskPath(string path) => GetEncodedRootLength(path) > 0;

    /// <summary>Returns whether a file name is a dynamic/virtual untitled path.</summary>
    public static bool IsDynamicFileName(string fileName) => fileName.StartsWith("^/", StringComparison.Ordinal);

    /// <summary>Determines whether a path starts with an absolute path component.</summary>
    public static bool PathIsAbsolute(string path) => GetEncodedRootLength(path) != 0;

    public static bool HasTrailingDirectorySeparator(string path)
        => path.Length > 0 && IsAnyDirectorySeparator(path[^1]);

    /// <summary>Combines paths without simplifying relative segments.</summary>
    public static string CombinePaths(string firstPath, params string[] paths)
    {
        firstPath = NormalizeSlashes(firstPath);
        var builder = new StringBuilder(firstPath);
        if (paths is null)
        {
            return firstPath;
        }

        foreach (var candidate in paths)
        {
            if (candidate.Length == 0)
            {
                continue;
            }

            var trailingPath = NormalizeSlashes(candidate);
            var resultIsEmpty = builder.Length == 0;
            var trailingPathIsRooted = !resultIsEmpty && GetRootLength(trailingPath) != 0;
            if (resultIsEmpty || trailingPathIsRooted)
            {
                builder.Clear();
                builder.Append(trailingPath);
            }
            else
            {
                if (!HasTrailingDirectorySeparator(builder.ToString()))
                {
                    builder.Append(DirectorySeparator);
                }

                builder.Append(trailingPath);
            }
        }

        return builder.ToString();
    }

    public static string[] GetPathComponents(string path)
    {
        path = NormalizeSlashes(path);
        return PathComponents(path, GetRootLength(path));
    }

    internal static string[] ResolvePathComponents(string path, string currentDirectory)
    {
        path = CombinePaths(currentDirectory, path);
        return PathComponents(path, GetRootLength(path));
    }

    internal static string[] PathComponents(string path, int rootLength)
    {
        var root = PathText.SliceUtf8(path, 0, rootLength);
        var restText = PathText.SliceUtf8(path, rootLength, PathText.ByteLength(path));
        var rest = SplitOnSlash(restText);
        if (rest.Count > 0 && rest[^1].Length == 0)
        {
            rest.RemoveAt(rest.Count - 1);
        }

        rest.Insert(0, root);
        return [.. rest];
    }

    private static List<string> SplitOnSlash(string value)
    {
        var result = new List<string>();
        var start = 0;
        while (true)
        {
            var index = value.IndexOf('/', start);
            if (index < 0)
            {
                result.Add(value[start..]);
                return result;
            }

            result.Add(value[start..index]);
            start = index + 1;
        }
    }

    public static bool IsVolumeCharacter(byte value)
        => value is >= (byte)'a' and <= (byte)'z' or >= (byte)'A' and <= (byte)'Z';

    private static bool IsVolumeCharacter(char value)
        => value < 0x80 && IsVolumeCharacter((byte)value);

    internal static int GetFileUrlVolumeSeparatorEnd(byte[] url, int start)
    {
        if (url.Length <= start)
        {
            return -1;
        }

        var ch0 = url[start];
        if (ch0 == ':')
        {
            return start + 1;
        }

        if (ch0 == '%' && url.Length > start + 2 && url[start + 1] == '3')
        {
            var ch2 = url[start + 2];
            if (ch2 is (byte)'a' or (byte)'A')
            {
                return start + 3;
            }
        }

        return -1;
    }

    private static int GetFileUrlVolumeSeparatorEndInChars(string url, int start)
    {
        if (url.Length <= start)
        {
            return -1;
        }

        var ch0 = url[start];
        if (ch0 == ':')
        {
            return start + 1;
        }

        if (ch0 == '%' && url.Length > start + 2 && url[start + 1] == '3')
        {
            var ch2 = url[start + 2];
            if (ch2 is 'a' or 'A')
            {
                return start + 3;
            }
        }

        return -1;
    }

    /// <summary>
    /// Compares a UTF-16 slice with an ASCII target using Go's simple Unicode
    /// case folding without allocating a substring.
    /// </summary>
    private static bool EqualsAsciiCaseInsensitive(ReadOnlySpan<char> value, ReadOnlySpan<char> ascii)
    {
        var valueIndex = 0;
        var asciiIndex = 0;
        while (valueIndex < value.Length)
        {
            if (asciiIndex >= ascii.Length)
            {
                return false;
            }

            var target = ascii[asciiIndex];
            var ch = value[valueIndex];
            if (ch < 0x80)
            {
                if (ch == target ||
                    ch is >= 'A' and <= 'Z' && ch + ('a' - 'A') == target ||
                    target is >= 'A' and <= 'Z' && target + ('a' - 'A') == ch)
                {
                    valueIndex++;
                    asciiIndex++;
                    continue;
                }

                return false;
            }

            Rune.DecodeFromUtf16(value[valueIndex..], out var rune, out var consumed);
            if (!StringUtilities.GoRunesEqualFold(rune.Value, target))
            {
                return false;
            }

            valueIndex += consumed;
            asciiIndex++;
        }

        return asciiIndex == ascii.Length;
    }

    /// <summary>
    /// Returns the root length in UTF-8 bytes, or the bitwise complement of
    /// that length for URL-like roots. Zero means the path is relative. The
    /// scan preserves Go's UTF-8 byte offsets without materializing the path
    /// as a byte array.
    /// </summary>
    public static int GetEncodedRootLength(string path)
    {
        var charLength = path.Length;
        if (charLength == 0)
        {
            return 0;
        }

        var ch0 = path[0];

        // POSIX or UNC.
        if (ch0 is '/' or '\\')
        {
            if (charLength == 1 || path[1] != ch0)
            {
                return 1;
            }

            const int offset = 2;
            var p1 = path.IndexOf(ch0, offset);
            return p1 < 0
                ? Encoding.UTF8.GetByteCount(path)
                : Encoding.UTF8.GetByteCount(path.AsSpan(0, p1)) + 1;
        }

        // DOS drive.
        if (IsVolumeCharacter(ch0) && charLength > 1 && path[1] == ':')
        {
            if (charLength == 2)
            {
                return 2;
            }

            if (path[2] is '/' or '\\')
            {
                return 3;
            }
        }

        // Untitled and encoded dynamic paths.
        if (ch0 == '^' && charLength > 1 && path[1] == '/')
        {
            var prefix = DynamicURIFileNamePrefix;
            if (path.StartsWith(prefix, StringComparison.Ordinal))
            {
                var schemeEnd = path.IndexOf('/', prefix.Length);
                if (schemeEnd != -1)
                {
                    var authorityStart = schemeEnd + 1;
                    var authorityEnd = path.IndexOf('/', authorityStart);
                    if (authorityEnd != -1)
                    {
                        return Encoding.UTF8.GetByteCount(path.AsSpan(0, authorityEnd)) + 1;
                    }

                    return ~Encoding.UTF8.GetByteCount(path);
                }
            }

            return 2;
        }

        // URL with an authority followed by a slash.
        var schemeEndIndex = path.IndexOf(UrlSchemeSeparator, StringComparison.Ordinal);
        if (schemeEndIndex != -1)
        {
            var authorityStart = schemeEndIndex + UrlSchemeSeparator.Length;
            var authorityEnd = path.IndexOf('/', authorityStart);
            if (authorityEnd != -1)
            {
                var authorityEndByte = Encoding.UTF8.GetByteCount(path.AsSpan(0, authorityEnd));
                // The slash and an ASCII volume character each occupy one byte,
                // and any following UTF-16 character occupies at least one byte,
                // so this character-count guard matches Go's byte-length guard.
                if (EqualsAsciiCaseInsensitive(path.AsSpan(0, schemeEndIndex), "file") &&
                    (authorityEnd == authorityStart ||
                     EqualsAsciiCaseInsensitive(path.AsSpan(authorityStart, authorityEnd - authorityStart), "localhost")) &&
                    charLength > authorityEnd + 2 &&
                    IsVolumeCharacter(path[authorityEnd + 1]))
                {
                    var volumeSeparatorStart = authorityEnd + 2;
                    var volumeSeparatorEnd = GetFileUrlVolumeSeparatorEndInChars(path, volumeSeparatorStart);
                    if (volumeSeparatorEnd != -1)
                    {
                        var volumeSeparatorEndByte = authorityEndByte + 2 + (volumeSeparatorEnd - volumeSeparatorStart);
                        if (volumeSeparatorEnd == charLength)
                        {
                            return ~volumeSeparatorEndByte;
                        }

                        if (path[volumeSeparatorEnd] == '/')
                        {
                            return ~(volumeSeparatorEndByte + 1);
                        }
                    }
                }

                return ~(authorityEndByte + 1);
            }

            return ~Encoding.UTF8.GetByteCount(path);
        }

        return 0;
    }

    /// <summary>Returns the root prefix length in UTF-8 bytes.</summary>
    public static int GetRootLength(string path)
    {
        var rootLength = GetEncodedRootLength(path);
        return rootLength < 0 ? ~rootLength : rootLength;
    }

    public static string GetDirectoryPath(string path)
        => GetDirectoryPathFromNormalized(NormalizeSlashes(path));

    internal static string GetDirectoryPathFromNormalized(string path)
    {
        var rootLength = GetRootLength(path);
        var byteLength = PathText.ByteLength(path);
        if (rootLength == byteLength)
        {
            return path;
        }

        path = RemoveTrailingDirectorySeparator(path);
        var lastSlash = PathText.ByteLastIndexOfByte(path, (byte)'/');
        return PathText.SliceUtf8(path, 0, Math.Max(rootLength, lastSlash));
    }

    public static string GetPathFromPathComponents(IReadOnlyList<string> pathComponents)
    {
        if (pathComponents.Count == 0)
        {
            return string.Empty;
        }

        var root = pathComponents[0];
        if (root.Length != 0)
        {
            root = EnsureTrailingDirectorySeparator(root);
        }

        return root + string.Join("/", pathComponents.Skip(1));
    }

    public static string NormalizeSlashes(string path) => path.Replace('\\', '/');

    internal static string[] ReducePathComponents(IReadOnlyList<string> components)
    {
        if (components.Count == 0)
        {
            return [];
        }

        var reduced = new List<string>(components.Count) { components[0] };
        for (var i = 1; i < components.Count; i++)
        {
            var component = components[i];
            if (component.Length == 0 || component == ".")
            {
                continue;
            }

            if (component == "..")
            {
                if (reduced.Count > 1)
                {
                    if (reduced[^1] != "..")
                    {
                        reduced.RemoveAt(reduced.Count - 1);
                        continue;
                    }
                }
                else if (reduced[0].Length != 0)
                {
                    continue;
                }
            }

            reduced.Add(component);
        }

        return [.. reduced];
    }

    public static string ResolvePath(string path, params string[] paths)
    {
        var combinedPath = paths is { Length: > 0 }
            ? CombinePaths(path, paths)
            : NormalizeSlashes(path);
        return NormalizePath(combinedPath);
    }

    public static string ResolvePathWithoutTrailingDirectorySeparator(string path, params string[] paths)
    {
        var resolved = ResolvePath(path, paths);
        return PathText.ByteLength(resolved) > GetRootLength(resolved)
            ? RemoveTrailingDirectorySeparator(resolved)
            : resolved;
    }

    public static string[] GetNormalizedPathComponents(string path, string currentDirectory)
    {
        var combined = CombinePaths(currentDirectory, path);
        return GetNormalizedPathComponentsFromCombined(combined);
    }

    internal static string[] GetNormalizedPathComponentsFromCombined(string path)
    {
        var bytes = PathText.ToUtf8(path);
        var rootLength = GetRootLength(path);
        var components = new List<string> { PathText.FromUtf8(bytes.AsSpan(0, rootLength)) };
        for (var i = rootLength; i < bytes.Length;)
        {
            while (i < bytes.Length && bytes[i] == '/')
            {
                i++;
            }

            if (i >= bytes.Length)
            {
                break;
            }

            var start = i;
            while (i < bytes.Length && bytes[i] != '/')
            {
                i++;
            }

            var component = PathText.FromUtf8(bytes.AsSpan(start, i - start));
            if (component.Length == 0 || component == ".")
            {
                continue;
            }

            if (component == "..")
            {
                if (components.Count > 1)
                {
                    if (components[^1] != "..")
                    {
                        components.RemoveAt(components.Count - 1);
                        continue;
                    }
                }
                else if (components[0].Length != 0)
                {
                    continue;
                }
            }

            components.Add(component);
        }

        return [.. components];
    }

    public static string GetNormalizedAbsolutePath(string fileName, RootedDirectoryPath currentDirectory)
    {
        if (GetRootLength(fileName) == 0 && currentDirectory.Value.Length != 0)
        {
            fileName = CombinePaths(currentDirectory.AsString(), fileName);
        }
        else
        {
            fileName = NormalizeSlashes(fileName);
        }

        return GetNormalizedAbsolutePathFromNormalizedSlashes(fileName);
    }

    internal static string GetNormalizedAbsolutePathFromDirectory(string fileName, RootedDirectoryPath currentDirectory)
    {
        if (GetRootLength(fileName) == 0 && currentDirectory.Value.Length != 0)
        {
            fileName = fileName.Length == 0
                ? currentDirectory.AsString()
                : AppendPathToDirectory(currentDirectory, NormalizeSlashes(fileName));
        }
        else
        {
            fileName = NormalizeSlashes(fileName);
        }

        return GetNormalizedAbsolutePathFromNormalizedSlashes(fileName);
    }

    internal static string GetNormalizedAbsolutePathFromNormalizedSlashes(string fileName)
    {
        var rootLength = GetRootLength(fileName);
        if (SimpleNormalizePath(fileName, out var simpleNormalized))
        {
            var length = PathText.ByteLength(simpleNormalized);
            if (length > rootLength)
            {
                return RemoveTrailingDirectorySeparator(simpleNormalized);
            }

            if (length == rootLength && rootLength != 0)
            {
                return EnsureTrailingDirectorySeparator(simpleNormalized);
            }

            return simpleNormalized;
        }

        var bytes = PathText.ToUtf8(fileName);
        var lengthBytes = bytes.Length;
        var root = PathText.SliceBytes(bytes, 0, rootLength);
        var changed = false;
        byte[] normalized = [];
        var index = rootLength;
        var normalizedUpTo = index;
        var seenNonDotDotSegment = rootLength != 0;
        while (index < lengthBytes)
        {
            var segmentStart = index;
            var ch = bytes[index];
            while (ch == '/')
            {
                index++;
                if (index < lengthBytes)
                {
                    ch = bytes[index];
                }
                else
                {
                    break;
                }
            }

            if (index > segmentStart)
            {
                if (!changed)
                {
                    normalized = PathText.SliceBytes(bytes, 0, Math.Max(rootLength, segmentStart - 1));
                    changed = true;
                }

                if (index == lengthBytes)
                {
                    break;
                }

                segmentStart = index;
            }

            var segmentEnd = PathText.IndexOfByte(bytes, (byte)'/', index + 1);
            if (segmentEnd == -1)
            {
                segmentEnd = lengthBytes;
            }

            var segmentLength = segmentEnd - segmentStart;
            if (segmentLength == 1 && bytes[index] == '.')
            {
                if (!changed)
                {
                    normalized = PathText.SliceBytes(bytes, 0, normalizedUpTo);
                    changed = true;
                }
            }
            else if (segmentLength == 2 && bytes[index] == '.' && bytes[index + 1] == '.')
            {
                if (!seenNonDotDotSegment)
                {
                    if (changed)
                    {
                        normalized = normalized.Length == rootLength
                            ? PathText.ConcatBytes(normalized, ".."u8)
                            : PathText.ConcatBytes(normalized, "/.."u8);
                    }
                    else
                    {
                        normalizedUpTo = index + 2;
                    }
                }
                else if (!changed)
                {
                    if (normalizedUpTo - 1 >= 0)
                    {
                        var lastSlash = PathText.LastIndexOfByte(bytes, (byte)'/', normalizedUpTo - 1);
                        normalized = PathText.SliceBytes(bytes, 0, Math.Max(rootLength, lastSlash));
                    }
                    else
                    {
                        normalized = PathText.SliceBytes(bytes, 0, normalizedUpTo);
                    }

                    changed = true;
                    seenNonDotDotSegment = (normalized.Length != rootLength || rootLength != 0) &&
                        !normalized.AsSpan().SequenceEqual(".."u8) &&
                        !EndsWithAscii(normalized, "/.."u8);
                }
                else
                {
                    var lastSlash = PathText.LastIndexOfByte(normalized, (byte)'/');
                    if (lastSlash != -1)
                    {
                        normalized = PathText.SliceBytes(normalized, 0, Math.Max(rootLength, lastSlash));
                    }
                    else
                    {
                        normalized = root;
                    }

                    seenNonDotDotSegment = (normalized.Length != rootLength || rootLength != 0) &&
                        !normalized.AsSpan().SequenceEqual(".."u8) &&
                        !EndsWithAscii(normalized, "/.."u8);
                }
            }
            else if (changed)
            {
                if (normalized.Length != rootLength)
                {
                    normalized = PathText.ConcatBytes(normalized, "/"u8);
                }

                seenNonDotDotSegment = true;
                normalized = PathText.ConcatBytes(normalized, bytes.AsSpan(segmentStart, segmentEnd - segmentStart));
            }
            else
            {
                seenNonDotDotSegment = true;
                normalizedUpTo = segmentEnd;
            }

            index = segmentEnd + 1;
        }

        if (changed)
        {
            return PathText.FromUtf8(normalized);
        }

        if (lengthBytes > rootLength)
        {
            return RemoveTrailingDirectorySeparators(fileName);
        }

        if (lengthBytes == rootLength)
        {
            return EnsureTrailingDirectorySeparator(fileName);
        }

        return fileName;
    }

    private static bool EndsWithAscii(ReadOnlySpan<byte> value, ReadOnlySpan<byte> suffix)
        => value.Length >= suffix.Length && value[^suffix.Length..].SequenceEqual(suffix);

    internal static bool SimpleNormalizePath(string path, out string normalized)
    {
        if (!HasRelativePathSegment(path))
        {
            normalized = path;
            return true;
        }

        var simplified = path.Replace("/./", "/", StringComparison.Ordinal);
        var trimmed = simplified.StartsWith("./", StringComparison.Ordinal) ? simplified[2..] : simplified;
        if (!string.Equals(trimmed, path, StringComparison.Ordinal) &&
            !HasRelativePathSegment(trimmed) &&
            !(!string.Equals(trimmed, simplified, StringComparison.Ordinal) && trimmed.StartsWith('/')))
        {
            normalized = trimmed;
            return true;
        }

        normalized = string.Empty;
        return false;
    }

    internal static bool HasRelativePathSegment(string path)
    {
        var length = path.Length;
        if (length == 0)
        {
            return false;
        }

        if (path == "." || path == "..")
        {
            return true;
        }

        if (path[0] == '.')
        {
            if (length >= 2 && path[1] == '/') return true;
            if (length >= 3 && path[1] == '.' && path[2] == '/') return true;
        }

        if (path[length - 1] == '.')
        {
            if (length >= 2 && path[length - 2] == '/') return true;
            if (length >= 3 && path[length - 2] == '.' && path[length - 3] == '/') return true;
        }

        var previousSlash = false;
        var segmentLength = 0;
        var dotCount = 0;
        foreach (var ch in path)
        {
            if (ch == '/')
            {
                if (previousSlash || (segmentLength == 1 && dotCount == 1) || (segmentLength == 2 && dotCount == 2))
                {
                    return true;
                }

                previousSlash = true;
                segmentLength = 0;
                dotCount = 0;
                continue;
            }

            if (ch == '.')
            {
                if (dotCount >= 0) dotCount++;
            }
            else
            {
                dotCount = -1;
            }

            segmentLength++;
            previousSlash = false;
        }

        return (segmentLength == 1 && dotCount == 1) || (segmentLength == 2 && dotCount == 2);
    }

    public static string NormalizePath(string path)
    {
        path = NormalizeSlashes(path);
        var normalized = GetNormalizedAbsolutePathFromNormalizedSlashes(path);
        if (normalized.Length != 0 && HasTrailingDirectorySeparator(path))
        {
            normalized = EnsureTrailingDirectorySeparator(normalized);
        }

        return normalized;
    }

    internal static string TrimRuneCount(string value, int runeCount) => PathText.TrimRuneCount(value, runeCount);

    /// <summary>
    /// Produces the case-insensitive file-name key while keeping U+0130 and
    /// other special Unicode characters distinct as required by TypeScript.
    /// </summary>
    public static string ToFileNameLowerCase(string fileName)
    {
        const int IWithDot = 0x0130;
        var ascii = true;
        var needsLower = false;
        foreach (var ch in fileName)
        {
            if (ch >= 0x80)
            {
                ascii = false;
                break;
            }

            if (ch is >= 'A' and <= 'Z')
            {
                needsLower = true;
            }
        }

        if (ascii)
        {
            return needsLower ? PathText.ToLowerAscii(fileName) : fileName;
        }

        var builder = new StringBuilder(fileName.Length);
        foreach (var rune in fileName.EnumerateRunes())
        {
            if (rune.Value == IWithDot)
            {
                builder.Append(rune.ToString());
            }
            else
            {
                builder.Append(StringUtilities.GoToLower(rune).ToString());
            }
        }

        return builder.ToString();
    }

    public static string RemoveTrailingDirectorySeparator(string path)
        => HasTrailingDirectorySeparator(path) ? path[..^1] : path;

    internal static string RemoveTrailingDirectorySeparators(string path)
    {
        while (HasTrailingDirectorySeparator(path))
        {
            path = RemoveTrailingDirectorySeparator(path);
        }

        return path;
    }

    public static string EnsureTrailingDirectorySeparator(string path)
        => HasTrailingDirectorySeparator(path) ? path : path + DirectorySeparator;

    public static string[] GetPathComponentsRelativeTo(string from, string to, CaseSensitivity caseSensitivity)
        => GetPathComponentsRelativeTo(
            ReducePathComponents(GetPathComponents(from)),
            ReducePathComponents(GetPathComponents(to)),
            caseSensitivity);

    internal static string[] ResolvePathComponentsRelativeTo(
        string from,
        string to,
        RootedDirectoryPath currentDirectory,
        CaseSensitivity caseSensitivity)
        => GetPathComponentsRelativeTo(
            ReducePathComponents(ResolvePathComponents(from, currentDirectory.AsString())),
            ReducePathComponents(ResolvePathComponents(to, currentDirectory.AsString())),
            caseSensitivity);

    internal static string[] GetPathComponentsRelativeTo(
        IReadOnlyList<string> fromComponents,
        IReadOnlyList<string> toComponents,
        CaseSensitivity caseSensitivity)
    {
        var start = 0;
        var maxCommonComponents = Math.Min(fromComponents.Count, toComponents.Count);
        var stringEqualer = caseSensitivity.GetEqualityComparer();
        for (; start < maxCommonComponents; start++)
        {
            var fromComponent = fromComponents[start];
            var toComponent = toComponents[start];
            if (start == 0)
            {
                if (!PathText.EqualsCaseInsensitive(fromComponent, toComponent))
                {
                    break;
                }
            }
            else if (!stringEqualer(fromComponent, toComponent))
            {
                break;
            }
        }

        if (start == 0)
        {
            return toComponents.ToArray();
        }

        var numDotDotSlashes = fromComponents.Count - start;
        var result = new string[1 + numDotDotSlashes + toComponents.Count - start];
        result[0] = string.Empty;
        var resultIndex = 1;
        for (var i = 0; i < numDotDotSlashes; i++)
        {
            result[resultIndex++] = "..";
        }

        for (var i = start; i < toComponents.Count; i++)
        {
            result[resultIndex++] = toComponents[i];
        }

        return result;
    }

    public static string GetRelativePathFromDirectory(string fromDirectory, string to, CaseSensitivity caseSensitivity)
    {
        if ((GetRootLength(fromDirectory) > 0) != (GetRootLength(to) > 0))
        {
            throw new InvalidOperationException("Paths must either both be absolute or both be relative.");
        }

        return GetPathFromPathComponents(GetPathComponentsRelativeTo(fromDirectory, to, caseSensitivity));
    }

    public static string ResolveRelativePathFromDirectory(
        string fromDirectory,
        string to,
        RootedDirectoryPath currentDirectory,
        CaseSensitivity caseSensitivity)
    {
        if ((GetRootLength(fromDirectory) > 0) != (GetRootLength(to) > 0))
        {
            throw new InvalidOperationException("Paths must either both be absolute or both be relative.");
        }

        return GetPathFromPathComponents(ResolvePathComponentsRelativeTo(fromDirectory, to, currentDirectory, caseSensitivity));
    }

    public static string GetRelativePathFromFile(string from, string to, CaseSensitivity caseSensitivity)
        => EnsurePathIsNonModuleName(GetRelativePathFromDirectory(GetDirectoryPath(from), to, caseSensitivity));

    public static string ConvertToRelativePath(
        string absoluteOrRelativePath,
        RootedDirectoryPath currentDirectory,
        CaseSensitivity caseSensitivity)
    {
        if (!IsRootedDiskPath(absoluteOrRelativePath))
        {
            return absoluteOrRelativePath;
        }

        return ResolveRelativePathToDirectoryOrUrl(
            currentDirectory.AsString(),
            absoluteOrRelativePath,
            isAbsolutePathAnUrl: false,
            currentDirectory,
            caseSensitivity);
    }

    public static string GetRelativePathToDirectoryOrUrl(
        string directoryPathOrUrl,
        string relativeOrAbsolutePath,
        bool isAbsolutePathAnUrl,
        CaseSensitivity caseSensitivity)
    {
        var pathComponents = GetPathComponentsRelativeTo(directoryPathOrUrl, relativeOrAbsolutePath, caseSensitivity);
        return GetRelativePathToDirectoryOrUrlCore(pathComponents, isAbsolutePathAnUrl);
    }

    public static string ResolveRelativePathToDirectoryOrUrl(
        string directoryPathOrUrl,
        string relativeOrAbsolutePath,
        bool isAbsolutePathAnUrl,
        RootedDirectoryPath currentDirectory,
        CaseSensitivity caseSensitivity)
    {
        var pathComponents = ResolvePathComponentsRelativeTo(
            directoryPathOrUrl,
            relativeOrAbsolutePath,
            currentDirectory,
            caseSensitivity);
        return GetRelativePathToDirectoryOrUrlCore(pathComponents, isAbsolutePathAnUrl);
    }

    internal static string GetRelativePathToDirectoryOrUrlCore(string[] pathComponents, bool isAbsolutePathAnUrl)
    {
        var firstComponent = pathComponents[0];
        if (isAbsolutePathAnUrl && IsRootedDiskPath(firstComponent))
        {
            var prefix = firstComponent[0] == DirectorySeparator ? "file://" : "file:///";
            pathComponents[0] = prefix + firstComponent;
        }

        return GetPathFromPathComponents(pathComponents);
    }

    /// <summary>Gets the path portion following the last non-terminal separator.</summary>
    public static string GetBaseFileName(string path) => GetBaseFileNameFromNormalized(NormalizeSlashes(path));

    internal static string GetBaseFileNameFromNormalized(string path)
    {
        var rootLength = GetRootLength(path);
        var length = PathText.ByteLength(path);
        if (rootLength == length)
        {
            return string.Empty;
        }

        path = RemoveTrailingDirectorySeparator(path);
        var start = Math.Max(GetRootLength(path), PathText.ByteLastIndexOfByte(path, (byte)'/') + 1);
        return PathText.SliceUtf8(path, start, PathText.ByteLength(path));
    }

    public static string GetAnyExtensionFromPath(
        string path,
        IReadOnlyList<string>? extensions,
        CaseSensitivity caseSensitivity)
    {
        if (extensions is { Count: > 0 })
        {
            return GetAnyExtensionFromPathWorker(
                RemoveTrailingDirectorySeparator(path),
                extensions,
                caseSensitivity.GetEqualityComparer());
        }

        return GetAnyExtensionFromNormalizedPath(NormalizeSlashes(path));
    }

    internal static string GetAnyExtensionFromNormalizedPath(string path)
    {
        var baseFileName = GetBaseFileNameFromNormalized(path);
        var extensionIndex = baseFileName.LastIndexOf('.');
        return extensionIndex >= 0 ? baseFileName[extensionIndex..] : string.Empty;
    }

    public static string GetLongestExtensionFromPath(
        string path,
        IReadOnlyList<string>? extensions,
        CaseSensitivity caseSensitivity)
    {
        path = RemoveTrailingDirectorySeparator(path);
        var comparer = caseSensitivity.GetEqualityComparer();
        var longest = string.Empty;
        if (extensions is null)
        {
            return longest;
        }

        foreach (var extension in extensions)
        {
            if (PathText.ByteLength(extension) > PathText.ByteLength(longest))
            {
                var matched = TryGetExtensionFromPath(path, extension, comparer);
                if (matched.Length != 0)
                {
                    longest = matched;
                }
            }
        }

        return longest;
    }

    internal static string GetAnyExtensionFromPathWorker(
        string path,
        IReadOnlyList<string> extensions,
        Func<string, string, bool> stringEqualityComparer)
    {
        foreach (var extension in extensions)
        {
            var result = TryGetExtensionFromPath(path, extension, stringEqualityComparer);
            if (result.Length != 0)
            {
                return result;
            }
        }

        return string.Empty;
    }

    internal static string TryGetExtensionFromPath(
        string path,
        string extension,
        Func<string, string, bool> stringEqualityComparer)
    {
        if (!extension.StartsWith('.'))
        {
            extension = "." + extension;
        }

        if (path.Length >= extension.Length && path[path.Length - extension.Length] == '.')
        {
            var pathExtension = path[(path.Length - extension.Length)..];
            if (stringEqualityComparer(pathExtension, extension))
            {
                return pathExtension;
            }
        }

        return string.Empty;
    }

    public static bool PathIsRelative(string path)
    {
        if (path is "." or "..")
        {
            return true;
        }

        if (path.Length >= 2 && path[0] == '.' && IsAnyDirectorySeparator(path[1]))
        {
            return true;
        }

        return path.Length >= 3 && path[0] == '.' && path[1] == '.' && IsAnyDirectorySeparator(path[2]);
    }

    public static string EnsurePathIsNonModuleName(string path)
        => !PathIsAbsolute(path) && !PathIsRelative(path) ? "./" + path : path;

    public static bool IsExternalModuleNameRelative(string moduleName)
        => PathIsRelative(moduleName) || IsRootedDiskPath(moduleName);

    public static int ComparePathsRelativeTo(
        string a,
        string b,
        RootedDirectoryPath currentDirectory,
        CaseSensitivity caseSensitivity)
    {
        a = CombinePaths(currentDirectory.AsString(), a);
        b = CombinePaths(currentDirectory.AsString(), b);
        return ComparePaths(a, b, caseSensitivity);
    }

    public static int ComparePaths(string a, string b, CaseSensitivity caseSensitivity)
    {
        a = CombinePaths(string.Empty, a);
        b = CombinePaths(string.Empty, b);
        if (string.Equals(a, b, StringComparison.Ordinal))
        {
            return 0;
        }

        if (a.Length == 0)
        {
            return -1;
        }

        if (b.Length == 0)
        {
            return 1;
        }

        var aRootLength = GetRootLength(a);
        var bRootLength = GetRootLength(b);
        var result = PathText.CompareCaseInsensitive(
            PathText.SliceUtf8(a, 0, aRootLength),
            PathText.SliceUtf8(b, 0, bRootLength));
        if (result != 0)
        {
            return result;
        }

        var aRest = PathText.SliceUtf8(a, aRootLength, PathText.ByteLength(a));
        var bRest = PathText.SliceUtf8(b, bRootLength, PathText.ByteLength(b));
        if (!HasRelativePathSegment(aRest) && !HasRelativePathSegment(bRest))
        {
            return caseSensitivity.GetComparer()(aRest, bRest);
        }

        var aComponents = ReducePathComponents(GetPathComponents(a));
        var bComponents = ReducePathComponents(GetPathComponents(b));
        var sharedLength = Math.Min(aComponents.Length, bComponents.Length);
        var comparer = caseSensitivity.GetComparer();
        for (var i = 1; i < sharedLength; i++)
        {
            result = comparer(aComponents[i], bComponents[i]);
            if (result != 0)
            {
                return result;
            }
        }

        return aComponents.Length.CompareTo(bComponents.Length);
    }

    public static bool ContainsPath(string parent, string child, CaseSensitivity caseSensitivity)
    {
        parent = CombinePaths(string.Empty, parent);
        child = CombinePaths(string.Empty, child);
        if (parent.Length == 0 || child.Length == 0)
        {
            return false;
        }

        if (string.Equals(parent, child, StringComparison.Ordinal))
        {
            return true;
        }

        var parentComponents = ReducePathComponents(GetPathComponents(parent));
        var childComponents = ReducePathComponents(GetPathComponents(child));
        if (childComponents.Length < parentComponents.Length)
        {
            return false;
        }

        var componentComparer = caseSensitivity.GetEqualityComparer();
        for (var i = 0; i < parentComponents.Length; i++)
        {
            var equal = i == 0
                ? PathText.EqualsCaseInsensitive(parentComponents[i], childComponents[i])
                : componentComparer(parentComponents[i], childComponents[i]);
            if (!equal)
            {
                return false;
            }
        }

        return true;
    }

    public static bool FileExtensionIs(string path, string extension)
        => path.Length > extension.Length && path.EndsWith(extension, StringComparison.Ordinal);

    public static T ForEachAncestorDirectoryStoppingAtGlobalCache<T>(
        string globalCacheLocation,
        string directory,
        Func<string, (T Result, bool Stop)> callback)
    {
        var (result, _) = ForEachAncestorDirectory(directory, ancestorDirectory =>
        {
            var (innerResult, stop) = callback(ancestorDirectory);
            return (innerResult, stop || string.Equals(ancestorDirectory, globalCacheLocation, StringComparison.Ordinal));
        });
        return result;
    }

    public static (T Result, bool Ok) ForEachAncestorDirectory<T>(
        string directory,
        Func<string, (T Result, bool Stop)> callback)
    {
        while (true)
        {
            var (result, stop) = callback(directory);
            if (stop)
            {
                return (result, true);
            }

            var parentPath = GetDirectoryPath(directory);
            if (string.Equals(parentPath, directory, StringComparison.Ordinal))
            {
                return (default!, false);
            }

            directory = parentPath;
        }
    }

    public static bool HasExtension(string fileName) => GetBaseFileName(fileName).Contains('.');

    public static (string Volume, string Remainder, bool Ok) SplitVolumePath(string path)
    {
        if (path.Length >= 2 &&
            (path[0] is >= 'a' and <= 'z' or >= 'A' and <= 'Z') &&
            path[1] == ':')
        {
            return (PathText.ToLowerAscii(path[..2]), path[2..], true);
        }

        return (string.Empty, path, false);
    }

    internal static (string[]? Parents, HashSet<string>? Ignored) GetCommonParents(
        IReadOnlyList<string>? paths,
        int minComponents,
        Func<string, string[]> getPathComponents,
        CaseSensitivity caseSensitivity)
    {
        if (minComponents < 1)
        {
            throw new InvalidOperationException("minComponents must be at least 1.");
        }

        if (paths is null || paths.Count == 0)
        {
            return (null, null);
        }

        if (paths.Count == 1)
        {
            if (ReducePathComponents(getPathComponents(paths[0])).Length < minComponents)
            {
                return (null, new HashSet<string>(StringComparer.Ordinal) { paths[0] });
            }

            return (paths.ToArray(), null);
        }

        var ignored = new HashSet<string>(StringComparer.Ordinal);
        var pathComponents = new List<string[]>();
        foreach (var path in paths)
        {
            var components = ReducePathComponents(getPathComponents(path));
            if (components.Length < minComponents)
            {
                ignored.Add(path);
            }
            else
            {
                pathComponents.Add(components);
            }
        }

        var results = GetCommonParentsWorker(pathComponents, minComponents, caseSensitivity);
        var resultPaths = new string[results.Count];
        for (var i = 0; i < results.Count; i++)
        {
            resultPaths[i] = GetPathFromPathComponents(results[i]);
        }

        return (resultPaths, ignored);
    }

    internal static List<string[]> GetCommonParentsWorker(
        IReadOnlyList<string[]> componentGroups,
        int minComponents,
        CaseSensitivity caseSensitivity)
    {
        if (componentGroups.Count == 0)
        {
            return [];
        }

        var maxDepth = componentGroups[0].Length;
        for (var i = 1; i < componentGroups.Count; i++)
        {
            maxDepth = Math.Min(maxDepth, componentGroups[i].Length);
        }

        var equality = caseSensitivity.GetEqualityComparer();
        for (var lastCommonIndex = 0; lastCommonIndex < maxDepth; lastCommonIndex++)
        {
            var candidate = componentGroups[0][lastCommonIndex];
            for (var groupIndex = 1; groupIndex < componentGroups.Count; groupIndex++)
            {
                var components = componentGroups[groupIndex];
                if (equality(candidate, components[lastCommonIndex]))
                {
                    continue;
                }

                if (lastCommonIndex < minComponents)
                {
                    var orderedGroups = new List<string>();
                    var newGroups = new Dictionary<string, (string[] Head, List<string[]> Tails)>(StringComparer.Ordinal);
                    foreach (var group in componentGroups)
                    {
                        var key = caseSensitivity.Canonicalize(group[lastCommonIndex]);
                        if (!newGroups.TryGetValue(key, out var entry))
                        {
                            orderedGroups.Add(key);
                            entry = ([], []);
                        }

                        entry.Head = group[..(lastCommonIndex + 1)];
                        entry.Tails.Add(group[(lastCommonIndex + 1)..]);
                        newGroups[key] = entry;
                    }

                    orderedGroups.Sort(PathText.CompareOrdinal);
                    var result = new List<string[]>();
                    foreach (var key in orderedGroups)
                    {
                        var group = newGroups[key];
                        var subResults = GetCommonParentsWorker(
                            group.Tails,
                            minComponents - (lastCommonIndex + 1),
                            caseSensitivity);
                        foreach (var subResult in subResults)
                        {
                            result.Add(subResult.Length == 0
                                ? [.. group.Head]
                                : [.. group.Head, .. subResult]);
                        }
                    }

                    return result;
                }

                return [[.. componentGroups[0][..lastCommonIndex]]];
            }
        }

        return [[.. componentGroups[0][..maxDepth]]];
    }

    public static bool StartsWithDirectory(string fileName, string directoryName, CaseSensitivity caseSensitivity)
    {
        if (directoryName.Length == 0)
        {
            return false;
        }

        var canonicalFileName = caseSensitivity.Canonicalize(fileName);
        var canonicalDirectoryName = caseSensitivity.Canonicalize(directoryName);
        if (canonicalDirectoryName.EndsWith('/'))
        {
            canonicalDirectoryName = canonicalDirectoryName[..^1];
        }

        if (canonicalDirectoryName.EndsWith('\\'))
        {
            canonicalDirectoryName = canonicalDirectoryName[..^1];
        }

        return canonicalFileName.StartsWith(canonicalDirectoryName + "/", StringComparison.Ordinal) ||
            canonicalFileName.StartsWith(canonicalDirectoryName + "\\", StringComparison.Ordinal);
    }

    public static int CompareNumberOfDirectorySeparators(string path1, string path2)
    {
        static int CountSlashes(string value)
        {
            var count = 0;
            foreach (var ch in value)
            {
                if (ch == '/') count++;
            }

            return count;
        }

        return CountSlashes(path1).CompareTo(CountSlashes(path2));
    }
}
