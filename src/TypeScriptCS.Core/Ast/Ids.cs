// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/ast/ids.go and internal/ast/utilities.go (atomic IDs).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated from Go to C# for TypeScriptCS; 64-bit width and atomic allocation semantics are preserved.

using System.Threading;

namespace TypeScriptCS.Ast;

/// <summary>Identifies an AST node with a 64-bit unsigned value.</summary>
internal readonly record struct NodeId(ulong Value)
{
    /// <summary>Converts an unsigned 64-bit value to a node ID.</summary>
    public static explicit operator NodeId(ulong value) => new(value);

    /// <summary>Converts a node ID to its unsigned 64-bit value.</summary>
    public static explicit operator ulong(NodeId value) => value.Value;
}

/// <summary>Identifies a symbol with a 64-bit unsigned value.</summary>
internal readonly record struct SymbolId(ulong Value)
{
    /// <summary>Converts an unsigned 64-bit value to a symbol ID.</summary>
    public static explicit operator SymbolId(ulong value) => new(value);

    /// <summary>Converts a symbol ID to its unsigned 64-bit value.</summary>
    public static explicit operator ulong(SymbolId value) => value.Value;
}

internal static partial class Ast
{
    private static ulong s_nextNodeId;
    private static ulong s_nextSymbolId;
    private static ulong s_nextNodeBlockId;
    private static ulong s_nextSymbolBlockId;

    /// <summary>First ID in a generator-owned block.</summary>
    internal const ulong BlockIdOffset = 0x1_0000_0000_0000UL;

    /// <summary>Number of IDs reserved per generator block, matching upstream core.LinkPageSize.</summary>
    internal const ulong BlockIdSize = 1UL << 8;

    /// <summary>Returns the node's cached ID, allocating one atomically on first use.</summary>
    internal static NodeId GetNodeId(Node node)
    {
        var id = node.GetCachedId();
        if (id == 0)
        {
            // Worst case, a few IDs are burned when concurrent callers race on the CAS.
            id = Interlocked.Add(ref s_nextNodeId, 1UL);
            if (!node.TrySetCachedId(id))
            {
                id = node.GetCachedId();
            }
        }

        return new NodeId(id);
    }

    /// <summary>Returns the symbol's cached ID, allocating one atomically on first use.</summary>
    internal static SymbolId GetSymbolId(Symbol symbol)
    {
        var id = symbol.GetCachedId();
        if (id == 0)
        {
            // Worst case, a few IDs are burned when concurrent callers race on the CAS.
            id = Interlocked.Add(ref s_nextSymbolId, 1UL);
            if (!symbol.TrySetCachedId(id))
            {
                id = symbol.GetCachedId();
            }
        }

        return new SymbolId(id);
    }

    /// <summary>Reserves a node ID block and returns its exclusive end.</summary>
    internal static ulong AddNodeBlockId(ulong delta)
    {
        return Interlocked.Add(ref s_nextNodeBlockId, delta);
    }

    /// <summary>Reserves a symbol ID block and returns its exclusive end.</summary>
    internal static ulong AddSymbolBlockId(ulong delta)
    {
        return Interlocked.Add(ref s_nextSymbolBlockId, delta);
    }
}

/// <summary>Allocates node IDs from private high-range blocks for local generator ownership.</summary>
internal sealed class NodeIdGenerator
{
    private ulong _nextId;
    private ulong _lastId;

    /// <summary>Returns the node's cached ID, allocating a block-owned ID on first use.</summary>
    internal NodeId GetNodeId(Node node)
    {
        var id = node.GetCachedId();
        if (id == 0)
        {
            if (_nextId == _lastId)
            {
                unchecked
                {
                    _nextId = Ast.AddNodeBlockId(Ast.BlockIdSize) - Ast.BlockIdSize;
                    _lastId = _nextId + Ast.BlockIdSize;
                }
            }

            unchecked
            {
                id = _nextId + Ast.BlockIdOffset;
                _nextId++;
            }

            if (!node.TrySetCachedId(id))
            {
                id = node.GetCachedId();
            }
        }

        return new NodeId(id);
    }
}

/// <summary>Allocates symbol IDs from private high-range blocks for local generator ownership.</summary>
internal sealed class SymbolIdGenerator
{
    private ulong _nextId;
    private ulong _lastId;

    /// <summary>Returns the symbol's cached ID, allocating a block-owned ID on first use.</summary>
    internal SymbolId GetSymbolId(Symbol symbol)
    {
        var id = symbol.GetCachedId();
        if (id == 0)
        {
            if (_nextId == _lastId)
            {
                unchecked
                {
                    _nextId = Ast.AddSymbolBlockId(Ast.BlockIdSize) - Ast.BlockIdSize;
                    _lastId = _nextId + Ast.BlockIdSize;
                }
            }

            unchecked
            {
                id = _nextId + Ast.BlockIdOffset;
                _nextId++;
            }

            if (!symbol.TrySetCachedId(id))
            {
                id = symbol.GetCachedId();
            }
        }

        return new SymbolId(id);
    }
}
