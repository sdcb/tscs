// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: standalone differential verifier for ordinary and
// optional-chain CallExpression checking, cached signature resolution, return-type
// identity, TS2345/TS2554 diagnostics, and deprecated-call suggestion diagnostics
// through the real Program and Go checker.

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

namespace CheckInvokeVerifier;

internal sealed record OracleRequest(
    string Id,
    string Config,
    string Root,
    int Occurrence);

internal sealed record OracleResponse(string Id, string Error, string[] Lines);

internal sealed record DifferentialCase(
    string Id,
    string Source,
    int Occurrence,
    int[] ExpectedCodes,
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
            "target": "es2022",
            "module": "esnext",
            "moduleResolution": "bundler"
          },
          "files": ["src/main.ts"]
        }
        """;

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
                "tscs-checkinvoke-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
            Directory.CreateDirectory(temporaryDirectory);
            try
            {
                string fixtureContainer = Path.Combine(temporaryDirectory, "cases");
                var csharpSnapshots = new List<OracleResponse>(cases.Length);
                var requests = new List<OracleRequest>(cases.Length);
                foreach (DifferentialCase item in cases)
                {
                    string projectRoot = CreateFixture(
                        Path.Combine(fixtureContainer, item.Id),
                        new Dictionary<string, string>(StringComparer.Ordinal)
                        {
                            ["tsconfig.json"] = StrictConfig,
                            ["src/main.ts"] = item.Source,
                        });
                    var request = new OracleRequest(
                        item.Id,
                        "tsconfig.json",
                        projectRoot.Replace('\\', '/'),
                        item.Occurrence);
                    string[] lines;
                    try
                    {
                        lines = RunCSharp(request);
                    }
                    catch (Exception exception) when (exception is not OutOfMemoryException)
                    {
                        throw new InvalidDataException(
                            $"C# invocation case '{item.Id}' failed: {exception.Message}",
                            exception);
                    }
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
                    $"PASS check invoke: {cases.Length.ToString(CultureInfo.InvariantCulture)} " +
                    $"real-program Go differential cases " +
                    $"({csharpSnapshots.Sum(static snapshot => snapshot.Lines.Length).ToString(CultureInfo.InvariantCulture)} observations), " +
                    $"{boundaryChecks.ToString(CultureInfo.InvariantCulture)} explicit unsupported boundaries.");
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
            "valid.primitive",
            "declare function format(x: number): string;\nformat(42);\n",
            0,
            []),
        new(
            "valid.variableCallable",
            "declare const f: (x: number) => string;\nf(1);\n",
            0,
            []),
        new(
            "valid.propertyAccess",
            "declare const o: { f(x: number): string };\no.f(1);\n",
            0,
            []),
        new(
            "valid.literalReturn",
            "declare function tag(x: \"pick\"): \"literal\";\ntag(\"pick\");\n",
            0,
            []),
        new(
            "untyped.unresolved",
            "missing();\n",
            0,
            [2304]),
        new(
            "untyped.unresolvedSuggestion",
            "notDefined(1);\n",
            0,
            [2552]),
        new(
            "untyped.unresolvedArguments",
            "missing(1, \"x\");\n",
            0,
            [2304]),
        new(
            "untyped.unresolvedNested",
            "missing(other());\n",
            0,
            [2304, 2304]),
        new(
            "untyped.any",
            "declare const f: any;\nf(\"x\", 1);\n",
            0,
            []),
        new(
            "untyped.anyArgument",
            "declare const f: any;\nf(missing);\n",
            0,
            [2304]),
        new(
            "nullable.null",
            "declare const value: null;\nvalue();\n",
            0,
            [2721]),
        new(
            "nullable.undefined",
            "declare const value: undefined;\nvalue();\n",
            0,
            [2722]),
        new(
            "nullable.union",
            "declare const f: ((x: number) => string) | null;\nf(1);\n",
            0,
            [2721]),
        new(
            "nullable.unionMismatch",
            "declare const f: ((x: number) => string) | null;\nf(\"bad\");\n",
            0,
            [2721, 2345]),
        new(
            "nullable.both",
            "declare const f: ((x: number) => string) | null | undefined;\nf(1);\n",
            0,
            [2723]),
        new(
            "unknown.callee",
            "declare const value: unknown;\nvalue();\n",
            0,
            [18046]),
        new(
            "propertyAccess.valid",
            "declare const o: { f(x: number): string };\no.f(1);\n",
            0,
            []),
        new(
            "propertyAccess.mismatch",
            "declare const o: { f(x: number): string };\no.f(\"bad\");\n",
            0,
            [2345]),
        new(
            "nested.returnArgument",
            "declare function inner(x: number): string;\n" +
            "declare function outer(x: string): boolean;\nouter(inner(1));\n",
            0,
            []),
        new(
            "nested.returnMismatch",
            "declare function inner(x: string): string;\n" +
            "declare function outer(x: number): number;\nouter(inner(1));\n",
            0,
            [2345, 2345]),
        new(
            "mismatch.stringNumber",
            "declare function f(x: number): string;\nf(\"bad\");\n",
            0,
            [2345]),
        new(
            "mismatch.numberString",
            "declare function f(x: string): number;\nf(1);\n",
            0,
            [2345]),
        new(
            "mismatch.booleanString",
            "declare function f(x: string): boolean;\nf(true);\n",
            0,
            [2345]),
        new(
            "mismatch.variableCallable",
            "declare const f: (x: boolean) => number;\nf(\"x\");\n",
            0,
            [2345]),
        new(
            "mismatch.unionParam",
            "declare function f(x: string | number): boolean;\nf(true);\n",
            0,
            [2345]),
        new(
            "valid.anyParam",
            "declare function f(x: any): number;\nf(true);\n",
            0,
            []),
        new(
            "valid.unknownParam",
            "declare function f(x: unknown): number;\nf(1);\n",
            0,
            []),
        new(
            "mismatch.literalParam",
            "declare function f(x: \"hello\"): number;\nf(\"world\");\n",
            0,
            [2345]),
        new(
            "mismatch.secondArg",
            "declare function f(a: string, b: number): boolean;\nf(\"ok\", \"bad\");\n",
            0,
            [2345]),
        new(
            "mismatch.utf8",
            "// 中文😀\ndeclare function 调用(x: number): string;\n调用(\"坏\");\n",
            0,
            [2345]),
        new(
            "arity.tooFew",
            "declare function f(a: string, b: number): boolean;\nf(\"x\");\n",
            0,
            [2554, 6210]),
        new(
            "arity.tooFewZero",
            "declare function f(a: string): number;\nf();\n",
            0,
            [2554, 6210]),
        new(
            "arity.tooMany",
            "declare function f(a: string): number;\nf(\"x\", 2);\n",
            0,
            [2554]),
        new(
            "arity.tooManyTwo",
            "declare function f(a: string, b: number): boolean;\nf(\"x\", 2, true);\n",
            0,
            [2554]),
        new(
            "arity.optionalValid",
            "declare function f(a: string, b?: number): boolean;\nf(\"x\");\n",
            0,
            []),
        new(
            "arity.optionalTooMany",
            "declare function f(a: string, b?: number): boolean;\nf(\"x\", 2, 3);\n",
            0,
            [2554]),
        new(
            "arity.restValid",
            "declare function f(...args: [string, number]): boolean;\nf(\"x\", 2);\n",
            0,
            []),
        new(
            "arity.restMismatch",
            "declare function f(...args: [string, number]): boolean;\nf(\"x\", \"bad\");\n",
            0,
            [2345]),
        new(
            "arity.restTupleTooFew",
            "declare function f(...args: [string, number]): boolean;\nf(\"x\");\n",
            0,
            [2554]),
        new(
            "arity.tupleRestTooMany",
            "declare function f(...args: [string, number]): boolean;\nf(\"x\", 2, true);\n",
            0,
            [2554]),
        new(
            "rest.arrayValid",
            "declare function f(a: string, ...rest: number[]): boolean;\nf(\"x\", 1);\n",
            0,
            []),
        new(
            "rest.arrayMany",
            "declare function f(a: string, ...rest: number[]): boolean;\nf(\"x\", 1, 2);\n",
            0,
            []),
        new(
            "rest.arrayFixedMismatch",
            "declare function f(a: string, ...rest: number[]): boolean;\nf(1, 2);\n",
            0,
            [2345]),
        new(
            "rest.arrayTooFew",
            "declare function f(a: string, ...rest: number[]): boolean;\nf();\n",
            0,
            [2555, 6210]),
        new(
            "rest.onlyValid",
            "declare function f(...rest: number[]): boolean;\nf(1, 2, 3);\n",
            0,
            []),
        new(
            "rest.onlyEmpty",
            "declare function f(...rest: number[]): boolean;\nf();\n",
            0,
            []),
        new(
            "rest.realArrayValid",
            "interface Array<T> { [index: number]: T; length: number; }\n" +
            "declare function f(a: string, ...rest: number[]): boolean;\nf(\"x\", 1, 2);\n",
            0,
            []),
        new(
            "rest.realArrayMismatch",
            "interface Array<T> { [index: number]: T; length: number; }\n" +
            "declare function f(a: string, ...rest: number[]): boolean;\nf(\"x\", 1, \"bad\");\n",
            0,
            [2345]),
        new(
            "overload.rest",
            "declare function pick(x: string, ...rest: number[]): \"str\";\n" +
            "declare function pick(x: number, ...rest: string[]): \"num\";\npick(\"a\", 1, 2);\n",
            0,
            []),
        new(
            "generic.identityNumber",
            "declare function identity<T>(x: T): T;\nidentity(1);\n",
            0,
            []),
        new(
            "generic.identityString",
            "declare function identity<T>(x: T): T;\nidentity(\"x\");\n",
            0,
            []),
        new(
            "generic.identityBoolean",
            "declare function identity<T>(x: T): T;\nidentity(true);\n",
            0,
            []),
        new(
            "generic.identityVariable",
            "declare function identity<T>(x: T): T;\ndeclare const value: number;\nidentity(value);\n",
            0,
            []),
        new(
            "generic.multiParameter",
            "declare function second<T, U>(first: T, second: U): U;\nsecond(1, \"x\");\n",
            0,
            []),
        new(
            "generic.sharedParameter",
            "declare function both<T>(a: T, b: T): T;\nboth(\"a\", \"b\");\n",
            0,
            []),
        new(
            "generic.constrainedValid",
            "declare function constrained<T extends string>(x: T): T;\nconstrained(\"ok\");\n",
            0,
            []),
        new(
            "generic.constrainedMismatch",
            "declare function constrained<T extends string>(x: T): T;\nconstrained(1);\n",
            0,
            [2345]),
        new(
            "generic.constrainedSecondArgument",
            "declare function pairText<T extends string>(a: T, b: T): T;\npairText(\"a\", 1);\n",
            0,
            [2345]),
        new(
            "generic.inferenceFallback",
            "declare function make<T>(): T;\nmake();\n",
            0,
            []),
        new(
            "explicit.identity",
            "declare function identity<T>(x: T): T;\nidentity<number>(1);\n",
            0,
            []),
        new(
            "explicit.identityMismatch",
            "declare function identity<T>(x: T): T;\nidentity<number>(\"bad\");\n",
            0,
            [2345]),
        new(
            "explicit.identityTooMany",
            "declare function identity<T>(x: T): T;\nidentity<number, string>(1);\n",
            0,
            [2558]),
        new(
            "explicit.constrainedValid",
            "declare function constrained<T extends string>(x: T): T;\nconstrained<string>(\"ok\");\n",
            0,
            []),
        new(
            "explicit.constrainedMismatch",
            "declare function constrained<T extends string>(x: T): T;\nconstrained<number>(1);\n",
            0,
            [2344]),
        new(
            "explicit.nonGeneric",
            "declare function f(x: number): number;\nf<number>(1);\n",
            0,
            [2558]),
        new(
            "explicit.dependentValid",
            "declare function dependent<T, U extends T>(first: T, second: U): U;\n" +
            "dependent<string, \"a\">(\"x\", \"a\");\n",
            0,
            []),
        new(
            "explicit.dependentMismatch",
            "declare function dependent<T, U extends T>(first: T, second: U): U;\n" +
            "dependent<string, number>(\"x\", 1);\n",
            0,
            [2344]),
        new(
            "contextual.return",
            "declare function make<T>(): T;\nlet value: string = make();\n",
            0,
            []),
        new(
            "contextual.argument",
            "declare function make<T>(): T;\ndeclare function take(value: string): number;\ntake(make());\n",
            0,
            []),
        new(
            "contextual.identity",
            "declare function identity<T>(x: T): T;\nlet value: string = identity(\"x\");\n",
            0,
            []),
        new(
            "generic.overloadString",
            "declare function pick<T extends string>(x: T): \"str\";\n" +
            "declare function pick<T extends number>(x: T): \"num\";\npick(\"a\");\n",
            0,
            []),
        new(
            "generic.overloadNumber",
            "declare function pick<T extends string>(x: T): \"str\";\n" +
            "declare function pick<T extends number>(x: T): \"num\";\npick(1);\n",
            0,
            []),
        new(
            "generic.overloadMismatch",
            "declare function pick<T extends string>(x: T): \"str\";\n" +
            "declare function pick<T extends number>(x: T): \"num\";\npick(true);\n",
            0,
            [2345, 2769, 2770, 2771]),
        new(
            "overload.success",
            "declare function pick(x: string): \"str\";\n" +
            "declare function pick(x: number): \"num\";\npick(2);\n",
            0,
            []),
        new(
            "overload.mismatch",
            "declare function pick(x: string): \"str\";\n" +
            "declare function pick(x: number): \"num\";\npick(true);\n",
            0,
            [2345, 2769, 2770, 2771]),
        new(
            "overload.tooFew",
            "declare function pair(x: string, y: number): boolean;\n" +
            "declare function pair(x: boolean, y: string): string;\npair();\n",
            0,
            [2554, 6210]),
        new(
            "this.valid",
            "declare function f(this: void, x: number): string;\nf(1);\n",
            0,
            []),
        new(
            "this.mismatch",
            "declare function f(this: string, x: number): string;\nf(1);\n",
            0,
            [2684]),
        new(
            "return.void",
            "declare function f(): void;\nf();\n",
            0,
            []),
        new(
            "return.union",
            "declare function f(x: boolean): \"yes\" | \"no\";\nf(true);\n",
            0,
            []),
        new(
            "deprecated.directFunction",
            "/** @deprecated use modern */\ndeclare function legacy(x: number): string;\nlegacy(1);\n",
            0,
            [],
            [6387]),
        new(
            "deprecated.utf8",
            "/** @deprecated */\ndeclare function 旧接口(值: number): string;\n旧接口(1);\n",
            0,
            [],
            [6387]),
        new(
            "deprecated.vueGloballyWhitelisted",
            "/** @deprecated use `isGloballyAllowed` instead */\n" +
            "declare const isGloballyWhitelisted: (key: string) => boolean;\n" +
            "declare const key: string;\nisGloballyWhitelisted(key);\n",
            0,
            [],
            [6385]),
        new(
            "deprecated.propertyMethod",
            "declare const api: {\n" +
            "  /** @deprecated use modern */\n" +
            "  legacy(value: string): number;\n" +
            "};\napi.legacy(\"x\");\n",
            0,
            [],
            [6387]),
        new(
            "deprecated.propertyFunctionValue",
            "declare const api: {\n" +
            "  /** @deprecated use modern */\n" +
            "  legacy: (value: string) => number;\n" +
            "};\napi.legacy(\"x\");\n",
            0,
            [],
            [6385]),
        new(
            "deprecated.elementProperty",
            "declare const api: {\n" +
            "  /** @deprecated use modern */\n" +
            "  legacy: (value: string) => number;\n" +
            "};\napi[\"legacy\"](\"x\");\n",
            0,
            [],
            [6385]),
        new(
            "deprecated.optionalCall",
            "/** @deprecated use modern */\ndeclare function legacy(x: number): string;\nlegacy?.(1);\n",
            0,
            [],
            [6387]),
        new(
            "deprecated.nullableOptionalCall",
            "/** @deprecated use modern */\ndeclare const legacy: ((x: number) => string) | undefined;\nlegacy?.(1);\n",
            0,
            [],
            [6385]),
        new(
            "deprecated.optionalParameter",
            "/** @deprecated use modern */\ndeclare function legacy(a: string, b?: number): boolean;\nlegacy(\"x\");\n",
            0,
            [],
            [6387]),
        new(
            "deprecated.honoFactoryMethod",
            "declare const factory: {\n" +
            "  /** @deprecated Use defineMiddleware() instead. */\n" +
            "  createMiddleware(handler: (path: string) => boolean): number;\n" +
            "};\n" +
            "declare function handler(path: string): boolean;\n" +
            "factory.createMiddleware(handler);\n",
            0,
            [],
            [6387]),
        new(
            "optional.nonNullableDirect",
            "declare function callback(value: number): string;\ncallback?.(1);\n",
            0,
            []),
        new(
            "optional.nonNullableMismatch",
            "declare function callback(value: number): string;\ncallback?.(\"bad\");\n",
            0,
            [2345]),
        new(
            "optional.nullableDirect",
            "declare const callback: ((value: number) => string) | undefined;\ncallback?.(1);\n",
            0,
            []),
        new(
            "optional.nullableMismatch",
            "declare const callback: ((value: number) => string) | undefined;\ncallback?.(\"bad\");\n",
            0,
            [2345]),
        new(
            "optional.honoSkip",
            "interface Options { skip?: (path: string) => boolean; }\n" +
            "declare const options: Options | undefined;\n" +
            "declare const path: string;\noptions?.skip?.(path);\n",
            0,
            []),
        new(
            "optional.honoSkipMismatch",
            "interface Options { skip?: (path: string) => boolean; }\n" +
            "declare const options: Options | undefined;\noptions?.skip?.(123);\n",
            0,
            [2345]),
        new(
            "optional.vueMethod",
            "declare const value: { toString?: () => string };\nvalue.toString?.();\n",
            0,
            []),
        new(
            "optional.vueElement",
            "declare const value: { toString?: () => string };\nvalue[\"toString\"]?.();\n",
            0,
            []),
        new(
            "optional.honoInnerChain",
            "declare const res: { body: { cancel(): { catch(cb: (reason?: string) => void): number } } | null };\n" +
            "declare function onRejected(reason?: string): void;\n" +
            "res.body?.cancel().catch(onRejected);\n",
            0,
            []),
        new(
            "optional.thisReceiver",
            "declare const box: ({ value: number; get(this: { value: number }, x: number): string }) | undefined;\n" +
            "box?.get(1);\n",
            0,
            []),
        new(
            "deprecated.genericInferred",
            "/** @deprecated use modern */\ndeclare function legacy<T extends string>(value: T): T;\nlegacy(\"ok\");\n",
            0,
            [],
            [6387]),
        new(
            "deprecated.genericExplicit",
            "/** @deprecated */\ndeclare function legacy<T>(value: T): T;\nlegacy<string>(\"ok\");\n",
            0,
            [],
            [6387]),
        new(
            "deprecated.defaultParameter",
            "/** @deprecated */\ndeclare function legacy(name: string = \"world\"): string;\nlegacy();\n",
            0,
            [],
            [6387]),
        new(
            "deprecated.restArray",
            "/** @deprecated */\ndeclare function legacy(prefix: string, ...values: any[]): number;\nlegacy(\"x\", 1, 2);\n",
            0,
            [],
            [6387]),
        new(
            "deprecated.optionalCallback",
            "/** @deprecated */\ndeclare function legacy(handler?: (path: string) => boolean): number;\nlegacy();\n",
            0,
            [],
            [6387]),
        new(
            "deprecated.thisParameter",
            "/** @deprecated */\ndeclare function legacy(this: string, value: number): boolean;\nlegacy(1);\n",
            0,
            [2684],
            [6387]),
        new(
            "deprecated.predicate",
            "/** @deprecated */\ndeclare function legacy(value: unknown): value is string;\n" +
            "legacy(\"ok\");\n",
            0,
            [],
            [6387]),
        new(
            "deprecated.assertsPredicate",
            "/** @deprecated */\ndeclare function legacy(value: unknown): asserts value is string;\n" +
            "const result = legacy(\"ok\");\n",
            0,
            [],
            [6387]),
        new(
            "deprecated.overloadSelected",
            "/** @deprecated use next */\ndeclare function pick(value: string): \"old\";\n" +
            "declare function pick(value: number): \"new\";\npick(\"x\");\n",
            0,
            [],
            [6387]),
        new(
            "deprecated.methodElement",
            "declare const api: {\n" +
            "  /** @deprecated */\n" +
            "  legacy(value: string): number;\n" +
            "};\napi[\"legacy\"](\"x\");\n",
            0,
            [],
            [6387]),
        new(
            "deprecated.optionalPropertyFunction",
            "declare const api: {\n" +
            "  /** @deprecated */\n" +
            "  legacy?: (value: number) => string;\n" +
            "};\napi.legacy?.(1);\n",
            0,
            [],
            [6385]),
        new(
            "deprecated.optionalMethod",
            "declare const api: {\n" +
            "  /** @deprecated */\n" +
            "  legacy?(value: number): string;\n" +
            "};\napi.legacy?.(1);\n",
            0,
            [],
            [6387]),
        new(
            "deprecated.namespaceFunction",
            "declare namespace api {\n" +
            "  /** @deprecated */\n" +
            "  function legacy(x: number): string;\n" +
            "}\napi.legacy(1);\n",
            0,
            [],
            [6387]),
        new(
            "optional.honoInnerCall",
            "declare const res: { body: { cancel(): number } | null };\n" +
            "res.body?.cancel().toFixed(1);\n",
            0,
            []),
        new(
            "optional.nullableNullUnion",
            "declare const callback: ((value: number) => string) | null;\ncallback?.(1);\n",
            0,
            []),
        new(
            "optional.genericInferred",
            "declare function identity<T>(value: T): T;\nidentity?.(1);\n",
            0,
            []),
        new(
            "optional.genericExplicit",
            "declare function identity<T>(value: T): T;\nidentity?.<string>(\"ok\");\n",
            0,
            []),
        new(
            "optional.genericMethod",
            "declare const box: ({ identity<T>(value: T): T }) | undefined;\nbox?.identity<string>(\"ok\");\n",
            0,
            []),
        new(
            "optional.arityTooFew",
            "declare const callback: ((a: string, b: number) => boolean) | undefined;\ncallback?.(\"x\");\n",
            0,
            [2554, 6210]),
        new(
            "optional.overloadMismatch",
            "declare function pick(value: string): \"s\";\n" +
            "declare function pick(value: number): \"n\";\npick?.(true);\n",
            0,
            [2345, 2769, 2770, 2771]),
        new(
            "optional.anyCallee",
            "declare const callback: any;\ncallback?.(1);\n",
            0,
            []),
        new(
            "optional.unresolvedCallee",
            "missing?.();\n",
            0,
            [2304]),
        new(
            "optional.unknownCallee",
            "declare const value: unknown;\nvalue?.();\n",
            0,
            []),
        new(
            "optional.argumentPropagation",
            "declare function take(value: number | undefined): void;\n" +
            "declare const callback: (() => number) | undefined;\ntake(callback?.());\n",
            0,
            []),
    ];

    private static string[] RunCSharp(OracleRequest request)
    {
        var lines = new List<string>();
        (CheckerProgram program, CheckerApi checker) = LoadProgram(request);
        SourceFile file = program.SourceFiles().Single();
        Node[] calls = CollectCalls(file.AsNode());
        if (request.Occurrence < 0 || request.Occurrence >= calls.Length)
        {
            throw new InvalidDataException(
                $"Call occurrence {request.Occurrence.ToString(CultureInfo.InvariantCulture)} is out of range for case '{request.Id}'.");
        }

        Node target = calls[request.Occurrence];
        CheckerType firstType = checker.CheckExpression(target);
        CheckerType secondType = checker.CheckExpression(target);
        Signature resolved = checker.GetResolvedSignature(target, null, CheckMode.Normal);
        Signature resolvedAgain = checker.GetResolvedSignature(target, null, CheckMode.Normal);
        Signature? cached = checker.SignatureLinks.TryGet(target)?.ResolvedSignature;
        var candidateOutput = new List<Signature>();
        Signature candidateResolved = checker.GetResolvedSignature(target, candidateOutput, CheckMode.Normal);
        int candidateResolvedIndex = candidateOutput.FindIndex(candidate => ReferenceEquals(candidate, candidateResolved));
        CheckerType returnType = checker.GetReturnTypeOfSignature(resolved);
        Emit(lines, "type", DescribeType(firstType));
        EmitBool(lines, "sameOnRepeat", ReferenceEquals(firstType, secondType));
        EmitBool(lines, "sameReturnObject", ReferenceEquals(firstType, returnType));
        Emit(lines, "returnType", DescribeType(returnType));
        EmitInt(lines, "signature.flags", unchecked((int)(uint)resolved.FlagsValue));
        EmitInt(lines, "signature.minArg", resolved.MinArgumentCount());
        EmitInt(lines, "signature.paramCount", resolved.ParametersData?.Length ?? 0);
        EmitBool(lines, "signature.sameOnRepeat", ReferenceEquals(resolved, resolvedAgain));
        EmitBool(lines, "signature.cachedMatches", ReferenceEquals(cached, resolved));
        EmitInt(lines, "candidates.count", candidateOutput.Count);
        EmitInt(lines, "candidates.resolvedIndex", candidateResolvedIndex);
        EmitBool(lines, "candidates.sameResolved", ReferenceEquals(candidateResolved, resolved));
        EmitBool(
            lines,
            "candidates.cacheMatches",
            ReferenceEquals(checker.SignatureLinks.Get(target).ResolvedSignature, candidateResolved));
        EmitInt(lines, "call.pos", target.Pos());
        EmitInt(lines, "call.end", target.End());
        EmitDiagnostics(lines, "diagnostics", checker.Diagnostics.GetDiagnosticsForFile(file), request.Root);
        EmitDiagnostics(lines, "suggestions", checker.SuggestionDiagnostics.GetDiagnosticsForFile(file), request.Root);
        return [.. lines];
    }

    private static Node[] CollectCalls(Node root)
    {
        var calls = new List<Node>();
        _ = root.ForEachChild(child =>
        {
            CollectCallsInto(child, calls);
            return false;
        });
        return [.. calls];
    }

    private static void CollectCallsInto(Node node, List<Node> calls)
    {
        if (node.Kind == Kind.CallExpression)
        {
            calls.Add(node);
        }

        _ = node.ForEachChild(child =>
        {
            CollectCallsInto(child, calls);
            return false;
        });
    }

    private static void VerifyExpectations(DifferentialCase item, string[] lines)
    {
        VerifyDiagnosticCodes(item, lines, "diagnostics", item.ExpectedCodes);
        VerifyDiagnosticCodes(item, lines, "suggestions", item.ExpectedSuggestionCodes ?? []);
    }

    private static void VerifyDiagnosticCodes(
        DifferentialCase item,
        string[] lines,
        string prefix,
        int[] expected)
    {
        int[] actualCodes = lines
            .Select(static line => line.Split('\t', 2))
            .Where(parts => parts.Length == 2 && parts[0].StartsWith(prefix + ".", StringComparison.Ordinal))
            .Where(static parts => parts[0].EndsWith(".code", StringComparison.Ordinal))
            .Where(parts => prefix != "suggestions" ||
                (!parts[0].Contains(".chain.", StringComparison.Ordinal) &&
                 !parts[0].Contains(".related.", StringComparison.Ordinal)))
            .Select(static parts => int.Parse(parts[1], CultureInfo.InvariantCulture))
            .OrderBy(static code => code)
            .ToArray();
        int[] expectedCodes = [.. expected.OrderBy(static code => code)];
        if (!actualCodes.SequenceEqual(expectedCodes))
        {
            throw new InvalidDataException(
                $"Case '{item.Id}' produced {prefix} codes [{string.Join(',', actualCodes)}], " +
                $"expected [{string.Join(',', expectedCodes)}].");
        }
    }

    private static int VerifyExplicitBoundaries(string fixtureContainer)
    {
        (string Id, string Source, string ExpectedToken)[] cases =
        [
            (
                "generic-rest-inference",
                "declare function collect<T>(...items: T[]): T;\ncollect(1);\n",
                "Non-array rest and tuple rest arguments"),
            (
                "spread-argument",
                "declare function f(...x: number[]): number;\nf(...[1]);\n",
                "Spread arguments"),
            (
                "non-callable",
                "declare let x: number;\nx();\n",
                "apparent-type"),
            (
                "optional-non-callable",
                "declare const value: number | undefined;\nvalue?.();\n",
                "apparent-type"),
            (
                "deprecated-tuple-rest",
                "/** @deprecated */\ndeclare function legacy(...args: [string, number]): void;\nlegacy(\"x\", 1);\n",
                "Tuple rest parameter"),
            (
                "deprecated-binding-pattern",
                "/** @deprecated */\ndeclare function legacy({ value }: any): void;\nlegacy(1);\n",
                "Binding-pattern parameters"),
            (
                "deprecated-truncated-signature",
                "/** @deprecated */\ndeclare function legacy(\n" +
                "  averyveryverylongparametername01: string, averyveryverylongparametername02: string, " +
                "averyveryverylongparametername03: string, averyveryverylongparametername04: string\n" +
                "): string;\n" +
                "legacy(\"a\", \"b\", \"c\", \"d\");\n",
                "default truncation budget"),
        ];

        int verified = 0;
        foreach ((string id, string source, string expectedToken) in cases)
        {
            string projectRoot = CreateFixture(
                Path.Combine(fixtureContainer, "boundary-" + id),
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["tsconfig.json"] = StrictConfig,
                    ["src/main.ts"] = source,
                });
            var request = new OracleRequest(id, "tsconfig.json", projectRoot.Replace('\\', '/'), 0);
            try
            {
                _ = RunCSharp(request);
            }
            catch (NotSupportedException exception) when (
                exception.Message.Contains(expectedToken, StringComparison.Ordinal))
            {
                verified++;
                continue;
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                throw new InvalidDataException(
                    $"Boundary '{id}' failed before producing the expected '{expectedToken}' error: {exception.Message}",
                    exception);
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
        string fresh = CheckerApi.IsFreshLiteralType(type) ? "true" : "false";
        if ((type.Flags() & TypeFlags.StringLiteral) != 0)
        {
            string value = CheckerApi.GetStringLiteralValue(type);
            return "string:" + Convert.ToHexString(Encoding.UTF8.GetBytes(value)).ToLowerInvariant() + ":fresh=" + fresh;
        }

        if ((type.Flags() & TypeFlags.NumberLiteral) != 0)
        {
            Number value = CheckerApi.GetNumberLiteralValue(type);
            return "number:" + BitConverter.DoubleToUInt64Bits(value.Value).ToString("X16", CultureInfo.InvariantCulture) +
                ":fresh=" + fresh;
        }

        if ((type.Flags() & TypeFlags.BigIntLiteral) != 0)
        {
            PseudoBigInt value = CheckerApi.GetBigIntLiteralValue(type);
            return "bigint:" + (value.Negative ? "true" : "false") + ":" + value.Base10Value + ":fresh=" + fresh;
        }

        if ((type.Flags() & TypeFlags.BooleanLiteral) != 0)
        {
            bool boolean = CheckerApi.GetBooleanLiteralValue(type);
            return "boolean:" + (boolean ? "true" : "false") + ":fresh=" + fresh;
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

    private static async Task<List<OracleResponse>> RunGoOracleAsync(
        string repositoryRoot,
        string upstreamInternal,
        string upstreamRoot,
        string temporaryDirectory,
        List<OracleRequest> requests)
    {
        string oracleMain = Path.Combine(repositoryRoot, "eng", "verify", "checkinvoke", "oracle", "main.go");
        string oracleHook = Path.Combine(repositoryRoot, "eng", "verify", "checkinvoke", "oracle_hook.go");
        string oracleCompilerHook = Path.Combine(repositoryRoot, "eng", "verify", "checkinvoke", "oracle_compiler_hook.go");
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
            "module github.com/microsoft/TypeScript/tsc/checkinvokeoracle\n\n" +
            "go 1.27\n\n" +
            "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
            $"replace github.com/microsoft/TypeScript/tsc => {upstreamRoot.Replace('\\', '/')}\n",
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        string virtualHook = Path.Combine(upstreamInternal, "checker", "zz_tscs_checkinvoke_oracle.go")
            .Replace('\\', '/');
        string virtualCompilerHook = Path.Combine(upstreamInternal, "compiler", "zz_tscs_checkinvoke_oracle.go")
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
                    Directory.Exists(Path.Combine(directory.FullName, "eng", "verify", "checkinvoke")))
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
                    $"Unknown or incomplete argument '{args[index]}'. Usage: CheckInvokeVerifier [--upstream <tsc/internal>]");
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
