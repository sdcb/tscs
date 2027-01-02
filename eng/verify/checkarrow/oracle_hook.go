// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go,
// .reference/TypeScript/tsc/internal/checker/relater.go,
// .reference/TypeScript/tsc/internal/ast/functionflags.go, parser/binder APIs.
// Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: offline oracle hook compiled only into a temporary
// overlay of the pinned upstream checker package; it invokes the real Go
// function-expression implementation on real ParseSourceFile inputs.

package checker

import (
	"encoding/base64"
	"fmt"
	"strconv"
	"strings"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/binder"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/jsnum"
	"github.com/microsoft/TypeScript/tsc/internal/parser"
)

type checkArrowOracleFixture struct {
	key                  string
	source               string
	mode                 string
	inspectContextual    bool
	inspectBody          bool
	inspectReturnContext bool
	runDeferred          bool
}

type checkArrowOracleProgram struct {
	Program
	options *core.CompilerOptions
}

func (p *checkArrowOracleProgram) Options() *core.CompilerOptions {
	return p.options
}

func (p *checkArrowOracleProgram) GetEmitModuleFormatOfFile(ast.HasFileName) core.ModuleKind {
	return core.ModuleKindESNext
}

var checkArrowOracleFixtures = []checkArrowOracleFixture{
	{"arrow.contextual.literal", "let f: (x: number) => \"ok\" = x => \"ok\";", "check", true, true, false, true},
	{"arrow.contextual.identifier", "let f: (x: number) => number = x => x;", "check", true, true, false, true},
	{"arrow.contextual.widen", "const f = (x: number) => \"ok\";", "check", true, true, false, true},
	{"arrow.contextual.preserve", "let f: (x: number) => \"ok\" = (x: number) => \"ok\";", "check", true, true, false, false},
	{"arrow.contextual.default", "let f: (x: number) => number = (x = 1) => x;", "check", true, true, false, false},
	{"arrow.block.union", "const f = (x: number) => { if (true) { return \"yes\"; } return \"no\"; };", "check", true, true, false, false},
	{"arrow.block.void", "const f = () => { return; };", "check", true, true, false, false},
	{"arrow.block.undefined", "const f = (x: number) => { if (true) { return 1; } return; };", "check", true, true, false, false},
	{"arrow.block.annotation", "const f = (x: number) => { return x; };", "check", true, true, false, false},
	{"function.contextual.block", "let f: (x: string, y?: number) => string = function (x, y) { return \"ok\"; };", "check", true, true, false, false},
	{"arrow.union.signature", "let f: ((x: number) => string) | ((x: number) => boolean) = x => \"ok\";", "check", true, true, false, false},
	{"arrow.union.mismatch", "let f: ((x: number) => string) | ((x: string) => string) = (x: any) => \"ok\";", "check", true, true, false, false},
	{"arrow.multiple.calls", "let f: { (x: number): string; (x: any): string } = (x: any) => \"ok\";", "check", true, true, false, false},
	{"arrow.return.contextual", "let f: () => \"yes\" = () => \"no\";", "check", true, true, true, false},
	{"arrow.deferred.mismatch", "let f = (): number => \"bad\";", "check", true, false, false, true},
	{"arrow.deferred.valid", "let f = (): number => 1;", "check", true, false, false, true},
	{"arrow.body.direct", "const f = (x: number) => x;", "body", false, false, false, false},
	{"arrow.return.context.direct", "let f: () => \"yes\" = () => \"no\";", "returnContext", false, false, false, false},
	{"arrow.explicit.contextual", "let g: (x: number) => number = x => x; const f = x => x;", "explicit", false, false, false, false},
	{"arrow.nested.return", "let f: () => (x: number) => number = () => x => x;", "check", true, true, false, false},
	{"worker.arrow.annotated", "const f = (x: number): number => x;", "mainline", false, false, false, false},
	{"worker.arrow.contextual", "let f: (x: number) => \"ok\" = x => \"ok\";", "mainline", false, false, false, false},
	{"worker.function.annotated", "const f = function (x: number): string { return \"ok\"; };", "mainline", false, false, false, false},
	{"worker.return.mismatch", "const f = (): number => \"bad\";", "mainline", false, false, false, true},
	{"worker.return.valid", "const f = (): number => 1;", "mainline", false, false, false, true},
	{"worker.callback.contextual", "let expected: (x: number) => string; const callback = x => \"ok\";", "mainlineContextual", false, false, false, false},
	{"worker.callback.function", "let expected: (x: number) => string; const callback = function (x) { return \"ok\"; };", "mainlineContextual", false, false, false, false},
	{"worker.callback.return.mismatch", "let expected: (x: number) => string; const callback = (x: number) => 1;", "mainlineContextual", false, false, false, false},
}

func initializeCheckArrowPrimitiveOracle(c *Checker) {
	c.stringLiteralTypes = make(map[string]*Type)
	c.numberLiteralTypes = make(map[jsnum.Number]*Type)
	c.bigintLiteralTypes = make(map[jsnum.PseudoBigInt]*Type)
	c.enumLiteralTypes = make(map[EnumLiteralKey]*Type)
	c.enumNaNLiteralTypes = make(map[*ast.Symbol]*Type)
	c.unionTypes = make(map[CacheHashKey]*Type)
	c.unionOfUnionTypes = make(map[UnionOfUnionKey]*Type)
	c.intersectionTypes = make(map[CacheHashKey]*Type)
	c.tupleTypes = make(map[CacheHashKey]*Type)
	c.indexedAccessTypes = make(map[CacheHashKey]*Type)
	c.subtypeReductionCache = make(map[CacheHashKey][]*Type)
	c.cachedTypes = make(map[CachedTypeKey]*Type)
	c.cachedSignatures = make(map[CachedSignatureKey]*Signature)
	c.flowNodeReachable = make(map[*ast.FlowNode]bool)
	c.flowNodePostSuper = make(map[*ast.FlowNode]bool)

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
	c.emptyObjectType = c.newAnonymousType(nil, nil, nil, nil, nil)
	c.emptyTypeLiteralType = c.newAnonymousType(c.newSymbol(ast.SymbolFlagsTypeLiteral, ast.InternalSymbolNameType), nil, nil, nil, nil)
	c.globalObjectType = c.emptyObjectType
	c.globalFunctionType = c.emptyObjectType
	c.globalCallableFunctionType = c.emptyObjectType
	c.globalNewableFunctionType = c.emptyObjectType
	c.globalStringType = c.emptyObjectType
	c.globalNumberType = c.emptyObjectType
	c.globalBooleanType = c.emptyObjectType
	c.subtypeRelation = &Relation{}
	c.strictSubtypeRelation = &Relation{}
	c.assignableRelation = &Relation{}
	c.comparableRelation = &Relation{}
	c.identityRelation = &Relation{}
}

func newCheckArrowOracleChecker() *Checker {
	options := &core.CompilerOptions{
		Target: core.ScriptTargetESNext,
		Module: core.ModuleKindESNext,
	}
	c := &Checker{
		strictNullChecks:          true,
		exactOptionalPropertyTypes: false,
		languageVersion:           core.ScriptTargetESNext,
		moduleKind:                core.ModuleKindESNext,
	}
	initializeCheckArrowPrimitiveOracle(c)
	c.compilerOptions = options
	c.program = &checkArrowOracleProgram{options: options}
	c.globals = ast.NewSymbolTable()
	c.argumentsSymbol = c.newSymbol(ast.SymbolFlagsProperty, "arguments")
	c.requireSymbol = c.newSymbol(ast.SymbolFlagsProperty, "require")
	c.unknownSymbol = c.newSymbol(ast.SymbolFlagsProperty, "unknown")
	c.valueSymbolLinks.Get(c.unknownSymbol).resolvedType = c.errorType
	c.resolveName = c.createNameResolver().Resolve
	c.compareSymbols = c.compareSymbolsWorker
	c.compareSymbolChains = c.compareSymbolChainsWorker
	return c
}

func parseAndBindCheckArrowOracleSource(source string) *ast.SourceFile {
	file := parser.ParseSourceFile(ast.SourceFileParseOptions{
		FileName: "/oracle/function.ts",
		PathKey:  "/oracle/function.ts",
	}, source, core.ScriptKindTS)
	binder.BindSourceFile(file)
	return file
}

func findCheckArrowOracleNodes(root *ast.Node, kinds ...ast.Kind) []*ast.Node {
	var result []*ast.Node
	var visit func(*ast.Node) bool
	visit = func(node *ast.Node) bool {
		for _, kind := range kinds {
			if node.Kind == kind {
				result = append(result, node)
				break
			}
		}
		return node.ForEachChild(visit)
	}
	root.ForEachChild(visit)
	return result
}

func normalizeCheckArrowSymbolName(name string) string {
	return strings.ReplaceAll(name, ast.InternalSymbolNamePrefix, "<internal>")
}

func checkArrowSignatureSummary(c *Checker, sig *Signature) string {
	if sig == nil {
		return "nil"
	}
	parameterCount := c.getParameterCount(sig)
	parameters := make([]string, parameterCount)
	for index := 0; index < parameterCount; index++ {
		parameters[index] = checkArrowTypeSummary(c, c.getTypeAtPosition(sig, index), 0)
	}
	compositeSummary := "0"
	if composite := sig.getComposite(); composite != nil {
		kind := "i"
		if composite.isUnion {
			kind = "u"
		}
		compositeSummary = fmt.Sprintf("%s%d", kind, len(composite.signatures))
	}
	return fmt.Sprintf(
		"flags=%d;pc=%d;min=%d;rest=%t;tp=%d;comp=%s;params=[%s];return=%s",
		uint32(sig.Flags()),
		parameterCount,
		c.getMinArgumentCount(sig),
		c.hasEffectiveRestParameter(sig),
		len(sig.TypeParameters()),
		compositeSummary,
		strings.Join(parameters, "|"),
		checkArrowTypeSummary(c, c.getReturnTypeOfSignature(sig), 0),
	)
}

func checkArrowTypeSummary(c *Checker, t *Type, depth int) string {
	if t == nil {
		return "nil"
	}
	if depth > 8 {
		panic("type summary recursion exceeded its bound")
	}
	body := "other"
	switch {
	case t.flags&TypeFlagsUnion != 0:
		parts := make([]string, 0, len(t.Types()))
		for _, constituent := range t.Types() {
			parts = append(parts, checkArrowTypeSummary(c, constituent, depth+1))
		}
		body = "union[" + strings.Join(parts, "|") + "]"
	case t.flags&TypeFlagsFreshable != 0:
		valueText := "unknown"
		switch value := t.AsLiteralType().Value().(type) {
		case string:
			valueText = "s:" + base64.StdEncoding.EncodeToString([]byte(value))
		case jsnum.Number:
			valueText = "n:" + strconv.FormatFloat(float64(value), 'g', -1, 64)
		case bool:
			if value {
				valueText = "b:true"
			} else {
				valueText = "b:false"
			}
		case jsnum.PseudoBigInt:
			valueText = "bi:" + value.String()
		default:
			panic(fmt.Sprintf("unsupported literal summary value %T", value))
		}
		body = fmt.Sprintf("lit=%s;fresh=%t", valueText, isFreshLiteralType(t))
	case t.flags&TypeFlagsIntrinsic != 0:
		body = "intr=" + t.AsIntrinsicType().IntrinsicName()
	case t.flags&TypeFlagsTypeParameter != 0:
		name := ""
		if t.Symbol() != nil {
			name = t.Symbol().Name()
		}
		body = "tp=" + normalizeCheckArrowSymbolName(name)
	case t.flags&TypeFlagsObject != 0:
		symbol := ""
		if t.Symbol() != nil {
			symbol = t.Symbol().Name()
		}
		reference := ""
		if t.objectFlags&ObjectFlagsReference != 0 {
			arguments := c.getTypeArguments(t)
			parts := make([]string, 0, len(arguments))
			for _, argument := range arguments {
				parts = append(parts, checkArrowTypeSummary(c, argument, depth+1))
			}
			reference = ";ta=[" + strings.Join(parts, "|") + "]"
		}
		signatures := c.getSignaturesOfType(t, SignatureKindCall)
		calls := make([]string, 0, len(signatures))
		for _, signature := range signatures {
			calls = append(calls, checkArrowSignatureSummary(c, signature))
		}
		body = "sym=" + normalizeCheckArrowSymbolName(symbol) + reference + ";calls=[" + strings.Join(calls, "|") + "]"
	}
	return fmt.Sprintf("T(f=%d,o=%d,b=%s)", uint32(t.flags), uint32(t.objectFlags), body)
}

func firstCheckArrowCallSignature(c *Checker, t *Type) *Signature {
	signatures := c.getSignaturesOfType(t, SignatureKindCall)
	if len(signatures) == 0 {
		panic("function-expression result has no call signature")
	}
	return signatures[0]
}

// RunTSCSCheckArrowOracle emits deterministic observations for comparison
// with the C# function-expression slice.
func RunTSCSCheckArrowOracle() []string {
	var lines []string
	currentFixture := ""
	defer func() {
		if recovered := recover(); recovered != nil {
			panic(fmt.Sprintf("fixture %s: %v", currentFixture, recovered))
		}
	}()
	for _, fixture := range checkArrowOracleFixtures {
		currentFixture = fixture.key
		emit := func(field string, value any) {
			lines = append(lines, fmt.Sprintf("%s.%s\t%v", fixture.key, field, value))
		}
		file := parseAndBindCheckArrowOracleSource(fixture.source)
		c := newCheckArrowOracleChecker()
		emitDiagnostics := func() {
			diagnostics := c.diagnostics.GetDiagnosticsForFile(file)
			emit("diagnostics.count", len(diagnostics))
			parts := make([]string, 0, len(diagnostics))
			for _, diagnostic := range diagnostics {
				parts = append(parts, fmt.Sprintf("%d@%d..%d", diagnostic.Code(), diagnostic.Loc().Pos(), diagnostic.Loc().End()))
			}
			emit("diagnostics.codes", strings.Join(parts, ","))
		}
		var node *ast.Node
		switch fixture.mode {
		case "explicit":
			matches := findCheckArrowOracleNodes(file.AsNode(), ast.KindArrowFunction)
			node = matches[len(matches)-1]
		default:
			matches := findCheckArrowOracleNodes(file.AsNode(), ast.KindArrowFunction, ast.KindFunctionExpression)
			node = matches[0]
		}

		emit("node.kind", int16(node.Kind))
		emit("node.pos", node.Pos())
		emit("node.end", node.End())

		switch fixture.mode {
		case "body":
			emit("returnBody", checkArrowTypeSummary(c, c.getReturnTypeFromBody(node, CheckModeNormal), 0))
			continue
		case "returnContext":
			body := node.Body()
			emit("returnContext", checkArrowTypeSummary(c, c.getContextualTypeForReturnExpression(body, ContextFlagsNone), 0))
			continue
		case "explicit":
			variables := findCheckArrowOracleNodes(file.AsNode(), ast.KindVariableDeclaration)
			contextualType := c.getTypeFromTypeNode(variables[0].Type())
			result := c.checkExpressionWithContextualType(node, contextualType, nil, CheckModeNormal)
			emit("result.type", checkArrowTypeSummary(c, result, 0))
			emit("result.signature", checkArrowSignatureSummary(c, firstCheckArrowCallSignature(c, result)))
			continue
		case "mainline":
			result := c.checkExpression(node)
			emit("result.type", checkArrowTypeSummary(c, result, 0))
			emit("result.signature", checkArrowSignatureSummary(c, firstCheckArrowCallSignature(c, result)))
			if fixture.runDeferred {
				c.checkFunctionExpressionOrObjectLiteralMethodDeferred(node)
				emitDiagnostics()
			}
			continue
		case "mainlineContextual":
			variables := findCheckArrowOracleNodes(file.AsNode(), ast.KindVariableDeclaration)
			contextualType := c.getTypeFromTypeNode(variables[0].Type())
			result := c.checkExpressionWithContextualType(node, contextualType, nil, CheckModeNormal)
			emit("result.type", checkArrowTypeSummary(c, result, 0))
			emit("result.signature", checkArrowSignatureSummary(c, firstCheckArrowCallSignature(c, result)))
			continue
		}

		emit("isContextSensitive", c.isContextSensitive(node))
		if fixture.inspectContextual {
			emit("contextual.signature", checkArrowSignatureSummary(c, c.getContextualSignature(node)))
		}
		result := c.checkFunctionExpressionOrObjectLiteralMethod(node, CheckModeNormal)
		emit("result.type", checkArrowTypeSummary(c, result, 0))
		emit("result.signature", checkArrowSignatureSummary(c, firstCheckArrowCallSignature(c, result)))
		if fixture.inspectBody {
			emit("returnBody", checkArrowTypeSummary(c, c.getReturnTypeFromBody(node, CheckModeNormal), 0))
		}
		if fixture.inspectReturnContext {
			body := node.Body()
			emit("returnContext", checkArrowTypeSummary(c, c.getContextualTypeForReturnExpression(body, ContextFlagsNone), 0))
		}
		if fixture.runDeferred {
			c.checkFunctionExpressionOrObjectLiteralMethodDeferred(node)
			emitDiagnostics()
		}
	}
	return lines
}
