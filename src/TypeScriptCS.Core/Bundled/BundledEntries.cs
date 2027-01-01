// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/vfs/vfs.go, as used by tsc/internal/bundled/embed.go.
// Apache-2.0 modifications: C# representation of embedded directory entries
// until the Core Vfs wrapper is connected.

namespace TypeScriptCS.Core.Bundled;

internal sealed class BundledEntries
{
    internal static BundledEntries Empty { get; } = new(null, null, null);

    internal BundledEntries(
        IReadOnlyList<string>? files,
        IReadOnlyList<string>? directories,
        IReadOnlySet<string>? symlinks)
    {
        Files = files;
        Directories = directories;
        Symlinks = symlinks;
    }

    internal IReadOnlyList<string>? Files { get; }

    internal IReadOnlyList<string>? Directories { get; }

    internal IReadOnlySet<string>? Symlinks { get; }
}
