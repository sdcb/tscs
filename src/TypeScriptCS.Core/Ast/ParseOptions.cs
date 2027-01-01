// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7), tsc/internal/ast/parseoptions.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated SourceFileParseOptions and ExternalModuleIndicatorOptions to C#.

using TypeScriptCS.TsPath;

namespace TypeScriptCS.Ast;

/// <summary>Stores the path and module-detection options used to parse a source file.</summary>
internal struct SourceFileParseOptions
{
    /// <summary>Gets or sets the rooted source file path.</summary>
    internal RootedFilePath FileName { get; set; }

    /// <summary>Gets or sets the canonical path key for the source file.</summary>
    internal PathKey PathKey { get; set; }

    /// <summary>Gets or sets options controlling external module detection.</summary>
    internal ExternalModuleIndicatorOptions ExternalModuleIndicatorOptions { get; set; }
}

/// <summary>Controls how a parsed source file is identified as an external module.</summary>
internal struct ExternalModuleIndicatorOptions
{
    /// <summary>Indicates that JSX tags can mark a file as an external module.</summary>
    internal bool JSX { get; set; }

    /// <summary>Forces a non-declaration file to be treated as an external module.</summary>
    internal bool Force { get; set; }
}

// The remaining parseoptions.go declarations and functions depend on
// GetImpliedNodeFormatForEmitWorker and the SourceFile tree helpers. They are
// intentionally omitted until those real dependencies exist in TypeScriptCS.Core.
