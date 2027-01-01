// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: temporary checker-package overlay used by the TypeScriptCS
// checker-relations verifier to invoke the locked Go relater directly.

package checker

import (
	"fmt"
	"math"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/jsnum"
)

func initializeRelationsOracle(c *Checker) {
	c.stringLiteralTypes = make(map[string]*Type)
	c.numberLiteralTypes = make(map[jsnum.Number]*Type)
	c.bigintLiteralTypes = make(map[jsnum.PseudoBigInt]*Type)
	c.enumLiteralTypes = make(map[EnumLiteralKey]*Type)
	c.enumNaNLiteralTypes = make(map[*ast.Symbol]*Type)
	c.unionTypes = make(map[CacheHashKey]*Type)
	c.intersectionTypes = make(map[CacheHashKey]*Type)
	c.unionOfUnionTypes = make(map[UnionOfUnionKey]*Type)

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
	// Primitive intersections that fail constituent decomposition reach getApparentType.
	// The minimal oracle has no lib object types; an unowned any sentinel has no
	// properties or structural members and preserves the primitive-only false result.
	c.globalStringType = c.anyType
	c.globalNumberType = c.anyType
	c.globalBooleanType = c.anyType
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
		initializeRelationsOracle(checker)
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
	}

	return lines, nil
}
