// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7,
// .reference/TypeScript/tsc/internal/transformers/estransforms/definitions.go and compiler/emitter.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: composes type erasure with the logical-assignment, nullish, and optional-chain expression slices.

using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Printer.Emit;
using TypeScriptCS.Transformer.TypeScript;
using TypeScriptCS.Transformer.Visitor;

namespace TypeScriptCS.Transformer.ES;

/// <summary>Runs the supported ES expression downlevel pipeline in upstream transform order.</summary>
internal sealed class ESExpressionTransformer
{
    private readonly CompilerOptions _compilerOptions;
    private readonly EmitContext _emitContext;
    private readonly TransformOptions _options;

    /// <summary>Initializes the ES expression pipeline using shared transformer options.</summary>
    internal ESExpressionTransformer(TransformOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _compilerOptions = options.CompilerOptions
            ?? throw new ArgumentNullException(nameof(options.CompilerOptions));
        _emitContext = options.Context ?? EmitContext.NewEmitContext();
        _options = new TransformOptions
        {
            Context = _emitContext,
            CompilerOptions = _compilerOptions,
            GetEmitModuleFormatOfFile = options.GetEmitModuleFormatOfFile,
            ContentMapperExtensionRewrites = options.ContentMapperExtensionRewrites,
            ContentMapperExtensionForFileName = options.ContentMapperExtensionForFileName,
            CaseSensitivity = options.CaseSensitivity,
        };
    }

    /// <summary>Gets the emit context shared by all stages of this pipeline.</summary>
    internal EmitContext EmitContext => _emitContext;

    /// <summary>Erases types, then transforms logical assignments, nullish coalescing, and optional chains.</summary>
    internal SourceFile TransformSourceFile(SourceFile file)
    {
        SourceFile erased = new TypeEraserTransformer(_compilerOptions, _emitContext).TransformSourceFile(file);
        SourceFile logical = new LogicalAssignmentTransformer(_options).TransformSourceFile(erased);
        SourceFile nullish = new NullishCoalescingTransformer(_options).TransformSourceFile(logical);
        return new OptionalChainTransformer(_options).TransformSourceFile(nullish);
    }
}
