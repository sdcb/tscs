// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/compiler/{program.go,emitter.go,emitHost.go}.
// Apache-2.0 modifications: independent byte-level differential verifier for
// the guarded in-memory JavaScript emitter slice.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using TypeScriptCS.Ast;
using TypeScriptCS.Compiler.Emit;
using TypeScriptCS.Core;
using TypeScriptCS.SourceMap;
using TypeScriptCS.TsPath;
using AstTools = TypeScriptCS.Ast.Ast;
using ParserClass = TypeScriptCS.Parser.Parser;
using TsPathApi = TypeScriptCS.TsPath.TsPath;

namespace EmitbaseVerifier;

internal static class Program
{
    private const string RequiredGoVersion = "go1.27.4";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false,
    };

    private static int Main(string[] args)
    {
        string? temporaryDirectory = null;
        try
        {
            string repositoryRoot = FindRepositoryRoot();
            string? requestedUpstream = ParseUpstreamArgument(args);
            string internalRoot = ResolveUpstreamDirectory(repositoryRoot, requestedUpstream);
            temporaryDirectory = PrepareOracleModule(repositoryRoot, internalRoot);

            IReadOnlyList<EmitCase> cases = BuildDifferentialCases();
            var requests = new List<string>(cases.Count);
            var localRuns = new List<LocalRun>(cases.Count);
            foreach (EmitCase emitCase in cases)
            {
                LocalRun run = RunLocal(emitCase);
                localRuns.Add(run);
                requests.Add(JsonSerializer.Serialize(ToOracleRequest(emitCase), JsonOptions));
            }

            string[] oracleLines = RunOracle(temporaryDirectory, requests);
            if (oracleLines.Length != cases.Count)
            {
                throw new InvalidOperationException(
                    $"Go oracle returned {oracleLines.Length} lines for {cases.Count} requests.");
            }

            int totalBytes = 0;
            int totalFiles = 0;
            for (int index = 0; index < cases.Count; index++)
            {
                OracleResult oracle = JsonSerializer.Deserialize<OracleResult>(oracleLines[index], JsonOptions)
                    ?? throw new InvalidOperationException("Go oracle returned an empty result.");
                totalBytes += CompareOutcome(cases[index], localRuns[index].Outcome, oracle);
                totalFiles += oracle.Files.Count;
            }

            int unsupportedChecks = RunUnsupportedChecks();
            RunBehaviorChecks();

            Console.WriteLine(
                $"PASS {cases.Count} real Go compiler-emit byte differentials " +
                $"({totalFiles} emitted files, {totalBytes} UTF-8 bytes), " +
                $"{unsupportedChecks} explicit unsupported-feature checks, and local host/callback checks.");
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

    private static IReadOnlyList<EmitCase> BuildDifferentialCases()
    {
        const string erasedDeclarations = """
            type Maybe<T> = T | null;
            interface User {
              readonly id: number;
              name?: string;
            }

            function greet(user: User, suffix: string = "!"): string {
              return `Hello ${user.name ?? "guest"}${suffix}`;
            }

            const answer = (42 as number) satisfies number;
            console.log(greet({ id: 1, name: "Ada" }), answer);
            """;

        const string models = """
            interface Point<T extends number = number> {
              x: T;
              y: T;
            }
            abstract class Shape {
              abstract area(): number;
              describe(label: string): string {
                return `${label}:${this.area()}`;
              }
            }
            class Square extends Shape implements Shape {
              size: number;
              constructor(size: number) {
                super();
                this.size = size;
              }
              area(): number {
                return this.size * this.size;
              }
            }
            const unit: Point<number> = { x: 1, y: 1 };
            console.log(new Square(unit.x).describe("area"));
            """;

        const string unicode = """
            function format(this: void, value: string | number): string;
            function format(value: string | number): string {
              return `值=${value}`;
            }
            const café: string = format("你好");
            console.log(café);
            """;

        const string modern = """
            declare const seed: number;
            interface Boxed<T> { value: T; }
            async function load<T extends Boxed<number>>(input: T, scale: number = 2): Promise<number> {
              const { value }: Boxed<number> = input;
              const items = [value, value * scale] as const;
              return await Promise.resolve(items?.[1] ?? seed);
            }
            const map = new Map<string, number>([["a", 1]]);
            console.log(load({ value: 3 }), map.get("a")!);
            """;

        const string comments = """
            /* header */
            interface Hidden {
              // member comment
              value: number;
            }
            // retained before value
            const label: string = "ok"; // trailing
            function identity<T>(value: T): T {
              /* inner */
              return value;
            }
            console.log(identity(label));
            """;

        const string preservedModule = """
            import defaultThing, { type Model, named as alias } from "./dep";
            import * as ns from "./ns";
            import "./side-effect";
            export { defaultThing, alias, ns };
            export { type Model, named as renamed } from "./dep";
            export {} from "./empty";
            export * from "./all";
            export * as everything from "./all";
            export default defaultThing as Model;
            """;

        const string typeOnlyModule = """
            import type { Model } from "./model";
            import { type Other } from "./other";
            export type { Model } from "./model";
            export { type Other } from "./other";
            export type * from "./star";
            export type * as Bundle from "./bundle";
            export interface Shape { readonly label: string; }
            """;

        const string inlineTypesVerbatim = """
            import { type Model } from "./model";
            import d, { type Thing, value } from "./dep";
            export { type Model } from "./model";
            export { type Thing, value as renamed } from "./dep";
            export default d(value);
            """;

        const string moduleComments = """
            // module header
            import { value } from "./dep"; // keep import
            export { value as output }; /* keep export */
            export {};
            """;

        return
        [
            new EmitCase
            {
                Name = "erased-declarations",
                Files = [new OracleFile { Name = "/src/main.ts", Text = erasedDeclarations }],
            },
            new EmitCase
            {
                Name = "multi-file-outdir",
                Options = new OracleOptions { OutDir = "/out" },
                Files =
                [
                    new OracleFile { Name = "/src/models.ts", Text = models },
                    new OracleFile { Name = "/src/sub/unicode.ts", Text = unicode },
                ],
            },
            new EmitCase
            {
                Name = "modern-runtime-syntax",
                Options = new OracleOptions { NewLine = (int)NewLineKind.LF },
                Files = [new OracleFile { Name = "/src/modern.ts", Text = modern }],
            },
            new EmitCase
            {
                Name = "comments-crlf",
                Options = new OracleOptions { NewLine = (int)NewLineKind.CRLF },
                Files = [new OracleFile { Name = "/src/comments.ts", Text = comments }],
            },
            new EmitCase
            {
                Name = "remove-comments-unicode",
                Options = new OracleOptions
                {
                    NewLine = (int)NewLineKind.LF,
                    RemoveComments = true,
                },
                Files =
                [
                    new OracleFile
                    {
                        Name = "/src/comment-strip.ts",
                        Text = "// remove me\nconst 文本: string = \"你好🌍\"; /* and me */\nconsole.log(文本);\n",
                    },
                ],
            },
            new EmitCase
            {
                Name = "emit-bom-and-prologue-order",
                Options = new OracleOptions { EmitBom = true },
                Files =
                [
                    new OracleFile
                    {
                        Name = "/src/bom.ts",
                        Text = "\"use client\";\nconst value: number = 1;\n",
                    },
                ],
            },
            new EmitCase
            {
                Name = "existing-use-strict",
                Files =
                [
                    new OracleFile
                    {
                        Name = "/src/strict.ts",
                        Text = "\"use strict\";\nconst value: number = 2;\n",
                    },
                ],
            },
            new EmitCase
            {
                Name = "type-only-program",
                Files =
                [
                    new OracleFile
                    {
                        Name = "/src/types.ts",
                        Text = "interface A { x: number }\ntype B = A;\n",
                    },
                ],
            },
            new EmitCase
            {
                Name = "empty-source",
                Files = [new OracleFile { Name = "/src/empty.ts", Text = string.Empty }],
            },
            new EmitCase
            {
                Name = "target-source-subset",
                Options = new OracleOptions { OutDir = "/out" },
                Files =
                [
                    new OracleFile { Name = "/src/first.ts", Text = "const first: number = 1;\n" },
                    new OracleFile { Name = "/src/second.ts", Text = "const second: number = 2;\n" },
                ],
                TargetFiles = ["/src/second.ts"],
                EmitOnly = (byte)EmitOnly.OnlyJs,
            },
            new EmitCase
            {
                Name = "noemit-with-target-list",
                Options = new OracleOptions { NoEmit = true },
                Files = [new OracleFile { Name = "/src/skip.ts", Text = "const x: number = 1;\n" }],
                TargetFiles = ["/src/skip.ts"],
            },
            new EmitCase
            {
                Name = "noemit-without-target-list",
                Options = new OracleOptions { NoEmit = true },
                Files = [new OracleFile { Name = "/src/skip.ts", Text = "const x: number = 1;\n" }],
            },
            new EmitCase
            {
                Name = "force-emit-overrides-noemit",
                Options = new OracleOptions { NoEmit = true, OutDir = "/out" },
                Files = [new OracleFile { Name = "/src/force.ts", Text = "const forced: boolean = true;\n" }],
                ForceEmit = true,
            },
            new EmitCase
            {
                Name = "skip-js-file",
                Options = new OracleOptions { NoEmitForJsFiles = true, OutDir = "/out" },
                Files =
                [
                    new OracleFile { Name = "/src/skip.js", Text = "console.log(\"ignored\");\n" },
                    new OracleFile { Name = "/src/keep.ts", Text = "const kept: number = 2;\nconsole.log(kept);\n" },
                ],
            },
            new EmitCase
            {
                Name = "rootdir-relocation",
                Options = new OracleOptions { RootDir = "/src", OutDir = "/dist" },
                Files =
                [
                    new OracleFile { Name = "/src/nested/a.ts", Text = "type A = string;\nconst a: A = \"a\";\n" },
                ],
            },
            new EmitCase
            {
                Name = "write-error-diagnostic",
                Options = new OracleOptions { OutDir = "/out" },
                Files = [new OracleFile { Name = "/src/fail.ts", Text = "const fail: number = 1;\n" }],
                FailWrite = true,
            },
            new EmitCase
            {
                Name = "only-js-selector",
                Options = new OracleOptions { OutDir = "/out" },
                Files = [new OracleFile { Name = "/src/only.ts", Text = "const only: string = \"js\";\n" }],
                EmitOnly = (byte)EmitOnly.OnlyJs,
            },
            new EmitCase
            {
                Name = "esnext-preserved-imports-verbatim",
                Options = new OracleOptions { VerbatimModuleSyntax = true },
                Files = [new OracleFile { Name = "/src/main.ts", Text = preservedModule }],
            },
            new EmitCase
            {
                Name = "esnext-type-only-module-nonverbatim",
                Files = [new OracleFile { Name = "/src/types-only.ts", Text = typeOnlyModule }],
            },
            new EmitCase
            {
                Name = "esnext-type-export-with-runtime-values",
                Files =
                [
                    new OracleFile
                    {
                        Name = "/src/values.ts",
                        Text = """
                            import type { Model } from "./model";
                            export type { Model };
                            export const value: Model | null = null;
                            export class Box<T> {
                              content: T;
                              constructor(content: T) {
                                this.content = content;
                              }
                            }
                            """,
                    },
                ],
            },
            new EmitCase
            {
                Name = "esnext-inline-types-verbatim",
                Options = new OracleOptions { VerbatimModuleSyntax = true },
                Files = [new OracleFile { Name = "/src/inline.ts", Text = inlineTypesVerbatim }],
            },
            new EmitCase
            {
                Name = "esnext-inline-types-nonverbatim",
                Files =
                [
                    new OracleFile
                    {
                        Name = "/src/inline-erased.ts",
                        Text = """
                            import { type Model } from "./model";
                            export { type Model } from "./model";
                            export { type Local };
                            """,
                    },
                ],
            },
            new EmitCase
            {
                Name = "esnext-side-effect-star-reexports",
                Files =
                [
                    new OracleFile
                    {
                        Name = "/src/reexports.ts",
                        Text = """
                            import "./side-effect";
                            import type { Foo } from "./types";
                            export type { Foo } from "./types";
                            export * from "./all";
                            export * as grouped from "./grouped";
                            """,
                    },
                ],
            },
            new EmitCase
            {
                Name = "esnext-empty-export-verbatim",
                Options = new OracleOptions { VerbatimModuleSyntax = true },
                Files =
                [
                    new OracleFile
                    {
                        Name = "/src/empty-export.ts",
                        Text = "export {};\nconst ordered: number = 1;\n",
                    },
                ],
            },
            new EmitCase
            {
                Name = "esnext-empty-export-nonverbatim",
                Files = [new OracleFile { Name = "/src/empty-export-plain.ts", Text = "export {};\n" }],
            },
            new EmitCase
            {
                Name = "esnext-empty-export-middle-nonverbatim",
                Files =
                [
                    new OracleFile
                    {
                        Name = "/src/empty-export-order.ts",
                        Text = "export {};\nconst ordered: number = 1;\n",
                    },
                ],
            },
            new EmitCase
            {
                Name = "esnext-empty-import-nonverbatim",
                Files = [new OracleFile { Name = "/src/empty-import-plain.ts", Text = "import {} from \"./empty\";\n" }],
            },
            new EmitCase
            {
                Name = "esnext-empty-reexport-nonverbatim",
                Files = [new OracleFile { Name = "/src/empty-reexport-plain.ts", Text = "export {} from \"./empty\";\n" }],
            },
            new EmitCase
            {
                Name = "esnext-empty-export-comments-nonverbatim",
                Files =
                [
                    new OracleFile
                    {
                        Name = "/src/empty-export-comments.ts",
                        Text = "/* before empty */\nexport {}; // after empty\nconst ordered: number = 1;\n",
                    },
                ],
            },
            new EmitCase
            {
                Name = "esnext-default-declarations",
                Files =
                [
                    new OracleFile
                    {
                        Name = "/src/defaults.ts",
                        Text = """
                            export default class Box<T> {
                              value: T;
                              constructor(value: T) {
                                this.value = value;
                              }
                            }
                            export function make<T>(value: T): Box<T> {
                              return new Box(value);
                            }
                            """,
                    },
                ],
            },
            new EmitCase
            {
                Name = "esnext-import-meta-dynamic",
                Files =
                [
                    new OracleFile
                    {
                        Name = "/src/meta.ts",
                        Text = """
                            export const url: string = import.meta.url;
                            export async function load(): Promise<string> {
                              const module = await import("./dynamic");
                              return module.default ?? url;
                            }
                            """,
                    },
                ],
            },
            new EmitCase
            {
                Name = "esnext-import-equals-export-equals-verbatim",
                Options = new OracleOptions { VerbatimModuleSyntax = true },
                Files =
                [
                    new OracleFile
                    {
                        Name = "/src/equals.ts",
                        Text = "import fs = require(\"fs\");\nexport import path = require(\"path\");\nexport = fs;\n",
                    },
                ],
            },
            new EmitCase
            {
                Name = "esnext-isolated-script",
                Options = new OracleOptions { VerbatimModuleSyntax = true, IsolatedModules = true },
                Files = [new OracleFile { Name = "/src/isolated.ts", Text = "const isolated: number = 1;\n" }],
            },
            new EmitCase
            {
                Name = "esnext-utf8-verbatim",
                Options = new OracleOptions { VerbatimModuleSyntax = true },
                Files =
                [
                    new OracleFile
                    {
                        Name = "/src/unicode-module.ts",
                        Text = "import { 值 } from \"./模块\";\nexport { 值 as café };\nexport {};\n",
                    },
                ],
            },
            new EmitCase
            {
                Name = "esnext-comments-crlf-verbatim",
                Options = new OracleOptions { VerbatimModuleSyntax = true, NewLine = (int)NewLineKind.CRLF },
                Files = [new OracleFile { Name = "/src/module-comments.ts", Text = moduleComments }],
            },
            new EmitCase
            {
                Name = "esnext-import-attributes-verbatim",
                Options = new OracleOptions { VerbatimModuleSyntax = true },
                Files =
                [
                    new OracleFile
                    {
                        Name = "/src/attributes.ts",
                        Text = "import data from \"./data.json\" with { type: \"json\" };\nexport { data as default };\n",
                    },
                ],
            },
            new EmitCase
            {
                Name = "esnext-multifile-modules-outdir",
                Options = new OracleOptions { VerbatimModuleSyntax = true, OutDir = "/out" },
                Files =
                [
                    new OracleFile { Name = "/src/dep.ts", Text = "export const dependency: number = 7;\n" },
                    new OracleFile
                    {
                        Name = "/src/main.ts",
                        Text = "import { dependency } from \"./dep\";\nexport const result: number = dependency + 1;\n",
                    },
                ],
            },
            new EmitCase
            {
                Name = "esnext-mts-forced-module",
                Options = new OracleOptions { OutDir = "/out" },
                Files = [new OracleFile { Name = "/src/native.mts", Text = "const native: number = 1;\n" }],
            },
            new EmitCase
            {
                Name = "esnext-force-module-detection",
                Options = new OracleOptions { ModuleDetectionForce = true },
                Files = [new OracleFile { Name = "/src/forced.ts", Text = "const forced: number = 1;\n" }],
            },
            new EmitCase
            {
                Name = "esnext-isolated-only-script",
                Options = new OracleOptions { IsolatedModules = true },
                Files = [new OracleFile { Name = "/src/isolated-only.ts", Text = "const isolatedOnly: number = 1;\n" }],
            },
            new EmitCase
            {
                Name = "sourcemap-script-lf",
                Options = new OracleOptions { SourceMap = true, NewLine = (int)NewLineKind.LF },
                Files =
                [
                    new OracleFile
                    {
                        Name = "/src/main.ts",
                        Text = """
                            interface Point { x: number; y: number; }
                            const point: Point = { x: 1, y: 2 };
                            function sum(a: number, b: number): number { return a + b; }
                            console.log(sum(point.x, point.y));
                            """,
                    },
                ],
                CaptureWithCallback = true,
            },
            new EmitCase
            {
                Name = "sourcemap-multifile-modules-outdir",
                Options = new OracleOptions
                {
                    SourceMap = true,
                    VerbatimModuleSyntax = true,
                    OutDir = "/out",
                },
                Files =
                [
                    new OracleFile
                    {
                        Name = "/src/a.ts",
                        Text = "import { value } from \"./sub/b\";\ntype Double = number;\nexport const doubled: Double = value * 2;\n",
                    },
                    new OracleFile
                    {
                        Name = "/src/sub/b.ts",
                        Text = "export interface Hidden<T> { value: T; }\nexport const value: number = 21;\n",
                    },
                ],
                CaptureWithCallback = true,
            },
            new EmitCase
            {
                Name = "sourcemap-source-root-absolute",
                Options = new OracleOptions { SourceMap = true, SourceRoot = "/sources" },
                Files = [new OracleFile { Name = "/project/src/main.ts", Text = "const value: number = 1;\n" }],
                CaptureWithCallback = true,
            },
            new EmitCase
            {
                Name = "sourcemap-source-root-relative",
                Options = new OracleOptions { SourceMap = true, SourceRoot = "../sources", OutDir = "/out" },
                Files = [new OracleFile { Name = "/src/main.ts", Text = "const value: number = 1;\n" }],
                CaptureWithCallback = true,
            },
            new EmitCase
            {
                Name = "sourcemap-map-root-relative",
                Options = new OracleOptions { SourceMap = true, OutDir = "/out", MapRoot = "maps" },
                Files = [new OracleFile { Name = "/src/main.ts", Text = "const value: number = 1;\n" }],
                CaptureWithCallback = true,
            },
            new EmitCase
            {
                Name = "sourcemap-map-root-uri-encoded",
                Options = new OracleOptions { SourceMap = true, OutDir = "/out", MapRoot = "../my maps" },
                Files = [new OracleFile { Name = "/src/main.ts", Text = "const value: number = 1;\n" }],
                CaptureWithCallback = true,
            },
            new EmitCase
            {
                Name = "sourcemap-map-root-absolute",
                Options = new OracleOptions { SourceMap = true, OutDir = "/out", MapRoot = "/maps" },
                Files = [new OracleFile { Name = "/src/main.ts", Text = "const value: number = 1;\n" }],
                CaptureWithCallback = true,
            },
            new EmitCase
            {
                Name = "inline-sourcemap-basic",
                Options = new OracleOptions { InlineSourceMap = true },
                Files =
                [
                    new OracleFile
                    {
                        Name = "/src/main.ts",
                        Text = "interface Hidden { value: number; }\nconst visible: Hidden = { value: 3 };\nconsole.log(visible.value);\n",
                    },
                ],
                CaptureWithCallback = true,
            },
            new EmitCase
            {
                Name = "inline-sourcemap-unicode-sources",
                Options = new OracleOptions { InlineSourceMap = true, InlineSources = true },
                Files =
                [
                    new OracleFile
                    {
                        Name = "/src/模块.ts",
                        Text = "const café: string = \"你好🌍<>&\";\nconsole.log(café);\n",
                    },
                ],
                CaptureWithCallback = true,
            },
            new EmitCase
            {
                Name = "sourcemap-inline-sources-external",
                Options = new OracleOptions { SourceMap = true, InlineSources = true },
                Files =
                [
                    new OracleFile
                    {
                        Name = "/src/main.ts",
                        Text = "const café: number = 1; // keep\nconsole.log(café);\n",
                    },
                ],
                CaptureWithCallback = true,
            },
            new EmitCase
            {
                Name = "inline-sourcemap-over-external",
                Options = new OracleOptions { SourceMap = true, InlineSourceMap = true },
                Files = [new OracleFile { Name = "/src/main.ts", Text = "const value: number = 2;\n" }],
                CaptureWithCallback = true,
            },
            new EmitCase
            {
                Name = "sourcemap-crlf-bom",
                Options = new OracleOptions
                {
                    SourceMap = true,
                    EmitBom = true,
                    NewLine = (int)NewLineKind.CRLF,
                },
                Files = [new OracleFile { Name = "/src/bom.ts", Text = "const value: number = 1;\n" }],
                CaptureWithCallback = true,
            },
            new EmitCase
            {
                Name = "inline-sources-without-map",
                Options = new OracleOptions { InlineSources = true },
                Files = [new OracleFile { Name = "/src/main.ts", Text = "const value: number = 1;\n" }],
                CaptureWithCallback = true,
            },
            new EmitCase
            {
                Name = "noemit-sourcemap",
                Options = new OracleOptions { SourceMap = true, NoEmit = true },
                Files = [new OracleFile { Name = "/src/main.ts", Text = "const value: number = 1;\n" }],
                TargetFiles = ["/src/main.ts"],
                CaptureWithCallback = true,
            },
            new EmitCase
            {
                Name = "sourcemap-empty-source",
                Options = new OracleOptions { SourceMap = true },
                Files = [new OracleFile { Name = "/src/empty.ts", Text = string.Empty }],
                CaptureWithCallback = true,
            },
            new EmitCase
            {
                Name = "sourcemap-map-write-error",
                Options = new OracleOptions { SourceMap = true },
                Files = [new OracleFile { Name = "/src/main.ts", Text = "const value: number = 1;\n" }],
                CaptureWithCallback = true,
                FailWriteContains = ".map",
            },
            new EmitCase
            {
                Name = "sourcemap-js-write-error",
                Options = new OracleOptions { SourceMap = true },
                Files = [new OracleFile { Name = "/src/main.ts", Text = "const value: number = 1;\n" }],
                CaptureWithCallback = true,
                FailWriteExact = "/src/main.js",
            },
            new EmitCase
            {
                Name = "tsx-classic-basic",
                Options = new OracleOptions { Jsx = (int)JsxEmit.React },
                Files =
                [
                    new OracleFile
                    {
                        Name = "/src/basic.tsx",
                        Text = """
                            const name = "World";
                            const element = <section id="main" data-count={2} disabled>
                              <h1 className="title">Hello {name}</h1>
                              <p>One &amp; two</p>
                              <svg aria-hidden={true} xlink:href="#icon" />
                            </section>;
                            console.log(element);
                            """,
                    },
                ],
            },
            new EmitCase
            {
                Name = "tsx-classic-fragment-qualified-factory",
                Options = new OracleOptions
                {
                    Jsx = (int)JsxEmit.React,
                    JsxFactory = "app.h",
                    JsxFragmentFactory = "app.Frag",
                },
                Files =
                [
                    new OracleFile
                    {
                        Name = "/src/factory.tsx",
                        Text = """
                            const view = <>
                              <span>A</span>
                              <span>B</span>
                            </>;
                            console.log(view);
                            """,
                    },
                ],
            },
            new EmitCase
            {
                Name = "tsx-classic-pragmas",
                Options = new OracleOptions { Jsx = (int)JsxEmit.React },
                Files =
                [
                    new OracleFile
                    {
                        Name = "/src/pragma.tsx",
                        Text = """
                            /** @jsx dom */
                            /** @jsxFrag Frag */
                            declare const props: Record<string, unknown>;
                            const view = <><div {...props} key="k">text</div></>;
                            console.log(view);
                            """,
                    },
                ],
            },
            new EmitCase
            {
                Name = "tsx-classic-react-namespace",
                Options = new OracleOptions
                {
                    Jsx = (int)JsxEmit.React,
                    ReactNamespace = "Preact",
                },
                Files =
                [
                    new OracleFile
                    {
                        Name = "/src/namespace.tsx",
                        Text = "const view = <><div /></>;\nconsole.log(view);\n",
                    },
                ],
            },
            new EmitCase
            {
                Name = "tsx-classic-module-verbatim",
                Options = new OracleOptions
                {
                    Jsx = (int)JsxEmit.React,
                    VerbatimModuleSyntax = true,
                },
                Files =
                [
                    new OracleFile
                    {
                        Name = "/src/view.tsx",
                        Text = """
                            import React from "react";
                            export interface Item { id: number; name: string; }
                            export const renderItem = (item: Item) => <li key={item.id}>{item.name}</li>;
                            """,
                    },
                ],
            },
            new EmitCase
            {
                Name = "tsx-automatic-module",
                Options = new OracleOptions { Jsx = (int)JsxEmit.ReactJSX },
                Files =
                [
                    new OracleFile
                    {
                        Name = "/src/auto.tsx",
                        Text = """
                            export const view = <section>
                              <span title="x">one</span>
                              <span>two</span>
                            </section>;
                            """,
                    },
                ],
            },
            new EmitCase
            {
                Name = "tsx-automatic-key-after-spread",
                Options = new OracleOptions { Jsx = (int)JsxEmit.ReactJSX },
                Files =
                [
                    new OracleFile
                    {
                        Name = "/src/spread.tsx",
                        Text = """
                            declare const props: Record<string, unknown>;
                            export const view = <>
                              <Widget {...props} key="stable" />
                              <Widget {...props} />
                            </>;
                            """,
                    },
                ],
            },
            new EmitCase
            {
                Name = "tsx-automatic-import-source",
                Options = new OracleOptions
                {
                    Jsx = (int)JsxEmit.ReactJSX,
                    JsxImportSource = "preact",
                },
                Files =
                [
                    new OracleFile
                    {
                        Name = "/src/preact.tsx",
                        Text = "export const el = <div id=\"a\">hi</div>;\n",
                    },
                ],
            },
            new EmitCase
            {
                Name = "tsx-automatic-without-explicit-export",
                Options = new OracleOptions { Jsx = (int)JsxEmit.ReactJSX },
                Files =
                [
                    new OracleFile
                    {
                        Name = "/src/auto-script.tsx",
                        Text = "const view = <div>auto</div>;\nconsole.log(view);\n",
                    },
                ],
            },
            new EmitCase
            {
                Name = "tsx-automatic-classic-override-pragma",
                Options = new OracleOptions { Jsx = (int)JsxEmit.ReactJSX },
                Files =
                [
                    new OracleFile
                    {
                        Name = "/src/override.tsx",
                        Text = """
                            /** @jsxRuntime classic */
                            /** @jsx h */
                            export const el = <div />;
                            """,
                    },
                ],
            },
            new EmitCase
            {
                Name = "tsx-automatic-name-collisions",
                Options = new OracleOptions { Jsx = (int)JsxEmit.ReactJSX },
                Files =
                [
                    new OracleFile
                    {
                        Name = "/src/collision.tsx",
                        Text = """
                            const _jsx = "local-jsx";
                            const _jsxs = "local-jsxs";
                            const _Fragment = "local-fragment";
                            export const view = <><span>{_jsx}</span><span>{_jsxs}</span></>;
                            export const fragment = _Fragment;
                            """,
                    },
                ],
            },
            new EmitCase
            {
                Name = "tsx-automatic-pragmas",
                Options = new OracleOptions { Jsx = (int)JsxEmit.React },
                Files =
                [
                    new OracleFile
                    {
                        Name = "/src/auto-pragma.tsx",
                        Text = """
                            /** @jsxRuntime automatic */
                            /** @jsxImportSource @emotion/react */
                            export const el = <span>style</span>;
                            """,
                    },
                ],
            },
            new EmitCase
            {
                Name = "tsx-automatic-dev-sourcemap",
                Options = new OracleOptions
                {
                    Jsx = (int)JsxEmit.ReactJSXDev,
                    SourceMap = true,
                },
                Files =
                [
                    new OracleFile
                    {
                        Name = "/src/dev.tsx",
                        Text = """
                            export function render(name: string) {
                              const el = <main id="app">
                                <h1>Hello {name}</h1>
                              </main>;
                              return el;
                            }
                            """,
                    },
                ],
                CaptureWithCallback = true,
            },
            new EmitCase
            {
                Name = "tsx-classic-sourcemap-inline-sources",
                Options = new OracleOptions
                {
                    Jsx = (int)JsxEmit.React,
                    SourceMap = true,
                    InlineSources = true,
                },
                Files =
                [
                    new OracleFile
                    {
                        Name = "/src/view.tsx",
                        Text = """
                            interface Props { label: string; }
                            const props: Props = { label: "A&B" };
                            export const view = <button disabled={false} data-label={props.label}>{props.label}</button>;
                            """,
                    },
                ],
                CaptureWithCallback = true,
            },
            new EmitCase
            {
                Name = "tsx-automatic-inline-sourcemap",
                Options = new OracleOptions
                {
                    Jsx = (int)JsxEmit.ReactJSX,
                    InlineSourceMap = true,
                    InlineSources = true,
                },
                Files =
                [
                    new OracleFile
                    {
                        Name = "/src/inline-auto.tsx",
                        Text = "export const el = <><span>α</span><span>β</span></>;\n",
                    },
                ],
                CaptureWithCallback = true,
            },
            new EmitCase
            {
                Name = "tsx-multifile-modules-sourcemap",
                Options = new OracleOptions
                {
                    Jsx = (int)JsxEmit.ReactJSX,
                    VerbatimModuleSyntax = true,
                    SourceMap = true,
                    OutDir = "/out",
                    NewLine = (int)NewLineKind.LF,
                },
                Files =
                [
                    new OracleFile
                    {
                        Name = "/src/dep.tsx",
                        Text = "export const label: string = \"dep\";\nexport const icon = <b>!</b>;\n",
                    },
                    new OracleFile
                    {
                        Name = "/src/view.tsx",
                        Text = "import { label } from \"./dep\";\nexport const view = <span>{label}</span>;\n",
                    },
                ],
                CaptureWithCallback = true,
            },
            new EmitCase
            {
                Name = "runtime-enum-verbatim",
                Options = new OracleOptions
                {
                    VerbatimModuleSyntax = true,
                    NewLine = (int)NewLineKind.LF,
                },
                Files =
                [
                    new OracleFile
                    {
                        Name = "/src/runtime-enum.ts",
                        Text = """
                            export enum Direction {
                              Up,
                              Down = 10,
                              Left = Down + 2,
                              Alias = Left,
                              Neg = -1,
                              AfterNeg,
                            }
                            export enum Label { A = "a", B = "b" + "c" }
                            export const picked = Direction.Left + Direction.Up;
                            """,
                    },
                ],
            },
            new EmitCase
            {
                Name = "runtime-namespace-verbatim",
                Options = new OracleOptions
                {
                    VerbatimModuleSyntax = true,
                    NewLine = (int)NewLineKind.LF,
                },
                Files =
                [
                    new OracleFile
                    {
                        Name = "/src/runtime-ns.ts",
                        Text = """
                            namespace Outer.Inner {
                              export const n = 1;
                              export let m = n + 1;
                              export function f(): number { return m; }
                              export class C { value = f(); }
                              export enum E { A, B }
                            }
                            namespace Types { export interface Shape { x: number } }
                            declare namespace Ambient { const hidden: string; }
                            console.log(Outer.Inner.n, Outer.Inner.C, Outer.Inner.E.B);
                            """,
                    },
                ],
            },
            new EmitCase
            {
                Name = "runtime-parameter-properties-verbatim",
                Options = new OracleOptions
                {
                    VerbatimModuleSyntax = true,
                    NewLine = (int)NewLineKind.LF,
                },
                Files =
                [
                    new OracleFile
                    {
                        Name = "/src/runtime-params.ts",
                        Text = """
                            class Base { constructor(public a: number) {} }
                            class Derived extends Base {
                              constructor(public b: number, private readonly c = 3) {
                                const prefix = 1;
                                super(prefix + b);
                                console.log(b, c);
                              }
                            }
                            new Derived(2);
                            """,
                    },
                ],
            },
            new EmitCase
            {
                Name = "runtime-jsx-tsx-verbatim",
                Options = new OracleOptions
                {
                    Jsx = (int)JsxEmit.ReactJSX,
                    VerbatimModuleSyntax = true,
                    NewLine = (int)NewLineKind.LF,
                },
                Files =
                [
                    new OracleFile
                    {
                        Name = "/src/runtime-jsx.tsx",
                        Text = """
                            export enum Tone { Plain, Strong }
                            export class Badge {
                              constructor(public tone: Tone, public label: string) {}
                              render() { return <span data-tone={this.tone}>{this.label}</span>; }
                            }
                            export const view = new Badge(Tone.Strong, "hello").render();
                            """,
                    },
                ],
            },
            new EmitCase
            {
                Name = "runtime-external-sourcemap-verbatim",
                Options = new OracleOptions
                {
                    VerbatimModuleSyntax = true,
                    SourceMap = true,
                    InlineSources = true,
                    NewLine = (int)NewLineKind.LF,
                },
                Files =
                [
                    new OracleFile
                    {
                        Name = "/src/runtime-map.ts",
                        Text = """
                            export enum Mode { Read, Write }
                            namespace RuntimeSpace { export const flag = Mode.Write; }
                            export class Holder {
                              constructor(public mode: Mode = RuntimeSpace.flag) {}
                            }
                            """,
                    },
                ],
                CaptureWithCallback = true,
            },
            new EmitCase
            {
                Name = "runtime-inline-sourcemap-unicode-verbatim",
                Options = new OracleOptions
                {
                    VerbatimModuleSyntax = true,
                    InlineSourceMap = true,
                    InlineSources = true,
                    NewLine = (int)NewLineKind.LF,
                },
                Files =
                [
                    new OracleFile
                    {
                        Name = "/src/runtime-inline-map.ts",
                        Text = "/* 中文😀 */ export enum Edge { A = 3, B = A + 1 }\n",
                    },
                ],
                CaptureWithCallback = true,
            },
        ];
    }

    private static int RunUnsupportedChecks()
    {
        List<(EmitCase Case, string ExpectedText)> cases =
        [
            (
                new EmitCase
                {
                    Name = "unsupported-enum-nonverbatim",
                    Files = [new OracleFile { Name = "/src/enum.ts", Text = "enum Color { Red, Blue }\nconst c: Color = Color.Red;\n" }],
                },
                "enum"),
            (
                new EmitCase
                {
                    Name = "unsupported-namespace-nonverbatim",
                    Files = [new OracleFile { Name = "/src/ns.ts", Text = "namespace Runtime { export const value: number = 1; }\n" }],
                },
                "namespace"),
            (
                new EmitCase
                {
                    Name = "unsupported-parameter-property-nonverbatim",
                    Files = [new OracleFile { Name = "/src/param.ts", Text = "class C { constructor(public value: number) {} }\n" }],
                },
                "Parameter properties"),
            (
                new EmitCase
                {
                    Name = "unsupported-verbatim-namespace-destructuring",
                    Options = new OracleOptions { VerbatimModuleSyntax = true },
                    Files =
                    [
                        new OracleFile
                        {
                            Name = "/src/namespace-destructuring.ts",
                            Text = "namespace N { export const { a } = { a: 1 }; }\n",
                        },
                    ],
                },
                "binding-pattern"),
            (
                new EmitCase
                {
                    Name = "unsupported-decorator",
                    Files = [new OracleFile { Name = "/src/decorator.ts", Text = "@sealed\nclass C {}\n" }],
                },
                "decorator"),
            (
                new EmitCase
                {
                    Name = "unsupported-import-module",
                    Files =
                    [
                        new OracleFile
                        {
                            Name = "/src/import.ts",
                            Text = "import { value } from \"./other\";\nconst result: number = value;\n",
                        },
                    ],
                },
                "checker reference data"),
            (
                new EmitCase
                {
                    Name = "unsupported-default-import-nonverbatim",
                    Files = [new OracleFile { Name = "/src/default-import.ts", Text = "import value from \"./other\";\n" }],
                },
                "checker reference data"),
            (
                new EmitCase
                {
                    Name = "unsupported-namespace-import-nonverbatim",
                    Files = [new OracleFile { Name = "/src/namespace-import.ts", Text = "import * as ns from \"./other\";\n" }],
                },
                "checker reference data"),
            (
                new EmitCase
                {
                    Name = "unsupported-mixed-import-nonverbatim",
                    Files =
                    [
                        new OracleFile
                        {
                            Name = "/src/mixed-import.ts",
                            Text = "import { type Foo, value } from \"./other\";\n",
                        },
                    ],
                },
                "checker reference data"),
            (
                new EmitCase
                {
                    Name = "unsupported-value-reexport-nonverbatim",
                    Files = [new OracleFile { Name = "/src/reexport.ts", Text = "export { value } from \"./other\";\n" }],
                },
                "checker reference data"),
            (
                new EmitCase
                {
                    Name = "unsupported-mixed-reexport-nonverbatim",
                    Files =
                    [
                        new OracleFile
                        {
                            Name = "/src/mixed-reexport.ts",
                            Text = "export { type Foo, value } from \"./other\";\n",
                        },
                    ],
                },
                "checker reference data"),
            (
                new EmitCase
                {
                    Name = "unsupported-local-value-export-nonverbatim",
                    Files =
                    [
                        new OracleFile
                        {
                            Name = "/src/local-value-export.ts",
                            Text = "const value: number = 1;\nexport { value };\n",
                        },
                    ],
                },
                "checker reference data"),
            (
                new EmitCase
                {
                    Name = "unsupported-export-default-expression-nonverbatim",
                    Files =
                    [
                        new OracleFile
                        {
                            Name = "/src/default-expression.ts",
                            Text = "const value: number = 1;\nexport default value;\n",
                        },
                    ],
                },
                "checker reference data"),
            (
                new EmitCase
                {
                    Name = "unsupported-export-equals-nonverbatim",
                    Files =
                    [
                        new OracleFile
                        {
                            Name = "/src/export-equals.ts",
                            Text = "const value: number = 1;\nexport = value;\n",
                        },
                    ],
                },
                "checker reference data"),
            (
                new EmitCase
                {
                    Name = "unsupported-import-equals-nonverbatim",
                    Files =
                    [
                        new OracleFile
                        {
                            Name = "/src/import-equals.ts",
                            Text = "import fs = require(\"fs\");\n",
                        },
                    ],
                },
                "checker reference data"),
            (
                new EmitCase
                {
                    Name = "unsupported-using",
                    Files =
                    [
                        new OracleFile
                        {
                            Name = "/src/using.ts",
                            Text = "using resource: Disposable = make();\n",
                        },
                    ],
                },
                "using"),
            (
                new EmitCase
                {
                    Name = "unsupported-accessor",
                    Files = [new OracleFile { Name = "/src/accessor.ts", Text = "class C { accessor value: number = 1; }\n" }],
                },
                "Auto-accessor"),
            (
                new EmitCase
                {
                    Name = "unsupported-declaration",
                    Files = [new OracleFile { Name = "/src/decl.ts", Text = "const x: number = 1;\n" }],
                    UnsupportedOption = "declaration",
                },
                "Declaration"),
            (
                new EmitCase
                {
                    Name = "unsupported-target",
                    Options = new OracleOptions { Target = (int)ScriptTarget.ES2022 },
                    Files = [new OracleFile { Name = "/src/target.ts", Text = "const x: number = 1;\n" }],
                },
                "ESNext emit target"),
            (
                new EmitCase
                {
                    Name = "unsupported-module",
                    Options = new OracleOptions { Module = (int)ModuleKind.CommonJS },
                    Files = [new OracleFile { Name = "/src/module.ts", Text = "const x: number = 1;\n" }],
                },
                "ESNext module"),
            (
                new EmitCase
                {
                    Name = "unsupported-jsx-target",
                    Options = new OracleOptions
                    {
                        Jsx = (int)JsxEmit.React,
                        Target = (int)ScriptTarget.ES2022,
                    },
                    Files = [new OracleFile { Name = "/src/view.tsx", Text = "const x = <div />;\n" }],
                },
                "ESNext emit target"),
            (
                new EmitCase
                {
                    Name = "unsupported-jsx-preserve",
                    Options = new OracleOptions { Jsx = (int)JsxEmit.Preserve },
                    Files = [new OracleFile { Name = "/src/view.tsx", Text = "const x = <div />;\n" }],
                },
                "JSX emit mode Preserve"),
            (
                new EmitCase
                {
                    Name = "unsupported-jsx-react-native",
                    Options = new OracleOptions { Jsx = (int)JsxEmit.ReactNative },
                    Files = [new OracleFile { Name = "/src/view.tsx", Text = "const x = <div />;\n" }],
                },
                "JSX emit mode ReactNative"),
            (
                new EmitCase
                {
                    Name = "unsupported-tsx-without-jsx-option",
                    Files = [new OracleFile { Name = "/src/view.tsx", Text = "const x = <div />;\n" }],
                },
                "TSX source"),
            (
                new EmitCase
                {
                    Name = "unsupported-dts-only",
                    Files = [new OracleFile { Name = "/src/dts.ts", Text = "const x: number = 1;\n" }],
                    EmitOnly = (byte)EmitOnly.OnlyDts,
                },
                "OnlyDts"),
            (
                new EmitCase
                {
                    Name = "unsupported-noemit-on-error",
                    Files = [new OracleFile { Name = "/src/error.ts", Text = "const x: number = 1;\n" }],
                    UnsupportedOption = "noEmitOnError",
                },
                "NoEmitOnError"),
            (
                new EmitCase
                {
                    Name = "unsupported-js-source",
                    Files = [new OracleFile { Name = "/src/plain.js", Text = "console.log(1);\n" }],
                },
                "ScriptKind.TS"),
            (
                new EmitCase
                {
                    Name = "unsupported-module-extension",
                    Files = [new OracleFile { Name = "/src/module.cts", Text = "const value: number = 1;\n" }],
                },
                ".ts, .mts"),
            (
                new EmitCase
                {
                    Name = "unsupported-incremental",
                    Files = [new OracleFile { Name = "/src/incremental.ts", Text = "const value: number = 1;\n" }],
                    UnsupportedOption = "incremental",
                },
                "Incremental"),
        ];

        int checks = 0;
        foreach ((EmitCase emitCase, string expectedText) in cases)
        {
            try
            {
                _ = RunLocal(emitCase);
                throw new InvalidOperationException(
                    $"Expected unsupported failure for {emitCase.Name}, but emit succeeded.");
            }
            catch (EmitUnsupportedException exception)
            {
                if (!exception.Message.Contains(expectedText, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException(
                        $"Unsupported failure for {emitCase.Name} did not mention '{expectedText}': {exception.Message}");
                }
            }

            checks++;
        }

        // A later unsupported file must fail before any earlier output is written.
        var atomicCase = new EmitCase
        {
            Name = "unsupported-atomic-preflight",
            Options = new OracleOptions { OutDir = "/out" },
            Files =
            [
                new OracleFile { Name = "/src/a.ts", Text = "const a: number = 1;\n" },
                new OracleFile { Name = "/src/b.ts", Text = "enum Blocked { A }\n" },
            ],
        };
        AtomicUnsupportedCheck(atomicCase);
        checks++;
        return checks;
    }

    private static void AtomicUnsupportedCheck(EmitCase emitCase)
    {
        CompilerOptions options = CreateCompilerOptions(emitCase);
        SourceFile[] sourceFiles = ParseSources(emitCase, options);
        var host = CreateHost(emitCase, options, sourceFiles);
        var callbacks = new List<CapturedWrite>();
        try
        {
            _ = EmitterDriver.Emit(
                host,
                CancellationToken.None,
                new EmitOptions
                {
                    WriteFile = CaptureWrite(callbacks),
                });
            throw new InvalidOperationException("Expected atomic unsupported failure.");
        }
        catch (EmitUnsupportedException)
        {
        }

        if (callbacks.Count != 0)
        {
            throw new InvalidOperationException("Unsupported emit wrote output before failing.");
        }
    }

    private static void RunBehaviorChecks()
    {
        var callbackCase = new EmitCase
        {
            Name = "callback-order",
            Options = new OracleOptions { OutDir = "/out", NewLine = (int)NewLineKind.LF },
            Files =
            [
                new OracleFile { Name = "/src/one.ts", Text = "const one: number = 1;\n" },
                new OracleFile { Name = "/src/two.ts", Text = "const two: number = 2;\n" },
            ],
        };
        CompilerOptions options = CreateCompilerOptions(callbackCase);
        SourceFile[] sourceFiles = ParseSources(callbackCase, options);
        var host = CreateHost(callbackCase, options, sourceFiles);
        var callbacks = new List<CapturedWrite>();
        EmitResult? result = EmitterDriver.Emit(
            host,
            CancellationToken.None,
            new EmitOptions { WriteFile = CaptureWrite(callbacks) });
        Require(result is not null, "Callback emit returned null.");
        Require(callbacks.Count == 2, "Callback emit did not write both files.");
        Require(callbacks[0].FileName.AsString() == "/out/two.js", "First callback path/order mismatch.");
        Require(callbacks[1].FileName.AsString() == "/out/one.js", "Second callback path/order mismatch.");
        for (int index = 0; index < callbacks.Count; index++)
        {
            CapturedWrite write = callbacks[index];
            Require(write.Data.SourceMapUrlPos == -1, "Callback source-map URL position must be -1.");
            Require(ReferenceEquals(write.Data.SourceFile, sourceFiles[1 - index]), "Callback source-file identity mismatch.");
            Require(write.Data.Diagnostics.Length == 0, "Callback diagnostics snapshot must be empty on success.");
        }

        Require(result!.EmittedFiles.Count == 2, "Callback result emitted-file count mismatch.");
        Require(result.EmittedFiles[0].AsString() == "/out/one.js" &&
            result.EmittedFiles[1].AsString() == "/out/two.js",
            "Combined EmitResult must preserve source-file order.");
        Require(!host.TryGetOutput(new RootedFilePath("/out/one.js"), out _), "Callback write unexpectedly reached host storage.");

        var blockedCase = new EmitCase
        {
            Name = "blocked-output",
            Options = new OracleOptions { OutDir = "/out" },
            Files = [new OracleFile { Name = "/src/blocked.ts", Text = "const blocked: number = 1;\n" }],
            BlockedFiles = ["/out/blocked.js"],
        };
        LocalRun blocked = RunLocal(blockedCase);
        Require(blocked.Outcome.Skipped, "Blocked output did not mark EmitSkipped.");
        Require(blocked.Outcome.Files.Count == 0, "Blocked output was written.");
        Require(blocked.Callbacks.Count == 0, "Blocked output invoked WriteFile.");

        var blockedUnsupportedCase = new EmitCase
        {
            Name = "blocked-unsupported-syntax",
            Options = new OracleOptions { OutDir = "/out" },
            Files = [new OracleFile { Name = "/src/blocked-enum.ts", Text = "enum Blocked { A }\n" }],
            BlockedFiles = ["/out/blocked-enum.js"],
        };
        LocalRun blockedUnsupported = RunLocal(blockedUnsupportedCase);
        Require(blockedUnsupported.Outcome.Skipped, "Blocked unsupported syntax did not mark EmitSkipped.");
        Require(blockedUnsupported.Outcome.Files.Count == 0, "Blocked unsupported syntax was written.");

        CompilerOptions cancelOptions = CreateCompilerOptions(callbackCase);
        SourceFile[] cancelFiles = ParseSources(callbackCase, cancelOptions);
        var cancelHost = CreateHost(callbackCase, cancelOptions, cancelFiles);
        using var source = new CancellationTokenSource();
        source.Cancel();
        var cancelCallbacks = new List<CapturedWrite>();
        EmitResult? cancelled = EmitterDriver.Emit(
            cancelHost,
            source.Token,
            new EmitOptions { WriteFile = CaptureWrite(cancelCallbacks) });
        Require(cancelled is null, "Pre-cancelled emit must return null.");
        Require(cancelCallbacks.Count == 0, "Pre-cancelled emit wrote output.");

        var excludedCase = new EmitCase
        {
            Name = "external-and-reference-filters",
            Options = new OracleOptions { OutDir = "/out" },
            Files =
            [
                new OracleFile { Name = "/src/keep.ts", Text = "const keep: number = 1;\n" },
                new OracleFile { Name = "/src/external.ts", Text = "const external: number = 2;\n" },
                new OracleFile { Name = "/src/reference.ts", Text = "const reference: number = 3;\n" },
            ],
            ExternalFiles = ["/src/external.ts"],
            ProjectReferenceFiles = ["/src/reference.ts"],
        };
        LocalRun excluded = RunLocal(excludedCase);
        Require(excluded.Outcome.Files.Count == 1 && excluded.Outcome.Files[0].Name == "/out/keep.js",
            "External-library or project-reference filtering emitted the wrong file set.");
    }

    private static int CompareOutcome(EmitCase emitCase, LocalOutcome local, OracleResult oracle)
    {
        if (local.Skipped != oracle.Skipped)
        {
            throw new InvalidOperationException(
                $"EmitSkipped mismatch for {emitCase.Name}: local={local.Skipped}, go={oracle.Skipped}.");
        }

        string localCodes = string.Join(',', local.Diagnostics);
        string oracleCodes = string.Join(',', oracle.Diagnostics);
        if (!string.Equals(localCodes, oracleCodes, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Diagnostic-code mismatch for {emitCase.Name}: local=[{localCodes}], go=[{oracleCodes}].");
        }

        string localResultFiles = string.Join('|', local.ResultFiles);
        string oracleResultFiles = string.Join('|', oracle.EmittedFiles);
        if (!string.Equals(localResultFiles, oracleResultFiles, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"EmitResult.EmittedFiles order mismatch for {emitCase.Name}: " +
                $"local=[{localResultFiles}], go=[{oracleResultFiles}].");
        }

        if (local.Files.Count != oracle.Files.Count)
        {
            throw new InvalidOperationException(
                $"Emitted-file count mismatch for {emitCase.Name}: local={local.Files.Count}, go={oracle.Files.Count}.");
        }

        int totalBytes = 0;
        for (int index = 0; index < local.Files.Count; index++)
        {
            LocalOutput localFile = local.Files[index];
            OracleOutput oracleFile = oracle.Files[index];
            byte[] oracleBytes = Convert.FromHexString(oracleFile.TextHex);
            totalBytes += oracleBytes.Length;
            if (!string.Equals(localFile.Name, oracleFile.Name, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"Output path mismatch for {emitCase.Name} at index {index}: local='{localFile.Name}', go='{oracleFile.Name}'.");
            }

            if (!localFile.Bytes.AsSpan().SequenceEqual(oracleBytes))
            {
                throw new InvalidOperationException(BuildByteMismatch(emitCase.Name, localFile, oracleBytes));
            }

            if (localFile.SourceMapUrlPos.HasValue)
            {
                if (localFile.SourceMapUrlPos.Value != oracleFile.SourceMapUrlPos)
                {
                    throw new InvalidOperationException(
                        $"WriteFileData.SourceMapUrlPos mismatch for {emitCase.Name} '{localFile.Name}': " +
                        $"local={localFile.SourceMapUrlPos.Value}, go={oracleFile.SourceMapUrlPos}.");
                }

                if (!string.Equals(localFile.DataSourceFile, oracleFile.DataSourceFile, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        $"WriteFileData.SourceFile mismatch for {emitCase.Name} '{localFile.Name}': " +
                        $"local='{localFile.DataSourceFile}', go='{oracleFile.DataSourceFile}'.");
                }

                string localDataDiagnostics = string.Join(',', localFile.DataDiagnostics!);
                string oracleDataDiagnostics = string.Join(',', oracleFile.DataDiagnostics);
                if (!string.Equals(localDataDiagnostics, oracleDataDiagnostics, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        $"WriteFileData.Diagnostics mismatch for {emitCase.Name} '{localFile.Name}': " +
                        $"local=[{localDataDiagnostics}], go=[{oracleDataDiagnostics}].");
                }
            }
        }

        CompareSourceMaps(emitCase, local.SourceMaps, oracle.SourceMaps);
        VerifyDifferentialInvariants(emitCase, local);
        return totalBytes;
    }

    private static void CompareSourceMaps(
        EmitCase emitCase,
        IReadOnlyList<LocalSourceMapResult> localMaps,
        IReadOnlyList<OracleSourceMapResult> oracleMaps)
    {
        if (localMaps.Count != oracleMaps.Count)
        {
            throw new InvalidOperationException(
                $"EmitResult.SourceMaps count mismatch for {emitCase.Name}: local={localMaps.Count}, go={oracleMaps.Count}.");
        }

        for (int index = 0; index < localMaps.Count; index++)
        {
            LocalSourceMapResult local = localMaps[index];
            OracleSourceMapResult oracle = oracleMaps[index];
            RequireSequenceEqual(emitCase.Name, index, "InputSourceFileNames", local.InputSourceFileNames, oracle.InputSourceFileNames);
            if (!string.Equals(local.GeneratedFile, oracle.GeneratedFile, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"SourceMap[{index}].GeneratedFile mismatch for {emitCase.Name}: " +
                    $"local='{local.GeneratedFile}', go='{oracle.GeneratedFile}'.");
            }

            RawSourceMap localMap = local.SourceMap;
            OracleRawSourceMap oracleMap = oracle.SourceMap;
            if (localMap.Version != oracleMap.Version ||
                !string.Equals(localMap.File, oracleMap.File, StringComparison.Ordinal) ||
                !string.Equals(localMap.SourceRoot, oracleMap.SourceRoot, StringComparison.Ordinal) ||
                !string.Equals(localMap.Mappings, oracleMap.Mappings, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"SourceMap[{index}] scalar fields mismatch for {emitCase.Name}: " +
                    $"local=(version={localMap.Version}, file='{localMap.File}', sourceRoot='{localMap.SourceRoot}', " +
                    $"mappings='{localMap.Mappings}'), go=(version={oracleMap.Version}, file='{oracleMap.File}', " +
                    $"sourceRoot='{oracleMap.SourceRoot}', mappings='{oracleMap.Mappings}').");
            }

            RequireSequenceEqual(emitCase.Name, index, "Sources", localMap.Sources, oracleMap.Sources);
            RequireSequenceEqual(emitCase.Name, index, "Names", localMap.Names, oracleMap.Names);
            if (localMap.SourcesContent is null || oracleMap.SourcesContent is null)
            {
                if (localMap.SourcesContent is not null || oracleMap.SourcesContent is not null)
                {
                    throw new InvalidOperationException(
                        $"SourceMap[{index}].SourcesContent nullness mismatch for {emitCase.Name}.");
                }
            }
            else
            {
                RequireSequenceEqual(
                    emitCase.Name,
                    index,
                    "SourcesContent",
                    localMap.SourcesContent,
                    oracleMap.SourcesContent);
            }
        }
    }

    private static void RequireSequenceEqual<T>(
        string caseName,
        int mapIndex,
        string field,
        IReadOnlyList<T> local,
        IReadOnlyList<T> oracle)
    {
        if (local.Count != oracle.Count)
        {
            throw new InvalidOperationException(
                $"SourceMap[{mapIndex}].{field} length mismatch for {caseName}: local={local.Count}, go={oracle.Count}.");
        }

        for (int index = 0; index < local.Count; index++)
        {
            if (!EqualityComparer<T>.Default.Equals(local[index], oracle[index]))
            {
                throw new InvalidOperationException(
                    $"SourceMap[{mapIndex}].{field}[{index}] mismatch for {caseName}: " +
                    $"local='{local[index]}', go='{oracle[index]}'.");
            }
        }
    }

    private static void VerifyDifferentialInvariants(EmitCase emitCase, LocalOutcome local)
    {
        VerifyJsxInvariants(emitCase, local);
        VerifySourceMapInvariants(emitCase, local);
        string FirstText() => Encoding.UTF8.GetString(local.Files[0].Bytes);

        switch (emitCase.Name)
        {
            case "esnext-preserved-imports-verbatim":
            {
                string text = FirstText();
                Require(text.Contains("import defaultThing, { named as alias } from \"./dep\";", StringComparison.Ordinal),
                    "Verbatim mixed default/named import was not preserved.");
                Require(text.Contains("import * as ns from \"./ns\";", StringComparison.Ordinal),
                    "Verbatim namespace import was not preserved.");
                Require(text.Contains("import \"./side-effect\";", StringComparison.Ordinal),
                    "Verbatim side-effect import was not preserved.");
                Require(text.Contains("export {} from \"./empty\";", StringComparison.Ordinal),
                    "Verbatim empty re-export was not preserved.");
                Require(text.Contains("export { defaultThing, alias, ns };", StringComparison.Ordinal),
                    "Verbatim local named export was not preserved.");
                Require(text.Contains("export * as everything from \"./all\";", StringComparison.Ordinal),
                    "Verbatim namespace re-export was not preserved.");
                break;
            }
            case "esnext-type-only-module-nonverbatim":
            case "esnext-inline-types-nonverbatim":
                Require(FirstText() == "export {};\n", $"{emitCase.Name} did not reduce to synthetic empty export.");
                break;
            case "esnext-type-export-with-runtime-values":
            {
                string text = FirstText();
                Require(text.Contains("export const value = null;", StringComparison.Ordinal),
                    "Runtime value export was not emitted.");
                Require(text.Contains("export class Box {", StringComparison.Ordinal),
                    "Runtime class export was not emitted.");
                Require(!text.Contains("import type", StringComparison.Ordinal) &&
                    !text.Contains("export type", StringComparison.Ordinal),
                    "Type-only module syntax leaked into JavaScript.");
                break;
            }
            case "esnext-inline-types-verbatim":
            {
                string text = FirstText();
                Require(text.Contains("import {} from \"./model\";", StringComparison.Ordinal),
                    "Verbatim inline type-only import did not become empty import.");
                Require(text.Contains("import d, { value } from \"./dep\";", StringComparison.Ordinal),
                    "Verbatim mixed import did not drop only its type specifier.");
                Require(text.Contains("export {} from \"./model\";", StringComparison.Ordinal),
                    "Verbatim inline type-only re-export did not become empty re-export.");
                Require(text.Contains("export { value as renamed } from \"./dep\";", StringComparison.Ordinal),
                    "Verbatim mixed re-export did not drop only its type specifier.");
                Require(text.Contains("export default d(value);", StringComparison.Ordinal),
                    "Verbatim default export expression was not preserved.");
                break;
            }
            case "esnext-empty-export-verbatim":
            {
                string text = FirstText();
                Require(text.StartsWith("export {};\nconst ordered = 1;\n", StringComparison.Ordinal),
                    "Verbatim empty export was not preserved at its source position.");
                Require(!text.Contains("\"use strict\";", StringComparison.Ordinal),
                    "External module unexpectedly received a use-strict prologue.");
                break;
            }
            case "esnext-empty-export-nonverbatim":
            case "esnext-empty-import-nonverbatim":
            case "esnext-empty-reexport-nonverbatim":
                Require(FirstText() == "export {};\n",
                    $"{emitCase.Name} did not emit the upstream synthetic empty export.");
                break;
            case "esnext-empty-export-middle-nonverbatim":
                Require(FirstText() == "const ordered = 1;\nexport {};\n",
                    "Empty export was not elided and restored at the end like upstream.");
                break;
            case "esnext-side-effect-star-reexports":
            {
                string text = FirstText();
                Require(text.Contains("import \"./side-effect\";", StringComparison.Ordinal),
                    "Side-effect import was not preserved.");
                Require(text.Contains("export * from \"./all\";", StringComparison.Ordinal) &&
                    text.Contains("export * as grouped from \"./grouped\";", StringComparison.Ordinal),
                    "Star or namespace re-export was not preserved.");
                break;
            }
            case "esnext-default-declarations":
                Require(FirstText().Contains("export default class Box", StringComparison.Ordinal) &&
                    FirstText().Contains("export function make", StringComparison.Ordinal),
                    "Exported declarations were not preserved.");
                break;
            case "esnext-import-meta-dynamic":
                Require(FirstText().Contains("import.meta.url", StringComparison.Ordinal) &&
                    FirstText().Contains("import(\"./dynamic\")", StringComparison.Ordinal),
                    "import.meta or dynamic import was not preserved.");
                break;
            case "esnext-import-equals-export-equals-verbatim":
                Require(FirstText() == "export {};\n", "ESNext import=/export= were not elided into empty export.");
                break;
            case "esnext-mts-forced-module":
                Require(local.Files.Count == 1 && local.Files[0].Name == "/out/native.mjs",
                    ".mts output path did not map to .mjs.");
                Require(FirstText().Contains("export {};", StringComparison.Ordinal),
                    ".mts forced module did not retain its module marker.");
                break;
            case "esnext-force-module-detection":
                Require(FirstText().Contains("export {};", StringComparison.Ordinal) &&
                    !FirstText().Contains("\"use strict\";", StringComparison.Ordinal),
                    "Forced module detection did not emit an external module.");
                break;
            case "esnext-multifile-modules-outdir":
                Require(local.Files.Count == 2 && local.Files[0].Name == "/out/main.js" &&
                    local.Files[1].Name == "/out/dep.js",
                    "Multi-file module write order did not match reverse single-threaded emit.");
                break;
            case "esnext-isolated-script":
                Require(FirstText().StartsWith("\"use strict\";\n", StringComparison.Ordinal),
                    "Isolated global script did not receive a use-strict prologue.");
                break;
            case "runtime-enum-verbatim":
            {
                string text = FirstText();
                Require(text.Contains("Direction[Direction[\"Left\"] = 12] = \"Left\";", StringComparison.Ordinal),
                    "Runtime enum checker-evaluated member value was not lowered.");
                Require(text.Contains("Label[\"B\"] = \"bc\";", StringComparison.Ordinal),
                    "Runtime string enum constant folding was not lowered.");
                Require(!text.Contains("export enum", StringComparison.Ordinal),
                    "Enum declaration leaked into JavaScript.");
                break;
            }
            case "runtime-namespace-verbatim":
            {
                string text = FirstText();
                Require(text.Contains("Outer.Inner", StringComparison.Ordinal) &&
                    text.Contains("Inner.E", StringComparison.Ordinal),
                    "Instantiated namespace exports were not lowered.");
                Require(!text.Contains("interface Shape", StringComparison.Ordinal) &&
                    !text.Contains("declare namespace", StringComparison.Ordinal),
                    "Type-only or ambient namespace survived runtime emit.");
                break;
            }
            case "runtime-parameter-properties-verbatim":
            {
                string text = FirstText();
                int superIndex = text.IndexOf("super(prefix + b);", StringComparison.Ordinal);
                int bIndex = text.IndexOf("this.b = b;", StringComparison.Ordinal);
                int cIndex = text.IndexOf("this.c = c;", StringComparison.Ordinal);
                Require(superIndex >= 0 && bIndex > superIndex && cIndex > bIndex,
                    "Parameter-property assignments were not inserted after super in source order.");
                Require(!text.Contains("private readonly c", StringComparison.Ordinal),
                    "Parameter-property modifiers leaked into JavaScript.");
                break;
            }
            case "runtime-jsx-tsx-verbatim":
            {
                string text = FirstText();
                Require(text.Contains("from \"react/jsx-runtime\"", StringComparison.Ordinal) &&
                    !text.Contains("<span", StringComparison.Ordinal),
                    "Runtime-before-JSX TSX transform did not lower JSX with automatic runtime.");
                Require(text.Contains("this.tone = tone;", StringComparison.Ordinal) &&
                    text.Contains("this.label = label;", StringComparison.Ordinal) &&
                    !text.Contains("export enum", StringComparison.Ordinal),
                    "Runtime syntax was not lowered before JSX in TSX output.");
                break;
            }
            case "runtime-external-sourcemap-verbatim":
            {
                string js = OutputText(FindOutput(local, "/src/runtime-map.js"));
                Require(local.Files.Count == 2 && local.SourceMaps.Count == 1 &&
                    local.SourceMaps[0].SourceMap.Mappings.Length > 0 &&
                    js.Contains("//# sourceMappingURL=runtime-map.js.map", StringComparison.Ordinal),
                    "Runtime enum/namespace/parameter-property source map output mismatch.");
                break;
            }
            case "runtime-inline-sourcemap-unicode-verbatim":
                Require(local.Files.Count == 1 && local.SourceMaps.Count == 1 &&
                    FirstText().Contains("//# sourceMappingURL=data:application/json;base64,", StringComparison.Ordinal) &&
                    FirstText().Contains("Edge[Edge[\"B\"] = 4] = \"B\";", StringComparison.Ordinal),
                    "Unicode runtime enum inline source map output mismatch.");
                break;
        }
    }

    private static void VerifyJsxInvariants(EmitCase emitCase, LocalOutcome local)
    {
        switch (emitCase.Name)
        {
            case "tsx-classic-basic":
            {
                string text = OutputText(FindOutput(local, "/src/basic.js"));
                Require(text.StartsWith("\"use strict\";\n", StringComparison.Ordinal),
                    "Classic TSX script did not receive a use-strict prologue.");
                Require(text.Contains("React.createElement(\"section\"", StringComparison.Ordinal) &&
                    text.Contains("React.createElement(\"h1\"", StringComparison.Ordinal) &&
                    text.Contains("className: \"title\"", StringComparison.Ordinal),
                    "Classic TSX element/attribute lowering mismatch.");
                Require(text.Contains("\"Hello \"", StringComparison.Ordinal) &&
                    text.Contains("\"One & two\"", StringComparison.Ordinal),
                    "Classic TSX child whitespace or entity decoding mismatch.");
                Require(text.Contains("\"aria-hidden\": true", StringComparison.Ordinal) &&
                    text.Contains("\"xlink:href\": \"#icon\"", StringComparison.Ordinal),
                    "Hyphenated or namespaced JSX attribute mismatch.");
                Require(!text.Contains("<section", StringComparison.Ordinal),
                    "Raw JSX leaked into classic JavaScript output.");
                break;
            }
            case "tsx-classic-fragment-qualified-factory":
            {
                string text = OutputText(FindOutput(local, "/src/factory.js"));
                Require(text.Contains("app.h(app.Frag, null", StringComparison.Ordinal) &&
                    text.Contains("app.h(\"span\"", StringComparison.Ordinal) &&
                    text.Contains("\"A\"", StringComparison.Ordinal) &&
                    text.Contains("\"B\"", StringComparison.Ordinal),
                    "Qualified classic factory or fragment lowering mismatch.");
                Require(!text.Contains("React.createElement", StringComparison.Ordinal),
                    "Default React factory leaked past configured qualified factory.");
                break;
            }
            case "tsx-classic-pragmas":
            {
                string text = OutputText(FindOutput(local, "/src/pragma.js"));
                Require(text.Contains("dom(Frag, null", StringComparison.Ordinal) &&
                    text.Contains("dom(\"div\"", StringComparison.Ordinal) &&
                    text.Contains("key: \"k\"", StringComparison.Ordinal) &&
                    text.Contains("...props", StringComparison.Ordinal),
                    "@jsx/@jsxFrag pragma entities or spread props mismatch.");
                Require(!text.Contains("React.createElement", StringComparison.Ordinal),
                    "Default factory was used despite @jsx pragma.");
                break;
            }
            case "tsx-classic-react-namespace":
            {
                string text = OutputText(FindOutput(local, "/src/namespace.js"));
                Require(text.Contains("Preact.createElement(Preact.Fragment, null", StringComparison.Ordinal) &&
                    text.Contains("Preact.createElement(\"div\", null)", StringComparison.Ordinal),
                    "ReactNamespace fallback did not lower factory and fragment.");
                break;
            }
            case "tsx-classic-module-verbatim":
            {
                string text = OutputText(FindOutput(local, "/src/view.js"));
                Require(text.Contains("import React from \"react\";", StringComparison.Ordinal) &&
                    text.Contains("export const renderItem", StringComparison.Ordinal) &&
                    text.Contains("React.createElement(\"li\"", StringComparison.Ordinal) &&
                    text.Contains("key: item.id", StringComparison.Ordinal) &&
                    text.Contains("item.name", StringComparison.Ordinal),
                    "Classic TSX module output or verbatim React import mismatch.");
                Require(!text.Contains("interface Item", StringComparison.Ordinal) &&
                    !text.Contains("\"use strict\";", StringComparison.Ordinal),
                    "Classic TSX module retained TypeScript syntax or added strict prologue.");
                break;
            }
            case "tsx-automatic-module":
            {
                string text = OutputText(FindOutput(local, "/src/auto.js"));
                Require(text.Contains("from \"react/jsx-runtime\"", StringComparison.Ordinal) &&
                    text.Contains("jsxs as _jsxs", StringComparison.Ordinal) &&
                    text.Contains("_jsxs(\"section\"", StringComparison.Ordinal) &&
                    text.Contains("title: \"x\"", StringComparison.Ordinal),
                    "Automatic JSX runtime lowering/import mismatch.");
                Require(!text.Contains("\"use strict\";", StringComparison.Ordinal),
                    "Automatic JSX external module received a strict prologue.");
                break;
            }
            case "tsx-automatic-key-after-spread":
            {
                string text = OutputText(FindOutput(local, "/src/spread.js"));
                Require(text.Contains("from \"react/jsx-runtime\"", StringComparison.Ordinal) &&
                    text.Contains("from \"react\"", StringComparison.Ordinal) &&
                    text.Contains("createElement as _createElement", StringComparison.Ordinal) &&
                    text.Contains("Fragment", StringComparison.Ordinal) &&
                    text.Contains("...props", StringComparison.Ordinal) &&
                    text.Contains("key: \"stable\"", StringComparison.Ordinal),
                    "Automatic JSX key-after-spread createElement fallback mismatch.");
                break;
            }
            case "tsx-automatic-import-source":
                Require(OutputText(FindOutput(local, "/src/preact.js")).Contains(
                        "from \"preact/jsx-runtime\"", StringComparison.Ordinal),
                    "JsxImportSource did not select preact/jsx-runtime.");
                break;
            case "tsx-automatic-without-explicit-export":
            {
                string text = OutputText(FindOutput(local, "/src/auto-script.js"));
                Require(text.Contains("from \"react/jsx-runtime\"", StringComparison.Ordinal) &&
                    text.Contains("_jsx(\"div\"", StringComparison.Ordinal) &&
                    !text.Contains("\"use strict\";", StringComparison.Ordinal),
                    "Automatic JSX tag did not retain an external-module runtime import.");
                break;
            }
            case "tsx-automatic-classic-override-pragma":
            {
                string text = OutputText(FindOutput(local, "/src/override.js"));
                Require(text.Contains("export const el = h(\"div\", null)", StringComparison.Ordinal) &&
                    !text.Contains("react/jsx-runtime", StringComparison.Ordinal),
                    "@jsxRuntime classic did not override automatic runtime mode.");
                break;
            }
            case "tsx-automatic-name-collisions":
            {
                string text = OutputText(FindOutput(local, "/src/collision.js"));
                Require(text.Contains("from \"react/jsx-runtime\"", StringComparison.Ordinal) &&
                    text.Contains("\"local-jsx\"", StringComparison.Ordinal) &&
                    text.Contains("\"local-jsxs\"", StringComparison.Ordinal) &&
                    text.Contains("\"local-fragment\"", StringComparison.Ordinal) &&
                    text.Contains(" as _", StringComparison.Ordinal),
                    "Automatic runtime imports did not avoid local identifier collisions.");
                break;
            }
            case "tsx-automatic-pragmas":
                Require(OutputText(FindOutput(local, "/src/auto-pragma.js")).Contains(
                        "from \"@emotion/react/jsx-runtime\"", StringComparison.Ordinal),
                    "Automatic JSX pragmas did not select the pragma import source.");
                break;
            case "tsx-automatic-dev-sourcemap":
            {
                Require(local.Files.Count == 2 &&
                    local.Files[0].Name == "/src/dev.js.map" &&
                    local.Files[1].Name == "/src/dev.js",
                    "Dev JSX source-map write order mismatch.");
                LocalOutput jsOutput = local.Files[1];
                string js = OutputText(jsOutput);
                Require(js.Contains("from \"react/jsx-dev-runtime\"", StringComparison.Ordinal) &&
                    js.Contains("const _jsxFileName = \"/src/dev.tsx\";", StringComparison.Ordinal) &&
                    js.Contains("_jsxDEV(\"main\"", StringComparison.Ordinal) &&
                    js.Contains("fileName: _jsxFileName", StringComparison.Ordinal) &&
                    js.Contains("lineNumber:", StringComparison.Ordinal) &&
                    js.Contains("columnNumber:", StringComparison.Ordinal),
                    "ReactJSXDev runtime, filename variable, or source location mismatch.");
                Require(js.Contains("//# sourceMappingURL=dev.js.map", StringComparison.Ordinal) &&
                    jsOutput.SourceMapUrlPos == FindUtf8Offset(jsOutput.Bytes, "//# sourceMappingURL="),
                    "Dev JSX sourceMappingURL or byte position mismatch.");
                Require(local.SourceMaps.Count == 1 &&
                    local.SourceMaps[0].GeneratedFile == "/src/dev.js" &&
                    SequenceEqual(local.SourceMaps[0].InputSourceFileNames, ["/src/dev.tsx"]) &&
                    SequenceEqual(local.SourceMaps[0].SourceMap.Sources, ["dev.tsx"]),
                    "Dev JSX structured source-map association mismatch.");
                break;
            }
            case "tsx-classic-sourcemap-inline-sources":
            {
                Require(local.Files.Count == 2 && local.Files[0].Name == "/src/view.js.map",
                    "Classic TSX external map write order mismatch.");
                string js = OutputText(local.Files[1]);
                string mapText = OutputText(local.Files[0]);
                Require(js.Contains("React.createElement(\"button\"", StringComparison.Ordinal) &&
                    js.Contains("//# sourceMappingURL=view.js.map", StringComparison.Ordinal),
                    "Classic TSX source JS or URL mismatch.");
                Require(local.SourceMaps.Count == 1 &&
                    SequenceEqual(local.SourceMaps[0].SourceMap.Sources, ["view.tsx"]) &&
                    local.SourceMaps[0].SourceMap.SourcesContent is [string sourceContent] &&
                    sourceContent.Contains("export const view = <button", StringComparison.Ordinal),
                    "Classic TSX inlineSources content mismatch.");
                Require(mapText.Contains("A&B", StringComparison.Ordinal) &&
                    !mapText.Contains("\\u0026", StringComparison.Ordinal),
                    "TSX map JSON did not preserve minimal RFC 8785 escaping.");
                break;
            }
            case "tsx-automatic-inline-sourcemap":
            {
                Require(local.Files.Count == 1 && local.Files[0].Name == "/src/inline-auto.js",
                    "Inline automatic TSX map unexpectedly wrote an external map.");
                string js = OutputText(local.Files[0]);
                Require(js.Contains("from \"react/jsx-runtime\"", StringComparison.Ordinal) &&
                    js.Contains("//# sourceMappingURL=data:application/json;base64,", StringComparison.Ordinal),
                    "Automatic TSX inline source map URL missing.");
                string mapJson = DecodeInlineSourceMap(js);
                Require(mapJson.Contains("inline-auto.tsx", StringComparison.Ordinal) &&
                    mapJson.Contains("<><span>α</span><span>β</span></>", StringComparison.Ordinal),
                    "Automatic TSX inline map sources or sourcesContent mismatch.");
                Require(local.SourceMaps.Count == 1 &&
                    local.SourceMaps[0].SourceMap.SourcesContent is [string content] &&
                    content == "export const el = <><span>α</span><span>β</span></>;\n",
                    "Automatic TSX inline map structured source content mismatch.");
                break;
            }
            case "tsx-multifile-modules-sourcemap":
            {
                Require(local.Files.Count == 4 &&
                    local.Files[0].Name == "/out/view.js.map" &&
                    local.Files[1].Name == "/out/view.js" &&
                    local.Files[2].Name == "/out/dep.js.map" &&
                    local.Files[3].Name == "/out/dep.js",
                    "Multi-file TSX source-map callback order mismatch.");
                Require(local.SourceMaps.Count == 2 &&
                    local.SourceMaps[0].GeneratedFile == "/out/dep.js" &&
                    local.SourceMaps[1].GeneratedFile == "/out/view.js" &&
                    SequenceEqual(local.SourceMaps[0].SourceMap.Sources, ["../src/dep.tsx"]) &&
                    SequenceEqual(local.SourceMaps[1].SourceMap.Sources, ["../src/view.tsx"]),
                    "Multi-file TSX source-map paths mismatch.");
                string viewJs = OutputText(FindOutput(local, "/out/view.js"));
                string depJs = OutputText(FindOutput(local, "/out/dep.js"));
                Require(viewJs.Contains("from \"react/jsx-runtime\"", StringComparison.Ordinal) &&
                    viewJs.Contains("import { label } from \"./dep\";", StringComparison.Ordinal) &&
                    viewJs.Contains("export const view", StringComparison.Ordinal) &&
                    depJs.Contains("export const label = \"dep\";", StringComparison.Ordinal) &&
                    depJs.Contains("export const icon = _jsx(\"b\"", StringComparison.Ordinal),
                    "Multi-file TSX module imports/exports mismatch.");
                break;
            }
        }
    }

    private static LocalOutput FindOutput(LocalOutcome local, string fileName)
    {
        foreach (LocalOutput output in local.Files)
        {
            if (string.Equals(output.Name, fileName, StringComparison.Ordinal))
            {
                return output;
            }
        }

        throw new InvalidOperationException("Expected output was not emitted: " + fileName);
    }

    private static void VerifySourceMapInvariants(EmitCase emitCase, LocalOutcome local)
    {
        switch (emitCase.Name)
        {
            case "sourcemap-script-lf":
            {
                Require(local.Files.Count == 2 &&
                    local.Files[0].Name == "/src/main.js.map" &&
                    local.Files[1].Name == "/src/main.js",
                    "External source map write order must be map then JS.");
                LocalOutput jsOutput = local.Files[1];
                string js = OutputText(jsOutput);
                Require(js.Contains("//# sourceMappingURL=main.js.map", StringComparison.Ordinal),
                    "JS output is missing the external source-map URL.");
                Require(jsOutput.SourceMapUrlPos == FindUtf8Offset(jsOutput.Bytes, "//# sourceMappingURL="),
                    "SourceMapUrlPos does not point at the sourceMappingURL comment.");
                Require(local.SourceMaps.Count == 1, "External source map did not populate EmitResult.SourceMaps.");
                RawSourceMap map = local.SourceMaps[0].SourceMap;
                Require(SequenceEqual(local.SourceMaps[0].InputSourceFileNames, ["/src/main.ts"]),
                    "External source map input source names mismatch.");
                Require(map.File == "main.js" && SequenceEqual(map.Sources, ["main.ts"]) && map.Mappings.Length != 0,
                    "External source map structure is incomplete.");
                Require(map.SourcesContent is null && map.SourceRoot.Length == 0,
                    "Default external source map unexpectedly included sourceRoot or sourcesContent.");
                break;
            }
            case "sourcemap-multifile-modules-outdir":
            {
                Require(local.Files.Count == 4 &&
                    local.Files[0].Name == "/out/sub/b.js.map" &&
                    local.Files[1].Name == "/out/sub/b.js" &&
                    local.Files[2].Name == "/out/a.js.map" &&
                    local.Files[3].Name == "/out/a.js",
                    "Multi-file source-map callback order mismatch.");
                Require(SequenceEqual(
                    local.ResultFiles,
                    ["/out/a.js.map", "/out/a.js", "/out/sub/b.js.map", "/out/sub/b.js"]),
                    "Multi-file EmitResult.EmittedFiles order mismatch.");
                Require(local.SourceMaps.Count == 2 &&
                    local.SourceMaps[0].GeneratedFile == "/out/a.js" &&
                    local.SourceMaps[1].GeneratedFile == "/out/sub/b.js",
                    "Multi-file EmitResult.SourceMaps order mismatch.");
                Require(SequenceEqual(local.SourceMaps[0].SourceMap.Sources, ["../src/a.ts"]) &&
                    SequenceEqual(local.SourceMaps[1].SourceMap.Sources, ["../../src/sub/b.ts"]),
                    "Multi-file source-map relative source paths mismatch.");
                Require(OutputText(local.Files[1]).Contains("//# sourceMappingURL=b.js.map", StringComparison.Ordinal) &&
                    OutputText(local.Files[3]).Contains("//# sourceMappingURL=a.js.map", StringComparison.Ordinal),
                    "Multi-file JS sourceMappingURL comments mismatch.");
                break;
            }
            case "sourcemap-source-root-absolute":
                Require(local.SourceMaps.Count == 1 &&
                    local.SourceMaps[0].SourceMap.SourceRoot == "/sources/" &&
                    SequenceEqual(local.SourceMaps[0].SourceMap.Sources, ["main.ts"]),
                    "Absolute sourceRoot configuration was not reflected in the map.");
                Require(OutputText(local.Files[1]).Contains("//# sourceMappingURL=main.js.map", StringComparison.Ordinal),
                    "sourceRoot incorrectly changed the map URL file name.");
                break;
            case "sourcemap-source-root-relative":
                Require(local.Files.Count == 2 && local.Files[0].Name == "/out/main.js.map",
                    "Relative sourceRoot should still write the map next to JS.");
                Require(local.SourceMaps.Count == 1 &&
                    local.SourceMaps[0].SourceMap.SourceRoot == "../sources/" &&
                    SequenceEqual(local.SourceMaps[0].SourceMap.Sources, ["main.ts"]),
                    "Relative sourceRoot normalization or source directory mismatch.");
                Require(OutputText(local.Files[1]).Contains("//# sourceMappingURL=main.js.map", StringComparison.Ordinal),
                    "Relative sourceRoot incorrectly changed the map URL file name.");
                break;
            case "sourcemap-map-root-relative":
                Require(local.Files.Count == 2 && local.Files[0].Name == "/out/main.js.map",
                    "Relative mapRoot should still write the map next to JS.");
                Require(OutputText(local.Files[1]).Contains("//# sourceMappingURL=../src/maps/main.js.map", StringComparison.Ordinal),
                    "Relative mapRoot sourceMappingURL mismatch.");
                Require(local.SourceMaps.Count == 1 &&
                    SequenceEqual(local.SourceMaps[0].SourceMap.Sources, ["../main.ts"]),
                    "Relative mapRoot source directory mismatch.");
                break;
            case "sourcemap-map-root-uri-encoded":
                Require(OutputText(local.Files[1]).Contains("//# sourceMappingURL=../my%20maps/main.js.map", StringComparison.Ordinal),
                    "mapRoot sourceMappingURL did not apply upstream URI encoding.");
                Require(local.SourceMaps.Count == 1 &&
                    SequenceEqual(local.SourceMaps[0].SourceMap.Sources, ["../src/main.ts"]),
                    "URI-encoded mapRoot source directory mismatch.");
                break;
            case "sourcemap-map-root-absolute":
                Require(local.Files.Count == 2 && local.Files[0].Name == "/out/main.js.map",
                    "Absolute mapRoot should still write the map next to JS.");
                Require(OutputText(local.Files[1]).Contains("//# sourceMappingURL=/maps/main.js.map", StringComparison.Ordinal),
                    "Absolute mapRoot sourceMappingURL mismatch.");
                Require(local.SourceMaps.Count == 1 &&
                    SequenceEqual(local.SourceMaps[0].SourceMap.Sources, ["../src/main.ts"]),
                    "Absolute mapRoot source directory mismatch.");
                break;
            case "inline-sourcemap-basic":
            {
                Require(local.Files.Count == 1 && local.Files[0].Name == "/src/main.js",
                    "InlineSourceMap must not write a separate .map file.");
                string js = OutputText(local.Files[0]);
                string inlineJson = DecodeInlineSourceMap(js);
                using JsonDocument document = JsonDocument.Parse(inlineJson);
                JsonElement root = document.RootElement;
                Require(root.GetProperty("version").GetInt32() == 3 &&
                    root.GetProperty("file").GetString() == "main.js" &&
                    root.GetProperty("sources")[0].GetString() == "main.ts" &&
                    root.GetProperty("mappings").GetString() == local.SourceMaps[0].SourceMap.Mappings,
                    "Inline source-map JSON does not match the structured RawSourceMap.");
                Require(!root.TryGetProperty("sourcesContent", out _),
                    "Inline source map unexpectedly included sourcesContent.");
                break;
            }
            case "inline-sourcemap-unicode-sources":
            {
                string inlineJson = DecodeInlineSourceMap(OutputText(local.Files[0]));
                Require(inlineJson.Contains("\"sources\":[\"模块.ts\"]", StringComparison.Ordinal) &&
                    inlineJson.Contains("你好🌍<>&", StringComparison.Ordinal) &&
                    inlineJson.Contains("café", StringComparison.Ordinal),
                    "Inline source map did not preserve UTF-8 module/source content bytes.");
                Require(local.SourceMaps.Count == 1 &&
                    local.SourceMaps[0].SourceMap.SourcesContent is [string content] &&
                    content == "const café: string = \"你好🌍<>&\";\nconsole.log(café);\n",
                    "Inline sourcesContent did not preserve the exact original source text.");
                break;
            }
            case "sourcemap-inline-sources-external":
            {
                Require(local.Files.Count == 2 && local.Files[0].Name == "/src/main.js.map",
                    "External inlineSources map write order mismatch.");
                string mapText = OutputText(local.Files[0]);
                Require(mapText.Contains("\"sourcesContent\":[\"const café: number = 1; // keep\\nconsole.log(café);\\n\"]", StringComparison.Ordinal),
                    "External map sourcesContent bytes or JSON escaping mismatch.");
                Require(local.SourceMaps.Count == 1 && local.SourceMaps[0].SourceMap.SourcesContent is not null,
                    "External map with InlineSources did not retain sourcesContent.");
                break;
            }
            case "inline-sourcemap-over-external":
                Require(local.Files.Count == 1 && local.Files[0].Name == "/src/main.js" &&
                    OutputText(local.Files[0]).Contains("//# sourceMappingURL=data:application/json;base64,", StringComparison.Ordinal),
                    "InlineSourceMap did not take precedence when SourceMap was also enabled.");
                Require(local.SourceMaps.Count == 1, "Inline-precedence emit lost its structured source map.");
                break;
            case "sourcemap-crlf-bom":
            {
                Require(local.Files.Count == 2 && local.Files[0].Name == "/src/bom.js.map",
                    "CRLF+BOM source-map write order mismatch.");
                LocalOutput jsOutput = local.Files[1];
                string js = OutputText(jsOutput);
                Require(jsOutput.Bytes.Length >= 3 &&
                    jsOutput.Bytes[0] == 0xEF && jsOutput.Bytes[1] == 0xBB && jsOutput.Bytes[2] == 0xBF,
                    "EmitBOM did not prefix the JS with UTF-8 BOM bytes.");
                Require(js.Contains("const value = 1;\r\n//# sourceMappingURL=bom.js.map", StringComparison.Ordinal) &&
                    !js.EndsWith('\n') && !js.EndsWith('\r'),
                    "CRLF source-map comment or trailing newline mismatch.");
                Require(jsOutput.SourceMapUrlPos == FindUtf8Offset(jsOutput.Bytes, "//# sourceMappingURL=") - 3,
                    "SourceMapUrlPos must exclude the BOM added after writer position capture.");
                break;
            }
            case "inline-sources-without-map":
                Require(local.Files.Count == 1 && local.Files[0].Name == "/src/main.js" &&
                    local.SourceMaps.Count == 0 &&
                    local.Files[0].SourceMapUrlPos == -1 &&
                    !OutputText(local.Files[0]).Contains("sourceMappingURL", StringComparison.Ordinal) &&
                    OutputText(local.Files[0]).EndsWith('\n'),
                    "InlineSources without a source-map mode must remain a normal JS emit.");
                break;
            case "noemit-sourcemap":
                Require(local.Skipped && local.Files.Count == 0 && local.SourceMaps.Count == 0 &&
                    local.ResultFiles.Count == 0 && local.Diagnostics.Count == 0,
                    "NoEmit with SourceMap should skip without producing JS or map results.");
                break;
            case "sourcemap-empty-source":
            {
                Require(local.Files.Count == 2 && local.Files[0].Name == "/src/empty.js.map" &&
                    local.Files[1].Name == "/src/empty.js",
                    "Empty source map output file set mismatch.");
                Require(OutputText(local.Files[1]) == "\"use strict\";\n//# sourceMappingURL=empty.js.map",
                    "Empty script JS did not contain only the strict prologue and sourceMappingURL comment.");
                Require(local.SourceMaps.Count == 1 &&
                    local.SourceMaps[0].SourceMap.Mappings.Length == 0 &&
                    SequenceEqual(local.SourceMaps[0].SourceMap.Sources, ["empty.ts"]),
                    "Empty source map structure mismatch.");
                break;
            }
            case "sourcemap-map-write-error":
                Require(local.Files.Count == 1 && local.Files[0].Name == "/src/main.js" &&
                    local.Files[0].DataDiagnostics is [5033] &&
                    OutputText(local.Files[0]).Contains("sourceMappingURL=main.js.map", StringComparison.Ordinal),
                    "Map write failure must still emit JS and report diagnostic 5033.");
                Require(SequenceEqual(local.Diagnostics, [5033]) &&
                    SequenceEqual(local.ResultFiles, ["/src/main.js"]),
                    "Map write failure result state mismatch.");
                break;
            case "sourcemap-js-write-error":
                Require(local.Files.Count == 1 && local.Files[0].Name == "/src/main.js.map" &&
                    SequenceEqual(local.Diagnostics, [5033]) &&
                    SequenceEqual(local.ResultFiles, ["/src/main.js.map"]),
                    "JS write failure must retain the successfully written map and report diagnostic 5033.");
                break;
        }
    }

    private static string OutputText(LocalOutput output) => Encoding.UTF8.GetString(output.Bytes);

    private static int FindUtf8Offset(byte[] bytes, string value)
    {
        byte[] pattern = Encoding.UTF8.GetBytes(value);
        for (int start = 0; start <= bytes.Length - pattern.Length; start++)
        {
            if (bytes.AsSpan(start, pattern.Length).SequenceEqual(pattern))
            {
                return start;
            }
        }

        return -1;
    }

    private static string DecodeInlineSourceMap(string js)
    {
        const string marker = "//# sourceMappingURL=data:application/json;base64,";
        int markerIndex = js.IndexOf(marker, StringComparison.Ordinal);
        Require(markerIndex >= 0, "Inner source map data URL was not found in JS output.");
        string base64 = js[(markerIndex + marker.Length)..];
        return Encoding.UTF8.GetString(Convert.FromBase64String(base64));
    }

    private static bool SequenceEqual<T>(IReadOnlyList<T> left, IReadOnlyList<T> right)
    {
        if (left.Count != right.Count)
        {
            return false;
        }

        for (int index = 0; index < left.Count; index++)
        {
            if (!EqualityComparer<T>.Default.Equals(left[index], right[index]))
            {
                return false;
            }
        }

        return true;
    }

    private static string BuildByteMismatch(string caseName, LocalOutput localFile, byte[] oracleBytes)
    {
        int common = Math.Min(localFile.Bytes.Length, oracleBytes.Length);
        int offset = 0;
        while (offset < common && localFile.Bytes[offset] == oracleBytes[offset])
        {
            offset++;
        }

        string localText = Encoding.UTF8.GetString(localFile.Bytes);
        string oracleText = Encoding.UTF8.GetString(oracleBytes);
        return
            $"Byte mismatch for {caseName} '{localFile.Name}' at UTF-8 byte {offset} " +
            $"(local length {localFile.Bytes.Length}, go length {oracleBytes.Length}).\n" +
            $"local: {EscapeDiagnostic(localText)}\n" +
            $"go:    {EscapeDiagnostic(oracleText)}";
    }

    private static string EscapeDiagnostic(string text)
    {
        return text.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\r", "\\r", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal)
            .Replace("\t", "\\t", StringComparison.Ordinal);
    }

    private static LocalRun RunLocal(EmitCase emitCase)
    {
        CompilerOptions options = CreateCompilerOptions(emitCase);
        SourceFile[] sourceFiles = ParseSources(emitCase, options);
        InMemoryEmitHost host = CreateHost(emitCase, options, sourceFiles);

        SourceFile[]? targetFiles = null;
        if (emitCase.TargetFiles is not null)
        {
            targetFiles = emitCase.TargetFiles.Select(name =>
                sourceFiles.Single(file => file.FileName.AsString() == name)).ToArray();
        }

        var callbacks = new List<CapturedWrite>();
        bool useCallbacks = emitCase.CaptureWithCallback ||
            emitCase.FailWriteContains is not null ||
            emitCase.FailWriteExact is not null;
        EmitWriteFile? writeFile;
        if (emitCase.FailWrite)
        {
            writeFile = static (_, _, _) => new IOException("write failed");
        }
        else if (emitCase.FailWriteContains is not null || emitCase.FailWriteExact is not null)
        {
            string? failWriteContains = emitCase.FailWriteContains;
            string? failWriteExact = emitCase.FailWriteExact;
            writeFile = (fileName, text, data) =>
            {
                if (failWriteContains is not null &&
                        fileName.AsString().Contains(failWriteContains, StringComparison.Ordinal) ||
                    failWriteExact is not null &&
                        fileName.AsString() == failWriteExact)
                {
                    return new IOException("write failed");
                }

                callbacks.Add(new CapturedWrite(fileName, text, data));
                return null;
            };
        }
        else if (emitCase.CaptureWithCallback)
        {
            writeFile = CaptureWrite(callbacks);
        }
        else
        {
            writeFile = null;
        }

        EmitResult? result = EmitterDriver.Emit(
            host,
            CancellationToken.None,
            new EmitOptions
            {
                TargetSourceFiles = targetFiles,
                EmitOnly = (EmitOnly)emitCase.EmitOnly,
                ForceEmit = emitCase.ForceEmit,
                WriteFile = writeFile,
            });
        if (result is null)
        {
            throw new InvalidOperationException($"Non-cancelled emit returned null for {emitCase.Name}.");
        }

        var outputs = new List<LocalOutput>();
        if (useCallbacks)
        {
            foreach (CapturedWrite write in callbacks)
            {
                outputs.Add(new LocalOutput(
                    write.FileName.AsString(),
                    Encoding.UTF8.GetBytes(write.Text),
                    write.Data.SourceMapUrlPos,
                    write.Data.SourceFile?.FileName.AsString(),
                    write.Data.Diagnostics.Select(diagnostic => diagnostic.Code()).ToArray()));
            }
        }
        else
        {
            foreach (RootedFilePath path in host.WrittenFiles)
            {
                if (!host.TryGetOutput(path, out string text))
                {
                    throw new InvalidOperationException(
                        $"Emitted file '{path.AsString()}' was not retained by the in-memory host.");
                }

                outputs.Add(new LocalOutput(
                    path.AsString(),
                    Encoding.UTF8.GetBytes(text),
                    null,
                    null,
                    null));
            }
        }

        string[] resultFiles = result.EmittedFiles.Select(path => path.AsString()).ToArray();
        LocalSourceMapResult[] sourceMaps = result.SourceMaps.Select(sourceMap =>
            new LocalSourceMapResult(
                sourceMap.InputSourceFileNames,
                sourceMap.SourceMap,
                sourceMap.GeneratedFile)).ToArray();
        var outcome = new LocalOutcome(
            result.EmitSkipped,
            result.Diagnostics.Select(diagnostic => diagnostic.Code()).ToArray(),
            resultFiles,
            outputs,
            sourceMaps);
        return new LocalRun(outcome, callbacks);
    }

    private static CompilerOptions CreateCompilerOptions(EmitCase emitCase)
    {
        OracleOptions source = emitCase.Options;
        var options = new CompilerOptions
        {
            Target = (ScriptTarget)source.Target,
            Module = (ModuleKind)source.Module,
            NewLine = (NewLineKind)source.NewLine,
        };
        if (source.RemoveComments)
        {
            options.RemoveComments = Tristate.TSTrue;
        }

        if (source.OutDir.Length != 0)
        {
            options.OutDir = RootedDirectoryPathFromNormalized(source.OutDir);
        }

        if (source.RootDir.Length != 0)
        {
            options.RootDir = RootedDirectoryPathFromNormalized(source.RootDir);
        }

        if (source.NoEmit)
        {
            options.NoEmit = Tristate.TSTrue;
        }

        if (source.NoEmitForJsFiles)
        {
            options.NoEmitForJsFiles = Tristate.TSTrue;
        }

        if (source.EmitBom)
        {
            options.EmitBOM = Tristate.TSTrue;
        }

        if (source.NoEmitHelpers)
        {
            options.NoEmitHelpers = Tristate.TSTrue;
        }

        if (source.VerbatimModuleSyntax)
        {
            options.VerbatimModuleSyntax = Tristate.TSTrue;
        }

        if (source.IsolatedModules)
        {
            options.IsolatedModules = Tristate.TSTrue;
        }

        if (source.ModuleDetectionForce)
        {
            options.ModuleDetection = ModuleDetectionKind.Force;
        }

        if (source.SourceMap)
        {
            options.SourceMap = Tristate.TSTrue;
        }

        if (source.InlineSourceMap)
        {
            options.InlineSourceMap = Tristate.TSTrue;
        }

        if (source.InlineSources)
        {
            options.InlineSources = Tristate.TSTrue;
        }

        if (source.SourceRoot.Length != 0)
        {
            options.SourceRoot = new SourceMapLocation(source.SourceRoot);
        }

        if (source.MapRoot.Length != 0)
        {
            options.MapRoot = new SourceMapLocation(source.MapRoot);
        }

        options.Jsx = (JsxEmit)source.Jsx;
        options.JsxFactory = source.JsxFactory;
        options.JsxFragmentFactory = source.JsxFragmentFactory;
        options.JsxImportSource = source.JsxImportSource;
        options.ReactNamespace = source.ReactNamespace;

        switch (emitCase.UnsupportedOption)
        {
            case "declaration":
                options.Declaration = Tristate.TSTrue;
                break;
            case "noEmitOnError":
                options.NoEmitOnError = Tristate.TSTrue;
                break;
            case "incremental":
                options.Incremental = Tristate.TSTrue;
                break;
            case null:
                break;
            default:
                throw new InvalidOperationException("Unknown test option: " + emitCase.UnsupportedOption);
        }

        return options;
    }

    private static SourceFile[] ParseSources(EmitCase emitCase, CompilerOptions options)
    {
        var result = new SourceFile[emitCase.Files.Count];
        for (int index = 0; index < emitCase.Files.Count; index++)
        {
            OracleFile file = emitCase.Files[index];
            RootedFilePath fileName = RootedFilePathFromNormalized(file.Name);
            ScriptKind scriptKind = TsPathApi.FileExtensionIs(file.Name, TsPathApi.ExtensionJs)
                ? ScriptKind.JS
                : TsPathApi.FileExtensionIs(file.Name, TsPathApi.ExtensionTsx)
                    ? ScriptKind.TSX
                    : ScriptKind.TS;
            var metadata = new SourceFileMetaData();
            var parseOptions = new SourceFileParseOptions
            {
                FileName = fileName,
                PathKey = CaseSensitivity.CaseSensitive.PathKey(fileName.AsPath()),
                ExternalModuleIndicatorOptions = AstTools.GetExternalModuleIndicatorOptions(
                    fileName,
                    options,
                    metadata),
            };
            result[index] = ParserClass.ParseSourceFile(parseOptions, file.Text, scriptKind);
        }

        return result;
    }

    private static InMemoryEmitHost CreateHost(
        EmitCase emitCase,
        CompilerOptions options,
        SourceFile[] sourceFiles)
    {
        var externalFiles = new List<SourceFile>();
        if (emitCase.ExternalFiles is not null)
        {
            externalFiles.AddRange(emitCase.ExternalFiles.Select(name =>
                sourceFiles.Single(file => file.FileName.AsString() == name)));
        }

        var references = new List<PathKey>();
        if (emitCase.ProjectReferenceFiles is not null)
        {
            references.AddRange(emitCase.ProjectReferenceFiles.Select(name =>
                sourceFiles.Single(file => file.FileName.AsString() == name).PathKey));
        }

        IEnumerable<RootedFilePath>? blocked = emitCase.BlockedFiles?.Select(RootedFilePathFromNormalized);
        return new InMemoryEmitHost(
            options,
            sourceFiles,
            RootedDirectoryPathFromNormalized("/"),
            CaseSensitivity.CaseSensitive,
            blockedFiles: blocked,
            externalLibraryFiles: externalFiles,
            projectReferences: references);
    }

    private static RootedFilePath RootedFilePathFromNormalized(string value)
    {
        return TsPathApi.RootedFilePathFromNormalized(value);
    }

    private static RootedDirectoryPath RootedDirectoryPathFromNormalized(string value)
    {
        return TsPathApi.RootedDirectoryPathFromNormalized(value);
    }

    private static EmitWriteFile CaptureWrite(List<CapturedWrite> callbacks)
    {
        return (fileName, text, data) =>
        {
            callbacks.Add(new CapturedWrite(fileName, text, data));
            return null;
        };
    }

    private static OracleRequest ToOracleRequest(EmitCase emitCase)
    {
        return new OracleRequest
        {
            Options = emitCase.Options,
            BaseDirectory = "/",
            Files = emitCase.Files,
            TargetFiles = emitCase.TargetFiles,
            EmitOnly = emitCase.EmitOnly,
            ForceEmit = emitCase.ForceEmit,
            FailWrite = emitCase.FailWrite,
            FailWriteContains = emitCase.FailWriteContains,
            FailWriteExact = emitCase.FailWriteExact,
        };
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

        throw new ArgumentException("Usage: EmitbaseVerifier [--upstream <tsc-root-or-internal>]");
    }

    private static string FindRepositoryRoot()
    {
        string[] starts = [Directory.GetCurrentDirectory(), AppContext.BaseDirectory];
        foreach (string start in starts)
        {
            for (DirectoryInfo? directory = new(start); directory is not null; directory = directory.Parent)
            {
                if (File.Exists(Path.Combine(directory.FullName, "TypeScriptCS.slnx")) &&
                    Directory.Exists(Path.Combine(directory.FullName, "eng", "verify", "emitbase")))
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
            File.Exists(Path.Combine(internalDirectory, "compiler", "emitter.go")) &&
            File.Exists(Path.Combine(internalDirectory, "compiler", "program.go")) &&
            File.Exists(Path.Combine(internalDirectory, "transformers", "tstransforms", "typeeraser.go"));
    }

    private static string PrepareOracleModule(string repositoryRoot, string internalRoot)
    {
        string temporaryDirectory = Path.Combine(
            repositoryRoot,
            ".scratch",
            "verify",
            "emitbase-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(temporaryDirectory);
        try
        {
            string tscRoot = Path.GetFullPath(Path.Combine(internalRoot, ".."));
            string normalizedRoot = tscRoot.Replace('\\', '/');
            string goMod =
                "module github.com/microsoft/TypeScript/tsc/emitbaseoracle\n\n" +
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
            var startInfo = new ProcessStartInfo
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

    private static string[] RunOracle(string temporaryDirectory, IReadOnlyList<string> requests)
    {
        string goExecutable = ResolveGoExecutable();
        var startInfo = new ProcessStartInfo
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
            foreach (string request in requests)
            {
                process.StandardInput.WriteLine(request);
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
            throw new TimeoutException("The Go compiler-emit oracle exceeded 180 seconds.");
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

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}

internal sealed class OracleOptions
{
    public int Target { get; set; } = (int)ScriptTarget.ESNext;
    public int Module { get; set; } = (int)ModuleKind.ESNext;
    public int NewLine { get; set; }
    public bool RemoveComments { get; set; }
    public string OutDir { get; set; } = string.Empty;
    public string RootDir { get; set; } = string.Empty;
    public bool NoEmit { get; set; }
    public bool NoEmitForJsFiles { get; set; }
    public bool EmitBom { get; set; }
    public bool NoEmitHelpers { get; set; }
    public bool VerbatimModuleSyntax { get; set; }
    public bool IsolatedModules { get; set; }
    public bool ModuleDetectionForce { get; set; }
    public bool SourceMap { get; set; }
    public bool InlineSourceMap { get; set; }
    public bool InlineSources { get; set; }
    public string SourceRoot { get; set; } = string.Empty;
    public string MapRoot { get; set; } = string.Empty;
    public int Jsx { get; set; }
    public string JsxFactory { get; set; } = string.Empty;
    public string JsxFragmentFactory { get; set; } = string.Empty;
    public string JsxImportSource { get; set; } = string.Empty;
    public string ReactNamespace { get; set; } = string.Empty;
}

internal sealed class OracleFile
{
    public string Name { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;
}

internal sealed class OracleRequest
{
    public OracleOptions Options { get; set; } = new();
    public string BaseDirectory { get; set; } = "/";
    public List<OracleFile> Files { get; set; } = [];
    public List<string>? TargetFiles { get; set; }
    public int EmitOnly { get; set; }
    public bool ForceEmit { get; set; }
    public bool FailWrite { get; set; }
    public string? FailWriteContains { get; set; }
    public string? FailWriteExact { get; set; }
}

internal sealed class OracleOutput
{
    public string Name { get; set; } = string.Empty;
    public string TextHex { get; set; } = string.Empty;
    public int SourceMapUrlPos { get; set; }
    public string DataSourceFile { get; set; } = string.Empty;
    public List<int> DataDiagnostics { get; set; } = [];
}

internal sealed class OracleRawSourceMap
{
    public int Version { get; set; }
    public string File { get; set; } = string.Empty;
    public string SourceRoot { get; set; } = string.Empty;
    public List<string> Sources { get; set; } = [];
    public List<string> Names { get; set; } = [];
    public string Mappings { get; set; } = string.Empty;
    public List<string?>? SourcesContent { get; set; }
}

internal sealed class OracleSourceMapResult
{
    public List<string> InputSourceFileNames { get; set; } = [];
    public OracleRawSourceMap SourceMap { get; set; } = new();
    public string GeneratedFile { get; set; } = string.Empty;
}

internal sealed class OracleResult
{
    public bool Skipped { get; set; }
    public List<int> Diagnostics { get; set; } = [];
    public List<OracleOutput> Files { get; set; } = [];
    public List<string> EmittedFiles { get; set; } = [];
    public List<OracleSourceMapResult> SourceMaps { get; set; } = [];
}

internal sealed class EmitCase
{
    public string Name { get; set; } = string.Empty;
    public OracleOptions Options { get; set; } = new();
    public List<OracleFile> Files { get; set; } = [];
    public List<string>? TargetFiles { get; set; }
    public int EmitOnly { get; set; }
    public bool ForceEmit { get; set; }
    public bool FailWrite { get; set; }
    public string? FailWriteContains { get; set; }
    public string? FailWriteExact { get; set; }
    public bool CaptureWithCallback { get; set; }
    public string? UnsupportedOption { get; set; }
    public List<string>? BlockedFiles { get; set; }
    public List<string>? ExternalFiles { get; set; }
    public List<string>? ProjectReferenceFiles { get; set; }
}

internal sealed record LocalOutput(
    string Name,
    byte[] Bytes,
    int? SourceMapUrlPos,
    string? DataSourceFile,
    IReadOnlyList<int>? DataDiagnostics);

internal sealed record LocalSourceMapResult(
    IReadOnlyList<string> InputSourceFileNames,
    RawSourceMap SourceMap,
    string GeneratedFile);

internal sealed record LocalOutcome(
    bool Skipped,
    IReadOnlyList<int> Diagnostics,
    IReadOnlyList<string> ResultFiles,
    IReadOnlyList<LocalOutput> Files,
    IReadOnlyList<LocalSourceMapResult> SourceMaps);

internal sealed record CapturedWrite(RootedFilePath FileName, string Text, EmitWriteFileData Data);

internal sealed record LocalRun(LocalOutcome Outcome, IReadOnlyList<CapturedWrite> Callbacks);
