// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/checker/checker.go and internal/checker/utilities.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: offline differential verifier for the Checker/UnusedChecking slice.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Binder;
using TypeScriptCS.Checker;
using TypeScriptCS.Compiler.Graph;
using TypeScriptCS.Core;
using TypeScriptCS.TsPath;
using TypeScriptCS.Vfs.OsVfs;
using AstApi = TypeScriptCS.Ast.Ast;
using CheckerApi = TypeScriptCS.Checker.Checker;
using CheckerProgram = TypeScriptCS.Checker.Program;
using Diagnostic = TypeScriptCS.Ast.Diagnostic;
using InternalParser = TypeScriptCS.Parser.Parser;
using TsPathHelpers = TypeScriptCS.TsPath.TsPath;

namespace CheckUnusedVerifier;

internal enum FixtureMode
{
    Full,
    Bound,
}

internal sealed record DifferentialCase(
    string Id,
    FixtureMode Mode,
    bool SuggestionsFirst,
    bool NoUnusedLocals,
    bool NoUnusedParameters,
    string Source,
    Dictionary<string, string>? Files,
    int[] ExpectedErrorCodes,
    int[] ExpectedSuggestionCodes,
    string[]? ReferencedNames = null);

internal sealed record OracleRequest(
    string Id,
    string Mode,
    string Root,
    string Config,
    string Source,
    bool NoUnusedLocals,
    bool NoUnusedParameters,
    bool SuggestionsFirst,
    string[] ReferencedNames);

internal sealed record OracleResponse(string Id, string Error, string[] Lines);

internal sealed record Observation(string Id, string[] Lines, int[] ErrorCodes, int[] SuggestionCodes);

internal static class Program
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = false,
    };

    private static async Task<int> Main(string[] args)
    {
        try
        {
            Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            string repositoryRoot = FindRepositoryRoot();
            string upstreamInternal = ResolveUpstreamInternal(repositoryRoot, args);
            string upstreamRoot = Directory.GetParent(upstreamInternal)?.FullName
                ?? throw new DirectoryNotFoundException("The upstream tsc root was not found.");
            DifferentialCase[] cases = BuildCases();
            string temporaryDirectory = Path.Combine(
                Path.GetTempPath(),
                "tscs-checkunused-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
            Directory.CreateDirectory(temporaryDirectory);
            try
            {
                var requests = new List<OracleRequest>(cases.Length);
                var observations = new List<Observation>(cases.Length);
                foreach (DifferentialCase item in cases)
                {
                    OracleRequest request = CreateRequest(temporaryDirectory, item);
                    requests.Add(request);
                    Observation observation;
                    try
                    {
                        observation = RunCSharp(item, request);
                    }
                    catch (Exception exception) when (
                        exception is InvalidOperationException or NotSupportedException or ArgumentException)
                    {
                        throw new InvalidDataException(
                            $"C# error in case '{item.Id}': {exception.Message}",
                            exception);
                    }
                    VerifyExpectedCodes(item, observation);
                    observations.Add(observation);
                }

                List<OracleResponse> oracle = await RunGoOracleAsync(
                    repositoryRoot,
                    upstreamInternal,
                    upstreamRoot,
                    temporaryDirectory,
                    requests);
                Compare(cases, observations, oracle);
                int diagnosticCount = observations.Sum(static item => item.ErrorCodes.Length + item.SuggestionCodes.Length);
                Console.WriteLine(
                    $"PASS check unused: {cases.Length.ToString(CultureInfo.InvariantCulture)} Go differential cases, " +
                    $"{diagnosticCount.ToString(CultureInfo.InvariantCulture)} unused diagnostics, and " +
                    $"{observations.Sum(static item => item.Lines.Length).ToString(CultureInfo.InvariantCulture)} transcript lines.");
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
            Console.Error.WriteLine(exception.ToString());
            return 1;
        }
    }

    private static DifferentialCase[] BuildCases() =>
    [
        new(
            "full-locals-errors",
            FixtureMode.Full,
            SuggestionsFirst: false,
            NoUnusedLocals: true,
            NoUnusedParameters: true,
            Source: string.Empty,
            Files: SourceFiles(
                ("src/main.ts",
                    "export {};\n" +
                    "const used = 1;\n" +
                    "const unused = 2;\n" +
                    "let first = 1, second = 2;\n" +
                    "let kept = 1, alsoUnused = 2;\n" +
                    "export { used, kept };\n")),
            ExpectedErrorCodes: [6133, 6199, 6133],
            ExpectedSuggestionCodes: []),
        new(
            "full-locals-suggestions",
            FixtureMode.Full,
            SuggestionsFirst: false,
            NoUnusedLocals: false,
            NoUnusedParameters: false,
            Source: string.Empty,
            Files: SourceFiles(
                ("src/main.ts",
                    "export {};\n" +
                    "const unused = 1;\n" +
                    "let first = 2, second = 3;\n")),
            ExpectedErrorCodes: [],
            ExpectedSuggestionCodes: [6133, 6199]),
        new(
            "full-mixed-option-routing",
            FixtureMode.Full,
            SuggestionsFirst: false,
            NoUnusedLocals: false,
            NoUnusedParameters: true,
            Source: string.Empty,
            Files: SourceFiles(
                ("src/main.ts",
                    "export {};\n" +
                    "function run(unusedParam: number, _ignored: number): number {\n" +
                    "  let localUnused = 1;\n" +
                    "  let usedLocal = 2;\n" +
                    "  return usedLocal;\n" +
                    "}\n" +
                    "export { run };\n")),
            ExpectedErrorCodes: [6133],
            ExpectedSuggestionCodes: [6133]),
        new(
            "full-suggestion-first-cache",
            FixtureMode.Full,
            SuggestionsFirst: true,
            NoUnusedLocals: false,
            NoUnusedParameters: false,
            Source: string.Empty,
            Files: SourceFiles(
                ("src/main.ts",
                    "export {};\n" +
                    "const unused = 1;\n")),
            ExpectedErrorCodes: [],
            ExpectedSuggestionCodes: [6133]),
        new(
            "full-parameters-and-overload",
            FixtureMode.Full,
            SuggestionsFirst: false,
            NoUnusedLocals: true,
            NoUnusedParameters: true,
            Source: string.Empty,
            Files: SourceFiles(
                ("src/main.ts",
                    "export {};\n" +
                    "function overloaded(value: number): number;\n" +
                    "function overloaded(value: number): number { return value; }\n" +
                    "function withParams(unusedParam: number, _ignored: number, usedParam: number): number { return usedParam; }\n" +
                    "export { overloaded, withParams };\n")),
            ExpectedErrorCodes: [6133],
            ExpectedSuggestionCodes: []),
        new(
            "bound-destructuring",
            FixtureMode.Bound,
            SuggestionsFirst: false,
            NoUnusedLocals: true,
            NoUnusedParameters: true,
            Source:
                "const [a, b] = [1, 2];\n" +
                "const [c, kept] = [3, 4];\n" +
                "const { x, y } = { x: 1, y: 2 };\n" +
                "const { z: renamed, ...rest } = { z: 3, other: 4 };\n" +
                "const [, holeUnused] = [5, 6];\n" +
                "const { p: unusedP, q: unusedQ } = { p: 7, q: 8 };\n" +
                "const [_arrayIgnored] = [9];\n",
            Files: null,
            ExpectedErrorCodes: [6198, 6198, 6198, 6133, 6198, 6198],
            ExpectedSuggestionCodes: []),
        new(
            "full-imports",
            FixtureMode.Full,
            SuggestionsFirst: false,
            NoUnusedLocals: true,
            NoUnusedParameters: true,
            Source: string.Empty,
            Files: SourceFiles(
                ("src/target.ts",
                    "export const alpha = 1;\n" +
                    "export const beta = 2;\n" +
                    "export const gamma = 3;\n" +
                    "export const delta = 4;\n"),
                ("src/main.ts",
                    "import { alpha, beta } from \"./target\";\n" +
                    "import { gamma, delta } from \"./target\";\n" +
                    "import { alpha as mixedUsed, beta as mixedUnused } from \"./target\";\n" +
                    "import * as unusedNs from \"./target\";\n" +
                    "import { gamma as _ignoredImport } from \"./target\";\n" +
                    "export { mixedUsed };\n")),
            ExpectedErrorCodes: [6192, 6192, 6133, 6133],
            ExpectedSuggestionCodes: []),
        new(
            "full-type-parameters-utf8-range",
            FixtureMode.Full,
            SuggestionsFirst: false,
            NoUnusedLocals: true,
            NoUnusedParameters: true,
            Source: string.Empty,
            Files: SourceFiles(
                ("src/main.ts",
                    "const 值 = \"中\";\n" +
                    "export { 值 };\n" +
                    "export interface Used<T> { value: T; }\n" +
                    "export interface Unused<U> { value: number; }\n" +
                    "export type Pair<A, B> = A;\n" +
                    "export type AllUnused<X, Y> /* tail */ = string;\n" +
                    "export type Single<Z, _ignoredParameter> = Z;\n" +
                    "export function identity<T>(value: T): T { return value; }\n" +
                    "export function unusedGeneric<U>(value: number): number { return value; }\n" +
                    "export function multiUnused<A, B>(value: number): number { return value; }\n")),
            ExpectedErrorCodes: [6196, 6196, 6205, 6196, 6205],
            ExpectedSuggestionCodes: []),
        new(
            "full-infer-type-parameter",
            FixtureMode.Bound,
            SuggestionsFirst: false,
            NoUnusedLocals: true,
            NoUnusedParameters: true,
            Source:
                "export type Unpack<T> = T extends infer U ? U : never;\n" +
                "export type Ignore<T> = T extends infer _V ? string : never;\n" +
                "export type UnusedInfer<T> = T extends infer V ? string : never;\n",
            Files: null,
            ExpectedErrorCodes: [6196, 6196, 6196, 6196, 6196],
            ExpectedSuggestionCodes: []),
        new(
            "bound-class-private-members",
            FixtureMode.Bound,
            SuggestionsFirst: false,
            NoUnusedLocals: true,
            NoUnusedParameters: true,
            Source:
                "export class Widget<T> {\n" +
                "  private unusedField: number = 1;\n" +
                "  private static usedField: number = 2;\n" +
                "  private unusedMethod(): void {}\n" +
                "  private static usedMethod(): void {}\n" +
                "  private get unusedGetter(): number { return 3; }\n" +
                "  private static get usedGetter(): number { return 4; }\n" +
                "  private static get pairedAccessor(): number { return 5; }\n" +
                "  private static set pairedAccessor(_value: number) {}\n" +
                "  private set unusedSetter(_value: number) {}\n" +
                    "  private __doubleUnderscore: number = 8;\n" +
                "  #unusedPrivate: number = 6;\n" +
                "  static #usedPrivate: number = 7;\n" +
                "  read(): T | number {\n" +
                "    Widget.usedField;\n" +
                "    Widget.usedMethod();\n" +
                "    Widget.usedGetter;\n" +
                "    Widget.pairedAccessor;\n" +
                "    Widget.#usedPrivate;\n" +
                "    return 0;\n" +
                "  }\n" +
                "}\n" +
                "export class GenericUnused<U> { value = 1; }\n" +
                "export class GenericUsed<T> { value!: T; }\n",
            Files: null,
            ExpectedErrorCodes: [6133, 6133, 6133, 6133, 6133, 6133, 6133, 6196],
            ExpectedSuggestionCodes: [],
            ReferencedNames: ["usedField", "usedMethod", "usedGetter", "usedPrivate", "#usedPrivate", "T"]),
        new(
            "bound-using-and-binding-exemptions",
            FixtureMode.Bound,
            SuggestionsFirst: false,
            NoUnusedLocals: true,
            NoUnusedParameters: true,
            Source:
                "using usedUsing = getResource();\n" +
                "using _ignoredUsing = getResource();\n" +
                "const _ordinary = 1;\n" +
                "function outer(_param: number) {\n" +
                "  let inner = 1;\n" +
                "  const [a, b] = [1, 2];\n" +
                "  const { x, y } = { x: 1, y: 2 };\n" +
                "  const { p: renamed, ...rest } = { p: 1, q: 2 };\n" +
                "  const { _hidden: _kept } = { _hidden: 1 };\n" +
                "  const { _plain } = { _plain: 1 };\n" +
                "}\n",
            Files: null,
            ExpectedErrorCodes: [6133, 6133, 6133, 6133, 6198, 6198, 6133, 6133],
            ExpectedSuggestionCodes: []),
        new(
            "bound-constructor-private-parameter-properties",
            FixtureMode.Bound,
            SuggestionsFirst: false,
            NoUnusedLocals: true,
            NoUnusedParameters: true,
            Source:
                "class Host {\n" +
                "  constructor(private unusedProp: number, private _alsoUnused: number, public visibleProp: number) {}\n" +
                "}\n" +
                "declare class AmbientHost {\n" +
                "  private ambientField: number;\n" +
                "  constructor(private ambientProp: number);\n" +
                "}\n",
            Files: null,
            ExpectedErrorCodes: [6196, 6138, 6138],
            ExpectedSuggestionCodes: []),
        new(
            "full-underscore-loops",
            FixtureMode.Full,
            SuggestionsFirst: false,
            NoUnusedLocals: true,
            NoUnusedParameters: true,
            Source: string.Empty,
            Files: SourceFiles(
                ("src/main.ts",
                    "export {};\n" +
                    "function check(_ignored: number, used: number): number {\n" +
                    "  let _ordinary = 0;\n" +
                    "  for (const _item of \"ab\") {}\n" +
                    "  for (const normalItem of \"ab\") {}\n" +
                    "  for (let _key in \"ab\") {}\n" +
                    "  for (let normalKey in \"ab\") {}\n" +
                    "  return used;\n" +
                    "}\n" +
                    "export { check };\n")),
            ExpectedErrorCodes: [6133, 6133, 6133],
            ExpectedSuggestionCodes: []),
        new(
            "full-local-type-names",
            FixtureMode.Full,
            SuggestionsFirst: false,
            NoUnusedLocals: true,
            NoUnusedParameters: true,
            Source: string.Empty,
            Files: SourceFiles(
                ("src/main.ts",
                    "export {};\n" +
                    "type LocalType = number;\n" +
                    "interface LocalInterface { value: number; }\n")),
            ExpectedErrorCodes: [6196, 6196],
            ExpectedSuggestionCodes: []),
        new(
            "full-import-default-namespace",
            FixtureMode.Full,
            SuggestionsFirst: false,
            NoUnusedLocals: true,
            NoUnusedParameters: true,
            Source: string.Empty,
            Files: SourceFiles(
                ("src/target.ts",
                    "export default 1;\n" +
                    "export const named = 1;\n"),
                ("src/main.ts",
                    "import def, * as ns from \"./target\";\n" +
                    "import keep, { named } from \"./target\";\n" +
                    "import _ignoredDefault, { named as _ignoredNamed } from \"./target\";\n" +
                    "export { keep };\n")),
            ExpectedErrorCodes: [6192, 6133],
            ExpectedSuggestionCodes: []),
        new(
            "bound-class-member-suggestions",
            FixtureMode.Bound,
            SuggestionsFirst: false,
            NoUnusedLocals: false,
            NoUnusedParameters: false,
            Source:
                "export class S {\n" +
                "  private unusedField = 1;\n" +
                "  constructor(private unusedProp: number) {}\n" +
                "  private _ignored: number = 2;\n" +
                "}\n",
            Files: null,
            ExpectedErrorCodes: [],
            ExpectedSuggestionCodes: [6133, 6138, 6133]),
        new(
            "bound-error-and-ambient-suppression",
            FixtureMode.Bound,
            SuggestionsFirst: false,
            NoUnusedLocals: true,
            NoUnusedParameters: true,
            Source:
                "const broken = ;\n" +
                "const good = 1;\n" +
                "declare const ambientValue: number;\n" +
                "declare function ambientFn(ambientParam: number): void;\n",
            Files: null,
            ExpectedErrorCodes: [6133],
            ExpectedSuggestionCodes: []),
        new(
            "bound-destructured-parameter-routing",
            FixtureMode.Bound,
            SuggestionsFirst: false,
            NoUnusedLocals: true,
            NoUnusedParameters: false,
            Source:
                "export function destructured([first, second]: [number, number]): void {}\n" +
                "export function mixed([first, _ignored]: [number, number]): void {}\n",
            Files: null,
            ExpectedErrorCodes: [],
            ExpectedSuggestionCodes: [6198, 6133]),
        new(
            "bound-this-and-array-binding-exemptions",
            FixtureMode.Bound,
            SuggestionsFirst: false,
            NoUnusedLocals: true,
            NoUnusedParameters: true,
            Source:
                "export function withThis(this: object, unused: number, _ignored: number): void {}\n" +
                "const [_arrayIgnored] = [1];\n",
            Files: null,
            ExpectedErrorCodes: [6133],
            ExpectedSuggestionCodes: []),
        new(
            "bound-class-expression-and-static-block",
            FixtureMode.Bound,
            SuggestionsFirst: false,
            NoUnusedLocals: true,
            NoUnusedParameters: true,
            Source:
                "export const Expression = class <V> {\n" +
                "  private exprUnused: number = 1;\n" +
                "  private exprUsed: number = 2;\n" +
                "  static { let unusedStatic = 3; }\n" +
                "};\n",
            Files: null,
            ExpectedErrorCodes: [6133, 6133],
            ExpectedSuggestionCodes: [],
            ReferencedNames: ["exprUsed", "V"]),
        new(
            "bound-case-and-for-locals",
            FixtureMode.Bound,
            SuggestionsFirst: false,
            NoUnusedLocals: true,
            NoUnusedParameters: true,
            Source:
                "export function run(): void {\n" +
                "  switch (0) {\n" +
                "    case 0:\n" +
                "      let caseUnused = 1;\n" +
                "      break;\n" +
                "  }\n" +
                "  for (let loopUnused = 0; false;) {\n" +
                "    let bodyUnused = 2;\n" +
                "  }\n" +
                "}\n",
            Files: null,
            ExpectedErrorCodes: [6133, 6133, 6133],
            ExpectedSuggestionCodes: []),
        new(
            "bound-module-locals",
            FixtureMode.Bound,
            SuggestionsFirst: false,
            NoUnusedLocals: true,
            NoUnusedParameters: true,
            Source:
                "export namespace N {\n" +
                "  const unused = 1;\n" +
                "  export const exported = 2;\n" +
                "}\n",
            Files: null,
            ExpectedErrorCodes: [6133],
            ExpectedSuggestionCodes: []),
        new(
            "bound-function-expression-and-arrow",
            FixtureMode.Bound,
            SuggestionsFirst: false,
            NoUnusedLocals: true,
            NoUnusedParameters: true,
            Source:
                "export const fn = function (param: number, unusedParam: number): number {\n" +
                "  let fnLocal = 1;\n" +
                "  return param;\n" +
                "};\n" +
                "export const arrow = (arrowParam: number): number => {\n" +
                "  let arrowLocal = 2;\n" +
                "  return arrowLocal;\n" +
                "};\n",
            Files: null,
            ExpectedErrorCodes: [6133, 6133, 6133],
            ExpectedSuggestionCodes: [],
            ReferencedNames: ["param", "arrowLocal"]),
        new(
            "bound-signature-type-parameters",
            FixtureMode.Bound,
            SuggestionsFirst: false,
            NoUnusedLocals: true,
            NoUnusedParameters: true,
            Source:
                "export interface API {\n" +
                "  method<M>(value: number): number;\n" +
                "  <C>(): void;\n" +
                "  new <K>(): object;\n" +
                "}\n" +
                "export type Callback = <F>() => void;\n" +
                "export type Ctor = new <G>() => object;\n",
            Files: null,
            ExpectedErrorCodes: [6196, 6196, 6196, 6196, 6196],
            ExpectedSuggestionCodes: []),
    ];

    private static Dictionary<string, string> SourceFiles(params (string Path, string Text)[] entries)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach ((string path, string text) in entries)
        {
            result.Add(path, text);
        }

        return result;
    }

    private static OracleRequest CreateRequest(string temporaryDirectory, DifferentialCase item)
    {
        string mode = item.Mode switch
        {
            FixtureMode.Full => "full",
            FixtureMode.Bound => "bound",
            _ => throw new InvalidOperationException("Unknown fixture mode."),
        };
        if (item.Mode == FixtureMode.Bound)
        {
            return new OracleRequest(
                item.Id,
                mode,
                string.Empty,
                string.Empty,
                item.Source,
                item.NoUnusedLocals,
                item.NoUnusedParameters,
                item.SuggestionsFirst,
                item.ReferencedNames ?? []);
        }

        Dictionary<string, string> files = item.Files
            ?? throw new InvalidOperationException("Program fixture has no files.");
        string projectRoot = Path.Combine(temporaryDirectory, "cases", item.Id);
        Directory.CreateDirectory(projectRoot);
        string config = BuildConfig(item.NoUnusedLocals, item.NoUnusedParameters, files.Keys);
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

        File.WriteAllText(
            Path.Combine(projectRoot, "tsconfig.json"),
            config,
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return new OracleRequest(
            item.Id,
            mode,
            projectRoot.Replace('\\', '/'),
            "tsconfig.json",
            string.Empty,
            item.NoUnusedLocals,
            item.NoUnusedParameters,
            item.SuggestionsFirst,
            item.ReferencedNames ?? []);
    }

    private static string BuildConfig(bool noUnusedLocals, bool noUnusedParameters, IEnumerable<string> fileNames)
    {
        string filesJson = JsonSerializer.Serialize(fileNames);
        string locals = noUnusedLocals ? "true" : "false";
        string parameters = noUnusedParameters ? "true" : "false";
        return "{\n" +
            "  \"compilerOptions\": {\n" +
            "    \"noLib\": true,\n" +
            "    \"strict\": true,\n" +
            "    \"noImplicitAny\": false,\n" +
            "    \"target\": \"es2022\",\n" +
            "    \"module\": \"esnext\",\n" +
            "    \"moduleResolution\": \"bundler\",\n" +
            $"    \"noUnusedLocals\": {locals},\n" +
            $"    \"noUnusedParameters\": {parameters}\n" +
            "  },\n" +
            $"  \"files\": {filesJson}\n" +
            "}\n";
    }

    private static Observation RunCSharp(DifferentialCase item, OracleRequest request)
    {
        return item.Mode switch
        {
            FixtureMode.Bound => RunBound(item),
            FixtureMode.Full => RunFull(item, request),
            _ => throw new InvalidOperationException("Unknown fixture mode."),
        };
    }

    private static Observation RunBound(DifferentialCase item)
    {
        const string logicalFileName = "/oracle/unused.ts";
        RootedFilePath filePath = TsPathHelpers.RootedFilePathFromNormalized(logicalFileName);
        var parseOptions = new SourceFileParseOptions
        {
            FileName = filePath,
            PathKey = CaseSensitivity.CaseSensitive.PathKey(filePath.AsPath()),
        };
        SourceFile file = InternalParser.ParseSourceFile(parseOptions, item.Source, ScriptKind.TS);
        Binder.BindSourceFile(file);
        var checker = new CheckerApi
        {
            CompilerOptions = new CompilerOptions
            {
                NoUnusedLocals = item.NoUnusedLocals ? Tristate.TSTrue : Tristate.TSFalse,
                NoUnusedParameters = item.NoUnusedParameters ? Tristate.TSTrue : Tristate.TSFalse,
            },
        };
        MarkSyntheticReferences(checker, file, item.ReferencedNames);
        Node[] nodes = CollectUnusedRoots(file);
        checker.CheckUnusedIdentifiers(nodes);
        Diagnostic[]? errors = FilterUnused(checker.Diagnostics.GetDiagnosticsForFile(file));
        Diagnostic[]? suggestions = FilterUnused(checker.SuggestionDiagnostics.GetDiagnosticsForFile(file));
        var lines = new List<string> { "fileCount\t1" };
        Emit(lines, "file.0.path", logicalFileName);
        EmitSet(lines, "file.0.errorsFirst", errors, string.Empty);
        EmitSet(lines, "file.0.suggestionsFirst", suggestions, string.Empty);
        EmitSet(lines, "file.0.errorsSecond", errors, string.Empty);
        EmitSet(lines, "file.0.suggestionsSecond", suggestions, string.Empty);
        return new Observation(
            item.Id,
            lines.ToArray(),
            errors?.Select(static diagnostic => diagnostic.Code()).ToArray() ?? [],
            suggestions?.Select(static diagnostic => diagnostic.Code()).ToArray() ?? []);
    }

    private static Observation RunFull(DifferentialCase item, OracleRequest request)
    {
        (CheckerProgram program, CheckerApi checker) = LoadProgram(request);
        SourceFile[] files = SelectFiles(program, request.Root);
        var lines = new List<string> { "fileCount\t" + files.Length.ToString(CultureInfo.InvariantCulture) };
        var errorCodes = new List<int>();
        var suggestionCodes = new List<int>();
        for (int index = 0; index < files.Length; index++)
        {
            SourceFile file = files[index];
            string prefix = "file." + index.ToString(CultureInfo.InvariantCulture);
            Emit(lines, prefix + ".path", NormalizePath(file.FileName.AsString(), request.Root));
            Diagnostic[]? errorsFirst;
            Diagnostic[]? suggestionsFirst;
            Diagnostic[]? errorsSecond;
            Diagnostic[]? suggestionsSecond;
            if (item.SuggestionsFirst)
            {
                suggestionsFirst = checker.CheckUnusedIdentifiersAndGetDiagnostics(file, checker.SuggestionDiagnostics);
                errorsFirst = checker.CheckUnusedIdentifiersAndGetDiagnostics(file);
                suggestionsSecond = checker.CheckUnusedIdentifiersAndGetDiagnostics(file, checker.SuggestionDiagnostics);
                errorsSecond = checker.CheckUnusedIdentifiersAndGetDiagnostics(file);
            }
            else
            {
                errorsFirst = checker.CheckUnusedIdentifiersAndGetDiagnostics(file);
                suggestionsFirst = checker.CheckUnusedIdentifiersAndGetDiagnostics(file, checker.SuggestionDiagnostics);
                errorsSecond = checker.CheckUnusedIdentifiersAndGetDiagnostics(file);
                suggestionsSecond = checker.CheckUnusedIdentifiersAndGetDiagnostics(file, checker.SuggestionDiagnostics);
            }

            Diagnostic[]? filteredErrors = FilterUnused(errorsFirst);
            Diagnostic[]? filteredSuggestions = FilterUnused(suggestionsFirst);
            EmitSet(lines, prefix + ".errorsFirst", filteredErrors, request.Root);
            EmitSet(lines, prefix + ".suggestionsFirst", filteredSuggestions, request.Root);
            EmitSet(lines, prefix + ".errorsSecond", FilterUnused(errorsSecond), request.Root);
            EmitSet(lines, prefix + ".suggestionsSecond", FilterUnused(suggestionsSecond), request.Root);
            if (filteredErrors is not null)
            {
                errorCodes.AddRange(filteredErrors.Select(static diagnostic => diagnostic.Code()));
            }

            if (filteredSuggestions is not null)
            {
                suggestionCodes.AddRange(filteredSuggestions.Select(static diagnostic => diagnostic.Code()));
            }
        }

        return new Observation(item.Id, lines.ToArray(), errorCodes.ToArray(), suggestionCodes.ToArray());
    }

    private static (CheckerProgram Program, CheckerApi Checker) LoadProgram(OracleRequest request)
    {
        RootedDirectoryPath rootDirectory = TsPathHelpers.RootedDirectoryPathFromAbsolute(request.Root);
        RootedFilePath configFileName = rootDirectory.ResolveFile(request.Config);
        ProgramGraph graph = ProgramGraphLoader.LoadFromConfigFile(configFileName, OsVfs.FS());
        var program = new CheckerProgram(graph);
        CheckerApi checker = CheckerApi.NewChecker(program);
        return (program, checker);
    }

    private static SourceFile[] SelectFiles(CheckerProgram program, string root)
    {
        return program.SourceFiles()
            .Select(file => (File: file, Path: NormalizePath(file.FileName.AsString(), root)))
            .Where(static entry => entry.Path.StartsWith("<ROOT>/src/", StringComparison.Ordinal))
            .OrderBy(static entry => entry.Path, StringComparer.Ordinal)
            .Select(static entry => entry.File)
            .ToArray();
    }

    private static Node[] CollectUnusedRoots(SourceFile file)
    {
        var nodes = new List<Node>();
        bool Visit(Node node)
        {
            if (IsUnusedRootKind(node.Kind))
            {
                nodes.Add(node);
            }

            return node.ForEachChild(Visit);
        }

        Visit(file);
        return nodes.ToArray();
    }

    private static void MarkSyntheticReferences(
        CheckerApi checker,
        SourceFile file,
        string[]? referencedNames)
    {
        if (referencedNames is not { Length: > 0 })
        {
            return;
        }

        var names = new HashSet<string>(referencedNames, StringComparer.Ordinal);
        void Visit(Node node)
        {
            Symbol? symbol = NodeAccessors.DeclarationData(node)?.Symbol;
            Node? name = NodeAccessors.Name(node);
            if (symbol is not null &&
                name is not null &&
                name.Kind is Kind.Identifier or Kind.PrivateIdentifier &&
                names.Contains(NodeAccessors.Text(name)))
            {
                checker.SymbolReferenced(symbol, SymbolFlags.All);
            }

            _ = node.ForEachChild(child =>
            {
                Visit(child);
                return false;
            });
        }

        Visit(file);
    }

    private static bool IsUnusedRootKind(Kind kind) => kind is
        Kind.ClassDeclaration or Kind.ClassExpression or
        Kind.SourceFile or Kind.ModuleDeclaration or Kind.Block or Kind.CaseBlock or
        Kind.ForStatement or Kind.ForInStatement or Kind.ForOfStatement or
        Kind.ClassStaticBlockDeclaration or
        Kind.Constructor or Kind.FunctionExpression or Kind.FunctionDeclaration or
        Kind.ArrowFunction or Kind.MethodDeclaration or Kind.GetAccessor or Kind.SetAccessor or
        Kind.MethodSignature or Kind.CallSignature or Kind.ConstructSignature or
        Kind.FunctionType or Kind.ConstructorType or Kind.TypeAliasDeclaration or
        Kind.JSTypeAliasDeclaration or Kind.InterfaceDeclaration or Kind.InferType;

    private static bool IsUnusedDiagnostic(Diagnostic diagnostic) => diagnostic.Code() is
        6133 or 6138 or 6192 or 6196 or 6198 or 6199 or 6205;

    private static Diagnostic[]? FilterUnused(Diagnostic[]? diagnostics)
    {
        if (diagnostics is null)
        {
            return null;
        }

        Diagnostic[] filtered = diagnostics.Where(IsUnusedDiagnostic).ToArray();
        return filtered.Length == 0 ? null : filtered;
    }

    private static void Emit(List<string> lines, string key, string value) =>
        lines.Add(key + "\t" + EscapeLine(value));

    private static void EmitBool(List<string> lines, string key, bool value) =>
        lines.Add(key + "\t" + (value ? "true" : "false"));

    private static void EmitInt(List<string> lines, string key, int value) =>
        lines.Add(key + "\t" + value.ToString(CultureInfo.InvariantCulture));

    private static void EmitSet(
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
            Diagnostic diagnostic = diagnostics[index];
            string item = prefix + "." + index.ToString(CultureInfo.InvariantCulture);
            EmitInt(lines, item + ".code", diagnostic.Code());
            EmitInt(lines, item + ".category", (int)diagnostic.Category());
            EmitInt(lines, item + ".pos", diagnostic.Pos());
            EmitInt(lines, item + ".end", diagnostic.End());
            EmitInt(lines, item + ".len", diagnostic.Len());
            Emit(lines, item + ".key", diagnostic.MessageKey().Value);
            Emit(lines, item + ".text", diagnostic.ToString());
            Emit(
                lines,
                item + ".file",
                diagnostic.File() is null
                    ? "-"
                    : NormalizePath(diagnostic.File()!.FileName.AsString(), normalizeRoot));
            EmitBool(lines, item + ".unnecessary", diagnostic.ReportsUnnecessary());
            EmitBool(lines, item + ".deprecated", diagnostic.ReportsDeprecated());
            EmitBool(lines, item + ".skipped", diagnostic.SkippedOnNoEmit());
            string[]? args = diagnostic.MessageArgs();
            EmitBool(lines, item + ".args.nil", args is null);
            EmitInt(lines, item + ".args.length", args?.Length ?? 0);
            if (args is not null)
            {
                for (int argIndex = 0; argIndex < args.Length; argIndex++)
                {
                    Emit(lines, item + ".args." + argIndex.ToString(CultureInfo.InvariantCulture), args[argIndex]);
                }
            }
        }
    }

    private static string NormalizePath(string value, string root)
    {
        value = value.Replace('\\', '/');
        root = root.Replace('\\', '/').TrimEnd('/');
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

    private static string EscapeLine(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\r", "\\r", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal)
            .Replace("\t", "\\t", StringComparison.Ordinal);

    private static void VerifyExpectedCodes(DifferentialCase item, Observation observation)
    {
        if (!observation.ErrorCodes.SequenceEqual(item.ExpectedErrorCodes))
        {
            throw new InvalidDataException(
                $"C# case '{item.Id}' error codes [{string.Join(',', observation.ErrorCodes)}] " +
                $"differ from expected [{string.Join(',', item.ExpectedErrorCodes)}].");
        }

        if (!observation.SuggestionCodes.SequenceEqual(item.ExpectedSuggestionCodes))
        {
            throw new InvalidDataException(
                $"C# case '{item.Id}' suggestion codes [{string.Join(',', observation.SuggestionCodes)}] " +
                $"differ from expected [{string.Join(',', item.ExpectedSuggestionCodes)}].");
        }
    }

    private static void Compare(
        IReadOnlyList<DifferentialCase> cases,
        IReadOnlyList<Observation> observations,
        IReadOnlyList<OracleResponse> oracle)
    {
        if (oracle.Count != observations.Count)
        {
            throw new InvalidDataException(
                $"Go oracle returned {oracle.Count} responses for {observations.Count} cases.");
        }

        for (int index = 0; index < observations.Count; index++)
        {
            Observation actual = observations[index];
            OracleResponse expected = oracle[index];
            if (!string.Equals(actual.Id, expected.Id, StringComparison.Ordinal) ||
                !string.Equals(actual.Id, cases[index].Id, StringComparison.Ordinal))
            {
                throw new InvalidDataException("Go oracle response order or identity mismatch.");
            }

            if (expected.Error.Length != 0)
            {
                throw new InvalidDataException($"Go oracle error in case '{actual.Id}': {expected.Error}");
            }

            int count = Math.Max(actual.Lines.Length, expected.Lines.Length);
            for (int lineIndex = 0; lineIndex < count; lineIndex++)
            {
                string? csharpLine = lineIndex < actual.Lines.Length ? actual.Lines[lineIndex] : null;
                string? goLine = lineIndex < expected.Lines.Length ? expected.Lines[lineIndex] : null;
                if (!string.Equals(csharpLine, goLine, StringComparison.Ordinal))
                {
                    throw new InvalidDataException(
                        $"Go oracle mismatch for '{actual.Id}' at line {lineIndex + 1}.\n" +
                        $"C#: {csharpLine ?? "<missing>"}\nGo: {goLine ?? "<missing>"}");
                }
            }
        }
    }

    private static async Task<List<OracleResponse>> RunGoOracleAsync(
        string repositoryRoot,
        string upstreamInternal,
        string upstreamRoot,
        string temporaryDirectory,
        List<OracleRequest> requests)
    {
        string oracleMain = Path.Combine(repositoryRoot, "eng", "verify", "checkunused", "oracle", "main.go");
        string oracleHook = Path.Combine(repositoryRoot, "eng", "verify", "checkunused", "oracle_hook.go");
        string goSumPath = Path.Combine(upstreamRoot, "go.sum");
        if (!File.Exists(oracleMain) || !File.Exists(oracleHook) || !File.Exists(goSumPath))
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
        File.Copy(oracleHook, backingHook);
        await File.WriteAllTextAsync(
            Path.Combine(goDirectory, "go.mod"),
            "module github.com/microsoft/TypeScript/tsc/checkunusedoracle\n\n" +
            "go 1.27\n\n" +
            "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
            $"replace github.com/microsoft/TypeScript/tsc => {upstreamRoot.Replace('\\', '/')}\n",
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        string virtualHook = Path.Combine(upstreamInternal, "checker", "zz_tscs_checkunused_oracle.go")
            .Replace('\\', '/');
        string overlayJson = JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["Replace"] = new Dictionary<string, string>
            {
                [virtualHook] = backingHook.Replace('\\', '/'),
            },
        });
        await File.WriteAllTextAsync(
            Path.Combine(goDirectory, "overlay.json"),
            overlayJson,
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        string requestJson = JsonSerializer.Serialize(requests, JsonOptions);
        string goCommand = Environment.GetEnvironmentVariable("TSCS_GO1274") is { Length: > 0 } resolvedGo
            ? resolvedGo
            : "go";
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
            StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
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
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(180));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new InvalidOperationException("The Go oracle timed out.");
        }

        string stdout = await stdoutTask;
        string stderr = await stderrTask;
        if (process.ExitCode != 0)
        {
            throw new InvalidDataException(
                $"The Go oracle exited with code {process.ExitCode.ToString(CultureInfo.InvariantCulture)}: {stderr}");
        }

        return stdout;
    }

    private static string FindRepositoryRoot()
    {
        foreach (string start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            for (DirectoryInfo? directory = new(start); directory is not null; directory = directory.Parent)
            {
                if (File.Exists(Path.Combine(directory.FullName, "TypeScriptCS.slnx")) &&
                    Directory.Exists(Path.Combine(directory.FullName, "eng", "verify", "checkunused")))
                {
                    return directory.FullName;
                }
            }
        }

        throw new DirectoryNotFoundException("Could not locate the repository root.");
    }

    private static string ResolveUpstreamInternal(string repositoryRoot, string[] args)
    {
        string? explicitPath = null;
        for (int index = 0; index < args.Length; index++)
        {
            if (args[index] == "--upstream" && index + 1 < args.Length)
            {
                explicitPath = args[++index];
            }
            else
            {
                throw new ArgumentException(
                    $"Unknown or incomplete argument '{args[index]}'. Usage: CheckUnusedVerifier [--upstream <tsc/internal>]");
            }
        }

        string[] candidates = explicitPath is not null
            ? [explicitPath]
            :
            [
                Path.Combine(Directory.GetParent(repositoryRoot)?.FullName ?? repositoryRoot, "upstream", "tsc", "internal"),
                Path.Combine(repositoryRoot, ".reference", "TypeScript", "tsc", "internal"),
            ];
        foreach (string candidate in candidates)
        {
            string fullPath = Path.GetFullPath(candidate);
            if (File.Exists(Path.Combine(fullPath, "checker", "checker.go")) &&
                File.Exists(Path.Combine(fullPath, "compiler", "program.go")))
            {
                return fullPath;
            }
        }

        throw new DirectoryNotFoundException("Upstream internal directory was not found.");
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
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
