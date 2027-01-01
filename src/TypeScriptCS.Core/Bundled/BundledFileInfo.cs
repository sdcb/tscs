// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/bundled/embed.go and Go io/fs.FileMode.
// Apache-2.0 modifications: C# representation that preserves Go's uint32
// file-mode bit layout, byte size, zero time, and nil Sys value.

namespace TypeScriptCS.Core.Bundled;

internal sealed class BundledFileInfo
{
    internal const uint DirectoryMode = 1u << 31;
    private const uint TypeMask = 0x8F28_0000u;

    private readonly uint mode;

    internal BundledFileInfo(string name, uint mode, long size)
    {
        Name = name;
        this.mode = mode;
        Size = size;
    }

    internal bool IsDir() => (mode & DirectoryMode) != 0;

    internal DateTimeOffset ModTime() => DateTimeOffset.MinValue;

    internal uint Mode => mode;

    internal string Name { get; }

    internal long Size { get; }

    internal object? Sys => null;

    internal BundledFileInfo Info() => this;

    internal uint Type() => mode & TypeMask;
}
