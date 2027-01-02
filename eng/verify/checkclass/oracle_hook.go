// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go and
// .reference/TypeScript/tsc/internal/checker/grammarchecks.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: read-only-upstream Go overlay oracle for the
// independent Checker/ClassChecking slice. It invokes the real upstream class
// checks and serializes diagnostics and class type/member observations for
// comparison with the C# slice. The upstream tree is never modified.

package checker

import (
	"bufio"
	"encoding/base64"
	"encoding/json"
	"fmt"
	"io"
	"strconv"
	"strings"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/binder"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/diagnostics"
	"github.com/microsoft/TypeScript/tsc/internal/jsnum"
	"github.com/microsoft/TypeScript/tsc/internal/parser"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
)

type classOracleCase struct {
	Name                          string `json:"name"`
	Source                        string `json:"source"`
	Operation                     string `json:"operation"`
	TargetKind                    int    `json:"targetKind"`
	NodeIndex                     int    `json:"nodeIndex"`
	Target                        int    `json:"target"`
	Module                        int    `json:"module"`
	Format                        int    `json:"format"`
	StrictNullChecks              bool   `json:"strictNullChecks"`
	StrictPropertyInitialization  bool   `json:"strictPropertyInitialization"`
	NoImplicitAny                 bool   `json:"noImplicitAny"`
	NoImplicitOverride            bool   `json:"noImplicitOverride"`
	LegacyDecorators              bool   `json:"legacyDecorators"`
}

type classOracleProgram struct {
	Program
	options  *core.CompilerOptions
	format   core.ModuleKind
	metadata ast.SourceFileMetaData
}

func (p *classOracleProgram) GetEmitModuleFormatOfFile(ast.HasFileName) core.ModuleKind {
	return p.format
}

func (p *classOracleProgram) GetSourceFileMetaData(tspath.PathKey) ast.SourceFileMetaData {
	return p.metadata
}

func (p *classOracleProgram) Options() *core.CompilerOptions {
	return p.options
}

func classOracleB64(value string) string {
	return base64.StdEncoding.EncodeToString([]byte(value))
}

func classOracleBool(value bool) string {
	if value {
		return "1"
	}
	return "0"
}

func classOracleFormatDiagnostic(prefix, index string, d *ast.Diagnostic, parent *ast.Diagnostic) string {
	args := ""
	if values := d.MessageArgs(); len(values) > 0 {
		args = strings.Join(values, "\x1f")
	}
	file := "0"
	if d.File() != nil {
		file = "1"
	}
	related := "-"
	if parent == nil {
		related = strconv.Itoa(len(d.RelatedInformation()))
	}
	return strings.Join([]string{
		prefix,
		index,
		file,
		strconv.Itoa(d.Pos()),
		strconv.Itoa(d.End()),
		strconv.FormatInt(int64(d.Code()), 10),
		strconv.Itoa(int(d.Category())),
		classOracleB64(string(d.MessageKey())),
		classOracleB64(args),
		classOracleBool(d.SkippedOnNoEmit()),
		classOracleBool(d.ReportsUnnecessary()),
		classOracleBool(d.ReportsDeprecated()),
		related,
	}, "\t")
}

func classOracleAppendDiagnostics(lines *[]string, prefix string, diags []*ast.Diagnostic) {
	for index, d := range diags {
		indexText := strconv.Itoa(index)
		*lines = append(*lines, classOracleFormatDiagnostic(prefix, indexText, d, nil))
		for relatedIndex, related := range d.RelatedInformation() {
			*lines = append(*lines, classOracleFormatDiagnostic(
				prefix+".related",
				indexText+"."+strconv.Itoa(relatedIndex),
				related,
				d,
			))
		}
	}
}

func newClassOracleChecker(req classOracleCase, file *ast.SourceFile) *Checker {
	target := core.ScriptTarget(req.Target)
	module := core.ModuleKind(req.Module)
	options := &core.CompilerOptions{
		Target:                       target,
		Module:                       module,
		StrictNullChecks:             core.TSFalse,
		StrictPropertyInitialization: core.TSFalse,
		NoImplicitAny:                core.TSFalse,
		NoImplicitOverride:           core.TSFalse,
	}
	if req.StrictNullChecks {
		options.StrictNullChecks = core.TSTrue
	}
	if req.StrictPropertyInitialization {
		options.StrictPropertyInitialization = core.TSTrue
	}
	if req.NoImplicitAny {
		options.NoImplicitAny = core.TSTrue
	}
	if req.NoImplicitOverride {
		options.NoImplicitOverride = core.TSTrue
	}

	c := &Checker{
		languageVersion:              target,
		moduleKind:                   module,
		legacyDecorators:             req.LegacyDecorators,
		strictNullChecks:             req.StrictNullChecks,
		strictPropertyInitialization: req.StrictPropertyInitialization,
		noImplicitAny:                req.NoImplicitAny,
		exactOptionalPropertyTypes:   false,
		useUnknownInCatchVariables:   false,
		compilerOptions:              options,
		factory:                      *ast.NewNodeFactory(ast.NodeFactoryHooks{}),
	}
	c.program = &classOracleProgram{
		options:  options,
		format:   core.ModuleKind(req.Format),
		metadata: ast.SourceFileMetaData{ImpliedNodeFormat: core.ModuleKind(req.Format)},
	}
	classOracleInitializePrimitives(c)
	c.globals = ast.NewSymbolTable()
	c.errorTypes = make(map[CacheHashKey]*Type)
	c.unresolvedSymbols = make(map[string]*ast.Symbol)
	c.unknownSymbol = c.newSymbol(ast.SymbolFlagsProperty, "unknown")
	c.valueSymbolLinks.Get(c.unknownSymbol).resolvedType = c.errorType
	c.getGlobalESSymbolConstructorTypeSymbolOrNil = func() *ast.Symbol { return nil }
	c.compareSymbols = c.compareSymbolsWorker
	c.compareSymbolChains = c.compareSymbolChainsWorker
	c.couldContainTypeVariables = c.couldContainTypeVariablesWorker
	c.markNodeAssignments = c.markNodeAssignmentsWorker
	c.compareTypesAssignable = c.compareTypesAssignableWorker
	c.isStringIndexSignatureOnlyType = c.isStringIndexSignatureOnlyTypeWorker
	c.isPrimitiveOrObjectOrEmptyType = func(t *Type) bool {
		return t.flags&(TypeFlagsPrimitive|TypeFlagsNonPrimitive) != 0 || c.IsEmptyAnonymousObjectType(t)
	}
	resolver := c.createNameResolver()
	resolver.OnFailedToResolveSymbol = func(location *ast.Node, name string, meaning ast.SymbolFlags, message *diagnostics.Message) {
		_ = meaning
		if location != nil && message != nil {
			c.error(location, message, name)
		}
	}
	c.resolveName = resolver.Resolve
	if !ast.IsExternalOrCommonJSModule(file) && file.Locals != nil {
		for _, symbol := range file.Locals.All() {
			c.mergeGlobalSymbol(symbol)
		}
	}
	return c
}

func classOracleInitializePrimitives(c *Checker) {
	c.stringLiteralTypes = make(map[string]*Type)
	c.numberLiteralTypes = make(map[jsnum.Number]*Type)
	c.bigintLiteralTypes = make(map[jsnum.PseudoBigInt]*Type)
	c.enumLiteralTypes = make(map[EnumLiteralKey]*Type)
	c.enumNaNLiteralTypes = make(map[*ast.Symbol]*Type)
	c.indexedAccessTypes = make(map[CacheHashKey]*Type)
	c.templateLiteralTypes = make(map[CacheHashKey]*Type)
	c.stringMappingTypes = make(map[StringMappingKey]*Type)
	c.uniqueESSymbolTypes = make(map[*ast.Symbol]*Type)
	c.thisExpandoKinds = make(map[*ast.Symbol]thisAssignmentDeclarationKind)
	c.thisExpandoLocations = make(map[*ast.Symbol]*ast.Node)
	c.subtypeReductionCache = make(map[CacheHashKey][]*Type)
	c.cachedTypes = make(map[CachedTypeKey]*Type)
	c.cachedSignatures = make(map[CachedSignatureKey]*Signature)
	c.undefinedProperties = make(map[*ast.Symbol]*ast.Symbol)
	c.narrowedTypes = make(map[NarrowedTypeKey]*Type)
	c.assignmentReducedTypes = make(map[AssignmentReducedKey]*Type)
	c.discriminatedContextualTypes = make(map[DiscriminatedContextualTypeKey]*Type)
	c.instantiationExpressionTypes = make(map[InstantiationExpressionKey]*Type)
	c.substitutionTypes = make(map[SubstitutionTypeKey]*Type)
	c.reverseMappedCache = make(map[ReverseMappedTypeKey]*Type)
	c.reverseHomomorphicMappedCache = make(map[ReverseMappedTypeKey]*Type)
	c.iterationTypesCache = make(map[IterationTypesKey]IterationTypes)
	c.moduleSymbols = make(map[*ast.Node]*ast.Symbol)
	c.tupleTypes = make(map[CacheHashKey]*Type)
	c.unionTypes = make(map[CacheHashKey]*Type)
	c.unionOfUnionTypes = make(map[UnionOfUnionKey]*Type)
	c.intersectionTypes = make(map[CacheHashKey]*Type)
	c.propertiesTypes = make(map[PropertiesTypesKey]*Type)
	c.patternForType = make(map[*Type]*ast.Node)
	c.contextFreeTypes = make(map[*ast.Node]*Type)
	c.flowLoopCache = make(map[FlowLoopKey]*Type)
	c.flowNodeReachable = make(map[*ast.FlowNode]bool)
	c.flowNodePostSuper = make(map[*ast.FlowNode]bool)
	c.enumRelation = make(map[EnumRelationKey]RelationComparisonResult)
	c.moduleImportAttributesTypes = make(map[*ast.Symbol]*Type)
	c.cachedArgumentsReferenced = make(map[*ast.Node]bool)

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
	// Minimal global stubs mirror the standalone C# verifier. No lib files are loaded.
	c.globalObjectType = c.anyType
	c.globalFunctionType = c.anyType
	c.globalCallableFunctionType = c.anyType
	c.globalNewableFunctionType = c.anyType
	c.globalStringType = c.anyType
	c.globalNumberType = c.anyType
	c.globalBooleanType = c.anyType
	c.globalRegExpType = c.anyType
	c.globalThisType = c.anyType
	c.anyArrayType = c.anyType
	c.autoArrayType = c.anyType
	c.anyReadonlyArrayType = c.anyType
	c.getGlobalESSymbolType = func() *Type { return c.anyType }
	c.getGlobalBigIntType = func() *Type { return c.anyType }
	c.getGlobalIterableType = func() *Type { return nil }
	c.getGlobalIterableIteratorType = func() *Type { return nil }
	c.getGlobalAsyncIterableType = func() *Type { return nil }
	c.getGlobalAsyncIterableIteratorType = func() *Type { return nil }
	c.anyBaseTypeIndexInfo = &IndexInfo{keyType: c.stringType, valueType: c.anyType, isReadonly: false}
	c.emptyObjectType = c.newAnonymousType(nil, nil, nil, nil, nil)
	c.emptyJsxObjectType = c.newAnonymousType(nil, nil, nil, nil, nil)
	c.emptyFreshJsxObjectType = c.newAnonymousType(nil, nil, nil, nil, nil)
	c.emptyTypeLiteralType = c.newAnonymousType(c.newSymbol(ast.SymbolFlagsTypeLiteral, ast.InternalSymbolNameType), nil, nil, nil, nil)
	c.unknownEmptyObjectType = c.newAnonymousType(nil, nil, nil, nil, nil)
	c.unknownUnionType = c.createUnknownUnionType()
	c.emptyGenericType = c.newAnonymousType(nil, nil, nil, nil, nil)
	c.emptyGenericType.AsObjectType().instantiations = make(map[CacheHashKey]*Type)
	c.noConstraintType = c.newAnonymousType(nil, nil, nil, nil, nil)
	c.circularConstraintType = c.newAnonymousType(nil, nil, nil, nil, nil)
	c.resolvingDefaultType = c.newAnonymousType(nil, nil, nil, nil, nil)
	c.enumNumberIndexInfo = &IndexInfo{keyType: c.numberType, valueType: c.stringType, isReadonly: true}
	c.subtypeRelation = &Relation{}
	c.strictSubtypeRelation = &Relation{}
	c.assignableRelation = &Relation{}
	c.comparableRelation = &Relation{}
	c.identityRelation = &Relation{}
}

func classOracleFindNode(file *ast.SourceFile, kind ast.Kind, wanted int) (*ast.Node, error) {
	if kind == ast.KindSourceFile {
		if wanted != 0 {
			return nil, fmt.Errorf("only one SourceFile root exists")
		}
		return file.AsNode(), nil
	}
	var found *ast.Node
	seen := 0
	var visit func(*ast.Node) bool
	visit = func(node *ast.Node) bool {
		if node.Kind == kind && seen == wanted {
			found = node
			return true
		}
		if node.Kind == kind {
			seen++
		}
		return node.ForEachChild(visit)
	}
	file.ForEachChild(visit)
	if found == nil {
		return nil, fmt.Errorf("no node of kind %s at index %d", kind.String(), wanted)
	}
	return found, nil
}

func classOracleDescribeType(c *Checker, t *Type) string {
	if t == nil {
		return "<null>"
	}
	if t.flags&TypeFlagsUnion != 0 {
		parts := make([]string, 0, len(t.Types()))
		for _, part := range t.Types() {
			parts = append(parts, classOracleDescribeType(c, part))
		}
		return strings.Join(parts, " | ")
	}
	if t.flags&TypeFlagsIntersection != 0 {
		parts := make([]string, 0, len(t.Types()))
		for _, part := range t.Types() {
			parts = append(parts, classOracleDescribeType(c, part))
		}
		return strings.Join(parts, " & ")
	}
	if t.flags&TypeFlagsTypeParameter != 0 {
		if t.AsTypeParameter().isThisType {
			return "this"
		}
		if symbol := t.Symbol(); symbol != nil {
			return symbol.Name()
		}
		return ""
	}
	if t.flags&TypeFlagsObject != 0 {
		symbol := t.Symbol()
		if t.objectFlags&ObjectFlagsAnonymous != 0 && symbol != nil && symbol.Flags()&ast.SymbolFlagsClass != 0 {
			return "typeof " + symbol.Name()
		}
		if t.objectFlags&(ObjectFlagsClassOrInterface|ObjectFlagsReference) != 0 && symbol != nil && symbol.Flags()&(ast.SymbolFlagsClass|ast.SymbolFlagsInterface) != 0 {
			target := t
			if t.objectFlags&ObjectFlagsReference != 0 && t.Target() != nil {
				target = t.Target()
			}
			var typeParameters []*Type
			if interfaceType := target.AsInterfaceType(); interfaceType != nil {
				typeParameters = interfaceType.TypeParameters()
			}
			if len(typeParameters) == 0 {
				return symbol.Name()
			}
			typeArguments := c.getTypeArguments(t)
			if len(typeArguments) >= len(typeParameters) {
				parts := make([]string, len(typeParameters))
				for index := range typeParameters {
					parts[index] = classOracleDescribeType(c, typeArguments[index])
				}
				return symbol.Name() + "<" + strings.Join(parts, ", ") + ">"
			}
			return symbol.Name()
		}
	}
	switch {
	case t.flags&TypeFlagsAny != 0:
		return "any"
	case t.flags&TypeFlagsUnknown != 0:
		return "unknown"
	case t.flags&TypeFlagsString != 0:
		return "string"
	case t.flags&TypeFlagsNumber != 0:
		return "number"
	case t.flags&TypeFlagsBigInt != 0:
		return "bigint"
	case t.flags&TypeFlagsBoolean != 0:
		return "boolean"
	case t.flags&TypeFlagsBooleanLiteral != 0:
		if getBooleanLiteralValue(t) {
			return "true"
		}
		return "false"
	case t.flags&TypeFlagsESSymbol != 0:
		return "symbol"
	case t.flags&TypeFlagsVoid != 0:
		return "void"
	case t.flags&TypeFlagsUndefined != 0:
		return "undefined"
	case t.flags&TypeFlagsNull != 0:
		return "null"
	case t.flags&TypeFlagsNever != 0:
		return "never"
	case t.flags&TypeFlagsNonPrimitive != 0:
		return "object"
	case t.flags&TypeFlagsStringLiteral != 0:
		return `"` + getStringLiteralValue(t) + `"`
	case t.flags&TypeFlagsNumberLiteral != 0:
		return getNumberLiteralValue(t).String()
	}
	return c.typeToString(t, nil)
}

func classOracleObserveClass(c *Checker, node *ast.Node, lines *[]string) {
	symbol := node.Symbol()
	classType := c.getDeclaredTypeOfSymbol(symbol)
	instance := classType.AsInterfaceType()
	staticType := c.getTypeOfSymbol(symbol)
	baseTypes := c.getBaseTypes(classType)
	emit := func(key, value string) {
		*lines = append(*lines, key+"\t"+value)
	}
	emit("instance.type", classOracleDescribeType(c, classType))
	emit("instance.kind", strconv.Itoa(int(classType.kind)))
	emit("instance.flags", strconv.FormatUint(uint64(uint32(classType.flags)), 10))
	emit("instance.objectFlags", strconv.FormatUint(uint64(uint32(classType.objectFlags)), 10))
	emit("instance.this", classOracleBool(instance.thisType != nil))
	emit("instance.localTypeParams", strconv.Itoa(len(instance.LocalTypeParameters())))
	emit("bases.count", strconv.Itoa(len(baseTypes)))
	for index, baseType := range baseTypes {
		emit("base."+strconv.Itoa(index), classOracleDescribeType(c, baseType))
	}
	emit("static.type", classOracleDescribeType(c, staticType))
	staticProperties := c.getPropertiesOfType(staticType)
	emit("static.props", strconv.Itoa(len(staticProperties)))
	for index, property := range staticProperties {
		prefix := "static.prop." + strconv.Itoa(index)
		emit(prefix+".name", property.Name())
		emit(prefix+".type", classOracleDescribeType(c, c.getTypeOfSymbol(property)))
	}
	instanceProperties := c.getPropertiesOfType(classType)
	emit("instance.props", strconv.Itoa(len(instanceProperties)))
	for index, property := range instanceProperties {
		prefix := "instance.prop." + strconv.Itoa(index)
		emit(prefix+".name", property.Name())
		emit(prefix+".type", classOracleDescribeType(c, c.getTypeOfSymbol(property)))
	}
	constructors := c.getSignaturesOfType(staticType, SignatureKindConstruct)
	emit("ctors.count", strconv.Itoa(len(constructors)))
	for index, signature := range constructors {
		prefix := "ctor." + strconv.Itoa(index)
		emit(prefix+".flags", strconv.FormatUint(uint64(uint32(signature.Flags())), 10))
		emit(prefix+".minArgs", strconv.Itoa(signature.MinArgumentCount()))
		emit(prefix+".return", classOracleDescribeType(c, c.GetReturnTypeOfSignature(signature)))
		parameters := signature.Parameters()
		emit(prefix+".params", strconv.Itoa(len(parameters)))
		for parameterIndex, parameter := range parameters {
			parameterPrefix := prefix + ".param." + strconv.Itoa(parameterIndex)
			emit(parameterPrefix+".name", parameter.Name())
			emit(parameterPrefix+".type", classOracleDescribeType(c, c.getTypeOfParameter(parameter)))
		}
	}
}

func classOracleExecute(c *Checker, file *ast.SourceFile, node *ast.Node, operation string, lines *[]string) (bool, bool, error) {
	switch operation {
	case "class":
		c.checkClassDeclaration(node)
		return false, false, nil
	case "classLike":
		c.checkClassLikeDeclaration(node)
		return false, false, nil
	case "classGrammar":
		return c.checkGrammarClassLikeDeclaration(node), true, nil
	case "heritageGrammar":
		return c.checkGrammarClassDeclarationHeritageClauses(node, file), true, nil
	case "property":
		c.checkPropertyDeclaration(node)
		return false, false, nil
	case "method":
		c.checkMethodDeclaration(node)
		return false, false, nil
	case "constructor":
		c.checkConstructorDeclaration(node)
		return false, false, nil
	case "accessor":
		c.checkAccessorDeclaration(node)
		return false, false, nil
	case "observeClass":
		c.checkClassLikeDeclaration(node)
		classOracleObserveClass(c, node, lines)
		return false, false, nil
	default:
		return false, false, fmt.Errorf("unknown operation: %s", operation)
	}
}

// RunTSCSCheckClassOracle executes class checks against sources supplied by
// the C# verifier and writes the shared deterministic observation format.
func RunTSCSCheckClassOracle(input io.Reader, output io.Writer) error {
	var cases []classOracleCase
	if err := json.NewDecoder(input).Decode(&cases); err != nil {
		return fmt.Errorf("decode requests: %w", err)
	}
	writer := bufio.NewWriter(output)
	lines := make([]string, 0, len(cases)*12)
	for _, req := range cases {
		lines = append(lines, "case\t"+req.Name)
		file := parser.ParseSourceFile(ast.SourceFileParseOptions{
			FileName: "/oracle/check-class.ts",
			PathKey:  "/oracle/check-class.ts",
		}, req.Source, core.ScriptKindTS)
		binder.BindSourceFile(file)
		node, err := classOracleFindNode(file, ast.Kind(req.TargetKind), req.NodeIndex)
		if err != nil {
			return fmt.Errorf("%s: %w", req.Name, err)
		}
		c := newClassOracleChecker(req, file)
		result, hasResult, err := classOracleExecute(c, file, node, req.Operation, &lines)
		if err != nil {
			return fmt.Errorf("%s: %w", req.Name, err)
		}
		if hasResult {
			lines = append(lines, "return\t"+map[bool]string{true: "true", false: "false"}[result])
		} else {
			lines = append(lines, "return\tvoid")
		}
		classOracleAppendDiagnostics(&lines, "diag", c.diagnostics.GetDiagnostics())
		classOracleAppendDiagnostics(&lines, "suggestion", c.suggestionDiagnostics.GetDiagnostics())
	}
	for _, line := range lines {
		if _, err := fmt.Fprintln(writer, line); err != nil {
			return err
		}
	}
	return writer.Flush()
}
