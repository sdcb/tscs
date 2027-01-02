// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/{parser,printer}.
// Apache-2.0 modifications: offline byte-for-byte Go printer differential verifier for TypeScriptCS.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Printer.Emit;
using TypeScriptCS.Printer.Writer;
using TypeScriptCS.SourceMap;
using TypeScriptCS.TsPath;
using ParserClass = TypeScriptCS.Parser.Parser;

namespace PrinterEmitVerifier;

internal static class Program
{
    private const string RequiredGoVersion = "go1.27.4";

    private static int Main(string[] args)
    {
        string? temporaryDirectory = null;
        try
        {
            string repositoryRoot = FindRepositoryRoot();
            string? requestedUpstream = ParseUpstreamArgument(args);
            string internalRoot = ResolveUpstreamDirectory(repositoryRoot, requestedUpstream);
            temporaryDirectory = PrepareOracleModule(repositoryRoot, internalRoot);

            IReadOnlyList<EmitCase> cases = BuildCases();
            List<string> commands = new(cases.Count);
            List<string> expectedHex = new(cases.Count);
            foreach (EmitCase emitCase in cases)
            {
                try
                {
                    string actual = EmitWithTypeScriptCS(emitCase);
                    expectedHex.Add(OutputHex(actual));
                }
                catch (Exception exception)
                {
                    throw new InvalidOperationException(
                        $"TypeScriptCS printer failed for case {commands.Count + 1}: {emitCase.Source}\n" +
                        exception.GetType().Name + ": " + exception.Message,
                        exception);
                }

                commands.Add(BuildCommand(emitCase));
            }

            string[] handlerSources =
            [
                "var a = 1, b = [2, ...xs]; f(a ? b : c);",
                "const f = (x) => x ?? 0;",
                "function f(a = 1) { return {a}; }",
                "for (let i = 0; i < n; i++) { if (i) continue; }",
                "({ a: 1, ...b }); new Foo();",
            ];
            List<string> expectedHandlerLines = new(handlerSources.Length);
            foreach (string source in handlerSources)
            {
                (string outputHex, string events) = EmitHandlersWithTypeScriptCS(source);
                expectedHandlerLines.Add(outputHex + "|" + events);
                commands.Add("handlers " + WireHex(source));
            }

            (string Operation, string Source)[] contextScenarios =
            [
                ("comments", "var x = \"é\";"),
                ("noascii", "var x = \"é😀\";"),
                ("multiline", "var o = { a: 1, b: 2 };"),
                ("indirect", "f(a);"),
                ("singleline", "function f() {\n    return 1;\n}\n"),
                ("startnewline", "var x = [a, b];"),
                ("noindent", "var x = a\n    + b;\n"),
                ("surrogate", "var x = \"é\";"),
                ("partial", "return /* before */ value /* after */;"),
            ];
            List<string> expectedContextHex = new(contextScenarios.Length);
            foreach ((string operation, string source) in contextScenarios)
            {
                expectedContextHex.Add(OutputHex(EmitContextWithTypeScriptCS(operation, source)));
                commands.Add($"context {operation} {WireHex(source)}");
            }

            (Kind Kind, int Ordinal, string Source)[] directScenarios =
            [
                (Kind.InterfaceDeclaration, 0, "export interface Box<T> extends Base<T> { value: T; }"),
                (Kind.TypeAliasDeclaration, 0, "type M<T> = { readonly [K in keyof T]-?: T[K] };"),
                (Kind.MappedType, 0, "type M<T> = { readonly [K in keyof T]-?: T[K] };"),
                (Kind.TypeLiteral, 0, "type X = { a: string; m(x: number): void };"),
                (Kind.FunctionType, 0, "type F = (x: string, ...rest: number[]) => Promise<void>;"),
                (Kind.ConditionalType, 0, "type C<T> = T extends string ? Array<T> : never;"),
                (Kind.ImportDeclaration, 0, "import d, { a as b, type T } from \"m\" with { type: \"json\" };"),
                (Kind.ExportDeclaration, 0, "export type { A as B } from \"m\";"),
                (Kind.ImportSpecifier, 1, "import d, { a as b, type T } from \"m\" with { type: \"json\" };"),
                (Kind.ExportSpecifier, 0, "export type { A as B } from \"m\";"),
                (Kind.ImportAttributes, 0, "import d from \"m\" with { type: \"json\" };"),
                (Kind.EnumDeclaration, 0, "const enum E { A, B = 2 }"),
                (Kind.EnumMember, 1, "const enum E { A, B = 2 }"),
                (Kind.PropertySignature, 0, "interface I { readonly x?: string; }"),
                (Kind.MethodSignature, 0, "interface I { m<T>(x: T): T; }"),
                (Kind.ClassDeclaration, 0, "class C<T> extends B<T> implements I<T> { x = 1; m(): void {} }"),
                (Kind.PropertyDeclaration, 0, "class C<T> extends B<T> implements I<T> { x = 1; m(): void {} }"),
                (Kind.MethodDeclaration, 0, "class C<T> extends B<T> implements I<T> { x = 1; m(): void {} }"),
                (Kind.TypeParameter, 0, "interface Box<T extends string = \"a\"> {}"),
                (Kind.Parameter, 0, "function f(x: number, y = 1) {}"),
                (Kind.HeritageClause, 0, "interface I extends A, B {}"),
                (Kind.VariableDeclarationList, 0, "var x = 1, y = 2;"),
                (Kind.QualifiedName, 0, "type Q = A.B.C;"),
                (Kind.UnionType, 0, "type U = string | number;"),
                (Kind.TupleType, 0, "type T = [a: string, ...rest: number[]];"),
                (Kind.CaseClause, 0, "switch (x) { case 1: break; default: y(); }"),
                (Kind.PropertyAssignment, 0, "({ a: 1 });"),
                (Kind.CatchClause, 0, "try { f(); } catch (e) { g(e); }"),
                (Kind.TemplateSpan, 0, "const x = `a${b}c`;"),
            ];
            List<string> expectedDirectHex = new(directScenarios.Length);
            foreach ((Kind kind, int ordinal, string source) in directScenarios)
            {
                expectedDirectHex.Add(OutputHex(EmitDirectNodeWithTypeScriptCS(kind, ordinal, source)));
                commands.Add($"direct {(int)kind} {ordinal.ToString(CultureInfo.InvariantCulture)} {WireHex(source)}");
            }

            (Kind Kind, int Ordinal, string Source)[] directJsxScenarios =
            [
                (Kind.JsxElement, 0, "<a>hello {name}</a>"),
                (Kind.JsxSelfClosingElement, 0, "<Component a={1} {...props} />"),
                (Kind.JsxFragment, 0, "<>hello {name}</>"),
                (Kind.JsxOpeningElement, 0, "<a b={c}>x</a>"),
                (Kind.JsxClosingElement, 0, "<a>x</a>"),
                (Kind.JsxOpeningFragment, 0, "<>x</>"),
                (Kind.JsxClosingFragment, 0, "<>x</>"),
                (Kind.JsxText, 0, "<a>hello world</a>"),
                (Kind.JsxAttributes, 0, "<a b={c} {...d} />"),
                (Kind.JsxAttribute, 0, "<a b={c} />"),
                (Kind.JsxSpreadAttribute, 0, "<a {...props} />"),
                (Kind.JsxExpression, 0, "<a>{value}</a>"),
                (Kind.JsxNamespacedName, 0, "<svg:path xml:lang=\"en\" />"),
            ];
            List<string> expectedDirectJsxHex = new(directJsxScenarios.Length);
            foreach ((Kind kind, int ordinal, string source) in directJsxScenarios)
            {
                expectedDirectJsxHex.Add(OutputHex(EmitDirectJsxNodeWithTypeScriptCS(kind, ordinal, source)));
                commands.Add($"directjsx {(int)kind} {ordinal.ToString(CultureInfo.InvariantCulture)} {WireHex(source)}");
            }

            List<(Kind Kind, bool Leading, bool Trailing, string Text, string Keyword)> noAsiScenarios =
            [
                (Kind.MultiLineCommentTrivia, false, false, " comment ", "return"),
                (Kind.MultiLineCommentTrivia, true, false, " comment ", "return"),
                (Kind.MultiLineCommentTrivia, false, true, " comment ", "return"),
                (Kind.SingleLineCommentTrivia, false, false, " comment", "return"),
                (Kind.MultiLineCommentTrivia, false, false, " first\nsecond ", "return"),
                (Kind.MultiLineCommentTrivia, false, false, " first\rsecond ", "return"),
                (Kind.MultiLineCommentTrivia, false, false, " first\r\nsecond ", "return"),
                (Kind.MultiLineCommentTrivia, false, false, " first\u2028second ", "return"),
                (Kind.MultiLineCommentTrivia, false, false, " first\u2029second ", "return"),
                (Kind.MultiLineCommentTrivia, false, false, " comment ", "throw"),
                (Kind.MultiLineCommentTrivia, true, false, " comment ", "throw"),
                (Kind.MultiLineCommentTrivia, false, true, " comment ", "throw"),
                (Kind.SingleLineCommentTrivia, false, false, " comment", "throw"),
                (Kind.MultiLineCommentTrivia, false, false, " first\nsecond ", "throw"),
                (Kind.MultiLineCommentTrivia, false, false, " first\rsecond ", "throw"),
                (Kind.MultiLineCommentTrivia, false, false, " first\r\nsecond ", "throw"),
                (Kind.MultiLineCommentTrivia, false, false, " first\u2028second ", "throw"),
                (Kind.MultiLineCommentTrivia, false, false, " first\u2029second ", "throw"),
            ];
            List<string> expectedNoAsiHex = new(noAsiScenarios.Count);
            foreach ((Kind kind, bool leading, bool trailing, string text, string keyword) in noAsiScenarios)
            {
                expectedNoAsiHex.Add(OutputHex(EmitNoAsiWithTypeScriptCS(kind, leading, trailing, text, keyword)));
                commands.Add(
                    $"noasi {(int)kind} {BoolBit(leading)} {BoolBit(trailing)} {WireHex(text)} {keyword}");
            }

            const string commentRangeSource = "/* café 😀 */\n\nvar /* é */ value /* 尾 */ = 1;";
            string expectedMappedRange = OutputHex(EmitMappedCommentNodeWithTypeScriptCS(commentRangeSource, mapRange: true));
            string expectedUnmappedRange = OutputHex(EmitMappedCommentNodeWithTypeScriptCS(commentRangeSource, mapRange: false));
            commands.Add($"commentrange map {WireHex(commentRangeSource)}");
            commands.Add($"commentrange noinvent {WireHex(commentRangeSource)}");

            (string Text, Kind Kind, bool Expected)[] tripleSlashCases =
            [
                ("", Kind.MultiLineCommentTrivia, false),
                ("", Kind.SingleLineCommentTrivia, false),
                ("/a", Kind.SingleLineCommentTrivia, false),
                ("//", Kind.SingleLineCommentTrivia, false),
                ("//a", Kind.SingleLineCommentTrivia, false),
                ("///", Kind.SingleLineCommentTrivia, false),
                ("///a", Kind.SingleLineCommentTrivia, false),
                ("///<reference path=\"foo\" />", Kind.SingleLineCommentTrivia, true),
                ("///<reference types=\"foo\" />", Kind.SingleLineCommentTrivia, true),
                ("///<reference lib=\"foo\" />", Kind.SingleLineCommentTrivia, true),
                ("///<reference no-default-lib=\"foo\" />", Kind.SingleLineCommentTrivia, true),
                ("///<amd-dependency path=\"foo\" />", Kind.SingleLineCommentTrivia, true),
                ("///<amd-module />", Kind.SingleLineCommentTrivia, true),
                ("/// <reference path=\"foo\" />", Kind.SingleLineCommentTrivia, true),
                ("/// <reference types=\"foo\" />", Kind.SingleLineCommentTrivia, true),
                ("/// <reference lib=\"foo\" />", Kind.SingleLineCommentTrivia, true),
                ("/// <reference no-default-lib=\"foo\" />", Kind.SingleLineCommentTrivia, true),
                ("/// <amd-dependency path=\"foo\" />", Kind.SingleLineCommentTrivia, true),
                ("/// <amd-module />", Kind.SingleLineCommentTrivia, true),
                ("/// <reference path=\"foo\"/>", Kind.SingleLineCommentTrivia, true),
                ("/// <reference types=\"foo\"/>", Kind.SingleLineCommentTrivia, true),
                ("/// <reference lib=\"foo\"/>", Kind.SingleLineCommentTrivia, true),
                ("/// <reference no-default-lib=\"foo\"/>", Kind.SingleLineCommentTrivia, true),
                ("/// <amd-dependency path=\"foo\"/>", Kind.SingleLineCommentTrivia, true),
                ("/// <amd-module/>", Kind.SingleLineCommentTrivia, true),
                ("/// <reference path='foo' />", Kind.SingleLineCommentTrivia, true),
                ("/// <reference types='foo' />", Kind.SingleLineCommentTrivia, true),
                ("/// <reference lib='foo' />", Kind.SingleLineCommentTrivia, true),
                ("/// <reference no-default-lib='foo' />", Kind.SingleLineCommentTrivia, true),
                ("/// <amd-dependency path='foo' />", Kind.SingleLineCommentTrivia, true),
                ("/// <reference path=\"foo\" />  ", Kind.SingleLineCommentTrivia, true),
                ("/// <reference types=\"foo\" />  ", Kind.SingleLineCommentTrivia, true),
                ("/// <reference lib=\"foo\" />  ", Kind.SingleLineCommentTrivia, true),
                ("/// <reference no-default-lib=\"foo\" />  ", Kind.SingleLineCommentTrivia, true),
                ("/// <amd-dependency path=\"foo\" />  ", Kind.SingleLineCommentTrivia, true),
                ("/// <amd-module />  ", Kind.SingleLineCommentTrivia, true),
                ("/// <foo />", Kind.SingleLineCommentTrivia, false),
                ("/// <reference />", Kind.SingleLineCommentTrivia, false),
                ("/// <amd-dependency />", Kind.SingleLineCommentTrivia, false),
            ];
            List<string> expectedTriple = new(tripleSlashCases.Length);
            foreach ((string text, Kind kind, bool expected) in tripleSlashCases)
            {
                CommentRange range = new(kind, 0, EncodeJSStringBytes(text).Length, false);
                bool actual = EmitUtilities.IsRecognizedTripleSlashComment(text, range);
                if (actual != expected)
                {
                    throw new InvalidOperationException($"Local triple-slash expectation mismatch for {text}.");
                }

                expectedTriple.Add(expected ? "1" : "0");
                commands.Add($"triple {WireHex(text)} {(int)kind}");
            }

            string[] noAsiChainSources =
            [
                "return x.y;",
                "return x[y];",
                "return x();",
                "return x`t`;",
                "return x++;",
                "return x + y;",
                "return x ? y : z;",
                "return x as T;",
                "return x satisfies T;",
                "return x!;",
                "throw x.y;",
                "throw x();",
            ];
            List<string> expectedNoAsiChain = new(noAsiChainSources.Length);
            foreach (string source in noAsiChainSources)
            {
                expectedNoAsiChain.Add(OutputHex(EmitNoAsiChainWithTypeScriptCS(source)));
                commands.Add("noasichain " + WireHex(source));
            }

            const string reuseFirst = "/*!\n * header\n */\n\nvar a = 1; // tail\n";
            const string reuseSecond = "// second\nvar b = 2;";
            (string FirstHex, string SecondHex) = EmitReusedPrinterWithTypeScriptCS(reuseFirst, reuseSecond);
            string expectedReuse = FirstHex + "|" + SecondHex;
            commands.Add($"reuse {WireHex(reuseFirst)} {WireHex(reuseSecond)}");

            const string uniqueSource = "var foo = \"bar\"; var baz = 1; var obj = { member: 2n }; let tpl = `raw`;";
            string[] uniqueNames = ["foo", "bar", "baz", "1", "member", "2n", "raw", "missing"];
            List<string> expectedUnique = new(uniqueNames.Length);
            foreach (string name in uniqueNames)
            {
                EmitContext uniqueContext = new();
                SourceFile uniqueFile = ParseSource(uniqueSource, ScriptKind.TS);
                expectedUnique.Add(uniqueContext.IsFileLevelUniqueName(uniqueFile, name, null) ? "1" : "0");
                commands.Add($"unique {WireHex(uniqueSource)} {WireHex(name)}");
            }

            List<SourceMapCase> sourceMapCases =
            [
                new("const alpha = beta + gamma;\n"),
                new("#!/usr/bin/env node\n/* café 😀 */\n// lead\nconst s = \"😀\"; // trail\nfunction f(x: number) {\n    return x + 1;\n}\n"),
                new("interface I { x: string }\ntype T = { [K in keyof I]?: I[K] };\nconst value: T = { x: \"a\" } as T;\n"),
                new("/* one */\nvar a = 1; // two\nvar b = [\n  1,\n  2\n];\n", RemoveComments: true),
                new("const alpha = beta + gamma;\n", InlineSources: true),
                new("const alpha = beta + gamma;\nfunction f() { return 1; }\n", OmitBraceSourceMapPositions: true),
                new("const alpha = beta + gamma;\n", OutFile: "/dist/out.js", SourceRoot: "/src", BaseDir: "/project", FileName: "/project/src/main.ts"),
                new("const alpha = beta + gamma;\n", NewLine: NewLineKind.CRLF, FileName: "/project/src/nested/main.ts"),
                new("/* first\r\n second */\r\nconst x = \"😀\"; // tail\r\n", NewLine: NewLineKind.CRLF),
                new("const alpha = beta + gamma;\n", InlineSources: true, OutFile: "/out.js", SourceRoot: "/root", BaseDir: "/project/src", FileName: "/project/src/a.ts"),
                new("const value = \"😀\" + beta;\n"),
                new("var a = 1;\n\n\nvar b = 2;\n", PreserveSourceNewlines: true),
                new("const alpha = beta + gamma;", OmitTrailingSemicolon: true),
            ];
            sourceMapCases.Add(new SourceMapCase(
                "var s = \"" + new string('\uD800', 1) + "\" + beta;\n"));
            sourceMapCases.Add(new SourceMapCase(""));
            sourceMapCases.Add(new SourceMapCase("#!only"));
            sourceMapCases.Add(new SourceMapCase("/* only comment */\n"));
            sourceMapCases.Add(new SourceMapCase(
                "/* header */\nimport { value } from \"./dep\";\nexport interface Box<T> { value: T; }\nexport class Impl<T> implements Box<T> { constructor(public value: T) {} run(x: T): T { return x; } }\n",
                InlineSources: true,
                FileName: "/project/src/full.ts"));
            sourceMapCases.Add(new SourceMapCase(
                "/// <reference path=\"a.d.ts\" />\n/*! license */\n\nexport interface X { a: string; }\n",
                FileName: "/project/src/main.d.ts"));
            sourceMapCases.Add(new SourceMapCase(
                "/*! license */\n\nvar x = 1; // tail\n",
                RemoveComments: true,
                InlineSources: true));
            sourceMapCases.Add(new SourceMapCase(
                "<div>\n  {/* comment */}\n  {value}\n</div>\n",
                ScriptKind: ScriptKind.TSX,
                RemoveComments: false,
                InlineSources: true));
            sourceMapCases.Add(new SourceMapCase(
                "<Component a={x} {...props} />",
                ScriptKind: ScriptKind.TSX,
                RemoveComments: false));
            sourceMapCases.Add(new SourceMapCase(
                "<div>text &amp; more</div>",
                ScriptKind: ScriptKind.TSX));
            List<string> expectedSourceMaps = new(sourceMapCases.Count);
            foreach (SourceMapCase sourceMapCase in sourceMapCases)
            {
                expectedSourceMaps.Add(EmitSourceMapWithTypeScriptCS(sourceMapCase));
                commands.Add(BuildSourceMapCommand(sourceMapCase));
            }

            (string Mode, string Source)[] sourceMapContextCases =
            [
                ("ranges", "const alpha = beta + gamma;\nfunction f(x: number) { return x + 1; }\n{ const y = 2; }\n"),
                ("nested", "const alpha = beta + gamma;\nfunction f(x: number) { return x + 1; }\n{ const y = 2; }\n"),
                ("tokenflags", "const alpha = beta + gamma;\nfunction f(x: number) { return x + 1; }\n{ const y = 2; }\n"),
                ("mapped", "const alpha = beta + gamma; // tail\n"),
                ("assigned", "const /*c*/ alpha = beta + gamma;\n"),
                ("tokenclone", "function f(x: number) { return x + 1; }\n"),
                ("adjustedsame", "const alpha = beta + gamma;\n\nfunction f() { return 1; }"),
                ("alternating", "const alpha = beta + gamma;\n"),
                ("direct", "const alpha = beta + gamma;\n"),
                ("json", "{\"alpha\": [1, 2]}\n"),
            ];
            List<string> expectedSourceMapContexts = new(sourceMapContextCases.Length);
            foreach ((string mode, string source) in sourceMapContextCases)
            {
                expectedSourceMapContexts.Add(EmitSourceMapSceneWithTypeScriptCS(mode, source));
                commands.Add($"sourcemapctx {mode} {WireHex(source)}");
            }

            string[] oracleHex = RunOracle(repositoryRoot, temporaryDirectory, commands);
            int totalComparisons = expectedHex.Count + handlerSources.Length + contextScenarios.Length +
                                   directScenarios.Length + directJsxScenarios.Length + noAsiScenarios.Count +
                                   2 + tripleSlashCases.Length +
                                   noAsiChainSources.Length + 1 + uniqueNames.Length + sourceMapCases.Count +
                                   sourceMapContextCases.Length;
            if (oracleHex.Length != totalComparisons)
            {
                throw new InvalidOperationException(
                    $"Go oracle returned {oracleHex.Length} lines for " +
                    $"{totalComparisons} commands.");
            }

            for (int index = 0; index < expectedHex.Count; index++)
            {
                string actualHex = oracleHex[index].Trim().ToLowerInvariant();
                if (!string.Equals(expectedHex[index], actualHex, StringComparison.Ordinal))
                {
                    EmitCase failedCase = cases[index];
                    string expectedText = EmitWithTypeScriptCS(failedCase);
                    throw new InvalidOperationException(
                        $"Go printer byte mismatch at case {index + 1}:\n" +
                        $"  source:   {EscapeForDisplay(failedCase.Source)}\n" +
                        $"  C# bytes: {expectedHex[index]}\n" +
                        $"  Go bytes: {actualHex}\n" +
                        $"  C# text:  {EscapeForDisplay(expectedText)}\n" +
                        $"  Go text:  {EscapeForDisplay(DecodeOracleHex(actualHex))}");
                }
            }

            for (int index = 0; index < expectedHandlerLines.Count; index++)
            {
                string actual = oracleHex[expectedHex.Count + index].Trim();
                if (!string.Equals(expectedHandlerLines[index], actual, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        $"PrintHandlers lifecycle mismatch at source {index + 1}:\n" +
                        $"  source:   {EscapeForDisplay(handlerSources[index])}\n" +
                        $"  C#:       {EscapeForDisplay(expectedHandlerLines[index])}\n" +
                        $"  Go:       {EscapeForDisplay(actual)}");
                }
            }

            for (int index = 0; index < expectedContextHex.Count; index++)
            {
                string actual = oracleHex[expectedHex.Count + handlerSources.Length + index]
                    .Trim()
                    .ToLowerInvariant();
                if (!string.Equals(expectedContextHex[index], actual, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        $"EmitContext scenario mismatch at {contextScenarios[index].Operation}:\n" +
                        $"  C# bytes: {expectedContextHex[index]}\n" +
                        $"  Go bytes: {actual}\n" +
                        $"  C# text:  {EscapeForDisplay(EmitContextWithTypeScriptCS(contextScenarios[index].Operation, contextScenarios[index].Source))}\n" +
                        $"  Go text:  {EscapeForDisplay(DecodeOracleHex(actual))}");
                }
            }

            for (int index = 0; index < expectedDirectHex.Count; index++)
            {
                string actual = oracleHex[expectedHex.Count + handlerSources.Length + contextScenarios.Length + index]
                    .Trim()
                    .ToLowerInvariant();
                if (!string.Equals(expectedDirectHex[index], actual, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        $"Direct node mismatch for {directScenarios[index].Kind}:\n" +
                        $"  C# bytes: {expectedDirectHex[index]}\n" +
                        $"  Go bytes: {actual}\n" +
                        $"  C# text:  {EscapeForDisplay(EmitDirectNodeWithTypeScriptCS(directScenarios[index].Kind, directScenarios[index].Ordinal, directScenarios[index].Source))}\n" +
                        $"  Go text:  {EscapeForDisplay(DecodeOracleHex(actual))}");
                }
            }

            int directJsxIndex = expectedHex.Count + handlerSources.Length + contextScenarios.Length + directScenarios.Length;
            for (int index = 0; index < expectedDirectJsxHex.Count; index++)
            {
                string actual = oracleHex[directJsxIndex + index].Trim().ToLowerInvariant();
                if (!string.Equals(expectedDirectJsxHex[index], actual, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        $"Direct JSX node mismatch for {directJsxScenarios[index].Kind}:\n" +
                        $"  C# bytes: {expectedDirectJsxHex[index]}\n" +
                        $"  Go bytes: {actual}\n" +
                        $"  C# text:  {EscapeForDisplay(EmitDirectJsxNodeWithTypeScriptCS(directJsxScenarios[index].Kind, directJsxScenarios[index].Ordinal, directJsxScenarios[index].Source))}\n" +
                        $"  Go text:  {EscapeForDisplay(DecodeOracleHex(actual))}");
                }
            }

            int auxiliaryIndex = directJsxIndex + directJsxScenarios.Length;
            for (int index = 0; index < expectedNoAsiHex.Count; index++)
            {
                string actual = oracleHex[auxiliaryIndex + index].Trim().ToLowerInvariant();
                if (!string.Equals(expectedNoAsiHex[index], actual, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        $"Synthetic leading-comment NoASI mismatch at scenario {index + 1}:\n" +
                        $"  C# bytes: {expectedNoAsiHex[index]}\n" +
                        $"  Go bytes: {actual}\n" +
                        $"  C# text:  {EscapeForDisplay(EmitNoAsiWithTypeScriptCS(noAsiScenarios[index].Kind, noAsiScenarios[index].Leading, noAsiScenarios[index].Trailing, noAsiScenarios[index].Text, noAsiScenarios[index].Keyword))}\n" +
                        $"  Go text:  {EscapeForDisplay(DecodeOracleHex(actual))}");
                }
            }

            int commentRangeIndex = auxiliaryIndex + expectedNoAsiHex.Count;
            string actualMappedRange = oracleHex[commentRangeIndex].Trim().ToLowerInvariant();
            string actualUnmappedRange = oracleHex[commentRangeIndex + 1].Trim().ToLowerInvariant();
            if (!string.Equals(expectedMappedRange, actualMappedRange, StringComparison.Ordinal) ||
                !string.Equals(expectedUnmappedRange, actualUnmappedRange, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    "Mapped comment-range mismatch:\n" +
                    $"  map C#/Go:       {expectedMappedRange} / {actualMappedRange}\n" +
                    $"  noinvent C#/Go:  {expectedUnmappedRange} / {actualUnmappedRange}");
            }

            int tripleIndex = commentRangeIndex + 2;
            for (int index = 0; index < expectedTriple.Count; index++)
            {
                string actual = oracleHex[tripleIndex + index].Trim();
                if (!string.Equals(expectedTriple[index], actual, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        $"Triple-slash recognition mismatch for {EscapeForDisplay(tripleSlashCases[index].Text)}: " +
                        $"C#={expectedTriple[index]}, Go={actual}");
                }
            }

            int reuseIndex = tripleIndex + expectedTriple.Count;
            for (int index = 0; index < expectedNoAsiChain.Count; index++)
            {
                string actual = oracleHex[reuseIndex + index].Trim().ToLowerInvariant();
                if (!string.Equals(expectedNoAsiChain[index], actual, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        $"Synthetic-comment NoASI chain mismatch at {noAsiChainSources[index]}:\n" +
                        $"  C# bytes: {expectedNoAsiChain[index]}\n" +
                        $"  Go bytes: {actual}\n" +
                        $"  C# text:  {EscapeForDisplay(EmitNoAsiChainWithTypeScriptCS(noAsiChainSources[index]))}\n" +
                        $"  Go text:  {EscapeForDisplay(DecodeOracleHex(actual))}");
                }
            }

            reuseIndex += expectedNoAsiChain.Count;
            string actualReuse = oracleHex[reuseIndex].Trim().ToLowerInvariant();
            if (!string.Equals(expectedReuse, actualReuse, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"Printer reuse mismatch:\n  C#: {expectedReuse}\n  Go: {actualReuse}");
            }

            for (int index = 0; index < expectedUnique.Count; index++)
            {
                string actual = oracleHex[reuseIndex + 1 + index].Trim();
                if (!string.Equals(expectedUnique[index], actual, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        $"IsFileLevelUniqueName mismatch for {uniqueNames[index]}: C#={expectedUnique[index]}, Go={actual}");
                }
            }

            int sourceMapIndex = reuseIndex + 1 + expectedUnique.Count;
            for (int index = 0; index < expectedSourceMaps.Count; index++)
            {
                string actual = oracleHex[sourceMapIndex + index].Trim();
                if (!string.Equals(expectedSourceMaps[index], actual, StringComparison.Ordinal))
                {
                    SourceMapCase failedCase = sourceMapCases[index];
                    throw new InvalidOperationException(
                        $"Source-map mismatch at case {index + 1}:\n" +
                        $"  source: {EscapeForDisplay(failedCase.Source)}\n" +
                        $"  C#:     {expectedSourceMaps[index]}\n" +
                        $"  Go:     {actual}\n" +
                        $"  C# text: {EscapeForDisplay(EmitSourceMapOutputWithTypeScriptCS(failedCase))}");
                }
            }

            int sourceMapContextIndex = sourceMapIndex + expectedSourceMaps.Count;
            for (int index = 0; index < expectedSourceMapContexts.Count; index++)
            {
                string actual = oracleHex[sourceMapContextIndex + index].Trim();
                if (!string.Equals(expectedSourceMapContexts[index], actual, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        $"Source-map context mismatch for {sourceMapContextCases[index].Mode}:\n" +
                        $"  C#: {expectedSourceMapContexts[index]}\n" +
                        $"  Go: {actual}");
                }
            }

            Console.WriteLine(
                $"PASS {cases.Count} real Go printer byte differentials " +
                $"({expectedHex.Sum(hex => hex.Length / 2)} emitted bytes) and " +
                $"{handlerSources.Length} PrintHandlers lifecycle differentials and " +
                $"{contextScenarios.Length + uniqueNames.Length} EmitContext differentials, " +
                $"{directScenarios.Length} direct-node differentials, {directJsxScenarios.Length} direct-JSX differentials, " +
                $"{noAsiScenarios.Count} synthetic-comment differentials, " +
                $"{noAsiChainSources.Length} synthetic-comment chain differentials, " +
                $"{tripleSlashCases.Length} triple-slash differentials, 2 comment-range differentials, " +
                $"1 printer-reuse differential, {sourceMapCases.Count} source-map differentials, " +
                $"and {sourceMapContextCases.Length} mapped/transform source-map differentials.");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
        finally
        {
            if (temporaryDirectory is not null)
            {
                try
                {
                    if (Directory.Exists(temporaryDirectory))
                    {
                        Directory.Delete(temporaryDirectory, recursive: true);
                    }
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }
        }
    }

    private static string EmitWithTypeScriptCS(EmitCase emitCase)
    {
        SourceFile sourceFile = ParseSource(emitCase.Source, emitCase.ScriptKind, emitCase.FileName);
        PrinterOptions options = new()
        {
            NewLine = emitCase.NewLine,
            Target = emitCase.Target,
            RemoveComments = emitCase.RemoveComments,
            OmitTrailingSemicolon = emitCase.OmitTrailingSemicolon,
            NeverAsciiEscape = emitCase.NeverAsciiEscape,
            PreserveSourceNewlines = emitCase.PreserveSourceNewlines,
            TerminateUnterminatedLiterals = emitCase.TerminateUnterminatedLiterals,
            OnlyPrintJSDocStyle = emitCase.OnlyPrintJSDocStyle,
        };
        Printer printer = new(options, new PrintHandlers(), emitContext: null);
        return printer.Emit(sourceFile, sourceFile);
    }

    private static string BuildSourceMapCommand(SourceMapCase sourceMapCase)
    {
        return string.Join(
            ' ',
            "sourcemap",
            ((int)sourceMapCase.ScriptKind).ToString(CultureInfo.InvariantCulture),
            ((int)sourceMapCase.NewLine).ToString(CultureInfo.InvariantCulture),
            BoolBit(sourceMapCase.RemoveComments),
            BoolBit(sourceMapCase.InlineSources),
            BoolBit(sourceMapCase.OmitBraceSourceMapPositions),
            WireHex(sourceMapCase.OutFile),
            WireHex(sourceMapCase.SourceRoot),
            WireHex(sourceMapCase.BaseDir),
            WireHex(sourceMapCase.FileName),
            WireHex(sourceMapCase.Source),
            BoolBit(sourceMapCase.PreserveSourceNewlines),
            BoolBit(sourceMapCase.OmitTrailingSemicolon));
    }

    private static string EmitSourceMapOutputWithTypeScriptCS(SourceMapCase sourceMapCase)
    {
        return EmitSourceMapPartsWithTypeScriptCS(sourceMapCase).Text;
    }

    private static string EmitSourceMapWithTypeScriptCS(SourceMapCase sourceMapCase)
    {
        (string text, RawSourceMap map) = EmitSourceMapPartsWithTypeScriptCS(sourceMapCase);
        return CanonicalSourceMapResult(text, map);
    }

    private static (string Text, RawSourceMap Map) EmitSourceMapPartsWithTypeScriptCS(SourceMapCase sourceMapCase)
    {
        SourceFile sourceFile = ParseSource(sourceMapCase.Source, sourceMapCase.ScriptKind, sourceMapCase.FileName);
        Generator generator = Generator.NewGenerator(
            sourceMapCase.OutFile,
            sourceMapCase.SourceRoot,
            new RootedDirectoryPath(sourceMapCase.BaseDir),
            CaseSensitivity.CaseSensitive);
        EmitTextWriter writer = TypeScriptCS.Printer.Writer.TextWriter.NewTextWriter(
            EmitUtilities.GetNewLineCharacter(sourceMapCase.NewLine),
            indentSize: 0);
        Printer printer = new(
            new PrinterOptions
            {
                NewLine = sourceMapCase.NewLine,
                RemoveComments = sourceMapCase.RemoveComments,
                InlineSources = sourceMapCase.InlineSources,
                OmitBraceSourceMapPositions = sourceMapCase.OmitBraceSourceMapPositions,
                PreserveSourceNewlines = sourceMapCase.PreserveSourceNewlines,
                OmitTrailingSemicolon = sourceMapCase.OmitTrailingSemicolon,
            },
            new PrintHandlers(),
            emitContext: null);
        printer.Write(sourceFile, sourceFile, writer, generator);
        string text = writer.ToString() ?? string.Empty;
        return (text, generator.RawSourceMap());
    }

    private static string EmitSourceMapSceneWithTypeScriptCS(string mode, string source)
    {
        string fileName = mode switch
        {
            "mapped" => "/project/src/input.ts",
            "json" => "/project/src/data.json",
            _ => "/project/src/main.ts",
        };
        SourceFile sourceFile = ParseSource(
            source,
            mode == "json" ? ScriptKind.JSON : ScriptKind.TS,
            fileName);
        EmitContext emitContext = new();
        PrintHandlers handlers = new();
        PrinterOptions options = new() { NewLine = NewLineKind.LF };
        Node node = sourceFile;
        switch (mode)
        {
            case "ranges":
            {
                Node variableStatement = FindFirstNode(sourceFile, Kind.VariableStatement);
                Node binary = FindFirstNode(sourceFile, Kind.BinaryExpression);
                Node functionDeclaration = FindFirstNode(sourceFile, Kind.FunctionDeclaration);
                Node returnStatement = FindFirstNode(sourceFile, Kind.ReturnStatement);
                List<Node> blocks = [];
                CollectNodes(sourceFile, Kind.Block, blocks);
                emitContext.AssignSourceMapRange(binary, variableStatement);
                emitContext.SetSourceMapRange(
                    variableStatement,
                    new TextRange(binary.Pos(), variableStatement.End()));
                emitContext.AddEmitFlags(
                    functionDeclaration,
                    EmitFlags.NoLeadingSourceMap | EmitFlags.NoTrailingSourceMap);
                foreach (Node block in blocks)
                {
                    emitContext.SetTokenSourceMapRange(
                        block,
                        Kind.OpenBraceToken,
                        new TextRange(returnStatement.Pos(), returnStatement.Pos()));
                    emitContext.SetTokenSourceMapRange(
                        block,
                        Kind.CloseBraceToken,
                        new TextRange(returnStatement.End(), returnStatement.End()));
                }
                break;
            }
            case "nested":
                emitContext.AddEmitFlags(FindFirstNode(sourceFile, Kind.Block), EmitFlags.NoNestedSourceMaps);
                break;
            case "tokenflags":
            {
                List<Node> blocks = [];
                CollectNodes(sourceFile, Kind.Block, blocks);
                foreach (Node block in blocks)
                {
                    emitContext.AddEmitFlags(
                        block,
                        EmitFlags.NoTokenLeadingSourceMaps | EmitFlags.NoTokenTrailingSourceMaps);
                }
                break;
            }
            case "mapped":
            {
                const string prefix = "// original header é😀\n";
                string mappedText = prefix + source;
                MappedSource mapped = new(
                    new RootedFilePath("/project/orig/original.ts"),
                    mappedText,
                    ECMALineStarts.ComputeECMALineStarts(mappedText));
                Node beta = FindFirstNamedNode(sourceFile, Kind.Identifier, "beta");
                int prefixLength = EncodeJSStringBytes(prefix).Length;
                handlers.MapSourcePosition = (sourceValue, position) =>
                {
                    if (!sourceValue.FileName.Equals(sourceFile.FileName))
                    {
                        return (sourceValue, position, true);
                    }

                    if (position >= beta.Pos() && position < beta.End())
                    {
                        return (null, 0, false);
                    }

                    return (mapped, position + prefixLength, true);
                };
                break;
            }
            case "assigned":
            {
                Node original = FindFirstNode(sourceFile, Kind.Identifier);
                Node cloned = original.Clone(emitContext.Factory)!;
                cloned.Loc = new TextRange(-1, -1);
                emitContext.AssignCommentAndSourceMapRanges(cloned, original);
                node = cloned;
                break;
            }
            case "tokenclone":
            {
                Node block = FindFirstNode(sourceFile, Kind.Block);
                Node returnStatement = FindFirstNode(sourceFile, Kind.ReturnStatement);
                emitContext.SetTokenSourceMapRange(
                    block,
                    Kind.CloseBraceToken,
                    new TextRange(returnStatement.End(), returnStatement.End()));
                Node cloned = block.Clone(emitContext.Factory)!;
                cloned.Loc = new TextRange(-1, -1);
                emitContext.AssignSourceMapRange(cloned, block);
                node = cloned;
                break;
            }
            case "adjustedsame":
                handlers.MapSourcePosition = (sourceValue, position) => (sourceValue, position + 1, true);
                break;
            case "alternating":
            {
                const string prefix = "mapped:";
                string mappedText = prefix + source;
                MappedSource mapped = new(
                    new RootedFilePath("/project/orig/alternate.ts"),
                    mappedText,
                    ECMALineStarts.ComputeECMALineStarts(mappedText));
                int prefixLength = EncodeJSStringBytes(prefix).Length;
                handlers.MapSourcePosition = (sourceValue, position) =>
                {
                    if (!sourceValue.FileName.Equals(sourceFile.FileName))
                    {
                        return (sourceValue, position, true);
                    }

                    return position % 2 == 0
                        ? (mapped, position + prefixLength, true)
                        : (sourceValue, position, true);
                };
                break;
            }
            case "direct":
                node = FindFirstNode(sourceFile, Kind.VariableStatement);
                break;
            case "json":
                break;
            default:
                throw new InvalidOperationException("Unknown source-map scene: " + mode);
        }

        Generator generator = Generator.NewGenerator(
            "/out.js",
            string.Empty,
            new RootedDirectoryPath("/project"),
            CaseSensitivity.CaseSensitive);
        EmitTextWriter writer = TypeScriptCS.Printer.Writer.TextWriter.NewTextWriter(
            EmitUtilities.GetNewLineCharacter(options.NewLine),
            indentSize: 0);
        Printer printer = new(options, handlers, emitContext);
        printer.Write(node, sourceFile, writer, generator);
        return CanonicalSourceMapResult(writer.ToString() ?? string.Empty, generator.RawSourceMap());
    }

    private static string CanonicalSourceMapResult(string text, RawSourceMap map)
    {
        string output = text.Length == 0 ? string.Empty : OutputHex(text);
        string sourceContents = map.SourcesContent is null
            ? "nil"
            : string.Join(
                ',',
                map.SourcesContent.Select(value => value is null ? "null" : HexOrDash(value)));
        string encodedMap = string.Join(
            '|',
            map.Version.ToString(CultureInfo.InvariantCulture),
            HexOrDash(map.File),
            HexOrDash(map.SourceRoot),
            EncodeHexStrings(map.Sources),
            EncodeHexStrings(map.Names),
            HexOrDash(map.Mappings),
            sourceContents);
        return output + "|" + encodedMap;
    }

    private static string HexOrDash(string value)
    {
        return value.Length == 0 ? "-" : OutputHex(value);
    }

    private static string EncodeHexStrings(IReadOnlyList<string> values)
    {
        return values.Count == 0 ? "-" : string.Join(',', values.Select(HexOrDash));
    }

    private static SourceFile ParseSource(string source, ScriptKind scriptKind, string fileName = "/main.ts")
    {
        return ParserClass.ParseSourceFile(
            new SourceFileParseOptions
            {
                FileName = new RootedFilePath(fileName),
                PathKey = new PathKey(fileName),
            },
            source,
            scriptKind);
    }

    private static (string OutputHex, string Events) EmitHandlersWithTypeScriptCS(string source)
    {
        SourceFile sourceFile = ParseSource(source, ScriptKind.TS);
        List<string> events = [];
        PrintHandlers handlers = new()
        {
            OnBeforeEmitNode = node => events.Add("BN:" + (node is null ? "nil" : node.KindString())),
            OnAfterEmitNode = node => events.Add("AN:" + (node is null ? "nil" : node.KindString())),
            OnBeforeEmitNodeList = list => events.Add(list is null
                ? "BL:nil"
                : $"BL:{list.Pos()}:{list.End()}"),
            OnAfterEmitNodeList = list => events.Add(list is null
                ? "AL:nil"
                : $"AL:{list.Pos()}:{list.End()}"),
            OnBeforeEmitToken = node => events.Add("BT:" + (node is null ? "nil" : node.KindString())),
            OnAfterEmitToken = node => events.Add("AT:" + (node is null ? "nil" : node.KindString())),
        };
        Printer printer = new(
            new PrinterOptions { NewLine = NewLineKind.LF, RemoveComments = true },
            handlers,
            emitContext: null);
        string output = printer.Emit(sourceFile, sourceFile);
        return (OutputHex(output), string.Join(',', events));
    }

    private static string EmitContextWithTypeScriptCS(string operation, string source)
    {
        SourceFile sourceFile = ParseSource(source, ScriptKind.TS);
        EmitContext emitContext = new();
        switch (operation)
        {
            case "comments":
            {
                Node node = FindFirstNode(sourceFile, Kind.StringLiteral);
                emitContext.AddSyntheticLeadingComment(node, Kind.MultiLineCommentTrivia, " lead ", false);
                emitContext.AddSyntheticTrailingComment(node, Kind.SingleLineCommentTrivia, " trail", false);
                break;
            }
            case "noascii":
                emitContext.AddEmitFlags(FindFirstNode(sourceFile, Kind.StringLiteral), EmitFlags.NoAsciiEscaping);
                break;
            case "multiline":
                emitContext.AddEmitFlags(FindFirstNode(sourceFile, Kind.ObjectLiteralExpression), EmitFlags.MultiLine);
                break;
            case "indirect":
                emitContext.AddEmitFlags(FindFirstNode(sourceFile, Kind.CallExpression), EmitFlags.IndirectCall);
                break;
            case "singleline":
                emitContext.AddEmitFlags(FindFirstNode(sourceFile, Kind.Block), EmitFlags.SingleLine);
                break;
            case "startnewline":
            {
                List<Node> identifiers = [];
                CollectNodes(sourceFile, Kind.Identifier, identifiers);
                if (identifiers.Count < 2)
                {
                    throw new InvalidOperationException("startnewline requires two identifiers.");
                }

                emitContext.AddEmitFlags(identifiers[1], EmitFlags.StartOnNewLine);
                break;
            }
            case "noindent":
                emitContext.AddEmitFlags(FindFirstNode(sourceFile, Kind.BinaryExpression), EmitFlags.NoIndentation);
                break;
            case "surrogate":
                emitContext.AddSyntheticLeadingComment(
                    FindFirstNode(sourceFile, Kind.StringLiteral),
                    Kind.MultiLineCommentTrivia,
                    new string('\uD800', 1),
                    false);
                break;
            case "partial":
            {
                Node inner = FindFirstNode(sourceFile, Kind.Identifier);
                EmitContext partialContext = new();
                Node partial = partialContext.Factory.NewPartiallyEmittedExpression(inner);
                Printer partialPrinter = new(
                    new PrinterOptions { NewLine = NewLineKind.LF, RemoveComments = true },
                    new PrintHandlers(),
                    partialContext);
                return partialPrinter.Emit(partial, sourceFile);
            }
            default:
                throw new InvalidOperationException("Unknown EmitContext operation: " + operation);
        }

        Printer printer = new(
            new PrinterOptions
            {
                NewLine = NewLineKind.LF,
                RemoveComments = operation != "comments",
            },
            new PrintHandlers(),
            emitContext);
        return printer.Emit(sourceFile, sourceFile);
    }

    private static string EmitDirectNodeWithTypeScriptCS(Kind kind, int ordinal, string source)
    {
        SourceFile sourceFile = ParseSource(source, ScriptKind.TS);
        List<Node> nodes = [];
        CollectNodes(sourceFile, kind, nodes);
        if (ordinal < 0 || ordinal >= nodes.Count)
        {
            throw new InvalidOperationException($"Direct node ordinal {ordinal} is out of range for {kind}.");
        }

        Printer printer = new(
            new PrinterOptions { NewLine = NewLineKind.LF },
            new PrintHandlers(),
            emitContext: null);
        return printer.Emit(nodes[ordinal], sourceFile);
    }

    private static string EmitDirectJsxNodeWithTypeScriptCS(Kind kind, int ordinal, string source)
    {
        SourceFile sourceFile = ParseSource(source, ScriptKind.TSX, "/main.tsx");
        List<Node> nodes = [];
        CollectNodes(sourceFile, kind, nodes);
        if (ordinal < 0 || ordinal >= nodes.Count)
        {
            throw new InvalidOperationException($"Direct JSX node ordinal {ordinal} is out of range for {kind}.");
        }

        Printer printer = new(
            new PrinterOptions { NewLine = NewLineKind.LF },
            new PrintHandlers(),
            emitContext: null);
        return printer.Emit(nodes[ordinal], sourceFile);
    }

    private static string EmitNoAsiWithTypeScriptCS(
        Kind kind,
        bool hasLeadingNewLine,
        bool hasTrailingNewLine,
        string text,
        string keyword)
    {
        EmitContext emitContext = new();
        Node operand = emitContext.Factory.NewIdentifier("x");
        emitContext.SetSyntheticLeadingComments(
            operand,
            [new SynthesizedComment(kind, new TextRange(-1, -1), hasLeadingNewLine, hasTrailingNewLine, text)]);
        Node statement = keyword == "throw"
            ? emitContext.Factory.NewThrowStatement(operand)
            : emitContext.Factory.NewReturnStatement(operand);
        Printer printer = new(
            new PrinterOptions { NewLine = NewLineKind.LF },
            new PrintHandlers(),
            emitContext);
        return printer.Emit(statement, sourceFile: null);
    }

    private static string EmitNoAsiChainWithTypeScriptCS(string source)
    {
        SourceFile sourceFile = ParseSource(source, ScriptKind.TS);
        EmitContext emitContext = new();
        Node node = FindFirstNode(sourceFile, Kind.Identifier);
        emitContext.SetSyntheticLeadingComments(
            node,
            [new SynthesizedComment(Kind.SingleLineCommentTrivia, new TextRange(-1, -1), false, false, " c")]);
        Printer printer = new(
            new PrinterOptions { NewLine = NewLineKind.LF },
            new PrintHandlers(),
            emitContext);
        return printer.Emit(sourceFile, sourceFile);
    }

    private static string EmitMappedCommentNodeWithTypeScriptCS(string source, bool mapRange)
    {
        SourceFile sourceFile = ParseSource(source, ScriptKind.TS);
        Node original = FindFirstNode(sourceFile, Kind.Identifier);
        EmitContext emitContext = new();
        Node cloned = original.Clone(emitContext.Factory)!;
        cloned.Loc = new TextRange(-1, -1);
        if (mapRange)
        {
            emitContext.SetCommentRange(cloned, original.Loc);
        }

        Printer printer = new(
            new PrinterOptions { NewLine = NewLineKind.LF },
            new PrintHandlers(),
            emitContext);
        return printer.Emit(cloned, sourceFile);
    }

    private static (string FirstHex, string SecondHex) EmitReusedPrinterWithTypeScriptCS(
        string firstSource,
        string secondSource)
    {
        SourceFile firstFile = ParseSource(firstSource, ScriptKind.TS);
        SourceFile secondFile = ParseSource(secondSource, ScriptKind.TS);
        Printer printer = new(
            new PrinterOptions { NewLine = NewLineKind.LF },
            new PrintHandlers(),
            emitContext: null);
        string first = printer.Emit(firstFile, firstFile);
        string second = printer.EmitSourceFile(secondFile);
        return (OutputHex(first), OutputHex(second));
    }

    private static Node FindFirstNode(Node root, Kind kind)
    {
        List<Node> nodes = [];
        CollectNodes(root, kind, nodes);
        if (nodes.Count == 0)
        {
            throw new InvalidOperationException($"Node kind {kind} was not found.");
        }

        return nodes[0];
    }

    private static Node FindFirstNamedNode(Node root, Kind kind, string name)
    {
        List<Node> nodes = [];
        CollectNodes(root, kind, nodes);
        foreach (Node node in nodes)
        {
            if (NodeAccessors.Text(node) == name)
            {
                return node;
            }
        }

        throw new InvalidOperationException($"Named node {name} was not found.");
    }

    private static void CollectNodes(Node node, Kind kind, List<Node> result)
    {
        if (node.Kind == kind)
        {
            result.Add(node);
        }

        node.ForEachChild(child =>
        {
            CollectNodes(child, kind, result);
            return false;
        });
    }

    private sealed class MappedSource : ISourceMapSource
    {
        private readonly ECMALineStarts _lineMap;

        internal MappedSource(RootedFilePath fileName, string text, ECMALineStarts lineMap)
        {
            FileName = fileName;
            Text = text;
            _lineMap = lineMap;
        }

        public string Text { get; }

        public RootedFilePath FileName { get; }

        public ECMALineStarts ECMALineMap() => _lineMap;
    }

    private static IReadOnlyList<EmitCase> BuildCases()
    {
        List<EmitCase> cases =
        [];
        AddEmittedCases(cases, "var a = 1; let b = 2, c = a + b; const d = \"x\";");
        AddEmittedCases(cases, "let {a, b: alias = 1, ...rest} = obj; const [first, , ...tail] = items;");
        AddEmittedCases(cases, "a = b = c; a += b * (c + d); a ? b ? c : d : e;");
        AddEmittedCases(cases, "a ?? (b || c); (a && b) ?? c; a || (b ?? c);");
        AddEmittedCases(cases, "a + b * c ** d ** e; a - (b - c); a / (b / c); a << b + c;");
        AddEmittedCases(cases, "a == b < c; (a | b) ^ c & d; ~a; !a;");
        AddEmittedCases(cases, "\"a\" + (\"b\" + \"c\"); a + (b + c); \"a\" + (1 + 2); x * (a * b);");
        AddEmittedCases(cases, "++a; --a; a++; a--; +(+1); -(++a); typeof a; void 0; delete obj.x; await f();");
        AddEmittedCases(cases, "foo(1, ...args); new Foo(); new Foo(1); (new Foo)(); new (foo())(1); new foo().bar();");
        AddEmittedCases(cases, "a.b.c; a?.b?.[c]?.(d); (1).x; 1..toString(); 1e3.toString();");
        AddEmittedCases(cases, "0; 0x1f; 0b101; 0o77; 1.25e+3; 10n; \"a\\n\\u00e9\"; 'b'; /a[b\\/]c/gi; true; false; null; this;");
        AddEmittedCases(cases, "`plain`; `a${b}c${d}e`; tag`x${y}`;");
        AddEmittedCases(cases, "[]; [1, 2, 3]; [, 1, , 2, ]; [...a, b];");
        AddEmittedCases(cases, "({}); ({ a: 1, b, ...rest }); ({ \"x\": 1, [k]: 2, 3: four, });");
        AddEmittedCases(cases, "const f = function named(a, b = 1, ...rest) { return a + b; }; function* gen() { yield 1; yield* other(); }");
        AddEmittedCases(cases, "const g = x => x * 2; const h = (a, b) => ({ a, b }); const i = async (x) => await x;");
        AddEmittedCases(cases, "(function() { return 1; })(); (() => 1)(); (function named() {})();");
        AddEmittedCases(cases, "({a: 1, b: 2}); ({a: 1});");
        AddEmittedCases(cases, "{ var x = 1; x; }");
        AddEmittedCases(cases, "if (a) b(); else if (c) d(); else { e(); }");
        AddEmittedCases(cases, "while (a) { break; } do x++; while (a);");
        AddEmittedCases(cases, "for (let i = 0; i < 3; i++) { continue; } for (const k in obj) f(k); for (const v of list) f(v);");
        AddEmittedCases(cases, "outer: for (;;) { break outer; }");
        AddEmittedCases(cases, "switch (x) { case 1: a(); break; case 2: case 3: { b(); } break; default: c(); }");
        AddEmittedCases(cases, "try { throw new Error(\"x\"); } catch (e) { log(e); } finally { done(); }");
        AddEmittedCases(cases, "try { f(); } catch { recover(); }");
        AddEmittedCases(cases, "function f(a) { if (a) return; return a + 1; }");
        AddEmittedCases(cases, "with (scope) { value = 1; } debugger; ;");
        AddEmittedCases(cases, "var x =\n  a +\n  b;\nvar y = obj\n  .prop\n  [key];\n");
        AddEmittedCases(cases, "var x = (a, b), y = (a ? b : c); f((a, b), c ? d : e);");
        AddEmittedCases(cases, "#!/usr/bin/env node\nvar x = 1;\n");
        AddEmittedCases(cases, "var café = \"é😀\"; café.属性 = \"值\";");
        AddEmittedCases(cases, "var \\u0061 = 1; \\u{62}cd = a;");
        AddEmittedCases(cases, "new Foo(...args, 1,); f(1, 2,); [1, 2,]; ({a: 1,});");
        AddEmittedCases(cases, "a = b ? c ? d : e : f ? g : h; a && (b || c); (a || b) && c;");
        AddEmittedCases(cases, "class A {} class B extends A { x = 1; y; constructor(a) { this.a = a; } method(b = 2) { return this.a + b; } static s() {} get value() { return this.x; } set value(v) { this.x = v; } static { init(); } ; }");
        AddEmittedCases(cases, "const C = class Named extends Base { #x = 1; get value() { return this.#x; } }; (class {});");
        AddEmittedCases(cases, "({ m(a) { return a; }, *g() { yield 1; }, async f() {}, get x() { return 1; }, set x(v) { this._x = v; }, [key]() {} });");
        AddEmittedCases(cases, "({ async *gen(a) { yield await a; }, 'quoted'(x) { return x; }, 1() {} });");
        AddEmittedCases(cases, "10_000; 0x1_F; 0b1010_0101; 1.2_3e+4_5; 10_000n;");
        AddEmittedCases(cases, """var π = 3.14; let \u{1D49C} = π;""");
        AddEmittedCases(cases, "using resource = acquire(); async function f() { await using later = open(); }");
        cases.Add(new EmitCase("var a = \"unterminated\nvar b = 1;", RemoveComments: true));
        cases.Add(new EmitCase("var a = \"unterminated\nvar b = 1;", RemoveComments: true, TerminateUnterminatedLiterals: true));
        AddCommentCases(cases);
        AddModuleCases(cases);
        AddTypeCases(cases);
        AddDeclarationCases(cases);
        AddJsxCases(cases);
        return cases;
    }

    private static void AddJsxCases(List<EmitCase> cases)
    {
        string[] sources =
        [
            "<a></a>",
            "<this></this>",
            "<a:b></a:b>",
            "<a.b></a.b>",
            "<a<b>></a>",
            "<a b></a>",
            "<a>b</a>",
            "<a>{b}</a>",
            "<a><b></b></a>",
            "<a><b /></a>",
            "<a><></></a>",
            "<a>\n    {/* missing */}\n    {\n        // foo\n    }\n</a>",
            "<a />",
            "<this />",
            "<a:b />",
            "<a.b />",
            "<a<b> />",
            "<a b/>",
            "<></>",
            "<>b</>",
            "<>{b}</>",
            "<><b></b></>",
            "<><b /></>",
            "<><></></>",
            "<a b/>",
            "<a b:c/>",
            "<a b=\"c\"/>",
            "<a b='c'/>",
            "<a b={c}/>",
            "<a b=<c></c>/>",
            "<a b=<c />/>",
            "<a b=<></>/>",
            "<a {...b}/>",
            "const view = (\n    <div\n        id=\"root\"\n        className={'box'}\n        data-x={`value-${name}`}\n        {...props}\n    >\n        text &amp; more\n        {/* comment */}\n        {items.map(item => <Item key={item.id} {...item} />)}\n    </div>\n);\n",
            "<div>\n  line one\n\n  line two\n</div>",
            "<a title=\"a &amp; &quot; b\" single='c' unicode=\"café 😀\" />",
            "<a>{/* comment */}</a>",
            "<a>{ // line comment\n}</a>",
            "<a>{/* multi\nline */}</a>",
            "<a>{}</a>",
            "<a>{...children}</a>",
            "<svg:path xml:lang=\"en\" />",
            "<Component<string> value={x} />",
            "<a.b.c<T> />",
            "<a>   </a>",
            "<a>\n</a>",
            "<>hello {name}!</>",
            "<Comp value={x as string satisfies Foo} />",
            "<div>\n    {/* one */}\n\n    {/* two */}\n    text\n</div>",
            "<a title=\"line1\nline2\" data=\"a { b } c\" slash=\"\\n\\t\" />",
            "<a title=\"&lt;&gt;&amp;&quot;&apos;\" />",
            "<Component prop={/* lead */ value /* trail */} other={`x${y}`} />",
            "<Component {...before} a={1} {...after} />",
            "<a>\r\n  café 😀 &nbsp;\r\n</a>",
            "<a b={<Comp {...props}>text</Comp>} />",
            "<a>{/*! pinned */}</a>",
        ];
        foreach (string source in sources)
        {
            cases.Add(new EmitCase(source, ScriptKind: ScriptKind.TSX));
            cases.Add(new EmitCase(source, ScriptKind: ScriptKind.TSX, NewLine: NewLineKind.CRLF));
            cases.Add(new EmitCase(source, ScriptKind: ScriptKind.TSX, RemoveComments: false));
            cases.Add(new EmitCase(source, ScriptKind: ScriptKind.TSX, RemoveComments: false, NewLine: NewLineKind.CRLF));
            cases.Add(new EmitCase(source, ScriptKind: ScriptKind.TSX, RemoveComments: false, PreserveSourceNewlines: true));
            cases.Add(new EmitCase(source, ScriptKind: ScriptKind.TSX, RemoveComments: false, OnlyPrintJSDocStyle: true));
            cases.Add(new EmitCase(source, ScriptKind: ScriptKind.TSX, OmitTrailingSemicolon: true));
            cases.Add(new EmitCase(source, ScriptKind: ScriptKind.TSX, Target: ScriptTarget.ES2021));
            cases.Add(new EmitCase(source, ScriptKind: ScriptKind.TSX, NeverAsciiEscape: true));
            cases.Add(new EmitCase(source, ScriptKind: ScriptKind.TSX, PreserveSourceNewlines: true));
        }
    }

    private static void AddModuleCases(List<EmitCase> cases)
    {
        string[] sources =
        [
            "import \"side-effect\";",
            "import x from \"mod\"; import * as ns from \"mod\";",
            "import x, { a, b as c, \"str\" as d, type T, type U as V } from \"mod\";",
            "import type { A, B as C } from \"types\"; import type * as NS from \"types\"; import type D from \"types\";",
            "import type X = require(\"mod\"); import Y = NS.Sub;",
            "export { a, b as c, \"str\" as d, type T };",
            "export type { A, B as C } from \"types\"; export * from \"mod\"; export * as ns from \"mod\";",
            "export type * from \"types\";",
            "const x = 1; export default x; export = foo; export as namespace MyLib;",
            "export default class {}; import data from \"data.json\" with { type: \"json\" };",
            "export { x } from \"mod\" with { type: \"json\" }; import data from \"x\" assert { type: \"json\" };",
            "module Foo { export var x = 1; } namespace A.B.C { export type X = number; }",
            "declare module \"pkg\" { export interface X { a: string; } }",
            "declare global { interface Window { x: number; } }",
        ];
        foreach (string source in sources)
        {
            AddEmittedCases(cases, source);
        }
    }

    private static void AddTypeCases(List<EmitCase> cases)
    {
        string[] sources =
        [
            "type A = any | unknown | number | bigint | object | boolean | string | symbol | void | undefined | never;",
            "type B = string | number & boolean;",
            "type C = (a: string, b?: number, ...rest: any[]) => Promise<void>;",
            "type D = new (a: string) => Foo;",
            "type E = readonly string[]; type F = keyof Foo; type G = unique symbol;",
            "type H = Foo.Bar<A, B>; type I = typeof foo.bar; type J = this;",
            "type K = A extends B ? C : D;",
            "type L<T extends U = V> = T; type M<const T, in U, out V> = T;",
            "type N<T> = T extends Array<infer U extends string> ? U : never;",
            "type O = [a: string, b?: number, ...rest: boolean[]];",
            "type P = [string, number?, ...boolean[]];",
            "type Q = { a: string; b?: number; readonly c: boolean; method(x: number): void; (x: string): number; new (x: number): Foo; get x(): string; set x(v: string); [key: string]: any; };",
            "type R = { [K in keyof T as `get${Capitalize<K & string>}`]-?: () => T[K] };",
            "type S = { readonly [K in keyof T]+?: T[K] };",
            "type TPL = `prefix-${string}-${number}`;",
            "type LIT = \"a\" | 1 | true | null | -1;",
            "type PRED = (x: unknown) => x is string; type ASSERTS = (x: unknown) => asserts x is string; type ASSERTS2 = (x: unknown) => asserts x;",
            "type IMPORT = import(\"mod\").Foo<string>; type IMPORTA = import(\"data\", { with: { type: \"json\" } }).Foo;",
            "type COND = T extends (infer U extends V) ? U : never;",
            "type IDX = Foo[\"bar\"]; type QRY = typeof C[K];",
            "type OPT = (A | B)[]; type FN = ((x: number) => string)[];",
            "type TEMPLATE = `a${T}b${U}c`;",
        ];
        foreach (string source in sources)
        {
            AddEmittedCases(cases, source);
        }
    }

    private static void AddDeclarationCases(List<EmitCase> cases)
    {
        string[] sources =
        [
            "interface A<T extends object = {}> extends Base<T>, Other { x: T; readonly y?: string; f(a: T): void; new (x: T): A<T>; [k: string]: unknown; }",
            "type Alias<T> = T | null;",
            "enum E { A, B = 2, C = \"x\", \"str\" = 4 }",
            "const enum CE { X = 1 }",
            "abstract class A { abstract f(): void; private x: number; public constructor(a: number); method<U>(u: U): U; }",
            "declare function f<T>(x: T): T;",
            "declare var v: string; let x: number = 1; let y!: number;",
            "const y = z as string; const w = z satisfies Foo; const q = z!; const t = <number>z;",
            "function f<T extends U>(x: T): T { return x; }",
            "const g = <T,>(x: T): T => x;",
            "type Parameters<T extends (...args: any) => any> = T extends (...args: infer P) => any ? P : never;",
            "export class Impl<T> extends Base<T> implements Service<T>, Other { value: T; method(): T { return this.value; } }",
            "@sealed export class C<T> extends Base<T> implements I<T> { @dec x: number = 1; @dec method(@param a: string): void {} }",
            "export default function named(a: number): number { return a; } export default async function* gen() { yield 1; }",
            "export type * as ns from \"types\";",
            "/* license */\nimport type { Foo as BaseFoo } from \"./foo\";\nimport Default, * as ns from \"./ns\";\nexport type { Foo } from \"./foo\";\nexport interface Service<T extends object = {}> extends BaseFoo {\n  readonly id: string;\n  run(input: T): Promise<T[]>;\n  (x: number): string;\n}\ntype Mapped<T> = { readonly [K in keyof T]-?: T[K] };\nenum Mode { A, B = \"b\" }\n@sealed\nexport class Impl<T> extends Base<T> implements Service<T> {\n  @log id = \"x\";\n  constructor(private value: T) { super(); }\n  run(input: T): Promise<T[]> { return Promise.resolve([input]); }\n}\nexport function make<T>(x: T): T { return x; }\nnamespace Internal { export const version: number = 1; }\nexport default make;\n",
        ];
        foreach (string source in sources)
        {
            AddEmittedCases(cases, source);
        }

        const string declarationFile =
            "/// <reference path=\"other.d.ts\" />\n" +
            "/// <reference types=\"node\" resolution-mode=\"import\" />\n" +
            "/// <reference lib=\"es2022\" preserve=\"true\" />\n" +
            "import type { Foo } from \"./foo\";\n" +
            "export interface Bar<T> extends Foo { x: T; }\n" +
            "export declare function f(x: number): string;\n" +
            "declare namespace N { interface I {} }\n";
        cases.Add(new EmitCase(declarationFile, RemoveComments: false, FileName: "/main.d.ts"));
        cases.Add(new EmitCase(declarationFile, RemoveComments: true, FileName: "/main.d.ts"));
        cases.Add(new EmitCase(declarationFile, RemoveComments: false, NewLine: NewLineKind.CRLF, FileName: "/main.d.ts"));
        cases.Add(new EmitCase(declarationFile, RemoveComments: false, OmitTrailingSemicolon: true, FileName: "/main.d.ts"));

        const string referenceVariants =
            "/// <reference path=\"a.d.ts\" />\n" +
            "/// <reference types=\"node\" resolution-mode=\"require\" />\n" +
            "/// <reference lib=\"dom\" preserve=\"true\" />\n" +
            "/// <amd-module name=\"m\" />\n" +
            "/// <foo />\n" +
            "/*! license */\n" +
            "/** doc */\n" +
            "export declare const value: number;\n";
        cases.Add(new EmitCase(referenceVariants, RemoveComments: false, FileName: "/main.d.ts"));
        cases.Add(new EmitCase(referenceVariants, RemoveComments: true, FileName: "/main.d.ts"));
        cases.Add(new EmitCase(referenceVariants, RemoveComments: false, OnlyPrintJSDocStyle: true, FileName: "/main.d.ts"));

        const string commentOnlyDeclaration =
            "/// <reference path=\"a.d.ts\" />\n" +
            "/*! pinned */\n" +
            "// normal\n";
        cases.Add(new EmitCase(commentOnlyDeclaration, RemoveComments: false, FileName: "/main.d.ts"));
        cases.Add(new EmitCase(commentOnlyDeclaration, RemoveComments: true, FileName: "/main.d.ts"));
    }

    private static void AddEmittedCases(List<EmitCase> cases, string source)
    {
        cases.Add(new EmitCase(source));
        cases.Add(new EmitCase(source, NewLine: NewLineKind.CRLF));
        cases.Add(new EmitCase(source, RemoveComments: false));
        cases.Add(new EmitCase(source, OmitTrailingSemicolon: true));
        cases.Add(new EmitCase(source, Target: ScriptTarget.ES2021));
        cases.Add(new EmitCase(source, NeverAsciiEscape: true));
        cases.Add(new EmitCase(source, PreserveSourceNewlines: true));
    }

    private static void AddCommentCases(List<EmitCase> cases)
    {
        string[] sources =
        [
            "// leading\nvar x = 1; // trailing\n/* block */ var y = 2;\n",
            "/*! pinned */\n\nvar x = 1;\n",
            "// one\n// two\n/* three */\nvar x = /* value */ 1 + /* rhs */ 2; // end\n",
            "function f() {\n    /* first\n     * second\n       third */\n    return 1;\n}\n",
            "/* café 😀 */\nvar é = \"é😀\"; // 尾注释\n",
            "var a = 1, /* B */ b = 2; f(/* A */ a, /* B */ b); [1, /* hole */, 2]; ({ a: /* v */ 1, /* next */ b });",
            "var a = [\n  1, // one\n  2 // two\n];\n",
            "/** doc\n * @param x value\n */\nfunction f(x) { return x; }\n/** @type {number} */ var y = 1;\n",
            "/// <reference path=\"x.ts\" />\n/*! license */\nvar z = 1;\n",
            "var x = a /* left */ + /* right */ b; a\n // dot\n .b;\n",
            "f(/* empty */); [/* empty */]; ({ /* empty */ });\n",
            "function f() { // start\n return 1; // ret\n} // after\n",
            "#!/usr/bin/env node\n// after shebang\nvar x = 1;\n",
            "/* first line\n\n   third line */\n\n/* detached two */\n\nvar value = 1; /*! keep */\n",
            "/*! Copyright (c) Example. All rights reserved. */\n\nvar x = 1;\n",
            "/* Copyright (c) Example.\n * Licensed under Apache-2.0.\n */\n\nvar x = 1;\n",
            "// Copyright (c) Example.\n// All rights reserved.\n\nvar x = 1;\n",
            "// Copyright one\n\n// Not detached\nvar x = 1;\n",
            "/* first */\n/* second */\n\nvar x = 1;\n",
            "/* first */\n\n/* second */\n\nvar x = 1;\n",
            "/*! pinned */\nvar x = 1;\n",
            "\"use strict\";\n\n/*! after prologue */\n\nvar x = 1;\n",
            "/*! top */\n\n/*! second */\n\nvar x = 1;\n",
            "/* leading */\n\nvar x = 1;\n/* footer */\n",
            "var x = 1;\n\n// final detached?\n",
            "#!/usr/bin/env node\r\n// after\r\nvar x = 1;\r\n",
            "#!/usr/bin/env node\n\n/*! license */\n\nvar x = 1;\n",
            "#! /usr/bin/env -S node --enable-source-maps\nvar x = 1;\n",
            "#!only",
            "/**\n * Adds values.\n * @param a first\n * @returns sum\n */\nexport function add(a: number, b: number): number { return a + b; }\n",
            "// normal\n/* block */\n/** doc */\n/*! pinned */\nvar x = 1;\n",
            "/**/ var a = 1;\n/***/ var b = 2;\n/*! */ var c = 3;\n/* ! */ var d = 4;\n/*** doc */ var e = 5;\n",
            "class C {\n  /** field doc */\n  field = 1;\n  /** method doc\n   * @param x value\n   */\n  method(x: number) { return x; }\n}\n",
            "function f(\n  /** parameter */ a: string,\n  // normal param\n  b: number\n): void {}\n",
            "/**\n * first\n *\n *   indented\n */\nvar x = 1; // trailing normal\n",
            "/**\n * \u200Bkept\u200B\n */\nvar x = 1;\n",
            "/*\tfirst\n\u00A0\u00A0* second\n    * third */\nvar x = 1;\n",
            "function f() {\n    // before first\n\n    var x = 1;\n\n    // before second\n    var y = 2; // after second\n\n    // before close\n}\n",
            "var x = {\n    // before a\n    a: 1, // after a\n\n    /* before b */ b: 2 /* after b */\n};\n",
            "var a = [\n    /* one */ 1, // one tail\n\n    // two lead\n    2,\n];\n",
            "foo(\n    // arg lead\n    a, /* arg a */\n\n    b // arg b\n);\n",
            "if (a) {\n    // then\n} else {\n    // else\n}\n",
            "try {\n    // try\n} catch (e) {\n    // catch\n} finally {\n    // finally\n}\n",
            "class C {\n    // member lead\n    x = 1; // member trail\n\n    /* detached? */\n\n    m() {} // m trail\n}\n",
            "const x = a + // op trail\n    b; // end\n",
            "function f() {\n    return (/* before x */ x /* after x */);\n}\n",
            "const t = `a${/* before */ b /* after */}c`;\n",
            "var x = 1; /* trailing block */\n/* leading next */ var y = 2;\n",
            "/* lead */ export /* mid */ default /* mid2 */ function /* mid3 */ f(/* p */ a: number /* pt */): /* rt */ number { /* body */ return a; /* ret */ }\n",
            "enum E { /* a */ A = /* val */ 1, // b\n B /* b */ = 2 }\n",
            "interface I {\n  /* prop */ x: /* type */ string; // end prop\n  /** method */ m(/* p */ a: number): void;\n}\n",
            "import /* clause */ { /* a */ x as /* alias */ y } /* from */ from /* spec */ \"mod\";\n",
            "type T = /* a */ A | /* b */ B & /* c */ C; // end\n",
            "namespace N {\n  // before\n  export const x = 1;\n  // after\n}\n// file end\n",
            "var x = /a\\/\\/b/; // not comment in regex\nconst y = \"// not comment\"; /* trailing */\n",
            "/* first line\r\n second line\r\n third line */\r\n\r\nvar x = 1;\r\n",
            "/* first\u2028second\u2029third */\nvar x = 1;\n",
            "// one\r// two\rvar x = 1;\r",
            "var x = 1; // tail without newline",
            "/* unclosed comment",
            "var a = 1;\n\n\nvar b = 2;\n\nvar c = 3;\n",
            "var o = {\n  a: 1,\n\n\n  b: 2,\n  c: 3\n};\n",
            "var a = [\n  1,\n\n  2,\n\n\n  3\n];\n",
            "foo(\n  1,\n\n  2,\n  3\n);\n",
            "var x =\n    a\n    +\n    b\n    ?\n    c\n    :\n    d;\n",
            "var x = obj\n    .a\n\n    .b[0];\n",
            "if (a)\n\n    b();\nelse\n\n    c();\n",
            "function f() {\n\n    var x = 1;\n\n\n    return x;\n\n}\n",
            "export interface I {\n\n    /** doc */\n    a: string;\n\n\n    b: number;\n\n}\n",
        ];

        foreach (string source in sources)
        {
            cases.Add(new EmitCase(source, RemoveComments: false));
            cases.Add(new EmitCase(source, RemoveComments: true));
            cases.Add(new EmitCase(source, RemoveComments: false, NewLine: NewLineKind.CRLF));
            cases.Add(new EmitCase(source, RemoveComments: false, OnlyPrintJSDocStyle: true));
            cases.Add(new EmitCase(source, RemoveComments: false, PreserveSourceNewlines: true));
            cases.Add(new EmitCase(source, RemoveComments: false, OmitTrailingSemicolon: true));
        }

        string surrogateSource = "var s = \"" + new string('\uD800', 1) + "\"; /* " + new string('\uDC00', 1) + " */\n";
        cases.Add(new EmitCase(surrogateSource, RemoveComments: false));
        cases.Add(new EmitCase(surrogateSource, RemoveComments: true));
    }

    private static string BuildCommand(EmitCase emitCase)
    {
        return string.Join(
            ' ',
            "emit",
            ((int)emitCase.ScriptKind).ToString(CultureInfo.InvariantCulture),
            ((int)emitCase.NewLine).ToString(CultureInfo.InvariantCulture),
            ((int)emitCase.Target).ToString(CultureInfo.InvariantCulture),
            BoolBit(emitCase.RemoveComments),
            BoolBit(emitCase.OmitTrailingSemicolon),
            BoolBit(emitCase.NeverAsciiEscape),
            BoolBit(emitCase.PreserveSourceNewlines),
            BoolBit(emitCase.TerminateUnterminatedLiterals),
            BoolBit(emitCase.OnlyPrintJSDocStyle),
            WireHex(emitCase.Source),
            WireHex(emitCase.FileName));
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

        throw new ArgumentException("Usage: PrinterEmitVerifier [--upstream <tsc-root-or-internal>]");
    }

    private static string FindRepositoryRoot()
    {
        string[] starts = [Directory.GetCurrentDirectory(), AppContext.BaseDirectory];
        foreach (string start in starts)
        {
            for (DirectoryInfo? directory = new(start); directory is not null; directory = directory.Parent)
            {
                if (File.Exists(Path.Combine(directory.FullName, "TypeScriptCS.slnx")) &&
                    Directory.Exists(Path.Combine(directory.FullName, "eng", "verify", "printeremit")))
                {
                    return directory.FullName;
                }
            }
        }

        throw new DirectoryNotFoundException("Could not locate the TypeScriptCS repository root.");
    }

    private static string ResolveUpstreamDirectory(string repositoryRoot, string? requestedUpstream)
    {
        string[] candidates = requestedUpstream is null
            ? [Path.Combine(repositoryRoot, ".reference", "TypeScript", "tsc", "internal")]
            : [requestedUpstream];
        foreach (string candidate in candidates)
        {
            foreach (string internalDirectory in CandidateInternalDirectories(candidate))
            {
                if (HasRequiredUpstreamFiles(internalDirectory))
                {
                    return Path.GetFullPath(internalDirectory);
                }
            }
        }

        throw new DirectoryNotFoundException("Could not locate the read-only upstream tsc/internal directory.");
    }

    private static IEnumerable<string> CandidateInternalDirectories(string candidate)
    {
        string fullPath = Path.GetFullPath(candidate);
        yield return fullPath;
        yield return Path.Combine(fullPath, "internal");
        yield return Path.Combine(fullPath, "tsc", "internal");
    }

    private static bool HasRequiredUpstreamFiles(string internalDirectory)
    {
        string tscRoot = Path.GetFullPath(Path.Combine(internalDirectory, ".."));
        return File.Exists(Path.Combine(tscRoot, "go.mod")) &&
               File.Exists(Path.Combine(tscRoot, "go.sum")) &&
               File.Exists(Path.Combine(internalDirectory, "printer", "printer.go")) &&
               File.Exists(Path.Combine(internalDirectory, "printer", "emitcontext.go")) &&
               File.Exists(Path.Combine(internalDirectory, "parser", "parser.go"));
    }

    private static string PrepareOracleModule(string repositoryRoot, string internalRoot)
    {
        string temporaryDirectory = Path.Combine(
            repositoryRoot,
            ".scratch",
            "verify",
            "printeremit-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(temporaryDirectory);
        try
        {
            string tscRoot = Path.GetFullPath(Path.Combine(internalRoot, ".."));
            string normalizedRoot = tscRoot.Replace('\\', '/');
            string goMod =
                "module github.com/microsoft/TypeScript/tsc/printeremitoracle\n\n" +
                "go 1.27\n\n" +
                "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
                "replace github.com/microsoft/TypeScript/tsc => " + JsonSerializer.Serialize(normalizedRoot) + "\n";
            File.WriteAllText(Path.Combine(temporaryDirectory, "go.mod"), goMod, new UTF8Encoding(false));
            File.Copy(Path.Combine(tscRoot, "go.sum"), Path.Combine(temporaryDirectory, "go.sum"));
            File.Copy(
                Path.Combine(AppContext.BaseDirectory, "oracle", "main.go"),
                Path.Combine(temporaryDirectory, "main.go"));
            return temporaryDirectory;
        }
        catch
        {
            Directory.Delete(temporaryDirectory, recursive: true);
            throw;
        }
    }

    private static string ResolveGoExecutable()
    {
        string? configured = Environment.GetEnvironmentVariable("TSCS_GO1274");
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured))
        {
            return configured;
        }

        string? moduleCache = Environment.GetEnvironmentVariable("GOMODCACHE");
        if (string.IsNullOrWhiteSpace(moduleCache))
        {
            moduleCache = QueryGoModuleCache();
        }

        if (!string.IsNullOrWhiteSpace(moduleCache))
        {
            string cachedToolchain = Path.Combine(
                moduleCache,
                "golang.org",
                $"toolchain@v0.0.1-{RequiredGoVersion}.{GetGoPlatform()}",
                "bin",
                OperatingSystem.IsWindows() ? "go.exe" : "go");
            if (File.Exists(cachedToolchain))
            {
                return cachedToolchain;
            }
        }

        return "go";
    }

    private static string? QueryGoModuleCache()
    {
        try
        {
            ProcessStartInfo startInfo = new()
            {
                FileName = "go",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            startInfo.ArgumentList.Add("env");
            startInfo.ArgumentList.Add("GOMODCACHE");
            startInfo.Environment["GOTOOLCHAIN"] = "local";
            startInfo.Environment["GOWORK"] = "off";
            startInfo.Environment["GOPROXY"] = "off";
            using Process process = Process.Start(startInfo) ?? throw new InvalidOperationException();
            string output = process.StandardOutput.ReadToEnd().Trim();
            _ = process.StandardError.ReadToEnd();
            process.WaitForExit(10_000);
            return process.ExitCode == 0 && output.Length != 0 ? output : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static string GetGoPlatform()
    {
        string os = OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "darwin" : "linux";
        string architecture = RuntimeInformation.OSArchitecture switch
        {
            Architecture.X64 => "amd64",
            Architecture.Arm64 => "arm64",
            Architecture.X86 => "386",
            _ => RuntimeInformation.OSArchitecture.ToString().ToLowerInvariant(),
        };
        return $"{os}-{architecture}";
    }

    private static string[] RunOracle(
        string repositoryRoot,
        string temporaryDirectory,
        IReadOnlyList<string> commands)
    {
        _ = repositoryRoot;
        string goExecutable = ResolveGoExecutable();
        ProcessStartInfo startInfo = new()
        {
            FileName = goExecutable,
            WorkingDirectory = temporaryDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        startInfo.ArgumentList.Add("run");
        startInfo.ArgumentList.Add("-mod=mod");
        startInfo.ArgumentList.Add(".");
        startInfo.Environment["GOTOOLCHAIN"] = Path.IsPathRooted(goExecutable) ? "local" : RequiredGoVersion;
        startInfo.Environment["GOWORK"] = "off";
        startInfo.Environment["GOPROXY"] = "off";
        startInfo.Environment.Remove("GOSUMDB");

        using Process process = new() { StartInfo = startInfo };
        if (!process.Start())
        {
            throw new InvalidOperationException("Unable to start the Go oracle process.");
        }

        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = process.StandardError.ReadToEndAsync();
        try
        {
            foreach (string command in commands)
            {
                process.StandardInput.WriteLine(command);
            }
        }
        catch (IOException)
        {
        }
        finally
        {
            try
            {
                process.StandardInput.Close();
            }
            catch (IOException)
            {
            }
        }

        if (!process.WaitForExit(180_000))
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("The Go printer oracle exceeded 180 seconds.");
        }

        string standardOutput = stdoutTask.GetAwaiter().GetResult();
        string standardError = stderrTask.GetAwaiter().GetResult();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"Go oracle exited with code {process.ExitCode}: {standardError.Trim()}");
        }

        string normalized = standardOutput.Replace("\r\n", "\n", StringComparison.Ordinal);
        if (normalized.EndsWith('\n'))
        {
            normalized = normalized[..^1];
        }

        return normalized.Length == 0 ? [] : normalized.Split('\n');
    }

    private static string DecodeOracleHex(string hex)
    {
        try
        {
            byte[] bytes = Convert.FromHexString(hex);
            return Encoding.UTF8.GetString(bytes);
        }
        catch (Exception)
        {
            return "<invalid>";
        }
    }

    private static string EscapeForDisplay(string value)
    {
        return JsonSerializer.Serialize(value);
    }

    private static string BoolBit(bool value) => value ? "1" : "0";

    private static string WireHex(string value)
    {
        return value.Length == 0 ? "-" : OutputHex(value);
    }

    private static string OutputHex(string value)
    {
        return Convert.ToHexString(EncodeJSStringBytes(value)).ToLowerInvariant();
    }

    private static byte[] EncodeJSStringBytes(string value)
    {
        List<byte> bytes = new(value.Length + 4);
        for (int index = 0; index < value.Length;)
        {
            int ch = JsStringEncoding.DecodeRune(value, index, out int charCount, out _);
            if (ch <= 0x7F)
            {
                bytes.Add((byte)ch);
            }
            else if (ch <= 0x7FF)
            {
                bytes.Add((byte)(0xC0 | (ch >> 6)));
                bytes.Add((byte)(0x80 | (ch & 0x3F)));
            }
            else if (ch <= 0xFFFF)
            {
                bytes.Add((byte)(0xE0 | (ch >> 12)));
                bytes.Add((byte)(0x80 | ((ch >> 6) & 0x3F)));
                bytes.Add((byte)(0x80 | (ch & 0x3F)));
            }
            else
            {
                bytes.Add((byte)(0xF0 | (ch >> 18)));
                bytes.Add((byte)(0x80 | ((ch >> 12) & 0x3F)));
                bytes.Add((byte)(0x80 | ((ch >> 6) & 0x3F)));
                bytes.Add((byte)(0x80 | (ch & 0x3F)));
            }

            index += charCount;
        }

        return bytes.ToArray();
    }
}

internal sealed record EmitCase(
    string Source,
    ScriptKind ScriptKind = ScriptKind.TS,
    NewLineKind NewLine = NewLineKind.LF,
    ScriptTarget Target = ScriptTarget.ES5,
    bool RemoveComments = true,
    bool OmitTrailingSemicolon = false,
    bool NeverAsciiEscape = false,
    bool PreserveSourceNewlines = false,
    bool TerminateUnterminatedLiterals = false,
    bool OnlyPrintJSDocStyle = false,
    string FileName = "/main.ts");

internal sealed record SourceMapCase(
    string Source,
    ScriptKind ScriptKind = ScriptKind.TS,
    NewLineKind NewLine = NewLineKind.LF,
    bool RemoveComments = false,
    bool InlineSources = false,
    bool OmitBraceSourceMapPositions = false,
    bool PreserveSourceNewlines = false,
    bool OmitTrailingSemicolon = false,
    string OutFile = "/out.js",
    string SourceRoot = "",
    string BaseDir = "/project",
    string FileName = "/project/src/main.ts");
