// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7), tsc/internal/core/core.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated from Go to C# for TypeScriptCS; source lengths are measured from UTF-8 bytes.

using System.Buffers;
using System.Text;

namespace TypeScriptCS.Core;

/// <summary>Represents a character offset measured in UTF-16 code units.</summary>
public readonly struct UTF16Offset : IEquatable<UTF16Offset>, IComparable<UTF16Offset>
{
    private readonly int _value;

    /// <summary>Initializes a UTF-16 offset with the supplied signed 32-bit value.</summary>
    public UTF16Offset(int value)
    {
        _value = value;
    }

    /// <summary>Gets the signed 32-bit UTF-16 offset value.</summary>
    public int Value => _value;

    /// <summary>Returns the number of UTF-16 code units needed to represent a UTF-8 encoded string.</summary>
    public static UTF16Offset UTF16Len(string s)
    {
        ArgumentNullException.ThrowIfNull(s);

        // Fast path: ASCII bytes map directly to one UTF-16 code unit each.
        byte[] bytes = Encoding.UTF8.GetBytes(s);
        for (int i = 0; i < bytes.Length; i++)
        {
            if (bytes[i] >= 0x80)
            {
                int count = i;
                int pos = i;
                while (pos < bytes.Length)
                {
                    OperationStatus status = Rune.DecodeFromUtf8(bytes.AsSpan(pos), out Rune ch, out int size);
                    if (status != OperationStatus.Done)
                    {
                        ch = Rune.ReplacementChar;
                        size = 1;
                    }
                    count = unchecked(count + (ch.Value >= 0x10000 ? 2 : 1));
                    pos += size;
                }
                return new UTF16Offset(count);
            }
        }
        return new UTF16Offset(bytes.Length);
    }

    /// <summary>Converts an integer to a UTF-16 offset, matching the upstream defined integer conversion.</summary>
    public static explicit operator UTF16Offset(int value) => new(value);

    /// <summary>Converts a UTF-16 offset to its signed 32-bit integer value.</summary>
    public static explicit operator int(UTF16Offset value) => value._value;

    /// <summary>Adds two offsets using wrapping 32-bit arithmetic.</summary>
    public static UTF16Offset operator +(UTF16Offset left, UTF16Offset right) => unchecked(new UTF16Offset(left._value + right._value));

    /// <summary>Subtracts two offsets using wrapping 32-bit arithmetic.</summary>
    public static UTF16Offset operator -(UTF16Offset left, UTF16Offset right) => unchecked(new UTF16Offset(left._value - right._value));

    public static bool operator ==(UTF16Offset left, UTF16Offset right) => left._value == right._value;

    public static bool operator !=(UTF16Offset left, UTF16Offset right) => left._value != right._value;

    public static bool operator <(UTF16Offset left, UTF16Offset right) => left._value < right._value;

    public static bool operator <=(UTF16Offset left, UTF16Offset right) => left._value <= right._value;

    public static bool operator >(UTF16Offset left, UTF16Offset right) => left._value > right._value;

    public static bool operator >=(UTF16Offset left, UTF16Offset right) => left._value >= right._value;

    public bool Equals(UTF16Offset other) => _value == other._value;

    public override bool Equals(object? obj) => obj is UTF16Offset other && Equals(other);

    public override int GetHashCode() => _value;

    public int CompareTo(UTF16Offset other) => _value.CompareTo(other._value);
}
