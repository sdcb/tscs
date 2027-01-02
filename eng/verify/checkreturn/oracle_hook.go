// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go,
// .reference/TypeScript/tsc/internal/checker/flow.go, parser/binder APIs.
// Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: offline oracle hook compiled only into a temporary
// overlay of the pinned upstream checker package; it invokes the real Go return
// inference functions on parsed and bound source files supplied by the C# harness.

package checker

import (
	"encoding/base64"
	"encoding/json"
	"fmt"
	"strconv"
	"strings"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/binder"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/jsnum"
	"github.com/microsoft/TypeScript/tsc/internal/parser"
)

type checkReturnOracleFixture struct {
	Key              string `json:"key"`
	Source           string `json:"source"`
	TargetKind       int16  `json:"targetKind"`
	TargetName       string `json:"targetName"`
	Mode             string `json:"mode"`
	StrictNullChecks bool   `json:"strictNullChecks"`
}

type checkReturnOracleProgram struct {
	Program
	options *core.CompilerOptions
}

func (p *checkReturnOracleProgram) Options() *core.CompilerOptions {
	return p.options
}

func (p *checkReturnOracleProgram) GetEmitModuleFormatOfFile(ast.HasFileName) core.ModuleKind {
	return core.ModuleKindESNext
}

func initializeCheckReturnPrimitiveOracle(c *Checker) {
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

func newCheckReturnOracleChecker(strictNullChecks bool) *Checker {
	options := &core.CompilerOptions{
		Target:           core.ScriptTargetESNext,
		Module:           core.ModuleKindESNext,
		StrictNullChecks: core.BoolToTristate(strictNullChecks),
	}
	c := &Checker{
		strictNullChecks:           strictNullChecks,
		exactOptionalPropertyTypes: false,
		languageVersion:            core.ScriptTargetESNext,
		moduleKind:                 core.ModuleKindESNext,
	}
	initializeCheckReturnPrimitiveOracle(c)
	c.compilerOptions = options
	c.program = &checkReturnOracleProgram{options: options}
	c.globals = ast.NewSymbolTable()
	c.argumentsSymbol = c.newSymbol(ast.SymbolFlagsProperty, "arguments")
	c.requireSymbol = c.newSymbol(ast.SymbolFlagsProperty, "require")
	c.unknownSymbol = c.newSymbol(ast.SymbolFlagsProperty, "unknown")
	c.valueSymbolLinks.Get(c.unknownSymbol).resolvedType = c.errorType
	c.resolveName = c.createNameResolver().Resolve
	c.compareSymbols = c.compareSymbolsWorker
	c.compareSymbolChains = c.compareSymbolChainsWorker
	c.couldContainTypeVariables = c.couldContainTypeVariablesWorker
	c.markNodeAssignments = c.markNodeAssignmentsWorker
	c.getGlobalPromiseType = c.getGlobalTypeResolver("Promise", 1, false /*reportErrors*/)
	c.getGlobalPromiseTypeChecked = c.getGlobalTypeResolver("Promise", 1, true /*reportErrors*/)
	c.getGlobalPromiseLikeType = c.getGlobalTypeResolver("PromiseLike", 1, true /*reportErrors*/)
	c.isPrimitiveOrObjectOrEmptyType = func(t *Type) bool {
		return t.flags&(TypeFlagsPrimitive|TypeFlagsNonPrimitive) != 0 || c.IsEmptyAnonymousObjectType(t)
	}
	return c
}

func parseAndBindCheckReturnOracleSource(source string) *ast.SourceFile {
	file := parser.ParseSourceFile(ast.SourceFileParseOptions{
		FileName: "/oracle/return.ts",
		PathKey:  "/oracle/return.ts",
	}, source, core.ScriptKindTS)
	binder.BindSourceFile(file)
	return file
}

func findCheckReturnOracleNodes(root *ast.Node, kind ast.Kind) []*ast.Node {
	var result []*ast.Node
	var visit func(*ast.Node) bool
	visit = func(node *ast.Node) bool {
		if node.Kind == kind {
			result = append(result, node)
		}
		return node.ForEachChild(visit)
	}
	root.ForEachChild(visit)
	return result
}

func findCheckReturnOracleTarget(file *ast.SourceFile, fixture checkReturnOracleFixture) *ast.Node {
	matches := findCheckReturnOracleNodes(file.AsNode(), ast.Kind(fixture.TargetKind))
	for _, node := range matches {
		if fixture.TargetName == "" {
			return node
		}
		if name := node.Name(); name != nil && name.Text() == fixture.TargetName {
			return node
		}
	}
	panic(fmt.Sprintf("fixture %s did not contain target kind %d named %q", fixture.Key, fixture.TargetKind, fixture.TargetName))
}

func normalizeCheckReturnSymbolName(name string) string {
	return strings.ReplaceAll(name, ast.InternalSymbolNamePrefix, "<internal>")
}

func checkReturnSignatureSummary(c *Checker, sig *Signature) string {
	if sig == nil {
		return "nil"
	}
	parameterCount := c.getParameterCount(sig)
	parameters := make([]string, parameterCount)
	for index := 0; index < parameterCount; index++ {
		parameters[index] = checkReturnTypeSummary(c, c.getTypeAtPosition(sig, index), 0)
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
		checkReturnTypeSummary(c, c.getReturnTypeOfSignature(sig), 0),
	)
}

func checkReturnTypeSummary(c *Checker, t *Type, depth int) string {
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
			parts = append(parts, checkReturnTypeSummary(c, constituent, depth+1))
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
		body = "tp=" + normalizeCheckReturnSymbolName(name)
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
				parts = append(parts, checkReturnTypeSummary(c, argument, depth+1))
			}
			reference = ";ta=[" + strings.Join(parts, "|") + "]"
		}
		signatures := c.getSignaturesOfType(t, SignatureKindCall)
		calls := make([]string, 0, len(signatures))
		for _, signature := range signatures {
			calls = append(calls, checkReturnSignatureSummary(c, signature))
		}
		body = "sym=" + normalizeCheckReturnSymbolName(symbol) + reference + ";calls=[" + strings.Join(calls, "|") + "]"
	}
	return fmt.Sprintf("T(f=%d,o=%d,b=%s)", uint32(t.flags), uint32(t.objectFlags), body)
}

// RunTSCSCheckReturnOracle emits deterministic observations for comparison
// with the C# return-inference slice.
func RunTSCSCheckReturnOracle(fixturesJSON string) []string {
	var fixtures []checkReturnOracleFixture
	if err := json.Unmarshal([]byte(fixturesJSON), &fixtures); err != nil {
		panic(fmt.Sprintf("decode CheckReturnVerifier fixtures: %v", err))
	}
	var lines []string
	currentFixture := ""
	defer func() {
		if recovered := recover(); recovered != nil {
			panic(fmt.Sprintf("fixture %s: %v", currentFixture, recovered))
		}
	}()
	for _, fixture := range fixtures {
		currentFixture = fixture.Key
		emit := func(field string, value any) {
			lines = append(lines, fmt.Sprintf("%s.%s\t%v", fixture.Key, field, value))
		}
		file := parseAndBindCheckReturnOracleSource(fixture.Source)
		c := newCheckReturnOracleChecker(fixture.StrictNullChecks)
		if !ast.IsExternalOrCommonJSModule(file) && file.Locals != nil {
			for _, symbol := range file.Locals.All() {
				c.mergeGlobalSymbol(symbol)
			}
		}
		node := findCheckReturnOracleTarget(file, fixture)
		emit("node.kind", int16(node.Kind))
		emit("node.pos", node.Pos())
		emit("node.end", node.End())

		if fixture.Mode == "contextual" {
			variables := findCheckReturnOracleNodes(file.AsNode(), ast.KindVariableDeclaration)
			contextualType := c.getTypeFromTypeNode(variables[0].Type())
			result := c.checkExpressionWithContextualType(node, contextualType, nil, CheckModeNormal)
			emit("context.type", checkReturnTypeSummary(c, result, 0))
		}

		checkMode := CheckModeNormal
		if fixture.Mode == "skipGeneric" {
			checkMode = CheckModeSkipGenericFunctions
		}
		emit("returnBody", checkReturnTypeSummary(c, c.getReturnTypeFromBody(node, checkMode), 0))
	}
	return lines
}
