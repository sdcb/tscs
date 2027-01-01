// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7,
// internal/parser/parser.go, internal/parser/utilities.go, internal/ast/ast_generated.go,
// and internal/ast/utilities.go. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: compiles the real C# modifier slice and compares it with extracted Go functions.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using AstHelpers = TypeScriptCS.Ast.Ast;
using TypeScriptCS.Ast;
using TypeScriptCS.Core;
using TypeScriptCS.Parser;
using TypeScriptCS.Scanner;
using TypeScriptCS.TsPath;

namespace ModifiersVerifier;

internal static class Program
{
    private enum ModifierOperation
    {
        ParseModifiers = 1,
        ParseModifiersEx = 2,
        TryParseModifier = 3,
        ParseContextualModifier = 4,
        ParseAnyContextualModifier = 5,
        NextTokenCanFollowModifier = 6,
        NextTokenCanFollowDefaultKeyword = 7,
        NextTokenIsClassKeywordOnSameLine = 8,
        NextTokenIsFunctionKeywordOnSameLine = 9,
        NextTokenCanFollowExportModifier = 10,
        NextTokenIsOnSameLineAndCanFollowModifier = 11,
        NextTokenIsOpenBrace = 12,
        ParseModifiersForConstructorType = 13,
        ParseModifiersForArrowFunction = 14,
    }

    private sealed record CaseSpec(
        string Name,
        string Source,
        ModifierOperation Operation,
        Kind ArgumentKind = Kind.Unknown,
        bool Flag1 = false,
        bool Flag2 = false,
        bool Flag3 = false,
        NodeFlags ContextFlags = NodeFlags.None,
        bool HasParseError = false,
        bool RealDecoratorOracle = false);

    private sealed record DecoratorOracleInput(
        string Name,
        string Source,
        bool Flag1,
        bool Flag2,
        bool Flag3,
        uint ContextFlags,
        bool HasParseError);

    private sealed class DecoratorOracleResult
    {
        public string Name { get; set; } = string.Empty;
        public string Output { get; set; } = string.Empty;
        public string Error { get; set; } = string.Empty;
    }

    private readonly record struct ScannedToken(short Kind, int FullStart, bool PrecedingLineBreak);

    private sealed class Outcome
    {
        internal bool BoolResult;
        internal Node? Node;
        internal ModifierList? List;
    }

    private static async Task<int> Main(string[] args)
    {
        try
        {
            string internalDirectory = ResolveInternalDirectory(args);
            CaseSpec[] cases = CreateCases();
            CaseSpec[] extractedCases = cases.Where(static testCase => !testCase.RealDecoratorOracle).ToArray();
            CaseSpec[] decoratorCases = cases.Where(static testCase => testCase.RealDecoratorOracle).ToArray();
            VerifyDirectBehavior();

            string oracleSource = BuildOracleSource(internalDirectory, extractedCases);
            string goOutput = await RunGoOracleAsync(internalDirectory, oracleSource);
            VerifyDifferentialOutput(extractedCases, goOutput);
            await VerifyRealDecoratorDifferentialAsync(internalDirectory, decoratorCases);

            await Console.Out.WriteLineAsync(
                $"PASS {cases.Length} Go differential cases ({decoratorCases.Length} real upstream decorator cases) and direct C# modifier invariant checks");
            return 0;
        }
        catch (Exception exception)
        {
            await Console.Error.WriteLineAsync(exception.Message);
            return 1;
        }
    }

    private static string ResolveInternalDirectory(string[] args)
    {
        string? internalDirectory = null;
        for (int index = 0; index < args.Length; index++)
        {
            if (args[index] == "--upstream" && index + 1 < args.Length)
            {
                internalDirectory = args[++index];
            }
            else
            {
                throw new ArgumentException($"Unknown argument '{args[index]}'. Usage: --upstream <tsc/internal>");
            }
        }

        internalDirectory ??= Path.Combine(
            Directory.GetCurrentDirectory(),
            ".reference",
            "TypeScript",
            "tsc",
            "internal");
        internalDirectory = Path.GetFullPath(internalDirectory);
        foreach (string relativePath in new[]
        {
            Path.Combine("ast", "kind_generated.go"),
            Path.Combine("ast", "ast_generated.go"),
            Path.Combine("ast", "modifierflags.go"),
            Path.Combine("ast", "utilities.go"),
            Path.Combine("core", "text.go"),
            Path.Combine("parser", "parser.go"),
            Path.Combine("parser", "utilities.go"),
        })
        {
            string path = Path.Combine(internalDirectory, relativePath);
            if (!File.Exists(path))
            {
                throw new FileNotFoundException($"Upstream file not found: {path}");
            }
        }

        return internalDirectory;
    }

    private static CaseSpec[] CreateCases()
    {
        var cases = new List<CaseSpec>();

        void Add(
            string name,
            string source,
            ModifierOperation operation,
            Kind argumentKind = Kind.Unknown,
            bool flag1 = false,
            bool flag2 = false,
            bool flag3 = false,
            NodeFlags contextFlags = NodeFlags.None,
            bool hasParseError = false,
            bool realDecoratorOracle = false)
        {
            cases.Add(new CaseSpec(
                name,
                source,
                operation,
                argumentKind,
                flag1,
                flag2,
                flag3,
                contextFlags,
                hasParseError,
                realDecoratorOracle));
        }

        Add("pm-export-default-class", "export default class C", ModifierOperation.ParseModifiers);
        Add("pm-export-default-abstract-class", "export default abstract class C", ModifierOperation.ParseModifiers);
        Add("pm-export-default-async-function", "export default async function f() {}", ModifierOperation.ParseModifiers);
        Add("pm-export-default-interface", "export default interface I {}", ModifierOperation.ParseModifiers);
        Add("pm-export-default-at", "export default @dec class C", ModifierOperation.ParseModifiers);
        Add("pm-export-at", "export @dec class C", ModifierOperation.ParseModifiers);
        Add("pm-export-type-alias", "export type X = number", ModifierOperation.ParseModifiers);
        Add("pm-export-type-braces", "export type { A }", ModifierOperation.ParseModifiers);
        Add("pm-export-star", "export * from \"m\"", ModifierOperation.ParseModifiers);
        Add("pm-export-as-namespace", "export as namespace N", ModifierOperation.ParseModifiers);
        Add("pm-export-newline-class", "export\nclass C", ModifierOperation.ParseModifiers);
        Add("pm-export-newline-star", "export\n* from \"m\"", ModifierOperation.ParseModifiers);
        Add("pm-export-braces", "export {} from \"m\"", ModifierOperation.ParseModifiers);
        Add("pm-default-class", "default class C", ModifierOperation.ParseModifiers);
        Add("pm-default-abstract-class", "default abstract class C", ModifierOperation.ParseModifiers);
        Add("pm-default-abstract-linebreak", "default abstract\nclass C", ModifierOperation.ParseModifiers);
        Add("pm-default-async-function", "default async function f() {}", ModifierOperation.ParseModifiers);
        Add("pm-default-async-linebreak", "default async\nfunction f() {}", ModifierOperation.ParseModifiers);
        Add("pm-default-function", "default function f() {}", ModifierOperation.ParseModifiers);
        Add("pm-default-interface", "default interface I {}", ModifierOperation.ParseModifiers);
        Add("pm-default-at", "default @dec class C", ModifierOperation.ParseModifiers);
        Add("pm-default-const", "default const enum E {}", ModifierOperation.ParseModifiers);
        Add("pm-static-property", "static foo", ModifierOperation.ParseModifiers);
        Add("pm-static-static-property", "static static foo", ModifierOperation.ParseModifiers);
        Add("pm-static-linebreak", "static\nfoo", ModifierOperation.ParseModifiers);
        Add("pm-static-block", "static { }", ModifierOperation.ParseModifiers);
        Add("pm-get-property", "get foo", ModifierOperation.ParseModifiers);
        Add("pm-set-computed", "set [x]", ModifierOperation.ParseModifiers);
        Add("pm-get-linebreak", "get\nfoo", ModifierOperation.ParseModifiers);
        Add("pm-get-semicolon", "get ;", ModifierOperation.ParseModifiers);
        Add("pm-public-property", "public x", ModifierOperation.ParseModifiers);
        Add("pm-public-linebreak", "public\nx", ModifierOperation.ParseModifiers);
        Add("pm-public-brace", "public {}", ModifierOperation.ParseModifiers);
        Add("pm-public-bracket", "public [x]", ModifierOperation.ParseModifiers);
        Add("pm-public-star", "public *x", ModifierOperation.ParseModifiers);
        Add("pm-public-dotdotdot", "public ...x", ModifierOperation.ParseModifiers);
        Add("pm-public-number", "public 123", ModifierOperation.ParseModifiers);
        Add("pm-public-string", "public \"x\"", ModifierOperation.ParseModifiers);
        Add("pm-public-bigint", "public 1n", ModifierOperation.ParseModifiers);
        Add("pm-public-semicolon", "public ;", ModifierOperation.ParseModifiers);
        Add("pm-public-at", "public @x", ModifierOperation.ParseModifiers);
        Add("pm-const-enum", "const enum E", ModifierOperation.ParseModifiers);
        Add("pm-const-newline-enum", "const\nenum E", ModifierOperation.ParseModifiers);
        Add("pm-const-identifier", "const x", ModifierOperation.ParseModifiers);
        Add("pm-const-newline-identifier", "const\nx", ModifierOperation.ParseModifiers);
        Add("pm-const-brace", "const { x }", ModifierOperation.ParseModifiers);
        Add("pm-abstract-class", "abstract class C", ModifierOperation.ParseModifiers);
        Add("pm-abstract-linebreak-class", "abstract\nclass C", ModifierOperation.ParseModifiers);
        Add("pm-declare-namespace", "declare namespace N {}", ModifierOperation.ParseModifiers);
        Add(
            "pm-long-chain",
            "public private protected readonly override abstract accessor async declare in out static export x",
            ModifierOperation.ParseModifiers);
        Add("pm-linebreak-chain", "public\nprivate x", ModifierOperation.ParseModifiers);
        Add("pm-double-export", "export export x", ModifierOperation.ParseModifiers);
        Add("pm-export-default-export", "export default export class", ModifierOperation.ParseModifiers);
        Add("pm-export-type-class", "export type class", ModifierOperation.ParseModifiers);
        Add("pm-utf8-trivia", "  export /*é*/ default\n  class C", ModifierOperation.ParseModifiers);
        Add("pm-comment-linebreak", "export /*\n*/ default class C", ModifierOperation.ParseModifiers);
        Add("pm-line-comment", "export // c\n default class C", ModifierOperation.ParseModifiers);
        Add("pm-public-utf8-comment", "public /*é*/ x", ModifierOperation.ParseModifiers);
        Add("pm-public-comment-linebreak", "public /*\n*/ x", ModifierOperation.ParseModifiers);
        Add("pm-default-linebreak-before-abstract", "export default /*\n*/ abstract class C", ModifierOperation.ParseModifiers);
        Add("pm-default-linebreak-abstract-class", "export default abstract /*\n*/ class C", ModifierOperation.ParseModifiers);
        Add("pm-default-linebreak-async-function", "export default async /*\n*/ function f() {}", ModifierOperation.ParseModifiers);

        Add("pme-allow-export-default", "export default class C", ModifierOperation.ParseModifiersEx, flag1: true);
        Add("pme-permit-const-identifier", "const x", ModifierOperation.ParseModifiersEx, flag1: true, flag2: true);
        Add("pme-permit-const-linebreak", "const\nx", ModifierOperation.ParseModifiersEx, flag1: true, flag2: true);
        Add("pme-permit-const-enum", "const enum E", ModifierOperation.ParseModifiersEx, flag1: true, flag2: true);
        Add("pme-permit-const-comment-linebreak", "const /*\n*/ enum E", ModifierOperation.ParseModifiersEx, flag1: true, flag2: true);
        Add("pme-const-enum-disallowed", "const enum E", ModifierOperation.ParseModifiersEx, flag1: true);
        Add("pme-const-linebreak-enum-disallowed", "const\nenum E", ModifierOperation.ParseModifiersEx, flag1: true);
        Add("pme-const-identifier-disallowed", "const x", ModifierOperation.ParseModifiersEx, flag1: true);
        Add("pme-stop-static-block", "static { }", ModifierOperation.ParseModifiersEx, flag3: true);
        Add("pme-stop-static-linebreak-block", "static\n{ }", ModifierOperation.ParseModifiersEx, flag3: true);
        Add("pme-stop-static-property", "static foo", ModifierOperation.ParseModifiersEx, flag3: true);
        Add("pme-stop-after-export", "export static { }", ModifierOperation.ParseModifiersEx, flag3: true);
        Add("pme-stop-second-static-block", "static static { }", ModifierOperation.ParseModifiersEx, flag3: true);
        Add("pme-double-static-property", "static static foo", ModifierOperation.ParseModifiersEx, flag1: true);
        Add("pme-all-options-class", "export default class C", ModifierOperation.ParseModifiersEx, flag1: true, flag2: true, flag3: true);
        Add("pme-context-and-error", "export default class C", ModifierOperation.ParseModifiersEx, contextFlags: NodeFlags.AwaitContext | NodeFlags.YieldContext, hasParseError: true);
        Add("pme-decorator-leading", "@dec class C", ModifierOperation.ParseModifiersEx, flag1: true, realDecoratorOracle: true);
        Add("pme-decorator-trailing-after-export", "export @dec class C", ModifierOperation.ParseModifiersEx, flag1: true, realDecoratorOracle: true);
        Add("pme-decorator-after-export-default", "export default @dec class C", ModifierOperation.ParseModifiersEx, flag1: true, realDecoratorOracle: true);
        Add("pme-decorator-before-export-default", "@dec export default class C", ModifierOperation.ParseModifiersEx, flag1: true, realDecoratorOracle: true);
        Add("pme-decorator-multiple-and-call", "@first @second.member @factory(1, \"x\") class C", ModifierOperation.ParseModifiersEx, flag1: true, realDecoratorOracle: true);
        Add("pme-decorator-type-arguments", "@factory<string>(1) class C", ModifierOperation.ParseModifiersEx, flag1: true, realDecoratorOracle: true);
        Add("pme-decorator-computed-boundary", "@dec [computed]()", ModifierOperation.ParseModifiersEx, flag1: true, realDecoratorOracle: true);
        Add("pme-decorator-before-and-after-export", "@before export @after class C", ModifierOperation.ParseModifiersEx, flag1: true, realDecoratorOracle: true);
        Add("pme-decorator-stop-after-trailing-modifier", "export @dec default @late class C", ModifierOperation.ParseModifiersEx, flag1: true, realDecoratorOracle: true);
        Add("pme-decorator-utf8", "/*é*/ @外层(\"值\") class 类型", ModifierOperation.ParseModifiersEx, flag1: true, realDecoratorOracle: true);
        Add("pme-decorator-permit-const", "@dec const enum E", ModifierOperation.ParseModifiersEx, flag1: true, flag2: true, realDecoratorOracle: true);
        Add("pme-decorator-context-error", "@dec class C", ModifierOperation.ParseModifiersEx, flag1: true, contextFlags: NodeFlags.AwaitContext | NodeFlags.YieldContext, hasParseError: true, realDecoratorOracle: true);
        Add("pme-decorator-invalid-target-token", "@dec x", ModifierOperation.ParseModifiersEx, flag1: true, realDecoratorOracle: true);

        Add("tpm-duplicate-static", "static foo", ModifierOperation.TryParseModifier, flag1: true);
        Add("tpm-stop-static-block", "static { }", ModifierOperation.TryParseModifier, flag3: true);
        Add("tpm-static-ok", "static static foo", ModifierOperation.TryParseModifier);
        Add("tpm-const-permitted", "const x", ModifierOperation.TryParseModifier, flag2: true);
        Add("tpm-const-permitted-linebreak", "const\nx", ModifierOperation.TryParseModifier, flag2: true);
        Add("tpm-const-enum", "const enum E", ModifierOperation.TryParseModifier);
        Add("tpm-public-ok", "public foo", ModifierOperation.TryParseModifier);
        Add("tpm-public-linebreak", "public\nfoo", ModifierOperation.TryParseModifier);
        Add("tpm-default-abstract", "default abstract class C", ModifierOperation.TryParseModifier);
        Add("tpm-export-type", "export type X", ModifierOperation.TryParseModifier);
        Add("tpm-context-and-error", "public foo", ModifierOperation.TryParseModifier, contextFlags: NodeFlags.AwaitContext, hasParseError: true);

        Add("pcm-get-same-line", "get foo", ModifierOperation.ParseContextualModifier, Kind.GetKeyword);
        Add("pcm-get-linebreak", "get\nfoo", ModifierOperation.ParseContextualModifier, Kind.GetKeyword);
        Add("pcm-get-failure", "get ;", ModifierOperation.ParseContextualModifier, Kind.GetKeyword);
        Add("pcm-set-computed", "set [x]", ModifierOperation.ParseContextualModifier, Kind.SetKeyword);
        Add("pcm-kind-mismatch", "set x", ModifierOperation.ParseContextualModifier, Kind.GetKeyword);
        Add("pcm-const-enum", "const enum E", ModifierOperation.ParseContextualModifier, Kind.ConstKeyword);
        Add("pcm-const-identifier", "const x", ModifierOperation.ParseContextualModifier, Kind.ConstKeyword);
        Add("pcm-default-class", "default class C", ModifierOperation.ParseContextualModifier, Kind.DefaultKeyword);
        Add("pcm-default-abstract", "default abstract class C", ModifierOperation.ParseContextualModifier, Kind.DefaultKeyword);
        Add("pcm-default-abstract-linebreak", "default abstract\nclass C", ModifierOperation.ParseContextualModifier, Kind.DefaultKeyword);
        Add("pcm-export-type", "export type X", ModifierOperation.ParseContextualModifier, Kind.ExportKeyword);
        Add("pcm-export-type-braces", "export type {}", ModifierOperation.ParseContextualModifier, Kind.ExportKeyword);
        Add("pcm-public", "public x", ModifierOperation.ParseContextualModifier, Kind.PublicKeyword);
        Add("pcm-public-linebreak", "public\nx", ModifierOperation.ParseContextualModifier, Kind.PublicKeyword);
        Add("pcm-static-block", "static {}", ModifierOperation.ParseContextualModifier, Kind.StaticKeyword);
        Add("pcm-async-function", "async function f() {}", ModifierOperation.ParseContextualModifier, Kind.AsyncKeyword);

        Add("pany-public", "public x", ModifierOperation.ParseAnyContextualModifier);
        Add("pany-public-linebreak", "public\nx", ModifierOperation.ParseAnyContextualModifier);
        Add("pany-class", "class C", ModifierOperation.ParseAnyContextualModifier);
        Add("pany-const-enum", "const enum E", ModifierOperation.ParseAnyContextualModifier);
        Add("pany-const-identifier", "const x", ModifierOperation.ParseAnyContextualModifier);
        Add("pany-static-block", "static {", ModifierOperation.ParseAnyContextualModifier);
        Add("pany-get-same-line", "get foo", ModifierOperation.ParseAnyContextualModifier);
        Add("pany-get-linebreak", "get\nfoo", ModifierOperation.ParseAnyContextualModifier);
        Add("pany-default-class", "default class C", ModifierOperation.ParseAnyContextualModifier);
        Add("pany-export-default", "export default class", ModifierOperation.ParseAnyContextualModifier);
        Add("pany-export-star", "export * x", ModifierOperation.ParseAnyContextualModifier);
        Add("pany-in", "in x", ModifierOperation.ParseAnyContextualModifier);
        Add("pany-out", "out x", ModifierOperation.ParseAnyContextualModifier);
        Add("pany-readonly", "readonly x", ModifierOperation.ParseAnyContextualModifier);

        Add("nf-const-enum", "const enum E", ModifierOperation.NextTokenCanFollowModifier);
        Add("nf-const-identifier", "const x", ModifierOperation.NextTokenCanFollowModifier);
        Add("nf-export-default-class", "export default class", ModifierOperation.NextTokenCanFollowModifier);
        Add("nf-export-default-abstract", "export default abstract class", ModifierOperation.NextTokenCanFollowModifier);
        Add("nf-export-default-abstract-linebreak", "export default abstract\nclass", ModifierOperation.NextTokenCanFollowModifier);
        Add("nf-export-type-identifier", "export type X", ModifierOperation.NextTokenCanFollowModifier);
        Add("nf-export-type-braces", "export type { }", ModifierOperation.NextTokenCanFollowModifier);
        Add("nf-export-class", "export class", ModifierOperation.NextTokenCanFollowModifier);
        Add("nf-export-star", "export * x", ModifierOperation.NextTokenCanFollowModifier);
        Add("nf-export-as", "export as x", ModifierOperation.NextTokenCanFollowModifier);
        Add("nf-export-braces", "export { }", ModifierOperation.NextTokenCanFollowModifier);
        Add("nf-export-at", "export @dec", ModifierOperation.NextTokenCanFollowModifier);
        Add("nf-export-newline-class", "export\nclass", ModifierOperation.NextTokenCanFollowModifier);
        Add("nf-default-class", "default class", ModifierOperation.NextTokenCanFollowModifier);
        Add("nf-default-abstract-class", "default abstract class", ModifierOperation.NextTokenCanFollowModifier);
        Add("nf-default-abstract-linebreak", "default abstract\nclass", ModifierOperation.NextTokenCanFollowModifier);
        Add("nf-default-async-function", "default async function", ModifierOperation.NextTokenCanFollowModifier);
        Add("nf-default-async-linebreak", "default async\nfunction", ModifierOperation.NextTokenCanFollowModifier);
        Add("nf-default-at", "default @dec", ModifierOperation.NextTokenCanFollowModifier);
        Add("nf-default-interface", "default interface", ModifierOperation.NextTokenCanFollowModifier);
        Add("nf-default-export", "default export", ModifierOperation.NextTokenCanFollowModifier);
        Add("nf-static-property", "static foo", ModifierOperation.NextTokenCanFollowModifier);
        Add("nf-static-linebreak", "static\nfoo", ModifierOperation.NextTokenCanFollowModifier);
        Add("nf-static-semicolon", "static ;", ModifierOperation.NextTokenCanFollowModifier);
        Add("nf-get-property", "get foo", ModifierOperation.NextTokenCanFollowModifier);
        Add("nf-get-linebreak", "get\nfoo", ModifierOperation.NextTokenCanFollowModifier);
        Add("nf-get-semicolon", "get ;", ModifierOperation.NextTokenCanFollowModifier);
        Add("nf-set-computed", "set [x]", ModifierOperation.NextTokenCanFollowModifier);
        Add("nf-set-equals", "set = x", ModifierOperation.NextTokenCanFollowModifier);
        Add("nf-public-property", "public foo", ModifierOperation.NextTokenCanFollowModifier);
        Add("nf-public-linebreak", "public\nfoo", ModifierOperation.NextTokenCanFollowModifier);
        Add("nf-public-at", "public @x", ModifierOperation.NextTokenCanFollowModifier);
        Add("nf-public-braces", "public {}", ModifierOperation.NextTokenCanFollowModifier);
        Add("nf-declare-namespace", "declare namespace", ModifierOperation.NextTokenCanFollowModifier);
        Add("nf-async-function", "async function", ModifierOperation.NextTokenCanFollowModifier);
        Add("nf-abstract-class", "abstract class", ModifierOperation.NextTokenCanFollowModifier);

        Add("nd-class", "default class C", ModifierOperation.NextTokenCanFollowDefaultKeyword);
        Add("nd-function", "default function f() {}", ModifierOperation.NextTokenCanFollowDefaultKeyword);
        Add("nd-interface", "default interface I {}", ModifierOperation.NextTokenCanFollowDefaultKeyword);
        Add("nd-at", "default @dec", ModifierOperation.NextTokenCanFollowDefaultKeyword);
        Add("nd-abstract-class", "default abstract class C", ModifierOperation.NextTokenCanFollowDefaultKeyword);
        Add("nd-abstract-linebreak", "default abstract\nclass C", ModifierOperation.NextTokenCanFollowDefaultKeyword);
        Add("nd-abstract-other", "default abstract x", ModifierOperation.NextTokenCanFollowDefaultKeyword);
        Add("nd-async-function", "default async function f() {}", ModifierOperation.NextTokenCanFollowDefaultKeyword);
        Add("nd-async-linebreak", "default async\nfunction f() {}", ModifierOperation.NextTokenCanFollowDefaultKeyword);
        Add("nd-async-other", "default async x", ModifierOperation.NextTokenCanFollowDefaultKeyword);
        Add("nd-public", "default public x", ModifierOperation.NextTokenCanFollowDefaultKeyword);
        Add("nd-export", "default export", ModifierOperation.NextTokenCanFollowDefaultKeyword);

        Add("nc-class", "default class C", ModifierOperation.NextTokenIsClassKeywordOnSameLine);
        Add("nc-class-linebreak", "default\nclass C", ModifierOperation.NextTokenIsClassKeywordOnSameLine);
        Add("nc-static", "default static", ModifierOperation.NextTokenIsClassKeywordOnSameLine);
        Add("nc-comment-linebreak", "default /*\n*/ class C", ModifierOperation.NextTokenIsClassKeywordOnSameLine);
        Add("nc-comment-same-line", "default /*x*/ class C", ModifierOperation.NextTokenIsClassKeywordOnSameLine);

        Add("nfn-function", "default function f() {}", ModifierOperation.NextTokenIsFunctionKeywordOnSameLine);
        Add("nfn-function-linebreak", "default\nfunction f() {}", ModifierOperation.NextTokenIsFunctionKeywordOnSameLine);
        Add("nfn-class", "default class C", ModifierOperation.NextTokenIsFunctionKeywordOnSameLine);
        Add("nfn-comment-linebreak", "default /*\n*/ function f() {}", ModifierOperation.NextTokenIsFunctionKeywordOnSameLine);
        Add("nfn-comment-same-line", "default /*x*/ function f() {}", ModifierOperation.NextTokenIsFunctionKeywordOnSameLine);

        Add("ne-at", "export @dec", ModifierOperation.NextTokenCanFollowExportModifier);
        Add("ne-star", "export * x", ModifierOperation.NextTokenCanFollowExportModifier);
        Add("ne-as", "export as x", ModifierOperation.NextTokenCanFollowExportModifier);
        Add("ne-braces", "export { }", ModifierOperation.NextTokenCanFollowExportModifier);
        Add("ne-class", "export class C", ModifierOperation.NextTokenCanFollowExportModifier);
        Add("ne-type", "export type", ModifierOperation.NextTokenCanFollowExportModifier);
        Add("ne-semicolon", "export ;", ModifierOperation.NextTokenCanFollowExportModifier);
        Add("ne-linebreak-class", "export\nclass", ModifierOperation.NextTokenCanFollowExportModifier);
        Add("ne-bracket", "export [x]", ModifierOperation.NextTokenCanFollowExportModifier);
        Add("ne-dotdotdot", "export ...x", ModifierOperation.NextTokenCanFollowExportModifier);
        Add("ne-number", "export 123", ModifierOperation.NextTokenCanFollowExportModifier);
        Add("ne-default", "export default", ModifierOperation.NextTokenCanFollowExportModifier);

        Add("ns-property", "export foo", ModifierOperation.NextTokenIsOnSameLineAndCanFollowModifier);
        Add("ns-linebreak-property", "export\nfoo", ModifierOperation.NextTokenIsOnSameLineAndCanFollowModifier);
        Add("ns-semicolon", "export ;", ModifierOperation.NextTokenIsOnSameLineAndCanFollowModifier);
        Add("ns-number", "export 42", ModifierOperation.NextTokenIsOnSameLineAndCanFollowModifier);
        Add("ns-comment-property", "export /*x*/ foo", ModifierOperation.NextTokenIsOnSameLineAndCanFollowModifier);
        Add("ns-comment-linebreak-property", "export /*\n*/ foo", ModifierOperation.NextTokenIsOnSameLineAndCanFollowModifier);
        Add("ns-braces", "export { }", ModifierOperation.NextTokenIsOnSameLineAndCanFollowModifier);
        Add("ns-at", "export @dec", ModifierOperation.NextTokenIsOnSameLineAndCanFollowModifier);

        Add("nob-block", "static { }", ModifierOperation.NextTokenIsOpenBrace);
        Add("nob-linebreak-block", "static\n{ }", ModifierOperation.NextTokenIsOpenBrace);
        Add("nob-property", "static x", ModifierOperation.NextTokenIsOpenBrace);

        Add("pct-abstract-new", "abstract new () => T", ModifierOperation.ParseModifiersForConstructorType);
        Add("pct-abstract-linebreak-new", "abstract\nnew () => T", ModifierOperation.ParseModifiersForConstructorType);
        Add("pct-abstract-other", "abstract x", ModifierOperation.ParseModifiersForConstructorType);
        Add("pct-new-only", "new () => T", ModifierOperation.ParseModifiersForConstructorType);
        Add("pct-class", "class C", ModifierOperation.ParseModifiersForConstructorType);
        Add("pct-utf8-trivia", "abstract /*é*/ new () => T", ModifierOperation.ParseModifiersForConstructorType);
        Add("pct-context-error", "abstract new () => T", ModifierOperation.ParseModifiersForConstructorType, contextFlags: NodeFlags.AwaitContext, hasParseError: true);

        Add("paf-async-arrow", "async x => x", ModifierOperation.ParseModifiersForArrowFunction);
        Add("paf-async-linebreak-arrow", "async\nx => x", ModifierOperation.ParseModifiersForArrowFunction);
        Add("paf-identifier-arrow", "x => x", ModifierOperation.ParseModifiersForArrowFunction);
        Add("paf-abstract", "abstract x", ModifierOperation.ParseModifiersForArrowFunction);
        Add("paf-utf8-trivia", "async /*é*/ x => x", ModifierOperation.ParseModifiersForArrowFunction);
        Add("paf-context-error", "async x => x", ModifierOperation.ParseModifiersForArrowFunction, contextFlags: NodeFlags.YieldContext, hasParseError: true);

        return cases.ToArray();
    }

    private static void VerifyDirectBehavior()
    {
        var parser = new Parser();
        (Kind Token, ModifierFlags Flag)[] mappings =
        [
            (Kind.PublicKeyword, ModifierFlags.Public),
            (Kind.PrivateKeyword, ModifierFlags.Private),
            (Kind.ProtectedKeyword, ModifierFlags.Protected),
            (Kind.ReadonlyKeyword, ModifierFlags.Readonly),
            (Kind.OverrideKeyword, ModifierFlags.Override),
            (Kind.ExportKeyword, ModifierFlags.Export),
            (Kind.AbstractKeyword, ModifierFlags.Abstract),
            (Kind.DeclareKeyword, ModifierFlags.Ambient),
            (Kind.StaticKeyword, ModifierFlags.Static),
            (Kind.AccessorKeyword, ModifierFlags.Accessor),
            (Kind.AsyncKeyword, ModifierFlags.Async),
            (Kind.DefaultKeyword, ModifierFlags.Default),
            (Kind.ConstKeyword, ModifierFlags.Const),
            (Kind.InKeyword, ModifierFlags.In),
            (Kind.OutKeyword, ModifierFlags.Out),
        ];

        foreach ((Kind token, ModifierFlags flag) in mappings)
        {
            Node node = parser.Factory.NewToken(token);
            ModifierList list = parser.NewModifierList(new TextRange(3, 17), [node]);
            Require(list.Loc == new TextRange(3, 17), $"NewModifierList range for {token}");
            Require(list.ModifierFlags == flag, $"NewModifierList flags for {token}");
            Require(list.Nodes is not null && list.Nodes.Length == 1, $"NewModifierList nodes for {token}");
            Require(ReferenceEquals(list.Nodes![0], node), $"NewModifierList preserves node identity for {token}");
        }

        Node decorator = parser.Factory.NewDecorator(null);
        ModifierList decoratorList = parser.NewModifierList(new TextRange(0, 1), [decorator]);
        Require(decoratorList.ModifierFlags == ModifierFlags.Decorator, "NewModifierList decorator flag");

        Node[] emptyNodes = [];
        int emptyNodeCountBefore = parser.Factory.NodeCount();
        ModifierList emptyList = parser.NewModifierList(new TextRange(5, 5), emptyNodes);
        Require(ReferenceEquals(emptyList.Nodes, emptyNodes), "NewModifierList preserves empty-list identity");
        Require(emptyList.Loc == new TextRange(5, 5), "NewModifierList preserves empty-list range");
        Require(emptyList.ModifierFlags == ModifierFlags.None, "NewModifierList preserves empty-list flags");
        Require(parser.Factory.NodeCount() == emptyNodeCountBefore, "NewModifierList empty list does not create nodes");

        var noModifierParser = CreateParser("  value");
        Kind noModifierToken = noModifierParser.Token;
        int noModifierPos = noModifierParser.NodePos();
        NodeFlags noModifierContextFlags = noModifierParser.ContextFlags;
        int noModifierFactoryCount = noModifierParser.Factory.NodeCount();
        for (int index = 0; index < 32; index++)
        {
            Require(noModifierParser.ParseModifiers() is null, "no-modifier warmup");
        }

        long noModifierAllocationBefore = GC.GetAllocatedBytesForCurrentThread();
        ModifierList? noModifierResult = null;
        for (int index = 0; index < 512; index++)
        {
            noModifierResult = noModifierParser.ParseModifiers();
        }

        long noModifierAllocatedBytes = GC.GetAllocatedBytesForCurrentThread() - noModifierAllocationBefore;
        Require(noModifierResult is null, "ParseModifiers no-modifier result");
        Require(
            noModifierAllocatedBytes == 0,
            $"ParseModifiers no-modifier path allocated {noModifierAllocatedBytes} bytes.");
        Require(
            noModifierParser.Token == noModifierToken
                && noModifierParser.NodePos() == noModifierPos
                && noModifierParser.ContextFlags == noModifierContextFlags
                && noModifierParser.Factory.NodeCount() == noModifierFactoryCount,
            "ParseModifiers no-modifier path preserves parser state and factory count");

        var staticBlockParser = CreateParser("static { }");
        Kind staticBlockToken = staticBlockParser.Token;
        int staticBlockPos = staticBlockParser.NodePos();
        int staticBlockFactoryCount = staticBlockParser.Factory.NodeCount();
        for (int index = 0; index < 32; index++)
        {
            Require(
                staticBlockParser.ParseModifiersEx(
                    allowDecorators: false,
                    permitConstAsModifier: false,
                    stopOnStartOfClassStaticBlock: true) is null,
                "static-block lookahead warmup");
        }

        long staticBlockAllocationBefore = GC.GetAllocatedBytesForCurrentThread();
        ModifierList? staticBlockResult = null;
        for (int index = 0; index < 512; index++)
        {
            staticBlockResult = staticBlockParser.ParseModifiersEx(
                allowDecorators: false,
                permitConstAsModifier: false,
                stopOnStartOfClassStaticBlock: true);
        }

        long staticBlockAllocatedBytes = GC.GetAllocatedBytesForCurrentThread() - staticBlockAllocationBefore;
        Require(staticBlockResult is null, "static-block lookahead result");
        Require(
            staticBlockAllocatedBytes == 0,
            $"Modifier lookahead path allocated {staticBlockAllocatedBytes} bytes.");
        Require(
            staticBlockParser.Token == staticBlockToken
                && staticBlockParser.NodePos() == staticBlockPos
                && staticBlockParser.Factory.NodeCount() == staticBlockFactoryCount,
            "static-block lookahead preserves token, position, and factory count");

        var contextualParser = CreateParser("set value");
        for (int index = 0; index < 32; index++)
        {
            Require(!contextualParser.ParseContextualModifier(Kind.GetKeyword), "contextual mismatch warmup");
        }

        long contextualAllocationBefore = GC.GetAllocatedBytesForCurrentThread();
        bool contextualResult = true;
        for (int index = 0; index < 512; index++)
        {
            contextualResult = contextualParser.ParseContextualModifier(Kind.GetKeyword);
        }

        long contextualAllocatedBytes = GC.GetAllocatedBytesForCurrentThread() - contextualAllocationBefore;
        Require(!contextualResult, "ParseContextualModifier mismatch result");
        Require(
            contextualAllocatedBytes == 0,
            $"ParseContextualModifier mismatch path allocated {contextualAllocatedBytes} bytes.");
        Require(
            contextualParser.Token == Kind.SetKeyword && contextualParser.NodePos() == 0,
            "ParseContextualModifier mismatch preserves token and position");

        var singleParser = CreateParser("  export class C");
        int singleNodeCountBefore = singleParser.Factory.NodeCount();
        ModifierList? singleList = singleParser.ParseModifiers();
        Node[] singleNodes = singleList?.Nodes
            ?? throw new InvalidDataException("ParseModifiers returned no single modifier node.");
        Require(
            singleNodes.Length == 1
                && singleNodes[0].Kind == Kind.ExportKeyword
                && singleNodes[0].Loc == new TextRange(0, 8)
                && singleNodes[0].Parent is null
                && singleList!.Loc == new TextRange(0, 8)
                && singleList.ModifierFlags == ModifierFlags.Export
                && singleParser.Token == Kind.ClassKeyword
                && singleParser.Factory.NodeCount() == singleNodeCountBefore + 1,
            "single modifier fast path preserves range, flags, identity, and factory count");

        var parseParser = CreateParser("export default class C");
        int nodeCountBefore = parseParser.Factory.NodeCount();
        ModifierList? parsed = parseParser.ParseModifiers();
        if (parsed is null)
        {
            throw new InvalidDataException("ParseModifiers returned null for export default class.");
        }

        Node[] parsedNodes = parsed.Nodes
            ?? throw new InvalidDataException("ParseModifiers returned a modifier list with null nodes.");
        Require(parsedNodes.Length == 2, "parsed modifier count");
        Require(parsedNodes[0].Kind == Kind.ExportKeyword, "parsed export kind");
        Require(parsedNodes[1].Kind == Kind.DefaultKeyword, "parsed default kind");
        Require(!ReferenceEquals(parsedNodes[0], parsedNodes[1]), "parsed modifiers have distinct identities");
        Require(parsedNodes[0].Parent is null && parsedNodes[1].Parent is null, "parsed modifier parents");
        Require(parsed.Loc == new TextRange(0, 14), "parsed modifier list range");
        Require(parsedNodes[0].Loc == new TextRange(0, 6), "parsed export range");
        Require(parsedNodes[1].Loc == new TextRange(6, 14), "parsed default range");
        Require(parsed.ModifierFlags == (ModifierFlags.Export | ModifierFlags.Default), "parsed modifier flags");
        Require(parseParser.Token == Kind.ClassKeyword, "parsed modifier stop token");
        Require(parseParser.Factory.NodeCount() == nodeCountBefore + 2, "parsed modifier factory count");
        Require((uint)AstHelpers.ModifierToFlag(Kind.ExportKeyword) == (uint)ModifierFlags.Export, "modifier mapping guard");

        var atParser = CreateParser("@dec class C");
        int decoratorNodeCountBefore = atParser.Factory.NodeCount();
        ModifierList? atList = atParser.ParseModifiersEx(
            allowDecorators: true,
            permitConstAsModifier: false,
            stopOnStartOfClassStaticBlock: false);
        Node[] atNodes = atList?.Nodes
            ?? throw new InvalidDataException("ParseModifiersEx returned no decorator nodes.");
        Require(atNodes.Length == 1 && atNodes[0] is Decorator, "leading decorator kind");
        var parsedDecorator = (Decorator)atNodes[0];
        Require(
            atList!.Loc == new TextRange(0, 4)
                && parsedDecorator.Loc == new TextRange(0, 4)
                && parsedDecorator.Expression is Identifier { Text: "dec" } decoratorExpression
                && decoratorExpression.Loc == new TextRange(1, 4)
                && ReferenceEquals(decoratorExpression.Parent, parsedDecorator)
                && atList.ModifierFlags == ModifierFlags.Decorator
                && atParser.Token == Kind.ClassKeyword
                && atParser.NodePos() == 4
                && atParser.Factory.NodeCount() == decoratorNodeCountBefore + 2,
            "leading decorator list, range, flags, identity, and stop token");

        var trailingAtParser = CreateParser("export @dec class C");
        int trailingNodeCountBefore = trailingAtParser.Factory.NodeCount();
        ModifierList? trailingAtList = trailingAtParser.ParseModifiersEx(
            allowDecorators: true,
            permitConstAsModifier: false,
            stopOnStartOfClassStaticBlock: false);
        Node[] trailingAtNodes = trailingAtList?.Nodes
            ?? throw new InvalidDataException("ParseModifiersEx returned no trailing decorator nodes.");
        Require(
            trailingAtNodes.Length == 2
                && trailingAtNodes[0].Kind == Kind.ExportKeyword
                && trailingAtNodes[1] is Decorator
                && trailingAtNodes[0].Loc == new TextRange(0, 6)
                && trailingAtNodes[1].Loc == new TextRange(6, 11)
                && trailingAtList!.Loc == new TextRange(0, 11)
                && trailingAtList.ModifierFlags == (ModifierFlags.Export | ModifierFlags.Decorator)
                && trailingAtParser.Token == Kind.ClassKeyword
                && trailingAtParser.NodePos() == 11
                && trailingAtParser.Factory.NodeCount() == trailingNodeCountBefore + 3,
            "trailing decorator after leading export modifier");

        var parseOptions = new SourceFileParseOptions
        {
            FileName = new RootedFilePath("/modifiers.ts"),
        };
        SourceFile decoratedSource = Parser.ParseSourceFile(
            parseOptions,
            "export @dec class C {}",
            ScriptKind.TS);
        ClassDeclaration decoratedClass = decoratedSource.Statements?.Nodes is [ClassDeclaration firstStatement]
            ? firstStatement
            : throw new InvalidDataException("Parsed decorated source did not contain a class declaration.");
        Node[] fullModifierNodes = decoratedClass.Modifiers?.Nodes
            ?? throw new InvalidDataException("Parsed decorated class did not retain its modifier list.");
        var fullDecorator = fullModifierNodes.Length == 2 ? fullModifierNodes[1] as Decorator : null;
        Require(
            fullModifierNodes.Length == 2
                && fullModifierNodes[0].Kind == Kind.ExportKeyword
                && fullDecorator?.Expression is Identifier { Text: "dec" } decoratorIdentifier
                && ReferenceEquals(fullModifierNodes[0].Parent, decoratedClass)
                && ReferenceEquals(fullDecorator.Parent, decoratedClass)
                && ReferenceEquals(decoratorIdentifier.Parent, fullDecorator),
            "full parse preserves modifier order and exact parent identities");

        SourceFile plainSource = Parser.ParseSourceFile(parseOptions, "class C {}", ScriptKind.TS);
        ClassDeclaration plainClass = plainSource.Statements?.Nodes is [ClassDeclaration plainStatement]
            ? plainStatement
            : throw new InvalidDataException("Parsed plain source did not contain a class declaration.");
        Require(plainClass.Modifiers is null, "full parse keeps absent modifiers null");
        Require(
            ReferenceEquals(plainClass.Parent, plainSource),
            "full parse preserves enclosing source-file identity");
    }

    private static Parser CreateParser(string source)
    {
        var parser = new Parser();
        parser.InitializeState(source, ScriptKind.TS);
        parser.NextToken();
        return parser;
    }

    private static List<ScannedToken> ScanTokens(string source)
    {
        Scanner scanner = Scanner.NewScanner();
        scanner.Reset();
        scanner.SetText(source);
        scanner.SetLanguageVariant(LanguageVariant.Standard);
        var tokens = new List<ScannedToken>();
        while (true)
        {
            Kind kind = scanner.Scan();
            tokens.Add(new ScannedToken((short)kind, scanner.TokenFullStart(), scanner.HasPrecedingLineBreak()));
            if (kind == Kind.EndOfFile)
            {
                return tokens;
            }
        }
    }

    private static void VerifyDifferentialOutput(CaseSpec[] cases, string goOutput)
    {
        string[] lines = goOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (lines.Length != cases.Length)
        {
            throw new InvalidDataException(
                $"Go oracle returned {lines.Length} lines; expected {cases.Length}.");
        }

        for (int index = 0; index < cases.Length; index++)
        {
            CaseSpec spec = cases[index];
            string actual = ExecuteCase(spec);
            if (!string.Equals(lines[index], actual, StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    $"Modifier mismatch for {spec.Name} ({spec.Source.Replace("\n", "\\n", StringComparison.Ordinal)}):{Environment.NewLine}"
                    + $"  oracle: {lines[index]}{Environment.NewLine}  actual: {actual}");
            }
        }
    }

    private static async Task VerifyRealDecoratorDifferentialAsync(
        string internalDirectory,
        CaseSpec[] decoratorCases)
    {
        Require(decoratorCases.Length > 0, "real upstream decorator differential cases are required");
        string oracleSourcePath = Path.Combine(
            Directory.GetCurrentDirectory(),
            "eng",
            "verify",
            "modifiers",
            "decorators_oracle_test.go");
        Require(File.Exists(oracleSourcePath), "real upstream decorator oracle source is missing");
        string tscRoot = Directory.GetParent(internalDirectory)?.FullName
            ?? throw new InvalidDataException("Could not resolve the upstream tsc root.");
        string scratchRoot = Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), ".scratch"));
        string temporaryDirectory = Path.Combine(
            scratchRoot,
            "verify-modifiers-decorators-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(temporaryDirectory);
        try
        {
            string inputPath = Path.Combine(temporaryDirectory, "input.json");
            string outputPath = Path.Combine(temporaryDirectory, "output.json");
            string overlayPath = Path.Combine(temporaryDirectory, "overlay.json");
            string emptyTestPath = Path.Combine(temporaryDirectory, "parser_test.go");
            var jsonOptions = new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            };
            var inputs = decoratorCases.Select(static spec => new DecoratorOracleInput(
                spec.Name,
                spec.Source,
                spec.Flag1,
                spec.Flag2,
                spec.Flag3,
                (uint)spec.ContextFlags,
                spec.HasParseError)).ToArray();
            var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            await File.WriteAllTextAsync(inputPath, JsonSerializer.Serialize(inputs, jsonOptions), utf8);
            await File.WriteAllTextAsync(emptyTestPath, "package parser_test\n", utf8);

            string parserDirectory = Path.Combine(internalDirectory, "parser");
            var replacements = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [Path.Combine(parserDirectory, "parser_test.go")] = emptyTestPath,
                [Path.Combine(parserDirectory, "zz_tscs_modifiers_decorators_oracle_test.go")] = oracleSourcePath,
            };
            await File.WriteAllTextAsync(
                overlayPath,
                JsonSerializer.Serialize(new Dictionary<string, object> { ["Replace"] = replacements }, jsonOptions),
                utf8);

            var startInfo = new ProcessStartInfo
            {
                FileName = "go",
                WorkingDirectory = tscRoot,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            startInfo.ArgumentList.Add("test");
            startInfo.ArgumentList.Add("-overlay");
            startInfo.ArgumentList.Add(overlayPath);
            startInfo.ArgumentList.Add("-run");
            startInfo.ArgumentList.Add("^TestTSCSModifierDecoratorOracle$");
            startInfo.ArgumentList.Add("-count=1");
            startInfo.ArgumentList.Add("./internal/parser");
            startInfo.Environment["CGO_ENABLED"] = "0";
            startInfo.Environment["GO111MODULE"] = "on";
            startInfo.Environment["GOTOOLCHAIN"] = "go1.27.4";
            startInfo.Environment["GOWORK"] = "off";
            startInfo.Environment["GOPROXY"] = "off";
            startInfo.Environment["GOFLAGS"] = "-mod=readonly";
            startInfo.Environment["TSCS_MODIFIER_DECORATOR_ORACLE_INPUT"] = inputPath;
            startInfo.Environment["TSCS_MODIFIER_DECORATOR_ORACLE_OUTPUT"] = outputPath;

            using var process = new Process { StartInfo = startInfo };
            if (!process.Start())
            {
                throw new InvalidOperationException("Failed to start the real upstream decorator oracle.");
            }

            Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
            Task<string> stderrTask = process.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                throw new TimeoutException("The real upstream decorator oracle did not finish within 60 seconds.");
            }

            string stdout = await stdoutTask;
            string stderr = await stderrTask;
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"Real upstream decorator oracle failed with exit code {process.ExitCode}:{Environment.NewLine}{stderr}{stdout}");
            }

            Require(File.Exists(outputPath), "real upstream decorator oracle emitted no output");
            string json = await File.ReadAllTextAsync(outputPath, Encoding.UTF8);
            List<DecoratorOracleResult> results = JsonSerializer.Deserialize<List<DecoratorOracleResult>>(json, jsonOptions)
                ?? throw new InvalidDataException("Real upstream decorator oracle returned no results.");
            Require(results.Count == decoratorCases.Length, "real upstream decorator result count");
            for (int index = 0; index < decoratorCases.Length; index++)
            {
                CaseSpec spec = decoratorCases[index];
                DecoratorOracleResult oracle = results[index];
                Require(oracle.Name == spec.Name, $"decorator oracle order for {spec.Name}");
                Require(string.IsNullOrEmpty(oracle.Error), $"decorator oracle failure for {spec.Name}: {oracle.Error}");
                string actual = ExecuteCase(spec);
                Require(
                    string.Equals(oracle.Output, actual, StringComparison.Ordinal),
                    $"Decorator modifier mismatch for {spec.Name}:{Environment.NewLine}  oracle: {oracle.Output}{Environment.NewLine}  actual: {actual}");
            }
        }
        finally
        {
            if (Directory.Exists(temporaryDirectory))
            {
                Directory.Delete(temporaryDirectory, recursive: true);
            }
        }
    }

    private static string ExecuteCase(CaseSpec spec)
    {
        Parser parser = CreateParser(spec.Source);
        parser.ContextFlags = spec.ContextFlags;
        parser.HasParseError = spec.HasParseError;
        var outcome = new Outcome();
        switch (spec.Operation)
        {
            case ModifierOperation.ParseModifiers:
                outcome.List = parser.ParseModifiers();
                break;
            case ModifierOperation.ParseModifiersEx:
                outcome.List = parser.ParseModifiersEx(spec.Flag1, spec.Flag2, spec.Flag3);
                break;
            case ModifierOperation.TryParseModifier:
                outcome.Node = parser.TryParseModifier(spec.Flag1, spec.Flag2, spec.Flag3);
                break;
            case ModifierOperation.ParseContextualModifier:
                outcome.BoolResult = parser.ParseContextualModifier(spec.ArgumentKind);
                break;
            case ModifierOperation.ParseAnyContextualModifier:
                outcome.BoolResult = parser.ParseAnyContextualModifier();
                break;
            case ModifierOperation.NextTokenCanFollowModifier:
                outcome.BoolResult = parser.NextTokenCanFollowModifier();
                break;
            case ModifierOperation.NextTokenCanFollowDefaultKeyword:
                outcome.BoolResult = parser.NextTokenCanFollowDefaultKeyword();
                break;
            case ModifierOperation.NextTokenIsClassKeywordOnSameLine:
                outcome.BoolResult = parser.NextTokenIsClassKeywordOnSameLine();
                break;
            case ModifierOperation.NextTokenIsFunctionKeywordOnSameLine:
                outcome.BoolResult = parser.NextTokenIsFunctionKeywordOnSameLine();
                break;
            case ModifierOperation.NextTokenCanFollowExportModifier:
                outcome.BoolResult = parser.NextTokenCanFollowExportModifier();
                break;
            case ModifierOperation.NextTokenIsOnSameLineAndCanFollowModifier:
                outcome.BoolResult = parser.NextTokenIsOnSameLineAndCanFollowModifier();
                break;
            case ModifierOperation.NextTokenIsOpenBrace:
                outcome.BoolResult = parser.NextTokenIsOpenBrace();
                break;
            case ModifierOperation.ParseModifiersForConstructorType:
                outcome.List = parser.ParseModifiersForConstructorType();
                break;
            case ModifierOperation.ParseModifiersForArrowFunction:
                outcome.List = parser.ParseModifiersForArrowFunction();
                break;
            default:
                throw new InvalidOperationException($"Unknown modifier operation {spec.Operation}.");
        }

        return EncodeOutcome(spec.Name, parser, outcome);
    }

    private static string EncodeOutcome(string name, Parser parser, Outcome outcome)
    {
        string nodeText = outcome.Node is null
            ? "-"
            : string.Create(
                CultureInfo.InvariantCulture,
                $"{outcome.Node.KindValue()}:{outcome.Node.Pos()}:{outcome.Node.End()}:{(uint)outcome.Node.Flags}");
        string listText = EncodeList(outcome.List);
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{name}|{(outcome.BoolResult ? 1 : 0)}|{nodeText}|{listText}|{(short)parser.Token}|{parser.NodePos()}|{(parser.HasPrecedingLineBreak() ? 1 : 0)}");
    }

    private static string EncodeList(ModifierList? list)
    {
        if (list is null)
        {
            return "-";
        }

        Node[] nodes = list.Nodes
            ?? throw new InvalidDataException("Modifier list has a nil node slice.");
        string nodeText = string.Join(
            ';',
            nodes.Select(node => string.Create(
                CultureInfo.InvariantCulture,
                $"{node.KindValue()}:{node.Pos()}:{node.End()}:{(uint)node.Flags}")));
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{list.Pos()}:{list.End()}:{(uint)list.ModifierFlags}:{nodeText}");
    }

    private static string BuildOracleSource(string internalDirectory, CaseSpec[] cases)
    {
        string astDirectory = Path.Combine(internalDirectory, "ast");
        string parserDirectory = Path.Combine(internalDirectory, "parser");
        string parserSource = File.ReadAllText(Path.Combine(parserDirectory, "parser.go"));
        string parserUtilities = File.ReadAllText(Path.Combine(parserDirectory, "utilities.go"));
        string astGenerated = File.ReadAllText(Path.Combine(astDirectory, "ast_generated.go"));
        string astUtilities = File.ReadAllText(Path.Combine(astDirectory, "utilities.go"));
        string kindSource = File.ReadAllText(Path.Combine(astDirectory, "kind_generated.go"));
        string modifierFlagsSource = File.ReadAllText(Path.Combine(astDirectory, "modifierflags.go"));

        kindSource = ReplacePackageDeclaration(
            kindSource,
            "ast",
            "package main\n\nimport (\n\t\"fmt\"\n\t\"strings\"\n\n\t\"modifiersoracle/core\"\n)");

        var builder = new StringBuilder();
        builder.Append(kindSource);
        builder.AppendLine();
        builder.AppendLine(RemovePackageDeclaration(modifierFlagsSource, "ast"));
        builder.AppendLine();
        builder.AppendLine(
            """
            type NodeFlags uint32

            const (
                NodeFlagsNone          NodeFlags = 0
                NodeFlagsThisNodeHasError NodeFlags = 1 << 15
            )
            """);
        builder.AppendLine();

        builder.AppendLine(StripAstQualifier(ExtractFunction(astGenerated, "IsModifierKind")));
        builder.AppendLine();
        builder.AppendLine(StripAstQualifier(ExtractFunction(astUtilities, "ModifierToFlag")));
        builder.AppendLine();
        builder.AppendLine(StripAstQualifier(ExtractFunction(astUtilities, "ModifiersToFlags")));
        builder.AppendLine();
        builder.AppendLine(StripAstQualifier(ExtractFunction(parserUtilities, "tokenIsIdentifierOrKeyword")));
        builder.AppendLine();

        foreach (string methodName in new[]
        {
            "parseModifiers",
            "parseModifiersEx",
            "tryParseModifier",
            "parseContextualModifier",
            "parseAnyContextualModifier",
            "nextTokenCanFollowModifier",
            "nextTokenCanFollowDefaultKeyword",
            "nextTokenIsClassKeywordOnSameLine",
            "nextTokenIsFunctionKeywordOnSameLine",
            "nextTokenCanFollowExportModifier",
            "canFollowExportModifier",
            "canFollowModifier",
            "canFollowGetOrSetKeyword",
            "nextTokenIsOnSameLineAndCanFollowModifier",
            "nextTokenIsOpenBrace",
            "parseModifiersForConstructorType",
            "parseModifiersForArrowFunction",
            "newModifierList",
            "isLiteralPropertyName",
        })
        {
            builder.AppendLine(StripAstQualifier(ExtractMethod(parserSource, methodName)));
            builder.AppendLine();
        }

        builder.AppendLine(
            """
            type TextRange = core.TextRange

            type Node struct {
                Kind  Kind
                Flags NodeFlags
                Loc   core.TextRange
            }

            type ModifierList struct {
                Nodes         []*Node
                Loc           core.TextRange
                ModifierFlags ModifierFlags
            }

            type NodeFactory struct{}

            func (f *NodeFactory) NewToken(kind Kind) *Node {
                return &Node{Kind: kind, Loc: core.UndefinedTextRange()}
            }

            func (f *NodeFactory) NewModifier(kind Kind) *Node {
                return f.NewToken(kind)
            }

            func (f *NodeFactory) NewModifierList(nodes []*Node) *ModifierList {
                return &ModifierList{
                    Nodes:         nodes,
                    Loc:           core.UndefinedTextRange(),
                    ModifierFlags: ModifiersToFlags(nodes),
                }
            }

            type nodeSliceArena struct{}

            func (nodeSliceArena) Clone(nodes []*Node) []*Node {
                return append([]*Node(nil), nodes...)
            }

            func (nodeSliceArena) NewSlice1(node *Node) []*Node {
                return []*Node{node}
            }

            type TokenSpec struct {
                kind        Kind
                fullStart   int
                lineBreak   bool
            }

            type ScannerStub struct {
                tokens []TokenSpec
                index  int
            }

            func (s *ScannerStub) Scan() Kind {
                if s.index+1 < len(s.tokens) {
                    s.index++
                }
                return s.tokens[s.index].kind
            }

            func (s *ScannerStub) Token() Kind {
                return s.tokens[s.index].kind
            }

            func (s *ScannerStub) TokenFullStart() int {
                return s.tokens[s.index].fullStart
            }

            func (s *ScannerStub) HasPrecedingLineBreak() bool {
                return s.tokens[s.index].lineBreak
            }

            func (s *ScannerStub) Mark() int {
                return s.index
            }

            func (s *ScannerStub) Rewind(index int) {
                s.index = index
            }

            type ParserState struct {
                scannerState  int
                contextFlags  NodeFlags
                hasParseError bool
            }

            type Parser struct {
                scanner        *ScannerStub
                token          Kind
                contextFlags   NodeFlags
                hasParseError  bool
                factory        *NodeFactory
                nodeSliceArena nodeSliceArena
            }

            func (p *Parser) mark() ParserState {
                return ParserState{
                    scannerState:  p.scanner.Mark(),
                    contextFlags:  p.contextFlags,
                    hasParseError: p.hasParseError,
                }
            }

            func (p *Parser) rewind(state ParserState) {
                p.scanner.Rewind(state.scannerState)
                p.token = p.scanner.Token()
                p.contextFlags = state.contextFlags
                p.hasParseError = state.hasParseError
            }

            func (p *Parser) lookAhead(callback func(*Parser) bool) bool {
                state := p.mark()
                result := callback(p)
                p.rewind(state)
                return result
            }

            func (p *Parser) nextToken() Kind {
                p.token = p.scanner.Scan()
                return p.token
            }

            func (p *Parser) nodePos() int {
                return p.scanner.TokenFullStart()
            }

            func (p *Parser) hasPrecedingLineBreak() bool {
                return p.scanner.HasPrecedingLineBreak()
            }

            func (p *Parser) finishNode(node *Node, pos int) *Node {
                node.Loc = core.NewTextRange(pos, p.nodePos())
                node.Flags |= p.contextFlags
                if p.hasParseError {
                    node.Flags |= NodeFlagsThisNodeHasError
                    p.hasParseError = false
                }
                return node
            }

            func (p *Parser) parseDecorator() *Node {
                panic("decorator parsing is outside the modifiers oracle")
            }

            func encodeNode(node *Node) string {
                if node == nil {
                    return "-"
                }
                return fmt.Sprintf("%d:%d:%d:%d", int(node.Kind), node.Loc.Pos(), node.Loc.End(), uint32(node.Flags))
            }

            func encodeNodeList(list *ModifierList) string {
                if list == nil {
                    return "-"
                }
                parts := make([]string, len(list.Nodes))
                for i, node := range list.Nodes {
                    parts[i] = encodeNode(node)
                }
                return fmt.Sprintf("%d:%d:%d:%s", list.Loc.Pos(), list.Loc.End(), uint32(list.ModifierFlags), strings.Join(parts, ";"))
            }

            func boolDigit(value bool) int {
                if value {
                    return 1
                }
                return 0
            }

            func runCase(id string, tokens []TokenSpec, operation int, argumentKind Kind, flag1 bool, flag2 bool, flag3 bool, contextFlags NodeFlags, hasParseError bool) {
                p := &Parser{
                    scanner:       &ScannerStub{tokens: tokens},
                    token:         tokens[0].kind,
                    contextFlags:  contextFlags,
                    hasParseError: hasParseError,
                    factory:       &NodeFactory{},
                }
                var boolResult bool
                var node *Node
                var list *ModifierList
                switch operation {
                case 1:
                    list = p.parseModifiers()
                case 2:
                    list = p.parseModifiersEx(flag1, flag2, flag3)
                case 3:
                    node = p.tryParseModifier(flag1, flag2, flag3)
                case 4:
                    boolResult = p.parseContextualModifier(argumentKind)
                case 5:
                    boolResult = p.parseAnyContextualModifier()
                case 6:
                    boolResult = p.nextTokenCanFollowModifier()
                case 7:
                    boolResult = p.nextTokenCanFollowDefaultKeyword()
                case 8:
                    boolResult = p.nextTokenIsClassKeywordOnSameLine()
                case 9:
                    boolResult = p.nextTokenIsFunctionKeywordOnSameLine()
                case 10:
                    boolResult = p.nextTokenCanFollowExportModifier()
                case 11:
                    boolResult = p.nextTokenIsOnSameLineAndCanFollowModifier()
                case 12:
                    boolResult = p.nextTokenIsOpenBrace()
                case 13:
                    list = p.parseModifiersForConstructorType()
                case 14:
                    list = p.parseModifiersForArrowFunction()
                }
                fmt.Printf("%s|%d|%s|%s|%d|%d|%d\n", id, boolDigit(boolResult), encodeNode(node), encodeNodeList(list), int(p.token), p.nodePos(), boolDigit(p.hasPrecedingLineBreak()))
            }

            func main() {
            """);

        foreach (CaseSpec spec in cases)
        {
            List<ScannedToken> tokens = ScanTokens(spec.Source);
            builder.Append("\trunCase(\"");
            builder.Append(spec.Name);
            builder.Append("\", []TokenSpec{");
            for (int index = 0; index < tokens.Count; index++)
            {
                ScannedToken token = tokens[index];
                if (index > 0)
                {
                    builder.Append(", ");
                }

                builder.Append('{');
                builder.Append("Kind(");
                builder.Append(token.Kind.ToString(CultureInfo.InvariantCulture));
                builder.Append("), ");
                builder.Append(token.FullStart.ToString(CultureInfo.InvariantCulture));
                builder.Append(", ");
                builder.Append(token.PrecedingLineBreak ? "true" : "false");
                builder.Append('}');
            }

            builder.Append("}, ");
            builder.Append(((int)spec.Operation).ToString(CultureInfo.InvariantCulture));
            builder.Append(", Kind(");
            builder.Append(((short)spec.ArgumentKind).ToString(CultureInfo.InvariantCulture));
            builder.Append("), ");
            builder.Append(spec.Flag1 ? "true" : "false");
            builder.Append(", ");
            builder.Append(spec.Flag2 ? "true" : "false");
            builder.Append(", ");
            builder.Append(spec.Flag3 ? "true" : "false");
            builder.Append(", NodeFlags(");
            builder.Append(((uint)spec.ContextFlags).ToString(CultureInfo.InvariantCulture));
            builder.Append("), ");
            builder.Append(spec.HasParseError ? "true" : "false");
            builder.AppendLine(")");
        }

        builder.AppendLine("}");
        return builder.ToString();
    }

    private static string StripAstQualifier(string source)
    {
        return source.Replace("ast.", string.Empty, StringComparison.Ordinal);
    }

    private static string ReplacePackageDeclaration(string source, string packageName, string replacement)
    {
        string declaration = "package " + packageName;
        int index = source.IndexOf(declaration, StringComparison.Ordinal);
        if (index < 0)
        {
            throw new InvalidDataException($"Could not find '{declaration}' in upstream Go source.");
        }

        return replacement + source[(index + declaration.Length)..];
    }

    private static string RemovePackageDeclaration(string source, string packageName)
    {
        string declaration = "package " + packageName;
        int index = source.IndexOf(declaration, StringComparison.Ordinal);
        if (index < 0)
        {
            throw new InvalidDataException($"Could not find '{declaration}' in upstream Go source.");
        }

        return source[(index + declaration.Length)..];
    }

    private static string ExtractMethod(string source, string methodName)
    {
        string marker = "func (p *Parser) " + methodName;
        int searchIndex = 0;
        while (true)
        {
            int start = source.IndexOf(marker, searchIndex, StringComparison.Ordinal);
            if (start < 0)
            {
                throw new InvalidDataException($"Upstream parser method '{methodName}' was not found.");
            }

            int nextIndex = start + marker.Length;
            if ((start == 0 || source[start - 1] == '\n')
                && nextIndex < source.Length
                && (source[nextIndex] == '(' || source[nextIndex] == '['))
            {
                int openBrace = source.IndexOf('{', nextIndex);
                if (openBrace < 0)
                {
                    throw new InvalidDataException($"Upstream parser method '{methodName}' has no body.");
                }

                int end = FindClosingBrace(source, openBrace);
                return source[start..(end + 1)];
            }

            searchIndex = nextIndex;
        }
    }

    private static string ExtractFunction(string source, string functionName)
    {
        string marker = "func " + functionName + "(";
        int searchIndex = 0;
        while (true)
        {
            int start = source.IndexOf(marker, searchIndex, StringComparison.Ordinal);
            if (start < 0)
            {
                throw new InvalidDataException($"Upstream function '{functionName}' was not found.");
            }

            if (start == 0 || source[start - 1] == '\n')
            {
                int openBrace = source.IndexOf('{', start + marker.Length);
                if (openBrace < 0)
                {
                    throw new InvalidDataException($"Upstream function '{functionName}' has no body.");
                }

                int end = FindClosingBrace(source, openBrace);
                return source[start..(end + 1)];
            }

            searchIndex = start + marker.Length;
        }
    }

    private static int FindClosingBrace(string source, int openBrace)
    {
        int depth = 0;
        for (int index = openBrace; index < source.Length; index++)
        {
            char current = source[index];
            if (current == '/' && index + 1 < source.Length)
            {
                if (source[index + 1] == '/')
                {
                    index += 2;
                    while (index < source.Length && source[index] != '\n')
                    {
                        index++;
                    }

                    continue;
                }

                if (source[index + 1] == '*')
                {
                    int commentEnd = source.IndexOf("*/", index + 2, StringComparison.Ordinal);
                    if (commentEnd < 0)
                    {
                        throw new InvalidDataException("Unterminated Go block comment.");
                    }

                    index = commentEnd + 1;
                    continue;
                }
            }

            if (current is '\'' or '"' or '`')
            {
                char quote = current;
                index++;
                while (index < source.Length)
                {
                    if (quote != '`' && source[index] == '\\')
                    {
                        index += 2;
                        continue;
                    }

                    if (source[index] == quote)
                    {
                        break;
                    }

                    index++;
                }

                if (index >= source.Length)
                {
                    throw new InvalidDataException("Unterminated Go literal while extracting a function.");
                }

                continue;
            }

            if (current == '{')
            {
                depth++;
            }
            else if (current == '}')
            {
                depth--;
                if (depth == 0)
                {
                    return index;
                }
            }
        }

        throw new InvalidDataException("Unterminated Go function body.");
    }

    private static async Task<string> RunGoOracleAsync(string internalDirectory, string oracleSource)
    {
        string scratchRoot = Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), ".scratch"));
        string temporaryDirectory = Path.Combine(
            scratchRoot,
            "verify-modifiers-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(Path.Combine(temporaryDirectory, "core"));
        try
        {
            string coreText = File.ReadAllText(Path.Combine(internalDirectory, "core", "text.go"));
            await File.WriteAllTextAsync(
                Path.Combine(temporaryDirectory, "go.mod"),
                "module modifiersoracle\n\ngo 1.27\n",
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            await File.WriteAllTextAsync(
                Path.Combine(temporaryDirectory, "core", "text.go"),
                coreText,
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            await File.WriteAllTextAsync(
                Path.Combine(temporaryDirectory, "main.go"),
                oracleSource,
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            var startInfo = new ProcessStartInfo
            {
                FileName = "go",
                WorkingDirectory = temporaryDirectory,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            startInfo.ArgumentList.Add("run");
            startInfo.ArgumentList.Add(".");
            startInfo.Environment["GOCACHE"] = Path.Combine(temporaryDirectory, "gocache");
            startInfo.Environment["GO111MODULE"] = "on";
            startInfo.Environment["GOPROXY"] = "off";
            startInfo.Environment["GOTOOLCHAIN"] = "go1.27.4";
            startInfo.Environment["GOWORK"] = "off";

            using var process = new Process { StartInfo = startInfo };
            if (!process.Start())
            {
                throw new InvalidOperationException("Failed to start the Go oracle process.");
            }

            Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
            Task<string> stderrTask = process.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                throw new TimeoutException("The Go oracle did not finish within 60 seconds.");
            }

            string stdout = await stdoutTask;
            string stderr = await stderrTask;
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"Go oracle failed with exit code {process.ExitCode}:{Environment.NewLine}{stderr}");
            }

            return stdout;
        }
        finally
        {
            if (Directory.Exists(temporaryDirectory))
            {
                Directory.Delete(temporaryDirectory, recursive: true);
            }
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidDataException("Direct check failed: " + message);
        }
    }
}
