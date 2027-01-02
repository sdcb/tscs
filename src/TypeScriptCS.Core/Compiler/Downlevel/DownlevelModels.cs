// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/compiler/emitter.go (getScriptTransformers) and
// .reference/TypeScript/tsc/internal/transformers/estransforms/definitions.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: models target-selected ES expression downleveling and
// explicit support decisions for syntax and temporary-variable gaps.

using TypeScriptCS.Ast;
using TypeScriptCS.Core;

namespace TypeScriptCS.Compiler.Downlevel;

/// <summary>Identifies ES2021/ES2020 expression syntax that may require lowering.</summary>
[Flags]
internal enum DownlevelExpressionFeatures
{
    /// <summary>No expression downlevel transform is required.</summary>
    None = 0,

    /// <summary>A logical assignment (<c>||=</c>, <c>&amp;&amp;=</c>, or <c>??=</c>) is present.</summary>
    LogicalAssignment = 1 << 0,

    /// <summary>A nullish-coalescing expression (<c>??</c>) is present.</summary>
    NullishCoalescing = 1 << 1,

    /// <summary>An optional-chain expression (<c>?.</c>, <c>?.[</c>, <c>?.(</c>, or <c>delete</c> chain) is present.</summary>
    OptionalChaining = 1 << 2,
}

/// <summary>Classifies whether a source file needs and can use the guarded downlevel stage.</summary>
internal enum DownlevelSupportStatus
{
    /// <summary>The source uses only syntax natively supported by the selected target, so the stage is an identity.</summary>
    NotRequired,

    /// <summary>At least one selected expression transform is required and the supported slice can run it.</summary>
    Supported,

    /// <summary>The target or an expression branch requires an unported transform, so the stage fails before transforming.</summary>
    Unsupported,
}

/// <summary>Records target selection, detected syntax, and the first unsupported blocker.</summary>
internal sealed record DownlevelSupportDecision(
    DownlevelSupportStatus Status,
    ScriptTarget Target,
    DownlevelExpressionFeatures Features,
    DownlevelExpressionFeatures ActiveTransforms,
    Node? Blocker,
    string? Reason)
{
    /// <summary>Gets whether the guarded stage can run without throwing.</summary>
    internal bool CanRun => Status != DownlevelSupportStatus.Unsupported;

    /// <summary>Gets whether at least one upstream expression transform must run.</summary>
    internal bool RequiresStage => Status == DownlevelSupportStatus.Supported;

    /// <summary>Gets whether the upstream logical-assignment transform is selected for this target.</summary>
    internal bool RunsLogicalAssignment =>
        (ActiveTransforms & DownlevelExpressionFeatures.LogicalAssignment) != 0;

    /// <summary>Gets whether the upstream nullish-coalescing transform is selected for this target.</summary>
    internal bool RunsNullishCoalescing =>
        (ActiveTransforms & DownlevelExpressionFeatures.NullishCoalescing) != 0;

    /// <summary>Gets whether the upstream optional-chain transform is selected for this target.</summary>
    internal bool RunsOptionalChaining =>
        (ActiveTransforms & DownlevelExpressionFeatures.OptionalChaining) != 0;
}

/// <summary>Signals that a target or syntax construct lies outside the guarded expression downlevel slice.</summary>
internal sealed class DownlevelUnsupportedException : NotSupportedException
{
    /// <summary>Initializes an unsupported-downlevel error with a concrete reason.</summary>
    internal DownlevelUnsupportedException(string message)
        : base(message)
    {
    }
}
