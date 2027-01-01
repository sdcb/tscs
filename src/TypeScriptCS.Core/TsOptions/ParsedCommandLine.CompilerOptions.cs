// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Upstream source: internal/core/options_generated.go (tspath-backed fields).
// English documentation is part of the TypeScriptCS port.

using TypeScriptCS.TsPath;

namespace TypeScriptCS.Core;

internal sealed partial class CompilerOptions
{
    /// <summary>Gets or sets the upstream <c>DeclarationDir</c> compiler option.</summary>
    internal RootedDirectoryPath DeclarationDir { get; set; }

    /// <summary>Gets or sets the upstream <c>MapRoot</c> compiler option.</summary>
    internal SourceMapLocation MapRoot { get; set; }

    /// <summary>Gets or sets the upstream <c>OutDir</c> compiler option.</summary>
    internal RootedDirectoryPath OutDir { get; set; }

    /// <summary>Gets or sets the upstream <c>Project</c> compiler option.</summary>
    internal RootedPath Project { get; set; }

    /// <summary>Gets or sets the upstream <c>RootDir</c> compiler option.</summary>
    internal RootedDirectoryPath RootDir { get; set; }

    /// <summary>Gets or sets the upstream <c>RootDirs</c> compiler option.</summary>
    internal RootedDirectoryPath[]? RootDirs { get; set; }

    /// <summary>Gets or sets the upstream <c>SourceRoot</c> compiler option.</summary>
    internal SourceMapLocation SourceRoot { get; set; }

    /// <summary>Gets or sets the upstream <c>TsBuildInfoFile</c> compiler option.</summary>
    internal RootedFilePath TsBuildInfoFile { get; set; }

    /// <summary>Gets or sets the upstream <c>TypeRoots</c> compiler option.</summary>
    internal RootedDirectoryPath[]? TypeRoots { get; set; }

    /// <summary>Gets or sets the deprecated upstream <c>BaseUrl</c> compiler option.</summary>
    internal RootedDirectoryPath BaseUrl { get; set; }

    /// <summary>Gets or sets the deprecated upstream <c>OutFile</c> compiler option.</summary>
    internal RootedFilePath OutFile { get; set; }

    /// <summary>Gets or sets the internal upstream <c>ConfigFilePath</c> compiler option.</summary>
    internal RootedFilePath ConfigFilePath { get; set; }

    /// <summary>Gets or sets the internal upstream <c>PathsBasePath</c> compiler option.</summary>
    internal RootedDirectoryPath PathsBasePath { get; set; }

    /// <summary>Gets or sets the internal upstream <c>GenerateCpuProfile</c> compiler option.</summary>
    internal RootedFilePath GenerateCpuProfile { get; set; }

    /// <summary>Gets or sets the internal upstream <c>GenerateTrace</c> compiler option.</summary>
    internal RootedDirectoryPath GenerateTrace { get; set; }

    /// <summary>Gets or sets the internal upstream <c>PprofDir</c> compiler option.</summary>
    internal RootedDirectoryPath PprofDir { get; set; }
}
