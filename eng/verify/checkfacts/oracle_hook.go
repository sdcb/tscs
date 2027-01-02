// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go,
// types.go, utilities.go, mapper.go, and relater.go.
// Apache-2.0 modifications: offline oracle hook compiled into a temporary
// overlay of the pinned Go checker package to exercise getTypeFacts on real
// object types and compare every observation with the C# port.

package checker

import (
	"fmt"
	"strconv"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/jsnum"
)

func initializeFactsPrimitiveOracle(c *Checker) {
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

func newFactsOracleChecker(strictNullChecks bool) *Checker {
	c := &Checker{
		strictNullChecks:           strictNullChecks,
		exactOptionalPropertyTypes: false,
	}
	initializeFactsPrimitiveOracle(c)
	c.initializeClosures()
	c.compareSymbols = c.compareSymbolsWorker
	c.subtypeRelation = &Relation{}
	c.strictSubtypeRelation = &Relation{}
	c.assignableRelation = &Relation{}
	c.comparableRelation = &Relation{}
	c.identityRelation = &Relation{}
	c.enumRelation = make(map[EnumRelationKey]RelationComparisonResult)
	c.cachedTypes = make(map[CachedTypeKey]*Type)
	c.memberLayoutCache = make(map[CacheHashKey]*MemberLayout)

	empty := c.newObjectType(ObjectFlagsAnonymous, nil)
	c.setStructuredTypeMembers(empty, nil, nil, nil, nil)
	c.emptyObjectType = empty

	c.globalObjectType = factsNewResolvedObject(c,
		factsMakeProperty(c, "toString", c.stringType, ast.SymbolFlagsProperty, ast.CheckFlagsNone))
	c.globalFunctionType = factsNewResolvedObject(c,
		factsMakeProperty(c, "apply", c.stringType, ast.SymbolFlagsProperty, ast.CheckFlagsNone))
	c.globalCallableFunctionType = factsNewResolvedObject(c,
		factsMakeProperty(c, "call", c.stringType, ast.SymbolFlagsProperty, ast.CheckFlagsNone))
	c.globalNewableFunctionType = factsNewResolvedObject(c,
		factsMakeProperty(c, "construct", c.stringType, ast.SymbolFlagsProperty, ast.CheckFlagsNone))
	c.globalStringType = factsNewResolvedObject(c)
	c.globalNumberType = factsNewResolvedObject(c)
	c.globalBooleanType = factsNewResolvedObject(c)
	globalBigIntType := factsNewResolvedObject(c)
	globalESSymbolType := factsNewResolvedObject(c)
	c.getGlobalBigIntType = func() *Type { return globalBigIntType }
	c.getGlobalESSymbolType = func() *Type { return globalESSymbolType }
	c.anyBaseTypeIndexInfo = NewIndexInfo(c.unknownType, c.anyType, false, nil)
	return c
}

func factsNewResolvedObject(c *Checker, properties ...*ast.Symbol) *Type {
	t := c.newObjectType(ObjectFlagsAnonymous, nil)
	var members ast.SymbolTable
	if len(properties) != 0 {
		members = factsMakeTable(properties...)
	}
	c.setStructuredTypeMembers(t, members, nil, nil, nil)
	return t
}

func factsMakeResolvedAnonymous(
	c *Checker,
	members ast.SymbolTable,
	callSignatures []*Signature,
	constructSignatures []*Signature,
	indexInfos []*IndexInfo,
) *Type {
	t := c.newObjectType(ObjectFlagsAnonymous, nil)
	c.setStructuredTypeMembers(t, members, callSignatures, constructSignatures, indexInfos)
	return t
}

func factsMakeAnonymous(c *Checker, name string, properties ...*ast.Symbol) *Type {
	symbol := c.newSymbol(ast.SymbolFlagsTypeLiteral, name)
	factsSetMembers(symbol, factsMakeTable(properties...))
	return c.newObjectType(ObjectFlagsAnonymous, symbol)
}

func factsMakeResolvedInterface(
	c *Checker,
	name string,
	callSignatures []*Signature,
	constructSignatures []*Signature,
	indexInfos []*IndexInfo,
) *Type {
	symbol := c.newSymbol(ast.SymbolFlagsInterface, name)
	members := factsMakeTable()
	factsSetMembers(symbol, members)
	t := c.newObjectType(ObjectFlagsInterface, symbol)
	data := t.AsInterfaceType()
	data.baseTypesResolved = true
	data.declaredMembersResolved = true
	data.declaredMembers = members
	data.declaredCallSignatures = callSignatures
	data.declaredConstructSignatures = constructSignatures
	data.declaredIndexInfos = indexInfos
	data.instantiations = make(map[CacheHashKey]*Type)
	c.setStructuredTypeMembers(t, members, callSignatures, constructSignatures, indexInfos)
	return t
}

func factsNewSignature(c *Checker) *Signature {
	return c.newSignature(SignatureFlagsNone, nil, nil, nil, nil, c.stringType, nil, 0)
}

func factsMakeProperty(c *Checker, name string, t *Type, flags ast.SymbolFlags, checkFlags ast.CheckFlags) *ast.Symbol {
	symbol := c.newSymbolEx(flags, name, checkFlags)
	c.valueSymbolLinks.Get(symbol).resolvedType = t
	return symbol
}

func factsMakeTable(symbols ...*ast.Symbol) ast.SymbolTable {
	table := ast.NewSymbolTableWithCapacity(len(symbols))
	for _, symbol := range symbols {
		table.Set(symbol.Name(), symbol)
	}
	return table
}

func factsSetMembers(symbol *ast.Symbol, members ast.SymbolTable) {
	symbol.SetMembers(members, &ast.SymbolExtraArena{})
}

func factsIsResolved(t *Type) bool {
	return t.objectFlags&ObjectFlagsMembersResolved != 0
}

func factsEmitFacts(lines *[]string, key string, facts TypeFacts) {
	*lines = append(*lines, key+"\t"+strconv.FormatUint(uint64(facts), 10))
}

func factsEmitFlag(lines *[]string, key string, value bool) {
	if value {
		*lines = append(*lines, key+"\t1")
	} else {
		*lines = append(*lines, key+"\t0")
	}
}

func factsMust(condition bool, key string) {
	if !condition {
		panic(fmt.Sprintf("Go fixture invariant failed: %s", key))
	}
}

func factsOracleEmitSuite(lines *[]string, strictNullChecks bool) {
	prefix := "loose"
	if strictNullChecks {
		prefix = "strict"
	}
	c := newFactsOracleChecker(strictNullChecks)

	expectedObjectFacts := TypeFactsObjectFacts
	expectedEmptyObjectFacts := TypeFactsEmptyObjectFacts
	expectedFunctionFacts := TypeFactsFunctionFacts
	if strictNullChecks {
		expectedObjectFacts = TypeFactsObjectStrictFacts
		expectedEmptyObjectFacts = TypeFactsEmptyObjectStrictFacts
		expectedFunctionFacts = TypeFactsFunctionStrictFacts
	}

	factsEmitFacts(lines, prefix+".control.string", c.getTypeFacts(c.stringType, TypeFactsAll))
	factsEmitFacts(lines, prefix+".control.nonPrimitive", c.getTypeFacts(c.nonPrimitiveType, TypeFactsAll))

	empty := factsMakeAnonymous(c, "EmptyLiteral")
	factsEmitFlag(lines, prefix+".empty.before", factsIsResolved(empty))
	factsEmitFacts(lines, prefix+".empty.earlyMask", c.getTypeFacts(empty, TypeFactsIsUndefinedOrNull))
	factsEmitFlag(lines, prefix+".empty.afterEarlyMask", factsIsResolved(empty))
	factsMust(!factsIsResolved(empty), prefix+".empty.earlyMask.didNotResolve")
	emptyFull := c.getTypeFacts(empty, TypeFactsAll)
	factsEmitFacts(lines, prefix+".empty.full", emptyFull)
	factsEmitFlag(lines, prefix+".empty.afterFull", factsIsResolved(empty))
	factsMust(emptyFull == expectedEmptyObjectFacts, prefix+".empty.full.expected")
	factsMust(factsIsResolved(empty), prefix+".empty.full.resolved")
	factsEmitFlag(lines, prefix+".empty.hasFunction", c.hasTypeFacts(empty, TypeFactsTypeofEQFunction))
	factsEmitFlag(lines, prefix+".empty.hasObject", c.hasTypeFacts(empty, TypeFactsTypeofEQObject))
	factsEmitFacts(lines, prefix+".empty.maskedFunction", c.getTypeFacts(empty, TypeFactsTypeofEQFunction))

	plain := factsMakeAnonymous(
		c,
		"PlainLiteral",
		factsMakeProperty(c, "value", c.numberType, ast.SymbolFlagsProperty, ast.CheckFlagsNone),
	)
	factsEmitFlag(lines, prefix+".plain.before", factsIsResolved(plain))
	factsEmitFacts(lines, prefix+".plain.earlyMask", c.getTypeFacts(plain, TypeFactsIsUndefinedOrNull))
	factsEmitFlag(lines, prefix+".plain.afterEarlyMask", factsIsResolved(plain))
	factsMust(!factsIsResolved(plain), prefix+".plain.earlyMask.didNotResolve")
	plainFull := c.getTypeFacts(plain, TypeFactsAll)
	factsEmitFacts(lines, prefix+".plain.full", plainFull)
	factsEmitFlag(lines, prefix+".plain.afterFull", factsIsResolved(plain))
	factsMust(plainFull == expectedObjectFacts, prefix+".plain.full.expected")
	factsMust(factsIsResolved(plain), prefix+".plain.full.resolved")
	factsEmitFlag(lines, prefix+".plain.hasFunction", c.hasTypeFacts(plain, TypeFactsTypeofEQFunction))
	factsEmitFlag(lines, prefix+".plain.hasObject", c.hasTypeFacts(plain, TypeFactsTypeofEQObject))

	plainForFalsy := factsMakeAnonymous(
		c,
		"PlainFalsy",
		factsMakeProperty(c, "value", c.stringType, ast.SymbolFlagsProperty, ast.CheckFlagsNone),
	)
	factsEmitFacts(lines, prefix+".falsy.mask", c.getTypeFacts(plainForFalsy, TypeFactsFalsy))
	factsEmitFlag(lines, prefix+".falsy.resolved", factsIsResolved(plainForFalsy))
	factsMust(factsIsResolved(plainForFalsy), prefix+".falsy.resolvedInvariant")

	interfaceCall := factsNewSignature(c)
	emptyInterface := factsMakeResolvedInterface(c, "EmptyInterface", nil, nil, nil)
	callableInterface := factsMakeResolvedInterface(c, "CallableInterface", []*Signature{interfaceCall}, nil, nil)
	factsEmitFacts(lines, prefix+".interface.empty", c.getTypeFacts(emptyInterface, TypeFactsAll))
	factsEmitFacts(lines, prefix+".interface.callable", c.getTypeFacts(callableInterface, TypeFactsAll))
	factsMust(c.getTypeFacts(emptyInterface, TypeFactsAll) == expectedObjectFacts, prefix+".interface.empty.expected")
	factsMust(c.getTypeFacts(callableInterface, TypeFactsAll) == expectedFunctionFacts, prefix+".interface.callable.expected")

	indexOnly := factsMakeResolvedAnonymous(
		c,
		nil,
		nil,
		nil,
		[]*IndexInfo{NewIndexInfo(c.stringType, c.numberType, false, nil)},
	)
	factsEmitFacts(lines, prefix+".indexOnly.full", c.getTypeFacts(indexOnly, TypeFactsAll))
	factsMust(c.getTypeFacts(indexOnly, TypeFactsAll) == expectedObjectFacts, prefix+".indexOnly.expected")

	callSignature := factsNewSignature(c)
	callable := factsMakeResolvedAnonymous(c, nil, []*Signature{callSignature}, nil, nil)
	constructSignature := factsNewSignature(c)
	constructable := factsMakeResolvedAnonymous(c, nil, nil, []*Signature{constructSignature}, nil)
	bothCall := factsNewSignature(c)
	bothConstruct := factsNewSignature(c)
	bothCallable := factsMakeResolvedAnonymous(c, nil, []*Signature{bothCall}, []*Signature{bothConstruct}, nil)
	factsEmitFacts(lines, prefix+".signature.call", c.getTypeFacts(callable, TypeFactsAll))
	factsEmitFacts(lines, prefix+".signature.construct", c.getTypeFacts(constructable, TypeFactsAll))
	factsEmitFacts(lines, prefix+".signature.both", c.getTypeFacts(bothCallable, TypeFactsAll))
	factsMust(c.getTypeFacts(callable, TypeFactsAll) == expectedFunctionFacts, prefix+".signature.call.expected")
	factsMust(c.getTypeFacts(constructable, TypeFactsAll) == expectedFunctionFacts, prefix+".signature.construct.expected")
	factsMust(c.getTypeFacts(bothCallable, TypeFactsAll) == expectedFunctionFacts, prefix+".signature.both.expected")
	factsEmitFacts(lines, prefix+".signature.call.functionMask", c.getTypeFacts(callable, TypeFactsTypeofEQFunction))
	factsEmitFacts(lines, prefix+".signature.call.objectMask", c.getTypeFacts(callable, TypeFactsTypeofEQObject))
	factsEmitFlag(lines, prefix+".signature.construct.hasFunction", c.hasTypeFacts(constructable, TypeFactsTypeofEQFunction))
	factsEmitFlag(lines, prefix+".signature.construct.hasObject", c.hasTypeFacts(constructable, TypeFactsTypeofEQObject))

	evolving := c.newObjectType(ObjectFlagsEvolvingArray, nil)
	factsEmitFlag(lines, prefix+".evolving.before", factsIsResolved(evolving))
	factsEmitFacts(lines, prefix+".evolving.full", c.getTypeFacts(evolving, TypeFactsAll))
	factsEmitFlag(lines, prefix+".evolving.after", factsIsResolved(evolving))
	factsMust(!factsIsResolved(evolving), prefix+".evolving.notResolved")
	factsMust(c.getTypeFacts(evolving, TypeFactsAll) == expectedObjectFacts, prefix+".evolving.expected")
	evolvingSignature := factsNewSignature(c)
	evolvingCallable := c.newObjectType(ObjectFlagsEvolvingArray, nil)
	c.setStructuredTypeMembers(evolvingCallable, nil, []*Signature{evolvingSignature}, nil, nil)
	factsEmitFacts(lines, prefix+".evolving.callable", c.getTypeFacts(evolvingCallable, TypeFactsAll))
	factsMust(c.getTypeFacts(evolvingCallable, TypeFactsAll) == expectedObjectFacts, prefix+".evolving.callable.expected")

	anyFunctionLike := factsMakeAnonymous(c, "AnyFunctionLike")
	savedAnyFunctionType := c.anyFunctionType
	c.anyFunctionType = anyFunctionLike
	factsEmitFacts(lines, prefix+".anyFunction.full", c.getTypeFacts(anyFunctionLike, TypeFactsAll))
	factsEmitFlag(lines, prefix+".anyFunction.resolved", factsIsResolved(anyFunctionLike))
	factsMust(c.getTypeFacts(anyFunctionLike, TypeFactsAll) == expectedObjectFacts, prefix+".anyFunction.expected")
	factsMust(factsIsResolved(anyFunctionLike), prefix+".anyFunction.resolvedInvariant")
	c.anyFunctionType = savedAnyFunctionType

	bindOnly := factsMakeAnonymous(
		c,
		"BindOnly",
		factsMakeProperty(c, "bind", c.stringType, ast.SymbolFlagsProperty, ast.CheckFlagsNone),
	)
	bindAndApply := factsMakeAnonymous(
		c,
		"BindAndApply",
		factsMakeProperty(c, "bind", c.stringType, ast.SymbolFlagsProperty, ast.CheckFlagsNone),
		factsMakeProperty(c, "apply", c.stringType, ast.SymbolFlagsProperty, ast.CheckFlagsNone),
	)
	bindWrongApply := factsMakeAnonymous(
		c,
		"BindWrongApply",
		factsMakeProperty(c, "bind", c.stringType, ast.SymbolFlagsProperty, ast.CheckFlagsNone),
		factsMakeProperty(c, "apply", c.numberType, ast.SymbolFlagsProperty, ast.CheckFlagsNone),
	)
	applyOnly := factsMakeAnonymous(
		c,
		"ApplyOnly",
		factsMakeProperty(c, "apply", c.stringType, ast.SymbolFlagsProperty, ast.CheckFlagsNone),
	)
	factsEmitFacts(lines, prefix+".bind.only", c.getTypeFacts(bindOnly, TypeFactsAll))
	factsEmitFacts(lines, prefix+".bind.match", c.getTypeFacts(bindAndApply, TypeFactsAll))
	factsEmitFacts(lines, prefix+".bind.wrong", c.getTypeFacts(bindWrongApply, TypeFactsAll))
	factsEmitFacts(lines, prefix+".bind.applyOnly", c.getTypeFacts(applyOnly, TypeFactsAll))
	factsEmitFlag(lines, prefix+".bind.onlyResolved", factsIsResolved(bindOnly))
	factsEmitFlag(lines, prefix+".bind.matchResolved", factsIsResolved(bindAndApply))
	factsEmitFlag(lines, prefix+".bind.wrongResolved", factsIsResolved(bindWrongApply))
	factsMust(c.getTypeFacts(bindOnly, TypeFactsAll) == expectedObjectFacts, prefix+".bind.only.expected")
	factsMust(c.getTypeFacts(bindAndApply, TypeFactsAll) == expectedFunctionFacts, prefix+".bind.match.expected")
	factsMust(c.getTypeFacts(bindWrongApply, TypeFactsAll) == expectedObjectFacts, prefix+".bind.wrong.expected")
	factsMust(c.getTypeFacts(applyOnly, TypeFactsAll) == expectedObjectFacts, prefix+".bind.applyOnly.expected")
	factsMust(
		factsIsResolved(bindOnly) && factsIsResolved(bindAndApply) && factsIsResolved(bindWrongApply),
		prefix+".bind.resolved",
	)

	savedGlobalFunctionType := c.globalFunctionType
	c.globalFunctionType = factsNewResolvedObject(c)
	bindEmptyGlobal := factsMakeAnonymous(
		c,
		"BindEmptyGlobal",
		factsMakeProperty(c, "bind", c.stringType, ast.SymbolFlagsProperty, ast.CheckFlagsNone),
	)
	factsEmitFacts(lines, prefix+".bind.emptyGlobal", c.getTypeFacts(bindEmptyGlobal, TypeFactsAll))
	factsMust(c.getTypeFacts(bindEmptyGlobal, TypeFactsAll) == expectedFunctionFacts, prefix+".bind.emptyGlobal.expected")
	c.globalFunctionType = savedGlobalFunctionType

	unionEmpty := factsMakeAnonymous(c, "UnionEmpty")
	unionPlain := factsMakeAnonymous(
		c,
		"UnionPlain",
		factsMakeProperty(c, "item", c.booleanType, ast.SymbolFlagsProperty, ast.CheckFlagsNone),
	)
	objectUnion := c.newUnionType(ObjectFlagsNone, []*Type{unionEmpty, unionPlain})
	factsEmitFlag(lines, prefix+".union.beforeEmpty", factsIsResolved(unionEmpty))
	factsEmitFlag(lines, prefix+".union.beforePlain", factsIsResolved(unionPlain))
	factsEmitFacts(lines, prefix+".union.objects", c.getTypeFacts(objectUnion, TypeFactsAll))
	factsEmitFlag(lines, prefix+".union.afterEmpty", factsIsResolved(unionEmpty))
	factsEmitFlag(lines, prefix+".union.afterPlain", factsIsResolved(unionPlain))
	factsMust(factsIsResolved(unionEmpty) && factsIsResolved(unionPlain), prefix+".union.objects.resolved")

	earlyEmpty := factsMakeAnonymous(c, "UnionEarlyEmpty")
	earlyPlain := factsMakeAnonymous(
		c,
		"UnionEarlyPlain",
		factsMakeProperty(c, "item", c.stringType, ast.SymbolFlagsProperty, ast.CheckFlagsNone),
	)
	earlyUnion := c.newUnionType(ObjectFlagsNone, []*Type{earlyEmpty, earlyPlain})
	factsEmitFacts(lines, prefix+".union.earlyMask", c.getTypeFacts(earlyUnion, TypeFactsIsUndefinedOrNull))
	factsEmitFlag(lines, prefix+".union.earlyAfterEmpty", factsIsResolved(earlyEmpty))
	factsEmitFlag(lines, prefix+".union.earlyAfterPlain", factsIsResolved(earlyPlain))
	factsMust(!factsIsResolved(earlyEmpty) && !factsIsResolved(earlyPlain), prefix+".union.earlyMask.didNotResolve")

	unionStringObject := factsMakeAnonymous(
		c,
		"UnionStringObject",
		factsMakeProperty(c, "item", c.numberType, ast.SymbolFlagsProperty, ast.CheckFlagsNone),
	)
	stringUnion := c.newUnionType(ObjectFlagsNone, []*Type{unionStringObject, c.stringType})
	factsEmitFacts(lines, prefix+".union.string", c.getTypeFacts(stringUnion, TypeFactsAll))
	factsEmitFlag(lines, prefix+".union.stringObjectResolved", factsIsResolved(unionStringObject))
	factsMust(factsIsResolved(unionStringObject), prefix+".union.stringObject.resolved")

	unionCall := factsNewSignature(c)
	unionCallable := factsMakeResolvedAnonymous(c, nil, []*Signature{unionCall}, nil, nil)
	unionFnPlain := factsMakeAnonymous(
		c,
		"UnionFunctionPlain",
		factsMakeProperty(c, "item", c.numberType, ast.SymbolFlagsProperty, ast.CheckFlagsNone),
	)
	functionUnion := c.newUnionType(ObjectFlagsNone, []*Type{unionCallable, unionFnPlain})
	factsEmitFacts(lines, prefix+".union.functionMask", c.getTypeFacts(functionUnion, TypeFactsTypeofEQFunction))
	factsEmitFlag(lines, prefix+".union.functionHas", c.hasTypeFacts(functionUnion, TypeFactsTypeofEQFunction))
	factsEmitFlag(lines, prefix+".union.functionPlainResolved", factsIsResolved(unionFnPlain))
	factsMust(factsIsResolved(unionFnPlain), prefix+".union.functionPlain.resolved")

	unionNullObject := factsMakeAnonymous(
		c,
		"UnionNullObject",
		factsMakeProperty(c, "item", c.numberType, ast.SymbolFlagsProperty, ast.CheckFlagsNone),
	)
	nullUnion := c.newUnionType(ObjectFlagsNone, []*Type{unionNullObject, c.nullType})
	factsEmitFacts(lines, prefix+".union.null", c.getTypeFacts(nullUnion, TypeFactsAll))
	factsEmitFlag(lines, prefix+".union.nullObjectResolved", factsIsResolved(unionNullObject))
	factsMust(factsIsResolved(unionNullObject), prefix+".union.nullObject.resolved")
}

// RunTSCSFactsOracle emits deterministic observations for comparison with the
// C# checker object type-facts implementation.
func RunTSCSFactsOracle() []string {
	var lines []string
	factsOracleEmitSuite(&lines, false)
	factsOracleEmitSuite(&lines, true)
	return lines
}
