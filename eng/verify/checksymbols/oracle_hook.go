// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go,
// types.go, parser/parser.go, and binder/binder.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: offline oracle hook compiled only into a temporary
// overlay of the pinned upstream checker package. It binds real parsed files and
// invokes GetTypeOfSymbol on declarations for C# differential comparison.

package checker

import (
	"fmt"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/binder"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/diagnostics"
	"github.com/microsoft/TypeScript/tsc/internal/evaluator"
	"github.com/microsoft/TypeScript/tsc/internal/jsnum"
	"github.com/microsoft/TypeScript/tsc/internal/parser"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
)

type symbolOracleFixture struct {
	key      string
	source   string
	selector string
}

type symbolOracleConfig struct {
	suffix            string
	strictNullChecks  bool
	exactOptional     bool
	useUnknownInCatch bool
}

var symbolOracleFixtures = []symbolOracleFixture{
	{"variable.string", "let x: string;", "variable"},
	{"variable.number", "let x: number;", "variable"},
	{"variable.boolean", "let x: boolean;", "variable"},
	{"variable.any", "let x: any;", "variable"},
	{"variable.unknown", "let x: unknown;", "variable"},
	{"variable.never", "let x: never;", "variable"},
	{"variable.void", "let x: void;", "variable"},
	{"variable.null", "let x: null;", "variable"},
	{"variable.undefined", "let x: undefined;", "variable"},
	{"variable.bigint", "let x: bigint;", "variable"},
	{"variable.symbol", "let x: symbol;", "variable"},
	{"variable.object", "let x: object;", "variable"},
	{"variable.literalString", `let x: "hello";`, "variable"},
	{"variable.literalNumber", "let x: 42;", "variable"},
	{"variable.negativeNumber", "let x: -42;", "variable"},
	{"variable.literalBoolean", "let x: true;", "variable"},
	{"variable.union", "let x: string | number | false;", "variable"},
	{"variable.unionNamedAlias", "type A = string; let v: A | number;", "variable"},
	{"variable.unionNamedInterface", "interface I {} let v: I | null;", "variable"},
	{"variable.intersection", `let x: string & "a";`, "variable"},
	{"variable.parenthesized", "let x: (string | number);", "variable"},
	{"variable.initializerAnnotated", `let x: number = "ignored";`, "variable"},
	{"variable.constAnnotated", "const x: string = 42;", "variable"},
	{"variable.unannotated", "let x;", "variable"},
	{"parameter.string", "function f(x: string) {}", "parameter"},
	{"parameter.optionalNumber", "function f(x?: number) {}", "parameter"},
	{"parameter.unionOptional", "function f(x?: string | null) {}", "parameter"},
	{"parameter.symbol", "function f(x: symbol) {}", "parameter"},
	{"parameter.functionExpression", "const f = function (x: string): number { return 1; };", "parameter"},
	{"parameter.arrowExplicit", "const f = (x: string): number => 1;", "parameter"},
	{"parameter.objectMethod", "const o = { m(x: string): number { return 1; } };", "parameter"},
	{"property.signatureString", "interface I { x: string; }", "propertySignature"},
	{"property.signatureOptional", "interface I { x?: string; }", "propertySignature"},
	{"property.signatureOptionalLiteral", `interface I { x?: "a" | 1; }`, "propertySignature"},
	{"property.classString", "class C { x: string; }", "property"},
	{"property.classOptional", "class C { x?: string; }", "property"},
	{"property.classReadonlyOptional", "class C { readonly x?: number; }", "property"},
	{"property.classSymbol", "class C { x: symbol; }", "property"},
	{"catch.any", "try {} catch (e: any) {}", "catch"},
	{"catch.unknown", "try {} catch (e: unknown) {}", "catch"},
	{"catch.disallowedString", "try {} catch (e: string) {}", "catch"},
	{"catch.unannotated", "try {} catch (e) {}", "catch"},
	{"symbol.interfaceOnly", "interface I {}", "interface"},
	{"alias.primitive", "type A = string; let v: A;", "variable"},
	{"alias.forward", "type A = B; type B = string; let v: A;", "variable"},
	{"alias.forwardChain", "type A = B; type B = C; type C = number; let v: A;", "variable"},
	{"alias.generic", "type Id<T> = T; let v: Id<string>;", "variable"},
	{"alias.genericNumber", "type Id<T> = T; let v: Id<number>;", "variable"},
	{"alias.genericDefault", "type Box<T = string> = T; let v: Box;", "variable"},
	{"alias.exported", "export type A = string; let v: A;", "variable"},
	{"alias.blockLocal", "function f() { type A = number; let v: A; }", "variable"},
	{"alias.circular", "type A = A; let v: A;", "variable"},
	{"alias.mutualCircular", "type A = B; type B = A; let v: A;", "variable"},
	{"alias.unionMetadata", "type A = string | number; let x: A;", "variable"},
	{"alias.nested", "type Id<T> = T; type A = Id<string>; let x: A;", "variable"},
	{"alias.nestedUnion", "type Inner<T> = T | number; type Outer<T> = Inner<T>; let x: Outer<string>;", "variable"},
	{"alias.nestedNonGenericHost", "type Inner<T> = T | number; type A = Inner<string>; let x: A;", "variable"},
	{"alias.nestedReordered", "type Pair<A, B> = A | B; type Swap<A, B> = Pair<B, A>; let x: Swap<string, number>;", "variable"},
	{"alias.nestedParenthesized", "type Inner<T> = T | number; type Outer<T> = (Inner<T>); let x: Outer<boolean>;", "variable"},
	{"alias.nestedLocal", "type Inner<T> = T | number; function f() { type Local<T> = Inner<T>; let x: Local<string>; }", "variable"},
	{"alias.nestedLocalPriority", "function f() { type Inner<T> = T | number; type Outer<T> = Inner<T>; let x: Outer<string>; }", "variable"},
	{"alias.nestedImported", "namespace N { export type Id<T> = T | number; } import Alias = N.Id; let x: Alias<string>;", "variable"},
	{"interface.basic", "interface I { x: string; } let v: I;", "variable"},
	{"interface.generic", "interface Box<T> { value: T; } let v: Box<string>;", "variable"},
	{"interface.genericNumber", "interface Box<T> { value: T; } let v: Box<number>;", "variable"},
	{"interface.genericMissing", "interface Box<T> { value: T; } let v: Box;", "variable"},
	{"interface.genericTooMany", "interface Box<T> { value: T; } let v: Box<string, number>;", "variable"},
	{"interface.genericRequiredMissing", "interface Pair<T, U> { first: T; second: U; } let v: Pair<string>;", "variable"},
	{"interface.genericOptionalMissing", "interface Pair<T, U = T> { first: T; second: U; } let v: Pair;", "variable"},
	{"interface.genericOptionalTooMany", "interface Pair<T, U = T> { first: T; second: U; } let v: Pair<string, number, boolean>;", "variable"},
	{"interface.genericDefault", "interface Box<T = string> { value: T; } let v: Box;", "variable"},
	{"interface.genericDefaultPartial", "interface Pair<T, U = T> { first: T; second: U; } let v: Pair<number>;", "variable"},
	{"interface.exported", "export interface I {} let v: I;", "variable"},
	{"interface.notGenericArgs", "interface I {} let v: I<string>;", "variable"},
	{"named.missing", "let v: Missing;", "variable"},
	{"typeof.primitive", "let x: string; let y: typeof x;", "lastVariable"},
	{"typeof.literal", `let x: "a"; let y: typeof x;`, "lastVariable"},
	{"typeof.union", "let x: number | string; let y: typeof x;", "lastVariable"},
	{"typeof.missing", "let y: typeof Missing;", "variable"},
	{"typeof.viaAlias", "let x: string; type A = typeof x; let y: A;", "lastVariable"},
	{"typeof.exported", "export let x: string; let y: typeof x;", "lastVariable"},
	{"typeof.local", "function f() { let x: number; let y: typeof x; }", "lastVariable"},
	{"typeof.selfCircular", "let x: typeof x;", "variable"},
	{"class.reference", "class C {} let v: C;", "variable"},
	{"class.generic", "class Box<T> {} let v: Box<string>;", "variable"},
	{"class.notGenericArgs", "class C {} let v: C<string>;", "variable"},
	{"class.extends", "class B {} class D extends B {} let v: D;", "variable"},
	{"class.outerTypeParameter", "function f<T>() { class Inner {} let v: Inner; }", "lastVariable"},
	{"interface.heritageBasic", "interface B { x: string; } interface D extends B { y: number; } let v: D;", "variable"},
	{"interface.heritageThis", "interface B { clone(): this; } interface D extends B {} let v: D;", "variable"},
	{"interface.heritageMultiple", "interface A {} interface B {} interface D extends A, B {} let v: D;", "variable"},
	{"interface.genericHeritage", "interface A<T> { x: T; } interface B extends A<string> {} let v: B;", "variable"},
	{"interface.heritageQualified", "namespace N { export interface B {} } interface D extends N.B {} let v: D;", "variable"},
	{"named.qualifiedMissing", "let x: Missing.Inner;", "variable"},
}

var symbolOracleConfigs = []symbolOracleConfig{
	{"strict", true, false, false},
	{"strictExactUnknown", true, true, true},
	{"loose", false, false, false},
}

type symbolOracleShapeFixture struct {
	key      string
	source   string
	selector string
	kind     string
}

var symbolOracleShapeFixtures = []symbolOracleShapeFixture{
	{"shape.function.annotated", "function add(a: string, b?: number): boolean { return true; }", "function", "function"},
	{"shape.function.overloads", "function p(x: string): number; function p(x: number): string; function p(x: string | number): any { return x; }", "function", "function"},
	{"shape.function.aliasTypes", "type S = string; function g(x: S): S { return x; }", "function", "function"},
	{"shape.function.selfTypeQuery", "function selfRef(): typeof selfRef { return selfRef; }", "function", "function"},
	{"shape.function.missingTypes", "function bad(a: Missing, b?: AlsoMissing): void {}", "function", "function"},
	{"shape.interface.basic", "interface I { value: string; tag?: string; method(a: number, b?: boolean): string; }", "interface", "interface"},
	{"shape.interface.callable", "interface C { (x: string): number; }", "interface", "interface"},
	{"shape.interface.overloadedMethod", "interface O { m(x: string): number; m(x: number): string; }", "interface", "interface"},
	{"shape.interface.memberTypeReference", "interface A { x: string; } interface B { a: A; }", "lastInterface", "interface"},
	{"shape.enum.numeric", "enum E { A, B = 5, C }", "enum", "enum"},
	{"shape.enum.string", `enum S { A = "a", B = "b" }`, "enum", "enum"},
	{"shape.enum.mixed", `enum X { A = 1, B = "b" }`, "enum", "enum"},
	{"shape.enum.mergedNamespace", "enum M { A } namespace M { export const z: string; }", "enum", "enum"},
	{"shape.module.namespace", "namespace N { export const v: number; export enum E { A, B = 2 } export function f(x: string): number { return 1; } export namespace Inner { export const z: string; } }", "module", "module"},
	{"shape.module.ambient", `declare module "ambient" { export const x: number; export enum E { A } }`, "module", "ambientModule"},
	{"shape.module.shorthand", `declare module "shorthand"`, "module", "shorthandModule"},
	{"shape.function.namespaceMerge", "function f(x: string): number { return 1; } namespace f { export const z: string; }", "function", "module"},
	{"shape.class.value", "class C { static x: number; constructor(a: string); m(): void {} }", "class", "class"},
	{"shape.class.derived", "class Base { static baseProp: string; constructor(input: number); } class Derived extends Base { static ownProp: number; constructor(input: number, extra: string); }", "lastClass", "class"},
	{"shape.class.generic", "class GenericBox<T> { static tag: string; }", "class", "class"},
	{"shape.class.staticMethod", "class S { static m(x: string): number { return 1; } }", "class", "class"},
}

type symbolOracleMultiFileFixture struct {
	key     string
	sources []string
	globals []symbolOracleGlobalExpectation
}

type symbolOracleGlobalExpectation struct {
	name        string
	exports     []string
	resolveType bool
}

var symbolOracleMultiFileFixtures = []symbolOracleMultiFileFixture{
	{
		"multifile.merge",
		[]string{
			"enum E { A = 1 } namespace N { export const x: string; } enum M { A }",
			"enum E { B = 2 } namespace N { export const y: number; } namespace M { export const z: string; }",
		},
		[]symbolOracleGlobalExpectation{
			{"E", []string{"A", "B"}, false},
			{"N", []string{"x", "y"}, false},
			{"M", []string{"A", "z"}, false},
		},
	},
	{
		"multifile.singleMemberMerge",
		[]string{
			"namespace S { export const x: string; } enum T { A = 1 }",
			"namespace S {} enum T {}",
		},
		[]symbolOracleGlobalExpectation{
			{"S", []string{"x"}, true},
			{"T", []string{"A"}, true},
		},
	},
}

func initializeSymbolPrimitiveOracle(c *Checker) {
	c.stringLiteralTypes = make(map[string]*Type)
	c.numberLiteralTypes = make(map[jsnum.Number]*Type)
	c.bigintLiteralTypes = make(map[jsnum.PseudoBigInt]*Type)
	c.enumLiteralTypes = make(map[EnumLiteralKey]*Type)
	c.enumNaNLiteralTypes = make(map[*ast.Symbol]*Type)
	c.unionTypes = make(map[CacheHashKey]*Type)
	c.unionOfUnionTypes = make(map[UnionOfUnionKey]*Type)
	c.intersectionTypes = make(map[CacheHashKey]*Type)

	c.anyType = c.newIntrinsicType(TypeFlagsAny, "any")
	c.autoType = c.newIntrinsicTypeEx(TypeFlagsAny, "any", ObjectFlagsNonInferrableType)
	c.wildcardType = c.newIntrinsicType(TypeFlagsAny, "any")
	c.blockedStringType = c.newIntrinsicType(TypeFlagsAny, "any")
	c.errorType = c.newIntrinsicType(TypeFlagsAny, "error")
	c.unresolvedType = c.newIntrinsicType(TypeFlagsAny, "unresolved")
	c.nonInferrableAnyType = c.newIntrinsicTypeEx(TypeFlagsAny, "any", ObjectFlagsContainsWideningType)
	c.intrinsicMarkerType = c.newIntrinsicType(TypeFlagsAny, "intrinsic")
	c.unknownType = c.newIntrinsicType(TypeFlagsUnknown, "unknown")
	c.undefinedType = c.newIntrinsicType(TypeFlagsUndefined, "undefined")
	c.undefinedWideningType = c.createWideningType(c.undefinedType)
	c.missingType = c.newIntrinsicType(TypeFlagsUndefined, "undefined")
	c.undefinedOrMissingType = c.undefinedType
	if c.exactOptionalPropertyTypes {
		c.undefinedOrMissingType = c.missingType
	}
	c.optionalType = c.newIntrinsicType(TypeFlagsUndefined, "undefined")
	c.nullType = c.newIntrinsicType(TypeFlagsNull, "null")
	c.nullWideningType = c.createWideningType(c.nullType)
	c.stringType = c.newIntrinsicType(TypeFlagsString, "string")
	c.numberType = c.newIntrinsicType(TypeFlagsNumber, "number")
	c.bigintType = c.newIntrinsicType(TypeFlagsBigInt, "bigint")
	c.regularFalseType = c.newLiteralType(TypeFlagsBooleanLiteral, false, nil)
	c.falseType = c.newLiteralType(TypeFlagsBooleanLiteral, false, c.regularFalseType)
	c.regularFalseType.AsLiteralType().freshType = c.falseType
	c.falseType.AsLiteralType().freshType = c.falseType
	c.regularTrueType = c.newLiteralType(TypeFlagsBooleanLiteral, true, nil)
	c.trueType = c.newLiteralType(TypeFlagsBooleanLiteral, true, c.regularTrueType)
	c.regularTrueType.AsLiteralType().freshType = c.trueType
	c.trueType.AsLiteralType().freshType = c.trueType
	c.booleanType = c.getUnionType([]*Type{c.regularFalseType, c.regularTrueType})
	c.esSymbolType = c.newIntrinsicType(TypeFlagsESSymbol, "symbol")
	c.voidType = c.newIntrinsicType(TypeFlagsVoid, "void")
	c.neverType = c.newIntrinsicType(TypeFlagsNever, "never")
	c.silentNeverType = c.newIntrinsicTypeEx(TypeFlagsNever, "never", ObjectFlagsNonInferrableType)
	c.implicitNeverType = c.newIntrinsicType(TypeFlagsNever, "never")
	c.unreachableNeverType = c.newIntrinsicType(TypeFlagsNever, "never")
	c.nonPrimitiveType = c.newIntrinsicType(TypeFlagsNonPrimitive, "object")
	c.uniqueLiteralType = c.newIntrinsicType(TypeFlagsNever, "never")
	c.emptyStringType = c.getStringLiteralType("")
	c.zeroType = c.getNumberLiteralType(0)
	c.zeroBigIntType = c.getBigIntLiteralType(jsnum.PseudoBigInt{})
	c.getGlobalIterableType = func() *Type { return nil }
	c.getGlobalIterableIteratorType = func() *Type { return nil }
	c.getGlobalAsyncIterableType = func() *Type { return nil }
	c.getGlobalAsyncIterableIteratorType = func() *Type { return nil }
}

func newSymbolOracleChecker(config symbolOracleConfig, file *ast.SourceFile) *Checker {
	c := &Checker{
		strictNullChecks:           config.strictNullChecks,
		exactOptionalPropertyTypes: config.exactOptional,
		useUnknownInCatchVariables: config.useUnknownInCatch,
		compilerOptions:            &core.CompilerOptions{},
	}
	c.getGlobalESSymbolConstructorTypeSymbolOrNil = func() *ast.Symbol { return nil }
	initializeSymbolPrimitiveOracle(c)
	c.globals = ast.NewSymbolTable()
	c.errorTypes = make(map[CacheHashKey]*Type)
	c.unresolvedSymbols = make(map[string]*ast.Symbol)
	c.unknownSymbol = c.newSymbol(ast.SymbolFlagsProperty, "unknown")
	c.valueSymbolLinks.Get(c.unknownSymbol).resolvedType = c.errorType
	c.evaluate = evaluator.NewEvaluator(c.evaluateEntity, ast.OEKParentheses)
	c.enumNumberIndexInfo = &IndexInfo{keyType: c.numberType, valueType: c.stringType, isReadonly: true}
	c.anyBaseTypeIndexInfo = &IndexInfo{keyType: c.stringType, valueType: c.anyType, isReadonly: false}
	c.compareSymbols = c.compareSymbolsWorker
	c.compareSymbolChains = c.compareSymbolChainsWorker
	if file != nil {
		c.files = []*ast.SourceFile{file}
		c.fileIndexMap = map[*ast.SourceFile]int{file: 0}
	}
	c.couldContainTypeVariables = c.couldContainTypeVariablesWorker
	c.markNodeAssignments = c.markNodeAssignmentsWorker
	resolver := c.createNameResolver()
	resolver.OnFailedToResolveSymbol = func(location *ast.Node, name string, meaning ast.SymbolFlags, message *diagnostics.Message) {
		_ = meaning
		if location != nil && message != nil {
			c.error(location, message, name)
		}
	}
	resolver.OnSuccessfullyResolvedSymbol = nil
	c.resolveName = resolver.Resolve
	if file != nil && !ast.IsExternalOrCommonJSModule(file) && file.Locals != nil {
		for _, symbol := range file.Locals.All() {
			c.mergeGlobalSymbol(symbol)
		}
	}
	return c
}

func parseAndBindSymbolOracleSource(source string) *ast.SourceFile {
	return parseAndBindSymbolOracleNamedSource("check-symbols", source)
}

func parseAndBindSymbolOracleNamedSource(name string, source string) *ast.SourceFile {
	path := "/oracle/" + name + ".ts"
	file := parser.ParseSourceFile(ast.SourceFileParseOptions{
		FileName: tspath.RootedFilePath(path),
		PathKey:  tspath.PathKey(path),
	}, source, core.ScriptKindTS)
	binder.BindSourceFile(file)
	return file
}

func findSymbolOracleNode(root *ast.Node, kind ast.Kind) *ast.Node {
	var found *ast.Node
	var visit func(*ast.Node) bool
	visit = func(node *ast.Node) bool {
		if node.Kind == kind {
			found = node
			return true
		}
		return node.ForEachChild(visit)
	}
	root.ForEachChild(visit)
	if found == nil {
		panic("symbol oracle node not found: " + kind.String())
	}
	return found
}

func findLastSymbolOracleNode(root *ast.Node, kind ast.Kind) *ast.Node {
	var found *ast.Node
	var visit func(*ast.Node) bool
	visit = func(node *ast.Node) bool {
		if node.Kind == kind {
			found = node
		}
		return node.ForEachChild(visit)
	}
	root.ForEachChild(visit)
	if found == nil {
		panic("symbol oracle node not found: " + kind.String())
	}
	return found
}

func selectSymbolOracleFixture(file *ast.SourceFile, selector string) *ast.Node {
	switch selector {
	case "variable", "catch":
		return findSymbolOracleNode(file.AsNode(), ast.KindVariableDeclaration)
	case "lastVariable":
		return findLastSymbolOracleNode(file.AsNode(), ast.KindVariableDeclaration)
	case "parameter":
		return findSymbolOracleNode(file.AsNode(), ast.KindParameter)
	case "property":
		return findSymbolOracleNode(file.AsNode(), ast.KindPropertyDeclaration)
	case "propertySignature":
		return findSymbolOracleNode(file.AsNode(), ast.KindPropertySignature)
	case "interface":
		return findSymbolOracleNode(file.AsNode(), ast.KindInterfaceDeclaration)
	case "lastInterface":
		return findLastSymbolOracleNode(file.AsNode(), ast.KindInterfaceDeclaration)
	case "function":
		return findSymbolOracleNode(file.AsNode(), ast.KindFunctionDeclaration)
	case "enum":
		return findSymbolOracleNode(file.AsNode(), ast.KindEnumDeclaration)
	case "module":
		return findSymbolOracleNode(file.AsNode(), ast.KindModuleDeclaration)
	case "class":
		return findSymbolOracleNode(file.AsNode(), ast.KindClassDeclaration)
	case "lastClass":
		return findLastSymbolOracleNode(file.AsNode(), ast.KindClassDeclaration)
	default:
		panic("unknown symbol oracle selector: " + selector)
	}
}

// RunTSCSCheckSymbolsOracle emits deterministic observations for comparison
// with the C# Checker/Symbols slice.
func RunTSCSCheckSymbolsOracle() []string {
	var lines []string
	emit := func(key string, value any) {
		lines = append(lines, fmt.Sprintf("%s\t%v", key, value))
	}

	emitType := func(prefix string, t *Type) {
		emit(prefix+".id", uint32(t.id))
		emit(prefix+".flags", uint32(t.flags))
		emit(prefix+".objectFlags", uint32(t.objectFlags))
		emit(prefix+".kind", uint8(t.kind))
		symbol := t.Symbol()
		emit(prefix+".symbolNull", symbol == nil)
		if symbol != nil {
			emit(prefix+".symbolName", symbol.Name())
			emit(prefix+".symbolFlags", uint32(symbol.Flags()))
			emit(prefix+".symbolCheckFlags", uint32(symbol.CheckFlags()))
		}
		switch t.kind {
		case typeKindIntrinsic:
			emit(prefix+".name", t.AsIntrinsicType().IntrinsicName())
		case typeKindLiteral:
			emit(prefix+".value", t.AsLiteralType().String())
		case typeKindUnion, typeKindIntersection:
			emit(prefix+".aliasNull", t.alias == nil)
			constituents := t.Types()
			emit(prefix+".length", len(constituents))
			for index, constituent := range constituents {
				emit(fmt.Sprintf("%s.%d.id", prefix, index), uint32(constituent.id))
				emit(fmt.Sprintf("%s.%d.flags", prefix, index), uint32(constituent.flags))
			}
		}
		typeAlias := t.alias
		emit(prefix+".aliasSymbolNull", typeAlias.Symbol() == nil)
		if aliasSymbol := typeAlias.Symbol(); aliasSymbol != nil {
			emit(prefix+".aliasSymbolName", aliasSymbol.Name())
			emit(prefix+".aliasSymbolFlags", uint32(aliasSymbol.Flags()))
			aliasTypeArguments := typeAlias.TypeArguments()
			emit(prefix+".aliasTypeArgsNull", aliasTypeArguments == nil)
			emit(prefix+".aliasTypeArgCount", len(aliasTypeArguments))
			for index, argument := range aliasTypeArguments {
				emit(fmt.Sprintf("%s.aliasTypeArg.%d.id", prefix, index), uint32(argument.id))
			}
		}
		if t.kind == typeKindInterface || t.kind == typeKindTypeReference {
			ref := t.AsTypeReference()
			emit(prefix+".targetNull", ref.target == nil)
			if ref.target != nil {
				emit(prefix+".targetId", uint32(ref.target.id))
			}
			emit(prefix+".typeArgsNull", ref.resolvedTypeArguments == nil)
			emit(prefix+".typeArgCount", len(ref.resolvedTypeArguments))
			for index, argument := range ref.resolvedTypeArguments {
				emit(fmt.Sprintf("%s.typeArg.%d.id", prefix, index), uint32(argument.id))
			}
			if t.kind == typeKindInterface {
				interfaceType := t.AsInterfaceType()
				emit(prefix+".thisNull", interfaceType.thisType == nil)
				emit(prefix+".allTypeParamCount", len(interfaceType.allTypeParameters))
				emit(prefix+".outerTypeParamCount", interfaceType.outerTypeParameterCount)
				emit(prefix+".localTypeParamCount", len(interfaceType.LocalTypeParameters()))
			}
		}
	}
	emitDiagnostics := func(prefix string, c *Checker, file *ast.SourceFile) {
		diagnostics := c.diagnostics.GetDiagnosticsForFile(file)
		emit(prefix+".count", len(diagnostics))
		for index, diagnostic := range diagnostics {
			item := fmt.Sprintf("%s.%d", prefix, index)
			emit(item+".code", int32(diagnostic.Code()))
			emit(item+".category", int(diagnostic.Category()))
			emit(item+".pos", diagnostic.Pos())
			emit(item+".end", diagnostic.End())
			emit(item+".key", diagnostic.MessageKey())
			emit(item+".text", diagnostic.String())
		}
	}
	emitSignature := func(prefix string, c *Checker, sig *Signature) {
		emit(prefix+".id", uint32(sig.Id()))
		emit(prefix+".flags", uint32(sig.Flags()))
		emit(prefix+".minArgCount", sig.MinArgumentCount())
		parameters := sig.Parameters()
		emit(prefix+".paramCount", len(parameters))
		for index, parameter := range parameters {
			parameterPrefix := fmt.Sprintf("%s.param.%d", prefix, index)
			emit(parameterPrefix+".name", parameter.Name())
			emit(parameterPrefix+".flags", uint32(parameter.Flags()))
			emit(parameterPrefix+".checkFlags", uint32(parameter.CheckFlags()))
			emitType(parameterPrefix+".type", c.getTypeOfParameter(parameter))
		}
		emitType(prefix+".return", c.GetReturnTypeOfSignature(sig))
	}
	emitValueObjectShape := func(prefix string, c *Checker, symbol *ast.Symbol, includeDeclaredEnum bool, files []*ast.SourceFile) {
		if includeDeclaredEnum {
			declared := c.GetDeclaredTypeOfSymbol(symbol)
			emitType(prefix+".declaredType", declared)
			emit(prefix+".declaredTypeCount", c.TypeCount)
		}
		valueType := c.GetTypeOfSymbol(symbol)
		emit(prefix+".getType.typeCount", c.TypeCount)
		properties := c.GetPropertiesOfType(valueType)
		emitType(prefix+".type", valueType)
		emit(prefix+".propertiesNull", properties == nil)
		emit(prefix+".propertyCount", len(properties))
		for index, property := range properties {
			propertyPrefix := fmt.Sprintf("%s.property.%d", prefix, index)
			emit(propertyPrefix+".name", property.Name())
			emit(propertyPrefix+".flags", uint32(property.Flags()))
			emit(propertyPrefix+".checkFlags", uint32(property.CheckFlags()))
			propertyType := c.GetTypeOfSymbol(property)
			if property.Flags()&(ast.SymbolFlagsEnum|ast.SymbolFlagsValueModule) != 0 {
				_ = c.GetPropertiesOfType(propertyType)
			}
			isFunctionLike := property.Flags()&(ast.SymbolFlagsFunction|ast.SymbolFlagsMethod) != 0
			if isFunctionLike {
				memberSignatures := c.GetSignaturesOfType(propertyType, SignatureKindCall)
				emitType(propertyPrefix+".type", propertyType)
				emit(propertyPrefix+".signaturesNull", memberSignatures == nil)
				emit(propertyPrefix+".signatureCount", len(memberSignatures))
				for signatureIndex, signature := range memberSignatures {
					emitSignature(fmt.Sprintf("%s.signature.%d", propertyPrefix, signatureIndex), c, signature)
				}
			} else {
				emitType(propertyPrefix+".type", propertyType)
			}
			if property.Flags()&ast.SymbolFlagsEnumMember != 0 {
				emitType(propertyPrefix+".declaredType", c.GetDeclaredTypeOfSymbol(property))
			}
		}
		indexInfos := c.GetIndexInfosOfType(valueType)
		emit(prefix+".indexInfosNull", indexInfos == nil)
		emit(prefix+".indexInfoCount", len(indexInfos))
		for index, info := range indexInfos {
			infoPrefix := fmt.Sprintf("%s.indexInfo.%d", prefix, index)
			emit(infoPrefix+".keyTypeId", uint32(info.keyType.id))
			emit(infoPrefix+".keyTypeFlags", uint32(info.keyType.flags))
			emit(infoPrefix+".valueTypeId", uint32(info.valueType.id))
			emit(infoPrefix+".valueTypeFlags", uint32(info.valueType.flags))
			emit(infoPrefix+".isReadonly", info.isReadonly)
			emit(infoPrefix+".declarationNull", info.declaration == nil)
		}
		if symbol.Flags()&(ast.SymbolFlagsFunction|ast.SymbolFlagsMethod) != 0 {
			ownSignatures := c.GetSignaturesOfType(valueType, SignatureKindCall)
			emit(prefix+".ownSignaturesNull", ownSignatures == nil)
			emit(prefix+".ownSignatureCount", len(ownSignatures))
			for index, signature := range ownSignatures {
				emitSignature(fmt.Sprintf("%s.ownSignature.%d", prefix, index), c, signature)
			}
		}
		second := c.GetTypeOfSymbol(symbol)
		emit(prefix+".repeat.identity", second == valueType)
		if len(properties) != 0 {
			byName := c.GetPropertyOfType(valueType, properties[0].Name())
			emit(prefix+".repeat.propertyIdentity", byName == properties[0])
		} else {
			emit(prefix+".repeat.propertyIdentity", false)
		}
		emit(prefix+".typeCount", c.TypeCount)
		emit(prefix+".signatureCountTotal", c.SignatureCount)
		for fileIndex, sourceFile := range files {
			emitDiagnostics(fmt.Sprintf("%s.diag.file.%d", prefix, fileIndex), c, sourceFile)
		}
	}
	emitClassValueShape := func(prefix string, c *Checker, symbol *ast.Symbol, files []*ast.SourceFile) {
		declared := c.GetDeclaredTypeOfSymbol(symbol)
		valueType := c.GetTypeOfSymbol(symbol)
		properties := c.GetPropertiesOfType(valueType)
		emitType(prefix+".declaredType", declared)
		emitType(prefix+".type", valueType)
		emit(prefix+".propertiesNull", properties == nil)
		emit(prefix+".propertyCount", len(properties))
		for index, property := range properties {
			propertyPrefix := fmt.Sprintf("%s.property.%d", prefix, index)
			emit(propertyPrefix+".name", property.Name())
			emit(propertyPrefix+".flags", uint32(property.Flags()))
			emit(propertyPrefix+".checkFlags", uint32(property.CheckFlags()))
			propertyType := c.GetTypeOfSymbol(property)
			isFunctionLike := property.Flags()&(ast.SymbolFlagsFunction|ast.SymbolFlagsMethod) != 0
			if isFunctionLike {
				memberSignatures := c.GetSignaturesOfType(propertyType, SignatureKindCall)
				emitType(propertyPrefix+".type", propertyType)
				emit(propertyPrefix+".signaturesNull", memberSignatures == nil)
				emit(propertyPrefix+".signatureCount", len(memberSignatures))
				for signatureIndex, signature := range memberSignatures {
					emitSignature(fmt.Sprintf("%s.signature.%d", propertyPrefix, signatureIndex), c, signature)
				}
			} else {
				emitType(propertyPrefix+".type", propertyType)
			}
		}
		indexInfos := c.GetIndexInfosOfType(valueType)
		emit(prefix+".indexInfosNull", indexInfos == nil)
		emit(prefix+".indexInfoCount", len(indexInfos))
		for index, info := range indexInfos {
			infoPrefix := fmt.Sprintf("%s.indexInfo.%d", prefix, index)
			emit(infoPrefix+".keyTypeId", uint32(info.keyType.id))
			emit(infoPrefix+".keyTypeFlags", uint32(info.keyType.flags))
			emit(infoPrefix+".valueTypeId", uint32(info.valueType.id))
			emit(infoPrefix+".valueTypeFlags", uint32(info.valueType.flags))
			emit(infoPrefix+".isReadonly", info.isReadonly)
			emit(infoPrefix+".declarationNull", info.declaration == nil)
		}
		callSignatures := c.GetSignaturesOfType(valueType, SignatureKindCall)
		emit(prefix+".callSignaturesNull", callSignatures == nil)
		emit(prefix+".callSignatureCount", len(callSignatures))
		for index, signature := range callSignatures {
			emitSignature(fmt.Sprintf("%s.callSignature.%d", prefix, index), c, signature)
		}
		constructSignatures := c.GetSignaturesOfType(valueType, SignatureKindConstruct)
		emit(prefix+".constructSignaturesNull", constructSignatures == nil)
		emit(prefix+".constructSignatureCount", len(constructSignatures))
		for index, signature := range constructSignatures {
			emitSignature(fmt.Sprintf("%s.constructSignature.%d", prefix, index), c, signature)
		}
		second := c.GetTypeOfSymbol(symbol)
		emit(prefix+".repeat.identity", second == valueType)
		if len(properties) != 0 {
			byName := c.GetPropertyOfType(valueType, properties[0].Name())
			emit(prefix+".repeat.propertyIdentity", byName == properties[0])
		} else {
			emit(prefix+".repeat.propertyIdentity", false)
		}
		links := c.valueSymbolLinks.Get(symbol)
		emit(prefix+".link.identity", links.resolvedType == second)
		emit(prefix+".typeCount", c.TypeCount)
		emit(prefix+".signatureCountTotal", c.SignatureCount)
		for fileIndex, sourceFile := range files {
			emitDiagnostics(fmt.Sprintf("%s.diag.file.%d", prefix, fileIndex), c, sourceFile)
		}
	}

	for _, fixture := range symbolOracleFixtures {
		file := parseAndBindSymbolOracleSource(fixture.source)
		declaration := selectSymbolOracleFixture(file, fixture.selector)
		symbol := declaration.Symbol()
		if symbol == nil {
			panic("symbol oracle declaration has no symbol: " + fixture.key)
		}

		for _, config := range symbolOracleConfigs {
			prefix := fixture.key + "." + config.suffix

			cold := newSymbolOracleChecker(config, file)
			emit(prefix+".baseCount", cold.TypeCount)
			first := cold.GetTypeOfSymbol(symbol)
			emit(prefix+".count", cold.TypeCount)
			emitType(prefix+".type", first)
			second := cold.GetTypeOfSymbol(symbol)
			emit(prefix+".repeat.identity", first == second)
			emit(prefix+".repeat.count", cold.TypeCount)
			links := cold.valueSymbolLinks.Get(symbol)
			emit(prefix+".link.identity", first == links.resolvedType)
			if declaration.Type() != nil {
				typeLinks := cold.typeNodeLinks.TryGet(declaration.Type())
				emit(prefix+".typeNodeLink.identity", typeLinks != nil && typeLinks.resolvedType != nil && typeLinks.resolvedType == links.resolvedType)
			} else {
				emit(prefix+".typeNodeLink.identity", false)
			}
			if declaration.Type() != nil {
				var resolvedSymbol *ast.Symbol
				if symbolLinks := cold.symbolNodeLinks.TryGet(declaration.Type()); symbolLinks != nil {
					resolvedSymbol = symbolLinks.resolvedSymbol
				}
				emit(prefix+".resolvedSymbolNull", resolvedSymbol == nil)
				if resolvedSymbol != nil {
					emit(prefix+".resolvedSymbolName", resolvedSymbol.Name())
					emit(prefix+".resolvedSymbolFlags", uint32(resolvedSymbol.Flags()))
					emit(prefix+".resolvedSymbolCheckFlags", uint32(resolvedSymbol.CheckFlags()))
					if resolvedSymbol.Flags()&ast.SymbolFlagsTypeAlias != 0 {
						aliasLinks := cold.typeAliasLinks.Get(resolvedSymbol)
						emit(prefix+".aliasDeclaredNull", aliasLinks.declaredType == nil)
						if aliasLinks.declaredType != nil {
							emit(prefix+".aliasDeclaredId", uint32(aliasLinks.declaredType.id))
						}
						emit(prefix+".aliasTypeParamCount", len(aliasLinks.typeParameters))
						emit(prefix+".aliasInstCount", len(aliasLinks.instantiations))
					}
					if resolvedSymbol.Flags()&ast.SymbolFlagsInterface != 0 {
						declared := cold.declaredTypeLinks.Get(resolvedSymbol).declaredType
						emit(prefix+".interfaceDeclaredNull", declared == nil)
						if declared != nil {
							emit(prefix+".interfaceDeclaredId", uint32(declared.id))
						}
					}
				}
			}
			emitDiagnostics(prefix+".coldDiag", cold, file)

			warm := newSymbolOracleChecker(config, file)
			var direct *Type
			if declaration.Type() != nil {
				direct = warm.getTypeFromTypeNode(declaration.Type())
			}
			emit(prefix+".warm.directCount", warm.TypeCount)
			warmResult := warm.GetTypeOfSymbol(symbol)
			emit(prefix+".warm.identity", direct != nil && direct == warmResult)
			emit(prefix+".warm.count", warm.TypeCount)
			emitDiagnostics(prefix+".warmDiag", warm, file)

			preset := newSymbolOracleChecker(config, file)
			presetLinks := preset.valueSymbolLinks.Get(symbol)
			presetLinks.resolvedType = preset.unknownType
			presetCount := preset.TypeCount
			presetResult := preset.GetTypeOfSymbol(symbol)
			emit(prefix+".preset.identity", presetResult == preset.unknownType)
			emit(prefix+".preset.countDelta", preset.TypeCount-presetCount)
		}
	}

	for _, shape := range symbolOracleShapeFixtures {
		file := parseAndBindSymbolOracleSource(shape.source)
		declaration := selectSymbolOracleFixture(file, shape.selector)
		symbol := declaration.Symbol()
		if symbol == nil {
			panic("symbol oracle shape declaration has no symbol: " + shape.key)
		}

		for _, config := range symbolOracleConfigs {
			prefix := shape.key + "." + config.suffix
			var seedFile *ast.SourceFile = file
			if shape.kind == "ambientModule" || shape.kind == "shorthandModule" {
				seedFile = nil
			}
			c := newSymbolOracleChecker(config, seedFile)
			emit(prefix+".baseTypeCount", c.TypeCount)
			switch shape.kind {
			case "function":
				first := c.GetTypeOfSymbol(symbol)
				emit(prefix+".getType.typeCount", c.TypeCount)
				signatures := c.GetSignaturesOfType(first, SignatureKindCall)
				emitType(prefix+".type", first)
				emit(prefix+".signaturesNull", signatures == nil)
				emit(prefix+".signatureCount", len(signatures))
				emit(prefix+".typeCount", c.TypeCount)
				emit(prefix+".signatureCountTotal", c.SignatureCount)
				for index, signature := range signatures {
					emitSignature(fmt.Sprintf("%s.signature.%d", prefix, index), c, signature)
				}
				second := c.GetTypeOfSymbol(symbol)
				emit(prefix+".repeat.identity", second == first)
				secondSignatures := c.GetSignaturesOfType(second, SignatureKindCall)
				signatureIdentity := len(secondSignatures) == len(signatures)
				if signatureIdentity && len(signatures) != 0 {
					signatureIdentity = secondSignatures[0] == signatures[0]
				}
				emit(prefix+".repeat.signatureIdentity", signatureIdentity)
				emit(prefix+".repeat.typeCount", c.TypeCount)
				emit(prefix+".repeat.signatureCountTotal", c.SignatureCount)
				links := c.valueSymbolLinks.Get(symbol)
				emit(prefix+".link.identity", links.resolvedType == first)
				emitDiagnostics(prefix+".diag", c, file)
			case "interface":
				declared := c.GetDeclaredTypeOfSymbol(symbol)
				emit(prefix+".declaredTypeCount", c.TypeCount)
				properties := c.GetPropertiesOfType(declared)
				emitType(prefix+".type", declared)
				emit(prefix+".propertiesNull", properties == nil)
				emit(prefix+".propertyCount", len(properties))
				for index, property := range properties {
					propertyPrefix := fmt.Sprintf("%s.property.%d", prefix, index)
					emit(propertyPrefix+".name", property.Name())
					emit(propertyPrefix+".flags", uint32(property.Flags()))
					emit(propertyPrefix+".checkFlags", uint32(property.CheckFlags()))
					propertyType := c.GetTypeOfSymbol(property)
					isMethod := property.Flags()&ast.SymbolFlagsMethod != 0
					if isMethod {
						memberSignatures := c.GetSignaturesOfType(propertyType, SignatureKindCall)
						emitType(propertyPrefix+".type", propertyType)
						emit(propertyPrefix+".signaturesNull", memberSignatures == nil)
						emit(propertyPrefix+".signatureCount", len(memberSignatures))
						for signatureIndex, signature := range memberSignatures {
							emitSignature(fmt.Sprintf("%s.signature.%d", propertyPrefix, signatureIndex), c, signature)
						}
					} else {
						emitType(propertyPrefix+".type", propertyType)
					}
				}
				callSignatures := c.GetSignaturesOfType(declared, SignatureKindCall)
				emit(prefix+".callSignaturesNull", callSignatures == nil)
				emit(prefix+".callSignatureCount", len(callSignatures))
				for index, signature := range callSignatures {
					emitSignature(fmt.Sprintf("%s.callSignature.%d", prefix, index), c, signature)
				}
				emit(prefix+".repeat.declaredIdentity", c.GetDeclaredTypeOfSymbol(symbol) == declared)
				if len(properties) != 0 {
					byName := c.GetPropertyOfType(declared, properties[0].Name())
					emit(prefix+".repeat.propertyIdentity", byName == properties[0])
				} else {
					emit(prefix+".repeat.propertyIdentity", false)
				}
				emit(prefix+".typeCount", c.TypeCount)
				emit(prefix+".signatureCountTotal", c.SignatureCount)
				emitDiagnostics(prefix+".diag", c, file)
			case "enum":
				emitValueObjectShape(prefix, c, symbol, true, []*ast.SourceFile{file})
			case "module", "ambientModule":
				emitValueObjectShape(prefix, c, symbol, false, []*ast.SourceFile{file})
			case "shorthandModule":
				first := c.GetTypeOfSymbol(symbol)
				emitType(prefix+".type", first)
				emit(prefix+".isAny", first == c.anyType)
				emit(prefix+".typeCount", c.TypeCount)
				second := c.GetTypeOfSymbol(symbol)
				emit(prefix+".repeat.identity", second == first)
				links := c.valueSymbolLinks.Get(symbol)
				emit(prefix+".link.identity", links.resolvedType == first)
				emitDiagnostics(prefix+".diag.file.0", c, file)
			case "class":
				emitClassValueShape(prefix, c, symbol, []*ast.SourceFile{file})
			default:
				panic("unknown symbol oracle shape kind: " + shape.kind)
			}
		}
	}

	for _, multi := range symbolOracleMultiFileFixtures {
		files := make([]*ast.SourceFile, len(multi.sources))
		for index, source := range multi.sources {
			files[index] = parseAndBindSymbolOracleNamedSource(fmt.Sprintf("%s-%d", multi.key, index), source)
		}
		for _, config := range symbolOracleConfigs {
			prefix := multi.key + "." + config.suffix
			c := newSymbolOracleChecker(config, nil)
			c.files = files
			c.fileIndexMap = make(map[*ast.SourceFile]int, len(files))
			for index, file := range files {
				c.fileIndexMap[file] = index
			}
			for _, file := range files {
				if !ast.IsExternalOrCommonJSModule(file) && file.Locals != nil {
					for _, symbol := range file.Locals.All() {
						c.mergeGlobalSymbol(symbol)
					}
				}
			}
			emit(prefix+".baseTypeCount", c.TypeCount)
			for _, expectation := range multi.globals {
				name := expectation.name
				global := c.globals.Get(name)
				if global == nil {
					panic("symbol oracle merged global not found: " + name)
				}
				globalPrefix := prefix + "." + name
				emit(globalPrefix+".flags", uint32(global.Flags()))
				emit(globalPrefix+".declarationCount", len(global.Declarations()))
				exports := global.Exports()
				emit(globalPrefix+".exportsNull", exports == nil)
				emit(globalPrefix+".exportCount", exports.Len())
				for exportIndex, exportName := range expectation.exports {
					exportPrefix := fmt.Sprintf("%s.export.%d", globalPrefix, exportIndex)
					var exportSymbol *ast.Symbol
					if exports != nil {
						exportSymbol = exports.Get(exportName)
					}
					emit(exportPrefix+".present", exportSymbol != nil)
					if exportSymbol != nil {
						emit(exportPrefix+".name", exportSymbol.Name())
						emit(exportPrefix+".flags", uint32(exportSymbol.Flags()))
						emit(exportPrefix+".checkFlags", uint32(exportSymbol.CheckFlags()))
					}
				}
				if expectation.resolveType {
					emitValueObjectShape(globalPrefix, c, global, global.Flags()&ast.SymbolFlagsEnum != 0, files)
				}
			}
		}
	}

	return lines
}
