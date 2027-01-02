// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go and
// .reference/TypeScript/tsc/internal/checker/relater.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: temporary checker-package oracle hook compiled only into a
// throwaway Go module. It invokes the locked Go checker directly on one assignment or
// update expression and emits the resulting type and full diagnostic snapshot.

package checker

import (
	"encoding/hex"
	"fmt"
	"math"
	"strings"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/jsnum"
)

func checkAssignmentOracleNormalize(value string, root string) string {
	value = strings.ReplaceAll(value, "\\", "/")
	root = strings.TrimRight(strings.ReplaceAll(root, "\\", "/"), "/")
	if root == "" {
		return value
	}
	for {
		index := strings.Index(strings.ToLower(value), strings.ToLower(root))
		if index < 0 {
			return value
		}
		value = value[:index] + "<ROOT>" + value[index+len(root):]
	}
}

func checkAssignmentOracleEscape(value string) string {
	value = strings.ReplaceAll(value, "\\", "\\\\")
	value = strings.ReplaceAll(value, "\r", "\\r")
	value = strings.ReplaceAll(value, "\n", "\\n")
	return strings.ReplaceAll(value, "\t", "\\t")
}

func checkAssignmentOracleEmit(lines *[]string, key string, value string) {
	*lines = append(*lines, key+"\t"+checkAssignmentOracleEscape(value))
}

func checkAssignmentOracleEmitBool(lines *[]string, key string, value bool) {
	*lines = append(*lines, fmt.Sprintf("%s\t%t", key, value))
}

func checkAssignmentOracleEmitInt(lines *[]string, key string, value int) {
	*lines = append(*lines, fmt.Sprintf("%s\t%d", key, value))
}

func checkAssignmentOracleEmitStrings(lines *[]string, prefix string, values []string) {
	checkAssignmentOracleEmitBool(lines, prefix+".nil", values == nil)
	if values == nil {
		return
	}
	checkAssignmentOracleEmitInt(lines, prefix+".length", len(values))
	for index, value := range values {
		checkAssignmentOracleEmit(lines, fmt.Sprintf("%s.%d", prefix, index), value)
	}
}

func checkAssignmentOracleEmitDiagnostic(lines *[]string, prefix string, diagnostic *ast.Diagnostic, root string) {
	checkAssignmentOracleEmitBool(lines, prefix+".nil", diagnostic == nil)
	if diagnostic == nil {
		return
	}
	fileName := "-"
	if diagnostic.File() != nil {
		fileName = checkAssignmentOracleNormalize(diagnostic.File().FileName().AsString(), root)
	}
	checkAssignmentOracleEmitInt(lines, prefix+".code", int(diagnostic.Code()))
	checkAssignmentOracleEmitInt(lines, prefix+".category", int(diagnostic.Category()))
	checkAssignmentOracleEmitInt(lines, prefix+".pos", diagnostic.Pos())
	checkAssignmentOracleEmitInt(lines, prefix+".end", diagnostic.End())
	checkAssignmentOracleEmitInt(lines, prefix+".len", diagnostic.Len())
	checkAssignmentOracleEmit(lines, prefix+".key", string(diagnostic.MessageKey()))
	checkAssignmentOracleEmit(lines, prefix+".text", diagnostic.String())
	checkAssignmentOracleEmit(lines, prefix+".file", fileName)
	checkAssignmentOracleEmitBool(lines, prefix+".skipped", diagnostic.SkippedOnNoEmit())
	checkAssignmentOracleEmitBool(lines, prefix+".unnecessary", diagnostic.ReportsUnnecessary())
	checkAssignmentOracleEmitBool(lines, prefix+".deprecated", diagnostic.ReportsDeprecated())
	checkAssignmentOracleEmitStrings(lines, prefix+".args", diagnostic.MessageArgs())
	chain := diagnostic.MessageChain()
	checkAssignmentOracleEmitBool(lines, prefix+".chain.nil", chain == nil)
	if chain != nil {
		checkAssignmentOracleEmitInt(lines, prefix+".chain.length", len(chain))
		for index, item := range chain {
			checkAssignmentOracleEmitDiagnostic(lines, fmt.Sprintf("%s.chain.%d", prefix, index), item, root)
		}
	}
	related := diagnostic.RelatedInformation()
	checkAssignmentOracleEmitBool(lines, prefix+".related.nil", related == nil)
	if related != nil {
		checkAssignmentOracleEmitInt(lines, prefix+".related.length", len(related))
		for index, item := range related {
			checkAssignmentOracleEmitDiagnostic(lines, fmt.Sprintf("%s.related.%d", prefix, index), item, root)
		}
	}
}

func checkAssignmentOracleEmitDiagnostics(lines *[]string, prefix string, diagnostics []*ast.Diagnostic, root string) {
	checkAssignmentOracleEmitBool(lines, prefix+".nil", diagnostics == nil)
	checkAssignmentOracleEmitInt(lines, prefix+".count", len(diagnostics))
	for index, diagnostic := range diagnostics {
		checkAssignmentOracleEmitDiagnostic(lines, fmt.Sprintf("%s.%d", prefix, index), diagnostic, root)
	}
}

func checkAssignmentOracleDescribeType(t *Type) string {
	if t == nil {
		return "nil"
	}
	flags := t.Flags()
	shape := "other"
	switch {
	case flags&TypeFlagsIntrinsic != 0:
		shape = "intrinsic:" + t.AsIntrinsicType().IntrinsicName()
	case flags&TypeFlagsLiteral != 0:
		literal := t.AsLiteralType()
		fresh := "false"
		if t.AsLiteralType().FreshType() == t {
			fresh = "true"
		}
		switch {
		case flags&TypeFlagsStringLiteral != 0:
			value := literal.Value().(string)
			shape = "string:" + hex.EncodeToString([]byte(value)) + ":fresh=" + fresh
		case flags&TypeFlagsNumberLiteral != 0:
			value := literal.Value().(jsnum.Number)
			shape = fmt.Sprintf("number:%016X:fresh=%s", math.Float64bits(float64(value)), fresh)
		case flags&TypeFlagsBigIntLiteral != 0:
			value := literal.Value().(jsnum.PseudoBigInt)
			negative := "false"
			if value.Negative {
				negative = "true"
			}
			shape = fmt.Sprintf("bigint:%s:%s:fresh=%s", negative, value.Base10Value, fresh)
		case flags&TypeFlagsBooleanLiteral != 0:
			value := literal.Value().(bool)
			shape = fmt.Sprintf("boolean:%t:fresh=%s", value, fresh)
		default:
			shape = "literal:unknown"
		}
	case flags&TypeFlagsUnion != 0:
		parts := make([]string, 0, len(t.Types()))
		for _, constituent := range t.Types() {
			parts = append(parts, checkAssignmentOracleDescribeType(constituent))
		}
		shape = "union:[" + strings.Join(parts, ",") + "]"
	case flags&TypeFlagsIntersection != 0:
		shape = "intersection"
	}
	return fmt.Sprintf(
		"flags=%d;objectFlags=%d;shape=%s",
		uint32(flags),
		uint32(t.ObjectFlags()),
		shape,
	)
}

func checkAssignmentOracleCollect(file *ast.SourceFile, mode string) ([]*ast.Node, []*ast.Node, *ast.Node) {
	var declarations []*ast.Node
	var identifiers []*ast.Node
	var target *ast.Node
	var visit func(*ast.Node) bool
	visit = func(node *ast.Node) bool {
		if node.Kind == ast.KindVariableDeclaration {
			declarations = append(declarations, node)
		}
		if node.Kind == ast.KindIdentifier {
			identifiers = append(identifiers, node)
		}
		if target == nil {
			switch mode {
			case "binary":
				if node.Kind == ast.KindBinaryExpression {
					binary := node.AsBinaryExpression()
					if binary.OperatorToken != nil && ast.IsAssignmentOperator(binary.OperatorToken.Kind) {
						target = node
					}
				}
			case "update":
				if node.Kind == ast.KindPrefixUnaryExpression {
					operator := node.AsPrefixUnaryExpression().Operator
					if operator == ast.KindPlusPlusToken || operator == ast.KindMinusMinusToken {
						target = node
					}
				}
				if node.Kind == ast.KindPostfixUnaryExpression {
					operator := node.AsPostfixUnaryExpression().Operator
					if operator == ast.KindPlusPlusToken || operator == ast.KindMinusMinusToken {
						target = node
					}
				}
			}
		}
		node.ForEachChild(visit)
		return false
	}
	file.AsNode().ForEachChild(visit)
	return declarations, identifiers, target
}

// RunTSCSCheckAssignmentOracle evaluates one selected assignment or update expression
// after the same declaration/name-resolution preparation used by the C# verifier.
func RunTSCSCheckAssignmentOracle(program Program, c *Checker, mode string, normalizeRoot string) []string {
	var lines []string
	files := program.SourceFiles()
	if len(files) == 0 {
		return lines
	}
	file := files[0]
	declarations, identifiers, target := checkAssignmentOracleCollect(file, mode)
	if target == nil {
		panic("missing assignment or update target")
	}
	for _, identifier := range identifiers {
		parent := identifier.Parent
		if parent != nil && parent.Kind == ast.KindVariableDeclaration && parent.Name() == identifier {
			continue
		}
		c.getResolvedSymbol(identifier)
	}
	for _, declaration := range declarations {
		c.checkVariableDeclaration(declaration)
	}
	result := c.checkExpressionEx(target, CheckModeNormal)
	checkAssignmentOracleEmit(&lines, "type", checkAssignmentOracleDescribeType(result))
	checkAssignmentOracleEmitDiagnostics(&lines, "diagnostics", c.diagnostics.GetDiagnosticsForFile(file), normalizeRoot)
	return lines
}
