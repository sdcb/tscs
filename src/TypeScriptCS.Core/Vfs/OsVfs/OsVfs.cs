// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/vfs/osvfs/os.go, ospath.go, ospath_wasip1.go, and
// tsc/internal/core/version.go.
// Apache-2.0 modifications: C# facade, host case-sensitivity detection, OS
// cache location selection, and WASI path mapping for TypeScriptCS.

using System.Runtime.InteropServices;
using System.Text;
using TypeScriptCS.TsPath;
using TsPathApi = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.Vfs.OsVfs;

/// <summary>Provides access to the host operating system file system.</summary>
public static class OsVfs
{
    private const string VersionMajorMinor = "7.1";

    private static readonly FS OsFileSystem = new OsFS();
    private static readonly CaseSensitivity FileSystemCaseSensitivity = DetectFileSystemCaseSensitivity();

    /// <summary>Returns the shared host operating system file system.</summary>
    public static FS FS() => OsFileSystem;

    internal static CaseSensitivity DetectedCaseSensitivity => FileSystemCaseSensitivity;

    /// <summary>
    /// Returns the platform-specific global TypeScript typings cache location,
    /// or the default rooted directory path when no absolute cache root exists.
    /// </summary>
    public static RootedDirectoryPath GetGlobalTypingsCacheLocation()
    {
        string? cacheDirectory;
        if (OperatingSystem.IsWindows())
        {
            cacheDirectory = Environment.GetEnvironmentVariable("LocalAppData");
            if (string.IsNullOrEmpty(cacheDirectory))
            {
                return default;
            }
        }
        else if (OperatingSystem.IsMacOS() || OperatingSystem.IsIOS() || OperatingSystem.IsMacCatalyst())
        {
            cacheDirectory = Environment.GetEnvironmentVariable("HOME");
            if (string.IsNullOrEmpty(cacheDirectory))
            {
                return default;
            }

            cacheDirectory += "/Library/Caches";
        }
        else
        {
            cacheDirectory = Environment.GetEnvironmentVariable("XDG_CACHE_HOME");
            if (string.IsNullOrEmpty(cacheDirectory))
            {
                string? home = Environment.GetEnvironmentVariable("HOME");
                if (string.IsNullOrEmpty(home))
                {
                    return default;
                }

                cacheDirectory = home + "/.cache";
            }
            else if (!Path.IsPathFullyQualified(cacheDirectory))
            {
                return default;
            }
        }

        (RootedPath cachePath, bool ok) = TsPathApi.TryRootedPathFromAbsolute(cacheDirectory);
        if (!ok)
        {
            return default;
        }

        string subdirectory = OperatingSystem.IsWindows() ? "Microsoft/TypeScript" : "typescript";
        return TsPathApi.RootedDirectoryPathFromPath(cachePath)
            .ResolveDirectory(subdirectory)
            .ResolveDirectory(VersionMajorMinor);
    }

    private static CaseSensitivity DetectFileSystemCaseSensitivity()
    {
        if (OperatingSystem.IsWindows())
        {
            return CaseSensitivity.CaseInsensitive;
        }

        if (RuntimeInformation.ProcessArchitecture == Architecture.Wasm)
        {
            return CaseSensitivity.CaseSensitive;
        }

        string? executable = Environment.ProcessPath;
        if (string.IsNullOrEmpty(executable))
        {
            throw new InvalidOperationException("vfs: failed to get executable path");
        }

        string swapped = SwapCase(executable);
        try
        {
            _ = File.GetAttributes(swapped);
            return CaseSensitivity.CaseInsensitive;
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return CaseSensitivity.CaseSensitive;
        }
        catch (Exception exception) when (OsFS.IsFileSystemError(exception))
        {
            throw new InvalidOperationException($"vfs: failed to stat \"{swapped}\": {exception.Message}", exception);
        }
    }

    private static string SwapCase(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (Rune rune in value.EnumerateRunes())
        {
            Rune upper = Rune.ToUpperInvariant(rune);
            Rune result = upper.Value == rune.Value ? GoToLower(rune) : upper;
            builder.Append(result.ToString());
        }

        return builder.ToString();
    }

    private static Rune GoToLower(Rune rune)
        => rune.Value == 0x0130 ? new Rune('i') : Rune.ToLowerInvariant(rune);
}
