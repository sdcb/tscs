// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go,
// types.go, parser/parser.go, binder/binder.go, and binder/nameresolver.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: offline oracle hook compiled only into a temporary
// overlay of the pinned upstream checker package; it invokes real Go generic
// default, constraint, filling, and reference routines on parsed/bound inputs.

package checker

import (
	"fmt"
	"os"
	"path/filepath"
	"strings"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/binder"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/jsnum"
	"github.com/microsoft/TypeScript/tsc/internal/parser"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
)

type typeArgsOracleFixture struct {
	id                 string
	source             string
	scriptKind         string
	strictNullChecks   bool
	noImplicitAny      bool
	directFill         bool
	names              []string
}

func typeArgsOracleFixtures(upstreamInternal string) []typeArgsOracleFixture {
	iterablePath := filepath.Join(upstreamInternal, "bundled", "libs", "lib.es2015.iterable.d.ts")
	data, err := os.ReadFile(iterablePath)
	if err != nil {
		panic(err)
	}
	corpus := strings.ReplaceAll(string(data), "\r\n", "\n")
	corpus += "\nlet corpusIterable: Iterable<number>;\n" +
		"let corpusIterablePartial: Iterable<number, string>;\n" +
		"let corpusIterableFull: Iterable<number, string, boolean>;\n" +
		"let corpusIteratorResult: IteratorResult<number>;\n" +
		"let corpusIteratorResultExplicit: IteratorResult<number, string>;\n"

	return []typeArgsOracleFixture{
		{"alias.basic", `type Box<T = string> = T; let a: Box; let b: Box<number>; let c: Box;`, "TS", true, false, false, []string{"a", "b", "c"}},
		{"alias.literal", `type Lit<T = "x"> = T; let a: Lit; let b: Lit<number>;`, "TS", true, false, false, []string{"a", "b"}},
		{"alias.chain", `type Chain<T = string, U = T> = U; let a: Chain; let b: Chain<number>; let c: Chain<boolean, number>;`, "TS", true, false, false, []string{"a", "b", "c"}},
		{"alias.nestedDefault", `type Id<X> = X; type Box<T = string, U = Id<T>> = U; let a: Box; let b: Box<number>;`, "TS", true, false, false, []string{"a", "b"}},
		{"alias.forward", `type Forward<T = U, U = string> = T; let a: Forward;`, "TS", true, false, false, []string{"a"}},
		{"alias.circular", `type Loop<T = Loop> = T; let a: Loop;`, "TS", true, false, false, []string{"a"}},
		{"alias.jsDefaults", `type J<T = unknown> = T; type O<T = {}> = T; type S<T = string> = T; let a: J; let b: O; let c: S;`, "JS", true, false, false, []string{"a", "b", "c"}},
		{"interface.basic", `interface Box<T = string> { value: T; } let a: Box; let b: Box<number>; let c: Box;`, "TS", true, false, false, []string{"a", "b", "c"}},
		{"interface.partial", `type Id<X> = X; interface Pair<T, U = T> { first: T; second: U; } interface Wrap<T = string, U = Id<T>> { item: U; } let a: Pair<number>; let b: Pair<string, boolean>; let c: Pair<string, boolean>; let d: Wrap; let e: Wrap<number>;`, "TS", true, false, false, []string{"a", "b", "c", "d", "e"}},
		{"interface.jsImplicit", `interface Box<T = unknown> { value: T; } interface EmptyBox<T = {}> { value: T; } let a: Box; let b: Box<string>; let c: EmptyBox;`, "JS", true, false, false, []string{"a", "b", "c"}},
		{"interface.jsNoImplicitAny", `interface Box<T = unknown> { value: T; } interface EmptyBox<T = {}> { value: T; } let a: Box; let b: Box<string>; let c: EmptyBox;`, "JS", true, true, false, []string{"a", "b", "c"}},
		{"fill.chain", `type Multi<T = string, U = T, V = number, W = boolean> = W; let probe: Multi;`, "TS", true, false, true, []string{"probe"}},
		{"fill.jsCoercion", `type Multi<T = unknown, U = T, V = number> = V; let probe: Multi;`, "TS", true, false, true, []string{"probe"}},
		{"constraints", `interface TwoBounds<T extends string, U extends T = T> {} interface AnyBound<T extends any> {} let probe: TwoBounds<string, string>; let anyProbe: AnyBound<string>;`, "TS", true, false, false, []string{"probe", "anyProbe"}},
		{"constraints.reverseChain", `interface Chain<U extends T, T extends string> {} let probe: Chain<string, string>;`, "TS", true, false, false, []string{"probe"}},
		{"constraints.circular", `interface Cycle<T extends U, U extends T> {} let probe: Cycle<string, string>;`, "TS", true, false, false, []string{"probe"}},
		{"reference.lookup", `type Id<T = string> = T; interface Box<U = number> {} let a: Id; let b: Box; let c: string;`, "TS", true, false, false, []string{"a", "b", "c"}},
		{"corpus.libIterable", corpus, "TS", true, false, false, []string{"corpusIterable", "corpusIterablePartial", "corpusIterableFull", "corpusIteratorResult", "corpusIteratorResultExplicit"}},
	}
}

func initializeTypeArgsPrimitiveOracle(c *Checker) {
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
	c.emptyObjectType = c.newAnonymousType(nil, nil, nil, nil, nil)
	c.emptyTypeLiteralType = c.newAnonymousType(c.newSymbol(ast.SymbolFlagsTypeLiteral, ast.InternalSymbolNameType), nil, nil, nil, nil)
	c.noConstraintType = c.newAnonymousType(nil, nil, nil, nil, nil)
	c.circularConstraintType = c.newAnonymousType(nil, nil, nil, nil, nil)
	c.resolvingDefaultType = c.newAnonymousType(nil, nil, nil, nil, nil)
}

func newTypeArgsOracleChecker(fixture typeArgsOracleFixture, file *ast.SourceFile) *Checker {
	c := &Checker{
		strictNullChecks:          fixture.strictNullChecks,
		exactOptionalPropertyTypes: false,
		noImplicitAny:             fixture.noImplicitAny,
	}
	initializeTypeArgsPrimitiveOracle(c)
	c.compilerOptions = &core.CompilerOptions{}
	c.globals = ast.NewSymbolTable()
	c.assignableRelation = &Relation{}
	c.comparableRelation = &Relation{}
	c.identityRelation = &Relation{}
	c.errorTypes = make(map[CacheHashKey]*Type)
	c.unresolvedSymbols = make(map[string]*ast.Symbol)
	c.isPrimitiveOrObjectOrEmptyType = func(t *Type) bool {
		return t.flags&(TypeFlagsPrimitive|TypeFlagsNonPrimitive) != 0 || c.IsEmptyAnonymousObjectType(t)
	}
	c.couldContainTypeVariables = c.couldContainTypeVariablesWorker
	c.isStringIndexSignatureOnlyType = c.isStringIndexSignatureOnlyTypeWorker
	c.markNodeAssignments = c.markNodeAssignmentsWorker
	c.compareTypesAssignable = c.compareTypesAssignableWorker
	c.resolveName = c.createNameResolver().Resolve
	c.compareSymbols = c.compareSymbolsWorker
	c.compareSymbolChains = c.compareSymbolChainsWorker
	if !ast.IsExternalOrCommonJSModule(file) && file.Locals != nil {
		for _, symbol := range file.Locals.All() {
			c.mergeGlobalSymbol(symbol)
		}
	}
	return c
}

func parseAndBindTypeArgsOracleFixture(fixture typeArgsOracleFixture) *ast.SourceFile {
	extension := ".ts"
	kind := core.ScriptKindTS
	if fixture.scriptKind == "JS" {
		extension = ".js"
		kind = core.ScriptKindJS
	}
	path := "/oracle/" + fixture.id + extension
	file := parser.ParseSourceFile(ast.SourceFileParseOptions{
		FileName: tspath.RootedFilePath(path),
		PathKey:  tspath.PathKey(path),
	}, fixture.source, kind)
	binder.BindSourceFile(file)
	return file
}

func findTypeArgsOracleVariable(root *ast.Node, name string) *ast.Node {
	var found *ast.Node
	var visit func(*ast.Node) bool
	visit = func(node *ast.Node) bool {
		if node.Kind == ast.KindVariableDeclaration && node.Name() != nil && node.Name().Kind == ast.KindIdentifier && node.Name().Text() == name {
			found = node
			return true
		}
		return node.ForEachChild(visit)
	}
	root.ForEachChild(visit)
	if found == nil {
		panic("variable declaration not found: " + name)
	}
	return found
}

func typeArgsBool(value bool) string {
	if value {
		return "true"
	}
	return "false"
}

func typeArgsSymbolName(symbol *ast.Symbol) string {
	if symbol == nil {
		return "<none>"
	}
	return strings.ReplaceAll(symbol.Name(), ast.InternalSymbolNamePrefix, "<internal>")
}

func escapeTypeArgsValue(value string) string {
	replacer := strings.NewReplacer(
		"\\", "\\\\",
		"\t", "\\t",
		"\n", "\\n",
		"\r", "\\r",
		",", "\\,",
		"[", "\\[",
		"]", "\\]",
	)
	return replacer.Replace(value)
}

func joinTypeArgs(c *Checker, types []*Type, depth int) string {
	if len(types) == 0 {
		return ""
	}
	parts := make([]string, len(types))
	for index, typ := range types {
		parts[index] = describeTypeArgsType(c, typ, depth)
	}
	return strings.Join(parts, ",")
}

func describeTypeArgsTypes(c *Checker, types []*Type) string {
	if len(types) == 0 {
		return "[]"
	}
	return "[" + joinTypeArgs(c, types, 0) + "]"
}

func describeTypeArgsType(c *Checker, t *Type, depth int) string {
	if t == nil {
		return "<nil>"
	}
	flags := uint32(t.flags)
	if depth >= 6 {
		return fmt.Sprintf("D%d:%d", uint8(t.kind), flags)
	}
	switch t.kind {
	case typeKindIntrinsic:
		return fmt.Sprintf("I(%s;%d)", t.AsIntrinsicType().IntrinsicName(), flags)
	case typeKindLiteral:
		return fmt.Sprintf("L(%s;%d)", escapeTypeArgsValue(t.AsLiteralType().String()), flags)
	case typeKindTypeParameter:
		return fmt.Sprintf("TP(%s;%d)", typeArgsSymbolName(t.symbol), flags)
	case typeKindTypeReference:
		reference := t.AsTypeReference()
		var targetSymbol *ast.Symbol
		if reference.target != nil {
			targetSymbol = reference.target.symbol
		}
		return fmt.Sprintf("R(%d)<%s>[%s]", flags, typeArgsSymbolName(targetSymbol), joinTypeArgs(c, c.getTypeArguments(t), depth+1))
	case typeKindUnion, typeKindIntersection:
		prefix := "U"
		if t.flags&TypeFlagsIntersection != 0 {
			prefix = "X"
		}
		return fmt.Sprintf("%s(%d)[%s]", prefix, flags, joinTypeArgs(c, t.Types(), depth+1))
	default:
		return fmt.Sprintf("K(%d;%d)", uint8(t.kind), flags)
	}
}

func buildTypeArgsOracleArguments(count int, c *Checker) []*Type {
	pool := []*Type{c.stringType, c.numberType, c.booleanType}
	result := make([]*Type, count)
	for index := range result {
		result[index] = pool[index%len(pool)]
	}
	return result
}

func emitTypeArgsFill(emit func(string, any), c *Checker, key string, typeArguments []*Type, typeParameters []*Type, min int, isJavaScriptImplicitAny bool) {
	result := c.fillMissingTypeArguments(typeArguments, typeParameters, min, isJavaScriptImplicitAny)
	emit(key+".length", len(result))
	emit(key+".types", describeTypeArgsTypes(c, result))
	same := typeArguments != nil && len(result) > 0 && len(typeArguments) > 0 && &result[0] == &typeArguments[0]
	emit(key+".same", typeArgsBool(same))
}

// RunTSCSCheckTypeArgsOracle emits deterministic observations for comparison
// with the C# default/omitted generic type-argument implementation.
func RunTSCSCheckTypeArgsOracle(upstreamInternal string) []string {
	lines := make([]string, 0, 640)
	emit := func(key string, value any) {
		lines = append(lines, fmt.Sprintf("%s\t%v", key, value))
	}

	for _, fixture := range typeArgsOracleFixtures(upstreamInternal) {
		file := parseAndBindTypeArgsOracleFixture(fixture)
		c := newTypeArgsOracleChecker(fixture, file)
		resolvedNames := make([]string, 0, len(fixture.names))
		resolvedTypes := make([]*Type, 0, len(fixture.names))
		var firstTypeParameters []*Type

		for _, name := range fixture.names {
			declaration := findTypeArgsOracleVariable(file.AsNode(), name)
			typeNode := declaration.Type()
			resolvedType := c.getTypeFromTypeNode(typeNode)
			prefix := fixture.id + "." + name
			emit(prefix+".type", describeTypeArgsType(c, resolvedType, 0))
			if resolvedType.objectFlags&ObjectFlagsReference != 0 {
				emit(prefix+".resolvedArgs", describeTypeArgsTypes(c, c.getTypeArguments(resolvedType)))
			}

			typeParameters := c.getTypeParametersForTypeReferenceOrImport(typeNode)
			if len(typeParameters) != 0 {
				if firstTypeParameters == nil {
					firstTypeParameters = typeParameters
				}
				emit(prefix+".min", c.getMinTypeArgumentCount(typeParameters))
				for index, parameter := range typeParameters {
					parameterPrefix := fmt.Sprintf("%s.param.%d", prefix, index)
					emit(parameterPrefix+".name", typeArgsSymbolName(parameter.symbol))
					emit(parameterPrefix+".hasDefault", typeArgsBool(c.hasTypeParameterDefault(parameter)))
					emit(parameterPrefix+".default", describeTypeArgsType(c, c.getDefaultFromTypeParameter(parameter), 0))
					emit(parameterPrefix+".defaultOrUnknown", describeTypeArgsType(c, c.getDefaultOrUnknownFromTypeParameter(parameter), 0))
					emit(parameterPrefix+".constraint", describeTypeArgsType(c, c.getConstraintOfTypeParameter(parameter), 0))
				}
				emit(prefix+".effective", describeTypeArgsTypes(c, c.getEffectiveTypeArguments(typeNode, typeParameters)))
				for index := range typeParameters {
					emit(fmt.Sprintf("%s.at.%d", prefix, index), describeTypeArgsType(c, c.getEffectiveTypeArgumentAtIndex(typeNode, typeParameters, index), 0))
				}
			} else {
				emit(prefix+".params", "none")
			}

			for index, previousName := range resolvedNames {
				emit(prefix+".identity."+previousName, typeArgsBool(resolvedType == resolvedTypes[index]))
			}
			resolvedNames = append(resolvedNames, name)
			resolvedTypes = append(resolvedTypes, resolvedType)
		}

		if fixture.directFill {
			if len(firstTypeParameters) == 0 {
				panic("direct fill fixture has no type parameters: " + fixture.id)
			}
			min := c.getMinTypeArgumentCount(firstTypeParameters)
			one := []*Type{c.numberType}
			full := buildTypeArgsOracleArguments(len(firstTypeParameters), c)
			extra := buildTypeArgsOracleArguments(len(firstTypeParameters)+2, c)
			emitTypeArgsFill(emit, c, fixture.id+".fill.nil.ts", nil, firstTypeParameters, min, false)
			emitTypeArgsFill(emit, c, fixture.id+".fill.nil.js", nil, firstTypeParameters, min, true)
			emitTypeArgsFill(emit, c, fixture.id+".fill.one.ts", one, firstTypeParameters, min, false)
			emitTypeArgsFill(emit, c, fixture.id+".fill.one.js", one, firstTypeParameters, min, true)
			emitTypeArgsFill(emit, c, fixture.id+".fill.full.ts", full, firstTypeParameters, min, false)
			emitTypeArgsFill(emit, c, fixture.id+".fill.full.js", full, firstTypeParameters, min, true)
			emitTypeArgsFill(emit, c, fixture.id+".fill.extra.ts", extra, firstTypeParameters, min, false)
			emitTypeArgsFill(emit, c, fixture.id+".fill.extra.js", extra, firstTypeParameters, min, true)
		}

		diagnostics := c.diagnostics.GetDiagnosticsForFile(file)
		emit(fixture.id+".diagnostics", len(diagnostics))
		for index, diagnostic := range diagnostics {
			emit(fmt.Sprintf("%s.diagnostic.%d", fixture.id, index), fmt.Sprintf("%d:%d:%d", diagnostic.Code(), diagnostic.Pos(), diagnostic.End()))
		}
	}

	return lines
}
