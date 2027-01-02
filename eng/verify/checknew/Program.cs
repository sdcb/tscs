// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: standalone differential verifier for NewExpression
// checking, cached signature resolution, return-type identity, construct-signature
// overloads, generic candidate inference/instantiation, and constructor argument
// diagnostics through the real Program and Go checker.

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

namespace CheckNewVerifier;

internal sealed record OracleRequest(string Id, string Config, string Root, int Occurrence);

internal sealed record OracleResponse(string Id, string Error, string[] Lines);

internal sealed record DifferentialCase(
    string Id,
    string Source,
    int Occurrence,
    int[] ExpectedCodes,
    bool Strict = true);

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

    private const string LooseConfig = """
        {
          "compilerOptions": {
            "noLib": true,
            "strict": false,
            "noImplicitAny": false,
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
                "tscs-checknew-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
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
                            ["tsconfig.json"] = item.Strict ? StrictConfig : LooseConfig,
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
                            $"C# new-expression case '{item.Id}' failed: {exception.Message}",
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
                int deferredChecks = VerifyDeferredNewExpressionEntry(fixtureContainer);
                Console.WriteLine(
                    $"PASS checknew: {cases.Length.ToString(CultureInfo.InvariantCulture)} " +
                    $"real-program Go differential cases " +
                    $"({csharpSnapshots.Sum(static snapshot => snapshot.Lines.Length).ToString(CultureInfo.InvariantCulture)} observations), " +
                    $"{boundaryChecks.ToString(CultureInfo.InvariantCulture)} explicit unsupported boundaries, " +
                    $"{deferredChecks.ToString(CultureInfo.InvariantCulture)} deferred-entry check.");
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
            "declare const Ctor: new (x: number) => string;\nnew Ctor(42);\n",
            0,
            []),
        new(
            "valid.zeroArgsParens",
            "declare const Ctor: new () => number;\nnew Ctor();\n",
            0,
            []),
        new(
            "valid.zeroArgsNoParens",
            "declare const Ctor: new () => number;\nnew Ctor;\n",
            0,
            []),
        new(
            "valid.optional",
            "declare const Ctor: new (x: string, y?: number) => boolean;\nnew Ctor(\"ok\");\n",
            0,
            []),
        new(
            "valid.anyParam",
            "declare const Ctor: new (x: any) => string;\nnew Ctor(true);\n",
            0,
            []),
        new(
            "valid.unknownParam",
            "declare const Ctor: new (x: unknown) => string;\nnew Ctor(1);\n",
            0,
            []),
        new(
            "valid.literalReturn",
            "declare const Ctor: new () => \"made\";\nnew Ctor();\n",
            0,
            []),
        new(
            "valid.parenthesizedCallee",
            "declare const Ctor: new (x: number) => string;\nnew (Ctor)(1);\n",
            0,
            []),
        new(
            "valid.voidReturn",
            "declare const Ctor: new () => void;\nnew Ctor();\n",
            0,
            []),
        new(
            "valid.unionReturn",
            "declare const Ctor: new () => \"yes\" | \"no\";\nnew Ctor();\n",
            0,
            []),
        new(
            "valid.fixedTupleRest",
            "declare const Ctor: new (...args: [string, number]) => boolean;\nnew Ctor(\"x\", 2);\n",
            0,
            []),
        new(
            "valid.propertyAccessTarget",
            "declare const holder: { Ctor: new (x: number) => string };\nnew holder.Ctor(1);\n",
            0,
            []),
        new(
            "valid.anyTarget",
            "declare const Ctor: any;\nnew Ctor(\"x\", 1);\n",
            0,
            []),
        new(
            "valid.anyTargetNoParens",
            "declare const Ctor: any;\nnew Ctor;\n",
            0,
            []),
        new(
            "mismatch.stringNumber",
            "declare const Ctor: new (x: number) => string;\nnew Ctor(\"bad\");\n",
            0,
            [2345]),
        new(
            "mismatch.numberString",
            "declare const Ctor: new (x: string) => string;\nnew Ctor(1);\n",
            0,
            [2345]),
        new(
            "mismatch.booleanString",
            "declare const Ctor: new (x: string) => boolean;\nnew Ctor(true);\n",
            0,
            [2345]),
        new(
            "mismatch.literalParam",
            "declare const Ctor: new (x: \"hello\") => number;\nnew Ctor(\"world\");\n",
            0,
            [2345]),
        new(
            "mismatch.secondArg",
            "declare const Ctor: new (a: string, b: number) => boolean;\nnew Ctor(\"ok\", \"bad\");\n",
            0,
            [2345]),
        new(
            "mismatch.unionParam",
            "declare const Ctor: new (x: string | number) => boolean;\nnew Ctor(true);\n",
            0,
            [2345]),
        new(
            "mismatch.utf8",
            "// 中文😀\ndeclare const 构造: new (x: number) => string;\nnew 构造(\"坏\");\n",
            0,
            [2345]),
        new(
            "mismatch.fixedTupleRest",
            "declare const Ctor: new (...args: [string, number]) => boolean;\nnew Ctor(\"x\", \"bad\");\n",
            0,
            [2345]),
        new(
            "mismatch.propertyAccessTarget",
            "declare const holder: { Ctor: new (x: number) => string };\nnew holder.Ctor(\"bad\");\n",
            0,
            [2345]),
        new(
            "arity.tooFew",
            "declare const Ctor: new (a: string, b: number) => boolean;\nnew Ctor(\"x\");\n",
            0,
            [2554, 6210]),
        new(
            "arity.tooFewNoParens",
            "declare const Ctor: new (x: number) => string;\nnew Ctor;\n",
            0,
            [2554, 6210]),
        new(
            "arity.tooMany",
            "declare const Ctor: new (x: string) => number;\nnew Ctor(\"x\", 2);\n",
            0,
            [2554]),
        new(
            "arity.optionalTooMany",
            "declare const Ctor: new (x: string, y?: number) => boolean;\nnew Ctor(\"x\", 2, 3);\n",
            0,
            [2554]),
        new(
            "arity.fixedTupleRestTooFew",
            "declare const Ctor: new (...args: [string, number]) => boolean;\nnew Ctor(\"x\");\n",
            0,
            [2554]),
        new(
            "arity.fixedTupleRestTooMany",
            "declare const Ctor: new (...args: [string, number]) => boolean;\nnew Ctor(\"x\", 2, true);\n",
            0,
            [2554]),
        new(
            "untyped.unresolved",
            "new Missing();\n",
            0,
            [2304]),
        new(
            "untyped.unresolvedArgument",
            "new Missing(other());\n",
            0,
            [2304, 2304]),
        new(
            "abstract.constructorType",
            "declare const Ctor: abstract new (x: number) => string;\nnew Ctor(1);\n",
            0,
            [2511]),
        new(
            "callTarget.strictVoid",
            "declare function f(x: number): void;\nnew f(1);\n",
            0,
            [7009]),
        new(
            "callTarget.strictMismatch",
            "declare function f(x: number): void;\nnew f(\"bad\");\n",
            0,
            [2345, 7009]),
        new(
            "callTarget.looseNonVoid",
            "declare function f(x: number): string;\nnew f(1);\n",
            0,
            [2350],
            Strict: false),
        new(
            "callTarget.looseMismatch",
            "declare function f(x: number): string;\nnew f(\"bad\");\n",
            0,
            [2345, 2350],
            Strict: false),
        new(
            "callTarget.looseVoid",
            "declare function f(x: number): void;\nnew f(1);\n",
            0,
            [],
            Strict: false),
        new(
            "callTarget.looseVoidThis",
            "declare function f(this: void, x: number): void;\nnew f(1);\n",
            0,
            [2679],
            Strict: false),
        new(
            "callOnly.looseNonVoid",
            "declare const F: { (x: number): string };\nnew F(1);\n",
            0,
            [2350],
            Strict: false),
        new(
            "callOnly.strictNonVoid",
            "declare const F: { (x: number): string };\nnew F(1);\n",
            0,
            [7009]),
        new(
            "nonconstructable.number",
            "declare const x: number;\nnew x();\n",
            0,
            [2351, 2761]),
        new(
            "nonconstructable.object",
            "declare const x: { value: number };\nnew x();\n",
            0,
            [2351, 2761]),
        new(
            "nonconstructable.primitiveUnion",
            "declare const x: number | string;\nnew x();\n",
            0,
            [2351, 2759]),
        new(
            "nonconstructable.propertyAccessTarget",
            "declare const holder: { value: number };\nnew holder.value();\n",
            0,
            [2351, 2761]),
        new(
            "nullable.validStripped",
            "declare const Ctor: (new (x: number) => string) | null;\nnew Ctor(1);\n",
            0,
            [18047]),
        new(
            "nullable.mismatch",
            "declare const Ctor: (new (x: number) => string) | null;\nnew Ctor(\"bad\");\n",
            0,
            [18047, 2345]),
        new(
            "overload.constructSuccess",
            "declare const Ctor: { new (x: string): \"str\"; new (x: number): \"num\" };\nnew Ctor(2);\n",
            0,
            []),
        new(
            "overload.constructMismatch",
            "declare const Ctor: { new (x: string): \"str\"; new (x: number): \"num\" };\nnew Ctor(true);\n",
            0,
            [2345, 2769, 2770, 2771]),
        new(
            "overload.callAndConstruct",
            "declare const Ctor: { new (x: number): \"new\"; (x: number): \"call\" };\nnew Ctor(1);\n",
            0,
            []),
        new(
            "overload.callImplementationElaboration",
            "declare function f(x: string): void;\ndeclare function f(x: number): void;\nfunction f(x: any): void {}\nnew f(true);\n",
            0,
            [2345, 2769, 2770, 2771, 2793, 7009]),
        new(
            "valid.classDeclaration",
            "class C {}\nnew C();\n",
            0,
            []),
        new(
            "valid.contextualFunctionArgument",
            "declare const Ctor: new (make: (x: number) => string) => boolean;\nnew Ctor(x => \"ok\");\n",
            0,
            []),
        new(
            "valid.genericWrapperExplicit",
            "class Wrapper<T> {\n  constructor(public value: T) {}\n}\nconst wrapped: Wrapper<number> = new Wrapper<number>(1);\n",
            0,
            []),
        new(
            "valid.genericWrapperInferred",
            "class Wrapper<T> {\n  constructor(public value: T) {}\n}\nnew Wrapper(1);\n",
            0,
            []),
        new(
            "invalid.genericWrapperExplicit",
            "class Wrapper<T> {\n  constructor(public value: T) {}\n}\nnew Wrapper<number>(\"bad\");\n",
            0,
            [2345]),
        new(
            "mismatch.genericWrapperArgument",
            "class Wrapper<T> {\n  constructor(public value: T) {}\n}\nnew Wrapper<string>(1);\n",
            0,
            [2345]),
        new(
            "valid.genericInferred",
            "declare const Ctor: new <T>(x: T) => T;\nnew Ctor(1);\n",
            0,
            []),
        new(
            "valid.genericExplicit",
            "declare const Ctor: new <T>(x: T) => T;\nnew Ctor<number>(1);\n",
            0,
            []),
        new(
            "mismatch.genericExplicitArgument",
            "declare const Ctor: new <T>(x: T) => T;\nnew Ctor<string>(1);\n",
            0,
            [2345]),
        new(
            "constraint.genericExplicitFailure",
            "declare const Ctor: new <T extends string>(x: T) => T;\nnew Ctor<number>(1);\n",
            0,
            [2344]),
        new(
            "constraint.genericExplicitSuccess",
            "declare const Ctor: new <T extends string>(x: T) => T;\nnew Ctor<\"a\">(\"a\");\n",
            0,
            []),
        new(
            "arity.genericExplicitTooFew",
            "declare const Ctor: new <T, U>(x: T, y: U) => T;\nnew Ctor<number>(1, \"x\");\n",
            0,
            [2558]),
        new(
            "valid.genericDefaultTypeArgument",
            "declare const Ctor: new <T = string>(x?: T) => T;\nnew Ctor();\n",
            0,
            []),
        new(
            "valid.genericContextualReturn",
            "declare const Ctor: new <T>() => T;\nconst value: string = new Ctor();\n",
            0,
            []),
        new(
            "valid.genericOverloadFirst",
            "declare const Ctor: { new <T>(x: T): T; new <T>(x: T, y: T): string };\nnew Ctor(1);\n",
            0,
            []),
        new(
            "valid.genericOverloadSecond",
            "declare const Ctor: { new <T>(x: T): T; new <T>(x: T, y: T): string };\nnew Ctor(1, 2);\n",
            0,
            []),
        new(
            "constraint.genericOverloadFailure",
            "declare const Ctor: { new <T extends string>(x: T): T; new <T extends number>(x: T): T };\nnew Ctor<boolean>(true);\n",
            0,
            [2344]),
        new(
            "arity.genericOverloadFailureInference",
            "declare const Ctor: { new <T>(x: T): T; new <T>(x: T, y: T): T };\nnew Ctor(1, \"x\", true);\n",
            0,
            [2554]),
        new(
            "genericCallTarget.strict",
            "declare function f<T>(x: T): T;\nnew f(1);\n",
            0,
            [7009]),
        new(
            "genericCallTarget.loose",
            "declare function f<T>(x: T): T;\nnew f(1);\n",
            0,
            [2350],
            Strict: false),
        new(
            "untyped.typeArguments",
            "declare const Ctor: any;\nnew Ctor<number>();\n",
            0,
            [2347]),
    ];

    private static string[] RunCSharp(OracleRequest request)
    {
        var lines = new List<string>();
        (CheckerProgram program, CheckerApi checker) = LoadProgram(request);
        SourceFile file = program.SourceFiles().Single();
        Node[] expressions = CollectNewExpressions(file.AsNode());
        if (request.Occurrence < 0 || request.Occurrence >= expressions.Length)
        {
            throw new InvalidDataException(
                $"New-expression occurrence {request.Occurrence.ToString(CultureInfo.InvariantCulture)} is out of range for case '{request.Id}'.");
        }

        Node target = expressions[request.Occurrence];
        CheckerType firstType = checker.CheckExpression(target);
        CheckerType secondType = checker.CheckExpression(target);
        Signature resolved = checker.GetResolvedNewExpressionSignature(target, null, CheckMode.Normal);
        Signature resolvedAgain = checker.GetResolvedNewExpressionSignature(target, null, CheckMode.Normal);
        Signature? cached = checker.SignatureLinks.TryGet(target)?.ResolvedSignature;
        var candidateOutput = new List<Signature>();
        Signature candidateResolved = checker.GetResolvedNewExpressionSignature(
            target,
            candidateOutput,
            CheckMode.Normal);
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
        EmitInt(lines, "new.pos", target.Pos());
        EmitInt(lines, "new.end", target.End());
        EmitDiagnostics(lines, "diagnostics", checker.Diagnostics.GetDiagnosticsForFile(file), request.Root);
        return [.. lines];
    }

    private static Node[] CollectNewExpressions(Node root)
    {
        var expressions = new List<Node>();
        _ = root.ForEachChild(child =>
        {
            CollectNewExpressionsInto(child, expressions);
            return false;
        });
        return [.. expressions];
    }

    private static void CollectNewExpressionsInto(Node node, List<Node> expressions)
    {
        if (node.Kind == Kind.NewExpression)
        {
            expressions.Add(node);
        }

        _ = node.ForEachChild(child =>
        {
            CollectNewExpressionsInto(child, expressions);
            return false;
        });
    }

    private static void VerifyExpectations(DifferentialCase item, string[] lines)
    {
        int[] actualCodes = lines
            .Select(static line => line.Split('\t', 2))
            .Where(static parts => parts.Length == 2 && parts[0].StartsWith("diagnostics.", StringComparison.Ordinal))
            .Where(static parts => parts[0].EndsWith(".code", StringComparison.Ordinal))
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
    }

    private static int VerifyExplicitBoundaries(string fixtureContainer)
    {
        (string Id, string Source, string ExpectedToken, bool Strict)[] cases =
        [
            (
                "spread-argument",
                "declare const Ctor: new (x: number) => number;\nnew Ctor(...[1]);\n",
                "Spread arguments",
                true),
            (
                "array-rest-dependency",
                "declare const Ctor: new (x: string, ...rest: number[]) => number;\nnew Ctor(\"x\", 1);\n",
                "rest",
                true),
            (
                "mixed-union-signatures",
                "declare const x: (new (x: number) => string) | number;\nnew x(1);\n",
                "union signature merging",
                true),
        ];

        int verified = 0;
        foreach ((string id, string source, string expectedToken, bool strict) in cases)
        {
            string projectRoot = CreateFixture(
                Path.Combine(fixtureContainer, "boundary-" + id),
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["tsconfig.json"] = strict ? StrictConfig : LooseConfig,
                    ["src/main.ts"] = source,
                });
            var request = new OracleRequest(id, "tsconfig.json", projectRoot.Replace('\\', '/'), 0);
            try
            {
                _ = RunCSharp(request);
            }
            catch (NotSupportedException exception) when (
                exception.Message.Contains(expectedToken, StringComparison.OrdinalIgnoreCase))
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

    private static int VerifyDeferredNewExpressionEntry(string fixtureContainer)
    {
        string projectRoot = CreateFixture(
            Path.Combine(fixtureContainer, "deferred-new-expression"),
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["tsconfig.json"] = StrictConfig,
                ["src/main.ts"] =
                    "declare const Ctor: new (x: number) => string;\nnew Ctor(\"bad\");\n",
            });
        var request = new OracleRequest(
            "deferred-new-expression",
            "tsconfig.json",
            projectRoot.Replace('\\', '/'),
            0);
        (CheckerProgram program, CheckerApi checker) = LoadProgram(request);
        SourceFile file = program.SourceFiles().Single();
        Node[] expressions = CollectNewExpressions(file.AsNode());
        if (expressions.Length != 1)
        {
            throw new InvalidDataException(
                $"Deferred-entry fixture expected one new expression, got {expressions.Length.ToString(CultureInfo.InvariantCulture)}.");
        }

        _ = checker.CheckExpression(expressions[0]);
        int beforeSourceCheck = checker.Diagnostics.GetDiagnosticsForFile(file)?.Length ?? 0;
        checker.CheckSourceFile(file, checkUnused: false);
        int afterSourceCheck = checker.Diagnostics.GetDiagnosticsForFile(file)?.Length ?? 0;
        if (beforeSourceCheck == 0 || beforeSourceCheck != afterSourceCheck)
        {
            throw new InvalidDataException(
                $"Deferred new-expression source check changed diagnostic count from " +
                $"{beforeSourceCheck.ToString(CultureInfo.InvariantCulture)} to " +
                $"{afterSourceCheck.ToString(CultureInfo.InvariantCulture)}.");
        }

        return 1;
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
        string oracleMain = Path.Combine(repositoryRoot, "eng", "verify", "checknew", "oracle", "main.go");
        string oracleHook = Path.Combine(repositoryRoot, "eng", "verify", "checknew", "oracle_hook.go");
        string oracleCompilerHook = Path.Combine(repositoryRoot, "eng", "verify", "checknew", "oracle_compiler_hook.go");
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
            "module github.com/microsoft/TypeScript/tsc/checkneworacle\n\n" +
            "go 1.27\n\n" +
            "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
            $"replace github.com/microsoft/TypeScript/tsc => {upstreamRoot.Replace('\\', '/')}\n",
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        string virtualHook = Path.Combine(upstreamInternal, "checker", "zz_tscs_checknew_oracle.go")
            .Replace('\\', '/');
        string virtualCompilerHook = Path.Combine(upstreamInternal, "compiler", "zz_tscs_checknew_oracle.go")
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
                    Directory.Exists(Path.Combine(directory.FullName, "eng", "verify", "checknew")))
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
                    $"Unknown or incomplete argument '{args[index]}'. Usage: CheckNewVerifier [--upstream <tsc/internal>]");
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
