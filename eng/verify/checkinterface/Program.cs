// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7,
// .reference/TypeScript/tsc/internal/checker/checker.go and grammarchecks.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: offline differential verifier for the TypeScriptCS
// Checker/InterfaceChecking slice. It parses and binds real source fixtures,
// invokes the migrated declaration checks, and compares diagnostic fields and
// declared-interface cache state with the pinned Go implementation.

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

namespace CheckInterfaceVerifier;

internal static class Program
{
    private readonly record struct Fixture(string Key, string Source, bool NoImplicitAny = false);

    private static async Task<int> Main(string[] args)
    {
        try
        {
            Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            string upstreamInternal = ResolveUpstreamInternal(args);
            List<string> expected = BuildExpected();
            List<string> actual = await RunGoOracleAsync(upstreamInternal);
            Compare(expected, actual);
            int unsupported = VerifyUnsupportedFailures();

            Console.WriteLine(
                $"PASS checker interface: {expected.Count.ToString(CultureInfo.InvariantCulture)} " +
                "Go differential observations cover interface and type-alias grammar, " +
                "type parameters, constraints/defaults, partial defaulted arguments, rest parameters, " +
                "reserved names, merged exports, " +
                "heritage/base resolution, inherited properties, duplicate members/index signatures, " +
                "index constraints, members, mapped-type properties and aliases, supported type nodes, and diagnostics; " +
                $"{unsupported.ToString(CultureInfo.InvariantCulture)} unsupported paths failed explicitly.");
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
        new("interface.empty", "interface I {}"),
        new("interface.property", "interface I { x: string; }"),
        new("interface.optionalProperty", "interface I { x?: string; }"),
        new("interface.literalUnion", "interface I { x: \"a\" | 1; }"),
        new("interface.unionIntersection", "interface I { a: string | number; b: string & \"x\"; }"),
        new("interface.method", "interface I { m(x: number): string; }"),
        new("interface.functionAndLiteralMembers", "interface I { f: (x: string) => number; obj: { a: boolean; }; }"),
        new("interface.signatures", "interface I { (x: string): number; new (x: string): I; [key: string]: number; x: number; }"),
        new("interface.generic", "interface Box<T> { value: T; }"),
        new("interface.genericConstraint", "interface Box<T extends string> { value: T; }"),
        new("interface.genericDefault", "interface Box<T = string> { value: T; }"),
        new("interface.restArray", "interface I { f(...args: number[]): void; }"),
        new("interface.restReadonlyArray", "interface I { f(...args: readonly number[]): void; }"),
        new("interface.restTuple", "interface I { f(...args: [number, string]): void; }"),
        new("interface.restInvalidPrimitive", "interface I { f(...args: number): void; }"),
        new("interface.partialDefaultValid", "interface Box<T extends string = \"x\", U extends T = T> { first: T; second: U; } type B = Box<\"y\">;"),
        new("interface.partialDefaultConstraintFailure", "interface Box<T extends string = \"x\", U extends T = T> { first: T; second: U; } type B = Box<1>;"),
        new("interface.defaultDependentValid", "interface Pair<T extends string = \"x\", U extends T = T> { first: T; second: U; } type P = Pair;"),
        new("interface.extendsSingle", "interface A { x: string; } interface B extends A { y: number; }"),
        new("interface.extendsMultiple", "interface A { x: string; } interface B { y: number; } interface C extends A, B {}"),
        new("interface.inheritedIdentical", "interface A { x: string; } interface B { x: string; } interface C extends A, B {}"),
        new("interface.extendsConflictingProperties", "interface A { x: string; } interface B { x: number; } interface C extends A, B {}"),
        new("interface.overrideSame", "interface A { x: string; } interface B extends A { x: string; y: number; }"),
        new("interface.merge", "interface I { x: string; } interface I { y: number; }"),
        new("interface.mergeIdenticalGeneric", "interface I<T> { x: T; } interface I<T> { y: T; }"),
        new("interface.mergeGenericMismatch", "interface I<T> {} interface I<U> {}"),
        new("interface.mergeExportedLocal", "export interface I { x: string; } interface I { y: number; }"),
        new("interface.mergeDefaultExportedLocal", "export default interface I { x: string; } interface I { y: number; }"),
        new("interface.reservedName", "interface string {}"),
        new("interface.duplicateProperty", "interface I { x: string; x: number; }"),
        new("interface.duplicateIndex", "interface I { [key: string]: number; [key: string]: string; }"),
        new("interface.indexMismatch", "interface I { [key: string]: number; x: string; }"),
        new("interface.grammarImplements", "interface I implements A {}"),
        new("interface.grammarDuplicateExtends", "interface I extends A {} extends B {}"),
        new("interface.noImplicitAny", "interface I { (); new (); }", NoImplicitAny: true),
        new("alias.primitives", "type A = string; type B = number; type C = boolean;"),
        new("alias.literal", "type A = \"x\"; type B = 42; type C = true;"),
        new("alias.parenthesized", "type A = (string);"),
        new("alias.unionIntersection", "type A = string | number; type B = string & \"x\";"),
        new("alias.genericUnion", "type Maybe<T> = T | string;"),
        new("alias.typeLiteralProperties", "type T = { x: string; y?: number; readonly z: boolean; };"),
        new("alias.typeLiteralJSDoc", "type T = { /** docs */ x: string; };"),
        new("alias.typeLiteralSignatures", "type T = { run(x: number): string; (x: string): number; new (x: boolean): { ok: boolean }; };"),
        new("alias.typeLiteralIndex", "type T = { [key: string]: number; count: number; };"),
        new("alias.typeLiteralIndexMismatch", "type T = { [key: string]: number; name: string; };"),
        new("alias.functionType", "type Fn = (x: number, y?: string) => boolean;"),
        new("alias.functionRestInvalid", "type F = (...args: string) => void;"),
        new("alias.genericFunctionType", "type Fn<T extends string> = (x: T) => T;"),
        new("alias.constructorType", "type Ctor = new (x: string) => { ok: boolean };"),
        new("alias.conditionalConcrete", "type C = string extends string ? number : boolean;"),
        new("alias.conditionalGeneric", "type IsString<T> = T extends string ? true : false;"),
        new("alias.conditionalEmptyTypeLiteral", "type ResolveProps<E> = {} extends E ? {} : { value: E };"),
        new("alias.nestedInstantiation", "type IsString<T> = T extends string ? true : false; type R = IsString<\"x\" | number>;"),
        new("alias.inferInvalid", "type Bad = infer T;"),
        new("alias.inferInConditional", "type Element<T> = T extends { value: infer U } ? U : never;"),
        new("alias.inferConstrainedArgument", "interface Box<T extends string> { value: T; } type Read<T> = T extends Box<infer U> ? U : never;"),
        new("alias.keyOfInterface", "interface I { x: string; y: number; } type K = keyof I;"),
        new("alias.keyOfTypeLiteral", "type K = keyof { x: string; y: number; };"),
        new("alias.indexedAccessValid", "interface I { x: string; y: number; } type V = I[\"x\"];"),
        new("alias.indexedAccessInvalid", "interface I { x: string; y: number; } type V = I[\"missing\"];"),
        new("alias.uniqueSymbolProperty", "type T = { readonly id: unique symbol; };"),
        new("alias.uniqueSymbolInvalid", "type U = unique symbol;"),
        new("interface.uniqueSymbolProperty", "interface I { readonly id: unique symbol; }"),
        new("interface.uniqueSymbolMissingReadonly", "interface I { id: unique symbol; }"),
        new("alias.named", "interface I { x: string; } type A = I;"),
        new("alias.generic", "type Id<T> = T;"),
        new("alias.genericConstraintDefault", "type Id<T extends string = \"x\"> = T;"),
        new("alias.genericConstraintDefaultMismatch", "type Id<T extends string = number> = T;"),
        new("alias.partialGenericDefault", "interface Box<T extends string = \"x\", U extends T = T> { value: U; } type A<U extends string = \"y\"> = Box<U>; type B = A;"),
        new("alias.nestedGenericInstantiation", "type IsString<T> = T extends string ? true : false; type R = IsString<\"x\" | number>;"),
        new("alias.requiredAfterOptional", "type A<T = string, U> = T;"),
        new("alias.defaultForwardReference", "type A<T = U, U = string> = T;"),
        new("alias.duplicateTypeParam", "type A<T, T> = T;"),
        new("alias.reservedName", "type string = number;"),
        new("alias.intrinsicAllowedMapping", "type Uppercase<S extends string> = intrinsic;"),
        new("alias.intrinsicAllowedBuiltin", "type BuiltinIteratorReturn = intrinsic;"),
        new("alias.intrinsicInvalid", "type NotIntrinsic = intrinsic;"),
        new("alias.mergeExportedLocal", "type A = string; export type A = number;"),
        new("alias.circular", "type A = A;"),
        new("alias.forward", "type A = B; type B = string;"),
        new("alias.arrayNoEagerResolution", "type A = string[];"),
        // Positive computed-name controls: literal and late-bound methods on a
        // type literal resolve to matching property symbols in C# and Go.
        new("alias.typeLiteralComputedLiteralMethod", "type T = { [\"x\"](): string; };"),
        new("alias.typeLiteralComputedLateBoundMethod", "declare const key: \"x\"; type T = { [key](): string; };"),
        new("valid-mapped-property", "interface Mapped { value: { [K in \"a\" | \"b\"]: K }; }"),
        new("invalid-mapped-property", "interface Mapped { value: { [K in boolean]: string }; }"),
        new("mapped.any-property", "interface Mapped { value: { [K in any]: string }; }"),
        new("mapped.keyof-property", "interface Mapped<T> { value: { [K in keyof T]: string }; }"),
        new("mapped.keyof-union-property", "interface Mapped<T> { value: { [K in keyof T | \"fixed\"]: string }; }"),
        new("mapped.indexed-template-property", "interface Mapped<T> { value: { [K in keyof T]: T[K] }; }"),
        new("mapped.constrained-generic-property", "interface Mapped<T extends string> { value: { [K in T]: number }; }"),
        new("mapped.remapped-property", "interface Mapped { value: { [K in \"a\" as \"b\" | \"c\"]?: K }; }"),
        new("mapped.invalid-remapped-property", "interface Mapped { value: { [K in \"a\" as boolean]: string }; }"),
        new("mapped.grammar-member-property", "interface Mapped { value: { [K in \"a\"]: string; extra: number }; }"),
        new("mapped.missing-template-property", "interface Mapped { value: { [K in \"a\"] }; }", NoImplicitAny: true),
        new("alias.mapped-property", "type Mapped = { readonly [K in \"a\" | \"b\"]?: K };"),
        new("alias.mapped-generic-property", "type Mapped<T> = { [K in keyof T]: T[K] };"),
        new("alias.mapped-remapped-property", "type Renamed = { [K in \"a\" | \"b\" as \"renamed\"]: K };"),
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

        foreach (Fixture fixture in Fixtures())
        {
            SourceFile file;
            Checker checker;
            Node[] declarations;
            try
            {
                file = ParseAndBind(fixture.Source);
                checker = NewChecker(fixture, file);
                declarations = file.Statements?.Nodes ?? [];
                for (int index = 0; index < declarations.Length; index++)
                {
                    Node declaration = declarations[index];
                    if (declaration.Kind == Kind.InterfaceDeclaration)
                    {
                        checker.CheckInterfaceDeclaration(declaration);
                    }
                    else if (declaration.Kind is Kind.TypeAliasDeclaration or Kind.JSTypeAliasDeclaration)
                    {
                        checker.CheckTypeAliasDeclaration(declaration);
                    }
                }
            }
            catch (Exception exception)
            {
                throw new InvalidOperationException(
                    $"C# fixture '{fixture.Key}' failed: {exception.Message}",
                    exception);
            }

            Diagnostic[] diagnostics = checker.GetDiagnosticsForFile(file) ?? [];
            Emit(fixture.Key + ".count", diagnostics.Length);
            for (int index = 0; index < diagnostics.Length; index++)
            {
                Diagnostic diagnostic = diagnostics[index];
                string item = fixture.Key + "." + index.ToString(CultureInfo.InvariantCulture);
                Emit(item + ".code", diagnostic.Code());
                Emit(item + ".category", (int)diagnostic.Category());
                Emit(item + ".pos", diagnostic.Pos());
                Emit(item + ".end", diagnostic.End());
                Emit(item + ".key", diagnostic.MessageKey().ToString());
                Emit(item + ".text", diagnostic.ToString());
                Diagnostic[] chain = diagnostic.MessageChain() ?? [];
                Emit(item + ".chain.count", chain.Length);
                for (int chainIndex = 0; chainIndex < chain.Length; chainIndex++)
                {
                    string chainPrefix = item + ".chain." + chainIndex.ToString(CultureInfo.InvariantCulture);
                    Diagnostic entry = chain[chainIndex];
                    Emit(chainPrefix + ".code", entry.Code());
                    Emit(chainPrefix + ".category", (int)entry.Category());
                    Emit(chainPrefix + ".pos", entry.Pos());
                    Emit(chainPrefix + ".end", entry.End());
                    Emit(chainPrefix + ".key", entry.MessageKey().ToString());
                    Emit(chainPrefix + ".text", entry.ToString());
                }

                Diagnostic[] related = diagnostic.RelatedInformation() ?? [];
                Emit(item + ".related.count", related.Length);
                for (int relatedIndex = 0; relatedIndex < related.Length; relatedIndex++)
                {
                    string relatedPrefix = item + ".related." + relatedIndex.ToString(CultureInfo.InvariantCulture);
                    Diagnostic entry = related[relatedIndex];
                    Emit(relatedPrefix + ".code", entry.Code());
                    Emit(relatedPrefix + ".category", (int)entry.Category());
                    Emit(relatedPrefix + ".pos", entry.Pos());
                    Emit(relatedPrefix + ".end", entry.End());
                    Emit(relatedPrefix + ".key", entry.MessageKey().ToString());
                    Emit(relatedPrefix + ".text", entry.ToString());
                }
            }

            EmitDeclarationState(lines, fixture.Key, checker, declarations);
        }

        return lines;
    }

    private static void EmitDeclarationState(
        List<string> lines,
        string fixtureKey,
        Checker checker,
        Node[] declarations)
    {
        for (int index = 0; index < declarations.Length; index++)
        {
            Node declaration = declarations[index];
            if (declaration.Kind is not (Kind.InterfaceDeclaration or Kind.TypeAliasDeclaration or Kind.JSTypeAliasDeclaration))
            {
                continue;
            }

            string prefix = fixtureKey + ".decl." + index.ToString(CultureInfo.InvariantCulture);
            Symbol? symbol = NodeAccessors.DeclarationData(declaration)?.Symbol;
            lines.Add(prefix + ".symbolNull\t" + (symbol is null ? "true" : "false"));
            if (symbol is null)
            {
                continue;
            }

            if (declaration.Kind == Kind.InterfaceDeclaration)
            {
                DeclaredTypeLinks links = checker.DeclaredTypeLinks.Get(symbol);
                lines.Add(prefix + ".interfaceChecked\t" + (links.InterfaceChecked ? "true" : "false"));
                lines.Add(prefix + ".indexSignaturesChecked\t" + (links.IndexSignaturesChecked ? "true" : "false"));
                lines.Add(prefix + ".typeParametersChecked\t" + (links.TypeParametersChecked ? "true" : "false"));
                CheckerType? declared = links.DeclaredType;
                lines.Add(prefix + ".declaredNull\t" + (declared is null ? "true" : "false"));
                if (declared is not null)
                {
                    InterfaceType interfaceType = declared.AsInterfaceType()!;
                    lines.Add(prefix + ".declaredFlags\t" + ((uint)declared.Flags()).ToString(CultureInfo.InvariantCulture));
                    lines.Add(prefix + ".objectFlags\t" + ((uint)declared.ObjectFlags()).ToString(CultureInfo.InvariantCulture));
                    lines.Add(prefix + ".baseCount\t" + (interfaceType.ResolvedBaseTypes?.Length ?? 0).ToString(CultureInfo.InvariantCulture));
                    lines.Add(prefix + ".localTypeParamCount\t" + (interfaceType.LocalTypeParameters()?.Length ?? 0).ToString(CultureInfo.InvariantCulture));
                    lines.Add(prefix + ".thisNull\t" + (interfaceType.ThisTypeData is null ? "true" : "false"));
                }
            }
            else
            {
                Node? typeNode = NodeAccessors.Type(declaration);
                if (typeNode is not null && ShouldProbeAliasTypeNode(typeNode))
                {
                    CheckerType? nodeType = checker.TypeNodeLinks.TryGet(typeNode)?.ResolvedType;
                    lines.Add(prefix + ".aliasNodeResolvedNull\t" + (nodeType is null ? "true" : "false"));
                    if (nodeType is not null)
                    {
                        EmitAliasTypeShape(lines, prefix + ".aliasNode", checker, nodeType, symbol);
                    }

                    CheckerType declared = checker.GetDeclaredTypeOfSymbol(symbol);
                    lines.Add(
                        prefix + ".aliasDeclaredSameAsNode\t" +
                        (nodeType is not null && ReferenceEquals(declared, nodeType) ? "true" : "false"));
                    EmitAliasTypeShape(lines, prefix + ".aliasDeclared", checker, declared, symbol);
                    TypeAliasLinks aliasLinks = checker.TypeAliasLinks.Get(symbol);
                    lines.Add(
                        prefix + ".aliasLinksDeclaredSame\t" +
                        (ReferenceEquals(aliasLinks.DeclaredType, declared) ? "true" : "false"));
                    lines.Add(
                        prefix + ".aliasTypeParamCount\t" +
                        (aliasLinks.TypeParameters?.Length ?? 0).ToString(CultureInfo.InvariantCulture));
                    lines.Add(
                        prefix + ".aliasInstCount\t" +
                        (aliasLinks.Instantiations?.Count ?? 0).ToString(CultureInfo.InvariantCulture));
                }
                else if (typeNode is { Kind: Kind.ConditionalType })
                {
                    Node? inferNode = FindFirstNode(typeNode, Kind.InferType);
                    Node? typeParameterNode = inferNode is null
                        ? null
                        : NodeCasts.AsInferTypeNode(inferNode).TypeParameter;
                    Symbol? typeParameterSymbol = typeParameterNode is null
                        ? null
                        : NodeAccessors.DeclarationData(typeParameterNode)?.Symbol;
                    if (typeParameterSymbol is not null)
                    {
                        CheckerType typeParameter = checker.GetDeclaredTypeOfTypeParameter(typeParameterSymbol);
                        CheckerType? constraint = typeParameter.AsTypeParameter().Constraint is not null
                            ? checker.GetConstraintOfTypeParameter(typeParameter)
                            : null;
                        lines.Add(prefix + ".aliasInferConstraintNull\t" + (constraint is null ? "true" : "false"));
                        if (constraint is not null)
                        {
                            lines.Add(
                                prefix + ".aliasInferConstraintFlags\t" +
                                ((uint)constraint.Flags()).ToString(CultureInfo.InvariantCulture));
                            lines.Add(
                                prefix + ".aliasInferConstraintKind\t" +
                                ((byte)constraint.Kind()).ToString(CultureInfo.InvariantCulture));
                        }
                    }
                }
            }
        }
    }

    private static Node? FindFirstNode(Node root, Kind kind)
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

        _ = root.ForEachChild(Visit);
        return found;
    }

    private static bool ShouldProbeAliasTypeNode(Node node)
    {
        bool supported = node.Kind is
            Kind.UnionType or Kind.IntersectionType or Kind.TypeLiteral or
            Kind.FunctionType or Kind.ConstructorType or Kind.ConditionalType or
            Kind.InferType or Kind.IndexedAccessType or Kind.TypeOperator or Kind.MappedType;
        if (!supported)
        {
            return false;
        }

        if (node.Kind != Kind.ConditionalType)
        {
            return true;
        }

        bool containsInfer = false;
        bool Visit(Node current)
        {
            if (current.Kind == Kind.InferType)
            {
                containsInfer = true;
                return true;
            }

            return current.ForEachChild(Visit);
        }

        _ = node.ForEachChild(Visit);
        return !containsInfer;
    }

    private static void EmitAliasTypeShape(
        List<string> lines,
        string prefix,
        Checker checker,
        CheckerType type,
        Symbol declarationSymbol)
    {
        lines.Add(prefix + ".flags\t" + ((uint)type.Flags()).ToString(CultureInfo.InvariantCulture));
        lines.Add(prefix + ".objectFlags\t" + ((uint)type.ObjectFlags()).ToString(CultureInfo.InvariantCulture));
        lines.Add(prefix + ".kind\t" + ((byte)type.Kind()).ToString(CultureInfo.InvariantCulture));
        TypeAlias? alias = type.Alias();
        lines.Add(prefix + ".aliasNull\t" + (alias is null ? "true" : "false"));
        if (alias is not null)
        {
            Symbol? aliasSymbol = alias.Symbol();
            lines.Add(prefix + ".aliasSymbolNull\t" + (aliasSymbol is null ? "true" : "false"));
            if (aliasSymbol is not null)
            {
                lines.Add(
                    prefix + ".aliasSymbolSameDeclaration\t" +
                    (ReferenceEquals(aliasSymbol, declarationSymbol) ? "true" : "false"));
                lines.Add(prefix + ".aliasSymbolName\t" + aliasSymbol.Name());
                lines.Add(
                    prefix + ".aliasSymbolFlags\t" +
                    ((uint)aliasSymbol.Flags()).ToString(CultureInfo.InvariantCulture));
            }

            CheckerType[] typeArguments = alias.TypeArguments() ?? [];
            lines.Add(prefix + ".aliasTypeArgsNull\t" + (alias.TypeArguments() is null ? "true" : "false"));
            lines.Add(
                prefix + ".aliasTypeArgCount\t" +
                typeArguments.Length.ToString(CultureInfo.InvariantCulture));
            for (int index = 0; index < typeArguments.Length; index++)
            {
                string item = prefix + ".aliasTypeArg." + index.ToString(CultureInfo.InvariantCulture);
                lines.Add(item + ".flags\t" + ((uint)typeArguments[index].Flags()).ToString(CultureInfo.InvariantCulture));
                lines.Add(item + ".kind\t" + ((byte)typeArguments[index].Kind()).ToString(CultureInfo.InvariantCulture));
            }
        }

        if ((type.Flags() & (TypeFlags.Union | TypeFlags.Intersection)) != 0)
        {
            CheckerType[] constituents = type.Types() ?? [];
            lines.Add(
                prefix + ".constituentCount\t" +
                constituents.Length.ToString(CultureInfo.InvariantCulture));
            for (int index = 0; index < constituents.Length; index++)
            {
                string item = prefix + ".constituent." + index.ToString(CultureInfo.InvariantCulture);
                lines.Add(item + ".flags\t" + ((uint)constituents[index].Flags()).ToString(CultureInfo.InvariantCulture));
                lines.Add(item + ".kind\t" + ((byte)constituents[index].Kind()).ToString(CultureInfo.InvariantCulture));
            }
        }

        if ((type.Flags() & TypeFlags.Object) != 0)
        {
            Symbol[] properties = checker.GetPropertiesOfObjectType(type) ?? [];
            lines.Add(prefix + ".propertyCount\t" + properties.Length.ToString(CultureInfo.InvariantCulture));
            for (int index = 0; index < properties.Length; index++)
            {
                Symbol property = properties[index];
                string item = prefix + ".property." + index.ToString(CultureInfo.InvariantCulture);
                lines.Add(item + ".name\t" + property.Name());
                lines.Add(item + ".flags\t" + ((uint)property.Flags()).ToString(CultureInfo.InvariantCulture));
                lines.Add(item + ".checkFlags\t" + ((uint)property.CheckFlags()).ToString(CultureInfo.InvariantCulture));
                CheckerType propertyType = (type.ObjectFlags() & ObjectFlags.Mapped) != 0
                    ? checker.GetTypeOfMappedSymbolFromMappedTypes(property)
                    : checker.GetTypeOfSymbol(property);
                lines.Add(item + ".typeFlags\t" + ((uint)propertyType.Flags()).ToString(CultureInfo.InvariantCulture));
                lines.Add(item + ".typeKind\t" + ((byte)propertyType.Kind()).ToString(CultureInfo.InvariantCulture));
            }

            EmitSignatureList(lines, checker, prefix + ".call", checker.GetSignaturesOfType(type, SignatureKind.Call));
            EmitSignatureList(lines, checker, prefix + ".construct", checker.GetSignaturesOfType(type, SignatureKind.Construct));

            IndexInfo[] indexInfos = checker.GetIndexInfosOfType(type) ?? [];
            lines.Add(prefix + ".indexCount\t" + indexInfos.Length.ToString(CultureInfo.InvariantCulture));
            for (int index = 0; index < indexInfos.Length; index++)
            {
                IndexInfo info = indexInfos[index];
                string item = prefix + ".index." + index.ToString(CultureInfo.InvariantCulture);
                lines.Add(item + ".keyFlags\t" + ((uint)info.KeyTypeData!.Flags()).ToString(CultureInfo.InvariantCulture));
                lines.Add(item + ".keyKind\t" + ((byte)info.KeyTypeData.Kind()).ToString(CultureInfo.InvariantCulture));
                lines.Add(item + ".valueFlags\t" + ((uint)info.ValueTypeData!.Flags()).ToString(CultureInfo.InvariantCulture));
                lines.Add(item + ".valueKind\t" + ((byte)info.ValueTypeData.Kind()).ToString(CultureInfo.InvariantCulture));
                lines.Add(item + ".readonly\t" + (info.IsReadonlyData ? "true" : "false"));
            }
        }

        if ((type.Flags() & TypeFlags.Conditional) != 0)
        {
            ConditionalType conditional = type.AsConditionalType();
            CheckerType checkType = conditional.CheckTypeData
                ?? throw new InvalidOperationException("ConditionalType has no check type.");
            CheckerType extendsType = conditional.ExtendsTypeData
                ?? throw new InvalidOperationException("ConditionalType has no extends type.");
            lines.Add(prefix + ".conditionalCheckFlags\t" + ((uint)checkType.Flags()).ToString(CultureInfo.InvariantCulture));
            lines.Add(prefix + ".conditionalCheckKind\t" + ((byte)checkType.Kind()).ToString(CultureInfo.InvariantCulture));
            lines.Add(prefix + ".conditionalExtendsFlags\t" + ((uint)extendsType.Flags()).ToString(CultureInfo.InvariantCulture));
            lines.Add(prefix + ".conditionalExtendsKind\t" + ((byte)extendsType.Kind()).ToString(CultureInfo.InvariantCulture));
            CheckerType trueType = checker.GetTrueTypeFromConditionalType(type);
            CheckerType falseType = checker.GetFalseTypeFromConditionalType(type);
            lines.Add(prefix + ".conditionalTrueFlags\t" + ((uint)trueType.Flags()).ToString(CultureInfo.InvariantCulture));
            lines.Add(prefix + ".conditionalTrueKind\t" + ((byte)trueType.Kind()).ToString(CultureInfo.InvariantCulture));
            lines.Add(prefix + ".conditionalFalseFlags\t" + ((uint)falseType.Flags()).ToString(CultureInfo.InvariantCulture));
            lines.Add(prefix + ".conditionalFalseKind\t" + ((byte)falseType.Kind()).ToString(CultureInfo.InvariantCulture));
        }

        if ((type.Flags() & TypeFlags.IndexedAccess) != 0)
        {
            IndexedAccessType indexed = type.AsIndexedAccessType();
            CheckerType objectType = indexed.ObjectTypeData
                ?? throw new InvalidOperationException("IndexedAccessType has no object type.");
            CheckerType indexType = indexed.IndexTypeData
                ?? throw new InvalidOperationException("IndexedAccessType has no index type.");
            lines.Add(prefix + ".indexedObjectFlags\t" + ((uint)objectType.Flags()).ToString(CultureInfo.InvariantCulture));
            lines.Add(prefix + ".indexedObjectKind\t" + ((byte)objectType.Kind()).ToString(CultureInfo.InvariantCulture));
            lines.Add(prefix + ".indexedIndexFlags\t" + ((uint)indexType.Flags()).ToString(CultureInfo.InvariantCulture));
            lines.Add(prefix + ".indexedIndexKind\t" + ((byte)indexType.Kind()).ToString(CultureInfo.InvariantCulture));
        }
    }

    private static void EmitSignatureList(
        List<string> lines,
        Checker checker,
        string prefix,
        Signature[]? signatures)
    {
        Signature[] entries = signatures ?? [];
        lines.Add(prefix + ".count\t" + entries.Length.ToString(CultureInfo.InvariantCulture));
        for (int index = 0; index < entries.Length; index++)
        {
            Signature signature = entries[index];
            string item = prefix + "." + index.ToString(CultureInfo.InvariantCulture);
            lines.Add(item + ".flags\t" + ((uint)signature.Flags()).ToString(CultureInfo.InvariantCulture));
            lines.Add(item + ".minArgs\t" + signature.MinArgumentCount().ToString(CultureInfo.InvariantCulture));
            CheckerType[] typeParameters = signature.TypeParameters() ?? [];
            lines.Add(
                item + ".typeParamCount\t" +
                typeParameters.Length.ToString(CultureInfo.InvariantCulture));
            for (int parameterIndex = 0; parameterIndex < typeParameters.Length; parameterIndex++)
            {
                string parameterItem = item + ".typeParam." + parameterIndex.ToString(CultureInfo.InvariantCulture);
                lines.Add(parameterItem + ".flags\t" + ((uint)typeParameters[parameterIndex].Flags()).ToString(CultureInfo.InvariantCulture));
                lines.Add(parameterItem + ".kind\t" + ((byte)typeParameters[parameterIndex].Kind()).ToString(CultureInfo.InvariantCulture));
            }

            Symbol[] parameters = signature.Parameters() ?? [];
            lines.Add(item + ".parameterCount\t" + parameters.Length.ToString(CultureInfo.InvariantCulture));
            for (int parameterIndex = 0; parameterIndex < parameters.Length; parameterIndex++)
            {
                Symbol parameter = parameters[parameterIndex];
                CheckerType parameterType = checker.GetTypeOfParameter(parameter);
                string parameterItem = item + ".parameter." + parameterIndex.ToString(CultureInfo.InvariantCulture);
                lines.Add(parameterItem + ".name\t" + parameter.Name());
                lines.Add(parameterItem + ".flags\t" + ((uint)parameter.Flags()).ToString(CultureInfo.InvariantCulture));
                lines.Add(parameterItem + ".typeFlags\t" + ((uint)parameterType.Flags()).ToString(CultureInfo.InvariantCulture));
                lines.Add(parameterItem + ".typeKind\t" + ((byte)parameterType.Kind()).ToString(CultureInfo.InvariantCulture));
            }

            CheckerType returnType = checker.GetReturnTypeOfSignature(signature);
            lines.Add(item + ".returnFlags\t" + ((uint)returnType.Flags()).ToString(CultureInfo.InvariantCulture));
            lines.Add(item + ".returnKind\t" + ((byte)returnType.Kind()).ToString(CultureInfo.InvariantCulture));
        }
    }

    private static Checker NewChecker(Fixture fixture, SourceFile file)
    {
        var checker = new Checker
        {
            StrictNullChecks = true,
            ExactOptionalPropertyTypes = false,
            NoImplicitAny = fixture.NoImplicitAny,
            UseUnknownInCatchVariables = false,
            CompilerOptions = new CompilerOptions(),
        };
        checker.InitializePrimitiveTypes();
        InitializeObjectSentinels(checker);
        InitializeArrayTargets(checker);
        SeedGlobalSymbols(checker, file);
        return checker;
    }

    private static void InitializeArrayTargets(Checker checker)
    {
        CheckerType arrayTarget = checker.NewObjectType(
            ObjectFlags.Interface,
            checker.NewSymbol(SymbolFlags.Interface, "Array"));
        InitializeArrayTarget(checker, arrayTarget);
        checker.GlobalArrayType = arrayTarget;

        CheckerType readonlyArrayTarget = checker.NewObjectType(
            ObjectFlags.Interface,
            checker.NewSymbol(SymbolFlags.Interface, "ReadonlyArray"));
        InitializeArrayTarget(checker, readonlyArrayTarget);
        checker.GlobalReadonlyArrayType = readonlyArrayTarget;

        checker.AnyArrayType = checker.CreateTypeReference(arrayTarget, [checker.AnyType!]);
        checker.AnyReadonlyArrayType = checker.CreateTypeReference(
            readonlyArrayTarget,
            [checker.AnyType!]);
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

    private static void InitializeObjectSentinels(Checker checker)
    {
        CheckerType empty = checker.NewObjectType(ObjectFlags.Anonymous, null);
        checker.SetStructuredTypeMembers(empty, null, null, null, null);
        checker.EmptyObjectType = empty;

        CheckerType globalObject = NewResolvedObject(
            checker,
            MakeProperty(checker, "toString", checker.StringType!, SymbolFlags.Property, CheckFlags.None));
        CheckerType globalFunction = NewResolvedObject(
            checker,
            MakeProperty(checker, "apply", checker.StringType!, SymbolFlags.Property, CheckFlags.None));
        CheckerType globalCallable = NewResolvedObject(
            checker,
            MakeProperty(checker, "call", checker.StringType!, SymbolFlags.Property, CheckFlags.None));
        CheckerType globalNewable = NewResolvedObject(
            checker,
            MakeProperty(checker, "construct", checker.StringType!, SymbolFlags.Property, CheckFlags.None));
        checker.GlobalObjectType = globalObject;
        checker.GlobalFunctionType = globalFunction;
        checker.GlobalCallableFunctionType = globalCallable;
        checker.GlobalNewableFunctionType = globalNewable;
        checker.GlobalStringType = NewResolvedObject(checker);
        checker.GlobalNumberType = NewResolvedObject(checker);
        checker.GlobalBigIntType = NewResolvedObject(checker);
        checker.GlobalBooleanType = NewResolvedObject(checker);
        checker.GlobalESSymbolType = NewResolvedObject(checker);
        checker.AnyBaseTypeIndexInfo = IndexInfo.NewIndexInfo(
            checker.UnknownType!,
            checker.AnyType!,
            isReadonly: false,
            declaration: null);
    }

    private static CheckerType NewResolvedObject(Checker checker, params Symbol[] properties)
    {
        CheckerType type = checker.NewObjectType(ObjectFlags.Anonymous, null);
        SymbolTable? members = null;
        if (properties.Length != 0)
        {
            members = SymbolTable.NewSymbolTableWithCapacity(properties.Length);
            for (int index = 0; index < properties.Length; index++)
            {
                members.Set(properties[index].Name(), properties[index]);
            }
        }

        checker.SetStructuredTypeMembers(type, members, null, null, null);
        return type;
    }

    private static Symbol MakeProperty(
        Checker checker,
        string name,
        CheckerType type,
        SymbolFlags flags,
        CheckFlags checkFlags)
    {
        Symbol symbol = checker.NewSymbolEx(flags, name, checkFlags);
        checker.ValueSymbolLinks.Get(symbol).ResolvedType = type;
        return symbol;
    }

    private static void SeedGlobalSymbols(Checker checker, SourceFile file)
    {
        if (AstApi.IsExternalOrCommonJSModule(file) || file.Locals is null)
        {
            return;
        }

        foreach ((string _, Symbol? symbol) in file.Locals.All())
        {
            if (symbol is not null)
            {
                checker.MergeGlobalSymbol(symbol);
            }
        }
    }

    private static SourceFile ParseAndBind(string source)
    {
        RootedFilePath filePath = TsPathHelpers.RootedFilePathFromNormalized("/oracle/check-interface.ts");
        var options = new SourceFileParseOptions
        {
            FileName = filePath,
            PathKey = CaseSensitivity.CaseSensitive.PathKey(filePath.AsPath()),
        };
        SourceFile file = InternalParser.ParseSourceFile(options, source, ScriptKind.TS);
        Binder.BindSourceFile(file);
        return file;
    }

    private static int VerifyUnsupportedFailures()
    {
        (string Source, string ExpectedToken)[] cases =
        [
            ("type B = string?;", "KindJSDocNullableType"),
            ("type GetX<T extends { x: string }> = T[\"x\"];", "Type flags 'Index' require checker relation support"),
            ("interface A { x: string; } interface B extends A { x: number; }", "structured object, generic, or JSX relation diagnostics"),
            ("interface I { get x(): string; }", "accessor declarations in interfaces"),
            ("interface I { [\"x\"]: string; }", "computed interface member names"),
        ];

        foreach ((string source, string expectedToken) in cases)
        {
            SourceFile file = ParseAndBind(source);
            Fixture fixture = new("unsupported", source);
            Checker checker = NewChecker(fixture, file);
            ExpectUnsupported(() => RunDeclarations(checker, file), expectedToken);
        }

        return cases.Length;
    }

    private static void RunDeclarations(Checker checker, SourceFile file)
    {
        Node[] declarations = file.Statements?.Nodes ?? [];
        for (int index = 0; index < declarations.Length; index++)
        {
            Node declaration = declarations[index];
            if (declaration.Kind == Kind.InterfaceDeclaration)
            {
                checker.CheckInterfaceDeclaration(declaration);
            }
            else if (declaration.Kind is Kind.TypeAliasDeclaration or Kind.JSTypeAliasDeclaration)
            {
                checker.CheckTypeAliasDeclaration(declaration);
            }
        }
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
        catch (NotSupportedException exception)
        {
            throw new InvalidDataException(
                $"Expected explicit NotSupportedException containing '{expectedToken}', " +
                $"but observed: {exception.Message}",
                exception);
        }

        throw new InvalidDataException(
            $"Expected explicit NotSupportedException containing '{expectedToken}'.");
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
            "tscs-checkinterface-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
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
            string virtualPath = Path.Combine(upstreamInternal, "checker", "zz_tscs_checkinterface_oracle.go")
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
        "module github.com/microsoft/TypeScript/tsc/checkinterfaceoracle\n\n" +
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
        "\tfor _, line := range checker.RunTSCSCheckInterfaceOracle() {\n" +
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
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("The Go oracle process exceeded 90 seconds.");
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
                int start = Math.Max(0, index - 2);
                int end = Math.Min(count, index + 3);
                string expectedContext = string.Join(
                    "\n",
                    Enumerable.Range(start, end - start)
                        .Select(position => position < expected.Count ? expected[position] : "<missing>"));
                string actualContext = string.Join(
                    "\n",
                    Enumerable.Range(start, end - start)
                        .Select(position => position < actual.Count ? actual[position] : "<missing>"));
                string fixturePrefix = string.Join(
                    ".",
                    expectedText.Split('\t', 2)[0].Split('.', 3).Take(2));
                string expectedFixture = string.Join(
                    "\n",
                    expected.Where(line => line.StartsWith(fixturePrefix + ".", StringComparison.Ordinal)));
                string actualFixture = string.Join(
                    "\n",
                    actual.Where(line => line.StartsWith(fixturePrefix + ".", StringComparison.Ordinal)));
                throw new InvalidDataException(
                    $"Go oracle mismatch at line {(index + 1).ToString(CultureInfo.InvariantCulture)}.\n" +
                    $"C#: {expectedText}\nGo: {actualText}\n" +
                    $"C# context:\n{expectedContext}\nGo context:\n{actualContext}\n" +
                    $"C# fixture:\n{expectedFixture}\nGo fixture:\n{actualFixture}");
            }
        }
    }

    private static string EscapeJson(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal);
}
