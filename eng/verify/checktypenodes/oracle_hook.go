// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go,
// types.go, and parser/parser.go.
// Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: offline oracle hook compiled only into a temporary
// overlay of the pinned upstream checker package; it invokes the real Go
// type-node implementation on real ParseSourceFile inputs.

package checker

import (
	"fmt"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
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

func parseTypeNodeOracleSource(source string) *ast.SourceFile {
	return parser.ParseSourceFile(ast.SourceFileParseOptions{
		FileName: "/oracle/type.ts",
		PathKey:  "/oracle/type.ts",
	}, source, core.ScriptKindTS)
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

	for _, fixture := range typeNodeOracleFixtures {
		file := parseTypeNodeOracleSource(fixture.source)
		typeNode := selectTypeNodeOracleFixture(file, fixture.selector)
		emit(fixture.key+".parse.kind", int16(typeNode.Kind))
		emit(fixture.key+".parse.pos", typeNode.Pos())
		emit(fixture.key+".parse.end", typeNode.End())

		for _, strictNullChecks := range []bool{true, false} {
			prefix := fixture.key + ".loose"
			if strictNullChecks {
				prefix = fixture.key + ".strict"
			}
			c := &Checker{
				strictNullChecks:          strictNullChecks,
				exactOptionalPropertyTypes: false,
			}
			initializeTypeNodePrimitiveOracle(c)
			emit(prefix+".baseCount", c.TypeCount)

			first := c.getTypeFromTypeNode(typeNode)
			emit(prefix+".count", c.TypeCount)
			emitType(prefix+".type", first)

			second := c.getTypeFromTypeNode(typeNode)
			emit(prefix+".repeat.identity", first == second)
			emit(prefix+".repeat.count", c.TypeCount)
		}
	}

	return lines
}
