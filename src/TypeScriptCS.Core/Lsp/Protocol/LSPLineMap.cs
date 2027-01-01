// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/ls/lsconv/linemap.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated LSP line-start scanning to C# while preserving
// UTF-8 byte offsets and the protocol's CR, LF, and CRLF line breaks.

using System.Buffers;
using System.Collections;
using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;

namespace TypeScriptCS.Lsp.Protocol;

/// <summary>Represents LSP line-start offsets as UTF-8 byte positions.</summary>
internal readonly struct LSPLineStarts : IReadOnlyList<TextPos>
{
    private readonly TextPos[]? _lineStarts;

    /// <summary>Initializes a line-start collection that shares the supplied backing array.</summary>
    internal LSPLineStarts(TextPos[]? lineStarts)
    {
        _lineStarts = lineStarts;
    }

    /// <summary>Gets the number of line starts.</summary>
    internal int Length => _lineStarts?.Length ?? 0;

    /// <summary>Gets the number of line starts.</summary>
    public int Count => Length;

    /// <summary>Gets the UTF-8 byte offset of the line start at the supplied index.</summary>
    internal TextPos this[int index]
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

    TextPos IReadOnlyList<TextPos>.this[int index] => this[index];

    /// <summary>Returns the line-start offsets as a span.</summary>
    internal ReadOnlySpan<TextPos> AsSpan()
    {
        return _lineStarts is null ? ReadOnlySpan<TextPos>.Empty : _lineStarts;
    }

    public IEnumerator<TextPos> GetEnumerator()
    {
        return ((IEnumerable<TextPos>)(_lineStarts ?? Array.Empty<TextPos>())).GetEnumerator();
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>Caches LSP line starts and the UTF-8 to UTF-16 position map for one document text.</summary>
internal sealed class LSPLineMap
{
    private LSPLineMap(LSPLineStarts lineStarts, bool asciiOnly, PositionMap positionMap)
    {
        LineStarts = lineStarts;
        AsciiOnly = asciiOnly;
        PositionMap = positionMap;
    }

    /// <summary>Gets the line starts in UTF-8 byte offsets.</summary>
    internal LSPLineStarts LineStarts { get; }

    /// <summary>Gets whether every byte in the document is ASCII.</summary>
    internal bool AsciiOnly { get; }

    /// <summary>Gets the reusable UTF-8 byte to UTF-16 code unit map for the same text.</summary>
    internal PositionMap PositionMap { get; }

    /// <summary>
    /// Computes LSP line starts. Only LF, CR, and CRLF are line breaks, unlike ECMAScript's
    /// additional Unicode line separators.
    /// </summary>
    internal static LSPLineMap ComputeLSPLineStarts(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        byte[] bytes = Encoding.UTF8.GetBytes(text);
        int capacity = 1;
        foreach (byte value in bytes)
        {
            if (value == (byte)'\n')
            {
                capacity++;
            }
        }

        var lineStarts = new List<TextPos>(capacity);
        bool asciiOnly = true;
        int textLength = bytes.Length;
        int pos = 0;
        int lineStart = 0;
        while (pos < textLength)
        {
            byte value = bytes[pos];
            if (value < 0x80)
            {
                pos++;
                switch (value)
                {
                    case (byte)'\r':
                        if (pos < textLength && bytes[pos] == (byte)'\n')
                        {
                            pos++;
                        }
                        goto case (byte)'\n';
                    case (byte)'\n':
                        lineStarts.Add((TextPos)lineStart);
                        lineStart = pos;
                        break;
                }
            }
            else
            {
                OperationStatus status = Rune.DecodeFromUtf8(bytes.AsSpan(pos), out _, out int size);
                if (status != OperationStatus.Done)
                {
                    size = 1;
                }

                pos += size;
                asciiOnly = false;
            }
        }

        lineStarts.Add((TextPos)lineStart);
        return new LSPLineMap(
            new LSPLineStarts(lineStarts.ToArray()),
            asciiOnly,
            PositionMap.ComputePositionMap(text));
    }

    /// <summary>Returns the index of the line start containing the supplied UTF-8 byte position.</summary>
    internal int ComputeIndexOfLineStart(TextPos targetPos)
    {
        int low = 0;
        int high = LineStarts.Length;
        while (low < high)
        {
            int middle = low + ((high - low) >> 1);
            if (LineStarts[middle].Value < targetPos.Value)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        bool found = low < LineStarts.Length && LineStarts[low] == targetPos;
        if (!found && low > 0)
        {
            low--;
        }

        return low;
    }
}
