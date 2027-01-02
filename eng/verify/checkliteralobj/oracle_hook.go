// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go,
// grammarchecks.go, relater.go, types.go, utilities.go, parser/parser.go, and
// binder/binder.go.
// Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: offline temporary-overlay oracle for the
// Checker/ObjectLiterals verifier. It parses and binds real source, invokes the
// locked checker's normal expression worker for object literals and its
// excess-property path, and emits a stable transcript shared with the C# verifier.

package checker

import (
	"encoding/base64"
	"encoding/hex"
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

// objectLiteralOracleProgram supplies only the Program services reached by the
// manual checker fixture initialization. The embedded interface preserves the
// complete upstream Program contract without replacing any checker algorithms.
type objectLiteralOracleProgram struct {
	Program
	file    *ast.SourceFile
	options *core.CompilerOptions
}

func (p objectLiteralOracleProgram) Options() *core.CompilerOptions {
	return p.options
}

func (p objectLiteralOracleProgram) SourceFiles() []*ast.SourceFile {
	return []*ast.SourceFile{p.file}
}

func (p objectLiteralOracleProgram) GetEmitModuleFormatOfFile(ast.HasFileName) core.ModuleKind {
	return core.ModuleKindESNext
}

func initializeObjectLiteralOracle(c *Checker, file *ast.SourceFile, strictNullChecks bool) {
	c.strictNullChecks = strictNullChecks
	c.exactOptionalPropertyTypes = false
	c.noImplicitAny = false
	c.useUnknownInCatchVariables = false
	c.languageVersion = core.ScriptTargetESNext
	c.compilerOptions = &core.CompilerOptions{}
	c.program = objectLiteralOracleProgram{file: file, options: c.compilerOptions}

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
	c.contextFreeTypes = make(map[*ast.Node]*Type)
	c.discriminatedContextualTypes = make(map[DiscriminatedContextualTypeKey]*Type)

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
	c.getGlobalBigIntType = func() *Type { return globalBigIntType }
	c.getGlobalESSymbolType = func() *Type { return globalESSymbolType }
	c.getGlobalPromiseType = func() *Type { return nil }
	c.getGlobalPromiseTypeChecked = func() *Type { return nil }
	c.getGlobalNonNullableTypeAliasOrNil = func() *ast.Symbol { return nil }

	c.globals = ast.NewSymbolTable()
	c.argumentsSymbol = c.newSymbol(ast.SymbolFlagsProperty, "arguments")
	c.requireSymbol = c.newSymbol(ast.SymbolFlagsProperty, "require")
	c.unknownSymbol = c.newSymbol(ast.SymbolFlagsProperty, "unknown")
	c.valueSymbolLinks.Get(c.unknownSymbol).resolvedType = c.errorType
	c.resolveName = c.createNameResolver().Resolve
	if file != nil && file.Locals != nil {
		for _, symbol := range file.Locals.All() {
			c.mergeGlobalSymbol(symbol)
		}
	}

	// Materialize upstream's three type-parameter constraint sentinels in the
	// same checker initialization phase as the C# verifier's matching sentinels,
	// keeping allocation ids and circular-default diagnostics aligned.
	c.noConstraintType = c.newAnonymousType(nil, nil, nil, nil, nil)
	c.circularConstraintType = c.newAnonymousType(nil, nil, nil, nil, nil)
	c.resolvingDefaultType = c.newAnonymousType(nil, nil, nil, nil, nil)
}

func parseObjectLiteralOracleSource(source string) *ast.SourceFile {
	fileName := tspath.RootedFilePathFromNormalized("/oracle/object-literals.ts")
	file := parser.ParseSourceFile(ast.SourceFileParseOptions{
		FileName: fileName,
		PathKey:  tspath.CaseSensitive.PathKey(fileName.AsPath()),
	}, source, core.ScriptKindTS)
	if diagnostics := file.Diagnostics(); len(diagnostics) != 0 {
		panic(fmt.Sprintf("object-literal oracle source has %d parse diagnostics", len(diagnostics)))
	}
	binder.BindSourceFile(file)
	return file
}

func findObjectLiteralOracleNode(root *ast.Node, index int) *ast.Node {
	var found *ast.Node
	seen := 0
	var visit func(*ast.Node) bool
	visit = func(node *ast.Node) bool {
		if node.Kind == ast.KindObjectLiteralExpression {
			if seen == index {
				found = node
				return true
			}
			seen++
		}
		return node.ForEachChild(visit)
	}
	root.ForEachChild(visit)
	if found == nil {
		panic(fmt.Sprintf("object literal index %d not found", index))
	}
	return found
}

func objectLiteralOracleType(t *Type) string {
	if t == nil {
		return "<nil>"
	}
	symbolNull := 1
	symbolName := ""
	var symbolFlags uint32
	if symbol := t.Symbol(); symbol != nil {
		symbolNull = 0
		symbolName = symbol.Name()
		symbolFlags = uint32(symbol.Flags())
	}
	return fmt.Sprintf(
		"kind=%d;flags=%d;objectFlags=%d;id=%d;symbolNull=%d;symbol=%s;symbolFlags=%d",
		uint8(t.kind),
		uint32(t.flags),
		uint32(t.objectFlags),
		uint32(t.id),
		symbolNull,
		hex.EncodeToString([]byte(symbolName)),
		symbolFlags,
	)
}

func objectLiteralOracleNames(symbols []*ast.Symbol) string {
	if symbols == nil {
		return "<null>"
	}
	names := make([]string, len(symbols))
	for index, symbol := range symbols {
		names[index] = hex.EncodeToString([]byte(symbol.Name()))
	}
	return strings.Join(names, ",")
}

func objectLiteralOracleBool(value bool) string {
	if value {
		return "true"
	}
	return "false"
}

func objectLiteralOracleDiagnostic(index string, d *ast.Diagnostic, parent *ast.Diagnostic) string {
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

func appendObjectLiteralOracleDiagnostics(lines *[]string, prefix string, diagnostics []*ast.Diagnostic) {
	for index, diagnostic := range diagnostics {
		indexText := fmt.Sprintf("%d", index)
		*lines = append(*lines, prefix+"."+indexText+"\t"+objectLiteralOracleDiagnostic(indexText, diagnostic, nil))
		for relatedIndex, related := range diagnostic.RelatedInformation() {
			*lines = append(*lines,
				prefix+".related."+indexText+"."+fmt.Sprintf("%d", relatedIndex)+"\t"+
					objectLiteralOracleDiagnostic(indexText+"."+fmt.Sprintf("%d", relatedIndex), related, diagnostic))
		}
	}
}

func runObjectLiteralOracleRelation(c *Checker, source *Type, relation string) (target *Type, hasExcess bool, assignable bool) {
	switch relation {
	case "excess", "match", "index", "empty":
		var members ast.SymbolTable
		if relation != "empty" {
			property := c.newSymbol(ast.SymbolFlagsProperty, "a")
			c.valueSymbolLinks.Get(property).resolvedType = c.numberType
			members = ast.SymbolTableOf("a", property)
		}
		var indexInfos []*IndexInfo
		if relation == "index" {
			indexInfos = []*IndexInfo{NewIndexInfo(c.stringType, c.anyType, false, nil)}
		}
		if relation == "empty" {
			target = c.emptyObjectType
		} else {
			target = c.newAnonymousType(nil, members, nil, nil, indexInfos)
		}
		r := &Relater{c: c, relation: c.assignableRelation}
		hasExcess = r.hasExcessProperties(source, target, false)
		assignable = c.isTypeAssignableTo(source, target)
		return
	case "regular":
		regular := c.getRegularTypeOfObjectLiteral(source)
		property := c.newSymbol(ast.SymbolFlagsProperty, "a")
		c.valueSymbolLinks.Get(property).resolvedType = c.numberType
		target = c.newAnonymousType(nil, ast.SymbolTableOf("a", property), nil, nil, nil)
		r := &Relater{c: c, relation: c.assignableRelation}
		hasExcess = r.hasExcessProperties(regular, target, false)
		assignable = c.isTypeAssignableTo(regular, target)
		return
	default:
		panic("unknown object literal oracle relation: " + relation)
	}
}

// RunTSCObjectLiteralFixtureOracle checks one real parsed and bound fixture.
func RunTSCObjectLiteralFixtureOracle(
	prefix string,
	source string,
	objectIndex int,
	strictNullChecks bool,
	relation string,
	deferred bool,
) []string {
	lines := make([]string, 0, 96)
	emit := func(key string, value any) {
		lines = append(lines, prefix+"."+key+"\t"+fmt.Sprintf("%v", value))
	}

	file := parseObjectLiteralOracleSource(source)
	c := &Checker{}
	initializeObjectLiteralOracle(c, file, strictNullChecks)
	node := findObjectLiteralOracleNode(file.AsNode(), objectIndex)
	result := c.checkExpression(node)
	if deferred {
		c.checkDeferredNodes(file)
		c.produceDeferredDiagnostics()
	}
	emit("type", objectLiteralOracleType(result))
	emit("typeCount", c.TypeCount)
	emit("emptyIdentity", objectLiteralOracleBool(c.emptyObjectType != nil))

	properties := c.getPropertiesOfType(result)
	emit("properties.names", objectLiteralOracleNames(properties))
	emit("properties.count", len(properties))
	for index, property := range properties {
		item := fmt.Sprintf("property.%d", index)
		emit(item+".name", hex.EncodeToString([]byte(property.Name())))
		emit(item+".flags", uint32(property.Flags()))
		emit(item+".checkFlags", uint32(property.CheckFlags()))
		propertyType := c.GetTypeOfSymbol(property)
		emit(item+".type", objectLiteralOracleType(propertyType))
		emit(item+".fresh", objectLiteralOracleBool(isFreshLiteralType(propertyType)))
		callSignatures := c.getSignaturesOfType(propertyType, SignatureKindCall)
		emit(item+".call.count", len(callSignatures))
		for callIndex, call := range callSignatures {
			callItem := fmt.Sprintf("%s.call.%d", item, callIndex)
			emit(callItem+".id", uint32(call.id))
			emit(callItem+".minArgs", call.minArgumentCount)
			emit(callItem+".typeParameterCount", len(call.TypeParameters()))
			emit(callItem+".thisParameter", objectLiteralOracleBool(call.ThisParameter() != nil))
			emit(callItem+".parameterCount", len(call.parameters))
			for parameterIndex, parameter := range call.parameters {
				emit(fmt.Sprintf("%s.parameter.%d.type", callItem, parameterIndex), objectLiteralOracleType(c.getTypeOfSymbol(parameter)))
			}
			emit(callItem+".return", objectLiteralOracleType(c.getReturnTypeOfSignature(call)))
		}
		declaration := property.ValueDeclaration()
		if declaration == nil {
			emit(item+".declaration", "<nil>")
			emit(item+".targetIdentity", objectLiteralOracleBool(false))
		} else {
			emit(item+".declaration", fmt.Sprintf("kind=%d;pos=%d;end=%d", uint8(declaration.Kind), declaration.Pos(), declaration.End()))
			emit(item+".targetIdentity", objectLiteralOracleBool(c.valueSymbolLinks.Get(property).target == c.getSymbolOfDeclaration(declaration)))
		}
		nameType := c.valueSymbolLinks.Get(property).getNameType()
		emit(item+".nameType", objectLiteralOracleType(nameType))
	}

	indexInfos := c.getIndexInfosOfType(result)
	if indexInfos == nil {
		emit("index.null", "true")
	} else {
		emit("index.null", "false")
		emit("index.count", len(indexInfos))
		for index, info := range indexInfos {
			item := fmt.Sprintf("index.%d", index)
			emit(item+".key", objectLiteralOracleType(info.keyType))
			emit(item+".value", objectLiteralOracleType(info.valueType))
			emit(item+".readonly", objectLiteralOracleBool(info.isReadonly))
			emit(item+".components", len(info.components))
		}
	}

	regular := c.getRegularTypeOfObjectLiteral(result)
	emit("regular.type", objectLiteralOracleType(regular))
	emit("regular.distinct", objectLiteralOracleBool(regular != result))
	emit("regular.repeatIdentity", objectLiteralOracleBool(regular == c.getRegularTypeOfObjectLiteral(result)))
	regularProperties := c.getPropertiesOfType(regular)
	emit("regular.properties.names", objectLiteralOracleNames(regularProperties))
	for index, property := range regularProperties {
		propertyType := c.GetTypeOfSymbol(property)
		emit(fmt.Sprintf("regular.property.%d.type", index), objectLiteralOracleType(propertyType))
		emit(fmt.Sprintf("regular.property.%d.fresh", index), objectLiteralOracleBool((propertyType.flags&TypeFlagsObject != 0) && propertyType.objectFlags&ObjectFlagsFreshLiteral != 0))
	}
	emit("typeCount.afterRegular", c.TypeCount)

	appendObjectLiteralOracleDiagnostics(&lines, prefix+".diagnostics", c.diagnostics.GetDiagnostics())
	if relation != "" {
		target, hasExcess, assignable := runObjectLiteralOracleRelation(c, result, relation)
		emit("relation.target", objectLiteralOracleType(target))
		emit("relation.hasExcess", objectLiteralOracleBool(hasExcess))
		emit("relation.assignable", objectLiteralOracleBool(assignable))
		emit("relation.typeCount", c.TypeCount)
	}

	return lines
}
