// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/checker/checker.go and internal/checker/flow.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: differential verifier for the Checker/Expressions
// identifier slice using the real Program, binder, diagnostics, and Go checker.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Checker;
using TypeScriptCS.Compiler.Graph;
using TypeScriptCS.Core;
using TypeScriptCS.JsNum;
using TypeScriptCS.TsPath;
using TypeScriptCS.Vfs.OsVfs;
using CheckerApi = TypeScriptCS.Checker.Checker;
using CheckerProgram = TypeScriptCS.Checker.Program;
using CheckerType = TypeScriptCS.Checker.Type;
using Diagnostic = TypeScriptCS.Ast.Diagnostic;
using TsPathUtil = TypeScriptCS.TsPath.TsPath;

namespace CheckIdentifierVerifier;

internal sealed record OracleRequest(
    string Id,
    string Config,
    string Root,
    string Mode,
    int Occurrence,
    string TargetFile = "src/main.ts");

internal sealed record OracleResponse(string Id, string Error, string[] Lines);

internal sealed record DifferentialCase(
    string Id,
    string Mode,
    string Source,
    int Occurrence,
    string Config,
    int[] ExpectedCodes,
    string? ExpectedTypeContains,
    IReadOnlyDictionary<string, string>? ExtraFiles = null,
    string TargetFile = "src/main.ts",
    int[]? ExpectedSuggestionCodes = null,
    bool? ExpectedAliasReferenced = null);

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
            "target": "es2022",
            "module": "esnext",
            "moduleResolution": "bundler"
          },
          "files": ["src/main.ts"]
        }
        """;

    private const string StrictNoImplicitAnyConfig = """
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

    private const string LooseNullConfig = """
        {
          "compilerOptions": {
            "noLib": true,
            "strict": true,
            "strictNullChecks": false,
            "target": "es2022",
            "module": "esnext",
            "moduleResolution": "bundler"
          },
          "files": ["src/main.ts"]
        }
        """;

    private const string ShadowSource =
        "let x: string = \"outer\"; { let x: number = 1; const inner: number = x; } const outer: string = x;\n";

    private const string AliasConfig = """
        {
          "compilerOptions": {
            "noLib": true,
            "strict": true,
            "noImplicitAny": false,
            "target": "es2022",
            "module": "esnext",
            "moduleResolution": "bundler"
          },
          "include": ["src/**/*.ts"]
        }
        """;

    private const string AliasVerbatimConfig = """
        {
          "compilerOptions": {
            "noLib": true,
            "strict": true,
            "noImplicitAny": false,
            "verbatimModuleSyntax": true,
            "target": "es2022",
            "module": "esnext",
            "moduleResolution": "bundler"
          },
          "include": ["src/**/*.ts"]
        }
        """;

    private static Dictionary<string, string> AliasExtraFiles() => new(StringComparer.Ordinal)
    {
        ["src/lib.ts"] = """
            /** @deprecated legacy value */
            export const oldValue: number = 1;
            export const freshValue: number = 2;
            """,
        ["src/lib-values.ts"] = """
            export const originalValue: number = 3;
            """,
        ["src/bridge.ts"] = """
            export { originalValue as midValue } from "./lib-values";
            """,
    };

    private static async Task<int> Main(string[] args)
    {
        try
        {
            Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            string repositoryRoot = FindRepositoryRoot();
            string upstreamInternal = ParseArguments(repositoryRoot, args);
            string upstreamRoot = Directory.GetParent(upstreamInternal)?.FullName
                ?? throw new DirectoryNotFoundException("Upstream internal directory has no parent.");

            DifferentialCase[] cases = BuildCases();
            string temporaryDirectory = Path.Combine(
                Path.GetTempPath(),
                "tscs-checkidentifier-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
            Directory.CreateDirectory(temporaryDirectory);
            try
            {
                string fixtureContainer = Path.Combine(temporaryDirectory, "cases");
                var csharpSnapshots = new List<OracleResponse>(cases.Length);
                var requests = new List<OracleRequest>(cases.Length);
                foreach (DifferentialCase item in cases)
                {
                    var files = new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        ["tsconfig.json"] = item.Config,
                        [item.TargetFile] = item.Source,
                    };
                    if (item.ExtraFiles is not null)
                    {
                        foreach ((string path, string source) in item.ExtraFiles)
                        {
                            files[path] = source;
                        }
                    }

                    string projectRoot = CreateFixture(
                        Path.Combine(fixtureContainer, item.Id),
                        files);
                    var request = new OracleRequest(
                        item.Id,
                        "tsconfig.json",
                        projectRoot.Replace('\\', '/'),
                        item.Mode,
                        item.Occurrence,
                        item.TargetFile);
                    string[] lines = RunCSharp(request);
                    VerifyExpectations(item, lines);
                    csharpSnapshots.Add(new OracleResponse(item.Id, string.Empty, lines));
                    requests.Add(request);
                }

                List<OracleResponse> goSnapshots = await RunGoOracleAsync(
                    repositoryRoot,
                    upstreamInternal,
                    upstreamRoot,
                    temporaryDirectory,
                    requests);
                CompareSnapshots(csharpSnapshots, goSnapshots);

                int boundaryChecks = VerifyExplicitBoundaries(fixtureContainer);
                Console.WriteLine(
                    $"PASS check identifier: {cases.Length.ToString(CultureInfo.InvariantCulture)} Go differential cases " +
                    $"({csharpSnapshots.Sum(static snapshot => snapshot.Lines.Length).ToString(CultureInfo.InvariantCulture)} observations), " +
                    $"{boundaryChecks.ToString(CultureInfo.InvariantCulture)} explicit unsupported-flow boundaries.");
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
                or TimeoutException
                or UnauthorizedAccessException)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static DifferentialCase[] BuildCases() =>
    [
        new(
            "source.priorityMismatch",
            "source",
            "let a: number = 1;\nconst b: string = a;\n",
            -1,
            StrictConfig,
            [2322],
            null),
        new(
            "source.validBinding",
            "source",
            "let a: number = 1;\nconst b: number = a;\n",
            -1,
            StrictConfig,
            [],
            null),
        new(
            "source.unresolved",
            "source",
            "const a: number = missing;\n",
            -1,
            StrictConfig,
            [2304],
            null),
        new(
            "source.utf8Unresolved",
            "source",
            "// 中文😀\nconst 正确: number = 1;\nconst b: string = 未声明;\n",
            -1,
            StrictConfig,
            [2304],
            null),
        new(
            "source.uninitialized",
            "source",
            "let a: number;\nconst b: number = a;\n",
            -1,
            StrictConfig,
            [2454],
            null),
        new(
            "source.uninitializedLoose",
            "source",
            "let a: number;\nconst b: number = a;\n",
            -1,
            LooseNullConfig,
            [],
            null),
        new(
            "source.multipleDeclarations",
            "source",
            "let a: number = 1, b: string = a;\n",
            -1,
            StrictConfig,
            [2322],
            null),
        new(
            "source.parenthesized",
            "source",
            "let a: number = 1;\nconst b: string = (a);\n",
            -1,
            StrictConfig,
            [2322],
            null),
        new(
            "source.unionBinding",
            "source",
            "let a: string | number = \"x\";\nconst b: string = a;\n",
            -1,
            StrictConfig,
            [],
            null),
        new(
            "source.literalUnionBinding",
            "source",
            "let a: \"a\" | 1 = \"a\";\nconst b: \"a\" = a;\n",
            -1,
            StrictConfig,
            [],
            null),
        new(
            "source.conditionalNarrowing",
            "source",
            "let a: string | number;\n" +
            "if (typeof a === \"string\") { const b: string = a; } else { const c: number | string = a; }\n",
            -1,
            StrictConfig,
            [2454, 2454],
            null),
        new(
            "source.useBeforeDeclaration",
            "source",
            "let copy: number = later;\nlet later: number = 1;\n",
            -1,
            StrictConfig,
            [2448, 2454],
            null),
        new(
            "source.selfInitializer",
            "source",
            "let a: number = a;\n",
            -1,
            StrictConfig,
            [2448, 2454],
            null),
        new(
            "source.blockUseBeforeDeclaration",
            "source",
            "{\n  let copy: number = later;\n  let later: number = 1;\n}\n",
            -1,
            StrictConfig,
            [2448, 2454],
            null),
        new(
            "source.shadowedUseBeforeDeclaration",
            "source",
            "let value: number = 1;\n" +
            "{\n  let result: string = value;\n  let value: string = \"inner\";\n}\n",
            -1,
            StrictConfig,
            [2448, 2454],
            null),
        new(
            "source.nestedShadowDoesNotLeak",
            "source",
            "let value: number = 1;\n" +
            "{\n  let copy: number = value;\n  { let value: string = \"inner\"; }\n}\n",
            -1,
            StrictConfig,
            [],
            null),
        new(
            "source.multipleUsesBeforeDeclaration",
            "source",
            "let first: number = later + later;\nlet later: number = 1;\n",
            -1,
            StrictConfig,
            [2448, 2448, 2454, 2454],
            null),
        new(
            "source.utf8UseBeforeDeclaration",
            "source",
            "// 中文😀\nlet 副本: number = 后续;\nlet 后续: number = 1;\n",
            -1,
            StrictConfig,
            [2448, 2454],
            null),
        new(
            "source.sameDeclarationListUseBefore",
            "source",
            "let copy: number = later, later: number = 1;\n",
            -1,
            StrictConfig,
            [2448, 2454],
            null),
        new(
            "source.blockMissing",
            "source",
            "{\n  let copy: number = missing;\n}\n",
            -1,
            StrictConfig,
            [2304],
            null),
        new(
            "source.closureConditionFlow",
            "source",
            "function outer(flag: boolean) {\n" +
            "  let value: string | number = 1;\n" +
            "  if (flag && flag) { value = \"ready\"; }\n" +
            "  return () => value;\n" +
            "}\n",
            -1,
            StrictConfig,
            [],
            null),
        new(
            "expr.numberBinding",
            "expression",
            "let a: number = 1;\nconst b: number = a;\n",
            2,
            StrictConfig,
            [],
            "shape=intrinsic:number"),
        new(
            "expr.stringBinding",
            "expression",
            "let a: string = \"x\";\nconst b: string = a;\n",
            2,
            StrictConfig,
            [],
            "shape=intrinsic:string"),
        new(
            "expr.booleanBinding",
            "expression",
            "let a: boolean = true;\nconst b: boolean = a;\n",
            2,
            StrictConfig,
            [],
            "shape=boolean:true:fresh=true"),
        new(
            "expr.constLiteral",
            "expression",
            "const a = 1;\nconst b: 1 = a;\n",
            2,
            StrictNoImplicitAnyConfig,
            [],
            "shape=number:3FF0000000000000:fresh=true"),
        new(
            "expr.stringLiteral",
            "expression",
            "const a = \"x\";\nconst b: \"x\" = a;\n",
            2,
            StrictNoImplicitAnyConfig,
            [],
            "shape=string:78:fresh=true"),
        new(
            "expr.unionReduced",
            "expression",
            "let a: string | number = \"x\";\nconst b: string = a;\n",
            2,
            StrictConfig,
            [],
            "shape=intrinsic:string"),
        new(
            "expr.literalUnionReduced",
            "expression",
            "let a: \"a\" | 1 = \"a\";\nconst b: \"a\" = a;\n",
            2,
            StrictConfig,
            [],
            "shape=string:61"),
        new(
            "expr.shadowInner",
            "expression",
            ShadowSource,
            3,
            StrictConfig,
            [],
            "shape=intrinsic:number"),
        new(
            "expr.shadowOuter",
            "expression",
            ShadowSource,
            5,
            StrictConfig,
            [],
            "shape=intrinsic:string"),
        new(
            "expr.assignmentFlow",
            "expression",
            "let a: number = 1;\na = 2;\nconst b: number = a;\n",
            3,
            StrictConfig,
            [],
            "shape=intrinsic:number"),
        new(
            "expr.uninitializedAssigned",
            "expression",
            "let a: number;\na = 1;\nconst b: number = a;\n",
            3,
            StrictConfig,
            [],
            "shape=intrinsic:number"),
        new(
            "expr.compoundAssignment",
            "expression",
            "let a: number = 1;\na += 2;\nconst b: number = a;\n",
            3,
            StrictConfig,
            [],
            "shape=intrinsic:number"),
        new(
            "expr.branchingFlow",
            "expression",
            "let x: string | number;\n" +
            "if (typeof x === \"string\") { x = \"a\"; } else { x = 2; }\nx;\n",
            4,
            StrictConfig,
            [],
            "shape=union:["),
        new(
            "expr.conditionalNarrowing",
            "expression",
            "let a: string | number;\n" +
            "if (typeof a === \"string\") { const b: string = a; } else { a; }\n",
            3,
            StrictConfig,
            [],
            "shape=intrinsic:string"),
        new(
            "expr.conditionalNarrowingElse",
            "expression",
            "let a: string | number;\n" +
            "if (typeof a === \"string\") { const b: string = a; } else { a; }\n",
            4,
            StrictConfig,
            [2454],
            "shape=union:["),
        new(
            "expr.closureConst",
            "expression",
            "const value: string = \"x\";\n" +
            "const read = () => {\n" +
            "    const copy: string = value;\n" +
            "};\n",
            3,
            StrictConfig,
            [],
            "shape=intrinsic:string"),
        new(
            "expr.closureParameter",
            "expression",
            "function outer(param: string) {\n" +
            "  return () => {\n" +
            "    const copy: string = param;\n" +
            "  };\n" +
            "}\n",
            3,
            StrictConfig,
            [],
            "shape=intrinsic:string"),
        new(
            "expr.closureAssignedLet",
            "expression",
            "let value: string | number = 1;\n" +
            "value = \"ready\";\n" +
            "const read = () => value;\n",
            3,
            StrictConfig,
            [],
            "shape=intrinsic:string"),
        new(
            "expr.closureParameterAssigned",
            "expression",
            "function outer(param: string | number) {\n" +
            "  param = \"ready\";\n" +
            "  return () => param;\n" +
            "}\n",
            3,
            StrictConfig,
            [],
            "shape=intrinsic:string"),
        new(
            "expr.closureBeforeLastAssignment",
            "expression",
            "let value: string | number = 1;\n" +
            "const read = () => value;\n" +
            "value = \"ready\";\n",
            2,
            StrictConfig,
            [],
            "shape=union:["),
        new(
            "expr.closureUninitialized",
            "expression",
            "function outer() {\n" +
            "  let value: number;\n" +
            "  const read = () => value;\n" +
            "}\n",
            3,
            StrictConfig,
            [2454],
            "shape=intrinsic:number"),
        new(
            "expr.globalClosureUninitialized",
            "expression",
            "let value: number;\n" +
            "const read = () => value;\n",
            2,
            StrictConfig,
            [],
            "shape=intrinsic:number"),
        new(
            "expr.closureUninitializedAssigned",
            "expression",
            "let value: number;\n" +
            "value = 1;\n" +
            "const read = () => value;\n",
            3,
            StrictConfig,
            [],
            "shape=intrinsic:number"),
        new(
            "expr.closureNestedFunctionAssignment",
            "expression",
            "let value: number;\n" +
            "function init() { value = 1; }\n" +
            "const read = () => value;\n",
            4,
            StrictConfig,
            [],
            "shape=intrinsic:number"),
        new(
            "expr.closureCompoundPosition",
            "expression",
            "let value: string | number = 1;\n" +
            "if (true) {\n" +
            "  value = \"ready\";\n" +
            "  const read = () => value;\n" +
            "}\n",
            3,
            StrictConfig,
            [],
            "shape=union:["),
        new(
            "expr.closureExportPosition",
            "expression",
            "let value: string | number = 1;\n" +
            "value = \"ready\";\n" +
            "export { value };\n" +
            "const read = () => value;\n",
            4,
            StrictConfig,
            [],
            "shape=union:["),
        new(
            "expr.nestedClosureConst",
            "expression",
            "const value: string = \"x\";\n" +
            "const read = () => () => value;\n",
            2,
            StrictConfig,
            [],
            "shape=intrinsic:string"),
        new(
            "expr.moduleClosureConst",
            "expression",
            "namespace N {\n" +
            "  const value: string = \"x\";\n" +
            "  const read = () => value;\n" +
            "}\n",
            3,
            StrictConfig,
            [],
            "shape=intrinsic:string"),
        new(
            "expr.objectMethodClosure",
            "expression",
            "const value: string = \"x\";\n" +
            "({ \n" +
            "  [\"read\"]() { return value; }\n" +
            "});\n",
            1,
            StrictConfig,
            [],
            "shape=intrinsic:string"),
        new(
            "expr.classExpressionMethodClosure",
            "expression",
            "const value: string = \"x\";\n" +
            "(class {\n" +
            "  [\"read\"]() { return value; }\n" +
            "});\n",
            1,
            StrictConfig,
            [],
            "shape=intrinsic:string"),
        new(
            "corpus.vueMakeMap",
            "expression",
            "/**\n" +
            " * Make a map and return a function for checking if a key\n" +
            " * is in that map.\n" +
            " * IMPORTANT: all calls of this function must be prefixed with\n" +
            " * \\/\\*#\\_\\_PURE\\_\\_\\*\\/\n" +
            " * So that rollup can tree-shake them if necessary.\n" +
            " */\n" +
            "\n" +
            "/*@__NO_SIDE_EFFECTS__*/\n" +
            "export function makeMap(str: string): (key: string) => boolean {\n" +
            "  const map = Object.create(null)\n" +
            "  for (const key of str.split(',')) map[key] = 1\n" +
            "  return val => val in map\n" +
            "}\n",
            13,
            StrictConfig,
            [2304, 2304, 2304],
            null),
        new(
            "expr.loopFlow",
            "expression",
            "let value: string | number = 1;\n" +
            "while (true) { value = \"ready\"; }\n" +
            "value;\n",
            2,
            StrictConfig,
            [],
            "shape=union:["),
        new(
            "expr.closureAcrossVoidCall",
            "expression",
            "declare function touch(): void;\n" +
            "let value: string | number = 1;\n" +
            "value = \"ready\";\n" +
            "touch();\n" +
            "const read = () => value;\n",
            5,
            StrictConfig,
            [],
            "shape=intrinsic:string"),
        new(
            "expr.closureAcrossDottedCall",
            "expression",
            "function outer(gate: { touch(): void }) {\n" +
            "  let value: string | number = 1;\n" +
            "  value = \"ready\";\n" +
            "  gate.touch();\n" +
            "  const read = () => value;\n" +
            "}\n",
            8,
            StrictConfig,
            [2304, 2304],
            "shape=intrinsic:string"),
        new(
            "expr.closureAcrossNeverCall",
            "expression",
            "declare function fail(): never;\n" +
            "function outer() {\n" +
            "  let value: number;\n" +
            "  fail();\n" +
            "  const read = () => value;\n" +
            "}\n",
            5,
            StrictConfig,
            [],
            "shape=intrinsic:number"),
        new(
            "expr.closureAcrossAssertionCall",
            "expression",
            "declare function assert(value: unknown): asserts value;\n" +
            "function outer() {\n" +
            "  let value: string | undefined;\n" +
            "  assert(value);\n" +
            "  const read = () => value;\n" +
            "}\n",
            8,
            StrictConfig,
            [],
            "shape=intrinsic:string"),
        new(
            "expr.reachableAfterVoidCall",
            "expression",
            "declare function touch(): void;\n" +
            "function outer() {\n" +
            "  let value: string | number = 1;\n" +
            "  touch();\n" +
            "  value = \"ready\";\n" +
            "  const read = () => value;\n" +
            "}\n",
            6,
            StrictConfig,
            [],
            "shape=intrinsic:string"),
        new(
            "expr.unreachableAfterFalseAssertion",
            "expression",
            "declare function assert(value: unknown): asserts value;\n" +
            "function outer() {\n" +
            "  let value: string | number = 1;\n" +
            "  assert(false);\n" +
            "  value = \"ready\";\n" +
            "  const read = () => value;\n" +
            "}\n",
            8,
            StrictConfig,
            [],
            "shape=union:["),
        new(
            "expr.constAssignTarget",
            "expression",
            "const a: number = 1;\na = 2;\n",
            1,
            StrictConfig,
            [2588],
            "shape=intrinsic:error"),
        new(
            "expr.typeof",
            "expression",
            "let a: number = 1;\nconst b: string = typeof a;\n",
            2,
            StrictConfig,
            [],
            "shape=intrinsic:number"),
        new(
            "expr.uninitialized",
            "expression",
            "let a: number;\nconst b: number = a;\n",
            2,
            StrictConfig,
            [2454],
            "shape=intrinsic:number"),
        new(
            "expr.autoUnassigned",
            "expression",
            "let x;\nx;\n",
            1,
            StrictConfig,
            [],
            "shape=intrinsic:undefined"),
        new(
            "expr.autoAssigned",
            "expression",
            "let x;\nx = 1;\nx;\n",
            2,
            StrictConfig,
            [],
            "shape=intrinsic:number"),
        new(
            "expr.autoForInLoop",
            "expression",
            "let x;\nfor (x in {}) {\nx;\n}\n",
            2,
            StrictConfig,
            [],
            "shape=intrinsic:string"),
        new(
            "expr.autoTryFinally",
            "expression",
            "let x;\ntry {\nx = 1;\n} finally {\nx;\n}\n",
            2,
            StrictConfig,
            [],
            "shape=union:[flags=4"),
        new(
            "expr.autoTryCatchFinally",
            "expression",
            "let x;\ntry {\nx = 1;\n} catch {\nx = \"fallback\";\n} finally {\nx;\n}\n",
            3,
            StrictConfig,
            [],
            "shape=union:[flags=4"),
        new(
            "expr.autoTryCatchFinallyInvalid",
            "expression",
            "let x;\ntry {\nx = 1;\n} catch {\nx = \"fallback\";\n} finally {\nfunction read() {\nx;\n}\n}\n",
            4,
            StrictConfig,
            [7005, 7034],
            "shape=intrinsic:any"),
        new(
            "expr.unresolved",
            "expression",
            "const a: number = missing;\n",
            1,
            StrictConfig,
            [2304],
            "shape=intrinsic:error"),
        new(
            "expr.utf8Unresolved",
            "expression",
            "const 值: number = 1;\nconst b: string = 未声明;\n",
            2,
            StrictConfig,
            [2304],
            "shape=intrinsic:error"),
        new(
            "expr.deprecatedFunctionReference",
            "source",
            "/** @deprecated use fresh */\nfunction oldFunction(): number { return 1; }\nconst handler = oldFunction;\n",
            -1,
            StrictNoImplicitAnyConfig,
            [],
            null,
            ExpectedSuggestionCodes: [6385]),
        new(
            "expr.deprecatedVariableReference",
            "expression",
            "/** @deprecated old */ const oldValue: number = 1;\nconst copy: number = oldValue;\n",
            2,
            StrictConfig,
            [],
            "shape=intrinsic:number",
            ExpectedSuggestionCodes: [6385]),
        new(
            "expr.nonDeprecatedJsdoc",
            "expression",
            "/** ordinary docs */ const value: number = 1;\nconst copy: number = value;\n",
            2,
            StrictConfig,
            [],
            "shape=intrinsic:number"),
        new(
            "expr.falseDeprecatedComment",
            "expression",
            "// @deprecated not jsdoc\nconst value: number = 1;\nconst copy: number = value;\n",
            2,
            StrictConfig,
            [],
            "shape=intrinsic:number"),
        new(
            "expr.deprecatedUtf8Reference",
            "expression",
            "// 中文😀\n/** @deprecated 旧值 */\nconst 旧值: number = 1;\nconst 副本: number = 旧值;\n",
            2,
            StrictConfig,
            [],
            "shape=intrinsic:number",
            ExpectedSuggestionCodes: [6385]),
        new(
            "alias.importedValue",
            "expression",
            """
            import { oldValue as renamedOld, freshValue } from "./lib";
            const a: number = renamedOld;
            const b: number = freshValue;
            """,
            4,
            AliasConfig,
            [],
            "shape=intrinsic:number",
            ExtraFiles: AliasExtraFiles(),
            ExpectedSuggestionCodes: [6385],
            ExpectedAliasReferenced: true),
        new(
            "alias.reexportedValue",
            "expression",
            """
            import { midValue as renamedValue } from "./bridge";
            renamedValue;
            """,
            2,
            AliasConfig,
            [],
            "shape=intrinsic:number",
            ExtraFiles: AliasExtraFiles(),
            ExpectedAliasReferenced: true),
        new(
            "alias.referencedDisabled",
            "expression",
            """
            import { oldValue as renamedOld, freshValue } from "./lib";
            const a: number = renamedOld;
            const b: number = freshValue;
            """,
            4,
            AliasVerbatimConfig,
            [],
            "shape=intrinsic:number",
            ExtraFiles: AliasExtraFiles(),
            ExpectedSuggestionCodes: [6385],
            ExpectedAliasReferenced: false),
    ];

    private static string[] RunCSharp(OracleRequest request)
    {
        var lines = new List<string>();
        (CheckerProgram program, CheckerApi checker) = LoadProgram(request);
        SourceFile file = program.SourceFiles().Single(source =>
            Normalize(source.FileName.AsString(), request.Root)
                .EndsWith("/" + request.TargetFile, StringComparison.Ordinal));
        if (request.Mode == "source")
        {
            Diagnostic[]? first = checker.CheckSourceFileAndGetDiagnostics(file);
            EmitDiagnostics(lines, "file.0.first", first, request.Root);
            Diagnostic[]? second = checker.CheckSourceFileAndGetDiagnostics(file);
            EmitDiagnostics(lines, "file.0.second", second, request.Root);
            EmitDiagnostics(
                lines,
                "file.0.suggestions",
                checker.SuggestionDiagnostics.GetDiagnosticsForFile(file),
                request.Root);
            return [.. lines];
        }

        var declarations = new List<Node>();
        var identifiers = new List<Node>();
        CollectNodes(file.AsNode(), declarations, identifiers);
        PrepareIdentifierLinks(checker, identifiers);
        if (request.Occurrence < 0 || request.Occurrence >= identifiers.Count)
        {
            throw new InvalidDataException(
                $"Identifier occurrence {request.Occurrence} is out of range for case '{request.Id}'.");
        }

        foreach (Node declaration in declarations)
        {
            // The identifier slice verifies references against the Binder flow graph.
            // Checking a for-of loop target declaration itself belongs to statement and
            // declaration slices, so leave its type to the corpus statement verifier.
            if (declaration.Parent?.Parent?.Kind == Kind.ForOfStatement)
            {
                continue;
            }

            if (IsAutomaticUninitializedDeclaration(checker, declaration))
            {
                // The shared declaration slice intentionally stops at AutoType.
                // Resolve the real symbol and flow graph when the selected
                // identifier is checked instead.
                continue;
            }

            checker.CheckVariableDeclaration(declaration);
        }

        Node target = identifiers[request.Occurrence];
        CheckerType firstType = checker.CheckExpression(target);
        CheckerType secondType = checker.CheckExpression(target);
        Emit(lines, "type", DescribeType(firstType));
        EmitBool(lines, "sameOnRepeat", ReferenceEquals(firstType, secondType));
        EmitInt(lines, "identifier.pos", target.Pos());
        EmitInt(lines, "identifier.end", target.End());
        Symbol resolvedSymbol = checker.GetResolvedSymbol(target);
        bool isAlias = (resolvedSymbol.Flags() & SymbolFlags.Alias) != 0;
        Emit(
            lines,
            "alias.referenced",
            isAlias
                ? ((checker.AliasSymbolLinks.TryGet(resolvedSymbol)?.Referenced ?? false) ? "true" : "false")
                : "none");
        Emit(lines, "alias.name", isAlias ? resolvedSymbol.Name() : "none");
        EmitDiagnostics(lines, "diagnostics", checker.Diagnostics.GetDiagnosticsForFile(file), request.Root);
        EmitDiagnostics(
            lines,
            "suggestions",
            checker.SuggestionDiagnostics.GetDiagnosticsForFile(file),
            request.Root);
        return [.. lines];
    }

    private static bool IsAutomaticUninitializedDeclaration(CheckerApi checker, Node declaration) =>
        checker.NoImplicitAny &&
        declaration.Kind == Kind.VariableDeclaration &&
        declaration.Parent?.Kind == Kind.VariableDeclarationList &&
        declaration.Parent?.Parent?.Kind is not Kind.ForInStatement and not Kind.ForOfStatement &&
        NodeAccessors.Name(declaration) is { Kind: Kind.Identifier } &&
        NodeAccessors.Type(declaration) is null &&
        NodeAccessors.Initializer(declaration) is null &&
        (checker.GetCombinedNodeFlagsCached(declaration) & NodeFlags.Constant) == 0 &&
        (Ast.GetCombinedModifierFlags(declaration) & ModifierFlags.Export) == 0 &&
        (declaration.Flags & NodeFlags.Ambient) == 0;

    private static void PrepareIdentifierLinks(CheckerApi checker, IReadOnlyList<Node> identifiers)
    {
        // Flow matching requires resolved SymbolNodeLinks for distinct identifier
        // references. Populate expression-position links in source order before
        // manually walking declarations outside the full source-checking traversal.
        foreach (Node identifier in identifiers)
        {
            Node? parent = identifier.Parent;
            if (parent is not null &&
                ((parent.Kind == Kind.VariableDeclaration &&
                  ReferenceEquals(NodeAccessors.Name(parent), identifier)) ||
                 parent.Kind is Kind.ImportSpecifier or Kind.ImportClause or
                     Kind.NamespaceImport or Kind.ImportEqualsDeclaration))
            {
                continue;
            }

            _ = checker.GetResolvedSymbol(identifier);
        }
    }

    private static void CollectNodes(Node node, List<Node> declarations, List<Node> identifiers)
    {
        if (node.Kind == Kind.VariableDeclaration)
        {
            declarations.Add(node);
        }

        if (node.Kind == Kind.Identifier)
        {
            identifiers.Add(node);
        }

        _ = node.ForEachChild(child =>
        {
            CollectNodes(child, declarations, identifiers);
            return false;
        });
    }

    private static void VerifyExpectations(DifferentialCase item, string[] lines)
    {
        string diagnosticsPrefix = item.Mode == "source" ? "file.0.first" : "diagnostics";
        int diagnosticCodeSegmentCount = diagnosticsPrefix.Split('.').Length + 2;
        int[] actualCodes = lines
            .Select(static line => line.Split('\t', 2))
            .Where(parts => parts[0].StartsWith(diagnosticsPrefix + ".", StringComparison.Ordinal))
            .Where(parts => IsTopLevelDiagnosticCodeKey(parts[0], diagnosticCodeSegmentCount))
            .Select(static parts => int.Parse(parts[1], CultureInfo.InvariantCulture))
            .OrderBy(static code => code)
            .ToArray();
        int[] expectedCodes = [.. item.ExpectedCodes.OrderBy(static code => code)];
        if (!actualCodes.SequenceEqual(expectedCodes))
        {
            throw new InvalidDataException(
                $"Case '{item.Id}' produced diagnostic codes [{string.Join(',', actualCodes)}], " +
                $"expected [{string.Join(',', expectedCodes)}].");
        }

        string suggestionPrefix = item.Mode == "source" ? "file.0.suggestions" : "suggestions";
        int suggestionCodeSegmentCount = suggestionPrefix.Split('.').Length + 2;
        int[] actualSuggestionCodes = lines
            .Select(static line => line.Split('\t', 2))
            .Where(parts => parts[0].StartsWith(suggestionPrefix + ".", StringComparison.Ordinal))
            .Where(parts => IsTopLevelDiagnosticCodeKey(parts[0], suggestionCodeSegmentCount))
            .Select(static parts => int.Parse(parts[1], CultureInfo.InvariantCulture))
            .OrderBy(static code => code)
            .ToArray();
        int[] expectedSuggestionCodes = [.. (item.ExpectedSuggestionCodes ?? []).OrderBy(static code => code)];
        if (!actualSuggestionCodes.SequenceEqual(expectedSuggestionCodes))
        {
            throw new InvalidDataException(
                $"Case '{item.Id}' produced suggestion codes [{string.Join(',', actualSuggestionCodes)}], " +
                $"expected [{string.Join(',', expectedSuggestionCodes)}].");
        }

        if (item.ExpectedAliasReferenced is { } expectedAliasReferenced)
        {
            string? aliasLine = lines.FirstOrDefault(static line => line.StartsWith("alias.referenced\t", StringComparison.Ordinal));
            string expectedAliasText = expectedAliasReferenced ? "true" : "false";
            if (aliasLine != "alias.referenced\t" + expectedAliasText)
            {
                throw new InvalidDataException(
                    $"Case '{item.Id}' alias reference state was '{aliasLine}', expected '{expectedAliasText}'.");
            }
        }

        if (item.ExpectedTypeContains is not null)
        {
            string? typeLine = lines.FirstOrDefault(static line => line.StartsWith("type\t", StringComparison.Ordinal));
            if (typeLine is null ||
                typeLine.IndexOf(item.ExpectedTypeContains, StringComparison.Ordinal) < 0)
            {
                throw new InvalidDataException(
                    $"Case '{item.Id}' type '{typeLine}' does not contain '{item.ExpectedTypeContains}'.");
            }
        }
    }

    private static bool IsTopLevelDiagnosticCodeKey(string key, int expectedSegmentCount)
    {
        string[] segments = key.Split('.');
        return segments.Length == expectedSegmentCount &&
               segments[^1] == "code" &&
               int.TryParse(segments[^2], NumberStyles.None, CultureInfo.InvariantCulture, out _);
    }

    private static int VerifyExplicitBoundaries(string fixtureContainer)
    {
        (string Id, string Source, int Occurrence, string Config, string ExpectedToken)[] cases =
        [
            (
                "const-assign-diagnostic",
                "const a: number = 1;\na = 2;\n",
                1,
                StrictConfig,
                string.Empty),
        ];

        int verified = 0;
        foreach ((string id, string source, int occurrence, string config, string expectedToken) in cases)
        {
            string projectRoot = CreateFixture(
                Path.Combine(fixtureContainer, "boundary-" + id),
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["tsconfig.json"] = config,
                    ["src/main.ts"] = source,
                });
            var request = new OracleRequest(id, "tsconfig.json", projectRoot.Replace('\\', '/'), "expression", occurrence);
            (CheckerProgram program, CheckerApi checker) = LoadProgram(request);
            SourceFile file = program.SourceFiles().Single();
            var declarations = new List<Node>();
            var identifiers = new List<Node>();
            CollectNodes(file.AsNode(), declarations, identifiers);

            if (expectedToken.Length == 0)
            {
                foreach (Node declaration in declarations)
                {
                    checker.CheckVariableDeclaration(declaration);
                }

                // This path is covered differentially; keep it here only to assert
                // the direct identifier call emits the read-only diagnostic.
                _ = checker.CheckExpression(identifiers[occurrence]);
                Diagnostic[]? diagnostics = checker.Diagnostics.GetDiagnosticsForFile(file);
                if (diagnostics is null || diagnostics.All(static diagnostic => diagnostic.Code() != 2588))
                {
                    throw new InvalidDataException("Read-only identifier assignment did not emit TS2588.");
                }

                verified++;
                continue;
            }

            try
            {
                foreach (Node declaration in declarations)
                {
                    checker.CheckVariableDeclaration(declaration);
                }

                _ = checker.CheckExpression(identifiers[occurrence]);
            }
            catch (NotSupportedException exception) when (
                exception.Message.Contains(expectedToken, StringComparison.Ordinal))
            {
                verified++;
                continue;
            }

            throw new InvalidDataException(
                $"Expected NotSupportedException containing '{expectedToken}' for boundary '{id}'.");
        }

        return verified;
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

    private static string DescribeType(CheckerType type)
    {
        string shape = type.Kind() switch
        {
            TypeKind.Intrinsic => "intrinsic:" + type.AsIntrinsicType().IntrinsicName(),
            TypeKind.Literal => DescribeLiteral(type),
            TypeKind.Union => DescribeUnion(type),
            TypeKind.Intersection => "intersection",
            _ => "other",
        };
        Symbol? symbol = type.Symbol();
        string symbolText = symbol is null
            ? "none"
            : Convert.ToHexString(Encoding.UTF8.GetBytes(symbol.Name())).ToLowerInvariant() +
              ":" + ((uint)symbol.Flags()).ToString(CultureInfo.InvariantCulture);
        return FormattableString.Invariant(
            $"flags={(uint)type.Flags()};objectFlags={(uint)type.ObjectFlags()};symbol={symbolText};shape={shape}");
    }

    private static string DescribeLiteral(CheckerType type)
    {
        string fresh = FormatBool(CheckerApi.IsFreshLiteralType(type));
        if ((type.Flags() & TypeFlags.StringLiteral) != 0)
        {
            string value = CheckerApi.GetStringLiteralValue(type);
            return "string:" + Convert.ToHexString(Encoding.UTF8.GetBytes(value)).ToLowerInvariant() + ":fresh=" + fresh;
        }

        if ((type.Flags() & TypeFlags.NumberLiteral) != 0)
        {
            Number value = CheckerApi.GetNumberLiteralValue(type);
            ulong bits = BitConverter.DoubleToUInt64Bits(value.Value);
            return "number:" + bits.ToString("X16", CultureInfo.InvariantCulture) + ":fresh=" + fresh;
        }

        if ((type.Flags() & TypeFlags.BigIntLiteral) != 0)
        {
            PseudoBigInt value = CheckerApi.GetBigIntLiteralValue(type);
            return "bigint:" + FormatBool(value.Negative) + ":" + value.Base10Value + ":fresh=" + fresh;
        }

        if ((type.Flags() & TypeFlags.BooleanLiteral) != 0)
        {
            bool value = CheckerApi.GetBooleanLiteralValue(type);
            return "boolean:" + FormatBool(value) + ":fresh=" + fresh;
        }

        return "literal:unknown";
    }

    private static string DescribeUnion(CheckerType type)
    {
        CheckerType[] constituents = type.Types() ?? [];
        var parts = new string[constituents.Length];
        for (int index = 0; index < constituents.Length; index++)
        {
            parts[index] = DescribeType(constituents[index]);
        }

        return "union:[" + string.Join(',', parts) + "]";
    }

    private static string FormatBool(bool value) => value ? "true" : "false";

    private static async Task<List<OracleResponse>> RunGoOracleAsync(
        string repositoryRoot,
        string upstreamInternal,
        string upstreamRoot,
        string temporaryDirectory,
        List<OracleRequest> requests)
    {
        string oracleMain = Path.Combine(repositoryRoot, "eng", "verify", "checkidentifier", "oracle", "main.go");
        string oracleHook = Path.Combine(repositoryRoot, "eng", "verify", "checkidentifier", "oracle_hook.go");
        string oracleCompilerHook = Path.Combine(repositoryRoot, "eng", "verify", "checkidentifier", "oracle_compiler_hook.go");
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
            "module github.com/microsoft/TypeScript/tsc/checkidentifieroracle\n\n" +
            "go 1.27\n\n" +
            "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
            $"replace github.com/microsoft/TypeScript/tsc => {upstreamRoot.Replace('\\', '/')}\n",
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        string virtualHook = Path.Combine(upstreamInternal, "checker", "zz_tscs_checkidentifier_oracle.go")
            .Replace('\\', '/');
        string virtualCompilerHook = Path.Combine(upstreamInternal, "compiler", "zz_tscs_checkidentifier_oracle.go")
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
                    var detail = new StringBuilder();
                    detail.Append($"Go oracle mismatch in case '{expected.Id}' at line {(index + 1).ToString(CultureInfo.InvariantCulture)}.\n");
                    detail.Append($"C#: {expectedLine ?? "<missing>"}\nGo: {actualLine ?? "<missing>"}");
                    int last = Math.Min(count, index + 9);
                    for (int follow = index + 1; follow < last; follow++)
                    {
                        string? csharpFollow = follow < expected.Lines.Length ? expected.Lines[follow] : "<missing>";
                        string? goFollow = follow < actual.Lines.Length ? actual.Lines[follow] : "<missing>";
                        detail.Append($"\n[{follow + 1}] C#: {csharpFollow}\n[{follow + 1}] Go: {goFollow}");
                    }

                    throw new InvalidDataException(detail.ToString());
                }
            }
        }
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

    private static string FindRepositoryRoot()
    {
        foreach (string start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            for (DirectoryInfo? directory = new(start); directory is not null; directory = directory.Parent)
            {
                if (File.Exists(Path.Combine(directory.FullName, "TypeScriptCS.slnx")) &&
                    Directory.Exists(Path.Combine(directory.FullName, "eng", "verify", "checkidentifier")))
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
                    $"Unknown or incomplete argument '{args[index]}'. Usage: CheckIdentifierVerifier [--upstream <tsc/internal>]");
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
