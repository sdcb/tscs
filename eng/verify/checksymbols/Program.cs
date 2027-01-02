// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go,
// types.go, parser/parser.go, binder/binder.go, and ast/parseoptions.go.
// Apache-2.0 modifications: offline differential verifier for the TypeScriptCS
// Checker/Symbols slice using real parsed and bound source files, mapped-symbol
// dispatch checks, plus a temporary read-only-upstream Go overlay.

using System.Diagnostics;
using System.Globalization;
using System.Text;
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

namespace CheckSymbolsVerifier;

internal static class Program
{
    private enum NodeSelector
    {
        Variable,
        Parameter,
        Property,
        PropertySignature,
        Catch,
        Interface,
        Function,
        Class,
        LastVariable,
        LastInterface,
        Enum,
        Module,
        LastClass,
    }

    private enum ShapeKind
    {
        Function,
        Interface,
        Enum,
        Module,
        AmbientModule,
        ShorthandModule,
        Class,
    }

    private readonly record struct Fixture(string Key, string Source, NodeSelector Selector);

    private readonly record struct ShapeFixture(
        string Key,
        string Source,
        NodeSelector Selector,
        ShapeKind Kind);

    private readonly record struct GlobalExpectation(
        string Name,
        string[] Exports,
        bool ResolveType);

    private readonly record struct MultiFileShapeFixture(
        string Key,
        string[] Sources,
        GlobalExpectation[] Globals);

    private readonly record struct CheckerConfig(
        string Suffix,
        bool StrictNullChecks,
        bool ExactOptionalPropertyTypes,
        bool UseUnknownInCatchVariables);

    private static async Task<int> Main(string[] args)
    {
        try
        {
            Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            string upstreamInternal = ResolveUpstreamInternal(args);
            List<string> expected = BuildExpected();
            List<string> actual = await RunGoOracleAsync(upstreamInternal);
            Compare(expected, actual);
            int explicitFailures = VerifyUnsupportedFailures();
            int aliasValueChecks = VerifyAliasValueSymbols();
            int linkChecks = VerifyNonMissingType();
            int namedTypeChecks = VerifyNamedTypeResolution();
            int genericArgumentChecks = VerifyGenericInterfaceTypeArguments();
            int functionInterfaceChecks = VerifyFunctionAndInterfaceResolution();
            int moduleEnumChecks = VerifyModuleAndEnumResolution();
            int classInterfaceChecks = VerifyClassAndInterfaceDeclarations();
            int classValueChecks = VerifyClassValueSymbolResolution();
            int mappedChecks = VerifyMappedSymbolResolution();

            Console.WriteLine(
                $"PASS checker symbols: {expected.Count.ToString(CultureInfo.InvariantCulture)} " +
                "Go differential observations cover real parsed/bound variables, parameters, properties, " +
                "catch variables, explicit annotations, optionality, widening, and link caches; " +
                $"{explicitFailures.ToString(CultureInfo.InvariantCulture)} unsupported paths failed explicitly; " +
                $"{linkChecks.ToString(CultureInfo.InvariantCulture)} non-missing link checks and " +
                $"{namedTypeChecks.ToString(CultureInfo.InvariantCulture)} named-type/diagnostic checks and " +
                $"{genericArgumentChecks.ToString(CultureInfo.InvariantCulture)} generic interface argument checks and " +
                $"{functionInterfaceChecks.ToString(CultureInfo.InvariantCulture)} function/interface checks and " +
                $"{moduleEnumChecks.ToString(CultureInfo.InvariantCulture)} module/enum checks and " +
                $"{classInterfaceChecks.ToString(CultureInfo.InvariantCulture)} class/interface declaration checks and " +
                $"{classValueChecks.ToString(CultureInfo.InvariantCulture)} class value-symbol checks and " +
                $"{mappedChecks.ToString(CultureInfo.InvariantCulture)} mapped symbol checks and " +
                $"{aliasValueChecks.ToString(CultureInfo.InvariantCulture)} alias value-type checks passed.");
            return 0;
        }
        catch (Exception exception) when (
            exception is ArgumentException
                or InvalidDataException
                or IOException
                or InvalidOperationException
                or NotSupportedException
                or UnauthorizedAccessException)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static List<Fixture> Fixtures() =>
    [
        new("variable.string", "let x: string;", NodeSelector.Variable),
        new("variable.number", "let x: number;", NodeSelector.Variable),
        new("variable.boolean", "let x: boolean;", NodeSelector.Variable),
        new("variable.any", "let x: any;", NodeSelector.Variable),
        new("variable.unknown", "let x: unknown;", NodeSelector.Variable),
        new("variable.never", "let x: never;", NodeSelector.Variable),
        new("variable.void", "let x: void;", NodeSelector.Variable),
        new("variable.null", "let x: null;", NodeSelector.Variable),
        new("variable.undefined", "let x: undefined;", NodeSelector.Variable),
        new("variable.bigint", "let x: bigint;", NodeSelector.Variable),
        new("variable.symbol", "let x: symbol;", NodeSelector.Variable),
        new("variable.object", "let x: object;", NodeSelector.Variable),
        new("variable.literalString", "let x: \"hello\";", NodeSelector.Variable),
        new("variable.literalNumber", "let x: 42;", NodeSelector.Variable),
        new("variable.negativeNumber", "let x: -42;", NodeSelector.Variable),
        new("variable.literalBoolean", "let x: true;", NodeSelector.Variable),
        new("variable.union", "let x: string | number | false;", NodeSelector.Variable),
        new("variable.unionNamedAlias", "type A = string; let v: A | number;", NodeSelector.Variable),
        new("variable.unionNamedInterface", "interface I {} let v: I | null;", NodeSelector.Variable),
        new("variable.intersection", "let x: string & \"a\";", NodeSelector.Variable),
        new("variable.parenthesized", "let x: (string | number);", NodeSelector.Variable),
        new("variable.initializerAnnotated", "let x: number = \"ignored\";", NodeSelector.Variable),
        new("variable.constAnnotated", "const x: string = 42;", NodeSelector.Variable),
        new("variable.unannotated", "let x;", NodeSelector.Variable),
        new("parameter.string", "function f(x: string) {}", NodeSelector.Parameter),
        new("parameter.optionalNumber", "function f(x?: number) {}", NodeSelector.Parameter),
        new("parameter.unionOptional", "function f(x?: string | null) {}", NodeSelector.Parameter),
        new("parameter.symbol", "function f(x: symbol) {}", NodeSelector.Parameter),
        new("parameter.functionExpression", "const f = function (x: string): number { return 1; };", NodeSelector.Parameter),
        new("parameter.arrowExplicit", "const f = (x: string): number => 1;", NodeSelector.Parameter),
        new("parameter.objectMethod", "const o = { m(x: string): number { return 1; } };", NodeSelector.Parameter),
        new("property.signatureString", "interface I { x: string; }", NodeSelector.PropertySignature),
        new("property.signatureOptional", "interface I { x?: string; }", NodeSelector.PropertySignature),
        new("property.signatureOptionalLiteral", "interface I { x?: \"a\" | 1; }", NodeSelector.PropertySignature),
        new("property.classString", "class C { x: string; }", NodeSelector.Property),
        new("property.classOptional", "class C { x?: string; }", NodeSelector.Property),
        new("property.classReadonlyOptional", "class C { readonly x?: number; }", NodeSelector.Property),
        new("property.classSymbol", "class C { x: symbol; }", NodeSelector.Property),
        new("catch.any", "try {} catch (e: any) {}", NodeSelector.Catch),
        new("catch.unknown", "try {} catch (e: unknown) {}", NodeSelector.Catch),
        new("catch.disallowedString", "try {} catch (e: string) {}", NodeSelector.Catch),
        new("catch.unannotated", "try {} catch (e) {}", NodeSelector.Catch),
        new("symbol.interfaceOnly", "interface I {}", NodeSelector.Interface),
        new("alias.primitive", "type A = string; let v: A;", NodeSelector.Variable),
        new("alias.forward", "type A = B; type B = string; let v: A;", NodeSelector.Variable),
        new("alias.forwardChain", "type A = B; type B = C; type C = number; let v: A;", NodeSelector.Variable),
        new("alias.generic", "type Id<T> = T; let v: Id<string>;", NodeSelector.Variable),
        new("alias.genericNumber", "type Id<T> = T; let v: Id<number>;", NodeSelector.Variable),
        new("alias.genericDefault", "type Box<T = string> = T; let v: Box;", NodeSelector.Variable),
        new("alias.exported", "export type A = string; let v: A;", NodeSelector.Variable),
        new("alias.blockLocal", "function f() { type A = number; let v: A; }", NodeSelector.Variable),
        new("alias.circular", "type A = A; let v: A;", NodeSelector.Variable),
        new("alias.mutualCircular", "type A = B; type B = A; let v: A;", NodeSelector.Variable),
        new("alias.unionMetadata", "type A = string | number; let x: A;", NodeSelector.Variable),
        new("alias.nested", "type Id<T> = T; type A = Id<string>; let x: A;", NodeSelector.Variable),
        new("alias.nestedUnion", "type Inner<T> = T | number; type Outer<T> = Inner<T>; let x: Outer<string>;", NodeSelector.Variable),
        new("alias.nestedNonGenericHost", "type Inner<T> = T | number; type A = Inner<string>; let x: A;", NodeSelector.Variable),
        new("alias.nestedReordered", "type Pair<A, B> = A | B; type Swap<A, B> = Pair<B, A>; let x: Swap<string, number>;", NodeSelector.Variable),
        new("alias.nestedParenthesized", "type Inner<T> = T | number; type Outer<T> = (Inner<T>); let x: Outer<boolean>;", NodeSelector.Variable),
        new("alias.nestedLocal", "type Inner<T> = T | number; function f() { type Local<T> = Inner<T>; let x: Local<string>; }", NodeSelector.Variable),
        new("alias.nestedLocalPriority", "function f() { type Inner<T> = T | number; type Outer<T> = Inner<T>; let x: Outer<string>; }", NodeSelector.Variable),
        new("alias.nestedImported", "namespace N { export type Id<T> = T | number; } import Alias = N.Id; let x: Alias<string>;", NodeSelector.Variable),
        new("interface.basic", "interface I { x: string; } let v: I;", NodeSelector.Variable),
        new("interface.generic", "interface Box<T> { value: T; } let v: Box<string>;", NodeSelector.Variable),
        new("interface.genericNumber", "interface Box<T> { value: T; } let v: Box<number>;", NodeSelector.Variable),
        new("interface.genericMissing", "interface Box<T> { value: T; } let v: Box;", NodeSelector.Variable),
        new("interface.genericTooMany", "interface Box<T> { value: T; } let v: Box<string, number>;", NodeSelector.Variable),
        new("interface.genericRequiredMissing", "interface Pair<T, U> { first: T; second: U; } let v: Pair<string>;", NodeSelector.Variable),
        new("interface.genericOptionalMissing", "interface Pair<T, U = T> { first: T; second: U; } let v: Pair;", NodeSelector.Variable),
        new("interface.genericOptionalTooMany", "interface Pair<T, U = T> { first: T; second: U; } let v: Pair<string, number, boolean>;", NodeSelector.Variable),
        new("interface.genericDefault", "interface Box<T = string> { value: T; } let v: Box;", NodeSelector.Variable),
        new("interface.genericDefaultPartial", "interface Pair<T, U = T> { first: T; second: U; } let v: Pair<number>;", NodeSelector.Variable),
        new("interface.exported", "export interface I {} let v: I;", NodeSelector.Variable),
        new("interface.notGenericArgs", "interface I {} let v: I<string>;", NodeSelector.Variable),
        new("named.missing", "let v: Missing;", NodeSelector.Variable),
        new("typeof.primitive", "let x: string; let y: typeof x;", NodeSelector.LastVariable),
        new("typeof.literal", "let x: \"a\"; let y: typeof x;", NodeSelector.LastVariable),
        new("typeof.union", "let x: number | string; let y: typeof x;", NodeSelector.LastVariable),
        new("typeof.missing", "let y: typeof Missing;", NodeSelector.Variable),
        new("typeof.viaAlias", "let x: string; type A = typeof x; let y: A;", NodeSelector.LastVariable),
        new("typeof.exported", "export let x: string; let y: typeof x;", NodeSelector.LastVariable),
        new("typeof.local", "function f() { let x: number; let y: typeof x; }", NodeSelector.LastVariable),
        new("typeof.selfCircular", "let x: typeof x;", NodeSelector.Variable),
        new("class.reference", "class C {} let v: C;", NodeSelector.Variable),
        new("class.generic", "class Box<T> {} let v: Box<string>;", NodeSelector.Variable),
        new("class.notGenericArgs", "class C {} let v: C<string>;", NodeSelector.Variable),
        new("class.extends", "class B {} class D extends B {} let v: D;", NodeSelector.Variable),
        new("class.outerTypeParameter", "function f<T>() { class Inner {} let v: Inner; }", NodeSelector.LastVariable),
        new("interface.heritageBasic", "interface B { x: string; } interface D extends B { y: number; } let v: D;", NodeSelector.Variable),
        new("interface.heritageThis", "interface B { clone(): this; } interface D extends B {} let v: D;", NodeSelector.Variable),
        new("interface.heritageMultiple", "interface A {} interface B {} interface D extends A, B {} let v: D;", NodeSelector.Variable),
        new("interface.genericHeritage", "interface A<T> { x: T; } interface B extends A<string> {} let v: B;", NodeSelector.Variable),
        new("interface.heritageQualified", "namespace N { export interface B {} } interface D extends N.B {} let v: D;", NodeSelector.Variable),
        new("named.qualifiedMissing", "let x: Missing.Inner;", NodeSelector.Variable),
    ];

    private static List<CheckerConfig> Configs() =>
    [
        new("strict", StrictNullChecks: true, ExactOptionalPropertyTypes: false, UseUnknownInCatchVariables: false),
        new("strictExactUnknown", StrictNullChecks: true, ExactOptionalPropertyTypes: true, UseUnknownInCatchVariables: true),
        new("loose", StrictNullChecks: false, ExactOptionalPropertyTypes: false, UseUnknownInCatchVariables: false),
    ];

    private static List<ShapeFixture> ShapeFixtures() =>
    [
        new(
            "shape.function.annotated",
            "function add(a: string, b?: number): boolean { return true; }",
            NodeSelector.Function,
            ShapeKind.Function),
        new(
            "shape.function.overloads",
            "function p(x: string): number; function p(x: number): string; function p(x: string | number): any { return x; }",
            NodeSelector.Function,
            ShapeKind.Function),
        new(
            "shape.function.aliasTypes",
            "type S = string; function g(x: S): S { return x; }",
            NodeSelector.Function,
            ShapeKind.Function),
        new(
            "shape.function.selfTypeQuery",
            "function selfRef(): typeof selfRef { return selfRef; }",
            NodeSelector.Function,
            ShapeKind.Function),
        new(
            "shape.function.missingTypes",
            "function bad(a: Missing, b?: AlsoMissing): void {}",
            NodeSelector.Function,
            ShapeKind.Function),
        new(
            "shape.interface.basic",
            "interface I { value: string; tag?: string; method(a: number, b?: boolean): string; }",
            NodeSelector.Interface,
            ShapeKind.Interface),
        new(
            "shape.interface.callable",
            "interface C { (x: string): number; }",
            NodeSelector.Interface,
            ShapeKind.Interface),
        new(
            "shape.interface.overloadedMethod",
            "interface O { m(x: string): number; m(x: number): string; }",
            NodeSelector.Interface,
            ShapeKind.Interface),
        new(
            "shape.interface.memberTypeReference",
            "interface A { x: string; } interface B { a: A; }",
            NodeSelector.LastInterface,
            ShapeKind.Interface),
        new(
            "shape.enum.numeric",
            "enum E { A, B = 5, C }",
            NodeSelector.Enum,
            ShapeKind.Enum),
        new(
            "shape.enum.string",
            "enum S { A = \"a\", B = \"b\" }",
            NodeSelector.Enum,
            ShapeKind.Enum),
        new(
            "shape.enum.mixed",
            "enum X { A = 1, B = \"b\" }",
            NodeSelector.Enum,
            ShapeKind.Enum),
        new(
            "shape.enum.mergedNamespace",
            "enum M { A } namespace M { export const z: string; }",
            NodeSelector.Enum,
            ShapeKind.Enum),
        new(
            "shape.module.namespace",
            "namespace N { export const v: number; export enum E { A, B = 2 } export function f(x: string): number { return 1; } export namespace Inner { export const z: string; } }",
            NodeSelector.Module,
            ShapeKind.Module),
        new(
            "shape.module.ambient",
            "declare module \"ambient\" { export const x: number; export enum E { A } }",
            NodeSelector.Module,
            ShapeKind.AmbientModule),
        new(
            "shape.module.shorthand",
            "declare module \"shorthand\"",
            NodeSelector.Module,
            ShapeKind.ShorthandModule),
        new(
            "shape.function.namespaceMerge",
            "function f(x: string): number { return 1; } namespace f { export const z: string; }",
            NodeSelector.Function,
            ShapeKind.Module),
        new(
            "shape.class.value",
            "class C { static x: number; constructor(a: string); m(): void {} }",
            NodeSelector.Class,
            ShapeKind.Class),
        new(
            "shape.class.derived",
            "class Base { static baseProp: string; constructor(input: number); } class Derived extends Base { static ownProp: number; constructor(input: number, extra: string); }",
            NodeSelector.LastClass,
            ShapeKind.Class),
        new(
            "shape.class.generic",
            "class GenericBox<T> { static tag: string; }",
            NodeSelector.Class,
            ShapeKind.Class),
        new(
            "shape.class.staticMethod",
            "class S { static m(x: string): number { return 1; } }",
            NodeSelector.Class,
            ShapeKind.Class),
    ];

    private static List<MultiFileShapeFixture> MultiFileShapeFixtures() =>
    [
        new(
            "multifile.merge",
            [
                "enum E { A = 1 } namespace N { export const x: string; } enum M { A }",
                "enum E { B = 2 } namespace N { export const y: number; } namespace M { export const z: string; }",
            ],
            [
                new("E", ["A", "B"], ResolveType: false),
                new("N", ["x", "y"], ResolveType: false),
                new("M", ["A", "z"], ResolveType: false),
            ]),
        new(
            "multifile.singleMemberMerge",
            [
                "namespace S { export const x: string; } enum T { A = 1 }",
                "namespace S {} enum T {}",
            ],
            [
                new("S", ["x"], ResolveType: true),
                new("T", ["A"], ResolveType: true),
            ]),
    ];

    private static List<string> BuildExpected()
    {
        var lines = new List<string>();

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
            Symbol? symbol = type.Symbol();
            Emit(prefix + ".symbolNull", symbol is null);
            if (symbol is not null)
            {
                Emit(prefix + ".symbolName", symbol.Name());
                Emit(prefix + ".symbolFlags", (uint)symbol.Flags());
                Emit(prefix + ".symbolCheckFlags", (uint)symbol.CheckFlags());
            }

            switch (type.Kind())
            {
                case TypeKind.Intrinsic:
                    Emit(prefix + ".name", type.AsIntrinsicType().IntrinsicName());
                    break;
                case TypeKind.Literal:
                    Emit(prefix + ".value", type.AsLiteralType().ToString());
                    break;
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

            TypeAlias? typeAlias = type.Alias();
            Emit(prefix + ".aliasSymbolNull", typeAlias?.Symbol() is null);
            if (typeAlias?.Symbol() is { } aliasSymbol)
            {
                Emit(prefix + ".aliasSymbolName", aliasSymbol.Name());
                Emit(prefix + ".aliasSymbolFlags", (uint)aliasSymbol.Flags());
                CheckerType[]? aliasTypeArguments = typeAlias.TypeArguments();
                Emit(prefix + ".aliasTypeArgsNull", aliasTypeArguments is null);
                Emit(prefix + ".aliasTypeArgCount", aliasTypeArguments?.Length ?? 0);
                if (aliasTypeArguments is not null)
                {
                    for (int index = 0; index < aliasTypeArguments.Length; index++)
                    {
                        Emit(
                            prefix + $".aliasTypeArg.{index}.id",
                            (uint)aliasTypeArguments[index].Id());
                    }
                }
            }

            if (type.Kind() is TypeKind.Interface or TypeKind.TypeReference)
            {
                TypeReference reference = type.AsTypeReference()!;
                Emit(prefix + ".targetNull", reference.TargetData is null);
                if (reference.TargetData is not null)
                {
                    Emit(prefix + ".targetId", (uint)reference.TargetData.Id());
                }

                Emit(prefix + ".typeArgsNull", reference.ResolvedTypeArguments is null);
                CheckerType[] typeArguments = reference.ResolvedTypeArguments ?? [];
                Emit(prefix + ".typeArgCount", typeArguments.Length);
                for (int index = 0; index < typeArguments.Length; index++)
                {
                    Emit(prefix + $".typeArg.{index}.id", (uint)typeArguments[index].Id());
                }

                if (type.Kind() == TypeKind.Interface)
                {
                    InterfaceType interfaceType = type.AsInterfaceType()!;
                    Emit(prefix + ".thisNull", interfaceType.ThisType() is null);
                    Emit(prefix + ".allTypeParamCount", interfaceType.AllTypeParameters?.Length ?? 0);
                    Emit(prefix + ".outerTypeParamCount", interfaceType.OuterTypeParameterCount);
                    Emit(prefix + ".localTypeParamCount", interfaceType.LocalTypeParameters()?.Length ?? 0);
                }
            }
        }

        void EmitSignature(string prefix, Checker checker, Signature signature)
        {
            Emit(prefix + ".id", (uint)signature.Id());
            Emit(prefix + ".flags", (uint)signature.Flags());
            Emit(prefix + ".minArgCount", signature.MinArgumentCount());
            Symbol[] parameters = signature.Parameters() ?? [];
            Emit(prefix + ".paramCount", parameters.Length);
            for (int index = 0; index < parameters.Length; index++)
            {
                Symbol parameter = parameters[index];
                string parameterPrefix = prefix + ".param." + index.ToString(CultureInfo.InvariantCulture);
                Emit(parameterPrefix + ".name", parameter.Name());
                Emit(parameterPrefix + ".flags", (uint)parameter.Flags());
                Emit(parameterPrefix + ".checkFlags", (uint)parameter.CheckFlags());
                EmitType(parameterPrefix + ".type", checker.GetTypeOfParameter(parameter));
            }

            EmitType(prefix + ".return", checker.GetReturnTypeOfSignature(signature));
        }

        void EmitDiagnostics(string prefix, Checker checker, SourceFile file)
        {
            Diagnostic[] diagnostics = checker.GetDiagnosticsForFile(file) ?? [];
            Emit(prefix + ".count", diagnostics.Length);
            for (int index = 0; index < diagnostics.Length; index++)
            {
                Diagnostic diagnostic = diagnostics[index];
                string item = prefix + $".{index}";
                Emit(item + ".code", diagnostic.Code());
                Emit(item + ".category", (int)diagnostic.Category());
                Emit(item + ".pos", diagnostic.Pos());
                Emit(item + ".end", diagnostic.End());
                Emit(item + ".key", diagnostic.MessageKey().ToString());
                Emit(item + ".text", diagnostic.ToString());
            }
        }

        void EmitValueObjectShape(
            string prefix,
            Checker checker,
            Symbol symbol,
            bool includeDeclaredEnum,
            SourceFile[] files)
        {
            if (includeDeclaredEnum)
            {
                CheckerType declared = checker.GetDeclaredTypeOfSymbol(symbol);
                EmitType(prefix + ".declaredType", declared);
                Emit(prefix + ".declaredTypeCount", checker.TypeCount);
            }

            CheckerType valueType = checker.GetTypeOfSymbol(symbol);
            Emit(prefix + ".getType.typeCount", checker.TypeCount);
            Symbol[]? properties = checker.GetPropertiesOfType(valueType);
            EmitType(prefix + ".type", valueType);
            Emit(prefix + ".propertiesNull", properties is null);
            Emit(prefix + ".propertyCount", properties?.Length ?? 0);
            if (properties is not null)
            {
                for (int index = 0; index < properties.Length; index++)
                {
                    Symbol property = properties[index];
                    string propertyPrefix =
                        prefix + ".property." + index.ToString(CultureInfo.InvariantCulture);
                    Emit(propertyPrefix + ".name", property.Name());
                    Emit(propertyPrefix + ".flags", (uint)property.Flags());
                    Emit(propertyPrefix + ".checkFlags", (uint)property.CheckFlags());
                    CheckerType propertyType = checker.GetTypeOfSymbol(property);
                    if ((property.Flags() & (SymbolFlags.Enum | SymbolFlags.ValueModule)) != 0)
                    {
                        _ = checker.GetPropertiesOfType(propertyType);
                    }
                    if ((property.Flags() & (SymbolFlags.Function | SymbolFlags.Method)) != 0)
                    {
                        Signature[]? memberSignatures =
                            checker.GetSignaturesOfType(propertyType, SignatureKind.Call);
                        EmitType(propertyPrefix + ".type", propertyType);
                        Emit(propertyPrefix + ".signaturesNull", memberSignatures is null);
                        Emit(propertyPrefix + ".signatureCount", memberSignatures?.Length ?? 0);
                        if (memberSignatures is not null)
                        {
                            for (int signatureIndex = 0; signatureIndex < memberSignatures.Length; signatureIndex++)
                            {
                                EmitSignature(
                                    propertyPrefix + ".signature." +
                                        signatureIndex.ToString(CultureInfo.InvariantCulture),
                                    checker,
                                    memberSignatures[signatureIndex]);
                            }
                        }
                    }
                    else
                    {
                        EmitType(propertyPrefix + ".type", propertyType);
                    }

                    if ((property.Flags() & SymbolFlags.EnumMember) != 0)
                    {
                        EmitType(propertyPrefix + ".declaredType", checker.GetDeclaredTypeOfSymbol(property));
                    }
                }
            }

            IndexInfo[]? indexInfos = checker.GetIndexInfosOfType(valueType);
            Emit(prefix + ".indexInfosNull", indexInfos is null);
            Emit(prefix + ".indexInfoCount", indexInfos?.Length ?? 0);
            if (indexInfos is not null)
            {
                for (int index = 0; index < indexInfos.Length; index++)
                {
                    IndexInfo info = indexInfos[index];
                    string infoPrefix = prefix + ".indexInfo." + index.ToString(CultureInfo.InvariantCulture);
                    Emit(infoPrefix + ".keyTypeId", (uint)info.KeyTypeData!.Id());
                    Emit(infoPrefix + ".keyTypeFlags", (uint)info.KeyTypeData.Flags());
                    Emit(infoPrefix + ".valueTypeId", (uint)info.ValueTypeData!.Id());
                    Emit(infoPrefix + ".valueTypeFlags", (uint)info.ValueTypeData.Flags());
                    Emit(infoPrefix + ".isReadonly", info.IsReadonlyData);
                    Emit(infoPrefix + ".declarationNull", info.DeclarationData is null);
                }
            }

            if ((symbol.Flags() & (SymbolFlags.Function | SymbolFlags.Method)) != 0)
            {
                Signature[]? ownSignatures = checker.GetSignaturesOfType(valueType, SignatureKind.Call);
                Emit(prefix + ".ownSignaturesNull", ownSignatures is null);
                Emit(prefix + ".ownSignatureCount", ownSignatures?.Length ?? 0);
                if (ownSignatures is not null)
                {
                    for (int index = 0; index < ownSignatures.Length; index++)
                    {
                        EmitSignature(
                            prefix + ".ownSignature." + index.ToString(CultureInfo.InvariantCulture),
                            checker,
                            ownSignatures[index]);
                    }
                }
            }

            CheckerType second = checker.GetTypeOfSymbol(symbol);
            Emit(prefix + ".repeat.identity", ReferenceEquals(second, valueType));
            if (properties is { Length: > 0 })
            {
                Symbol? byName = checker.GetPropertyOfType(valueType, properties[0].Name());
                Emit(prefix + ".repeat.propertyIdentity", ReferenceEquals(byName, properties[0]));
            }
            else
            {
                Emit(prefix + ".repeat.propertyIdentity", false);
            }

            Emit(prefix + ".typeCount", checker.TypeCount);
            Emit(prefix + ".signatureCountTotal", checker.SignatureCount);
            for (int fileIndex = 0; fileIndex < files.Length; fileIndex++)
            {
                EmitDiagnostics(
                    prefix + ".diag.file." + fileIndex.ToString(CultureInfo.InvariantCulture),
                    checker,
                    files[fileIndex]);
            }
        }

        void EmitClassValueShape(
            string prefix,
            Checker checker,
            Symbol symbol,
            SourceFile[] files)
        {
            CheckerType declared = checker.GetDeclaredTypeOfSymbol(symbol);
            CheckerType valueType = checker.GetTypeOfSymbol(symbol);
            Symbol[]? properties = checker.GetPropertiesOfType(valueType);
            EmitType(prefix + ".declaredType", declared);
            EmitType(prefix + ".type", valueType);
            Emit(prefix + ".propertiesNull", properties is null);
            Emit(prefix + ".propertyCount", properties?.Length ?? 0);
            if (properties is not null)
            {
                for (int index = 0; index < properties.Length; index++)
                {
                    Symbol property = properties[index];
                    string propertyPrefix =
                        prefix + ".property." + index.ToString(CultureInfo.InvariantCulture);
                    Emit(propertyPrefix + ".name", property.Name());
                    Emit(propertyPrefix + ".flags", (uint)property.Flags());
                    Emit(propertyPrefix + ".checkFlags", (uint)property.CheckFlags());
                    CheckerType propertyType = checker.GetTypeOfSymbol(property);
                    if ((property.Flags() & (SymbolFlags.Function | SymbolFlags.Method)) != 0)
                    {
                        Signature[]? memberSignatures =
                            checker.GetSignaturesOfType(propertyType, SignatureKind.Call);
                        EmitType(propertyPrefix + ".type", propertyType);
                        Emit(propertyPrefix + ".signaturesNull", memberSignatures is null);
                        Emit(propertyPrefix + ".signatureCount", memberSignatures?.Length ?? 0);
                        if (memberSignatures is not null)
                        {
                            for (int signatureIndex = 0; signatureIndex < memberSignatures.Length; signatureIndex++)
                            {
                                EmitSignature(
                                    propertyPrefix + ".signature." +
                                        signatureIndex.ToString(CultureInfo.InvariantCulture),
                                    checker,
                                    memberSignatures[signatureIndex]);
                            }
                        }
                    }
                    else
                    {
                        EmitType(propertyPrefix + ".type", propertyType);
                    }
                }
            }

            IndexInfo[]? indexInfos = checker.GetIndexInfosOfType(valueType);
            Emit(prefix + ".indexInfosNull", indexInfos is null);
            Emit(prefix + ".indexInfoCount", indexInfos?.Length ?? 0);
            if (indexInfos is not null)
            {
                for (int index = 0; index < indexInfos.Length; index++)
                {
                    IndexInfo info = indexInfos[index];
                    string infoPrefix = prefix + ".indexInfo." + index.ToString(CultureInfo.InvariantCulture);
                    Emit(infoPrefix + ".keyTypeId", (uint)info.KeyTypeData!.Id());
                    Emit(infoPrefix + ".keyTypeFlags", (uint)info.KeyTypeData.Flags());
                    Emit(infoPrefix + ".valueTypeId", (uint)info.ValueTypeData!.Id());
                    Emit(infoPrefix + ".valueTypeFlags", (uint)info.ValueTypeData.Flags());
                    Emit(infoPrefix + ".isReadonly", info.IsReadonlyData);
                    Emit(infoPrefix + ".declarationNull", info.DeclarationData is null);
                }
            }

            Signature[]? callSignatures = checker.GetSignaturesOfType(valueType, SignatureKind.Call);
            Emit(prefix + ".callSignaturesNull", callSignatures is null);
            Emit(prefix + ".callSignatureCount", callSignatures?.Length ?? 0);
            if (callSignatures is not null)
            {
                for (int index = 0; index < callSignatures.Length; index++)
                {
                    EmitSignature(
                        prefix + ".callSignature." + index.ToString(CultureInfo.InvariantCulture),
                        checker,
                        callSignatures[index]);
                }
            }

            Signature[]? constructSignatures = checker.GetSignaturesOfType(valueType, SignatureKind.Construct);
            Emit(prefix + ".constructSignaturesNull", constructSignatures is null);
            Emit(prefix + ".constructSignatureCount", constructSignatures?.Length ?? 0);
            if (constructSignatures is not null)
            {
                for (int index = 0; index < constructSignatures.Length; index++)
                {
                    EmitSignature(
                        prefix + ".constructSignature." + index.ToString(CultureInfo.InvariantCulture),
                        checker,
                        constructSignatures[index]);
                }
            }

            CheckerType second = checker.GetTypeOfSymbol(symbol);
            Emit(prefix + ".repeat.identity", ReferenceEquals(second, valueType));
            if (properties is { Length: > 0 })
            {
                Symbol? byName = checker.GetPropertyOfType(valueType, properties[0].Name());
                Emit(prefix + ".repeat.propertyIdentity", ReferenceEquals(byName, properties[0]));
            }
            else
            {
                Emit(prefix + ".repeat.propertyIdentity", false);
            }

            ValueSymbolLinks? links = checker.ValueSymbolLinks.TryGet(symbol);
            Emit(prefix + ".link.identity", links is not null && ReferenceEquals(links.ResolvedType, second));
            Emit(prefix + ".typeCount", checker.TypeCount);
            Emit(prefix + ".signatureCountTotal", checker.SignatureCount);
            for (int fileIndex = 0; fileIndex < files.Length; fileIndex++)
            {
                EmitDiagnostics(
                    prefix + ".diag.file." + fileIndex.ToString(CultureInfo.InvariantCulture),
                    checker,
                    files[fileIndex]);
            }
        }

        foreach (Fixture fixture in Fixtures())
        {
            SourceFile file = ParseAndBind(fixture.Source);
            Node declaration = SelectDeclaration(file, fixture.Selector);
            Symbol symbol = RequireSymbol(declaration, fixture.Key);
            Node? typeNode = NodeAccessors.Type(declaration);

            foreach (CheckerConfig config in Configs())
            {
                string prefix = fixture.Key + "." + config.Suffix;

                Checker cold = NewChecker(config, file);
                Emit(prefix + ".baseCount", cold.TypeCount);
                CheckerType first = cold.GetTypeOfSymbol(symbol);
                Emit(prefix + ".count", cold.TypeCount);
                EmitType(prefix + ".type", first);
                CheckerType second = cold.GetTypeOfSymbol(symbol);
                Emit(prefix + ".repeat.identity", ReferenceEquals(first, second));
                Emit(prefix + ".repeat.count", cold.TypeCount);

                ValueSymbolLinks? links = cold.ValueSymbolLinks.TryGet(symbol);
                Emit(prefix + ".link.identity", links is not null && ReferenceEquals(first, links.ResolvedType));
                bool typeNodeIdentity = false;
                if (typeNode is not null)
                {
                    TypeNodeLinks? typeLinks = cold.TypeNodeLinks.TryGet(typeNode);
                    typeNodeIdentity = typeLinks?.ResolvedType is not null &&
                        links?.ResolvedType is not null &&
                        ReferenceEquals(typeLinks.ResolvedType, links.ResolvedType);
                }

                Emit(prefix + ".typeNodeLink.identity", typeNodeIdentity);

                if (typeNode is not null)
                {
                    Symbol? resolvedSymbol = cold.SymbolNodeLinks.TryGet(typeNode)?.ResolvedSymbol;
                    Emit(prefix + ".resolvedSymbolNull", resolvedSymbol is null);
                    if (resolvedSymbol is not null)
                    {
                        Emit(prefix + ".resolvedSymbolName", resolvedSymbol.Name());
                        Emit(prefix + ".resolvedSymbolFlags", (uint)resolvedSymbol.Flags());
                        Emit(prefix + ".resolvedSymbolCheckFlags", (uint)resolvedSymbol.CheckFlags());
                        if ((resolvedSymbol.Flags() & SymbolFlags.TypeAlias) != 0)
                        {
                            TypeAliasLinks aliasLinks = cold.TypeAliasLinks.Get(resolvedSymbol);
                            Emit(prefix + ".aliasDeclaredNull", aliasLinks.DeclaredType is null);
                            if (aliasLinks.DeclaredType is not null)
                            {
                                Emit(prefix + ".aliasDeclaredId", (uint)aliasLinks.DeclaredType.Id());
                            }

                            Emit(prefix + ".aliasTypeParamCount", aliasLinks.TypeParameters?.Length ?? 0);
                            Emit(prefix + ".aliasInstCount", aliasLinks.Instantiations?.Count ?? 0);
                        }

                        if ((resolvedSymbol.Flags() & SymbolFlags.Interface) != 0)
                        {
                            CheckerType? declared = cold.DeclaredTypeLinks.Get(resolvedSymbol).DeclaredType;
                            Emit(prefix + ".interfaceDeclaredNull", declared is null);
                            if (declared is not null)
                            {
                                Emit(prefix + ".interfaceDeclaredId", (uint)declared.Id());
                            }
                        }
                    }
                }

                EmitDiagnostics(prefix + ".coldDiag", cold, file);

                Checker warm = NewChecker(config, file);
                CheckerType? direct = typeNode is not null ? warm.GetTypeFromTypeNode(typeNode) : null;
                Emit(prefix + ".warm.directCount", warm.TypeCount);
                CheckerType warmResult = warm.GetTypeOfSymbol(symbol);
                Emit(prefix + ".warm.identity", direct is not null && ReferenceEquals(direct, warmResult));
                Emit(prefix + ".warm.count", warm.TypeCount);
                EmitDiagnostics(prefix + ".warmDiag", warm, file);

                Checker preset = NewChecker(config, file);
                ValueSymbolLinks presetLinks = preset.ValueSymbolLinks.Get(symbol);
                presetLinks.ResolvedType = preset.UnknownType;
                uint presetCount = preset.TypeCount;
                CheckerType presetResult = preset.GetTypeOfSymbol(symbol);
                Emit(prefix + ".preset.identity", ReferenceEquals(presetResult, preset.UnknownType));
                Emit(prefix + ".preset.countDelta", preset.TypeCount - presetCount);
            }
        }

        foreach (ShapeFixture shape in ShapeFixtures())
        {
            SourceFile file = ParseAndBind(shape.Source);
            Node declaration = SelectDeclaration(file, shape.Selector);
            Symbol symbol = RequireSymbol(declaration, shape.Key);

            foreach (CheckerConfig config in Configs())
            {
                string prefix = shape.Key + "." + config.Suffix;
                Checker checker = shape.Kind is ShapeKind.AmbientModule or ShapeKind.ShorthandModule
                    ? NewChecker(config)
                    : NewChecker(config, file);
                Emit(prefix + ".baseTypeCount", checker.TypeCount);
                switch (shape.Kind)
                {
                    case ShapeKind.Function:
                    {
                        CheckerType first = checker.GetTypeOfSymbol(symbol);
                        Emit(prefix + ".getType.typeCount", checker.TypeCount);
                        Signature[]? signatures = checker.GetSignaturesOfType(first, SignatureKind.Call);
                        EmitType(prefix + ".type", first);
                        Emit(prefix + ".signaturesNull", signatures is null);
                        Emit(prefix + ".signatureCount", signatures?.Length ?? 0);
                        Emit(prefix + ".typeCount", checker.TypeCount);
                        Emit(prefix + ".signatureCountTotal", checker.SignatureCount);
                        if (signatures is not null)
                        {
                            for (int index = 0; index < signatures.Length; index++)
                            {
                                EmitSignature(
                                    prefix + ".signature." + index.ToString(CultureInfo.InvariantCulture),
                                    checker,
                                    signatures[index]);
                            }
                        }

                        CheckerType second = checker.GetTypeOfSymbol(symbol);
                        Emit(prefix + ".repeat.identity", ReferenceEquals(second, first));
                        Signature[]? secondSignatures = checker.GetSignaturesOfType(second, SignatureKind.Call);
                        bool signatureIdentity = (secondSignatures?.Length ?? 0) == (signatures?.Length ?? 0);
                        if (signatureIdentity && signatures is { Length: > 0 })
                        {
                            signatureIdentity = ReferenceEquals(secondSignatures![0], signatures[0]);
                        }

                        Emit(prefix + ".repeat.signatureIdentity", signatureIdentity);
                        Emit(prefix + ".repeat.typeCount", checker.TypeCount);
                        Emit(prefix + ".repeat.signatureCountTotal", checker.SignatureCount);
                        ValueSymbolLinks? links = checker.ValueSymbolLinks.TryGet(symbol);
                        Emit(
                            prefix + ".link.identity",
                            links is not null && ReferenceEquals(links.ResolvedType, first));
                        EmitDiagnostics(prefix + ".diag", checker, file);
                        break;
                    }

                    case ShapeKind.Interface:
                    {
                        CheckerType declared = checker.GetDeclaredTypeOfSymbol(symbol);
                        Emit(prefix + ".declaredTypeCount", checker.TypeCount);
                        Symbol[]? properties = checker.GetPropertiesOfType(declared);
                        EmitType(prefix + ".type", declared);
                        Emit(prefix + ".propertiesNull", properties is null);
                        Emit(prefix + ".propertyCount", properties?.Length ?? 0);
                        if (properties is not null)
                        {
                            for (int index = 0; index < properties.Length; index++)
                            {
                                Symbol property = properties[index];
                                string propertyPrefix =
                                    prefix + ".property." + index.ToString(CultureInfo.InvariantCulture);
                                Emit(propertyPrefix + ".name", property.Name());
                                Emit(propertyPrefix + ".flags", (uint)property.Flags());
                                Emit(propertyPrefix + ".checkFlags", (uint)property.CheckFlags());
                                CheckerType propertyType = checker.GetTypeOfSymbol(property);
                                if ((property.Flags() & SymbolFlags.Method) != 0)
                                {
                                    Signature[]? memberSignatures =
                                        checker.GetSignaturesOfType(propertyType, SignatureKind.Call);
                                    EmitType(propertyPrefix + ".type", propertyType);
                                    Emit(propertyPrefix + ".signaturesNull", memberSignatures is null);
                                    Emit(propertyPrefix + ".signatureCount", memberSignatures?.Length ?? 0);
                                    if (memberSignatures is not null)
                                    {
                                        for (int signatureIndex = 0; signatureIndex < memberSignatures.Length; signatureIndex++)
                                        {
                                            EmitSignature(
                                                propertyPrefix + ".signature." +
                                                    signatureIndex.ToString(CultureInfo.InvariantCulture),
                                                checker,
                                                memberSignatures[signatureIndex]);
                                        }
                                    }
                                }
                                else
                                {
                                    EmitType(propertyPrefix + ".type", propertyType);
                                }
                            }
                        }

                        Signature[]? callSignatures = checker.GetSignaturesOfType(declared, SignatureKind.Call);
                        Emit(prefix + ".callSignaturesNull", callSignatures is null);
                        Emit(prefix + ".callSignatureCount", callSignatures?.Length ?? 0);
                        if (callSignatures is not null)
                        {
                            for (int index = 0; index < callSignatures.Length; index++)
                            {
                                EmitSignature(
                                    prefix + ".callSignature." + index.ToString(CultureInfo.InvariantCulture),
                                    checker,
                                    callSignatures[index]);
                            }
                        }

                        Emit(
                            prefix + ".repeat.declaredIdentity",
                            ReferenceEquals(checker.GetDeclaredTypeOfSymbol(symbol), declared));
                        if (properties is { Length: > 0 })
                        {
                            Symbol? byName = checker.GetPropertyOfType(declared, properties[0].Name());
                            Emit(prefix + ".repeat.propertyIdentity", ReferenceEquals(byName, properties[0]));
                        }
                        else
                        {
                            Emit(prefix + ".repeat.propertyIdentity", false);
                        }

                        Emit(prefix + ".typeCount", checker.TypeCount);
                        Emit(prefix + ".signatureCountTotal", checker.SignatureCount);
                        EmitDiagnostics(prefix + ".diag", checker, file);
                        break;
                    }

                    case ShapeKind.Enum:
                    {
                        EmitValueObjectShape(prefix, checker, symbol, includeDeclaredEnum: true, [file]);
                        break;
                    }

                    case ShapeKind.Module:
                    case ShapeKind.AmbientModule:
                    {
                        EmitValueObjectShape(prefix, checker, symbol, includeDeclaredEnum: false, [file]);
                        break;
                    }

                    case ShapeKind.ShorthandModule:
                    {
                        CheckerType first = checker.GetTypeOfSymbol(symbol);
                        EmitType(prefix + ".type", first);
                        Emit(prefix + ".isAny", ReferenceEquals(first, checker.AnyType));
                        Emit(prefix + ".typeCount", checker.TypeCount);
                        CheckerType second = checker.GetTypeOfSymbol(symbol);
                        Emit(prefix + ".repeat.identity", ReferenceEquals(second, first));
                        ValueSymbolLinks? links = checker.ValueSymbolLinks.TryGet(symbol);
                        Emit(prefix + ".link.identity", links is not null && ReferenceEquals(links.ResolvedType, first));
                        EmitDiagnostics(prefix + ".diag.file.0", checker, file);
                        break;
                    }

                    case ShapeKind.Class:
                    {
                        EmitClassValueShape(prefix, checker, symbol, [file]);
                        break;
                    }

                    default:
                        throw new InvalidOperationException("Unknown shape kind.");
                }
            }
        }

        foreach (MultiFileShapeFixture multi in MultiFileShapeFixtures())
        {
            var files = new SourceFile[multi.Sources.Length];
            for (int index = 0; index < files.Length; index++)
            {
                files[index] = ParseAndBindNamed(
                    multi.Key + "-" + index.ToString(CultureInfo.InvariantCulture),
                    multi.Sources[index]);
            }

            foreach (CheckerConfig config in Configs())
            {
                string prefix = multi.Key + "." + config.Suffix;
                Checker checker = NewChecker(config);
                for (int index = 0; index < files.Length; index++)
                {
                    SeedGlobalSymbols(checker, files[index]);
                }

                Emit(prefix + ".baseTypeCount", checker.TypeCount);
                for (int globalIndex = 0; globalIndex < multi.Globals.Length; globalIndex++)
                {
                    GlobalExpectation expectation = multi.Globals[globalIndex];
                    string name = expectation.Name;
                    Symbol global = checker.Globals.Get(name)
                        ?? throw new InvalidDataException($"Merged global symbol '{name}' was not found.");
                    string globalPrefix =
                        prefix + "." + name;
                    Emit(globalPrefix + ".flags", (uint)global.Flags());
                    Emit(globalPrefix + ".declarationCount", global.Declarations()?.Length ?? 0);
                    SymbolTable? exports = global.Exports();
                    Emit(globalPrefix + ".exportsNull", exports is null);
                    Emit(globalPrefix + ".exportCount", exports?.Len() ?? 0);
                    for (int exportIndex = 0; exportIndex < expectation.Exports.Length; exportIndex++)
                    {
                        string exportPrefix =
                            globalPrefix + ".export." + exportIndex.ToString(CultureInfo.InvariantCulture);
                        Symbol? exportSymbol = exports?.Get(expectation.Exports[exportIndex]);
                        Emit(exportPrefix + ".present", exportSymbol is not null);
                        if (exportSymbol is not null)
                        {
                            Emit(exportPrefix + ".name", exportSymbol.Name());
                            Emit(exportPrefix + ".flags", (uint)exportSymbol.Flags());
                            Emit(exportPrefix + ".checkFlags", (uint)exportSymbol.CheckFlags());
                        }
                    }

                    if (expectation.ResolveType)
                    {
                        EmitValueObjectShape(
                            globalPrefix,
                            checker,
                            global,
                            includeDeclaredEnum: (global.Flags() & SymbolFlags.Enum) != 0,
                            files);
                    }
                }
            }
        }

        return lines;
    }

    private static Checker NewChecker(CheckerConfig config, SourceFile? file = null)
    {
        var checker = new Checker
        {
            StrictNullChecks = config.StrictNullChecks,
            ExactOptionalPropertyTypes = config.ExactOptionalPropertyTypes,
            NoImplicitAny = false,
            UseUnknownInCatchVariables = config.UseUnknownInCatchVariables,
        };
        checker.InitializePrimitiveTypes();
        if (file is not null)
        {
            SeedGlobalSymbols(checker, file);
        }

        return checker;
    }

    private static void SeedGlobalSymbols(Checker checker, SourceFile file)
    {
        checker.CompilerOptions ??= new CompilerOptions();
        if (AstApi.IsExternalOrCommonJSModule(file) || file.Locals is null)
        {
            return;
        }

        foreach ((string name, Symbol? symbol) in file.Locals.All())
        {
            if (symbol is null)
            {
                continue;
            }

            if ((symbol.Flags() & SymbolFlags.Module) != 0 &&
                AstApi.IsAmbientModuleSymbolName(name))
            {
                throw new NotSupportedException("Ambient global module registration is outside standalone seeding.");
            }

            checker.MergeGlobalSymbol(symbol);
        }
    }

    private static SourceFile ParseAndBind(string source)
    {
        return ParseAndBindNamed("check-symbols", source);
    }

    private static SourceFile ParseAndBindNamed(string name, string source)
    {
        SourceFile file = ParseSource(name, source);
        Binder.BindSourceFile(file);
        return file;
    }

    private static SourceFile ParseAndBindScript(string name, string source, ScriptKind scriptKind)
    {
        SourceFile file = ParseSource(name, source, scriptKind);
        Binder.BindSourceFile(file);
        return file;
    }

    private static SourceFile ParseSource(string name, string source, ScriptKind scriptKind = ScriptKind.TS)
    {
        string extension = scriptKind switch
        {
            ScriptKind.JS => ".js",
            ScriptKind.JSX => ".jsx",
            ScriptKind.TSX => ".tsx",
            _ => ".ts",
        };
        RootedFilePath filePath = TsPathHelpers.RootedFilePathFromNormalized("/oracle/" + name + extension);
        var options = new SourceFileParseOptions
        {
            FileName = filePath,
            PathKey = CaseSensitivity.CaseSensitive.PathKey(filePath.AsPath()),
        };
        return InternalParser.ParseSourceFile(options, source, scriptKind);
    }

    private static Node SelectDeclaration(SourceFile file, NodeSelector selector)
    {
        Kind targetKind = selector switch
        {
            NodeSelector.Variable or NodeSelector.Catch => Kind.VariableDeclaration,
            NodeSelector.Parameter => Kind.Parameter,
            NodeSelector.Property => Kind.PropertyDeclaration,
            NodeSelector.PropertySignature => Kind.PropertySignature,
            NodeSelector.Interface => Kind.InterfaceDeclaration,
            NodeSelector.Function => Kind.FunctionDeclaration,
            NodeSelector.Class => Kind.ClassDeclaration,
            NodeSelector.LastVariable => Kind.VariableDeclaration,
            NodeSelector.LastInterface => Kind.InterfaceDeclaration,
            NodeSelector.Enum => Kind.EnumDeclaration,
            NodeSelector.Module => Kind.ModuleDeclaration,
            NodeSelector.LastClass => Kind.ClassDeclaration,
            _ => throw new InvalidOperationException("Unknown node selector."),
        };

        Node? found = null;
        bool findLast = selector is NodeSelector.LastVariable or NodeSelector.LastInterface or NodeSelector.LastClass;
        bool Visit(Node current)
        {
            if (current.Kind == targetKind)
            {
                found = current;
                return !findLast;
            }

            return current.ForEachChild(Visit);
        }

        file.AsNode().ForEachChild(Visit);
        return found ?? throw new InvalidOperationException(
            $"No {targetKind} node found for selector {selector}.");
    }

    private static Symbol RequireSymbol(Node declaration, string key)
    {
        return NodeAccessors.DeclarationData(declaration)?.Symbol
            ?? throw new InvalidOperationException($"Declaration '{key}' has no bound symbol.");
    }

    private static int VerifyUnsupportedFailures()
    {
        (string Source, NodeSelector Selector, string ExpectedToken)[] cases =
        [
            ("let x: string[];", NodeSelector.Variable, "ArrayType"),
            ("type G<T> = T; let x: G;", NodeSelector.Variable, "generic type-alias arity diagnostics"),
            ("let a: string; let b: typeof a.member;", NodeSelector.LastVariable, "qualified type-query expression checking"),
            ("function f(x) {}", NodeSelector.Parameter, "contextual parameter type resolution"),
            ("const f = (x: string) => 1;", NodeSelector.Parameter, "isContextSensitive expression analysis"),
        ];

        foreach ((string source, NodeSelector selector, string expectedToken) in cases)
        {
            SourceFile file = ParseAndBind(source);
            Node declaration = SelectDeclaration(file, selector);
            Symbol symbol = RequireSymbol(declaration, selector.ToString());
            Checker checker = NewChecker(Configs()[0]);
            SeedGlobalSymbols(checker, file);
            ExpectUnsupported(() => checker.GetTypeOfSymbol(symbol), expectedToken);
            if (checker.ValueSymbolLinks.TryGet(symbol)?.ResolvedType is not null)
            {
                throw new InvalidDataException(
                    $"Unsupported symbol path cached a type for '{source}'.");
            }
        }

        SourceFile retryFile = ParseAndBind("type A = string[]; let v: A;");
        Node retryDeclaration = SelectDeclaration(retryFile, NodeSelector.Variable);
        Symbol retrySymbol = RequireSymbol(retryDeclaration, "retry");
        Checker retryChecker = NewChecker(Configs()[0], retryFile);
        ExpectUnsupported(() => retryChecker.GetTypeOfSymbol(retrySymbol), "ArrayType");
        ExpectUnsupported(() => retryChecker.GetTypeOfSymbol(retrySymbol), "ArrayType");

        Checker syntheticChecker = NewChecker(Configs()[0]);
        (SymbolFlags Flags, CheckFlags CheckFlags, string ExpectedToken)[] symbolCases =
        [
            (SymbolFlags.Property, CheckFlags.DeferredType, "getTypeOfSymbolWithDeferredType"),
            (SymbolFlags.Property, CheckFlags.ReverseMapped, "getTypeOfReverseMappedSymbol"),
            (SymbolFlags.Property | SymbolFlags.Accessor, CheckFlags.None, "getTypeOfAccessors"),
        ];

        foreach ((SymbolFlags flags, CheckFlags checkFlags, string expectedToken) in symbolCases)
        {
            Symbol symbol = Symbol.NewSymbol();
            symbol.SetFlags(flags);
            symbol.SetCheckFlags(checkFlags);
            ExpectUnsupported(() => syntheticChecker.GetTypeOfSymbol(symbol), expectedToken);
        }

        Symbol incompleteMapped = Symbol.NewSymbol();
        incompleteMapped.SetFlags(SymbolFlags.Property);
        incompleteMapped.SetCheckFlags(CheckFlags.Mapped);
        try
        {
            _ = syntheticChecker.GetTypeOfSymbol(incompleteMapped);
            throw new InvalidDataException("Mapped symbol without a containing type unexpectedly resolved.");
        }
        catch (InvalidOperationException exception) when (
            exception.Message.Contains("Mapped symbol has no containing type", StringComparison.Ordinal))
        {
        }

        if (syntheticChecker.ValueSymbolLinks.TryGet(incompleteMapped)?.ResolvedType is not null)
        {
            throw new InvalidDataException("Malformed mapped symbol cached a resolved type.");
        }

        Symbol typeOnly = Symbol.NewSymbol();
        typeOnly.SetFlags(SymbolFlags.Interface);
        uint beforeFallback = syntheticChecker.TypeCount;
        CheckerType fallback = syntheticChecker.GetTypeOfSymbol(typeOnly);
        if (!ReferenceEquals(fallback, syntheticChecker.ErrorType) ||
            syntheticChecker.TypeCount != beforeFallback)
        {
            throw new InvalidDataException("Unhandled symbol flags did not return the cached error type.");
        }

        return cases.Length + symbolCases.Length + 2;
    }

    private static int VerifyMappedSymbolResolution()
    {
        SourceFile file = ParseAndBind("type M = { readonly [K in \"a\"]?: K }; let value: M;");
        Node valueDeclaration = SelectDeclaration(file, NodeSelector.Variable);
        Symbol valueSymbol = RequireSymbol(valueDeclaration, "mapped value");
        int checks = 0;
        foreach (CheckerConfig config in Configs())
        {
            Checker checker = NewChecker(config, file);
            if (checker.EmptyObjectType is null)
            {
                CheckerType emptyObject = checker.NewObjectType(ObjectFlags.Anonymous, null);
                checker.SetStructuredTypeMembers(
                    emptyObject,
                    SymbolTable.NewSymbolTable(),
                    null,
                    null,
                    null);
                checker.EmptyObjectType = emptyObject;
                checker.GlobalObjectType = emptyObject;
                checker.GlobalStringType = emptyObject;
                checker.GlobalNumberType = emptyObject;
                checker.GlobalBooleanType = emptyObject;
                checker.GlobalESSymbolType = emptyObject;
                checker.GlobalBigIntType = emptyObject;
            }

            CheckerType mappedType = checker.GetTypeOfSymbol(valueSymbol);
            Symbol[] properties = checker.GetPropertiesOfType(mappedType) ?? [];
            if (properties.Length != 1 ||
                properties[0].Name() != "a" ||
                (properties[0].CheckFlags() & (CheckFlags.Mapped | CheckFlags.Readonly)) !=
                    (CheckFlags.Mapped | CheckFlags.Readonly) ||
                (properties[0].Flags() & (SymbolFlags.Property | SymbolFlags.Optional)) !=
                    (SymbolFlags.Property | SymbolFlags.Optional))
            {
                throw new InvalidDataException(
                    $"Mapped symbol metadata did not resolve for configuration '{config.Suffix}'.");
            }

            Symbol property = properties[0];
            CheckerType propertyType = checker.GetTypeOfSymbol(property);
            CheckerType repeatType = checker.GetTypeOfSymbol(property);
            if (!ReferenceEquals(propertyType, repeatType))
            {
                throw new InvalidDataException(
                    $"Mapped symbol type identity changed for configuration '{config.Suffix}'.");
            }

            if (config.StrictNullChecks)
            {
                CheckerType[] constituents = propertyType.Types() ?? [];
                CheckerType optionalMarker = config.ExactOptionalPropertyTypes
                    ? checker.MissingType!
                    : checker.UndefinedType!;
                if ((propertyType.Flags() & TypeFlags.Union) == 0 ||
                    constituents.Length != 2 ||
                    !constituents.Any(constituent =>
                        (constituent.Flags() & TypeFlags.StringLiteral) != 0 &&
                        (string?)constituent.AsLiteralType().ValueData == "a") ||
                    !constituents.Any(constituent => ReferenceEquals(constituent, optionalMarker)))
                {
                    throw new InvalidDataException(
                        $"Mapped optional property did not include the expected marker for configuration '{config.Suffix}'.");
                }
            }
            else if ((propertyType.Flags() & TypeFlags.StringLiteral) == 0 ||
                     (string?)propertyType.AsLiteralType().ValueData != "a")
            {
                throw new InvalidDataException(
                    "Mapped optional property type is not the key literal in loose mode.");
            }

            if ((checker.Diagnostics.GetDiagnosticsForFile(file)?.Length ?? 0) != 0)
            {
                throw new InvalidDataException(
                    $"Mapped symbol resolution produced diagnostics for configuration '{config.Suffix}'.");
            }

            checks++;
        }

        return checks;
    }

    // Use declaration-backed aliases: upstream resolveAlias rejects synthetic symbols that have no alias declaration.
    private static int VerifyAliasValueSymbols()
    {
        SourceFile valueFile = ParseAndBind(
            "namespace N { export const value: number; } import Alias = N.value;");
        List<Node> valueAliases = SelectDeclarations(valueFile, Kind.ImportEqualsDeclaration);
        if (valueAliases.Count != 1)
        {
            throw new InvalidDataException("Alias fixture did not produce one import-equals declaration.");
        }

        Symbol valueAlias = RequireSymbol(valueAliases[0], "valueAlias");
        Checker valueChecker = NewChecker(Configs()[0], valueFile);
        (Symbol? valueTarget, bool valueResolved) = valueChecker.ResolveAlias(valueAlias);
        if (!valueResolved ||
            valueTarget is null ||
            valueTarget.Name() != "value" ||
            (valueTarget.Flags() & SymbolFlags.Value) == 0)
        {
            throw new InvalidDataException("Value alias did not resolve to its namespace value symbol.");
        }

        CheckerType valueType = valueChecker.GetTypeOfSymbol(valueAlias);
        if (!ReferenceEquals(valueType, valueChecker.NumberType) ||
            !ReferenceEquals(valueChecker.GetTypeOfSymbol(valueAlias), valueType) ||
            !ReferenceEquals(valueChecker.ValueSymbolLinks.Get(valueAlias).ResolvedType, valueType))
        {
            throw new InvalidDataException("Value alias type did not preserve its resolved identity.");
        }

        SourceFile typeFile = ParseAndBind(
            "namespace N { export interface Shape {} } import Alias = N.Shape;");
        List<Node> typeAliases = SelectDeclarations(typeFile, Kind.ImportEqualsDeclaration);
        if (typeAliases.Count != 1)
        {
            throw new InvalidDataException("Type-only alias fixture did not produce one alias declaration.");
        }

        Symbol typeAlias = RequireSymbol(typeAliases[0], "typeAlias");
        Checker typeChecker = NewChecker(Configs()[0], typeFile);
        (Symbol? typeTarget, bool typeResolved) = typeChecker.ResolveAlias(typeAlias);
        if (!typeResolved ||
            typeTarget is null ||
            (typeTarget.Flags() & SymbolFlags.Interface) == 0)
        {
            throw new InvalidDataException("Type-only alias did not resolve to its interface symbol.");
        }

        CheckerType typeResult = typeChecker.GetTypeOfSymbol(typeAlias);
        if (!ReferenceEquals(typeResult, typeChecker.ErrorType) ||
            !ReferenceEquals(typeChecker.GetTypeOfSymbol(typeAlias), typeResult))
        {
            throw new InvalidDataException("Alias without a value meaning did not cache the error type.");
        }

        SourceFile cycleFile = ParseAndBind("import A = B; import B = A;");
        List<Node> cycleAliases = SelectDeclarations(cycleFile, Kind.ImportEqualsDeclaration);
        if (cycleAliases.Count != 2)
        {
            throw new InvalidDataException("Circular alias fixture did not produce two alias declarations.");
        }

        Symbol cycleAlias = RequireSymbol(cycleAliases[0], "cycleAlias");
        Checker cycleChecker = NewChecker(Configs()[0], cycleFile);
        (Symbol? cycleTarget, bool cycleResolved) = cycleChecker.ResolveAlias(cycleAlias);
        CheckerType cycleResult = cycleChecker.GetTypeOfSymbol(cycleAlias);
        if (cycleResolved ||
            cycleTarget is null ||
            cycleTarget.Name() != "unknown" ||
            !ReferenceEquals(cycleResult, cycleChecker.ErrorType) ||
            !ReferenceEquals(cycleChecker.GetTypeOfSymbol(cycleAlias), cycleResult))
        {
            throw new InvalidDataException("Circular alias did not retain unknown target and error-type semantics.");
        }

        return 6;
    }

    private static void ExpectUnsupported(Action action, string expectedToken)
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
            $"Expected explicit NotSupportedException containing '{expectedToken}'.");
    }

    private static int VerifyNonMissingType()
    {
        SourceFile file = ParseAndBind("interface I { x?: string; }");
        Node declaration = SelectDeclaration(file, NodeSelector.PropertySignature);
        Symbol symbol = RequireSymbol(declaration, "nonMissing");

        Checker exact = CreateChecker(useUnknownInCatch: false, exactOptional: true);
        CheckerType optional = exact.GetTypeOfSymbol(symbol);
        CheckerType nonMissing = exact.GetNonMissingTypeOfSymbol(symbol);
        if (!ReferenceEquals(optional, exact.UndefinedOrMissingType) &&
            (optional.Flags() & TypeFlags.Union) == 0)
        {
            throw new InvalidDataException("Exact optional symbol type is not a union.");
        }

        if (!ReferenceEquals(nonMissing, exact.StringType))
        {
            throw new InvalidDataException("GetNonMissingTypeOfSymbol did not remove the missing constituent.");
        }

        Checker looseOptional = CreateChecker(useUnknownInCatch: false, exactOptional: false);
        CheckerType looseSymbolType = looseOptional.GetTypeOfSymbol(symbol);
        CheckerType looseNonMissing = looseOptional.GetNonMissingTypeOfSymbol(symbol);
        if (!ReferenceEquals(looseSymbolType, looseNonMissing))
        {
            throw new InvalidDataException(
                "GetNonMissingTypeOfSymbol changed a non-exact optional type.");
        }

        SourceFile unionFile = ParseAndBind("interface I { x?: string | null; }");
        Node unionDeclaration = SelectDeclaration(unionFile, NodeSelector.PropertySignature);
        Symbol unionSymbol = RequireSymbol(unionDeclaration, "nonMissingUnion");
        Checker unionChecker = CreateChecker(useUnknownInCatch: false, exactOptional: true);
        CheckerType declaredUnion = unionChecker.GetTypeFromTypeNode(
            NodeAccessors.Type(unionDeclaration)
                ?? throw new InvalidOperationException("Optional property has no type node."));
        CheckerType unionOptional = unionChecker.GetTypeOfSymbol(unionSymbol);
        CheckerType unionNonMissing = unionChecker.GetNonMissingTypeOfSymbol(unionSymbol);
        if ((unionOptional.Types()?.Length ?? 0) != 3 ||
            !ReferenceEquals(unionNonMissing, declaredUnion))
        {
            throw new InvalidDataException(
                "GetNonMissingTypeOfSymbol did not preserve the declared multi-member union identity.");
        }

        return 3;
    }

    private static Checker CreateChecker(bool useUnknownInCatch, bool exactOptional)
    {
        var checker = new Checker
        {
            StrictNullChecks = true,
            ExactOptionalPropertyTypes = exactOptional,
            NoImplicitAny = false,
            UseUnknownInCatchVariables = useUnknownInCatch,
        };
        checker.InitializePrimitiveTypes();
        return checker;
    }

    private static List<Node> SelectDeclarations(SourceFile file, Kind targetKind)
    {
        var result = new List<Node>();
        bool Visit(Node current)
        {
            if (current.Kind == targetKind)
            {
                result.Add(current);
            }

            return current.ForEachChild(Visit);
        }

        file.AsNode().ForEachChild(Visit);
        return result;
    }

    private static int VerifyNamedTypeResolution()
    {
        // Type alias declared type, type-node cache, and alias link identity.
        SourceFile aliasFile = ParseAndBind("type A = string; let v: A;");
        Node aliasVariable = SelectDeclaration(aliasFile, NodeSelector.Variable);
        Symbol aliasVariableSymbol = RequireSymbol(aliasVariable, "aliasVariable");
        Checker aliasChecker = NewChecker(Configs()[0], aliasFile);
        CheckerType aliasType = aliasChecker.GetTypeOfSymbol(aliasVariableSymbol);
        Node aliasTypeNode = NodeAccessors.Type(aliasVariable)
            ?? throw new InvalidOperationException("Alias variable has no type node.");
        Symbol aliasSymbol = aliasChecker.SymbolNodeLinks.Get(aliasTypeNode).ResolvedSymbol
            ?? throw new InvalidDataException("Alias type reference did not cache its resolved symbol.");
        if (!ReferenceEquals(aliasType, aliasChecker.StringType) ||
            !ReferenceEquals(aliasChecker.GetDeclaredTypeOfSymbol(aliasSymbol), aliasType) ||
            !ReferenceEquals(aliasChecker.TypeNodeLinks.Get(aliasTypeNode).ResolvedType, aliasType) ||
            (aliasChecker.GetDiagnosticsForFile(aliasFile)?.Length ?? 0) != 0)
        {
            throw new InvalidDataException("Explicit type-alias resolution did not preserve cached identity.");
        }

        // Generic alias instantiation cache keyed by type argument identity.
        SourceFile genericAliasFile = ParseAndBind(
            "type Id<T> = T; let a: Id<string>; let b: Id<number>; let c: Id<string>;");
        List<Node> genericAliasVariables = SelectDeclarations(genericAliasFile, Kind.VariableDeclaration);
        if (genericAliasVariables.Count != 3)
        {
            throw new InvalidDataException("Generic alias fixture did not produce three variables.");
        }

        Checker genericAliasChecker = NewChecker(Configs()[0], genericAliasFile);
        CheckerType aliasString = genericAliasChecker.GetTypeOfSymbol(
            RequireSymbol(genericAliasVariables[0], "aliasString"));
        CheckerType aliasNumber = genericAliasChecker.GetTypeOfSymbol(
            RequireSymbol(genericAliasVariables[1], "aliasNumber"));
        uint aliasCountBeforeRepeat = genericAliasChecker.TypeCount;
        CheckerType aliasStringAgain = genericAliasChecker.GetTypeOfSymbol(
            RequireSymbol(genericAliasVariables[2], "aliasStringAgain"));
        Node genericAliasTypeNode = NodeAccessors.Type(genericAliasVariables[0])
            ?? throw new InvalidOperationException("Generic alias variable has no type node.");
        Symbol genericAliasSymbol = genericAliasChecker.SymbolNodeLinks.Get(genericAliasTypeNode).ResolvedSymbol
            ?? throw new InvalidDataException("Generic alias type reference did not cache its symbol.");
        TypeAliasLinks genericAliasLinks = genericAliasChecker.TypeAliasLinks.Get(genericAliasSymbol);
        if (!ReferenceEquals(aliasString, genericAliasChecker.StringType) ||
            !ReferenceEquals(aliasNumber, genericAliasChecker.NumberType) ||
            !ReferenceEquals(aliasStringAgain, aliasString) ||
            genericAliasChecker.TypeCount != aliasCountBeforeRepeat ||
            genericAliasLinks.TypeParameters?.Length != 1 ||
            genericAliasLinks.Instantiations?.Count != 3 ||
            genericAliasLinks.DeclaredType is null ||
            (genericAliasLinks.DeclaredType.Flags() & TypeFlags.TypeParameter) == 0)
        {
            throw new InvalidDataException("Generic alias instantiation cache did not match upstream identity.");
        }

        // Nested generic aliases propagate the nearest allowed alias metadata and cache by argument identity.
        SourceFile nestedAliasFile = ParseAndBind(
            "type Inner<T> = T | number; type Outer<T> = Inner<T>; let a: Outer<string>; let b: Outer<string>;");
        List<Node> nestedAliasVariables = SelectDeclarations(nestedAliasFile, Kind.VariableDeclaration);
        if (nestedAliasVariables.Count != 2)
        {
            throw new InvalidDataException("Nested alias fixture did not produce two variables.");
        }

        Checker nestedAliasChecker = NewChecker(Configs()[0], nestedAliasFile);
        CheckerType nestedOuter = nestedAliasChecker.GetTypeOfSymbol(
            RequireSymbol(nestedAliasVariables[0], "nestedOuter"));
        CheckerType nestedOuterAgain = nestedAliasChecker.GetTypeOfSymbol(
            RequireSymbol(nestedAliasVariables[1], "nestedOuterAgain"));
        TypeAlias? nestedOuterAlias = nestedOuter.Alias();
        CheckerType[]? nestedOuterArguments = nestedOuterAlias?.TypeArguments();
        if ((nestedOuter.Flags() & TypeFlags.Union) == 0 ||
            nestedOuterAlias?.Symbol()?.Name() != "Outer" ||
            nestedOuterArguments is not { Length: 1 } ||
            !ReferenceEquals(nestedOuterArguments[0], nestedAliasChecker.StringType) ||
            !ReferenceEquals(nestedOuter, nestedOuterAgain) ||
            (nestedAliasChecker.GetDiagnosticsForFile(nestedAliasFile)?.Length ?? 0) != 0)
        {
            throw new InvalidDataException(
                "Nested type-alias instantiation did not propagate the enclosing alias metadata.");
        }

        SourceFile localHostFile = ParseAndBind(
            "type Inner<T> = T | number; function f() { type Local<T> = Inner<T>; let x: Local<string>; }");
        Node localHostVariable = SelectDeclaration(localHostFile, NodeSelector.Variable);
        Checker localHostChecker = NewChecker(Configs()[0], localHostFile);
        CheckerType localHostType = localHostChecker.GetTypeOfSymbol(
            RequireSymbol(localHostVariable, "localHost"));
        TypeAlias? localHostAlias = localHostType.Alias();
        CheckerType[]? localHostArguments = localHostAlias?.TypeArguments();
        if (localHostAlias?.Symbol()?.Name() != "Inner" ||
            localHostArguments is not { Length: 1 } ||
            !ReferenceEquals(localHostArguments[0], localHostChecker.StringType))
        {
            throw new InvalidDataException(
                "Local type-alias host was incorrectly associated with a top-level alias instantiation.");
        }

        SourceFile importedAliasFile = ParseAndBind(
            "namespace N { export type Id<T> = T | number; } import Alias = N.Id; let x: Alias<string>;");
        Node importedAliasVariable = SelectDeclaration(importedAliasFile, NodeSelector.Variable);
        Checker importedAliasChecker = NewChecker(Configs()[0], importedAliasFile);
        CheckerType importedAliasType = importedAliasChecker.GetTypeOfSymbol(
            RequireSymbol(importedAliasVariable, "importedAlias"));
        TypeAlias? importedAlias = importedAliasType.Alias();
        CheckerType[]? importedAliasArguments = importedAlias?.TypeArguments();
        if (importedAlias?.Symbol()?.Name() != "Id" ||
            importedAliasArguments is not { Length: 1 } ||
            !ReferenceEquals(importedAliasArguments[0], importedAliasChecker.StringType))
        {
            throw new InvalidDataException(
                "Imported type-alias reference did not preserve its exported alias symbol.");
        }

        // Generic interface declared type and reference instantiation cache.
        SourceFile interfaceFile = ParseAndBind(
            "interface Box<T> { value: T; } let a: Box<string>; let b: Box<string>; let c: Box<number>;");
        List<Node> interfaceVariables = SelectDeclarations(interfaceFile, Kind.VariableDeclaration);
        if (interfaceVariables.Count != 3)
        {
            throw new InvalidDataException("Generic interface fixture did not produce three variables.");
        }

        Checker interfaceChecker = NewChecker(Configs()[0], interfaceFile);
        CheckerType boxString = interfaceChecker.GetTypeOfSymbol(
            RequireSymbol(interfaceVariables[0], "boxString"));
        CheckerType boxStringAgain = interfaceChecker.GetTypeOfSymbol(
            RequireSymbol(interfaceVariables[1], "boxStringAgain"));
        CheckerType boxNumber = interfaceChecker.GetTypeOfSymbol(
            RequireSymbol(interfaceVariables[2], "boxNumber"));
        Node boxTypeNode = NodeAccessors.Type(interfaceVariables[0])
            ?? throw new InvalidOperationException("Generic interface variable has no type node.");
        Symbol boxSymbol = interfaceChecker.SymbolNodeLinks.Get(boxTypeNode).ResolvedSymbol
            ?? throw new InvalidDataException("Generic interface reference did not cache its symbol.");
        CheckerType? declaredBox = interfaceChecker.DeclaredTypeLinks.Get(boxSymbol).DeclaredType;
        if (boxString.Kind() != TypeKind.TypeReference ||
            !ReferenceEquals(boxString, boxStringAgain) ||
            ReferenceEquals(boxString, boxNumber) ||
            declaredBox is null ||
            !ReferenceEquals(boxString.AsTypeReference()!.TargetData, declaredBox) ||
            !ReferenceEquals(boxNumber.AsTypeReference()!.TargetData, declaredBox) ||
            (boxString.ObjectFlags() & (ObjectFlags.Reference | ObjectFlags.FromTypeNode)) !=
                (ObjectFlags.Reference | ObjectFlags.FromTypeNode) ||
            boxString.AsTypeReference()!.ResolvedTypeArguments is not { Length: 1 } stringArguments ||
            !ReferenceEquals(stringArguments[0], interfaceChecker.StringType) ||
            boxNumber.AsTypeReference()!.ResolvedTypeArguments is not { Length: 1 } numberArguments ||
            !ReferenceEquals(numberArguments[0], interfaceChecker.NumberType))
        {
            throw new InvalidDataException("Generic interface reference cache did not match upstream identity.");
        }

        // Missing type name: one deduplicated diagnostic and one cached alias error type.
        SourceFile missingFile = ParseAndBind("let v: Missing;");
        Node missingVariable = SelectDeclaration(missingFile, NodeSelector.Variable);
        Symbol missingVariableSymbol = RequireSymbol(missingVariable, "missingVariable");
        Checker missingChecker = NewChecker(Configs()[0], missingFile);
        CheckerType missingType = missingChecker.GetTypeOfSymbol(missingVariableSymbol);
        Diagnostic[] missingDiagnostics = missingChecker.GetDiagnosticsForFile(missingFile) ?? [];
        Node missingTypeName = NodeCasts.AsTypeReferenceNode(NodeAccessors.Type(missingVariable)!)
            .TypeName ?? throw new InvalidOperationException("Missing type reference has no name.");
        TextRange missingErrorRange = Binder.GetErrorRangeForNode(missingFile, missingTypeName);
        _ = missingChecker.GetTypeOfSymbol(missingVariableSymbol);
        if (missingType.AsIntrinsicType().IntrinsicName() != "error" ||
            missingType.Alias() is null ||
            missingDiagnostics.Length != 1 ||
            missingDiagnostics[0].Code() != 2304 ||
            missingDiagnostics[0].Pos() != missingErrorRange.Pos ||
            missingDiagnostics[0].End() != missingErrorRange.End ||
            (missingChecker.GetDiagnosticsForFile(missingFile)?.Length ?? 0) != 1)
        {
            throw new InvalidDataException(
                $"Missing type-name diagnostic/cache behavior diverged: intrinsic={missingType.AsIntrinsicType().IntrinsicName()}, " +
                $"aliasNull={missingType.Alias() is null}, count={missingDiagnostics.Length}, " +
                $"code={(missingDiagnostics.Length > 0 ? missingDiagnostics[0].Code() : -1)}, " +
                $"range={(missingDiagnostics.Length > 0 ? $"{missingDiagnostics[0].Pos()}-{missingDiagnostics[0].End()}" : "none")}, " +
                $"nameRange={missingTypeName.Pos()}-{missingTypeName.End()}, " +
                $"repeatCount={missingChecker.GetDiagnosticsForFile(missingFile)?.Length ?? 0}.");
        }

        // Circular aliases: diagnostic range and cached error type.
        SourceFile circularFile = ParseAndBind("type A = A; let v: A;");
        Node circularVariable = SelectDeclaration(circularFile, NodeSelector.Variable);
        Checker circularChecker = NewChecker(Configs()[0], circularFile);
        CheckerType circularType = circularChecker.GetTypeOfSymbol(
            RequireSymbol(circularVariable, "circularVariable"));
        Diagnostic[] circularDiagnostics = circularChecker.GetDiagnosticsForFile(circularFile) ?? [];
        if (!ReferenceEquals(circularType, circularChecker.ErrorType) ||
            circularDiagnostics.Length != 1 ||
            circularDiagnostics[0].Code() != 2456 ||
            !circularDiagnostics[0].ToString().Contains("'A'", StringComparison.Ordinal))
        {
            throw new InvalidDataException("Circular type-alias diagnostic path diverged.");
        }

        SourceFile mutualFile = ParseAndBind("type A = B; type B = A; let v: A;");
        Node mutualVariable = SelectDeclaration(mutualFile, NodeSelector.Variable);
        Checker mutualChecker = NewChecker(Configs()[0], mutualFile);
        CheckerType mutualType = mutualChecker.GetTypeOfSymbol(RequireSymbol(mutualVariable, "mutualVariable"));
        Diagnostic[] mutualDiagnostics = mutualChecker.GetDiagnosticsForFile(mutualFile) ?? [];
        if (!ReferenceEquals(mutualType, mutualChecker.ErrorType) ||
            mutualDiagnostics.Length != 2 ||
            mutualDiagnostics.Any(d => d.Code() != 2456))
        {
            throw new InvalidDataException("Mutually circular type-alias diagnostics diverged.");
        }

        // Non-generic interface with type arguments reports 2315 and returns the error type.
        SourceFile notGenericFile = ParseAndBind("interface I {} let v: I<string>;");
        Node notGenericVariable = SelectDeclaration(notGenericFile, NodeSelector.Variable);
        Checker notGenericChecker = NewChecker(Configs()[0], notGenericFile);
        CheckerType notGenericType = notGenericChecker.GetTypeOfSymbol(
            RequireSymbol(notGenericVariable, "notGenericVariable"));
        Diagnostic[] notGenericDiagnostics = notGenericChecker.GetDiagnosticsForFile(notGenericFile) ?? [];
        if (!ReferenceEquals(notGenericType, notGenericChecker.ErrorType) ||
            notGenericDiagnostics.Length != 1 ||
            notGenericDiagnostics[0].Code() != 2315)
        {
            throw new InvalidDataException("Non-generic interface type-argument diagnostic diverged.");
        }

        // typeof variable reference resolves through the value symbol and cache.
        SourceFile typeQueryFile = ParseAndBind("let x: string; let y: typeof x;");
        List<Node> typeQueryVariables = SelectDeclarations(typeQueryFile, Kind.VariableDeclaration);
        Checker typeQueryChecker = NewChecker(Configs()[0], typeQueryFile);
        CheckerType typeQueryResult = typeQueryChecker.GetTypeOfSymbol(
            RequireSymbol(typeQueryVariables[1], "typeQueryVariable"));
        Node queryNode = NodeAccessors.Type(typeQueryVariables[1])
            ?? throw new InvalidOperationException("Type-query variable has no type node.");
        Node queryName = NodeCasts.AsTypeQueryNode(queryNode).ExprName
            ?? throw new InvalidOperationException("Type query has no expression name.");
        if (!ReferenceEquals(typeQueryResult, typeQueryChecker.StringType) ||
            !ReferenceEquals(
                typeQueryChecker.SymbolNodeLinks.Get(queryName).ResolvedSymbol,
                RequireSymbol(typeQueryVariables[0], "typeQueryTarget")) ||
            (typeQueryChecker.GetDiagnosticsForFile(typeQueryFile)?.Length ?? 0) != 0)
        {
            throw new InvalidDataException("typeof variable resolution did not preserve symbol identity.");
        }

        return 13;
    }

    private static int VerifyGenericInterfaceTypeArguments()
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

        void CheckTypeScriptArityError(string source, int expectedCode, string expectedMessage)
        {
            SourceFile file = ParseAndBind(source);
            Node declaration = SelectDeclaration(file, NodeSelector.Variable);
            Symbol symbol = RequireSymbol(declaration, "generic interface arity");
            Checker checker = NewChecker(Configs()[0], file);
            CheckerType type = checker.GetTypeOfSymbol(symbol);
            Diagnostic[] diagnostics = checker.GetDiagnosticsForFile(file) ?? [];
            Check(
                ReferenceEquals(type, checker.ErrorType),
                $"Invalid generic interface arity did not return the shared error type for '{source}'.");
            Check(
                diagnostics.Length == 1 &&
                diagnostics[0].Code() == expectedCode &&
                diagnostics[0].Category() == Category.Error &&
                diagnostics[0].ToString() == expectedMessage,
                $"Generic interface arity diagnostic diverged for '{source}': count={diagnostics.Length}, " +
                $"actual={(diagnostics.Length > 0 ? $"{diagnostics[0].Code()}:{diagnostics[0]}" : "none")}.");
            Check(
                ReferenceEquals(checker.GetTypeOfSymbol(symbol), type) &&
                (checker.GetDiagnosticsForFile(file)?.Length ?? 0) == 1,
                $"Repeated generic interface resolution changed identity or duplicated diagnostics for '{source}'.");
        }

        CheckTypeScriptArityError(
            "interface Box<T> { value: T; } let x: Box;",
            2314,
            "Generic type 'Box<T>' requires 1 type argument(s).");
        CheckTypeScriptArityError(
            "interface Box<T> { value: T; } let x: Box<string, number>;",
            2314,
            "Generic type 'Box<T>' requires 1 type argument(s).");
        CheckTypeScriptArityError(
            "interface Pair<T, U> { first: T; second: U; } let x: Pair<string>;",
            2314,
            "Generic type 'Pair<T, U>' requires 2 type argument(s).");
        CheckTypeScriptArityError(
            "interface Pair<T, U = T> { first: T; second: U; } let x: Pair;",
            2707,
            "Generic type 'Pair<T, U>' requires between 1 and 2 type arguments.");
        CheckTypeScriptArityError(
            "interface Pair<T, U = T> { first: T; second: U; } let x: Pair<string, number, boolean>;",
            2707,
            "Generic type 'Pair<T, U>' requires between 1 and 2 type arguments.");

        SourceFile defaultFile = ParseAndBind(
            "interface Box<T = string> { value: T; } let a: Box; let b: Box<number>;");
        List<Node> defaultVariables = SelectDeclarations(defaultFile, Kind.VariableDeclaration);
        Checker defaultChecker = NewChecker(Configs()[0], defaultFile);
        CheckerType defaultBox = defaultChecker.GetTypeOfSymbol(
            RequireSymbol(defaultVariables[0], "default box"));
        CheckerType numberBox = defaultChecker.GetTypeOfSymbol(
            RequireSymbol(defaultVariables[1], "number box"));
        Check(
            defaultBox.Kind() == TypeKind.TypeReference &&
            defaultBox.AsTypeReference()!.ResolvedTypeArguments is { Length: 1 } defaultArguments &&
            ReferenceEquals(defaultArguments[0], defaultChecker.StringType) &&
            numberBox.Kind() == TypeKind.TypeReference &&
            numberBox.AsTypeReference()!.ResolvedTypeArguments is { Length: 1 } numberArguments &&
            ReferenceEquals(numberArguments[0], defaultChecker.NumberType) &&
            (defaultChecker.GetDiagnosticsForFile(defaultFile)?.Length ?? 0) == 0,
            "Defaulted interface type arguments did not fill from the declaration or explicit argument.");

        SourceFile partialFile = ParseAndBind(
            "interface Pair<T, U = T> { first: T; second: U; } let a: Pair<number>; let b: Pair<string, boolean>;");
        List<Node> partialVariables = SelectDeclarations(partialFile, Kind.VariableDeclaration);
        Checker partialChecker = NewChecker(Configs()[0], partialFile);
        CheckerType partialNumber = partialChecker.GetTypeOfSymbol(
            RequireSymbol(partialVariables[0], "partial pair number"));
        CheckerType partialMixed = partialChecker.GetTypeOfSymbol(
            RequireSymbol(partialVariables[1], "partial pair mixed"));
        Check(
            partialNumber.AsTypeReference()!.ResolvedTypeArguments is { Length: 2 } firstPair &&
            ReferenceEquals(firstPair[0], partialChecker.NumberType) &&
            ReferenceEquals(firstPair[1], partialChecker.NumberType) &&
            partialMixed.AsTypeReference()!.ResolvedTypeArguments is { Length: 2 } secondPair &&
            ReferenceEquals(secondPair[0], partialChecker.StringType) &&
            ReferenceEquals(secondPair[1], partialChecker.BooleanType) &&
            (partialChecker.GetDiagnosticsForFile(partialFile)?.Length ?? 0) == 0,
            "Partial interface defaults did not substitute earlier type arguments in declaration order.");

        SourceFile aliasDefaultFile = ParseAndBind("type Box<T = string> = T; let x: Box;");
        Checker aliasDefaultChecker = NewChecker(Configs()[0], aliasDefaultFile);
        CheckerType aliasDefaultType = aliasDefaultChecker.GetTypeOfSymbol(
            RequireSymbol(SelectDeclaration(aliasDefaultFile, NodeSelector.Variable), "default alias box"));
        Check(
            ReferenceEquals(aliasDefaultType, aliasDefaultChecker.StringType) &&
            (aliasDefaultChecker.GetDiagnosticsForFile(aliasDefaultFile)?.Length ?? 0) == 0,
            "Former unsupported defaulted type-alias sample did not resolve as a strict positive case.");

        SourceFile jsFile = ParseAndBindScript(
            "generic-interface-implicit",
            "interface Box<T = unknown> { value: T; } interface Empty<T = {}> { value: T; } " +
            "let a: Box; let b: Empty; let c: Box<string, number>;",
            ScriptKind.JS);
        List<Node> jsVariables = SelectDeclarations(jsFile, Kind.VariableDeclaration);
        Checker jsChecker = NewChecker(Configs()[0], jsFile);
        jsChecker.EmptyObjectType ??= jsChecker.NewObjectType(ObjectFlags.Anonymous, null);
        jsChecker.SetStructuredTypeMembers(jsChecker.EmptyObjectType, null, null, null, null);
        CheckerType jsUnknownDefault = jsChecker.GetTypeOfSymbol(RequireSymbol(jsVariables[0], "js unknown default"));
        CheckerType jsEmptyDefault = jsChecker.GetTypeOfSymbol(RequireSymbol(jsVariables[1], "js empty default"));
        CheckerType jsTooMany = jsChecker.GetTypeOfSymbol(RequireSymbol(jsVariables[2], "js too many"));
        CheckerType[]? jsUnknownArguments = jsUnknownDefault.AsTypeReference()?.ResolvedTypeArguments;
        CheckerType[]? jsEmptyArguments = jsEmptyDefault.AsTypeReference()?.ResolvedTypeArguments;
        CheckerType[]? jsTooManyArguments = jsTooMany.AsTypeReference()?.ResolvedTypeArguments;
        Check(
            jsUnknownArguments is { Length: 1 } &&
            ReferenceEquals(jsUnknownArguments[0], jsChecker.AnyType) &&
            jsEmptyArguments is { Length: 1 } &&
            ReferenceEquals(jsEmptyArguments[0], jsChecker.AnyType) &&
            jsTooManyArguments is { Length: 1 } &&
            ReferenceEquals(jsTooManyArguments[0], jsChecker.StringType) &&
            (jsChecker.GetDiagnosticsForFile(jsFile)?.Length ?? 0) == 0,
            "JavaScript implicit-any interface arguments did not suppress arity errors and fill or truncate as upstream: " +
            $"kinds={jsUnknownDefault.Kind()}/{jsEmptyDefault.Kind()}/{jsTooMany.Kind()}, " +
            $"counts={jsUnknownArguments?.Length ?? -1}/{jsEmptyArguments?.Length ?? -1}/{jsTooManyArguments?.Length ?? -1}, " +
            $"any={ReferenceEquals(jsUnknownArguments?.ElementAtOrDefault(0), jsChecker.AnyType)}/" +
            $"{ReferenceEquals(jsEmptyArguments?.ElementAtOrDefault(0), jsChecker.AnyType)}, " +
            $"string={ReferenceEquals(jsTooManyArguments?.ElementAtOrDefault(0), jsChecker.StringType)}, " +
            $"diags={jsChecker.GetDiagnosticsForFile(jsFile)?.Length ?? -1}.");

        SourceFile jsStrictFile = ParseAndBindScript(
            "generic-interface-strict-js",
            "interface Box<T> { value: T; } let a: Box; let b: Box<string, number>;",
            ScriptKind.JS);
        List<Node> jsStrictVariables = SelectDeclarations(jsStrictFile, Kind.VariableDeclaration);
        Checker jsStrictChecker = NewChecker(Configs()[0], jsStrictFile);
        jsStrictChecker.NoImplicitAny = true;
        CheckerType jsMissingType = jsStrictChecker.GetTypeOfSymbol(
            RequireSymbol(jsStrictVariables[0], "strict js missing"));
        CheckerType jsExtraType = jsStrictChecker.GetTypeOfSymbol(
            RequireSymbol(jsStrictVariables[1], "strict js extra"));
        Diagnostic[] jsStrictDiagnostics = jsStrictChecker.GetDiagnosticsForFile(jsStrictFile) ?? [];
        TextRange jsMissingRange = Binder.GetErrorRangeForNode(
            jsStrictFile,
            NodeAccessors.Type(jsStrictVariables[0])
                ?? throw new InvalidOperationException("JavaScript variable has no type node."));
        Check(
            jsMissingType.Kind() == TypeKind.TypeReference &&
            jsMissingType.AsTypeReference()!.ResolvedTypeArguments is { Length: 1 } jsMissingArguments &&
            ReferenceEquals(jsMissingArguments[0], jsStrictChecker.AnyType) &&
            jsExtraType.Kind() == TypeKind.TypeReference &&
            jsExtraType.AsTypeReference()!.ResolvedTypeArguments is { Length: 1 } jsExtraArguments &&
            ReferenceEquals(jsExtraArguments[0], jsStrictChecker.StringType) &&
            jsStrictDiagnostics.Length == 2 &&
            jsStrictDiagnostics.All(diagnostic =>
                diagnostic.Code() == 2314 &&
                diagnostic.ToString() == "Generic type 'Box<T>' requires 1 type argument(s).") &&
            jsStrictDiagnostics[0].Pos() == jsMissingRange.Pos &&
            jsStrictDiagnostics[0].End() == jsMissingRange.End,
            "JavaScript noImplicitAny interface arity errors did not report and keep permissive references as upstream.");

        SourceFile jsHeritageFile = ParseAndBindScript(
            "generic-interface-heritage-js",
            "interface Box<T> {} class C extends Box {}",
            ScriptKind.JS);
        List<Node> jsHeritageNodes = SelectDeclarations(jsHeritageFile, Kind.ExpressionWithTypeArguments);
        Checker jsHeritageChecker = NewChecker(Configs()[0], jsHeritageFile);
        jsHeritageChecker.NoImplicitAny = true;
        CheckerType jsHeritageType = jsHeritageChecker.GetTypeFromTypeNode(jsHeritageNodes.Single());
        Diagnostic[] jsHeritageDiagnostics = jsHeritageChecker.GetDiagnosticsForFile(jsHeritageFile) ?? [];
        CheckerType[]? jsHeritageArguments = jsHeritageType.AsTypeReference()?.ResolvedTypeArguments;
        Check(
            jsHeritageType.Kind() == TypeKind.TypeReference &&
            jsHeritageArguments is { Length: 1 } &&
            ReferenceEquals(jsHeritageArguments[0], jsHeritageChecker.AnyType) &&
            jsHeritageDiagnostics.Length == 1 &&
            jsHeritageDiagnostics[0].Code() == 8026 &&
            jsHeritageDiagnostics[0].ToString() ==
                "Expected Box<T> type arguments; provide these with an '@extends' tag.",
            "JavaScript heritage generic arity did not report TS8026 and keep the fallback reference: " +
            $"kind={jsHeritageType.Kind()}, argCount={jsHeritageArguments?.Length ?? -1}, " +
            $"any={ReferenceEquals(jsHeritageArguments?.ElementAtOrDefault(0), jsHeritageChecker.AnyType)}, " +
            $"diagCount={jsHeritageDiagnostics.Length}, " +
            $"diag={(jsHeritageDiagnostics.Length > 0 ? $"{jsHeritageDiagnostics[0].Code()}:{jsHeritageDiagnostics[0]}" : "none")}.");

        SourceFile jsOptionalHeritageFile = ParseAndBindScript(
            "generic-interface-optional-heritage-js",
            "interface Pair<T, U = T> {} class D extends Pair {}",
            ScriptKind.JS);
        List<Node> jsOptionalHeritageNodes = SelectDeclarations(
            jsOptionalHeritageFile,
            Kind.ExpressionWithTypeArguments);
        Checker jsOptionalHeritageChecker = NewChecker(Configs()[0], jsOptionalHeritageFile);
        jsOptionalHeritageChecker.NoImplicitAny = true;
        _ = jsOptionalHeritageChecker.GetTypeFromTypeNode(jsOptionalHeritageNodes.Single());
        Diagnostic[] jsOptionalHeritageDiagnostics =
            jsOptionalHeritageChecker.GetDiagnosticsForFile(jsOptionalHeritageFile) ?? [];
        Check(
            jsOptionalHeritageDiagnostics.Length == 1 &&
            jsOptionalHeritageDiagnostics[0].Code() == 8027 &&
            jsOptionalHeritageDiagnostics[0].ToString() ==
                "Expected Pair<T, U>-1 type arguments; provide these with an '@extends' tag.",
            "JavaScript heritage defaulted generic arity did not report TS8027.");

        SourceFile jsImplicitHeritageFile = ParseAndBindScript(
            "generic-interface-implicit-heritage-js",
            "interface Box<T> {} class C extends Box {}",
            ScriptKind.JS);
        List<Node> jsImplicitHeritageNodes = SelectDeclarations(
            jsImplicitHeritageFile,
            Kind.ExpressionWithTypeArguments);
        Checker jsImplicitHeritageChecker = NewChecker(Configs()[0], jsImplicitHeritageFile);
        CheckerType jsImplicitHeritageType =
            jsImplicitHeritageChecker.GetTypeFromTypeNode(jsImplicitHeritageNodes.Single());
        Check(
            jsImplicitHeritageType.AsTypeReference()!.ResolvedTypeArguments is { Length: 1 } implicitArguments &&
            ReferenceEquals(implicitArguments[0], jsImplicitHeritageChecker.AnyType) &&
            (jsImplicitHeritageChecker.GetDiagnosticsForFile(jsImplicitHeritageFile)?.Length ?? 0) == 0,
            "JavaScript implicit-any heritage arity did not suppress diagnostics and fill any.");

        return checks;
    }

    private static int VerifyFunctionAndInterfaceResolution()
    {
        // Ordinary annotated function: cached anonymous type, call signature, parameters, and return type.
        SourceFile functionFile = ParseAndBind(
            "function add(a: string, b?: number): boolean { return true; }");
        Node functionDeclaration = SelectDeclaration(functionFile, NodeSelector.Function);
        Symbol functionSymbol = RequireSymbol(functionDeclaration, "add");
        Checker functionChecker = NewChecker(Configs()[0], functionFile);
        uint functionBaseCount = functionChecker.TypeCount;
        CheckerType functionType = functionChecker.GetTypeOfSymbol(functionSymbol);
        ValueSymbolLinks? functionLinks = functionChecker.ValueSymbolLinks.TryGet(functionSymbol);
        if (!ReferenceEquals(functionType, functionLinks?.ResolvedType) ||
            functionType.Kind() != TypeKind.Object ||
            (functionType.ObjectFlags() & ObjectFlags.Anonymous) == 0 ||
            functionChecker.TypeCount != functionBaseCount + 1)
        {
            throw new InvalidDataException(
                "Annotated function symbol did not resolve to one cached anonymous object type.");
        }

        Signature[]? functionSignatures = functionChecker.GetSignaturesOfType(
            functionType,
            SignatureKind.Call);
        if (functionSignatures is not { Length: 1 } ||
            !ReferenceEquals(functionSignatures[0], functionChecker.GetSignatureFromDeclaration(functionDeclaration)))
        {
            throw new InvalidDataException(
                "Annotated function call signature did not reuse GetSignatureFromDeclaration.");
        }

        Signature functionSignature = functionSignatures[0];
        Symbol[] functionParameters = functionSignature.Parameters() ?? [];
        CheckerType optionalParameterType = functionParameters.Length == 2
            ? functionChecker.GetTypeOfParameter(functionParameters[1])
            : throw new InvalidDataException("Annotated function signature lost its parameters.");
        if (functionSignature.MinArgumentCount() != 1 ||
            !ReferenceEquals(
                functionChecker.GetTypeOfParameter(functionParameters[0]),
                functionChecker.StringType) ||
            (optionalParameterType.Flags() & TypeFlags.Union) == 0 ||
            optionalParameterType.Types() is not { Length: 2 } optionalTypes ||
            (!optionalTypes.Any(type => ReferenceEquals(type, functionChecker.UndefinedType!)) ||
             !optionalTypes.Any(type => ReferenceEquals(type, functionChecker.NumberType))) ||
            !ReferenceEquals(
                functionChecker.GetReturnTypeOfSignature(functionSignature),
                functionChecker.BooleanType) ||
            (functionChecker.GetDiagnosticsForFile(functionFile)?.Length ?? 0) != 0)
        {
            throw new InvalidDataException(
                "Annotated function parameter and return types diverged from upstream.");
        }

        uint functionTypeCount = functionChecker.TypeCount;
        uint functionSignatureCount = functionChecker.SignatureCount;
        if (!ReferenceEquals(functionChecker.GetTypeOfSymbol(functionSymbol), functionType) ||
            !ReferenceEquals(
                functionChecker.GetSignaturesOfType(functionType, SignatureKind.Call)![0],
                functionSignature) ||
            !ReferenceEquals(
                functionChecker.GetReturnTypeOfSignature(functionSignature),
                functionChecker.BooleanType) ||
            functionChecker.TypeCount != functionTypeCount ||
            functionChecker.SignatureCount != functionSignatureCount)
        {
            throw new InvalidDataException(
                "Repeated function symbol, signature, and return-type queries changed cache identity.");
        }

        // Interface: real declared type, member table, method signature, and cached member lookups.
        SourceFile interfaceFile = ParseAndBind(
            "interface I { value: string; tag?: string; method(a: number, b?: boolean): string; }");
        Node interfaceDeclaration = SelectDeclaration(interfaceFile, NodeSelector.Interface);
        Symbol interfaceSymbol = RequireSymbol(interfaceDeclaration, "I");
        Checker interfaceChecker = NewChecker(Configs()[0], interfaceFile);
        CheckerType declaredInterface = interfaceChecker.GetDeclaredTypeOfSymbol(interfaceSymbol);
        Symbol[]? interfaceMembers = interfaceChecker.GetPropertiesOfType(declaredInterface);
        if (declaredInterface.Kind() != TypeKind.Interface ||
            interfaceMembers is not { Length: 3 } ||
            interfaceMembers[0].Name() != "value" ||
            interfaceMembers[1].Name() != "tag" ||
            interfaceMembers[2].Name() != "method" ||
            !ReferenceEquals(interfaceChecker.GetPropertyOfType(declaredInterface, "method"), interfaceMembers[2]) ||
            !ReferenceEquals(interfaceChecker.GetDeclaredTypeOfSymbol(interfaceSymbol), declaredInterface))
        {
            throw new InvalidDataException(
                "Interface declared type and member table did not preserve upstream identity and order.");
        }

        CheckerType valueType = interfaceChecker.GetTypeOfSymbol(interfaceMembers[0]);
        CheckerType tagType = interfaceChecker.GetTypeOfSymbol(interfaceMembers[1]);
        CheckerType methodType = interfaceChecker.GetTypeOfSymbol(interfaceMembers[2]);
        Signature[]? methodSignatures = interfaceChecker.GetSignaturesOfType(methodType, SignatureKind.Call);
        if (!ReferenceEquals(valueType, interfaceChecker.StringType) ||
            (tagType.Flags() & TypeFlags.Union) == 0 ||
            methodSignatures is not { Length: 1 } ||
            (interfaceChecker.GetSignaturesOfType(declaredInterface, SignatureKind.Call)?.Length ?? 0) != 0)
        {
            throw new InvalidDataException(
                "Interface property and method member types did not resolve through structured members.");
        }

        Signature methodSignature = methodSignatures[0];
        Symbol[] methodParameters = methodSignature.Parameters() ?? [];
        CheckerType methodOptionalParameter = methodParameters.Length == 2
            ? interfaceChecker.GetTypeOfParameter(methodParameters[1])
            : throw new InvalidDataException("Interface method signature lost its parameters.");
        if (methodSignature.MinArgumentCount() != 1 ||
            !ReferenceEquals(
                interfaceChecker.GetTypeOfParameter(methodParameters[0]),
                interfaceChecker.NumberType) ||
            (methodOptionalParameter.Flags() & TypeFlags.Union) == 0 ||
            !ReferenceEquals(
                interfaceChecker.GetReturnTypeOfSignature(methodSignature),
                interfaceChecker.StringType) ||
            (interfaceChecker.GetDiagnosticsForFile(interfaceFile)?.Length ?? 0) != 0)
        {
            throw new InvalidDataException(
                "Interface method parameter and return types diverged from upstream.");
        }

        uint interfaceTypeCount = interfaceChecker.TypeCount;
        uint interfaceSignatureCount = interfaceChecker.SignatureCount;
        if (!ReferenceEquals(interfaceChecker.GetTypeOfSymbol(interfaceMembers[2]), methodType) ||
            !ReferenceEquals(
                interfaceChecker.GetSignaturesOfType(methodType, SignatureKind.Call)![0],
                methodSignature) ||
            interfaceChecker.TypeCount != interfaceTypeCount ||
            interfaceChecker.SignatureCount != interfaceSignatureCount)
        {
            throw new InvalidDataException(
                "Repeated interface member and signature queries changed cache identity.");
        }

        // Callable interface: declared call signatures come from the shared signature declaration path.
        SourceFile callableFile = ParseAndBind("interface C { (x: string): number; }");
        Node callableDeclaration = SelectDeclaration(callableFile, NodeSelector.Interface);
        Symbol callableSymbol = RequireSymbol(callableDeclaration, "C");
        Checker callableChecker = NewChecker(Configs()[0], callableFile);
        CheckerType callableType = callableChecker.GetDeclaredTypeOfSymbol(callableSymbol);
        Signature[]? callableSignatures = callableChecker.GetSignaturesOfType(callableType, SignatureKind.Call);
        if (callableSignatures is not { Length: 1 } ||
            !ReferenceEquals(callableSignatures[0], callableChecker.GetSignaturesOfType(callableType, SignatureKind.Call)![0]) ||
            callableSignatures[0].Parameters() is not { Length: 1 } callableParameters ||
            !ReferenceEquals(callableChecker.GetTypeOfParameter(callableParameters[0]), callableChecker.StringType) ||
            !ReferenceEquals(
                callableChecker.GetReturnTypeOfSignature(callableSignatures[0]),
                callableChecker.NumberType) ||
            (callableChecker.GetDiagnosticsForFile(callableFile)?.Length ?? 0) != 0)
        {
            throw new InvalidDataException(
                "Callable interface signature did not resolve through declared call signatures.");
        }

        // Missing annotations in signatures share diagnostics and error caching with variable references.
        SourceFile missingFile = ParseAndBind("function bad(a: Missing): void {}");
        Node badDeclaration = SelectDeclaration(missingFile, NodeSelector.Function);
        Symbol badSymbol = RequireSymbol(badDeclaration, "bad");
        Checker missingChecker = NewChecker(Configs()[0], missingFile);
        CheckerType badType = missingChecker.GetTypeOfSymbol(badSymbol);
        Signature[]? badSignatures = missingChecker.GetSignaturesOfType(badType, SignatureKind.Call);
        CheckerType missingParameterType = badSignatures is { Length: 1 } &&
            badSignatures[0].Parameters() is { Length: 1 } badParameters
                ? missingChecker.GetTypeOfParameter(badParameters[0])
                : throw new InvalidDataException("Missing-type function signature lost its parameter.");
        Diagnostic[] missingDiagnostics = missingChecker.GetDiagnosticsForFile(missingFile) ?? [];
        if (missingParameterType.AsIntrinsicType().IntrinsicName() != "error" ||
            missingParameterType.Alias() is null ||
            missingDiagnostics.Length != 1 ||
            missingDiagnostics[0].Code() != 2304)
        {
            throw new InvalidDataException(
                "Missing signature annotation did not return the cached aliased error type and one diagnostic.");
        }

        // Return-type body inference remains outside this slice and must not cache partial state.
        SourceFile inferredFile = ParseAndBind("function inferred() { return 1; }");
        Node inferredDeclaration = SelectDeclaration(inferredFile, NodeSelector.Function);
        Symbol inferredSymbol = RequireSymbol(inferredDeclaration, "inferred");
        Checker inferredChecker = NewChecker(Configs()[0], inferredFile);
        CheckerType inferredType = inferredChecker.GetTypeOfSymbol(inferredSymbol);
        Signature[]? inferredSignatures = inferredChecker.GetSignaturesOfType(inferredType, SignatureKind.Call);
        if (inferredSignatures is not { Length: 1 })
        {
            throw new InvalidDataException("Unannotated function did not produce a call signature.");
        }

        ExpectUnsupported(
            () => inferredChecker.GetReturnTypeOfSignature(inferredSignatures[0]),
            "getReturnTypeFromBody");
        if (inferredSignatures[0].ResolvedReturnType is not null)
        {
            throw new InvalidDataException(
                "Unsupported body return inference cached a resolved return type.");
        }

        return 7;
    }

    private static int VerifyModuleAndEnumResolution()
    {
        // Numeric enum: declared union, anonymous value type, members, and numeric index info.
        SourceFile enumFile = ParseAndBind("enum E { A, B = 5, C }");
        Node enumDeclaration = SelectDeclaration(enumFile, NodeSelector.Enum);
        Symbol enumSymbol = RequireSymbol(enumDeclaration, "E");
        Checker enumChecker = NewChecker(Configs()[0], enumFile);
        CheckerType enumDeclared = enumChecker.GetDeclaredTypeOfSymbol(enumSymbol);
        CheckerType enumValue = enumChecker.GetTypeOfSymbol(enumSymbol);
        Symbol[]? enumMembers = enumChecker.GetPropertiesOfType(enumValue);
        IndexInfo[]? enumIndexInfos = enumChecker.GetIndexInfosOfType(enumValue);
        if (enumValue.Kind() != TypeKind.Object ||
            (enumValue.ObjectFlags() & (ObjectFlags.Anonymous | ObjectFlags.MembersResolved)) !=
                (ObjectFlags.Anonymous | ObjectFlags.MembersResolved) ||
            (enumDeclared.Flags() & TypeFlags.EnumLiteral) == 0 ||
            enumDeclared.Alias() is null ||
            enumMembers is not { Length: 3 } ||
            enumMembers[0].Name() != "A" ||
            enumMembers[1].Name() != "B" ||
            enumMembers[2].Name() != "C" ||
            enumIndexInfos is not { Length: 1 } ||
            !ReferenceEquals(enumIndexInfos[0].KeyTypeData, enumChecker.NumberType) ||
            !ReferenceEquals(enumIndexInfos[0].ValueTypeData, enumChecker.StringType) ||
            !enumIndexInfos[0].IsReadonlyData ||
            enumIndexInfos[0].DeclarationData is not null ||
            (enumChecker.GetDiagnosticsForFile(enumFile)?.Length ?? 0) != 0)
        {
            throw new InvalidDataException(
                "Numeric enum did not resolve declared type, exports, and readonly number index info.");
        }

        foreach (Symbol member in enumMembers)
        {
            CheckerType memberType = enumChecker.GetTypeOfSymbol(member);
            CheckerType memberDeclared = enumChecker.GetDeclaredTypeOfSymbol(member);
            if ((member.Flags() & SymbolFlags.EnumMember) == 0 ||
                (memberType.Flags() & TypeFlags.EnumLiteral) == 0 ||
                !ReferenceEquals(memberType, memberDeclared) ||
                memberType.Alias() is not null)
            {
                throw new InvalidDataException(
                    "Numeric enum member type did not reuse its fresh literal declared type cache.");
            }
        }

        // String enum: declared type and members remain cached while numeric index info is absent.
        SourceFile stringEnumFile = ParseAndBind("enum S { A = \"a\", B = \"b\" }");
        Node stringEnumDeclaration = SelectDeclaration(stringEnumFile, NodeSelector.Enum);
        Symbol stringEnumSymbol = RequireSymbol(stringEnumDeclaration, "S");
        Checker stringEnumChecker = NewChecker(Configs()[0], stringEnumFile);
        CheckerType stringEnumDeclared = stringEnumChecker.GetDeclaredTypeOfSymbol(stringEnumSymbol);
        CheckerType stringEnumValue = stringEnumChecker.GetTypeOfSymbol(stringEnumSymbol);
        Symbol[]? stringEnumMembers = stringEnumChecker.GetPropertiesOfType(stringEnumValue);
        IndexInfo[]? stringEnumIndexInfos = stringEnumChecker.GetIndexInfosOfType(stringEnumValue);
        if ((stringEnumDeclared.Flags() & TypeFlags.EnumLiteral) == 0 ||
            stringEnumMembers is not { Length: 2 } ||
            stringEnumMembers[0].Name() != "A" ||
            stringEnumMembers[1].Name() != "B" ||
            (stringEnumIndexInfos is not null && stringEnumIndexInfos.Length != 0) ||
            (stringEnumChecker.GetTypeOfSymbol(stringEnumMembers[0]).Flags() & TypeFlags.EnumLiteral) == 0 ||
            !ReferenceEquals(
                stringEnumChecker.GetTypeOfSymbol(stringEnumMembers[0]),
                stringEnumChecker.GetDeclaredTypeOfSymbol(stringEnumMembers[0])) ||
            !ReferenceEquals(stringEnumChecker.GetTypeOfSymbol(stringEnumSymbol), stringEnumValue) ||
            (stringEnumChecker.GetDiagnosticsForFile(stringEnumFile)?.Length ?? 0) != 0)
        {
            throw new InvalidDataException(
                "String enum did not preserve declared/member identity or omit numeric index info.");
        }

        // Namespace module: exports include variables, functions, enums, and nested modules.
        SourceFile moduleFile = ParseAndBind(
            "namespace N { export const v: number; export enum E { A, B = 2 } " +
            "export function f(x: string): number { return 1; } " +
            "export namespace Inner { export const z: string; } }");
        Node moduleDeclaration = SelectDeclaration(moduleFile, NodeSelector.Module);
        Symbol moduleSymbol = RequireSymbol(moduleDeclaration, "N");
        Checker moduleChecker = NewChecker(Configs()[0], moduleFile);
        CheckerType moduleType = moduleChecker.GetTypeOfSymbol(moduleSymbol);
        Symbol[]? moduleProperties = moduleChecker.GetPropertiesOfType(moduleType);
        if (moduleType.Kind() != TypeKind.Object ||
            moduleProperties is not { Length: 4 } ||
            moduleProperties[0].Name() != "v" ||
            moduleProperties[1].Name() != "E" ||
            moduleProperties[2].Name() != "f" ||
            moduleProperties[3].Name() != "Inner" ||
            !ReferenceEquals(moduleChecker.GetPropertyOfType(moduleType, "f"), moduleProperties[2]) ||
            !ReferenceEquals(moduleChecker.GetTypeOfSymbol(moduleSymbol), moduleType) ||
            !ReferenceEquals(moduleChecker.GetTypeOfSymbol(moduleProperties[0]), moduleChecker.NumberType))
        {
            throw new InvalidDataException(
                "Namespace module exports did not resolve to ordered structured members.");
        }

        CheckerType exportedFunctionType = moduleChecker.GetTypeOfSymbol(moduleProperties[2]);
        Signature[]? exportedFunctionSignatures = moduleChecker.GetSignaturesOfType(
            exportedFunctionType,
            SignatureKind.Call);
        CheckerType exportedEnumType = moduleChecker.GetTypeOfSymbol(moduleProperties[1]);
        Symbol[]? exportedEnumMembers = moduleChecker.GetPropertiesOfType(exportedEnumType);
        CheckerType exportedInnerType = moduleChecker.GetTypeOfSymbol(moduleProperties[3]);
        Symbol[]? exportedInnerProperties = moduleChecker.GetPropertiesOfType(exportedInnerType);
        if (exportedFunctionSignatures is not { Length: 1 } ||
            exportedFunctionSignatures[0].Parameters() is not { Length: 1 } exportedParameters ||
            !ReferenceEquals(
                moduleChecker.GetTypeOfParameter(exportedParameters[0]),
                moduleChecker.StringType) ||
            !ReferenceEquals(
                moduleChecker.GetReturnTypeOfSignature(exportedFunctionSignatures[0]),
                moduleChecker.NumberType) ||
            exportedEnumMembers is not { Length: 2 } ||
            exportedEnumMembers[0].Name() != "A" ||
            exportedEnumMembers[1].Name() != "B" ||
            exportedInnerProperties is not { Length: 1 } ||
            exportedInnerProperties[0].Name() != "z" ||
            !ReferenceEquals(
                moduleChecker.GetTypeOfSymbol(exportedInnerProperties[0]),
                moduleChecker.StringType) ||
            (moduleChecker.GetDiagnosticsForFile(moduleFile)?.Length ?? 0) != 0)
        {
            throw new InvalidDataException(
                "Namespace module nested enum, function, or module member type diverged.");
        }

        // Shorthand ambient modules return any; body-bearing ambient modules expose exports.
        SourceFile shorthandFile = ParseAndBind("declare module \"shorthand\"");
        Node shorthandDeclaration = SelectDeclaration(shorthandFile, NodeSelector.Module);
        Symbol shorthandSymbol = RequireSymbol(shorthandDeclaration, "shorthand");
        Checker shorthandChecker = NewChecker(Configs()[0]);
        CheckerType shorthandType = shorthandChecker.GetTypeOfSymbol(shorthandSymbol);
        ValueSymbolLinks? shorthandLinks = shorthandChecker.ValueSymbolLinks.TryGet(shorthandSymbol);
        if (!ReferenceEquals(shorthandType, shorthandChecker.AnyType) ||
            shorthandLinks is null ||
            !ReferenceEquals(shorthandLinks.ResolvedType, shorthandChecker.AnyType) ||
            !ReferenceEquals(shorthandChecker.GetTypeOfSymbol(shorthandSymbol), shorthandType))
        {
            throw new InvalidDataException("Shorthand ambient module did not cache the any type.");
        }

        SourceFile ambientFile = ParseAndBind(
            "declare module \"ambient\" { export const x: number; export enum E { A } }");
        Node ambientDeclaration = SelectDeclaration(ambientFile, NodeSelector.Module);
        Symbol ambientSymbol = RequireSymbol(ambientDeclaration, "ambient");
        Checker ambientChecker = NewChecker(Configs()[0]);
        CheckerType ambientType = ambientChecker.GetTypeOfSymbol(ambientSymbol);
        Symbol[]? ambientProperties = ambientChecker.GetPropertiesOfType(ambientType);
        if (ambientProperties is not { Length: 2 } ||
            ambientProperties[0].Name() != "x" ||
            ambientProperties[1].Name() != "E" ||
            !ReferenceEquals(ambientChecker.GetTypeOfSymbol(ambientProperties[0]), ambientChecker.NumberType) ||
            (ambientChecker.GetPropertiesOfType(ambientChecker.GetTypeOfSymbol(ambientProperties[1]))?.Length ?? 0) != 1 ||
            (ambientChecker.GetDiagnosticsForFile(ambientFile)?.Length ?? 0) != 0)
        {
            throw new InvalidDataException(
                "Body-bearing ambient module did not resolve its exported members.");
        }

        // Same-file enum/namespace and function/namespace merges expose combined exports.
        SourceFile mergedEnumFile = ParseAndBind(
            "enum M { A } namespace M { export const z: string; }");
        Node mergedEnumDeclaration = SelectDeclaration(mergedEnumFile, NodeSelector.Enum);
        Symbol mergedEnumRaw = RequireSymbol(mergedEnumDeclaration, "M");
        Checker mergedEnumChecker = NewChecker(Configs()[0], mergedEnumFile);
        Symbol mergedEnumSymbol = mergedEnumChecker.GetMergedSymbol(mergedEnumRaw) ?? mergedEnumRaw;
        CheckerType mergedEnumType = mergedEnumChecker.GetTypeOfSymbol(mergedEnumSymbol);
        Symbol[]? mergedEnumProperties = mergedEnumChecker.GetPropertiesOfType(mergedEnumType);
        if ((mergedEnumSymbol.Flags() & (SymbolFlags.Enum | SymbolFlags.ValueModule)) !=
                (SymbolFlags.RegularEnum | SymbolFlags.ValueModule) ||
            mergedEnumSymbol.Declarations() is not { Length: 2 } ||
            mergedEnumProperties is not { Length: 2 } ||
            mergedEnumProperties[0].Name() != "A" ||
            mergedEnumProperties[1].Name() != "z" ||
            !ReferenceEquals(
                mergedEnumChecker.GetTypeOfSymbol(mergedEnumProperties[1]),
                mergedEnumChecker.StringType) ||
            (mergedEnumChecker.GetDiagnosticsForFile(mergedEnumFile)?.Length ?? 0) != 0)
        {
            throw new InvalidDataException(
                "Merged enum and namespace symbol did not expose combined exports.");
        }

        SourceFile mergedFunctionFile = ParseAndBind(
            "function f(x: string): number { return 1; } namespace f { export const z: string; }");
        Node mergedFunctionDeclaration = SelectDeclaration(mergedFunctionFile, NodeSelector.Function);
        Symbol mergedFunctionRaw = RequireSymbol(mergedFunctionDeclaration, "f");
        Checker mergedFunctionChecker = NewChecker(Configs()[0], mergedFunctionFile);
        Symbol mergedFunctionSymbol = mergedFunctionChecker.GetMergedSymbol(mergedFunctionRaw) ?? mergedFunctionRaw;
        CheckerType mergedFunctionType = mergedFunctionChecker.GetTypeOfSymbol(mergedFunctionSymbol);
        Symbol[]? mergedFunctionProperties = mergedFunctionChecker.GetPropertiesOfType(mergedFunctionType);
        Signature[]? mergedFunctionSignatures = mergedFunctionChecker.GetSignaturesOfType(
            mergedFunctionType,
            SignatureKind.Call);
        if ((mergedFunctionSymbol.Flags() & (SymbolFlags.Function | SymbolFlags.ValueModule)) !=
                (SymbolFlags.Function | SymbolFlags.ValueModule) ||
            mergedFunctionSymbol.Declarations() is not { Length: 2 } ||
            mergedFunctionProperties is not { Length: 1 } ||
            mergedFunctionProperties[0].Name() != "z" ||
            !ReferenceEquals(
                mergedFunctionChecker.GetTypeOfSymbol(mergedFunctionProperties[0]),
                mergedFunctionChecker.StringType) ||
            mergedFunctionSignatures is not { Length: 1 } ||
            (mergedFunctionChecker.GetDiagnosticsForFile(mergedFunctionFile)?.Length ?? 0) != 0)
        {
            throw new InvalidDataException(
                "Merged function and namespace symbol lost exports or call signatures.");
        }

        return 6;
    }

    private static int VerifyClassAndInterfaceDeclarations()
    {
        // Class declared type always carries a this type and the Class object flag.
        SourceFile classFile = ParseAndBind("class C {} let v: C;");
        Node classDeclaration = SelectDeclaration(classFile, NodeSelector.Class);
        Symbol classSymbol = RequireSymbol(classDeclaration, "C");
        Checker classChecker = NewChecker(Configs()[0], classFile);
        CheckerType classDeclared = classChecker.GetDeclaredTypeOfSymbol(classSymbol);
        InterfaceType classInterface = classDeclared.AsInterfaceType()
            ?? throw new InvalidDataException("Class declared type is not an interface type.");
        List<Node> classVariables = SelectDeclarations(classFile, Kind.VariableDeclaration);
        CheckerType classReference = classChecker.GetTypeOfSymbol(
            RequireSymbol(classVariables[0], "C variable"));
        if (classDeclared.Kind() != TypeKind.Interface ||
            (classDeclared.ObjectFlags() & (ObjectFlags.Class | ObjectFlags.Reference)) !=
                (ObjectFlags.Class | ObjectFlags.Reference) ||
            classInterface.ThisTypeData is null ||
            classInterface.AllTypeParameters is not { Length: 1 } ||
            classInterface.OuterTypeParameterCount != 0 ||
            (classInterface.LocalTypeParameters()?.Length ?? 0) != 0 ||
            (classInterface.ResolvedTypeArguments?.Length ?? 0) != 0 ||
            !ReferenceEquals(classInterface.TargetData, classDeclared) ||
            !ReferenceEquals(classReference, classDeclared) ||
            !ReferenceEquals(classChecker.GetDeclaredTypeOfSymbol(classSymbol), classDeclared) ||
            (classChecker.GetDiagnosticsForFile(classFile)?.Length ?? 0) != 0)
        {
            throw new InvalidDataException(
                "Class declared type did not preserve its this type, identity, and reference cache.");
        }

        // Generic class reference with exact arguments targets the declared class type.
        SourceFile genericClassFile = ParseAndBind("class Box<T> {} let v: Box<string>;");
        Node genericClassDeclaration = SelectDeclaration(genericClassFile, NodeSelector.Class);
        Symbol genericClassSymbol = RequireSymbol(genericClassDeclaration, "Box");
        List<Node> genericClassVariables = SelectDeclarations(genericClassFile, Kind.VariableDeclaration);
        Checker genericClassChecker = NewChecker(Configs()[0], genericClassFile);
        CheckerType genericClassDeclared = genericClassChecker.GetDeclaredTypeOfSymbol(genericClassSymbol);
        CheckerType genericClassReference = genericClassChecker.GetTypeOfSymbol(
            RequireSymbol(genericClassVariables[0], "Box variable"));
        InterfaceType genericDeclaredInterface = genericClassDeclared.AsInterfaceType()
            ?? throw new InvalidDataException("Generic class declared type is not an interface type.");
        if (genericClassReference.Kind() != TypeKind.TypeReference ||
            (genericClassReference.ObjectFlags() & (ObjectFlags.Reference | ObjectFlags.FromTypeNode)) !=
                (ObjectFlags.Reference | ObjectFlags.FromTypeNode) ||
            !ReferenceEquals(genericClassReference.AsTypeReference()!.TargetData, genericClassDeclared) ||
            genericClassReference.AsTypeReference()!.ResolvedTypeArguments is not { Length: 1 } classArguments ||
            !ReferenceEquals(classArguments[0], genericClassChecker.StringType) ||
            genericDeclaredInterface.AllTypeParameters is not { Length: 2 } ||
            (genericDeclaredInterface.LocalTypeParameters()?.Length ?? 0) != 1 ||
            genericDeclaredInterface.ThisTypeData is null ||
            (genericClassChecker.GetDiagnosticsForFile(genericClassFile)?.Length ?? 0) != 0)
        {
            throw new InvalidDataException(
                "Generic class reference did not instantiate the declared class type as upstream.");
        }

        // Type arguments on a non-generic class produce TS2315 and cache the error type.
        SourceFile invalidClassFile = ParseAndBind("class C {} let v: C<string>;");
        Node invalidClassVariable = SelectDeclaration(invalidClassFile, NodeSelector.Variable);
        Symbol invalidClassVariableSymbol = RequireSymbol(invalidClassVariable, "invalid class variable");
        Checker invalidClassChecker = NewChecker(Configs()[0], invalidClassFile);
        CheckerType invalidClassType = invalidClassChecker.GetTypeOfSymbol(invalidClassVariableSymbol);
        Diagnostic[] invalidClassDiagnostics = invalidClassChecker.GetDiagnosticsForFile(invalidClassFile) ?? [];
        _ = invalidClassChecker.GetTypeOfSymbol(invalidClassVariableSymbol);
        if (!ReferenceEquals(invalidClassType, invalidClassChecker.ErrorType) ||
            invalidClassDiagnostics.Length != 1 ||
            invalidClassDiagnostics[0].Code() != 2315 ||
            (invalidClassChecker.GetDiagnosticsForFile(invalidClassFile)?.Length ?? 0) != 1)
        {
            throw new InvalidDataException(
                "Non-generic class reference did not emit one deduplicated TS2315 diagnostic.");
        }

        // Thisless interface heritage stays thisless and uses the shared declared-type cache.
        SourceFile heritageFile = ParseAndBind(
            "interface A {} interface B {} interface D extends A, B {} let v: D;");
        Node heritageDeclaration = SelectDeclaration(heritageFile, NodeSelector.LastInterface);
        Symbol heritageSymbol = RequireSymbol(heritageDeclaration, "D");
        Checker heritageChecker = NewChecker(Configs()[0], heritageFile);
        CheckerType heritageType = heritageChecker.GetDeclaredTypeOfSymbol(heritageSymbol);
        InterfaceType heritageInterface = heritageType.AsInterfaceType()
            ?? throw new InvalidDataException("Interface heritage declared type is not an interface type.");
        if (heritageType.ObjectFlags() != ObjectFlags.Interface ||
            heritageInterface.ThisTypeData is not null ||
            heritageInterface.AllTypeParameters is not null ||
            heritageInterface.OuterTypeParameterCount != 0 ||
            !ReferenceEquals(heritageChecker.GetDeclaredTypeOfSymbol(heritageSymbol), heritageType) ||
            (heritageChecker.GetDiagnosticsForFile(heritageFile)?.Length ?? 0) != 0)
        {
            throw new InvalidDataException(
                "Thisless interface heritage unexpectedly allocated a this type or changed flags.");
        }

        // Interface heritage propagates this-type presence from base declarations.
        SourceFile thisHeritageFile = ParseAndBind(
            "interface B { clone(): this; } interface D extends B {} let v: D;");
        Node baseDeclaration = SelectDeclaration(thisHeritageFile, NodeSelector.Interface);
        Node derivedDeclaration = SelectDeclaration(thisHeritageFile, NodeSelector.LastInterface);
        Symbol baseSymbol = RequireSymbol(baseDeclaration, "B");
        Symbol derivedSymbol = RequireSymbol(derivedDeclaration, "D");
        Checker thisHeritageChecker = NewChecker(Configs()[0], thisHeritageFile);
        CheckerType baseType = thisHeritageChecker.GetDeclaredTypeOfSymbol(baseSymbol);
        CheckerType derivedType = thisHeritageChecker.GetDeclaredTypeOfSymbol(derivedSymbol);
        InterfaceType derivedInterface = derivedType.AsInterfaceType()
            ?? throw new InvalidDataException("Derived interface declared type is not an interface type.");
        if (baseType.AsInterfaceType()?.ThisTypeData is null ||
            derivedInterface.ThisTypeData is null ||
            (derivedType.ObjectFlags() & (ObjectFlags.Interface | ObjectFlags.Reference)) !=
                (ObjectFlags.Interface | ObjectFlags.Reference) ||
            derivedInterface.AllTypeParameters is not { Length: 1 } ||
            derivedInterface.OuterTypeParameterCount != 0 ||
            !ReferenceEquals(derivedInterface.TargetData, derivedType) ||
            (thisHeritageChecker.GetDiagnosticsForFile(thisHeritageFile)?.Length ?? 0) != 0)
        {
            throw new InvalidDataException(
                "Interface heritage did not propagate this-type presence from its base.");
        }

        // Qualified interface heritage participates in this-type analysis through shared name resolution.
        SourceFile qualifiedFile = ParseAndBind(
            "namespace N { export interface B {} } interface D extends N.B {} let v: D;");
        Node qualifiedDeclaration = SelectDeclaration(qualifiedFile, NodeSelector.LastInterface);
        Symbol qualifiedSymbol = RequireSymbol(qualifiedDeclaration, "D");
        Checker qualifiedChecker = NewChecker(Configs()[0], qualifiedFile);
        CheckerType qualifiedType = qualifiedChecker.GetDeclaredTypeOfSymbol(qualifiedSymbol);
        if (qualifiedType.ObjectFlags() != ObjectFlags.Interface ||
            qualifiedType.AsInterfaceType()?.ThisTypeData is not null ||
            (qualifiedChecker.GetDiagnosticsForFile(qualifiedFile)?.Length ?? 0) != 0)
        {
            throw new InvalidDataException(
                "Qualified interface heritage did not resolve through shared entity-name resolution.");
        }

        // Nested class in a generic function captures the outer type parameter before this.
        SourceFile outerFile = ParseAndBind(
            "function f<T>() { class Inner {} let v: Inner; }");
        Node innerDeclaration = SelectDeclaration(outerFile, NodeSelector.Class);
        Symbol innerSymbol = RequireSymbol(innerDeclaration, "Inner");
        List<Node> outerVariables = SelectDeclarations(outerFile, Kind.VariableDeclaration);
        Checker outerChecker = NewChecker(Configs()[0], outerFile);
        CheckerType innerDeclared = outerChecker.GetDeclaredTypeOfSymbol(innerSymbol);
        CheckerType innerReference = outerChecker.GetTypeOfSymbol(
            RequireSymbol(outerVariables[0], "inner variable"));
        InterfaceType innerInterface = innerDeclared.AsInterfaceType()
            ?? throw new InvalidDataException("Nested class declared type is not an interface type.");
        if (!ReferenceEquals(innerReference, innerDeclared) ||
            innerInterface.OuterTypeParameterCount != 1 ||
            innerInterface.AllTypeParameters is not { Length: 2 } ||
            (innerInterface.AllTypeParameters[0].Flags() & TypeFlags.TypeParameter) == 0 ||
            innerInterface.ThisTypeData is null ||
            (outerChecker.GetDiagnosticsForFile(outerFile)?.Length ?? 0) != 0)
        {
            throw new InvalidDataException(
                "Nested class did not capture the outer type parameter and this type in upstream order.");
        }

        return 7;
    }

    private static int VerifyClassValueSymbolResolution()
    {
        // Class value symbol: anonymous static object, prototype, constructor, and static method.
        SourceFile classFile = ParseAndBind(
            "class C { static x: number; constructor(a: string); static m(y: number): string { return \"x\"; } }");
        Node classDeclaration = SelectDeclaration(classFile, NodeSelector.Class);
        Symbol classSymbol = RequireSymbol(classDeclaration, "C");
        Checker classChecker = NewChecker(Configs()[0], classFile);
        CheckerType classDeclared = classChecker.GetDeclaredTypeOfSymbol(classSymbol);
        CheckerType classValue = classChecker.GetTypeOfSymbol(classSymbol);
        Symbol[]? classProperties = classChecker.GetPropertiesOfType(classValue);
        Symbol? staticX = classChecker.GetPropertyOfType(classValue, "x");
        Symbol? staticM = classChecker.GetPropertyOfType(classValue, "m");
        Symbol? prototype = classChecker.GetPropertyOfType(classValue, "prototype");
        Signature[]? constructSignatures = classChecker.GetSignaturesOfType(
            classValue,
            SignatureKind.Construct);
        CheckerType staticMethodType = staticM is not null
            ? classChecker.GetTypeOfSymbol(staticM)
            : throw new InvalidDataException("Class static method property was not resolved.");
        Signature[]? staticMethodSignatures = classChecker.GetSignaturesOfType(
            staticMethodType,
            SignatureKind.Call);
        ValueSymbolLinks? classLinks = classChecker.ValueSymbolLinks.TryGet(classSymbol);
        if (classValue.Kind() != TypeKind.Object ||
            (classValue.ObjectFlags() & (ObjectFlags.Anonymous | ObjectFlags.MembersResolved)) !=
                (ObjectFlags.Anonymous | ObjectFlags.MembersResolved) ||
            !ReferenceEquals(classValue.Symbol(), classSymbol) ||
            classLinks is null ||
            !ReferenceEquals(classLinks.ResolvedType, classValue) ||
            classProperties is not { Length: 3 } ||
            staticX is null ||
            !ReferenceEquals(classChecker.GetTypeOfSymbol(staticX), classChecker.NumberType) ||
            prototype is null ||
            !ReferenceEquals(classChecker.GetTypeOfSymbol(prototype), classDeclared) ||
            constructSignatures is not { Length: 1 } ||
            constructSignatures[0].Parameters() is not { Length: 1 } constructorParameters ||
            !ReferenceEquals(classChecker.GetTypeOfParameter(constructorParameters[0]), classChecker.StringType) ||
            !ReferenceEquals(classChecker.GetReturnTypeOfSignature(constructSignatures[0]), classDeclared) ||
            staticMethodSignatures is not { Length: 1 } ||
            staticMethodSignatures[0].Parameters() is not { Length: 1 } methodParameters ||
            !ReferenceEquals(classChecker.GetTypeOfParameter(methodParameters[0]), classChecker.NumberType) ||
            !ReferenceEquals(
                classChecker.GetReturnTypeOfSignature(staticMethodSignatures[0]),
                classChecker.StringType) ||
            (classChecker.GetSignaturesOfType(classValue, SignatureKind.Call)?.Length ?? 0) != 0 ||
            (classChecker.GetDiagnosticsForFile(classFile)?.Length ?? 0) != 0)
        {
            throw new InvalidDataException(
                "Class value symbol did not expose static members, prototype, or construct signatures.");
        }

        uint classTypeCount = classChecker.TypeCount;
        uint classSignatureCount = classChecker.SignatureCount;
        if (!ReferenceEquals(classChecker.GetTypeOfSymbol(classSymbol), classValue) ||
            !ReferenceEquals(classChecker.GetPropertyOfType(classValue, "m"), staticM) ||
            !ReferenceEquals(classChecker.GetSignaturesOfType(classValue, SignatureKind.Construct)![0], constructSignatures[0]) ||
            classChecker.TypeCount != classTypeCount ||
            classChecker.SignatureCount != classSignatureCount)
        {
            throw new InvalidDataException(
                "Repeated class value symbol, member, and signature queries changed cache identity.");
        }

        // Derived class inherits static properties and resolves its explicit constructor.
        SourceFile derivedFile = ParseAndBind(
            "class Base { static baseProp: string; constructor(input: number); } " +
            "class Derived extends Base { static ownProp: number; constructor(input: number, extra: string); }");
        Node derivedDeclaration = SelectDeclaration(derivedFile, NodeSelector.LastClass);
        Symbol derivedSymbol = RequireSymbol(derivedDeclaration, "Derived");
        Checker derivedChecker = NewChecker(Configs()[0], derivedFile);
        CheckerType derivedDeclared = derivedChecker.GetDeclaredTypeOfSymbol(derivedSymbol);
        CheckerType derivedValue = derivedChecker.GetTypeOfSymbol(derivedSymbol);
        Symbol? inheritedBaseProp = derivedChecker.GetPropertyOfType(derivedValue, "baseProp");
        Symbol? ownProp = derivedChecker.GetPropertyOfType(derivedValue, "ownProp");
        Signature[]? derivedConstructors = derivedChecker.GetSignaturesOfType(
            derivedValue,
            SignatureKind.Construct);
        if (inheritedBaseProp is null ||
            !ReferenceEquals(derivedChecker.GetTypeOfSymbol(inheritedBaseProp), derivedChecker.StringType) ||
            ownProp is null ||
            !ReferenceEquals(derivedChecker.GetTypeOfSymbol(ownProp), derivedChecker.NumberType) ||
            derivedConstructors is not { Length: 1 } ||
            derivedConstructors[0].Parameters() is not { Length: 2 } derivedParameters ||
            !ReferenceEquals(
                derivedChecker.GetTypeOfParameter(derivedParameters[0]),
                derivedChecker.NumberType) ||
            !ReferenceEquals(
                derivedChecker.GetTypeOfParameter(derivedParameters[1]),
                derivedChecker.StringType) ||
            !ReferenceEquals(
                derivedChecker.GetReturnTypeOfSignature(derivedConstructors[0]),
                derivedDeclared) ||
            (derivedChecker.GetDiagnosticsForFile(derivedFile)?.Length ?? 0) != 0)
        {
            throw new InvalidDataException(
                "Derived class static members or explicit constructor did not resolve through ClassChecking.");
        }

        // Generic class without constructor receives the default generic construct signature and prototype reference.
        SourceFile genericFile = ParseAndBind("class GenericBox<T> { static tag: string; }");
        Node genericDeclaration = SelectDeclaration(genericFile, NodeSelector.Class);
        Symbol genericSymbol = RequireSymbol(genericDeclaration, "GenericBox");
        Checker genericChecker = NewChecker(Configs()[0], genericFile);
        CheckerType genericDeclared = genericChecker.GetDeclaredTypeOfSymbol(genericSymbol);
        CheckerType genericValue = genericChecker.GetTypeOfSymbol(genericSymbol);
        Symbol? prototypeSymbol = genericChecker.GetPropertyOfType(genericValue, "prototype");
        CheckerType? prototypeType = prototypeSymbol is null
            ? null
            : genericChecker.GetTypeOfSymbol(prototypeSymbol);
        Signature[]? genericConstructors = genericChecker.GetSignaturesOfType(
            genericValue,
            SignatureKind.Construct);
        if (prototypeType is null ||
            prototypeType.Kind() != TypeKind.TypeReference ||
            !ReferenceEquals(prototypeType.AsTypeReference()!.TargetData, genericDeclared) ||
            prototypeType.AsTypeReference()!.ResolvedTypeArguments is not { Length: 1 } prototypeArguments ||
            !ReferenceEquals(prototypeArguments[0], genericChecker.AnyType) ||
            genericConstructors is not { Length: 1 } ||
            (genericConstructors[0].Flags() & SignatureFlags.Construct) == 0 ||
            !ReferenceEquals(
                genericChecker.GetReturnTypeOfSignature(genericConstructors[0]),
                genericDeclared) ||
            (genericChecker.GetDiagnosticsForFile(genericFile)?.Length ?? 0) != 0)
        {
            throw new InvalidDataException(
                "Generic class value symbol did not resolve default constructor and prototype reference.");
        }

        // typeof class resolves to the same cached static value type.
        SourceFile typeofFile = ParseAndBind("class C { static x: number; } let y: typeof C;");
        List<Node> typeofVariables = SelectDeclarations(typeofFile, Kind.VariableDeclaration);
        Node typeofClassDeclaration = SelectDeclaration(typeofFile, NodeSelector.Class);
        Symbol typeofClassSymbol = RequireSymbol(typeofClassDeclaration, "C typeof");
        Checker typeofChecker = NewChecker(Configs()[0], typeofFile);
        CheckerType typeofClassValue = typeofChecker.GetTypeOfSymbol(typeofClassSymbol);
        CheckerType typeofVariableType = typeofChecker.GetTypeOfSymbol(
            RequireSymbol(typeofVariables[0], "typeof variable"));
        if (!ReferenceEquals(typeofVariableType, typeofClassValue) ||
            (typeofChecker.GetDiagnosticsForFile(typeofFile)?.Length ?? 0) != 0)
        {
            throw new InvalidDataException(
                "typeof class query did not reuse the cached class value symbol type.");
        }

        return 4;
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
            :
            [
                Path.Combine(Environment.CurrentDirectory, "..", "upstream", "tsc", "internal"),
                Path.Combine(Environment.CurrentDirectory, ".reference", "TypeScript", "tsc", "internal"),
            ];

        foreach (string candidate in candidates)
        {
            string fullPath = Path.GetFullPath(candidate);
            if (File.Exists(Path.Combine(fullPath, "checker", "types.go")) &&
                File.Exists(Path.Combine(fullPath, "checker", "checker.go")) &&
                File.Exists(Path.Combine(fullPath, "parser", "parser.go")) &&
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
            "tscs-checksymbols-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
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
                BuildOracleMain(),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            string virtualPath = Path.Combine(upstreamInternal, "checker", "zz_tscs_checksymbols_oracle.go")
                .Replace('\\', '/');
            string backingPath = tempHookPath.Replace('\\', '/');
            await File.WriteAllTextAsync(
                Path.Combine(tempDirectory, "overlay.json"),
                "{\"Replace\":{\"" + EscapeJson(virtualPath) + "\":\"" + EscapeJson(backingPath) + "\"}}",
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            string goCommand = Environment.GetEnvironmentVariable("TSCS_GO1274") is { Length: > 0 } resolvedGo
                ? resolvedGo
                : "go";
            string output = await RunProcessAsync(
                goCommand,
                ["run", "-mod=mod", "-overlay", "overlay.json", "."],
                tempDirectory,
                new Dictionary<string, string>
                {
                    ["GOTOOLCHAIN"] = Path.IsPathRooted(goCommand) ? "local" : "go1.27.4",
                    ["GOWORK"] = "off",
                    ["GOPROXY"] = "off",
                    ["GOSUMDB"] = "off",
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
        "module github.com/microsoft/TypeScript/tsc/checksymbolsoracle\n\n" +
        "go 1.27\n\n" +
        "require github.com/microsoft/TypeScript/tsc v0.0.0\n\n" +
        $"replace github.com/microsoft/TypeScript/tsc => {upstreamRoot.Replace('\\', '/')}\n";

    private static string BuildOracleMain() =>
        "package main\n\n" +
        "import (\n" +
        "\t\"bufio\"\n" +
        "\t\"fmt\"\n" +
        "\t\"os\"\n\n" +
        "\t\"github.com/microsoft/TypeScript/tsc/internal/checker\"\n" +
        ")\n\n" +
        "func main() {\n" +
        "\tw := bufio.NewWriter(os.Stdout)\n" +
        "\tfor _, line := range checker.RunTSCSCheckSymbolsOracle() {\n" +
        "\t\tfmt.Fprintln(w, line)\n" +
        "\t}\n" +
        "\tif err := w.Flush(); err != nil {\n" +
        "\t\tpanic(err)\n" +
        "\t}\n" +
        "}\n";

    private static async Task<string> RunProcessAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        string workingDirectory,
        IReadOnlyDictionary<string, string> environment)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = fileName,
            WorkingDirectory = workingDirectory,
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
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(180));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("The Go oracle process exceeded 180 seconds.");
        }

        string stdout = await stdoutTask;
        string stderr = await stderrTask;
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"The Go oracle exited with code {process.ExitCode.ToString(CultureInfo.InvariantCulture)}: " + stderr);
        }

        return stdout;
    }

    private static void Compare(IReadOnlyList<string> expected, IReadOnlyList<string> actual)
    {
        int count = Math.Max(expected.Count, actual.Count);
        for (int index = 0; index < count; index++)
        {
            string? expectedLine = index < expected.Count ? expected[index] : null;
            string? actualLine = index < actual.Count ? actual[index] : null;
            if (!string.Equals(expectedLine, actualLine, StringComparison.Ordinal))
            {
                string expectedText = expectedLine ?? "<missing>";
                string actualText = actualLine ?? "<missing>";
                throw new InvalidDataException(
                    $"Go oracle mismatch at line {(index + 1).ToString(CultureInfo.InvariantCulture)}.\n" +
                    $"C#: {expectedText}\nGo: {actualText}");
            }
        }
    }

    private static string EscapeJson(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal);
}
