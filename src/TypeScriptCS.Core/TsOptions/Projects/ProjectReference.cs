// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Upstream sources: internal/core/projectreference.go and
// internal/tsoptions/tsconfigparsing.go (project reference parsing).
// English documentation is part of the TypeScriptCS port.

using TypeScriptCS.TsPath;
using TsPathUtil = TypeScriptCS.TsPath.TsPath;

namespace TypeScriptCS.TsOptions.Projects;

/// <summary>Describes one project reference written in a tsconfig file.</summary>
internal sealed class ProjectReference
{
    /// <summary>Gets the normalized rooted path on disk.</summary>
    internal RootedPath Path { get; init; }

    /// <summary>Gets the path spelling exactly as written in the config file.</summary>
    internal string OriginalPath { get; init; } = string.Empty;

    /// <summary>Gets whether this reference is explicitly intended to form a cycle.</summary>
    internal bool Circular { get; init; }
}

/// <summary>Resolves project-reference paths to their referenced tsconfig files.</summary>
internal static class ProjectReferencePaths
{
    /// <summary>Resolves a parsed project reference to its configuration file path.</summary>
    internal static RootedFilePath ResolveProjectReferencePath(ProjectReference reference)
    {
        ArgumentNullException.ThrowIfNull(reference);
        return ResolveConfigFileNameOfProjectReference(reference.Path);
    }

    /// <summary>
    /// Returns a JSON config path unchanged and otherwise resolves <c>tsconfig.json</c>
    /// inside the referenced directory.
    /// </summary>
    internal static RootedFilePath ResolveConfigFileNameOfProjectReference(RootedPath path)
    {
        RootedFilePath fileName = TsPathUtil.RootedFilePathFromPath(path);
        if (fileName.ExtensionIs(TsPathUtil.ExtensionJson))
        {
            return fileName;
        }

        return TsPathUtil.RootedDirectoryPathFromPath(path).ResolveFile("tsconfig.json");
    }
}
