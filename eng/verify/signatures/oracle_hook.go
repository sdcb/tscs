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
	"github.com/microsoft/TypeScript/tsc/internal/binder"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/diagnostics"
	"github.com/microsoft/TypeScript/tsc/internal/jsnum"
	"github.com/microsoft/TypeScript/tsc/internal/parser"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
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
	tscsSigEmitInstantiationOracle(emit, factory, makeSymbol)
	tscsSigEmitDeclarationOracle(emit)
	tscsSigEmitRelationsOracle(emit)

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

func tscsSigSameTypeSlice(left, right []*Type) bool {
	if len(left) != len(right) {
		return false
	}
	if len(left) == 0 {
		return (left == nil) == (right == nil)
	}
	return &left[0] == &right[0]
}

func tscsSigSameSymbolSlice(left, right []*ast.Symbol) bool {
	if len(left) != len(right) {
		return false
	}
	if len(left) == 0 {
		return (left == nil) == (right == nil)
	}
	return &left[0] == &right[0]
}

func tscsSigEmitInstantiationOracle(emit func(string, any), factory *ast.NodeFactory, makeSymbol func(string) *ast.Symbol) {
	c := &Checker{}
	c.initializeClosures()
	c.cachedSignatures = make(map[CachedSignatureKey]*Signature)
	c.anyType = c.newIntrinsicType(TypeFlagsAny, "any")
	c.stringType = c.newIntrinsicType(TypeFlagsString, "string")
	c.numberType = c.newIntrinsicType(TypeFlagsNumber, "number")
	c.unknownType = c.newIntrinsicType(TypeFlagsUnknown, "unknown")
	anyType := c.anyType
	stringType := c.stringType
	numberType := c.numberType
	unknownType := c.unknownType

	makeInstSymbol := func(
		name string,
		flags ast.SymbolFlags,
		checkFlags ast.CheckFlags,
		declarations []*ast.Node,
		valueDeclaration *ast.Node,
		resolvedType *Type,
	) *ast.Symbol {
		symbol := makeSymbol(name)
		symbol.SetFlags(flags)
		symbol.SetCheckFlags(checkFlags)
		symbol.SetDeclarations(declarations)
		symbol.SetValueDeclaration(valueDeclaration)
		if resolvedType != nil {
			c.valueSymbolLinks.Get(symbol).resolvedType = resolvedType
		}
		return symbol
	}

	makeTypeParameter := func(
		symbol *ast.Symbol,
		constraint *Type,
		target *Type,
		mapper *TypeMapper,
		isThis bool,
	) *Type {
		typeParam := c.newTypeParameter(symbol)
		data := typeParam.AsTypeParameter()
		data.constraint = constraint
		data.target = target
		data.mapper = mapper
		data.isThisType = isThis
		return typeParam
	}

	newSignature := func(
		flags SignatureFlags,
		declaration *ast.Node,
		typeParameters []*Type,
		thisParameter *ast.Symbol,
		parameters []*ast.Symbol,
		returnType *Type,
		predicate *TypePredicate,
		minArgumentCount int,
	) *Signature {
		return c.newSignature(flags, declaration, typeParameters, thisParameter, parameters, returnType, predicate, minArgumentCount)
	}

	symT := makeSymbol("T")
	symU := makeSymbol("U")
	symV := makeSymbol("V")
	tType := makeTypeParameter(symT, nil, nil, nil, false)
	uType := makeTypeParameter(symU, nil, nil, nil, false)

	thisSymbol := makeInstSymbol("this", ast.SymbolFlagsFunctionScopedVariable, ast.CheckFlagsNone, nil, nil, tType)
	paramA := makeInstSymbol("a", ast.SymbolFlagsFunctionScopedVariable, ast.CheckFlagsNone, nil, nil, tType)
	paramB := makeInstSymbol("b", ast.SymbolFlagsFunctionScopedVariable, ast.CheckFlagsNone, nil, nil, numberType)
	paramC := makeInstSymbol("c", ast.SymbolFlagsFunctionScopedVariable, ast.CheckFlagsNone, nil, nil, tType)
	originalParameters := []*ast.Symbol{paramA, paramB, paramC}
	originalTypeParameters := []*Type{tType}
	mainDeclaration := factory.NewIdentifier("clone-main")
	returnType := c.newIntrinsicType(TypeFlagsBoolean, "boolean")
	originalPredicate := NewTypePredicate(TypePredicateKindIdentifier, "p", 0, returnType)
	originalFlags := SignatureFlagsHasRestParameter |
		SignatureFlagsHasLiteralTypes |
		SignatureFlagsConstruct |
		SignatureFlagsAbstract |
		SignatureFlagsIsUntypedSignatureInJSFile |
		SignatureFlagsIsSignatureCandidateForOverloadFailure |
		SignatureFlagsIsInnerCallChain |
		SignatureFlagsIsOuterCallChain |
		SignatureFlagsIsNonInferrable |
		SignatureFlags(uint32(1)<<31)
	targetSignature := newSignature(SignatureFlagsNone, nil, nil, nil, nil, nil, nil, 0)
	simpleMapper := newSimpleTypeMapper(tType, stringType)
	originalComposite := &CompositeSignature{isUnion: false, signatures: []*Signature{targetSignature}}
	original := newSignature(
		originalFlags,
		mainDeclaration,
		originalTypeParameters,
		thisSymbol,
		originalParameters,
		returnType,
		originalPredicate,
		3,
	)
	original.resolvedMinArgumentCount = 2
	original.target = targetSignature
	original.mapper = simpleMapper
	original.setComposite(c, originalComposite)
	original.flags |= signatureFlagsNoTypePredicate
	original.ensureExtra(c).isolatedSignatureType = returnType

	cloneCountBefore := c.SignatureCount
	cloned := c.cloneSignature(original)
	emit("clone.newIdentity", cloned != original)
	emit("clone.sigCountDelta", c.SignatureCount-cloneCountBefore)
	emit("clone.rawFlags", uint32(cloned.flags))
	emit("clone.flags", uint32(cloned.Flags()))
	emit("clone.declarationSame", cloned.declaration == mainDeclaration)
	emit("clone.typeParamsSameSlice", tscsSigSameTypeSlice(cloned.TypeParameters(), originalTypeParameters))
	emit("clone.thisSame", cloned.ThisParameter() == thisSymbol)
	emit("clone.paramsSameSlice", tscsSigSameSymbolSlice(cloned.parameters, originalParameters))
	emit("clone.min", int(cloned.minArgumentCount))
	emit("clone.resolvedMin", int(cloned.resolvedMinArgumentCount))
	emit("clone.returnNil", cloned.resolvedReturnType == nil)
	emit("clone.predicateNil", cloned.getResolvedTypePredicate(c) == nil)
	emit("clone.targetSame", cloned.target == targetSignature)
	emit("clone.mapperSame", cloned.mapper == simpleMapper)
	emit("clone.compositeSame", cloned.getComposite() == originalComposite)
	emit("clone.isolatedNil", cloned.getIsolatedSignatureType() == nil)

	minimal := newSignature(SignatureFlagsNone, nil, nil, nil, nil, nil, nil, 0)
	minimalClone := c.cloneSignature(minimal)
	emit("clone.minimalExtraNil", minimalClone.extra == nil)
	emit("clone.minimalFlags", uint32(minimalClone.flags))
	emit("clone.minimalParamsNil", minimalClone.parameters == nil)

	unionMembers := []*Signature{targetSignature, minimal}
	unionCountBefore := c.SignatureCount
	unionSignature := c.createUnionSignature(original, unionMembers)
	emit("union.sigCountDelta", c.SignatureCount-unionCountBefore)
	emit("union.newIdentity", unionSignature != original)
	emit("union.targetNil", unionSignature.target == nil)
	emit("union.mapperNil", unionSignature.mapper == nil)
	emit("union.compositeNotSame", unionSignature.getComposite() != originalComposite)
	emit("union.isUnion", unionSignature.getComposite() != nil && unionSignature.getComposite().isUnion)
	unionMemberCount := -1
	if unionSignature.getComposite() != nil && unionSignature.getComposite().signatures != nil {
		unionMemberCount = len(unionSignature.getComposite().signatures)
	}
	emit("union.memberCount", unionMemberCount)
	emit("union.member0Same", unionSignature.getComposite() != nil && len(unionSignature.getComposite().signatures) > 0 && unionSignature.getComposite().signatures[0] == targetSignature)
	emit("union.member1Same", unionSignature.getComposite() != nil && len(unionSignature.getComposite().signatures) > 1 && unionSignature.getComposite().signatures[1] == minimal)
	emit("union.typeParamsSame", tscsSigSameTypeSlice(unionSignature.TypeParameters(), originalTypeParameters))
	emit("union.paramsSame", tscsSigSameSymbolSlice(unionSignature.parameters, originalParameters))
	emit("union.flags", uint32(unionSignature.flags))

	typeParamPair := []*Type{tType, uType}
	typeParamSignatureParams := []*ast.Symbol{makeInstSymbol("x", ast.SymbolFlagsFunctionScopedVariable, ast.CheckFlagsNone, nil, nil, tType)}
	typeParamSignature := newSignature(
		SignatureFlagsHasLiteralTypes|SignatureFlagsConstruct|SignatureFlagsIsInnerCallChain,
		factory.NewIdentifier("tp-signature"),
		typeParamPair,
		nil,
		typeParamSignatureParams,
		nil,
		nil,
		1,
	)
	unchangedMapped := c.getTypeParametersForMapper(typeParamSignature)
	emit("tpMapper.nullList", c.getTypeParametersForMapper(minimal) == nil)
	emptyTypeParamSignature := newSignature(SignatureFlagsNone, nil, []*Type{}, nil, nil, nil, nil, 0)
	emptyMapped := c.getTypeParametersForMapper(emptyTypeParamSignature)
	emit("tpMapper.emptyNonNil", emptyMapped != nil && len(emptyMapped) == 0)
	emit("tpMapper.unchangedSameSlice", tscsSigSameTypeSlice(unchangedMapped, typeParamPair))

	tType.AsTypeParameter().mapper = newSimpleTypeMapper(tType, stringType)
	changedMapped := c.getTypeParametersForMapper(typeParamSignature)
	emit("tpMapper.changedNewSlice", !tscsSigSameTypeSlice(changedMapped, typeParamPair))
	emit("tpMapper.changedFirst", len(changedMapped) > 0 && changedMapped[0] == stringType)
	emit("tpMapper.changedSecondSame", len(changedMapped) > 1 && changedMapped[1] == uType)
	tType.AsTypeParameter().mapper = nil

	singleMapper := c.createSignatureTypeMapper(
		newSignature(SignatureFlagsNone, nil, []*Type{tType}, nil, nil, nil, nil, 0),
		[]*Type{stringType},
	)
	emit("sigMapper.singleKind", int(singleMapper.Kind()))
	emit("sigMapper.singleFirst", singleMapper.Map(tType) == stringType)
	emit("sigMapper.singleOther", singleMapper.Map(numberType) == numberType)

	mapperArgs := []*Type{stringType, numberType}
	arrayMapper := c.createSignatureTypeMapper(typeParamSignature, mapperArgs)
	emit("sigMapper.arrayKind", int(arrayMapper.Kind()))
	emit("sigMapper.arrayFirst", arrayMapper.Map(tType) == stringType)
	emit("sigMapper.arraySecond", arrayMapper.Map(uType) == numberType)
	emit("sigMapper.arrayOther", arrayMapper.Map(anyType) == anyType)
	arrayMapperData := castTypeMapper[ArrayTypeMapper](arrayMapper, TypeMapperKindArray)
	emit("sigMapper.arraySourcesSame", tscsSigSameTypeSlice(arrayMapperData.sources, typeParamPair))
	emit("sigMapper.arrayTargetsSame", tscsSigSameTypeSlice(arrayMapperData.targets, mapperArgs))
	emit("sigMapper.zeroKind", int(c.createSignatureTypeMapper(minimal, nil).Kind()))

	vType := makeTypeParameter(symV, nil, nil, nil, false)
	vType.AsTypeParameter().mapper = newSimpleTypeMapper(vType, numberType)
	mappedTypeParamSignature := newSignature(SignatureFlagsNone, nil, []*Type{vType}, nil, nil, nil, nil, 0)
	remappedMapper := c.createSignatureTypeMapper(mappedTypeParamSignature, []*Type{stringType})
	emit("sigMapper.instantiatedSourceFirst", remappedMapper.Map(numberType) == stringType)
	emit("sigMapper.instantiatedSourceOriginal", remappedMapper.Map(vType) == vType)

	cacheArgsOne := []*Type{stringType, numberType}
	cacheArgsOneCopy := []*Type{stringType, numberType}
	cacheArgsTwo := []*Type{numberType, stringType}
	cachedOne := c.getSignatureInstantiationWithoutFillingInTypeArguments(typeParamSignature, cacheArgsOne)
	emit("cache.firstNew", cachedOne != typeParamSignature)
	emit("cache.count1", len(c.cachedSignatures))
	emit("cache.firstTarget", cachedOne.target == typeParamSignature)
	emit("cache.firstTypeParamsNil", cachedOne.TypeParameters() == nil)
	emit("cache.firstMapT", cachedOne.mapper.Map(tType) == stringType)
	emit("cache.firstMapU", cachedOne.mapper.Map(uType) == numberType)
	emit("cache.firstMinReset", int(cachedOne.resolvedMinArgumentCount))
	emit("cache.firstFlags", cachedOne.flags == (typeParamSignature.flags&SignatureFlagsPropagatingFlags))
	keyedOne, keyedOnePresent := c.cachedSignatures[CachedSignatureKey{sig: typeParamSignature, key: getTypeListKey(cacheArgsOne)}]
	emit("cache.firstKeyPresent", keyedOnePresent && keyedOne == cachedOne)
	cachedOneAgain := c.getSignatureInstantiationWithoutFillingInTypeArguments(typeParamSignature, cacheArgsOneCopy)
	emit("cache.sameArgsHit", cachedOneAgain == cachedOne)
	emit("cache.countAfterHit", len(c.cachedSignatures))
	cachedTwo := c.getSignatureInstantiationWithoutFillingInTypeArguments(typeParamSignature, cacheArgsTwo)
	emit("cache.differentArgsNew", cachedTwo != cachedOne)
	emit("cache.count2", len(c.cachedSignatures))
	emit("cache.secondMapT", cachedTwo.mapper.Map(tType) == numberType)
	emit("cache.secondMapU", cachedTwo.mapper.Map(uType) == stringType)
	cachedNullArgs := c.getSignatureInstantiationWithoutFillingInTypeArguments(typeParamSignature, nil)
	emit("cache.nullArgsNew", cachedNullArgs != cachedOne)
	emit("cache.count3", len(c.cachedSignatures))
	cachedEmptyArgs := c.getSignatureInstantiationWithoutFillingInTypeArguments(typeParamSignature, []*Type{})
	emit("cache.emptyMatchesNullKey", cachedEmptyArgs == cachedNullArgs)
	emit("cache.countAfterEmpty", len(c.cachedSignatures))

	cachedPlainNull := c.getSignatureInstantiationWithoutFillingInTypeArguments(minimal, nil)
	cachedPlainEmpty := c.getSignatureInstantiationWithoutFillingInTypeArguments(minimal, []*Type{})
	emit("cache.plainNullEmptySame", cachedPlainNull == cachedPlainEmpty)
	emit("cache.countAfterPlain", len(c.cachedSignatures))

	otherChecker := &Checker{}
	otherChecker.initializeClosures()
	otherChecker.cachedSignatures = make(map[CachedSignatureKey]*Signature)
	otherCached := otherChecker.getSignatureInstantiationWithoutFillingInTypeArguments(typeParamSignature, cacheArgsOne)
	emit("cache.otherCheckerSeparate", otherCached != cachedOne)
	emit("cache.otherCheckerCount", len(otherChecker.cachedSignatures))
	emit("cache.mainCountAfterOther", len(c.cachedSignatures))

	directInstantiation := c.createSignatureInstantiation(typeParamSignature, cacheArgsOne)
	emit("cache.directNewIdentity", directInstantiation != cachedOne)
	emit("cache.directNoCacheAdd", len(c.cachedSignatures))
	emit("cache.directMapT", directInstantiation.mapper.Map(tType) == stringType)

	erasedPlain := c.getErasedSignature(minimal)
	emit("erased.plainSame", erasedPlain == minimal)
	emit("erased.countAfterPlain", len(c.cachedSignatures))
	erasedEmpty := c.getErasedSignature(emptyTypeParamSignature)
	emit("erased.emptySame", erasedEmpty == emptyTypeParamSignature)
	emit("erased.countAfterEmpty", len(c.cachedSignatures))
	erased := c.getErasedSignature(typeParamSignature)
	emit("erased.newSignature", erased != typeParamSignature)
	emit("erased.count1", len(c.cachedSignatures))
	emit("erased.typeParamsNil", erased.TypeParameters() == nil)
	emit("erased.targetSame", erased.target == typeParamSignature)
	emit("erased.mapperKind", int(erased.mapper.Kind()))
	emit("erased.mapFirstAny", erased.mapper.Map(tType) == anyType)
	emit("erased.mapSecondAny", erased.mapper.Map(uType) == anyType)
	emit("erased.flags", erased.flags == (typeParamSignature.flags&SignatureFlagsPropagatingFlags))
	erasedKeyed, erasedKeyPresent := c.cachedSignatures[CachedSignatureKey{sig: typeParamSignature, key: SignatureKeyErased}]
	emit("erased.keyPresent", erasedKeyPresent && erasedKeyed == erased)
	erasedAgain := c.getErasedSignature(typeParamSignature)
	emit("erased.cacheHit", erasedAgain == erased)
	emit("erased.countAfterHit", len(c.cachedSignatures))

	basePlain := c.getBaseSignature(minimal)
	emit("base.plainSame", basePlain == minimal)
	emit("base.countAfterPlain", len(c.cachedSignatures))
	baseUnconstrained := c.getBaseSignature(typeParamSignature)
	emit("base.unconstrainedNew", baseUnconstrained != typeParamSignature)
	emit("base.unconstrainedCount", len(c.cachedSignatures))
	emit("base.unconstrainedTypeParamsNil", baseUnconstrained.TypeParameters() == nil)
	emit("base.unconstrainedTarget", baseUnconstrained.target == typeParamSignature)
	emit("base.unconstrainedKind", int(baseUnconstrained.mapper.Kind()))
	emit("base.unconstrainedTUnknown", baseUnconstrained.mapper.Map(tType) == unknownType)
	emit("base.unconstrainedUUnknown", baseUnconstrained.mapper.Map(uType) == unknownType)
	baseKeyed, baseKeyPresent := c.cachedSignatures[CachedSignatureKey{sig: typeParamSignature, key: SignatureKeyBase}]
	emit("base.unconstrainedKeyPresent", baseKeyPresent && baseKeyed == baseUnconstrained)
	emit("base.unconstrainedHit", c.getBaseSignature(typeParamSignature) == baseUnconstrained)
	emit("base.unconstrainedCountAfterHit", len(c.cachedSignatures))

	constrainedT := makeTypeParameter(makeInstSymbol("CT", ast.SymbolFlagsNone, ast.CheckFlagsNone, nil, nil, nil), stringType, nil, nil, false)
	constrainedU := makeTypeParameter(makeInstSymbol("CU", ast.SymbolFlagsNone, ast.CheckFlagsNone, nil, nil, nil), constrainedT, nil, nil, false)
	constrainedSignature := newSignature(SignatureFlagsNone, nil, []*Type{constrainedT, constrainedU}, nil, nil, nil, nil, 0)
	baseConstrained := c.getBaseSignature(constrainedSignature)
	emit("base.constrainedCount", len(c.cachedSignatures))
	emit("base.constrainedT", baseConstrained.mapper.Map(constrainedT) == stringType)
	emit("base.constrainedU", baseConstrained.mapper.Map(constrainedU) == stringType)
	emit("base.constrainedHit", c.getBaseSignature(constrainedSignature) == baseConstrained)

	cyclicType := makeTypeParameter(makeInstSymbol("CY", ast.SymbolFlagsNone, ast.CheckFlagsNone, nil, nil, nil), nil, nil, nil, false)
	cyclicType.AsTypeParameter().constraint = cyclicType
	freeType := makeTypeParameter(makeInstSymbol("FREE", ast.SymbolFlagsNone, ast.CheckFlagsNone, nil, nil, nil), nil, nil, nil, false)
	cyclicSignature := newSignature(SignatureFlagsNone, nil, []*Type{cyclicType, freeType}, nil, nil, nil, nil, 0)
	baseCyclic := c.getBaseSignature(cyclicSignature)
	emit("base.cyclicCount", len(c.cachedSignatures))
	emit("base.cyclicSelfUnknown", baseCyclic.mapper.Map(cyclicType) == unknownType)
	emit("base.cyclicFreeUnknown", baseCyclic.mapper.Map(freeType) == unknownType)

	stringKeyword := factory.NewKeywordTypeNode(ast.KindStringKeyword)
	thisKeyword := factory.NewThisTypeNode()
	arrayString := factory.NewArrayTypeNode(stringKeyword)
	arrayThis := factory.NewArrayTypeNode(thisKeyword)
	refEmpty := factory.NewTypeReferenceNode(factory.NewIdentifier("Box"), nil)
	refString := factory.NewTypeReferenceNode(factory.NewIdentifier("Box"), factory.NewNodeList([]*ast.Node{stringKeyword}))
	refThis := factory.NewTypeReferenceNode(factory.NewIdentifier("Box"), factory.NewNodeList([]*ast.Node{thisKeyword}))
	literalTypeNode := factory.NewLiteralTypeNode(factory.NewStringLiteral("lit", 0))
	emit("thisless.typeString", isThislessType(stringKeyword))
	emit("thisless.typeArrayString", isThislessType(arrayString))
	emit("thisless.typeArrayThis", isThislessType(arrayThis))
	emit("thisless.typeRefEmpty", isThislessType(refEmpty))
	emit("thisless.typeRefString", isThislessType(refString))
	emit("thisless.typeRefThis", isThislessType(refThis))
	emit("thisless.typeLiteral", isThislessType(literalTypeNode))

	stringParam := factory.NewParameterDeclaration(nil, nil, factory.NewIdentifier("p"), nil, stringKeyword, nil)
	bareParam := factory.NewParameterDeclaration(nil, nil, factory.NewIdentifier("bare"), nil, nil, nil)
	initializedParam := factory.NewParameterDeclaration(nil, nil, factory.NewIdentifier("init"), nil, nil, factory.NewNumericLiteral("0", 0))
	thisParamNode := factory.NewParameterDeclaration(nil, nil, factory.NewIdentifier("self"), nil, thisKeyword, nil)
	emit("thisless.varTyped", isThislessVariableLikeDeclaration(stringParam))
	emit("thisless.varBare", isThislessVariableLikeDeclaration(bareParam))
	emit("thisless.varInitialized", isThislessVariableLikeDeclaration(initializedParam))
	emit("thisless.varThisType", isThislessVariableLikeDeclaration(thisParamNode))

	constraintString := factory.NewTypeParameterDeclaration(nil, factory.NewIdentifier("T"), stringKeyword, nil, nil)
	constraintThis := factory.NewTypeParameterDeclaration(nil, factory.NewIdentifier("T"), thisKeyword, nil, nil)
	stringMethod := factory.NewMethodDeclaration(
		nil,
		nil,
		factory.NewIdentifier("m"),
		nil,
		factory.NewNodeList([]*ast.Node{constraintString}),
		factory.NewNodeList([]*ast.Node{stringParam}),
		stringKeyword,
		nil,
		nil,
	)
	thisReturnMethod := factory.NewMethodDeclaration(
		nil,
		nil,
		factory.NewIdentifier("m"),
		nil,
		nil,
		factory.NewNodeList([]*ast.Node{stringParam}),
		thisKeyword,
		nil,
		nil,
	)
	thisParamMethod := factory.NewMethodDeclaration(
		nil,
		nil,
		factory.NewIdentifier("m"),
		nil,
		nil,
		factory.NewNodeList([]*ast.Node{thisParamNode}),
		stringKeyword,
		nil,
		nil,
	)
	thisConstraintMethod := factory.NewMethodDeclaration(
		nil,
		nil,
		factory.NewIdentifier("m"),
		nil,
		factory.NewNodeList([]*ast.Node{constraintThis}),
		factory.NewNodeList([]*ast.Node{stringParam}),
		stringKeyword,
		nil,
		nil,
	)
	emit("thisless.functionTrue", isThislessFunctionLikeDeclaration(stringMethod))
	emit("thisless.functionReturnThis", isThislessFunctionLikeDeclaration(thisReturnMethod))
	emit("thisless.functionParamThis", isThislessFunctionLikeDeclaration(thisParamMethod))
	emit("thisless.functionConstraintThis", isThislessFunctionLikeDeclaration(thisConstraintMethod))

	symbolThislessParam := makeInstSymbol("thislessParam", ast.SymbolFlagsFunctionScopedVariable, ast.CheckFlagsNone, []*ast.Node{stringParam}, nil, nil)
	symbolThisParam := makeInstSymbol("thisParam", ast.SymbolFlagsFunctionScopedVariable, ast.CheckFlagsNone, []*ast.Node{thisParamNode}, nil, nil)
	symbolStringMethod := makeInstSymbol("stringMethod", ast.SymbolFlagsMethod, ast.CheckFlagsNone, []*ast.Node{stringMethod}, nil, nil)
	symbolMultiDecl := makeInstSymbol("multi", ast.SymbolFlagsFunctionScopedVariable, ast.CheckFlagsNone, []*ast.Node{stringParam, bareParam}, nil, nil)
	emit("thisless.symbolParamTrue", isThisless(symbolThislessParam))
	emit("thisless.symbolParamFalse", isThisless(symbolThisParam))
	emit("thisless.symbolMethodTrue", isThisless(symbolStringMethod))
	emit("thisless.symbolMultiFalse", isThisless(symbolMultiDecl))

	symbolChecker := &Checker{}
	symbolChecker.initializeClosures()
	thisTypeParameter := symbolChecker.newTypeParameter(makeSymbol("thisTP"))
	thisTypeParameter.AsTypeParameter().isThisType = true
	thisOnlyMapper := newSimpleTypeMapper(thisTypeParameter, stringType)
	emit("thisOnly.maps", thisOnlyMapper.MapsThisOnly())
	emit("instSymbol.nullSymbol", symbolChecker.instantiateSymbol(nil, thisOnlyMapper) == nil)
	plainLinkSymbol := makeSymbol("plain")
	plainLinkSymbol.SetFlags(ast.SymbolFlagsFunctionScopedVariable)
	emit("instSymbol.nullMapper", symbolChecker.instantiateSymbol(plainLinkSymbol, nil) == plainLinkSymbol)

	thislessSymbol := makeInstSymbol("thisless", ast.SymbolFlagsFunctionScopedVariable, ast.CheckFlagsNone, []*ast.Node{stringParam}, stringParam, nil)
	emit("instSymbol.thislessFastPath", symbolChecker.instantiateSymbol(thislessSymbol, thisOnlyMapper) == thislessSymbol)
	emit("instSymbol.thislessCount", symbolChecker.SymbolCount)
	thisSymbolDecl := makeInstSymbol("usesThis", ast.SymbolFlagsFunctionScopedVariable, ast.CheckFlagsNone, []*ast.Node{thisParamNode}, thisParamNode, nil)
	thisInstantiated := symbolChecker.instantiateSymbol(thisSymbolDecl, thisOnlyMapper)
	emit("instSymbol.thisNew", thisInstantiated != thisSymbolDecl)
	emit("instSymbol.thisCount", symbolChecker.SymbolCount)
	emit("instSymbol.thisCheckFlags", uint32(thisInstantiated.CheckFlags()))
	var thisTransient uint32
	if thisInstantiated != thisSymbolDecl {
		thisTransient = uint32(thisInstantiated.Flags() & ast.SymbolFlagsTransient)
	}
	emit("instSymbol.thisFlags", thisTransient)
	thisInstantiatedLinks := symbolChecker.valueSymbolLinks.Get(thisInstantiated)
	emit("instSymbol.thisTarget", thisInstantiatedLinks.target == thisSymbolDecl)
	emit("instSymbol.thisMapper", thisInstantiatedLinks.mapper == thisOnlyMapper)
	emit("instSymbol.thisName", thisInstantiated.Name())

	constantSymbol := makeInstSymbol("constant", ast.SymbolFlagsFunctionScopedVariable, ast.CheckFlagsNone, nil, nil, numberType)
	emit("instSymbol.constantFastPath", symbolChecker.instantiateSymbol(constantSymbol, thisOnlyMapper) == constantSymbol)
	variableSymbol := makeInstSymbol("variable", ast.SymbolFlagsFunctionScopedVariable, ast.CheckFlagsNone, nil, nil, tType)
	variableInstantiated := symbolChecker.instantiateSymbol(variableSymbol, thisOnlyMapper)
	emit("instSymbol.variableNew", variableInstantiated != variableSymbol)
	emit("instSymbol.variableCount", symbolChecker.SymbolCount)

	setterSymbol := makeInstSymbol("setter", ast.SymbolFlagsProperty|ast.SymbolFlagsSetAccessor, ast.CheckFlagsNone, nil, nil, numberType)
	setterNoWrite := symbolChecker.instantiateSymbol(setterSymbol, thisOnlyMapper)
	emit("instSymbol.setterNoWriteNew", setterNoWrite != setterSymbol)
	symbolChecker.valueSymbolLinks.Get(setterSymbol).setWriteType(symbolChecker, numberType)
	emit("instSymbol.setterConstantWriteFastPath", symbolChecker.instantiateSymbol(setterSymbol, thisOnlyMapper) == setterSymbol)
	symbolChecker.valueSymbolLinks.Get(setterSymbol).setWriteType(symbolChecker, tType)
	setterVariableWrite := symbolChecker.instantiateSymbol(setterSymbol, thisOnlyMapper)
	emit("instSymbol.setterVariableWriteNew", setterVariableWrite != setterSymbol)

	preserveSymbol := makeInstSymbol(
		"preserved",
		ast.SymbolFlagsFunctionScopedVariable|ast.SymbolFlagsOptional,
		ast.CheckFlagsReadonly|
			ast.CheckFlagsLate|
			ast.CheckFlagsOptionalParameter|
			ast.CheckFlagsRestParameter|
			ast.CheckFlagsSyntheticProperty|
			ast.CheckFlagsMapped,
		nil,
		nil,
		tType,
	)
	symbolChecker.valueSymbolLinks.Get(preserveSymbol).setNameType(symbolChecker, stringType)
	preserved := symbolChecker.instantiateSymbol(preserveSymbol, thisOnlyMapper)
	emit("instSymbol.preserveCheckFlags", uint32(preserved.CheckFlags()))
	emit("instSymbol.preserveFlags", uint32(preserved.Flags()))
	emit("instSymbol.preserveNameType", symbolChecker.valueSymbolLinks.Get(preserved).getNameType() == stringType)
	preserveSymbol.SetName("preservedRenamed")
	emit("instSymbol.sharedName", preserved.Name())
	emit("instSymbol.sharedDeclarations", preserved.Declarations() == nil && preserveSymbol.Declarations() == nil || len(preserved.Declarations()) == len(preserveSymbol.Declarations()))

	chainOriginal := makeInstSymbol("chain", ast.SymbolFlagsFunctionScopedVariable, ast.CheckFlagsNone, nil, nil, tType)
	mapperOne := newSimpleTypeMapper(tType, uType)
	chainFirst := symbolChecker.instantiateSymbol(chainOriginal, mapperOne)
	mapperTwo := newSimpleTypeMapper(uType, stringType)
	chainSecond := symbolChecker.instantiateSymbol(chainFirst, mapperTwo)
	chainSecondLinks := symbolChecker.valueSymbolLinks.Get(chainSecond)
	emit("instSymbol.chainNew", chainSecond != chainFirst)
	emit("instSymbol.chainTargetOriginal", chainSecondLinks.target == chainOriginal)
	emit("instSymbol.chainCompositeKind", int(chainSecondLinks.mapper.Kind()))
	emit("instSymbol.chainMapOriginal", chainSecondLinks.mapper.Map(tType) == stringType)
	emit("instSymbol.chainMapIntermediate", chainSecondLinks.mapper.Map(uType) == stringType)

	sharedSource := makeInstSymbol(
		"shared",
		ast.SymbolFlagsFunctionScopedVariable|ast.SymbolFlagsOptional,
		ast.CheckFlagsNone,
		[]*ast.Node{stringParam},
		stringParam,
		nil,
	)
	wrapChecker := &Checker{SymbolCount: ^uint32(0)}
	wrapped := wrapChecker.newSharedDataSymbol(sharedSource)
	emit("sharedSymbol.counterWrap", wrapChecker.SymbolCount)
	emit("sharedSymbol.flags", uint32(wrapped.Flags()))
	emit("sharedSymbol.name", wrapped.Name())
	sharedSource.SetName("sharedRenamed")
	emit("sharedSymbol.sharedMutation", wrapped.Name())

	fixedConst1 := makeInstSymbol("c1", ast.SymbolFlagsFunctionScopedVariable, ast.CheckFlagsNone, nil, nil, numberType)
	fixedConst2 := makeInstSymbol("c2", ast.SymbolFlagsFunctionScopedVariable, ast.CheckFlagsNone, nil, nil, stringType)
	fixedVar := makeInstSymbol("v", ast.SymbolFlagsFunctionScopedVariable, ast.CheckFlagsNone, nil, nil, tType)
	unchangedSymbols := []*ast.Symbol{fixedConst1, fixedConst2}
	mixedSymbols := []*ast.Symbol{fixedConst1, fixedVar, fixedConst2}
	emptySymbols := []*ast.Symbol{}
	listChecker := &Checker{}
	listChecker.initializeClosures()
	emit("instSymbols.nil", listChecker.instantiateSymbols(nil, mapperOne) == nil)
	emptyInstantiated := listChecker.instantiateSymbols(emptySymbols, mapperOne)
	emit("instSymbols.emptySame", tscsSigSameSymbolSlice(emptyInstantiated, emptySymbols))
	symbolListBefore := listChecker.SymbolCount
	unchangedInstantiated := listChecker.instantiateSymbols(unchangedSymbols, mapperOne)
	emit("instSymbols.unchangedSameSlice", tscsSigSameSymbolSlice(unchangedInstantiated, unchangedSymbols))
	emit("instSymbols.unchangedNoAlloc", listChecker.SymbolCount-symbolListBefore)
	mixedInstantiated := listChecker.instantiateSymbols(mixedSymbols, mapperOne)
	emit("instSymbols.mixedNewSlice", !tscsSigSameSymbolSlice(mixedInstantiated, mixedSymbols))
	emit("instSymbols.mixedFirstSame", mixedInstantiated[0] == fixedConst1)
	emit("instSymbols.mixedSecondTarget", listChecker.valueSymbolLinks.Get(mixedInstantiated[1]).target == fixedVar)
	emit("instSymbols.mixedThirdSame", mixedInstantiated[2] == fixedConst2)
	emit("instSymbols.mixedAlloc", listChecker.SymbolCount-symbolListBefore)

	instChecker := &Checker{}
	instChecker.initializeClosures()
	instChecker.anyType = anyType
	instChecker.unknownType = unknownType
	instThis := makeInstSymbol("instThis", ast.SymbolFlagsFunctionScopedVariable, ast.CheckFlagsNone, nil, nil, tType)
	instA := makeInstSymbol(
		"instA",
		ast.SymbolFlagsFunctionScopedVariable|ast.SymbolFlagsOptional,
		ast.CheckFlagsReadonly|ast.CheckFlagsOptionalParameter|ast.CheckFlagsRestParameter,
		nil,
		nil,
		tType,
	)
	instB := makeInstSymbol("instB", ast.SymbolFlagsFunctionScopedVariable, ast.CheckFlagsNone, nil, nil, numberType)
	instC := makeInstSymbol("instC", ast.SymbolFlagsFunctionScopedVariable, ast.CheckFlagsNone, nil, nil, tType)
	instOriginalParams := []*ast.Symbol{instA, instB, instC}
	nonGeneric := instChecker.newSignature(
		originalFlags,
		factory.NewIdentifier("non-generic"),
		nil,
		instThis,
		instOriginalParams,
		returnType,
		originalPredicate,
		2,
	)
	nonGeneric.setComposite(instChecker, originalComposite)
	nonGeneric.flags |= signatureFlagsNoTypePredicate
	instSigBefore := instChecker.SignatureCount
	instSymBefore := instChecker.SymbolCount
	instNonGeneric := instChecker.instantiateSignature(nonGeneric, thisOnlyMapper)
	emit("instantiate.sigCountDelta", instChecker.SignatureCount-instSigBefore)
	emit("instantiate.symCountDelta", instChecker.SymbolCount-instSymBefore)
	emit("instantiate.flagsMasked", instNonGeneric.flags == (originalFlags&SignatureFlagsPropagatingFlags))
	emit("instantiate.noPredicateStripped", instNonGeneric.flags&signatureFlagsNoTypePredicate == 0)
	emit("instantiate.targetOriginal", instNonGeneric.target == nonGeneric)
	emit("instantiate.mapperSame", instNonGeneric.mapper == thisOnlyMapper)
	emit("instantiate.typeParamsNil", instNonGeneric.TypeParameters() == nil)
	emit("instantiate.declarationSame", instNonGeneric.declaration == nonGeneric.declaration)
	emit("instantiate.minCopied", int(instNonGeneric.minArgumentCount))
	emit("instantiate.resolvedMinReset", int(instNonGeneric.resolvedMinArgumentCount))
	emit("instantiate.returnNil", instNonGeneric.resolvedReturnType == nil)
	emit("instantiate.predicateNil", instNonGeneric.getResolvedTypePredicate(instChecker) == nil)
	emit("instantiate.compositeNil", instNonGeneric.getComposite() == nil)
	emit("instantiate.paramsNewSlice", !tscsSigSameSymbolSlice(instNonGeneric.parameters, instOriginalParams))
	emit("instantiate.thisInstantiated", instNonGeneric.ThisParameter() != instThis)
	emit("instantiate.thisTarget", instChecker.valueSymbolLinks.Get(instNonGeneric.ThisParameter()).target == instThis)
	emit("instantiate.param0Instantiated", instNonGeneric.parameters[0] != instA)
	emit("instantiate.param0Target", instChecker.valueSymbolLinks.Get(instNonGeneric.parameters[0]).target == instA)
	emit("instantiate.param0CheckFlags", uint32(instNonGeneric.parameters[0].CheckFlags()))
	emit("instantiate.param0SymbolFlags", uint32(instNonGeneric.parameters[0].Flags()))
	emit("instantiate.param1Same", instNonGeneric.parameters[1] == instB)
	emit("instantiate.param2Instantiated", instNonGeneric.parameters[2] != instC)
	emit("instantiate.param0Map", instChecker.valueSymbolLinks.Get(instNonGeneric.parameters[0]).mapper.Map(tType) == stringType)

	nullMapSigBefore := instChecker.SignatureCount
	nullMapSymBefore := instChecker.SymbolCount
	nullMapped := instChecker.instantiateSignature(nonGeneric, nil)
	emit("instantiate.nullMapSigDelta", instChecker.SignatureCount-nullMapSigBefore)
	emit("instantiate.nullMapSymDelta", instChecker.SymbolCount-nullMapSymBefore)
	emit("instantiate.nullMapMapperNil", nullMapped.mapper == nil)
	emit("instantiate.nullMapParamsSame", tscsSigSameSymbolSlice(nullMapped.parameters, instOriginalParams))
	emit("instantiate.nullMapThisSame", nullMapped.ThisParameter() == instThis)

	genericParams := []*Type{tType, uType}
	genThis := makeInstSymbol("genThis", ast.SymbolFlagsFunctionScopedVariable, ast.CheckFlagsNone, nil, nil, tType)
	genA := makeInstSymbol("genA", ast.SymbolFlagsFunctionScopedVariable, ast.CheckFlagsNone, nil, nil, tType)
	genB := makeInstSymbol("genB", ast.SymbolFlagsFunctionScopedVariable, ast.CheckFlagsNone, nil, nil, uType)
	genC := makeInstSymbol("genC", ast.SymbolFlagsFunctionScopedVariable, ast.CheckFlagsNone, nil, nil, numberType)
	genOriginalParams := []*ast.Symbol{genA, genB, genC}
	genericSignature := instChecker.newSignature(
		SignatureFlagsHasLiteralTypes|SignatureFlagsConstruct|SignatureFlagsIsInnerCallChain,
		factory.NewIdentifier("generic"),
		genericParams,
		genThis,
		genOriginalParams,
		returnType,
		originalPredicate,
		2,
	)
	genericSignature.setComposite(instChecker, originalComposite)
	pairMapper := newTypeMapper([]*Type{tType, uType}, []*Type{stringType, numberType})
	genSigBefore := instChecker.SignatureCount
	genSymBefore := instChecker.SymbolCount
	instantiatedGeneric := instChecker.instantiateSignatureEx(genericSignature, pairMapper, false)
	emit("instantiate.genericSigDelta", instChecker.SignatureCount-genSigBefore)
	emit("instantiate.genericSymDelta", instChecker.SymbolCount-genSymBefore)
	freshParams := instantiatedGeneric.TypeParameters()
	freshLen := -1
	if freshParams != nil {
		freshLen = len(freshParams)
	}
	emit("instantiate.genericFreshLen", freshLen)
	emit("instantiate.genericFirstFresh", len(freshParams) > 0 && freshParams[0] != tType)
	emit("instantiate.genericFirstTarget", len(freshParams) > 0 && freshParams[0].Target() == tType)
	emit("instantiate.genericFirstSymbolSame", len(freshParams) > 0 && freshParams[0].Symbol() == symT)
	emit("instantiate.genericSecondFresh", len(freshParams) > 1 && freshParams[1] != uType)
	emit("instantiate.genericSecondTarget", len(freshParams) > 1 && freshParams[1].Target() == uType)
	emit("instantiate.genericSecondSymbolSame", len(freshParams) > 1 && freshParams[1].Symbol() == symU)
	emit("instantiate.genericFreshMapper", len(freshParams) > 0 && freshParams[0].AsTypeParameter().mapper == instantiatedGeneric.mapper)
	emit("instantiate.genericFreshSecondMapper", len(freshParams) > 1 && freshParams[1].AsTypeParameter().mapper == instantiatedGeneric.mapper)
	emit("instantiate.genericMapperComposite", int(instantiatedGeneric.mapper.Kind()))
	emit("instantiate.genericMapOriginal", len(freshParams) > 0 && instantiatedGeneric.mapper.Map(tType) == freshParams[0])
	emit("instantiate.genericMapSecond", len(freshParams) > 1 && instantiatedGeneric.mapper.Map(uType) == freshParams[1])
	emit("instantiate.genericMapPrimitive", instantiatedGeneric.mapper.Map(stringType) == stringType)
	emit("instantiate.originalTUnmapped", tType.AsTypeParameter().mapper == nil)
	emit("instantiate.originalUUnmapped", uType.AsTypeParameter().mapper == nil)
	emit("instantiate.genericParamsNew", !tscsSigSameSymbolSlice(instantiatedGeneric.parameters, genOriginalParams))
	emit("instantiate.genericParamAMapped", len(freshParams) > 0 && instChecker.valueSymbolLinks.Get(instantiatedGeneric.parameters[0]).mapper.Map(tType) == freshParams[0])
	emit("instantiate.genericParamBMapped", len(freshParams) > 1 && instChecker.valueSymbolLinks.Get(instantiatedGeneric.parameters[1]).mapper.Map(uType) == freshParams[1])
	emit("instantiate.genericParamCSame", instantiatedGeneric.parameters[2] == genC)
	emit("instantiate.genericThisNew", instantiatedGeneric.ThisParameter() != genThis)
	emit("instantiate.genericFlags", instChecker.SignatureCount > 0 && instantiatedGeneric.flags == ((SignatureFlagsHasLiteralTypes|SignatureFlagsConstruct|SignatureFlagsIsInnerCallChain)&SignatureFlagsPropagatingFlags))
	emit("instantiate.genericTarget", instantiatedGeneric.target == genericSignature)
	emit("instantiate.genericReturnNil", instantiatedGeneric.resolvedReturnType == nil)
	emit("instantiate.genericPredicateNil", instantiatedGeneric.getResolvedTypePredicate(instChecker) == nil)
	emit("instantiate.genericCompositeNil", instantiatedGeneric.getComposite() == nil)

	eraseSigBefore := instChecker.SignatureCount
	eraseSymBefore := instChecker.SymbolCount
	erasedGeneric := instChecker.instantiateSignatureEx(genericSignature, pairMapper, true)
	emit("instantiate.eraseSigDelta", instChecker.SignatureCount-eraseSigBefore)
	emit("instantiate.eraseSymDelta", instChecker.SymbolCount-eraseSymBefore)
	emit("instantiate.eraseTypeParamsNil", erasedGeneric.TypeParameters() == nil)
	emit("instantiate.eraseMapperSame", erasedGeneric.mapper == pairMapper)
	emit("instantiate.eraseMapT", instChecker.valueSymbolLinks.Get(erasedGeneric.parameters[0]).mapper.Map(tType) == stringType)
	emit("instantiate.eraseMapU", instChecker.valueSymbolLinks.Get(erasedGeneric.parameters[1]).mapper.Map(uType) == numberType)
	emit("instantiate.eraseParamCSame", erasedGeneric.parameters[2] == genC)

	normalInstantiated := instChecker.instantiateSignature(genericSignature, pairMapper)
	emit("instantiate.normalRetainsTypeParams", len(normalInstantiated.TypeParameters()) == 2)
	emit("instantiate.normalMapperComposite", int(normalInstantiated.mapper.Kind()))

	signatureList := []*Signature{nonGeneric, genericSignature}
	emptySignatureList := []*Signature{}
	listSigBefore := instChecker.SignatureCount
	emit("instSignatures.nil", instChecker.instantiateSignatures(nil, thisOnlyMapper) == nil)
	emptySignatures := instChecker.instantiateSignatures(emptySignatureList, thisOnlyMapper)
	emit("instSignatures.emptySame", tscsSigSameSignatureSlice(emptySignatures, emptySignatureList))
	instantiatedList := instChecker.instantiateSignatures(signatureList, thisOnlyMapper)
	emit("instSignatures.newSlice", !tscsSigSameSignatureSlice(instantiatedList, signatureList))
	emit("instSignatures.firstTarget", instantiatedList[0].target == nonGeneric)
	emit("instSignatures.secondTarget", instantiatedList[1].target == genericSignature)
	emit("instSignatures.secondFreshParams", len(instantiatedList[1].TypeParameters()) == 2)
	emit("instSignatures.signatureDelta", instChecker.SignatureCount-listSigBefore)

	counterChecker := &Checker{}
	emit("counter.symbolInitial", counterChecker.SymbolCount)
	createdSymbol := counterChecker.newSymbol(ast.SymbolFlagsFunctionScopedVariable, "created")
	emit("counter.afterNewSymbol", counterChecker.SymbolCount)
	emit("counter.newSymbolTransient", createdSymbol.Flags()&ast.SymbolFlagsTransient != 0)
	sharedCreated := counterChecker.newSharedDataSymbol(createdSymbol)
	emit("counter.afterSharedData", counterChecker.SymbolCount)
	emit("counter.sharedNameBefore", sharedCreated.Name())
	createdSymbol.SetName("createdRenamed")
	emit("counter.sharedNameMutated", sharedCreated.Name())
	explicitSymbol := counterChecker.newSymbolEx(ast.SymbolFlagsProperty, "explicit", ast.CheckFlagsReadonly)
	emit("counter.afterNewSymbolEx", counterChecker.SymbolCount)
	emit("counter.explicitCheckFlags", uint32(explicitSymbol.CheckFlags()))
	emit("counter.explicitFlags", uint32(explicitSymbol.Flags()))
	emit("counter.signatureInitial", counterChecker.SignatureCount)
	counterSignatureOne := counterChecker.newSignature(
		SignatureFlagsNone,
		factory.NewIdentifier("counter-one"),
		nil,
		nil,
		nil,
		nil,
		nil,
		0,
	)
	emit("counter.afterSignatureOne", counterChecker.SignatureCount)
	emit("counter.signatureOneIdMatches", uint32(counterSignatureOne.Id()) == counterChecker.SignatureCount)
	counterSignatureTwo := counterChecker.newSignature(
		SignatureFlagsConstruct,
		factory.NewIdentifier("counter-two"),
		nil,
		nil,
		nil,
		nil,
		nil,
		0,
	)
	emit("counter.afterSignatureTwo", counterChecker.SignatureCount)
	emit("counter.signatureTwoIdMatches", uint32(counterSignatureTwo.Id()) == counterChecker.SignatureCount)
	emit("counter.signatureIdsDistinct", counterSignatureOne.Id() != counterSignatureTwo.Id())
}

func tscsSigSameSignatureSlice(left, right []*Signature) bool {
	if len(left) != len(right) {
		return false
	}
	if len(left) == 0 {
		return (left == nil) == (right == nil)
	}
	return &left[0] == &right[0]
}

func tscsSigInitializeDeclarationPrimitives(c *Checker) {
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

func tscsSigNewDeclarationChecker() *Checker {
	c := &Checker{
		strictNullChecks:          true,
		exactOptionalPropertyTypes: false,
	}
	tscsSigInitializeDeclarationPrimitives(c)
	c.initializeClosures()
	c.compilerOptions = &core.CompilerOptions{}
	c.globals = ast.NewSymbolTable()
	c.resolveName = c.createNameResolver().Resolve
	return c
}

func tscsSigParseDeclaration(source string, scriptKind core.ScriptKind) *ast.SourceFile {
	virtualPath := "/oracle/signature.ts"
	if scriptKind == core.ScriptKindJS {
		virtualPath = "/oracle/signature.js"
	}
	fileName := tspath.RootedFilePathFromNormalized(virtualPath)
	return parser.ParseSourceFile(ast.SourceFileParseOptions{
		FileName: fileName,
		PathKey:  tspath.CaseSensitive.PathKey(fileName.AsPath()),
	}, source, scriptKind)
}

func tscsSigParseAndBindDeclaration(source string, scriptKind core.ScriptKind) *ast.SourceFile {
	file := tscsSigParseDeclaration(source, scriptKind)
	binder.BindSourceFile(file)
	return file
}

func tscsSigFindDeclarationNode(root *ast.Node, kind ast.Kind) *ast.Node {
	var found *ast.Node
	var visit func(*ast.Node) bool
	visit = func(node *ast.Node) bool {
		if node.Kind == kind {
			found = node
			return true
		}
		return node.ForEachChild(visit)
	}
	root.ForEachChild(visit)
	if found == nil {
		panic(fmt.Sprintf("parsed fixture has no node of kind %v", kind))
	}
	return found
}

func tscsSigDeclarationSymbol(node *ast.Node) *ast.Symbol {
	symbol := node.Symbol()
	if symbol == nil {
		panic(fmt.Sprintf("node %v has no bound symbol", node.Kind))
	}
	return symbol
}

func tscsSigDeclarationSymbolNames(symbols []*ast.Symbol) string {
	if symbols == nil {
		return "<nil>"
	}
	names := make([]string, len(symbols))
	for index, symbol := range symbols {
		names[index] = symbol.Name()
	}
	return strings.Join(names, ",")
}

func tscsSigLenOrNil[T any](values []T) int {
	if values == nil {
		return -1
	}
	return len(values)
}

func tscsSigEmitDeclarationOracle(emit func(string, any)) {
	// Ordinary generic function with optional, literal, and rest parameters.
	{
		checker := tscsSigNewDeclarationChecker()
		file := tscsSigParseAndBindDeclaration("declare function f<T extends string>(a: string, b?: 42, ...rest: T): boolean;", core.ScriptKindTS)
		declaration := tscsSigFindDeclarationNode(file.AsNode(), ast.KindFunctionDeclaration)
		before := checker.SignatureCount
		signature := checker.getSignatureFromDeclaration(declaration)
		emit("decl.function.sigDelta", checker.SignatureCount-before)
		emit("decl.function.flags", uint32(signature.flags))
		emit("decl.function.hasRest", signature.flags&SignatureFlagsHasRestParameter != 0)
		emit("decl.function.hasLiteral", signature.flags&SignatureFlagsHasLiteralTypes != 0)
		emit("decl.function.construct", signature.flags&SignatureFlagsConstruct != 0)
		emit("decl.function.abstract", signature.flags&SignatureFlagsAbstract != 0)
		emit("decl.function.untypedJS", signature.flags&SignatureFlagsIsUntypedSignatureInJSFile != 0)
		typeParameters := signature.TypeParameters()
		emit("decl.function.typeParamsLen", tscsSigLenOrNil(typeParameters))
		typeParameterNode := tscsSigFindDeclarationNode(file.AsNode(), ast.KindTypeParameter)
		typeParameterSymbol := tscsSigDeclarationSymbol(typeParameterNode)
		declaredTypeParameter := checker.getDeclaredTypeOfTypeParameter(typeParameterSymbol)
		emit("decl.function.typeParamSameDeclared", len(typeParameters) > 0 && typeParameters[0] == declaredTypeParameter)
		emit("decl.function.typeParamSameSymbol", len(typeParameters) > 0 && typeParameters[0].Symbol() == typeParameterSymbol)
		emit("decl.function.paramsLen", len(signature.parameters))
		emit("decl.function.paramsNames", tscsSigDeclarationSymbolNames(signature.parameters))
		emit("decl.function.thisNil", signature.ThisParameter() == nil)
		emit("decl.function.minArg", int(signature.minArgumentCount))
		emit("decl.function.returnNil", signature.resolvedReturnType == nil)
		emit("decl.function.predicateNil", signature.getResolvedTypePredicate(checker) == nil)
		emit("decl.function.declarationSame", signature.declaration == declaration)
		emit("decl.function.targetNil", signature.target == nil)
		emit("decl.function.mapperNil", signature.mapper == nil)
		cached := checker.getSignatureFromDeclaration(declaration)
		emit("decl.function.cachedSame", cached == signature)
		emit("decl.function.cachedCount", checker.SignatureCount-before)
		emit("decl.function.linksSame", checker.signatureLinks.Get(declaration).resolvedSignature == signature)
		paramAType := checker.getTypeOfParameter(signature.parameters[0])
		paramASymbolType := checker.getTypeOfSymbol(signature.parameters[0])
		emit("decl.function.paramAString", paramAType.flags&TypeFlagsString != 0)
		emit("decl.function.paramASameSymbol", paramAType == paramASymbolType)
		paramBType := checker.getTypeOfParameter(signature.parameters[1])
		emit("decl.function.paramBOptionalUnion", paramBType.flags&TypeFlagsUnion != 0)
		restType := checker.getTypeOfParameter(signature.parameters[2])
		emit("decl.function.restIsTypeParam", len(typeParameters) > 0 && restType == typeParameters[0])
		returnNode := declaration.Type()
		emit("decl.function.returnBooleanAnnotation", returnNode != nil && checker.getTypeFromTypeNode(returnNode) == checker.booleanType)
		emit("decl.function.runtimeMinArg", checker.getMinArgumentCount(signature))
		emit("decl.function.resolvedMin", int(signature.resolvedMinArgumentCount))
	}

	// Optional/default ordering and required tail parameters.
	{
		checker := tscsSigNewDeclarationChecker()
		file := tscsSigParseAndBindDeclaration("function g(a: number, b = 1, c?: string, d: boolean): void {}", core.ScriptKindTS)
		declaration := tscsSigFindDeclarationNode(file.AsNode(), ast.KindFunctionDeclaration)
		signature := checker.getSignatureFromDeclaration(declaration)
		emit("decl.defaults.paramsNames", tscsSigDeclarationSymbolNames(signature.parameters))
		emit("decl.defaults.minArg", int(signature.minArgumentCount))
		emit("decl.defaults.flags", uint32(signature.flags))
		emit("decl.defaults.returnNil", signature.resolvedReturnType == nil)
		paramD := checker.getTypeOfParameter(signature.parameters[3])
		emit("decl.defaults.paramDBoolean", paramD.flags&TypeFlagsBoolean != 0)
		returnType := checker.getTypeFromTypeNode(declaration.Type())
		emit("decl.defaults.returnVoidAnnotation", returnType == checker.voidType)
	}

	// Explicit this parameter on an ordinary function.
	{
		checker := tscsSigNewDeclarationChecker()
		file := tscsSigParseAndBindDeclaration("function withThis(this: string, a: number): boolean { return true; }", core.ScriptKindTS)
		declaration := tscsSigFindDeclarationNode(file.AsNode(), ast.KindFunctionDeclaration)
		signature := checker.getSignatureFromDeclaration(declaration)
		thisParameter := signature.ThisParameter()
		emit("decl.withThis.thisPresent", thisParameter != nil)
		thisName := ""
		if thisParameter != nil {
			thisName = thisParameter.Name()
		}
		emit("decl.withThis.thisName", thisName)
		emit("decl.withThis.paramsNames", tscsSigDeclarationSymbolNames(signature.parameters))
		emit("decl.withThis.minArg", int(signature.minArgumentCount))
		thisType := checker.getTypeOfParameter(signature.ThisParameter())
		emit("decl.withThis.thisString", thisType.flags&TypeFlagsString != 0)
	}

	// Generic arrow with defaulted parameter and explicit return annotation.
	{
		checker := tscsSigNewDeclarationChecker()
		file := tscsSigParseAndBindDeclaration("const arrow = <T,>(a: T, b: string = \"x\"): number => 1;", core.ScriptKindTS)
		declaration := tscsSigFindDeclarationNode(file.AsNode(), ast.KindArrowFunction)
		signature := checker.getSignatureFromDeclaration(declaration)
		typeParameters := signature.TypeParameters()
		emit("decl.arrow.typeParamsLen", tscsSigLenOrNil(typeParameters))
		emit("decl.arrow.paramsNames", tscsSigDeclarationSymbolNames(signature.parameters))
		emit("decl.arrow.minArg", int(signature.minArgumentCount))
		emit("decl.arrow.thisNil", signature.ThisParameter() == nil)
		paramA := checker.getTypeOfParameter(signature.parameters[0])
		emit("decl.arrow.paramATypeParam", len(typeParameters) > 0 && paramA == typeParameters[0])
		paramB := checker.getTypeOfParameter(signature.parameters[1])
		emit("decl.arrow.paramBOptionalUnion", paramB.flags&TypeFlagsUnion != 0)
		paramBSymbol := checker.getTypeOfSymbol(signature.parameters[1])
		emit("decl.arrow.paramBString", paramBSymbol.flags&TypeFlagsString != 0)
		returnType := checker.getTypeFromTypeNode(declaration.Type())
		emit("decl.arrow.returnNumberAnnotation", returnType == checker.numberType)
	}

	// Class method using a class-local type parameter and optional parameter.
	{
		checker := tscsSigNewDeclarationChecker()
		file := tscsSigParseAndBindDeclaration("class C<T> { m(a: T, b?: string): void {} }", core.ScriptKindTS)
		declaration := tscsSigFindDeclarationNode(file.AsNode(), ast.KindMethodDeclaration)
		signature := checker.getSignatureFromDeclaration(declaration)
		emit("decl.method.typeParamsNil", signature.TypeParameters() == nil)
		emit("decl.method.paramsNames", tscsSigDeclarationSymbolNames(signature.parameters))
		emit("decl.method.minArg", int(signature.minArgumentCount))
		emit("decl.method.thisNil", signature.ThisParameter() == nil)
		typeParameterNode := tscsSigFindDeclarationNode(file.AsNode(), ast.KindTypeParameter)
		classTypeParameter := checker.getDeclaredTypeOfTypeParameter(tscsSigDeclarationSymbol(typeParameterNode))
		paramA := checker.getTypeOfParameter(signature.parameters[0])
		emit("decl.method.paramAClassTypeParam", paramA == classTypeParameter)
		paramB := checker.getTypeOfParameter(signature.parameters[1])
		emit("decl.method.paramBOptionalUnion", paramB.flags&TypeFlagsUnion != 0)
		returnType := checker.getTypeFromTypeNode(declaration.Type())
		emit("decl.method.returnVoidAnnotation", returnType == checker.voidType)
	}

	// Generic and abstract constructors.
	{
		checker := tscsSigNewDeclarationChecker()
		file := tscsSigParseAndBindDeclaration("class Box<T> { constructor(value: T, count?: number) {} }", core.ScriptKindTS)
		declaration := tscsSigFindDeclarationNode(file.AsNode(), ast.KindConstructor)
		signature := checker.getSignatureFromDeclaration(declaration)
		emit("decl.ctor.construct", signature.flags&SignatureFlagsConstruct != 0)
		emit("decl.ctor.abstract", signature.flags&SignatureFlagsAbstract != 0)
		typeParameters := signature.TypeParameters()
		emit("decl.ctor.typeParamsLen", tscsSigLenOrNil(typeParameters))
		typeParameterNode := tscsSigFindDeclarationNode(file.AsNode(), ast.KindTypeParameter)
		classTypeParameter := checker.getDeclaredTypeOfTypeParameter(tscsSigDeclarationSymbol(typeParameterNode))
		emit("decl.ctor.typeParamSameClass", len(typeParameters) > 0 && typeParameters[0] == classTypeParameter)
		emit("decl.ctor.paramsNames", tscsSigDeclarationSymbolNames(signature.parameters))
		emit("decl.ctor.minArg", int(signature.minArgumentCount))
		emit("decl.ctor.thisNil", signature.ThisParameter() == nil)
		paramValue := checker.getTypeOfParameter(signature.parameters[0])
		emit("decl.ctor.paramValueClassTypeParam", paramValue == classTypeParameter)
		emit("decl.ctor.returnNil", signature.resolvedReturnType == nil)
	}
	{
		checker := tscsSigNewDeclarationChecker()
		file := tscsSigParseAndBindDeclaration("abstract class A<T> { constructor(value: T) {} }", core.ScriptKindTS)
		declaration := tscsSigFindDeclarationNode(file.AsNode(), ast.KindConstructor)
		signature := checker.getSignatureFromDeclaration(declaration)
		emit("decl.abstractCtor.construct", signature.flags&SignatureFlagsConstruct != 0)
		emit("decl.abstractCtor.abstract", signature.flags&SignatureFlagsAbstract != 0)
		emit("decl.abstractCtor.typeParamsLen", tscsSigLenOrNil(signature.TypeParameters()))
		emit("decl.abstractCtor.paramsNames", tscsSigDeclarationSymbolNames(signature.parameters))
		emit("decl.abstractCtor.minArg", int(signature.minArgumentCount))
	}
	{
		checker := tscsSigNewDeclarationChecker()
		file := tscsSigParseAndBindDeclaration("class Plain { constructor() {} }", core.ScriptKindTS)
		declaration := tscsSigFindDeclarationNode(file.AsNode(), ast.KindConstructor)
		signature := checker.getSignatureFromDeclaration(declaration)
		typeParameters := signature.TypeParameters()
		emit("decl.plainCtor.typeParamsNil", typeParameters == nil)
		emit("decl.plainCtor.typeParamsLen", tscsSigLenOrNil(typeParameters))
		emit("decl.plainCtor.construct", signature.flags&SignatureFlagsConstruct != 0)
		emit("decl.plainCtor.abstract", signature.flags&SignatureFlagsAbstract != 0)
		emit("decl.plainCtor.paramsNil", signature.parameters == nil)
		emit("decl.plainCtor.minArg", int(signature.minArgumentCount))
	}

	// Call, construct, function, and constructor type nodes.
	{
		checker := tscsSigNewDeclarationChecker()
		file := tscsSigParseAndBindDeclaration("interface I { <T>(x: T): T; }", core.ScriptKindTS)
		declaration := tscsSigFindDeclarationNode(file.AsNode(), ast.KindCallSignature)
		signature := checker.getSignatureFromDeclaration(declaration)
		typeParameters := signature.TypeParameters()
		emit("decl.callSig.typeParamsLen", tscsSigLenOrNil(typeParameters))
		emit("decl.callSig.paramsNames", tscsSigDeclarationSymbolNames(signature.parameters))
		emit("decl.callSig.minArg", int(signature.minArgumentCount))
		emit("decl.callSig.construct", signature.flags&SignatureFlagsConstruct != 0)
		paramX := checker.getTypeOfParameter(signature.parameters[0])
		emit("decl.callSig.paramXTypeParam", len(typeParameters) > 0 && paramX == typeParameters[0])
		returnType := checker.getTypeFromTypeNode(declaration.Type())
		emit("decl.callSig.returnTypeParam", len(typeParameters) > 0 && returnType == typeParameters[0])
	}
	{
		checker := tscsSigNewDeclarationChecker()
		file := tscsSigParseAndBindDeclaration("type Ctor = new <T>(x: T) => T;", core.ScriptKindTS)
		declaration := tscsSigFindDeclarationNode(file.AsNode(), ast.KindConstructorType)
		signature := checker.getSignatureFromDeclaration(declaration)
		typeParameters := signature.TypeParameters()
		emit("decl.ctorType.construct", signature.flags&SignatureFlagsConstruct != 0)
		emit("decl.ctorType.abstract", signature.flags&SignatureFlagsAbstract != 0)
		emit("decl.ctorType.typeParamsLen", tscsSigLenOrNil(typeParameters))
		emit("decl.ctorType.paramsNames", tscsSigDeclarationSymbolNames(signature.parameters))
		paramX := checker.getTypeOfParameter(signature.parameters[0])
		emit("decl.ctorType.paramXTypeParam", len(typeParameters) > 0 && paramX == typeParameters[0])
		returnType := checker.getTypeFromTypeNode(declaration.Type())
		emit("decl.ctorType.returnTypeParam", len(typeParameters) > 0 && returnType == typeParameters[0])
	}
	{
		checker := tscsSigNewDeclarationChecker()
		file := tscsSigParseAndBindDeclaration("type Fn = <T>(x: T, y?: number) => T;", core.ScriptKindTS)
		declaration := tscsSigFindDeclarationNode(file.AsNode(), ast.KindFunctionType)
		signature := checker.getSignatureFromDeclaration(declaration)
		typeParameters := signature.TypeParameters()
		emit("decl.funcType.construct", signature.flags&SignatureFlagsConstruct != 0)
		emit("decl.funcType.typeParamsLen", tscsSigLenOrNil(typeParameters))
		emit("decl.funcType.paramsNames", tscsSigDeclarationSymbolNames(signature.parameters))
		emit("decl.funcType.minArg", int(signature.minArgumentCount))
		paramX := checker.getTypeOfParameter(signature.parameters[0])
		emit("decl.funcType.paramXTypeParam", len(typeParameters) > 0 && paramX == typeParameters[0])
		paramY := checker.getTypeOfParameter(signature.parameters[1])
		emit("decl.funcType.paramYOptionalUnion", paramY.flags&TypeFlagsUnion != 0)
	}
	{
		checker := tscsSigNewDeclarationChecker()
		file := tscsSigParseAndBindDeclaration("interface J { new (x: string): number; }", core.ScriptKindTS)
		declaration := tscsSigFindDeclarationNode(file.AsNode(), ast.KindConstructSignature)
		signature := checker.getSignatureFromDeclaration(declaration)
		emit("decl.constructSig.construct", signature.flags&SignatureFlagsConstruct != 0)
		emit("decl.constructSig.typeParamsNil", signature.TypeParameters() == nil)
		emit("decl.constructSig.paramsNames", tscsSigDeclarationSymbolNames(signature.parameters))
		paramX := checker.getTypeOfParameter(signature.parameters[0])
		emit("decl.constructSig.paramXString", paramX.flags&TypeFlagsString != 0)
		returnType := checker.getTypeFromTypeNode(declaration.Type())
		emit("decl.constructSig.returnNumber", returnType == checker.numberType)
	}

	// Accessor this-parameter discovery and propagation to the paired accessor.
	{
		checker := tscsSigNewDeclarationChecker()
		file := tscsSigParseAndBindDeclaration("class Acc { get value(this: Acc): number { return 1; } set value(this: Acc, v: number) {} }", core.ScriptKindTS)
		getter := tscsSigFindDeclarationNode(file.AsNode(), ast.KindGetAccessor)
		setter := tscsSigFindDeclarationNode(file.AsNode(), ast.KindSetAccessor)
		getterSignature := checker.getSignatureFromDeclaration(getter)
		setterSignature := checker.getSignatureFromDeclaration(setter)
		getterThisName := ""
		if getterSignature.ThisParameter() != nil {
			getterThisName = getterSignature.ThisParameter().Name()
		}
		emit("decl.accessor.getThisName", getterThisName)
		emit("decl.accessor.getParamsNil", getterSignature.parameters == nil)
		emit("decl.accessor.getMinArg", int(getterSignature.minArgumentCount))
		setterThisName := ""
		if setterSignature.ThisParameter() != nil {
			setterThisName = setterSignature.ThisParameter().Name()
		}
		emit("decl.accessor.setThisName", setterThisName)
		emit("decl.accessor.setParamsNames", tscsSigDeclarationSymbolNames(setterSignature.parameters))
		emit("decl.accessor.setMinArg", int(setterSignature.minArgumentCount))
		emit("decl.accessor.distinctThisSymbols", getterSignature.ThisParameter() != setterSignature.ThisParameter())
		valueType := checker.getTypeOfParameter(setterSignature.parameters[0])
		emit("decl.accessor.setParamNumber", valueType.flags&TypeFlagsNumber != 0)
	}
	{
		checker := tscsSigNewDeclarationChecker()
		file := tscsSigParseAndBindDeclaration("class Acc2 { get value(this: Acc2): number { return 1; } set value(v: number) {} }", core.ScriptKindTS)
		getter := tscsSigFindDeclarationNode(file.AsNode(), ast.KindGetAccessor)
		setter := tscsSigFindDeclarationNode(file.AsNode(), ast.KindSetAccessor)
		getterSignature := checker.getSignatureFromDeclaration(getter)
		setterSignature := checker.getSignatureFromDeclaration(setter)
		emit("decl.accessorSetterFallback.getHasThis", getterSignature.ThisParameter() != nil)
		emit("decl.accessorSetterFallback.setHasThis", setterSignature.ThisParameter() != nil)
		emit("decl.accessorSetterFallback.sameThis", setterSignature.ThisParameter() == getterSignature.ThisParameter())
		emit("decl.accessorSetterFallback.setParamsNames", tscsSigDeclarationSymbolNames(setterSignature.parameters))
		emit("decl.accessorSetterFallback.setMinArg", int(setterSignature.minArgumentCount))
	}
	{
		checker := tscsSigNewDeclarationChecker()
		file := tscsSigParseAndBindDeclaration("class Acc3 { get value(): number { return 1; } set value(this: Acc3, v: number) {} }", core.ScriptKindTS)
		getter := tscsSigFindDeclarationNode(file.AsNode(), ast.KindGetAccessor)
		setter := tscsSigFindDeclarationNode(file.AsNode(), ast.KindSetAccessor)
		getterSignature := checker.getSignatureFromDeclaration(getter)
		setterSignature := checker.getSignatureFromDeclaration(setter)
		emit("decl.accessorGetterFallback.getHasThis", getterSignature.ThisParameter() != nil)
		emit("decl.accessorGetterFallback.setHasThis", setterSignature.ThisParameter() != nil)
		emit("decl.accessorGetterFallback.sameThis", getterSignature.ThisParameter() == setterSignature.ThisParameter())
		emit("decl.accessorGetterFallback.getParamsNil", getterSignature.parameters == nil)
		emit("decl.accessorGetterFallback.setParamsNames", tscsSigDeclarationSymbolNames(setterSignature.parameters))
	}

	// Immediately invoked functions make untyped trailing parameters optional.
	{
		checker := tscsSigNewDeclarationChecker()
		file := tscsSigParseAndBindDeclaration("(function (a, b) {})(\"x\");", core.ScriptKindTS)
		declaration := tscsSigFindDeclarationNode(file.AsNode(), ast.KindFunctionExpression)
		signature := checker.getSignatureFromDeclaration(declaration)
		emit("decl.iife.paramsNames", tscsSigDeclarationSymbolNames(signature.parameters))
		emit("decl.iife.minArg", int(signature.minArgumentCount))
		emit("decl.iife.untypedJS", signature.flags&SignatureFlagsIsUntypedSignatureInJSFile != 0)
	}
	{
		checker := tscsSigNewDeclarationChecker()
		file := tscsSigParseAndBindDeclaration("((a, b) => 0)(1);", core.ScriptKindJS)
		declaration := tscsSigFindDeclarationNode(file.AsNode(), ast.KindArrowFunction)
		signature := checker.getSignatureFromDeclaration(declaration)
		emit("decl.jsIife.paramsNames", tscsSigDeclarationSymbolNames(signature.parameters))
		emit("decl.jsIife.minArg", int(signature.minArgumentCount))
		emit("decl.jsIife.untypedJS", signature.flags&SignatureFlagsIsUntypedSignatureInJSFile != 0)
	}

	// Explicit identifier type predicates resolve through parsed TypePredicateNode
	// annotations and cache both the boolean return type and predicate.
	{
		checker := tscsSigNewDeclarationChecker()
		file := tscsSigParseAndBindDeclaration("declare function isString(x: unknown): x is string;", core.ScriptKindTS)
		declaration := tscsSigFindDeclarationNode(file.AsNode(), ast.KindFunctionDeclaration)
		signature := checker.getSignatureFromDeclaration(declaration)
		returnType := checker.getReturnTypeOfSignature(signature)
		emit("decl.predicate.returnBoolean", returnType.flags&TypeFlagsBoolean != 0)
		emit("decl.predicate.returnCached", checker.getReturnTypeOfSignature(signature) == returnType)
		predicate := checker.getTypePredicateOfSignature(signature)
		emit("decl.predicate.present", predicate != nil)
		if predicate != nil {
			emit("decl.predicate.kind", int(predicate.Kind()))
			emit("decl.predicate.name", predicate.ParameterName())
			emit("decl.predicate.index", int(predicate.ParameterIndex()))
			emit("decl.predicate.typeString", predicate.Type() != nil && predicate.Type().flags&TypeFlagsString != 0)
			emit("decl.predicate.resolvedSame", signature.getResolvedTypePredicate(checker) == predicate)
			emit("decl.predicate.cachedSame", checker.getTypePredicateOfSignature(signature) == predicate)
		} else {
			emit("decl.predicate.kind", -1)
			emit("decl.predicate.name", "<null>")
			emit("decl.predicate.index", -2)
			emit("decl.predicate.typeString", false)
			emit("decl.predicate.resolvedSame", false)
			emit("decl.predicate.cachedSame", false)
		}
	}

	// This-based predicate annotations preserve the empty parameter name and index zero.
	{
		checker := tscsSigNewDeclarationChecker()
		file := tscsSigParseAndBindDeclaration(
			"function isThis(this: unknown, x: unknown): this is string { return true; }",
			core.ScriptKindTS,
		)
		declaration := tscsSigFindDeclarationNode(file.AsNode(), ast.KindFunctionDeclaration)
		signature := checker.getSignatureFromDeclaration(declaration)
		predicate := checker.getTypePredicateOfSignature(signature)
		emit("decl.thisPredicate.present", predicate != nil)
		if predicate != nil {
			emit("decl.thisPredicate.kind", int(predicate.Kind()))
			emit("decl.thisPredicate.nameEmpty", predicate.ParameterName() == "")
			emit("decl.thisPredicate.index", int(predicate.ParameterIndex()))
			emit("decl.thisPredicate.typeString", predicate.Type() != nil && predicate.Type().flags&TypeFlagsString != 0)
		} else {
			emit("decl.thisPredicate.kind", -1)
			emit("decl.thisPredicate.nameEmpty", false)
			emit("decl.thisPredicate.index", -2)
			emit("decl.thisPredicate.typeString", false)
		}
	}

	// Assertion predicates and arrow declarations resolve through the same node builder.
	{
		checker := tscsSigNewDeclarationChecker()
		file := tscsSigParseAndBindDeclaration(
			"const assertNumber = (x: unknown): asserts x is number => {};",
			core.ScriptKindTS,
		)
		declaration := tscsSigFindDeclarationNode(file.AsNode(), ast.KindArrowFunction)
		signature := checker.getSignatureFromDeclaration(declaration)
		predicate := checker.getTypePredicateOfSignature(signature)
		emit("decl.assertsPredicate.present", predicate != nil)
		if predicate != nil {
			emit("decl.assertsPredicate.kind", int(predicate.Kind()))
			emit("decl.assertsPredicate.name", predicate.ParameterName())
			emit("decl.assertsPredicate.index", int(predicate.ParameterIndex()))
			emit("decl.assertsPredicate.typeNumber", predicate.Type() != nil && predicate.Type().flags&TypeFlagsNumber != 0)
		} else {
			emit("decl.assertsPredicate.kind", -1)
			emit("decl.assertsPredicate.name", "<null>")
			emit("decl.assertsPredicate.index", -2)
			emit("decl.assertsPredicate.typeNumber", false)
		}
	}

	// Computed accessor names use the shared computed-property checks after
	// the checker's primitive types have been initialized.
	{
		checker := tscsSigNewDeclarationChecker()
		file := tscsSigParseAndBindDeclaration(
			"declare const key: string; class C { get [key]() { return 1; } }",
			core.ScriptKindTS,
		)
		for name, symbol := range file.Locals.All() {
			checker.globals.Set(name, symbol)
		}
		declaration := tscsSigFindDeclarationNode(file.AsNode(), ast.KindGetAccessor)
		before := checker.SignatureCount
		signature := checker.getSignatureFromDeclaration(declaration)
		emit("decl.computedAccessor.sigDelta", checker.SignatureCount-before)
		emit("decl.computedAccessor.paramsNil", signature.parameters == nil)
		emit("decl.computedAccessor.typeParamsNil", signature.TypeParameters() == nil)
		emit("decl.computedAccessor.thisNil", signature.ThisParameter() == nil)
		emit("decl.computedAccessor.minArg", int(signature.minArgumentCount))
		emit("decl.computedAccessor.cachedSame", checker.getSignatureFromDeclaration(declaration) == signature)
	}
}

type tscsSigRelParam struct {
	name string
	t    *Type
}

type tscsSigRelOptions struct {
	rest           bool
	thisType       *Type
	predicate      *TypePredicate
	flags          SignatureFlags
	declaration    *ast.Node
	typeParameters []*Type
}

func tscsSigInitializeRelationChecker(strictFunctionTypes bool) *Checker {
	c := &Checker{
		strictNullChecks:          true,
		exactOptionalPropertyTypes: false,
		strictFunctionTypes:       strictFunctionTypes,
	}
	tscsSigInitializeDeclarationPrimitives(c)
	c.noTypePredicate = NewTypePredicate(
		TypePredicateKindIdentifier,
		"<<unresolved>>",
		0,
		c.anyType,
	)
	c.emptyGenericType = c.newObjectType(ObjectFlagsAnonymous, nil)
	c.emptyObjectType = c.newObjectType(ObjectFlagsAnonymous, nil)
	c.globalArrayType = c.newObjectType(ObjectFlagsInterface, nil)
	tscsSigInitializeRelationArrayTarget(c, c.globalArrayType)
	c.globalReadonlyArrayType = c.newObjectType(ObjectFlagsInterface, nil)
	tscsSigInitializeRelationArrayTarget(c, c.globalReadonlyArrayType)
	c.anyArrayType = c.createTypeFromGenericGlobalType(c.globalArrayType, []*Type{c.anyType})
	c.anyReadonlyArrayType = c.createTypeFromGenericGlobalType(c.globalReadonlyArrayType, []*Type{c.anyType})
	// The minimal oracle has no lib object types; property-free sentinels preserve
	// primitive and tuple relation results without synthesizing global members.
	c.globalStringType = c.anyType
	c.globalNumberType = c.anyType
	c.globalBooleanType = c.anyType
	c.globalObjectType = c.anyType
	c.getGlobalESSymbolType = func() *Type { return c.anyType }
	c.getGlobalBigIntType = func() *Type { return c.anyType }
	c.getGlobalNonNullableTypeAliasOrNil = func() *ast.Symbol { return nil }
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

func tscsSigInitializeRelationArrayTarget(c *Checker, target *Type) {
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

func tscsSigEmitRelationsOracle(emit func(string, any)) {
	tscsSigEmitRelationsMode(emit, "loose", false)
	tscsSigEmitRelationsMode(emit, "strict", true)
}

func tscsSigEmitRelationsMode(emit func(string, any), modeName string, strictFunctionTypes bool) {
	c := tscsSigInitializeRelationChecker(strictFunctionTypes)
	factory := ast.NewNodeFactory(ast.NodeFactoryHooks{})
	anyType := c.anyType
	unknownType := c.unknownType
	stringType := c.stringType
	numberType := c.numberType
	booleanType := c.booleanType
	voidType := c.voidType
	neverType := c.neverType
	undefinedType := c.undefinedType
	stringNumber := c.getUnionType([]*Type{stringType, numberType})
	stringUndefined := c.getUnionType([]*Type{stringType, undefinedType})
	stringArray := c.createTypeReference(c.globalArrayType, []*Type{stringType})
	anyArray := c.anyArrayType
	neverArray := c.createTypeReference(c.globalArrayType, []*Type{neverType})
	fixedTuple := c.createTupleTypeEx(
		[]*Type{stringType, numberType},
		[]TupleElementInfo{{flags: ElementFlagsRequired}, {flags: ElementFlagsRequired}},
		false,
	)
	optionalTuple := c.createTupleTypeEx(
		[]*Type{stringType, numberType},
		[]TupleElementInfo{{flags: ElementFlagsRequired}, {flags: ElementFlagsOptional}},
		false,
	)

	emitMode := func(key string, value any) {
		emit("relations."+modeName+"."+key, value)
	}
	emitTernary := func(key string, value Ternary) {
		emitMode(key, int(value))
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
		params []tscsSigRelParam,
		minArgumentCount int,
		options tscsSigRelOptions,
	) *Signature {
		var parameterSymbols []*ast.Symbol
		if len(params) != 0 {
			parameterSymbols = make([]*ast.Symbol, len(params))
			for index, parameter := range params {
				parameterSymbols[index] = makeSymbol(parameter.name, parameter.t)
			}
		}
		var thisSymbol *ast.Symbol
		if options.thisType != nil {
			thisSymbol = makeSymbol("this", options.thisType)
		}
		flags := options.flags
		if options.rest {
			flags |= SignatureFlagsHasRestParameter
		}
		return c.newSignature(
			flags,
			options.declaration,
			options.typeParameters,
			thisSymbol,
			parameterSymbols,
			returnType,
			options.predicate,
			minArgumentCount,
		)
	}
	compare := func(source *Signature, target *Signature, mode SignatureCheckMode) Ternary {
		return c.compareSignaturesRelated(
			source,
			target,
			mode,
			false,
			nil,
			c.compareTypesAssignable,
			nil,
		)
	}
	makeCallableObject := func(calls []*Signature, constructs []*Signature, withProperty bool) *Type {
		type_ := c.newObjectType(ObjectFlagsAnonymous, nil)
		members := ast.NewSymbolTable()
		if withProperty {
			property := ast.NewSymbol()
			property.SetName("p")
			property.SetFlags(ast.SymbolFlagsProperty)
			c.valueSymbolLinks.Get(property).resolvedType = numberType
			members.Set("p", property)
		}
		c.setStructuredTypeMembers(type_, members, calls, constructs, nil)
		return type_
	}
	makeLazyCallableReference := func(callSignature *Signature) *Type {
		target := c.newObjectType(ObjectFlagsInterface, nil)
		data := target.AsInterfaceType()
		typeParameter := c.newTypeParameter(nil)
		thisType := c.newTypeParameter(nil)
		thisType.AsTypeParameter().isThisType = true
		thisType.AsTypeParameter().constraint = target
		data.allTypeParameters = []*Type{typeParameter, thisType}
		data.thisType = thisType
		data.instantiations = map[CacheHashKey]*Type{}
		data.baseTypesResolved = true
		data.declaredMembersResolved = true
		members := ast.NewSymbolTable()
		property := ast.NewSymbol()
		property.SetName("p")
		property.SetFlags(ast.SymbolFlagsProperty)
		c.valueSymbolLinks.Get(property).resolvedType = typeParameter
		members.Set("p", property)
		data.declaredMembers = members
		data.declaredCallSignatures = []*Signature{callSignature}
		return c.createTypeReference(target, []*Type{stringType})
	}

	topAnyArrayUnknown := make(
		unknownType,
		[]tscsSigRelParam{{"args", anyArray}},
		0,
		tscsSigRelOptions{rest: true},
	)
	topAnyPrimitiveAny := make(
		anyType,
		[]tscsSigRelParam{{"args", anyType}},
		0,
		tscsSigRelOptions{rest: true},
	)
	topNeverArrayAny := make(
		anyType,
		[]tscsSigRelParam{{"args", neverArray}},
		0,
		tscsSigRelOptions{rest: true},
	)
	topStringArrayAny := make(
		anyType,
		[]tscsSigRelParam{{"args", stringArray}},
		0,
		tscsSigRelOptions{rest: true},
	)
	topAnyArrayString := make(
		stringType,
		[]tscsSigRelParam{{"args", anyArray}},
		0,
		tscsSigRelOptions{rest: true},
	)
	topFixedAny := make(
		anyType,
		[]tscsSigRelParam{{"args", anyType}},
		0,
		tscsSigRelOptions{},
	)
	topAnyReturn := make(
		anyType,
		[]tscsSigRelParam{{"args", anyArray}},
		0,
		tscsSigRelOptions{rest: true},
	)

	emitMode("helper.top.anyArrayUnknown", c.isTopSignature(topAnyArrayUnknown))
	emitMode("helper.top.anyPrimitiveAny", c.isTopSignature(topAnyPrimitiveAny))
	emitMode("helper.top.neverArrayAny", c.isTopSignature(topNeverArrayAny))
	emitMode("helper.top.stringArrayAny", c.isTopSignature(topStringArrayAny))
	emitMode("helper.top.anyArrayString", c.isTopSignature(topAnyArrayString))
	emitMode("helper.top.fixedAny", c.isTopSignature(topFixedAny))

	restString := make(
		voidType,
		[]tscsSigRelParam{{"args", stringArray}},
		0,
		tscsSigRelOptions{rest: true},
	)
	restAnyPrimitive := make(
		voidType,
		[]tscsSigRelParam{{"args", anyType}},
		0,
		tscsSigRelOptions{rest: true},
	)
	restAnyArray := make(
		voidType,
		[]tscsSigRelParam{{"args", anyArray}},
		0,
		tscsSigRelOptions{rest: true},
	)
	restTupleFixed := make(
		voidType,
		[]tscsSigRelParam{{"args", fixedTuple}},
		2,
		tscsSigRelOptions{rest: true},
	)
	restTupleOptional := make(
		voidType,
		[]tscsSigRelParam{{"args", optionalTuple}},
		1,
		tscsSigRelOptions{rest: true},
	)

	emitMode("helper.effectiveRest.anyArray.same", c.getEffectiveRestType(restAnyArray) == anyArray)
	emitMode("helper.effectiveRest.anyPrimitive.sameAnyArray", c.getEffectiveRestType(restAnyPrimitive) == anyArray)
	emitMode("helper.effectiveRest.stringArray.same", c.getEffectiveRestType(restString) == stringArray)
	emitMode("helper.effectiveRest.fixedTuple.nil", c.getEffectiveRestType(restTupleFixed) == nil)
	emitMode("helper.effectiveRest.optionalTuple.nil", c.getEffectiveRestType(restTupleOptional) == nil)
	emitMode("helper.nonArrayRest.anyArray.nil", c.getNonArrayRestType(restAnyArray) == nil)
	emitMode("helper.nonArrayRest.stringArray.nil", c.getNonArrayRestType(restString) == nil)
	emitMode("helper.count.tupleFixed.params", c.getParameterCount(restTupleFixed))
	emitMode("helper.count.tupleFixed.min", c.getMinArgumentCount(restTupleFixed))
	emitMode("helper.count.tupleOptional.params", c.getParameterCount(restTupleOptional))
	emitMode("helper.count.tupleOptional.min", c.getMinArgumentCount(restTupleOptional))
	emitMode("helper.count.restString.effective", c.hasEffectiveRestParameter(restString))
	emitMode("helper.count.tupleFixed.effective", c.hasEffectiveRestParameter(restTupleFixed))

	oneString := make(
		voidType,
		[]tscsSigRelParam{{"a", stringType}},
		1,
		tscsSigRelOptions{},
	)
	oneStringB := make(
		voidType,
		[]tscsSigRelParam{{"b", stringType}},
		1,
		tscsSigRelOptions{},
	)
	oneNumber := make(
		voidType,
		[]tscsSigRelParam{{"a", numberType}},
		1,
		tscsSigRelOptions{},
	)
	twoString := make(
		voidType,
		[]tscsSigRelParam{{"a", stringType}, {"b", stringType}},
		2,
		tscsSigRelOptions{},
	)
	oneStringOptional := make(
		voidType,
		[]tscsSigRelParam{{"a", stringType}, {"b", stringType}},
		1,
		tscsSigRelOptions{},
	)
	oneStringUndefinedOptional := make(
		voidType,
		[]tscsSigRelParam{{"x", stringUndefined}},
		0,
		tscsSigRelOptions{},
	)
	oneStringUndefinedRequired := make(
		voidType,
		[]tscsSigRelParam{{"x", stringUndefined}},
		1,
		tscsSigRelOptions{},
	)
	oneStringNumber := make(
		voidType,
		[]tscsSigRelParam{{"x", stringNumber}},
		1,
		tscsSigRelOptions{},
	)
	zero := make(voidType, nil, 0, tscsSigRelOptions{})

	emitMode(
		"helper.this.presentSame",
		c.getThisTypeOfSignature(make(
			voidType,
			nil,
			0,
			tscsSigRelOptions{thisType: stringType},
		)) == stringType,
	)
	emitMode("helper.this.absentNil", c.getThisTypeOfSignature(oneString) == nil)

	emitMode("helper.position.fixed0", c.tryGetTypeAtPosition(oneString, 0) == stringType)
	emitMode("helper.position.fixed1Nil", c.tryGetTypeAtPosition(oneString, 1) == nil)
	emitMode("helper.position.twoPos1", c.tryGetTypeAtPosition(twoString, 1) == stringType)
	emitMode("helper.position.rest0", c.tryGetTypeAtPosition(restString, 0) == stringType)
	emitMode("helper.position.rest5", c.tryGetTypeAtPosition(restString, 5) == stringType)
	emitMode("helper.position.anyArray3", c.tryGetTypeAtPosition(restAnyArray, 3) == anyType)
	emitMode("helper.position.tupleFixed0", c.tryGetTypeAtPosition(restTupleFixed, 0) == stringType)
	emitMode("helper.position.tupleFixed1", c.tryGetTypeAtPosition(restTupleFixed, 1) == numberType)
	emitMode("helper.position.tupleFixed2Nil", c.tryGetTypeAtPosition(restTupleFixed, 2) == nil)
	emitMode("helper.position.tupleOptional0", c.tryGetTypeAtPosition(restTupleOptional, 0) == stringType)
	emitMode("helper.position.tupleOptional1", c.tryGetTypeAtPosition(restTupleOptional, 1) == numberType)
	emitMode("helper.position.tupleOptional2Nil", c.tryGetTypeAtPosition(restTupleOptional, 2) == nil)

	restAtFixed := c.getRestTypeAtPosition(oneString, 0, false)
	emitMode("helper.restAt.fixed.isTuple", restAtFixed.IsTupleType())
	emitMode("helper.restAt.fixed.length", restAtFixed.TargetTupleType().fixedLength)
	emitMode("helper.restAt.fixed.flag", uint32(restAtFixed.TargetTupleType().elementInfos[0].flags))
	emitMode("helper.restAt.fixed.type", c.getTypeArguments(restAtFixed)[0] == stringType)

	restAtOptional := c.getRestTypeAtPosition(oneStringOptional, 1, false)
	emitMode("helper.restAt.optional.isTuple", restAtOptional.IsTupleType())
	emitMode("helper.restAt.optional.flag", uint32(restAtOptional.TargetTupleType().elementInfos[0].flags))
	emitMode("helper.restAt.optional.type", c.getTypeArguments(restAtOptional)[0] == stringType)

	restAtRest0 := c.getRestTypeAtPosition(restString, 0, false)
	restAtRest1 := c.getRestTypeAtPosition(restString, 1, false)
	emitMode("helper.restAt.rest0.same", restAtRest0 == stringArray)
	emitMode("helper.restAt.rest0.element", c.getElementTypeOfArrayType(restAtRest0) == stringType)
	emitMode("helper.restAt.rest1.isArray", c.isArrayType(restAtRest1))
	emitMode("helper.restAt.rest1.element", c.getElementTypeOfArrayType(restAtRest1) == stringType)

	restAtTwo := c.getRestTypeAtPosition(twoString, 1, false)
	emitMode("helper.restAt.two.isTuple", restAtTwo.IsTupleType())
	emitMode("helper.restAt.two.length", restAtTwo.TargetTupleType().fixedLength)
	emitMode("helper.restAt.two.type", c.getTypeArguments(restAtTwo)[0] == stringType)

	emitMode("helper.restOrAny.anyArray.isAny", c.getRestOrAnyTypeAtPosition(restAnyArray, 0) == anyType)
	emitMode("helper.restOrAny.stringArray.same", c.getRestOrAnyTypeAtPosition(restString, 0) == stringArray)

	callA := make(
		numberType,
		[]tscsSigRelParam{{"x", stringType}},
		1,
		tscsSigRelOptions{},
	)
	callB := make(
		booleanType,
		[]tscsSigRelParam{{"x", stringType}},
		1,
		tscsSigRelOptions{},
	)
	callable := makeCallableObject([]*Signature{callA}, nil, false)
	callableWithProperty := makeCallableObject([]*Signature{callA}, nil, true)
	twoCalls := makeCallableObject([]*Signature{callA, callB}, nil, false)
	callAndConstruct := makeCallableObject([]*Signature{callA}, []*Signature{callB}, false)
	constructOnly := makeCallableObject(nil, []*Signature{callB}, false)
	lazyCallable := makeLazyCallableReference(callA)
	emitMode("helper.singleCall.objectSame", c.getSingleCallSignature(callable) == callA)
	emitMode("helper.singleCall.objectWithPropertyNil", c.getSingleCallSignature(callableWithProperty) == nil)
	emitMode("helper.singleCall.primitiveNil", c.getSingleCallSignature(stringType) == nil)
	emitMode("helper.singleCall.anyNil", c.getSingleCallSignature(anyType) == nil)
	emitMode("helper.singleCall.stringArrayNil", c.getSingleCallSignature(stringArray) == nil)
	emitMode("helper.singleCall.twoCallsNil", c.getSingleCallSignature(twoCalls) == nil)
	emitMode("helper.singleCall.callAndConstructNil", c.getSingleCallSignature(callAndConstruct) == nil)
	emitMode("helper.singleCall.constructOnlyNil", c.getSingleCallSignature(constructOnly) == nil)
	emitMode(
		"helper.singleCall.lazyBeforeUnresolved",
		lazyCallable.objectFlags&ObjectFlagsMembersResolved == 0,
	)
	emitMode("helper.singleCall.lazyNil", c.getSingleCallSignature(lazyCallable) == nil)
	emitMode(
		"helper.singleCall.lazyResolved",
		lazyCallable.objectFlags&ObjectFlagsMembersResolved != 0,
	)
	emitMode(
		"helper.singleCall.lazyPropertiesUnmaterialized",
		lazyCallable.AsStructuredType().properties == nil,
	)
	emitMode("helper.singleCall.lazyHasProperties", lazyCallable.AsStructuredType().hasProperties())

	predString := NewTypePredicate(TypePredicateKindIdentifier, "x", 0, stringType)
	predString2 := NewTypePredicate(TypePredicateKindIdentifier, "x", 0, stringType)
	predUnion := NewTypePredicate(TypePredicateKindIdentifier, "x", 0, stringNumber)
	predNumber1 := NewTypePredicate(TypePredicateKindIdentifier, "y", 1, numberType)
	predThisString := NewTypePredicate(TypePredicateKindThis, "", 0, stringType)
	predAssertsIdent := NewTypePredicate(TypePredicateKindAssertsIdentifier, "x", 0, stringType)
	predAssertsThis := NewTypePredicate(TypePredicateKindAssertsThis, "", 0, stringType)
	predNoType := NewTypePredicate(TypePredicateKindIdentifier, "x", 0, nil)
	predNoType2 := NewTypePredicate(TypePredicateKindIdentifier, "x", 0, nil)
	predCmp := func(source *TypePredicate, target *TypePredicate) Ternary {
		return c.compareTypePredicateRelatedTo(
			source,
			target,
			false,
			nil,
			c.compareTypesAssignable,
		)
	}

	emitTernary("helper.predicate.sameRef", predCmp(predString, predString))
	emitTernary("helper.predicate.sameType", predCmp(predString, predString2))
	emitTernary("helper.predicate.covariant", predCmp(predString, predUnion))
	emitTernary("helper.predicate.contravariantFail", predCmp(predUnion, predString))
	emitTernary("helper.predicate.kindMismatch", predCmp(predThisString, predString))
	emitTernary("helper.predicate.indexMismatch", predCmp(predString, predNumber1))
	emitTernary("helper.predicate.bothNoType", predCmp(predNoType, predNoType2))
	emitTernary("helper.predicate.nilToType", predCmp(predNoType, predString))

	compositeReturnString := make(stringType, nil, 0, tscsSigRelOptions{})
	compositeReturnNumber := make(numberType, nil, 0, tscsSigRelOptions{})
	intersectionReturnComposite := c.newSignature(SignatureFlagsNone, nil, nil, nil, nil, nil, nil, 0)
	intersectionReturnComposite.setComposite(c, &CompositeSignature{
		isUnion:    false,
		signatures: []*Signature{compositeReturnString, compositeReturnNumber},
	})
	intersectionReturn := c.getReturnTypeOfSignature(intersectionReturnComposite)
	emitMode("helper.returnComposite.intersectionNever", intersectionReturn.flags&TypeFlagsNever != 0)
	emitMode(
		"helper.returnComposite.intersectionCached",
		c.getReturnTypeOfSignature(intersectionReturnComposite) == intersectionReturn,
	)
	numberTypeNode := factory.NewKeywordTypeNode(ast.KindNumberKeyword)
	innerDeclaration := factory.NewFunctionDeclaration(
		nil,
		nil,
		factory.NewIdentifier("inner"),
		nil,
		nil,
		numberTypeNode,
		nil,
		nil,
	)
	numberTypeNode.Parent = innerDeclaration
	innerDeclaration.Parent = factory.NewExpressionStatement(factory.NewIdentifier("innerStatement"))
	innerChain := c.newSignature(
		SignatureFlagsIsInnerCallChain,
		innerDeclaration,
		nil,
		nil,
		nil,
		nil,
		nil,
		0,
	)
	innerReturn := c.getReturnTypeOfSignature(innerChain)
	emitMode("helper.returnChain.innerUnion", innerReturn.flags&TypeFlagsUnion != 0)
	emitMode("helper.returnChain.innerCached", c.getReturnTypeOfSignature(innerChain) == innerReturn)
	outerNumberTypeNode := factory.NewKeywordTypeNode(ast.KindNumberKeyword)
	outerDeclaration := factory.NewFunctionDeclaration(
		nil,
		nil,
		factory.NewIdentifier("outer"),
		nil,
		nil,
		outerNumberTypeNode,
		nil,
		nil,
	)
	outerNumberTypeNode.Parent = outerDeclaration
	outerDeclaration.Parent = factory.NewExpressionStatement(factory.NewIdentifier("outerStatement"))
	outerChain := c.newSignature(
		SignatureFlagsIsOuterCallChain,
		outerDeclaration,
		nil,
		nil,
		nil,
		nil,
		nil,
		0,
	)
	outerReturn := c.getReturnTypeOfSignature(outerChain)
	emitMode("helper.returnChain.outerUnion", outerReturn.flags&TypeFlagsUnion != 0)
	emitMode("helper.returnChain.outerCached", c.getReturnTypeOfSignature(outerChain) == outerReturn)

	emitTernary("compare.identity.sameRef", compare(oneString, oneString, SignatureCheckModeNone))
	noArgNumber := make(numberType, nil, 0, tscsSigRelOptions{})
	noArgNumber2 := make(numberType, nil, 0, tscsSigRelOptions{})
	emitTernary("compare.identity.distinct", compare(noArgNumber, noArgNumber2, SignatureCheckModeNone))
	emitTernary("compare.top.targetNormal", compare(oneString, topAnyReturn, SignatureCheckModeNone))
	emitTernary("compare.top.sourceAnyReturnNormal", compare(topAnyReturn, noArgNumber, SignatureCheckModeNone))
	emitTernary("compare.top.sourceAnyReturnStrictTop", compare(topAnyReturn, noArgNumber, SignatureCheckModeStrictTopSignature))
	emitTernary("compare.top.normalSourceStrictTop", compare(noArgNumber, topAnyReturn, SignatureCheckModeStrictTopSignature))
	emitTernary("compare.top.topSameStrictTop", compare(topAnyReturn, topAnyReturn, SignatureCheckModeStrictTopSignature))

	methodDeclaration := factory.NewMethodDeclaration(
		nil,
		nil,
		factory.NewIdentifier("m"),
		nil,
		nil,
		nil,
		nil,
		nil,
		nil,
	)
	oneStringUndefinedMethod := make(
		voidType,
		[]tscsSigRelParam{{"x", stringUndefined}},
		1,
		tscsSigRelOptions{declaration: methodDeclaration},
	)
	oneStringNumberMethod := make(
		voidType,
		[]tscsSigRelParam{{"x", stringNumber}},
		1,
		tscsSigRelOptions{declaration: methodDeclaration},
	)

	emitTernary("compare.arity.moreRequired", compare(twoString, oneString, SignatureCheckModeNone))
	emitTernary("compare.arity.moreRequired.strict", compare(twoString, oneString, SignatureCheckModeStrictArity))
	emitTernary("compare.arity.moreOptional.none", compare(oneStringOptional, oneString, SignatureCheckModeNone))
	emitTernary("compare.arity.moreOptional.strict", compare(oneStringOptional, oneString, SignatureCheckModeStrictArity))
	emitTernary("compare.arity.fewerToMore.none", compare(oneString, twoString, SignatureCheckModeNone))
	emitTernary("compare.arity.fewerToMore.strict", compare(oneString, twoString, SignatureCheckModeStrictArity))
	emitTernary("compare.arity.optionalSourceRequiredTarget.none", compare(oneStringUndefinedOptional, oneStringUndefinedRequired, SignatureCheckModeNone))
	emitTernary("compare.arity.optionalSourceRequiredTarget.strict", compare(oneStringUndefinedOptional, oneStringUndefinedRequired, SignatureCheckModeStrictArity))
	emitTernary("compare.arity.requiredSourceOptionalTarget.strict", compare(oneStringUndefinedRequired, oneStringUndefinedOptional, SignatureCheckModeStrictArity))
	emitTernary("compare.arity.stringUndefinedToOptional.none", compare(oneStringUndefinedRequired, oneStringUndefinedOptional, SignatureCheckModeNone))
	emitTernary("compare.arity.stringUndefinedToOptional.strict", compare(oneStringUndefinedRequired, oneStringUndefinedOptional, SignatureCheckModeStrictArity))
	emitTernary("compare.arity.stringToUndefinedUnion.none", compare(oneString, oneStringUndefinedOptional, SignatureCheckModeNone))
	emitTernary("compare.arity.stringToUndefinedUnion.method", compare(oneString, oneStringUndefinedMethod, SignatureCheckModeNone))
	emitTernary("compare.arity.undefinedUnionToString.none", compare(oneStringUndefinedOptional, oneString, SignatureCheckModeNone))
	emitTernary("compare.arity.stringToStringNumber.none", compare(oneString, oneStringNumber, SignatureCheckModeNone))
	emitTernary("compare.arity.stringToStringNumber.method", compare(oneString, oneStringNumberMethod, SignatureCheckModeNone))
	emitTernary("compare.arity.stringNumberToString.none", compare(oneStringNumber, oneString, SignatureCheckModeNone))

	emitTernary("compare.rest.targetFixedSourceMore.none", compare(twoString, restString, SignatureCheckModeNone))
	emitTernary("compare.rest.targetFixedSourceMore.strict", compare(twoString, restString, SignatureCheckModeStrictArity))
	emitTernary("compare.rest.targetMismatch.none", compare(oneNumber, restString, SignatureCheckModeNone))
	emitTernary("compare.rest.targetMismatch.strict", compare(oneNumber, restString, SignatureCheckModeStrictArity))
	emitTernary("compare.rest.sourceToEmpty.none", compare(restString, zero, SignatureCheckModeNone))
	emitTernary("compare.rest.sourceToEmpty.strict", compare(restString, zero, SignatureCheckModeStrictArity))
	emitTernary("compare.rest.sourceToTwo.none", compare(restString, twoString, SignatureCheckModeNone))
	emitTernary("compare.rest.sourceToTwo.strict", compare(restString, twoString, SignatureCheckModeStrictArity))
	emitTernary("compare.rest.anyPrimitiveToFixed.none", compare(restAnyPrimitive, oneString, SignatureCheckModeNone))
	emitTernary("compare.rest.anyArrayToFixed.none", compare(restAnyArray, oneString, SignatureCheckModeNone))
	twoStringNumber := make(
		voidType,
		[]tscsSigRelParam{{"a", stringType}, {"b", numberType}},
		2,
		tscsSigRelOptions{},
	)
	twoStringString := make(
		voidType,
		[]tscsSigRelParam{{"a", stringType}, {"b", stringType}},
		2,
		tscsSigRelOptions{},
	)
	twoStringNumberOptional := make(
		voidType,
		[]tscsSigRelParam{{"a", stringType}, {"b", numberType}},
		1,
		tscsSigRelOptions{},
	)
	emitTernary("compare.rest.tupleFixedToMatching.none", compare(restTupleFixed, twoStringNumber, SignatureCheckModeNone))
	emitTernary("compare.rest.tupleFixedToMatching.strict", compare(restTupleFixed, twoStringNumber, SignatureCheckModeStrictArity))
	emitTernary("compare.rest.tupleFixedMismatch.none", compare(restTupleFixed, twoStringString, SignatureCheckModeNone))
	emitTernary("compare.rest.fixedToTupleFixed.strict", compare(oneString, restTupleFixed, SignatureCheckModeStrictArity))
	emitTernary("compare.rest.tupleOptionalToMatching.none", compare(restTupleOptional, twoStringNumberOptional, SignatureCheckModeNone))
	emitTernary("compare.rest.tupleOptionalToRequired.none", compare(restTupleOptional, twoStringNumber, SignatureCheckModeNone))
	emitTernary("compare.rest.tupleOptionalToShort.none", compare(restTupleOptional, oneString, SignatureCheckModeNone))
	emitTernary("compare.rest.tupleOptionalToShort.strict", compare(restTupleOptional, oneString, SignatureCheckModeStrictArity))

	thisString := make(voidType, nil, 0, tscsSigRelOptions{thisType: stringType})
	thisNumber := make(voidType, nil, 0, tscsSigRelOptions{thisType: numberType})
	thisUnion := make(voidType, nil, 0, tscsSigRelOptions{thisType: stringNumber})
	thisVoid := make(voidType, nil, 0, tscsSigRelOptions{thisType: voidType})
	thisUnionMethod := make(
		voidType,
		nil,
		0,
		tscsSigRelOptions{thisType: stringNumber, declaration: methodDeclaration},
	)
	emitTernary("compare.this.stringToUnion.none", compare(thisString, thisUnion, SignatureCheckModeNone))
	emitTernary("compare.this.stringToUnion.strict", compare(thisString, thisUnion, SignatureCheckModeNone))
	emitTernary("compare.this.stringToUnion.method", compare(thisString, thisUnionMethod, SignatureCheckModeNone))
	emitTernary("compare.this.unionToString.none", compare(thisUnion, thisString, SignatureCheckModeNone))
	emitTernary("compare.this.unionToString.strict", compare(thisUnion, thisString, SignatureCheckModeNone))
	emitTernary("compare.this.voidToString.none", compare(thisVoid, thisString, SignatureCheckModeNone))
	emitTernary("compare.this.voidToString.strict", compare(thisVoid, thisString, SignatureCheckModeNone))
	emitTernary("compare.this.sourcePresentTargetAbsent", compare(thisString, zero, SignatureCheckModeNone))
	emitTernary("compare.this.sourceAbsentTargetPresent", compare(zero, thisNumber, SignatureCheckModeNone))
	emitTernary("compare.this.numberToString.none", compare(thisNumber, thisString, SignatureCheckModeNone))
	emitTernary("compare.this.numberToString.strict", compare(thisNumber, thisString, SignatureCheckModeNone))

	returnNumber := make(
		numberType,
		[]tscsSigRelParam{{"x", stringType}},
		1,
		tscsSigRelOptions{},
	)
	returnString := make(
		stringType,
		[]tscsSigRelParam{{"x", stringType}},
		1,
		tscsSigRelOptions{},
	)
	returnStringNumber := make(
		stringNumber,
		[]tscsSigRelParam{{"x", stringType}},
		1,
		tscsSigRelOptions{},
	)
	returnVoid := make(
		voidType,
		[]tscsSigRelParam{{"x", stringType}},
		1,
		tscsSigRelOptions{},
	)
	returnAny := make(
		anyType,
		[]tscsSigRelParam{{"x", stringType}},
		1,
		tscsSigRelOptions{},
	)
	returnNumberConstruct := make(
		numberType,
		[]tscsSigRelParam{{"x", stringType}},
		1,
		tscsSigRelOptions{flags: SignatureFlagsConstruct},
	)
	returnStringConstruct := make(
		stringType,
		[]tscsSigRelParam{{"x", stringType}},
		1,
		tscsSigRelOptions{flags: SignatureFlagsConstruct},
	)
	emitTernary("compare.return.covariant", compare(returnString, returnStringNumber, SignatureCheckModeNone))
	emitTernary("compare.return.invariantFail", compare(returnStringNumber, returnString, SignatureCheckModeNone))
	emitTernary("compare.return.bivariantCallback", compare(returnStringNumber, returnString, SignatureCheckModeBivariantCallback))
	emitTernary("compare.return.strictCallback", compare(returnStringNumber, returnString, SignatureCheckModeStrictCallback))
	emitTernary("compare.return.ignoreTypes", compare(returnStringNumber, returnString, SignatureCheckModeIgnoreReturnTypes))
	emitTernary("compare.return.targetVoid", compare(returnNumber, returnVoid, SignatureCheckModeNone))
	emitTernary("compare.return.targetAny", compare(returnNumber, returnAny, SignatureCheckModeNone))
	emitTernary("compare.return.mismatch", compare(returnNumber, returnString, SignatureCheckModeNone))
	emitTernary("compare.return.constructMismatch", compare(returnNumberConstruct, returnStringConstruct, SignatureCheckModeNone))

	callbackSource := make(
		stringType,
		[]tscsSigRelParam{{"x", stringType}},
		1,
		tscsSigRelOptions{},
	)
	callbackTarget := make(
		stringNumber,
		[]tscsSigRelParam{{"x", stringNumber}},
		1,
		tscsSigRelOptions{},
	)
	callbackSourceObject := makeCallableObject([]*Signature{callbackSource}, nil, false)
	callbackTargetObject := makeCallableObject([]*Signature{callbackTarget}, nil, false)
	outerCallbackSource := make(
		voidType,
		[]tscsSigRelParam{{"cb", callbackSourceObject}},
		1,
		tscsSigRelOptions{},
	)
	outerCallbackTarget := make(
		voidType,
		[]tscsSigRelParam{{"cb", callbackTargetObject}},
		1,
		tscsSigRelOptions{},
	)
	outerCallbackTargetMethod := make(
		voidType,
		[]tscsSigRelParam{{"cb", callbackTargetObject}},
		1,
		tscsSigRelOptions{declaration: methodDeclaration},
	)
	emitTernary("compare.callback.sourceToTarget", compare(outerCallbackSource, outerCallbackTarget, SignatureCheckModeNone))
	emitTernary("compare.callback.methodTarget", compare(outerCallbackSource, outerCallbackTargetMethod, SignatureCheckModeNone))

	predReturnString := make(
		booleanType,
		[]tscsSigRelParam{{"value", stringType}},
		1,
		tscsSigRelOptions{predicate: predString},
	)
	predReturnUnion := make(
		booleanType,
		[]tscsSigRelParam{{"value", stringType}},
		1,
		tscsSigRelOptions{predicate: predUnion},
	)
	predReturnThis := make(
		booleanType,
		[]tscsSigRelParam{{"value", stringType}},
		1,
		tscsSigRelOptions{predicate: predThisString},
	)
	predReturnAssertsIdent := make(
		booleanType,
		[]tscsSigRelParam{{"value", stringType}},
		1,
		tscsSigRelOptions{predicate: predAssertsIdent},
	)
	predReturnAssertsThis := make(
		booleanType,
		[]tscsSigRelParam{{"value", stringType}},
		1,
		tscsSigRelOptions{predicate: predAssertsThis},
	)
	returnBooleanNoPredicate := make(
		booleanType,
		[]tscsSigRelParam{{"value", stringType}},
		1,
		tscsSigRelOptions{},
	)
	emitTernary("compare.predicate.signatureCovariant", compare(predReturnString, predReturnUnion, SignatureCheckModeNone))
	emitTernary("compare.predicate.signatureContravariantFail", compare(predReturnUnion, predReturnString, SignatureCheckModeNone))
	emitTernary("compare.predicate.nonPredicateToIdentifier", compare(returnBooleanNoPredicate, predReturnString, SignatureCheckModeNone))
	emitTernary("compare.predicate.nonPredicateToThis", compare(returnBooleanNoPredicate, predReturnThis, SignatureCheckModeNone))
	emitTernary("compare.predicate.nonPredicateToAssertsIdentifier", compare(returnBooleanNoPredicate, predReturnAssertsIdent, SignatureCheckModeNone))
	emitTernary("compare.predicate.nonPredicateToAssertsThis", compare(returnBooleanNoPredicate, predReturnAssertsThis, SignatureCheckModeNone))

	noArgString := make(stringType, nil, 0, tscsSigRelOptions{})
	emitMode("wrapper.isAssignable.fail", c.isSignatureAssignableTo(noArgNumber, noArgString, false))
	emitMode("wrapper.isAssignable.ignoreReturn", c.isSignatureAssignableTo(noArgNumber, noArgString, true))
	emitMode("wrapper.isAssignable.covariant", c.isSignatureAssignableTo(returnString, returnStringNumber, false))
	emitTernary("wrapper.ignoreTypes.none", compare(noArgNumber, noArgString, SignatureCheckModeIgnoreReturnTypes))

	returnNumberNoArgs := make(numberType, nil, 0, tscsSigRelOptions{})
	returnStringNoArgs := make(stringType, nil, 0, tscsSigRelOptions{})
	returnNumberNoArgsConstruct := make(
		numberType,
		nil,
		0,
		tscsSigRelOptions{flags: SignatureFlagsConstruct},
	)
	returnStringNoArgsConstruct := make(
		stringType,
		nil,
		0,
		tscsSigRelOptions{flags: SignatureFlagsConstruct},
	)

	checkDiagnostics := func(
		key string,
		source *Signature,
		target *Signature,
		mode SignatureCheckMode,
	) {
		captured := []string{}
		reporter := func(message *diagnostics.Message, args ...any) {
			text := strconv.Itoa(int(message.Code()))
			if len(args) != 0 {
				parts := []string{}
				for _, arg := range args {
					parts = append(parts, fmt.Sprint(arg))
				}
				text += ":" + strings.Join(parts, "|")
			}
			captured = append(captured, text)
		}
		result := c.compareSignaturesRelated(
			source,
			target,
			mode,
			true,
			reporter,
			c.compareTypesAssignable,
			nil,
		)
		emitMode(key+".result", int(result))
		emitMode(key+".diagCount", len(captured))
		for index, text := range captured {
			emitMode(key+".diag"+strconv.Itoa(index), text)
		}
	}

	checkDiagnostics("diag.arity", twoString, oneString, SignatureCheckModeNone)
	checkDiagnostics("diag.arityStrict", twoString, oneString, SignatureCheckModeStrictArity)
	checkDiagnostics("diag.this", thisNumber, thisString, SignatureCheckModeNone)
	checkDiagnostics("diag.param", oneNumber, oneStringB, SignatureCheckModeNone)
	checkDiagnostics("diag.returnCall", returnNumber, returnString, SignatureCheckModeNone)
	checkDiagnostics("diag.returnConstruct", returnNumberConstruct, returnStringConstruct, SignatureCheckModeNone)
	checkDiagnostics("diag.returnCallNoArgs", returnNumberNoArgs, returnStringNoArgs, SignatureCheckModeNone)
	checkDiagnostics("diag.returnConstructNoArgs", returnNumberNoArgsConstruct, returnStringNoArgsConstruct, SignatureCheckModeNone)
	checkDiagnostics("diag.predicateKind", predReturnThis, predReturnString, SignatureCheckModeNone)
	checkDiagnostics(
		"diag.predicateIndex",
		predReturnString,
		make(
			booleanType,
			[]tscsSigRelParam{{"value", stringType}},
			1,
			tscsSigRelOptions{predicate: predNumber1},
		),
		SignatureCheckModeNone,
	)
	checkDiagnostics("diag.predicateType", predReturnUnion, predReturnString, SignatureCheckModeNone)
}
