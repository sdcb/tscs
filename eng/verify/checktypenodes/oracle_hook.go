// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go,
// types.go, utilities.go, parser/parser.go, binder/binder.go,
// binder/nameresolver.go, and ast/symbol.go.
// Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: offline oracle hook compiled only into a temporary
// overlay of the pinned upstream checker package; it invokes the real Go
// type-node implementation on real ParseSourceFile inputs.

package checker

import (
	"fmt"
	"strings"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/binder"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/jsnum"
	"github.com/microsoft/TypeScript/tsc/internal/parser"
)

type typeNodeOracleFixture struct {
	key      string
	source   string
	selector string
}

var typeNodeOracleFixtures = []typeNodeOracleFixture{
	{"primitive.any", "type T = any;", "root"},
	{"primitive.unknown", "type T = unknown;", "root"},
	{"primitive.string", "type T = string;", "root"},
	{"primitive.number", "type T = number;", "root"},
	{"primitive.bigint", "type T = bigint;", "root"},
	{"primitive.boolean", "type T = boolean;", "root"},
	{"primitive.symbol", "type T = symbol;", "root"},
	{"primitive.void", "type T = void;", "root"},
	{"primitive.undefined", "type T = undefined;", "root"},
	{"primitive.null", "type T = null;", "root"},
	{"primitive.never", "type T = never;", "root"},
	{"primitive.object", "type T = object;", "root"},
	{"jsdoc.all", "type T = *;", "root"},
	{"jsdoc.nonNullable", "type T = string!;", "root"},
	{"nullable.prefix", "type T = ?string;", "root"},
	{"nullable.postfix", "type T = string?;", "root"},
	{"nullable.union", "type T = (string | number)?;", "root"},
	{"nullable.member", "type T = number | string?;", "root"},
	{"nullable.null", "type T = null?;", "root"},
	{"optional.tuple", "type T = [string?];", "tuple0"},
	{"readonly.string", "type T = readonly string;", "root"},
	{"literal.string", "type T = \"hello\";", "root"},
	{"literal.stringEscapes", "type T = \"a\\n\\t\\\"\\\\\\u{1F600}\\0\";", "root"},
	{"literal.template", "type T = `hello\\n`;", "root"},
	{"literal.number", "type T = 42;", "root"},
	{"literal.decimal", "type T = 1.5;", "root"},
	{"literal.exponent", "type T = 1e3;", "root"},
	{"literal.hex", "type T = 0xff;", "root"},
	{"literal.negativeNumber", "type T = -42;", "root"},
	{"literal.negativeZero", "type T = -0;", "root"},
	{"literal.negativeDecimal", "type T = -1.5;", "root"},
	{"literal.bigint", "type T = 123n;", "root"},
	{"literal.bigintHex", "type T = 0x10n;", "root"},
	{"literal.negativeBigint", "type T = -0x10n;", "root"},
	{"literal.negativeZeroBigint", "type T = -0n;", "root"},
	{"literal.true", "type T = true;", "root"},
	{"literal.false", "type T = false;", "root"},
	{"literal.null", "type T = null;", "root"},
	{"union.primitive", "type T = string | number;", "root"},
	{"union.literals", "type T = \"b\" | \"a\" | 2 | 1 | null | undefined | true | false;", "root"},
	{"union.redundant", "type T = string | \"x\" | number;", "root"},
	{"union.nested", "type T = (string | number) | boolean;", "root"},
	{"union.duplicate", "type T = string | string;", "root"},
	{"union.never", "type T = never | string;", "root"},
	{"union.nullableMember", "type T = number | string?;", "root"},
	{"intersection.disjoint", "type T = string & number;", "root"},
	{"intersection.narrowLeft", "type T = string & \"a\";", "root"},
	{"intersection.narrowRight", "type T = \"a\" & string;", "root"},
	{"intersection.distribute", "type T = (string | number) & (number | boolean);", "root"},
	{"intersection.nested", "type T = (string & \"a\") & \"a\";", "root"},
	{"intersection.disjointDistribution", "type T = (string | number) & (\"a\" | number);", "root"},
	{"intersection.object", "type T = object & string;", "root"},
	{"intersection.never", "type T = (string & number) & never;", "root"},
	{"parenthesized.string", "type T = (string);", "root"},
	{"parenthesized.double", "type T = ((string | number));", "root"},
	{"predicate.type", "function f(x: any): x is string { return true; }", "functionReturn"},
	{"predicate.asserts", "function f(x: any): asserts x is string { return; }", "functionReturn"},
	{"tuple.empty", "type T = [];", "root"},
	{"tuple.required1", "type T = [string];", "root"},
	{"tuple.required2", "type T = [string, number];", "root"},
	{"tuple.nested", "type T = [[string], number];", "root"},
	{"tuple.compositeElements", "type T = [string, number | undefined, \"a\" | \"b\"];", "root"},
	{"tuple.readonly", "type T = readonly [string, number];", "root"},
	{"tuple.readonlyEmpty", "type T = readonly [];", "root"},
	{"tuple.optional", "type T = [string?];", "root"},
	{"tuple.optionalMulti", "type T = [string, number?];", "root"},
	{"tuple.optionalBeforeRequired", "type T = [string?, number];", "root"},
	{"tuple.rest", "type T = [string, ...number[]];", "root"},
	{"tuple.restTail", "type T = [string, ...number[], boolean];", "root"},
	{"tuple.restCollapse", "type T = [string, ...number[], boolean?];", "root"},
	{"tuple.named", "type T = [name: string, age: number];", "root"},
	{"tuple.namedOptional", "type T = [name: string, age?: number];", "root"},
	{"tuple.namedRest", "type T = [name: string, ...rest: number[]];", "root"},
	{"tuple.nestedOptional", "type T = [[string, number?], boolean?];", "root"},
	{"typeparam.aliasReference", "type A<T> = T;", "root"},
	{"typeparam.functionReturn", "function f<T>(x: T): T { return x; }", "functionReturn"},
	{"typeparam.functionParameter", "function f<T>(x: T): T { return x; }", "functionParameter"},
	{"typeparam.secondParameter", "function f<T, U>(x: U): T { return x as any; }", "functionParameter"},
	{"typeparam.outerReturn", "function f<T>(x: T) { function g<U>(y: U): T { return x; } }", "nestedFunctionReturn"},
	{"typeparam.tuple", "function f<T>(x: T): [T, number?] { return [x]; }", "functionReturn"},
	{"typeparam.optionalTuple", "function f<T>(x: T): [T?] { return [x]; }", "functionReturn"},
	{"typeparam.union", "function f<T>(x: T): T | string { return x; }", "functionReturn"},
	{"typeparam.interfaceProperty", "interface I<T> { x: T; }", "containerMemberType"},
	{"typeparam.classMethodReturn", "class C<T> { m(): T { return null as any; } }", "containerMemberType"},
	{"typeparam.variadicTuple", "function f<T>(x: T): [...T] { return [x]; }", "functionReturn"},
	{"typeliteral.empty", "let x: {};", "variableType"},
	{"typeliteral.properties", "let x: { a: string; b?: number };", "variableType"},
	{"typeliteral.readonly", "let x: { readonly a: string; readonly b?: number };", "variableType"},
	{"typeliteral.callable", "let x: { (a: string, b?: number): boolean; new (n: number): object; [key: string]: string | number; a: string; b?: number };", "variableType"},
	{"typeliteral.multiCall", "let x: { (a: string): number; (a: number): string };", "variableType"},
	{"typeliteral.indexes", "let x: { readonly [key: string]: number; [index: number]: string };", "variableType"},
	{"typeliteral.nested", "let x: { nested: { value: string } };", "variableType"},
	{"functiontype.simple", "let f: (a: string, b?: number) => boolean;", "variableType"},
	{"functiontype.generic", "let f: <T>(a: T) => T;", "variableType"},
	{"functiontype.outerTypeParameter", "function f<T>(x: (a: T) => T): void {}", "functionParameter"},
	{"functiontype.thisParameter", "let f: (this: { x: string }, a: number) => void;", "variableType"},
	{"constructortype.simple", "let C: new (a: string, b?: number) => object;", "variableType"},
	{"constructortype.abstract", "let C: abstract new () => object;", "variableType"},
	{"alias.typeliteral", "type T = { a: string; b?: number };", "root"},
	{"alias.emptyTypeliteral", "type T = {};", "root"},
	{"alias.functiontype", "type F = (a: string) => number;", "root"},
	{"alias.genericTypeliteral", "type Box<T> = { value: T; readonly tag?: string };", "root"},
	{"conditional.true", "type T = string extends string ? \"yes\" : \"no\";", "root"},
	{"conditional.false", "type T = string extends number ? 1 : 2;", "root"},
	{"conditional.any", "type T = any extends string ? 1 : 2;", "root"},
	{"conditional.unionCheck", "type T = (string | number) extends string ? 1 : 2;", "root"},
	{"conditional.nestedFalse", "type T = string extends number ? 1 : number extends string ? 2 : 3;", "root"},
	{"conditional.parenthesized", "type T = (string extends string ? 1 : 2);", "root"},
	{"conditional.generic", "type T<U> = U extends string ? \"yes\" : \"no\";", "root"},
	{"conditional.genericTuple", "type T<U> = [U] extends [string] ? 1 : 2;", "root"},
	{"conditional.genericNested", "type T<U> = U extends string ? 1 : U extends number ? 2 : 3;", "root"},
	{"conditional.inferNode", "type T<U> = U extends infer V ? V : never;", "inferType"},
	{"unique.validConst", "const s: unique symbol = Symbol();", "variableType"},
	{"unique.validDeclareConst", "declare const s: unique symbol;", "variableType"},
	{"unique.validExportedConst", "export const s: unique symbol = Symbol();", "variableType"},
	{"unique.validParenthesized", "const s: (unique symbol) = Symbol();", "variableType"},
	{"unique.invalidTypeAlias", "type T = unique symbol;", "root"},
	{"unique.invalidNumber", "type T = unique number;", "root"},
	{"unique.invalidLet", "let s: unique symbol = Symbol();", "variableType"},
	{"unique.validInterface", "interface I { readonly s: unique symbol; }", "containerMemberType"},
	{"unique.invalidInterfaceMutable", "interface I { s: unique symbol; }", "containerMemberType"},
	{"unique.validClass", "class C { static readonly s: unique symbol = Symbol(); }", "containerMemberType"},
	{"unique.invalidClassNonStatic", "class C { readonly s: unique symbol = Symbol(); }", "containerMemberType"},
	{"unique.invalidClassMutable", "class C { static s: unique symbol = Symbol(); }", "containerMemberType"},
	{"unique.invalidDestructuring", "const { s }: unique symbol = { s: Symbol() };", "variableType"},
	{"indexed.property", `type T = { a: string; b?: number }["a"];`, "root"},
	{"indexed.optionalProperty", `type T = { a: string; b?: number }["b"];`, "root"},
	{"indexed.numericProperty", `type T = { 0: string; "1": number }[0];`, "root"},
	{"indexed.unionKey", `type T = { a: string; b: number; c: boolean }["a" | "c"];`, "root"},
	{"indexed.indexSignature", `type T = { [key: string]: number }["anything"];`, "root"},
	{"indexed.unicodeProperty", `type T = { "中": string }["中"];`, "root"},
	{"indexed.generic", `type T<U> = U["value"];`, "root"},
	{"indexed.genericKey", `type T<A, K extends "a" | "b"> = A[K];`, "root"},
	{"keyof.concrete", `type T = keyof { a: string; b: number };`, "root"},
	{"keyof.indexSignature", `type T = keyof { [key: string]: number };`, "root"},
	{"keyof.any", `type T = keyof any;`, "root"},
	{"keyof.unknown", `type T = keyof unknown;`, "root"},
	{"keyof.generic", `type T<U> = keyof U;`, "root"},
	{"keyof.union", `type T = keyof ({ a: string; x: number } | { b: boolean; x: number });`, "root"},
	{"templateLiteral.string", "type T = `a${string}`;", "root"},
	{"templateLiteral.multiple", "type T = `a${number}b${bigint}c`;", "root"},
	{"templateLiteral.literalCollapse", "type T = `a${\"b\"}c`;", "root"},
	{"templateLiteral.nested", "type T = `a${`b${number}`}c`;", "root"},
	{"templateLiteral.unicode", "type T = `中${string}文`;", "root"},
}

var declaredTypeParameterOracleFixtures = []struct {
	key      string
	source   string
	selector string
}{
	{"typeparam.declared.alias", "type A<T> = T;", "root"},
	{"typeparam.declared.function", "function f<T>(x: T): T { return x; }", "functionReturn"},
}

var tupleCacheOracleFixtures = []struct {
	key    string
	source string
}{
	{"tuple.cache.shared", "type A = [string, number]; type B = [string, number];"},
	{"tuple.cache.readonlyDistinct", "type A = [string]; type B = readonly [string];"},
	{"tuple.cache.labeledDistinct", "type A = [x: string]; type B = [y: string];"},
}

var deferredReferenceOracleFixtures = []struct {
	key               string
	source            string
	needsArrayGlobals bool
	isPair            bool
}{
	{"deferred.tuple", "type T = [string, number];", false, false},
	{"deferred.tupleNested", "type T = [string, [number, boolean]];", false, false},
	{"deferred.tupleDistinct", "type A = [string, number]; type B = [string, number];", false, true},
	{"deferred.array", "interface Array<T> {} interface ReadonlyArray<T> {} type T = string[];", true, false},
	{"deferred.readonlyArray", "interface Array<T> {} interface ReadonlyArray<T> {} type T = readonly number[];", true, false},
	{"deferred.arrayDistinct", "interface Array<T> {} interface ReadonlyArray<T> {} type A = string[]; type B = string[];", true, true},
	{"deferred.typeReference", "interface Box<T> {} type T = Box<string>;", false, false},
	{"deferred.typeReferenceDistinct", "interface Box<T> {} type A = Box<string>; type B = Box<string>;", false, true},
}

var uniqueSymbolCacheOracleFixtures = []struct {
	key    string
	source string
}{
	{"unique.cache", "const a: unique symbol = Symbol(); const b: unique symbol = Symbol();"},
}

func initializeTypeNodePrimitiveOracle(c *Checker) {
	c.stringLiteralTypes = make(map[string]*Type)
	c.numberLiteralTypes = make(map[jsnum.Number]*Type)
	c.bigintLiteralTypes = make(map[jsnum.PseudoBigInt]*Type)
	c.enumLiteralTypes = make(map[EnumLiteralKey]*Type)
	c.enumNaNLiteralTypes = make(map[*ast.Symbol]*Type)
	c.unionTypes = make(map[CacheHashKey]*Type)
	c.unionOfUnionTypes = make(map[UnionOfUnionKey]*Type)
	c.intersectionTypes = make(map[CacheHashKey]*Type)
	c.tupleTypes = make(map[CacheHashKey]*Type)
	c.templateLiteralTypes = make(map[CacheHashKey]*Type)
	c.uniqueESSymbolTypes = make(map[*ast.Symbol]*Type)
	c.indexedAccessTypes = make(map[CacheHashKey]*Type)
	c.propertiesTypes = make(map[PropertiesTypesKey]*Type)
	c.subtypeReductionCache = make(map[CacheHashKey][]*Type)
	c.cachedTypes = make(map[CachedTypeKey]*Type)
	c.cachedSignatures = make(map[CachedSignatureKey]*Signature)
	c.substitutionTypes = make(map[SubstitutionTypeKey]*Type)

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
	c.emptyTypeLiteralType = c.newAnonymousType(c.newSymbol(ast.SymbolFlagsTypeLiteral, ast.InternalSymbolNameType), nil, nil, nil, nil)
	c.stringOrNumberType = c.getUnionType([]*Type{c.stringType, c.numberType})
	c.stringNumberSymbolType = c.getUnionType([]*Type{c.stringType, c.numberType, c.esSymbolType})
	c.noConstraintType = c.newAnonymousType(nil, nil, nil, nil, nil)
}

func shouldBindTypeNodeOracleFixture(key string) bool {
	return strings.HasPrefix(key, "typeparam.") ||
		strings.HasPrefix(key, "typeliteral.") ||
		strings.HasPrefix(key, "functiontype.") ||
		strings.HasPrefix(key, "constructortype.") ||
		strings.HasPrefix(key, "alias.") ||
		strings.HasPrefix(key, "conditional.") ||
		strings.HasPrefix(key, "unique.") ||
		strings.HasPrefix(key, "indexed.") ||
		strings.HasPrefix(key, "keyof.")
}

func parseTypeNodeOracleSource(source string) *ast.SourceFile {
	return parser.ParseSourceFile(ast.SourceFileParseOptions{
		FileName: "/oracle/type.ts",
		PathKey:  "/oracle/type.ts",
	}, source, core.ScriptKindTS)
}

func parseAndBindTypeNodeOracleSource(source string) *ast.SourceFile {
	file := parseTypeNodeOracleSource(source)
	binder.BindSourceFile(file)
	return file
}

func newTypeNodeOracleChecker(strictNullChecks bool) *Checker {
	c := &Checker{
		strictNullChecks:          strictNullChecks,
		exactOptionalPropertyTypes: false,
	}
	initializeTypeNodePrimitiveOracle(c)
	c.compilerOptions = &core.CompilerOptions{}
	c.globals = ast.NewSymbolTable()
	c.resolveName = c.createNameResolver().Resolve
	c.compareSymbols = c.compareSymbolsWorker
	c.compareSymbolChains = c.compareSymbolChainsWorker
	c.restrictiveMapper = newFunctionTypeMapper(c.restrictiveMapperWorker)
	c.permissiveMapper = newFunctionTypeMapper(c.permissiveMapperWorker)
	c.initializeClosures()
	c.subtypeRelation = &Relation{}
	c.strictSubtypeRelation = &Relation{}
	c.assignableRelation = &Relation{}
	c.comparableRelation = &Relation{}
	c.identityRelation = &Relation{}
	return c
}

func findFirstTypeNodeOracleNode(root *ast.Node, kind ast.Kind) *ast.Node {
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
		panic("oracle node not found: " + kind.String())
	}
	return found
}

func findAllTypeNodeOracleNodes(root *ast.Node, kind ast.Kind) []*ast.Node {
	var found []*ast.Node
	var visit func(*ast.Node) bool
	visit = func(node *ast.Node) bool {
		if node.Kind == kind {
			found = append(found, node)
		}
		return node.ForEachChild(visit)
	}
	root.ForEachChild(visit)
	return found
}

func selectTypeNodeOracleFixture(file *ast.SourceFile, selector string) *ast.Node {
	statement := file.Statements.Nodes[0]
	switch selector {
	case "root":
		return statement.AsTypeAliasDeclaration().Type
	case "tuple0":
		return statement.AsTypeAliasDeclaration().Type.AsTupleTypeNode().Elements.Nodes[0]
	case "functionReturn":
		return statement.AsFunctionDeclaration().Type
	case "functionParameter":
		return statement.AsFunctionDeclaration().Parameters.Nodes[0].Type()
	case "nestedFunctionReturn":
		return statement.AsFunctionDeclaration().Body.AsBlock().Statements.Nodes[0].AsFunctionDeclaration().Type
	case "containerMemberType":
		if statement.Kind == ast.KindInterfaceDeclaration {
			return statement.AsInterfaceDeclaration().Members.Nodes[0].Type()
		}
		return statement.AsClassDeclaration().Members.Nodes[0].Type()
	case "variableType":
		return findFirstTypeNodeOracleNode(file.AsNode(), ast.KindVariableDeclaration).Type()
	case "inferType":
		return findFirstTypeNodeOracleNode(file.AsNode(), ast.KindInferType)
	default:
		panic("unknown oracle node selector: " + selector)
	}
}

// RunTSCSCheckTypeNodesOracle emits deterministic observations for comparison
// with the C# type-node slice.
func RunTSCSCheckTypeNodesOracle() []string {
	var lines []string
	emit := func(key string, value any) {
		lines = append(lines, fmt.Sprintf("%s\t%v", key, value))
	}
	normalizeSymbolName := func(name string) string {
		return strings.ReplaceAll(name, ast.InternalSymbolNamePrefix, "<internal>")
	}
	normalizeUniqueESSymbolName := func(name string) string {
		normalized := normalizeSymbolName(name)
		separator := strings.LastIndexByte(normalized, '@')
		if separator >= 0 {
			return normalized[:separator+1] + "<id>"
		}
		return normalized
	}

	emitSymbol := func(prefix string, symbol *ast.Symbol) {
		emit(prefix+".null", symbol == nil)
		if symbol != nil {
			emit(prefix+".name", normalizeSymbolName(symbol.Name()))
			emit(prefix+".flags", uint32(symbol.Flags()))
			emit(prefix+".checkFlags", uint32(symbol.CheckFlags()))
		}
	}

	emitReference := func(prefix string, reference *TypeReference) {
		target := reference.target
		emit(prefix+".target.null", target == nil)
		if target != nil {
			emit(prefix+".target.id", uint32(target.id))
			emit(prefix+".target.flags", uint32(target.flags))
			emit(prefix+".target.objectFlags", uint32(target.objectFlags))
			emit(prefix+".target.kind", uint8(target.kind))
		}
		emit(prefix+".typeArguments.length", len(reference.resolvedTypeArguments))
		for index, argument := range reference.resolvedTypeArguments {
			emit(fmt.Sprintf("%s.typeArguments.%d.id", prefix, index), uint32(argument.id))
			emit(fmt.Sprintf("%s.typeArguments.%d.flags", prefix, index), uint32(argument.flags))
		}
	}

	emitInterface := func(prefix string, interfaceType *InterfaceType, c *Checker) {
		emit(prefix+".interface.allTypeParameters.length", len(interfaceType.allTypeParameters))
		for index, parameter := range interfaceType.allTypeParameters {
			emit(fmt.Sprintf("%s.interface.allTypeParameters.%d.id", prefix, index), uint32(parameter.id))
			emit(fmt.Sprintf("%s.interface.allTypeParameters.%d.flags", prefix, index), uint32(parameter.flags))
		}
		thisType := interfaceType.thisType
		emit(prefix+".interface.thisType.null", thisType == nil)
		if thisType != nil {
			emit(prefix+".interface.thisType.id", uint32(thisType.id))
			typeParameter := thisType.AsTypeParameter()
			emit(prefix+".interface.thisType.isThisType", typeParameter.isThisType)
			emit(prefix+".interface.thisType.constraintNull", typeParameter.constraint == nil)
			if typeParameter.constraint != nil {
				emit(prefix+".interface.thisType.constraint.id", uint32(typeParameter.constraint.id))
			}
		}
		typeParameters := interfaceType.TypeParameters()
		emit(prefix+".interface.typeParameters.length", len(typeParameters))
		for index, parameter := range typeParameters {
			emit(fmt.Sprintf("%s.interface.typeParameters.%d.id", prefix, index), uint32(parameter.id))
		}
		emit(prefix+".interface.instantiations.length", len(interfaceType.instantiations))
		emit(prefix+".interface.declaredMembersResolved", interfaceType.declaredMembersResolved)
		members := interfaceType.declaredMembers
		emit(prefix+".interface.members.length", members.Len())
		for index := 0; index < members.Len(); index++ {
			memberPrefix := fmt.Sprintf("%s.interface.members.%d", prefix, index)
			member := members.SymbolAt(index)
			emit(memberPrefix+".key", members.KeyAt(index))
			emitSymbol(memberPrefix+".symbol", member)
			if member != nil {
				resolvedType := c.valueSymbolLinks.Get(member).resolvedType
				emit(memberPrefix+".resolvedType.null", resolvedType == nil)
				if resolvedType != nil {
					emit(memberPrefix+".resolvedType.id", uint32(resolvedType.id))
				}
			}
		}
	}

	emitTuple := func(prefix string, tuple *TupleType) {
		emit(prefix+".tuple.minLength", tuple.minLength)
		emit(prefix+".tuple.fixedLength", tuple.fixedLength)
		emit(prefix+".tuple.combinedFlags", uint32(tuple.combinedFlags))
		emit(prefix+".tuple.readonly", tuple.readonly)
		emit(prefix+".tuple.elementInfo.length", len(tuple.elementInfos))
		for index, info := range tuple.elementInfos {
			emit(fmt.Sprintf("%s.tuple.elementInfo.%d.flags", prefix, index), uint32(info.flags))
			emit(fmt.Sprintf("%s.tuple.elementInfo.%d.labeled", prefix, index), info.labeledDeclaration != nil)
		}
	}

	emitIndex := func(prefix string, t *Type) {
		index := t.AsIndexType()
		target := index.Target()
		emit(prefix+".target.null", target == nil)
		if target != nil {
			emit(prefix+".target.id", uint32(target.id))
			emit(prefix+".target.flags", uint32(target.flags))
			emit(prefix+".target.kind", uint8(target.kind))
		}
		emit(prefix+".indexFlags", uint32(index.indexFlags))
		emit(prefix+".aliasNull", t.alias == nil)
	}

	emitIndexedAccess := func(prefix string, t *Type) {
		access := t.AsIndexedAccessType()
		objectType := access.ObjectType()
		emit(prefix+".object.null", objectType == nil)
		if objectType != nil {
			emit(prefix+".object.id", uint32(objectType.id))
			emit(prefix+".object.flags", uint32(objectType.flags))
			emit(prefix+".object.kind", uint8(objectType.kind))
		}
		indexType := access.IndexType()
		emit(prefix+".index.null", indexType == nil)
		if indexType != nil {
			emit(prefix+".index.id", uint32(indexType.id))
			emit(prefix+".index.flags", uint32(indexType.flags))
			emit(prefix+".index.kind", uint8(indexType.kind))
		}
		emit(prefix+".accessFlags", uint32(access.accessFlags))
		resolvedConstraint := access.resolvedConstraint
		emit(prefix+".resolvedConstraint.null", resolvedConstraint == nil)
		if resolvedConstraint != nil {
			emit(prefix+".resolvedConstraint.id", uint32(resolvedConstraint.id))
			emit(prefix+".resolvedConstraint.flags", uint32(resolvedConstraint.flags))
		}
		emit(prefix+".aliasNull", t.alias == nil)
	}

	emitTypeSummary := func(prefix string, t *Type) {
		emit(prefix+".id", uint32(t.id))
		emit(prefix+".flags", uint32(t.flags))
		emit(prefix+".objectFlags", uint32(t.objectFlags))
		emit(prefix+".kind", uint8(t.kind))
		switch t.kind {
		case typeKindIntrinsic:
			emit(prefix+".name", t.AsIntrinsicType().IntrinsicName())
		case typeKindLiteral:
			emit(prefix+".value", t.AsLiteralType().String())
		case typeKindIndex:
			emitIndex(prefix, t)
		case typeKindIndexedAccess:
			emitIndexedAccess(prefix, t)
		case typeKindUnion, typeKindIntersection:
			emit(prefix+".aliasNull", t.alias == nil)
			constituents := t.Types()
			emit(prefix+".length", len(constituents))
			for index, constituent := range constituents {
				emit(fmt.Sprintf("%s.%d.id", prefix, index), uint32(constituent.id))
				emit(fmt.Sprintf("%s.%d.flags", prefix, index), uint32(constituent.flags))
			}
		case typeKindTypeParameter:
			emitSymbol(prefix+".symbol", t.symbol)
			emit(prefix+".thisType", t.AsTypeParameter().isThisType)
		case typeKindTypeReference:
			reference := t.AsTypeReference()
			emit(prefix+".target.null", reference.target == nil)
			if reference.target != nil {
				emit(prefix+".target.id", uint32(reference.target.id))
				emit(prefix+".target.kind", uint8(reference.target.kind))
			}
			emit(prefix+".typeArguments.length", len(reference.resolvedTypeArguments))
			for index, argument := range reference.resolvedTypeArguments {
				emit(fmt.Sprintf("%s.typeArguments.%d.id", prefix, index), uint32(argument.id))
				emit(fmt.Sprintf("%s.typeArguments.%d.flags", prefix, index), uint32(argument.flags))
			}
		case typeKindTuple:
			tuple := t.AsTupleType()
			emit(prefix+".tuple.minLength", tuple.minLength)
			emit(prefix+".tuple.fixedLength", tuple.fixedLength)
			emit(prefix+".tuple.combinedFlags", uint32(tuple.combinedFlags))
			emit(prefix+".tuple.readonly", tuple.readonly)
		case typeKindObject:
			objectType := t.AsObjectType()
			emitSymbol(prefix+".object.symbol", objectType.symbol)
			emit(prefix+".object.alias.null", objectType.alias == nil)
		}
	}

	emitSignature := func(prefix string, signature *Signature, c *Checker) {
		emit(prefix+".id", uint32(signature.Id()))
		emit(prefix+".flags", uint32(signature.Flags()))
		emit(prefix+".hasRestParameter", signature.HasRestParameter())
		emit(prefix+".minArgumentCount", signature.MinArgumentCount())
		declaration := signature.Declaration()
		emit(prefix+".declaration.null", declaration == nil)
		if declaration != nil {
			emit(prefix+".declaration.kind", int16(declaration.Kind))
			emit(prefix+".declaration.pos", declaration.Pos())
			emit(prefix+".declaration.end", declaration.End())
		}
		typeParameters := signature.TypeParameters()
		emit(prefix+".typeParameters.length", len(typeParameters))
		for index, parameterType := range typeParameters {
			parameterPrefix := fmt.Sprintf("%s.typeParameters.%d", prefix, index)
			emit(parameterPrefix+".id", uint32(parameterType.id))
			emit(parameterPrefix+".flags", uint32(parameterType.flags))
			emitSymbol(parameterPrefix+".symbol", parameterType.symbol)
		}
		thisParameter := signature.ThisParameter()
		emitSymbol(prefix+".thisParameter", thisParameter)
		if thisParameter != nil {
			emitTypeSummary(prefix+".thisParameter.type", c.getTypeOfSymbol(thisParameter))
		}
		parameters := signature.Parameters()
		emit(prefix+".parameters.length", len(parameters))
		for index, parameter := range parameters {
			parameterPrefix := fmt.Sprintf("%s.parameters.%d", prefix, index)
			emitSymbol(parameterPrefix, parameter)
			emitTypeSummary(parameterPrefix+".type", c.getTypeOfSymbol(parameter))
		}
		emit(prefix+".resolvedReturnType.null", signature.resolvedReturnType == nil)
		if signature.resolvedReturnType != nil {
			emitTypeSummary(prefix+".resolvedReturnType", signature.resolvedReturnType)
		}
		var returnTypeNode *ast.Node
		if declaration != nil {
			returnTypeNode = declaration.Type()
		}
		emit(prefix+".returnTypeNode.null", returnTypeNode == nil)
		if returnTypeNode != nil {
			emitTypeSummary(prefix+".returnTypeNode.type", c.getTypeFromTypeNode(returnTypeNode))
		}
	}

	emitIndexInfo := func(prefix string, indexInfo *IndexInfo) {
		emit(prefix+".keyType.null", indexInfo.KeyType() == nil)
		if indexInfo.KeyType() != nil {
			emitTypeSummary(prefix+".keyType", indexInfo.KeyType())
		}
		emit(prefix+".valueType.null", indexInfo.ValueType() == nil)
		if indexInfo.ValueType() != nil {
			emitTypeSummary(prefix+".valueType", indexInfo.ValueType())
		}
		emit(prefix+".readonly", indexInfo.IsReadonly())
		declaration := indexInfo.Declaration()
		emit(prefix+".declaration.null", declaration == nil)
		if declaration != nil {
			emit(prefix+".declaration.kind", int16(declaration.Kind))
			emit(prefix+".declaration.pos", declaration.Pos())
			emit(prefix+".declaration.end", declaration.End())
		}
	}

	emitObject := func(prefix string, t *Type, c *Checker) {
		objectType := t.AsObjectType()
		emit(prefix+".object.symbol.null", objectType.symbol == nil)
		if objectType.symbol != nil {
			emit(prefix+".object.symbol.name", normalizeSymbolName(objectType.symbol.Name()))
			emit(prefix+".object.symbol.flags", uint32(objectType.symbol.Flags()))
			emit(prefix+".object.symbol.checkFlags", uint32(objectType.symbol.CheckFlags()))
		}
		alias := objectType.alias
		emit(prefix+".object.alias.null", alias == nil)
		if alias != nil {
			emitSymbol(prefix+".object.alias.symbol", alias.Symbol())
			aliasArguments := alias.TypeArguments()
			emit(prefix+".object.alias.typeArguments.length", len(aliasArguments))
			for index, argument := range aliasArguments {
				emit(fmt.Sprintf("%s.object.alias.typeArguments.%d.id", prefix, index), uint32(argument.id))
				emit(fmt.Sprintf("%s.object.alias.typeArguments.%d.flags", prefix, index), uint32(argument.flags))
			}
		}
		emit(prefix+".object.resolvedBefore", t.objectFlags&ObjectFlagsMembersResolved != 0)
		typeCountBefore := c.TypeCount
		signatureCountBefore := c.SignatureCount
		properties := c.getPropertiesOfType(t)
		callSignatures := c.getSignaturesOfType(t, SignatureKindCall)
		constructSignatures := c.getSignaturesOfType(t, SignatureKindConstruct)
		indexInfos := c.getIndexInfosOfType(t)
		emit(prefix+".object.resolvedAfter", t.objectFlags&ObjectFlagsMembersResolved != 0)
		emit(prefix+".object.typeCountDelta", c.TypeCount-typeCountBefore)
		emit(prefix+".object.signatureCountDelta", c.SignatureCount-signatureCountBefore)
		emit(prefix+".object.properties.length", len(properties))
		for index, property := range properties {
			propertyPrefix := fmt.Sprintf("%s.object.properties.%d", prefix, index)
			emitSymbol(propertyPrefix, property)
			declaration := property.ValueDeclaration()
			emit(propertyPrefix+".declaration.null", declaration == nil)
			if declaration != nil {
				emit(propertyPrefix+".declaration.kind", int16(declaration.Kind))
				emit(propertyPrefix+".declaration.pos", declaration.Pos())
				emit(propertyPrefix+".declaration.end", declaration.End())
				emit(propertyPrefix+".declaration.optional", declaration.QuestionToken() != nil)
			}
			emitTypeSummary(propertyPrefix+".type", c.getTypeOfSymbol(property))
		}
		emit(prefix+".object.callSignatures.length", len(callSignatures))
		for index, signature := range callSignatures {
			emitSignature(fmt.Sprintf("%s.object.callSignatures.%d", prefix, index), signature, c)
		}
		emit(prefix+".object.constructSignatures.length", len(constructSignatures))
		for index, signature := range constructSignatures {
			emitSignature(fmt.Sprintf("%s.object.constructSignatures.%d", prefix, index), signature, c)
		}
		emit(prefix+".object.indexInfos.length", len(indexInfos))
		for index, indexInfo := range indexInfos {
			emitIndexInfo(fmt.Sprintf("%s.object.indexInfos.%d", prefix, index), indexInfo)
		}
	}

	emitConditional := func(prefix string, conditional *ConditionalType, t *Type) {
		root := conditional.Root()
		emit(prefix+".root.null", root == nil)
		if root != nil {
			node := root.node.AsNode()
			emit(prefix+".root.node.null", node == nil)
			if node != nil {
				emit(prefix+".root.node.kind", int16(node.Kind))
				emit(prefix+".root.node.pos", node.Pos())
				emit(prefix+".root.node.end", node.End())
			}
			emit(prefix+".root.distributive", root.isDistributive)
			emit(prefix+".root.aliasNull", root.alias == nil)
			emit(prefix+".root.instantiations.length", len(root.instantiations))
			emit(prefix+".root.inferTypeParameters.length", len(root.inferTypeParameters))
			for index, parameter := range root.inferTypeParameters {
				emit(fmt.Sprintf("%s.root.inferTypeParameters.%d.id", prefix, index), uint32(parameter.id))
				emit(fmt.Sprintf("%s.root.inferTypeParameters.%d.flags", prefix, index), uint32(parameter.flags))
			}
			emit(prefix+".root.outerTypeParameters.length", len(root.outerTypeParameters))
			for index, parameter := range root.outerTypeParameters {
				emit(fmt.Sprintf("%s.root.outerTypeParameters.%d.id", prefix, index), uint32(parameter.id))
				emit(fmt.Sprintf("%s.root.outerTypeParameters.%d.flags", prefix, index), uint32(parameter.flags))
			}
		}
		emit(prefix+".aliasNull", t.alias == nil)
		emit(prefix+".mapperNull", conditional.mapper == nil)
		emit(prefix+".combinedMapperNull", conditional.combinedMapper == nil)
		emit(prefix+".checkType.null", conditional.checkType == nil)
		if conditional.checkType != nil {
			emit(prefix+".checkType.id", uint32(conditional.checkType.id))
			emit(prefix+".checkType.flags", uint32(conditional.checkType.flags))
		}
		emit(prefix+".extendsType.null", conditional.extendsType == nil)
		if conditional.extendsType != nil {
			emit(prefix+".extendsType.id", uint32(conditional.extendsType.id))
			emit(prefix+".extendsType.flags", uint32(conditional.extendsType.flags))
		}
	}

	emitTemplateLiteral := func(prefix string, template *TemplateLiteralType) {
		texts := template.Texts()
		types := template.Types()
		emit(prefix+".texts.length", len(texts))
		for index, text := range texts {
			emit(fmt.Sprintf("%s.texts.%d", prefix, index), text)
		}
		emit(prefix+".types.length", len(types))
		for index, typeNode := range types {
			emit(fmt.Sprintf("%s.types.%d.id", prefix, index), uint32(typeNode.id))
			emit(fmt.Sprintf("%s.types.%d.flags", prefix, index), uint32(typeNode.flags))
			emit(fmt.Sprintf("%s.types.%d.kind", prefix, index), uint8(typeNode.kind))
		}
	}

	var emitType func(string, *Type, *Checker)
	emitType = func(prefix string, t *Type, c *Checker) {
		emit(prefix+".id", uint32(t.id))
		emit(prefix+".flags", uint32(t.flags))
		emit(prefix+".objectFlags", uint32(t.objectFlags))
		emit(prefix+".kind", uint8(t.kind))
		switch t.kind {
		case typeKindIntrinsic:
			emit(prefix+".name", t.AsIntrinsicType().IntrinsicName())
		case typeKindLiteral:
			emit(prefix+".value", t.AsLiteralType().String())
		case typeKindUniqueESSymbol:
			emit(prefix+".name", normalizeUniqueESSymbolName(t.AsUniqueESSymbolType().Name()))
			emitSymbol(prefix+".symbol", t.symbol)
		case typeKindIndex:
			emitIndex(prefix, t)
		case typeKindIndexedAccess:
			emitIndexedAccess(prefix, t)
		case typeKindConditional:
			emitConditional(prefix, t.AsConditionalType(), t)
		case typeKindTemplateLiteral:
			emitTemplateLiteral(prefix, t.AsTemplateLiteralType())
		case typeKindUnion, typeKindIntersection:
			emit(prefix+".aliasNull", t.alias == nil)
			constituents := t.Types()
			emit(prefix+".length", len(constituents))
			for index, constituent := range constituents {
				emit(fmt.Sprintf("%s.%d.id", prefix, index), uint32(constituent.id))
				emit(fmt.Sprintf("%s.%d.flags", prefix, index), uint32(constituent.flags))
			}
		case typeKindTypeParameter:
			typeParameter := t.AsTypeParameter()
			emitSymbol(prefix+".symbol", t.symbol)
			emit(prefix+".constraintNull", typeParameter.constraint == nil)
			if typeParameter.constraint != nil {
				emit(prefix+".constraint.id", uint32(typeParameter.constraint.id))
			}
			emit(prefix+".thisType", typeParameter.isThisType)
		case typeKindTypeReference:
			reference := t.AsTypeReference()
			emitReference(prefix, reference)
			if reference.target != nil && reference.target.kind == typeKindTuple {
				emitType(prefix+".target", reference.target, c)
			}
		case typeKindTuple:
			tuple := t.AsTupleType()
			emitReference(prefix, tuple.AsTypeReference())
			emitInterface(prefix, tuple.AsInterfaceType(), c)
			emitTuple(prefix, tuple)
		case typeKindObject:
			emitObject(prefix, t, c)
		}
	}

	for _, fixture := range typeNodeOracleFixtures {
		var file *ast.SourceFile
		if shouldBindTypeNodeOracleFixture(fixture.key) {
			file = parseAndBindTypeNodeOracleSource(fixture.source)
		} else {
			file = parseTypeNodeOracleSource(fixture.source)
		}
		typeNode := selectTypeNodeOracleFixture(file, fixture.selector)
		emit(fixture.key+".parse.kind", int16(typeNode.Kind))
		emit(fixture.key+".parse.pos", typeNode.Pos())
		emit(fixture.key+".parse.end", typeNode.End())

		for _, strictNullChecks := range []bool{true, false} {
			prefix := fixture.key + ".loose"
			if strictNullChecks {
				prefix = fixture.key + ".strict"
			}
			c := newTypeNodeOracleChecker(strictNullChecks)
			emit(prefix+".baseCount", c.TypeCount)

			first := c.getTypeFromTypeNode(typeNode)
			emit(prefix+".count", c.TypeCount)
			emitType(prefix+".type", first, c)

			second := c.getTypeFromTypeNode(typeNode)
			emit(prefix+".repeat.identity", first == second)
			emit(prefix+".repeat.count", c.TypeCount)
		}
	}

	for _, fixture := range declaredTypeParameterOracleFixtures {
		file := parseAndBindTypeNodeOracleSource(fixture.source)
		typeNode := selectTypeNodeOracleFixture(file, fixture.selector)
		declaration := findFirstTypeNodeOracleNode(file.AsNode(), ast.KindTypeParameter)
		symbol := declaration.Symbol()
		if symbol == nil {
			panic("bound type parameter declaration has no symbol: " + fixture.key)
		}
		for _, strictNullChecks := range []bool{true, false} {
			prefix := fixture.key + ".loose"
			if strictNullChecks {
				prefix = fixture.key + ".strict"
			}
			c := newTypeNodeOracleChecker(strictNullChecks)
			emit(prefix+".baseCount", c.TypeCount)
			first := c.getDeclaredTypeOfTypeParameter(symbol)
			emit(prefix+".count", c.TypeCount)
			emitType(prefix+".type", first, c)
			second := c.getDeclaredTypeOfTypeParameter(symbol)
			emit(prefix+".repeat.identity", first == second)
			emit(prefix+".repeat.count", c.TypeCount)
			resolved := c.getTypeFromTypeNode(typeNode)
			emit(prefix+".node.identity", first == resolved)
			emit(prefix+".node.count", c.TypeCount)
		}
	}

	for _, fixture := range tupleCacheOracleFixtures {
		for _, strictNullChecks := range []bool{true, false} {
			prefix := fixture.key + ".loose"
			if strictNullChecks {
				prefix = fixture.key + ".strict"
			}
			file := parseTypeNodeOracleSource(fixture.source)
			firstNode := file.Statements.Nodes[0].AsTypeAliasDeclaration().Type
			secondNode := file.Statements.Nodes[1].AsTypeAliasDeclaration().Type
			c := newTypeNodeOracleChecker(strictNullChecks)
			first := c.getTypeFromTypeNode(firstNode)
			firstCount := c.TypeCount
			second := c.getTypeFromTypeNode(secondNode)
			emit(prefix+".firstCount", firstCount)
			emit(prefix+".identity", first == second)
			emit(prefix+".targetIdentity", first.AsTypeReference().target == second.AsTypeReference().target)
			emit(prefix+".count", c.TypeCount)
			emit(prefix+".tupleCacheCount", len(c.tupleTypes))
		}
	}

	sameTypeSlice := func(left, right []*Type) bool {
		if len(left) != len(right) {
			return false
		}
		if len(left) == 0 {
			return (left == nil) == (right == nil)
		}
		return &left[0] == &right[0]
	}
	emitArguments := func(argumentPrefix string, arguments []*Type) {
		emit(argumentPrefix+".length", len(arguments))
		for index, argument := range arguments {
			emit(fmt.Sprintf("%s.%d.id", argumentPrefix, index), uint32(argument.id))
			emit(fmt.Sprintf("%s.%d.flags", argumentPrefix, index), uint32(argument.flags))
			emit(fmt.Sprintf("%s.%d.kind", argumentPrefix, index), uint8(argument.kind))
		}
	}

	for _, fixture := range deferredReferenceOracleFixtures {
		for _, strictNullChecks := range []bool{true, false} {
			prefix := fixture.key + ".loose"
			if strictNullChecks {
				prefix = fixture.key + ".strict"
			}
			file := parseAndBindTypeNodeOracleSource(fixture.source)
			aliasDeclarations := findAllTypeNodeOracleNodes(file.AsNode(), ast.KindTypeAliasDeclaration)
			var typeNodes []*ast.Node
			if fixture.isPair {
				typeNodes = []*ast.Node{
					aliasDeclarations[len(aliasDeclarations)-2].AsTypeAliasDeclaration().Type,
					aliasDeclarations[len(aliasDeclarations)-1].AsTypeAliasDeclaration().Type,
				}
			} else {
				typeNodes = []*ast.Node{aliasDeclarations[len(aliasDeclarations)-1].AsTypeAliasDeclaration().Type}
			}
			c := newTypeNodeOracleChecker(strictNullChecks)
			for symbol := range file.Locals.Values() {
				if symbol != nil {
					c.mergeGlobalSymbol(symbol)
				}
			}
			if fixture.needsArrayGlobals {
				c.globalArrayType = c.getGlobalType("Array", 1, true)
				c.anyArrayType = c.createTypeReference(c.globalArrayType, []*Type{c.anyType})
				c.globalReadonlyArrayType = c.getGlobalType("ReadonlyArray", 1, false)
				c.anyReadonlyArrayType = c.createTypeReference(c.globalReadonlyArrayType, []*Type{c.anyType})
			}

			emit(prefix+".baseCount", c.TypeCount)
			labels := []string{"first"}
			if fixture.isPair {
				labels = append(labels, "second")
			}
			types := make([]*Type, len(typeNodes))
			references := make([]*TypeReference, len(typeNodes))
			for index, typeNode := range typeNodes {
				itemPrefix := prefix + "." + labels[index]
				types[index] = c.getTypeFromTypeNode(typeNode)
				references[index] = types[index].AsTypeReference()
				emit(itemPrefix+".type.id", uint32(types[index].id))
				emit(itemPrefix+".type.flags", uint32(types[index].flags))
				emit(itemPrefix+".type.objectFlags", uint32(types[index].objectFlags))
				emit(itemPrefix+".type.kind", uint8(types[index].kind))
				emit(itemPrefix+".node.null", references[index].node == nil)
				emit(itemPrefix+".mapper.null", references[index].mapper == nil)
				alias := types[index].alias
				emit(itemPrefix+".alias.null", alias == nil)
				if alias != nil && alias.Symbol() != nil {
					emit(itemPrefix+".alias.symbol.name", normalizeSymbolName(alias.Symbol().Name()))
				}
				targetType := references[index].target
				emit(itemPrefix+".target.null", targetType == nil)
				if targetType != nil {
					emit(itemPrefix+".target.id", uint32(targetType.id))
					emit(itemPrefix+".target.flags", uint32(targetType.flags))
					emit(itemPrefix+".target.objectFlags", uint32(targetType.objectFlags))
					emit(itemPrefix+".target.kind", uint8(targetType.kind))
				}
				emit(itemPrefix+".resolvedTypeArguments.beforeNull", references[index].resolvedTypeArguments == nil)
			}

			emit(prefix+".typeCountAfterResolution", c.TypeCount)
			if fixture.isPair {
				emit(prefix+".referenceDistinct", types[0] != types[1])
				emit(prefix+".targetIdentity", references[0].target == references[1].target)
				emit(prefix+".aliasSymbolDistinct", types[0].alias.Symbol() != types[1].alias.Symbol())
			}

			arguments := make([][]*Type, len(types))
			for index, t := range types {
				itemPrefix := prefix + "." + labels[index]
				arguments[index] = c.getTypeArguments(t)
				emit(itemPrefix+".resolvedTypeArguments.afterNull", references[index].resolvedTypeArguments == nil)
				emitArguments(itemPrefix+".typeArguments", arguments[index])
			}

			emit(prefix+".typeCountAfterArguments", c.TypeCount)
			for index, t := range types {
				itemPrefix := prefix + "." + labels[index]
				repeatedArguments := c.getTypeArguments(t)
				emit(itemPrefix+".arguments.same", sameTypeSlice(arguments[index], repeatedArguments))
				emit(itemPrefix+".arguments.storedSame", sameTypeSlice(references[index].resolvedTypeArguments, arguments[index]))
			}

			if fixture.isPair {
				emit(prefix+".arguments.distinct", !sameTypeSlice(arguments[0], arguments[1]))
				sharedLength := min(len(arguments[0]), len(arguments[1]))
				for index := 0; index < sharedLength; index++ {
					emit(fmt.Sprintf("%s.arguments.elementIdentity.%d", prefix, index), arguments[0][index] == arguments[1][index])
				}
			}

			for index, typeNode := range typeNodes {
				itemPrefix := prefix + "." + labels[index]
				repeatedType := c.getTypeFromTypeNode(typeNode)
				repeatedTypeArguments := c.getTypeArguments(repeatedType)
				emit(itemPrefix+".reference.repeatIdentity", types[index] == repeatedType)
				emit(itemPrefix+".repeatArguments.same", sameTypeSlice(arguments[index], repeatedTypeArguments))
			}

			emit(prefix+".typeCountAfterRepeats", c.TypeCount)
		}
	}

	for _, fixture := range uniqueSymbolCacheOracleFixtures {
		for _, strictNullChecks := range []bool{true, false} {
			prefix := fixture.key + ".loose"
			if strictNullChecks {
				prefix = fixture.key + ".strict"
			}
			file := parseAndBindTypeNodeOracleSource(fixture.source)
			typeOperators := findAllTypeNodeOracleNodes(file.AsNode(), ast.KindTypeOperator)
			if len(typeOperators) != 2 {
				panic("unique-symbol cache fixture must have two type operators")
			}
			c := newTypeNodeOracleChecker(strictNullChecks)
			first := c.getTypeFromTypeNode(typeOperators[0])
			firstCount := c.TypeCount
			repeated := c.getTypeFromTypeNode(typeOperators[0])
			second := c.getTypeFromTypeNode(typeOperators[1])
			emit(prefix+".firstCount", firstCount)
			emit(prefix+".identity", first == repeated)
			emit(prefix+".distinct", first != second)
			emit(prefix+".count", c.TypeCount)
			emitType(prefix+".first", first, c)
			emitType(prefix+".second", second, c)
		}
	}

	return lines
}
