// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go and
// .reference/TypeScript/tsc/internal/checker/grammarchecks.go.
// Apache-2.0 modifications: offline differential verifier for the
// TypeScriptCS Checker/ClassChecking slice using real parsed and bound sources
// plus a temporary overlay oracle over the read-only upstream Go checker.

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
using AstApi = TypeScriptCS.Ast.Ast;
using CheckerType = TypeScriptCS.Checker.Type;
using InternalParser = TypeScriptCS.Parser.Parser;
using TsPathHelpers = TypeScriptCS.TsPath.TsPath;

namespace CheckClassVerifier;

internal static class Program
{
    private sealed record Case(
        string Name,
        string Source,
        string Operation,
        short TargetKind,
        int NodeIndex = 0,
        int Target = (int)ScriptTarget.ES2015,
        int Module = (int)ModuleKind.None,
        int Format = (int)ModuleKind.None,
        bool StrictNullChecks = false,
        bool StrictPropertyInitialization = false,
        bool NoImplicitAny = false,
        bool NoImplicitOverride = false,
        bool LegacyDecorators = false);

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
            int unsupportedChecks = VerifyUnsupportedBoundaries();
            int identityChecks = VerifyClassTypeAndMemberIdentity();
            int uniqueSymbolChecks = VerifyUniqueSymbolRegistration();
            Console.WriteLine(
                $"PASS checker class: {cases.Count.ToString(CultureInfo.InvariantCulture)} " +
                $"differential source cases matched {expected.Count.ToString(CultureInfo.InvariantCulture)} observations; " +
                $"{unsupportedChecks.ToString(CultureInfo.InvariantCulture)} unsupported boundaries failed explicitly; " +
                $"{identityChecks.ToString(CultureInfo.InvariantCulture)} class identity/member checks passed; " +
                $"{uniqueSymbolChecks.ToString(CultureInfo.InvariantCulture)} unique-symbol registry checks passed.");
            return 0;
        }
        catch (Exception exception) when (
            exception is ArgumentException
                or InvalidDataException
                or InvalidOperationException
                or IOException
                or NotSupportedException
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
        return
        [
            new("grammar.valid", "class C {}", "classGrammar", K(Kind.ClassDeclaration)),
            new("grammar.duplicateExtends", "class A {} class B {} class C extends A extends B {}", "heritageGrammar", K(Kind.ClassDeclaration), NodeIndex: 2),
            new("grammar.extendsAfterImplements", "interface I {} class A {} class C implements I extends A {}", "heritageGrammar", K(Kind.ClassDeclaration), NodeIndex: 1),
            new("grammar.duplicateImplements", "interface I {} class C implements I implements I {}", "heritageGrammar", K(Kind.ClassDeclaration), NodeIndex: 0),
            new("grammar.multipleExtends", "class A {} class B {} class C extends A, B {}", "heritageGrammar", K(Kind.ClassDeclaration), NodeIndex: 2),
            new("grammar.extendsTrailingComma", "class A {} class C extends A, {}", "heritageGrammar", K(Kind.ClassDeclaration), NodeIndex: 1),
            new("grammar.emptyTypeArguments", "class A {} class C extends A<> {}", "classGrammar", K(Kind.ClassDeclaration), NodeIndex: 1),
            new("grammar.parseErrorSuppression", "class C { x: string = ; } class D extends A, B {}", "heritageGrammar", K(Kind.ClassDeclaration), NodeIndex: 1),

            new("type.empty", "class C {}", "observeClass", K(Kind.ClassDeclaration)),
            new("type.basicProperty", "class C { x: string; }", "observeClass", K(Kind.ClassDeclaration)),
            new("type.staticInstanceSplit", "class C { static x: number; y: boolean; }", "observeClass", K(Kind.ClassDeclaration)),
            new("type.generic", "class Box<T> { value: T; static tag: string; }", "observeClass", K(Kind.ClassDeclaration)),
            new("type.classReference", "class Box<T> { value: T; } class C { box: Box<string>; }", "observeClass", K(Kind.ClassDeclaration), NodeIndex: 1),
            new("type.inheritedMembers", "class A { x: string; static sx: number; } class B extends A { y: boolean; static sy: string; }", "observeClass", K(Kind.ClassDeclaration), NodeIndex: 1),
            new("type.inheritedGeneric", "class A<T> { x: T; } class B extends A<string> { y: number; }", "observeClass", K(Kind.ClassDeclaration), NodeIndex: 1),
            new("type.explicitConstructor", "class C { constructor(x: string) {} }", "observeClass", K(Kind.ClassDeclaration)),
            new("type.derivedConstructor", "class A<T> { constructor(x: T) {} } class B extends A<string> {}", "observeClass", K(Kind.ClassDeclaration), NodeIndex: 1),
            new("type.outerFunctionGeneric", "function f<T>() { class C { x: T; } }", "observeClass", K(Kind.ClassDeclaration)),
            new("type.uniqueSymbolStatic", "class C { static readonly x: unique symbol; }", "observeClass", K(Kind.ClassDeclaration)),
            new("type.uniqueSymbolPair", "class C { static readonly first: unique symbol; static readonly second: unique symbol; }", "observeClass", K(Kind.ClassDeclaration)),

            new("decl.validEmpty", "class C {}", "class", K(Kind.ClassDeclaration)),
            new("decl.propertyTypes", "class C { x: string; y?: number; static z: boolean; }", "class", K(Kind.ClassDeclaration)),
            new("decl.uniqueSymbolValid", "class C { static readonly x: unique symbol; }", "class", K(Kind.ClassDeclaration)),
            new("decl.uniqueSymbolInstance", "class C { readonly x: unique symbol; }", "class", K(Kind.ClassDeclaration)),
            new("decl.uniqueSymbolMutable", "class C { static x: unique symbol; }", "class", K(Kind.ClassDeclaration)),
            new("decl.uniqueSymbolParenthesized", "class C { static readonly x: (unique symbol); }", "class", K(Kind.ClassDeclaration)),
            new("decl.uniqueSymbolInvalidOperand", "class C { static readonly x: unique string; }", "class", K(Kind.ClassDeclaration)),
            new("decl.typeOperatorReadonlyInvalid", "class C { static readonly x: readonly string; }", "class", K(Kind.ClassDeclaration)),
            new("decl.propertyInitializer", "class C { x: string = \"ok\"; y = 1; }", "class", K(Kind.ClassDeclaration)),
            new("decl.initializerMismatchPrimitive", "class C { x: string = 1; }", "class", K(Kind.ClassDeclaration)),
            new("decl.initializerMismatchClass", "class A {} class C { x: A = \"bad\"; }", "class", K(Kind.ClassDeclaration), NodeIndex: 1),
            new("decl.staticName", "class C { static name: string; }", "class", K(Kind.ClassDeclaration)),
            new("decl.staticNameDefine", "class C { static name: string; }", "class", K(Kind.ClassDeclaration), Target: (int)ScriptTarget.ES2022),
            new("decl.staticLength", "class C { static length: number; }", "class", K(Kind.ClassDeclaration)),
            new("decl.staticCaller", "class C { static caller: string; }", "class", K(Kind.ClassDeclaration)),
            new("decl.staticArguments", "class C { static arguments: number; }", "class", K(Kind.ClassDeclaration)),
            new("decl.staticPrototype", "class C { static prototype: string; }", "class", K(Kind.ClassDeclaration)),
            new("decl.duplicateProperty", "class C { x: string; x: number; }", "class", K(Kind.ClassDeclaration)),
            new("decl.duplicateModifiers", "class C { readonly x: string; x: string; }", "class", K(Kind.ClassDeclaration)),
            new("decl.duplicateOptional", "class C { x?: string; x: string; }", "class", K(Kind.ClassDeclaration)),
            new("decl.propertyAccessorDuplicate", "class C { x: string; get x(): string { return \"\"; } }", "classLike", K(Kind.ClassDeclaration)),
            new("decl.abstractInitializer", "abstract class C { abstract x: string = \"\"; }", "class", K(Kind.ClassDeclaration)),
            new("decl.abstractInitializerMismatch", "abstract class C { abstract x: string = 1; }", "class", K(Kind.ClassDeclaration)),
            new("decl.definiteValid", "class C { x!: string; }", "class", K(Kind.ClassDeclaration)),
            new("decl.definiteInitializer", "class C { x!: string = \"\"; }", "class", K(Kind.ClassDeclaration)),
            new("decl.definiteStatic", "class C { static x!: string; }", "class", K(Kind.ClassDeclaration)),
            new("decl.constructorTypeParams", "class C { constructor<T>() {} }", "class", K(Kind.ClassDeclaration)),
            new("decl.constructorAnnotation", "class C { constructor(): void {} }", "class", K(Kind.ClassDeclaration)),
            new("decl.constructorParams", "class C { constructor(a?: string, b: string) {} }", "class", K(Kind.ClassDeclaration)),
            new("decl.constructorUntypedLoose", "class C { constructor(a) {} }", "class", K(Kind.ClassDeclaration)),
            new("decl.constructorUntypedNoImplicit", "class C { constructor(a) {} }", "class", K(Kind.ClassDeclaration), NoImplicitAny: true),
            new("decl.constructorClassParameter", "class A {} class C { constructor(a: A) {} }", "class", K(Kind.ClassDeclaration), NodeIndex: 1),
            new("decl.fieldConstructor", "class C { 'constructor': number; }", "class", K(Kind.ClassDeclaration)),
            new("decl.unannotatedLoose", "class C { x; }", "class", K(Kind.ClassDeclaration)),
            new("decl.unannotatedNoImplicitAny", "class C { x; }", "class", K(Kind.ClassDeclaration), NoImplicitAny: true),

            new("extends.valid", "class A { x: string; } class B extends A { y: number; }", "class", K(Kind.ClassDeclaration), NodeIndex: 1),
            new("extends.null", "class C extends null {}", "class", K(Kind.ClassDeclaration)),
            new("extends.any", "declare const A: any; class C extends A { x: string; }", "class", K(Kind.ClassDeclaration)),
            new("extends.nonConstructor", "let x: number; class C extends x {}", "class", K(Kind.ClassDeclaration)),
            new("extends.recursive", "class A extends A {}", "class", K(Kind.ClassDeclaration)),
            new("extends.mutualCycle", "class A extends B {} class B extends A {}", "class", K(Kind.ClassDeclaration)),
            new("extends.genericMissingArity", "class A<T> {} class B extends A {}", "class", K(Kind.ClassDeclaration), NodeIndex: 1),
            new("extends.genericTooManyArity", "class A<T> {} class B extends A<string, number> {}", "class", K(Kind.ClassDeclaration), NodeIndex: 1),
            new("extends.instanceMismatch", "class A { x: string; } class B extends A { x: number; }", "class", K(Kind.ClassDeclaration), NodeIndex: 1),
            new("extends.genericMismatch", "class A<T> { x: T; } class B extends A<string> { x: number; }", "class", K(Kind.ClassDeclaration), NodeIndex: 1),
            new("extends.staticMismatch", "class A { static x: string; } class B extends A { static x: number; }", "class", K(Kind.ClassDeclaration), NodeIndex: 1),
            new("extends.recursiveCallableParameter", "interface R { m(x: R): R; } class A implements R { m(x: R): R { return x; } } class B extends A { m(x: R): R { return x; } }", "class", K(Kind.ClassDeclaration), NodeIndex: 1),
            new("extends.recursiveAbstractCallable", "abstract class A { abstract m(x: A): A; } abstract class B extends A { abstract m(x: B): B; }", "class", K(Kind.ClassDeclaration), NodeIndex: 1),
            new("extends.privateConstructor", "class A { private constructor() {} } class B extends A {}", "classLike", K(Kind.ClassDeclaration), NodeIndex: 1),
            new("extends.privateNominalMismatch", "class A { private x: string; } class B extends A { private x: string; }", "class", K(Kind.ClassDeclaration), NodeIndex: 1),
            new("extends.propertyOverMethod", "class A { m(): string { return \"\"; } } class B extends A { m: string; }", "classLike", K(Kind.ClassDeclaration), NodeIndex: 1),
            new("extends.propertyOverMethodWithParams", "class A { m(x: string): number { return 1; } } class B extends A { m: string; }", "classLike", K(Kind.ClassDeclaration), NodeIndex: 1),
            new("extends.methodOverProperty", "class A { m: string; } class B extends A { m(): string { return \"\"; } }", "classLike", K(Kind.ClassDeclaration), NodeIndex: 1),

            new("implements.missingProperty", "interface I { x: string; } class C implements I { y: number; }", "class", K(Kind.ClassDeclaration)),
            new("implements.twoMissingProperties", "interface I { x: string; y: number; } class C implements I {}", "class", K(Kind.ClassDeclaration)),
            new("implements.sixMissingProperties", "interface I { a: string; b: string; c: string; d: string; e: string; f: string; } class C implements I {}", "class", K(Kind.ClassDeclaration)),
            new("implements.class", "class A {} class C implements A {}", "class", K(Kind.ClassDeclaration), NodeIndex: 1),
            new("implements.indexMissing", "interface I { [k: string]: number; } class C implements I {}", "class", K(Kind.ClassDeclaration)),
            new("implements.callableInterface", "interface I { (): void; } class C implements I {}", "class", K(Kind.ClassDeclaration)),
            new("implements.recursiveCallable", "interface I { m(x: I): I; } class C implements I { m(x: I): I { return x; } }", "class", K(Kind.ClassDeclaration)),

            new("override.noBase", "class C { override x: string; }", "class", K(Kind.ClassDeclaration)),
            new("override.missingBaseMember", "class A {} class B extends A { override x: string; }", "class", K(Kind.ClassDeclaration), NodeIndex: 1),
            new("override.misspelledBaseMember", "class A { value: string; } class B extends A { override valu: string; }", "classLike", K(Kind.ClassDeclaration), NodeIndex: 1),
            new("override.valid", "class A { x: string; } class B extends A { override x: string; }", "class", K(Kind.ClassDeclaration), NodeIndex: 1),
            new("override.noImplicit", "class A { x: string; } class B extends A { x: string; }", "class", K(Kind.ClassDeclaration), NodeIndex: 1, NoImplicitOverride: true),
            new("override.fieldOverwrite", "class A { x: string; } class B extends A { x: string; }", "classLike", K(Kind.ClassDeclaration), NodeIndex: 1, Target: (int)ScriptTarget.ES2022),
            new("computed.classMember", "class C { override [foo()]: string; }", "classLike", K(Kind.ClassDeclaration)),
            new("abstract.inheritedMissing", "abstract class A { abstract x: string; } class B extends A {}", "class", K(Kind.ClassDeclaration), NodeIndex: 1),
            new("abstract.inheritedImplemented", "abstract class A { abstract x: string; } class B extends A { x: string; }", "class", K(Kind.ClassDeclaration), NodeIndex: 1),
            new("abstract.twoMissing", "abstract class A { abstract a: string; abstract b: number; } class B extends A {}", "class", K(Kind.ClassDeclaration), NodeIndex: 1),
            new("abstract.sixMissing", "abstract class A { abstract a: string; abstract b: string; abstract c: string; abstract d: string; abstract e: string; abstract f: string; } class B extends A {}", "class", K(Kind.ClassDeclaration), NodeIndex: 1),
            new("abstract.classExpressionMissing", "abstract class A { abstract x: string; } const X = class extends A {};", "classLike", K(Kind.ClassExpression)),

            new("index.propertyConstraint", "class C { [k: string]: number; x: string; }", "class", K(Kind.ClassDeclaration)),
            new("index.duplicate", "class C { [k: string]: number; [s: string]: string; }", "class", K(Kind.ClassDeclaration)),
            new("index.mutualConstraint", "class C { [k: string]: number; [s: number]: string; }", "class", K(Kind.ClassDeclaration)),

            new("init.requiredUninitialized", "class C { x: string; }", "class", K(Kind.ClassDeclaration), StrictNullChecks: true, StrictPropertyInitialization: true),
            new("init.initialized", "class C { x: string = \"ok\"; }", "class", K(Kind.ClassDeclaration), StrictNullChecks: true, StrictPropertyInitialization: true),
            new("init.definite", "class C { x!: string; }", "class", K(Kind.ClassDeclaration), StrictNullChecks: true, StrictPropertyInitialization: true),
            new("init.abstract", "abstract class C { abstract x: string; }", "class", K(Kind.ClassDeclaration), StrictNullChecks: true, StrictPropertyInitialization: true),
            new("init.optional", "class C { x?: string; }", "class", K(Kind.ClassDeclaration), StrictNullChecks: true, StrictPropertyInitialization: true),
            new("init.any", "class C { x: any; }", "class", K(Kind.ClassDeclaration), StrictNullChecks: true, StrictPropertyInitialization: true),
            new("init.constructorMissing", "class C { x: string; constructor() {} }", "class", K(Kind.ClassDeclaration), StrictNullChecks: true, StrictPropertyInitialization: true),
            new("init.constructorAssigned", "class C { x: string; constructor() { this.x = \"ok\"; } }", "classLike", K(Kind.ClassDeclaration), StrictNullChecks: true, StrictPropertyInitialization: true),
            new("init.constructorAssignedParameter", "class C { x: string; constructor(v: string) { this.x = v; } }", "classLike", K(Kind.ClassDeclaration), StrictNullChecks: true, StrictPropertyInitialization: true),
            new("init.noImplicitAnyInferred", "class C { x; constructor() { this.x = 1; } }", "classLike", K(Kind.ClassDeclaration), StrictNullChecks: true, StrictPropertyInitialization: true, NoImplicitAny: true),
            new("init.noImplicitAnySuggested", "class C { x; constructor() { this.x = 1; } }", "classLike", K(Kind.ClassDeclaration), StrictNullChecks: true, StrictPropertyInitialization: true, NoImplicitAny: false),

            new("name.object", "class Object {}", "class", K(Kind.ClassDeclaration)),
            new("name.objectES2015", "class Object {}", "class", K(Kind.ClassDeclaration), Module: (int)ModuleKind.ES2015, Format: (int)ModuleKind.ES2015),
            new("name.reserved", "class string {}", "class", K(Kind.ClassDeclaration)),
            new("name.defaultAnonymous", "export default class {}", "class", K(Kind.ClassDeclaration)),
            new("container.if", "if (true) class C {}", "class", K(Kind.ClassDeclaration)),
            new("container.function", "function f() { class C {} }", "class", K(Kind.ClassDeclaration)),
            new("container.arrow", "const f = () => { class C {} };", "class", K(Kind.ClassDeclaration)),
            new("container.typedArrow", "const f = (x: string) => { class C {} };", "class", K(Kind.ClassDeclaration)),

            new("method.validReturn", "class C { m(): number { return 1; } }", "method", K(Kind.MethodDeclaration)),
            new("method.returnMismatch", "class C { m(): string { return 42; } }", "method", K(Kind.MethodDeclaration)),
            new("method.missingReturn", "class C { m(): string {} }", "method", K(Kind.MethodDeclaration)),
            new("method.validVoid", "class C { m(): void {} }", "method", K(Kind.MethodDeclaration)),
            new("method.abstractWithBody", "abstract class C { abstract m(): void {} }", "method", K(Kind.MethodDeclaration)),
            new("method.abstractWithoutBody", "abstract class C { abstract m(): void; }", "method", K(Kind.MethodDeclaration)),
            new("method.overloads", "class C { m(x: string): string; m(x: string): string { return x; } }", "class", K(Kind.ClassDeclaration)),
            new("method.overloadMissingImpl", "class C { m(x: string): string; }", "class", K(Kind.ClassDeclaration)),
            new("method.overloadModifiers", "class C { private m(x: string): string; m(x: string): string { return x; } }", "class", K(Kind.ClassDeclaration)),
            new("method.overloadIncompatible", "class C { m(x: string): string; m(x: number): string { return \"\"; } }", "class", K(Kind.ClassDeclaration)),
            new("method.duplicateImplementation", "class C { m(): number { return 1; } m(): number { return 1; } }", "class", K(Kind.ClassDeclaration)),
            new("method.untypedParamNoImplicit", "class C { m(x): void {} }", "method", K(Kind.MethodDeclaration), NoImplicitAny: true),
            new("method.untypedParamSuggestion", "class C { m(x): void {} }", "method", K(Kind.MethodDeclaration)),
            new("method.overloadFlags", "class C { private m(): void; m(): void {} }", "class", K(Kind.ClassDeclaration)),
            new("method.ifStatementBody", "class C { m(b: boolean): void { if (b) {} } }", "method", K(Kind.MethodDeclaration)),
            new("method.privateName", "class C { #m(): number { return 1; } }", "method", K(Kind.MethodDeclaration)),

            new("ctor.valid", "class C { constructor(x: number) {} }", "constructor", K(Kind.Constructor)),
            new("ctor.empty", "class C { constructor() {} }", "constructor", K(Kind.Constructor)),
            new("ctor.typeParams", "class C { constructor<T>() {} }", "constructor", K(Kind.Constructor)),
            new("ctor.returnAnnotation", "class C { constructor(): void {} }", "constructor", K(Kind.Constructor)),
            new("ctor.untypedNoImplicit", "class C { constructor(a) {} }", "constructor", K(Kind.Constructor), NoImplicitAny: true),
            new("ctor.untypedSuggestion", "class C { constructor(a) {} }", "constructor", K(Kind.Constructor)),
            new("ctor.parameterProperty", "class C { constructor(public value: number) {} }", "constructor", K(Kind.Constructor)),
            new("ctor.parameterPropertyGeneric", "class Wrapper<T> { constructor(public value: T) {} }", "class", K(Kind.ClassDeclaration)),
            new("ctor.parameterPropertyOverloadOnly", "class C { constructor(public x: number); }", "class", K(Kind.ClassDeclaration)),
            new("ctor.parameterPropertyConstructorName", "class C { constructor(public constructor: number) {} }", "constructor", K(Kind.Constructor)),
            new("ctor.overloads", "class C { constructor(x: string); constructor(x: number); constructor(x: any) {} }", "class", K(Kind.ClassDeclaration)),
            new("ctor.overloadMissingImpl", "class C { constructor(x: string); }", "class", K(Kind.ClassDeclaration)),
            new("ctor.multipleImplementations", "class C { constructor() {} constructor() {} }", "class", K(Kind.ClassDeclaration)),
            new("ctor.derivedMissingSuper", "class A {} class B extends A { constructor() {} }", "constructor", K(Kind.Constructor), NodeIndex: 0),
            new("ctor.extendsNullNoSuper", "class C extends null { constructor() {} }", "constructor", K(Kind.Constructor)),
            new("ctor.parameterInitializer", "class C { constructor(x: number = 1) {} }", "constructor", K(Kind.Constructor)),
            new("ctor.optionalParameter", "class C { constructor(x?: number) {} }", "constructor", K(Kind.Constructor)),
            new("ctor.optionalBeforeRequired", "class C { constructor(a?: number, b: number) {} }", "constructor", K(Kind.Constructor)),
            new("ctor.ifStatementBody", "class C { constructor(b: boolean) { if (b) {} } }", "constructor", K(Kind.Constructor)),

            new("accessor.getterValid", "class C { get x(): number { return 1; } }", "accessor", K(Kind.GetAccessor)),
            new("accessor.getterMismatch", "class C { get x(): string { return 42; } }", "accessor", K(Kind.GetAccessor)),
            new("accessor.getterNoReturn", "class C { get x(): number {} }", "accessor", K(Kind.GetAccessor)),
            new("accessor.setterValid", "class C { set x(v: number) {} }", "accessor", K(Kind.SetAccessor)),
            new("accessor.setterReturnVoid", "class C { set x(v: number) { return; } }", "accessor", K(Kind.SetAccessor)),
            new("accessor.setterReturnValue", "class C { set x(v: number) { return 1; } }", "accessor", K(Kind.SetAccessor)),
            new("accessor.constructorGetter", "class C { get constructor(): number { return 1; } }", "accessor", K(Kind.GetAccessor)),
            new("accessor.constructorSetter", "class C { set constructor(v: number) {} }", "accessor", K(Kind.SetAccessor)),
            new("accessor.getterParams", "class C { get x(v: number): number { return 1; } }", "accessor", K(Kind.GetAccessor)),
            new("accessor.setterNoParams", "class C { set x() {} }", "accessor", K(Kind.SetAccessor)),
            new("accessor.setterReturnType", "class C { set x(v: number): void {} }", "accessor", K(Kind.SetAccessor)),
            new("accessor.pairValid", "class C { get x(): number { return 1; } set x(v: number) {} }", "class", K(Kind.ClassDeclaration)),
            new("accessor.pairAbstractMismatch", "abstract class C { abstract get x(): number; set x(v: number) {} }", "class", K(Kind.ClassDeclaration)),
            new("accessor.pairAccessibility", "class C { protected get x(): number { return 1; } set x(v: number) {} }", "class", K(Kind.ClassDeclaration)),
            new("accessor.getterAnnotationFromSetter", "class C { get x() { return 1; } set x(v: number) {} }", "class", K(Kind.ClassDeclaration)),
            new("accessor.setterUntypedNoImplicit", "class C { set x(v) {} }", "accessor", K(Kind.SetAccessor), NoImplicitAny: true),

            new("smoke.abstractHierarchy", "abstract class Base { abstract run(): void; } class Ready extends Base { run(): void {} }", "class", K(Kind.ClassDeclaration), NodeIndex: 1),
            new("smoke.methodOverrideValid", "class Base { value(): number { return 1; } } class Child extends Base { value(): number { return 2; } }", "class", K(Kind.ClassDeclaration), NodeIndex: 1),
            new("smoke.methodOverrideMismatch", "class Base { value(): number { return 1; } } class Child extends Base { value(): string { return \"x\"; } }", "class", K(Kind.ClassDeclaration), NodeIndex: 1),
            new("smoke.classMultipleErrors", "class Broken { count: number = \"bad\"; label(): string { return 42; } }", "class", K(Kind.ClassDeclaration)),
            new("decl.uniqueSymbolProperty", "class C { static readonly x: unique symbol; }", "class", K(Kind.ClassDeclaration)),
        ];
    }

    private static List<string> RunCases(List<Case> cases)
    {
        var lines = new List<string>();
        foreach (Case testCase in cases)
        {
            try
            {
                lines.Add("case\t" + testCase.Name);
                SourceFile file = ParseAndBind(testCase.Source);
                Node target = FindNode(file, (Kind)testCase.TargetKind, testCase.NodeIndex);
                Checker checker = CreateChecker(testCase, file);
                (bool? result, List<string> observations) = Execute(checker, file, target, testCase.Operation);
                lines.AddRange(observations);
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

    private static SourceFile ParseAndBind(string source)
    {
        RootedFilePath filePath = TsPathHelpers.RootedFilePathFromNormalized("/oracle/check-class.ts");
        var options = new SourceFileParseOptions
        {
            FileName = filePath,
            PathKey = CaseSensitivity.CaseSensitive.PathKey(filePath.AsPath()),
        };
        SourceFile file = InternalParser.ParseSourceFile(options, source, ScriptKind.TS);
        Binder.BindSourceFile(file);
        return file;
    }

    private static Node FindNode(SourceFile file, Kind kind, int index)
    {
        Node? found = null;
        int seen = 0;
        bool Visit(Node node)
        {
            if (node.Kind == kind && seen++ == index)
            {
                found = node;
                return true;
            }

            return node.ForEachChild(Visit);
        }

        file.ForEachChild(Visit);
        return found ?? throw new InvalidDataException(
            $"No node of kind {kind} at index {index.ToString(CultureInfo.InvariantCulture)}.");
    }

    private static Checker CreateChecker(Case testCase, SourceFile file)
    {
        var target = (ScriptTarget)testCase.Target;
        var module = (ModuleKind)testCase.Module;
        var options = new CompilerOptions
        {
            Target = target,
            Module = module,
            StrictNullChecks = testCase.StrictNullChecks ? Tristate.TSTrue : Tristate.TSFalse,
            StrictPropertyInitialization = testCase.StrictPropertyInitialization ? Tristate.TSTrue : Tristate.TSFalse,
            NoImplicitAny = testCase.NoImplicitAny ? Tristate.TSTrue : Tristate.TSFalse,
            NoImplicitOverride = testCase.NoImplicitOverride ? Tristate.TSTrue : Tristate.TSFalse,
        };
        var checker = new Checker
        {
            LanguageVersion = target,
            ModuleKind = module,
            LegacyDecorators = testCase.LegacyDecorators,
            CompilerOptions = options,
            StrictNullChecks = testCase.StrictNullChecks,
            StrictPropertyInitialization = testCase.StrictPropertyInitialization,
            NoImplicitAny = testCase.NoImplicitAny,
            ExactOptionalPropertyTypes = false,
            NoImplicitThis = false,
            UseUnknownInCatchVariables = false,
            EmitModuleFormatProvider = _ => (ModuleKind)testCase.Format,
            SourceFileMetaDataProvider = _ => new SourceFileMetaData
            {
                ImpliedNodeFormat = (ModuleKind)testCase.Format,
            },
        };
        checker.InitializePrimitiveTypes();
        checker.InitializeExpressionTypes();
        InitializeStandaloneGlobals(checker, file);
        return checker;
    }

    private static void InitializeStandaloneGlobals(Checker checker, SourceFile file)
    {
        CheckerType any = checker.AnyType ?? throw new InvalidOperationException("AnyType not initialized.");
        checker.GlobalObjectType = any;
        checker.GlobalFunctionType = any;
        checker.GlobalCallableFunctionType = any;
        checker.GlobalNewableFunctionType = any;
        checker.GlobalStringType = any;
        checker.GlobalNumberType = any;
        checker.GlobalBigIntType = any;
        checker.GlobalBooleanType = any;
        checker.GlobalESSymbolType = any;
        checker.AnyFunctionType = any;
        checker.EmptyObjectType = any;
        checker.AnyArrayType = any;
        // Keep the automatic-array marker distinct from any, matching the unique
        // fallback used by InitializeGlobalTypes when no global Array type exists.
        checker.AutoArrayType = checker.NewAnonymousType(null, null, null, null, null);
        checker.AnyReadonlyArrayType = any;
        checker.GlobalESSymbolConstructorTypeSymbol = null;
        checker.AnyBaseTypeIndexInfo = IndexInfo.NewIndexInfo(
            checker.StringType ?? throw new InvalidOperationException("StringType not initialized."),
            any,
            isReadonly: false,
            declaration: null);

        if (AstApi.IsExternalOrCommonJSModule(file) || file.Locals is null)
        {
            return;
        }

        foreach ((_, Symbol? symbol) in file.Locals.All())
        {
            if (symbol is not null)
            {
                checker.MergeGlobalSymbol(symbol);
            }
        }
    }

    private static (bool? Result, List<string> Observations) Execute(
        Checker checker,
        SourceFile file,
        Node node,
        string operation)
    {
        var observations = new List<string>();
        switch (operation)
        {
            case "class":
                checker.CheckClassDeclaration(node);
                return (null, observations);
            case "classLike":
                checker.CheckClassLikeDeclaration(node);
                return (null, observations);
            case "classGrammar":
                return (checker.CheckGrammarClassLikeDeclaration(node), observations);
            case "heritageGrammar":
                return (checker.CheckGrammarClassDeclarationHeritageClauses(node, file), observations);
            case "property":
                checker.CheckPropertyDeclaration(node);
                return (null, observations);
            case "method":
                checker.CheckMethodDeclaration(node);
                return (null, observations);
            case "constructor":
                checker.CheckConstructorDeclaration(node);
                return (null, observations);
            case "accessor":
                checker.CheckAccessorDeclaration(node);
                return (null, observations);
            case "observeClass":
                checker.CheckClassLikeDeclaration(node);
                ObserveClass(checker, node, observations);
                return (null, observations);
            default:
                throw new InvalidDataException("Unknown operation: " + operation);
        }
    }

    private static void ObserveClass(Checker checker, Node node, List<string> lines)
    {
        Symbol symbol = Binder.GetSymbol(node)
            ?? throw new InvalidOperationException("Observed class declaration has no symbol.");
        CheckerType classType = checker.GetDeclaredTypeOfClass(symbol);
        InterfaceType instance = classType.AsInterfaceType()!;
        CheckerType staticType = checker.GetTypeOfClass(symbol);
        checker.EnsureClassStaticTypeMembers(staticType);
        CheckerType[] bases = checker.GetBaseTypesForClassChecking(classType) ?? [];

        void Emit(string key, string value) => lines.Add(key + "\t" + value);
        Emit("instance.type", checker.TypeToStringForClassChecking(classType));
        Emit("instance.kind", ((int)classType.Kind()).ToString(CultureInfo.InvariantCulture));
        Emit("instance.flags", ((uint)classType.Flags()).ToString(CultureInfo.InvariantCulture));
        Emit("instance.objectFlags", ((uint)classType.ObjectFlags()).ToString(CultureInfo.InvariantCulture));
        Emit("instance.this", instance.ThisTypeData is not null ? "1" : "0");
        Emit("instance.localTypeParams", (instance.LocalTypeParameters()?.Length ?? 0).ToString(CultureInfo.InvariantCulture));
        Emit("bases.count", bases.Length.ToString(CultureInfo.InvariantCulture));
        for (int index = 0; index < bases.Length; index++)
        {
            Emit("base." + index.ToString(CultureInfo.InvariantCulture), checker.TypeToStringForClassChecking(bases[index]));
        }

        Emit("static.type", checker.TypeToStringForClassChecking(staticType));
        Symbol[] staticProperties = checker.GetPropertiesOfType(staticType) ?? [];
        Emit("static.props", staticProperties.Length.ToString(CultureInfo.InvariantCulture));
        for (int index = 0; index < staticProperties.Length; index++)
        {
            string prefix = "static.prop." + index.ToString(CultureInfo.InvariantCulture);
            Emit(prefix + ".name", staticProperties[index].Name());
            Emit(prefix + ".type", checker.TypeToStringForClassChecking(
                checker.GetTypeOfSymbolForClassChecking(staticProperties[index])));
        }

        Symbol[] instanceProperties = checker.GetPropertiesOfType(classType) ?? [];
        Emit("instance.props", instanceProperties.Length.ToString(CultureInfo.InvariantCulture));
        for (int index = 0; index < instanceProperties.Length; index++)
        {
            string prefix = "instance.prop." + index.ToString(CultureInfo.InvariantCulture);
            Emit(prefix + ".name", instanceProperties[index].Name());
            Emit(prefix + ".type", checker.TypeToStringForClassChecking(
                checker.GetTypeOfSymbolForClassChecking(instanceProperties[index])));
        }

        Signature[] constructors = checker.GetSignaturesOfType(staticType, SignatureKind.Construct) ?? [];
        Emit("ctors.count", constructors.Length.ToString(CultureInfo.InvariantCulture));
        for (int index = 0; index < constructors.Length; index++)
        {
            string prefix = "ctor." + index.ToString(CultureInfo.InvariantCulture);
            Emit(prefix + ".flags", ((uint)constructors[index].Flags()).ToString(CultureInfo.InvariantCulture));
            Emit(prefix + ".minArgs", constructors[index].MinArgumentCount().ToString(CultureInfo.InvariantCulture));
            Emit(prefix + ".return", checker.TypeToStringForClassChecking(checker.GetReturnTypeOfSignature(constructors[index])));
            Symbol[] parameters = constructors[index].Parameters() ?? [];
            Emit(prefix + ".params", parameters.Length.ToString(CultureInfo.InvariantCulture));
            for (int parameterIndex = 0; parameterIndex < parameters.Length; parameterIndex++)
            {
                string parameterPrefix = prefix + ".param." + parameterIndex.ToString(CultureInfo.InvariantCulture);
                Emit(parameterPrefix + ".name", parameters[parameterIndex].Name());
                Emit(parameterPrefix + ".type", checker.TypeToStringForClassChecking(
                    checker.GetTypeOfParameter(parameters[parameterIndex])));
            }
        }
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
            parent is null ? diagnostic.RelatedInformation()?.Length.ToString(CultureInfo.InvariantCulture) ?? "0" : "-");
    }

    private static string B64(string value) => Convert.ToBase64String(Encoding.UTF8.GetBytes(value));

    private static int VerifyUnsupportedBoundaries()
    {
        int count = 0;
        ExpectUnsupported("decorators", "@dec class C {}", (checker, _, node) => checker.CheckClassDeclaration(node));
        count++;
        ExpectUnsupported("method decorator", "class C { @dec m(): void {} }", (checker, _, node) => checker.CheckClassDeclaration(node));
        count++;
        ExpectUnsupported("constructor this expression", "class C { x: string; constructor() { this.x = \"a\"; } }", (checker, _, node) => checker.CheckClassDeclaration(node));
        count++;
        ExpectUnsupported("method body throw statement", "class C { m(): void { throw 1; } }", (checker, _, node) => checker.CheckClassDeclaration(node));
        count++;
        ExpectUnsupported("generator method", "class C { *m(): Iterable<number> { yield 1; } }", (checker, _, node) => checker.CheckClassDeclaration(node));
        count++;
        ExpectUnsupported("computed property type", "declare const k: string; class C { [k]: string; }", (checker, _, node) => checker.CheckClassDeclaration(node));
        count++;
        ExpectUnsupported("class type constraint", "class C<T extends string> {}", (checker, _, node) => checker.CheckClassDeclaration(node));
        count++;
        ExpectUnsupported("static block inference", "class C { x; static { this.x = 1; } }", (checker, _, node) => checker.CheckClassDeclaration(node), noImplicitAny: true);
        count++;
        ExpectUnsupported("merged class declaration", "class C {} interface C {}", (checker, _, node) => checker.CheckClassDeclaration(node));
        count++;
        ExpectUnsupported("mixin base constructor", "class Base { x: string; } function mixin<T extends new (...args: any[]) => Base>(BaseClass: T) { class C extends BaseClass {} }", (checker, file, _) => checker.CheckClassDeclaration(FindNode(file, Kind.ClassDeclaration, 1)));
        count++;
        ExpectUnsupported("constructor branch flow", "class C { x: string; constructor(b: boolean) { if (b) { this.x = \"ok\"; } } }", (checker, _, node) => checker.CheckClassLikeDeclaration(node), strictNullChecks: true, strictPropertyInitialization: true);
        count++;
        ExpectUnsupported("constructor parameter binding pattern", "class C { constructor(public {x}: {x: number}) {} }", (checker, _, node) => checker.CheckClassDeclaration(node));
        count++;
        ExpectUnsupported("class variance annotation", "class C<in out T> {}", (checker, _, node) => checker.CheckClassDeclaration(node));
        count++;
        ExpectUnsupported("function-typed property annotation", "class C { f: (x: string) => number; }", (checker, _, node) => checker.CheckClassDeclaration(node));
        count++;
        ExpectUnsupported("class JSDoc", "/** @deprecated */ class C {}", (checker, _, node) => checker.CheckClassDeclaration(node));
        count++;
        ExpectUnsupported("property JSDoc", "class C { /** doc */ x: string; }", (checker, _, node) => checker.CheckClassDeclaration(node));
        count++;
        return count;
    }

    private static int VerifyClassTypeAndMemberIdentity()
    {
        const string source = "class Box<T> { value: T; } class A { x: string; static sx: number; } class B extends A { y: boolean; static sy: string; } class C { a: Box<string>; b: Box<string>; }";
        SourceFile file = FindBoundFile(source);
        Case config = new("identity", source, "class", (short)Kind.ClassDeclaration);
        Checker checker = CreateChecker(config, file);
        Node boxNode = FindNode(file, Kind.ClassDeclaration, 0);
        Node aNode = FindNode(file, Kind.ClassDeclaration, 1);
        Node bNode = FindNode(file, Kind.ClassDeclaration, 2);
        Node cNode = FindNode(file, Kind.ClassDeclaration, 3);
        checker.CheckClassDeclaration(boxNode);
        checker.CheckClassDeclaration(aNode);
        checker.CheckClassDeclaration(bNode);
        checker.CheckClassDeclaration(cNode);

        Symbol boxSymbol = RequireSymbol(boxNode, "box");
        Symbol aSymbol = RequireSymbol(aNode, "A");
        Symbol bSymbol = RequireSymbol(bNode, "B");
        CheckerType boxDeclared = checker.GetDeclaredTypeOfClass(boxSymbol);
        CheckerType aDeclared = checker.GetDeclaredTypeOfClass(aSymbol);
        CheckerType bDeclared = checker.GetDeclaredTypeOfClass(bSymbol);
        if (!ReferenceEquals(boxDeclared, checker.GetDeclaredTypeOfClass(boxSymbol)) ||
            !ReferenceEquals(boxDeclared, checker.GetDeclaredTypeOfSymbol(boxSymbol)) ||
            (boxDeclared.ObjectFlags() & (ObjectFlags.Class | ObjectFlags.Reference)) !=
                (ObjectFlags.Class | ObjectFlags.Reference) ||
            boxDeclared.AsInterfaceType()!.LocalTypeParameters()?.Length != 1 ||
            !ReferenceEquals(boxDeclared.AsInterfaceType()!.ThisTypeData?.AsTypeParameter().Constraint, boxDeclared))
        {
            throw new InvalidDataException("Class declared-type identity or this-type constraint diverged.");
        }

        CheckerType[] bases = checker.GetBaseTypesForClassChecking(bDeclared) ?? [];
        if (bases.Length != 1 || !ReferenceEquals(bases[0].AsTypeReference()!.Target(), aDeclared))
        {
            throw new InvalidDataException("Derived class base-type identity diverged.");
        }

        Symbol inheritedInstance = checker.GetPropertyOfType(bDeclared, "x")
            ?? throw new InvalidDataException("Derived class did not inherit x.");
        Symbol baseInstance = checker.GetPropertyOfType(aDeclared, "x")
            ?? throw new InvalidDataException("Base class did not declare x.");
        if (!ReferenceEquals(inheritedInstance, baseInstance))
        {
            throw new InvalidDataException("Inherited instance member identity diverged.");
        }

        CheckerType aStatic = checker.GetTypeOfClass(aSymbol);
        CheckerType bStatic = checker.GetTypeOfClass(bSymbol);
        checker.EnsureClassStaticTypeMembers(aStatic);
        checker.EnsureClassStaticTypeMembers(bStatic);
        Symbol inheritedStatic = checker.GetPropertyOfObjectType(bStatic, "sx")
            ?? throw new InvalidDataException("Derived static side did not inherit sx.");
        Symbol baseStatic = checker.GetPropertyOfObjectType(aStatic, "sx")
            ?? throw new InvalidDataException("Base static side did not declare sx.");
        if (!ReferenceEquals(inheritedStatic, baseStatic) ||
            checker.GetPropertyOfObjectType(bDeclared, "sx") is not null ||
            checker.GetPropertyOfObjectType(bStatic, "x") is not null)
        {
            throw new InvalidDataException("Static and instance sides were not kept separate.");
        }

        Symbol cSymbol = RequireSymbol(cNode, "C");
        CheckerType cDeclared = checker.GetDeclaredTypeOfClass(cSymbol);
        CheckerType boxOfA = checker.GetTypeOfSymbol(
            checker.GetPropertyOfType(cDeclared, "a") ?? throw new InvalidDataException("Missing C.a."));
        CheckerType boxOfB = checker.GetTypeOfSymbol(
            checker.GetPropertyOfType(cDeclared, "b") ?? throw new InvalidDataException("Missing C.b."));
        if (!ReferenceEquals(boxOfA, boxOfB) ||
            boxOfA.Kind() != TypeKind.TypeReference ||
            !ReferenceEquals(boxOfA.AsTypeReference()!.Target(), boxDeclared) ||
            boxOfA.AsTypeReference()!.ResolvedTypeArguments is not { Length: 1 } args ||
            !ReferenceEquals(args[0], checker.StringType))
        {
            throw new InvalidDataException("Generic class reference cache or target identity diverged.");
        }

        CheckerType valueType = checker.GetTypeOfSymbol(
            checker.GetPropertyOfType(boxOfA, "value") ?? throw new InvalidDataException("Missing Box.value."));
        if (!ReferenceEquals(valueType, checker.StringType))
        {
            throw new InvalidDataException("Instantiated generic class member type diverged.");
        }

        CheckerType boxStatic = checker.GetTypeOfClass(boxSymbol);
        checker.EnsureClassStaticTypeMembers(boxStatic);
        Signature[] constructors = checker.GetSignaturesOfType(boxStatic, SignatureKind.Construct) ?? [];
        if (constructors.Length != 1 ||
            (constructors[0].Flags() & SignatureFlags.Construct) == 0 ||
            constructors[0].MinArgumentCount() != 0 ||
            !ReferenceEquals(checker.GetReturnTypeOfSignature(constructors[0]), boxDeclared))
        {
            throw new InvalidDataException("Default class construct signature diverged.");
        }

        return 7;
    }

    private static int VerifyUniqueSymbolRegistration()
    {
        const string source = "class C { static readonly first: unique symbol; static readonly second: unique symbol; readonly invalid: unique symbol; }";
        SourceFile file = ParseAndBind(source);
        Case config = new("unique-identity", source, "class", (short)Kind.ClassDeclaration);
        Checker checker = CreateChecker(config, file);
        Node classNode = FindNode(file, Kind.ClassDeclaration, 0);
        checker.CheckClassDeclaration(classNode);

        Node[] members = NodeAccessors.Members(classNode) ?? [];
        if (members.Length != 3)
        {
            throw new InvalidDataException("Unique-symbol class fixture must contain three properties.");
        }

        Symbol firstSymbol = RequireSymbol(members[0], "first");
        Symbol secondSymbol = RequireSymbol(members[1], "second");
        Symbol invalidSymbol = RequireSymbol(members[2], "invalid");
        CheckerType first = checker.GetTypeOfSymbolForClassChecking(firstSymbol);
        uint countAfterFirst = checker.TypeCount;
        CheckerType repeated = checker.GetTypeOfSymbolForClassChecking(firstSymbol);
        CheckerType second = checker.GetTypeOfSymbolForClassChecking(secondSymbol);
        CheckerType invalid = checker.GetTypeOfSymbolForClassChecking(invalidSymbol);

        static bool HasUniqueSymbolEncoding(CheckerType type, Symbol symbol)
        {
            if ((type.Flags() & TypeFlags.UniqueESSymbol) == 0 ||
                !ReferenceEquals(type.Symbol(), symbol))
            {
                return false;
            }

            string expectedName = AstApi.InternalSymbolNamePrefix + "@" + symbol.Name() + "@" +
                ((ulong)AstApi.GetSymbolId(symbol)).ToString(CultureInfo.InvariantCulture);
            return string.Equals(
                type.AsUniqueESSymbolType().Name(),
                expectedName,
                StringComparison.Ordinal);
        }

        if (!ReferenceEquals(first, repeated) ||
            checker.TypeCount != countAfterFirst ||
            ReferenceEquals(first, second) ||
            !ReferenceEquals(second, checker.GetTypeOfSymbolForClassChecking(secondSymbol)) ||
            !HasUniqueSymbolEncoding(first, firstSymbol) ||
            !HasUniqueSymbolEncoding(second, secondSymbol))
        {
            throw new InvalidDataException(
                "Valid static readonly unique-symbol properties did not preserve cache or symbol identity.");
        }

        if (!ReferenceEquals(invalid, checker.ESSymbolType) ||
            (invalid.Flags() & TypeFlags.UniqueESSymbol) != 0)
        {
            throw new InvalidDataException(
                "Invalid unique-symbol property did not use the shared symbol type.");
        }

        return 5;
    }

    private static SourceFile FindBoundFile(string source) => ParseAndBind(source);

    private static Symbol RequireSymbol(Node node, string name)
    {
        return Binder.GetSymbol(node)
            ?? throw new InvalidOperationException("Missing symbol for " + name);
    }

    private static void ExpectUnsupported(
        string name,
        string source,
        Action<Checker, SourceFile, Node> action,
        bool noImplicitAny = false,
        bool strictNullChecks = false,
        bool strictPropertyInitialization = false)
    {
        SourceFile file = ParseAndBind(source);
        Case config = new(
            name,
            source,
            "class",
            (short)Kind.ClassDeclaration,
            StrictNullChecks: strictNullChecks,
            StrictPropertyInitialization: strictPropertyInitialization,
            NoImplicitAny: noImplicitAny);
        Checker checker = CreateChecker(config, file);
        Node node = FindNode(file, Kind.ClassDeclaration, 0);
        try
        {
            action(checker, file, node);
        }
        catch (NotSupportedException)
        {
            return;
        }

        throw new InvalidDataException(name + " did not fail explicitly as NotSupportedException.");
    }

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
            if (File.Exists(Path.Combine(fullPath, "checker", "checker.go")) &&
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
            "tscs-checkclass-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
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
            string virtualPath = Path.Combine(upstreamInternal, "checker", "zz_tscs_checkclass_oracle.go")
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
        "module github.com/microsoft/TypeScript/tsc/checkclassoracle\n\n" +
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
            if err := checker.RunTSCSCheckClassOracle(os.Stdin, os.Stdout); err != nil {
                _, _ = os.Stderr.WriteString(err.Error() + "\n")
                os.Exit(2)
            }
        }
        """;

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

        using Process process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Failed to start " + fileName);
        Task<string> errorTask = process.StandardError.ReadToEndAsync();
        Task<string> outputTask = process.StandardOutput.ReadToEndAsync();
        try
        {
            await process.StandardInput.WriteAsync(standardInput);
            process.StandardInput.Close();
        }
        catch (IOException)
        {
            // The child may fail before consuming all input; its exit code and stderr are reported below.
        }
        await process.WaitForExitAsync();
        string error = await errorTask;
        string output = await outputTask;
        if (process.ExitCode != 0)
        {
            throw new InvalidDataException(
                $"Go oracle exited with code {process.ExitCode.ToString(CultureInfo.InvariantCulture)}:\n{error}\n{output}");
        }

        return output;
    }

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

            if (expectedLine == actualLine)
            {
                continue;
            }

            throw new InvalidDataException(
                $"Differential mismatch in case '{currentCase ?? "<unknown>"}' at line {index.ToString(CultureInfo.InvariantCulture)}.\n" +
                "C#: " + (expectedLine ?? "<missing>") + "\n" +
                "Go: " + (actualLine ?? "<missing>"));
        }
    }
}
