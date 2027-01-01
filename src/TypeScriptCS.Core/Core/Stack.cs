// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7), .reference/TypeScript/tsc/internal/core/stack.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated from Go to C# for TypeScriptCS with zero-value and slot-clearing semantics.

namespace TypeScriptCS.Core;

/// <summary>A last-in, first-out stack with Go zero-value usability and popped-slot clearing.</summary>
public struct Stack<T>
{
    private T[]? _data;
    private int _count;

    /// <summary>Pushes an item onto the stack.</summary>
    public void Push(T item)
    {
        if (_data is null || _count == _data.Length)
        {
            int newCapacity = _data is null || _data.Length == 0 ? 1 : checked(_data.Length * 2);
            T[] grown = new T[newCapacity];
            if (_count > 0)
            {
                Array.Copy(_data!, 0, grown, 0, _count);
            }
            _data = grown;
        }

        _data[_count] = item;
        _count++;
    }

    /// <summary>Removes and returns the last item, clearing its former slot.</summary>
    public T Pop()
    {
        int length = _count;
        if (length == 0)
        {
            throw new InvalidOperationException("stack is empty");
        }

        T item = _data![length - 1];
        _data[length - 1] = CoreZero.Value<T>();
        _count = length - 1;
        return item;
    }

    /// <summary>Returns the last item without removing it.</summary>
    public T Peek()
    {
        int length = _count;
        if (length == 0)
        {
            throw new InvalidOperationException("stack is empty");
        }
        return _data![length - 1];
    }

    /// <summary>Returns the number of items currently in the stack.</summary>
    public int Len() => _count;
}
