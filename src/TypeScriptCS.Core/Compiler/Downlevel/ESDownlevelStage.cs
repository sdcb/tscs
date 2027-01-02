// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/compiler/emitter.go (getScriptTransformers) and
// .reference/TypeScript/tsc/internal/transformers/estransforms/definitions.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: exposes target-selected ES2019/ES2020/ES2021 expression
// downleveling as a guarded stage over the existing Transformer/ES visitors.

using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Printer.Emit;
using TypeScriptCS.Transformer.ES;
using TypeScriptCS.Transformer.Visitor;

namespace TypeScriptCS.Compiler.Downlevel;

/// <summary>Runs the selected existing ES expression transforms in upstream chain order.</summary>
internal sealed class ESDownlevelStage
{
    private readonly CompilerOptions _compilerOptions;
    private readonly EmitContext _emitContext;
    private readonly TransformOptions _options;

    /// <summary>Initializes the downlevel stage from shared transformer options.</summary>
    internal ESDownlevelStage(TransformOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _compilerOptions = options.CompilerOptions
            ?? throw new ArgumentNullException(nameof(options.CompilerOptions));
        _emitContext = options.Context ?? EmitContext.NewEmitContext();
        _options = DownlevelSupport.CloneOptions(options, _emitContext);
    }

    /// <summary>Gets the emit context shared by the preceding type-eraser stage and the printer.</summary>
    internal EmitContext EmitContext => _emitContext;

    /// <summary>Analyzes target selection, unsupported syntax, and temporary-variable guards.</summary>
    internal DownlevelSupportDecision Analyze(SourceFile sourceFile)
    {
        ArgumentNullException.ThrowIfNull(sourceFile);
        return DownlevelSupport.Analyze(sourceFile, _options);
    }

    /// <summary>
    /// Applies the exact upstream expression transform order selected by the effective target:
    /// ES2019 runs logical assignment, nullish coalescing, and optional chaining; ES2020 runs
    /// logical assignment only; ES2021 and newer return the input unchanged after preflight.
    /// </summary>
    internal SourceFile TransformSourceFile(SourceFile sourceFile)
    {
        ArgumentNullException.ThrowIfNull(sourceFile);
        DownlevelSupportDecision decision = DownlevelSupport.EnsureSupported(sourceFile, _options);
        if (!decision.RequiresStage)
        {
            return sourceFile;
        }

        try
        {
            SourceFile current = sourceFile;
            if (decision.RunsLogicalAssignment)
            {
                current = new LogicalAssignmentTransformer(_options).TransformSourceFile(current);
            }

            if (decision.RunsNullishCoalescing)
            {
                current = new NullishCoalescingTransformer(_options).TransformSourceFile(current);
            }

            if (decision.RunsOptionalChaining)
            {
                current = new OptionalChainTransformer(_options).TransformSourceFile(current);
            }

            return current;
        }
        catch (NotSupportedException exception) when (exception is not DownlevelUnsupportedException)
        {
            throw new DownlevelUnsupportedException(exception.Message);
        }
    }
}
