// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: temporary checker-package overlay used by the
// TypeScriptCS structured-relations verifier to compare against the locked Go
// relater for class, interface, and generic-object comparisons.

package checker

import (
	"fmt"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/jsnum"
)

func checkStructRelInitializeChecker() *Checker {
	c := &Checker{
		strictNullChecks:           true,
		exactOptionalPropertyTypes: false,
		strictFunctionTypes:        true,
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
	checkStructRelInitializeArrayTarget(c, c.globalArrayType)
	c.globalReadonlyArrayType = c.newObjectType(ObjectFlagsInterface, nil)
	checkStructRelInitializeArrayTarget(c, c.globalReadonlyArrayType)
	c.anyArrayType = c.createTypeFromGenericGlobalType(c.globalArrayType, []*Type{c.anyType})
	c.anyReadonlyArrayType = c.createTypeFromGenericGlobalType(c.globalReadonlyArrayType, []*Type{c.anyType})
	c.compilerOptions = &core.CompilerOptions{}
	c.globals = ast.NewSymbolTable()
	c.compareSymbols = c.compareSymbolsWorker
	c.couldContainTypeVariables = c.couldContainTypeVariablesWorker
	c.initializeClosures()
	c.reportUnreliableMapper = newFunctionTypeMapper(c.reportUnreliableWorker)
	c.reportUnmeasurableMapper = newFunctionTypeMapper(c.reportUnmeasurableWorker)
	c.subtypeRelation = &Relation{}
	c.strictSubtypeRelation = &Relation{}
	c.assignableRelation = &Relation{}
	c.comparableRelation = &Relation{}
	c.identityRelation = &Relation{}
	return c
}

func checkStructRelInitializeArrayTarget(c *Checker, target *Type) {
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

type checkStructRelPropertySpec struct {
	name      string
	type_     *Type
	optional  bool
	readonly  bool
	private   bool
	protected bool
}

type checkStructRelTypeParameterSpec struct {
	name      string
	modifiers ast.ModifierFlags
	constraint *Type
}

func checkStructRelMakeTarget(
	c *Checker,
	factory *ast.NodeFactory,
	arena *ast.SymbolExtraArena,
	name string,
	isClass bool,
	parameterSpecs []checkStructRelTypeParameterSpec,
	propertySpecs []checkStructRelPropertySpec,
) *Type {
	typeParameters := make([]*Type, len(parameterSpecs))
	for index, spec := range parameterSpecs {
		parameterSymbol := ast.NewSymbol()
		parameterSymbol.SetFlags(ast.SymbolFlagsTypeParameter)
		parameterSymbol.SetName(spec.name)
		if spec.modifiers != 0 {
			declaration := factory.NewTypeParameterDeclaration(
				&ast.ModifierList{ModifierFlags: spec.modifiers},
				factory.NewIdentifier(spec.name),
				nil,
				nil,
				nil,
			)
			declaration.Parent = factory.NewTypeReferenceNode(factory.NewIdentifier("synthetic"), nil)
			parameterSymbol.SetDeclarations([]*ast.Node{declaration})
			parameterSymbol.SetValueDeclaration(declaration)
		}
		parameterType := c.newTypeParameter(parameterSymbol)
		parameterType.AsTypeParameter().constraint = spec.constraint
		typeParameters[index] = parameterType
	}

	containerSymbol := ast.NewSymbol()
	if isClass {
		containerSymbol.SetFlags(ast.SymbolFlagsClass)
	} else {
		containerSymbol.SetFlags(ast.SymbolFlagsInterface)
	}
	containerSymbol.SetName(name)
	hasReference := isClass || len(typeParameters) != 0
	var objectFlags ObjectFlags
	if isClass {
		objectFlags = ObjectFlagsClass | ObjectFlagsReference
	} else if hasReference {
		objectFlags = ObjectFlagsInterface | ObjectFlagsReference
	} else {
		objectFlags = ObjectFlagsInterface
	}
	t := c.newObjectType(objectFlags, containerSymbol)
	members := ast.NewSymbolTable()
	for _, spec := range propertySpecs {
		var modifiers ast.ModifierFlags
		if spec.readonly {
			modifiers |= ast.ModifierFlagsReadonly
		}
		if spec.private {
			modifiers |= ast.ModifierFlagsPrivate
		}
		if spec.protected {
			modifiers |= ast.ModifierFlagsProtected
		}
		var modifierList *ast.ModifierList
		if modifiers != 0 {
			modifierList = &ast.ModifierList{ModifierFlags: modifiers}
		}
		var declaration *ast.Node
		if isClass {
			declaration = factory.NewPropertyDeclaration(
				modifierList,
				factory.NewIdentifier(spec.name),
				nil,
				nil,
				nil,
			)
		} else {
			declaration = factory.NewPropertySignatureDeclaration(
				modifierList,
				factory.NewIdentifier(spec.name),
				nil,
				nil,
				nil,
			)
		}
		property := ast.NewSymbol()
		propertyFlags := ast.SymbolFlagsProperty
		if spec.optional {
			propertyFlags |= ast.SymbolFlagsOptional
		}
		property.SetFlags(propertyFlags)
		property.SetName(spec.name)
		property.SetParent(containerSymbol)
		property.SetDeclarations([]*ast.Node{declaration})
		property.SetValueDeclaration(declaration)
		propertyType := spec.type_
		if spec.optional {
			propertyType = c.getUnionType([]*Type{spec.type_, c.undefinedOrMissingType})
		}
		c.valueSymbolLinks.Get(property).resolvedType = propertyType
		members.Set(spec.name, property)
	}

	containerSymbol.SetMembers(members, arena)
	data := t.AsInterfaceType()
	if hasReference {
		thisType := c.newTypeParameter(nil)
		thisType.AsTypeParameter().isThisType = true
		thisType.AsTypeParameter().constraint = t
		allTypeParameters := make([]*Type, 0, len(typeParameters)+1)
		allTypeParameters = append(allTypeParameters, typeParameters...)
		allTypeParameters = append(allTypeParameters, thisType)
		data.allTypeParameters = allTypeParameters
		data.outerTypeParameterCount = 0
		data.thisType = thisType
		data.target = t
		data.resolvedTypeArguments = typeParameters
		data.instantiations = map[CacheHashKey]*Type{
			getTypeListKey(typeParameters): t,
		}
		data.declaredMembersResolved = true
		data.declaredMembers = members
		data.baseTypesResolved = true
	} else {
		c.setStructuredTypeMembers(t, members, nil, nil, nil)
	}

	c.declaredTypeLinks.Get(containerSymbol).declaredType = t
	return t
}

func checkStructRelMakeGenericWithTypes(
	c *Checker,
	factory *ast.NodeFactory,
	arena *ast.SymbolExtraArena,
	name string,
	isClass bool,
	typeParameters []*Type,
	propertySpecs []checkStructRelPropertySpec,
) *Type {
	containerSymbol := ast.NewSymbol()
	if isClass {
		containerSymbol.SetFlags(ast.SymbolFlagsClass)
	} else {
		containerSymbol.SetFlags(ast.SymbolFlagsInterface)
	}
	containerSymbol.SetName(name)
	objectFlags := ObjectFlagsInterface | ObjectFlagsReference
	if isClass {
		objectFlags = ObjectFlagsClass | ObjectFlagsReference
	}
	t := c.newObjectType(objectFlags, containerSymbol)
	members := ast.NewSymbolTable()
	for _, spec := range propertySpecs {
		var declaration *ast.Node
		if isClass {
			declaration = factory.NewPropertyDeclaration(nil, factory.NewIdentifier(spec.name), nil, nil, nil)
		} else {
			declaration = factory.NewPropertySignatureDeclaration(nil, factory.NewIdentifier(spec.name), nil, nil, nil)
		}
		property := ast.NewSymbol()
		property.SetFlags(ast.SymbolFlagsProperty)
		property.SetName(spec.name)
		property.SetParent(containerSymbol)
		property.SetDeclarations([]*ast.Node{declaration})
		property.SetValueDeclaration(declaration)
		c.valueSymbolLinks.Get(property).resolvedType = spec.type_
		members.Set(spec.name, property)
	}

	containerSymbol.SetMembers(members, arena)
	data := t.AsInterfaceType()
	thisType := c.newTypeParameter(nil)
	thisType.AsTypeParameter().isThisType = true
	thisType.AsTypeParameter().constraint = t
	allTypeParameters := make([]*Type, 0, len(typeParameters)+1)
	allTypeParameters = append(allTypeParameters, typeParameters...)
	allTypeParameters = append(allTypeParameters, thisType)
	data.allTypeParameters = allTypeParameters
	data.outerTypeParameterCount = 0
	data.thisType = thisType
	data.target = t
	data.resolvedTypeArguments = typeParameters
	data.instantiations = map[CacheHashKey]*Type{
		getTypeListKey(typeParameters): t,
	}
	data.declaredMembersResolved = true
	data.declaredMembers = members
	data.baseTypesResolved = true
	c.declaredTypeLinks.Get(containerSymbol).declaredType = t
	return t
}

func checkStructRelSetSinglePropertyType(c *Checker, symbol *ast.Symbol, propertyType *Type) {
	members := symbol.Members()
	if members == nil {
		panic("synthetic generic interface has no member table")
	}
	property := members.Get("value")
	if property == nil {
		property = members.Get("item")
	}
	if property == nil {
		panic("synthetic generic interface has no value property")
	}
	c.valueSymbolLinks.Get(property).resolvedType = propertyType
}

func checkStructRelMakeTypeParameter(
	c *Checker,
	factory *ast.NodeFactory,
	name string,
	constraint *Type,
) *Type {
	symbol := ast.NewSymbol()
	symbol.SetFlags(ast.SymbolFlagsTypeParameter)
	symbol.SetName(name)
	declaration := factory.NewTypeParameterDeclaration(nil, factory.NewIdentifier(name), nil, nil, nil)
	declaration.Parent = factory.NewTypeReferenceNode(factory.NewIdentifier("synthetic"), nil)
	symbol.SetDeclarations([]*ast.Node{declaration})
	symbol.SetValueDeclaration(declaration)
	parameter := c.newTypeParameter(symbol)
	parameter.AsTypeParameter().constraint = constraint
	return parameter
}

// RunCheckStructRelOracle emits the upstream class/interface/generic relation transcript.
func RunCheckStructRelOracle() []string {
	lines := make([]string, 0, 900)
	c := checkStructRelInitializeChecker()
	factory := ast.NewNodeFactory(ast.NodeFactoryHooks{})
	arena := &ast.SymbolExtraArena{}
	anyType := c.anyType
	unknownType := c.unknownType
	neverType := c.neverType
	stringType := c.stringType
	numberType := c.numberType

	emit := func(key string, value any) {
		lines = append(lines, fmt.Sprintf("structrel.%s\t%v", key, value))
	}
	makeInterface := func(name string, properties []checkStructRelPropertySpec, parameters ...checkStructRelTypeParameterSpec) *Type {
		return checkStructRelMakeTarget(c, factory, arena, name, false, parameters, properties)
	}
	makeClass := func(name string, properties []checkStructRelPropertySpec, parameters ...checkStructRelTypeParameterSpec) *Type {
		return checkStructRelMakeTarget(c, factory, arena, name, true, parameters, properties)
	}

	named := makeInterface("Named", []checkStructRelPropertySpec{{name: "name", type_: stringType}})
	point := makeInterface("Point", []checkStructRelPropertySpec{{name: "x", type_: numberType}, {name: "y", type_: numberType}})
	xOnly := makeInterface("XOnly", []checkStructRelPropertySpec{{name: "x", type_: numberType}})
	xString := makeInterface("XString", []checkStructRelPropertySpec{{name: "x", type_: stringType}})
	optionalX := makeInterface("OptionalX", []checkStructRelPropertySpec{{name: "x", type_: numberType, optional: true}})
	readonlyX := makeInterface("ReadonlyX", []checkStructRelPropertySpec{{name: "x", type_: numberType, readonly: true}})
	labeled := makeInterface("Labeled", []checkStructRelPropertySpec{{name: "label", type_: stringType}})
	valueNumber := makeInterface("ValueNumber", []checkStructRelPropertySpec{{name: "value", type_: numberType}})
	valueString := makeInterface("ValueString", []checkStructRelPropertySpec{{name: "value", type_: stringType}})

	privateA := makeClass("PrivateA", []checkStructRelPropertySpec{
		{name: "x", type_: numberType, private: true},
		{name: "label", type_: stringType},
	})
	privateB := makeClass("PrivateB", []checkStructRelPropertySpec{
		{name: "x", type_: numberType, private: true},
		{name: "label", type_: stringType},
	})
	readonlyClass := makeClass("ReadonlyClass", []checkStructRelPropertySpec{{name: "x", type_: numberType, readonly: true}})
	constructorPoint := makeClass("ConstructorPoint", []checkStructRelPropertySpec{{name: "x", type_: numberType}, {name: "y", type_: numberType}})
	requiredClass := makeClass("RequiredClass", []checkStructRelPropertySpec{{name: "x", type_: numberType}})

	box := makeInterface("Box", []checkStructRelPropertySpec{{name: "value"}}, checkStructRelTypeParameterSpec{name: "T"})
	boxParameter := box.AsInterfaceType().TypeParameters()[0]
	checkStructRelSetSinglePropertyType(c, box.Symbol(), boxParameter)

	wrapper := makeInterface("Wrapper", []checkStructRelPropertySpec{{name: "value"}}, checkStructRelTypeParameterSpec{name: "T"})
	wrapperParameter := wrapper.AsInterfaceType().TypeParameters()[0]
	checkStructRelSetSinglePropertyType(c, wrapper.Symbol(), wrapperParameter)

	writer := makeInterface("Writer", []checkStructRelPropertySpec{{name: "value"}}, checkStructRelTypeParameterSpec{name: "T", modifiers: ast.ModifierFlagsIn})
	writerParameter := writer.AsInterfaceType().TypeParameters()[0]
	checkStructRelSetSinglePropertyType(c, writer.Symbol(), writerParameter)

	inOut := makeInterface("InOut", []checkStructRelPropertySpec{{name: "value"}}, checkStructRelTypeParameterSpec{name: "T", modifiers: ast.ModifierFlagsIn | ast.ModifierFlagsOut})
	inOutParameter := inOut.AsInterfaceType().TypeParameters()[0]
	checkStructRelSetSinglePropertyType(c, inOut.Symbol(), inOutParameter)

	phantom := makeInterface("Phantom", []checkStructRelPropertySpec{{name: "tag", type_: stringType}}, checkStructRelTypeParameterSpec{name: "T"})

	boxTarget := box
	nestedParameter := c.newTypeParameter(nil)
	nestedBox := c.createTypeReference(boxTarget, []*Type{nestedParameter})
	nested := checkStructRelMakeGenericWithTypes(
		c,
		factory,
		arena,
		"Nested",
		false,
		[]*Type{nestedParameter},
		[]checkStructRelPropertySpec{{name: "inner", type_: nestedBox}},
	)

	reads := makeInterface("Reads", []checkStructRelPropertySpec{{name: "item"}}, checkStructRelTypeParameterSpec{name: "T", constraint: point})
	readsParameter := reads.AsInterfaceType().TypeParameters()[0]
	checkStructRelSetSinglePropertyType(c, reads.Symbol(), readsParameter)

	genericClass := makeClass("GenericClass", []checkStructRelPropertySpec{{name: "value"}}, checkStructRelTypeParameterSpec{name: "T"})
	genericClassParameter := genericClass.AsInterfaceType().TypeParameters()[0]
	checkStructRelSetSinglePropertyType(c, genericClass.Symbol(), genericClassParameter)

	aliasTarget := makeInterface("Alias", nil, checkStructRelTypeParameterSpec{name: "T"})
	aliasParameter := aliasTarget.AsInterfaceType().TypeParameters()[0]
	aliasTarget.AsInterfaceType().resolvedBaseTypes = []*Type{
		c.createTypeReference(boxTarget, []*Type{aliasParameter}),
	}

	boxNumber := c.createTypeReference(boxTarget, []*Type{numberType})
	boxString := c.createTypeReference(boxTarget, []*Type{stringType})
	boxUnknown := c.createTypeReference(boxTarget, []*Type{unknownType})
	boxAny := c.createTypeReference(boxTarget, []*Type{anyType})
	boxNever := c.createTypeReference(boxTarget, []*Type{neverType})
	wrapperNumber := c.createTypeReference(wrapper, []*Type{numberType})
	writerNumber := c.createTypeReference(writer, []*Type{numberType})
	writerUnknown := c.createTypeReference(writer, []*Type{unknownType})
	inOutNumber := c.createTypeReference(inOut, []*Type{numberType})
	inOutString := c.createTypeReference(inOut, []*Type{stringType})
	inOutAny := c.createTypeReference(inOut, []*Type{anyType})
	phantomNumber := c.createTypeReference(phantom, []*Type{numberType})
	phantomString := c.createTypeReference(phantom, []*Type{stringType})
	nestedNumber := c.createTypeReference(nested, []*Type{numberType})
	nestedString := c.createTypeReference(nested, []*Type{stringType})
	readsPoint := c.createTypeReference(reads, []*Type{point})
	readsXOnly := c.createTypeReference(reads, []*Type{xOnly})
	genericClassNumber := c.createTypeReference(genericClass, []*Type{numberType})
	genericClassString := c.createTypeReference(genericClass, []*Type{stringType})
	aliasNumber := c.createTypeReference(aliasTarget, []*Type{numberType})
	aliasString := c.createTypeReference(aliasTarget, []*Type{stringType})
	numberKeyword := factory.NewToken(ast.KindNumberKeyword)
	deferredReferenceNode := factory.NewTypeReferenceNode(
		factory.NewIdentifier("Box"),
		factory.NewNodeList([]*ast.Node{numberKeyword}),
	)
	numberKeyword.Parent = deferredReferenceNode
	deferredReferenceNode.Parent = factory.NewExpressionStatement(factory.NewIdentifier("synthetic"))
	deferredBoxNumber := c.createDeferredTypeReference(boxTarget, deferredReferenceNode, nil, nil)

	constrainedNamed := checkStructRelMakeTypeParameter(c, factory, "CN", named)
	constrainedNamedB := checkStructRelMakeTypeParameter(c, factory, "CNB", named)
	constrainedPoint := checkStructRelMakeTypeParameter(c, factory, "CP", point)
	unconstrained := checkStructRelMakeTypeParameter(c, factory, "U", nil)
	unconstrainedB := checkStructRelMakeTypeParameter(c, factory, "UB", nil)
	boxConstrainedNamed := c.createTypeReference(boxTarget, []*Type{constrainedNamed})
	boxConstrainedNamedB := c.createTypeReference(boxTarget, []*Type{constrainedNamedB})
	boxUnconstrained := c.createTypeReference(boxTarget, []*Type{unconstrained})
	boxUnconstrainedB := c.createTypeReference(boxTarget, []*Type{unconstrainedB})
	wrapperConstrainedNamed := c.createTypeReference(wrapper, []*Type{constrainedNamed})

	cycleBox := makeInterface("CycleBox", []checkStructRelPropertySpec{{name: "value"}}, checkStructRelTypeParameterSpec{name: "T"})
	cycleBoxParameter := cycleBox.AsInterfaceType().TypeParameters()[0]
	checkStructRelSetSinglePropertyType(c, cycleBox.Symbol(), cycleBoxParameter)
	cycleTwin := makeInterface("CycleTwin", []checkStructRelPropertySpec{{name: "value"}}, checkStructRelTypeParameterSpec{name: "T"})
	cycleTwinParameter := cycleTwin.AsInterfaceType().TypeParameters()[0]
	checkStructRelSetSinglePropertyType(c, cycleTwin.Symbol(), cycleTwinParameter)
	cycleA := c.createTypeReference(cycleBox, []*Type{unknownType})
	cycleB := c.createTypeReference(cycleTwin, []*Type{neverType})
	cycleUnionA := c.getUnionType([]*Type{cycleA, numberType})
	cycleUnionB := c.getUnionType([]*Type{cycleB, numberType})
	cycleA.AsTypeReference().resolvedTypeArguments[0] = cycleUnionA
	cycleB.AsTypeReference().resolvedTypeArguments[0] = cycleUnionB
	c.markerSuperType = c.newTypeParameter(nil)
	c.markerSubType = c.newTypeParameter(nil)
	c.markerSubType.AsTypeParameter().constraint = c.markerSuperType
	c.markerOtherType = c.newTypeParameter(nil)

	relate := func(key string, source *Type, target *Type) {
		emit(key+".assignable", c.isTypeAssignableTo(source, target))
		emit(key+".subtype", c.isTypeSubtypeOf(source, target))
		emit(key+".strictSubtype", c.isTypeStrictSubtypeOf(source, target))
		emit(key+".identity", c.isTypeIdenticalTo(source, target))
		emit(key+".comparable", c.isTypeComparableTo(source, target))
		emit(key+".cache.assignable", c.assignableRelation.size())
		emit(key+".cache.subtype", c.subtypeRelation.size())
		emit(key+".cache.strictSubtype", c.strictSubtypeRelation.size())
		emit(key+".cache.identity", c.identityRelation.size())
		emit(key+".cache.comparable", c.comparableRelation.size())
	}

	relate("class.pointToXOnly", point, xOnly)
	relate("class.xOnlyToPoint", xOnly, point)
	relate("class.xOnlyToXString", xOnly, xString)
	relate("class.pointToOptionalX", point, optionalX)
	relate("class.optionalXToXOnly", optionalX, xOnly)
	relate("class.xOnlyToOptionalX", xOnly, optionalX)
	relate("class.pointToReadonlyX", point, readonlyX)
	relate("class.readonlyXToXOnly", readonlyX, xOnly)
	relate("class.xOnlyToReadonlyX", xOnly, readonlyX)
	relate("class.readonlyXToReadonlyX", readonlyX, readonlyX)
	relate("class.privateAToPrivateB", privateA, privateB)
	relate("class.privateAToLabeled", privateA, labeled)
	relate("class.privateAToPrivateA", privateA, privateA)
	relate("class.constructorPointToPoint", constructorPoint, point)
	relate("class.pointToConstructorPoint", point, constructorPoint)
	relate("class.readonlyClassToXOnly", readonlyClass, xOnly)
	relate("class.readonlyClassToReadonlyX", readonlyClass, readonlyX)
	relate("class.optionalXToRequiredClass", optionalX, requiredClass)
	relate("class.requiredClassToOptionalX", requiredClass, optionalX)

	relate("generic.boxNumberToBoxNumber", boxNumber, boxNumber)
	relate("generic.boxNumberToBoxString", boxNumber, boxString)
	relate("generic.boxStringToBoxNumber", boxString, boxNumber)
	relate("generic.boxNumberToBoxUnknown", boxNumber, boxUnknown)
	relate("generic.boxUnknownToBoxNumber", boxUnknown, boxNumber)
	relate("generic.boxAnyToBoxNumber", boxAny, boxNumber)
	relate("generic.boxNumberToBoxAny", boxNumber, boxAny)
	relate("generic.boxNeverToBoxNumber", boxNever, boxNumber)
	relate("generic.boxNumberToWrapperNumber", boxNumber, wrapperNumber)
	relate("generic.wrapperNumberToBoxNumber", wrapperNumber, boxNumber)
	relate("generic.boxNumberToValueNumber", boxNumber, valueNumber)
	relate("generic.valueNumberToBoxNumber", valueNumber, boxNumber)
	relate("generic.boxStringToValueString", boxString, valueString)
	relate("generic.boxNumberToValueString", boxNumber, valueString)
	relate("generic.nestedNumberToNestedString", nestedNumber, nestedString)
	relate("generic.nestedStringToNestedNumber", nestedString, nestedNumber)
	relate("generic.nestedNumberToNestedNumber", nestedNumber, nestedNumber)
	relate("generic.writerNumberToWriterUnknown", writerNumber, writerUnknown)
	relate("generic.writerUnknownToWriterNumber", writerUnknown, writerNumber)
	relate("generic.inOutNumberToInOutNumber", inOutNumber, inOutNumber)
	relate("generic.inOutNumberToInOutString", inOutNumber, inOutString)
	relate("generic.inOutAnyToInOutNumber", inOutAny, inOutNumber)
	relate("generic.inOutNumberToInOutAny", inOutNumber, inOutAny)
	relate("generic.phantomNumberToPhantomString", phantomNumber, phantomString)
	relate("generic.phantomStringToPhantomNumber", phantomString, phantomNumber)
	relate("generic.genericClassNumberToBoxNumber", genericClassNumber, boxNumber)
	relate("generic.genericClassNumberToGenericClassString", genericClassNumber, genericClassString)
	relate("generic.genericClassNumberToGenericClassNumber", genericClassNumber, genericClassNumber)
	relate("generic.readsPointToReadsXOnly", readsPoint, readsXOnly)
	relate("generic.readsXOnlyToReadsPoint", readsXOnly, readsPoint)
	relate("generic.aliasNumberToBoxNumber", aliasNumber, boxNumber)
	relate("generic.boxNumberToAliasNumber", boxNumber, aliasNumber)
	relate("generic.aliasNumberToBoxString", aliasNumber, boxString)
	relate("generic.aliasStringToBoxString", aliasString, boxString)
	relate("generic.aliasNumberToValueNumber", aliasNumber, valueNumber)
	relate("generic.aliasNumberToValueString", aliasNumber, valueString)
	relate("generic.deferredBoxNumberToBoxNumber", deferredBoxNumber, boxNumber)
	relate("generic.boxNumberToDeferredBoxNumber", boxNumber, deferredBoxNumber)
	relate("generic.deferredBoxNumberToBoxString", deferredBoxNumber, boxString)

	relate("typevar.constrainedNamedToNamed", constrainedNamed, named)
	relate("typevar.namedToConstrainedNamed", named, constrainedNamed)
	relate("typevar.constrainedPointToXOnly", constrainedPoint, xOnly)
	relate("typevar.constrainedPointToNamed", constrainedPoint, named)
	relate("typevar.unconstrainedToNamed", unconstrained, named)
	relate("typevar.namedToUnconstrained", named, unconstrained)
	relate("typevar.constrainedNamedToConstrainedNamedB", constrainedNamed, constrainedNamedB)
	relate("typevar.constrainedNamedToConstrainedNamed", constrainedNamed, constrainedNamed)
	relate("genericKey.constrainedPair", boxConstrainedNamed, boxConstrainedNamedB)
	relate("genericKey.unconstrainedPair", boxUnconstrained, boxUnconstrainedB)
	relate("genericKey.crossConstraintPair", boxConstrainedNamed, boxUnconstrained)
	relate("genericKey.wrapperToBox", wrapperConstrainedNamed, boxConstrainedNamed)
	relate("genericKey.boxToWrapper", boxConstrainedNamed, wrapperConstrainedNamed)
	emit("recursive.cycleSelfAssignable", c.isTypeAssignableTo(cycleA, cycleA))
	emit("recursive.cycleShapeIdentity", c.isTypeIdenticalTo(cycleA, cycleB))
	emit("recursive.cycleShapeIdentityReverse", c.isTypeIdenticalTo(cycleB, cycleA))
	emit("recursive.cycleIdentityCache", c.identityRelation.size())

	relate("repeat.boxNumberToBoxUnknown", boxNumber, boxUnknown)
	relate("repeat.privateAToPrivateB", privateA, privateB)
	relate("repeat.readsPointToReadsXOnly", readsPoint, readsXOnly)
	relate("repeat.genericKeyConstrainedPair", boxConstrainedNamed, boxConstrainedNamedB)
	emit("cache.reliability", uint32(c.reliabilityFlags))
	return lines
}
