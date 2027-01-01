// Apache-2.0 modifications: independent JSDoc parser verifier comparing production C# ASTs with
// the locked microsoft/TypeScript v7.1.2 Go parser at commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Parser;
using TypeScriptCS.TsPath;
using CoreScriptKind = TypeScriptCS.Core.ScriptKind;

namespace JSDocParserVerifier;

internal static class Program
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false,
    };

    private static readonly JSDocFixture[] Fixtures =
    [
        Fixture("comment-empty", "/** */"),
        Fixture("comment-description", "/** A short description. */"),
        Fixture("comment-multiline", "/**\n * First line.\n * Second line with **stars**.\n */"),
        Fixture("comment-crlf-utf8", "    /**\r\n     * 描述 café 😀\r\n     * second\r\n     */"),
        Fixture("comment-tab-indented", "\t/**\n\t * tabbed\n\t */"),
        Fixture("comment-regular-neighbors", "// ordinary\n/** doc */\n/* other */"),
        Fixture("comment-bare-at", "/** Contact user@example.com for details. */"),
        Fixture("comment-fenced-code-at", "/**\n * Example:\n * ```js\n * @decorator\n * ```\n * Done.\n */"),
        Fixture("comment-brace-not-link", "/** Set {alpha, beta} values. */"),
        Fixture("multiple-jsdoc", "/** first */\n/** second */"),
        Fixture("type-string", "/** @type {string} */"),
        Fixture("type-union", "/** @type {string | number} */"),
        Fixture("type-nullable", "/** @type {?string} */"),
        Fixture("type-nonnullable", "/** @type {!Object} */"),
        Fixture("type-array", "/** @type {string[]} */"),
        Fixture("type-object-literal", "/** @type {{ name: string, count: number }} */"),
        Fixture("type-function-parenthesized", "/** @type {(value: string) => number} */"),
        Fixture("type-all", "/** @type {*} */"),
        Fixture("type-optional", "/** @type {number=} */"),
        Fixture("type-variadic", "/** @type {...string} */"),
        Fixture("type-no-braces", "/** @type string */"),
        Fixture("type-array-generic", "/** @type {number[] | Array<string>} */"),
        Fixture("type-missing-close", "/** @type {string */"),
        Fixture("duplicate-type", "/** @type {string}\n * @type {number}\n */"),
        Fixture("param-basic", "/** @param {string} name The name. */"),
        Fixture("param-desc-lines", "/**\n * @param {string} name - The name.\n *   Continued detail.\n * @returns {number} The result.\n */"),
        Fixture("param-optional-default", "/** @param {number} [count=0] Optional count. */"),
        Fixture("param-name-first", "/** @param input {boolean} Name-first syntax. */"),
        Fixture("param-rest", "/** @param {...string} values Remaining values. */"),
        Fixture("param-object-inline", "/** @param {{name: string, age?: number}} user The user. */"),
        Fixture("param-default-expression", "/** @param {string} [name = 42] Optional. */"),
        Fixture("param-no-type", "/** @param input Description without type. */"),
        Fixture("param-missing-name", "/** @param {string} */"),
        Fixture("param-property-nested", "/**\n * @param {Object} options The options.\n * @param {string} options.name The name.\n * @param {number} [options.count] The count.\n */"),
        Fixture("returns-basic", "/** @returns {Promise<void>} Completed. */"),
        Fixture("return-without-type", "/** @return The result. */"),
        Fixture("returns-link", "/** @returns {string} See {@link Foo} for details. */"),
        Fixture("duplicate-returns", "/** @returns {string}\n * @returns {number}\n */"),
        Fixture("unknown-tag", "/** @custom alpha beta */"),
        Fixture("simple-tags", "/** @deprecated Use next.\n * @public\n * @readonly\n */"),
        Fixture("link-basic", "/** See {@link Foo.Bar | label} for details. */"),
        Fixture("link-multiple", "/** A {@link Foo.Bar} B {@linkplain Baz label} C. */"),
        Fixture("link-code", "/** Use {@linkcode foo(value)} now. */"),
        Fixture("link-plain-url", "/** Visit {@linkplain https://example.com example}. */"),
        Fixture("see-name", "/** @see Foo.Bar details */"),
        Fixture("see-url", "/** @see https://example.com/details */"),
        Fixture("this-tag", "/** @this {Widget} */"),
        Fixture("throws-tag", "/** @throws {Error} When invalid. */"),
        Fixture("satisfies-tag", "/** @satisfies {{x: number}} */"),
        Fixture("implements-augments", "/** @implements {Disposable}\n * @augments {Base<string>}\n */"),
        Fixture("template-simple", "/** @template T,U */"),
        Fixture("template-const", "/** @template const T */"),
        Fixture("template-constraint", "/** @template {object} T */"),
        Fixture("template-bracket", "/** @template [T=string] */"),
        Fixture("typedef-dotted-namespace", "/** @typedef {{x: number}} A.B.C */"),
        Fixture("typedef-object-properties", "/**\n * @typedef {Object} Options\n * @property {string} name The name.\n * @property {number} [count=0] The count.\n */"),
        Fixture("callback-params", "/**\n * @callback Handler\n * @param {string} value The value.\n */"),
        Fixture("overload-params", "/**\n * @overload\n * @param {number} x First.\n */"),
        Fixture("import-named", "/** @import { Foo as Bar } from \"./types.js\" */"),
        Fixture("import-namespace", "/** @import * as Types from \"./types.js\" */"),
        Fixture("ts-lazy-basic", "/** @type {string} */", CoreScriptKind.TS),
    ];

    private static readonly WholeFileFixture[] WholeFileFixtures =
    [
        WholeFile("js-type-expression-eager", "/** @type {number} */\nfoo;", CoreScriptKind.JS),
        WholeFile("js-param-expression-eager", "/** @param {string} value Describes it. */\nfoo;", CoreScriptKind.JS),
        WholeFile("js-returns-expression-eager", "/** @returns {Promise<void>} Done. */\nfoo;", CoreScriptKind.JS),
        WholeFile("js-deprecated-expression-eager", "/** @deprecated Use next. */\nfoo;", CoreScriptKind.JS),
        WholeFile(
            "js-multiline-utf8-expression-eager",
            "    /**\r\n     * @param {string} name 描述 😀\r\n     * @returns {number}\r\n     */\r\nfoo;",
            CoreScriptKind.JS),
        WholeFile("js-see-expression-eager", "/** @see Foo\n * @type {string}\n */\nfoo;", CoreScriptKind.JS),
        WholeFile("js-import-eager", "/** @type {string} */\nimport value from \"./module.js\";", CoreScriptKind.JS),
        WholeFile("js-trailing-eof-eager", "foo;\n/** trailing */", CoreScriptKind.JS),
        WholeFile("js-variable-description-eager", "/** Plain description. */\nconst value = 1;", CoreScriptKind.JS),
        WholeFile("js-variable-deprecated-eager", "/** @deprecated Legacy */\nconst value = 1;", CoreScriptKind.JS),
        WholeFile("js-variable-see-eager", "/** @see Foo */\nconst value = 1;", CoreScriptKind.JS),
        WholeFile("js-variable-param-eager", "/** @param {string} value */\nconst value = 1;", CoreScriptKind.JS),
        WholeFile("js-variable-returns-eager", "/** @returns {number} Result */\nconst value = 1;", CoreScriptKind.JS),
        WholeFile(
            "js-declarator-comment-eager",
            "const first = 1, /** @deprecated Second. */ second = 2;",
            CoreScriptKind.JS),
        WholeFile("js-type-variable-eager", "/** @type {{name: string}} */\nconst user = source;", CoreScriptKind.JS),
        WholeFile(
            "js-type-first-declarator-eager",
            "/** @type {string} */\nconst first = 1, second = 2;",
            CoreScriptKind.JS),
        WholeFile("js-satisfies-variable-eager", "/** @satisfies {{name: string}} */\nconst user = source;", CoreScriptKind.JS),
        WholeFile(
            "js-param-returns-function-eager",
            "/**\n * @param {string} value The value.\n * @returns {number} The length.\n */\nfunction measure(value) { return value; }",
            CoreScriptKind.JS),
        WholeFile(
            "js-optional-param-function-eager",
            "/**\n * @param {number} [count] Optional count.\n * @returns {number}\n */\nfunction countUp(count) { return count; }",
            CoreScriptKind.JS),
        WholeFile(
            "js-this-function-eager",
            "/** @this {Widget} */\nfunction current() { return this; }",
            CoreScriptKind.JS),
        WholeFile(
            "js-type-function-eager",
            "/** @type {number} */\nfunction answer() { return 42; }",
            CoreScriptKind.JS),
        WholeFile(
            "js-template-function-eager",
            "/** @template T,U */\nfunction pair(first, second) { return first; }",
            CoreScriptKind.JS),
        WholeFile(
            "js-template-class-eager",
            "/** @template T */\nclass Box {}",
            CoreScriptKind.JS),
        WholeFile(
            "js-typedef-unhosted",
            "/** @typedef {string} UserId */\nconst id = source;",
            CoreScriptKind.JS),
        WholeFile(
            "js-typedef-namespace-unhosted",
            "/** @typedef {{name: string}} Models.User */\nconst user = source;",
            CoreScriptKind.JS),
        WholeFile(
            "js-typedef-properties-unhosted",
            "/**\n * @typedef {Object} Options\n * @property {string} name The name.\n * @property {number} [count] The count.\n */\nconst options = source;",
            CoreScriptKind.JS),
        WholeFile(
            "js-callback-unhosted",
            "/**\n * @callback Handler\n * @param {string} value The value.\n */\nconst handler = source;",
            CoreScriptKind.JS),
        WholeFile(
            "js-overload-unhosted",
            "/**\n * @overload\n * @param {string} value\n * @returns {number}\n */\nfunction parse(value) { return value; }",
            CoreScriptKind.JS),
        WholeFile(
            "js-implements-augments-class-eager",
            "/** @implements {Disposable}\n * @extends {Base<string>}\n */\nclass Derived extends Base {}",
            CoreScriptKind.JS),
        WholeFile("js-override-class-eager", "/** @override */\nclass Derived {}", CoreScriptKind.JS),
        WholeFile(
            "js-override-method-eager",
            "class Derived { /** @override */ method() { return 1; } }",
            CoreScriptKind.JS),
        WholeFile(
            "js-readonly-object-method-skip",
            "const obj = { /** @readonly */ method() { return 1; } };",
            CoreScriptKind.JS),
        WholeFile(
            "js-readonly-property-eager",
            "class Model { /** @readonly */ value = 1; }",
            CoreScriptKind.JS),
        WholeFile(
            "js-type-property-eager",
            "class Model { /** @type {string} */ name = \"\"; }",
            CoreScriptKind.JS),
        WholeFile(
            "js-type-return-eager",
            "function getValue() { /** @type {number} */ return 1; }",
            CoreScriptKind.JS),
        WholeFile(
            "js-satisfies-return-eager",
            "function make() { /** @satisfies {{x: number}} */ return { x: 1 }; }",
            CoreScriptKind.JS),
        WholeFile(
            "js-variadic-param-eager",
            "/** @param {...string} values */\nfunction log(values) { return values; }",
            CoreScriptKind.JS),
        WholeFile(
            "js-name-first-param-eager",
            "/** @param value {string} */\nfunction take(value) { return value; }",
            CoreScriptKind.JS),
        WholeFile(
            "js-template-constrained-function-eager",
            "/** @template {object} T,U */\nfunction combiner(first, second) { return first; }",
            CoreScriptKind.JS),
        WholeFile(
            "js-typedef-template-unhosted",
            "/**\n * @template T\n * @typedef {{value: T}} Box\n */\nconst box = source;",
            CoreScriptKind.JS),
        WholeFile(
            "js-callback-template-unhosted",
            "/**\n * @template T\n * @callback Mapper\n * @param {T} value\n */\nconst mapper = source;",
            CoreScriptKind.JS),
        WholeFile(
            "js-callback-missing-param-unhosted",
            "/**\n * @callback Handler\n * @param {string}\n */\nconst handler = source;",
            CoreScriptKind.JS),
        WholeFile(
            "js-import-reparse-named",
            "/** @import { Foo as Bar } from \"./types.js\" */\nconst value = source;",
            CoreScriptKind.JS,
            skipReferenceCollection: true),
        WholeFile(
            "js-import-reparse-namespace",
            "/** @import * as Types from \"./types.js\" */\nconst value = source;",
            CoreScriptKind.JS,
            skipReferenceCollection: true),
        WholeFile(
            "js-import-reparse-default",
            "/** @import Default from \"./types.js\" */\nconst value = source;",
            CoreScriptKind.JS,
            skipReferenceCollection: true),
        WholeFile(
            "js-import-reparse-default-named",
            "/** @import Default, { Foo } from \"./types.js\" */\nconst value = source;",
            CoreScriptKind.JS,
            skipReferenceCollection: true),
        WholeFile(
            "js-typedef-import-type-unhosted",
            "/** @typedef {import(\"./types.js\").Foo} ImportedFoo */\nconst value = source;",
            CoreScriptKind.JS,
            skipReferenceCollection: true),
        WholeFile("js-duplicate-type-diagnostic", "/** @type {string}\n * @type {number}\n */\nfoo;", CoreScriptKind.JS),
        WholeFile("js-missing-close-diagnostic", "/** @type {string */\nfoo;", CoreScriptKind.JS),
        WholeFile("ts-type-variable-lazy", "/** @type {string} */\nconst value = 1;", CoreScriptKind.TS),
        WholeFile("ts-deprecated-variable-lazy", "/** @deprecated Legacy */\nconst value = 1;", CoreScriptKind.TS),
        WholeFile("ts-param-variable-lazy", "/** @param {string} value */\nconst value = 1;", CoreScriptKind.TS),
        WholeFile("ts-see-variable-eager", "/** @see Foo */\nconst value = 1;", CoreScriptKind.TS),
        WholeFile("ts-link-variable-eager", "/** See {@link Foo.Bar}. */\nconst value = 1;", CoreScriptKind.TS),
        WholeFile(
            "ts-deprecated-see-variable-eager",
            "/**\n * @deprecated Legacy\n * @see Foo\n */\nconst value = 1;",
            CoreScriptKind.TS),
        WholeFile("ts-see-expression-eager", "/** @see Foo */\nfoo;", CoreScriptKind.TS),
        WholeFile("ts-link-expression-eager", "/** See {@link Foo.Bar} for details. */\nfoo;", CoreScriptKind.TS),
    ];

    private static async Task<int> Main(string[] args)
    {
        try
        {
            Options options = ParseOptions(args);
            List<OracleResponse> csharpResults = CaptureCSharpFixtures();
            csharpResults.AddRange(CaptureWholeFileFixtures());
            List<OracleResponse> oracleResults = await RunGoOracleAsync(options);
            Require(oracleResults.Count == csharpResults.Count, "Go oracle response count mismatch");
            for (int index = 0; index < Fixtures.Length; index++)
            {
                CompareResponse(oracleResults[index], csharpResults[index], Fixtures[index].Name);
            }

            int wholeOffset = Fixtures.Length;
            for (int index = 0; index < WholeFileFixtures.Length; index++)
            {
                CompareResponse(
                    oracleResults[wholeOffset + index],
                    csharpResults[wholeOffset + index],
                    WholeFileFixtures[index].Name);
            }

            await Console.Out.WriteLineAsync(
                $"PASS jsdocparser: {Fixtures.Length} direct JSDoc fixtures and {WholeFileFixtures.Length} " +
                "whole-file JS/TS parses matched the locked Go parser with exact ASTs, flags, UTF-8 positions, " +
                "JSDoc caches, parent links, counts, and diagnostics.");
            return 0;
        }
        catch (Exception exception)
        {
            await Console.Error.WriteLineAsync(exception.Message);
            return 1;
        }
    }

    private static void CompareResponse(OracleResponse expected, OracleResponse actual, string name)
    {
        Require(expected.Id == name, $"Oracle order mismatch at {name}");
        Require(actual.Id == name, $"C# order mismatch at {name}");
        JsonNode? expectedNode = JsonNode.Parse(JsonSerializer.Serialize(expected, JsonOptions));
        JsonNode? actualNode = JsonNode.Parse(JsonSerializer.Serialize(actual, JsonOptions));
        string? difference = FirstDifference(expectedNode, actualNode, "$");
        if (difference is not null)
        {
            throw new InvalidOperationException(
                $"{name}: JSDoc AST mismatch at {difference}\n"
                + $"Go oracle: {JsonSerializer.Serialize(expected, JsonOptions)}\n"
                + $"C# result: {JsonSerializer.Serialize(actual, JsonOptions)}");
        }
    }

    private static JSDocFixture Fixture(string name, string comment, CoreScriptKind scriptKind = CoreScriptKind.JS)
    {
        string extension = scriptKind == CoreScriptKind.TS ? ".ts" : ".js";
        return new JSDocFixture(name, comment + "\nconst target = 1;", scriptKind, "/oracle/input" + extension);
    }

    private static WholeFileFixture WholeFile(
        string name,
        string source,
        CoreScriptKind scriptKind,
        bool skipReferenceCollection = false)
    {
        string extension = scriptKind == CoreScriptKind.TS ? ".ts" : ".js";
        return new WholeFileFixture(
            name,
            source,
            scriptKind,
            "/oracle/input" + extension,
            skipReferenceCollection);
    }

    private static List<OracleResponse> CaptureCSharpFixtures()
    {
        var results = new List<OracleResponse>(Fixtures.Length);
        foreach (JSDocFixture fixture in Fixtures)
        {
            var parser = new Parser();
            Node target = CreateTargetNode(parser, fixture.Source);
            var options = new SourceFileParseOptions
            {
                FileName = new RootedFilePath(fixture.FileName),
                PathKey = new PathKey(fixture.FileName),
            };
            SourceFile file = parser.Factory.NewSourceFile(options, fixture.Source, null, null).AsSourceFile();
            file.ScriptKind = fixture.ScriptKind;

            Node[]? docs = Parser.ParseJSDocForNode(file, target);
            if (fixture.ScriptKind == CoreScriptKind.TS)
            {
                Node[]? resolved = file.ResolveJSDoc(target);
                Require(resolved is not null && docs is not null && resolved.Length == docs.Length,
                    $"{fixture.Name}: registered lazy JSDoc callback");
                Require(ReferenceEquals(resolved, file.ResolveJSDoc(target)),
                    $"{fixture.Name}: SourceFile JSDoc cache identity");
            }

            var result = new OracleResponse
            {
                Id = fixture.Name,
                Jsdocs = docs is null
                    ? null
                    : docs.Select(doc =>
                    {
                        Require(ReferenceEquals(doc.Parent, target), $"{fixture.Name}: root JSDoc parent");
                        return CaptureNode(doc, -1, new Dictionary<Node, int>(), fixture.Name);
                    }).ToArray(),
            };

            Parser diagnosticParser = Parser.CreateJSDocParser(file);
            Kind initialToken = diagnosticParser.Token;
            NodeFlags initialContextFlags = diagnosticParser.ContextFlags;
            ParsingContexts initialParsingContexts = diagnosticParser.ParsingContexts;
            bool initialAwaitIdentifier = diagnosticParser.StatementHasAwaitIdentifier;
            Node diagnosticTarget = CreateTargetNode(diagnosticParser, fixture.Source);
            List<CommentRange> ranges = ParserUtilities.GetJSDocCommentRanges(
                diagnosticParser.Factory,
                commentRanges: null,
                diagnosticTarget,
                fixture.Source);
            int pos = diagnosticTarget.Pos();
            foreach (CommentRange range in ranges)
            {
                Node? parsed = diagnosticParser.ParseJSDocComment(
                    diagnosticTarget,
                    range.Pos,
                    range.End,
                    pos);
                if (parsed is not null)
                {
                    pos = parsed.End();
                }
            }

            Require(diagnosticParser.SourceText == fixture.Source, $"{fixture.Name}: source text restoration");
            Require(diagnosticParser.Token == initialToken, $"{fixture.Name}: parser token restoration");
            Require(diagnosticParser.ContextFlags == initialContextFlags, $"{fixture.Name}: context flag restoration");
            Require(diagnosticParser.ParsingContexts == initialParsingContexts, $"{fixture.Name}: parsing context restoration");
            Require(
                diagnosticParser.StatementHasAwaitIdentifier == initialAwaitIdentifier,
                $"{fixture.Name}: await identifier state restoration");
            Require(diagnosticParser.Scanner.Text() == fixture.Source, $"{fixture.Name}: scanner text restoration");
            Require(
                diagnosticParser.Scanner.TokenStart() == 0
                    && diagnosticParser.Scanner.TokenFullStart() == 0
                    && diagnosticParser.Scanner.TokenEnd() == 0,
                $"{fixture.Name}: scanner position restoration");

            result.ParseDiagnostics = CaptureDiagnostics(
                diagnosticParser.ParseDiagnostics,
                diagnosticParser.ParseDiagnosticsIsAllocated);
            result.JsdocDiagnostics = CaptureDiagnostics(diagnosticParser.JSDocDiagnostics, nonNilWhenEmpty: false);
            results.Add(result);
        }

        return results;
    }

    private static List<OracleResponse> CaptureWholeFileFixtures()
    {
        var results = new List<OracleResponse>(WholeFileFixtures.Length);
        foreach (WholeFileFixture fixture in WholeFileFixtures)
        {
            var options = new SourceFileParseOptions
            {
                FileName = new RootedFilePath(fixture.FileName),
                PathKey = new PathKey(fixture.FileName),
            };
            SourceFile file = fixture.SkipReferenceCollection
                ? ParseSourceFileWithoutReferenceCollection(options, fixture.Source, fixture.ScriptKind)
                : Parser.ParseSourceFile(options, fixture.Source, fixture.ScriptKind);
            var wholeFile = new WholeFileSnapshot
            {
                Node = CaptureNode(file, -1, new Dictionary<Node, int>(), fixture.Name),
                ScriptKind = (int)file.ScriptKind,
                LanguageVariant = (int)file.LanguageVariant,
                IsDeclarationFile = file.IsDeclarationFile,
                NodeCount = file.NodeCount,
                TextCount = file.TextCount,
                IdentifierCount = file.IdentifierCount,
                ReparsedCloneCount = file.ReparsedClones?.Length ?? 0,
                ReparsedClones = file.ReparsedClones?.Select(clone =>
                    CaptureNode(clone, -1, new Dictionary<Node, int>(), fixture.Name + ":clone")).ToArray(),
                JsdocEntries = [],
                ParseDiagnostics = CaptureDiagnostics(file.Diagnostics(), nonNilWhenEmpty: false),
                JsdocDiagnostics = CaptureDiagnostics(file.JSDocDiagnostics(), nonNilWhenEmpty: false),
            };

            CollectJSDocEntries(file, file, "root", wholeFile.JsdocEntries, fixture.Name);

            results.Add(new OracleResponse
            {
                Id = fixture.Name,
                WholeFile = wholeFile,
            });
        }

        return results;
    }

    private static SourceFile ParseSourceFileWithoutReferenceCollection(
        SourceFileParseOptions options,
        string source,
        CoreScriptKind scriptKind)
    {
        var seed = new Parser();
        SourceFile seedFile = seed.Factory.NewSourceFile(options, source, null, null).AsSourceFile();
        seedFile.ScriptKind = scriptKind;
        Parser parser = Parser.CreateJSDocParser(seedFile);
        parser.NextToken();
        int pos = parser.NodePos();
        Node[]? statements = parser.ParseListIndex(
            ParsingContext.SourceElements,
            static (current, index) => current.ParseToplevelStatement(index));
        int end = parser.NodePos();
        JSDocScannerInfo endJSDoc = parser.GetJSDocScannerInfo();
        Node eof = parser.ParseTokenNode();
        parser.WithJSDoc(eof, endJSDoc);
        if (parser.ReparseList is { Count: > 0 } trailing)
        {
            statements = statements is null ? trailing.ToArray() : [.. statements, .. trailing];
            parser.ReparseList = null;
        }

        Node node = parser.FinishNode(
            parser.Factory.NewSourceFile(
                options,
                source,
                parser.NewNodeList(new TextRange(pos, end), statements),
                eof),
            pos);
        SourceFile result = node.AsSourceFile();
        parser.FinishSourceFile(result, isDeclarationFile: false);
        return result;
    }

    private static void CollectJSDocEntries(
        SourceFile file,
        Node node,
        string path,
        List<JSDocEntrySnapshot> entries,
        string fixtureName)
    {
        if ((node.Flags & NodeFlags.HasJSDoc) != 0)
        {
            CaptureJSDocEntry(file, node, path, entries, fixtureName);
        }

        int childIndex = 0;
        node.ForEachChild(child =>
        {
            string childPath = childIndex.ToString(CultureInfo.InvariantCulture);
            if (path != "root")
            {
                childPath = path + "." + childPath;
            }

            CollectJSDocEntries(file, child, childPath, entries, fixtureName);
            childIndex++;
            return false;
        });
    }

    private static void CaptureJSDocEntry(
        SourceFile file,
        Node target,
        string targetName,
        List<JSDocEntrySnapshot> entries,
        string fixtureName)
    {
        if ((target.Flags & NodeFlags.HasJSDoc) == 0)
        {
            return;
        }

        Node[]? docs = file.ResolveJSDoc(target);
        if (docs is null)
        {
            return;
        }

        Require(
            ReferenceEquals(docs, file.ResolveJSDoc(target)),
            $"{fixtureName}: {targetName} JSDoc cache identity");

        entries.Add(new JSDocEntrySnapshot
        {
            Target = targetName,
            Jsdocs = docs.Select(doc =>
            {
                if (target.Kind != Kind.JSTypeAliasDeclaration)
                {
                    Require(
                        ReferenceEquals(doc.Parent, target),
                        $"{fixtureName}: {targetName} JSDoc parent");
                }

                return CaptureNode(doc, -1, new Dictionary<Node, int>(), fixtureName + ":" + targetName);
            }).ToArray(),
        });
    }

    private static Node CreateTargetNode(Parser parser, string source)
    {
        Node target = parser.Factory.NewVariableStatement(
            modifiers: null,
            parser.Factory.NewVariableDeclarationList(declarations: null, NodeFlags.None));
        target.Loc = new TextRange(0, Encoding.UTF8.GetByteCount(source));
        return target;
    }

    private static NodeSnapshot CaptureNode(
        Node node,
        int parent,
        Dictionary<Node, int> indexes,
        string fixtureName)
    {
        int index = indexes.Count;
        indexes.Add(node, index);
        var result = new NodeSnapshot
        {
            Kind = (int)node.Kind,
            KindName = node.KindString().StartsWith("Kind", StringComparison.Ordinal)
                ? node.KindString()[4..]
                : node.KindString(),
            Pos = node.Pos(),
            End = node.End(),
            Flags = (uint)node.Flags,
            ModifierFlags = (uint)NodeAccessors.ModifierFlags(node),
            Parent = parent,
            ActualParentKind = node.Parent is null ? -1 : (int)node.Parent.Kind,
            Lists = [],
            Children = [],
        };
        result.Text = CaptureText(node);
        CaptureSpecific(node, result);
        CaptureLists(node, result);

        node.ForEachChild(child =>
        {
            Require(
                ReferenceEquals(child.Parent, node),
                $"{fixtureName}: child {child.Kind} does not point to parent {node.Kind}");
            result.Children.Add(CaptureNode(child, index, indexes, fixtureName));
            return false;
        });
        return result;
    }

    private static string? CaptureText(Node node)
    {
        if (NodeAccessors.LiteralLikeData(node) is { } literal)
        {
            return literal.Text;
        }

        switch (node)
        {
            case Identifier identifier:
                return identifier.Text;
            case PrivateIdentifier privateIdentifier:
                return privateIdentifier.Text;
            case JSDocText jsdocText:
                return NodeAccessors.Text(jsdocText);
            case JSDocLink jsdocLink:
                return NodeAccessors.Text(jsdocLink);
            case JSDocLinkPlain jsdocLinkPlain:
                return NodeAccessors.Text(jsdocLinkPlain);
            case JSDocLinkCode jsdocLinkCode:
                return NodeAccessors.Text(jsdocLinkCode);
            default:
                return null;
        }
    }

    private static void CaptureSpecific(Node node, NodeSnapshot result)
    {
        switch (node)
        {
            case JSDocParameterOrPropertyTag parameterTag:
                result.IsBracketed = parameterTag.IsBracketed;
                result.IsNameFirst = parameterTag.IsNameFirst;
                break;
            case JSDocTypeLiteral typeLiteral:
                result.IsArrayType = typeLiteral.IsArrayType;
                break;
            case ImportClause importClause:
                result.PhaseModifier = (int)importClause.PhaseModifier;
                break;
        }
    }

    private static void CaptureLists(Node node, NodeSnapshot result)
    {
        if (node.Kind == Kind.JSDoc
            || node.Kind >= Kind.FirstJSDocTagNode && node.Kind <= Kind.LastJSDocTagNode)
        {
            AppendList(result, "comment", NodeAccessors.CommentList(node));
        }

        switch (node)
        {
            case SourceFile sourceFile:
                AppendList(result, "statements", sourceFile.Statements);
                break;
            case VariableDeclarationList declarationList:
                AppendList(result, "declarations", declarationList.Declarations);
                break;
            case JSDoc jsdoc:
                AppendList(result, "tags", jsdoc.Tags);
                break;
            case JSDocTemplateTag templateTag:
                AppendList(result, "typeParameters", templateTag.TypeParameters);
                break;
            case JSDocSignature signature:
                AppendList(result, "typeParameters", signature.TypeParameters);
                AppendList(result, "parameters", signature.Parameters);
                break;
            case TypeReferenceNode typeReference:
                AppendList(result, "typeArguments", typeReference.TypeArguments);
                break;
            case TypeLiteralNode typeLiteral:
                AppendList(result, "members", typeLiteral.Members);
                break;
            case FunctionTypeNode functionType:
                AppendList(result, "typeParameters", functionType.TypeParameters);
                AppendList(result, "parameters", functionType.Parameters);
                break;
            case ConstructorTypeNode constructorType:
                AppendList(result, "typeParameters", constructorType.TypeParameters);
                AppendList(result, "parameters", constructorType.Parameters);
                break;
            case UnionTypeNode unionType:
                AppendList(result, "types", unionType.Types);
                break;
            case IntersectionTypeNode intersectionType:
                AppendList(result, "types", intersectionType.Types);
                break;
            case TupleTypeNode tupleType:
                AppendList(result, "elements", tupleType.Elements);
                break;
            case NamedImports namedImports:
                AppendList(result, "elements", namedImports.Elements);
                break;
            case NamedExports namedExports:
                AppendList(result, "elements", namedExports.Elements);
                break;
        }
    }

    private static void AppendList(NodeSnapshot result, string name, NodeList? list)
    {
        if (list is null)
        {
            return;
        }

        result.Lists.Add(new ListSnapshot
        {
            Name = name,
            Pos = list.Pos(),
            End = list.End(),
            Count = list.Nodes?.Length ?? 0,
            NodesNull = list.Nodes is null,
        });
    }

    private static DiagnosticSnapshot[]? CaptureDiagnostics(
        IReadOnlyList<Diagnostic>? diagnostics,
        bool nonNilWhenEmpty)
    {
        if (diagnostics is null)
        {
            return null;
        }

        if (diagnostics.Count == 0)
        {
            return nonNilWhenEmpty ? [] : null;
        }

        return diagnostics.Select(diagnostic => new DiagnosticSnapshot
        {
            Code = diagnostic.Code(),
            Pos = diagnostic.Pos(),
            End = diagnostic.End(),
        }).ToArray();
    }

    private static async Task<List<OracleResponse>> RunGoOracleAsync(Options options)
    {
        string temporaryDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-jsdocparser-verify-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(temporaryDirectory);
        try
        {
            string replacedPath = options.TscRoot.Replace('\\', '/');
            string goMod = string.Concat(
                "module github.com/microsoft/TypeScript/tsc/jsdocparsercerify\n\n",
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
            File.Copy(
                options.OracleSourcePath,
                Path.Combine(temporaryDirectory, "main.go"),
                overwrite: true);

            string goExecutable = ResolveGo1274Executable();
            Dictionary<string, string?> environment = new()
            {
                ["GOTOOLCHAIN"] = Path.IsPathRooted(goExecutable) ? "local" : "go1.27.4",
                ["GOWORK"] = "off",
                ["GOPROXY"] = "off",
                ["GOSUMDB"] = "off",
            };
            string oracleBinary = Path.Combine(
                temporaryDirectory,
                OperatingSystem.IsWindows() ? "jsdoc-oracle.exe" : "jsdoc-oracle");
            ProcessResult build = await RunProcessAsync(
                goExecutable,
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

            var requests = new List<OracleRequest>(Fixtures.Length + WholeFileFixtures.Length);
            foreach (JSDocFixture fixture in Fixtures)
            {
                requests.Add(new OracleRequest
                {
                    Id = fixture.Name,
                    Mode = "direct",
                    Source = fixture.Source,
                    ScriptKind = fixture.ScriptKind == CoreScriptKind.TS ? "TS" : "JS",
                });
            }

            foreach (WholeFileFixture fixture in WholeFileFixtures)
            {
                requests.Add(new OracleRequest
                {
                    Id = fixture.Name,
                    Mode = "wholeFile",
                    Source = fixture.Source,
                    ScriptKind = fixture.ScriptKind == CoreScriptKind.TS ? "TS" : "JS",
                });
            }

            string input = JsonSerializer.Serialize(requests, JsonOptions);
            ProcessResult run = await RunProcessAsync(
                oracleBinary,
                [],
                temporaryDirectory,
                environment,
                input,
                timeoutMilliseconds: 60_000);
            if (run.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"Go oracle run failed (exit {run.ExitCode}).\n{run.StandardOutput}\n{run.StandardError}");
            }

            return JsonSerializer.Deserialize<List<OracleResponse>>(run.StandardOutput, JsonOptions)
                ?? throw new InvalidOperationException("Go oracle returned no JSON response.");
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

        return new ProcessResult(
            process.ExitCode,
            await outputTask,
            await errorTask);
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
        string toolchainRelative = Path.Combine(
            "golang.org",
            $"toolchain@v0.0.1-go1.27.4.{goOs}-{goArch}",
            "bin",
            executableName);
        List<string> moduleCaches = [];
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
            string candidate = Path.Combine(cache, toolchainRelative);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return "go";
    }

    private static Options ParseOptions(string[] args)
    {
        string upstream = Path.Combine(".reference", "TypeScript", "tsc", "internal");
        string oracle = Path.Combine("eng", "verify", "jsdocparser", "upstream-oracle", "main.go");
        for (int index = 0; index < args.Length; index++)
        {
            switch (args[index])
            {
                case "--upstream" when index + 1 < args.Length:
                    upstream = args[++index];
                    break;
                case "--oracle" when index + 1 < args.Length:
                    oracle = args[++index];
                    break;
                default:
                    throw new ArgumentException(
                        $"Unknown argument '{args[index]}'. Usage: --upstream <tsc/internal> [--oracle <main.go>]");
            }
        }

        string internalDirectory = Path.GetFullPath(upstream);
        Require(
            File.Exists(Path.Combine(internalDirectory, "parser", "jsdoc.go")),
            $"Upstream parser/jsdoc.go not found under '{internalDirectory}'.");
        string tscRoot = Directory.GetParent(internalDirectory)?.FullName
            ?? throw new InvalidOperationException("Unable to resolve tsc module root.");
        Require(File.Exists(Path.Combine(tscRoot, "go.mod")), "Upstream go.mod was not found.");
        Require(File.Exists(Path.Combine(tscRoot, "go.sum")), "Upstream go.sum was not found.");
        string oracleSourcePath = Path.GetFullPath(oracle);
        Require(File.Exists(oracleSourcePath), $"Go oracle source not found at '{oracleSourcePath}'.");
        return new Options(tscRoot, oracleSourcePath);
    }

    private static string? FirstDifference(JsonNode? expected, JsonNode? actual, string path)
    {
        if (expected is null || actual is null)
        {
            return expected is null && actual is null ? null : path;
        }

        if (expected is JsonObject expectedObject && actual is JsonObject actualObject)
        {
            foreach ((string key, JsonNode? expectedValue) in expectedObject)
            {
                if (!actualObject.TryGetPropertyValue(key, out JsonNode? actualValue))
                {
                    return path + "." + key + " (missing)";
                }

                string? difference = FirstDifference(expectedValue, actualValue, path + "." + key);
                if (difference is not null)
                {
                    return difference;
                }
            }

            foreach ((string key, _) in actualObject)
            {
                if (!expectedObject.ContainsKey(key))
                {
                    return path + "." + key + " (unexpected)";
                }
            }

            return null;
        }

        if (expected is JsonArray expectedArray && actual is JsonArray actualArray)
        {
            if (expectedArray.Count != actualArray.Count)
            {
                return $"{path}.length (expected {expectedArray.Count}, actual {actualArray.Count})";
            }

            for (int index = 0; index < expectedArray.Count; index++)
            {
                string? difference = FirstDifference(
                    expectedArray[index],
                    actualArray[index],
                    $"{path}[{index}]");
                if (difference is not null)
                {
                    return difference;
                }
            }

            return null;
        }

        return JsonNode.DeepEquals(expected, actual) ? null : path;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private sealed record JSDocFixture(string Name, string Source, CoreScriptKind ScriptKind, string FileName);

    private sealed record WholeFileFixture(
        string Name,
        string Source,
        CoreScriptKind ScriptKind,
        string FileName,
        bool SkipReferenceCollection);

    private sealed record Options(string TscRoot, string OracleSourcePath);

    private sealed record ProcessResult(int ExitCode, string StandardOutput, string StandardError);

    private sealed class OracleResponse
    {
        public string Id { get; set; } = string.Empty;

        public NodeSnapshot[]? Jsdocs { get; set; }

        public DiagnosticSnapshot[]? ParseDiagnostics { get; set; }

        public DiagnosticSnapshot[]? JsdocDiagnostics { get; set; }

        public WholeFileSnapshot? WholeFile { get; set; }
    }

    private sealed class OracleRequest
    {
        public string Id { get; set; } = string.Empty;

        public string Mode { get; set; } = string.Empty;

        public string Source { get; set; } = string.Empty;

        public string ScriptKind { get; set; } = string.Empty;
    }

    private sealed class WholeFileSnapshot
    {
        public NodeSnapshot Node { get; set; } = new();

        public int ScriptKind { get; set; }

        public int LanguageVariant { get; set; }

        public bool IsDeclarationFile { get; set; }

        public int NodeCount { get; set; }

        public int TextCount { get; set; }

        public int IdentifierCount { get; set; }

        public int ReparsedCloneCount { get; set; }

        public NodeSnapshot[]? ReparsedClones { get; set; }

        public List<JSDocEntrySnapshot> JsdocEntries { get; set; } = [];

        public DiagnosticSnapshot[]? ParseDiagnostics { get; set; }

        public DiagnosticSnapshot[]? JsdocDiagnostics { get; set; }
    }

    private sealed class JSDocEntrySnapshot
    {
        public string Target { get; set; } = string.Empty;

        public NodeSnapshot[] Jsdocs { get; set; } = [];
    }

    private sealed class NodeSnapshot
    {
        public int Kind { get; set; }

        public string KindName { get; set; } = string.Empty;

        public int Pos { get; set; }

        public int End { get; set; }

        public uint Flags { get; set; }

        public uint ModifierFlags { get; set; }

        public string? Text { get; set; }

        public bool? IsBracketed { get; set; }

        public bool? IsNameFirst { get; set; }

        public bool? IsArrayType { get; set; }

        public int? PhaseModifier { get; set; }

        public List<ListSnapshot> Lists { get; set; } = [];

        public List<NodeSnapshot> Children { get; set; } = [];

        public int Parent { get; set; }

        public int ActualParentKind { get; set; }
    }

    private sealed class ListSnapshot
    {
        public string Name { get; set; } = string.Empty;

        public int Pos { get; set; }

        public int End { get; set; }

        public int Count { get; set; }

        public bool NodesNull { get; set; }
    }

    private sealed class DiagnosticSnapshot
    {
        public int Code { get; set; }

        public int Pos { get; set; }

        public int End { get; set; }
    }
}
