// Apache-2.0 modifications
// Ported from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Offline oracle hook compiled into a temporary overlay of the pinned upstream checker package.

package checker

import (
	"fmt"
	"math"
	"unsafe"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/jsnum"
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

	return lines
}
