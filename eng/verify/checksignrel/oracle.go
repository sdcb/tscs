// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: temporary checker-package overlay used by the TypeScriptCS
// signature-relations verifier to compare against the locked Go relater directly.

package checker

import (
	"fmt"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/jsnum"
)

type signrelParam struct {
	name string
	t    *Type
}

func signrelInitializeChecker(strictFunctionTypes bool) *Checker {
	c := &Checker{
		strictNullChecks:           true,
		exactOptionalPropertyTypes: false,
		strictFunctionTypes:        strictFunctionTypes,
	}
	c.stringLiteralTypes = make(map[string]*Type)
	c.numberLiteralTypes = make(map[jsnum.Number]*Type)
	c.bigintLiteralTypes = make(map[jsnum.PseudoBigInt]*Type)
	c.enumLiteralTypes = make(map[EnumLiteralKey]*Type)
	c.enumNaNLiteralTypes = make(map[*ast.Symbol]*Type)
	c.unionTypes = make(map[CacheHashKey]*Type)
	c.unionOfUnionTypes = make(map[UnionOfUnionKey]*Type)
	c.intersectionTypes = make(map[CacheHashKey]*Type)
	c.tupleTypes = make(map[CacheHashKey]*Type)
	c.cachedSignatures = make(map[CachedSignatureKey]*Signature)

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

	c.noTypePredicate = NewTypePredicate(
		TypePredicateKindIdentifier,
		"<<unresolved>>",
		0,
		c.anyType,
	)
	c.emptyGenericType = c.newObjectType(ObjectFlagsAnonymous, nil)
	c.emptyObjectType = c.anyType
	var sentinelType *Type = c.anyType
	c.globalStringType = sentinelType
	c.globalNumberType = sentinelType
	c.globalBooleanType = sentinelType
	c.globalObjectType = sentinelType
	c.getGlobalESSymbolType = func() *Type { return c.anyType }
	c.getGlobalBigIntType = func() *Type { return c.anyType }
	c.getGlobalNonNullableTypeAliasOrNil = func() *ast.Symbol { return nil }
	c.globalArrayType = c.newObjectType(ObjectFlagsInterface, nil)
	signrelInitializeArrayTarget(c, c.globalArrayType)
	c.globalReadonlyArrayType = c.newObjectType(ObjectFlagsInterface, nil)
	signrelInitializeArrayTarget(c, c.globalReadonlyArrayType)
	c.anyArrayType = c.createTypeFromGenericGlobalType(c.globalArrayType, []*Type{c.anyType})
	c.anyReadonlyArrayType = c.createTypeFromGenericGlobalType(c.globalReadonlyArrayType, []*Type{c.anyType})
	c.compilerOptions = &core.CompilerOptions{}
	c.globals = ast.NewSymbolTable()
	c.compareSymbols = c.compareSymbolsWorker
	c.couldContainTypeVariables = c.couldContainTypeVariablesWorker
	c.initializeClosures()
	c.subtypeRelation = &Relation{}
	c.strictSubtypeRelation = &Relation{}
	c.assignableRelation = &Relation{}
	c.comparableRelation = &Relation{}
	c.identityRelation = &Relation{}
	return c
}

func signrelInitializeArrayTarget(c *Checker, target *Type) {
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

// RunCheckSignRelOracle emits the upstream signature-relation transcript.
func RunCheckSignRelOracle() []string {
	lines := make([]string, 0, 700)
	signrelEmitMode(&lines, "loose", false)
	signrelEmitMode(&lines, "strict", true)
	return lines
}

func signrelEmitMode(lines *[]string, modeName string, strictFunctionTypes bool) {
	c := signrelInitializeChecker(strictFunctionTypes)
	factory := ast.NewNodeFactory(ast.NodeFactoryHooks{})
	anyType := c.anyType
	unknownType := c.unknownType
	stringType := c.stringType
	numberType := c.numberType
	voidType := c.voidType
	neverType := c.neverType
	undefinedType := c.undefinedType
	stringNumber := c.getUnionType([]*Type{stringType, numberType})
	stringUndefined := c.getUnionType([]*Type{stringType, undefinedType})
	stringArray := c.createTypeReference(c.globalArrayType, []*Type{stringType})
	numberArray := c.createTypeReference(c.globalArrayType, []*Type{numberType})
	anyArray := c.anyArrayType
	neverArray := c.createTypeReference(c.globalArrayType, []*Type{neverType})

	emit := func(key string, value any) {
		*lines = append(*lines, fmt.Sprintf("signrel.%s.%s\t%v", modeName, key, value))
	}

	makeSymbol := func(name string, resolvedType *Type) *ast.Symbol {
		symbol := ast.NewSymbol()
		symbol.SetName(name)
		symbol.SetFlags(ast.SymbolFlagsFunctionScopedVariable)
		c.valueSymbolLinks.Get(symbol).resolvedType = resolvedType
		return symbol
	}

	make := func(
		returnType *Type,
		params []signrelParam,
		minArgumentCount int,
		rest bool,
		thisType *Type,
		flags SignatureFlags,
		declaration *ast.Node,
		typeParameters []*Type,
	) *Signature {
		var parameterSymbols []*ast.Symbol
		if len(params) != 0 {
			parameterSymbols = make([]*ast.Symbol, len(params))
			for index, parameter := range params {
				parameterSymbols[index] = makeSymbol(parameter.name, parameter.t)
			}
		}
		var thisSymbol *ast.Symbol
		if thisType != nil {
			thisSymbol = makeSymbol("this", thisType)
		}
		if rest {
			flags |= SignatureFlagsHasRestParameter
		}
		return c.newSignature(
			flags,
			declaration,
			typeParameters,
			thisSymbol,
			parameterSymbols,
			returnType,
			nil,
			minArgumentCount,
		)
	}

	callable := func(calls []*Signature, constructs []*Signature, flags ObjectFlags, symbol *ast.Symbol) *Type {
		type_ := c.newObjectType(flags, symbol)
		c.setStructuredTypeMembers(type_, nil, calls, constructs, nil)
		return type_
	}

	declaration := func(flags ast.ModifierFlags) *ast.Node {
		list := &ast.ModifierList{ModifierFlags: flags}
		return factory.NewConstructorTypeNode(list, nil, nil, nil)
	}

	makeTypeParameter := func(constraint *Type, defaultType *Type) *Type {
		parameter := c.newTypeParameter(nil)
		parameter.AsTypeParameter().constraint = constraint
		parameter.AsTypeParameter().resolvedDefaultType = defaultType
		return parameter
	}

	callStringVoid := make(voidType, []signrelParam{{"a", stringType}}, 1, false, nil, SignatureFlagsNone, nil, nil)
	callStringVoidB := make(voidType, []signrelParam{{"b", stringType}}, 1, false, nil, SignatureFlagsNone, nil, nil)
	callNumberVoid := make(voidType, []signrelParam{{"a", numberType}}, 1, false, nil, SignatureFlagsNone, nil, nil)
	callStringNumberVoid := make(voidType, []signrelParam{{"a", stringNumber}}, 1, false, nil, SignatureFlagsNone, nil, nil)
	callStringUndefinedVoid := make(voidType, []signrelParam{{"a", stringUndefined}}, 1, false, nil, SignatureFlagsNone, nil, nil)
	callOptionalStringUndefinedVoid := make(voidType, []signrelParam{{"a", stringUndefined}}, 0, false, nil, SignatureFlagsNone, nil, nil)
	callStringString := make(stringType, []signrelParam{{"x", stringType}}, 1, false, nil, SignatureFlagsNone, nil, nil)
	callStringNumber := make(numberType, []signrelParam{{"x", stringType}}, 1, false, nil, SignatureFlagsNone, nil, nil)
	callRestString := make(voidType, []signrelParam{{"args", stringArray}}, 0, true, nil, SignatureFlagsNone, nil, nil)
	callRestNumber := make(voidType, []signrelParam{{"args", numberArray}}, 0, true, nil, SignatureFlagsNone, nil, nil)
	callRestAny := make(voidType, []signrelParam{{"args", anyArray}}, 0, true, nil, SignatureFlagsNone, nil, nil)
	topUnknown := make(unknownType, []signrelParam{{"args", anyArray}}, 0, true, nil, SignatureFlagsNone, nil, nil)
	topAnyNever := make(anyType, []signrelParam{{"args", neverArray}}, 0, true, nil, SignatureFlagsNone, nil, nil)
	thisString := make(voidType, []signrelParam{{"x", stringType}}, 1, false, stringType, SignatureFlagsNone, nil, nil)
	thisStringNumber := make(voidType, []signrelParam{{"x", stringType}}, 1, false, stringNumber, SignatureFlagsNone, nil, nil)
	thisNumber := make(voidType, []signrelParam{{"x", stringType}}, 1, false, numberType, SignatureFlagsNone, nil, nil)
	methodDeclaration := factory.NewMethodSignatureDeclaration(nil, factory.NewIdentifier("m"), nil, nil, nil, nil)
	methodStringNumberVoid := make(voidType, []signrelParam{{"a", stringNumber}}, 1, false, nil, SignatureFlagsNone, methodDeclaration, nil)

	cbString := callable([]*Signature{callStringVoid}, nil, ObjectFlagsAnonymous, nil)
	cbStringNumber := callable([]*Signature{callStringNumberVoid}, nil, ObjectFlagsAnonymous, nil)
	outerCbString := make(voidType, []signrelParam{{"cb", cbString}}, 1, false, nil, SignatureFlagsNone, nil, nil)
	outerCbStringNumber := make(voidType, []signrelParam{{"cb", cbStringNumber}}, 1, false, nil, SignatureFlagsNone, nil, nil)

	callString := callable([]*Signature{callStringVoid}, nil, ObjectFlagsAnonymous, nil)
	callStringB := callable([]*Signature{callStringVoidB}, nil, ObjectFlagsAnonymous, nil)
	callNumber := callable([]*Signature{callNumberVoid}, nil, ObjectFlagsAnonymous, nil)
	callStringUndefined := callable([]*Signature{callStringUndefinedVoid}, nil, ObjectFlagsAnonymous, nil)
	callOptionalStringUndefined := callable([]*Signature{callOptionalStringUndefinedVoid}, nil, ObjectFlagsAnonymous, nil)
	callReturnString := callable([]*Signature{callStringString}, nil, ObjectFlagsAnonymous, nil)
	callReturnNumber := callable([]*Signature{callStringNumber}, nil, ObjectFlagsAnonymous, nil)
	callRestStringObj := callable([]*Signature{callRestString}, nil, ObjectFlagsAnonymous, nil)
	callRestNumberObj := callable([]*Signature{callRestNumber}, nil, ObjectFlagsAnonymous, nil)
	callRestAnyObj := callable([]*Signature{callRestAny}, nil, ObjectFlagsAnonymous, nil)
	topUnknownObj := callable([]*Signature{topUnknown}, nil, ObjectFlagsAnonymous, nil)
	topAnyNeverObj := callable([]*Signature{topAnyNever}, nil, ObjectFlagsAnonymous, nil)
	thisStringObj := callable([]*Signature{thisString}, nil, ObjectFlagsAnonymous, nil)
	thisStringNumberObj := callable([]*Signature{thisStringNumber}, nil, ObjectFlagsAnonymous, nil)
	thisNumberObj := callable([]*Signature{thisNumber}, nil, ObjectFlagsAnonymous, nil)
	methodStringNumberObj := callable([]*Signature{methodStringNumberVoid}, nil, ObjectFlagsAnonymous, nil)
	outerCbStringObj := callable([]*Signature{outerCbString}, nil, ObjectFlagsAnonymous, nil)
	outerCbStringNumberObj := callable([]*Signature{outerCbStringNumber}, nil, ObjectFlagsAnonymous, nil)
	overloadStringNumberObj := callable([]*Signature{callStringVoid, callNumberVoid}, nil, ObjectFlagsAnonymous, nil)
	overloadNumberStringObj := callable([]*Signature{callNumberVoid, callStringVoid}, nil, ObjectFlagsAnonymous, nil)
	emptyObj := callable(nil, nil, ObjectFlagsAnonymous, nil)

	ctorPublic := callable(nil, []*Signature{make(stringType, []signrelParam{{"x", stringType}}, 1, false, nil, SignatureFlagsConstruct, declaration(ast.ModifierFlagsPublic), nil)}, ObjectFlagsAnonymous, nil)
	ctorProtected := callable(nil, []*Signature{make(stringType, []signrelParam{{"x", stringType}}, 1, false, nil, SignatureFlagsConstruct, declaration(ast.ModifierFlagsProtected), nil)}, ObjectFlagsAnonymous, nil)
	ctorPrivate := callable(nil, []*Signature{make(stringType, []signrelParam{{"x", stringType}}, 1, false, nil, SignatureFlagsConstruct, declaration(ast.ModifierFlagsPrivate), nil)}, ObjectFlagsAnonymous, nil)
	ctorProtectedB := callable(nil, []*Signature{make(stringType, []signrelParam{{"x", stringType}}, 1, false, nil, SignatureFlagsConstruct, declaration(ast.ModifierFlagsProtected), nil)}, ObjectFlagsAnonymous, nil)
	ctorPrivateB := callable(nil, []*Signature{make(stringType, []signrelParam{{"x", stringType}}, 1, false, nil, SignatureFlagsConstruct, declaration(ast.ModifierFlagsPrivate), nil)}, ObjectFlagsAnonymous, nil)
	ctorAbstract := callable(nil, []*Signature{make(stringType, []signrelParam{{"x", stringType}}, 1, false, nil, SignatureFlagsConstruct|SignatureFlagsAbstract, declaration(ast.ModifierFlagsAbstract), nil)}, ObjectFlagsAnonymous, nil)

	instantiatedSymbol := ast.NewSymbol()
	instantiatedSymbol.SetName("Instantiated")
	instantiatedA := callable([]*Signature{callStringVoid}, nil, ObjectFlagsAnonymous|ObjectFlagsInstantiated, instantiatedSymbol)
	instantiatedB := callable([]*Signature{callStringVoidB}, nil, ObjectFlagsAnonymous|ObjectFlagsInstantiated, instantiatedSymbol)

	typeParamT := makeTypeParameter(nil, nil)
	typeParamU := makeTypeParameter(nil, nil)
	typeParamV := makeTypeParameter(nil, nil)
	genericIdT := callable([]*Signature{make(typeParamT, []signrelParam{{"x", typeParamT}}, 1, false, nil, SignatureFlagsNone, nil, []*Type{typeParamT})}, nil, ObjectFlagsAnonymous, nil)
	genericIdU := callable([]*Signature{make(typeParamU, []signrelParam{{"x", typeParamU}}, 1, false, nil, SignatureFlagsNone, nil, []*Type{typeParamU})}, nil, ObjectFlagsAnonymous, nil)
	genericTwoParams := callable([]*Signature{make(typeParamT, []signrelParam{{"x", typeParamT}}, 1, false, nil, SignatureFlagsNone, nil, []*Type{typeParamT, typeParamV})}, nil, ObjectFlagsAnonymous, nil)
	fixedStringToString := callable([]*Signature{make(stringType, []signrelParam{{"x", stringType}}, 1, false, nil, SignatureFlagsNone, nil, nil)}, nil, ObjectFlagsAnonymous, nil)
	fixedStringToNumber := callable([]*Signature{make(numberType, []signrelParam{{"x", stringType}}, 1, false, nil, SignatureFlagsNone, nil, nil)}, nil, ObjectFlagsAnonymous, nil)

	constrainedString := makeTypeParameter(stringType, nil)
	constrainedNumber := makeTypeParameter(numberType, nil)
	constrainedStringB := makeTypeParameter(stringType, nil)
	genericConstraintString := callable([]*Signature{make(constrainedString, []signrelParam{{"x", constrainedString}}, 1, false, nil, SignatureFlagsNone, nil, []*Type{constrainedString})}, nil, ObjectFlagsAnonymous, nil)
	genericConstraintNumber := callable([]*Signature{make(constrainedNumber, []signrelParam{{"x", constrainedNumber}}, 1, false, nil, SignatureFlagsNone, nil, []*Type{constrainedNumber})}, nil, ObjectFlagsAnonymous, nil)
	genericConstraintStringB := callable([]*Signature{make(constrainedStringB, []signrelParam{{"x", constrainedStringB}}, 1, false, nil, SignatureFlagsNone, nil, []*Type{constrainedStringB})}, nil, ObjectFlagsAnonymous, nil)

	defaultString := makeTypeParameter(nil, stringType)
	defaultNumber := makeTypeParameter(nil, numberType)
	defaultStringB := makeTypeParameter(nil, stringType)
	genericDefaultString := callable([]*Signature{make(defaultString, []signrelParam{{"x", defaultString}}, 1, false, nil, SignatureFlagsNone, nil, []*Type{defaultString})}, nil, ObjectFlagsAnonymous, nil)
	genericDefaultNumber := callable([]*Signature{make(defaultNumber, []signrelParam{{"x", defaultNumber}}, 1, false, nil, SignatureFlagsNone, nil, []*Type{defaultNumber})}, nil, ObjectFlagsAnonymous, nil)
	genericDefaultStringB := callable([]*Signature{make(defaultStringB, []signrelParam{{"x", defaultStringB}}, 1, false, nil, SignatureFlagsNone, nil, []*Type{defaultStringB})}, nil, ObjectFlagsAnonymous, nil)

	c.anyFunctionType = c.newObjectType(ObjectFlagsAnonymous, nil)
	c.setStructuredTypeMembers(c.anyFunctionType, nil, nil, nil, nil)
	anyFunctionType := c.anyFunctionType

	relate := func(name string, source *Type, target *Type) {
		emit(name+".assignable", c.isTypeAssignableTo(source, target))
		emit(name+".subtype", c.isTypeSubtypeOf(source, target))
		emit(name+".strictSubtype", c.isTypeStrictSubtypeOf(source, target))
		emit(name+".identity", c.isTypeIdenticalTo(source, target))
		emit(name+".comparable", c.isTypeComparableTo(source, target))
		emit(name+".cacheAssignable", c.assignableRelation.size())
		emit(name+".cacheSubtype", c.subtypeRelation.size())
		emit(name+".cacheStrictSubtype", c.strictSubtypeRelation.size())
	}

	relate("contravariance.same", callString, callStringB)
	relate("contravariance.widenSource", callStringUndefined, callString)
	relate("contravariance.narrowSource", callString, callStringUndefined)
	relate("contravariance.different", callNumber, callString)
	relate("return.voidTarget", callReturnNumber, callString)
	relate("return.covariant", callReturnString, callReturnString)
	relate("return.incompatible", callReturnString, callReturnNumber)
	relate("return.reverseIncompatible", callReturnNumber, callReturnString)
	relate("this.narrowSource", thisStringObj, thisStringNumberObj)
	relate("this.widenSource", thisStringNumberObj, thisStringObj)
	relate("this.incompatible", thisNumberObj, thisStringObj)
	relate("method.bivariant", callString, methodStringNumberObj)
	relate("callback.strictSource", outerCbStringObj, outerCbStringNumberObj)
	relate("callback.strictTarget", outerCbStringNumberObj, outerCbStringObj)
	relate("rest.toRequired", callRestStringObj, callString)
	relate("rest.different", callRestStringObj, callRestNumberObj)
	relate("rest.toAny", callRestStringObj, callRestAnyObj)
	relate("optional.requiredToOptional", callStringUndefined, callOptionalStringUndefined)
	relate("optional.optionalToRequired", callOptionalStringUndefined, callStringUndefined)
	relate("optional.toPlainString", callOptionalStringUndefined, callString)
	relate("top.regularToTop", callString, topUnknownObj)
	relate("top.topToRegular", topUnknownObj, callString)
	relate("top.topToTop", topUnknownObj, topAnyNeverObj)
	relate("wildcard.source", anyFunctionType, callString)
	relate("wildcard.target", callString, anyFunctionType)
	relate("wildcard.identity", anyFunctionType, anyFunctionType)
	relate("overload.sourceTwoTargetOne", overloadStringNumberObj, callString)
	relate("overload.sourceOneTargetTwo", callString, overloadStringNumberObj)
	relate("overload.reordered", overloadStringNumberObj, overloadNumberStringObj)
	relate("empty.sourceToCallable", emptyObj, callString)
	relate("empty.callableToSource", callString, emptyObj)
	relate("construct.concreteToAbstract", ctorPublic, ctorAbstract)
	relate("construct.abstractToConcrete", ctorAbstract, ctorPublic)
	relate("construct.publicToPublic", ctorPublic, callable(nil, []*Signature{make(stringType, []signrelParam{{"x", stringType}}, 1, false, nil, SignatureFlagsConstruct, declaration(ast.ModifierFlagsPublic), nil)}, ObjectFlagsAnonymous, nil))
	relate("construct.publicToProtected", ctorPublic, ctorProtected)
	relate("construct.protectedToPublic", ctorProtected, ctorPublic)
	relate("construct.privateToPublic", ctorPrivate, ctorPublic)
	relate("construct.publicToPrivate", ctorPublic, ctorPrivate)
	relate("construct.protectedToPrivate", ctorProtected, ctorPrivate)
	relate("construct.privateToPrivate", ctorPrivate, ctorPrivateB)
	relate("construct.protectedToProtected", ctorProtected, ctorProtectedB)
	relate("construct.callToConstruct", callString, ctorPublic)
	relate("construct.constructToCall", ctorPublic, callString)
	relate("instantiated.pairwise", instantiatedA, instantiatedB)
	relate("generic.contextual", genericIdT, genericIdU)
	relate("generic.toFixedString", genericIdT, fixedStringToString)
	relate("generic.toFixedNumber", genericIdT, fixedStringToNumber)
	relate("generic.sameTypeParameterIdentity", genericIdT, genericIdT)
	relate("generic.constraintsMismatch", genericConstraintString, genericConstraintNumber)
	relate("generic.constraintsMatch", genericConstraintString, genericConstraintStringB)
	relate("generic.defaultsMismatch", genericDefaultString, genericDefaultNumber)
	relate("generic.defaultsMatch", genericDefaultString, genericDefaultStringB)
	relate("generic.typeParameterArityMismatch", genericIdT, genericTwoParams)

	emit("cache.assignable", c.assignableRelation.size())
	emit("cache.subtype", c.subtypeRelation.size())
	emit("cache.strictSubtype", c.strictSubtypeRelation.size())
	emit("cache.identity", c.identityRelation.size())
	emit("cache.comparable", c.comparableRelation.size())
	emit("cache.reliability", uint32(c.reliabilityFlags))
}
