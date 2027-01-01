// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/lsp/lsproto, tsc/internal/ls/lsconv, tsc/internal/ls/format.go,
// and tsc/internal/fourslash/fourslash.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: standalone verification of protocol values and converter differentials.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Lsp.Protocol;
using TypeScriptCS.SpanMap;
using TypeScriptCS.TsPath;
using Range = TypeScriptCS.Lsp.Protocol.Range;
using SpanKind = TypeScriptCS.SpanMap.Kind;
using SpanMapType = TypeScriptCS.SpanMap.SpanMap;

namespace TypeScriptCS.Verify.LSPProtocol;

internal static class Program
{
    private const string RequiredGoVersion = "go1.27.4";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private static int Main(string[] args)
    {
        try
        {
            string repositoryRoot = FindRepositoryRoot();
            string upstreamInternal = ResolveUpstreamInternal(repositoryRoot, ParseUpstreamArgument(args));
            var checks = new Checks();

            VerifyProtocolValues(checks);
            VerifyLineMap(checks);
            VerifyCoordinateConversions(checks);
            VerifyTextEditConversions(checks);
            VerifySourceFileProjections(checks);
            int differentialChecks = VerifyAgainstGo(repositoryRoot, upstreamInternal, checks);

            Console.WriteLine(
                $"Verified {checks.Count} LSP protocol checks, including {differentialChecks} real Go differential fields, with {RequiredGoVersion}.");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static string? ParseUpstreamArgument(string[] args)
    {
        if (args.Length == 0)
        {
            return null;
        }

        if (args.Length == 2 && args[0] == "--upstream")
        {
            return args[1];
        }

        throw new ArgumentException("Usage: LSPProtocolVerifier [--upstream <internal-directory>]");
    }

    private static string FindRepositoryRoot()
    {
        string[] starts = [Directory.GetCurrentDirectory(), AppContext.BaseDirectory];
        foreach (string start in starts)
        {
            for (DirectoryInfo? directory = new(start); directory is not null; directory = directory.Parent)
            {
                if (File.Exists(Path.Combine(directory.FullName, "TypeScriptCS.slnx")) &&
                    Directory.Exists(Path.Combine(directory.FullName, "eng", "verify", "lspprotocol")))
                {
                    return directory.FullName;
                }
            }
        }

        throw new DirectoryNotFoundException("Could not locate the TypeScriptCS repository root.");
    }

    private static string ResolveUpstreamInternal(string repositoryRoot, string? requested)
    {
        string configured = requested
            ?? Environment.GetEnvironmentVariable("UPSTREAM_TSC_ROOT")
            ?? Path.Combine(repositoryRoot, ".reference", "TypeScript", "tsc", "internal");
        string candidate = Path.GetFullPath(configured);
        if (!File.Exists(Path.Combine(candidate, "lsp", "lsproto", "lsp_generated.go")) &&
            File.Exists(Path.Combine(candidate, "internal", "lsp", "lsproto", "lsp_generated.go")))
        {
            candidate = Path.Combine(candidate, "internal");
        }

        string[] required =
        [
            Path.Combine(candidate, "lsp", "lsproto", "lsp_generated.go"),
            Path.Combine(candidate, "lsp", "lsproto", "util.go"),
            Path.Combine(candidate, "ls", "lsconv", "linemap.go"),
            Path.Combine(candidate, "ls", "lsconv", "converters.go"),
        ];
        if (required.Any(path => !File.Exists(path)))
        {
            throw new DirectoryNotFoundException(
                "Upstream internal directory must contain lsp/lsproto and ls/lsconv Go sources: " + candidate);
        }

        return candidate;
    }

    private static void VerifyProtocolValues(Checks checks)
    {
        var zero = new Position(0, 0);
        var maxCharacter = new Position(0, uint.MaxValue);
        var maxLine = new Position(uint.MaxValue, 0);
        checks.Equal(-1, zero.Compare(maxCharacter), "position character unsigned order");
        checks.Equal(1, maxCharacter.Compare(zero), "position reverse unsigned order");
        checks.Equal(-1, maxCharacter.Compare(maxLine), "position line precedes character");
        checks.Equal(0, new Position(12, 34).Compare(new Position(12, 34)), "position equality");
        checks.Equal(-1, ProtocolUtil.ComparePositions(zero, maxCharacter), "ComparePositions helper");

        var rangeA = new Range(new Position(0, 2), new Position(1, 0));
        var rangeB = new Range(new Position(0, 2), new Position(1, 4));
        var rangeC = new Range(new Position(1, 0), new Position(0, 0));
        checks.Equal(-1, rangeA.Compare(rangeB), "range end order");
        checks.Equal(-1, rangeA.Compare(rangeC), "range start order");
        checks.Equal(-1, ProtocolUtil.CompareRanges(rangeA, rangeB), "CompareRanges helper");
        checks.Equal(0, rangeA.Compare(new Range(new Position(0, 2), new Position(1, 0))), "range equality");

        var privateUse = new TextEdit(rangeA, "\uE000");
        var supplementary = new TextEdit(rangeA, "\U00010000");
        checks.Equal(-1, privateUse.Compare(supplementary), "TextEdit compares Go UTF-8 byte order");
        checks.Equal(1, new TextEdit(rangeA, "ab").Compare(new TextEdit(rangeA, "a")), "TextEdit common prefix order");
        checks.Equal(1, new TextEdit(rangeB, "a").Compare(new TextEdit(rangeA, "z")), "TextEdit range precedes text");

        checks.Equal("utf-8", PositionEncodingKind.UTF8.Value, "UTF-8 encoding kind");
        checks.Equal("utf-16", PositionEncodingKind.UTF16.Value, "UTF-16 encoding kind");
        checks.Equal("utf-32", PositionEncodingKind.UTF32.Value, "UTF-32 encoding kind");
        checks.True(PositionEncodingKind.UTF16 == new PositionEncodingKind("utf-16"), "encoding kind equality");
        checks.Equal(string.Empty, default(PositionEncodingKind).Value, "default encoding kind");
    }

    private static void VerifyLineMap(Checks checks)
    {
        LSPLineMap empty = LSPLineMap.ComputeLSPLineStarts(string.Empty);
        checks.SequenceEqual([0], empty.LineStarts.Select(static value => value.Value), "empty line starts");
        checks.True(empty.AsciiOnly, "empty text is ASCII");

        LSPLineMap ascii = LSPLineMap.ComputeLSPLineStarts("a\r\nb\rc\nd");
        checks.SequenceEqual([0, 3, 5, 7], ascii.LineStarts.Select(static value => value.Value), "ASCII LSP line starts");
        checks.True(ascii.AsciiOnly, "ASCII flag");

        LSPLineMap trailing = LSPLineMap.ComputeLSPLineStarts("abc\n");
        checks.SequenceEqual([0, 4], trailing.LineStarts.Select(static value => value.Value), "trailing LF line start");
        checks.Equal(1, trailing.ComputeIndexOfLineStart((TextPos)4), "line start index exact");
        checks.Equal(1, trailing.ComputeIndexOfLineStart((TextPos)9), "line start index after end");

        LSPLineMap unicodeSeparators = LSPLineMap.ComputeLSPLineStarts("a\u2028b\u2029c\r\nd\re\nf");
        checks.SequenceEqual(
            [0, 11, 13, 15],
            unicodeSeparators.LineStarts.Select(static value => value.Value),
            "only CR LF CRLF are LSP breaks");
        checks.True(!unicodeSeparators.AsciiOnly, "Unicode separator is non-ASCII");
        checks.SequenceEqual(
            [0, 0, 0, 0, 1, 1, 2, 2, 3, 3],
            Enumerable.Range(-1, 10).Select(offset => ascii.ComputeIndexOfLineStart((TextPos)offset)),
            "line start binary search");
    }

    private static void VerifyCoordinateConversions(Checks checks)
    {
        const string text = "a😀b\r\n中c\n";
        LSPLineMap lineMap = LSPLineMap.ComputeLSPLineStarts(text);
        checks.SequenceEqual([0, 8, 13], lineMap.LineStarts.Select(static value => value.Value), "mixed line starts");
        checks.True(!lineMap.AsciiOnly, "mixed text is non-ASCII");

        Converters utf16 = NewSingleLineMapConverters(PositionEncodingKind.UTF16, lineMap);
        var script = new TestScript(text, text, null);
        checks.PositionEqual(new Position(0, 0), utf16.ToLSPPosition(script, (TextPos)0).Position, "UTF-16 offset 0");
        checks.PositionEqual(new Position(0, 2), utf16.ToLSPPosition(script, (TextPos)2).Position, "UTF-16 partial rune offset");
        checks.PositionEqual(new Position(0, 4), utf16.ToLSPPosition(script, (TextPos)4).Position, "UTF-16 final partial rune byte");
        checks.PositionEqual(new Position(0, 3), utf16.ToLSPPosition(script, (TextPos)5).Position, "UTF-16 completed emoji");
        checks.PositionEqual(new Position(1, 0), utf16.ToLSPPosition(script, (TextPos)8).Position, "UTF-16 line start after CRLF");
        checks.PositionEqual(new Position(2, 0), utf16.ToLSPPosition(script, (TextPos)13).Position, "UTF-16 after final LF");
        checks.PositionEqual(new Position(0, 0), utf16.ToLSPPosition(script, (TextPos)(-99)).Position, "UTF-16 negative clamp");

        checks.Equal((TextPos)0, utf16.FromLSPPosition(script, new Position(0, 0), Feature.All)[0].Position, "UTF-16 char 0");
        checks.Equal((TextPos)1, utf16.FromLSPPosition(script, new Position(0, 2), Feature.All)[0].Position, "UTF-16 snaps middle surrogate to rune start");
        checks.Equal((TextPos)5, utf16.FromLSPPosition(script, new Position(0, 3), Feature.All)[0].Position, "UTF-16 char after emoji");
        checks.Equal((TextPos)8, utf16.FromLSPPosition(script, new Position(0, 6), Feature.All)[0].Position, "UTF-16 CRLF line end");
        checks.Equal((TextPos)8, utf16.FromLSPPosition(script, new Position(0, 99), Feature.All)[0].Position, "UTF-16 character clamp");
        checks.Equal((TextPos)13, utf16.FromLSPPosition(script, new Position(20, 0), Feature.All)[0].Position, "UTF-16 line clamp");
        checks.Equal((TextPos)0, utf16.FromLSPPosition(script, new Position(0, uint.MaxValue), Feature.All)[0].Position, "UTF-16 high-bit character wraps to int32");
        checks.Throws<IndexOutOfRangeException>(
            () => utf16.FromLSPPosition(script, new Position(uint.MaxValue, 0), Feature.All),
            "UTF-16 high-bit line preserves upstream int32 wrap and index failure");

        Converters utf8 = NewSingleLineMapConverters(PositionEncodingKind.UTF8, lineMap);
        checks.PositionEqual(new Position(0, 2), utf8.ToLSPPosition(script, (TextPos)2).Position, "UTF-8 byte character");
        checks.Equal((TextPos)2, utf8.FromLSPPosition(script, new Position(0, 2), Feature.All)[0].Position, "UTF-8 middle of rune byte");
        checks.Equal((TextPos)8, utf8.FromLSPPosition(script, new Position(0, 8), Feature.All)[0].Position, "UTF-8 line end clamp");
        checks.Equal((TextPos)0, utf8.FromLSPPosition(script, new Position(0, uint.MaxValue), Feature.All)[0].Position, "UTF-8 high-bit character wraps to int32");
        checks.Throws<IndexOutOfRangeException>(
            () => utf8.FromLSPPosition(script, new Position(uint.MaxValue, 0), Feature.All),
            "UTF-8 high-bit line preserves upstream int32 wrap and index failure");

        Converters unknown = NewSingleLineMapConverters(new PositionEncodingKind("utf-32"), lineMap);
        checks.PositionEqual(
            utf16.ToLSPPosition(script, (TextPos)8).Position,
            unknown.ToLSPPosition(script, (TextPos)8).Position,
            "non-UTF-8 encodings use the upstream UTF-16 branch");

        LSPLineMap asciiMap = LSPLineMap.ComputeLSPLineStarts("abc\r\ndef");
        var asciiScript = new TestScript("abc\r\ndef", "abc\r\ndef", null);
        Converters asciiUtf16 = NewSingleLineMapConverters(PositionEncodingKind.UTF16, asciiMap);
        checks.PositionEqual(new Position(1, 2), asciiUtf16.ToLSPPosition(asciiScript, (TextPos)7).Position, "ASCII UTF-16 offset");
        checks.Equal((TextPos)7, asciiUtf16.FromLSPPosition(asciiScript, new Position(1, 2), Feature.All)[0].Position, "ASCII UTF-16 reverse");
    }

    private static void VerifyTextEditConversions(Checks checks)
    {
        const string text = "const α = '😀';\r\nconst β = 2;\rconst γ = 3;\nconst δ = 4;\r\n";
        LSPLineMap lineMap = LSPLineMap.ComputeLSPLineStarts(text);
        var script = new TestScript(text, text, null);
        Converters converters = NewSingleLineMapConverters(PositionEncodingKind.UTF16, lineMap);

        (int alphaPos, int alphaEnd) = FindUtf8Range(text, "α");
        (int betaPos, int betaEnd) = FindUtf8Range(text, "β");
        (int gammaPos, int gammaEnd) = FindUtf8Range(text, "γ");
        (int deltaPos, int deltaEnd) = FindUtf8Range(text, "δ");
        (int emojiPos, int emojiEnd) = FindUtf8Range(text, "😀");
        (int crlfPos, int crlfEnd) = FindUtf8Range(text, "\r\n");

        var changes = new List<TextChange>
        {
            new(new TextRange(alphaPos, alphaEnd), "alpha"),
            new(new TextRange(emojiPos, emojiEnd), "😃"),
            new(new TextRange(crlfPos, crlfEnd), "\n"),
            new(new TextRange(betaPos, betaEnd), "beta"),
            new(new TextRange(gammaPos, gammaEnd), "gamma"),
            new(new TextRange(deltaPos, deltaEnd), "delta"),
        };
        // The CRLF occurrence precedes beta, so keep changes in byte order for bulk application.
        changes = changes.OrderBy(static change => change.Pos).ToList();

        TextEdit[]? edits = converters.ToLSProtoTextEdits(script, changes);
        checks.True(edits is not null, "exact text changes produce protocol edits");
        checks.Equal(changes.Count, edits!.Length, "text edit count");

        var roundTrip = new List<TextChange>(edits.Length);
        for (int i = 0; i < edits.Length; i++)
        {
            checks.Equal(changes[i].NewText, edits[i].NewText, "text edit new text preserved");
            TextChange change = converters.FromLSPTextEdit(script, edits[i]);
            checks.Equal(changes[i], change, $"text edit reverse conversion {i}");
            roundTrip.Add(change);
        }

        const string expected = "const alpha = '😃';\nconst beta = 2;\rconst gamma = 3;\nconst delta = 4;\r\n";
        checks.Equal(expected, TextChange.ApplyBulkEdits(text, changes), "source changes apply across real line endings");
        checks.Equal(expected, TextChange.ApplyBulkEdits(text, roundTrip), "round-tripped edits apply across real line endings");

        checks.True(converters.ToLSProtoTextEdits(script, null) is { Length: 0 }, "nil changes yield non-null empty edits");
        checks.True(converters.ToLSProtoTextEdits(script, Array.Empty<TextChange>()) is { Length: 0 }, "empty changes yield empty edits");
    }

    private static void VerifySourceFileProjections(Checks checks)
    {
        const string original = "x";
        LSPLineMap originalLineMap = LSPLineMap.ComputeLSPLineStarts(original);
        Converters converters = Converters.NewConverters(PositionEncodingKind.UTF16, _ => originalLineMap);
        var factory = new NodeFactory();

        SourceFile canonical = factory.NewSourceFile(
            new SourceFileParseOptions { FileName = new RootedFilePath("/component.vue") },
            " x",
            null,
            null).AsSourceFile();
        SourceFile supplemental = factory.NewSourceFile(
            new SourceFileParseOptions { FileName = new RootedFilePath("/component.vue::supplemental") },
            "  x",
            null,
            null).AsSourceFile();

        canonical.SetContentMapperInfo(new ContentMapperSourceFileInfo
        {
            OriginalText = original,
            ContentMapper = "mapper",
            SpanMap = SpanMapType.New(
            [
                new Segment
                {
                    VirtualStart = (TextPos)1,
                    VirtualEnd = (TextPos)2,
                    OriginalStart = (TextPos)0,
                    OriginalEnd = (TextPos)1,
                    Kind = SpanKind.Verbatim,
                    Features = Feature.Hover,
                },
            ]),
            SupplementalSourceFiles = [supplemental],
        });
        supplemental.SetContentMapperInfo(new ContentMapperSourceFileInfo
        {
            OriginalText = original,
            ContentMapper = "mapper",
            SpanMap = SpanMapType.New(
            [
                new Segment
                {
                    VirtualStart = (TextPos)2,
                    VirtualEnd = (TextPos)3,
                    OriginalStart = (TextPos)0,
                    OriginalEnd = (TextPos)1,
                    Kind = SpanKind.Verbatim,
                    Features = Feature.Hover,
                },
            ]),
            CanonicalSourceFile = canonical,
        });

        MappedPosition<SourceFile>[] positions = converters.FromLSPPositionForSourceFile(
            canonical,
            new Position(0, 0),
            Feature.Hover);
        checks.Equal(2, positions.Length, "supplemental position projection count");
        checks.True(ReferenceEquals(canonical, positions[0].Script), "canonical position preserves identity");
        checks.True(ReferenceEquals(supplemental, positions[1].Script), "supplemental position preserves identity");
        checks.Equal((TextPos)1, positions[0].Position, "canonical projected position");
        checks.Equal((TextPos)2, positions[1].Position, "supplemental projected position");
        checks.Equal(Fidelity.Exact, positions[0].Fidelity, "canonical position fidelity");
        checks.Equal(Fidelity.Exact, positions[1].Fidelity, "supplemental position fidelity");
        checks.Equal(
            0,
            converters.FromLSPPositionForSourceFile(canonical, new Position(0, 0), Feature.Completion).Length,
            "feature filter removes nonparticipating projections");

        var lspRange = new Range(new Position(0, 0), new Position(0, 1));
        MappedSpan<SourceFile>[] spans = converters.FromLSPRangeForSourceFile(canonical, lspRange, Feature.Hover);
        checks.Equal(2, spans.Length, "supplemental span projection count");
        checks.True(ReferenceEquals(canonical, spans[0].Script), "canonical span preserves identity");
        checks.True(ReferenceEquals(supplemental, spans[1].Script), "supplemental span preserves identity");
        checks.Equal(new TextRange(1, 2), spans[0].Span, "canonical projected span");
        checks.Equal(new TextRange(2, 3), spans[1].Span, "supplemental projected span");

        MappedSpan<SourceFile>[] intersecting = converters.FromLSPRangeIntersectingForSourceFile(
            canonical,
            lspRange,
            Feature.Hover);
        checks.Equal(2, intersecting.Length, "intersecting projection count");
        checks.True(ReferenceEquals(supplemental, intersecting[1].Script), "intersecting supplemental identity");
        checks.Equal(new TextRange(2, 3), intersecting[1].Span, "intersecting supplemental span");

        (Range mappedRange, Fidelity rangeFidelity) = converters.ToLSPRange(canonical, new TextRange(1, 2));
        checks.Equal(lspRange, mappedRange, "virtual range maps to original LSP range");
        checks.Equal(Fidelity.Exact, rangeFidelity, "virtual range map fidelity");
        (Position mappedPosition, Fidelity positionFidelity) = converters.ToLSPPosition(canonical, (TextPos)1);
        checks.PositionEqual(new Position(0, 0), mappedPosition, "virtual position maps to original LSP position");
        checks.Equal(Fidelity.Exact, positionFidelity, "virtual position map fidelity");
        checks.Equal(new TextRange(0, 1), converters.FromLSPRangeToOriginal(canonical, lspRange), "LSP range to original offsets");

        checks.Equal(0, converters.ToLSProtoTextEdits(canonical, [new TextChange(new TextRange(0, 1), "y")])?.Length ?? 0, "non-exact edits produce null");
        TextEdit[]? exactEdits = converters.ToLSProtoTextEdits(canonical, [new TextChange(new TextRange(1, 2), "y")]);
        checks.True(exactEdits is { Length: 1 }, "exact mapped edit succeeds");
        checks.Equal(lspRange, exactEdits![0].Range, "mapped edit range in original coordinates");
        TextChange reverse = converters.FromLSPTextEdit(canonical, exactEdits[0]);
        checks.Equal(new TextRange(1, 2), reverse.TextRange, "canonical edit maps to canonical projection");

        SourceFile failedMapper = factory.NewSourceFile(
            new SourceFileParseOptions { FileName = new RootedFilePath("/component.box") },
            string.Empty,
            null,
            null).AsSourceFile();
        failedMapper.SetContentMapperInfo(new ContentMapperSourceFileInfo
        {
            OriginalText = "é\nhover here\n",
            ContentMapper = "mapper",
        });
        LSPLineMap failedLineMap = LSPLineMap.ComputeLSPLineStarts("é\nhover here\n");
        Converters failedConverters = Converters.NewConverters(PositionEncodingKind.UTF16, _ => failedLineMap);
        MappedPosition<SourceFile>[] failedPositions = failedConverters.FromLSPPositionForSourceFile(
            failedMapper,
            new Position(1, 2),
            Feature.Hover);
        checks.Equal(1, failedPositions.Length, "failed mapper position count");
        checks.Equal((TextPos)0, failedPositions[0].Position, "failed mapper clamps position to empty virtual text");
        MappedSpan<SourceFile>[] failedSpans = failedConverters.FromLSPRangeIntersectingForSourceFile(
            failedMapper,
            new Range(new Position(1, 0), new Position(1, 5)),
            Feature.InlayHints);
        checks.Equal(1, failedSpans.Length, "failed mapper range count");
        checks.Equal(new TextRange(0, 0), failedSpans[0].Span, "failed mapper clamps range to empty virtual text");
    }

    private static int VerifyAgainstGo(string repositoryRoot, string upstreamInternal, Checks checks)
    {
        List<OracleCaseRequest> requests = BuildDifferentialRequests();
        OracleResponse[] local = requests.Select(BuildResponse).ToArray();
        OracleEnvelope oracle = RunOracle(repositoryRoot, upstreamInternal, requests);
        if (!oracle.GoVersion.StartsWith(RequiredGoVersion, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Go oracle ran with {oracle.GoVersion}; expected {RequiredGoVersion}.");
        }

        if (oracle.Results.Length != local.Length)
        {
            throw new InvalidOperationException(
                $"Go oracle returned {oracle.Results.Length} results for {local.Length} requests.");
        }

        int count = 0;
        for (int i = 0; i < local.Length; i++)
        {
            if (local[i].Panicked || oracle.Results[i].Panicked)
            {
                checks.True(
                    local[i].Panicked && oracle.Results[i].Panicked,
                    $"Go differential panic agreement for '{requests[i].Name}' (C# {local[i].Panicked}, Go {oracle.Results[i].Panicked})");
                count++;
                continue;
            }

            string localJson = JsonSerializer.Serialize(local[i], JsonOptions);
            string oracleJson = JsonSerializer.Serialize(oracle.Results[i], JsonOptions);
            JsonNode? localNode = JsonNode.Parse(localJson);
            JsonNode? oracleNode = JsonNode.Parse(oracleJson);
            if (!JsonNode.DeepEquals(localNode, oracleNode))
            {
                throw new InvalidOperationException(
                    $"Go differential mismatch for '{requests[i].Name}'.{Environment.NewLine}" +
                    $"C#: {Truncate(localJson)}{Environment.NewLine}Go: {Truncate(oracleJson)}");
            }

            OracleResponse result = local[i];
            count += result.LineStarts.Length
                + result.LineIndexes.Length
                + result.ToPositions.Length
                + result.FromPositions.Length
                + result.ToRanges.Length
                + result.FromRanges.Length
                + result.FromRangesToOriginal.Length
                + (result.TextEdits?.Length ?? 1)
                + result.ReverseEdits.Length;
        }

        checks.Add(count);
        return count;
    }

    private static List<OracleCaseRequest> BuildDifferentialRequests()
    {
        string[] texts =
        [
            "",
            "hello\nworld",
            "hello\r\nworld\r\n!",
            "a\rb\rc",
            "abc\n",
            "ab\u2014cd\nef",
            "α\nβ\nγδε\nzz",
            "x\U0001F600y\nz",
            "ab\U0001F600\ncd\U0001F60A",
            "\U0001F600\U0001F601\U0001F602",
            "α — \U0001F600\r\nβ\nγ\r",
            "  \tαβ\n\t\U0001F600  end\n",
            "\U0001F468\u200D\U0001F4BB\nnext",
            "\n\n\r\n\r",
            "a\u2028b\u2029c\r\nd\re\nf",
            "中𠀀é\r\n末😀",
            "e\u0301x\n👨‍👩‍👧‍👦y",
            "const α = '😀';\r\nconst β = 2;\rconst γ = 3;\nconst δ = 4;\r\n",
        ];

        var requests = new List<OracleCaseRequest>();
        for (int index = 0; index < texts.Length; index++)
        {
            string text = texts[index];
            string[] encodings = index is 10 or 14 or 17
                ? ["utf-16", "utf-8", "utf-32", "custom-encoding"]
                : ["utf-16", "utf-8"];
            foreach (string encoding in encodings)
            {
                OracleCaseRequest request = CreateCaseRequest($"text-{index:00}-{encoding}", text, encoding);
                requests.Add(request);
            }
        }

        const string original = "α\nconst x = '😀';\r\nω";
        const string prefix = "/*mapped*/";
        string virtualText = prefix + original;
        int originalLength = Encoding.UTF8.GetByteCount(original);
        int prefixLength = Encoding.UTF8.GetByteCount(prefix);
        var mapped = new MappedInput
        {
            OriginalText = original,
            VirtualText = virtualText,
            Segments =
            [
                new SegmentInput
                {
                    VirtualStart = prefixLength,
                    VirtualEnd = prefixLength + originalLength,
                    OriginalStart = 0,
                    OriginalEnd = originalLength,
                    Kind = 0,
                    Features = (int)Feature.All,
                },
            ],
        };

        OracleCaseRequest mappedExact = CreateCaseRequest("mapped-exact", virtualText, "utf-16");
        mappedExact.Mapped = mapped;
        mappedExact.Changes = [new ChangeInput { Pos = prefixLength, End = prefixLength + 2, NewText = "z" }];
        requests.Add(mappedExact);

        OracleCaseRequest mappedNonexact = CreateCaseRequest("mapped-nonexact", virtualText, "utf-16");
        mappedNonexact.Mapped = mapped;
        mappedNonexact.Changes = [new ChangeInput { Pos = 0, End = 1, NewText = "z" }];
        requests.Add(mappedNonexact);

        foreach (string encoding in new[] { "utf-16", "utf-8" })
        {
            OracleCaseRequest panic = CreateCaseRequest($"int32-line-panic-{encoding}", "a😀b", encoding);
            panic.Positions =
            [
                new PositionInput { Line = uint.MaxValue, Character = 0 },
                new PositionInput { Line = 0x80000000, Character = 1 },
            ];
            requests.Add(panic);
        }

        return requests;
    }

    private static OracleCaseRequest CreateCaseRequest(string name, string text, string encoding)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        LSPLineMap lineMap = LSPLineMap.ComputeLSPLineStarts(text);
        var positions = new List<PositionInput>();
        uint[] characters = [0, 1, 2, 3, 4, 5, 6, 8, 16, 100, 0x7FFFFFFF, 0x80000000, uint.MaxValue];
        for (int line = 0; line <= lineMap.LineStarts.Length + 2; line++)
        {
            foreach (uint character in characters)
            {
                positions.Add(new PositionInput { Line = (uint)line, Character = character });
            }
        }
        var ranges = new List<RangeInput>();
        for (int i = 0; i < positions.Count; i += Math.Max(1, positions.Count / 7))
        {
            PositionInput start = positions[i];
            PositionInput end = positions[(i * 5 + 3) % positions.Count];
            ranges.Add(new RangeInput { Start = Clone(start), End = Clone(end) });
        }
        ranges.Add(new RangeInput { Start = Clone(positions[0]), End = Clone(positions[^1]) });
        ranges.Add(new RangeInput { Start = Clone(positions[^1]), End = Clone(positions[0]) });

        var byteOffsets = Enumerable.Range(-3, bytes.Length + 7).ToArray();
        var toRanges = new List<TextRangeInput>();
        int length = bytes.Length;
        int[] ends = [0, Math.Min(2, length), Math.Min(4, length), length / 2, length, Math.Min(length + 2, length)];
        foreach (int end in ends)
        {
            toRanges.Add(new TextRangeInput { Pos = 0, End = end });
            toRanges.Add(new TextRangeInput { Pos = Math.Min(2, length), End = Math.Max(0, end - 1) });
        }
        toRanges.Add(new TextRangeInput { Pos = length + 3, End = length + 6 });

        var changes = new List<ChangeInput>
        {
            new() { Pos = 0, End = 0, NewText = "prefix" },
            new() { Pos = 0, End = Math.Min(2, length), NewText = "X" },
            new() { Pos = length / 2, End = Math.Min(length / 2 + 3, length), NewText = "替😀" },
            new() { Pos = length, End = length, NewText = "suffix" },
            new() { Pos = Math.Max(0, length - 2), End = length, NewText = "" },
        };
        var edits = new List<EditInput>();
        foreach (RangeInput range in ranges.Take(6))
        {
            edits.Add(new EditInput
            {
                Range = new RangeInput { Start = Clone(range.Start), End = Clone(range.End) },
                NewText = "edit-" + edits.Count.ToString(CultureInfo.InvariantCulture),
            });
        }

        return new OracleCaseRequest
        {
            Name = name,
            Text = text,
            Encoding = encoding,
            ByteOffsets = byteOffsets,
            LineOffsets = Enumerable.Range(-2, length + 6).ToArray(),
            Positions = positions.ToArray(),
            ToRanges = toRanges.ToArray(),
            FromRanges = ranges.ToArray(),
            Changes = changes.ToArray(),
            Edits = edits.ToArray(),
        };
    }

    private static OracleResponse BuildResponse(OracleCaseRequest request)
    {
        try
        {
            return BuildResponseCore(request);
        }
        catch (IndexOutOfRangeException)
        {
            return new OracleResponse { Name = request.Name, Panicked = true };
        }
    }

    private static OracleResponse BuildResponseCore(OracleCaseRequest request)
    {
        string virtualText;
        string originalText;
        SpanMapType? spanMap = null;
        if (request.Mapped is null)
        {
            virtualText = request.Text;
            originalText = request.Text;
        }
        else
        {
            virtualText = request.Mapped.VirtualText;
            originalText = request.Mapped.OriginalText;
            spanMap = SpanMapType.New(request.Mapped.Segments.Select(static segment => new Segment
            {
                VirtualStart = (TextPos)segment.VirtualStart,
                VirtualEnd = (TextPos)segment.VirtualEnd,
                OriginalStart = (TextPos)segment.OriginalStart,
                OriginalEnd = (TextPos)segment.OriginalEnd,
                Kind = (SpanKind)segment.Kind,
                Features = (Feature)segment.Features,
            }));
        }

        var script = new TestScript(virtualText, originalText, spanMap);
        LSPLineMap lineMap = LSPLineMap.ComputeLSPLineStarts(originalText);
        Converters converters = Converters.NewConverters(
            new PositionEncodingKind(request.Encoding),
            _ => lineMap);

        var response = new OracleResponse
        {
            Name = request.Name,
            AsciiOnly = lineMap.AsciiOnly,
            LineStarts = lineMap.LineStarts.Select(static value => value.Value).ToArray(),
            LineIndexes = request.LineOffsets
                .Select(offset => lineMap.ComputeIndexOfLineStart((TextPos)offset))
                .ToArray(),
        };

        response.ToPositions = request.ByteOffsets.Select(offset =>
        {
            (Position position, Fidelity fidelity) = converters.ToLSPPosition(script, (TextPos)offset);
            return new PositionFidelity { Position = ToInput(position), Fidelity = (int)fidelity };
        }).ToArray();

        response.FromPositions = request.Positions.Select(position =>
            converters.FromLSPPosition(script, ToPosition(position), Feature.All)
                .Select(static mapped => new MappedPosition
                {
                    Position = mapped.Position.Value,
                    Fidelity = (int)mapped.Fidelity,
                }).ToArray()).ToArray();

        response.ToRanges = request.ToRanges.Select(textRange =>
        {
            (Range range, Fidelity fidelity) = converters.ToLSPRange(script, new TextRange(textRange.Pos, textRange.End));
            return new RangeFidelity { Range = ToInput(range), Fidelity = (int)fidelity };
        }).ToArray();

        var fromRanges = new List<MappedRange[]>();
        var originals = new List<TextRangeOutput>();
        foreach (RangeInput rangeInput in request.FromRanges)
        {
            Range range = ToRange(rangeInput);
            fromRanges.Add(converters.FromLSPRange(script, range, Feature.All)
                .Select(static mapped => new MappedRange
                {
                    Span = new TextRangeInput { Pos = mapped.Span.Pos, End = mapped.Span.End },
                    Fidelity = (int)mapped.Fidelity,
                }).ToArray());
            TextRange original = converters.FromLSPRangeToOriginal(script, range);
            originals.Add(new TextRangeOutput { Pos = original.Pos, End = original.End });
        }
        response.FromRanges = fromRanges.ToArray();
        response.FromRangesToOriginal = originals.ToArray();

        var changes = request.Changes
            .Select(static change => new TextChange(new TextRange(change.Pos, change.End), change.NewText))
            .ToArray();
        TextEdit[]? edits = converters.ToLSProtoTextEdits(script, changes);
        response.TextEdits = edits?.Select(static edit => new TextEditOutput
        {
            Range = ToInput(edit.Range),
            NewText = edit.NewText,
        }).ToArray();

        response.ReverseEdits = request.Edits.Select(edit =>
        {
            TextChange change = converters.FromLSPTextEdit(script, new TextEdit(ToRange(edit.Range), edit.NewText));
            return new ChangeOutput
            {
                Pos = change.Pos,
                End = change.End,
                NewText = change.NewText,
            };
        }).ToArray();

        return response;
    }

    private static OracleEnvelope RunOracle(
        string repositoryRoot,
        string upstreamInternal,
        List<OracleCaseRequest> requests)
    {
        string tscRoot = Directory.GetParent(upstreamInternal)?.FullName
            ?? throw new DirectoryNotFoundException("Upstream internal directory has no parent tsc root.");
        string runDirectory = Path.Combine(
            repositoryRoot,
            ".scratch",
            "lspprotocol-oracle",
            Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(runDirectory);

        string oracleSource = Path.Combine(repositoryRoot, "eng", "verify", "lspprotocol", "oracle", "main.go");
        File.Copy(oracleSource, Path.Combine(runDirectory, "main.go"));
        string upstreamGoSum = Path.Combine(tscRoot, "go.sum");
        if (File.Exists(upstreamGoSum))
        {
            File.Copy(upstreamGoSum, Path.Combine(runDirectory, "go.sum"));
        }

        string quotedRoot = JsonSerializer.Serialize(tscRoot.Replace('\\', '/'));
        string goMod =
            "module github.com/microsoft/TypeScript/tsc/verify/lspprotocol/oracle\n\n" +
            "go 1.27\n\n" +
            "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
            $"replace github.com/microsoft/TypeScript/tsc => {quotedRoot}\n";
        File.WriteAllText(Path.Combine(runDirectory, "go.mod"), goMod, new UTF8Encoding(false));

        string requestPath = Path.Combine(runDirectory, "requests.json");
        File.WriteAllText(
            requestPath,
            JsonSerializer.Serialize(requests, JsonOptions),
            new UTF8Encoding(false));

        string goExecutable = Environment.GetEnvironmentVariable("TSCS_GO1274") is { Length: > 0 } configured
            ? configured
            : "go";
        var startInfo = new ProcessStartInfo
        {
            FileName = goExecutable,
            WorkingDirectory = runDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        startInfo.ArgumentList.Add("run");
        startInfo.ArgumentList.Add(".");
        startInfo.ArgumentList.Add(requestPath);
        startInfo.Environment["GOTOOLCHAIN"] = RequiredGoVersion;
        startInfo.Environment["GOWORK"] = "off";
        startInfo.Environment["GOPROXY"] = "off";
        startInfo.Environment["GOSUMDB"] = "off";
        startInfo.Environment["GOFLAGS"] = "-mod=mod";

        using var process = new Process { StartInfo = startInfo };
        if (!process.Start())
        {
            throw new InvalidOperationException("Failed to start the Go oracle.");
        }

        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        try
        {
            process.WaitForExitAsync(timeout.Token).GetAwaiter().GetResult();
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("Go oracle did not finish within 120 seconds.");
        }

        string stdout = stdoutTask.GetAwaiter().GetResult();
        string stderr = stderrTask.GetAwaiter().GetResult();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"Go oracle failed with exit code {process.ExitCode}.{Environment.NewLine}{Truncate(stderr)}");
        }

        return JsonSerializer.Deserialize<OracleEnvelope>(stdout, JsonOptions)
            ?? throw new InvalidDataException("Go oracle returned an empty JSON response.");
    }

    private static Converters NewSingleLineMapConverters(PositionEncodingKind encoding, LSPLineMap lineMap)
    {
        return Converters.NewConverters(encoding, _ => lineMap);
    }

    private static (int Pos, int End) FindUtf8Range(string text, string value)
    {
        byte[] source = Encoding.UTF8.GetBytes(text);
        byte[] needle = Encoding.UTF8.GetBytes(value);
        for (int index = 0; index <= source.Length - needle.Length; index++)
        {
            if (source.AsSpan(index, needle.Length).SequenceEqual(needle))
            {
                return (index, index + needle.Length);
            }
        }

        throw new InvalidOperationException($"Value '{value}' was not found in the supplied text.");
    }

    private static PositionInput ToInput(Position position)
    {
        return new PositionInput { Line = position.Line, Character = position.Character };
    }

    private static PositionInput Clone(PositionInput position)
    {
        return new PositionInput { Line = position.Line, Character = position.Character };
    }

    private static RangeInput ToInput(Range range)
    {
        return new RangeInput { Start = ToInput(range.Start), End = ToInput(range.End) };
    }

    private static Position ToPosition(PositionInput position)
    {
        return new Position(position.Line, position.Character);
    }

    private static Range ToRange(RangeInput range)
    {
        return new Range(ToPosition(range.Start), ToPosition(range.End));
    }

    private static string Truncate(string value)
    {
        const int limit = 4000;
        return value.Length <= limit ? value : value[..limit] + "...";
    }

    private sealed class TestScript : Script
    {
        private readonly SpanMapType? _spanMap;
        private readonly string _originalText;

        internal TestScript(string text, string originalText, SpanMapType? spanMap)
        {
            Text = text;
            _originalText = originalText;
            _spanMap = spanMap;
        }

        public RootedFilePath FileName { get; } = new("/oracle.ts");

        public RootedFilePath OriginalFileName() => FileName;

        public string Text { get; }

        public SpanMapType? SpanMap() => _spanMap;

        public string OriginalText() => _originalText;
    }

    private sealed class Checks
    {
        internal int Count { get; private set; }

        internal void Add(int count) => Count += count;

        internal void Equal<T>(T expected, T actual, string name)
        {
            Count++;
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
            {
                throw new InvalidOperationException($"{name}: expected {expected}, got {actual}");
            }
        }

        internal void True(bool condition, string name)
        {
            Count++;
            if (!condition)
            {
                throw new InvalidOperationException($"{name}: condition was false");
            }
        }

        internal void PositionEqual(Position expected, Position actual, string name)
        {
            Count++;
            if (expected != actual)
            {
                throw new InvalidOperationException(
                    $"{name}: expected ({expected.Line},{expected.Character}), got ({actual.Line},{actual.Character})");
            }
        }

        internal void SequenceEqual<T>(IEnumerable<T> expected, IEnumerable<T> actual, string name)
        {
            Count++;
            T[] expectedArray = expected.ToArray();
            T[] actualArray = actual.ToArray();
            if (!expectedArray.SequenceEqual(actualArray))
            {
                throw new InvalidOperationException(
                    $"{name}: expected [{string.Join(",", expectedArray)}], got [{string.Join(",", actualArray)}]");
            }
        }

        internal void Throws<TException>(Action action, string name)
            where TException : Exception
        {
            Count++;
            try
            {
                action();
            }
            catch (TException)
            {
                return;
            }

            throw new InvalidOperationException($"{name}: expected {typeof(TException).Name}");
        }
    }
}
