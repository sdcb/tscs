// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Standalone differential verifier for the Checker/SourceChecking slice.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: compares real Program-bound source checking to the
// pinned Go checker and verifies explicit unsupported-statement boundaries.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Compiler.Graph;
using TypeScriptCS.Core;
using TypeScriptCS.TsPath;
using TypeScriptCS.Vfs.OsVfs;
using CheckerApi = TypeScriptCS.Checker.Checker;
using CheckerProgram = TypeScriptCS.Checker.Program;
using CheckerType = TypeScriptCS.Checker.Type;
using Diagnostic = TypeScriptCS.Ast.Diagnostic;
using TypeAssignabilityFailure = TypeScriptCS.Checker.TypeAssignabilityFailure;
using TsPathUtil = TypeScriptCS.TsPath.TsPath;

namespace CheckSourceVerifier;

internal sealed record OracleRequest(string Id, string Config, string Root, bool Suggestions);

internal sealed record OracleResponse(string Id, string Error, string[] Lines);

internal sealed record DifferentialCase(
    string Id,
    string Config,
    Dictionary<string, string> Files,
    int[]? ExpectedDiagnosticCodes = null,
    int[][]? ExpectedPerFileDiagnosticCodes = null,
    bool CompareSuggestions = false,
    int[]? ExpectedSuggestionCodes = null);

internal static class Program
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = false,
    };

    private const string StrictConfig = """
        {
          "compilerOptions": {
            "noLib": true,
            "strict": true,
            "noImplicitAny": false,
            "target": "es2022",
            "module": "esnext",
            "moduleResolution": "bundler"
          },
          "files": ["src/main.ts"]
        }
        """;

    private const string NoUnusedLocalsConfig = """
        {
          "compilerOptions": {
            "noLib": true,
            "noUnusedLocals": true,
            "strict": true,
            "target": "es2022"
          },
          "files": ["src/main.ts"]
        }
        """;

    private const string TwoFileConfig = """
        {
          "compilerOptions": {
            "noLib": true,
            "strict": true,
            "noImplicitAny": false,
            "target": "es2022",
            "module": "esnext",
            "moduleResolution": "bundler"
          },
          "files": ["src/a.ts", "src/b.ts"]
        }
        """;

    private const string LooseNullConfig = """
        {
          "compilerOptions": {
            "noLib": true,
            "strict": true,
            "strictNullChecks": false,
            "noImplicitAny": false,
            "target": "es2022",
            "module": "esnext",
            "moduleResolution": "bundler"
          },
          "files": ["src/main.ts"]
        }
        """;

    private const string UnreachableErrorConfig = """
        {
          "compilerOptions": {
            "noLib": true,
            "strict": true,
            "noImplicitAny": false,
            "allowUnreachableCode": false,
            "target": "es2022",
            "module": "esnext",
            "moduleResolution": "bundler"
          },
          "files": ["src/main.ts"]
        }
        """;

    private const string NoImplicitAnyConfig = """
        {
          "compilerOptions": {
            "noLib": true,
            "strict": true,
            "noImplicitAny": true,
            "target": "es2022",
            "module": "esnext",
            "moduleResolution": "bundler"
          },
          "files": ["src/main.ts"]
        }
        """;

    private const string MultiFileConfig = """
        {
          "compilerOptions": {
            "noLib": true,
            "strict": true,
            "noImplicitAny": false,
            "target": "es2022",
            "module": "esnext",
            "moduleResolution": "bundler"
          },
          "files": ["src/target.ts", "src/main.ts"]
        }
        """;

    private const string CommonJsMultiFileConfig = """
        {
          "compilerOptions": {
            "noLib": true,
            "strict": true,
            "noImplicitAny": false,
            "target": "es2022",
            "module": "commonjs",
            "moduleResolution": "node"
          },
          "files": ["src/target.ts", "src/main.ts"]
        }
        """;

    private const string SuggestionClassAccessorSource =
        "class C { get x(): number { return 1; } }\nlet x: number = 1;";

    private static async Task<int> Main(string[] args)
    {
        try
        {
            string repositoryRoot = FindRepositoryRoot();
            string upstreamInternal = ParseArguments(repositoryRoot, args);
            string upstreamRoot = Directory.GetParent(upstreamInternal)?.FullName
                ?? throw new DirectoryNotFoundException("Upstream internal directory has no parent.");

            DifferentialCase[] cases = BuildCases();
            string temporaryDirectory = Path.Combine(
                Path.GetTempPath(),
                "tscs-checksource-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
            Directory.CreateDirectory(temporaryDirectory);
            try
            {
                string fixtureContainer = Path.Combine(temporaryDirectory, "cases");
                var csharpSnapshots = new List<OracleResponse>(cases.Length);
                var requests = new List<OracleRequest>(cases.Length);
                foreach (DifferentialCase item in cases)
                {
                    var files = new Dictionary<string, string>(item.Files, StringComparer.Ordinal)
                    {
                        ["tsconfig.json"] = item.Config,
                    };
                    string projectRoot = CreateFixture(
                        Path.Combine(fixtureContainer, item.Id),
                        files);
                    var request = new OracleRequest(
                        item.Id,
                        "tsconfig.json",
                        projectRoot.Replace('\\', '/'),
                        item.CompareSuggestions);
                    requests.Add(request);
                    try
                    {
                        csharpSnapshots.Add(new OracleResponse(item.Id, string.Empty, RunCSharp(request).ToArray()));
                    }
                    catch (Exception exception) when (
                        exception is InvalidOperationException or NotSupportedException)
                    {
                        throw new InvalidDataException(
                            $"C# oracle error in case '{item.Id}': {exception.Message}",
                            exception);
                    }
                }

                List<OracleResponse> goSnapshots = await RunGoOracleAsync(
                    repositoryRoot,
                    upstreamInternal,
                    upstreamRoot,
                    temporaryDirectory,
                    requests);
                CompareSnapshots(csharpSnapshots, goSnapshots);
                VerifyExpectedGoDiagnostics(goSnapshots, cases);

                int boundaryChecks = VerifyExplicitBoundaries(fixtureContainer);
                int bridgeChecks = VerifyFailureSinkBridge(fixtureContainer);
                int isolationChecks = VerifyFailureIsolation(fixtureContainer);
                Console.WriteLine(
                    $"PASS check source: {cases.Length.ToString(CultureInfo.InvariantCulture)} Go differential cases " +
                    $"({csharpSnapshots.Sum(static snapshot => snapshot.Lines.Length).ToString(CultureInfo.InvariantCulture)} observations), " +
                    $"{boundaryChecks.ToString(CultureInfo.InvariantCulture)} unsupported boundaries, and " +
                    $"{bridgeChecks.ToString(CultureInfo.InvariantCulture)} failure-sink bridge checks, " +
                    $"{isolationChecks.ToString(CultureInfo.InvariantCulture)} failure-isolation checks.");
                return 0;
            }
            finally
            {
                TryDeleteDirectory(temporaryDirectory);
            }
        }
        catch (Exception exception) when (
            exception is ArgumentException
            or InvalidDataException
            or IOException
            or InvalidOperationException
            or NotSupportedException
            or UnauthorizedAccessException)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static DifferentialCase[] BuildCases() =>
    [
        new DifferentialCase(
            "valid-basic-unions",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    "let s: string = \"ok\";\n" +
                    "let n: number = 42;\n" +
                    "let b: boolean = true;\n" +
                    "let bi: bigint = 1n;\n" +
                    "let u: string | number = \"x\";\n" +
                    "let ul: string | null = null;\n" +
                    "const t: true = true;\n" +
                    "let mixed: \"a\" | 1 | true = 1;\n",
            }),
        new DifferentialCase(
            "basic-mismatches",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    "let first: string = 42;\n" +
                    "let second: number = \"text\";\n" +
                    "let third: boolean = \"yes\";\n" +
                    "let good: string = \"ok\";\n" +
                    "let fourth: bigint = 1;\n" +
                    "let fifth: false = true;\n",
            }),
        new DifferentialCase(
            "union-mismatches",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    "let a: 1 | 2 = 3;\n" +
                    "let b: \"a\" | \"b\" = \"c\";\n" +
                    "let c: string | number = true;\n" +
                    "let d: string | null = 42;\n" +
                    "let e: boolean | bigint = 1n;\n" +
                    "let f: number = 1;\n" +
                    "let g: \"yes\" | \"no\" = \"yess\";\n" +
                    "let h: 1 | \"a\" | true | null = false;\n",
            }),
        new DifferentialCase(
            "multi-declaration-list",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    "let a: number = \"a\", good: string = \"ok\", b: string = 1;\n" +
                    "const c: \"x\" = \"y\", d: boolean = 1;\n",
            }),
        new DifferentialCase(
            "utf8-diagnostic-offsets",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    "// 中文注释😀\n" +
                    "let 正确: string = \"ok\";\n" +
                    "let 值: number = \"错误\";\n" +
                    "let another: boolean = 123;\n",
            }),
        new DifferentialCase(
            "strict-null-on",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    "let a: string = null;\n" +
                    "let b: string | null = null;\n" +
                    "let c: number = null;\n",
            }),
        new DifferentialCase(
            "strict-null-off",
            LooseNullConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    "let a: string = null;\n" +
                    "let b: string | null = null;\n" +
                    "let c: number = null;\n",
            }),
        new DifferentialCase(
            "parenthesized-initializers",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    "let p: number = (\"wrong\");\n" +
                    "const q: string = 7;\n" +
                    "let ok: number = (1);\n",
            }),
        new DifferentialCase(
            "two-files",
            TwoFileConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/a.ts"] =
                    "let aText: string = 1;\n" +
                    "let aOk: number | string = \"a\";\n",
                ["src/b.ts"] =
                    "let bText: number = \"b\";\n" +
                    "let bOk: boolean = true;\n",
            }),
        new DifferentialCase(
            "inference-and-templates",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    "let inferredString = \"hello\";\n" +
                    "let inferredNumber = 42;\n" +
                    "let inferredBoolean = true;\n" +
                    "let inferredBigint = 1n;\n" +
                    "let inferredTemplate = `hello${1}`;\n" +
                    "let inferredUnion = true ? \"a\" : 1;\n" +
                    "const constString = \"hello\";\n" +
                    "const constNumber = 42;\n" +
                    "const constBoolean = false;\n" +
                    "const constTemplate = `hello${1}`;\n" +
                    "const constNoSub = `plain`;\n" +
                    "const constParenthesized = (7);\n",
            }),
        new DifferentialCase(
            "blocks-and-conditional-nesting",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    ";\n" +
                    "\"expression\";\n" +
                    "`template${1}`;\n" +
                    "1 + 2;\n" +
                    "{\n" +
                    "  let inferredBlock = \"block\";\n" +
                    "  const inferredConst = `v${2}`;\n" +
                    "  let blockBad: number = \"bad\";\n" +
                    "}\n" +
                    "if (true) {\n" +
                    "  let thenBad: boolean = \"yes\";\n" +
                    "  if (0) {\n" +
                    "    const deepBad: string = 1;\n" +
                    "  } else {\n" +
                    "    const deepGood: string = \"ok\";\n" +
                    "  }\n" +
                    "} else {\n" +
                    "  let elseBad: number = \"else\";\n" +
                    "}\n" +
                    "if (true ? 1 : 0) {\n" +
                    "  let conditionalBad: bigint = 1;\n" +
                    "}\n" +
                    "if (\"always\") { let truthyOk: string = \"ok\"; }\n" +
                    "if (false);\n",
            }),
        new DifferentialCase(
            "unreachable-branch-error",
            UnreachableErrorConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    "if (true) {\n" +
                    "  let thenOk: number = 1;\n" +
                    "} else {\n" +
                    "  let unreachableBad: number = \"bad\";\n" +
                    "}\n" +
                    "let after = \"ok\";\n",
            }),
        new DifferentialCase(
            "block-scoped-statement-outside-block",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    "if (true) let x: number = 1;\n" +
                    "if (false) const y: string = \"ok\";\n",
            }),
        new DifferentialCase(
            "no-implicit-any-inference",
            NoImplicitAnyConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    "let inferred = 1;\n" +
                    "let text = \"hello\";\n" +
                    "const fixed = \"a\";\n" +
                    "let flag = true;\n" +
                    "const template = `v${1}`;\n" +
                    "let conditional = true ? \"a\" : \"b\";\n",
            }),
        new DifferentialCase(
            "identifier-expression",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] = "missingName;\nlet x: number = 1;\n",
            },
            [2304]),
        new DifferentialCase(
            "identifier-expression-utf8",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    "// 中文😀\n" +
                    "missingName;\n" +
                    "let 值: number = 1;\n" +
                    "const text: string = 值;\n",
            },
            [2304, 2322]),
        new DifferentialCase(
            "jsdoc-comment",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] = "/** docs */\nlet x: number = 1;\n",
            },
            []),
        new DifferentialCase(
            "jsdoc-inline-link",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    "const target = 1;\n" +
                    "/** See {@link target} for details. */\n" +
                    "const consumer = target;\n",
            },
            []),
        new DifferentialCase(
            "jsdoc-interface-heritage",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    "/** {@link Derived.field} */\n" +
                    "interface Base { field: number; }\n" +
                    "interface Derived extends Base { own: string; }",
            },
            []),
        new DifferentialCase(
            "grammar-illegal-modifiers",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    "public let bad: number = \"wrong\";\n" +
                    "readonly let other: string = 1;\n",
            },
            [1044, 2322, 1024, 2322]),
        new DifferentialCase(
            "grammar-illegal-async-modifier",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] = "async let x: number = 1;\n",
            },
            [1042]),
        new DifferentialCase(
            "function-declarations",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    "function identity(value: number): number { return value; }\n" +
                    "function mismatch(): number { return \"bad\"; }\n" +
                    "function missing(): string {}\n",
            },
            [2322, 2355]),
        new DifferentialCase(
            "exported-function-modifier",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] = "export function f(): number { return 1; }\n",
            },
            []),
        new DifferentialCase(
            "function-modifiers-and-overloads",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    "export function exported(value: string): string { return value; }\n" +
                    "export declare function ambient(value: number): number;\n" +
                    "export default function namedDefault(value: boolean): boolean { return value; }\n" +
                    "declare function localAmbient(value: \"ok\"): \"ok\";\n" +
                    "export function pick(value: string): string;\n" +
                    "export function pick(value: number): number;\n" +
                    "export function pick(value: string | number): string | number { return value; }\n",
            },
            []),
        new DifferentialCase(
            "function-expression-bodies",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    "((value: number): number => { return value; });\n" +
                    "(function (): void {});\n",
            },
            []),
        new DifferentialCase(
            "function-expression-return-mismatch",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    "((value: number): string => { return value; });\n" +
                    "(function (): number { return \"bad\"; });\n",
            },
            [2322, 2322]),
        new DifferentialCase(
            "top-level-return",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] = "return 1;\n",
            },
            [1108]),
        new DifferentialCase(
            "function-statement",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    "function f(): number { while (0) {} return 1; }\n" +
                    "let x: number = 1;",
            },
            []),
        new DifferentialCase(
            "while-statement",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] = "while (0) {}\nlet x: number = 1;",
            },
            []),
        new DifferentialCase(
            "statement-loop-sequences",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    "while (true) { let bad: string = 1; break; }\n" +
                    "do { let bad: number = \"x\"; continue; } while (false);\n" +
                    "for (let i: number = \"bad\"; true; 1 + 2) { let bad: boolean = 3; break; }\n",
            },
            [2322, 2322, 2322, 2322]),
        new DifferentialCase(
            "statement-switch-clauses",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    "switch (1) { default: break; default: break; case \"a\": break; }\n",
            },
            [1113, 2678]),
        new DifferentialCase(
            "statement-try-catch-finally",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    "try { let bad: number = \"x\"; }\n" +
                    "catch (e: unknown) { let ok: unknown = e; let bad: string = e; }\n" +
                    "finally { let bad: string = 1; }\n",
            },
            [2322, 2322, 2322]),
        new DifferentialCase(
            "statement-for-in-of-string",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    "declare const source: any;\n" +
                    "for (const key in source) { let ok: string = \"value\"; let bad: number = \"bad\"; }\n" +
                    "for (const ch of \"ab\") { let bad: number = \"bad\"; }\n",
            },
            [2322, 2322]),
        new DifferentialCase(
            "function-body-statements",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    "function run(): number {\n" +
                    "  let value: number = 1;\n" +
                    "  while (value) { return value; }\n" +
                    "  if (value) { return value; }\n" +
                    "  return 0;\n" +
                    "}\n",
            },
            []),
        new DifferentialCase(
            "interface-and-type-alias",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    "interface Base { x: string; }\n" +
                    "interface Child extends Base { y: number; }\n" +
                    "interface Box<T> { value: T; }\n" +
                    "interface Merge { a: number; }\n" +
                    "interface Merge { b: string; }\n" +
                    "type Id<T> = T;\n" +
                    "type Name = string;\n",
            },
            []),
        new DifferentialCase(
            "class-declarations",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    "class Base { x: string; }\n" +
                    "class Derived extends Base { y: number; static count: number = 1; }\n" +
                    "export class Public { value: number = 1; }\n",
            },
            [2564, 2564]),
        new DifferentialCase(
            "type-argument-keyword-dispatch",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    "function identity<T>(value: T): T { return value; }\n" +
                    "const n: number = identity<number>(1);\n" +
                    "const s: string = identity<string>(\"ok\");\n",
            },
            []),
        new DifferentialCase(
            "type-argument-reference-dispatch",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    "type Id = number;\n" +
                    "function identity<T>(value: T): T { return value; }\n" +
                    "const n: number = identity<Id>(1);\n",
            },
            []),
        new DifferentialCase(
            "valid-generic-wrapper-type-dispatch",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    "class Wrapper<T> {\n" +
                    "  constructor(public value: T) {}\n" +
                    "}\n" +
                    "const wrapped: Wrapper<number> = new Wrapper<number>(1);",
            },
            []),
        new DifferentialCase(
            "invalid-generic-wrapper-type-dispatch",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    "class Wrapper<T> {\n" +
                    "  constructor(public value: T) {}\n" +
                    "}\n" +
                    "const wrapped: Wrapper<number> = new Wrapper<string>(\"bad\");",
            },
            [2322]),
        new DifferentialCase(
            "corpus-type-reference-new-boundary",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    "class Box<T> {}\n" +
                    "type Entry = string;\n" +
                    "const box = new Box<Entry>();",
            },
            []),
        new DifferentialCase(
            "jsdoc-before-kind-dispatch",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    "class Base { field: number = 1; }\n" +
                    "class Derived extends Base { own: string = \"value\"; }\n" +
                    "/** {@link Derived.field} {@link Derived.own} */\n" +
                    "const consumer = 0;\n",
            },
            []),
        new DifferentialCase(
            "class-property-diagnostic",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] = "class C { x: string = 1; }\n",
            },
            [2322]),
        new DifferentialCase(
            "class-accessor-suggestion-sample",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] = SuggestionClassAccessorSource,
            },
            [],
            CompareSuggestions: true,
            ExpectedSuggestionCodes: []),
        new DifferentialCase(
            "unused-check",
            NoUnusedLocalsConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] = "let x: number = 1;",
            },
            []),
        new DifferentialCase(
            "suggestion-unused-check",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] = "let x: number = 1;",
            },
            [],
            CompareSuggestions: true,
            ExpectedSuggestionCodes: []),
        new DifferentialCase(
            "unused-module-error",
            NoUnusedLocalsConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] = "export {};\nlet x: number = 1;\n",
            },
            [6133],
            CompareSuggestions: true,
            ExpectedSuggestionCodes: []),
        new DifferentialCase(
            "suggestion-unused-module",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] = "export {};\nlet x: number = 1;\n",
            },
            [],
            CompareSuggestions: true,
            ExpectedSuggestionCodes: [6133]),
        new DifferentialCase(
            "enum-declarations",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    "enum E { A, B, C = 10, D }\n" +
                    "enum E { Extra = 3 }\n" +
                    "const enum Flag { On = 1, Off = 0 }\n" +
                    "export enum Mode { Read = 1, Write = 2 }\n",
            },
            []),
        new DifferentialCase(
            "enum-member-diagnostics",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    "enum MemberErrors { A = missingName, \"1\" = 5 }\n",
            },
            [2304, 2452]),
        new DifferentialCase(
            "type-alias-structural-types",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    "type Obj = { x: string; y?: number };\n" +
                    "type Fn = (value: number) => string;\n",
            },
            []),
        new DifferentialCase(
            "exported-interface-type-alias",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    "export interface Entry { value: number; }\n" +
                    "export interface Entry { extra: string; }\n" +
                    "export type Id<T> = T;\n" +
                    "export type Name = string;\n",
            },
            []),
        new DifferentialCase(
            "exported-variable",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    "export const value: number = 1;\n" +
                    "export const bad: number = \"bad\";\n",
            },
            [2322]),
        new DifferentialCase(
            "declare-variable",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    "declare const literal = 1;\n" +
                    "declare const text = \"ok\";\n" +
                    "declare const badLiteral = (1);\n" +
                    "declare let mutable = 1;\n" +
                    "declare const annotated: number = 1;\n",
            },
            [1254, 1039, 1039]),
        new DifferentialCase(
            "exported-declare-variable",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    "export declare const value: number;\n" +
                    "export declare let label: string;\n",
            },
            []),
        new DifferentialCase(
            "variance-annotation-type-alias",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] = "type Bad<out T> = T;\n",
            },
            [2637]),
        new DifferentialCase(
            "multi-file-imports",
            MultiFileConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/target.ts"] =
                    "export const alpha = 1;\n" +
                    "export interface Shape { value: number; }\n" +
                    "export type Alias = string;\n",
                ["src/main.ts"] =
                    "import { alpha, Shape, Alias } from \"./target\";\n" +
                    "import * as target from \"./target\";\n" +
                    "import \"./target\";\n",
            },
            ExpectedPerFileDiagnosticCodes: [[], []]),
        new DifferentialCase(
            "multi-file-import-diagnostics",
            MultiFileConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/target.ts"] = "export const alpha = 1;\n",
                ["src/main.ts"] =
                    "import { alpha } from \"./target\";\n" +
                    "import { missing } from \"./target\";\n" +
                    "import { gone } from \"./missing-module\";\n",
            },
            ExpectedPerFileDiagnosticCodes: [[], [2305, 2307]]),
        new DifferentialCase(
            "multi-file-exports",
            MultiFileConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/target.ts"] =
                    "const local = 1;\n" +
                    "export { local as exposed };\n" +
                    "export const alpha = 1;\n" +
                    "export interface Shape { x: number; }\n" +
                    "export type Alias = string;\n",
                ["src/main.ts"] =
                    "export { alpha, Shape, Alias, exposed } from \"./target\";\n" +
                    "export * from \"./target\";\n" +
                    "export * as ns from \"./target\";\n",
            },
            ExpectedPerFileDiagnosticCodes: [[], []]),
        new DifferentialCase(
            "multi-file-reexport-missing",
            MultiFileConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/target.ts"] = "export const alpha = 1;\n",
                ["src/main.ts"] = "export { missing } from \"./target\";\n",
            },
            ExpectedPerFileDiagnosticCodes: [[], [2305]]),
        new DifferentialCase(
            "multi-file-export-default",
            MultiFileConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/target.ts"] = "export const alpha = 1;\n",
                ["src/main.ts"] =
                    "import { alpha } from \"./target\";\n" +
                    "export default alpha;\n",
            },
            ExpectedPerFileDiagnosticCodes: [[], []]),
        new DifferentialCase(
            "multi-file-export-equals",
            CommonJsMultiFileConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/target.ts"] = "export const alpha = 1;\n",
                ["src/main.ts"] =
                    "import { alpha } from \"./target\";\n" +
                    "export = alpha;\n",
            },
            ExpectedPerFileDiagnosticCodes: [[], []]),
        new DifferentialCase(
            "multi-file-export-conflict",
            CommonJsMultiFileConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/target.ts"] = "export const alpha = 1;\n",
                ["src/main.ts"] =
                    "const local = 1;\n" +
                    "export const exposed = 2;\n" +
                    "export = local;\n",
            },
            ExpectedPerFileDiagnosticCodes: [[], [2309]]),
        new DifferentialCase(
            "deferred-call-diagnostics",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    "function double(value: number): number { return value * 2; }\n" +
                    "const total: number = double(\"4\");\n" +
                    "function pair(left: number, right: number): number { return left + right; }\n" +
                    "const sum: number = pair(1);\n",
            },
            [2345, 2554]),
        new DifferentialCase(
            "deferred-undeclared-callee",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    "const first: number = notDefined(1);\n" +
                    "const second: number = missingFunction(2);\n",
            },
            [2552, 2304]),
        new DifferentialCase(
            "deferred-null-literal-callee",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    "let value: null = null;\n" +
                    "value();\n",
            },
            [2721]),
        new DifferentialCase(
            "deferred-undefined-callee",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    "declare const maybe: undefined;\n" +
                    "maybe();\n",
            },
            [2722]),
        new DifferentialCase(
            "deferred-nullable-union-callee",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    "declare const callable: ((x: number) => string) | null;\n" +
                    "callable(1);\n",
            },
            [2721]),
        new DifferentialCase(
            "deferred-nullable-union-argument",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    "declare const callable: ((x: number) => string) | null;\n" +
                    "callable(\"bad\");\n",
            },
            [2721, 2345]),
        new DifferentialCase(
            "deferred-nullable-both-callee",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    "declare const both: ((x: number) => string) | null | undefined;\n" +
                    "both(1);\n",
            },
            [2723]),
        new DifferentialCase(
            "deferred-unknown-callee",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    "declare const unknownValue: unknown;\n" +
                    "unknownValue();\n",
            },
            [18046]),
        new DifferentialCase(
            "namespace-body-and-keyword",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    "namespace Values {\n" +
                    "  export const answer: number = \"bad\";\n" +
                    "  export interface Shape { value: string; }\n" +
                    "}\n" +
                    "module Legacy { export const value: number = 1; }\n",
            },
            [2322, 1540]),
        new DifferentialCase(
            "ambient-module-initializer",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    "declare namespace Values { const answer: number; }\n" +
                    "declare module \"pkg\" { export const value: number = 1; }\n",
            },
            [1039]),
        new DifferentialCase(
            "nested-namespace-and-ambient-module",
            StrictConfig,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["src/main.ts"] =
                    "namespace Outer.Inner { export const value: number = 1; }\n" +
                    "namespace Outer { export interface Added { x: number; } }\n" +
                    "namespace Scope { declare module \"pkg\" {} }\n",
            },
            [2435]),
    ];

    private static List<string> RunCSharp(OracleRequest request)
    {
        var lines = new List<string>();
        (CheckerProgram program, CheckerApi checker) = LoadProgram(request);
        SourceFile[] files = program.SourceFiles();
        EmitInt(lines, "fileCount", files.Length);
        for (int index = 0; index < files.Length; index++)
        {
            SourceFile file = files[index];
            string prefix = "file." + index.ToString(CultureInfo.InvariantCulture);
            Emit(lines, prefix + ".path", Normalize(file.FileName.AsString(), request.Root));
            Diagnostic[]? first = checker.GetDiagnostics(file);
            EmitDiagnostics(lines, prefix + ".first", first, request.Root);
            Diagnostic[]? second = checker.GetDiagnostics(file);
            EmitDiagnostics(lines, prefix + ".second", second, request.Root);
            if (request.Suggestions)
            {
                Diagnostic[]? suggestionFirst = checker.GetSuggestionDiagnostics(file);
                EmitDiagnostics(lines, prefix + ".suggestionsFirst", suggestionFirst, request.Root);
                Diagnostic[]? suggestionSecond = checker.GetSuggestionDiagnostics(file);
                EmitDiagnostics(lines, prefix + ".suggestionsSecond", suggestionSecond, request.Root);
                Diagnostic[]? errorsAfterSuggestions = checker.GetDiagnostics(file);
                EmitDiagnostics(lines, prefix + ".errorsAfterSuggestions", errorsAfterSuggestions, request.Root);
            }

            EmitInferredTypes(lines, prefix, checker, file);
        }

        return lines;
    }

    private static int VerifyExplicitBoundaries(string fixtureContainer)
    {
        (string Id, string Source, string ExpectedToken, string? Config, bool Suggestion)[] cases =
        [
            ("var-declaration", "var x: number = \"bad\";", "var variable declarations", null, false),
            (
                "import-equals-declaration",
                "import x = require(\"m\");",
                "ImportEqualsDeclaration",
                null,
                false
            ),
            (
                "namespace-export-declaration",
                "export as namespace Sample;",
                "NamespaceExportDeclaration",
                null,
                false
            ),
            (
                "interface-variance-marker",
                "interface Box<out T> { value: T; }",
                "type-parameter variance marker checking",
                null,
                false
            ),
        ];

        foreach ((string id, string source, string expectedToken, string? config, bool suggestion) in cases)
        {
            string projectRoot = CreateFixture(
                Path.Combine(fixtureContainer, "boundary-" + id),
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["tsconfig.json"] = config ?? StrictConfig,
                    ["src/main.ts"] = source,
                });
            var request = new OracleRequest(id, "tsconfig.json", projectRoot.Replace('\\', '/'), false);
            (CheckerProgram program, CheckerApi checker) = LoadProgram(request);
            SourceFile file = program.SourceFiles().Single();
            try
            {
                _ = suggestion
                    ? checker.GetSuggestionDiagnostics(file)
                    : checker.GetDiagnostics(file);
            }
            catch (NotSupportedException exception) when (
                exception.Message.Contains(expectedToken, StringComparison.Ordinal))
            {
                try
                {
                    _ = suggestion
                        ? checker.GetSuggestionDiagnostics(file)
                        : checker.GetDiagnostics(file);
                }
                catch (NotSupportedException repeated) when (
                    repeated.Message.Contains(expectedToken, StringComparison.Ordinal))
                {
                    continue;
                }
                catch (NotSupportedException repeated)
                {
                    throw new InvalidDataException(
                        $"Boundary '{id}' raised a different explicit failure on retry: {repeated.Message}",
                        repeated);
                }

                throw new InvalidDataException(
                    $"Boundary '{id}' did not repeat its explicit failure on retry.");
            }
            catch (NotSupportedException exception)
            {
                throw new InvalidDataException(
                    $"Boundary '{id}' raised an unexpected explicit failure: {exception.Message}",
                    exception);
            }

            throw new InvalidDataException(
                $"Expected NotSupportedException containing '{expectedToken}' for boundary '{id}'.");
        }

        return cases.Length;
    }

    private static List<VariableDeclaration> CollectInferredVariables(SourceFile file)
    {
        var declarations = new List<VariableDeclaration>();
        void Visit(Node node)
        {
            if (node is VariableDeclaration { Type: null } declaration)
            {
                declarations.Add(declaration);
            }

            _ = node.ForEachChild(child =>
            {
                Visit(child);
                return false;
            });
        }

        Visit(file.AsNode());
        return declarations;
    }

    private static void EmitInferredTypes(
        List<string> lines,
        string prefix,
        CheckerApi checker,
        SourceFile file)
    {
        List<VariableDeclaration> declarations = CollectInferredVariables(file);
        EmitInt(lines, prefix + ".inferred.count", declarations.Count);
        for (int index = 0; index < declarations.Count; index++)
        {
            VariableDeclaration declaration = declarations[index];
            string item = prefix + ".inferred." + index.ToString(CultureInfo.InvariantCulture);
            EmitInt(lines, item + ".pos", declaration.Pos());
            EmitInt(lines, item + ".end", declaration.End());
            Symbol symbol = declaration.Symbol
                ?? throw new InvalidOperationException("Unannotated variable declaration has no symbol.");
            CheckerType type = checker.GetTypeOfSymbol(symbol);
            Emit(lines, item + ".type", checker.TypeToString(type));
            EmitInt(lines, item + ".flags", unchecked((int)(uint)type.Flags()));
            EmitInt(lines, item + ".objectFlags", unchecked((int)(uint)type.ObjectFlags()));
            EmitInt(lines, item + ".kind", (byte)type.Kind());
        }
    }

    private static int VerifyFailureSinkBridge(string fixtureContainer)
    {
        string projectRoot = CreateFixture(
            Path.Combine(fixtureContainer, "bridge-sink"),
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["tsconfig.json"] = StrictConfig,
                ["src/main.ts"] =
                    "let first: number = \"a\";\n" +
                    "let second: string = 1;\n",
            });
        var request = new OracleRequest("bridge-sink", "tsconfig.json", projectRoot.Replace('\\', '/'), false);
        (CheckerProgram program, CheckerApi checker) = LoadProgram(request);
        SourceFile file = program.SourceFiles().Single();
        var failures = new List<TypeAssignabilityFailure>();
        checker.TypeAssignabilityFailureSink = failures.Add;
        Diagnostic[]? first = checker.GetDiagnostics(file);
        if (failures.Count != 2 || first is not { Length: 2 } ||
            first.Any(static diagnostic => diagnostic.Code() != 2322))
        {
            throw new InvalidDataException(
                "TypeAssignabilityFailureSink was not bridged to two real TS2322 diagnostics.");
        }

        Diagnostic[]? second = checker.GetDiagnostics(file);
        if (failures.Count != 2 || second is not { Length: 2 } ||
            first.Zip(second).Any(static pair =>
                pair.First.Code() != pair.Second.Code() ||
                pair.First.Pos() != pair.Second.Pos() ||
                pair.First.End() != pair.Second.End() ||
                !string.Equals(pair.First.ToString(), pair.Second.ToString(), StringComparison.Ordinal)))
        {
            throw new InvalidDataException(
                "Repeated source checking duplicated diagnostics or bypassed TypeChecked state.");
        }

        return 2;
    }

    private static int VerifyFailureIsolation(string fixtureContainer)
    {
        string projectRoot = CreateFixture(
            Path.Combine(fixtureContainer, "failure-isolation"),
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["tsconfig.json"] = TwoFileConfig,
                ["src/a.ts"] = "import x = require(\"m\");\n",
                ["src/b.ts"] = "let value: number = \"bad\";\n",
            });
        var request = new OracleRequest("failure-isolation", "tsconfig.json", projectRoot.Replace('\\', '/'), false);
        (CheckerProgram program, CheckerApi checker) = LoadProgram(request);
        SourceFile a = program.GetSourceFile(
            TsPathUtil.RootedDirectoryPathFromAbsolute(request.Root).ResolveFile("src/a.ts"))
            ?? throw new InvalidDataException("Failure-isolation source a.ts was not loaded.");
        SourceFile b = program.GetSourceFile(
            TsPathUtil.RootedDirectoryPathFromAbsolute(request.Root).ResolveFile("src/b.ts"))
            ?? throw new InvalidDataException("Failure-isolation source b.ts was not loaded.");

        ExpectDiagnosticIsolationFailure(checker, a, suggestion: false);
        Diagnostic[]? firstB = checker.GetDiagnostics(b);
        AssertIsolatedDiagnostic(firstB);
        ExpectDiagnosticIsolationFailure(checker, a, suggestion: false);
        Diagnostic[]? secondB = checker.GetDiagnostics(b);
        AssertIsolatedDiagnostic(secondB);
        if (!firstB!.SequenceEqual(secondB!, DiagnosticIdentityComparer.Instance))
        {
            throw new InvalidDataException("Repeated check of file b changed diagnostics after repeated failure in file a.");
        }

        ExpectDiagnosticIsolationFailure(checker, a, suggestion: true);
        AssertIsolatedDiagnostic(checker.GetDiagnostics(b));
        return 3;
    }

    private static void ExpectDiagnosticIsolationFailure(CheckerApi checker, SourceFile file, bool suggestion)
    {
        try
        {
            _ = suggestion
                ? checker.GetSuggestionDiagnostics(file)
                : checker.GetDiagnostics(file);
        }
        catch (NotSupportedException exception) when (
            exception.Message.Contains("ImportEqualsDeclaration", StringComparison.Ordinal))
        {
            return;
        }

        throw new InvalidDataException(
            "Unsupported file did not retain its explicit import-equals boundary.");
    }

    private static void AssertIsolatedDiagnostic(Diagnostic[]? diagnostics)
    {
        if (diagnostics is not { Length: 1 } ||
            diagnostics[0].Code() != 2322 ||
            diagnostics[0].File() is null ||
            !diagnostics[0].File()!.FileName.AsString().EndsWith("/src/b.ts", StringComparison.Ordinal))
        {
            throw new InvalidDataException(
                "A failure in file a polluted or blocked diagnostics for file b.");
        }
    }

    private sealed class DiagnosticIdentityComparer : IEqualityComparer<Diagnostic>
    {
        internal static readonly DiagnosticIdentityComparer Instance = new();

        public bool Equals(Diagnostic? x, Diagnostic? y) =>
            ReferenceEquals(x, y) ||
            (x is not null && y is not null &&
             x.Code() == y.Code() && x.Pos() == y.Pos() && x.End() == y.End() &&
             x.Category() == y.Category() &&
             string.Equals(x.ToString(), y.ToString(), StringComparison.Ordinal));

        public int GetHashCode(Diagnostic obj) =>
            HashCode.Combine(obj.Code(), obj.Pos(), obj.End(), obj.Category(), obj.ToString());
    }

    private static (CheckerProgram Program, CheckerApi Checker) LoadProgram(OracleRequest request)
    {
        RootedDirectoryPath rootDirectory = TsPathUtil.RootedDirectoryPathFromAbsolute(request.Root);
        RootedFilePath configFileName = rootDirectory.ResolveFile(request.Config);
        ProgramGraph graph = ProgramGraphLoader.LoadFromConfigFile(configFileName, OsVfs.FS());
        var program = new CheckerProgram(graph);
        CheckerApi checker = CheckerApi.NewChecker(program);
        return (program, checker);
    }

    private static void Emit(List<string> lines, string key, string value) =>
        lines.Add(key + "\t" + EscapeLine(value));

    private static void EmitBool(List<string> lines, string key, bool value) =>
        lines.Add(key + "\t" + (value ? "true" : "false"));

    private static void EmitInt(List<string> lines, string key, int value) =>
        lines.Add(key + "\t" + value.ToString(CultureInfo.InvariantCulture));

    private static void EmitStrings(List<string> lines, string prefix, string[]? values)
    {
        EmitBool(lines, prefix + ".nil", values is null);
        if (values is null)
        {
            return;
        }

        EmitInt(lines, prefix + ".length", values.Length);
        for (int index = 0; index < values.Length; index++)
        {
            Emit(lines, prefix + "." + index.ToString(CultureInfo.InvariantCulture), values[index]);
        }
    }

    private static void EmitDiagnostics(
        List<string> lines,
        string prefix,
        Diagnostic[]? diagnostics,
        string normalizeRoot)
    {
        EmitBool(lines, prefix + ".nil", diagnostics is null);
        EmitInt(lines, prefix + ".count", diagnostics?.Length ?? 0);
        if (diagnostics is null)
        {
            return;
        }

        for (int index = 0; index < diagnostics.Length; index++)
        {
            EmitDiagnostic(
                lines,
                prefix + "." + index.ToString(CultureInfo.InvariantCulture),
                diagnostics[index],
                normalizeRoot);
        }
    }

    private static void EmitDiagnostic(
        List<string> lines,
        string prefix,
        Diagnostic? diagnostic,
        string normalizeRoot)
    {
        EmitBool(lines, prefix + ".nil", diagnostic is null);
        if (diagnostic is null)
        {
            return;
        }

        string fileName = diagnostic.File() is { } file
            ? Normalize(file.FileName.AsString(), normalizeRoot)
            : "-";
        EmitInt(lines, prefix + ".code", diagnostic.Code());
        EmitInt(lines, prefix + ".category", (int)diagnostic.Category());
        EmitInt(lines, prefix + ".pos", diagnostic.Pos());
        EmitInt(lines, prefix + ".end", diagnostic.End());
        EmitInt(lines, prefix + ".len", diagnostic.Len());
        Emit(lines, prefix + ".key", diagnostic.MessageKey().Value);
        Emit(lines, prefix + ".text", diagnostic.ToString());
        Emit(lines, prefix + ".file", fileName);
        EmitBool(lines, prefix + ".skipped", diagnostic.SkippedOnNoEmit());
        EmitBool(lines, prefix + ".unnecessary", diagnostic.ReportsUnnecessary());
        EmitBool(lines, prefix + ".deprecated", diagnostic.ReportsDeprecated());
        EmitStrings(lines, prefix + ".args", diagnostic.MessageArgs());

        Diagnostic[]? chain = diagnostic.MessageChain();
        EmitBool(lines, prefix + ".chain.nil", chain is null);
        if (chain is not null)
        {
            EmitInt(lines, prefix + ".chain.length", chain.Length);
            for (int index = 0; index < chain.Length; index++)
            {
                EmitDiagnostic(
                    lines,
                    prefix + ".chain." + index.ToString(CultureInfo.InvariantCulture),
                    chain[index],
                    normalizeRoot);
            }
        }

        Diagnostic[]? related = diagnostic.RelatedInformation();
        EmitBool(lines, prefix + ".related.nil", related is null);
        if (related is not null)
        {
            EmitInt(lines, prefix + ".related.length", related.Length);
            for (int index = 0; index < related.Length; index++)
            {
                EmitDiagnostic(
                    lines,
                    prefix + ".related." + index.ToString(CultureInfo.InvariantCulture),
                    related[index],
                    normalizeRoot);
            }
        }
    }

    private static string EscapeLine(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\r", "\\r", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal)
            .Replace("\t", "\\t", StringComparison.Ordinal);

    private static string Normalize(string value, string normalizeRoot)
    {
        value = value.Replace('\\', '/');
        string root = normalizeRoot.Replace('\\', '/').TrimEnd('/');
        if (root.Length == 0)
        {
            return value;
        }

        while (true)
        {
            int index = value.IndexOf(root, StringComparison.OrdinalIgnoreCase);
            if (index < 0)
            {
                return value;
            }

            value = value[..index] + "<ROOT>" + value[(index + root.Length)..];
        }
    }

    private static string FindRepositoryRoot()
    {
        foreach (string start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            for (DirectoryInfo? directory = new(start); directory is not null; directory = directory.Parent)
            {
                if (File.Exists(Path.Combine(directory.FullName, "TypeScriptCS.slnx")) &&
                    Directory.Exists(Path.Combine(directory.FullName, "eng", "verify", "checksource")))
                {
                    return directory.FullName;
                }
            }
        }

        throw new DirectoryNotFoundException("Could not locate the repository root.");
    }

    private static string ParseArguments(string repositoryRoot, string[] args)
    {
        string? requestedUpstream = null;
        for (int index = 0; index < args.Length; index++)
        {
            if (args[index] == "--upstream" && index + 1 < args.Length)
            {
                requestedUpstream = args[++index];
            }
            else
            {
                throw new ArgumentException(
                    $"Unknown or incomplete argument '{args[index]}'. Usage: CheckSourceVerifier [--upstream <tsc/internal>]");
            }
        }

        string upstream = requestedUpstream ?? Path.Combine(
            Directory.GetParent(repositoryRoot)?.FullName ?? repositoryRoot,
            "upstream",
            "tsc",
            "internal");
        upstream = Path.GetFullPath(upstream);
        if (!File.Exists(Path.Combine(upstream, "compiler", "program.go")) ||
            !File.Exists(Path.Combine(upstream, "checker", "checker.go")))
        {
            throw new DirectoryNotFoundException(
                $"Upstream internal directory was not found: {upstream}");
        }

        return upstream;
    }

    private static string CreateFixture(string projectRoot, IReadOnlyDictionary<string, string> files)
    {
        Directory.CreateDirectory(projectRoot);
        foreach ((string relativePath, string contents) in files)
        {
            string fullPath = Path.Combine(projectRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            string? directory = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(fullPath, contents, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }

        return projectRoot;
    }

    private static async Task<List<OracleResponse>> RunGoOracleAsync(
        string repositoryRoot,
        string upstreamInternal,
        string upstreamRoot,
        string temporaryDirectory,
        List<OracleRequest> requests)
    {
        string oracleMain = Path.Combine(repositoryRoot, "eng", "verify", "checksource", "oracle", "main.go");
        string oracleHook = Path.Combine(repositoryRoot, "eng", "verify", "checksource", "oracle_hook.go");
        string oracleCompilerHook = Path.Combine(repositoryRoot, "eng", "verify", "checksource", "oracle_compiler_hook.go");
        string goSumPath = Path.Combine(upstreamRoot, "go.sum");
        if (!File.Exists(oracleMain) ||
            !File.Exists(oracleHook) ||
            !File.Exists(oracleCompilerHook) ||
            !File.Exists(goSumPath))
        {
            throw new FileNotFoundException("Required Go oracle sources or upstream go.sum were not found.");
        }

        string goDirectory = Path.Combine(temporaryDirectory, "oracle-go");
        string overlayDirectory = Path.Combine(temporaryDirectory, "oracle-overlay");
        Directory.CreateDirectory(goDirectory);
        Directory.CreateDirectory(overlayDirectory);
        File.Copy(oracleMain, Path.Combine(goDirectory, "main.go"));
        File.Copy(goSumPath, Path.Combine(goDirectory, "go.sum"));
        string backingHook = Path.Combine(overlayDirectory, "oracle_hook.go");
        string backingCompilerHook = Path.Combine(overlayDirectory, "oracle_compiler_hook.go");
        File.Copy(oracleHook, backingHook);
        File.Copy(oracleCompilerHook, backingCompilerHook);

        await File.WriteAllTextAsync(
            Path.Combine(goDirectory, "go.mod"),
            "module github.com/microsoft/TypeScript/tsc/checksourceoracle\n\n" +
            "go 1.27\n\n" +
            "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
            $"replace github.com/microsoft/TypeScript/tsc => {upstreamRoot.Replace('\\', '/')}\n",
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        string virtualHook = Path.Combine(upstreamInternal, "checker", "zz_tscs_checksource_oracle.go")
            .Replace('\\', '/');
        string virtualCompilerHook = Path.Combine(upstreamInternal, "compiler", "zz_tscs_checksource_oracle.go")
            .Replace('\\', '/');
        string overlayJson = JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["Replace"] = new Dictionary<string, string>
            {
                [virtualHook] = backingHook.Replace('\\', '/'),
                [virtualCompilerHook] = backingCompilerHook.Replace('\\', '/'),
            },
        });
        await File.WriteAllTextAsync(
            Path.Combine(goDirectory, "overlay.json"),
            overlayJson,
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        string goCommand = Environment.GetEnvironmentVariable("TSCS_GO1274") is { Length: > 0 } resolvedGo
            ? resolvedGo
            : "go";
        string requestJson = JsonSerializer.Serialize(requests, JsonOptions);
        string output = await RunProcessAsync(
            goCommand,
            ["run", "-mod=mod", "-overlay", "overlay.json", "."],
            goDirectory,
            new Dictionary<string, string>
            {
                ["GOTOOLCHAIN"] = Path.IsPathRooted(goCommand) ? "local" : "go1.27.4",
                ["GOWORK"] = "off",
                ["GOPROXY"] = "off",
            },
            requestJson);

        OracleResponse[]? responses = JsonSerializer.Deserialize<OracleResponse[]>(output, JsonOptions);
        if (responses is null)
        {
            throw new InvalidDataException("The Go oracle returned an empty response.");
        }

        return [.. responses];
    }

    private static async Task<string> RunProcessAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        string workingDirectory,
        IReadOnlyDictionary<string, string> environment,
        string standardInput)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = fileName,
            WorkingDirectory = workingDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (string argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        foreach ((string key, string value) in environment)
        {
            startInfo.Environment[key] = value;
        }

        using var process = new Process { StartInfo = startInfo };
        if (!process.Start())
        {
            throw new InvalidOperationException("Unable to start the Go oracle process.");
        }

        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = process.StandardError.ReadToEndAsync();
        await process.StandardInput.WriteAsync(standardInput);
        process.StandardInput.Close();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("The Go oracle process exceeded 120 seconds.");
        }

        string stdout = await stdoutTask;
        string stderr = await stderrTask;
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"The Go oracle exited with code {process.ExitCode.ToString(CultureInfo.InvariantCulture)}: {stderr}");
        }

        return stdout;
    }

    private static void CompareSnapshots(
        IReadOnlyList<OracleResponse> expectedSnapshots,
        IReadOnlyList<OracleResponse> actualSnapshots)
    {
        if (expectedSnapshots.Count != actualSnapshots.Count)
        {
            throw new InvalidDataException("The C# and Go snapshot counts differ.");
        }

        for (int snapshotIndex = 0; snapshotIndex < expectedSnapshots.Count; snapshotIndex++)
        {
            OracleResponse expected = expectedSnapshots[snapshotIndex];
            OracleResponse actual = actualSnapshots[snapshotIndex];
            if (!string.Equals(expected.Id, actual.Id, StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    $"Snapshot ID mismatch: C# '{expected.Id}', Go '{actual.Id}'.");
            }

            if (actual.Error.Length != 0)
            {
                throw new InvalidDataException($"Go oracle error in case '{actual.Id}': {actual.Error}");
            }

            int count = Math.Max(expected.Lines.Length, actual.Lines.Length);
            for (int index = 0; index < count; index++)
            {
                string? expectedLine = index < expected.Lines.Length ? expected.Lines[index] : null;
                string? actualLine = index < actual.Lines.Length ? actual.Lines[index] : null;
                if (!string.Equals(expectedLine, actualLine, StringComparison.Ordinal))
                {
                    throw new InvalidDataException(
                        $"Go oracle mismatch in case '{expected.Id}' at line {(index + 1).ToString(CultureInfo.InvariantCulture)}.\n" +
                        $"C#: {expectedLine ?? "<missing>"}\nGo: {actualLine ?? "<missing>"}");
                }
            }
        }
    }

    private static void VerifyExpectedGoDiagnostics(
        IReadOnlyList<OracleResponse> goSnapshots,
        IReadOnlyList<DifferentialCase> cases)
    {
        for (int caseIndex = 0; caseIndex < cases.Count; caseIndex++)
        {
            DifferentialCase item = cases[caseIndex];
            if (item.ExpectedPerFileDiagnosticCodes is { } expectedFiles)
            {
                if (expectedFiles.Length != item.Files.Count)
                {
                    throw new InvalidDataException(
                        $"Case '{item.Id}' expected diagnostics for {expectedFiles.Length} files, " +
                        $"but declares {item.Files.Count} source files.");
                }

                for (int fileIndex = 0; fileIndex < expectedFiles.Length; fileIndex++)
                {
                    int[] actualFile = ReadGoDiagnosticCodes(goSnapshots[caseIndex].Lines, fileIndex);
                    if (!actualFile.AsSpan().SequenceEqual(expectedFiles[fileIndex]))
                    {
                        throw new InvalidDataException(
                            $"Go diagnostic code mismatch in case '{item.Id}' file {fileIndex}: " +
                            $"expected [{string.Join(", ", expectedFiles[fileIndex])}], " +
                            $"actual [{string.Join(", ", actualFile)}].");
                    }
                }

            }
            else if (item.ExpectedDiagnosticCodes is { } expected)
            {
                int[] actual = ReadGoDiagnosticCodes(goSnapshots[caseIndex].Lines, 0);
                if (!actual.AsSpan().SequenceEqual(expected))
                {
                    throw new InvalidDataException(
                        $"Go diagnostic code mismatch in case '{item.Id}': " +
                        $"expected [{string.Join(", ", expected)}], actual [{string.Join(", ", actual)}].");
                }
            }

            if (item.ExpectedSuggestionCodes is { } expectedSuggestions)
            {
                int[] actualSuggestions = ReadGoDiagnosticCodes(
                    goSnapshots[caseIndex].Lines,
                    0,
                    "suggestionsFirst");
                if (!actualSuggestions.AsSpan().SequenceEqual(expectedSuggestions))
                {
                    throw new InvalidDataException(
                        $"Go suggestion code mismatch in case '{item.Id}': " +
                        $"expected [{string.Join(", ", expectedSuggestions)}], " +
                        $"actual [{string.Join(", ", actualSuggestions)}].");
                }
            }
        }
    }

    private static int[] ReadGoDiagnosticCodes(string[] lines, int fileIndex, string section = "first")
    {
        string prefix = "file." + fileIndex.ToString(CultureInfo.InvariantCulture) + "." + section + ".";
        const string codeMarker = ".code\t";
        var indexedCodes = new List<(int Index, int Code)>();
        foreach (string line in lines)
        {
            if (!line.StartsWith(prefix, StringComparison.Ordinal))
            {
                continue;
            }

            int marker = line.IndexOf(codeMarker, StringComparison.Ordinal);
            if (marker < 0)
            {
                continue;
            }

            string indexText = line[prefix.Length..marker];
            if (!int.TryParse(indexText, NumberStyles.None, CultureInfo.InvariantCulture, out int diagnosticIndex) ||
                !int.TryParse(line[(marker + codeMarker.Length)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out int code))
            {
                continue;
            }

            indexedCodes.Add((diagnosticIndex, code));
        }

        return [.. indexedCodes.OrderBy(static item => item.Index).Select(static item => item.Code)];
    }

    private static void TryDeleteDirectory(string directory)
    {
        try
        {
            Directory.Delete(directory, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
