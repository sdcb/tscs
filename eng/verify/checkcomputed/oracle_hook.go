// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go,
// checker/types.go, checker/utilities.go, binder/binder.go, parser/parser.go,
// ast/ast.go, and ast/symbol.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: offline oracle hook compiled into a temporary
// overlay of the pinned Go checker package. It parses and binds real source,
// initializes a deterministic checker, resolves computed property symbols and
// index signatures through the production late-binding methods, and emits a
// transcript shared with the C# verifier. The upstream directory is never modified.

package checker

import (
	"encoding/base64"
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

func initializeComputedOracle(c *Checker, file *ast.SourceFile, strictNullChecks bool) {
	c.strictNullChecks = strictNullChecks
	c.exactOptionalPropertyTypes = false
	c.noImplicitAny = false
	c.useUnknownInCatchVariables = false
	c.languageVersion = core.ScriptTargetESNext
	c.compilerOptions = &core.CompilerOptions{}

	c.stringLiteralTypes = make(map[string]*Type)
	c.numberLiteralTypes = make(map[jsnum.Number]*Type)
	c.bigintLiteralTypes = make(map[jsnum.PseudoBigInt]*Type)
	c.enumLiteralTypes = make(map[EnumLiteralKey]*Type)
	c.enumNaNLiteralTypes = make(map[*ast.Symbol]*Type)
	c.unionTypes = make(map[CacheHashKey]*Type)
	c.unionOfUnionTypes = make(map[UnionOfUnionKey]*Type)
	c.intersectionTypes = make(map[CacheHashKey]*Type)
	c.subtypeReductionCache = make(map[CacheHashKey][]*Type)
	c.cachedTypes = make(map[CachedTypeKey]*Type)
	c.errorTypes = make(map[CacheHashKey]*Type)
	c.unresolvedSymbols = make(map[string]*ast.Symbol)
	c.assignmentReducedTypes = make(map[AssignmentReducedKey]*Type)
	c.flowLoopCache = make(map[FlowLoopKey]*Type)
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
	c.templateLiteralTypes = make(map[CacheHashKey]*Type)
	c.uniqueESSymbolTypes = make(map[*ast.Symbol]*Type)
	c.templateConstraintType = c.getUnionType([]*Type{
		c.stringType,
		c.numberType,
		c.booleanType,
		c.bigintType,
		c.nullType,
		c.undefinedType,
	})

	c.subtypeRelation = &Relation{}
	c.strictSubtypeRelation = &Relation{}
	c.assignableRelation = &Relation{}
	c.comparableRelation = &Relation{}
	c.identityRelation = &Relation{}
	c.enumRelation = make(map[EnumRelationKey]RelationComparisonResult)
	c.evaluate = evaluator.NewEvaluator(c.evaluateEntity, ast.OEKParentheses)
	c.initializeClosures()
	c.compareSymbols = c.compareSymbolsWorker
	c.compareTypesAssignable = c.compareTypesAssignableWorker

	c.patternForType = make(map[*Type]*ast.Node)
	c.stringNumberSymbolType = c.getUnionType([]*Type{c.stringType, c.numberType, c.esSymbolType})
	c.emptyObjectType = c.newAnonymousType(nil, nil, nil, nil, nil)
	c.globalObjectType = c.newAnonymousType(nil, nil, nil, nil, nil)
	c.globalFunctionType = c.newAnonymousType(nil, nil, nil, nil, nil)
	c.globalCallableFunctionType = c.newAnonymousType(nil, nil, nil, nil, nil)
	c.globalNewableFunctionType = c.newAnonymousType(nil, nil, nil, nil, nil)
	c.globalStringType = c.newAnonymousType(nil, nil, nil, nil, nil)
	c.globalNumberType = c.newAnonymousType(nil, nil, nil, nil, nil)
	globalBigIntType := c.newAnonymousType(nil, nil, nil, nil, nil)
	c.globalBooleanType = c.newAnonymousType(nil, nil, nil, nil, nil)
	globalESSymbolType := c.newAnonymousType(nil, nil, nil, nil, nil)
	c.circularConstraintType = c.newAnonymousType(nil, nil, nil, nil, nil)
	c.getGlobalBigIntType = func() *Type { return globalBigIntType }
	c.getGlobalESSymbolType = func() *Type { return globalESSymbolType }
	c.getGlobalPromiseType = func() *Type { return nil }
	c.getGlobalPromiseTypeChecked = func() *Type { return nil }
	c.getGlobalNonNullableTypeAliasOrNil = func() *ast.Symbol { return nil }
	c.getGlobalAwaitedSymbolOrNil = func() *ast.Symbol { return nil }
	c.getGlobalNaNSymbolOrNil = func() *ast.Symbol { return nil }
	c.getGlobalESSymbolConstructorSymbolOrNil = func() *ast.Symbol { return nil }
	c.getGlobalESSymbolConstructorTypeSymbolOrNil = func() *ast.Symbol { return nil }
	c.getGlobalPromiseConstructorSymbolOrNil = func() *ast.Symbol { return nil }
	c.getGlobalNoInferSymbolOrNil = func() *ast.Symbol { return nil }

	c.globals = ast.NewSymbolTable()
	c.argumentsSymbol = c.newSymbol(ast.SymbolFlagsProperty, "arguments")
	c.requireSymbol = c.newSymbol(ast.SymbolFlagsProperty, "require")
	c.unknownSymbol = c.newSymbol(ast.SymbolFlagsProperty, "unknown")
	c.valueSymbolLinks.Get(c.unknownSymbol).resolvedType = c.errorType
	c.resolveName = c.createNameResolver().Resolve
	c.resolveNameForSymbolSuggestion = c.createNameResolverForSuggestion().Resolve
	if file != nil && file.Locals != nil {
		for _, symbol := range file.Locals.All() {
			c.mergeGlobalSymbol(symbol)
		}
	}
}

func computedOracleNormalizeName(name string) string {
	if len(name) >= 2 && name[0] == 0xFE && name[1] == '@' {
		payload := name[2:]
		separator := strings.LastIndexByte(payload, '@')
		if separator > 0 && separator+1 < len(payload) {
			numeric := true
			for index := separator + 1; index < len(payload); index++ {
				if payload[index] < '0' || payload[index] > '9' {
					numeric = false
					break
				}
			}
			if numeric {
				payload = payload[:separator]
			}
		}
		return "<unique:" + payload + ">"
	}
	return name
}

func computedOracleHex(value string) string {
	return fmt.Sprintf("%x", []byte(value))
}

func computedOracleDescribeNode(node *ast.Node) string {
	if node == nil {
		return "<nil>"
	}
	return fmt.Sprintf("kind=%d;pos=%d;end=%d", int(node.Kind), node.Pos(), node.End())
}

func computedOracleDescribeType(c *Checker, t *Type) string {
	if t == nil {
		return "<nil>"
	}
	var builder strings.Builder
	fmt.Fprintf(&builder, "kind=%d;flags=%d;objectFlags=%d", uint8(t.kind), uint32(t.flags), uint32(t.objectFlags))
	if symbol := t.Symbol(); symbol == nil {
		builder.WriteString(";symbolNull=1")
	} else {
		builder.WriteString(";symbolNull=0;symbol=")
		builder.WriteString(computedOracleHex(computedOracleNormalizeName(symbol.Name())))
	}
	if t.flags&TypeFlagsUnion != 0 {
		unionTypes := t.Types()
		fmt.Fprintf(&builder, ";union=%d", len(unionTypes))
		for index, constituent := range unionTypes {
			fmt.Fprintf(&builder, ";u%d=%s", index, computedOracleDescribeType(c, constituent))
		}
	}
	if t.flags&TypeFlagsStringLiteral != 0 {
		if value, ok := t.AsLiteralType().value.(string); ok {
			builder.WriteString(";str=")
			builder.WriteString(computedOracleHex(value))
		}
	}
	if t.flags&TypeFlagsNumberLiteral != 0 {
		if value, ok := t.AsLiteralType().value.(jsnum.Number); ok {
			builder.WriteString(";num=")
			builder.WriteString(computedOracleHex(value.String()))
		}
	}
	if t.flags&TypeFlagsUniqueESSymbol != 0 {
		builder.WriteString(";unique=1")
	}
	return builder.String()
}

func computedOracleFormatDiagnostic(d *ast.Diagnostic, parent *ast.Diagnostic) string {
	file := 0
	if d.File() != nil {
		file = 1
	}
	args := ""
	if values := d.MessageArgs(); len(values) > 0 {
		args = strings.Join(values, "\x1f")
	}
	related := "-"
	if parent == nil {
		related = fmt.Sprintf("%d", len(d.RelatedInformation()))
	}
	return fmt.Sprintf(
		"file=%d;pos=%d;end=%d;code=%d;category=%d;key=%s;args=%s;related=%s",
		file,
		d.Pos(),
		d.End(),
		int64(d.Code()),
		int(d.Category()),
		base64.StdEncoding.EncodeToString([]byte(string(d.MessageKey()))),
		base64.StdEncoding.EncodeToString([]byte(args)),
		related,
	)
}

func computedOracleParseAndBind(source string) *ast.SourceFile {
	fileName := tspath.RootedFilePathFromNormalized("/oracle/computed.ts")
	file := parser.ParseSourceFile(ast.SourceFileParseOptions{
		FileName: fileName,
		PathKey:  tspath.CaseSensitive.PathKey(fileName.AsPath()),
	}, source, core.ScriptKindTS)
	if diagnostics := file.Diagnostics(); len(diagnostics) != 0 {
		panic(fmt.Sprintf("computed oracle source has %d parse diagnostics", len(diagnostics)))
	}
	binder.BindSourceFile(file)
	return file
}

func computedOracleFindContainer(file *ast.SourceFile, container string, target string, containerIndex int) *ast.Node {
	var found *ast.Node
	if containerIndex >= 0 {
		expectedKind := ast.KindInterfaceDeclaration
		switch container {
		case "class":
			expectedKind = ast.KindClassDeclaration
		case "classExpression":
			expectedKind = ast.KindClassExpression
		case "typeLiteral":
			expectedKind = ast.KindTypeLiteral
		case "interface":
			expectedKind = ast.KindInterfaceDeclaration
		default:
			panic("unknown indexed container kind: " + container)
		}
		seen := 0
		var visit func(*ast.Node) bool
		visit = func(node *ast.Node) bool {
			if node.Kind == expectedKind {
				if seen == containerIndex {
					found = node
					return true
				}
				seen++
			}
			return node.ForEachChild(visit)
		}
		file.AsNode().ForEachChild(visit)
		if found == nil {
			panic(fmt.Sprintf("container %s index %d not found", container, containerIndex))
		}
		return found
	}
	if container == "typeLiteral" {
		var visit func(*ast.Node) bool
		visit = func(node *ast.Node) bool {
			if node.Kind == ast.KindTypeLiteral {
				found = node
				return true
			}
			return node.ForEachChild(visit)
		}
		file.AsNode().ForEachChild(visit)
		if found == nil {
			panic("TypeLiteral container was not found")
		}
		return found
	}
	expectedKind := ast.KindInterfaceDeclaration
	if container == "class" {
		expectedKind = ast.KindClassDeclaration
	}
	var visit func(*ast.Node) bool
	visit = func(node *ast.Node) bool {
		if node.Kind == expectedKind && node.Name() != nil && node.Name().Text() == target {
			found = node
			return true
		}
		return node.ForEachChild(visit)
	}
	file.AsNode().ForEachChild(visit)
	if found == nil {
		panic("container not found: " + container + " " + target)
	}
	return found
}

func computedOracleFindObjectLiteral(file *ast.SourceFile, wantedIndex int) *ast.Node {
	var found *ast.Node
	seen := 0
	var visit func(*ast.Node) bool
	visit = func(node *ast.Node) bool {
		if node.Kind == ast.KindObjectLiteralExpression {
			if seen == wantedIndex {
				found = node
				return true
			}
			seen++
		}
		return node.ForEachChild(visit)
	}
	file.AsNode().ForEachChild(visit)
	if found == nil {
		panic(fmt.Sprintf("object literal index %d not found", wantedIndex))
	}
	return found
}

func computedOracleMemberNodes(containerNode *ast.Node) []*ast.Node {
	switch containerNode.Kind {
	case ast.KindInterfaceDeclaration, ast.KindClassDeclaration, ast.KindClassExpression, ast.KindTypeLiteral:
		return containerNode.Members()
	case ast.KindObjectLiteralExpression:
		return containerNode.Properties()
	}
	return nil
}

func computedOracleEmitMembers(c *Checker, lines *[]string, prefix string, members ast.SymbolTable, includeTypes bool) {
	emit := func(key string, value any) {
		*lines = append(*lines, prefix+"."+key+"\t"+fmt.Sprintf("%v", value))
	}
	if members == nil {
		emit("null", true)
		return
	}
	emit("null", false)
	emit("count", members.Len())
	index := 0
	for key, symbol := range members.All() {
		item := fmt.Sprintf("%d", index)
		emit(item+".key", computedOracleHex(computedOracleNormalizeName(key)))
		if symbol == nil {
			emit(item+".null", true)
			index++
			continue
		}
		emit(item+".null", false)
		emit(item+".name", computedOracleHex(computedOracleNormalizeName(symbol.Name())))
		emit(item+".flags", uint32(symbol.Flags()))
		emit(item+".checkFlags", uint32(symbol.CheckFlags()))
		emit(item+".declarations", len(symbol.Declarations()))
		emit(item+".valueDeclaration", computedOracleDescribeNode(symbol.ValueDeclaration()))
		if parent := symbol.Parent(); parent == nil {
			emit(item+".parent", "<nil>")
		} else {
			emit(item+".parent", computedOracleHex(computedOracleNormalizeName(parent.Name())))
		}
		emit(item+".nameType", computedOracleDescribeType(c, c.valueSymbolLinks.Get(symbol).getNameType()))
		flags := symbol.Flags()
		canDecodeValueType := flags&ast.SymbolFlagsAccessor == 0 &&
			flags&ast.SymbolFlagsPrototype == 0 &&
			flags&(ast.SymbolFlagsProperty|ast.SymbolFlagsVariable) != 0
		if includeTypes && canDecodeValueType {
			emit(item+".type", computedOracleDescribeType(c, c.GetTypeOfSymbol(symbol)))
		} else {
			emit(item+".type", "<skipped>")
		}
		index++
	}
}

func computedOracleEmitComputedDeclarations(c *Checker, lines *[]string, prefix string, members []*ast.Node, containerSymbol *ast.Symbol) {
	emit := func(key string, value any) {
		*lines = append(*lines, prefix+"."+key+"\t"+fmt.Sprintf("%v", value))
	}
	index := 0
	for _, member := range members {
		name := member.Name()
		if name == nil || name.Kind != ast.KindComputedPropertyName {
			continue
		}
		item := fmt.Sprintf("%d", index)
		rawSymbol := member.Symbol()
		var lateSymbol *ast.Symbol
		if rawSymbol != nil {
			lateSymbol = c.getLateBoundSymbol(rawSymbol)
		}
		emit(item+".memberKind", int(member.Kind))
		if rawSymbol == nil {
			emit(item+".rawName", "<nil>")
		} else {
			emit(item+".rawName", computedOracleHex(computedOracleNormalizeName(rawSymbol.Name())))
		}
		if lateSymbol == nil {
			emit(item+".lateName", "<nil>")
			emit(item+".flags", uint32(0))
			emit(item+".checkFlags", uint32(0))
			emit(item+".sameAsRaw", false)
			emit(item+".parentMatches", false)
		} else {
			emit(item+".lateName", computedOracleHex(computedOracleNormalizeName(lateSymbol.Name())))
			emit(item+".flags", uint32(lateSymbol.Flags()))
			emit(item+".checkFlags", uint32(lateSymbol.CheckFlags()))
			emit(item+".sameAsRaw", lateSymbol == rawSymbol)
			emit(item+".parentMatches", lateSymbol.Parent() == containerSymbol)
		}
		emit(item+".hasLateBindableName", c.hasLateBindableName(member))
		emit(item+".hasLateBindableIndexSignature", c.hasLateBindableIndexSignature(member))
		emit(item+".computedType", computedOracleDescribeType(c, c.checkComputedPropertyName(name)))
		if lateSymbol == nil {
			emit(item+".declarations", 0)
			emit(item+".valueDeclaration", "<nil>")
			emit(item+".nameType", "<nil>")
		} else {
			emit(item+".declarations", len(lateSymbol.Declarations()))
			emit(item+".valueDeclaration", computedOracleDescribeNode(lateSymbol.ValueDeclaration()))
			emit(item+".nameType", computedOracleDescribeType(c, c.valueSymbolLinks.Get(lateSymbol).getNameType()))
		}
		index++
	}
	emit("count", index)
}

func computedOracleEmitEarlyLateBinding(c *Checker, lines *[]string, prefix string, members []*ast.Node, containerSymbol *ast.Symbol) {
	emit := func(key string, value any) {
		*lines = append(*lines, prefix+"."+key+"\t"+fmt.Sprintf("%v", value))
	}
	index := 0
	for _, member := range members {
		name := member.Name()
		if name == nil || name.Kind != ast.KindComputedPropertyName {
			continue
		}
		item := fmt.Sprintf("%d", index)
		rawSymbol := member.Symbol()
		var lateSymbol *ast.Symbol
		if rawSymbol != nil {
			lateSymbol = c.getLateBoundSymbol(rawSymbol)
		}
		if lateSymbol == nil {
			emit(item+".lateName", "<nil>")
			emit(item+".flags", uint32(0))
			emit(item+".checkFlags", uint32(0))
			emit(item+".sameAsRaw", false)
			emit(item+".parentMatches", false)
			emit(item+".declarations", 0)
			emit(item+".nameType", "<nil>")
		} else {
			emit(item+".lateName", computedOracleHex(computedOracleNormalizeName(lateSymbol.Name())))
			emit(item+".flags", uint32(lateSymbol.Flags()))
			emit(item+".checkFlags", uint32(lateSymbol.CheckFlags()))
			emit(item+".sameAsRaw", lateSymbol == rawSymbol)
			emit(item+".parentMatches", lateSymbol.Parent() == containerSymbol)
			emit(item+".declarations", len(lateSymbol.Declarations()))
			emit(item+".nameType", computedOracleDescribeType(c, c.valueSymbolLinks.Get(lateSymbol).getNameType()))
		}
		index++
	}
	emit("count", index)
}

func computedOracleEmitIndexInfos(c *Checker, lines *[]string, prefix string, indexInfos []*IndexInfo) {
	emit := func(key string, value any) {
		*lines = append(*lines, prefix+"."+key+"\t"+fmt.Sprintf("%v", value))
	}
	if indexInfos == nil {
		emit("null", true)
		return
	}
	emit("null", false)
	emit("count", len(indexInfos))
	for index, info := range indexInfos {
		item := fmt.Sprintf("%d", index)
		emit(item+".key", computedOracleDescribeType(c, info.keyType))
		emit(item+".value", computedOracleDescribeType(c, info.valueType))
		emit(item+".readonly", info.isReadonly)
		emit(item+".components", len(info.components))
		emit(item+".declaration", computedOracleDescribeNode(info.declaration))
	}
}

func computedOracleDescribeNames(symbols []*ast.Symbol) string {
	if symbols == nil {
		return "<null>"
	}
	names := make([]string, len(symbols))
	for index, symbol := range symbols {
		names[index] = computedOracleHex(computedOracleNormalizeName(symbol.Name()))
	}
	return strings.Join(names, ",")
}

// RunTSCSCheckComputedOracle emits deterministic observations for one computed
// property fixture through the production Go checker implementation.
func RunTSCSCheckComputedOracle(
	prefix string,
	source string,
	container string,
	target string,
	objectIndex int,
	strict bool,
	includeTypes bool,
	includeExports bool,
	containerIndex int,
) []string {
	lines := make([]string, 0, 128)
	emit := func(key string, value any) {
		lines = append(lines, prefix+"."+key+"\t"+fmt.Sprintf("%v", value))
	}
	file := computedOracleParseAndBind(source)
	c := &Checker{}
	initializeComputedOracle(c, file, strict)
	if container == "object" {
		node := computedOracleFindObjectLiteral(file, objectIndex)
		result := c.checkExpression(node)
		emit("type", computedOracleDescribeType(c, result))
		properties := c.getPropertiesOfType(result)
		emit("properties.names", computedOracleDescribeNames(properties))
		emit("properties.count", len(properties))
		for index, property := range properties {
			item := fmt.Sprintf("property.%d", index)
			emit(item+".name", computedOracleHex(computedOracleNormalizeName(property.Name())))
			emit(item+".flags", uint32(property.Flags()))
			emit(item+".checkFlags", uint32(property.CheckFlags()))
			emit(item+".nameType", computedOracleDescribeType(c, c.valueSymbolLinks.Get(property).getNameType()))
			emit(item+".type", computedOracleDescribeType(c, c.GetTypeOfSymbol(property)))
			emit(item+".declaration", computedOracleDescribeNode(property.ValueDeclaration()))
		}
		computedOracleEmitIndexInfos(c, &lines, prefix+".index", c.getIndexInfosOfType(result))
	} else {
		containerNode := computedOracleFindContainer(file, container, target, containerIndex)
		containerSymbol := containerNode.Symbol()
		if containerSymbol == nil {
			panic("container has no bound symbol")
		}
		memberNodes := computedOracleMemberNodes(containerNode)
		computedOracleEmitEarlyLateBinding(c, &lines, prefix+".early", memberNodes, containerSymbol)
		computedOracleEmitMembers(c, &lines, prefix+".members", c.getMembersOfSymbol(containerSymbol), includeTypes)
		computedOracleEmitIndexInfos(c, &lines, prefix+".index", c.getIndexInfosOfSymbol(containerSymbol))
		computedOracleEmitComputedDeclarations(c, &lines, prefix+".computed", memberNodes, containerSymbol)
		if includeExports {
			computedOracleEmitMembers(c, &lines, prefix+".exports", c.getExportsOfSymbol(containerSymbol), includeTypes)
		}
	}

	diagnostics := c.diagnostics.GetDiagnostics()
	emit("diagnostics.count", len(diagnostics))
	for index, diagnostic := range diagnostics {
		emit(fmt.Sprintf("diagnostics.%d", index), computedOracleFormatDiagnostic(diagnostic, nil))
	}
	return lines
}
