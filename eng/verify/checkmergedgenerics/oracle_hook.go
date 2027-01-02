// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go,
// types.go, parser/parser.go, binder/binder.go, and ast/utilities.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: offline oracle hook compiled only into a temporary
// overlay of the pinned upstream checker package; it merges declarations from
// multiple parsed and bound script files, resolves target type nodes through
// the real checker, and emits deterministic observations for C# comparison.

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

type mergedGenericsOracleFixture struct {
	id      string
	scripts []string
	target  string
	names   []string
}

func readMergedGenericsLibrary(upstreamInternal string, name string) string {
	data, err := os.ReadFile(filepath.Join(upstreamInternal, "bundled", "libs", name))
	if err != nil {
		panic(err)
	}
	return strings.ReplaceAll(string(data), "\r\n", "\n")
}

func mergedGenericsOracleFixtures(upstreamInternal string) []mergedGenericsOracleFixture {
	libraryScripts := []string{
		readMergedGenericsLibrary(upstreamInternal, "lib.es5.d.ts"),
		readMergedGenericsLibrary(upstreamInternal, "lib.es2015.iterable.d.ts"),
		readMergedGenericsLibrary(upstreamInternal, "lib.es2015.symbol.wellknown.d.ts"),
		readMergedGenericsLibrary(upstreamInternal, "lib.es2018.promise.d.ts"),
	}
	return []mergedGenericsOracleFixture{
		{
			id: "merged.promise",
			scripts: []string{
				`interface Promise<T> { readonly __brand: T; }`,
				`interface Promise<T> { then(onfulfilled: (value: T) => void): void; }`,
				`interface Promise<T> { catch(onrejected: (reason: unknown) => void): void; }`,
				`interface Promise<T> { finally(onfinally: () => void): void; }`,
			},
			target: `export type HtmlEscapedString = string;
export declare function use<T>(promise: Promise<T>): T;
declare let validPromise: Promise<HtmlEscapedString>;
declare let invalidArity: Promise<string, number>;
export function useBody<T>(promise: Promise<T>): T {
  let genericPromise: Promise<T>;
  return promise;
}`,
			names: []string{"validPromise", "invalidArity", "genericPromise"},
		},
		{
			id: "merged.pair",
			scripts: []string{
				`interface Pair<T, U> { readonly left: T; }`,
				`interface Pair<T, U> { readonly right: U; }`,
			},
			target: `export {};
declare let validPair: Pair<string, number>;
declare let invalidPair: Pair<string>;`,
			names: []string{"validPair", "invalidPair"},
		},
		{
			id: "merged.renamed",
			scripts: []string{
				`interface Renamed<T> { readonly first: T; }`,
				`interface Renamed<U> { readonly second: U; }`,
			},
			target: `export {};
declare let twoArguments: Renamed<string, number>;
declare let oneArgument: Renamed<string>;`,
			names: []string{"twoArguments", "oneArgument"},
		},
		{
			id: "merged.singleFile",
			scripts: []string{
				`interface Local<T> { readonly value: T; }
interface Local<T> { readonly second: T; }
interface Local<T> {}
interface Local<T> {}`,
			},
			target: `export {};
declare let validLocal: Local<string>;
declare let invalidLocal: Local<string, number>;`,
			names: []string{"validLocal", "invalidLocal"},
		},
		{
			id:      "library.promise",
			scripts: libraryScripts,
			target: `export {};
declare let libraryPromise: Promise<string>;
declare let libraryPromiseWrong: Promise<string, number>;`,
			names: []string{"libraryPromise", "libraryPromiseWrong"},
		},
	}
}

func initializeMergedGenericsPrimitiveOracle(c *Checker) {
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

func newMergedGenericsOracleChecker(scriptFiles []*ast.SourceFile) *Checker {
	c := &Checker{
		strictNullChecks:          true,
		exactOptionalPropertyTypes: false,
		noImplicitAny:             false,
	}
	initializeMergedGenericsPrimitiveOracle(c)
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
	// TypeToStringEx consults NodeBuilder's Iterable display checks, so seed
	// those memoized resolvers for the minimally initialized oracle checker.
	c.getGlobalIterableType = c.getGlobalTypeResolver("Iterable", 3, false)
	c.getGlobalIterableIteratorType = c.getGlobalTypeResolver("IterableIterator", 3, false)
	c.getGlobalAsyncIterableType = c.getGlobalTypeResolver("AsyncIterable", 3, false)
	c.getGlobalAsyncIterableIteratorType = c.getGlobalTypeResolver("AsyncIterableIterator", 3, false)
	for _, file := range scriptFiles {
		if !ast.IsExternalOrCommonJSModule(file) && file.Locals != nil {
			for _, symbol := range file.Locals.All() {
				c.mergeGlobalSymbol(symbol)
			}
		}
	}
	return c
}

func parseAndBindMergedGenericsOracleFile(path string, source string) *ast.SourceFile {
	file := parser.ParseSourceFile(ast.SourceFileParseOptions{
		FileName: tspath.RootedFilePath(path),
		PathKey:  tspath.PathKey(path),
	}, source, core.ScriptKindTS)
	binder.BindSourceFile(file)
	return file
}

func findMergedGenericsOracleVariable(root *ast.Node, name string) *ast.Node {
	var found *ast.Node
	var visit func(*ast.Node) bool
	visit = func(node *ast.Node) bool {
		if node.Kind == ast.KindVariableDeclaration &&
			node.Name() != nil &&
			node.Name().Kind == ast.KindIdentifier &&
			node.Name().Text() == name {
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

func mergedGenericsBool(value bool) string {
	if value {
		return "true"
	}
	return "false"
}

func mergedGenericsSymbolName(symbol *ast.Symbol) string {
	if symbol == nil {
		return "<none>"
	}
	return strings.ReplaceAll(symbol.Name(), ast.InternalSymbolNamePrefix, "<internal>")
}

func escapeMergedGenericsValue(value string) string {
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

func joinMergedGenericsTypes(c *Checker, types []*Type, depth int) string {
	if len(types) == 0 {
		return ""
	}
	parts := make([]string, len(types))
	for index, typ := range types {
		parts[index] = describeMergedGenericsType(c, typ, depth)
	}
	return strings.Join(parts, ",")
}

func describeMergedGenericsTypes(c *Checker, types []*Type) string {
	if len(types) == 0 {
		return "[]"
	}
	return "[" + joinMergedGenericsTypes(c, types, 0) + "]"
}

func describeMergedGenericsType(c *Checker, t *Type, depth int) string {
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
		return fmt.Sprintf("L(%s;%d)", escapeMergedGenericsValue(t.AsLiteralType().String()), flags)
	case typeKindTypeParameter:
		return fmt.Sprintf("TP(%s;%d)", mergedGenericsSymbolName(t.symbol), flags)
	case typeKindTypeReference:
		reference := t.AsTypeReference()
		var targetSymbol *ast.Symbol
		if reference.target != nil {
			targetSymbol = reference.target.symbol
		}
		return fmt.Sprintf("R(%d)<%s>[%s]", flags, mergedGenericsSymbolName(targetSymbol), joinMergedGenericsTypes(c, c.getTypeArguments(t), depth+1))
	case typeKindUnion, typeKindIntersection:
		prefix := "U"
		if t.flags&TypeFlagsIntersection != 0 {
			prefix = "X"
		}
		return fmt.Sprintf("%s(%d)[%s]", prefix, flags, joinMergedGenericsTypes(c, t.Types(), depth+1))
	default:
		return fmt.Sprintf("K(%d;%d)", uint8(t.kind), flags)
	}
}

// RunTSCSCheckMergedGenericsOracle emits deterministic observations for the
// merged generic interface type-parameter and TS2314 diagnostic differential.
func RunTSCSCheckMergedGenericsOracle(upstreamInternal string) []string {
	lines := make([]string, 0, 512)
	emit := func(key string, value any) {
		lines = append(lines, fmt.Sprintf("%s\t%v", key, value))
	}

	for _, fixture := range mergedGenericsOracleFixtures(upstreamInternal) {
		scriptFiles := make([]*ast.SourceFile, 0, len(fixture.scripts))
		for index, source := range fixture.scripts {
			path := fmt.Sprintf("/oracle/%s/script%d.ts", fixture.id, index)
			scriptFiles = append(scriptFiles, parseAndBindMergedGenericsOracleFile(path, source))
		}
		targetPath := fmt.Sprintf("/oracle/%s/target.ts", fixture.id)
		targetFile := parseAndBindMergedGenericsOracleFile(targetPath, fixture.target)
		c := newMergedGenericsOracleChecker(scriptFiles)

		for _, name := range fixture.names {
			declaration := findMergedGenericsOracleVariable(targetFile.AsNode(), name)
			typeNode := declaration.Type()
			resolvedType := c.getTypeFromTypeNode(typeNode)
			prefix := fixture.id + "." + name
			emit(prefix+".type", describeMergedGenericsType(c, resolvedType, 0))
			if resolvedType.objectFlags&ObjectFlagsReference != 0 {
				emit(prefix+".resolvedArgs", describeMergedGenericsTypes(c, c.getTypeArguments(resolvedType)))
			}
			typeParameters := c.getTypeParametersForTypeReferenceOrImport(typeNode)
			if len(typeParameters) != 0 {
				emit(prefix+".min", c.getMinTypeArgumentCount(typeParameters))
				emit(prefix+".paramCount", len(typeParameters))
				for index, parameter := range typeParameters {
					parameterPrefix := fmt.Sprintf("%s.param.%d", prefix, index)
					emit(parameterPrefix+".name", mergedGenericsSymbolName(parameter.symbol))
					emit(parameterPrefix+".type", describeMergedGenericsType(c, parameter, 0))
				}
				emit(prefix+".effective", describeMergedGenericsTypes(c, c.getEffectiveTypeArguments(typeNode, typeParameters)))
			} else {
				emit(prefix+".params", "none")
			}
		}

		diagnostics := c.diagnostics.GetDiagnosticsForFile(targetFile)
		emit(fixture.id+".diagnostics", len(diagnostics))
		for index, diagnostic := range diagnostics {
			diagnosticPrefix := fmt.Sprintf("%s.diagnostic.%d", fixture.id, index)
			fileText := "<nil>"
			if file := diagnostic.File(); file != nil {
				fileText = file.FileName().AsString()
			}
			emit(diagnosticPrefix+".file", fileText)
			emit(diagnosticPrefix+".code", diagnostic.Code())
			emit(diagnosticPrefix+".pos", diagnostic.Pos())
			emit(diagnosticPrefix+".end", diagnostic.End())
			emit(diagnosticPrefix+".category", int(diagnostic.Category()))
			emit(diagnosticPrefix+".source", diagnostic.Source())
			emit(diagnosticPrefix+".messageKey", string(diagnostic.MessageKey()))
			args := diagnostic.MessageArgs()
			emit(diagnosticPrefix+".messageArgCount", len(args))
			for argIndex, arg := range args {
				emit(fmt.Sprintf("%s.messageArg.%d", diagnosticPrefix, argIndex), arg)
			}
			emit(diagnosticPrefix+".reportsUnnecessary", mergedGenericsBool(diagnostic.ReportsUnnecessary()))
			emit(diagnosticPrefix+".reportsDeprecated", mergedGenericsBool(diagnostic.ReportsDeprecated()))
			emit(diagnosticPrefix+".skippedOnNoEmit", mergedGenericsBool(diagnostic.SkippedOnNoEmit()))
			emit(diagnosticPrefix+".messageChainCount", len(diagnostic.MessageChain()))
			emit(diagnosticPrefix+".relatedCount", len(diagnostic.RelatedInformation()))
		}
	}

	return lines
}
