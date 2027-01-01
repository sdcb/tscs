// Apache-2.0 modifications: standalone verifier for the migrated Parser.Source slice.
// The verifier exercises the real mainline Parser, Ast.SourceFile, NodeFactory, Scanner, and pragma code.

using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Parser;
using TypeScriptCS.TsPath;
using CoreScriptKind = TypeScriptCS.Core.ScriptKind;

namespace ParseSourceVerifier;

internal static class Program
{
    private static readonly string[] WholeUpstreamFiles =
    [
        "lib.d.ts",
        "lib.es6.d.ts",
        "lib.es2016.d.ts",
        "lib.es2017.full.d.ts",
        "lib.es2019.d.ts",
        "lib.es2020.full.d.ts",
        "lib.es2021.full.d.ts",
        "lib.es2023.d.ts",
        "lib.webworker.iterable.d.ts",
        "lib.esnext.full.d.ts",
        "lib.es2023.collection.d.ts",
        "lib.es2017.arraybuffer.d.ts",
        "lib.es2019.symbol.d.ts",
        "lib.es2024.regexp.d.ts",
        "lib.es2026.error.d.ts",
        "lib.es2022.object.d.ts",
        "lib.es2022.string.d.ts",
        "lib.es2024.collection.d.ts",
        "lib.es2024.object.d.ts",
        "lib.es2026.math.d.ts",
        "lib.es2017.typedarrays.d.ts",
        "lib.es2020.number.d.ts",
        "lib.es2025.regexp.d.ts",
        "lib.es2019.object.d.ts",
        "lib.decorators.legacy.d.ts",
        "lib.es2015.collection.d.ts",
        "lib.es2015.promise.d.ts",
        "lib.es2015.proxy.d.ts",
        "lib.es2015.symbol.d.ts",
        "lib.es2016.array.include.d.ts",
        "lib.es2017.date.d.ts",
        "lib.es2017.string.d.ts",
        "lib.es2019.array.d.ts",
        "lib.es2020.date.d.ts",
        "lib.es2020.promise.d.ts",
        "lib.es2020.string.d.ts",
        "lib.es2021.promise.d.ts",
        "lib.es2021.string.d.ts",
        "lib.es2022.error.d.ts",
        "lib.es2024.arraybuffer.d.ts",
        "lib.es2025.collection.d.ts",
        "lib.es2026.collection.d.ts",
        "lib.es2026.iterator.d.ts",
        "lib.es2026.typedarrays.d.ts",
        "lib.esnext.date.d.ts",
        "lib.esnext.promise.d.ts",
        "lib.es2015.core.d.ts",
        "lib.es2018.promise.d.ts",
        "lib.es2019.string.d.ts",
        "lib.es2020.sharedmemory.d.ts",
        "lib.es2022.array.d.ts",
        "lib.es2023.array.d.ts",
        "lib.es2024.promise.d.ts",
        "lib.es2024.sharedmemory.d.ts",
        "lib.es2024.string.d.ts",
        "lib.es2025.promise.d.ts",
        "lib.es2026.array.d.ts",
        "lib.esnext.sharedmemory.d.ts",
        "lib.es2019.intl.d.ts",
        "lib.es2018.regexp.d.ts",
        "lib.es2022.regexp.d.ts",
        "lib.es2017.intl.d.ts",
        "lib.es2016.intl.d.ts",
        "lib.es2020.symbol.wellknown.d.ts",
        "lib.es2026.json.d.ts",
        "lib.es2017.object.d.ts",
        "lib.es2015.generator.d.ts",
        "lib.es2018.asyncgenerator.d.ts",
        "lib.es2018.intl.d.ts",
        "lib.es2023.intl.d.ts",
        "lib.es2021.weakref.d.ts",
        "lib.esnext.intl.d.ts",
        "lib.es2015.reflect.d.ts",
        "lib.es2017.sharedmemory.d.ts",
        "lib.es2022.intl.d.ts",
        "lib.es2021.intl.d.ts",
        "lib.esnext.iterator.d.ts",
        "lib.es2025.iterator.d.ts",
        "lib.es2025.intl.d.ts",
        "lib.scripthost.d.ts",
        "lib.decorators.d.ts",
        "lib.es2025.float16.d.ts",
        "lib.esnext.temporal.d.ts",
        "lib.es2020.intl.d.ts",
        "lib.esnext.modulesource.d.ts",
        "lib.esnext.decorators.d.ts",
        "lib.es2018.asynciterable.d.ts",
        "lib.esnext.disposable.d.ts",
        "lib.es2015.symbol.wellknown.d.ts",
        "lib.es2015.iterable.d.ts",
        "lib.es2020.bigint.d.ts",
        "lib.es5.d.ts",
        "lib.dom.asynciterable.d.ts",
        "lib.dom.iterable.d.ts",
        "lib.es2015.d.ts",
        "lib.es2016.full.d.ts",
        "lib.es2017.d.ts",
        "lib.es2018.d.ts",
        "lib.es2018.full.d.ts",
        "lib.es2019.full.d.ts",
        "lib.es2020.d.ts",
        "lib.es2021.d.ts",
        "lib.es2022.d.ts",
        "lib.es2022.full.d.ts",
        "lib.es2023.full.d.ts",
        "lib.es2024.d.ts",
        "lib.es2024.full.d.ts",
        "lib.es2025.d.ts",
        "lib.es2025.full.d.ts",
        "lib.es2026.d.ts",
        "lib.es2026.full.d.ts",
        "lib.esnext.d.ts",
        "lib.webworker.asynciterable.d.ts",
        "lib.webworker.importscripts.d.ts",
    ];

    private static readonly OracleFixture[] OracleFixtures =
    [
        Fixture("empty-ts", string.Empty, CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("empty-whitespace-ts", " \t\n", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("semicolon-ts", ";", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("two-semicolons-ts", ";;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("numeric-ts", "42;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("hex-ts", "0x10;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("string-utf8-ts", "\"é\";", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("single-quoted-string-ts", "'x';", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("keyword-true-ts", "true;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("keyword-false-null-ts", "false;null;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("asi-two-numbers", "1\n2", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("trailing-trivia", "1;  ", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("js-number", "42;", CoreScriptKind.JS, "/oracle/input.js"),
        Fixture("tsx-number", "1;", CoreScriptKind.TSX, "/oracle/input.tsx"),
        Fixture("declaration-empty", string.Empty, CoreScriptKind.TS, "/oracle/input.d.ts"),
        Fixture("declaration-semicolon", ";", CoreScriptKind.TS, "/oracle/input.d.ts"),
        Fixture("forced-module-empty", string.Empty, CoreScriptKind.TS, "/oracle/input.ts", force: true),
        Fixture("declaration-forced-module", string.Empty, CoreScriptKind.TS, "/oracle/input.d.ts", force: true),
        Fixture("json-empty", " \n", CoreScriptKind.JSON, "/oracle/input.json"),
        Fixture("ts-check-directive", "// @ts-check\n// @ts-nocheck\n;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("ts-check-only", "// @ts-check\n;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("ts-ignore-directive", "// @ts-ignore\n;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("expect-error-directive", "// @ts-expect-error\n;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("reference-path", "/// <reference path='a.ts' preserve='true'/>\n;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("reference-utf8", "/// <reference path=\"é.ts\"/>\n;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("reference-lib", "/// <reference lib=\"dom\"/>\n;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("reference-types", "/// <reference types=\"node\" />\n;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("reference-resolution-import", "/// <reference types=\"node\" resolution-mode=\"import\" />\n;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("reference-resolution-require", "/// <reference types=\"node\" resolution-mode=\"require\" />\n;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("reference-no-default-lib", "/// <reference no-default-lib=\"true\"/>\n;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("comment-jsx-pragmas", "/* @jsx h\n@jsxfrag Fragment\n@jsximportsource preact\n@jsxruntime automatic */\n;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("jsdoc-lazy", "/** docs */\n;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("jsdoc-deprecated", "/** @deprecated */\n;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("jsdoc-eof", "/** docs */", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("jsdoc-deprecated-eof", "/** @deprecated */", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("jsdoc-after-statement", ";/** docs */", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("identifier-ts", "abc;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("unicode-identifier-ts", "é;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("await-identifier-script", "await;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("var-empty", "var x;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("let-initializer", "let x = 1;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("const-binary", "const x = 1 + 2 * 3;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("var-list", "var a, b = 2, c;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("let-list", "let x = 1, y = 2;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("const-conditional", "const x = 1 ? 2 : 3;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("comma-expression", "1, 2, 3;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("nested-assignment", "let x = y = 1;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("array-binding", "var [a, b] = x;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("nested-array-binding", "let [a, [b], ...c] = x;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("object-binding", "var {a, b: c, ...rest} = x;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("literal-object-binding", "const { 'key': value } = source;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("js-variable", "var answer = 42;", CoreScriptKind.JS, "/oracle/input.js"),
        Fixture("missing-semicolon", "1 2", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("identifier-missing-semicolon", "foo bar;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("scanner-hex-error", "0x;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("invalid-reference", "/// <reference />\n;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("invalid-resolution", "/// <reference types='node' resolution-mode='bad' />\n;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("type-predicate-missing-semicolon", "is x", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("labeled-empty", "label: ;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("labeled-expression", "label: 1;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("using-declaration", "using resource = value;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("await-using-declaration", "await using resource = value;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("variable-asi", "let x = 1\nlet y = 2", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("leading-comment-missing-semicolon", "/* lead */ 1 2", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("const-without-name", "const", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("var-without-name", "var", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("module-missing-semicolon", "module 1", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("declare-missing-semicolon", "declare x;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("object-binding-defaults", "const {a = 1, 'x': y} = source;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("using-list", "using a = x, b = y;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("compound-assignment", "let x = 1; x += 2; x **= 3;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("logical-arithmetic", "const x = a + b * c - d / 2;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("array-binding-elision", "var [a = 1, , ...rest] = source;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("typed-variable-number", "let x: number = 1;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("typed-variable-union", "const value: string | number = 1;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("typed-variable-array", "var items: number[] = values;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("typed-variable-function", "let callback: (value: string) => number = handler;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("typed-variable-object", "let value: { name: string } = source;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("import-side-effect", "import \"mod\";", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("import-default", "import defaultValue from \"mod\";", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("import-namespace", "import * as namespace from \"mod\";", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("import-named", "import { a, b as c, type T } from \"mod\";", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("import-default-named", "import def, { a as b } from \"mod\";", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("import-type-only", "import type { T, U as V } from \"mod\";", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("import-type-namespace", "import type * as types from \"mod\";", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("import-type-default", "import type Type from \"mod\";", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("import-defer", "import defer * as ns from \"mod\";", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("import-source", "import source wasm from \"mod\";", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("import-string-export-names", "import { \"str\" as local } from \"mod\";", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("import-doc", "/** docs */ import x from \"mod\";", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("import-empty", "import {} from \"mod\";", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("export-empty", "export {};", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("export-named-local", "export { a, b as c, type T };", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("export-named-from", "export { a as b } from \"mod\";", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("export-star", "export * from \"mod\";", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("export-star-as", "export * as ns from \"mod\";", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("export-type-star", "export type * from \"mod\";", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("export-type-named", "export type { T } from \"mod\";", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("export-namespace", "export as namespace MyLibrary;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("export-string-named", "export { \"str\" as name } from \"mod\";", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("export-doc", "/** docs */ export { a } from \"mod\";", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("export-var", "export const x = 1;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("export-let-typed", "export let x: number = 1;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("export-declare-const", "export declare const value: number;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("do-empty", "do ; while (false);", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("while-body", "while (a) a = a + 1;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("for-classic", "for (let i = 0; i; i = i + 1) total = total + i;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("for-empty", "for (;;) ;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("for-in", "for (key in source) ;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("for-of", "for (const value of values) result = value;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("for-await-of", "for await (const value of values) ;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("nested-loops", "while (1) for (let i = 0; i; i = i + 1) ;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("for-array-pattern", "for (const [a, b] of values) ;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("while-jsdoc", "/** loop */ while (1);", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("json-true", "true", CoreScriptKind.JSON, "/oracle/input.json"),
        Fixture("call-empty", "foo();", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("call-arguments", "foo(1, a + 2);", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("comparison-loop", "while (a < 10) ;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("await-expression", "await value;", CoreScriptKind.TS, "/oracle/input.ts", force: true),
        Fixture("member-call", "object.method(1);", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("array-literal", "[1, 2, 3];", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("parenthesized-expression", "(1 + 2) * 3;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("type-arguments-call", "identity<string>(value);", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("new-expression", "new Foo();", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("function-declaration", "function f() {}", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("function-return-add", "function add(a: number, b: number): number { return a + b; }", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("function-export", "export function f() {}", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("function-declare", "declare function f(): void;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("function-nested", "function outer() { function inner() {} return inner; }", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("arrow-block-variable", "const f = (x: number): number => { return x + 1; };", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("arrow-block-expression", "() => {};", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("arrow-block-export", "export const f = (): void => { return; };", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("interface-declaration", "interface I {}", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("interface-export", "export interface Base { x: number; }", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("interface-declare", "declare interface I { readonly x: string }", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("type-alias-declaration", "type T = number;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("type-alias-export", "export type Name = string | number;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("type-alias-declare", "declare type Id = string;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("declaration-asi", "declare function f(): void\ndeclare function g(): void", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("block-statement", "{}", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("block-statements", "{ const x = 1; x + 2; }", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("if-statement", "if (1);", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("if-else", "if (a) b(); else c();", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("if-else-if", "if (a) b(); else if (c) d(); else ;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("return-empty-in-function", "function f() { return; }", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("return-asi", "function f() { return\n1; }", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("try-catch", "try { throw 1; } catch (e) { e; }", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("try-finally", "try { work(); } finally { cleanup(); }", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("try-catch-finally", "try { } catch { } finally { }", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("throw-statement", "throw error;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("throw-asi", "throw\n1;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("switch-statement", "switch (x) { case 1: break; default: ; }", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("switch-empty", "switch (x) {}", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("with-statement", "with (obj) statement;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("debugger-statement", "debugger;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("break-statement", "while (1) { break; }", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("continue-statement", "for (;;) { continue; }", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("labeled-break", "outer: while (1) { break outer; }", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("nested-statements", "function f(a) { if (a) { return 1; } else { return 0; } }", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("arrow-block-if", "const f = (x: number) => { if (x) { return 1; } return 0; };", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("class-declaration", "class C {}", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("class-export", "export class C {}", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("class-declare", "declare class C { x: number; m(): void; }", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("class-extends-implements", "class C extends Base implements I, J { constructor(x: number) { super(); } method(): void {} }", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("class-property-initializer", "class C { x = 1; static y: string = \"a\"; }", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("class-accessors", "class C { get x() { return 1; } set x(value: number) {} }", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("class-static-block", "class C { static { let x = 1; } }", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("class-semicolon-element", "class C { ; x; }", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("class-private-members", "class C { #x = 1; get #y() { return this.#x; } }", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("enum-declaration", "enum E {}", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("enum-members", "enum E { A, B = 2, C = \"c\" }", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("const-enum", "const enum E { A = 1 }", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("export-enum", "export enum E { A }", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("declare-enum", "declare enum E { A = 1 }", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("module-declaration", "module M { export const x = 1; }", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("namespace-declaration", "namespace N { export interface I {} }", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("namespace-dotted", "namespace A.B { export const x = 1; }", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("namespace-declare", "declare namespace N { function f(): void; }", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("global-augmentation", "declare global { interface Window { x: number; } }", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("ambient-module", "declare module \"mod\" { export function f(): void; }", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("namespace-class", "namespace N { export class C {} }", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("export-default", "export default 1;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("export-default-identifier", "export default value;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("export-equals", "export = value;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("import-equals", "import x = require(\"mod\");", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("import-equals-entity", "import x = A.B;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("import-equals-type", "import type x = require(\"mod\");", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("computed-binding", "const { [key]: value } = source;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("forced-await", "await;", CoreScriptKind.TS, "/oracle/input.ts", force: true),
        Fixture("js-import", "import x from \"mod\";", CoreScriptKind.JS, "/oracle/input.js"),
        Fixture("function-missing-name", "function () {}", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("type-alias-missing-type", "type T = ;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("function-missing-body", "function f()", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("interface-missing-brace", "interface I", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("class-missing-name", "class {}", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("class-missing-brace", "class C", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("enum-missing-name", "enum {}", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("enum-missing-brace", "enum E", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("namespace-missing-brace", "namespace N", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("export-default-class", "export default class C {}", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("export-default-class-anonymous", "export default class {}", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("export-default-function", "export default function f() {}", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("export-default-function-anonymous", "export default function () {}", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("export-default-interface", "export default interface I { x: number; }", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("export-default-abstract-class", "export default abstract class C {}", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("js-jsdoc", "/** docs */\n;", CoreScriptKind.JS, "/oracle/input.js"),
        Fixture("jsdoc-see", "/** @see x */\n;", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("import-attributes", "import data from \"mod\" with { type: \"json\" };", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("import-assertions", "import data from \"mod\" assert { type: \"json\" };", CoreScriptKind.TS, "/oracle/input.ts"),
        Fixture("combined-ts-module-scenario", """
            import defaultExport, { named as alias, type T } from "mod";
            export interface Shape extends Base {
                readonly kind: string;
                area(scale?: number): number;
            }
            export type Pair<K, V> = [K, V] | null;
            export enum Kind { A, B = 2 }
            export namespace Geometry {
                export class Point implements Shape {
                    #x = 0;
                    static count = 0;
                    kind = "point";
                    constructor(x: number = 1, y = 2) { super(); }
                    get area(): number { return this.x * this.x; }
                    move(dx: number) {
                        if (dx > 0) { this.#x += dx; } else { this.#x -= dx; }
                        try { throw new Error("x"); } catch (e) { log(e); } finally { helper(); }
                        switch (dx) { case 0: break; default: ; }
                        return this;
                    }
                    static { Geometry.Point.count++; }
                }
                export const origin: Pair<number, number> = [0, 0];
                export function make<T>(value: T): T { return value; }
            }
            export default class DefaultShape extends Geometry.Point implements Shape {
                kind = "default";
                constructor() { super(); }
                area(): number { return 1; }
            }
            """, CoreScriptKind.TS, "/oracle/combined.ts"),
        Fixture("combined-expression-forms", """
            const object = {
                a: 1,
                b: "two",
                method(x) { return x + 1; },
                get value() { return this.a; },
                [key]: 3,
                ...rest
            };
            const fn = function named(x) { return x; };
            const asyncFn = async function (x) { return x; };
            const C = class Named { m() {} };
            const asyncArrow = async (x) => x;
            const result = object.method(1) + fn(2) + asyncArrow(3);
            """, CoreScriptKind.TS, "/oracle/expressions.ts"),
        Fixture("combined-js-jsdoc-scenario", """
            // @ts-check
            /** @deprecated */
            function legacy(value) {
                /** @type {number} */
                const count = value;
                if (count > 1) {
                    return count;
                }
                return 0;
            }
            /** @see legacy */
            export default legacy;
            """, CoreScriptKind.JS, "/oracle/jsdoc.js"),
        Fixture("combined-ts-jsdoc-scenario", """
            /** @see Base */
            export interface Base {
                /** {@linkcode value} */
                value: number;
            }
            /** docs */
            export class Impl implements Base {
                /** @deprecated */
                value = 1;
                /** @see other */
                run() {
                    return this.value;
                }
            }
            """, CoreScriptKind.TS, "/oracle/jsdoc.ts"),
        Fixture("combined-diagnostics-recovery-class", """
            class Broken {
                first: number = ;
                good = 1;
                method() { return ; }
                after = 3;
            }
            const tail = 4;
            """, CoreScriptKind.TS, "/oracle/recovery-class.ts"),
        Fixture("combined-diagnostics-recovery-modules", """
            export enum Broken {
                First = ,
                Second = 2,
            }
            export namespace Recover {
                export interface Shape { missing: ; present: number; }
                export const value = Second;
            }
            export function tail() { return 1; }
            """, CoreScriptKind.TS, "/oracle/recovery-modules.ts"),
        Fixture("combined-diagnostics-recovery-statements", """
            function recover() {
                if () { return 1; }
                let value: = 2;
                try { throw ; } catch (e) { return e; } finally { }
                return value;
            }
            const after = 1;
            """, CoreScriptKind.TS, "/oracle/recovery-statements.ts"),
    ];

    private static async Task<int> Main(string[] args)
    {
        try
        {
            string upstreamInternal = UpstreamOracle.ResolveUpstreamInternal(args);
            OracleFixture[] fixtures = BuildOracleFixtures(upstreamInternal);
            var checks = new Checks();
            RunDirectChecks(checks);
            await RunOracleChecksAsync(checks, upstreamInternal, fixtures);
            await Console.Out.WriteLineAsync(
                $"PASS {checks.Count} Parser.Source checks across {fixtures.Length} Go-oracle fixtures " +
                $"(including {WholeUpstreamFiles.Length} locked upstream whole files)");
            return 0;
        }
        catch (Exception exception)
        {
            await Console.Error.WriteLineAsync(exception.ToString());
            return 1;
        }
    }

    private static OracleFixture Fixture(
        string name,
        string text,
        CoreScriptKind scriptKind,
        string fileName,
        bool force = false,
        bool jsx = false)
    {
        return new OracleFixture(name, text, (int)scriptKind, fileName, force, jsx);
    }

    private static OracleFixture[] BuildOracleFixtures(string upstreamInternal)
    {
        var fixtures = new List<OracleFixture>(OracleFixtures);
        string libsDirectory = Path.Combine(upstreamInternal, "bundled", "libs");
        foreach (string fileName in WholeUpstreamFiles)
        {
            string path = Path.Combine(libsDirectory, fileName);
            if (!File.Exists(path))
            {
                throw new FileNotFoundException($"Locked upstream whole file not found: {path}");
            }

            fixtures.Add(Fixture(
                "whole:" + fileName,
                File.ReadAllText(path),
                CoreScriptKind.TS,
                "/oracle/bundled/libs/" + fileName));
        }

        return fixtures.ToArray();
    }

    private static SourceFileParseOptions CreateOptions(OracleFixture fixture)
    {
        return new SourceFileParseOptions
        {
            FileName = new RootedFilePath(fixture.FileName),
            PathKey = new PathKey(fixture.FileName),
            ExternalModuleIndicatorOptions = new ExternalModuleIndicatorOptions
            {
                Force = fixture.Force,
                JSX = fixture.Jsx,
            },
        };
    }

    private static SourceFile ParseFixture(OracleFixture fixture)
    {
        return Parser.ParseSourceFile(
            CreateOptions(fixture),
            fixture.Text,
            (CoreScriptKind)fixture.ScriptKind);
    }

    private static void RunDirectChecks(Checks checks)
    {
        VerifyEmptyFile(checks);
        VerifyEmptyWhitespace(checks);
        VerifySemicolons(checks);
        VerifyLiteralTreeAndIdentity(checks);
        VerifyUtf8Offsets(checks);
        VerifyAsiOffsets(checks);
        VerifyTrailingTrivia(checks);
        VerifyScriptKindsAndFlags(checks);
        VerifyModuleIndicators(checks);
        VerifyPragmasAndDirectives(checks);
        VerifyJSDocLazyFlags(checks);
        VerifyIdentifiers(checks);
        VerifyProductionStatements(checks);
        VerifyImportsExportsAndLoops(checks);
        VerifyExpandedMainlineExpressions(checks);
        VerifyDeclarationsAndArrowBodies(checks);
        VerifyIntegratedStatements(checks);
        VerifyClassesModulesAndExports(checks);
        VerifyCombinedScenarios(checks);
        VerifyJSDocIntegration(checks);
        VerifyImportAttributes(checks);
        VerifyDiagnostics(checks);
        VerifyExplicitUnsupportedPaths(checks);
    }

    private static SourceFile ParseNamed(string name)
    {
        OracleFixture fixture = OracleFixtures.First(candidate => candidate.Name == name);
        return ParseFixture(fixture);
    }

    private static void VerifyEmptyFile(Checks checks)
    {
        SourceFile file = ParseFixture(OracleFixtures[0]);
        checks.Equal(Kind.SourceFile, file.Kind, "empty source kind");
        checks.Equal(new TextRange(0, 0), file.Loc, "empty source range");
        checks.Equal(NodeFlags.None, file.Flags, "empty source flags");
        checks.True(file.Statements is not null, "empty source has statement list");
        checks.Equal(new TextRange(0, 0), file.Statements!.Loc, "empty statement list range");
        checks.Null(file.Statements.Nodes, "empty statement list keeps upstream nil slice");
        checks.True(file.EndOfFileToken is not null, "empty source has EOF token");
        checks.Equal(Kind.EndOfFile, file.EndOfFileToken!.Kind, "EOF kind");
        checks.Equal(new TextRange(0, 0), file.EndOfFileToken.Loc, "EOF range");
        checks.Same(file, file.EndOfFileToken.Parent, "EOF parent is source");
        checks.Equal(2, file.NodeCount, "empty node count");
        checks.Equal(0, file.TextCount, "empty text count");
        checks.Equal(0, file.IdentifierCount, "empty identifier count");
        checks.True(!file.IsDeclarationFile, "empty TS is not declaration");
        checks.Equal(LanguageVariant.Standard, file.LanguageVariant, "empty TS language variant");
        checks.Equal(CoreScriptKind.TS, file.ScriptKind, "empty TS script kind");
        checks.Null(file.CommentDirectives, "empty comment directives nil");
        checks.Null(file.Pragmas, "empty pragmas nil");
        checks.Null(file.ReferencedFiles, "empty referenced files nil");
        checks.Null(file.TypeReferenceDirectives, "empty type references nil");
        checks.Null(file.LibReferenceDirectives, "empty lib references nil");
        checks.Null(file.ReparsedClones, "empty reparsed clones nil");
        checks.Null(file.ExternalModuleIndicator, "empty external module indicator nil");
        checks.Null(file.CommonJSModuleIndicator, "empty CommonJS module indicator nil");
        checks.True(file.HasLazyJSDoc(), "TS file enables lazy JSDoc");
        checks.Equal("/oracle/input.ts", file.FileName.AsString(), "source file name");
        checks.Equal(string.Empty, file.Text, "source text");

        var visited = new List<Node>();
        checks.True(!file.ForEachChild(node => { visited.Add(node); return false; }), "ForEachChild completes");
        checks.Equal(1, visited.Count, "empty source child count");
        checks.Same(file.EndOfFileToken, visited[0], "empty source child order");
        visited.Clear();
        checks.True(file.ForEachChild(node => { visited.Add(node); return true; }), "ForEachChild stops early");
        checks.Equal(1, visited.Count, "early stop child count");
    }

    private static void VerifyEmptyWhitespace(Checks checks)
    {
        SourceFile file = ParseFixture(OracleFixtures[1]);
        checks.Equal(new TextRange(0, 3), file.Loc, "whitespace source range");
        checks.Equal(new TextRange(0, 0), file.Statements!.Loc, "whitespace list excludes EOF trivia");
        checks.Null(file.Statements.Nodes, "whitespace list nil");
        checks.Equal(new TextRange(0, 3), file.EndOfFileToken!.Loc, "whitespace EOF includes trivia");
        checks.Same(file, file.EndOfFileToken.Parent, "whitespace EOF parent");
    }

    private static void VerifySemicolons(Checks checks)
    {
        SourceFile file = ParseFixture(OracleFixtures[2]);
        Node[] statements = file.Statements!.Nodes!;
        checks.Equal(1, statements.Length, "semicolon statement count");
        CheckTree(file, checks, "semicolon");
        Node statement = statements[0];
        checks.Equal(Kind.EmptyStatement, statement.Kind, "semicolon empty statement");
        checks.Equal(new TextRange(0, 1), statement.Loc, "semicolon statement range");
        checks.Equal(NodeFlags.None, statement.Flags, "semicolon statement flags");
        checks.Same(file, statement.Parent, "semicolon statement parent");
        checks.Equal(new TextRange(0, 1), file.Statements.Loc, "semicolon list range");
        checks.Equal(new TextRange(1, 1), file.EndOfFileToken!.Loc, "semicolon EOF range");
        checks.Equal(new TextRange(0, 1), file.Loc, "semicolon source range");
        checks.Equal(3, file.NodeCount, "semicolon node count");

        SourceFile two = ParseFixture(OracleFixtures[3]);
        Node[] twoStatements = two.Statements!.Nodes!;
        checks.Equal(2, twoStatements.Length, "two semicolon statement count");
        checks.Equal(new TextRange(0, 1), twoStatements[0].Loc, "first semicolon range");
        checks.Equal(new TextRange(1, 2), twoStatements[1].Loc, "second semicolon range");
        checks.Equal(new TextRange(2, 2), two.EndOfFileToken!.Loc, "two semicolon EOF range");
        checks.Equal(new TextRange(0, 2), two.Loc, "two semicolon source range");
        CheckTree(two, checks, "two-semicolons");
    }

    private static void VerifyLiteralTreeAndIdentity(Checks checks)
    {
        SourceFile file = ParseFixture(OracleFixtures[4]);
        Node statement = file.Statements!.Nodes![0];
        checks.Equal(Kind.ExpressionStatement, statement.Kind, "numeric expression statement kind");
        checks.Equal(new TextRange(0, 3), statement.Loc, "numeric expression statement range");
        checks.Same(file, statement.Parent, "numeric statement parent");
        var expressionStatement = (ExpressionStatement)statement;
        checks.Equal(Kind.NumericLiteral, expressionStatement.Expression!.Kind, "numeric literal kind");
        checks.Equal(new TextRange(0, 2), expressionStatement.Expression.Loc, "numeric literal range");
        checks.Same(statement, expressionStatement.Expression.Parent, "numeric literal parent");
        checks.Equal("42", ((NumericLiteral)expressionStatement.Expression).Text, "numeric literal text");
        checks.Equal(TokenFlags.None, ((NumericLiteral)expressionStatement.Expression).TokenFlags, "numeric flags");
        checks.Equal(new TextRange(0, 3), file.Statements.Loc, "numeric list range");
        checks.Equal(new TextRange(3, 3), file.EndOfFileToken!.Loc, "numeric EOF range");
        checks.Equal(new TextRange(0, 3), file.Loc, "numeric source range");
        checks.Equal(4, file.NodeCount, "numeric node count");
        checks.Equal(1, file.TextCount, "numeric text count");
        checks.Equal(0, file.IdentifierCount, "numeric identifier count");
        CheckTree(file, checks, "numeric");

        SourceFile other = ParseFixture(OracleFixtures[4]);
        checks.True(!ReferenceEquals(file, other), "separate parses allocate separate SourceFile identities");
        checks.True(!ReferenceEquals(file.EndOfFileToken, other.EndOfFileToken), "separate parses allocate separate EOF identities");
        checks.True(!ReferenceEquals(file.Statements, other.Statements), "separate parses allocate separate NodeList identities");

        SourceFile keywords = ParseFixture(OracleFixtures[9]);
        Node[] keywordStatements = keywords.Statements!.Nodes!;
        checks.Equal(2, keywordStatements.Length, "false/null statement count");
        checks.Equal(Kind.FalseKeyword, ((ExpressionStatement)keywordStatements[0]).Expression!.Kind, "false keyword literal kind");
        checks.Equal(Kind.NullKeyword, ((ExpressionStatement)keywordStatements[1]).Expression!.Kind, "null keyword literal kind");
        checks.Equal(new TextRange(0, 6), keywordStatements[0].Loc, "false expression statement range");
        checks.Equal(new TextRange(6, 11), keywordStatements[1].Loc, "null expression statement range");
        checks.Equal(6, keywords.NodeCount, "two keyword expressions node count");
        checks.Equal(0, keywords.TextCount, "keyword literals do not increment text count");
        CheckTree(keywords, checks, "keywords");
    }

    private static void VerifyUtf8Offsets(Checks checks)
    {
        SourceFile file = ParseFixture(OracleFixtures[6]);
        Node statement = file.Statements!.Nodes![0];
        Node literal = ((ExpressionStatement)statement).Expression!;
        checks.Equal(new TextRange(0, 4), literal.Loc, "UTF-8 string literal range");
        checks.Equal(new TextRange(0, 5), statement.Loc, "UTF-8 expression statement range");
        checks.Equal(new TextRange(5, 5), file.EndOfFileToken!.Loc, "UTF-8 EOF range");
        checks.Equal(new TextRange(0, 5), file.Loc, "UTF-8 source range");
        checks.Equal("é", ((StringLiteral)literal).Text, "decoded string literal text");
        CheckTree(file, checks, "utf8-string");
    }

    private static void VerifyAsiOffsets(Checks checks)
    {
        SourceFile file = ParseFixture(OracleFixtures[10]);
        Node[] statements = file.Statements!.Nodes!;
        checks.Equal(2, statements.Length, "ASI statement count");
        checks.Equal(new TextRange(0, 1), statements[0].Loc, "ASI first statement range");
        checks.Equal(new TextRange(1, 3), statements[1].Loc, "ASI second statement includes leading trivia");
        checks.Equal(new TextRange(1, 3), ((ExpressionStatement)statements[1]).Expression!.Loc, "ASI second literal range");
        checks.Equal(new TextRange(0, 3), file.Statements.Loc, "ASI list range");
        checks.Equal(new TextRange(3, 3), file.EndOfFileToken!.Loc, "ASI EOF range");
        checks.Equal(new TextRange(0, 3), file.Loc, "ASI source range");
        CheckTree(file, checks, "asi");
    }

    private static void VerifyTrailingTrivia(Checks checks)
    {
        SourceFile file = ParseFixture(OracleFixtures[11]);
        checks.Equal(new TextRange(0, 4), file.Loc, "trailing trivia source range");
        checks.Equal(new TextRange(0, 2), file.Statements!.Loc, "trailing trivia list range");
        checks.Equal(new TextRange(0, 2), file.Statements.Nodes![0].Loc, "trailing trivia statement range");
        checks.Equal(new TextRange(2, 4), file.EndOfFileToken!.Loc, "trailing trivia EOF range");
        CheckTree(file, checks, "trailing-trivia");
    }

    private static void VerifyScriptKindsAndFlags(Checks checks)
    {
        SourceFile js = ParseFixture(OracleFixtures[12]);
        checks.Equal(NodeFlags.JavaScriptFile, js.Flags, "JS source flag");
        checks.Equal(NodeFlags.JavaScriptFile, js.Statements!.Nodes![0].Flags, "JS statement flag");
        checks.Equal(NodeFlags.JavaScriptFile, js.EndOfFileToken!.Flags, "JS EOF flag");
        checks.Equal(CoreScriptKind.JS, js.ScriptKind, "JS script kind");
        checks.Equal(LanguageVariant.JSX, js.LanguageVariant, "JS language variant");
        checks.True(!js.HasLazyJSDoc(), "JS disables lazy JSDoc");

        SourceFile tsx = ParseFixture(OracleFixtures[13]);
        checks.Equal(CoreScriptKind.TSX, tsx.ScriptKind, "TSX script kind");
        checks.Equal(LanguageVariant.JSX, tsx.LanguageVariant, "TSX language variant");
        checks.Equal(NodeFlags.None, tsx.Flags, "TSX source flags");

        SourceFile declaration = ParseFixture(OracleFixtures[15]);
        checks.True(declaration.IsDeclarationFile, "d.ts declaration flag");
        checks.Equal(NodeFlags.Ambient, declaration.Flags, "d.ts source ambient flag");
        checks.Equal(NodeFlags.Ambient, declaration.Statements!.Nodes![0].Flags, "d.ts statement ambient flag");
        checks.Equal(NodeFlags.Ambient, declaration.EndOfFileToken!.Flags, "d.ts EOF ambient flag");
        checkAmbientChildren(declaration.Statements.Nodes[0]);

        SourceFile json = ParseFixture(OracleFixtures[18]);
        NodeFlags jsonFlags = NodeFlags.JavaScriptFile | NodeFlags.JsonFile;
        checks.Equal(jsonFlags, json.Flags, "JSON source flags");
        checks.Equal(jsonFlags, json.EndOfFileToken!.Flags, "JSON EOF flags");
        checks.Equal(CoreScriptKind.JSON, json.ScriptKind, "JSON script kind");
        checks.Equal(LanguageVariant.JSX, json.LanguageVariant, "JSON language variant");
        checks.True(!json.IsDeclarationFile, "JSON not declaration");
        checks.True(json.HasLazyJSDoc(), "JSON enables lazy JSDoc");
        checks.Equal(new TextRange(0, 2), json.Loc, "JSON whitespace source range");
        checks.Equal(new TextRange(0, 0), json.Statements!.Loc, "JSON whitespace list range");
        checks.Equal(new TextRange(0, 2), json.EndOfFileToken.Loc, "JSON whitespace EOF range");

        static void checkAmbientChildren(Node node)
        {
            node.ForEachChild(child =>
            {
                if ((child.Flags & NodeFlags.Ambient) == 0)
                {
                    throw new InvalidOperationException("A descendant of a declaration-file parse is missing Ambient.");
                }

                checkAmbientChildren(child);
                return false;
            });
        }
    }

    private static void VerifyModuleIndicators(Checks checks)
    {
        SourceFile forced = ParseFixture(OracleFixtures[16]);
        checks.Same(forced, forced.ExternalModuleIndicator, "forced module indicator is the SourceFile identity");
        checks.Null(forced.CommonJSModuleIndicator, "forced module has no CommonJS indicator");

        SourceFile declarationForced = ParseFixture(OracleFixtures[17]);
        checks.Null(declarationForced.ExternalModuleIndicator, "declaration file ignores Force module option");
        checks.Null(declarationForced.CommonJSModuleIndicator, "declaration file has no CommonJS indicator");
    }

    private static void VerifyPragmasAndDirectives(Checks checks)
    {
        SourceFile directives = ParseFixture(OracleFixtures[19]);
        checks.True(directives.CheckJsDirective is not null, "ts-check/ts-nocheck parsed");
        checks.True(!directives.CheckJsDirective!.Enabled, "last ts-check directive wins");
        checks.Equal(13, directives.CheckJsDirective.Range.Pos, "ts-nocheck comment pos");
        checks.Equal(27, directives.CheckJsDirective.Range.End, "ts-nocheck comment end");
        checks.True(directives.CheckJsDirective.Range.HasTrailingNewLine, "ts-nocheck comment newline");

        SourceFile ignored = ParseFixture(OracleFixtures[21]);
        checks.True(ignored.CommentDirectives is not null && ignored.CommentDirectives.Length == 1, "ts-ignore directive count");
        checks.Equal(CommentDirectiveKind.Ignore, ignored.CommentDirectives![0].Kind, "ts-ignore directive kind");
        checks.Equal(0, ignored.CommentDirectives[0].Loc.Pos, "ts-ignore directive pos");
        checks.Equal(13, ignored.CommentDirectives[0].Loc.End, "ts-ignore directive end");

        SourceFile expectError = ParseFixture(OracleFixtures[22]);
        checks.True(expectError.CommentDirectives is not null && expectError.CommentDirectives.Length == 1, "ts-expect-error directive count");
        checks.Equal(CommentDirectiveKind.ExpectError, expectError.CommentDirectives![0].Kind, "ts-expect-error directive kind");

        SourceFile pathRef = ParseFixture(OracleFixtures[23]);
        checks.True(pathRef.ReferencedFiles is not null && pathRef.ReferencedFiles.Length == 1, "path reference count");
        FileReference path = pathRef.ReferencedFiles![0];
        checks.Equal("a.ts", path.FileName, "path reference value");
        checks.True(path.Preserve, "path reference preserve");
        checks.Equal(21, path.Pos, "path reference byte pos");
        checks.Equal(25, path.End, "path reference byte end");
        checks.Equal(ModuleKind.None, path.ResolutionMode, "path reference resolution mode");

        SourceFile utf8Ref = ParseFixture(OracleFixtures[24]);
        FileReference utf8 = utf8Ref.ReferencedFiles![0];
        checks.Equal("é.ts", utf8.FileName, "UTF-8 path reference value");
        checks.Equal(21, utf8.Pos, "UTF-8 path reference pos");
        checks.Equal(26, utf8.End, "UTF-8 path reference byte length");

        SourceFile libRef = ParseFixture(OracleFixtures[25]);
        checks.Equal("dom", libRef.LibReferenceDirectives![0].FileName, "lib reference value");

        SourceFile typesRef = ParseFixture(OracleFixtures[26]);
        checks.Equal("node", typesRef.TypeReferenceDirectives![0].FileName, "types reference value");
        checks.Equal(ModuleKind.None, typesRef.TypeReferenceDirectives[0].ResolutionMode, "types reference default mode");

        SourceFile importMode = ParseFixture(OracleFixtures[27]);
        checks.Equal(ModuleKind.ESNext, importMode.TypeReferenceDirectives![0].ResolutionMode, "resolution-mode import");

        SourceFile requireMode = ParseFixture(OracleFixtures[28]);
        checks.Equal(ModuleKind.CommonJS, requireMode.TypeReferenceDirectives![0].ResolutionMode, "resolution-mode require");

        SourceFile noDefaultLib = ParseFixture(OracleFixtures[29]);
        checks.Null(noDefaultLib.ReferencedFiles, "no-default-lib creates no path directive");
        checks.Null(noDefaultLib.TypeReferenceDirectives, "no-default-lib creates no type directive");
        checks.Null(noDefaultLib.LibReferenceDirectives, "no-default-lib creates no lib directive");
        checks.True(noDefaultLib.Pragmas is not null && noDefaultLib.Pragmas.Length == 1, "no-default-lib pragma retained");

        SourceFile jsx = ParseFixture(OracleFixtures[30]);
        checks.Equal(4, jsx.Pragmas!.Length, "multiline JSX pragma count");
        string[] expectedNames = ["jsx", "jsxfrag", "jsximportsource", "jsxruntime"];
        string[] expectedValues = ["h", "Fragment", "preact", "automatic"];
        for (int index = 0; index < expectedNames.Length; index++)
        {
            checks.Equal(expectedNames[index], jsx.Pragmas[index].Name, $"JSX pragma name {index}");
            checks.Equal(expectedValues[index], jsx.Pragmas[index].Args!["factory"].Value, $"JSX pragma value {index}");
        }
    }

    private static void VerifyJSDocLazyFlags(Checks checks)
    {
        SourceFile docs = ParseFixture(OracleFixtures[31]);
        Node statement = docs.Statements!.Nodes![0];
        checks.Equal(NodeFlags.HasJSDoc, statement.Flags, "lazy JSDoc sets HasJSDoc");
        checks.Equal(NodeFlags.None, docs.EndOfFileToken!.Flags, "EOF does not inherit statement JSDoc");

        SourceFile deprecated = ParseFixture(OracleFixtures[32]);
        Node deprecatedStatement = deprecated.Statements!.Nodes![0];
        checks.True(
            (deprecatedStatement.Flags & NodeFlags.HasJSDoc) != 0 &&
            (deprecatedStatement.Flags & NodeFlags.PossiblyContainsDeprecatedTag) != 0,
            "lazy JSDoc sets deprecated marker");

        SourceFile eofDocs = ParseFixture(OracleFixtures[33]);
        checks.Equal(NodeFlags.HasJSDoc, eofDocs.EndOfFileToken!.Flags, "EOF receives lazy JSDoc flag");
        checks.Equal(NodeFlags.None, eofDocs.Flags, "SourceFile itself does not receive JSDoc flag");
        checks.Null(eofDocs.Statements!.Nodes, "JSDoc-only file has no statements");

        SourceFile deprecatedEof = ParseFixture(OracleFixtures[34]);
        checks.Equal(
            NodeFlags.HasJSDoc | NodeFlags.PossiblyContainsDeprecatedTag,
            deprecatedEof.EndOfFileToken!.Flags,
            "EOF receives lazy deprecated marker");

        SourceFile afterStatement = ParseFixture(OracleFixtures[35]);
        checks.Equal(NodeFlags.HasJSDoc, afterStatement.EndOfFileToken!.Flags, "trailing JSDoc attaches to EOF");
        checks.Equal(NodeFlags.None, afterStatement.Statements!.Nodes![0].Flags, "semicolon does not inherit trailing JSDoc");
    }

    private static void VerifyIdentifiers(Checks checks)
    {
        SourceFile file = ParseFixture(OracleFixtures[36]);
        Node statement = file.Statements!.Nodes![0];
        Node identifier = ((ExpressionStatement)statement).Expression!;
        checks.Equal(Kind.Identifier, identifier.Kind, "identifier expression kind");
        checks.Equal(new TextRange(0, 3), identifier.Loc, "identifier range");
        checks.Equal(new TextRange(0, 4), statement.Loc, "identifier statement range");
        checks.Equal("abc", ((Identifier)identifier).Text, "identifier text");
        checks.Equal(1, file.IdentifierCount, "identifier count");
        checks.Equal(1, file.TextCount, "identifier text count");
        CheckTree(file, checks, "identifier");

        SourceFile unicode = ParseFixture(OracleFixtures[37]);
        Node unicodeIdentifier = ((ExpressionStatement)unicode.Statements!.Nodes![0]).Expression!;
        checks.Equal(new TextRange(0, 2), unicodeIdentifier.Loc, "UTF-8 identifier range");
        checks.Equal(new TextRange(0, 3), unicode.Statements.Nodes[0].Loc, "UTF-8 identifier statement range");
        checks.Equal("é", ((Identifier)unicodeIdentifier).Text, "UTF-8 identifier text");
        checks.Equal(new TextRange(3, 3), unicode.EndOfFileToken!.Loc, "UTF-8 identifier EOF range");

        SourceFile awaitIdentifier = ParseFixture(OracleFixtures[38]);
        checks.Equal(
            "await",
            ((Identifier)((ExpressionStatement)awaitIdentifier.Statements!.Nodes![0]).Expression!).Text,
            "await remains an identifier in script context");
        checks.Equal(1, awaitIdentifier.IdentifierCount, "await identifier count");
    }

    private static void VerifyProductionStatements(Checks checks)
    {
        SourceFile variable = ParseFixture(OracleFixtures[39]);
        Node variableStatement = variable.Statements!.Nodes![0];
        checks.Equal(Kind.VariableStatement, variableStatement.Kind, "var statement kind");
        checks.Equal(new TextRange(0, 6), variableStatement.Loc, "var statement range");
        checks.Equal(Kind.VariableDeclarationList, ((VariableStatement)variableStatement).DeclarationList!.Kind, "var list kind");
        checkpoint(variable, "var-empty");

        SourceFile letInitializer = ParseFixture(OracleFixtures[40]);
        var letNode = (VariableStatement)letInitializer.Statements!.Nodes![0];
        Node[] letDeclarations = ((VariableDeclarationList)letNode.DeclarationList!).Declarations!.Nodes!;
        checks.Equal(1, letDeclarations.Length, "let declaration count");
        checks.Equal(Kind.Identifier, ((VariableDeclaration)letDeclarations[0]).Name!.Kind, "let binding name kind");
        checks.Equal(Kind.NumericLiteral, ((VariableDeclaration)letDeclarations[0]).Initializer!.Kind, "let initializer kind");
        checkpoint(letInitializer, "let-initializer");

        SourceFile binary = ParseFixture(OracleFixtures[41]);
        var binaryDeclaration = (VariableDeclaration)((VariableDeclarationList)((VariableStatement)binary.Statements!.Nodes![0]).DeclarationList!).Declarations!.Nodes![0];
        var binaryExpression = (BinaryExpression)binaryDeclaration.Initializer!;
        checks.Equal(Kind.PlusToken, binaryExpression.OperatorToken!.Kind, "binary root operator");
        checks.Equal(Kind.AsteriskToken, ((BinaryExpression)binaryExpression.Right!).OperatorToken!.Kind, "binary multiplication precedence");
        checkpoint(binary, "const-binary");

        SourceFile list = ParseFixture(OracleFixtures[42]);
        Node[] declarations = ((VariableDeclarationList)((VariableStatement)list.Statements!.Nodes![0]).DeclarationList!).Declarations!.Nodes!;
        checks.Equal(3, declarations.Length, "variable declaration list count");
        checks.Equal("b", ((Identifier)((VariableDeclaration)declarations[1]).Name!).Text, "second variable name");
        checkpoint(list, "var-list");

        SourceFile conditional = ParseFixture(OracleFixtures[44]);
        var conditionalDeclaration = (VariableDeclaration)((VariableDeclarationList)((VariableStatement)conditional.Statements!.Nodes![0]).DeclarationList!).Declarations!.Nodes![0];
        checks.Equal(Kind.ConditionalExpression, conditionalDeclaration.Initializer!.Kind, "conditional initializer kind");
        checkpoint(conditional, "const-conditional");

        SourceFile comma = ParseFixture(OracleFixtures[45]);
        checks.Equal(Kind.BinaryExpression, ((ExpressionStatement)comma.Statements!.Nodes![0]).Expression!.Kind, "comma expression kind");
        checkpoint(comma, "comma-expression");

        SourceFile assignment = ParseFixture(OracleFixtures[46]);
        var assignmentDeclaration = (VariableDeclaration)((VariableDeclarationList)((VariableStatement)assignment.Statements!.Nodes![0]).DeclarationList!).Declarations!.Nodes![0];
        var assignmentExpression = (BinaryExpression)assignmentDeclaration.Initializer!;
        checks.Equal(Kind.EqualsToken, assignmentExpression.OperatorToken!.Kind, "assignment operator token");
        checks.Equal(Kind.Identifier, assignmentExpression.Left!.Kind, "assignment left identifier");
        checks.Equal(Kind.NumericLiteral, assignmentExpression.Right!.Kind, "assignment right literal");
        checkpoint(assignment, "nested-assignment");

        SourceFile arrayBinding = ParseFixture(OracleFixtures[47]);
        var arrayBindingDeclaration = (VariableDeclaration)((VariableDeclarationList)((VariableStatement)arrayBinding.Statements!.Nodes![0]).DeclarationList!).Declarations!.Nodes![0];
        checks.Equal(Kind.ArrayBindingPattern, arrayBindingDeclaration.Name!.Kind, "array binding pattern kind");
        checks.Equal(2, ((BindingPattern)arrayBindingDeclaration.Name).Elements!.Nodes!.Length, "array binding element count");
        checkpoint(arrayBinding, "array-binding");

        SourceFile nestedBinding = ParseFixture(OracleFixtures[48]);
        var nestedDeclaration = (VariableDeclaration)((VariableDeclarationList)((VariableStatement)nestedBinding.Statements!.Nodes![0]).DeclarationList!).Declarations!.Nodes![0];
        Node[] nestedElements = ((BindingPattern)nestedDeclaration.Name!).Elements!.Nodes!;
        checks.Equal(3, nestedElements.Length, "nested binding element count");
        checks.Equal(Kind.ArrayBindingPattern, ((BindingElement)nestedElements[1]).Name!.Kind, "nested array binding kind");
        checks.True(((BindingElement)nestedElements[2]).DotDotDotToken is not null, "rest binding token");
        checkpoint(nestedBinding, "nested-array-binding");

        SourceFile objectBinding = ParseFixture(OracleFixtures[49]);
        var objectDeclaration = (VariableDeclaration)((VariableDeclarationList)((VariableStatement)objectBinding.Statements!.Nodes![0]).DeclarationList!).Declarations!.Nodes![0];
        checks.Equal(Kind.ObjectBindingPattern, objectDeclaration.Name!.Kind, "object binding pattern kind");
        Node[] objectElements = ((BindingPattern)objectDeclaration.Name).Elements!.Nodes!;
        checks.Equal(3, objectElements.Length, "object binding element count");
        checks.Equal(Kind.Identifier, ((BindingElement)objectElements[1]).PropertyName!.Kind, "renamed binding property kind");
        checkpoint(objectBinding, "object-binding");

        SourceFile literalBinding = ParseFixture(OracleFixtures[50]);
        var literalDeclaration = (VariableDeclaration)((VariableDeclarationList)((VariableStatement)literalBinding.Statements!.Nodes![0]).DeclarationList!).Declarations!.Nodes![0];
        Node literalElement = ((BindingPattern)literalDeclaration.Name!).Elements!.Nodes![0];
        checks.Equal(Kind.StringLiteral, ((BindingElement)literalElement).PropertyName!.Kind, "literal binding property kind");
        checkpoint(literalBinding, "literal-object-binding");

        SourceFile jsVariable = ParseFixture(OracleFixtures[51]);
        checks.Equal(NodeFlags.JavaScriptFile, jsVariable.Statements!.Nodes![0].Flags, "JS variable statement flag");
        checkpoint(jsVariable, "js-variable");

        void checkpoint(SourceFile file, string label)
        {
            CheckTree(file, checks, label);
        }
    }

    private static void VerifyImportsExportsAndLoops(Checks checks)
    {
        SourceFile sideEffectImport = ParseFixture(OracleFixtures[78]);
        var sideEffect = (ImportDeclaration)sideEffectImport.Statements!.Nodes![0];
        checks.Equal(Kind.ImportDeclaration, sideEffect.Kind, "side-effect import kind");
        checks.Null(sideEffect.ImportClause, "side-effect import has no clause");
        checks.Equal("mod", ((StringLiteral)sideEffect.ModuleSpecifier!).Text, "side-effect module specifier");
        checks.Equal(NodeFlags.None, sideEffect.Flags, "side-effect import flags");
        CheckTree(sideEffectImport, checks, "import-side-effect");

        SourceFile defaultImport = ParseFixture(OracleFixtures[79]);
        var defaultNode = (ImportDeclaration)defaultImport.Statements!.Nodes![0];
        var defaultClause = (ImportClause)defaultNode.ImportClause!;
        checks.Equal("defaultValue", ((Identifier)defaultClause.Name!).Text, "default import binding");
        checks.Null(defaultClause.NamedBindings, "default import named bindings");
        CheckTree(defaultImport, checks, "import-default");

        SourceFile namespaceImport = ParseFixture(OracleFixtures[80]);
        var namespaceClause = (ImportClause)((ImportDeclaration)namespaceImport.Statements!.Nodes![0]).ImportClause!;
        checks.Equal(Kind.NamespaceImport, namespaceClause.NamedBindings!.Kind, "namespace import kind");
        CheckTree(namespaceImport, checks, "import-namespace");

        SourceFile namedImport = ParseFixture(OracleFixtures[81]);
        var namedClause = (ImportClause)((ImportDeclaration)namedImport.Statements!.Nodes![0]).ImportClause!;
        checks.Equal(Kind.NamedImports, namedClause.NamedBindings!.Kind, "named import kind");
        checks.Equal(3, ((NamedImports)namedClause.NamedBindings).Elements!.Nodes!.Length, "named import specifier count");
        CheckTree(namedImport, checks, "import-named");

        SourceFile typeImport = ParseFixture(OracleFixtures[83]);
        var typeClause = (ImportClause)((ImportDeclaration)typeImport.Statements!.Nodes![0]).ImportClause!;
        checks.Equal(Kind.TypeKeyword, typeClause.PhaseModifier, "type-only import phase modifier");
        CheckTree(typeImport, checks, "import-type-only");

        SourceFile deferImport = ParseFixture(OracleFixtures[86]);
        var deferClause = (ImportClause)((ImportDeclaration)deferImport.Statements!.Nodes![0]).ImportClause!;
        checks.Equal(Kind.DeferKeyword, deferClause.PhaseModifier, "defer import phase modifier");

        SourceFile docImport = ParseFixture(OracleFixtures[89]);
        checks.Equal(NodeFlags.HasJSDoc, docImport.Statements!.Nodes![0].Flags, "import lazy JSDoc flag");

        SourceFile emptyExport = ParseFixture(OracleFixtures[91]);
        var exportEmpty = (ExportDeclaration)emptyExport.Statements!.Nodes![0];
        checks.Equal(Kind.ExportDeclaration, exportEmpty.Kind, "empty export kind");
        checks.Null(((NamedExports)exportEmpty.ExportClause!).Elements!.Nodes, "empty export specifier nil slice");
        CheckTree(emptyExport, checks, "export-empty");

        SourceFile localExport = ParseFixture(OracleFixtures[92]);
        var exportLocal = (ExportDeclaration)localExport.Statements!.Nodes![0];
        checks.Null(exportLocal.ModuleSpecifier, "local export has no module specifier");
        checks.Equal(3, ((NamedExports)exportLocal.ExportClause!).Elements!.Nodes!.Length, "local export specifier count");
        CheckTree(localExport, checks, "export-named-local");

        SourceFile starExport = ParseFixture(OracleFixtures[94]);
        var exportStar = (ExportDeclaration)starExport.Statements!.Nodes![0];
        checks.Null(exportStar.ExportClause, "plain star export has no export clause");
        checks.Equal("mod", ((StringLiteral)exportStar.ModuleSpecifier!).Text, "star export specifier");
        CheckTree(starExport, checks, "export-star");

        SourceFile typeStarExport = ParseFixture(OracleFixtures[96]);
        checks.True(((ExportDeclaration)typeStarExport.Statements!.Nodes![0]).IsTypeOnly, "type-only star export flag");

        SourceFile namespaceExport = ParseFixture(OracleFixtures[98]);
        checks.Equal(
            Kind.NamespaceExportDeclaration,
            namespaceExport.Statements!.Nodes![0].Kind,
            "namespace export declaration kind");
        CheckTree(namespaceExport, checks, "export-namespace");

        SourceFile exportVariable = ParseFixture(OracleFixtures[101]);
        var exportedVariable = (VariableStatement)exportVariable.Statements!.Nodes![0];
        checks.Equal("x", ((Identifier)((VariableDeclaration)((VariableDeclarationList)exportedVariable.DeclarationList!).Declarations!.Nodes![0]).Name!).Text, "exported variable name");
        checks.True(exportedVariable.Modifiers?.Nodes is { Length: 1 }, "export modifier list");
        CheckTree(exportVariable, checks, "export-var");

        SourceFile exportedDeclaration = ParseFixture(OracleFixtures[103]);
        Node exportedDeclarationNode = exportedDeclaration.Statements!.Nodes![0];
        checks.Equal(Kind.VariableStatement, exportedDeclarationNode.Kind, "export declare const kind");
        checks.True((exportedDeclarationNode.Flags & NodeFlags.Ambient) != 0, "export declare ambient flag");
        checks.True(((VariableStatement)exportedDeclarationNode).Modifiers?.Nodes is { Length: 2 }, "export declare modifiers");

        SourceFile doStatement = ParseFixture(OracleFixtures[104]);
        checks.Equal(Kind.DoStatement, doStatement.Statements!.Nodes![0].Kind, "do statement kind");
        CheckTree(doStatement, checks, "do-empty");

        SourceFile whileStatement = ParseFixture(OracleFixtures[105]);
        checks.Equal(Kind.WhileStatement, whileStatement.Statements!.Nodes![0].Kind, "while statement kind");
        CheckTree(whileStatement, checks, "while-body");

        SourceFile forStatement = ParseFixture(OracleFixtures[106]);
        var classicFor = (ForStatement)forStatement.Statements!.Nodes![0];
        checks.Equal(Kind.ForStatement, classicFor.Kind, "classic for kind");
        checks.Equal(Kind.VariableDeclarationList, classicFor.Initializer!.Kind, "classic for initializer");
        CheckTree(forStatement, checks, "for-classic");

        SourceFile forIn = ParseFixture(OracleFixtures[108]);
        checks.Equal(Kind.ForInStatement, forIn.Statements!.Nodes![0].Kind, "for-in statement kind");
        CheckTree(forIn, checks, "for-in");

        SourceFile forOf = ParseFixture(OracleFixtures[109]);
        var forOfNode = (ForInOrOfStatement)forOf.Statements!.Nodes![0];
        checks.Equal(Kind.ForOfStatement, forOfNode.Kind, "for-of statement kind");
        checks.Null(forOfNode.AwaitModifier, "ordinary for-of await modifier");
        CheckTree(forOf, checks, "for-of");

        SourceFile forAwait = ParseFixture(OracleFixtures[110]);
        var forAwaitNode = (ForInOrOfStatement)forAwait.Statements!.Nodes![0];
        checks.Equal(Kind.ForOfStatement, forAwaitNode.Kind, "for-await-of statement kind");
        checks.Equal(Kind.AwaitKeyword, forAwaitNode.AwaitModifier!.Kind, "for-await-of await modifier");
        CheckTree(forAwait, checks, "for-await-of");

        SourceFile nested = ParseFixture(OracleFixtures[111]);
        Node nestedWhile = nested.Statements!.Nodes![0];
        checks.Equal(Kind.WhileStatement, nestedWhile.Kind, "nested loops outer kind");
        checks.Equal(Kind.ForStatement, ((WhileStatement)nestedWhile).Statement!.Kind, "nested loops inner kind");
        CheckTree(nested, checks, "nested-loops");

        SourceFile arrayLoop = ParseFixture(OracleFixtures[112]);
        var arrayLoopNode = (ForInOrOfStatement)arrayLoop.Statements!.Nodes![0];
        checks.Equal(
            Kind.ArrayBindingPattern,
            ((VariableDeclarationList)arrayLoopNode.Initializer!).Declarations!.Nodes![0] is VariableDeclaration arrayLoopDeclaration
                ? arrayLoopDeclaration.Name!.Kind
                : Kind.Unknown,
            "for-of array binding initializer");

        SourceFile jsdocLoop = ParseFixture(OracleFixtures[113]);
        checks.Equal(NodeFlags.HasJSDoc, jsdocLoop.Statements!.Nodes![0].Flags, "loop lazy JSDoc flag");
    }

    private static void VerifyExpandedMainlineExpressions(Checks checks)
    {
        SourceFile jsonTrue = ParseFixture(OracleFixtures[114]);
        checks.Equal(CoreScriptKind.JSON, jsonTrue.ScriptKind, "non-empty JSON script kind");
        checks.Equal(1, jsonTrue.Statements!.Nodes!.Length, "non-empty JSON statement count");
        var jsonStatement = (ExpressionStatement)jsonTrue.Statements.Nodes[0];
        checks.Equal(Kind.TrueKeyword, jsonStatement.Expression!.Kind, "JSON true expression kind");
        CheckTree(jsonTrue, checks, "json-true");

        SourceFile emptyCall = ParseFixture(OracleFixtures[115]);
        var emptyCallNode = (CallExpression)((ExpressionStatement)emptyCall.Statements!.Nodes![0]).Expression!;
        checks.Equal(Kind.CallExpression, emptyCallNode.Kind, "empty call expression kind");
        checks.Equal("foo", ((Identifier)emptyCallNode.Expression!).Text, "empty call callee");
        checks.Null(emptyCallNode.Arguments!.Nodes, "empty call arguments nil slice");
        CheckTree(emptyCall, checks, "call-empty");

        SourceFile argsCall = ParseFixture(OracleFixtures[116]);
        var argsCallNode = (CallExpression)((ExpressionStatement)argsCall.Statements!.Nodes![0]).Expression!;
        Node[] callArguments = argsCallNode.Arguments!.Nodes!;
        checks.Equal(2, callArguments.Length, "call argument count");
        checks.Equal(Kind.NumericLiteral, callArguments[0].Kind, "first call argument kind");
        checks.Equal(Kind.BinaryExpression, callArguments[1].Kind, "second call argument kind");
        CheckTree(argsCall, checks, "call-arguments");

        SourceFile comparisonLoop = ParseFixture(OracleFixtures[117]);
        var comparisonWhile = (WhileStatement)comparisonLoop.Statements!.Nodes![0];
        checks.Equal(Kind.WhileStatement, comparisonWhile.Kind, "comparison loop kind");
        checks.Equal(Kind.BinaryExpression, comparisonWhile.Expression!.Kind, "comparison loop condition kind");
        checks.Equal(Kind.LessThanToken, ((BinaryExpression)comparisonWhile.Expression).OperatorToken!.Kind, "comparison loop operator");
        CheckTree(comparisonLoop, checks, "comparison-loop");

        SourceFile awaitExpression = ParseFixture(OracleFixtures[118]);
        var awaitNode = (AwaitExpression)((ExpressionStatement)awaitExpression.Statements!.Nodes![0]).Expression!;
        checks.Equal(Kind.AwaitExpression, awaitNode.Kind, "await expression kind");
        checks.Equal("value", ((Identifier)awaitNode.Expression!).Text, "await operand identifier");
        CheckTree(awaitExpression, checks, "await-expression");

        SourceFile memberCall = ParseFixture(OracleFixtures[119]);
        var memberCallNode = (CallExpression)((ExpressionStatement)memberCall.Statements!.Nodes![0]).Expression!;
        var memberAccess = (PropertyAccessExpression)memberCallNode.Expression!;
        checks.Equal(Kind.PropertyAccessExpression, memberAccess.Kind, "member call callee kind");
        checks.Equal("method", ((Identifier)memberAccess.Name!).Text, "member call property name");
        checks.Equal(1, memberCallNode.Arguments!.Nodes!.Length, "member call argument count");
        CheckTree(memberCall, checks, "member-call");

        SourceFile arrayLiteral = ParseFixture(OracleFixtures[120]);
        var arrayNode = (ArrayLiteralExpression)((ExpressionStatement)arrayLiteral.Statements!.Nodes![0]).Expression!;
        checks.Equal(Kind.ArrayLiteralExpression, arrayNode.Kind, "array literal kind");
        checks.Equal(3, arrayNode.Elements!.Nodes!.Length, "array literal element count");
        CheckTree(arrayLiteral, checks, "array-literal");

        SourceFile parenthesized = ParseFixture(OracleFixtures[121]);
        var product = (BinaryExpression)((ExpressionStatement)parenthesized.Statements!.Nodes![0]).Expression!;
        checks.Equal(Kind.AsteriskToken, product.OperatorToken!.Kind, "parenthesized outer operator");
        checks.Equal(Kind.ParenthesizedExpression, product.Left!.Kind, "parenthesized left operand kind");
        CheckTree(parenthesized, checks, "parenthesized-expression");

        SourceFile typeArgumentsCall = ParseFixture(OracleFixtures[122]);
        var genericCall = (CallExpression)((ExpressionStatement)typeArgumentsCall.Statements!.Nodes![0]).Expression!;
        checks.Equal(1, genericCall.TypeArguments!.Nodes!.Length, "call type argument count");
        checks.Equal(Kind.StringKeyword, genericCall.TypeArguments.Nodes[0].Kind, "call type argument kind");
        CheckTree(typeArgumentsCall, checks, "type-arguments-call");

        SourceFile newExpression = ParseFixture(OracleFixtures[123]);
        var newCall = (NewExpression)((ExpressionStatement)newExpression.Statements!.Nodes![0]).Expression!;
        checks.Equal(Kind.NewExpression, newCall.Kind, "new expression kind");
        checks.Equal("Foo", ((Identifier)newCall.Expression!).Text, "new expression constructor");
        checks.Null(newCall.Arguments!.Nodes, "new expression empty arguments nil slice");
        CheckTree(newExpression, checks, "new-expression");
    }

    private static void VerifyDiagnostics(Checks checks)
    {
        SourceFile missingSemicolon = ParseFixture(OracleFixtures[52]);
        Diagnostic[] missingDiagnostics = missingSemicolon.Diagnostics()!;
        checks.Equal(1, missingDiagnostics.Length, "missing semicolon diagnostic count");
        checks.Equal(1005, missingDiagnostics[0].Code(), "missing semicolon diagnostic code");
        checks.Equal(new TextRange(2, 3), missingDiagnostics[0].Loc(), "missing semicolon diagnostic range");
        checks.Same(missingSemicolon, missingDiagnostics[0].File(), "missing semicolon diagnostic file");
        checks.True(
            (missingSemicolon.Statements!.Nodes![0].Flags & NodeFlags.ThisNodeHasError) != 0,
            "missing semicolon marks first statement with error");
        CheckTree(missingSemicolon, checks, "missing-semicolon");

        SourceFile identifierMissing = ParseFixture(OracleFixtures[53]);
        checks.True(identifierMissing.Diagnostics() is { Length: 1 }, "identifier missing semicolon diagnostic count");
        checks.Same(identifierMissing, identifierMissing.Diagnostics()![0].File(), "identifier diagnostic file");

        SourceFile scannerError = ParseFixture(OracleFixtures[54]);
        checks.True(scannerError.Diagnostics() is { Length: 1 }, "scanner error diagnostic count");
        checks.Same(scannerError, scannerError.Diagnostics()![0].File(), "scanner error diagnostic file");

        SourceFile invalidReference = ParseFixture(OracleFixtures[55]);
        Diagnostic[] referenceDiagnostics = invalidReference.Diagnostics()!;
        checks.Equal(1, referenceDiagnostics.Length, "invalid reference diagnostic count");
        checks.Equal(1084, referenceDiagnostics[0].Code(), "invalid reference diagnostic code");
        checks.Same(invalidReference, referenceDiagnostics[0].File(), "invalid reference diagnostic file");

        SourceFile invalidResolution = ParseFixture(OracleFixtures[56]);
        Diagnostic[] resolutionDiagnostics = invalidResolution.Diagnostics()!;
        checks.Equal(1, resolutionDiagnostics.Length, "invalid resolution diagnostic count");
        checks.Equal(1453, resolutionDiagnostics[0].Code(), "invalid resolution diagnostic code");
        checks.Same(invalidResolution, resolutionDiagnostics[0].File(), "invalid resolution diagnostic file");

        SourceFile typePredicate = ParseFixture(OracleFixtures[57]);
        Diagnostic[] predicateDiagnostics = typePredicate.Diagnostics()!;
        checks.Equal(1, predicateDiagnostics.Length, "type predicate diagnostic count");
        checks.Equal(1228, predicateDiagnostics[0].Code(), "type predicate diagnostic code");
        checks.Equal(new TextRange(0, 3), predicateDiagnostics[0].Loc(), "type predicate diagnostic range");
    }

    private static void VerifyDeclarationsAndArrowBodies(Checks checks)
    {
        SourceFile function = ParseNamed("function-declaration");
        var declaration = (FunctionDeclaration)function.Statements!.Nodes![0];
        checks.Equal(1, function.Statements.Nodes.Length, "function declaration statement count");
        checks.Equal(Kind.FunctionDeclaration, declaration.Kind, "function declaration kind");
        checks.Equal("f", ((Identifier)declaration.Name!).Text, "function declaration name");
        checks.Equal(Kind.Block, declaration.Body!.Kind, "function declaration body kind");
        checks.Equal(new TextRange(0, 15), declaration.Loc, "function declaration range");
        checks.Null(declaration.Modifiers, "plain function declaration has no modifiers");
        checks.Same(declaration, declaration.Name!.Parent, "function name parent");
        checks.Same(declaration, declaration.Body.Parent, "function body parent");
        CheckTree(function, checks, "function-declaration");

        SourceFile returningFunction = ParseNamed("function-return-add");
        var addDeclaration = (FunctionDeclaration)returningFunction.Statements!.Nodes![0];
        checks.Equal(2, addDeclaration.Parameters!.Nodes!.Length, "typed function parameter count");
        checks.Equal(Kind.NumberKeyword, addDeclaration.Type!.Kind, "typed function return type kind");
        var addBody = (Block)addDeclaration.Body!;
        var addReturn = (ReturnStatement)addBody.Statements!.Nodes![0];
        checks.Equal(Kind.BinaryExpression, addReturn.Expression!.Kind, "function body return expression kind");
        CheckTree(returningFunction, checks, "function-return-add");

        SourceFile exportedFunction = ParseNamed("function-export");
        var exportDeclaration = (FunctionDeclaration)exportedFunction.Statements!.Nodes![0];
        checks.Equal(Kind.ExportKeyword, exportDeclaration.Modifiers!.Nodes![0].Kind, "export function modifier");
        checks.True(
            exportedFunction.ExternalModuleIndicator is not null
            || (exportDeclaration.Flags & NodeFlags.ExportContext) != 0,
            "export function marks module or export context");
        CheckTree(exportedFunction, checks, "function-export");

        SourceFile ambientFunction = ParseNamed("function-declare");
        var declareDeclaration = (FunctionDeclaration)ambientFunction.Statements!.Nodes![0];
        checks.True((declareDeclaration.Flags & NodeFlags.Ambient) != 0, "declare function ambient flag");
        checks.True(
            (declareDeclaration.Modifiers!.Nodes![0].Flags & NodeFlags.Ambient) != 0,
            "declare function modifier ambient flag");
        checks.Null(declareDeclaration.Body, "declare function has no body");
        CheckTree(ambientFunction, checks, "function-declare");

        SourceFile nestedFunction = ParseNamed("function-nested");
        var outerBody = (Block)((FunctionDeclaration)nestedFunction.Statements!.Nodes![0]).Body!;
        checks.Equal(Kind.FunctionDeclaration, outerBody.Statements!.Nodes![0].Kind, "nested function declaration kind");
        checks.Equal(Kind.ReturnStatement, outerBody.Statements.Nodes![1].Kind, "nested function return kind");
        CheckTree(nestedFunction, checks, "function-nested");

        SourceFile arrowVariable = ParseNamed("arrow-block-variable");
        var arrowStatement = (VariableStatement)arrowVariable.Statements!.Nodes![0];
        var arrowDeclaration = (VariableDeclaration)((VariableDeclarationList)arrowStatement.DeclarationList!).Declarations!.Nodes![0];
        var arrow = (ArrowFunction)arrowDeclaration.Initializer!;
        checks.Equal(Kind.ArrowFunction, arrow.Kind, "arrow block initializer kind");
        checks.Equal(Kind.Block, arrow.Body!.Kind, "arrow block body kind");
        var arrowBody = (Block)arrow.Body;
        checks.Equal(1, arrowBody.Statements!.Nodes!.Length, "arrow block statement count");
        checks.Equal(Kind.ReturnStatement, arrowBody.Statements.Nodes[0].Kind, "arrow block return kind");
        checkArrowNoDirectThrow(arrow, arrowVariable, "arrow-block-variable");

        SourceFile arrowExpression = ParseNamed("arrow-block-expression");
        var expressionStatement = (ExpressionStatement)arrowExpression.Statements!.Nodes![0];
        var expressionArrow = (ArrowFunction)expressionStatement.Expression!;
        checks.Equal(Kind.Block, expressionArrow.Body!.Kind, "arrow expression block body kind");
        checks.Null(((Block)expressionArrow.Body).Statements!.Nodes, "empty arrow block statements nil slice");
        checkArrowNoDirectThrow(expressionArrow, arrowExpression, "arrow-block-expression");

        SourceFile exportedArrow = ParseNamed("arrow-block-export");
        var exportedArrowStatement = (VariableStatement)exportedArrow.Statements!.Nodes![0];
        var exportedArrowDeclaration = (VariableDeclaration)((VariableDeclarationList)exportedArrowStatement.DeclarationList!).Declarations!.Nodes![0];
        checks.Equal(Kind.Block, ((ArrowFunction)exportedArrowDeclaration.Initializer!).Body!.Kind, "exported arrow block body kind");
        CheckTree(exportedArrow, checks, "arrow-block-export");

        SourceFile interfaceFile = ParseNamed("interface-declaration");
        var interfaceDeclaration = (InterfaceDeclaration)interfaceFile.Statements!.Nodes![0];
        checks.Equal(Kind.InterfaceDeclaration, interfaceDeclaration.Kind, "interface declaration kind");
        checks.Equal("I", ((Identifier)interfaceDeclaration.Name!).Text, "interface declaration name");
        checks.Null(interfaceDeclaration.Members!.Nodes, "empty interface member nil slice");
        checks.Null(interfaceDeclaration.Modifiers, "plain interface has no modifiers");
        CheckTree(interfaceFile, checks, "interface-declaration");

        SourceFile exportInterface = ParseNamed("interface-export");
        var exportedInterface = (InterfaceDeclaration)exportInterface.Statements!.Nodes![0];
        checks.Equal(Kind.ExportKeyword, exportedInterface.Modifiers!.Nodes![0].Kind, "export interface modifier");
        checks.Equal(1, exportedInterface.Members!.Nodes!.Length, "export interface member count");
        CheckTree(exportInterface, checks, "interface-export");

        SourceFile ambientInterface = ParseNamed("interface-declare");
        var declareInterface = (InterfaceDeclaration)ambientInterface.Statements!.Nodes![0];
        checks.True((declareInterface.Flags & NodeFlags.Ambient) != 0, "declare interface ambient flag");
        CheckTree(ambientInterface, checks, "interface-declare");

        SourceFile aliasFile = ParseNamed("type-alias-declaration");
        var alias = (TypeAliasDeclaration)aliasFile.Statements!.Nodes![0];
        checks.Equal(Kind.TypeAliasDeclaration, alias.Kind, "type alias declaration kind");
        checks.Equal("T", ((Identifier)alias.Name!).Text, "type alias declaration name");
        checks.Equal(Kind.NumberKeyword, alias.Type!.Kind, "type alias type kind");
        checks.Null(alias.Modifiers, "plain type alias has no modifiers");
        CheckTree(aliasFile, checks, "type-alias-declaration");

        SourceFile exportAlias = ParseNamed("type-alias-export");
        var exportedAlias = (TypeAliasDeclaration)exportAlias.Statements!.Nodes![0];
        checks.Equal(Kind.ExportKeyword, exportedAlias.Modifiers!.Nodes![0].Kind, "export type alias modifier");
        checks.Equal(Kind.UnionType, exportedAlias.Type!.Kind, "export type alias union type");
        CheckTree(exportAlias, checks, "type-alias-export");

        SourceFile ambientAlias = ParseNamed("type-alias-declare");
        var declareAlias = (TypeAliasDeclaration)ambientAlias.Statements!.Nodes![0];
        checks.True((declareAlias.Flags & NodeFlags.Ambient) != 0, "declare type alias ambient flag");
        CheckTree(ambientAlias, checks, "type-alias-declare");

        void checkArrowNoDirectThrow(ArrowFunction arrowNode, SourceFile file, string label)
        {
            checks.Equal(Kind.Block, arrowNode.Body!.Kind, label + " body parsed without delegate fallback");
            CheckTree(file, checks, label);
        }
    }

    private static void VerifyIntegratedStatements(Checks checks)
    {
        SourceFile blockFile = ParseNamed("block-statement");
        var block = (Block)blockFile.Statements!.Nodes![0];
        checks.Equal(Kind.Block, block.Kind, "block statement kind");
        checks.Equal(new TextRange(0, 2), block.Loc, "block statement range");
        checks.True(!block.MultiLine, "single-line block flag");
        checks.Null(block.Statements!.Nodes, "empty block statements nil slice");
        CheckTree(blockFile, checks, "block-statement");

        SourceFile nestedBlockFile = ParseNamed("block-statements");
        var nestedBlock = (Block)nestedBlockFile.Statements!.Nodes![0];
        checks.Equal(2, nestedBlock.Statements!.Nodes!.Length, "block statement count");
        checks.Equal(Kind.VariableStatement, nestedBlock.Statements.Nodes[0].Kind, "block variable statement kind");
        checks.Equal(Kind.ExpressionStatement, nestedBlock.Statements.Nodes[1].Kind, "block expression statement kind");
        checks.Equal(Kind.BinaryExpression, ((ExpressionStatement)nestedBlock.Statements.Nodes[1]).Expression!.Kind, "block expression kind");
        CheckTree(nestedBlockFile, checks, "block-statements");

        SourceFile ifFile = ParseNamed("if-statement");
        var ifStatement = (IfStatement)ifFile.Statements!.Nodes![0];
        checks.Equal(Kind.IfStatement, ifStatement.Kind, "if statement kind");
        checks.Equal(Kind.NumericLiteral, ifStatement.Expression!.Kind, "if condition kind");
        checks.Equal(Kind.EmptyStatement, ifStatement.ThenStatement!.Kind, "if then statement kind");
        checks.Null(ifStatement.ElseStatement, "if statement without else");
        checks.Equal(new TextRange(0, 7), ifStatement.Loc, "if statement range");
        CheckTree(ifFile, checks, "if-statement");

        SourceFile ifElseFile = ParseNamed("if-else");
        var ifElse = (IfStatement)ifElseFile.Statements!.Nodes![0];
        checks.Equal(Kind.ExpressionStatement, ifElse.ThenStatement!.Kind, "if else then statement kind");
        checks.Equal(Kind.CallExpression, ((ExpressionStatement)ifElse.ThenStatement).Expression!.Kind, "if else then expression kind");
        checks.Equal(Kind.ExpressionStatement, ifElse.ElseStatement!.Kind, "if else else statement kind");
        checks.Equal(Kind.CallExpression, ((ExpressionStatement)ifElse.ElseStatement).Expression!.Kind, "if else else expression kind");
        CheckTree(ifElseFile, checks, "if-else");

        SourceFile chainFile = ParseNamed("if-else-if");
        var firstIf = (IfStatement)chainFile.Statements!.Nodes![0];
        var secondIf = (IfStatement)firstIf.ElseStatement!;
        checks.Equal(Kind.IfStatement, secondIf.Kind, "else-if nested statement kind");
        checks.Equal(Kind.EmptyStatement, secondIf.ElseStatement!.Kind, "else-if final else kind");
        CheckTree(chainFile, checks, "if-else-if");

        SourceFile emptyReturnFile = ParseNamed("return-empty-in-function");
        var emptyReturnBody = (Block)((FunctionDeclaration)emptyReturnFile.Statements!.Nodes![0]).Body!;
        var emptyReturn = (ReturnStatement)emptyReturnBody.Statements!.Nodes![0];
        checks.Equal(Kind.ReturnStatement, emptyReturn.Kind, "empty return statement kind");
        checks.Null(emptyReturn.Expression, "empty return has no expression");
        CheckTree(emptyReturnFile, checks, "return-empty-in-function");

        SourceFile asiReturnFile = ParseNamed("return-asi");
        var asiReturnBody = (Block)((FunctionDeclaration)asiReturnFile.Statements!.Nodes![0]).Body!;
        checks.Equal(2, asiReturnBody.Statements!.Nodes!.Length, "return asi splits following statement");
        checks.Null(((ReturnStatement)asiReturnBody.Statements.Nodes[0]).Expression, "return asi expression absent");
        checks.Equal(Kind.ExpressionStatement, asiReturnBody.Statements.Nodes[1].Kind, "return asi next statement kind");
        CheckTree(asiReturnFile, checks, "return-asi");

        SourceFile tryCatchFile = ParseNamed("try-catch");
        var tryCatch = (TryStatement)tryCatchFile.Statements!.Nodes![0];
        checks.Equal(Kind.TryStatement, tryCatch.Kind, "try catch statement kind");
        checks.Equal(Kind.Block, tryCatch.TryBlock!.Kind, "try catch try block kind");
        var catchClause = (CatchClause)tryCatch.CatchClause!;
        checks.Equal(Kind.CatchClause, catchClause.Kind, "catch clause kind");
        checks.Equal("e", ((Identifier)((VariableDeclaration)catchClause.VariableDeclaration!).Name!).Text, "catch binding name");
        checks.Equal(Kind.ThrowStatement, ((Block)tryCatch.TryBlock).Statements!.Nodes![0].Kind, "try block throw kind");
        checks.Equal(Kind.ExpressionStatement, ((Block)catchClause.Block!).Statements!.Nodes![0].Kind, "catch block statement kind");
        checks.Null(tryCatch.FinallyBlock, "try catch has no finally block");
        CheckTree(tryCatchFile, checks, "try-catch");

        SourceFile tryFinallyFile = ParseNamed("try-finally");
        var tryFinally = (TryStatement)tryFinallyFile.Statements!.Nodes![0];
        checks.Null(tryFinally.CatchClause, "try finally has no catch clause");
        checks.Equal(Kind.Block, tryFinally.FinallyBlock!.Kind, "try finally block kind");
        CheckTree(tryFinallyFile, checks, "try-finally");

        SourceFile fullTryFile = ParseNamed("try-catch-finally");
        var fullTry = (TryStatement)fullTryFile.Statements!.Nodes![0];
        checks.True(fullTry.CatchClause is not null, "try catch finally has catch clause");
        checks.Null(((CatchClause)fullTry.CatchClause!).VariableDeclaration, "optional catch binding declaration");
        checks.True(fullTry.FinallyBlock is not null, "try catch finally has finally block");
        CheckTree(fullTryFile, checks, "try-catch-finally");

        SourceFile throwFile = ParseNamed("throw-statement");
        var throwStatement = (ThrowStatement)throwFile.Statements!.Nodes![0];
        checks.Equal("error", ((Identifier)throwStatement.Expression!).Text, "throw expression name");
        CheckTree(throwFile, checks, "throw-statement");

        SourceFile throwAsiFile = ParseNamed("throw-asi");
        var throwAsi = (ThrowStatement)throwAsiFile.Statements!.Nodes![0];
        checks.Equal(Kind.Identifier, throwAsi.Expression!.Kind, "throw asi creates missing identifier");
        checks.Equal(string.Empty, ((Identifier)throwAsi.Expression).Text, "throw asi missing identifier text");
        checks.Equal(2, throwAsiFile.Statements.Nodes!.Length, "throw asi retains following statement");
        CheckTree(throwAsiFile, checks, "throw-asi");

        SourceFile switchFile = ParseNamed("switch-statement");
        var switchStatement = (SwitchStatement)switchFile.Statements!.Nodes![0];
        checks.Equal("x", ((Identifier)switchStatement.Expression!).Text, "switch expression name");
        var caseBlock = (CaseBlock)switchStatement.CaseBlock!;
        checks.Equal(2, caseBlock.Clauses!.Nodes!.Length, "switch clause count");
        var caseClause = (CaseClause)caseBlock.Clauses.Nodes[0];
        checks.Equal(Kind.CaseClause, caseClause.Kind, "switch case clause kind");
        checks.Equal(Kind.BreakStatement, caseClause.Statements!.Nodes![0].Kind, "case clause statement kind");
        checks.Equal(Kind.DefaultClause, caseBlock.Clauses.Nodes[1].Kind, "switch default clause kind");
        CheckTree(switchFile, checks, "switch-statement");

        SourceFile emptySwitchFile = ParseNamed("switch-empty");
        var emptySwitch = (SwitchStatement)emptySwitchFile.Statements!.Nodes![0];
        checks.Null(((CaseBlock)emptySwitch.CaseBlock!).Clauses!.Nodes, "empty switch clauses nil slice");
        CheckTree(emptySwitchFile, checks, "switch-empty");

        SourceFile withFile = ParseNamed("with-statement");
        var withStatement = (WithStatement)withFile.Statements!.Nodes![0];
        checks.Equal("obj", ((Identifier)withStatement.Expression!).Text, "with expression name");
        checks.Equal(Kind.ExpressionStatement, withStatement.Statement!.Kind, "with embedded statement kind");
        checks.Equal("statement", ((Identifier)((ExpressionStatement)withStatement.Statement).Expression!).Text, "with embedded expression name");
        CheckTree(withFile, checks, "with-statement");

        SourceFile debuggerFile = ParseNamed("debugger-statement");
        checks.Equal(Kind.DebuggerStatement, debuggerFile.Statements!.Nodes![0].Kind, "debugger statement kind");
        CheckTree(debuggerFile, checks, "debugger-statement");

        SourceFile breakFile = ParseNamed("break-statement");
        var breakLoop = (WhileStatement)breakFile.Statements!.Nodes![0];
        var breakStatement = (BreakStatement)((Block)breakLoop.Statement!).Statements!.Nodes![0];
        checks.Null(breakStatement.Label, "unlabeled break has no label");
        CheckTree(breakFile, checks, "break-statement");

        SourceFile continueFile = ParseNamed("continue-statement");
        var continueLoop = (ForStatement)continueFile.Statements!.Nodes![0];
        var continueStatement = (ContinueStatement)((Block)continueLoop.Statement!).Statements!.Nodes![0];
        checks.Null(continueStatement.Label, "unlabeled continue has no label");
        CheckTree(continueFile, checks, "continue-statement");

        SourceFile labeledFile = ParseNamed("labeled-break");
        var labeled = (LabeledStatement)labeledFile.Statements!.Nodes![0];
        checks.Equal("outer", ((Identifier)labeled.Label!).Text, "labeled statement label");
        var labeledWhile = (WhileStatement)labeled.Statement!;
        var labeledBreak = (BreakStatement)((Block)labeledWhile.Statement!).Statements!.Nodes![0];
        checks.Equal("outer", ((Identifier)labeledBreak.Label!).Text, "labeled break target");
        CheckTree(labeledFile, checks, "labeled-break");

        SourceFile nestedFile = ParseNamed("nested-statements");
        var nestedBody = (Block)((FunctionDeclaration)nestedFile.Statements!.Nodes![0]).Body!;
        var bodyIf = (IfStatement)nestedBody.Statements!.Nodes![0];
        checks.Equal(Kind.ReturnStatement, ((Block)bodyIf.ThenStatement!).Statements!.Nodes![0].Kind, "nested if then return kind");
        checks.Equal(Kind.ReturnStatement, ((Block)bodyIf.ElseStatement!).Statements!.Nodes![0].Kind, "nested if else return kind");
        CheckTree(nestedFile, checks, "nested-statements");

        SourceFile arrowIfFile = ParseNamed("arrow-block-if");
        var arrowVar = (VariableStatement)arrowIfFile.Statements!.Nodes![0];
        var arrowInit = (VariableDeclaration)((VariableDeclarationList)arrowVar.DeclarationList!).Declarations!.Nodes![0];
        var arrowBody = (Block)((ArrowFunction)arrowInit.Initializer!).Body!;
        checks.Equal(Kind.IfStatement, arrowBody.Statements!.Nodes![0].Kind, "arrow block if statement kind");
        checks.Equal(Kind.ReturnStatement, arrowBody.Statements.Nodes![1].Kind, "arrow block trailing return kind");
        CheckTree(arrowIfFile, checks, "arrow-block-if");
    }

    private static void VerifyClassesModulesAndExports(Checks checks)
    {
        SourceFile classFile = ParseNamed("class-declaration");
        var classDeclaration = (ClassDeclaration)classFile.Statements!.Nodes![0];
        checks.Equal(Kind.ClassDeclaration, classDeclaration.Kind, "class declaration kind");
        checks.Equal("C", ((Identifier)classDeclaration.Name!).Text, "class declaration name");
        checks.Null(classDeclaration.Members!.Nodes, "empty class members nil slice");
        checks.Null(classDeclaration.Modifiers, "plain class has no modifiers");
        checks.Equal(new TextRange(0, 10), classDeclaration.Loc, "class declaration range");
        CheckTree(classFile, checks, "class-declaration");

        SourceFile exportedClassFile = ParseNamed("class-export");
        var exportedClass = (ClassDeclaration)exportedClassFile.Statements!.Nodes![0];
        checks.Equal(Kind.ExportKeyword, exportedClass.Modifiers!.Nodes![0].Kind, "export class modifier");
        checks.True(exportedClassFile.ExternalModuleIndicator is not null, "export class external module indicator");
        CheckTree(exportedClassFile, checks, "class-export");

        SourceFile ambientClassFile = ParseNamed("class-declare");
        var ambientClass = (ClassDeclaration)ambientClassFile.Statements!.Nodes![0];
        checks.True((ambientClass.Flags & NodeFlags.Ambient) != 0, "declare class ambient flag");
        checks.True((ambientClass.Modifiers!.Nodes![0].Flags & NodeFlags.Ambient) != 0, "declare class modifier ambient flag");
        checks.Equal(2, ambientClass.Members!.Nodes!.Length, "declare class member count");
        var classProperty = (PropertyDeclaration)ambientClass.Members.Nodes[0];
        checks.Equal("x", ((Identifier)classProperty.Name!).Text, "declare class property name");
        checks.Equal(Kind.NumberKeyword, classProperty.Type!.Kind, "declare class property type");
        var classMethod = (MethodDeclaration)ambientClass.Members.Nodes[1];
        checks.Equal("m", ((Identifier)classMethod.Name!).Text, "declare class method name");
        checks.Null(classMethod.Body, "declare class method has no body");
        CheckTree(ambientClassFile, checks, "class-declare");

        SourceFile heritageClassFile = ParseNamed("class-extends-implements");
        var heritageClass = (ClassDeclaration)heritageClassFile.Statements!.Nodes![0];
        checks.Equal(2, heritageClass.HeritageClauses!.Nodes!.Length, "class heritage clause count");
        checks.Equal(Kind.ExtendsKeyword, ((HeritageClause)heritageClass.HeritageClauses.Nodes[0]).Token, "class extends clause token");
        var implementsClause = (HeritageClause)heritageClass.HeritageClauses.Nodes[1];
        checks.Equal(Kind.ImplementsKeyword, implementsClause.Token, "class implements clause token");
        checks.Equal(2, implementsClause.Types!.Nodes!.Length, "class implements type count");
        checks.Equal(Kind.Constructor, heritageClass.Members!.Nodes![0].Kind, "class constructor kind");
        var constructorDeclaration = (ConstructorDeclaration)heritageClass.Members.Nodes[0];
        checks.Equal(Kind.Block, constructorDeclaration.Body!.Kind, "class constructor body kind");
        checks.Equal(Kind.MethodDeclaration, heritageClass.Members.Nodes[1].Kind, "class method kind");
        CheckTree(heritageClassFile, checks, "class-extends-implements");

        SourceFile propertyClassFile = ParseNamed("class-property-initializer");
        var propertyClass = (ClassDeclaration)propertyClassFile.Statements!.Nodes![0];
        var firstProperty = (PropertyDeclaration)propertyClass.Members!.Nodes![0];
        var staticProperty = (PropertyDeclaration)propertyClass.Members.Nodes[1];
        checks.Equal(Kind.NumericLiteral, firstProperty.Initializer!.Kind, "class property initializer kind");
        checks.Equal(Kind.StaticKeyword, staticProperty.Modifiers!.Nodes![0].Kind, "class static modifier kind");
        checks.Equal(Kind.StringKeyword, staticProperty.Type!.Kind, "class static property type kind");
        checks.Equal(Kind.StringLiteral, staticProperty.Initializer!.Kind, "class static property initializer kind");
        CheckTree(propertyClassFile, checks, "class-property-initializer");

        SourceFile accessorClassFile = ParseNamed("class-accessors");
        var accessorClass = (ClassDeclaration)accessorClassFile.Statements!.Nodes![0];
        checks.Equal(Kind.GetAccessor, accessorClass.Members!.Nodes![0].Kind, "class get accessor kind");
        checks.Equal(Kind.SetAccessor, accessorClass.Members.Nodes[1].Kind, "class set accessor kind");
        checks.Equal(Kind.Block, ((GetAccessorDeclaration)accessorClass.Members.Nodes[0]).Body!.Kind, "class get accessor body kind");
        CheckTree(accessorClassFile, checks, "class-accessors");

        SourceFile staticBlockFile = ParseNamed("class-static-block");
        var staticBlockClass = (ClassDeclaration)staticBlockFile.Statements!.Nodes![0];
        var staticBlock = (ClassStaticBlockDeclaration)staticBlockClass.Members!.Nodes![0];
        var staticBlockBody = (Block)staticBlock.Body!;
        checks.Equal(Kind.ClassStaticBlockDeclaration, staticBlock.Kind, "class static block kind");
        checks.Equal(Kind.VariableStatement, staticBlockBody.Statements!.Nodes![0].Kind, "class static block statement kind");
        CheckTree(staticBlockFile, checks, "class-static-block");

        SourceFile semicolonClassFile = ParseNamed("class-semicolon-element");
        var semicolonClass = (ClassDeclaration)semicolonClassFile.Statements!.Nodes![0];
        checks.Equal(2, semicolonClass.Members!.Nodes!.Length, "class semicolon element member count");
        checks.Equal(Kind.SemicolonClassElement, semicolonClass.Members.Nodes[0].Kind, "class semicolon element kind");
        checks.Equal(Kind.PropertyDeclaration, semicolonClass.Members.Nodes[1].Kind, "class member after semicolon kind");
        CheckTree(semicolonClassFile, checks, "class-semicolon-element");

        SourceFile privateClassFile = ParseNamed("class-private-members");
        var privateClass = (ClassDeclaration)privateClassFile.Statements!.Nodes![0];
        checks.Equal("#x", ((PrivateIdentifier)((PropertyDeclaration)privateClass.Members!.Nodes![0]).Name!).Text, "class private property name");
        checks.Equal("#y", ((PrivateIdentifier)((GetAccessorDeclaration)privateClass.Members.Nodes[1]).Name!).Text, "class private accessor name");
        CheckTree(privateClassFile, checks, "class-private-members");

        SourceFile enumFile = ParseNamed("enum-declaration");
        var enumDeclaration = (EnumDeclaration)enumFile.Statements!.Nodes![0];
        checks.Equal(Kind.EnumDeclaration, enumDeclaration.Kind, "enum declaration kind");
        checks.Equal("E", ((Identifier)enumDeclaration.Name!).Text, "enum declaration name");
        checks.Null(enumDeclaration.Members!.Nodes, "empty enum members nil slice");
        CheckTree(enumFile, checks, "enum-declaration");

        SourceFile enumMembersFile = ParseNamed("enum-members");
        var enumMembers = (EnumDeclaration)enumMembersFile.Statements!.Nodes![0];
        checks.Equal(3, enumMembers.Members!.Nodes!.Length, "enum member count");
        var firstMember = (EnumMember)enumMembers.Members.Nodes[0];
        var secondMember = (EnumMember)enumMembers.Members.Nodes[1];
        var thirdMember = (EnumMember)enumMembers.Members.Nodes[2];
        checks.Equal("A", ((Identifier)firstMember.Name!).Text, "first enum member name");
        checks.Null(firstMember.Initializer, "first enum member initializer");
        checks.Equal(Kind.NumericLiteral, secondMember.Initializer!.Kind, "second enum member initializer kind");
        checks.Equal(Kind.StringLiteral, thirdMember.Initializer!.Kind, "third enum member initializer kind");
        CheckTree(enumMembersFile, checks, "enum-members");

        SourceFile constEnumFile = ParseNamed("const-enum");
        var constEnum = (EnumDeclaration)constEnumFile.Statements!.Nodes![0];
        checks.Equal(Kind.ConstKeyword, constEnum.Modifiers!.Nodes![0].Kind, "const enum modifier");
        CheckTree(constEnumFile, checks, "const-enum");

        SourceFile exportedEnumFile = ParseNamed("export-enum");
        var exportedEnum = (EnumDeclaration)exportedEnumFile.Statements!.Nodes![0];
        checks.Equal(Kind.ExportKeyword, exportedEnum.Modifiers!.Nodes![0].Kind, "export enum modifier");

        SourceFile ambientEnumFile = ParseNamed("declare-enum");
        var ambientEnum = (EnumDeclaration)ambientEnumFile.Statements!.Nodes![0];
        checks.True((ambientEnum.Flags & NodeFlags.Ambient) != 0, "declare enum ambient flag");
        checks.True((ambientEnum.Modifiers!.Nodes![0].Flags & NodeFlags.Ambient) != 0, "declare enum modifier ambient flag");

        SourceFile moduleFile = ParseNamed("module-declaration");
        var moduleDeclaration = (ModuleDeclaration)moduleFile.Statements!.Nodes![0];
        checks.Equal(Kind.ModuleKeyword, moduleDeclaration.Keyword, "module declaration keyword");
        checks.Equal("M", ((Identifier)moduleDeclaration.Name!).Text, "module declaration name");
        var moduleBlock = (ModuleBlock)moduleDeclaration.Body!;
        checks.Equal(Kind.ModuleBlock, moduleBlock.Kind, "module declaration body kind");
        var moduleVariable = (VariableStatement)moduleBlock.Statements!.Nodes![0];
        checks.Equal(Kind.ExportKeyword, moduleVariable.Modifiers!.Nodes![0].Kind, "module exported variable modifier");
        CheckTree(moduleFile, checks, "module-declaration");

        SourceFile namespaceFile = ParseNamed("namespace-declaration");
        var namespaceDeclaration = (ModuleDeclaration)namespaceFile.Statements!.Nodes![0];
        checks.Equal(Kind.NamespaceKeyword, namespaceDeclaration.Keyword, "namespace declaration keyword");
        checks.Equal("N", ((Identifier)namespaceDeclaration.Name!).Text, "namespace declaration name");
        var namespaceBlock = (ModuleBlock)namespaceDeclaration.Body!;
        checks.Equal(Kind.InterfaceDeclaration, namespaceBlock.Statements!.Nodes![0].Kind, "namespace interface statement kind");
        checks.Equal(Kind.ExportKeyword, ((InterfaceDeclaration)namespaceBlock.Statements.Nodes[0]).Modifiers!.Nodes![0].Kind, "namespace exported interface modifier");
        CheckTree(namespaceFile, checks, "namespace-declaration");

        SourceFile dottedFile = ParseNamed("namespace-dotted");
        var outerNamespace = (ModuleDeclaration)dottedFile.Statements!.Nodes![0];
        checks.Equal("A", ((Identifier)outerNamespace.Name!).Text, "dotted namespace outer name");
        var nestedNamespace = (ModuleDeclaration)outerNamespace.Body!;
        checks.Equal(Kind.ModuleDeclaration, nestedNamespace.Kind, "dotted namespace nested declaration kind");
        checks.Equal("B", ((Identifier)nestedNamespace.Name!).Text, "dotted namespace nested name");
        checks.Equal(Kind.ExportKeyword, nestedNamespace.Modifiers!.Nodes![0].Kind, "dotted namespace synthetic export modifier");
        checks.True((nestedNamespace.Modifiers.Nodes[0].Flags & NodeFlags.Reparsed) != 0, "dotted namespace synthetic export reparse flag");
        checks.Equal(Kind.ModuleBlock, nestedNamespace.Body!.Kind, "dotted namespace inner body kind");
        CheckTree(dottedFile, checks, "namespace-dotted");

        SourceFile ambientNamespaceFile = ParseNamed("namespace-declare");
        var ambientNamespace = (ModuleDeclaration)ambientNamespaceFile.Statements!.Nodes![0];
        checks.True((ambientNamespace.Flags & NodeFlags.Ambient) != 0, "declare namespace ambient flag");
        var ambientFunction = (FunctionDeclaration)((ModuleBlock)ambientNamespace.Body!).Statements!.Nodes![0];
        checks.Null(ambientFunction.Body, "declare namespace function has no body");
        CheckTree(ambientNamespaceFile, checks, "namespace-declare");

        SourceFile globalFile = ParseNamed("global-augmentation");
        var globalDeclaration = (ModuleDeclaration)globalFile.Statements!.Nodes![0];
        checks.Equal(Kind.GlobalKeyword, globalDeclaration.Keyword, "global augmentation keyword");
        checks.Equal("global", ((Identifier)globalDeclaration.Name!).Text, "global augmentation name");
        checks.Equal(Kind.ModuleBlock, globalDeclaration.Body!.Kind, "global augmentation body kind");
        CheckTree(globalFile, checks, "global-augmentation");

        SourceFile ambientModuleFile = ParseNamed("ambient-module");
        var ambientModule = (ModuleDeclaration)ambientModuleFile.Statements!.Nodes![0];
        checks.Equal(Kind.StringLiteral, ambientModule.Name!.Kind, "ambient module string name kind");
        checks.Equal("mod", ((StringLiteral)ambientModule.Name).Text, "ambient module string name text");
        checks.Equal(Kind.ModuleBlock, ambientModule.Body!.Kind, "ambient module body kind");
        CheckTree(ambientModuleFile, checks, "ambient-module");

        SourceFile namespaceClassFile = ParseNamed("namespace-class");
        var namespaceClass = (ModuleDeclaration)namespaceClassFile.Statements!.Nodes![0];
        checks.Equal(Kind.ClassDeclaration, ((ModuleBlock)namespaceClass.Body!).Statements!.Nodes![0].Kind, "namespace class statement kind");
        CheckTree(namespaceClassFile, checks, "namespace-class");

        SourceFile defaultExportFile = ParseNamed("export-default");
        var defaultExport = (ExportAssignment)defaultExportFile.Statements!.Nodes![0];
        checks.True(!defaultExport.IsExportEquals, "export default assignment flag");
        checks.Equal(Kind.NumericLiteral, defaultExport.Expression!.Kind, "export default expression kind");
        CheckTree(defaultExportFile, checks, "export-default");

        SourceFile defaultIdentifierFile = ParseNamed("export-default-identifier");
        var defaultIdentifier = (ExportAssignment)defaultIdentifierFile.Statements!.Nodes![0];
        checks.True(!defaultIdentifier.IsExportEquals, "export default identifier assignment flag");
        checks.Equal("value", ((Identifier)defaultIdentifier.Expression!).Text, "export default identifier text");
        CheckTree(defaultIdentifierFile, checks, "export-default-identifier");

        SourceFile defaultClassFile = ParseNamed("export-default-class");
        var defaultClass = (ClassDeclaration)defaultClassFile.Statements!.Nodes![0];
        checks.Equal(2, defaultClass.Modifiers!.Nodes!.Length, "export default class modifier count");
        checks.Equal(Kind.DefaultKeyword, defaultClass.Modifiers.Nodes[1].Kind, "export default class modifier kind");
        checks.Equal("C", ((Identifier)defaultClass.Name!).Text, "export default class name");
        CheckTree(defaultClassFile, checks, "export-default-class");

        SourceFile anonymousDefaultClassFile = ParseNamed("export-default-class-anonymous");
        var anonymousDefaultClass = (ClassDeclaration)anonymousDefaultClassFile.Statements!.Nodes![0];
        checks.Null(anonymousDefaultClass.Name, "anonymous export default class name");
        CheckTree(anonymousDefaultClassFile, checks, "export-default-class-anonymous");

        SourceFile defaultFunctionFile = ParseNamed("export-default-function");
        var defaultFunction = (FunctionDeclaration)defaultFunctionFile.Statements!.Nodes![0];
        checks.Equal(2, defaultFunction.Modifiers!.Nodes!.Length, "export default function modifier count");
        checks.Equal(Kind.DefaultKeyword, defaultFunction.Modifiers.Nodes[1].Kind, "export default function modifier kind");
        checks.Equal("f", ((Identifier)defaultFunction.Name!).Text, "export default function name");
        CheckTree(defaultFunctionFile, checks, "export-default-function");

        SourceFile anonymousDefaultFunctionFile = ParseNamed("export-default-function-anonymous");
        var anonymousDefaultFunction = (FunctionDeclaration)anonymousDefaultFunctionFile.Statements!.Nodes![0];
        checks.Null(anonymousDefaultFunction.Name, "anonymous export default function name");
        CheckTree(anonymousDefaultFunctionFile, checks, "export-default-function-anonymous");

        SourceFile defaultInterfaceFile = ParseNamed("export-default-interface");
        var defaultInterface = (InterfaceDeclaration)defaultInterfaceFile.Statements!.Nodes![0];
        checks.Equal(2, defaultInterface.Modifiers!.Nodes!.Length, "export default interface modifier count");
        checks.Equal(Kind.DefaultKeyword, defaultInterface.Modifiers.Nodes[1].Kind, "export default interface modifier kind");
        CheckTree(defaultInterfaceFile, checks, "export-default-interface");

        SourceFile abstractDefaultClassFile = ParseNamed("export-default-abstract-class");
        var abstractDefaultClass = (ClassDeclaration)abstractDefaultClassFile.Statements!.Nodes![0];
        checks.Equal(3, abstractDefaultClass.Modifiers!.Nodes!.Length, "export default abstract class modifier count");
        checks.Equal(Kind.AbstractKeyword, abstractDefaultClass.Modifiers.Nodes[2].Kind, "export default abstract class modifier kind");
        CheckTree(abstractDefaultClassFile, checks, "export-default-abstract-class");

        SourceFile equalsExportFile = ParseNamed("export-equals");
        var equalsExport = (ExportAssignment)equalsExportFile.Statements!.Nodes![0];
        checks.True(equalsExport.IsExportEquals, "export equals assignment flag");
        checks.Equal("value", ((Identifier)equalsExport.Expression!).Text, "export equals expression text");
        CheckTree(equalsExportFile, checks, "export-equals");

        SourceFile importEqualsFile = ParseNamed("import-equals");
        var importEquals = (ImportEqualsDeclaration)importEqualsFile.Statements!.Nodes![0];
        checks.True(!importEquals.IsTypeOnly, "import equals type-only flag");
        checks.Equal("x", ((Identifier)importEquals.Name!).Text, "import equals binding name");
        var externalReference = (ExternalModuleReference)importEquals.ModuleReference!;
        checks.Equal(Kind.ExternalModuleReference, externalReference.Kind, "import equals external reference kind");
        checks.Equal("mod", ((StringLiteral)externalReference.Expression!).Text, "import equals module specifier");
        CheckTree(importEqualsFile, checks, "import-equals");

        SourceFile importEqualsEntityFile = ParseNamed("import-equals-entity");
        var importEqualsEntity = (ImportEqualsDeclaration)importEqualsEntityFile.Statements!.Nodes![0];
        checks.Equal(Kind.QualifiedName, importEqualsEntity.ModuleReference!.Kind, "import equals entity module reference kind");
        CheckTree(importEqualsEntityFile, checks, "import-equals-entity");

        SourceFile importEqualsTypeFile = ParseNamed("import-equals-type");
        var importEqualsType = (ImportEqualsDeclaration)importEqualsTypeFile.Statements!.Nodes![0];
        checks.True(importEqualsType.IsTypeOnly, "import type equals type-only flag");
        CheckTree(importEqualsTypeFile, checks, "import-equals-type");

        SourceFile computedBindingFile = ParseNamed("computed-binding");
        var computedVariable = (VariableStatement)computedBindingFile.Statements!.Nodes![0];
        var computedDeclaration = (VariableDeclaration)((VariableDeclarationList)computedVariable.DeclarationList!).Declarations!.Nodes![0];
        var computedPattern = (BindingPattern)computedDeclaration.Name!;
        var computedElement = (BindingElement)computedPattern.Elements!.Nodes![0];
        checks.Equal(Kind.ComputedPropertyName, computedElement.PropertyName!.Kind, "computed binding property name kind");
        checks.Equal("key", ((Identifier)((ComputedPropertyName)computedElement.PropertyName).Expression!).Text, "computed binding property expression");
        checks.Equal("value", ((Identifier)computedElement.Name!).Text, "computed binding local name");
        CheckTree(computedBindingFile, checks, "computed-binding");

        SourceFile forcedAwaitFile = ParseNamed("forced-await");
        var forcedAwaitExpression = (ExpressionStatement)forcedAwaitFile.Statements!.Nodes![0];
        checks.Equal(Kind.AwaitExpression, forcedAwaitExpression.Expression!.Kind, "forced module await expression kind");
        CheckTree(forcedAwaitFile, checks, "forced-await");

        SourceFile jsImportFile = ParseNamed("js-import");
        var jsImport = (ImportDeclaration)jsImportFile.Statements!.Nodes![0];
        checks.True((jsImport.Flags & NodeFlags.JavaScriptFile) != 0, "JavaScript import file flag");
        CheckTree(jsImportFile, checks, "js-import");

        checkDiagnosticsPresent(ParseNamed("function-missing-name"), "function-missing-name");
        checkDiagnosticsPresent(ParseNamed("type-alias-missing-type"), "type-alias-missing-type");
        checkDiagnosticsPresent(ParseNamed("interface-missing-brace"), "interface-missing-brace");
        checkDiagnosticsPresent(ParseNamed("enum-missing-name"), "enum-missing-name");
        checkDiagnosticsPresent(ParseNamed("enum-missing-brace"), "enum-missing-brace");
        checkDiagnosticsPresent(ParseNamed("class-missing-brace"), "class-missing-brace");
        checkDiagnosticsPresent(ParseNamed("namespace-missing-brace"), "namespace-missing-brace");

        SourceFile classMissingNameFile = ParseNamed("class-missing-name");
        var classMissingName = (ClassDeclaration)classMissingNameFile.Statements!.Nodes![0];
        checks.Null(classMissingName.Name, "anonymous class declaration has no name");
        CheckTree(classMissingNameFile, checks, "class-missing-name");

        SourceFile functionMissingBodyFile = ParseNamed("function-missing-body");
        var functionMissingBody = (FunctionDeclaration)functionMissingBodyFile.Statements!.Nodes![0];
        checks.Null(functionMissingBody.Body, "function declaration without body has null body");
        CheckTree(functionMissingBodyFile, checks, "function-missing-body");

        void checkDiagnosticsPresent(SourceFile file, string label)
        {
            Diagnostic[]? diagnostics = file.Diagnostics();
            checks.True(diagnostics is { Length: > 0 }, label + " records parse diagnostics");
            foreach (Diagnostic diagnostic in diagnostics!)
            {
                checks.Same(file, diagnostic.File(), label + " diagnostic attaches source file");
            }

            CheckTree(file, checks, label);
        }
    }

    private static void VerifyExplicitUnsupportedPaths(Checks checks)
    {
        checks.Throws<NotSupportedException>(
            () => Parser.ParseIsolatedEntityName("name"),
            "ParseIsolatedEntityName explicitly rejects unavailable entity-name slice");

        SourceFile defaultJson = Parser.ParseSourceFile(
            CreateOptions(OracleFixtures[18]),
            OracleFixtures[18].Text,
            CoreScriptKind.JSON);
        checks.Equal(new TextRange(0, 2), defaultJson.Loc, "empty JSON parses through production entry");
        checks.Null(defaultJson.Statements!.Nodes, "production JSON parse has nil statements");

        InvalidOperationException unknownKind = checks.Throws<InvalidOperationException>(
            () => Parser.ParseSourceFile(default, string.Empty, CoreScriptKind.Unknown),
            "unknown ScriptKind rejected");
        checks.Contains(unknownKind.Message, "ScriptKind must be specified when parsing source file", "unknown kind message");
    }

    private static void VerifyCombinedScenarios(Checks checks)
    {
        SourceFile moduleFile = ParseNamed("combined-ts-module-scenario");
        checks.Equal(6, moduleFile.Statements!.Nodes!.Length, "combined module scenario statement count");
        checks.Equal(Kind.ImportDeclaration, moduleFile.Statements.Nodes[0].Kind, "combined module import kind");
        var shape = (InterfaceDeclaration)moduleFile.Statements.Nodes[1];
        checks.Equal(2, shape.Members!.Nodes!.Length, "combined shape member count");
        checks.Equal(Kind.MethodSignature, shape.Members.Nodes[1].Kind, "combined shape method signature kind");
        var pairAlias = (TypeAliasDeclaration)moduleFile.Statements.Nodes[2];
        checks.Equal(Kind.UnionType, pairAlias.Type!.Kind, "combined pair alias union kind");
        var kindEnum = (EnumDeclaration)moduleFile.Statements.Nodes[3];
        checks.Equal(2, kindEnum.Members!.Nodes!.Length, "combined enum member count");
        var geometry = (ModuleDeclaration)moduleFile.Statements.Nodes[4];
        checks.Equal(Kind.NamespaceKeyword, geometry.Keyword, "combined geometry namespace keyword");
        var geometryBlock = (ModuleBlock)geometry.Body!;
        checks.Equal(3, geometryBlock.Statements!.Nodes!.Length, "combined geometry statement count");
        var point = (ClassDeclaration)geometryBlock.Statements.Nodes[0];
        checks.Equal(7, point.Members!.Nodes!.Length, "combined point member count");
        checks.Equal(Kind.PropertyDeclaration, point.Members.Nodes[0].Kind, "combined point private property kind");
        checks.Equal(Kind.Constructor, point.Members.Nodes[3].Kind, "combined point constructor kind");
        checks.Equal(Kind.GetAccessor, point.Members.Nodes[4].Kind, "combined point get accessor kind");
        checks.Equal(Kind.MethodDeclaration, point.Members.Nodes[5].Kind, "combined point method kind");
        checks.Equal(Kind.ClassStaticBlockDeclaration, point.Members.Nodes[6].Kind, "combined point static block kind");
        var moveBody = (Block)((MethodDeclaration)point.Members.Nodes[5]).Body!;
        checks.Equal(4, moveBody.Statements!.Nodes!.Length, "combined move statement count");
        checks.Equal(Kind.IfStatement, moveBody.Statements.Nodes[0].Kind, "combined move if kind");
        checks.Equal(Kind.TryStatement, moveBody.Statements.Nodes[1].Kind, "combined move try kind");
        checks.Equal(Kind.SwitchStatement, moveBody.Statements.Nodes[2].Kind, "combined move switch kind");
        checks.Equal(Kind.ReturnStatement, moveBody.Statements.Nodes[3].Kind, "combined move return kind");
        var defaultShape = (ClassDeclaration)moduleFile.Statements.Nodes[5];
        checks.Equal(2, defaultShape.Modifiers!.Nodes!.Length, "combined default class modifier count");
        checks.Equal(Kind.DefaultKeyword, defaultShape.Modifiers.Nodes[1].Kind, "combined default class modifier kind");
        checks.Equal(2, defaultShape.HeritageClauses!.Nodes!.Length, "combined default class heritage count");
        checks.Equal(3, defaultShape.Members!.Nodes!.Length, "combined default class member count");
        CheckTree(moduleFile, checks, "combined-ts-module-scenario");

        SourceFile expressionFile = ParseNamed("combined-expression-forms");
        checks.Equal(6, expressionFile.Statements!.Nodes!.Length, "combined expression statement count");
        var objectStatement = (VariableStatement)expressionFile.Statements.Nodes[0];
        var objectDeclaration = (VariableDeclaration)((VariableDeclarationList)objectStatement.DeclarationList!).Declarations!.Nodes![0];
        var objectLiteral = (ObjectLiteralExpression)objectDeclaration.Initializer!;
        checks.Equal(6, objectLiteral.Properties!.Nodes!.Length, "combined object literal property count");
        checks.Equal(Kind.PropertyAssignment, objectLiteral.Properties.Nodes[0].Kind, "combined object first property kind");
        checks.Equal(Kind.MethodDeclaration, objectLiteral.Properties.Nodes[2].Kind, "combined object method kind");
        checks.Equal(Kind.GetAccessor, objectLiteral.Properties.Nodes[3].Kind, "combined object accessor kind");
        checks.Equal(Kind.ComputedPropertyName, ((PropertyAssignment)objectLiteral.Properties.Nodes[4]).Name!.Kind, "combined object computed name kind");
        checks.Equal(Kind.SpreadAssignment, objectLiteral.Properties.Nodes[5].Kind, "combined object spread kind");
        var functionStatement = (VariableStatement)expressionFile.Statements.Nodes[1];
        var functionDeclaration = (VariableDeclaration)((VariableDeclarationList)functionStatement.DeclarationList!).Declarations!.Nodes![0];
        var functionExpression = (FunctionExpression)functionDeclaration.Initializer!;
        checks.Equal(Kind.FunctionExpression, functionExpression.Kind, "combined function expression kind");
        checks.Equal("named", ((Identifier)functionExpression.Name!).Text, "combined function expression name");
        var asyncFunctionStatement = (VariableStatement)expressionFile.Statements.Nodes[2];
        var asyncFunctionDeclaration = (VariableDeclaration)((VariableDeclarationList)asyncFunctionStatement.DeclarationList!).Declarations!.Nodes![0];
        var asyncFunctionExpression = (FunctionExpression)asyncFunctionDeclaration.Initializer!;
        checks.Equal(Kind.FunctionExpression, asyncFunctionExpression.Kind, "combined async function expression kind");
        checks.Null(asyncFunctionExpression.Name, "combined async function expression anonymous name");
        checks.Equal(Kind.AsyncKeyword, asyncFunctionExpression.Modifiers!.Nodes![0].Kind, "combined async function modifier kind");
        var classStatement = (VariableStatement)expressionFile.Statements.Nodes[3];
        var classDeclaration = (VariableDeclaration)((VariableDeclarationList)classStatement.DeclarationList!).Declarations!.Nodes![0];
        var classExpression = (ClassExpression)classDeclaration.Initializer!;
        checks.Equal(Kind.ClassExpression, classExpression.Kind, "combined class expression kind");
        checks.Equal("Named", ((Identifier)classExpression.Name!).Text, "combined class expression name");
        checks.Equal(1, classExpression.Members!.Nodes!.Length, "combined class expression member count");
        var arrowStatement = (VariableStatement)expressionFile.Statements.Nodes[4];
        var arrowDeclaration = (VariableDeclaration)((VariableDeclarationList)arrowStatement.DeclarationList!).Declarations!.Nodes![0];
        var asyncArrow = (ArrowFunction)arrowDeclaration.Initializer!;
        checks.Equal(Kind.ArrowFunction, asyncArrow.Kind, "combined async arrow kind");
        checks.Equal(Kind.AsyncKeyword, asyncArrow.Modifiers!.Nodes![0].Kind, "combined async arrow modifier kind");
        var resultStatement = (VariableStatement)expressionFile.Statements.Nodes[5];
        var resultDeclaration = (VariableDeclaration)((VariableDeclarationList)resultStatement.DeclarationList!).Declarations!.Nodes![0];
        checks.Equal(Kind.BinaryExpression, resultDeclaration.Initializer!.Kind, "combined result expression kind");
        CheckTree(expressionFile, checks, "combined-expression-forms");

        SourceFile jsJSDocFile = ParseNamed("combined-js-jsdoc-scenario");
        checks.Equal(CoreScriptKind.JS, jsJSDocFile.ScriptKind, "combined JS JSDoc script kind");
        checks.Equal(2, jsJSDocFile.Statements!.Nodes!.Length, "combined JS JSDoc statement count");
        var legacy = (FunctionDeclaration)jsJSDocFile.Statements.Nodes[0];
        checks.True((legacy.Flags & NodeFlags.HasJSDoc) != 0, "combined JS legacy JSDoc flag");
        Node[]? legacyDocs = jsJSDocFile.ResolveJSDoc(legacy);
        checks.True(legacyDocs is { Length: 1 }, "combined JS legacy JSDoc count");
        checks.Equal(Kind.JSDocDeprecatedTag, ((JSDoc)legacyDocs![0]).Tags!.Nodes![0].Kind, "combined JS legacy JSDoc deprecated tag");
        var legacyBody = (Block)legacy.Body!;
        checks.Equal(3, legacyBody.Statements!.Nodes!.Length, "combined JS legacy body statement count");
        var countStatement = (VariableStatement)legacyBody.Statements.Nodes[0];
        checks.True((countStatement.Flags & NodeFlags.HasJSDoc) != 0, "combined JS count JSDoc flag");
        checks.True(jsJSDocFile.CheckJsDirective is { Enabled: true }, "combined JS ts-check directive recorded");
        var jsDefaultExport = (ExportAssignment)jsJSDocFile.Statements.Nodes[1];
        checks.True(!jsDefaultExport.IsExportEquals, "combined JS default export flag");
        checks.True((jsDefaultExport.Flags & NodeFlags.HasJSDoc) != 0, "combined JS default export JSDoc flag");
        CheckTree(jsJSDocFile, checks, "combined-js-jsdoc-scenario");

        SourceFile tsJSDocFile = ParseNamed("combined-ts-jsdoc-scenario");
        checks.True(tsJSDocFile.HasLazyJSDoc(), "combined TS JSDoc lazy mode");
        checks.Equal(2, tsJSDocFile.Statements!.Nodes!.Length, "combined TS JSDoc statement count");
        var baseInterface = (InterfaceDeclaration)tsJSDocFile.Statements.Nodes[0];
        Node[]? baseDocs = tsJSDocFile.ResolveJSDoc(baseInterface);
        checks.True(baseDocs is { Length: 1 }, "combined TS interface JSDoc count");
        checks.Equal(Kind.JSDocSeeTag, ((JSDoc)baseDocs![0]).Tags!.Nodes![0].Kind, "combined TS interface JSDoc see tag");
        var baseProperty = (PropertySignatureDeclaration)baseInterface.Members!.Nodes![0];
        checks.True((baseProperty.Flags & NodeFlags.HasJSDoc) != 0, "combined TS interface member JSDoc flag");
        var implClass = (ClassDeclaration)tsJSDocFile.Statements.Nodes[1];
        var implProperty = (PropertyDeclaration)implClass.Members!.Nodes![0];
        checks.True(
            (implProperty.Flags & (NodeFlags.HasJSDoc | NodeFlags.PossiblyContainsDeprecatedTag)) == (NodeFlags.HasJSDoc | NodeFlags.PossiblyContainsDeprecatedTag),
            "combined TS deprecated property JSDoc flags");
        var runMethod = (MethodDeclaration)implClass.Members.Nodes[1];
        Node[]? runDocs = tsJSDocFile.ResolveJSDoc(runMethod);
        checks.True(runDocs is { Length: 1 }, "combined TS method JSDoc count");
        checks.Equal(Kind.JSDocSeeTag, ((JSDoc)runDocs![0]).Tags!.Nodes![0].Kind, "combined TS method JSDoc see tag");
        CheckTree(tsJSDocFile, checks, "combined-ts-jsdoc-scenario");

        SourceFile recoveryClass = ParseNamed("combined-diagnostics-recovery-class");
        checks.Equal(2, recoveryClass.Statements!.Nodes!.Length, "recovery class top-level statement count");
        var brokenClass = (ClassDeclaration)recoveryClass.Statements.Nodes[0];
        checks.Equal(4, brokenClass.Members!.Nodes!.Length, "recovery class member count");
        checks.Equal(Kind.VariableStatement, recoveryClass.Statements.Nodes[1].Kind, "recovery class tail statement kind");
        CheckRecoveryDiagnostics(recoveryClass, checks, "combined-diagnostics-recovery-class");

        SourceFile recoveryModules = ParseNamed("combined-diagnostics-recovery-modules");
        checks.Equal(3, recoveryModules.Statements!.Nodes!.Length, "recovery modules top-level statement count");
        var brokenEnum = (EnumDeclaration)recoveryModules.Statements.Nodes[0];
        checks.Equal(2, brokenEnum.Members!.Nodes!.Length, "recovery enum member count");
        var recoverNamespace = (ModuleDeclaration)recoveryModules.Statements.Nodes[1];
        var recoverBlock = (ModuleBlock)recoverNamespace.Body!;
        checks.Equal(2, recoverBlock.Statements!.Nodes!.Length, "recovery namespace statement count");
        var recoverInterface = (InterfaceDeclaration)recoverBlock.Statements.Nodes[0];
        checks.Equal(2, recoverInterface.Members!.Nodes!.Length, "recovery interface member count");
        checks.Equal(Kind.FunctionDeclaration, recoveryModules.Statements.Nodes[2].Kind, "recovery modules tail function kind");
        CheckRecoveryDiagnostics(recoveryModules, checks, "combined-diagnostics-recovery-modules");

        SourceFile recoveryStatements = ParseNamed("combined-diagnostics-recovery-statements");
        checks.Equal(2, recoveryStatements.Statements!.Nodes!.Length, "recovery statements top-level statement count");
        var recoverFunction = (FunctionDeclaration)recoveryStatements.Statements.Nodes[0];
        var recoverBody = (Block)recoverFunction.Body!;
        checks.Equal(4, recoverBody.Statements!.Nodes!.Length, "recovery function body statement count");
        checks.Equal(Kind.IfStatement, recoverBody.Statements.Nodes[0].Kind, "recovery function first statement kind");
        checks.Equal(Kind.VariableStatement, recoverBody.Statements.Nodes[1].Kind, "recovery function second statement kind");
        checks.Equal(Kind.TryStatement, recoverBody.Statements.Nodes[2].Kind, "recovery function third statement kind");
        checks.Equal(Kind.ReturnStatement, recoverBody.Statements.Nodes[3].Kind, "recovery function fourth statement kind");
        checks.Equal(Kind.VariableStatement, recoveryStatements.Statements.Nodes[1].Kind, "recovery statements tail kind");
        CheckRecoveryDiagnostics(recoveryStatements, checks, "combined-diagnostics-recovery-statements");

        static void CheckRecoveryDiagnostics(SourceFile file, Checks checks, string label)
        {
            Diagnostic[]? diagnostics = file.Diagnostics();
            checks.True(diagnostics is { Length: > 0 }, label + " records recovery diagnostics");
            foreach (Diagnostic diagnostic in diagnostics!)
            {
                checks.Same(file, diagnostic.File(), label + " recovery diagnostic attaches source file");
            }

            CheckTree(file, checks, label);
        }
    }

    private static void VerifyJSDocIntegration(Checks checks)
    {
        SourceFile jsFile = ParseNamed("js-jsdoc");
        Node jsStatement = jsFile.Statements!.Nodes![0];
        checks.True((jsStatement.Flags & NodeFlags.HasJSDoc) != 0, "JavaScript eager JSDoc node flag");
        checks.True(!jsFile.HasLazyJSDoc(), "JavaScript JSDoc is eager");
        Node[]? jsDocs = jsFile.ResolveJSDoc(jsStatement);
        checks.True(jsDocs is { Length: 1 }, "JavaScript eager JSDoc node count");
        checks.Equal(Kind.JSDoc, jsDocs![0].Kind, "JavaScript eager JSDoc kind");
        checks.Same(jsStatement, jsDocs[0].Parent, "JavaScript eager JSDoc parent");

        SourceFile tsFile = ParseNamed("jsdoc-see");
        Node tsStatement = tsFile.Statements!.Nodes![0];
        checks.True((tsStatement.Flags & NodeFlags.HasJSDoc) != 0, "TypeScript see JSDoc node flag");
        checks.True(tsFile.HasLazyJSDoc(), "TypeScript JSDoc is lazy");
        Node[]? tsDocs = tsFile.ResolveJSDoc(tsStatement);
        checks.True(tsDocs is { Length: 1 }, "TypeScript see JSDoc node count");
        checks.Equal(Kind.JSDoc, tsDocs![0].Kind, "TypeScript see JSDoc kind");
        var seeDoc = (JSDoc)tsDocs[0];
        checks.True(seeDoc.Tags?.Nodes is { Length: 1 }, "TypeScript see JSDoc tag count");
        checks.Equal(Kind.JSDocSeeTag, seeDoc.Tags!.Nodes![0].Kind, "TypeScript see JSDoc tag kind");
        checks.Same(tsStatement, tsDocs[0].Parent, "TypeScript see JSDoc parent");
    }

    private static void VerifyImportAttributes(Checks checks)
    {
        SourceFile attributesFile = ParseNamed("import-attributes");
        checks.Equal(1, attributesFile.Statements!.Nodes!.Length, "import attributes statement count");
        var attributesImport = (ImportDeclaration)attributesFile.Statements.Nodes[0];
        checks.Equal(Kind.ImportDeclaration, attributesImport.Kind, "import attributes declaration kind");
        checks.Equal("mod", ((StringLiteral)attributesImport.ModuleSpecifier!).Text, "import attributes module specifier");
        checks.True(attributesImport.Attributes is not null, "import attributes node present");
        var attributes = (ImportAttributes)attributesImport.Attributes!;
        checks.Equal(Kind.WithKeyword, attributes.Token, "import attributes keyword token");
        checks.Equal(1, attributes.Attributes!.Nodes!.Length, "import attributes entry count");
        var attribute = (ImportAttribute)attributes.Attributes.Nodes[0];
        checks.Equal("type", ((Identifier)attribute.Name!).Text, "import attributes entry name");
        checks.Equal("json", ((StringLiteral)attribute.Value!).Text, "import attributes entry value");
        checks.True(attributesFile.Diagnostics() is null or { Length: 0 }, "valid import attributes have no parse diagnostics");
        CheckTree(attributesFile, checks, "import-attributes");

        SourceFile assertionsFile = ParseNamed("import-assertions");
        checks.Equal(1, assertionsFile.Statements!.Nodes!.Length, "import assertions statement count");
        var assertionsImport = (ImportDeclaration)assertionsFile.Statements.Nodes[0];
        checks.Equal(Kind.ImportDeclaration, assertionsImport.Kind, "import assertions declaration kind");
        checks.Equal("mod", ((StringLiteral)assertionsImport.ModuleSpecifier!).Text, "import assertions module specifier");
        checks.True(assertionsImport.Attributes is not null, "import assertions node present");
        var assertions = (ImportAttributes)assertionsImport.Attributes!;
        checks.Equal(Kind.AssertKeyword, assertions.Token, "import assertions keyword token");
        checks.Equal(1, assertions.Attributes!.Nodes!.Length, "import assertions entry count");
        var assertion = (ImportAttribute)assertions.Attributes.Nodes[0];
        checks.Equal("type", ((Identifier)assertion.Name!).Text, "import assertions entry name");
        checks.Equal("json", ((StringLiteral)assertion.Value!).Text, "import assertions entry value");
        Diagnostic[]? assertionDiagnostics = assertionsFile.Diagnostics();
        checks.True(assertionDiagnostics is { Length: > 0 }, "import assertions record replacement diagnostic");
        foreach (Diagnostic diagnostic in assertionDiagnostics!)
        {
            checks.Same(assertionsFile, diagnostic.File(), "import assertions diagnostic attaches source file");
        }

        CheckTree(assertionsFile, checks, "import-assertions");
    }

    private static async Task RunOracleChecksAsync(
        Checks checks,
        string upstreamInternal,
        IReadOnlyList<OracleFixture> fixtures)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(50));
        string[] expectedOutputs = await UpstreamOracle.RunAsync(
            fixtures,
            upstreamInternal,
            timeout.Token);
        for (int index = 0; index < fixtures.Count; index++)
        {
            OracleFixture fixture = fixtures[index];
            SourceFile actualFile;
            try
            {
                actualFile = ParseFixture(fixture);
            }
            catch (Exception exception) when (exception is not InvalidOperationException || !exception.Message.StartsWith("Go-oracle mismatch", StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"Fixture '{fixture.Name}' failed: {exception.GetType().Name}: {exception.Message}",
                    exception);
            }

            JsonNode expected = JsonNode.Parse(expectedOutputs[index])
                ?? throw new InvalidDataException($"Oracle returned null for {fixture.Name}.");
            JsonObject actual = BuildActualOutput(actualFile);
            JsonDiff.RequireEqual(expected, actual, fixture.Name);
            checks.Count++;
        }
    }

    private static void CheckTree(SourceFile file, Checks checks, string label)
    {
        int count = 0;
        void Visit(Node node)
        {
            count++;
            node.ForEachChild(child =>
            {
                if (!ReferenceEquals(child.Parent, node))
                {
                    throw new InvalidOperationException($"{label}: child parent mismatch at {child.Kind}.");
                }

                Visit(child);
                return false;
            });
        }

        Visit(file);
        checks.True(count >= 2, $"{label}: non-empty tree visited");
    }

    private static JsonObject BuildActualOutput(SourceFile file)
    {
        var result = new JsonObject
        {
            ["kind"] = file.KindValue(),
            ["pos"] = file.Pos(),
            ["end"] = file.End(),
            ["flags"] = (uint)file.Flags,
            ["nodeCount"] = file.NodeCount,
            ["textCount"] = file.TextCount,
            ["identifierCount"] = file.IdentifierCount,
            ["isDeclarationFile"] = file.IsDeclarationFile,
            ["scriptKind"] = (int)file.ScriptKind,
            ["languageVariant"] = (int)file.LanguageVariant,
            ["statementsPos"] = file.Statements?.Loc.Pos ?? -1,
            ["statementsEnd"] = file.Statements?.Loc.End ?? -1,
            ["statementCount"] = file.Statements?.Nodes?.Length ?? 0,
            ["eof"] = file.EndOfFileToken is null ? null : BuildNode(file.EndOfFileToken, 0),
            ["externalModuleIndicator"] = file.ExternalModuleIndicator is null
                ? null
                : BuildNode(file.ExternalModuleIndicator, 0),
            ["commonJSModuleIndicator"] = file.CommonJSModuleIndicator is null
                ? null
                : BuildNode(file.CommonJSModuleIndicator, 0),
            ["usesUriStyleNodeCoreModules"] = (int)file.UsesUriStyleNodeCoreModules,
            ["commentDirectives"] = file.CommentDirectives is null
                ? null
                : BuildDirectives(file.CommentDirectives),
            ["pragmas"] = file.Pragmas is null ? null : BuildPragmas(file.Pragmas),
            ["referencedFiles"] = file.ReferencedFiles is null
                ? null
                : BuildFileReferences(file.ReferencedFiles),
            ["typeReferenceDirectives"] = file.TypeReferenceDirectives is null
                ? null
                : BuildFileReferences(file.TypeReferenceDirectives),
            ["libReferenceDirectives"] = file.LibReferenceDirectives is null
                ? null
                : BuildFileReferences(file.LibReferenceDirectives),
            ["checkJsDirective"] = file.CheckJsDirective is null
                ? null
                : BuildCheckJsDirective(file.CheckJsDirective),
            ["diagnostics"] = BuildDiagnostics(file.Diagnostics()),
            ["jsDiagnostics"] = BuildDiagnostics(file.JSDiagnostics()),
            ["jsdocDiagnostics"] = BuildDiagnostics(file.JSDocDiagnostics()),
            ["nodes"] = BuildNodes(file),
        };
        return result;
    }

    private static JsonNode? BuildNode(Node node, int depth)
    {
        GetNodeData(node, out int tokenFlags, out int templateFlags, out string rawText, out string text);
        return new JsonObject
        {
            ["kind"] = node.KindValue(),
            ["pos"] = node.Pos(),
            ["end"] = node.End(),
            ["flags"] = (uint)node.Flags,
            ["tokenFlags"] = tokenFlags,
            ["templateFlags"] = templateFlags,
            ["rawText"] = rawText,
            ["text"] = text,
            ["depth"] = depth,
        };
    }

    private static void GetNodeData(
        Node node,
        out int tokenFlags,
        out int templateFlags,
        out string rawText,
        out string text)
    {
        tokenFlags = 0;
        templateFlags = 0;
        rawText = string.Empty;
        text = string.Empty;
        switch (node)
        {
            case StringLiteral stringLiteral:
                tokenFlags = (int)stringLiteral.TokenFlags;
                text = stringLiteral.Text;
                break;
            case NumericLiteral numericLiteral:
                tokenFlags = (int)numericLiteral.TokenFlags;
                text = numericLiteral.Text;
                break;
            case BigIntLiteral bigIntLiteral:
                tokenFlags = (int)bigIntLiteral.TokenFlags;
                text = bigIntLiteral.Text;
                break;
            case RegularExpressionLiteral regularExpressionLiteral:
                tokenFlags = (int)regularExpressionLiteral.TokenFlags;
                text = regularExpressionLiteral.Text;
                break;
            case NoSubstitutionTemplateLiteral templateLiteral:
                templateFlags = (int)templateLiteral.TemplateFlags;
                rawText = templateLiteral.RawText;
                text = templateLiteral.Text;
                break;
            case Identifier identifier:
                text = identifier.Text;
                break;
            case PrivateIdentifier privateIdentifier:
                text = privateIdentifier.Text;
                break;
        }
    }

    private static JsonArray BuildNodes(SourceFile file)
    {
        var nodes = new JsonArray();
        void Visit(Node node, int depth)
        {
            nodes.Add(BuildNode(node, depth));
            node.ForEachChild(child =>
            {
                Visit(child, depth + 1);
                return false;
            });
        }

        Visit(file, 0);
        return nodes;
    }

    private static JsonArray BuildDirectives(CommentDirective[] directives)
    {
        var result = new JsonArray();
        foreach (CommentDirective directive in directives)
        {
            result.Add(new JsonObject
            {
                ["pos"] = directive.Loc.Pos,
                ["end"] = directive.Loc.End,
                ["kind"] = (int)directive.Kind,
            });
        }

        return result;
    }

    private static JsonArray BuildPragmas(Pragma[] pragmas)
    {
        var result = new JsonArray();
        foreach (Pragma pragma in pragmas)
        {
            JsonNode? args = null;
            if (pragma.Args is not null)
            {
                var argObject = new JsonObject();
                foreach (string key in pragma.Args.Keys.OrderBy(static key => key, StringComparer.Ordinal))
                {
                    PragmaArgument argument = pragma.Args[key];
                    argObject[key] = new JsonObject
                    {
                        ["pos"] = argument.TextRange.Pos,
                        ["end"] = argument.TextRange.End,
                        ["name"] = argument.Name,
                        ["value"] = argument.Value,
                    };
                }

                args = argObject;
            }

            result.Add(new JsonObject
            {
                ["pos"] = pragma.CommentRange.Pos,
                ["end"] = pragma.CommentRange.End,
                ["kind"] = (int)pragma.CommentRange.Kind,
                ["hasTrailingNewLine"] = pragma.CommentRange.HasTrailingNewLine,
                ["name"] = pragma.Name,
                ["args"] = args,
            });
        }

        return result;
    }

    private static JsonArray BuildFileReferences(FileReference[] references)
    {
        var result = new JsonArray();
        foreach (FileReference reference in references)
        {
            result.Add(new JsonObject
            {
                ["pos"] = reference.Pos,
                ["end"] = reference.End,
                ["fileName"] = reference.FileName,
                ["resolutionMode"] = (int)reference.ResolutionMode,
                ["preserve"] = reference.Preserve,
            });
        }

        return result;
    }

    private static JsonObject BuildCheckJsDirective(CheckJsDirective directive)
    {
        return new JsonObject
        {
            ["enabled"] = directive.Enabled,
            ["pos"] = directive.Range.Pos,
            ["end"] = directive.Range.End,
            ["kind"] = (int)directive.Range.Kind,
            ["hasTrailingNewLine"] = directive.Range.HasTrailingNewLine,
        };
    }

    private static JsonArray? BuildDiagnostics(Diagnostic[]? diagnostics)
    {
        if (diagnostics is null)
        {
            return null;
        }

        var result = new JsonArray();
        foreach (Diagnostic diagnostic in diagnostics)
        {
            JsonArray? messageArgs = null;
            if (diagnostic.MessageArgs() is { } args)
            {
                messageArgs = [];
                foreach (string arg in args)
                {
                    messageArgs.Add(arg);
                }
            }

            result.Add(new JsonObject
            {
                ["code"] = diagnostic.Code(),
                ["category"] = (int)diagnostic.Category(),
                ["pos"] = diagnostic.Pos(),
                ["end"] = diagnostic.End(),
                ["source"] = diagnostic.Source(),
                ["messageKey"] = diagnostic.MessageKey().Value,
                ["messageArgs"] = messageArgs,
                ["file"] = diagnostic.File()?.FileName.AsString(),
            });
        }

        return result;
    }

    private sealed class Checks
    {
        internal int Count { get; set; }

        internal void True(bool condition, string label)
        {
            Count++;
            if (!condition)
            {
                throw new InvalidOperationException("Check failed: " + label);
            }
        }

        internal void Null(object? value, string label)
        {
            True(value is null, label);
        }

        internal void Same(object? expected, object? actual, string label)
        {
            True(ReferenceEquals(expected, actual), label);
        }

        internal void Equal<T>(T expected, T actual, string label)
        {
            True(
                EqualityComparer<T>.Default.Equals(expected, actual),
                $"{label}: expected {FormatValue(expected)}, actual {FormatValue(actual)}");
        }

        private static string FormatValue<T>(T value)
        {
            return value switch
            {
                TextRange range => $"({range.Pos}, {range.End})",
                null => "null",
                _ => value.ToString() ?? string.Empty,
            };
        }

        internal void Contains(string actual, string expectedSubstring, string label)
        {
            True(actual.Contains(expectedSubstring, StringComparison.Ordinal), $"{label}: '{actual}'");
        }

        internal T Throws<T>(Action action, string label)
            where T : Exception
        {
            Count++;
            try
            {
                action();
            }
            catch (T exception)
            {
                return exception;
            }
            catch (Exception exception)
            {
                throw new InvalidOperationException(
                    $"{label}: expected {typeof(T).Name}, got {exception.GetType().Name}: {exception.Message}");
            }

            throw new InvalidOperationException($"{label}: expected {typeof(T).Name}, but no exception was thrown.");
        }
    }

    private static class JsonDiff
    {
        internal static void RequireEqual(JsonNode expected, JsonNode actual, string fixture)
        {
            string? difference = FindDifference(expected, actual, "$");
            if (difference is not null)
            {
                throw new InvalidOperationException($"Go-oracle mismatch for {fixture}: {difference}");
            }
        }

        private static string? FindDifference(JsonNode? expected, JsonNode? actual, string path)
        {
            if (expected is null || actual is null)
            {
                return expected is null && actual is null
                    ? null
                    : $"{path}: expected {expected?.ToJsonString() ?? "null"}, actual {actual?.ToJsonString() ?? "null"}";
            }

            if (expected is JsonObject expectedObject && actual is JsonObject actualObject)
            {
                string[] expectedKeys = expectedObject.Select(pair => pair.Key).OrderBy(static key => key, StringComparer.Ordinal).ToArray();
                string[] actualKeys = actualObject.Select(pair => pair.Key).OrderBy(static key => key, StringComparer.Ordinal).ToArray();
                if (!expectedKeys.SequenceEqual(actualKeys, StringComparer.Ordinal))
                {
                    return $"{path}: property names differ (expected [{string.Join(",", expectedKeys)}], actual [{string.Join(",", actualKeys)}])";
                }

                foreach (string key in expectedKeys)
                {
                    string? difference = FindDifference(expectedObject[key], actualObject[key], path + "." + key);
                    if (difference is not null)
                    {
                        return difference;
                    }
                }

                return null;
            }

            if (expected is JsonArray expectedArray && actual is JsonArray actualArray)
            {
                if (expectedArray.Count != actualArray.Count)
                {
                    return $"{path}: array length expected {expectedArray.Count}, actual {actualArray.Count}";
                }

                for (int index = 0; index < expectedArray.Count; index++)
                {
                    string? difference = FindDifference(expectedArray[index], actualArray[index], $"{path}[{index}]");
                    if (difference is not null)
                    {
                        return difference;
                    }
                }

                return null;
            }

            string expectedValue = expected.ToJsonString();
            string actualValue = actual.ToJsonString();
            return expectedValue == actualValue
                ? null
                : $"{path}: expected {expectedValue}, actual {actualValue}";
        }
    }
}
