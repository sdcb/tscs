// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/compiler/fileloader.go (redirectsFile data record).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated the redirect record for TypeScriptCS.

using TypeScriptCS.TsPath;

namespace TypeScriptCS.Compiler.FileInclude;

/// <summary>Records a project-reference output path that redirects to a target source path.</summary>
internal sealed class RedirectsFile
{
    /// <summary>Gets or sets the source-file index at which this redirect is iterated.</summary>
    internal int Index { get; set; }

    /// <summary>Gets or sets the rooted file name exposed to callers.</summary>
    internal RootedFilePath FileName { get; set; }

    /// <summary>Gets or sets the canonical path key of the redirect file.</summary>
    internal PathKey Path { get; set; }

    /// <summary>Gets or sets the canonical path key of the redirect target.</summary>
    internal PathKey Target { get; set; }
}
