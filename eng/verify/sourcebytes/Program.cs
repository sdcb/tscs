// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream paths: .reference/TypeScript/tsc/internal/scanner/scanner.go,
// .reference/TypeScript/tsc/internal/parser/parser.go, and
// .reference/TypeScript/tsc/internal/ast/ast.go.
// Apache-2.0 modifications: differential verifier and allocation gate for shared raw UTF-8
// source views used by trivia, comments, JSDoc tag scanning, pragmas, and scanner tokens.

using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Parser;
using TypeScriptCS.Scanner;
using TypeScriptCS.TsPath;

namespace SourceBytesVerifier;

internal static class Program
{
    private const int ExpectedVueFiles = 125;
    private const int ExpectedHonoFiles = 157;
    private const int ExpectedCorpusFiles = ExpectedVueFiles + ExpectedHonoFiles;
    private const long CorpusAllocationBudget = 90_000_000;
    private const int LargeViewLength = 1 << 20;

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false);
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private static async Task<int> Main(string[] args)
    {
        try
        {
            Options options = Options.Parse(args);
            VerifyViewLifetimeAndZeroAllocationPaths();
            VerifyASCIIKeywordFastPath();

            List<VerifyCase> cases = BuildInvalidByteCases();
            int invalidCaseCount = cases.Count;
            List<CorpusInput>? corpus = LoadCorpusIfConfigured(options, cases);

            List<OracleResponse> responses = await RunGoOracleAsync(options, cases);
            VerifyInvalidByteCases(cases, responses, invalidCaseCount);

            if (corpus is not null)
            {
                VerifyCorpus(corpus, responses, invalidCaseCount);
                Console.WriteLine(
                    $"PASS sourcebytes: {invalidCaseCount} invalid-byte Go scenarios; "
                    + $"locked corpus {corpus.Count}/{ExpectedCorpusFiles} parse/pragmas matches; "
                    + "shared-byte view allocation gates passed.");
            }
            else
            {
                Console.WriteLine(
                    $"PASS sourcebytes: {invalidCaseCount} invalid-byte Go scenarios; "
                    + "shared-byte view allocation gates passed; locked corpus not run "
                    + "(provide both --vue-root/--hono-root or TSCS_PARSE_CORPUS_* roots).");
            }

            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception);
            return 1;
        }
    }

    private static void VerifyViewLifetimeAndZeroAllocationPaths()
    {
        byte[] source = [(byte)'/', (byte)'/', (byte)' ', 0xFF, (byte)'\n', 0xE2, 0x82, (byte)'x'];
        var scanner = new Scanner();
        scanner.SetTextBytes(source);
        SourceTextBytes scannerView = scanner.SourceBytes();
        scanner.Reset();
        scanner.SetText("replacement");
        Require(scannerView.AsSpan().SequenceEqual(source), "scanner byte view changed after Reset/SetText");

        byte[] copiedSource = source.ToArray();
        SourceTextBytes copiedView = SourceTextBytes.CopyFrom(copiedSource);
        copiedSource[0] = (byte)'X';
        Require(copiedView[0] == (byte)'/', "CopyFrom view aliases its caller buffer");

        byte[] largeHeader = Utf8NoBom.GetBytes("// @ts-check\n" + new string(' ', LargeViewLength) + "const x = 1;");
        SourceTextBytes largeView = SourceTextBytes.CopyFrom(largeHeader);
        var factory = new NodeFactory();

        // Warm JIT paths before measuring current-thread allocation deltas.
        _ = Scanner.SkipTrivia(largeView, 0);
        foreach (CommentRange range in Scanner.GetLeadingCommentRanges(factory, largeView, 0))
        {
            _ = range;
        }
        _ = Parser.GetCommentPragmas(factory, largeView);
        SourceTextBytes jsdocView = SourceTextBytes.CopyFrom(Utf8NoBom.GetBytes("/** @deprecated @see value */"));
        var jsdocScanner = new Scanner();
        jsdocScanner.ResetTokenState(0);
        jsdocScanner.ScanJSDocCommentForTags(jsdocView);

        long before = Allocated();
        int skipped = 0;
        for (int i = 0; i < 16; i++)
        {
            skipped ^= Scanner.SkipTrivia(largeView, 0);
        }
        long skipBytes = Allocated() - before;
        Require(skipBytes == 0, $"SkipTrivia(SourceTextBytes) allocated {skipBytes} bytes, expected 0 (result {skipped})");

        before = Allocated();
        for (int i = 0; i < 16; i++)
        {
            jsdocScanner.ResetTokenState(0);
            jsdocScanner.ScanJSDocCommentForTags(jsdocView);
        }
        long jsdocBytes = Allocated() - before;
        Require(jsdocBytes == 0, $"ScanJSDocCommentForTags(SourceTextBytes) allocated {jsdocBytes} bytes, expected 0");

        before = Allocated();
        int rangeCount = 0;
        foreach (CommentRange range in Scanner.GetLeadingCommentRanges(factory, largeView, 0))
        {
            rangeCount++;
            _ = range;
        }
        long rangeBytes = Allocated() - before;
        Require(rangeCount == 1, $"large header view yielded {rangeCount} leading ranges, expected 1");
        Require(rangeBytes < 8192, $"leading comment range enumeration allocated {rangeBytes} bytes for a {largeView.Length}-byte view");

        before = Allocated();
        Pragma[]? pragmas = Parser.GetCommentPragmas(factory, largeView);
        long pragmaBytes = Allocated() - before;
        Require(pragmas is { Length: 1 } && pragmas[0].Name == "ts-check", "large view pragma extraction mismatch");
        Require(pragmaBytes < 8192, $"GetCommentPragmas(SourceTextBytes) allocated {pragmaBytes} bytes for a {largeView.Length}-byte view");

        var shebangView = SourceTextBytes.CopyFrom(Utf8NoBom.GetBytes("#!node\nconst x = 1;"));
        _ = Scanner.GetShebang(shebangView);
        before = Allocated();
        string shebang = Scanner.GetShebang(shebangView);
        long shebangBytes = Allocated() - before;
        Require(shebang == "#!node", "shebang byte view mismatch");
        Require(shebangBytes < 256, $"GetShebang(SourceTextBytes) allocated {shebangBytes} bytes for a short shebang");
    }

    private static List<VerifyCase> BuildInvalidByteCases()
    {
        var cases = new List<VerifyCase>();

        void Add(string op, byte[] bytes, string label, int pos = 0, bool stopAfterLineBreak = false,
            bool stopAtComments = false, bool inJSDoc = false, bool trailing = false, int limit = 0)
        {
            cases.Add(new VerifyCase(op, Convert.ToBase64String(bytes), label, pos, stopAfterLineBreak, stopAtComments, inJSDoc, trailing, limit));
        }

        byte[][] skipInputs =
        [
            ScannerUTF8.Encode(" \t\v\f\r\n// alpha\r\n/* beta */\n\u00A0\u2028const x = 1;"),
            ScannerUTF8.Encode("<<<<<<< HEAD\r\nconst a = 1;\r\n=======\r\nconst b = 2;\r\n>>>>>>> other\r\n/*c*/ //d"),
            ScannerUTF8.Encode("   \u3000\uFEFF/** @see x */\n\tconst y = 1;"),
            ScannerUTF8.Encode("#!node\r\n//x\n/*y*/\nconst z = 1;"),
            [0xFF, (byte)' ', (byte)'/', (byte)'/', 0x80, (byte)'\n', (byte)'\t', 0xE2, 0x82, (byte)'*', (byte)'/', 0xC0, 0xAF],
            [0xF0, 0x9F, 0x98, 0x80, (byte)' ', 0xC2, 0xA0, (byte)'/', (byte)'*', 0xFF, (byte)'*', (byte)'/'],
            [(byte)'|', (byte)'|', (byte)'|', (byte)'|', (byte)'|', (byte)'|', (byte)'|', 0xFF, (byte)'\n', (byte)'=', (byte)'=', (byte)'=', (byte)'=', (byte)'=', (byte)'=', (byte)'=', (byte)'\n'],
        ];

        for (int inputIndex = 0; inputIndex < skipInputs.Length; inputIndex++)
        {
            byte[] bytes = skipInputs[inputIndex];
            for (int pos = -1; pos <= bytes.Length + 1; pos++)
            {
                for (int flags = 0; flags < 8; flags++)
                {
                    bool stopAfterLineBreak = (flags & 1) != 0;
                    bool stopAtComments = (flags & 2) != 0;
                    bool inJSDoc = (flags & 4) != 0;
                    Add(
                        "skip",
                        bytes,
                        $"skip[{inputIndex}] pos={pos} flags={flags}",
                        pos,
                        stopAfterLineBreak,
                        stopAtComments,
                        inJSDoc);
                }
            }

            Add("skip", bytes, $"skip[{inputIndex}] max", int.MaxValue);
        }

        byte[][] commentInputs =
        [
            [(byte)' ', 0xFF, (byte)'/', (byte)'/', (byte)'a', 0xFF, (byte)'\n', (byte)'/', (byte)'*', 0x80, (byte)'*', (byte)'/'],
            [(byte)'#', (byte)'!', (byte)'n', (byte)'o', (byte)'d', (byte)'e', 0xFF, (byte)'\r', (byte)'\n', (byte)'/', (byte)'/', (byte)'x'],
            [0xE2, 0x82, (byte)'/', (byte)'/', (byte)'a'],
            [0xF0, 0x9F, 0x98, 0x80, (byte)'/', (byte)'/', (byte)'x'],
            [(byte)'/', (byte)'/', (byte)'a', (byte)'\r', (byte)'\n', 0xC0, 0xAF, (byte)'/', (byte)'*', (byte)'b', (byte)'*', (byte)'/'],
        ];
        for (int inputIndex = 0; inputIndex < commentInputs.Length; inputIndex++)
        {
            byte[] bytes = commentInputs[inputIndex];
            for (int pos = -1; pos <= bytes.Length + 1; pos++)
            {
                Add("comments", bytes, $"comments[{inputIndex}] leading pos={pos}", pos);
                Add("comments", bytes, $"comments[{inputIndex}] trailing pos={pos}", pos, trailing: true);
            }
        }

        byte[][] jsdocInputs =
        [
            ScannerUTF8.Encode("/** @see value */\nconst a = 1;"),
            ScannerUTF8.Encode("/** @deprecated */\nx"),
            ScannerUTF8.Encode("/** @linkcode Foo */\nx"),
            ScannerUTF8.Encode("/** @linkplain Foo */\nx"),
            ScannerUTF8.Encode("/** @link Foo */\nx"),
            ScannerUTF8.Encode("/** no tags */x"),
            ScannerUTF8.Encode("/** @seex */x"),
            ScannerUTF8.Encode("/** @see} */x"),
            ScannerUTF8.Encode("/** @see* */x"),
            ScannerUTF8.Encode("/** @see\t */x"),
            ScannerUTF8.Encode("/** @deprecated @see */x"),
            ScannerUTF8.Encode("/** @see @deprecated */x"),
            ScannerUTF8.Encode("/** @@see */x"),
            [ (byte)'/', (byte)'*', (byte)'*', (byte)' ', (byte)'@', (byte)'s', (byte)'e', (byte)'e', (byte)' ', 0xFF, (byte)' ', (byte)'*', (byte)'/', (byte)'\n', (byte)'x' ],
            [ (byte)'/', (byte)'*', (byte)'*', (byte)' ', 0xC0, 0xAF, (byte)' ', (byte)'@', (byte)'d', (byte)'e', (byte)'p', (byte)'r', (byte)'e', (byte)'c', (byte)'a', (byte)'t', (byte)'e', (byte)'d', (byte)' ', (byte)'@', (byte)'l', (byte)'i', (byte)'n', (byte)'k', (byte)' ', (byte)'*', (byte)'/', (byte)'x' ],
        ];
        for (int i = 0; i < jsdocInputs.Length; i++)
        {
            Add("jsdoc", jsdocInputs[i], $"jsdoc[{i}]");
        }

        byte[][] scanInputs =
        [
            [.. Utf8NoBom.GetBytes("const s = \"a"), 0xFF, .. Utf8NoBom.GetBytes("b\";\n/** @deprecated @see "), 0x80, .. Utf8NoBom.GetBytes(" */\nconst x = 1;\n")],
            [.. Utf8NoBom.GetBytes("/** @deprecated @see "), 0x80, .. Utf8NoBom.GetBytes(" */\nconst x = 'y"), 0xE2, 0x82, .. Utf8NoBom.GetBytes("z';\n")],
            [.. Utf8NoBom.GetBytes("#!/usr/bin/env node"), 0xFF, .. Utf8NoBom.GetBytes("\r\n// c"), 0xC0, 0xAF, .. Utf8NoBom.GetBytes("\nlet "), 0xFF, .. Utf8NoBom.GetBytes(" = 1;\n")],
            [.. Utf8NoBom.GetBytes("/* @see "), 0xE2, 0x82, .. Utf8NoBom.GetBytes(" */\nconst caf"), 0xC3, 0xA9, .. Utf8NoBom.GetBytes(" = 0x1_f;\n")],
            ScannerUTF8.Encode("const class function return if else do instanceof constructor abstract accessor override defer source require global assert asserts using await yield async"),
            ScannerUTF8.Encode("as of from type get set readonly keyof infer unique unknown undefined satisfies never any boolean number string symbol object bigint void this super true false null new delete typeof import export default"),
            ScannerUTF8.Encode("CONST Class _class class1 class$ $class constx constructorx"),
            ScannerUTF8.Encode("#class #const #if #class1 #_class #$class"),
            ScannerUTF8.Encode("cl\\u0061ss \\u0063onst cl\\u{61}ss \\u{63}onst class\\u0061 class\\u0020"),
            ScannerUTF8.Encode("classé éclass 变量 const变量 const.class const\u00A0class"),
            [.. Utf8NoBom.GetBytes("class"), 0xFF, .. Utf8NoBom.GetBytes(" const"), 0xC0, 0xAF, .. Utf8NoBom.GetBytes(" return"), 0xE2, 0x82],
        ];
        for (int i = 0; i < scanInputs.Length; i++)
        {
            Add("scan", scanInputs[i], $"scan[{i}]");
        }

        byte[][] shebangInputs =
        [
            ScannerUTF8.Encode("#!node\r\nconst x = 1;"),
            ScannerUTF8.Encode("const x = 1;"),
            [ (byte)'#', (byte)'!', 0xFF, 0xC0, 0xAF, (byte)'\n', (byte)'x' ],
            [ (byte)'#', (byte)'!', 0xF0, 0x9F, 0x98, 0x80, 0xE2, 0x82, (byte)'\r', (byte)'\n' ],
        ];
        for (int i = 0; i < shebangInputs.Length; i++)
        {
            Add("shebang", shebangInputs[i], $"shebang[{i}]");
        }

        byte[][] pragmaInputs =
        [
            ScannerUTF8.Encode("// @ts-check\nconst x = 1;"),
            ScannerUTF8.Encode("// @ts-nocheck\nconst x = 1;"),
            ScannerUTF8.Encode("/// <reference path=\"./a.ts\" types=\"node\" lib=\"dom\" preserve=\"true\" />\nconst x = 1;"),
            ScannerUTF8.Encode("/** @jsx h */\n/** @jsxFrag F */\n/** @jsxImportSource preact */\n/** @jsxRuntime automatic */\nconst x = 1;"),
            ScannerUTF8.Encode("/** email@example.com @jsx shouldNotCount\n * @jsxImportSource preact\n */\nconst x = 1;"),
            ScannerUTF8.Encode("/* @jsx h\r\n * @jsxFrag Fragment\r\n */\nconst x = 1;"),
            [ .. Utf8NoBom.GetBytes("/// <reference path=\"./"), 0xFF, .. Utf8NoBom.GetBytes(".ts\" />\n/** @jsx "), 0xC0, 0xAF, .. Utf8NoBom.GetBytes(" */\nconst x = 1;") ],
            [ .. Utf8NoBom.GetBytes("// @ts-check\n/* @jsx "), 0xE2, 0x82, .. Utf8NoBom.GetBytes(" */\nconst x = 1;") ],
        ];
        for (int i = 0; i < pragmaInputs.Length; i++)
        {
            Add("pragmas", pragmaInputs[i], $"pragmas[{i}]");
        }

        return cases;
    }

    private static void VerifyASCIIKeywordFastPath()
    {
        var scanner = new Scanner();
        scanner.SetTextBytes(ScannerUTF8.Encode("const const"));
        Require(scanner.Scan() == Kind.ConstKeyword, "first ASCII keyword kind mismatch");
        string firstConst = scanner.TokenValue();
        Require(firstConst == "const", "first ASCII keyword value mismatch");
        Require(scanner.Scan() == Kind.ConstKeyword, "second ASCII keyword kind mismatch");
        string secondConst = scanner.TokenValue();
        Require(secondConst == "const", "second ASCII keyword value mismatch");
        Require(ReferenceEquals(firstConst, secondConst), "ASCII keyword token values must reuse the static keyword string");
        Require(scanner.Scan() == Kind.EndOfFile, "ASCII keyword EOF mismatch");

        scanner.SetTextBytes(ScannerUTF8.Encode("cl\\u0061ss"));
        Require(scanner.Scan() == Kind.ClassKeyword, "escaped ASCII keyword kind mismatch");
        Require(scanner.TokenValue() == "class" && scanner.HasUnicodeEscape(), "escaped ASCII keyword value/flag mismatch");
        Require(scanner.TokenText() == "cl\\u0061ss", "escaped ASCII keyword source text mismatch");

        scanner.SetTextBytes(ScannerUTF8.Encode("#class"));
        Require(scanner.Scan() == Kind.PrivateIdentifier, "private keyword-like identifier kind mismatch");
        Require(scanner.TokenValue() == "#class" && scanner.TokenText() == "#class", "private identifier value/text mismatch");
        Require(scanner.TokenStart() == 0 && scanner.TokenEnd() == 6, "private identifier byte range mismatch");

        byte[] keywordSource = ScannerUTF8.Encode(
            "const class function return if else do instanceof constructor as of from type abstract "
            + "accessor override defer source require global assert asserts using await yield async");
        scanner.SetTextBytes(keywordSource);
        int scannedTokens = 0;

        void ScanKeywords()
        {
            scanner.ResetTokenState(0);
            scannedTokens = 0;
            while (scanner.Scan() != Kind.EndOfFile)
            {
                scannedTokens++;
            }
        }

        for (int warmup = 0; warmup < 8; warmup++)
        {
            ScanKeywords();
        }

        long before = Allocated();
        for (int iteration = 0; iteration < 16; iteration++)
        {
            ScanKeywords();
        }
        long allocated = Allocated() - before;
        Require(scannedTokens == 26, $"keyword-only scan token count {scannedTokens} != 26");
        Require(allocated == 0, $"keyword-only scanning allocated {allocated} bytes, expected 0");
    }

    private static void VerifyInvalidByteCases(List<VerifyCase> cases, List<OracleResponse> responses, int count)
    {
        Require(responses.Count == cases.Count, $"Go oracle returned {responses.Count} rows, expected {cases.Count}");
        var factory = new NodeFactory();
        for (int index = 0; index < count; index++)
        {
            VerifyCase testCase = cases[index];
            OracleResponse expected = responses[index];
            if (!string.IsNullOrEmpty(expected.Error))
            {
                throw new InvalidDataException($"Go oracle failed on {testCase.Label}: {expected.Error}");
            }

            byte[] bytes = Convert.FromBase64String(testCase.BytesBase64);
            SourceTextBytes view = SourceTextBytes.CopyFrom(bytes);
            switch (testCase.Op)
            {
                case "skip":
                    {
                        SkipTriviaOptions? options = testCase.StopAfterLineBreak || testCase.StopAtComments || testCase.InJSDoc
                            ? new SkipTriviaOptions
                            {
                                StopAfterLineBreak = testCase.StopAfterLineBreak,
                                StopAtComments = testCase.StopAtComments,
                                InJSDoc = testCase.InJSDoc,
                            }
                            : null;
                        int actual = Scanner.SkipTriviaEx(view, testCase.Pos, options);
                        Require(expected.Skip == actual, $"skip mismatch for {testCase.Label}: Go={expected.Skip} C#={actual}");
                        break;
                    }

                case "comments":
                    {
                        IEnumerable<CommentRange> sequence = testCase.Trailing
                            ? Scanner.GetTrailingCommentRanges(factory, view, testCase.Pos)
                            : Scanner.GetLeadingCommentRanges(factory, view, testCase.Pos);
                        var actual = new List<OracleRange>();
                        foreach (CommentRange range in sequence)
                        {
                            actual.Add(new OracleRange((short)range.Kind, range.Pos, range.End, range.HasTrailingNewLine));
                            if (testCase.Limit > 0 && actual.Count >= testCase.Limit)
                            {
                                break;
                            }
                        }

                        List<OracleRange> expectedRanges = expected.Ranges ?? [];
                        Require(actual.SequenceEqual(expectedRanges), $"comment range mismatch for {testCase.Label}: Go={FormatRanges(expectedRanges)} C#={FormatRanges(actual)}");
                        break;
                    }

                case "jsdoc":
                    {
                        var scanner = new Scanner();
                        scanner.SetTextBytes(bytes);
                        _ = scanner.Scan();
                        Require(scanner.HasPrecedingJSDocComment() == expected.HasJSDoc, $"JSDoc flag mismatch for {testCase.Label}");
                        Require(scanner.HasPrecedingJSDocWithDeprecatedTag() == expected.HasDeprecated, $"deprecated flag mismatch for {testCase.Label}");
                        Require(scanner.HasPrecedingJSDocWithSeeOrLink() == expected.HasSeeOrLink, $"see/link flag mismatch for {testCase.Label}");
                        break;
                    }

                case "scan":
                    {
                        var scanner = new Scanner();
                        scanner.SetTextBytes(bytes);
                        List<OracleScanToken> actual = ScanAll(scanner);
                        List<OracleScanToken> expectedTokens = expected.Scan ?? [];
                        Require(actual.Count == expectedTokens.Count, $"token count mismatch for {testCase.Label}: Go={expectedTokens.Count} C#={actual.Count}");
                        for (int tokenIndex = 0; tokenIndex < actual.Count; tokenIndex++)
                        {
                            OracleScanToken left = expectedTokens[tokenIndex];
                            OracleScanToken right = actual[tokenIndex];
                            Require(
                                left.Kind == right.Kind && left.Start == right.Start && left.End == right.End &&
                                left.Flags == right.Flags && left.Text == right.Text && left.Value == right.Value &&
                                left.TextBytesBase64 == right.TextBytesBase64 &&
                                left.HasLineBreak == right.HasLineBreak && left.HasJSDoc == right.HasJSDoc &&
                                left.HasDeprecated == right.HasDeprecated && left.HasSeeOrLink == right.HasSeeOrLink &&
                                left.HasUnicodeEscape == right.HasUnicodeEscape && left.HasExtendedEscape == right.HasExtendedEscape,
                                $"token {tokenIndex} mismatch for {testCase.Label}: Go={JsonSerializer.Serialize(left)} C#={JsonSerializer.Serialize(right)}");
                        }

                        break;
                    }

                case "shebang":
                    {
                        string actual = Scanner.GetShebang(view);
                        string expectedText = expected.Text ?? string.Empty;
                        Require(actual == expectedText, $"shebang mismatch for {testCase.Label}: Go={JsonSerializer.Serialize(expectedText)} C#={JsonSerializer.Serialize(actual)}");
                        break;
                    }

                case "pragmas":
                    {
                        Pragma[]? actualPragmas = Parser.GetCommentPragmas(factory, view);
                        RequirePragmasEqual(actualPragmas, expected.Pragmas, testCase.Label);
                        break;
                    }

                default:
                    throw new InvalidDataException($"Unknown oracle operation '{testCase.Op}'");
            }
        }
    }

    private static List<OracleScanToken> ScanAll(Scanner scanner)
    {
        var tokens = new List<OracleScanToken>();
        for (int guard = 0; guard < 100_000; guard++)
        {
            Kind kind = scanner.Scan();
            tokens.Add(new OracleScanToken(
                (short)kind,
                scanner.TokenStart(),
                scanner.TokenEnd(),
                (int)scanner.TokenFlags(),
                scanner.TokenText(),
                scanner.TokenValue(),
                Convert.ToBase64String(scanner.TokenTextBytes()),
                scanner.HasPrecedingLineBreak(),
                scanner.HasPrecedingJSDocComment(),
                scanner.HasPrecedingJSDocWithDeprecatedTag(),
                scanner.HasPrecedingJSDocWithSeeOrLink(),
                scanner.HasUnicodeEscape(),
                scanner.HasExtendedUnicodeEscape()));
            if (kind == Kind.EndOfFile)
            {
                return tokens;
            }
        }

        throw new InvalidDataException("Scanner token loop did not reach EOF.");
    }

    private static List<CorpusInput>? LoadCorpusIfConfigured(Options options, List<VerifyCase> cases)
    {
        if (string.IsNullOrWhiteSpace(options.VueRoot) || string.IsNullOrWhiteSpace(options.HonoRoot))
        {
            return null;
        }

        string manifestDirectory = Path.Combine(options.Repo, "eng", "oracle", "parse-corpus", "locked-corpus");
        var inputs = new List<CorpusInput>(ExpectedCorpusFiles);
        LoadManifest(inputs, "vue", options.VueRoot, Path.Combine(manifestDirectory, "vue.sha256"), ExpectedVueFiles);
        LoadManifest(inputs, "hono", options.HonoRoot, Path.Combine(manifestDirectory, "hono.sha256"), ExpectedHonoFiles);
        Require(inputs.Count == ExpectedCorpusFiles, $"Loaded {inputs.Count} corpus files, expected {ExpectedCorpusFiles}");
        foreach (CorpusInput input in inputs)
        {
            cases.Add(new VerifyCase("parse", Convert.ToBase64String(input.Bytes), $"{input.Corpus}/{input.RelativePath}"));
        }

        return inputs;
    }

    private static void LoadManifest(
        List<CorpusInput> destination,
        string corpus,
        string root,
        string manifestPath,
        int expectedCount)
    {
        string rootFull = Path.GetFullPath(root);
        string[] lines = File.ReadAllLines(manifestPath, Utf8NoBom);
        Require(lines.Length == expectedCount, $"{corpus} manifest has {lines.Length} lines, expected {expectedCount}");
        for (int index = 0; index < lines.Length; index++)
        {
            string line = lines[index].TrimEnd('\r');
            Require(line.Length >= 67 && line[64] == ' ' && line[65] == ' ', $"{corpus} manifest line {index + 1} is malformed");
            string expectedHash = line[..64];
            string relative = line[66..];
            string fullPath = Path.GetFullPath(Path.Combine(rootFull, relative.Replace('/', Path.DirectorySeparatorChar)));
            byte[] bytes = File.ReadAllBytes(fullPath);
            string actualHash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
            Require(string.Equals(expectedHash, actualHash, StringComparison.Ordinal), $"Digest mismatch for {corpus}/{relative}");
            string virtualName = "/sourcebytes/" + Path.GetFileName(relative);
            var parseOptions = new SourceFileParseOptions
            {
                FileName = new RootedFilePath(virtualName),
                PathKey = new PathKey(virtualName),
            };
            destination.Add(new CorpusInput(corpus, relative, bytes, ScannerUTF8.Decode(bytes), ScriptKindFor(relative), parseOptions));
        }
    }

    private static ScriptKind ScriptKindFor(string relativePath)
    {
        string extension = Path.GetExtension(relativePath).ToLowerInvariant();
        return extension switch
        {
            ".js" or ".cjs" or ".mjs" => ScriptKind.JS,
            ".jsx" => ScriptKind.JSX,
            ".ts" or ".cts" or ".mts" => ScriptKind.TS,
            ".tsx" => ScriptKind.TSX,
            ".json" => ScriptKind.JSON,
            _ => throw new InvalidDataException($"Unsupported corpus extension '{extension}'."),
        };
    }

    private static void VerifyCorpus(
        List<CorpusInput> corpus,
        List<OracleResponse> responses,
        int caseOffset)
    {
        var nodeCounter = new NodeCounter();
        // Warm the complete parse path before measuring; no collection is forced.
        foreach (CorpusInput input in corpus)
        {
            SourceFile file = Parser.ParseSourceFile(input.Options, input.Source, input.ScriptKind);
            _ = nodeCounter.Count(file);
            GC.KeepAlive(file);
        }

        long totalVisitedNodes = 0;
        long totalNodes = 0;
        long totalIdentifiers = 0;
        long allocated;
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int index = 0; index < corpus.Count; index++)
        {
            CorpusInput input = corpus[index];
            SourceFile file = Parser.ParseSourceFile(input.Options, input.Source, input.ScriptKind);
            OracleResponse response = responses[caseOffset + index];
            if (!string.IsNullOrEmpty(response.Error))
            {
                throw new InvalidDataException($"Go oracle failed on {input.Corpus}/{input.RelativePath}: {response.Error}");
            }

            ParseSummary? expected = response.Parse;
            if (expected is null)
            {
                throw new InvalidDataException($"Go oracle omitted parse summary for {input.Corpus}/{input.RelativePath}");
            }
            int visitedNodes = nodeCounter.Count(file);
            VerifyParseSummary(file, expected, visitedNodes, input.DisplayName);
            totalVisitedNodes += visitedNodes;
            totalNodes += file.NodeCount;
            totalIdentifiers += file.IdentifierCount;
            GC.KeepAlive(file);
        }

        allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Require(totalVisitedNodes == 255_334, $"corpus visited node sum {totalVisitedNodes} != 255334");
        Require(totalNodes == 265_000, $"corpus Factory NodeCount sum {totalNodes} != 265000");
        Require(totalIdentifiers == 94_904, $"corpus IdentifierCount sum {totalIdentifiers} != 94904");
        Require(
            allocated <= CorpusAllocationBudget,
            $"282-file parse allocated {allocated} bytes, above budget {CorpusAllocationBudget}; repeated whole-source encoding may have regressed");
        Console.WriteLine(
            $"Corpus: {corpus.Count}/{ExpectedCorpusFiles} C#/Go parse summaries and pragmas matched; "
            + $"parseAllocatedBytes={allocated.ToString(CultureInfo.InvariantCulture)} "
            + $"meanPerFile={((double)allocated / corpus.Count).ToString("F1", CultureInfo.InvariantCulture)} "
            + $"budget={CorpusAllocationBudget}");
    }

    private static void VerifyParseSummary(SourceFile file, ParseSummary expected, int visitedNodes, string label)
    {
        if (visitedNodes != expected.VisitedNodes)
        {
            throw new InvalidDataException($"{label}: visited nodes Go={expected.VisitedNodes} C#={visitedNodes}");
        }
        if (file.Pos() != expected.Pos || file.End() != expected.End)
        {
            throw new InvalidDataException($"{label}: source range Go=[{expected.Pos},{expected.End}) C#=[{file.Pos()},{file.End()})");
        }
        if ((file.Diagnostics()?.Length ?? 0) != expected.DiagnosticCount)
        {
            throw new InvalidDataException($"{label}: parse diagnostic count differs");
        }
        if ((file.JSDiagnostics()?.Length ?? 0) != expected.JsDiagnosticCount)
        {
            throw new InvalidDataException($"{label}: JS diagnostic count differs");
        }
        if ((file.JSDocDiagnostics()?.Length ?? 0) != expected.JsdocDiagnosticCount)
        {
            throw new InvalidDataException($"{label}: JSDoc diagnostic count differs");
        }
        RequirePragmasEqual(file.Pragmas, expected.Pragmas, label);
    }

    private static void RequirePragmasEqual(Pragma[]? actual, List<OraclePragma>? expected, string label)
    {
        int actualCount = actual?.Length ?? 0;
        int expectedCount = expected?.Count ?? 0;
        if (actualCount != expectedCount)
        {
            throw new InvalidDataException($"{label}: pragma count Go={expectedCount} C#={actualCount}");
        }
        for (int pragmaIndex = 0; pragmaIndex < expectedCount; pragmaIndex++)
        {
            OraclePragma want = expected![pragmaIndex];
            Pragma got = actual![pragmaIndex];
            if (!string.Equals(want.Name, got.Name, StringComparison.Ordinal))
            {
                throw new InvalidDataException($"{label}: pragma {pragmaIndex} name Go={want.Name} C#={got.Name}");
            }
            if ((short)got.CommentRange.Kind != want.CommentKind)
            {
                throw new InvalidDataException($"{label}: pragma {pragmaIndex} comment kind differs");
            }
            if (got.CommentRange.Pos != want.CommentPos || got.CommentRange.End != want.CommentEnd)
            {
                throw new InvalidDataException($"{label}: pragma {pragmaIndex} comment range differs");
            }
            if (got.CommentRange.HasTrailingNewLine != want.HasTrailingNewLine)
            {
                throw new InvalidDataException($"{label}: pragma {pragmaIndex} trailing-newline flag differs");
            }
            int actualArgCount = got.Args?.Count ?? 0;
            int expectedArgCount = want.Args?.Count ?? 0;
            if (actualArgCount != expectedArgCount)
            {
                throw new InvalidDataException($"{label}: pragma {pragmaIndex} arg count Go={expectedArgCount} C#={actualArgCount}");
            }
            for (int argIndex = 0; argIndex < expectedArgCount; argIndex++)
            {
                OraclePragmaArg wantArg = want.Args![argIndex];
                if (got.Args is null || !got.Args.TryGetValue(wantArg.Name, out PragmaArgument gotArg))
                {
                    throw new InvalidDataException($"{label}: pragma {pragmaIndex} missing arg '{wantArg.Name}'");
                }
                if (!string.Equals(wantArg.Name, gotArg.Name, StringComparison.Ordinal))
                {
                    throw new InvalidDataException($"{label}: pragma {pragmaIndex} arg name differs");
                }
                if (!string.Equals(wantArg.Value, gotArg.Value, StringComparison.Ordinal))
                {
                    throw new InvalidDataException($"{label}: pragma {pragmaIndex} arg '{wantArg.Name}' value differs");
                }
                if (gotArg.TextRange.Pos != wantArg.Pos || gotArg.TextRange.End != wantArg.End)
                {
                    throw new InvalidDataException($"{label}: pragma {pragmaIndex} arg '{wantArg.Name}' range differs");
                }
            }
        }
    }

    private static string FormatRanges(IReadOnlyList<OracleRange> ranges)
    {
        return "[" + string.Join(", ", ranges.Select(static range => $"{range.Kind}[{range.Pos},{range.End}) newline={range.HasTrailingNewLine}")) + "]";
    }

    private static async Task<List<OracleResponse>> RunGoOracleAsync(Options options, List<VerifyCase> cases)
    {
        string upstreamRoot = Path.GetFullPath(Path.Combine(options.Upstream, ".."));
        string temporaryDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-sourcebytes-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(temporaryDirectory);
        try
        {
            string goMod = $"""
                module github.com/microsoft/TypeScript/tsc/sourcebytesoracle

                go 1.27

                require (
                    github.com/microsoft/TypeScript/tsc v0.0.0
                    github.com/klauspost/cpuid/v2 v2.2.10 // indirect
                    github.com/zeebo/xxh3 v1.1.0 // indirect
                    golang.org/x/sync v0.25.0 // indirect
                    golang.org/x/text v0.44.0 // indirect
                )

                replace github.com/microsoft/TypeScript/tsc => {upstreamRoot.Replace('\\', '/')}
                """;
            File.WriteAllText(Path.Combine(temporaryDirectory, "go.mod"), goMod, Utf8NoBom);
            File.Copy(Path.Combine(options.Repo, "eng", "oracle", "go.sum"), Path.Combine(temporaryDirectory, "go.sum"));
            File.WriteAllText(Path.Combine(temporaryDirectory, "main.go"), GoOracleSource, Utf8NoBom);

            string goExecutable = Environment.GetEnvironmentVariable("TSCS_GO1274") is { Length: > 0 } explicitGo
                ? explicitGo
                : "go";
            var startInfo = new ProcessStartInfo
            {
                FileName = goExecutable,
                WorkingDirectory = temporaryDirectory,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            startInfo.ArgumentList.Add("run");
            startInfo.ArgumentList.Add("-mod=readonly");
            startInfo.ArgumentList.Add(".");
            startInfo.Environment["CGO_ENABLED"] = "0";
            startInfo.Environment["GO111MODULE"] = "on";
            startInfo.Environment["GOCACHE"] = Path.Combine(options.Repo, ".scratch", "sourcebytes-go-cache");
            startInfo.Environment["GOPROXY"] = "off";
            startInfo.Environment["GOSUMDB"] = "off";
            startInfo.Environment["GOTOOLCHAIN"] = "local";
            startInfo.Environment["GOWORK"] = "off";

            using var process = new Process { StartInfo = startInfo };
            if (!process.Start())
            {
                throw new InvalidOperationException("Failed to start Go sourcebytes oracle.");
            }

            string inputJson = JsonSerializer.Serialize(cases);
            Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
            Task<string> stderrTask = process.StandardError.ReadToEndAsync();
            Task writeTask = Task.Run(async () =>
            {
                await process.StandardInput.WriteAsync(inputJson);
                process.StandardInput.Close();
            });
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(120));
            try
            {
                await Task.WhenAll(writeTask, process.WaitForExitAsync(timeout.Token));
            }
            catch (OperationCanceledException)
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }

                throw new TimeoutException("Go sourcebytes oracle did not finish within 120 seconds.");
            }
            catch
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }

                string failure = await stderrTask;
                throw new InvalidOperationException("Go sourcebytes oracle communication failed: " + failure);
            }

            string stdout = await stdoutTask;
            string stderr = await stderrTask;
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException($"Go sourcebytes oracle failed ({process.ExitCode}): {stderr}");
            }

            if (stderr.Length != 0)
            {
                throw new InvalidOperationException("Go sourcebytes oracle wrote unexpected diagnostics: " + stderr);
            }

            List<OracleResponse>? responses = JsonSerializer.Deserialize<List<OracleResponse>>(stdout, JsonOptions);
            return responses ?? throw new InvalidDataException("Go sourcebytes oracle returned a null payload.");
        }
        finally
        {
            Directory.Delete(temporaryDirectory, recursive: true);
        }
    }

    private static long Allocated()
    {
        return GC.GetAllocatedBytesForCurrentThread();
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidDataException(message);
        }
    }

    private sealed class Options
    {
        public string Upstream { get; private set; } = string.Empty;
        public string Repo { get; private set; } = string.Empty;
        public string? VueRoot { get; private set; }
        public string? HonoRoot { get; private set; }

        public static Options Parse(string[] args)
        {
            var options = new Options
            {
                VueRoot = Environment.GetEnvironmentVariable("TSCS_PARSE_CORPUS_VUE_ROOT"),
                HonoRoot = Environment.GetEnvironmentVariable("TSCS_PARSE_CORPUS_HONO_ROOT"),
            };
            for (int index = 0; index < args.Length; index++)
            {
                if (index + 1 >= args.Length)
                {
                    throw new ArgumentException($"Missing value for argument '{args[index]}'.");
                }

                string value = args[++index];
                switch (args[index - 1])
                {
                    case "--upstream":
                        options.Upstream = Path.GetFullPath(value);
                        break;
                    case "--repo":
                        options.Repo = Path.GetFullPath(value);
                        break;
                    case "--vue-root":
                        options.VueRoot = Path.GetFullPath(value);
                        break;
                    case "--hono-root":
                        options.HonoRoot = Path.GetFullPath(value);
                        break;
                    default:
                        throw new ArgumentException($"Unknown argument '{args[index - 1]}'.");
                }
            }

            if (string.IsNullOrWhiteSpace(options.Upstream) || string.IsNullOrWhiteSpace(options.Repo))
            {
                throw new ArgumentException("Both --upstream and --repo are required.");
            }

            return options;
        }
    }

    private sealed record VerifyCase(
        string Op,
        string BytesBase64,
        string Label,
        int Pos = 0,
        bool StopAfterLineBreak = false,
        bool StopAtComments = false,
        bool InJSDoc = false,
        bool Trailing = false,
        int Limit = 0);

    private sealed class CorpusInput
    {
        public CorpusInput(string corpus, string relativePath, byte[] bytes, string source, ScriptKind scriptKind, SourceFileParseOptions options)
        {
            Corpus = corpus;
            RelativePath = relativePath;
            DisplayName = corpus + "/" + relativePath;
            Bytes = bytes;
            Source = source;
            ScriptKind = scriptKind;
            Options = options;
        }

        public string Corpus { get; }
        public string RelativePath { get; }
        public string DisplayName { get; }
        public byte[] Bytes { get; }
        public string Source { get; }
        public ScriptKind ScriptKind { get; }
        public SourceFileParseOptions Options { get; }
    }

    private sealed record OracleRange(short Kind, int Pos, int End, bool HasTrailingNewLine);

    private sealed record OracleScanToken(
        short Kind,
        int Start,
        int End,
        int Flags,
        string Text,
        string Value,
        string TextBytesBase64,
        bool HasLineBreak,
        bool HasJSDoc,
        bool HasDeprecated,
        bool HasSeeOrLink,
        bool HasUnicodeEscape,
        bool HasExtendedEscape);

    private sealed record OraclePragmaArg(string Name, string Value, int Pos, int End);

    private sealed record OraclePragma(
        string Name,
        short CommentKind,
        int CommentPos,
        int CommentEnd,
        bool HasTrailingNewLine,
        List<OraclePragmaArg>? Args);

    private sealed record ParseSummary(
        int VisitedNodes,
        int NodeCount,
        int TextCount,
        int IdentifierCount,
        int Pos,
        int End,
        int DiagnosticCount,
        int JsDiagnosticCount,
        int JsdocDiagnosticCount,
        List<OraclePragma>? Pragmas);

    private sealed class NodeCounter
    {
        private readonly System.Collections.Generic.Stack<Node> _stack = new();
        private readonly List<Node> _children = new();
        private readonly Visitor _collect;

        public NodeCounter()
        {
            _collect = Collect;
        }

        private bool Collect(Node child)
        {
            _children.Add(child);
            return false;
        }

        public int Count(SourceFile file)
        {
            int count = 0;
            _stack.Clear();
            _stack.Push(file);
            while (_stack.Count != 0)
            {
                Node node = _stack.Pop();
                count++;
                _children.Clear();
                node.ForEachChild(_collect);
                for (int index = _children.Count - 1; index >= 0; index--)
                {
                    _stack.Push(_children[index]);
                }
            }

            return count;
        }
    }

    private sealed record OracleResponse(
        int? Skip,
        List<OracleRange>? Ranges,
        bool HasJSDoc,
        bool HasDeprecated,
        bool HasSeeOrLink,
        List<OracleScanToken>? Scan,
        string? Text,
        List<OraclePragma>? Pragmas,
        ParseSummary? Parse,
        string? Error);

    private const string GoOracleSource = """
        package main

        import (
            "encoding/base64"
            "encoding/json"
            "fmt"
            "os"
            "sort"

            "github.com/microsoft/TypeScript/tsc/internal/ast"
            "github.com/microsoft/TypeScript/tsc/internal/core"
            "github.com/microsoft/TypeScript/tsc/internal/parser"
            "github.com/microsoft/TypeScript/tsc/internal/scanner"
            "github.com/microsoft/TypeScript/tsc/internal/tspath"
        )

        type oracleCase struct {
            Op                 string `json:"op"`
            BytesBase64        string `json:"bytesBase64"`
            Pos                int    `json:"pos"`
            StopAfterLineBreak bool   `json:"stopAfterLineBreak"`
            StopAtComments     bool   `json:"stopAtComments"`
            InJSDoc            bool   `json:"inJSDoc"`
            Trailing           bool   `json:"trailing"`
            Limit              int    `json:"limit"`
        }

        type oracleRange struct {
            Kind               int16 `json:"kind"`
            Pos                int   `json:"pos"`
            End                int   `json:"end"`
            HasTrailingNewLine bool  `json:"hasTrailingNewLine"`
        }

        type scanToken struct {
            Kind               int16  `json:"kind"`
            Start              int    `json:"start"`
            End                int    `json:"end"`
            Flags              int    `json:"flags"`
            Text               string `json:"text"`
            Value              string `json:"value"`
            TextBytesBase64    string `json:"textBytesBase64"`
            HasLineBreak       bool   `json:"hasLineBreak"`
            HasJSDoc           bool   `json:"hasJSDoc"`
            HasDeprecated      bool   `json:"hasDeprecated"`
            HasSeeOrLink       bool   `json:"hasSeeOrLink"`
            HasUnicodeEscape   bool   `json:"hasUnicodeEscape"`
            HasExtendedEscape  bool   `json:"hasExtendedEscape"`
        }

        type pragmaArg struct {
            Name  string `json:"name"`
            Value string `json:"value"`
            Pos   int    `json:"pos"`
            End   int    `json:"end"`
        }

        type pragmaResult struct {
            Name               string      `json:"name"`
            CommentKind        int16       `json:"commentKind"`
            CommentPos         int         `json:"commentPos"`
            CommentEnd         int         `json:"commentEnd"`
            HasTrailingNewLine bool        `json:"hasTrailingNewLine"`
            Args               []pragmaArg `json:"args,omitempty"`
        }

        type parseSummary struct {
            VisitedNodes         int            `json:"visitedNodes"`
            NodeCount            int            `json:"nodeCount"`
            TextCount            int            `json:"textCount"`
            IdentifierCount      int            `json:"identifierCount"`
            Pos                  int            `json:"pos"`
            End                  int            `json:"end"`
            DiagnosticCount      int            `json:"diagnosticCount"`
            JsDiagnosticCount    int            `json:"jsDiagnosticCount"`
            JsdocDiagnosticCount int            `json:"jsdocDiagnosticCount"`
            Pragmas              []pragmaResult `json:"pragmas,omitempty"`
        }

        type oracleResponse struct {
            Skip          *int          `json:"skip,omitempty"`
            Ranges        []oracleRange `json:"ranges,omitempty"`
            HasJSDoc      bool          `json:"hasJSDoc,omitempty"`
            HasDeprecated bool          `json:"hasDeprecated,omitempty"`
            HasSeeOrLink  bool          `json:"hasSeeOrLink,omitempty"`
            Scan          []scanToken   `json:"scan,omitempty"`
            Text          string        `json:"text,omitempty"`
            Pragmas       []pragmaResult `json:"pragmas,omitempty"`
            Parse         *parseSummary `json:"parse,omitempty"`
            Error         string        `json:"error,omitempty"`
        }

        func main() {
            var cases []oracleCase
            if err := json.NewDecoder(os.Stdin).Decode(&cases); err != nil {
                fmt.Fprint(os.Stderr, err)
                os.Exit(2)
            }
            results := make([]oracleResponse, len(cases))
            for index, tc := range cases {
                results[index] = runCase(tc)
            }
            if err := json.NewEncoder(os.Stdout).Encode(results); err != nil {
                fmt.Fprint(os.Stderr, err)
                os.Exit(2)
            }
        }

        func runCase(tc oracleCase) oracleResponse {
            rawBytes, err := base64.StdEncoding.DecodeString(tc.BytesBase64)
            if err != nil {
                return oracleResponse{Error: err.Error()}
            }
            text := string(rawBytes)
            factory := &ast.NodeFactory{}
            switch tc.Op {
            case "skip":
                result := scanner.SkipTriviaEx(text, tc.Pos, &scanner.SkipTriviaOptions{
                    StopAfterLineBreak: tc.StopAfterLineBreak,
                    StopAtComments:     tc.StopAtComments,
                    InJSDoc:            tc.InJSDoc,
                })
                return oracleResponse{Skip: &result}
            case "comments":
                ranges := make([]oracleRange, 0)
                appendRange := func(commentRange ast.CommentRange) bool {
                    ranges = append(ranges, oracleRange{
                        Kind:               int16(commentRange.Kind),
                        Pos:                commentRange.Pos(),
                        End:                commentRange.End(),
                        HasTrailingNewLine: commentRange.HasTrailingNewLine,
                    })
                    return tc.Limit <= 0 || len(ranges) < tc.Limit
                }
                if tc.Trailing {
                    for commentRange := range scanner.GetTrailingCommentRanges(factory, text, tc.Pos) {
                        if !appendRange(commentRange) {
                            break
                        }
                    }
                } else {
                    for commentRange := range scanner.GetLeadingCommentRanges(factory, text, tc.Pos) {
                        if !appendRange(commentRange) {
                            break
                        }
                    }
                }
                return oracleResponse{Ranges: ranges}
            case "jsdoc":
                s := scanner.NewScanner()
                s.SetText(text)
                s.Scan()
                return oracleResponse{
                    HasJSDoc:      s.HasPrecedingJSDocComment(),
                    HasDeprecated: s.HasPrecedingJSDocWithDeprecatedTag(),
                    HasSeeOrLink:  s.HasPrecedingJSDocWithSeeOrLink(),
                }
            case "scan":
                return oracleResponse{Scan: scanAll(text)}
            case "shebang":
                return oracleResponse{Text: scanner.GetShebang(text)}
            case "pragmas":
                source := parseSource(text)
                return oracleResponse{Pragmas: pragmasResult(source.Pragmas)}
            case "parse":
                source := parseSource(text)
                return oracleResponse{Parse: &parseSummary{
                    VisitedNodes:         countVisited(source.AsNode()),
                    NodeCount:            source.NodeCount,
                    TextCount:            source.TextCount,
                    IdentifierCount:      source.IdentifierCount,
                    Pos:                  source.Pos(),
                    End:                  source.End(),
                    DiagnosticCount:      len(source.Diagnostics()),
                    JsDiagnosticCount:    len(source.JSDiagnostics()),
                    JsdocDiagnosticCount: len(source.JSDocDiagnostics()),
                    Pragmas:              pragmasResult(source.Pragmas),
                }}
            default:
                return oracleResponse{Error: "unknown operation " + tc.Op}
            }
        }

        func parseSource(text string) *ast.SourceFile {
            fileName := tspath.RootedFilePathFromNormalized("/sourcebytes/input.ts")
            opts := ast.SourceFileParseOptions{
                FileName: fileName,
                PathKey:  tspath.CaseSensitive.PathKey(fileName.AsPath()),
            }
            return parser.ParseSourceFile(opts, text, core.ScriptKindTS)
        }

        func countVisited(node *ast.Node) int {
            count := 1
            node.ForEachChild(func(child *ast.Node) bool {
                count += countVisited(child)
                return false
            })
            return count
        }

        func pragmasResult(pragmas []ast.Pragma) []pragmaResult {
            if len(pragmas) == 0 {
                return nil
            }
            result := make([]pragmaResult, 0, len(pragmas))
            for _, pragma := range pragmas {
                item := pragmaResult{
                    Name:               pragma.Name,
                    CommentKind:        int16(pragma.Kind),
                    CommentPos:         pragma.CommentRange.Pos(),
                    CommentEnd:         pragma.CommentRange.End(),
                    HasTrailingNewLine: pragma.CommentRange.HasTrailingNewLine,
                }
                if len(pragma.Args) > 0 {
                    keys := make([]string, 0, len(pragma.Args))
                    for key := range pragma.Args {
                        keys = append(keys, key)
                    }
                    sort.Strings(keys)
                    item.Args = make([]pragmaArg, 0, len(keys))
                    for _, key := range keys {
                        arg := pragma.Args[key]
                        item.Args = append(item.Args, pragmaArg{
                            Name:  arg.Name,
                            Value: arg.Value,
                            Pos:   arg.Pos(),
                            End:   arg.End(),
                        })
                    }
                }
                result = append(result, item)
            }
            return result
        }

        func scanAll(text string) []scanToken {
            s := scanner.NewScanner()
            s.SetText(text)
            tokens := make([]scanToken, 0, 16)
            for count := 0; count < 100000; count++ {
                kind := s.Scan()
                tokenText := s.TokenText()
                tokens = append(tokens, scanToken{
                    Kind:              int16(kind),
                    Start:             s.TokenStart(),
                    End:               s.TokenEnd(),
                    Flags:             int(s.TokenFlags()),
                    Text:              tokenText,
                    Value:             s.TokenValue(),
                    TextBytesBase64:   base64.StdEncoding.EncodeToString([]byte(tokenText)),
                    HasLineBreak:      s.HasPrecedingLineBreak(),
                    HasJSDoc:          s.HasPrecedingJSDocComment(),
                    HasDeprecated:     s.HasPrecedingJSDocWithDeprecatedTag(),
                    HasSeeOrLink:      s.HasPrecedingJSDocWithSeeOrLink(),
                    HasUnicodeEscape:  s.HasUnicodeEscape(),
                    HasExtendedEscape: s.HasExtendedUnicodeEscape(),
                })
                if kind == ast.KindEndOfFile {
                    return tokens
                }
            }
            return tokens
        }
        """;
}
