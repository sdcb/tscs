#if NOEMBED
// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/bundled/noembed.go.
// Apache-2.0 modifications: C#/.NET executable-path lookup for the NOEMBED
// build. Full symlink and case-correction parity awaits the Core Vfs adapter.

namespace TypeScriptCS.Core.Bundled;

internal static class NoEmbed
{
    private static readonly Lazy<string> ExecutableDirectory = new(GetExecutableDirectory);
    private static readonly Lazy<string> LibPathValue = new(GetLibPath);

    internal static string LibPath() => LibPathValue.Value;

    private static string GetExecutableDirectory()
    {
        var executable = Environment.ProcessPath;
        if (string.IsNullOrEmpty(executable))
        {
            throw new InvalidOperationException("bundled: failed to get executable path");
        }

        var fullPath = Path.GetFullPath(executable);
        var fileInfo = new FileInfo(fullPath);
        var realPath = fileInfo.ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? fullPath;
        var directory = Path.GetDirectoryName(realPath);
        if (string.IsNullOrEmpty(directory))
        {
            throw new InvalidOperationException("bundled: failed to get executable directory");
        }

        return Bundled.NormalizeAbsoluteDirectory(directory);
    }

    private static string GetLibPath()
    {
        var directory = ExecutableDirectory.Value;
        var libDts = directory.EndsWith('/') ? directory + "lib.d.ts" : directory + "/lib.d.ts";
        if (!File.Exists(libDts))
        {
            throw new InvalidOperationException(
                $"bundled: {libDts} does not exist; this executable may be misplaced");
        }

        return directory;
    }
}
#endif
