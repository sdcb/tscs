// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/spanmap/spanmap_test.go.
// Apache-2.0 modifications: translates the upstream Go span map tests for the C# port.

using System.Text;
using TypeScriptCS.Core;
using TypeScriptCS.SpanMap;

namespace SpanMapVerifier;

internal static class Program
{
    private static int s_passed;

    private static int Main()
    {
        try
        {
            Run(nameof(TestVirtualToOriginalSpanVerbatim), TestVirtualToOriginalSpanVerbatim);
            Run(nameof(TestVirtualToOriginalSpanAtom), TestVirtualToOriginalSpanAtom);
            Run(nameof(TestVirtualAlias), TestVirtualAlias);
            Run(nameof(TestVirtualToOriginalSpanSynthesizedGap), TestVirtualToOriginalSpanSynthesizedGap);
            Run(
                nameof(TestOriginalToVirtualIntersectingSpansAllowsUncoveredEndpoints),
                TestOriginalToVirtualIntersectingSpansAllowsUncoveredEndpoints);
            Run(nameof(TestVirtualToOriginalSpanEmptyIsSynthesized), TestVirtualToOriginalSpanEmptyIsSynthesized);
            Run(nameof(TestVirtualToOriginalSpanCrossingSegments), TestVirtualToOriginalSpanCrossingSegments);
            Run(nameof(TestVirtualToOriginalSpanNilIdentity), TestVirtualToOriginalSpanNilIdentity);
            Run(nameof(TestVirtualToOriginalPosition), TestVirtualToOriginalPosition);
            Run(nameof(TestVirtualToOriginalPositionExact), TestVirtualToOriginalPositionExact);
            Run(
                nameof(TestVirtualToOriginalPositionExactRejectsDiscontinuousBoundary),
                TestVirtualToOriginalPositionExactRejectsDiscontinuousBoundary);
            Run(nameof(TestZeroLengthSpansAtSegmentEnds), TestZeroLengthSpansAtSegmentEnds);
            Run(nameof(TestMapPositionNilIdentity), TestMapPositionNilIdentity);
            Run(nameof(TestOriginalToVirtualSpanVerbatim), TestOriginalToVirtualSpanVerbatim);
            Run(nameof(TestOriginalToVirtualSpanAtom), TestOriginalToVirtualSpanAtom);
            Run(nameof(TestOriginalToVirtualSpanGap), TestOriginalToVirtualSpanGap);
            Run(nameof(TestOriginalToVirtualSpanNilIdentity), TestOriginalToVirtualSpanNilIdentity);
            Run(nameof(TestOriginalToVirtualPositions), TestOriginalToVirtualPositions);
            Run(nameof(TestOriginalToVirtualPositionsAtEndpoint), TestOriginalToVirtualPositionsAtEndpoint);
            Run(nameof(TestOriginalToVirtualDuplicateGroup), TestOriginalToVirtualDuplicateGroup);
            Run(nameof(TestOriginalToVirtualOverlappingSpans), TestOriginalToVirtualOverlappingSpans);
            Run(
                nameof(TestOriginalToVirtualPositionFindsEarlyCoveringSegment),
                TestOriginalToVirtualPositionFindsEarlyCoveringSegment);
            Run(
                nameof(TestOriginalToVirtualOverlapFallsBackFromDisabledContainer),
                TestOriginalToVirtualOverlapFallsBackFromDisabledContainer);
            Run(nameof(TestOriginalToVirtualCrossGroupProjections), TestOriginalToVirtualCrossGroupProjections);
            Run(nameof(TestOriginalToVirtualExplicitZeroFeatures), TestOriginalToVirtualExplicitZeroFeatures);
            Run(nameof(TestFeatureParticipationOriginalAndVirtual), TestFeatureParticipationOriginalAndVirtual);
            Run(nameof(TestOriginalToVirtualSpanRoundTrip), TestOriginalToVirtualSpanRoundTrip);
            Run(nameof(TestMarshalRoundTrip), TestMarshalRoundTrip);
            Run(nameof(TestSegmentTuples), TestSegmentTuples);
            Run(nameof(TestInvalidSegmentTupleLengths), TestInvalidSegmentTupleLengths);
            Run(nameof(TestValidate), TestValidate);
            Run(nameof(TestValidateOriginalOverlapAndFeatures), TestValidateOriginalOverlapAndFeatures);
            Run(nameof(TestValidateNilIsValid), TestValidateNilIsValid);

            Console.WriteLine($"ALL PASSED ({s_passed} upstream tests)");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception);
            return 1;
        }
    }

    private static void Run(string name, Action test)
    {
        test();
        s_passed++;
        Console.WriteLine($"PASS {name}");
    }

    private static void Expect(bool condition, string name)
    {
        if (!condition)
        {
            throw new InvalidDataException($"Assertion failed: {name}");
        }
    }

    private static void ExpectEqual<T>(T actual, T expected, string name)
    {
        if (!EqualityComparer<T>.Default.Equals(actual, expected))
        {
            throw new InvalidDataException($"Assertion failed: {name}; expected={expected}; actual={actual}");
        }
    }

    private static void ExpectSeq<T>(IEnumerable<T> actual, T[] expected, string name)
    {
        T[] actualArray = actual.ToArray();
        if (!actualArray.SequenceEqual(expected))
        {
            throw new InvalidDataException(
                $"Assertion failed: {name}; expected=[{string.Join(",", expected)}]; actual=[{string.Join(",", actualArray)}]");
        }
    }

    private static void ExpectTuples(SegmentTuple[] actual, SegmentTuple[] expected, string name)
    {
        ExpectEqual(actual.Length, expected.Length, $"{name} tuple count");
        for (var index = 0; index < expected.Length; index++)
        {
            ExpectSeq(actual[index], expected[index].ToArray(), $"{name} tuple {index}");
        }
    }

    private static void ExpectThrows<TException>(Action action, string messagePart, string name)
        where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException exception) when (exception.Message.Contains(messagePart, StringComparison.Ordinal))
        {
            return;
        }

        throw new InvalidDataException(
            $"Assertion failed: {name}; expected {typeof(TException).Name} containing '{messagePart}'");
    }

    private static TextRange Range(int pos, int end)
    {
        return TextRange.NewTextRange(pos, end);
    }

    private static byte[] Utf8(string text)
    {
        return Encoding.UTF8.GetBytes(text);
    }

    private static string MarshalText(SpanMap map)
    {
        return Encoding.UTF8.GetString(map.Marshal());
    }

    private static void TestVirtualToOriginalSpanVerbatim()
    {
        var map = SpanMap.New(
        [
            new Segment
            {
                VirtualStart = (TextPos)0,
                VirtualEnd = (TextPos)10,
                OriginalStart = (TextPos)100,
                OriginalEnd = (TextPos)110,
                Kind = Kind.Verbatim,
                Features = Feature.All,
            },
        ]);

        var (got, fidelity) = map.VirtualToOriginalSpan(Range(3, 7));
        ExpectEqual(got.Pos, 103, "mapped start");
        ExpectEqual(got.End, 107, "mapped end");
        ExpectEqual(fidelity, Fidelity.Exact, "fidelity");
    }

    private static void TestVirtualToOriginalSpanAtom()
    {
        var map = SpanMap.New(
        [
            new Segment
            {
                VirtualStart = (TextPos)3,
                VirtualEnd = (TextPos)14,
                OriginalStart = (TextPos)60,
                OriginalEnd = (TextPos)71,
                Kind = Kind.Atom,
                Features = Feature.All,
            },
        ]);

        var (got, fidelity) = map.VirtualToOriginalSpan(Range(5, 9));
        ExpectEqual(got.Pos, 60, "atom start");
        ExpectEqual(got.End, 71, "atom end");
        ExpectEqual(fidelity, Fidelity.Atom, "atom fidelity");
    }

    private static void TestVirtualAlias()
    {
        var map = SpanMap.New(
        [
            new Segment
            {
                VirtualStart = (TextPos)3,
                VirtualEnd = (TextPos)6,
                OriginalStart = (TextPos)10,
                OriginalEnd = (TextPos)11,
                Kind = Kind.Alias,
                Features = Feature.All,
            },
        ]);

        var (got, fidelity) = map.VirtualToOriginalSpan(Range(3, 6));
        ExpectEqual(got, Range(10, 11), "alias geometry");
        ExpectEqual(fidelity, Fidelity.Atom, "alias fidelity");
        var (alias, found) = map.AliasForVirtualSpan(Range(3, 6));
        Expect(found, "alias found");
        ExpectEqual(alias.Kind, Kind.Alias, "alias kind");
        var (_, partial) = map.AliasForVirtualSpan(Range(4, 6));
        Expect(!partial, "partial alias rejected");

        var data = map.Marshal();
        var decoded = SpanMap.Unmarshal(data);
        ExpectEqual(decoded.Segments()![0].Kind, Kind.Alias, "alias round trip");
    }

    private static void TestVirtualToOriginalSpanSynthesizedGap()
    {
        var map = SpanMap.New(
        [
            new Segment
            {
                VirtualStart = (TextPos)0,
                VirtualEnd = (TextPos)10,
                OriginalStart = (TextPos)100,
                OriginalEnd = (TextPos)110,
                Kind = Kind.Verbatim,
                Features = Feature.All,
            },
            new Segment
            {
                VirtualStart = (TextPos)20,
                VirtualEnd = (TextPos)30,
                OriginalStart = (TextPos)200,
                OriginalEnd = (TextPos)210,
                Kind = Kind.Verbatim,
                Features = Feature.All,
            },
        ]);

        var (got, fidelity) = map.VirtualToOriginalSpan(Range(12, 15));
        ExpectEqual(got.Pos, 110, "gap insertion start");
        ExpectEqual(got.End, 110, "gap insertion end");
        ExpectEqual(fidelity, Fidelity.None, "gap fidelity");
    }

    private static void TestOriginalToVirtualIntersectingSpansAllowsUncoveredEndpoints()
    {
        var map = SpanMap.New(
        [
            new Segment
            {
                VirtualStart = (TextPos)10,
                VirtualEnd = (TextPos)20,
                OriginalStart = (TextPos)100,
                OriginalEnd = (TextPos)110,
                Kind = Kind.Verbatim,
                Features = Feature.SemanticTokens | Feature.InlayHints,
            },
        ]);

        foreach (var feature in new[] { Feature.SemanticTokens, Feature.InlayHints })
        {
            var got = map.OriginalToVirtualIntersectingSpans(Range(90, 120), feature);
            ExpectEqual(got.Length, 1, "intersecting count");
            ExpectEqual(got[0].Span, Range(10, 20), "intersecting span");
            ExpectEqual(got[0].Fidelity, Fidelity.Exact, "intersecting fidelity");
        }
    }

    private static void TestVirtualToOriginalSpanEmptyIsSynthesized()
    {
        var map = SpanMap.New(null);
        Expect(map.Segments() is null, "nil segment slice remains unallocated");
        var (got, fidelity) = map.VirtualToOriginalSpan(Range(5, 10));
        ExpectEqual(got.Pos, 0, "empty map start");
        ExpectEqual(got.End, 0, "empty map end");
        ExpectEqual(fidelity, Fidelity.None, "empty map fidelity");
    }

    private static void TestVirtualToOriginalSpanCrossingSegments()
    {
        var map = SpanMap.New(
        [
            new Segment
            {
                VirtualStart = (TextPos)0,
                VirtualEnd = (TextPos)10,
                OriginalStart = (TextPos)100,
                OriginalEnd = (TextPos)110,
                Kind = Kind.Verbatim,
            },
            new Segment
            {
                VirtualStart = (TextPos)10,
                VirtualEnd = (TextPos)20,
                OriginalStart = (TextPos)200,
                OriginalEnd = (TextPos)210,
                Kind = Kind.Verbatim,
            },
        ]);

        var (got, fidelity) = map.VirtualToOriginalSpan(Range(5, 15));
        ExpectEqual(got.Pos, 105, "crossing start");
        ExpectEqual(got.End, 205, "crossing end");
        ExpectEqual(fidelity, Fidelity.Approximate, "crossing fidelity");
    }

    private static void TestVirtualToOriginalSpanNilIdentity()
    {
        SpanMap? map = null;
        var (got, fidelity) = map.VirtualToOriginalSpan(Range(3, 7));
        ExpectEqual(got.Pos, 3, "nil start");
        ExpectEqual(got.End, 7, "nil end");
        ExpectEqual(fidelity, Fidelity.Exact, "nil fidelity");
    }

    private static void TestVirtualToOriginalPosition()
    {
        var map = SpanMap.New(
        [
            new Segment
            {
                VirtualStart = (TextPos)0,
                VirtualEnd = (TextPos)10,
                OriginalStart = (TextPos)100,
                OriginalEnd = (TextPos)110,
                Kind = Kind.Verbatim,
                Features = Feature.All,
            },
            new Segment
            {
                VirtualStart = (TextPos)20,
                VirtualEnd = (TextPos)30,
                OriginalStart = (TextPos)200,
                OriginalEnd = (TextPos)210,
                Kind = Kind.Atom,
                Features = Feature.All,
            },
        ]);

        var cases = new (string Name, TextPos Position, TextPos Want, Fidelity Fidelity)[]
        {
            ("verbatim interpolates", (TextPos)3, (TextPos)103, Fidelity.Exact),
            ("atom maps to its start", (TextPos)25, (TextPos)200, Fidelity.Atom),
            ("gap maps to insertion point", (TextPos)15, (TextPos)110, Fidelity.None),
        };
        foreach (var testCase in cases)
        {
            var (got, fidelity) = map.VirtualToOriginalPosition(testCase.Position);
            ExpectEqual(got, testCase.Want, $"{testCase.Name} position");
            ExpectEqual(fidelity, testCase.Fidelity, $"{testCase.Name} fidelity");
            var (span, spanFidelity) = map.VirtualToOriginalSpan(
                Range(testCase.Position.Value, testCase.Position.Value));
            ExpectEqual(got, (TextPos)span.Pos, $"{testCase.Name} range start");
            ExpectEqual(fidelity, spanFidelity, $"{testCase.Name} range fidelity");
        }
    }

    private static void TestVirtualToOriginalPositionExact()
    {
        var map = SpanMap.New(
        [
            new Segment
            {
                VirtualStart = (TextPos)0,
                VirtualEnd = (TextPos)10,
                OriginalStart = (TextPos)100,
                OriginalEnd = (TextPos)110,
                Kind = Kind.Verbatim,
                Features = Feature.All,
            },
            new Segment
            {
                VirtualStart = (TextPos)10,
                VirtualEnd = (TextPos)20,
                OriginalStart = (TextPos)110,
                OriginalEnd = (TextPos)120,
                Kind = Kind.Atom,
                Features = Feature.All,
            },
            new Segment
            {
                VirtualStart = (TextPos)20,
                VirtualEnd = (TextPos)30,
                OriginalStart = (TextPos)120,
                OriginalEnd = (TextPos)130,
                Kind = Kind.Verbatim,
                Features = Feature.All,
            },
        ]);

        var cases = new (TextPos Position, TextPos Want, bool Ok)[]
        {
            ((TextPos)5, (TextPos)105, true),
            ((TextPos)10, (TextPos)110, false),
            ((TextPos)15, (TextPos)110, false),
            ((TextPos)20, (TextPos)120, false),
            ((TextPos)25, (TextPos)125, true),
        };
        foreach (var testCase in cases)
        {
            var (got, ok) = map.VirtualToOriginalPositionExact(testCase.Position);
            ExpectEqual(got, testCase.Want, "exact mapped position");
            ExpectEqual(ok, testCase.Ok, "exact flag");
        }
    }

    private static void TestVirtualToOriginalPositionExactRejectsDiscontinuousBoundary()
    {
        var map = SpanMap.New(
        [
            new Segment
            {
                VirtualStart = (TextPos)0,
                VirtualEnd = (TextPos)10,
                OriginalStart = (TextPos)0,
                OriginalEnd = (TextPos)10,
                Kind = Kind.Verbatim,
            },
            new Segment
            {
                VirtualStart = (TextPos)10,
                VirtualEnd = (TextPos)20,
                OriginalStart = (TextPos)100,
                OriginalEnd = (TextPos)110,
                Kind = Kind.Verbatim,
            },
        ]);

        var (mapped, ok) = map.VirtualToOriginalPositionExact((TextPos)10);
        ExpectEqual(mapped, (TextPos)100, "discontinuous mapped position");
        Expect(!ok, "discontinuous boundary rejected");
    }

    private static void TestZeroLengthSpansAtSegmentEnds()
    {
        var map = SpanMap.New(
        [
            new Segment
            {
                VirtualStart = (TextPos)0,
                VirtualEnd = (TextPos)10,
                OriginalStart = (TextPos)100,
                OriginalEnd = (TextPos)110,
                Kind = Kind.Verbatim,
                Features = Feature.Hover,
            },
            new Segment
            {
                VirtualStart = (TextPos)20,
                VirtualEnd = (TextPos)30,
                OriginalStart = (TextPos)200,
                OriginalEnd = (TextPos)210,
                Kind = Kind.Verbatim,
                Features = Feature.Hover,
            },
        ]);

        var (position, fidelity) = map.VirtualToOriginalPosition((TextPos)30);
        ExpectEqual(position, (TextPos)210, "final virtual position");
        ExpectEqual(fidelity, Fidelity.Exact, "final virtual fidelity");
        var (virtualSpan, spanFidelity) = map.VirtualToOriginalSpan(Range(30, 30));
        ExpectEqual(virtualSpan, Range(210, 210), "final virtual span");
        ExpectEqual(spanFidelity, Fidelity.Exact, "final virtual span fidelity");

        foreach (var originalEnd in new[] { 110, 210 })
        {
            var positions = map.OriginalToVirtualPositions((TextPos)originalEnd, Feature.Hover);
            var spans = map.OriginalToVirtualSpans(Range(originalEnd, originalEnd), Feature.Hover);
            ExpectEqual(positions.Length, 1, "segment end position count");
            ExpectEqual(spans.Length, 1, "segment end span count");
            ExpectEqual(
                spans[0].Span,
                Range(positions[0].Position.Value, positions[0].Position.Value),
                "segment end span matches position");
            ExpectEqual(spans[0].Fidelity, positions[0].Fidelity, "segment end fidelity matches position");
        }
    }

    private static void TestMapPositionNilIdentity()
    {
        SpanMap? map = null;
        var (got, fidelity) = map.VirtualToOriginalPosition((TextPos)7);
        ExpectEqual(got, (TextPos)7, "nil position identity");
        ExpectEqual(fidelity, Fidelity.Exact, "nil position fidelity");
    }

    private static void TestOriginalToVirtualSpanVerbatim()
    {
        var map = SpanMap.New(
        [
            new Segment
            {
                VirtualStart = (TextPos)0,
                VirtualEnd = (TextPos)10,
                OriginalStart = (TextPos)100,
                OriginalEnd = (TextPos)110,
                Kind = Kind.Verbatim,
                Features = Feature.All,
            },
        ]);

        var results = map.OriginalToVirtualSpans(Range(103, 107), Feature.All);
        ExpectEqual(results.Length, 1, "verbatim reverse count");
        ExpectEqual(results[0].Span.Pos, 3, "verbatim reverse start");
        ExpectEqual(results[0].Span.End, 7, "verbatim reverse end");
        ExpectEqual(results[0].Fidelity, Fidelity.Exact, "verbatim reverse fidelity");
    }

    private static void TestOriginalToVirtualSpanAtom()
    {
        var map = SpanMap.New(
        [
            new Segment
            {
                VirtualStart = (TextPos)3,
                VirtualEnd = (TextPos)14,
                OriginalStart = (TextPos)60,
                OriginalEnd = (TextPos)71,
                Kind = Kind.Atom,
                Features = Feature.All,
            },
        ]);

        var results = map.OriginalToVirtualSpans(Range(63, 67), Feature.All);
        ExpectEqual(results.Length, 1, "atom reverse count");
        ExpectEqual(results[0].Span.Pos, 3, "atom reverse start");
        ExpectEqual(results[0].Span.End, 14, "atom reverse end");
        ExpectEqual(results[0].Fidelity, Fidelity.Atom, "atom reverse fidelity");
    }

    private static void TestOriginalToVirtualSpanGap()
    {
        var map = SpanMap.New(
        [
            new Segment
            {
                VirtualStart = (TextPos)0,
                VirtualEnd = (TextPos)10,
                OriginalStart = (TextPos)100,
                OriginalEnd = (TextPos)110,
                Kind = Kind.Verbatim,
                Features = Feature.All,
            },
            new Segment
            {
                VirtualStart = (TextPos)20,
                VirtualEnd = (TextPos)30,
                OriginalStart = (TextPos)200,
                OriginalEnd = (TextPos)210,
                Kind = Kind.Verbatim,
                Features = Feature.All,
            },
        ]);

        ExpectEqual(map.OriginalToVirtualSpans(Range(150, 160), Feature.All).Length, 0, "uncovered original range");
    }

    private static void TestOriginalToVirtualSpanNilIdentity()
    {
        SpanMap? map = null;
        var results = map.OriginalToVirtualSpans(Range(3, 7), Feature.All);
        ExpectEqual(results.Length, 1, "nil reverse count");
        ExpectEqual(results[0].Span.Pos, 3, "nil reverse start");
        ExpectEqual(results[0].Span.End, 7, "nil reverse end");
        ExpectEqual(results[0].Fidelity, Fidelity.Exact, "nil reverse fidelity");
    }

    private static void TestOriginalToVirtualPositions()
    {
        var map = SpanMap.New(
        [
            new Segment
            {
                VirtualStart = (TextPos)0,
                VirtualEnd = (TextPos)10,
                OriginalStart = (TextPos)100,
                OriginalEnd = (TextPos)110,
                Kind = Kind.Verbatim,
                Features = Feature.All,
            },
            new Segment
            {
                VirtualStart = (TextPos)20,
                VirtualEnd = (TextPos)30,
                OriginalStart = (TextPos)200,
                OriginalEnd = (TextPos)210,
                Kind = Kind.Atom,
                Features = Feature.All,
            },
        ]);

        var cases = new (string Name, TextPos Position, TextPos Want, Fidelity Fidelity)[]
        {
            ("verbatim interpolates", (TextPos)103, (TextPos)3, Fidelity.Exact),
            ("atom maps to its start", (TextPos)205, (TextPos)20, Fidelity.Atom),
            ("gap has no projection", (TextPos)150, (TextPos)0, Fidelity.None),
        };
        foreach (var testCase in cases)
        {
            var positions = map.OriginalToVirtualPositions(testCase.Position, Feature.All);
            var spans = map.OriginalToVirtualSpans(Range(testCase.Position.Value, testCase.Position.Value), Feature.All);
            if (testCase.Fidelity.IsNone())
            {
                ExpectEqual(positions.Length, 0, $"{testCase.Name} position count");
                ExpectEqual(spans.Length, 0, $"{testCase.Name} span count");
                continue;
            }

            ExpectEqual(positions.Length, 1, $"{testCase.Name} position count");
            ExpectEqual(positions[0].Position, testCase.Want, $"{testCase.Name} position");
            ExpectEqual(positions[0].Fidelity, testCase.Fidelity, $"{testCase.Name} position fidelity");
            ExpectEqual(spans.Length, 1, $"{testCase.Name} span count");
            ExpectEqual((TextPos)spans[0].Span.Pos, testCase.Want, $"{testCase.Name} span position");
            ExpectEqual(spans[0].Fidelity, testCase.Fidelity, $"{testCase.Name} span fidelity");
        }
    }

    private static void TestOriginalToVirtualPositionsAtEndpoint()
    {
        var map = SpanMap.New(
        [
            new Segment
            {
                VirtualStart = (TextPos)2,
                VirtualEnd = (TextPos)5,
                OriginalStart = (TextPos)10,
                OriginalEnd = (TextPos)13,
                Kind = Kind.Verbatim,
                Features = Feature.Completion,
            },
            new Segment
            {
                VirtualStart = (TextPos)8,
                VirtualEnd = (TextPos)11,
                OriginalStart = (TextPos)13,
                OriginalEnd = (TextPos)16,
                Kind = Kind.Verbatim,
                Features = Feature.Completion,
            },
            new Segment
            {
                VirtualStart = (TextPos)20,
                VirtualEnd = (TextPos)23,
                OriginalStart = (TextPos)30,
                OriginalEnd = (TextPos)35,
                Kind = Kind.Atom,
                Features = Feature.Completion,
            },
        ]);

        ExpectSeq(
            map.OriginalToVirtualPositions((TextPos)13, Feature.Completion),
            [
                new MappedPosition { Position = (TextPos)5, Fidelity = Fidelity.Exact },
                new MappedPosition { Position = (TextPos)8, Fidelity = Fidelity.Exact },
            ],
            "shared boundary positions");
        ExpectSeq(
            map.OriginalToVirtualPositions((TextPos)35, Feature.Completion),
            [new MappedPosition { Position = (TextPos)23, Fidelity = Fidelity.Atom }],
            "atom endpoint");

        var filtered = SpanMap.New(
        [
            new Segment
            {
                VirtualStart = (TextPos)20,
                VirtualEnd = (TextPos)23,
                OriginalStart = (TextPos)10,
                OriginalEnd = (TextPos)13,
                Kind = Kind.Verbatim,
                Features = Feature.Hover,
            },
            new Segment
            {
                VirtualStart = (TextPos)2,
                VirtualEnd = (TextPos)5,
                OriginalStart = (TextPos)13,
                OriginalEnd = (TextPos)16,
                Kind = Kind.Verbatim,
                Features = Feature.Completion,
            },
        ]);
        ExpectSeq(
            filtered.OriginalToVirtualPositions((TextPos)13, Feature.All),
            [
                new MappedPosition { Position = (TextPos)2, Fidelity = Fidelity.Exact },
                new MappedPosition { Position = (TextPos)23, Fidelity = Fidelity.Exact },
            ],
            "filtered all features");
        ExpectSeq(
            filtered.OriginalToVirtualPositions((TextPos)13, Feature.Completion),
            [new MappedPosition { Position = (TextPos)2, Fidelity = Fidelity.Exact }],
            "filtered completion");
    }

    private static void TestOriginalToVirtualDuplicateGroup()
    {
        var map = SpanMap.New(
        [
            new Segment
            {
                VirtualStart = (TextPos)0,
                VirtualEnd = (TextPos)3,
                OriginalStart = (TextPos)10,
                OriginalEnd = (TextPos)13,
                Kind = Kind.Verbatim,
                Features = Feature.Definition,
            },
            new Segment
            {
                VirtualStart = (TextPos)10,
                VirtualEnd = (TextPos)13,
                OriginalStart = (TextPos)10,
                OriginalEnd = (TextPos)13,
                Kind = Kind.Verbatim,
                Features = Feature.Hover,
            },
            new Segment
            {
                VirtualStart = (TextPos)20,
                VirtualEnd = (TextPos)25,
                OriginalStart = (TextPos)10,
                OriginalEnd = (TextPos)13,
                Kind = Kind.Atom,
                Features = Feature.Definition,
            },
        ]);

        var semantic = map.OriginalToVirtualPositions((TextPos)11, Feature.Hover);
        ExpectEqual(semantic.Length, 1, "hover duplicate count");
        ExpectEqual(semantic[0].Position, (TextPos)11, "hover duplicate position");
        ExpectEqual(semantic[0].Fidelity, Fidelity.Exact, "hover duplicate fidelity");

        var navigation = map.OriginalToVirtualPositions((TextPos)11, Feature.Definition);
        ExpectEqual(navigation.Length, 2, "definition duplicate count");
        ExpectEqual(navigation[0].Position, (TextPos)1, "definition first position");
        ExpectEqual(navigation[0].Fidelity, Fidelity.Exact, "definition first fidelity");
        ExpectEqual(navigation[1].Position, (TextPos)20, "definition second position");
        ExpectEqual(navigation[1].Fidelity, Fidelity.Atom, "definition second fidelity");

        var spans = map.OriginalToVirtualSpans(Range(10, 13), Feature.Definition);
        ExpectEqual(spans.Length, 2, "duplicate span count");
        ExpectEqual(spans[0].Span.Pos, 0, "duplicate first start");
        ExpectEqual(spans[0].Span.End, 3, "duplicate first end");
        ExpectEqual(spans[1].Span.Pos, 20, "duplicate second start");
        ExpectEqual(spans[1].Span.End, 25, "duplicate second end");
    }

    private static void TestOriginalToVirtualOverlappingSpans()
    {
        var map = SpanMap.New(
        [
            new Segment
            {
                VirtualStart = (TextPos)0,
                VirtualEnd = (TextPos)6,
                OriginalStart = (TextPos)0,
                OriginalEnd = (TextPos)6,
                Kind = Kind.Verbatim,
                Features = Feature.Hover,
            },
            new Segment
            {
                VirtualStart = (TextPos)10,
                VirtualEnd = (TextPos)12,
                OriginalStart = (TextPos)2,
                OriginalEnd = (TextPos)4,
                Kind = Kind.Verbatim,
                Features = Feature.Hover,
            },
            new Segment
            {
                VirtualStart = (TextPos)20,
                VirtualEnd = (TextPos)24,
                OriginalStart = (TextPos)3,
                OriginalEnd = (TextPos)7,
                Kind = Kind.Verbatim,
                Features = Feature.Hover,
            },
        ]);

        ExpectSeq(
            map.OriginalToVirtualPositions((TextPos)3, Feature.Hover),
            [
                new MappedPosition { Position = (TextPos)3, Fidelity = Fidelity.Exact },
                new MappedPosition { Position = (TextPos)11, Fidelity = Fidelity.Exact },
                new MappedPosition { Position = (TextPos)20, Fidelity = Fidelity.Exact },
            ],
            "overlapping positions");
        ExpectSeq(
            map.OriginalToVirtualSpans(Range(3, 4), Feature.Hover),
            [
                new MappedSpan { Span = Range(3, 4), Fidelity = Fidelity.Exact },
                new MappedSpan { Span = Range(11, 12), Fidelity = Fidelity.Exact },
                new MappedSpan { Span = Range(20, 21), Fidelity = Fidelity.Exact },
            ],
            "overlapping spans");
    }

    private static void TestOriginalToVirtualPositionFindsEarlyCoveringSegment()
    {
        var map = SpanMap.New(
        [
            new Segment
            {
                VirtualStart = (TextPos)0,
                VirtualEnd = (TextPos)100,
                OriginalStart = (TextPos)0,
                OriginalEnd = (TextPos)100,
                Kind = Kind.Verbatim,
                Features = Feature.Hover,
            },
            new Segment
            {
                VirtualStart = (TextPos)100,
                VirtualEnd = (TextPos)105,
                OriginalStart = (TextPos)80,
                OriginalEnd = (TextPos)85,
                Kind = Kind.Verbatim,
                Features = Feature.Hover,
            },
            new Segment
            {
                VirtualStart = (TextPos)105,
                VirtualEnd = (TextPos)110,
                OriginalStart = (TextPos)90,
                OriginalEnd = (TextPos)95,
                Kind = Kind.Verbatim,
                Features = Feature.Hover,
            },
            new Segment
            {
                VirtualStart = (TextPos)110,
                VirtualEnd = (TextPos)113,
                OriginalStart = (TextPos)100,
                OriginalEnd = (TextPos)103,
                Kind = Kind.Verbatim,
                Features = Feature.Hover,
            },
        ]);

        ExpectSeq(
            map.OriginalToVirtualPositions((TextPos)97, Feature.Hover),
            [new MappedPosition { Position = (TextPos)97, Fidelity = Fidelity.Exact }],
            "early covering position");
        var spans = map.OriginalToVirtualSpans(Range(97, 98), Feature.Hover);
        ExpectEqual(spans.Length, 1, "early covering span count");
        ExpectEqual(
            spans[0],
            new MappedSpan { Span = Range(97, 98), Fidelity = Fidelity.Exact },
            "early covering span");

        ExpectSeq(
            map.OriginalToVirtualPositions((TextPos)100, Feature.Hover),
            [
                new MappedPosition { Position = (TextPos)100, Fidelity = Fidelity.Exact },
                new MappedPosition { Position = (TextPos)110, Fidelity = Fidelity.Exact },
            ],
            "shared endpoint positions");
        spans = map.OriginalToVirtualSpans(Range(100, 101), Feature.Hover);
        ExpectEqual(spans.Length, 1, "shared endpoint span count");
        ExpectEqual(
            spans[0],
            new MappedSpan { Span = Range(110, 111), Fidelity = Fidelity.Exact },
            "shared endpoint span");
    }

    private static void TestOriginalToVirtualOverlapFallsBackFromDisabledContainer()
    {
        var map = SpanMap.New(
        [
            new Segment
            {
                VirtualStart = (TextPos)0,
                VirtualEnd = (TextPos)6,
                OriginalStart = (TextPos)0,
                OriginalEnd = (TextPos)6,
                Kind = Kind.Verbatim,
                Features = Feature.Definition,
            },
            new Segment
            {
                VirtualStart = (TextPos)10,
                VirtualEnd = (TextPos)13,
                OriginalStart = (TextPos)0,
                OriginalEnd = (TextPos)3,
                Kind = Kind.Verbatim,
                Features = Feature.Hover,
            },
            new Segment
            {
                VirtualStart = (TextPos)13,
                VirtualEnd = (TextPos)16,
                OriginalStart = (TextPos)3,
                OriginalEnd = (TextPos)6,
                Kind = Kind.Verbatim,
                Features = Feature.Hover,
            },
        ]);

        var spans = map.OriginalToVirtualSpans(Range(1, 5), Feature.Hover);
        ExpectEqual(spans.Length, 1, "disabled container fallback count");
        ExpectEqual(
            spans[0],
            new MappedSpan { Span = Range(11, 15), Fidelity = Fidelity.Approximate },
            "disabled container fallback span");
    }

    private static void TestOriginalToVirtualCrossGroupProjections()
    {
        var map = SpanMap.New(
        [
            new Segment
            {
                VirtualStart = (TextPos)0,
                VirtualEnd = (TextPos)2,
                OriginalStart = (TextPos)0,
                OriginalEnd = (TextPos)2,
                Kind = Kind.Verbatim,
                Features = Feature.Hover,
            },
            new Segment
            {
                VirtualStart = (TextPos)2,
                VirtualEnd = (TextPos)4,
                OriginalStart = (TextPos)2,
                OriginalEnd = (TextPos)4,
                Kind = Kind.Verbatim,
                Features = Feature.Hover,
            },
            new Segment
            {
                VirtualStart = (TextPos)10,
                VirtualEnd = (TextPos)12,
                OriginalStart = (TextPos)0,
                OriginalEnd = (TextPos)2,
                Kind = Kind.Verbatim,
                Features = Feature.Hover,
            },
            new Segment
            {
                VirtualStart = (TextPos)12,
                VirtualEnd = (TextPos)14,
                OriginalStart = (TextPos)2,
                OriginalEnd = (TextPos)4,
                Kind = Kind.Verbatim,
                Features = Feature.Hover,
            },
        ]);

        var spans = map.OriginalToVirtualSpans(Range(1, 3), Feature.Hover);
        ExpectEqual(spans.Length, 2, "cross group count");
        ExpectEqual(spans[0].Span, Range(1, 3), "cross group first span");
        ExpectEqual(spans[1].Span, Range(11, 13), "cross group second span");
        foreach (var mapped in spans)
        {
            ExpectEqual(mapped.Fidelity, Fidelity.Approximate, "cross group fidelity");
        }
    }

    private static void TestOriginalToVirtualExplicitZeroFeatures()
    {
        var map = SpanMap.New(
        [
            new Segment
            {
                VirtualStart = (TextPos)0,
                VirtualEnd = (TextPos)3,
                OriginalStart = (TextPos)10,
                OriginalEnd = (TextPos)13,
                Kind = Kind.Verbatim,
                Features = Feature.None,
            },
        ]);

        ExpectEqual(map.OriginalToVirtualPositions((TextPos)11, Feature.Hover).Length, 0, "zero feature hover");
        ExpectEqual(map.OriginalToVirtualPositions((TextPos)11, Feature.Definition).Length, 0, "zero feature definition");
        ExpectEqual(map.OriginalToVirtualSpans(Range(10, 13), Feature.Hover).Length, 0, "zero feature spans");

        ExpectEqual(MarshalText(map), "[[0,3,10,3,0,0]]", "zero feature JSON");
        var decoded = SpanMap.Unmarshal(map.Marshal());
        ExpectEqual(decoded.Segments()![0].Features, Feature.None, "zero feature round trip");

        var legacy = SpanMap.Unmarshal(Utf8("[[0,3,10,3,0]]"));
        ExpectEqual(legacy.Segments()![0].Features, Feature.All, "legacy tuple defaults to all features");
        ExpectEqual(
            legacy.OriginalToVirtualPositions((TextPos)11, Feature.Hover).Length,
            1,
            "legacy tuple participates in hover");
    }

    private static void TestFeatureParticipationOriginalAndVirtual()
    {
        var map = SpanMap.New(
        [
            new Segment
            {
                VirtualStart = (TextPos)0,
                VirtualEnd = (TextPos)3,
                OriginalStart = (TextPos)10,
                OriginalEnd = (TextPos)13,
                Kind = Kind.Verbatim,
                Features = Feature.Hover,
            },
            new Segment
            {
                VirtualStart = (TextPos)3,
                VirtualEnd = (TextPos)6,
                OriginalStart = (TextPos)20,
                OriginalEnd = (TextPos)23,
                Kind = Kind.Verbatim,
                Features = Feature.Completion,
            },
        ]);

        ExpectEqual(map.OriginalToVirtualPositions((TextPos)11, Feature.Hover).Length, 1, "hover original participation");
        ExpectEqual(map.OriginalToVirtualPositions((TextPos)11, Feature.Completion).Length, 0, "completion original rejection");
        var (mapped, fidelity) = map.VirtualToOriginalSpanForFeature(Range(0, 3), Feature.Hover);
        ExpectEqual(mapped, Range(10, 13), "hover virtual mapping");
        ExpectEqual(fidelity, Fidelity.Exact, "hover virtual fidelity");
        (_, fidelity) = map.VirtualToOriginalSpanForFeature(Range(0, 3), Feature.Completion);
        ExpectEqual(fidelity, Fidelity.None, "completion virtual rejection");

        (mapped, fidelity) = map.VirtualToOriginalSpan(Range(0, 3));
        ExpectEqual(mapped, Range(10, 13), "unfiltered diagnostics mapping");
        ExpectEqual(fidelity, Fidelity.Exact, "unfiltered diagnostics fidelity");
    }

    private static void TestOriginalToVirtualSpanRoundTrip()
    {
        var map = SpanMap.New(
        [
            new Segment
            {
                VirtualStart = (TextPos)0,
                VirtualEnd = (TextPos)10,
                OriginalStart = (TextPos)200,
                OriginalEnd = (TextPos)210,
                Kind = Kind.Verbatim,
                Features = Feature.All,
            },
            new Segment
            {
                VirtualStart = (TextPos)10,
                VirtualEnd = (TextPos)20,
                OriginalStart = (TextPos)100,
                OriginalEnd = (TextPos)110,
                Kind = Kind.Verbatim,
                Features = Feature.All,
            },
        ]);

        foreach (var range in new[] { Range(2, 8), Range(12, 18) })
        {
            var (original, fidelity) = map.VirtualToOriginalSpan(range);
            ExpectEqual(fidelity, Fidelity.Exact, "round trip forward fidelity");
            var back = map.OriginalToVirtualSpans(original, Feature.All);
            ExpectEqual(back.Length, 1, "round trip reverse count");
            ExpectEqual(back[0].Fidelity, Fidelity.Exact, "round trip reverse fidelity");
            ExpectEqual(back[0].Span.Pos, range.Pos, "round trip start");
            ExpectEqual(back[0].Span.End, range.End, "round trip end");
        }
    }

    private static void TestMarshalRoundTrip()
    {
        var original = SpanMap.New(
        [
            new Segment
            {
                VirtualStart = (TextPos)3,
                VirtualEnd = (TextPos)14,
                OriginalStart = (TextPos)60,
                OriginalEnd = (TextPos)71,
                Kind = Kind.Atom,
            },
            new Segment
            {
                VirtualStart = (TextPos)14,
                VirtualEnd = (TextPos)24,
                OriginalStart = (TextPos)71,
                OriginalEnd = (TextPos)81,
                Kind = Kind.Verbatim,
            },
        ]);

        var decoded = SpanMap.Unmarshal(original.Marshal());
        foreach (var range in new[] { Range(1, 2), Range(4, 10), Range(16, 20) })
        {
            var (wantRange, wantFidelity) = original.VirtualToOriginalSpan(range);
            var (gotRange, gotFidelity) = decoded.VirtualToOriginalSpan(range);
            ExpectEqual(gotRange, wantRange, "marshal round trip range");
            ExpectEqual(gotFidelity, wantFidelity, "marshal round trip fidelity");
        }
    }

    private static void TestSegmentTuples()
    {
        SegmentTuple[] tuples =
        [
            new(0, 3, 10, 3, (int)Kind.Verbatim),
            new(3, 2, 20, 4, (int)Kind.Alias, (int)Feature.None),
            new(5, 2, 30, 2, (int)Kind.Atom, (int)(Feature.Hover | Feature.Rename)),
        ];
        var map = SpanMap.FromTuples(tuples);
        ExpectEqual(map.Segments()![0].Features, Feature.All, "default all features");
        ExpectEqual(map.Segments()![1].Features, Feature.None, "explicit none features");
        ExpectEqual(map.Segments()![1].VirtualEnd, (TextPos)5, "tuple virtual end");
        ExpectEqual(map.Segments()![1].OriginalEnd, (TextPos)24, "tuple original end");
        ExpectTuples(map.Tuples(), tuples, "tuple round trip");
        var decoded = SpanMap.Unmarshal(map.Marshal());
        ExpectTuples(decoded.Tuples(), tuples, "encoded tuple round trip");
    }

    private static void TestInvalidSegmentTupleLengths()
    {
        SegmentTuple?[] invalidTuples =
        [
            null,
            new(),
            new(0, 1, 0, 1),
            new(0, 1, 0, 1, 0, 0, 0),
        ];
        foreach (var tuple in invalidTuples)
        {
            SegmentTuple?[] tuples = [new(0, 1, 0, 1, 0), tuple];
            ExpectThrows<FormatException>(
                () => SpanMap.FromTuples(tuples),
                "span map segment 1: expected 5 or 6 values",
                "invalid tuple length");
        }

        foreach (var tuples in new SegmentTuple?[]?[] { null, [] })
        {
            var map = SpanMap.FromTuples(tuples);
            ExpectEqual(map.Segments()?.Length ?? 0, 0, "empty tuple input");
            Expect(map.Segments() is not null, "tuple decoding allocates an empty segment slice");
            ExpectEqual(MarshalText(map), "[]", "empty tuple JSON");
        }

        var decodedNull = SpanMap.Unmarshal(Utf8("null"));
        Expect(decodedNull.Segments() is { Length: 0 }, "null JSON decodes to allocated empty segments");
    }

    private static void TestValidate()
    {
        const string transformed = "const greeting = 1;\n";
        const string original = "<x>const greeting = 1;\n</x>";
        const int scriptStart = 3;
        byte[] virtualBytes = Utf8(transformed);
        byte[] originalBytes = Utf8(original);

        Segment[] validVerbatim =
        [
            new Segment
            {
                VirtualStart = (TextPos)0,
                VirtualEnd = (TextPos)transformed.Length,
                OriginalStart = (TextPos)scriptStart,
                OriginalEnd = (TextPos)(scriptStart + transformed.Length),
                Kind = Kind.Verbatim,
            },
        ];
        Expect(SpanMap.New(validVerbatim).Validate(virtualBytes, originalBytes) is null, "valid verbatim");
        Expect(SpanMap.New(null).Validate(virtualBytes, originalBytes) is null, "empty valid");

        Segment[] utf8Verbatim =
        [
            new Segment
            {
                VirtualStart = (TextPos)0,
                VirtualEnd = (TextPos)3,
                OriginalStart = (TextPos)2,
                OriginalEnd = (TextPos)5,
                Kind = Kind.Verbatim,
            },
        ];
        Expect(
            SpanMap.New(utf8Verbatim).Validate(Utf8("abc"), Utf8("\u00E9abc")) is null,
            "verbatim text comparison uses UTF-8 byte offsets");

        Segment[] gap =
        [
            new Segment
            {
                VirtualStart = (TextPos)3,
                VirtualEnd = (TextPos)transformed.Length,
                OriginalStart = (TextPos)0,
                OriginalEnd = (TextPos)0,
                Kind = Kind.Atom,
            },
        ];
        Expect(SpanMap.New(gap).Validate(virtualBytes, originalBytes) is null, "gap allowed");

        Segment[] overlap =
        [
            new Segment
            {
                VirtualStart = (TextPos)0,
                VirtualEnd = (TextPos)10,
                OriginalStart = (TextPos)0,
                OriginalEnd = (TextPos)0,
                Kind = Kind.Atom,
            },
            new Segment
            {
                VirtualStart = (TextPos)5,
                VirtualEnd = (TextPos)transformed.Length,
                OriginalStart = (TextPos)0,
                OriginalEnd = (TextPos)0,
                Kind = Kind.Atom,
            },
        ];
        ExpectEqual(
            SpanMap.New(overlap).Validate(virtualBytes, originalBytes)?.Kind,
            MappingErrorKind.Overlap,
            "overlap category");

        Segment[] outOfBounds =
        [
            new Segment
            {
                VirtualStart = (TextPos)0,
                VirtualEnd = (TextPos)transformed.Length,
                OriginalStart = (TextPos)0,
                OriginalEnd = (TextPos)(original.Length + 10),
                Kind = Kind.Atom,
            },
        ];
        ExpectEqual(
            SpanMap.New(outOfBounds).Validate(virtualBytes, originalBytes)?.Kind,
            MappingErrorKind.OutOfBounds,
            "out of bounds category");

        Segment[] mismatch =
        [
            new Segment
            {
                VirtualStart = (TextPos)0,
                VirtualEnd = (TextPos)transformed.Length,
                OriginalStart = (TextPos)0,
                OriginalEnd = (TextPos)transformed.Length,
                Kind = Kind.Verbatim,
            },
        ];
        ExpectEqual(
            SpanMap.New(mismatch).Validate(virtualBytes, originalBytes)?.Kind,
            MappingErrorKind.VerbatimMismatch,
            "verbatim mismatch category");

        Segment[] unknownKind =
        [
            new Segment
            {
                VirtualStart = (TextPos)0,
                VirtualEnd = (TextPos)1,
                OriginalStart = (TextPos)0,
                OriginalEnd = (TextPos)1,
                Kind = (Kind)3,
            },
        ];
        ExpectEqual(
            SpanMap.New(unknownKind).Validate(virtualBytes, originalBytes)?.Kind,
            MappingErrorKind.Kind,
            "unknown kind category");
    }

    private static void TestValidateOriginalOverlapAndFeatures()
    {
        byte[] virtualBytes = Utf8("abcabc");
        byte[] originalBytes = Utf8("abcdef");

        Segment[] identicalDuplicate =
        [
            new Segment
            {
                VirtualStart = (TextPos)0,
                VirtualEnd = (TextPos)3,
                OriginalStart = (TextPos)0,
                OriginalEnd = (TextPos)3,
                Kind = Kind.Verbatim,
                Features = Feature.Definition,
            },
            new Segment
            {
                VirtualStart = (TextPos)3,
                VirtualEnd = (TextPos)6,
                OriginalStart = (TextPos)0,
                OriginalEnd = (TextPos)3,
                Kind = Kind.Verbatim,
                Features = Feature.Hover,
            },
        ];
        Expect(SpanMap.New(identicalDuplicate).Validate(virtualBytes, originalBytes) is null, "identical duplicate group");

        Segment[] partialOverlap =
        [
            new Segment
            {
                VirtualStart = (TextPos)0,
                VirtualEnd = (TextPos)3,
                OriginalStart = (TextPos)0,
                OriginalEnd = (TextPos)3,
                Kind = Kind.Atom,
            },
            new Segment
            {
                VirtualStart = (TextPos)3,
                VirtualEnd = (TextPos)6,
                OriginalStart = (TextPos)2,
                OriginalEnd = (TextPos)5,
                Kind = Kind.Atom,
            },
        ];
        Expect(SpanMap.New(partialOverlap).Validate(virtualBytes, originalBytes) is null, "partial original overlap");

        Segment[] nestedOverlap =
        [
            new Segment
            {
                VirtualStart = (TextPos)0,
                VirtualEnd = (TextPos)5,
                OriginalStart = (TextPos)0,
                OriginalEnd = (TextPos)5,
                Kind = Kind.Atom,
            },
            new Segment
            {
                VirtualStart = (TextPos)5,
                VirtualEnd = (TextPos)6,
                OriginalStart = (TextPos)1,
                OriginalEnd = (TextPos)4,
                Kind = Kind.Atom,
            },
        ];
        Expect(SpanMap.New(nestedOverlap).Validate(virtualBytes, originalBytes) is null, "nested original overlap");

        Segment[] duplicateWithoutFeatures =
        [
            new Segment
            {
                VirtualStart = (TextPos)0,
                VirtualEnd = (TextPos)3,
                OriginalStart = (TextPos)0,
                OriginalEnd = (TextPos)3,
                Kind = Kind.Atom,
            },
            new Segment
            {
                VirtualStart = (TextPos)3,
                VirtualEnd = (TextPos)6,
                OriginalStart = (TextPos)0,
                OriginalEnd = (TextPos)3,
                Kind = Kind.Atom,
                Features = Feature.Definition,
            },
        ];
        Expect(
            SpanMap.New(duplicateWithoutFeatures).Validate(virtualBytes, originalBytes) is null,
            "duplicate without explicit features");

        Segment[] sharedFeature =
        [
            new Segment
            {
                VirtualStart = (TextPos)0,
                VirtualEnd = (TextPos)3,
                OriginalStart = (TextPos)0,
                OriginalEnd = (TextPos)3,
                Kind = Kind.Atom,
                Features = Feature.Hover,
            },
            new Segment
            {
                VirtualStart = (TextPos)3,
                VirtualEnd = (TextPos)6,
                OriginalStart = (TextPos)0,
                OriginalEnd = (TextPos)3,
                Kind = Kind.Atom,
                Features = Feature.Hover | Feature.Definition,
            },
        ];
        Expect(SpanMap.New(sharedFeature).Validate(virtualBytes, originalBytes) is null, "shared feature members");

        Segment[] soleCover =
        [
            new Segment
            {
                VirtualStart = (TextPos)0,
                VirtualEnd = (TextPos)3,
                OriginalStart = (TextPos)0,
                OriginalEnd = (TextPos)3,
                Kind = Kind.Atom,
                Features = Feature.Definition,
            },
        ];
        Expect(SpanMap.New(soleCover).Validate(virtualBytes, originalBytes) is null, "features on sole cover");

        Segment[] unknownFeature =
        [
            new Segment
            {
                VirtualStart = (TextPos)0,
                VirtualEnd = (TextPos)3,
                OriginalStart = (TextPos)0,
                OriginalEnd = (TextPos)3,
                Kind = Kind.Atom,
                Features = (Feature)(1 << 22),
            },
        ];
        ExpectEqual(
            SpanMap.New(unknownFeature).Validate(virtualBytes, originalBytes)?.Kind,
            MappingErrorKind.Feature,
            "unknown feature category");
    }

    private static void TestValidateNilIsValid()
    {
        SpanMap? map = null;
        Expect(map.Validate(Utf8("abc"), Utf8("abc")) is null, "nil map validation");
    }
}
