// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/checker/links.go and checker.go (link-store fields).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated node and symbol link stores to C# over Core.LinkStore,
// preserving ID generation, page ranges, sparse fallback, and strong checker link contracts.

using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using AstTools = TypeScriptCS.Ast.Ast;

namespace TypeScriptCS.Checker;

/// <summary>Holds shared paging limits for dense checker link stores.</summary>
internal static class LinkStoreLimits
{
    /// <summary>Number of dense page-backed IDs available immediately after <see cref="AstTools.BlockIdOffset"/>.</summary>
    internal const ulong MaxPageLinkCount = 0x100_0000UL;
}

// When possible, nodeLinkStore and symbolLinkStore store Node and Symbol links in an efficient and densely
// packed paged array store. When a Node or Symbol has not yet been assigned an ID, the store provides one
// from a generator that produces sequences of IDs in a reserved range of the ID space. The generator grabs
// chunks of 256 IDs from a central atomic counter, ensuring that each block of 256 IDs is consecutive and
// causing Node or Symbol links to be densely packed within a single page.

/// <summary>Stores lazily allocated node link objects, using paged storage for generator-owned IDs.</summary>
internal struct NodeLinkStore<T>
    where T : class, new()
{
    private NodeIdGenerator? _gen;
    private LinkStore<ulong, T> _links;
    private PagedLinkStore<T> _pages;

    /// <summary>Returns the node's stable link object, allocating one when absent.</summary>
    internal T Get(Node node)
    {
        ref T value = ref GetOrAllocateSlot(node);
        return value ??= new T();
    }

    /// <summary>Returns true when a link has already been allocated for the node.</summary>
    internal bool Has(Node node) => TryGet(node) is not null;

    /// <summary>Returns the allocated link object for a node without allocating a link slot or value.</summary>
    internal T? TryGet(Node node)
    {
        ulong id = (ulong)Generator.GetNodeId(node);
        if (id >= AstTools.BlockIdOffset && id < AstTools.BlockIdOffset + LinkStoreLimits.MaxPageLinkCount)
        {
            LinkRef<T>? link = _pages.TryGet(id - AstTools.BlockIdOffset);
            return link is { } existing ? existing.Value : null;
        }

        LinkRef<T>? sparseLink = _links.TryGet(id);
        return sparseLink is { } sparseExisting ? sparseExisting.Value : null;
    }

    private ref T GetOrAllocateSlot(Node node)
    {
        ulong id = (ulong)Generator.GetNodeId(node);
        if (id >= AstTools.BlockIdOffset && id < AstTools.BlockIdOffset + LinkStoreLimits.MaxPageLinkCount)
        {
            return ref _pages.Get(id - AstTools.BlockIdOffset);
        }
        return ref _links.Get(id);
    }

    private NodeIdGenerator Generator => _gen ??= new NodeIdGenerator();
}

/// <summary>Stores lazily allocated symbol link objects, using paged storage for generator-owned IDs.</summary>
internal struct SymbolLinkStore<T>
    where T : class, new()
{
    private SymbolIdGenerator? _gen;
    private LinkStore<ulong, T> _links;
    private PagedLinkStore<T> _pages;

    /// <summary>Returns the symbol's stable link object, allocating one when absent.</summary>
    internal T Get(Symbol symbol)
    {
        ref T value = ref GetOrAllocateSlot(symbol);
        return value ??= new T();
    }

    /// <summary>Returns true when a link has already been allocated for the symbol.</summary>
    internal bool Has(Symbol symbol) => TryGet(symbol) is not null;

    /// <summary>Returns the allocated link object for a symbol without allocating a link slot or value.</summary>
    internal T? TryGet(Symbol symbol)
    {
        ulong id = (ulong)Generator.GetSymbolId(symbol);
        if (id >= AstTools.BlockIdOffset && id < AstTools.BlockIdOffset + LinkStoreLimits.MaxPageLinkCount)
        {
            LinkRef<T>? link = _pages.TryGet(id - AstTools.BlockIdOffset);
            return link is { } existing ? existing.Value : null;
        }

        LinkRef<T>? sparseLink = _links.TryGet(id);
        return sparseLink is { } sparseExisting ? sparseExisting.Value : null;
    }

    private ref T GetOrAllocateSlot(Symbol symbol)
    {
        ulong id = (ulong)Generator.GetSymbolId(symbol);
        if (id >= AstTools.BlockIdOffset && id < AstTools.BlockIdOffset + LinkStoreLimits.MaxPageLinkCount)
        {
            return ref _pages.Get(id - AstTools.BlockIdOffset);
        }
        return ref _links.Get(id);
    }

    private SymbolIdGenerator Generator => _gen ??= new SymbolIdGenerator();
}

internal partial class Checker
{
    /// <summary>Stores node links keyed by node ID with dense paged allocation.</summary>
    internal NodeLinkStore<TypeNodeLinks> TypeNodeLinks;

    /// <summary>Stores resolved symbol links keyed by node ID with dense paged allocation.</summary>
    internal NodeLinkStore<SymbolNodeLinks> SymbolNodeLinks;

    /// <summary>Stores value-symbol links keyed by symbol ID with dense paged allocation.</summary>
    internal SymbolLinkStore<ValueSymbolLinks> ValueSymbolLinks;
}
