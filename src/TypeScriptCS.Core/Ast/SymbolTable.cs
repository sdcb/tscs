// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/ast/symbol.go and internal/ast/utilities.go (symbol table helpers).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated from Go to C# for TypeScriptCS; insertion order, name proxies, and nil-table semantics are preserved.

using System.Diagnostics.CodeAnalysis;

namespace TypeScriptCS.Ast;

/// <summary>
/// Maps names to symbols and iterates in insertion order, matching Strada's ordered map.
/// A null reference is an empty table that may be read and iterated but not written.
/// </summary>
/// <remarks>
/// Entries are held in insertion order in one list. Small tables use linear lookup until
/// they exceed sixteen entries, after which an open-addressed index stores entry positions
/// plus one. A name that differs from the symbol's name is stored through a name-proxy symbol
/// whose parent points at the original symbol. The table must not be mutated while iterating.
/// </remarks>
internal sealed class SymbolTable
{
    private const int LinearMax = 16;

    private List<Symbol>? _entries;
    private int[]? _index;

    /// <summary>Creates an empty table, matching the zero value of the upstream map.</summary>
    internal SymbolTable()
    {
    }

    /// <summary>Creates an empty table with no initial allocation.</summary>
    internal static SymbolTable NewSymbolTable()
    {
        return NewSymbolTableWithCapacity(0);
    }

    /// <summary>Creates an empty table, reserving capacity and an index when the hint is large.</summary>
    internal static SymbolTable NewSymbolTableWithCapacity(int capacity)
    {
        var table = new SymbolTable();
        if (capacity > 0)
        {
            table._entries = new List<Symbol>(capacity);
            if (capacity > LinearMax)
            {
                table._index = new int[IndexSizeFor(capacity)];
            }
        }

        return table;
    }

    /// <summary>Returns a new table holding the supplied symbol under the supplied name.</summary>
    internal static SymbolTable SymbolTableOf(string name, Symbol symbol)
    {
        var table = NewSymbolTableWithCapacity(1);
        SetCore(table, name, symbol);
        return table;
    }

    /// <summary>Returns the key stored at the supplied insertion-order position.</summary>
    internal static string KeyAtCore(SymbolTable table, int i)
    {
        return table._entries![i].Name();
    }

    /// <summary>Returns the logical symbol at the supplied position, unwrapping a name proxy.</summary>
    internal static Symbol? SymbolAtCore(SymbolTable table, int i)
    {
        var symbol = table._entries![i];
        if (symbol.Flags() == SymbolFlags.NameProxy)
        {
            return symbol.Parent();
        }

        return symbol;
    }

    /// <summary>Returns the insertion-order position of a key, or -1 when absent or nil.</summary>
    internal static int FindCore(SymbolTable? table, string key)
    {
        if (table is null)
        {
            return -1;
        }

        if (table._index is { Length: > 0 } index)
        {
            var mask = (ulong)index.Length - 1;
            for (var slot = HashKey(key) & mask; ; slot = (slot + 1) & mask)
            {
                var position = index[(int)slot];
                if (position == 0)
                {
                    return -1;
                }

                var entryPosition = position - 1;
                if (KeyAtCore(table, entryPosition) == key)
                {
                    return entryPosition;
                }
            }
        }

        var entries = table._entries;
        if (entries is not null)
        {
            for (var i = 0; i < entries.Count; i++)
            {
                if (KeyAtCore(table, i) == key)
                {
                    return i;
                }
            }
        }

        return -1;
    }

    /// <summary>Returns the entry count, or zero for a nil table.</summary>
    internal static int LenCore(SymbolTable? table)
    {
        return table?._entries?.Count ?? 0;
    }

    /// <summary>Replaces an existing key in place or appends a new key.</summary>
    internal static void SetCore(SymbolTable table, string key, Symbol symbol)
    {
        SetOrAdd(table, key, symbol, replace: true);
    }

    /// <summary>Adds a key only when absent and reports whether an entry was added.</summary>
    internal static bool AddIfAbsentCore(SymbolTable? table, string key, Symbol symbol)
    {
        if (table is null)
        {
            throw new NullReferenceException();
        }

        return SetOrAdd(table, key, symbol, replace: false);
    }

    /// <summary>Deletes a key and rebuilds any active hash index.</summary>
    internal static void DeleteCore(SymbolTable? table, string key)
    {
        if (table is null)
        {
            return;
        }

        var position = FindCore(table, key);
        if (position < 0)
        {
            return;
        }

        table._entries!.RemoveAt(position);
        if (table._index is { Length: > 0 } index)
        {
            Array.Clear(index, 0, index.Length);
            BuildIndex(table);
        }
    }

    /// <summary>Enumerates keys and unwrapped symbols in insertion order.</summary>
    internal static IEnumerable<(string Key, Symbol? Symbol)> EnumerateAll(SymbolTable? table)
    {
        if (table is null)
        {
            yield break;
        }

        var entries = table._entries;
        if (entries is null)
        {
            yield break;
        }

        var count = entries.Count;
        for (var i = 0; i < count; i++)
        {
            yield return (KeyAtCore(table, i), SymbolAtCore(table, i));
        }
    }

    /// <summary>Enumerates keys in insertion order.</summary>
    internal static IEnumerable<string> EnumerateKeys(SymbolTable? table)
    {
        if (table is null)
        {
            yield break;
        }

        var entries = table._entries;
        if (entries is null)
        {
            yield break;
        }

        var count = entries.Count;
        for (var i = 0; i < count; i++)
        {
            yield return KeyAtCore(table, i);
        }
    }

    /// <summary>Enumerates unwrapped symbols in insertion order.</summary>
    internal static IEnumerable<Symbol?> EnumerateValues(SymbolTable? table)
    {
        if (table is null)
        {
            yield break;
        }

        var entries = table._entries;
        if (entries is null)
        {
            yield break;
        }

        var count = entries.Count;
        for (var i = 0; i < count; i++)
        {
            yield return SymbolAtCore(table, i);
        }
    }

    /// <summary>Creates a shallow copy of the table, or returns null for a nil table.</summary>
    internal static SymbolTable? CloneCore(SymbolTable? table)
    {
        if (table is null)
        {
            return null;
        }

        var clone = new SymbolTable();
        if (table._entries is not null)
        {
            clone._entries = new List<Symbol>(table._entries);
        }

        if (clone._entries is { Count: > LinearMax })
        {
            BuildIndex(clone);
        }

        return clone;
    }

    /// <summary>Clears entries while retaining allocated storage, matching the upstream nil check.</summary>
    internal static void ClearCore(SymbolTable? table)
    {
        if (table?._entries is { Count: > 0 } entries)
        {
            entries.Clear();
            if (table._index is { Length: > 0 } index)
            {
                Array.Clear(index, 0, index.Length);
            }
        }
    }

    private static bool SetOrAdd(SymbolTable table, string key, Symbol symbol, bool replace)
    {
        var position = FindCore(table, key);
        if (position >= 0)
        {
            if (replace)
            {
                table._entries![position] = MakeEntry(key, symbol);
            }

            return replace;
        }

        position = LenCore(table);
        var entries = table._entries ??= new List<Symbol>(2);
        entries.Add(MakeEntry(key, symbol));
        if (table._index is { Length: > 0 } index &&
            (long)entries.Count * 4 <= (long)index.Length * 3)
        {
            InsertIndex(table, key, position);
        }
        else if (entries.Count > LinearMax)
        {
            BuildIndex(table);
        }

        return true;
    }

    private static Symbol MakeEntry(string key, Symbol symbol)
    {
        if (key == symbol.Name())
        {
            return symbol;
        }

        var proxy = Symbol.NewSymbol();
        proxy.SetFlags(SymbolFlags.NameProxy);
        proxy.SetName(key);
        proxy.SetParent(symbol);
        return proxy;
    }

    private static int IndexSizeFor(int n)
    {
        var size = 32;
        while ((long)size * 3 < (long)n * 4)
        {
            size *= 2;
        }

        return size;
    }

    private static void InsertIndex(SymbolTable table, string key, int position)
    {
        var index = table._index!;
        var mask = (ulong)index.Length - 1;
        var slot = HashKey(key) & mask;
        while (index[(int)slot] != 0)
        {
            slot = (slot + 1) & mask;
        }

        index[(int)slot] = position + 1;
    }

    private static void BuildIndex(SymbolTable table)
    {
        var indexLength = IndexSizeFor(table._entries?.Count ?? 0);
        if (table._index is null || table._index.Length < indexLength)
        {
            table._index = new int[indexLength];
        }

        var count = table._entries?.Count ?? 0;
        for (var i = 0; i < count; i++)
        {
            InsertIndex(table, KeyAtCore(table, i), i);
        }
    }

    private static ulong HashKey(string key)
    {
        return unchecked((uint)StringComparer.Ordinal.GetHashCode(key));
    }
}

/// <summary>Provides null-receiver-compatible operations for <see cref="SymbolTable"/>.</summary>
internal static class SymbolTableExtensions
{
    /// <summary>Returns the key at the supplied insertion-order position.</summary>
    internal static string KeyAt(this SymbolTable? table, int i)
    {
        if (table is null)
        {
            throw new NullReferenceException();
        }

        return SymbolTable.KeyAtCore(table, i);
    }

    /// <summary>Returns the unwrapped symbol at the supplied insertion-order position.</summary>
    internal static Symbol? SymbolAt(this SymbolTable? table, int i)
    {
        if (table is null)
        {
            throw new NullReferenceException();
        }

        return SymbolTable.SymbolAtCore(table, i);
    }

    /// <summary>Returns the insertion-order position of a key, or -1 when absent or nil.</summary>
    internal static int Find(this SymbolTable? table, string key)
    {
        return SymbolTable.FindCore(table, key);
    }

    /// <summary>Returns the number of entries, or zero for a nil table.</summary>
    internal static int Len(this SymbolTable? table)
    {
        return SymbolTable.LenCore(table);
    }

    /// <summary>Returns the symbol stored under a key, unwrapping a name proxy, or null when absent.</summary>
    internal static Symbol? Get(this SymbolTable? table, string key)
    {
        var position = SymbolTable.FindCore(table, key);
        return position >= 0 ? SymbolTable.SymbolAtCore(table!, position) : null;
    }

    /// <summary>Looks up a key and reports whether it was present.</summary>
    internal static (Symbol? Symbol, bool Ok) Lookup(this SymbolTable? table, string key)
    {
        var position = SymbolTable.FindCore(table, key);
        if (position >= 0)
        {
            return (SymbolTable.SymbolAtCore(table!, position), true);
        }

        return (null, false);
    }

    /// <summary>Replaces an existing key in place, keeping its position, or appends a new key.</summary>
    internal static void Set(this SymbolTable? table, string key, Symbol symbol)
    {
        if (table is null)
        {
            throw new NullReferenceException();
        }

        SymbolTable.SetCore(table, key, symbol);
    }

    /// <summary>Adds a key only when absent and reports whether it was added.</summary>
    internal static bool AddIfAbsent(this SymbolTable? table, string key, Symbol symbol)
    {
        return SymbolTable.AddIfAbsentCore(table, key, symbol);
    }

    /// <summary>Deletes a key when present; a nil table is a no-op.</summary>
    internal static void Delete(this SymbolTable? table, string key)
    {
        SymbolTable.DeleteCore(table, key);
    }

    /// <summary>Enumerates keys and unwrapped symbols in insertion order.</summary>
    internal static IEnumerable<(string Key, Symbol? Symbol)> All(this SymbolTable? table)
    {
        return SymbolTable.EnumerateAll(table);
    }

    /// <summary>Enumerates keys in insertion order.</summary>
    internal static IEnumerable<string> Keys(this SymbolTable? table)
    {
        return SymbolTable.EnumerateKeys(table);
    }

    /// <summary>Enumerates unwrapped symbols in insertion order.</summary>
    internal static IEnumerable<Symbol?> Values(this SymbolTable? table)
    {
        return SymbolTable.EnumerateValues(table);
    }

    /// <summary>Returns a shallow clone, or null for a nil table.</summary>
    [return: NotNullIfNotNull(nameof(table))]
    internal static SymbolTable? Clone(this SymbolTable? table)
    {
        return SymbolTable.CloneCore(table);
    }

    /// <summary>Clears entries while retaining allocated storage; a nil table is a no-op.</summary>
    internal static void Clear(this SymbolTable? table)
    {
        SymbolTable.ClearCore(table);
    }
}

internal static partial class Ast
{
    /// <summary>Returns an initialized symbol table, allocating and assigning it when null.</summary>
    internal static SymbolTable GetSymbolTable(ref SymbolTable? data)
    {
        data ??= SymbolTable.NewSymbolTable();
        return data;
    }

    /// <summary>Returns the symbol's members table, allocating optional metadata on demand.</summary>
    internal static SymbolTable GetMembers(Symbol symbol, SymbolExtraArena arena)
    {
        var extra = symbol.EnsureExtra(arena);
        return GetSymbolTable(ref extra.Members);
    }

    /// <summary>Returns the symbol's exports table, allocating optional metadata on demand.</summary>
    internal static SymbolTable GetExports(Symbol symbol, SymbolExtraArena arena)
    {
        var extra = symbol.EnsureExtra(arena);
        return GetSymbolTable(ref extra.Exports);
    }
}
