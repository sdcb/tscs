// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/compiler/program.go (Program.Emit) and
// .reference/TypeScript/tsc/internal/transformers/estransforms/definitions.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: offline byte, target-selection, and guarded-gap verifier
// for the Compiler/Downlevel expression stage against real Go Program.Emit.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Compiler.Downlevel;
using TypeScriptCS.Compiler.Emit;
using TypeScriptCS.Core;
using TypeScriptCS.Printer.Emit;
using TypeScriptCS.Transformer.ModuleSyntax;
using TypeScriptCS.Transformer.TypeScript;
using TypeScriptCS.Transformer.Visitor;
using TypeScriptCS.TsPath;
using ParserClass = TypeScriptCS.Parser.Parser;
using PrinterClass = TypeScriptCS.Printer.Emit.Printer;
using TsPathHelpers = TypeScriptCS.TsPath.TsPath;

namespace EmitDownVerifier;

internal static class Program
{
    private const string RequiredGoVersion = "go1.27.4";
    private const string TempGapMessage = "temporary-variable rewriting requires printer NodeFactory.NewTempVariable";

    private static readonly JsonSerializerOptions WireJson = new()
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
            string internalRoot = ResolveUpstreamDirectory(repositoryRoot, ParseUpstreamArgument(args));
            temporaryDirectory = PrepareOracleModule(repositoryRoot, internalRoot);

            VerifyTargetSelectionAndIdentity();

            IReadOnlyList<EmitCase> differentialCases = BuildDifferentialCases();
            IReadOnlyList<GapCase> tempGapCases = BuildTempGapCases();
            IReadOnlyList<GapCase> syntaxGapCases = BuildSyntaxGapCases();
            IReadOnlyList<TargetGapCase> targetGapCases = BuildTargetGapCases();

            var requests = new List<OracleRequest>();
            var consumers = new List<Action<OracleResult>>();
            int totalDifferentialBytes = 0;

            foreach (EmitCase testCase in differentialCases)
            {
                LocalOutcome local;
                try
                {
                    local = RunLocal(testCase);
                }
                catch (Exception exception)
                {
                    throw new InvalidOperationException(
                        $"TypeScriptCS downlevel failed for {testCase.Name}: {testCase.Source}",
                        exception);
                }

                VerifyExpectedOutput(testCase, local.Output);
                requests.Add(ToRequest(testCase));
                consumers.Add(oracle =>
                {
                    ValidateOracleSuccess(oracle, testCase.Name);
                    string actualHex = OutputHex(local.Output);
                    string oracleHex = oracle.Files[0].TextHex;
                    if (!string.Equals(actualHex, oracleHex, StringComparison.Ordinal))
                    {
                        throw new InvalidOperationException(
                            $"Go Program.Emit UTF-8 byte mismatch for {testCase.Name}:\n"
                            + $"  source:   {JsonSerializer.Serialize(testCase.Source)}\n"
                            + $"  target:   {testCase.Target}\n"
                            + $"  C# text:  {JsonSerializer.Serialize(local.Output)}\n"
                            + $"  Go text:  {JsonSerializer.Serialize(DecodeHex(oracleHex))}\n"
                            + $"  C# hex:   {actualHex}\n"
                            + $"  Go hex:   {oracleHex}");
                    }

                    totalDifferentialBytes += Encoding.UTF8.GetByteCount(local.Output);
                });
            }

            foreach (GapCase gapCase in tempGapCases)
            {
                ExpectLocalUnsupported(gapCase);
                requests.Add(ToRequest(gapCase));
                consumers.Add(oracle =>
                {
                    ValidateOracleSuccess(oracle, gapCase.Name);
                    string goOutput = DecodeHex(oracle.Files[0].TextHex);
                    Require(
                        goOutput.Contains("_a", StringComparison.Ordinal),
                        $"Go Program.Emit did not allocate a temporary variable for {gapCase.Name}: {goOutput}");
                });
            }

            foreach (GapCase gapCase in syntaxGapCases)
            {
                ExpectLocalUnsupported(gapCase);
                requests.Add(ToRequest(gapCase));
                consumers.Add(oracle =>
                {
                    ValidateOracleSuccess(oracle, gapCase.Name);
                    string goOutput = DecodeHex(oracle.Files[0].TextHex);
                    Require(goOutput.Length > 0, $"Go Program.Emit produced no output for {gapCase.Name}.");
                });
            }

            foreach (TargetGapCase gapCase in targetGapCases)
            {
                DownlevelSupportDecision decision = ExpectLocalUnsupported(gapCase.Gap);
                Require(decision.Target == gapCase.Gap.Target, $"Target decision mismatch for {gapCase.Gap.Name}.");
                if (!gapCase.CheckGo)
                {
                    continue;
                }

                requests.Add(ToRequest(gapCase.Gap));
                consumers.Add(oracle =>
                {
                    ValidateOracleSuccess(oracle, gapCase.Gap.Name);
                    Require(
                        oracle.Files[0].TextHex.Length > 0,
                        $"Go Program.Emit produced no output for {gapCase.Gap.Name}.");
                });
            }

            OracleResult[] oracleResults = RunOracle(temporaryDirectory, requests);
            if (oracleResults.Length != consumers.Count)
            {
                throw new InvalidOperationException(
                    $"Go Program.Emit oracle returned {oracleResults.Length} lines for {consumers.Count} requests.");
            }

            for (int index = 0; index < consumers.Count; index++)
            {
                consumers[index](oracleResults[index]);
            }

            Console.WriteLine(
                $"PASS emitdown ({differentialCases.Count} real Go Program.Emit UTF-8 byte differentials, "
                + $"{totalDifferentialBytes} output bytes across ES2019/ES2020/ES2021 target selection, "
                + $"{tempGapCases.Count} Go-confirmed temporary-variable guards, "
                + $"{syntaxGapCases.Count} Go-confirmed unsupported-syntax guards, "
                + $"{targetGapCases.Count} unsupported-target guards, and identity/order checks).");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
        finally
        {
            if (temporaryDirectory is not null && Directory.Exists(temporaryDirectory))
            {
                try
                {
                    Directory.Delete(temporaryDirectory, recursive: true);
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

    private static LocalOutcome RunLocal(EmitCase testCase)
    {
        SourceFile parsed = ParseSource(testCase.Source, testCase.FileName);
        CompilerOptions options = CreateCompilerOptions(
            testCase.Target,
            testCase.UseDefineForClassFieldsFalse);
        EmitContext emitContext = EmitContext.NewEmitContext();
        SourceFile current = new TypeEraserTransformer(options, emitContext).TransformSourceFile(parsed);
        TransformOptions transformOptions = CreateTransformOptions(options, emitContext);
        var stage = new ESDownlevelStage(transformOptions);
        DownlevelSupportDecision decision = stage.Analyze(current);
        if (!decision.CanRun)
        {
            throw new InvalidOperationException(
                $"Unexpected unsupported downlevel decision for {testCase.Name}: {decision.Reason}");
        }

        SourceFile downleveled = stage.TransformSourceFile(current);
        if (!decision.RequiresStage && !ReferenceEquals(downleveled, current))
        {
            throw new InvalidOperationException(
                $"Not-required downlevel stage changed source identity for {testCase.Name}.");
        }

        downleveled = UseStrictTransformer.TransformSourceFile(
            downleveled,
            options,
            ModuleKind.ESNext,
            emitContext);
        downleveled = new ESModuleTransformer(transformOptions).TransformSourceFile(downleveled);
        PrinterClass printer = PrinterClass.NewPrinter(
            new PrinterOptions
            {
                NewLine = NewLineKind.LF,
                RemoveComments = true,
                Target = options.Target,
            },
            new PrintHandlers(),
            emitContext);
        string output = printer.Emit(downleveled.AsNode(), downleveled);
        return new LocalOutcome(output, decision);
    }

    private static DownlevelSupportDecision ExpectLocalUnsupported(GapCase gapCase)
    {
        SourceFile parsed = ParseSource(gapCase.Source, gapCase.FileName);
        CompilerOptions options = CreateCompilerOptions(
            gapCase.Target,
            gapCase.UseDefineForClassFieldsFalse);
        EmitContext emitContext = EmitContext.NewEmitContext();
        SourceFile erased = new TypeEraserTransformer(options, emitContext).TransformSourceFile(parsed);
        TransformOptions transformOptions = CreateTransformOptions(options, emitContext);
        var stage = new ESDownlevelStage(transformOptions);
        DownlevelSupportDecision decision = stage.Analyze(erased);
        Require(
            decision.Status == DownlevelSupportStatus.Unsupported,
            $"Expected unsupported decision for {gapCase.Name}, got {decision.Status} ({decision.Reason}).");
        Require(
            decision.Reason?.Contains(gapCase.MessagePart, StringComparison.Ordinal) == true,
            $"Expected reason containing '{gapCase.MessagePart}' for {gapCase.Name}, got '{decision.Reason}'.");
        Require(!decision.CanRun && !decision.RequiresStage, $"Unsupported decision flags mismatch for {gapCase.Name}.");

        try
        {
            _ = stage.TransformSourceFile(erased);
        }
        catch (DownlevelUnsupportedException exception)
        {
            Require(
                exception.Message.Contains(gapCase.MessagePart, StringComparison.Ordinal),
                $"Expected exception containing '{gapCase.MessagePart}' for {gapCase.Name}, got '{exception.Message}'.");
            return decision;
        }

        throw new InvalidOperationException($"Expected DownlevelUnsupportedException for {gapCase.Name}.");
    }

    private static void VerifyTargetSelectionAndIdentity()
    {
        const string allFeatures = "a ?? b?.c; x ||= y ?? z;";
        (ScriptTarget Target, DownlevelSupportStatus Status, DownlevelExpressionFeatures Active)[] selections =
        [
            (
                ScriptTarget.ES2019,
                DownlevelSupportStatus.Supported,
                DownlevelExpressionFeatures.LogicalAssignment |
                    DownlevelExpressionFeatures.NullishCoalescing |
                    DownlevelExpressionFeatures.OptionalChaining),
            (
                ScriptTarget.ES2020,
                DownlevelSupportStatus.Supported,
                DownlevelExpressionFeatures.LogicalAssignment),
            (ScriptTarget.ES2021, DownlevelSupportStatus.NotRequired, DownlevelExpressionFeatures.None),
            (ScriptTarget.ES2022, DownlevelSupportStatus.NotRequired, DownlevelExpressionFeatures.None),
            (ScriptTarget.ESNext, DownlevelSupportStatus.NotRequired, DownlevelExpressionFeatures.None),
        ];

        foreach ((ScriptTarget target, DownlevelSupportStatus status, DownlevelExpressionFeatures active) in selections)
        {
            (ESDownlevelStage stage, SourceFile erased) = CreateStage(allFeatures, target, useDefineFalse: false);
            DownlevelSupportDecision decision = stage.Analyze(erased);
            Require(decision.Status == status, $"Selection status mismatch for {target}: {decision.Status}.");
            Require(decision.Target == target, $"Selection target mismatch for {target}: {decision.Target}.");
            Require(
                decision.Features == (DownlevelExpressionFeatures.LogicalAssignment |
                    DownlevelExpressionFeatures.NullishCoalescing |
                    DownlevelExpressionFeatures.OptionalChaining),
                $"Feature detection mismatch for {target}: {decision.Features}.");
            Require(decision.ActiveTransforms == active, $"Active transform mismatch for {target}: {decision.ActiveTransforms}.");
            Require(
                decision.RunsLogicalAssignment == ((active & DownlevelExpressionFeatures.LogicalAssignment) != 0) &&
                decision.RunsNullishCoalescing == ((active & DownlevelExpressionFeatures.NullishCoalescing) != 0) &&
                decision.RunsOptionalChaining == ((active & DownlevelExpressionFeatures.OptionalChaining) != 0),
                $"Per-stage selection mismatch for {target}.");
            if (status == DownlevelSupportStatus.NotRequired)
            {
                SourceFile transformed = stage.TransformSourceFile(erased);
                Require(
                    ReferenceEquals(transformed, erased),
                    $"Not-required target {target} did not preserve source identity.");
            }
        }

        (ESDownlevelStage nativeNullishStage, SourceFile nativeNullishSource) =
            CreateStage("getValue() ?? fallback;", ScriptTarget.ES2020, useDefineFalse: false);
        DownlevelSupportDecision nativeNullish = nativeNullishStage.Analyze(nativeNullishSource);
        Require(nativeNullish.Features == DownlevelExpressionFeatures.NullishCoalescing, "Native nullish feature mismatch.");
        Require(nativeNullish.Status == DownlevelSupportStatus.NotRequired, "ES2020 native nullish must not require stage.");
        Require(
            ReferenceEquals(nativeNullishStage.TransformSourceFile(nativeNullishSource), nativeNullishSource),
            "ES2020 native nullish did not preserve identity.");

        (ESDownlevelStage nativeOptionalStage, SourceFile nativeOptionalSource) =
            CreateStage("getObject()?.value;", ScriptTarget.ES2020, useDefineFalse: false);
        DownlevelSupportDecision nativeOptional = nativeOptionalStage.Analyze(nativeOptionalSource);
        Require(nativeOptional.Features == DownlevelExpressionFeatures.OptionalChaining, "Native optional feature mismatch.");
        Require(nativeOptional.Status == DownlevelSupportStatus.NotRequired, "ES2020 native optional chain must not require stage.");
        Require(
            ReferenceEquals(nativeOptionalStage.TransformSourceFile(nativeOptionalSource), nativeOptionalSource),
            "ES2020 native optional chain did not preserve identity.");

        (ESDownlevelStage es2021Stage, SourceFile es2021Source) = CreateStage(
            "getValue() ?? fallback; getObject()?.value; getObject().x ||= value;",
            ScriptTarget.ES2021,
            useDefineFalse: false);
        DownlevelSupportDecision es2021 = es2021Stage.Analyze(es2021Source);
        Require(es2021.Status == DownlevelSupportStatus.NotRequired, "ES2021 complex expressions must stay native.");
        Require(ReferenceEquals(es2021Stage.TransformSourceFile(es2021Source), es2021Source), "ES2021 must preserve identity.");
    }

    private static (ESDownlevelStage Stage, SourceFile Erased) CreateStage(
        string source,
        ScriptTarget target,
        bool useDefineFalse)
    {
        SourceFile parsed = ParseSource(source, "/src/selection.ts");
        CompilerOptions options = CreateCompilerOptions(target, useDefineFalse);
        EmitContext emitContext = EmitContext.NewEmitContext();
        SourceFile erased = new TypeEraserTransformer(options, emitContext).TransformSourceFile(parsed);
        TransformOptions transformOptions = CreateTransformOptions(options, emitContext);
        return (new ESDownlevelStage(transformOptions), erased);
    }

    private static void VerifyExpectedOutput(EmitCase testCase, string output)
    {
        if (testCase.ExpectedSubstring is not null)
        {
            Require(
                output.Contains(testCase.ExpectedSubstring, StringComparison.Ordinal),
                $"{testCase.Name} expected '{testCase.ExpectedSubstring}' in '{output}'.");
        }

        if (testCase.ForbiddenSubstring is not null)
        {
            Require(
                !output.Contains(testCase.ForbiddenSubstring, StringComparison.Ordinal),
                $"{testCase.Name} forbids '{testCase.ForbiddenSubstring}' in '{output}'.");
        }
    }

    private static IReadOnlyList<EmitCase> BuildDifferentialCases()
    {
        return
        [
            new(
                "es2019-nullish-identifier",
                "const result = value ?? fallback;",
                ScriptTarget.ES2019,
                ExpectedSubstring: "value !== null && value !== void 0 ? value : fallback"),
            new(
                "es2019-nullish-numeric-left",
                "const result = 0 ?? fallback;",
                ScriptTarget.ES2019,
                ExpectedSubstring: "0 !== null && 0 !== void 0 ? 0 : fallback"),
            new(
                "es2019-nullish-string-left",
                "const result = \"left\" ?? right;",
                ScriptTarget.ES2019,
                ExpectedSubstring: "? \"left\" : right"),
            new(
                "es2019-nullish-nested-right",
                "const result = a ?? (b ?? c);",
                ScriptTarget.ES2019,
                ExpectedSubstring: "b !== null && b !== void 0 ? b : c"),
            new(
                "es2019-nullish-with-typed-declaration",
                "let result: number | null = value ?? 0;",
                ScriptTarget.ES2019,
                ExpectedSubstring: "let result = value !== null && value !== void 0 ? value : 0;",
                ForbiddenSubstring: "number"),
            new(
                "es2019-optional-property",
                "const result = object?.field;",
                ScriptTarget.ES2019,
                ExpectedSubstring: "object === null || object === void 0 ? void 0 : object.field"),
            new(
                "es2019-optional-property-chain",
                "const result = object?.field.deep;",
                ScriptTarget.ES2019,
                ExpectedSubstring: "? void 0 : object.field.deep"),
            new(
                "es2019-optional-element",
                "const result = object?.[key];",
                ScriptTarget.ES2019,
                ExpectedSubstring: "? void 0 : object[key]"),
            new(
                "es2019-optional-element-call",
                "const result = object?.[getKey()];",
                ScriptTarget.ES2019,
                ExpectedSubstring: "? void 0 : object[getKey()]"),
            new(
                "es2019-optional-call",
                "const result = callback?.(left, right);",
                ScriptTarget.ES2019,
                ExpectedSubstring: "? void 0 : callback(left, right)"),
            new(
                "es2019-optional-method",
                "const result = object?.method();",
                ScriptTarget.ES2019,
                ExpectedSubstring: "? void 0 : object.method()"),
            new(
                "es2019-optional-delete",
                "delete object?.field;",
                ScriptTarget.ES2019,
                ExpectedSubstring: "? true : delete object.field"),
            new(
                "es2019-parenthesized-optional-call",
                "(object?.method)();",
                ScriptTarget.ES2019,
                ExpectedSubstring: ".call(object)"),
            new(
                "es2019-nullish-right-optional",
                "const result = value ?? fallback?.field;",
                ScriptTarget.ES2019,
                ExpectedSubstring: "fallback === null || fallback === void 0 ? void 0 : fallback.field"),
            new(
                "es2019-logical-or-assignment",
                "value ||= fallback;",
                ScriptTarget.ES2019,
                ExpectedSubstring: "value || (value = fallback);"),
            new(
                "es2019-logical-and-assignment",
                "value &&= fallback;",
                ScriptTarget.ES2019,
                ExpectedSubstring: "value && (value = fallback);"),
            new(
                "es2019-logical-nullish-assignment",
                "value ??= fallback;",
                ScriptTarget.ES2019,
                ExpectedSubstring: "value !== null && value !== void 0 ? value : (value = fallback);"),
            new(
                "es2019-logical-property-receiver",
                "object.field ||= value;",
                ScriptTarget.ES2019,
                ExpectedSubstring: "object.field || (object.field = value);"),
            new(
                "es2019-logical-element-identifier-key",
                "object[key] &&= value;",
                ScriptTarget.ES2019,
                ExpectedSubstring: "object[key] && (object[key] = value);"),
            new(
                "es2019-logical-this-property",
                "this.field ||= value;",
                ScriptTarget.ES2019,
                ExpectedSubstring: "this.field || (this.field = value);"),
            new(
                "es2019-logical-with-nullish-right",
                "value ||= fallback ?? other;",
                ScriptTarget.ES2019,
                ExpectedSubstring: "fallback !== null && fallback !== void 0 ? fallback : other"),
            new(
                "es2019-logical-nullish-with-logical-right",
                "value ??= fallback || other;",
                ScriptTarget.ES2019,
                ExpectedSubstring: "value !== null && value !== void 0 ? value : (value = fallback || other);"),
            new(
                "es2019-logical-with-optional-right",
                "value ||= object?.field;",
                ScriptTarget.ES2019,
                ExpectedSubstring: "object === null || object === void 0 ? void 0 : object.field"),
            new(
                "es2019-combined-all-stages",
                "let value = a; value ??= b; const result = c ?? source?.field;",
                ScriptTarget.ES2019,
                ExpectedSubstring: "source === null || source === void 0 ? void 0 : source.field",
                ForbiddenSubstring: "??"),
            new(
                "es2019-combined-conditional",
                "const result = (value ||= fallback) ? left?.field : right ?? other;",
                ScriptTarget.ES2019,
                ExpectedSubstring: "left === null || left === void 0 ? void 0 : left.field"),
            new(
                "es2019-utf8-identifiers-and-literals",
                "const 结果 = \"默认😀\" ?? 输入?.值; // café",
                ScriptTarget.ES2019,
                ExpectedSubstring: "默认😀"),
            new(
                "es2019-external-module",
                "export const result = value ?? fallback;",
                ScriptTarget.ES2019,
                ExpectedSubstring: "export const result = value !== null && value !== void 0 ? value : fallback;",
                ForbiddenSubstring: "\"use strict\""),

            new(
                "es2020-logical-or-assignment",
                "value ||= fallback;",
                ScriptTarget.ES2020,
                ExpectedSubstring: "value || (value = fallback);"),
            new(
                "es2020-logical-and-assignment",
                "value &&= fallback;",
                ScriptTarget.ES2020,
                ExpectedSubstring: "value && (value = fallback);"),
            new(
                "es2020-logical-nullish-assignment",
                "value ??= fallback;",
                ScriptTarget.ES2020,
                ExpectedSubstring: "value ?? (value = fallback);"),
            new(
                "es2020-logical-property-nullish-assignment",
                "object.field ??= value;",
                ScriptTarget.ES2020,
                ExpectedSubstring: "object.field ?? (object.field = value);"),
            new(
                "es2020-logical-this-nullish-assignment",
                "this.field ??= value;",
                ScriptTarget.ES2020,
                ExpectedSubstring: "this.field ?? (this.field = value);"),
            new(
                "es2020-logical-element-identifier-key",
                "object[key] ??= value;",
                ScriptTarget.ES2020,
                ExpectedSubstring: "object[key] ?? (object[key] = value);"),
            new(
                "es2020-native-nullish-and-optional",
                "const first = getValue() ?? fallback; const second = getObject()?.field;",
                ScriptTarget.ES2020,
                ExpectedSubstring: "getValue() ?? fallback",
                ForbiddenSubstring: "!== null"),
            new(
                "es2020-optional-with-native-nullish",
                "const result = object?.field ?? fallback;",
                ScriptTarget.ES2020,
                ExpectedSubstring: "object?.field ?? fallback",
                ForbiddenSubstring: "=== null"),
            new(
                "es2020-combined-logical-and-native-expressions",
                "let value = a; value ??= b ?? c; const result = source?.field ?? fallback;",
                ScriptTarget.ES2020,
                ExpectedSubstring: "source?.field ?? fallback",
                ForbiddenSubstring: "=== null"),
            new(
                "es2020-external-module",
                "export const result = value ??= fallback;",
                ScriptTarget.ES2020,
                ExpectedSubstring: "export const result = value ?? (value = fallback);",
                ForbiddenSubstring: "\"use strict\""),

            new(
                "es2021-native-expressions",
                "const first = value ?? fallback; const second = object?.field; value ||= second;",
                ScriptTarget.ES2021,
                ExpectedSubstring: "value ||= second;",
                ForbiddenSubstring: "!== null"),
            new(
                "es2021-native-complex-temporaries",
                "const first = getValue() ?? fallback; const second = getObject()?.field; getObject().field ||= second;",
                ScriptTarget.ES2021,
                ExpectedSubstring: "getObject().field ||= second;"),
            new(
                "es2021-external-module-native",
                "export const result = source?.field ?? fallback;",
                ScriptTarget.ES2021,
                ExpectedSubstring: "source?.field ?? fallback",
                ForbiddenSubstring: "\"use strict\""),
            new(
                "es2022-native-class-field",
                "class Box { value = source?.field ?? 0; }",
                ScriptTarget.ES2022,
                ExpectedSubstring: "value = source?.field ?? 0;"),
        ];
    }

    private static IReadOnlyList<GapCase> BuildTempGapCases()
    {
        return
        [
            new("nullish-call-left-es2019", "getValue() ?? fallback;", ScriptTarget.ES2019, TempGapMessage),
            new("nullish-parenthesized-left-es2019", "(value) ?? fallback;", ScriptTarget.ES2019, TempGapMessage),
            new("nullish-left-associated-es2019", "a ?? b ?? c;", ScriptTarget.ES2019, TempGapMessage),
            new("nullish-optional-left-es2019", "object?.field ?? fallback;", ScriptTarget.ES2019, TempGapMessage),
            new("logical-call-receiver-es2019", "getObject().field ||= value;", ScriptTarget.ES2019, TempGapMessage),
            new("logical-computed-key-es2019", "object[getKey()] ||= value;", ScriptTarget.ES2019, TempGapMessage),
            new("logical-property-nullish-assignment-es2019", "object.field ??= value;", ScriptTarget.ES2019, TempGapMessage),
            new("optional-call-base-es2019", "getObject()?.field;", ScriptTarget.ES2019, TempGapMessage),
            new("optional-property-base-es2019", "object.value?.next;", ScriptTarget.ES2019, TempGapMessage),
            new("optional-call-receiver-es2019", "object.method?.();", ScriptTarget.ES2019, TempGapMessage),
            new("optional-chained-call-es2019", "object?.method?.(argument);", ScriptTarget.ES2019, TempGapMessage),
            new("optional-receiver-capture-es2019", "(object?.field.deep)();", ScriptTarget.ES2019, TempGapMessage),
            new("optional-element-call-es2019", "object?.items[index]?.(argument);", ScriptTarget.ES2019, TempGapMessage),
            new("logical-call-receiver-es2020", "getObject().field ||= value;", ScriptTarget.ES2020, TempGapMessage),
            new("logical-computed-key-es2020", "object[getKey()] ??= value;", ScriptTarget.ES2020, TempGapMessage),
        ];
    }

    private static IReadOnlyList<GapCase> BuildSyntaxGapCases()
    {
        return
        [
            new(
                "class-field-es2019",
                "class Box { value = 1; }",
                ScriptTarget.ES2019,
                "Class fields require the unported class-fields transform"),
            new(
                "class-field-es2021",
                "class Box { value = 1; }",
                ScriptTarget.ES2021,
                "Class fields require the unported class-fields transform"),
            new(
                "private-field-es2021",
                "class Box { #read() { return 1; } read() { return this.#read(); } }",
                ScriptTarget.ES2021,
                "Private identifiers require the unported class-fields transform"),
            new(
                "static-block-es2021",
                "class Box { static { initialize(); } }",
                ScriptTarget.ES2021,
                "Class static blocks require the unported class-fields transform"),
            new(
                "auto-accessor-es2022",
                "class Box { accessor value = 1; }",
                ScriptTarget.ES2022,
                "Auto-accessor fields are outside the guarded expression downlevel slice"),
            new(
                "class-field-set-semantics-esnext",
                "class Box { value = 1; }",
                ScriptTarget.ESNext,
                "Class fields require the unported class-fields transform",
                UseDefineForClassFieldsFalse: true),
            new(
                "decorator-es2022",
                "@decorate class Box {}",
                ScriptTarget.ES2022,
                "Decorators are outside the guarded expression downlevel slice"),
            new(
                "using-esnext",
                "using resource = acquire();",
                ScriptTarget.ESNext,
                "Using declarations require the unported ESNext using transform"),
            new(
                "parameter-property-es2021",
                "class Box { constructor(public value: number) {} }",
                ScriptTarget.ES2021,
                "Parameter properties require the runtime-syntax transform"),
            new(
                "enum-runtime-es2021",
                "enum Direction { Up, Down }",
                ScriptTarget.ES2021,
                "Enum and namespace runtime syntax must be lowered"),
        ];
    }

    private static IReadOnlyList<TargetGapCase> BuildTargetGapCases()
    {
        return
        [
            new(
                new("target-es2018", "const result = value ?? fallback;", ScriptTarget.ES2018,
                    "Target ES2018 is outside the guarded expression downlevel slice"),
                CheckGo: true),
            new(
                new("target-es2017", "const result = value ?? fallback;", ScriptTarget.ES2017,
                    "Target ES2017 is outside the guarded expression downlevel slice"),
                CheckGo: true),
            new(
                new("target-es5", "const result = value ?? fallback;", ScriptTarget.ES5,
                    "Target ES5 is outside the guarded expression downlevel slice"),
                CheckGo: true),
            new(
                new("target-json", "{}", ScriptTarget.JSON,
                    "Target JSON is outside the guarded expression downlevel slice"),
                CheckGo: false),
        ];
    }

    private static OracleRequest ToRequest(EmitCase testCase)
    {
        return new OracleRequest(
            testCase.FileName,
            testCase.Source,
            (int)testCase.Target,
            (int)(testCase.UseDefineForClassFieldsFalse ? Tristate.TSFalse : Tristate.TSUnknown));
    }

    private static OracleRequest ToRequest(GapCase gapCase)
    {
        return new OracleRequest(
            gapCase.FileName,
            gapCase.Source,
            (int)gapCase.Target,
            (int)(gapCase.UseDefineForClassFieldsFalse ? Tristate.TSFalse : Tristate.TSUnknown));
    }

    private static CompilerOptions CreateCompilerOptions(ScriptTarget target, bool useDefineFalse)
    {
        var options = new CompilerOptions
        {
            Target = target,
            Module = ModuleKind.ESNext,
            NewLine = NewLineKind.LF,
            RemoveComments = Tristate.TSTrue,
            NoLib = Tristate.TSTrue,
            VerbatimModuleSyntax = Tristate.TSTrue,
        };
        if (useDefineFalse)
        {
            options.UseDefineForClassFields = Tristate.TSFalse;
        }

        return options;
    }

    private static TransformOptions CreateTransformOptions(CompilerOptions options, EmitContext emitContext)
    {
        return new TransformOptions
        {
            Context = emitContext,
            CompilerOptions = options,
            GetEmitModuleFormatOfFile = _ => ModuleKind.ESNext,
            CaseSensitivity = CaseSensitivity.CaseSensitive,
        };
    }

    private static SourceFile ParseSource(string source, string fileName)
    {
        RootedFilePath rootedFileName = TsPathHelpers.RootedFilePathFromNormalized(fileName);
        return ParserClass.ParseSourceFile(
            new SourceFileParseOptions
            {
                FileName = rootedFileName,
                PathKey = CaseSensitivity.CaseSensitive.PathKey(rootedFileName.AsPath()),
            },
            source,
            ScriptKind.TS);
    }

    private static void ValidateOracleSuccess(OracleResult oracle, string name)
    {
        if (!string.IsNullOrEmpty(oracle.Error))
        {
            throw new InvalidOperationException($"Go Program.Emit failed for {name}: {oracle.Error}");
        }

        Require(!oracle.Skipped, $"Go Program.Emit skipped output for {name}.");
        Require(oracle.Files.Count == 1, $"Go Program.Emit returned {oracle.Files.Count} files for {name}.");
    }

    private static string OutputHex(string text)
    {
        return Convert.ToHexString(Encoding.UTF8.GetBytes(text)).ToLowerInvariant();
    }

    private static string DecodeHex(string hex)
    {
        return Encoding.UTF8.GetString(Convert.FromHexString(hex));
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private static OracleResult[] RunOracle(string temporaryDirectory, IReadOnlyList<OracleRequest> requests)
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
        startInfo.Environment["CGO_ENABLED"] = "0";
        startInfo.Environment["GO111MODULE"] = "on";
        startInfo.Environment["GOPROXY"] = "off";
        startInfo.Environment["GOSUMDB"] = "off";
        startInfo.Environment["GOTOOLCHAIN"] = Path.IsPathRooted(goExecutable) ? "local" : RequiredGoVersion;
        startInfo.Environment["GOWORK"] = "off";

        using var process = new Process { StartInfo = startInfo };
        if (!process.Start())
        {
            throw new InvalidOperationException("Unable to start the Go Program.Emit oracle process.");
        }

        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = process.StandardError.ReadToEndAsync();
        try
        {
            foreach (OracleRequest request in requests)
            {
                process.StandardInput.WriteLine(JsonSerializer.Serialize(request, WireJson));
            }
        }
        finally
        {
            process.StandardInput.Close();
        }

        if (!process.WaitForExit(240_000))
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("The Go Program.Emit oracle exceeded 240 seconds.");
        }

        string standardOutput = stdoutTask.GetAwaiter().GetResult();
        string standardError = stderrTask.GetAwaiter().GetResult();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"Go Program.Emit oracle exited with code {process.ExitCode}: {standardError.Trim()}");
        }

        string normalized = standardOutput.Replace("\r\n", "\n", StringComparison.Ordinal);
        if (normalized.EndsWith('\n'))
        {
            normalized = normalized[..^1];
        }

        string[] lines = normalized.Length == 0 ? [] : normalized.Split('\n');
        var results = new OracleResult[lines.Length];
        for (int index = 0; index < lines.Length; index++)
        {
            results[index] = JsonSerializer.Deserialize<OracleResult>(lines[index], WireJson)
                ?? throw new InvalidOperationException($"Invalid Go oracle response at line {index + 1}.");
        }

        return results;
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

        throw new ArgumentException("Usage: EmitDownVerifier [--upstream <tsc-root-or-internal>]");
    }

    private static string FindRepositoryRoot()
    {
        foreach (string start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            for (DirectoryInfo? directory = new(start); directory is not null; directory = directory.Parent)
            {
                if (File.Exists(Path.Combine(directory.FullName, "TypeScriptCS.slnx")) &&
                    Directory.Exists(Path.Combine(directory.FullName, "eng", "verify", "emitdown")))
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
            string fullPath = Path.GetFullPath(candidate);
            foreach (string internalDirectory in new[]
            {
                fullPath,
                Path.Combine(fullPath, "internal"),
                Path.Combine(fullPath, "tsc", "internal"),
            })
            {
                if (HasRequiredUpstreamFiles(internalDirectory))
                {
                    return Path.GetFullPath(internalDirectory);
                }
            }
        }

        throw new DirectoryNotFoundException("Could not locate the read-only upstream tsc/internal directory.");
    }

    private static bool HasRequiredUpstreamFiles(string internalDirectory)
    {
        string tscRoot = Path.GetFullPath(Path.Combine(internalDirectory, ".."));
        return File.Exists(Path.Combine(tscRoot, "go.mod")) &&
            File.Exists(Path.Combine(internalDirectory, "compiler", "emitter.go")) &&
            File.Exists(Path.Combine(internalDirectory, "transformers", "estransforms", "definitions.go"));
    }

    private static string PrepareOracleModule(string repositoryRoot, string internalRoot)
    {
        string temporaryDirectory = Path.Combine(
            repositoryRoot,
            ".scratch",
            "verify",
            "emitdown-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(temporaryDirectory);
        try
        {
            string tscRoot = Path.GetFullPath(Path.Combine(internalRoot, ".."));
            string normalizedRoot = tscRoot.Replace('\\', '/');
            string goMod =
                "module github.com/microsoft/TypeScript/tsc/emitdownoracle\n\n"
                + "go 1.27\n\n"
                + "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n"
                + "replace github.com/microsoft/TypeScript/tsc => " + JsonSerializer.Serialize(normalizedRoot) + "\n";
            File.WriteAllText(Path.Combine(temporaryDirectory, "go.mod"), goMod, new UTF8Encoding(false));
            string goSum = Path.Combine(tscRoot, "go.sum");
            if (File.Exists(goSum))
            {
                File.Copy(goSum, Path.Combine(temporaryDirectory, "go.sum"));
            }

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

        string platform = $"{GetGoOs()}-{GetGoArchitecture()}";
        string executableName = OperatingSystem.IsWindows() ? "go.exe" : "go";
        string relative = Path.Combine(
            "golang.org",
            $"toolchain@v0.0.1-{RequiredGoVersion}.{platform}",
            "bin",
            executableName);
        var caches = new List<string>();
        string? modCache = Environment.GetEnvironmentVariable("GOMODCACHE");
        if (!string.IsNullOrWhiteSpace(modCache))
        {
            caches.Add(modCache);
        }

        string? goPath = Environment.GetEnvironmentVariable("GOPATH");
        if (!string.IsNullOrWhiteSpace(goPath))
        {
            foreach (string root in goPath.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                caches.Add(Path.Combine(root, "pkg", "mod"));
            }
        }

        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(profile))
        {
            caches.Add(Path.Combine(profile, "go", "pkg", "mod"));
        }

        foreach (string cache in caches)
        {
            string candidate = Path.Combine(cache, relative);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return "go";
    }

    private static string GetGoOs()
    {
        return OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "darwin" : "linux";
    }

    private static string GetGoArchitecture()
    {
        return RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 => "amd64",
            Architecture.Arm64 => "arm64",
            Architecture.X86 => "386",
            Architecture.Arm => "arm",
            _ => RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant(),
        };
    }

    private sealed record EmitCase(
        string Name,
        string Source,
        ScriptTarget Target,
        string FileName = "/src/case.ts",
        bool UseDefineForClassFieldsFalse = false,
        string? ExpectedSubstring = null,
        string? ForbiddenSubstring = null);

    private sealed record GapCase(
        string Name,
        string Source,
        ScriptTarget Target,
        string MessagePart,
        string FileName = "/src/gap.ts",
        bool UseDefineForClassFieldsFalse = false);

    private sealed record TargetGapCase(GapCase Gap, bool CheckGo);

    private sealed record LocalOutcome(string Output, DownlevelSupportDecision Decision);

    private sealed record OracleRequest(
        string FileName,
        string Text,
        int Target,
        int UseDefineForClassFields);

    private sealed class OracleResult
    {
        public bool Skipped { get; set; }

        public List<OracleFile> Files { get; set; } = [];

        public List<OracleDiagnostic> Diagnostics { get; set; } = [];

        public string? Error { get; set; }
    }

    private sealed class OracleFile
    {
        public string Name { get; set; } = string.Empty;

        public string TextHex { get; set; } = string.Empty;
    }

    private sealed class OracleDiagnostic
    {
        public int Code { get; set; }

        public int Category { get; set; }

        public string Message { get; set; } = string.Empty;
    }
}
