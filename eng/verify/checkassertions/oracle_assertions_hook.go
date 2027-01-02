// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go and ast/diagnostic.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: deterministic real-program oracle hook for checking
// assertion and satisfies expressions, links, deferred diagnostics, and type identity.

package checker

import (
	"context"
	"encoding/hex"
	"fmt"
	"math"
	"strings"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/jsnum"
)

func checkAssertionsOracleBool(value bool) string {
	if value {
		return "true"
	}
	return "false"
}

func checkAssertionsOracleEscape(value string) string {
	value = strings.ReplaceAll(value, "\\", "\\\\")
	value = strings.ReplaceAll(value, "\r", "\\r")
	value = strings.ReplaceAll(value, "\n", "\\n")
	return strings.ReplaceAll(value, "\t", "\\t")
}

func checkAssertionsOracleEmit(lines *[]string, key string, value string) {
	*lines = append(*lines, key+"\t"+checkAssertionsOracleEscape(value))
}

func checkAssertionsOracleEmitBool(lines *[]string, key string, value bool) {
	checkAssertionsOracleEmit(lines, key, checkAssertionsOracleBool(value))
}

func checkAssertionsOracleEmitInt(lines *[]string, key string, value int) {
	*lines = append(*lines, fmt.Sprintf("%s\t%d", key, value))
}

func checkAssertionsOracleEmitStrings(lines *[]string, prefix string, values []string) {
	checkAssertionsOracleEmitBool(lines, prefix+".nil", values == nil)
	if values == nil {
		return
	}
	checkAssertionsOracleEmitInt(lines, prefix+".length", len(values))
	for index, value := range values {
		checkAssertionsOracleEmit(lines, fmt.Sprintf("%s.%d", prefix, index), value)
	}
}

func checkAssertionsOracleNormalize(value string, root string) string {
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

func checkAssertionsOracleEmitDiagnostic(lines *[]string, prefix string, diagnostic *ast.Diagnostic, root string) {
	checkAssertionsOracleEmitBool(lines, prefix+".nil", diagnostic == nil)
	if diagnostic == nil {
		return
	}
	fileName := "-"
	if diagnostic.File() != nil {
		fileName = checkAssertionsOracleNormalize(diagnostic.File().FileName().AsString(), root)
	}
	checkAssertionsOracleEmitInt(lines, prefix+".code", int(diagnostic.Code()))
	checkAssertionsOracleEmitInt(lines, prefix+".category", int(diagnostic.Category()))
	checkAssertionsOracleEmitInt(lines, prefix+".pos", diagnostic.Pos())
	checkAssertionsOracleEmitInt(lines, prefix+".end", diagnostic.End())
	checkAssertionsOracleEmitInt(lines, prefix+".len", diagnostic.Len())
	checkAssertionsOracleEmit(lines, prefix+".key", string(diagnostic.MessageKey()))
	checkAssertionsOracleEmit(lines, prefix+".text", diagnostic.String())
	checkAssertionsOracleEmit(lines, prefix+".file", fileName)
	checkAssertionsOracleEmitBool(lines, prefix+".skipped", diagnostic.SkippedOnNoEmit())
	checkAssertionsOracleEmitBool(lines, prefix+".unnecessary", diagnostic.ReportsUnnecessary())
	checkAssertionsOracleEmitBool(lines, prefix+".deprecated", diagnostic.ReportsDeprecated())
	checkAssertionsOracleEmitStrings(lines, prefix+".args", diagnostic.MessageArgs())
	chain := diagnostic.MessageChain()
	checkAssertionsOracleEmitBool(lines, prefix+".chain.nil", chain == nil)
	if chain != nil {
		checkAssertionsOracleEmitInt(lines, prefix+".chain.length", len(chain))
		for index, item := range chain {
			checkAssertionsOracleEmitDiagnostic(lines, fmt.Sprintf("%s.chain.%d", prefix, index), item, root)
		}
	}
	related := diagnostic.RelatedInformation()
	checkAssertionsOracleEmitBool(lines, prefix+".related.nil", related == nil)
	if related != nil {
		checkAssertionsOracleEmitInt(lines, prefix+".related.length", len(related))
		for index, item := range related {
			checkAssertionsOracleEmitDiagnostic(lines, fmt.Sprintf("%s.related.%d", prefix, index), item, root)
		}
	}
}

func checkAssertionsOracleEmitDiagnostics(lines *[]string, prefix string, diagnostics []*ast.Diagnostic, root string) {
	checkAssertionsOracleEmitBool(lines, prefix+".nil", diagnostics == nil)
	checkAssertionsOracleEmitInt(lines, prefix+".count", len(diagnostics))
	for index, diagnostic := range diagnostics {
		checkAssertionsOracleEmitDiagnostic(lines, fmt.Sprintf("%s.%d", prefix, index), diagnostic, root)
	}
}

func checkAssertionsOracleFreshLiteral(t *Type) bool {
	return (t.Flags() & TypeFlagsFreshable) != 0 && t.AsLiteralType().FreshType() == t
}

func checkAssertionsOracleDescribeType(t *Type) string {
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
		fresh := checkAssertionsOracleBool(checkAssertionsOracleFreshLiteral(t))
		switch {
		case flags&TypeFlagsStringLiteral != 0:
			value, ok := literal.Value().(string)
			if !ok {
				panic("string literal value has unexpected type")
			}
			shape = fmt.Sprintf("string:%s:fresh=%s", hex.EncodeToString([]byte(value)), fresh)
		case flags&TypeFlagsNumberLiteral != 0:
			value, ok := literal.Value().(jsnum.Number)
			if !ok {
				panic("number literal value has unexpected type")
			}
			shape = fmt.Sprintf("number:%016X:fresh=%s", math.Float64bits(float64(value)), fresh)
		case flags&TypeFlagsBigIntLiteral != 0:
			value, ok := literal.Value().(jsnum.PseudoBigInt)
			if !ok {
				panic("bigint literal value has unexpected type")
			}
			shape = fmt.Sprintf("bigint:%s:%s:fresh=%s", checkAssertionsOracleBool(value.Negative), value.Base10Value, fresh)
		case flags&TypeFlagsBooleanLiteral != 0:
			value, ok := literal.Value().(bool)
			if !ok {
				panic("boolean literal value has unexpected type")
			}
			shape = fmt.Sprintf("boolean:%s:fresh=%s", checkAssertionsOracleBool(value), fresh)
		default:
			shape = "literal:unknown"
		}
	case flags&TypeFlagsUnion != 0:
		parts := make([]string, 0, len(t.Types()))
		for _, constituent := range t.Types() {
			parts = append(parts, checkAssertionsOracleDescribeType(constituent))
		}
		shape = "union:[" + strings.Join(parts, ",") + "]"
	case flags&TypeFlagsIntersection != 0:
		shape = "intersection"
	}
	symbol := "none"
	if value := t.Symbol(); value != nil {
		symbol = fmt.Sprintf("%s:%d", hex.EncodeToString([]byte(value.Name())), uint32(value.Flags()))
	}
	return fmt.Sprintf(
		"flags=%d;objectFlags=%d;symbol=%s;shape=%s",
		uint32(flags),
		uint32(t.ObjectFlags()),
		symbol,
		shape,
	)
}

func checkAssertionsOracleCollect(file *ast.SourceFile) []*ast.Node {
	var expressions []*ast.Node
	var visit func(*ast.Node) bool
	visit = func(node *ast.Node) bool {
		if node.Kind == ast.KindAsExpression ||
			node.Kind == ast.KindTypeAssertionExpression ||
			node.Kind == ast.KindSatisfiesExpression {
			expressions = append(expressions, node)
		}
		return node.ForEachChild(visit)
	}
	file.AsNode().ForEachChild(visit)
	return expressions
}

// RunTSCSCheckAssertionsOracle checks one parsed assertion-like expression
// through the real Program checker, including source-file traversal, deferred
// diagnostics, recorded links, and returned type identity.
func RunTSCSCheckAssertionsOracle(program Program, c *Checker, occurrence int, normalizeRoot string) []string {
	var lines []string
	files := program.SourceFiles()
	if len(files) == 0 {
		return lines
	}
	file := files[0]
	expressions := checkAssertionsOracleCollect(file)
	if occurrence < 0 || occurrence >= len(expressions) {
		panic(fmt.Sprintf("assertion occurrence %d out of range for %d expressions", occurrence, len(expressions)))
	}
	target := expressions[occurrence]
	c.checkSourceFile(context.Background(), file, false)
	first := c.checkExpression(target)
	second := c.checkExpression(target)
	linkShape := "nil"
	if target.Kind == ast.KindAsExpression || target.Kind == ast.KindTypeAssertionExpression {
		if link := c.assertionLinks.Get(target).exprType; link != nil {
			linkShape = checkAssertionsOracleDescribeType(link)
		}
	}
	checkAssertionsOracleEmitInt(&lines, "kind", int(target.Kind))
	checkAssertionsOracleEmitInt(&lines, "pos", target.Pos())
	checkAssertionsOracleEmitInt(&lines, "end", target.End())
	checkAssertionsOracleEmit(&lines, "type", checkAssertionsOracleDescribeType(first))
	checkAssertionsOracleEmitBool(&lines, "sameOnRepeat", first == second)
	checkAssertionsOracleEmit(&lines, "link.exprType", linkShape)
	checkAssertionsOracleEmitDiagnostics(&lines, "diagnostics", c.diagnostics.GetDiagnosticsForFile(file), normalizeRoot)
	return lines
}
