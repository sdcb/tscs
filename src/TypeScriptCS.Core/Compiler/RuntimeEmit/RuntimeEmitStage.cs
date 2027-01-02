// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/compiler/emitter.go (getScriptTransformers) and
// .reference/TypeScript/tsc/internal/transformers/tstransforms/runtimesyntax.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: exposes the checker-backed runtime syntax transformer
// as a standalone stage suitable for the ESNext emit pipeline.

using TypeScriptCS.Ast;
using TypeScriptCS.Checker;
using TypeScriptCS.Core;
using TypeScriptCS.Printer.Emit;
using TypeScriptCS.Transformer.RuntimeTypeScript;

namespace TypeScriptCS.Compiler.RuntimeEmit;

/// <summary>Runs the upstream runtime-syntax transformer with a real checker enum resolver.</summary>
internal sealed class RuntimeEmitStage
{
    private readonly CompilerOptions _compilerOptions;
    private readonly CheckerEnumResolver _resolver;
    private readonly EmitContext _emitContext;

    /// <summary>Initializes the runtime stage for one shared emit context.</summary>
    internal RuntimeEmitStage(
        CompilerOptions compilerOptions,
        CheckerEnumResolver resolver,
        EmitContext emitContext)
    {
        ArgumentNullException.ThrowIfNull(compilerOptions);
        ArgumentNullException.ThrowIfNull(resolver);
        ArgumentNullException.ThrowIfNull(emitContext);
        _compilerOptions = compilerOptions;
        _resolver = resolver;
        _emitContext = emitContext;
    }

    /// <summary>Analyzes runtime-stage support for a parsed or type-erased source file.</summary>
    internal RuntimeEmitSupportDecision Analyze(SourceFile sourceFile)
    {
        ArgumentNullException.ThrowIfNull(sourceFile);
        return RuntimeEmitSupport.Analyze(sourceFile, _compilerOptions);
    }

    /// <summary>
    /// Transforms enum, namespace, and parameter-property runtime syntax in the
    /// same position as upstream <c>NewRuntimeSyntaxTransformer</c>.
    /// </summary>
    internal SourceFile TransformSourceFile(SourceFile sourceFile)
    {
        ArgumentNullException.ThrowIfNull(sourceFile);
        RuntimeEmitSupportDecision decision = RuntimeEmitSupport.EnsureSupported(sourceFile, _compilerOptions);
        if (!decision.RequiresStage)
        {
            return sourceFile;
        }

        return new EnumRuntimeSyntaxTransformer(_compilerOptions, _resolver, _emitContext)
            .TransformSourceFile(sourceFile);
    }
}
