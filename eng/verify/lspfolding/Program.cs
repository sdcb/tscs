// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/ls/folding.go, tsc/internal/ls/lsconv/converters.go, and
// tsc/internal/lsp/lsproto/lsp_generated.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: standalone verification of snapshot-based folding
// ranges against the real Go implementation.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using TypeScriptCS.Core;
using TypeScriptCS.Lsp.Documents;
using TypeScriptCS.Lsp.Folding;
using TypeScriptCS.Lsp.Protocol;
using TypeScriptCS.TsPath;
using TypeScriptCS.Vfs;
using Position = TypeScriptCS.Lsp.Protocol.Position;
using Range = TypeScriptCS.Lsp.Protocol.Range;
using VfsFileInfo = TypeScriptCS.Vfs.FileInfo;

namespace TypeScriptCS.Verify.LSPFolding;

internal static class Program
{
    private const string RequiredGoVersion = "go1.27.4";
    private const string ScenarioPath = "/src/navigation.ts";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private const string BasicSource =
        "import { alpha, beta } from \"./module\";\n" +
        "import type { Shape as ImportedShape } from \"./types\";\n" +
        "import defaultThing from \"./default\";\n" +
        "\n" +
        "// leading comment one\n" +
        "// leading comment two\n" +
        "export class Widget extends Base {\n" +
        "  private readonly value = 1;\n" +
        "\n" +
        "  constructor(public name: string, count: number) {\n" +
        "    function initialize() {\n" +
        "      return count;\n" +
        "    }\n" +
        "    const arrow = (input: number) => input + 1;\n" +
        "    initialize();\n" +
        "  }\n" +
        "\n" +
        "  public method(\n" +
        "    first: string,\n" +
        "    second: number,\n" +
        "  ): string {\n" +
        "    if (this.value > 0) {\n" +
        "      return `value:${this.value}`;\n" +
        "    } else if (this.value < 0) {\n" +
        "      switch (first) {\n" +
        "        case \"a\": {\n" +
        "          console.log(\"a\");\n" +
        "          break;\n" +
        "        }\n" +
        "        default:\n" +
        "          return \"none\";\n" +
        "      }\n" +
        "    } else {\n" +
        "      try {\n" +
        "        return [first, second]\n" +
        "          .map(item => item)\n" +
        "          .join(\",\");\n" +
        "      } finally {\n" +
        "        console.log(\"done\");\n" +
        "      }\n" +
        "    }\n" +
        "    return \"\";\n" +
        "  }\n" +
        "}\n" +
        "\n" +
        "export interface Contract {\n" +
        "  readonly label: string;\n" +
        "  compute(input: number): string;\n" +
        "  method(\n" +
        "    a: number,\n" +
        "    b: number\n" +
        "  ): void;\n" +
        "}\n" +
        "\n" +
        "export enum Mode {\n" +
        "  Read,\n" +
        "  Write = 2,\n" +
        "}\n" +
        "\n" +
        "export namespace Inner {\n" +
        "  export const nested = {\n" +
        "    first: 1,\n" +
        "    second: [\n" +
        "      1,\n" +
        "      2,\n" +
        "    ],\n" +
        "  };\n" +
        "}\n" +
        "\n" +
        "export const { alpha: localAlpha, beta } = input;\n" +
        "\n" +
        "/*\n" +
        " * multi line comment\n" +
        " * with several lines\n" +
        " */\n" +
        "export function outer() {\n" +
        "  function inner() {\n" +
        "    return 1;\n" +
        "  }\n" +
        "  return inner();\n" +
        "}\n";

    private const string CommentsRegionsSource =
        "// first comment\n" +
        "// second comment\n" +
        "// #region Outer Region\n" +
        "const before = 1;\n" +
        "// #region Inner\n" +
        "/* block comment\n" +
        " * line two\n" +
        " */\n" +
        "function work() {\n" +
        "  // inside one\n" +
        "  // inside two\n" +
        "  return before;\n" +
        "}\n" +
        "// #endregion\n" +
        "// a single comment between regions\n" +
        "// #endregion\n" +
        "/*\n" +
        " // #region ignored inside block\n" +
        "*/\n" +
        "// #region\n" +
        "const tail = 2;\n" +
        "// trailing comment one\n" +
        "// trailing comment two\n" +
        "// #endregion\n";

    private const string ImportsModulesSource =
        "import foo from \"foo\";\n" +
        "import * as ns from \"ns\";\n" +
        "import { one } from \"one\";\n" +
        "import { two, three } from \"two\";\n" +
        "import json from \"./data.json\" with {\n" +
        "  type: \"json\",\n" +
        "  other: \"value\"\n" +
        "};\n" +
        "import type { T } from \"t\";\n" +
        "import eq = require(\"eq\");\n" +
        "\n" +
        "export {\n" +
        "  foo,\n" +
        "  ns,\n" +
        "  one,\n" +
        "};\n" +
        "export { two as alias } from \"two\";\n" +
        "\n" +
        "namespace Outer.Inner {\n" +
        "  export module Nested {\n" +
        "    export interface I {\n" +
        "      a: number;\n" +
        "    }\n" +
        "  }\n" +
        "}\n" +
        "declare module \"ambient\" {\n" +
        "  const x: number;\n" +
        "}\n";

    private const string NestedControlSource =
        "if (a) {\n" +
        "  do {\n" +
        "    for (let i = 0; i < 10; i++) {\n" +
        "      while (b) {\n" +
        "        c += i;\n" +
        "      }\n" +
        "    }\n" +
        "  } while (d);\n" +
        "} else if (e) {\n" +
        "  for (const item of items) {\n" +
        "    withObject(item);\n" +
        "  }\n" +
        "} else {\n" +
        "  standaloneBlock: {\n" +
        "    try {\n" +
        "      risky();\n" +
        "    } catch (error) {\n" +
        "      handle(error);\n" +
        "    } finally {\n" +
        "      cleanup();\n" +
        "    }\n" +
        "  }\n" +
        "}\n" +
        "with (scope) {\n" +
        "  run();\n" +
        "}\n";

    private const string ExpressionsTypesSource =
        "const call = outer(\n" +
        "  function namedCallback(arg: number) {\n" +
        "    return arg;\n" +
        "  },\n" +
        "  async (value: string) => {\n" +
        "    return value.length;\n" +
        "  },\n" +
        "  (\n" +
        "    condition\n" +
        "      ? first()\n" +
        "      : second()\n" +
        "  )\n" +
        ");\n" +
        "\n" +
        "const template = `line one\n" +
        "line two ${call(`nested one\n" +
        "nested two`)} end`;\n" +
        "\n" +
        "type Pair = [\n" +
        "  {\n" +
        "    nested: true;\n" +
        "    method: (\n" +
        "      x: number,\n" +
        "      y: number\n" +
        "    ) => void;\n" +
        "  },\n" +
        "  [string, number]\n" +
        "];\n" +
        "\n" +
        "const object = {\n" +
        "  method() {\n" +
        "    return 1;\n" +
        "  },\n" +
        "  arrow: () => {\n" +
        "    return 2;\n" +
        "  },\n" +
        "  nested: {\n" +
        "    value: 3,\n" +
        "  },\n" +
        "};\n" +
        "const array = [\n" +
        "  { a: 1 },\n" +
        "  [\n" +
        "    2,\n" +
        "    3,\n" +
        "  ],\n" +
        "];\n" +
        "const { prop: renamed, ...rest } = object;\n" +
        "const [firstItem, ...remaining] = array;\n" +
        "const concat = (\n" +
        "  firstItem\n" +
        "    + remaining.length\n" +
        ");\n" +
        "const multilineArrow = (value: number) =>\n" +
        "  value + 1;\n" +
        "const parenthesizedArrow = () => (\n" +
        "  multilineArrow(1)\n" +
        ");\n" +
        "const rawTemplate = `plain one\n" +
        "plain two`;\n" +
        "const emptyTemplate = ``;\n";

    private const string JsxSource =
        "export function View() {\n" +
        "  return (\n" +
        "    <>\n" +
        "      <main id=\"root\" data-test=\"value\">\n" +
        "        <section\n" +
        "          title=\"hello\"\n" +
        "          aria-label=\"world\"\n" +
        "        >\n" +
        "          <div>\n" +
        "            Hello\n" +
        "          </div> // Keep me visible\n" +
        "          <div>\n" +
        "            World\n" +
        "          </div>\n" +
        "          {items.map((item) => {\n" +
        "            return <span key={item}>{item}</span>;\n" +
        "          })}\n" +
        "          {/* jsx comment */}\n" +
        "        </section>\n" +
        "      </main>\n" +
        "      <single attr=\"x\" />\n" +
        "    </>\n" +
        "  );\n" +
        "}";

    private const string UnicodeSource =
        "const smile = \"😀\"; if (flag) {\r\n" +
        "  return \"é\";\r\n" +
        "}\r\n" +
        "const αβ = \"😀😀\"; outer(\r\n" +
        "  \"café\",\r\n" +
        "  () => {\r\n" +
        "    return αβ;\r\n" +
        "  }\r\n" +
        ");\r\n" +
        "// 注释一\r\n" +
        "// 注释二\r\n" +
        "// #region 区域😀\r\n" +
        "const inside = \"名\";\r\n" +
        "// #endregion\r\n" +
        "const prefix = \"😀\"; class Café {\r\n" +
        "  method() {\r\n" +
        "    return prefix;\r\n" +
        "  }\r\n" +
        "}\r\n";

    private const string LineEndingsSource =
        "if (a) {\r\n" +
        "  call(\r\n" +
        "    1,\r\n" +
        "    2\r\n" +
        "  );\r\n" +
        "}\r\n" +
        "// one\r\n" +
        "// two\r\n" +
        "function f() {\r" +
        "  return 1;\r" +
        "}\r" +
        "const x = `a\n" +
        "b`;\n";

    private const string EcmaSeparatorSource =
        "// #region 名\u2028" +
        "const x = 1;\u2029" +
        "if (ok) {\u2028" +
        "  run();\u2029" +
        "}\u2028" +
        "// #endregion";

    private const string TrailingCommentRegionSource =
        "const marker = 1; /*\n" +
        "// #region should be ignored\n" +
        "*/\n" +
        "if (marker) {\n" +
        "  marker++;\n" +
        "}\n";

    private static int Main(string[] args)
    {
        try
        {
            string repositoryRoot = FindRepositoryRoot();
            string upstreamInternal = ResolveUpstreamInternal(repositoryRoot, ParseUpstreamArgument(args));
            var checks = new Checks();
            VerifyEmptyResponse(checks);
            VerifyBasicOrderingAndKinds(checks);
            VerifyEncodingPositions(checks);
            VerifyLineFoldingAndCollapsedText(checks);
            VerifySnapshotLifecycle(checks);
            VerifyCancellationAndMissingDocument(checks);
            int differential = VerifyAgainstGo(repositoryRoot, upstreamInternal, checks);
            Console.WriteLine(
                $"Verified {checks.Count} LSP folding checks, including {differential} exact Go differential JSON fields, with {RequiredGoVersion}.");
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

        throw new ArgumentException("Usage: LSPFoldingVerifier [--upstream <internal-directory>]");
    }

    private static string FindRepositoryRoot()
    {
        string[] starts = [Directory.GetCurrentDirectory(), AppContext.BaseDirectory];
        foreach (string start in starts)
        {
            for (DirectoryInfo? directory = new(start); directory is not null; directory = directory.Parent)
            {
                if (File.Exists(Path.Combine(directory.FullName, "TypeScriptCS.slnx")) &&
                    Directory.Exists(Path.Combine(directory.FullName, "eng", "verify", "lspfolding")))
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
        if (!File.Exists(Path.Combine(candidate, "ls", "folding.go")) &&
            File.Exists(Path.Combine(candidate, "internal", "ls", "folding.go")))
        {
            candidate = Path.Combine(candidate, "internal");
        }

        string[] required =
        [
            Path.Combine(candidate, "ls", "folding.go"),
            Path.Combine(candidate, "ls", "lsconv", "converters.go"),
            Path.Combine(candidate, "astnav", "tokens.go"),
            Path.Combine(candidate, "parser", "parser.go"),
        ];
        if (required.Any(path => !File.Exists(path)))
        {
            throw new DirectoryNotFoundException(
                "Upstream internal directory must contain ls, astnav, lsconv, and parser sources: " + candidate);
        }

        return candidate;
    }

    private static void VerifyEmptyResponse(Checks checks)
    {
        (FoldingRangeResponse emptyResponse, _) = ProvideSnapshotRanges(
            string.Empty,
            PositionEncodingKind.UTF16,
            "typescript",
            lineFoldingOnly: false,
            collapsedText: false);
        checks.True(emptyResponse.FoldingRanges is not null, "empty document keeps non-null folding array");
        checks.Equal(0, emptyResponse.FoldingRanges?.Length ?? -1, "empty document folding array is empty");

        (FoldingRangeResponse commentResponse, _) = ProvideSnapshotRanges(
            "// only one comment",
            PositionEncodingKind.UTF16,
            "typescript",
            lineFoldingOnly: false,
            collapsedText: false);
        checks.True(commentResponse.FoldingRanges is not null, "unfoldable comment keeps non-null folding array");
        checks.Equal(0, commentResponse.FoldingRanges?.Length ?? -1, "unfoldable comment folding array is empty");
    }

    private static void VerifyBasicOrderingAndKinds(Checks checks)
    {
        (FoldingRangeResponse response, _) = ProvideSnapshotRanges(
            BasicSource,
            PositionEncodingKind.UTF16,
            "typescript",
            lineFoldingOnly: false,
            collapsedText: false);
        FoldingRange[] ranges = response.FoldingRanges
            ?? throw new InvalidOperationException("Basic folding fixture returned no ranges.");
        checks.True(ranges.Length >= 20, "basic fixture produces rich folding ranges");
        checks.True(IsSortedAndUnique(ranges), "folding ranges are stably sorted and deduplicated");
        checks.True(ranges.All(static range => range.StartCharacter.HasValue && range.EndCharacter.HasValue),
            "every folding range carries start and end characters");

        FoldingRange imports = FindRange(ranges, range => range.Kind == FoldingRangeKind.Imports);
        checks.Equal(0u, imports.StartLine, "imports group starts at first import");
        checks.Equal(2u, imports.EndLine, "imports group spans consecutive imports");
        checks.True(imports.CollapsedText is null, "non-region ranges omit collapsed text");

        int leadingCommentLine = LineIndex(BasicSource, "// leading comment one");
        int blockCommentLine = LineIndex(BasicSource, "/*\n * multi line comment");
        int widgetLine = LineIndex(BasicSource, "export class Widget");
        int methodLine = LineIndex(BasicSource, "  public method(");
        int ifLine = LineIndex(BasicSource, "    if (this.value > 0)");
        int elseIfLine = LineIndex(BasicSource, "} else if (this.value < 0)");
        int nestedArrayLine = LineIndex(BasicSource, "    second: [");
        checks.True(
            ranges.Any(range => range.Kind == FoldingRangeKind.Comment &&
                range.StartLine == leadingCommentLine &&
                range.EndLine == leadingCommentLine + 1),
            "consecutive leading line comments combine");
        checks.True(
            ranges.Any(range => range.Kind == FoldingRangeKind.Comment &&
                range.StartLine == blockCommentLine &&
                range.EndLine == blockCommentLine + 3),
            "multi-line leading comment folds");
        checks.True(
            ranges.Any(range => range.StartLine == widgetLine && range.EndLine > widgetLine && range.Kind is null),
            "class body produces an untagged folding range");
        checks.True(
            ranges.Any(range => range.StartLine == methodLine && range.EndLine > range.StartLine),
            "multi-line parameter list opens method folding");
        checks.True(
            ranges.Any(range => range.StartLine == ifLine && range.EndLine == elseIfLine),
            "if block ending before else keeps closing line adjustment semantics");
        checks.True(
            ranges.Any(range => range.StartLine == nestedArrayLine && range.EndLine > nestedArrayLine),
            "nested array and object literal ranges are present");
    }

    private static void VerifyEncodingPositions(Checks checks)
    {
        (FoldingRangeResponse utf16Response, _) = ProvideSnapshotRanges(
            UnicodeSource,
            PositionEncodingKind.UTF16,
            "typescript",
            lineFoldingOnly: false,
            collapsedText: false);
        (FoldingRangeResponse utf8Response, _) = ProvideSnapshotRanges(
            UnicodeSource,
            PositionEncodingKind.UTF8,
            "typescript",
            lineFoldingOnly: false,
            collapsedText: false);
        FoldingRange[] utf16 = utf16Response.FoldingRanges ?? [];
        FoldingRange[] utf8 = utf8Response.FoldingRanges ?? [];
        checks.True(utf16.Length > 0, "UTF-16 unicode folding fixture");
        checks.Equal(utf16.Length, utf8.Length, "encoding does not alter range count");
        FoldingRange first16 = FindRange(utf16, static range => range.StartLine == 0 && range.EndLine == 2);
        FoldingRange first8 = FindRange(utf8, static range => range.StartLine == 0 && range.EndLine == 2);
        checks.Equal(2u, first8.StartCharacter!.Value - first16.StartCharacter!.Value,
            "UTF-8 character offset advances by emoji extra bytes");
        checks.Equal(first16.EndLine, first8.EndLine, "encoding preserves end line");
        checks.Equal(first16.EndCharacter, first8.EndCharacter, "line-ending ASCII end offset is encoding-stable");
        FoldingRange class16 = FindRange(utf16, static range => range.StartLine == 14 && range.EndLine > 14);
        FoldingRange class8 = FindRange(utf8, static range => range.StartLine == 14 && range.EndLine > 14);
        checks.Equal(3u, class8.StartCharacter!.Value - class16.StartCharacter!.Value,
            "UTF-8 class range offset reflects preceding emoji and accented class name");

        FoldingRange? region16 = utf16.FirstOrDefault(static range => range.Kind == FoldingRangeKind.Region);
        FoldingRange? region8 = utf8.FirstOrDefault(static range => range.Kind == FoldingRangeKind.Region);
        checks.True(region16 is not null && region8 is not null, "unicode region range exists");
        checks.Equal(11u, region16!.StartLine, "unicode region starts on marker line");
        checks.Equal(region16.EndLine, region8!.EndLine, "unicode region end line");
    }

    private static void VerifyLineFoldingAndCollapsedText(Checks checks)
    {
        (FoldingRangeResponse defaultResponse, _) = ProvideSnapshotRanges(
            BasicSource,
            PositionEncodingKind.UTF16,
            "typescript",
            lineFoldingOnly: false,
            collapsedText: false);
        (FoldingRangeResponse lineOnlyResponse, _) = ProvideSnapshotRanges(
            BasicSource,
            PositionEncodingKind.UTF16,
            "typescript",
            lineFoldingOnly: true,
            collapsedText: true);
        FoldingRange[] defaultRanges = defaultResponse.FoldingRanges ?? [];
        FoldingRange[] lineOnlyRanges = lineOnlyResponse.FoldingRanges ?? [];
        checks.True(defaultRanges.Length > 0 && lineOnlyRanges.Length > 0, "line-folding comparison ranges exist");
        checks.True(
            defaultRanges.Sum(static range => (long)range.EndLine) >
            lineOnlyRanges.Sum(static range => (long)range.EndLine),
            "lineFoldingOnly reduces at least one closing end line");
        checks.True(
            lineOnlyRanges.Any(lineOnly => defaultRanges.Any(standard =>
                standard.StartLine == lineOnly.StartLine &&
                standard.StartCharacter == lineOnly.StartCharacter &&
                standard.EndCharacter == lineOnly.EndCharacter &&
                standard.EndLine == lineOnly.EndLine + 1)),
            "lineFoldingOnly decrements an affected range by one");

        (FoldingRangeResponse noCollapse, _) = ProvideSnapshotRanges(
            CommentsRegionsSource,
            PositionEncodingKind.UTF16,
            "typescript",
            lineFoldingOnly: false,
            collapsedText: false);
        (FoldingRangeResponse withCollapse, _) = ProvideSnapshotRanges(
            CommentsRegionsSource,
            PositionEncodingKind.UTF16,
            "typescript",
            lineFoldingOnly: false,
            collapsedText: true);
        FoldingRange[] plainRegions = (noCollapse.FoldingRanges ?? [])
            .Where(static range => range.Kind == FoldingRangeKind.Region)
            .ToArray();
        FoldingRange[] labelledRegions = (withCollapse.FoldingRanges ?? [])
            .Where(static range => range.Kind == FoldingRangeKind.Region)
            .ToArray();
        checks.Equal(3, plainRegions.Length, "nested and unclosed regions produce three ranges");
        checks.Equal(3, labelledRegions.Length, "collapsed capability preserves region count");
        checks.True(plainRegions.All(static range => range.CollapsedText is null), "collapsed labels are opt-in");
        checks.SequenceEqual([2u, 4u, 19u], labelledRegions.Select(static range => range.StartLine), "region start order");
        checks.SequenceEqual(
            ["Outer Region", "Inner", "#region"],
            labelledRegions.Select(static range => range.CollapsedText),
            "collapsed region labels");
        checks.True(!plainRegions.Any(static range => range.StartLine == 17), "region marker inside block comment is ignored");

        FoldingRange[] comments = (withCollapse.FoldingRanges ?? [])
            .Where(static range => range.Kind == FoldingRangeKind.Comment)
            .ToArray();
        checks.True(
            comments.Any(static range => range.StartLine == 0 && range.EndLine == 1),
            "leading comment pair folds");
        checks.True(
            comments.Any(static range => range.StartLine == 5 && range.EndLine == 7),
            "block comment folds");
        checks.True(
            comments.Any(static range => range.StartLine == 9 && range.EndLine == 10),
            "function body leading comments fold");
        checks.True(
            comments.Any(static range => range.StartLine == 21 && range.EndLine == 22),
            "EOF leading comments fold");
    }

    private static void VerifySnapshotLifecycle(Checks checks)
    {
        const string path = "/src/live.ts";
        const string disk = "function disk() {\n  return 1;\n}\n";
        const string changed = "const changed = () => {\n  return 1;\n};\n";
        const string reopenedText = "if (reopen) {\n  work();\n}\n";
        DocumentUri uri = FileUri(path);
        var fileSystem = new MemoryFS(new Dictionary<string, string> { [path] = disk }, caseSensitive: false);
        var store = new DocumentSnapshotStore(fileSystem, PositionEncodingKind.UTF16);
        var service = new FoldingRangeService(store);

        (_, DocumentSnapshot snapshot1, _) = store.ApplyChanges([Open(path, 1, CommentsRegionsSource)]);
        FoldingRange[] firstRanges = service.ProvideFoldingRange(snapshot1, uri).FoldingRanges ?? [];
        string firstSignature = Signature(firstRanges);
        checks.True(firstRanges.Any(static range => range.Kind == FoldingRangeKind.Region), "open snapshot has regions");

        (_, DocumentSnapshot snapshot2, _) = store.ApplyChanges([Change(path, 2, Whole(changed))]);
        FoldingRange[] changedRanges = service.ProvideFoldingRange(snapshot2, uri).FoldingRanges ?? [];
        checks.True(changedRanges.Any(static range => range.StartLine == 0 && range.EndLine == 2), "changed snapshot reflects arrow block");
        checks.Equal(firstSignature, Signature(service.ProvideFoldingRange(snapshot1, uri).FoldingRanges ?? []), "old snapshot folds remain immutable");
        checks.Equal(Signature(changedRanges), Signature(service.ProvideFoldingRange(uri).FoldingRanges ?? []), "current snapshot lookup");

        fileSystem.WriteFile(new RootedFilePath(path), disk);
        (_, DocumentSnapshot snapshot3, _) = store.ApplyChanges([Save(path)]);
        checks.Equal(Signature(changedRanges), Signature(service.ProvideFoldingRange(snapshot3, uri).FoldingRanges ?? []), "save keeps overlay folds");

        (_, DocumentSnapshot snapshot4, _) = store.ApplyChanges([Close(path)]);
        checks.True(!snapshot4.IsOpenFile(new RootedFilePath(path)), "closed snapshot is not open");
        FoldingRange[] diskRanges = service.ProvideFoldingRange(snapshot4, uri).FoldingRanges ?? [];
        checks.True(diskRanges.Any(static range => range.StartLine == 0 && range.EndLine == 2), "close restores disk folds");
        checks.Equal(Signature(changedRanges), Signature(service.ProvideFoldingRange(snapshot2, uri).FoldingRanges ?? []), "pre-close snapshot remains usable");

        (_, DocumentSnapshot snapshot5, _) = store.ApplyChanges([Open(path, 5, reopenedText)]);
        FoldingRange[] reopenedRanges = service.ProvideFoldingRange(snapshot5, uri).FoldingRanges ?? [];
        checks.True(reopenedRanges.Any(static range => range.StartLine == 0 && range.EndLine == 2), "reopened snapshot has if block fold");
    }

    private static void VerifyCancellationAndMissingDocument(Checks checks)
    {
        DocumentSnapshotStore store = OpenStore(BasicSource, PositionEncodingKind.UTF16, "typescript");
        var service = new FoldingRangeService(store);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        FoldingRangeResponse cancelled = service.ProvideFoldingRange(
            store.Current,
            FileUri(ScenarioPath),
            new FoldingRangeClientCapabilities(),
            cancellation.Token);
        FoldingRange[] cancelledRanges = cancelled.FoldingRanges ?? [];
        checks.Equal(1, cancelledRanges.Length, "pre-cancelled traversal retains only import-group folding");
        checks.Equal(FoldingRangeKind.Imports, cancelledRanges[0].Kind, "pre-cancelled import group kind");
        checks.Throws<InvalidOperationException>(
            () => service.ProvideFoldingRange(store.Current, new DocumentUri("file:///src/missing.ts")),
            "missing folding document throws");
    }

    private static int VerifyAgainstGo(string repositoryRoot, string upstreamInternal, Checks checks)
    {
        ScenarioInput[] scenarios = BuildScenarios();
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
        for (int i = 0; i < scenarios.Length; i++)
        {
            ScenarioOutput localResult = local[i];
            ScenarioOutput oracleResult = oracle.Results[i];
            string localJson = JsonSerializer.Serialize(localResult, JsonOptions);
            string oracleJson = JsonSerializer.Serialize(oracleResult, JsonOptions);
            if (!JsonNode.DeepEquals(JsonNode.Parse(localJson), JsonNode.Parse(oracleJson)))
            {
                throw new InvalidOperationException(
                    $"Go folding mismatch for '{scenarios[i].Name}'.{Environment.NewLine}" +
                    $"C#: {Truncate(localJson)}{Environment.NewLine}Go: {Truncate(oracleJson)}");
            }

            fields += 2;
            if (localResult.FoldingRanges is { } ranges)
            {
                fields += 1;
                foreach (FoldingRangeOutput range in ranges)
                {
                    fields += 6 + (range.Kind is null ? 0 : 1) + (range.CollapsedText is null ? 0 : 1);
                }
            }
        }

        checks.Add(fields);
        return fields;
    }

    private static ScenarioOutput BuildScenario(ScenarioInput scenario)
    {
        var store = new DocumentSnapshotStore(
            new MemoryFS([], caseSensitive: false),
            new PositionEncodingKind(scenario.PositionEncoding));
        (_, DocumentSnapshot snapshot, _) = store.ApplyChanges(
            [Open(ScenarioPath, 1, scenario.Text, scenario.LanguageKind)]);
        var service = new FoldingRangeService(store);
        var capabilities = new FoldingRangeClientCapabilities
        {
            LineFoldingOnly = scenario.LineFoldingOnly,
            FoldingRange = new ClientFoldingRangeOptions { CollapsedText = scenario.CollapsedText },
        };
        FoldingRangeResponse response = service.ProvideFoldingRange(snapshot, FileUri(ScenarioPath), capabilities);
        return new ScenarioOutput
        {
            Name = scenario.Name,
            FoldingRanges = response.FoldingRanges?.Select(ToOutput).ToArray(),
        };
    }

    private static FoldingRangeOutput ToOutput(FoldingRange range)
    {
        return new FoldingRangeOutput
        {
            StartLine = range.StartLine,
            StartCharacter = range.StartCharacter,
            EndLine = range.EndLine,
            EndCharacter = range.EndCharacter,
            Kind = range.Kind?.Value,
            CollapsedText = range.CollapsedText,
        };
    }

    private static ScenarioInput[] BuildScenarios()
    {
        string depthSource = BuildDepthSource(44);
        var scenarios = new List<ScenarioInput>();
        Add(scenarios, "basic-default-utf16", BasicSource, "utf-16", "typescript", false, false);
        Add(scenarios, "basic-line-only-collapsed-utf16", BasicSource, "utf-16", "typescript", true, true);
        Add(scenarios, "basic-default-utf8", BasicSource, "utf-8", "typescript", false, false);
        Add(scenarios, "basic-line-only-utf8", BasicSource, "utf-8", "typescript", true, false);
        Add(scenarios, "comments-default-utf16", CommentsRegionsSource, "utf-16", "typescript", false, false);
        Add(scenarios, "comments-collapsed-utf16", CommentsRegionsSource, "utf-16", "typescript", false, true);
        Add(scenarios, "comments-collapsed-utf8", CommentsRegionsSource, "utf-8", "typescript", false, true);
        Add(scenarios, "comments-line-only-collapsed", CommentsRegionsSource, "utf-16", "typescript", true, true);
        Add(scenarios, "imports-default-utf16", ImportsModulesSource, "utf-16", "typescript", false, false);
        Add(scenarios, "imports-default-utf8", ImportsModulesSource, "utf-8", "typescript", false, false);
        Add(scenarios, "nested-control-default", NestedControlSource, "utf-16", "typescript", false, false);
        Add(scenarios, "nested-control-line-only", NestedControlSource, "utf-16", "typescript", true, false);
        Add(scenarios, "expressions-default", ExpressionsTypesSource, "utf-16", "typescript", false, false);
        Add(scenarios, "expressions-line-only", ExpressionsTypesSource, "utf-16", "typescript", true, false);
        Add(scenarios, "jsx-default", JsxSource, "utf-16", "typescriptreact", false, false);
        Add(scenarios, "jsx-line-only", JsxSource, "utf-16", "typescriptreact", true, false);
        Add(scenarios, "jsx-line-only-utf8", JsxSource, "utf-8", "typescriptreact", true, true);
        Add(scenarios, "unicode-default-utf16", UnicodeSource, "utf-16", "typescript", false, false);
        Add(scenarios, "unicode-default-utf8", UnicodeSource, "utf-8", "typescript", false, false);
        Add(scenarios, "unicode-line-only-utf16", UnicodeSource, "utf-16", "typescript", true, false);
        Add(scenarios, "unicode-line-only-collapsed-utf8", UnicodeSource, "utf-8", "typescript", true, true);
        Add(scenarios, "line-endings-default", LineEndingsSource, "utf-16", "typescript", false, false);
        Add(scenarios, "line-endings-line-only", LineEndingsSource, "utf-16", "typescript", true, false);
        Add(scenarios, "line-endings-default-utf8", LineEndingsSource, "utf-8", "typescript", false, false);
        Add(scenarios, "ecma-separators-default", EcmaSeparatorSource, "utf-16", "typescript", false, true);
        Add(scenarios, "ecma-separators-line-only-utf8", EcmaSeparatorSource, "utf-8", "typescript", true, true);
        Add(scenarios, "trailing-comment-region", TrailingCommentRegionSource, "utf-16", "typescript", true, true);
        Add(scenarios, "depth-limit", depthSource, "utf-16", "typescript", false, false);
        Add(scenarios, "empty", string.Empty, "utf-16", "typescript", false, false);
        Add(scenarios, "single-comment", "// only one comment", "utf-16", "typescript", false, false);
        return scenarios.ToArray();
    }

    private static void Add(
        List<ScenarioInput> scenarios,
        string name,
        string text,
        string encoding,
        string languageKind,
        bool lineFoldingOnly,
        bool collapsedText)
    {
        scenarios.Add(new ScenarioInput
        {
            Name = name,
            PositionEncoding = encoding,
            LanguageKind = languageKind,
            Text = text,
            LineFoldingOnly = lineFoldingOnly,
            CollapsedText = collapsedText,
        });
    }

    private static string BuildDepthSource(int depth)
    {
        var builder = new StringBuilder();
        for (int i = 0; i < depth; i++)
        {
            builder.Append(' ', i * 2);
            builder.Append("function f").Append(i).Append("() {\n");
        }

        builder.Append(' ', depth * 2).Append("return 1;\n");
        for (int i = depth - 1; i >= 0; i--)
        {
            builder.Append(' ', i * 2).Append("}\n");
        }

        return builder.ToString();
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
            "lspfolding-oracle",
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

        string oracleSource = Path.Combine(repositoryRoot, "eng", "verify", "lspfolding", "oracle", "oracle_test.go");
        replacements[Path.GetFullPath(Path.Combine(packageDirectory, "lspfolding_oracle_test.go"))] = Path.GetFullPath(oracleSource);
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
        startInfo.ArgumentList.Add("^TestLSPFoldingOracle$");
        startInfo.ArgumentList.Add("-count=1");
        startInfo.ArgumentList.Add("./internal/ls");
        startInfo.Environment["GOTOOLCHAIN"] = RequiredGoVersion;
        startInfo.Environment["GOWORK"] = "off";
        startInfo.Environment["GOPROXY"] = "off";
        startInfo.Environment["GOSUMDB"] = "off";
        startInfo.Environment["GOFLAGS"] = "-mod=readonly";
        startInfo.Environment["LSPFOLDING_ORACLE_INPUT"] = requestPath;
        startInfo.Environment["LSPFOLDING_ORACLE_OUTPUT"] = responsePath;

        using var process = new Process { StartInfo = startInfo };
        if (!process.Start())
        {
            throw new InvalidOperationException("Failed to start the Go folding oracle.");
        }

        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(180));
        try
        {
            process.WaitForExitAsync(timeout.Token).GetAwaiter().GetResult();
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("Go folding oracle did not finish within 180 seconds.");
        }

        string stdout = stdoutTask.GetAwaiter().GetResult();
        string stderr = stderrTask.GetAwaiter().GetResult();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"Go folding oracle failed with exit code {process.ExitCode}.{Environment.NewLine}" +
                $"stdout: {Truncate(stdout)}{Environment.NewLine}stderr: {Truncate(stderr)}");
        }

        return JsonSerializer.Deserialize<OracleEnvelope>(File.ReadAllText(responsePath), JsonOptions)
            ?? throw new InvalidDataException("Go folding oracle returned an empty JSON response.");
    }

    private static string Truncate(string value)
    {
        const int limit = 4000;
        return value.Length <= limit ? value : value[..limit] + "...";
    }

    private static DocumentSnapshotStore OpenStore(string text, PositionEncodingKind encoding, string languageKind)
    {
        var store = new DocumentSnapshotStore(new MemoryFS([], caseSensitive: false), encoding);
        store.ApplyChanges([Open(ScenarioPath, 1, text, languageKind)]);
        return store;
    }

    private static (FoldingRangeResponse Response, DocumentSnapshot Snapshot) ProvideSnapshotRanges(
        string text,
        PositionEncodingKind encoding,
        string languageKind,
        bool lineFoldingOnly,
        bool collapsedText)
    {
        DocumentSnapshotStore store = OpenStore(text, encoding, languageKind);
        var service = new FoldingRangeService(store);
        DocumentSnapshot snapshot = store.Current;
        FoldingRangeResponse response = service.ProvideFoldingRange(
            snapshot,
            FileUri(ScenarioPath),
            new FoldingRangeClientCapabilities
            {
                LineFoldingOnly = lineFoldingOnly,
                FoldingRange = new ClientFoldingRangeOptions { CollapsedText = collapsedText },
            });
        return (response, snapshot);
    }

    private static FoldingRange FindRange(FoldingRange[] ranges, Func<FoldingRange, bool> predicate)
    {
        foreach (FoldingRange range in ranges)
        {
            if (predicate(range))
            {
                return range;
            }
        }

        throw new InvalidOperationException("Expected folding range was not found.");
    }

    private static bool IsSortedAndUnique(FoldingRange[] ranges)
    {
        var keys = new HashSet<(uint, uint, uint, uint, string, string)>();
        for (int i = 0; i < ranges.Length; i++)
        {
            FoldingRange current = ranges[i];
            var key = (
                current.StartLine,
                current.StartCharacter.GetValueOrDefault(),
                current.EndLine,
                current.EndCharacter.GetValueOrDefault(),
                current.Kind?.Value ?? string.Empty,
                current.CollapsedText ?? string.Empty);
            if (!keys.Add(key))
            {
                return false;
            }

            if (i > 0 && CompareRanges(ranges[i - 1], current) > 0)
            {
                return false;
            }
        }

        return true;
    }

    private static int CompareRanges(FoldingRange left, FoldingRange right)
    {
        int compare = left.StartLine.CompareTo(right.StartLine);
        if (compare != 0)
        {
            return compare;
        }

        compare = left.StartCharacter!.Value.CompareTo(right.StartCharacter!.Value);
        if (compare != 0)
        {
            return compare;
        }

        compare = left.EndLine.CompareTo(right.EndLine);
        return compare != 0
            ? compare
            : left.EndCharacter!.Value.CompareTo(right.EndCharacter!.Value);
    }

    private static string Signature(IEnumerable<FoldingRange> ranges)
    {
        return string.Join(
            "|",
            ranges.Select(static range => $"{range.StartLine}:{range.StartCharacter}:{range.EndLine}:{range.EndCharacter}:{range.Kind?.Value}:{range.CollapsedText}"));
    }

    private static DocumentUri FileUri(string path) => Converters.FileNameToDocumentURI(new RootedFilePath(path));

    private static int LineIndex(string text, string marker)
    {
        int index = text.IndexOf(marker, StringComparison.Ordinal);
        if (index < 0)
        {
            throw new InvalidOperationException($"Marker '{marker}' was not found.");
        }

        int line = 0;
        for (int i = 0; i < index; i++)
        {
            if (text[i] == '\r')
            {
                if (i + 1 < index && text[i + 1] == '\n')
                {
                    i++;
                }

                line++;
            }
            else if (text[i] == '\n')
            {
                line++;
            }
        }

        return line;
    }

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

    private static FileChange Change(string path, int version, params TextDocumentContentChangePartialOrWholeDocument[] changes)
    {
        return new FileChange
        {
            Kind = FileChangeKind.Change,
            URI = FileUri(path),
            Version = version,
            Changes = changes,
        };
    }

    private static FileChange Save(string path) => new() { Kind = FileChangeKind.Save, URI = FileUri(path) };

    private static FileChange Close(string path) => new() { Kind = FileChangeKind.Close, URI = FileUri(path) };

    private static TextDocumentContentChangePartialOrWholeDocument Whole(string text)
    {
        return new TextDocumentContentChangePartialOrWholeDocument
        {
            WholeDocument = new TextDocumentContentChangeWholeDocument { Text = text },
        };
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

        internal void SequenceEqual<T>(IEnumerable<T> expected, IEnumerable<T> actual, string name)
        {
            Count++;
            T[] expectedArray = expected.ToArray();
            T[] actualArray = actual.ToArray();
            if (!expectedArray.SequenceEqual(actualArray))
            {
                throw new InvalidOperationException(
                    $"{name}: expected [{string.Join(", ", expectedArray)}], got [{string.Join(", ", actualArray)}]");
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
            catch (Exception exception)
            {
                throw new InvalidOperationException(
                    $"{name}: expected {typeof(TException).Name}, got {exception.GetType().Name}");
            }

            throw new InvalidOperationException($"{name}: expected {typeof(TException).Name}, but no exception was thrown");
        }
    }
}
