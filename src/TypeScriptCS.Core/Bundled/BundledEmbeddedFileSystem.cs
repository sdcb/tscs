#if !NOEMBED
// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/bundled/embed.go.
// Apache-2.0 modifications: pure embedded branch of wrappedFS; the fallback
// delegation to the shared Vfs interface is wired when that contract lands.

namespace TypeScriptCS.Core.Bundled;

internal static class BundledEmbeddedFileSystem
{
    internal static bool FileExists(string path)
    {
        return Bundled.TrySplitPath(path, out var rest) &&
               BundledManifest.TryGetFileByRelativePath(rest, out _);
    }

    internal static bool TryReadFile(string path, out string contents)
    {
        if (Bundled.TrySplitPath(path, out var rest))
        {
            return BundledEmbeddedResources.TryGetText(rest, out contents);
        }

        contents = string.Empty;
        return false;
    }

    internal static bool DirectoryExists(string path)
    {
        return Bundled.TrySplitPath(path, out var rest) && rest == "libs";
    }

    internal static BundledEntries GetAccessibleEntries(string path)
    {
        if (!Bundled.TrySplitPath(path, out var rest))
        {
            return BundledEntries.Empty;
        }

        if (rest.Length == 0)
        {
            return new BundledEntries(null, new[] { "libs" }, null);
        }

        if (rest == "libs")
        {
            return new BundledEntries(Bundled.LibNames, null, null);
        }

        return BundledEntries.Empty;
    }

    internal static BundledFileInfo? Stat(string path)
    {
        if (!Bundled.TrySplitPath(path, out var rest))
        {
            return null;
        }

        if (rest.Length == 0 || rest == "libs")
        {
            return new BundledFileInfo(rest, BundledFileInfo.DirectoryMode, 0);
        }

        if (BundledManifest.TryGetFileByRelativePath(rest, out var file))
        {
            return new BundledFileInfo(file.Name, 0, file.ByteLength);
        }

        return null;
    }

    internal static string Realpath(string path)
    {
        return path;
    }
}
#endif
