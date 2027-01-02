// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go,
// grammarchecks.go, relater.go, parser/parser.go, and binder/binder.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: offline differential verifier for real parsed/bound
// variable declarations, declaration type-node checking and resolution diagnostics,
// initializer expressions, and the assignability relation seam owned by Checker/Declarations.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Binder;
using TypeScriptCS.Checker;
using TypeScriptCS.Core;
using TypeScriptCS.TsPath;
using AstApi = TypeScriptCS.Ast.Ast;
using CheckerType = TypeScriptCS.Checker.Type;
using InternalParser = TypeScriptCS.Parser.Parser;
using TsPathHelpers = TypeScriptCS.TsPath.TsPath;

namespace CheckDeclVerifier;

internal static class Program
{
    private readonly record struct Fixture(string Key, string Source);

    private readonly record struct Mode(string Name, bool StrictNullChecks, bool NoImplicitAny);

    private static async Task<int> Main(string[] args)
    {
        try
        {
            Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            string upstreamInternal = ResolveUpstreamInternal(args);
            List<string> expected = BuildExpected();
            List<string> actual = await RunGoOracleAsync(upstreamInternal);
            Compare(expected, actual);
            int unsupported = VerifyUnsupportedPaths();
            int typeSemantics = VerifyTypeNodeSemantics();
            int sinkChecks = VerifyFailureSinkWithoutReporter();

            Console.WriteLine(
                $"PASS checker declarations: {expected.Count.ToString(CultureInfo.InvariantCulture)} " +
                "Go differential observations cover real parsed/bound variable lists, explicit annotations, " +
                "unannotated let/const inference, literal and union widening, template expressions, strict and " +
                "loose null relations, strict noImplicitAny initialization, type references and generics, " +
                "arrays/tuples, object/function types, type queries, diagnostics, symbol/type/expression " +
                "links, and relation cache state; " +
                $"{unsupported.ToString(CultureInfo.InvariantCulture)} unported paths blocked explicitly; " +
                $"{typeSemantics.ToString(CultureInfo.InvariantCulture)} type-node semantics checks passed; " +
                $"{sinkChecks.ToString(CultureInfo.InvariantCulture)} deferred-diagnostic sink checks passed.");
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
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static List<Fixture> Fixtures() =>
    [
        new("annotation.string", "let x: string;"),
        new("annotation.number", "let x: number;"),
        new("annotation.boolean", "let x: boolean;"),
        new("annotation.any", "let x: any;"),
        new("annotation.unknown", "let x: unknown;"),
        new("annotation.never", "let x: never;"),
        new("annotation.void", "let x: void;"),
        new("annotation.null", "let x: null;"),
        new("annotation.undefined", "let x: undefined;"),
        new("annotation.bigint", "let x: bigint;"),
        new("annotation.symbol", "let x: symbol;"),
        new("annotation.object", "let x: object;"),
        new("annotation.literalString", "let x: \"hello\";"),
        new("annotation.literalNumber", "let x: 42;"),
        new("annotation.negativeNumber", "let x: -42;"),
        new("annotation.literalBoolean", "let x: true;"),
        new("annotation.union", "let x: string | number | false;"),
        new("annotation.intersection", "let x: string & \"a\";"),
        new("annotation.parenthesized", "let x: (string | number);"),
        new("annotation.ambient", "declare const x: string | number;"),
        new("annotation.definite", "let x!: string;"),
        new("initializer.string", "let x: string = \"hello\";"),
        new("initializer.identifier", "let x: string = undefined;"),
        new("initializer.stringLiteral", "let x: \"hello\" = \"hello\";"),
        new("initializer.stringLiteralMismatch", "let x: \"hello\" = \"world\";"),
        new("initializer.number", "let x: number = 1;"),
        new("initializer.decimal", "let x: number = 1.5;"),
        new("initializer.negativeNumber", "let x: number = -1;"),
        new("initializer.positiveNumber", "let x: number = +1;"),
        new("initializer.numericMismatch", "let x: number = \"1\";"),
        new("initializer.bigint", "let x: bigint = 1n;"),
        new("initializer.negativeBigintHex", "let x: bigint = -0x10n;"),
        new("initializer.bigintMismatch", "let x: bigint = 1;"),
        new("initializer.booleanTrue", "let x: boolean = true;"),
        new("initializer.booleanFalse", "let x: boolean = false;"),
        new("initializer.booleanMismatch", "let x: boolean = 1;"),
        new("initializer.unionNumber", "let x: string | number = 1;"),
        new("initializer.unionString", "let x: string | number = \"a\";"),
        new("initializer.unionMismatch", "let x: string | number = true;"),
        new("initializer.unknown", "let x: unknown = \"x\";"),
        new("initializer.any", "let x: any = 1;"),
        new("initializer.neverMismatch", "let x: never = 1;"),
        new("initializer.literalUnionMatch", "let x: \"a\" | \"b\" = \"a\";"),
        new("initializer.literalUnionMismatch", "let x: \"a\" | \"b\" = \"c\";"),
        new("initializer.mixedLiteralMismatch", "let x: 1 | \"a\" | true | null = false;"),
        new("initializer.nullToNumber", "let x: number = null;"),
        new("initializer.nullToNull", "let x: null = null;"),
        new("initializer.parenthesized", "let x: number = (1);"),
        new("initializer.templateLiteral", "let x: \"hi\" = `hi`;"),
        new("initializer.const", "const x: string = \"value\";"),
        new("initializer.exported", "export let x: number = 1;"),
        new("initializer.multi", "let x: string = \"a\", y: number = 2;"),
        new("initializer.intersectionMatch", "let x: string & \"a\" = \"a\";"),
        new("initializer.nullToSymbol", "let x: symbol = null;"),
        new("initializer.nullToObject", "let x: object = null;"),
        new("initializer.unicodeMismatch", "/*中文😀*/ let x: number = \"é\";"),
        new("initializer.unresolvedCall", "let x: string = make();"),
        new("bindingPattern", "let { x }: any = null;"),
        new("infer.let.string", "let x = \"hello\";"),
        new("infer.const.string", "const x = \"hello\";"),
        new("infer.let.stringEscapes", "let x = \"a\\n\";"),
        new("infer.let.number", "let x = 1;"),
        new("infer.const.number", "const x = 1;"),
        new("infer.let.decimal", "let x = 1.5;"),
        new("infer.let.negativeNumber", "let x = -1;"),
        new("infer.const.negativeNumber", "const x = -1;"),
        new("infer.let.positiveNumber", "let x = +1;"),
        new("infer.let.bigint", "let x = 1n;"),
        new("infer.const.bigint", "const x = 1n;"),
        new("infer.let.negativeBigintHex", "let x = -0x10n;"),
        new("infer.const.negativeBigintHex", "const x = -0x10n;"),
        new("infer.let.booleanTrue", "let x = true;"),
        new("infer.const.booleanTrue", "const x = true;"),
        new("infer.let.booleanFalse", "let x = false;"),
        new("infer.const.booleanFalse", "const x = false;"),
        new("infer.let.parenthesized", "let x = (1);"),
        new("infer.const.parenthesized", "const x = (1);"),
        new("infer.let.templateNoSub", "let x = `hello`;"),
        new("infer.const.templateNoSub", "const x = `hello`;"),
        new("infer.let.templateExpression", "let x = `hello${1}`;"),
        new("infer.const.templateExpression", "const x = `hello${1}`;"),
        new("infer.let.conditionalUnion", "let x = true ? \"a\" : \"b\";"),
        new("infer.const.conditionalUnion", "const x = true ? \"a\" : \"b\";"),
        new("infer.let.numericConditionalUnion", "let x = true ? 1 : 2;"),
        new("infer.let.null", "let x = null;"),
        new("infer.const.null", "const x = null;"),
        new("infer.let.multiple", "let a = \"x\", b = 1;"),
        new("infer.exported.let", "export let x = \"a\";"),
        new("typeReference.missing", "let x: Missing;"),
        new("typeReference.interface", "interface Box { value: string; } let x: Box;"),
        new("typeReference.genericInterface", "interface Box<T> { value: T; } let x: Box<number>;"),
        new("typeReference.genericInterfaceMissing", "interface Box<T> { value: T; } let x: Box;"),
        new("typeReference.genericInterfaceTooMany", "interface Box<T> { value: T; } let x: Box<string, number>;"),
        new("typeReference.genericInterfaceRequiredMissing", "interface Pair<T, U> { first: T; second: U; } let x: Pair<string>;"),
        new("typeReference.genericInterfaceOptionalMissing", "interface Pair<T, U = T> { first: T; second: U; } let x: Pair;"),
        new("typeReference.genericInterfaceOptionalTooMany", "interface Pair<T, U = T> { first: T; second: U; } let x: Pair<string, number, boolean>;"),
        new("typeReference.genericInterfaceDefault", "interface Box<T = string> { value: T; } let x: Box;"),
        new("typeReference.genericInterfaceDefaultPartial", "interface Pair<T, U = T> { first: T; second: U; } let x: Pair<number>;"),
        new("typeReference.genericAlias", "type Id<T> = T; let x: Id<number>;"),
        new("typeReference.typeParameter", "function f<T>(p: T) { let y: T; }"),
        new("typeReference.nonGenericArgs", "interface Box { value: string; } let x: Box<number>;"),
        new("typeReference.constraintPass", "interface Box<T extends string> { value: T; } let x: Box<\"a\">;"),
        new("typeReference.constraintFail", "interface Box<T extends string> { value: T; } let x: Box<number>;"),
        new("typeReference.nestedMissing", "interface Box<T> { value: T; } let x: Box<Missing>;"),
        new("typeReference.class", "class Box {} let x: Box;"),
        new("typeReference.qualified", "namespace N { export interface Box {} } let x: N.Box;"),
        new("typeReference.deprecatedInterface", "/** @deprecated 旧接口 */ interface Old { value: string; } let x: Old;"),
        new("typeReference.deprecatedAlias", "/** @deprecated */ type Old = string; let x: Old;"),
        new("typeReference.deprecatedQualified", "namespace N { /** @deprecated */ export interface Old { value: string; } } let x: N.Old;"),
        new("typeReference.deprecatedWithArgs", "/** @deprecated */ interface Old<T> { value: T; } let x: Old<string>;"),
        new("typeReference.nonDeprecatedJsdoc", "/** docs */ interface Plain { value: string; } let x: Plain;"),
        new("array.string", "let x: string[];"),
        new("array.missing", "let x: Missing[];"),
        new("tuple.mixed", "let x: [string, number];"),
        new("tuple.missing", "let x: [string, Missing];"),
        new("tuple.ordering", "let x: [first?: string, second: number];"),
        new("tuple.readonly", "let x: readonly [string, number];"),
        new("namedTuple.simple", "let x: [first: string, second?: number];"),
        new("object.typeLiteral", "let x: { value: string };"),
        new("object.typeLiteralOptional", "let x: { value?: number };"),
        new("object.typeLiteralMissing", "let x: { value: Missing };"),
        new("function.simple", "let x: (value: string) => number;"),
        new("function.optionalParameter", "let x: (value?: string) => number;"),
        new("function.missingParameter", "let x: (value: Missing) => number;"),
        new("function.missingReturn", "let x: (value: string) => Missing;"),
        new("function.generic", "let x: <T>(value: T) => T;"),
        new("function.constructor", "interface Box { value: string; } let x: new (value: string) => Box;"),
        new("typeQuery.value", "const value = 1; let x: typeof value;"),
        new("typeQuery.missing", "let x: typeof missing;"),
        new("typeOperator.readonlyInvalid", "let x: readonly string;"),
        new("typeOperator.uniqueLet", "let x: unique symbol;"),
        new("typeOperator.uniqueDeclareConst", "declare const x: unique symbol;"),
        new("typeOperator.uniqueParenthesized", "declare const x: (unique symbol);"),
        new("typeOperator.uniqueMultiple", "declare const a: unique symbol; declare const b: unique symbol;"),
        new("typeOperator.uniqueInvalidOperand", "declare const x: unique string;"),
        new("indexedAccess.property", "interface Box { value: string; } let x: Box[\"value\"];"),
        new("indexedAccess.typeLiteral", "let x: { value: string }[\"value\"];"),
        new("indexedAccess.array", "let x: string[][number];"),
        new("indexedAccess.missingProperty", "let x: { value: string }[\"missing\"];"),
        new("indexedAccess.missingObject", "let x: Missing[\"value\"];"),
        new("indexedAccess.numberIndex", "interface Dict { [key: string]: number; } let x: Dict[1];"),
        new("indexedAccess.chained", "let x: { a: { b: number } }[\"a\"][\"b\"];"),
        new("conditional.trueBranch", "let x: string extends string ? number : boolean;"),
        new("conditional.falseBranch", "let x: string extends number ? number : boolean;"),
        new("conditional.unionCheck", "let x: (string | number) extends string ? true : false;"),
        new("conditional.nested", "let x: true extends true ? (1 extends 1 ? \"yes\" : \"no\") : \"no\";"),
        new("conditional.missingExtends", "let x: string extends Missing ? true : false;"),
        new("conditional.genericAlias", "type IsString<T> = T extends string ? \"yes\" : \"no\"; let x: IsString<\"a\">;"),
        new("mapped.literalKey", "let x: { [K in \"a\"]: string };"),
        new("mapped.unionKey", "let x: { [K in \"a\" | \"b\"]: number };"),
        new("mapped.numberKey", "let x: { [K in number]: string };"),
        new("mapped.invalidKey", "let x: { [K in boolean]: string };"),
        new("mapped.readonlyOptional", "let x: { readonly [K in \"a\"]?: string };"),
        new("mapped.nameType", "let x: { [K in \"a\" as \"b\"]: string };"),
        new("mapped.invalidNameType", "let x: { [K in \"a\" as boolean]: string };"),
        new("mapped.keyofConstraint", "let x: { [K in keyof { a: string }]: number };"),
        new("mapped.grammarMember", "let x: { [K in \"a\"]: string; extra: string };"),
        new("valid-template-literal-type", "let x: `a${string}`;"),
        new("invalid-template-literal-type", "let x: `a${symbol}`;"),
        new("infer.invalidPosition", "let x: infer U;"),
    ];

    private static List<Fixture> NoImplicitAnyFixtures() =>
    [
        new("noImplicitAny.let.number", "let x = 1;"),
        new("noImplicitAny.let.string", "let x = \"hello\";"),
        new("noImplicitAny.const.number", "const x = 1;"),
        new("noImplicitAny.const.string", "const x = \"a\";"),
        new("noImplicitAny.let.boolean", "let x = true;"),
        new("noImplicitAny.const.template", "const x = `v${1}`;"),
        new("noImplicitAny.let.conditional", "let x = true ? \"a\" : \"b\";"),
        new("noImplicitAny.const.null", "const x = null;"),
        new("noImplicitAny.let.multiple", "let x = 1, y = \"a\";"),
        new("noImplicitAny.annotated", "let x: string = \"a\";"),
        new("noImplicitAny.exported", "export let x = \"a\";"),
        new("noImplicitAny.mappedMissingType", "let x: { [K in \"a\"] };"),
    ];

    private static List<string> BuildExpected()
    {
        var lines = new List<string>();
        foreach (Fixture fixture in Fixtures())
        {
            SourceFile file = ParseAndBind(fixture.Source);
            List<VariableDeclaration> declarations = CollectDeclarations(file);
            foreach (Mode mode in Modes())
            {
                try
                {
                    BuildMode(lines, fixture, file, declarations, mode);
                }
                catch (Exception exception) when (
                    exception is InvalidOperationException or NotSupportedException)
                {
                    throw new InvalidDataException(
                        $"Fixture '{fixture.Key}' ({mode.Name}) failed: {exception.Message}",
                        exception);
                }
            }
        }

        foreach (Fixture fixture in NoImplicitAnyFixtures())
        {
            SourceFile file = ParseAndBind(fixture.Source);
            List<VariableDeclaration> declarations = CollectDeclarations(file);
            Mode mode = new("strictNoImplicitAny", StrictNullChecks: true, NoImplicitAny: true);
            try
            {
                BuildMode(lines, fixture, file, declarations, mode);
            }
            catch (Exception exception) when (
                exception is InvalidOperationException or NotSupportedException)
            {
                throw new InvalidDataException(
                    $"Fixture '{fixture.Key}' ({mode.Name}) failed: {exception.Message}",
                    exception);
            }
        }

        return lines;
    }

    private static void BuildMode(
        List<string> lines,
        Fixture fixture,
        SourceFile file,
        List<VariableDeclaration> declarations,
        Mode mode)
    {
        void Emit(string key, object? value)
        {
            string text = value switch
            {
                bool boolean => boolean ? "true" : "false",
                IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
                _ => value?.ToString() ?? string.Empty,
            };
            lines.Add(key + "\t" + text);
        }

        void EmitType(string prefix, CheckerType type)
        {
            Emit(prefix + ".id", (uint)type.Id());
            Emit(prefix + ".flags", (uint)type.Flags());
            Emit(prefix + ".objectFlags", (uint)type.ObjectFlags());
            Emit(prefix + ".kind", (byte)type.Kind());
            switch (type.Kind())
            {
                case TypeKind.Intrinsic:
                    Emit(prefix + ".name", type.AsIntrinsicType().IntrinsicName());
                    break;
                case TypeKind.Literal:
                    Emit(prefix + ".value", type.AsLiteralType().ToString());
                    break;
                case TypeKind.UniqueESSymbol:
                {
                    Symbol? symbol = type.Symbol();
                    Emit(prefix + ".symbol.present", symbol is not null);
                    Emit(prefix + ".symbol.name", symbol?.Name() ?? string.Empty);
                    string expectedName = symbol is null
                        ? string.Empty
                        : AstApi.InternalSymbolNamePrefix + "@" + symbol.Name() + "@" +
                          ((ulong)AstApi.GetSymbolId(symbol)).ToString(CultureInfo.InvariantCulture);
                    Emit(
                        prefix + ".name.valid",
                        symbol is not null &&
                        string.Equals(
                            type.AsUniqueESSymbolType().Name(),
                            expectedName,
                            StringComparison.Ordinal));
                    break;
                }
                case TypeKind.TemplateLiteral:
                {
                    TemplateLiteralType template = type.AsTemplateLiteralType();
                    string[] texts = template.TextsData ?? [];
                    CheckerType[] types = template.TypesData ?? [];
                    Emit(prefix + ".texts.length", texts.Length);
                    for (int index = 0; index < texts.Length; index++)
                    {
                        Emit(prefix + $".text.{index}", texts[index]);
                    }

                    Emit(prefix + ".types.length", types.Length);
                    for (int index = 0; index < types.Length; index++)
                    {
                        Emit(prefix + $".types.{index}.id", (uint)types[index].Id());
                        Emit(prefix + $".types.{index}.flags", (uint)types[index].Flags());
                    }

                    break;
                }
                case TypeKind.Union:
                case TypeKind.Intersection:
                {
                    Emit(prefix + ".aliasNull", type.Alias() is null);
                    CheckerType[] constituents = type.Types() ?? [];
                    Emit(prefix + ".length", constituents.Length);
                    for (int index = 0; index < constituents.Length; index++)
                    {
                        Emit(prefix + $".{index}.id", (uint)constituents[index].Id());
                        Emit(prefix + $".{index}.flags", (uint)constituents[index].Flags());
                    }

                    break;
                }
            }
        }

        Checker checker = NewChecker(mode.StrictNullChecks, mode.NoImplicitAny, file);
        var failures = new List<TypeAssignabilityFailure>();
        checker.TypeAssignabilityFailureSink = failures.Add;
        string prefix = fixture.Key + "." + mode.Name;
        Emit(prefix + ".baseCount", checker.TypeCount);

        foreach (VariableDeclaration declaration in declarations)
        {
            int failureStart = failures.Count;
            checker.CheckVariableDeclaration(declaration);
            for (int index = failureStart; index < failures.Count; index++)
            {
                TypeAssignabilityFailure failure = failures[index];
                bool initializerFailure =
                    ReferenceEquals(failure.ErrorNode, declaration) &&
                    ReferenceEquals(failure.Expression, declaration.Initializer);
                bool declarationTypeFailure =
                    failure.Expression is null &&
                    IsNodeWithin(failure.ErrorNode, declaration);
                if (!initializerFailure && !declarationTypeFailure)
                {
                    throw new InvalidDataException(
                        $"Failure sink received the wrong node for '{fixture.Key}'.");
                }
            }
        }

        Emit(prefix + ".count", checker.TypeCount);
        Emit(prefix + ".assignable.size", checker.AssignableRelation.Size());
        Emit(prefix + ".reliability", (uint)checker.ReliabilityFlags);
        Emit(prefix + ".failures", failures.Count);
        Diagnostic[] allDiagnostics = checker.Diagnostics.GetDiagnostics();
        var otherDiagnostics = new List<Diagnostic>();
        for (int index = 0; index < allDiagnostics.Length; index++)
        {
            if (allDiagnostics[index].Code() != 2322)
            {
                otherDiagnostics.Add(allDiagnostics[index]);
            }
        }

        Emit(prefix + ".otherDiagnostics", otherDiagnostics.Count);
        for (int index = 0; index < otherDiagnostics.Count; index++)
        {
            Diagnostic diagnostic = otherDiagnostics[index];
            string diagnosticPrefix = prefix + $".diagnostic.{index.ToString(CultureInfo.InvariantCulture)}";
            Emit(diagnosticPrefix + ".code", diagnostic.Code());
            Emit(diagnosticPrefix + ".category", (int)diagnostic.Category());
            Emit(diagnosticPrefix + ".pos", diagnostic.Pos());
            Emit(diagnosticPrefix + ".end", diagnostic.End());
            Emit(diagnosticPrefix + ".message", diagnostic.ToString());
            Diagnostic[] related = diagnostic.RelatedInformation() ?? [];
            Emit(diagnosticPrefix + ".related.count", related.Length);
            for (int relatedIndex = 0; relatedIndex < related.Length; relatedIndex++)
            {
                Diagnostic item = related[relatedIndex];
                string relatedPrefix = diagnosticPrefix +
                    $".related.{relatedIndex.ToString(CultureInfo.InvariantCulture)}";
                Emit(relatedPrefix + ".code", item.Code());
                Emit(relatedPrefix + ".category", (int)item.Category());
                Emit(relatedPrefix + ".pos", item.Pos());
                Emit(relatedPrefix + ".end", item.End());
                Emit(relatedPrefix + ".message", item.ToString());
            }
        }

        Diagnostic[] suggestions = checker.SuggestionDiagnostics.GetDiagnostics();
        Emit(prefix + ".suggestions", suggestions.Length);
        for (int index = 0; index < suggestions.Length; index++)
        {
            Diagnostic suggestion = suggestions[index];
            string suggestionPrefix = prefix + ".suggestion." + index.ToString(CultureInfo.InvariantCulture);
            Emit(suggestionPrefix + ".code", suggestion.Code());
            Emit(suggestionPrefix + ".category", (int)suggestion.Category());
            Emit(suggestionPrefix + ".pos", suggestion.Pos());
            Emit(suggestionPrefix + ".end", suggestion.End());
            Emit(suggestionPrefix + ".message", suggestion.ToString());
            Diagnostic[] related = suggestion.RelatedInformation() ?? [];
            Emit(suggestionPrefix + ".related.count", related.Length);
            for (int relatedIndex = 0; relatedIndex < related.Length; relatedIndex++)
            {
                Diagnostic item = related[relatedIndex];
                string relatedPrefix = suggestionPrefix +
                    ".related." + relatedIndex.ToString(CultureInfo.InvariantCulture);
                Emit(relatedPrefix + ".code", item.Code());
                Emit(relatedPrefix + ".category", (int)item.Category());
                Emit(relatedPrefix + ".pos", item.Pos());
                Emit(relatedPrefix + ".end", item.End());
                Emit(relatedPrefix + ".message", item.ToString());
            }
        }

        for (int index = 0; index < declarations.Count; index++)
        {
            VariableDeclaration declaration = declarations[index];
            string declarationPrefix = prefix + $".decl.{index.ToString(CultureInfo.InvariantCulture)}";
            Emit(declarationPrefix + ".pos", declaration.Pos());
            Emit(declarationPrefix + ".end", declaration.End());

            Symbol? symbol = NodeAccessors.DeclarationData(declaration)?.Symbol;
            Emit(declarationPrefix + ".symbol.present", symbol is not null);
            if (symbol is null)
            {
                continue;
            }

            uint countBeforeRead = checker.TypeCount;
            CheckerType type = checker.GetTypeOfSymbol(symbol);
            EmitType(declarationPrefix + ".type", type);
            Emit(declarationPrefix + ".symbol.readCountDelta", checker.TypeCount - countBeforeRead);
            ValueSymbolLinks? valueLinks = checker.ValueSymbolLinks.TryGet(symbol);
            Emit(
                declarationPrefix + ".valueLink.identity",
                valueLinks is not null && ReferenceEquals(valueLinks.ResolvedType, type));
            uint countBeforeRepeat = checker.TypeCount;
            CheckerType repeated = checker.GetTypeOfSymbol(symbol);
            Emit(declarationPrefix + ".symbol.repeat.identity", ReferenceEquals(repeated, type));
            Emit(declarationPrefix + ".symbol.repeat.countDelta", checker.TypeCount - countBeforeRepeat);

            Node? typeNode = declaration.Type;
            Emit(declarationPrefix + ".typeNode.present", typeNode is not null);
            TypeNodeLinks? typeLinks = typeNode is not null
                ? checker.TypeNodeLinks.TryGet(typeNode)
                : null;
            Emit(declarationPrefix + ".typeNode.cached", typeLinks?.ResolvedType is not null);
            Emit(
                declarationPrefix + ".typeNode.identity",
                typeLinks?.ResolvedType is not null && ReferenceEquals(typeLinks.ResolvedType, type));

            Node? initializer = declaration.Initializer;
            Emit(declarationPrefix + ".initializer.present", initializer is not null);
            if (initializer is not null)
            {
                Emit(declarationPrefix + ".initializer.pos", initializer.Pos());
                Emit(declarationPrefix + ".initializer.end", initializer.End());
            }

            TypeNodeLinks? expressionLinks = initializer is not null
                ? checker.TypeNodeLinks.TryGet(initializer)
                : null;
            Emit(declarationPrefix + ".initializer.cached", expressionLinks?.ResolvedType is not null);
            if (expressionLinks?.ResolvedType is not null)
            {
                EmitType(declarationPrefix + ".initializer.type", expressionLinks.ResolvedType);
            }
        }
    }

    private static List<Mode> Modes() =>
    [
        new("strict", StrictNullChecks: true, NoImplicitAny: false),
        new("loose", StrictNullChecks: false, NoImplicitAny: false),
    ];

    private static Checker NewChecker(
        bool strictNullChecks,
        bool noImplicitAny = false,
        SourceFile? file = null)
    {
        var checker = new Checker
        {
            StrictNullChecks = strictNullChecks,
            ExactOptionalPropertyTypes = false,
            NoImplicitAny = noImplicitAny,
            UseUnknownInCatchVariables = false,
        };
        Symbol undefinedSymbol = checker.NewSymbol(SymbolFlags.Property, "undefined");
        checker.UndefinedSymbol = undefinedSymbol;
        checker.InitializePrimitiveTypes();
        checker.StringNumberSymbolType = checker.GetUnionType(
        [
            checker.StringType!,
            checker.NumberType!,
            checker.ESSymbolType!,
        ]);
        checker.StringOrNumberType = checker.GetUnionType(
        [
            checker.StringType!,
            checker.NumberType!,
        ]);
        checker.InitializeExpressionTypes();
        checker.Globals.Set(undefinedSymbol.Name(), undefinedSymbol);
        checker.ValueSymbolLinks.Get(undefinedSymbol).ResolvedType = checker.UndefinedWideningType;
        InitializeCheckerTypeEnvironment(checker);
        if (file is not null)
        {
            foreach ((string name, Symbol? symbol) in file.Locals.All())
            {
                if (symbol is not null)
                {
                    checker.Globals.Set(name, symbol);
                }
            }
        }
        return checker;
    }

    private static void InitializeCheckerTypeEnvironment(Checker checker)
    {
        checker.CompilerOptions = new CompilerOptions();
        checker.EmptyGenericType = checker.NewObjectType(ObjectFlags.Anonymous, null);
        checker.EmptyObjectType = CreateResolvedEmptyAnonymousObject(checker);
        checker.GlobalArrayType = checker.NewObjectType(ObjectFlags.Interface, null);
        InitializeArrayTarget(checker, checker.GlobalArrayType);
        checker.GlobalReadonlyArrayType = checker.NewObjectType(ObjectFlags.Interface, null);
        InitializeArrayTarget(checker, checker.GlobalReadonlyArrayType);
        checker.AnyArrayType = checker.CreateTypeReference(checker.GlobalArrayType, [checker.AnyType!]);
        checker.AnyReadonlyArrayType = checker.CreateTypeReference(
            checker.GlobalReadonlyArrayType,
            [checker.AnyType!]);
        checker.GlobalObjectType = checker.EmptyObjectType;
        checker.GlobalFunctionType = checker.EmptyObjectType;
        _ = checker.EnsureEmptyTypeLiteralType();
    }

    private static CheckerType CreateResolvedEmptyAnonymousObject(Checker checker)
    {
        CheckerType type = checker.NewObjectType(ObjectFlags.Anonymous, null);
        checker.SetStructuredTypeMembers(type, null, null, null, null);
        return type;
    }

    private static void InitializeArrayTarget(Checker checker, CheckerType target)
    {
        CheckerType arrayParameter = checker.NewTypeParameter(null);
        CheckerType arrayThis = checker.NewTypeParameter(null);
        arrayThis.AsTypeParameter().IsThisTypeData = true;
        arrayThis.AsTypeParameter().Constraint = target;
        InterfaceType data = target.AsInterfaceType()!;
        data.AllTypeParameters = [arrayParameter, arrayThis];
        data.ThisTypeData = arrayThis;
        data.Instantiations = new Dictionary<CacheHashKey, CheckerType>();
        data.DeclaredMembersResolved = true;
        data.DeclaredMembers = SymbolTable.NewSymbolTable();
        data.DeclaredIndexInfos =
        [
            IndexInfo.NewIndexInfo(checker.NumberType!, arrayParameter, false, null),
        ];
        data.BaseTypesResolved = true;
    }

    private static SourceFile ParseAndBind(string source)
    {
        RootedFilePath filePath = TsPathHelpers.RootedFilePathFromNormalized("/oracle/check-decl.ts");
        var options = new SourceFileParseOptions
        {
            FileName = filePath,
            PathKey = CaseSensitivity.CaseSensitive.PathKey(filePath.AsPath()),
        };
        SourceFile file = InternalParser.ParseSourceFile(options, source, ScriptKind.TS);
        Binder.BindSourceFile(file);
        return file;
    }

    private static List<VariableDeclaration> CollectDeclarations(SourceFile file)
    {
        var result = new List<VariableDeclaration>();
        bool Visit(Node node)
        {
            if (node is VariableDeclaration declaration)
            {
                result.Add(declaration);
            }

            return node.ForEachChild(Visit);
        }

        _ = file.ForEachChild(Visit);
        return result;
    }

    private static VariableDeclaration FindFirstVariableDeclaration(SourceFile file)
    {
        Node? found = null;
        bool Visit(Node node)
        {
            if (node is VariableDeclaration declaration)
            {
                found = declaration;
                return true;
            }

            return node.ForEachChild(Visit);
        }

        file.AsNode().ForEachChild(Visit);
        return found as VariableDeclaration
            ?? throw new InvalidOperationException("Fixture has no variable declaration.");
    }

    private static bool IsNodeWithin(Node node, Node ancestor)
    {
        for (Node? current = node; current is not null; current = current.Parent)
        {
            if (ReferenceEquals(current, ancestor))
            {
                return true;
            }
        }

        return false;
    }

    private static int VerifyUnsupportedPaths()
    {
        (string Key, string Source, string ExpectedToken)[] cases =
        [
            ("unannotated.empty", "let x;", "unannotated declaration type inference"),
            ("conditionalInfer", "let x: string extends infer U ? true : false;", "infer type parameters"),
            ("indexedAccess.deferred", "function f<T, K>(obj: T, key: K) { let x: T[K]; }", "Type flags 'Index'"),
            ("typeLiteralMethod", "let x: { f(): void };", "type literal member KindMethodSignature"),
            ("functionUntypedParameter", "let x: (value) => number;", "function type parameter implicit-any"),
            ("varShadow", "var x: number = 1;", "var-declared name shadow checking"),
            ("exportEsModuleMarker", "export let __esModule: number = 1;", "__esModule exported binding-name"),
            ("collisionObject", "let Object: string = \"x\";", "code-generation collision check for 'Object'"),
            ("definiteWithInitializer", "let x!: string = \"x\";", "invalid definite assignment assertion placement"),
            ("constMissingInitializer", "const x: number;", "grammar diagnostic"),
            ("mergedDeclarations", "var x: number; var x: number;", "merged variable declaration modifier comparison"),
            ("forIn", "for (let x: number in obj) {}", "for-in variable declaration checking"),
            ("usingInitializer", "using x: any = null;", "using declaration external-emit-helper"),
            ("catchVariable", "try {} catch (e: any) {}", "outside a variable declaration list"),
        ];

        foreach ((string key, string source, string expectedToken) in cases)
        {
            SourceFile file = ParseAndBind(source);
            VariableDeclaration declaration = FindFirstVariableDeclaration(file);
            Checker checker = NewChecker(strictNullChecks: true, file: file);
            ExpectUnsupported(
                () => checker.CheckVariableDeclaration(declaration),
                expectedToken,
                key);
        }

        SourceFile bindingFile = ParseAndBind("let { x }: any = null;");
        Node? bindingElement = null;
        bool FindBinding(Node node)
        {
            if (node.Kind == Kind.BindingElement)
            {
                bindingElement = node;
                return true;
            }

            return node.ForEachChild(FindBinding);
        }

        bindingFile.AsNode().ForEachChild(FindBinding);
        ExpectUnsupported(
            () => NewChecker(strictNullChecks: true, file: bindingFile).CheckVariableLikeDeclaration(
                bindingElement ?? throw new InvalidOperationException("Fixture has no binding element.")),
            "checkVariableLikeDeclaration for binding elements",
            "bindingElement");

        (string Key, string Source, string ExpectedToken)[] noImplicitAnyCases =
        [
            ("noImplicitAny.autoType.empty", "let x;", "AutoType"),
            ("noImplicitAny.autoType.null", "let x = null;", "AutoType"),
            ("noImplicitAny.autoType.parenthesizedNull", "let x = (null);", "AutoType"),
            ("noImplicitAny.autoArrayType.let", "let x = [];", "AutoArrayType"),
            ("noImplicitAny.autoArrayType.const", "const x = [];", "AutoArrayType"),
        ];

        foreach ((string key, string source, string expectedToken) in noImplicitAnyCases)
        {
            SourceFile file = ParseAndBind(source);
            VariableDeclaration declaration = FindFirstVariableDeclaration(file);
            Checker checker = NewChecker(strictNullChecks: true, noImplicitAny: true, file: file);
            ExpectUnsupported(
                () => checker.CheckVariableDeclaration(declaration),
                expectedToken,
                key);
        }

        return cases.Length + 1 + noImplicitAnyCases.Length;
    }

    private static int VerifyFailureSinkWithoutReporter()
    {
        SourceFile file = ParseAndBind("let x: number = \"bad\";");
        VariableDeclaration declaration = CollectDeclarations(file).Single();

        Checker silent = NewChecker(strictNullChecks: true);
        silent.CheckVariableDeclaration(declaration);

        Checker observed = NewChecker(strictNullChecks: true);
        var failures = new List<TypeAssignabilityFailure>();
        observed.TypeAssignabilityFailureSink = failures.Add;
        observed.CheckVariableDeclaration(declaration);
        if (failures.Count != 1)
        {
            throw new InvalidDataException(
                $"Expected one deferred assignability failure, got {failures.Count}.");
        }

        TypeAssignabilityFailure failure = failures[0];
        if (!ReferenceEquals(failure.Target, observed.NumberType) ||
            (failure.Source.Flags() & TypeFlags.StringLiteral) == 0 ||
            !ReferenceEquals(failure.ErrorNode, declaration) ||
            !ReferenceEquals(failure.Expression, declaration.Initializer))
        {
            throw new InvalidDataException(
                "Deferred assignability failure did not preserve real source, target, and node identity.");
        }

        return 2;
    }

    private static int VerifyTypeNodeSemantics()
    {
        int checks = 0;
        void Check(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidDataException(message);
            }

            checks++;
        }

        (Checker Checker, VariableDeclaration Declaration, List<TypeAssignabilityFailure> Failures)
            RunWithFailures(string source, string variableName = "x")
        {
            SourceFile file = ParseAndBind(source);
            List<VariableDeclaration> declarations = CollectDeclarations(file);
            Checker checker = NewChecker(strictNullChecks: true, file: file);
            var failures = new List<TypeAssignabilityFailure>();
            checker.TypeAssignabilityFailureSink = failures.Add;
            foreach (VariableDeclaration declaration in declarations)
            {
                checker.CheckVariableDeclaration(declaration);
            }

            VariableDeclaration x = declarations.Single(declaration =>
                NodeAccessors.Name(declaration) is { } name &&
                NodeAccessors.Text(name) == variableName);
            return (checker, x, failures);
        }

        (Checker Checker, VariableDeclaration Declaration) Run(string source, string variableName = "x")
        {
            (Checker checker, VariableDeclaration declaration, _) =
                RunWithFailures(source, variableName);
            return (checker, declaration);
        }

        static bool HasDiagnostic(Checker checker, int code) =>
            checker.Diagnostics.GetDiagnostics().Any(diagnostic => diagnostic.Code() == code);

        static bool HasAnyDiagnostic(Checker checker) =>
            checker.Diagnostics.GetDiagnostics().Length != 0;

        static CheckerType ReadType(Checker checker, VariableDeclaration declaration) =>
            checker.GetTypeOfSymbol(
                NodeAccessors.DeclarationData(declaration)?.Symbol
                ?? throw new InvalidOperationException("Fixture declaration has no symbol."));

        (Checker missingChecker, _) = Run("let x: Missing;");
        Check(HasDiagnostic(missingChecker, 2304), "Missing type reference must report TS2304.");

        (Checker constraintChecker, _) = Run(
            "interface Box<T extends string> { value: T; } let x: Box<number>;");
        Check(HasDiagnostic(constraintChecker, 2344), "Generic constraint failure must report TS2344.");

        (Checker nonGenericChecker, _) = Run(
            "interface Box { value: string; } let x: Box<number>;");
        Check(HasDiagnostic(nonGenericChecker, 2315), "Non-generic type arguments must report TS2315.");

        (Checker genericChecker, VariableDeclaration genericDeclaration) = Run(
            "interface Box<T> { value: T; } let x: Box<number>;");
        CheckerType genericType = ReadType(genericChecker, genericDeclaration);
        Check(!HasAnyDiagnostic(genericChecker), "Valid generic interface reference must not report diagnostics.");
        Check((genericType.ObjectFlags() & ObjectFlags.Reference) != 0,
            "Valid generic interface reference must be an eager TypeReference.");

        (Checker missingArityChecker, VariableDeclaration missingArityDeclaration) = Run(
            "interface Box<T> { value: T; } let x: Box;");
        CheckerType missingArityType = ReadType(missingArityChecker, missingArityDeclaration);
        Check(ReferenceEquals(missingArityType, missingArityChecker.ErrorType),
            "Generic interface with too few arguments must return the shared error type.");
        Check(HasDiagnostic(missingArityChecker, 2314),
            "Generic interface with too few required arguments must report TS2314.");
        Check(missingArityChecker.Diagnostics.GetDiagnostics().Any(diagnostic =>
                diagnostic.ToString() == "Generic type 'Box<T>' requires 1 type argument(s)."),
            "Generic interface arity diagnostic must use upstream type display and message text.");

        (Checker extraArityChecker, VariableDeclaration extraArityDeclaration) = Run(
            "interface Box<T> { value: T; } let x: Box<string, number>;");
        Check(ReferenceEquals(ReadType(extraArityChecker, extraArityDeclaration), extraArityChecker.ErrorType) &&
              HasDiagnostic(extraArityChecker, 2314),
            "Generic interface with too many arguments must report TS2314 and return the error type.");

        (Checker optionalArityChecker, VariableDeclaration optionalArityDeclaration) = Run(
            "interface Pair<T, U = T> { first: T; second: U; } let x: Pair;");
        Check(ReferenceEquals(ReadType(optionalArityChecker, optionalArityDeclaration), optionalArityChecker.ErrorType),
            "Defaulted generic interface with too few arguments must return the shared error type.");
        Check(optionalArityChecker.Diagnostics.GetDiagnostics().Any(diagnostic =>
                diagnostic.Code() == 2707 &&
                diagnostic.ToString() == "Generic type 'Pair<T, U>' requires between 1 and 2 type arguments."),
            "Defaulted generic interface arity error must report TS2707 with the minimum and maximum counts.");

        (Checker defaultArgChecker, VariableDeclaration defaultArgDeclaration) = Run(
            "interface Box<T = string> { value: T; } let x: Box;");
        CheckerType defaultArgType = ReadType(defaultArgChecker, defaultArgDeclaration);
        Check(!HasAnyDiagnostic(defaultArgChecker) &&
              defaultArgType.Kind() == TypeKind.TypeReference &&
              defaultArgType.AsTypeReference()!.ResolvedTypeArguments is { Length: 1 } defaultArguments &&
              ReferenceEquals(defaultArguments[0], defaultArgChecker.StringType),
            "Omitted generic interface argument must fill its declaration default.");

        (Checker partialDefaultChecker, VariableDeclaration partialDefaultDeclaration) = Run(
            "interface Pair<T, U = T> { first: T; second: U; } let x: Pair<number>;");
        CheckerType partialDefaultType = ReadType(partialDefaultChecker, partialDefaultDeclaration);
        Check(!HasAnyDiagnostic(partialDefaultChecker) &&
              partialDefaultType.AsTypeReference()!.ResolvedTypeArguments is { Length: 2 } partialArguments &&
              ReferenceEquals(partialArguments[0], partialDefaultChecker.NumberType) &&
              ReferenceEquals(partialArguments[1], partialDefaultChecker.NumberType),
            "Partial generic interface arguments must fill defaults with earlier effective arguments.");

        (Checker aliasChecker, VariableDeclaration aliasDeclaration) = Run(
            "type Id<T> = T; let x: Id<number>;");
        Check(!HasAnyDiagnostic(aliasChecker), "Valid generic alias reference must not report diagnostics.");
        Check(ReferenceEquals(ReadType(aliasChecker, aliasDeclaration), aliasChecker.NumberType),
            "Generic alias Id<number> must instantiate to the shared number singleton.");

        (Checker unresolvedParameterChecker, VariableDeclaration unresolvedParameterDeclaration) =
            Run("let x: T;");
        Check(HasDiagnostic(unresolvedParameterChecker, 2304),
            "Out-of-scope type parameter reference must report TS2304.");
        Check((ReadType(unresolvedParameterChecker, unresolvedParameterDeclaration).Flags() & TypeFlags.Any) != 0,
            "Unresolved type parameter reference must produce an error type.");

        (Checker localParameterChecker, VariableDeclaration localDeclaration) =
            Run("function f<T>(p: T) { let x: T; }");
        CheckerType localParameterType = ReadType(localParameterChecker, localDeclaration);
        Check(!HasAnyDiagnostic(localParameterChecker) &&
              (localParameterType.Flags() & TypeFlags.TypeParameter) != 0,
            "In-scope type parameter reference must resolve to its declared TypeParameter.");

        (Checker arrayChecker, VariableDeclaration arrayDeclaration) = Run("let x: string[];");
        CheckerType arrayType = ReadType(arrayChecker, arrayDeclaration);
        Check(!HasAnyDiagnostic(arrayChecker) && ReferenceEquals(arrayType.Target(), arrayChecker.GlobalArrayType),
            "String array annotation must resolve to the real global Array target.");

        (Checker tupleChecker, VariableDeclaration tupleDeclaration) = Run("let x: [string, number];");
        CheckerType tupleType = ReadType(tupleChecker, tupleDeclaration);
        Check(!HasAnyDiagnostic(tupleChecker) &&
              (tupleType.ObjectFlags() & ObjectFlags.Reference) != 0 &&
              (tupleType.Target()!.ObjectFlags() & ObjectFlags.Tuple) != 0,
            "Tuple annotation must resolve to a real tuple TypeReference.");

        (Checker literalChecker, VariableDeclaration literalDeclaration) = Run("let x: { value: string };");
        CheckerType literalType = ReadType(literalChecker, literalDeclaration);
        Check(!HasAnyDiagnostic(literalChecker) &&
              (literalType.ObjectFlags() & (ObjectFlags.Anonymous | ObjectFlags.MembersResolved)) ==
              (ObjectFlags.Anonymous | ObjectFlags.MembersResolved),
            "Object literal type annotation must resolve and resolve its members.");

        (Checker functionChecker, VariableDeclaration functionDeclaration) = Run(
            "let x: (value: string) => number;");
        CheckerType functionType = ReadType(functionChecker, functionDeclaration);
        Check(!HasAnyDiagnostic(functionChecker) &&
              (functionType.ObjectFlags() & ObjectFlags.Anonymous) != 0,
            "Function type annotation must resolve to a real anonymous object type.");

        (Checker queryChecker, VariableDeclaration queryDeclaration) = Run(
            "const value = 1; let x: typeof value;");
        CheckerType queryType = ReadType(queryChecker, queryDeclaration);
        Check(!HasAnyDiagnostic(queryChecker) &&
              (queryType.Flags() & TypeFlags.NumberLiteral) != 0 &&
              queryType.AsLiteralType().ToString() == "1",
            "Type query on an inferred constant must resolve through the shared symbol cache.");

        (Checker indexedChecker, VariableDeclaration indexedDeclaration) = Run(
            "interface Box { value: string; } let x: Box[\"value\"];");
        CheckerType indexedType = ReadType(indexedChecker, indexedDeclaration);
        Check(!HasAnyDiagnostic(indexedChecker) && ReferenceEquals(indexedType, indexedChecker.StringType),
            "Concrete indexed access must resolve to the selected property type.");

        (Checker conditionalTrueChecker, VariableDeclaration conditionalTrueDeclaration) = Run(
            "let x: string extends string ? number : boolean;");
        CheckerType conditionalTrueType = ReadType(conditionalTrueChecker, conditionalTrueDeclaration);
        Check(!HasAnyDiagnostic(conditionalTrueChecker) &&
              ReferenceEquals(conditionalTrueType, conditionalTrueChecker.NumberType),
            "A satisfied concrete conditional type must resolve to its true branch.");

        (Checker conditionalFalseChecker, VariableDeclaration conditionalFalseDeclaration) = Run(
            "let x: string extends number ? number : boolean;");
        CheckerType conditionalFalseType = ReadType(conditionalFalseChecker, conditionalFalseDeclaration);
        Check(!HasAnyDiagnostic(conditionalFalseChecker) &&
              ReferenceEquals(conditionalFalseType, conditionalFalseChecker.BooleanType),
            "An unsatisfied concrete conditional type must resolve to its false branch.");

        (Checker conditionalAliasChecker, VariableDeclaration conditionalAliasDeclaration) = Run(
            "type IsString<T> = T extends string ? \"yes\" : \"no\"; let x: IsString<\"a\">;");
        CheckerType conditionalAliasType = ReadType(conditionalAliasChecker, conditionalAliasDeclaration);
        Check(!HasAnyDiagnostic(conditionalAliasChecker) &&
              (conditionalAliasType.Flags() & TypeFlags.StringLiteral) != 0,
            "A generic conditional alias must instantiate and select its concrete branch.");

        (Checker mappedChecker, VariableDeclaration mappedDeclaration) = Run(
            "let x: { [K in \"a\"]: string };");
        CheckerType mappedType = ReadType(mappedChecker, mappedDeclaration);
        Check(!HasAnyDiagnostic(mappedChecker) &&
              (mappedType.ObjectFlags() & ObjectFlags.Mapped) != 0,
            "A mapped type annotation must resolve to the shared Mapped object type.");
        CheckerType mappedConstraint = mappedChecker.GetConstraintTypeFromMappedType(mappedType);
        Check((mappedConstraint.Flags() & TypeFlags.StringLiteral) != 0,
            "A mapped type's iteration constraint must remain available to declaration checking.");

        (Checker mappedKeyofChecker, _) = Run(
            "let x: { [K in keyof { a: string }]: number };");
        Check(!HasAnyDiagnostic(mappedKeyofChecker),
            "A keyof-constrained mapped type must pass key assignability without diagnostics.");

        (Checker templateChecker, VariableDeclaration templateDeclaration) = Run(
            "let x: `a${string}`;");
        CheckerType templateType = ReadType(templateChecker, templateDeclaration);
        TemplateLiteralType templateData = templateType.AsTemplateLiteralType();
        Node templateTypeNode = templateDeclaration.Type
            ?? throw new InvalidOperationException("Template declaration has no type node.");
        Check(!HasAnyDiagnostic(templateChecker) &&
              templateType.Kind() == TypeKind.TemplateLiteral &&
              templateData.TextsData is ["a", ""] &&
              templateData.TypesData is { Length: 1 } templateTypes &&
              ReferenceEquals(templateTypes[0], templateChecker.StringType) &&
              ReferenceEquals(templateChecker.TypeNodeLinks.Get(templateTypeNode).ResolvedType, templateType),
            "A valid template literal type must preserve its text spans, placeholder type, and node-link identity.");

        (Checker invalidTemplateChecker, VariableDeclaration invalidTemplateDeclaration,
            List<TypeAssignabilityFailure> invalidTemplateFailures) = RunWithFailures(
                "let x: `a${symbol}`;");
        CheckerType invalidTemplateType = ReadType(invalidTemplateChecker, invalidTemplateDeclaration);
        TemplateLiteralTypeNode invalidTemplateNode = NodeCasts.AsTemplateLiteralTypeNode(
            invalidTemplateDeclaration.Type
            ?? throw new InvalidOperationException("Invalid template declaration has no type node."));
        TemplateLiteralTypeSpan invalidTemplateSpan = NodeCasts.AsTemplateLiteralTypeSpan(
            invalidTemplateNode.TemplateSpans?.Nodes?[0]
            ?? throw new InvalidOperationException("Invalid template type has no span."));
        Check(!HasAnyDiagnostic(invalidTemplateChecker) &&
              invalidTemplateFailures.Count == 1 &&
              ReferenceEquals(invalidTemplateFailures[0].Source, invalidTemplateChecker.ESSymbolType) &&
              ReferenceEquals(invalidTemplateFailures[0].Target, invalidTemplateChecker.TemplateConstraintType) &&
              ReferenceEquals(invalidTemplateFailures[0].ErrorNode, invalidTemplateSpan.Type) &&
              invalidTemplateFailures[0].Expression is null &&
              ReferenceEquals(invalidTemplateType, invalidTemplateChecker.StringType),
            "An invalid template placeholder must report one deferred TS2322 failure and resolve to string.");

        (Checker inferChecker, _) = Run("let x: infer U;");
        Check(HasDiagnostic(inferChecker, 1338),
            "An infer type outside a conditional extends clause must report TS1338.");

        (Checker parameterMissingChecker, _) = Run("let x: (value: Missing) => number;");
        Check(HasDiagnostic(parameterMissingChecker, 2304),
            "Missing function parameter type must report TS2304.");
        (Checker returnMissingChecker, _) = Run("let x: (value: string) => Missing;");
        Check(HasDiagnostic(returnMissingChecker, 2304),
            "Missing function return type must report TS2304.");

        (Checker qualifiedChecker, VariableDeclaration qualifiedDeclaration) = Run(
            "namespace N { export interface Box { value: string; } } let x: N.Box;");
        CheckerType qualifiedType = ReadType(qualifiedChecker, qualifiedDeclaration);
        Check(!HasAnyDiagnostic(qualifiedChecker) &&
              (qualifiedType.ObjectFlags() & ObjectFlags.Interface) != 0,
            "Qualified namespace type reference must resolve to its declared interface type.");

        (Checker deprecatedChecker, _) = Run(
            "/** @deprecated */ interface Old { value: string; } let x: Old;");
        Diagnostic[] deprecatedSuggestions = deprecatedChecker.SuggestionDiagnostics.GetDiagnostics();
        Check(deprecatedSuggestions.Length == 1 &&
              deprecatedSuggestions[0].Code() == 6385 &&
              deprecatedSuggestions[0].RelatedInformation()?.Length == 1 &&
              deprecatedSuggestions[0].RelatedInformation()![0].Code() == 2798,
            "Deprecated type reference must add the upstream suggestion and JSDoc related info.");

        return checks;
    }

    private static void ExpectUnsupported(Action action, string expectedToken, string key)
    {
        try
        {
            action();
        }
        catch (NotSupportedException exception) when (
            exception.Message.Contains(expectedToken, StringComparison.Ordinal))
        {
            return;
        }

        throw new InvalidDataException(
            $"Expected explicit NotSupportedException containing '{expectedToken}' for '{key}'.");
    }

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

        string[] candidates = explicitPath is not null
            ? [explicitPath]
            :
            [
                Path.Combine(Environment.CurrentDirectory, "..", "upstream", "tsc", "internal"),
                Path.Combine(Environment.CurrentDirectory, ".reference", "TypeScript", "tsc", "internal"),
            ];
        foreach (string candidate in candidates)
        {
            string fullPath = Path.GetFullPath(candidate);
            if (File.Exists(Path.Combine(fullPath, "checker", "checker.go")) &&
                File.Exists(Path.Combine(fullPath, "checker", "relater.go")) &&
                File.Exists(Path.Combine(fullPath, "binder", "binder.go")))
            {
                return fullPath;
            }
        }

        throw new DirectoryNotFoundException(
            "Upstream internal directory not found. Pass --upstream <tsc/internal>; " +
            "for example --upstream .reference/TypeScript/tsc/internal.");
    }

    private static async Task<List<string>> RunGoOracleAsync(string upstreamInternal)
    {
        string upstreamRoot = Directory.GetParent(upstreamInternal)?.FullName
            ?? throw new InvalidDataException("Upstream internal directory has no parent.");
        string goSumPath = Path.Combine(upstreamRoot, "go.sum");
        string hookPath = Path.Combine(AppContext.BaseDirectory, "oracle.go");
        if (!File.Exists(goSumPath))
        {
            throw new FileNotFoundException("Upstream go.sum was not found.", goSumPath);
        }

        if (!File.Exists(hookPath))
        {
            throw new FileNotFoundException("Oracle hook source was not found.", hookPath);
        }

        string tempDirectory = Path.Combine(
            Path.GetTempPath(),
            "tscs-checkdecl-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(tempDirectory);
        try
        {
            string overlayDirectory = Path.Combine(tempDirectory, "overlay");
            Directory.CreateDirectory(overlayDirectory);
            string tempHookPath = Path.Combine(overlayDirectory, "oracle.go");
            File.Copy(hookPath, tempHookPath);
            File.Copy(goSumPath, Path.Combine(tempDirectory, "go.sum"));

            await File.WriteAllTextAsync(
                Path.Combine(tempDirectory, "go.mod"),
                BuildGoModule(upstreamRoot),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            await File.WriteAllTextAsync(
                Path.Combine(tempDirectory, "main.go"),
                OracleMain,
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            string virtualPath = Path.Combine(upstreamInternal, "checker", "zz_tscs_checkdecl_oracle.go")
                .Replace('\\', '/');
            string backingPath = tempHookPath.Replace('\\', '/');
            string overlayJson = "{\"Replace\":{" +
                JsonSerializer.Serialize(virtualPath) + ":" + JsonSerializer.Serialize(backingPath) + "}}";
            await File.WriteAllTextAsync(
                Path.Combine(tempDirectory, "overlay.json"),
                overlayJson,
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            string goExecutable = Environment.GetEnvironmentVariable("TSCS_GO1274") is { Length: > 0 } configuredGo
                ? configuredGo
                : "go";
            string output = await RunProcessAsync(
                goExecutable,
                ["run", "-mod=mod", "-overlay", "overlay.json", "."],
                tempDirectory,
                new Dictionary<string, string>
                {
                    ["GOTOOLCHAIN"] = Path.IsPathRooted(goExecutable) ? "local" : "go1.27.4",
                    ["GOWORK"] = "off",
                    ["GOPROXY"] = "off",
                });
            return output.Replace("\r\n", "\n", StringComparison.Ordinal)
                .TrimEnd('\n')
                .Split('\n')
                .ToList();
        }
        finally
        {
            Directory.Delete(tempDirectory, recursive: true);
        }
    }

    private static string BuildGoModule(string upstreamRoot) =>
        "module github.com/microsoft/TypeScript/tsc/checkdecloracle\n\n" +
        "go 1.27\n\n" +
        "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
        $"replace github.com/microsoft/TypeScript/tsc => {upstreamRoot.Replace('\\', '/')}\n";

    private const string OracleMain = """
        package main

        import (
            "bufio"
            "fmt"
            "os"

            "github.com/microsoft/TypeScript/tsc/internal/checker"
        )

        func main() {
            lines, err := checker.RunTSCSCheckDeclOracle()
            if err != nil {
                fmt.Fprintln(os.Stderr, err)
                os.Exit(2)
            }
            w := bufio.NewWriter(os.Stdout)
            for _, line := range lines {
                fmt.Fprintln(w, line)
            }
            if err := w.Flush(); err != nil {
                fmt.Fprintln(os.Stderr, "flush output:", err)
                os.Exit(2)
            }
        }
        """;

    private static void Compare(IReadOnlyList<string> expected, IReadOnlyList<string> actual)
    {
        int count = Math.Max(expected.Count, actual.Count);
        for (int index = 0; index < count; index++)
        {
            string? expectedLine = index < expected.Count ? expected[index] : null;
            string? actualLine = index < actual.Count ? actual[index] : null;
            if (!string.Equals(expectedLine, actualLine, StringComparison.Ordinal))
            {
                var detail = new StringBuilder();
                detail.Append($"Go oracle mismatch at line {index + 1}.\n");
                detail.Append($"C#: {expectedLine ?? "<missing>"}\n");
                detail.Append($"Go: {actualLine ?? "<missing>"}");
                int last = Math.Min(count, index + 10);
                for (int follow = index + 1; follow < last; follow++)
                {
                    string? csharpFollow = follow < expected.Count ? expected[follow] : "<missing>";
                    string? goFollow = follow < actual.Count ? actual[follow] : "<missing>";
                    detail.Append($"\n[{follow + 1}] C#: {csharpFollow}\n[{follow + 1}] Go: {goFollow}");
                }

                throw new InvalidDataException(detail.ToString());
            }
        }
    }

    private static async Task<string> RunProcessAsync(
        string fileName,
        IEnumerable<string> arguments,
        string workingDirectory,
        IReadOnlyDictionary<string, string> environment)
    {
        var startInfo = new ProcessStartInfo(fileName)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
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

        using Process process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Failed to start " + fileName);
        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = process.StandardError.ReadToEndAsync();
        process.StandardInput.Close();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException($"{fileName} exceeded 120 seconds.");
        }

        string stdout = await stdoutTask;
        string stderr = await stderrTask;
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"{fileName} exited with {process.ExitCode.ToString(CultureInfo.InvariantCulture)}: {stderr}");
        }

        return stdout;
    }
}
