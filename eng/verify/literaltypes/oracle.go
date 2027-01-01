// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: temporary checker-package overlay used by the TypeScriptCS
// literal-expression verifier to invoke the locked Go parser and checker directly.

package checker

import (
	"encoding/hex"
	"fmt"
	"math"
	"strings"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/evaluator"
	"github.com/microsoft/TypeScript/tsc/internal/jsnum"
	"github.com/microsoft/TypeScript/tsc/internal/parser"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
)

func literalBool(value bool) string {
	if value {
		return "true"
	}
	return "false"
}

func initializeLiteralOracle(c *Checker) {
	c.compilerOptions = &core.CompilerOptions{}
	c.stringLiteralTypes = make(map[string]*Type)
	c.numberLiteralTypes = make(map[jsnum.Number]*Type)
	c.bigintLiteralTypes = make(map[jsnum.PseudoBigInt]*Type)
	c.enumLiteralTypes = make(map[EnumLiteralKey]*Type)
	c.enumNaNLiteralTypes = make(map[*ast.Symbol]*Type)
	c.unionTypes = make(map[CacheHashKey]*Type)
	c.unionOfUnionTypes = make(map[UnionOfUnionKey]*Type)
	c.subtypeReductionCache = make(map[CacheHashKey][]*Type)
	c.cachedTypes = make(map[CachedTypeKey]*Type)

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
	c.numberOrBigIntType = c.getUnionType([]*Type{c.numberType, c.bigintType})
	c.typeofType = c.getUnionType([]*Type{
		c.getStringLiteralType("bigint"),
		c.getStringLiteralType("boolean"),
		c.getStringLiteralType("function"),
		c.getStringLiteralType("number"),
		c.getStringLiteralType("object"),
		c.getStringLiteralType("string"),
		c.getStringLiteralType("symbol"),
		c.getStringLiteralType("undefined"),
	})
	c.getGlobalPromiseType = func() *Type { return nil }
	c.getGlobalPromiseTypeChecked = func() *Type { return nil }
	c.getGlobalNonNullableTypeAliasOrNil = func() *ast.Symbol { return nil }
	c.evaluate = evaluator.NewEvaluator(c.evaluateEntity, ast.OEKParentheses)
	c.assignableRelation = &Relation{}
	c.identityRelation = &Relation{}
	c.comparableRelation = &Relation{}
	c.subtypeRelation = &Relation{}
	c.strictSubtypeRelation = &Relation{}
}

func literalDescribeType(t *Type) string {
	shape := "other"
	switch t.kind {
	case typeKindIntrinsic:
		shape = "intrinsic:" + t.AsIntrinsicType().IntrinsicName()
	case typeKindLiteral:
		literal := t.AsLiteralType()
		fresh := literalBool(isFreshLiteralType(t))
		regular := literal.RegularType().id
		switch {
		case t.flags&TypeFlagsStringLiteral != 0:
			value, ok := literal.Value().(string)
			if !ok {
				panic("string literal value has unexpected type")
			}
			shape = fmt.Sprintf("string:%s:fresh=%s:regular=%d", strings.ToUpper(hex.EncodeToString([]byte(value))), fresh, regular)
		case t.flags&TypeFlagsNumberLiteral != 0:
			value, ok := literal.Value().(jsnum.Number)
			if !ok {
				panic("number literal value has unexpected type")
			}
			shape = fmt.Sprintf("number:%016X:fresh=%s:regular=%d", math.Float64bits(float64(value)), fresh, regular)
		case t.flags&TypeFlagsBigIntLiteral != 0:
			value, ok := literal.Value().(jsnum.PseudoBigInt)
			if !ok {
				panic("bigint literal value has unexpected type")
			}
			shape = fmt.Sprintf("bigint:%s:%s:fresh=%s:regular=%d", literalBool(value.Negative), value.Base10Value, fresh, regular)
		case t.flags&TypeFlagsBooleanLiteral != 0:
			value, ok := literal.Value().(bool)
			if !ok {
				panic("boolean literal value has unexpected type")
			}
			shape = fmt.Sprintf("boolean:%s:fresh=%s:regular=%d", literalBool(value), fresh, regular)
		default:
			shape = "literal:unknown"
		}
	case typeKindUnion:
		parts := make([]string, 0, len(t.Types()))
		for _, constituent := range t.Types() {
			parts = append(parts, literalDescribeType(constituent))
		}
		shape = "union:[" + strings.Join(parts, ",") + "]"
	case typeKindIntersection:
		shape = "intersection"
	}
	return fmt.Sprintf("kind=%d;flags=%d;objectFlags=%d;id=%d;shape=%s", t.kind, uint32(t.flags), uint32(t.objectFlags), t.id, shape)
}

type literalSceneEntry struct {
	name string
	type_ *Type
}

type literalKindEntry struct {
	name string
	kind TypeFlags
}

func literalKinds() []literalKindEntry {
	return []literalKindEntry{
		{"numberLike", TypeFlagsNumberLike},
		{"bigIntLike", TypeFlagsBigIntLike},
		{"stringLike", TypeFlagsStringLike},
		{"booleanLike", TypeFlagsBooleanLike},
		{"esSymbolLike", TypeFlagsESSymbolLike},
		{"voidLike", TypeFlagsVoidLike},
		{"primitive", TypeFlagsPrimitive},
		{"definitelyFalsy", TypeFlagsDefinitelyFalsy},
		{"unit", TypeFlagsUnit},
		{"never", TypeFlagsNever},
	}
}

func literalScene(c *Checker) []literalSceneEntry {
	negativeZero := jsnum.Number(math.Copysign(0, -1))
	return []literalSceneEntry{
		{"any", c.anyType},
		{"unknown", c.unknownType},
		{"undefined", c.undefinedType},
		{"null", c.nullType},
		{"string", c.stringType},
		{"number", c.numberType},
		{"bigint", c.bigintType},
		{"boolean", c.booleanType},
		{"symbol", c.esSymbolType},
		{"void", c.voidType},
		{"never", c.neverType},
		{"nonPrimitive", c.nonPrimitiveType},
		{"emptyString", c.emptyStringType},
		{"hello", c.getStringLiteralType("hello")},
		{"zero", c.zeroType},
		{"one", c.getNumberLiteralType(1)},
		{"negativeZero", c.getNumberLiteralType(negativeZero)},
		{"infinity", c.getNumberLiteralType(jsnum.Inf(1))},
		{"nan", c.getNumberLiteralType(jsnum.NaN())},
		{"bigintZero", c.zeroBigIntType},
		{"bigintOne", c.getBigIntLiteralType(jsnum.NewPseudoBigInt("1", false))},
		{"bigintNegativeOne", c.getBigIntLiteralType(jsnum.NewPseudoBigInt("1", true))},
		{"true", c.trueType},
		{"false", c.falseType},
		{"regularTrue", c.regularTrueType},
		{"regularFalse", c.regularFalseType},
		{"stringOrNumber", c.getUnionType([]*Type{c.stringType, c.numberType})},
		{"typeof", c.typeofType},
		{"stringOrNull", c.getUnionType([]*Type{c.stringType, c.nullType})},
		{"helloOrNull", c.getUnionType([]*Type{c.getStringLiteralType("hello"), c.nullType})},
		{"voidOrUndefined", c.getUnionType([]*Type{c.voidType, c.undefinedType})},
		{"helloOrNullOrUndefined", c.getUnionType([]*Type{c.getStringLiteralType("hello"), c.nullType, c.undefinedType})},
	}
}

// RunLiteralTypesOracle evaluates expression and primitive-check observations against the
// locked upstream parser and checker. The source contains one expression statement per line.
func RunLiteralTypesOracle(source string) ([]string, error) {
	logicalFileName := "/oracle/literals.ts"
	fileName := tspath.RootedFilePathFromNormalized(logicalFileName)
	parseOptions := ast.SourceFileParseOptions{
		FileName: fileName,
		PathKey:  tspath.CaseSensitive.PathKey(fileName.AsPath()),
	}
	sourceFile := parser.ParseSourceFile(parseOptions, source, core.ScriptKindTS)
	if diagnostics := sourceFile.Diagnostics(); len(diagnostics) != 0 {
		return nil, fmt.Errorf("literal oracle source has %d parse diagnostic(s)", len(diagnostics))
	}
	if sourceFile.Statements == nil {
		return nil, fmt.Errorf("literal oracle source has no statement list")
	}
	expressions := make([]*ast.Node, 0, len(sourceFile.Statements.Nodes))
	for _, statement := range sourceFile.Statements.Nodes {
		if statement.Kind != ast.KindExpressionStatement || statement.AsExpressionStatement().Expression == nil {
			return nil, fmt.Errorf("literal oracle source contains non-expression statement kind %d", statement.Kind)
		}
		expressions = append(expressions, statement.AsExpressionStatement().Expression.AsNode())
	}

	lines := make([]string, 0, len(expressions)*2+6000)
	emit := func(key string, value any) {
		lines = append(lines, fmt.Sprintf("%s\t%v", key, value))
	}

	modes := []struct {
		name   string
		strict bool
	}{
		{"strict", true},
		{"loose", false},
	}
	for _, mode := range modes {
		checker := &Checker{strictNullChecks: mode.strict, exactOptionalPropertyTypes: false}
		initializeLiteralOracle(checker)
		for index, expression := range expressions {
			typ := checker.checkExpression(expression)
			emit(fmt.Sprintf("expr.%s.%02d", mode.name, index), literalDescribeType(typ))
		}
		emit("expr."+mode.name+".typeCount", checker.TypeCount)
	}

	kinds := literalKinds()
	for _, mode := range modes {
		checker := &Checker{strictNullChecks: mode.strict, exactOptionalPropertyTypes: false}
		initializeLiteralOracle(checker)
		scene := literalScene(checker)
		for _, entry := range scene {
			emit("primitive."+mode.name+".type."+entry.name, literalDescribeType(entry.type_))
		}
		for _, entry := range scene {
			emit("primitive."+mode.name+".facts."+entry.name, uint32(checker.getTypeFacts(entry.type_, TypeFactsAll)))
		}
		for _, entry := range scene {
			for _, kind := range kinds {
				emit("primitive."+mode.name+".maybe."+entry.name+"."+kind.name, literalBool(checker.maybeTypeOfKind(entry.type_, kind.kind)))
			}
		}
		for _, entry := range scene {
			for _, kind := range kinds {
				emit("primitive."+mode.name+".kindassign."+entry.name+"."+kind.name, literalBool(checker.isTypeAssignableToKind(entry.type_, kind.kind)))
			}
		}
		for _, sourceEntry := range scene {
			for _, targetEntry := range scene {
				emit("primitive."+mode.name+".assign."+sourceEntry.name+"."+targetEntry.name, literalBool(checker.isTypeAssignableTo(sourceEntry.type_, targetEntry.type_)))
			}
		}
		for _, entry := range scene {
			emit("primitive."+mode.name+".unary."+entry.name, literalDescribeType(checker.getUnaryResultType(entry.type_)))
		}
		for _, entry := range scene {
			emit("primitive."+mode.name+".base."+entry.name, literalDescribeType(checker.getBaseTypeOfLiteralType(entry.type_)))
			emit("primitive."+mode.name+".comparisonbase."+entry.name, literalDescribeType(checker.getBaseTypeOfLiteralTypeForComparison(entry.type_)))
			emit("primitive."+mode.name+".falsy."+entry.name, literalDescribeType(checker.extractDefinitelyFalsyTypes(entry.type_)))
			emit("primitive."+mode.name+".truthy."+entry.name, literalDescribeType(checker.removeDefinitelyFalsyTypes(entry.type_)))
		}
		for _, entry := range scene {
			if mode.strict && (entry.name == "any" || entry.name == "unknown") {
				continue
			}
			emit("primitive."+mode.name+".nonnullable."+entry.name, literalDescribeType(checker.GetNonNullableType(entry.type_)))
			emit("primitive."+mode.name+".nullable."+entry.name, literalBool(checker.IsNullableType(entry.type_)))
		}
		for _, entry := range scene {
			emit("primitive."+mode.name+".nonnullableifneeded."+entry.name, literalDescribeType(checker.getNonNullableTypeIfNeeded(entry.type_)))
		}
		emit("primitive."+mode.name+".typeCount", checker.TypeCount)
	}

	return lines, nil
}
