// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go,
// checker/types.go, checker/mapper.go, checker/relater.go,
// parser/parser.go, binder/binder.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: read-only-upstream Go overlay oracle for the
// independent Checker/MappedTypes slice. It calls upstream mapped-type
// construction, member resolution, modifier queries, keyof, and instantiation
// on real parsed and bound TypeScript sources.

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

type mappedOracleRequest struct {
	Name                       string `json:"name"`
	Source                     string `json:"source"`
	Operation                  string `json:"operation"`
	TargetAlias                string `json:"targetAlias"`
	StrictNullChecks           bool   `json:"strictNullChecks"`
	ExactOptionalPropertyTypes bool   `json:"exactOptionalPropertyTypes"`
}

func mappedOracleNewChecker(file *ast.SourceFile, strictNullChecks, exactOptionalPropertyTypes bool) *Checker {
	c := &Checker{
		strictNullChecks:           strictNullChecks,
		exactOptionalPropertyTypes: exactOptionalPropertyTypes,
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
	if exactOptionalPropertyTypes {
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
	c.stringOrNumberType = c.getUnionType([]*Type{c.stringType, c.numberType})
	c.stringNumberSymbolType = c.getUnionType([]*Type{c.stringType, c.numberType, c.esSymbolType})
	c.numericStringType = c.getTemplateLiteralType([]string{"", ""}, []*Type{c.numberType})
	c.unresolvedSymbols = make(map[string]*ast.Symbol)
	c.errorTypes = make(map[CacheHashKey]*Type)
	c.moduleSymbols = make(map[*ast.Node]*ast.Symbol)
	c.propertiesTypes = make(map[PropertiesTypesKey]*Type)
	c.indexedAccessTypes = make(map[CacheHashKey]*Type)
	c.patternForType = make(map[*Type]*ast.Node)
	c.contextFreeTypes = make(map[*ast.Node]*Type)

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
	mappedOracleInitializeArrayTarget(c, c.globalArrayType)
	c.globalReadonlyArrayType = c.newObjectType(ObjectFlagsInterface, nil)
	mappedOracleInitializeArrayTarget(c, c.globalReadonlyArrayType)
	emptyObject := c.newObjectType(ObjectFlagsAnonymous, nil)
	c.setStructuredTypeMembers(emptyObject, ast.NewSymbolTable(), nil, nil, nil)
	c.emptyObjectType = emptyObject
	c.globalStringType = emptyObject
	c.globalNumberType = emptyObject
	c.globalBooleanType = emptyObject
	c.getGlobalESSymbolType = func() *Type { return emptyObject }
	c.getGlobalBigIntType = func() *Type { return emptyObject }
	return c
}

func mappedOracleInitializeArrayTarget(c *Checker, target *Type) {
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

func mappedOracleParseAndBind(source string) *ast.SourceFile {
	filePath := tspath.RootedFilePathFromNormalized("/oracle/mapped.ts")
	file := parser.ParseSourceFile(ast.SourceFileParseOptions{
		FileName: filePath,
		PathKey:  tspath.CaseSensitive.PathKey(filePath.AsPath()),
	}, source, core.ScriptKindTS)
	binder.BindSourceFile(file)
	return file
}

func mappedOracleFindFirst(root *ast.Node, kind ast.Kind) *ast.Node {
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

func mappedOracleFindAlias(root *ast.Node, name string) *ast.Node {
	var found *ast.Node
	var visit func(*ast.Node) bool
	visit = func(node *ast.Node) bool {
		if node.Kind == ast.KindTypeAliasDeclaration && node.Name().Text() == name {
			found = node
			return true
		}
		return node.ForEachChild(visit)
	}
	root.ForEachChild(visit)
	if found == nil {
		panic("fixture has no type alias " + name)
	}
	return found
}

func mappedOracleBool(value bool) string {
	if value {
		return "true"
	}
	return "false"
}

func mappedOracleEmit(lines *[]string, key, value string) {
	*lines = append(*lines, key+"\t"+value)
}

func mappedOracleDescribeAlias(alias *TypeAlias, c *Checker, depth int) string {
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
				parts[index] = mappedOracleDescribeType(argument, c, depth+1)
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

func mappedOracleDescribeType(t *Type, c *Checker, depth int) string {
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
	case t == c.missingType:
		shape = "missing"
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
				parts = append(parts, mappedOracleDescribeType(member, c, depth+1))
			}
			shape = "union[" + strings.Join(parts, ",") + "]"
		}
	case flags&TypeFlagsIntersection != 0:
		if depth >= 4 {
			shape = "<depth>"
		} else {
			parts := make([]string, 0, len(t.Types()))
			for _, member := range t.Types() {
				parts = append(parts, mappedOracleDescribeType(member, c, depth+1))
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
			constraint = mappedOracleDescribeType(parameter.constraint, c, depth+1)
		}
		shape = "tp:" + name + ":d" + mappedOracleBool(parameter.isDistributed) +
			":this" + mappedOracleBool(parameter.isThisType) + ":c=" + constraint
	case flags&TypeFlagsIndex != 0:
		if depth >= 4 {
			shape = "index:<depth>"
		} else {
			index := t.AsIndexType()
			shape = "index[" + strconv.FormatUint(uint64(index.indexFlags), 10) + "](" +
				mappedOracleDescribeType(index.target, c, depth+1) + ")"
		}
	case flags&TypeFlagsIndexedAccess != 0:
		if depth >= 4 {
			shape = "<depth>"
		} else {
			indexed := t.AsIndexedAccessType()
			shape = "indexed[" + strconv.FormatUint(uint64(indexed.accessFlags), 10) + "](" +
				mappedOracleDescribeType(indexed.objectType, c, depth+1) + "," +
				mappedOracleDescribeType(indexed.indexType, c, depth+1) + ")"
		}
	case flags&TypeFlagsConditional != 0:
		shape = "conditional:" + strconv.FormatUint(uint64(t.objectFlags), 10)
	case c.isArrayType(t):
		if depth >= 4 {
			shape = "<depth>"
		} else {
			prefix := "array"
			if c.isReadonlyArrayType(t) {
				prefix = "readonly-array"
			}
			shape = prefix + "[" + mappedOracleDescribeType(c.getElementTypeOfArrayType(t), c, depth+1) + "]"
		}
	case isTupleType(t):
		if depth >= 4 {
			shape = "<depth>"
		} else {
			prefix := "tupleM"
			target := t.TargetTupleType()
			if target.readonly {
				prefix = "tupleR"
			}
			elements := c.getElementTypes(t)
			parts := make([]string, 0, len(elements))
			for index, member := range elements {
				var flags ElementFlags
				if index < len(target.elementInfos) {
					flags = target.elementInfos[index].flags
				}
				parts = append(parts, mappedOracleDescribeTupleElementFlag(flags)+":"+mappedOracleDescribeType(member, c, depth+1))
			}
			shape = prefix + "[" + strings.Join(parts, ",") + "]"
		}
	case flags&TypeFlagsObject != 0:
		shape = "object:" + strconv.FormatUint(uint64(t.objectFlags), 10)
	default:
		shape = "flags:" + strconv.FormatUint(uint64(flags), 10)
	}
	if t.alias != nil {
		shape += "@" + mappedOracleDescribeAlias(t.alias, c, depth+1)
	}
	return shape
}

func mappedOracleDescribeTupleElementFlag(flags ElementFlags) string {
	if flags&ElementFlagsVariadic != 0 {
		return "V"
	}
	if flags&ElementFlagsRest != 0 {
		return "S"
	}
	if flags&ElementFlagsOptional != 0 {
		return "O"
	}
	if flags&ElementFlagsRequired != 0 {
		return "R"
	}
	return "0"
}

func mappedOracleEmitState(lines *[]string, prefix string, c *Checker, t *Type) {
	mappedOracleEmit(lines, prefix+".desc", mappedOracleDescribeType(t, c, 0))
	mappedOracleEmit(lines, prefix+".flags", strconv.FormatUint(uint64(t.flags), 10))
	mappedOracleEmit(lines, prefix+".objectFlags", strconv.FormatUint(uint64(t.objectFlags), 10))
	mappedOracleEmit(lines, prefix+".alias", mappedOracleDescribeAlias(t.alias, c, 0))
	if t.objectFlags&ObjectFlagsMapped == 0 {
		mappedOracleEmit(lines, prefix+".mapped", "false")
		if isTupleType(t) {
			mappedOracleEmit(lines, prefix+".indexType", "skip")
		} else {
			mappedOracleEmit(lines, prefix+".indexType", mappedOracleDescribeType(c.getIndexType(t), c, 0))
		}
		return
	}
	mappedOracleEmit(lines, prefix+".mapped", "true")
	mappedOracleEmit(lines, prefix+".containsError", mappedOracleBool(t.AsMappedType().containsError))
	mappedOracleEmit(lines, prefix+".constraint", mappedOracleDescribeType(c.getConstraintTypeFromMappedType(t), c, 0))
	mappedOracleEmit(lines, prefix+".nameType", mappedOracleDescribeType(c.getNameTypeFromMappedType(t), c, 0))
	mappedOracleEmit(lines, prefix+".template", mappedOracleDescribeType(c.getTemplateTypeFromMappedType(t), c, 0))
	mappedOracleEmit(lines, prefix+".modifiers", strconv.FormatUint(uint64(getMappedTypeModifiers(t)), 10))
	mappedOracleEmit(lines, prefix+".optionality", strconv.Itoa(getMappedTypeOptionality(t)))
	mappedOracleEmit(lines, prefix+".combinedOptionality", strconv.Itoa(c.getCombinedMappedTypeOptionality(t)))
	mappedOracleEmit(lines, prefix+".partial", mappedOracleBool(isPartialMappedType(t)))
	mappedOracleEmit(lines, prefix+".nameKind", strconv.Itoa(int(c.getMappedTypeNameTypeKind(t))))
	mappedOracleEmit(lines, prefix+".homomorphic", mappedOracleDescribeType(c.getHomomorphicTypeVariable(t), c, 0))
	mappedOracleEmit(lines, prefix+".generic", mappedOracleBool(c.isGenericMappedType(t)))
	mappedOracleEmit(lines, prefix+".genericType", mappedOracleBool(c.isGenericType(t)))
	mappedOracleEmit(lines, prefix+".apparentType", mappedOracleDescribeType(c.getApparentTypeOfMappedType(t), c, 0))
	mappedOracleEmit(lines, prefix+".indexType", mappedOracleDescribeType(c.getIndexType(t), c, 0))
}

func mappedOracleEmitMembers(lines *[]string, prefix string, c *Checker, t *Type) {
	properties := c.getPropertiesOfObjectType(t)
	names := make([]string, len(properties))
	for index, prop := range properties {
		names[index] = prop.Name()
	}
	mappedOracleEmit(lines, prefix+".members.count", strconv.Itoa(len(properties)))
	mappedOracleEmit(lines, prefix+".members.names", strings.Join(names, ","))
	for index, prop := range properties {
		p := prefix + ".member." + prop.Name()
		valueLinks := c.valueSymbolLinks.Get(prop)
		mappedLinks := c.mappedSymbolLinks.Get(prop)
		propType := c.getTypeOfMappedSymbol(prop)
		repeatType := c.getTypeOfMappedSymbol(prop)
		origin := "-"
		if mappedLinks.syntheticOrigin != nil {
			origin = mappedLinks.syntheticOrigin.Name()
		}
		mappedOracleEmit(lines, p+".flags", strconv.FormatUint(uint64(prop.Flags()), 10))
		mappedOracleEmit(lines, p+".checkFlags", strconv.FormatUint(uint64(prop.CheckFlags()), 10))
		mappedOracleEmit(lines, p+".type", mappedOracleDescribeType(propType, c, 0))
		mappedOracleEmit(lines, p+".typeIdentity", mappedOracleBool(propType == repeatType))
		mappedOracleEmit(lines, p+".nameType", mappedOracleDescribeType(valueLinks.getNameType(), c, 0))
		mappedOracleEmit(lines, p+".keyType", mappedOracleDescribeType(mappedLinks.keyType, c, 0))
		mappedOracleEmit(lines, p+".containing", mappedOracleBool(valueLinks.getContainingType() == t))
		mappedOracleEmit(lines, p+".origin", origin)
		mappedOracleEmit(lines, p+".declarations", strconv.Itoa(len(prop.Declarations())))
		_ = index
	}
	repeat := c.getPropertiesOfObjectType(t)
	stable := len(repeat) == len(properties) && (len(properties) == 0 || repeat[0] == properties[0])
	mappedOracleEmit(lines, prefix+".members.stable", mappedOracleBool(stable))
	indexInfos := c.getIndexInfosOfStructuredType(t)
	mappedOracleEmit(lines, prefix+".index.count", strconv.Itoa(len(indexInfos)))
	for index, info := range indexInfos {
		p := prefix + ".index." + strconv.Itoa(index)
		mappedOracleEmit(lines, p+".key", mappedOracleDescribeType(info.keyType, c, 0))
		mappedOracleEmit(lines, p+".value", mappedOracleDescribeType(info.valueType, c, 0))
		mappedOracleEmit(lines, p+".readonly", mappedOracleBool(info.isReadonly))
	}
}

func mappedOracleExecuteResolve(request mappedOracleRequest, lines *[]string) {
	file := mappedOracleParseAndBind(request.Source)
	mappedNode := mappedOracleFindFirst(file.AsNode(), ast.KindMappedType)
	c := mappedOracleNewChecker(file, request.StrictNullChecks, request.ExactOptionalPropertyTypes)
	first := c.getTypeFromTypeNode(mappedNode)
	second := c.getTypeFromTypeNode(mappedNode)
	mappedOracleEmit(lines, "resolve.nodeIdentity", mappedOracleBool(first == second))
	mappedOracleEmit(lines, "resolve.span", strconv.Itoa(mappedNode.Pos())+"-"+strconv.Itoa(mappedNode.End()))
	mappedOracleEmitState(lines, "resolve", c, first)
	c.resolveMappedTypeMembers(first)
	c.resolveMappedTypeMembers(first)
	mappedOracleEmitMembers(lines, "resolve", c, first)
	mappedOracleEmitDiagnostics(lines, "resolve", c)
}

func mappedOracleExecuteInstantiate(request mappedOracleRequest, lines *[]string) {
	file := mappedOracleParseAndBind(request.Source)
	mappedNode := mappedOracleFindFirst(file.AsNode(), ast.KindMappedType)
	c := mappedOracleNewChecker(file, request.StrictNullChecks, request.ExactOptionalPropertyTypes)
	mapped := c.getTypeFromTypeNode(mappedNode)
	targetParts := strings.Split(request.TargetAlias, "+")
	targets := make([]*Type, len(targetParts))
	for index, part := range targetParts {
		targets[index] = mappedOracleResolveTarget(c, file, part)
	}
	outer := mapped.Alias().TypeArguments()
	first := c.getObjectTypeInstantiation(mapped, newTypeMapper(outer, targets), nil)
	second := c.getObjectTypeInstantiation(mapped, newTypeMapper(outer, targets), nil)
	mappedOracleEmit(lines, "instantiate.identity", mappedOracleBool(first == second))
	mappedOracleEmitState(lines, "instantiate", c, first)
	if first.objectFlags&ObjectFlagsMapped != 0 {
		c.resolveMappedTypeMembers(first)
		mappedOracleEmitMembers(lines, "instantiate", c, first)
	} else {
		mappedOracleEmit(lines, "instantiate.members.skipped", "true")
	}
	mappedOracleEmitDiagnostics(lines, "instantiate", c)
}

func mappedOracleEmitDiagnostics(lines *[]string, prefix string, c *Checker) {
	diagnostics := c.diagnostics.GetDiagnostics()
	mappedOracleEmit(lines, prefix+".diagnostics.count", strconv.Itoa(len(diagnostics)))
	for index, diagnostic := range diagnostics {
		p := prefix + ".diagnostic." + strconv.Itoa(index)
		mappedOracleEmit(lines, p+".code", strconv.FormatInt(int64(diagnostic.Code()), 10))
		mappedOracleEmit(lines, p+".category", strconv.Itoa(int(diagnostic.Category())))
		mappedOracleEmit(lines, p+".pos", strconv.Itoa(diagnostic.Pos()))
		mappedOracleEmit(lines, p+".end", strconv.Itoa(diagnostic.End()))
		mappedOracleEmit(lines, p+".message", diagnostic.String())
	}
}

func mappedOracleResolveTarget(c *Checker, file *ast.SourceFile, target string) *Type {
	switch target {
	case "number":
		return c.numberType
	case "@array:string":
		return c.createArrayType(c.stringType)
	case "@tuple:string,number":
		return c.createTupleType([]*Type{c.stringType, c.numberType})
	case "@tuple-opt:string,number?":
		return c.createTupleTypeEx(
			[]*Type{c.stringType, c.numberType},
			[]TupleElementInfo{{flags: ElementFlagsRequired}, {flags: ElementFlagsOptional}},
			false,
		)
	}
	targetAlias := mappedOracleFindAlias(file.AsNode(), target)
	return c.getTypeFromTypeNode(targetAlias.Type())
}

// RunTSCSMappedTypesOracle executes mapped-type operations against the real
// upstream checker and writes deterministic key/value observations.
func RunTSCSMappedTypesOracle(input io.Reader, output io.Writer) error {
	var requests []mappedOracleRequest
	if err := json.NewDecoder(input).Decode(&requests); err != nil {
		return err
	}
	var lines []string
	for _, request := range requests {
		lines = append(lines, "case\t"+request.Name)
		switch request.Operation {
		case "resolve":
			mappedOracleExecuteResolve(request, &lines)
		case "instantiate":
			mappedOracleExecuteInstantiate(request, &lines)
		default:
			return fmt.Errorf("unknown mapped oracle operation %q", request.Operation)
		}
	}
	w := bufio.NewWriter(output)
	for _, line := range lines {
		if _, err := fmt.Fprintln(w, line); err != nil {
			return err
		}
	}
	return w.Flush()
}
