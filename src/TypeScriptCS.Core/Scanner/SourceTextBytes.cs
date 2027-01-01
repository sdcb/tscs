// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/scanner/scanner.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: immutable UTF-8 byte view shared by scanner and parser
// helpers to preserve Go string-slice byte offsets, including invalid UTF-8 bytes,
// without re-encoding the entire source text.

namespace TypeScriptCS.Scanner;

/// <summary>
/// An immutable view over a contiguous range of UTF-8 source bytes.
/// </summary>
/// <remarks>
/// The view owns a strong reference to its immutable backing buffer. Copies and slices
/// remain valid after a <see cref="Scanner"/> replaces or resets its own source buffer.
/// No instance is pooled or stored in static state.
/// </remarks>
internal readonly struct SourceTextBytes
{
    private readonly byte[]? _buffer;
    private readonly int _start;
    private readonly int _length;

    private SourceTextBytes(byte[]? buffer, int start, int length)
    {
        if (buffer is null)
        {
            if (start != 0 || length != 0)
            {
                throw new ArgumentOutOfRangeException(nameof(length));
            }
        }
        else if ((uint)start > (uint)buffer.Length || (uint)length > (uint)(buffer.Length - start))
        {
            throw new ArgumentOutOfRangeException(nameof(length));
        }

        _buffer = buffer;
        _start = start;
        _length = length;
    }

    internal static SourceTextBytes Empty => default;

    internal int Length => _length;

    internal bool IsEmpty => _length == 0;

    internal ReadOnlySpan<byte> Span => _buffer is null ? default : _buffer.AsSpan(_start, _length);

    internal byte this[int index]
    {
        get
        {
            if ((uint)index >= (uint)_length)
            {
                throw new IndexOutOfRangeException();
            }

            return _buffer![_start + index];
        }
    }

    /// <summary>
    /// Wraps a byte buffer without copying. The caller must not mutate the buffer while
    /// any view of it is reachable.
    /// </summary>
    internal static SourceTextBytes Wrap(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        return new SourceTextBytes(bytes, 0, bytes.Length);
    }

    /// <summary>Copies raw bytes once and returns an immutable view over the copy.</summary>
    internal static SourceTextBytes CopyFrom(ReadOnlySpan<byte> bytes)
    {
        return bytes.IsEmpty ? default : new SourceTextBytes(bytes.ToArray(), 0, bytes.Length);
    }

    /// <summary>Encodes UTF-16 text once using the scanner's existing UTF-8 replacement rules.</summary>
    internal static SourceTextBytes FromString(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return Wrap(ScannerUTF8.Encode(text));
    }

    internal ReadOnlySpan<byte> AsSpan()
    {
        return Span;
    }

    internal ReadOnlySpan<byte> AsSpan(int start)
    {
        if ((uint)start > (uint)_length)
        {
            throw new ArgumentOutOfRangeException(nameof(start));
        }

        return _buffer is null ? default : _buffer.AsSpan(_start + start, _length - start);
    }

    internal ReadOnlySpan<byte> AsSpan(int start, int length)
    {
        if ((uint)start > (uint)_length || (uint)length > (uint)(_length - start))
        {
            throw new ArgumentOutOfRangeException(nameof(length));
        }

        return _buffer is null ? default : _buffer.AsSpan(_start + start, length);
    }

    internal SourceTextBytes Slice(int start)
    {
        if ((uint)start > (uint)_length)
        {
            throw new ArgumentOutOfRangeException(nameof(start));
        }

        return new SourceTextBytes(_buffer, _start + start, _length - start);
    }

    internal SourceTextBytes Slice(int start, int length)
    {
        if ((uint)start > (uint)_length || (uint)length > (uint)(_length - start))
        {
            throw new ArgumentOutOfRangeException(nameof(length));
        }

        return new SourceTextBytes(_buffer, _start + start, length);
    }

    internal int IndexOf(byte value)
    {
        return Span.IndexOf(value);
    }
}
