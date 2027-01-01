// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7,
// .reference/TypeScript/tsc/internal/transformers/moduletransforms/impliedmodule.go and compiler/emitter.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: composes the existing TypeEraser with the ESNext module syntax slice.

using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Printer.Emit;
using TypeScriptCS.Transformer.TypeScript;
using TypeScriptCS.Transformer.Visitor;

namespace TypeScriptCS.Transformer.ModuleSyntax;

/// <summary>Runs the existing type eraser followed by the supported ES module syntax transform.</summary>
internal sealed class ModuleSyntaxTransformer
{
    private readonly CompilerOptions _compilerOptions;
    private readonly EmitContext _emitContext;
    private readonly Func<HasFileName, ModuleKind> _getEmitModuleFormatOfFile;
    private readonly TransformOptions _options;

    /// <summary>Initializes a module syntax transform using the shared pipeline options.</summary>
    internal ModuleSyntaxTransformer(TransformOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _compilerOptions = options.CompilerOptions
            ?? throw new ArgumentNullException(nameof(options.CompilerOptions));
        _emitContext = options.Context ?? EmitContext.NewEmitContext();
        _getEmitModuleFormatOfFile = options.GetEmitModuleFormatOfFile
            ?? (_ => _compilerOptions.GetEmitModuleKind());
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

    /// <summary>Gets the emit context shared by the type eraser and module syntax transform.</summary>
    internal EmitContext EmitContext => _emitContext;

    /// <summary>Erases TypeScript syntax and transforms ES module syntax for the selected file format.</summary>
    internal SourceFile TransformSourceFile(SourceFile file)
    {
        var typeEraser = new TypeEraserTransformer(_compilerOptions, _emitContext);
        SourceFile erased = typeEraser.TransformSourceFile(file);
        ModuleKind format = _getEmitModuleFormatOfFile(erased);
        if ((int)format >= (int)ModuleKind.ES2015)
        {
            return new ESModuleTransformer(_options).TransformSourceFile(erased);
        }

        throw new NotSupportedException(
            "CommonJS, AMD, UMD, and System module syntax transformations are not yet ported.");
    }
}
