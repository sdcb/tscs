// Apache-2.0 modifications
// Ported from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Offline oracle hook compiled into a temporary overlay of the pinned upstream checker package.

package checker

import (
	"fmt"
	"math"
	"strings"
	"unsafe"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/jsnum"
	"github.com/microsoft/TypeScript/tsc/internal/parser"
)

func oracleBool(value bool) string {
	if value {
		return "true"
	}
	return "false"
}

func oracleNil(value any) string {
	if value == nil {
		return "true"
	}
	return "false"
}

func oraclePointerNil[T any](value *T) string {
	return oracleBool(value == nil)
}

func oracleSliceNil[T any](value []T) string {
	return oracleBool(value == nil)
}

func oracleDidPanic(work func()) (panicked bool) {
	defer func() {
		if recover() != nil {
			panicked = true
		}
	}()
	work()
	return false
}

func RunTSCSTypeOracle() []string {
	var lines []string
	emit := func(key string, value any) {
		lines = append(lines, fmt.Sprintf("%s\t%v", key, value))
	}

	emit("size.typeId", unsafe.Sizeof(TypeId(0)))
	emit("size.signatureId", unsafe.Sizeof(SignatureId(0)))

	c := &Checker{}
	anyType := c.newIntrinsicType(TypeFlagsAny, "any")
	emit("counter.initial", uint32(0))
	emit("counter.afterFirst", c.TypeCount)
	emit("intrinsic.id", uint32(anyType.id))
	emit("intrinsic.flags", uint32(anyType.flags))
	emit("intrinsic.objectFlags", uint32(anyType.objectFlags))
	emit("intrinsic.kind", uint8(anyType.kind))
	emit("intrinsic.name", anyType.AsIntrinsicType().IntrinsicName())
	emit("intrinsic.owner", anyType.checker == c)

	otherChecker := &Checker{}
	otherType := otherChecker.newIntrinsicType(TypeFlagsUnknown, "unknown")
	emit("counter.independent", uint32(otherType.id))

	masked := c.newIntrinsicTypeEx(
		TypeFlagsAny,
		"masked",
		ObjectFlagsNonInferrableType|ObjectFlagsContainsWideningType|
			ObjectFlagsCouldContainTypeVariablesComputed|ObjectFlagsMembersResolved,
	)
	emit("intrinsic.maskedId", uint32(masked.id))
	emit("intrinsic.maskedObjectFlags", uint32(masked.objectFlags))

	wrappedChecker := &Checker{TypeCount: math.MaxUint32}
	wrapped := wrappedChecker.newIntrinsicType(TypeFlagsAny, "wrapped")
	emit("counter.wrappedId", uint32(wrapped.id))
	emit("counter.wrappedCount", wrappedChecker.TypeCount)

	type bases interface {
		AsType() *Type
		AsConstrainedType() *ConstrainedType
		AsStructuredType() *StructuredType
		AsObjectType() *ObjectType
		AsTypeReference() *TypeReference
		AsInterfaceType() *InterfaceType
		AsUnionOrIntersectionType() *UnionOrIntersectionType
	}
	type castCase struct {
		name string
		kind typeKind
		data bases
		cast func(*Type) any
	}
	castCases := []castCase{
		{"IntrinsicType", typeKindIntrinsic, &IntrinsicType{}, func(t *Type) any { return t.AsIntrinsicType() }},
		{"LiteralType", typeKindLiteral, &LiteralType{}, func(t *Type) any { return t.AsLiteralType() }},
		{"UniqueESSymbolType", typeKindUniqueESSymbol, &UniqueESSymbolType{}, func(t *Type) any { return t.AsUniqueESSymbolType() }},
		{"TypeParameter", typeKindTypeParameter, &TypeParameter{}, func(t *Type) any { return t.AsTypeParameter() }},
		{"IndexType", typeKindIndex, &IndexType{}, func(t *Type) any { return t.AsIndexType() }},
		{"IndexedAccessType", typeKindIndexedAccess, &IndexedAccessType{}, func(t *Type) any { return t.AsIndexedAccessType() }},
		{"TemplateLiteralType", typeKindTemplateLiteral, &TemplateLiteralType{}, func(t *Type) any { return t.AsTemplateLiteralType() }},
		{"StringMappingType", typeKindStringMapping, &StringMappingType{}, func(t *Type) any { return t.AsStringMappingType() }},
		{"SubstitutionType", typeKindSubstitution, &SubstitutionType{}, func(t *Type) any { return t.AsSubstitutionType() }},
		{"ConditionalType", typeKindConditional, &ConditionalType{}, func(t *Type) any { return t.AsConditionalType() }},
		{"ObjectType", typeKindObject, &ObjectType{}, func(t *Type) any { return t.AsObjectType() }},
		{"TypeReference", typeKindTypeReference, &TypeReference{}, func(t *Type) any { return t.AsTypeReference() }},
		{"InterfaceType", typeKindInterface, &InterfaceType{}, func(t *Type) any { return t.AsInterfaceType() }},
		{"TupleType", typeKindTuple, &TupleType{}, func(t *Type) any { return t.AsTupleType() }},
		{"InstantiationExpressionType", typeKindInstantiationExpression, &InstantiationExpressionType{}, func(t *Type) any { return t.AsInstantiationExpressionType() }},
		{"MappedType", typeKindMapped, &MappedType{}, func(t *Type) any { return t.AsMappedType() }},
		{"ReverseMappedType", typeKindReverseMapped, &ReverseMappedType{}, func(t *Type) any { return t.AsReverseMappedType() }},
		{"EvolvingArrayType", typeKindEvolvingArray, &EvolvingArrayType{}, func(t *Type) any { return t.AsEvolvingArrayType() }},
		{"UnionType", typeKindUnion, &UnionType{}, func(t *Type) any { return t.AsUnionType() }},
		{"IntersectionType", typeKindIntersection, &IntersectionType{}, func(t *Type) any { return t.AsIntersectionType() }},
	}
	for _, test := range castCases {
		castChecker := &Checker{}
		typ := castChecker.newType(TypeFlagsAny, ObjectFlagsNone, test.data.AsType(), test.kind)
		emit("cast."+test.name+".concrete", test.cast(typ) == test.data)
		emit("cast."+test.name+".constrained", typ.AsConstrainedType() == test.data.AsConstrainedType())
		emit("cast."+test.name+".structured", typ.AsStructuredType() == test.data.AsStructuredType())
		emit("cast."+test.name+".object", typ.AsObjectType() == test.data.AsObjectType())
		emit("cast."+test.name+".reference", typ.AsTypeReference() == test.data.AsTypeReference())
		emit("cast."+test.name+".interface", typ.AsInterfaceType() == test.data.AsInterfaceType())
		emit("cast."+test.name+".unionOrIntersection", typ.AsUnionOrIntersectionType() == test.data.AsUnionOrIntersectionType())
		typ.flags = TypeFlagsNever
		typ.objectFlags = ObjectFlagsReference
		emit("cast."+test.name+".afterMutation", test.cast(typ) == test.data)
		emit("cast."+test.name+".invalidLiteralPanic", oracleDidPanic(func() { _ = typ.AsLiteralType() }))
	}

	regularFalse := c.newLiteralType(TypeFlagsBooleanLiteral, false, nil)
	falseType := regularFalse.AsLiteralType()
	emit("literal.false.id", uint32(falseType.id))
	emit("literal.false.flags", uint32(falseType.flags))
	emit("literal.false.regularSelf", falseType.regularType == falseType.AsType())
	emit("literal.false.freshNil", oraclePointerNil(falseType.FreshType()))
	emit("literal.false.value", falseType.Value() == false)
	emit("literal.false.string", falseType.String())
	emit("literal.false.booleanLike", regularFalse.IsBooleanLike())
	emit("literal.false.stringLike", regularFalse.IsStringLike())

	regularTrue := c.newLiteralType(TypeFlagsBooleanLiteral, true, nil)
	freshTrue := c.newLiteralType(TypeFlagsBooleanLiteral, true, regularTrue)
	emit("literal.true.regularIdentity", freshTrue.AsLiteralType().RegularType() == regularTrue)
	emit("literal.true.freshNil", oraclePointerNil(freshTrue.AsLiteralType().FreshType()))
	emit("literal.true.string", freshTrue.AsLiteralType().String())

	stringCases := []string{
		"plain",
		"a\"b\\c",
		"line\ncol\t\r\b\f\v\x01",
		"\x000",
		"\x00x",
		"'single'",
		"\u2028\u2029\u0085",
		"é😀",
	}
	for index, value := range stringCases {
		literal := c.newLiteralType(TypeFlagsStringLiteral, value, nil)
		emit(fmt.Sprintf("literal.string.%d", index), literal.AsLiteralType().String())
	}

	numberCases := []jsnum.Number{jsnum.Number(1.5), jsnum.Number(42)}
	for index, value := range numberCases {
		literal := c.newLiteralType(TypeFlagsNumberLiteral, value, nil)
		emit(fmt.Sprintf("literal.number.%d", index), literal.AsLiteralType().String())
	}

	bigIntLiteral := c.newLiteralType(
		TypeFlagsBigIntLiteral,
		jsnum.PseudoBigInt{Negative: true, Base10Value: "123"},
		nil,
	)
	emit("literal.bigint", bigIntLiteral.AsLiteralType().String())
	zeroBigIntLiteral := c.newLiteralType(TypeFlagsBigIntLiteral, jsnum.PseudoBigInt{}, nil)
	emit("literal.bigintZero", zeroBigIntLiteral.AsLiteralType().String())

	computedEnum := c.newLiteralType(TypeFlagsEnum, nil, nil)
	emit("literal.enum.nilValue", oracleNil(computedEnum.AsLiteralType().Value()))
	emit("literal.enum.stringPanic", oracleDidPanic(func() { _ = computedEnum.AsLiteralType().String() }))
	emit("valueToString.invalidPanic", oracleDidPanic(func() { _ = ValueToString(42) }))

	guard := c.newIntrinsicType(
		TypeFlagsUnion|TypeFlagsStringLiteral|TypeFlagsNumberLiteral|TypeFlagsBigIntLiteral|
			TypeFlagsEnumLiteral|TypeFlagsBooleanLike|TypeFlagsStringLike|
			TypeFlagsTypeParameter|TypeFlagsIndex,
		"guard",
	)
	guard.objectFlags = ObjectFlagsClass
	emit("guard.union", guard.IsUnion())
	emit("guard.intersection", guard.IsIntersection())
	emit("guard.string", guard.IsString())
	emit("guard.stringLiteral", guard.IsStringLiteral())
	emit("guard.numberLiteral", guard.IsNumberLiteral())
	emit("guard.bigIntLiteral", guard.IsBigIntLiteral())
	emit("guard.enumLiteral", guard.IsEnumLiteral())
	emit("guard.booleanLike", guard.IsBooleanLike())
	emit("guard.stringLike", guard.IsStringLike())
	emit("guard.class", guard.IsClass())
	emit("guard.typeParameter", guard.IsTypeParameter())
	emit("guard.index", guard.IsIndex())

	symbol := ast.NewSymbol()
	unique := c.newUniqueESSymbolType(symbol, "uniqueName")
	emit("unique.flags", uint32(unique.flags))
	emit("unique.symbolIdentity", unique.Symbol() == symbol)
	emit("unique.name", unique.AsUniqueESSymbolType().Name())
	emit("unique.castIdentity", unique.AsUniqueESSymbolType().AsType() == unique)

	objectCases := []struct {
		name   string
		flags  ObjectFlags
		kind   typeKind
	}{
		{"Interface", ObjectFlagsInterface, typeKindInterface},
		{"Class", ObjectFlagsClass, typeKindInterface},
		{"Tuple", ObjectFlagsTuple, typeKindTuple},
		{"Reference", ObjectFlagsReference, typeKindTypeReference},
		{"Mapped", ObjectFlagsMapped, typeKindMapped},
		{"ReverseMapped", ObjectFlagsReverseMapped, typeKindReverseMapped},
		{"EvolvingArray", ObjectFlagsEvolvingArray, typeKindEvolvingArray},
		{"InstantiationExpression", ObjectFlagsInstantiationExpressionType, typeKindInstantiationExpression},
		{"Anonymous", ObjectFlagsAnonymous, typeKindObject},
	}
	for _, test := range objectCases {
		objectType := c.newObjectType(test.flags, symbol)
		emit("object."+test.name+".kind", uint8(objectType.kind))
		emit("object."+test.name+".expectedKind", uint8(test.kind))
		emit("object."+test.name+".flags", uint32(objectType.flags))
		emit("object."+test.name+".objectFlags", uint32(objectType.objectFlags))
		emit("object."+test.name+".symbolIdentity", objectType.symbol == symbol)
		emit("object."+test.name+".objectCast", objectType.AsObjectType() != nil)
		emit("object."+test.name+".structuredCast", objectType.AsStructuredType() != nil)
		emit("object."+test.name+".constrainedCast", objectType.AsConstrainedType() != nil)
	}
	emit("object.invalidPanic", oracleDidPanic(func() { _ = c.newObjectType(ObjectFlagsNone, nil) }))

	typeParameter := c.newTypeParameter(symbol)
	emit("typeParameter.flags", uint32(typeParameter.flags))
	emit("typeParameter.symbolIdentity", typeParameter.Symbol() == symbol)
	emit("typeParameter.castIdentity", typeParameter.AsTypeParameter().AsType() == typeParameter)
	emit("typeParameter.constrainedIdentity", unsafe.Pointer(typeParameter.AsConstrainedType()) == unsafe.Pointer(typeParameter.AsTypeParameter()))
	emit("typeParameter.structuredNil", oraclePointerNil(typeParameter.AsStructuredType()))
	emit("typeParameter.guard", typeParameter.IsTypeParameter())

	partA := c.newIntrinsicType(TypeFlagsString, "a")
	partB := c.newIntrinsicType(TypeFlagsNumber, "b")
	partC := c.newIntrinsicType(TypeFlagsBoolean, "c")
	input := []*Type{partA, partB}
	union := c.newUnionType(ObjectFlagsPrimitiveUnion, input)
	unionType := union.AsUnionType()
	input[0] = partC
	emit("union.flags", uint32(union.flags))
	emit("union.objectFlags", uint32(union.objectFlags))
	emit("union.copied", unionType.Types()[0] == partA && unionType.Types()[1] == partB)
	emit("union.distributedFirst", union.Distributed()[0] == partA)
	emit("union.originNil", oraclePointerNil(unionType.Origin()))
	nilUnion := c.newUnionType(ObjectFlagsNone, nil)
	emptyUnion := c.newUnionType(ObjectFlagsNone, []*Type{})
	emit("union.nilTypes", oracleSliceNil(nilUnion.AsUnionType().Types()))
	emit("union.emptyTypes", oracleSliceNil(emptyUnion.AsUnionType().Types()))
	emit("never.distributedNil", oracleSliceNil(c.newIntrinsicType(TypeFlagsNever, "never").Distributed()))
	stringParts := partA.Distributed()
	emit("single.distributedLength", len(stringParts))
	emit("single.distributedIdentity", len(stringParts) == 1 && stringParts[0] == partA)

	intersectionInput := []*Type{partA, partB}
	intersection := c.newIntersectionType(ObjectFlagsNone, intersectionInput)
	intersectionInput[1] = partC
	emit("intersection.flags", uint32(intersection.flags))
	emit("intersection.copied", intersection.AsIntersectionType().Types()[1] == partB)
	emit("intersection.guard", intersection.IsIntersection())

	indexedAccess := c.newIndexedAccessType(partA, partB, AccessFlagsPersistent)
	indexed := indexedAccess.AsIndexedAccessType()
	emit("indexedAccess.flags", uint32(indexedAccess.flags))
	emit("indexedAccess.objectIdentity", indexed.ObjectType() == partA)
	emit("indexedAccess.indexIdentity", indexed.IndexType() == partB)
	emit("indexedAccess.accessFlags", uint32(indexed.accessFlags))
	emit("indexedAccess.constrainedIdentity", unsafe.Pointer(indexedAccess.AsConstrainedType()) == unsafe.Pointer(indexed))

	indexType := c.newIndexType(partA, IndexFlagsStringsOnly)
	emit("index.flags", uint32(indexType.flags))
	emit("index.targetIdentity", indexType.Target() == partA)
	emit("index.guard", indexType.IsIndex())
	emit("index.castIdentity", indexType.AsIndexType().AsType() == indexType)

	templateTexts := []string{"", "_"}
	templateTypes := []*Type{partA}
	templateLiteral := c.newTemplateLiteralType(templateTexts, templateTypes)
	templateTypes[0] = partC
	emit("template.flags", uint32(templateLiteral.flags))
	emit("template.textsShared", templateLiteral.AsTemplateLiteralType().Texts()[1] == "_")
	emit("template.typesShared", templateLiteral.Types()[0] == partC)
	templateLiteral.AsTemplateLiteralType().Types()[0] = partB
	emit("template.inputShared", templateTypes[0] == partB)

	stringMapping := c.newStringMappingType(symbol, partA)
	emit("stringMapping.flags", uint32(stringMapping.flags))
	emit("stringMapping.symbolIdentity", stringMapping.Symbol() == symbol)
	emit("stringMapping.targetIdentity", stringMapping.Target() == partA)
	emit("stringMapping.stringLike", stringMapping.IsStringLike())

	substitution := c.newSubstitutionType(partA, partB)
	substitutionData := substitution.AsSubstitutionType()
	emit("substitution.flags", uint32(substitution.flags))
	emit("substitution.baseIdentity", substitutionData.BaseType() == partA)
	emit("substitution.constraintIdentity", substitutionData.SubstConstraint() == partB)

	interfaceType := c.newObjectType(ObjectFlagsInterface, nil).AsInterfaceType()
	p0 := c.newIntrinsicType(TypeFlagsAny, "p0")
	p1 := c.newIntrinsicType(TypeFlagsAny, "p1")
	p2 := c.newIntrinsicType(TypeFlagsAny, "p2")
	thisParam := c.newIntrinsicType(TypeFlagsAny, "this")
	interfaceType.allTypeParameters = []*Type{p0, p1, p2, thisParam}
	interfaceType.outerTypeParameterCount = 1
	interfaceType.thisType = thisParam
	emit("interface.outerLength", len(interfaceType.OuterTypeParameters()))
	emit("interface.outerIdentity", interfaceType.OuterTypeParameters()[0] == p0)
	emit("interface.localLength", len(interfaceType.LocalTypeParameters()))
	emit("interface.localIdentity", interfaceType.LocalTypeParameters()[0] == p1)
	emit("interface.parametersLength", len(interfaceType.TypeParameters()))
	emit("interface.parametersLast", interfaceType.TypeParameters()[1] == p2)
	emit("interface.thisIdentity", interfaceType.ThisType() == thisParam)
	emptyInterface := (&InterfaceType{}).AsInterfaceType()
	emit("interface.emptyOuterNil", oracleSliceNil(emptyInterface.OuterTypeParameters()))
	emit("interface.emptyLocalNil", oracleSliceNil(emptyInterface.LocalTypeParameters()))
	emit("interface.emptyParametersNil", oracleSliceNil(emptyInterface.TypeParameters()))

	tuple := c.newObjectType(ObjectFlagsTuple, nil).AsTupleType()
	tuple.elementInfos = []TupleElementInfo{
		{flags: ElementFlagsRequired},
		{flags: ElementFlagsOptional},
		{flags: ElementFlagsRest},
	}
	tuple.minLength = 2
	tuple.fixedLength = 2
	tuple.combinedFlags = ElementFlagsRequired | ElementFlagsOptional | ElementFlagsRest
	tuple.readonly = true
	elementFlags := tuple.ElementFlags()
	emit("tuple.fixedLength", tuple.FixedLength())
	emit("tuple.readonly", tuple.IsReadonly())
	emit("tuple.infoLength", len(tuple.ElementInfos()))
	emit("tuple.flags0", uint32(elementFlags[0]))
	emit("tuple.flags1", uint32(elementFlags[1]))
	emit("tuple.flags2", uint32(elementFlags[2]))
	emptyTuple := &TupleType{}
	emit("tuple.emptyFlagsNil", false)
	emit("tuple.emptyFlagsLength", len(emptyTuple.ElementFlags()))

	ref := c.newObjectType(ObjectFlagsReference|ObjectFlagsTuple, nil).AsTypeReference()
	ref.target = tuple.AsType()
	tupleRef := ref.AsType()
	emit("tupleRef.guard", tupleRef.IsTupleType())
	emit("tupleRef.targetIdentity", tupleRef.Target() == tuple.AsType())
	emit("tupleRef.targetTupleIdentity", tupleRef.TargetTupleType() == tuple)
	interfaceRef := c.newObjectType(ObjectFlagsReference, nil).AsTypeReference()
	interfaceRef.target = interfaceType.AsType()
	emit("interfaceRef.targetInterfaceIdentity", interfaceRef.AsType().TargetInterfaceType() == interfaceType)

	var valueLinks ValueSymbolLinks
	emit("valueLinks.initialExtraNil", valueLinks.extra == nil)
	valueLinks.setWriteType(c, nil)
	emit("valueLinks.nullWriteNoAlloc", valueLinks.extra == nil)
	valueLinks.setWriteType(c, partA)
	emit("valueLinks.writeIdentity", valueLinks.getWriteType() == partA)
	valueLinks.setNameType(c, partB)
	valueLinks.setContainingType(c, partC)
	emit("valueLinks.nameIdentity", valueLinks.getNameType() == partB)
	emit("valueLinks.containingIdentity", valueLinks.getContainingType() == partC)
	valueLinks.setWriteType(c, nil)
	emit("valueLinks.extraRetained", valueLinks.extra != nil)
	emit("valueLinks.writeCleared", valueLinks.getWriteType() == nil)

	var typeLinks TypeNodeLinks
	emit("typeLinks.initialNil", typeLinks.getOuterTypeParameters() == nil)
	typeLinks.setOuterTypeParameters(c, []*Type{})
	emit("typeLinks.emptyNonNil", typeLinks.getOuterTypeParameters() != nil)
	emit("typeLinks.emptyLength", len(typeLinks.getOuterTypeParameters()))
	typeLinks.setOuterTypeParameters(c, []*Type{partA})
	emit("typeLinks.identity", typeLinks.getOuterTypeParameters()[0] == partA)
	typeLinks.setOuterTypeParameters(c, nil)
	emit("typeLinks.resetNil", typeLinks.getOuterTypeParameters() == nil)

	var nilAlias *TypeAlias
	emit("alias.nilSymbol", nilAlias.Symbol() == nil)
	emit("alias.nilArguments", nilAlias.TypeArguments() == nil)
	aliasArgs := []*Type{partA}
	alias := &TypeAlias{symbol: symbol, typeArguments: aliasArgs}
	emit("alias.symbolIdentity", alias.Symbol() == symbol)
	emit("alias.argumentsIdentity", alias.TypeArguments()[0] == partA)

	predicate := NewTypePredicate(TypePredicateKindAssertsIdentifier, "value", 3, partA)
	emit("predicate.kind", int32(predicate.Kind()))
	emit("predicate.name", predicate.ParameterName())
	emit("predicate.index", predicate.ParameterIndex())
	emit("predicate.typeIdentity", predicate.Type() == partA)
	indexInfo := NewIndexInfo(partA, partB, true, nil)
	emit("indexInfo.keyIdentity", indexInfo.KeyType() == partA)
	emit("indexInfo.valueIdentity", indexInfo.ValueType() == partB)
	emit("indexInfo.readonly", indexInfo.IsReadonly())
	emit("indexInfo.declarationNil", oraclePointerNil(indexInfo.Declaration()))
	emit("indexInfo.indexSymbolNil", oraclePointerNil(indexInfo.indexSymbol))
	emit("indexInfo.componentsNil", oracleSliceNil(indexInfo.components))

	var nodeLinks NodeLinks
	emit("nodeLinks.flags", uint32(nodeLinks.flags))
	emit("nodeLinks.scopeChange", uint8(nodeLinks.declarationRequiresScopeChange))
	emit("nodeLinks.ambientReported", nodeLinks.hasReportedStatementInAmbientContext)
	var computedName ComputedNameNodeLinks
	emit("computedName.nameEmpty", computedName.name == "")
	var sourceLinks SourceFileLinks
	emit("sourceLinks.typeChecked", sourceLinks.typeChecked)
	emit("sourceLinks.namespaceEmpty", sourceLinks.localJsxNamespace == "" && sourceLinks.localJsxFragmentNamespace == "")
	var membersAndExports MembersAndExportsLinks
	emit("membersAndExports.slot0Nil", membersAndExports[MembersOrExportsResolutionKindResolvedExports] == nil)
	emit("membersAndExports.slot1Nil", membersAndExports[MembersOrExportsResolutionKindResolvedMembers] == nil)

	return append(append(append(append(append(append(append(lines, runPrimitiveTypeOracle()...), runUnionTypeOracle()...), runIntersectionTypeOracle()...), runReferenceAndParameterOracle()...), runMapperInstantiationOracle()...), runTypeParameterConstraintOracle()...), runDeferredTypeArgumentsOracle()...)
}

func initializePrimitiveOracle(c *Checker) {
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
	c.undefinedOrMissingType = c.missingType
	if !c.exactOptionalPropertyTypes {
		c.undefinedOrMissingType = c.undefinedType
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
	c.restrictiveMapper = newFunctionTypeMapper(c.restrictiveMapperWorker)
	c.permissiveMapper = newFunctionTypeMapper(c.permissiveMapperWorker)
	c.initializeClosures()
}

func runPrimitiveTypeOracle() []string {
	var lines []string
	emit := func(key string, value any) {
		lines = append(lines, fmt.Sprintf("%s\t%v", key, value))
	}

	emitPrimitiveInitialization := func(prefix string, strictNullChecks bool, exactOptionalPropertyTypes bool) {
		c := &Checker{
			strictNullChecks:          strictNullChecks,
			exactOptionalPropertyTypes: exactOptionalPropertyTypes,
		}
		initializePrimitiveOracle(c)
		emit(prefix+"count", c.TypeCount)
		emit(prefix+"any.id", uint32(c.anyType.id))
		emit(prefix+"any.name", c.anyType.AsIntrinsicType().IntrinsicName())
		emit(prefix+"any.flags", uint32(c.anyType.flags))
		emit(prefix+"auto.objectFlags", uint32(c.autoType.objectFlags))
		emit(prefix+"wildcardDistinct", c.wildcardType != c.anyType)
		emit(prefix+"blockedDistinct", c.blockedStringType != c.anyType)
		emit(prefix+"error.name", c.errorType.AsIntrinsicType().IntrinsicName())
		emit(prefix+"unresolved.name", c.unresolvedType.AsIntrinsicType().IntrinsicName())
		emit(prefix+"nonInferrableAny.objectFlags", uint32(c.nonInferrableAnyType.objectFlags))
		emit(prefix+"intrinsicMarker.name", c.intrinsicMarkerType.AsIntrinsicType().IntrinsicName())
		emit(prefix+"unknown.name", c.unknownType.AsIntrinsicType().IntrinsicName())
		emit(prefix+"undefined.name", c.undefinedType.AsIntrinsicType().IntrinsicName())
		emit(prefix+"undefinedWidening.same", c.undefinedWideningType == c.undefinedType)
		emit(prefix+"undefinedWidening.objectFlags", uint32(c.undefinedWideningType.objectFlags))
		emit(prefix+"missingDistinct", c.missingType != c.undefinedType)
		emit(prefix+"optionalDistinct", c.optionalType != c.undefinedType && c.optionalType != c.missingType)
		emit(prefix+"undefinedOrMissing.isMissing", c.undefinedOrMissingType == c.missingType)
		emit(prefix+"undefinedOrMissing.isUndefined", c.undefinedOrMissingType == c.undefinedType)
		emit(prefix+"null.name", c.nullType.AsIntrinsicType().IntrinsicName())
		emit(prefix+"nullWidening.same", c.nullWideningType == c.nullType)
		emit(prefix+"nullWidening.objectFlags", uint32(c.nullWideningType.objectFlags))
		emit(prefix+"string.name", c.stringType.AsIntrinsicType().IntrinsicName())
		emit(prefix+"number.name", c.numberType.AsIntrinsicType().IntrinsicName())
		emit(prefix+"bigint.name", c.bigintType.AsIntrinsicType().IntrinsicName())
		emit(prefix+"regularFalse.regularSelf", c.regularFalseType.AsLiteralType().regularType == c.regularFalseType)
		emit(prefix+"regularFalse.freshIdentity", c.regularFalseType.AsLiteralType().freshType == c.falseType)
		emit(prefix+"false.regularIdentity", c.falseType.AsLiteralType().regularType == c.regularFalseType)
		emit(prefix+"false.freshSelf", c.falseType.AsLiteralType().freshType == c.falseType)
		emit(prefix+"regularTrue.regularSelf", c.regularTrueType.AsLiteralType().regularType == c.regularTrueType)
		emit(prefix+"regularTrue.freshIdentity", c.regularTrueType.AsLiteralType().freshType == c.trueType)
		emit(prefix+"true.regularIdentity", c.trueType.AsLiteralType().regularType == c.regularTrueType)
		emit(prefix+"true.freshSelf", c.trueType.AsLiteralType().freshType == c.trueType)
		emit(prefix+"boolean.flags", uint32(c.booleanType.flags))
		emit(prefix+"boolean.objectFlags", uint32(c.booleanType.objectFlags))
		emit(prefix+"boolean.typeCount", len(c.booleanType.Types()))
		emit(prefix+"boolean.firstFalse", c.booleanType.Types()[0] == c.regularFalseType)
		emit(prefix+"boolean.secondTrue", c.booleanType.Types()[1] == c.regularTrueType)
		emit(prefix+"esSymbol.name", c.esSymbolType.AsIntrinsicType().IntrinsicName())
		emit(prefix+"void.name", c.voidType.AsIntrinsicType().IntrinsicName())
		emit(prefix+"never.name", c.neverType.AsIntrinsicType().IntrinsicName())
		emit(prefix+"silentNever.objectFlags", uint32(c.silentNeverType.objectFlags))
		emit(prefix+"neverVariantsDistinct", c.neverType != c.silentNeverType && c.neverType != c.implicitNeverType && c.neverType != c.unreachableNeverType && c.silentNeverType != c.implicitNeverType && c.implicitNeverType != c.unreachableNeverType)
		emit(prefix+"nonPrimitive.name", c.nonPrimitiveType.AsIntrinsicType().IntrinsicName())
		emit(prefix+"nonPrimitive.flags", uint32(c.nonPrimitiveType.flags))
		emit(prefix+"uniqueLiteral.flags", uint32(c.uniqueLiteralType.flags))
		emit(prefix+"uniqueLiteral.distinct", c.uniqueLiteralType != c.neverType)
		emit(prefix+"emptyString.identity", c.emptyStringType == c.stringLiteralTypes[""])
		emit(prefix+"emptyString.value", c.emptyStringType.AsLiteralType().Value() == "")
		emit(prefix+"zero.identity", c.zeroType == c.numberLiteralTypes[0])
		emit(prefix+"zeroBigInt.identity", c.zeroBigIntType == c.bigintLiteralTypes[jsnum.PseudoBigInt{}])
		emit(prefix+"stringCacheSize", len(c.stringLiteralTypes))
		emit(prefix+"numberCacheSize", len(c.numberLiteralTypes))
		emit(prefix+"bigintCacheSize", len(c.bigintLiteralTypes))
	}

	emitPrimitiveInitialization("primitive.strict.", true, true)
	emitPrimitiveInitialization("primitive.loose.", false, false)

	c := &Checker{strictNullChecks: true, exactOptionalPropertyTypes: false}
	initializePrimitiveOracle(c)

	s1 := c.getStringLiteralType("a\"b")
	s2 := c.getStringLiteralType("a\"b")
	s3 := c.getStringLiteralType("ab")
	emit("intern.string.identity", s1 == s2)
	emit("intern.string.distinct", s1 != s3)
	emit("intern.string.cacheSize", len(c.stringLiteralTypes))
	emit("intern.string.flags", uint32(s1.flags))
	emit("intern.string.value", getStringLiteralValue(s1))
	emit("intern.string.regularSelf", s1.AsLiteralType().regularType == s1)
	emit("intern.string.freshNil", s1.AsLiteralType().freshType == nil)

	symbol := ast.NewSymbol()
	s1.symbol = symbol
	freshString := c.getFreshTypeOfLiteralType(s1)
	freshStringAgain := c.getFreshTypeOfLiteralType(s1)
	emit("fresh.string.identity", freshString == freshStringAgain)
	emit("fresh.string.distinctFromRegular", freshString != s1)
	emit("fresh.string.symbolIdentity", freshString.symbol == symbol)
	emit("fresh.string.flags", uint32(freshString.flags))
	emit("fresh.string.regularIdentity", freshString.AsLiteralType().regularType == s1)
	emit("fresh.string.freshSelf", freshString.AsLiteralType().freshType == freshString)
	emit("fresh.string.regularFreshBacklink", s1.AsLiteralType().freshType == freshString)
	emit("fresh.string.onFreshIdentity", c.getFreshTypeOfLiteralType(freshString) == freshString)
	emit("fresh.string.nonFreshableIdentity", c.getFreshTypeOfLiteralType(c.anyType) == c.anyType)
	emit("fresh.string.guardRegular", isFreshLiteralType(s1))
	emit("fresh.string.guardFresh", isFreshLiteralType(freshString))
	emit("fresh.string.guardPrimitive", isFreshLiteralType(c.stringType))
	emit("regular.string.identity", c.getRegularTypeOfLiteralType(freshString) == s1)
	emit("regular.string.regularIdentity", c.getRegularTypeOfLiteralType(s1) == s1)
	emit("regular.string.nonFreshableIdentity", c.getRegularTypeOfLiteralType(c.anyType) == c.anyType)
	emit("widen.string.fresh", c.getWidenedLiteralType(freshString) == c.stringType)
	emit("widen.string.regular", c.getWidenedLiteralType(s1) == s1)
	emit("widen.string.primitive", c.getWidenedLiteralType(c.anyType) == c.anyType)

	zeroAgain := c.getNumberLiteralType(0)
	negativeZero := c.getNumberLiteralType(jsnum.Number(math.Copysign(0, -1)))
	one := c.getNumberLiteralType(1.5)
	oneAgain := c.getNumberLiteralType(1.5)
	emit("intern.number.zeroIdentity", zeroAgain == c.zeroType)
	emit("intern.number.negativeZeroIdentity", negativeZero == c.zeroType)
	emit("intern.number.identity", one == oneAgain)
	emit("intern.number.distinct", one != c.zeroType)
	emit("intern.number.cacheSize", len(c.numberLiteralTypes))
	emit("intern.number.flags", uint32(one.flags))
	emit("intern.number.value", getNumberLiteralValue(one) == 1.5)
	nan1 := c.getNumberLiteralType(jsnum.Number(math.NaN()))
	nan2 := c.getNumberLiteralType(jsnum.Number(math.NaN()))
	emit("intern.nan.identity", nan1 == nan2)
	emit("intern.nan.distinct", nan1 != c.zeroType)
	emit("intern.nan.cacheSizeUnchanged", len(c.numberLiteralTypes))
	emit("intern.nan.isNaN", getNumberLiteralValue(nan1).IsNaN())
	emit("intern.nan.regularSelf", nan1.AsLiteralType().regularType == nan1)
	freshOne := c.getFreshTypeOfLiteralType(one)
	emit("widen.number.fresh", c.getWidenedLiteralType(freshOne) == c.numberType)
	freshNan := c.getFreshTypeOfLiteralType(nan1)
	emit("widen.nan.fresh", c.getWidenedLiteralType(freshNan) == c.numberType)

	canonicalBigInt := jsnum.PseudoBigInt{Negative: true, Base10Value: "16"}
	parsedBigInt := c.parseBigIntLiteralType("-0x10")
	directBigInt := c.getBigIntLiteralType(canonicalBigInt)
	emit("intern.bigint.parseIdentity", parsedBigInt == directBigInt)
	emit("intern.bigint.zeroIdentity", c.getBigIntLiteralType(jsnum.PseudoBigInt{}) == c.zeroBigIntType)
	emit("intern.bigint.cacheSize", len(c.bigintLiteralTypes))
	emit("intern.bigint.value", getBigIntLiteralValue(parsedBigInt) == canonicalBigInt)
	freshBigInt := c.getFreshTypeOfLiteralType(parsedBigInt)
	emit("widen.bigint.fresh", c.getWidenedLiteralType(freshBigInt) == c.bigintType)

	plainE := c.getStringLiteralType("E")
	plainFive := c.getNumberLiteralType(5)
	enumSymbol1 := ast.NewSymbol()
	enumSymbol2 := ast.NewSymbol()
	memberSymbol1 := ast.NewSymbol()
	memberSymbol2 := ast.NewSymbol()
	enumString1 := c.getEnumLiteralType("E", enumSymbol1, memberSymbol1)
	enumString2 := c.getEnumLiteralType("E", enumSymbol1, memberSymbol2)
	enumStringOther := c.getEnumLiteralType("E", enumSymbol2, memberSymbol2)
	emit("intern.enumString.identity", enumString1 == enumString2)
	emit("intern.enumString.otherEnumDistinct", enumString1 != enumStringOther)
	emit("intern.enumString.flags", uint32(enumString1.flags))
	emit("intern.enumString.firstSymbol", enumString1.symbol == memberSymbol1)
	emit("intern.enumString.cachedFirstSymbol", enumString2.symbol == memberSymbol1)
	emit("intern.enumString.matchingPlain", c.getMatchingNonEnumLiteral(enumString1) == plainE)
	missingEnumString := c.getEnumLiteralType("missing", enumSymbol1, memberSymbol1)
	emit("intern.enumString.missingPlainNil", oraclePointerNil(c.getMatchingNonEnumLiteral(missingEnumString)))
	enumNumber1 := c.getEnumLiteralType(jsnum.Number(5), enumSymbol1, memberSymbol1)
	enumNumber2 := c.getEnumLiteralType(jsnum.Number(5), enumSymbol1, memberSymbol2)
	emit("intern.enumNumber.identity", enumNumber1 == enumNumber2)
	emit("intern.enumNumber.flags", uint32(enumNumber1.flags))
	emit("intern.enumNumber.matchingPlain", c.getMatchingNonEnumLiteral(enumNumber1) == plainFive)
	enumNan1 := c.getEnumLiteralType(jsnum.Number(math.NaN()), enumSymbol1, memberSymbol1)
	enumNan2 := c.getEnumLiteralType(jsnum.Number(math.NaN()), enumSymbol1, memberSymbol2)
	enumNanOther := c.getEnumLiteralType(jsnum.Number(math.NaN()), enumSymbol2, memberSymbol2)
	emit("intern.enumNaN.identity", enumNan1 == enumNan2)
	emit("intern.enumNaN.otherEnumDistinct", enumNan1 != enumNanOther)
	emit("intern.enumNaN.matchingPlainNil", c.getMatchingNonEnumLiteral(enumNan1) == nil)
	emit("intern.enumNaN.naNCacheSize", len(c.enumNaNLiteralTypes))
	emit("intern.enum.normalCacheSize", len(c.enumLiteralTypes))
	emit("intern.enum.invalidPanic", oracleDidPanic(func() { _ = c.getEnumLiteralType(true, enumSymbol1, memberSymbol1) }))
	emit("intern.enum.noSymbolMatchingNil", c.getMatchingNonEnumLiteral(s1) == nil)
	emit("value.stringInvalidPanic", oracleDidPanic(func() { _ = getStringLiteralValue(one) }))
	emit("value.numberInvalidPanic", oracleDidPanic(func() { _ = getNumberLiteralValue(s1) }))
	emit("value.bigintInvalidPanic", oracleDidPanic(func() { _ = getBigIntLiteralValue(s1) }))
	emit("value.booleanInvalidPanic", oracleDidPanic(func() { _ = getBooleanLiteralValue(s1) }))

	unitUnion := &UnionType{}
	c.newType(TypeFlagsUnion, ObjectFlagsNone, unionTypeAsType(unitUnion), typeKindUnion)
	unitUnion.types = []*Type{s1, one}
	primitiveUnion := &UnionType{}
	c.newType(TypeFlagsUnion, ObjectFlagsNone, unionTypeAsType(primitiveUnion), typeKindUnion)
	primitiveUnion.types = []*Type{c.stringType, one}
	enumUnion := &UnionType{}
	c.newType(TypeFlagsUnion|TypeFlagsEnumLiteral, ObjectFlagsNone, unionTypeAsType(enumUnion), typeKindUnion)
	enumUnion.types = []*Type{c.stringType}
	emit("literalType.boolean", isLiteralType(c.booleanType))
	emit("literalType.stringLiteral", isLiteralType(s1))
	emit("literalType.primitive", isLiteralType(c.stringType))
	emit("literalType.unitUnion", isLiteralType(unionTypeAsType(unitUnion)))
	emit("literalType.primitiveUnion", isLiteralType(unionTypeAsType(primitiveUnion)))
	emit("literalType.enumFlaggedUnion", isLiteralType(unionTypeAsType(enumUnion)))
	emit("unit.stringLiteral", isUnitType(s1))
	emit("unit.stringPrimitive", isUnitType(c.stringType))
	emit("neither.literal", isNeitherUnitTypeNorNever(s1))
	emit("neither.never", isNeitherUnitTypeNorNever(c.neverType))
	emit("neither.primitive", isNeitherUnitTypeNorNever(c.stringType))
	intersection := c.newIntersectionType(ObjectFlagsNone, []*Type{c.stringType, s1})
	emit("extract.intersectionUnit", c.extractUnitType(intersection) == s1)
	primitiveIntersection := c.newIntersectionType(ObjectFlagsNone, []*Type{c.stringType, c.numberType})
	emit("extract.primitiveIntersectionSelf", c.extractUnitType(primitiveIntersection) == primitiveIntersection)

	templateType := c.newIntrinsicType(TypeFlagsTemplateLiteral, "template")
	stringMappingType := c.newIntrinsicType(TypeFlagsStringMapping, "mapping")
	enumType := c.newIntrinsicType(TypeFlagsEnum|TypeFlagsNumberLiteral, "enum")
	enumNumberLiteralLike := c.newIntrinsicType(TypeFlagsEnumLiteral|TypeFlagsNumberLiteral, "enumLiteral")
	emit("base.string", c.getBaseTypeOfLiteralType(s1) == c.stringType)
	emit("base.number", c.getBaseTypeOfLiteralType(one) == c.numberType)
	emit("base.bigint", c.getBaseTypeOfLiteralType(parsedBigInt) == c.bigintType)
	emit("base.boolean", c.getBaseTypeOfLiteralType(c.falseType) == c.booleanType)
	emit("base.template", c.getBaseTypeOfLiteralType(templateType) == c.stringType)
	emit("base.stringMapping", c.getBaseTypeOfLiteralType(stringMappingType) == c.stringType)
	emit("base.unchanged", c.getBaseTypeOfLiteralType(c.anyType) == c.anyType)
	emit("compare.string", c.getBaseTypeOfLiteralTypeForComparison(s1) == c.stringType)
	emit("compare.enumNumber", c.getBaseTypeOfLiteralTypeForComparison(enumType) == c.numberType)
	emit("compare.enumNumberLiteral", c.getBaseTypeOfLiteralTypeForComparison(enumNumberLiteralLike) == c.numberType)
	emit("compare.bigint", c.getBaseTypeOfLiteralTypeForComparison(parsedBigInt) == c.bigintType)
	emit("compare.boolean", c.getBaseTypeOfLiteralTypeForComparison(c.falseType) == c.booleanType)

	unique := c.newUniqueESSymbolType(ast.NewSymbol(), "unique")
	wideUnique := c.getWidenedUniqueESSymbolType(unique)
	emit("widen.uniqueSymbol", wideUnique == c.esSymbolType)
	emit("widen.uniqueSymbol.nonUniqueUnchanged", c.getWidenedUniqueESSymbolType(s1) == s1)
	freshBooleanFalse := c.getFreshTypeOfLiteralType(c.regularFalseType)
	freshBooleanTrue := c.getFreshTypeOfLiteralType(c.regularTrueType)
	emit("widen.boolean.false", c.getWidenedLiteralType(freshBooleanFalse) == c.booleanType)
	emit("widen.boolean.true", c.getWidenedLiteralType(freshBooleanTrue) == c.booleanType)
	emit("widen.boolean.regularFalseUnchanged", c.getWidenedLiteralType(c.regularFalseType) == c.regularFalseType)
	emit("widen.boolean.regularTrueUnchanged", c.getWidenedLiteralType(c.regularTrueType) == c.regularTrueType)
	emit("regular.boolean.false", c.getRegularTypeOfLiteralType(c.falseType) == c.regularFalseType)
	emit("regular.boolean.true", c.getRegularTypeOfLiteralType(c.trueType) == c.regularTrueType)

	return lines
}

func unionTypeAsType(union *UnionType) *Type {
	return (*Type)(unsafe.Pointer(union))
}

func oracleSign(value int) string {
	if value < 0 {
		return "-1"
	}
	if value > 0 {
		return "1"
	}
	return "0"
}

func runUnionTypeOracle() []string {
	var lines []string
	emit := func(key string, value any) {
		lines = append(lines, fmt.Sprintf("%s\t%v", key, value))
	}

	c := &Checker{strictNullChecks: true, exactOptionalPropertyTypes: false}
	initializePrimitiveOracle(c)
	c.compareSymbols = c.compareSymbolsWorker
	emit("union.init.cacheSize", len(c.unionTypes))
	emit("union.boolean.cacheIdentity", c.getUnionType([]*Type{c.regularFalseType, c.regularTrueType}) == c.booleanType)
	emit("union.boolean.reversedIdentity", c.getUnionType([]*Type{c.regularTrueType, c.regularFalseType}) == c.booleanType)
	emit("union.empty.nilNever", c.getUnionType(nil) == c.neverType)
	emit("union.empty.sliceNever", c.getUnionType([]*Type{}) == c.neverType)
	emit("union.single.identity", c.getUnionType([]*Type{c.stringType}) == c.stringType)
	emit("union.never.only", c.getUnionType([]*Type{c.neverType}) == c.neverType)
	emit("union.never.removed", c.getUnionType([]*Type{c.stringType, c.neverType}) == c.stringType)

	sA := c.getStringLiteralType("a")
	sB := c.getStringLiteralType("b")
	n10 := c.getNumberLiteralType(10)
	n2 := c.getNumberLiteralType(2)
	bigTen := c.getBigIntLiteralType(jsnum.PseudoBigInt{Base10Value: "10"})
	bigNegTwo := c.getBigIntLiteralType(jsnum.PseudoBigInt{Negative: true, Base10Value: "2"})
	combinedInput := []*Type{sB, n10, sA, n2, bigTen, bigNegTwo, c.regularFalseType, c.regularTrueType}
	combined := c.getUnionType(combinedInput)
	combinedTypes := combined.Types()
	emit("union.combined.count", len(combinedTypes))
	emit("union.combined.flags", uint32(combined.flags))
	emit("union.combined.objectFlags", uint32(combined.objectFlags))
	for index, constituent := range combinedTypes {
		emit(fmt.Sprintf("union.combined.%d.id", index), uint32(constituent.id))
		emit(fmt.Sprintf("union.combined.%d.flags", index), uint32(constituent.flags))
	}
	combinedInput[0] = c.neverType
	emit("union.combined.ownsArray", combined.Types()[0] == sA)
	combinedReversed := []*Type{c.regularTrueType, c.regularFalseType, bigNegTwo, bigTen, n2, n10, sA, sB}
	emit("union.combined.reversedIdentity", c.getUnionType(combinedReversed) == combined)
	emit("union.combined.duplicateIdentity", c.getUnionType([]*Type{sA, n2, sA, c.regularFalseType, bigTen, bigNegTwo, sB, n10, n2}) == combined)
	emit("union.duplicate.single", c.getUnionType([]*Type{sA, sA}) == sA)

	inner := c.getUnionType([]*Type{sA, n2})
	flattened := c.getUnionType([]*Type{inner, bigTen, c.regularFalseType})
	flattenedDirect := c.getUnionType([]*Type{sA, n2, bigTen, c.regularFalseType})
	emit("union.flatten.identity", flattened == flattenedDirect)
	emit("union.flatten.count", len(flattened.Types()))

	emit("union.redundant.stringFirst", c.getUnionType([]*Type{c.stringType, sA}) == c.stringType)
	emit("union.redundant.stringLast", c.getUnionType([]*Type{sA, c.stringType}) == c.stringType)
	emit("union.redundant.number", c.getUnionType([]*Type{c.numberType, n10}) == c.numberType)
	emit("union.redundant.bigint", c.getUnionType([]*Type{c.bigintType, bigTen}) == c.bigintType)
	uniqueForUnion := c.newUniqueESSymbolType(ast.NewSymbol(), "u")
	emit("union.redundant.uniqueSymbol", c.getUnionType([]*Type{c.esSymbolType, uniqueForUnion}) == c.esSymbolType)
	freshA := c.getFreshTypeOfLiteralType(sA)
	emit("union.redundant.freshRegular", c.getUnionType([]*Type{sA, freshA}) == sA)
	emit("union.redundant.freshFirst", c.getUnionType([]*Type{freshA, sA}) == sA)
	emit("union.redundant.booleanFresh", c.getUnionType([]*Type{c.regularFalseType, c.falseType}) == c.regularFalseType)

	withoutMissing := c.getUnionType([]*Type{c.undefinedType, c.stringType})
	withMissing := c.getUnionType([]*Type{c.missingType, c.undefinedType, c.stringType})
	emit("union.missing.identity", withMissing == withoutMissing)
	emit("union.missing.count", len(withMissing.Types()))
	emit("union.missing.firstUndefined", withMissing.Types()[0] == c.undefinedType)

	emit("union.absorb.any", c.getUnionType([]*Type{c.stringType, c.anyType}) == c.anyType)
	emit("union.absorb.unknown", c.getUnionType([]*Type{c.unknownType, c.numberType}) == c.unknownType)
	emit("union.absorb.autoAny", c.getUnionType([]*Type{c.stringType, c.autoType}) == c.anyType)
	emit("union.absorb.wildcard", c.getUnionType([]*Type{c.stringType, c.wildcardType}) == c.wildcardType)
	emit("union.absorb.error", c.getUnionType([]*Type{c.errorType, c.stringType}) == c.errorType)

	noReduction := c.getUnionTypeEx([]*Type{c.anyType, c.stringType}, UnionReductionNone, nil, nil)
	emit("union.noReduction.anyKept", len(noReduction.Types()) == 2)
	emit("union.noReduction.firstAny", noReduction.Types()[0] == c.anyType)
	emit("union.noReduction.neverStillDropped", c.getUnionTypeEx([]*Type{c.stringType, c.neverType}, UnionReductionNone, nil, nil) == c.stringType)

	stringNumber := c.getUnionType([]*Type{c.stringType, c.numberType})
	emit("union.stringNumber.flags", uint32(stringNumber.flags))
	emit("union.stringNumber.objectFlags", uint32(stringNumber.objectFlags))
	emit("union.stringNumber.count", len(stringNumber.Types()))
	undefString := c.getUnionType([]*Type{c.undefinedType, c.stringType})
	emit("union.undefString.objectFlags", uint32(undefString.objectFlags))
	emit("union.undefString.flags", uint32(undefString.flags))
	voidUndefined := c.getUnionType([]*Type{c.voidType, c.undefinedType})
	emit("union.voidUndefined.objectFlags", uint32(voidUndefined.objectFlags))
	emit("union.voidUndefined.count", len(voidUndefined.Types()))
	stringNumberIntersection := c.newIntersectionType(ObjectFlagsNone, []*Type{c.stringType, c.numberType})
	withIntersection := c.getUnionType([]*Type{c.stringType, stringNumberIntersection})
	emit("union.intersection.objectFlags", uint32(withIntersection.objectFlags))
	emit("union.intersection.count", len(withIntersection.Types()))

	beforeCacheSize := len(c.unionTypes)
	unionWithBoolean := c.getUnionType([]*Type{stringNumber, c.booleanType})
	unionWithBooleanAgain := c.getUnionType([]*Type{c.booleanType, stringNumber})
	emit("union.ofUnion.identity", unionWithBoolean == unionWithBooleanAgain)
	emit("union.ofUnion.cacheSize", len(c.unionOfUnionTypes) - 0)
	afterFirstCacheSize := len(c.unionTypes)
	_ = c.getUnionType([]*Type{stringNumber, c.booleanType})
	emit("union.cache.repeatStable", len(c.unionTypes) == afterFirstCacheSize)
	_ = beforeCacheSize

	var zeroKey CacheHashKey
	listKey1 := getTypeListKey([]*Type{sA, n2})
	listKey2 := getTypeListKey([]*Type{sA, n2})
	listKeyOtherOrder := getTypeListKey([]*Type{n2, sA})
	emptyKey := getTypeListKey([]*Type{})
	nilKey := getTypeListKey(nil)
	emit("key.zero", zeroKey.IsZero())
	emit("key.emptyNotZero", emptyKey.IsZero())
	emit("key.nilEmptySame", nilKey == emptyKey)
	emit("key.listSame", listKey1 == listKey2)
	emit("key.listOrderDiffers", listKey1 != listKeyOtherOrder)
	emit("key.unionNilOriginDiffers", getUnionKey([]*Type{sA, n2}, nil, nil) != getUnionKey([]*Type{sA, n2}, stringNumber, nil))
	aliasSymbol := ast.NewSymbol()
	aliasArgs := []*Type{sA}
	alias1 := &TypeAlias{symbol: aliasSymbol, typeArguments: aliasArgs}
	alias2 := &TypeAlias{symbol: aliasSymbol, typeArguments: []*Type{sA}}
	aliasOther := &TypeAlias{symbol: aliasSymbol, typeArguments: []*Type{n2}}
	emit("key.aliasSame", getAliasKey(alias1) == getAliasKey(alias2))
	emit("key.aliasArgsDiffer", getAliasKey(alias1) != getAliasKey(aliasOther))
	emit("key.aliasNilDiffers", getAliasKey(nil) != getAliasKey(alias1))
	emit("key.unionAliasSame", getUnionKey([]*Type{sA, n2}, nil, alias1) == getUnionKey([]*Type{sA, n2}, nil, alias2))

	emit("compare.stringVsNumber", oracleSign(CompareTypes(sA, n2)))
	emit("compare.stringValue", oracleSign(CompareTypes(sA, sB)))
	emit("compare.stringValueReverse", oracleSign(CompareTypes(sB, sA)))
	emit("compare.numberValue", oracleSign(CompareTypes(n2, n10)))
	emit("compare.numberValueReverse", oracleSign(CompareTypes(n10, n2)))
	emit("compare.bigintValue", oracleSign(CompareTypes(bigNegTwo, bigTen)))
	emit("compare.booleanValue", oracleSign(CompareTypes(c.regularFalseType, c.regularTrueType)))
	emit("compare.booleanReverse", oracleSign(CompareTypes(c.regularTrueType, c.regularFalseType)))
	emit("compare.identity", oracleSign(CompareTypes(sA, sA)))
	emit("compare.nullBeforeString", oracleSign(CompareTypes(nil, sA)))

	{
		deferredCompare := &Checker{strictNullChecks: true, exactOptionalPropertyTypes: false}
		initializePrimitiveOracle(deferredCompare)
		deferredCompare.compareSymbols = deferredCompare.compareSymbolsWorker
		deferredTarget := deferredCompare.newObjectType(ObjectFlagsInterface, nil)
		deferredTarget.AsInterfaceType().instantiations = make(map[CacheHashKey]*Type)
		mapperLitA := deferredCompare.getStringLiteralType("a")
		mapperLitB := deferredCompare.getStringLiteralType("b")
		mapperLitC := deferredCompare.getStringLiteralType("c")
		simpleAC := newSimpleTypeMapper(mapperLitA, mapperLitC)
		simpleBA := newSimpleTypeMapper(mapperLitB, mapperLitA)
		simpleAB := newSimpleTypeMapper(mapperLitA, mapperLitB)

		deferredFactory := ast.NewNodeFactory(ast.NodeFactoryHooks{})
		deferredFileNode1 := deferredFactory.NewSourceFile(ast.SourceFileParseOptions{}, "first", nil, nil)
		deferredFileNode2 := deferredFactory.NewSourceFile(ast.SourceFileParseOptions{}, "second", nil, nil)
		deferredFile1 := deferredFileNode1.AsSourceFile()
		deferredFile2 := deferredFileNode2.AsSourceFile()
		deferredCompare.fileIndexMap = map[*ast.SourceFile]int{
			deferredFile1: 2,
			deferredFile2: 7,
		}

		deferredNodeEarly := deferredFactory.NewIdentifier("earlyNode")
		deferredNodeEarly.Parent = deferredFileNode1
		deferredNodeEarly.Loc = core.NewTextRange(10, 19)
		deferredNodeLate := deferredFactory.NewIdentifier("lateNode")
		deferredNodeLate.Parent = deferredFileNode1
		deferredNodeLate.Loc = core.NewTextRange(40, 48)
		createdEarlyAtLateNode := deferredCompare.createDeferredTypeReference(
			deferredTarget,
			deferredNodeLate,
			simpleAC,
			nil,
		)
		createdLateAtEarlyNode := deferredCompare.createDeferredTypeReference(
			deferredTarget,
			deferredNodeEarly,
			simpleBA,
			nil,
		)
		emit("compare.deferred.nodePositionDelta", CompareTypes(
			createdEarlyAtLateNode,
			createdLateAtEarlyNode,
		))
		emit("compare.deferred.nodePositionReverseDelta", CompareTypes(
			createdLateAtEarlyNode,
			createdEarlyAtLateNode,
		))
		deferredUnion := deferredCompare.getUnionTypeEx(
			[]*Type{createdEarlyAtLateNode, createdLateAtEarlyNode},
			UnionReductionNone,
			nil,
			nil,
		)
		deferredUnionReversed := deferredCompare.getUnionTypeEx(
			[]*Type{createdLateAtEarlyNode, createdEarlyAtLateNode},
			UnionReductionNone,
			nil,
			nil,
		)
		emit("compare.deferred.unionIdentity", deferredUnion == deferredUnionReversed)
		emit("compare.deferred.unionCount", len(deferredUnion.Types()))
		emit("compare.deferred.unionFirstEarlierNode", deferredUnion.Types()[0] == createdLateAtEarlyNode)
		emit("compare.deferred.unionSecondLaterNode", deferredUnion.Types()[1] == createdEarlyAtLateNode)
		emit("compare.deferred.repeatStable",
			oracleSign(CompareTypes(createdEarlyAtLateNode, createdLateAtEarlyNode)) == "1" &&
				oracleSign(CompareTypes(createdEarlyAtLateNode, createdLateAtEarlyNode)) == "1")

		eagerReference := deferredCompare.createTypeReference(deferredTarget, []*Type{mapperLitA})
		emit("compare.deferred.vsEager", oracleSign(CompareTypes(
			createdEarlyAtLateNode,
			eagerReference,
		)))
		emit("compare.deferred.vsEagerReverse", oracleSign(CompareTypes(
			eagerReference,
			createdEarlyAtLateNode,
		)))

		crossNodeFile1 := deferredFactory.NewIdentifier("crossFileFirst")
		crossNodeFile1.Parent = deferredFileNode1
		crossNodeFile1.Loc = core.NewTextRange(100, 114)
		crossNodeFile2 := deferredFactory.NewIdentifier("crossFileSecond")
		crossNodeFile2.Parent = deferredFileNode2
		crossNodeFile2.Loc = core.NewTextRange(5, 20)
		crossReferenceFile1 := deferredCompare.createDeferredTypeReference(
			deferredTarget,
			crossNodeFile1,
			simpleBA,
			nil,
		)
		crossReferenceFile2 := deferredCompare.createDeferredTypeReference(
			deferredTarget,
			crossNodeFile2,
			simpleAC,
			nil,
		)
		emit("compare.deferred.crossFileIndexDelta", CompareTypes(
			crossReferenceFile1,
			crossReferenceFile2,
		))
		emit("compare.deferred.crossFileIndexReverseDelta", CompareTypes(
			crossReferenceFile2,
			crossReferenceFile1,
		))
		crossUnion := deferredCompare.getUnionTypeEx(
			[]*Type{crossReferenceFile2, crossReferenceFile1},
			UnionReductionNone,
			nil,
			nil,
		)
		crossUnionReversed := deferredCompare.getUnionTypeEx(
			[]*Type{crossReferenceFile1, crossReferenceFile2},
			UnionReductionNone,
			nil,
			nil,
		)
		emit("compare.deferred.crossFileUnionIdentity", crossUnion == crossUnionReversed)
		emit("compare.deferred.crossFileUnionFirst", crossUnion.Types()[0] == crossReferenceFile1)
		emit("compare.deferred.crossFileUnionSecond", crossUnion.Types()[1] == crossReferenceFile2)

		nestedParent1 := deferredFactory.NewIdentifier("nestedParentFirst")
		nestedParent1.Parent = deferredFileNode1
		nestedParent2 := deferredFactory.NewIdentifier("nestedParentSecond")
		nestedParent2.Parent = deferredFileNode1
		nestedNodeEarly := deferredFactory.NewIdentifier("nestedEarly")
		nestedNodeEarly.Parent = nestedParent1
		nestedNodeEarly.Loc = core.NewTextRange(20, 31)
		nestedNodeLate := deferredFactory.NewIdentifier("nestedLate")
		nestedNodeLate.Parent = nestedParent2
		nestedNodeLate.Loc = core.NewTextRange(80, 90)
		nestedReferenceEarly := deferredCompare.createDeferredTypeReference(
			deferredTarget,
			nestedNodeEarly,
			simpleBA,
			nil,
		)
		nestedReferenceLate := deferredCompare.createDeferredTypeReference(
			deferredTarget,
			nestedNodeLate,
			simpleAC,
			nil,
		)
		emit("compare.deferred.sameFileNestedParentDelta", CompareTypes(
			nestedReferenceEarly,
			nestedReferenceLate,
		))
		emit("compare.deferred.sameFileNestedParentReverseDelta", CompareTypes(
			nestedReferenceLate,
			nestedReferenceEarly,
		))

		unindexedDeferred := &Checker{strictNullChecks: true, exactOptionalPropertyTypes: false}
		initializePrimitiveOracle(unindexedDeferred)
		unindexedDeferred.compareSymbols = unindexedDeferred.compareSymbolsWorker
		unindexedTarget := unindexedDeferred.newObjectType(ObjectFlagsInterface, nil)
		unindexedFirst := unindexedDeferred.createDeferredTypeReference(
			unindexedTarget,
			crossNodeFile1,
			nil,
			nil,
		)
		unindexedSecond := unindexedDeferred.createDeferredTypeReference(
			unindexedTarget,
			crossNodeFile2,
			nil,
			nil,
		)
		emit("compare.deferred.unindexedFilesIdOrder", oracleSign(CompareTypes(
			unindexedFirst,
			unindexedSecond,
		)))
		emit("compare.deferred.unindexedFilesReverseOrder", oracleSign(CompareTypes(
			unindexedSecond,
			unindexedFirst,
		)))

		sharedMapperNode := deferredFactory.NewIdentifier("sharedMapperNode")
		sharedMapperNode.Parent = deferredFileNode1
		sharedMapperNode.Loc = core.NewTextRange(12, 28)
		noMapperFirst := deferredCompare.createDeferredTypeReference(
			deferredTarget,
			sharedMapperNode,
			nil,
			nil,
		)
		mapperACReference := deferredCompare.createDeferredTypeReference(
			deferredTarget,
			sharedMapperNode,
			simpleAC,
			nil,
		)
		noMapperSecond := deferredCompare.createDeferredTypeReference(
			deferredTarget,
			sharedMapperNode,
			nil,
			nil,
		)
		emit("compare.mapper.nonNilBeforeNil", oracleSign(CompareTypes(
			mapperACReference,
			noMapperFirst,
		)))
		emit("compare.mapper.nonNilBeforeNilReverse", oracleSign(CompareTypes(
			noMapperFirst,
			mapperACReference,
		)))
		emit("compare.mapper.bothNilIdOrder", oracleSign(CompareTypes(
			noMapperFirst,
			noMapperSecond,
		)))
		emit("compare.mapper.bothNilReverseOrder", oracleSign(CompareTypes(
			noMapperSecond,
			noMapperFirst,
		)))

		simpleACReference := deferredCompare.createDeferredTypeReference(
			deferredTarget,
			sharedMapperNode,
			simpleAC,
			nil,
		)
		simpleBAReference := deferredCompare.createDeferredTypeReference(
			deferredTarget,
			sharedMapperNode,
			simpleBA,
			nil,
		)
		simpleABReference := deferredCompare.createDeferredTypeReference(
			deferredTarget,
			sharedMapperNode,
			simpleAB,
			nil,
		)
		emit("compare.mapper.simpleSourceOrder", oracleSign(CompareTypes(
			simpleACReference,
			simpleBAReference,
		)))
		emit("compare.mapper.simpleSourceReverse", oracleSign(CompareTypes(
			simpleBAReference,
			simpleACReference,
		)))
		emit("compare.mapper.simpleTargetOrder", oracleSign(CompareTypes(
			simpleABReference,
			simpleACReference,
		)))
		emit("compare.mapper.simpleTargetReverse", oracleSign(CompareTypes(
			simpleACReference,
			simpleABReference,
		)))
		simpleNullSourceReference := deferredCompare.createDeferredTypeReference(
			deferredTarget,
			sharedMapperNode,
			newSimpleTypeMapper(nil, mapperLitA),
			nil,
		)
		simpleNullTargetReference := deferredCompare.createDeferredTypeReference(
			deferredTarget,
			sharedMapperNode,
			newSimpleTypeMapper(mapperLitA, nil),
			nil,
		)
		emit("compare.mapper.simpleNullSourceOrder", oracleSign(CompareTypes(
			simpleNullSourceReference,
			simpleBAReference,
		)))
		emit("compare.mapper.simpleNullTargetOrder", oracleSign(CompareTypes(
			simpleNullTargetReference,
			simpleABReference,
		)))

		arraySourceA := newArrayTypeMapper(
			[]*Type{mapperLitA, mapperLitC},
			[]*Type{mapperLitC},
		)
		arraySourceB := newArrayTypeMapper(
			[]*Type{mapperLitB, mapperLitA},
			[]*Type{mapperLitA},
		)
		arrayTargetB := newArrayTypeMapper(
			[]*Type{mapperLitA, mapperLitC},
			[]*Type{mapperLitB},
		)
		arrayTargetC := newArrayTypeMapper(
			[]*Type{mapperLitA, mapperLitC},
			[]*Type{mapperLitC},
		)
		arraySourceAReference := deferredCompare.createDeferredTypeReference(
			deferredTarget, sharedMapperNode, arraySourceA, nil)
		arraySourceBReference := deferredCompare.createDeferredTypeReference(
			deferredTarget, sharedMapperNode, arraySourceB, nil)
		arrayTargetBReference := deferredCompare.createDeferredTypeReference(
			deferredTarget, sharedMapperNode, arrayTargetB, nil)
		arrayTargetCReference := deferredCompare.createDeferredTypeReference(
			deferredTarget, sharedMapperNode, arrayTargetC, nil)
		emit("compare.mapper.arraySourceOrder", oracleSign(CompareTypes(
			arraySourceAReference,
			arraySourceBReference,
		)))
		emit("compare.mapper.arraySourceReverse", oracleSign(CompareTypes(
			arraySourceBReference,
			arraySourceAReference,
		)))
		emit("compare.mapper.arrayTargetOrder", oracleSign(CompareTypes(
			arrayTargetBReference,
			arrayTargetCReference,
		)))
		emit("compare.mapper.arrayTargetReverse", oracleSign(CompareTypes(
			arrayTargetCReference,
			arrayTargetBReference,
		)))
		arrayLengthShortReference := deferredCompare.createDeferredTypeReference(
			deferredTarget,
			sharedMapperNode,
			newArrayTypeMapper([]*Type{mapperLitA}, []*Type{mapperLitB}),
			nil,
		)
		arrayLengthLongReference := deferredCompare.createDeferredTypeReference(
			deferredTarget,
			sharedMapperNode,
			newArrayTypeMapper(
				[]*Type{mapperLitA, mapperLitA},
				[]*Type{mapperLitB, mapperLitB},
			),
			nil,
		)
		emit("compare.mapper.arrayLengthOrder", oracleSign(CompareTypes(
			arrayLengthShortReference,
			arrayLengthLongReference,
		)))
		arrayNilReference := deferredCompare.createDeferredTypeReference(
			deferredTarget,
			sharedMapperNode,
			newArrayTypeMapper(nil, nil),
			nil,
		)
		arrayEmptyReference := deferredCompare.createDeferredTypeReference(
			deferredTarget,
			sharedMapperNode,
			newArrayTypeMapper([]*Type{}, []*Type{}),
			nil,
		)
		emit("compare.mapper.arrayNilEmptyIdOrder", oracleSign(CompareTypes(
			arrayNilReference,
			arrayEmptyReference,
		)))
		emit("compare.mapper.arrayNilEmptyReverseOrder", oracleSign(CompareTypes(
			arrayEmptyReference,
			arrayNilReference,
		)))

		mergedSourceA := newMergedTypeMapper(simpleAC, arrayTargetB)
		mergedSourceB := newMergedTypeMapper(simpleBA, arrayTargetC)
		mergedSecondB := newMergedTypeMapper(simpleAC, arrayTargetB)
		mergedSecondC := newMergedTypeMapper(simpleAC, arrayTargetC)
		mergedNilFirst := newMergedTypeMapper(nil, arrayTargetB)
		mergedNonNilFirst := newMergedTypeMapper(simpleAC, arrayTargetB)
		mergedSourceAReference := deferredCompare.createDeferredTypeReference(
			deferredTarget, sharedMapperNode, mergedSourceA, nil)
		mergedSourceBReference := deferredCompare.createDeferredTypeReference(
			deferredTarget, sharedMapperNode, mergedSourceB, nil)
		mergedSecondBReference := deferredCompare.createDeferredTypeReference(
			deferredTarget, sharedMapperNode, mergedSecondB, nil)
		mergedSecondCReference := deferredCompare.createDeferredTypeReference(
			deferredTarget, sharedMapperNode, mergedSecondC, nil)
		mergedNilFirstReference := deferredCompare.createDeferredTypeReference(
			deferredTarget, sharedMapperNode, mergedNilFirst, nil)
		mergedNonNilFirstReference := deferredCompare.createDeferredTypeReference(
			deferredTarget, sharedMapperNode, mergedNonNilFirst, nil)
		emit("compare.mapper.mergedFirstOrder", oracleSign(CompareTypes(
			mergedSourceAReference,
			mergedSourceBReference,
		)))
		emit("compare.mapper.mergedFirstReverse", oracleSign(CompareTypes(
			mergedSourceBReference,
			mergedSourceAReference,
		)))
		emit("compare.mapper.mergedSecondOrder", oracleSign(CompareTypes(
			mergedSecondBReference,
			mergedSecondCReference,
		)))
		emit("compare.mapper.mergedSecondReverse", oracleSign(CompareTypes(
			mergedSecondCReference,
			mergedSecondBReference,
		)))
		emit("compare.mapper.mergedNilFirstOrder", oracleSign(CompareTypes(
			mergedNilFirstReference,
			mergedNonNilFirstReference,
		)))
		emit("compare.mapper.mergedNilFirstReverse", oracleSign(CompareTypes(
			mergedNonNilFirstReference,
			mergedNilFirstReference,
		)))
		emit("compare.mapper.kindSimpleMinusMerged", CompareTypes(
			simpleACReference,
			mergedNilFirstReference,
		))
		emit("compare.mapper.kindSimpleMinusMergedReverse", CompareTypes(
			mergedNilFirstReference,
			simpleACReference,
		))

		unknownMapperReference := deferredCompare.createDeferredTypeReference(
			deferredTarget,
			sharedMapperNode,
			&TypeMapper{},
			nil,
		)
		inferenceMapperReference := deferredCompare.createDeferredTypeReference(
			deferredTarget,
			sharedMapperNode,
			&TypeMapper{kind: TypeMapperKindInference},
			nil,
		)
		emit("compare.mapper.unknownBeforeSimple", oracleSign(CompareTypes(
			unknownMapperReference,
			simpleACReference,
		)))
		emit("compare.mapper.inferenceBeforeSimple", oracleSign(CompareTypes(
			inferenceMapperReference,
			simpleACReference,
		)))
		emit("compare.mapper.unknownInferenceIdOrder", oracleSign(CompareTypes(
			unknownMapperReference,
			inferenceMapperReference,
		)))
		emit("compare.mapper.unknownInferenceReverse", oracleSign(CompareTypes(
			inferenceMapperReference,
			unknownMapperReference,
		)))

		deferredMapperCalls := 0
		orderDeferredMapper := newDeferredTypeMapper(
			[]*Type{mapperLitA},
			[]func() *Type{
				func() *Type {
					deferredMapperCalls++
					return mapperLitC
				},
			},
		)
		deferredMapperReference := deferredCompare.createDeferredTypeReference(
			deferredTarget, sharedMapperNode, orderDeferredMapper, nil)
		arraySingleReference := deferredCompare.createDeferredTypeReference(
			deferredTarget,
			sharedMapperNode,
			newArrayToSingleTypeMapper([]*Type{mapperLitA}, mapperLitB),
			nil,
		)
		emit("compare.mapper.deferredArraySingleIdOrder", oracleSign(CompareTypes(
			deferredMapperReference,
			arraySingleReference,
		)))
		emit("compare.mapper.deferredArraySingleReverse", oracleSign(CompareTypes(
			arraySingleReference,
			deferredMapperReference,
		)))

		functionMapperCalls := 0
		functionMapperReference := deferredCompare.createDeferredTypeReference(
			deferredTarget,
			sharedMapperNode,
			newFunctionTypeMapper(func(*Type) *Type {
				functionMapperCalls++
				return mapperLitC
			}),
			nil,
		)
		compositeMapperReference := deferredCompare.createDeferredTypeReference(
			deferredTarget,
			sharedMapperNode,
			newCompositeTypeMapper(deferredCompare, simpleAC, nil),
			nil,
		)
		emit("compare.mapper.functionCompositeIdOrder", oracleSign(CompareTypes(
			functionMapperReference,
			compositeMapperReference,
		)))
		emit("compare.mapper.functionCompositeReverse", oracleSign(CompareTypes(
			compositeMapperReference,
			functionMapperReference,
		)))

		stableDeferredUnion := deferredCompare.getUnionTypeEx(
			[]*Type{arraySingleReference, deferredMapperReference},
			UnionReductionNone,
			nil,
			nil,
		)
		stableDeferredUnionReversed := deferredCompare.getUnionTypeEx(
			[]*Type{deferredMapperReference, arraySingleReference},
			UnionReductionNone,
			nil,
			nil,
		)
		stableDeferredUnionRepeat := deferredCompare.getUnionTypeEx(
			[]*Type{arraySingleReference, deferredMapperReference},
			UnionReductionNone,
			nil,
			nil,
		)
		emit("compare.mapper.stableUnionIdentity", stableDeferredUnion == stableDeferredUnionReversed)
		emit("compare.mapper.stableUnionRepeatIdentity", stableDeferredUnion == stableDeferredUnionRepeat)
		emit("compare.mapper.stableUnionCount", len(stableDeferredUnion.Types()))
		emit("compare.mapper.stableUnionFirstLowerId", stableDeferredUnion.Types()[0] == deferredMapperReference)
		emit("compare.mapper.stableUnionSecondHigherId", stableDeferredUnion.Types()[1] == arraySingleReference)
		emit("compare.mapper.lazyDeferredCalls", deferredMapperCalls)
		emit("compare.mapper.lazyFunctionCalls", functionMapperCalls)

		conditionalSharedNode := deferredFactory.NewConditionalTypeNode(nil, nil, nil, nil).AsConditionalTypeNode()
		conditionalSharedNode.Parent = deferredFileNode1
		conditionalSharedNode.Loc = core.NewTextRange(50, 51)
		conditionalSharedRoot := &ConditionalRoot{
			node:        conditionalSharedNode,
			checkType:   mapperLitA,
			extendsType: mapperLitB,
		}
		conditionalSharedNilFirst := deferredCompare.newConditionalType(conditionalSharedRoot, nil, nil)
		conditionalSharedNilSecond := deferredCompare.newConditionalType(conditionalSharedRoot, nil, nil)
		conditionalSharedBA := deferredCompare.newConditionalType(conditionalSharedRoot, simpleBA, nil)
		conditionalSharedAC := deferredCompare.newConditionalType(conditionalSharedRoot, simpleAC, nil)
		emit("compare.conditional.mapperOrder", oracleSign(CompareTypes(
			conditionalSharedAC,
			conditionalSharedBA,
		)))
		emit("compare.conditional.mapperReverse", oracleSign(CompareTypes(
			conditionalSharedBA,
			conditionalSharedAC,
		)))
		emit("compare.conditional.nonNilBeforeNil", oracleSign(CompareTypes(
			conditionalSharedAC,
			conditionalSharedNilFirst,
		)))
		emit("compare.conditional.nonNilBeforeNilReverse", oracleSign(CompareTypes(
			conditionalSharedNilFirst,
			conditionalSharedAC,
		)))
		emit("compare.conditional.sameNodeNilIdOrder", oracleSign(CompareTypes(
			conditionalSharedNilFirst,
			conditionalSharedNilSecond,
		)))
		emit("compare.conditional.sameNodeNilReverse", oracleSign(CompareTypes(
			conditionalSharedNilSecond,
			conditionalSharedNilFirst,
		)))

		conditionalEarlyNode := deferredFactory.NewConditionalTypeNode(nil, nil, nil, nil).AsConditionalTypeNode()
		conditionalEarlyNode.Parent = deferredFileNode1
		conditionalEarlyNode.Loc = core.NewTextRange(30, 31)
		conditionalEarlyRoot := &ConditionalRoot{
			node:        conditionalEarlyNode,
			checkType:   mapperLitA,
			extendsType: mapperLitB,
		}
		conditionalLateNode := deferredFactory.NewConditionalTypeNode(nil, nil, nil, nil).AsConditionalTypeNode()
		conditionalLateNode.Parent = deferredFileNode1
		conditionalLateNode.Loc = core.NewTextRange(70, 71)
		conditionalLateRoot := &ConditionalRoot{
			node:        conditionalLateNode,
			checkType:   mapperLitA,
			extendsType: mapperLitB,
		}
		conditionalLate := deferredCompare.newConditionalType(conditionalLateRoot, simpleAC, nil)
		conditionalEarly := deferredCompare.newConditionalType(conditionalEarlyRoot, simpleBA, nil)
		emit("compare.conditional.nodePositionDelta", CompareTypes(
			conditionalEarly,
			conditionalLate,
		))
		emit("compare.conditional.nodePositionReverseDelta", CompareTypes(
			conditionalLate,
			conditionalEarly,
		))
		conditionalUnion := deferredCompare.getUnionTypeEx(
			[]*Type{conditionalLate, conditionalEarly},
			UnionReductionNone,
			nil,
			nil,
		)
		conditionalUnionReversed := deferredCompare.getUnionTypeEx(
			[]*Type{conditionalEarly, conditionalLate},
			UnionReductionNone,
			nil,
			nil,
		)
		emit("compare.conditional.unionIdentity", conditionalUnion == conditionalUnionReversed)
		emit("compare.conditional.unionCount", len(conditionalUnion.Types()))
		emit("compare.conditional.unionFirstEarlierNode", conditionalUnion.Types()[0] == conditionalEarly)
		emit("compare.conditional.unionSecondLaterNode", conditionalUnion.Types()[1] == conditionalLate)

		conditionalFile1Node := deferredFactory.NewConditionalTypeNode(nil, nil, nil, nil).AsConditionalTypeNode()
		conditionalFile1Node.Parent = deferredFileNode1
		conditionalFile1Node.Loc = core.NewTextRange(100, 101)
		conditionalFile1Root := &ConditionalRoot{
			node:        conditionalFile1Node,
			checkType:   mapperLitA,
			extendsType: mapperLitB,
		}
		conditionalFile2Node := deferredFactory.NewConditionalTypeNode(nil, nil, nil, nil).AsConditionalTypeNode()
		conditionalFile2Node.Parent = deferredFileNode2
		conditionalFile2Node.Loc = core.NewTextRange(5, 6)
		conditionalFile2Root := &ConditionalRoot{
			node:        conditionalFile2Node,
			checkType:   mapperLitA,
			extendsType: mapperLitB,
		}
		conditionalFile2 := deferredCompare.newConditionalType(conditionalFile2Root, simpleAC, nil)
		conditionalFile1 := deferredCompare.newConditionalType(conditionalFile1Root, simpleBA, nil)
		emit("compare.conditional.crossFileIndexDelta", CompareTypes(
			conditionalFile1,
			conditionalFile2,
		))
		emit("compare.conditional.crossFileIndexReverseDelta", CompareTypes(
			conditionalFile2,
			conditionalFile1,
		))
	}
	comparisonFactory := ast.NewNodeFactory(ast.NodeFactoryHooks{})
	comparisonFileA := comparisonFactory.NewSourceFile(ast.SourceFileParseOptions{}, "", nil, nil)
	comparisonFileB := comparisonFactory.NewSourceFile(ast.SourceFileParseOptions{}, "", nil, nil)
	comparisonDeclarationA := comparisonFactory.NewIdentifier("crossFileA")
	comparisonDeclarationA.Parent = comparisonFileA
	comparisonDeclarationA.Loc = core.NewTextRange(100, 106)
	comparisonDeclarationB := comparisonFactory.NewIdentifier("crossFileB")
	comparisonDeclarationB.Parent = comparisonFileB
	comparisonDeclarationB.Loc = core.NewTextRange(5, 11)
	comparisonSymbolA := c.newSymbol(ast.SymbolFlagsInterface, "CrossA")
	comparisonSymbolA.SetDeclarations([]*ast.Node{comparisonDeclarationA})
	comparisonSymbolB := c.newSymbol(ast.SymbolFlagsInterface, "CrossB")
	comparisonSymbolB.SetDeclarations([]*ast.Node{comparisonDeclarationB})
	comparisonTypeA := c.newObjectType(ObjectFlagsInterface, comparisonSymbolA)
	comparisonTypeB := c.newObjectType(ObjectFlagsInterface, comparisonSymbolB)
	c.fileIndexMap = map[*ast.SourceFile]int{
		comparisonFileA.AsSourceFile(): 0,
		comparisonFileB.AsSourceFile(): 1,
	}
	emit("compare.crossFile.forward", oracleSign(CompareTypes(comparisonTypeA, comparisonTypeB)))
	emit("compare.crossFile.reverse", oracleSign(CompareTypes(comparisonTypeB, comparisonTypeA)))
	c.fileIndexMap[comparisonFileA.AsSourceFile()] = 1
	c.fileIndexMap[comparisonFileB.AsSourceFile()] = 0
	emit("compare.crossFile.swappedForward", oracleSign(CompareTypes(comparisonTypeA, comparisonTypeB)))
	emit("compare.crossFile.swappedReverse", oracleSign(CompareTypes(comparisonTypeB, comparisonTypeA)))
	c.fileIndexMap = map[*ast.SourceFile]int{}
	emit("compare.crossFile.missingIndexByName", oracleSign(CompareTypes(comparisonTypeA, comparisonTypeB)))
	emit("compare.crossFile.missingIndexReverse", oracleSign(CompareTypes(comparisonTypeB, comparisonTypeA)))

	comparisonSiblingA := comparisonFactory.NewIdentifier("siblingA")
	comparisonSiblingA.Parent = comparisonFileB
	comparisonSiblingA.Loc = core.NewTextRange(40, 47)
	comparisonSiblingB := comparisonFactory.NewIdentifier("siblingB")
	comparisonSiblingB.Parent = comparisonFileB
	comparisonSiblingB.Loc = core.NewTextRange(5, 12)
	comparisonSiblingSymbolA := c.newSymbol(ast.SymbolFlagsInterface, "SiblingA")
	comparisonSiblingSymbolA.SetDeclarations([]*ast.Node{comparisonSiblingA})
	comparisonSiblingSymbolB := c.newSymbol(ast.SymbolFlagsInterface, "SiblingB")
	comparisonSiblingSymbolB.SetDeclarations([]*ast.Node{comparisonSiblingB})
	comparisonSiblingTypeA := c.newObjectType(ObjectFlagsInterface, comparisonSiblingSymbolA)
	comparisonSiblingTypeB := c.newObjectType(ObjectFlagsInterface, comparisonSiblingSymbolB)
	emit("compare.sameParent.position", oracleSign(CompareTypes(comparisonSiblingTypeA, comparisonSiblingTypeB)))
	emit("compare.sameParent.positionReverse", oracleSign(CompareTypes(comparisonSiblingTypeB, comparisonSiblingTypeA)))

	c.fileIndexMap[comparisonFileA.AsSourceFile()] = 0
	c.fileIndexMap[comparisonFileB.AsSourceFile()] = 1
	deferredNodeA := comparisonFactory.NewTypeReferenceNode(comparisonFactory.NewIdentifier("Deferred"), nil)
	deferredNodeA.Parent = comparisonFileA
	deferredNodeA.Loc = core.NewTextRange(20, 29)
	deferredNodeB := comparisonFactory.NewTypeReferenceNode(comparisonFactory.NewIdentifier("Deferred"), nil)
	deferredNodeB.Parent = comparisonFileB
	deferredNodeB.Loc = core.NewTextRange(10, 19)
	deferredTargetSymbol := c.newSymbol(ast.SymbolFlagsInterface, "DeferredTarget")
	deferredTarget := c.newObjectType(ObjectFlagsInterface, deferredTargetSymbol)
	deferredReferenceA := c.newObjectType(ObjectFlagsReference, deferredTargetSymbol)
	deferredReferenceDataA := deferredReferenceA.AsTypeReference()
	deferredReferenceDataA.target = deferredTarget
	deferredReferenceDataA.node = deferredNodeA
	deferredReferenceB := c.newObjectType(ObjectFlagsReference, deferredTargetSymbol)
	deferredReferenceDataB := deferredReferenceB.AsTypeReference()
	deferredReferenceDataB.target = deferredTarget
	deferredReferenceDataB.node = deferredNodeB
	emit("compare.deferred.nodeForward", oracleSign(CompareTypes(deferredReferenceA, deferredReferenceB)))
	emit("compare.deferred.nodeReverse", oracleSign(CompareTypes(deferredReferenceB, deferredReferenceA)))

	deferredMappedA := c.newObjectType(ObjectFlagsReference, deferredTargetSymbol)
	deferredMappedDataA := deferredMappedA.AsTypeReference()
	deferredMappedDataA.target = deferredTarget
	deferredMappedDataA.node = deferredNodeA
	deferredMappedA.AsObjectType().mapper = newSimpleTypeMapper(c.stringType, c.numberType)
	deferredMappedB := c.newObjectType(ObjectFlagsReference, deferredTargetSymbol)
	deferredMappedDataB := deferredMappedB.AsTypeReference()
	deferredMappedDataB.target = deferredTarget
	deferredMappedDataB.node = deferredNodeA
	deferredMappedB.AsObjectType().mapper = newSimpleTypeMapper(c.stringType, c.stringType)
	deferredUnmapped := c.newObjectType(ObjectFlagsReference, deferredTargetSymbol)
	deferredUnmappedData := deferredUnmapped.AsTypeReference()
	deferredUnmappedData.target = deferredTarget
	deferredUnmappedData.node = deferredNodeA
	emit("compare.deferred.mapperForward", oracleSign(CompareTypes(deferredMappedA, deferredMappedB)))
	emit("compare.deferred.mapperReverse", oracleSign(CompareTypes(deferredMappedB, deferredMappedA)))
	emit("compare.deferred.mapperNilForward", oracleSign(CompareTypes(deferredUnmapped, deferredMappedA)))
	emit("compare.deferred.mapperNilReverse", oracleSign(CompareTypes(deferredMappedA, deferredUnmapped)))

	conditionalCompareCheck := comparisonFactory.NewTypeReferenceNode(comparisonFactory.NewIdentifier("T"), nil)
	conditionalCompareExtends := comparisonFactory.NewTypeReferenceNode(comparisonFactory.NewIdentifier("U"), nil)
	conditionalCompareTrue := comparisonFactory.NewTypeReferenceNode(comparisonFactory.NewIdentifier("X"), nil)
	conditionalCompareFalse := comparisonFactory.NewTypeReferenceNode(comparisonFactory.NewIdentifier("Y"), nil)
	conditionalCompareNodeA := comparisonFactory.NewConditionalTypeNode(
		conditionalCompareCheck,
		conditionalCompareExtends,
		conditionalCompareTrue,
		conditionalCompareFalse,
	).AsConditionalTypeNode()
	conditionalCompareNodeA.Parent = comparisonFileA
	conditionalCompareNodeA.Loc = core.NewTextRange(30, 40)
	conditionalCompareNodeB := comparisonFactory.NewConditionalTypeNode(
		conditionalCompareCheck,
		conditionalCompareExtends,
		conditionalCompareTrue,
		conditionalCompareFalse,
	).AsConditionalTypeNode()
	conditionalCompareNodeB.Parent = comparisonFileB
	conditionalCompareNodeB.Loc = core.NewTextRange(2, 12)
	conditionalCompareRootA := &ConditionalRoot{
		node:        conditionalCompareNodeA,
		checkType:   c.stringType,
		extendsType: c.numberType,
	}
	conditionalCompareRootB := &ConditionalRoot{
		node:        conditionalCompareNodeB,
		checkType:   c.stringType,
		extendsType: c.numberType,
	}
	conditionalCompareA := c.newConditionalType(conditionalCompareRootA, nil, nil)
	conditionalCompareB := c.newConditionalType(conditionalCompareRootB, nil, nil)
	emit("compare.conditional.rootForward", oracleSign(CompareTypes(conditionalCompareA, conditionalCompareB)))
	emit("compare.conditional.rootReverse", oracleSign(CompareTypes(conditionalCompareB, conditionalCompareA)))
	conditionalMappedA := c.newConditionalType(
		conditionalCompareRootA,
		newSimpleTypeMapper(c.stringType, c.numberType),
		nil,
	)
	conditionalMappedB := c.newConditionalType(
		conditionalCompareRootA,
		newSimpleTypeMapper(c.stringType, c.stringType),
		nil,
	)
	emit("compare.conditional.mapperForward", oracleSign(CompareTypes(conditionalMappedA, conditionalMappedB)))
	emit("compare.conditional.mapperReverse", oracleSign(CompareTypes(conditionalMappedB, conditionalMappedA)))

	expressionDeclaration := comparisonFactory.NewIdentifier("expressionDeclaration")
	expressionDeclaration.Parent = comparisonFileA
	expressionDeclaration.Loc = core.NewTextRange(60, 69)
	expressionNodeA := comparisonFactory.NewIdentifier("expressionA")
	expressionNodeA.Parent = comparisonFileA
	expressionNodeA.Loc = core.NewTextRange(70, 75)
	expressionNodeB := comparisonFactory.NewIdentifier("expressionB")
	expressionNodeB.Parent = comparisonFileB
	expressionNodeB.Loc = core.NewTextRange(2, 7)
	expressionSymbolA := c.newSymbol(ast.SymbolFlagsTypeLiteral, "ExpressionA")
	expressionSymbolA.SetDeclarations([]*ast.Node{expressionDeclaration})
	expressionSymbolB := c.newSymbol(ast.SymbolFlagsTypeLiteral, "ExpressionB")
	expressionSymbolB.SetDeclarations([]*ast.Node{expressionDeclaration})
	expressionTypeA := c.newObjectType(ObjectFlagsInstantiationExpressionType, expressionSymbolA)
	expressionTypeA.AsInstantiationExpressionType().node = expressionNodeA
	expressionTypeB := c.newObjectType(ObjectFlagsInstantiationExpressionType, expressionSymbolB)
	expressionTypeB.AsInstantiationExpressionType().node = expressionNodeB
	emit("compare.instantiationExpression.nodeForward", oracleSign(CompareTypes(expressionTypeA, expressionTypeB)))
	emit("compare.instantiationExpression.nodeReverse", oracleSign(CompareTypes(expressionTypeB, expressionTypeA)))

	reverseMappedA := c.newObjectType(ObjectFlagsReverseMapped, nil)
	reverseMappedDataA := reverseMappedA.AsReverseMappedType()
	reverseMappedDataA.source = c.stringType
	reverseMappedDataA.mappedType = c.numberType
	reverseMappedDataA.constraintType = c.stringType
	reverseMappedB := c.newObjectType(ObjectFlagsReverseMapped, nil)
	reverseMappedDataB := reverseMappedB.AsReverseMappedType()
	reverseMappedDataB.source = c.stringType
	reverseMappedDataB.mappedType = c.stringType
	reverseMappedDataB.constraintType = c.numberType
	emit("compare.reverseMapped.forward", oracleSign(CompareTypes(reverseMappedA, reverseMappedB)))
	emit("compare.reverseMapped.reverse", oracleSign(CompareTypes(reverseMappedB, reverseMappedA)))

	mappedCompareA := c.newObjectType(ObjectFlagsMapped, nil)
	mappedCompareA.AsObjectType().mapper = newCompositeTypeMapper(c, nil, newSimpleTypeMapper(c.stringType, c.numberType))
	mappedCompareB := c.newObjectType(ObjectFlagsMapped, nil)
	mappedCompareB.AsObjectType().mapper = newCompositeTypeMapper(c, nil, newSimpleTypeMapper(c.stringType, c.stringType))
	emit("compare.mapped.effectiveMapperForward", oracleSign(CompareTypes(mappedCompareA, mappedCompareB)))
	emit("compare.mapped.effectiveMapperReverse", oracleSign(CompareTypes(mappedCompareB, mappedCompareA)))

	loose := &Checker{strictNullChecks: false, exactOptionalPropertyTypes: false}
	initializePrimitiveOracle(loose)
	emit("union.loose.nullString", loose.getUnionType([]*Type{loose.nullType, loose.stringType}) == loose.stringType)
	emit("union.loose.undefinedString", loose.getUnionType([]*Type{loose.undefinedType, loose.stringType}) == loose.stringType)
	emit("union.loose.wideningPair", loose.getUnionType([]*Type{loose.undefinedWideningType, loose.nullWideningType}) == loose.nullWideningType)
	emit("union.loose.nonWideningUndefined", loose.getUnionType([]*Type{loose.undefinedType, loose.missingType}) == loose.undefinedType)
	emit("union.loose.wideningUndefinedWithMissing", loose.getUnionType([]*Type{loose.undefinedWideningType, loose.missingType}) == loose.undefinedType)
	emit("union.loose.nullUndefined", loose.getUnionType([]*Type{loose.nullType, loose.undefinedType}) == loose.nullType)
	emit("union.loose.wideningNullUndefined", loose.getUnionType([]*Type{loose.nullWideningType, loose.undefinedWideningType}) == loose.nullWideningType)

	return lines
}

func runIntersectionTypeOracle() []string {
	var lines []string
	emit := func(key string, value any) {
		lines = append(lines, fmt.Sprintf("%s\t%v", key, value))
	}

	c := &Checker{strictNullChecks: true, exactOptionalPropertyTypes: false}
	initializePrimitiveOracle(c)
	c.compareSymbols = c.compareSymbolsWorker
	c.subtypeRelation = &Relation{}
	c.strictSubtypeRelation = &Relation{}
	c.assignableRelation = &Relation{}
	c.comparableRelation = &Relation{}
	c.identityRelation = &Relation{}
	c.enumRelation = make(map[EnumRelationKey]RelationComparisonResult)
	emit("inter.init.cacheSize", len(c.intersectionTypes))
	emit("inter.empty.nilUnknown", c.getIntersectionType(nil) == c.unknownType)
	emit("inter.empty.sliceUnknown", c.getIntersectionType([]*Type{}) == c.unknownType)

	sA := c.getStringLiteralType("a")
	sB := c.getStringLiteralType("b")
	n2 := c.getNumberLiteralType(2)

	emit("inter.single.identity", c.getIntersectionType([]*Type{sA}) == sA)
	emit("inter.single.cacheSize", len(c.intersectionTypes))
	emit("inter.never", c.getIntersectionType([]*Type{c.stringType, c.neverType}) == c.neverType)
	emit("inter.silentNever", c.getIntersectionType([]*Type{c.stringType, c.silentNeverType}) == c.silentNeverType)
	emit("inter.duplicate.single", c.getIntersectionType([]*Type{sA, sA}) == sA)

	interUS := c.getIntersectionTypeEx([]*Type{c.stringType, sA}, IntersectionFlagsNoSupertypeReduction, nil)
	interSU := c.getIntersectionTypeEx([]*Type{sA, c.stringType}, IntersectionFlagsNoSupertypeReduction, nil)
	emit("inter.two.cacheIdentity", c.getIntersectionTypeEx([]*Type{c.stringType, sA}, IntersectionFlagsNoSupertypeReduction, nil) == interUS)
	emit("inter.two.reversedDistinct", interUS != interSU)
	emit("inter.two.firstOrder", interUS.Types()[0] == c.stringType && interUS.Types()[1] == sA)
	emit("inter.two.reverseOrder", interSU.Types()[0] == sA && interSU.Types()[1] == c.stringType)
	emit("inter.two.flags", uint32(interUS.flags))
	emit("inter.two.objectFlags", uint32(interUS.objectFlags))
	emit("inter.two.cacheSize", len(c.intersectionTypes))

	inner := interUS
	flattened := c.getIntersectionTypeEx([]*Type{inner, c.stringType, sA}, IntersectionFlagsNoSupertypeReduction, nil)
	flatDirect := c.getIntersectionTypeEx([]*Type{c.stringType, sA}, IntersectionFlagsNoSupertypeReduction, nil)
	emit("inter.flatten.identity", flattened == flatDirect)
	emit("inter.flatten.count", len(flattened.Types()))
	emit("inter.flatten.order", flattened.Types()[0] == c.stringType && flattened.Types()[1] == sA)

	emit("inter.disjoint.stringNumber", c.getIntersectionType([]*Type{c.stringType, c.numberType}) == c.neverType)
	emit("inter.disjoint.stringBigInt", c.getIntersectionType([]*Type{c.stringType, c.bigintType}) == c.neverType)
	emit("inter.disjoint.stringLiteralNumber", c.getIntersectionType([]*Type{sA, c.numberType}) == c.neverType)
	emit("inter.disjoint.stringSymbol", c.getIntersectionType([]*Type{c.stringType, c.esSymbolType}) == c.neverType)
	emit("inter.disjoint.voidString", c.getIntersectionType([]*Type{c.voidType, c.stringType}) == c.neverType)
	emit("inter.disjoint.nonPrimitiveString", c.getIntersectionType([]*Type{c.nonPrimitiveType, c.stringType}) == c.neverType)
	emit("inter.disjoint.nullString", c.getIntersectionType([]*Type{c.nullType, c.stringType}) == c.neverType)
	emit("inter.undefinedString.never", c.getIntersectionType([]*Type{c.undefinedType, c.stringType}) == c.neverType)
	emit("inter.undefinedNull.never", c.getIntersectionType([]*Type{c.undefinedType, c.nullType}) == c.neverType)

	emit("inter.absorb.any", c.getIntersectionType([]*Type{c.stringType, c.anyType}) == c.anyType)
	emit("inter.unknown.reduced", c.getIntersectionType([]*Type{c.unknownType, c.stringType}) == c.stringType)
	emit("inter.unknown.duplicate", c.getIntersectionType([]*Type{c.unknownType, c.unknownType}) == c.unknownType)
	emit("inter.absorb.wildcard", c.getIntersectionType([]*Type{c.wildcardType, c.stringType}) == c.wildcardType)
	emit("inter.absorb.error", c.getIntersectionType([]*Type{c.errorType, c.stringType}) == c.errorType)

	unique := c.newUniqueESSymbolType(ast.NewSymbol(), "u")
	emit("inter.supertype.stringLiteral", c.getIntersectionType([]*Type{c.stringType, sA}) == sA)
	emit("inter.supertype.stringLiteralReverse", c.getIntersectionType([]*Type{sA, c.stringType}) == sA)
	emit("inter.supertype.numberLiteral", c.getIntersectionType([]*Type{c.numberType, n2}) == n2)
	emit("inter.supertype.bigint", c.getIntersectionType([]*Type{c.bigintType, c.zeroBigIntType}) == c.zeroBigIntType)
	emit("inter.supertype.symbol", c.getIntersectionType([]*Type{c.esSymbolType, unique}) == unique)
	emit("inter.supertype.voidUndefined", c.getIntersectionType([]*Type{c.voidType, c.undefinedType}) == c.undefinedType)
	noSuper := c.getIntersectionTypeEx([]*Type{c.stringType, sA}, IntersectionFlagsNoSupertypeReduction, nil)
	emit("inter.noSupertype.count", len(noSuper.Types()))
	emit("inter.noSupertype.order", noSuper.Types()[0] == c.stringType && noSuper.Types()[1] == sA)
	freshA := c.getFreshTypeOfLiteralType(sA)
	regularized := c.getIntersectionType([]*Type{freshA, c.stringType})
	emit("inter.freshRegularized.identity", regularized == sA)
	emit("inter.freshRegularized.notFresh", regularized != freshA)

	emit("inter.unitConflict", c.getIntersectionType([]*Type{sA, sB}) == c.neverType)
	plainE := c.getStringLiteralType("E")
	enumSymbol := ast.NewSymbol()
	memberSymbol := ast.NewSymbol()
	enumE := c.getEnumLiteralType("E", enumSymbol, memberSymbol)
	emit("inter.enumReplace.plainFirst", c.getIntersectionType([]*Type{plainE, enumE}) == enumE)
	emit("inter.enumReplace.enumFirst", c.getIntersectionType([]*Type{enumE, plainE}) == enumE)
	emit("inter.missingUndefined", c.getIntersectionType([]*Type{c.missingType, c.undefinedType}) == c.missingType)
	emit("inter.missingString.never", c.getIntersectionType([]*Type{c.missingType, c.stringType}) == c.neverType)

	loose := &Checker{strictNullChecks: false, exactOptionalPropertyTypes: false}
	initializePrimitiveOracle(loose)
	emit("inter.loose.nullString", loose.getIntersectionType([]*Type{loose.nullType, loose.stringType}) == loose.nullType)
	emit("inter.loose.undefinedString", loose.getIntersectionType([]*Type{loose.undefinedType, loose.stringType}) == loose.undefinedType)
	emit("inter.loose.nullUndefined", loose.getIntersectionType([]*Type{loose.nullType, loose.undefinedType}) == loose.undefinedType)

	aliasSymbol := ast.NewSymbol()
	alias1 := &TypeAlias{symbol: aliasSymbol, typeArguments: []*Type{sA}}
	alias2 := &TypeAlias{symbol: aliasSymbol, typeArguments: []*Type{sA}}
	aliasOther := &TypeAlias{symbol: aliasSymbol, typeArguments: []*Type{n2}}
	aliased := c.getIntersectionTypeEx([]*Type{c.stringType, sA}, IntersectionFlagsNoSupertypeReduction, alias1)
	aliasedSame := c.getIntersectionTypeEx([]*Type{c.stringType, sA}, IntersectionFlagsNoSupertypeReduction, alias2)
	aliasedOther := c.getIntersectionTypeEx([]*Type{c.stringType, sA}, IntersectionFlagsNoSupertypeReduction, aliasOther)
	emit("inter.alias.cacheIdentity", aliased == aliasedSame)
	emit("inter.alias.differentArgs", aliased != aliasedOther)
	emit("inter.alias.firstAliasIdentity", aliased.alias == alias1)
	noConstraint1 := c.getIntersectionTypeEx([]*Type{c.stringType, sA}, IntersectionFlagsNoSupertypeReduction|IntersectionFlagsNoConstraintReduction, alias1)
	noConstraint2 := c.getIntersectionTypeEx([]*Type{c.stringType, sA}, IntersectionFlagsNoSupertypeReduction|IntersectionFlagsNoConstraintReduction, aliasOther)
	emit("inter.alias.noConstraintIgnoresAlias", noConstraint1 == noConstraint2)
	emit("inter.alias.noConstraintFirstAlias", noConstraint1.alias == alias1)
	emit("inter.intersectTypes.leftNil", c.intersectTypes(nil, sA) == sA)
	emit("inter.intersectTypes.rightNil", c.intersectTypes(sA, nil) == sA)
	emit("inter.intersectTypes.conflict", c.intersectTypes(sA, sB) == c.neverType)

	uStringNumber := c.getUnionType([]*Type{c.stringType, c.numberType})
	uNumberBoolean := c.getUnionType([]*Type{c.numberType, c.booleanType})
	emit("inter.primitiveUnions.common", c.getIntersectionType([]*Type{uStringNumber, uNumberBoolean}) == c.numberType)
	uBigIntBoolean := c.getUnionType([]*Type{c.bigintType, c.booleanType})
	emit("inter.primitiveUnions.empty", c.getIntersectionType([]*Type{uStringNumber, uBigIntBoolean}) == c.neverType)
	uVoidStringLiteral := c.getUnionType([]*Type{c.voidType, sA})
	emit("inter.distribute.literal", c.getIntersectionType([]*Type{uVoidStringLiteral, sA}) == sA)
	uVoidUndefined := c.getUnionType([]*Type{c.voidType, c.undefinedType})
	uUndefinedString := c.getUnionType([]*Type{c.undefinedType, c.stringType})
	emit("inter.unionUndefined", c.getIntersectionType([]*Type{uVoidUndefined, uUndefinedString}) == c.undefinedType)
	uNullVoid := c.getUnionType([]*Type{c.nullType, c.voidType})
	uNullString := c.getUnionType([]*Type{c.nullType, c.stringType})
	emit("inter.unionNull", c.getIntersectionType([]*Type{uNullVoid, uNullString}) == c.nullType)

	interListKey1 := getIntersectionKey([]*Type{sA, n2}, IntersectionFlagsNone, nil)
	interListKey2 := getIntersectionKey([]*Type{sA, n2}, IntersectionFlagsNone, nil)
	interListKeyOrder := getIntersectionKey([]*Type{n2, sA}, IntersectionFlagsNone, nil)
	emit("inter.key.same", interListKey1 == interListKey2)
	emit("inter.key.orderDiffers", interListKey1 != interListKeyOrder)
	emit("inter.key.aliasDiffers", getIntersectionKey([]*Type{sA, n2}, IntersectionFlagsNone, alias1) != getIntersectionKey([]*Type{sA, n2}, IntersectionFlagsNone, nil))
	emit("inter.key.aliasSame", getIntersectionKey([]*Type{sA, n2}, IntersectionFlagsNone, alias1) == getIntersectionKey([]*Type{sA, n2}, IntersectionFlagsNone, alias2))
	emit("inter.key.noConstraintIgnoresAlias", getIntersectionKey([]*Type{sA, n2}, IntersectionFlagsNoConstraintReduction, alias1) == getIntersectionKey([]*Type{sA, n2}, IntersectionFlagsNoConstraintReduction, aliasOther))
	emit("inter.key.noConstraintDiffers", getIntersectionKey([]*Type{sA, n2}, IntersectionFlagsNoConstraintReduction, nil) != getIntersectionKey([]*Type{sA, n2}, IntersectionFlagsNone, nil))

	rawFreshUnion := c.newUnionType(ObjectFlagsNone, []*Type{sA, freshA})
	regularFreshUnion := c.getRegularTypeOfLiteralType(rawFreshUnion)
	emit("inter.regularUnion.mappedIdentity", regularFreshUnion == sA)
	emit("inter.regularUnion.cache", rawFreshUnion.AsUnionType().regularType == sA)
	rawRegularUnion := c.newUnionType(ObjectFlagsNone, []*Type{sA, n2})
	regularRegularUnion := c.getRegularTypeOfLiteralType(rawRegularUnion)
	emit("inter.regularUnion.unchangedIdentity", regularRegularUnion == rawRegularUnion)
	emit("inter.regularUnion.unchangedCache", rawRegularUnion.AsUnionType().regularType == rawRegularUnion)

	objectForIntersection := c.newObjectType(ObjectFlagsAnonymous, nil)
	objectIntersection := c.getIntersectionType([]*Type{objectForIntersection, sA})
	emit("inter.object.unresolvedCount", len(objectIntersection.Types()))
	emit("inter.object.unresolvedFirst", objectIntersection.Types()[0] == objectForIntersection)
	emit("inter.object.unresolvedSecond", objectIntersection.Types()[1] == sA)
	emit("inter.object.unresolvedFlags", uint32(objectIntersection.objectFlags))

	emptyObjectForIntersection := c.newObjectType(ObjectFlagsAnonymous, nil)
	emptyObjectForIntersection.objectFlags |= ObjectFlagsMembersResolved
	emptyObjectIntersection := c.getIntersectionType([]*Type{emptyObjectForIntersection, sA})
	emit("inter.object.emptySupertypeReduction", emptyObjectIntersection == sA)

	unconstrainedTypeParameter := c.newTypeParameter(ast.NewSymbol())
	unconstrainedIntersection := c.getIntersectionType([]*Type{unconstrainedTypeParameter, c.stringType})
	emit("inter.typeVar.unconstrainedCount", len(unconstrainedIntersection.Types()))
	emit("inter.typeVar.unconstrainedFirst", unconstrainedIntersection.Types()[0] == unconstrainedTypeParameter)
	emit("inter.typeVar.unconstrainedFlags", uint32(unconstrainedIntersection.objectFlags))
	unconstrainedEmptyObjectIntersection := c.getIntersectionType([]*Type{unconstrainedTypeParameter, emptyObjectForIntersection})
	emit("inter.typeVar.emptyObjectCount", len(unconstrainedEmptyObjectIntersection.Types()))
	emit("inter.typeVar.emptyObjectSecond", unconstrainedEmptyObjectIntersection.Types()[1] == emptyObjectForIntersection)

	literalConstrainedParameter := c.newTypeParameter(ast.NewSymbol())
	literalConstrainedParameter.AsTypeParameter().constraint = sA
	emit("inter.typeVar.literalString", c.getIntersectionType([]*Type{literalConstrainedParameter, c.stringType}) == literalConstrainedParameter)
	emit("inter.typeVar.stringLiteralReversed", c.getIntersectionType([]*Type{c.stringType, literalConstrainedParameter}) == literalConstrainedParameter)
	emit("inter.typeVar.literalSame", c.getIntersectionType([]*Type{literalConstrainedParameter, sA}) == literalConstrainedParameter)
	emit("inter.typeVar.literalConflict", c.getIntersectionType([]*Type{literalConstrainedParameter, sB}) == c.neverType)
	emit("inter.typeVar.literalNumberConflict", c.getIntersectionType([]*Type{literalConstrainedParameter, c.numberType}) == c.neverType)

	noConstraintReduction := c.getIntersectionTypeEx([]*Type{literalConstrainedParameter, c.stringType}, IntersectionFlagsNoConstraintReduction, nil)
	emit("inter.typeVar.noConstraintCount", len(noConstraintReduction.Types()))
	emit("inter.typeVar.noConstraintFlags", uint32(noConstraintReduction.objectFlags))

	choiceConstraint := c.getUnionType([]*Type{sA, sB})
	choiceParameter := c.newTypeParameter(ast.NewSymbol())
	choiceParameter.AsTypeParameter().constraint = choiceConstraint
	emit("inter.typeVar.choiceString", c.getIntersectionType([]*Type{choiceParameter, c.stringType}) == choiceParameter)
	choiceAndLiteral := c.getIntersectionType([]*Type{choiceParameter, sA})
	emit("inter.typeVar.choiceConstrainedKind", uint8(choiceAndLiteral.kind))
	emit("inter.typeVar.choiceConstrainedCount", len(choiceAndLiteral.Types()))
	emit("inter.typeVar.choiceConstrainedFlags", uint32(choiceAndLiteral.objectFlags))
	emit("inter.typeVar.choiceConstrainedCache", c.getIntersectionType([]*Type{choiceParameter, sA}) == choiceAndLiteral)
	emit("inter.typeVar.choiceNumberConflict", c.getIntersectionType([]*Type{choiceParameter, c.numberType}) == c.neverType)

	wideConstraint := c.getUnionType([]*Type{c.stringType, c.numberType})
	wideParameter := c.newTypeParameter(ast.NewSymbol())
	wideParameter.AsTypeParameter().constraint = wideConstraint
	wideAndLiteral := c.getIntersectionType([]*Type{wideParameter, sA})
	emit("inter.typeVar.wideConstrainedCount", len(wideAndLiteral.Types()))
	emit("inter.typeVar.wideConstrainedFlags", uint32(wideAndLiteral.objectFlags))
	wideAndNumber := c.getIntersectionType([]*Type{wideParameter, c.numberType})
	emit("inter.typeVar.wideNumberConstrainedCount", len(wideAndNumber.Types()))
	emit("inter.typeVar.wideNumberConstrainedFlags", uint32(wideAndNumber.objectFlags))
	emit("inter.typeVar.wideBooleanConflict", c.getIntersectionType([]*Type{wideParameter, c.booleanType}) == c.neverType)

	objectConstrainedParameter := c.newTypeParameter(ast.NewSymbol())
	objectConstrainedParameter.AsTypeParameter().constraint = c.nonPrimitiveType
	emit("inter.typeVar.objectConstraint", c.getIntersectionType([]*Type{objectConstrainedParameter, c.nonPrimitiveType}) == objectConstrainedParameter)
	emit("inter.typeVar.objectStringConflict", c.getIntersectionType([]*Type{objectConstrainedParameter, c.stringType}) == c.neverType)

	emptyObjectConstrainedParameter := c.newTypeParameter(ast.NewSymbol())
	emptyObjectConstrainedParameter.AsTypeParameter().constraint = emptyObjectForIntersection
	emit("inter.typeVar.emptyObjectConstraint", c.getIntersectionType([]*Type{emptyObjectConstrainedParameter, emptyObjectForIntersection}) == emptyObjectConstrainedParameter)

	anonymous1 := c.newObjectType(ObjectFlagsAnonymous, nil)
	anonymous2 := c.newObjectType(ObjectFlagsAnonymous, nil)
	emit("compare.anonymousObject.forward", oracleSign(CompareTypes(anonymous1, anonymous2)))
	emit("compare.anonymousObject.reverse", oracleSign(CompareTypes(anonymous2, anonymous1)))

	return lines
}

func runReferenceAndParameterOracle() []string {
	var lines []string
	emit := func(key string, value any) {
		lines = append(lines, fmt.Sprintf("%s\t%v", key, value))
	}

	c := &Checker{strictNullChecks: true, exactOptionalPropertyTypes: false}
	initializePrimitiveOracle(c)
	sA := c.getStringLiteralType("a")
	n2 := c.getNumberLiteralType(2)
	symbol := ast.NewSymbol()
	target := c.newObjectType(ObjectFlagsInterface, symbol)
	targetInterface := target.AsInterfaceType()
	targetInterface.instantiations = make(map[CacheHashKey]*Type)
	args := []*Type{sA, n2}
	refType := c.createTypeReference(target, args)
	emit("ref.flags", uint32(refType.flags))
	emit("ref.objectFlags", uint32(refType.objectFlags))
	emit("ref.kind", uint8(refType.kind))
	emit("ref.targetIdentity", refType.Target() == target)
	emit("ref.targetInterfaceIdentity", refType.TargetInterfaceType() == targetInterface)
	emit("ref.symbolIdentity", refType.Symbol() == symbol)
	emit("ref.argsCount", len(c.getTypeArguments(refType)))
	emit("ref.arg0Identity", c.getTypeArguments(refType)[0] == sA)
	emit("ref.arg1Identity", c.getTypeArguments(refType)[1] == n2)
	emit("ref.cacheSize", len(targetInterface.instantiations))
	emit("ref.cacheIdentity", c.createTypeReference(target, []*Type{sA, n2}) == refType)
	refReversed := c.createTypeReference(target, []*Type{n2, sA})
	emit("ref.reversedDistinct", refReversed != refType)
	emit("ref.reversedArgs", c.getTypeArguments(refReversed)[0] == n2 && c.getTypeArguments(refReversed)[1] == sA)
	emit("ref.cacheSizeTwo", len(targetInterface.instantiations))
	refWithFlags := c.createTypeReferenceEx(target, []*Type{sA, n2}, ObjectFlagsNonInferrableType)
	emit("ref.cachedIgnoresNewFlags", refWithFlags == refType && refWithFlags.objectFlags == refType.objectFlags)
	refOne := c.createTypeReferenceEx(target, []*Type{sA}, ObjectFlagsContainsWideningType)
	emit("ref.extraFlags", uint32(refOne.objectFlags))
	propArg := c.newIntrinsicTypeEx(
		TypeFlagsString,
		"prop",
		ObjectFlagsContainsWideningType|ObjectFlagsContainsObjectOrArrayLiteral|ObjectFlagsNonInferrableType,
	)
	refProp := c.createTypeReference(target, []*Type{propArg})
	emit("ref.propagatingFlags", uint32(refProp.objectFlags))

	nilRef := c.createTypeReference(target, nil)
	emptyRef := c.createTypeReference(target, []*Type{})
	emit("ref.nilEmptySame", nilRef == emptyRef)
	emit("ref.nilArgsNil", nilRef.AsTypeReference().resolvedTypeArguments == nil)
	target2 := c.newObjectType(ObjectFlagsInterface, nil)
	target2Interface := target2.AsInterfaceType()
	target2Interface.instantiations = make(map[CacheHashKey]*Type)
	emptyFirstRef := c.createTypeReference(target2, []*Type{})
	emptyFirstArgs := c.getTypeArguments(emptyFirstRef)
	emit("ref.emptyFirstNonNil", emptyFirstArgs != nil)
	emit("ref.emptyFirstLength", len(emptyFirstArgs))
	target2Ref := c.createTypeReference(target2, []*Type{sA, n2})
	emit("ref.perTargetIsolation", target2Ref != refType)
	emit("ref.perTargetCache", len(target2Interface.instantiations))

	sharedTarget := c.newObjectType(ObjectFlagsInterface, nil)
	sharedTarget.AsInterfaceType().instantiations = make(map[CacheHashKey]*Type)
	sharedArgs := []*Type{sA, n2}
	sharedRef := c.createTypeReference(sharedTarget, sharedArgs)
	sharedArgs[0] = propArg
	emit("ref.argsShare", c.getTypeArguments(sharedRef)[0] == propArg)
	tupleTarget := c.newObjectType(ObjectFlagsTuple, nil)
	tupleTarget.AsInterfaceType().instantiations = make(map[CacheHashKey]*Type)
	tupleRef := c.createTypeReference(tupleTarget, []*Type{sA})
	emit("ref.tupleTargetIdentity", tupleRef.TargetTupleType() == tupleTarget.AsTupleType())
	emit("ref.tupleTargetInterface", tupleRef.TargetInterfaceType() == tupleTarget.AsInterfaceType())

	sourceRef := refType
	sourceRef.objectFlags |= ObjectFlagsMembersResolved
	cloneRef := c.cloneTypeReference(sourceRef)
	emit("clone.distinct", cloneRef != sourceRef)
	emit("clone.objectFlags", uint32(cloneRef.objectFlags))
	emit("clone.targetIdentity", cloneRef.Target() == refType.Target())
	emit("clone.args0Identity", c.getTypeArguments(cloneRef)[0] == sA)
	emit("clone.symbolIdentity", cloneRef.Symbol() == refType.Symbol())
	emit("clone.cacheUnchanged", len(targetInterface.instantiations))

	c.emptyGenericType = c.newObjectType(ObjectFlagsAnonymous, nil)
	emit("ref.tryEmptyGenericUnknown", c.tryCreateTypeReference(c.emptyGenericType, []*Type{sA}) == c.unknownType)

	p := &Checker{strictNullChecks: true, exactOptionalPropertyTypes: false}
	initializePrimitiveOracle(p)
	tpString := p.newTypeParameter(ast.NewSymbol())
	tpString.AsTypeParameter().constraint = p.stringType
	tpUnconstrained := p.newTypeParameter(nil)
	emit("tp.constraint", p.getConstraintFromTypeParameter(tpString) == p.stringType)
	emit("tp.constraintNonParameter", p.getConstraintFromTypeParameter(p.stringType) == nil)
	emit("tp.constraintOrUnknown", p.getConstraintOrUnknownFromTypeParameter(tpString) == p.stringType)
	emit("tp.constraintOrUnknownAbsent", p.getConstraintOrUnknownFromTypeParameter(tpUnconstrained) == p.unknownType)
	emit("tp.constraintOfTypeParameter", p.getConstraintOfTypeParameter(tpString) == p.stringType)
	emit("tp.baseConstraint", p.getBaseConstraintOfType(tpString) == p.stringType)
	emit("tp.baseConstraintCache", tpString.AsTypeParameter().resolvedBaseConstraint == p.stringType)
	emit("tp.baseConstraintOrType", p.getBaseConstraintOrType(tpUnconstrained) == tpUnconstrained)
	emit("tp.unconstrainedNil", p.getBaseConstraintOfType(tpUnconstrained) == nil)
	emit("tp.constraintOfNonParameter", p.getConstraintOfTypeParameter(p.stringType) == nil)
	emit("tp.constraintOfPrimitive", p.getConstraintOfType(p.stringType) == nil)

	tpChain := p.newTypeParameter(nil)
	tpChain.AsTypeParameter().constraint = tpString
	emit("tp.chainConstraint", p.getConstraintOfType(tpChain) == tpString)
	emit("tp.chainBaseConstraint", p.getBaseConstraintOfType(tpChain) == p.stringType)
	emit("tp.chainCache", tpChain.AsTypeParameter().resolvedBaseConstraint == p.stringType)

	uCore := p.getUnionType([]*Type{p.stringType, p.numberType})
	tpUnionConstraint := p.newTypeParameter(nil)
	tpUnionConstraint.AsTypeParameter().constraint = uCore
	emit("tp.unionConstraint", p.getBaseConstraintOfType(tpUnionConstraint) == uCore)
	uTypeVariable := p.getUnionType([]*Type{tpString, p.numberType})
	emit("tp.unionBaseMapped", p.getBaseConstraintOfType(uTypeVariable) == uCore)
	emit("tp.unionBaseCached", uTypeVariable.AsUnionType().resolvedBaseConstraint == uCore)
	rawIntersection := p.newIntersectionType(ObjectFlagsNone, []*Type{tpString, p.numberType})
	noSuperIntersection := p.getIntersectionTypeEx([]*Type{p.stringType, sA}, IntersectionFlagsNoSupertypeReduction, nil)
	tpIntersectionConstraint := p.newTypeParameter(nil)
	tpIntersectionConstraint.AsTypeParameter().constraint = noSuperIntersection
	emit("tp.intersectionConstraint", p.getBaseConstraintOfType(tpIntersectionConstraint) == noSuperIntersection)
	emit("tp.typeVariableIntersectionBase", p.getBaseConstraintOfType(rawIntersection) == p.neverType)

	tpCircularA := p.newTypeParameter(nil)
	tpCircularB := p.newTypeParameter(nil)
	tpCircularA.AsTypeParameter().constraint = tpCircularB
	tpCircularB.AsTypeParameter().constraint = tpCircularA
	emit("tp.circularConstraint", p.getConstraintOfTypeParameter(tpCircularA) == nil)
	emit("tp.circularBase", p.getBaseConstraintOfType(tpCircularA) == nil)

	tpDefault := p.newTypeParameter(nil)
	tpDefault.AsTypeParameter().resolvedDefaultType = p.numberType
	emit("tp.default", p.getDefaultFromTypeParameter(tpDefault) == p.numberType)
	emit("tp.defaultResolved", p.getResolvedTypeParameterDefault(tpDefault) == p.numberType)
	emit("tp.defaultAbsent", p.getDefaultFromTypeParameter(tpString) == nil)
	emit("tp.defaultNonParameter", p.getDefaultFromTypeParameter(p.stringType) == nil)
	emit("tp.defaultTypeArgJS", p.getDefaultTypeArgumentType(true) == p.anyType)
	emit("tp.defaultTypeArgTS", p.getDefaultTypeArgumentType(false) == p.unknownType)
	emit("tp.minCountNil", p.getMinTypeArgumentCount(nil))
	emit("tp.minCountTwo", p.getMinTypeArgumentCount([]*Type{tpUnconstrained, tpString}))

	tpDistributed := p.newTypeParameter(nil)
	tpDistributed.AsTypeParameter().constraint = p.stringType
	tpDistributed.AsTypeParameter().isDistributed = true
	emit("tp.nonDistributed", getNonDistributedTypeParameter(tpDistributed) == p.stringType)
	emit("tp.nonDistributedRegular", getNonDistributedTypeParameter(tpUnconstrained) == tpUnconstrained)
	emit("tp.actualDistributed", p.getActualTypeVariable(tpDistributed) == p.stringType)
	emit("tp.actualRegular", p.getActualTypeVariable(tpUnconstrained) == tpUnconstrained)
	subDistributed := p.newSubstitutionType(tpDistributed, p.stringType)
	subRegular := p.newSubstitutionType(tpString, p.stringType)
	emit("tp.actualSubstitutionDistributed", p.getActualTypeVariable(subDistributed) == p.stringType)
	emit("tp.actualSubstitutionRegular", p.getActualTypeVariable(subRegular) == tpString)
	tpThis := p.newTypeParameter(nil)
	tpThis.AsTypeParameter().constraint = p.stringType
	tpThis.AsTypeParameter().isThisType = true
	emit("tp.thisGuard", isThisTypeParameter(tpThis))
	emit("tp.nonThisGuard", isThisTypeParameter(tpString))

	p.stringNumberSymbolType = p.getUnionType([]*Type{p.stringType, p.numberType, p.esSymbolType})
	indexType := p.newIndexType(p.stringType, IndexFlagsNone)
	emit("tp.indexBase", p.getBaseConstraintOfType(indexType) == p.stringNumberSymbolType)
	subUnknown := p.newSubstitutionType(p.stringType, p.unknownType)
	emit("tp.substitutionUnknownBase", p.getBaseConstraintOfType(subUnknown) == p.stringType)
	subConstrained := p.newSubstitutionType(p.unknownType, p.stringType)
	emit("tp.substitutionConstrainedBase", p.getBaseConstraintOfType(subConstrained) == p.stringType)
	coreUnionBase := p.getBaseConstraintOfType(uCore)
	emit("tp.unionBaseIdentity", coreUnionBase == uCore)
	emit("tp.unionBaseCacheIdentity", uCore.AsUnionType().resolvedBaseConstraint == uCore)
	indexedUnchanged := p.newIndexedAccessType(p.stringType, p.numberType, AccessFlagsNone)
	emit("tp.actualIndexedUnchanged", p.getActualTypeVariable(indexedUnchanged) == indexedUnchanged)

	return lines
}

func runTypeParameterConstraintOracle() []string {
	var lines []string
	emit := func(key string, value any) {
		lines = append(lines, fmt.Sprintf("%s\t%v", key, value))
	}

	c := &Checker{strictNullChecks: true, exactOptionalPropertyTypes: false}
	initializeTupleOracle(c)
	c.stringNumberSymbolType = c.getUnionType([]*Type{c.stringType, c.numberType, c.esSymbolType})
	factory := ast.NewNodeFactory(ast.NodeFactoryHooks{})
	rootStatement := factory.NewExpressionStatement(factory.NewIdentifier("root"))

	makeInfer := func(name string) (*ast.Node, *Type, *ast.Symbol) {
		symbol := ast.NewSymbol()
		symbol.SetFlags(ast.SymbolFlagsTypeParameter)
		declaration := factory.NewTypeParameterDeclaration(nil, factory.NewIdentifier(name), nil, nil, nil)
		declaration.AsTypeParameterDeclaration().Symbol = symbol
		symbol.SetDeclarations([]*ast.Node{declaration})
		inferNode := factory.NewInferTypeNode(declaration)
		declaration.Parent = inferNode
		return inferNode, c.getDeclaredTypeOfTypeParameter(symbol), symbol
	}

	explicitSymbol := ast.NewSymbol()
	explicitSymbol.SetFlags(ast.SymbolFlagsTypeParameter)
	explicitConstraintNode := factory.NewKeywordTypeNode(ast.KindStringKeyword)
	explicitDeclaration := factory.NewTypeParameterDeclaration(nil, factory.NewIdentifier("T"), explicitConstraintNode, nil, nil)
	explicitDeclaration.AsTypeParameterDeclaration().Symbol = explicitSymbol
	explicitSymbol.SetDeclarations([]*ast.Node{explicitDeclaration})
	explicitAliasBody := factory.NewIdentifier("ExplicitBody")
	explicitAlias := factory.NewTypeAliasDeclaration(nil, factory.NewIdentifier("ExplicitAlias"), nil, explicitAliasBody)
	explicitAliasBody.Parent = explicitAlias
	explicitDeclaration.Parent = explicitAlias
	explicitConstraintNode.Parent = explicitDeclaration
	explicitType := c.getDeclaredTypeOfTypeParameter(explicitSymbol)
	explicitResult := c.getConstraintFromTypeParameter(explicitType)
	emit("constraint.explicit.identity", explicitResult == c.stringType)
	emit("constraint.explicit.cached", explicitType.AsTypeParameter().constraint == explicitResult)

	anySymbol := ast.NewSymbol()
	anySymbol.SetFlags(ast.SymbolFlagsTypeParameter)
	anyConstraintNode := factory.NewKeywordTypeNode(ast.KindAnyKeyword)
	anyDeclaration := factory.NewTypeParameterDeclaration(nil, factory.NewIdentifier("A"), anyConstraintNode, nil, nil)
	anyDeclaration.AsTypeParameterDeclaration().Symbol = anySymbol
	anySymbol.SetDeclarations([]*ast.Node{anyDeclaration})
	anyAliasBody := factory.NewIdentifier("AnyBody")
	anyAlias := factory.NewTypeAliasDeclaration(nil, factory.NewIdentifier("AnyAlias"), nil, anyAliasBody)
	anyAliasBody.Parent = anyAlias
	anyDeclaration.Parent = anyAlias
	anyConstraintNode.Parent = anyDeclaration
	anyType := c.getDeclaredTypeOfTypeParameter(anySymbol)
	emit("constraint.any.regularUnknown", c.getConstraintFromTypeParameter(anyType) == c.unknownType)

	mappedAnySymbol := ast.NewSymbol()
	mappedAnySymbol.SetFlags(ast.SymbolFlagsTypeParameter)
	mappedAnyConstraintNode := factory.NewKeywordTypeNode(ast.KindAnyKeyword)
	mappedAnyDeclaration := factory.NewTypeParameterDeclaration(nil, factory.NewIdentifier("K"), mappedAnyConstraintNode, nil, nil)
	mappedAnyDeclaration.AsTypeParameterDeclaration().Symbol = mappedAnySymbol
	mappedAnySymbol.SetDeclarations([]*ast.Node{mappedAnyDeclaration})
	mappedAnyNode := factory.NewMappedTypeNode(nil, mappedAnyDeclaration, nil, nil, nil, nil)
	mappedAnyDeclaration.Parent = mappedAnyNode
	mappedAnyNode.Parent = rootStatement
	mappedAnyConstraintNode.Parent = mappedAnyDeclaration
	mappedAnyType := c.getDeclaredTypeOfTypeParameter(mappedAnySymbol)
	emit("constraint.any.mappedKey", c.getConstraintFromTypeParameter(mappedAnyType) == c.stringNumberSymbolType)

	targetSource := c.newTypeParameter(nil)
	targetSource.AsTypeParameter().constraint = c.stringType
	targetParameter := c.newTypeParameter(nil)
	targetParameter.AsTypeParameter().constraint = targetSource
	instantiatedTarget := c.newTypeParameter(ast.NewSymbol())
	instantiatedTarget.AsTypeParameter().target = targetParameter
	instantiatedTarget.AsTypeParameter().mapper = newSimpleTypeMapper(targetSource, c.numberType)
	emit("constraint.target.mapped", c.getConstraintFromTypeParameter(instantiatedTarget) == c.numberType)

	plainInfer, plainType, _ := makeInfer("Plain")
	plainHolder := factory.NewTypeLiteralNode(nil)
	plainInfer.Parent = plainHolder
	plainHolder.Parent = rootStatement
	emit("constraint.infer.plainNil", c.getConstraintFromTypeParameter(plainType) == nil)

	expectedUnknownArray := c.createArrayType(c.unknownType)
	restParameterInfer, restParameterType, _ := makeInfer("P")
	restParameterNode := factory.NewParameterDeclaration(
		nil,
		factory.NewToken(ast.KindDotDotDotToken),
		factory.NewIdentifier("args"),
		nil,
		restParameterInfer,
		nil,
	)
	restParameterInfer.Parent = restParameterNode
	emit("constraint.infer.restParameter", c.getConstraintFromTypeParameter(restParameterType) == expectedUnknownArray)

	restTypeInfer, restTypeParameter, _ := makeInfer("R")
	restTypeNode := factory.NewRestTypeNode(restTypeInfer)
	restTypeInfer.Parent = restTypeNode
	emit("constraint.infer.restType", c.getConstraintFromTypeParameter(restTypeParameter) == expectedUnknownArray)

	namedTupleInfer, namedTupleParameter, _ := makeInfer("N")
	namedTupleNode := factory.NewNamedTupleMember(
		factory.NewToken(ast.KindDotDotDotToken),
		factory.NewIdentifier("rest"),
		nil,
		namedTupleInfer,
	)
	namedTupleInfer.Parent = namedTupleNode
	emit("constraint.infer.namedTupleRest", c.getConstraintFromTypeParameter(namedTupleParameter) == expectedUnknownArray)

	templateInfer, templateParameter, _ := makeInfer("S")
	templateLiteralNode := factory.NewTemplateTail("`", "`", ast.TokenFlagsNone)
	templateSpanNode := factory.NewTemplateLiteralTypeSpan(templateInfer, templateLiteralNode)
	templateInfer.Parent = templateSpanNode
	templateLiteralNode.Parent = templateSpanNode
	emit("constraint.infer.templateSpan", c.getConstraintFromTypeParameter(templateParameter) == c.stringType)

	mappedKeyInfer, mappedKeyParameter, _ := makeInfer("K")
	mappedKeyDeclaration := factory.NewTypeParameterDeclaration(nil, factory.NewIdentifier("K"), mappedKeyInfer, nil, nil)
	mappedKeyInfer.Parent = mappedKeyDeclaration
	mappedKeyNode := factory.NewMappedTypeNode(nil, mappedKeyDeclaration, nil, nil, nil, nil)
	mappedKeyDeclaration.Parent = mappedKeyNode
	emit("constraint.infer.mappedKey", c.getConstraintFromTypeParameter(mappedKeyParameter) == c.stringNumberSymbolType)

	fooStringParameter := c.newTypeParameter(nil)
	fooStringParameter.AsTypeParameter().constraint = c.stringType
	fooDependentParameter := c.newTypeParameter(nil)
	fooDependentParameter.AsTypeParameter().constraint = fooStringParameter
	sharedSymbol := ast.NewSymbol()
	sharedSymbol.SetFlags(ast.SymbolFlagsTypeParameter)
	sharedFirstDeclaration := factory.NewTypeParameterDeclaration(nil, factory.NewIdentifier("X"), nil, nil, nil)
	sharedFirstDeclaration.AsTypeParameterDeclaration().Symbol = sharedSymbol
	sharedSecondDeclaration := factory.NewTypeParameterDeclaration(nil, factory.NewIdentifier("X"), nil, nil, nil)
	sharedSecondDeclaration.AsTypeParameterDeclaration().Symbol = sharedSymbol
	sharedSymbol.SetDeclarations([]*ast.Node{sharedFirstDeclaration, sharedSecondDeclaration})
	sharedFirstInfer := factory.NewInferTypeNode(sharedFirstDeclaration)
	sharedFirstDeclaration.Parent = sharedFirstInfer
	sharedSecondInfer := factory.NewInferTypeNode(sharedSecondDeclaration)
	sharedSecondDeclaration.Parent = sharedSecondInfer
	sharedType := c.getDeclaredTypeOfTypeParameter(sharedSymbol)
	dualReference := factory.NewTypeReferenceNode(
		factory.NewIdentifier("Foo"),
		factory.NewNodeList([]*ast.Node{sharedFirstInfer, sharedSecondInfer}),
	)
	sharedFirstInfer.Parent = dualReference
	sharedSecondInfer.Parent = dualReference
	dualReference.Parent = rootStatement
	dualAliasSymbol := ast.NewSymbol()
	dualAliasSymbol.SetFlags(ast.SymbolFlagsTypeAlias)
	c.symbolNodeLinks.Get(dualReference).resolvedSymbol = dualAliasSymbol
	c.typeAliasLinks.Get(dualAliasSymbol).typeParameters = []*Type{fooStringParameter, fooDependentParameter}
	c.typeNodeLinks.Get(dualReference).resolvedType = c.stringType
	emit("constraint.infer.reference", c.getConstraintFromTypeParameter(sharedType) == c.stringType)
	emit("constraint.infer.referenceCached", sharedType.AsTypeParameter().constraint == c.stringType)
	emit("constraint.infer.omitTypeReferenceNil", c.getInferredTypeParameterConstraint(sharedType, true) == nil)

	barStringParameter := c.newTypeParameter(nil)
	barStringParameter.AsTypeParameter().constraint = c.stringType
	barDependentParameter := c.newTypeParameter(nil)
	barDependentParameter.AsTypeParameter().constraint = barStringParameter
	barInfer, barType, _ := makeInfer("Y")
	barParenthesized := factory.NewParenthesizedTypeNode(barInfer)
	barInfer.Parent = barParenthesized
	barStringArgument := factory.NewKeywordTypeNode(ast.KindStringKeyword)
	barReference := factory.NewTypeReferenceNode(
		factory.NewIdentifier("Bar"),
		factory.NewNodeList([]*ast.Node{barStringArgument, barParenthesized}),
	)
	barStringArgument.Parent = barReference
	barParenthesized.Parent = barReference
	barReference.Parent = rootStatement
	barAliasSymbol := ast.NewSymbol()
	barAliasSymbol.SetFlags(ast.SymbolFlagsTypeAlias)
	c.symbolNodeLinks.Get(barReference).resolvedSymbol = barAliasSymbol
	c.typeAliasLinks.Get(barAliasSymbol).typeParameters = []*Type{barStringParameter, barDependentParameter}
	c.typeNodeLinks.Get(barReference).resolvedType = c.stringType
	emit("constraint.infer.parenthesizedReference", c.getConstraintFromTypeParameter(barType) == c.stringType)

	intersectionSymbol := ast.NewSymbol()
	intersectionSymbol.SetFlags(ast.SymbolFlagsTypeParameter)
	intersectionFirstDeclaration := factory.NewTypeParameterDeclaration(nil, factory.NewIdentifier("Z"), nil, nil, nil)
	intersectionFirstDeclaration.AsTypeParameterDeclaration().Symbol = intersectionSymbol
	intersectionSecondDeclaration := factory.NewTypeParameterDeclaration(nil, factory.NewIdentifier("Z"), nil, nil, nil)
	intersectionSecondDeclaration.AsTypeParameterDeclaration().Symbol = intersectionSymbol
	intersectionSymbol.SetDeclarations([]*ast.Node{intersectionFirstDeclaration, intersectionSecondDeclaration})
	intersectionFirstInfer := factory.NewInferTypeNode(intersectionFirstDeclaration)
	intersectionFirstDeclaration.Parent = intersectionFirstInfer
	intersectionSecondInfer := factory.NewInferTypeNode(intersectionSecondDeclaration)
	intersectionSecondDeclaration.Parent = intersectionSecondInfer
	intersectionType := c.getDeclaredTypeOfTypeParameter(intersectionSymbol)
	intersectionParameter := c.newTypeParameter(nil)
	intersectionLiteral := c.getStringLiteralType("a")
	intersectionParameter.AsTypeParameter().constraint = intersectionLiteral
	intersectionReference := factory.NewTypeReferenceNode(
		factory.NewIdentifier("Single"),
		factory.NewNodeList([]*ast.Node{intersectionFirstInfer}),
	)
	intersectionFirstInfer.Parent = intersectionReference
	intersectionReference.Parent = rootStatement
	intersectionAliasSymbol := ast.NewSymbol()
	intersectionAliasSymbol.SetFlags(ast.SymbolFlagsTypeAlias)
	c.symbolNodeLinks.Get(intersectionReference).resolvedSymbol = intersectionAliasSymbol
	c.typeAliasLinks.Get(intersectionAliasSymbol).typeParameters = []*Type{intersectionParameter}
	c.typeNodeLinks.Get(intersectionReference).resolvedType = c.stringType
	intersectionRest := factory.NewRestTypeNode(intersectionSecondInfer)
	intersectionSecondInfer.Parent = intersectionRest
	intersectionRest.Parent = rootStatement
	expectedIntersection := c.getIntersectionType([]*Type{intersectionLiteral, expectedUnknownArray})
	emit("constraint.infer.multipleIntersection", c.getConstraintFromTypeParameter(intersectionType) == expectedIntersection)

	runMappedConditional := func(prefix string, constraintNode *ast.Node, expected *Type) {
		inferNode, inferredType, _ := makeInfer("U")
		mappedParameter := factory.NewTypeParameterDeclaration(nil, factory.NewIdentifier("P"), nil, nil, nil)
		mappedNode := factory.NewMappedTypeNode(nil, mappedParameter, nil, nil, inferNode, nil)
		mappedParameter.Parent = mappedNode
		inferNode.Parent = mappedNode

		checkSymbol := ast.NewSymbol()
		checkSymbol.SetFlags(ast.SymbolFlagsTypeParameter)
		checkParameter := factory.NewTypeParameterDeclaration(nil, factory.NewIdentifier("Q"), constraintNode, nil, nil)
		checkParameter.AsTypeParameterDeclaration().Symbol = checkSymbol
		checkSymbol.SetDeclarations([]*ast.Node{checkParameter})
		if constraintNode != nil {
			constraintNode.Parent = checkParameter
		}
		checkParameterType := c.getDeclaredTypeOfTypeParameter(checkSymbol)
		checkTypeNode := factory.NewTypeReferenceNode(factory.NewIdentifier("CheckMapped"), nil)
		checkMappedNode := factory.NewMappedTypeNode(nil, checkParameter, nil, nil, checkTypeNode, nil)
		checkParameter.Parent = checkMappedNode
		checkTypeNode.Parent = checkMappedNode
		c.typeNodeLinks.Get(checkTypeNode).resolvedType = checkParameterType
		trueNode := factory.NewKeywordTypeNode(ast.KindStringKeyword)
		falseNode := factory.NewKeywordTypeNode(ast.KindNumberKeyword)
		conditionalNode := factory.NewConditionalTypeNode(checkMappedNode, mappedNode, trueNode, falseNode)
		checkMappedNode.Parent = conditionalNode
		mappedNode.Parent = conditionalNode
		trueNode.Parent = conditionalNode
		falseNode.Parent = conditionalNode
		conditionalNode.Parent = rootStatement
		emit("constraint.infer."+prefix, c.getConstraintFromTypeParameter(inferredType) == expected)
	}

	runMappedConditional("mappedConditionalString", factory.NewKeywordTypeNode(ast.KindStringKeyword), c.stringType)
	runMappedConditional("mappedConditionalConstraint", factory.NewKeywordTypeNode(ast.KindNumberKeyword), c.numberType)

	parenthesizedConditionalInfer, parenthesizedConditionalType, _ := makeInfer("V")
	parenthesizedTemplate := factory.NewParenthesizedTypeNode(parenthesizedConditionalInfer)
	parenthesizedConditionalInfer.Parent = parenthesizedTemplate
	conditionalMappedParameter := factory.NewTypeParameterDeclaration(nil, factory.NewIdentifier("P"), nil, nil, nil)
	conditionalMapped := factory.NewMappedTypeNode(nil, conditionalMappedParameter, nil, nil, parenthesizedTemplate, nil)
	conditionalMappedParameter.Parent = conditionalMapped
	parenthesizedTemplate.Parent = conditionalMapped
	conditionalCheckSymbol := ast.NewSymbol()
	conditionalCheckSymbol.SetFlags(ast.SymbolFlagsTypeParameter)
	conditionalCheckParameter := factory.NewTypeParameterDeclaration(nil, factory.NewIdentifier("Q"), nil, nil, nil)
	conditionalCheckParameter.AsTypeParameterDeclaration().Symbol = conditionalCheckSymbol
	conditionalCheckSymbol.SetDeclarations([]*ast.Node{conditionalCheckParameter})
	conditionalCheckType := c.getDeclaredTypeOfTypeParameter(conditionalCheckSymbol)
	conditionalCheckNodeType := factory.NewTypeReferenceNode(factory.NewIdentifier("CheckMapped"), nil)
	conditionalCheckMapped := factory.NewMappedTypeNode(nil, conditionalCheckParameter, nil, nil, conditionalCheckNodeType, nil)
	conditionalCheckParameter.Parent = conditionalCheckMapped
	conditionalCheckNodeType.Parent = conditionalCheckMapped
	c.typeNodeLinks.Get(conditionalCheckNodeType).resolvedType = conditionalCheckType
	conditionalTrue := factory.NewKeywordTypeNode(ast.KindStringKeyword)
	conditionalFalse := factory.NewKeywordTypeNode(ast.KindNumberKeyword)
	parenthesizedConditional := factory.NewConditionalTypeNode(
		conditionalCheckMapped,
		conditionalMapped,
		conditionalTrue,
		conditionalFalse,
	)
	conditionalCheckMapped.Parent = parenthesizedConditional
	conditionalMapped.Parent = parenthesizedConditional
	conditionalTrue.Parent = parenthesizedConditional
	conditionalFalse.Parent = parenthesizedConditional
	parenthesizedConditional.Parent = rootStatement
	emit("constraint.infer.mappedConditionalParenthesizedNil", c.getConstraintFromTypeParameter(parenthesizedConditionalType) == nil)

	return lines
}

func runMapperInstantiationOracle() []string {
	var lines []string
	emit := func(key string, value any) {
		lines = append(lines, fmt.Sprintf("%s\t%v", key, value))
	}

	c := &Checker{strictNullChecks: true, exactOptionalPropertyTypes: false}
	initializePrimitiveOracle(c)
	tpA := c.newTypeParameter(ast.NewSymbol())
	tpB := c.newTypeParameter(ast.NewSymbol())
	tpC := c.newTypeParameter(ast.NewSymbol())
	tpThis := c.newTypeParameter(ast.NewSymbol())
	tpThis.AsTypeParameter().isThisType = true

	simple := newSimpleTypeMapper(tpA, c.stringType)
	emit("mapper.simple.kind", uint8(simple.Kind()))
	emit("mapper.simple.mapped", simple.Map(tpA) == c.stringType)
	emit("mapper.simple.unmapped", simple.Map(tpB) == tpB)
	emit("mapper.simple.thisOnlyFalse", simple.MapsThisOnly())
	simpleThis := newSimpleTypeMapper(tpThis, c.numberType)
	emit("mapper.simple.thisOnlyTrue", simpleThis.MapsThisOnly())

	arrayMapper := newTypeMapper([]*Type{tpA, tpB}, []*Type{c.stringType, c.numberType})
	emit("mapper.array.kind", uint8(arrayMapper.Kind()))
	emit("mapper.array.first", arrayMapper.Map(tpA) == c.stringType)
	emit("mapper.array.second", arrayMapper.Map(tpB) == c.numberType)
	emit("mapper.array.unmapped", arrayMapper.Map(tpC) == tpC)
	emit("mapper.array.thisOnlyFalse", arrayMapper.MapsThisOnly())
	emit("mapper.singleFactory.kind", uint8(newTypeMapper([]*Type{tpA}, []*Type{c.stringType}).Kind()))
	emit("mapper.arrayThisOnly", newArrayTypeMapper([]*Type{tpThis}, []*Type{c.numberType}).MapsThisOnly())

	arraySingle := newArrayToSingleTypeMapper([]*Type{tpA, tpB}, c.unknownType)
	emit("mapper.arrayToSingle.kind", uint8(arraySingle.Kind()))
	emit("mapper.arrayToSingle.first", arraySingle.Map(tpA) == c.unknownType)
	emit("mapper.arrayToSingle.second", arraySingle.Map(tpB) == c.unknownType)
	emit("mapper.arrayToSingle.unmapped", arraySingle.Map(tpC) == tpC)
	emit("mapper.arrayToSingle.thisOnly", newArrayToSingleTypeMapper([]*Type{tpThis}, c.unknownType).MapsThisOnly())

	deferredCalls := 0
	deferred := newDeferredTypeMapper([]*Type{tpA}, []func() *Type{
		func() *Type { deferredCalls++; return c.numberType },
	})
	emit("mapper.deferred.kind", uint8(deferred.Kind()))
	emit("mapper.deferred.unmappedNoCall", deferred.Map(tpB) == tpB && deferredCalls == 0)
	emit("mapper.deferred.first", deferred.Map(tpA) == c.numberType && deferredCalls == 1)
	emit("mapper.deferred.reevaluates", deferred.Map(tpA) == c.numberType && deferredCalls == 2)
	emit("mapper.deferred.thisOnly", newDeferredTypeMapper([]*Type{tpThis}, []func() *Type{func() *Type { return c.unknownType }}).MapsThisOnly())

	functionMapper := newFunctionTypeMapper(func(t *Type) *Type {
		if t == tpA {
			return c.stringType
		}
		return t
	})
	emit("mapper.function.kind", uint8(functionMapper.Kind()))
	emit("mapper.function.mapped", functionMapper.Map(tpA) == c.stringType)
	emit("mapper.function.unmapped", functionMapper.Map(tpB) == tpB)

	mAB := newSimpleTypeMapper(tpA, tpB)
	mBString := newSimpleTypeMapper(tpB, c.stringType)
	merged := newMergedTypeMapper(mAB, mBString)
	emit("mapper.merged.kind", uint8(merged.Kind()))
	emit("mapper.merged.chain", merged.Map(tpA) == c.stringType)
	emit("mapper.merged.unmapped", merged.Map(tpC) == tpC)
	emit("mapper.merged.thisOnly", merged.MapsThisOnly())
	emit("mapper.mergeNil", mergeTypeMappers(nil, mBString) == mBString)

	uNumberString := c.getUnionType([]*Type{c.numberType, c.stringType})
	mAUnion := newSimpleTypeMapper(tpA, c.getUnionType([]*Type{tpB, c.numberType}))
	mBStr := newSimpleTypeMapper(tpB, c.stringType)
	composite := c.combineTypeMappers(mAUnion, mBStr)
	emit("mapper.composite.kind", uint8(composite.Kind()))
	emit("mapper.composite.mapped", composite.Map(tpA) == uNumberString)
	emit("mapper.composite.unmapped", composite.Map(tpC) == tpC)
	emit("mapper.combineNil", c.combineTypeMappers(nil, mBStr) == mBStr)
	emit("mapper.mapWithComposite.changed", c.mapTypeWithCompositeMapper(tpA, mAUnion, mBStr) == uNumberString)
	emit("mapper.mapWithComposite.unchanged", c.mapTypeWithCompositeMapper(tpC, mAUnion, mBStr) == tpC)

	baseMapper := newSimpleTypeMapper(tpA, tpB)
	prepended := prependTypeMapping(tpA, tpC, baseMapper)
	appended := appendTypeMapping(baseMapper, tpA, tpC)
	emit("mapper.prepend.kind", uint8(prepended.Kind()))
	emit("mapper.prepend.newWins", prepended.Map(tpA) == tpC)
	emit("mapper.append.kind", uint8(appended.Kind()))
	emit("mapper.append.oldWins", appended.Map(tpA) == tpB)
	emit("mapper.prependNil", prependTypeMapping(tpA, tpC, nil).Kind() == TypeMapperKindSimple)
	emit("mapper.appendNil", appendTypeMapping(nil, tpA, tpC).Kind() == TypeMapperKindSimple)

	tpDistributed := c.newTypeParameter(nil)
	tpDistributed.AsTypeParameter().constraint = c.stringType
	tpDistributed.AsTypeParameter().isDistributed = true
	mStringNumber := newSimpleTypeMapper(c.stringType, c.numberType)
	emit("mapper.nonDistributedMapped", getMappedType(tpDistributed, mStringNumber) == c.numberType)

	inst := &Checker{strictNullChecks: true, exactOptionalPropertyTypes: false}
	initializePrimitiveOracle(inst)
	iA := inst.newTypeParameter(ast.NewSymbol())
	iB := inst.newTypeParameter(ast.NewSymbol())
	iC := inst.newTypeParameter(ast.NewSymbol())
	iD := inst.newTypeParameter(ast.NewSymbol())
	emit("contain.primitive", inst.couldContainTypeVariables(inst.stringType))
	emit("contain.typeParameter", inst.couldContainTypeVariables(iA))
	uContained := inst.getUnionType([]*Type{iA, inst.numberType})
	emit("contain.union", inst.couldContainTypeVariables(uContained))
	emit("contain.unionCachedFlag", uContained.objectFlags&ObjectFlagsCouldContainTypeVariablesComputed != 0 && uContained.objectFlags&ObjectFlagsCouldContainTypeVariables != 0)
	uPlain := inst.getUnionType([]*Type{inst.stringType, inst.numberType})
	emit("contain.plainUnion", inst.couldContainTypeVariables(uPlain))
	emit("contain.plainUnionCachedFlag", uPlain.objectFlags&ObjectFlagsCouldContainTypeVariablesComputed != 0 && uPlain.objectFlags&ObjectFlagsCouldContainTypeVariables == 0)
	containTarget := inst.newObjectType(ObjectFlagsInterface, nil)
	containTarget.AsInterfaceType().instantiations = make(map[CacheHashKey]*Type)
	containRef := inst.createTypeReference(containTarget, []*Type{iA, inst.stringType})
	emit("contain.reference", inst.couldContainTypeVariables(containRef))
	containPlainRef := inst.createTypeReference(containTarget, []*Type{inst.stringType, inst.numberType})
	emit("contain.plainReference", inst.couldContainTypeVariables(containPlainRef))

	mAString := newSimpleTypeMapper(iA, inst.stringType)
	mABPair := newTypeMapper([]*Type{iA, iB}, []*Type{inst.stringType, inst.numberType})
	emit("instantiate.parameter", inst.instantiateType(iA, mAString) == inst.stringType)
	emit("instantiate.parameterUnmapped", inst.instantiateType(iB, mAString) == iB)
	totalBeforePrimitive := inst.TotalInstantiationCount
	emit("instantiate.primitive", inst.instantiateType(inst.stringType, mAString) == inst.stringType)
	emit("instantiate.primitiveNoCount", inst.TotalInstantiationCount == totalBeforePrimitive)
	emit("instantiate.noMapper", inst.instantiateType(iA, nil) == iA)

	refTarget := inst.newObjectType(ObjectFlagsInterface, ast.NewSymbol())
	refTarget.AsInterfaceType().instantiations = make(map[CacheHashKey]*Type)
	refInput := inst.createTypeReference(refTarget, []*Type{iA, iB})
	refInst := inst.instantiateType(refInput, mABPair)
	emit("instantiate.ref.distinct", refInst != refInput)
	emit("instantiate.ref.target", refInst.Target() == refTarget)
	emit("instantiate.ref.args0", inst.getTypeArguments(refInst)[0] == inst.stringType)
	emit("instantiate.ref.args1", inst.getTypeArguments(refInst)[1] == inst.numberType)
	emit("instantiate.ref.originalArgs", inst.getTypeArguments(refInput)[0] == iA)
	emit("instantiate.ref.repeatIdentity", inst.instantiateType(refInput, mABPair) == refInst)
	emit("instantiate.ref.unchangedIdentity", inst.instantiateType(refInput, newSimpleTypeMapper(iC, inst.stringType)) == refInput)

	argsList := []*Type{iA, inst.stringType}
	argsUnchanged := inst.instantiateTypes(argsList, newSimpleTypeMapper(iC, inst.stringType))
	emit("instantiate.list.unchangedSameSlice", &argsUnchanged[0] == &argsList[0])
	argsChanged := inst.instantiateTypes(argsList, mAString)
	emit("instantiate.list.changedNewSlice", &argsChanged[0] != &argsList[0])
	emit("instantiate.list.originalUnchanged", argsList[0] == iA && argsChanged[0] == inst.stringType)
	emit("instantiate.list.nil", inst.instantiateTypes(nil, mAString) == nil)
	emptyArgs := []*Type{}
	emptyArgsResult := inst.instantiateTypes(emptyArgs, mAString)
	emit("instantiate.list.emptySame", emptyArgsResult != nil && len(emptyArgsResult) == 0)
	aliasSymbol := ast.NewSymbol()
	aliasInput := &TypeAlias{symbol: aliasSymbol, typeArguments: []*Type{iA}}
	aliasInst := inst.instantiateTypeAlias(aliasInput, mAString)
	emit("instantiate.alias.symbol", aliasInst.Symbol() == aliasSymbol)
	emit("instantiate.alias.arg", aliasInst.TypeArguments()[0] == inst.stringType)
	emit("instantiate.alias.nil", inst.instantiateTypeAlias(nil, mAString) == nil)

	uStringNumberCore := inst.getUnionType([]*Type{inst.stringType, inst.numberType})
	unionWithVariable := inst.getUnionType([]*Type{iA, inst.numberType})
	emit("instantiate.union.changedCore", inst.instantiateType(unionWithVariable, mAString) == uStringNumberCore)
	emit("instantiate.union.unchanged", inst.instantiateType(unionWithVariable, newSimpleTypeMapper(iC, inst.stringType)) == unionWithVariable)
	unionAliasInput := inst.getUnionTypeEx([]*Type{iA, inst.numberType}, UnionReductionLiteral, aliasInput, nil)
	unionAliasInst := inst.instantiateType(unionAliasInput, mAString)
	emit("instantiate.unionAlias.symbol", unionAliasInst.Alias().Symbol() == aliasSymbol)
	emit("instantiate.unionAlias.arg", unionAliasInst.Alias().TypeArguments()[0] == inst.stringType)
	emit("instantiate.unionAlias.types",
		len(unionAliasInst.Types()) == len(uStringNumberCore.Types()) &&
			unionAliasInst.Types()[0] == uStringNumberCore.Types()[0] &&
			unionAliasInst.Types()[1] == uStringNumberCore.Types()[1])
	plainUnionAliasInput := inst.getUnionTypeEx([]*Type{inst.stringType, inst.numberType}, UnionReductionLiteral, aliasInput, nil)
	plainUnionAliasInst := inst.instantiateType(plainUnionAliasInput, mAString)
	emit("instantiate.unionAliasOnly.distinct", plainUnionAliasInst != plainUnionAliasInput)
	emit("instantiate.unionAliasOnly.symbol", plainUnionAliasInst.Alias().Symbol() == aliasSymbol)
	emit("instantiate.unionAliasOnly.arg", plainUnionAliasInst.Alias().TypeArguments()[0] == inst.stringType)

	rawIntersection := inst.newIntersectionType(ObjectFlagsNone, []*Type{iA, inst.stringType})
	emit("instantiate.intersection.toLiteral", inst.instantiateType(rawIntersection, mAString) == inst.stringType)
	emit("instantiate.intersection.unchanged", inst.instantiateType(rawIntersection, newSimpleTypeMapper(iC, inst.stringType)) == rawIntersection)
	mANumber := newSimpleTypeMapper(iA, inst.numberType)
	emit("instantiate.intersection.toNever", inst.instantiateType(rawIntersection, mANumber) == inst.neverType)

	valueTuple := inst.newObjectType(ObjectFlagsTuple, nil)
	valueTuple.AsTupleType().combinedFlags = ElementFlagsRequired
	valueTuple.AsTupleType().elementInfos = []TupleElementInfo{{flags: ElementFlagsRequired}}
	valueTuple.AsInterfaceType().instantiations = make(map[CacheHashKey]*Type)
	tupleInput := inst.createTypeReference(valueTuple, []*Type{iA})
	tupleInst := inst.instantiateType(tupleInput, mAString)
	emit("instantiate.tuple.mapped", inst.getTypeArguments(tupleInst)[0] == inst.stringType)
	emit("instantiate.tuple.target", tupleInst.TargetTupleType() == valueTuple.AsTupleType())

	subAny := inst.newSubstitutionType(iA, inst.anyType)
	emit("instantiate.substitution.any", inst.instantiateType(subAny, mAString) == inst.stringType)
	subUnknown := inst.newSubstitutionType(iA, inst.unknownType)
	emit("instantiate.substitution.unknown", inst.instantiateType(subUnknown, mAString) == inst.stringType)
	mAToB := newSimpleTypeMapper(iA, iB)
	subNoInfer := inst.newSubstitutionType(iA, inst.unknownType)
	subNoInferResult := inst.instantiateType(subNoInfer, mAToB)
	directNoInfer := inst.getOrCreateSubstitutionType(iB, inst.unknownType)
	emit("instantiate.substitution.noInferIdentity", subNoInferResult == directNoInfer)
	emit("instantiate.substitution.noInferBase", subNoInferResult.AsSubstitutionType().BaseType() == iB)
	emit("instantiate.substitution.noInferConstraint", subNoInferResult.AsSubstitutionType().SubstConstraint() == inst.unknownType)
	subGeneric := inst.newSubstitutionType(iA, iC)
	mABToCD := newTypeMapper([]*Type{iA, iC}, []*Type{iB, iD})
	subGenericResult := inst.instantiateType(subGeneric, mABToCD)
	directGeneric := inst.getSubstitutionType(iB, iD)
	emit("instantiate.substitution.genericIdentity", subGenericResult == directGeneric)
	emit("instantiate.substitution.genericBase", subGenericResult.AsSubstitutionType().BaseType() == iB)
	emit("instantiate.substitution.genericConstraint", subGenericResult.AsSubstitutionType().SubstConstraint() == iD)
	emit("substitution.vacuousUnknown", inst.getSubstitutionType(iB, inst.unknownType) == iB)
	emit("substitution.vacuousSame", inst.getSubstitutionType(iB, iB) == iB)
	emit("substitution.vacuousAnyBase", inst.getSubstitutionType(inst.anyType, inst.stringType) == inst.anyType)
	emit("substitution.cacheCount", len(inst.substitutionTypes))

	mapperCacheChecker := &Checker{strictNullChecks: true, exactOptionalPropertyTypes: false}
	initializePrimitiveOracle(mapperCacheChecker)
	cTp := mapperCacheChecker.newTypeParameter(nil)
	cTarget := mapperCacheChecker.newObjectType(ObjectFlagsInterface, nil)
	cTarget.AsInterfaceType().instantiations = make(map[CacheHashKey]*Type)
	cRef := mapperCacheChecker.createTypeReference(cTarget, []*Type{cTp, cTp})
	cMapper := newSimpleTypeMapper(cTp, mapperCacheChecker.stringType)
	counterBefore := mapperCacheChecker.TotalInstantiationCount
	cResult := mapperCacheChecker.instantiateType(cRef, cMapper)
	emit("cache.totalDelta", mapperCacheChecker.TotalInstantiationCount-counterBefore)
	emit("cache.resultArgs", mapperCacheChecker.getTypeArguments(cResult)[0] == mapperCacheChecker.stringType && mapperCacheChecker.getTypeArguments(cResult)[1] == mapperCacheChecker.stringType)
	counterAfterFirst := mapperCacheChecker.TotalInstantiationCount
	_ = mapperCacheChecker.instantiateType(cRef, cMapper)
	emit("cache.repeatDelta", mapperCacheChecker.TotalInstantiationCount-counterAfterFirst)
	mapperCacheChecker.clearActiveMapperCaches()
	emit("cache.clearPreservesCount", mapperCacheChecker.TotalInstantiationCount-counterAfterFirst == 2)

	tpConstrained := inst.newTypeParameter(ast.NewSymbol())
	tpConstrained.AsTypeParameter().constraint = inst.stringType
	permissive := inst.getPermissiveInstantiation(tpConstrained)
	emit("instantiate.permissive.wildcard", permissive == inst.wildcardType)
	emit("instantiate.permissive.cached", inst.getPermissiveInstantiation(tpConstrained) == permissive)
	emit("instantiate.permissive.primitive", inst.getPermissiveInstantiation(inst.stringType) == inst.stringType)
	restrictive := inst.getRestrictiveInstantiation(tpConstrained)
	emit("instantiate.restrictive.distinct", restrictive != tpConstrained)
	emit("instantiate.restrictive.typeParameter", restrictive.flags&TypeFlagsTypeParameter != 0)
	emit("instantiate.restrictive.symbol", restrictive.Symbol() == tpConstrained.Symbol())
	emit("instantiate.restrictive.unconstrained", restrictive.AsTypeParameter().constraint == nil)
	emit("instantiate.restrictive.cached", inst.getRestrictiveInstantiation(tpConstrained) == restrictive)
	emit("instantiate.restrictive.resultCached", inst.getRestrictiveInstantiation(restrictive) == restrictive)
	emit("instantiate.restrictive.baseNil", inst.getBaseConstraintOfType(restrictive) == nil)
	tpNoConstraint := inst.newTypeParameter(nil)
	emit("instantiate.restrictive.noConstraint", inst.getRestrictiveInstantiation(tpNoConstraint) == tpNoConstraint)
	emit("instantiate.restrictive.primitive", inst.getRestrictiveInstantiation(inst.stringType) == inst.stringType)

	uGenericCheck := inst.getUnionType([]*Type{tpConstrained, inst.stringType})
	emit("generic.parameter", inst.isGenericType(tpConstrained))
	emit("generic.string", inst.isGenericType(inst.stringType))
	emit("generic.union", inst.isGenericType(uGenericCheck))
	emit("generic.unionComputed", uGenericCheck.objectFlags&ObjectFlagsIsGenericTypeComputed != 0 && uGenericCheck.objectFlags&ObjectFlagsIsGenericType != 0)
	emit("generic.plainUnion", inst.isGenericType(uPlain))
	emit("generic.plainUnionNoFlags", uPlain.objectFlags&ObjectFlagsIsGenericTypeComputed != 0 && uPlain.objectFlags&ObjectFlagsIsGenericType == 0)
	subGenericCheck := inst.newSubstitutionType(tpConstrained, inst.stringType)
	emit("generic.substitution", inst.isGenericType(subGenericCheck))
	emit("generic.substitutionFlags", subGenericCheck.objectFlags&ObjectFlagsIsGenericTypeComputed != 0 && subGenericCheck.objectFlags&ObjectFlagsIsGenericType != 0)
	substitutionRelationNever := inst.newSubstitutionType(inst.stringType, inst.numberType)
	emit("instantiate.substitution.relationNever", inst.instantiateType(substitutionRelationNever, newSimpleTypeMapper(iC, inst.numberType)) == inst.neverType)
	substitutionRelationBase := inst.newSubstitutionType(inst.stringType, inst.stringType)
	emit("instantiate.substitution.relationBase", inst.instantiateType(substitutionRelationBase, newSimpleTypeMapper(iC, inst.numberType)) == inst.stringType)
	substitutionTypeVariable := inst.newSubstitutionType(iA, inst.stringType)
	substitutionTypeVariableResult := inst.instantiateType(substitutionTypeVariable, newSimpleTypeMapper(iA, iB))
	directTypeVariableSubstitution := inst.getSubstitutionType(iB, inst.stringType)
	emit("instantiate.substitution.typeVariableIdentity", substitutionTypeVariableResult == directTypeVariableSubstitution)
	emit("instantiate.substitution.typeVariableBase", substitutionTypeVariableResult.AsSubstitutionType().BaseType() == iB)
	emit("instantiate.substitution.typeVariableConstraint", substitutionTypeVariableResult.AsSubstitutionType().SubstConstraint() == inst.stringType)
	emit("instantiate.substitution.typeVariableDistinct", substitutionTypeVariableResult != substitutionTypeVariable)
	substitutionRelationTypeVariable := inst.instantiateType(
		inst.newSubstitutionType(iA, inst.stringType),
		newSimpleTypeMapper(iA, iB),
	)
	expectedSubstitutionRelationTypeVariable := inst.getSubstitutionType(iB, inst.stringType)
	emit("instantiate.substitution.relationTypeVariableIdentity", substitutionRelationTypeVariable == expectedSubstitutionRelationTypeVariable)
	emit("instantiate.substitution.relationTypeVariableFlags", uint32(substitutionRelationTypeVariable.flags))
	emit("instantiate.substitution.relationTypeVariableBase", substitutionRelationTypeVariable.AsSubstitutionType().BaseType() == iB)
	emit("instantiate.substitution.relationTypeVariableConstraint", substitutionRelationTypeVariable.AsSubstitutionType().SubstConstraint() == inst.stringType)

	indexForInstantiation := inst.getIndexType(iA)
	indexInstantiated := inst.instantiateType(indexForInstantiation, newSimpleTypeMapper(iA, inst.unknownType))
	emit("instantiate.indexType.toNever", indexInstantiated == inst.neverType)
	emit("instantiate.indexType.unchanged", inst.instantiateType(indexForInstantiation, newSimpleTypeMapper(iC, inst.stringType)) == indexForInstantiation)

	indexedForInstantiation := inst.newIndexedAccessType(iA, iB, AccessFlagsNone)
	indexedInstantiated := inst.instantiateType(indexedForInstantiation, newTypeMapper([]*Type{iA, iB}, []*Type{inst.wildcardType, inst.stringType}))
	emit("instantiate.indexedType.wildcard", indexedInstantiated == inst.wildcardType)
	emit("instantiate.indexedType.distinct", indexedInstantiated != indexedForInstantiation)

	templateForInstantiation := inst.newTemplateLiteralType([]string{"prefix-", ""}, []*Type{iA})
	templateInstantiated := inst.instantiateType(templateForInstantiation, newSimpleTypeMapper(iA, inst.getStringLiteralType("value")))
	emit("instantiate.templateType.literal", templateInstantiated == inst.getStringLiteralType("prefix-value"))
	emit("instantiate.templateType.distinct", templateInstantiated != templateForInstantiation)

	conditionalFactory := ast.NewNodeFactory(ast.NodeFactoryHooks{})
	conditionalCheckNode := conditionalFactory.NewTypeReferenceNode(conditionalFactory.NewIdentifier("T"), nil)
	conditionalExtendsNode := conditionalFactory.NewTypeReferenceNode(conditionalFactory.NewIdentifier("string"), nil)
	conditionalTrueNode := conditionalFactory.NewTypeReferenceNode(conditionalFactory.NewIdentifier("trueBranch"), nil)
	conditionalFalseNode := conditionalFactory.NewTypeReferenceNode(conditionalFactory.NewIdentifier("falseBranch"), nil)
	conditionalContainer := conditionalFactory.NewTypeAliasDeclaration(nil, conditionalFactory.NewIdentifier("ConditionalContainer"), nil, nil)
	conditionalTrueNode.Parent = conditionalContainer
	conditionalFalseNode.Parent = conditionalContainer
	inst.typeNodeLinks.Get(conditionalTrueNode).resolvedType = inst.stringType
	inst.typeNodeLinks.Get(conditionalFalseNode).resolvedType = inst.numberType
	conditionalNode := conditionalFactory.NewConditionalTypeNode(conditionalCheckNode, conditionalExtendsNode, conditionalTrueNode, conditionalFalseNode).AsConditionalTypeNode()
	conditionalRoot := &ConditionalRoot{
		node:                conditionalNode,
		checkType:           iA,
		extendsType:         inst.stringType,
		isDistributive:      true,
		outerTypeParameters: []*Type{iA},
		instantiations:      make(map[CacheHashKey]*Type),
	}
	conditionalForInstantiation := inst.newConditionalType(conditionalRoot, nil, nil)
	conditionalInstantiated := inst.instantiateType(conditionalForInstantiation, mAString)
	emit("instantiate.conditionalType.trueBranch", conditionalInstantiated == inst.stringType)
	emit("instantiate.conditionalType.cacheCount", len(conditionalRoot.instantiations))
	emit("instantiate.conditionalType.repeat", inst.instantiateType(conditionalForInstantiation, mAString) == conditionalInstantiated)

	tupleFactory := ast.NewNodeFactory(ast.NodeFactoryHooks{})
	tupleLabelA := tupleFactory.NewNamedTupleMember(nil, tupleFactory.NewIdentifier("first"), nil, nil)
	tupleLabelB := tupleFactory.NewNamedTupleMember(nil, tupleFactory.NewIdentifier("second"), nil, nil)
	tupleRequired := []TupleElementInfo{{flags: ElementFlagsRequired}}
	tupleOptional := []TupleElementInfo{{flags: ElementFlagsOptional}}
	tupleRest := []TupleElementInfo{{flags: ElementFlagsRest}}
	tupleVariadic := []TupleElementInfo{{flags: ElementFlagsVariadic}}
	tupleNoneFlags := []TupleElementInfo{{flags: ElementFlagsNone}}
	tupleRequiredOptional := []TupleElementInfo{{flags: ElementFlagsRequired | ElementFlagsOptional}}
	tupleLabeledA := []TupleElementInfo{{flags: ElementFlagsRequired, labeledDeclaration: tupleLabelA}}
	tupleLabeledB := []TupleElementInfo{{flags: ElementFlagsRequired, labeledDeclaration: tupleLabelB}}
	tupleLabeledRequired := []TupleElementInfo{
		{flags: ElementFlagsRequired, labeledDeclaration: tupleLabelA},
		{flags: ElementFlagsRequired},
	}
	tupleRequiredLabeled := []TupleElementInfo{
		{flags: ElementFlagsRequired},
		{flags: ElementFlagsRequired, labeledDeclaration: tupleLabelA},
	}
	tupleMixedA := []TupleElementInfo{
		{flags: ElementFlagsRequired},
		{flags: ElementFlagsOptional},
		{flags: ElementFlagsRest},
	}
	tupleMixedB := []TupleElementInfo{
		{flags: ElementFlagsRequired},
		{flags: ElementFlagsOptional},
		{flags: ElementFlagsRest},
	}
	emit("tuple.key.sameRequired", getTupleKey(tupleRequired, false) == getTupleKey(tupleRequired, false))
	emit("tuple.key.requiredOptional", getTupleKey(tupleRequired, false) != getTupleKey(tupleOptional, false))
	emit("tuple.key.requiredRest", getTupleKey(tupleRequired, false) != getTupleKey(tupleRest, false))
	emit("tuple.key.requiredVariadic", getTupleKey(tupleRequired, false) != getTupleKey(tupleVariadic, false))
	emit("tuple.key.restVariadic", getTupleKey(tupleRest, false) != getTupleKey(tupleVariadic, false))
	emit("tuple.key.readonly", getTupleKey(tupleRequired, false) != getTupleKey(tupleRequired, true))
	emit("tuple.key.requiredPrecedence", getTupleKey(tupleRequired, false) == getTupleKey(tupleRequiredOptional, false))
	emit("tuple.key.variadicDefault", getTupleKey(tupleVariadic, false) == getTupleKey(tupleNoneFlags, false))
	emit("tuple.key.nilEmpty", getTupleKey(nil, false) == getTupleKey([]TupleElementInfo{}, false))
	emit("tuple.key.labelDistinct", getTupleKey(tupleRequired, false) != getTupleKey(tupleLabeledA, false))
	emit("tuple.key.labelSameNode", getTupleKey(tupleLabeledA, false) == getTupleKey([]TupleElementInfo{{flags: ElementFlagsRequired, labeledDeclaration: tupleLabelA}}, false))
	emit("tuple.key.labelDifferentNode", getTupleKey(tupleLabeledA, false) != getTupleKey(tupleLabeledB, false))
	emit("tuple.key.labelOrder", getTupleKey(tupleLabeledRequired, false) != getTupleKey(tupleRequiredLabeled, false))
	emit("tuple.key.labelReadonly", getTupleKey(tupleLabeledA, false) != getTupleKey(tupleLabeledA, true))
	emit("tuple.key.mixedSame", getTupleKey(tupleMixedA, false) == getTupleKey(tupleMixedB, false))

	tupleChecker := &Checker{strictNullChecks: true, exactOptionalPropertyTypes: false}
	initializeTupleOracle(tupleChecker)
	tupleTypeBefore := tupleChecker.TypeCount
	tupleSymbolBefore := tupleChecker.SymbolCount
	emptyTuple := tupleChecker.getTupleTargetType(nil, false)
	emptyData := emptyTuple.AsTupleType()
	emit("tuple.empty.delta", tupleChecker.TypeCount-tupleTypeBefore)
	emit("tuple.empty.symbolDelta", tupleChecker.SymbolCount-tupleSymbolBefore)
	emit("tuple.empty.tupleCount", len(tupleChecker.tupleTypes))
	emit("tuple.empty.kind", uint8(emptyTuple.kind))
	emit("tuple.empty.flags", uint32(emptyTuple.flags))
	emit("tuple.empty.objectFlags", uint32(emptyTuple.objectFlags))
	emit("tuple.empty.symbolNil", emptyTuple.Symbol() == nil)
	emit("tuple.empty.minLength", emptyData.minLength)
	emit("tuple.empty.fixedLength", emptyData.FixedLength())
	emit("tuple.empty.combinedFlags", uint32(emptyData.combinedFlags))
	emit("tuple.empty.readonly", emptyData.IsReadonly())
	emit("tuple.empty.infosNil", emptyData.ElementInfos() == nil)
	emit("tuple.empty.flagsCount", len(emptyData.ElementFlags()))
	emit("tuple.empty.flagsNonNil", emptyData.ElementFlags() != nil)
	emit("tuple.empty.allParamCount", len(emptyData.allTypeParameters))
	emit("tuple.empty.paramCount", len(emptyData.TypeParameters()))
	emit("tuple.empty.localCount", len(emptyData.LocalTypeParameters()))
	emit("tuple.empty.outerCount", len(emptyData.OuterTypeParameters()))
	emit("tuple.empty.thisIsLast", emptyData.ThisType() == emptyData.allTypeParameters[0])
	emit("tuple.empty.thisFlag", emptyData.ThisType().AsTypeParameter().isThisType)
	emit("tuple.empty.thisConstraint", emptyData.ThisType().AsTypeParameter().constraint == emptyTuple)
	emit("tuple.empty.targetSelf", emptyTuple.Target() == emptyTuple)
	emit("tuple.empty.targetArgsCount", len(tupleChecker.getTypeArguments(emptyTuple)))
	emit("tuple.empty.instCount", len(emptyData.instantiations))
	emit("tuple.empty.instSelf", emptyData.instantiations[getTypeListKey(emptyData.TypeParameters())] == emptyTuple)
	emit("tuple.empty.declaredResolved", emptyData.declaredMembersResolved)
	emit("tuple.empty.memberKeys", oracleTupleMemberKeys(emptyData.declaredMembers))
	emit("tuple.empty.memberCount", emptyData.declaredMembers.Len())
	emit("tuple.empty.arity", tupleChecker.getTypeReferenceArity(emptyTuple))
	emit("tuple.empty.startRequired", getStartElementCount(emptyData, ElementFlagsRequired))
	emit("tuple.empty.endFixed", getEndElementCount(emptyData, ElementFlagsFixed))
	emit("tuple.empty.totalFixed", getTotalFixedElementCount(emptyData))

	tupleTypeBefore = tupleChecker.TypeCount
	emptyTupleAgain := tupleChecker.getTupleTargetType([]TupleElementInfo{}, false)
	emit("tuple.empty.cachedIdentity", emptyTupleAgain == emptyTuple)
	emit("tuple.empty.cachedDelta", tupleChecker.TypeCount-tupleTypeBefore)
	emit("tuple.empty.cachedKeepsNilInfos", emptyTupleAgain.AsTupleType().ElementInfos() == nil)

	tupleTypeBefore = tupleChecker.TypeCount
	readonlyEmpty := tupleChecker.getTupleTargetType(nil, true)
	readonlyEmptyData := readonlyEmpty.AsTupleType()
	emit("tuple.emptyReadonly.distinct", readonlyEmpty != emptyTuple)
	emit("tuple.emptyReadonly.delta", tupleChecker.TypeCount-tupleTypeBefore)
	emit("tuple.emptyReadonly.readonly", readonlyEmptyData.IsReadonly())
	emit("tuple.emptyReadonly.combinedFlags", uint32(readonlyEmptyData.combinedFlags))
	readonlyLength := readonlyEmptyData.declaredMembers.Get("length")
	emit("tuple.emptyReadonly.lengthFlags", uint32(readonlyLength.Flags()))
	emit("tuple.emptyReadonly.lengthCheckFlags", uint32(readonlyLength.CheckFlags()))
	emit("tuple.emptyReadonly.lengthTypeZero", tupleChecker.valueSymbolLinks.Get(readonlyLength).resolvedType == tupleChecker.zeroType)
	tupleTypeBefore = tupleChecker.TypeCount
	emit("tuple.emptyReadonly.cachedIdentity", tupleChecker.getTupleTargetType(nil, true) == readonlyEmpty)
	emit("tuple.emptyReadonly.cachedDelta", tupleChecker.TypeCount-tupleTypeBefore)

	layoutInfos := []TupleElementInfo{
		{flags: ElementFlagsRequired},
		{flags: ElementFlagsOptional},
		{flags: ElementFlagsRest},
	}
	tupleTypeBefore = tupleChecker.TypeCount
	tupleSymbolBefore = tupleChecker.SymbolCount
	layoutTarget := tupleChecker.getTupleTargetType(layoutInfos, false)
	layoutData := layoutTarget.AsTupleType()
	emit("tuple.layout.delta", tupleChecker.TypeCount-tupleTypeBefore)
	emit("tuple.layout.symbolDelta", tupleChecker.SymbolCount-tupleSymbolBefore)
	emit("tuple.layout.kind", uint8(layoutTarget.kind))
	emit("tuple.layout.objectFlags", uint32(layoutTarget.objectFlags))
	emit("tuple.layout.minLength", layoutData.minLength)
	emit("tuple.layout.fixedLength", layoutData.FixedLength())
	emit("tuple.layout.combinedFlags", uint32(layoutData.combinedFlags))
	emit("tuple.layout.infosCount", len(layoutData.ElementInfos()))
	layoutFlagStrings := make([]string, len(layoutData.ElementFlags()))
	for index, flag := range layoutData.ElementFlags() {
		layoutFlagStrings[index] = fmt.Sprintf("%d", uint32(flag))
	}
	emit("tuple.layout.flags", strings.Join(layoutFlagStrings, ","))
	emit("tuple.layout.paramCount", len(layoutData.TypeParameters()))
	emit("tuple.layout.allParamCount", len(layoutData.allTypeParameters))
	emit("tuple.layout.thisIsLast", layoutData.ThisType() == layoutData.allTypeParameters[len(layoutData.allTypeParameters)-1])
	emit("tuple.layout.memberKeys", oracleTupleMemberKeys(layoutData.declaredMembers))
	layoutMember0 := layoutData.declaredMembers.Get("0")
	layoutMember1 := layoutData.declaredMembers.Get("1")
	layoutLength := layoutData.declaredMembers.Get("length")
	emit("tuple.layout.member0Flags", uint32(layoutMember0.Flags()))
	emit("tuple.layout.member0CheckFlags", uint32(layoutMember0.CheckFlags()))
	emit("tuple.layout.member1Flags", uint32(layoutMember1.Flags()))
	emit("tuple.layout.member1CheckFlags", uint32(layoutMember1.CheckFlags()))
	emit("tuple.layout.member2Nil", layoutData.declaredMembers.Get("2") == nil)
	emit("tuple.layout.member0Type", tupleChecker.valueSymbolLinks.Get(layoutMember0).resolvedType == layoutData.TypeParameters()[0])
	emit("tuple.layout.member1Type", tupleChecker.valueSymbolLinks.Get(layoutMember1).resolvedType == layoutData.TypeParameters()[1])
	emit("tuple.layout.lengthFlags", uint32(layoutLength.Flags()))
	emit("tuple.layout.lengthCheckFlags", uint32(layoutLength.CheckFlags()))
	emit("tuple.layout.lengthTypeNumber", tupleChecker.valueSymbolLinks.Get(layoutLength).resolvedType == tupleChecker.numberType)
	emit("tuple.layout.instCount", len(layoutData.instantiations))
	emit("tuple.layout.instSelf", layoutData.instantiations[getTypeListKey(layoutData.TypeParameters())] == layoutTarget)
	emit("tuple.layout.startRequired", getStartElementCount(layoutData, ElementFlagsRequired))
	emit("tuple.layout.endNonRequired", getEndElementCount(layoutData, ElementFlagsNonRequired))
	emit("tuple.layout.endFixed", getEndElementCount(layoutData, ElementFlagsFixed))
	emit("tuple.layout.totalFixed", getTotalFixedElementCount(layoutData))
	tupleTypeBefore = tupleChecker.TypeCount
	emit("tuple.layout.cachedIdentity", tupleChecker.getTupleTargetType([]TupleElementInfo{
		{flags: ElementFlagsRequired},
		{flags: ElementFlagsOptional},
		{flags: ElementFlagsRest},
	}, false) == layoutTarget)
	emit("tuple.layout.cachedDelta", tupleChecker.TypeCount-tupleTypeBefore)

	tupleTypeBefore = tupleChecker.TypeCount
	readonlyLayout := tupleChecker.getTupleTargetType(layoutInfos, true)
	readonlyLayoutData := readonlyLayout.AsTupleType()
	emit("tuple.layoutReadonly.distinct", readonlyLayout != layoutTarget)
	emit("tuple.layoutReadonly.delta", tupleChecker.TypeCount-tupleTypeBefore)
	emit("tuple.layoutReadonly.readonly", readonlyLayoutData.IsReadonly())
	emit("tuple.layoutReadonly.member0CheckFlags", uint32(readonlyLayoutData.declaredMembers.Get("0").CheckFlags()))
	emit("tuple.layoutReadonly.member1CheckFlags", uint32(readonlyLayoutData.declaredMembers.Get("1").CheckFlags()))
	emit("tuple.layoutReadonly.lengthCheckFlags", uint32(readonlyLayoutData.declaredMembers.Get("length").CheckFlags()))
	emit("tuple.layoutReadonly.member1Optional", readonlyLayoutData.declaredMembers.Get("1").Flags()&ast.SymbolFlagsOptional != 0)
	emit("tuple.layoutReadonly.tupleCount", len(tupleChecker.tupleTypes))

	tupleTypeBefore = tupleChecker.TypeCount
	tupleSymbolBefore = tupleChecker.SymbolCount
	tupleCountBefore := len(tupleChecker.tupleTypes)
	requiredTuple := tupleChecker.createTupleType([]*Type{tupleChecker.stringType, tupleChecker.numberType})
	requiredTupleTarget := requiredTuple.TargetTupleType()
	emit("tuple.ref.delta", tupleChecker.TypeCount-tupleTypeBefore)
	emit("tuple.ref.symbolDelta", tupleChecker.SymbolCount-tupleSymbolBefore)
	emit("tuple.ref.tupleCountDelta", len(tupleChecker.tupleTypes)-tupleCountBefore)
	emit("tuple.ref.kind", uint8(requiredTuple.kind))
	emit("tuple.ref.flags", uint32(requiredTuple.flags))
	emit("tuple.ref.objectFlags", uint32(requiredTuple.objectFlags))
	emit("tuple.ref.targetKind", uint8(requiredTupleTarget.kind))
	emit("tuple.ref.targetMin", requiredTupleTarget.minLength)
	emit("tuple.ref.targetFixed", requiredTupleTarget.FixedLength())
	emit("tuple.ref.targetCombined", uint32(requiredTupleTarget.combinedFlags))
	emit("tuple.ref.targetMemberKeys", oracleTupleMemberKeys(requiredTupleTarget.declaredMembers))
	emit("tuple.ref.targetLengthLiteral2", tupleChecker.valueSymbolLinks.Get(requiredTupleTarget.declaredMembers.Get("length")).resolvedType == tupleChecker.getNumberLiteralType(jsnum.Number(2)))
	requiredArguments1 := tupleChecker.getTypeArguments(requiredTuple)
	emit("tuple.ref.argCount", len(requiredArguments1))
	emit("tuple.ref.arg0", requiredArguments1[0] == tupleChecker.stringType)
	emit("tuple.ref.arg1", requiredArguments1[1] == tupleChecker.numberType)
	emit("tuple.ref.elementArgsSameSlice", &tupleChecker.getElementTypes(requiredTuple)[0] == &requiredArguments1[0])
	emit("tuple.ref.arity", tupleChecker.getTypeReferenceArity(requiredTuple))
	emit("tuple.ref.isArray", tupleChecker.isArrayType(requiredTuple))
	emit("tuple.ref.isReadonlyArray", tupleChecker.isReadonlyArrayType(requiredTuple))
	emit("tuple.ref.isTuple", isTupleType(requiredTuple))
	emit("tuple.ref.isMutableTuple", isMutableTupleType(requiredTuple))
	emit("tuple.ref.isGenericTuple", isGenericTupleType(requiredTuple))
	emit("tuple.ref.isSingleGeneric", isSingleElementGenericTupleType(requiredTuple))
	emit("tuple.ref.isArrayOrTuple", tupleChecker.isArrayOrTupleType(requiredTuple))
	emit("tuple.ref.isMutableArrayOrTuple", tupleChecker.isMutableArrayOrTuple(requiredTuple))
	emit("tuple.ref.arrayElementNil", tupleChecker.getElementTypeOfArrayType(requiredTuple) == nil)
	emit("tuple.ref.restNil", tupleChecker.getRestTypeOfTupleType(requiredTuple) == nil)
	emit("tuple.ref.outOfStartUndefined", tupleChecker.getTupleElementTypeOutOfStartCount(requiredTuple, jsnum.Number(2), nil) == tupleChecker.undefinedType)

	tupleTypeBefore = tupleChecker.TypeCount
	requiredTupleAgain := tupleChecker.createTupleType([]*Type{tupleChecker.stringType, tupleChecker.numberType})
	emit("tuple.ref.cachedIdentity", requiredTupleAgain == requiredTuple)
	emit("tuple.ref.cachedDelta", tupleChecker.TypeCount-tupleTypeBefore)
	emit("tuple.ref.cachedArgsIdentity", &tupleChecker.getTypeArguments(requiredTupleAgain)[0] == &requiredArguments1[0])
	emit("tuple.ref.instCountAfterFirst", len(requiredTupleTarget.instantiations))

	tupleParam := tupleChecker.newTypeParameter(nil)
	tupleTypeBefore = tupleChecker.TypeCount
	requiredTupleWithParam := tupleChecker.createTypeReference(requiredTuple.Target(), []*Type{tupleChecker.stringType, tupleParam})
	emit("tuple.ref.paramDelta", tupleChecker.TypeCount-tupleTypeBefore)
	emit("tuple.ref.paramArg0", tupleChecker.getTypeArguments(requiredTupleWithParam)[0] == tupleChecker.stringType)
	emit("tuple.ref.paramArg1", tupleChecker.getTypeArguments(requiredTupleWithParam)[1] == tupleParam)
	emit("tuple.ref.instCountAfterParam", len(requiredTupleTarget.instantiations))

	tupleTypeBefore = tupleChecker.TypeCount
	requiredTupleReversed := tupleChecker.createTypeReference(requiredTuple.Target(), []*Type{tupleParam, tupleChecker.stringType})
	emit("tuple.ref.reversedDistinct", requiredTupleReversed != requiredTupleWithParam)
	emit("tuple.ref.reversedDelta", tupleChecker.TypeCount-tupleTypeBefore)
	emit("tuple.ref.reversedArg0", tupleChecker.getTypeArguments(requiredTupleReversed)[0] == tupleParam)
	emit("tuple.ref.reversedArg1", tupleChecker.getTypeArguments(requiredTupleReversed)[1] == tupleChecker.stringType)

	tupleTypeBefore = tupleChecker.TypeCount
	targetSelfReference := tupleChecker.createTypeReference(requiredTuple.Target(), requiredTupleTarget.TypeParameters())
	emit("tuple.ref.targetSelf", targetSelfReference == requiredTuple.Target())
	emit("tuple.ref.targetSelfDelta", tupleChecker.TypeCount-tupleTypeBefore)

	tupleTypeBefore = tupleChecker.TypeCount
	extraThisTuple := tupleChecker.createNormalizedTupleTypeEx(requiredTuple.Target(), []*Type{tupleChecker.stringType, tupleChecker.numberType, tupleParam}, ObjectFlagsNone)
	emit("tuple.ref.extraThisDelta", tupleChecker.TypeCount-tupleTypeBefore)
	emit("tuple.ref.extraThisArgCount", len(tupleChecker.getTypeArguments(extraThisTuple)))
	emit("tuple.ref.extraThisThird", tupleChecker.getTypeArguments(extraThisTuple)[2] == tupleParam)
	emit("tuple.ref.extraThisElementsCount", len(tupleChecker.getElementTypes(extraThisTuple)))
	emit("tuple.ref.extraThisElement1", tupleChecker.getElementTypes(extraThisTuple)[1] == tupleChecker.numberType)

	tupleTypeBefore = tupleChecker.TypeCount
	restTuple := tupleChecker.createTupleTypeEx(
		[]*Type{tupleChecker.stringType, tupleChecker.numberType},
		[]TupleElementInfo{{flags: ElementFlagsRequired}, {flags: ElementFlagsRest}},
		false,
	)
	restData := restTuple.TargetTupleType()
	emit("tuple.restRef.delta", tupleChecker.TypeCount-tupleTypeBefore)
	emit("tuple.restRef.targetCombined", uint32(restData.combinedFlags))
	emit("tuple.restRef.targetMin", restData.minLength)
	emit("tuple.restRef.targetFixed", restData.FixedLength())
	emit("tuple.restRef.memberKeys", oracleTupleMemberKeys(restData.declaredMembers))
	emit("tuple.restRef.argsCount", len(tupleChecker.getTypeArguments(restTuple)))
	emit("tuple.restRef.restTypeNumber", tupleChecker.getRestTypeOfTupleType(restTuple) == tupleChecker.numberType)
	emit("tuple.restRef.outOfStartPlain", tupleChecker.getTupleElementTypeOutOfStartCount(restTuple, jsnum.Number(1), nil) == tupleChecker.numberType)
	tupleTypeBefore = tupleChecker.TypeCount
	outOfStartUnion := tupleChecker.getTupleElementTypeOutOfStartCount(restTuple, jsnum.Number(1), tupleChecker.undefinedType)
	emit("tuple.restRef.outOfStartUnionDelta", tupleChecker.TypeCount-tupleTypeBefore)
	emit("tuple.restRef.outOfStartUnion", outOfStartUnion == tupleChecker.getUnionType([]*Type{tupleChecker.numberType, tupleChecker.undefinedType}))

	labeledTargetA := tupleChecker.getTupleTargetType([]TupleElementInfo{{flags: ElementFlagsRequired, labeledDeclaration: tupleLabelA}}, false)
	labeledTargetB := tupleChecker.getTupleTargetType([]TupleElementInfo{{flags: ElementFlagsRequired, labeledDeclaration: tupleLabelB}}, false)
	labeledTargetReadonly := tupleChecker.getTupleTargetType([]TupleElementInfo{{flags: ElementFlagsRequired, labeledDeclaration: tupleLabelA}}, true)
	labeledRefA := tupleChecker.createNormalizedTypeReference(labeledTargetA, []*Type{tupleChecker.stringType})
	labeledRefB := tupleChecker.createNormalizedTypeReference(labeledTargetB, []*Type{tupleChecker.stringType})
	labeledRefReadonly := tupleChecker.createNormalizedTypeReference(labeledTargetReadonly, []*Type{tupleChecker.stringType})
	emit("tuple.compare.labelOrder", oracleSign(CompareTypes(labeledRefA, labeledRefB)))
	emit("tuple.compare.labelReverse", oracleSign(CompareTypes(labeledRefB, labeledRefA)))
	emit("tuple.compare.readonlyOrder", oracleSign(CompareTypes(labeledRefA, labeledRefReadonly)))
	emit("tuple.compare.readonlyReverse", oracleSign(CompareTypes(labeledRefReadonly, labeledRefA)))

	crossChecker := &Checker{}
	initializeTupleOracle(crossChecker)
	tenTypes := make([]*Type, 10)
	for index := range tenTypes {
		tenTypes[index] = crossChecker.stringType
	}
	crossUnion10 := crossChecker.newUnionType(ObjectFlagsNone, tenTypes)
	emit("tuple.cross.one", crossChecker.getCrossProductUnionSize([]*Type{crossUnion10}))
	emit("tuple.cross.five", crossChecker.getCrossProductUnionSize([]*Type{crossUnion10, crossUnion10, crossUnion10, crossUnion10, crossUnion10}))
	crossTwenty := make([]*Type, 20)
	for index := range crossTwenty {
		crossTwenty[index] = crossUnion10
	}
	emit("tuple.cross.twenty", crossChecker.getCrossProductUnionSize(crossTwenty))
	emit("tuple.cross.never", crossChecker.getCrossProductUnionSize([]*Type{crossUnion10, crossChecker.neverType}))
	emit("tuple.cross.plain", crossChecker.getCrossProductUnionSize([]*Type{crossChecker.stringType, crossChecker.numberType}))

	normStrict := &Checker{strictNullChecks: true, exactOptionalPropertyTypes: false}
	initializeTupleOracle(normStrict)
	normTypeBefore := normStrict.TypeCount
	normSymbolBefore := normStrict.SymbolCount
	optionalTarget := normStrict.getTupleTargetType([]TupleElementInfo{{flags: ElementFlagsOptional}}, false)
	emit("tuple.normOptional.targetDelta", normStrict.TypeCount-normTypeBefore)
	emit("tuple.normOptional.targetSymbolDelta", normStrict.SymbolCount-normSymbolBefore)
	normTypeBefore = normStrict.TypeCount
	strictOptional := normStrict.createTupleTypeEx([]*Type{normStrict.stringType}, []TupleElementInfo{{flags: ElementFlagsOptional}}, false)
	emit("tuple.normOptional.strictDelta", normStrict.TypeCount-normTypeBefore)
	emit("tuple.normOptional.targetIdentity", strictOptional.Target() == optionalTarget)
	emit("tuple.normOptional.argCount", len(normStrict.getTypeArguments(strictOptional)))
	emit("tuple.normOptional.argUnion", normStrict.getTypeArguments(strictOptional)[0] == normStrict.getUnionType([]*Type{normStrict.stringType, normStrict.undefinedType}))
	emit("tuple.normOptional.argUndefinedFirst", normStrict.getTypeArguments(strictOptional)[0].Types()[0] == normStrict.undefinedType)
	normTypeBefore = normStrict.TypeCount
	emit("tuple.normOptional.idempotentIdentity", normStrict.createTupleTypeEx([]*Type{normStrict.getTypeArguments(strictOptional)[0]}, []TupleElementInfo{{flags: ElementFlagsOptional}}, false) == strictOptional)
	emit("tuple.normOptional.idempotentDelta", normStrict.TypeCount-normTypeBefore)
	normTypeBefore = normStrict.TypeCount
	emit("tuple.normOptional.normalizedIdentity", normStrict.createNormalizedTypeReference(optionalTarget, []*Type{normStrict.stringType}) == strictOptional)
	emit("tuple.normOptional.normalizedDelta", normStrict.TypeCount-normTypeBefore)
	normTypeBefore = normStrict.TypeCount
	strictOptionalNumber := normStrict.createTupleTypeEx([]*Type{normStrict.numberType}, []TupleElementInfo{{flags: ElementFlagsOptional}}, false)
	emit("tuple.normOptional.numberDelta", normStrict.TypeCount-normTypeBefore)
	emit("tuple.normOptional.numberTarget", strictOptionalNumber.Target() == optionalTarget)
	emit("tuple.normOptional.numberArg", normStrict.getTypeArguments(strictOptionalNumber)[0] == normStrict.getUnionType([]*Type{normStrict.numberType, normStrict.undefinedType}))

	normExact := &Checker{strictNullChecks: true, exactOptionalPropertyTypes: true}
	initializeTupleOracle(normExact)
	normTypeBefore = normExact.TypeCount
	exactOptional := normExact.createTupleTypeEx([]*Type{normExact.stringType}, []TupleElementInfo{{flags: ElementFlagsOptional}}, false)
	emit("tuple.normExact.delta", normExact.TypeCount-normTypeBefore)
	emit("tuple.normExact.argUnion", normExact.getTypeArguments(exactOptional)[0] == normExact.getUnionType([]*Type{normExact.stringType, normExact.missingType}))
	emit("tuple.normExact.notUndefined", normExact.getTypeArguments(exactOptional)[0] != normExact.getUnionType([]*Type{normExact.stringType, normExact.undefinedType}))

	normStrictReorder := &Checker{strictNullChecks: true, exactOptionalPropertyTypes: false}
	initializeTupleOracle(normStrictReorder)
	normTypeBefore = normStrictReorder.TypeCount
	normSymbolBefore = normStrictReorder.SymbolCount
	strictReorder := normStrictReorder.createTupleTypeEx([]*Type{normStrictReorder.stringType, normStrictReorder.numberType}, []TupleElementInfo{{flags: ElementFlagsOptional}, {flags: ElementFlagsRequired}}, false)
	strictReorderTarget := strictReorder.TargetTupleType()
	emit("tuple.normReorder.strictDelta", normStrictReorder.TypeCount-normTypeBefore)
	emit("tuple.normReorder.strictSymbolDelta", normStrictReorder.SymbolCount-normSymbolBefore)
	emit("tuple.normReorder.strictTargetDistinct", strictReorderTarget.AsType() != normStrictReorder.getTupleTargetType([]TupleElementInfo{{flags: ElementFlagsOptional}, {flags: ElementFlagsRequired}}, false))
	strictReorderFlags := make([]string, len(strictReorderTarget.ElementFlags()))
	for index, flag := range strictReorderTarget.ElementFlags() {
		strictReorderFlags[index] = fmt.Sprintf("%d", uint32(flag))
	}
	emit("tuple.normReorder.strictFlags", strings.Join(strictReorderFlags, ","))
	emit("tuple.normReorder.strictMin", strictReorderTarget.minLength)
	emit("tuple.normReorder.strictFixed", strictReorderTarget.FixedLength())
	emit("tuple.normReorder.strictArg0Undefined", normStrictReorder.getTypeArguments(strictReorder)[0] == normStrictReorder.getUnionType([]*Type{normStrictReorder.stringType, normStrictReorder.undefinedType}))
	emit("tuple.normReorder.strictArg1", normStrictReorder.getTypeArguments(strictReorder)[1] == normStrictReorder.numberType)

	normLoose := &Checker{strictNullChecks: false, exactOptionalPropertyTypes: false}
	initializeTupleOracle(normLoose)
	normTypeBefore = normLoose.TypeCount
	looseOptional := normLoose.createTupleTypeEx([]*Type{normLoose.stringType}, []TupleElementInfo{{flags: ElementFlagsOptional}}, false)
	emit("tuple.normOptional.looseDelta", normLoose.TypeCount-normTypeBefore)
	emit("tuple.normOptional.looseArgString", normLoose.getTypeArguments(looseOptional)[0] == normLoose.stringType)
	emit("tuple.normOptional.looseTargetFlags", uint32(looseOptional.TargetTupleType().combinedFlags))

	normLooseReorder := &Checker{strictNullChecks: false, exactOptionalPropertyTypes: false}
	initializeTupleOracle(normLooseReorder)
	normTypeBefore = normLooseReorder.TypeCount
	looseReorder := normLooseReorder.createTupleTypeEx([]*Type{normLooseReorder.stringType, normLooseReorder.numberType}, []TupleElementInfo{{flags: ElementFlagsOptional}, {flags: ElementFlagsRequired}}, false)
	looseReorderTarget := looseReorder.TargetTupleType()
	emit("tuple.normReorder.looseDelta", normLooseReorder.TypeCount-normTypeBefore)
	looseReorderFlags := make([]string, len(looseReorderTarget.ElementFlags()))
	for index, flag := range looseReorderTarget.ElementFlags() {
		looseReorderFlags[index] = fmt.Sprintf("%d", uint32(flag))
	}
	emit("tuple.normReorder.looseFlags", strings.Join(looseReorderFlags, ","))
	emit("tuple.normReorder.looseArg0", normLooseReorder.getTypeArguments(looseReorder)[0] == normLooseReorder.stringType)
	emit("tuple.normReorder.looseArg1", normLooseReorder.getTypeArguments(looseReorder)[1] == normLooseReorder.numberType)

	normCollapse := &Checker{strictNullChecks: false, exactOptionalPropertyTypes: false}
	initializeTupleOracle(normCollapse)
	normTypeBefore = normCollapse.TypeCount
	normSymbolBefore = normCollapse.SymbolCount
	collapsedRest := normCollapse.createTupleTypeEx([]*Type{normCollapse.stringType, normCollapse.numberType, normCollapse.booleanType}, []TupleElementInfo{{flags: ElementFlagsRequired}, {flags: ElementFlagsRest}, {flags: ElementFlagsOptional}}, false)
	collapsedTarget := collapsedRest.TargetTupleType()
	emit("tuple.normCollapse.delta", normCollapse.TypeCount-normTypeBefore)
	emit("tuple.normCollapse.symbolDelta", normCollapse.SymbolCount-normSymbolBefore)
	emit("tuple.normCollapse.combinedFlags", uint32(collapsedTarget.combinedFlags))
	emit("tuple.normCollapse.min", collapsedTarget.minLength)
	emit("tuple.normCollapse.fixed", collapsedTarget.FixedLength())
	emit("tuple.normCollapse.memberKeys", oracleTupleMemberKeys(collapsedTarget.declaredMembers))
	emit("tuple.normCollapse.argCount", len(normCollapse.getTypeArguments(collapsedRest)))
	emit("tuple.normCollapse.arg0", normCollapse.getTypeArguments(collapsedRest)[0] == normCollapse.stringType)
	emit("tuple.normCollapse.arg1Union", normCollapse.getTypeArguments(collapsedRest)[1] == normCollapse.getUnionType([]*Type{normCollapse.numberType, normCollapse.booleanType}))
	emit("tuple.normCollapse.restType", normCollapse.getRestTypeOfTupleType(collapsedRest) == normCollapse.getUnionType([]*Type{normCollapse.numberType, normCollapse.booleanType}))
	emit("tuple.normCollapse.totalFixed", getTotalFixedElementCount(collapsedTarget))

	normRestReq := &Checker{strictNullChecks: false, exactOptionalPropertyTypes: false}
	initializeTupleOracle(normRestReq)
	normTypeBefore = normRestReq.TypeCount
	normSymbolBefore = normRestReq.SymbolCount
	restThenRequired := normRestReq.createTupleTypeEx([]*Type{normRestReq.stringType, normRestReq.numberType, normRestReq.booleanType}, []TupleElementInfo{{flags: ElementFlagsRequired}, {flags: ElementFlagsRest}, {flags: ElementFlagsRequired}}, false)
	restThenRequiredTarget := restThenRequired.TargetTupleType()
	emit("tuple.normRestRequired.delta", normRestReq.TypeCount-normTypeBefore)
	emit("tuple.normRestRequired.symbolDelta", normRestReq.SymbolCount-normSymbolBefore)
	emit("tuple.normRestRequired.combinedFlags", uint32(restThenRequiredTarget.combinedFlags))
	emit("tuple.normRestRequired.min", restThenRequiredTarget.minLength)
	emit("tuple.normRestRequired.fixed", restThenRequiredTarget.FixedLength())
	emit("tuple.normRestRequired.memberKeys", oracleTupleMemberKeys(restThenRequiredTarget.declaredMembers))
	emit("tuple.normRestRequired.argCount", len(normRestReq.getTypeArguments(restThenRequired)))
	emit("tuple.normRestRequired.arg2", normRestReq.getTypeArguments(restThenRequired)[2] == normRestReq.booleanType)
	emit("tuple.normRestRequired.restUnion", normRestReq.getRestTypeOfTupleType(restThenRequired) == normRestReq.getUnionType([]*Type{normRestReq.numberType, normRestReq.booleanType}))

	normAny := &Checker{strictNullChecks: true, exactOptionalPropertyTypes: false}
	initializeTupleOracle(normAny)
	normTypeBefore = normAny.TypeCount
	normSymbolBefore = normAny.SymbolCount
	anyRest := normAny.createTupleTypeEx([]*Type{normAny.anyType}, []TupleElementInfo{{flags: ElementFlagsVariadic}}, false)
	emit("tuple.normAny.delta", normAny.TypeCount-normTypeBefore)
	emit("tuple.normAny.symbolDelta", normAny.SymbolCount-normSymbolBefore)
	emit("tuple.normAny.targetGlobalArray", anyRest.Target() == normAny.globalArrayType)
	emit("tuple.normAny.isTuple", isTupleType(anyRest))
	emit("tuple.normAny.isArray", normAny.isArrayType(anyRest))
	emit("tuple.normAny.isReadonlyArray", normAny.isReadonlyArrayType(anyRest))
	emit("tuple.normAny.isMutableArrayOrTuple", normAny.isMutableArrayOrTuple(anyRest))
	emit("tuple.normAny.argAny", normAny.getTypeArguments(anyRest)[0] == normAny.anyType)
	emit("tuple.normAny.arrayElement", normAny.getElementTypeOfArrayType(anyRest) == normAny.anyType)
	emit("tuple.normAny.tupleCount", len(normAny.tupleTypes))

	normGeneric := &Checker{strictNullChecks: true, exactOptionalPropertyTypes: false}
	initializeTupleOracle(normGeneric)
	genericParam := normGeneric.newTypeParameter(nil)
	normTypeBefore = normGeneric.TypeCount
	normSymbolBefore = normGeneric.SymbolCount
	genericVariadic := normGeneric.createTupleTypeEx([]*Type{genericParam}, []TupleElementInfo{{flags: ElementFlagsVariadic}}, false)
	genericVariadicTarget := genericVariadic.TargetTupleType()
	emit("tuple.normGeneric.delta", normGeneric.TypeCount-normTypeBefore)
	emit("tuple.normGeneric.symbolDelta", normGeneric.SymbolCount-normSymbolBefore)
	emit("tuple.normGeneric.isTuple", isTupleType(genericVariadic))
	emit("tuple.normGeneric.isMutableTuple", isMutableTupleType(genericVariadic))
	emit("tuple.normGeneric.isGenericTuple", isGenericTupleType(genericVariadic))
	emit("tuple.normGeneric.isSingleGeneric", isSingleElementGenericTupleType(genericVariadic))
	emit("tuple.normGeneric.combinedFlags", uint32(genericVariadicTarget.combinedFlags))
	emit("tuple.normGeneric.min", genericVariadicTarget.minLength)
	emit("tuple.normGeneric.fixed", genericVariadicTarget.FixedLength())
	emit("tuple.normGeneric.memberKeys", oracleTupleMemberKeys(genericVariadicTarget.declaredMembers))
	emit("tuple.normGeneric.arg", normGeneric.getTypeArguments(genericVariadic)[0] == genericParam)
	emit("tuple.normGeneric.targetIdentity", genericVariadicTarget.AsType() == normGeneric.getTupleTargetType([]TupleElementInfo{{flags: ElementFlagsVariadic}}, false))

	normSpread := &Checker{strictNullChecks: true, exactOptionalPropertyTypes: false}
	initializeTupleOracle(normSpread)
	innerTuple := normSpread.createTupleType([]*Type{normSpread.stringType, normSpread.numberType})
	spreadTupleCountBefore := len(normSpread.tupleTypes)
	normTypeBefore = normSpread.TypeCount
	normSymbolBefore = normSpread.SymbolCount
	spreadTuple := normSpread.createTupleTypeEx([]*Type{normSpread.booleanType, innerTuple}, []TupleElementInfo{{flags: ElementFlagsRequired}, {flags: ElementFlagsVariadic}}, false)
	spreadTarget := spreadTuple.TargetTupleType()
	emit("tuple.normSpread.delta", normSpread.TypeCount-normTypeBefore)
	emit("tuple.normSpread.symbolDelta", normSpread.SymbolCount-normSymbolBefore)
	emit("tuple.normSpread.tupleCountDelta", len(normSpread.tupleTypes)-spreadTupleCountBefore)
	emit("tuple.normSpread.combinedFlags", uint32(spreadTarget.combinedFlags))
	emit("tuple.normSpread.min", spreadTarget.minLength)
	emit("tuple.normSpread.fixed", spreadTarget.FixedLength())
	spreadFlags := make([]string, len(spreadTarget.ElementFlags()))
	for index, flag := range spreadTarget.ElementFlags() {
		spreadFlags[index] = fmt.Sprintf("%d", uint32(flag))
	}
	emit("tuple.normSpread.flags", strings.Join(spreadFlags, ","))
	emit("tuple.normSpread.memberKeys", oracleTupleMemberKeys(spreadTarget.declaredMembers))
	emit("tuple.normSpread.argCount", len(normSpread.getTypeArguments(spreadTuple)))
	emit("tuple.normSpread.arg0", normSpread.getTypeArguments(spreadTuple)[0] == normSpread.booleanType)
	emit("tuple.normSpread.arg1", normSpread.getTypeArguments(spreadTuple)[1] == normSpread.stringType)
	emit("tuple.normSpread.arg2", normSpread.getTypeArguments(spreadTuple)[2] == normSpread.numberType)
	emit("tuple.normSpread.notGeneric", !isGenericTupleType(spreadTuple))
	emit("tuple.normSpread.variadicTargetDistinct", spreadTarget.AsType() != normSpread.getTupleTargetType([]TupleElementInfo{{flags: ElementFlagsRequired}, {flags: ElementFlagsVariadic}}, false))

	normArray := &Checker{strictNullChecks: true, exactOptionalPropertyTypes: false}
	initializeTupleOracle(normArray)
	arrayString := normArray.createTypeReference(normArray.globalArrayType, []*Type{normArray.stringType})
	normTypeBefore = normArray.TypeCount
	normalizedArray := normArray.createTupleTypeEx([]*Type{arrayString}, []TupleElementInfo{{flags: ElementFlagsVariadic}}, false)
	emit("tuple.normArray.delta", normArray.TypeCount-normTypeBefore)
	emit("tuple.normArray.sameIdentity", normalizedArray == arrayString)
	emit("tuple.normArray.isArray", normArray.isArrayType(normalizedArray))
	emit("tuple.normArray.isTuple", isTupleType(normalizedArray))
	emit("tuple.normArray.argString", normArray.getTypeArguments(normalizedArray)[0] == normArray.stringType)
	emit("tuple.normArray.tupleCount", len(normArray.tupleTypes))

	normInvalid := &Checker{strictNullChecks: true, exactOptionalPropertyTypes: false}
	initializeTupleOracle(normInvalid)
	normTypeBefore = normInvalid.TypeCount
	normalizedInvalid := normInvalid.createTupleTypeEx([]*Type{normInvalid.undefinedType}, []TupleElementInfo{{flags: ElementFlagsVariadic}}, false)
	emit("tuple.normInvalid.delta", normInvalid.TypeCount-normTypeBefore)
	emit("tuple.normInvalid.targetGlobalArray", normalizedInvalid.Target() == normInvalid.globalArrayType)
	emit("tuple.normInvalid.argError", normInvalid.getTypeArguments(normalizedInvalid)[0] == normInvalid.errorType)

	normDistribute := &Checker{strictNullChecks: true, exactOptionalPropertyTypes: false}
	initializeTupleOracle(normDistribute)
	arrayNumber := normDistribute.createTypeReference(normDistribute.globalArrayType, []*Type{normDistribute.numberType})
	arrayString2 := normDistribute.createTypeReference(normDistribute.globalArrayType, []*Type{normDistribute.stringType})
	arrayUnion := normDistribute.getUnionType([]*Type{arrayString2, arrayNumber})
	emit("tuple.normDistribute.arrayOrder", oracleSign(CompareTypes(arrayNumber, arrayString2)))
	normTypeBefore = normDistribute.TypeCount
	normSymbolBefore = normDistribute.SymbolCount
	distributeTupleCountBefore := len(normDistribute.tupleTypes)
	distributedArrays := normDistribute.createTupleTypeEx([]*Type{normDistribute.booleanType, arrayUnion}, []TupleElementInfo{{flags: ElementFlagsRequired}, {flags: ElementFlagsVariadic}}, false)
	emit("tuple.normDistribute.delta", normDistribute.TypeCount-normTypeBefore)
	emit("tuple.normDistribute.symbolDelta", normDistribute.SymbolCount-normSymbolBefore)
	emit("tuple.normDistribute.tupleCountDelta", len(normDistribute.tupleTypes)-distributeTupleCountBefore)
	emit("tuple.normDistribute.isUnion", distributedArrays.IsUnion())
	emit("tuple.normDistribute.memberCount", len(distributedArrays.Types()))
	distributedArrayFirst := distributedArrays.Types()[0]
	distributedArraySecond := distributedArrays.Types()[1]
	distributedTargetFirst := distributedArrayFirst.TargetTupleType()
	distributedTargetSecond := distributedArraySecond.TargetTupleType()
	emit("tuple.normDistribute.sharedTarget", distributedTargetFirst == distributedTargetSecond)
	emit("tuple.normDistribute.targetFlags", uint32(distributedTargetFirst.combinedFlags))
	emit("tuple.normDistribute.targetMin", distributedTargetFirst.minLength)
	emit("tuple.normDistribute.targetFixed", distributedTargetFirst.FixedLength())
	emit("tuple.normDistribute.firstHead", normDistribute.getTypeArguments(distributedArrayFirst)[0] == normDistribute.booleanType)
	emit("tuple.normDistribute.firstRestNumber", normDistribute.getTypeArguments(distributedArrayFirst)[1] == normDistribute.numberType)
	emit("tuple.normDistribute.secondRestString", normDistribute.getTypeArguments(distributedArraySecond)[1] == normDistribute.stringType)
	emit("tuple.normDistribute.firstRestType", normDistribute.getRestTypeOfTupleType(distributedArrayFirst) == normDistribute.numberType)
	emit("tuple.normDistribute.secondRestType", normDistribute.getRestTypeOfTupleType(distributedArraySecond) == normDistribute.stringType)
	emit("tuple.normDistribute.memberOrder", oracleSign(CompareTypes(distributedArrayFirst, distributedArraySecond)))

	normTypeVars := &Checker{strictNullChecks: true, exactOptionalPropertyTypes: false}
	initializeTupleOracle(normTypeVars)
	typeVarA := normTypeVars.newTypeParameter(nil)
	typeVarB := normTypeVars.newTypeParameter(nil)
	typeVarUnion := normTypeVars.getUnionType([]*Type{typeVarB, typeVarA})
	emit("tuple.normTypeVars.unionOrder", typeVarUnion.Types()[0] == typeVarA)
	normTypeBefore = normTypeVars.TypeCount
	normSymbolBefore = normTypeVars.SymbolCount
	distributedTypeVars := normTypeVars.createTupleTypeEx([]*Type{typeVarUnion}, []TupleElementInfo{{flags: ElementFlagsVariadic}}, false)
	emit("tuple.normTypeVars.delta", normTypeVars.TypeCount-normTypeBefore)
	emit("tuple.normTypeVars.symbolDelta", normTypeVars.SymbolCount-normSymbolBefore)
	emit("tuple.normTypeVars.tupleCount", len(normTypeVars.tupleTypes))
	emit("tuple.normTypeVars.isUnion", distributedTypeVars.IsUnion())
	emit("tuple.normTypeVars.memberCount", len(distributedTypeVars.Types()))
	distributedVarFirst := distributedTypeVars.Types()[0]
	distributedVarSecond := distributedTypeVars.Types()[1]
	distributedVarTarget := distributedVarFirst.TargetTupleType()
	emit("tuple.normTypeVars.sharedTarget", distributedVarTarget == distributedVarSecond.TargetTupleType())
	emit("tuple.normTypeVars.targetFlags", uint32(distributedVarTarget.combinedFlags))
	emit("tuple.normTypeVars.firstArgA", normTypeVars.getTypeArguments(distributedVarFirst)[0] == typeVarA)
	emit("tuple.normTypeVars.secondArgB", normTypeVars.getTypeArguments(distributedVarSecond)[0] == typeVarB)
	emit("tuple.normTypeVars.bothGeneric", isGenericTupleType(distributedVarFirst) && isGenericTupleType(distributedVarSecond))
	emit("tuple.normTypeVars.memberOrder", oracleSign(CompareTypes(distributedVarFirst, distributedVarSecond)))
	emit("tuple.normTypeVars.reverseOrder", oracleSign(CompareTypes(distributedVarSecond, distributedVarFirst)))

	instWorker := &Checker{strictNullChecks: true, exactOptionalPropertyTypes: false}
	initializeTupleOracle(instWorker)
	workerA := instWorker.newTypeParameter(nil)
	workerB := instWorker.newTypeParameter(nil)
	workerC := instWorker.newTypeParameter(nil)
	workerAB := newTypeMapper([]*Type{workerA, workerB}, []*Type{instWorker.stringType, instWorker.numberType})

	reqOptTarget := instWorker.getTupleTargetType([]TupleElementInfo{{flags: ElementFlagsRequired}, {flags: ElementFlagsOptional}}, false)
	rawReqOpt := instWorker.createTypeReference(reqOptTarget, []*Type{workerA, workerB})
	workerCountBefore := instWorker.TotalInstantiationCount
	instReqOpt := instWorker.instantiateType(rawReqOpt, workerAB)
	emit("instantiate.tupleOpt.distinct", instReqOpt != rawReqOpt)
	emit("instantiate.tupleOpt.target", instReqOpt.Target() == reqOptTarget)
	emit("instantiate.tupleOpt.delta", instWorker.TotalInstantiationCount-workerCountBefore)
	emit("instantiate.tupleOpt.argCount", len(instWorker.getTypeArguments(instReqOpt)))
	emit("instantiate.tupleOpt.arg0", instWorker.getTypeArguments(instReqOpt)[0] == instWorker.stringType)
	emit("instantiate.tupleOpt.arg1Union", instWorker.getTypeArguments(instReqOpt)[1] == instWorker.getUnionType([]*Type{instWorker.numberType, instWorker.undefinedType}))
	emit("instantiate.tupleOpt.repeatIdentity", instWorker.instantiateType(rawReqOpt, workerAB) == instReqOpt)
	emit("instantiate.tupleOpt.unchangedIdentity", instWorker.instantiateType(rawReqOpt, newSimpleTypeMapper(workerC, instWorker.booleanType)) == rawReqOpt)

	singleTarget := instWorker.getTupleTargetType([]TupleElementInfo{{flags: ElementFlagsRequired}}, false)
	singleParam := singleTarget.AsTupleType().TypeParameters()[0]
	singleInst := instWorker.instantiateType(singleTarget, newSimpleTypeMapper(singleParam, instWorker.stringType))
	emit("instantiate.tupleTarget.distinct", singleInst != singleTarget)
	emit("instantiate.tupleTarget.kind", uint8(singleInst.kind))
	emit("instantiate.tupleTarget.objectFlags", uint32(singleInst.objectFlags))
	emit("instantiate.tupleTarget.target", singleInst.Target() == singleTarget)
	emit("instantiate.tupleTarget.arg0", instWorker.getTypeArguments(singleInst)[0] == instWorker.stringType)

	rawExtraTuple := instWorker.createTypeReference(singleTarget, []*Type{workerA, workerB})
	instExtraTuple := instWorker.instantiateType(rawExtraTuple, workerAB)
	emit("instantiate.tupleExtra.argCount", len(instWorker.getTypeArguments(instExtraTuple)))
	emit("instantiate.tupleExtra.arg0", instWorker.getTypeArguments(instExtraTuple)[0] == instWorker.stringType)
	emit("instantiate.tupleExtra.arg1", instWorker.getTypeArguments(instExtraTuple)[1] == instWorker.numberType)
	emit("instantiate.tupleExtra.elementsCount", len(instWorker.getElementTypes(instExtraTuple)))
	emit("instantiate.tupleExtra.element0", instWorker.getElementTypes(instExtraTuple)[0] == instWorker.stringType)

	workerArrayNumber := instWorker.createTypeReference(instWorker.globalArrayType, []*Type{instWorker.numberType})
	workerArrayString := instWorker.createTypeReference(instWorker.globalArrayType, []*Type{instWorker.stringType})
	workerArrayUnion := instWorker.getUnionType([]*Type{workerArrayString, workerArrayNumber})
	reqVariadicTarget := instWorker.getTupleTargetType([]TupleElementInfo{{flags: ElementFlagsRequired}, {flags: ElementFlagsVariadic}}, false)
	rawVariadicTuple := instWorker.createTypeReference(reqVariadicTarget, []*Type{workerA, workerB})
	workerToVariadic := newTypeMapper([]*Type{workerA, workerB}, []*Type{instWorker.booleanType, workerArrayUnion})
	instVariadicTuple := instWorker.instantiateType(rawVariadicTuple, workerToVariadic)
	emit("instantiate.tupleVariadic.isUnion", instVariadicTuple.IsUnion())
	emit("instantiate.tupleVariadic.memberCount", len(instVariadicTuple.Types()))
	emit("instantiate.tupleVariadic.cachedIdentity", instVariadicTuple == instWorker.createNormalizedTupleTypeEx(reqVariadicTarget, []*Type{instWorker.booleanType, workerArrayUnion}, ObjectFlagsNone))
	instVariadicFirst := instVariadicTuple.Types()[0]
	instVariadicSecond := instVariadicTuple.Types()[1]
	emit("instantiate.tupleVariadic.sharedTarget", instVariadicFirst.TargetTupleType() == instVariadicSecond.TargetTupleType())
	emit("instantiate.tupleVariadic.firstHead", instWorker.getTypeArguments(instVariadicFirst)[0] == instWorker.booleanType)
	emit("instantiate.tupleVariadic.firstRest", instWorker.getTypeArguments(instVariadicFirst)[1] == instWorker.numberType)
	emit("instantiate.tupleVariadic.secondRest", instWorker.getTypeArguments(instVariadicSecond)[1] == instWorker.stringType)

	tupleRefA := instWorker.createTypeReference(singleTarget, []*Type{workerA})
	tupleRefB := instWorker.createTypeReference(singleTarget, []*Type{workerB})
	tupleUnion := instWorker.getUnionType([]*Type{tupleRefA, tupleRefB})
	instTupleUnion := instWorker.instantiateType(tupleUnion, workerAB)
	expectedTupleNumber := instWorker.createTypeReference(singleTarget, []*Type{instWorker.numberType})
	expectedTupleString := instWorker.createTypeReference(singleTarget, []*Type{instWorker.stringType})
	expectedTupleUnion := instWorker.getUnionType([]*Type{expectedTupleString, expectedTupleNumber})
	emit("instantiate.tupleUnion.identity", instTupleUnion == expectedTupleUnion)
	emit("instantiate.tupleUnion.memberCount", len(instTupleUnion.Types()))
	emit("instantiate.tupleUnion.firstNumber", instTupleUnion.Types()[0] == expectedTupleNumber)
	emit("instantiate.tupleUnion.secondString", instTupleUnion.Types()[1] == expectedTupleString)

	keyAliasSymbol := ast.NewSymbol()
	keyAliasA := &TypeAlias{symbol: keyAliasSymbol, typeArguments: []*Type{workerA}}
	keyAliasB := &TypeAlias{symbol: keyAliasSymbol, typeArguments: []*Type{workerB}}
	emit("instantiate.key.same", getTypeInstantiationKey([]*Type{workerA, workerB}, keyAliasA, false) == getTypeInstantiationKey([]*Type{workerA, workerB}, keyAliasA, false))
	emit("instantiate.key.argOrder", getTypeInstantiationKey([]*Type{workerA, workerB}, keyAliasA, false) != getTypeInstantiationKey([]*Type{workerB, workerA}, keyAliasA, false))
	emit("instantiate.key.alias", getTypeInstantiationKey([]*Type{workerA}, keyAliasA, false) != getTypeInstantiationKey([]*Type{workerA}, keyAliasB, false))
	emit("instantiate.key.singleSignature", getTypeInstantiationKey([]*Type{workerA}, nil, false) != getTypeInstantiationKey([]*Type{workerA}, nil, true))
	emit("instantiate.key.nilAlias", getTypeInstantiationKey([]*Type{workerA}, nil, false) == getTypeInstantiationKey([]*Type{workerA}, nil, false))

	instNodeFactory := ast.NewNodeFactory(ast.NodeFactoryHooks{})
	indexDeclaration := instNodeFactory.NewIdentifier("indexDeclaration")
	indexComponent1 := instNodeFactory.NewIdentifier("component1")
	indexComponent2 := instNodeFactory.NewIdentifier("component2")
	indexComponents := []*ast.Node{indexComponent1, indexComponent2}
	indexOriginal := instWorker.newIndexInfo(workerA, workerB, true, indexDeclaration, indexComponents)
	indexOriginal.indexSymbol = ast.NewSymbol()
	emit("instantiate.index.sameWhenKeyMapped", instWorker.instantiateIndexInfo(indexOriginal, newSimpleTypeMapper(workerA, instWorker.stringType)) == indexOriginal)
	indexChanged := instWorker.instantiateIndexInfo(indexOriginal, newSimpleTypeMapper(workerB, instWorker.numberType))
	emit("instantiate.index.changed", indexChanged != indexOriginal)
	emit("instantiate.index.keyUnchanged", indexChanged.KeyType() == workerA)
	emit("instantiate.index.valueMapped", indexChanged.ValueType() == instWorker.numberType)
	emit("instantiate.index.readonly", indexChanged.IsReadonly())
	emit("instantiate.index.declaration", indexChanged.Declaration() == indexDeclaration)
	emit("instantiate.index.componentsIdentity", len(indexChanged.components) == 2 && &indexChanged.components[0] == &indexComponents[0])
	emit("instantiate.index.indexSymbolNil", indexChanged.indexSymbol == nil)
	indexOther := instWorker.newIndexInfo(workerA, workerC, false, nil, nil)
	indexList := []*IndexInfo{indexOriginal, indexOther}
	changedIndexInfos := instWorker.instantiateIndexInfos(indexList, workerAB)
	emit("instantiate.indexList.changedSlice", &changedIndexInfos[0] != &indexList[0])
	emit("instantiate.indexList.firstChanged", changedIndexInfos[0] != indexOriginal)
	emit("instantiate.indexList.firstValue", changedIndexInfos[0].ValueType() == instWorker.numberType)
	emit("instantiate.indexList.secondSame", changedIndexInfos[1] == indexOther)
	emit("instantiate.indexList.originalUnchanged", indexList[0] == indexOriginal)
	emit("instantiate.indexList.unchangedSlice", &instWorker.instantiateIndexInfos(indexList, newSimpleTypeMapper(instWorker.stringType, instWorker.numberType))[0] == &indexList[0])
	emit("instantiate.indexList.nil", instWorker.instantiateIndexInfos(nil, workerAB) == nil)
	emptyIndexInfos := []*IndexInfo{}
	emptyIndexInfosResult := instWorker.instantiateIndexInfos(emptyIndexInfos, workerAB)
	emit("instantiate.indexList.emptyNonNil", emptyIndexInfosResult != nil && len(emptyIndexInfosResult) == 0)

	workerDeferredNode := instNodeFactory.NewIdentifier("deferredReference")
	workerDeferredTarget := instWorker.newObjectType(ObjectFlagsInterface, nil)
	workerDeferredMapper := newSimpleTypeMapper(workerA, instWorker.stringType)
	workerDeferredAlias := &TypeAlias{symbol: keyAliasSymbol, typeArguments: []*Type{workerB}}
	workerDeferredCreated := instWorker.createDeferredTypeReference(workerDeferredTarget, workerDeferredNode, workerDeferredMapper, workerDeferredAlias)
	workerDeferredData := workerDeferredCreated.AsTypeReference()
	emit("instantiate.deferred.kind", uint8(workerDeferredCreated.kind))
	emit("instantiate.deferred.objectFlags", uint32(workerDeferredCreated.objectFlags))
	emit("instantiate.deferred.target", workerDeferredData.target == workerDeferredTarget)
	emit("instantiate.deferred.node", workerDeferredData.node == workerDeferredNode)
	emit("instantiate.deferred.mapper", workerDeferredData.mapper == workerDeferredMapper)
	emit("instantiate.deferred.alias", workerDeferredCreated.alias == workerDeferredAlias)
	workerDeferredPlainNode := instNodeFactory.NewIdentifier("deferredPlain")
	workerDeferredPlainNode.Parent = instNodeFactory.NewIdentifier("deferredParent")
	workerDeferredPlain := instWorker.createDeferredTypeReference(workerDeferredTarget, workerDeferredPlainNode, workerDeferredMapper, nil)
	emit("instantiate.deferred.plainAliasNil", workerDeferredPlain.alias == nil)
	emit("instantiate.deferred.plainNode", workerDeferredPlain.AsTypeReference().node == workerDeferredPlainNode)

	instObject := &Checker{strictNullChecks: true, exactOptionalPropertyTypes: false}
	initializeTupleOracle(instObject)
	objTpA := instObject.newTypeParameter(nil)
	objTpB := instObject.newTypeParameter(nil)
	objMapperAString := newSimpleTypeMapper(objTpA, instObject.stringType)
	objFactory := ast.NewNodeFactory(ast.NodeFactoryHooks{})

	noOuterDecl := objFactory.NewTypeLiteralNode(nil)
	noOuterSymbol := instObject.newSymbol(ast.SymbolFlagsObjectLiteral, "noOuterAnon")
	noOuterSymbol.SetDeclarations([]*ast.Node{noOuterDecl})
	noOuterObject := instObject.newObjectType(ObjectFlagsAnonymous, noOuterSymbol)
	instObject.typeNodeLinks.Get(noOuterDecl).setOuterTypeParameters(instObject, []*Type{})
	emit("instantiate.anonymousNoOuter.identity", instObject.instantiateType(noOuterObject, objMapperAString) == noOuterObject)
	emit("instantiate.anonymousNoOuter.computedFlag", noOuterObject.objectFlags&ObjectFlagsCouldContainTypeVariablesComputed != 0)
	emit("instantiate.anonymousNoOuter.instantiationsNil", noOuterObject.AsObjectType().instantiations == nil)

	anonDecl := objFactory.NewTypeLiteralNode(nil)
	anonSymbol := instObject.newSymbol(ast.SymbolFlagsObjectLiteral, "anonObject")
	anonSymbol.SetDeclarations([]*ast.Node{anonDecl})
	anonObject := instObject.newObjectType(ObjectFlagsAnonymous, anonSymbol)
	instObject.typeNodeLinks.Get(anonDecl).setOuterTypeParameters(instObject, []*Type{objTpA})
	anonResult := instObject.instantiateType(anonObject, objMapperAString)
	emit("instantiate.anonymous.distinct", anonResult != anonObject)
	emit("instantiate.anonymous.kind", uint8(anonResult.kind))
	emit("instantiate.anonymous.flags", uint32(anonResult.flags))
	emit("instantiate.anonymous.objectFlags", uint32(anonResult.objectFlags))
	emit("instantiate.anonymous.symbol", anonResult.Symbol() == anonSymbol)
	emit("instantiate.anonymous.target", anonResult.Target() == anonObject)
	emit("instantiate.anonymous.mapperDistinct", anonResult.AsObjectType().mapper != objMapperAString)
	emit("instantiate.anonymous.mapperA", anonResult.AsObjectType().mapper.Map(objTpA) == instObject.stringType)
	emit("instantiate.anonymous.mapperB", anonResult.AsObjectType().mapper.Map(objTpB) == objTpB)
	emit("instantiate.anonymous.aliasNil", anonResult.alias == nil)
	emit("instantiate.anonymous.cacheCount", len(anonObject.AsObjectType().instantiations))
	emit("instantiate.anonymous.repeatIdentity", instObject.instantiateType(anonObject, objMapperAString) == anonResult)
	emit("instantiate.anonymous.identityCache", instObject.instantiateType(anonObject, newSimpleTypeMapper(objTpA, objTpA)) == anonObject)
	emit("instantiate.anonymous.identityKeepsCount", len(anonObject.AsObjectType().instantiations))
	objMapperANumber := newSimpleTypeMapper(objTpA, instObject.numberType)
	anonNumberResult := instObject.instantiateType(anonObject, objMapperANumber)
	emit("instantiate.anonymous.distinctNumber", anonNumberResult != anonResult)
	emit("instantiate.anonymous.numberArg", anonNumberResult.AsObjectType().mapper.Map(objTpA) == instObject.numberType)
	emit("instantiate.anonymous.countAfterNumber", len(anonObject.AsObjectType().instantiations))
	anonVariableResult := instObject.instantiateType(anonObject, newSimpleTypeMapper(objTpA, objTpB))
	emit("instantiate.anonymous.variableFlag", anonVariableResult.objectFlags&ObjectFlagsCouldContainTypeVariablesComputed != 0 && anonVariableResult.objectFlags&ObjectFlagsCouldContainTypeVariables != 0)
	anonIndirectResult := instObject.instantiateType(anonVariableResult, newSimpleTypeMapper(objTpB, instObject.numberType))
	emit("instantiate.anonymous.instantiatedPath", anonIndirectResult == anonNumberResult)
	emit("instantiate.anonymous.countAfterIndirect", len(anonObject.AsObjectType().instantiations))

	aliasDecl := objFactory.NewTypeLiteralNode(nil)
	aliasObjectSymbol := instObject.newSymbol(ast.SymbolFlagsObjectLiteral, "aliasedObject")
	aliasObjectSymbol.SetDeclarations([]*ast.Node{aliasDecl})
	aliasObject := instObject.newObjectType(ObjectFlagsAnonymous, aliasObjectSymbol)
	inputAliasSymbol := instObject.newSymbol(ast.SymbolFlagsTypeAlias, "InputAlias")
	aliasObject.alias = &TypeAlias{symbol: inputAliasSymbol, typeArguments: []*Type{objTpA}}
	instObject.typeNodeLinks.Get(aliasDecl).setOuterTypeParameters(instObject, []*Type{objTpA})
	aliasInstantiated := instObject.instantiateType(aliasObject, objMapperAString)
	emit("instantiate.anonymousAlias.distinct", aliasInstantiated.alias != aliasObject.alias)
	emit("instantiate.anonymousAlias.symbol", aliasInstantiated.Alias().Symbol() == inputAliasSymbol)
	emit("instantiate.anonymousAlias.arg", aliasInstantiated.Alias().TypeArguments()[0] == instObject.stringType)
	emit("instantiate.anonymousAlias.cacheCount", len(aliasObject.AsObjectType().instantiations))

	overrideDecl := objFactory.NewTypeLiteralNode(nil)
	overrideSymbol := instObject.newSymbol(ast.SymbolFlagsObjectLiteral, "overrideObject")
	overrideSymbol.SetDeclarations([]*ast.Node{overrideDecl})
	overrideObject := instObject.newObjectType(ObjectFlagsAnonymous, overrideSymbol)
	instObject.typeNodeLinks.Get(overrideDecl).setOuterTypeParameters(instObject, []*Type{objTpA})
	overrideAliasSymbol := instObject.newSymbol(ast.SymbolFlagsTypeAlias, "OverrideAlias")
	overrideAlias := &TypeAlias{symbol: overrideAliasSymbol, typeArguments: []*Type{objTpA}}
	overrideResult := instObject.instantiateTypeWithAlias(overrideObject, objMapperAString, overrideAlias)
	emit("instantiate.anonymousOverride.aliasIdentity", overrideResult.alias == overrideAlias)
	emit("instantiate.anonymousOverride.aliasArgUnmapped", overrideResult.Alias().TypeArguments()[0] == objTpA)
	emit("instantiate.anonymousOverride.cacheCount", len(overrideObject.AsObjectType().instantiations))

	propagatingDecl := objFactory.NewTypeLiteralNode(nil)
	propagatingSymbol := instObject.newSymbol(ast.SymbolFlagsObjectLiteral, "propagatingObject")
	propagatingSymbol.SetDeclarations([]*ast.Node{propagatingDecl})
	propagatingObject := instObject.newObjectType(ObjectFlagsAnonymous, propagatingSymbol)
	propagatingObject.alias = &TypeAlias{symbol: overrideAliasSymbol, typeArguments: []*Type{instObject.undefinedWideningType}}
	instObject.typeNodeLinks.Get(propagatingDecl).setOuterTypeParameters(instObject, []*Type{objTpA})
	propagatingResult := instObject.instantiateType(propagatingObject, objMapperAString)
	emit("instantiate.anonymousAlias.propagatingFlag", propagatingResult.objectFlags&ObjectFlagsContainsWideningType != 0)

	expressionNode := objFactory.NewIdentifier("instantiationExpression")
	expressionSymbol := instObject.newSymbol(ast.SymbolFlagsObjectLiteral, "instantiationExpression")
	expressionSymbol.SetDeclarations([]*ast.Node{expressionNode})
	expressionObject := instObject.newObjectType(ObjectFlagsAnonymous|ObjectFlagsInstantiationExpressionType, expressionSymbol)
	expressionObject.AsInstantiationExpressionType().node = expressionNode
	instObject.typeNodeLinks.Get(expressionNode).setOuterTypeParameters(instObject, []*Type{objTpA})
	expressionResult := instObject.instantiateType(expressionObject, objMapperAString)
	emit("instantiate.expression.distinct", expressionResult != expressionObject)
	emit("instantiate.expression.kind", uint8(expressionResult.kind))
	emit("instantiate.expression.objectFlags", uint32(expressionResult.objectFlags))
	emit("instantiate.expression.node", expressionResult.AsInstantiationExpressionType().node == expressionNode)
	emit("instantiate.expression.target", expressionResult.Target() == expressionObject)
	emit("instantiate.expression.mapperA", expressionResult.AsObjectType().mapper.Map(objTpA) == instObject.stringType)
	emit("instantiate.expression.repeatIdentity", instObject.instantiateType(expressionObject, objMapperAString) == expressionResult)
	emit("instantiate.expression.cacheCount", len(expressionObject.AsObjectType().instantiations))

	workerDeferredInstDecl := objFactory.NewIdentifier("deferredInstantiationNode")
	workerDeferredInstDecl.Parent = objFactory.NewIdentifier("deferredInstantiationParent")
	workerDeferredInstTarget := instObject.newObjectType(ObjectFlagsInterface, nil)
	workerDeferredInstLinks := instObject.typeNodeLinks.Get(workerDeferredInstDecl)
	workerDeferredInstLinks.resolvedType = workerDeferredInstTarget
	workerDeferredInstLinks.setOuterTypeParameters(instObject, []*Type{objTpA})
	workerDeferredInstInput := instObject.createDeferredTypeReference(workerDeferredInstTarget, workerDeferredInstDecl, nil, nil)
	workerDeferredInstResult := instObject.instantiateType(workerDeferredInstInput, objMapperAString)
	emit("instantiate.deferredObject.distinct", workerDeferredInstResult != workerDeferredInstInput)
	emit("instantiate.deferredObject.kind", uint8(workerDeferredInstResult.kind))
	emit("instantiate.deferredObject.objectFlags", uint32(workerDeferredInstResult.objectFlags))
	emit("instantiate.deferredObject.target", workerDeferredInstResult.Target() == workerDeferredInstTarget)
	emit("instantiate.deferredObject.mapperA", workerDeferredInstResult.AsObjectType().mapper.Map(objTpA) == instObject.stringType)
	emit("instantiate.deferredObject.aliasNil", workerDeferredInstResult.alias == nil)
	emit("instantiate.deferredObject.repeatIdentity", instObject.instantiateType(workerDeferredInstInput, objMapperAString) == workerDeferredInstResult)
	emit("instantiate.deferredObject.cacheCount", len(workerDeferredInstTarget.AsObjectType().instantiations))

	workerDeferredRefDecl := objFactory.NewIdentifier("deferredReferenceObjectNode")
	workerDeferredRefDecl.Parent = objFactory.NewIdentifier("deferredReferenceObjectParent")
	workerDeferredRefOrigin := instObject.newObjectType(ObjectFlagsInterface, nil)
	workerDeferredRefOrigin.AsInterfaceType().instantiations = make(map[CacheHashKey]*Type)
	workerDeferredRefTarget := instObject.createTypeReference(workerDeferredRefOrigin, []*Type{objTpB})
	workerDeferredRefLinks := instObject.typeNodeLinks.Get(workerDeferredRefDecl)
	workerDeferredRefLinks.resolvedType = workerDeferredRefTarget
	workerDeferredRefLinks.setOuterTypeParameters(instObject, []*Type{objTpA})
	workerDeferredRefInput := instObject.createDeferredTypeReference(workerDeferredRefTarget, workerDeferredRefDecl, nil, nil)
	workerDeferredRefResult := instObject.instantiateType(workerDeferredRefInput, objMapperAString)
	workerDeferredRefData := workerDeferredRefResult.AsTypeReference()
	emit("instantiate.deferredReferenceObject.distinct", workerDeferredRefResult != workerDeferredRefInput)
	emit("instantiate.deferredReferenceObject.kind", uint8(workerDeferredRefResult.kind))
	emit("instantiate.deferredReferenceObject.objectFlags", uint32(workerDeferredRefResult.objectFlags))
	emit("instantiate.deferredReferenceObject.target", workerDeferredRefData.target == workerDeferredRefTarget)
	emit("instantiate.deferredReferenceObject.node", workerDeferredRefData.node == workerDeferredRefDecl)
	emit("instantiate.deferredReferenceObject.mapperA", workerDeferredRefData.mapper.Map(objTpA) == instObject.stringType)
	emit("instantiate.deferredReferenceObject.argsNil", workerDeferredRefData.resolvedTypeArguments == nil)
	emit("instantiate.deferredReferenceObject.aliasNil", workerDeferredRefResult.alias == nil)
	emit("instantiate.deferredReferenceObject.repeatIdentity", instObject.instantiateType(workerDeferredRefInput, objMapperAString) == workerDeferredRefResult)
	emit("instantiate.deferredReferenceObject.cacheCount", len(workerDeferredRefTarget.AsObjectType().instantiations))

	mappedTypeDeclaration := objFactory.NewMappedTypeNode(nil, nil, nil, nil, nil, nil).AsMappedTypeNode()
	mappedOriginalParameter := instObject.newTypeParameter(instObject.newSymbol(ast.SymbolFlagsTypeParameter, "P"))
	mappedSource := instObject.newObjectType(ObjectFlagsMapped, nil)
	mappedSource.AsMappedType().declaration = mappedTypeDeclaration
	mappedSource.AsMappedType().typeParameter = mappedOriginalParameter
	mappedInstantiated := instObject.instantiateAnonymousType(mappedSource, objMapperAString, nil)
	mappedFreshParameter := mappedInstantiated.AsMappedType().typeParameter
	emit("instantiate.anonymousMapped.distinct", mappedInstantiated != mappedSource)
	emit("instantiate.anonymousMapped.kind", uint8(mappedInstantiated.kind))
	emit("instantiate.anonymousMapped.objectFlags", uint32(mappedInstantiated.objectFlags))
	emit("instantiate.anonymousMapped.declaration", mappedInstantiated.AsMappedType().declaration == mappedTypeDeclaration)
	emit("instantiate.anonymousMapped.target", mappedInstantiated.Target() == mappedSource)
	emit("instantiate.anonymousMapped.freshDistinct", mappedFreshParameter != mappedOriginalParameter)
	emit("instantiate.anonymousMapped.freshSymbol", mappedFreshParameter.Symbol() == mappedOriginalParameter.Symbol())
	emit("instantiate.anonymousMapped.freshTarget", mappedFreshParameter.AsTypeParameter().target == mappedOriginalParameter)
	emit("instantiate.anonymousMapped.freshMapper", mappedFreshParameter.AsTypeParameter().mapper == mappedInstantiated.AsObjectType().mapper)
	emit("instantiate.anonymousMapped.outerMap", mappedInstantiated.AsObjectType().mapper.Map(objTpA) == instObject.stringType)
	emit("instantiate.anonymousMapped.innerMap", mappedInstantiated.AsObjectType().mapper.Map(mappedOriginalParameter) == mappedFreshParameter)
	emit("instantiate.anonymousMapped.sourceUnchanged", mappedSource.AsMappedType().typeParameter == mappedOriginalParameter)

	mappedFallbackParameterNode := objFactory.NewTypeParameterDeclaration(nil, objFactory.NewIdentifier("P"), nil, nil, nil)
	mappedFallbackParameterSymbol := instObject.newSymbol(ast.SymbolFlagsTypeParameter, "P")
	mappedFallbackParameterNode.AsTypeParameterDeclaration().Symbol = mappedFallbackParameterSymbol
	mappedFallbackDeclaration := objFactory.NewMappedTypeNode(nil, mappedFallbackParameterNode, nil, nil, nil, nil).AsMappedTypeNode()
	mappedFallbackSource := instObject.newObjectType(ObjectFlagsMapped, nil)
	mappedFallbackSource.AsMappedType().declaration = mappedFallbackDeclaration
	mappedFallbackResult := instObject.instantiateAnonymousType(mappedFallbackSource, objMapperAString, nil)
	mappedFallbackOriginal := mappedFallbackSource.AsMappedType().typeParameter
	mappedFallbackFresh := mappedFallbackResult.AsMappedType().typeParameter
	emit("instantiate.anonymousMapped.fallbackCached", mappedFallbackOriginal != nil)
	emit("instantiate.anonymousMapped.fallbackSymbol", mappedFallbackOriginal.Symbol() == mappedFallbackParameterSymbol)
	emit("instantiate.anonymousMapped.fallbackFreshTarget", mappedFallbackFresh.AsTypeParameter().target == mappedFallbackOriginal)
	emit("instantiate.anonymousMapped.fallbackOuterMap", mappedFallbackResult.AsObjectType().mapper.Map(objTpA) == instObject.stringType)

	lazyNoOuterDecl := objFactory.NewTypeLiteralNode(nil)
	lazyNoOuterSymbol := instObject.newSymbol(ast.SymbolFlagsObjectLiteral, "lazyNoOuter")
	lazyNoOuterSymbol.SetDeclarations([]*ast.Node{lazyNoOuterDecl})
	lazyNoOuterObject := instObject.newObjectType(ObjectFlagsAnonymous, lazyNoOuterSymbol)
	lazyNoOuterCount := instObject.TotalInstantiationCount
	lazyNoOuterResult := instObject.instantiateType(lazyNoOuterObject, objMapperAString)
	lazyNoOuterLinks := instObject.typeNodeLinks.Get(lazyNoOuterDecl).getOuterTypeParameters()
	emit("instantiate.lazyOuter.noParent.identity", lazyNoOuterResult == lazyNoOuterObject)
	emit("instantiate.lazyOuter.noParent.links", lazyNoOuterLinks != nil)
	emit("instantiate.lazyOuter.noParent.length", len(lazyNoOuterLinks))
	emit("instantiate.lazyOuter.noParent.instantiationsNil", lazyNoOuterObject.AsObjectType().instantiations == nil)
	emit("instantiate.lazyOuter.noParent.delta", instObject.TotalInstantiationCount-lazyNoOuterCount)

	referencedParamDecl := objFactory.NewTypeParameterDeclaration(nil, objFactory.NewIdentifier("T"), nil, nil, nil)
	referencedParamSymbol := instObject.newSymbol(ast.SymbolFlagsTypeParameter, "T")
	referencedParamDecl.AsTypeParameterDeclaration().Symbol = referencedParamSymbol
	referencedParamSymbol.SetDeclarations([]*ast.Node{referencedParamDecl})
	referencedParamType := instObject.getDeclaredTypeOfTypeParameter(referencedParamSymbol)
	referencedTypeNode := objFactory.NewTypeReferenceNode(objFactory.NewIdentifier("T"), nil)
	instObject.symbolNodeLinks.Get(referencedTypeNode).resolvedSymbol = referencedParamSymbol
	referencedLiteralNode := objFactory.NewTypeLiteralNode(objFactory.NewNodeList([]*ast.Node{referencedTypeNode}))
	referencedLiteralSymbol := instObject.newSymbol(ast.SymbolFlagsTypeLiteral, "referencedLiteral")
	referencedLiteralSymbol.SetDeclarations([]*ast.Node{referencedLiteralNode})
	referencedLiteralNode.AsTypeLiteralNode().Symbol = referencedLiteralSymbol
	referencedAliasDecl := objFactory.NewTypeAliasDeclaration(nil, objFactory.NewIdentifier("ReferencedAlias"), objFactory.NewNodeList([]*ast.Node{referencedParamDecl}), referencedLiteralNode)
	referencedLiteralNode.Parent = referencedAliasDecl
	referencedParamDecl.Parent = referencedAliasDecl
	referencedLiteralObject := instObject.newObjectType(ObjectFlagsAnonymous, referencedLiteralSymbol)
	referencedResult := instObject.instantiateType(referencedLiteralObject, newSimpleTypeMapper(referencedParamType, instObject.stringType))
	referencedOuter := instObject.typeNodeLinks.Get(referencedLiteralNode).getOuterTypeParameters()
	emit("instantiate.lazyOuter.alias.distinct", referencedResult != referencedLiteralObject)
	emit("instantiate.lazyOuter.alias.links", referencedOuter != nil && len(referencedOuter) == 1)
	emit("instantiate.lazyOuter.alias.param", len(referencedOuter) == 1 && referencedOuter[0] == referencedParamType)
	emit("instantiate.lazyOuter.alias.mapped", referencedResult.AsObjectType().mapper.Map(referencedParamType) == instObject.stringType)
	emit("instantiate.lazyOuter.alias.cacheCount", len(referencedLiteralObject.AsObjectType().instantiations))
	emit("instantiate.lazyOuter.alias.identity", instObject.instantiateType(referencedLiteralObject, newSimpleTypeMapper(referencedParamType, referencedParamType)) == referencedLiteralObject)
	emit("instantiate.lazyOuter.alias.repeat", instObject.instantiateType(referencedLiteralObject, newSimpleTypeMapper(referencedParamType, instObject.stringType)) == referencedResult)

	filteredTDecl := objFactory.NewTypeParameterDeclaration(nil, objFactory.NewIdentifier("T"), nil, nil, nil)
	filteredTSymbol := instObject.newSymbol(ast.SymbolFlagsTypeParameter, "T")
	filteredTDecl.AsTypeParameterDeclaration().Symbol = filteredTSymbol
	filteredTSymbol.SetDeclarations([]*ast.Node{filteredTDecl})
	filteredTType := instObject.getDeclaredTypeOfTypeParameter(filteredTSymbol)
	filteredUDecl := objFactory.NewTypeParameterDeclaration(nil, objFactory.NewIdentifier("U"), nil, nil, nil)
	filteredUSymbol := instObject.newSymbol(ast.SymbolFlagsTypeParameter, "U")
	filteredUDecl.AsTypeParameterDeclaration().Symbol = filteredUSymbol
	filteredUSymbol.SetDeclarations([]*ast.Node{filteredUDecl})
	filteredUType := instObject.getDeclaredTypeOfTypeParameter(filteredUSymbol)
	filteredTypeNode := objFactory.NewTypeReferenceNode(objFactory.NewIdentifier("T"), nil)
	instObject.symbolNodeLinks.Get(filteredTypeNode).resolvedSymbol = filteredTSymbol
	filteredLiteralNode := objFactory.NewTypeLiteralNode(objFactory.NewNodeList([]*ast.Node{filteredTypeNode}))
	filteredLiteralSymbol := instObject.newSymbol(ast.SymbolFlagsTypeLiteral, "filteredLiteral")
	filteredLiteralSymbol.SetDeclarations([]*ast.Node{filteredLiteralNode})
	filteredLiteralNode.AsTypeLiteralNode().Symbol = filteredLiteralSymbol
	filteredAliasDecl := objFactory.NewTypeAliasDeclaration(nil, objFactory.NewIdentifier("FilteredAlias"), objFactory.NewNodeList([]*ast.Node{filteredTDecl, filteredUDecl}), filteredLiteralNode)
	filteredLiteralNode.Parent = filteredAliasDecl
	filteredTDecl.Parent = filteredAliasDecl
	filteredUDecl.Parent = filteredAliasDecl
	filteredLiteralObject := instObject.newObjectType(ObjectFlagsAnonymous, filteredLiteralSymbol)
	filteredResult := instObject.instantiateType(filteredLiteralObject, newTypeMapper([]*Type{filteredTType, filteredUType}, []*Type{instObject.stringType, instObject.numberType}))
	filteredOuter := instObject.typeNodeLinks.Get(filteredLiteralNode).getOuterTypeParameters()
	emit("instantiate.lazyOuter.filtered.links", filteredOuter != nil && len(filteredOuter) == 1)
	emit("instantiate.lazyOuter.filtered.param", len(filteredOuter) == 1 && filteredOuter[0] == filteredTType)
	emit("instantiate.lazyOuter.filtered.mapperT", filteredResult.AsObjectType().mapper.Map(filteredTType) == instObject.stringType)
	emit("instantiate.lazyOuter.filtered.mapperU", filteredResult.AsObjectType().mapper.Map(filteredUType) == filteredUType)

	unfilteredTDecl := objFactory.NewTypeParameterDeclaration(nil, objFactory.NewIdentifier("T"), nil, nil, nil)
	unfilteredTSymbol := instObject.newSymbol(ast.SymbolFlagsTypeParameter, "T")
	unfilteredTDecl.AsTypeParameterDeclaration().Symbol = unfilteredTSymbol
	unfilteredTSymbol.SetDeclarations([]*ast.Node{unfilteredTDecl})
	unfilteredTType := instObject.getDeclaredTypeOfTypeParameter(unfilteredTSymbol)
	unfilteredUDecl := objFactory.NewTypeParameterDeclaration(nil, objFactory.NewIdentifier("U"), nil, nil, nil)
	unfilteredUSymbol := instObject.newSymbol(ast.SymbolFlagsTypeParameter, "U")
	unfilteredUDecl.AsTypeParameterDeclaration().Symbol = unfilteredUSymbol
	unfilteredUSymbol.SetDeclarations([]*ast.Node{unfilteredUDecl})
	unfilteredUType := instObject.getDeclaredTypeOfTypeParameter(unfilteredUSymbol)
	unfilteredTypeNode := objFactory.NewTypeReferenceNode(objFactory.NewIdentifier("T"), nil)
	instObject.symbolNodeLinks.Get(unfilteredTypeNode).resolvedSymbol = unfilteredTSymbol
	unfilteredLiteralNode := objFactory.NewTypeLiteralNode(objFactory.NewNodeList([]*ast.Node{unfilteredTypeNode}))
	unfilteredLiteralSymbol := instObject.newSymbol(ast.SymbolFlagsTypeLiteral, "unfilteredLiteral")
	unfilteredLiteralSymbol.SetDeclarations([]*ast.Node{unfilteredLiteralNode})
	unfilteredLiteralNode.AsTypeLiteralNode().Symbol = unfilteredLiteralSymbol
	unfilteredAliasDecl := objFactory.NewTypeAliasDeclaration(nil, objFactory.NewIdentifier("UnfilteredAlias"), objFactory.NewNodeList([]*ast.Node{unfilteredTDecl, unfilteredUDecl}), unfilteredLiteralNode)
	unfilteredLiteralNode.Parent = unfilteredAliasDecl
	unfilteredTDecl.Parent = unfilteredAliasDecl
	unfilteredUDecl.Parent = unfilteredAliasDecl
	unfilteredLiteralObject := instObject.newObjectType(ObjectFlagsAnonymous, unfilteredLiteralSymbol)
	unfilteredAliasSymbol := instObject.newSymbol(ast.SymbolFlagsTypeAlias, "UnfilteredAlias")
	unfilteredLiteralObject.alias = &TypeAlias{symbol: unfilteredAliasSymbol, typeArguments: []*Type{unfilteredTType, unfilteredUType}}
	unfilteredResult := instObject.instantiateType(unfilteredLiteralObject, newTypeMapper([]*Type{unfilteredTType, unfilteredUType}, []*Type{instObject.stringType, instObject.numberType}))
	unfilteredOuter := instObject.typeNodeLinks.Get(unfilteredLiteralNode).getOuterTypeParameters()
	emit("instantiate.lazyOuter.unfiltered.links", unfilteredOuter != nil && len(unfilteredOuter) == 2)
	emit("instantiate.lazyOuter.unfiltered.first", len(unfilteredOuter) == 2 && unfilteredOuter[0] == unfilteredTType)
	emit("instantiate.lazyOuter.unfiltered.second", len(unfilteredOuter) == 2 && unfilteredOuter[1] == unfilteredUType)
	emit("instantiate.lazyOuter.unfiltered.mapperT", unfilteredResult.AsObjectType().mapper.Map(unfilteredTType) == instObject.stringType)
	emit("instantiate.lazyOuter.unfiltered.mapperU", unfilteredResult.AsObjectType().mapper.Map(unfilteredUType) == instObject.numberType)
	emit("instantiate.lazyOuter.unfiltered.aliasArgs", unfilteredResult.Alias() != nil && len(unfilteredResult.Alias().TypeArguments()) == 2 && unfilteredResult.Alias().TypeArguments()[0] == instObject.stringType && unfilteredResult.Alias().TypeArguments()[1] == instObject.numberType)

	deferredOuterParamDecl := objFactory.NewTypeParameterDeclaration(nil, objFactory.NewIdentifier("T"), nil, nil, nil)
	deferredOuterParamSymbol := instObject.newSymbol(ast.SymbolFlagsTypeParameter, "T")
	deferredOuterParamDecl.AsTypeParameterDeclaration().Symbol = deferredOuterParamSymbol
	deferredOuterParamSymbol.SetDeclarations([]*ast.Node{deferredOuterParamDecl})
	deferredOuterParamType := instObject.getDeclaredTypeOfTypeParameter(deferredOuterParamSymbol)
	deferredOuterRefNode := objFactory.NewTypeReferenceNode(objFactory.NewIdentifier("T"), nil)
	instObject.symbolNodeLinks.Get(deferredOuterRefNode).resolvedSymbol = deferredOuterParamSymbol
	deferredOuterAliasDecl := objFactory.NewTypeAliasDeclaration(nil, objFactory.NewIdentifier("DeferredAlias"), objFactory.NewNodeList([]*ast.Node{deferredOuterParamDecl}), deferredOuterRefNode)
	deferredOuterRefNode.Parent = deferredOuterAliasDecl
	deferredOuterParamDecl.Parent = deferredOuterAliasDecl
	deferredOuterTarget := instObject.newObjectType(ObjectFlagsInterface, nil)
	instObject.typeNodeLinks.Get(deferredOuterRefNode).resolvedType = deferredOuterTarget
	deferredOuterInput := instObject.createDeferredTypeReference(deferredOuterTarget, deferredOuterRefNode, nil, nil)
	deferredOuterResult := instObject.instantiateType(deferredOuterInput, newSimpleTypeMapper(deferredOuterParamType, instObject.stringType))
	deferredOuterParameters := instObject.typeNodeLinks.Get(deferredOuterRefNode).getOuterTypeParameters()
	emit("instantiate.lazyOuter.reference.distinct", deferredOuterResult != deferredOuterInput)
	emit("instantiate.lazyOuter.reference.links", deferredOuterParameters != nil && len(deferredOuterParameters) == 1)
	emit("instantiate.lazyOuter.reference.param", len(deferredOuterParameters) == 1 && deferredOuterParameters[0] == deferredOuterParamType)
	emit("instantiate.lazyOuter.reference.target", deferredOuterResult.Target() == deferredOuterTarget)
	emit("instantiate.lazyOuter.reference.mapped", deferredOuterResult.AsObjectType().mapper.Map(deferredOuterParamType) == instObject.stringType)
	emit("instantiate.lazyOuter.reference.cacheCount", len(deferredOuterTarget.AsObjectType().instantiations))

	expressionOuterParamDecl := objFactory.NewTypeParameterDeclaration(nil, objFactory.NewIdentifier("T"), nil, nil, nil)
	expressionOuterParamSymbol := instObject.newSymbol(ast.SymbolFlagsTypeParameter, "T")
	expressionOuterParamDecl.AsTypeParameterDeclaration().Symbol = expressionOuterParamSymbol
	expressionOuterParamSymbol.SetDeclarations([]*ast.Node{expressionOuterParamDecl})
	expressionOuterParamType := instObject.getDeclaredTypeOfTypeParameter(expressionOuterParamSymbol)
	expressionOuterRefNode := objFactory.NewTypeReferenceNode(objFactory.NewIdentifier("T"), nil)
	instObject.symbolNodeLinks.Get(expressionOuterRefNode).resolvedSymbol = expressionOuterParamSymbol
	expressionOuterAliasDecl := objFactory.NewTypeAliasDeclaration(nil, objFactory.NewIdentifier("ExpressionAlias"), objFactory.NewNodeList([]*ast.Node{expressionOuterParamDecl}), expressionOuterRefNode)
	expressionOuterRefNode.Parent = expressionOuterAliasDecl
	expressionOuterParamDecl.Parent = expressionOuterAliasDecl
	expressionOuterSymbol := instObject.newSymbol(ast.SymbolFlagsObjectLiteral, "expressionOuter")
	expressionOuterSymbol.SetDeclarations([]*ast.Node{expressionOuterRefNode})
	expressionOuterObject := instObject.newObjectType(ObjectFlagsAnonymous|ObjectFlagsInstantiationExpressionType, expressionOuterSymbol)
	expressionOuterObject.AsInstantiationExpressionType().node = expressionOuterRefNode
	expressionOuterResult := instObject.instantiateType(expressionOuterObject, newSimpleTypeMapper(expressionOuterParamType, instObject.stringType))
	expressionOuterParameters := instObject.typeNodeLinks.Get(expressionOuterRefNode).getOuterTypeParameters()
	emit("instantiate.lazyOuter.expression.distinct", expressionOuterResult != expressionOuterObject)
	emit("instantiate.lazyOuter.expression.links", expressionOuterParameters != nil && len(expressionOuterParameters) == 1)
	emit("instantiate.lazyOuter.expression.param", len(expressionOuterParameters) == 1 && expressionOuterParameters[0] == expressionOuterParamType)
	emit("instantiate.lazyOuter.expression.node", expressionOuterResult.AsInstantiationExpressionType().node == expressionOuterRefNode)
	emit("instantiate.lazyOuter.expression.mapped", expressionOuterResult.AsObjectType().mapper.Map(expressionOuterParamType) == instObject.stringType)

	mappedOuterDecl := objFactory.NewTypeParameterDeclaration(nil, objFactory.NewIdentifier("Outer"), nil, nil, nil)
	mappedOuterSymbol := instObject.newSymbol(ast.SymbolFlagsTypeParameter, "Outer")
	mappedOuterDecl.AsTypeParameterDeclaration().Symbol = mappedOuterSymbol
	mappedOuterSymbol.SetDeclarations([]*ast.Node{mappedOuterDecl})
	mappedOuterType := instObject.getDeclaredTypeOfTypeParameter(mappedOuterSymbol)
	mappedInnerDecl := objFactory.NewTypeParameterDeclaration(nil, objFactory.NewIdentifier("P"), nil, nil, nil)
	mappedInnerSymbol := instObject.newSymbol(ast.SymbolFlagsTypeParameter, "P")
	mappedInnerDecl.AsTypeParameterDeclaration().Symbol = mappedInnerSymbol
	mappedInnerSymbol.SetDeclarations([]*ast.Node{mappedInnerDecl})
	mappedInnerType := instObject.getDeclaredTypeOfTypeParameter(mappedInnerSymbol)
	mappedInnerLiteralNode := objFactory.NewTypeLiteralNode(nil)
	mappedInnerLiteralSymbol := instObject.newSymbol(ast.SymbolFlagsTypeLiteral, "mappedInnerLiteral")
	mappedInnerLiteralSymbol.SetDeclarations([]*ast.Node{mappedInnerLiteralNode})
	mappedInnerLiteralNode.AsTypeLiteralNode().Symbol = mappedInnerLiteralSymbol
	mappedParentNode := objFactory.NewMappedTypeNode(nil, mappedInnerDecl, nil, nil, mappedInnerLiteralNode, nil)
	mappedInnerLiteralNode.Parent = mappedParentNode
	mappedInnerDecl.Parent = mappedParentNode
	mappedOuterAliasDecl := objFactory.NewTypeAliasDeclaration(nil, objFactory.NewIdentifier("MappedOuterAlias"), objFactory.NewNodeList([]*ast.Node{mappedOuterDecl}), mappedParentNode)
	mappedParentNode.Parent = mappedOuterAliasDecl
	mappedOuterDecl.Parent = mappedOuterAliasDecl
	mappedInnerLiteralObject := instObject.newObjectType(ObjectFlagsAnonymous, mappedInnerLiteralSymbol)
	mappedInnerLiteralObject.alias = &TypeAlias{symbol: instObject.newSymbol(ast.SymbolFlagsTypeAlias, "MappedInnerAlias"), typeArguments: []*Type{mappedOuterType, mappedInnerType}}
	mappedInnerResult := instObject.instantiateType(mappedInnerLiteralObject, newTypeMapper([]*Type{mappedOuterType, mappedInnerType}, []*Type{instObject.stringType, instObject.numberType}))
	mappedInnerOuter := instObject.typeNodeLinks.Get(mappedInnerLiteralNode).getOuterTypeParameters()
	emit("instantiate.lazyOuter.mapped.links", mappedInnerOuter != nil && len(mappedInnerOuter) == 2)
	emit("instantiate.lazyOuter.mapped.outer", len(mappedInnerOuter) == 2 && mappedInnerOuter[0] == mappedOuterType)
	emit("instantiate.lazyOuter.mapped.inner", len(mappedInnerOuter) == 2 && mappedInnerOuter[1] == mappedInnerType)
	emit("instantiate.lazyOuter.mapped.mapperOuter", mappedInnerResult.AsObjectType().mapper.Map(mappedOuterType) == instObject.stringType)
	emit("instantiate.lazyOuter.mapped.mapperInner", mappedInnerResult.AsObjectType().mapper.Map(mappedInnerType) == instObject.numberType)

	conditionalOuterDecl := objFactory.NewTypeParameterDeclaration(nil, objFactory.NewIdentifier("Outer"), nil, nil, nil)
	conditionalOuterSymbol := instObject.newSymbol(ast.SymbolFlagsTypeParameter, "Outer")
	conditionalOuterDecl.AsTypeParameterDeclaration().Symbol = conditionalOuterSymbol
	conditionalOuterSymbol.SetDeclarations([]*ast.Node{conditionalOuterDecl})
	conditionalOuterType := instObject.getDeclaredTypeOfTypeParameter(conditionalOuterSymbol)
	conditionalInferSymbol := instObject.newSymbol(ast.SymbolFlagsTypeParameter, "Infer")
	conditionalInferType := instObject.getDeclaredTypeOfTypeParameter(conditionalInferSymbol)
	conditionalParent := objFactory.NewConditionalTypeNode(objFactory.NewIdentifier("check"), nil, nil, nil)
	conditionalParentNode := conditionalParent.AsConditionalTypeNode()
	conditionalParentNode.Locals = ast.NewSymbolTable()
	conditionalParentNode.Locals.Set("Infer", conditionalInferSymbol)
	conditionalInnerLiteralNode := objFactory.NewTypeLiteralNode(nil)
	conditionalInnerLiteralSymbol := instObject.newSymbol(ast.SymbolFlagsTypeLiteral, "conditionalInnerLiteral")
	conditionalInnerLiteralSymbol.SetDeclarations([]*ast.Node{conditionalInnerLiteralNode})
	conditionalInnerLiteralNode.AsTypeLiteralNode().Symbol = conditionalInnerLiteralSymbol
	conditionalInnerLiteralNode.Parent = conditionalParent
	conditionalOuterAliasDecl := objFactory.NewTypeAliasDeclaration(nil, objFactory.NewIdentifier("ConditionalOuterAlias"), objFactory.NewNodeList([]*ast.Node{conditionalOuterDecl}), conditionalParent)
	conditionalParent.Parent = conditionalOuterAliasDecl
	conditionalOuterDecl.Parent = conditionalOuterAliasDecl
	conditionalInnerLiteralObject := instObject.newObjectType(ObjectFlagsAnonymous, conditionalInnerLiteralSymbol)
	conditionalInnerLiteralObject.alias = &TypeAlias{symbol: instObject.newSymbol(ast.SymbolFlagsTypeAlias, "ConditionalInnerAlias"), typeArguments: []*Type{conditionalOuterType, conditionalInferType}}
	conditionalInnerResult := instObject.instantiateType(conditionalInnerLiteralObject, newTypeMapper([]*Type{conditionalOuterType, conditionalInferType}, []*Type{instObject.stringType, instObject.numberType}))
	conditionalInnerOuter := instObject.typeNodeLinks.Get(conditionalInnerLiteralNode).getOuterTypeParameters()
	emit("instantiate.lazyOuter.conditional.links", conditionalInnerOuter != nil && len(conditionalInnerOuter) == 2)
	emit("instantiate.lazyOuter.conditional.outer", len(conditionalInnerOuter) == 2 && conditionalInnerOuter[0] == conditionalOuterType)
	emit("instantiate.lazyOuter.conditional.infer", len(conditionalInnerOuter) == 2 && conditionalInnerOuter[1] == conditionalInferType)
	emit("instantiate.lazyOuter.conditional.mapperOuter", conditionalInnerResult.AsObjectType().mapper.Map(conditionalOuterType) == instObject.stringType)
	emit("instantiate.lazyOuter.conditional.mapperInfer", conditionalInnerResult.AsObjectType().mapper.Map(conditionalInferType) == instObject.numberType)

	thisOwnDecl := objFactory.NewTypeParameterDeclaration(nil, objFactory.NewIdentifier("T"), nil, nil, nil)
	thisOwnSymbol := instObject.newSymbol(ast.SymbolFlagsTypeParameter, "T")
	thisOwnDecl.AsTypeParameterDeclaration().Symbol = thisOwnSymbol
	thisOwnSymbol.SetDeclarations([]*ast.Node{thisOwnDecl})
	thisOwnType := instObject.getDeclaredTypeOfTypeParameter(thisOwnSymbol)
	thisInterfaceNode := objFactory.NewInterfaceDeclaration(nil, objFactory.NewIdentifier("Container"), objFactory.NewNodeList([]*ast.Node{thisOwnDecl}), nil, nil)
	thisInterfaceSymbol := instObject.newSymbol(ast.SymbolFlagsInterface, "Container")
	thisInterfaceNode.AsInterfaceDeclaration().Symbol = thisInterfaceSymbol
	thisInterfaceSymbol.SetDeclarations([]*ast.Node{thisInterfaceNode})
	thisOwnDecl.Parent = thisInterfaceNode
	thisLiteralNode := objFactory.NewTypeLiteralNode(nil)
	thisLiteralSymbol := instObject.newSymbol(ast.SymbolFlagsTypeLiteral, "thisLiteral")
	thisLiteralSymbol.SetDeclarations([]*ast.Node{thisLiteralNode})
	thisLiteralNode.AsTypeLiteralNode().Symbol = thisLiteralSymbol
	thisLiteralNode.Parent = thisInterfaceNode
	thisLiteralObject := instObject.newObjectType(ObjectFlagsAnonymous, thisLiteralSymbol)
	thisLiteralObject.alias = &TypeAlias{symbol: instObject.newSymbol(ast.SymbolFlagsTypeAlias, "ThisAlias"), typeArguments: []*Type{thisOwnType}}
	thisResult := instObject.instantiateType(thisLiteralObject, newTypeMapper([]*Type{thisOwnType}, []*Type{instObject.stringType}))
	_ = thisResult
	thisOuter := instObject.typeNodeLinks.Get(thisLiteralNode).getOuterTypeParameters()
	var discoveredThisType *Type
	if len(thisOuter) == 2 {
		discoveredThisType = thisOuter[1]
	}
	emit("instantiate.lazyOuter.this.links", thisOuter != nil && len(thisOuter) == 2)
	emit("instantiate.lazyOuter.this.own", len(thisOuter) == 2 && thisOuter[0] == thisOwnType)
	emit("instantiate.lazyOuter.this.flag", discoveredThisType != nil && discoveredThisType.AsTypeParameter().isThisType)
	emit("instantiate.lazyOuter.this.symbol", discoveredThisType != nil && discoveredThisType.Symbol() == thisInterfaceSymbol)
	if discoveredThisType != nil {
		thisMappedResult := instObject.instantiateType(thisLiteralObject, newTypeMapper([]*Type{thisOwnType, discoveredThisType}, []*Type{instObject.numberType, instObject.booleanType}))
		emit("instantiate.lazyOuter.this.mapped", thisMappedResult.AsObjectType().mapper.Map(discoveredThisType) == instObject.booleanType)
	} else {
		emit("instantiate.lazyOuter.this.mapped", false)
	}

	workerMappedSymbol := instObject.newSymbol(ast.SymbolFlagsTypeLiteral, "workerMapped")
	workerMappedSymbol.SetDeclarations([]*ast.Node{mappedTypeDeclaration.AsNode()})
	workerMappedSource := instObject.newObjectType(ObjectFlagsMapped, workerMappedSymbol)
	workerMappedSource.AsMappedType().declaration = mappedTypeDeclaration
	workerMappedSource.AsMappedType().typeParameter = mappedOriginalParameter
	instObject.typeNodeLinks.Get(mappedTypeDeclaration.AsNode()).setOuterTypeParameters(instObject, []*Type{objTpA})
	workerMappedResult := instObject.instantiateType(workerMappedSource, objMapperAString)
	emit("instantiate.workerMapped.distinct", workerMappedResult != workerMappedSource)
	emit("instantiate.workerMapped.objectFlags", uint32(workerMappedResult.objectFlags))
	emit("instantiate.workerMapped.target", workerMappedResult.Target() == workerMappedSource)
	emit("instantiate.workerMapped.mapperA", workerMappedResult.AsObjectType().mapper.Map(objTpA) == instObject.stringType)
	emit("instantiate.workerMapped.freshTarget", workerMappedResult.AsMappedType().typeParameter.AsTypeParameter().target == mappedOriginalParameter)
	emit("instantiate.workerMapped.repeat", instObject.instantiateType(workerMappedSource, objMapperAString) == workerMappedResult)

	return lines
}

func initializeTupleOracle(c *Checker) {
	initializePrimitiveOracle(c)
	c.compareSymbols = c.compareSymbolsWorker
	c.subtypeRelation = &Relation{}
	c.strictSubtypeRelation = &Relation{}
	c.assignableRelation = &Relation{}
	c.comparableRelation = &Relation{}
	c.identityRelation = &Relation{}
	c.enumRelation = make(map[EnumRelationKey]RelationComparisonResult)
	c.tupleTypes = make(map[CacheHashKey]*Type)
	c.emptyGenericType = c.newObjectType(ObjectFlagsAnonymous, nil)
	c.emptyObjectType = c.newObjectType(ObjectFlagsAnonymous, nil)
	c.globalArrayType = c.newObjectType(ObjectFlagsInterface, nil)
	initializeArrayTargetOracle(c, c.globalArrayType)
	c.globalReadonlyArrayType = c.newObjectType(ObjectFlagsInterface, nil)
	initializeArrayTargetOracle(c, c.globalReadonlyArrayType)
	c.anyArrayType = c.createTypeFromGenericGlobalType(c.globalArrayType, []*Type{c.anyType})
	c.anyReadonlyArrayType = c.createTypeFromGenericGlobalType(c.globalReadonlyArrayType, []*Type{c.anyType})
}

func initializeArrayTargetOracle(c *Checker, target *Type) {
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

func oracleTupleMemberKeys(table ast.SymbolTable) string {
	var keys []string
	for key := range table.Keys() {
		keys = append(keys, key)
	}
	return strings.Join(keys, ",")
}

func parseDeferredOracleSource() *ast.SourceFile {
	return parser.ParseSourceFile(
		ast.SourceFileParseOptions{
			FileName: "/oracle/deferred.ts",
			PathKey:  "/oracle/deferred.ts",
		},
		"type Dummy = number;",
		core.ScriptKindTS,
	)
}

func runDeferredTypeArgumentsOracle() []string {
	var lines []string
	emit := func(key string, value any) {
		lines = append(lines, fmt.Sprintf("%s\t%v", key, value))
	}
	sameSlice := func(left, right []*Type) bool {
		return len(left) == len(right) && (len(left) == 0 || &left[0] == &right[0])
	}

	f := ast.NewNodeFactory(ast.NodeFactoryHooks{})
	oracleFile := parseDeferredOracleSource()
	oracleHost := f.NewEmptyStatement()
	oracleHost.Parent = oracleFile.AsNode()

	bareChecker := &Checker{}
	bareTargetType := bareChecker.newObjectType(ObjectFlagsInterface, nil)
	bareReference := bareChecker.newObjectType(ObjectFlagsReference, nil)
	bareData := bareReference.AsTypeReference()
	bareData.target = bareTargetType
	emit("deferred.bare.argsNil", bareChecker.getTypeArguments(bareReference) == nil)
	emit("deferred.bare.cacheNil", bareData.resolvedTypeArguments == nil)

	c := &Checker{strictNullChecks: true, exactOptionalPropertyTypes: false}
	initializePrimitiveOracle(c)
	c.tupleTypes = make(map[CacheHashKey]*Type)
	c.templateLiteralTypes = make(map[CacheHashKey]*Type)
	c.uniqueESSymbolTypes = make(map[*ast.Symbol]*Type)
	c.indexedAccessTypes = make(map[CacheHashKey]*Type)
	c.propertiesTypes = make(map[PropertiesTypesKey]*Type)
	c.cachedSignatures = make(map[CachedSignatureKey]*Signature)
	c.emptyTypeLiteralType = c.newAnonymousType(
		c.newSymbol(ast.SymbolFlagsTypeLiteral, ast.InternalSymbolNameType),
		nil,
		nil,
		nil,
		nil,
	)
	c.stringOrNumberType = c.getUnionType([]*Type{c.stringType, c.numberType})
	c.stringNumberSymbolType = c.getUnionType([]*Type{c.stringType, c.numberType, c.esSymbolType})
	c.noConstraintType = c.newAnonymousType(nil, nil, nil, nil, nil)

	outerTargetType := c.newObjectType(ObjectFlagsInterface, nil)
	outerTarget := outerTargetType.AsInterfaceType()
	outerParam := c.newTypeParameter(ast.NewSymbol())
	localParam := c.newTypeParameter(ast.NewSymbol())
	defaultParam := c.newTypeParameter(ast.NewSymbol())
	defaultParam.AsTypeParameter().resolvedDefaultType = c.numberType
	outerThis := c.newTypeParameter(nil)
	outerTarget.allTypeParameters = []*Type{outerParam, localParam, defaultParam, outerThis}
	outerTarget.outerTypeParameterCount = 1
	outerTarget.thisType = outerThis
	outerArgument := f.NewKeywordTypeNode(ast.KindStringKeyword)
	outerNode := f.NewTypeReferenceNode(
		f.NewIdentifier("OuterBox"),
		f.NewNodeList([]*ast.Node{outerArgument}),
	)
	outerNode.Parent = oracleHost
	outerArgument.Parent = outerNode
	outerReference := c.createDeferredTypeReference(outerTargetType, outerNode, nil, nil)
	outerArguments := c.getTypeArguments(outerReference)
	emit("deferred.outer.length", len(outerArguments))
	emit("deferred.outer.arg0", len(outerArguments) > 0 && outerArguments[0] == outerParam)
	emit("deferred.outer.arg1", len(outerArguments) > 1 && outerArguments[1] == c.stringType)
	emit("deferred.outer.arg2Default", len(outerArguments) > 2 && outerArguments[2] == c.numberType)
	emit("deferred.outer.cached", sameSlice(outerArguments, outerReference.AsTypeReference().resolvedTypeArguments))
	emit("deferred.outer.repeat", sameSlice(outerArguments, c.getTypeArguments(outerReference)))

	mappedTargetType := c.newObjectType(ObjectFlagsInterface, ast.NewSymbol())
	mappedTarget := mappedTargetType.AsInterfaceType()
	mappedParameter := c.newTypeParameter(ast.NewSymbol())
	mappedThis := c.newTypeParameter(nil)
	mappedTarget.allTypeParameters = []*Type{mappedParameter, mappedThis}
	mappedTarget.thisType = mappedThis
	mappedArgument := f.NewTypeReferenceNode(f.NewIdentifier("T"), nil)
	c.typeNodeLinks.Get(mappedArgument).resolvedType = mappedParameter
	mappedNode := f.NewTypeReferenceNode(
		f.NewIdentifier("MappedBox"),
		f.NewNodeList([]*ast.Node{mappedArgument}),
	)
	mappedNode.Parent = oracleHost
	mappedArgument.Parent = mappedNode
	mapper := newSimpleTypeMapper(mappedParameter, c.numberType)
	mappedReference := c.createDeferredTypeReference(mappedTargetType, mappedNode, mapper, nil)
	mappedArguments := c.getTypeArguments(mappedReference)
	emit("deferred.mapper.length", len(mappedArguments))
	emit("deferred.mapper.mapped", len(mappedArguments) > 0 && mappedArguments[0] == c.numberType)
	emit("deferred.mapper.notRaw", len(mappedArguments) > 0 && mappedArguments[0] != mappedParameter)
	emit("deferred.mapper.cached", sameSlice(mappedArguments, mappedReference.AsTypeReference().resolvedTypeArguments))
	emit("deferred.mapper.repeat", sameSlice(mappedArguments, c.getTypeArguments(mappedReference)))

	arrayTargetType := c.newObjectType(ObjectFlagsInterface, nil)
	arrayTarget := arrayTargetType.AsInterfaceType()
	arrayParameter := c.newTypeParameter(ast.NewSymbol())
	arrayThis := c.newTypeParameter(nil)
	arrayTarget.allTypeParameters = []*Type{arrayParameter, arrayThis}
	arrayTarget.thisType = arrayThis
	arrayElement := f.NewKeywordTypeNode(ast.KindNumberKeyword)
	arrayNode := f.NewArrayTypeNode(arrayElement)
	arrayNode.Parent = oracleHost
	arrayElement.Parent = arrayNode
	arrayReference := c.createDeferredTypeReference(arrayTargetType, arrayNode, nil, nil)
	arrayArguments := c.getTypeArguments(arrayReference)
	emit("deferred.array.length", len(arrayArguments))
	emit("deferred.array.element", len(arrayArguments) > 0 && arrayArguments[0] == c.numberType)
	emit("deferred.array.cached", sameSlice(arrayArguments, arrayReference.AsTypeReference().resolvedTypeArguments))

	tupleTargetType := c.newObjectType(ObjectFlagsInterface, nil)
	tupleTarget := tupleTargetType.AsInterfaceType()
	tupleParameter0 := c.newTypeParameter(ast.NewSymbol())
	tupleParameter1 := c.newTypeParameter(ast.NewSymbol())
	tupleThis := c.newTypeParameter(nil)
	tupleTarget.allTypeParameters = []*Type{tupleParameter0, tupleParameter1, tupleThis}
	tupleTarget.thisType = tupleThis
	tupleElement0 := f.NewKeywordTypeNode(ast.KindStringKeyword)
	tupleElement1 := f.NewKeywordTypeNode(ast.KindBooleanKeyword)
	tupleNode := f.NewTupleTypeNode(f.NewNodeList([]*ast.Node{tupleElement0, tupleElement1}))
	tupleNode.Parent = oracleHost
	tupleElement0.Parent = tupleNode
	tupleElement1.Parent = tupleNode
	tupleReference := c.createDeferredTypeReference(tupleTargetType, tupleNode, nil, nil)
	tupleArguments := c.getTypeArguments(tupleReference)
	emit("deferred.tuple.length", len(tupleArguments))
	emit("deferred.tuple.arg0", len(tupleArguments) > 0 && tupleArguments[0] == c.stringType)
	emit("deferred.tuple.arg1", len(tupleArguments) > 1 && tupleArguments[1] == c.booleanType)
	emit("deferred.tuple.cached", sameSlice(tupleArguments, tupleReference.AsTypeReference().resolvedTypeArguments))

	relationTargetType := c.newObjectType(ObjectFlagsInterface, nil)
	relationTarget := relationTargetType.AsInterfaceType()
	relationParameter := c.newTypeParameter(ast.NewSymbol())
	relationThis := c.newTypeParameter(nil)
	relationTarget.allTypeParameters = []*Type{relationParameter, relationThis}
	relationTarget.thisType = relationThis
	relationArgument := f.NewKeywordTypeNode(ast.KindStringKeyword)
	relationNode := f.NewTypeReferenceNode(
		f.NewIdentifier("RelationBox"),
		f.NewNodeList([]*ast.Node{relationArgument}),
	)
	relationNode.Parent = oracleHost
	relationArgument.Parent = relationNode
	relationReference := c.createDeferredTypeReference(relationTargetType, relationNode, nil, nil)
	relationArguments := c.getTypeArguments(relationReference)
	emit("deferred.relation.length", len(relationArguments))
	emit("deferred.relation.arg0", len(relationArguments) > 0 && relationArguments[0] == c.stringType)
	emit("deferred.relation.shared", sameSlice(relationArguments, c.getTypeArguments(relationReference)))

	cycleSymbol := ast.NewSymbol()
	cycleSymbol.SetName("CycleBox")
	cycleSymbol.SetFlags(ast.SymbolFlagsInterface)
	cycleTargetType := c.newObjectType(ObjectFlagsInterface, cycleSymbol)
	cycleTarget := cycleTargetType.AsInterfaceType()
	cycleParameter := c.newTypeParameter(ast.NewSymbol())
	cycleThis := c.newTypeParameter(nil)
	cycleTarget.allTypeParameters = []*Type{cycleParameter, cycleThis}
	cycleTarget.thisType = cycleThis
	cycleTarget.baseTypesResolved = true
	cycleTarget.declaredMembersResolved = true
	cycleTarget.declaredMembers = ast.NewSymbolTable()
	cycleOperand := f.NewTypeReferenceNode(f.NewIdentifier("CycleRef"), nil)
	cycleKeyOf := f.NewTypeOperatorNode(ast.KindKeyOfKeyword, cycleOperand)
	cycleNode := f.NewTupleTypeNode(f.NewNodeList([]*ast.Node{cycleKeyOf}))
	cycleNode.Parent = oracleHost
	cycleKeyOf.Parent = cycleNode
	cycleOperand.Parent = cycleKeyOf
	cycleReference := c.createDeferredTypeReference(cycleTargetType, cycleNode, nil, nil)
	c.typeNodeLinks.Get(cycleOperand).resolvedType = cycleReference
	cycleArguments := c.getTypeArguments(cycleReference)
	cycleDiagnostics := c.diagnostics.GetDiagnostics()
	emit("deferred.cycle.length", len(cycleArguments))
	emit("deferred.cycle.errorArgument", len(cycleArguments) > 0 && cycleArguments[0] == c.errorType)
	emit("deferred.cycle.cached", sameSlice(cycleArguments, cycleReference.AsTypeReference().resolvedTypeArguments))
	emit("deferred.cycle.diagnostics", len(cycleDiagnostics))
	cycleCode := int32(0)
	cycleArgText := ""
	if len(cycleDiagnostics) > 0 {
		cycleCode = cycleDiagnostics[0].Code()
		if args := cycleDiagnostics[0].MessageArgs(); len(args) > 0 {
			cycleArgText = args[0]
		}
	}
	emit("deferred.cycle.code", cycleCode)
	emit("deferred.cycle.argText", cycleArgText)
	repeatedCycleArguments := c.getTypeArguments(cycleReference)
	emit("deferred.cycle.repeat", sameSlice(cycleArguments, repeatedCycleArguments))
	emit("deferred.cycle.repeatDiagnostics", len(c.diagnostics.GetDiagnostics()))
	relationCycleArguments := c.getTypeArguments(cycleReference)
	emit("deferred.cycle.relation", sameSlice(cycleArguments, relationCycleArguments) &&
		len(c.diagnostics.GetDiagnostics()) == len(cycleDiagnostics))

	return lines
}
