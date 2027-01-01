// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7), .reference/TypeScript/tsc/internal/core/arena.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated from Go to C# for TypeScriptCS using bounded managed chunks and stable ref returns.

using System.Runtime.CompilerServices;

namespace TypeScriptCS.Core;

/// <summary>Allocates stable managed references in bounded chunks and exact-length managed slices.</summary>
public struct Arena<T>
{
    private IArenaOwner<T>? _data;
    private int _count;

    /// <summary>Allocates one zero-initialized element and returns a stable reference to its slot.</summary>
    /// <remarks>Keep the returned ref local alive to retain its chunk; resetting or overwriting the arena does not invalidate it.</remarks>
    public ref T New() => ref New(out _, out _);

    /// <summary>Allocates one slot and also exposes its owner and index for link stores.</summary>
    internal ref T New(out IArenaOwner<T> owner, out int index)
    {
        if (Unsafe.SizeOf<T>() > 512)
        {
            // The upstream chunk size is one for values larger than 512 bytes. A managed
            // object slot also supports element types above the CLR array-element limit.
            ArenaSlot<T> slot = new();
            owner = slot;
            index = 0;
            return ref slot.Value;
        }

        return ref NewSmall(out owner, out index);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private ref T NewSmall(out IArenaOwner<T> owner, out int index)
    {
        if (_data is null || _count == _data.Length)
        {
            _data = new ArenaArrayOwner<T>(NextArenaSize(_data?.Length ?? 0));
            _count = 0;
        }

        IArenaOwner<T> data = _data;
        owner = data;
        index = _count;
        _count = index + 1;
        return ref data[index];
    }

    /// <summary>Returns a zero-initialized exact-length slice, or null when size is zero.</summary>
    public T[]? NewSlice(int size)
    {
        if (size == 0)
        {
            return null;
        }
        if (size < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(size));
        }

        // C# arrays have fixed length with no externally visible spare capacity, so each
        // returned slice is an exact-length managed array with independent stable lifetime.
        return AllocateZeroed(size);
    }

    /// <summary>Returns a one-element slice containing the supplied value.</summary>
    public T[] NewSlice1(T t)
    {
        T[] slice = NewSlice(1)!;
        slice[0] = t;
        return slice;
    }

    /// <summary>Clones a non-empty source slice into arena storage, returning null for null or empty input.</summary>
    public T[]? Clone(T[]? t)
    {
        if (t is null || t.Length == 0)
        {
            return null;
        }

        T[] slice = NewSlice(t.Length)!;
        Array.Copy(t, slice, t.Length);
        return slice;
    }

    private static int NextArenaSize(int size)
    {
        int elementSize = Math.Max(Unsafe.SizeOf<T>(), 1);
        int maxSize = Math.Max(512 / elementSize, 1);
        size = Math.Max(size, 1);
        return Math.Min(Math.Min(size * 2, 256), maxSize);
    }

    private static T[] AllocateZeroed(int size)
    {
        T[] result = new T[size];
        if (typeof(T) == typeof(string))
        {
            Array.Fill(result, CoreZero.Value<T>());
        }
        return result;
    }
}

/// <summary>Holds one arena value when its size is larger than 512 bytes.</summary>
internal interface IArenaOwner<T>
{
    int Length { get; }

    ref T this[int index] { get; }
}

/// <summary>Holds a bounded contiguous chunk for ordinary arena values.</summary>
internal sealed class ArenaArrayOwner<T> : IArenaOwner<T>
{
    private readonly T[] _data;

    internal ArenaArrayOwner(int size)
    {
        _data = new T[size];
        if (typeof(T) == typeof(string))
        {
            Array.Fill(_data, CoreZero.Value<T>());
        }
    }

    public int Length => _data.Length;

    public ref T this[int index] => ref _data[index];
}

/// <summary>Holds one arena value when its size is larger than 512 bytes.</summary>
internal sealed class ArenaSlot<T> : IArenaOwner<T>
{
    internal T Value = default!;

    public int Length => 1;

    public ref T this[int index]
    {
        get
        {
            if (index != 0)
            {
                throw new IndexOutOfRangeException();
            }
            return ref Value;
        }
    }
}
