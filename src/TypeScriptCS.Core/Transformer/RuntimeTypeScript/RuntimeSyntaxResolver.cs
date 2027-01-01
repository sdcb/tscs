// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/evaluator/evaluator.go and
// .reference/TypeScript/tsc/internal/printer/emitresolver.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: defines the minimal resolver contract required by
// the enum runtime-syntax slice.

using TypeScriptCS.Ast;

namespace TypeScriptCS.Transformer.RuntimeTypeScript;

/// <summary>
/// Represents the checker result consumed by the enum transform. The value is
/// either <see cref="JsNum.Number"/> or <see cref="string"/> when resolved.
/// </summary>
internal readonly record struct RuntimeEnumMemberValue(
    object? Value,
    bool IsSyntacticallyString);

/// <summary>
/// Provides the checker-dependent operations used by the runtime-syntax
/// transformer. A production implementation must delegate to the bound checker;
/// the transformer never infers or assumes enum constants on its own.
/// </summary>
internal interface IRuntimeSyntaxResolver
{
    /// <summary>
    /// Gets the checker-evaluated value for a parsed enum member node, matching
    /// upstream <c>EmitResolver.GetEnumMemberValue</c>.
    /// </summary>
    RuntimeEnumMemberValue GetEnumMemberValue(Node parseNode);

    /// <summary>
    /// Gets the enum or module declaration that owns an identifier reference,
    /// matching upstream <c>ReferenceResolver.GetReferencedExportContainer</c>.
    /// </summary>
    Node? GetReferencedExportContainer(Node location, bool prefixLocals);
}
