// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/compiler/{emitter.go,program.go}.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated the public emit option, callback, and
// result records to C# for the guarded in-memory JavaScript emitter slice.

using TypeScriptCS.Ast;
using TypeScriptCS.SourceMap;
using TypeScriptCS.TsPath;

namespace TypeScriptCS.Compiler.Emit;

/// <summary>Selects which outputs an emit request requests, matching Go <c>EmitOnly</c>.</summary>
internal enum EmitOnly : byte
{
    /// <summary>Emit every requested output kind.</summary>
    All = 0,

    /// <summary>Emit JavaScript output only.</summary>
    OnlyJs = 1,

    /// <summary>Emit declaration output only.</summary>
    OnlyDts = 2,

    /// <summary>Emit the builder-signature declaration output.</summary>
    OnlyBuilderSignature = 3,
}

/// <summary>Describes the single output write passed to an emit callback.</summary>
internal sealed class EmitWriteFileData
{
    /// <summary>Gets or sets the source-map URL byte position, or -1 when none is written.</summary>
    internal int SourceMapUrlPos { get; set; } = -1;

    /// <summary>Gets or sets optional build-info data reserved for the full program emit slice.</summary>
    internal object? BuildInfo { get; set; }

    /// <summary>Gets or sets diagnostics accumulated before this write.</summary>
    internal Diagnostic[] Diagnostics { get; set; } = [];

    /// <summary>Gets or sets whether declaration output was skipped after JavaScript output.</summary>
    internal bool SkippedDtsWrite { get; set; }

    /// <summary>Gets or sets the original source file associated with this emit.</summary>
    internal SourceFile? SourceFile { get; set; }
}

/// <summary>Writes one emitted output and returns a non-null exception on failure.</summary>
internal delegate Exception? EmitWriteFile(
    RootedFilePath fileName,
    string text,
    EmitWriteFileData data);

/// <summary>Controls one in-memory emit pass, mirroring Go <c>compiler.EmitOptions</c>.</summary>
internal sealed class EmitOptions
{
    /// <summary>Gets or sets the source files to emit; null emits every eligible host source file.</summary>
    internal SourceFile[]? TargetSourceFiles { get; set; }

    /// <summary>Gets or sets the output kind selector.</summary>
    internal EmitOnly EmitOnly { get; set; } = EmitOnly.All;

    /// <summary>Gets or sets whether emit proceeds despite no-emit and blocked-output checks.</summary>
    internal bool ForceEmit { get; set; }

    /// <summary>Gets or sets an optional output callback; null writes through the host.</summary>
    internal EmitWriteFile? WriteFile { get; set; }
}

/// <summary>Collects the files, diagnostics, and skip state produced by emit.</summary>
internal sealed class EmitResult
{
    /// <summary>Gets or sets whether at least one eligible output was skipped.</summary>
    internal bool EmitSkipped { get; set; }

    /// <summary>Gets the diagnostics produced during emit.</summary>
    internal List<Diagnostic> Diagnostics { get; set; } = [];

    /// <summary>Gets the output paths successfully written, combined in source-file order.</summary>
    internal List<RootedFilePath> EmittedFiles { get; } = [];

    /// <summary>Gets the structured source-map results in combined source-file order.</summary>
    internal List<SourceMapEmitResult> SourceMaps { get; } = [];
}

/// <summary>Describes one generated source map and its input/output association.</summary>
internal sealed class SourceMapEmitResult
{
    /// <summary>Gets or sets the original source file names in source-map index order.</summary>
    internal string[] InputSourceFileNames { get; set; } = [];

    /// <summary>Gets or sets the raw source-map data snapshot.</summary>
    internal RawSourceMap SourceMap { get; set; } = new();

    /// <summary>Gets or sets the generated JavaScript file path.</summary>
    internal string GeneratedFile { get; set; } = string.Empty;
}

/// <summary>Signals that valid TypeScript input or options require an unimplemented emit stage.</summary>
internal sealed class EmitUnsupportedException : NotSupportedException
{
    /// <summary>Initializes an unsupported-emit error with a concrete reason.</summary>
    internal EmitUnsupportedException(string message)
        : base(message)
    {
    }
}
