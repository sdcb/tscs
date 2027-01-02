// Derived from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/parser/utilities.go and scanner/scanner.go.
// Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: independent Go differential, invalid-byte, corpus,
// scanner-byte-view, and allocation verification for GetJSDocCommentRanges.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Parser;
using TypeScriptCS.Scanner;
using TypeScriptCS.TsPath;
using ScannerClass = TypeScriptCS.Scanner.Scanner;

namespace DocRangesVerifier;

internal static class Program
{
    private const int AllocationIterations = 16;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private static readonly Kind[] SpecialKinds =
    [
        Kind.Parameter,
        Kind.TypeParameter,
        Kind.FunctionExpression,
        Kind.ArrowFunction,
        Kind.ParenthesizedExpression,
        Kind.VariableDeclaration,
        Kind.ExportSpecifier,
    ];

    private static async Task<int> Main(string[] args)
    {
        try
        {
            Options options = ParseOptions(args);
            var texts = new List<TextPayload>();
            var cases = new List<OracleCase>();
            var expected = new Dictionary<string, OracleRange[]>(StringComparer.Ordinal);

            AddBuiltInCases(texts, cases, expected);
            AddGeneratedCases(texts, cases);
            int builtInCaseCount = cases.Count;
            int corpusCaseCount = options.HonoRoot is null
                ? 0
                : AddCorpusCases(options, texts, cases);

            OracleRequest request = new(
                texts.Select(text => Convert.ToBase64String(text.Bytes)).ToArray(),
                cases.ToArray());
            OracleResponse[] oracleResponses = await RunGoOracleAsync(options, request);
            Require(oracleResponses.Length == cases.Count, "Go oracle response count mismatch.");

            var oracleById = new Dictionary<string, OracleRange[]>(StringComparer.Ordinal);
            foreach (OracleResponse response in oracleResponses)
            {
                Require(
                    oracleById.TryAdd(response.Id, response.Ranges ?? []),
                    $"Duplicate Go oracle response id '{response.Id}'.");
            }

            var factory = new NodeFactory();
            long byteRangeCount = 0;
            int stringComparisonCount = 0;
            foreach (OracleCase item in cases)
            {
                Require(oracleById.TryGetValue(item.Id, out OracleRange[]? goRanges), $"Missing Go response for '{item.Id}'.");
                TextPayload payload = texts[item.TextIndex];

                OracleRange[] byteRanges = InvokeCSharp(factory, item, payload, useStringOverload: false);
                OracleRange[] retainedGoRanges = goRanges ?? [];
                CompareRanges(item.Id + " byte-view/Go", retainedGoRanges, byteRanges);
                byteRangeCount += byteRanges.Length;

                if (item.CheckStringOverload)
                {
                    Require(payload.Text is not null, $"Case '{item.Id}' cannot use the string overload for raw bytes.");
                    OracleRange[] stringRanges = InvokeCSharp(factory, item, payload, useStringOverload: true);
                    CompareRanges(item.Id + " string/Go", retainedGoRanges, stringRanges);
                    CompareRanges(item.Id + " string/byte-view", byteRanges, stringRanges);
                    stringComparisonCount++;
                }

                if (expected.TryGetValue(item.Id, out OracleRange[]? expectedRanges))
                {
                    CompareRanges(item.Id + " Go/expected", expectedRanges, retainedGoRanges);
                }
            }

            VerifyScannerSourceBytesReuse();
            VerifyWithJsDocIntegration();
            AllocationResult allocation = VerifyByteViewAllocation(factory);

            string corpusText = options.HonoRoot is null
                ? "locked Hono corpus not run"
                : $"{corpusCaseCount} locked Hono cases";
            await Console.Out.WriteLineAsync(
                $"PASS docranges: {builtInCaseCount} built-in and {corpusCaseCount} Hono cases matched Go; " +
                $"{byteRangeCount} retained byte-view ranges, {stringComparisonCount} string-overload parity checks; " +
                $"allocations over {AllocationIterations} calls: byte-view={allocation.ByteViewBytes} B, " +
                $"string={allocation.StringBytes} B; {corpusText}");
            return 0;
        }
        catch (Exception exception)
        {
            await Console.Error.WriteLineAsync("docranges verification failed: " + exception);
            return 1;
        }
    }

    private static void AddBuiltInCases(
        List<TextPayload> texts,
        List<OracleCase> cases,
        Dictionary<string, OracleRange[]> expected)
    {
        const string OrderText = "/** t1 */ /** t2 */\n/** l1 */\nidentifier";
        int orderText = AddStringText(texts, OrderText);
        int orderLength = texts[orderText].Bytes.Length;
        OracleRange[] allOrderRanges =
        [
            new((short)Kind.MultiLineCommentTrivia, 0, 9, false),
            new((short)Kind.MultiLineCommentTrivia, 10, 19, false),
            new((short)Kind.MultiLineCommentTrivia, 0, 9, false),
            new((short)Kind.MultiLineCommentTrivia, 10, 19, true),
            new((short)Kind.MultiLineCommentTrivia, 20, 29, true),
        ];
        OracleRange[] leadingOrderRanges =
        [
            new((short)Kind.MultiLineCommentTrivia, 0, 9, false),
            new((short)Kind.MultiLineCommentTrivia, 10, 19, true),
            new((short)Kind.MultiLineCommentTrivia, 20, 29, true),
        ];

        foreach (Kind kind in SpecialKinds)
        {
            string id = "order-" + kind;
            cases.Add(new OracleCase(id, orderText, (short)kind, 0, orderLength, null, true));
            expected[id] = allOrderRanges;
        }

        cases.Add(new OracleCase("order-default", orderText, (short)Kind.Identifier, 0, orderLength, null, true));
        expected["order-default"] = leadingOrderRanges;

        const string FilterText = "/**/ /**ok*/ /*no*/ /***/";
        int filterText = AddStringText(texts, FilterText);
        cases.Add(new OracleCase("filter-forms", filterText, (short)Kind.Identifier, 0, texts[filterText].Bytes.Length, null, true));
        expected["filter-forms"] =
        [
            new((short)Kind.MultiLineCommentTrivia, 5, 12, false),
            new((short)Kind.MultiLineCommentTrivia, 20, 25, false),
        ];

        const string ExistingText = "/** old */\n/** new */\nidentifier";
        int existingText = AddStringText(texts, ExistingText);
        OracleRange[] existing =
        [
            new((short)Kind.MultiLineCommentTrivia, 0, 10, false),
        ];
        cases.Add(new OracleCase("existing-order", existingText, (short)Kind.Identifier, 0, texts[existingText].Bytes.Length, existing, true));
        expected["existing-order"] =
        [
            new((short)Kind.MultiLineCommentTrivia, 0, 10, false),
            new((short)Kind.MultiLineCommentTrivia, 0, 10, true),
            new((short)Kind.MultiLineCommentTrivia, 11, 21, true),
        ];

        AddStringCase(texts, cases, expected, "cutoff-end", "/** longer */ identifier", Kind.Identifier, 0, 12, null, []);
        AddStringCase(texts, cases, expected, "unclosed-short", "/**", Kind.Identifier, 0, 3, null, []);
        AddStringCase(
            texts,
            cases,
            expected,
            "unclosed-valid",
            "/***",
            Kind.Identifier,
            0,
            4,
            null,
            [new OracleRange((short)Kind.MultiLineCommentTrivia, 0, 4, false)]);

        const string UnicodeText = "é😀\n/** doc */";
        byte[] unicodeBytes = ScannerUTF8.Encode(UnicodeText);
        Require(unicodeBytes.Length == 17, "Unexpected UTF-8 fixture length.");
        int unicodeText = AddPayload(texts, unicodeBytes, UnicodeText);
        cases.Add(new OracleCase("unicode-byte-offset", unicodeText, (short)Kind.Identifier, 6, unicodeBytes.Length, null, true));
        expected["unicode-byte-offset"] =
        [
            new OracleRange((short)Kind.MultiLineCommentTrivia, 7, 17, false),
        ];

        byte[] invalidPrefix =
        [
            0xff,
            0x80,
            (byte)'/',
            (byte)'*',
            (byte)'*',
            (byte)' ',
            (byte)'d',
            (byte)' ',
            (byte)'*',
            (byte)'/',
        ];
        int invalidPrefixText = AddPayload(texts, invalidPrefix, null);
        cases.Add(new OracleCase("invalid-utf8-prefix", invalidPrefixText, (short)Kind.Parameter, 2, invalidPrefix.Length, null, false));
        expected["invalid-utf8-prefix"] =
        [
            new OracleRange((short)Kind.MultiLineCommentTrivia, 2, 10, false),
        ];

        byte[] invalidInside = [(byte)'/', (byte)'*', (byte)'*', (byte)' ', 0xff, (byte)' ', (byte)'d', (byte)' ', (byte)'*', (byte)'/'];
        int invalidInsideText = AddPayload(texts, invalidInside, null);
        cases.Add(new OracleCase("invalid-utf8-inside", invalidInsideText, (short)Kind.Identifier, 0, invalidInside.Length, null, false));
        expected["invalid-utf8-inside"] =
        [
            new OracleRange((short)Kind.MultiLineCommentTrivia, 0, invalidInside.Length, false),
        ];
    }

    private static void AddStringCase(
        List<TextPayload> texts,
        List<OracleCase> cases,
        Dictionary<string, OracleRange[]> expected,
        string id,
        string text,
        Kind kind,
        int nodePos,
        int nodeEnd,
        OracleRange[]? existing,
        OracleRange[] expectedRanges)
    {
        int textIndex = AddStringText(texts, text);
        cases.Add(new OracleCase(id, textIndex, (short)kind, nodePos, nodeEnd, existing, true));
        expected[id] = expectedRanges;
    }

    private static void AddGeneratedCases(List<TextPayload> texts, List<OracleCase> cases)
    {
        string[] fragments =
        [
            "/**",
            "/**/",
            "/*",
            "*/",
            "//x\n",
            "\n",
            "\r\n",
            " ",
            "\t",
            "é",
            "😀",
            "\u2028",
            "\uFEFF",
            "a",
            "*",
            "/",
            "#x\n",
            "<!--",
        ];
        byte[] invalidBytes = [0xff, 0x80, 0xc0, 0xed, 0xa0, 0x80];
        var random = new Random(715_2027);
        Kind[] kinds = [.. SpecialKinds, Kind.Identifier];

        for (int caseIndex = 0; caseIndex < 96; caseIndex++)
        {
            using var stream = new MemoryStream();
            int fragmentCount = random.Next(0, 10);
            for (int fragmentIndex = 0; fragmentIndex < fragmentCount; fragmentIndex++)
            {
                if (random.Next(5) == 0)
                {
                    stream.Write(invalidBytes, 0, random.Next(1, invalidBytes.Length + 1));
                }
                else
                {
                    byte[] fragmentBytes = ScannerUTF8.Encode(fragments[random.Next(fragments.Length)]);
                    stream.Write(fragmentBytes);
                }
            }

            byte[] bytes = stream.ToArray();
            int textIndex = AddPayload(texts, bytes, null);
            int nodePos = random.Next(bytes.Length + 1);
            int nodeEnd = random.Next(nodePos, bytes.Length + 1);
            Kind nodeKind = kinds[random.Next(kinds.Length)];
            OracleRange[]? existing = null;
            if (bytes.Length >= 4 && random.Next(4) == 0)
            {
                int rangePos = random.Next(bytes.Length - 3);
                int rangeEnd = random.Next(rangePos, bytes.Length + 1);
                existing =
                [
                    new OracleRange(
                        (short)Kind.MultiLineCommentTrivia,
                        rangePos,
                        rangeEnd,
                        random.Next(2) == 0),
                ];
            }

            cases.Add(new OracleCase(
                $"fuzz-{caseIndex}",
                textIndex,
                (short)nodeKind,
                nodePos,
                nodeEnd,
                existing,
                CheckStringOverload: false));
        }
    }

    private static int AddCorpusCases(Options options, List<TextPayload> texts, List<OracleCase> cases)
    {
        string manifestPath = Path.Combine(
            options.Repo,
            "eng",
            "oracle",
            "parse-corpus",
            "locked-corpus",
            "hono.sha256");
        Require(File.Exists(manifestPath), "Locked Hono manifest was not found.");
        string[] lines = File.ReadAllLines(manifestPath, Encoding.UTF8);
        var relativePaths = new List<string>(lines.Length);
        foreach (string line in lines)
        {
            if (line.Length == 0)
            {
                continue;
            }

            string[] fields = line.Split("  ", 2, StringSplitOptions.None);
            Require(fields.Length == 2 && fields[1].Length > 0, "Invalid locked Hono manifest line.");
            relativePaths.Add(fields[1]);
        }

        Require(relativePaths.Count == 157, $"Expected 157 Hono manifest sources, found {relativePaths.Count}.");
        int added = 0;
        ReadOnlySpan<byte> marker = "/**"u8;
        foreach (string relativePath in relativePaths)
        {
            string fullPath = Path.Combine(
                options.HonoRoot!,
                relativePath.Replace('/', Path.DirectorySeparatorChar));
            Require(File.Exists(fullPath), $"Locked Hono source was not found: {relativePath}");
            byte[] bytes = File.ReadAllBytes(fullPath);
            string decoded = ScannerUTF8.Decode(bytes);
            string? text = ScannerUTF8.Encode(decoded).AsSpan().SequenceEqual(bytes) ? decoded : null;
            int textIndex = AddPayload(texts, bytes, text);

            var matches = new List<int>();
            int offset = 0;
            while (offset <= bytes.Length - marker.Length)
            {
                int found = bytes.AsSpan(offset).IndexOf(marker);
                if (found < 0)
                {
                    break;
                }

                matches.Add(offset + found);
                offset += found + marker.Length;
            }

            for (int matchIndex = 0; matchIndex < matches.Count; matchIndex++)
            {
                int commentStart = matches[matchIndex];
                int nodePos = FindContiguousLineStart(bytes, commentStart);
                Kind kind = (matchIndex & 1) == 0 ? Kind.Identifier : Kind.Parameter;
                cases.Add(new OracleCase(
                    $"{relativePath}#{matchIndex}",
                    textIndex,
                    (short)kind,
                    nodePos,
                    bytes.Length,
                    CommentRanges: null,
                    CheckStringOverload: matchIndex == 0 && text is not null));
                added++;
            }
        }

        Require(added > 0, "Locked Hono corpus contained no JSDoc markers.");
        return added;
    }

    private static int FindContiguousLineStart(byte[] bytes, int commentStart)
    {
        int position = commentStart;
        while (position > 0 && bytes[position - 1] is not ((byte)'\n' or (byte)'\r'))
        {
            if (bytes[position - 1] is not ((byte)' ' or (byte)'\t'))
            {
                return commentStart;
            }

            position--;
        }

        return position;
    }

    private static OracleRange[] InvokeCSharp(
        NodeFactory factory,
        OracleCase item,
        TextPayload payload,
        bool useStringOverload)
    {
        Node node = CreateNode(factory, (Kind)item.NodeKind);
        node.Loc = new TextRange(item.NodePos, item.NodeEnd);
        List<CommentRange>? existing = null;
        if (item.CommentRanges is not null)
        {
            existing = new List<CommentRange>(item.CommentRanges.Length);
            foreach (OracleRange range in item.CommentRanges)
            {
                existing.Add(new CommentRange((Kind)range.Kind, range.Pos, range.End, range.HasTrailingNewLine));
            }
        }

        List<CommentRange> result = useStringOverload
            ? ParserUtilities.GetJSDocCommentRanges(factory, existing, node, payload.Text!)
            : ParserUtilities.GetJSDocCommentRanges(factory, existing, node, SourceTextBytes.Wrap(payload.Bytes));
        return result
            .Select(range => new OracleRange(
                (short)range.Kind,
                range.Pos,
                range.End,
                range.HasTrailingNewLine))
            .ToArray();
    }

    private static Node CreateNode(NodeFactory factory, Kind kind)
    {
        return kind switch
        {
            Kind.Parameter => factory.NewParameterDeclaration(null, null, factory.NewIdentifier("p"), null, null, null),
            Kind.TypeParameter => factory.NewTypeParameterDeclaration(null, factory.NewIdentifier("T"), null, null, null),
            Kind.FunctionExpression => factory.NewFunctionExpression(null, null, null, null, null, null, null, null),
            Kind.ArrowFunction => factory.NewArrowFunction(null, null, null, null, null, null, null),
            Kind.ParenthesizedExpression => factory.NewParenthesizedExpression(factory.NewIdentifier("x")),
            Kind.VariableDeclaration => factory.NewVariableDeclaration(factory.NewIdentifier("v"), null, null, null),
            Kind.ExportSpecifier => factory.NewExportSpecifier(false, null, factory.NewIdentifier("x")),
            _ => factory.NewIdentifier("x"),
        };
    }

    private static void VerifyScannerSourceBytesReuse()
    {
        var factory = new NodeFactory();
        const string Text = "é😀\n/** scanner view */";
        byte[] encoded = ScannerUTF8.Encode(Text);
        var scanner = new ScannerClass();
        scanner.SetText(Text);
        SourceTextBytes view = scanner.SourceBytes();
        Require(view.AsSpan().SequenceEqual(encoded), "Scanner.SourceBytes() did not retain the encoded source bytes.");

        Node node = factory.NewIdentifier("x");
        node.Loc = new TextRange(6, encoded.Length);
        List<CommentRange> expected = ParserUtilities.GetJSDocCommentRanges(factory, null, node, Text);
        Require(expected.Count == 1 && expected[0].Pos == 7, "Unexpected UTF-8 JSDoc range fixture result.");

        scanner.Reset();
        List<CommentRange> actual = ParserUtilities.GetJSDocCommentRanges(factory, null, node, view);
        Require(
            actual.Count == 1 && actual[0].Pos == 7 && actual[0].End == encoded.Length,
            "Scanner.SourceBytes() view changed after scanner reset or produced a different range.");
    }

    private static AllocationResult VerifyByteViewAllocation(NodeFactory factory)
    {
        const string Prefix = "/** doc */ ";
        string text = Prefix + new string('x', 256 * 1024);
        byte[] encoded = ScannerUTF8.Encode(text);
        SourceTextBytes view = SourceTextBytes.Wrap(encoded);
        Node node = factory.NewIdentifier("x");
        node.Loc = new TextRange(0, encoded.Length);
        var ranges = new List<CommentRange>(4);

        for (int index = 0; index < 4; index++)
        {
            ranges.Clear();
            _ = ParserUtilities.GetJSDocCommentRanges(factory, ranges, node, view);
            ranges.Clear();
            _ = ParserUtilities.GetJSDocCommentRanges(factory, ranges, node, text);
        }

        ranges.Clear();
        long beforeByte = GC.GetAllocatedBytesForCurrentThread();
        for (int index = 0; index < AllocationIterations; index++)
        {
            ranges.Clear();
            List<CommentRange> result = ParserUtilities.GetJSDocCommentRanges(factory, ranges, node, view);
            Require(result.Count == 1, "Byte-view allocation fixture did not retain its JSDoc range.");
        }

        long byteViewBytes = GC.GetAllocatedBytesForCurrentThread() - beforeByte;

        ranges.Clear();
        long beforeString = GC.GetAllocatedBytesForCurrentThread();
        for (int index = 0; index < AllocationIterations; index++)
        {
            ranges.Clear();
            List<CommentRange> result = ParserUtilities.GetJSDocCommentRanges(factory, ranges, node, text);
            Require(result.Count == 1, "String allocation fixture did not retain its JSDoc range.");
        }

        long stringBytes = GC.GetAllocatedBytesForCurrentThread() - beforeString;
        Require(
            byteViewBytes < 64 * 1024,
            $"Byte-view GetJSDocCommentRanges allocated {byteViewBytes} bytes over {AllocationIterations} calls for a {encoded.Length}-byte source.");
        Require(
            stringBytes >= (long)AllocationIterations * encoded.Length,
            $"String GetJSDocCommentRanges unexpectedly allocated only {stringBytes} bytes over {AllocationIterations} calls.");
        return new AllocationResult(byteViewBytes, stringBytes);
    }

    private static void VerifyWithJsDocIntegration()
    {
        const string JavaScriptSource = "/** @deprecated Legacy */\nconst value = 1;";
        SourceFile javascript = ParseWholeFile("/oracle/input.js", JavaScriptSource, ScriptKind.JS);
        Node javascriptTarget = javascript.Statements!.Nodes![0];
        Node[] javascriptDocs = javascript.ResolveJSDoc(javascriptTarget)
            ?? throw new InvalidOperationException("WithJSDoc did not attach JavaScript JSDoc through Scanner.SourceBytes().");
        Require(javascriptDocs.Length == 1 && javascriptDocs[0].Kind == Kind.JSDoc, "Unexpected JavaScript JSDoc node.");
        Require((javascriptTarget.Flags & NodeFlags.HasJSDoc) != 0, "WithJSDoc did not preserve HasJSDoc.");
        Require(
            (javascriptTarget.Flags & NodeFlags.PossiblyContainsDeprecatedTag) != 0,
            "WithJSDoc did not preserve deprecated-tag flags.");

        const string TypeScriptSource = "/** See {@link Foo}. */\nconst value = 1;";
        SourceFile typescript = ParseWholeFile("/oracle/input.ts", TypeScriptSource, ScriptKind.TS);
        Node typescriptTarget = typescript.Statements!.Nodes![0];
        Node[] typescriptDocs = typescript.ResolveJSDoc(typescriptTarget)
            ?? throw new InvalidOperationException("WithJSDoc did not eagerly attach TypeScript link JSDoc.");
        Require(typescriptDocs.Length == 1 && typescriptDocs[0].Kind == Kind.JSDoc, "Unexpected TypeScript JSDoc node.");
    }

    private static SourceFile ParseWholeFile(string fileName, string source, ScriptKind scriptKind)
    {
        var options = new SourceFileParseOptions
        {
            FileName = new RootedFilePath(fileName),
            PathKey = new PathKey(fileName),
        };
        return Parser.ParseSourceFile(options, source, scriptKind);
    }

    private static async Task<OracleResponse[]> RunGoOracleAsync(Options options, OracleRequest request)
    {
        string temporaryDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-docranges-verify-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(temporaryDirectory);
        try
        {
            string replacedPath = options.TscRoot.Replace('\\', '/');
            string goMod = string.Concat(
                "module github.com/microsoft/TypeScript/tsc/docrangesverify\n\n",
                "go 1.27\n\n",
                "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n",
                "replace github.com/microsoft/TypeScript/tsc => ",
                JsonSerializer.Serialize(replacedPath),
                "\n");
            await File.WriteAllTextAsync(
                Path.Combine(temporaryDirectory, "go.mod"),
                goMod,
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            File.Copy(
                Path.Combine(options.TscRoot, "go.sum"),
                Path.Combine(temporaryDirectory, "go.sum"),
                overwrite: true);
            File.Copy(options.OracleSource, Path.Combine(temporaryDirectory, "main.go"), overwrite: true);

            string configuredGo = ResolveGo1274Executable();
            Dictionary<string, string?> environment = new()
            {
                ["CGO_ENABLED"] = "0",
                ["GOSUMDB"] = "off",
                ["GOTOOLCHAIN"] = Path.IsPathRooted(configuredGo) ? "local" : "go1.27.4",
                ["GOWORK"] = "off",
                ["GOPROXY"] = "off",
            };
            string oracleBinary = Path.Combine(
                temporaryDirectory,
                OperatingSystem.IsWindows() ? "docranges-oracle.exe" : "docranges-oracle");
            ProcessResult build = await RunProcessAsync(
                configuredGo,
                ["build", "-mod=mod", "-trimpath", "-o", oracleBinary, "."],
                temporaryDirectory,
                environment,
                standardInput: null,
                timeoutMilliseconds: 120_000);
            if (build.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"Go oracle build failed (exit {build.ExitCode}).\n{build.StandardOutput}\n{build.StandardError}");
            }

            string input = JsonSerializer.Serialize(request, JsonOptions);
            ProcessResult run = await RunProcessAsync(
                oracleBinary,
                [],
                temporaryDirectory,
                environment,
                standardInput: input,
                timeoutMilliseconds: 120_000);
            if (run.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"Go oracle failed (exit {run.ExitCode}).\n{run.StandardOutput}\n{run.StandardError}");
            }

            return JsonSerializer.Deserialize<OracleResponse[]>(run.StandardOutput, JsonOptions)
                ?? throw new InvalidDataException("Go oracle returned no responses.");
        }
        finally
        {
            try
            {
                Directory.Delete(temporaryDirectory, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    private static async Task<ProcessResult> RunProcessAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        string workingDirectory,
        IReadOnlyDictionary<string, string?> environment,
        string? standardInput,
        int timeoutMilliseconds)
    {
        ProcessStartInfo startInfo = new()
        {
            FileName = fileName,
            WorkingDirectory = workingDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
        };
        foreach (string argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        foreach ((string key, string? value) in environment)
        {
            startInfo.Environment[key] = value;
        }

        using var process = new Process { StartInfo = startInfo };
        if (!process.Start())
        {
            throw new InvalidOperationException($"Failed to start process '{fileName}'.");
        }

        Task<string> outputTask = process.StandardOutput.ReadToEndAsync();
        Task<string> errorTask = process.StandardError.ReadToEndAsync();
        if (standardInput is not null)
        {
            await process.StandardInput.WriteAsync(standardInput);
        }

        process.StandardInput.Close();
        using var timeout = new CancellationTokenSource(timeoutMilliseconds);
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
            }

            throw new TimeoutException($"Process '{fileName}' exceeded {timeoutMilliseconds} ms.");
        }

        return new ProcessResult(process.ExitCode, await outputTask, await errorTask);
    }

    private static int AddStringText(List<TextPayload> texts, string text)
    {
        return AddPayload(texts, ScannerUTF8.Encode(text), text);
    }

    private static int AddPayload(List<TextPayload> texts, byte[] bytes, string? text)
    {
        texts.Add(new TextPayload(bytes, text));
        return texts.Count - 1;
    }

    private static void CompareRanges(string label, OracleRange[] expected, OracleRange[] actual)
    {
        Require(expected.Length == actual.Length, $"{label}: range count differs: expected {expected.Length}, actual {actual.Length}.");
        for (int index = 0; index < expected.Length; index++)
        {
            if (expected[index] != actual[index])
            {
                throw new InvalidOperationException(
                    $"{label}: range {index} differs: expected {expected[index]}, actual {actual[index]}.");
            }
        }
    }

    private static Options ParseOptions(string[] args)
    {
        string upstream = Path.Combine(".reference", "TypeScript", "tsc", "internal");
        string repo = ".";
        string oracle = Path.Combine("eng", "verify", "docranges", "upstream-oracle", "main.go");
        string? honoRoot = Environment.GetEnvironmentVariable("TSCS_GRAPH_CORPUS_HONO_ROOT");
        if (string.IsNullOrWhiteSpace(honoRoot))
        {
            honoRoot = Environment.GetEnvironmentVariable("TSCS_PARSE_CORPUS_HONO_ROOT");
        }

        for (int index = 0; index < args.Length; index += 2)
        {
            if (index + 1 >= args.Length)
            {
                throw new ArgumentException($"Option '{args[index]}' requires a value.");
            }

            switch (args[index])
            {
                case "--upstream":
                    upstream = args[index + 1];
                    break;
                case "--repo":
                    repo = args[index + 1];
                    break;
                case "--oracle":
                    oracle = args[index + 1];
                    break;
                case "--hono-root":
                    honoRoot = args[index + 1];
                    break;
                default:
                    throw new ArgumentException($"Unknown option '{args[index]}'.");
            }
        }

        string internalDirectory = Path.GetFullPath(upstream);
        Require(
            File.Exists(Path.Combine(internalDirectory, "parser", "utilities.go")),
            $"Upstream parser/utilities.go not found under '{internalDirectory}'.");
        string tscRoot = Directory.GetParent(internalDirectory)?.FullName
            ?? throw new InvalidOperationException("Unable to resolve the upstream tsc module root.");
        Require(File.Exists(Path.Combine(tscRoot, "go.mod")), "Upstream go.mod was not found.");
        Require(File.Exists(Path.Combine(tscRoot, "go.sum")), "Upstream go.sum was not found.");
        string oracleSource = Path.GetFullPath(oracle);
        Require(File.Exists(oracleSource), $"Go oracle source not found at '{oracleSource}'.");

        string? normalizedHono = string.IsNullOrWhiteSpace(honoRoot) ? null : Path.GetFullPath(honoRoot);
        if (normalizedHono is not null)
        {
            Require(Directory.Exists(normalizedHono), $"Hono root not found: {normalizedHono}");
        }

        return new Options(tscRoot, Path.GetFullPath(repo), oracleSource, normalizedHono);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private static string ResolveGo1274Executable()
    {
        string? configured = Environment.GetEnvironmentVariable("TSCS_GO1274");
        if (!string.IsNullOrEmpty(configured) && File.Exists(configured))
        {
            return configured;
        }

        string goOs = OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "darwin" : "linux";
        string goArch = RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 => "amd64",
            Architecture.Arm64 => "arm64",
            Architecture.X86 => "386",
            Architecture.Arm => "arm",
            _ => RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant(),
        };
        string executableName = OperatingSystem.IsWindows() ? "go.exe" : "go";
        string relative = Path.Combine(
            "golang.org",
            "toolchain@v0.0.1-go1.27.4." + goOs + "-" + goArch,
            "bin",
            executableName);
        var moduleCaches = new List<string>();
        string? configuredCache = Environment.GetEnvironmentVariable("GOMODCACHE");
        if (!string.IsNullOrEmpty(configuredCache))
        {
            moduleCaches.Add(configuredCache);
        }

        string? goPath = Environment.GetEnvironmentVariable("GOPATH");
        if (!string.IsNullOrEmpty(goPath))
        {
            foreach (string root in goPath.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                moduleCaches.Add(Path.Combine(root, "pkg", "mod"));
            }
        }

        string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrEmpty(userProfile))
        {
            moduleCaches.Add(Path.Combine(userProfile, "go", "pkg", "mod"));
        }

        foreach (string cache in moduleCaches)
        {
            string candidate = Path.Combine(cache, relative);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return "go";
    }

    private sealed record Options(string TscRoot, string Repo, string OracleSource, string? HonoRoot);

    private sealed record TextPayload(byte[] Bytes, string? Text);

    private sealed record OracleRange(short Kind, int Pos, int End, bool HasTrailingNewLine);

    private sealed record OracleCase(
        string Id,
        int TextIndex,
        short NodeKind,
        int NodePos,
        int NodeEnd,
        OracleRange[]? CommentRanges,
        bool CheckStringOverload);

    private sealed record OracleRequest(string[] Texts, OracleCase[] Cases);

    private sealed record OracleResponse(string Id, OracleRange[]? Ranges);

    private sealed record ProcessResult(int ExitCode, string StandardOutput, string StandardError);

    private sealed record AllocationResult(long ByteViewBytes, long StringBytes);
}
