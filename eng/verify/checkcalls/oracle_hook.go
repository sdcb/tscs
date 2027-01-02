// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go and
// .reference/TypeScript/tsc/internal/checker/relater.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: deterministic upstream transcript harness for the
// TypeScriptCS checker-calls slice. Overlaid into the Go checker package only.

package checker

import (
	"fmt"
	"strings"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/binder"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/diagnostics"
	"github.com/microsoft/TypeScript/tsc/internal/evaluator"
	"github.com/microsoft/TypeScript/tsc/internal/jsnum"
	"github.com/microsoft/TypeScript/tsc/internal/parser"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
)

const tscsCallsSource = `declare function overloaded(x: string): "str";
declare function overloaded(x: number): "num";
overloaded("x");
overloaded(1);
overloaded(true);

declare function literal(x: string): "broad";
declare function literal(x: "pick"): "literal";
literal("pick");
literal("hello");

declare function optional(a: string, b?: number): "optional";
optional("x");
optional("x", 2);
optional("x", "bad");
optional();

declare function arity(a: string, b: number): "two";
declare function arity(a: number): "one";
arity(1);
arity("x", 2);
arity(1, 2, 3);

declare function rest(...args: [string, number]): "tuple";
rest("x", 1);
rest("x");
rest("x", 1, true);
rest(1, 2);

declare function union(x: string | number): "union";
union(1);
union("x");
union(true);

declare function anyParam(x: any): "any";
anyParam(true);

declare function unknownParam(x: unknown): "unknown";
unknownParam(1);

declare function voidParam(x: void): "void";
voidParam();

declare function literalParam(x: "hello"): "matched";
literalParam("hello");
literalParam("world");

declare function thisVoid(this: void, x: number): "thisvoid";
thisVoid(1);

declare function thisString(this: string, x: number): "thisstr";
thisString(1);

declare function alpha(x: string): 1;
declare function alpha(x: "a"): 2;
declare function beta(y: number): 3;
declare function beta(y: 1): 4;

literal("pick",);
optional(
`

func tscsCallsBool(value bool) string {
	if value {
		return "true"
	}
	return "false"
}

func tscsCallsInitialize() *Checker {
	c := &Checker{
		strictNullChecks:          true,
		exactOptionalPropertyTypes: false,
	}
	c.compilerOptions = &core.CompilerOptions{}
	c.stringLiteralTypes = make(map[string]*Type)
	c.numberLiteralTypes = make(map[jsnum.Number]*Type)
	c.bigintLiteralTypes = make(map[jsnum.PseudoBigInt]*Type)
	c.enumLiteralTypes = make(map[EnumLiteralKey]*Type)
	c.enumNaNLiteralTypes = make(map[*ast.Symbol]*Type)
	c.unionTypes = make(map[CacheHashKey]*Type)
	c.unionOfUnionTypes = make(map[UnionOfUnionKey]*Type)
	c.intersectionTypes = make(map[CacheHashKey]*Type)
	c.tupleTypes = make(map[CacheHashKey]*Type)
	c.subtypeReductionCache = make(map[CacheHashKey][]*Type)
	c.cachedTypes = make(map[CachedTypeKey]*Type)
	c.cachedSignatures = make(map[CachedSignatureKey]*Signature)
	c.templateLiteralTypes = make(map[CacheHashKey]*Type)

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
	c.numberOrBigIntType = c.getUnionType([]*Type{c.numberType, c.bigintType})
	c.typeofType = c.getUnionType([]*Type{
		c.getStringLiteralType("bigint"),
		c.getStringLiteralType("boolean"),
		c.getStringLiteralType("function"),
		c.getStringLiteralType("number"),
		c.getStringLiteralType("object"),
		c.getStringLiteralType("string"),
		c.getStringLiteralType("symbol"),
		c.getStringLiteralType("undefined"),
	})
	c.templateConstraintType = c.getUnionType([]*Type{
		c.stringType,
		c.numberType,
		c.booleanType,
		c.bigintType,
		c.nullType,
		c.undefinedType,
	})
	c.getGlobalPromiseType = func() *Type { return nil }
	c.getGlobalPromiseTypeChecked = func() *Type { return nil }
	c.getGlobalNonNullableTypeAliasOrNil = func() *ast.Symbol { return nil }
	// The minimal oracle has no lib object types; property-free sentinels preserve
	// indexed-access fallback while resolving shared rest-position helpers.
	c.globalStringType = c.anyType
	c.globalNumberType = c.anyType
	c.globalBooleanType = c.anyType
	c.globalObjectType = c.anyType
	c.getGlobalESSymbolType = func() *Type { return c.anyType }
	c.getGlobalBigIntType = func() *Type { return c.anyType }
	c.evaluate = evaluator.NewEvaluator(c.evaluateEntity, ast.OEKParentheses)
	c.compareTypesAssignable = c.compareTypesAssignableWorker
	c.compareSymbols = c.compareSymbolsWorker
	c.assignableRelation = &Relation{}
	c.identityRelation = &Relation{}
	c.comparableRelation = &Relation{}
	c.subtypeRelation = &Relation{}
	c.strictSubtypeRelation = &Relation{}
	c.globals = ast.NewSymbolTable()
	c.unknownSymbol = c.newSymbol(ast.SymbolFlagsProperty, "unknown")
	c.valueSymbolLinks.Get(c.unknownSymbol).resolvedType = c.errorType
	c.initializeClosures()
	c.compareTypesAssignable = c.compareTypesAssignableWorker
	resolver := c.createNameResolver()
	resolver.OnFailedToResolveSymbol = func(
		location *ast.Node,
		name string,
		_ ast.SymbolFlags,
		message *diagnostics.Message,
	) {
		c.error(location, message, name)
	}
	c.resolveName = resolver.Resolve
	arrayTarget := tscsCallsCreateArrayTarget(c)
	c.globalArrayType = arrayTarget
	c.globalReadonlyArrayType = arrayTarget
	c.anyArrayType = c.createTypeReference(arrayTarget, []*Type{c.anyType})
	c.anyReadonlyArrayType = c.anyArrayType
	c.anySignature = c.newSignature(SignatureFlagsNone, nil, nil, nil, nil, c.anyType, nil, 0)
	c.unknownSignature = c.newSignature(SignatureFlagsNone, nil, nil, nil, nil, c.errorType, nil, 0)
	c.resolvingSignature = c.newSignature(SignatureFlagsNone, nil, nil, nil, nil, c.anyType, nil, 0)
	c.silentNeverSignature = c.newSignature(SignatureFlagsNone, nil, nil, nil, nil, c.silentNeverType, nil, 0)
	return c
}

func tscsCallsCreateArrayTarget(c *Checker) *Type {
	target := c.newObjectType(ObjectFlagsInterface, nil)
	data := target.AsInterfaceType()
	typeParameter := c.newTypeParameter(nil)
	thisType := c.newTypeParameter(nil)
	thisType.AsTypeParameter().isThisType = true
	data.allTypeParameters = []*Type{typeParameter, thisType}
	data.thisType = thisType
	data.instantiations = make(map[CacheHashKey]*Type)
	data.declaredMembers = ast.NewSymbolTable()
	data.declaredMembersResolved = true
	data.baseTypesResolved = true
	target.objectFlags |= ObjectFlagsMembersResolved
	return target
}

func tscsCallsParseAndBind(source string) *ast.SourceFile {
	filePath := tspath.RootedFilePathFromNormalized("/oracle/calls.ts")
	file := parser.ParseSourceFile(ast.SourceFileParseOptions{
		FileName: filePath,
		PathKey:  tspath.CaseSensitive.PathKey(filePath.AsPath()),
	}, source, core.ScriptKindTS)
	binder.BindSourceFile(file)
	return file
}

func tscsCallsFindAll(root *ast.Node, kind ast.Kind) []*ast.Node {
	var found []*ast.Node
	var visit func(node *ast.Node) bool
	visit = func(node *ast.Node) bool {
		if node.Kind == kind {
			found = append(found, node)
		}
		return node.ForEachChild(visit)
	}
	root.ForEachChild(visit)
	return found
}

func tscsCallsLabelOf(signature *Signature, candidates []*Signature, labels []string) string {
	for index, candidate := range candidates {
		if signature == candidate {
			return labels[index]
		}
	}
	return "other"
}

func tscsCallsLabelsOf(signatures []*Signature, candidates []*Signature, labels []string) string {
	parts := make([]string, len(signatures))
	for index, signature := range signatures {
		parts[index] = tscsCallsLabelOf(signature, candidates, labels)
	}
	return strings.Join(parts, ",")
}

type tscsCallsFixture struct {
	prefix     string
	call       *ast.Node
	candidates []*Signature
	labels     []string
}

func tscsCallsAddFixtures(
	fixtures *[]tscsCallsFixture,
	calls []*ast.Node,
	prefix string,
	start int,
	count int,
	candidates []*Signature,
	labels []string,
) {
	for index := 0; index < count; index++ {
		name := prefix
		if index != 0 {
			name = fmt.Sprintf("%s.%d", prefix, index)
		}
		*fixtures = append(*fixtures, tscsCallsFixture{
			prefix:     name,
			call:       calls[start+index],
			candidates: candidates,
			labels:     labels,
		})
	}
}

// RunTSCSCallsOracle emits the deterministic upstream call-resolution transcript.
func RunTSCSCallsOracle() []string {
	lines := make([]string, 0, 360)
	emit := func(key string, value any) {
		lines = append(lines, fmt.Sprintf("%s\t%v", key, value))
	}

	file := tscsCallsParseAndBind(tscsCallsSource)
	calls := tscsCallsFindAll(file.AsNode(), ast.KindCallExpression)
	declarations := tscsCallsFindAll(file.AsNode(), ast.KindFunctionDeclaration)
	if len(calls) != 28 {
		panic(fmt.Sprintf("expected 28 parsed calls, got %d", len(calls)))
	}

	c := tscsCallsInitialize()
	sigsByName := make(map[string][]*Signature)
	for _, declaration := range declarations {
		name := declaration.Name().Text()
		sigsByName[name] = append(sigsByName[name], c.getSignatureFromDeclaration(declaration))
	}
	sig := func(name string, index int) *Signature {
		return sigsByName[name][index]
	}
	over0 := sig("overloaded", 0)
	over1 := sig("overloaded", 1)
	lit0 := sig("literal", 0)
	lit1 := sig("literal", 1)
	opt0 := sig("optional", 0)
	arity0 := sig("arity", 0)
	arity1 := sig("arity", 1)
	rest0 := sig("rest", 0)
	union0 := sig("union", 0)
	any0 := sig("anyParam", 0)
	unknown0 := sig("unknownParam", 0)
	void0 := sig("voidParam", 0)
	literalParam0 := sig("literalParam", 0)
	thisVoid0 := sig("thisVoid", 0)
	thisString0 := sig("thisString", 0)
	alpha0 := sig("alpha", 0)
	alpha1 := sig("alpha", 1)
	beta0 := sig("beta", 0)
	beta1 := sig("beta", 1)

	var fixtures []tscsCallsFixture
	tscsCallsAddFixtures(&fixtures, calls, "overloaded", 0, 3, []*Signature{over0, over1}, []string{"over0", "over1"})
	tscsCallsAddFixtures(&fixtures, calls, "literal", 3, 2, []*Signature{lit0, lit1}, []string{"lit0", "lit1"})
	tscsCallsAddFixtures(&fixtures, calls, "optional", 5, 4, []*Signature{opt0}, []string{"opt0"})
	tscsCallsAddFixtures(&fixtures, calls, "arity", 9, 3, []*Signature{arity0, arity1}, []string{"arity0", "arity1"})
	tscsCallsAddFixtures(&fixtures, calls, "rest", 12, 4, []*Signature{rest0}, []string{"rest0"})
	tscsCallsAddFixtures(&fixtures, calls, "union", 16, 3, []*Signature{union0}, []string{"union0"})
	tscsCallsAddFixtures(&fixtures, calls, "anyParam", 19, 1, []*Signature{any0}, []string{"any0"})
	tscsCallsAddFixtures(&fixtures, calls, "unknownParam", 20, 1, []*Signature{unknown0}, []string{"unknown0"})
	tscsCallsAddFixtures(&fixtures, calls, "voidParam", 21, 1, []*Signature{void0}, []string{"void0"})
	tscsCallsAddFixtures(&fixtures, calls, "literalParam", 22, 2, []*Signature{literalParam0}, []string{"literalParam0"})
	tscsCallsAddFixtures(&fixtures, calls, "thisVoid", 24, 1, []*Signature{thisVoid0}, []string{"thisVoid0"})
	tscsCallsAddFixtures(&fixtures, calls, "thisString", 25, 1, []*Signature{thisString0}, []string{"thisString0"})
	tscsCallsAddFixtures(&fixtures, calls, "trailingComma", 26, 1, []*Signature{lit0, lit1}, []string{"lit0", "lit1"})
	tscsCallsAddFixtures(&fixtures, calls, "incomplete", 27, 1, []*Signature{opt0}, []string{"opt0"})

	for _, fixture := range fixtures {
		args := c.getEffectiveCallArguments(fixture.call)
		mode := CheckModeNormal
		if fixture.prefix == "trailingComma" {
			mode = CheckModeIsForSignatureHelp
		}
		for index, candidate := range fixture.candidates {
			label := fixture.labels[index]
			emit(fmt.Sprintf("%s.%s.arity", fixture.prefix, label), c.hasCorrectArity(fixture.call, args, candidate, false))
			if fixture.prefix == "trailingComma" {
				emit(fmt.Sprintf("%s.%s.arityTrailing", fixture.prefix, label), c.hasCorrectArity(fixture.call, args, candidate, true))
			}
			emit(
				fmt.Sprintf("%s.%s.applicableSubtype", fixture.prefix, label),
				c.isSignatureApplicable(fixture.call, args, candidate, c.subtypeRelation, CheckModeNormal, false, nil),
			)
			emit(
				fmt.Sprintf("%s.%s.applicableAssignable", fixture.prefix, label),
				c.isSignatureApplicable(fixture.call, args, candidate, c.assignableRelation, CheckModeNormal, false, nil),
			)
		}

		var outputCandidates []*Signature
		resolved := c.resolveCall(fixture.call, fixture.candidates, &outputCandidates, mode, SignatureFlagsNone, nil)
		emit(fmt.Sprintf("%s.resolved", fixture.prefix), tscsCallsLabelOf(resolved, fixture.candidates, fixture.labels))
		emit(fmt.Sprintf("%s.outOrder", fixture.prefix), tscsCallsLabelsOf(outputCandidates, fixture.candidates, fixture.labels))
		emit(fmt.Sprintf("%s.returnFlags", fixture.prefix), uint32(c.getReturnTypeOfSignature(resolved).flags))
	}

	alphaBeta := []*Signature{alpha0, alpha1, beta0, beta1}
	alphaBetaLabels := []string{"alpha0", "alpha1", "beta0", "beta1"}
	emit("reorder.ordered", tscsCallsLabelsOf(c.reorderCandidates([]*Signature{alpha0, alpha1, beta0, beta1}, SignatureFlagsNone), alphaBeta, alphaBetaLabels))
	emit("reorder.interleavedSymbols", tscsCallsLabelsOf(c.reorderCandidates([]*Signature{alpha0, beta0, alpha1, beta1}, SignatureFlagsNone), alphaBeta, alphaBetaLabels))
	emit("reorder.literalFirst", tscsCallsLabelsOf(c.reorderCandidates([]*Signature{beta1, alpha0, beta0, alpha1}, SignatureFlagsNone), alphaBeta, alphaBetaLabels))

	innerAlpha0 := c.getOptionalCallSignature(alpha0, SignatureFlagsIsInnerCallChain)
	innerAlpha0Again := c.getOptionalCallSignature(alpha0, SignatureFlagsIsInnerCallChain)
	emit("chain.distinct", innerAlpha0 != alpha0)
	emit("chain.cachedSame", innerAlpha0 == innerAlpha0Again)
	emit("chain.flags", uint32(innerAlpha0.flags&SignatureFlagsCallChainFlags))
	chained := c.reorderCandidates([]*Signature{alpha0, alpha1}, SignatureFlagsIsInnerCallChain)
	emit(
		"chain.reorderFlags",
		fmt.Sprintf(
			"%d,%d",
			uint32(chained[0].flags&SignatureFlagsCallChainFlags),
			uint32(chained[1].flags&SignatureFlagsCallChainFlags),
		),
	)
	emit("chain.reorderDistinct", chained[0] != alpha0 && chained[1] != alpha1)

	emit("pos.rest.0", uint32(c.getTypeAtPosition(rest0, 0).flags))
	emit("pos.rest.1", uint32(c.getTypeAtPosition(rest0, 1).flags))
	emit("pos.rest.2", uint32(c.getTypeAtPosition(rest0, 2).flags))
	emit("pos.rest.try2Nil", c.tryGetTypeAtPosition(rest0, 2) == nil)
	emit("pos.optional.0", uint32(c.getTypeAtPosition(opt0, 0).flags))
	emit("pos.optional.1", uint32(c.getTypeAtPosition(opt0, 1).flags))
	emit("pos.optional.2", uint32(c.getTypeAtPosition(opt0, 2).flags))
	emit("pos.optional.try1Nil", c.tryGetTypeAtPosition(opt0, 1) == nil)
	emit("pos.optional.try2Nil", c.tryGetTypeAtPosition(opt0, 2) == nil)
	emit("this.voidFlags", uint32(c.getThisTypeOfSignature(thisVoid0).flags))
	emit("this.stringFlags", uint32(c.getThisTypeOfSignature(thisString0).flags))
	emit("this.overloadedNil", c.getThisTypeOfSignature(over0) == nil)
	emit("rest.nonArray.fixedTupleNil", c.getNonArrayRestType(rest0) == nil)
	emit("rest.nonArray.fixedNil", c.getNonArrayRestType(over0) == nil)

	failedOverArgs := c.getEffectiveCallArguments(calls[2])
	combinedOver := c.getCandidateForOverloadFailure(calls[2], []*Signature{over0, over1}, failedOverArgs, false, CheckModeNormal)
	emit("combined.over.distinct", combinedOver != over0 && combinedOver != over1)
	emit("combined.over.flags", uint32(combinedOver.flags))
	emit("combined.over.minArg", int(combinedOver.minArgumentCount))
	emit("combined.over.paramCount", len(combinedOver.parameters))
	emit("combined.over.effectiveParamCount", c.getParameterCount(combinedOver))
	emit("combined.over.hasRest", signatureHasRestParameter(combinedOver))
	emit("combined.over.returnFlags", uint32(c.getReturnTypeOfSignature(combinedOver).flags))
	emit("combined.over.param0Name", combinedOver.parameters[0].Name())
	emit("combined.over.param0Flags", uint32(c.getTypeOfParameter(combinedOver.parameters[0]).flags))
	emit("combined.over.param0SubtypeFlags", uint32(c.getTypeAtPosition(combinedOver, 0).flags))
	emit(
		"combined.over.param0TargetFirst",
		c.valueSymbolLinks.Get(combinedOver.parameters[0]).target == over0.parameters[0],
	)

	failedArityArgs := c.getEffectiveCallArguments(calls[11])
	combinedArity := c.getCandidateForOverloadFailure(calls[11], []*Signature{arity0, arity1}, failedArityArgs, false, CheckModeNormal)
	emit("combined.arity.flags", uint32(combinedArity.flags))
	emit("combined.arity.minArg", int(combinedArity.minArgumentCount))
	emit("combined.arity.paramCount", len(combinedArity.parameters))
	emit("combined.arity.returnFlags", uint32(c.getReturnTypeOfSignature(combinedArity).flags))
	emit("combined.arity.param0Flags", uint32(c.getTypeOfParameter(combinedArity.parameters[0]).flags))
	emit("combined.arity.param1Flags", uint32(c.getTypeOfParameter(combinedArity.parameters[1]).flags))
	emit(
		"combined.arity.param1TargetFirst",
		c.valueSymbolLinks.Get(combinedArity.parameters[1]).target == arity0.parameters[1],
	)
	longest := c.getCandidateForOverloadFailure(calls[11], []*Signature{arity0, arity1}, failedArityArgs, true, CheckModeNormal)
	emit("failure.longest", tscsCallsLabelOf(longest, []*Signature{arity0, arity1}, []string{"arity0", "arity1"}))
	singleFallback := c.getCandidateForOverloadFailure(calls[1], []*Signature{over0}, c.getEffectiveCallArguments(calls[1]), false, CheckModeNormal)
	emit("failure.singleSame", singleFallback == over0)

	var unknownOutput []*Signature
	unknown := c.resolveCall(calls[0], []*Signature{}, &unknownOutput, CheckModeNormal, SignatureFlagsNone, nil)
	emit("unknown.outCount", len(unknownOutput))
	emit("unknown.flags", uint32(unknown.flags))
	emit("unknown.returnFlags", uint32(unknown.resolvedReturnType.flags))
	emit("unknown.declNil", unknown.declaration == nil)
	emit("unknown.paramsNil", unknown.parameters == nil)
	emit("unknown.minArg", int(unknown.minArgumentCount))

	callable := c.newObjectType(ObjectFlagsAnonymous, nil)
	callable.objectFlags |= ObjectFlagsMembersResolved
	c.setStructuredTypeSignatures(callable.AsStructuredType(), []*Signature{over0, over1}, nil, nil)
	callableSignatures := c.getSignaturesOfType(callable, SignatureKindCall)
	var typeOutput []*Signature
	fromType := c.resolveCall(calls[1], callableSignatures, &typeOutput, CheckModeNormal, SignatureFlagsNone, nil)
	emit("collection.resolved", tscsCallsLabelOf(fromType, []*Signature{over0, over1}, []string{"over0", "over1"}))
	emit("collection.outOrder", tscsCallsLabelsOf(typeOutput, []*Signature{over0, over1}, []string{"over0", "over1"}))
	emit("collection.returnFlags", uint32(c.getReturnTypeOfSignature(fromType).flags))

	variadicFile := tscsCallsParseAndBind("declare function variadicRest(...args: [string, ...number[]]): string; variadicRest(\"x\", 1);")
	variadicDeclaration := tscsCallsFindAll(variadicFile.AsNode(), ast.KindFunctionDeclaration)[0]
	variadicCall := tscsCallsFindAll(variadicFile.AsNode(), ast.KindCallExpression)[0]
	variadicSignature := c.getSignatureFromDeclaration(variadicDeclaration)
	variadicArgs := c.getEffectiveCallArguments(variadicCall)
	emit("variadic.restNonArrayNil", c.getNonArrayRestType(variadicSignature) == nil)
	variadicPos0 := c.tryGetTypeAtPosition(variadicSignature, 0)
	emit("variadic.tryPos0String", variadicPos0 != nil && variadicPos0.flags&TypeFlagsString != 0)
	variadicPos1 := c.tryGetTypeAtPosition(variadicSignature, 1)
	emit("variadic.tryPos1String", variadicPos1 != nil && variadicPos1.flags&TypeFlagsString != 0)
	variadicPos2 := c.tryGetTypeAtPosition(variadicSignature, 2)
	emit("variadic.tryPos2Number", variadicPos2 != nil && variadicPos2.flags&TypeFlagsNumber != 0)
	emit(
		"variadic.applicableSubtype",
		c.isSignatureApplicable(variadicCall, variadicArgs, variadicSignature, c.subtypeRelation, CheckModeNormal, false, nil),
	)
	emit(
		"variadic.applicableAssignable",
		c.isSignatureApplicable(variadicCall, variadicArgs, variadicSignature, c.assignableRelation, CheckModeNormal, false, nil),
	)
	var variadicOutput []*Signature
	variadicResolved := c.resolveCall(
		variadicCall,
		[]*Signature{variadicSignature},
		&variadicOutput,
		CheckModeNormal,
		SignatureFlagsNone,
		nil,
	)
	emit("variadic.resolvedSame", variadicResolved == variadicSignature)
	emit("variadic.returnFlags", uint32(c.getReturnTypeOfSignature(variadicResolved).flags))

	receiverFile := tscsCallsParseAndBind("declare function m(this: string, x: number): string; obj.m(1);")
	receiverDeclaration := tscsCallsFindAll(receiverFile.AsNode(), ast.KindFunctionDeclaration)[0]
	receiverCall := tscsCallsFindAll(receiverFile.AsNode(), ast.KindCallExpression)[0]
	receiverCallee := receiverCall.AsCallExpression().Expression
	receiverObject := receiverCallee.AsPropertyAccessExpression().Expression
	receiverChecker := tscsCallsInitialize()
	receiverSignature := receiverChecker.getSignatureFromDeclaration(receiverDeclaration)
	receiverArgs := receiverChecker.getEffectiveCallArguments(receiverCall)
	receiverApplicable := receiverChecker.isSignatureApplicable(
		receiverCall,
		receiverArgs,
		receiverSignature,
		receiverChecker.assignableRelation,
		CheckModeNormal,
		false,
		nil,
	)
	emit("receiver.applicable", receiverApplicable)
	receiverResolved := receiverChecker.symbolNodeLinks.Get(receiverObject).resolvedSymbol
	emit(
		"receiver.resolvedUnknown",
		receiverResolved != nil && receiverResolved == receiverChecker.unknownSymbol,
	)
	receiverType := receiverChecker.getThisArgumentType(receiverObject)
	emit("receiver.thisArgumentAny", receiverType != nil && receiverType.flags&TypeFlagsAny != 0)

	untypedFile := tscsCallsParseAndBind("declare function f(x: number): string; f(1);")
	untypedCall := tscsCallsFindAll(untypedFile.AsNode(), ast.KindCallExpression)[0]
	untypedChecker := tscsCallsInitialize()
	var untypedOutput []*Signature
	errorResolved := untypedChecker.resolveCallExpression(untypedCall, &untypedOutput, CheckModeNormal)
	emit("untyped.error.flags", uint32(errorResolved.flags))
	emit("untyped.error.returnFlags", uint32(untypedChecker.getReturnTypeOfSignature(errorResolved).flags))
	emit("untyped.error.outCount", len(untypedOutput))
	untypedDiagnostics := untypedChecker.diagnostics.GetDiagnosticsForFile(untypedFile)
	emit("untyped.error.diagnosticCount", len(untypedDiagnostics))
	if len(untypedDiagnostics) != 0 {
		diagnostic := untypedDiagnostics[0]
		emit("untyped.error.diagnosticCode", int(diagnostic.Code()))
		emit("untyped.error.diagnosticPos", diagnostic.Pos())
		emit("untyped.error.diagnosticEnd", diagnostic.End())
		emit("untyped.error.diagnosticText", diagnostic.String())
	}

	var anyOutput []*Signature
	anyResolved := untypedChecker.resolveUntypedCall(untypedCall)
	anyResolvedAgain := untypedChecker.resolveUntypedCall(untypedCall)
	emit("untyped.any.flags", uint32(anyResolved.flags))
	emit("untyped.any.returnFlags", uint32(untypedChecker.getReturnTypeOfSignature(anyResolved).flags))
	emit("untyped.any.outCount", len(anyOutput))
	emit("untyped.any.sameOnRepeat", anyResolved == anyResolvedAgain)
	emit("untyped.any.distinctFromError", anyResolved != errorResolved)
	explicitError := untypedChecker.resolveErrorCall(untypedCall)
	emit("untyped.errorFromType.sameUnknown", explicitError == errorResolved)
	return lines
}
