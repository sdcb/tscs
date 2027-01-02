// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Apache-2.0 modifications: offline Go oracle compiled into a temporary overlay
// of the read-only upstream checker package for TypeDisplay differential tests.

package checker

import (
	"fmt"
	"math"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/jsnum"
)

// RunTSCCheckFormatOracle exercises upstream TypeToString on the same canonical
// primitive, literal, union, intersection, array, and tuple types constructed by
// the C# verifier. It intentionally uses the real Checker factories and real
// NodeBuilder/Printer rather than expected-string tables.
func RunTSCCheckFormatOracle() []string {
	var lines []string
	emit := func(key string, value any) {
		lines = append(lines, fmt.Sprintf("%s\t%v", key, value))
	}

	c := newCheckFormatChecker()
	baseFlags := TypeFormatFlagsAllowUniqueESSymbolType | TypeFormatFlagsUseAliasDefinedOutsideCurrentScope
	plain := func(key string, t *Type) {
		emit(key, c.TypeToString(t))
	}

	// Primitive and intrinsic display order.
	plain("primitive.nil", nil)
	plain("primitive.any", c.anyType)
	plain("primitive.auto", c.autoType)
	plain("primitive.wildcard", c.wildcardType)
	plain("primitive.error", c.errorType)
	plain("primitive.unresolved", c.unresolvedType)
	plain("primitive.nonInferrableAny", c.nonInferrableAnyType)
	plain("primitive.intrinsic", c.intrinsicMarkerType)
	plain("primitive.unknown", c.unknownType)
	plain("primitive.undefined", c.undefinedType)
	plain("primitive.undefinedWidening", c.undefinedWideningType)
	plain("primitive.missing", c.missingType)
	plain("primitive.optional", c.optionalType)
	plain("primitive.null", c.nullType)
	plain("primitive.nullWidening", c.nullWideningType)
	plain("primitive.string", c.stringType)
	plain("primitive.number", c.numberType)
	plain("primitive.bigint", c.bigintType)
	plain("primitive.boolean", c.booleanType)
	plain("primitive.symbol", c.esSymbolType)
	plain("primitive.void", c.voidType)
	plain("primitive.never", c.neverType)
	plain("primitive.silentNever", c.silentNeverType)
	plain("primitive.implicitNever", c.implicitNeverType)
	plain("primitive.unreachableNever", c.unreachableNeverType)
	plain("primitive.nonPrimitive", c.nonPrimitiveType)
	plain("primitive.uniqueLiteral", c.uniqueLiteralType)

	// Literal display, escaping, signed numbers, and bigint notation.
	plain("literal.emptyString", c.emptyStringType)
	plain("literal.string", c.getStringLiteralType("hello"))
	plain("literal.stringEscapes", c.getStringLiteralType("a\n\t\"\\\u0000"))
	plain("literal.stringQuotes", c.getStringLiteralType("'single'"))
	plain("literal.stringUnicode", c.getStringLiteralType("caf\u00e9 \U0001F600"))
	plain("literal.zero", c.zeroType)
	plain("literal.negativeZero", c.getNumberLiteralType(jsnum.Number(math.Copysign(0, -1))))
	plain("literal.numberPositive", c.getNumberLiteralType(42))
	plain("literal.numberNegative", c.getNumberLiteralType(-42))
	plain("literal.numberDecimal", c.getNumberLiteralType(1.5))
	plain("literal.numberNegativeDecimal", c.getNumberLiteralType(-1.5))
	plain("literal.numberExponent", c.getNumberLiteralType(1e21))
	plain("literal.numberSmallExponent", c.getNumberLiteralType(1e-7))
	plain("literal.numberNaN", c.getNumberLiteralType(jsnum.Number(math.NaN())))
	plain("literal.numberInfinity", c.getNumberLiteralType(jsnum.Number(math.Inf(1))))
	plain("literal.numberNegativeInfinity", c.getNumberLiteralType(jsnum.Number(math.Inf(-1))))
	plain("literal.zeroBigint", c.zeroBigIntType)
	plain("literal.bigintPositive", c.getBigIntLiteralType(jsnum.PseudoBigInt{Base10Value: "123"}))
	plain("literal.bigintNegative", c.getBigIntLiteralType(jsnum.PseudoBigInt{Negative: true, Base10Value: "123"}))
	plain("literal.trueRegular", c.regularTrueType)
	plain("literal.true", c.trueType)
	plain("literal.falseRegular", c.regularFalseType)
	plain("literal.false", c.falseType)

	symbol := ast.NewSymbol()
	unique := c.newUniqueESSymbolType(symbol, "u")
	plain("literal.uniqueSymbol", unique)

	// Union ordering, boolean collapsing, nullable tail formatting, and reduction.
	plain("union.booleanPair", c.getUnionType([]*Type{c.regularFalseType, c.regularTrueType}))
	plain("union.booleanPairReverse", c.getUnionType([]*Type{c.regularTrueType, c.regularFalseType}))
	plain("union.booleanNullable", c.getUnionType([]*Type{c.trueType, c.nullType, c.falseType, c.undefinedType}))
	plain("union.stringNumber", c.getUnionType([]*Type{c.numberType, c.stringType}))
	plain("union.literals", c.getUnionType([]*Type{
		c.getStringLiteralType("b"),
		c.getStringLiteralType("a"),
		c.getNumberLiteralType(2),
		c.getNumberLiteralType(1),
		c.nullType,
		c.undefinedType,
		c.regularTrueType,
		c.regularFalseType,
	}))
	plain("union.redundant", c.getUnionType([]*Type{
		c.stringType,
		c.getStringLiteralType("x"),
		c.numberType,
	}))
	plain("union.anyAbsorption", c.getUnionType([]*Type{c.anyType, c.stringType}))
	plain("union.neverAbsorption", c.getUnionType([]*Type{c.neverType, c.stringType}))
	plain("union.trueNull", c.getUnionType([]*Type{c.regularTrueType, c.nullType}))
	plain("union.uniqueString", c.getUnionType([]*Type{unique, c.stringType}))

	// Intersection display with reduction explicitly disabled so the raw
	// intersection node and ampersand precedence remain observable.
	rawIntersection := c.newIntersectionType(ObjectFlagsNone, []*Type{c.stringType, c.numberType})
	emit("intersection.rawNoReduction", c.TypeToStringEx(
		rawIntersection,
		nil,
		baseFlags|TypeFormatFlagsNoTypeReduction,
		nil,
	))

	// Simple type parameters and the special this type.
	typeParameterSymbol := ast.NewSymbol()
	typeParameterSymbol.SetName("T")
	typeParameterSymbol.SetFlags(ast.SymbolFlagsTypeParameter)
	typeParameter := c.newTypeParameter(typeParameterSymbol)
	plain("typeParameter.plain", typeParameter)
	thisType := c.newTypeParameter(nil)
	thisType.AsTypeParameter().isThisType = true
	plain("typeParameter.this", thisType)

	// Arrays and tuples, including labels, optional/rest/variadic elements,
	// nested tuples, literal elements, and readonly wrappers.
	arrayString := c.createTypeReference(c.globalArrayType, []*Type{c.stringType})
	arrayReadonlyString := c.createTypeReference(c.globalReadonlyArrayType, []*Type{c.stringType})
	arrayUnionElement := c.createTypeReference(c.globalArrayType, []*Type{
		c.getUnionType([]*Type{c.stringType, c.numberType}),
	})
	arrayLiteralElement := c.createTypeReference(c.globalArrayType, []*Type{
		c.getStringLiteralType("a"),
	})
	plain("array.string", arrayString)
	plain("array.readonlyString", arrayReadonlyString)
	plain("array.unionElement", arrayUnionElement)
	plain("array.literalElement", arrayLiteralElement)
	emit("array.genericString", c.TypeToStringEx(
		arrayString, nil, baseFlags|TypeFormatFlagsWriteArrayAsGenericType, nil))
	emit("array.genericReadonlyString", c.TypeToStringEx(
		arrayReadonlyString, nil, baseFlags|TypeFormatFlagsWriteArrayAsGenericType, nil))

	factory := ast.NewNodeFactory(ast.NodeFactoryHooks{})
	labelFirst := factory.NewNamedTupleMember(nil, factory.NewIdentifier("first"), nil, nil)
	labelSecond := factory.NewNamedTupleMember(nil, factory.NewIdentifier("second"), nil, nil)
	labelRest := factory.NewNamedTupleMember(nil, factory.NewIdentifier("rest"), nil, nil)
	labelVariadic := factory.NewNamedTupleMember(nil, factory.NewIdentifier("tail"), nil, nil)

	emptyTuple := c.createTupleTypeEx(nil, nil, false)
	requiredTuple := c.createTupleType([]*Type{c.stringType, c.numberType})
	literalTuple := c.createTupleType([]*Type{
		c.getNumberLiteralType(1),
		c.getUnionType([]*Type{c.getStringLiteralType("a"), c.getStringLiteralType("b")}),
		c.regularTrueType,
	})
	innerTuple := c.createTupleType([]*Type{c.stringType})
	nestedTuple := c.createTupleType([]*Type{innerTuple, c.numberType})
	optionalTuple := c.createTupleTypeEx(
		[]*Type{c.stringType, c.numberType},
		[]TupleElementInfo{{flags: ElementFlagsRequired}, {flags: ElementFlagsOptional}},
		false,
	)
	restTuple := c.createTupleTypeEx(
		[]*Type{c.stringType, c.numberType},
		[]TupleElementInfo{{flags: ElementFlagsRequired}, {flags: ElementFlagsRest}},
		false,
	)
	variadicTuple := c.createTupleTypeEx(
		[]*Type{typeParameter},
		[]TupleElementInfo{{flags: ElementFlagsVariadic}},
		false,
	)
	labeledTuple := c.createTupleTypeEx(
		[]*Type{c.stringType, c.numberType},
		[]TupleElementInfo{
			{flags: ElementFlagsRequired, labeledDeclaration: labelFirst},
			{flags: ElementFlagsOptional, labeledDeclaration: labelSecond},
		},
		false,
	)
	labeledRestTuple := c.createTupleTypeEx(
		[]*Type{c.stringType, c.numberType},
		[]TupleElementInfo{
			{flags: ElementFlagsRequired},
			{flags: ElementFlagsRest, labeledDeclaration: labelRest},
		},
		false,
	)
	labeledVariadicTuple := c.createTupleTypeEx(
		[]*Type{typeParameter},
		[]TupleElementInfo{{flags: ElementFlagsVariadic, labeledDeclaration: labelVariadic}},
		false,
	)
	readonlyTuple := c.createTupleTypeEx(
		[]*Type{c.stringType, c.numberType},
		[]TupleElementInfo{{flags: ElementFlagsRequired}, {flags: ElementFlagsRequired}},
		true,
	)
	plain("tuple.empty", emptyTuple)
	plain("tuple.required", requiredTuple)
	plain("tuple.literalUnionElement", literalTuple)
	plain("tuple.nested", nestedTuple)
	plain("tuple.optional", optionalTuple)
	plain("tuple.rest", restTuple)
	plain("tuple.variadic", variadicTuple)
	plain("tuple.labeled", labeledTuple)
	plain("tuple.labeledRest", labeledRestTuple)
	plain("tuple.labeledVariadic", labeledVariadicTuple)
	plain("tuple.readonly", readonlyTuple)

	objectEmpty := c.emptyObjectType
	plain("object.empty", objectEmpty)
	alpha := newCheckFormatProperty(c, "alpha", c.stringType, ast.SymbolFlagsProperty, ast.CheckFlagsNone)
	beta := newCheckFormatProperty(c, "beta", c.numberType, ast.SymbolFlagsProperty|ast.SymbolFlagsOptional, ast.CheckFlagsNone)
	objectBasic := newCheckFormatAnonymous(c, "BasicObject", beta, alpha)
	plain("object.basic", objectBasic)
	readonlyGamma := newCheckFormatProperty(c, "gamma", c.booleanType, ast.SymbolFlagsProperty|ast.SymbolFlagsOptional, ast.CheckFlagsReadonly)
	plain("object.readonlyOptional", newCheckFormatAnonymous(c, "ReadonlyObject", readonlyGamma))
	specialString := newCheckFormatProperty(c, "not valid", c.getStringLiteralType("x"), ast.SymbolFlagsProperty, ast.CheckFlagsNone)
	numericName := newCheckFormatProperty(c, "7", c.numberType, ast.SymbolFlagsProperty, ast.CheckFlagsNone)
	unicodeName := newCheckFormatProperty(c, "caf\u00e9", c.stringType, ast.SymbolFlagsProperty, ast.CheckFlagsNone)
	nestedProperty := newCheckFormatProperty(c, "nested", objectEmpty, ast.SymbolFlagsProperty, ast.CheckFlagsNone)
	plain("object.specialNames", newCheckFormatAnonymous(c, "SpecialObject", specialString, numericName, unicodeName, nestedProperty))
	truncatedProperties := make([]*ast.Symbol, 8)
	for i := range truncatedProperties {
		truncatedProperties[i] = newCheckFormatProperty(
			c,
			fmt.Sprintf("property%02d", i),
			c.getStringLiteralType(fmt.Sprintf("literal-%02d-abcdefghijklmnop", i)),
			ast.SymbolFlagsProperty,
			ast.CheckFlagsNone,
		)
	}
	plain("object.truncated", newCheckFormatAnonymous(c, "TruncatedObject", truncatedProperties...))
	emit("object.multiline", c.TypeToStringEx(
		objectBasic,
		nil,
		baseFlags|TypeFormatFlagsMultilineObjectLiterals,
		nil,
	))

	// Format flags: single-quoted string literal types.
	emit("flags.singleQuotes", c.TypeToStringEx(
		c.getStringLiteralType("hello"),
		nil,
		baseFlags|TypeFormatFlagsUseSingleQuotesForStringLiteralType,
		nil,
	))

	// Node-builder truncation, outer byte truncation, NoTruncation, and verbosity.
	parts := make([]*Type, 0, 24)
	for i := 0; i < 24; i++ {
		parts = append(parts, c.getStringLiteralType(fmt.Sprintf("literal-%02d-abcdefghij", i)))
	}
	largeUnion := c.getUnionType(parts)
	plain("truncation.default", largeUnion)
	emit("truncation.noTruncation", c.TypeToStringEx(
		largeUnion,
		nil,
		baseFlags|TypeFormatFlagsNoTruncation,
		nil,
	))
	verbosity := &VerbosityContext{MaxTruncationLength: 20}
	emit("truncation.verbosityText", c.TypeToStringEx(
		largeUnion,
		nil,
		baseFlags,
		verbosity,
	))
	emit("truncation.verbosityTruncated", verbosity.Truncated)
	c.compilerOptions.NoErrorTruncation = core.TSTrue
	emit("truncation.compilerOptionsNoTruncation", c.TypeToStringEx(
		largeUnion,
		nil,
		baseFlags,
		nil,
	))
	c.compilerOptions.NoErrorTruncation = core.TSUnknown
	emit("parse.union", c.TypeToString(c.getUnionType([]*Type{
		c.stringType,
		c.getStringLiteralType("x"),
		c.getNumberLiteralType(1),
		c.regularTrueType,
	})))

	return lines
}

func newCheckFormatChecker() *Checker {
	c := &Checker{
		strictNullChecks:          true,
		exactOptionalPropertyTypes: false,
		compilerOptions:           &core.CompilerOptions{},
	}
	initializeCheckFormatPrimitiveTypes(c)
	c.compareSymbols = c.compareSymbolsWorker
	c.subtypeRelation = &Relation{}
	c.strictSubtypeRelation = &Relation{}
	c.assignableRelation = &Relation{}
	c.comparableRelation = &Relation{}
	c.identityRelation = &Relation{}
	c.enumRelation = make(map[EnumRelationKey]RelationComparisonResult)
	c.tupleTypes = make(map[CacheHashKey]*Type)
	c.emptyGenericType = c.newAnonymousType(nil, nil, nil, nil, nil)
	c.emptyObjectType = c.newAnonymousType(nil, nil, nil, nil, nil)
	c.globalArrayType = c.newObjectType(ObjectFlagsInterface, nil)
	initializeCheckFormatArrayTarget(c, c.globalArrayType)
	c.globalReadonlyArrayType = c.newObjectType(ObjectFlagsInterface, nil)
	initializeCheckFormatArrayTarget(c, c.globalReadonlyArrayType)
	c.anyArrayType = c.createTypeFromGenericGlobalType(c.globalArrayType, []*Type{c.anyType})
	c.anyReadonlyArrayType = c.createTypeFromGenericGlobalType(c.globalReadonlyArrayType, []*Type{c.anyType})
	return c
}

func newCheckFormatAnonymous(c *Checker, name string, properties ...*ast.Symbol) *Type {
	symbol := c.newSymbol(ast.SymbolFlagsTypeLiteral, name)
	table := ast.NewSymbolTableWithCapacity(len(properties))
	for _, property := range properties {
		table.Set(property.Name(), property)
	}
	symbol.SetMembers(table, &c.symbolExtraArena)
	return c.newObjectType(ObjectFlagsAnonymous, symbol)
}

func newCheckFormatProperty(
	c *Checker,
	name string,
	t *Type,
	flags ast.SymbolFlags,
	checkFlags ast.CheckFlags,
) *ast.Symbol {
	symbol := c.newSymbolEx(flags, name, checkFlags)
	c.valueSymbolLinks.Get(symbol).resolvedType = t
	return symbol
}

func initializeCheckFormatArrayTarget(c *Checker, target *Type) {
	arrayParameter := c.newTypeParameter(nil)
	arrayThis := c.newTypeParameter(nil)
	arrayThis.AsTypeParameter().isThisType = true
	arrayThis.AsTypeParameter().constraint = target
	data := target.AsInterfaceType()
	data.allTypeParameters = []*Type{arrayParameter, arrayThis}
	data.thisType = arrayThis
	data.instantiations = make(map[CacheHashKey]*Type)
	data.declaredMembersResolved = true
	data.declaredMembers = ast.NewSymbolTable()
	data.declaredIndexInfos = []*IndexInfo{NewIndexInfo(c.numberType, arrayParameter, false, nil)}
	data.baseTypesResolved = true
}

func initializeCheckFormatPrimitiveTypes(c *Checker) {
	c.stringLiteralTypes = make(map[string]*Type)
	c.numberLiteralTypes = make(map[jsnum.Number]*Type)
	c.bigintLiteralTypes = make(map[jsnum.PseudoBigInt]*Type)
	c.enumLiteralTypes = make(map[EnumLiteralKey]*Type)
	c.enumNaNLiteralTypes = make(map[*ast.Symbol]*Type)
	c.unionTypes = make(map[CacheHashKey]*Type)
	c.unionOfUnionTypes = make(map[UnionOfUnionKey]*Type)
	c.intersectionTypes = make(map[CacheHashKey]*Type)
	c.cachedTypes = make(map[CachedTypeKey]*Type)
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
	c.restrictiveMapper = newFunctionTypeMapper(c.restrictiveMapperWorker)
	c.permissiveMapper = newFunctionTypeMapper(c.permissiveMapperWorker)
	c.couldContainTypeVariables = c.couldContainTypeVariablesWorker
}
