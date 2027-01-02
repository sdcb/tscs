// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: temporary checker-package overlay used by the TypeScriptCS
// checker-relations verifier to invoke the locked Go relater directly.

package checker

import (
	"fmt"
	"math"
	"strings"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/jsnum"
)

func initializeRelationsOracle(c *Checker, exactOptional bool) {
	c.compareSymbols = c.compareSymbolsWorker
	c.couldContainTypeVariables = c.couldContainTypeVariablesWorker
	c.exactOptionalPropertyTypes = exactOptional
	c.stringLiteralTypes = make(map[string]*Type)
	c.numberLiteralTypes = make(map[jsnum.Number]*Type)
	c.bigintLiteralTypes = make(map[jsnum.PseudoBigInt]*Type)
	c.enumLiteralTypes = make(map[EnumLiteralKey]*Type)
	c.enumNaNLiteralTypes = make(map[*ast.Symbol]*Type)
	c.unionTypes = make(map[CacheHashKey]*Type)
	c.intersectionTypes = make(map[CacheHashKey]*Type)
	c.unionOfUnionTypes = make(map[UnionOfUnionKey]*Type)
	c.tupleTypes = make(map[CacheHashKey]*Type)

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
	if exactOptional {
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
	// Primitive intersections that fail constituent decomposition reach getApparentType.
	// The minimal oracle has no lib object types; an unowned any sentinel has no
	// properties or structural members and preserves the primitive-only false result.
	c.globalStringType = c.anyType
	c.globalNumberType = c.anyType
	c.globalBooleanType = c.anyType
	c.globalObjectType = c.anyType
	c.emptyObjectType = c.anyType
	c.getGlobalESSymbolType = func() *Type { return c.anyType }
	c.getGlobalBigIntType = func() *Type { return c.anyType }

	c.subtypeRelation = &Relation{}
	c.strictSubtypeRelation = &Relation{}
	c.assignableRelation = &Relation{}
	c.comparableRelation = &Relation{}
	c.identityRelation = &Relation{}
}

type checkerRelationSceneEntry struct {
	name  string
	type_ *Type
}

func checkerRelationsScene(c *Checker) []checkerRelationSceneEntry {
	negativeZero := jsnum.Number(math.Copysign(0, -1))
	stringHello := c.getStringLiteralType("hello")
	freshStringHello := c.getFreshTypeOfLiteralType(stringHello)
	stringOther := c.getStringLiteralType("world")
	numberOne := c.getNumberLiteralType(1)
	freshNumberOne := c.getFreshTypeOfLiteralType(numberOne)
	bigintOne := c.getBigIntLiteralType(jsnum.NewPseudoBigInt("1", false))
	freshBigIntOne := c.getFreshTypeOfLiteralType(bigintOne)
	uniqueSymbolA := c.newUniqueESSymbolType(nil, "symbolA")
	uniqueSymbolB := c.newUniqueESSymbolType(nil, "symbolB")
	enumStringLiteral := c.newLiteralType(TypeFlagsStringLiteral|TypeFlagsEnumLiteral, "enum", nil)

	unionStringNumber := c.getUnionType([]*Type{c.stringType, c.numberType})
	unionStringLiteralNumber := c.getUnionType([]*Type{stringHello, numberOne})
	unionLiteralAOrB := c.getUnionType([]*Type{stringHello, stringOther})
	unionNullUndefined := c.getUnionType([]*Type{c.nullType, c.undefinedType})
	unionNullUndefinedString := c.getUnionType([]*Type{c.nullType, c.undefinedType, c.stringType})
	unionStringBoolean := c.getUnionType([]*Type{c.stringType, c.booleanType})
	unionFreshWithPrimitive := c.getUnionType([]*Type{freshStringHello, c.stringType})
	unionLiteralWithStringNumber := c.getUnionType([]*Type{numberOne, unionStringNumber})
	unionAllLiterals := c.getUnionType([]*Type{freshStringHello, freshNumberOne, bigintOne, c.trueType})

	rawUnionStringNumber := c.newUnionType(ObjectFlagsNone, []*Type{c.stringType, c.numberType})
	rawUnionFreshLiterals := c.newUnionType(ObjectFlagsNone, []*Type{freshStringHello, freshNumberOne})
	rawUnionUndefinedNullString := c.newUnionType(ObjectFlagsNone, []*Type{c.undefinedType, c.nullType, c.stringType})

	intersectionStringHello := c.getIntersectionType([]*Type{c.stringType, stringHello})
	intersectionStringNumber := c.getIntersectionType([]*Type{c.stringType, c.numberType})
	intersectionStringNonPrimitive := c.getIntersectionType([]*Type{c.stringType, c.nonPrimitiveType})
	intersectionUnionDistributed := c.getIntersectionType([]*Type{unionStringNumber, unionLiteralAOrB})

	rawIntersectionStringHello := c.newIntersectionType(ObjectFlagsNone, []*Type{c.stringType, stringHello})
	rawIntersectionStringNumber := c.newIntersectionType(ObjectFlagsNone, []*Type{c.stringType, c.numberType})
	rawIntersectionStringUnion := c.newIntersectionType(ObjectFlagsNone, []*Type{stringHello, unionStringNumber})
	rawIntersectionUndefinedNull := c.newIntersectionType(ObjectFlagsNone, []*Type{c.undefinedType, c.nullType})
	rawIntersectionUndefinedNullString := c.newIntersectionType(ObjectFlagsNone, []*Type{c.undefinedType, c.nullType, c.stringType})
	rawIntersectionNested := c.newIntersectionType(ObjectFlagsNone, []*Type{freshNumberOne, rawIntersectionStringHello})
	unionWithRawIntersection := c.getUnionType([]*Type{stringHello, rawIntersectionStringHello})
	rawUnionWithIntersection := c.newUnionType(ObjectFlagsNone, []*Type{stringHello, rawIntersectionStringHello})

	return []checkerRelationSceneEntry{
		{"any", c.anyType},
		{"autoAny", c.autoType},
		{"wildcard", c.wildcardType},
		{"errorAny", c.errorType},
		{"unresolvedAny", c.unresolvedType},
		{"unknown", c.unknownType},
		{"undefined", c.undefinedType},
		{"undefinedWidening", c.undefinedWideningType},
		{"missing", c.missingType},
		{"null", c.nullType},
		{"nullWidening", c.nullWideningType},
		{"string", c.stringType},
		{"number", c.numberType},
		{"bigint", c.bigintType},
		{"boolean", c.booleanType},
		{"symbol", c.esSymbolType},
		{"void", c.voidType},
		{"never", c.neverType},
		{"silentNever", c.silentNeverType},
		{"nonPrimitive", c.nonPrimitiveType},
		{"uniqueLiteralNever", c.uniqueLiteralType},
		{"emptyString", c.emptyStringType},
		{"stringHello", stringHello},
		{"freshStringHello", freshStringHello},
		{"stringOther", stringOther},
		{"zero", c.zeroType},
		{"numberOne", numberOne},
		{"freshNumberOne", freshNumberOne},
		{"negativeZero", c.getNumberLiteralType(negativeZero)},
		{"infinity", c.getNumberLiteralType(jsnum.Inf(1))},
		{"nan", c.getNumberLiteralType(jsnum.NaN())},
		{"bigintZero", c.zeroBigIntType},
		{"bigintOne", bigintOne},
		{"freshBigIntOne", freshBigIntOne},
		{"bigintNegativeOne", c.getBigIntLiteralType(jsnum.NewPseudoBigInt("1", true))},
		{"trueFresh", c.trueType},
		{"falseFresh", c.falseType},
		{"regularTrue", c.regularTrueType},
		{"regularFalse", c.regularFalseType},
		{"uniqueSymbolA", uniqueSymbolA},
		{"uniqueSymbolB", uniqueSymbolB},
		{"enumStringLiteral", enumStringLiteral},
		{"unionStringNumber", unionStringNumber},
		{"unionStringLiteralNumber", unionStringLiteralNumber},
		{"unionLiteralAOrB", unionLiteralAOrB},
		{"unionNullUndefined", unionNullUndefined},
		{"unionNullUndefinedString", unionNullUndefinedString},
		{"unionStringBoolean", unionStringBoolean},
		{"unionFreshWithPrimitive", unionFreshWithPrimitive},
		{"unionLiteralWithStringNumber", unionLiteralWithStringNumber},
		{"unionAllLiterals", unionAllLiterals},
		{"rawUnionStringNumber", rawUnionStringNumber},
		{"rawUnionFreshLiterals", rawUnionFreshLiterals},
		{"rawUnionUndefinedNullString", rawUnionUndefinedNullString},
		{"intersectionStringHello", intersectionStringHello},
		{"intersectionStringNumber", intersectionStringNumber},
		{"intersectionStringNonPrimitive", intersectionStringNonPrimitive},
		{"intersectionUnionDistributed", intersectionUnionDistributed},
		{"rawIntersectionStringHello", rawIntersectionStringHello},
		{"rawIntersectionStringNumber", rawIntersectionStringNumber},
		{"rawIntersectionStringUnion", rawIntersectionStringUnion},
		{"rawIntersectionUndefinedNull", rawIntersectionUndefinedNull},
		{"rawIntersectionUndefinedNullString", rawIntersectionUndefinedNullString},
		{"rawIntersectionNested", rawIntersectionNested},
		{"unionWithRawIntersection", unionWithRawIntersection},
		{"rawUnionWithIntersection", rawUnionWithIntersection},
	}
}

type checkerRelationObjectProperty struct {
	name     string
	type_    *Type
	optional bool
	readonly bool
}

func makeStructuredObject(
	c *Checker,
	factory *ast.NodeFactory,
	name string,
	properties []checkerRelationObjectProperty,
	extraFlags ObjectFlags,
) *Type {
	symbol := ast.NewSymbol()
	symbol.SetFlags(ast.SymbolFlagsTypeLiteral)
	symbol.SetName("object:" + name)
	members := ast.NewSymbolTable()
	declarations := make([]*ast.Node, len(properties))
	for index, property := range properties {
		var modifiers *ast.ModifierList
		if property.readonly {
			modifiers = factory.NewModifierList([]*ast.Node{factory.NewToken(ast.KindReadonlyKeyword)})
		}
		var questionToken *ast.TokenNode
		if property.optional {
			questionToken = factory.NewToken(ast.KindQuestionToken)
		}
		declaration := factory.NewPropertySignatureDeclaration(
			modifiers,
			factory.NewIdentifier(property.name),
			questionToken,
			nil,
			nil,
		)
		declarations[index] = declaration

		prop := ast.NewSymbol()
		flags := ast.SymbolFlagsProperty
		if property.optional {
			flags |= ast.SymbolFlagsOptional
		}
		prop.SetFlags(flags)
		prop.SetName(property.name)
		prop.SetDeclarations([]*ast.Node{declaration})
		prop.SetValueDeclaration(declaration)
		resolvedType := property.type_
		if c.strictNullChecks && property.optional {
			resolvedType = c.getUnionType([]*Type{resolvedType, c.undefinedOrMissingType})
		}
		c.valueSymbolLinks.Get(prop).resolvedType = resolvedType
		members.Set(property.name, prop)
	}

	typeLiteral := factory.NewTypeLiteralNode(factory.NewNodeList(declarations))
	for _, declaration := range declarations {
		declaration.Parent = typeLiteral
	}
	symbol.SetMembers(members, &c.symbolExtraArena)
	symbol.SetDeclarations([]*ast.Node{typeLiteral})
	symbol.SetValueDeclaration(typeLiteral)
	return c.newObjectType(ObjectFlagsAnonymous|extraFlags, symbol)
}

func makeStructuredTuple(
	c *Checker,
	elementTypes []*Type,
	elementFlags []ElementFlags,
	readonly bool,
) *Type {
	infos := make([]TupleElementInfo, len(elementFlags))
	for index, flags := range elementFlags {
		infos[index] = TupleElementInfo{flags: flags}
	}
	result := c.createTupleTypeEx(elementTypes, infos, readonly)
	// The minimal oracle has no lib Array/ReadonlyArray declaration. Mark the tuple
	// base as resolved with no inherited members, matching the relations slice's
	// declared tuple-member subset without fabricating global interface types.
	target := result.Target()
	if target != nil && target.objectFlags&ObjectFlagsTuple != 0 {
		data := target.AsInterfaceType()
		data.baseTypesResolved = true
		data.resolvedBaseTypes = nil
	}
	return result
}

func checkerRelationsStructuredScene(c *Checker) []checkerRelationSceneEntry {
	factory := ast.NewNodeFactory(ast.NodeFactoryHooks{})
	emptyObject := makeStructuredObject(c, factory, "empty", nil, ObjectFlagsNone)
	aString := makeStructuredObject(c, factory, "aString", []checkerRelationObjectProperty{
		{name: "a", type_: c.stringType},
	}, ObjectFlagsNone)
	aStringClone := makeStructuredObject(c, factory, "aStringClone", []checkerRelationObjectProperty{
		{name: "a", type_: c.stringType},
	}, ObjectFlagsNone)
	aNumber := makeStructuredObject(c, factory, "aNumber", []checkerRelationObjectProperty{
		{name: "a", type_: c.numberType},
	}, ObjectFlagsNone)
	bString := makeStructuredObject(c, factory, "bString", []checkerRelationObjectProperty{
		{name: "b", type_: c.stringType},
	}, ObjectFlagsNone)
	aStringB := makeStructuredObject(c, factory, "aStringB", []checkerRelationObjectProperty{
		{name: "a", type_: c.stringType},
		{name: "b", type_: c.stringType},
	}, ObjectFlagsNone)
	aOptionalString := makeStructuredObject(c, factory, "aOptionalString", []checkerRelationObjectProperty{
		{name: "a", type_: c.stringType, optional: true},
	}, ObjectFlagsNone)
	aOptionalStringB := makeStructuredObject(c, factory, "aOptionalStringB", []checkerRelationObjectProperty{
		{name: "a", type_: c.stringType, optional: true},
		{name: "b", type_: c.stringType},
	}, ObjectFlagsNone)
	aStringOptionalB := makeStructuredObject(c, factory, "aStringOptionalB", []checkerRelationObjectProperty{
		{name: "a", type_: c.stringType},
		{name: "b", type_: c.booleanType, optional: true},
	}, ObjectFlagsNone)
	aStringReadonly := makeStructuredObject(c, factory, "aStringReadonly", []checkerRelationObjectProperty{
		{name: "a", type_: c.stringType, readonly: true},
	}, ObjectFlagsNone)
	aPartialString := makeStructuredObject(c, factory, "aPartialString", []checkerRelationObjectProperty{
		{name: "a", type_: c.stringType},
	}, ObjectFlagsNone)
	c.getPropertyOfObjectType(aPartialString, "a").SetCheckFlags(ast.CheckFlagsSyntheticProperty | ast.CheckFlagsPartial)
	aStringExtra := makeStructuredObject(c, factory, "aStringExtra", []checkerRelationObjectProperty{
		{name: "a", type_: c.stringType},
		{name: "extra", type_: c.numberType},
	}, ObjectFlagsNone)
	aStringFresh := makeStructuredObject(c, factory, "aStringFresh", []checkerRelationObjectProperty{
		{name: "a", type_: c.stringType},
	}, ObjectFlagsObjectLiteral|ObjectFlagsFreshLiteral)
	aStringExtraFresh := makeStructuredObject(c, factory, "aStringExtraFresh", []checkerRelationObjectProperty{
		{name: "a", type_: c.stringType},
		{name: "extra", type_: c.numberType},
	}, ObjectFlagsObjectLiteral|ObjectFlagsFreshLiteral)
	aStringLiteralTarget := makeStructuredObject(c, factory, "aStringLiteralTarget", []checkerRelationObjectProperty{
		{name: "a", type_: c.stringType},
	}, ObjectFlagsObjectLiteral)
	innerX := makeStructuredObject(c, factory, "innerX", []checkerRelationObjectProperty{
		{name: "x", type_: c.stringType},
	}, ObjectFlagsNone)
	innerXClone := makeStructuredObject(c, factory, "innerXClone", []checkerRelationObjectProperty{
		{name: "x", type_: c.stringType},
	}, ObjectFlagsNone)
	innerXNumber := makeStructuredObject(c, factory, "innerXNumber", []checkerRelationObjectProperty{
		{name: "x", type_: c.numberType},
	}, ObjectFlagsNone)
	innerXOptionalY := makeStructuredObject(c, factory, "innerXOptionalY", []checkerRelationObjectProperty{
		{name: "x", type_: c.stringType},
		{name: "y", type_: c.numberType, optional: true},
	}, ObjectFlagsNone)
	nestedOuter := makeStructuredObject(c, factory, "nestedOuter", []checkerRelationObjectProperty{
		{name: "child", type_: innerX},
	}, ObjectFlagsNone)
	nestedOuterClone := makeStructuredObject(c, factory, "nestedOuterClone", []checkerRelationObjectProperty{
		{name: "child", type_: innerXClone},
	}, ObjectFlagsNone)
	nestedOuterNumber := makeStructuredObject(c, factory, "nestedOuterNumber", []checkerRelationObjectProperty{
		{name: "child", type_: innerXNumber},
	}, ObjectFlagsNone)
	stringOrUndefined := c.getUnionType([]*Type{c.stringType, c.undefinedType})
	stringOrNull := c.getUnionType([]*Type{c.stringType, c.nullType})
	aStringOrUndefined := makeStructuredObject(c, factory, "aStringOrUndefined", []checkerRelationObjectProperty{
		{name: "a", type_: stringOrUndefined},
	}, ObjectFlagsNone)
	aStringOrNull := makeStructuredObject(c, factory, "aStringOrNull", []checkerRelationObjectProperty{
		{name: "a", type_: stringOrNull},
	}, ObjectFlagsNone)
	stringOrNullForOptional := c.getUnionType([]*Type{c.stringType, c.nullType})
	aOptionalStringOrNull := makeStructuredObject(c, factory, "aOptionalStringOrNull", []checkerRelationObjectProperty{
		{name: "a", type_: stringOrNullForOptional, optional: true},
	}, ObjectFlagsNone)
	numberOneLiteral := c.getNumberLiteralType(1)
	numberTwoLiteral := c.getNumberLiteralType(2)
	numericPropertyString := makeStructuredObject(c, factory, "numericPropertyString", []checkerRelationObjectProperty{
		{name: "0", type_: c.stringType},
	}, ObjectFlagsNone)
	tupleLikeString := makeStructuredObject(c, factory, "tupleLikeString", []checkerRelationObjectProperty{
		{name: "0", type_: c.stringType},
		{name: "length", type_: numberOneLiteral},
	}, ObjectFlagsNone)
	tupleLikeStringWrongLength := makeStructuredObject(c, factory, "tupleLikeStringWrongLength", []checkerRelationObjectProperty{
		{name: "0", type_: c.stringType},
		{name: "length", type_: numberTwoLiteral},
	}, ObjectFlagsNone)

	recursiveStringA := makeStructuredObject(c, factory, "recursiveStringA", []checkerRelationObjectProperty{
		{name: "next", type_: c.stringType},
	}, ObjectFlagsNone)
	recursiveStringB := makeStructuredObject(c, factory, "recursiveStringB", []checkerRelationObjectProperty{
		{name: "next", type_: c.stringType},
	}, ObjectFlagsNone)
	recursiveNumber := makeStructuredObject(c, factory, "recursiveNumber", []checkerRelationObjectProperty{
		{name: "next", type_: c.numberType},
	}, ObjectFlagsNone)
	c.valueSymbolLinks.Get(c.getPropertyOfObjectType(recursiveStringA, "next")).resolvedType = recursiveStringA
	c.valueSymbolLinks.Get(c.getPropertyOfObjectType(recursiveStringB, "next")).resolvedType = recursiveStringB

	stringIndexString := makeStructuredObject(c, factory, "stringIndexString", nil, ObjectFlagsNone)
	stringIndexNumber := makeStructuredObject(c, factory, "stringIndexNumber", nil, ObjectFlagsNone)
	stringIndexNumberReadonly := makeStructuredObject(c, factory, "stringIndexNumberReadonly", nil, ObjectFlagsNone)
	stringIndexAny := makeStructuredObject(c, factory, "stringIndexAny", nil, ObjectFlagsNone)
	numberIndexNumber := makeStructuredObject(c, factory, "numberIndexNumber", nil, ObjectFlagsNone)
	numberIndexString := makeStructuredObject(c, factory, "numberIndexString", nil, ObjectFlagsNone)
	numberIndexAny := makeStructuredObject(c, factory, "numberIndexAny", nil, ObjectFlagsNone)
	bothIndexStringNumber := makeStructuredObject(c, factory, "bothIndexStringNumber", nil, ObjectFlagsNone)
	bothIndexNumberString := makeStructuredObject(c, factory, "bothIndexNumberString", nil, ObjectFlagsNone)
	propAWithStringNumberIndex := makeStructuredObject(c, factory, "propAWithStringNumberIndex", []checkerRelationObjectProperty{
		{name: "a", type_: c.stringType},
	}, ObjectFlagsNone)

	tupleStringNumber := makeStructuredTuple(
		c,
		[]*Type{c.stringType, c.numberType},
		[]ElementFlags{ElementFlagsRequired, ElementFlagsRequired},
		false,
	)
	tupleStringNumberReadonly := makeStructuredTuple(
		c,
		[]*Type{c.stringType, c.numberType},
		[]ElementFlags{ElementFlagsRequired, ElementFlagsRequired},
		true,
	)
	tupleStringNumberOptional := makeStructuredTuple(
		c,
		[]*Type{c.stringType, c.numberType},
		[]ElementFlags{ElementFlagsRequired, ElementFlagsOptional},
		false,
	)
	tupleStringNumberRest := makeStructuredTuple(
		c,
		[]*Type{c.stringType, c.numberType},
		[]ElementFlags{ElementFlagsRequired, ElementFlagsRest},
		false,
	)
	tupleStringBoolean := makeStructuredTuple(
		c,
		[]*Type{c.stringType, c.booleanType},
		[]ElementFlags{ElementFlagsRequired, ElementFlagsRequired},
		false,
	)
	tupleString := makeStructuredTuple(
		c,
		[]*Type{c.stringType},
		[]ElementFlags{ElementFlagsRequired},
		false,
	)
	tupleNumberString := makeStructuredTuple(
		c,
		[]*Type{c.numberType, c.stringType},
		[]ElementFlags{ElementFlagsRequired, ElementFlagsRequired},
		false,
	)
	tupleObjectA := makeStructuredTuple(c, []*Type{innerX}, []ElementFlags{ElementFlagsRequired}, false)
	tupleObjectClone := makeStructuredTuple(c, []*Type{innerXClone}, []ElementFlags{ElementFlagsRequired}, false)
	tupleObjectNumber := makeStructuredTuple(c, []*Type{innerXNumber}, []ElementFlags{ElementFlagsRequired}, false)
	tupleStringNumberNumber := makeStructuredTuple(
		c,
		[]*Type{c.stringType, c.numberType, c.numberType},
		[]ElementFlags{ElementFlagsRequired, ElementFlagsRequired, ElementFlagsRequired},
		false,
	)
	tupleRestNumberString := makeStructuredTuple(
		c,
		[]*Type{c.numberType, c.stringType},
		[]ElementFlags{ElementFlagsRest, ElementFlagsRequired},
		false,
	)
	tupleRestNumberStringSource := makeStructuredTuple(
		c,
		[]*Type{c.numberType, c.numberType, c.stringType},
		[]ElementFlags{ElementFlagsRequired, ElementFlagsRequired, ElementFlagsRequired},
		false,
	)
	tupleRestNumberStringMismatch := makeStructuredTuple(
		c,
		[]*Type{c.booleanType, c.stringType},
		[]ElementFlags{ElementFlagsRequired, ElementFlagsRequired},
		false,
	)

	return []checkerRelationSceneEntry{
		{"emptyObject", emptyObject},
		{"aString", aString},
		{"aStringClone", aStringClone},
		{"aNumber", aNumber},
		{"bString", bString},
		{"aStringB", aStringB},
		{"aOptionalString", aOptionalString},
		{"aOptionalStringB", aOptionalStringB},
		{"aStringOptionalB", aStringOptionalB},
		{"aStringReadonly", aStringReadonly},
		{"aPartialString", aPartialString},
		{"aStringExtra", aStringExtra},
		{"aStringFresh", aStringFresh},
		{"aStringExtraFresh", aStringExtraFresh},
		{"aStringLiteralTarget", aStringLiteralTarget},
		{"innerX", innerX},
		{"innerXClone", innerXClone},
		{"innerXNumber", innerXNumber},
		{"innerXOptionalY", innerXOptionalY},
		{"nestedOuter", nestedOuter},
		{"nestedOuterClone", nestedOuterClone},
		{"nestedOuterNumber", nestedOuterNumber},
		{"aStringOrUndefined", aStringOrUndefined},
		{"aStringOrNull", aStringOrNull},
		{"aOptionalStringOrNull", aOptionalStringOrNull},
		{"numericPropertyString", numericPropertyString},
		{"tupleLikeString", tupleLikeString},
		{"tupleLikeStringWrongLength", tupleLikeStringWrongLength},
		{"recursiveStringA", recursiveStringA},
		{"recursiveStringB", recursiveStringB},
		{"recursiveNumber", recursiveNumber},
		{"stringIndexString", stringIndexString},
		{"stringIndexNumber", stringIndexNumber},
		{"stringIndexNumberReadonly", stringIndexNumberReadonly},
		{"stringIndexAny", stringIndexAny},
		{"numberIndexNumber", numberIndexNumber},
		{"numberIndexString", numberIndexString},
		{"numberIndexAny", numberIndexAny},
		{"bothIndexStringNumber", bothIndexStringNumber},
		{"bothIndexNumberString", bothIndexNumberString},
		{"propAWithStringNumberIndex", propAWithStringNumberIndex},
		{"tupleStringNumber", tupleStringNumber},
		{"tupleStringNumberReadonly", tupleStringNumberReadonly},
		{"tupleStringNumberOptional", tupleStringNumberOptional},
		{"tupleStringNumberRest", tupleStringNumberRest},
		{"tupleStringBoolean", tupleStringBoolean},
		{"tupleString", tupleString},
		{"tupleNumberString", tupleNumberString},
		{"tupleObjectA", tupleObjectA},
		{"tupleObjectClone", tupleObjectClone},
		{"tupleObjectNumber", tupleObjectNumber},
		{"tupleStringNumberNumber", tupleStringNumberNumber},
		{"tupleRestNumberString", tupleRestNumberString},
		{"tupleRestNumberStringSource", tupleRestNumberStringSource},
		{"tupleRestNumberStringMismatch", tupleRestNumberStringMismatch},
	}
}

func appendStructuredRelationsOracle(emit func(string, string), modeName string, strict bool, exactOptional bool) {
	checker := &Checker{strictNullChecks: strict, exactOptionalPropertyTypes: exactOptional}
	initializeRelationsOracle(checker, exactOptional)
	scene := checkerRelationsStructuredScene(checker)
	emit("structured."+modeName+".scene.typeCount", fmt.Sprintf("%d", checker.TypeCount))
	emit("structured."+modeName+".scene.entries", fmt.Sprintf("%d", len(scene)))
	byName := make(map[string]*Type, len(scene))
	for _, entry := range scene {
		byName[entry.name] = entry.type_
		properties := checker.getPropertiesOfObjectType(entry.type_)
		names := make([]string, len(properties))
		for index, property := range properties {
			names[index] = property.Name()
		}
		emit("structured."+modeName+".properties."+entry.name, strings.Join(names, ","))
	}
	attachIndex := func(name string, infos []*IndexInfo) {
		byName[name].AsStructuredType().ensureExtra().indexInfos = infos
	}
	attachIndex("stringIndexString", []*IndexInfo{
		NewIndexInfo(checker.stringType, checker.stringType, false, nil),
	})
	attachIndex("stringIndexNumber", []*IndexInfo{
		NewIndexInfo(checker.stringType, checker.numberType, false, nil),
	})
	attachIndex("stringIndexNumberReadonly", []*IndexInfo{
		NewIndexInfo(checker.stringType, checker.numberType, true, nil),
	})
	attachIndex("stringIndexAny", []*IndexInfo{
		NewIndexInfo(checker.stringType, checker.anyType, false, nil),
	})
	attachIndex("numberIndexNumber", []*IndexInfo{
		NewIndexInfo(checker.numberType, checker.numberType, false, nil),
	})
	attachIndex("numberIndexString", []*IndexInfo{
		NewIndexInfo(checker.numberType, checker.stringType, false, nil),
	})
	attachIndex("numberIndexAny", []*IndexInfo{
		NewIndexInfo(checker.numberType, checker.anyType, false, nil),
	})
	attachIndex("bothIndexStringNumber", []*IndexInfo{
		NewIndexInfo(checker.stringType, checker.stringType, false, nil),
		NewIndexInfo(checker.numberType, checker.numberType, false, nil),
	})
	attachIndex("bothIndexNumberString", []*IndexInfo{
		NewIndexInfo(checker.stringType, checker.numberType, false, nil),
		NewIndexInfo(checker.numberType, checker.stringType, false, nil),
	})
	attachIndex("propAWithStringNumberIndex", []*IndexInfo{
		NewIndexInfo(checker.stringType, checker.numberType, false, nil),
	})

	type relationEntry struct {
		name     string
		check    func(*Type, *Type) bool
		relation *Relation
	}
	relations := []relationEntry{
		{"assignable", checker.isTypeAssignableTo, checker.assignableRelation},
		{"identity", checker.isTypeIdenticalTo, checker.identityRelation},
		{"subtype", checker.isTypeSubtypeOf, checker.subtypeRelation},
		{"strictSubtype", checker.isTypeStrictSubtypeOf, checker.strictSubtypeRelation},
		{"comparable", checker.isTypeComparableTo, checker.comparableRelation},
	}
	for _, relation := range relations {
		for _, source := range scene {
			for _, target := range scene {
				key := fmt.Sprintf("structured.%s.%s.%s.%s", modeName, relation.name, source.name, target.name)
				emit(key, relationBool(relation.check(source.type_, target.type_)))
			}
		}
		emit("structured."+modeName+"."+relation.name+".size", fmt.Sprintf("%d", relation.relation.size()))
		emit("structured."+modeName+"."+relation.name+".reliability", fmt.Sprintf("%d", uint32(checker.reliabilityFlags)))
	}

	primitiveTargets := []checkerRelationSceneEntry{
		{"any", checker.anyType},
		{"unknown", checker.unknownType},
		{"never", checker.neverType},
		{"nonPrimitive", checker.nonPrimitiveType},
		{"string", checker.stringType},
		{"undefined", checker.undefinedType},
		{"null", checker.nullType},
	}
	for _, relation := range relations {
		for _, source := range scene {
			for _, target := range primitiveTargets {
				key := fmt.Sprintf("structuredPrimitive.%s.%s.%s.%s", modeName, relation.name, source.name, target.name)
				emit(key, relationBool(relation.check(source.type_, target.type_)))
			}
		}
		emit("structuredPrimitive."+modeName+"."+relation.name+".size", fmt.Sprintf("%d", relation.relation.size()))
	}

	emit("structured."+modeName+".assignable.postSize", fmt.Sprintf("%d", checker.assignableRelation.size()))
	emit("structured."+modeName+".identity.postSize", fmt.Sprintf("%d", checker.identityRelation.size()))
	emit("structured."+modeName+".postReliability", fmt.Sprintf("%d", uint32(checker.reliabilityFlags)))

	objectFlagTypes := []string{
		"emptyObject",
		"aString",
		"aStringFresh",
		"aStringExtraFresh",
		"aStringLiteralTarget",
		"tupleStringNumber",
	}
	for _, typeName := range objectFlagTypes {
		emit("structured."+modeName+".objectFlags."+typeName, fmt.Sprintf("%d", uint32(byName[typeName].objectFlags)))
	}
}

func relationBool(value bool) string {
	if value {
		return "true"
	}
	return "false"
}

// RunCheckerRelationsOracle evaluates the checker relation matrix against the locked
// upstream implementation in the same construction and call order as the C# verifier.
func RunCheckerRelationsOracle() ([]string, error) {
	lines := make([]string, 0, 26000)
	emit := func(key, value string) {
		lines = append(lines, fmt.Sprintf("%s\t%s", key, value))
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
		initializeRelationsOracle(checker, false)
		scene := checkerRelationsScene(checker)
		emit("relations."+mode.name+".scene.typeCount", fmt.Sprintf("%d", checker.TypeCount))
		emit("relations."+mode.name+".scene.entries", fmt.Sprintf("%d", len(scene)))
		byName := make(map[string]*Type, len(scene))
		for _, entry := range scene {
			byName[entry.name] = entry.type_
		}
		repeatedIntersectionStack := []*Type{
			byName["rawIntersectionStringHello"],
			byName["rawIntersectionStringHello"],
			byName["rawIntersectionStringHello"],
		}
		emit("relations."+mode.name+".recursion.match", relationBool(checker.isDeeplyNestedType(byName["stringHello"], repeatedIntersectionStack, 3)))
		emit("relations."+mode.name+".recursion.miss", relationBool(checker.isDeeplyNestedType(byName["stringOther"], repeatedIntersectionStack, 3)))

		type relationEntry struct {
			name     string
			check    func(*Type, *Type) bool
			relation *Relation
		}
		relations := []relationEntry{
			{"assignable", checker.isTypeAssignableTo, checker.assignableRelation},
			{"identity", checker.isTypeIdenticalTo, checker.identityRelation},
			{"subtype", checker.isTypeSubtypeOf, checker.subtypeRelation},
			{"strictSubtype", checker.isTypeStrictSubtypeOf, checker.strictSubtypeRelation},
			{"comparable", checker.isTypeComparableTo, checker.comparableRelation},
		}
		for _, relation := range relations {
			for _, source := range scene {
				for _, target := range scene {
					key := fmt.Sprintf("relations.%s.%s.%s.%s", mode.name, relation.name, source.name, target.name)
					emit(key, relationBool(relation.check(source.type_, target.type_)))
				}
			}
			emit(fmt.Sprintf("relations.%s.%s.size", mode.name, relation.name), fmt.Sprintf("%d", relation.relation.size()))
			emit(fmt.Sprintf("relations.%s.%s.reliability", mode.name, relation.name), fmt.Sprintf("%d", uint32(checker.reliabilityFlags)))
		}

		samples := [][2]string{
			{"string", "unionStringNumber"},
			{"freshStringHello", "string"},
			{"string", "freshStringHello"},
			{"unionLiteralAOrB", "string"},
			{"string", "unionLiteralAOrB"},
			{"rawIntersectionStringHello", "string"},
			{"rawIntersectionStringHello", "stringHello"},
			{"rawIntersectionStringNumber", "string"},
			{"string", "rawIntersectionStringHello"},
			{"string", "rawIntersectionStringUnion"},
			{"unionWithRawIntersection", "string"},
			{"rawUnionFreshLiterals", "unionLiteralAOrB"},
			{"never", "rawIntersectionStringHello"},
			{"rawIntersectionStringHello", "never"},
			{"undefined", "string"},
			{"null", "unionNullUndefinedString"},
		}
		for _, sample := range samples {
			source := byName[sample[0]]
			target := byName[sample[1]]
			prefix := fmt.Sprintf("relations.%s.wrapper.%s.%s", mode.name, sample[0], sample[1])
			emit(prefix+".compareIdentical", fmt.Sprintf("%d", checker.compareTypesIdentical(source, target)))
			emit(prefix+".compareAssignable", fmt.Sprintf("%d", checker.compareTypesAssignableSimple(source, target)))
			emit(prefix+".compareAssignableWorker", fmt.Sprintf("%d", checker.compareTypesAssignableWorker(source, target, false)))
			emit(prefix+".compareSubtype", fmt.Sprintf("%d", checker.compareTypesSubtypeOf(source, target)))
			emit(prefix+".comparableEither", relationBool(checker.areTypesComparable(source, target)))
		}

		emit("relations."+mode.name+".assignable.postSize", fmt.Sprintf("%d", checker.assignableRelation.size()))
		emit("relations."+mode.name+".identity.postSize", fmt.Sprintf("%d", checker.identityRelation.size()))
		emit("relations."+mode.name+".postReliability", fmt.Sprintf("%d", uint32(checker.reliabilityFlags)))
		objectFlagTypes := []string{
			"unionNullUndefinedString",
			"rawUnionUndefinedNullString",
			"rawIntersectionStringHello",
			"rawIntersectionStringNumber",
			"rawIntersectionStringUnion",
			"unionStringNumber",
			"unionWithRawIntersection",
		}
		for _, typeName := range objectFlagTypes {
			emit("relations."+mode.name+".objectFlags."+typeName, fmt.Sprintf("%d", uint32(byName[typeName].objectFlags)))
		}
		keyPropertyTypes := []string{
			"unionStringNumber",
			"unionLiteralAOrB",
			"unionNullUndefinedString",
			"rawUnionFreshLiterals",
		}
		for _, typeName := range keyPropertyTypes {
			keyType := byName[typeName]
			isUnion := keyType.flags&TypeFlagsUnion != 0
			keyPropertyName := ""
			if isUnion {
				keyPropertyName = keyType.AsUnionType().keyPropertyName
			}
			emit("relations."+mode.name+".keyProperty.computed."+typeName, relationBool(keyPropertyName != ""))
			emit("relations."+mode.name+".keyProperty.missing."+typeName, relationBool(keyPropertyName == ast.InternalSymbolNameMissing))
		}
		reducedUnion := byName["unionWithRawIntersection"].AsUnionType()
		emit("relations."+mode.name+".reducedUnion.computed", relationBool(reducedUnion.resolvedReducedType != nil))
		emit("relations."+mode.name+".reducedUnion.self", relationBool(reducedUnion.resolvedReducedType == byName["unionWithRawIntersection"]))
		appendStructuredRelationsOracle(emit, mode.name, mode.strict, false)
	}
	appendStructuredRelationsOracle(emit, "exact", true, true)
	appendSignatureIdentityOracle(emit)
	appendObjectUnionRelationOracle(emit)

	return lines, nil
}

func appendSignatureIdentityOracle(emit func(string, string)) {
	checker := &Checker{strictNullChecks: true, exactOptionalPropertyTypes: false}
	initializeRelationsOracle(checker, false)
	factory := ast.NewNodeFactory(ast.NodeFactoryHooks{})
	signatureA := makeStructuredObject(checker, factory, "signatureA", []checkerRelationObjectProperty{
		{name: "a", type_: checker.stringType},
	}, ObjectFlagsNone)
	signatureB := makeStructuredObject(checker, factory, "signatureB", []checkerRelationObjectProperty{
		{name: "a", type_: checker.stringType},
	}, ObjectFlagsNone)
	firstSignature := checker.newSignature(
		SignatureFlagsNone,
		nil,
		nil,
		nil,
		[]*ast.Symbol{},
		checker.voidType,
		nil,
		0,
	)
	secondSignature := checker.newSignature(
		SignatureFlagsNone,
		nil,
		nil,
		nil,
		[]*ast.Symbol{},
		checker.voidType,
		nil,
		0,
	)
	checker.setStructuredTypeSignatures(
		checker.resolveStructuredTypeMembers(signatureA),
		[]*Signature{firstSignature},
		nil,
		nil,
	)
	checker.setStructuredTypeSignatures(
		checker.resolveStructuredTypeMembers(signatureB),
		[]*Signature{secondSignature},
		nil,
		nil,
	)

	const prefix = "relations.signatureIdentity"
	emit(prefix+".differentObjects", relationBool(checker.isTypeIdenticalTo(signatureA, signatureB)))
	emit(prefix+".reverse", relationBool(checker.isTypeIdenticalTo(signatureB, signatureA)))
	emit(prefix+".self", relationBool(checker.isTypeIdenticalTo(signatureA, signatureA)))
}

func appendObjectUnionRelationOracle(emit func(string, string)) {
	checker := &Checker{strictNullChecks: true, exactOptionalPropertyTypes: false}
	initializeRelationsOracle(checker, false)
	factory := ast.NewNodeFactory(ast.NodeFactoryHooks{})
	objectWithA := makeStructuredObject(checker, factory, "unsupportedA", []checkerRelationObjectProperty{
		{name: "a", type_: checker.stringType},
	}, ObjectFlagsNone)
	objectUnion := checker.getUnionType([]*Type{objectWithA, checker.nullType})
	freshObject := makeStructuredObject(checker, factory, "unsupportedFresh", []checkerRelationObjectProperty{
		{name: "a", type_: checker.stringType},
	}, ObjectFlagsObjectLiteral|ObjectFlagsFreshLiteral)
	relations := []struct {
		name  string
		check func(*Type, *Type) bool
	}{
		{"assignable", checker.isTypeAssignableTo},
		{"identity", checker.isTypeIdenticalTo},
		{"subtype", checker.isTypeSubtypeOf},
		{"strictSubtype", checker.isTypeStrictSubtypeOf},
		{"comparable", checker.isTypeComparableTo},
	}
	const prefix = "relations.objectUnion"
	for _, relation := range relations {
		emit(prefix+"."+relation.name+".freshToUnion", relationBool(relation.check(freshObject, objectUnion)))
		emit(prefix+"."+relation.name+".unionToFresh", relationBool(relation.check(objectUnion, freshObject)))
	}
}
