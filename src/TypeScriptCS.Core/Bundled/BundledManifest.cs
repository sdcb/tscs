// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/bundled/embed.go.
// Apache-2.0 modifications: C# metadata types and lookup helpers for the
// generated embedded-resource table.

namespace TypeScriptCS.Core.Bundled;

/// <summary>Identifies one unmodified bundled lib declaration resource.</summary>
internal readonly record struct BundledLibFile(
    string Name,
    string RelativePath,
    string ResourceName,
    int ByteLength,
    string Sha256);

internal static partial class BundledManifest
{
    private const string LibsPrefix = "libs/";

    internal static bool TryGetFileByName(string name, out BundledLibFile file)
    {
        return FilesByName.TryGetValue(name, out file);
    }

    internal static bool TryGetFileByRelativePath(string relativePath, out BundledLibFile file)
    {
        if (relativePath.StartsWith(LibsPrefix, StringComparison.Ordinal) &&
            FilesByName.TryGetValue(relativePath[LibsPrefix.Length..], out file))
        {
            return true;
        }

        file = default;
        return false;
    }
}
