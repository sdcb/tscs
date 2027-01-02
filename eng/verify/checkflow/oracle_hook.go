// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/flow.go and
// .reference/TypeScript/tsc/internal/binder/binder.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: temporary checker-package overlay used by the TypeScriptCS
// check-flow verifier to run the locked Go parser, Binder, and getFlowTypeOfReference.

package checker

import (
	"encoding/hex"
	"fmt"
	"math"
	"runtime/debug"
	"strings"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/binder"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/evaluator"
	"github.com/microsoft/TypeScript/tsc/internal/jsnum"
	"github.com/microsoft/TypeScript/tsc/internal/parser"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
)

// CheckFlowCase is one complete source fixture sent by the C# verifier.
type CheckFlowCase struct {
	Name          string `json:"name"`
	Strict        bool   `json:"strict"`
	Source        string `json:"source"`
	NoImplicitAny bool   `json:"noImplicitAny"`
	Mode          string `json:"mode"`
}

func initializeCheckFlowOracle(c *Checker, strict bool, noImplicitAny bool) {
	c.strictNullChecks = strict
	c.exactOptionalPropertyTypes = false
	c.noImplicitAny = noImplicitAny
	c.compilerOptions = &core.CompilerOptions{}
	if strict {
		c.compilerOptions.StrictNullChecks = core.TSTrue
	} else {
		c.compilerOptions.StrictNullChecks = core.TSFalse
	}
	if noImplicitAny {
		c.compilerOptions.NoImplicitAny = core.TSTrue
	} else {
		c.compilerOptions.NoImplicitAny = core.TSFalse
	}
	c.stringLiteralTypes = make(map[string]*Type)
	c.numberLiteralTypes = make(map[jsnum.Number]*Type)
	c.bigintLiteralTypes = make(map[jsnum.PseudoBigInt]*Type)
	c.enumLiteralTypes = make(map[EnumLiteralKey]*Type)
	c.enumNaNLiteralTypes = make(map[*ast.Symbol]*Type)
	c.unionTypes = make(map[CacheHashKey]*Type)
	c.unionOfUnionTypes = make(map[UnionOfUnionKey]*Type)
	c.intersectionTypes = make(map[CacheHashKey]*Type)
	c.substitutionTypes = make(map[SubstitutionTypeKey]*Type)
	c.subtypeReductionCache = make(map[CacheHashKey][]*Type)
	c.cachedTypes = make(map[CachedTypeKey]*Type)
	c.contextFreeTypes = make(map[*ast.Node]*Type)
	c.assignmentReducedTypes = make(map[AssignmentReducedKey]*Type)
	c.narrowedTypes = make(map[NarrowedTypeKey]*Type)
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
	arrayTarget := c.newObjectType(ObjectFlagsInterface, c.newSymbol(ast.SymbolFlagsInterface, "Array"))
	arrayTarget.AsObjectType().instantiations = make(map[CacheHashKey]*Type)
	c.globalArrayType = arrayTarget
	c.autoArrayType = c.createArrayType(c.autoType)
	c.anyArrayType = c.createArrayType(c.anyType)
	c.unknownSymbol = ast.NewSymbol()
	c.globals = ast.NewSymbolTable()
	c.argumentsSymbol = c.newSymbol(ast.SymbolFlagsProperty, "arguments")
	c.requireSymbol = c.newSymbol(ast.SymbolFlagsProperty, "require")
	c.resolveName = c.createNameResolver().Resolve
	c.markNodeAssignments = c.markNodeAssignmentsWorker
	c.getGlobalPromiseType = func() *Type { return nil }
	c.getGlobalPromiseTypeChecked = func() *Type { return nil }
	c.getGlobalNonNullableTypeAliasOrNil = func() *ast.Symbol { return nil }
	c.evaluate = evaluator.NewEvaluator(c.evaluateEntity, ast.OEKParentheses)
	c.assignableRelation = &Relation{}
	c.identityRelation = &Relation{}
	c.comparableRelation = &Relation{}
	c.subtypeRelation = &Relation{}
	c.strictSubtypeRelation = &Relation{}
}

func checkFlowBool(value bool) string {
	if value {
		return "true"
	}
	return "false"
}

func describeCheckFlowType(t *Type) string {
	shape := "other"
	switch t.kind {
	case typeKindIntrinsic:
		shape = "intrinsic:" + t.AsIntrinsicType().IntrinsicName()
	case typeKindLiteral:
		literal := t.AsLiteralType()
		fresh := checkFlowBool(isFreshLiteralType(t))
		switch {
		case t.flags&TypeFlagsStringLiteral != 0:
			value, ok := literal.Value().(string)
			if !ok {
				panic("string literal value has unexpected type")
			}
			shape = fmt.Sprintf("string:%s:fresh=%s", strings.ToUpper(hex.EncodeToString([]byte(value))), fresh)
		case t.flags&TypeFlagsNumberLiteral != 0:
			value, ok := literal.Value().(jsnum.Number)
			if !ok {
				panic("number literal value has unexpected type")
			}
			shape = fmt.Sprintf("number:%016X:fresh=%s", math.Float64bits(float64(value)), fresh)
		case t.flags&TypeFlagsBigIntLiteral != 0:
			value, ok := literal.Value().(jsnum.PseudoBigInt)
			if !ok {
				panic("bigint literal value has unexpected type")
			}
			shape = fmt.Sprintf("bigint:%s:%s:fresh=%s", checkFlowBool(value.Negative), value.Base10Value, fresh)
		case t.flags&TypeFlagsBooleanLiteral != 0:
			value, ok := literal.Value().(bool)
			if !ok {
				panic("boolean literal value has unexpected type")
			}
			shape = fmt.Sprintf("boolean:%s:fresh=%s", checkFlowBool(value), fresh)
		default:
			shape = "literal:unknown"
		}
	case typeKindUnion:
		parts := make([]string, 0, len(t.Types()))
		for _, constituent := range t.Types() {
			parts = append(parts, describeCheckFlowType(constituent))
		}
		shape = "union:[" + strings.Join(parts, ",") + "]"
	case typeKindIntersection:
		shape = "intersection"
	}
	return fmt.Sprintf(
		"kind=%d;flags=%d;objectFlags=%d;shape=%s",
		t.kind,
		uint32(t.flags),
		uint32(t.objectFlags),
		shape,
	)
}

func evaluateCheckFlowCase(item CheckFlowCase) (line string, err error) {
	defer func() {
		if recovered := recover(); recovered != nil {
			err = fmt.Errorf("panic: %v\n%s", recovered, debug.Stack())
		}
	}()

	if item.Mode == "symbol" {
		return evaluateCheckFlowSymbolCase(item)
	}
	if item.Mode == "flow-property" || item.Mode == "flow-element" {
		return evaluateCheckFlowAccessCase(item)
	}
	if strings.HasPrefix(item.Mode, "constraint") {
		return evaluateCheckFlowConstraintCase(item)
	}
	if item.Mode != "" && item.Mode != "flow" && item.Mode != "flow-repeat" {
		return "", fmt.Errorf("unknown checkflow case mode %q", item.Mode)
	}

	logicalFileName := "/oracle/checkflow.ts"
	fileName := tspath.RootedFilePathFromNormalized(logicalFileName)
	parseOptions := ast.SourceFileParseOptions{
		FileName: fileName,
		PathKey:  tspath.CaseSensitive.PathKey(fileName.AsPath()),
	}
	sourceFile := parser.ParseSourceFile(parseOptions, item.Source, core.ScriptKindTS)
	if diagnostics := sourceFile.Diagnostics(); len(diagnostics) != 0 {
		return "", fmt.Errorf("case %q has %d parse diagnostic(s)", item.Name, len(diagnostics))
	}
	binder.BindSourceFile(sourceFile)

	c := &Checker{}
	initializeCheckFlowOracle(c, item.Strict, item.NoImplicitAny)
	wireCheckFlowSceneSymbols(c, sourceFile)

	var declaration *ast.Node
	var reference *ast.Node
	var visit func(*ast.Node)
	visit = func(node *ast.Node) {
		if ast.IsVariableDeclaration(node) || ast.IsParameterDeclaration(node) {
			if name := node.Name(); name != nil && name.Text() == "x" && declaration == nil {
				declaration = node
			}
		}
		if node.Kind == ast.KindIdentifier && node.Text() == "x" {
			reference = node
		}
		node.ForEachChild(func(child *ast.Node) bool {
			visit(child)
			return false
		})
	}
	visit(sourceFile.AsNode())
	if declaration == nil || reference == nil {
		return "", fmt.Errorf("case %q is missing x declaration or reference", item.Name)
	}
	isTrailingReference := reference.Parent != nil && (reference.Parent.Kind == ast.KindExpressionStatement ||
		(reference.Parent.Kind == ast.KindNonNullExpression && reference.Parent.Parent != nil && reference.Parent.Parent.Kind == ast.KindExpressionStatement))
	if !isTrailingReference {
		return "", fmt.Errorf("case %q final x is not the trailing reference expression", item.Name)
	}

	var declaredType *Type
	if declaration.Type() != nil {
		declaredType = c.getTypeFromTypeNode(declaration.Type())
	} else {
		declaredType = c.getTypeOfSymbol(declaration.Symbol())
	}
	initialType := declaredType
	if declaredType == c.autoType || declaredType == c.autoArrayType {
		initialType = c.undefinedType
	}
	flowType := c.getFlowTypeOfReferenceEx(reference, declaredType, initialType, nil, nil)
	if item.Mode == "flow-repeat" {
		repeated := c.getFlowTypeOfReferenceEx(reference, declaredType, initialType, nil, nil)
		return item.Name + "\t" + describeCheckFlowType(flowType) + "|" + describeCheckFlowType(repeated), nil
	}
	return item.Name + "\t" + describeCheckFlowType(flowType), nil
}

func evaluateCheckFlowAccessCase(item CheckFlowCase) (line string, err error) {
	defer func() {
		if recovered := recover(); recovered != nil {
			err = fmt.Errorf("panic: %v\n%s", recovered, debug.Stack())
		}
	}()

	logicalFileName := "/oracle/checkflow.ts"
	fileName := tspath.RootedFilePathFromNormalized(logicalFileName)
	parseOptions := ast.SourceFileParseOptions{
		FileName: fileName,
		PathKey:  tspath.CaseSensitive.PathKey(fileName.AsPath()),
	}
	sourceFile := parser.ParseSourceFile(parseOptions, item.Source, core.ScriptKindTS)
	if diagnostics := sourceFile.Diagnostics(); len(diagnostics) != 0 {
		return "", fmt.Errorf("case %q has %d parse diagnostic(s)", item.Name, len(diagnostics))
	}
	binder.BindSourceFile(sourceFile)

	c := &Checker{}
	initializeCheckFlowOracle(c, item.Strict, item.NoImplicitAny)
	wireCheckFlowSceneSymbols(c, sourceFile)

	statements := sourceFile.Statements.Nodes
	if len(statements) == 0 || statements[len(statements)-1].Kind != ast.KindExpressionStatement {
		return "", fmt.Errorf("case %q is missing a trailing expression statement", item.Name)
	}
	reference := statements[len(statements)-1].Expression()
	var propertyName string
	if item.Mode == "flow-property" {
		if reference.Kind != ast.KindPropertyAccessExpression {
			return "", fmt.Errorf("case %q is missing a trailing property access", item.Name)
		}
		name := reference.Name()
		if name == nil {
			return "", fmt.Errorf("case %q property access has no name", item.Name)
		}
		propertyName = name.Text()
	} else {
		if reference.Kind != ast.KindElementAccessExpression {
			return "", fmt.Errorf("case %q is missing a trailing element access", item.Name)
		}
		argument := reference.AsElementAccessExpression().ArgumentExpression
		switch {
		case argument != nil && argument.Kind == ast.KindStringLiteral:
			propertyName = argument.Text()
		case argument != nil && argument.Kind == ast.KindIdentifier:
			declaration := findCheckFlowVariableDeclaration(sourceFile.AsNode(), argument.Text())
			if declaration == nil {
				return "", fmt.Errorf("case %q element key declaration not found", item.Name)
			}
			initializer := declaration.Initializer()
			if initializer == nil || initializer.Kind != ast.KindStringLiteral {
				return "", fmt.Errorf("case %q element key has no string initializer", item.Name)
			}
			propertyName = initializer.Text()
		default:
			return "", fmt.Errorf("case %q element key is not a string literal or identifier", item.Name)
		}
	}

	baseExpression := reference.Expression()
	if baseExpression == nil || baseExpression.Kind != ast.KindIdentifier {
		return "", fmt.Errorf("case %q access base is not x", item.Name)
	}
	declaration := findCheckFlowVariableDeclaration(sourceFile.AsNode(), baseExpression.Text())
	if declaration == nil || declaration.Symbol() == nil {
		return "", fmt.Errorf("case %q access base declaration is missing", item.Name)
	}
	var baseType *Type
	if declaration.Type() != nil {
		baseType = c.getTypeFromTypeNode(declaration.Type())
	} else {
		baseType = c.getTypeOfSymbol(declaration.Symbol())
	}
	propertyType := c.getTypeOfPropertyOfType(baseType, propertyName)
	if propertyType == nil {
		return "", fmt.Errorf("case %q property %q has no type", item.Name, propertyName)
	}
	flowType := c.getFlowTypeOfReferenceEx(reference, propertyType, propertyType, nil, nil)
	return item.Name + "\t" + describeCheckFlowType(flowType), nil
}

func evaluateCheckFlowConstraintCase(item CheckFlowCase) (line string, err error) {
	defer func() {
		if recovered := recover(); recovered != nil {
			err = fmt.Errorf("panic: %v\n%s", recovered, debug.Stack())
		}
	}()

	logicalFileName := "/oracle/checkflow.ts"
	fileName := tspath.RootedFilePathFromNormalized(logicalFileName)
	parseOptions := ast.SourceFileParseOptions{
		FileName: fileName,
		PathKey:  tspath.CaseSensitive.PathKey(fileName.AsPath()),
	}
	sourceFile := parser.ParseSourceFile(parseOptions, item.Source, core.ScriptKindTS)
	if diagnostics := sourceFile.Diagnostics(); len(diagnostics) != 0 {
		return "", fmt.Errorf("case %q has %d parse diagnostic(s)", item.Name, len(diagnostics))
	}
	binder.BindSourceFile(sourceFile)

	c := &Checker{}
	initializeCheckFlowOracle(c, item.Strict, item.NoImplicitAny)
	symbols := wireCheckFlowSceneSymbols(c, sourceFile)
	nullableParameter := c.newTypeParameter(c.newSymbol(ast.SymbolFlagsTypeParameter, "T"))
	nullableParameter.AsTypeParameter().constraint = c.getUnionType([]*Type{c.stringType, c.undefinedType})
	nonNullableParameter := c.newTypeParameter(c.newSymbol(ast.SymbolFlagsTypeParameter, "U"))
	nonNullableParameter.AsTypeParameter().constraint = c.stringType
	genericIndex := c.newTypeParameter(c.newSymbol(ast.SymbolFlagsTypeParameter, "K"))

	isElement := item.Mode == "constraint-keyof" || item.Mode == "constraint-literal-index"
	referenceName := "x"
	if isElement {
		referenceName = "obj"
	}
	reference := findLastCheckFlowValueReference(sourceFile.AsNode(), referenceName)
	if reference == nil {
		return "", fmt.Errorf("constraint fixture has no reference %q", referenceName)
	}
	if item.Mode == "constraint-keyof" {
		var keySymbol *ast.Symbol
		for _, symbol := range symbols {
			if symbol.Name() == "key" {
				keySymbol = symbol
				break
			}
		}
		if keySymbol == nil {
			return "", fmt.Errorf("constraint fixture has no key symbol")
		}
		c.valueSymbolLinks.Get(keySymbol).resolvedType = genericIndex
	}
	if item.Mode == "constraint-check" || item.Mode == "constraint-check-noinfer" {
		var xSymbol *ast.Symbol
		for _, symbol := range symbols {
			if symbol.Name() == "x" {
				xSymbol = symbol
				break
			}
		}
		if xSymbol == nil {
			return "", fmt.Errorf("constraint fixture has no x symbol")
		}
		symbolType := nullableParameter
		if item.Mode == "constraint-check-noinfer" {
			symbolType = c.getOrCreateSubstitutionType(nullableParameter, c.unknownType)
		}
		c.valueSymbolLinks.Get(xSymbol).resolvedType = symbolType
		return item.Name + "\t" + describeCheckFlowType(c.checkExpression(reference)), nil
	}

	var t *Type
	switch item.Name {
	case "constraint_union_property":
		t = c.getUnionType([]*Type{nullableParameter, c.numberType})
	case "valid-keyof-constraint":
		t = c.getUnionType([]*Type{nonNullableParameter, nullableParameter})
	case "invalid-keyof-constraint":
		t = nullableParameter
	case "constraint_literal_index":
		t = c.getUnionType([]*Type{nonNullableParameter, nullableParameter})
	case "constraint_noinfer_property", "constraint_noinfer_plain",
		"constraint_noinfer_inferential", "constraint_noinfer_contextual":
		t = c.getOrCreateSubstitutionType(nullableParameter, c.unknownType)
	default:
		t = nullableParameter
	}
	checkMode := CheckModeNormal
	if item.Name == "constraint_inferential" || item.Name == "constraint_noinfer_inferential" {
		checkMode = CheckModeInferential
	}
	narrowed := c.getNarrowableTypeForReference(t, reference, checkMode)
	flow := c.getFlowTypeOfReferenceEx(reference, narrowed, narrowed, nil, nil)
	return item.Name + "\t" + describeCheckFlowType(narrowed) + "|" + describeCheckFlowType(flow), nil
}

func findLastCheckFlowValueReference(root *ast.Node, name string) *ast.Node {
	var reference *ast.Node
	var visit func(*ast.Node)
	visit = func(node *ast.Node) {
		if node.Kind == ast.KindIdentifier && node.Text() == name {
			isDeclarationName := node.Parent != nil &&
				(ast.IsVariableDeclaration(node.Parent) || ast.IsParameterDeclaration(node.Parent)) &&
				node.Parent.Name() == node
			if !isDeclarationName {
				reference = node
			}
		}
		node.ForEachChild(func(child *ast.Node) bool {
			visit(child)
			return false
		})
	}
	visit(root)
	return reference
}

func findCheckFlowVariableDeclaration(root *ast.Node, name string) *ast.Node {
	var declaration *ast.Node
	var visit func(*ast.Node)
	visit = func(node *ast.Node) {
		if declaration == nil && node.Kind == ast.KindVariableDeclaration {
			if nodeName := node.Name(); nodeName != nil && nodeName.Kind == ast.KindIdentifier && nodeName.Text() == name {
				declaration = node
			}
		}
		node.ForEachChild(func(child *ast.Node) bool {
			visit(child)
			return false
		})
	}
	visit(root)
	return declaration
}

func evaluateCheckFlowSymbolCase(item CheckFlowCase) (line string, err error) {
	defer func() {
		if recovered := recover(); recovered != nil {
			err = fmt.Errorf("panic: %v", recovered)
		}
	}()

	logicalFileName := "/oracle/checkflow.ts"
	fileName := tspath.RootedFilePathFromNormalized(logicalFileName)
	parseOptions := ast.SourceFileParseOptions{
		FileName: fileName,
		PathKey:  tspath.CaseSensitive.PathKey(fileName.AsPath()),
	}
	sourceFile := parser.ParseSourceFile(parseOptions, item.Source, core.ScriptKindTS)
	if diagnostics := sourceFile.Diagnostics(); len(diagnostics) != 0 {
		return "", fmt.Errorf("case %q has %d parse diagnostic(s)", item.Name, len(diagnostics))
	}
	binder.BindSourceFile(sourceFile)

	c := &Checker{}
	initializeCheckFlowOracle(c, item.Strict, item.NoImplicitAny)
	declarations := wireCheckFlowSceneSymbols(c, sourceFile)
	types := make([]string, 0, len(declarations))
	for _, symbol := range declarations {
		t := c.getTypeOfSymbol(symbol)
		types = append(types, describeCheckFlowType(t))
	}
	errors := c.diagnostics.GetDiagnosticsForFile(sourceFile)
	suggestions := c.suggestionDiagnostics.GetDiagnosticsForFile(sourceFile)
	return item.Name + "\t" + strings.Join(types, ",") +
		";errors=" + describeCheckFlowDiagnostics(errors) +
		";suggestions=" + describeCheckFlowDiagnostics(suggestions), nil
}

func wireCheckFlowSceneSymbols(c *Checker, sourceFile *ast.SourceFile) []*ast.Symbol {
	var declarations []*ast.Symbol
	symbolsByName := make(map[string]*ast.Symbol)
	var collect func(*ast.Node)
	collect = func(node *ast.Node) {
		if ast.IsVariableDeclaration(node) || ast.IsParameterDeclaration(node) {
			if name := node.Name(); name != nil && name.Kind == ast.KindIdentifier {
				if symbol := node.Symbol(); symbol != nil {
					declarations = append(declarations, symbol)
					if _, exists := symbolsByName[name.Text()]; !exists {
						symbolsByName[name.Text()] = symbol
					}
				}
			}
		}
		node.ForEachChild(func(child *ast.Node) bool {
			collect(child)
			return false
		})
	}
	collect(sourceFile.AsNode())

	var wire func(*ast.Node)
	wire = func(node *ast.Node) {
		if node.Kind == ast.KindIdentifier {
			if symbol := symbolsByName[node.Text()]; symbol != nil {
				c.symbolNodeLinks.Get(node).resolvedSymbol = symbol
				isVariableDeclarationName := node.Parent != nil && ast.IsVariableDeclaration(node.Parent) && node.Parent.Name() == node
				if !isVariableDeclarationName &&
					symbol.Flags()&(ast.SymbolFlagsBlockScopedVariable|ast.SymbolFlagsClass|ast.SymbolFlagsEnum) != 0 {
					c.checkResolvedBlockScopedVariable(symbol, node)
				}
			}
		}
		node.ForEachChild(func(child *ast.Node) bool {
			wire(child)
			return false
		})
	}
	wire(sourceFile.AsNode())
	return declarations
}

func describeCheckFlowDiagnostics(diagnostics []*ast.Diagnostic) string {
	parts := make([]string, 0, len(diagnostics))
	for _, diagnostic := range diagnostics {
		message := strings.ToUpper(hex.EncodeToString([]byte(diagnostic.String())))
		parts = append(parts, fmt.Sprintf(
			"%d:%d:%d:%d:%s",
			diagnostic.Code(),
			diagnostic.Category(),
			diagnostic.Pos(),
			diagnostic.End(),
			message,
		))
	}
	return strings.Join(parts, ",")
}

// RunCheckFlowOracle evaluates each complete fixture with real Binder flow nodes.
func RunCheckFlowOracle(cases []CheckFlowCase) ([]string, error) {
	lines := make([]string, 0, len(cases))
	for _, item := range cases {
		line, err := evaluateCheckFlowCase(item)
		if err != nil {
			return nil, fmt.Errorf("%s: %w", item.Name, err)
		}
		lines = append(lines, line)
	}
	return lines, nil
}
