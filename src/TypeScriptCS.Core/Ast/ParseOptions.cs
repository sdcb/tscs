// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7), tsc/internal/ast/parseoptions.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated the self-contained external module indicator options to C#.

namespace TypeScriptCS.Ast;

/// <summary>Controls how a parsed source file is identified as an external module.</summary>
internal struct ExternalModuleIndicatorOptions
{
    /// <summary>Indicates that JSX tags can mark a file as an external module.</summary>
    internal bool JSX { get; set; }

    /// <summary>Forces a non-declaration file to be treated as an external module.</summary>
    internal bool Force { get; set; }
}

// The remaining parseoptions.go declarations and functions depend on
// tspath.RootedFilePath, tspath.PathKey, core.CompilerOptions, SourceFileMetaData,
// GetImpliedNodeFormatForEmitWorker, and SourceFile. They are intentionally omitted
// until those real dependencies exist in TypeScriptCS.Core.
