// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go,
// types.go, utilities.go, relater.go, parser/parser.go, binder/binder.go,
// ast/parseoptions.go, and ast/symbol.go.
// Apache-2.0 modifications: offline differential verifier for the TypeScriptCS
// checker type-node slice using real parsed source files and a temporary Go overlay.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using TypeScriptCS.Ast;
using TypeScriptCS.Binder;
using TypeScriptCS.Checker;
using TypeScriptCS.Core;
using TypeScriptCS.TsPath;
using AstApi = TypeScriptCS.Ast.Ast;
using CheckerType = TypeScriptCS.Checker.Type;
using InternalParser = TypeScriptCS.Parser.Parser;
using TsPathHelpers = TypeScriptCS.TsPath.TsPath;

namespace CheckTypeNodesVerifier;

internal static class Program
{
    private enum NodeSelector
    {
        Root,
        TupleFirstElement,
        FunctionReturn,
        FunctionParameter,
        NestedFunctionReturn,
        ContainerMemberType,
        VariableType,
        InferType,
    }

    private readonly record struct Fixture(
        string Key,
        string Source,
        NodeSelector Selector = NodeSelector.Root,
        bool Bind = false);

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
            int deferredReferenceChecks = VerifyDeferredReferences();
            int sharedNamedChecks = VerifySharedNamedReferences();
            int uniqueSymbolChecks = VerifyUniqueSymbolIntegration();

            Console.WriteLine(
                $"PASS checker type nodes: {expected.Count.ToString(CultureInfo.InvariantCulture)} " +
                "differential observations cover real ParseSourceFile spans, primitives, literals, " +
                "unions, intersections, parentheses, readonly, nullable/optional types, predicates, " +
                "tuple targets/references, type literals, call/construct signatures, index signatures, " +
                "bound aliases, locally bound type parameters, conditional/infer entry points, " +
                "indexed-access/keyof entry points, template literal types, and unique symbol declarations; " +
                $"{explicitFailures.ToString(CultureInfo.InvariantCulture)} unsupported families failed explicitly; " +
                $"{deferredReferenceChecks.ToString(CultureInfo.InvariantCulture)} deferred-reference cache/identity checks passed; " +
                $"{sharedNamedChecks.ToString(CultureInfo.InvariantCulture)} shared named-reference/diagnostic checks passed; " +
                $"{uniqueSymbolChecks.ToString(CultureInfo.InvariantCulture)} unique-symbol formula/cache checks passed.");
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
        new("primitive.any", "type T = any;"),
        new("primitive.unknown", "type T = unknown;"),
        new("primitive.string", "type T = string;"),
        new("primitive.number", "type T = number;"),
        new("primitive.bigint", "type T = bigint;"),
        new("primitive.boolean", "type T = boolean;"),
        new("primitive.symbol", "type T = symbol;"),
        new("primitive.void", "type T = void;"),
        new("primitive.undefined", "type T = undefined;"),
        new("primitive.null", "type T = null;"),
        new("primitive.never", "type T = never;"),
        new("primitive.object", "type T = object;"),
        new("jsdoc.all", "type T = *;"),
        new("jsdoc.nonNullable", "type T = string!;"),
        new("nullable.prefix", "type T = ?string;"),
        new("nullable.postfix", "type T = string?;"),
        new("nullable.union", "type T = (string | number)?;"),
        new("nullable.member", "type T = number | string?;"),
        new("nullable.null", "type T = null?;"),
        new("optional.tuple", "type T = [string?];", NodeSelector.TupleFirstElement),
        new("readonly.string", "type T = readonly string;"),
        new("literal.string", "type T = \"hello\";"),
        new("literal.stringEscapes", "type T = \"a\\n\\t\\\"\\\\\\u{1F600}\\0\";"),
        new("literal.template", "type T = `hello\\n`;"),
        new("literal.number", "type T = 42;"),
        new("literal.decimal", "type T = 1.5;"),
        new("literal.exponent", "type T = 1e3;"),
        new("literal.hex", "type T = 0xff;"),
        new("literal.negativeNumber", "type T = -42;"),
        new("literal.negativeZero", "type T = -0;"),
        new("literal.negativeDecimal", "type T = -1.5;"),
        new("literal.bigint", "type T = 123n;"),
        new("literal.bigintHex", "type T = 0x10n;"),
        new("literal.negativeBigint", "type T = -0x10n;"),
        new("literal.negativeZeroBigint", "type T = -0n;"),
        new("literal.true", "type T = true;"),
        new("literal.false", "type T = false;"),
        new("literal.null", "type T = null;"),
        new("union.primitive", "type T = string | number;"),
        new("union.literals", "type T = \"b\" | \"a\" | 2 | 1 | null | undefined | true | false;"),
        new("union.redundant", "type T = string | \"x\" | number;"),
        new("union.nested", "type T = (string | number) | boolean;"),
        new("union.duplicate", "type T = string | string;"),
        new("union.never", "type T = never | string;"),
        new("union.nullableMember", "type T = number | string?;"),
        new("intersection.disjoint", "type T = string & number;"),
        new("intersection.narrowLeft", "type T = string & \"a\";"),
        new("intersection.narrowRight", "type T = \"a\" & string;"),
        new("intersection.distribute", "type T = (string | number) & (number | boolean);"),
        new("intersection.nested", "type T = (string & \"a\") & \"a\";"),
        new("intersection.disjointDistribution", "type T = (string | number) & (\"a\" | number);"),
        new("intersection.object", "type T = object & string;"),
        new("intersection.never", "type T = (string & number) & never;"),
        new("parenthesized.string", "type T = (string);"),
        new("parenthesized.double", "type T = ((string | number));"),
        new("predicate.type", "function f(x: any): x is string { return true; }", NodeSelector.FunctionReturn),
        new("predicate.asserts", "function f(x: any): asserts x is string { return; }", NodeSelector.FunctionReturn),
        new("tuple.empty", "type T = [];"),
        new("tuple.required1", "type T = [string];"),
        new("tuple.required2", "type T = [string, number];"),
        new("tuple.nested", "type T = [[string], number];"),
        new("tuple.compositeElements", "type T = [string, number | undefined, \"a\" | \"b\"];"),
        new("tuple.readonly", "type T = readonly [string, number];"),
        new("tuple.readonlyEmpty", "type T = readonly [];"),
        new("tuple.optional", "type T = [string?];"),
        new("tuple.optionalMulti", "type T = [string, number?];"),
        new("tuple.optionalBeforeRequired", "type T = [string?, number];"),
        new("tuple.rest", "type T = [string, ...number[]];"),
        new("tuple.restTail", "type T = [string, ...number[], boolean];"),
        new("tuple.restCollapse", "type T = [string, ...number[], boolean?];"),
        new("tuple.named", "type T = [name: string, age: number];"),
        new("tuple.namedOptional", "type T = [name: string, age?: number];"),
        new("tuple.namedRest", "type T = [name: string, ...rest: number[]];"),
        new("tuple.nestedOptional", "type T = [[string, number?], boolean?];"),
        new("typeparam.aliasReference", "type A<T> = T;", NodeSelector.Root, Bind: true),
        new("typeparam.functionReturn", "function f<T>(x: T): T { return x; }", NodeSelector.FunctionReturn, Bind: true),
        new("typeparam.functionParameter", "function f<T>(x: T): T { return x; }", NodeSelector.FunctionParameter, Bind: true),
        new("typeparam.secondParameter", "function f<T, U>(x: U): T { return x as any; }", NodeSelector.FunctionParameter, Bind: true),
        new("typeparam.outerReturn", "function f<T>(x: T) { function g<U>(y: U): T { return x; } }", NodeSelector.NestedFunctionReturn, Bind: true),
        new("typeparam.tuple", "function f<T>(x: T): [T, number?] { return [x]; }", NodeSelector.FunctionReturn, Bind: true),
        new("typeparam.optionalTuple", "function f<T>(x: T): [T?] { return [x]; }", NodeSelector.FunctionReturn, Bind: true),
        new("typeparam.union", "function f<T>(x: T): T | string { return x; }", NodeSelector.FunctionReturn, Bind: true),
        new("typeparam.interfaceProperty", "interface I<T> { x: T; }", NodeSelector.ContainerMemberType, Bind: true),
        new("typeparam.classMethodReturn", "class C<T> { m(): T { return null as any; } }", NodeSelector.ContainerMemberType, Bind: true),
        new("typeparam.variadicTuple", "function f<T>(x: T): [...T] { return [x]; }", NodeSelector.FunctionReturn, Bind: true),
        new("typeliteral.empty", "let x: {};", NodeSelector.VariableType, Bind: true),
        new("typeliteral.properties", "let x: { a: string; b?: number };", NodeSelector.VariableType, Bind: true),
        new("typeliteral.readonly", "let x: { readonly a: string; readonly b?: number };", NodeSelector.VariableType, Bind: true),
        new("typeliteral.callable", "let x: { (a: string, b?: number): boolean; new (n: number): object; [key: string]: string | number; a: string; b?: number };", NodeSelector.VariableType, Bind: true),
        new("typeliteral.multiCall", "let x: { (a: string): number; (a: number): string };", NodeSelector.VariableType, Bind: true),
        new("typeliteral.indexes", "let x: { readonly [key: string]: number; [index: number]: string };", NodeSelector.VariableType, Bind: true),
        new("typeliteral.nested", "let x: { nested: { value: string } };", NodeSelector.VariableType, Bind: true),
        new("functiontype.simple", "let f: (a: string, b?: number) => boolean;", NodeSelector.VariableType, Bind: true),
        new("functiontype.generic", "let f: <T>(a: T) => T;", NodeSelector.VariableType, Bind: true),
        new("functiontype.outerTypeParameter", "function f<T>(x: (a: T) => T): void {}", NodeSelector.FunctionParameter, Bind: true),
        new("functiontype.thisParameter", "let f: (this: { x: string }, a: number) => void;", NodeSelector.VariableType, Bind: true),
        new("constructortype.simple", "let C: new (a: string, b?: number) => object;", NodeSelector.VariableType, Bind: true),
        new("constructortype.abstract", "let C: abstract new () => object;", NodeSelector.VariableType, Bind: true),
        new("alias.typeliteral", "type T = { a: string; b?: number };", NodeSelector.Root, Bind: true),
        new("alias.emptyTypeliteral", "type T = {};", NodeSelector.Root, Bind: true),
        new("alias.functiontype", "type F = (a: string) => number;", NodeSelector.Root, Bind: true),
        new("alias.genericTypeliteral", "type Box<T> = { value: T; readonly tag?: string };", NodeSelector.Root, Bind: true),
        new("conditional.true", "type T = string extends string ? \"yes\" : \"no\";", NodeSelector.Root, Bind: true),
        new("conditional.false", "type T = string extends number ? 1 : 2;", NodeSelector.Root, Bind: true),
        new("conditional.any", "type T = any extends string ? 1 : 2;", NodeSelector.Root, Bind: true),
        new("conditional.unionCheck", "type T = (string | number) extends string ? 1 : 2;", NodeSelector.Root, Bind: true),
        new("conditional.nestedFalse", "type T = string extends number ? 1 : number extends string ? 2 : 3;", NodeSelector.Root, Bind: true),
        new("conditional.parenthesized", "type T = (string extends string ? 1 : 2);", NodeSelector.Root, Bind: true),
        new("conditional.generic", "type T<U> = U extends string ? \"yes\" : \"no\";", NodeSelector.Root, Bind: true),
        new("conditional.genericTuple", "type T<U> = [U] extends [string] ? 1 : 2;", NodeSelector.Root, Bind: true),
        new("conditional.genericNested", "type T<U> = U extends string ? 1 : U extends number ? 2 : 3;", NodeSelector.Root, Bind: true),
        new("conditional.inferNode", "type T<U> = U extends infer V ? V : never;", NodeSelector.InferType, Bind: true),
        new("unique.validConst", "const s: unique symbol = Symbol();", NodeSelector.VariableType, Bind: true),
        new("unique.validDeclareConst", "declare const s: unique symbol;", NodeSelector.VariableType, Bind: true),
        new("unique.validExportedConst", "export const s: unique symbol = Symbol();", NodeSelector.VariableType, Bind: true),
        new("unique.validParenthesized", "const s: (unique symbol) = Symbol();", NodeSelector.VariableType, Bind: true),
        new("unique.invalidTypeAlias", "type T = unique symbol;", NodeSelector.Root, Bind: true),
        new("unique.invalidNumber", "type T = unique number;", NodeSelector.Root, Bind: true),
        new("unique.invalidLet", "let s: unique symbol = Symbol();", NodeSelector.VariableType, Bind: true),
        new("unique.validInterface", "interface I { readonly s: unique symbol; }", NodeSelector.ContainerMemberType, Bind: true),
        new("unique.invalidInterfaceMutable", "interface I { s: unique symbol; }", NodeSelector.ContainerMemberType, Bind: true),
        new("unique.validClass", "class C { static readonly s: unique symbol = Symbol(); }", NodeSelector.ContainerMemberType, Bind: true),
        new("unique.invalidClassNonStatic", "class C { readonly s: unique symbol = Symbol(); }", NodeSelector.ContainerMemberType, Bind: true),
        new("unique.invalidClassMutable", "class C { static s: unique symbol = Symbol(); }", NodeSelector.ContainerMemberType, Bind: true),
        new("unique.invalidDestructuring", "const { s }: unique symbol = { s: Symbol() };", NodeSelector.VariableType, Bind: true),
        new("indexed.property", "type T = { a: string; b?: number }[\"a\"];", NodeSelector.Root, Bind: true),
        new("indexed.optionalProperty", "type T = { a: string; b?: number }[\"b\"];", NodeSelector.Root, Bind: true),
        new("indexed.numericProperty", "type T = { 0: string; \"1\": number }[0];", NodeSelector.Root, Bind: true),
        new("indexed.unionKey", "type T = { a: string; b: number; c: boolean }[\"a\" | \"c\"];", NodeSelector.Root, Bind: true),
        new("indexed.indexSignature", "type T = { [key: string]: number }[\"anything\"];", NodeSelector.Root, Bind: true),
        new("indexed.unicodeProperty", "type T = { \"中\": string }[\"中\"];", NodeSelector.Root, Bind: true),
        new("indexed.generic", "type T<U> = U[\"value\"];", NodeSelector.Root, Bind: true),
        new("indexed.genericKey", "type T<A, K extends \"a\" | \"b\"> = A[K];", NodeSelector.Root, Bind: true),
        new("keyof.concrete", "type T = keyof { a: string; b: number };", NodeSelector.Root, Bind: true),
        new("keyof.indexSignature", "type T = keyof { [key: string]: number };", NodeSelector.Root, Bind: true),
        new("keyof.any", "type T = keyof any;", NodeSelector.Root, Bind: true),
        new("keyof.unknown", "type T = keyof unknown;", NodeSelector.Root, Bind: true),
        new("keyof.generic", "type T<U> = keyof U;", NodeSelector.Root, Bind: true),
        new("keyof.union", "type T = keyof ({ a: string; x: number } | { b: boolean; x: number });", NodeSelector.Root, Bind: true),
        new("templateLiteral.string", "type T = `a${string}`;"),
        new("templateLiteral.multiple", "type T = `a${number}b${bigint}c`;"),
        new("templateLiteral.literalCollapse", "type T = `a${\"b\"}c`;"),
        new("templateLiteral.nested", "type T = `a${`b${number}`}c`;"),
        new("templateLiteral.unicode", "type T = `中${string}文`;"),
    ];

    private static readonly (string Key, string Source, NodeSelector Selector)[] DeclaredTypeParameterFixtures =
    [
        ("typeparam.declared.alias", "type A<T> = T;", NodeSelector.Root),
        ("typeparam.declared.function", "function f<T>(x: T): T { return x; }", NodeSelector.FunctionReturn),
    ];

    private static readonly (string Key, string Source)[] TupleCacheFixtures =
    [
        ("tuple.cache.shared", "type A = [string, number]; type B = [string, number];"),
        ("tuple.cache.readonlyDistinct", "type A = [string]; type B = readonly [string];"),
        ("tuple.cache.labeledDistinct", "type A = [x: string]; type B = [y: string];"),
    ];

    private readonly record struct DeferredReferenceFixture(
        string Key,
        string Source,
        bool NeedsArrayGlobals,
        bool IsPair);

    private static readonly DeferredReferenceFixture[] DeferredReferenceFixtures =
    [
        new("deferred.tuple", "type T = [string, number];", NeedsArrayGlobals: false, IsPair: false),
        new("deferred.tupleNested", "type T = [string, [number, boolean]];", NeedsArrayGlobals: false, IsPair: false),
        new(
            "deferred.tupleDistinct",
            "type A = [string, number]; type B = [string, number];",
            NeedsArrayGlobals: false,
            IsPair: true),
        new(
            "deferred.array",
            "interface Array<T> {} interface ReadonlyArray<T> {} type T = string[];",
            NeedsArrayGlobals: true,
            IsPair: false),
        new(
            "deferred.readonlyArray",
            "interface Array<T> {} interface ReadonlyArray<T> {} type T = readonly number[];",
            NeedsArrayGlobals: true,
            IsPair: false),
        new(
            "deferred.arrayDistinct",
            "interface Array<T> {} interface ReadonlyArray<T> {} type A = string[]; type B = string[];",
            NeedsArrayGlobals: true,
            IsPair: true),
        new(
            "deferred.typeReference",
            "interface Box<T> {} type T = Box<string>;",
            NeedsArrayGlobals: false,
            IsPair: false),
        new(
            "deferred.typeReferenceDistinct",
            "interface Box<T> {} type A = Box<string>; type B = Box<string>;",
            NeedsArrayGlobals: false,
            IsPair: true),
    ];

    private static readonly (string Key, string Source)[] UniqueSymbolCacheFixtures =
    [
        ("unique.cache", "const a: unique symbol = Symbol(); const b: unique symbol = Symbol();"),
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

        void EmitIndex(string prefix, IndexType index, CheckerType type)
        {
            CheckerType? target = index.TargetData;
            Emit(prefix + ".target.null", target is null);
            if (target is not null)
            {
                Emit(prefix + ".target.id", (uint)target.Id());
                Emit(prefix + ".target.flags", (uint)target.Flags());
                Emit(prefix + ".target.kind", (byte)target.Kind());
            }

            Emit(prefix + ".indexFlags", (uint)index.IndexFlags);
            Emit(prefix + ".aliasNull", type.Alias() is null);
        }

        void EmitIndexedAccess(string prefix, IndexedAccessType access, CheckerType type)
        {
            CheckerType? objectType = access.ObjectTypeData;
            Emit(prefix + ".object.null", objectType is null);
            if (objectType is not null)
            {
                Emit(prefix + ".object.id", (uint)objectType.Id());
                Emit(prefix + ".object.flags", (uint)objectType.Flags());
                Emit(prefix + ".object.kind", (byte)objectType.Kind());
            }

            CheckerType? indexType = access.IndexTypeData;
            Emit(prefix + ".index.null", indexType is null);
            if (indexType is not null)
            {
                Emit(prefix + ".index.id", (uint)indexType.Id());
                Emit(prefix + ".index.flags", (uint)indexType.Flags());
                Emit(prefix + ".index.kind", (byte)indexType.Kind());
            }

            Emit(prefix + ".accessFlags", (uint)access.AccessFlags);
            Emit(prefix + ".resolvedConstraint.null", access.ResolvedConstraint is null);
            if (access.ResolvedConstraint is not null)
            {
                Emit(prefix + ".resolvedConstraint.id", (uint)access.ResolvedConstraint.Id());
                Emit(prefix + ".resolvedConstraint.flags", (uint)access.ResolvedConstraint.Flags());
            }

            Emit(prefix + ".aliasNull", type.Alias() is null);
        }

        void EmitConditional(string prefix, ConditionalType conditional, CheckerType type)
        {
            ConditionalRoot? root = conditional.RootData;
            Emit(prefix + ".root.null", root is null);
            if (root is not null)
            {
                ConditionalTypeNode? node = root.NodeData;
                Emit(prefix + ".root.node.null", node is null);
                if (node is not null)
                {
                    Emit(prefix + ".root.node.kind", (short)node.Kind);
                    Emit(prefix + ".root.node.pos", node.Pos());
                    Emit(prefix + ".root.node.end", node.End());
                }

                Emit(prefix + ".root.distributive", root.IsDistributiveData);
                Emit(prefix + ".root.aliasNull", root.AliasData is null);
                Emit(prefix + ".root.instantiations.length", root.Instantiations?.Count ?? 0);
                CheckerType[] inferParameters = root.InferTypeParametersData ?? [];
                Emit(prefix + ".root.inferTypeParameters.length", inferParameters.Length);
                for (int index = 0; index < inferParameters.Length; index++)
                {
                    Emit(prefix + $".root.inferTypeParameters.{index}.id", (uint)inferParameters[index].Id());
                    Emit(prefix + $".root.inferTypeParameters.{index}.flags", (uint)inferParameters[index].Flags());
                }

                CheckerType[] outerParameters = root.OuterTypeParametersData ?? [];
                Emit(prefix + ".root.outerTypeParameters.length", outerParameters.Length);
                for (int index = 0; index < outerParameters.Length; index++)
                {
                    Emit(prefix + $".root.outerTypeParameters.{index}.id", (uint)outerParameters[index].Id());
                    Emit(prefix + $".root.outerTypeParameters.{index}.flags", (uint)outerParameters[index].Flags());
                }
            }

            Emit(prefix + ".aliasNull", type.Alias() is null);
            Emit(prefix + ".mapperNull", conditional.Mapper is null);
            Emit(prefix + ".combinedMapperNull", conditional.CombinedMapper is null);
            Emit(prefix + ".checkType.null", conditional.CheckTypeData is null);
            if (conditional.CheckTypeData is not null)
            {
                Emit(prefix + ".checkType.id", (uint)conditional.CheckTypeData.Id());
                Emit(prefix + ".checkType.flags", (uint)conditional.CheckTypeData.Flags());
            }

            Emit(prefix + ".extendsType.null", conditional.ExtendsTypeData is null);
            if (conditional.ExtendsTypeData is not null)
            {
                Emit(prefix + ".extendsType.id", (uint)conditional.ExtendsTypeData.Id());
                Emit(prefix + ".extendsType.flags", (uint)conditional.ExtendsTypeData.Flags());
            }
        }

        void EmitType(string prefix, CheckerType type, Checker checker)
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
                    Emit(prefix + ".name", NormalizeUniqueESSymbolName(type.AsUniqueESSymbolType().Name()));
                    EmitSymbol(prefix + ".symbol", type.Symbol());
                    break;
                case TypeKind.Index:
                    EmitIndex(prefix, type.AsIndexType(), type);
                    break;
                case TypeKind.IndexedAccess:
                    EmitIndexedAccess(prefix, type.AsIndexedAccessType(), type);
                    break;
                case TypeKind.Conditional:
                    EmitConditional(prefix, type.AsConditionalType(), type);
                    break;
                case TypeKind.TemplateLiteral:
                    EmitTemplateLiteral(prefix, type.AsTemplateLiteralType());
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
                case TypeKind.TypeParameter:
                {
                    TypeParameter typeParameter = type.AsTypeParameter();
                    EmitSymbol(prefix + ".symbol", type.Symbol());
                    Emit(prefix + ".constraintNull", typeParameter.Constraint is null);
                    if (typeParameter.Constraint is not null)
                    {
                        Emit(prefix + ".constraint.id", (uint)typeParameter.Constraint.Id());
                    }

                    Emit(prefix + ".thisType", typeParameter.IsThisTypeData);
                    break;
                }
                case TypeKind.TypeReference:
                {
                    TypeReference reference = type.AsTypeReference()!;
                    EmitReference(prefix, reference);
                    if (reference.TargetData is { KindValue: TypeKind.Tuple } tupleTarget)
                    {
                        EmitType(prefix + ".target", tupleTarget, checker);
                    }

                    break;
                }
                case TypeKind.Tuple:
                {
                    TupleType tuple = type.AsTupleType();
                    EmitReference(prefix, tuple);
                    EmitInterface(prefix, tuple, checker);
                    EmitTuple(prefix, tuple);
                    break;
                }
                case TypeKind.Object:
                    EmitObject(prefix, type, checker);
                    break;
            }
        }

        void EmitSymbol(string prefix, Symbol? symbol)
        {
            Emit(prefix + ".null", symbol is null);
            if (symbol is not null)
            {
                Emit(prefix + ".name", NormalizeSymbolName(symbol));
                Emit(prefix + ".flags", (uint)symbol.Flags());
                Emit(prefix + ".checkFlags", (uint)symbol.CheckFlags());
            }
        }

        string NormalizeSymbolName(Symbol symbol) =>
            symbol.Name().Replace(AstApi.InternalSymbolNamePrefix, "<internal>", StringComparison.Ordinal);

        string NormalizeUniqueESSymbolName(string name)
        {
            string normalized = name.Replace(AstApi.InternalSymbolNamePrefix, "<internal>", StringComparison.Ordinal);
            int separator = normalized.LastIndexOf('@');
            return separator >= 0 ? normalized[..(separator + 1)] + "<id>" : normalized;
        }

        void EmitReference(string prefix, TypeReference reference)
        {
            CheckerType? target = reference.TargetData;
            Emit(prefix + ".target.null", target is null);
            if (target is not null)
            {
                Emit(prefix + ".target.id", (uint)target.Id());
                Emit(prefix + ".target.flags", (uint)target.Flags());
                Emit(prefix + ".target.objectFlags", (uint)target.ObjectFlags());
                Emit(prefix + ".target.kind", (byte)target.Kind());
            }

            CheckerType[] arguments = reference.ResolvedTypeArguments ?? [];
            Emit(prefix + ".typeArguments.length", arguments.Length);
            for (int index = 0; index < arguments.Length; index++)
            {
                Emit(prefix + $".typeArguments.{index}.id", (uint)arguments[index].Id());
                Emit(prefix + $".typeArguments.{index}.flags", (uint)arguments[index].Flags());
            }
        }

        void EmitInterface(string prefix, InterfaceType interfaceType, Checker checker)
        {
            CheckerType[] allParameters = interfaceType.AllTypeParameters ?? [];
            Emit(prefix + ".interface.allTypeParameters.length", allParameters.Length);
            for (int index = 0; index < allParameters.Length; index++)
            {
                Emit(prefix + $".interface.allTypeParameters.{index}.id", (uint)allParameters[index].Id());
                Emit(prefix + $".interface.allTypeParameters.{index}.flags", (uint)allParameters[index].Flags());
            }

            CheckerType? thisType = interfaceType.ThisTypeData;
            Emit(prefix + ".interface.thisType.null", thisType is null);
            if (thisType is not null)
            {
                Emit(prefix + ".interface.thisType.id", (uint)thisType.Id());
                Emit(prefix + ".interface.thisType.isThisType", thisType.AsTypeParameter().IsThisTypeData);
                Emit(prefix + ".interface.thisType.constraintNull", thisType.AsTypeParameter().Constraint is null);
                if (thisType.AsTypeParameter().Constraint is not null)
                {
                    Emit(prefix + ".interface.thisType.constraint.id", (uint)thisType.AsTypeParameter().Constraint!.Id());
                }
            }

            CheckerType[] parameters = interfaceType.TypeParameters() ?? [];
            Emit(prefix + ".interface.typeParameters.length", parameters.Length);
            for (int index = 0; index < parameters.Length; index++)
            {
                Emit(prefix + $".interface.typeParameters.{index}.id", (uint)parameters[index].Id());
            }

            Emit(prefix + ".interface.instantiations.length", interfaceType.Instantiations?.Count ?? 0);
            Emit(prefix + ".interface.declaredMembersResolved", interfaceType.DeclaredMembersResolved);
            SymbolTable? members = interfaceType.DeclaredMembers;
            Emit(prefix + ".interface.members.length", members.Len());
            for (int index = 0; index < members.Len(); index++)
            {
                string memberPrefix = prefix + $".interface.members.{index}";
                Symbol? member = members.SymbolAt(index);
                Emit(memberPrefix + ".key", members.KeyAt(index));
                EmitSymbol(memberPrefix + ".symbol", member);
                if (member is not null)
                {
                    CheckerType? resolvedType = checker.ValueSymbolLinks.Get(member).ResolvedType;
                    Emit(memberPrefix + ".resolvedType.null", resolvedType is null);
                    if (resolvedType is not null)
                    {
                        Emit(memberPrefix + ".resolvedType.id", (uint)resolvedType.Id());
                    }
                }
            }
        }

        void EmitTemplateLiteral(string prefix, TemplateLiteralType template)
        {
            string[] texts = template.TextsData ?? [];
            CheckerType[] types = template.TypesData ?? [];
            Emit(prefix + ".texts.length", texts.Length);
            for (int index = 0; index < texts.Length; index++)
            {
                Emit(prefix + $".texts.{index}", texts[index]);
            }

            Emit(prefix + ".types.length", types.Length);
            for (int index = 0; index < types.Length; index++)
            {
                Emit(prefix + $".types.{index}.id", (uint)types[index].Id());
                Emit(prefix + $".types.{index}.flags", (uint)types[index].Flags());
                Emit(prefix + $".types.{index}.kind", (byte)types[index].Kind());
            }
        }

        void EmitTuple(string prefix, TupleType tuple)
        {
            Emit(prefix + ".tuple.minLength", tuple.MinLength);
            Emit(prefix + ".tuple.fixedLength", tuple.FixedLength());
            Emit(prefix + ".tuple.combinedFlags", (uint)tuple.CombinedFlags);
            Emit(prefix + ".tuple.readonly", tuple.IsReadonly());
            TupleElementInfo[] infos = tuple.ElementInfos() ?? [];
            Emit(prefix + ".tuple.elementInfo.length", infos.Length);
            for (int index = 0; index < infos.Length; index++)
            {
                Emit(prefix + $".tuple.elementInfo.{index}.flags", (uint)infos[index].FlagsData);
                Emit(prefix + $".tuple.elementInfo.{index}.labeled", infos[index].LabeledDeclarationData is not null);
            }
        }

        void EmitTypeSummary(string prefix, CheckerType type)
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
                    Emit(prefix + ".name", NormalizeUniqueESSymbolName(type.AsUniqueESSymbolType().Name()));
                    EmitSymbol(prefix + ".symbol", type.Symbol());
                    break;
                case TypeKind.Index:
                    EmitIndex(prefix, type.AsIndexType(), type);
                    break;
                case TypeKind.IndexedAccess:
                    EmitIndexedAccess(prefix, type.AsIndexedAccessType(), type);
                    break;
                case TypeKind.Conditional:
                    EmitConditional(prefix, type.AsConditionalType(), type);
                    break;
                case TypeKind.TemplateLiteral:
                    EmitTemplateLiteral(prefix, type.AsTemplateLiteralType());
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
                case TypeKind.TypeParameter:
                    EmitSymbol(prefix + ".symbol", type.Symbol());
                    Emit(prefix + ".thisType", type.AsTypeParameter().IsThisTypeData);
                    break;
                case TypeKind.TypeReference:
                {
                    TypeReference reference = type.AsTypeReference()!;
                    Emit(prefix + ".target.null", reference.TargetData is null);
                    if (reference.TargetData is not null)
                    {
                        Emit(prefix + ".target.id", (uint)reference.TargetData.Id());
                        Emit(prefix + ".target.kind", (byte)reference.TargetData.Kind());
                    }

                    CheckerType[] arguments = reference.ResolvedTypeArguments ?? [];
                    Emit(prefix + ".typeArguments.length", arguments.Length);
                    for (int index = 0; index < arguments.Length; index++)
                    {
                        Emit(prefix + $".typeArguments.{index}.id", (uint)arguments[index].Id());
                        Emit(prefix + $".typeArguments.{index}.flags", (uint)arguments[index].Flags());
                    }

                    break;
                }
                case TypeKind.Tuple:
                {
                    TupleType tuple = type.AsTupleType();
                    Emit(prefix + ".tuple.minLength", tuple.MinLength);
                    Emit(prefix + ".tuple.fixedLength", tuple.FixedLength());
                    Emit(prefix + ".tuple.combinedFlags", (uint)tuple.CombinedFlags);
                    Emit(prefix + ".tuple.readonly", tuple.IsReadonly());
                    break;
                }
                case TypeKind.Object:
                {
                    ObjectType objectType = type.AsObjectType()!;
                    EmitSymbol(prefix + ".object.symbol", objectType.SymbolValue);
                    Emit(prefix + ".object.alias.null", objectType.AliasValue is null);
                    break;
                }
            }
        }

        void EmitSignature(string prefix, Signature signature, Checker checker)
        {
            Emit(prefix + ".id", (uint)signature.Id());
            Emit(prefix + ".flags", (uint)signature.Flags());
            Emit(prefix + ".hasRestParameter", signature.HasRestParameter());
            Emit(prefix + ".minArgumentCount", signature.MinArgumentCount());
            Node? declaration = signature.Declaration();
            Emit(prefix + ".declaration.null", declaration is null);
            if (declaration is not null)
            {
                Emit(prefix + ".declaration.kind", (short)declaration.Kind);
                Emit(prefix + ".declaration.pos", declaration.Pos());
                Emit(prefix + ".declaration.end", declaration.End());
            }

            CheckerType[] typeParameters = signature.TypeParameters() ?? [];
            Emit(prefix + ".typeParameters.length", typeParameters.Length);
            for (int index = 0; index < typeParameters.Length; index++)
            {
                string parameterPrefix = prefix + $".typeParameters.{index}";
                Emit(parameterPrefix + ".id", (uint)typeParameters[index].Id());
                Emit(parameterPrefix + ".flags", (uint)typeParameters[index].Flags());
                EmitSymbol(parameterPrefix + ".symbol", typeParameters[index].SymbolValue);
            }

            Symbol? thisParameter = signature.ThisParameter();
            EmitSymbol(prefix + ".thisParameter", thisParameter);
            if (thisParameter is not null)
            {
                EmitTypeSummary(prefix + ".thisParameter.type", checker.GetTypeOfSymbol(thisParameter));
            }

            Symbol[] parameters = signature.Parameters() ?? [];
            Emit(prefix + ".parameters.length", parameters.Length);
            for (int index = 0; index < parameters.Length; index++)
            {
                string parameterPrefix = prefix + $".parameters.{index}";
                Symbol parameter = parameters[index];
                EmitSymbol(parameterPrefix, parameter);
                EmitTypeSummary(parameterPrefix + ".type", checker.GetTypeOfSymbol(parameter));
            }

            Emit(prefix + ".resolvedReturnType.null", signature.ResolvedReturnType is null);
            if (signature.ResolvedReturnType is not null)
            {
                EmitTypeSummary(prefix + ".resolvedReturnType", signature.ResolvedReturnType);
            }

            Node? returnTypeNode = declaration is not null ? NodeAccessors.Type(declaration) : null;
            Emit(prefix + ".returnTypeNode.null", returnTypeNode is null);
            if (returnTypeNode is not null)
            {
                EmitTypeSummary(
                    prefix + ".returnTypeNode.type",
                    checker.GetTypeFromTypeNode(returnTypeNode));
            }
        }

        void EmitIndexInfo(string prefix, IndexInfo indexInfo, Checker checker)
        {
            _ = checker;
            Emit(prefix + ".keyType.null", indexInfo.KeyTypeData is null);
            if (indexInfo.KeyTypeData is not null)
            {
                EmitTypeSummary(prefix + ".keyType", indexInfo.KeyTypeData);
            }

            Emit(prefix + ".valueType.null", indexInfo.ValueTypeData is null);
            if (indexInfo.ValueTypeData is not null)
            {
                EmitTypeSummary(prefix + ".valueType", indexInfo.ValueTypeData);
            }

            Emit(prefix + ".readonly", indexInfo.IsReadonlyData);
            Node? declaration = indexInfo.DeclarationData;
            Emit(prefix + ".declaration.null", declaration is null);
            if (declaration is not null)
            {
                Emit(prefix + ".declaration.kind", (short)declaration.Kind);
                Emit(prefix + ".declaration.pos", declaration.Pos());
                Emit(prefix + ".declaration.end", declaration.End());
            }
        }

        void EmitObject(string prefix, CheckerType type, Checker checker)
        {
            ObjectType data = type.AsObjectType()!;
            Emit(prefix + ".object.symbol.null", data.SymbolValue is null);
            if (data.SymbolValue is not null)
            {
                Emit(prefix + ".object.symbol.name", NormalizeSymbolName(data.SymbolValue));
                Emit(prefix + ".object.symbol.flags", (uint)data.SymbolValue.Flags());
                Emit(prefix + ".object.symbol.checkFlags", (uint)data.SymbolValue.CheckFlags());
            }

            TypeAlias? alias = data.AliasValue;
            Emit(prefix + ".object.alias.null", alias is null);
            if (alias is not null)
            {
                Symbol? aliasSymbol = alias.Symbol();
                EmitSymbol(prefix + ".object.alias.symbol", aliasSymbol);
                CheckerType[] aliasArguments = alias.TypeArguments() ?? [];
                Emit(prefix + ".object.alias.typeArguments.length", aliasArguments.Length);
                for (int index = 0; index < aliasArguments.Length; index++)
                {
                    Emit(prefix + $".object.alias.typeArguments.{index}.id", (uint)aliasArguments[index].Id());
                    Emit(prefix + $".object.alias.typeArguments.{index}.flags", (uint)aliasArguments[index].Flags());
                }
            }

            Emit(prefix + ".object.resolvedBefore", (type.ObjectFlags() & ObjectFlags.MembersResolved) != 0);
            uint typeCountBefore = checker.TypeCount;
            uint signatureCountBefore = checker.SignatureCount;
            Symbol[] properties = checker.GetPropertiesOfType(type) ?? [];
            Signature[] callSignatures = checker.GetSignaturesOfType(type, SignatureKind.Call) ?? [];
            Signature[] constructSignatures = checker.GetSignaturesOfType(type, SignatureKind.Construct) ?? [];
            IndexInfo[] indexInfos = checker.GetIndexInfosOfType(type) ?? [];
            Emit(prefix + ".object.resolvedAfter", (type.ObjectFlags() & ObjectFlags.MembersResolved) != 0);
            Emit(prefix + ".object.typeCountDelta", checker.TypeCount - typeCountBefore);
            Emit(prefix + ".object.signatureCountDelta", checker.SignatureCount - signatureCountBefore);

            Emit(prefix + ".object.properties.length", properties.Length);
            for (int index = 0; index < properties.Length; index++)
            {
                string propertyPrefix = prefix + $".object.properties.{index}";
                Symbol property = properties[index];
                EmitSymbol(propertyPrefix, property);
                Node? declaration = property.ValueDeclaration();
                Emit(propertyPrefix + ".declaration.null", declaration is null);
                if (declaration is not null)
                {
                    Emit(propertyPrefix + ".declaration.kind", (short)declaration.Kind);
                    Emit(propertyPrefix + ".declaration.pos", declaration.Pos());
                    Emit(propertyPrefix + ".declaration.end", declaration.End());
                    Emit(propertyPrefix + ".declaration.optional", NodeAccessors.QuestionToken(declaration) is not null);
                }

                EmitTypeSummary(propertyPrefix + ".type", checker.GetTypeOfSymbol(property));
            }

            Emit(prefix + ".object.callSignatures.length", callSignatures.Length);
            for (int index = 0; index < callSignatures.Length; index++)
            {
                EmitSignature(prefix + $".object.callSignatures.{index}", callSignatures[index], checker);
            }

            Emit(prefix + ".object.constructSignatures.length", constructSignatures.Length);
            for (int index = 0; index < constructSignatures.Length; index++)
            {
                EmitSignature(prefix + $".object.constructSignatures.{index}", constructSignatures[index], checker);
            }

            Emit(prefix + ".object.indexInfos.length", indexInfos.Length);
            for (int index = 0; index < indexInfos.Length; index++)
            {
                EmitIndexInfo(prefix + $".object.indexInfos.{index}", indexInfos[index], checker);
            }
        }

        foreach (Fixture fixture in Fixtures())
        {
            SourceFile file = fixture.Bind ? ParseAndBindSource(fixture.Source) : ParseSource(fixture.Source);
            Node typeNode = SelectTypeNode(file, fixture.Selector);
            Emit(fixture.Key + ".parse.kind", (short)typeNode.Kind);
            Emit(fixture.Key + ".parse.pos", typeNode.Pos());
            Emit(fixture.Key + ".parse.end", typeNode.End());

            foreach (bool strictNullChecks in new[] { true, false })
            {
                string prefix = fixture.Key + (strictNullChecks ? ".strict" : ".loose");
                var checker = new Checker
                {
                    StrictNullChecks = strictNullChecks,
                    ExactOptionalPropertyTypes = false,
                };
                checker.InitializePrimitiveTypes();
                checker.EnsureEmptyTypeLiteralType();
                checker.InitializeIndexedAccessTypes();
                Emit(prefix + ".baseCount", checker.TypeCount);

                CheckerType first;
                try
                {
                    first = checker.GetTypeFromTypeNode(typeNode);
                }
                catch (Exception exception) when (
                    exception is InvalidOperationException or NotSupportedException)
                {
                    throw new InvalidOperationException(
                        $"Fixture '{fixture.Key}' failed: {exception.Message}",
                        exception);
                }
                Emit(prefix + ".count", checker.TypeCount);
                try
                {
                    EmitType(prefix + ".type", first, checker);
                }
                catch (Exception exception) when (
                    exception is InvalidOperationException or NotSupportedException)
                {
                    throw new InvalidOperationException(
                        $"Fixture '{fixture.Key}' emission failed: {exception.Message}",
                        exception);
                }

                CheckerType second;
                try
                {
                    second = checker.GetTypeFromTypeNode(typeNode);
                }
                catch (Exception exception) when (
                    exception is InvalidOperationException or NotSupportedException)
                {
                    throw new InvalidOperationException(
                        $"Fixture '{fixture.Key}' repeat failed: {exception.Message}",
                        exception);
                }
                Emit(prefix + ".repeat.identity", ReferenceEquals(first, second));
                Emit(prefix + ".repeat.count", checker.TypeCount);
            }
        }

        foreach ((string key, string source, NodeSelector selector) in DeclaredTypeParameterFixtures)
        {
            SourceFile file = ParseAndBindSource(source);
            Node typeNode = SelectTypeNode(file, selector);
            Node declaration = FindFirstNode(file, Kind.TypeParameter);
            Symbol symbol = NodeCasts.AsTypeParameterDeclaration(declaration).Symbol
                ?? throw new InvalidOperationException("Bound type parameter declaration has no symbol.");
            foreach (bool strictNullChecks in new[] { true, false })
            {
                string prefix = key + (strictNullChecks ? ".strict" : ".loose");
                var checker = new Checker
                {
                    StrictNullChecks = strictNullChecks,
                    ExactOptionalPropertyTypes = false,
                };
                checker.InitializePrimitiveTypes();
                checker.EnsureEmptyTypeLiteralType();
                checker.InitializeIndexedAccessTypes();
                Emit(prefix + ".baseCount", checker.TypeCount);
                CheckerType first = checker.GetDeclaredTypeOfTypeParameter(symbol);
                Emit(prefix + ".count", checker.TypeCount);
                EmitType(prefix + ".type", first, checker);
                CheckerType second = checker.GetDeclaredTypeOfTypeParameter(symbol);
                Emit(prefix + ".repeat.identity", ReferenceEquals(first, second));
                Emit(prefix + ".repeat.count", checker.TypeCount);
                CheckerType resolved = checker.GetTypeFromTypeNode(typeNode);
                Emit(prefix + ".node.identity", ReferenceEquals(first, resolved));
                Emit(prefix + ".node.count", checker.TypeCount);
            }
        }

        foreach ((string key, string source) in TupleCacheFixtures)
        {
            foreach (bool strictNullChecks in new[] { true, false })
            {
                string prefix = key + (strictNullChecks ? ".strict" : ".loose");
                SourceFile file = ParseSource(source);
                Node firstNode = NodeCasts.AsTypeAliasDeclaration(file.Statements!.Nodes![0]).Type!;
                Node secondNode = NodeCasts.AsTypeAliasDeclaration(file.Statements.Nodes[1]).Type!;
                var checker = new Checker
                {
                    StrictNullChecks = strictNullChecks,
                    ExactOptionalPropertyTypes = false,
                };
                checker.InitializePrimitiveTypes();
                checker.EnsureEmptyTypeLiteralType();
                checker.InitializeIndexedAccessTypes();
                CheckerType first = checker.GetTypeFromTypeNode(firstNode);
                int firstCount = (int)checker.TypeCount;
                CheckerType second = checker.GetTypeFromTypeNode(secondNode);
                Emit(prefix + ".firstCount", firstCount);
                Emit(prefix + ".identity", ReferenceEquals(first, second));
                Emit(prefix + ".targetIdentity",
                    ReferenceEquals(first.AsTypeReference()!.TargetData, second.AsTypeReference()!.TargetData));
                Emit(prefix + ".count", checker.TypeCount);
                Emit(prefix + ".tupleCacheCount", checker.TupleTypeCount());
            }
        }

        void EmitArguments(string argumentPrefix, CheckerType[] arguments)
        {
            Emit(argumentPrefix + ".length", arguments.Length);
            for (int index = 0; index < arguments.Length; index++)
            {
                Emit(argumentPrefix + $".{index}.id", (uint)arguments[index].Id());
                Emit(argumentPrefix + $".{index}.flags", (uint)arguments[index].Flags());
                Emit(argumentPrefix + $".{index}.kind", (byte)arguments[index].Kind());
            }
        }

        foreach (DeferredReferenceFixture fixture in DeferredReferenceFixtures)
        {
            foreach (bool strictNullChecks in new[] { true, false })
            {
                string prefix = fixture.Key + (strictNullChecks ? ".strict" : ".loose");
                SourceFile file = ParseAndBindSource(fixture.Source);
                Node[] aliasTypes = FindAllNodes(file, Kind.TypeAliasDeclaration)
                    .Select(static declaration => NodeCasts.AsTypeAliasDeclaration(declaration).Type
                        ?? throw new InvalidOperationException("Deferred fixture alias has no type node."))
                    .ToArray();
                Node[] typeNodes = fixture.IsPair ? aliasTypes[^2..] : [aliasTypes[^1]];
                var checker = new Checker
                {
                    StrictNullChecks = strictNullChecks,
                    ExactOptionalPropertyTypes = false,
                };
                checker.InitializePrimitiveTypes();
                checker.EnsureEmptyTypeLiteralType();
                checker.InitializeIndexedAccessTypes();
                SeedGlobalSymbols(checker, file);
                if (fixture.NeedsArrayGlobals)
                {
                    checker.EnsureArrayLiteralGlobalTypes();
                }

                Emit(prefix + ".baseCount", checker.TypeCount);
                string[] labels = fixture.IsPair ? ["first", "second"] : ["first"];
                CheckerType[] types = new CheckerType[typeNodes.Length];
                TypeReference[] references = new TypeReference[typeNodes.Length];
                for (int index = 0; index < typeNodes.Length; index++)
                {
                    string itemPrefix = prefix + "." + labels[index];
                    types[index] = checker.GetTypeFromTypeNode(typeNodes[index]);
                    references[index] = types[index].AsTypeReference()
                        ?? throw new InvalidOperationException("Deferred fixture did not produce a TypeReference.");
                    Emit(itemPrefix + ".type.id", (uint)types[index].Id());
                    Emit(itemPrefix + ".type.flags", (uint)types[index].Flags());
                    Emit(itemPrefix + ".type.objectFlags", (uint)types[index].ObjectFlags());
                    Emit(itemPrefix + ".type.kind", (byte)types[index].Kind());
                    Emit(itemPrefix + ".node.null", references[index].Node is null);
                    Emit(itemPrefix + ".mapper.null", references[index].Mapper is null);
                    TypeAlias? alias = types[index].Alias();
                    Emit(itemPrefix + ".alias.null", alias is null);
                    if (alias?.Symbol() is { } aliasSymbol)
                    {
                        Emit(itemPrefix + ".alias.symbol.name", NormalizeSymbolName(aliasSymbol));
                    }

                    CheckerType? targetType = references[index].TargetData;
                    Emit(itemPrefix + ".target.null", targetType is null);
                    if (targetType is not null)
                    {
                        Emit(itemPrefix + ".target.id", (uint)targetType.Id());
                        Emit(itemPrefix + ".target.flags", (uint)targetType.Flags());
                        Emit(itemPrefix + ".target.objectFlags", (uint)targetType.ObjectFlags());
                        Emit(itemPrefix + ".target.kind", (byte)targetType.Kind());
                    }

                    Emit(itemPrefix + ".resolvedTypeArguments.beforeNull",
                        references[index].ResolvedTypeArguments is null);
                }

                Emit(prefix + ".typeCountAfterResolution", checker.TypeCount);
                if (fixture.IsPair)
                {
                    Emit(prefix + ".referenceDistinct", !ReferenceEquals(types[0], types[1]));
                    Emit(prefix + ".targetIdentity",
                        ReferenceEquals(references[0].TargetData, references[1].TargetData));
                    Emit(prefix + ".aliasSymbolDistinct",
                        !ReferenceEquals(types[0].Alias()?.Symbol(), types[1].Alias()?.Symbol()));
                }

                CheckerType[][] arguments = new CheckerType[types.Length][];
                for (int index = 0; index < types.Length; index++)
                {
                    string itemPrefix = prefix + "." + labels[index];
                    arguments[index] = checker.GetTypeArguments(types[index]) ?? [];
                    Emit(itemPrefix + ".resolvedTypeArguments.afterNull",
                        references[index].ResolvedTypeArguments is null);
                    EmitArguments(itemPrefix + ".typeArguments", arguments[index]);
                }

                Emit(prefix + ".typeCountAfterArguments", checker.TypeCount);
                for (int index = 0; index < types.Length; index++)
                {
                    string itemPrefix = prefix + "." + labels[index];
                    CheckerType[] repeatedArguments = checker.GetTypeArguments(types[index]) ?? [];
                    Emit(itemPrefix + ".arguments.same",
                        ReferenceEquals(arguments[index], repeatedArguments));
                    Emit(itemPrefix + ".arguments.storedSame",
                        ReferenceEquals(references[index].ResolvedTypeArguments, arguments[index]));
                }

                if (fixture.IsPair)
                {
                    Emit(prefix + ".arguments.distinct", !ReferenceEquals(arguments[0], arguments[1]));
                    int sharedLength = Math.Min(arguments[0].Length, arguments[1].Length);
                    for (int index = 0; index < sharedLength; index++)
                    {
                        Emit(prefix + $".arguments.elementIdentity.{index}",
                            ReferenceEquals(arguments[0][index], arguments[1][index]));
                    }
                }

                for (int index = 0; index < types.Length; index++)
                {
                    string itemPrefix = prefix + "." + labels[index];
                    CheckerType repeatedType = checker.GetTypeFromTypeNode(typeNodes[index]);
                    CheckerType[] repeatedTypeArguments = checker.GetTypeArguments(repeatedType) ?? [];
                    Emit(itemPrefix + ".reference.repeatIdentity",
                        ReferenceEquals(types[index], repeatedType));
                    Emit(itemPrefix + ".repeatArguments.same",
                        ReferenceEquals(arguments[index], repeatedTypeArguments));
                }

                Emit(prefix + ".typeCountAfterRepeats", checker.TypeCount);
            }
        }

        foreach ((string key, string source) in UniqueSymbolCacheFixtures)
        {
            foreach (bool strictNullChecks in new[] { true, false })
            {
                string prefix = key + (strictNullChecks ? ".strict" : ".loose");
                SourceFile file = ParseAndBindSource(source);
                Node[] typeOperators = FindAllNodes(file, Kind.TypeOperator);
                if (typeOperators.Length != 2)
                {
                    throw new InvalidOperationException("Unique-symbol cache fixture must have two type operators.");
                }

                var checker = new Checker
                {
                    StrictNullChecks = strictNullChecks,
                    ExactOptionalPropertyTypes = false,
                };
                checker.InitializePrimitiveTypes();
                checker.EnsureEmptyTypeLiteralType();
                checker.InitializeIndexedAccessTypes();
                CheckerType first = checker.GetTypeFromTypeNode(typeOperators[0]);
                uint firstCount = checker.TypeCount;
                CheckerType repeated = checker.GetTypeFromTypeNode(typeOperators[0]);
                CheckerType second = checker.GetTypeFromTypeNode(typeOperators[1]);
                Emit(prefix + ".firstCount", firstCount);
                Emit(prefix + ".identity", ReferenceEquals(first, repeated));
                Emit(prefix + ".distinct", !ReferenceEquals(first, second));
                Emit(prefix + ".count", checker.TypeCount);
                EmitType(prefix + ".first", first, checker);
                EmitType(prefix + ".second", second, checker);
            }
        }

        return lines;
    }

    private static SourceFile ParseSource(string source)
    {
        RootedFilePath filePath = TsPathHelpers.RootedFilePathFromNormalized("/oracle/type.ts");
        var options = new SourceFileParseOptions
        {
            FileName = filePath,
            PathKey = CaseSensitivity.CaseSensitive.PathKey(filePath.AsPath()),
        };
        return InternalParser.ParseSourceFile(options, source, ScriptKind.TS);
    }

    private static SourceFile ParseAndBindSource(string source)
    {
        SourceFile file = ParseSource(source);
        Binder.BindSourceFile(file);
        return file;
    }

    private static Node FindFirstNode(Node root, Kind kind)
    {
        Node? found = null;
        bool Visit(Node current)
        {
            if (current.Kind == kind)
            {
                found = current;
                return true;
            }

            return current.ForEachChild(Visit);
        }

        root.ForEachChild(Visit);
        return found ?? throw new InvalidOperationException($"Parsed fixture has no node of kind '{kind}'.");
    }

    private static Node[] FindAllNodes(Node root, Kind kind)
    {
        var found = new List<Node>();
        bool Visit(Node current)
        {
            if (current.Kind == kind)
            {
                found.Add(current);
            }

            return current.ForEachChild(Visit);
        }

        root.ForEachChild(Visit);
        return found.ToArray();
    }

    private static Node SelectTypeNode(SourceFile file, NodeSelector selector)
    {
        Node statement = file.Statements?.Nodes?[0]
            ?? throw new InvalidOperationException("Parsed fixture has no first statement.");
        return selector switch
        {
            NodeSelector.Root => NodeCasts.AsTypeAliasDeclaration(statement).Type
                ?? throw new InvalidOperationException("Type alias has no type node."),
            NodeSelector.TupleFirstElement => NodeCasts.AsTupleTypeNode(
                NodeCasts.AsTypeAliasDeclaration(statement).Type
                ?? throw new InvalidOperationException("Tuple alias has no type node."))
                .Elements?.Nodes?[0]
                ?? throw new InvalidOperationException("Tuple type has no first element."),
            NodeSelector.FunctionReturn => NodeCasts.AsFunctionDeclaration(statement).Type
                ?? throw new InvalidOperationException("Function has no return type."),
            NodeSelector.FunctionParameter => NodeAccessors.Type(
                NodeAccessors.Parameters(statement)?.FirstOrDefault()
                ?? throw new InvalidOperationException("Function has no parameter."))
                ?? throw new InvalidOperationException("Function parameter has no type."),
            NodeSelector.NestedFunctionReturn => NodeCasts.AsFunctionDeclaration(
                NodeCasts.AsBlock(NodeAccessors.Body(statement)
                    ?? throw new InvalidOperationException("Outer function has no body.")).Statements?.Nodes?[0]
                    ?? throw new InvalidOperationException("Nested function fixture is empty.")).Type
                ?? throw new InvalidOperationException("Nested function has no return type."),
            NodeSelector.ContainerMemberType => NodeAccessors.Type(
                (statement.Kind == Kind.InterfaceDeclaration
                    ? NodeCasts.AsInterfaceDeclaration(statement).Members
                    : NodeCasts.AsClassDeclaration(statement).Members)?.Nodes?[0]
                ?? throw new InvalidOperationException("Container fixture has no first member."))
                ?? throw new InvalidOperationException("Container member has no type."),
            NodeSelector.VariableType => NodeAccessors.Type(
                FindFirstNode(file, Kind.VariableDeclaration))
                ?? throw new InvalidOperationException("Variable fixture has no type annotation."),
            NodeSelector.InferType => FindFirstNode(file, Kind.InferType),
            _ => throw new InvalidOperationException("Unknown node selector."),
        };
    }

    private static int VerifyUnsupportedFailures()
    {
        (string Source, string ExpectedToken)[] cases =
        [
            ("type T = string[];", "ArrayType"),
            ("type T = [...string[]];", "ArrayType"),
        ];

        foreach ((string source, string expectedToken) in cases)
        {
            SourceFile file = ParseSource(source);
            Node typeNode = SelectTypeNode(file, NodeSelector.Root);
            var checker = new Checker { StrictNullChecks = true };
            checker.InitializePrimitiveTypes();
            try
            {
                _ = checker.GetTypeFromTypeNode(typeNode);
            }
            catch (NotSupportedException exception) when (
                exception.Message.Contains(expectedToken, StringComparison.Ordinal))
            {
                continue;
            }

            throw new InvalidDataException(
                $"Expected explicit NotSupportedException containing '{expectedToken}' for: {source}");
        }

        (string Source, NodeSelector Selector, string ExpectedToken)[] boundCases =
        [
            ("type T<U> = U extends infer V ? 1 : 2;", NodeSelector.Root, "infer type parameters"),
        ];
        foreach ((string source, NodeSelector selector, string expectedToken) in boundCases)
        {
            SourceFile file = ParseAndBindSource(source);
            Node typeNode = SelectTypeNode(file, selector);
            var checker = new Checker { StrictNullChecks = true };
            checker.InitializePrimitiveTypes();
            try
            {
                _ = checker.GetTypeFromTypeNode(typeNode);
            }
            catch (NotSupportedException exception) when (
                exception.Message.Contains(expectedToken, StringComparison.Ordinal))
            {
                continue;
            }

            throw new InvalidDataException(
                $"Expected explicit NotSupportedException containing '{expectedToken}' for bound: {source}");
        }

        SourceFile declarationFile = ParseSource("type T = string | number;");
        Node declaration = declarationFile.Statements?.Nodes?[0]
            ?? throw new InvalidOperationException("Declaration fixture has no statement.");
        var declarationChecker = new Checker { StrictNullChecks = true };
        declarationChecker.InitializePrimitiveTypes();
        CheckerType direct = declarationChecker.GetTypeFromTypeNode(
            NodeCasts.AsTypeAliasDeclaration(declaration).Type!);
        CheckerType? attached = declarationChecker.TryGetTypeFromTypeNode(declaration);
        if (!ReferenceEquals(direct, attached))
        {
            throw new InvalidDataException("TryGetTypeFromTypeNode did not preserve the declaration type identity.");
        }

        SourceFile tupleDeclarationFile = ParseSource("type T = [string, number];");
        Node tupleDeclaration = tupleDeclarationFile.Statements?.Nodes?[0]
            ?? throw new InvalidOperationException("Tuple declaration fixture has no statement.");
        CheckerType tupleDirect = declarationChecker.GetTypeFromTypeNode(
            NodeCasts.AsTypeAliasDeclaration(tupleDeclaration).Type!);
        CheckerType? tupleAttached = declarationChecker.TryGetTypeFromTypeNode(tupleDeclaration);
        if (!ReferenceEquals(tupleDirect, tupleAttached))
        {
            throw new InvalidDataException("TryGetTypeFromTypeNode did not preserve the tuple type identity.");
        }

        SourceFile mappedFile = ParseAndBindSource("type T = { [K in \"a\"]: number };");
        Node mappedNode = SelectTypeNode(mappedFile, NodeSelector.Root);
        var mappedChecker = new Checker { StrictNullChecks = true };
        mappedChecker.InitializePrimitiveTypes();
        CheckerType mappedDirect = mappedChecker.GetTypeFromTypeNode(mappedNode);
        CheckerType mappedConstraint = mappedChecker.GetConstraintTypeFromMappedType(mappedDirect);
        if ((mappedDirect.ObjectFlags() & ObjectFlags.Mapped) == 0 ||
            !ReferenceEquals(mappedDirect, mappedChecker.GetTypeFromTypeNode(mappedNode)) ||
            (mappedConstraint.Flags() & TypeFlags.StringLiteral) == 0 ||
            Checker.GetStringLiteralValue(mappedConstraint) != "a")
        {
            throw new InvalidDataException("TypeNodes did not delegate mapped types through the mapped-type slice.");
        }

        return cases.Length + boundCases.Length;
    }

    private static int VerifyDeferredReferences()
    {
        SourceFile tupleFile = ParseAndBindSource("type T = [string, number];");
        Node tupleNode = SelectTypeNode(tupleFile, NodeSelector.Root);
        var tupleChecker = new Checker { StrictNullChecks = true };
        tupleChecker.InitializePrimitiveTypes();
        tupleChecker.EnsureEmptyTypeLiteralType();
        tupleChecker.InitializeIndexedAccessTypes();
        SeedGlobalSymbols(tupleChecker, tupleFile);
        CheckerType tupleType = tupleChecker.GetTypeFromTypeNode(tupleNode);
        TypeReference tupleReference = tupleType.AsTypeReference()
            ?? throw new InvalidDataException("Deferred tuple alias did not return a TypeReference.");
        bool tupleArgumentsNullBefore = tupleReference.ResolvedTypeArguments is null;
        uint tupleCountAfterResolution = tupleChecker.TypeCount;
        CheckerType[] tupleArguments = tupleChecker.GetTypeArguments(tupleType) ?? [];
        CheckerType[] repeatedTupleArguments = tupleChecker.GetTypeArguments(tupleType) ?? [];
        if (!tupleArgumentsNullBefore ||
            !ReferenceEquals(tupleReference.Node, tupleNode) ||
            tupleReference.Mapper is not null ||
            tupleReference.Alias().Symbol()?.Name() != "T" ||
            tupleArguments.Length != 2 ||
            !ReferenceEquals(tupleArguments[0], tupleChecker.StringType) ||
            !ReferenceEquals(tupleArguments[1], tupleChecker.NumberType) ||
            !ReferenceEquals(tupleArguments, repeatedTupleArguments) ||
            !ReferenceEquals(tupleReference.ResolvedTypeArguments, tupleArguments) ||
            !ReferenceEquals(tupleType, tupleChecker.GetTypeFromTypeNode(tupleNode)) ||
            tupleChecker.TypeCount != tupleCountAfterResolution)
        {
            throw new InvalidDataException(
                "Deferred tuple reference did not preserve node caches, arguments, or type identity.");
        }

        SourceFile arrayFile = ParseAndBindSource(
            "interface Array<T> {} interface ReadonlyArray<T> {} " +
            "type Mutable = string[]; type Readonly = readonly number[];");
        Node[] arrayAliases = FindAllNodes(arrayFile, Kind.TypeAliasDeclaration);
        if (arrayAliases.Length != 2)
        {
            throw new InvalidDataException("Deferred array fixture must contain two alias declarations.");
        }

        Node mutableNode = NodeCasts.AsTypeAliasDeclaration(arrayAliases[0]).Type
            ?? throw new InvalidDataException("Mutable array alias has no type node.");
        Node readonlyNode = NodeCasts.AsTypeAliasDeclaration(arrayAliases[1]).Type
            ?? throw new InvalidDataException("Readonly array alias has no type node.");
        Node readonlyArrayNode = NodeCasts.AsTypeOperatorNode(readonlyNode).Type
            ?? throw new InvalidDataException("Readonly type operator has no array type node.");
        var arrayChecker = new Checker { StrictNullChecks = true };
        arrayChecker.InitializePrimitiveTypes();
        arrayChecker.EnsureEmptyTypeLiteralType();
        arrayChecker.InitializeIndexedAccessTypes();
        SeedGlobalSymbols(arrayChecker, arrayFile);
        arrayChecker.EnsureArrayLiteralGlobalTypes();
        CheckerType mutableType = arrayChecker.GetTypeFromTypeNode(mutableNode);
        CheckerType readonlyType = arrayChecker.GetTypeFromTypeNode(readonlyNode);
        TypeReference mutableReference = mutableType.AsTypeReference()
            ?? throw new InvalidDataException("Mutable deferred array did not return a TypeReference.");
        TypeReference readonlyReference = readonlyType.AsTypeReference()
            ?? throw new InvalidDataException("Readonly deferred array did not return a TypeReference.");
        CheckerType[] mutableArguments = arrayChecker.GetTypeArguments(mutableType) ?? [];
        CheckerType[] readonlyArguments = arrayChecker.GetTypeArguments(readonlyType) ?? [];
        if (!ReferenceEquals(mutableReference.TargetData, arrayChecker.GlobalArrayType) ||
            !ReferenceEquals(readonlyReference.TargetData, arrayChecker.GlobalReadonlyArrayType) ||
            ReferenceEquals(mutableReference.TargetData, readonlyReference.TargetData) ||
            mutableReference.Node != mutableNode ||
            readonlyReference.Node != readonlyArrayNode ||
            mutableArguments.Length != 1 ||
            readonlyArguments.Length != 1 ||
            !ReferenceEquals(mutableArguments[0], arrayChecker.StringType) ||
            !ReferenceEquals(readonlyArguments[0], arrayChecker.NumberType) ||
            !ReferenceEquals(mutableArguments, arrayChecker.GetTypeArguments(mutableType)) ||
            !ReferenceEquals(readonlyArguments, arrayChecker.GetTypeArguments(readonlyType)))
        {
            throw new InvalidDataException(
                "Deferred array references did not retain global targets, lazy arguments, or cache identity " +
                $"(mutableTarget={ReferenceEquals(mutableReference.TargetData, arrayChecker.GlobalArrayType)}, " +
                $"readonlyTarget={ReferenceEquals(readonlyReference.TargetData, arrayChecker.GlobalReadonlyArrayType)}, " +
                $"distinctTargets={!ReferenceEquals(mutableReference.TargetData, readonlyReference.TargetData)}, " +
                $"mutableNode={ReferenceEquals(mutableReference.Node, mutableNode)}, " +
                $"readonlyNode={ReferenceEquals(readonlyReference.Node, readonlyArrayNode)}, " +
                $"mutableLength={mutableArguments.Length}, readonlyLength={readonlyArguments.Length}, " +
                $"mutableString={mutableArguments.Length == 1 && ReferenceEquals(mutableArguments[0], arrayChecker.StringType)}, " +
                $"readonlyNumber={readonlyArguments.Length == 1 && ReferenceEquals(readonlyArguments[0], arrayChecker.NumberType)}, " +
                $"mutableCache={ReferenceEquals(mutableArguments, arrayChecker.GetTypeArguments(mutableType))}, " +
                $"readonlyCache={ReferenceEquals(readonlyArguments, arrayChecker.GetTypeArguments(readonlyType))}).");
        }

        SourceFile namedFile = ParseAndBindSource(
            "interface Box<T> {} type T = Box<string>; type U = Box<string>;");
        Node[] namedAliases = FindAllNodes(namedFile, Kind.TypeAliasDeclaration);
        if (namedAliases.Length != 2)
        {
            throw new InvalidDataException("Deferred named-reference fixture must contain two aliases.");
        }

        Node firstNamedNode = NodeCasts.AsTypeAliasDeclaration(namedAliases[0]).Type
            ?? throw new InvalidDataException("First named alias has no type node.");
        Node secondNamedNode = NodeCasts.AsTypeAliasDeclaration(namedAliases[1]).Type
            ?? throw new InvalidDataException("Second named alias has no type node.");
        var namedChecker = new Checker { StrictNullChecks = true };
        namedChecker.InitializePrimitiveTypes();
        namedChecker.EnsureEmptyTypeLiteralType();
        namedChecker.InitializeIndexedAccessTypes();
        SeedGlobalSymbols(namedChecker, namedFile);
        CheckerType firstNamed = namedChecker.GetTypeFromTypeNode(firstNamedNode);
        CheckerType secondNamed = namedChecker.GetTypeFromTypeNode(secondNamedNode);
        TypeReference firstNamedReference = firstNamed.AsTypeReference()
            ?? throw new InvalidDataException("First deferred named reference was not a TypeReference.");
        TypeReference secondNamedReference = secondNamed.AsTypeReference()
            ?? throw new InvalidDataException("Second deferred named reference was not a TypeReference.");
        CheckerType[] firstNamedArguments = namedChecker.GetTypeArguments(firstNamed) ?? [];
        CheckerType[] secondNamedArguments = namedChecker.GetTypeArguments(secondNamed) ?? [];
        if (ReferenceEquals(firstNamed, secondNamed) ||
            !ReferenceEquals(firstNamedReference.TargetData, secondNamedReference.TargetData) ||
            ReferenceEquals(firstNamedArguments, secondNamedArguments) ||
            firstNamedArguments.Length != 1 ||
            secondNamedArguments.Length != 1 ||
            !ReferenceEquals(firstNamedArguments[0], namedChecker.StringType) ||
            !ReferenceEquals(secondNamedArguments[0], namedChecker.StringType) ||
            !ReferenceEquals(firstNamedArguments, namedChecker.GetTypeArguments(firstNamed)) ||
            !ReferenceEquals(secondNamedArguments, namedChecker.GetTypeArguments(secondNamed)))
        {
            throw new InvalidDataException(
                "Deferred named references did not share targets while retaining per-node reference and argument identity.");
        }

        return 3;
    }

    private static int VerifySharedNamedReferences()
    {
        SourceFile missingFile = ParseAndBindSource("type T = Missing;");
        Node missingNode = SelectTypeNode(missingFile, NodeSelector.Root);
        Node missingName = NodeCasts.AsTypeReferenceNode(missingNode).TypeName
            ?? throw new InvalidOperationException("Missing type reference has no name.");
        TextRange missingRange = Binder.GetErrorRangeForNode(missingFile, missingName);
        var missingChecker = new Checker { StrictNullChecks = true };
        missingChecker.InitializePrimitiveTypes();
        CheckerType missingType = missingChecker.GetTypeFromTypeNode(missingNode);
        Diagnostic[] missingDiagnostics = missingChecker.GetDiagnosticsForFile(missingFile) ?? [];
        uint missingCount = missingChecker.TypeCount;
        if (missingType.AsIntrinsicType().IntrinsicName() != "error" ||
            missingType.Alias() is null ||
            missingDiagnostics.Length != 1 ||
            missingDiagnostics[0].Code() != 2304 ||
            missingDiagnostics[0].Pos() != missingRange.Pos ||
            missingDiagnostics[0].End() != missingRange.End ||
            !ReferenceEquals(missingChecker.GetTypeFromTypeNode(missingNode), missingType) ||
            missingChecker.TypeCount != missingCount ||
            (missingChecker.GetDiagnosticsForFile(missingFile)?.Length ?? 0) != 1)
        {
            throw new InvalidDataException(
                "Shared missing TypeReference path did not cache the error type and diagnostic.");
        }

        SourceFile genericFile = ParseAndBindSource(
            "function f<T>(x: T): T<string> { return x; }");
        Node genericNode = SelectTypeNode(genericFile, NodeSelector.FunctionReturn);
        var genericChecker = new Checker { StrictNullChecks = true };
        genericChecker.InitializePrimitiveTypes();
        CheckerType genericType = genericChecker.GetTypeFromTypeNode(genericNode);
        Diagnostic[] genericDiagnostics = genericChecker.GetDiagnosticsForFile(genericFile) ?? [];
        if (!ReferenceEquals(genericType, genericChecker.ErrorType) ||
            genericDiagnostics.Length != 1 ||
            genericDiagnostics[0].Code() != 2315 ||
            !genericDiagnostics[0].ToString().Contains("Type 'T' is not generic.", StringComparison.Ordinal))
        {
            throw new InvalidDataException(
                "Shared TypeReference path did not report the non-generic type-parameter diagnostic.");
        }

        SourceFile interfaceFile = ParseAndBindSource(
            "function f(x: I): I { return x; } interface I {}");
        Node interfaceNode = SelectTypeNode(interfaceFile, NodeSelector.FunctionReturn);
        var interfaceChecker = new Checker { StrictNullChecks = true };
        interfaceChecker.InitializePrimitiveTypes();
        SeedGlobalSymbols(interfaceChecker, interfaceFile);
        CheckerType interfaceType = interfaceChecker.GetTypeFromTypeNode(interfaceNode);
        uint interfaceCount = interfaceChecker.TypeCount;
        if ((interfaceType.Flags() & TypeFlags.Object) == 0 ||
            (interfaceType.ObjectFlags() & ObjectFlags.Interface) == 0 ||
            interfaceType.Symbol()?.Name() != "I" ||
            !ReferenceEquals(interfaceChecker.GetTypeFromTypeNode(interfaceNode), interfaceType) ||
            interfaceChecker.TypeCount != interfaceCount ||
            (interfaceChecker.GetDiagnosticsForFile(interfaceFile)?.Length ?? 0) != 0)
        {
            throw new InvalidDataException(
                "Shared TypeReference path did not resolve the interface through global symbols.");
        }

        SourceFile compositeFile = ParseAndBindSource(
            "type A = string; let v: A | number;");
        Node variable = FindFirstNode(compositeFile, Kind.VariableDeclaration);
        Node unionNode = NodeAccessors.Type(variable)
            ?? throw new InvalidOperationException("Composite fixture variable has no type node.");
        var compositeChecker = new Checker { StrictNullChecks = true };
        compositeChecker.InitializePrimitiveTypes();
        SeedGlobalSymbols(compositeChecker, compositeFile);
        CheckerType unionType = compositeChecker.GetTypeFromTypeNode(unionNode);
        CheckerType[] constituents = unionType.Types() ?? [];
        if ((unionType.Flags() & TypeFlags.Union) == 0 ||
            constituents.Length != 2 ||
            !constituents.Any(type => ReferenceEquals(type, compositeChecker.StringType)) ||
            !constituents.Any(type => ReferenceEquals(type, compositeChecker.NumberType)) ||
            (compositeChecker.GetDiagnosticsForFile(compositeFile)?.Length ?? 0) != 0)
        {
            throw new InvalidDataException(
                "Composite TypeNode did not resolve nested named TypeReferences through the shared path.");
        }

        return 4;
    }

    private static int VerifyUniqueSymbolIntegration()
    {
        SourceFile file = ParseAndBindSource(
            "const a: unique symbol = Symbol(); const b: unique symbol = Symbol();");
        Node[] typeOperators = FindAllNodes(file, Kind.TypeOperator);
        if (typeOperators.Length != 2)
        {
            throw new InvalidDataException("Unique-symbol fixture must contain two type operators.");
        }

        var checker = new Checker { StrictNullChecks = true };
        checker.InitializePrimitiveTypes();
        CheckerType first = checker.GetTypeFromTypeNode(typeOperators[0]);
        uint firstCount = checker.TypeCount;
        CheckerType repeated = checker.GetTypeFromTypeNode(typeOperators[0]);
        uint repeatCount = checker.TypeCount;
        CheckerType second = checker.GetTypeFromTypeNode(typeOperators[1]);
        if (!ReferenceEquals(first, repeated) ||
            ReferenceEquals(first, second) ||
            repeatCount != firstCount ||
            checker.TypeCount <= firstCount ||
            (first.Flags() & TypeFlags.UniqueESSymbol) == 0 ||
            (second.Flags() & TypeFlags.UniqueESSymbol) == 0)
        {
            throw new InvalidDataException(
                "Unique-symbol declarations did not produce distinct cached unique symbol types.");
        }

        foreach ((CheckerType type, string expectedSymbolName) in new[]
                 {
                     (first, "a"),
                     (second, "b"),
                 })
        {
            Symbol symbol = type.SymbolValue
                ?? throw new InvalidDataException("Unique symbol type has no declaring symbol.");
            ulong symbolId = (ulong)AstApi.GetSymbolId(symbol);
            string expectedName = AstApi.InternalSymbolNamePrefix + "@" + expectedSymbolName + "@" +
                symbolId.ToString(CultureInfo.InvariantCulture);
            if (symbol.Name() != expectedSymbolName ||
                !string.Equals(type.AsUniqueESSymbolType().Name(), expectedName, StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    "Unique symbol type name did not preserve the upstream symbol-id encoding.");
            }
        }

        return 4;
    }

    private static void SeedGlobalSymbols(Checker checker, SourceFile file)
    {
        checker.CompilerOptions ??= new CompilerOptions();
        if (file.Locals is null || AstApi.IsExternalOrCommonJSModule(file))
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
                Path.Combine(Environment.CurrentDirectory, "..", "upstream", "tsc", "internal"),
                Path.Combine(Environment.CurrentDirectory, ".reference", "TypeScript", "tsc", "internal"),
            ];
        foreach (string candidate in candidates)
        {
            string fullPath = Path.GetFullPath(candidate);
            if (File.Exists(Path.Combine(fullPath, "checker", "types.go")) &&
                File.Exists(Path.Combine(fullPath, "checker", "checker.go")) &&
                File.Exists(Path.Combine(fullPath, "parser", "parser.go")))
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
            "tscs-checktypenodes-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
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
            string virtualPath = Path.Combine(upstreamInternal, "checker", "zz_tscs_typenodes_oracle.go")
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
                    ["GOTOOLCHAIN"] = "go1.27.4",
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
        "module github.com/microsoft/TypeScript/tsc/checktypenodesoracle\n\n" +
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
        "\tfor _, line := range checker.RunTSCSCheckTypeNodesOracle() {\n" +
        "\t\tfmt.Fprintln(w, line)\n" +
        "\t}\n" +
        "\tif err := w.Flush(); err != nil {\n" +
        "\t\tpanic(err)\n" +
        "\t}\n" +
        "}\n";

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
                    $"Go oracle mismatch at line {index + 1}.\nC#: {expectedText}\nGo: {actualText}");
            }
        }
    }

    private static string EscapeJson(string value) => value
        .Replace("\\", "\\\\", StringComparison.Ordinal)
        .Replace("\"", "\\\"", StringComparison.Ordinal);

    private static async Task<string> RunProcessAsync(
        string fileName,
        IEnumerable<string> arguments,
        string workingDirectory,
        IReadOnlyDictionary<string, string> environment)
    {
        var startInfo = new ProcessStartInfo(fileName)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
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
        await process.WaitForExitAsync();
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
