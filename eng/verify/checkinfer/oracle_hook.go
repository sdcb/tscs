// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go and inference.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: deterministic upstream transcript harness for the
// TypeScriptCS checker inference slice. Overlaid into the Go checker package only.

package checker

import (
	"fmt"
	"strings"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/binder"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/evaluator"
	"github.com/microsoft/TypeScript/tsc/internal/jsnum"
	"github.com/microsoft/TypeScript/tsc/internal/parser"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
)

const tscsInferSource = `interface Box<out T> { value: T; }
interface Fn<A> { (y: A): number; }
declare function identity<T>(x: T): T;
declare function discard<T>(x: T): void;
declare function pair<T, U>(a: T, b: U): [T, U];
declare function pick<T>(a: T, b: T): T;
declare function list<T>(x: T[]): T[];
declare function unbox<T>(box: Box<T>): T;
declare function badRest<T>(...args: T): void;
declare function constrained<T extends string>(x: T): T;
declare function bounded<T extends string | number>(x: T): T;
declare function unionParam<T>(x: T | "literal"): T;
declare function make<T>(): T;
declare function withDefault<T extends string = "fallback">(x?: T): T;
declare function fallbackDefault<T = boolean, U = T>(x: U): T | U;
declare function sourceGeneric<T>(x: T): T[];
declare function sourceReturn<T>(): T[];
declare function contextualSignature(x: string): number[];
declare function factory<T>(x: T): Fn<T>;
declare function second<T>(x: T): T;

identity(42);
identity("hello");
identity(true);
discard(1);
pair(1, "two");
pick(1, 2);
pick("x", "y");
badRest(1);
constrained("ok");
constrained(1);
bounded(true);
unionParam("literal");
unionParam(42);
const contextual: string = make();
const contextualArg: string = identity(42);
withDefault();
fallbackDefault(1);
`

func tscsInferBool(value bool) string {
	if value {
		return "true"
	}
	return "false"
}

func tscsInferInitialize() *Checker {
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
	resolver.OnFailedToResolveSymbol = nil
	c.resolveName = resolver.Resolve
	arrayTarget := tscsInferCreateArrayTarget(c)
	c.globalArrayType = arrayTarget
	c.globalReadonlyArrayType = arrayTarget
	c.anyArrayType = c.createTypeReference(arrayTarget, []*Type{c.anyType})
	c.anyReadonlyArrayType = c.anyArrayType
	c.arrayVariances = []VarianceFlags{VarianceFlagsCovariant}
	c.anySignature = c.newSignature(SignatureFlagsNone, nil, nil, nil, nil, c.anyType, nil, 0)
	c.unknownSignature = c.newSignature(SignatureFlagsNone, nil, nil, nil, nil, c.errorType, nil, 0)
	c.resolvingSignature = c.newSignature(SignatureFlagsNone, nil, nil, nil, nil, c.anyType, nil, 0)
	c.silentNeverSignature = c.newSignature(SignatureFlagsNone, nil, nil, nil, nil, c.silentNeverType, nil, 0)
	return c
}

func tscsInferCreateArrayTarget(c *Checker) *Type {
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

func tscsInferParseAndBind(source string) *ast.SourceFile {
	filePath := tspath.RootedFilePathFromNormalized("/oracle/inference.ts")
	file := parser.ParseSourceFile(ast.SourceFileParseOptions{
		FileName: filePath,
		PathKey:  tspath.CaseSensitive.PathKey(filePath.AsPath()),
	}, source, core.ScriptKindTS)
	binder.BindSourceFile(file)
	return file
}

func tscsInferFindAll(root *ast.Node, kind ast.Kind) []*ast.Node {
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

func tscsInferFormatType(t *Type) string {
	detail := "-"
	switch {
	case t.flags&TypeFlagsStringLiteral != 0:
		detail = "s=" + getStringLiteralValue(t)
	case t.flags&TypeFlagsNumberLiteral != 0:
		detail = "n=" + getNumberLiteralValue(t).String()
	case t.flags&TypeFlagsBooleanLiteral != 0:
		detail = "b=" + tscsInferBool(getBooleanLiteralValue(t))
	case t.flags&TypeFlagsUnionOrIntersection != 0:
		parts := make([]string, 0, len(t.Types()))
		for _, constituent := range t.Types() {
			parts = append(parts, tscsInferFormatType(constituent))
		}
		prefix := "x="
		if t.flags&TypeFlagsUnion != 0 {
			prefix = "u="
		}
		detail = prefix + strings.Join(parts, "|")
	case t.flags&TypeFlagsIntrinsic != 0:
		detail = "i=" + t.AsIntrinsicType().intrinsicName
	}
	fresh := 0
	if isFreshLiteralType(t) {
		fresh = 1
	}
	return fmt.Sprintf("f=%X;o=%X;fr=%d;d=%s", uint32(t.flags), uint32(t.objectFlags), fresh, detail)
}

func tscsInferFormatTypes(types []*Type) string {
	parts := make([]string, 0, len(types))
	for _, t := range types {
		parts = append(parts, tscsInferFormatType(t))
	}
	return strings.Join(parts, ",")
}

func tscsInferCandidateList(info *InferenceInfo) string {
	if info.candidates == nil {
		return ""
	}
	return tscsInferFormatTypes(info.candidates)
}

func tscsInferTryCall(
	c *Checker,
	node *ast.Node,
	signature *Signature,
	args []*ast.Node,
	relation *Relation,
	mode CheckMode,
) (bool, *InferenceContext, []*Type, *Signature) {
	if !c.hasCorrectArity(node, args, signature, false) {
		return false, nil, nil, nil
	}
	inferenceFlags := InferenceFlagsNone
	if ast.IsInJSFile(node) {
		inferenceFlags |= InferenceFlagsAnyDefault
	}
	context := c.newInferenceContext(signature.TypeParameters(), signature, inferenceFlags, nil)
	typeArguments := c.inferTypeArguments(node, signature, args, mode|CheckModeSkipGenericFunctions, context)
	instantiated := c.getSignatureInstantiation(
		signature,
		typeArguments,
		ast.IsInJSFile(signature.declaration),
		context.inferredTypeParameters,
	)
	applicable := c.isSignatureApplicable(node, args, instantiated, relation, mode, false, nil)
	return applicable, context, typeArguments, instantiated
}

// RunTSCSInferOracle emits the deterministic upstream inference transcript.
func RunTSCSInferOracle() []string {
	lines := make([]string, 0, 240)
	emit := func(key string, value any) {
		lines = append(lines, fmt.Sprintf("%s\t%v", key, value))
	}

	file := tscsInferParseAndBind(tscsInferSource)
	declarations := tscsInferFindAll(file.AsNode(), ast.KindFunctionDeclaration)
	calls := tscsInferFindAll(file.AsNode(), ast.KindCallExpression)
	if len(declarations) != 18 || len(calls) != 17 {
		panic(fmt.Sprintf("expected 18 declarations and 17 calls, got %d and %d", len(declarations), len(calls)))
	}

	c := tscsInferInitialize()
	signatures := make(map[string]*Signature)
	for _, declaration := range declarations {
		signatures[declaration.Name().Text()] = c.getSignatureFromDeclaration(declaration)
	}

	for index := 0; index < len(calls); index++ {
		if index == 7 {
			continue
		}
		call := calls[index]
		name := call.Expression().Text()
		signature := signatures[name]
		args := c.getEffectiveCallArguments(call)
		prefix := fmt.Sprintf("call.%d.%s", index, name)
		emit(prefix+".arity", c.hasCorrectArity(call, args, signature, false))
		applicable, context, typeArguments, instantiated := tscsInferTryCall(
			c,
			call,
			signature,
			args,
			c.subtypeRelation,
			CheckModeNormal,
		)
		emit(prefix+".applicable", applicable)
		if context == nil {
			panic("generic call produced no inference result")
		}
		emit(prefix+".typeArgs", tscsInferFormatTypes(typeArguments))
		counts := make([]string, len(context.inferences))
		candidates := make([]string, len(context.inferences))
		priorities := make([]string, len(context.inferences))
		topLevel := make([]string, len(context.inferences))
		fixed := make([]string, len(context.inferences))
		for infoIndex, info := range context.inferences {
			counts[infoIndex] = fmt.Sprintf("%d:%d", len(info.candidates), len(info.contraCandidates))
			candidates[infoIndex] = tscsInferCandidateList(info)
			priorities[infoIndex] = fmt.Sprintf("%d", int32(info.priority))
			topLevel[infoIndex] = tscsInferBool(info.topLevel)
			fixed[infoIndex] = tscsInferBool(info.isFixed)
		}
		emit(prefix+".candidateCounts", strings.Join(counts, ","))
		emit(prefix+".candidates", strings.Join(candidates, "|"))
		emit(prefix+".priorities", strings.Join(priorities, ","))
		emit(prefix+".topLevel", strings.Join(topLevel, ","))
		emit(prefix+".resultParam0", tscsInferFormatType(c.getTypeAtPosition(instantiated, 0)))
		emit(prefix+".resultReturn", tscsInferFormatType(c.getReturnTypeOfSignature(instantiated)))

		mapper := c.getMapperFromContext(context)
		emit(prefix+".mapperPresent", mapper != nil)
		emit(prefix+".beforeMapFixed", strings.Join(fixed, ","))
		var mapped *Type
		firstParameter := signature.TypeParameters()[0]
		if mapper != nil {
			mapped = c.instantiateType(firstParameter, mapper)
		}
		emit(prefix+".mappedSame", mapped == typeArguments[0])
		emit(prefix+".afterMapFirstFixed", context.inferences[0].isFixed)
		emit(prefix+".returnMapperPresent", context.returnMapper != nil)
	}

	identity := signatures["identity"]
	identityT := identity.TypeParameters()[0]
	list := signatures["list"]
	listT := list.TypeParameters()[0]
	pair := signatures["pair"]
	pairT := pair.TypeParameters()[0]

	arraySource := c.createArrayType(c.getStringLiteralType("z"))
	arrayTarget := c.createArrayType(listT)
	arrayContext := c.newInferenceContext([]*Type{listT}, list, InferenceFlagsNone, nil)
	c.inferTypes(arrayContext.inferences, arraySource, arrayTarget, InferencePriorityNone, false)
	emit("direct.array.candidateCounts", fmt.Sprintf("%d", len(arrayContext.inferences[0].candidates)))
	emit("direct.array.candidates", tscsInferCandidateList(arrayContext.inferences[0]))
	emit("direct.array.topLevel", arrayContext.inferences[0].topLevel)
	emit("direct.array.result", tscsInferFormatType(c.getInferredType(arrayContext, 0)))

	var interfaceDeclaration *ast.Node
	for _, candidate := range tscsInferFindAll(file.AsNode(), ast.KindInterfaceDeclaration) {
		if candidate.Name().Text() == "Box" {
			interfaceDeclaration = candidate
			break
		}
	}
	boxSymbol := interfaceDeclaration.Symbol()
	declaredBox := c.getDeclaredTypeOfSymbol(boxSymbol)
	boxOfString := c.createTypeReference(declaredBox, []*Type{c.stringType})
	unbox := signatures["unbox"]
	unboxT := unbox.TypeParameters()[0]
	boxOfT := c.createTypeReference(declaredBox, []*Type{unboxT})
	boxContext := c.newInferenceContext([]*Type{unboxT}, unbox, InferenceFlagsNone, nil)
	c.inferTypes(boxContext.inferences, boxOfString, boxOfT, InferencePriorityNone, false)
	emit("direct.box.candidateCount", len(boxContext.inferences[0].candidates))
	emit("direct.box.candidates", tscsInferCandidateList(boxContext.inferences[0]))
	emit("direct.box.result", tscsInferFormatType(c.getInferredType(boxContext, 0)))
	instantiatedBox := c.instantiateType(boxOfT, c.getMapperFromContext(boxContext))
	emit("direct.box.instantiatedSameSource", instantiatedBox == boxOfString)
	emit("direct.box.fixed", boxContext.inferences[0].isFixed)

	numberOne := c.getNumberLiteralType(1)
	numberTwo := c.getNumberLiteralType(2)
	multiple := c.newInferenceContext([]*Type{identityT}, identity, InferenceFlagsNone, nil)
	c.inferTypes(multiple.inferences, numberOne, identityT, InferencePriorityNone, false)
	c.inferTypes(multiple.inferences, numberTwo, identityT, InferencePriorityNone, false)
	emit("direct.multiple.candidateCount", len(multiple.inferences[0].candidates))
	emit("direct.multiple.candidates", tscsInferCandidateList(multiple.inferences[0]))
	emit("direct.multiple.priority", int32(multiple.inferences[0].priority))
	emit("direct.multiple.result", tscsInferFormatType(c.getInferredType(multiple, 0)))

	priority := c.newInferenceContext([]*Type{identityT}, identity, InferenceFlagsNone, nil)
	c.inferTypes(priority.inferences, c.getStringLiteralType("unused"), identityT, InferencePriorityReturnType, false)
	c.inferTypes(priority.inferences, c.getNumberLiteralType(7), identityT, InferencePriorityNone, false)
	emit("direct.priority.candidateCount", len(priority.inferences[0].candidates))
	emit("direct.priority.candidates", tscsInferCandidateList(priority.inferences[0]))
	emit("direct.priority.priority", int32(priority.inferences[0].priority))
	emit("direct.priority.result", tscsInferFormatType(c.getInferredType(priority, 0)))

	normal := c.newInferenceContext([]*Type{identityT}, identity, InferenceFlagsNone, nil)
	emit("default.normal", tscsInferFormatType(c.getInferredType(normal, 0)))
	noDefault := c.newInferenceContext([]*Type{identityT}, identity, InferenceFlagsNoDefault, nil)
	emit("default.noDefault", tscsInferFormatType(c.getInferredType(noDefault, 0)))
	anyDefault := c.newInferenceContext([]*Type{identityT}, identity, InferenceFlagsAnyDefault, nil)
	emit("default.anyDefault", tscsInferFormatType(c.getInferredType(anyDefault, 0)))

	original := c.newInferenceContext([]*Type{identityT}, identity, InferenceFlagsNone, nil)
	cloned := c.cloneInferenceContext(original, InferenceFlagsNoDefault)
	c.inferTypes(original.inferences, c.getStringLiteralType("x"), identityT, InferencePriorityNone, false)
	emit("clone.originalCandidates", len(original.inferences[0].candidates))
	emit("clone.cloneCandidates", len(cloned.inferences[0].candidates))
	emit("clone.originalResult", tscsInferFormatType(c.getInferredType(original, 0)))
	emit("clone.cloneDefault", tscsInferFormatType(c.getInferredType(cloned, 0)))

	cloneSource := c.newInferenceContext([]*Type{pairT, pair.TypeParameters()[1]}, pair, InferenceFlagsNone, nil)
	c.inferTypes(cloneSource.inferences, numberOne, pairT, InferencePriorityNone, false)
	inferredPart := c.cloneInferredPartOfContext(cloneSource)
	emit("clone.inferredPartPresent", inferredPart != nil)
	count := -1
	overlap := false
	if inferredPart != nil {
		count = len(inferredPart.inferences)
		overlap = hasOverlappingInferences(cloneSource.inferences, inferredPart.inferences)
	}
	emit("clone.inferredPartCount", count)
	emit("clone.inferredPartOverlap", overlap)

	mergeTarget := c.newInferenceContext([]*Type{identityT}, identity, InferenceFlagsNone, nil)
	mergeSource := c.newInferenceContext([]*Type{identityT}, identity, InferenceFlagsNone, nil)
	c.inferTypes(mergeSource.inferences, numberOne, identityT, InferencePriorityNone, false)
	c.mergeInferences(mergeTarget.inferences, mergeSource.inferences)
	emit("merge.identity", mergeTarget.inferences[0] == mergeSource.inferences[0])
	emit("merge.candidateCount", len(mergeTarget.inferences[0].candidates))

	contra := c.newInferenceContext([]*Type{identityT}, identity, InferenceFlagsNone, nil)
	c.inferTypes(contra.inferences, c.getStringLiteralType("contra"), identityT, InferencePriorityNone, true)
	emit("contra.candidateCount", len(contra.inferences[0].candidates))
	emit("contra.contraCount", len(contra.inferences[0].contraCandidates))
	emit("contra.result", tscsInferFormatType(c.getInferredType(contra, 0)))

	fixing := c.newInferenceContext([]*Type{identityT}, identity, InferenceFlagsNone, nil)
	c.inferTypes(fixing.inferences, c.getNumberLiteralType(9), identityT, InferencePriorityNone, false)
	fixedExpected := c.getInferredType(fixing, 0)
	fixingMapper := c.getMapperFromContext(fixing)
	emit("fixing.before", fixing.inferences[0].isFixed)
	fixedActual := c.instantiateType(identityT, fixingMapper)
	emit("fixing.same", fixedExpected == fixedActual)
	emit("fixing.after", fixing.inferences[0].isFixed)
	emit("fixing.distinctMapper", fixingMapper != fixing.nonFixingMapper)

	constrained := signatures["constrained"]
	bounded := signatures["bounded"]
	withDefault := signatures["withDefault"]
	fallbackDefault := signatures["fallbackDefault"]
	sourceGeneric := signatures["sourceGeneric"]
	sourceReturn := signatures["sourceReturn"]
	contextualSignature := signatures["contextualSignature"]
	factory := signatures["factory"]
	second := signatures["second"]

	constrainedT := constrained.TypeParameters()[0]
	withDefaultT := withDefault.TypeParameters()[0]
	resolvedConstraint := c.getConstraintOfTypeParameter(constrainedT)
	resolvedDefault := c.getDefaultFromTypeParameter(withDefaultT)
	emit("constraint.resolved", tscsInferFormatType(resolvedConstraint))
	emit("constraint.bounded", tscsInferFormatType(c.getConstraintOfTypeParameter(bounded.TypeParameters()[0])))
	emit("default.resolved", tscsInferFormatType(resolvedDefault))

	withDefaultInstantiation := c.getSignatureInstantiation(withDefault, nil, false, nil)
	emit("instantiation.withDefault.param0", tscsInferFormatType(c.getTypeAtPosition(withDefaultInstantiation, 0)))
	emit("instantiation.withDefault.return", tscsInferFormatType(c.getReturnTypeOfSignature(withDefaultInstantiation)))

	fallbackInstantiation := c.getSignatureInstantiation(fallbackDefault, []*Type{c.numberType}, false, nil)
	emit("instantiation.fallback.param0", tscsInferFormatType(c.getTypeAtPosition(fallbackInstantiation, 0)))
	emit("instantiation.fallback.return", tscsInferFormatType(c.getReturnTypeOfSignature(fallbackInstantiation)))

	parameterContext := c.instantiateSignatureInContextOf(sourceGeneric, contextualSignature, nil, nil)
	emit("contextSignature.parameter.param0", tscsInferFormatType(c.getTypeAtPosition(parameterContext, 0)))
	emit("contextSignature.parameter.return", tscsInferFormatType(c.getReturnTypeOfSignature(parameterContext)))

	returnContext := c.instantiateSignatureInContextOf(sourceReturn, contextualSignature, nil, nil)
	emit("contextSignature.return.paramCount", c.getParameterCount(returnContext))
	emit("contextSignature.return.return", tscsInferFormatType(c.getReturnTypeOfSignature(returnContext)))

	var fnInterfaceDeclaration *ast.Node
	for _, candidate := range tscsInferFindAll(file.AsNode(), ast.KindInterfaceDeclaration) {
		if candidate.Name().Text() == "Fn" {
			fnInterfaceDeclaration = candidate
			break
		}
	}
	fnSymbol := fnInterfaceDeclaration.Symbol()
	declaredFn := c.getDeclaredTypeOfSymbol(fnSymbol)
	factory.resolvedReturnType = c.createTypeReference(declaredFn, []*Type{factory.TypeParameters()[0]})
	inferredTypeParameter := pair.TypeParameters()[1]
	factoryInstantiation := c.getSignatureInstantiation(
		factory,
		[]*Type{c.stringType},
		false,
		[]*Type{inferredTypeParameter},
	)
	factoryReturn := c.getReturnTypeOfSignature(factoryInstantiation)
	factoryReturnSignature := c.getSingleCallOrConstructSignature(factoryReturn)
	emit("instantiation.special.returnSignaturePresent", factoryReturnSignature != nil)
	var returnTypeParameters []*Type
	if factoryReturnSignature != nil {
		returnTypeParameters = factoryReturnSignature.TypeParameters()
	}
	emit("instantiation.special.returnTypeParameterCount", len(returnTypeParameters))
	sameInferredTypeParameter := len(returnTypeParameters) == 1 && returnTypeParameters[0] == inferredTypeParameter
	emit("instantiation.special.sameInferredTypeParameter", sameInferredTypeParameter)
	emit("instantiation.special.param0", tscsInferFormatType(c.getTypeAtPosition(factoryInstantiation, 0)))
	emit("instantiation.special.returnTypeParameter0", tscsInferFormatType(c.getTypeAtPosition(factoryReturnSignature, 0)))
	emit("instantiation.special.returnReturn", tscsInferFormatType(c.getReturnTypeOfSignature(factoryReturnSignature)))
	emit("instantiation.special.singleSignatureFlag", factoryReturn.objectFlags&ObjectFlagsSingleSignatureType != 0)
	emit("instantiation.special.objectCached", c.getOrCreateTypeFromSignature(factoryReturnSignature) == factoryReturn)

	canonical := c.getCanonicalSignature(identity)
	emit("canonical.distinct", canonical != identity)
	emit("canonical.cachedSame", c.getCanonicalSignature(identity) == canonical)
	emit("canonical.typeParameterCount", len(canonical.TypeParameters()))
	emit("canonical.param0SameOriginal", c.getTypeAtPosition(canonical, 0) == identityT)
	emit("canonical.returnSameOriginal", c.getReturnTypeOfSignature(canonical) == identityT)

	secondT := second.TypeParameters()[0]
	uniqueContext := c.newInferenceContext([]*Type{}, identity, InferenceFlagsNone, nil)
	uniqueContext.inferredTypeParameters = []*Type{identityT}
	unique := c.getUniqueTypeParameters(uniqueContext, second.TypeParameters())
	emit("unique.typeParameterCount", len(unique))
	emit("unique.name", unique[0].symbol.Name())
	emit("unique.targetSame", unique[0].AsTypeParameter().target == secondT)
	emit("unique.mapperPresent", unique[0].AsTypeParameter().mapper != nil)
	noCollisionContext := c.newInferenceContext([]*Type{}, identity, InferenceFlagsNone, nil)
	noCollision := c.getUniqueTypeParameters(noCollisionContext, second.TypeParameters())
	emit("unique.noCollisionSame", noCollision[0] == secondT)

	return lines
}
