// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go,
// types.go, utilities.go, and mapper.go.
// Apache-2.0 modifications: offline oracle hook compiled into a temporary
// overlay of the pinned Go checker package to exercise the production object
// member resolution and property/index query paths, and to bind real source
// files for interface extends-clause base-type comparison.

package checker

import (
	"encoding/base64"
	"encoding/json"
	"fmt"
	"os"
	"strings"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/binder"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/jsnum"
	"github.com/microsoft/TypeScript/tsc/internal/parser"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
)

func oracleObjectBool(value bool) string {
	if value {
		return "true"
	}
	return "false"
}

func oracleObjectNames(symbols []*ast.Symbol) string {
	if symbols == nil {
		return "<null>"
	}
	names := make([]string, len(symbols))
	for index, symbol := range symbols {
		names[index] = symbol.Name()
	}
	return strings.Join(names, ",")
}

func oracleObjectContainsName(symbols []*ast.Symbol, name string) bool {
	for _, symbol := range symbols {
		if symbol.Name() == name {
			return true
		}
	}
	return false
}

func oracleObjectDescribeType(t *Type) string {
	parts := []string{fmt.Sprintf("%d", uint32(t.flags))}
	if t.flags&TypeFlagsUnionOrIntersection != 0 {
		types := t.Types()
		parts = append(parts, fmt.Sprintf("%d", len(types)))
		for _, constituent := range types {
			parts = append(parts, fmt.Sprintf("%d", uint32(constituent.flags)))
		}
	}
	return strings.Join(parts, ":")
}

func oracleObjectDescribeReadonly(infos []*IndexInfo) string {
	if infos == nil {
		return "<null>"
	}
	parts := make([]string, len(infos))
	for index, info := range infos {
		if info.isReadonly {
			parts[index] = "1"
		} else {
			parts[index] = "0"
		}
	}
	return strings.Join(parts, ",")
}

func oracleObjectDescribeIndexValues(infos []*IndexInfo) string {
	if infos == nil {
		return "<null>"
	}
	parts := make([]string, len(infos))
	for index, info := range infos {
		parts[index] = oracleObjectDescribeType(info.valueType)
	}
	return strings.Join(parts, "|")
}

func initializeObjectPrimitiveOracle(c *Checker) {
	c.stringLiteralTypes = make(map[string]*Type)
	c.numberLiteralTypes = make(map[jsnum.Number]*Type)
	c.bigintLiteralTypes = make(map[jsnum.PseudoBigInt]*Type)
	c.enumLiteralTypes = make(map[EnumLiteralKey]*Type)
	c.enumNaNLiteralTypes = make(map[*ast.Symbol]*Type)
	c.unionTypes = make(map[CacheHashKey]*Type)
	c.unionOfUnionTypes = make(map[UnionOfUnionKey]*Type)
	c.intersectionTypes = make(map[CacheHashKey]*Type)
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

func newObjectOracleChecker(strictNullChecks bool) *Checker {
	c := &Checker{
		strictNullChecks:           strictNullChecks,
		exactOptionalPropertyTypes: false,
	}
	initializeObjectPrimitiveOracle(c)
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

	c.globalObjectType = oracleNewResolvedObject(c,
		oracleMakeProperty(c, "toString", c.stringType, ast.SymbolFlagsProperty, ast.CheckFlagsNone))
	c.globalFunctionType = oracleNewResolvedObject(c,
		oracleMakeProperty(c, "apply", c.stringType, ast.SymbolFlagsProperty, ast.CheckFlagsNone))
	c.globalCallableFunctionType = oracleNewResolvedObject(c,
		oracleMakeProperty(c, "call", c.stringType, ast.SymbolFlagsProperty, ast.CheckFlagsNone))
	c.globalNewableFunctionType = oracleNewResolvedObject(c,
		oracleMakeProperty(c, "construct", c.stringType, ast.SymbolFlagsProperty, ast.CheckFlagsNone))
	c.globalStringType = oracleNewResolvedObject(c)
	c.globalNumberType = oracleNewResolvedObject(c)
	c.globalBooleanType = oracleNewResolvedObject(c)
	globalBigIntType := oracleNewResolvedObject(c)
	globalESSymbolType := oracleNewResolvedObject(c)
	c.getGlobalBigIntType = func() *Type { return globalBigIntType }
	c.getGlobalESSymbolType = func() *Type { return globalESSymbolType }
	c.anyBaseTypeIndexInfo = NewIndexInfo(c.unknownType, c.anyType, false, nil)
	return c
}

func oracleNewResolvedObject(c *Checker, properties ...*ast.Symbol) *Type {
	t := c.newObjectType(ObjectFlagsAnonymous, nil)
	var members ast.SymbolTable
	if len(properties) != 0 {
		members = oracleMakeTable(c, properties...)
	}
	c.setStructuredTypeMembers(t, members, nil, nil, nil)
	return t
}

func oracleMakeAnonymous(c *Checker, name string, properties ...*ast.Symbol) *Type {
	symbol := c.newSymbol(ast.SymbolFlagsTypeLiteral, name)
	oracleSetMembers(symbol, oracleMakeTable(c, properties...))
	return c.newObjectType(ObjectFlagsAnonymous, symbol)
}

func oracleMakeInterface(
	c *Checker,
	name string,
	allTypeParameters []*Type,
	declaredProperties []*ast.Symbol,
	baseTypes []*Type,
	indexInfos []*IndexInfo,
	preResolved bool,
) *Type {
	symbol := c.newSymbol(ast.SymbolFlagsInterface, name)
	members := oracleMakeTable(c, declaredProperties...)
	oracleSetMembers(symbol, members)
	t := c.newObjectType(ObjectFlagsInterface, symbol)
	data := t.AsInterfaceType()
	if len(allTypeParameters) != 0 {
		data.allTypeParameters = allTypeParameters
		data.thisType = allTypeParameters[len(allTypeParameters)-1]
	}
	data.baseTypesResolved = len(baseTypes) != 0
	if len(baseTypes) != 0 {
		data.resolvedBaseTypes = baseTypes
	}
	data.instantiations = make(map[CacheHashKey]*Type)
	if preResolved {
		data.declaredMembersResolved = true
		data.declaredMembers = members
		data.declaredIndexInfos = indexInfos
	}
	return t
}

func oracleMakeResolvedInterface(c *Checker, name string, properties []*ast.Symbol, indexInfos []*IndexInfo) *Type {
	t := oracleMakeInterface(c, name, nil, properties, nil, indexInfos, true)
	c.setStructuredTypeMembers(t, t.AsInterfaceType().declaredMembers, nil, nil, indexInfos)
	return t
}

func oracleMakeProperty(c *Checker, name string, t *Type, flags ast.SymbolFlags, checkFlags ast.CheckFlags) *ast.Symbol {
	symbol := c.newSymbolEx(flags, name, checkFlags)
	c.valueSymbolLinks.Get(symbol).resolvedType = t
	return symbol
}

func oracleMakeTable(c *Checker, symbols ...*ast.Symbol) ast.SymbolTable {
	table := ast.NewSymbolTableWithCapacity(len(symbols))
	for _, symbol := range symbols {
		table.Set(symbol.Name(), symbol)
	}
	return table
}

func oracleSetMembers(symbol *ast.Symbol, members ast.SymbolTable) {
	symbol.SetMembers(members, &ast.SymbolExtraArena{})
}

func oracleMakeMappedType(
	c *Checker,
	factory *ast.NodeFactory,
	name string,
	modifiersType *Type,
	typeParameter *Type,
	template *Type,
	readonlyModifier int,
	optionalModifier int,
) *Type {
	var readonlyToken *ast.TokenNode
	switch {
	case readonlyModifier > 0:
		readonlyToken = factory.NewToken(ast.KindReadonlyKeyword)
	case readonlyModifier < 0:
		readonlyToken = factory.NewToken(ast.KindMinusToken)
	}
	var questionToken *ast.TokenNode
	switch {
	case optionalModifier > 0:
		questionToken = factory.NewToken(ast.KindQuestionToken)
	case optionalModifier < 0:
		questionToken = factory.NewToken(ast.KindMinusToken)
	}
	constraint := factory.NewTypeOperatorNode(ast.KindKeyOfKeyword, factory.NewToken(ast.KindUnknownKeyword))
	parameterDeclaration := factory.NewTypeParameterDeclaration(nil, factory.NewIdentifier("P"), constraint, nil, nil)
	declarationNode := factory.NewMappedTypeNode(readonlyToken, parameterDeclaration, nil, questionToken, nil, nil)
	symbol := c.newSymbol(ast.SymbolFlagsTypeAlias, name)
	symbol.SetDeclarations([]*ast.Node{declarationNode})
	t := c.newObjectType(ObjectFlagsMapped, symbol)
	mapped := t.AsMappedType()
	mapped.declaration = declarationNode.AsMappedTypeNode()
	mapped.typeParameter = typeParameter
	mapped.constraintType = c.newIndexType(modifiersType, IndexFlagsNone)
	mapped.templateType = template
	mapped.modifiersType = modifiersType
	return t
}

func oracleSetMappedOuterTypeParameters(c *Checker, mappedType *Type, typeParameter *Type) {
	declaration := mappedType.Symbol().Declarations()[0]
	c.typeNodeLinks.Get(declaration).setOuterTypeParameters(c, []*Type{typeParameter})
}

// RunTSCObjectOracle emits deterministic observations for comparison with the
// C# Checker/ObjectTypes slice.
func RunTSCObjectOracle() []string {
	var lines []string
	emit := func(key string, value any) {
		lines = append(lines, fmt.Sprintf("%s\t%v", key, value))
	}

	c := newObjectOracleChecker(false)
	empty := c.emptyObjectType
	globalObject := c.globalObjectType
	globalFunction := c.globalFunctionType
	globalCallable := c.globalCallableFunctionType
	globalNewable := c.globalNewableFunctionType
	globalToString := globalObject.AsStructuredType().getMember("toString")
	globalApply := globalFunction.AsStructuredType().getMember("apply")
	globalCall := globalCallable.AsStructuredType().getMember("call")
	globalConstruct := globalNewable.AsStructuredType().getMember("construct")

	emptyStructured := c.resolveStructuredTypeMembers(empty)
	emit("storage.empty.hasNoProperties", oracleObjectBool(!emptyStructured.hasProperties()))
	emit("storage.empty.membersNil", oracleObjectBool(emptyStructured.getMembers() == nil))
	emit("storage.empty.lazyNil", oracleObjectBool(emptyStructured.getLazyState() == nil))

	alpha := oracleMakeProperty(c, "alpha", c.numberType, ast.SymbolFlagsProperty, ast.CheckFlagsNone)
	beta := oracleMakeProperty(c, "beta", c.stringType, ast.SymbolFlagsProperty|ast.SymbolFlagsOptional, ast.CheckFlagsReadonly)
	zeta := oracleMakeProperty(c, "zeta", c.booleanType, ast.SymbolFlagsProperty, ast.CheckFlagsNone)
	kindOnly := oracleMakeProperty(c, "kindOnly", c.stringType, ast.SymbolFlagsTypeAlias, ast.CheckFlagsNone)
	hidden := oracleMakeProperty(c, "\xFecustom", c.stringType, ast.SymbolFlagsProperty, ast.CheckFlagsNone)
	literalSymbol := c.newSymbol(ast.SymbolFlagsTypeLiteral, "ObjectLiteral")
	literalMembers := oracleMakeTable(c, hidden, zeta, alpha, beta, kindOnly)
	oracleSetMembers(literalSymbol, literalMembers)
	literalDeclaration := ast.NewNodeFactory(ast.NodeFactoryHooks{}).NewTypeLiteralNode(nil)
	literalSymbol.SetDeclarations([]*ast.Node{literalDeclaration})

	aliasValueTarget := c.newSymbol(ast.SymbolFlagsProperty, "aliasValueTarget")
	aliasTypeTarget := c.newSymbol(ast.SymbolFlagsInterface, "aliasTypeTarget")
	valueAlias := c.newSymbol(ast.SymbolFlagsAlias, "valueAlias")
	c.aliasSymbolLinks.Get(valueAlias).aliasTarget = aliasValueTarget
	typeAlias := c.newSymbol(ast.SymbolFlagsAlias, "typeAlias")
	c.aliasSymbolLinks.Get(typeAlias).aliasTarget = aliasTypeTarget
	typeOnlyAlias := c.newSymbol(ast.SymbolFlagsAlias, "typeOnlyAlias")
	typeOnlyLinks := c.aliasSymbolLinks.Get(typeOnlyAlias)
	typeOnlyLinks.aliasTarget = aliasValueTarget
	typeOnlyLinks.typeOnlyDeclaration = literalDeclaration
	emit("alias.valueIsValue", oracleObjectBool(c.symbolIsValue(valueAlias)))
	emit("alias.typeNotValue", oracleObjectBool(!c.symbolIsValue(typeAlias)))
	emit("alias.typeOnlyExcluded", oracleObjectBool(!c.symbolIsValueEx(typeOnlyAlias, false)))
	emit("alias.typeOnlyIncluded", oracleObjectBool(c.symbolIsValueEx(typeOnlyAlias, true)))
	literal := c.newObjectType(ObjectFlagsAnonymous, literalSymbol)
	emit("literal.before.unresolved", oracleObjectBool(literal.objectFlags&ObjectFlagsMembersResolved == 0))
	literalProperties := c.getPropertiesOfType(literal)
	emit("literal.membersResolved", oracleObjectBool(literal.objectFlags&ObjectFlagsMembersResolved != 0))
	emit("literal.names", oracleObjectNames(literalProperties))
	emit("literal.count", len(literalProperties))
	emit("literal.repeatIdentity", oracleObjectBool(&literalProperties[0] == &c.getPropertiesOfType(literal)[0]))
	emit("literal.getMemberBeta", oracleObjectBool(literal.AsStructuredType().getMember("beta") == beta))
	emit("literal.getPropertyAlpha", oracleObjectBool(c.getPropertyOfType(literal, "alpha") == alpha))
	emit("literal.hiddenNotValue", oracleObjectBool(c.getPropertyOfType(literal, "kindOnly") == nil))
	emit("literal.reservedExcluded", oracleObjectBool(!oracleObjectContainsName(literalProperties, "\xFecustom")))
	emit("literal.membersTableIdentity", oracleObjectBool(literal.AsStructuredType().getMembers() == literalSymbol.Members()))
	emit("literal.memberCacheIdentity", oracleObjectBool(c.membersAndExportsLinks.Get(literalSymbol)[MembersOrExportsResolutionKindResolvedMembers] == literalMembers))
	emit("literal.propertyCount", c.getPropertyCountOfType(literal))
	emit("literal.alphaType", oracleObjectBool(c.getTypeOfPropertyOfType(literal, "alpha") == c.numberType))
	emit("literal.betaType", oracleObjectBool(c.getTypeOfPropertyOfType(literal, "beta") == c.stringType))
	emit("literal.betaOptional", oracleObjectBool(beta.Flags()&ast.SymbolFlagsOptional != 0))
	emit("literal.betaReadonly", oracleObjectBool(beta.CheckFlags()&ast.CheckFlagsReadonly != 0))
	emit("augment.missingNull", oracleObjectBool(c.getPropertyOfType(literal, "missing") == nil))
	emit("augment.objectToString", oracleObjectBool(c.getPropertyOfType(literal, "toString") == globalToString))
	emit("augment.skipMissing", oracleObjectBool(c.getPropertyOfTypeEx(literal, "missing", true, false) == nil))
	emit("augment.skipToString", oracleObjectBool(c.getPropertyOfTypeEx(literal, "toString", true, false) == nil))

	callSignature := c.newSignature(SignatureFlagsNone, nil, nil, nil, nil, c.stringType, nil, 0)
	callable := c.newObjectType(ObjectFlagsAnonymous, nil)
	c.setStructuredTypeMembers(callable, nil, []*Signature{callSignature}, nil, nil)
	callSignatures := c.getSignaturesOfType(callable, SignatureKindCall)
	emit("signature.call.identity", oracleObjectBool(len(callSignatures) == 1 && callSignatures[0] == callSignature))
	emit("signature.call.constructEmpty", oracleObjectBool(len(c.getSignaturesOfType(callable, SignatureKindConstruct)) == 0))
	emit("augment.callable.call", oracleObjectBool(c.getPropertyOfType(callable, "call") == globalCall))
	emit("augment.callable.applyNull", oracleObjectBool(c.getPropertyOfType(callable, "apply") == nil))
	emit("augment.callable.constructNull", oracleObjectBool(c.getPropertyOfType(callable, "construct") == nil))

	constructSignature := c.newSignature(SignatureFlagsNone, nil, nil, nil, nil, c.stringType, nil, 0)
	newable := c.newObjectType(ObjectFlagsAnonymous, nil)
	c.setStructuredTypeMembers(newable, nil, nil, []*Signature{constructSignature}, nil)
	constructSignatures := c.getSignaturesOfType(newable, SignatureKindConstruct)
	emit("signature.construct.identity", oracleObjectBool(len(constructSignatures) == 1 && constructSignatures[0] == constructSignature))
	emit("signature.construct.callEmpty", oracleObjectBool(len(c.getSignaturesOfType(newable, SignatureKindCall)) == 0))
	emit("augment.newable.construct", oracleObjectBool(c.getPropertyOfType(newable, "construct") == globalConstruct))
	emit("augment.newable.callNull", oracleObjectBool(c.getPropertyOfType(newable, "call") == nil))

	anyFunction := c.newObjectType(ObjectFlagsAnonymous, nil)
	c.setStructuredTypeMembers(anyFunction, nil, []*Signature{callSignature}, nil, nil)
	c.anyFunctionType = anyFunction
	emit("augment.anyFunction.apply", oracleObjectBool(c.getPropertyOfType(anyFunction, "apply") == globalApply))
	emit("augment.anyFunction.callNull", oracleObjectBool(c.getPropertyOfType(anyFunction, "call") == nil))

	baseParameter := c.newTypeParameter(nil)
	baseThis := c.newTypeParameter(nil)
	baseThis.AsTypeParameter().isThisType = true
	baseProperty := oracleMakeProperty(c, "base", baseParameter, ast.SymbolFlagsProperty, ast.CheckFlagsNone)
	baseFixed := oracleMakeProperty(c, "fixedBase", c.numberType, ast.SymbolFlagsProperty, ast.CheckFlagsNone)
	genericBase := oracleMakeInterface(c, "GenericBase", []*Type{baseParameter, baseThis}, []*ast.Symbol{baseProperty, baseFixed}, nil, nil, false)
	baseThis.AsTypeParameter().constraint = genericBase
	baseDeclaredCall := c.newSignature(SignatureFlagsNone, nil, nil, nil, nil, baseParameter, nil, 0)
	baseDeclaredIndex := NewIndexInfo(c.numberType, baseParameter, false, nil)
	genericBaseData := genericBase.AsInterfaceType()
	genericBaseData.declaredMembersResolved = true
	genericBaseData.declaredMembers = genericBase.symbol.Members()
	genericBaseData.declaredCallSignatures = []*Signature{baseDeclaredCall}
	genericBaseData.declaredIndexInfos = []*IndexInfo{baseDeclaredIndex}
	baseNumberRef := c.createTypeReference(genericBase, []*Type{c.numberType})

	childParameter := c.newTypeParameter(nil)
	childThis := c.newTypeParameter(nil)
	childThis.AsTypeParameter().isThisType = true
	childOwn := oracleMakeProperty(c, "own", childParameter, ast.SymbolFlagsProperty, ast.CheckFlagsNone)
	childFixed := oracleMakeProperty(c, "fixed", c.stringType, ast.SymbolFlagsProperty, ast.CheckFlagsNone)
	childOrigin := oracleMakeInterface(c, "GenericChild", []*Type{childParameter, childThis}, []*ast.Symbol{childOwn, childFixed}, []*Type{baseNumberRef}, nil, false)
	childThis.AsTypeParameter().constraint = childOrigin
	childRef := c.createTypeReference(childOrigin, []*Type{c.stringType})
	childStructured := c.resolveStructuredTypeMembers(childRef)
	emit("generic.beforeMaterialize.propertiesNil", oracleObjectBool(childStructured.properties == nil))
	emit("generic.beforeMaterialize.lazyPresent", oracleObjectBool(childStructured.getLazyState() != nil))
	lazyOwn := childStructured.getMember("own")
	lazyBase := childStructured.getMember("base")
	emit("generic.lazyOwn.instantiated", oracleObjectBool(lazyOwn != nil && lazyOwn.CheckFlags()&ast.CheckFlagsInstantiated != 0 && c.valueSymbolLinks.Get(lazyOwn).target == childOwn))
	emit("generic.lazyBase.instantiated", oracleObjectBool(lazyBase != nil && lazyBase.CheckFlags()&ast.CheckFlagsInstantiated != 0 && c.valueSymbolLinks.Get(lazyBase).target == baseProperty))
	emit("generic.lazyOwn.cachedSlot", oracleObjectBool(childStructured.properties[0] == lazyOwn))
	childProperties := c.getPropertiesOfType(childRef)
	emit("generic.names", oracleObjectNames(childProperties))
	emit("generic.count", len(childProperties))
	emit("generic.repeatIdentity", oracleObjectBool(&childProperties[0] == &c.getPropertiesOfType(childRef)[0]))
	emit("generic.ownSameLazy", oracleObjectBool(childProperties[0] == lazyOwn))
	emit("generic.fixedOriginalIdentity", oracleObjectBool(childProperties[1] == childFixed))
	emit("generic.baseSameLazy", oracleObjectBool(childProperties[2] == lazyBase))
	emit("generic.fixedBaseOriginal", oracleObjectBool(childProperties[3] == baseFixed))
	emit("generic.getMemberOwn", oracleObjectBool(childStructured.getMember("own") == lazyOwn))
	emit("generic.lookupOwn", oracleObjectBool(c.getPropertyOfType(childRef, "own") == lazyOwn))
	emit("generic.lookupFixed", oracleObjectBool(c.getPropertyOfType(childRef, "fixed") == childFixed))
	emit("generic.lookupBase", oracleObjectBool(c.getPropertyOfType(childRef, "base") == lazyBase))
	emit("generic.lookupMissing", oracleObjectBool(c.getPropertyOfType(childRef, "missing") == nil))
	layoutProperties := c.getLayoutPropertiesOfType(childRef)
	emit("generic.layout.names", oracleObjectNames(layoutProperties))
	emit("generic.layout.cachedIdentity", oracleObjectBool(&layoutProperties[0] == &c.getLayoutPropertiesOfType(childRef)[0]))
	emit("generic.layout.ownOriginal", oracleObjectBool(layoutProperties[0] == childOwn))
	emit("generic.layout.materializedDifferent", oracleObjectBool(layoutProperties[0] != lazyOwn))
	emit("generic.layout.baseOriginal", oracleObjectBool(layoutProperties[2] == baseProperty))
	emit("generic.propertyCount", c.getPropertyCountOfType(childRef))
	emit("generic.args.child", len(c.getTypeArguments(childRef)))
	emit("generic.args.baseBeforeResolution", len(c.getTypeArguments(baseNumberRef)))
	lazyBaseTypes := childStructured.getLazyState().baseTypes
	emit("generic.baseThis.argCount", len(c.getTypeArguments(lazyBaseTypes[0])))
	emit("generic.baseThis.thisArg", oracleObjectBool(c.getTypeArguments(lazyBaseTypes[0])[1] == childRef))
	baseProperties := c.getPropertiesOfType(baseNumberRef)
	emit("generic.base.names", oracleObjectNames(baseProperties))
	emit("generic.base.fixedOriginal", oracleObjectBool(baseProperties[1] == baseFixed))
	emit("generic.base.argsAfterResolution", len(c.getTypeArguments(baseNumberRef)))
	baseCalls := c.getSignaturesOfType(baseNumberRef, SignatureKindCall)
	emit("generic.base.callCount", oracleObjectBool(len(baseCalls) == 1))
	emit("generic.base.callInstantiated", oracleObjectBool(len(baseCalls) == 1 && baseCalls[0] != baseDeclaredCall && baseCalls[0].target == baseDeclaredCall))
	emit("generic.base.callMappedReturn", oracleObjectBool(len(baseCalls) == 1 && baseCalls[0].mapper != nil && getMappedType(baseParameter, baseCalls[0].mapper) == c.numberType))
	emit("generic.base.constructEmpty", oracleObjectBool(len(c.getSignaturesOfType(baseNumberRef, SignatureKindConstruct)) == 0))
	baseIndexInfos := c.getIndexInfosOfType(baseNumberRef)
	emit("generic.base.indexCount", oracleObjectBool(len(baseIndexInfos) == 1))
	emit("generic.base.indexMappedValue", oracleObjectBool(len(baseIndexInfos) == 1 && baseIndexInfos[0].valueType == c.numberType))

	aOnly := oracleMakeProperty(c, "aOnly", c.numberType, ast.SymbolFlagsProperty, ast.CheckFlagsNone)
	aCommon := oracleMakeProperty(c, "common", c.stringType, ast.SymbolFlagsProperty, ast.CheckFlagsReadonly)
	aOptional := oracleMakeProperty(c, "optional", c.stringType, ast.SymbolFlagsProperty|ast.SymbolFlagsOptional, ast.CheckFlagsNone)
	unionLeft := oracleMakeAnonymous(c, "UnionLeft", aOnly, aCommon, aOptional)

	bOnly := oracleMakeProperty(c, "bOnly", c.numberType, ast.SymbolFlagsProperty, ast.CheckFlagsNone)
	bCommon := oracleMakeProperty(c, "common", c.stringType, ast.SymbolFlagsProperty, ast.CheckFlagsReadonly)
	bOptional := oracleMakeProperty(c, "optional", c.getUnionType([]*Type{c.stringType, c.numberType}), ast.SymbolFlagsProperty, ast.CheckFlagsNone)
	unionRight := oracleMakeAnonymous(c, "UnionRight", bOnly, bCommon, bOptional)

	union := c.newUnionType(ObjectFlagsNone, []*Type{unionLeft, unionRight})
	unionProperties := c.getPropertiesOfType(union)
	unionCommon := unionProperties[0]
	unionOptional := unionProperties[1]
	emit("union.names", oracleObjectNames(unionProperties))
	emit("union.count", len(unionProperties))
	emit("union.propertyCount", c.getPropertyCountOfType(union))
	emit("union.repeatIdentity", oracleObjectBool(&unionProperties[0] == &c.getPropertiesOfType(union)[0]))
	emit("union.common.repeat", oracleObjectBool(c.getPropertyOfType(union, "common") == unionCommon))
	emit("union.common.synthetic", oracleObjectBool(unionCommon.CheckFlags()&ast.CheckFlagsSyntheticProperty != 0))
	emit("union.common.readonly", oracleObjectBool(unionCommon.CheckFlags()&ast.CheckFlagsReadonly != 0))
	emit("union.common.public", oracleObjectBool(unionCommon.CheckFlags()&ast.CheckFlagsContainsPublic != 0))
	emit("union.common.notOptional", oracleObjectBool(unionCommon.Flags()&ast.SymbolFlagsOptional == 0))
	emit("union.common.type", oracleObjectDescribeType(c.GetTypeOfSymbol(unionCommon)))
	emit("union.optional.optional", oracleObjectBool(unionOptional.Flags()&ast.SymbolFlagsOptional != 0))
	emit("union.optional.notReadonly", oracleObjectBool(unionOptional.CheckFlags()&ast.CheckFlagsReadonly == 0))
	emit("union.optional.type", oracleObjectDescribeType(c.GetTypeOfSymbol(unionOptional)))
	emit("union.aOnlyNull", oracleObjectBool(c.getPropertyOfType(union, "aOnly") == nil))
	emit("union.toString", oracleObjectBool(c.getPropertyOfType(union, "toString") == globalToString))
	emit("union.skipToString", oracleObjectBool(c.getPropertyOfTypeEx(union, "toString", true, false) == nil))

	intersection := c.newIntersectionType(ObjectFlagsNone, []*Type{unionLeft, unionRight})
	intersectionProperties := c.getPropertiesOfType(intersection)
	intersectionCommon := intersectionProperties[1]
	intersectionOptional := intersectionProperties[2]
	emit("intersection.names", oracleObjectNames(intersectionProperties))
	emit("intersection.count", len(intersectionProperties))
	emit("intersection.propertyCount", c.getPropertyCountOfType(intersection))
	emit("intersection.repeatIdentity", oracleObjectBool(&intersectionProperties[0] == &c.getPropertiesOfType(intersection)[0]))
	emit("intersection.common.repeat", oracleObjectBool(c.getPropertyOfType(intersection, "common") == intersectionCommon))
	emit("intersection.common.synthetic", oracleObjectBool(intersectionCommon.CheckFlags()&ast.CheckFlagsSyntheticProperty != 0))
	emit("intersection.common.readonly", oracleObjectBool(intersectionCommon.CheckFlags()&ast.CheckFlagsReadonly != 0))
	emit("intersection.optional.notOptional", oracleObjectBool(intersectionOptional.Flags()&ast.SymbolFlagsOptional == 0))
	emit("intersection.optional.type", oracleObjectDescribeType(c.GetTypeOfSymbol(intersectionOptional)))
	emit("intersection.aOnlyOriginal", oracleObjectBool(intersectionProperties[0] == aOnly))
	emit("intersection.bOnlyOriginal", oracleObjectBool(intersectionProperties[3] == bOnly))
	emit("intersection.toString", oracleObjectBool(c.getPropertyOfType(intersection, "toString") == globalToString))

	indexAString := NewIndexInfo(c.stringType, c.stringType, true, nil)
	indexANumber := NewIndexInfo(c.numberType, c.numberType, false, nil)
	indexASymbol := NewIndexInfo(c.esSymbolType, c.booleanType, true, nil)
	indexedA := oracleMakeResolvedInterface(c, "IndexedA",
		[]*ast.Symbol{oracleMakeProperty(c, "x", c.numberType, ast.SymbolFlagsProperty, ast.CheckFlagsNone)},
		[]*IndexInfo{indexAString, indexANumber, indexASymbol})

	indexBString := NewIndexInfo(c.stringType, c.numberType, true, nil)
	indexBNumber := NewIndexInfo(c.numberType, c.stringType, false, nil)
	indexBSymbol := NewIndexInfo(c.esSymbolType, c.bigintType, true, nil)
	indexedB := oracleMakeResolvedInterface(c, "IndexedB",
		[]*ast.Symbol{oracleMakeProperty(c, "x", c.numberType, ast.SymbolFlagsProperty, ast.CheckFlagsNone)},
		[]*IndexInfo{indexBString, indexBNumber, indexBSymbol})

	indexesA := c.getIndexInfosOfType(indexedA)
	emit("index.a.count", len(indexesA))
	emit("index.a.stringIdentity", oracleObjectBool(indexesA[0] == indexAString))
	emit("index.a.numberIdentity", oracleObjectBool(indexesA[1] == indexANumber))
	emit("index.a.symbolIdentity", oracleObjectBool(indexesA[2] == indexASymbol))
	emit("index.a.exactNumber", oracleObjectBool(c.getIndexInfoOfType(indexedA, c.numberType) == indexANumber))
	emit("index.a.valueType", oracleObjectBool(c.getIndexTypeOfType(indexedA, c.stringType) == c.stringType))
	emit("index.a.valueDefault", oracleObjectBool(c.getIndexTypeOfTypeEx(indexedA, c.booleanType, c.undefinedType) == c.undefinedType))
	emit("index.a.applicableHello", oracleObjectBool(c.getApplicableIndexInfoForName(indexedA, "hello") == indexAString))
	emit("index.a.applicableZero", oracleObjectBool(c.getApplicableIndexInfoForName(indexedA, "0") == indexANumber))
	emit("index.a.applicableLeadingZero", oracleObjectBool(c.getApplicableIndexInfoForName(indexedA, "01") == indexAString))
	emit("index.a.applicableLateBound", oracleObjectBool(c.getApplicableIndexInfoForName(indexedA, "\xFE@key") == indexASymbol))
	emit("index.a.applicableNumericLiteral", oracleObjectBool(c.getApplicableIndexInfo(indexedA, c.getStringLiteralType("0")) == indexANumber))
	emit("index.a.applicableNumber", oracleObjectBool(c.getApplicableIndexInfo(indexedA, c.numberType) == indexANumber))

	anyIndex := NewIndexInfo(c.anyType, c.numberType, false, nil)
	unknownIndex := NewIndexInfo(c.unknownType, c.stringType, true, nil)
	combinedApplicable := c.findApplicableIndexInfo([]*IndexInfo{anyIndex, unknownIndex}, c.booleanType)
	emit("index.multiple.exists", oracleObjectBool(combinedApplicable != nil))
	emit("index.multiple.unknownKey", oracleObjectBool(combinedApplicable != nil && combinedApplicable.keyType == c.unknownType))
	emit("index.multiple.neverValue", oracleObjectBool(combinedApplicable != nil && combinedApplicable.valueType == c.neverType))
	emit("index.multiple.mutable", oracleObjectBool(combinedApplicable != nil && !combinedApplicable.isReadonly))

	indexUnion := c.newUnionType(ObjectFlagsNone, []*Type{indexedA, indexedB})
	unionIndexes := c.getIndexInfosOfType(indexUnion)
	emit("index.union.count", len(unionIndexes))
	emit("index.union.readonly", oracleObjectDescribeReadonly(unionIndexes))
	emit("index.union.values", oracleObjectDescribeIndexValues(unionIndexes))

	indexIntersection := c.newIntersectionType(ObjectFlagsNone, []*Type{indexedA, indexedB})
	intersectionIndexes := c.getIndexInfosOfType(indexIntersection)
	emit("index.intersection.count", len(intersectionIndexes))
	emit("index.intersection.readonly", oracleObjectDescribeReadonly(intersectionIndexes))
	emit("index.intersection.values", oracleObjectDescribeIndexValues(intersectionIndexes))
	emit("index.nonStructuredNil", oracleObjectBool(c.getIndexInfosOfStructuredType(c.stringType) == nil))

	emit("apparent.string", oracleObjectBool(c.getApparentType(c.stringType) == c.globalStringType))
	emit("apparent.number", oracleObjectBool(c.getApparentType(c.numberType) == c.globalNumberType))
	emit("apparent.boolean", oracleObjectBool(c.getApparentType(c.booleanType) == c.globalBooleanType))
	emit("apparent.bigint", oracleObjectBool(c.getApparentType(c.bigintType) == c.getGlobalBigIntType()))
	emit("apparent.essymbol", oracleObjectBool(c.getApparentType(c.esSymbolType) == c.getGlobalESSymbolType()))
	emit("apparent.nonPrimitive", oracleObjectBool(c.getApparentType(c.nonPrimitiveType) == empty))
	emit("apparent.object", oracleObjectBool(c.getApparentType(literal) == literal))
	emit("apparent.looseUnknown", oracleObjectBool(c.getApparentType(c.unknownType) == empty))
	constrainedParameter := c.newTypeParameter(nil)
	constrainedParameter.AsTypeParameter().constraint = c.stringType
	emit("apparent.constrainedParameter", oracleObjectBool(c.getApparentType(constrainedParameter) == c.globalStringType))

	strictChecker := newObjectOracleChecker(true)
	emit("apparent.strictUnknown", oracleObjectBool(strictChecker.getApparentType(strictChecker.unknownType) == strictChecker.unknownType))
	emit("apparent.strictString", oracleObjectBool(strictChecker.getApparentType(strictChecker.stringType) == strictChecker.globalStringType))

	mappedFactory := ast.NewNodeFactory(ast.NodeFactoryHooks{})
	flaggedSourceProp := oracleMakeProperty(c, "flagged", c.stringType, ast.SymbolFlagsProperty|ast.SymbolFlagsOptional, ast.CheckFlagsReadonly)
	plainSourceProp := oracleMakeProperty(c, "plain", c.numberType, ast.SymbolFlagsProperty, ast.CheckFlagsNone)
	modifierSource := oracleMakeAnonymous(c, "ModifierSource", flaggedSourceProp, plainSourceProp)

	entryParameter := c.newTypeParameter(nil)
	entryMapped := oracleMakeMappedType(c, mappedFactory, "EntryMapped", modifierSource, entryParameter, entryParameter, 0, 0)
	emit("mapped.resolve.before", oracleObjectBool(entryMapped.objectFlags&ObjectFlagsMembersResolved == 0))
	entryResolved := c.resolveStructuredTypeMembers(entryMapped)
	emit("mapped.resolve.after", oracleObjectBool(entryMapped.objectFlags&ObjectFlagsMembersResolved != 0))
	emit("mapped.resolve.names", oracleObjectNames(entryResolved.getProperties()))
	emit("mapped.apparent.beforeNull", oracleObjectBool(entryMapped.AsMappedType().resolvedApparentType == nil))
	entryApparent := c.getApparentType(entryMapped)
	emit("mapped.apparent.self", oracleObjectBool(entryApparent == entryMapped))
	emit("mapped.apparent.cached", oracleObjectBool(entryMapped.AsMappedType().resolvedApparentType == entryApparent))
	emit("mapped.apparent.repeat", oracleObjectBool(c.getApparentType(entryMapped) == entryApparent))

	innerParameter := c.newTypeParameter(nil)
	innerMapped := oracleMakeMappedType(c, mappedFactory, "InnerMapped", modifierSource, innerParameter, innerParameter, 0, 0)
	outerParameter := c.newTypeParameter(nil)
	outerMapped := oracleMakeMappedType(c, mappedFactory, "OuterMapped", innerMapped, outerParameter, outerParameter, 0, 0)
	clearedParameter := c.newTypeParameter(nil)
	clearedMapped := oracleMakeMappedType(c, mappedFactory, "ClearedMapped", innerMapped, clearedParameter, clearedParameter, -1, -1)
	emit("mapped.inherit.before", oracleObjectBool(outerMapped.objectFlags&ObjectFlagsMembersResolved == 0 && innerMapped.objectFlags&ObjectFlagsMembersResolved == 0))
	outerMappedProperties := c.getPropertiesOfType(outerMapped)
	emit("mapped.inherit.resolved", oracleObjectBool(outerMapped.objectFlags&ObjectFlagsMembersResolved != 0 && innerMapped.objectFlags&ObjectFlagsMembersResolved != 0))
	emit("mapped.inherit.names", oracleObjectNames(outerMappedProperties))
	emit("mapped.inherit.count", len(outerMappedProperties))
	innerFlagged := c.getPropertyOfType(innerMapped, "flagged")
	innerPlain := c.getPropertyOfType(innerMapped, "plain")
	outerFlagged := c.getPropertyOfType(outerMapped, "flagged")
	outerPlain := c.getPropertyOfType(outerMapped, "plain")
	emit("mapped.inherit.innerFlaggedOptional", oracleObjectBool(innerFlagged != nil && innerFlagged.Flags()&ast.SymbolFlagsOptional != 0))
	emit("mapped.inherit.innerFlaggedReadonly", oracleObjectBool(innerFlagged != nil && innerFlagged.CheckFlags()&ast.CheckFlagsReadonly != 0))
	emit("mapped.inherit.innerFlaggedMapped", oracleObjectBool(innerFlagged != nil && innerFlagged.CheckFlags()&ast.CheckFlagsMapped != 0))
	emit("mapped.inherit.innerPlainUnmodified", oracleObjectBool(innerPlain != nil && innerPlain.Flags()&ast.SymbolFlagsOptional == 0 && innerPlain.CheckFlags()&ast.CheckFlagsReadonly == 0))
	emit("mapped.inherit.outerFlaggedOptional", oracleObjectBool(outerFlagged != nil && outerFlagged.Flags()&ast.SymbolFlagsOptional != 0))
	emit("mapped.inherit.outerFlaggedReadonly", oracleObjectBool(outerFlagged != nil && outerFlagged.CheckFlags()&ast.CheckFlagsReadonly != 0))
	emit("mapped.inherit.outerFlaggedMapped", oracleObjectBool(outerFlagged != nil && outerFlagged.CheckFlags()&ast.CheckFlagsMapped != 0))
	emit("mapped.inherit.outerFlaggedOrigin", oracleObjectBool(outerFlagged != nil && c.mappedSymbolLinks.Get(outerFlagged).syntheticOrigin == innerFlagged))
	emit("mapped.inherit.outerPlainUnmodified", oracleObjectBool(outerPlain != nil && outerPlain.Flags()&ast.SymbolFlagsOptional == 0 && outerPlain.CheckFlags()&ast.CheckFlagsReadonly == 0))

	clearedProperties := c.getPropertiesOfType(clearedMapped)
	clearedFlagged := c.getPropertyOfType(clearedMapped, "flagged")
	emit("mapped.cleared.names", oracleObjectNames(clearedProperties))
	emit("mapped.cleared.notOptional", oracleObjectBool(clearedFlagged != nil && clearedFlagged.Flags()&ast.SymbolFlagsOptional == 0))
	emit("mapped.cleared.notReadonly", oracleObjectBool(clearedFlagged != nil && clearedFlagged.CheckFlags()&ast.CheckFlagsReadonly == 0))
	emit("mapped.cleared.mapped", oracleObjectBool(clearedFlagged != nil && clearedFlagged.CheckFlags()&ast.CheckFlagsMapped != 0))
	emit("mapped.cleared.origin", oracleObjectBool(clearedFlagged != nil && c.mappedSymbolLinks.Get(clearedFlagged).syntheticOrigin == innerFlagged))

	tupleConstraint := c.createTupleTypeEx(
		[]*Type{c.numberType, c.stringType},
		[]TupleElementInfo{{flags: ElementFlagsRequired}, {flags: ElementFlagsRequired}},
		false,
	)
	mappedConstraintParameter := c.newTypeParameter(nil)
	mappedConstraintParameter.AsTypeParameter().constraint = tupleConstraint
	genericParameter := c.newTypeParameter(nil)
	genericMapped := oracleMakeMappedType(c, mappedFactory, "GenericMapped", mappedConstraintParameter, genericParameter, genericParameter, 1, 1)
	oracleSetMappedOuterTypeParameters(c, genericMapped, mappedConstraintParameter)
	emit("mapped.generic.beforeNull", oracleObjectBool(genericMapped.AsMappedType().resolvedApparentType == nil))
	genericApparent := c.getApparentType(genericMapped)
	emit("mapped.generic.notSelf", oracleObjectBool(genericApparent != genericMapped))
	emit("mapped.generic.tuple", oracleObjectBool(isTupleType(genericApparent)))
	emit("mapped.generic.mappedAbsent", oracleObjectBool(genericApparent.objectFlags&ObjectFlagsMapped == 0))
	emit("mapped.generic.cached", oracleObjectBool(genericMapped.AsMappedType().resolvedApparentType == genericApparent))
	emit("mapped.generic.repeat", oracleObjectBool(c.getApparentType(genericMapped) == genericApparent))
	genericTupleTarget := genericApparent.TargetTupleType()
	emit("mapped.generic.readonly", oracleObjectBool(genericTupleTarget.IsReadonly()))
	genericElements := c.getElementTypes(genericApparent)
	emit("mapped.generic.elementCount", len(genericElements))
	emit("mapped.generic.element0", oracleObjectBool(len(genericElements) == 2 && genericElements[0] == c.getStringLiteralType("0")))
	emit("mapped.generic.element1", oracleObjectBool(len(genericElements) == 2 && genericElements[1] == c.getStringLiteralType("1")))
	genericElementFlags := genericTupleTarget.ElementFlags()
	emit("mapped.generic.element0Optional", oracleObjectBool(len(genericElementFlags) == 2 && genericElementFlags[0]&ElementFlagsOptional != 0))
	emit("mapped.generic.element1Optional", oracleObjectBool(len(genericElementFlags) == 2 && genericElementFlags[1]&ElementFlagsOptional != 0))

	nestedModifiersParameter := c.newTypeParameter(nil)
	nestedModifiersParameter.AsTypeParameter().constraint = tupleConstraint
	nestedModifiersParameterKind := c.newTypeParameter(nil)
	nestedModifiers := oracleMakeMappedType(c, mappedFactory, "NestedModifiers", nestedModifiersParameter, nestedModifiersParameterKind, nestedModifiersParameterKind, 0, 0)
	oracleSetMappedOuterTypeParameters(c, nestedModifiers, nestedModifiersParameter)
	nestedGenericParameter := c.newTypeParameter(nil)
	nestedGeneric := oracleMakeMappedType(c, mappedFactory, "NestedGeneric", nestedModifiers, nestedGenericParameter, nestedGenericParameter, 0, 0)
	oracleSetMappedOuterTypeParameters(c, nestedGeneric, nestedModifiersParameter)
	nestedGenericData := nestedGeneric.AsMappedType()
	nestedGenericData.target = nestedModifiers
	nestedGenericData.constraintType = c.newIndexType(nestedModifiersParameter, IndexFlagsNone)
	emit("mapped.genericRecursive.before", oracleObjectBool(nestedGenericData.resolvedApparentType == nil && nestedModifiers.AsMappedType().resolvedApparentType == nil))
	nestedGenericApparent := c.getApparentType(nestedGeneric)
	emit("mapped.genericRecursive.notSelf", oracleObjectBool(nestedGenericApparent != nestedGeneric))
	emit("mapped.genericRecursive.tuple", oracleObjectBool(isTupleType(nestedGenericApparent)))
	emit("mapped.genericRecursive.outerCached", oracleObjectBool(nestedGenericData.resolvedApparentType == nestedGenericApparent))
	nestedModifiersApparent := nestedModifiers.AsMappedType().resolvedApparentType
	emit("mapped.genericRecursive.modifiersCached", oracleObjectBool(nestedModifiersApparent != nil && isTupleType(nestedModifiersApparent)))
	emit("mapped.genericRecursive.repeat", oracleObjectBool(c.getApparentType(nestedGeneric) == nestedGenericApparent))

	// Match the bare-class observation on the C# side: getBaseTypes must run
	// the class path, resolve the absent constructor to undefinedType, and
	// publish an empty base-type cache.
	factory := ast.NewNodeFactory(ast.NodeFactoryHooks{})
	bareClassDeclaration := factory.NewClassDeclaration(nil, nil, nil, nil, nil)
	bareClassSymbol := c.newSymbol(ast.SymbolFlagsClass, "BareClass")
	bareClassSymbol.SetDeclarations([]*ast.Node{bareClassDeclaration})
	bareClassSymbol.SetValueDeclaration(bareClassDeclaration)
	bareClassType := c.newObjectType(ObjectFlagsClass, bareClassSymbol)
	bareClassData := bareClassType.AsInterfaceType()
	emit("base.class.unresolvedBefore", oracleObjectBool(!bareClassData.baseTypesResolved))
	emit("base.class.noBases", oracleObjectBool(c.getBaseTypes(bareClassType) == nil))
	emit("base.class.resolvedAfter", oracleObjectBool(bareClassData.baseTypesResolved))
	emit("base.class.membersCleared", oracleObjectBool(bareClassType.objectFlags&ObjectFlagsMembersResolved == 0))
	emit("base.class.repeatNoBases", oracleObjectBool(c.getBaseTypes(bareClassType) == nil))

	lines = append(lines, runTSCObjectInterfaceOracle()...)
	return lines
}

type objectInterfaceRequest struct {
	Key              string
	Source           string
	DeclarationIndex int
	Strict           bool
	IsTsx            bool
}

type objectInterfaceOracleProgram struct {
	Program
	options *core.CompilerOptions
}

func (p *objectInterfaceOracleProgram) GetEmitModuleFormatOfFile(ast.HasFileName) core.ModuleKind {
	return core.ModuleKindESNext
}

func (p *objectInterfaceOracleProgram) GetSourceFileMetaData(tspath.PathKey) ast.SourceFileMetaData {
	return ast.SourceFileMetaData{}
}

func (p *objectInterfaceOracleProgram) Options() *core.CompilerOptions {
	return p.options
}

func objectInterfaceNormalizeName(name string) string {
	if len(name) >= 2 && name[0] == 0xFE && name[1] == '@' {
		payload := name[2:]
		separator := strings.LastIndexByte(payload, '@')
		if separator > 0 && separator+1 < len(payload) {
			numeric := true
			for index := separator + 1; index < len(payload); index++ {
				if payload[index] < '0' || payload[index] > '9' {
					numeric = false
					break
				}
			}
			if numeric {
				payload = payload[:separator]
			}
		}
		return "<unique:" + payload + ">"
	}
	return name
}

func objectInterfaceHex(value string) string {
	return fmt.Sprintf("%x", []byte(value))
}

func objectInterfaceFormatDiagnostic(d *ast.Diagnostic, parent *ast.Diagnostic) string {
	args := ""
	if values := d.MessageArgs(); len(values) > 0 {
		args = strings.Join(values, "\x1f")
	}
	related := "-"
	if parent == nil {
		related = fmt.Sprintf("%d", len(d.RelatedInformation()))
	}
	fileFlag := 0
	if d.File() != nil {
		fileFlag = 1
	}
	return fmt.Sprintf(
		"file=%d;pos=%d;end=%d;code=%d;category=%d;key=%s;args=%s;related=%s",
		fileFlag,
		d.Pos(),
		d.End(),
		int64(d.Code()),
		int(d.Category()),
		base64.StdEncoding.EncodeToString([]byte(string(d.MessageKey()))),
		base64.StdEncoding.EncodeToString([]byte(args)),
		related,
	)
}

func newObjectSourceOracleChecker(strictNullChecks bool, file *ast.SourceFile) *Checker {
	options := &core.CompilerOptions{}
	c := &Checker{
		strictNullChecks:           strictNullChecks,
		exactOptionalPropertyTypes: false,
		noImplicitAny:              false,
		useUnknownInCatchVariables: false,
		languageVersion:            core.ScriptTargetESNext,
		moduleKind:                 core.ModuleKindESNext,
		program:                    &objectInterfaceOracleProgram{options: options},
		compilerOptions:            options,
	}
	c.getGlobalPromiseType = func() *Type { return nil }
	c.getGlobalPromiseTypeChecked = func() *Type { return nil }
	c.getGlobalNonNullableTypeAliasOrNil = func() *ast.Symbol { return nil }
	c.getGlobalAwaitedSymbolOrNil = func() *ast.Symbol { return nil }
	c.getGlobalNaNSymbolOrNil = func() *ast.Symbol { return nil }
	c.getGlobalESSymbolConstructorSymbolOrNil = func() *ast.Symbol { return nil }
	c.getGlobalESSymbolConstructorTypeSymbolOrNil = func() *ast.Symbol { return nil }
	c.getGlobalPromiseConstructorSymbolOrNil = func() *ast.Symbol { return nil }
	c.getGlobalNoInferSymbolOrNil = func() *ast.Symbol { return nil }
	initializeObjectPrimitiveOracle(c)
	c.tupleTypes = make(map[CacheHashKey]*Type)
	c.indexedAccessTypes = make(map[CacheHashKey]*Type)
	c.stringMappingTypes = make(map[StringMappingKey]*Type)
	c.uniqueESSymbolTypes = make(map[*ast.Symbol]*Type)
	c.subtypeReductionCache = make(map[CacheHashKey][]*Type)
	c.propertiesTypes = make(map[PropertiesTypesKey]*Type)
	c.cachedSignatures = make(map[CachedSignatureKey]*Signature)
	c.cachedTypes = make(map[CachedTypeKey]*Type)
	c.substitutionTypes = make(map[SubstitutionTypeKey]*Type)
	c.templateLiteralTypes = make(map[CacheHashKey]*Type)
	c.errorTypes = make(map[CacheHashKey]*Type)
	c.unresolvedSymbols = make(map[string]*ast.Symbol)
	c.globals = ast.NewSymbolTable()
	c.argumentsSymbol = c.newSymbol(ast.SymbolFlagsProperty, "arguments")
	c.requireSymbol = c.newSymbol(ast.SymbolFlagsProperty, "require")
	c.unknownSymbol = c.newSymbol(ast.SymbolFlagsProperty, "unknown")
	c.valueSymbolLinks.Get(c.unknownSymbol).resolvedType = c.errorType
	c.initializeClosures()
	c.compareSymbols = c.compareSymbolsWorker
	c.compareTypesAssignable = c.compareTypesAssignableWorker
	c.subtypeRelation = &Relation{}
	c.strictSubtypeRelation = &Relation{}
	c.assignableRelation = &Relation{}
	c.comparableRelation = &Relation{}
	c.identityRelation = &Relation{}
	c.enumRelation = make(map[EnumRelationKey]RelationComparisonResult)
	c.memberLayoutCache = make(map[CacheHashKey]*MemberLayout)
	c.patternForType = make(map[*Type]*ast.Node)
	empty := oracleNewResolvedObject(c)
	c.emptyObjectType = empty
	c.globalObjectType = oracleNewResolvedObject(c)
	c.globalFunctionType = oracleNewResolvedObject(c)
	c.globalCallableFunctionType = oracleNewResolvedObject(c)
	c.globalNewableFunctionType = oracleNewResolvedObject(c)
	c.globalStringType = oracleNewResolvedObject(c)
	c.globalNumberType = oracleNewResolvedObject(c)
	globalBigIntType := oracleNewResolvedObject(c)
	globalESSymbolType := oracleNewResolvedObject(c)
	c.globalBooleanType = oracleNewResolvedObject(c)
	c.getGlobalBigIntType = func() *Type { return globalBigIntType }
	c.getGlobalESSymbolType = func() *Type { return globalESSymbolType }
	c.anyBaseTypeIndexInfo = NewIndexInfo(c.unknownType, c.anyType, false, nil)
	c.resolveName = c.createNameResolver().Resolve
	c.resolveNameForSymbolSuggestion = c.createNameResolverForSuggestion().Resolve
	if file != nil && !ast.IsExternalOrCommonJSModule(file) && file.Locals != nil {
		for _, symbol := range file.Locals.All() {
			c.mergeGlobalSymbol(symbol)
		}
	}
	return c
}

func objectInterfaceParseAndBind(source string, isTsx bool) *ast.SourceFile {
	fileName := tspath.RootedFilePathFromNormalized("/oracle/interface.ts")
	scriptKind := core.ScriptKindTS
	if isTsx {
		fileName = tspath.RootedFilePathFromNormalized("/oracle/interface.tsx")
		scriptKind = core.ScriptKindTSX
	}
	file := parser.ParseSourceFile(ast.SourceFileParseOptions{
		FileName: fileName,
		PathKey:  tspath.CaseSensitive.PathKey(fileName.AsPath()),
	}, source, scriptKind)
	if diagnostics := file.Diagnostics(); len(diagnostics) != 0 {
		panic(fmt.Sprintf("object oracle source has %d parse diagnostics", len(diagnostics)))
	}
	binder.BindSourceFile(file)
	return file
}

func objectInterfaceCandidates(file *ast.SourceFile) []*ast.Node {
	var candidates []*ast.Node
	seen := make(map[*ast.Symbol]bool)
	var visit func(*ast.Node) bool
	visit = func(node *ast.Node) bool {
		if node.Kind == ast.KindInterfaceDeclaration && len(ast.GetExtendsHeritageClauseElements(node)) != 0 {
			if symbol := node.Symbol(); symbol != nil && !seen[symbol] {
				seen[symbol] = true
				candidates = append(candidates, node)
			}
		}
		return node.ForEachChild(visit)
	}
	file.AsNode().ForEachChild(visit)
	return candidates
}

func objectInterfaceDescribeType(c *Checker, t *Type, depth int) string {
	if t == nil {
		return "<nil>"
	}
	var builder strings.Builder
	objectFlags := uint32(t.objectFlags)
	if depth < 2 {
		objectFlags &^= uint32(ObjectFlagsMembersResolved)
	}
	fmt.Fprintf(&builder, "kind=%d;flags=%d;objectFlags=%d", uint8(t.kind), uint32(t.flags), objectFlags)
	if symbol := t.Symbol(); symbol == nil {
		builder.WriteString(";symbol=<nil>")
	} else {
		builder.WriteString(";symbol=")
		builder.WriteString(objectInterfaceHex(objectInterfaceNormalizeName(symbol.Name())))
	}
	if t.objectFlags&ObjectFlagsReference != 0 {
		if target := t.Target(); target != nil && target != t {
			targetObjectFlags := uint32(target.objectFlags)
			if depth < 2 {
				targetObjectFlags &^= uint32(ObjectFlagsMembersResolved)
			}
			fmt.Fprintf(&builder, ";targetKind=%d;targetFlags=%d;targetObjectFlags=%d", uint8(target.kind), uint32(target.flags), targetObjectFlags)
			builder.WriteString(";targetSymbol=")
			if targetSymbol := target.Symbol(); targetSymbol == nil {
				builder.WriteString("<nil>")
			} else {
				builder.WriteString(objectInterfaceHex(objectInterfaceNormalizeName(targetSymbol.Name())))
			}
		}
	}
	var typeArguments []*Type
	if t.objectFlags&ObjectFlagsReference != 0 {
		typeArguments = c.getTypeArguments(t)
	}
	fmt.Fprintf(&builder, ";args=%d", len(typeArguments))
	if depth > 0 {
		for index, argument := range typeArguments {
			fmt.Fprintf(&builder, ";arg%d=%s", index, objectInterfaceDescribeType(c, argument, depth-1))
		}
	}
	if t.flags&TypeFlagsUnionOrIntersection != 0 {
		types := t.Types()
		fmt.Fprintf(&builder, ";constituents=%d", len(types))
		if depth > 0 {
			for index, constituent := range types {
				fmt.Fprintf(&builder, ";c%d=%s", index, objectInterfaceDescribeType(c, constituent, depth-1))
			}
		}
	}
	return builder.String()
}

func runObjectInterfaceObservation(request objectInterfaceRequest) []string {
	var lines []string
	emit := func(key string, value any) {
		lines = append(lines, fmt.Sprintf("%s.%s\t%v", request.Key, key, value))
	}
	file := objectInterfaceParseAndBind(request.Source, request.IsTsx)
	c := newObjectSourceOracleChecker(request.Strict, file)
	candidates := objectInterfaceCandidates(file)
	if request.DeclarationIndex < 0 || request.DeclarationIndex >= len(candidates) {
		panic(fmt.Sprintf("interface declaration index %d not found in %s", request.DeclarationIndex, request.Key))
	}
	declaration := candidates[request.DeclarationIndex]
	symbol := declaration.Symbol()
	declared := c.getDeclaredTypeOfSymbol(symbol)
	data := declared.AsInterfaceType()
	emit("name", objectInterfaceHex(objectInterfaceNormalizeName(symbol.Name())))
	emit("before.baseTypesResolved", oracleObjectBool(data.baseTypesResolved))
	emit("before.reference", oracleObjectBool(declared.objectFlags&ObjectFlagsReference != 0))
	emit("before.membersResolved", oracleObjectBool(declared.objectFlags&ObjectFlagsMembersResolved != 0))
	baseTypes := c.getBaseTypes(declared)
	emit("bases.null", oracleObjectBool(baseTypes == nil))
	emit("bases.count", len(baseTypes))
	emit("after.baseTypesResolved", oracleObjectBool(data.baseTypesResolved))
	emit("after.membersResolved", oracleObjectBool(declared.objectFlags&ObjectFlagsMembersResolved != 0))
	for index, baseType := range baseTypes {
		emit(fmt.Sprintf("base.%d", index), objectInterfaceDescribeType(c, baseType, 2))
	}
	heritage := ast.GetExtendsHeritageClauseElements(declaration)
	emit("heritage.count", len(heritage))
	for index, element := range heritage {
		heredityType := c.getTypeFromTypeNode(element)
		matchedBase := -1
		for baseIndex, baseType := range baseTypes {
			if baseType == heredityType {
				matchedBase = baseIndex
				break
			}
		}
		item := fmt.Sprintf("heritage.%d", index)
		emit(item+".type", objectInterfaceDescribeType(c, heredityType, 2))
		emit(item+".baseIndex", matchedBase)
	}
	repeated := c.getBaseTypes(declared)
	emit("repeat.count", len(repeated))
	count := len(baseTypes)
	if len(repeated) < count {
		count = len(repeated)
	}
	for index := 0; index < count; index++ {
		emit(fmt.Sprintf("repeat.%d.sameIdentity", index), oracleObjectBool(baseTypes[index] == repeated[index]))
	}
	properties := c.getPropertiesOfType(declared)
	emit("properties.null", oracleObjectBool(properties == nil))
	emit("properties.count", len(properties))
	for index, property := range properties {
		item := fmt.Sprintf("properties.%d", index)
		emit(item+".name", objectInterfaceHex(objectInterfaceNormalizeName(property.Name())))
		emit(item+".flags", uint32(property.Flags()))
		emit(item+".checkFlags", uint32(property.CheckFlags()))
	}
	diagnostics := c.diagnostics.GetDiagnostics()
	emit("diagnostics.count", len(diagnostics))
	for index, diagnostic := range diagnostics {
		emit(fmt.Sprintf("diagnostics.%d", index), objectInterfaceFormatDiagnostic(diagnostic, nil))
	}
	return lines
}

func runTSCObjectInterfaceOracle() []string {
	requestsPath := os.Getenv("TSCS_OBJECT_REQUESTS")
	if requestsPath == "" {
		return nil
	}
	data, err := os.ReadFile(requestsPath)
	if err != nil {
		panic(err)
	}
	var requests []objectInterfaceRequest
	if err := json.Unmarshal(data, &requests); err != nil {
		panic(err)
	}
	var lines []string
	for _, request := range requests {
		lines = append(lines, runObjectInterfaceObservation(request)...)
	}
	return lines
}
