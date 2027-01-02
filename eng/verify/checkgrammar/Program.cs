// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: .reference/TypeScript/tsc/internal/checker/grammarchecks.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: differential verifier for the independent Checker/Grammar slice.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using TypeScriptCS.Ast;
using TypeScriptCS.Binder;
using TypeScriptCS.Checker;
using TypeScriptCS.Core;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.TsPath;
using InternalParser = TypeScriptCS.Parser.Parser;
using TsPathHelpers = TypeScriptCS.TsPath.TsPath;

namespace CheckGrammarVerifier;

internal static class Program
{
    private sealed record Case(
        string Name,
        string Source,
        string Operation,
        short TargetKind,
        int NodeIndex = 0,
        int Target = 99,
        int Module = 99,
        int Format = 99,
        int ImpliedFormat = 0,
        string FileName = "/oracle/grammar.ts",
        bool LegacyDecorators = false,
        bool VerbatimModuleSyntax = false);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private static async Task<int> Main(string[] args)
    {
        try
        {
            Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            string upstreamInternal = ResolveUpstreamInternal(args);
            List<Case> cases = BuildCases();
            List<string> expected = RunCases(cases);
            List<string> actual = await RunGoOracleAsync(upstreamInternal, cases);
            Compare(expected, actual);
            Console.WriteLine(
                $"PASS checker grammar: {cases.Count.ToString(CultureInfo.InvariantCulture)} " +
                $"differential source cases matched {expected.Count.ToString(CultureInfo.InvariantCulture)} observations.");
            return 0;
        }
        catch (Exception exception) when (
            exception is ArgumentException
                or InvalidDataException
                or InvalidOperationException
                or IOException
                or TimeoutException
                or UnauthorizedAccessException)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static List<Case> BuildCases()
    {
        static short K(Kind kind) => (short)kind;
        var cases = new List<Case>
        {
            new("params.valid", "function f(a: number, b?: string) {}", "parameters", K(Kind.FunctionDeclaration)),
            new("params.restNotLast", "function f(...a: number[], b: string) {}", "parameters", K(Kind.FunctionDeclaration)),
            new("params.restTrailingComma", "function f(...a: number[],) {}", "parameters", K(Kind.FunctionDeclaration)),
            new("params.restOptional", "function f(...a?: number[]) {}", "parameters", K(Kind.FunctionDeclaration)),
            new("params.restInitializer", "function f(...a = []) {}", "parameters", K(Kind.FunctionDeclaration)),
            new("params.optionalInitializer", "function f(a? = 1) {}", "parameters", K(Kind.FunctionDeclaration)),
            new("params.requiredAfterOptional", "function f(a?, b) {}", "parameters", K(Kind.FunctionDeclaration)),
            new("params.optionalThenInitialized", "function f(a?, b = 1) {}", "parameters", K(Kind.FunctionDeclaration)),
            new("params.utf8Offsets", "/*中文😀*/ function f(...a: number[], b) {}", "parameters", K(Kind.FunctionDeclaration)),
            new("params.malformedSuppressed", "function f(...a, b) { function broken( }", "parameters", K(Kind.FunctionDeclaration)),

            new("typeParams.empty", "function f<>() {}", "typeParameters", K(Kind.FunctionDeclaration)),
            new("typeParams.valid", "function f<T>() {}", "typeParameters", K(Kind.FunctionDeclaration)),
            new("arrow.mtsReserved", "export const f = <T>(x: T) => x;", "arrow", K(Kind.ArrowFunction), FileName: "/oracle/grammar.mts"),
            new("arrow.mtsTrailingComma", "export const f = <T,>(x: T) => x;", "arrow", K(Kind.ArrowFunction), FileName: "/oracle/grammar.mts"),
            new("arrow.mtsConstraint", "export const f = <T extends unknown>(x: T) => x;", "arrow", K(Kind.ArrowFunction), FileName: "/oracle/grammar.mts"),
            new("arrow.ctsReserved", "export const f = <T>(x: T) => x;", "arrow", K(Kind.ArrowFunction), FileName: "/oracle/grammar.cts"),
            new("arrow.newlineBefore", "const f = (x)\n=> x;", "arrow", K(Kind.ArrowFunction)),

            new("useStrict.initializer", "function f(a = 1) { \"use strict\"; }", "useStrict", K(Kind.FunctionDeclaration)),
            new("useStrict.multiple", "function f({a}: any, ...rest: any[]) { \"use strict\"; }", "useStrict", K(Kind.FunctionDeclaration)),
            new("useStrict.target2015", "function f(a = 1) { \"use strict\"; }", "useStrict", K(Kind.FunctionDeclaration), Target: (int)ScriptTarget.ES2015),
            new("functionLike.shortCircuit", "function f(...a, b) { \"use strict\"; }", "functionLike", K(Kind.FunctionDeclaration)),

            new("accessor.getValid", "class C { get x() { return 1; } }", "accessor", K(Kind.GetAccessor)),
            new("accessor.getParameter", "class C { get x(a) { return a; } }", "accessor", K(Kind.GetAccessor)),
            new("accessor.getThis", "class C { get x(this: C) { return 1; } }", "accessor", K(Kind.GetAccessor)),
            new("accessor.getThisPlusOne", "class C { get x(this: C, a: number) { return 1; } }", "accessor", K(Kind.GetAccessor)),
            new("accessor.getAmbient", "class C { get x(): number; }", "accessor", K(Kind.GetAccessor), FileName: "/oracle/grammar.d.ts"),
            new("accessor.getMissingBody", "class C { get x(): number; }", "accessor", K(Kind.GetAccessor)),
            new("accessor.getAbstract", "abstract class C { abstract get x(): number; }", "accessor", K(Kind.GetAccessor)),
            new("accessor.getAbstractBody", "abstract class C { abstract get x() { return 1; } }", "accessor", K(Kind.GetAccessor)),
            new("accessor.getInterfaceBody", "interface I { get x() { return 1; } }", "accessor", K(Kind.GetAccessor)),
            new("accessor.getTypeParameters", "class C { get x<T>() { return 1; } }", "accessor", K(Kind.GetAccessor)),
            new("accessor.setZero", "class C { set x() {} }", "accessor", K(Kind.SetAccessor)),
            new("accessor.setTwo", "class C { set x(a, b) {} }", "accessor", K(Kind.SetAccessor)),
            new("accessor.setThisAndValue", "class C { set x(this: C, v: number) {} }", "accessor", K(Kind.SetAccessor)),
            new("accessor.setRest", "class C { set x(...v: number[]) {} }", "accessor", K(Kind.SetAccessor)),
            new("accessor.setOptional", "class C { set x(v?: number) {} }", "accessor", K(Kind.SetAccessor)),
            new("accessor.setInitializer", "class C { set x(v = 1) {} }", "accessor", K(Kind.SetAccessor)),
            new("accessor.setReturnType", "class C { set x(v: number): void {} }", "accessor", K(Kind.SetAccessor)),
            new("accessor.setThreeWithThis", "class C { set x(this: C, v: number, z: number) {} }", "accessor", K(Kind.SetAccessor)),
            new("accessor.interfaceGet", "interface I { get x(): number; }", "accessor", K(Kind.GetAccessor)),
            new("accessor.typeLiteralSet", "type T = { set x(v: number); };", "accessor", K(Kind.SetAccessor)),

            new("binding.restLast", "const [a, ...b] = x;", "binding", K(Kind.BindingElement), NodeIndex: 1),
            new("binding.restNotLast", "const [...a, b] = x;", "binding", K(Kind.BindingElement)),
            new("binding.restTrailingComma", "const [...a,] = x;", "binding", K(Kind.BindingElement)),
            new("binding.restPropertyName", "const {...a: b} = x;", "binding", K(Kind.BindingElement)),
            new("binding.restInitializer", "const [...a = []] = x;", "binding", K(Kind.BindingElement)),
            new("binding.esModuleMarker", "export const __esModule = 1;", "esModuleMarker", K(Kind.VariableDeclaration)),
            new("binding.reservedLet", "const let = 1;", "letName", K(Kind.VariableDeclaration)),

            new("variableList.trailingComma", "let a = 1,;", "variableList", K(Kind.VariableDeclarationList)),
            new("variableList.forInUsing", "for (using x in y) {}", "variableList", K(Kind.VariableDeclarationList)),
            new("variableList.ambientUsing", "declare using x: any;", "variableList", K(Kind.VariableDeclarationList)),
            new("variableList.caseUsing", "switch (x) { case 1: using y = z; break; }", "variableList", K(Kind.VariableDeclarationList)),
            new("awaitUsing.script", "await using x = y;", "variableList", K(Kind.VariableDeclarationList)),
            new("awaitUsing.module", "export {}; await using x = y;", "variableList", K(Kind.VariableDeclarationList), Target: (int)ScriptTarget.ES2017),
            new("awaitUsing.oldTarget", "export {}; await using x = y;", "variableList", K(Kind.VariableDeclarationList), Target: (int)ScriptTarget.ES2016),
            new("awaitUsing.commonjs", "export {}; await using x = y;", "variableList", K(Kind.VariableDeclarationList), Module: (int)ModuleKind.CommonJS, Format: (int)ModuleKind.CommonJS),
            new("awaitUsing.nodeCommonjs", "export {}; await using x = y;", "variableList", K(Kind.VariableDeclarationList), Module: (int)ModuleKind.NodeNext, Format: (int)ModuleKind.CommonJS, ImpliedFormat: (int)ModuleKind.CommonJS),
            new("awaitUsing.nonAsync", "function f() { await using x = y; }", "variableList", K(Kind.VariableDeclarationList)),
            new("awaitUsing.async", "async function f() { await using x = y; }", "variableList", K(Kind.VariableDeclarationList)),
            new("awaitUsing.staticBlock", "class C { static { await using x = y; } }", "variableList", K(Kind.VariableDeclarationList)),
            new("await.script", "await x;", "await", K(Kind.AwaitExpression)),
            new("await.nonAsync", "function f() { await x; }", "await", K(Kind.AwaitExpression)),
            new("await.parameterInitializer", "async function f(x = await y) {}", "await", K(Kind.AwaitExpression)),
            new("await.staticBlock", "class C { static { await x; } }", "await", K(Kind.AwaitExpression)),

            new("constructor.params", "class C { constructor<T>() {} }", "constructorTypeParams", K(Kind.Constructor)),
            new("constructor.annotation", "class C { constructor(): void {} }", "constructorTypeAnnotation", K(Kind.Constructor)),
            new("constructor.valid", "class C { constructor() {} }", "constructorTypeParams", K(Kind.Constructor)),

            new("property.ambientConstLiteral", "declare const x = 1;", "ambientInitializer", K(Kind.VariableDeclaration)),
            new("property.ambientConstBigInt", "declare const x = -1n;", "ambientInitializer", K(Kind.VariableDeclaration)),
            new("property.ambientConstInvalid", "declare const x = foo();", "ambientInitializer", K(Kind.VariableDeclaration)),
            new("property.ambientLetInitializer", "declare let x = 1;", "ambientInitializer", K(Kind.VariableDeclaration)),
            new("property.interfaceInitializer", "interface I { x: number = 1; }", "property", K(Kind.PropertySignature)),
            new("property.typeLiteralInitializer", "type T = { x: number = 1 };", "property", K(Kind.PropertySignature)),
            new("property.constructorFieldInterface", "interface I { 'constructor': number; }", "property", K(Kind.PropertySignature)),
            new("property.constructorFieldClass", "class C { 'constructor': number; }", "property", K(Kind.PropertyDeclaration)),
            new("property.definiteInitializer", "class C { x!: number = 1; }", "property", K(Kind.PropertyDeclaration)),
            new("property.definiteNoType", "class C { x!; }", "property", K(Kind.PropertyDeclaration)),
            new("property.definiteStatic", "class C { static x!: number; }", "property", K(Kind.PropertyDeclaration)),
            new("property.definiteAmbient", "class C { x!: number; }", "property", K(Kind.PropertyDeclaration), FileName: "/oracle/grammar.d.ts"),
            new("property.definiteValid", "class C { x!: number; }", "property", K(Kind.PropertyDeclaration)),
            new("property.definiteAbstract", "abstract class C { abstract x!: number; }", "property", K(Kind.PropertyDeclaration)),
            new("property.computedLiteral", "class C { [1]: number; }", "property", K(Kind.PropertyDeclaration)),
            new("property.computedInvalid", "class C { [foo()]: number; }", "property", K(Kind.PropertyDeclaration)),
            new("property.interfaceAmbientInitializer", "interface I { x: number = 1; }", "ambientInitializer", K(Kind.PropertySignature)),

            new("index.validString", "interface I { [x: string]: number }", "indexSignature", K(Kind.IndexSignature)),
            new("index.validNumber", "interface I { [x: number]: string }", "indexSignature", K(Kind.IndexSignature)),
            new("index.validSymbol", "interface I { [x: symbol]: string }", "indexSignature", K(Kind.IndexSignature)),
            new("index.literal", "interface I { [x: 'a']: number }", "indexSignature", K(Kind.IndexSignature)),
            new("index.boolean", "interface I { [x: boolean]: number }", "indexSignature", K(Kind.IndexSignature)),
            new("index.twoParameters", "interface I { [x: string, y: number]: number }", "indexSignatureParams", K(Kind.IndexSignature)),
            new("index.restParameter", "interface I { [...x: string[]]: number }", "indexSignatureParams", K(Kind.IndexSignature)),
            new("index.question", "interface I { [x?: string]: number }", "indexSignatureParams", K(Kind.IndexSignature)),
            new("index.initializer", "interface I { [x: string = 'a']: number }", "indexSignatureParams", K(Kind.IndexSignature)),
            new("index.trailingComma", "interface I { [x: string,]: number }", "indexSignatureParams", K(Kind.IndexSignature)),
            new("index.parameterAccessibility", "interface I { [public x: string]: number }", "indexSignature", K(Kind.IndexSignature)),

            new("typeOperator.readonlyArray", "let x: readonly string[];", "typeOperator", K(Kind.TypeOperator)),
            new("typeOperator.readonlyTuple", "let x: readonly [string];", "typeOperator", K(Kind.TypeOperator)),
            new("typeOperator.readonlyInvalid", "let x: readonly string;", "typeOperator", K(Kind.TypeOperator)),
            new("typeOperator.uniqueConst", "declare const x: unique symbol;", "typeOperator", K(Kind.TypeOperator)),
            new("typeOperator.uniqueLet", "let x: unique symbol;", "typeOperator", K(Kind.TypeOperator)),
            new("typeOperator.uniqueBinding", "const {x}: unique symbol = y;", "typeOperator", K(Kind.TypeOperator)),
            new("typeOperator.uniqueClassValid", "class C { static readonly x: unique symbol; }", "typeOperator", K(Kind.TypeOperator)),
            new("typeOperator.uniqueClassInvalid", "class C { readonly x: unique symbol; }", "typeOperator", K(Kind.TypeOperator)),
            new("typeOperator.uniqueInterfaceValid", "interface I { readonly x: unique symbol; }", "typeOperator", K(Kind.TypeOperator)),
            new("typeOperator.uniqueInterfaceInvalid", "interface I { x: unique symbol; }", "typeOperator", K(Kind.TypeOperator)),
            new("typeOperator.uniqueInvalidContext", "type T = unique symbol;", "typeOperator", K(Kind.TypeOperator)),
            new("typeOperator.uniqueWrongInner", "let x: unique string;", "typeOperator", K(Kind.TypeOperator)),

            new("meta.newInvalid", "const x = new.foo;", "metaProperty", K(Kind.MetaProperty)),
            new("meta.importInvalidBare", "const x = import.foo;", "metaProperty", K(Kind.MetaProperty)),
            new("meta.importInvalidCall", "const x = import.foo();", "metaProperty", K(Kind.MetaProperty)),
            new("meta.sourceBare", "const x = import.source;", "metaProperty", K(Kind.MetaProperty)),
            new("meta.sourceCall", "const x = import.source('m');", "metaProperty", K(Kind.MetaProperty)),
            new("meta.meta", "const x = import.meta;", "metaProperty", K(Kind.MetaProperty)),
            new("meta.target", "function f() { return new.target; }", "metaProperty", K(Kind.MetaProperty)),

            new("numeric.safe", "const x = 9007199254740991;", "numeric", K(Kind.NumericLiteral)),
            new("numeric.tooLarge", "const x = 9007199254740992;", "numeric", K(Kind.NumericLiteral)),
            new("numeric.scientific", "const x = 1e30;", "numeric", K(Kind.NumericLiteral)),
            new("numeric.fractional", "const x = 9007199254740992.0;", "numeric", K(Kind.NumericLiteral)),
            new("numeric.hexLarge", "const x = 0x20000000000000;", "numeric", K(Kind.NumericLiteral)),
            new("bigint.targetOld", "const x = 1n;", "bigInt", K(Kind.BigIntLiteral), Target: (int)ScriptTarget.ES2019),
            new("bigint.targetES2020", "const x = 1n;", "bigInt", K(Kind.BigIntLiteral), Target: (int)ScriptTarget.ES2020),
            new("bigint.ambient", "declare const x = 1n;", "bigInt", K(Kind.BigIntLiteral), Target: (int)ScriptTarget.ES5, FileName: "/oracle/grammar.d.ts"),
            new("bigint.literalType", "type T = 1n;", "bigInt", K(Kind.BigIntLiteral), Target: (int)ScriptTarget.ES5),
            new("bigint.negativeLiteralType", "type T = -1n;", "bigInt", K(Kind.BigIntLiteral), Target: (int)ScriptTarget.ES5),

            new("attributes.valid", "import x from 'm' with { type: 'json' };", "importAttributes", K(Kind.ImportAttributes)),
            new("attributes.nonString", "import x from 'm' with { type: foo };", "importAttributes", K(Kind.ImportAttributes)),
            new("attributes.typeValid", "type T = { type: 'json' };", "importAttributesType", K(Kind.TypeLiteral)),
            new("attributes.typeReadonly", "type T = { readonly type: 'json' };", "importAttributesType", K(Kind.TypeLiteral)),
            new("attributes.typeMissing", "type T = { type };", "importAttributesType", K(Kind.TypeLiteral)),
            new("attributes.typeOptional", "type T = { type?: 'json' };", "importAttributesType", K(Kind.TypeLiteral)),
            new("attributes.typeNumericName", "type T = { 1: 'json' };", "importAttributesType", K(Kind.TypeLiteral)),
            new("attributes.typeResolutionMode", "type T = { 'resolution-mode': 'import' };", "importAttributesType", K(Kind.TypeLiteral)),
            new("attributes.typeNonString", "type T = { type: string };", "importAttributesType", K(Kind.TypeLiteral)),
            new("attributes.typeNonProperty", "type T = { (): void };", "importAttributesType", K(Kind.TypeLiteral)),
            new("export.nestedTypeSpecifier", "export type { type x } from 'm';", "exportDeclaration", K(Kind.ExportDeclaration)),
            new("import.nestedTypeSpecifier", "import type { type x } from 'm';", "typeOnlyBindings", K(Kind.NamedImports)),
            new("typeArguments.empty", "class C extends B<> {}", "typeArguments", K(Kind.ExpressionWithTypeArguments)),

            new("typeArguments.tailComma", "class C extends B<string,> {}", "typeArguments", K(Kind.ExpressionWithTypeArguments)),
            new("taggedTemplate.optional", "const x = a?.`b`;", "taggedTemplate", K(Kind.TaggedTemplateExpression)),
            new("taggedTemplate.valid", "const x = a`b`;", "taggedTemplate", K(Kind.TaggedTemplateExpression)),
            new("computed.comma", "class C { [(a, b)](): void; }", "computedPropertyName", K(Kind.ComputedPropertyName)),
            new("computed.literal", "class C { [1](): void; }", "computedPropertyName", K(Kind.ComputedPropertyName)),

            new("method.valid", "class C { async m() {} }", "method", K(Kind.MethodDeclaration)),
            new("method.generatorValid", "class C { *m() { yield 1; } }", "method", K(Kind.MethodDeclaration)),
            new("method.objectAsync", "const o = { async m() {}, m2() {} };", "method", K(Kind.MethodDeclaration)),
            new("method.objectOptional", "const o = { m?() {} };", "method", K(Kind.MethodDeclaration)),
            new("method.objectMissingBody", "const o = { m(); };", "method", K(Kind.MethodDeclaration)),
            new("method.generatorAmbient", "declare function* f(): number;", "method", K(Kind.FunctionDeclaration)),
            new("method.generatorOverload", "function* f(): number;", "method", K(Kind.FunctionDeclaration)),
            new("method.interfaceComputedInvalid", "interface I { [foo()](): void; }", "method", K(Kind.MethodSignature)),
            new("method.ambientComputedInvalid", "class C { [foo()](): void; }", "method", K(Kind.MethodDeclaration), FileName: "/oracle/grammar.d.ts"),
            new("method.overloadComputedInvalid", "class C { [foo()](): void; [bar()](): void; }", "method", K(Kind.MethodDeclaration)),
            new("method.typeLiteralComputedInvalid", "type T = { [foo()](): void };", "method", K(Kind.MethodSignature)),

            new("yield.valid", "function* f() { yield 1; }", "yield", K(Kind.YieldExpression)),
            new("yield.invalid", "function f() { yield 1; }", "yield", K(Kind.YieldExpression)),
            new("yield.parameterInitializer", "function* f(x = yield 1) {}", "yield", K(Kind.YieldExpression)),

            new("modifiers.exportDefaultClass", "export default class C {}", "modifiers", K(Kind.ClassDeclaration)),
            new("modifiers.asyncFunction", "async function f() {}", "modifiers", K(Kind.FunctionDeclaration)),
            new("modifiers.exportAsyncFunction", "export async function f() {}", "modifiers", K(Kind.FunctionDeclaration)),
            new("modifiers.asyncAfterExport", "async export function f() {}", "modifiers", K(Kind.FunctionDeclaration)),
            new("modifiers.duplicateExport", "export export function f() {}", "modifiers", K(Kind.FunctionDeclaration)),
            new("modifiers.declareAsync", "declare async function f() {}", "modifiers", K(Kind.FunctionDeclaration)),
            new("modifiers.asyncDeclare", "async declare function f() {}", "modifiers", K(Kind.FunctionDeclaration)),
            new("modifiers.duplicateAccessibility", "class C { public private x: number; }", "modifiers", K(Kind.PropertyDeclaration)),
            new("modifiers.staticAfterReadonly", "class C { readonly static x: number; }", "modifiers", K(Kind.PropertyDeclaration)),
            new("modifiers.publicStatic", "class C { public static x: number; }", "modifiers", K(Kind.PropertyDeclaration)),
            new("modifiers.asyncGetter", "class C { async get x() { return 1; } }", "modifiers", K(Kind.GetAccessor)),
            new("modifiers.duplicateStatic", "class C { static static x: number; }", "modifiers", K(Kind.PropertyDeclaration)),
            new("modifiers.accessorProperty", "class C { accessor x: number; }", "modifiers", K(Kind.PropertyDeclaration)),
            new("modifiers.accessorMethod", "class C { accessor x() {} }", "modifiers", K(Kind.MethodDeclaration)),
            new("modifiers.readonlyAccessor", "class C { readonly accessor x: number; }", "modifiers", K(Kind.PropertyDeclaration)),
            new("modifiers.accessorReadonly", "class C { accessor readonly x: number; }", "modifiers", K(Kind.PropertyDeclaration)),
            new("modifiers.declareAccessor", "class C { declare accessor x: number; }", "modifiers", K(Kind.PropertyDeclaration)),
            new("modifiers.accessorDeclare", "class C { accessor declare x: number; }", "modifiers", K(Kind.PropertyDeclaration)),
            new("modifiers.exportClassField", "class C { export x: number; }", "modifiers", K(Kind.PropertyDeclaration)),
            new("modifiers.abstractOutsideAbstract", "class C { abstract x: number; }", "modifiers", K(Kind.PropertyDeclaration)),
            new("modifiers.abstractInsideAbstract", "abstract class C { abstract x: number; }", "modifiers", K(Kind.PropertyDeclaration)),
            new("modifiers.staticAbstract", "abstract class C { static abstract x: number; }", "modifiers", K(Kind.PropertyDeclaration)),
            new("modifiers.privateAbstract", "abstract class C { private abstract x: number; }", "modifiers", K(Kind.PropertyDeclaration)),
            new("modifiers.abstractPrivate", "abstract class C { abstract private x: number; }", "modifiers", K(Kind.PropertyDeclaration)),
            new("modifiers.asyncAbstractMethod", "abstract class C { async abstract x(): void; }", "modifiers", K(Kind.MethodDeclaration)),
            new("modifiers.abstractAsyncMethod", "abstract class C { abstract async x(): void; }", "modifiers", K(Kind.MethodDeclaration)),
            new("modifiers.thisParameter", "function f(public this: any) {}", "modifiers", K(Kind.Parameter)),
            new("modifiers.parameterBindingProperty", "class C { constructor(public {x}: any) {} }", "modifiers", K(Kind.Parameter)),
            new("modifiers.parameterRestProperty", "class C { constructor(public ...x: any[]) {} }", "modifiers", K(Kind.Parameter)),
            new("modifiers.declareImportEquals", "declare import x = require('m');", "modifiers", K(Kind.ImportEqualsDeclaration)),
            new("modifiers.declareImport", "declare import x from 'm';", "modifiers", K(Kind.ImportDeclaration)),
            new("modifiers.defaultBeforeExport", "default export class C {}", "modifiers", K(Kind.ClassDeclaration)),
            new("modifiers.declareAbstract", "declare abstract class C {}", "modifiers", K(Kind.ClassDeclaration)),
            new("modifiers.abstractDeclare", "abstract declare class C {}", "modifiers", K(Kind.ClassDeclaration)),
            new("modifiers.overrideDeclare", "class C { override declare x: number; }", "modifiers", K(Kind.PropertyDeclaration)),
            new("modifiers.declareOverride", "class C { declare override x: number; }", "modifiers", K(Kind.PropertyDeclaration)),
            new("modifiers.asyncStatic", "class C { async static x() {} }", "modifiers", K(Kind.MethodDeclaration)),
            new("modifiers.staticOverride", "class C { static override x: number; }", "modifiers", K(Kind.PropertyDeclaration)),
            new("modifiers.overrideStatic", "class C { override static x: number; }", "modifiers", K(Kind.PropertyDeclaration)),
            new("modifiers.readonlyOverride", "class C { readonly override x: number; }", "modifiers", K(Kind.PropertyDeclaration)),
            new("modifiers.overrideReadonly", "class C { override readonly x: number; }", "modifiers", K(Kind.PropertyDeclaration)),
            new("modifiers.overridePublic", "class C { override public x: number; }", "modifiers", K(Kind.PropertyDeclaration)),
            new("modifiers.inClassProperty", "class C { in x: number; }", "modifiers", K(Kind.PropertyDeclaration)),
            new("modifiers.inTypeParameter", "interface I<in T> {}", "modifiers", K(Kind.TypeParameter)),
            new("modifiers.outInTypeParameter", "interface I<out in T> {}", "modifiers", K(Kind.TypeParameter), NodeIndex: 0),
            new("modifiers.inFunctionTypeParameter", "function f<in T>() {}", "modifiers", K(Kind.TypeParameter)),
            new("modifiers.constFunctionTypeParameter", "function f<const T>() {}", "modifiers", K(Kind.TypeParameter)),
            new("modifiers.constInterfaceTypeParameter", "interface I<const T> {}", "modifiers", K(Kind.TypeParameter)),
            new("modifiers.constEnum", "const enum E { A }", "modifiers", K(Kind.EnumDeclaration)),
            new("modifiers.publicEnum", "public enum E {}", "modifiers", K(Kind.EnumDeclaration)),
            new("modifiers.declareExport", "declare export const x: number;", "modifiers", K(Kind.VariableStatement)),
            new("modifiers.exportUsing", "export using x = y;", "modifiers", K(Kind.VariableStatement)),
            new("modifiers.exportDeclareVariable", "export declare const x: number;", "modifiers", K(Kind.VariableStatement)),
            new("modifiers.staticClass", "static class C {}", "modifiers", K(Kind.ClassDeclaration)),
            new("modifiers.asyncClass", "async class C {}", "modifiers", K(Kind.ClassDeclaration)),
            new("modifiers.abstractFunction", "abstract function f() {}", "modifiers", K(Kind.FunctionDeclaration)),
            new("modifiers.exportNamespace", "export namespace N {}", "modifiers", K(Kind.ModuleDeclaration)),
            new("modifiers.staticNamespaceMember", "namespace N { static function f() {} }", "modifiers", K(Kind.FunctionDeclaration)),

            new("decorators.classValid", "@dec class C {}", "modifiers", K(Kind.ClassDeclaration)),
            new("decorators.functionIllegal", "@dec function f() {}", "modifiers", K(Kind.FunctionDeclaration)),
            new("decorators.variableIllegal", "@dec let x = 1;", "modifiers", K(Kind.VariableStatement)),
            new("decorators.methodValid", "class C { @dec m() {} }", "modifiers", K(Kind.MethodDeclaration)),
            new("decorators.propertyValid", "class C { @dec x: number; }", "modifiers", K(Kind.PropertyDeclaration)),
            new("decorators.abstractPropertyIllegal", "abstract class C { @dec abstract x: number; }", "modifiers", K(Kind.PropertyDeclaration)),
            new("decorators.methodOverload", "class C { @dec m(); @dec m() {} }", "modifiers", K(Kind.MethodDeclaration)),
            new("decorators.bothAccessorsNative", "class C { @dec get x() { return 1; } @dec set x(v) {} }", "modifiers", K(Kind.SetAccessor)),
            new("decorators.bothAccessorsLegacy", "class C { @dec get x() { return 1; } @dec set x(v) {} }", "modifiers", K(Kind.SetAccessor), LegacyDecorators: true),
            new("decorators.classExpressionLegacy", "const C = @dec class {};", "modifiers", K(Kind.ClassExpression), LegacyDecorators: true),
            new("decorators.leadingAndTrailing", "@dec export @dec class C {}", "modifiers", K(Kind.ClassDeclaration)),
            new("decorators.exportDecoratorDefault", "export @dec default class C {}", "modifiers", K(Kind.ClassDeclaration)),
            new("decorators.decoratorExportDefault", "@dec export default class C {}", "modifiers", K(Kind.ClassDeclaration)),
            new("decorators.paramLegacyValid", "class C { constructor(@dec x: number) {} }", "modifiers", K(Kind.Parameter), LegacyDecorators: true),
            new("decorators.paramNativeInvalid", "class C { constructor(@dec x: number) {} }", "modifiers", K(Kind.Parameter)),
            new("decorators.privateLegacyInvalid", "class C { @dec #x: number; }", "modifiers", K(Kind.PropertyDeclaration), LegacyDecorators: true),
            new("decorators.privateNativeValid", "class C { @dec #x: number; }", "modifiers", K(Kind.PropertyDeclaration)),
            new("modifiers.verbatimCommonJsExport", "export const x = 1;", "modifiers", K(Kind.VariableStatement), Module: (int)ModuleKind.CommonJS, Format: (int)ModuleKind.CommonJS, VerbatimModuleSyntax: true),
            new("modifiers.verbatimCommonJsType", "export type T = number;", "modifiers", K(Kind.TypeAliasDeclaration), Module: (int)ModuleKind.CommonJS, Format: (int)ModuleKind.CommonJS, VerbatimModuleSyntax: true),
        };
        return cases;
    }

    private static List<string> RunCases(List<Case> cases)
    {
        var lines = new List<string>();
        foreach (Case testCase in cases)
        {
            try
            {
                lines.Add("case\t" + testCase.Name);
                SourceFile file = ParseAndBind(testCase);
                Node target = FindNode(file, (Kind)testCase.TargetKind, testCase.NodeIndex);
                Checker checker = CreateChecker(testCase);
                bool? result = Execute(checker, target, testCase.Operation);
                lines.Add("return\t" + (result is null ? "void" : result.Value ? "true" : "false"));
                AppendDiagnostics(lines, "diag", checker.Diagnostics.GetDiagnostics());
                AppendDiagnostics(lines, "suggestion", checker.SuggestionDiagnostics.GetDiagnostics());
            }
            catch (Exception exception) when (exception is InvalidOperationException or InvalidDataException or NotSupportedException)
            {
                throw new InvalidDataException(testCase.Name + ": " + exception.Message, exception);
            }
        }

        return lines;
    }

    private static SourceFile ParseAndBind(Case testCase)
    {
        RootedFilePath filePath = TsPathHelpers.RootedFilePathFromNormalized(testCase.FileName);
        var options = new SourceFileParseOptions
        {
            FileName = filePath,
            PathKey = CaseSensitivity.CaseSensitive.PathKey(filePath.AsPath()),
        };
        SourceFile file = InternalParser.ParseSourceFile(options, testCase.Source, ScriptKind.TS);
        Binder.BindSourceFile(file);
        return file;
    }

    private static Node FindNode(SourceFile file, Kind kind, int index)
    {
        if (kind == Kind.SourceFile)
        {
            if (index != 0)
            {
                throw new InvalidDataException("Only one SourceFile root exists.");
            }

            return file;
        }

        Node? found = null;
        int seen = 0;
        var kinds = new HashSet<Kind>();
        bool Visit(Node node)
        {
            kinds.Add(node.Kind);
            if (node.Kind == kind && seen++ == index)
            {
                found = node;
                return true;
            }

            return node.ForEachChild(Visit);
        }

        file.ForEachChild(Visit);
        return found ?? throw new InvalidDataException(
            $"No node of kind {kind} at index {index.ToString(CultureInfo.InvariantCulture)}; found {string.Join(",", kinds)}.");
    }

    private static Checker CreateChecker(Case testCase)
    {
        var target = (ScriptTarget)testCase.Target;
        var module = (ModuleKind)testCase.Module;
        var checker = new Checker
        {
            LanguageVersion = target,
            ModuleKind = module,
            LegacyDecorators = testCase.LegacyDecorators,
            CompilerOptions = new CompilerOptions
            {
                Target = target,
                Module = module,
                VerbatimModuleSyntax = testCase.VerbatimModuleSyntax ? Tristate.TSTrue : Tristate.TSUnknown,
            },
            EmitModuleFormatProvider = _ => (ModuleKind)testCase.Format,
            SourceFileMetaDataProvider = _ => new SourceFileMetaData
            {
                ImpliedNodeFormat = (ModuleKind)testCase.ImpliedFormat,
            },
            StrictNullChecks = false,
            ExactOptionalPropertyTypes = false,
            NoImplicitAny = false,
            UseUnknownInCatchVariables = false,
        };
        checker.InitializePrimitiveTypes();
        checker.InitializeExpressionTypes();
        return checker;
    }

    private static bool? Execute(Checker checker, Node node, string operation)
    {
        return operation switch
        {
            "modifiers" => checker.CheckGrammarModifiers(node),
            "parameters" => checker.CheckGrammarParameterList(NodeAccessors.FunctionLikeData(node)!.Parameters!),
            "typeParameters" => checker.CheckGrammarTypeParameterList(
                NodeAccessors.TypeParameterList(node), Ast.GetSourceFileOfNode(node)!),
            "useStrict" => checker.CheckGrammarForUseStrictSimpleParameterList(node),
            "functionLike" => checker.CheckGrammarFunctionLikeDeclaration(node),
            "arrow" => checker.CheckGrammarArrowFunction(node, Ast.GetSourceFileOfNode(node)!),
            "accessor" => checker.CheckGrammarAccessor(node),
            "binding" => checker.CheckGrammarBindingElement(NodeCasts.AsBindingElement(node)),
            "esModuleMarker" => checker.CheckGrammarForEsModuleMarkerInBindingName(NodeAccessors.Name(node)!),
            "letName" => checker.CheckGrammarNameInLetOrConstDeclarations(NodeAccessors.Name(node)!),
            "variableList" => checker.CheckGrammarVariableDeclarationList(NodeCasts.AsVariableDeclarationList(node)),
            "await" => checker.CheckGrammarAwaitOrAwaitUsing(node),
            "constructorTypeParams" => checker.CheckGrammarConstructorTypeParameters(NodeCasts.AsConstructorDeclaration(node)),
            "constructorTypeAnnotation" => checker.CheckGrammarConstructorTypeAnnotation(NodeCasts.AsConstructorDeclaration(node)),
            "property" => checker.CheckGrammarProperty(node),
            "ambientInitializer" => checker.CheckAmbientInitializer(node),
            "indexSignature" => checker.CheckGrammarIndexSignature(NodeCasts.AsIndexSignatureDeclaration(node)),
            "indexSignatureParams" => checker.CheckGrammarIndexSignatureParameters(NodeCasts.AsIndexSignatureDeclaration(node)),
            "typeOperator" => checker.CheckGrammarTypeOperatorNode(NodeCasts.AsTypeOperatorNode(node)),
            "metaProperty" => checker.CheckGrammarMetaProperty(NodeCasts.AsMetaProperty(node)),
            "numeric" => RunVoid(() => checker.CheckGrammarNumericLiteral(NodeCasts.AsNumericLiteral(node))),
            "bigInt" => checker.CheckGrammarBigIntLiteral(NodeCasts.AsBigIntLiteral(node)),
            "importAttributes" => checker.CheckGrammarImportAttributeValues(NodeCasts.AsImportAttributes(node)),
            "importAttributesType" => checker.CheckGrammarImportAttributesType(NodeCasts.AsTypeLiteralNode(node)),
            "exportDeclaration" => checker.CheckGrammarExportDeclaration(NodeCasts.AsExportDeclaration(node)),
            "typeOnlyBindings" => checker.CheckGrammarTypeOnlyNamedImportsOrExports(node),
            "typeArguments" => checker.CheckGrammarTypeArguments(node, NodeAccessors.TypeArgumentList(node)),
            "taggedTemplate" => checker.CheckGrammarTaggedTemplateChain(NodeCasts.AsTaggedTemplateExpression(node)),
            "computedPropertyName" => checker.CheckGrammarComputedPropertyName(node),
            "method" => checker.CheckGrammarMethod(node),
            "yield" => checker.CheckGrammarYieldExpression(node),
            _ => throw new InvalidDataException("Unknown operation: " + operation),
        };
    }

    private static bool? RunVoid(Action action)
    {
        action();
        return null;
    }

    private static void AppendDiagnostics(List<string> lines, string prefix, Diagnostic[] diagnostics)
    {
        for (int index = 0; index < diagnostics.Length; index++)
        {
            Diagnostic diagnostic = diagnostics[index];
            lines.Add(FormatDiagnostic(prefix, index.ToString(CultureInfo.InvariantCulture), diagnostic, null));
            Diagnostic[] related = diagnostic.RelatedInformation() ?? [];
            for (int relatedIndex = 0; relatedIndex < related.Length; relatedIndex++)
            {
                lines.Add(FormatDiagnostic(
                    prefix + ".related",
                    index.ToString(CultureInfo.InvariantCulture) + "." + relatedIndex.ToString(CultureInfo.InvariantCulture),
                    related[relatedIndex],
                    diagnostic));
            }
        }
    }

    private static string FormatDiagnostic(string prefix, string index, Diagnostic diagnostic, Diagnostic? parent)
    {
        string args = string.Join('\u001f', diagnostic.MessageArgs() ?? []);
        return string.Join('\t',
            prefix,
            parent is null ? index : index,
            diagnostic.File() is null ? "0" : "1",
            diagnostic.Pos().ToString(CultureInfo.InvariantCulture),
            diagnostic.End().ToString(CultureInfo.InvariantCulture),
            diagnostic.Code().ToString(CultureInfo.InvariantCulture),
            ((int)diagnostic.Category()).ToString(CultureInfo.InvariantCulture),
            B64(diagnostic.MessageKey().Value),
            B64(args),
            diagnostic.SkippedOnNoEmit() ? "1" : "0",
            diagnostic.ReportsUnnecessary() ? "1" : "0",
            diagnostic.ReportsDeprecated() ? "1" : "0",
            parent is null ? (diagnostic.RelatedInformation()?.Length ?? 0).ToString(CultureInfo.InvariantCulture) : "-");
    }

    private static string B64(string value) => Convert.ToBase64String(Encoding.UTF8.GetBytes(value));

    private static string ResolveUpstreamInternal(string[] args)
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
                throw new ArgumentException("Usage: --upstream <tsc/internal>");
            }
        }

        IEnumerable<string> candidates = explicitPath is not null
            ? [explicitPath]
            : [
                Path.Combine(Directory.GetCurrentDirectory(), "..", "upstream", "tsc", "internal"),
                Path.Combine(Directory.GetCurrentDirectory(), ".reference", "TypeScript", "tsc", "internal"),
            ];
        foreach (string candidate in candidates)
        {
            string fullPath = Path.GetFullPath(candidate);
            if (File.Exists(Path.Combine(fullPath, "checker", "grammarchecks.go")) &&
                File.Exists(Path.Combine(fullPath, "..", "go.mod")))
            {
                return fullPath;
            }
        }

        throw new DirectoryNotFoundException(
            "Upstream internal directory not found. Pass --upstream <tsc/internal>.");
    }

    private static async Task<List<string>> RunGoOracleAsync(string upstreamInternal, List<Case> cases)
    {
        string upstreamRoot = Directory.GetParent(upstreamInternal)?.FullName
            ?? throw new InvalidDataException("Upstream internal directory has no parent.");
        string goSumPath = Path.Combine(upstreamRoot, "go.sum");
        string hookPath = Path.Combine(AppContext.BaseDirectory, "oracle_hook.go");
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
            "tscs-checkgrammar-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(tempDirectory);
        try
        {
            string overlayDirectory = Path.Combine(tempDirectory, "overlay");
            Directory.CreateDirectory(overlayDirectory);
            string tempHookPath = Path.Combine(overlayDirectory, "oracle_hook.go");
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
            string virtualPath = Path.Combine(upstreamInternal, "checker", "zz_tscs_checkgrammar_oracle.go")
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
                    ["GOTOOLCHAIN"] = "go1.27.4",
                    ["GOWORK"] = "off",
                    ["GOPROXY"] = "off",
                },
                JsonSerializer.Serialize(cases, JsonOptions));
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
        "module github.com/microsoft/TypeScript/tsc/checkgrammaroracle\n\n" +
        "go 1.27\n\n" +
        "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
        $"replace github.com/microsoft/TypeScript/tsc => {upstreamRoot.Replace('\\', '/')}\n";

    private const string OracleMain = """
        package main

        import (
            "os"

            "github.com/microsoft/TypeScript/tsc/internal/checker"
        )

        func main() {
            if err := checker.RunTSCSCheckGrammarOracle(os.Stdin, os.Stdout); err != nil {
                _, _ = os.Stderr.WriteString(err.Error() + "\n")
                os.Exit(2)
            }
        }
        """;

    private static void Compare(IReadOnlyList<string> expected, IReadOnlyList<string> actual)
    {
        int count = Math.Max(expected.Count, actual.Count);
        string? currentCase = null;
        for (int index = 0; index < count; index++)
        {
            string? expectedLine = index < expected.Count ? expected[index] : null;
            string? actualLine = index < actual.Count ? actual[index] : null;
            if (expectedLine is not null && expectedLine.StartsWith("case\t", StringComparison.Ordinal))
            {
                currentCase = expectedLine["case\t".Length..];
            }

            if (!string.Equals(expectedLine, actualLine, StringComparison.Ordinal))
            {
                string expectedDisplay = expectedLine ?? "<missing>";
                string actualDisplay = actualLine ?? "<missing>";
                throw new InvalidDataException(
                    $"Go oracle mismatch in case {currentCase ?? "<unknown>"} at line {index + 1}.\nC#: {expectedDisplay}\nGo: {actualDisplay}");
            }
        }
    }

    private static async Task<string> RunProcessAsync(
        string fileName,
        IEnumerable<string> arguments,
        string workingDirectory,
        IReadOnlyDictionary<string, string> environment,
        string stdin)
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
        try
        {
            await process.StandardInput.WriteAsync(stdin);
            process.StandardInput.Close();
        }
        catch (IOException)
        {
            // Preserve the child's compilation or runtime error reported through stderr.
        }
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
