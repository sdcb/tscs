// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/binder/binder.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated Binder state, ActiveLabel, and allocation
// helpers to C# for TypeScriptCS; reference identity and symbol order are preserved.

using TypeScriptCS.Ast;
using TypeScriptCS.Collections;
using TypeScriptCS.Core;

namespace TypeScriptCS.Binder;

/// <summary>Records JavaScript expando assignment information for deferred binding.</summary>
internal sealed class ExpandoAssignmentInfo
{
    internal Node? Node = null;
    internal Node? Container = null;
    internal Node? BlockScopeContainer = null;
}

/// <summary>Represents one active break or continue label while binding statements.</summary>
internal sealed class ActiveLabel
{
    internal ActiveLabel? Next = null;
    internal FlowNode? BreakTargetLabel = null;
    internal FlowNode? ContinueTargetLabel = null;
    internal string Name = string.Empty;
    internal bool Referenced = false;

    /// <summary>Returns the active break target.</summary>
    internal FlowNode? BreakTarget() => BreakTargetLabel;

    /// <summary>Returns the active continue target.</summary>
    internal FlowNode? ContinueTarget() => ContinueTargetLabel;
}

/// <summary>Holds the mutable state used while binding one source file.</summary>
internal sealed partial class Binder
{
    internal SourceFile? File = null;
    internal Func<Node?, bool>? BindFunc = null;
    internal FlowNode? UnreachableFlow = null;

    internal Node? Container = null;
    internal Node? ThisContainer = null;
    internal Node? BlockScopeContainer = null;
    internal Node? LastContainer = null;
    internal FlowNode? CurrentFlow = null;
    internal FlowNode? CurrentBreakTarget = null;
    internal FlowNode? CurrentContinueTarget = null;
    internal FlowNode? CurrentReturnTarget = null;
    internal FlowNode? CurrentTrueTarget = null;
    internal FlowNode? CurrentFalseTarget = null;
    internal FlowNode? CurrentExceptionTarget = null;
    internal FlowNode? PreSwitchCaseFlow = null;
    internal ActiveLabel? ActiveLabelList = null;
    internal NodeFlags EmitFlags = NodeFlags.None;
    internal bool SeenThisKeyword = false;
    internal bool HasExplicitReturn = false;
    internal bool HasFlowEffects = false;
    internal bool InAssignmentPattern = false;
    internal bool SeenParseError = false;
    internal int SymbolCount = 0;
    internal Set<Symbol> NotConstEnumOnlyModules = new();
    internal Arena<SymbolWithData> SymbolWithDataArena = default;
    internal SymbolExtraArena SymbolExtraArena = new();
    internal Arena<FlowNode> FlowNodeArena = default;
    internal Arena<FlowList> FlowListArena = default;
    internal Arena<Node> SingleDeclarationsArena = default;
    internal List<ExpandoAssignmentInfo>? ExpandoAssignments = null;

    internal bool SeenCommonJSModuleIndicator = false;

    /// <summary>Initializes a reusable binder and binds its traversal callback once.</summary>
    internal Binder()
    {
        BindFunc = Bind;
    }

    /// <summary>Restores the zero binding state while retaining the cached traversal delegate.</summary>
    internal void Reset()
    {
        var bindFunc = BindFunc;
        File = null;
        UnreachableFlow = null;
        Container = null;
        ThisContainer = null;
        BlockScopeContainer = null;
        LastContainer = null;
        CurrentFlow = null;
        CurrentBreakTarget = null;
        CurrentContinueTarget = null;
        CurrentReturnTarget = null;
        CurrentTrueTarget = null;
        CurrentFalseTarget = null;
        CurrentExceptionTarget = null;
        PreSwitchCaseFlow = null;
        ActiveLabelList = null;
        EmitFlags = NodeFlags.None;
        SeenThisKeyword = false;
        HasExplicitReturn = false;
        HasFlowEffects = false;
        InAssignmentPattern = false;
        SeenParseError = false;
        SymbolCount = 0;
        NotConstEnumOnlyModules = new Set<Symbol>();
        SymbolWithDataArena = default;
        SymbolExtraArena = new SymbolExtraArena();
        FlowNodeArena = default;
        FlowListArena = default;
        SingleDeclarationsArena = default;
        ExpandoAssignments = null;
        SeenCommonJSModuleIndicator = false;
        BindFunc = bindFunc;
    }

    /// <summary>Creates a new symbol, assigns its flags and name in upstream order, and increments the symbol count.</summary>
    internal Symbol NewSymbol(SymbolFlags flags, string name)
    {
        SymbolCount++;
        ref var symbolWithData = ref SymbolWithDataArena.New();
        symbolWithData = new SymbolWithData();
        var result = symbolWithData.Initialize();
        result.SetFlags(flags);
        result.SetName(name);
        return result;
    }

    /// <summary>Allocates a one-element declaration list with reference identity preserved.</summary>
    internal Node[] NewSingleDeclaration(Node declaration)
    {
        return SingleDeclarationsArena.NewSlice1(declaration);
    }
}
