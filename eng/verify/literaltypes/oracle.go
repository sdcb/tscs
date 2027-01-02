// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: temporary checker-package overlay used by the TypeScriptCS
// literal-expression verifier to invoke the locked Go parser and checker directly.

package checker

import (
	"encoding/base64"
	"encoding/hex"
	"fmt"
	"math"
	"strings"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/binder"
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

// RegexDiagnosticCase describes one isolated regular-expression scanner case.
type RegexDiagnosticCase struct {
	Name   string `json:"name"`
	Source string `json:"source"`
	Target int    `json:"target"`
}

type literalOracleProgram struct {
	Program
}

func (p *literalOracleProgram) Options() *core.CompilerOptions {
	return &core.CompilerOptions{}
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
	c.templateLiteralTypes = make(map[CacheHashKey]*Type)
	c.templateConstraintType = c.getUnionType([]*Type{
		c.stringType,
		c.numberType,
		c.booleanType,
		c.bigintType,
		c.nullType,
		c.undefinedType,
	})
	c.getGlobalPromiseType = func() *Type { return nil }
	c.getGlobalPromiseTypeChecked = func() *Type { return nil }
	c.getGlobalNonNullableTypeAliasOrNil = func() *ast.Symbol { return nil }
	c.evaluate = evaluator.NewEvaluator(c.evaluateEntity, ast.OEKParentheses)
	c.compareTypesAssignable = c.compareTypesAssignableWorker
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
	case typeKindObject:
		shape = "object"
	}
	return fmt.Sprintf("kind=%d;flags=%d;objectFlags=%d;id=%d;shape=%s", t.kind, uint32(t.flags), uint32(t.objectFlags), t.id, shape)
}

type literalSceneEntry struct {
	name  string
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

type unknownLikeCorpusNode struct {
	name     string
	typeNode *ast.Node
}

func parseUnknownLikeCorpus(source string) ([]unknownLikeCorpusNode, error) {
	logicalFileName := "/oracle/unknownlikes.ts"
	fileName := tspath.RootedFilePathFromNormalized(logicalFileName)
	parseOptions := ast.SourceFileParseOptions{
		FileName: fileName,
		PathKey:  tspath.CaseSensitive.PathKey(fileName.AsPath()),
	}
	sourceFile := parser.ParseSourceFile(parseOptions, source, core.ScriptKindTS)
	if diagnostics := sourceFile.Diagnostics(); len(diagnostics) != 0 {
		return nil, fmt.Errorf("unknown-like corpus has %d parse diagnostic(s)", len(diagnostics))
	}
	if sourceFile.Statements == nil {
		return nil, fmt.Errorf("unknown-like corpus has no statement list")
	}
	names := []string{
		"empty",
		"reordered",
		"extra",
		"duplicate",
		"nullable",
		"missingNull",
		"emptyTypeOnly",
	}
	statements := sourceFile.Statements.Nodes
	if len(statements) != len(names) {
		return nil, fmt.Errorf("unknown-like corpus expected %d statements, got %d", len(names), len(statements))
	}
	result := make([]unknownLikeCorpusNode, len(names))
	for index, name := range names {
		statement := statements[index]
		if statement.Kind != ast.KindVariableStatement {
			return nil, fmt.Errorf("unknown-like corpus statement %d is not a variable statement", index)
		}
		declarationList := statement.AsVariableStatement().DeclarationList.AsVariableDeclarationList()
		if declarationList.Declarations == nil || len(declarationList.Declarations.Nodes) != 1 {
			return nil, fmt.Errorf("unknown-like corpus statement %d must have one declaration", index)
		}
		declaration := declarationList.Declarations.Nodes[0].AsVariableDeclaration()
		if declaration.Type == nil {
			return nil, fmt.Errorf("unknown-like corpus declaration %s has no type annotation", name)
		}
		result[index] = unknownLikeCorpusNode{name: name, typeNode: declaration.Type}
	}
	return result, nil
}

func initializeUnknownLikeOracle(c *Checker) {
	c.emptyTypeLiteralType = c.newAnonymousType(
		c.newSymbol(ast.SymbolFlagsTypeLiteral, ast.InternalSymbolNameType),
		nil,
		nil,
		nil,
		nil,
	)
	c.globalObjectType = c.anyType
	c.globalStringType = c.anyType
	c.globalNumberType = c.anyType
	c.globalBooleanType = c.anyType
	c.getGlobalESSymbolType = func() *Type { return c.anyType }
	c.getGlobalBigIntType = func() *Type { return c.anyType }
	c.emptyObjectType = c.anyType
	c.anyFunctionType = c.newAnonymousType(nil, nil, nil, nil, nil)
	c.anyFunctionType.objectFlags |= ObjectFlagsNonInferrableType
}

func makeUnknownLikeObject(
	c *Checker,
	factory *ast.NodeFactory,
	name string,
	propertyType *Type,
) *Type {
	symbol := ast.NewSymbol()
	symbol.SetFlags(ast.SymbolFlagsTypeLiteral)
	symbol.SetName("unknownLike:" + name)
	members := ast.NewSymbolTable()
	declarations := make([]*ast.Node, 0, 1)
	if propertyType != nil {
		declaration := factory.NewPropertySignatureDeclaration(
			nil,
			factory.NewIdentifier("x"),
			nil,
			nil,
			nil,
		)
		declarations = append(declarations, declaration)
		property := ast.NewSymbol()
		property.SetFlags(ast.SymbolFlagsProperty)
		property.SetName("x")
		property.SetDeclarations([]*ast.Node{declaration})
		property.SetValueDeclaration(declaration)
		c.valueSymbolLinks.Get(property).resolvedType = propertyType
		members.Set("x", property)
	}

	typeLiteral := factory.NewTypeLiteralNode(factory.NewNodeList(declarations))
	for _, declaration := range declarations {
		declaration.Parent = typeLiteral
	}
	symbol.SetMembers(members, &c.symbolExtraArena)
	symbol.SetDeclarations([]*ast.Node{typeLiteral})
	symbol.SetValueDeclaration(typeLiteral)
	return c.newObjectType(ObjectFlagsAnonymous, symbol)
}

func runUnknownLikeOracle(source string) ([]string, error) {
	corpusNodes, err := parseUnknownLikeCorpus(source)
	if err != nil {
		return nil, err
	}

	lines := make([]string, 0, 900)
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
		initializeUnknownLikeOracle(checker)
		factory := ast.NewNodeFactory(ast.NodeFactoryHooks{})

		emptyTypeLiteral := checker.emptyTypeLiteralType
		typedEmptyUnresolved := makeUnknownLikeObject(checker, factory, "typedEmptyUnresolved", nil)
		nonEmptyProperty := makeUnknownLikeObject(checker, factory, "nonEmptyProperty", checker.stringType)
		nonEmptyPropertyResolved := makeUnknownLikeObject(
			checker, factory, "nonEmptyPropertyResolved", checker.stringType)
		checker.resolveStructuredTypeMembers(nonEmptyPropertyResolved)
		nonEmptyPropertyClone := makeUnknownLikeObject(
			checker, factory, "nonEmptyPropertyClone", checker.stringType)
		checker.resolveStructuredTypeMembers(nonEmptyPropertyClone)
		nonEmptyNumberProperty := makeUnknownLikeObject(
			checker, factory, "nonEmptyNumberProperty", checker.numberType)
		checker.resolveStructuredTypeMembers(nonEmptyNumberProperty)
		emptyAnonymous := checker.newAnonymousType(nil, nil, nil, nil, nil)
		lazyAnonymous := checker.newObjectType(ObjectFlagsAnonymous, nil)
		nonTypeLiteralEmpty := checker.newAnonymousType(
			checker.newSymbol(ast.SymbolFlagsNone, "nonTypeLiteral"), nil, nil, nil, nil)
		callSignature := checker.newSignature(
			SignatureFlagsNone,
			nil,
			nil,
			nil,
			[]*ast.Symbol{},
			checker.voidType,
			nil,
			0,
		)
		callSignatureOnly := checker.newAnonymousType(
			nil, nil, []*Signature{callSignature}, nil, nil)
		indexInfo := NewIndexInfo(checker.stringType, checker.numberType, false, nil)
		indexSignatureOnly := checker.newAnonymousType(
			nil, nil, nil, nil, []*IndexInfo{indexInfo})
		anyFunction := checker.anyFunctionType
		cacheObject := makeUnknownLikeObject(checker, factory, "cacheObject", checker.stringType)
		stringOrNumber := checker.getUnionType([]*Type{checker.stringType, checker.numberType})

		rawUnknownLike := checker.newUnionType(ObjectFlagsNone, []*Type{
			checker.undefinedType, checker.nullType, emptyAnonymous,
		})
		rawWrongOrder := checker.newUnionType(ObjectFlagsNone, []*Type{
			checker.nullType, checker.undefinedType, emptyAnonymous,
		})
		rawMissingNull := checker.newUnionType(ObjectFlagsNone, []*Type{
			checker.undefinedType, checker.stringType, emptyAnonymous,
		})
		rawObjectFirst := checker.newUnionType(ObjectFlagsNone, []*Type{
			emptyAnonymous, checker.undefinedType, checker.nullType,
		})

		unknownLike := checker.getUnionType([]*Type{
			checker.undefinedType, checker.nullType, emptyAnonymous,
		})
		unknownLikeReordered := checker.getUnionType([]*Type{
			emptyAnonymous, checker.nullType, checker.undefinedType,
		})
		unknownLikeExtra := checker.getUnionType([]*Type{
			checker.undefinedType,
			checker.nullType,
			checker.stringType,
			emptyAnonymous,
		})
		unknownLikeTypedEmpty := checker.getUnionType([]*Type{
			checker.undefinedType, checker.nullType, typedEmptyUnresolved,
		})
		unknownLikeProperty := checker.getUnionType([]*Type{
			checker.undefinedType, checker.nullType, nonEmptyProperty,
		})
		unknownLikeResolvedProperty := checker.getUnionType([]*Type{
			checker.undefinedType, checker.nullType, nonEmptyPropertyResolved,
		})
		unknownLikeCallSignature := checker.getUnionType([]*Type{
			checker.undefinedType, checker.nullType, callSignatureOnly,
		})
		unknownLikeIndexSignature := checker.getUnionType([]*Type{
			checker.undefinedType, checker.nullType, indexSignatureOnly,
		})
		unknownLikeAnyFunction := checker.getUnionType([]*Type{
			checker.undefinedType, checker.nullType, anyFunction,
		})
		unknownLikeLazy := checker.getUnionType([]*Type{
			checker.undefinedType, checker.nullType, lazyAnonymous,
		})
		unknownLikeNonTypeLiteralEmpty := checker.getUnionType([]*Type{
			checker.undefinedType, checker.nullType, nonTypeLiteralEmpty,
		})
		cacheUnion := checker.getUnionType([]*Type{
			checker.undefinedType, checker.nullType, cacheObject,
		})

		corpusTypes := make([]*Type, len(corpusNodes))
		for index, node := range corpusNodes {
			corpusTypes[index] = checker.getTypeFromTypeNode(node.typeNode)
		}

		type sceneEntry struct {
			name  string
			type_ *Type
		}
		scene := []sceneEntry{
			{"any", checker.anyType},
			{"unknown", checker.unknownType},
			{"undefined", checker.undefinedType},
			{"null", checker.nullType},
			{"string", checker.stringType},
			{"number", checker.numberType},
			{"boolean", checker.booleanType},
			{"emptyTypeLiteral", emptyTypeLiteral},
			{"typedEmptyUnresolved", typedEmptyUnresolved},
			{"nonEmptyProperty", nonEmptyProperty},
			{"nonEmptyPropertyResolved", nonEmptyPropertyResolved},
			{"nonEmptyPropertyClone", nonEmptyPropertyClone},
			{"nonEmptyNumberProperty", nonEmptyNumberProperty},
			{"emptyAnonymous", emptyAnonymous},
			{"lazyAnonymous", lazyAnonymous},
			{"nonTypeLiteralEmpty", nonTypeLiteralEmpty},
			{"callSignatureOnly", callSignatureOnly},
			{"indexSignatureOnly", indexSignatureOnly},
			{"anyFunction", anyFunction},
			{"cacheObject", cacheObject},
			{"stringOrNumber", stringOrNumber},
			{"rawUnknownLike", rawUnknownLike},
			{"rawWrongOrder", rawWrongOrder},
			{"rawMissingNull", rawMissingNull},
			{"rawObjectFirst", rawObjectFirst},
			{"unknownLike", unknownLike},
			{"unknownLikeReordered", unknownLikeReordered},
			{"unknownLikeExtra", unknownLikeExtra},
			{"unknownLikeTypedEmpty", unknownLikeTypedEmpty},
			{"unknownLikeProperty", unknownLikeProperty},
			{"unknownLikeResolvedProperty", unknownLikeResolvedProperty},
			{"unknownLikeCallSignature", unknownLikeCallSignature},
			{"unknownLikeIndexSignature", unknownLikeIndexSignature},
			{"unknownLikeAnyFunction", unknownLikeAnyFunction},
			{"unknownLikeLazy", unknownLikeLazy},
			{"unknownLikeNonTypeLiteralEmpty", unknownLikeNonTypeLiteralEmpty},
			{"cacheUnion", cacheUnion},
			{"corpus.empty", corpusTypes[0]},
			{"corpus.reordered", corpusTypes[1]},
			{"corpus.extra", corpusTypes[2]},
			{"corpus.duplicate", corpusTypes[3]},
			{"corpus.nullable", corpusTypes[4]},
			{"corpus.missingNull", corpusTypes[5]},
			{"corpus.emptyTypeOnly", corpusTypes[6]},
		}
		byName := make(map[string]*Type, len(scene))
		for _, entry := range scene {
			byName[entry.name] = entry.type_
			emit("unknownLike."+mode.name+".type."+entry.name, literalDescribeType(entry.type_))
		}

		emptyCandidates := []string{
			"emptyTypeLiteral",
			"typedEmptyUnresolved",
			"nonEmptyProperty",
			"nonEmptyPropertyResolved",
			"nonEmptyPropertyClone",
			"nonEmptyNumberProperty",
			"emptyAnonymous",
			"lazyAnonymous",
			"nonTypeLiteralEmpty",
			"callSignatureOnly",
			"indexSignatureOnly",
			"cacheObject",
		}
		for _, name := range emptyCandidates {
			emit(
				"unknownLike."+mode.name+".empty."+name,
				literalBool(checker.IsEmptyAnonymousObjectType(byName[name])),
			)
		}

		nonUnionNames := []string{
			"any",
			"unknown",
			"undefined",
			"null",
			"string",
			"number",
			"boolean",
			"emptyTypeLiteral",
			"typedEmptyUnresolved",
			"nonEmptyProperty",
			"nonEmptyPropertyResolved",
			"nonEmptyPropertyClone",
			"nonEmptyNumberProperty",
			"emptyAnonymous",
			"lazyAnonymous",
			"nonTypeLiteralEmpty",
			"callSignatureOnly",
			"indexSignatureOnly",
			"anyFunction",
			"cacheObject",
			"stringOrNumber",
		}
		for _, name := range nonUnionNames {
			type_ := byName[name]
			prefix := "unknownLike." + mode.name + ".nonunion." + name
			emit(prefix+".result", literalBool(checker.isUnknownLikeUnionType(type_)))
			emit(prefix+".flags", uint32(type_.objectFlags))
		}

		for index, node := range corpusNodes {
			type_ := corpusTypes[index]
			prefix := "unknownLike." + mode.name + ".corpus." + node.name
			emit(prefix+".result", literalBool(checker.isUnknownLikeUnionType(type_)))
			emit(prefix+".flags", uint32(type_.objectFlags))
		}
		emit(
			"unknownLike."+mode.name+".corpus.reorderedSameAsEmpty",
			literalBool(corpusTypes[0] == corpusTypes[1]),
		)
		emit(
			"unknownLike."+mode.name+".corpus.duplicateSameAsEmpty",
			literalBool(corpusTypes[0] == corpusTypes[3]),
		)

		unionNames := []string{
			"rawUnknownLike",
			"rawWrongOrder",
			"rawMissingNull",
			"rawObjectFirst",
			"unknownLike",
			"unknownLikeReordered",
			"unknownLikeExtra",
			"unknownLikeTypedEmpty",
			"unknownLikeProperty",
			"unknownLikeResolvedProperty",
			"unknownLikeCallSignature",
			"unknownLikeIndexSignature",
			"unknownLikeAnyFunction",
			"unknownLikeLazy",
			"unknownLikeNonTypeLiteralEmpty",
			"cacheUnion",
		}
		for _, name := range unionNames {
			type_ := byName[name]
			prefix := "unknownLike." + mode.name + ".union." + name
			emit(prefix+".first", literalBool(checker.isUnknownLikeUnionType(type_)))
			emit(prefix+".firstFlags", uint32(type_.objectFlags))
			beforeSecond := checker.TypeCount
			emit(prefix+".second", literalBool(checker.isUnknownLikeUnionType(type_)))
			emit(prefix+".secondFlags", uint32(type_.objectFlags))
			emit(prefix+".secondTypeDelta", checker.TypeCount-beforeSecond)
		}

		if mode.strict {
			assignSources := []sceneEntry{
				{"any", checker.anyType},
				{"unknown", checker.unknownType},
				{"undefined", checker.undefinedType},
				{"null", checker.nullType},
				{"string", checker.stringType},
				{"number", checker.numberType},
				{"boolean", checker.booleanType},
				{"emptyTypeLiteral", emptyTypeLiteral},
				{"emptyAnonymous", emptyAnonymous},
				{"typedEmptyUnresolved", typedEmptyUnresolved},
				{"nonEmptyProperty", nonEmptyProperty},
				{"callSignatureOnly", callSignatureOnly},
				{"indexSignatureOnly", indexSignatureOnly},
				{"anyFunction", anyFunction},
				{"lazyAnonymous", lazyAnonymous},
				{"stringOrNumber", stringOrNumber},
			}
			assignTargets := []sceneEntry{
				{"unknownLike", unknownLike},
				{"unknownLikeExtra", unknownLikeExtra},
				{"unknownLikeTypedEmpty", unknownLikeTypedEmpty},
				{"unknownLikeNonTypeLiteralEmpty", unknownLikeNonTypeLiteralEmpty},
				{"corpus.empty", corpusTypes[0]},
				{"corpus.extra", corpusTypes[2]},
			}
			for _, target := range assignTargets {
				for _, source := range assignSources {
					emit(
						"unknownLike.strict.assign."+target.name+"."+source.name,
						literalBool(checker.isTypeAssignableTo(source.type_, target.type_)),
					)
				}
			}

			objectNames := []string{
				"emptyTypeLiteral",
				"emptyAnonymous",
				"typedEmptyUnresolved",
				"nonEmptyProperty",
				"nonEmptyPropertyResolved",
				"nonEmptyPropertyClone",
				"nonEmptyNumberProperty",
			}
			for _, sourceName := range objectNames {
				for _, targetName := range objectNames {
					emit(
						"unknownLike.strict.object."+sourceName+"."+targetName,
						literalBool(checker.isTypeAssignableTo(
							byName[sourceName],
							byName[targetName],
						)),
					)
				}
			}
		}

		typedEmptySymbol := typedEmptyUnresolved.symbol
		lateProperty := checker.newSymbol(ast.SymbolFlagsProperty, "late")
		typedEmptyMembers := typedEmptySymbol.Members()
		typedEmptyMembers.Set("late", lateProperty)
		emit(
			"unknownLike."+mode.name+".cache.typedEmptyMembers",
			typedEmptyMembers.Len(),
		)
		emit(
			"unknownLike."+mode.name+".cache.typedEmptyResult",
			literalBool(checker.isUnknownLikeUnionType(unknownLikeTypedEmpty)),
		)
		emit(
			"unknownLike."+mode.name+".cache.typedEmptyFlags",
			uint32(unknownLikeTypedEmpty.objectFlags),
		)

		checker.resolveStructuredTypeMembers(nonEmptyProperty)
		emit(
			"unknownLike."+mode.name+".cache.propertyResult",
			literalBool(checker.isUnknownLikeUnionType(unknownLikeProperty)),
		)
		emit(
			"unknownLike."+mode.name+".cache.propertyFlags",
			uint32(unknownLikeProperty.objectFlags),
		)

		cacheSymbol := cacheObject.symbol
		cacheMembers := cacheSymbol.Members()
		cacheMembers.Delete("x")
		emit(
			"unknownLike."+mode.name+".cache.cacheMembers",
			cacheMembers.Len(),
		)
		emit(
			"unknownLike."+mode.name+".cache.cacheResult",
			literalBool(checker.isUnknownLikeUnionType(cacheUnion)),
		)
		emit(
			"unknownLike."+mode.name+".cache.cacheFlags",
			uint32(cacheUnion.objectFlags),
		)

		emit("unknownLike."+mode.name+".typeCount", checker.TypeCount)
	}

	return lines, nil
}

// RunLiteralTypesOracle evaluates expression, template, regular-expression, and
// primitive-check observations against the locked upstream parser and checker.
func RunLiteralTypesOracle(
	source,
	contextSource,
	diagnosticSource,
	templateContextSource,
	templateEntitySource,
	regexSource string,
	regexDiagnosticCases []RegexDiagnosticCase,
	boundarySource string,
	unknownLikeSource string,
) ([]string, error) {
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
			emit(fmt.Sprintf("expr.%s.%02d.typeCount", mode.name, index), checker.TypeCount)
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
		symbolConstraint := checker.newTypeParameter(nil)
		symbolConstraint.AsTypeParameter().constraint = checker.esSymbolType
		stringConstraint := checker.newTypeParameter(nil)
		stringConstraint.AsTypeParameter().constraint = checker.stringType
		emit("primitive."+mode.name+".constraint.symbol.esSymbolLike", literalBool(checker.maybeTypeOfKindConsideringBaseConstraint(symbolConstraint, TypeFlagsESSymbolLike)))
		emit("primitive."+mode.name+".constraint.symbol.stringLike", literalBool(checker.maybeTypeOfKindConsideringBaseConstraint(symbolConstraint, TypeFlagsStringLike)))
		emit("primitive."+mode.name+".constraint.string.esSymbolLike", literalBool(checker.maybeTypeOfKindConsideringBaseConstraint(stringConstraint, TypeFlagsESSymbolLike)))
		emit("primitive."+mode.name+".constraint.string.stringLike", literalBool(checker.maybeTypeOfKindConsideringBaseConstraint(stringConstraint, TypeFlagsStringLike)))
	}
	unknownLikeLines, err := runUnknownLikeOracle(unknownLikeSource)
	if err != nil {
		return nil, err
	}
	lines = append(lines, unknownLikeLines...)

	contextLines, err := runLiteralContextOracle(contextSource)
	if err != nil {
		return nil, err
	}
	lines = append(lines, contextLines...)
	for _, mode := range modes {
		diagnosticLines, err := runLiteralDiagnosticsOracle(diagnosticSource, mode.strict)
		if err != nil {
			return nil, err
		}
		lines = append(lines, diagnosticLines...)
	}
	templateContextLines, err := runLiteralTemplateContextOracle(templateContextSource)
	if err != nil {
		return nil, err
	}
	lines = append(lines, templateContextLines...)
	templateEntityLines, err := runLiteralTemplateEntityOracle(templateEntitySource)
	if err != nil {
		return nil, err
	}
	lines = append(lines, templateEntityLines...)
	regexLines, err := runLiteralRegexOracle(regexSource, regexDiagnosticCases)
	if err != nil {
		return nil, err
	}
	lines = append(lines, regexLines...)
	for _, mode := range modes {
		boundaryLines, err := runLiteralBoundaryOracle(boundarySource, mode.strict)
		if err != nil {
			return nil, err
		}
		lines = append(lines, boundaryLines...)
	}

	return lines, nil
}

func runLiteralContextOracle(source string) ([]string, error) {
	logicalFileName := "/oracle/context.ts"
	fileName := tspath.RootedFilePathFromNormalized(logicalFileName)
	parseOptions := ast.SourceFileParseOptions{
		FileName: fileName,
		PathKey:  tspath.CaseSensitive.PathKey(fileName.AsPath()),
	}
	sourceFile := parser.ParseSourceFile(parseOptions, source, core.ScriptKindTS)
	if diagnostics := sourceFile.Diagnostics(); len(diagnostics) != 0 {
		return nil, fmt.Errorf("context oracle source has %d parse diagnostic(s)", len(diagnostics))
	}
	if sourceFile.Statements == nil {
		return nil, fmt.Errorf("context oracle source has no statement list")
	}
	statements := sourceFile.Statements.Nodes
	if len(statements) != 21 {
		return nil, fmt.Errorf("context oracle expected 21 statements, got %d", len(statements))
	}
	lines := make([]string, 0, 64)
	emit := func(key string, value any) {
		lines = append(lines, fmt.Sprintf("%s\t%v", key, value))
	}

	checker := &Checker{strictNullChecks: true, exactOptionalPropertyTypes: false}
	initializeLiteralOracle(checker)
	initializers := make([]*ast.Node, 0, 6)
	for index := 0; index < 6; index++ {
		variableStatement := statements[index].AsVariableStatement()
		declarationList := variableStatement.DeclarationList.AsVariableDeclarationList()
		if declarationList.Declarations == nil || len(declarationList.Declarations.Nodes) == 0 {
			return nil, fmt.Errorf("context variable %d has no declarations", index)
		}
		declaration := declarationList.Declarations.Nodes[0].AsVariableDeclaration()
		if declaration.Type == nil || declaration.Initializer == nil {
			return nil, fmt.Errorf("context variable %d lacks an annotation or initializer", index)
		}
		name := declaration.Name().AsIdentifier().Text
		annotation := checker.getTypeFromTypeNode(declaration.Type)
		direct := checker.checkExpression(declaration.Initializer)
		contextual := checker.checkExpressionWithContextualType(declaration.Initializer, annotation, nil, CheckModeNormal)
		emit("context."+name+".annotation", literalDescribeType(annotation))
		emit("context."+name+".direct", literalDescribeType(direct))
		emit("context."+name+".contextual", literalDescribeType(contextual))
		initializers = append(initializers, declaration.Initializer.AsNode())
	}

	ceTemplate := initializers[4].AsConditionalExpression().WhenTrue
	cfTemplate := initializers[5].AsBinaryExpression().Left
	if ceTemplate == nil || ceTemplate.Kind != ast.KindTemplateExpression ||
		cfTemplate == nil || cfTemplate.Kind != ast.KindTemplateExpression {
		return nil, fmt.Errorf("context propagation templates were not parsed")
	}
	ceContext := checker.getContextualType(ceTemplate, ContextFlagsNone)
	cfContext := checker.getContextualType(cfTemplate, ContextFlagsNone)
	if ceContext == nil || cfContext == nil {
		return nil, fmt.Errorf("context propagation template has no contextual type")
	}
	emit("context.ce.templateContext", literalDescribeType(ceContext))
	emit("context.ce.templateType", literalDescribeType(checker.checkExpression(ceTemplate)))
	emit("context.cf.templateContext", literalDescribeType(cfContext))
	emit("context.cf.templateType", literalDescribeType(checker.checkExpression(cfTemplate)))

	elementStatement := statements[6].AsExpressionStatement()
	elementArgument := elementStatement.Expression.AsElementAccessExpression().ArgumentExpression
	emit("context.template.elemental", literalDescribeType(checker.checkExpression(elementArgument)))
	constExpression := statements[7].AsExpressionStatement().Expression.AsAsExpression().Expression
	emit("context.template.constassert", literalDescribeType(checker.checkExpression(constExpression)))
	assignmentTemplate := statements[12].AsExpressionStatement().Expression.AsBinaryExpression().Right
	assignmentContext := checker.getContextualType(assignmentTemplate, ContextFlagsNone)
	if assignmentContext == nil {
		return nil, fmt.Errorf("assignment template has no contextual type")
	}
	emit("context.assignment.templateContext", literalDescribeType(assignmentContext))
	emit("context.assignment.templateType", literalDescribeType(checker.checkExpression(assignmentTemplate)))

	templateChecker := &Checker{strictNullChecks: true, exactOptionalPropertyTypes: false}
	initializeLiteralOracle(templateChecker)
	templateCases := []struct {
		name        string
		texts       []string
		placeholder *Type
	}{
		{"p", []string{"p", ""}, templateChecker.numberType},
		{"n", []string{"n", ""}, templateChecker.numberType},
		{"u", []string{"", ""}, templateChecker.numberType},
		{"v", []string{"v", ""}, templateChecker.stringType},
		{"s", []string{"s", ""}, templateChecker.numberType},
		{"empty", []string{"", ""}, templateChecker.numberType},
		{"w", []string{"w", ""}, templateChecker.numberType},
		{"b", []string{"b", ""}, templateChecker.numberType},
	}
	for offset, test := range templateCases {
		statementIndex := 13 + (offset - 4)
		if offset < 4 {
			statementIndex = 8 + offset
		}
		statement := statements[statementIndex].AsExpressionStatement()
		template := statement.Expression
		direct := templateChecker.checkExpression(template)
		contextualType := templateChecker.getTemplateLiteralType(test.texts, []*Type{test.placeholder})
		contextual := templateChecker.checkExpressionWithContextualType(template, contextualType, nil, CheckModeNormal)
		emit("context.template."+test.name+".direct", literalDescribeType(direct))
		emit("context.template."+test.name+".contextualType", literalDescribeType(contextualType))
		emit("context.template."+test.name+".contextual", literalDescribeType(contextual))
	}
	ciDeclaration := statements[17].AsVariableStatement().DeclarationList.AsVariableDeclarationList().Declarations.Nodes[0].AsVariableDeclaration()
	ciTemplate := ciDeclaration.Initializer.AsBinaryExpression().Left
	ciContext := checker.getContextualType(ciTemplate, ContextFlagsNone)
	if ciContext == nil {
		return nil, fmt.Errorf("ci template has no contextual type")
	}
	emit("context.ci.templateContext", literalDescribeType(ciContext))
	emit("context.ci.templateType", literalDescribeType(checker.checkExpression(ciTemplate)))
	cjDeclaration := statements[18].AsVariableStatement().DeclarationList.AsVariableDeclarationList().Declarations.Nodes[0].AsVariableDeclaration()
	cjDirect := checker.checkExpression(cjDeclaration.Initializer)
	cjContext := checker.getTypeFromTypeNode(cjDeclaration.Type)
	cjContextual := checker.checkExpressionWithContextualType(cjDeclaration.Initializer, cjContext, nil, CheckModeNormal)
	emit("context.cj.direct", literalDescribeType(cjDirect))
	emit("context.cj.contextual", literalDescribeType(cjContextual))
	mappedTemplateChecker := &Checker{strictNullChecks: true, exactOptionalPropertyTypes: false}
	initializeLiteralOracle(mappedTemplateChecker)
	mappedContext := mappedTemplateChecker.getTemplateLiteralType([]string{"w", ""}, []*Type{mappedTemplateChecker.numberType})
	emit("context.template.mappedTruthy", literalBool(mappedTemplateChecker.hasTypeFacts(mappedContext, TypeFactsTruthy)))
	emit("context.template.mappedFalsy", literalBool(mappedTemplateChecker.hasTypeFacts(mappedContext, TypeFactsFalsy)))
	mixedConditional := statements[19].AsExpressionStatement().Expression.AsNode()
	mixedLogical := statements[20].AsExpressionStatement().Expression.AsNode()
	mixedConditionalType := mappedTemplateChecker.checkExpressionWithContextualType(mixedConditional, mappedContext, nil, CheckModeNormal)
	mixedLogicalType := mappedTemplateChecker.checkExpressionWithContextualType(mixedLogical, mappedContext, nil, CheckModeNormal)
	emit("context.template.mixedConditionalType", literalDescribeType(mappedContext))
	emit("context.template.mixedConditional", literalDescribeType(mixedConditionalType))
	emit("context.template.mixedLogical", literalDescribeType(mixedLogicalType))
	emit("context.mappedTypeCount", mappedTemplateChecker.TypeCount)
	emit("context.typeCount", templateChecker.TypeCount)
	return lines, nil
}

func runLiteralDiagnosticsOracle(source string, strict bool) ([]string, error) {
	logicalFileName := "/oracle/diagnostics.ts"
	fileName := tspath.RootedFilePathFromNormalized(logicalFileName)
	parseOptions := ast.SourceFileParseOptions{
		FileName: fileName,
		PathKey:  tspath.CaseSensitive.PathKey(fileName.AsPath()),
	}
	sourceFile := parser.ParseSourceFile(parseOptions, source, core.ScriptKindTS)
	if diagnostics := sourceFile.Diagnostics(); len(diagnostics) != 0 {
		return nil, fmt.Errorf("diagnostics oracle source has %d parse diagnostic(s)", len(diagnostics))
	}
	if sourceFile.Statements == nil {
		return nil, fmt.Errorf("diagnostics oracle source has no statement list")
	}
	modeName := "loose"
	if strict {
		modeName = "strict"
	}
	lines := make([]string, 0, 64)
	checker := &Checker{strictNullChecks: strict, exactOptionalPropertyTypes: false}
	initializeLiteralOracle(checker)
	for _, statement := range sourceFile.Statements.Nodes {
		checker.checkExpression(statement.AsExpressionStatement().Expression.AsNode())
	}
	lines = appendLiteralDiagnosticLines(lines, "diagnostics."+modeName, checker.diagnostics.GetDiagnostics())
	lines = appendLiteralDiagnosticLines(lines, "suggestions."+modeName, checker.suggestionDiagnostics.GetDiagnostics())

	typeOnlyChecker := &Checker{strictNullChecks: strict, exactOptionalPropertyTypes: false}
	initializeLiteralOracle(typeOnlyChecker)
	for _, statement := range sourceFile.Statements.Nodes {
		typeOnlyChecker.getTypeOfExpression(statement.AsExpressionStatement().Expression.AsNode())
	}
	lines = appendLiteralDiagnosticLines(lines, "diagnostics."+modeName+".typeOnly", typeOnlyChecker.diagnostics.GetDiagnostics())
	lines = appendLiteralDiagnosticLines(lines, "suggestions."+modeName+".typeOnly", typeOnlyChecker.suggestionDiagnostics.GetDiagnostics())
	return lines, nil
}

func appendLiteralDiagnosticLines(lines []string, prefix string, diagnostics []*ast.Diagnostic) []string {
	lines = append(lines, fmt.Sprintf("%s.count\t%d", prefix, len(diagnostics)))
	for index, diagnostic := range diagnostics {
		lines = append(lines, fmt.Sprintf("%s.%02d\t%s", prefix, index, literalDescribeDiagnostic(diagnostic)))
	}
	return lines
}

func literalDescribeDiagnostic(diagnostic *ast.Diagnostic) string {
	var builder strings.Builder
	builder.WriteString(fmt.Sprintf(
		"%d:%d:%d:%d:%s:%d",
		diagnostic.Code(),
		diagnostic.Pos(),
		diagnostic.End(),
		int(diagnostic.Category()),
		base64.StdEncoding.EncodeToString([]byte(diagnostic.String())),
		len(diagnostic.RelatedInformation()),
	))
	for _, related := range diagnostic.RelatedInformation() {
		builder.WriteString(fmt.Sprintf(
			"|%d:%d:%d:%d:%s",
			related.Code(),
			related.Pos(),
			related.End(),
			int(related.Category()),
			base64.StdEncoding.EncodeToString([]byte(related.String())),
		))
	}
	return builder.String()
}

func collectTemplateExpressions(node *ast.Node, result *[]*ast.Node) {
	if node == nil {
		return
	}
	if node.Kind == ast.KindTemplateExpression {
		*result = append(*result, node)
	}
	node.ForEachChild(func(child *ast.Node) bool {
		collectTemplateExpressions(child, result)
		return false
	})
}

func collectRegularExpressionLiterals(node *ast.Node, result *[]*ast.Node) {
	if node == nil {
		return
	}
	if node.Kind == ast.KindRegularExpressionLiteral {
		*result = append(*result, node)
	}
	node.ForEachChild(func(child *ast.Node) bool {
		collectRegularExpressionLiterals(child, result)
		return false
	})
}

func runLiteralTemplateContextOracle(source string) ([]string, error) {
	logicalFileName := "/oracle/template-context.ts"
	fileName := tspath.RootedFilePathFromNormalized(logicalFileName)
	parseOptions := ast.SourceFileParseOptions{
		FileName: fileName,
		PathKey:  tspath.CaseSensitive.PathKey(fileName.AsPath()),
	}
	sourceFile := parser.ParseSourceFile(parseOptions, source, core.ScriptKindTS)
	if diagnostics := sourceFile.Diagnostics(); len(diagnostics) != 0 {
		return nil, fmt.Errorf("template-context oracle source has %d parse diagnostic(s)", len(diagnostics))
	}
	templates := make([]*ast.Node, 0, 16)
	collectTemplateExpressions(sourceFile.AsNode(), &templates)
	if len(templates) != 13 {
		return nil, fmt.Errorf("template-context oracle expected 13 templates, got %d", len(templates))
	}

	lines := make([]string, 0, 128)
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
		for index, template := range templates {
			emit(fmt.Sprintf("template.context.%s.%02d.const", mode.name, index), literalBool(checker.isConstContext(template)))
			emit(fmt.Sprintf("template.context.%s.%02d.literalContext", mode.name, index), literalBool(checker.isTemplateLiteralContext(template)))
			emit(fmt.Sprintf("template.context.%s.%02d.type", mode.name, index), literalDescribeType(checker.checkExpression(template)))
		}
		diagnosticsPrefix := "template.context." + mode.name + ".diagnostics"
		lines = appendLiteralDiagnosticLines(lines, diagnosticsPrefix, checker.diagnostics.GetDiagnostics())
		emit("template.context."+mode.name+".typeCount", checker.TypeCount)
	}
	contextualChecker := &Checker{strictNullChecks: true, exactOptionalPropertyTypes: false}
	initializeLiteralOracle(contextualChecker)
	tagTemplate := contextualChecker.getTemplateLiteralType([]string{"tag", ""}, []*Type{contextualChecker.numberType})
	tagOrNull := contextualChecker.getUnionType([]*Type{tagTemplate, contextualChecker.nullType})
	nullOrTag := contextualChecker.getUnionType([]*Type{contextualChecker.nullType, tagTemplate})
	contextualCases := []struct {
		name          string
		templateIndex int
		contextType   *Type
	}{
		{"template", 10, tagTemplate},
		{"union", 11, tagOrNull},
		{"reverseUnion", 12, nullOrTag},
	}
	for _, item := range contextualCases {
		result := contextualChecker.checkExpressionWithContextualType(templates[item.templateIndex], item.contextType, nil, CheckModeNormal)
		emit("template.contextual."+item.name+".contextualType", literalDescribeType(item.contextType))
		emit("template.contextual."+item.name+".result", literalDescribeType(result))
	}
	emit("template.contextual.typeCount", contextualChecker.TypeCount)
	return lines, nil
}

func runLiteralTemplateEntityOracle(source string) ([]string, error) {
	logicalFileName := "/oracle/template-entity.ts"
	fileName := tspath.RootedFilePathFromNormalized(logicalFileName)
	parseOptions := ast.SourceFileParseOptions{
		FileName: fileName,
		PathKey:  tspath.CaseSensitive.PathKey(fileName.AsPath()),
	}
	sourceFile := parser.ParseSourceFile(parseOptions, source, core.ScriptKindTS)
	if diagnostics := sourceFile.Diagnostics(); len(diagnostics) != 0 {
		return nil, fmt.Errorf("template-entity oracle source has %d parse diagnostic(s)", len(diagnostics))
	}
	binder.BindSourceFile(sourceFile)
	templates := make([]*ast.Node, 0, 1)
	collectTemplateExpressions(sourceFile.AsNode(), &templates)
	if len(templates) != 1 {
		return nil, fmt.Errorf("template-entity oracle expected one template, got %d", len(templates))
	}

	checker := &Checker{strictNullChecks: true, exactOptionalPropertyTypes: false}
	initializeLiteralOracle(checker)
	files := []*ast.SourceFile{sourceFile}
	checker.files = files
	checker.fileIndexMap = createFileIndexMap(files)
	checker.languageVersion = core.ScriptTargetESNext
	checker.moduleKind = core.ModuleKindESNext
	checker.compilerOptions = &core.CompilerOptions{}
	checker.program = &literalOracleProgram{}
	checker.globals = ast.NewSymbolTable()
	for symbol := range sourceFile.Locals.Values() {
		checker.mergeGlobalSymbol(symbol)
	}
	for _, name := range []string{"Infinity", "NaN"} {
		checker.globals.Set(name, checker.newSymbol(ast.SymbolFlagsBlockScopedVariable, name))
	}
	checker.resolveName = checker.createNameResolver().Resolve
	checker.resolveNameForSymbolSuggestion = checker.createNameResolverForSuggestion().Resolve

	typ := checker.checkExpression(templates[0])
	if typ.flags&TypeFlagsStringLiteral == 0 || getStringLiteralValue(typ) != "xKy6z3w" {
		return nil, fmt.Errorf("entity-backed template did not evaluate through shared checker evaluator: %s", literalDescribeType(typ))
	}
	lines := make([]string, 0, 8)
	emit := func(key string, value any) {
		lines = append(lines, fmt.Sprintf("%s\t%v", key, value))
	}
	emit("template.entity.type", literalDescribeType(typ))
	lines = appendLiteralDiagnosticLines(lines, "template.entity.diagnostics", checker.diagnostics.GetDiagnostics())
	return lines, nil
}

func runLiteralRegexOracle(source string, cases []RegexDiagnosticCase) ([]string, error) {
	parse := func(name, text string) *ast.SourceFile {
		logicalFileName := "/oracle/" + name + ".ts"
		fileName := tspath.RootedFilePathFromNormalized(logicalFileName)
		parseOptions := ast.SourceFileParseOptions{
			FileName: fileName,
			PathKey:  tspath.CaseSensitive.PathKey(fileName.AsPath()),
		}
		return parser.ParseSourceFile(parseOptions, text, core.ScriptKindTS)
	}

	validSource := parse("regex-valid", source)
	if diagnostics := validSource.Diagnostics(); len(diagnostics) != 0 {
		return nil, fmt.Errorf("regex oracle source has %d parse diagnostic(s)", len(diagnostics))
	}
	literals := make([]*ast.Node, 0, 16)
	collectRegularExpressionLiterals(validSource.AsNode(), &literals)
	if len(literals) != 11 {
		return nil, fmt.Errorf("regex oracle expected 11 literals, got %d", len(literals))
	}

	lines := make([]string, 0, 1024)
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
		checker.globalRegExpType = checker.booleanType
		for index, literal := range literals {
			first := checker.checkExpression(literal)
			second := checker.checkExpression(literal)
			emit(fmt.Sprintf("regex.valid.%s.%02d.first", mode.name, index), literalDescribeType(first))
			emit(fmt.Sprintf("regex.valid.%s.%02d.firstIdentity", mode.name, index), literalBool(first == checker.globalRegExpType))
			emit(fmt.Sprintf("regex.valid.%s.%02d.second", mode.name, index), literalDescribeType(second))
			emit(fmt.Sprintf("regex.valid.%s.%02d.secondIdentity", mode.name, index), literalBool(second == checker.globalRegExpType))
		}
		lines = appendLiteralDiagnosticLines(
			lines,
			"regex.valid."+mode.name+".diagnostics",
			checker.diagnostics.GetDiagnostics(),
		)
		emit("regex.valid."+mode.name+".typeCount", checker.TypeCount)
	}

	for _, item := range cases {
		sourceFile := parse("regex-case-"+item.Name, item.Source)
		caseLiterals := make([]*ast.Node, 0, 2)
		collectRegularExpressionLiterals(sourceFile.AsNode(), &caseLiterals)
		if len(caseLiterals) == 0 {
			return nil, fmt.Errorf("regex diagnostic case %q contained no regular-expression literal", item.Name)
		}

		prefix := "regex.case." + item.Name
		checker := &Checker{strictNullChecks: true, exactOptionalPropertyTypes: false}
		initializeLiteralOracle(checker)
		checker.languageVersion = core.ScriptTarget(item.Target)
		checker.globalRegExpType = checker.booleanType
		for index, literal := range caseLiterals {
			first := checker.checkExpression(literal)
			second := checker.checkExpression(literal)
			emit(fmt.Sprintf("%s.literal.%02d.first", prefix, index), literalDescribeType(first))
			emit(fmt.Sprintf("%s.literal.%02d.firstIdentity", prefix, index), literalBool(first == checker.globalRegExpType))
			emit(fmt.Sprintf("%s.literal.%02d.secondIdentity", prefix, index), literalBool(second == checker.globalRegExpType))
		}
		emit(prefix+".parseCount", len(sourceFile.Diagnostics()))
		lines = appendLiteralDiagnosticLines(lines, prefix+".diagnostics", checker.diagnostics.GetDiagnostics())
		emit(prefix+".typeCount", checker.TypeCount)
	}
	return lines, nil
}

func runLiteralBoundaryOracle(source string, strict bool) ([]string, error) {
	logicalFileName := "/oracle/boundary.ts"
	fileName := tspath.RootedFilePathFromNormalized(logicalFileName)
	parseOptions := ast.SourceFileParseOptions{
		FileName: fileName,
		PathKey:  tspath.CaseSensitive.PathKey(fileName.AsPath()),
	}
	sourceFile := parser.ParseSourceFile(parseOptions, source, core.ScriptKindTS)
	if diagnostics := sourceFile.Diagnostics(); len(diagnostics) != 0 {
		return nil, fmt.Errorf("boundary oracle source has %d parse diagnostic(s)", len(diagnostics))
	}
	if sourceFile.Statements == nil || len(sourceFile.Statements.Nodes) != 1 {
		return nil, fmt.Errorf("boundary oracle source must contain one statement")
	}
	statement := sourceFile.Statements.Nodes[0]
	if statement.Kind != ast.KindExpressionStatement {
		return nil, fmt.Errorf("boundary oracle statement is not an expression statement")
	}
	template := statement.AsExpressionStatement().Expression.AsElementAccessExpression().ArgumentExpression
	if template == nil || template.Kind != ast.KindTemplateExpression {
		return nil, fmt.Errorf("boundary element access argument is not a template expression")
	}
	checker := &Checker{strictNullChecks: strict, exactOptionalPropertyTypes: false}
	initializeLiteralOracle(checker)
	typ := checker.checkExpression(template)
	diagnostics := checker.diagnostics.GetDiagnostics()
	modeName := "loose"
	if strict {
		modeName = "strict"
	}
	lines := make([]string, 0, len(diagnostics)+2)
	lines = append(lines, fmt.Sprintf("boundary.%s.type\t%s", modeName, literalDescribeType(typ)))
	lines = append(lines, fmt.Sprintf("boundary.%s.diagnostics.count\t%d", modeName, len(diagnostics)))
	for index, diagnostic := range diagnostics {
		lines = append(lines, fmt.Sprintf(
			"boundary.%s.diagnostic.%02d\t%d:%d:%d:%d",
			modeName,
			index,
			diagnostic.Code(),
			diagnostic.Pos(),
			diagnostic.End(),
			int(diagnostic.Category()),
		))
	}
	return lines, nil
}
