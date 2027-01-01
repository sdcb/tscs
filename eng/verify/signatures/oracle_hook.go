// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/types.go,
// checker.go, relater.go, and utilities.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: deterministic upstream transcript harness for the
// TypeScriptCS checker signature slice. Overlaid into the Go checker package only.

package checker

import (
	"fmt"
	"strconv"
	"strings"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/jsnum"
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

	tscsSigEmitParameterOracle(emit, factory, makeSymbol)

	return lines
}

func tscsSigEmitParameterOracle(emit func(string, any), factory *ast.NodeFactory, makeSymbol func(string) *ast.Symbol) {
	c := &Checker{}
	c.compilerOptions = &core.CompilerOptions{}
	c.numberLiteralTypes = make(map[jsnum.Number]*Type)
	c.initializeClosures()
	c.anyType = c.newIntrinsicType(TypeFlagsAny, "any")
	c.errorType = c.newIntrinsicType(TypeFlagsAny, "error")
	c.unknownType = c.newIntrinsicType(TypeFlagsUnknown, "unknown")
	c.undefinedType = c.newIntrinsicType(TypeFlagsUndefined, "undefined")
	c.stringType = c.newIntrinsicType(TypeFlagsString, "string")
	c.numberType = c.newIntrinsicType(TypeFlagsNumber, "number")
	c.voidType = c.newIntrinsicType(TypeFlagsVoid, "void")
	c.neverType = c.newIntrinsicType(TypeFlagsNever, "never")
	voidType := c.voidType
	stringType := c.stringType
	numberType := c.numberType
	unionVoidString := c.newUnionType(ObjectFlagsNone, []*Type{voidType, stringType})

	makeParameter := func(name string, t *Type, valueDeclaration *ast.Node) *ast.Symbol {
		symbol := makeSymbol(name)
		symbol.SetFlags(ast.SymbolFlagsFunctionScopedVariable)
		symbol.SetValueDeclaration(valueDeclaration)
		if t != nil {
			c.valueSymbolLinks.Get(symbol).resolvedType = t
		}
		return symbol
	}
	newSignature := func(parameters []*ast.Symbol, flags SignatureFlags, minArgumentCount int) *Signature {
		return c.newSignature(flags, nil, nil, nil, parameters, nil, nil, minArgumentCount)
	}
	makeTuple := func(typeArguments []*Type, elementInfos []TupleElementInfo, fixedLength int, minLength int, combinedFlags ElementFlags) *Type {
		target := c.newObjectType(ObjectFlagsTuple|ObjectFlagsReference, nil)
		targetData := target.AsTupleType()
		targetData.target = target
		targetData.resolvedTypeArguments = typeArguments
		targetData.elementInfos = elementInfos
		targetData.fixedLength = fixedLength
		targetData.minLength = minLength
		targetData.combinedFlags = combinedFlags
		reference := c.newObjectType(ObjectFlagsReference, nil)
		referenceData := reference.AsTypeReference()
		referenceData.target = target
		referenceData.resolvedTypeArguments = typeArguments
		members := ast.NewSymbolTable()
		for index := 0; index < len(typeArguments) && index < fixedLength; index++ {
			propertyFlags := ast.SymbolFlagsProperty
			if elementInfos[index].flags&ElementFlagsOptional != 0 {
				propertyFlags |= ast.SymbolFlagsOptional
			}
			property := c.newSymbolEx(propertyFlags, strconv.Itoa(index), ast.CheckFlagsNone)
			c.valueSymbolLinks.Get(property).resolvedType = typeArguments[index]
			members.Set(property.Name(), property)
		}
		reference.objectFlags |= ObjectFlagsMembersResolved
		reference.AsStructuredType().members = members
		return reference
	}
	requiredInfos := func(count int) []TupleElementInfo {
		infos := make([]TupleElementInfo, count)
		for index := range count {
			infos[index] = TupleElementInfo{flags: ElementFlagsRequired}
		}
		return infos
	}

	noParameters := newSignature(nil, SignatureFlagsNone, 0)
	fixedThree := newSignature([]*ast.Symbol{
		makeParameter("a", numberType, nil),
		makeParameter("b", stringType, nil),
		makeParameter("c", numberType, nil),
	}, SignatureFlagsNone, 0)
	nonTupleRest := newSignature([]*ast.Symbol{
		makeParameter("a", numberType, nil),
		makeParameter("rest", numberType, nil),
	}, SignatureFlagsHasRestParameter, 0)
	fixedTuple := makeTuple([]*Type{stringType, numberType}, requiredInfos(2), 2, 2, ElementFlagsRequired)
	fixedTupleRest := newSignature([]*ast.Symbol{
		makeParameter("a", numberType, nil),
		makeParameter("rest", fixedTuple, nil),
	}, SignatureFlagsHasRestParameter, 0)
	restTuple := makeTuple(
		[]*Type{stringType, numberType},
		[]TupleElementInfo{{flags: ElementFlagsRequired}, {flags: ElementFlagsRest}},
		1,
		1,
		ElementFlagsRequired|ElementFlagsRest,
	)
	variableTupleRest := newSignature([]*ast.Symbol{
		makeParameter("a", numberType, nil),
		makeParameter("rest", restTuple, nil),
	}, SignatureFlagsHasRestParameter, 0)
	variadicTuple := makeTuple(
		[]*Type{stringType, numberType},
		[]TupleElementInfo{{flags: ElementFlagsRequired}, {flags: ElementFlagsVariadic}},
		1,
		1,
		ElementFlagsRequired|ElementFlagsVariadic,
	)
	variadicTupleRest := newSignature([]*ast.Symbol{
		makeParameter("a", numberType, nil),
		makeParameter("rest", variadicTuple, nil),
	}, SignatureFlagsHasRestParameter, 0)
	optionalRestTuple := makeTuple(
		[]*Type{stringType, numberType},
		[]TupleElementInfo{{flags: ElementFlagsOptional}, {flags: ElementFlagsRest}},
		1,
		0,
		ElementFlagsOptional|ElementFlagsRest,
	)
	optionalVariableTupleRest := newSignature([]*ast.Symbol{
		makeParameter("rest", optionalRestTuple, nil),
	}, SignatureFlagsHasRestParameter, 0)
	emptyTuple := makeTuple(nil, nil, 0, 0, ElementFlagsNone)
	emptyTupleRest := newSignature([]*ast.Symbol{
		makeParameter("a", numberType, nil),
		makeParameter("rest", emptyTuple, nil),
	}, SignatureFlagsHasRestParameter, 0)
	emptyRestSignature := newSignature(nil, SignatureFlagsHasRestParameter, 0)

	emit("paramCount.nil", c.getParameterCount(noParameters))
	emit("paramCount.fixed", c.getParameterCount(fixedThree))
	emit("paramCount.nonTupleRest", c.getParameterCount(nonTupleRest))
	emit("paramCount.fixedTupleRest", c.getParameterCount(fixedTupleRest))
	emit("paramCount.variableTupleRest", c.getParameterCount(variableTupleRest))
	emit("paramCount.variadicTupleRest", c.getParameterCount(variadicTupleRest))
	emit("paramCount.optionalVariableRest", c.getParameterCount(optionalVariableTupleRest))
	emit("paramCount.emptyTupleRest", c.getParameterCount(emptyTupleRest))
	emit("paramCount.restNilThrows", tscsSigDidPanic(func() { _ = c.getParameterCount(emptyRestSignature) }))

	emit("effectiveRest.none", c.hasEffectiveRestParameter(noParameters))
	emit("effectiveRest.nonTuple", c.hasEffectiveRestParameter(nonTupleRest))
	emit("effectiveRest.fixedTuple", c.hasEffectiveRestParameter(fixedTupleRest))
	emit("effectiveRest.restTuple", c.hasEffectiveRestParameter(variableTupleRest))
	emit("effectiveRest.variadicTuple", c.hasEffectiveRestParameter(variadicTupleRest))
	emit("effectiveRest.restNilThrows", tscsSigDidPanic(func() { _ = c.hasEffectiveRestParameter(emptyRestSignature) }))

	minNonVoid := newSignature([]*ast.Symbol{
		makeParameter("a", numberType, nil),
		makeParameter("b", stringType, nil),
	}, SignatureFlagsNone, 2)
	emit("minArg.nonVoid", c.getMinArgumentCount(minNonVoid))
	emit("minArg.nonVoid.cached", minNonVoid.resolvedMinArgumentCount)
	minIntValue := newSignature(nil, SignatureFlagsNone, -2147483648)
	emit("minArg.intMin", c.getMinArgumentCount(minIntValue))
	emit("minArg.intMin.cached", minIntValue.resolvedMinArgumentCount)

	trimVoid := newSignature([]*ast.Symbol{
		makeParameter("a", voidType, nil),
		makeParameter("b", stringType, nil),
		makeParameter("c", voidType, nil),
	}, SignatureFlagsNone, 3)
	emit("minArg.trimFixed", c.getMinArgumentCount(trimVoid))
	emit("minArg.trimFixed.cached", trimVoid.resolvedMinArgumentCount)
	c.valueSymbolLinks.Get(trimVoid.Parameters()[1]).resolvedType = voidType
	emit("minArg.trimFixed.reusesCache", c.getMinArgumentCount(trimVoid))
	emit("minArg.trimFixed.voidRecompute", c.getMinArgumentCountEx(trimVoid, MinArgumentCountFlagsVoidIsNonOptional))
	emit("minArg.trimFixed.cacheRetained", trimVoid.resolvedMinArgumentCount)

	trimUnion := newSignature([]*ast.Symbol{
		makeParameter("a", numberType, nil),
		makeParameter("b", unionVoidString, nil),
	}, SignatureFlagsNone, 2)
	emit("minArg.trimVoidUnion", c.getMinArgumentCount(trimUnion))

	voidNonOptional := newSignature([]*ast.Symbol{
		makeParameter("a", voidType, nil),
		makeParameter("b", stringType, nil),
		makeParameter("c", voidType, nil),
	}, SignatureFlagsNone, 3)
	emit("minArg.voidNonOptional.first", c.getMinArgumentCountEx(voidNonOptional, MinArgumentCountFlagsVoidIsNonOptional))
	emit("minArg.voidNonOptional.notCached", voidNonOptional.resolvedMinArgumentCount)
	emit("minArg.voidNonOptional.normal", c.getMinArgumentCount(voidNonOptional))
	emit("minArg.voidNonOptional.nowCached", voidNonOptional.resolvedMinArgumentCount)
	c.valueSymbolLinks.Get(voidNonOptional.Parameters()[1]).resolvedType = voidType
	emit("minArg.voidNonOptional.afterMutation", c.getMinArgumentCountEx(voidNonOptional, MinArgumentCountFlagsVoidIsNonOptional))
	emit("minArg.voidNonOptional.cacheAfterMutation", voidNonOptional.resolvedMinArgumentCount)

	untypedWeak := newSignature([]*ast.Symbol{
		makeParameter("a", numberType, nil),
		makeParameter("b", stringType, nil),
	}, SignatureFlagsIsUntypedSignatureInJSFile, 2)
	emit("minArg.untyped.weak", c.getMinArgumentCount(untypedWeak))
	emit("minArg.untyped.weakNotCached", untypedWeak.resolvedMinArgumentCount)
	emit("minArg.untyped.strong", c.getMinArgumentCountEx(untypedWeak, MinArgumentCountFlagsStrongArityForUntypedJS))
	emit("minArg.untyped.strongCached", untypedWeak.resolvedMinArgumentCount)

	requiredPrefixTuple := makeTuple(
		[]*Type{numberType, stringType, numberType},
		[]TupleElementInfo{{flags: ElementFlagsRequired}, {flags: ElementFlagsRequired}, {flags: ElementFlagsOptional}},
		2,
		2,
		ElementFlagsRequired|ElementFlagsOptional,
	)
	untypedTuple := newSignature([]*ast.Symbol{
		makeParameter("rest", requiredPrefixTuple, nil),
	}, SignatureFlagsHasRestParameter|SignatureFlagsIsUntypedSignatureInJSFile, 0)
	emit("minArg.untypedTuple.weak", c.getMinArgumentCount(untypedTuple))
	emit("minArg.untypedTuple.cached", untypedTuple.resolvedMinArgumentCount)

	voidPrefixTuple := makeTuple(
		[]*Type{voidType, voidType, stringType},
		[]TupleElementInfo{{flags: ElementFlagsRequired}, {flags: ElementFlagsRequired}, {flags: ElementFlagsOptional}},
		2,
		2,
		ElementFlagsRequired|ElementFlagsOptional,
	)
	tupleVoidTrim := newSignature([]*ast.Symbol{
		makeParameter("rest", voidPrefixTuple, nil),
	}, SignatureFlagsHasRestParameter, 0)
	emit("minArg.tupleVoidTrim", c.getMinArgumentCount(tupleVoidTrim))
	emit("minArg.tupleVoidTrim.cached", tupleVoidTrim.resolvedMinArgumentCount)

	voidThenStringTuple := makeTuple(
		[]*Type{voidType, stringType, numberType},
		[]TupleElementInfo{{flags: ElementFlagsRequired}, {flags: ElementFlagsRequired}, {flags: ElementFlagsOptional}},
		2,
		2,
		ElementFlagsRequired|ElementFlagsOptional,
	)
	tupleStopsAtString := newSignature([]*ast.Symbol{
		makeParameter("rest", voidThenStringTuple, nil),
	}, SignatureFlagsHasRestParameter, 0)
	emit("minArg.tupleStopsAtString", c.getMinArgumentCount(tupleStopsAtString))

	fixedRequiredTuple := makeTuple(
		[]*Type{numberType, stringType},
		requiredInfos(2),
		2,
		2,
		ElementFlagsRequired,
	)
	tupleFixedRequired := newSignature([]*ast.Symbol{
		makeParameter("rest", fixedRequiredTuple, nil),
	}, SignatureFlagsHasRestParameter, 0)
	emit("minArg.tupleFixedRequired", c.getMinArgumentCount(tupleFixedRequired))

	optionalFirstTuple := makeTuple(
		[]*Type{numberType, stringType},
		[]TupleElementInfo{{flags: ElementFlagsOptional}, {flags: ElementFlagsRequired}},
		2,
		1,
		ElementFlagsRequired|ElementFlagsOptional,
	)
	tupleOptionalFirst := newSignature([]*ast.Symbol{
		makeParameter("rest", optionalFirstTuple, nil),
	}, SignatureFlagsHasRestParameter, 1)
	emit("minArg.tupleOptionalFirst", c.getMinArgumentCount(tupleOptionalFirst))
	emit("minArg.tupleOptionalFirst.voidFlag", c.getMinArgumentCountEx(tupleOptionalFirst, MinArgumentCountFlagsVoidIsNonOptional))

	nonTupleRestVoid := newSignature([]*ast.Symbol{
		makeParameter("a", voidType, nil),
		makeParameter("b", voidType, nil),
		makeParameter("rest", numberType, nil),
	}, SignatureFlagsHasRestParameter, 2)
	emit("minArg.nonTupleRestVoid", c.getMinArgumentCount(nonTupleRestVoid))

	typeNode := factory.NewKeywordTypeNode(ast.KindStringKeyword)
	dotToken := factory.NewToken(ast.KindDotDotDotToken)
	questionToken := factory.NewToken(ast.KindQuestionToken)
	labeledRestSymbol := makeParameter("restSym", restTuple, nil)
	labeledTupleNode := factory.NewNamedTupleMember(nil, factory.NewIdentifier("labeled"), nil, typeNode)
	emit("paramName.fixed", c.getParameterNameAtPosition(fixedThree, 1))
	emit("paramName.nonTupleRest", c.getParameterNameAtPosition(nonTupleRest, 1))
	emit("paramName.nonTupleRest.overFixed", c.getParameterNameAtPosition(nonTupleRest, 4))
	emit("paramName.tupleRequiredFromParam", c.getParameterNameAtPosition(fixedTupleRest, 1))
	emit("paramName.tupleRequiredFromRest", c.getParameterNameAtPosition(fixedTupleRest, 2))
	emit("paramName.tupleLabeledNode", c.getTupleElementLabel(TupleElementInfo{flags: ElementFlagsRequired, labeledDeclaration: labeledTupleNode}, labeledRestSymbol, 0))
	labeledParamNode := factory.NewParameterDeclaration(nil, nil, factory.NewIdentifier("paramLabel"), nil, nil, nil)
	emit("paramName.tupleLabeledParam", c.getTupleElementLabel(TupleElementInfo{flags: ElementFlagsRequired, labeledDeclaration: labeledParamNode}, nil, 0))
	emit("paramName.tupleNullRest", c.getTupleElementLabel(TupleElementInfo{flags: ElementFlagsRequired}, nil, 3))
	emit("paramName.tupleNoDeclName", c.getTupleElementLabel(TupleElementInfo{flags: ElementFlagsRest}, makeParameter("restNoDecl", restTuple, nil), 2))
	emit("paramName.tupleRestFromParam", c.getParameterNameAtPosition(variableTupleRest, 1))
	emit("paramName.tupleVariableRestFromParam", c.getParameterNameAtPosition(variableTupleRest, 2))
	optionalNamedRest := newSignature([]*ast.Symbol{
		makeParameter("rest", restTuple, factory.NewParameterDeclaration(nil, dotToken, factory.NewIdentifier("optRest"), nil, nil, nil)),
	}, SignatureFlagsHasRestParameter, 0)
	emit("paramName.tupleOptionalLabel", c.getTupleElementLabel(TupleElementInfo{flags: ElementFlagsOptional}, optionalNamedRest.Parameters()[0], 1))

	xBindingName := factory.NewIdentifier("x")
	zBindingName := factory.NewIdentifier("z")
	xBinding := factory.NewBindingElement(nil, nil, xBindingName, nil)
	zBinding := factory.NewBindingElement(dotToken, nil, zBindingName, nil)
	arrayPattern := factory.NewBindingPattern(ast.KindArrayBindingPattern, factory.NewNodeList([]*ast.Node{xBinding, zBinding}))
	restArrayParam := factory.NewParameterDeclaration(nil, dotToken, arrayPattern, nil, nil, nil)
	restArraySymbol := makeParameter("restArray", restTuple, restArrayParam)
	emit("tupleLabelFromBinding.paramFixed", c.getTupleElementLabelFromBindingElement(restArrayParam, 0, ElementFlagsRequired))
	emit("tupleLabelFromBinding.paramRest", c.getTupleElementLabelFromBindingElement(restArrayParam, 1, ElementFlagsRest))
	emit("tupleLabelFromBinding.paramRestFixed", c.getTupleElementLabelFromBindingElement(restArrayParam, 1, ElementFlagsRequired))
	emit("tupleLabelFromBinding.arrayRestParam", c.getTupleElementLabel(TupleElementInfo{flags: ElementFlagsRequired}, restArraySymbol, 0))

	plainParam := factory.NewParameterDeclaration(nil, nil, factory.NewIdentifier("p"), nil, nil, nil)
	dottedParam := factory.NewParameterDeclaration(nil, dotToken, factory.NewIdentifier("dotted"), nil, nil, nil)
	emit("tupleLabelFromBinding.plainRequired", c.getTupleElementLabelFromBindingElement(plainParam, 4, ElementFlagsRequired))
	emit("tupleLabelFromBinding.plainOptional", c.getTupleElementLabelFromBindingElement(plainParam, 4, ElementFlagsOptional))
	emit("tupleLabelFromBinding.plainRest", c.getTupleElementLabelFromBindingElement(plainParam, 4, ElementFlagsRest))
	emit("tupleLabelFromBinding.plainVariadic", c.getTupleElementLabelFromBindingElement(plainParam, 4, ElementFlagsVariadic))
	emit("tupleLabelFromBinding.dottedRequired", c.getTupleElementLabelFromBindingElement(dottedParam, 5, ElementFlagsRequired))
	emit("tupleLabelFromBinding.dottedRest", c.getTupleElementLabelFromBindingElement(dottedParam, 5, ElementFlagsRest))
	emit("tupleLabelFromBinding.dottedVariadic", c.getTupleElementLabelFromBindingElement(dottedParam, 5, ElementFlagsVariadic))

	numericParamName := factory.NewNumericLiteral("1", 0)
	nonIdentifierParam := factory.NewParameterDeclaration(nil, nil, numericParamName, nil, nil, nil)
	emit("tupleLabelFromBinding.nonIdentifier", c.getTupleElementLabelFromBindingElement(nonIdentifierParam, 7, ElementFlagsRequired))
	namelessParam := factory.NewParameterDeclaration(nil, nil, nil, nil, nil, nil)
	emit("tupleLabelFromBinding.noName", c.getTupleElementLabelFromBindingElement(namelessParam, 2, ElementFlagsRequired))
	nonRestArrayPattern := factory.NewBindingPattern(ast.KindArrayBindingPattern, factory.NewNodeList([]*ast.Node{xBinding}))
	nonRestArrayParam := factory.NewParameterDeclaration(nil, nil, nonRestArrayPattern, nil, nil, nil)
	emit("tupleLabelFromBinding.arrayNoRest", c.getTupleElementLabelFromBindingElement(nonRestArrayParam, 6, ElementFlagsRequired))
	nonBindingElement := factory.NewOmittedExpression()
	arrayWithHole := factory.NewBindingPattern(ast.KindArrayBindingPattern, factory.NewNodeList([]*ast.Node{nonBindingElement}))
	holeRestParam := factory.NewParameterDeclaration(nil, dotToken, arrayWithHole, nil, nil, nil)
	emit("tupleLabelFromBinding.arrayHole", c.getTupleElementLabelFromBindingElement(holeRestParam, 0, ElementFlagsRequired))

	validNamedTuple := factory.NewNamedTupleMember(nil, factory.NewIdentifier("named"), nil, typeNode)
	invalidParamName := factory.NewParameterDeclaration(nil, nil, arrayPattern, nil, nil, nil)
	validParam := factory.NewParameterDeclaration(nil, nil, factory.NewIdentifier("valid"), nil, nil, nil)
	plainIdentifier := factory.NewIdentifier("ident")
	emit("tupleLabel.validNamed", ast.IsNamedTupleMember(validNamedTuple))
	emit("tupleLabel.validParam", ast.IsParameterDeclaration(validParam) && validParam.Name() != nil && ast.IsIdentifier(validParam.Name()))
	emit("tupleLabel.invalidArrayParam", c.isValidDeclarationForTupleLabel(invalidParamName))
	emit("tupleLabel.invalidIdentifier", c.isValidDeclarationForTupleLabel(plainIdentifier))

	fixedDeclSymbol := makeParameter("fixedDecl", numberType, validParam)
	invalidFixedDeclSymbol := makeParameter("invalidFixedDecl", numberType, invalidParamName)
	namedDeclSymbol := makeParameter("namedDecl", numberType, validNamedTuple)
	noDeclFixedSymbol := makeParameter("noDecl", numberType, nil)
	nameable := newSignature([]*ast.Symbol{fixedDeclSymbol, invalidFixedDeclSymbol, namedDeclSymbol, noDeclFixedSymbol}, SignatureFlagsNone, 0)
	emit("nameable.fixedParam", c.getNameableDeclarationAtPosition(nameable, 0) == validParam)
	emit("nameable.fixedArrayPattern", c.getNameableDeclarationAtPosition(nameable, 1) == nil)
	emit("nameable.fixedNamedTuple", c.getNameableDeclarationAtPosition(nameable, 2) == validNamedTuple)
	emit("nameable.fixedNoDeclaration", c.getNameableDeclarationAtPosition(nameable, 3) == nil)
	emit("nameable.outOfRange", c.getNameableDeclarationAtPosition(nameable, 7) == nil)
	nameableNonTupleRest := newSignature([]*ast.Symbol{makeParameter("rest", numberType, validParam)}, SignatureFlagsHasRestParameter, 0)
	emit("nameable.nonTupleRestParam", c.getNameableDeclarationAtPosition(nameableNonTupleRest, 0) == validParam)
	nameableNonTupleInvalid := newSignature([]*ast.Symbol{makeParameter("rest", numberType, invalidParamName)}, SignatureFlagsHasRestParameter, 0)
	emit("nameable.nonTupleRestInvalid", c.getNameableDeclarationAtPosition(nameableNonTupleInvalid, 0) == nil)
	labeledTuple := makeTuple(
		[]*Type{numberType, stringType},
		[]TupleElementInfo{{flags: ElementFlagsRequired, labeledDeclaration: validNamedTuple}, {flags: ElementFlagsRequired}},
		2,
		2,
		ElementFlagsRequired,
	)
	nameableTuple := newSignature([]*ast.Symbol{makeParameter("rest", labeledTuple, validParam)}, SignatureFlagsHasRestParameter, 0)
	emit("nameable.tupleLabeled", c.getNameableDeclarationAtPosition(nameableTuple, 0) == validNamedTuple)
	emit("nameable.tupleUnlabeledIgnoresRestParam", c.getNameableDeclarationAtPosition(nameableTuple, 1) == nil)
	emit("nameable.tupleOutOfRange", c.getNameableDeclarationAtPosition(nameableTuple, 5) == nil)

	sourceExact := newSignature([]*ast.Symbol{makeParameter("a", numberType, nil), makeParameter("b", stringType, nil)}, SignatureFlagsNone, 2)
	targetExact := newSignature([]*ast.Symbol{makeParameter("x", numberType, nil), makeParameter("y", stringType, nil)}, SignatureFlagsNone, 2)
	sourceOneMin1 := newSignature([]*ast.Symbol{makeParameter("a", numberType, nil)}, SignatureFlagsNone, 1)
	targetTwoMin2 := newSignature([]*ast.Symbol{makeParameter("x", numberType, nil), makeParameter("y", stringType, nil)}, SignatureFlagsNone, 2)
	sourceTwoMin2 := newSignature([]*ast.Symbol{makeParameter("a", numberType, nil), makeParameter("b", stringType, nil)}, SignatureFlagsNone, 2)
	targetOneMin1 := newSignature([]*ast.Symbol{makeParameter("x", numberType, nil)}, SignatureFlagsNone, 1)
	sourceRestMin0 := newSignature([]*ast.Symbol{makeParameter("rest", numberType, nil)}, SignatureFlagsHasRestParameter, 0)
	emit("matching.exact", c.isMatchingSignature(sourceExact, targetExact, false))
	emit("matching.countDiff", c.isMatchingSignature(sourceOneMin1, targetTwoMin2, false))
	emit("matching.partialFewer", c.isMatchingSignature(sourceOneMin1, targetTwoMin2, true))
	emit("matching.partialMore", c.isMatchingSignature(sourceTwoMin2, targetOneMin1, true))
	emit("matching.restDiff", c.isMatchingSignature(sourceRestMin0, targetExact, false))
	emit("matching.restDiffPartial", c.isMatchingSignature(sourceRestMin0, targetExact, true))
	tupleRestAsTwo := newSignature([]*ast.Symbol{makeParameter("rest", fixedTuple, nil)}, SignatureFlagsHasRestParameter, 2)
	emit("matching.tupleRestMatchesFixed", c.isMatchingSignature(tupleRestAsTwo, targetExact, false))

	initExpr := factory.NewNumericLiteral("0", 0)
	thisParam := factory.NewParameterDeclaration(nil, nil, factory.NewIdentifier("this"), nil, nil, nil)
	reqA := factory.NewParameterDeclaration(nil, nil, factory.NewIdentifier("a"), nil, nil, nil)
	reqB := factory.NewParameterDeclaration(nil, nil, factory.NewIdentifier("b"), nil, nil, nil)
	optB := factory.NewParameterDeclaration(nil, nil, factory.NewIdentifier("b"), questionToken, nil, nil)
	initB := factory.NewParameterDeclaration(nil, nil, factory.NewIdentifier("b"), nil, nil, initExpr)
	restParam := factory.NewParameterDeclaration(nil, dotToken, factory.NewIdentifier("rest"), nil, nil, nil)
	twoRequired := factory.NewCallSignatureDeclaration(nil, factory.NewNodeList([]*ast.Node{reqA, reqB}), nil)
	optionalSecond := factory.NewCallSignatureDeclaration(nil, factory.NewNodeList([]*ast.Node{reqA, optB}), nil)
	initializedSecond := factory.NewCallSignatureDeclaration(nil, factory.NewNodeList([]*ast.Node{reqA, initB}), nil)
	restTarget := factory.NewCallSignatureDeclaration(nil, factory.NewNodeList([]*ast.Node{reqA, restParam}), nil)
	thisAndRequired := factory.NewCallSignatureDeclaration(nil, factory.NewNodeList([]*ast.Node{thisParam, reqA}), nil)
	thisOnly := factory.NewCallSignatureDeclaration(nil, factory.NewNodeList([]*ast.Node{thisParam}), nil)
	noTargetParams := factory.NewCallSignatureDeclaration(nil, factory.NewNodeList(nil), nil)
	zeroSignature := newSignature(nil, SignatureFlagsNone, 0)
	oneSignature := newSignature([]*ast.Symbol{makeParameter("a", numberType, nil)}, SignatureFlagsNone, 0)
	twoSignature := newSignature([]*ast.Symbol{makeParameter("a", numberType, nil), makeParameter("b", stringType, nil)}, SignatureFlagsNone, 0)
	restSignature := newSignature([]*ast.Symbol{makeParameter("rest", numberType, nil)}, SignatureFlagsHasRestParameter, 0)
	emit("arity.twoRequired.zero", c.isAritySmaller(zeroSignature, twoRequired))
	emit("arity.twoRequired.one", c.isAritySmaller(oneSignature, twoRequired))
	emit("arity.twoRequired.two", c.isAritySmaller(twoSignature, twoRequired))
	emit("arity.twoRequired.rest", c.isAritySmaller(restSignature, twoRequired))
	emit("arity.optionalSecond.zero", c.isAritySmaller(zeroSignature, optionalSecond))
	emit("arity.optionalSecond.one", c.isAritySmaller(oneSignature, optionalSecond))
	emit("arity.initializedSecond.zero", c.isAritySmaller(zeroSignature, initializedSecond))
	emit("arity.initializedSecond.one", c.isAritySmaller(oneSignature, initializedSecond))
	emit("arity.restTarget.zero", c.isAritySmaller(zeroSignature, restTarget))
	emit("arity.restTarget.one", c.isAritySmaller(oneSignature, restTarget))
	emit("arity.thisAndRequired.zero", c.isAritySmaller(zeroSignature, thisAndRequired))
	emit("arity.thisAndRequired.one", c.isAritySmaller(oneSignature, thisAndRequired))
	emit("arity.thisOnly.zero", c.isAritySmaller(zeroSignature, thisOnly))
	emit("arity.noParams.zero", c.isAritySmaller(zeroSignature, noTargetParams))
	threeRequired := factory.NewCallSignatureDeclaration(nil, factory.NewNodeList([]*ast.Node{reqA, reqB, factory.NewParameterDeclaration(nil, nil, factory.NewIdentifier("c"), nil, nil, nil)}), nil)
	emit("arity.tupleFixed.twoAgainstThree", c.isAritySmaller(twoSignature, threeRequired))
	emit("arity.tupleVariadic.rest", c.isAritySmaller(newSignature([]*ast.Symbol{makeParameter("rest", variadicTuple, nil)}, SignatureFlagsHasRestParameter, 1), twoRequired))

	sigA := c.newSignature(SignatureFlagsNone, factory.NewIdentifier("sigA"), nil, nil, nil, nil, nil, 0)
	sigB := c.newSignature(SignatureFlagsNone, factory.NewIdentifier("sigB"), nil, nil, nil, nil, nil, 0)
	sigC := c.newSignature(SignatureFlagsNone, factory.NewIdentifier("sigC"), nil, nil, nil, nil, nil, 0)
	sigD := c.newSignature(SignatureFlagsNone, factory.NewIdentifier("sigD"), nil, nil, nil, nil, nil, 0)
	sigLabel := func(candidate *Signature) string {
		switch candidate {
		case sigA:
			return "A"
		case sigB:
			return "B"
		case sigC:
			return "C"
		case sigD:
			return "D"
		default:
			return "U"
		}
	}
	someWithLog := func(signatures []*Signature, predicate func(*Signature) bool) (bool, string) {
		var log strings.Builder
		result := someSignature(signatures, func(candidate *Signature) bool {
			log.WriteString(sigLabel(candidate))
			return predicate(candidate)
		})
		return result, log.String()
	}

	result, visited := someWithLog(nil, func(*Signature) bool { return true })
	emit("someSig.nil", result && visited == "")
	emit("someSig.nilVisited", visited)
	result, visited = someWithLog([]*Signature{}, func(*Signature) bool { return true })
	emit("someSig.empty", result && visited == "")
	emit("someSig.emptyVisited", visited)
	result, visited = someWithLog([]*Signature{sigA, sigB, sigC}, func(candidate *Signature) bool { return candidate == sigB })
	emit("someSig.second", result)
	emit("someSig.secondVisited", visited)
	result, visited = someWithLog([]*Signature{sigA, sigB}, func(*Signature) bool { return false })
	emit("someSig.none", result)
	emit("someSig.noneVisited", visited)
	unionComposite := c.newSignature(SignatureFlagsNone, nil, nil, nil, nil, nil, nil, 0)
	unionComposite.setComposite(c, &CompositeSignature{isUnion: true, signatures: []*Signature{sigA, sigB}})
	result, visited = someWithLog([]*Signature{unionComposite, sigC}, func(candidate *Signature) bool { return candidate == sigB })
	emit("someSig.unionChild", result)
	emit("someSig.unionVisited", visited)
	intersectionComposite := c.newSignature(SignatureFlagsNone, nil, nil, nil, nil, nil, nil, 0)
	intersectionComposite.setComposite(c, &CompositeSignature{isUnion: false, signatures: []*Signature{sigA}})
	result, visited = someWithLog([]*Signature{intersectionComposite, sigC}, func(candidate *Signature) bool { return candidate == intersectionComposite })
	emit("someSig.intersectionOuter", result)
	emit("someSig.intersectionVisited", visited)
	result, visited = someWithLog([]*Signature{intersectionComposite}, func(candidate *Signature) bool { return candidate == sigA })
	emit("someSig.intersectionChild", result)
	emit("someSig.intersectionChildVisited", visited)
	emptyUnionComposite := c.newSignature(SignatureFlagsNone, nil, nil, nil, nil, nil, nil, 0)
	emptyUnionComposite.setComposite(c, &CompositeSignature{isUnion: true, signatures: []*Signature{}})
	result, visited = someWithLog([]*Signature{emptyUnionComposite, sigC}, func(candidate *Signature) bool { return candidate == emptyUnionComposite })
	emit("someSig.emptyUnionOuterIgnored", result)
	emit("someSig.emptyUnionVisited", visited)
	nestedInner := c.newSignature(SignatureFlagsNone, nil, nil, nil, nil, nil, nil, 0)
	nestedInner.setComposite(c, &CompositeSignature{isUnion: true, signatures: []*Signature{sigA}})
	nestedOuter := c.newSignature(SignatureFlagsNone, nil, nil, nil, nil, nil, nil, 0)
	nestedOuter.setComposite(c, &CompositeSignature{isUnion: true, signatures: []*Signature{nestedInner}})
	result, visited = someWithLog([]*Signature{nestedOuter}, func(candidate *Signature) bool { return candidate == sigA })
	emit("someSig.nestedLeaf", result)
	emit("someSig.nestedLeafVisited", visited)
	result, visited = someWithLog([]*Signature{nestedOuter}, func(candidate *Signature) bool { return candidate == nestedInner })
	emit("someSig.nestedComposite", result)
	emit("someSig.nestedCompositeVisited", visited)

	plainParameter := factory.NewParameterDeclaration(nil, nil, factory.NewIdentifier("p"), nil, nil, nil)
	restParameterNode := factory.NewParameterDeclaration(nil, dotToken, factory.NewIdentifier("p"), nil, nil, nil)
	bindingWithRest := factory.NewBindingElement(dotToken, nil, factory.NewIdentifier("b"), nil)
	bindingPlain := factory.NewBindingElement(nil, nil, factory.NewIdentifier("b"), nil)
	namedTupleRest := factory.NewNamedTupleMember(dotToken, factory.NewIdentifier("n"), nil, typeNode)
	namedTuplePlain := factory.NewNamedTupleMember(nil, factory.NewIdentifier("n"), nil, typeNode)
	jsxRest := factory.NewJsxExpression(dotToken, nil)
	jsxPlain := factory.NewJsxExpression(nil, nil)
	emit("dotdot.parameterFalse", hasDotDotDotToken(plainParameter))
	emit("dotdot.parameterTrue", hasDotDotDotToken(restParameterNode))
	emit("dotdot.bindingFalse", hasDotDotDotToken(bindingPlain))
	emit("dotdot.bindingTrue", hasDotDotDotToken(bindingWithRest))
	emit("dotdot.namedTupleFalse", hasDotDotDotToken(namedTuplePlain))
	emit("dotdot.namedTupleTrue", hasDotDotDotToken(namedTupleRest))
	emit("dotdot.jsxFalse", hasDotDotDotToken(jsxPlain))
	emit("dotdot.jsxTrue", hasDotDotDotToken(jsxRest))
	emit("dotdot.identifier", hasDotDotDotToken(plainIdentifier))
	emit("dotdot.questionToken", hasDotDotDotToken(questionToken))
}
