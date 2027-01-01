// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/tspath/path.go, rooted_path.go, pathkey.go, dynamic.go, and
// tsc/internal/stringutil/compare.go.
// Apache-2.0 modifications: provides the rooted path value types and the path
// operations used by Vfs while the adjacent TypeScriptCS.TsPath package is
// unavailable. Public shapes follow the upstream tspath contracts needed by
// Vfs; integration can replace these definitions with the full TsPath slice.

using System.Text;

namespace TypeScriptCS.Vfs;

/// <summary>Controls canonical path comparison and identity. The zero value is case-insensitive.</summary>
public enum CaseSensitivity : byte
{
    /// <summary>Path comparison is case-insensitive.</summary>
    CaseInsensitive = 0,

    /// <summary>Path comparison is case-sensitive outside the root.</summary>
    CaseSensitive = 1,
}

/// <summary>A canonical key for a rooted, normalized path under a fixed case sensitivity.</summary>
public readonly struct PathKey : IEquatable<PathKey>
{
    private readonly string? _value;

    /// <summary>Initializes a path key from already canonical text.</summary>
    public PathKey(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        _value = value;
    }

    /// <summary>Returns the canonical key text; the default value returns an empty string.</summary>
    public string AsString() => _value ?? string.Empty;

    /// <summary>Returns the canonical key text.</summary>
    public override string ToString() => AsString();

    public bool Equals(PathKey other) => string.Equals(AsString(), other.AsString(), StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is PathKey other && Equals(other);

    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(AsString());

    public static bool operator ==(PathKey left, PathKey right) => left.Equals(right);

    public static bool operator !=(PathKey left, PathKey right) => !left.Equals(right);
}

/// <summary>
/// A rooted, slash-normalized, lexically normalized path that may identify
/// either a file or a directory. It preserves path casing and treats the empty
/// value as a valid sentinel.
/// </summary>
public readonly struct RootedPath : IEquatable<RootedPath>
{
    private readonly string? _value;

    /// <summary>Wraps path text that already satisfies the rooted-path invariant.</summary>
    public RootedPath(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        _value = value;
    }

    /// <summary>Wraps a string as a rooted path, matching assignment of an untyped Go string constant.</summary>
    public static implicit operator RootedPath(string value) => new(value);

    /// <summary>Returns the path text; the default value returns an empty string.</summary>
    public string AsString() => _value ?? string.Empty;

    /// <summary>Returns this rooted path.</summary>
    public RootedPath AsPath() => this;

    /// <summary>Returns the case-sensitive lexical ordering of the normalized path text.</summary>
    public int Compare(RootedPath other) => PathUtilities.CompareStringsCaseSensitive(AsString(), other.AsString());

    /// <summary>Returns the parent directory, or the path itself for a root.</summary>
    public RootedDirectoryPath Directory()
    {
        string path = AsString();
        int rootLength = PathUtilities.GetRootLength(path);
        if (rootLength == path.Length)
        {
            return new RootedDirectoryPath(path);
        }

        path = PathUtilities.RemoveTrailingDirectorySeparator(path);
        int separator = path.LastIndexOf('/');
        return new RootedDirectoryPath(path[..Math.Max(rootLength, separator)]);
    }

    /// <summary>Returns the root prefix and the relative suffix after that root.</summary>
    public (RootedDirectoryPath Root, string RelativePath) RootAndRelativePath()
    {
        string path = AsString();
        int rootLength = PathUtilities.GetRootLength(path);
        return (new RootedDirectoryPath(path[..rootLength]), path[rootLength..]);
    }

    /// <summary>Returns the final path element, or an empty string for a root.</summary>
    public string BaseName()
    {
        string path = AsString();
        int rootLength = PathUtilities.GetRootLength(path);
        if (rootLength == path.Length)
        {
            return string.Empty;
        }

        path = PathUtilities.RemoveTrailingDirectorySeparator(path);
        int separator = path.LastIndexOf('/');
        int start = Math.Max(PathUtilities.GetRootLength(path), separator + 1);
        return path[start..];
    }

    /// <summary>Returns whether this path uses the encoded dynamic-file name prefix.</summary>
    public bool IsDynamic() => PathUtilities.IsEncodedDynamicFileName(AsString());

    public bool Equals(RootedPath other) => string.Equals(AsString(), other.AsString(), StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is RootedPath other && Equals(other);

    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(AsString());

    public override string ToString() => AsString();

    public static bool operator ==(RootedPath left, RootedPath right) => left.Equals(right);

    public static bool operator !=(RootedPath left, RootedPath right) => !left.Equals(right);
}

/// <summary>A rooted path with file intent; it does not assert that the path exists or is a file.</summary>
public readonly struct RootedFilePath : IEquatable<RootedFilePath>
{
    private readonly string? _value;

    /// <summary>Wraps path text that already satisfies the rooted-path invariant.</summary>
    public RootedFilePath(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        _value = value;
    }

    /// <summary>Wraps a string as a rooted file path, matching assignment of an untyped Go string constant.</summary>
    public static implicit operator RootedFilePath(string value) => new(value);

    /// <summary>Gives a rooted path file intent without changing its text.</summary>
    public static RootedFilePath FromPath(RootedPath path) => new(path.AsString());

    /// <summary>Returns the path text; the default value returns an empty string.</summary>
    public string AsString() => _value ?? string.Empty;

    /// <summary>Returns the path as an undifferentiated rooted path.</summary>
    public RootedPath AsPath() => new(AsString());

    /// <summary>Returns the case-sensitive lexical ordering of the normalized path text.</summary>
    public int Compare(RootedFilePath other) => PathUtilities.CompareStringsCaseSensitive(AsString(), other.AsString());

    /// <summary>Returns the parent directory, or the path itself for a root.</summary>
    public RootedDirectoryPath Directory() => AsPath().Directory();

    /// <summary>Returns the root prefix and the relative suffix after that root.</summary>
    public (RootedDirectoryPath Root, string RelativePath) RootAndRelativePath() => AsPath().RootAndRelativePath();

    /// <summary>Returns the final path element, or an empty string for a root.</summary>
    public string BaseName() => AsPath().BaseName();

    public bool Equals(RootedFilePath other) => string.Equals(AsString(), other.AsString(), StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is RootedFilePath other && Equals(other);

    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(AsString());

    public override string ToString() => AsString();

    public static bool operator ==(RootedFilePath left, RootedFilePath right) => left.Equals(right);

    public static bool operator !=(RootedFilePath left, RootedFilePath right) => !left.Equals(right);
}

/// <summary>
/// A rooted path with directory intent. It does not assert that the path exists,
/// is a directory, or has a trailing separator.
/// </summary>
public readonly struct RootedDirectoryPath : IEquatable<RootedDirectoryPath>
{
    private readonly string? _value;

    /// <summary>Wraps path text that already satisfies the rooted-path invariant.</summary>
    public RootedDirectoryPath(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        _value = value;
    }

    /// <summary>Wraps a string as a rooted directory path, matching assignment of an untyped Go string constant.</summary>
    public static implicit operator RootedDirectoryPath(string value) => new(value);

    /// <summary>Gives a rooted path directory intent without changing its text.</summary>
    public static RootedDirectoryPath FromPath(RootedPath path) => new(path.AsString());

    /// <summary>Returns the path text; the default value returns an empty string.</summary>
    public string AsString() => _value ?? string.Empty;

    /// <summary>Returns the directory path as an undifferentiated rooted path.</summary>
    public RootedPath AsPath() => new(AsString());

    /// <summary>Returns the case-sensitive lexical ordering of the normalized path text.</summary>
    public int Compare(RootedDirectoryPath other) => PathUtilities.CompareStringsCaseSensitive(AsString(), other.AsString());

    /// <summary>Returns the final path element, or an empty string for a root.</summary>
    public string BaseName() => AsPath().BaseName();

    /// <summary>Resolves <paramref name="path"/> from this directory and gives it file intent.</summary>
    public RootedFilePath ResolveFile(string path) => new(Resolve(path));

    /// <summary>Resolves <paramref name="path"/> from this directory and gives it directory intent.</summary>
    public RootedDirectoryPath ResolveDirectory(string path)
    {
        string resolved = Resolve(path);
        return path.Length == 0 ? this : new RootedDirectoryPath(resolved);
    }

    private string Resolve(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        string directory = AsString();
        if (directory.Length == 0)
        {
            throw new InvalidOperationException("cannot resolve from an empty directory name");
        }

        if (path.Length == 0)
        {
            return directory;
        }

        if (PathUtilities.HasRootedUrlSuffix(path) ||
            (PathUtilities.GetEncodedRootLength(path) == 0 &&
             PathUtilities.HasUrlRoot(directory) &&
             (path.Contains('?') || path.Contains('#'))))
        {
            throw new InvalidOperationException("path must not contain a URL query or fragment");
        }

        string combined = PathUtilities.GetRootLength(path) == 0
            ? PathUtilities.AppendPath(directory, path)
            : path;
        return PathUtilities.NormalizeAbsolute(combined);
    }

    public bool Equals(RootedDirectoryPath other) => string.Equals(AsString(), other.AsString(), StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is RootedDirectoryPath other && Equals(other);

    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(AsString());

    public override string ToString() => AsString();

    public static bool operator ==(RootedDirectoryPath left, RootedDirectoryPath right) => left.Equals(right);

    public static bool operator !=(RootedDirectoryPath left, RootedDirectoryPath right) => !left.Equals(right);
}

/// <summary>Implements the case-sensitivity operations used by <see cref="Vfs.WalkDir"/>.</summary>
public static class CaseSensitivityExtensions
{
    /// <summary>Reports whether paths are case-sensitive.</summary>
    public static bool IsCaseSensitive(this CaseSensitivity sensitivity) => sensitivity == CaseSensitivity.CaseSensitive;

    /// <summary>Reports whether paths are case-insensitive.</summary>
    public static bool IsCaseInsensitive(this CaseSensitivity sensitivity) => sensitivity == CaseSensitivity.CaseInsensitive;

    /// <summary>Applies this sensitivity to text used for path comparison or keys.</summary>
    public static string Canonicalize(this CaseSensitivity sensitivity, string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return sensitivity.IsCaseSensitive() ? text : PathUtilities.ToFileNameLowerCase(text);
    }

    /// <summary>Returns the canonical key for an already rooted, normalized path.</summary>
    public static PathKey PathKey(this CaseSensitivity sensitivity, RootedPath path)
    {
        string text = path.AsString();
        if (PathUtilities.IsEncodedDynamicFileName(text))
        {
            return new PathKey(PathUtilities.CanonicalDynamicUriPath(text));
        }

        return new PathKey(sensitivity.Canonicalize(text));
    }

    /// <summary>Returns the upstream ordering of two already rooted and normalized paths.</summary>
    public static int ComparePaths(this CaseSensitivity sensitivity, RootedPath a, RootedPath b)
    {
        string left = a.AsString();
        string right = b.AsString();
        if (string.Equals(left, right, StringComparison.Ordinal))
        {
            return 0;
        }

        if (left.Length == 0)
        {
            return -1;
        }

        if (right.Length == 0)
        {
            return 1;
        }

        if (PathUtilities.IsEncodedDynamicFileName(left) || PathUtilities.IsEncodedDynamicFileName(right))
        {
            return PathUtilities.CompareStringsCaseSensitive(
                PathUtilities.CanonicalDynamicUriPath(left),
                PathUtilities.CanonicalDynamicUriPath(right));
        }

        int leftRootLength = PathUtilities.GetRootLength(left);
        int rightRootLength = PathUtilities.GetRootLength(right);
        int rootComparison = PathUtilities.CompareStringsCaseInsensitive(
            left[..leftRootLength],
            right[..rightRootLength]);
        if (rootComparison != 0)
        {
            return rootComparison;
        }

        return sensitivity.IsCaseSensitive()
            ? PathUtilities.CompareStringsCaseSensitive(left[leftRootLength..], right[rightRootLength..])
            : PathUtilities.CompareStringsCaseInsensitive(left[leftRootLength..], right[rightRootLength..]);
    }

    /// <summary>Returns the Go string representation: "false", "true", or "unknown".</summary>
    public static string String(this CaseSensitivity sensitivity)
    {
        return sensitivity switch
        {
            CaseSensitivity.CaseInsensitive => "false",
            CaseSensitivity.CaseSensitive => "true",
            _ => "unknown",
        };
    }
}

/// <summary>Implements the path operations required by this standalone Vfs slice.</summary>
internal static class PathUtilities
{
    internal const string DynamicUriFileNamePrefix = "^/~ts-uri~/";

    internal static bool HasTrailingDirectorySeparator(string path) =>
        path.Length > 0 && (path[^1] == '/' || path[^1] == '\\');

    internal static string RemoveTrailingDirectorySeparator(string path) =>
        HasTrailingDirectorySeparator(path) ? path[..^1] : path;

    internal static string NormalizeSlashes(string path) => path.Replace('\\', '/');

    internal static bool IsEncodedDynamicFileName(string path) =>
        path.StartsWith(DynamicUriFileNamePrefix, StringComparison.Ordinal);

    internal static string CanonicalDynamicUriPath(string path)
    {
        if (IsEncodedDynamicFileName(path) && GetRootLength(path) == path.Length && !HasTrailingDirectorySeparator(path))
        {
            return path + "/";
        }

        return path;
    }

    internal static int GetRootLength(string path)
    {
        int encoded = GetEncodedRootLength(path);
        return encoded < 0 ? ~encoded : encoded;
    }

    internal static int GetEncodedRootLength(string path)
    {
        int length = path.Length;
        if (length == 0)
        {
            return 0;
        }

        char first = path[0];
        if (first == '/' || first == '\\')
        {
            if (length == 1 || path[1] != first)
            {
                return 1;
            }

            int separator = path.IndexOf(first, 2);
            return separator < 0 ? length : separator + 1;
        }

        if (IsVolumeCharacter(first) && length > 1 && path[1] == ':')
        {
            if (length == 2)
            {
                return 2;
            }

            if (path[2] == '/' || path[2] == '\\')
            {
                return 3;
            }
        }

        if (first == '^' && length > 1 && path[1] == '/')
        {
            if (IsEncodedDynamicFileName(path))
            {
                int schemeSeparator = path.IndexOf('/', DynamicUriFileNamePrefix.Length);
                if (schemeSeparator >= 0)
                {
                    int authorityStart = schemeSeparator + 1;
                    int authorityEnd = path.IndexOf('/', authorityStart);
                    return authorityEnd >= 0 ? authorityEnd + 1 : ~length;
                }
            }

            return 2;
        }

        int schemeEnd = path.IndexOf("://", StringComparison.Ordinal);
        if (schemeEnd >= 0)
        {
            int authorityStart = schemeEnd + 3;
            int authorityEnd = path.IndexOf('/', authorityStart);
            if (authorityEnd >= 0)
            {
                string scheme = path[..schemeEnd];
                string authority = path[authorityStart..authorityEnd];
                if (string.Equals(scheme, "file", StringComparison.OrdinalIgnoreCase) &&
                    (authority.Length == 0 || string.Equals(authority, "localhost", StringComparison.OrdinalIgnoreCase)) &&
                    path.Length > authorityEnd + 2 &&
                    IsVolumeCharacter(path[authorityEnd + 1]))
                {
                    int volumeSeparatorEnd = GetFileUrlVolumeSeparatorEnd(path, authorityEnd + 2);
                    if (volumeSeparatorEnd >= 0)
                    {
                        if (volumeSeparatorEnd == path.Length)
                        {
                            return ~volumeSeparatorEnd;
                        }

                        if (path[volumeSeparatorEnd] == '/')
                        {
                            return ~(volumeSeparatorEnd + 1);
                        }
                    }
                }

                return ~(authorityEnd + 1);
            }

            return ~length;
        }

        return 0;
    }

    internal static bool HasUrlRoot(string path) =>
        GetEncodedRootLength(path) < 0 && path.Contains("://", StringComparison.Ordinal);

    internal static bool HasRootedUrlSuffix(string path)
    {
        if (!HasUrlRoot(path))
        {
            return false;
        }

        int separator = path.IndexOf("://", StringComparison.Ordinal);
        string afterScheme = path[(separator + 3)..];
        return afterScheme.Contains('?') || afterScheme.Contains('#');
    }

    internal static string AppendPath(string directory, string path) =>
        HasTrailingDirectorySeparator(directory) ? directory + path : directory + "/" + path;

    internal static string NormalizeAbsolute(string path)
    {
        path = NormalizeSlashes(path);
        int rootLength = GetRootLength(path);
        string root = path[..rootLength];
        var components = new List<string>();
        int index = rootLength;

        while (index < path.Length)
        {
            while (index < path.Length && path[index] == '/')
            {
                index++;
            }

            if (index >= path.Length)
            {
                break;
            }

            int start = index;
            while (index < path.Length && path[index] != '/')
            {
                index++;
            }

            string component = path[start..index];
            if (component == ".")
            {
                continue;
            }

            if (component == "..")
            {
                if (components.Count > 0 && components[^1] != "..")
                {
                    components.RemoveAt(components.Count - 1);
                }
                else if (rootLength == 0)
                {
                    components.Add(component);
                }

                continue;
            }

            components.Add(component);
        }

        string result = root + string.Join('/', components);
        if (rootLength > 0 && components.Count == 0 && result.Length > 0 && !HasTrailingDirectorySeparator(result))
        {
            result += "/";
        }

        return result;
    }

    internal static int CompareStringsCaseSensitive(string left, string right)
    {
        StringRuneEnumerator leftRunes = left.EnumerateRunes();
        StringRuneEnumerator rightRunes = right.EnumerateRunes();
        while (true)
        {
            bool hasLeft = leftRunes.MoveNext();
            bool hasRight = rightRunes.MoveNext();
            if (!hasLeft || !hasRight)
            {
                return hasLeft ? 1 : hasRight ? -1 : 0;
            }

            int leftValue = leftRunes.Current.Value;
            int rightValue = rightRunes.Current.Value;
            if (leftValue != rightValue)
            {
                return leftValue < rightValue ? -1 : 1;
            }
        }
    }

    internal static int CompareStringsCaseInsensitive(string left, string right)
    {
        if (string.Equals(left, right, StringComparison.Ordinal))
        {
            return 0;
        }

        StringRuneEnumerator leftRunes = left.EnumerateRunes();
        StringRuneEnumerator rightRunes = right.EnumerateRunes();
        while (true)
        {
            bool hasLeft = leftRunes.MoveNext();
            bool hasRight = rightRunes.MoveNext();
            if (!hasLeft || !hasRight)
            {
                return hasLeft ? 1 : hasRight ? -1 : 0;
            }

            Rune leftLower = Rune.ToLowerInvariant(leftRunes.Current);
            Rune rightLower = Rune.ToLowerInvariant(rightRunes.Current);
            if (leftLower.Value != rightLower.Value)
            {
                return leftLower.Value < rightLower.Value ? -1 : 1;
            }
        }
    }

    internal static string ToFileNameLowerCase(string fileName)
    {
        bool ascii = true;
        bool needsLower = false;
        for (int index = 0; index < fileName.Length; index++)
        {
            char character = fileName[index];
            if (character >= 0x80)
            {
                ascii = false;
                break;
            }

            if (character >= 'A' && character <= 'Z')
            {
                needsLower = true;
            }
        }

        if (ascii)
        {
            if (!needsLower)
            {
                return fileName;
            }

            return string.Create(fileName.Length, fileName, static (destination, source) =>
            {
                for (int index = 0; index < source.Length; index++)
                {
                    char character = source[index];
                    destination[index] = character >= 'A' && character <= 'Z'
                        ? (char)(character + ('a' - 'A'))
                        : character;
                }
            });
        }

        var builder = new StringBuilder(fileName.Length);
        foreach (Rune rune in fileName.EnumerateRunes())
        {
            Rune lowered = rune.Value == 0x0130 ? rune : Rune.ToLowerInvariant(rune);
            builder.Append(lowered.ToString());
        }

        return builder.ToString();
    }

    private static bool IsVolumeCharacter(char character) =>
        character is >= 'a' and <= 'z' or >= 'A' and <= 'Z';

    private static int GetFileUrlVolumeSeparatorEnd(string url, int start)
    {
        if (url.Length <= start)
        {
            return -1;
        }

        char first = url[start];
        if (first == ':')
        {
            return start + 1;
        }

        if (first == '%' && url.Length > start + 2 && url[start + 1] == '3')
        {
            char last = url[start + 2];
            if (last == 'a' || last == 'A')
            {
                return start + 3;
            }
        }

        return -1;
    }
}
