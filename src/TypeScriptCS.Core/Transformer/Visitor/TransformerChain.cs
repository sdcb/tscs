// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7,
// .reference/TypeScript/tsc/internal/transformers/chain.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated left-to-right transformer chaining to C#.

using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Printer.Emit;
using TypeScriptCS.TsPath;

namespace TypeScriptCS.Transformer.Visitor;

/// <summary>Carries the currently ported options shared by transformer factories.</summary>
/// <remarks>
/// The binder resolver and emit resolver fields are added when their owning interfaces are available
/// in Core. This slice includes the fields currently usable by visitor, module-syntax, and environment
/// transformations.
/// </remarks>
internal sealed class TransformOptions
{
    /// <summary>Gets the emit context shared by the transformation pipeline.</summary>
    internal EmitContext? Context { get; init; }

    /// <summary>Gets the compiler options visible to transformer factories.</summary>
    internal CompilerOptions? CompilerOptions { get; init; }

    /// <summary>Gets the callback that selects the emitted module format for a source file.</summary>
    internal Func<HasFileName, ModuleKind>? GetEmitModuleFormatOfFile { get; init; }

    /// <summary>Gets the content-mapper extension rewrites shared by the pipeline.</summary>
    internal ExtensionRewrite[]? ContentMapperExtensionRewrites { get; init; }

    /// <summary>Gets the content-mapper extension lookup callback.</summary>
    internal Func<RootedFilePath, string>? ContentMapperExtensionForFileName { get; init; }

    /// <summary>Gets the path case sensitivity used by the pipeline.</summary>
    internal CaseSensitivity CaseSensitivity { get; init; }
}

/// <summary>Constructs one transformer from shared transformation options.</summary>
internal delegate Transformer? TransformerFactory(TransformOptions options);

/// <summary>Chains transformer factories in left-to-right order.</summary>
internal static class TransformerChain
{
    /// <summary>
    /// Chains transforms in left-to-right order, running them one at a time in order rather than
    /// interleaved at each node. The combined transform operates on source files.
    /// </summary>
    internal static TransformerFactory Chain(params TransformerFactory[] transforms)
    {
        TransformerFactory[] factories = transforms ?? Array.Empty<TransformerFactory>();
        int count = factories.Length;
        if (count < 2)
        {
            if (count == 0)
            {
                throw new InvalidOperationException("Expected some number of transforms to chain, but got none");
            }

            return factories[0];
        }

        return options =>
        {
            var constructed = new List<Transformer>(count);
            foreach (TransformerFactory transform in factories)
            {
                Transformer? result = transform(options);
                if (result is not null)
                {
                    constructed.Add(result);
                }
            }

            if (constructed.Count == 0)
            {
                return null;
            }

            if (constructed.Count == 1)
            {
                return constructed[0];
            }

            var chained = new ChainedTransformer(constructed);
            return chained.NewTransformer(chained.Visit, options.Context);
        };
    }

    private sealed class ChainedTransformer : Transformer
    {
        private readonly Transformer[] _components;

        internal ChainedTransformer(List<Transformer> components)
        {
            _components = components.ToArray();
        }

        internal Node? Visit(Node? node)
        {
            if (node!.Kind != Kind.SourceFile)
            {
                throw new InvalidOperationException("Chained transform passed non-sourcefile initial node");
            }

            SourceFile result = node.AsSourceFile();
            foreach (Transformer transform in _components)
            {
                result = transform.TransformSourceFile(result);
            }

            return result.AsNode();
        }
    }
}
