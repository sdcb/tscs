// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go,
// types.go, utilities.go, parser/parser.go, and binder/binder.go.
// Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: offline oracle hook compiled only into a temporary
// overlay of the pinned upstream checker package; it runs the real Go
// indexed-access and keyof paths on real parsed and bound source files.

package checker

import (
	"fmt"
	"strings"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/binder"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/jsnum"
	"github.com/microsoft/TypeScript/tsc/internal/parser"
)

type indexedOracleConfiguration struct {
	name                  string
	strictNullChecks      bool
	exactOptionalProperty bool
}

var indexedOracleConfigurations = []indexedOracleConfiguration{
	{"loose", false, false},
	{"strict", true, false},
	{"exact", true, true},
}

type indexedOracleFixture struct {
	key    string
	source string
	alias  string
	keyOf  bool
}

var indexedOracleFixtures = []indexedOracleFixture{
	{"literal.read", `type Box = { a: string; b?: number }; type X = Box["a"]; type Y = Box["b"];`, "X", false},
	{"literal.optional", `type Box = { a: string; b?: number }; type X = Box["a"]; type Y = Box["b"];`, "Y", false},
	{"literal.numberZero", `type Box = { 0: string; "1": number; a: boolean }; type X = Box[0]; type Y = Box["1"];`, "X", false},
	{"literal.numberString", `type Box = { 0: string; "1": number; a: boolean }; type X = Box[0]; type Y = Box["1"];`, "Y", false},
	{"literal.hyphenName", `type Box = { "a-b": string; plain: number }; type X = Box["a-b"]; type K = keyof Box;`, "X", false},
	{"literal.hyphenKeyOf", `type Box = { "a-b": string; plain: number }; type X = Box["a-b"]; type K = keyof Box;`, "K", true},
	{"literal.unionRead", `type Box = { a: string; b?: number; c: boolean }; type X = Box["a" | "c"]; type Y = Box["a" | "b"];`, "X", false},
	{"literal.unionOptional", `type Box = { a: string; b?: number; c: boolean }; type X = Box["a" | "c"]; type Y = Box["a" | "b"];`, "Y", false},
	{"error.missing", `type X = { a: string }["missing"];`, "X", false},
	{"error.badStringIndex", `type X = { a: string }[string];`, "X", false},
	{"error.badBooleanIndex", `type X = { a: string }[boolean];`, "X", false},
	{"special.anyIndex", `type Box = { a: string }; type X = Box[any];`, "X", false},
	{"special.neverIndex", `type Box = { a: string }; type X = Box[never];`, "X", false},
	{"signature.stringValue", `type Dict = { [key: string]: number }; type V = Dict["anything"]; type K = keyof Dict; type U = Dict[string];`, "V", false},
	{"signature.stringKeyOf", `type Dict = { [key: string]: number }; type V = Dict["anything"]; type K = keyof Dict; type U = Dict[string];`, "K", true},
	{"signature.stringBroadIndex", `type Dict = { [key: string]: number }; type V = Dict["anything"]; type K = keyof Dict; type U = Dict[string];`, "U", false},
	{"signature.numberValue", `type NumDict = { [index: number]: string }; type V = NumDict[0]; type W = NumDict[1]; type K = keyof NumDict;`, "V", false},
	{"signature.numberSecondValue", `type NumDict = { [index: number]: string }; type V = NumDict[0]; type W = NumDict[1]; type K = keyof NumDict;`, "W", false},
	{"signature.numberKeyOf", `type NumDict = { [index: number]: string }; type V = NumDict[0]; type W = NumDict[1]; type K = keyof NumDict;`, "K", true},
	{"signature.mixedKeyOf", `type Mixed = { a: boolean; [key: string]: string | number; [n: number]: boolean }; type K = keyof Mixed; type A = Mixed["a"]; type V = Mixed["other"]; type N = Mixed[1];`, "K", true},
	{"signature.mixedProperty", `type Mixed = { a: boolean; [key: string]: string | number; [n: number]: boolean }; type K = keyof Mixed; type A = Mixed["a"]; type V = Mixed["other"]; type N = Mixed[1];`, "A", false},
	{"signature.mixedStringValue", `type Mixed = { a: boolean; [key: string]: string | number; [n: number]: boolean }; type K = keyof Mixed; type A = Mixed["a"]; type V = Mixed["other"]; type N = Mixed[1];`, "V", false},
	{"signature.mixedNumberValue", `type Mixed = { a: boolean; [key: string]: string | number; [n: number]: boolean }; type K = keyof Mixed; type A = Mixed["a"]; type V = Mixed["other"]; type N = Mixed[1];`, "N", false},
	{"interface.read", `interface Shape { id: string; label?: string; readonly count: number; 7: boolean; } type X = Shape["id"]; type Y = Shape["label"]; type Z = Shape[7]; type K = keyof Shape;`, "X", false},
	{"interface.optional", `interface Shape { id: string; label?: string; readonly count: number; 7: boolean; } type X = Shape["id"]; type Y = Shape["label"]; type Z = Shape[7]; type K = keyof Shape;`, "Y", false},
	{"interface.numeric", `interface Shape { id: string; label?: string; readonly count: number; 7: boolean; } type X = Shape["id"]; type Y = Shape["label"]; type Z = Shape[7]; type K = keyof Shape;`, "Z", false},
	{"interface.keyOf", `interface Shape { id: string; label?: string; readonly count: number; 7: boolean; } type X = Shape["id"]; type Y = Shape["label"]; type Z = Shape[7]; type K = keyof Shape;`, "K", true},
	{"interface.indexValue", `interface Dictionary { [key: string]: string | number; } type V = Dictionary["x"]; type K = keyof Dictionary;`, "V", false},
	{"interface.indexKeyOf", `interface Dictionary { [key: string]: string | number; } type V = Dictionary["x"]; type K = keyof Dictionary;`, "K", true},
	{"keyof.empty", `type Box = {}; type K = keyof Box;`, "K", true},
	{"keyof.union", `interface A { left: string; shared: number } interface B { right: boolean; shared: number } type K = keyof (A | B); type X = (A | B)["shared"];`, "K", true},
	{"keyof.unionValue", `interface A { left: string; shared: number } interface B { right: boolean; shared: number } type K = keyof (A | B); type X = (A | B)["shared"];`, "X", false},
	{"generic.keyOf", `type K<T> = keyof T;`, "K", true},
	{"generic.indexed", `type X<T> = T["id"];`, "X", false},
	{"generic.indexParameter", `type X<A, K extends "a" | "b"> = A[K];`, "X", false},
	{"unicode.value", `type Box = { "中": string; "é": number }; type X = Box["中"]; type K = keyof Box;`, "X", false},
	{"unicode.keyOf", `type Box = { "中": string; "é": number }; type X = Box["中"]; type K = keyof Box;`, "K", true},
	{"keyof.any", `type A = keyof any; type N = keyof never;`, "A", true},
	{"keyof.never", `type A = keyof any; type N = keyof never;`, "N", true},
	{"keyof.unknown", `type U = keyof unknown;`, "U", true},
	{"alias.cache", `type Box = { a: string }; type K = keyof Box; type X = Box["a"];`, "K", true},
}

func initializeIndexedOraclePrimitiveTypes(c *Checker) {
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
	c.propertiesTypes = make(map[PropertiesTypesKey]*Type)
	c.cachedTypes = make(map[CachedTypeKey]*Type)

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
	c.emptyTypeLiteralType = c.newAnonymousType(
		c.newSymbol(ast.SymbolFlagsTypeLiteral, ast.InternalSymbolNameType),
		nil,
		nil,
		nil,
		nil,
	)
	c.stringOrNumberType = c.getUnionType([]*Type{c.stringType, c.numberType})
	c.stringNumberSymbolType = c.getUnionType([]*Type{c.stringType, c.numberType, c.esSymbolType})
	c.noConstraintType = c.newAnonymousType(nil, nil, nil, nil, nil)
	c.numberOrBigIntType = c.getUnionType([]*Type{c.numberType, c.bigintType})
	typeOfNames := []string{"bigint", "boolean", "function", "number", "object", "string", "symbol", "undefined"}
	typeOfTypes := make([]*Type, len(typeOfNames))
	for index, name := range typeOfNames {
		typeOfTypes[index] = c.getStringLiteralType(name)
	}
	c.typeofType = c.getUnionType(typeOfTypes)
	c.templateConstraintType = c.getUnionType([]*Type{
		c.stringType,
		c.numberType,
		c.booleanType,
		c.bigintType,
		c.nullType,
		c.undefinedType,
	})
}

func newIndexedOracleChecker(strictNullChecks bool, exactOptionalPropertyTypes bool) *Checker {
	c := &Checker{
		strictNullChecks:          strictNullChecks,
		exactOptionalPropertyTypes: exactOptionalPropertyTypes,
	}
	initializeIndexedOraclePrimitiveTypes(c)
	c.globalObjectType = c.newAnonymousType(nil, nil, nil, nil, nil)
	c.compilerOptions = &core.CompilerOptions{}
	c.globals = ast.NewSymbolTable()
	c.resolveName = c.createNameResolver().Resolve
	c.compareSymbols = c.compareSymbolsWorker
	c.compareSymbolChains = c.compareSymbolChainsWorker
	c.subtypeRelation = &Relation{}
	c.strictSubtypeRelation = &Relation{}
	c.assignableRelation = &Relation{}
	c.comparableRelation = &Relation{}
	c.identityRelation = &Relation{}
	c.enumRelation = make(map[EnumRelationKey]RelationComparisonResult)
	c.isPrimitiveOrObjectOrEmptyType = func(t *Type) bool {
		return t.flags&(TypeFlagsPrimitive|TypeFlagsNonPrimitive) != 0 || c.IsEmptyAnonymousObjectType(t)
	}
	c.couldContainTypeVariables = c.couldContainTypeVariablesWorker
	c.isStringIndexSignatureOnlyType = c.isStringIndexSignatureOnlyTypeWorker
	c.markNodeAssignments = c.markNodeAssignmentsWorker
	c.compareTypesAssignable = c.compareTypesAssignableWorker
	return c
}

func parseIndexedOracleSource(source string) *ast.SourceFile {
	return parser.ParseSourceFile(ast.SourceFileParseOptions{
		FileName: "/oracle/indexed.ts",
		PathKey:  "/oracle/indexed.ts",
	}, source, core.ScriptKindTS)
}

func parseAndBindIndexedOracleSource(source string) *ast.SourceFile {
	file := parseIndexedOracleSource(source)
	binder.BindSourceFile(file)
	return file
}

func seedIndexedOracleGlobals(c *Checker, file *ast.SourceFile) {
	if file.Locals == nil || ast.IsExternalOrCommonJSModule(file) {
		return
	}
	for _, symbol := range file.Locals.All() {
		if symbol.Flags()&ast.SymbolFlagsModule != 0 && ast.IsAmbientModuleSymbolName(symbol.Name()) {
			panic("ambient global module registration is outside this verifier")
		}
		c.mergeGlobalSymbol(symbol)
	}
}

func findIndexedOracleAliasType(file *ast.SourceFile, aliasName string) *ast.Node {
	for _, statement := range file.Statements.Nodes {
		if statement.Kind != ast.KindTypeAliasDeclaration {
			continue
		}
		declaration := statement.AsTypeAliasDeclaration()
		if declaration.Name().Text() == aliasName {
			return declaration.Type
		}
	}
	panic("alias not found: " + aliasName)
}

func findFirstIndexedOracleNode(root *ast.Node, kind ast.Kind) *ast.Node {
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
		panic("oracle node not found: " + kind.String())
	}
	return found
}

func normalizeIndexedOracleSymbolName(name string) string {
	return strings.ReplaceAll(name, ast.InternalSymbolNamePrefix, "<internal>")
}

func describeIndexedOracleType(t *Type, depth int) string {
	if depth == 0 {
		return "..."
	}
	switch t.kind {
	case typeKindIntrinsic:
		return "intrinsic:" + t.AsIntrinsicType().IntrinsicName()
	case typeKindLiteral:
		return "literal:" + t.AsLiteralType().String()
	case typeKindUnion, typeKindIntersection:
		parts := make([]string, len(t.Types()))
		for index, item := range t.Types() {
			parts[index] = describeIndexedOracleType(item, depth-1)
		}
		tag := "union"
		if t.kind == typeKindIntersection {
			tag = "intersection"
		}
		return fmt.Sprintf("%s:%d[%s]", tag, len(parts), strings.Join(parts, ","))
	case typeKindIndex:
		data := t.AsIndexType()
		return fmt.Sprintf("keyof:%d:%s", uint32(data.indexFlags), describeIndexedOracleType(data.target, depth-1))
	case typeKindIndexedAccess:
		data := t.AsIndexedAccessType()
		return fmt.Sprintf(
			"indexed:%d:%s[%s]",
			uint32(data.accessFlags),
			describeIndexedOracleType(data.ObjectType(), depth-1),
			describeIndexedOracleType(data.IndexType(), depth-1),
		)
	case typeKindTypeReference:
		data := t.AsTypeReference()
		parts := make([]string, len(data.resolvedTypeArguments))
		for index, argument := range data.resolvedTypeArguments {
			parts[index] = describeIndexedOracleType(argument, depth-1)
		}
		return fmt.Sprintf(
			"ref:%s:%d[%s]",
			normalizeIndexedOracleSymbolName(data.target.symbol.Name()),
			len(parts),
			strings.Join(parts, ","),
		)
	case typeKindTypeParameter:
		name := "<null>"
		if t.symbol != nil {
			name = normalizeIndexedOracleSymbolName(t.symbol.Name())
		}
		return "param:" + name
	case typeKindObject:
		name := "<null>"
		if t.symbol != nil {
			name = normalizeIndexedOracleSymbolName(t.symbol.Name())
		}
		return fmt.Sprintf("object:%s:%d", name, uint32(t.objectFlags))
	default:
		return fmt.Sprintf("kind%d:%d", uint8(t.kind), uint32(t.flags))
	}
}

func describeIndexedOracleAlias(alias *TypeAlias) string {
	if alias == nil {
		return "-"
	}
	name := "<null>"
	if alias.Symbol() != nil {
		name = normalizeIndexedOracleSymbolName(alias.Symbol().Name())
	}
	arguments := alias.TypeArguments()
	parts := make([]string, len(arguments))
	for index, argument := range arguments {
		parts[index] = describeIndexedOracleType(argument, 4)
	}
	return fmt.Sprintf("%s:%d[%s]", name, len(parts), strings.Join(parts, ","))
}

func emitIndexedOracleDiagnostics(
	emit func(string, any),
	prefix string,
	c *Checker,
	file *ast.SourceFile,
) {
	diagnostics := c.diagnostics.GetDiagnosticsForFile(file)
	emit(prefix+".diagnostics.length", len(diagnostics))
	for index, diagnostic := range diagnostics {
		itemPrefix := fmt.Sprintf("%s.diagnostics.%d", prefix, index)
		emit(itemPrefix+".code", diagnostic.Code())
		emit(itemPrefix+".pos", diagnostic.Pos())
		emit(itemPrefix+".end", diagnostic.End())
		emit(itemPrefix+".category", int(diagnostic.Category()))
	}
}

// RunTSCSIndexedOracle emits deterministic observations for comparison with
// the TypeScriptCS Checker/IndexedAccess slice.
func RunTSCSIndexedOracle() []string {
	var lines []string
	emit := func(key string, value any) {
		lines = append(lines, fmt.Sprintf("%s\t%v", key, value))
	}
	emitString := func(key string, value string) {
		lines = append(lines, key+"\t"+value)
	}
	emitType := func(prefix string, t *Type) {
		emit(prefix+".flags", uint32(t.flags))
		emit(prefix+".objectFlags", uint32(t.objectFlags))
		emit(prefix+".kind", uint8(t.kind))
		emitString(prefix+".shape", describeIndexedOracleType(t, 4))
		emitString(prefix+".alias", describeIndexedOracleAlias(t.Alias()))
	}

	for _, fixture := range indexedOracleFixtures {
		file := parseAndBindIndexedOracleSource(fixture.source)
		typeNode := findIndexedOracleAliasType(file, fixture.alias)
		emit(fixture.key+".parse.kind", int16(typeNode.Kind))
		emit(fixture.key+".parse.pos", typeNode.Pos())
		emit(fixture.key+".parse.end", typeNode.End())

		for _, configuration := range indexedOracleConfigurations {
			prefix := fixture.key + "." + configuration.name
			c := newIndexedOracleChecker(
				configuration.strictNullChecks,
				configuration.exactOptionalProperty,
			)
			seedIndexedOracleGlobals(c, file)
			baseCount := c.TypeCount
			emit(prefix+".count.base", baseCount)

			var first *Type
			if fixture.keyOf {
				first = c.getTypeFromTypeOperatorNode(typeNode)
			} else {
				first = c.getTypeFromIndexedAccessTypeNode(typeNode)
			}
			emit(prefix+".count.after", c.TypeCount)
			emitType(prefix+".type", first)
			emit(prefix+".propertiesCache", len(c.propertiesTypes))
			emit(prefix+".indexedCache", len(c.indexedAccessTypes))
			emitIndexedOracleDiagnostics(emit, prefix, c, file)

			var repeat *Type
			if fixture.keyOf {
				repeat = c.getTypeFromTypeOperatorNode(typeNode)
			} else {
				repeat = c.getTypeFromIndexedAccessTypeNode(typeNode)
			}
			emit(prefix+".repeat.identity", first == repeat)
			emit(prefix+".repeat.countDelta", c.TypeCount-baseCount)

			if first.kind == typeKindIndexedAccess {
				data := first.AsIndexedAccessType()
				before := c.TypeCount
				direct := c.getIndexedAccessTypeEx(
					data.ObjectType(),
					data.IndexType(),
					data.accessFlags,
					nil,
					first.Alias(),
				)
				emit(prefix+".direct.indexed.identity", first == direct)
				emit(prefix+".direct.indexed.countDelta", c.TypeCount-before)
				emit(prefix+".direct.indexedCache", len(c.indexedAccessTypes))
			} else if first.kind == typeKindIndex {
				data := first.AsIndexType()
				before := c.TypeCount
				direct := c.getIndexTypeEx(data.target, data.indexFlags)
				emit(prefix+".direct.keyof.identity", first == direct)
				emit(prefix+".direct.keyof.countDelta", c.TypeCount-before)
			}
		}
	}

	specialSource := `type Box = { a: string; b: "x"; [key: string]: string | number }; type Dict = { [key: string]: number }; type Target = { a: string; b?: number }; type First = { left: string }; type Second = { right: boolean }; type GenericAccess<A, K> = A[K]; declare const shape: { a: string; b?: number };`
	file := parseAndBindIndexedOracleSource(specialSource)
	c := newIndexedOracleChecker(true, false)
	seedIndexedOracleGlobals(c, file)
	emit("special.baseCount", c.TypeCount)

	box := c.getTypeFromTypeNode(findIndexedOracleAliasType(file, "Box"))
	dict := c.getTypeFromTypeNode(findIndexedOracleAliasType(file, "Dict"))
	target := c.getTypeFromTypeNode(findIndexedOracleAliasType(file, "Target"))
	aLiteral := c.getStringLiteralType("a")
	bLiteral := c.getStringLiteralType("b")
	xLiteral := c.getStringLiteralType("x")
	keys := c.getUnionType([]*Type{aLiteral, bLiteral})
	read := c.getIndexedAccessTypeEx(box, keys, AccessFlagsNone, nil, nil)
	if read != c.stringType {
		panic("special: union read did not reduce to string")
	}
	emitType("special.unionRead", read)

	write := c.getIndexedAccessTypeEx(box, keys, AccessFlagsWriting, nil, nil)
	if write != xLiteral {
		panic("special: writing union access did not reduce to the literal intersection")
	}
	emitType("special.unionWrite", write)
	emit("special.unionWrite.identityLiteral", write == xLiteral)

	other := c.getStringLiteralType("other")
	dictValue := c.getIndexedAccessTypeEx(dict, other, AccessFlagsNone, nil, nil)
	if dictValue != c.numberType {
		panic("special: string index signature did not yield number")
	}
	emitType("special.dictPlain", dictValue)

	c.compilerOptions.NoUncheckedIndexedAccess = core.TSTrue
	expression := c.getIndexedAccessTypeEx(dict, other, AccessFlagsExpressionPosition, nil, nil)
	expressionRepeat := c.getIndexedAccessTypeEx(dict, other, AccessFlagsExpressionPosition, nil, nil)
	includeUndefined := c.getIndexedAccessTypeEx(dict, other, AccessFlagsIncludeUndefined, nil, nil)
	if expression.flags&TypeFlagsUnion == 0 || expression != expressionRepeat || expression != includeUndefined {
		panic("special: unchecked indexed-access union invariants failed")
	}
	emitType("special.uncheckedExpression", expression)
	emit("special.uncheckedExpression.repeatIdentity", expression == expressionRepeat)
	emit("special.uncheckedExpression.includeIdentity", expression == includeUndefined)

	missingLiteral := c.getStringLiteralType("z")
	missing := c.getIndexedAccessTypeEx(target, missingLiteral, AccessFlagsNone, nil, nil)
	if missing != c.unknownType {
		panic("special: missing property without access node did not return unknown")
	}
	emitType("special.missingUnknown", missing)

	objectParameter := c.newTypeParameter(nil)
	objectParameter.AsTypeParameter().constraint = target
	deferredObjectConstraint := c.getIndexedAccessType(objectParameter, aLiteral)
	objectConstraint := c.getConstraintOfIndexedAccess(deferredObjectConstraint)
	objectConstraintRepeat := c.getConstraintOfIndexedAccess(deferredObjectConstraint)
	if objectConstraint != c.stringType || objectConstraint != objectConstraintRepeat {
		panic("special: object-constrained indexed-access invariant failed")
	}
	emitType("special.constraintObject", objectConstraint)
	emit("special.constraintObject.repeatIdentity", objectConstraint == objectConstraintRepeat)

	indexParameter := c.newTypeParameter(nil)
	indexParameter.AsTypeParameter().constraint = keys
	deferredIndexConstraint := c.getIndexedAccessType(target, indexParameter)
	indexConstraint := c.getConstraintOfIndexedAccess(deferredIndexConstraint)
	if indexConstraint == nil {
		panic("special: index-constrained indexed access returned no constraint")
	}
	emitType("special.constraintIndex", indexConstraint)

	unconstrained := c.newTypeParameter(nil)
	keyOf := c.getIndexType(unconstrained)
	keyOfRepeat := c.getIndexType(unconstrained)
	keyOfNoSignatures := c.getIndexTypeEx(unconstrained, IndexFlagsNoIndexSignatures)
	keyOfStrings := c.getIndexTypeEx(unconstrained, IndexFlagsStringsOnly)
	keyOfStringsRepeat := c.getIndexTypeEx(unconstrained, IndexFlagsStringsOnly)
	if keyOf != keyOfRepeat || keyOf != keyOfNoSignatures || keyOf == keyOfStrings || keyOfStrings != keyOfStringsRepeat {
		panic("special: generic keyof cache identity invariants failed")
	}
	emitType("special.genericKeyOf", keyOf)
	emitType("special.genericKeyOfStrings", keyOfStrings)
	emit("special.genericKeyOf.repeatIdentity", keyOf == keyOfRepeat)
	emit("special.genericKeyOf.noSignaturesIdentity", keyOf == keyOfNoSignatures)
	emit("special.genericKeyOf.stringsIdentity", keyOfStrings == keyOfStringsRepeat)
	emit("special.genericKeyOf.distinct", keyOf != keyOfStrings)

	deferredNoConstraint := c.getIndexedAccessType(unconstrained, aLiteral)
	emit("special.constraintNone", c.getConstraintOfIndexedAccess(deferredNoConstraint) == nil)
	firstType := c.getTypeFromTypeNode(findIndexedOracleAliasType(file, "First"))
	secondType := c.getTypeFromTypeNode(findIndexedOracleAliasType(file, "Second"))
	intersection := c.newIntersectionType(ObjectFlagsNone, []*Type{firstType, secondType})
	intersectionKeys := c.getIndexType(intersection)
	intersectionKeysRepeat := c.getIndexType(intersection)
	if intersectionKeys != intersectionKeysRepeat {
		panic("special: intersection keyof was not cached")
	}
	emitType("special.intersectionKeyOf", intersectionKeys)
	emit("special.intersectionKeyOf.repeatIdentity", intersectionKeys == intersectionKeysRepeat)

	genericAccessNode := findIndexedOracleAliasType(file, "GenericAccess")
	variable := findFirstIndexedOracleNode(file.AsNode(), ast.KindVariableDeclaration)
	plainTargetNode := variable.Type()
	if plainTargetNode == nil {
		panic("special variable has no type annotation")
	}
	plainTarget := c.getTypeFromTypeNode(plainTargetNode)
	manualValid := c.newIndexedAccessType(plainTarget, aLiteral, AccessFlagsNone)
	checkedValid := c.checkIndexedAccessIndexType(manualValid, genericAccessNode)
	if checkedValid != manualValid {
		panic("special: valid deferred index check did not return its input")
	}
	emitType("special.checkedValid", checkedValid)
	emit("special.checkedValid.identity", checkedValid == manualValid)

	manualInvalid := c.newIndexedAccessType(plainTarget, missingLiteral, AccessFlagsNone)
	checkedInvalid := c.checkIndexedAccessIndexType(manualInvalid, genericAccessNode)
	if checkedInvalid != c.errorType {
		panic("special: invalid deferred index check did not return error type")
	}
	emitType("special.checkedInvalid", checkedInvalid)
	emit("special.checkedInvalid.identity", checkedInvalid == c.errorType)
	emitIndexedOracleDiagnostics(emit, "special", c, file)
	emit("special.finalCount", c.TypeCount)
	emit("special.propertiesCache", len(c.propertiesTypes))
	emit("special.indexedCache", len(c.indexedAccessTypes))

	return lines
}
