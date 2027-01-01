// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7), tsc/internal/ast/positionmap.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated from Go to C# for TypeScriptCS; offsets remain UTF-8 byte positions.

using System.Buffers;
using System.Text;

namespace TypeScriptCS.Ast;

/// <summary>
/// Provides bidirectional mapping between UTF-8 byte offsets and UTF-16 code unit offsets.
/// </summary>
/// <remarks>
/// For ASCII-only text the two offsets are identical. A .NET string is encoded as UTF-8 before
/// scanning, and a lone UTF-16 surrogate is mapped by the UTF-8 encoder to a three-byte replacement
/// sequence, matching the three-byte width of the upstream JavaScript string surrogate sentinel.
/// </remarks>
internal sealed class PositionMap
{
    private readonly bool _asciiOnly;
    private readonly PositionMapEntry[] _entries;

    private PositionMap(bool asciiOnly, PositionMapEntry[] entries)
    {
        _asciiOnly = asciiOnly;
        _entries = entries;
    }

    private readonly struct PositionMapEntry
    {
        internal PositionMapEntry(int utf8Pos, int delta)
        {
            UTF8Pos = utf8Pos;
            Delta = delta;
        }

        internal int UTF8Pos { get; }

        internal int Delta { get; }
    }

    /// <summary>Builds a position map for the supplied text.</summary>
    internal static PositionMap ComputePositionMap(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        byte[] bytes = Encoding.UTF8.GetBytes(text);
        List<PositionMapEntry>? entries = null;
        int delta = 0;
        for (int i = 0; i < bytes.Length;)
        {
            byte b = bytes[i];
            if (b < 0x80)
            {
                i++;
                continue;
            }

            OperationStatus status = Rune.DecodeFromUtf8(bytes.AsSpan(i), out Rune rune, out int size);
            if (status != OperationStatus.Done)
            {
                rune = Rune.ReplacementChar;
                size = 1;
            }

            int utf16Size = rune.Value >= 0x10000 ? 2 : 1;
            delta += size - utf16Size;
            (entries ??= new List<PositionMapEntry>()).Add(new PositionMapEntry(i + size, delta));
            i += size;
        }

        return new PositionMap(
            entries is null,
            entries is null ? Array.Empty<PositionMapEntry>() : entries.ToArray());
    }

    /// <summary>Returns true when the text is ASCII-only and both offsets are identical.</summary>
    internal bool IsAsciiOnly()
    {
        return _asciiOnly;
    }

    /// <summary>Converts a UTF-8 byte offset to a UTF-16 code unit offset.</summary>
    internal int UTF8ToUTF16(int utf8Offset)
    {
        if (_asciiOnly)
        {
            return utf8Offset;
        }

        // Find the last entry whose UTF8Pos is at most utf8Offset.
        int lo = 0;
        int hi = _entries.Length;
        while (lo < hi)
        {
            int mid = lo + ((hi - lo) / 2);
            if (_entries[mid].UTF8Pos <= utf8Offset)
            {
                lo = mid + 1;
            }
            else
            {
                hi = mid;
            }
        }

        if (lo == 0)
        {
            // Before any multi-byte character.
            return utf8Offset;
        }

        return unchecked(utf8Offset - _entries[lo - 1].Delta);
    }

    /// <summary>Converts a UTF-16 code unit offset to a UTF-8 byte offset.</summary>
    internal int UTF16ToUTF8(int utf16Offset)
    {
        if (_asciiOnly)
        {
            return utf16Offset;
        }

        // Find the last entry whose UTF8Pos - Delta is at most utf16Offset.
        int lo = 0;
        int hi = _entries.Length;
        while (lo < hi)
        {
            int mid = lo + ((hi - lo) / 2);
            int utf16Pos = unchecked(_entries[mid].UTF8Pos - _entries[mid].Delta);
            if (utf16Pos <= utf16Offset)
            {
                lo = mid + 1;
            }
            else
            {
                hi = mid;
            }
        }

        if (lo == 0)
        {
            return utf16Offset;
        }

        return unchecked(utf16Offset + _entries[lo - 1].Delta);
    }
}
