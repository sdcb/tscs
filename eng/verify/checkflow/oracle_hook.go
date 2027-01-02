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
	Name   string `json:"name"`
	Strict bool   `json:"strict"`
	Source string `json:"source"`
}

func initializeCheckFlowOracle(c *Checker, strict bool) {
	c.strictNullChecks = strict
	c.exactOptionalPropertyTypes = false
	c.compilerOptions = &core.CompilerOptions{}
	if strict {
		c.compilerOptions.StrictNullChecks = core.TSTrue
	} else {
		c.compilerOptions.StrictNullChecks = core.TSFalse
	}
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
	c.unknownSymbol = ast.NewSymbol()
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
	initializeCheckFlowOracle(c, item.Strict)
	symbol := sourceFile.Locals.Get("x")
	if symbol == nil {
		return "", fmt.Errorf("case %q has no top-level x symbol", item.Name)
	}

	var declaration *ast.Node
	var reference *ast.Node
	var visit func(*ast.Node)
	visit = func(node *ast.Node) {
		if node.Kind == ast.KindVariableDeclaration {
			if name := node.Name(); name != nil && name.Text() == "x" && declaration == nil {
				declaration = node
			}
		}
		if node.Kind == ast.KindIdentifier && node.Text() == "x" {
			c.symbolNodeLinks.Get(node).resolvedSymbol = symbol
			reference = node
		}
		node.ForEachChild(func(child *ast.Node) bool {
			visit(child)
			return false
		})
	}
	visit(sourceFile.AsNode())
	if declaration == nil || declaration.Type() == nil || reference == nil {
		return "", fmt.Errorf("case %q is missing x declaration, type annotation, or reference", item.Name)
	}
	isTrailingReference := reference.Parent != nil && (reference.Parent.Kind == ast.KindExpressionStatement ||
		(reference.Parent.Kind == ast.KindNonNullExpression && reference.Parent.Parent != nil && reference.Parent.Parent.Kind == ast.KindExpressionStatement))
	if !isTrailingReference {
		return "", fmt.Errorf("case %q final x is not the trailing reference expression", item.Name)
	}

	declaredType := c.getTypeFromTypeNode(declaration.Type())
	flowType := c.getFlowTypeOfReference(reference, declaredType)
	return item.Name + "\t" + describeCheckFlowType(flowType), nil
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
