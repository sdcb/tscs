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
	"github.com/microsoft/TypeScript/tsc/internal/jsnum"
	"github.com/microsoft/TypeScript/tsc/internal/parser"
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
	{"variable.intersection", `let x: string & "a";`, "variable"},
	{"variable.parenthesized", "let x: (string | number);", "variable"},
	{"variable.initializerAnnotated", `let x: number = "ignored";`, "variable"},
	{"variable.constAnnotated", "const x: string = 42;", "variable"},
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
}

var symbolOracleConfigs = []symbolOracleConfig{
	{"strict", true, false, false},
	{"strictExactUnknown", true, true, true},
	{"loose", false, false, false},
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
}

func newSymbolOracleChecker(config symbolOracleConfig) *Checker {
	c := &Checker{
		strictNullChecks:           config.strictNullChecks,
		exactOptionalPropertyTypes: config.exactOptional,
		useUnknownInCatchVariables: config.useUnknownInCatch,
	}
	c.getGlobalESSymbolConstructorTypeSymbolOrNil = func() *ast.Symbol { return nil }
	initializeSymbolPrimitiveOracle(c)
	return c
}

func parseAndBindSymbolOracleSource(source string) *ast.SourceFile {
	file := parser.ParseSourceFile(ast.SourceFileParseOptions{
		FileName: "/oracle/check-symbols.ts",
		PathKey:  "/oracle/check-symbols.ts",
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

func selectSymbolOracleFixture(file *ast.SourceFile, selector string) *ast.Node {
	switch selector {
	case "variable", "catch":
		return findSymbolOracleNode(file.AsNode(), ast.KindVariableDeclaration)
	case "parameter":
		return findSymbolOracleNode(file.AsNode(), ast.KindParameter)
	case "property":
		return findSymbolOracleNode(file.AsNode(), ast.KindPropertyDeclaration)
	case "propertySignature":
		return findSymbolOracleNode(file.AsNode(), ast.KindPropertySignature)
	case "interface":
		return findSymbolOracleNode(file.AsNode(), ast.KindInterfaceDeclaration)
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

			cold := newSymbolOracleChecker(config)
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

			warm := newSymbolOracleChecker(config)
			var direct *Type
			if declaration.Type() != nil {
				direct = warm.getTypeFromTypeNode(declaration.Type())
			}
			emit(prefix+".warm.directCount", warm.TypeCount)
			warmResult := warm.GetTypeOfSymbol(symbol)
			emit(prefix+".warm.identity", direct != nil && direct == warmResult)
			emit(prefix+".warm.count", warm.TypeCount)

			preset := newSymbolOracleChecker(config)
			presetLinks := preset.valueSymbolLinks.Get(symbol)
			presetLinks.resolvedType = preset.unknownType
			presetCount := preset.TypeCount
			presetResult := preset.GetTypeOfSymbol(symbol)
			emit(prefix+".preset.identity", presetResult == preset.unknownType)
			emit(prefix+".preset.countDelta", preset.TypeCount-presetCount)
		}
	}

	return lines
}
