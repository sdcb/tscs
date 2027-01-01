// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/flow.go and checker.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: temporary checker-package overlay used by the TypeScriptCS
// narrowing verifier to invoke the locked Go parser and checker implementation directly.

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

// NarrowingFixture is one named expression source sent by the C# verifier.
type NarrowingFixture struct {
	Key    string `json:"key"`
	Source string `json:"source"`
}

type narrowingParsedFixture struct {
	key  string
	root *ast.Node
}

type narrowingBoundFixture struct {
	key  string
	root *ast.Node
	refs map[string]*ast.Node
}

type narrowingSceneEntry struct {
	name string
	type_ *Type
}

type narrowingFactCase struct {
	name  string
	facts TypeFacts
}

type narrowingOperatorCase struct {
	name string
	kind ast.Kind
}

func initializeNarrowingOracle(c *Checker) {
	c.compilerOptions = &core.CompilerOptions{}
	c.stringLiteralTypes = make(map[string]*Type)
	c.numberLiteralTypes = make(map[jsnum.Number]*Type)
	c.bigintLiteralTypes = make(map[jsnum.PseudoBigInt]*Type)
	c.enumLiteralTypes = make(map[EnumLiteralKey]*Type)
	c.enumNaNLiteralTypes = make(map[*ast.Symbol]*Type)
	c.unionTypes = make(map[CacheHashKey]*Type)
	c.unionOfUnionTypes = make(map[UnionOfUnionKey]*Type)
	c.intersectionTypes = make(map[CacheHashKey]*Type)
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
	// Match Checker.InitializeExpressionTypes allocation order.
	c.templateLiteralTypes = make(map[CacheHashKey]*Type)
	c.templateConstraintType = c.getUnionType([]*Type{
		c.stringType,
		c.numberType,
		c.booleanType,
		c.bigintType,
		c.nullType,
		c.undefinedType,
	})
	c.unknownSymbol = ast.NewSymbol()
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

func narrowingBool(value bool) string {
	if value {
		return "true"
	}
	return "false"
}

func describeNarrowingType(t *Type) string {
	shape := "other"
	switch t.kind {
	case typeKindIntrinsic:
		shape = "intrinsic:" + t.AsIntrinsicType().IntrinsicName()
	case typeKindLiteral:
		literal := t.AsLiteralType()
		fresh := narrowingBool(isFreshLiteralType(t))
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
			shape = fmt.Sprintf("bigint:%s:%s:fresh=%s:regular=%d", narrowingBool(value.Negative), value.Base10Value, fresh, regular)
		case t.flags&TypeFlagsBooleanLiteral != 0:
			value, ok := literal.Value().(bool)
			if !ok {
				panic("boolean literal value has unexpected type")
			}
			shape = fmt.Sprintf("boolean:%s:fresh=%s:regular=%d", narrowingBool(value), fresh, regular)
		default:
			shape = "literal:unknown"
		}
	case typeKindUnion:
		parts := make([]string, 0, len(t.Types()))
		for _, constituent := range t.Types() {
			parts = append(parts, describeNarrowingType(constituent))
		}
		shape = "union:[" + strings.Join(parts, ",") + "]"
	case typeKindIntersection:
		shape = "intersection"
	}
	return fmt.Sprintf("kind=%d;flags=%d;objectFlags=%d;id=%d;shape=%s", t.kind, uint32(t.flags), uint32(t.objectFlags), t.id, shape)
}

func parseNarrowingFixture(source string) (*ast.Node, error) {
	logicalFileName := "/oracle/narrowing.ts"
	fileName := tspath.RootedFilePathFromNormalized(logicalFileName)
	parseOptions := ast.SourceFileParseOptions{
		FileName: fileName,
		PathKey:  tspath.CaseSensitive.PathKey(fileName.AsPath()),
	}
	sourceFile := parser.ParseSourceFile(parseOptions, source+";", core.ScriptKindTS)
	if diagnostics := sourceFile.Diagnostics(); len(diagnostics) != 0 {
		return nil, fmt.Errorf("narrowing fixture %q has %d parse diagnostic(s)", source, len(diagnostics))
	}
	if sourceFile.Statements == nil || len(sourceFile.Statements.Nodes) != 1 {
		return nil, fmt.Errorf("narrowing fixture %q has an unexpected statement list", source)
	}
	statement := sourceFile.Statements.Nodes[0]
	if statement.Kind != ast.KindExpressionStatement || statement.AsExpressionStatement().Expression == nil {
		return nil, fmt.Errorf("narrowing fixture %q is not an expression statement", source)
	}
	return statement.AsExpressionStatement().Expression.AsNode(), nil
}

func parseNarrowingFixtures(fixtures []NarrowingFixture) ([]narrowingParsedFixture, error) {
	parsed := make([]narrowingParsedFixture, 0, len(fixtures))
	for _, fixture := range fixtures {
		root, err := parseNarrowingFixture(fixture.Source)
		if err != nil {
			return nil, err
		}
		parsed = append(parsed, narrowingParsedFixture{key: fixture.Key, root: root})
	}
	return parsed, nil
}

func bindNarrowingFixture(
	c *Checker,
	fixture narrowingParsedFixture,
	symbols map[string]*ast.Symbol,
) narrowingBoundFixture {
	refs := make(map[string]*ast.Node)
	var visit func(*ast.Node)
	visit = func(node *ast.Node) {
		if node.Kind == ast.KindIdentifier {
			name := node.Text()
			if _, ok := refs[name]; !ok {
				refs[name] = node
			}
			symbol := symbols[name]
			if symbol == nil {
				symbol = ast.NewSymbol()
				symbol.SetName(name)
				symbols[name] = symbol
			}
			c.symbolNodeLinks.Get(node).resolvedSymbol = symbol
		}
		node.ForEachChild(func(child *ast.Node) bool {
			visit(child)
			return false
		})
	}
	visit(fixture.root)
	return narrowingBoundFixture{key: fixture.key, root: fixture.root, refs: refs}
}

func narrowingScene(c *Checker) []narrowingSceneEntry {
	stringType := c.stringType
	numberType := c.numberType
	bigIntType := c.bigintType
	booleanType := c.booleanType
	nullType := c.nullType
	undefinedType := c.undefinedType
	helloType := c.getStringLiteralType("hello")
	worldType := c.getStringLiteralType("world")
	numberOne := c.getNumberLiteralType(1)
	bigIntOne := c.getBigIntLiteralType(jsnum.NewPseudoBigInt("1", false))
	return []narrowingSceneEntry{
		{"any", c.anyType},
		{"unknown", c.unknownType},
		{"undefined", undefinedType},
		{"null", nullType},
		{"string", stringType},
		{"number", numberType},
		{"bigint", bigIntType},
		{"boolean", booleanType},
		{"symbol", c.esSymbolType},
		{"void", c.voidType},
		{"never", c.neverType},
		{"nonPrimitive", c.nonPrimitiveType},
		{"emptyString", c.emptyStringType},
		{"hello", helloType},
		{"zero", c.zeroType},
		{"one", numberOne},
		{"bigintZero", c.zeroBigIntType},
		{"bigintOne", bigIntOne},
		{"true", c.trueType},
		{"false", c.falseType},
		{"regularTrue", c.regularTrueType},
		{"regularFalse", c.regularFalseType},
		{"stringOrNumber", c.getUnionType([]*Type{stringType, numberType})},
		{"stringOrNull", c.getUnionType([]*Type{stringType, nullType})},
		{"stringOrNullOrUndefined", c.getUnionType([]*Type{stringType, nullType, undefinedType})},
		{"undefinedOrNull", c.getUnionType([]*Type{undefinedType, nullType})},
		{"numberOrStringOrBoolean", c.getUnionType([]*Type{numberType, stringType, booleanType})},
		{"helloOrWorld", c.getUnionType([]*Type{helloType, worldType})},
		{"zeroOrOne", c.getUnionType([]*Type{c.zeroType, numberOne})},
		{"bigintZeroOrOne", c.getUnionType([]*Type{c.zeroBigIntType, bigIntOne})},
		{"trueOrFalse", c.getUnionType([]*Type{c.trueType, c.falseType})},
		{"mixedLiteralPrimitive", c.getUnionType([]*Type{helloType, numberType})},
		{"maybeString", c.getUnionType([]*Type{c.emptyStringType, helloType, nullType, undefinedType})},
		{"typeof", c.typeofType},
	}
}

func narrowingUnsupportedAdjusted(strict bool, typeName string, factName string) bool {
	return strict && typeName == "unknown" ||
		strict && typeName == "any" &&
			(factName == "neUndefined" || factName == "neNull" || factName == "neUndefinedOrNull" || factName == "truthy")
}

func narrowingUnsupportedTruthiness(strict bool, typeName string, assumeTrue bool) bool {
	return strict && typeName == "unknown" || strict && typeName == "any" && assumeTrue
}

func narrowingUnsupportedEquality(strict bool, typeName string, valueKey string) bool {
	return strict && typeName == "unknown" && valueKey == "null"
}

func narrowingUnsupportedLiteral(strict bool, typeName string, literalKey string, assumeTrue bool) bool {
	return strict && typeName == "unknown" && !assumeTrue ||
		strict && typeName == "any" && !assumeTrue && literalKey == "undefined" ||
		assumeTrue && literalKey == "function" && typeName != "any" && typeName != "never"
}

func narrowingTruthinessConditionKey(key string) bool {
	switch key {
	case "truthy", "not", "doubleNot", "paren", "nonNull", "notParen",
		"andSame", "orSame", "andOther", "orOther", "commaSame", "assignTrue",
		"orAssignFalse", "andAssignTrue", "nullishAssignZero":
		return true
	}
	return false
}

func narrowingUnsupportedCondition(strict bool, typeName string, conditionKey string, assumeTrue bool) bool {
	return strict && typeName == "unknown" ||
		strict && typeName == "any" && narrowingTruthinessConditionKey(conditionKey) ||
		strict && typeName == "any" && conditionKey == "typeofUndefined" && !assumeTrue ||
		conditionKey == "typeofFunction" && typeName != "any" && typeName != "never" && assumeTrue
}

// RunNarrowingOracle evaluates the C# narrowing matrix against the locked upstream checker.
func RunNarrowingOracle(conditionFixtures []NarrowingFixture, valueFixtures []NarrowingFixture) ([]string, error) {
	parsedConditions, err := parseNarrowingFixtures(conditionFixtures)
	if err != nil {
		return nil, err
	}
	parsedValues, err := parseNarrowingFixtures(valueFixtures)
	if err != nil {
		return nil, err
	}
	parsedLiterals, err := parseNarrowingFixtures([]NarrowingFixture{
		{"string", "\"string\""},
		{"number", "\"number\""},
		{"bigint", "\"bigint\""},
		{"boolean", "\"boolean\""},
		{"symbol", "\"symbol\""},
		{"undefined", "\"undefined\""},
		{"object", "\"object\""},
		{"function", "\"function\""},
		{"hostObject", "\"wat\""},
	})
	if err != nil {
		return nil, err
	}
	parsedAssertions, err := parseNarrowingFixtures([]NarrowingFixture{
		{"false", "false"},
		{"truthy", "x"},
		{"and", "x && x"},
		{"or", "x || y"},
		{"paren", "(x)"},
	})
	if err != nil {
		return nil, err
	}
	parsedReferences, err := parseNarrowingFixtures([]NarrowingFixture{
		{"identifier", "obj"},
		{"parenthesized", "(obj)"},
		{"property", "obj.prop"},
		{"optional", "obj?.prop"},
		{"optionalNested", "obj?.prop?.deep"},
		{"optionalMixed", "obj.prop?.deep"},
		{"optionalCall", "obj?.prop()"},
		{"other", "other"},
	})
	if err != nil {
		return nil, err
	}
	operators := []narrowingOperatorCase{
		{"eqEq", ast.KindEqualsEqualsToken},
		{"notEq", ast.KindExclamationEqualsToken},
		{"strictEq", ast.KindEqualsEqualsEqualsToken},
		{"strictNotEq", ast.KindExclamationEqualsEqualsToken},
	}
	factCases := []narrowingFactCase{
		{"truthy", TypeFactsTruthy},
		{"falsy", TypeFactsFalsy},
		{"neUndefined", TypeFactsNEUndefined},
		{"neNull", TypeFactsNENull},
		{"neUndefinedOrNull", TypeFactsNEUndefinedOrNull},
		{"eqUndefinedOrNull", TypeFactsEQUndefinedOrNull},
		{"eqNull", TypeFactsEQNull},
		{"eqUndefined", TypeFactsEQUndefined},
		{"typeofEqString", TypeFactsTypeofEQString},
		{"typeofNeString", TypeFactsTypeofNEString},
		{"typeofEqObject", TypeFactsTypeofEQObject},
		{"typeofNeObject", TypeFactsTypeofNEObject},
		{"typeofEqHostObject", TypeFactsTypeofEQHostObject},
		{"typeofEqFunction", TypeFactsTypeofEQFunction},
	}
	lines := make([]string, 0, 20000)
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
		c := &Checker{strictNullChecks: mode.strict, exactOptionalPropertyTypes: false}
		initializeNarrowingOracle(c)
		scene := narrowingScene(c)
		symbols := make(map[string]*ast.Symbol)
		conditions := make([]narrowingBoundFixture, 0, len(parsedConditions))
		for _, fixture := range parsedConditions {
			conditions = append(conditions, bindNarrowingFixture(c, fixture, symbols))
		}
		assertions := make([]narrowingBoundFixture, 0, len(parsedAssertions))
		for _, fixture := range parsedAssertions {
			assertions = append(assertions, bindNarrowingFixture(c, fixture, symbols))
		}
		references := make([]narrowingBoundFixture, 0, len(parsedReferences))
		for _, fixture := range parsedReferences {
			references = append(references, bindNarrowingFixture(c, fixture, symbols))
		}
		var truthyCondition narrowingBoundFixture
		for _, condition := range conditions {
			if condition.key == "truthy" {
				truthyCondition = condition
			}
		}

		for _, entry := range scene {
			emit(fmt.Sprintf("scene.%s.%s", mode.name, entry.name), describeNarrowingType(entry.type_))
		}
		for _, entry := range scene {
			for _, fact := range factCases {
				if narrowingUnsupportedAdjusted(mode.strict, entry.name, fact.name) {
					continue
				}
				emit(
					fmt.Sprintf("adjusted.%s.%s.%s", mode.name, entry.name, fact.name),
					describeNarrowingType(c.getAdjustedTypeWithFacts(entry.type_, fact.facts)),
				)
			}
		}
		for _, entry := range scene {
			for _, assumeTrue := range []bool{true, false} {
				if narrowingUnsupportedTruthiness(mode.strict, entry.name, assumeTrue) {
					continue
				}
				f := &FlowState{reference: truthyCondition.refs["x"], declaredType: entry.type_}
				emit(
					fmt.Sprintf("truthy.%s.%s.%s", mode.name, entry.name, narrowingBool(assumeTrue)),
					describeNarrowingType(c.narrowTypeByTruthiness(f, entry.type_, truthyCondition.root, assumeTrue)),
				)
			}
		}
		for _, entry := range scene {
			for _, value := range parsedValues {
				for _, operator := range operators {
					for _, assumeTrue := range []bool{true, false} {
						if narrowingUnsupportedEquality(mode.strict, entry.name, value.key) {
							continue
						}
						emit(
							fmt.Sprintf("equality.%s.%s.%s.%s.%s", mode.name, entry.name, value.key, operator.name, narrowingBool(assumeTrue)),
							describeNarrowingType(c.narrowTypeByEquality(entry.type_, operator.kind, value.root, assumeTrue)),
						)
					}
				}
			}
		}
		for _, entry := range scene {
			for _, literal := range parsedLiterals {
				for _, assumeTrue := range []bool{true, false} {
					if narrowingUnsupportedLiteral(mode.strict, entry.name, literal.key, assumeTrue) {
						continue
					}
					emit(
						fmt.Sprintf("literal.%s.%s.%s.%s", mode.name, entry.name, literal.key, narrowingBool(assumeTrue)),
						describeNarrowingType(c.narrowTypeByLiteralExpression(entry.type_, literal.root, assumeTrue)),
					)
				}
			}
		}
		for _, entry := range scene {
			for _, condition := range conditions {
				for _, assumeTrue := range []bool{true, false} {
					if narrowingUnsupportedCondition(mode.strict, entry.name, condition.key, assumeTrue) {
						continue
					}
					f := &FlowState{reference: condition.refs["x"], declaredType: entry.type_}
					emit(
						fmt.Sprintf("condition.%s.%s.%s.%s", mode.name, entry.name, condition.key, narrowingBool(assumeTrue)),
						describeNarrowingType(c.narrowType(f, entry.type_, condition.root, assumeTrue)),
					)
				}
			}
		}
		for _, entry := range scene {
			if mode.strict && (entry.name == "any" || entry.name == "unknown") {
				continue
			}
			for _, assertion := range assertions {
				assertionReference := assertion.refs["x"]
				if assertionReference == nil {
					assertionReference = truthyCondition.refs["x"]
				}
				f := &FlowState{reference: assertionReference, declaredType: entry.type_}
				emit(
					fmt.Sprintf("assertion.%s.%s.%s", mode.name, entry.name, assertion.key),
					describeNarrowingType(c.narrowTypeByAssertion(f, entry.type_, assertion.root)),
				)
			}
		}
		for _, entry := range scene {
			if mode.strict && (entry.name == "any" || entry.name == "unknown") {
				continue
			}
			for _, value := range parsedValues {
				for _, operator := range operators {
					for _, assumeTrue := range []bool{true, false} {
						f := &FlowState{reference: value.root, declaredType: entry.type_}
						emit(
							fmt.Sprintf("optional.%s.%s.%s.%s.%s", mode.name, entry.name, value.key, operator.name, narrowingBool(assumeTrue)),
							describeNarrowingType(c.narrowTypeByOptionalChainContainment(f, entry.type_, operator.kind, value.root, assumeTrue)),
						)
					}
				}
			}
		}

		var objReference *ast.Node
		var otherReference *ast.Node
		for _, reference := range references {
			if reference.key == "identifier" {
				objReference = reference.refs["obj"]
			}
			if reference.key == "other" {
				otherReference = reference.refs["other"]
			}
		}
		for _, reference := range references {
			emit(
				fmt.Sprintf("reference.optional.%s.%s.obj", mode.name, reference.key),
				narrowingBool(c.optionalChainContainsReference(reference.root, objReference)),
			)
			emit(
				fmt.Sprintf("reference.optional.%s.%s.other", mode.name, reference.key),
				narrowingBool(c.optionalChainContainsReference(reference.root, otherReference)),
			)
			emit(
				fmt.Sprintf("reference.match.%s.%s.obj", mode.name, reference.key),
				narrowingBool(c.isMatchingReference(objReference, reference.root)),
			)
			emit(
				fmt.Sprintf("reference.match.%s.%s.other", mode.name, reference.key),
				narrowingBool(c.isMatchingReference(otherReference, reference.root)),
			)
		}
		emit(fmt.Sprintf("count.%s", mode.name), c.TypeCount)
	}
	return lines, nil
}
