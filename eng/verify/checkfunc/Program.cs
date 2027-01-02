// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Standalone differential verifier for the Checker/Functions slice.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: compares the independent C# ordinary-function
// checker entry with the pinned Go Program checker and verifies explicit
// unsupported-function boundaries.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Checker;
using TypeScriptCS.Compiler.Graph;
using TypeScriptCS.Core;
using TypeScriptCS.TsPath;
using TypeScriptCS.Vfs.OsVfs;
using CheckerApi = TypeScriptCS.Checker.Checker;
using CheckerProgram = TypeScriptCS.Checker.Program;
using CheckerType = TypeScriptCS.Checker.Type;
using Diagnostic = TypeScriptCS.Ast.Diagnostic;
using TsPathUtil = TypeScriptCS.TsPath.TsPath;

namespace CheckFuncVerifier;

internal sealed record OracleRequest(string Id, string Config, string Root);

internal sealed record OracleResponse(string Id, string Error, string[] Lines);

internal sealed record DifferentialCase(string Id, string Config, Dictionary<string, string> Files);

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

    private const string NoImplicitReturnsConfig = """
        {
          "compilerOptions": {
            "noLib": true,
            "strict": true,
            "strictNullChecks": false,
            "noImplicitReturns": true,
            "noImplicitAny": false,
            "target": "es2022",
            "module": "esnext",
            "moduleResolution": "bundler"
          },
          "files": ["src/main.ts"]
        }
        """;

    private const string GlobalArrayConfig = """
        {
          "compilerOptions": {
            "noLib": true,
            "strict": true,
            "noImplicitAny": false,
            "target": "es2022",
            "module": "esnext",
            "moduleResolution": "bundler"
          },
          "files": ["src/globals.ts", "src/main.ts"]
        }
        """;

    private const string StrictNoImplicitAnyConfig = """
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

    private static async Task<int> Main(string[] args)
    {
        string? temporaryDirectory = null;
        try
        {
            Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            string repositoryRoot = FindRepositoryRoot();
            string upstreamInternal = ResolveUpstreamInternal(repositoryRoot, args);
            string upstreamRoot = Directory.GetParent(upstreamInternal)?.FullName
                ?? throw new DirectoryNotFoundException("Upstream internal directory has no parent.");

            DifferentialCase[] cases = BuildCases();
            temporaryDirectory = Path.Combine(
                Path.GetTempPath(),
                "tscs-checkfunc-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
            Directory.CreateDirectory(temporaryDirectory);
            string fixtureContainer = Path.Combine(temporaryDirectory, "cases");

            var csharpSnapshots = new List<OracleResponse>(cases.Length);
            var requests = new List<OracleRequest>(cases.Length);
            foreach (DifferentialCase item in cases)
            {
                var files = new Dictionary<string, string>(item.Files, StringComparer.Ordinal)
                {
                    ["tsconfig.json"] = item.Config,
                };
                string projectRoot = CreateFixture(Path.Combine(fixtureContainer, item.Id), files);
                var request = new OracleRequest(
                    item.Id,
                    "tsconfig.json",
                    projectRoot.Replace('\\', '/'));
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
            int boundaryChecks = VerifyBoundaries(fixtureContainer);
            VerifySourceCheckingIntegration(fixtureContainer);

            int observations = csharpSnapshots.Sum(static snapshot => snapshot.Lines.Length);
            Console.WriteLine(
                $"PASS checker functions: {cases.Length.ToString(CultureInfo.InvariantCulture)} Go differential cases " +
                $"({observations.ToString(CultureInfo.InvariantCulture)} observations) and " +
                $"{boundaryChecks.ToString(CultureInfo.InvariantCulture)} explicit unsupported boundaries, " +
                "plus SourceChecking integration.");
            return 0;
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
            await Console.Error.WriteLineAsync(exception.ToString());
            return 1;
        }
        finally
        {
            if (temporaryDirectory is not null)
            {
                TryDeleteDirectory(temporaryDirectory);
            }
        }
    }

    private static DifferentialCase[] BuildCases() =>
    [
        new DifferentialCase(
            "valid-primitives",
            StrictConfig,
            MainFile(
                "function text(): string { return \"ok\"; }\n" +
                "function count(): number { return 42; }\n" +
                "function flag(): boolean { return true; }\n" +
                "function large(): bigint { return 1n; }\n" +
                "function anything(): any { return 1; }\n" +
                "function opaque(): unknown { return \"x\"; }\n" +
                "function nothing(): undefined { return; }\n" +
                "function blank(): void { return; }\n" +
                "function nullable(): null { return null; }\n" +
                "function unionValue(): string | number { return \"u\"; }\n" +
                "function literalValue(): \"ok\" { return \"ok\"; }\n" +
                "function boolLiteral(): true { return true; }\n")),
        new DifferentialCase(
            "return-mismatches",
            StrictConfig,
            MainFile(
                "function numberFromText(): number { return \"bad\"; }\n" +
                "function stringFromNumber(): string { return 1; }\n" +
                "function booleanFromString(): boolean { return \"yes\"; }\n" +
                "function bigintFromNumber(): bigint { return 1; }\n" +
                "function literalMismatch(): \"yes\" { return \"no\"; }\n" +
                "function unionMismatch(): string | number { return true; }\n" +
                "function nullMismatch(): number { return null; }\n" +
                "function trueMismatch(): true { return false; }\n")),
        new DifferentialCase(
            "parameter-signatures",
            StrictConfig,
            MainFile(
                "function annotated(a: string, b: number | \"x\", c: true): boolean { return true; }\n" +
                "function narrowed(a: string & \"a\", b: 1 | 2, c: false | null): string { return \"ok\"; }\n" +
                "function none(): number { return 1; }\n")),
        new DifferentialCase(
            "conditional-returns",
            StrictConfig,
            MainFile(
                "function okConditional(): string { return true ? \"ok\" : \"still\"; }\n" +
                "function branchMismatch(): string { return true ? \"ok\" : 1; }\n" +
                "function falseBranchMismatch(): number { return false ? \"bad\" : 2; }\n" +
                "function bothBad(): string { return true ? 1 : false; }\n" +
                "function parenthesized(): string { return (((true) ? (\"ok\") : (42))); }\n")),
        new DifferentialCase(
            "primitive-expressions",
            StrictConfig,
            MainFile(
                "function add(): number { return 1 + 2; }\n" +
                "function plusOne(): number { return +1; }\n" +
                "function minusOne(): number { return -1; }\n" +
                "function bigintMinus(): bigint { return -1n; }\n" +
                "function template(): string { return `v${1}`; }\n" +
                "function typeofValue(): string { return typeof 1; }\n" +
                "function relational(): boolean { return 1 < 2; }\n" +
                "function parenthesizedNumber(): number { return (1); }\n" +
                "function nonNullNumber(): number { return (1)!; }\n")),
        new DifferentialCase(
            "strict-bare-return",
            StrictConfig,
            MainFile(
                "function bareMismatch(): number { return; }\n" +
                "function bareVoid(): void { return; }\n" +
                "function bareUnion(): number | undefined { return; }\n" +
                "function noReturnMember(): string | undefined { return; }\n")),
        new DifferentialCase(
            "loose-bare-return",
            LooseNullConfig,
            MainFile(
                "function bareMismatch(): number { return; }\n" +
                "function bareVoid(): void { return; }\n" +
                "function missing(): number { }\n" +
                "function missingNever(): never { }\n")),
        new DifferentialCase(
            "no-implicit-returns",
            NoImplicitReturnsConfig,
            MainFile(
                "function bareMismatch(): number { return; }\n" +
                "function missing(): number { }\n" +
                "function voidBare(): void { return; }\n" +
                "function undefBare(): undefined { return; }\n" +
                "function anyMissing(): any { }\n")),
        new DifferentialCase(
            "code-path-diagnostics",
            StrictConfig,
            MainFile(
                "function missingNumber(): number { }\n" +
                "function missingString(): string { }\n" +
                "function missingBoolean(): boolean { }\n" +
                "function missingAny(): any { }\n" +
                "function missingUnknown(): unknown { }\n" +
                "function missingUndefined(): undefined { }\n" +
                "function missingVoid(): void { }\n" +
                "function missingNever(): never { }\n" +
                "function missingVoidUnion(): number | void { }\n")),
        new DifferentialCase(
            "utf8-ranges-and-order",
            StrictConfig,
            MainFile(
                "/* 中文 😀 */\n" +
                "function 值(): number {\n" +
                "  return \"错\";\n" +
                "}\n" +
                "function 串(): string { return \"好\"; }\n")),
        new DifferentialCase(
            "blocks-and-unreachable-return",
            StrictConfig,
            MainFile(
                "function nested(): number { { ; return 1; } }\n" +
                "function withExpressionStatement(): number { \"ignored\"; return 2; }\n" +
                "function unreachableMismatch(): number { return 1; return \"bad\"; }\n")),
        new DifferentialCase(
            "literal-intersection-returns",
            StrictConfig,
            MainFile(
                "function intersectionOk(): string & \"a\" { return \"a\"; }\n" +
                "function intersectionBad(): string & \"a\" { return \"b\"; }\n" +
                "function nullableLiteral(): \"a\" | null { return null; }\n" +
                "function booleanUnion(): true | false { return false; }\n")),
        new DifferentialCase(
            "nested-functions",
            StrictConfig,
            MainFile(
                "function outer(a: number): string {\n" +
                "  function inner(b: string): number { return \"bad\"; }\n" +
                "  return true ? \"ok\" : 1;\n" +
                "}\n" +
                "function second(): number { function third(): string { return 1; } return 2; }\n")),
        new DifferentialCase(
            "export-default-declare-modifiers",
            StrictConfig,
            MainFile(
                "export function exported(value: string): string { return value; }\n" +
                "export declare function ambient(value: number): number;\n" +
                "export default function namedDefault(value: boolean): boolean { return value; }\n" +
                "declare function localAmbient(value: \"ok\"): \"ok\";\n")),
        new DifferentialCase(
            "anonymous-default-export",
            StrictConfig,
            MainFile(
                "export default function (value: string): string { return value; }\n")),
        new DifferentialCase(
            "ambient-script-function",
            StrictConfig,
            MainFile(
                "declare function ambient(value: string): string;\n")),
        new DifferentialCase(
            "valid-function-overloads",
            StrictConfig,
            MainFile(
                "export function pick(value: string): string;\n" +
                "export function pick(value: number): number;\n" +
                "export function pick(value: string | number): string | number { return value; }\n")),
        new DifferentialCase(
            "overload-diagnostics",
            StrictConfig,
            MainFile(
                "export function duplicate(): number { return 1; }\n" +
                "export function duplicate(): number { return 2; }\n" +
                "export function incompatible(value: string): string;\n" +
                "export function incompatible(value: number): number;\n" +
                "export function incompatible(value: string): string { return value; }\n" +
                "export function missing(value: string): string;\n" +
                "export function missing(value: number): number;\n")),
        new DifferentialCase(
            "overload-modifier-agreement",
            StrictConfig,
            MainFile(
                "export function mixed(value: string): string;\n" +
                "function mixed(value: number): number;\n" +
                "export function mixed(value: string | number): string | number { return value; }\n")),
        new DifferentialCase(
            "optional-default-parameters",
            StrictConfig,
            MainFile(
                "export function optional(value: string, count?: number): string { return value; }\n" +
                "export function defaults(value: string, count: number = 1): string { return value; }\n" +
                "export function badDefault(value: string, count: number = \"bad\"): string { return value; }\n" +
                "export declare function ambientDefault(value: number = 1): void;\n")),
        new DifferentialCase(
            "array-return-type",
            StrictConfig,
            MainFile(
                "function f(): string[] { return \"x\"; }\n")),
        new DifferentialCase(
            "array-return-type-global-array",
            GlobalArrayConfig,
            GlobalArrayFile(
                "declare function arrayReturn(): string[];\n")),
        new DifferentialCase(
            "local-variable-statements",
            StrictConfig,
            MainFile(
                "function withLocals(value: number): number {\n" +
                "  let current: number = value;\n" +
                "  const one: number = 1;\n" +
                "  return current + one;\n" +
                "}\n" +
                "function inferred(): string {\n" +
                "  const text = \"ok\";\n" +
                "  return text;\n" +
                "}\n" +
                "function badLocal(): number {\n" +
                "  let wrong: number = \"bad\";\n" +
                "  return 1;\n" +
                "}\n")),
        new DifferentialCase(
            "if-blocks-and-returns",
            StrictConfig,
            MainFile(
                "function choose(flag: boolean): number {\n" +
                "  if (flag) {\n" +
                "    return 1;\n" +
                "  } else {\n" +
                "    return 2;\n" +
                "  }\n" +
                "}\n" +
                "function nested(flag: boolean): string {\n" +
                "  {\n" +
                "    if (flag) return \"yes\";\n" +
                "  }\n" +
                "  return \"no\";\n" +
                "}\n" +
                "function mismatch(flag: boolean): number {\n" +
                "  if (flag) {\n" +
                "    return \"bad\";\n" +
                "  }\n" +
                "  return 2;\n" +
                "}\n" +
                "function blockLocal(): number {\n" +
                "  {\n" +
                "    let local: number = 1;\n" +
                "    return local;\n" +
                "  }\n" +
                "}\n" +
                "function emptyThen(flag: boolean): number {\n" +
                "  if (flag);\n" +
                "  return 1;\n" +
                "}\n")),
        new DifferentialCase(
            "jsdoc-function",
            StrictConfig,
            MainFile(
                "/** docs */\nfunction documented(): number { return 1; }\n")),
        new DifferentialCase(
            "generic-function-declarations",
            StrictConfig,
            MainFile(
                "function identity<T>(value: T): T { return value; }\n" +
                "function constrained<T extends string>(value: T): T { return value; }\n" +
                "function choose<T, U>(left: T, right: U): T | U { return left; }\n" +
                "function mismatch<T>(value: T): T { return 1; }\n")),
        new DifferentialCase(
            "rest-parameters",
            StrictConfig,
            MainFile(
                "function collect(prefix: string, ...values: number[]): number { return 0; }\n" +
                "function genericRest<T>(...values: T[]): number { return 0; }\n" +
                "function badRest(...values: number): number { return 0; }\n")),
        new DifferentialCase(
            "untyped-parameter-diagnostics",
            StrictNoImplicitAnyConfig,
            MainFile(
                "function twice(value) {\n" +
                "  return value * 2;\n" +
                "}\n" +
                "function restOnly(...values) {\n" +
                "  return 0;\n" +
                "}\n" +
                "function initialized(start = 0): number {\n" +
                "  return start;\n" +
                "}\n" +
                "function explicit(value): any {\n" +
                "  return value;\n" +
                "}\n")),
        new DifferentialCase(
            "untyped-parameter-loose",
            StrictConfig,
            MainFile(
                "function loose(value): any { return value; }\n")),
        new DifferentialCase(
            "return-type-inference",
            StrictNoImplicitAnyConfig,
            MainFile(
                "function word() { return \"hello\"; }\n" +
                "function numberWord() { return 1; }\n" +
                "function empty() {}\n")),
        new DifferentialCase(
            "untyped-no-implicit-returns",
            NoImplicitReturnsConfig,
            MainFile(
                "function maybe(flag: boolean) {\n" +
                "  if (flag) { return 1; }\n" +
                "}\n" +
                "function complete() { return 1; }\n")),
        new DifferentialCase(
            "return-inference-branches",
            StrictConfig,
            MainFile(
                "function choose(flag: boolean) {\n" +
                "  if (flag) { return \"yes\"; }\n" +
                "  if (!flag) { return 1; }\n" +
                "  return true;\n" +
                "}\n" +
                "function switchValue(value: number) {\n" +
                "  switch (value) {\n" +
                "    case 1: return \"one\";\n" +
                "    default: return 2;\n" +
                "  }\n" +
                "}\n" +
                "function loopValue(flag: boolean) {\n" +
                "  while (flag) { return 1; }\n" +
                "}\n" +
                "function bare() { return; }\n" +
                "function partial(flag: boolean) {\n" +
                "  if (flag) { return \"value\"; }\n" +
                "}\n")),
        new DifferentialCase(
            "return-inference-recursion",
            StrictConfig,
            MainFile(
                "function direct() { return direct(); }\n" +
                "function both(flag: boolean) {\n" +
                "  if (flag) { return both(flag); }\n" +
                "  return both(!flag);\n" +
                "}\n" +
                "function mixed(flag: boolean) {\n" +
                "  if (flag) { return 1; }\n" +
                "  return mixed(flag);\n" +
                "}\n" +
                "function recursiveBare(flag: boolean) {\n" +
                "  if (flag) { return recursiveBare(flag); }\n" +
                "  return;\n" +
                "}\n")),
        new DifferentialCase(
            "this-and-parameter-property",
            StrictConfig,
            MainFile(
                "function withThis(this: object, value: number): number { return value; }\n" +
                "function invalid(public value: number): number { return 1; }\n")),
        new DifferentialCase(
            "array-literal-return",
            StrictConfig,
            MainFile(
                "function f(): number { return [1]; }\n")),
        new DifferentialCase(
            "while-statement",
            StrictConfig,
            MainFile(
                "function f(): number { while (false) {} return 1; }")),
        new DifferentialCase(
            "conditional-return-type",
            StrictConfig,
            MainFile(
                "function f(): string extends string ? string : number { return \"x\"; }")),
    ];

    private static Dictionary<string, string> MainFile(string source) =>
        new(StringComparer.Ordinal)
        {
            ["src/main.ts"] = source,
        };

    private static Dictionary<string, string> GlobalArrayFile(string source) =>
        new(StringComparer.Ordinal)
        {
            ["src/globals.ts"] = "interface Array<T> { length: number; }\n",
            ["src/main.ts"] = source,
        };

    private static List<string> RunCSharp(OracleRequest request)
    {
        var lines = new List<string>();
        (CheckerProgram program, CheckerApi checker) = LoadProgram(request);
        if (string.Equals(request.Id, "array-return-type-global-array", StringComparison.Ordinal) &&
            (checker.GlobalArrayType is null ||
             ReferenceEquals(checker.GlobalArrayType, checker.EmptyGenericType) ||
             !string.Equals(checker.GlobalArrayType.Symbol()?.Name(), "Array", StringComparison.Ordinal)))
        {
            throw new InvalidDataException(
                "The global Array fixture did not initialize Checker.GlobalArrayType from bound declarations.");
        }

        SourceFile[] files = program.SourceFiles();
        EmitInt(lines, "fileCount", files.Length);
        int checkedFileIndex = 0;
        for (int index = 0; index < files.Length; index++)
        {
            SourceFile file = files[index];
            string normalizedPath = Normalize(file.FileName.AsString(), request.Root);
            if (!IsPrimaryFunctionFile(normalizedPath))
            {
                continue;
            }

            string prefix = "file." + checkedFileIndex.ToString(CultureInfo.InvariantCulture);
            Emit(lines, prefix + ".path", normalizedPath);
            Diagnostic[]? first = checker.CheckFunctionDeclarationsAndGetDiagnostics(file);
            EmitDiagnostics(lines, prefix + ".first", first, request.Root);
            Diagnostic[]? second = checker.CheckFunctionDeclarationsAndGetDiagnostics(file);
            EmitDiagnostics(lines, prefix + ".second", second, request.Root);
            EmitFunctions(lines, prefix, checker, file);
            checkedFileIndex++;
        }

        return lines;
    }

    private static void EmitFunctions(
        List<string> lines,
        string prefix,
        CheckerApi checker,
        SourceFile file)
    {
        Node[]? statements = file.Statements?.Nodes;
        int functionIndex = 0;
        if (statements is not null)
        {
            foreach (Node statement in statements)
            {
                if (statement.Kind != Kind.FunctionDeclaration)
                {
                    continue;
                }

                string item = prefix + ".function." + functionIndex.ToString(CultureInfo.InvariantCulture);
                EmitInt(lines, item + ".pos", statement.Pos());
                EmitInt(lines, item + ".end", statement.End());
                Signature signature = checker.GetSignatureFromDeclaration(statement);
                EmitInt(lines, item + ".signature.flags", unchecked((int)(uint)signature.Flags()));
                EmitInt(lines, item + ".signature.minArguments", signature.MinArgumentCount());
                Symbol[]? parameters = signature.Parameters();
                EmitInt(lines, item + ".signature.parameterCount", parameters?.Length ?? 0);
                if (parameters is not null)
                {
                    for (int index = 0; index < parameters.Length; index++)
                    {
                        EmitType(
                            lines,
                            item + ".parameter." + index.ToString(CultureInfo.InvariantCulture) + ".type",
                            checker,
                            checker.GetTypeOfSymbol(parameters[index]));
                    }
                }

                EmitType(
                    lines,
                    item + ".returnType",
                    checker,
                    checker.GetReturnTypeOfSignature(signature));

                var returns = new List<ReturnStatement>();
                CollectReturns(NodeAccessors.Body(statement), returns);
                EmitInt(lines, item + ".returnStatements.count", returns.Count);
                for (int index = 0; index < returns.Count; index++)
                {
                    string returnPrefix = item + ".returnStatement." +
                        index.ToString(CultureInfo.InvariantCulture);
                    Node? expression = returns[index].Expression;
                    EmitBool(lines, returnPrefix + ".expression.nil", expression is null);
                    if (expression is null)
                    {
                        continue;
                    }

                    CheckerType? cached = checker.TypeNodeLinks.TryGet(expression)?.ResolvedType;
                    EmitBool(lines, returnPrefix + ".cached.nil", cached is null);
                    EmitType(lines, returnPrefix + ".cached", checker, cached);
                }

                functionIndex++;
            }
        }

        EmitInt(lines, prefix + ".functionCount", functionIndex);
    }

    private static void CollectReturns(Node? node, List<ReturnStatement> result)
    {
        if (node is not Block block || block.Statements?.Nodes is not { } statements)
        {
            return;
        }

        foreach (Node statement in statements)
        {
            if (statement is ReturnStatement returnStatement)
            {
                result.Add(returnStatement);
            }
            else if (statement is Block nested)
            {
                CollectReturns(nested, result);
            }
        }
    }

    private static void EmitType(List<string> lines, string prefix, CheckerApi checker, CheckerType? type)
    {
        EmitBool(lines, prefix + ".nil", type is null);
        if (type is null)
        {
            return;
        }

        Emit(lines, prefix + ".text", checker.TypeToString(type));
        EmitInt(lines, prefix + ".flags", unchecked((int)(uint)type.Flags()));
        EmitInt(lines, prefix + ".objectFlags", unchecked((int)(uint)type.ObjectFlags()));
        EmitInt(lines, prefix + ".kind", (byte)type.Kind());
    }

    private static int VerifyBoundaries(string fixtureContainer)
    {
        (string Id, string Source, string ExpectedToken, string? Config)[] cases =
        [
            (
                "async-function",
                "async function f(): number { return 1; }",
                "async functions",
                null
            ),
            (
                "generator-function",
                "function* f(): number { return 1; }",
                "generator functions",
                null
            ),
            (
                "ambient-implementation",
                "declare function f(): number { return 1; }",
                "ambient function bodies",
                null
            ),
            (
                "binding-parameter",
                "function f({a}: {a: number}): number { return 1; }",
                "binding-pattern parameters",
                null
            ),
            (
                "function-var-statement",
                "function f(): number { var x: number = 1; return x; }",
                "var variable declarations",
                null
            ),
            (
                "parse-diagnostic",
                "function f(: number { return 1; }",
                "parse diagnostics",
                null
            ),
            (
                "top-level-return",
                "return 1;",
                "top-level KindReturnStatement",
                null
            ),
            (
                "top-level-function-expression",
                "const f = function (): number { return 1; };",
                "top-level KindVariableStatement",
                null
            ),
        ];

        foreach ((string id, string source, string expectedToken, string? config) in cases)
        {
            string projectRoot = CreateFixture(
                Path.Combine(fixtureContainer, "boundary-" + id),
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["tsconfig.json"] = config ?? StrictConfig,
                    ["src/main.ts"] = source,
                });
            var request = new OracleRequest(id, "tsconfig.json", projectRoot.Replace('\\', '/'));
            (CheckerProgram program, CheckerApi checker) = LoadProgram(request);
            SourceFile file = program.SourceFiles().Single();
            ExpectUnsupported(
                () => checker.CheckFunctionDeclarationsAndGetDiagnostics(file),
                expectedToken,
                id);
        }

        return cases.Length;
    }

    private static void VerifySourceCheckingIntegration(string fixtureContainer)
    {
        const string source =
            "export function exported(value: string): string { return value; }\n" +
            "export function optional(value: string, count?: number): string { return value; }\n" +
            "export function defaults(value: string, count: number = 1): string { return value; }\n" +
            "export function pick(value: string): string;\n" +
            "export function pick(value: number): number;\n" +
            "export function pick(value: string | number): string | number { return value; }\n" +
            "export declare function ambient(value: boolean): boolean;\n" +
            "export default function namedDefault(value: boolean): boolean { return value; }\n" +
            "export function localValue(): number {\n" +
            "  const value: number = 1;\n" +
            "  return value;\n" +
            "}\n" +
            "export function branch(flag: boolean): number {\n" +
            "  if (flag) { return 1; }\n" +
            "  return 2;\n" +
            "}\n" +
            "export function identity<T>(value: T): T { return value; }\n" +
            "export function constrained<T extends string>(value: T): T { return value; }\n" +
            "export function collect(prefix: string, ...values: number[]): number { return 0; }\n" +
            "export function word() {\n" +
            "  return \"hello\";\n" +
            "}\n" +
            "export function branches(flag: boolean) {\n" +
            "  if (flag) { return 1; }\n" +
            "  return \"fallback\";\n" +
            "}\n" +
            "export function recursive(flag: boolean) {\n" +
            "  if (flag) { return recursive(!flag); }\n" +
            "  return 0;\n" +
            "}\n" +
            "export function empty() {}\n";
        string projectRoot = CreateFixture(
            Path.Combine(fixtureContainer, "source-checking-integration"),
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["tsconfig.json"] = StrictConfig,
                ["src/main.ts"] = source,
            });
        var request = new OracleRequest(
            "source-checking-integration",
            "tsconfig.json",
            projectRoot.Replace('\\', '/'));
        (CheckerProgram program, CheckerApi checker) = LoadProgram(request);
        SourceFile file = program.SourceFiles().Single();
        Diagnostic[]? first = checker.CheckSourceFileAndGetDiagnostics(file);
        Diagnostic[]? second = checker.CheckSourceFileAndGetDiagnostics(file);
        if (first is not null || second is not null)
        {
            string firstText = first is null ? "<none>" : string.Join("; ", first.Select(static item => item.ToString()));
            throw new InvalidDataException(
                "SourceChecking integration produced unexpected diagnostics: " + firstText);
        }

        string untypedRoot = CreateFixture(
            Path.Combine(fixtureContainer, "source-checking-untyped-integration"),
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["tsconfig.json"] = StrictNoImplicitAnyConfig,
                ["src/main.ts"] =
                    "export function twice(value) { return value * 2; }\n" +
                    "export function restOnly(...values) { return 0; }\n",
            });
        var untypedRequest = new OracleRequest(
            "source-checking-untyped-integration",
            "tsconfig.json",
            untypedRoot.Replace('\\', '/'));
        (program, checker) = LoadProgram(untypedRequest);
        file = program.SourceFiles().Single();
        Diagnostic[]? untypedFirst = checker.CheckSourceFileAndGetDiagnostics(file);
        if (untypedFirst is not { Length: 2 } ||
            untypedFirst[0].Code() != 7006 ||
            untypedFirst[1].Code() != 7019)
        {
            throw new InvalidDataException(
                "SourceChecking integration did not report TS7006 and TS7019 for untyped parameters.");
        }
    }

    private static void ExpectUnsupported(Action action, string expectedToken, string id)
    {
        for (int attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                action();
            }
            catch (NotSupportedException exception) when (
                exception.Message.Contains(expectedToken, StringComparison.Ordinal))
            {
                continue;
            }
            catch (NotSupportedException exception)
            {
                throw new InvalidDataException(
                    $"Boundary '{id}' threw an unexpected NotSupportedException: {exception.Message}",
                    exception);
            }

            throw new InvalidDataException(
                $"Expected NotSupportedException containing '{expectedToken}' for boundary '{id}'.");
        }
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

    private static bool IsPrimaryFunctionFile(string normalizedPath) =>
        normalizedPath.EndsWith("/src/main.ts", StringComparison.OrdinalIgnoreCase);

    private static async Task<List<OracleResponse>> RunGoOracleAsync(
        string repositoryRoot,
        string upstreamInternal,
        string upstreamRoot,
        string temporaryDirectory,
        List<OracleRequest> requests)
    {
        string oracleMain = Path.Combine(repositoryRoot, "eng", "verify", "checkfunc", "oracle", "main.go");
        string oracleHook = Path.Combine(repositoryRoot, "eng", "verify", "checkfunc", "oracle_checker_hook.go");
        string oracleCompilerHook = Path.Combine(repositoryRoot, "eng", "verify", "checkfunc", "oracle_compiler_hook.go");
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
        string backingHook = Path.Combine(overlayDirectory, "oracle_checker_hook.go");
        string backingCompilerHook = Path.Combine(overlayDirectory, "oracle_compiler_hook.go");
        File.Copy(oracleHook, backingHook);
        File.Copy(oracleCompilerHook, backingCompilerHook);

        await File.WriteAllTextAsync(
            Path.Combine(goDirectory, "go.mod"),
            "module github.com/microsoft/TypeScript/tsc/checkfuncoracle\n\n" +
            "go 1.27\n\n" +
            "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
            $"replace github.com/microsoft/TypeScript/tsc => {upstreamRoot.Replace('\\', '/')}\n",
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        string virtualHook = Path.Combine(upstreamInternal, "checker", "zz_tscs_checkfunc_oracle.go")
            .Replace('\\', '/');
        string virtualCompilerHook = Path.Combine(upstreamInternal, "compiler", "zz_tscs_checkfunc_oracle.go")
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
                ["GOSUMDB"] = "off",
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
                throw new InvalidDataException(
                    $"Go oracle error in case '{actual.Id}': {actual.Error}");
            }

            int count = Math.Max(expected.Lines.Length, actual.Lines.Length);
            for (int index = 0; index < count; index++)
            {
                string? expectedLine = index < expected.Lines.Length ? expected.Lines[index] : null;
                string? actualLine = index < actual.Lines.Length ? actual.Lines[index] : null;
                if (!string.Equals(expectedLine, actualLine, StringComparison.Ordinal))
                {
                    throw new InvalidDataException(
                        $"Go oracle mismatch in case '{actual.Id}' at line " +
                        $"{(index + 1).ToString(CultureInfo.InvariantCulture)}.\n" +
                        $"C#: {expectedLine ?? "<missing>"}\nGo: {actualLine ?? "<missing>"}");
                }
            }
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
                    Directory.Exists(Path.Combine(directory.FullName, "eng", "verify", "checkfunc")))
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
            if (args[index] == "--upstream" && index + 1 < args.Length && explicitPath is null)
            {
                explicitPath = args[++index];
            }
            else
            {
                throw new ArgumentException(
                    $"Unknown or incomplete argument '{args[index]}'. Usage: --upstream <tsc/internal>");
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

        throw new DirectoryNotFoundException(
            "Upstream internal directory not found. Pass --upstream <tsc/internal>.");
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
