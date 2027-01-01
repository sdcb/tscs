// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/lsp/lsproto and tsc/internal/ls/lsconv.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: JSON request and response records for the LSP protocol oracle.

namespace TypeScriptCS.Verify.LSPProtocol;

internal sealed class PositionInput
{
    public uint Line { get; set; }
    public uint Character { get; set; }
}

internal sealed class RangeInput
{
    public PositionInput Start { get; set; } = new();
    public PositionInput End { get; set; } = new();
}

internal sealed class TextRangeInput
{
    public int Pos { get; set; }
    public int End { get; set; }
}

internal sealed class ChangeInput
{
    public int Pos { get; set; }
    public int End { get; set; }
    public string NewText { get; set; } = string.Empty;
}

internal sealed class EditInput
{
    public RangeInput Range { get; set; } = new();
    public string NewText { get; set; } = string.Empty;
}

internal sealed class SegmentInput
{
    public int VirtualStart { get; set; }
    public int VirtualEnd { get; set; }
    public int OriginalStart { get; set; }
    public int OriginalEnd { get; set; }
    public int Kind { get; set; }
    public int Features { get; set; }
}

internal sealed class MappedInput
{
    public string OriginalText { get; set; } = string.Empty;
    public string VirtualText { get; set; } = string.Empty;
    public SegmentInput[] Segments { get; set; } = [];
}

internal sealed class OracleCaseRequest
{
    public string Name { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;
    public string Encoding { get; set; } = string.Empty;
    public int[] ByteOffsets { get; set; } = [];
    public int[] LineOffsets { get; set; } = [];
    public PositionInput[] Positions { get; set; } = [];
    public TextRangeInput[] ToRanges { get; set; } = [];
    public RangeInput[] FromRanges { get; set; } = [];
    public ChangeInput[] Changes { get; set; } = [];
    public EditInput[] Edits { get; set; } = [];
    public MappedInput? Mapped { get; set; }
}

internal sealed class PositionFidelity
{
    public PositionInput Position { get; set; } = new();
    public int Fidelity { get; set; }
}

internal sealed class MappedPosition
{
    public int Position { get; set; }
    public int Fidelity { get; set; }
}

internal sealed class RangeFidelity
{
    public RangeInput Range { get; set; } = new();
    public int Fidelity { get; set; }
}

internal sealed class MappedRange
{
    public TextRangeInput Span { get; set; } = new();
    public int Fidelity { get; set; }
}

internal sealed class TextRangeOutput
{
    public int Pos { get; set; }
    public int End { get; set; }
}

internal sealed class TextEditOutput
{
    public RangeInput Range { get; set; } = new();
    public string NewText { get; set; } = string.Empty;
}

internal sealed class ChangeOutput
{
    public int Pos { get; set; }
    public int End { get; set; }
    public string NewText { get; set; } = string.Empty;
}

internal sealed class OracleResponse
{
    public string Name { get; set; } = string.Empty;
    public bool Panicked { get; set; }
    public bool AsciiOnly { get; set; }
    public int[] LineStarts { get; set; } = [];
    public int[] LineIndexes { get; set; } = [];
    public PositionFidelity[] ToPositions { get; set; } = [];
    public MappedPosition[][] FromPositions { get; set; } = [];
    public RangeFidelity[] ToRanges { get; set; } = [];
    public MappedRange[][] FromRanges { get; set; } = [];
    public TextRangeOutput[] FromRangesToOriginal { get; set; } = [];
    public TextEditOutput[]? TextEdits { get; set; }
    public ChangeOutput[] ReverseEdits { get; set; } = [];
}

internal sealed class OracleEnvelope
{
    public string GoVersion { get; set; } = string.Empty;
    public OracleResponse[] Results { get; set; } = [];
}
