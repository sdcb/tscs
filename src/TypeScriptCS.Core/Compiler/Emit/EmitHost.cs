// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/compiler/emitHost.go and emitter.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: narrowed the full Program-backed emit host to the
// contracts consumed by the guarded in-memory JavaScript emitter.

using TypeScriptCS.Ast;
using TypeScriptCS.Checker;
using TypeScriptCS.Core;
using TypeScriptCS.TsPath;

namespace TypeScriptCS.Compiler.Emit;

/// <summary>Supplies options, source files, paths, and output storage to the emitter.</summary>
internal interface EmitHost
{
    /// <summary>Gets the effective compiler options for this emit.</summary>
    CompilerOptions Options { get; }

    /// <summary>Gets source files in program order.</summary>
    IReadOnlyList<SourceFile> SourceFiles { get; }

    /// <summary>Gets the path comparison policy used for output path calculations.</summary>
    CaseSensitivity CaseSensitivity { get; }

    /// <summary>Gets the rooted base directory for the program.</summary>
    RootedDirectoryPath BaseDirectory { get; }

    /// <summary>Gets the rooted common source directory used to relocate outputs.</summary>
    RootedDirectoryPath CommonSourceDirectory { get; }

    /// <summary>Returns whether writing the specified output path is blocked.</summary>
    bool IsEmitBlocked(RootedFilePath file);

    /// <summary>Returns whether the source file comes from an external library.</summary>
    bool IsSourceFileFromExternalLibrary(SourceFile file);

    /// <summary>Returns whether the source path belongs to a referenced project.</summary>
    bool HasProjectReference(PathKey sourcePath);

    /// <summary>Returns the module format used for JavaScript emitted from the source file.</summary>
    ModuleKind GetEmitModuleFormatOfFile(SourceFile file);

    /// <summary>Returns the checker-backed enum resolver used by runtime syntax emission.</summary>
    CheckerEnumResolver GetCheckerEnumResolver();

    /// <summary>Writes one output file and returns a non-null exception on failure.</summary>
    Exception? WriteFile(RootedFilePath file, string text);
}
