// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/flow.go
// (FlowType, SharedFlow, FlowState) and checker.go (FlowLoopKey, FlowLoopInfo,
// AssignmentReducedKey).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated the flow-analysis bookkeeping types to C# with
// reference-identity flow nodes, pooled flow states, loop-junction stack/cache entries,
// and a typed assignment-reduction key.

using System.Collections.Generic;
using TypeScriptCS.Ast;

namespace TypeScriptCS.Checker;

/// <summary>Represents the type computed at one control-flow node and its incomplete-loop marker.</summary>
internal readonly struct FlowType
{
    /// <summary>Initializes a flow type; a null type is the upstream nil FlowType sentinel.</summary>
    internal FlowType(Type? type, bool incomplete)
    {
        Type = type;
        Incomplete = incomplete;
    }

    /// <summary>Gets the computed type, or null when this value is the nil sentinel.</summary>
    internal Type? Type { get; }

    /// <summary>Gets whether the type came from an incomplete loop-flow path.</summary>
    internal bool Incomplete { get; }

    /// <summary>Gets whether this value is the upstream zero FlowType sentinel.</summary>
    internal bool IsNil => Type is null;
}

/// <summary>Associates a shared flow node with its result for one reference query.</summary>
internal readonly record struct SharedFlow(FlowNode Flow, FlowType FlowType);

/// <summary>Holds per-query reference, type, recursion, and reduced-label state.</summary>
internal sealed class FlowState
{
    internal Node? Reference;
    internal Type? DeclaredType;
    internal Type? InitialType;
    internal Node? FlowContainer;
    internal CacheHashKey RefKey;
    internal int Depth;
    internal int SharedFlowStart;
    internal readonly List<FlowReduceLabelData> ReduceLabels = [];
    internal FlowState? Next;

    /// <summary>Clears per-query fields while retaining the reusable reduced-label list.</summary>
    internal void Reset()
    {
        Reference = null;
        DeclaredType = null;
        InitialType = null;
        FlowContainer = null;
        RefKey = default;
        Depth = 0;
        SharedFlowStart = 0;
        ReduceLabels.Clear();
        Next = null;
    }
}

/// <summary>Identifies one loop junction and reference-key analysis for the checker-wide loop cache.</summary>
internal readonly record struct FlowLoopKey(FlowNode FlowNode, CacheHashKey RefKey);

/// <summary>Holds the antecedent types accumulated so far for an in-progress loop-junction analysis.</summary>
internal sealed class FlowLoopInfo
{
    /// <summary>Initializes an in-progress loop analysis entry with a snapshot of its antecedent types.</summary>
    internal FlowLoopInfo(FlowLoopKey key, Type[] types)
    {
        Key = key;
        Types = types;
    }

    /// <summary>Gets the loop junction and reference key currently being analyzed.</summary>
    internal FlowLoopKey Key { get; }

    /// <summary>Gets the antecedent types already accumulated when this stack entry was pushed.</summary>
    internal Type[] Types { get; }
}

/// <summary>Keys the assignment-reduction cache by the ordered declared and assigned type IDs.</summary>
internal readonly record struct AssignmentReducedKey(TypeId DeclaredType, TypeId AssignedType);
