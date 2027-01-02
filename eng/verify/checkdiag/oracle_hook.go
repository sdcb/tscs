// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/checker/checker.go, internal/checker/relater.go,
// internal/checker/utilities.go, internal/checker/printer.go, and
// internal/checker/nodebuilderimpl.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: temporary checker-package overlay compiled only into
// a throwaway Go module. It parses/binds minimal programs and invokes upstream
// diagnostic construction, reporting, chain composition, and sorting directly.

package checker

import (
	"fmt"
	"strings"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/binder"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/diagnostics"
	"github.com/microsoft/TypeScript/tsc/internal/jsnum"
	"github.com/microsoft/TypeScript/tsc/internal/parser"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
)

type checkDiagFixture struct {
	key              string
	source           string
	strictNullChecks bool
}

type checkDiagOracleProgram struct {
	Program
	options *core.CompilerOptions
}

func (p *checkDiagOracleProgram) Options() *core.CompilerOptions {
	return p.options
}

func (p *checkDiagOracleProgram) GetEmitModuleFormatOfFile(ast.HasFileName) core.ModuleKind {
	return core.ModuleKindESNext
}

func (p *checkDiagOracleProgram) IsSourceFileDefaultLibrary(tspath.PathKey) bool {
	return false
}

var checkDiagFixtures = []checkDiagFixture{
	{"assign.stringToString", `let value: string = "ok";`, true},
	{"assign.stringToNumber", `let value: number = "text";`, true},
	{"assign.numberToString", `let value: string = 42;`, true},
	{"assign.booleanToString", `let value: string = true;`, true},
	{"assign.stringToBoolean", `let value: boolean = "yes";`, true},
	{"assign.literalMismatch", `let value: "yes" = "no";`, true},
	{"assign.literalToLiteralUnion", `let value: 1 | 2 = 3;`, true},
	{"assign.stringToLiteralUnion", `let value: 1 | 2 = "one";`, true},
	{"assign.numberToStringNull", `let value: string | null = 42;`, true},
	{"assign.nullToStringStrict", `let value: string = null;`, true},
	{"assign.nullToStringLoose", `let value: string = null;`, false},
	{"assign.booleanLiteralMismatch", `let value: true = false;`, true},
	{"assign.bigintFromNumber", `let value: bigint = 1;`, true},
	{"assign.bigintFromBigint", `let value: bigint = 1n;`, true},
	{"assign.stringLiteralUnionSuggestion", `let value: "yes" | "no" = "yess";`, true},
	{"assign.stringLiteralUnionNoSuggestion", `let value: "yes" | "no" = "completely-different";`, true},
	{"assign.parenthesizedLiteral", `let value: number = ("text");`, true},
	{"assign.numberLiteralToNumber", `let value: number = 42;`, true},
	{"assign.stringInNumberUnion", `let value: string | number = "x";`, true},
	{"assign.booleanInUnion", `let value: string | boolean = false;`, true},
	{"assign.nullInUnion", `let value: string | number | null = null;`, true},
	{"assign.intersectionMismatch", `let value: string & "a" = "b";`, true},
	{"assign.utf8Identifier", `let 值: number = "错";`, true},
	{"arrow.return.numberToString", `let f: () => string = () => 1;`, true},
	{"arrow.return.match", `let f: () => string = () => "ok";`, true},
	{"arrow.return.contextualParameter", `let f: (x: number) => string = x => 1;`, true},
	{"arrow.return.literal", `let f: () => "ok" = () => "no";`, true},
	{"arrow.return.objectProperty", `let f: () => { x: number } = () => ({ x: "bad" });`, true},
	{"arrow.return.nested", `let f: () => () => string = () => () => 1;`, true},
	{"arrow.return.union", `let f: () => "a" | "b" = () => "c";`, true},
	{"arrow.return.parenthesized", `let f: () => string = () => (1);`, true},
}

func initializeCheckDiagOracle(c *Checker, strictNullChecks bool) {
	c.strictNullChecks = strictNullChecks
	c.exactOptionalPropertyTypes = false
	c.noImplicitAny = false
	c.useUnknownInCatchVariables = false
	c.compilerOptions = &core.CompilerOptions{}
	c.program = &checkDiagOracleProgram{options: c.compilerOptions}
	c.languageVersion = core.ScriptTargetLatestStandard
	c.globals = ast.NewSymbolTable()
	c.argumentsSymbol = c.newSymbol(ast.SymbolFlagsProperty, "arguments")
	c.requireSymbol = c.newSymbol(ast.SymbolFlagsProperty, "require")
	c.unknownSymbol = c.newSymbol(ast.SymbolFlagsProperty, "unknown")
	c.cachedTypes = make(map[CachedTypeKey]*Type)
	c.cachedSignatures = make(map[CachedSignatureKey]*Signature)
	c.subtypeReductionCache = make(map[CacheHashKey][]*Type)
	c.tupleTypes = make(map[CacheHashKey]*Type)
	c.indexedAccessTypes = make(map[CacheHashKey]*Type)
	c.flowNodeReachable = make(map[*ast.FlowNode]bool)
	c.flowNodePostSuper = make(map[*ast.FlowNode]bool)
	c.compareSymbols = c.compareSymbolsWorker
	c.compareSymbolChains = c.compareSymbolChainsWorker
	c.narrowedTypes = make(map[NarrowedTypeKey]*Type)
	c.stringLiteralTypes = make(map[string]*Type)
	c.numberLiteralTypes = make(map[jsnum.Number]*Type)
	c.bigintLiteralTypes = make(map[jsnum.PseudoBigInt]*Type)
	c.enumLiteralTypes = make(map[EnumLiteralKey]*Type)
	c.enumNaNLiteralTypes = make(map[*ast.Symbol]*Type)
	c.unionTypes = make(map[CacheHashKey]*Type)
	c.intersectionTypes = make(map[CacheHashKey]*Type)
	c.unionOfUnionTypes = make(map[UnionOfUnionKey]*Type)

	c.anyType = c.newIntrinsicType(TypeFlagsAny, "any")
	c.autoType = c.newIntrinsicTypeEx(TypeFlagsAny, "any", ObjectFlagsNonInferrableType)
	c.wildcardType = c.newIntrinsicType(TypeFlagsAny, "any")
	c.blockedStringType = c.newIntrinsicType(TypeFlagsAny, "any")
	c.errorType = c.newIntrinsicType(TypeFlagsAny, "error")
	c.valueSymbolLinks.Get(c.unknownSymbol).resolvedType = c.errorType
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
	c.emptyObjectType = c.newAnonymousType(nil, nil, nil, nil, nil)
	c.emptyGenericType = c.newAnonymousType(nil, nil, nil, nil, nil)
	c.emptyTypeLiteralType = c.newAnonymousType(
		c.newSymbol(ast.SymbolFlagsTypeLiteral, ast.InternalSymbolNameType),
		nil, nil, nil, nil,
	)
	c.noConstraintType = c.newAnonymousType(nil, nil, nil, nil, nil)
	c.circularConstraintType = c.newAnonymousType(nil, nil, nil, nil, nil)
	c.resolvingDefaultType = c.newAnonymousType(nil, nil, nil, nil, nil)
	c.globalStringType = c.anyType
	c.globalNumberType = c.anyType
	c.globalBooleanType = c.anyType
	c.getGlobalESSymbolType = func() *Type { return c.anyType }
	c.getGlobalBigIntType = func() *Type { return c.anyType }
	c.getGlobalPromiseTypeChecked = func() *Type { return c.emptyGenericType }
	c.isPrimitiveOrObjectOrEmptyType = func(t *Type) bool {
		return t.flags&(TypeFlagsPrimitive|TypeFlagsNonPrimitive) != 0 || c.IsEmptyAnonymousObjectType(t)
	}
	c.couldContainTypeVariables = c.couldContainTypeVariablesWorker
	c.isStringIndexSignatureOnlyType = c.isStringIndexSignatureOnlyTypeWorker
	c.markNodeAssignments = c.markNodeAssignmentsWorker
	c.compareTypesAssignable = c.compareTypesAssignableWorker
	c.resolveName = c.createNameResolver().Resolve
	c.subtypeRelation = &Relation{}
	c.strictSubtypeRelation = &Relation{}
	c.assignableRelation = &Relation{}
	c.comparableRelation = &Relation{}
	c.identityRelation = &Relation{}
}

func newCheckDiagChecker(strictNullChecks bool) *Checker {
	c := &Checker{}
	initializeCheckDiagOracle(c, strictNullChecks)
	return c
}

func parseAndBindCheckDiagSource(source string) *ast.SourceFile {
	file := parser.ParseSourceFile(ast.SourceFileParseOptions{
		FileName: "/oracle/checkdiag.ts",
		PathKey:  "/oracle/checkdiag.ts",
	}, source, core.ScriptKindTS)
	binder.BindSourceFile(file)
	return file
}

func findCheckDiagVariables(file *ast.SourceFile) []*ast.Node {
	var declarations []*ast.Node
	var visit func(*ast.Node) bool
	visit = func(node *ast.Node) bool {
		if node.Kind == ast.KindVariableDeclaration {
			declarations = append(declarations, node)
		}
		return node.ForEachChild(visit)
	}
	file.AsNode().ForEachChild(visit)
	return declarations
}

type checkDiagPrepared struct {
	checker         *Checker
	file            *ast.SourceFile
	declaration     *ast.Node
	initializerType *Type
	declaredType    *Type
}

func prepareCheckDiagFixture(source string, strictNullChecks bool) checkDiagPrepared {
	c := newCheckDiagChecker(strictNullChecks)
	file := parseAndBindCheckDiagSource(source)
	declarations := findCheckDiagVariables(file)
	if len(declarations) == 0 {
		panic("fixture has no variable declaration")
	}
	declaration := declarations[0]
	initializer := declaration.Initializer()
	typeNode := declaration.Type()
	if initializer == nil || typeNode == nil {
		panic("fixture variable lacks initializer or type annotation")
	}
	return checkDiagPrepared{
		checker:         c,
		file:            file,
		declaration:     declaration,
		initializerType: c.checkExpression(initializer),
		declaredType:    c.getTypeFromTypeNode(typeNode),
	}
}

func escapeCheckDiagLine(value string) string {
	value = strings.ReplaceAll(value, `\`, `\\`)
	value = strings.ReplaceAll(value, "\r", `\r`)
	value = strings.ReplaceAll(value, "\n", `\n`)
	return strings.ReplaceAll(value, "\t", `\t`)
}

func emitCheckDiagString(lines *[]string, key string, value string) {
	*lines = append(*lines, key+"\t"+escapeCheckDiagLine(value))
}

func emitCheckDiagBool(lines *[]string, key string, value bool) {
	*lines = append(*lines, fmt.Sprintf("%s\t%v", key, value))
}

func emitCheckDiagInt(lines *[]string, key string, value int) {
	*lines = append(*lines, fmt.Sprintf("%s\t%d", key, value))
}

func emitCheckDiagStrings(lines *[]string, prefix string, values []string) {
	emitCheckDiagBool(lines, prefix+".nil", values == nil)
	if values == nil {
		return
	}
	emitCheckDiagInt(lines, prefix+".length", len(values))
	for index, value := range values {
		emitCheckDiagString(lines, fmt.Sprintf("%s.%d", prefix, index), value)
	}
}

func emitCheckDiagList(lines *[]string, prefix string, values []*ast.Diagnostic) {
	emitCheckDiagBool(lines, prefix+".nil", values == nil)
	if values == nil {
		return
	}
	emitCheckDiagInt(lines, prefix+".length", len(values))
	for index, diagnostic := range values {
		emitCheckDiagDiagnostic(lines, fmt.Sprintf("%s.%d", prefix, index), diagnostic)
	}
}

func emitCheckDiagDiagnostic(lines *[]string, prefix string, diagnostic *ast.Diagnostic) {
	emitCheckDiagBool(lines, prefix+".nil", diagnostic == nil)
	if diagnostic == nil {
		return
	}
	emitCheckDiagInt(lines, prefix+".code", int(diagnostic.Code()))
	emitCheckDiagInt(lines, prefix+".category", int(diagnostic.Category()))
	emitCheckDiagInt(lines, prefix+".pos", diagnostic.Pos())
	emitCheckDiagInt(lines, prefix+".end", diagnostic.End())
	emitCheckDiagInt(lines, prefix+".len", diagnostic.Len())
	emitCheckDiagString(lines, prefix+".key", string(diagnostic.MessageKey()))
	emitCheckDiagString(lines, prefix+".text", diagnostic.String())
	emitCheckDiagString(lines, prefix+".source", diagnostic.Source())
	emitCheckDiagString(lines, prefix+".messageText", diagnostic.MessageText())
	emitCheckDiagBool(lines, prefix+".file", diagnostic.File() != nil)
	emitCheckDiagBool(lines, prefix+".skippedOnNoEmit", diagnostic.SkippedOnNoEmit())
	emitCheckDiagBool(lines, prefix+".unnecessary", diagnostic.ReportsUnnecessary())
	emitCheckDiagBool(lines, prefix+".deprecated", diagnostic.ReportsDeprecated())
	emitCheckDiagStrings(lines, prefix+".args", diagnostic.MessageArgs())
	emitCheckDiagList(lines, prefix+".chain", diagnostic.MessageChain())
	emitCheckDiagList(lines, prefix+".related", diagnostic.RelatedInformation())
}

func buildCheckDiagFormattingOracle(lines *[]string) {
	c := newCheckDiagChecker(true)
	stringHello := c.getStringLiteralType("hello")
	numberOne := c.getNumberLiteralType(1)
	bigintOne := c.newLiteralType(TypeFlagsBigIntLiteral, jsnum.NewPseudoBigInt("1", false), nil)
	stringNumber := c.getUnionType([]*Type{c.stringType, c.numberType})
	entries := []struct {
		name string
		type_ *Type
	}{
		{"any", c.anyType},
		{"unknown", c.unknownType},
		{"string", c.stringType},
		{"number", c.numberType},
		{"bigint", c.bigintType},
		{"boolean", c.booleanType},
		{"symbol", c.esSymbolType},
		{"void", c.voidType},
		{"undefined", c.undefinedType},
		{"null", c.nullType},
		{"never", c.neverType},
		{"object", c.nonPrimitiveType},
		{"error", c.errorType},
		{"unresolved", c.unresolvedType},
		{"stringHello", stringHello},
		{"freshStringHello", c.getFreshTypeOfLiteralType(stringHello)},
		{"numberOne", numberOne},
		{"bigintOne", bigintOne},
		{"true", c.trueType},
		{"false", c.falseType},
		{"uniqueSymbol", c.newUniqueESSymbolType(nil, "sym")},
		{"unionStringNumber", stringNumber},
		{"unionStringNull", c.getUnionType([]*Type{c.stringType, c.nullType})},
		{"rawUnionUndefinedStringNullNumber", c.newUnionType(ObjectFlagsNone, []*Type{c.undefinedType, c.stringType, c.nullType, c.numberType})},
		{"rawIntersectionStringNumber", c.newIntersectionType(ObjectFlagsNone, []*Type{c.stringType, c.numberType})},
		{"rawIntersectionNumberWithUnion", c.newIntersectionType(ObjectFlagsNone, []*Type{c.numberType, stringNumber})},
	}
	baseFlags := TypeFormatFlagsAllowUniqueESSymbolType | TypeFormatFlagsUseAliasDefinedOutsideCurrentScope
	for _, entry := range entries {
		if strings.HasPrefix(entry.name, "rawIntersection") {
			emitCheckDiagString(
				lines,
				"format."+entry.name,
				c.TypeToStringEx(entry.type_, nil, baseFlags|TypeFormatFlagsNoTypeReduction, nil),
			)
		} else {
			emitCheckDiagString(lines, "format."+entry.name, c.TypeToString(entry.type_))
		}
	}
	emitCheckDiagString(
		lines,
		"format.singleQuote",
		c.TypeToStringEx(
			stringHello,
			nil,
			baseFlags|TypeFormatFlagsUseSingleQuotesForStringLiteralType,
			nil,
		),
	)
	c.serializationLevel = 2
	emitCheckDiagString(lines, "format.serializationGuard", c.TypeToString(c.stringType))
	c.serializationLevel = 0
}

func buildCheckDiagDirectOracle(lines *[]string) {
	const source = `let value: number = "text";`

	{
		prepared := prepareCheckDiagFixture(source, true)
		ok := prepared.checker.checkTypeAssignableTo(
			prepared.initializerType,
			prepared.declaredType,
			prepared.declaration,
			diagnostics.Argument_of_type_0_is_not_assignable_to_parameter_of_type_1,
		)
		emitCheckDiagBool(lines, "direct.argument.ok", ok)
		emitCheckDiagList(lines, "direct.argument.stored", prepared.checker.diagnostics.GetDiagnosticsForFile(prepared.file))
	}

	{
		prepared := prepareCheckDiagFixture(source, true)
		ok := prepared.checker.checkTypeComparableTo(
			prepared.checker.stringType,
			prepared.checker.numberType,
			prepared.declaration,
			nil,
		)
		emitCheckDiagBool(lines, "direct.comparable.ok", ok)
		emitCheckDiagList(
			lines,
			"direct.comparable.stored",
			prepared.checker.diagnostics.GetDiagnosticsForFile(ast.GetSourceFileOfNode(prepared.declaration)),
		)
	}

	{
		prepared := prepareCheckDiagFixture(source, true)
		var output []*ast.Diagnostic
		ok := prepared.checker.checkTypeAssignableToEx(
			prepared.initializerType,
			prepared.declaredType,
			prepared.declaration,
			nil,
			&output,
		)
		emitCheckDiagBool(lines, "direct.capture.ok", ok)
		emitCheckDiagList(lines, "direct.capture.output", output)
		emitCheckDiagList(lines, "direct.capture.stored", prepared.checker.diagnostics.GetDiagnosticsForFile(prepared.file))
	}

	{
		prepared := prepareCheckDiagFixture(source, true)
		_ = prepared.checker.checkTypeAssignableTo(prepared.initializerType, prepared.declaredType, prepared.declaration, nil)
		_ = prepared.checker.checkTypeAssignableTo(prepared.initializerType, prepared.declaredType, prepared.declaration, nil)
		emitCheckDiagList(lines, "direct.duplicate.stored", prepared.checker.diagnostics.GetDiagnosticsForFile(prepared.file))
	}

	{
		prepared := prepareCheckDiagFixture(source, true)
		_ = prepared.checker.errorAndMaybeSuggestAwait(prepared.declaration, true, diagnostics.Identifier_expected)
		emitCheckDiagList(lines, "direct.relatedAwait.stored", prepared.checker.diagnostics.GetDiagnosticsForFile(prepared.file))
	}

	for _, mode := range []struct {
		name   string
		strict bool
	}{{"strict", true}, {"loose", false}} {
		prepared := prepareCheckDiagFixture(`let value: number = 1;`, mode.strict)
		ok := prepared.checker.checkTypeAssignableTo(
			prepared.checker.undefinedType,
			prepared.checker.numberType,
			prepared.declaration,
			nil,
		)
		emitCheckDiagBool(lines, "direct.undefined."+mode.name+".ok", ok)
		emitCheckDiagList(
			lines,
			"direct.undefined."+mode.name+".stored",
			prepared.checker.diagnostics.GetDiagnosticsForFile(prepared.file),
		)
	}

	{
		prepared := prepareCheckDiagFixture(`let value: number = 1;`, true)
		ok := prepared.checker.checkTypeRelatedTo(
			prepared.checker.stringType,
			prepared.checker.numberType,
			prepared.checker.identityRelation,
			prepared.declaration,
		)
		emitCheckDiagBool(lines, "direct.identity.ok", ok)
		emitCheckDiagList(
			lines,
			"direct.identity.stored",
			prepared.checker.diagnostics.GetDiagnosticsForFile(prepared.file),
		)
	}
}

func buildCheckDiagSortingOracle(lines *[]string) {
	const source = "let first: number = \"a\";\n" +
		"let second: string = 1;\n" +
		"let third: \"x\" = \"y\";\n" +
		"let fourth: boolean = 2;\n" +
		"let fifth: number = \"e\";"
	c := newCheckDiagChecker(true)
	file := parseAndBindCheckDiagSource(source)
	declarations := findCheckDiagVariables(file)
	for _, index := range []int{3, 0, 4, 1, 2} {
		declaration := declarations[index]
		initializerType := c.checkExpression(declaration.Initializer())
		declaredType := c.getTypeFromTypeNode(declaration.Type())
		_ = c.checkTypeAssignableToAndOptionallyElaborate(
			initializerType,
			declaredType,
			declaration,
			declaration.Initializer(),
			nil,
			nil,
		)
	}
	_ = c.error(declarations[0], diagnostics.X_0_expected, "x")
	_ = c.error(declarations[0], diagnostics.Identifier_expected)
	emitCheckDiagList(lines, "sorting.stored", c.diagnostics.GetDiagnosticsForFile(file))
}

func buildCheckDiagGlobalOracle(lines *[]string) {
	c := &Checker{}
	callbackCalls := 0
	c.addDeferredDiagnostic(func() {
		callbackCalls++
		_ = c.addDiagnostic(ast.NewCompilerDiagnostic(
			diagnostics.Type_0_is_not_assignable_to_type_1,
			"string", "number",
		))
	})
	_ = c.addDiagnostic(ast.NewCompilerDiagnostic(diagnostics.X_0_expected, "x"))
	_ = c.addDiagnostic(ast.NewCompilerDiagnostic(diagnostics.Identifier_expected))

	emitCheckDiagList(lines, "global.first", c.GetGlobalDiagnostics())
	emitCheckDiagInt(lines, "global.first.calls", callbackCalls)
	emitCheckDiagList(lines, "global.second", c.GetGlobalDiagnostics())
	emitCheckDiagInt(lines, "global.second.calls", callbackCalls)

	c.addErrorOrSuggestion(false, ast.NewCompilerDiagnostic(diagnostics.Type_0_is_not_assignable_to_type_1, "a", "b"))
	emitCheckDiagList(lines, "global.suggestions", c.suggestionDiagnostics.GetGlobalDiagnostics())
	emitCheckDiagList(lines, "global.errorsAfterSuggestion", c.diagnostics.GetGlobalDiagnostics())
}

func buildCheckDiagSerializationOracle(lines *[]string) {
	const source = `let value: number = "text";`
	prepared := prepareCheckDiagFixture(source, true)
	c := prepared.checker
	c.serializationLevel = 2
	returned := c.error(prepared.declaration, diagnostics.Identifier_expected)
	c.errorOrSuggestion(false, prepared.declaration, diagnostics.X_0_expected, "s")
	emitCheckDiagBool(lines, "serialization.returned.nil", returned == nil)
	code := -1
	if returned != nil {
		code = int(returned.Code())
	}
	emitCheckDiagInt(lines, "serialization.returned.code", code)
	emitCheckDiagList(lines, "serialization.suppressed.stored", c.diagnostics.GetDiagnosticsForFile(prepared.file))
	emitCheckDiagList(lines, "serialization.suppressed.suggestions", c.suggestionDiagnostics.GetDiagnosticsForFile(prepared.file))
	c.serializationLevel = 0
	_ = c.error(prepared.declaration, diagnostics.Identifier_expected)
	emitCheckDiagList(lines, "serialization.restored.stored", c.diagnostics.GetDiagnosticsForFile(prepared.file))
}

func buildCheckDiagChainsOracle(lines *[]string) {
	const source = `let value: number = "text";`
	prepared := prepareCheckDiagFixture(source, true)
	c := prepared.checker
	declaration := prepared.declaration

	related := NewDiagnosticForNode(declaration, diagnostics.X_0_is_declared_here, "value")
	top := &ErrorChain{
		message: diagnostics.Call_signature_return_types_0_and_1_are_incompatible,
		args:    []any{"A", "B"},
		next: &ErrorChain{
			message: diagnostics.Property_0_is_missing_in_type_1_but_required_in_type_2,
			args:    []any{"p", "S", "T"},
			next: &ErrorChain{
				message: diagnostics.Type_0_is_not_assignable_to_type_1,
				args:    []any{"string", "number"},
			},
		},
	}
	emitCheckDiagDiagnostic(
		lines,
		"chain.elided",
		createDiagnosticChainFromErrorChain(top, declaration, []*ast.Diagnostic{related}),
	)
	emitCheckDiagDiagnostic(
		lines,
		"chain.allElided",
		createDiagnosticChainFromErrorChain(
			&ErrorChain{
				message: diagnostics.Call_signature_return_types_0_and_1_are_incompatible,
				args:    []any{"A", "B"},
			},
			declaration,
			nil,
		),
	)

	stacked := &Relater{c: c, relation: c.assignableRelation, errorNode: declaration}
	stacked.reportError(diagnostics.Type_0_is_not_assignable_to_type_1, "string", "number")
	stacked.reportRelationError(nil, c.stringType, c.numberType)
	emitCheckDiagDiagnostic(
		lines,
		"chain.stacked",
		createDiagnosticChainFromErrorChain(stacked.errorChain, stacked.errorNode, stacked.relatedInfo),
	)

	returnFusion := &Relater{c: c, relation: c.assignableRelation, errorNode: declaration}
	returnFusion.reportError(
		diagnostics.Call_signature_return_types_0_and_1_are_incompatible,
		"string", "number",
	)
	returnFusion.reportError(diagnostics.Identifier_expected)
	returnFusion.reportError(diagnostics.Types_of_property_0_are_incompatible, `"x"`)
	emitCheckDiagDiagnostic(
		lines,
		"chain.returnFusion",
		createDiagnosticChainFromErrorChain(returnFusion.errorChain, returnFusion.errorNode, returnFusion.relatedInfo),
	)

	propertyFusion := &Relater{c: c, relation: c.assignableRelation, errorNode: declaration}
	propertyFusion.reportError(diagnostics.Types_of_property_0_are_incompatible, `"y"`)
	propertyFusion.reportError(diagnostics.Identifier_expected)
	propertyFusion.reportError(diagnostics.Types_of_property_0_are_incompatible, `"x"`)
	emitCheckDiagDiagnostic(
		lines,
		"chain.propertyFusion",
		createDiagnosticChainFromErrorChain(propertyFusion.errorChain, propertyFusion.errorNode, propertyFusion.relatedInfo),
	)

	suppressed := &Relater{c: c, relation: c.assignableRelation, errorNode: declaration}
	suppressed.reportError(
		diagnostics.Property_0_is_missing_in_type_1_but_required_in_type_2,
		"p", "string", "number",
	)
	suppressed.reportRelationError(nil, c.stringType, c.numberType)
	emitCheckDiagDiagnostic(
		lines,
		"chain.suppressed",
		createDiagnosticChainFromErrorChain(suppressed.errorChain, suppressed.errorNode, suppressed.relatedInfo),
	)

	mismatch := &Relater{c: c, relation: c.assignableRelation, errorNode: declaration}
	mismatch.reportError(
		diagnostics.Property_0_is_missing_in_type_1_but_required_in_type_2,
		"p", "boolean", "number",
	)
	mismatch.reportRelationError(nil, c.stringType, c.numberType)
	emitCheckDiagDiagnostic(
		lines,
		"chain.suppressionMismatch",
		createDiagnosticChainFromErrorChain(mismatch.errorChain, mismatch.errorNode, mismatch.relatedInfo),
	)
}

// RunTSCSCheckDiagOracle emits deterministic observations for comparison with
// the TypeScriptCS Checker/Diagnostics slice.
func RunTSCSCheckDiagOracle() []string {
	var lines []string
	for _, fixture := range checkDiagFixtures {
		prepared := prepareCheckDiagFixture(fixture.source, fixture.strictNullChecks)
		ok := prepared.checker.checkTypeAssignableToAndOptionallyElaborate(
			prepared.initializerType,
			prepared.declaredType,
			prepared.declaration,
			prepared.declaration.Initializer(),
			nil,
			nil,
		)
		emitCheckDiagBool(&lines, fixture.key+".ok", ok)
		emitCheckDiagList(
			&lines,
			fixture.key+".stored",
			prepared.checker.diagnostics.GetDiagnosticsForFile(prepared.file),
		)
	}

	buildCheckDiagFormattingOracle(&lines)
	buildCheckDiagDirectOracle(&lines)
	buildCheckDiagSortingOracle(&lines)
	buildCheckDiagGlobalOracle(&lines)
	buildCheckDiagSerializationOracle(&lines)
	buildCheckDiagChainsOracle(&lines)
	buildCheckDiagBasicObjectPrimitiveOracle(&lines)
	return lines
}

// buildCheckDiagBasicObjectPrimitiveOracle emits Go TS2322 observations for
// initialized empty and basic-property anonymous objects assigned to primitives.
func buildCheckDiagBasicObjectPrimitiveOracle(lines *[]string) {
	prepared := prepareCheckDiagFixture(`let value: number = "text";`, true)
	objectType := prepared.checker.newAnonymousType(nil, nil, nil, nil, nil)
	ok := prepared.checker.checkTypeAssignableTo(
		objectType,
		prepared.checker.stringType,
		prepared.declaration,
		nil,
	)
	emitCheckDiagBool(lines, "objectPrimitive.ok", ok)
	emitCheckDiagList(
		lines,
		"objectPrimitive.stored",
		prepared.checker.diagnostics.GetDiagnosticsForFile(prepared.file),
	)

	exactOptional := prepareCheckDiagFixture(`let value: number = "text";`, true)
	exactOptional.checker.exactOptionalPropertyTypes = true
	exactOptionalObjectType := exactOptional.checker.newAnonymousType(nil, nil, nil, nil, nil)
	exactOptionalOK := exactOptional.checker.checkTypeAssignableTo(
		exactOptionalObjectType,
		exactOptional.checker.stringType,
		exactOptional.declaration,
		nil,
	)
	emitCheckDiagBool(lines, "objectPrimitive.exactOptional.ok", exactOptionalOK)
	emitCheckDiagList(
		lines,
		"objectPrimitive.exactOptional.stored",
		exactOptional.checker.diagnostics.GetDiagnosticsForFile(exactOptional.file),
	)

	propertyPrepared := prepareCheckDiagFixture(`let value: number = "text";`, true)
	alpha := newCheckDiagProperty(
		propertyPrepared.checker,
		"alpha",
		propertyPrepared.checker.stringType,
		ast.SymbolFlagsProperty,
		ast.CheckFlagsNone,
	)
	beta := newCheckDiagProperty(
		propertyPrepared.checker,
		"beta",
		propertyPrepared.checker.numberType,
		ast.SymbolFlagsProperty|ast.SymbolFlagsOptional,
		ast.CheckFlagsNone,
	)
	propertyObjectType := newCheckDiagAnonymousObject(
		propertyPrepared.checker,
		"DiagnosticObject",
		beta,
		alpha,
	)
	propertyOK := propertyPrepared.checker.checkTypeAssignableTo(
		propertyObjectType,
		propertyPrepared.checker.stringType,
		propertyPrepared.declaration,
		nil,
	)
	emitCheckDiagBool(lines, "objectPrimitive.properties.ok", propertyOK)
	emitCheckDiagList(
		lines,
		"objectPrimitive.properties.stored",
		propertyPrepared.checker.diagnostics.GetDiagnosticsForFile(propertyPrepared.file),
	)
}

func newCheckDiagAnonymousObject(c *Checker, name string, properties ...*ast.Symbol) *Type {
	symbol := c.newSymbol(ast.SymbolFlagsTypeLiteral, name)
	table := ast.NewSymbolTableWithCapacity(len(properties))
	for _, property := range properties {
		table.Set(property.Name(), property)
	}
	symbol.SetMembers(table, &c.symbolExtraArena)
	return c.newObjectType(ObjectFlagsAnonymous, symbol)
}

func newCheckDiagProperty(
	c *Checker,
	name string,
	t *Type,
	flags ast.SymbolFlags,
	checkFlags ast.CheckFlags,
) *ast.Symbol {
	symbol := c.newSymbolEx(flags, name, checkFlags)
	c.valueSymbolLinks.Get(symbol).resolvedType = t
	return symbol
}
