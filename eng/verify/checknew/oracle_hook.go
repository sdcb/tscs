// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go and ast/diagnostic.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: deterministic real-program oracle hook for checking
// parsed NewExpression nodes and emitting signature, return-type, and diagnostic data.

package checker

import (
	"encoding/hex"
	"fmt"
	"math"
	"strings"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/jsnum"
)

func checkNewOracleBool(value bool) string {
	if value {
		return "true"
	}
	return "false"
}

func checkNewOracleEscape(value string) string {
	value = strings.ReplaceAll(value, "\\", "\\\\")
	value = strings.ReplaceAll(value, "\r", "\\r")
	value = strings.ReplaceAll(value, "\n", "\\n")
	return strings.ReplaceAll(value, "\t", "\\t")
}

func checkNewOracleEmit(lines *[]string, key string, value string) {
	*lines = append(*lines, key+"\t"+checkNewOracleEscape(value))
}

func checkNewOracleEmitBool(lines *[]string, key string, value bool) {
	*lines = append(*lines, key+"\t"+checkNewOracleBool(value))
}

func checkNewOracleEmitInt(lines *[]string, key string, value int) {
	*lines = append(*lines, fmt.Sprintf("%s\t%d", key, value))
}

func checkNewOracleEmitStrings(lines *[]string, prefix string, values []string) {
	checkNewOracleEmitBool(lines, prefix+".nil", values == nil)
	if values == nil {
		return
	}
	checkNewOracleEmitInt(lines, prefix+".length", len(values))
	for index, value := range values {
		checkNewOracleEmit(lines, fmt.Sprintf("%s.%d", prefix, index), value)
	}
}

func checkNewOracleNormalize(value string, root string) string {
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

func checkNewOracleEmitDiagnostic(lines *[]string, prefix string, diagnostic *ast.Diagnostic, root string) {
	checkNewOracleEmitBool(lines, prefix+".nil", diagnostic == nil)
	if diagnostic == nil {
		return
	}
	fileName := "-"
	if diagnostic.File() != nil {
		fileName = checkNewOracleNormalize(diagnostic.File().FileName().AsString(), root)
	}
	checkNewOracleEmitInt(lines, prefix+".code", int(diagnostic.Code()))
	checkNewOracleEmitInt(lines, prefix+".category", int(diagnostic.Category()))
	checkNewOracleEmitInt(lines, prefix+".pos", diagnostic.Pos())
	checkNewOracleEmitInt(lines, prefix+".end", diagnostic.End())
	checkNewOracleEmitInt(lines, prefix+".len", diagnostic.Len())
	checkNewOracleEmit(lines, prefix+".key", string(diagnostic.MessageKey()))
	checkNewOracleEmit(lines, prefix+".text", diagnostic.String())
	checkNewOracleEmit(lines, prefix+".file", fileName)
	checkNewOracleEmitBool(lines, prefix+".skipped", diagnostic.SkippedOnNoEmit())
	checkNewOracleEmitBool(lines, prefix+".unnecessary", diagnostic.ReportsUnnecessary())
	checkNewOracleEmitBool(lines, prefix+".deprecated", diagnostic.ReportsDeprecated())
	checkNewOracleEmitStrings(lines, prefix+".args", diagnostic.MessageArgs())
	chain := diagnostic.MessageChain()
	checkNewOracleEmitBool(lines, prefix+".chain.nil", chain == nil)
	if chain != nil {
		checkNewOracleEmitInt(lines, prefix+".chain.length", len(chain))
		for index, item := range chain {
			checkNewOracleEmitDiagnostic(lines, fmt.Sprintf("%s.chain.%d", prefix, index), item, root)
		}
	}
	related := diagnostic.RelatedInformation()
	checkNewOracleEmitBool(lines, prefix+".related.nil", related == nil)
	if related != nil {
		checkNewOracleEmitInt(lines, prefix+".related.length", len(related))
		for index, item := range related {
			checkNewOracleEmitDiagnostic(lines, fmt.Sprintf("%s.related.%d", prefix, index), item, root)
		}
	}
}

func checkNewOracleEmitDiagnostics(lines *[]string, prefix string, diagnostics []*ast.Diagnostic, root string) {
	checkNewOracleEmitBool(lines, prefix+".nil", diagnostics == nil)
	checkNewOracleEmitInt(lines, prefix+".count", len(diagnostics))
	for index, diagnostic := range diagnostics {
		checkNewOracleEmitDiagnostic(lines, fmt.Sprintf("%s.%d", prefix, index), diagnostic, root)
	}
}

func checkNewOracleFreshLiteral(t *Type) bool {
	return (t.Flags() & TypeFlagsFreshable) != 0 && t.AsLiteralType().FreshType() == t
}

func checkNewOracleDescribeType(t *Type) string {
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
		fresh := checkNewOracleBool(checkNewOracleFreshLiteral(t))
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
			shape = fmt.Sprintf("bigint:%s:%s:fresh=%s", checkNewOracleBool(value.Negative), value.Base10Value, fresh)
		case flags&TypeFlagsBooleanLiteral != 0:
			value, ok := literal.Value().(bool)
			if !ok {
				panic("boolean literal value has unexpected type")
			}
			shape = fmt.Sprintf("boolean:%s:fresh=%s", checkNewOracleBool(value), fresh)
		default:
			shape = "literal:unknown"
		}
	case flags&TypeFlagsUnion != 0:
		parts := make([]string, 0, len(t.Types()))
		for _, constituent := range t.Types() {
			parts = append(parts, checkNewOracleDescribeType(constituent))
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

func checkNewOracleCollectNewExpressions(file *ast.SourceFile) []*ast.Node {
	var expressions []*ast.Node
	var visit func(*ast.Node) bool
	visit = func(node *ast.Node) bool {
		if node.Kind == ast.KindNewExpression {
			expressions = append(expressions, node)
		}
		return node.ForEachChild(visit)
	}
	file.AsNode().ForEachChild(visit)
	return expressions
}

// RunTSCSCheckNewOracle checks one parsed new expression through the real
// Program's checker, including signature caching, return type, and diagnostics.
func RunTSCSCheckNewOracle(program Program, c *Checker, occurrence int, normalizeRoot string) []string {
	var lines []string
	files := program.SourceFiles()
	if len(files) == 0 {
		return lines
	}
	file := files[0]
	expressions := checkNewOracleCollectNewExpressions(file)
	if occurrence < 0 || occurrence >= len(expressions) {
		panic(fmt.Sprintf("new-expression occurrence %d out of range for %d expressions", occurrence, len(expressions)))
	}
	target := expressions[occurrence]
	first := c.checkExpression(target)
	second := c.checkExpression(target)
	resolved := c.getResolvedSignature(target, nil, CheckModeNormal)
	resolvedAgain := c.getResolvedSignature(target, nil, CheckModeNormal)
	links := c.signatureLinks.Get(target)
	signatureCachedMatches := links.resolvedSignature == resolved
	var candidateOutput []*Signature
	candidateResolved := c.getResolvedSignature(target, &candidateOutput, CheckModeNormal)
	candidateResolvedIndex := -1
	for index, candidate := range candidateOutput {
		if candidate == candidateResolved {
			candidateResolvedIndex = index
			break
		}
	}
	checkNewOracleEmit(&lines, "type", checkNewOracleDescribeType(first))
	checkNewOracleEmitBool(&lines, "sameOnRepeat", first == second)
	checkNewOracleEmitBool(&lines, "sameReturnObject", first == c.getReturnTypeOfSignature(resolved))
	checkNewOracleEmit(&lines, "returnType", checkNewOracleDescribeType(c.getReturnTypeOfSignature(resolved)))
	checkNewOracleEmitInt(&lines, "signature.flags", int(uint32(resolved.flags)))
	checkNewOracleEmitInt(&lines, "signature.minArg", int(resolved.minArgumentCount))
	checkNewOracleEmitInt(&lines, "signature.paramCount", len(resolved.parameters))
	checkNewOracleEmitBool(&lines, "signature.sameOnRepeat", resolved == resolvedAgain)
	checkNewOracleEmitBool(&lines, "signature.cachedMatches", signatureCachedMatches)
	checkNewOracleEmitInt(&lines, "candidates.count", len(candidateOutput))
	checkNewOracleEmitInt(&lines, "candidates.resolvedIndex", candidateResolvedIndex)
	checkNewOracleEmitBool(&lines, "candidates.sameResolved", candidateResolved == resolved)
	checkNewOracleEmitBool(
		&lines,
		"candidates.cacheMatches",
		c.signatureLinks.Get(target).resolvedSignature == candidateResolved,
	)
	checkNewOracleEmitInt(&lines, "new.pos", target.Pos())
	checkNewOracleEmitInt(&lines, "new.end", target.End())
	checkNewOracleEmitDiagnostics(&lines, "diagnostics", c.diagnostics.GetDiagnosticsForFile(file), normalizeRoot)
	return lines
}
