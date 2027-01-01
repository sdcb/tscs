// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7), tsc/internal/core/core.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated from Go to C# for TypeScriptCS; line starts remain UTF-8 byte offsets.

using System.Buffers;
using System.Collections;
using System.Text;

namespace TypeScriptCS.Core;

/// <summary>Represents ECMAScript line start offsets as UTF-8 byte positions.</summary>
public readonly struct ECMALineStarts : IReadOnlyList<TextPos>
{
    private readonly TextPos[]? _lineStarts;

    /// <summary>Initializes a line start collection that shares the supplied backing array.</summary>
    public ECMALineStarts(TextPos[]? lineStarts)
    {
        _lineStarts = lineStarts;
    }

    /// <summary>Gets the number of line starts.</summary>
    public int Length => _lineStarts?.Length ?? 0;

    /// <summary>Gets the number of line starts.</summary>
    public int Count => Length;

    /// <summary>Gets the UTF-8 byte offset of the line start at the supplied index.</summary>
    public TextPos this[int index]
    {
        get
        {
            TextPos[]? lineStarts = _lineStarts;
            if (lineStarts is null)
            {
                throw new IndexOutOfRangeException();
            }
            return lineStarts[index];
        }
    }

    /// <summary>Returns the line start offsets as a read-only span.</summary>
    public ReadOnlySpan<TextPos> AsSpan()
    {
        return _lineStarts is null ? ReadOnlySpan<TextPos>.Empty : _lineStarts;
    }

    /// <summary>Computes all ECMAScript line start offsets for UTF-8 encoded text.</summary>
    public static ECMALineStarts ComputeECMALineStarts(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        int capacity = 1;
        foreach (char ch in text)
        {
            if (ch == '\n')
            {
                capacity++;
            }
        }

        List<TextPos> result = new(capacity);
        foreach (TextPos lineStart in ComputeECMALineStartsSeq(text))
        {
            result.Add(lineStart);
        }
        return new ECMALineStarts(result.ToArray());
    }

    /// <summary>Lazily yields ECMAScript line start offsets for UTF-8 encoded text.</summary>
    public static IEnumerable<TextPos> ComputeECMALineStartsSeq(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        byte[] bytes = Encoding.UTF8.GetBytes(text);
        int textLen = bytes.Length;
        int pos = 0;
        int lineStart = 0;
        while (pos < textLen)
        {
            byte b = bytes[pos];
            if (b < 0x80)
            {
                pos++;
                switch (b)
                {
                    case (byte)'\r':
                        if (pos < textLen && bytes[pos] == (byte)'\n')
                        {
                            pos++;
                        }
                        goto case (byte)'\n';
                    case (byte)'\n':
                        yield return (TextPos)lineStart;
                        lineStart = pos;
                        break;
                }
            }
            else
            {
                OperationStatus status = Rune.DecodeFromUtf8(bytes.AsSpan(pos), out Rune ch, out int size);
                if (status != OperationStatus.Done)
                {
                    ch = Rune.ReplacementChar;
                    size = 1;
                }
                pos += size;
                if (IsLineBreak(ch))
                {
                    yield return (TextPos)lineStart;
                    lineStart = pos;
                }
            }
        }
        yield return (TextPos)lineStart;
    }

    /// <summary>Returns the zero-based line and UTF-8 byte offset from that line's start.</summary>
    public static (int Line, int ByteOffset) PositionToLineAndByteOffset(int position, ECMALineStarts lineStarts)
    {
        return PositionToLineAndByteOffset(position, lineStarts.AsSpan());
    }

    /// <summary>Returns the zero-based line and UTF-8 byte offset from that line's start.</summary>
    public static (int Line, int ByteOffset) PositionToLineAndByteOffset(int position, ReadOnlySpan<TextPos> lineStarts)
    {
        int low = 0;
        int high = lineStarts.Length;
        while (low < high)
        {
            int middle = low + ((high - low) >> 1);
            if (lineStarts[middle].Value > position)
            {
                high = middle;
            }
            else
            {
                low = middle + 1;
            }
        }

        int line = Math.Max(low - 1, 0);
        if ((uint)line >= (uint)lineStarts.Length)
        {
            throw new IndexOutOfRangeException();
        }
        int byteOffset = unchecked(position - lineStarts[line].Value);
        return (line, byteOffset);
    }

    /// <summary>Returns the zero-based line and UTF-8 byte offset using SourceMap integer line starts.</summary>
    public static (int Line, int ByteOffset) PositionToLineAndByteOffset(int position, int[]? lineStarts)
    {
        if (lineStarts is null)
        {
            throw new IndexOutOfRangeException();
        }

        int low = 0;
        int high = lineStarts.Length;
        while (low < high)
        {
            int middle = low + ((high - low) >> 1);
            if (lineStarts[middle] > position)
            {
                high = middle;
            }
            else
            {
                low = middle + 1;
            }
        }

        int line = Math.Max(low - 1, 0);
        if ((uint)line >= (uint)lineStarts.Length)
        {
            throw new IndexOutOfRangeException();
        }
        int byteOffset = unchecked(position - lineStarts[line]);
        return (line, byteOffset);
    }

    /// <summary>Converts the line starts to a new signed 32-bit integer array for SourceMap interop.</summary>
    public int[] ToInt32Array()
    {
        if (_lineStarts is null)
        {
            return Array.Empty<int>();
        }

        int[] result = new int[_lineStarts.Length];
        for (int i = 0; i < result.Length; i++)
        {
            result[i] = _lineStarts[i].Value;
        }
        return result;
    }

    /// <summary>Implicitly views the line starts as the same underlying TextPos array.</summary>
    public static implicit operator TextPos[](ECMALineStarts lineStarts)
    {
        return lineStarts._lineStarts ?? Array.Empty<TextPos>();
    }

    /// <summary>Implicitly wraps a TextPos array without copying it.</summary>
    public static implicit operator ECMALineStarts(TextPos[]? lineStarts)
    {
        return new ECMALineStarts(lineStarts);
    }

    /// <summary>Implicitly converts line start offsets to SourceMap's signed 32-bit integer representation.</summary>
    public static implicit operator int[](ECMALineStarts lineStarts)
    {
        return lineStarts.ToInt32Array();
    }

    public IEnumerator<TextPos> GetEnumerator()
    {
        return ((IEnumerable<TextPos>)(_lineStarts ?? Array.Empty<TextPos>())).GetEnumerator();
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
        return GetEnumerator();
    }

    private static bool IsLineBreak(Rune ch)
    {
        return ch.Value is 0x0A or 0x0D or 0x2028 or 0x2029;
    }
}
