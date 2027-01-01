// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/transformers/chain.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: selects the transform options required by the JSX slice.

using TypeScriptCS.Core;
using TypeScriptCS.Printer.Emit;

namespace TypeScriptCS.Transformer.Jsx;

/// <summary>Supplies the compiler options, emit context, and emit resolver used by a JSX transform.</summary>
internal sealed class JsxTransformOptions
{
    /// <summary>Gets the compiler options that control JSX emission.</summary>
    internal required CompilerOptions CompilerOptions { get; init; }

    /// <summary>Gets the optional emit context shared with the surrounding transform chain.</summary>
    internal EmitContext? Context { get; init; }

    /// <summary>Gets the upstream-compatible resolver used to select JSX factory entities.</summary>
    internal required IJsxEmitResolver EmitResolver { get; init; }
}
