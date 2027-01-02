// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/ls/selectionranges.go, tsc/internal/ls/lsconv/converters.go, and
// tsc/internal/lsp/lsproto/lsp_generated.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: standalone verification of smart selection ranges
// against the real Go algorithm over snapshots and locked Vue/Hono corpora.

using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using TypeScriptCS.Core;
using TypeScriptCS.Lsp.Documents;
using TypeScriptCS.Lsp.Protocol;
using TypeScriptCS.Lsp.SelectionRanges;
using TypeScriptCS.TsPath;
using TypeScriptCS.Vfs;
using Position = TypeScriptCS.Lsp.Protocol.Position;
using Range = TypeScriptCS.Lsp.Protocol.Range;
using VfsFileInfo = TypeScriptCS.Vfs.FileInfo;

namespace TypeScriptCS.Verify.LSPSelection;

internal static class Program
{
    private const string RequiredGoVersion = "go1.27.4";
    private const string ScenarioPath = "/src/selection.ts";
    private const string ScenarioUri = "file:///src/selection.ts";
    private const int NestingDepth = 120;
    private const int JsonMaxDepth = 4096;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        MaxDepth = JsonMaxDepth,
    };

    private static readonly LockedCorpusSpec VueSpec = new(
        "vue",
        125,
        "ac5197f7ec0860ef4fd810a1106aea12c2acc1f6d6915a7e6c0bd8eb0977431e",
        "c5a7fc52ed207d85555e614d6799ed62abf1d9a677fd2106bb6f72fd0c8c25b4");

    private static readonly LockedCorpusSpec HonoSpec = new(
        "hono",
        157,
        "377720eb9180b29f062f0c828c5ab118bce4bbb32bace3005b0a2b7c6b8dfc3c",
        "763e640bba81e83d1f3e4fd413e472f66d16f7e49e014f9c5691f76f24066bb5");

    private const string BasicSource = "const value = add(first, second);\n";

    private const string CrossLineSource =
        "function work(value: number) {\n" +
        "  const doubled = value * 2;\n" +
        "  return doubled;\n" +
        "}\n";

    private const string CommentsSource =
        "// leading comment\n" +
        "const value = 1; // trailing comment\n" +
        "/* block comment */\n";

    private const string LiteralTemplateSource =
        "const text = \"hello\";\n" +
        "const template = `a ${value} b`;\n" +
        "const plain = `raw`;\n";

    private const string UnicodeSource =
        "const emoji = \"😀\"; const café = emoji;\n" +
        "const 名 = \"汉字\";\n";

    private const string JsxSource =
        "const view = <View title=\"hello\">{items.map((item) => <span>{item}</span>)}</View>;\n";

    private const string MappedTypeSource =
        "type M<T> = {\n" +
        "  readonly [K in keyof T]?: T[K];\n" +
        "};\n";

    private const string SnapSource = "const target = object.property;\n";

    private static string DepthSource =>
        "const x = " + new string('(', NestingDepth) + "1" + new string(')', NestingDepth) + ";";

    private static int Main(string[] args)
    {
        try
        {
            string repositoryRoot = FindRepositoryRoot();
            Options options = ParseOptions(repositoryRoot, args);
            var checks = new Checks();

            VerifyBasicSelection(checks);
            VerifyEncodingPositions(checks);
            VerifyCrossLineSelection(checks);
            VerifyCommentsAndLiterals(checks);
            VerifyJsxSelection(checks);
            VerifyMappedTypeSelection(checks);
            VerifyNestedParentheses(checks);
            VerifySelectionRangeBuilderLimit(checks);
            VerifySnapshotLifecycle(checks);
            VerifyEmptyInputs(checks);

            var scenarios = new List<ScenarioInput>(BuildScenarios());
            int corpusFiles = 0;
            if (options.VueRoot is not null || options.HonoRoot is not null)
            {
                if (options.VueRoot is null || options.HonoRoot is null)
                {
                    throw new ArgumentException(
                        "Locked corpus verification requires both --vue-root and --hono-root.");
                }

                List<ScenarioInput> vue = LoadCorpusScenarios(repositoryRoot, VueSpec, options.VueRoot);
                List<ScenarioInput> hono = LoadCorpusScenarios(repositoryRoot, HonoSpec, options.HonoRoot);
                scenarios.AddRange(vue);
                scenarios.AddRange(hono);
                corpusFiles = vue.Count + hono.Count;
            }

            int fields = VerifyAgainstGo(repositoryRoot, options.Upstream, scenarios.ToArray(), checks);
            string corpusDetail = corpusFiles == 0
                ? "built-in scenarios only"
                : $"Vue 125 and Hono 157 locked corpus files, {corpusFiles} corpus scenarios";
            Console.WriteLine(
                $"Verified {checks.Count} LSP selection-range checks, including {fields} exact Go differential JSON fields "
                + $"across {scenarios.Count} scenarios ({corpusDetail}), with {RequiredGoVersion}.");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static void VerifyBasicSelection(Checks checks)
    {
        int firstStart = BasicSource.IndexOf("first", StringComparison.Ordinal);
        PositionInput position = PositionAtOffset(BasicSource, firstStart + 2, "utf-16");
        SelectionRangeResponse response = Provide(BasicSource, "utf-16", "typescript", position);
        SelectionRange[] chain = Chain(response, "basic call");
        ValidateChain(checks, chain, BasicSource, "utf-16", position, "basic call");

        checks.Equal(
            ToRangeInput(RangeForOffsets(BasicSource, firstStart, firstStart + 5, "utf-16")),
            ToRangeInput(chain[0].Range),
            "basic innermost identifier range");
        AssertContainsSpan(
            checks,
            chain,
            BasicSource,
            firstStart,
            BasicSource.IndexOf("second", StringComparison.Ordinal) + "second".Length,
            "utf-16",
            "argument list selection range");
        int callStart = BasicSource.IndexOf("add", StringComparison.Ordinal);
        AssertContainsSpan(
            checks,
            chain,
            BasicSource,
            callStart,
            BasicSource.IndexOf(')', callStart) + 1,
            "utf-16",
            "call expression selection range");
    }

    private static void VerifyEncodingPositions(Checks checks)
    {
        int cafeStart = UnicodeSource.IndexOf("café", StringComparison.Ordinal);
        PositionInput utf16 = PositionAtOffset(UnicodeSource, cafeStart + 1, "utf-16");
        PositionInput utf8 = PositionAtOffset(UnicodeSource, cafeStart + 1, "utf-8");
        SelectionRangeResponse response16 = Provide(UnicodeSource, "utf-16", "typescript", utf16);
        SelectionRangeResponse response8 = Provide(UnicodeSource, "utf-8", "typescript", utf8);
        SelectionRange[] chain16 = Chain(response16, "UTF-16 unicode");
        SelectionRange[] chain8 = Chain(response8, "UTF-8 unicode");
        ValidateChain(checks, chain16, UnicodeSource, "utf-16", utf16, "UTF-16 unicode");
        ValidateChain(checks, chain8, UnicodeSource, "utf-8", utf8, "UTF-8 unicode");
        checks.Equal(chain16.Length, chain8.Length, "encoding preserves selection chain depth");
        checks.Equal(
            ToRangeInput(RangeForOffsets(UnicodeSource, cafeStart, cafeStart + "café".Length, "utf-16")),
            ToRangeInput(chain16[0].Range),
            "UTF-16 identifier selection range");
        checks.Equal(
            ToRangeInput(RangeForOffsets(UnicodeSource, cafeStart, cafeStart + "café".Length, "utf-8")),
            ToRangeInput(chain8[0].Range),
            "UTF-8 identifier selection range");
        checks.Equal(
            chain8[0].Range.Start.Character - chain16[0].Range.Start.Character,
            2u,
            "UTF-8 start offset includes emoji byte delta");
        checks.Equal(
            chain8[0].Range.End.Character - chain16[0].Range.End.Character,
            3u,
            "UTF-8 end offset includes emoji and accented byte delta");
    }

    private static void VerifyCrossLineSelection(Checks checks)
    {
        int returnDoubled = CrossLineSource.LastIndexOf("doubled", StringComparison.Ordinal);
        PositionInput position = PositionAtOffset(CrossLineSource, returnDoubled + 2, "utf-16");
        SelectionRangeResponse response = Provide(CrossLineSource, "utf-16", "typescript", position);
        SelectionRange[] chain = Chain(response, "cross-line function");
        ValidateChain(checks, chain, CrossLineSource, "utf-16", position, "cross-line function");
        int openBrace = CrossLineSource.IndexOf('{');
        int closeBrace = CrossLineSource.LastIndexOf('}');
        AssertContainsSpan(
            checks,
            chain,
            CrossLineSource,
            openBrace,
            closeBrace + 1,
            "utf-16",
            "multi-line function body selection range");
        AssertContainsSpan(
            checks,
            chain,
            CrossLineSource,
            0,
            closeBrace + 1,
            "utf-16",
            "function declaration selection range");
        checks.True(
            chain[0].Range.Start.Line > chain[^1].Range.Start.Line,
            "cross-line selection expands to earlier source lines");
    }

    private static void VerifyCommentsAndLiterals(Checks checks)
    {
        int commentStart = CommentsSource.IndexOf("// trailing comment", StringComparison.Ordinal);
        int contentStart = commentStart + 2;
        int contentEnd = commentStart + "// trailing comment".Length;
        PositionInput commentPosition = PositionAtOffset(
            CommentsSource,
            CommentsSource.IndexOf("comment", contentStart, StringComparison.Ordinal) + 2,
            "utf-16");
        SelectionRangeResponse commentResponse = Provide(CommentsSource, "utf-16", "typescript", commentPosition);
        SelectionRange[] commentChain = Chain(commentResponse, "trailing comment");
        ValidateChain(checks, commentChain, CommentsSource, "utf-16", commentPosition, "trailing comment");
        AssertContainsSpan(
            checks,
            commentChain,
            CommentsSource,
            commentStart,
            contentEnd,
            "utf-16",
            "full trailing comment selection range");
        AssertContainsSpan(
            checks,
            commentChain,
            CommentsSource,
            contentStart,
            contentEnd,
            "utf-16",
            "trailing comment content selection range");

        int hello = LiteralTemplateSource.IndexOf("hello", StringComparison.Ordinal);
        PositionInput stringPosition = PositionAtOffset(LiteralTemplateSource, hello + 2, "utf-16");
        SelectionRange[] stringChain = Chain(
            Provide(LiteralTemplateSource, "utf-16", "typescript", stringPosition),
            "string literal");
        ValidateChain(checks, stringChain, LiteralTemplateSource, "utf-16", stringPosition, "string literal");
        checks.Equal(
            ToRangeInput(RangeForOffsets(LiteralTemplateSource, hello, hello + 5, "utf-16")),
            ToRangeInput(stringChain[0].Range),
            "string inner content selection range");
        AssertContainsSpan(
            checks,
            stringChain,
            LiteralTemplateSource,
            hello - 1,
            hello + 6,
            "utf-16",
            "quoted string selection range");

        int templateStart = LiteralTemplateSource.IndexOf("${value}", StringComparison.Ordinal);
        PositionInput templatePosition = PositionAtOffset(LiteralTemplateSource, templateStart + 3, "utf-16");
        SelectionRange[] templateChain = Chain(
            Provide(LiteralTemplateSource, "utf-16", "typescript", templatePosition),
            "template expression");
        ValidateChain(
            checks,
            templateChain,
            LiteralTemplateSource,
            "utf-16",
            templatePosition,
            "template expression");
        AssertContainsSpan(
            checks,
            templateChain,
            LiteralTemplateSource,
            templateStart,
            templateStart + "${value}".Length,
            "utf-16",
            "template substitution selection range");

        int rawStart = LiteralTemplateSource.IndexOf("raw", StringComparison.Ordinal);
        PositionInput rawPosition = PositionAtOffset(LiteralTemplateSource, rawStart + 1, "utf-16");
        SelectionRange[] rawChain = Chain(
            Provide(LiteralTemplateSource, "utf-16", "typescript", rawPosition),
            "no-substitution template");
        checks.Equal(
            ToRangeInput(RangeForOffsets(LiteralTemplateSource, rawStart, rawStart + 3, "utf-16")),
            ToRangeInput(rawChain[0].Range),
            "no-substitution template inner selection range");
    }

    private static void VerifyJsxSelection(Checks checks)
    {
        int attribute = JsxSource.IndexOf("title=\"hello\"", StringComparison.Ordinal);
        int hello = attribute + "title=\"".Length;
        PositionInput position = PositionAtOffset(JsxSource, hello + 2, "utf-16");
        SelectionRangeResponse response = Provide(JsxSource, "utf-16", "typescriptreact", position);
        SelectionRange[] chain = Chain(response, "JSX attribute");
        ValidateChain(checks, chain, JsxSource, "utf-16", position, "JSX attribute");
        checks.Equal(
            ToRangeInput(RangeForOffsets(JsxSource, hello, hello + 5, "utf-16")),
            ToRangeInput(chain[0].Range),
            "JSX string inner selection range");
        AssertContainsSpan(
            checks,
            chain,
            JsxSource,
            attribute,
            attribute + "title=\"hello\"".Length,
            "utf-16",
            "JSX attribute selection range");
        checks.True(chain.Length >= 5, "JSX selection chain includes enclosing syntax");
    }

    private static void VerifyMappedTypeSelection(Checks checks)
    {
        int bracket = MappedTypeSource.IndexOf('[');
        int k = MappedTypeSource.IndexOf('K', bracket, StringComparison.Ordinal);
        PositionInput position = PositionAtOffset(MappedTypeSource, k + 1, "utf-16");
        SelectionRangeResponse response = Provide(MappedTypeSource, "utf-16", "typescript", position);
        SelectionRange[] chain = Chain(response, "mapped type");
        ValidateChain(checks, chain, MappedTypeSource, "utf-16", position, "mapped type");
        AssertContainsSpan(
            checks,
            chain,
            MappedTypeSource,
            bracket,
            bracket + "[K in keyof T]".Length,
            "utf-16",
            "mapped type bracket group selection range");
        int readonlyStart = MappedTypeSource.IndexOf("readonly", StringComparison.Ordinal);
        AssertContainsSpan(
            checks,
            chain,
            MappedTypeSource,
            readonlyStart,
            MappedTypeSource.IndexOf(':', bracket),
            "utf-16",
            "mapped type left-hand group selection range");
    }

    private static void VerifyNestedParentheses(Checks checks)
    {
        string source = DepthSource;
        int one = "const x = ".Length + NestingDepth;
        PositionInput position = PositionAtOffset(source, one, "utf-16");
        SelectionRangeResponse response = Provide(source, "utf-16", "typescript", position);
        SelectionRange[] chain = Chain(response, "nested parentheses");
        checks.True(chain.Length > 100, "nested parentheses produce a deep selection chain");
        checks.Equal(
            ToRangeInput(RangeForOffsets(source, one, one + 1, "utf-16")),
            ToRangeInput(chain[0].Range),
            "deeply nested innermost range");
        checks.Equal(
            ToRangeInput(RangeForOffsets(source, 0, source.Length, "utf-16")),
            ToRangeInput(chain[^1].Range),
            "deeply nested outermost range retains full file range");
        ValidateChain(checks, chain, source, "utf-16", position, "nested parentheses");
    }

    private static void VerifySelectionRangeBuilderLimit(Checks checks)
    {
        var builder = new SelectionRangeService.SelectionRangeBuilder(999);
        var root = new SelectionRange
        {
            Range = new Range(new Position(0, 0), new Position(0, 1)),
        };
        for (uint index = 1; index <= 1200; index++)
        {
            builder.Push(new Range(new Position(index, 0), new Position(index, 1)));
        }

        var chain = new List<SelectionRange>();
        for (SelectionRange? current = builder.Build(root); current is not null; current = current.Parent)
        {
            chain.Add(current);
        }

        checks.Equal(1000, chain.Count, "selection builder caps parent depth at 1000 including root");
        checks.Equal(new Position(1200, 0), chain[0].Range.Start, "builder keeps newest range innermost");
        checks.Equal(new Position(1199, 0), chain[1].Range.Start, "builder retains reverse chronological parents");
        checks.Equal(new Position(202, 0), chain[^2].Range.Start, "builder drops oldest overwritten range");
        checks.True(ReferenceEquals(root, chain[^1]), "builder retains original root as outermost parent");
    }

    private static void VerifySnapshotLifecycle(Checks checks)
    {
        const string path = "/src/live.ts";
        const string disk = "const disk = 1;\n";
        const string live = "const live = 2;\n";
        const string next = "const next = 3;\n";
        const string reopened = "const reopened = 4;\n";
        DocumentUri uri = FileUri(path);
        var fileSystem = new MemoryFS(new Dictionary<string, string> { [path] = disk }, caseSensitive: false);
        var store = new DocumentSnapshotStore(fileSystem, PositionEncodingKind.UTF16);
        var service = new SelectionRangeService(store);

        (_, DocumentSnapshot snapshot1, _) = store.ApplyChanges([Open(path, 1, live)]);
        SelectionRangeResponse first = service.ProvideSelectionRanges(
            snapshot1,
            uri,
            [new Position(0, 8)]);
        checks.Equal("live", LeafText(first, live), "open snapshot selects live identifier");

        (_, DocumentSnapshot snapshot2, _) = store.ApplyChanges([Change(path, 2, Whole(next))]);
        SelectionRangeResponse second = service.ProvideSelectionRanges(
            snapshot2,
            uri,
            [new Position(0, 8)]);
        checks.Equal("next", LeafText(second, next), "changed snapshot selects updated identifier");
        checks.Equal("live", LeafText(first, live), "old snapshot selection remains immutable");
        checks.Equal("next", LeafText(service.ProvideSelectionRanges(uri, [new Position(0, 8)]), next), "current snapshot lookup");

        (_, DocumentSnapshot snapshot3, _) = store.ApplyChanges([Close(path)]);
        SelectionRangeResponse closed = service.ProvideSelectionRanges(
            snapshot3,
            uri,
            [new Position(0, 7)]);
        checks.Equal("disk", LeafText(closed, disk), "close restores disk selection");

        (_, DocumentSnapshot snapshot4, _) = store.ApplyChanges([Open(path, 5, reopened)]);
        checks.Equal(
            "reopened",
            LeafText(service.ProvideSelectionRanges(snapshot4, uri, [new Position(0, 9)]), reopened),
            "reopened document selects new identifier");
        checks.Equal("next", LeafText(second, next), "close does not mutate prior snapshot");
    }

    private static void VerifyEmptyInputs(Checks checks)
    {
        SelectionRangeResponse emptyText = Provide(string.Empty, "utf-16", "typescript", P(0, 0));
        SelectionRange[] chain = Chain(emptyText, "empty document");
        checks.Equal(1, chain.Length, "empty document has full-file root selection");
        checks.Equal(new RangeInput(), ToRangeInput(chain[0].Range), "empty document root range is zero");
        checks.True(chain[0].Parent is null, "empty document root has no parent");

        SelectionRangeResponse noPositions = Provide(BasicSource, "utf-16", "typescript");
        checks.True(noPositions.SelectionRanges is not null, "empty position list returns non-null array");
        checks.Equal(0, noPositions.SelectionRanges?.Length ?? -1, "empty position list returns empty array");
    }

    private static int VerifyAgainstGo(
        string repositoryRoot,
        string upstreamInternal,
        ScenarioInput[] scenarios,
        Checks checks)
    {
        ScenarioOutput[] local = scenarios.Select(BuildScenario).ToArray();
        OracleEnvelope oracle = RunOracle(repositoryRoot, upstreamInternal, scenarios);
        if (!string.Equals(oracle.GoVersion, RequiredGoVersion, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Go oracle ran with {oracle.GoVersion}, expected {RequiredGoVersion}.");
        }

        if (oracle.Results.Length != local.Length)
        {
            throw new InvalidOperationException(
                $"Go oracle returned {oracle.Results.Length} results for {local.Length} scenarios.");
        }

        int fields = 0;
        for (int index = 0; index < scenarios.Length; index++)
        {
            ScenarioOutput localResult = local[index];
            ScenarioOutput oracleResult = oracle.Results[index];
            string localJson = JsonSerializer.Serialize(localResult, JsonOptions);
            string oracleJson = JsonSerializer.Serialize(oracleResult, JsonOptions);
            JsonNode? localNode = JsonNode.Parse(
                localJson,
                documentOptions: new JsonDocumentOptions { MaxDepth = JsonMaxDepth });
            JsonNode? oracleNode = JsonNode.Parse(
                oracleJson,
                documentOptions: new JsonDocumentOptions { MaxDepth = JsonMaxDepth });
            if (!JsonNode.DeepEquals(localNode, oracleNode))
            {
                throw new InvalidOperationException(
                    $"Go selection-range mismatch for '{scenarios[index].Name}'.{Environment.NewLine}"
                    + $"C#: {Truncate(localJson)}{Environment.NewLine}Go: {Truncate(oracleJson)}");
            }

            fields += 1;
            if (localResult.SelectionRanges is { } ranges)
            {
                foreach (SelectionRangeOutput range in ranges)
                {
                    fields += CountSelectionFields(range);
                }
            }
        }

        checks.Add(fields);
        return fields;
    }

    private static int CountSelectionFields(SelectionRangeOutput range)
    {
        return 4 + (range.Parent is null ? 0 : 1 + CountSelectionFields(range.Parent));
    }

    private static ScenarioOutput BuildScenario(ScenarioInput scenario)
    {
        var store = new DocumentSnapshotStore(
            new MemoryFS([], caseSensitive: false),
            new PositionEncodingKind(scenario.PositionEncoding));
        (_, DocumentSnapshot snapshot, _) = store.ApplyChanges(
            [Open(ScenarioPath, 1, scenario.Text, scenario.LanguageKind)]);
        var service = new SelectionRangeService(store);
        Position[] positions = scenario.Positions
            .Select(static position => new Position(position.Line, position.Character))
            .ToArray();
        SelectionRangeResponse response = service.ProvideSelectionRanges(snapshot, FileUri(ScenarioPath), positions);
        return new ScenarioOutput
        {
            Name = scenario.Name,
            SelectionRanges = response.SelectionRanges?.Select(ToOutput).ToArray(),
        };
    }

    private static SelectionRangeOutput ToOutput(SelectionRange range)
    {
        return new SelectionRangeOutput
        {
            Range = ToRangeInput(range.Range),
            Parent = range.Parent is null ? null : ToOutput(range.Parent),
        };
    }

    private static ScenarioInput[] BuildScenarios()
    {
        var scenarios = new List<ScenarioInput>();
        int first = BasicSource.IndexOf("first", StringComparison.Ordinal);
        AddScenario(scenarios, "basic-call", BasicSource, "utf-16", "typescript",
            PositionAtOffset(BasicSource, first + 2, "utf-16"),
            PositionAtOffset(BasicSource, first + 5, "utf-16"),
            PositionAtOffset(BasicSource, BasicSource.IndexOf("value", StringComparison.Ordinal) + 3, "utf-16"));

        int returnDoubled = CrossLineSource.LastIndexOf("doubled", StringComparison.Ordinal);
        AddScenario(scenarios, "cross-line-function", CrossLineSource, "utf-16", "typescript",
            PositionAtOffset(CrossLineSource, returnDoubled + 2, "utf-16"),
            PositionAtOffset(CrossLineSource, CrossLineSource.IndexOf('{') + 1, "utf-16"));

        int trailing = CommentsSource.IndexOf("// trailing comment", StringComparison.Ordinal);
        AddScenario(scenarios, "comments", CommentsSource, "utf-16", "typescript",
            PositionAtOffset(CommentsSource, CommentsSource.IndexOf("leading", StringComparison.Ordinal) + 2, "utf-16"),
            PositionAtOffset(CommentsSource, trailing + 5, "utf-16"),
            PositionAtOffset(CommentsSource, CommentsSource.IndexOf("block", StringComparison.Ordinal) + 2, "utf-16"));

        int hello = LiteralTemplateSource.IndexOf("hello", StringComparison.Ordinal);
        int interpolation = LiteralTemplateSource.IndexOf("${value}", StringComparison.Ordinal);
        int raw = LiteralTemplateSource.IndexOf("raw", StringComparison.Ordinal);
        AddScenario(scenarios, "literals-template", LiteralTemplateSource, "utf-16", "typescript",
            PositionAtOffset(LiteralTemplateSource, hello + 2, "utf-16"),
            PositionAtOffset(LiteralTemplateSource, interpolation + 3, "utf-16"),
            PositionAtOffset(LiteralTemplateSource, raw + 1, "utf-16"));

        int cafe = UnicodeSource.IndexOf("café", StringComparison.Ordinal);
        int cjk = UnicodeSource.IndexOf('名', StringComparison.Ordinal);
        AddScenario(scenarios, "unicode-utf16", UnicodeSource, "utf-16", "typescript",
            PositionAtOffset(UnicodeSource, cafe + 1, "utf-16"),
            PositionAtOffset(UnicodeSource, cjk, "utf-16"));
        AddScenario(scenarios, "unicode-utf8", UnicodeSource, "utf-8", "typescript",
            PositionAtOffset(UnicodeSource, cafe + 1, "utf-8"),
            PositionAtOffset(UnicodeSource, cjk, "utf-8"));

        int attribute = JsxSource.IndexOf("title=\"hello\"", StringComparison.Ordinal);
        int jsxHello = attribute + "title=\"".Length;
        int items = JsxSource.IndexOf("items", StringComparison.Ordinal);
        int innerItem = JsxSource.LastIndexOf("item", StringComparison.Ordinal);
        AddScenario(scenarios, "jsx", JsxSource, "utf-16", "typescriptreact",
            PositionAtOffset(JsxSource, jsxHello + 2, "utf-16"),
            PositionAtOffset(JsxSource, items + 2, "utf-16"),
            PositionAtOffset(JsxSource, innerItem + 2, "utf-16"));

        int bracket = MappedTypeSource.IndexOf('[');
        int mappedK = MappedTypeSource.IndexOf('K', bracket, StringComparison.Ordinal);
        AddScenario(scenarios, "mapped-type", MappedTypeSource, "utf-16", "typescript",
            PositionAtOffset(MappedTypeSource, mappedK + 1, "utf-16"),
            PositionAtOffset(MappedTypeSource, MappedTypeSource.IndexOf("readonly", StringComparison.Ordinal) + 3, "utf-16"),
            PositionAtOffset(MappedTypeSource, MappedTypeSource.IndexOf('?', bracket), "utf-16"));

        int snapObjectEnd = SnapSource.IndexOf("object", StringComparison.Ordinal) + "object".Length;
        AddScenario(scenarios, "snap-touching-name", SnapSource, "utf-16", "typescript",
            PositionAtOffset(SnapSource, snapObjectEnd, "utf-16"),
            PositionAtOffset(SnapSource, SnapSource.IndexOf("property", StringComparison.Ordinal) + 2, "utf-16"),
            PositionAtOffset(SnapSource, "const ".Length, "utf-16"));

        string depth = DepthSource;
        AddScenario(scenarios, "nested-parentheses", depth, "utf-16", "typescript",
            PositionAtOffset(depth, "const x = ".Length + NestingDepth, "utf-16"));
        AddScenario(scenarios, "empty", string.Empty, "utf-16", "typescript", P(0, 0));
        return scenarios.ToArray();
    }

    private static void AddScenario(
        List<ScenarioInput> scenarios,
        string name,
        string text,
        string encoding,
        string languageKind,
        params PositionInput[] positions)
    {
        scenarios.Add(new ScenarioInput
        {
            Name = name,
            PositionEncoding = encoding,
            LanguageKind = languageKind,
            Text = text,
            Positions = positions,
        });
    }

    private static List<ScenarioInput> LoadCorpusScenarios(
        string repositoryRoot,
        LockedCorpusSpec spec,
        string requestedRoot)
    {
        string root = Path.GetFullPath(requestedRoot);
        if (!Directory.Exists(root))
        {
            throw new DirectoryNotFoundException($"Locked {spec.Label} corpus root does not exist: {root}");
        }

        string manifestPath = Path.Combine(
            repositoryRoot,
            "eng",
            "oracle",
            "parse-corpus",
            "locked-corpus",
            spec.Label + ".sha256");
        string[] lines = File.ReadAllLines(manifestPath, new UTF8Encoding(false));
        var manifest = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (string line in lines)
        {
            if (line.Length <= 66 || line[64] != ' ' || line[65] != ' ')
            {
                throw new InvalidDataException($"Invalid locked manifest entry for {spec.Label}.");
            }

            string hash = line[..64];
            string relative = line[66..];
            if (!manifest.TryAdd(relative, hash))
            {
                throw new InvalidDataException($"Duplicate manifest path '{relative}' for {spec.Label}.");
            }
        }

        if (manifest.Count != spec.ExpectedCount)
        {
            throw new InvalidDataException(
                $"Locked {spec.Label} manifest has {manifest.Count} entries; expected {spec.ExpectedCount}.");
        }

        string canonical = string.Concat(manifest.Select(static entry => entry.Value + "  " + entry.Key + "\n"));
        string treeHash = Sha256Hex(Encoding.UTF8.GetBytes(canonical));
        if (treeHash != spec.ExpectedTreeSha256)
        {
            throw new InvalidDataException(
                $"Locked {spec.Label} tree SHA256 mismatch: expected {spec.ExpectedTreeSha256}, got {treeHash}.");
        }

        string configHash = Sha256Hex(File.ReadAllBytes(Path.Combine(root, "tsconfig.json")));
        if (configHash != spec.ExpectedConfigSha256)
        {
            throw new InvalidDataException(
                $"Locked {spec.Label} tsconfig SHA256 mismatch: expected {spec.ExpectedConfigSha256}, got {configHash}.");
        }

        HashSet<string> actual = EnumerateSourceFiles(root);
        if (!actual.SetEquals(manifest.Keys))
        {
            throw new InvalidDataException($"Locked {spec.Label} source file set does not match its manifest.");
        }

        var scenarios = new List<ScenarioInput>(manifest.Count);
        foreach ((string relative, string expectedHash) in manifest)
        {
            string fullPath = Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
            byte[] bytes = File.ReadAllBytes(fullPath);
            if (Sha256Hex(bytes) != expectedHash)
            {
                throw new InvalidDataException($"Locked {spec.Label} source SHA256 mismatch for '{relative}'.");
            }

            string text = DecodeText(bytes);
            string extension = Path.GetExtension(fullPath).ToLowerInvariant();
            scenarios.Add(new ScenarioInput
            {
                Name = spec.Label + "/" + relative,
                PositionEncoding = "utf-16",
                LanguageKind = extension == ".tsx" ? "typescriptreact" : "typescript",
                Text = text,
                Positions = BuildCorpusPositions(text),
            });
        }

        return scenarios;
    }

    private static PositionInput[] BuildCorpusPositions(string text)
    {
        var lineLengths = new List<int>();
        int lineStart = 0;
        for (int index = 0; index < text.Length; index++)
        {
            char ch = text[index];
            if (ch == '\r')
            {
                lineLengths.Add(index - lineStart);
                if (index + 1 < text.Length && text[index + 1] == '\n')
                {
                    index++;
                }

                lineStart = index + 1;
            }
            else if (ch == '\n')
            {
                lineLengths.Add(index - lineStart);
                lineStart = index + 1;
            }
        }

        lineLengths.Add(text.Length - lineStart);
        int count = lineLengths.Count;
        var selectedLines = new SortedSet<int>
        {
            0,
            (count - 1) / 4,
            (count - 1) / 2,
            ((count - 1) * 3) / 4,
            count - 1,
        };
        var positions = new List<PositionInput>();
        var seen = new HashSet<(uint Line, uint Character)>();
        void Add(uint line, uint character)
        {
            if (seen.Add((line, character)))
            {
                positions.Add(P(line, character));
            }
        }

        Add(0, 0);
        foreach (int line in selectedLines)
        {
            uint length = (uint)lineLengths[line];
            Add((uint)line, length / 2);
            if (line == 0 || line == count - 1)
            {
                Add((uint)line, length);
            }
        }

        return positions.ToArray();
    }

    private static HashSet<string> EnumerateSourceFiles(string root)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        var stack = new System.Collections.Generic.Stack<string>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            string directory = stack.Pop();
            foreach (string path in Directory.EnumerateFiles(directory))
            {
                if (Path.GetExtension(path).ToLowerInvariant() is ".ts" or ".tsx" or ".mts" or ".cts")
                {
                    result.Add(Path.GetRelativePath(root, path).Replace('\\', '/'));
                }
            }

            foreach (string child in Directory.EnumerateDirectories(directory))
            {
                string name = Path.GetFileName(child);
                if (name.Equals("node_modules", StringComparison.OrdinalIgnoreCase)
                    || name.Equals(".git", StringComparison.OrdinalIgnoreCase)
                    || (File.GetAttributes(child) & FileAttributes.ReparsePoint) != 0)
                {
                    continue;
                }

                stack.Push(child);
            }
        }

        return result;
    }

    private static OracleEnvelope RunOracle(
        string repositoryRoot,
        string upstreamInternal,
        ScenarioInput[] scenarios)
    {
        string tscRoot = Directory.GetParent(upstreamInternal)?.FullName
            ?? throw new DirectoryNotFoundException("Upstream internal directory has no parent tsc root.");
        string packageDirectory = Path.Combine(upstreamInternal, "ls");
        string runDirectory = Path.Combine(
            repositoryRoot,
            ".scratch",
            "lspselection-oracle",
            Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(runDirectory);

        string requestPath = Path.Combine(runDirectory, "requests.json");
        string responsePath = Path.Combine(runDirectory, "response.json");
        File.WriteAllText(
            requestPath,
            JsonSerializer.Serialize(new OracleRequest { Scenarios = scenarios }, JsonOptions),
            new UTF8Encoding(false));

        var replacements = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string existingTest in Directory.GetFiles(packageDirectory, "*_test.go"))
        {
            replacements[Path.GetFullPath(existingTest)] = string.Empty;
        }

        string oracleSource = Path.Combine(
            repositoryRoot,
            "eng",
            "verify",
            "lspselection",
            "oracle",
            "oracle_test.go");
        replacements[Path.GetFullPath(Path.Combine(packageDirectory, "lspselection_oracle_test.go"))] =
            Path.GetFullPath(oracleSource);
        string overlayPath = Path.Combine(runDirectory, "overlay.json");
        File.WriteAllText(
            overlayPath,
            JsonSerializer.Serialize(new { Replace = replacements }),
            new UTF8Encoding(false));

        string goExecutable = Environment.GetEnvironmentVariable("TSCS_GO1274") is { Length: > 0 } configured
            ? configured
            : "go";
        var startInfo = new ProcessStartInfo
        {
            FileName = goExecutable,
            WorkingDirectory = tscRoot,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        startInfo.ArgumentList.Add("test");
        startInfo.ArgumentList.Add("-overlay");
        startInfo.ArgumentList.Add(overlayPath);
        startInfo.ArgumentList.Add("-run");
        startInfo.ArgumentList.Add("^TestLSPSelectionOracle$");
        startInfo.ArgumentList.Add("-count=1");
        startInfo.ArgumentList.Add("./internal/ls");
        startInfo.Environment["GOTOOLCHAIN"] = RequiredGoVersion;
        startInfo.Environment["GOWORK"] = "off";
        startInfo.Environment["GOPROXY"] = "off";
        startInfo.Environment["GOSUMDB"] = "off";
        startInfo.Environment["GOFLAGS"] = "-mod=readonly";
        startInfo.Environment["LSPSELECTION_ORACLE_INPUT"] = requestPath;
        startInfo.Environment["LSPSELECTION_ORACLE_OUTPUT"] = responsePath;

        using var process = new Process { StartInfo = startInfo };
        if (!process.Start())
        {
            throw new InvalidOperationException("Failed to start the Go selection-range oracle.");
        }

        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(300));
        try
        {
            process.WaitForExitAsync(timeout.Token).GetAwaiter().GetResult();
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("Go selection-range oracle did not finish within 300 seconds.");
        }

        string stdout = stdoutTask.GetAwaiter().GetResult();
        string stderr = stderrTask.GetAwaiter().GetResult();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"Go selection-range oracle failed with exit code {process.ExitCode}.{Environment.NewLine}"
                + $"stdout: {Truncate(stdout)}{Environment.NewLine}stderr: {Truncate(stderr)}");
        }

        return JsonSerializer.Deserialize<OracleEnvelope>(File.ReadAllText(responsePath), JsonOptions)
            ?? throw new InvalidDataException("Go selection-range oracle returned an empty JSON response.");
    }

    private static SelectionRangeResponse Provide(
        string text,
        string encoding,
        string languageKind,
        params PositionInput[] positions)
    {
        var store = new DocumentSnapshotStore(
            new MemoryFS([], caseSensitive: false),
            new PositionEncodingKind(encoding));
        (_, DocumentSnapshot snapshot, _) = store.ApplyChanges([Open(ScenarioPath, 1, text, languageKind)]);
        var service = new SelectionRangeService(store);
        return service.ProvideSelectionRanges(
            snapshot,
            FileUri(ScenarioPath),
            positions.Select(static position => new Position(position.Line, position.Character)).ToArray());
    }

    private static SelectionRange[] Chain(SelectionRangeResponse response, string name)
    {
        SelectionRange[] selections = response.SelectionRanges
            ?? throw new InvalidOperationException($"{name}: expected non-null selection range array.");
        if (selections.Length != 1 || selections[0] is null)
        {
            throw new InvalidOperationException($"{name}: expected one selection range.");
        }

        var chain = new List<SelectionRange>();
        for (SelectionRange? current = selections[0]; current is not null; current = current.Parent)
        {
            chain.Add(current);
        }

        return chain.ToArray();
    }

    private static void ValidateChain(
        Checks checks,
        SelectionRange[] chain,
        string text,
        string encoding,
        PositionInput requestedPosition,
        string name)
    {
        checks.True(chain.Length > 0, $"{name}: selection chain is non-empty");
        var requested = new Position(requestedPosition.Line, requestedPosition.Character);
        checks.True(Contains(chain[0].Range, requested), $"{name}: innermost range contains requested position");
        for (int index = 0; index < chain.Length; index++)
        {
            Range current = chain[index].Range;
            checks.True(Contains(current, requested), $"{name}: range {index} contains requested position");
            if (index > 0)
            {
                Range parent = chain[index - 1].Range;
                checks.True(current != parent, $"{name}: adjacent ranges {index - 1}/{index} differ");
                checks.True(
                    current.Start.Compare(parent.Start) <= 0 && current.End.Compare(parent.End) >= 0,
                    $"{name}: parent range {index - 1} contains child range {index}");
            }
        }

        checks.Equal(
            ToRangeInput(RangeForOffsets(text, 0, text.Length, encoding)),
            ToRangeInput(chain[^1].Range),
            $"{name}: outermost range covers full document");
    }

    private static void AssertContainsSpan(
        Checks checks,
        SelectionRange[] chain,
        string text,
        int start,
        int end,
        string encoding,
        string name)
    {
        RangeInput expected = ToRangeInput(RangeForOffsets(text, start, end, encoding));
        checks.True(
            chain.Any(range => ToRangeInput(range.Range) == expected),
            $"{name}: expected range was not present");
    }

    private static string LeafText(SelectionRangeResponse response, string text)
    {
        SelectionRange[] chain = Chain(response, "snapshot lifecycle");
        return SliceRange(text, chain[0].Range);
    }

    private static string SliceRange(string text, Range range)
    {
        int start = Utf16OffsetAt(text, range.Start.Line, range.Start.Character);
        int end = Utf16OffsetAt(text, range.End.Line, range.End.Character);
        return text[start..end];
    }

    private static int Utf16OffsetAt(string text, uint line, uint character)
    {
        uint currentLine = 0;
        int index = 0;
        while (index < text.Length && currentLine < line)
        {
            if (text[index] == '\r')
            {
                if (index + 1 < text.Length && text[index + 1] == '\n')
                {
                    index++;
                }

                currentLine++;
            }
            else if (text[index] == '\n')
            {
                currentLine++;
            }

            index++;
        }

        return Math.Min(text.Length, index + (int)Math.Min(character, (uint)Math.Max(0, text.Length - index)));
    }

    private static bool Contains(Range range, Position position)
    {
        return range.Start.Compare(position) <= 0 && range.End.Compare(position) >= 0;
    }

    private static Range RangeForOffsets(string text, int startOffset, int endOffset, string encoding)
    {
        return new Range(
            PositionAtOffset(text, startOffset, encoding).ToPosition(),
            PositionAtOffset(text, endOffset, encoding).ToPosition());
    }

    private static PositionInput PositionAtOffset(string text, int offset, string encoding)
    {
        offset = Math.Clamp(offset, 0, text.Length);
        int line = 0;
        int lineStart = 0;
        for (int index = 0; index < offset; index++)
        {
            if (text[index] == '\r')
            {
                if (index + 1 < offset && text[index + 1] == '\n')
                {
                    index++;
                }

                line++;
                lineStart = index + 1;
            }
            else if (text[index] == '\n')
            {
                line++;
                lineStart = index + 1;
            }
        }

        string linePrefix = text[lineStart..offset];
        uint character = encoding == "utf-8"
            ? (uint)Encoding.UTF8.GetByteCount(linePrefix)
            : encoding == "utf-32"
                ? (uint)linePrefix.EnumerateRunes().Count()
                : (uint)linePrefix.Length;
        return P((uint)line, character);
    }

    private static RangeInput ToRangeInput(Range range)
    {
        return new RangeInput
        {
            Start = new PositionInput { Line = range.Start.Line, Character = range.Start.Character },
            End = new PositionInput { Line = range.End.Line, Character = range.End.Character },
        };
    }

    private static PositionInput P(uint line, uint character) => new() { Line = line, Character = character };

    private static Position ToPosition(this PositionInput input) => new(input.Line, input.Character);

    private static string Truncate(string value)
    {
        const int Limit = 4000;
        return value.Length <= Limit ? value : value[..Limit] + "...";
    }

    private static string Sha256Hex(byte[] bytes)
    {
        return Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    }

    private static string DecodeText(byte[] bytes)
    {
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            int length = (bytes.Length - 2) & ~1;
            return length == 0 ? string.Empty : new UnicodeEncoding(false, false, false).GetString(bytes, 2, length);
        }

        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            int length = (bytes.Length - 2) & ~1;
            return length == 0 ? string.Empty : new UnicodeEncoding(true, false, false).GetString(bytes, 2, length);
        }

        int start = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
        return start == bytes.Length ? string.Empty : new UTF8Encoding(false, false).GetString(bytes, start, bytes.Length - start);
    }

    private static string FindRepositoryRoot()
    {
        foreach (string start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            for (DirectoryInfo? directory = new(start); directory is not null; directory = directory.Parent)
            {
                if (File.Exists(Path.Combine(directory.FullName, "TypeScriptCS.slnx"))
                    && Directory.Exists(Path.Combine(directory.FullName, "eng", "verify", "lspselection")))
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
        if (!File.Exists(Path.Combine(candidate, "ls", "selectionranges.go"))
            && File.Exists(Path.Combine(candidate, "internal", "ls", "selectionranges.go")))
        {
            candidate = Path.Combine(candidate, "internal");
        }

        string[] required =
        [
            Path.Combine(candidate, "ls", "selectionranges.go"),
            Path.Combine(candidate, "ls", "utilities.go"),
            Path.Combine(candidate, "ls", "lsconv", "converters.go"),
            Path.Combine(candidate, "parser", "parser.go"),
            Path.Combine(candidate, "lsp", "lsproto", "lsp_generated.go"),
        ];
        if (required.Any(path => !File.Exists(path)))
        {
            throw new DirectoryNotFoundException(
                "Upstream internal directory must contain selection-range and converter sources: " + candidate);
        }

        return candidate;
    }

    private static Options ParseOptions(string repositoryRoot, string[] args)
    {
        var options = new Options();
        for (int index = 0; index < args.Length; index++)
        {
            string argument = args[index];
            if (index + 1 >= args.Length)
            {
                throw new ArgumentException($"Missing value for argument '{argument}'.");
            }

            string value = args[++index];
            switch (argument)
            {
                case "--upstream":
                    options.Upstream = Path.GetFullPath(value);
                    break;
                case "--vue-root":
                    options.VueRoot = Path.GetFullPath(value);
                    break;
                case "--hono-root":
                    options.HonoRoot = Path.GetFullPath(value);
                    break;
                default:
                    throw new ArgumentException(
                        "Unknown argument. Usage: LSPSelectionVerifier [--upstream <tsc/internal>] "
                        + "[--vue-root <directory> --hono-root <directory>]");
            }
        }

        options.Upstream = options.Upstream is null
            ? ResolveUpstreamInternal(repositoryRoot, requested: null)
            : ResolveUpstreamInternal(repositoryRoot, options.Upstream);
        string? vueRoot = options.VueRoot
            ?? FirstNonEmpty(
                Environment.GetEnvironmentVariable("TSCS_PROJECT_CORPUS_VUE_ROOT"),
                Environment.GetEnvironmentVariable("TSCS_PARSE_CORPUS_VUE_ROOT"));
        string? honoRoot = options.HonoRoot
            ?? FirstNonEmpty(
                Environment.GetEnvironmentVariable("TSCS_PROJECT_CORPUS_HONO_ROOT"),
                Environment.GetEnvironmentVariable("TSCS_PARSE_CORPUS_HONO_ROOT"));
        options.VueRoot = string.IsNullOrWhiteSpace(vueRoot) ? null : Path.GetFullPath(vueRoot);
        options.HonoRoot = string.IsNullOrWhiteSpace(honoRoot) ? null : Path.GetFullPath(honoRoot);
        if ((options.VueRoot is null) != (options.HonoRoot is null))
        {
            throw new ArgumentException("Locked corpus verification requires both Vue and Hono roots.");
        }

        return options;
    }

    private static string? FirstNonEmpty(string? first, string? second)
    {
        return !string.IsNullOrWhiteSpace(first) ? first : second;
    }

    private static DocumentUri FileUri(string path) => Converters.FileNameToDocumentURI(new RootedFilePath(path));

    private static FileChange Open(string path, int version, string content, string languageKind = "typescript")
    {
        return new FileChange
        {
            Kind = FileChangeKind.Open,
            URI = FileUri(path),
            Version = version,
            Content = content,
            LanguageKind = languageKind,
        };
    }

    private static FileChange Change(string path, int version, TextDocumentContentChangePartialOrWholeDocument change)
    {
        return new FileChange
        {
            Kind = FileChangeKind.Change,
            URI = FileUri(path),
            Version = version,
            Changes = [change],
        };
    }

    private static TextDocumentContentChangePartialOrWholeDocument Whole(string text)
    {
        return new TextDocumentContentChangePartialOrWholeDocument
        {
            WholeDocument = new TextDocumentContentChangeWholeDocument { Text = text },
        };
    }

    private static FileChange Close(string path) => new() { Kind = FileChangeKind.Close, URI = FileUri(path) };

    private sealed record LockedCorpusSpec(
        string Label,
        int ExpectedCount,
        string ExpectedTreeSha256,
        string ExpectedConfigSha256);

    private sealed class Options
    {
        internal string Upstream { get; set; } = string.Empty;
        internal string? VueRoot { get; set; }
        internal string? HonoRoot { get; set; }
    }

    private sealed class MemoryFS : FS
    {
        private readonly Dictionary<string, string> _files = new(StringComparer.Ordinal);
        private readonly CaseSensitivity _caseSensitivity;

        internal MemoryFS(Dictionary<string, string>? initial, bool caseSensitive)
        {
            _caseSensitivity = caseSensitive
                ? TypeScriptCS.TsPath.CaseSensitivity.CaseSensitive
                : TypeScriptCS.TsPath.CaseSensitivity.CaseInsensitive;
            if (initial is not null)
            {
                foreach ((string path, string content) in initial)
                {
                    _files[Key(new RootedFilePath(path))] = content;
                }
            }
        }

        public CaseSensitivity CaseSensitivity() => _caseSensitivity;

        public bool FileExists(RootedFilePath path) => _files.ContainsKey(Key(path));

        public bool ReadFile(RootedFilePath path, out string contents)
        {
            if (_files.TryGetValue(Key(path), out string? value) && value is not null)
            {
                contents = value;
                return true;
            }

            contents = string.Empty;
            return false;
        }

        public Exception? WriteFile(RootedFilePath path, string data)
        {
            _files[Key(path)] = data;
            return null;
        }

        public Exception? AppendFile(RootedFilePath path, string data)
        {
            string key = Key(path);
            _files[key] = (_files.TryGetValue(key, out string? current) ? current : string.Empty) + data;
            return null;
        }

        public Exception? Remove(RootedPath path)
        {
            _files.Remove(Key(path));
            return null;
        }

        public Exception? Chtimes(RootedPath path, DateTimeOffset aTime, DateTimeOffset mTime) => null;

        public bool DirectoryExists(RootedDirectoryPath path) => false;

        public Entries GetAccessibleEntries(RootedDirectoryPath path)
        {
            return new Entries
            {
                Files = Array.Empty<string>(),
                Directories = Array.Empty<string>(),
                Symlinks = new HashSet<string>(),
            };
        }

        public VfsFileInfo? Stat(RootedPath path) => null;

        public RootedPath Realpath(RootedPath path) => path;

        private string Key(RootedPath path) => _caseSensitivity.Canonicalize(path.AsString());

        private string Key(RootedFilePath path) => Key(path.AsPath());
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
    }
}
