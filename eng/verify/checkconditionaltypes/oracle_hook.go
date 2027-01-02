// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/checker/checker.go and types.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: read-only-upstream Go overlay oracle for the independent
// Checker/ConditionalTypes slice. It invokes the real upstream conditional-type
// functions on parsed and bound sources and emits deterministic observations.

package checker

import (
	"bufio"
	"encoding/json"
	"fmt"
	"io"
	"math"
	"strconv"
	"strings"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/binder"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/jsnum"
	"github.com/microsoft/TypeScript/tsc/internal/parser"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
)

type conditionalOracleRequest struct {
	Name          string   `json:"name"`
	Source        string   `json:"source"`
	Operation     string   `json:"operation"`
	Targets       []string `json:"targets"`
	ForConstraint bool     `json:"forConstraint"`
	WithAlias     bool     `json:"withAlias"`
}

func conditionalOracleNewChecker(file *ast.SourceFile) *Checker {
	c := &Checker{
		strictNullChecks:           true,
		exactOptionalPropertyTypes: false,
		compilerOptions:            &core.CompilerOptions{},
		files:                      []*ast.SourceFile{file},
		stringLiteralTypes:         make(map[string]*Type),
		numberLiteralTypes:         make(map[jsnum.Number]*Type),
		bigintLiteralTypes:         make(map[jsnum.PseudoBigInt]*Type),
		enumLiteralTypes:           make(map[EnumLiteralKey]*Type),
		enumNaNLiteralTypes:        make(map[*ast.Symbol]*Type),
		unionTypes:                 make(map[CacheHashKey]*Type),
		unionOfUnionTypes:          make(map[UnionOfUnionKey]*Type),
		intersectionTypes:          make(map[CacheHashKey]*Type),
		tupleTypes:                 make(map[CacheHashKey]*Type),
		subtypeReductionCache:      make(map[CacheHashKey][]*Type),
		cachedTypes:                make(map[CachedTypeKey]*Type),
		cachedSignatures:           make(map[CachedSignatureKey]*Signature),
		substitutionTypes:          make(map[SubstitutionTypeKey]*Type),
		templateLiteralTypes:       make(map[CacheHashKey]*Type),
		globals:                    ast.NewSymbolTable(),
	}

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

	c.restrictiveMapper = newFunctionTypeMapper(c.restrictiveMapperWorker)
	c.permissiveMapper = newFunctionTypeMapper(c.permissiveMapperWorker)
	c.compareSymbols = c.compareSymbolsWorker
	c.compareSymbolChains = c.compareSymbolChainsWorker
	c.initializeClosures()
	c.unknownSymbol = c.newSymbol(ast.SymbolFlagsProperty, "unknown")
	c.undefinedSymbol = c.newSymbol(ast.SymbolFlagsProperty, "undefined")
	c.argumentsSymbol = c.newSymbol(ast.SymbolFlagsProperty, "arguments")
	c.requireSymbol = c.newSymbol(ast.SymbolFlagsProperty, "require")
	c.resolveName = c.createNameResolver().Resolve
	c.resolveNameForSymbolSuggestion = c.createNameResolverForSuggestion().Resolve
	c.subtypeRelation = &Relation{}
	c.strictSubtypeRelation = &Relation{}
	c.assignableRelation = &Relation{}
	c.comparableRelation = &Relation{}
	c.identityRelation = &Relation{}
	c.globalArrayType = c.newObjectType(ObjectFlagsInterface, nil)
	conditionalOracleInitializeArrayTarget(c, c.globalArrayType)
	c.globalReadonlyArrayType = c.newObjectType(ObjectFlagsInterface, nil)
	conditionalOracleInitializeArrayTarget(c, c.globalReadonlyArrayType)
	return c
}

func conditionalOracleInitializeArrayTarget(c *Checker, target *Type) {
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

func conditionalOracleParseAndBind(source string) *ast.SourceFile {
	filePath := tspath.RootedFilePathFromNormalized("/oracle/conditional.ts")
	file := parser.ParseSourceFile(ast.SourceFileParseOptions{
		FileName: filePath,
		PathKey:  tspath.CaseSensitive.PathKey(filePath.AsPath()),
	}, source, core.ScriptKindTS)
	binder.BindSourceFile(file)
	return file
}

func conditionalOracleFindFirst(root *ast.Node, kind ast.Kind) *ast.Node {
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
		panic(fmt.Sprintf("fixture has no node of kind %s", kind.String()))
	}
	return found
}

func conditionalOracleEmit(lines *[]string, key, value string) {
	*lines = append(*lines, key+"\t"+value)
}

func conditionalOracleDescribeAlias(alias *TypeAlias, c *Checker, depth int) string {
	if alias == nil {
		return "-"
	}
	arguments := alias.TypeArguments()
	args := "nil"
	if arguments != nil {
		if depth >= 4 {
			args = "<depth>"
		} else {
			parts := make([]string, len(arguments))
			for index, argument := range arguments {
				parts[index] = conditionalOracleDescribeType(argument, c, depth+1)
			}
			args = strings.Join(parts, ",")
		}
	}
	name := "-"
	if alias.Symbol() != nil {
		name = alias.Symbol().Name()
	}
	return name + "(" + args + ")"
}

func conditionalOracleDescribeCache(t *Type) string {
	if t.flags&TypeFlagsConditional == 0 {
		return "-"
	}
	if t.AsConditionalType().root.instantiations == nil {
		return "nil"
	}
	return strconv.Itoa(len(t.AsConditionalType().root.instantiations))
}

func conditionalOracleDescribeRoot(t *Type, c *Checker) string {
	if t.flags&TypeFlagsConditional == 0 {
		return "-"
	}
	root := t.AsConditionalType().root
	node := root.node.AsNode()
	return strings.Join([]string{
		"node=" + strconv.Itoa(node.Pos()) + "-" + strconv.Itoa(node.End()),
		"distributive=" + conditionalOracleFlag(t.AsConditionalType().root.isDistributive),
		"infer=" + strconv.Itoa(len(root.inferTypeParameters)),
		"outer=" + strconv.Itoa(len(root.outerTypeParameters)),
		"cache=" + conditionalOracleDescribeCache(t),
		"check=" + conditionalOracleDescribeType(root.checkType, c, 0),
		"extends=" + conditionalOracleDescribeType(root.extendsType, c, 0),
		"alias=" + conditionalOracleDescribeAlias(root.alias, c, 0),
	}, ";")
}

func conditionalOracleBool(value bool) string {
	if value {
		return "true"
	}
	return "false"
}

func conditionalOracleFlag(value bool) string {
	if value {
		return "1"
	}
	return "0"
}

func conditionalOracleDescribeType(t *Type, c *Checker, depth int) string {
	if t == nil {
		return "nil"
	}
	var shape string
	flags := t.flags
	switch {
	case t == c.errorType:
		shape = "error"
	case t == c.wildcardType:
		shape = "wildcard"
	case flags&TypeFlagsAny != 0:
		shape = "any"
	case flags&TypeFlagsUnknown != 0:
		shape = "unknown"
	case flags&TypeFlagsUndefined != 0:
		shape = "undefined"
	case flags&TypeFlagsNull != 0:
		shape = "null"
	case flags&TypeFlagsVoid != 0:
		shape = "void"
	case flags&TypeFlagsNever != 0:
		shape = "never"
	case flags&TypeFlagsString != 0:
		shape = "string"
	case flags&TypeFlagsNumber != 0:
		shape = "number"
	case flags&TypeFlagsBigInt != 0:
		shape = "bigint"
	case flags&TypeFlagsESSymbol != 0:
		shape = "symbol"
	case flags&TypeFlagsBooleanLiteral != 0:
		if value, ok := t.AsLiteralType().value.(bool); ok && value {
			shape = "true"
		} else {
			shape = "false"
		}
	case flags&TypeFlagsStringLiteral != 0:
		value := t.AsLiteralType().value.(string)
		shape = "s" + strconv.Itoa(len(value)) + ":" + value
	case flags&TypeFlagsNumberLiteral != 0:
		value := float64(t.AsLiteralType().value.(jsnum.Number))
		shape = fmt.Sprintf("n%016X", math.Float64bits(value))
	case flags&TypeFlagsUnion != 0:
		if depth >= 4 {
			shape = "<depth>"
		} else {
			parts := make([]string, 0, len(t.Types()))
			for _, member := range t.Types() {
				parts = append(parts, conditionalOracleDescribeType(member, c, depth+1))
			}
			shape = "union[" + strings.Join(parts, ",") + "]"
		}
	case flags&TypeFlagsIntersection != 0:
		if depth >= 4 {
			shape = "<depth>"
		} else {
			parts := make([]string, 0, len(t.Types()))
			for _, member := range t.Types() {
				parts = append(parts, conditionalOracleDescribeType(member, c, depth+1))
			}
			shape = "intersection[" + strings.Join(parts, ",") + "]"
		}
	case flags&TypeFlagsTypeParameter != 0:
		parameter := t.AsTypeParameter()
		name := "-"
		if t.symbol != nil {
			name = t.symbol.Name()
		}
		constraint := "<depth>"
		if depth < 4 {
			constraint = conditionalOracleDescribeType(parameter.constraint, c, depth+1)
		}
		shape = "tp:" + name + ":d" + conditionalOracleFlag(parameter.isDistributed) +
			":this" + conditionalOracleFlag(parameter.isThisType) + ":c=" + constraint
	case flags&TypeFlagsConditional != 0:
		conditional := t.AsConditionalType()
		root := conditional.root
		node := root.node.AsNode()
		if depth >= 4 {
			shape = "cond:<depth>"
		} else {
			shape = "cond:n" + strconv.Itoa(node.Pos()) + "-" + strconv.Itoa(node.End()) +
				":d" + conditionalOracleFlag(root.isDistributive) +
				":i" + strconv.Itoa(len(root.inferTypeParameters)) +
				":o" + strconv.Itoa(len(root.outerTypeParameters)) +
				":m" + conditionalOracleFlag(conditional.mapper != nil) +
				":cm" + conditionalOracleFlag(conditional.combinedMapper != nil) +
				":check=" + conditionalOracleDescribeType(conditional.checkType, c, depth+1) +
				":extends=" + conditionalOracleDescribeType(conditional.extendsType, c, depth+1)
		}
	case isTupleType(t):
		if depth >= 4 {
			shape = "<depth>"
		} else {
			parts := make([]string, 0, len(c.getElementTypes(t)))
			for _, member := range c.getElementTypes(t) {
				parts = append(parts, conditionalOracleDescribeType(member, c, depth+1))
			}
			readonly := "M"
			if t.TargetTupleType().readonly {
				readonly = "R"
			}
			shape = "tuple" + readonly + "[" + strings.Join(parts, ",") + "]"
		}
	case flags&TypeFlagsObject != 0:
		shape = "object:" + strconv.FormatUint(uint64(t.objectFlags), 10)
	default:
		shape = "flags:" + strconv.FormatUint(uint64(flags), 10)
	}
	if t.alias != nil {
		shape += "@" + conditionalOracleDescribeAlias(t.alias, c, depth+1)
	}
	return shape
}

func conditionalOracleResolveTarget(c *Checker, text string, outer []*Type) *Type {
	switch text {
	case "string":
		return c.stringType
	case "number":
		return c.numberType
	case "boolean":
		return c.booleanType
	case "never":
		return c.neverType
	case "any":
		return c.anyType
	case "unknown":
		return c.unknownType
	case "undefined":
		return c.undefinedType
	case "null":
		return c.nullType
	case "param0":
		return outer[0]
	case "param1":
		return outer[1]
	}
	if strings.HasPrefix(text, "literal:") {
		return c.getStringLiteralType(strings.TrimPrefix(text, "literal:"))
	}
	if strings.HasPrefix(text, "union:") {
		parts := strings.Split(strings.TrimPrefix(text, "union:"), "|")
		members := make([]*Type, len(parts))
		for index, part := range parts {
			members[index] = conditionalOracleResolveTarget(c, part, outer)
		}
		return c.getUnionType(members)
	}
	panic("unknown target token: " + text)
}

func conditionalOracleResolveTargets(c *Checker, targetTexts []string, outer []*Type) []*Type {
	if len(targetTexts) != len(outer) {
		panic("target count does not match outer type-parameter count")
	}
	targets := make([]*Type, len(outer))
	for index := range outer {
		targets[index] = conditionalOracleResolveTarget(c, targetTexts[index], outer)
	}
	return targets
}

func conditionalOracleHasTupleOperand(node *ast.Node) bool {
	conditional := node.AsConditionalTypeNode()
	check := ast.SkipTypeParentheses(conditional.CheckType)
	extends := ast.SkipTypeParentheses(conditional.ExtendsType)
	return ast.IsTupleTypeNode(check) || ast.IsTupleTypeNode(extends)
}

func conditionalOracleEmitBranches(c *Checker, result *Type, lines *[]string, skipAllocation bool) {
	if result.flags&TypeFlagsConditional == 0 {
		conditionalOracleEmit(lines, "branches.present", "false")
		return
	}
	before := c.TypeCount
	true1 := c.getTrueTypeFromConditionalType(result)
	trueAllocation := c.TypeCount - before
	true2 := c.getTrueTypeFromConditionalType(result)
	false1 := c.getFalseTypeFromConditionalType(result)
	false2 := c.getFalseTypeFromConditionalType(result)
	falseAllocation := c.TypeCount - before - trueAllocation
	inferred1 := c.getInferredTrueTypeFromConditionalType(result)
	inferred2 := c.getInferredTrueTypeFromConditionalType(result)
	conditionalOracleEmit(lines, "branches.present", "true")
	conditionalOracleEmit(lines, "branches.true", conditionalOracleDescribeType(true1, c, 0))
	conditionalOracleEmit(lines, "branches.trueIdentity", conditionalOracleBool(true1 == true2))
	trueAlloc := strconv.FormatUint(uint64(trueAllocation), 10)
	if skipAllocation {
		trueAlloc = "skip"
	}
	conditionalOracleEmit(lines, "branches.trueAlloc", trueAlloc)
	conditionalOracleEmit(lines, "branches.false", conditionalOracleDescribeType(false1, c, 0))
	conditionalOracleEmit(lines, "branches.falseIdentity", conditionalOracleBool(false1 == false2))
	falseAlloc := strconv.FormatUint(uint64(falseAllocation), 10)
	if skipAllocation {
		falseAlloc = "skip"
	}
	conditionalOracleEmit(lines, "branches.falseAlloc", falseAlloc)
	conditionalOracleEmit(lines, "branches.inferred", conditionalOracleDescribeType(inferred1, c, 0))
	conditionalOracleEmit(lines, "branches.inferredIdentity", conditionalOracleBool(inferred1 == inferred2))
	conditionalOracleEmit(lines, "branches.inferredEqualsTrue", conditionalOracleBool(inferred1 == true1))
	conditionalOracleEmit(lines, "branches.cache", conditionalOracleDescribeCache(result))
}

func conditionalOracleExecuteResolve(c *Checker, node *ast.Node, lines *[]string) {
	skipAllocation := conditionalOracleHasTupleOperand(node)
	before := c.TypeCount
	first := c.getTypeFromConditionalTypeNode(node)
	firstAllocation := c.TypeCount - before
	second := c.getTypeFromConditionalTypeNode(node)
	conditionalOracleEmit(lines, "node.identity", conditionalOracleBool(first == second))
	firstAlloc := strconv.FormatUint(uint64(firstAllocation), 10)
	repeatAlloc := strconv.FormatUint(uint64(c.TypeCount-before-firstAllocation), 10)
	if skipAllocation {
		firstAlloc = "skip"
		repeatAlloc = "skip"
	}
	conditionalOracleEmit(lines, "node.alloc", firstAlloc)
	conditionalOracleEmit(lines, "node.repeatAlloc", repeatAlloc)
	conditionalOracleEmit(lines, "result.flags", strconv.FormatUint(uint64(first.flags), 10))
	conditionalOracleEmit(lines, "result.type", conditionalOracleDescribeType(first, c, 0))
	conditionalOracleEmit(lines, "result.alias", conditionalOracleDescribeAlias(first.alias, c, 0))
	conditionalOracleEmit(lines, "result.root", conditionalOracleDescribeRoot(first, c))
	conditionalOracleEmitBranches(c, first, lines, skipAllocation)
}

func conditionalOracleExecuteInstantiate(c *Checker, node *ast.Node, req conditionalOracleRequest, lines *[]string) {
	skipAllocation := conditionalOracleHasTupleOperand(node)
	declared := c.getTypeFromConditionalTypeNode(node)
	conditionalOracleEmit(lines, "declared.flags", strconv.FormatUint(uint64(declared.flags), 10))
	conditionalOracleEmit(lines, "declared.type", conditionalOracleDescribeType(declared, c, 0))
	conditionalOracleEmit(lines, "declared.root", conditionalOracleDescribeRoot(declared, c))
	if declared.flags&TypeFlagsConditional == 0 {
		panic("instantiation fixture did not produce a conditional type")
	}
	root := declared.AsConditionalType().root
	outer := root.outerTypeParameters
	arguments := conditionalOracleResolveTargets(c, req.Targets, outer)
	mapper := newTypeMapper(outer, arguments)
	before := c.TypeCount
	first := c.getConditionalTypeInstantiation(declared, mapper, req.ForConstraint, nil)
	firstAllocation := c.TypeCount - before
	repeatMapper := newTypeMapper(outer, arguments)
	second := c.getConditionalTypeInstantiation(declared, repeatMapper, req.ForConstraint, nil)
	conditionalOracleEmit(lines, "instantiated.identity", conditionalOracleBool(first == second))
	firstAlloc := strconv.FormatUint(uint64(firstAllocation), 10)
	repeatAlloc := strconv.FormatUint(uint64(c.TypeCount-before-firstAllocation), 10)
	if skipAllocation {
		firstAlloc = "skip"
		repeatAlloc = "skip"
	}
	conditionalOracleEmit(lines, "instantiated.alloc", firstAlloc)
	conditionalOracleEmit(lines, "instantiated.repeatAlloc", repeatAlloc)
	conditionalOracleEmit(lines, "instantiated.flags", strconv.FormatUint(uint64(first.flags), 10))
	conditionalOracleEmit(lines, "instantiated.type", conditionalOracleDescribeType(first, c, 0))
	conditionalOracleEmit(lines, "instantiated.alias", conditionalOracleDescribeAlias(first.alias, c, 0))
	conditionalOracleEmit(lines, "instantiated.root", conditionalOracleDescribeRoot(first, c))
	conditionalOracleEmit(lines, "declared.cacheAfter", conditionalOracleDescribeCache(declared))
	conditionalOracleEmitBranches(c, first, lines, skipAllocation)
}

func conditionalOracleBuildAlias(file *ast.SourceFile, arguments []*Type, withAlias bool) *TypeAlias {
	if !withAlias {
		return nil
	}
	declaration := conditionalOracleFindFirst(file.AsNode(), ast.KindTypeAliasDeclaration)
	aliasArguments := make([]*Type, len(arguments))
	copy(aliasArguments, arguments)
	return &TypeAlias{symbol: declaration.Symbol(), typeArguments: aliasArguments}
}

func conditionalOracleExecuteDispatch(c *Checker, file *ast.SourceFile, node *ast.Node, req conditionalOracleRequest, lines *[]string) {
	skipAllocation := conditionalOracleHasTupleOperand(node)
	declared := c.getTypeFromConditionalTypeNode(node)
	conditionalOracleEmit(lines, "declared.flags", strconv.FormatUint(uint64(declared.flags), 10))
	conditionalOracleEmit(lines, "declared.type", conditionalOracleDescribeType(declared, c, 0))
	conditionalOracleEmit(lines, "declared.root", conditionalOracleDescribeRoot(declared, c))
	if declared.flags&TypeFlagsConditional == 0 {
		panic("dispatch fixture did not produce a conditional type")
	}
	root := declared.AsConditionalType().root
	outer := root.outerTypeParameters
	arguments := conditionalOracleResolveTargets(c, req.Targets, outer)
	mapper := newTypeMapper(outer, arguments)
	alias := conditionalOracleBuildAlias(file, arguments, req.WithAlias)
	before := c.TypeCount
	first := c.instantiateTypeWithAlias(declared, mapper, alias)
	firstAllocation := c.TypeCount - before
	repeatMapper := newTypeMapper(outer, arguments)
	repeatAlias := conditionalOracleBuildAlias(file, arguments, req.WithAlias)
	second := c.instantiateTypeWithAlias(declared, repeatMapper, repeatAlias)
	conditionalOracleEmit(lines, "dispatched.identity", conditionalOracleBool(first == second))
	firstAlloc := strconv.FormatUint(uint64(firstAllocation), 10)
	repeatAlloc := strconv.FormatUint(uint64(c.TypeCount-before-firstAllocation), 10)
	if skipAllocation {
		firstAlloc = "skip"
		repeatAlloc = "skip"
	}
	conditionalOracleEmit(lines, "dispatched.alloc", firstAlloc)
	conditionalOracleEmit(lines, "dispatched.repeatAlloc", repeatAlloc)
	conditionalOracleEmit(lines, "dispatched.flags", strconv.FormatUint(uint64(first.flags), 10))
	conditionalOracleEmit(lines, "dispatched.type", conditionalOracleDescribeType(first, c, 0))
	conditionalOracleEmit(lines, "dispatched.alias", conditionalOracleDescribeAlias(first.alias, c, 0))
	conditionalOracleEmit(lines, "dispatched.root", conditionalOracleDescribeRoot(first, c))
	conditionalOracleEmit(lines, "declared.cacheAfter", conditionalOracleDescribeCache(declared))
	conditionalOracleEmitBranches(c, first, lines, skipAllocation)
}

func conditionalOracleExecuteInfer(c *Checker, file *ast.SourceFile, conditionalNode *ast.Node, lines *[]string) {
	inferNode := conditionalOracleFindFirst(file.AsNode(), ast.KindInferType)
	parameters := c.getInferTypeParameters(conditionalNode)
	conditionalOracleEmit(lines, "infer.parameterCount", strconv.Itoa(len(parameters)))
	for index, parameter := range parameters {
		conditionalOracleEmit(lines, "infer.parameter."+strconv.Itoa(index), conditionalOracleDescribeType(parameter, c, 0))
	}
	before := c.TypeCount
	first := c.getTypeFromInferTypeNode(inferNode)
	second := c.getTypeFromInferTypeNode(inferNode)
	conditionalOracleEmit(lines, "infer.type", conditionalOracleDescribeType(first, c, 0))
	conditionalOracleEmit(lines, "infer.flags", strconv.FormatUint(uint64(first.flags), 10))
	conditionalOracleEmit(lines, "infer.identity", conditionalOracleBool(first == second))
	conditionalOracleEmit(lines, "infer.alloc", strconv.FormatUint(uint64(c.TypeCount-before), 10))
}

// RunTSCSConditionalTypesOracle executes conditional-type checks against the
// pinned Go checker and writes the shared observation format.
func RunTSCSConditionalTypesOracle(input io.Reader, output io.Writer) error {
	var requests []conditionalOracleRequest
	if err := json.NewDecoder(input).Decode(&requests); err != nil {
		return fmt.Errorf("decode conditional requests: %w", err)
	}
	writer := bufio.NewWriter(output)
	lines := make([]string, 0, len(requests)*24)
	for _, request := range requests {
		file := conditionalOracleParseAndBind(request.Source)
		conditionalNode := conditionalOracleFindFirst(file.AsNode(), ast.KindConditionalType)
		c := conditionalOracleNewChecker(file)
		conditionalOracleEmit(&lines, "case", request.Name)
		switch request.Operation {
		case "resolve":
			conditionalOracleExecuteResolve(c, conditionalNode, &lines)
		case "instantiate":
			conditionalOracleExecuteInstantiate(c, conditionalNode, request, &lines)
		case "dispatch":
			conditionalOracleExecuteDispatch(c, file, conditionalNode, request, &lines)
		case "infer":
			conditionalOracleExecuteInfer(c, file, conditionalNode, &lines)
		default:
			return fmt.Errorf("unknown conditional oracle operation: %s", request.Operation)
		}
	}
	for _, line := range lines {
		if _, err := fmt.Fprintln(writer, line); err != nil {
			return err
		}
	}
	return writer.Flush()
}
