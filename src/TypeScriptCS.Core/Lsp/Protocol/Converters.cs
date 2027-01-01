// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/ls/lsconv/converters.go and tsc/internal/ls/format.go.
// Source for reverse edit conversion: tsc/internal/fourslash/fourslash.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: translated LSP coordinate, span-map projection, and
// TextEdit conversion helpers to C# using UTF-8 byte offsets and the shared PositionMap.

using System.Buffers;
using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.SpanMap;
using TypeScriptCS.TsPath;
using SpanMapType = TypeScriptCS.SpanMap.SpanMap;

namespace TypeScriptCS.Lsp.Protocol;

/// <summary>Represents source text consumed by the LSP converters.</summary>
internal interface Script
{
    /// <summary>Gets the virtual source file name.</summary>
    RootedFilePath FileName { get; }

    /// <summary>Gets the original source file name before content mapping.</summary>
    RootedFilePath OriginalFileName();

    /// <summary>Gets the virtual source text.</summary>
    string Text { get; }

    /// <summary>Gets the map from virtual to original spans, or null for a normal file.</summary>
    SpanMapType? SpanMap();

    /// <summary>Gets the original source text before content mapping.</summary>
    string OriginalText();
}

/// <summary>Pairs a converted virtual span with its owning script.</summary>
internal readonly struct MappedSpan<T>
{
    internal MappedSpan(T script, TextRange span, Fidelity fidelity)
    {
        Script = script;
        Span = span;
        Fidelity = fidelity;
    }

    /// <summary>Gets the script that owns the converted span.</summary>
    internal T Script { get; }

    /// <summary>Gets the converted UTF-8 byte range.</summary>
    internal TextRange Span { get; }

    /// <summary>Gets the fidelity of the conversion.</summary>
    internal Fidelity Fidelity { get; }
}

/// <summary>Pairs a converted virtual position with its owning script.</summary>
internal readonly struct MappedPosition<T>
{
    internal MappedPosition(T script, TextPos position, Fidelity fidelity)
    {
        Script = script;
        Position = position;
        Fidelity = fidelity;
    }

    /// <summary>Gets the script that owns the converted position.</summary>
    internal T Script { get; }

    /// <summary>Gets the converted UTF-8 byte position.</summary>
    internal TextPos Position { get; }

    /// <summary>Gets the fidelity of the conversion.</summary>
    internal Fidelity Fidelity { get; }
}

/// <summary>Converts between LSP positions/ranges and UTF-8 source offsets, including content maps.</summary>
internal sealed class Converters
{
    private readonly Func<RootedFilePath, LSPLineMap> _getLineMap;
    private readonly PositionEncodingKind _positionEncoding;

    private Converters(PositionEncodingKind positionEncoding, Func<RootedFilePath, LSPLineMap> getLineMap)
    {
        _getLineMap = getLineMap;
        _positionEncoding = positionEncoding;
    }

    /// <summary>Creates converters for the negotiated encoding and line-map provider.</summary>
    internal static Converters NewConverters(
        PositionEncodingKind positionEncoding,
        Func<RootedFilePath, LSPLineMap> getLineMap)
    {
        return new Converters(positionEncoding, getLineMap);
    }

    /// <summary>Converts a rooted file name to its protocol document URI.</summary>
    internal static DocumentUri FileNameToDocumentURI(RootedFilePath fileName)
    {
        return ProtocolUri.PathToDocumentURI(fileName.AsPath());
    }

    /// <summary>Converts a rooted path to its protocol document URI.</summary>
    internal static DocumentUri PathToDocumentURI(RootedPath rootedPath)
    {
        return ProtocolUri.PathToDocumentURI(rootedPath);
    }

    /// <summary>Converts a source range to an LSP range, mapping virtual text back to original text when needed.</summary>
    internal (Range Range, Fidelity Fidelity) ToLSPRange(Script script, TextRange textRange)
    {
        (Script mappedScript, TextRange mappedRange, Fidelity fidelity) = VirtualRangeToOriginal(script, textRange, feature: null);
        return (
            new Range(
                PositionToLineAndCharacter(mappedScript, (TextPos)mappedRange.Pos),
                PositionToLineAndCharacter(mappedScript, (TextPos)mappedRange.End)),
            fidelity);
    }

    /// <summary>Converts a source range to an LSP range, mapping it back to original text when needed.</summary>
    internal (Range Range, Fidelity Fidelity) ToLSPRange(SourceFile script, TextRange textRange)
    {
        return ToLSPRange(new SourceFileScript(script), textRange);
    }

    /// <summary>Converts a feature-filtered source range to an LSP range.</summary>
    internal (Range Range, Fidelity Fidelity) ToLSPRangeForFeature(Script script, TextRange textRange, Feature feature)
    {
        (Script mappedScript, TextRange mappedRange, Fidelity fidelity) = VirtualRangeToOriginal(script, textRange, feature);
        return (
            new Range(
                PositionToLineAndCharacter(mappedScript, (TextPos)mappedRange.Pos),
                PositionToLineAndCharacter(mappedScript, (TextPos)mappedRange.End)),
            fidelity);
    }

    /// <summary>Converts a feature-filtered source range to an LSP range.</summary>
    internal (Range Range, Fidelity Fidelity) ToLSPRangeForFeature(SourceFile script, TextRange textRange, Feature feature)
    {
        return ToLSPRangeForFeature(new SourceFileScript(script), textRange, feature);
    }

    /// <summary>Converts a source UTF-8 byte position to an LSP position.</summary>
    internal (Position Position, Fidelity Fidelity) ToLSPPosition(Script script, TextPos position)
    {
        (Script mappedScript, TextPos mappedPosition, Fidelity fidelity) = VirtualPositionToOriginal(script, position, feature: null);
        return (PositionToLineAndCharacter(mappedScript, mappedPosition), fidelity);
    }

    /// <summary>Converts a source UTF-8 byte position to an LSP position.</summary>
    internal (Position Position, Fidelity Fidelity) ToLSPPosition(SourceFile script, TextPos position)
    {
        return ToLSPPosition(new SourceFileScript(script), position);
    }

    /// <summary>Converts a feature-filtered source UTF-8 byte position to an LSP position.</summary>
    internal (Position Position, Fidelity Fidelity) ToLSPPositionForFeature(Script script, TextPos position, Feature feature)
    {
        (Script mappedScript, TextPos mappedPosition, Fidelity fidelity) = VirtualPositionToOriginal(script, position, feature);
        return (PositionToLineAndCharacter(mappedScript, mappedPosition), fidelity);
    }

    /// <summary>Converts a feature-filtered source UTF-8 byte position to an LSP position.</summary>
    internal (Position Position, Fidelity Fidelity) ToLSPPositionForFeature(SourceFile script, TextPos position, Feature feature)
    {
        return ToLSPPositionForFeature(new SourceFileScript(script), position, feature);
    }

    /// <summary>Converts a source range and original file name to a protocol location.</summary>
    internal (Location Location, Fidelity Fidelity) ToLSPLocation(Script script, TextRange range)
    {
        (Range lspRange, Fidelity fidelity) = ToLSPRange(script, range);
        return (
            new Location
            {
                Uri = FileNameToDocumentURI(script.OriginalFileName()),
                Range = lspRange,
            },
            fidelity);
    }

    /// <summary>Converts a source range and original file name to a protocol location.</summary>
    internal (Location Location, Fidelity Fidelity) ToLSPLocation(SourceFile script, TextRange range)
    {
        return ToLSPLocation(new SourceFileScript(script), range);
    }

    /// <summary>Converts a feature-filtered source range and original file name to a protocol location.</summary>
    internal (Location Location, Fidelity Fidelity) ToLSPLocationForFeature(
        Script script,
        TextRange range,
        Feature feature)
    {
        (Range lspRange, Fidelity fidelity) = ToLSPRangeForFeature(script, range, feature);
        return (
            new Location
            {
                Uri = FileNameToDocumentURI(script.OriginalFileName()),
                Range = lspRange,
            },
            fidelity);
    }

    /// <summary>Converts an LSP range to feature-filtered UTF-8 spans in one script.</summary>
    internal MappedSpan<T>[] FromLSPRange<T>(T script, Range textRange, Feature feature)
        where T : class, Script
    {
        return LSPRangeToVirtualForScripts([script], static value => value, textRange, feature);
    }

    /// <summary>Converts an LSP range to UTF-8 spans across a source file and its supplemental projections.</summary>
    internal MappedSpan<SourceFile>[] FromLSPRangeForSourceFile(SourceFile file, Range textRange, Feature feature)
    {
        SourceFile[] files = SourceFileProjections(file);
        return LSPRangeToVirtualForScripts(files, static value => new SourceFileScript(value), textRange, feature);
    }

    /// <summary>
    /// Projects every feature-enabled intersection with an LSP range across a source file and its
    /// supplemental projections.
    /// </summary>
    internal MappedSpan<SourceFile>[] FromLSPRangeIntersectingForSourceFile(
        SourceFile file,
        Range textRange,
        Feature feature)
    {
        SourceFile[] files = SourceFileProjections(file);
        var result = new List<MappedSpan<SourceFile>>(files.Length);
        foreach (SourceFile script in files)
        {
            var scriptView = new SourceFileScript(script);
            SpanMapType? spans = script.SpanMap();
            if (spans is null)
            {
                result.Add(new MappedSpan<SourceFile>(
                    script,
                    new TextRange(
                        LineAndCharacterToPosition(scriptView, textRange.Start).Value,
                        LineAndCharacterToPosition(scriptView, textRange.End).Value),
                    Fidelity.Exact));
                continue;
            }

            var original = new OriginalTextScript(script.OriginalFileName(), script.OriginalText());
            var originalRange = new TextRange(
                LineAndCharacterToPosition(original, textRange.Start).Value,
                LineAndCharacterToPosition(original, textRange.End).Value);
            foreach (SpanMap.MappedSpan mapped in spans.OriginalToVirtualIntersectingSpans(originalRange, feature))
            {
                result.Add(new MappedSpan<SourceFile>(script, mapped.Span, mapped.Fidelity));
            }
        }

        return result.ToArray();
    }

    /// <summary>Converts an LSP position to feature-filtered UTF-8 positions in one script.</summary>
    internal MappedPosition<T>[] FromLSPPosition<T>(T script, Position position, Feature feature)
        where T : class, Script
    {
        return LSPPositionToVirtualForScripts([script], static value => value, position, feature);
    }

    /// <summary>Converts an LSP position across a source file and its supplemental projections.</summary>
    internal MappedPosition<SourceFile>[] FromLSPPositionForSourceFile(
        SourceFile file,
        Position position,
        Feature feature)
    {
        SourceFile[] files = SourceFileProjections(file);
        return LSPPositionToVirtualForScripts(files, static value => new SourceFileScript(value), position, feature);
    }

    /// <summary>Converts an LSP range directly to UTF-8 offsets in the original text of a script.</summary>
    internal TextRange FromLSPRangeToOriginal(Script script, Range textRange)
    {
        var original = new OriginalTextScript(script.OriginalFileName(), script.OriginalText());
        return new TextRange(
            LineAndCharacterToPosition(original, textRange.Start).Value,
            LineAndCharacterToPosition(original, textRange.End).Value);
    }

    /// <summary>Converts an LSP range directly to UTF-8 offsets in the original text of a source file.</summary>
    internal TextRange FromLSPRangeToOriginal(SourceFile script, Range textRange)
    {
        return FromLSPRangeToOriginal(new SourceFileScript(script), textRange);
    }

    /// <summary>
    /// Converts source text changes to protocol edits in order. Returns null when any mapped range
    /// is not exact, matching the formatting conversion guard in upstream format.go.
    /// </summary>
    internal TextEdit[]? ToLSProtoTextEdits(Script script, IReadOnlyList<TextChange>? changes)
    {
        var result = new List<TextEdit>(changes?.Count ?? 0);
        if (changes is not null)
        {
            foreach (TextChange change in changes)
            {
                (Range lspRange, Fidelity fidelity) = ToLSPRange(script, new TextRange(change.Pos, change.End));
                if (fidelity != Fidelity.Exact)
                {
                    return null;
                }

                result.Add(new TextEdit(lspRange, change.NewText));
            }
        }

        return result.ToArray();
    }

    /// <summary>Converts source text changes to protocol edits in order.</summary>
    internal TextEdit[]? ToLSProtoTextEdits(SourceFile script, IReadOnlyList<TextChange>? changes)
    {
        return ToLSProtoTextEdits(new SourceFileScript(script), changes);
    }

    /// <summary>
    /// Converts one protocol edit back to an original-text UTF-8 change. A projection count other
    /// than one yields the default (0, 0) range, matching the upstream fourslash helper.
    /// </summary>
    internal TextChange FromLSPTextEdit(Script script, TextEdit textEdit)
    {
        MappedSpan<Script>[] ranges = FromLSPRange(script, textEdit.Range, Feature.All);
        return new TextChange(ranges.Length == 1 ? ranges[0].Span : default, textEdit.NewText);
    }

    /// <summary>Converts one protocol edit back to an original-text UTF-8 change.</summary>
    internal TextChange FromLSPTextEdit(SourceFile script, TextEdit textEdit)
    {
        Script scriptView = new SourceFileScript(script);
        MappedSpan<Script>[] ranges = FromLSPRange(scriptView, textEdit.Range, Feature.All);
        return new TextChange(ranges.Length == 1 ? ranges[0].Span : default, textEdit.NewText);
    }

    private MappedSpan<T>[] LSPRangeToVirtualForScripts<T>(
        IReadOnlyList<T> scripts,
        Func<T, Script> toScript,
        Range textRange,
        Feature feature)
    {
        var result = new List<MappedSpan<T>>(scripts.Count);
        foreach (T script in scripts)
        {
            foreach (SpanMap.MappedSpan mapped in LSPRangeToVirtual(toScript(script), textRange, feature))
            {
                result.Add(new MappedSpan<T>(script, mapped.Span, mapped.Fidelity));
            }
        }

        return result.ToArray();
    }

    private SpanMap.MappedSpan[] LSPRangeToVirtual(Script script, Range textRange, Feature feature)
    {
        SpanMapType? spans = script.SpanMap();
        if (spans is null)
        {
            return
            [
                new SpanMap.MappedSpan
                {
                    Span = new TextRange(
                        LineAndCharacterToPosition(script, textRange.Start).Value,
                        LineAndCharacterToPosition(script, textRange.End).Value),
                    Fidelity = Fidelity.Exact,
                },
            ];
        }

        var original = new OriginalTextScript(script.OriginalFileName(), script.OriginalText());
        var originalRange = new TextRange(
            LineAndCharacterToPosition(original, textRange.Start).Value,
            LineAndCharacterToPosition(original, textRange.End).Value);
        return spans.OriginalToVirtualSpans(originalRange, feature);
    }

    private MappedPosition<T>[] LSPPositionToVirtualForScripts<T>(
        IReadOnlyList<T> scripts,
        Func<T, Script> toScript,
        Position position,
        Feature feature)
    {
        var result = new List<MappedPosition<T>>(scripts.Count);
        foreach (T script in scripts)
        {
            foreach (SpanMap.MappedPosition mapped in LSPPositionToVirtual(toScript(script), position, feature))
            {
                result.Add(new MappedPosition<T>(script, mapped.Position, mapped.Fidelity));
            }
        }

        return result.ToArray();
    }

    private SpanMap.MappedPosition[] LSPPositionToVirtual(Script script, Position position, Feature feature)
    {
        SpanMapType? spans = script.SpanMap();
        if (spans is null)
        {
            return
            [
                new SpanMap.MappedPosition
                {
                    Position = LineAndCharacterToPosition(script, position),
                    Fidelity = Fidelity.Exact,
                },
            ];
        }

        var original = new OriginalTextScript(script.OriginalFileName(), script.OriginalText());
        TextPos originalOffset = LineAndCharacterToPosition(original, position);
        return spans.OriginalToVirtualPositions(originalOffset, feature);
    }

    private static SourceFile[] SourceFileProjections(SourceFile file)
    {
        SourceFile[]? supplemental = file.SupplementalSourceFiles();
        if (supplemental is null || supplemental.Length == 0)
        {
            return [file];
        }

        var files = new SourceFile[1 + supplemental.Length];
        files[0] = file;
        supplemental.CopyTo(files, 1);
        return files;
    }

    private static (Script Script, TextRange TextRange, Fidelity Fidelity) VirtualRangeToOriginal(
        Script script,
        TextRange textRange,
        Feature? feature)
    {
        SpanMapType? spanMap = script.SpanMap();
        if (spanMap is null)
        {
            return (script, textRange, Fidelity.Exact);
        }

        (TextRange mapped, Fidelity fidelity) = feature is null
            ? spanMap.VirtualToOriginalSpan(textRange)
            : spanMap.VirtualToOriginalSpanForFeature(textRange, feature.Value);
        return (new OriginalTextScript(script.OriginalFileName(), script.OriginalText()), mapped, fidelity);
    }

    private static (Script Script, TextPos Position, Fidelity Fidelity) VirtualPositionToOriginal(
        Script script,
        TextPos position,
        Feature? feature)
    {
        SpanMapType? spanMap = script.SpanMap();
        if (spanMap is null)
        {
            return (script, position, Fidelity.Exact);
        }

        (TextPos mapped, Fidelity fidelity) = feature is null
            ? spanMap.VirtualToOriginalPosition(position)
            : spanMap.VirtualToOriginalPositionForFeature(position, feature.Value);
        return (new OriginalTextScript(script.OriginalFileName(), script.OriginalText()), mapped, fidelity);
    }

    private TextPos LineAndCharacterToPosition(Script script, Position lineAndCharacter)
    {
        LSPLineMap lineMap = _getLineMap(script.FileName);
        byte[] text = Encoding.UTF8.GetBytes(script.Text);
        int textLength = text.Length;
        int line = unchecked((int)lineAndCharacter.Line);
        int character = unchecked((int)lineAndCharacter.Character);

        if (line >= lineMap.LineStarts.Length)
        {
            return (TextPos)textLength;
        }

        int start = Math.Min(lineMap.LineStarts[line].Value, textLength);
        int lineEnd = line + 1 < lineMap.LineStarts.Length
            ? lineMap.LineStarts[line + 1].Value
            : textLength;
        lineEnd = Math.Min(lineEnd, textLength);

        if (lineMap.AsciiOnly || _positionEncoding == PositionEncodingKind.UTF8)
        {
            return (TextPos)Math.Max(start, Math.Min(unchecked(start + character), lineEnd));
        }

        int utf16Character = 0;
        int pos = start;
        while (pos < lineEnd)
        {
            OperationStatus status = Rune.DecodeFromUtf8(text.AsSpan(pos, lineEnd - pos), out Rune rune, out int size);
            if (status != OperationStatus.Done)
            {
                rune = Rune.ReplacementChar;
                size = 1;
            }

            int utf16Length = rune.Value >= 0x10000 ? 2 : 1;
            if (unchecked(utf16Character + utf16Length) > character)
            {
                break;
            }

            utf16Character = unchecked(utf16Character + utf16Length);
            pos += size;
        }

        return (TextPos)pos;
    }

    private Position PositionToLineAndCharacter(Script script, TextPos position)
    {
        LSPLineMap lineMap = _getLineMap(script.FileName);
        int textLength = Encoding.UTF8.GetByteCount(script.Text);
        int clampedPosition = Math.Max(0, Math.Min(position.Value, textLength));

        int low = 0;
        int high = lineMap.LineStarts.Length;
        while (low < high)
        {
            int middle = low + ((high - low) >> 1);
            if (lineMap.LineStarts[middle].Value < clampedPosition)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        bool isLineStart = low < lineMap.LineStarts.Length && lineMap.LineStarts[low].Value == clampedPosition;
        int line = isLineStart ? low : low - 1;
        line = Math.Max(0, Math.Min(line, lineMap.LineStarts.Length - 1));
        int start = lineMap.LineStarts[line].Value;

        int character;
        if (lineMap.AsciiOnly || _positionEncoding == PositionEncodingKind.UTF8)
        {
            character = clampedPosition - start;
        }
        else
        {
            character = lineMap.PositionMap.UTF8ToUTF16(clampedPosition)
                - lineMap.PositionMap.UTF8ToUTF16(start);
        }

        return new Position((uint)line, (uint)character);
    }

    private sealed class SourceFileScript : Script
    {
        private readonly SourceFile _file;

        internal SourceFileScript(SourceFile file)
        {
            _file = file;
        }

        public RootedFilePath FileName => _file.FileName;

        public RootedFilePath OriginalFileName() => _file.OriginalFileName();

        public string Text => _file.Text;

        public SpanMapType? SpanMap() => _file.SpanMap();

        public string OriginalText() => _file.OriginalText();
    }

    private sealed class OriginalTextScript : Script
    {
        private readonly RootedFilePath _fileName;
        private readonly string _text;

        internal OriginalTextScript(RootedFilePath fileName, string text)
        {
            _fileName = fileName;
            _text = text;
        }

        public RootedFilePath FileName => _fileName;

        public RootedFilePath OriginalFileName() => _fileName;

        public string Text => _text;

        public SpanMapType? SpanMap() => null;

        public string OriginalText() => _text;
    }
}
