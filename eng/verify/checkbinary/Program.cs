// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/compiler/program.go, internal/checker/checker.go, and
// internal/checker/grammarchecks.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: positive and negative expression-operator differential
// verifier over the public SourceChecker and an independently built full Go Program
// oracle, including membership and delete-expression checks.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Core;
using TypeScriptCS.Public.Checking;

namespace CheckBinaryVerifier;

internal sealed record BinaryCase(string Id, string Source, bool ExpectErrors);
internal sealed record GoRequest(string Id, string Source);
internal sealed record GoRelatedDiagnostic(int Code, int Category, int Pos, int End, string Message);
internal sealed record GoDiagnostic(
    int Code,
    int Category,
    int Pos,
    int End,
    string Message,
    GoRelatedDiagnostic[] Related);
internal sealed record GoResponse(string Id, string Status, GoDiagnostic[] Diagnostics, string Error);
internal sealed record RelatedSnapshot(int? Code, int Category, int Pos, int End, string Message);
internal sealed record DiagnosticSnapshot(
    int? Code,
    int Category,
    int Pos,
    int End,
    string Message,
    RelatedSnapshot[] Related);
internal sealed record Snapshot(string Status, DiagnosticSnapshot[] Diagnostics, string Error);

internal static class Program
{
    private const string SourceFileName = "/__checkbinary__/src/main.ts";
    private const int GoTimeoutSeconds = 120;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    private static async Task<int> Main(string[] args)
    {
        try
        {
            Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            string upstreamInternal = ResolveUpstreamInternal(args);
            BinaryCase[] cases = BuildCases();
            GoResponse[] goResponses = await RunGoOracleAsync(upstreamInternal, cases);
            if (goResponses.Length != cases.Length)
            {
                throw new InvalidDataException(
                    $"Go oracle returned {goResponses.Length} responses for {cases.Length} cases.");
            }

            var failures = new List<string>();
            for (int index = 0; index < cases.Length; index++)
            {
                BinaryCase item = cases[index];
                GoResponse response = goResponses[index];
                if (!string.Equals(item.Id, response.Id, StringComparison.Ordinal))
                {
                    throw new InvalidDataException(
                        $"Go response order mismatch at {index}: expected '{item.Id}', received '{response.Id}'.");
                }

                Snapshot csharp = RunSourceChecker(item.Source);
                Snapshot go = ConvertGoResponse(response);
                string? problem = ValidateGoPolarity(item, go);
                problem ??= FirstDifference(csharp, go);
                if (problem is not null)
                {
                    failures.Add(FormatFailure(item, csharp, go, problem));
                }
            }

            if (failures.Count != 0)
            {
                foreach (string failure in failures)
                {
                    Console.Error.WriteLine(failure);
                }

                throw new InvalidDataException(
                    $"FAIL checkbinary: {failures.Count} of {cases.Length} Go differential cases failed.");
            }

            int errorCount = cases.Count(item => item.ExpectErrors);
            int successCount = cases.Length - errorCount;
            Console.WriteLine(
                $"PASS checkbinary: {cases.Length} positive/negative Go differential cases " +
                $"({successCount} valid, {errorCount} semantic-error) matched code, category, UTF-8 range, " +
                "message, related information, order, and status for equality, relational, boolean addition, " +
                "arithmetic, bitwise, comma, nullish-coalescing, assignment, membership, and delete checks.");
            return 0;
        }
        catch (Exception exception) when (
            exception is ArgumentException
                or InvalidDataException
                or IOException
                or InvalidOperationException
                or TimeoutException
                or UnauthorizedAccessException)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static BinaryCase[] BuildCases() =>
    [
        new("equality.number-same", "1 === 1;", false),
        new("equality.number-equal-forms", "1 === 1.0;", false),
        new("equality.string-same", "\"a\" === \"a\";", false),
        new("equality.boolean-same", "true === true;", false),
        new("equality.null-undefined-loose", "null == undefined;", false),
        new("equality.null-null", "null === null;", false),
        new("equality.union-overlap", "let x: number | string = 0 ? 1 : \"a\"; x === \"a\";", false),
        new("equality.literal-union-overlap", "let x: 1 | 2 = 0 ? 1 : 2; x === 2;", false),
        new("equality.boolean-variable", "let b: boolean = 0 ? true : false; b === false;", false),
        new("equality.any", "let a: any = 1; a === \"1\";", false),
        new("equality.number-string", "1 === \"1\";", true),
        new("equality.number-string-loose", "1 == \"1\";", true),
        new("equality.number-string-not-equal", "1 != \"1\";", true),
        new("equality.string-number-strict-not-equal", "\"1\" !== 1;", true),
        new("equality.true-false", "true === false;", true),
        new("equality.number-literals-disjoint", "1 === 2;", true),
        new("equality.string-literals-disjoint", "\"a\" === \"b\";", true),
        new("equality.boolean-number", "true === 1;", true),
        new("equality.union-boolean-disjoint", "let x: number | string = 0 ? 1 : \"a\"; x === true;", true),
        new("equality.unicode-range", "/*中文😀*/ 1 === \"1\";", true),
        new("equality.unicode-string", "\"é\" === \"x\";", true),
        new("equality.nan-global", "let NaN = 0; NaN === NaN;", true),
        new("equality.nan-parenthesized", "let NaN = 0; (NaN) !== NaN;", true),
        new("equality.nan-related-suggestion", "let NaN = 0; let x = 1; (NaN) === (x);", true),
        new("equality.number-related-suggestion", "let NaN = 0; let x = 1; x !== NaN;", true),
        new("equality.nan-shadowed-local", "let NaN = 0; { let NaN = 0; NaN === NaN; }", false),
        new("relational.numbers", "1 < 2;", false),
        new("relational.strings", "\"a\" < \"b\";", false),
        new("relational.numbers-le", "1 <= 2;", false),
        new("relational.bigints", "1n < 2n;", false),
        new("relational.bigint-number", "1n < 2;", false),
        new("relational.union-overlap", "let x: 1 | \"a\" = 0 ? 1 : \"a\"; x < \"b\";", false),
        new("relational.number-string", "1 < \"1\";", true),
        new("relational.string-number", "\"a\" > 2;", true),
        new("relational.booleans", "true < false;", false),
        new("relational.boolean-number", "true < 1;", true),
        new("relational.number-boolean", "1 <= true;", true),
        new("relational.bigint-string", "1n >= \"1\";", true),
        new("relational.union-boolean-disjoint", "let x: number | string = 0 ? 1 : \"a\"; x < true;", true),
        new("plus.numbers", "1 + 2;", false),
        new("plus.string-number", "\"a\" + 1;", false),
        new("plus.boolean-string", "true + \"x\";", false),
        new("plus.bigints", "1n + 2n;", false),
        new("plus.any", "let a: any = 1; a + true;", false),
        new("plus.booleans", "true + false;", true),
        new("plus.number-boolean", "1 + true;", true),
        new("plus.boolean-literal-addition", "false + false;", true),
        new("plus.bigint-number", "1n + 1;", true),
        new("plus.null-number", "null + 1;", true),
        new("arithmetic.bigint-multiply", "1n * 2n;", false),
        new("arithmetic.bigint-exponent-es2022", "2n ** 3n;", false),
        new("arithmetic.number-bitwise", "1 & 2;", false),
        new("arithmetic.number-subtract-boolean", "1 - true;", true),
        new("arithmetic.boolean-multiply", "true * 1;", true),
        new("arithmetic.bigint-subtract-number", "1n - 2;", true),
        new("arithmetic.bigint-unsigned-shift", "1n >>> 1n;", true),
        new("arithmetic.boolean-bitwise-and", "true & false;", true),
        new("arithmetic.boolean-bitwise-or", "true | true;", true),
        new("arithmetic.boolean-bitwise-xor", "true ^ false;", true),
        new("logical.numbers", "1 && 2;", false),
        new("logical.fallback", "0 || 2;", false),
        new("comma.single", "1, 2;", true),
        new("comma.parenthesized", "(1, 2);", true),
        new("comma.string-literal", "\"x\", 2;", true),
        new("comma.binary-left", "(1 + 2, 3);", true),
        new("comma.not-left", "(!true, 2);", true),
        new("comma.negative-left", "(-1, 2);", true),
        new("comma.shift-left", "(1 << 2, 3);", true),
        new("comma.nested-parentheses", "((1), 2);", true),
        new("comma.nested-comma", "(1, (2, 3));", true),
        new("comma.identifier-read", "let x: number = 0; (x, 2);", true),
        new("comma.typeof", "(typeof 1, 2);", true),
        new("comma.nonnull", "(null!, 2);", true),
        new("comma.unicode-range", "/*中文😀*/ (1, 2);", true),
        new("comma.postfix-side-effect", "let x: number = 0; (x++, 2);", false),
        new("comma.prefix-side-effect", "let x: number = 0; (--x, 2);", false),
        new("shift.simplify", "1 << 32;", false),
        new("assignment.equals-number", "let x: number = 1; x = 2;", false),
        new("assignment.equals-mismatch", "let x: number = 1; x = \"two\";", true),
        new("assignment.plus-equals-number", "let x: number = 1; x += 2;", false),
        new("assignment.plus-equals-string", "let x: string = \"a\"; x += 1;", false),
        new("assignment.plus-equals-mismatch", "let x: number = 1; x += \"a\";", true),
        new("assignment.minus-equals-number", "let x: number = 1; x -= 2;", false),
        new("assignment.minus-equals-boolean", "let x: number = 1; x -= true;", true),
        new("assignment.bigint-minus-equals", "let x: bigint = 1n; x -= 2n;", false),
        new("assignment.bigint-mixed-compound", "let x: bigint = 1n; let y: number = 1; x -= y;", true),
        new("assignment.logical-and-equals", "let x: number = 1; x &&= 2;", false),
        new("assignment.logical-or-equals", "let x: number | null = null; x ||= 2;", false),
        new("assignment.nullish-equals-valid", "let x: number | null = null; x ??= 2;", false),
        new("assignment.const-reassign", "const x = 1; x = 2;", true),
        new("assignment.const-increment", "const x = 1; x++;", true),
        new("assignment.postfix-valid", "let x: number = 1; x++;", false),
        new("assignment.prefix-valid", "let x: number = 1; ++x;", false),
        new("nullish.number", "1 ?? 2;", true),
        new("nullish.string", "\"x\" ?? \"y\";", true),
        new("nullish.boolean", "true ?? false;", true),
        new("nullish.null", "null ?? 2;", true),
        new("nullish.null-both", "null ?? null;", true),
        new("nullish.nested-always", "(null ?? 2) ?? 3;", true),
        new("nullish.mix-or-left", "1 || 2 ?? 3;", true),
        new("nullish.mix-and-left", "1 && 2 ?? 3;", true),
        new("nullish.mix-and-zero", "0 && 1 ?? 2;", true),
        new("nullish.mix-or-right", "1 ?? 2 || 3;", true),
        new("nullish.mix-and-right", "1 ?? 2 && 3;", true),
        new("nullish.parenthesized-right", "1 ?? (2 || 3);", true),
        new("nullish.nullable-variable", "let x: number | null = null; x ?? 2;", false),
        new("nullish.undefined-variable", "let x: number | undefined = undefined; x ?? 2;", false),
        new("nullish.conditional-left", "(0 ? null : 1) ?? 2;", false),
        new("nullish.assign-number", "1 ??= 2;", true),
        new("nullish.assign-null", "null ??= 2;", true),
        new("nullish.unicode-range", "/*中文😀*/ 1 ?? 2;", true),
        new("in.string-object", "const has: boolean = \"x\" in { x: 1 };", false),
        new("in.number-object", "1 in { 1: true };", false),
        new("in.symbol-object", "declare let key: symbol; key in {};", false),
        new("in.left-property", "let o: { x: number } = { x: 1 }; o.x in {};", false),
        new("in.optional-property", "let o: { x?: number } = {}; \"x\" in o;", false),
        new("in.array-object", "let values: number[] = []; \"length\" in values;", false),
        new("in.any-both", "let x: any; x in x;", false),
        new("in.function-object", "\"name\" in (() => 1);", false),
        new("in.never-left", "declare let x: never; x in {};", false),
        new("in.never-right", "declare let x: never; \"a\" in x;", false),
        new("in.empty-direct", "const x: {} = {}; \"x\" in x;", false),
        new("in.number-right", "const has: boolean = 1 in 2;", true),
        new("in.string-number-right", "\"x\" in 1;", true),
        new("in.string-boolean-right", "\"x\" in true;", true),
        new("in.bigint-left", "1n in {};", true),
        new("in.bigint-right", "\"x\" in 1n;", true),
        new("in.boolean-left-literal", "true in {};", true),
        new("in.boolean-left-variable", "let key: boolean = true; key in {};", true),
        new("in.boolean-right-variable", "let value: boolean = true; \"x\" in value;", true),
        new("in.both-invalid-order", "let key: boolean = true; let value: number = 1; key in value;", true),
        new("in.unknown-left", "let x: unknown; x in {};", true),
        new("in.unknown-identifier-unicode", "let 变量: unknown; 变量 in {};", true),
        new("in.unknown-right", "let o: unknown; \"a\" in o;", true),
        new("in.unknown-property-left", "declare let o: { x: unknown }; o.x in {};", true),
        new("in.unknown-long-property-left", "declare let obj: { aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa: unknown }; obj.aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa in {};", true),
        new("in.null-left-literal", "null in {};", true),
        new("in.null-right-literal", "\"x\" in null;", true),
        new("in.undefined-left-literal", "undefined in {};", true),
        new("in.nullable-right", "let x: { a: 1 } | null = null; \"a\" in x;", true),
        new("in.nullable-left", "let x: string | undefined = undefined; x in {};", true),
        new("in.nullable-property-left", "let o: { x: string | null } = { x: null }; o.x in {};", true),
        new("in.nullable-numeric-right", "declare let o: number | null; \"a\" in o;", true),
        new("in.union-right-number", "let x: { a: 1 } | number = 1; \"a\" in x;", true),
        new("in.declared-union-left", "declare let k: string | number | boolean; k in {};", true),
        new("in.declared-union-right", "declare let o: { a: 1 } | number | boolean; \"a\" in o;", true),
        new("in.property-right-number", "let o: { x: number } = { x: 1 }; \"x\" in o.x;", true),
        new("in.unicode-range", "/*中文😀*/ 1 in 2;", true),
        new("delete.optional-property", "const value: { x?: number } = {}; const ok: boolean = delete value.x;", false),
        new("delete.optional-index", "let o: { x?: number } = {}; delete o[\"x\"];", false),
        new("delete.optional-parenthesized", "let o: { x?: number } = {}; delete (o.x);", false),
        new("delete.optional-chain", "let o: { x?: number } = {}; delete o?.x;", false),
        new("delete.union-undefined", "let o: { x: number | undefined } = { x: 1 }; delete o.x;", false),
        new("delete.any-property", "let o: { x: any } = { x: 1 }; delete o.x;", false),
        new("delete.unknown-property", "let o: { x: unknown } = { x: 1 }; delete o.x;", false),
        new("delete.never-property", "declare let o: { x: never }; delete o.x;", false),
        new("delete.nested-optional", "let o: { readonly x: { y?: number } } = { x: {} }; delete o.x.y;", false),
        new("delete.exported-optional", "export let o: { x?: number } = {}; delete o.x;", false),
        new("delete.union-optional", "declare let o: { x?: number } | { x?: number }; delete o.x;", false),
        new("delete.required-property", "let o: { x: number } = { x: 1 }; delete o.x;", true),
        new("delete.required-union-null", "let o: { x: number | null } = { x: null }; delete o.x;", true),
        new("delete.required-object-property", "let o: { x: { a: number } } = { x: { a: 1 } }; delete o.x;", true),
        new("delete.readonly-optional", "let o: { readonly x?: number } = {}; delete o.x;", true),
        new("delete.readonly-required", "let o: { readonly x: number } = { x: 1 }; delete o.x;", true),
        new("delete.readonly-index-property", "let o: { readonly x?: number } = {}; delete o[\"x\"];", true),
        new("delete.union-readonly", "declare let o: { readonly x?: number } | { readonly x?: number }; delete o.x;", true),
        new("delete.class-readonly", "class C { readonly x?: number; } let c = new C(); delete c.x;", true),
        new("delete.inherited-readonly", "interface A { readonly x?: number; } interface B extends A { y?: number; } let b: B = { y: 1 }; delete b.x;", true),
        new("delete.identifier", "let x = 1; delete x;", true),
        new("delete.literal", "delete 1;", true),
        new("delete.call", "declare function f(): { x?: number }; delete f();", true),
        new("delete.binary", "delete (1 < 2);", true),
        new("delete.missing-property", "let o: { x?: number } = {}; delete o.y;", true),
        new("delete.unicode-range", "/*中文😀*/ let o: { readonly x?: number } = {}; delete o.x;", true),
    ];

    private static string ResolveUpstreamInternal(string[] args)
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

        string fullPath = Path.GetFullPath(
            explicitPath ?? Path.Combine("..", "upstream", "tsc", "internal"));
        if (File.Exists(Path.Combine(fullPath, "compiler", "program.go")))
        {
            return fullPath;
        }

        string nested = Path.Combine(fullPath, "internal");
        if (File.Exists(Path.Combine(nested, "compiler", "program.go")))
        {
            return nested;
        }

        throw new DirectoryNotFoundException(
            $"Upstream internal compiler sources were not found under '{fullPath}'.");
    }

    private static Snapshot RunSourceChecker(string source)
    {
        SourceCheckResult result = SourceChecker.CheckSourceFile(source, SourceFileName, ScriptKind.TS);
        string status = result.Status switch
        {
            SourceCheckStatus.Succeeded => "success",
            SourceCheckStatus.SyntaxErrors => "syntax",
            SourceCheckStatus.SemanticErrors => "semantic",
            SourceCheckStatus.Unsupported => "unsupported",
            _ => throw new InvalidOperationException($"Unknown SourceChecker status '{result.Status}'."),
        };

        var diagnostics = new DiagnosticSnapshot[result.Diagnostics.Count];
        for (int index = 0; index < result.Diagnostics.Count; index++)
        {
            SourceCheckDiagnostic diagnostic = result.Diagnostics[index];
            var related = new RelatedSnapshot[diagnostic.RelatedInformation.Count];
            for (int relatedIndex = 0; relatedIndex < related.Length; relatedIndex++)
            {
                SourceCheckDiagnostic item = diagnostic.RelatedInformation[relatedIndex];
                related[relatedIndex] = new RelatedSnapshot(
                    item.Code,
                    (int)item.Category,
                    item.Range.Pos,
                    item.Range.End,
                    item.Message);
            }

            diagnostics[index] = new DiagnosticSnapshot(
                diagnostic.Code,
                (int)diagnostic.Category,
                diagnostic.Range.Pos,
                diagnostic.Range.End,
                diagnostic.Message,
                related);
        }

        return new Snapshot(status, diagnostics, string.Empty);
    }

    private static Snapshot ConvertGoResponse(GoResponse response)
    {
        var diagnostics = new DiagnosticSnapshot[response.Diagnostics.Length];
        for (int index = 0; index < diagnostics.Length; index++)
        {
            GoDiagnostic diagnostic = response.Diagnostics[index];
            var related = new RelatedSnapshot[diagnostic.Related.Length];
            for (int relatedIndex = 0; relatedIndex < related.Length; relatedIndex++)
            {
                GoRelatedDiagnostic item = diagnostic.Related[relatedIndex];
                related[relatedIndex] = new RelatedSnapshot(
                    item.Code,
                    item.Category,
                    item.Pos,
                    item.End,
                    item.Message);
            }

            diagnostics[index] = new DiagnosticSnapshot(
                diagnostic.Code,
                diagnostic.Category,
                diagnostic.Pos,
                diagnostic.End,
                diagnostic.Message,
                related);
        }

        return new Snapshot(response.Status, diagnostics, response.Error);
    }

    private static string? ValidateGoPolarity(BinaryCase item, Snapshot go)
    {
        if (go.Status == "error")
        {
            return $"Go oracle error: {go.Error}";
        }

        if (go.Status is not ("success" or "semantic"))
        {
            return $"Go oracle returned unexpected status '{go.Status}'.";
        }

        if (item.ExpectErrors)
        {
            return go.Status == "semantic" && go.Diagnostics.Length != 0
                ? null
                : $"Fixture expects semantic errors, but Go returned {go.Status} with {go.Diagnostics.Length} diagnostic(s).";
        }

        return go.Status == "success" && go.Diagnostics.Length == 0
            ? null
            : $"Fixture expects success, but Go returned {go.Status} with {go.Diagnostics.Length} diagnostic(s).";
    }

    private static string? FirstDifference(Snapshot csharp, Snapshot go)
    {
        if (!string.Equals(csharp.Status, go.Status, StringComparison.Ordinal))
        {
            return $"status differs: C#={csharp.Status}, Go={go.Status}.";
        }

        if (csharp.Diagnostics.Length != go.Diagnostics.Length)
        {
            return $"diagnostic count differs: C#={csharp.Diagnostics.Length}, Go={go.Diagnostics.Length}.";
        }

        for (int index = 0; index < csharp.Diagnostics.Length; index++)
        {
            DiagnosticSnapshot left = csharp.Diagnostics[index];
            DiagnosticSnapshot right = go.Diagnostics[index];
            if (left.Code != right.Code ||
                left.Category != right.Category ||
                left.Pos != right.Pos ||
                left.End != right.End ||
                !string.Equals(left.Message, right.Message, StringComparison.Ordinal))
            {
                return FormattableString.Invariant(
                    $"diagnostic {index} differs: C#=TS{left.Code}:[{left.Pos},{left.End}) {left.Message} | Go=TS{right.Code}:[{right.Pos},{right.End}) {right.Message}");
            }

            if (left.Related.Length != right.Related.Length)
            {
                return $"diagnostic {index} related count differs: C#={left.Related.Length}, Go={right.Related.Length}.";
            }

            for (int relatedIndex = 0; relatedIndex < left.Related.Length; relatedIndex++)
            {
                RelatedSnapshot leftRelated = left.Related[relatedIndex];
                RelatedSnapshot rightRelated = right.Related[relatedIndex];
                if (leftRelated.Code != rightRelated.Code ||
                    leftRelated.Category != rightRelated.Category ||
                    leftRelated.Pos != rightRelated.Pos ||
                    leftRelated.End != rightRelated.End ||
                    !string.Equals(leftRelated.Message, rightRelated.Message, StringComparison.Ordinal))
                {
                    return FormattableString.Invariant(
                        $"diagnostic {index} related {relatedIndex} differs: C#=TS{leftRelated.Code}:[{leftRelated.Pos},{leftRelated.End}) {leftRelated.Message} | Go=TS{rightRelated.Code}:[{rightRelated.Pos},{rightRelated.End}) {rightRelated.Message}");
                }
            }
        }

        return null;
    }

    private static string FormatFailure(
        BinaryCase item,
        Snapshot csharp,
        Snapshot go,
        string problem) =>
        $"FAIL {item.Id}: {problem}\n  source: {item.Source.Replace("\r", string.Empty, StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal)}" +
        $"\n  C#: {Describe(csharp)}\n  Go: {Describe(go)}";

    private static string Describe(Snapshot snapshot)
    {
        string status = snapshot.Status == "unsupported" && snapshot.Diagnostics.Length != 0
            ? snapshot.Diagnostics[^1].Message
            : snapshot.Status;
        string diagnostics = string.Join(
            "; ",
            snapshot.Diagnostics.Select(diagnostic =>
                FormattableString.Invariant(
                    $"TS{diagnostic.Code}:[{diagnostic.Pos},{diagnostic.End}) {diagnostic.Message}")));
        return diagnostics.Length == 0 ? status : status + " " + diagnostics;
    }

    private static async Task<GoResponse[]> RunGoOracleAsync(string upstreamInternal, BinaryCase[] cases)
    {
        string upstreamRoot = Directory.GetParent(upstreamInternal)?.FullName
            ?? throw new InvalidDataException("Upstream internal directory has no parent.");
        string goSumPath = Path.Combine(upstreamRoot, "go.sum");
        string oraclePath = Path.Combine(AppContext.BaseDirectory, "oracle.go");
        if (!File.Exists(goSumPath))
        {
            throw new FileNotFoundException("Upstream go.sum was not found.", goSumPath);
        }

        if (!File.Exists(oraclePath))
        {
            throw new FileNotFoundException("Checkbinary Go oracle source was not found.", oraclePath);
        }

        string tempDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-checkbinary-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(tempDirectory);
        try
        {
            File.Copy(oraclePath, Path.Combine(tempDirectory, "main.go"));
            File.Copy(goSumPath, Path.Combine(tempDirectory, "go.sum"));
            await File.WriteAllTextAsync(
                Path.Combine(tempDirectory, "go.mod"),
                "module github.com/microsoft/TypeScript/tsc/checkbinaryoracle\n\n" +
                "go 1.27\n\n" +
                "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
                $"replace github.com/microsoft/TypeScript/tsc => {upstreamRoot.Replace('\\', '/')}\n",
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            GoRequest[] requests = cases
                .Select(item => new GoRequest(item.Id, item.Source))
                .ToArray();
            string goExecutable = ResolveGo1274Executable();
            string output = await RunProcessAsync(
                goExecutable,
                ["run", "-mod=mod", "."],
                tempDirectory,
                new Dictionary<string, string>
                {
                    ["GOTOOLCHAIN"] = Path.IsPathRooted(goExecutable) ? "local" : "go1.27.4",
                    ["GOWORK"] = "off",
                    ["GOPROXY"] = "off",
                    ["GOSUMDB"] = "off",
                },
                JsonSerializer.Serialize(requests, JsonOptions));
            GoResponse[]? responses = JsonSerializer.Deserialize<GoResponse[]>(output, JsonOptions);
            return responses ?? throw new InvalidDataException("Go oracle returned an empty response payload.");
        }
        finally
        {
            Directory.Delete(tempDirectory, recursive: true);
        }
    }

    private static string ResolveGo1274Executable()
    {
        string? configured = Environment.GetEnvironmentVariable("TSCS_GO1274");
        if (!string.IsNullOrEmpty(configured) && File.Exists(configured))
        {
            return configured;
        }

        string goOs = OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "darwin" : "linux";
        string goArch = RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 => "amd64",
            Architecture.Arm64 => "arm64",
            Architecture.X86 => "386",
            Architecture.Arm => "arm",
            _ => RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant(),
        };
        string executableName = OperatingSystem.IsWindows() ? "go.exe" : "go";
        string toolchainRelative = Path.Combine(
            "golang.org",
            $"toolchain@v0.0.1-go1.27.4.{goOs}-{goArch}",
            "bin",
            executableName);
        var moduleCaches = new List<string>();
        string? configuredCache = Environment.GetEnvironmentVariable("GOMODCACHE");
        if (!string.IsNullOrEmpty(configuredCache))
        {
            moduleCaches.Add(configuredCache);
        }

        string? goPath = Environment.GetEnvironmentVariable("GOPATH");
        if (!string.IsNullOrEmpty(goPath))
        {
            foreach (string root in goPath.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                moduleCaches.Add(Path.Combine(root, "pkg", "mod"));
            }
        }

        string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrEmpty(userProfile))
        {
            moduleCaches.Add(Path.Combine(userProfile, "go", "pkg", "mod"));
        }

        foreach (string cache in moduleCaches)
        {
            string candidate = Path.Combine(cache, toolchainRelative);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return "go";
    }

    private static async Task<string> RunProcessAsync(
        string fileName,
        IEnumerable<string> arguments,
        string workingDirectory,
        IReadOnlyDictionary<string, string> environment,
        string standardInput)
    {
        var startInfo = new ProcessStartInfo(fileName)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (string argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        foreach (KeyValuePair<string, string> item in environment)
        {
            startInfo.Environment[item.Key] = item.Value;
        }

        using var process = new Process { StartInfo = startInfo };
        if (!process.Start())
        {
            throw new InvalidOperationException("Failed to start the Go oracle process.");
        }

        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = process.StandardError.ReadToEndAsync();
        await process.StandardInput.WriteAsync(standardInput);
        process.StandardInput.Close();

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(GoTimeoutSeconds));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException($"Go oracle exceeded {GoTimeoutSeconds} seconds and was terminated.");
        }

        string stdout = await stdoutTask;
        string stderr = await stderrTask;
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"Go oracle exited with code {process.ExitCode}.\n{stderr}");
        }

        return stdout;
    }
}
