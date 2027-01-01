// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the Apache License, Version 2.0.
// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/spanmap/spanmap.go.
// Modifications: C# port for TypeScriptCS; Apache-2.0.

using System.Buffers;
using System.Globalization;
using System.Text.Json;
using TypeScriptCS.Core;

namespace TypeScriptCS.SpanMap;

/// <summary>Identifies a span map validation failure.</summary>
internal enum MappingErrorKind : int
{
    /// <summary>Segments overlap, run backwards, or extend past the virtual text.</summary>
    Overlap = 0,

    /// <summary>An original span lies outside the original text.</summary>
    OutOfBounds = 1,

    /// <summary>A verbatim segment's virtual and original text differ.</summary>
    VerbatimMismatch = 2,

    /// <summary>A segment uses an unsupported mapping kind.</summary>
    Kind = 3,

    /// <summary>A feature annotation contains unsupported flags.</summary>
    Feature = 4,
}

/// <summary>Describes a single span map validation failure and its relevant offsets.</summary>
internal sealed class MappingError
{
    /// <summary>Initializes a validation error.</summary>
    internal MappingError(MappingErrorKind kind, TextPos virtualPos = default, TextPos originalPos = default)
    {
        Kind = kind;
        VirtualPos = virtualPos;
        OriginalPos = originalPos;
    }

    /// <summary>Gets the validation failure category.</summary>
    internal MappingErrorKind Kind { get; }

    /// <summary>Gets the virtual-text offset where the failure was detected.</summary>
    internal TextPos VirtualPos { get; }

    /// <summary>Gets the original-text offset related to the failure.</summary>
    internal TextPos OriginalPos { get; }

    /// <summary>Describes the invalid mapping and the coordinate where it was detected.</summary>
    public override string ToString()
    {
        return Kind switch
        {
            MappingErrorKind.Overlap => string.Create(
                CultureInfo.InvariantCulture,
                $"content mapper position mappings overlap or are out of order near virtual offset {VirtualPos.Value}"),
            MappingErrorKind.OutOfBounds => string.Create(
                CultureInfo.InvariantCulture,
                $"content mapper position mapping points outside the original content at original offset {OriginalPos.Value}"),
            MappingErrorKind.VerbatimMismatch => string.Create(
                CultureInfo.InvariantCulture,
                $"content mapper verbatim mapping does not match the original content at virtual offset {VirtualPos.Value}, original offset {OriginalPos.Value}"),
            MappingErrorKind.Kind => string.Create(
                CultureInfo.InvariantCulture,
                $"content mapper position mapping has an invalid kind at virtual offset {VirtualPos.Value}"),
            MappingErrorKind.Feature => string.Create(
                CultureInfo.InvariantCulture,
                $"content mapper position mappings have invalid features near original offset {OriginalPos.Value}"),
            _ => "content mapper produced an invalid position mapping",
        };
    }
}

/// <summary>Provides fidelity classification helpers.</summary>
internal static class FidelityExtensions
{
    /// <summary>Reports whether the mapping fell within a single verbatim span.</summary>
    internal static bool IsExact(this Fidelity fidelity)
    {
        return fidelity == Fidelity.Exact;
    }

    /// <summary>Reports whether the mapping fell within one verbatim or atom segment.</summary>
    internal static bool IsSingleSegment(this Fidelity fidelity)
    {
        return fidelity == Fidelity.Exact || fidelity == Fidelity.Atom;
    }

    /// <summary>Reports whether the mapped result has no original counterpart.</summary>
    internal static bool IsNone(this Fidelity fidelity)
    {
        return fidelity == Fidelity.None;
    }
}

/// <summary>
/// A sparse, ordered set of segments over a content mapper's virtual text. Uncovered positions
/// are synthesized. An empty map describes fully synthesized virtual text.
/// </summary>
internal sealed class SpanMap
{
    private const Feature FeatureMask = Feature.All;

    private readonly Segment[]? _segments;
    private readonly Lazy<OriginalIndex> _originalIndex;

    private SpanMap(Segment[]? segments)
    {
        _segments = segments;
        _originalIndex = new Lazy<OriginalIndex>(
            () => BuildOriginalIndex(segments),
            LazyThreadSafetyMode.ExecutionAndPublication);
    }

    /// <summary>Builds a span map from segments, sorted by virtual start.</summary>
    internal static SpanMap New(IEnumerable<Segment>? segments)
    {
        Segment[]? sorted = segments?.ToArray();
        if (sorted is { Length: > 1 })
        {
            Array.Sort(
                sorted,
                static (left, right) => unchecked((int)(left.VirtualStart - right.VirtualStart)));
        }

        return new SpanMap(sorted);
    }

    /// <summary>Decodes span map tuples, defaulting omitted features to <see cref="Feature.All"/>.</summary>
    internal static SpanMap FromTuples(IReadOnlyList<SegmentTuple?>? tuples)
    {
        var count = tuples?.Count ?? 0;
        var segments = new Segment[count];
        for (var index = 0; index < count; index++)
        {
            var tuple = tuples![index];
            var length = tuple?.Count ?? 0;
            if (length != 5 && length != 6)
            {
                throw new FormatException(string.Create(
                    CultureInfo.InvariantCulture,
                    $"span map segment {index}: expected 5 or 6 values, got {length}"));
            }

            var virtualStart = tuple![0];
            var originalStart = tuple[2];
            segments[index] = new Segment
            {
                VirtualStart = (TextPos)virtualStart,
                VirtualEnd = (TextPos)unchecked(virtualStart + tuple[1]),
                OriginalStart = (TextPos)originalStart,
                OriginalEnd = (TextPos)unchecked(originalStart + tuple[3]),
                Kind = (Kind)tuple[4],
                Features = length == 6 ? (Feature)tuple[5] : Feature.All,
            };
        }

        return New(segments);
    }

    /// <summary>Decodes the JSON tuple representation produced by an out-of-process content mapper.</summary>
    internal static SpanMap Unmarshal(ReadOnlySpan<byte> data)
    {
        var reader = new Utf8JsonReader(data);
        if (!reader.Read())
        {
            throw new JsonException("Unexpected end of span map JSON.");
        }

        if (reader.TokenType == JsonTokenType.Null)
        {
            EnsureNoTrailingJSON(ref reader);
            return FromTuples(null);
        }

        if (reader.TokenType != JsonTokenType.StartArray)
        {
            throw new JsonException("Expected a JSON array of span map tuples.");
        }

        var tuples = new List<SegmentTuple?>();
        var outerComplete = false;
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndArray)
            {
                outerComplete = true;
                break;
            }

            if (reader.TokenType == JsonTokenType.Null)
            {
                tuples.Add(null);
                continue;
            }

            if (reader.TokenType != JsonTokenType.StartArray)
            {
                throw new JsonException("Expected a span map tuple JSON array.");
            }

            var values = new List<int>();
            var innerComplete = false;
            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndArray)
                {
                    innerComplete = true;
                    break;
                }

                if (reader.TokenType == JsonTokenType.Null)
                {
                    // Go JSON decoding leaves an int32 at zero when its token is null.
                    values.Add(0);
                    continue;
                }

                if (reader.TokenType != JsonTokenType.Number || !reader.TryGetInt32(out var value))
                {
                    throw new JsonException("Span map tuple values must be signed 32-bit integers.");
                }

                values.Add(value);
            }

            if (!innerComplete)
            {
                throw new JsonException("Unexpected end of span map tuple JSON.");
            }

            tuples.Add(new SegmentTuple(values));
        }

        if (!outerComplete)
        {
            throw new JsonException("Unexpected end of span map JSON.");
        }

        EnsureNoTrailingJSON(ref reader);
        return FromTuples(tuples);
    }

    private static void EnsureNoTrailingJSON(ref Utf8JsonReader reader)
    {
        if (reader.Read())
        {
            throw new JsonException("Unexpected trailing JSON content after span map tuples.");
        }
    }

    /// <summary>Encodes this map into the JSON tuple form.</summary>
    internal byte[] Marshal()
    {
        var tuples = Tuples();
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartArray();
            foreach (var tuple in tuples)
            {
                writer.WriteStartArray();
                foreach (var value in tuple)
                {
                    writer.WriteNumberValue(value);
                }

                writer.WriteEndArray();
            }

            writer.WriteEndArray();
        }

        return buffer.WrittenSpan.ToArray();
    }

    /// <summary>Encodes segments as wire tuples, omitting features only for <see cref="Feature.All"/>.</summary>
    internal SegmentTuple[] Tuples()
    {
        var segments = _segments ?? [];
        var tuples = new SegmentTuple[segments.Length];
        for (var index = 0; index < segments.Length; index++)
        {
            var segment = segments[index];
            var tuple = new SegmentTuple
            {
                segment.VirtualStart.Value,
                (int)(segment.VirtualEnd - segment.VirtualStart),
                segment.OriginalStart.Value,
                (int)(segment.OriginalEnd - segment.OriginalStart),
                (int)segment.Kind,
            };
            if (segment.Features != Feature.All)
            {
                tuple.Add((int)segment.Features);
            }

            tuples[index] = tuple;
        }

        return tuples;
    }

    internal static MappingError? ValidateCore(
        SpanMap? map,
        ReadOnlySpan<byte> virtualText,
        ReadOnlySpan<byte> originalText)
    {
        if (map is null)
        {
            return null;
        }

        var virtualLength = new TextPos(virtualText.Length);
        var originalLength = new TextPos(originalText.Length);
        var previousVirtualEnd = default(TextPos);
        var segments = map._segments;
        if (segments is null)
        {
            return null;
        }

        foreach (var segment in segments)
        {
            if (segment.VirtualStart < previousVirtualEnd
                || segment.VirtualEnd < segment.VirtualStart
                || segment.VirtualEnd > virtualLength)
            {
                return new MappingError(MappingErrorKind.Overlap, segment.VirtualStart);
            }

            previousVirtualEnd = segment.VirtualEnd;
            if (segment.OriginalStart.Value < 0
                || segment.OriginalEnd < segment.OriginalStart
                || segment.OriginalEnd > originalLength)
            {
                return new MappingError(
                    MappingErrorKind.OutOfBounds,
                    segment.VirtualStart,
                    segment.OriginalEnd);
            }

            if (segment.Kind is not (Kind.Verbatim or Kind.Atom or Kind.Alias))
            {
                return new MappingError(
                    MappingErrorKind.Kind,
                    segment.VirtualStart,
                    segment.OriginalStart);
            }

            if (segment.Kind == Kind.Verbatim)
            {
                var virtualSlice = virtualText[segment.VirtualStart.Value..segment.VirtualEnd.Value];
                var originalSlice = originalText[segment.OriginalStart.Value..segment.OriginalEnd.Value];
                if (segment.VirtualEnd - segment.VirtualStart != segment.OriginalEnd - segment.OriginalStart
                    || !virtualSlice.SequenceEqual(originalSlice))
                {
                    return new MappingError(
                        MappingErrorKind.VerbatimMismatch,
                        segment.VirtualStart,
                        segment.OriginalStart);
                }
            }

            if (((int)segment.Features & ~(int)FeatureMask) != 0)
            {
                return new MappingError(
                    MappingErrorKind.Feature,
                    segment.VirtualStart,
                    segment.OriginalStart);
            }
        }

        return null;
    }

    internal static Segment[]? SegmentsCore(SpanMap? map)
    {
        if (map is null || map._segments is null)
        {
            return null;
        }

        return (Segment[])map._segments.Clone();
    }

    internal static (TextRange Span, Fidelity Fidelity) VirtualToOriginalSpanCore(SpanMap? map, TextRange range)
    {
        if (map is null)
        {
            return (range, Fidelity.Exact);
        }

        var virtualStart = (TextPos)range.Pos;
        var virtualEnd = Max((TextPos)range.End, virtualStart);
        if (virtualStart == virtualEnd)
        {
            var (position, fidelity) = VirtualToOriginalPositionCore(map, virtualStart);
            return (TextRange.NewTextRange(position.Value, position.Value), fidelity);
        }

        var (startIndex, startInside) = map.SegmentIndexAt(virtualStart);
        var endProbe = virtualEnd - (TextPos)1;
        var (endIndex, endInside) = map.SegmentIndexAt(endProbe);

        if (startIndex == endIndex && startInside == endInside)
        {
            if (startInside)
            {
                var segment = map._segments![startIndex];
                if (segment.Kind == Kind.Verbatim)
                {
                    var originalStart = Clamp(
                        segment.OriginalStart + (virtualStart - segment.VirtualStart),
                        segment.OriginalStart,
                        segment.OriginalEnd);
                    var originalEnd = Clamp(
                        segment.OriginalStart + (virtualEnd - segment.VirtualStart),
                        originalStart,
                        segment.OriginalEnd);
                    return (TextRange.NewTextRange(originalStart.Value, originalEnd.Value), Fidelity.Exact);
                }

                return (
                    TextRange.NewTextRange(segment.OriginalStart.Value, segment.OriginalEnd.Value),
                    Fidelity.Atom);
            }

            var insertion = map.InsertionPoint(startIndex);
            return (TextRange.NewTextRange(insertion.Value, insertion.Value), Fidelity.None);
        }

        var mappedStart = map.MapLow(virtualStart, startIndex, startInside);
        var mappedEnd = Max(map.MapHigh(virtualEnd, endIndex, endInside), mappedStart);
        return (TextRange.NewTextRange(mappedStart.Value, mappedEnd.Value), Fidelity.Approximate);
    }

    internal static (TextRange Span, Fidelity Fidelity) VirtualToOriginalSpanForFeatureCore(
        SpanMap? map,
        TextRange range,
        Feature feature)
    {
        var (mapped, fidelity) = VirtualToOriginalSpanCore(map, range);
        if (map is null || map.VirtualSpanSupportsFeature(range, feature))
        {
            return (mapped, fidelity);
        }

        return (mapped, Fidelity.None);
    }

    private bool VirtualSpanSupportsFeature(TextRange range, Feature feature)
    {
        var segments = _segments ?? [];
        var start = (TextPos)range.Pos;
        var end = Max((TextPos)range.End, start);
        if (start == end)
        {
            var (zeroIndex, zeroInside) = SegmentIndexAt(start);
            return zeroInside && SupportsFeature(segments[zeroIndex], feature);
        }

        var (index, inside) = SegmentIndexAt(start);
        if (!inside)
        {
            return false;
        }

        var coveredThrough = start;
        while (index < segments.Length && coveredThrough < end)
        {
            var segment = segments[index];
            if (segment.VirtualStart > coveredThrough
                || segment.VirtualEnd <= coveredThrough
                || !SupportsFeature(segment, feature))
            {
                return false;
            }

            coveredThrough = segment.VirtualEnd;
            index++;
        }

        return coveredThrough >= end;
    }

    internal static (TextPos Position, Fidelity Fidelity) VirtualToOriginalPositionCore(SpanMap? map, TextPos position)
    {
        if (map is null)
        {
            return (position, Fidelity.Exact);
        }

        var (index, inside) = map.SegmentIndexAt(position);
        if (!inside)
        {
            return (map.InsertionPoint(index), Fidelity.None);
        }

        var segment = map._segments![index];
        if (segment.Kind == Kind.Verbatim)
        {
            return (
                Clamp(
                    segment.OriginalStart + (position - segment.VirtualStart),
                    segment.OriginalStart,
                    segment.OriginalEnd),
                Fidelity.Exact);
        }

        return (segment.OriginalStart, Fidelity.Atom);
    }

    internal static (TextPos Position, bool Exact) VirtualToOriginalPositionExactCore(SpanMap? map, TextPos position)
    {
        var (mapped, fidelity) = VirtualToOriginalPositionCore(map, position);
        if (fidelity != Fidelity.Exact || map is null)
        {
            return (mapped, fidelity == Fidelity.Exact);
        }

        var (index, inside) = map.SegmentIndexAt(position);
        if (!inside || map._segments![index].Kind != Kind.Verbatim)
        {
            return (mapped, false);
        }

        if (index > 0)
        {
            var previous = map._segments[index - 1];
            if (previous.VirtualEnd == position
                && (previous.Kind != Kind.Verbatim
                    || previous.OriginalEnd != map._segments[index].OriginalStart))
            {
                return (mapped, false);
            }
        }

        return (mapped, true);
    }

    internal static (TextPos Position, Fidelity Fidelity) VirtualToOriginalPositionForFeatureCore(
        SpanMap? map,
        TextPos position,
        Feature feature)
    {
        var (mapped, fidelity) = VirtualToOriginalPositionCore(map, position);
        if (map is null)
        {
            return (mapped, fidelity);
        }

        var (index, inside) = map.SegmentIndexAt(position);
        if (!inside || !SupportsFeature(map._segments![index], feature))
        {
            return (mapped, Fidelity.None);
        }

        return (mapped, fidelity);
    }

    internal static (Segment Segment, bool Found) AliasForVirtualSpanCore(SpanMap? map, TextRange range)
    {
        if (map is null)
        {
            return (default, false);
        }

        var (index, inside) = map.SegmentIndexAt((TextPos)range.Pos);
        if (!inside)
        {
            return (default, false);
        }

        var segment = map._segments![index];
        return (
            segment,
            segment.Kind == Kind.Alias
                && range.Pos == segment.VirtualStart.Value
                && range.End == segment.VirtualEnd.Value);
    }

    private (int Index, bool Inside) SegmentIndexAt(TextPos position)
    {
        var segments = _segments ?? [];
        var low = 0;
        var high = segments.Length;
        while (low < high)
        {
            var middle = low + ((high - low) / 2);
            var comparison = unchecked((int)(segments[middle].VirtualStart - position));
            if (comparison < 0)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        var index = low;
        var found = index < segments.Length && segments[index].VirtualStart == position;
        if (found)
        {
            return (index, true);
        }

        var previous = index - 1;
        if (previous >= 0
            && (position < segments[previous].VirtualEnd
                || previous == segments.Length - 1 && position == segments[previous].VirtualEnd))
        {
            return (previous, true);
        }

        return (previous, false);
    }

    private TextPos InsertionPoint(int previous)
    {
        return previous < 0 ? default : _segments![previous].OriginalEnd;
    }

    private TextPos MapLow(TextPos position, int index, bool inside)
    {
        if (!inside)
        {
            return InsertionPoint(index);
        }

        var segment = _segments![index];
        if (segment.Kind == Kind.Verbatim)
        {
            return Clamp(
                segment.OriginalStart + (position - segment.VirtualStart),
                segment.OriginalStart,
                segment.OriginalEnd);
        }

        return segment.OriginalStart;
    }

    private TextPos MapHigh(TextPos position, int index, bool inside)
    {
        if (!inside)
        {
            return InsertionPoint(index);
        }

        var segment = _segments![index];
        if (segment.Kind == Kind.Verbatim)
        {
            return Clamp(
                segment.OriginalStart + (position - segment.VirtualStart),
                segment.OriginalStart,
                segment.OriginalEnd);
        }

        return segment.OriginalEnd;
    }

    internal static MappedPosition[] OriginalToVirtualPositionsCore(
        SpanMap? map,
        TextPos position,
        Feature feature)
    {
        if (map is null)
        {
            return [new MappedPosition { Position = position, Fidelity = Fidelity.Exact }];
        }

        var groups = map._originalIndex.Value.SegmentGroupsAtOriginalPosition(position);
        if (groups.Length == 0)
        {
            return [];
        }

        var results = new List<MappedPosition>();
        foreach (var group in groups)
        {
            foreach (var segment in group.Segments)
            {
                if (!SupportsFeature(segment, feature))
                {
                    continue;
                }

                MappedPosition mapped;
                if (segment.Kind == Kind.Verbatim)
                {
                    mapped = new MappedPosition
                    {
                        Position = Clamp(
                            segment.VirtualStart + (position - segment.OriginalStart),
                            segment.VirtualStart,
                            segment.VirtualEnd),
                        Fidelity = Fidelity.Exact,
                    };
                }
                else
                {
                    mapped = new MappedPosition
                    {
                        Position = group.AtEnd ? segment.VirtualEnd : segment.VirtualStart,
                        Fidelity = Fidelity.Atom,
                    };
                }

                if (!results.Contains(mapped))
                {
                    results.Add(mapped);
                }
            }
        }

        results.Sort(static (left, right) => unchecked((int)(left.Position - right.Position)));
        return results.ToArray();
    }

    internal static MappedSpan[] OriginalToVirtualSpansCore(SpanMap? map, TextRange range, Feature feature)
    {
        if (map is null)
        {
            return [new MappedSpan { Span = range, Fidelity = Fidelity.Exact }];
        }

        var start = (TextPos)range.Pos;
        var end = Max((TextPos)range.End, start);
        if (start == end)
        {
            var positions = OriginalToVirtualPositionsCore(map, start, feature);
            var pointResults = new MappedSpan[positions.Length];
            for (var index = 0; index < positions.Length; index++)
            {
                var position = positions[index];
                pointResults[index] = new MappedSpan
                {
                    Span = TextRange.NewTextRange(position.Position.Value, position.Position.Value),
                    Fidelity = position.Fidelity,
                };
            }

            return pointResults;
        }

        var lastCharacter = end - (TextPos)1;
        var originalIndex = map._originalIndex.Value;
        var (startSegments, startInside) = originalIndex.SegmentsAtOriginalPosition(start);
        var (endSegments, endInside) = originalIndex.SegmentsAtOriginalPosition(lastCharacter);
        if (!startInside || !endInside)
        {
            return [];
        }

        var containing = new List<Segment>();
        foreach (var segment in startSegments)
        {
            if (end <= segment.OriginalEnd)
            {
                containing.Add(segment);
            }
        }

        if (containing.Count > 0)
        {
            var containedResults = OriginalToVirtualSpansInSegments(containing, start, end, feature);
            if (containedResults.Length > 0)
            {
                Array.Sort(
                    containedResults,
                    static (left, right) => unchecked(left.Span.Pos - right.Span.Pos));
                return containedResults;
            }
        }

        var starts = OriginalStartProjections(startSegments, start, feature);
        var ends = OriginalEndProjections(endSegments, end, feature);
        if (starts.Length == 0 || ends.Length == 0)
        {
            return [];
        }

        Array.Sort(starts);
        Array.Sort(ends);
        var results = new List<MappedSpan>(Math.Min(starts.Length, ends.Length));
        for (var index = 0; index < starts.Length; index++)
        {
            var virtualStart = starts[index];
            var endIndex = Array.BinarySearch(ends, virtualStart);
            if (endIndex < 0)
            {
                endIndex = ~endIndex;
            }

            if (endIndex == ends.Length
                || index + 1 < starts.Length && starts[index + 1] <= ends[endIndex])
            {
                continue;
            }

            results.Add(new MappedSpan
            {
                Span = TextRange.NewTextRange(virtualStart.Value, ends[endIndex].Value),
                Fidelity = Fidelity.Approximate,
            });
        }

        return results.ToArray();
    }

    internal static MappedSpan[] OriginalToVirtualIntersectingSpansCore(
        SpanMap? map,
        TextRange range,
        Feature feature)
    {
        if (map is null)
        {
            return [new MappedSpan { Span = range, Fidelity = Fidelity.Exact }];
        }

        if (range.Pos == range.End)
        {
            return OriginalToVirtualSpansCore(map, range, feature);
        }

        var results = new List<MappedSpan>();
        foreach (var segment in map._segments ?? [])
        {
            if (!SupportsFeature(segment, feature))
            {
                continue;
            }

            var start = Max((TextPos)range.Pos, segment.OriginalStart);
            var end = Min((TextPos)range.End, segment.OriginalEnd);
            if (start >= end)
            {
                continue;
            }

            if (segment.Kind == Kind.Verbatim)
            {
                results.Add(new MappedSpan
                {
                    Span = TextRange.NewTextRange(
                        (segment.VirtualStart + (start - segment.OriginalStart)).Value,
                        (segment.VirtualStart + (end - segment.OriginalStart)).Value),
                    Fidelity = Fidelity.Exact,
                });
            }
            else
            {
                results.Add(new MappedSpan
                {
                    Span = TextRange.NewTextRange(segment.VirtualStart.Value, segment.VirtualEnd.Value),
                    Fidelity = Fidelity.Atom,
                });
            }
        }

        return results.ToArray();
    }

    private static TextPos[] OriginalStartProjections(
        Segment[] segments,
        TextPos start,
        Feature feature)
    {
        var results = new List<TextPos>(segments.Length);
        foreach (var segment in segments)
        {
            if (!SupportsFeature(segment, feature))
            {
                continue;
            }

            results.Add(segment.Kind == Kind.Verbatim
                ? Clamp(
                    segment.VirtualStart + (start - segment.OriginalStart),
                    segment.VirtualStart,
                    segment.VirtualEnd)
                : segment.VirtualStart);
        }

        return results.ToArray();
    }

    private static TextPos[] OriginalEndProjections(
        Segment[] segments,
        TextPos end,
        Feature feature)
    {
        var results = new List<TextPos>(segments.Length);
        foreach (var segment in segments)
        {
            if (!SupportsFeature(segment, feature))
            {
                continue;
            }

            results.Add(segment.Kind == Kind.Verbatim
                ? Clamp(
                    segment.VirtualStart + (end - segment.OriginalStart),
                    segment.VirtualStart,
                    segment.VirtualEnd)
                : segment.VirtualEnd);
        }

        return results.ToArray();
    }

    private static MappedSpan[] OriginalToVirtualSpansInSegments(
        IReadOnlyList<Segment> segments,
        TextPos start,
        TextPos end,
        Feature feature)
    {
        var results = new List<MappedSpan>(segments.Count);
        foreach (var segment in segments)
        {
            if (!SupportsFeature(segment, feature))
            {
                continue;
            }

            if (segment.Kind == Kind.Verbatim)
            {
                var virtualStart = Clamp(
                    segment.VirtualStart + (start - segment.OriginalStart),
                    segment.VirtualStart,
                    segment.VirtualEnd);
                var virtualEnd = Clamp(
                    segment.VirtualStart + (end - segment.OriginalStart),
                    virtualStart,
                    segment.VirtualEnd);
                results.Add(new MappedSpan
                {
                    Span = TextRange.NewTextRange(virtualStart.Value, virtualEnd.Value),
                    Fidelity = Fidelity.Exact,
                });
            }
            else
            {
                results.Add(new MappedSpan
                {
                    Span = TextRange.NewTextRange(segment.VirtualStart.Value, segment.VirtualEnd.Value),
                    Fidelity = Fidelity.Atom,
                });
            }
        }

        return results.ToArray();
    }

    private static bool SameOriginalRange(Segment left, Segment right)
    {
        return left.OriginalStart == right.OriginalStart && left.OriginalEnd == right.OriginalEnd;
    }

    private static OriginalIndex BuildOriginalIndex(Segment[]? source)
    {
        var segments = source is null ? [] : (Segment[])source.Clone();
        Array.Sort(segments, static (left, right) =>
        {
            var comparison = unchecked((int)(left.OriginalStart - right.OriginalStart));
            if (comparison != 0)
            {
                return comparison;
            }

            comparison = unchecked((int)(left.OriginalEnd - right.OriginalEnd));
            if (comparison != 0)
            {
                return comparison;
            }

            return unchecked((int)(left.VirtualStart - right.VirtualStart));
        });

        var leafCount = 1;
        while (leafCount < segments.Length)
        {
            leafCount *= 2;
        }

        var maxEnds = new TextPos[2 * leafCount];
        for (var index = 0; index < segments.Length; index++)
        {
            maxEnds[leafCount + index] = segments[index].OriginalEnd;
        }

        for (var index = leafCount - 1; index > 0; index--)
        {
            maxEnds[index] = Max(maxEnds[2 * index], maxEnds[(2 * index) + 1]);
        }

        return new OriginalIndex(segments, leafCount, maxEnds);
    }

    private static bool SupportsFeature(Segment segment, Feature feature)
    {
        return (segment.Features & feature) != 0;
    }

    private static TextPos Clamp(TextPos value, TextPos low, TextPos high)
    {
        return Max(low, Min(value, high));
    }

    private static TextPos Max(TextPos left, TextPos right)
    {
        return left > right ? left : right;
    }

    private static TextPos Min(TextPos left, TextPos right)
    {
        return left < right ? left : right;
    }

    private static int Search(int count, Func<int, bool> predicate)
    {
        var low = 0;
        var high = count;
        while (low < high)
        {
            var middle = low + ((high - low) / 2);
            if (!predicate(middle))
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        return low;
    }

    private sealed class OriginalIndex
    {
        internal OriginalIndex(Segment[] segments, int leafCount, TextPos[] maxEnds)
        {
            Segments = segments;
            LeafCount = leafCount;
            MaxEnds = maxEnds;
        }

        private Segment[] Segments { get; }

        private int LeafCount { get; }

        private TextPos[] MaxEnds { get; }

        internal (Segment[] Segments, bool Inside) SegmentsAtOriginalPosition(TextPos position)
        {
            var start = Search(Segments.Length, index => Segments[index].OriginalStart >= position);
            var results = SegmentsEndingAfterPosition(start, position);
            var end = Search(Segments.Length, index => Segments[index].OriginalStart > position);
            if (end > start)
            {
                var combined = new Segment[results.Count + end - start];
                results.CopyTo(combined);
                Array.Copy(Segments, start, combined, results.Count, end - start);
                results = combined.ToList();
            }

            return (results.ToArray(), results.Count > 0);
        }

        private List<Segment> SegmentsEndingAfterPosition(int limit, TextPos position)
        {
            var results = new List<Segment>();
            CollectSegmentsEndingAtOrAfter(
                node: 1,
                start: 0,
                end: LeafCount,
                limit: limit,
                position: position,
                includeEnd: false,
                results: results);
            return results;
        }

        private void CollectSegmentsEndingAtOrAfter(
            int node,
            int start,
            int end,
            int limit,
            TextPos position,
            bool includeEnd,
            List<Segment> results)
        {
            if (start >= limit
                || MaxEnds[node] < position
                || (!includeEnd && MaxEnds[node] == position))
            {
                return;
            }

            if (end - start == 1)
            {
                results.Add(Segments[start]);
                return;
            }

            var middle = start + ((end - start) / 2);
            CollectSegmentsEndingAtOrAfter(
                2 * node,
                start,
                middle,
                limit,
                position,
                includeEnd,
                results);
            CollectSegmentsEndingAtOrAfter(
                (2 * node) + 1,
                middle,
                end,
                limit,
                position,
                includeEnd,
                results);
        }

        internal SegmentGroupAtOriginalPosition[] SegmentGroupsAtOriginalPosition(TextPos position)
        {
            var limit = Search(Segments.Length, index => Segments[index].OriginalStart > position);
            var segments = new List<Segment>();
            CollectSegmentsEndingAtOrAfter(
                node: 1,
                start: 0,
                end: LeafCount,
                limit: limit,
                position: position,
                includeEnd: true,
                results: segments);

            var groups = new List<SegmentGroupAtOriginalPosition>();
            for (var start = 0; start < segments.Count;)
            {
                var end = start + 1;
                while (end < segments.Count && SameOriginalRange(segments[start], segments[end]))
                {
                    end++;
                }

                var segment = segments[start];
                if (position <= segment.OriginalEnd)
                {
                    var groupSegments = new Segment[end - start];
                    segments.CopyTo(start, groupSegments, 0, end - start);
                    groups.Add(new SegmentGroupAtOriginalPosition(
                        groupSegments,
                        position == segment.OriginalEnd && position != segment.OriginalStart));
                }

                start = end;
            }

            return groups.ToArray();
        }
    }

    private sealed class SegmentGroupAtOriginalPosition
    {
        internal SegmentGroupAtOriginalPosition(Segment[] segments, bool atEnd)
        {
            Segments = segments;
            AtEnd = atEnd;
        }

        internal Segment[] Segments { get; }

        internal bool AtEnd { get; }
    }
}

/// <summary>Provides null-receiver-compatible span map queries.</summary>
internal static class SpanMapExtensions
{
    /// <summary>Validates the map against UTF-8 virtual and original byte spans.</summary>
    internal static MappingError? Validate(
        this SpanMap? map,
        ReadOnlySpan<byte> virtualText,
        ReadOnlySpan<byte> originalText)
    {
        return SpanMap.ValidateCore(map, virtualText, originalText);
    }

    /// <summary>Returns the map's segments ordered by virtual start.</summary>
    internal static Segment[]? Segments(this SpanMap? map)
    {
        return SpanMap.SegmentsCore(map);
    }

    /// <summary>Maps a virtual range to an original range and fidelity.</summary>
    internal static (TextRange Span, Fidelity Fidelity) VirtualToOriginalSpan(
        this SpanMap? map,
        TextRange range)
    {
        return SpanMap.VirtualToOriginalSpanCore(map, range);
    }

    /// <summary>Maps a virtual range only when every position participates in the feature.</summary>
    internal static (TextRange Span, Fidelity Fidelity) VirtualToOriginalSpanForFeature(
        this SpanMap? map,
        TextRange range,
        Feature feature)
    {
        return SpanMap.VirtualToOriginalSpanForFeatureCore(map, range, feature);
    }

    /// <summary>Maps a virtual position to an original position and fidelity.</summary>
    internal static (TextPos Position, Fidelity Fidelity) VirtualToOriginalPosition(
        this SpanMap? map,
        TextPos position)
    {
        return SpanMap.VirtualToOriginalPositionCore(map, position);
    }

    /// <summary>Maps a position only when it is unambiguously in verbatim content.</summary>
    internal static (TextPos Position, bool Exact) VirtualToOriginalPositionExact(
        this SpanMap? map,
        TextPos position)
    {
        return SpanMap.VirtualToOriginalPositionExactCore(map, position);
    }

    /// <summary>Maps a position only when its virtual segment participates in the feature.</summary>
    internal static (TextPos Position, Fidelity Fidelity) VirtualToOriginalPositionForFeature(
        this SpanMap? map,
        TextPos position,
        Feature feature)
    {
        return SpanMap.VirtualToOriginalPositionForFeatureCore(map, position, feature);
    }

    /// <summary>Returns the alias segment exactly covering the virtual range.</summary>
    internal static (Segment Segment, bool Found) AliasForVirtualSpan(
        this SpanMap? map,
        TextRange range)
    {
        return SpanMap.AliasForVirtualSpanCore(map, range);
    }

    /// <summary>Returns every feature-compatible virtual projection of an original position.</summary>
    internal static MappedPosition[] OriginalToVirtualPositions(
        this SpanMap? map,
        TextPos position,
        Feature feature)
    {
        return SpanMap.OriginalToVirtualPositionsCore(map, position, feature);
    }

    /// <summary>Returns every feature-compatible virtual projection of an original range.</summary>
    internal static MappedSpan[] OriginalToVirtualSpans(
        this SpanMap? map,
        TextRange range,
        Feature feature)
    {
        return SpanMap.OriginalToVirtualSpansCore(map, range, feature);
    }

    /// <summary>Maps every feature-enabled segment intersection with the original range.</summary>
    internal static MappedSpan[] OriginalToVirtualIntersectingSpans(
        this SpanMap? map,
        TextRange range,
        Feature feature)
    {
        return SpanMap.OriginalToVirtualIntersectingSpansCore(map, range, feature);
    }
}
