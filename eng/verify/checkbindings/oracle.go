// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: .reference/TypeScript/tsc/internal/checker/checker.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: temporary checker-package overlay used by
// CheckBindingsVerifier to run the pinned Go destructuring implementation on
// real parsed and bound patterns and synthetic parent types.

package checker

import (
	"fmt"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/binder"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/evaluator"
	"github.com/microsoft/TypeScript/tsc/internal/jsnum"
	"github.com/microsoft/TypeScript/tsc/internal/parser"
)

type bindingOraclePatternDef struct {
	key     string
	source  string
	include bool
}

type bindingOracleElementDef struct {
	key         string
	source      string
	noUnchecked bool
}

var bindingOraclePatternDefs = []bindingOraclePatternDef{
	{"array.basic", "let [a, b] = value;", false},
	{"array.holes", "let [, a, , c] = value;", false},
	{"array.defaults", `let [a = 1, b = "x", c] = value;`, false},
	{"array.trailingDefaults", `let [a, b = "x", c = 2] = value;`, false},
	{"array.nested", "let [[a, b = true], c] = value;", false},
	{"array.rest", "let [a, ...rest] = value;", false},
	{"array.restOnly", "let [...all] = value;", false},
	{"array.empty", "let [] = value;", false},
	{"array.restTail", "let [a, b = 1, ...rest] = value;", false},
	{"array.include", "let [a, b] = value;", true},
	{"object.basic", "let {a, b} = value;", false},
	{"object.renamed", "let {a: x, b: y} = value;", false},
	{"object.defaults", `let {a = 1, b: y = "x"} = value;`, false},
	{"object.rest", "let {a, ...rest} = value;", false},
	{"object.restRenamed", "let {a: x, b = 2, ...rest} = value;", false},
	{"object.nested", "let {a: {b, c}} = value;", false},
	{"object.numeric", "let {0: zero, 2: two = 3} = value;", false},
	{"object.computedLiteral", `let {["a"]: x, ["b"]: y = 1} = value;`, false},
	{"dynamicComputed", "let {[key]: x} = value;", false},
	{"dynamicComputedResolved", `let {[key]: x} = value; declare const key: "dynamic";`, false},
	{"dynamicComputedWide", "let {[key]: x} = value; declare const key: string;", false},
	{"object.empty", "let {} = value;", false},
	{"object.include", "let {a, b = 1} = value;", true},
}

var bindingOracleElementDefs = []bindingOracleElementDef{
	{"element.tupleFixed", `declare let [a, b, c, d, e]: [string, number, boolean, "lit"];`, false},
	{"element.tupleOptional", "declare let [a, b, c]: [string, number?];", false},
	{"element.tupleRest", "declare let [a, ...rest]: [string, number, boolean];", false},
	{"element.tupleRestAll", "declare let [...all]: [string, number, boolean];", false},
	{"element.tupleRestEmpty", "declare let [a, b, c, ...rest]: [string, number];", false},
	{"element.array", "declare let [a, b, ...rest]: string[];", false},
	{"element.unionArray", "declare let [a, ...rest]: (string[] | number[]);", false},
	{"element.any", "declare let [a]: any;", false},
	{"element.defaultAnnotated", "declare let [a, b = 1]: [string, number | undefined];", false},
	{"element.defaultTypedLoose", "declare let [a, b = 1]: [string, number];", false},
	{"element.noUncheckedArray", "declare let [a, b]: string[];", true},
	{"element.noUncheckedTupleRest", "declare let [a, b]: [string, ...number[]];", true},
	{"element.objectTypeLiteral", `declare let {a, b: alias = "x", ...rest}: {a: string; b: number; c: boolean};`, false},
}

var bindingOracleEntryDefs = []bindingOraclePatternDef{
	{"entry.declareArray", "declare let [a, b = 1]: [string, number | undefined];", false},
	{"entry.declareObject", "declare let {a, b = 1, ...rest}: {a: string; b?: number; c: boolean};", false},
	{"entry.objectTyped", "declare const source: {a: number; b: string};\nlet {a, b}: {a: number; b: string} = source;", false},
	{"entry.objectRenamed", "declare const source: {a: number; b?: string};\nconst {a: x, b: y = \"fallback\"}: {a: number; b?: string} = source;", false},
	{"entry.objectRest", "declare const source: {a: number; b: string; c: boolean};\nconst {a, ...rest}: {a: number; b: string; c: boolean} = source;", false},
	{"entry.objectUnannotated", "declare const source: {a: number; b: string};\nlet {a, b: renamed} = source;", false},
	{"entry.objectNested", "declare const source: {outer: {inner: string; list: [number, boolean, string]}};\nlet {outer: {inner, list: [first, ...tail]}}: {outer: {inner: string; list: [number, boolean, string]}} = source;", false},
	{"entry.arrayTyped", "declare const pair: [number, string];\nconst [n, s]: [number, string] = pair;", false},
	{"entry.arrayDefaultRest", "declare const values: [string, number | undefined, boolean, string];\nlet [first, second = 2, ...tail]: [string, number | undefined, boolean, string] = values;", false},
	{"entry.arrayUnannotated", "declare const pair: [number, string];\nlet [first, second] = pair;", false},
	{"entry.realistic", "declare const account: {id: number; profile: {name?: string}; tags: [string, string, string]};\nconst {\n  id,\n  profile: {name: displayName = \"guest\"},\n  tags: [primary, secondary],\n}: {id: number; profile: {name?: string}; tags: [string, string, string]} = account;", false},
}

var bindingOracleDiagnosticEntryDefs = []bindingOraclePatternDef{
	{"diag.arrayMismatch", "declare const pair: [number, string];\nconst [n, s]: [string, number] = pair;", false},
	{"diag.defaultMismatch", `declare const values: [number | undefined];
const [value = "wrong"]: [number | undefined] = values;`, false},
	{"diag.utf8ArrayMismatch", "// 坐标解析：保留内部 UTF-8 字节偏移\ndeclare const point: [number, string];\nconst [x, y]: [string, number] = point;", false},
}

type bindingOracleProperty struct {
	name  string
	type_ *Type
	flags ast.SymbolFlags
}

func initializeBindingOracleChecker(strictNullChecks bool, noUnchecked ...bool) *Checker {
	c := &Checker{}
	c.strictNullChecks = strictNullChecks
	c.exactOptionalPropertyTypes = false
	c.noImplicitAny = false
	c.useUnknownInCatchVariables = false
	c.languageVersion = core.ScriptTargetESNext
	c.moduleKind = core.ModuleKindESNext
	c.program = &checkBindingOracleProgram{}
	c.compilerOptions = c.program.Options()
	if len(noUnchecked) != 0 && noUnchecked[0] {
		c.compilerOptions.NoUncheckedIndexedAccess = core.TSTrue
	}
	c.getGlobalESSymbolConstructorTypeSymbolOrNil = func() *ast.Symbol { return nil }
	c.compareSymbols = c.compareSymbolsWorker
	c.compareSymbolChains = c.compareSymbolChainsWorker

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
	c.tupleTypes = make(map[CacheHashKey]*Type)
	c.patternForType = make(map[*Type]*ast.Node)
	c.globals = ast.NewSymbolTable()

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

	c.globalStringType = c.anyType
	c.globalNumberType = c.anyType
	c.globalBooleanType = c.anyType
	c.getGlobalESSymbolType = func() *Type { return c.anyType }
	c.getGlobalBigIntType = func() *Type { return c.anyType }
	c.getGlobalPromiseType = func() *Type { return nil }
	c.getGlobalPromiseTypeChecked = func() *Type { return nil }
	c.getGlobalPromiseLikeType = func() *Type { return nil }
	c.getGlobalNonNullableTypeAliasOrNil = func() *ast.Symbol { return nil }
	c.evaluate = evaluator.NewEvaluator(c.evaluateEntity, ast.OEKParentheses)
	c.compareTypesAssignable = c.compareTypesAssignableWorker

	c.subtypeRelation = &Relation{}
	c.strictSubtypeRelation = &Relation{}
	c.assignableRelation = &Relation{}
	c.comparableRelation = &Relation{}
	c.identityRelation = &Relation{}

	c.emptyGenericType = c.newAnonymousType(nil, nil, nil, nil, nil)
	c.emptyObjectType = c.newAnonymousType(nil, nil, nil, nil, nil)
	emptyTypeLiteralSymbol := c.newSymbol(ast.SymbolFlagsTypeLiteral, ast.InternalSymbolNameType)
	c.emptyTypeLiteralType = c.newAnonymousType(emptyTypeLiteralSymbol, nil, nil, nil, nil)
	c.globalObjectType = c.emptyObjectType
	c.globalArrayType = c.newObjectType(ObjectFlagsInterface, nil)
	initializeBindingArrayTarget(c, c.globalArrayType)
	c.globalReadonlyArrayType = c.newObjectType(ObjectFlagsInterface, nil)
	initializeBindingArrayTarget(c, c.globalReadonlyArrayType)
	iterableTarget := c.newObjectType(ObjectFlagsInterface, nil)
	iterableTarget.AsInterfaceType().instantiations = make(map[CacheHashKey]*Type)

	c.anyArrayType = c.createTypeFromGenericGlobalType(c.globalArrayType, []*Type{c.anyType})
	c.anyReadonlyArrayType = c.createTypeFromGenericGlobalType(c.globalReadonlyArrayType, []*Type{c.anyType})
	c.getGlobalIterableType = func() *Type { return c.emptyGenericType }
	c.getGlobalIterableTypeChecked = func() *Type { return iterableTarget }
	c.initializeClosures()
	c.resolveName = c.createNameResolver().Resolve
	c.resolveNameForSymbolSuggestion = c.createNameResolverForSuggestion().Resolve
	return c
}

type checkBindingOracleProgram struct {
	Program
}

func (p *checkBindingOracleProgram) GetEmitModuleFormatOfFile(sourceFile ast.HasFileName) core.ModuleKind {
	return core.ModuleKindESNext
}

func (p *checkBindingOracleProgram) Options() *core.CompilerOptions {
	return &core.CompilerOptions{}
}

func initializeBindingArrayTarget(c *Checker, target *Type) {
	arrayParameter := c.newTypeParameter(nil)
	arrayThis := c.newTypeParameter(nil)
	arrayThis.AsTypeParameter().isThisType = true
	arrayThis.AsTypeParameter().constraint = target
	data := target.AsInterfaceType()
	data.allTypeParameters = []*Type{arrayParameter, arrayThis}
	data.thisType = arrayThis
	data.instantiations = make(map[CacheHashKey]*Type)
	data.declaredMembersResolved = true
	data.declaredMembers = ast.NewSymbolTable()
	data.declaredIndexInfos = []*IndexInfo{NewIndexInfo(c.numberType, arrayParameter, false, nil)}
	data.baseTypesResolved = true
}

func parseBindingOracleSource(source string) *ast.SourceFile {
	file := parser.ParseSourceFile(ast.SourceFileParseOptions{
		FileName: "/oracle/check-bindings.ts",
		PathKey:  "/oracle/check-bindings.ts",
	}, source, core.ScriptKindTS)
	binder.BindSourceFile(file)
	return file
}

func findBindingOracleVariable(file *ast.SourceFile) *ast.Node {
	var found *ast.Node
	var visit func(*ast.Node) bool
	visit = func(node *ast.Node) bool {
		if node.Kind == ast.KindVariableDeclaration {
			found = node
			return true
		}
		return node.ForEachChild(visit)
	}
	file.AsNode().ForEachChild(visit)
	if found == nil {
		panic("fixture has no variable declaration")
	}
	return found
}

func findBindingOracleBindingVariable(file *ast.SourceFile) *ast.Node {
	var found *ast.Node
	var visit func(*ast.Node) bool
	visit = func(node *ast.Node) bool {
		if node.Kind == ast.KindVariableDeclaration && ast.IsBindingPattern(node.Name()) {
			found = node
			return true
		}
		return node.ForEachChild(visit)
	}
	file.AsNode().ForEachChild(visit)
	if found == nil {
		panic("fixture has no binding-pattern variable declaration")
	}
	return found
}

func makeBindingOracleObject(c *Checker, properties []bindingOracleProperty, indexInfos []*IndexInfo) *Type {
	members := ast.NewSymbolTable()
	for _, property := range properties {
		symbol := c.newSymbol(property.flags, property.name)
		c.valueSymbolLinks.Get(symbol).resolvedType = property.type_
		members.Set(symbol.Name(), symbol)
	}
	return c.newAnonymousType(nil, members, nil, nil, indexInfos)
}

// RunTSCSCheckBindingsOracle emits deterministic observations matching the
// C# Checker/VariableBindings verifier.
func RunTSCSCheckBindingsOracle() ([]string, error) {
	var lines []string
	emit := func(key string, value any) {
		lines = append(lines, fmt.Sprintf("%s\t%v", key, value))
	}

	emitShallow := func(prefix string, t *Type) {
		emit(prefix+".id", uint32(t.id))
		emit(prefix+".flags", uint32(t.flags))
		emit(prefix+".objectFlags", uint32(t.objectFlags))
		emit(prefix+".kind", uint8(t.kind))
		switch t.kind {
		case typeKindIntrinsic:
			emit(prefix+".name", t.AsIntrinsicType().IntrinsicName())
		case typeKindLiteral:
			emit(prefix+".value", t.AsLiteralType().String())
		case typeKindUnion, typeKindIntersection:
			emit(prefix+".types.length", len(t.Types()))
		}
	}

	emitTupleData := func(prefix string, tuple *TupleType) {
		emit(prefix+".minLength", tuple.minLength)
		emit(prefix+".fixedLength", tuple.fixedLength)
		emit(prefix+".combinedFlags", uint32(tuple.combinedFlags))
		emit(prefix+".readonly", tuple.readonly)
		emit(prefix+".elementInfo.length", len(tuple.elementInfos))
		for index, info := range tuple.elementInfos {
			emit(fmt.Sprintf("%s.elementInfo.%d.flags", prefix, index), uint32(info.flags))
			emit(fmt.Sprintf("%s.elementInfo.%d.labeled", prefix, index), info.labeledDeclaration != nil)
		}
	}

	var emitType func(*Checker, string, *Type, int)
	emitType = func(c *Checker, prefix string, t *Type, depth int) {
		emit(prefix+".id", uint32(t.id))
		emit(prefix+".flags", uint32(t.flags))
		emit(prefix+".objectFlags", uint32(t.objectFlags))
		emit(prefix+".kind", uint8(t.kind))
		switch t.kind {
		case typeKindIntrinsic:
			emit(prefix+".name", t.AsIntrinsicType().IntrinsicName())
		case typeKindLiteral:
			emit(prefix+".value", t.AsLiteralType().String())
		case typeKindUnion, typeKindIntersection:
			emit(prefix+".aliasNull", t.alias == nil)
			constituents := t.Types()
			emit(prefix+".length", len(constituents))
			for index, constituent := range constituents {
				emitType(c, fmt.Sprintf("%s.%d", prefix, index), constituent, depth+1)
			}
		case typeKindTypeReference:
			reference := t.AsTypeReference()
			target := reference.target
			emit(prefix+".target.id", uint32(target.id))
			emit(prefix+".target.flags", uint32(target.flags))
			emit(prefix+".target.objectFlags", uint32(target.objectFlags))
			emit(prefix+".target.kind", uint8(target.kind))
			emit(prefix+".typeArguments.length", len(reference.resolvedTypeArguments))
			for index, argument := range reference.resolvedTypeArguments {
				emitShallow(fmt.Sprintf("%s.typeArguments.%d", prefix, index), argument)
			}
			if target.kind == typeKindTuple {
				emitTupleData(prefix+".target", target.AsTupleType())
			}
		case typeKindTuple:
			emitTupleData(prefix, t.AsTupleType())
		case typeKindObject:
			emit(prefix+".symbolNull", t.symbol == nil)
			symbolFlags := uint32(0)
			if t.symbol != nil {
				symbolFlags = uint32(t.symbol.Flags())
			}
			emit(prefix+".symbolFlags", symbolFlags)
			properties := c.getPropertiesOfType(t)
			emit(prefix+".properties.length", len(properties))
			if depth <= 1 {
				for index, property := range properties {
					propertyPrefix := fmt.Sprintf("%s.properties.%d", prefix, index)
					emit(propertyPrefix+".name", property.Name())
					emit(propertyPrefix+".flags", uint32(property.Flags()))
					emit(propertyPrefix+".checkFlags", uint32(property.CheckFlags()))
					propertyType := c.getTypeOfSymbol(property)
					emitType(c, propertyPrefix+".type", propertyType, depth+1)
				}
			}
			indexInfos := c.getIndexInfosOfType(t)
			emit(prefix+".indexInfos.length", len(indexInfos))
			for index, info := range indexInfos {
				infoPrefix := fmt.Sprintf("%s.indexInfos.%d", prefix, index)
				emitShallow(infoPrefix+".key", info.keyType)
				emitShallow(infoPrefix+".value", info.valueType)
				emit(infoPrefix+".isReadonly", info.isReadonly)
			}
		}
	}

	for _, def := range bindingOraclePatternDefs {
		for _, strict := range []bool{true, false} {
			file := parseBindingOracleSource(def.source)
			declaration := findBindingOracleVariable(file)
			pattern := declaration.Name()
			c := initializeBindingOracleChecker(strict)
			suffix := ".loose"
			if strict {
				suffix = ".strict"
			}
			key := def.key + suffix
			emit(key+".baseCount", c.TypeCount)
			result := c.getTypeFromBindingPattern(pattern, def.include, false)
			emitType(c, key+".result", result, 0)
			emit(key+".count", c.TypeCount)
			emit(key+".patternMapped", c.patternForType[result] == pattern)
			emit(key+".patternCount", len(c.patternForType))
			emit(key+".contextDepth", len(c.contextualBindingPatterns))
			repeated := c.getTypeFromBindingPattern(pattern, def.include, false)
			emit(key+".repeatIdentity", result == repeated)
			emit(key+".repeatCount", c.TypeCount)
		}
	}

	for _, def := range bindingOracleElementDefs {
		for _, strict := range []bool{true, false} {
			file := parseBindingOracleSource(def.source)
			declaration := findBindingOracleVariable(file)
			pattern := declaration.Name()
			c := initializeBindingOracleChecker(strict, def.noUnchecked)
			suffix := ".loose"
			if strict {
				suffix = ".strict"
			}
			key := def.key + suffix
			emit(key+".baseCount", c.TypeCount)
			parent := c.getTypeFromTypeNode(declaration.Type())
			emitType(c, key+".parent", parent, 0)
			emit(key+".parentCount", c.TypeCount)
			for index, element := range pattern.Elements() {
				elementType := c.getBindingElementTypeFromParentType(element, parent, false)
				itemPrefix := fmt.Sprintf("%s.el.%d", key, index)
				emitType(c, itemPrefix, elementType, 0)
				emit(itemPrefix+".count", c.TypeCount)
			}
		}
	}

	for _, strict := range []bool{true, false} {
		file := parseBindingOracleSource(`declare let [a, b = "x"];`)
		declaration := findBindingOracleVariable(file)
		elements := declaration.Name().Elements()
		c := initializeBindingOracleChecker(strict)
		suffix := ".loose"
		if strict {
			suffix = ".strict"
		}
		key := "manual.defaultUnannotated" + suffix
		emit(key+".baseCount", c.TypeCount)
		union := c.getUnionType([]*Type{c.numberType, c.undefinedType})
		parent := c.createTupleType([]*Type{c.stringType, union})
		emitType(c, key+".parent", parent, 0)
		emit(key+".parentCount", c.TypeCount)
		elementType := c.getBindingElementTypeFromParentType(elements[1], parent, false)
		emitType(c, key+".result", elementType, 0)
		emit(key+".count", c.TypeCount)
	}

	{
		file := parseBindingOracleSource(`declare let {a, b: alias, missing, ["c"]: comp, 0: zero, ...rest};`)
		declaration := findBindingOracleVariable(file)
		elements := declaration.Name().Elements()
		c := initializeBindingOracleChecker(true)
		const key = "manual.objectProperties"
		emit(key+".baseCount", c.TypeCount)
		parent := makeBindingOracleObject(c, []bindingOracleProperty{
			{"a", c.stringType, ast.SymbolFlagsProperty},
			{"b", c.numberType, ast.SymbolFlagsProperty},
			{"c", c.booleanType, ast.SymbolFlagsProperty},
			{"0", c.stringType, ast.SymbolFlagsProperty},
			{"extra", c.numberType, ast.SymbolFlagsProperty},
		}, nil)
		emitType(c, key+".parent", parent, 0)
		emit(key+".parentCount", c.TypeCount)
		for index, element := range elements {
			elementType := c.getBindingElementTypeFromParentType(element, parent, false)
			itemPrefix := fmt.Sprintf("%s.el.%d", key, index)
			emitType(c, itemPrefix, elementType, 0)
			emit(itemPrefix+".count", c.TypeCount)
		}
	}

	{
		file := parseBindingOracleSource("declare let {a: x = 1, ...rest};")
		declaration := findBindingOracleVariable(file)
		elements := declaration.Name().Elements()
		c := initializeBindingOracleChecker(true)
		const key = "manual.objectRestOptional"
		emit(key+".baseCount", c.TypeCount)
		parent := makeBindingOracleObject(c, []bindingOracleProperty{
			{"a", c.stringType, ast.SymbolFlagsProperty},
			{"b", c.numberType, ast.SymbolFlagsProperty | ast.SymbolFlagsOptional},
			{"c", c.booleanType, ast.SymbolFlagsProperty},
		}, nil)
		emitType(c, key+".parent", parent, 0)
		emit(key+".parentCount", c.TypeCount)
		for index, element := range elements {
			elementType := c.getBindingElementTypeFromParentType(element, parent, false)
			itemPrefix := fmt.Sprintf("%s.el.%d", key, index)
			emitType(c, itemPrefix, elementType, 0)
			emit(itemPrefix+".count", c.TypeCount)
		}
	}

	{
		file := parseBindingOracleSource("declare let {a, ...rest};")
		declaration := findBindingOracleVariable(file)
		elements := declaration.Name().Elements()
		c := initializeBindingOracleChecker(true)
		const key = "manual.objectRestIndex"
		emit(key+".baseCount", c.TypeCount)
		parent := makeBindingOracleObject(c, []bindingOracleProperty{
			{"a", c.stringType, ast.SymbolFlagsProperty},
			{"b", c.numberType, ast.SymbolFlagsProperty},
		}, []*IndexInfo{NewIndexInfo(c.stringType, c.booleanType, false, nil)})
		emitType(c, key+".parent", parent, 0)
		emit(key+".parentCount", c.TypeCount)
		restType := c.getBindingElementTypeFromParentType(elements[1], parent, false)
		emitType(c, key+".result", restType, 0)
		emit(key+".count", c.TypeCount)
	}

	{
		file := parseBindingOracleSource("declare let {a, ...rest};")
		declaration := findBindingOracleVariable(file)
		elements := declaration.Name().Elements()
		c := initializeBindingOracleChecker(true)
		const key = "manual.objectRestNullable"
		emit(key+".baseCount", c.TypeCount)
		source := makeBindingOracleObject(c, []bindingOracleProperty{
			{"a", c.stringType, ast.SymbolFlagsProperty},
			{"b", c.numberType, ast.SymbolFlagsProperty},
		}, nil)
		parent := c.getUnionType([]*Type{source, c.nullType})
		emitType(c, key+".parent", parent, 0)
		emit(key+".parentCount", c.TypeCount)
		restType := c.getBindingElementTypeFromParentType(elements[1], parent, false)
		emitType(c, key+".result", restType, 0)
		emit(key+".count", c.TypeCount)
	}

	{
		file := parseBindingOracleSource("declare let [a, b = 1]: [string, number | undefined];")
		declaration := findBindingOracleVariable(file)
		pattern := declaration.Name()
		elements := pattern.Elements()
		c := initializeBindingOracleChecker(true)
		const key = "manual.assignArray"
		emit(key+".baseCount", c.TypeCount)
		parent := c.getTypeFromTypeNode(declaration.Type())
		emitType(c, key+".parent", parent, 0)
		emit(key+".parentCount", c.TypeCount)
		c.assignBindingElementTypes(pattern, parent)
		emit(key+".assignCount", c.TypeCount)
		for index, element := range elements {
			type_ := c.GetTypeOfSymbol(element.Symbol())
			emitType(c, fmt.Sprintf("%s.symbol.%d", key, index), type_, 0)
		}
		emit(key+".firstTotal", c.TypeCount)
		c.assignBindingElementTypes(pattern, parent)
		emit(key+".secondTotal", c.TypeCount)
		for index, element := range elements {
			type_ := c.GetTypeOfSymbol(element.Symbol())
			emitType(c, fmt.Sprintf("%s.symbolRepeat.%d", key, index), type_, 0)
		}
	}

	entryCases := []struct {
		key    string
		source string
	}{
		{"manual.entryArrayAmbient", "declare let [a, b = 1]: [string, number | undefined];"},
		{"manual.entryObjectAny", "declare let {a, b = 1, ...rest}: any;"},
	}
	for _, entry := range entryCases {
		file := parseBindingOracleSource(entry.source)
		declaration := findBindingOracleVariable(file)
		elements := declaration.Name().Elements()
		c := initializeBindingOracleChecker(true)
		emit(entry.key+".baseCount", c.TypeCount)
		c.checkVariableDeclaration(declaration)
		result := c.getWidenedTypeForVariableLikeDeclaration(declaration, false)
		emitType(c, entry.key+".result", result, 0)
		emit(entry.key+".resultCount", c.TypeCount)
		for index, element := range elements {
			type_ := c.GetTypeOfSymbol(element.Symbol())
			itemPrefix := fmt.Sprintf("%s.symbol.%d", entry.key, index)
			emitType(c, itemPrefix, type_, 0)
			emit(itemPrefix+".count", c.TypeCount)
		}
	}

	for _, def := range bindingOracleEntryDefs {
		file := parseBindingOracleSource(def.source)
		declaration := findBindingOracleBindingVariable(file)
		pattern := declaration.Name()
		c := initializeBindingOracleChecker(true)
		emit(def.key+".baseCount", c.TypeCount)
		c.checkVariableDeclaration(declaration)
		emit(def.key+".checkCount", c.TypeCount)
		var emitSymbols func(string, *ast.Node)
		emitSymbols = func(prefix string, currentPattern *ast.Node) {
			for index, element := range currentPattern.Elements() {
				name := element.Name()
				if name == nil {
					continue
				}
				itemPrefix := fmt.Sprintf("%s.%d", prefix, index)
				if ast.IsBindingPattern(name) {
					emitSymbols(itemPrefix, name)
					continue
				}
				symbol := element.Symbol()
				if symbol == nil {
					panic("binding element has no symbol")
				}
				type_ := c.GetTypeOfSymbol(symbol)
				emitType(c, def.key+itemPrefix, type_, 0)
				emit(def.key+itemPrefix+".count", c.TypeCount)
			}
		}
		emitSymbols(".symbol", pattern)
		emit(def.key+".finalCount", c.TypeCount)
	}

	for _, def := range bindingOracleDiagnosticEntryDefs {
		file := parseBindingOracleSource(def.source)
		declaration := findBindingOracleBindingVariable(file)
		c := initializeBindingOracleChecker(true)
		c.checkVariableDeclaration(declaration)
		diagnostics := c.diagnostics.GetDiagnostics()
		emit(def.key+".count", len(diagnostics))
		for index, diagnostic := range diagnostics {
			prefix := fmt.Sprintf("%s.%d", def.key, index)
			emit(prefix+".code", diagnostic.Code())
			emit(prefix+".category", int32(diagnostic.Category()))
			emit(prefix+".pos", diagnostic.Loc().Pos())
			emit(prefix+".end", diagnostic.Loc().End())
		}
	}

	return lines, nil
}
