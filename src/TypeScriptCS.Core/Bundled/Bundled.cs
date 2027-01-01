// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/bundled/bundled.go, embed.go, and noembed.go.
// Apache-2.0 modifications: C# port of bundled path discovery and the
// embedded/noembed switch; WrapFS awaits the Core Vfs and Tspath contracts.

using System.Runtime.CompilerServices;

namespace TypeScriptCS.Core.Bundled;

/// <summary>Provides access to files bundled with TypeScript.</summary>
public static partial class Bundled
{
    internal const string Scheme = "bundled:///";

#if NOEMBED
    /// <summary>True when bundled files are provided through embedded resources.</summary>
    public const bool Embedded = false;
#else
    /// <summary>True when bundled files are provided through embedded resources.</summary>
    public const bool Embedded = true;
#endif

    /// <summary>All bundled lib files, sorted by ordinal file name.</summary>
    public static IReadOnlyList<string> LibNames => BundledManifest.LibNames;

    /// <summary>
    /// Returns the virtual directory for embedded libs, or the executable
    /// directory containing lib.d.ts when NOEMBED is defined.
    /// </summary>
    public static string LibPath()
    {
#if NOEMBED
        return NoEmbed.LibPath();
#else
        return Scheme + "libs";
#endif
    }

    /// <summary>Returns true when <paramref name="path"/> uses the bundled scheme.</summary>
    public static bool IsBundled(string path)
    {
#if NOEMBED
        _ = path;
        return false;
#else
        return TrySplitPath(path, out _);
#endif
    }

    internal static bool TrySplitPath(string path, out string rest)
    {
        if (path.StartsWith(Scheme, StringComparison.Ordinal))
        {
            rest = path[Scheme.Length..];
            return true;
        }

        rest = string.Empty;
        return false;
    }

    /// <summary>
    /// Returns the source tree's bundled libs directory. This helper is valid
    /// when source files are available, as in tests.
    /// </summary>
    public static string TestingLibPath()
    {
        var sourceFilePath = BundledSourceFilePath();
        if (string.IsNullOrEmpty(sourceFilePath) || !Path.IsPathRooted(sourceFilePath))
        {
            throw new InvalidOperationException(
                "bundled: source directory cannot be found when built with -trimpath");
        }

        var sourceDirectory = Path.GetDirectoryName(sourceFilePath);
        if (string.IsNullOrEmpty(sourceDirectory))
        {
            throw new InvalidOperationException("bundled: could not get current filename");
        }

        var normalized = NormalizeAbsoluteDirectory(sourceDirectory);
        return normalized.EndsWith('/') ? normalized + "libs" : normalized + "/libs";
    }

    internal static string NormalizeAbsoluteDirectory(string absoluteDirectory)
    {
        var fullPath = Path.GetFullPath(absoluteDirectory);
        var root = Path.GetPathRoot(fullPath) ?? string.Empty;
        var normalized = fullPath.Replace('\\', '/');
        var normalizedRoot = root.Replace('\\', '/');
        return normalized.Length > normalizedRoot.Length ? normalized.TrimEnd('/') : normalized;
    }

    private static string BundledSourceFilePath([CallerFilePath] string sourceFilePath = "")
    {
        return sourceFilePath;
    }
}
