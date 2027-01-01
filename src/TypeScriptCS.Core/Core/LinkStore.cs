// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7), .reference/TypeScript/tsc/internal/core/linkstore.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated from Go to C# for TypeScriptCS with stable managed refs stored through LinkRef.

namespace TypeScriptCS.Core;

/// <summary>Exposes page-geometry constants for paged link stores.</summary>
public static class LinkStore
{
    /// <summary>Number of low bits used as the within-page index.</summary>
    public const int LinkPageShift = 8;

    /// <summary>Number of link slots per page.</summary>
    public const int LinkPageSize = 1 << LinkPageShift;

    /// <summary>Mask extracting the within-page index from a key.</summary>
    public const int LinkPageMask = LinkPageSize - 1;
}

/// <summary>Identifies a stable allocated link slot without exposing a managed interior pointer as a field.</summary>
public readonly struct LinkRef<T> : IEquatable<LinkRef<T>>
{
    private readonly IArenaOwner<T>? _owner;
    private readonly int _index;

    internal LinkRef(IArenaOwner<T> owner, int index)
    {
        _owner = owner;
        _index = index;
    }

    /// <summary>Gets whether this value references an allocated slot.</summary>
    public bool IsAllocated => _owner is not null;

    /// <summary>Gets a stable reference to the linked value.</summary>
    public ref T Value
    {
        get
        {
            IArenaOwner<T>? owner = _owner;
            if (owner is null)
            {
                throw new InvalidOperationException("link is not allocated");
            }
            return ref owner[_index];
        }
    }

    public bool Equals(LinkRef<T> other) => ReferenceEquals(_owner, other._owner) && _index == other._index;

    public override bool Equals(object? obj) => obj is LinkRef<T> other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(_owner, _index);

    public static bool operator ==(LinkRef<T> left, LinkRef<T> right) => left.Equals(right);

    public static bool operator !=(LinkRef<T> left, LinkRef<T> right) => !left.Equals(right);
}

/// <summary>Stores lazily allocated, identity-stable values keyed by comparable lookup keys.</summary>
public struct LinkStore<TKey, TValue>
    where TKey : notnull
{
    private Dictionary<TKey, LinkRef<TValue>>? _entries;
    private Arena<TValue> _arena;

    /// <summary>Returns the existing stable reference for key, allocating a zero-initialized value when absent.</summary>
    public ref TValue Get(TKey key)
    {
        if (_entries is null)
        {
            _entries = new Dictionary<TKey, LinkRef<TValue>>();
        }

        if (!_entries.TryGetValue(key, out LinkRef<TValue> link))
        {
            ref TValue value = ref _arena.New(out IArenaOwner<TValue> owner, out int index);
            link = new LinkRef<TValue>(owner, index);
            _entries.Add(key, link);
            return ref value;
        }
        return ref link.Value;
    }

    /// <summary>Returns true when a link has already been allocated for key.</summary>
    public bool Has(TKey key) => _entries is not null && _entries.ContainsKey(key);

    /// <summary>Returns the allocated link for key, or null when no link exists without allocating one.</summary>
    public LinkRef<TValue>? TryGet(TKey key)
    {
        if (_entries is not null && _entries.TryGetValue(key, out LinkRef<TValue> link))
        {
            return link;
        }
        return null;
    }
}

/// <summary>Stores lazily allocated values keyed by dense unsigned 64-bit keys using sparse fixed-size pages.</summary>
public struct PagedLinkStore<TValue>
{
    private LinkRef<TValue>?[]?[]? _pages;
    private Arena<TValue> _arena;

    /// <summary>Returns the existing stable reference for key, allocating pages and a zero-initialized value when absent.</summary>
    public ref TValue Get(ulong key)
    {
        ulong pageIndex = key >> LinkStore.LinkPageShift;
        if (pageIndex > int.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(key));
        }

        int pageIndex32 = (int)pageIndex;
        if (_pages is null || pageIndex32 >= _pages.Length)
        {
            Array.Resize(ref _pages, pageIndex32 + 1);
        }

        LinkRef<TValue>?[]?[] pages = _pages;
        LinkRef<TValue>?[] page = pages[pageIndex32] ??= new LinkRef<TValue>?[LinkStore.LinkPageSize];
        int offset = (int)(key & (ulong)LinkStore.LinkPageMask);
        if (page[offset] is not { } link)
        {
            ref TValue value = ref _arena.New(out IArenaOwner<TValue> owner, out int index);
            page[offset] = new LinkRef<TValue>(owner, index);
            return ref value;
        }
        return ref link.Value;
    }

    /// <summary>Returns true when a link has already been allocated for key.</summary>
    public bool Has(ulong key) => TryGet(key) is not null;

    /// <summary>Returns the allocated link for key, or null when no link exists without allocating pages or values.</summary>
    public LinkRef<TValue>? TryGet(ulong key)
    {
        ulong pageIndex = key >> LinkStore.LinkPageShift;
        LinkRef<TValue>?[]?[]? pages = _pages;
        if (pages is not null && pageIndex < (ulong)pages.Length)
        {
            LinkRef<TValue>?[]? page = pages[(int)pageIndex];
            if (page is not null)
            {
                return page[(int)(key & (ulong)LinkStore.LinkPageMask)];
            }
        }
        return null;
    }
}
