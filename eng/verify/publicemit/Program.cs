// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/compiler/program.go (Program.Emit).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: independent verifier for the public SourceEmitter
// facade, including real Go Program.Emit success and parse-error boundaries.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Public.Emit;

namespace PublicEmitVerifier;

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
        try
        {
            string repositoryRoot = FindRepositoryRoot();
            string? requestedUpstream = ParseUpstreamArgument(args);
            string internalRoot = ResolveUpstreamDirectory(repositoryRoot, requestedUpstream);
            string temporaryDirectory = PrepareOracleModule(repositoryRoot, internalRoot);

            IReadOnlyList<SuccessCase> successCases = BuildSuccessCases();
            IReadOnlyList<ParseErrorCase> errorCases = BuildParseErrorCases();
            var localSuccesses = new List<LocalOutcome>(successCases.Count);
            var localErrors = new List<LocalOutcome>(errorCases.Count);
            var requests = new List<OracleRequest>(successCases.Count + errorCases.Count + 1);

            foreach (SuccessCase successCase in successCases)
            {
                localSuccesses.Add(RunPublic(successCase.Text, successCase.FileName, successCase.Options));
                requests.Add(ToOracleRequest(successCase, noEmitOnError: false));
            }

            foreach (ParseErrorCase errorCase in errorCases)
            {
                localErrors.Add(RunPublic(errorCase.Text, errorCase.FileName, default));
                requests.Add(ToOracleRequest(errorCase, noEmitOnError: true));
            }

            // Upstream Program.Emit normally emits despite parse errors. The public
            // facade deliberately takes the NoEmitOnError boundary, so verify both.
            requests.Add(ToOracleRequest(errorCases[0], noEmitOnError: false));

            IReadOnlyList<OracleResult> oracleResults = RunOracle(temporaryDirectory, requests);
            int totalBytes = 0;
            int emittedFiles = 0;
            for (int index = 0; index < successCases.Count; index++)
            {
                totalBytes += CompareSuccess(successCases[index], localSuccesses[index], oracleResults[index]);
                if (localSuccesses[index].Outcome == SourceEmitOutcome.Emitted)
                {
                    emittedFiles++;
                }
            }

            int diagnosticCount = 0;
            int errorResultStart = successCases.Count;
            for (int index = 0; index < errorCases.Count; index++)
            {
                diagnosticCount += CompareParseError(
                    errorCases[index],
                    localErrors[index],
                    oracleResults[errorResultStart + index]);
            }

            OracleResult defaultParseErrorEmit = oracleResults[^1];
            Require(!defaultParseErrorEmit.Skipped,
                "Go Program.Emit with default options unexpectedly skipped a parse-error file.");
            Require(defaultParseErrorEmit.Files.Count == 1,
                "Go Program.Emit with default options unexpectedly wrote no parse-error output.");

            int unsupportedChecks = RunUnsupportedChecks();
            int contractChecks = RunArgumentContractChecks(repositoryRoot);

            Console.WriteLine(
                $"PASS {successCases.Count} real Go Program.Emit result differentials " +
                $"({emittedFiles} emitted files, {successCases.Count - emittedFiles} filtered no-output, {totalBytes} bytes), " +
                $"{errorCases.Count} NoEmitOnError parse-error boundaries ({diagnosticCount} UTF-8 diagnostics), " +
                $"{unsupportedChecks} explicit unsupported-path checks, and {contractChecks} API contract checks.");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static IReadOnlyList<SuccessCase> BuildSuccessCases()
    {
        const string erasedTypesAndUnicode = """
            type Maybe<T> = T | null;
            interface User {
              readonly id: number;
              name?: string;
            }
            function greet(user: User, suffix: string = "!"): string {
              return `Hello ${user.name ?? "guest"}${suffix}`;
            }
            const 答案: number = (42 as number) satisfies number;
            console.log(greet({ id: 1, name: "你好🌍" }), 答案);
            """;

        const string modernRuntime = """
            interface Boxed<T> { value: T; }
            async function load<T extends Boxed<number>>(input: T, scale: number = 2): Promise<number> {
              const { value }: Boxed<number> = input;
              const items = [value, value * scale] as const;
              return await Promise.resolve(items?.[1] ?? 0);
            }
            console.log(load({ value: 3 }));
            """;

        const string comments = """
            /* remove me */
            interface Hidden {
              // Member comment is erased with the interface.
              value: number;
            }
            // Keep code, remove this comment.
            const 文本: string = "你好🌍"; // trailing comment
            console.log(文本);
            """;

        const string prologue = """
            "use client";
            const value: number = 1;
            console.log(value);
            """;

        const string sideEffectTypeAndStar = """
            import "./side-effect";
            import type { Foo } from "./types";
            export type { Foo } from "./types";
            export * from "./all";
            export * as grouped from "./grouped";
            export const value: number = 1;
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

        const string importMetaDynamic = """
            export const url: string = import.meta.url;
            export async function load(): Promise<string> {
              const module = await import("./dynamic");
              return module.default ?? url;
            }
            """;

        const string preservedModuleVerbatim = """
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

        const string runtimeEnumVerbatim = """
            export enum Direction {
              Up,
              Down = 10,
              Left = Down + 2,
            }
            export const enum Edge { A = 3, B = A + 1 }
            export const value: number = Direction.Left + Edge.B;
            """;

        const string runtimeNamespaceVerbatim = """
            namespace Runtime.Nested {
              export const value: number = 1;
              export function read(): number { return value; }
              export enum State { Ready, Done }
            }
            console.log(Runtime.Nested.read(), Runtime.Nested.State.Done);
            """;

        const string runtimeParameterPropertyVerbatim = """
            class Base { constructor(public base: number) {} }
            class Child extends Base {
              constructor(public value: number, private readonly scale = 2) {
                super(value * scale);
              }
            }
            new Child(3);
            """;

        return
        [
            new SuccessCase("erased-types-unicode", "/src/erased.ts", erasedTypesAndUnicode, default),
            new SuccessCase("modern-esnext-runtime", "/src/modern.ts", modernRuntime, default),
            new SuccessCase(
                "comments-crlf-remove-bom",
                "/src/comments.ts",
                comments,
                new SourceEmitOptions(NewLineKind.CRLF, removeComments: true, emitBOM: true)),
            new SuccessCase(
                "prologue-bom-lf",
                "/src/prologue.ts",
                prologue,
                new SourceEmitOptions(NewLineKind.LF, emitBOM: true)),
            new SuccessCase(
                "semantic-error-not-checked",
                "/src/no-typecheck.ts",
                "const answer: string = 42;\nconsole.log(answer);\n",
                default),
            new SuccessCase(
                "type-only-source",
                "/src/types.ts",
                "type Only = { value: string };\ninterface Shape { value: string }\n",
                default),
            new SuccessCase(
                "ordinary-empty-file",
                "/src/ordinary-empty.ts",
                string.Empty,
                default,
                SourceEmitOutcome.Emitted),
            new SuccessCase(
                "export-module",
                "/src/export.ts",
                "export const value: number = 1;\n",
                default),
            new SuccessCase("module-side-effect-type-star", "/src/module-mix.ts", sideEffectTypeAndStar, default),
            new SuccessCase("module-type-only-synthetic-export", "/src/module-types.ts", typeOnlyModule, default),
            new SuccessCase("module-import-meta-dynamic", "/src/meta.ts", importMetaDynamic, default),
            new SuccessCase("module-mts-forced", "/src/native.mts", "const native: number = 1;\n", default),
            new SuccessCase(
                "module-empty-export-order-nonverbatim",
                "/src/empty-export-order.ts",
                "export {};\nconst ordered: number = 1;\n",
                default),
            new SuccessCase(
                "module-preserved-imports-verbatim",
                "/src/main.ts",
                preservedModuleVerbatim,
                new SourceEmitOptions(verbatimModuleSyntax: true)),
            new SuccessCase(
                "module-value-import-verbatim",
                "/src/value-import.ts",
                "import { value } from \"./other\";\nconst result: number = value;\n",
                new SourceEmitOptions(verbatimModuleSyntax: true)),
            new SuccessCase(
                "runtime-enum-verbatim",
                "/src/runtime-enum.ts",
                runtimeEnumVerbatim,
                new SourceEmitOptions(verbatimModuleSyntax: true)),
            new SuccessCase(
                "runtime-namespace-verbatim",
                "/src/runtime-namespace.ts",
                runtimeNamespaceVerbatim,
                new SourceEmitOptions(verbatimModuleSyntax: true)),
            new SuccessCase(
                "runtime-parameter-property-verbatim",
                "/src/runtime-parameter.ts",
                runtimeParameterPropertyVerbatim,
                new SourceEmitOptions(verbatimModuleSyntax: true)),
            new SuccessCase(
                "declaration-ts-filtered",
                "/src/ambient.d.ts",
                "declare const value: number;\n",
                default,
                SourceEmitOutcome.NoOutput),
            new SuccessCase(
                "declaration-mts-filtered",
                "/src/ambient.d.mts",
                "declare const value: number;\n",
                default,
                SourceEmitOutcome.NoOutput),
        ];
    }

    private static IReadOnlyList<ParseErrorCase> BuildParseErrorCases()
    {
        return
        [
            new ParseErrorCase(
                "parse-error-utf8-offset",
                "/src/parse-utf8.ts",
                "const 名称: string = \"值\";\nconst broken: number = ;\nconsole.log(broken);\n",
                ExpectedCode: 1109,
                ExpectedRange: (53, 54)),
            new ParseErrorCase(
                "unterminated-string-to-eof",
                "/src/unterminated.ts",
                "const 前缀 = \"你好\";\nconst broken = \"unterminated 文本;\n",
                ExpectedCode: 1002,
                ExpectedRange: (61, 61)),
            new ParseErrorCase(
                "error-declaration",
                "/src/broken.d.ts",
                "declare const 名称: string = ;\n",
                ExpectedCode: 1109,
                ExpectedRange: (31, 32)),
        ];
    }

    private static LocalOutcome RunPublic(string text, string fileName, SourceEmitOptions options)
    {
        SourceEmitResult result = SourceEmitter.EmitSourceFile(text, fileName, options);
        return new LocalOutcome(
            result.Outcome,
            result.Succeeded,
            result.JavaScript,
            result.OutputFileName,
            result.Diagnostics);
    }

    private static OracleRequest ToOracleRequest(SuccessCase successCase, bool noEmitOnError)
    {
        return new OracleRequest
        {
            FileName = successCase.FileName,
            Text = successCase.Text,
            NewLine = (int)successCase.Options.NewLine,
            RemoveComments = successCase.Options.RemoveComments,
            EmitBOM = successCase.Options.EmitBOM,
            VerbatimModuleSyntax = successCase.Options.VerbatimModuleSyntax,
            NoEmitOnError = noEmitOnError,
        };
    }

    private static OracleRequest ToOracleRequest(ParseErrorCase errorCase, bool noEmitOnError)
    {
        return new OracleRequest
        {
            FileName = errorCase.FileName,
            Text = errorCase.Text,
            NoEmitOnError = noEmitOnError,
        };
    }

    private static int CompareSuccess(
        SuccessCase successCase,
        LocalOutcome local,
        OracleResult oracle)
    {
        Require(local.Outcome == successCase.ExpectedOutcome,
            $"Outcome mismatch for {successCase.Name}: local={local.Outcome}, expected={successCase.ExpectedOutcome}.");
        bool emits = successCase.ExpectedOutcome == SourceEmitOutcome.Emitted;
        Require(local.Succeeded == emits,
            $"Succeeded contract mismatch for {successCase.Name}: Succeeded={local.Succeeded}, outcome={local.Outcome}.");
        Require(local.Diagnostics.Count == 0, $"Success case {successCase.Name} returned diagnostics.");
        Require(!oracle.Skipped, $"Go unexpectedly skipped success case {successCase.Name}.");
        Require(oracle.Diagnostics.Count == 0,
            $"Go unexpectedly reported diagnostics for success case {successCase.Name}.");
        int localOutputCount = emits ? 1 : 0;
        if (emits)
        {
            Require(local.JavaScript is not null && local.OutputFileName is not null,
                $"Emitted case {successCase.Name} did not expose both JavaScript and OutputFileName.");
        }
        else
        {
            Require(local.JavaScript is null && local.OutputFileName is null,
                $"Filtered no-output case {successCase.Name} exposed an output value or file name.");
        }

        Require(localOutputCount == oracle.Files.Count,
            $"Output file count mismatch for {successCase.Name}: local={localOutputCount}, go={oracle.Files.Count}.");
        Require(localOutputCount == oracle.EmittedFiles.Count,
            $"Go EmittedFiles count mismatch for {successCase.Name}: goFiles={oracle.Files.Count}, " +
            $"goEmittedFiles={oracle.EmittedFiles.Count}.");

        int totalBytes = 0;
        for (int index = 0; index < oracle.Files.Count; index++)
        {
            OracleOutput oracleFile = oracle.Files[index];
            Require(string.Equals(local.OutputFileName, oracleFile.Name, StringComparison.Ordinal),
                $"Output path mismatch for {successCase.Name}: local='{local.OutputFileName}', go='{oracleFile.Name}'.");
            Require(string.Equals(oracle.EmittedFiles[index], oracleFile.Name, StringComparison.Ordinal),
                $"Go emitted-file path mismatch for {successCase.Name}: callback='{oracleFile.Name}', " +
                $"result='{oracle.EmittedFiles[index]}'.");

            byte[] localBytes = Encoding.UTF8.GetBytes(local.JavaScript!);
            byte[] oracleBytes = Convert.FromHexString(oracleFile.TextHex);
            if (!localBytes.AsSpan().SequenceEqual(oracleBytes))
            {
                throw new InvalidOperationException(
                    BuildByteMismatch($"{successCase.Name} '{oracleFile.Name}'", localBytes, oracleBytes));
            }

            totalBytes += oracleBytes.Length;
        }

        return totalBytes;
    }

    private static int CompareParseError(
        ParseErrorCase errorCase,
        LocalOutcome local,
        OracleResult oracle)
    {
        Require(local.Outcome == SourceEmitOutcome.Failed,
            $"Parse-error case {errorCase.Name} had outcome {local.Outcome} instead of Failed.");
        Require(!local.Succeeded, $"Parse-error case {errorCase.Name} unexpectedly succeeded.");
        Require(local.JavaScript is null, $"Parse-error case {errorCase.Name} returned JavaScript output.");
        Require(local.OutputFileName is null, $"Parse-error case {errorCase.Name} returned an output file name.");
        Require(local.Diagnostics.Count > 0, $"Parse-error case {errorCase.Name} returned no diagnostics.");
        Require(oracle.Skipped, $"Go NoEmitOnError did not skip parse-error case {errorCase.Name}.");
        Require(oracle.Files.Count == 0 && oracle.EmittedFiles.Count == 0,
            $"Go NoEmitOnError emitted output for parse-error case {errorCase.Name}.");
        Require(local.Diagnostics.Count == oracle.Diagnostics.Count,
            $"Diagnostic count mismatch for {errorCase.Name}: local={local.Diagnostics.Count}, go={oracle.Diagnostics.Count}.");

        int utf8Length = Encoding.UTF8.GetByteCount(errorCase.Text);
        for (int index = 0; index < local.Diagnostics.Count; index++)
        {
            SourceEmitDiagnostic localDiagnostic = local.Diagnostics[index];
            OracleDiagnostic oracleDiagnostic = oracle.Diagnostics[index];
            Require(localDiagnostic.Code == oracleDiagnostic.Code,
                $"Diagnostic code mismatch for {errorCase.Name} at index {index}.");
            Require((int)localDiagnostic.Category == oracleDiagnostic.Category,
                $"Diagnostic category mismatch for {errorCase.Name} at index {index}.");
            Require(localDiagnostic.Range.Pos == oracleDiagnostic.Pos &&
                localDiagnostic.Range.End == oracleDiagnostic.End,
                $"UTF-8 diagnostic range mismatch for {errorCase.Name} at index {index}: " +
                $"local=[{localDiagnostic.Range.Pos},{localDiagnostic.Range.End}), " +
                $"go=[{oracleDiagnostic.Pos},{oracleDiagnostic.End}).");
            Require(localDiagnostic.Range.Pos >= 0 &&
                localDiagnostic.Range.Pos <= localDiagnostic.Range.End &&
                localDiagnostic.Range.End <= utf8Length,
                $"Diagnostic range is not a valid half-open UTF-8 span for {errorCase.Name} at index {index}.");
            Require(string.Equals(localDiagnostic.Message, oracleDiagnostic.Message, StringComparison.Ordinal),
                $"Diagnostic message mismatch for {errorCase.Name} at index {index}.");
            Require(localDiagnostic.Category == Category.Error,
                $"Parse diagnostic for {errorCase.Name} was not an error.");
            if (index == 0)
            {
                Require(localDiagnostic.Code == errorCase.ExpectedCode,
                    $"Unexpected first parse diagnostic code for {errorCase.Name}: {localDiagnostic.Code}.");
                Require(localDiagnostic.Range.Pos == errorCase.ExpectedRange.Pos &&
                    localDiagnostic.Range.End == errorCase.ExpectedRange.End,
                    $"First parse diagnostic for {errorCase.Name} missed the expected UTF-8 byte range " +
                    $"[{errorCase.ExpectedRange.Pos},{errorCase.ExpectedRange.End}).");
            }
        }

        return local.Diagnostics.Count;
    }

    private static string BuildByteMismatch(string caseName, byte[] localBytes, byte[] oracleBytes)
    {
        int common = Math.Min(localBytes.Length, oracleBytes.Length);
        int offset = 0;
        while (offset < common && localBytes[offset] == oracleBytes[offset])
        {
            offset++;
        }

        static string Escape(string text)
        {
            return text.Replace("\\", "\\\\", StringComparison.Ordinal)
                .Replace("\r", "\\r", StringComparison.Ordinal)
                .Replace("\n", "\\n", StringComparison.Ordinal)
                .Replace("\t", "\\t", StringComparison.Ordinal);
        }

        return
            $"UTF-8 byte mismatch for {caseName} at byte {offset} " +
            $"(local length {localBytes.Length}, go length {oracleBytes.Length}).\n" +
            $"local: {Escape(Encoding.UTF8.GetString(localBytes))}\n" +
            $"go:    {Escape(Encoding.UTF8.GetString(oracleBytes))}";
    }

    private static int RunUnsupportedChecks()
    {
        List<(string Name, string FileName, string Text, string ExpectedMessage)> cases =
        [
            (
                "enum-nonverbatim",
                "/src/enum.ts",
                "enum Color { Red, Blue }\nconst color: Color = Color.Red;\n",
                "enum runtime transform"),
            (
                "namespace-nonverbatim",
                "/src/namespace.ts",
                "namespace Runtime { export const value: number = 1; }\n",
                "namespace runtime transform"),
            (
                "parameter-property-nonverbatim",
                "/src/parameter.ts",
                "class C { constructor(public value: number) {} }\n",
                "Parameter properties"),
            (
                "decorator",
                "/src/decorator.ts",
                "@sealed\nclass C {}\n",
                "decorator"),
            (
                "import-module",
                "/src/import.ts",
                "import { value } from \"./other\";\nconst result: number = value;\n",
                "checker reference data"),
            (
                "default-import-nonverbatim",
                "/src/default-import.ts",
                "import value from \"./other\";\n",
                "checker reference data"),
            (
                "namespace-import-nonverbatim",
                "/src/namespace-import.ts",
                "import * as ns from \"./other\";\n",
                "checker reference data"),
            (
                "mixed-import-nonverbatim",
                "/src/mixed-import.ts",
                "import { type Foo, value } from \"./other\";\n",
                "checker reference data"),
            (
                "value-reexport-nonverbatim",
                "/src/reexport.ts",
                "export { value } from \"./other\";\n",
                "checker reference data"),
            (
                "mixed-reexport-nonverbatim",
                "/src/mixed-reexport.ts",
                "export { type Foo, value } from \"./other\";\n",
                "checker reference data"),
            (
                "local-value-export-nonverbatim",
                "/src/local-value-export.ts",
                "const value: number = 1;\nexport { value };\n",
                "checker reference data"),
            (
                "export-default-expression-nonverbatim",
                "/src/default-expression.ts",
                "const value: number = 1;\nexport default value;\n",
                "checker reference data"),
            (
                "export-equals-nonverbatim",
                "/src/export-equals.ts",
                "const value: number = 1;\nexport = value;\n",
                "checker reference data"),
            (
                "import-equals-nonverbatim",
                "/src/import-equals.ts",
                "import fs = require(\"fs\");\n",
                "checker reference data"),
            (
                "using",
                "/src/using.ts",
                "using resource: Disposable = make();\n",
                "using declarations"),
            (
                "auto-accessor",
                "/src/accessor.ts",
                "class C { accessor value: number = 1; }\n",
                "Auto-accessor"),
            (
                "tsx-extension",
                "/src/view.tsx",
                "const view = <div />;\n",
                ".ts and .mts"),
            (
                "cts-extension",
                "/src/module.cts",
                "const value: number = 1;\n",
                ".ts and .mts"),
            (
                "javascript-extension",
                "/src/plain.js",
                "const value = 1;\n",
                ".ts and .mts"),
        ];

        foreach ((string name, string fileName, string text, string expectedMessage) in cases)
        {
            NotSupportedException exception = ExpectException<NotSupportedException>(
                () => _ = SourceEmitter.EmitSourceFile(text, fileName),
                $"unsupported-{name}");
            Require(exception.Message.Contains(expectedMessage, StringComparison.OrdinalIgnoreCase),
                $"Unsupported case {name} did not mention '{expectedMessage}': {exception.Message}");
        }

        return cases.Count;
    }

    private static int RunArgumentContractChecks(string repositoryRoot)
    {
        int checks = 0;

        ExpectException<ArgumentNullException>(
            () => _ = SourceEmitter.EmitSourceFile(null!, "/src/main.ts"),
            "null-source");
        checks++;

        ExpectException<ArgumentNullException>(
            () => _ = SourceEmitter.EmitSourceFile("const value = 1;", null!),
            "null-file-name");
        checks++;

        ExpectException<InvalidOperationException>(
            () => _ = SourceEmitter.EmitSourceFile("const value = 1;", "src/main.ts"),
            "non-rooted-path");
        checks++;

        ExpectException<ArgumentOutOfRangeException>(
            () => _ = SourceEmitter.EmitSourceFile(
                "const value = 1;",
                "/src/options.ts",
                new SourceEmitOptions((NewLineKind)123)),
            "invalid-newline");
        checks++;

        string noWriteRoot = Path.Combine(
            repositoryRoot,
            ".scratch",
            "verify",
            "publicemit-nowrite-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        string sourcePath = Path.Combine(noWriteRoot, "main.ts");
        string normalizedSourcePath = sourcePath.Replace('\\', '/');
        string outputPath = Path.ChangeExtension(sourcePath, ".js");
        string normalizedOutputPath = outputPath.Replace('\\', '/');
        Require(!Directory.Exists(noWriteRoot) && !File.Exists(outputPath),
            "No-write verification directory unexpectedly existed before emit.");

        SourceEmitResult success = SourceEmitter.EmitSourceFile(
            "const 值: number = 1;\nconsole.log(值);\n",
            normalizedSourcePath);
        Require(success.Outcome == SourceEmitOutcome.Emitted && success.Succeeded &&
            success.JavaScript is not null && success.OutputFileName == normalizedOutputPath &&
            success.Diagnostics.Count == 0,
            "No-write success case did not return complete in-memory output.");
        Require(!Directory.Exists(noWriteRoot) && !File.Exists(outputPath),
            "SourceEmitter wrote to disk on a successful emit.");
        checks++;

        string mtsSourcePath = Path.Combine(noWriteRoot, "module.mts");
        string normalizedMtsSourcePath = mtsSourcePath.Replace('\\', '/');
        string mtsOutputPath = Path.ChangeExtension(mtsSourcePath, ".mjs");
        string normalizedMtsOutputPath = mtsOutputPath.Replace('\\', '/');
        SourceEmitResult mtsSuccess = SourceEmitter.EmitSourceFile(
            "const native: number = 1;\n",
            normalizedMtsSourcePath);
        Require(mtsSuccess.Outcome == SourceEmitOutcome.Emitted && mtsSuccess.Succeeded &&
            mtsSuccess.JavaScript is not null && mtsSuccess.OutputFileName == normalizedMtsOutputPath &&
            mtsSuccess.JavaScript.Contains("export {};", StringComparison.Ordinal),
            ".mts emit did not retain its forced-module output.");
        Require(!Directory.Exists(noWriteRoot) && !File.Exists(mtsOutputPath),
            "SourceEmitter wrote a .mjs output to disk for a .mts input.");
        checks++;

        SourceEmitResult failure = SourceEmitter.EmitSourceFile(
            "const 值: number = ;\n",
            normalizedSourcePath);
        Require(failure.Outcome == SourceEmitOutcome.Failed && !failure.Succeeded &&
            failure.JavaScript is null && failure.OutputFileName is null && failure.Diagnostics.Count > 0,
            "No-write parse-error case did not fail without output.");
        Require(failure.Diagnostics is ICollection<SourceEmitDiagnostic> { IsReadOnly: true },
            "Parse diagnostic snapshot is not exposed as read-only.");
        Require(!Directory.Exists(noWriteRoot) && !File.Exists(outputPath),
            "SourceEmitter wrote to disk on a failed emit.");
        checks++;

        string emptySourcePath = Path.Combine(noWriteRoot, "ordinary-empty.ts");
        string normalizedEmptySourcePath = emptySourcePath.Replace('\\', '/');
        string normalizedEmptyOutputPath = Path.ChangeExtension(emptySourcePath, ".js").Replace('\\', '/');
        SourceEmitResult emptyFile = SourceEmitter.EmitSourceFile(string.Empty, normalizedEmptySourcePath);
        Require(emptyFile.Outcome == SourceEmitOutcome.Emitted && emptyFile.Succeeded &&
            emptyFile.JavaScript is not null && emptyFile.OutputFileName == normalizedEmptyOutputPath &&
            emptyFile.Diagnostics.Count == 0,
            "Ordinary empty source did not emit exactly one output file.");
        Require(!Directory.Exists(noWriteRoot) &&
            !File.Exists(Path.ChangeExtension(emptySourcePath, ".js")),
            "SourceEmitter wrote the ordinary empty-file output to disk.");
        checks++;

        string declarationPath = Path.Combine(noWriteRoot, "ambient.d.ts");
        string normalizedDeclarationPath = declarationPath.Replace('\\', '/');
        SourceEmitResult declaration = SourceEmitter.EmitSourceFile(
            "declare const value: number;\n",
            normalizedDeclarationPath);
        Require(declaration.Outcome == SourceEmitOutcome.NoOutput && !declaration.Succeeded &&
            declaration.JavaScript is null && declaration.OutputFileName is null &&
            declaration.Diagnostics.Count == 0,
            "Valid .d.ts input did not follow the successful filtered no-output path.");
        Require(!Directory.Exists(noWriteRoot) &&
            !File.Exists(Path.ChangeExtension(declarationPath, ".js")),
            "Filtered .d.ts input wrote an output file to disk.");
        checks++;

        string declarationMtsPath = Path.Combine(noWriteRoot, "ambient.d.mts");
        string normalizedDeclarationMtsPath = declarationMtsPath.Replace('\\', '/');
        SourceEmitResult declarationMts = SourceEmitter.EmitSourceFile(
            "declare const value: number;\n",
            normalizedDeclarationMtsPath);
        Require(declarationMts.Outcome == SourceEmitOutcome.NoOutput && !declarationMts.Succeeded &&
            declarationMts.JavaScript is null && declarationMts.OutputFileName is null &&
            declarationMts.Diagnostics.Count == 0,
            "Valid .d.mts input did not follow the successful filtered no-output path.");
        Require(!Directory.Exists(noWriteRoot) &&
            !File.Exists(Path.ChangeExtension(declarationMtsPath, ".mjs")),
            "Filtered .d.mts input wrote an output file to disk.");
        checks++;

        string brokenDeclarationPath = Path.Combine(noWriteRoot, "broken.d.ts");
        string normalizedBrokenDeclarationPath = brokenDeclarationPath.Replace('\\', '/');
        SourceEmitResult brokenDeclaration = SourceEmitter.EmitSourceFile(
            "declare const 名称: string = ;\n",
            normalizedBrokenDeclarationPath);
        Require(brokenDeclaration.Outcome == SourceEmitOutcome.Failed && !brokenDeclaration.Succeeded &&
            brokenDeclaration.JavaScript is null && brokenDeclaration.OutputFileName is null &&
            brokenDeclaration.Diagnostics.Count > 0,
            "Error declaration did not fail with parse diagnostics and no output.");
        Require(!Directory.Exists(noWriteRoot) &&
            !File.Exists(Path.ChangeExtension(brokenDeclarationPath, ".js")),
            "Error declaration wrote an output file to disk.");
        checks++;

        ExpectException<NotSupportedException>(
            () => _ = SourceEmitter.EmitSourceFile(
                "enum Blocked { A }\n",
                normalizedSourcePath),
            "no-write-unsupported");
        Require(!Directory.Exists(noWriteRoot) && !File.Exists(outputPath),
            "SourceEmitter wrote to disk before rejecting unsupported syntax.");
        checks++;

        SourceEmitResult defaultOptions = SourceEmitter.EmitSourceFile(
            "const value: number = 1;\n",
            "/src/default-options.ts");
        SourceEmitResult explicitLf = SourceEmitter.EmitSourceFile(
            "const value: number = 1;\n",
            "/src/default-options.ts",
            new SourceEmitOptions(NewLineKind.LF));
        Require(defaultOptions.Succeeded && explicitLf.Succeeded &&
            string.Equals(defaultOptions.JavaScript, explicitLf.JavaScript, StringComparison.Ordinal),
            "Default emit options must match explicit LF output.");
        Require(defaultOptions.JavaScript is not null &&
            defaultOptions.JavaScript.Contains('\n', StringComparison.Ordinal) &&
            !defaultOptions.JavaScript.Contains('\r', StringComparison.Ordinal),
            "Default emit options must use LF line endings.");
        checks++;

        return checks;
    }

    private static TException ExpectException<TException>(Action action, string label)
        where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException exception)
        {
            return exception;
        }
        catch (Exception exception)
        {
            throw new InvalidOperationException(
                $"Check {label} threw {exception.GetType().Name} instead of {typeof(TException).Name}: {exception.Message}");
        }

        throw new InvalidOperationException(
            $"Check {label} did not throw {typeof(TException).Name}.");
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

        throw new ArgumentException("Usage: PublicEmitVerifier [--upstream <tsc-root-or-internal>]");
    }

    private static string FindRepositoryRoot()
    {
        string[] starts = [Directory.GetCurrentDirectory(), AppContext.BaseDirectory];
        foreach (string start in starts)
        {
            for (DirectoryInfo? directory = new(start); directory is not null; directory = directory.Parent)
            {
                if (File.Exists(Path.Combine(directory.FullName, "TypeScriptCS.slnx")) &&
                    Directory.Exists(Path.Combine(directory.FullName, "eng", "verify", "publicemit")))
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
            File.Exists(Path.Combine(internalDirectory, "compiler", "program.go")) &&
            File.Exists(Path.Combine(internalDirectory, "compiler", "emitter.go")) &&
            File.Exists(Path.Combine(internalDirectory, "tsoptions", "parsedcommandline.go"));
    }

    private static string PrepareOracleModule(string repositoryRoot, string internalRoot)
    {
        string temporaryDirectory = Path.Combine(
            repositoryRoot,
            ".scratch",
            "verify",
            "publicemit-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(temporaryDirectory);

        string tscRoot = Path.GetFullPath(Path.Combine(internalRoot, ".."));
        string normalizedRoot = tscRoot.Replace('\\', '/');
        string goMod =
            "module github.com/microsoft/TypeScript/tsc/publicemitoracle\n\n" +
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

    private static IReadOnlyList<OracleResult> RunOracle(string temporaryDirectory, IReadOnlyList<OracleRequest> requests)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = "go",
            WorkingDirectory = temporaryDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = new UTF8Encoding(false),
            StandardErrorEncoding = new UTF8Encoding(false),
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        startInfo.ArgumentList.Add("run");
        startInfo.ArgumentList.Add("-mod=mod");
        startInfo.ArgumentList.Add(".");
        startInfo.Environment["GOTOOLCHAIN"] = RequiredGoVersion;
        startInfo.Environment["GOWORK"] = "off";
        startInfo.Environment["GOPROXY"] = "off";

        using Process process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Could not start the Go oracle process.");
        Task<string> standardOutput = process.StandardOutput.ReadToEndAsync();
        Task<string> standardError = process.StandardError.ReadToEndAsync();
        foreach (OracleRequest request in requests)
        {
            process.StandardInput.WriteLine(JsonSerializer.Serialize(request, JsonOptions));
        }

        process.StandardInput.Close();
        process.WaitForExit();
        string output = standardOutput.GetAwaiter().GetResult();
        string error = standardError.GetAwaiter().GetResult();
        if (process.ExitCode != 0)
        {
            string detail = error.Trim();
            if (detail.Length > 2000)
            {
                detail = detail[..2000];
            }

            throw new InvalidOperationException($"Go oracle exited with code {process.ExitCode}: {detail}");
        }

        var results = new List<OracleResult>(requests.Count);
        using var reader = new StringReader(output);
        while (reader.ReadLine() is { } line)
        {
            if (line.Length == 0)
            {
                continue;
            }

            OracleResult result = JsonSerializer.Deserialize<OracleResult>(line, JsonOptions)
                ?? throw new InvalidOperationException("Go oracle returned an empty result line.");
            results.Add(result);
        }

        if (results.Count != requests.Count)
        {
            throw new InvalidOperationException(
                $"Go oracle returned {results.Count} results for {requests.Count} requests.");
        }

        return results;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}

internal sealed record SuccessCase(
    string Name,
    string FileName,
    string Text,
    SourceEmitOptions Options,
    SourceEmitOutcome ExpectedOutcome = SourceEmitOutcome.Emitted);

internal sealed record ParseErrorCase(
    string Name,
    string FileName,
    string Text,
    int ExpectedCode,
    (int Pos, int End) ExpectedRange);

internal sealed record LocalOutcome(
    SourceEmitOutcome Outcome,
    bool Succeeded,
    string? JavaScript,
    string? OutputFileName,
    IReadOnlyList<SourceEmitDiagnostic> Diagnostics);

internal sealed class OracleRequest
{
    public string FileName { get; set; } = string.Empty;

    public string Text { get; set; } = string.Empty;

    public int NewLine { get; set; }

    public bool RemoveComments { get; set; }

    [JsonPropertyName("emitBOM")]
    public bool EmitBOM { get; set; }

    public bool VerbatimModuleSyntax { get; set; }

    public bool NoEmitOnError { get; set; }
}

internal sealed class OracleDiagnostic
{
    public int Code { get; set; }

    public int Category { get; set; }

    public int Pos { get; set; }

    public int End { get; set; }

    public string Message { get; set; } = string.Empty;
}

internal sealed class OracleOutput
{
    public string Name { get; set; } = string.Empty;

    public string TextHex { get; set; } = string.Empty;
}

internal sealed class OracleResult
{
    public bool Skipped { get; set; }

    public List<OracleDiagnostic> Diagnostics { get; set; } = [];

    public List<OracleOutput> Files { get; set; } = [];

    public List<string> EmittedFiles { get; set; } = [];
}
