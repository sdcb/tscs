// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7), internal/sourcemap/decoder.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated from Go to C# for TypeScriptCS.

using System.Text;
using TypeScriptCS.Core;

namespace TypeScriptCS.SourceMap;

/// <summary>Represents one decoded source map segment.</summary>
internal sealed class Mapping : IEquatable<Mapping>
{
    /// <summary>The zero-based generated line.</summary>
    internal int GeneratedLine { get; set; }

    /// <summary>The generated UTF-16 character offset on the line.</summary>
    internal UTF16Offset GeneratedCharacter { get; set; }

    /// <summary>The source index, or <see cref="MissingSource"/> when absent.</summary>
    internal SourceIndex SourceIndex { get; set; }

    /// <summary>The zero-based source line, or <see cref="MissingLineOrColumn"/> when absent.</summary>
    internal int SourceLine { get; set; }

    /// <summary>The source UTF-16 character offset, or <see cref="MissingUTF16Column"/> when absent.</summary>
    internal UTF16Offset SourceCharacter { get; set; }

    /// <summary>The name index, or <see cref="MissingName"/> when absent.</summary>
    internal NameIndex NameIndex { get; set; }

    /// <summary>Indicates that no source is associated with the mapping.</summary>
    internal static readonly SourceIndex MissingSource = new(-1);

    /// <summary>Indicates that no name is associated with the mapping.</summary>
    internal static readonly NameIndex MissingName = new(-1);

    /// <summary>Indicates that a source line or column is absent.</summary>
    internal const int MissingLineOrColumn = -1;

    /// <summary>Indicates that a source UTF-16 character offset is absent.</summary>
    internal static readonly UTF16Offset MissingUTF16Column = new(-1);

    /// <summary>Compares this mapping with another mapping by reference or field values.</summary>
    public bool Equals(Mapping? other)
    {
        return ReferenceEquals(this, other) ||
            other is not null &&
            GeneratedLine == other.GeneratedLine &&
            GeneratedCharacter.Equals(other.GeneratedCharacter) &&
            SourceIndex == other.SourceIndex &&
            SourceLine == other.SourceLine &&
            SourceCharacter.Equals(other.SourceCharacter) &&
            NameIndex == other.NameIndex;
    }

    public override bool Equals(object? obj)
    {
        return Equals(obj as Mapping);
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(
            GeneratedLine,
            GeneratedCharacter,
            SourceIndex,
            SourceLine,
            SourceCharacter,
            NameIndex);
    }

    /// <summary>Indicates whether the mapping contains complete source coordinates.</summary>
    internal bool IsSourceMapping()
    {
        return SourceIndex != MissingSource &&
            SourceLine != MissingLineOrColumn &&
            !SourceCharacter.Equals(MissingUTF16Column);
    }
}

/// <summary>Incrementally decodes Base64 VLQ source map mappings.</summary>
internal sealed class MappingsDecoder
{
    private readonly string _mappings;
    private readonly byte[] _mappingsUtf8;
    private readonly List<Mapping> _mappingArena = [];
    private bool _done;
    private int _pos;
    private int _generatedLine;
    private UTF16Offset _generatedCharacter;
    private SourceIndex _sourceIndex;
    private int _sourceLine;
    private UTF16Offset _sourceCharacter;
    private NameIndex _nameIndex;
    private Exception? _error;

    private MappingsDecoder(string mappings)
    {
        _mappings = mappings;
        _mappingsUtf8 = Encoding.UTF8.GetBytes(mappings);
    }

    /// <summary>Creates a decoder for the supplied source map mappings string.</summary>
    internal static MappingsDecoder DecodeMappings(string mappings)
    {
        return new MappingsDecoder(mappings);
    }

    /// <summary>Gets the original mappings string.</summary>
    internal string MappingsString()
    {
        return _mappings;
    }

    /// <summary>Gets the current UTF-8 byte offset into the mappings string.</summary>
    internal int Pos()
    {
        return _pos;
    }

    /// <summary>Gets the first decoding error, if any.</summary>
    internal Exception? Error()
    {
        return _error;
    }

    /// <summary>Captures the decoder's current cumulative state as a new mapping.</summary>
    internal Mapping State()
    {
        return CaptureMapping(hasSource: true, hasName: true);
    }

    /// <summary>Enumerates mappings from the decoder's current position.</summary>
    internal IEnumerable<Mapping> Values()
    {
        while (true)
        {
            var (value, done) = Next();
            if (done)
            {
                yield break;
            }
            yield return value!;
        }
    }

    /// <summary>Decodes and returns the next mapping, or reports that iteration is done.</summary>
    internal (Mapping? Value, bool Done) Next()
    {
        while (!_done && _pos < _mappingsUtf8.Length)
        {
            byte ch = _mappingsUtf8[_pos];
            if (ch == ';')
            {
                // New line.
                _generatedLine = unchecked(_generatedLine + 1);
                _generatedCharacter = new UTF16Offset(0);
                _pos++;
                continue;
            }

            if (ch == ',')
            {
                // The next entry is on the same line; no state changes are needed.
                _pos++;
                continue;
            }

            bool hasSource = false;
            bool hasName = false;
            _generatedCharacter = new UTF16Offset(unchecked(
                _generatedCharacter.Value + Base64VLQFormatDecode()));
            if (HasReportedError())
            {
                return StopIterating();
            }
            if (_generatedCharacter.Value < 0)
            {
                return SetErrorAndStopIterating("Invalid generatedCharacter found");
            }

            if (!IsSourceMappingSegmentEnd())
            {
                hasSource = true;

                _sourceIndex = new SourceIndex(unchecked(
                    _sourceIndex.Value + Base64VLQFormatDecode()));
                if (HasReportedError())
                {
                    return StopIterating();
                }
                if (_sourceIndex.Value < 0)
                {
                    return SetErrorAndStopIterating("Invalid sourceIndex found");
                }
                if (IsSourceMappingSegmentEnd())
                {
                    return SetErrorAndStopIterating("Unsupported Format: No entries after sourceIndex");
                }

                _sourceLine = unchecked(_sourceLine + Base64VLQFormatDecode());
                if (HasReportedError())
                {
                    return StopIterating();
                }
                if (_sourceLine < 0)
                {
                    return SetErrorAndStopIterating("Invalid sourceLine found");
                }
                if (IsSourceMappingSegmentEnd())
                {
                    return SetErrorAndStopIterating("Unsupported Format: No entries after sourceLine");
                }

                _sourceCharacter = new UTF16Offset(unchecked(
                    _sourceCharacter.Value + Base64VLQFormatDecode()));
                if (HasReportedError())
                {
                    return StopIterating();
                }
                if (_sourceCharacter.Value < 0)
                {
                    return SetErrorAndStopIterating("Invalid sourceCharacter found");
                }

                if (!IsSourceMappingSegmentEnd())
                {
                    hasName = true;
                    _nameIndex = new NameIndex(unchecked(
                        _nameIndex.Value + Base64VLQFormatDecode()));
                    if (HasReportedError())
                    {
                        return StopIterating();
                    }
                    if (_nameIndex.Value < 0)
                    {
                        return SetErrorAndStopIterating("Invalid nameIndex found");
                    }

                    if (!IsSourceMappingSegmentEnd())
                    {
                        return SetErrorAndStopIterating("Unsupported Error Format: Entries after nameIndex");
                    }
                }
            }

            return (CaptureMapping(hasSource, hasName), false);
        }

        return StopIterating();
    }

    private Mapping CaptureMapping(bool hasSource, bool hasName)
    {
        var mapping = new Mapping
        {
            GeneratedLine = _generatedLine,
            GeneratedCharacter = _generatedCharacter,
            SourceIndex = hasSource ? _sourceIndex : Mapping.MissingSource,
            SourceLine = hasSource ? _sourceLine : Mapping.MissingLineOrColumn,
            SourceCharacter = hasSource ? _sourceCharacter : Mapping.MissingUTF16Column,
            NameIndex = hasName ? _nameIndex : Mapping.MissingName,
        };
        _mappingArena.Add(mapping);
        return mapping;
    }

    private (Mapping? Value, bool Done) StopIterating()
    {
        _done = true;
        return (null, true);
    }

    private void SetError(string error)
    {
        _error = new InvalidOperationException(error);
    }

    private (Mapping? Value, bool Done) SetErrorAndStopIterating(string error)
    {
        SetError(error);
        return StopIterating();
    }

    private bool HasReportedError()
    {
        return _error is not null;
    }

    private bool IsSourceMappingSegmentEnd()
    {
        return _pos == _mappingsUtf8.Length ||
            _mappingsUtf8[_pos] == ',' ||
            _mappingsUtf8[_pos] == ';';
    }

    private int Base64VLQFormatDecode()
    {
        bool moreDigits = true;
        long shiftCount = 0;
        long wideValue = 0;
        for (; moreDigits; _pos++)
        {
            if (_pos >= _mappingsUtf8.Length)
            {
                SetError("Error in decoding base64VLQFormatDecode, past the mapping string");
                return -1;
            }

            // Six-bit Base64 digit.
            int currentByte = Base64FormatDecode(_mappingsUtf8[_pos]);
            if (currentByte == -1)
            {
                SetError("Invalid character in VLQ");
                return -1;
            }

            // If the most significant bit is set, more digits follow.
            moreDigits = (currentByte & 32) != 0;

            // The least significant five bits are the next most significant bits
            // of the final value. Go's int is 64-bit on the target amd64 build;
            // shifts at or beyond bit 64 contribute no bits to that value.
            if (shiftCount < 64)
            {
                wideValue = unchecked(
                    wideValue | ((long)(currentByte & 31) << (int)shiftCount));
            }
            shiftCount += 5;
        }

        // The least significant bit is the sign; the remaining bits form the magnitude.
        long value;
        if ((wideValue & 1) == 0)
        {
            value = wideValue >> 1;
        }
        else
        {
            value = wideValue >> 1;
            value = unchecked(-value);
        }

        return unchecked((int)value);
    }

    private static int Base64FormatDecode(byte ch)
    {
        return ch switch
        {
            >= (byte)'A' and <= (byte)'Z' => ch - 'A',
            >= (byte)'a' and <= (byte)'z' => ch - 'a' + 26,
            >= (byte)'0' and <= (byte)'9' => ch - '0' + 52,
            (byte)'+' => 62,
            (byte)'/' => 63,
            _ => -1,
        };
    }
}
