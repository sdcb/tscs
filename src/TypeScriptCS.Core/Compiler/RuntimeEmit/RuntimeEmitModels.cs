// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/compiler/emitter.go and
// .reference/TypeScript/tsc/internal/transformers/tstransforms/runtimesyntax.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: models the compiler runtime stage support decision
// for enums, namespaces, parameter properties, and internal import aliases.

using TypeScriptCS.Ast;

namespace TypeScriptCS.Compiler.RuntimeEmit;

/// <summary>Identifies runtime-syntax constructs that require the TypeScript runtime stage.</summary>
[Flags]
internal enum RuntimeEmitFeatures
{
    /// <summary>No construct requires the runtime stage.</summary>
    None = 0,

    /// <summary>An emitted enum declaration requires checker-backed value lowering.</summary>
    Enum = 1 << 0,

    /// <summary>An instantiated namespace/module declaration requires namespace lowering.</summary>
    Namespace = 1 << 1,

    /// <summary>A constructor parameter property requires field and assignment lowering.</summary>
    ParameterProperty = 1 << 2,

    /// <summary>An internal <c>import =</c> alias requires conversion to a value alias.</summary>
    InternalImportAlias = 1 << 3,
}

/// <summary>Classifies whether a source file needs and can use the runtime stage.</summary>
internal enum RuntimeEmitSupportStatus
{
    /// <summary>The runtime transformer is an identity for this source file.</summary>
    NotRequired,

    /// <summary>The runtime transformer must run and can lower every detected construct.</summary>
    Supported,

    /// <summary>The runtime transformer would reject or mis-lower a detected construct.</summary>
    Unsupported,
}

/// <summary>Records the runtime-stage support decision and the first blocking node.</summary>
internal sealed record RuntimeEmitSupportDecision(
    RuntimeEmitSupportStatus Status,
    RuntimeEmitFeatures Features,
    Node? Blocker,
    string? Reason)
{
    /// <summary>Gets whether the runtime stage can run without throwing.</summary>
    internal bool CanRun => Status != RuntimeEmitSupportStatus.Unsupported;

    /// <summary>Gets whether the runtime transformer must run for this source file.</summary>
    internal bool RequiresStage => Status == RuntimeEmitSupportStatus.Supported;
}

/// <summary>Signals that a runtime-syntax construct lies outside the ported runtime stage.</summary>
internal sealed class RuntimeEmitUnsupportedException : NotSupportedException
{
    /// <summary>Initializes an unsupported-runtime error with a concrete reason.</summary>
    internal RuntimeEmitUnsupportedException(string message)
        : base(message)
    {
    }
}
