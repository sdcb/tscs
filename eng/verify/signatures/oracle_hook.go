// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/types.go,
// checker.go, relater.go, and utilities.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: deterministic upstream transcript harness for the
// TypeScriptCS checker signature slice. Overlaid into the Go checker package only.

package checker

import (
	"fmt"
	"strings"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
)

func tscsSigDidPanic(work func()) (panicked bool) {
	defer func() {
		if recover() != nil {
			panicked = true
		}
	}()
	work()
	return false
}

func tscsSigNames(signatures []*Signature) string {
	parts := make([]string, len(signatures))
	for index, signature := range signatures {
		parts[index] = fmt.Sprintf("%d", uint32(signature.id))
	}
	return strings.Join(parts, ",")
}

func tscsSigSymbolNames(symbols []*ast.Symbol) string {
	if symbols == nil {
		return "<nil>"
	}
	parts := make([]string, len(symbols))
	for index, symbol := range symbols {
		parts[index] = symbol.Name()
	}
	return strings.Join(parts, ",")
}

// RunTSCSSignatureOracle emits a deterministic transcript of upstream signature behavior.
func RunTSCSSignatureOracle() []string {
	lines := make([]string, 0, 180)
	emit := func(key string, value any) {
		lines = append(lines, fmt.Sprintf("%s\t%v", key, value))
	}

	emit("flags.none", uint32(SignatureFlagsNone))
	emit("flags.hasRest", uint32(SignatureFlagsHasRestParameter))
	emit("flags.hasLiteral", uint32(SignatureFlagsHasLiteralTypes))
	emit("flags.construct", uint32(SignatureFlagsConstruct))
	emit("flags.abstract", uint32(SignatureFlagsAbstract))
	emit("flags.innerCall", uint32(SignatureFlagsIsInnerCallChain))
	emit("flags.outerCall", uint32(SignatureFlagsIsOuterCallChain))
	emit("flags.untypedJS", uint32(SignatureFlagsIsUntypedSignatureInJSFile))
	emit("flags.nonInferrable", uint32(SignatureFlagsIsNonInferrable))
	emit("flags.overloadCandidate", uint32(SignatureFlagsIsSignatureCandidateForOverloadFailure))
	emit("flags.noPredicate", uint32(signatureFlagsNoTypePredicate))
	emit("flags.propagating", uint32(SignatureFlagsPropagatingFlags))
	emit("flags.callChain", uint32(SignatureFlagsCallChainFlags))

	factory := ast.NewNodeFactory(ast.NodeFactoryHooks{})
	makeSymbol := func(name string) *ast.Symbol {
		symbol := ast.NewSymbol()
		symbol.SetName(name)
		return symbol
	}

	checker := &Checker{}
	declaration := factory.NewIdentifier("signature")
	returnType := &Type{}
	thisParameter := makeSymbol("this")
	parameters := []*ast.Symbol{makeSymbol("a"), makeSymbol("b"), makeSymbol("c")}
	rawFlags := SignatureFlagsHasRestParameter |
		SignatureFlagsHasLiteralTypes |
		SignatureFlagsAbstract |
		SignatureFlagsIsInnerCallChain |
		signatureFlagsNoTypePredicate |
		SignatureFlags(uint32(1)<<31)
	emit("sig.counter.initial", checker.SignatureCount)
	first := checker.newSignature(rawFlags, declaration, nil, nil, parameters, returnType, nil, 7)
	emit("sig.first.id", uint32(first.Id()))
	emit("sig.first.count", checker.SignatureCount)
	emit("sig.first.rawFlags", uint32(first.flags))
	emit("sig.first.flags", uint32(first.Flags()))
	emit("sig.first.minArgumentCount", first.MinArgumentCount())
	emit("sig.first.resolvedMin", first.resolvedMinArgumentCount)
	emit("sig.first.declaration", first.Declaration() == declaration)
	emit("sig.first.return", first.resolvedReturnType == returnType)
	emit("sig.first.targetNil", first.Target() == nil)
	emit("sig.first.paramsSame", &first.parameters[0] == &parameters[0])
	emit("sig.first.paramsLen", len(first.Parameters()))
	emit("sig.first.paramsNames", tscsSigSymbolNames(first.Parameters()))
	emit("sig.first.typeParamsNil", first.TypeParameters() == nil)
	emit("sig.first.thisNil", first.ThisParameter() == nil)
	emit("sig.first.extraNil", first.extra == nil)
	emit("sig.first.predicateNil", first.getResolvedTypePredicate(checker) == nil)
	emit("sig.first.compositeNil", first.getComposite() == nil)
	emit("sig.first.isolatedNil", first.getIsolatedSignatureType() == nil)
	emit("sig.first.hasRest", first.HasRestParameter())

	secondDeclaration := factory.NewIdentifier("second")
	secondReturn := &Type{}
	predicate := NewTypePredicate(TypePredicateKindIdentifier, "p", 0, secondReturn)
	second := checker.newSignature(
		SignatureFlagsConstruct|SignatureFlagsAbstract,
		secondDeclaration,
		[]*Type{},
		thisParameter,
		nil,
		secondReturn,
		predicate,
		-4,
	)
	emit("sig.second.id", uint32(second.Id()))
	emit("sig.second.count", checker.SignatureCount)
	emit("sig.second.paramsNil", second.Parameters() == nil)
	emit("sig.second.typeParamsNonNil", second.TypeParameters() != nil)
	emit("sig.second.typeParamsLen", len(second.TypeParameters()))
	emit("sig.second.thisSame", second.ThisParameter() == thisParameter)
	emit("sig.second.predicateSame", second.getResolvedTypePredicate(checker) == predicate)
	emit("sig.second.extraNil", second.extra == nil)
	emit("sig.second.min", second.MinArgumentCount())
	emit("sig.second.resolvedMin", second.resolvedMinArgumentCount)
	emit("sig.second.targetNil", second.Target() == nil)

	otherChecker := &Checker{}
	otherSignature := otherChecker.newSignature(SignatureFlagsNone, nil, nil, nil, nil, nil, nil, 0)
	emit("sig.other.id", uint32(otherSignature.Id()))
	emit("sig.other.count", otherChecker.SignatureCount)
	emit("sig.other.notSame", otherSignature != first)

	wrapped := &Checker{SignatureCount: ^uint32(0)}
	wrappedSignature := wrapped.newSignature(SignatureFlagsNone, nil, nil, nil, nil, nil, nil, 0)
	emit("sig.wrap.id", uint32(wrappedSignature.Id()))
	emit("sig.wrap.count", wrapped.SignatureCount)

	extraChecker := &Checker{}
	sentinel := &TypePredicate{
		kind:           TypePredicateKindIdentifier,
		parameterName:  "<<unresolved>>",
		parameterIndex: 0,
	}
	extraChecker.noTypePredicate = sentinel
	lazy := extraChecker.newSignature(SignatureFlagsNone, nil, nil, nil, nil, nil, nil, 0)
	emit("extra.lazy.initial", lazy.extra == nil)
	emit("extra.lazy.predicateNil", lazy.getResolvedTypePredicate(extraChecker) == nil)
	lazy.setResolvedTypePredicate(extraChecker, nil)
	emit("extra.lazy.nullStaysNil", lazy.extra == nil)
	lazy.setResolvedTypePredicate(extraChecker, sentinel)
	emit("extra.sentinel.rawFlag", lazy.flags&signatureFlagsNoTypePredicate != 0)
	emit("extra.sentinel.storedNil", lazy.extra == nil)
	emit("extra.sentinel.returnedSame", lazy.getResolvedTypePredicate(extraChecker) == sentinel)
	emit("extra.sentinel.publicFlags", uint32(lazy.Flags()))
	normalPredicate := NewTypePredicate(TypePredicateKindIdentifier, "value", 1, &Type{})
	lazy.setResolvedTypePredicate(extraChecker, normalPredicate)
	emit("extra.normal.rawFlag", lazy.flags&signatureFlagsNoTypePredicate != 0)
	emit("extra.normal.returnedSame", lazy.getResolvedTypePredicate(extraChecker) == normalPredicate)
	emit("extra.normal.allocated", lazy.extra != nil)
	emit("extra.normal.storedSame", lazy.extra != nil && lazy.extra.resolvedTypePredicate == normalPredicate)
	lazy.setResolvedTypePredicate(extraChecker, sentinel)
	emit("extra.sentinelAgain.rawFlag", lazy.flags&signatureFlagsNoTypePredicate != 0)
	emit("extra.sentinelAgain.allocated", lazy.extra != nil)
	emit("extra.sentinelAgain.storedNil", lazy.extra != nil && lazy.extra.resolvedTypePredicate == nil)
	emit("extra.sentinelAgain.returnedSame", lazy.getResolvedTypePredicate(extraChecker) == sentinel)
	lazy.setResolvedTypePredicate(extraChecker, nil)
	emit("extra.cleared.rawFlag", lazy.flags&signatureFlagsNoTypePredicate != 0)
	emit("extra.cleared.returnedNil", lazy.getResolvedTypePredicate(extraChecker) == nil)
	emit("extra.cleared.kept", lazy.extra != nil)
	heldExtra := lazy.extra
	lazy.setTypeParameters(extraChecker, nil)
	emit("extra.typeParams.nilGetter", lazy.TypeParameters() == nil)
	emit("extra.typeParams.nilKept", lazy.extra == heldExtra)
	lazy.setTypeParameters(extraChecker, []*Type{})
	emit("extra.typeParams.emptyNonNil", lazy.TypeParameters() != nil)
	emit("extra.typeParams.emptyLen", len(lazy.TypeParameters()))
	emit("extra.typeParams.emptyKept", lazy.extra == heldExtra)
	typeList := []*Type{{}, {}}
	lazy.setTypeParameters(extraChecker, typeList)
	emit("extra.typeParams.listSame", &lazy.TypeParameters()[0] == &typeList[0])
	emit("extra.typeParams.listLen", len(lazy.TypeParameters()))
	emit("extra.typeParams.listKept", lazy.extra == heldExtra)
	thisSymbol := makeSymbol("this-param")
	lazy.setThisParameter(extraChecker, thisSymbol)
	emit("extra.this.same", lazy.ThisParameter() == thisSymbol)
	emit("extra.this.kept", lazy.extra == heldExtra)
	composite := &CompositeSignature{isUnion: true, signatures: []*Signature{first, second}}
	lazy.setComposite(extraChecker, composite)
	emit("extra.composite.same", lazy.getComposite() == composite)
	emit("extra.composite.kept", lazy.extra == heldExtra)
	isolated := &Type{}
	lazy.ensureExtra(extraChecker).isolatedSignatureType = isolated
	emit("extra.isolated.same", lazy.getIsolatedSignatureType() == isolated)
	lazy.setThisParameter(extraChecker, nil)
	emit("extra.this.cleared", lazy.ThisParameter() == nil)
	emit("extra.this.clearedKept", lazy.extra == heldExtra)
	emit("extra.this.compositeRetained", lazy.getComposite() == composite)
	emit("extra.this.isolatedRetained", lazy.getIsolatedSignatureType() == isolated)
	lazy.setComposite(extraChecker, nil)
	emit("extra.composite.cleared", lazy.getComposite() == nil)
	emit("extra.composite.clearedKept", lazy.extra == heldExtra)
	emit("extra.composite.isolatedRetained", lazy.getIsolatedSignatureType() == isolated)
	lazy.setTypeParameters(extraChecker, nil)
	emit("extra.typeParams.cleared", lazy.TypeParameters() == nil)
	emit("extra.typeParams.clearedKept", lazy.extra == heldExtra)
	emit("extra.typeParams.isolatedRetained", lazy.getIsolatedSignatureType() == isolated)
	fresh := extraChecker.newSignature(SignatureFlagsNone, nil, nil, nil, nil, nil, nil, 0)
	fresh.setComposite(extraChecker, nil)
	fresh.setTypeParameters(extraChecker, nil)
	fresh.setThisParameter(extraChecker, nil)
	fresh.setResolvedTypePredicate(extraChecker, nil)
	emit("extra.fresh.staysNil", fresh.extra == nil)
	freshExtra := fresh.ensureExtra(extraChecker)
	emit("extra.fresh.ensureSame", fresh.ensureExtra(extraChecker) == freshExtra)
	emit("composite.union", composite.isUnion)
	emit("composite.len", len(composite.signatures))
	emit("composite.firstSame", composite.signatures[0] == first)
	emptyComposite := &CompositeSignature{signatures: []*Signature{}}
	emit("composite.emptyUnion", emptyComposite.isUnion)
	emit("composite.emptyNil", emptyComposite.signatures == nil)
	emit("composite.emptyLen", len(emptyComposite.signatures))

	newStructured := func() *StructuredType {
		return checker.newObjectType(ObjectFlagsAnonymous, nil).AsStructuredType()
	}
	initialStructured := newStructured()
	emit("structured.initial.callNil", initialStructured.CallSignatures() == nil)
	emit("structured.initial.constructNil", initialStructured.ConstructSignatures() == nil)
	emit("structured.initial.signaturesNil", initialStructured.getSignatures() == nil)
	emit("structured.initial.indexNil", initialStructured.getIndexInfos() == nil)
	emit("structured.initial.extraNil", initialStructured.extra == nil)
	initialExtra := initialStructured.ensureExtra()
	emit("structured.initial.ensureSame", initialStructured.ensureExtra() == initialExtra)

	allNull := newStructured()
	checker.setStructuredTypeSignatures(allNull, nil, nil, nil)
	emit("structured.allNull.extraNil", allNull.extra == nil)
	allEmpty := newStructured()
	checker.setStructuredTypeSignatures(allEmpty, []*Signature{}, []*Signature{}, []*IndexInfo{})
	emit("structured.allEmpty.extraNil", allEmpty.extra == nil)
	emit("structured.allEmpty.getNil", allEmpty.getSignatures() == nil)
	emit("structured.allEmpty.callNil", allEmpty.CallSignatures() == nil)
	emit("structured.allEmpty.constructNil", allEmpty.ConstructSignatures() == nil)
	emit("structured.allEmpty.indexNonNil", allEmpty.getIndexInfos() != nil)
	emit("structured.allEmpty.indexLen", len(allEmpty.getIndexInfos()))

	indexA := NewIndexInfo(&Type{}, &Type{}, false, nil)
	callOnly := []*Signature{first, second}
	callOnlyIndex := []*IndexInfo{indexA}
	callData := newStructured()
	checker.setStructuredTypeSignatures(callData, callOnly, nil, callOnlyIndex)
	emit("structured.callOnly.extraNil", callData.extra == nil)
	emit("structured.callOnly.getSame", &callData.getSignatures()[0] == &callOnly[0])
	emit("structured.callOnly.getIds", tscsSigNames(callData.getSignatures()))
	emit("structured.callOnly.callNonNil", callData.CallSignatures() != nil)
	emit("structured.callOnly.callLen", len(callData.CallSignatures()))
	emit("structured.callOnly.callFirst", callData.CallSignatures()[0] == first)
	emit("structured.callOnly.constructNonNil", callData.ConstructSignatures() != nil)
	emit("structured.callOnly.constructLen", len(callData.ConstructSignatures()))
	emit("structured.callOnly.indexSame", &callData.getIndexInfos()[0] == &callOnlyIndex[0])
	emit("structured.callOnly.indexLen", len(callData.getIndexInfos()))

	constructOnly := []*Signature{second}
	constructData := newStructured()
	checker.setStructuredTypeSignatures(constructData, nil, constructOnly, nil)
	emit("structured.constructOnly.extraNil", constructData.extra == nil)
	emit("structured.constructOnly.getSame", &constructData.getSignatures()[0] == &constructOnly[0])
	emit("structured.constructOnly.callNonNil", constructData.CallSignatures() != nil)
	emit("structured.constructOnly.callLen", len(constructData.CallSignatures()))
	emit("structured.constructOnly.constructSame", &constructData.ConstructSignatures()[0] == &constructOnly[0])
	emit("structured.constructOnly.constructLen", len(constructData.ConstructSignatures()))
	emit("structured.constructOnly.indexNil", constructData.getIndexInfos() == nil)

	third := checker.newSignature(SignatureFlagsNone, nil, nil, nil, nil, nil, nil, 0)
	callBoth := []*Signature{first}
	constructBoth := []*Signature{second, third}
	both := newStructured()
	checker.setStructuredTypeSignatures(both, callBoth, constructBoth, nil)
	emit("structured.both.extraNil", both.extra == nil)
	emit("structured.both.getNil", both.getSignatures() == nil)
	emit("structured.both.getLen", len(both.getSignatures()))
	emit("structured.both.getIds", tscsSigNames(both.getSignatures()))
	emit("structured.both.sameAsCall", len(both.getSignatures()) != 0 && &both.getSignatures()[0] == &callBoth[0])
	emit("structured.both.sameAsConstruct", len(both.getSignatures()) != 0 && &both.getSignatures()[0] == &constructBoth[0])
	emit("structured.both.callNonNil", both.CallSignatures() != nil)
	emit("structured.both.callLen", len(both.CallSignatures()))
	emit("structured.both.callIds", tscsSigNames(both.CallSignatures()))
	emit("structured.both.constructNonNil", both.ConstructSignatures() != nil)
	emit("structured.both.constructLen", len(both.ConstructSignatures()))
	emit("structured.both.constructIds", tscsSigNames(both.ConstructSignatures()))
	emit("structured.both.indexNil", both.getIndexInfos() == nil)
	heldBoth := both.extra
	checker.setStructuredTypeSignatures(both, []*Signature{}, []*Signature{}, []*IndexInfo{})
	emit("structured.reset.kept", both.extra == heldBoth)
	emit("structured.reset.getNil", both.getSignatures() == nil)
	emit("structured.reset.callNil", both.CallSignatures() == nil)
	emit("structured.reset.constructNil", both.ConstructSignatures() == nil)
	emit("structured.reset.indexNonNil", both.getIndexInfos() != nil)
	emit("structured.reset.indexLen", len(both.getIndexInfos()))

	iface := &InterfaceType{}
	emit("interface.init.callNil", iface.declaredCallSignatures == nil)
	emit("interface.init.constructNil", iface.declaredConstructSignatures == nil)
	iface.declaredCallSignatures = callOnly
	iface.declaredConstructSignatures = constructOnly
	emit("interface.callSame", &iface.declaredCallSignatures[0] == &callOnly[0])
	emit("interface.constructSame", &iface.declaredConstructSignatures[0] == &constructOnly[0])

	linkNode := factory.NewIdentifier("signature-link-node")
	linkCheckerOne := &Checker{}
	linkCheckerTwo := &Checker{}
	emit("links.hasBefore", linkCheckerOne.signatureLinks.Has(linkNode))
	emit("links.secondHasBefore", linkCheckerTwo.signatureLinks.Has(linkNode))
	emit("links.tryBefore", linkCheckerOne.signatureLinks.TryGet(linkNode) == nil)
	linksOne := linkCheckerOne.signatureLinks.Get(linkNode)
	emit("links.hasAfter", linkCheckerOne.signatureLinks.Has(linkNode))
	emit("links.initialResolvedNil", linksOne.resolvedSignature == nil)
	emit("links.initialEffectsNil", linksOne.effectsSignature == nil)
	emit("links.initialDecoratorNil", linksOne.decoratorSignature == nil)
	linksOne.resolvedSignature = first
	linksOne.effectsSignature = second
	linksOne.decoratorSignature = third
	linksTwo := linkCheckerTwo.signatureLinks.Get(linkNode)
	emit("links.twoSeparate", linksTwo != linksOne)
	emit("links.twoInitialNil", linksTwo.resolvedSignature == nil)
	linksTwo.resolvedSignature = third
	emit("links.oneRetained", linksOne.resolvedSignature == first)
	emit("links.effectsRetained", linksOne.effectsSignature == second)
	emit("links.decoratorRetained", linksOne.decoratorSignature == third)
	clonedNode := linkNode.Clone(factory)
	emit("links.cloneNotSameNode", clonedNode != linkNode)
	emit("links.cloneHasBefore", linkCheckerOne.signatureLinks.Has(clonedNode))
	emit("links.cloneTryBefore", linkCheckerOne.signatureLinks.TryGet(clonedNode) == nil)
	clonedLinks := linkCheckerOne.signatureLinks.Get(clonedNode)
	emit("links.cloneSeparate", clonedLinks != linksOne)
	emit("links.cloneInitialNil", clonedLinks.resolvedSignature == nil)
	clonedLinks.resolvedSignature = second
	emit("links.originalAfterClone", linksOne.resolvedSignature == first)

	emit("helper.first.hasRest", signatureHasRestParameter(first))
	emit("helper.second.hasRest", signatureHasRestParameter(second))
	emit("helper.first.hasLiteral", signatureHasLiteralTypes(first))
	emit("helper.second.hasLiteral", signatureHasLiteralTypes(second))
	emit("helper.first.nonRestCount", getNonRestParameterCount(first))
	emit("helper.second.nonRestCount", getNonRestParameterCount(second))
	noRest := checker.newSignature(SignatureFlagsNone, nil, nil, nil, []*ast.Symbol{makeSymbol("x"), makeSymbol("y"), makeSymbol("z")}, nil, nil, 0)
	zeroRest := checker.newSignature(SignatureFlagsHasRestParameter, nil, nil, nil, nil, nil, nil, 0)
	emit("helper.noRest.count", getNonRestParameterCount(noRest))
	emit("helper.zeroRest.count", getNonRestParameterCount(zeroRest))

	dotToken := factory.NewToken(ast.KindDotDotDotToken)
	questionToken := factory.NewToken(ast.KindQuestionToken)
	parameterName := factory.NewIdentifier("param")
	restParameter := factory.NewParameterDeclaration(nil, dotToken, parameterName, nil, nil, nil)
	requiredParameter := factory.NewParameterDeclaration(nil, nil, factory.NewIdentifier("required"), nil, nil, nil)
	optionalParameter := factory.NewParameterDeclaration(nil, nil, factory.NewIdentifier("optional"), questionToken, nil, nil)
	restSignature := factory.NewCallSignatureDeclaration(nil, factory.NewNodeList([]*ast.Node{restParameter}), nil)
	requiredSignature := factory.NewCallSignatureDeclaration(nil, factory.NewNodeList([]*ast.Node{requiredParameter}), nil)
	nilParametersSignature := factory.NewCallSignatureDeclaration(nil, factory.NewNodeList(nil), nil)
	emptyParametersSignature := factory.NewCallSignatureDeclaration(nil, factory.NewNodeList([]*ast.Node{}), nil)
	emit("helper.node.restTrue", isRestParameter(restParameter))
	emit("helper.node.restFalse", isRestParameter(requiredParameter))
	emit("helper.node.invalidCastPanics", tscsSigDidPanic(func() { _ = isRestParameter(factory.NewIdentifier("not-param")) }))
	emit("helper.node.hasRestTrue", hasRestParameter(restSignature))
	emit("helper.node.hasRestFalse", hasRestParameter(requiredSignature))
	emit("helper.node.hasRestNilParams", hasRestParameter(nilParametersSignature))
	emit("helper.node.hasRestEmptyParams", hasRestParameter(emptyParametersSignature))
	emit("helper.node.optionalTrue", isOptionalDeclaration(optionalParameter))
	emit("helper.node.optionalFalse", isOptionalDeclaration(requiredParameter))
	optionalProperty := factory.NewPropertySignatureDeclaration(nil, factory.NewIdentifier("p"), questionToken, nil, nil)
	requiredProperty := factory.NewPropertySignatureDeclaration(nil, factory.NewIdentifier("q"), nil, nil, nil)
	emit("helper.node.propertyOptionalTrue", isOptionalDeclaration(optionalProperty))
	emit("helper.node.propertyOptionalFalse", isOptionalDeclaration(requiredProperty))
	emit("helper.optionalChecker.plain", isOptionalDeclaration(optionalParameter))

	makeTypeParameter := func(defaultNode *ast.Node) *Type {
		decl := factory.NewTypeParameterDeclaration(nil, factory.NewIdentifier("T"), nil, nil, defaultNode)
		symbol := makeSymbol("T")
		symbol.SetDeclarations([]*ast.Node{decl})
		return &Type{symbol: symbol}
	}
	defaultNode := factory.NewKeywordTypeNode(ast.KindStringKeyword)
	requiredTypeParameter := makeTypeParameter(nil)
	defaultTypeParameter := makeTypeParameter(defaultNode)
	defaultTypeParameterTwo := makeTypeParameter(factory.NewKeywordTypeNode(ast.KindNumberKeyword))
	thirdRequiredTypeParameter := makeTypeParameter(nil)
	mixedSymbol := makeSymbol("mixed")
	mixedSymbol.SetDeclarations([]*ast.Node{
		factory.NewIdentifier("not-a-type-parameter"),
		factory.NewTypeParameterDeclaration(nil, factory.NewIdentifier("Mixed"), nil, nil, defaultNode),
	})
	mixedTypeParameter := &Type{symbol: mixedSymbol}
	emit("helper.typeParam.requiredDefault", extraChecker.hasTypeParameterDefault(requiredTypeParameter))
	emit("helper.typeParam.defaultTrue", extraChecker.hasTypeParameterDefault(defaultTypeParameter))
	emit("helper.typeParam.nilSymbol", extraChecker.hasTypeParameterDefault(&Type{}))
	emit("helper.typeParam.mixedTrue", extraChecker.hasTypeParameterDefault(mixedTypeParameter))
	var nilTypeParameters []*Type
	emit("helper.minTypeArgs.nil", extraChecker.getMinTypeArgumentCount(nilTypeParameters))
	emit("helper.minTypeArgs.empty", extraChecker.getMinTypeArgumentCount([]*Type{}))
	emit("helper.minTypeArgs.required", extraChecker.getMinTypeArgumentCount([]*Type{requiredTypeParameter}))
	emit("helper.minTypeArgs.requiredDefault", extraChecker.getMinTypeArgumentCount([]*Type{requiredTypeParameter, defaultTypeParameter}))
	emit("helper.minTypeArgs.requiredDefaultRequired", extraChecker.getMinTypeArgumentCount([]*Type{requiredTypeParameter, defaultTypeParameter, thirdRequiredTypeParameter}))
	emit("helper.minTypeArgs.defaults", extraChecker.getMinTypeArgumentCount([]*Type{defaultTypeParameter, defaultTypeParameterTwo}))
	emit("helper.minTypeArgs.mixed", extraChecker.getMinTypeArgumentCount([]*Type{mixedTypeParameter}))
	emit("helper.minTypeArgs.requiredNilSymbol", extraChecker.getMinTypeArgumentCount([]*Type{requiredTypeParameter, {}}))

	typeArguments0 := []*ast.Node(nil)
	typeArguments1 := []*ast.Node{factory.NewIdentifier("A")}
	typeArguments2 := []*ast.Node{factory.NewIdentifier("A"), factory.NewIdentifier("B")}
	typeArguments3 := []*ast.Node{factory.NewIdentifier("A"), factory.NewIdentifier("B"), factory.NewIdentifier("C")}
	typeArguments4 := []*ast.Node{factory.NewIdentifier("A"), factory.NewIdentifier("B"), factory.NewIdentifier("C"), factory.NewIdentifier("D")}
	twoParamSignature := extraChecker.newSignature(
		SignatureFlagsNone,
		nil,
		[]*Type{requiredTypeParameter, defaultTypeParameter},
		nil,
		nil,
		nil,
		nil,
		0,
	)
	emit("helper.typeArity.two.zero", twoParamSignature != nil && extraChecker.hasCorrectTypeArgumentArity(twoParamSignature, typeArguments0))
	emit("helper.typeArity.two.one", extraChecker.hasCorrectTypeArgumentArity(twoParamSignature, typeArguments1))
	emit("helper.typeArity.two.two", extraChecker.hasCorrectTypeArgumentArity(twoParamSignature, typeArguments2))
	emit("helper.typeArity.two.three", extraChecker.hasCorrectTypeArgumentArity(twoParamSignature, typeArguments3))
	threeParamSignature := extraChecker.newSignature(
		SignatureFlagsNone,
		nil,
		[]*Type{requiredTypeParameter, defaultTypeParameter, thirdRequiredTypeParameter},
		nil,
		nil,
		nil,
		nil,
		0,
	)
	emit("helper.typeArity.three.zero", extraChecker.hasCorrectTypeArgumentArity(threeParamSignature, typeArguments0))
	emit("helper.typeArity.three.one", extraChecker.hasCorrectTypeArgumentArity(threeParamSignature, typeArguments1))
	emit("helper.typeArity.three.two", extraChecker.hasCorrectTypeArgumentArity(threeParamSignature, typeArguments2))
	emit("helper.typeArity.three.three", extraChecker.hasCorrectTypeArgumentArity(threeParamSignature, typeArguments3))
	emit("helper.typeArity.three.four", extraChecker.hasCorrectTypeArgumentArity(threeParamSignature, typeArguments4))
	emit("helper.typeArity.zero.zero", extraChecker.hasCorrectTypeArgumentArity(second, typeArguments0))
	emit("helper.typeArity.zero.one", extraChecker.hasCorrectTypeArgumentArity(second, typeArguments1))

	return lines
}
