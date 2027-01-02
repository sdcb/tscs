// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go and
// .reference/TypeScript/tsc/internal/ast/diagnostic.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: deterministic real-program oracle hook for checking
// parsed CallExpression nodes and emitting signature, return-type, error, and
// suggestion diagnostic data.

package checker

import (
	"encoding/hex"
	"fmt"
	"math"
	"strings"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/jsnum"
)

func checkInvokeOracleBool(value bool) string {
	if value {
		return "true"
	}
	return "false"
}

func checkInvokeOracleEscape(value string) string {
	value = strings.ReplaceAll(value, "\\", "\\\\")
	value = strings.ReplaceAll(value, "\r", "\\r")
	value = strings.ReplaceAll(value, "\n", "\\n")
	return strings.ReplaceAll(value, "\t", "\\t")
}

func checkInvokeOracleEmit(lines *[]string, key string, value string) {
	*lines = append(*lines, key+"\t"+checkInvokeOracleEscape(value))
}

func checkInvokeOracleEmitBool(lines *[]string, key string, value bool) {
	*lines = append(*lines, key+"\t"+checkInvokeOracleBool(value))
}

func checkInvokeOracleEmitInt(lines *[]string, key string, value int) {
	*lines = append(*lines, fmt.Sprintf("%s\t%d", key, value))
}

func checkInvokeOracleEmitStrings(lines *[]string, prefix string, values []string) {
	checkInvokeOracleEmitBool(lines, prefix+".nil", values == nil)
	if values == nil {
		return
	}
	checkInvokeOracleEmitInt(lines, prefix+".length", len(values))
	for index, value := range values {
		checkInvokeOracleEmit(lines, fmt.Sprintf("%s.%d", prefix, index), value)
	}
}

func checkInvokeOracleNormalize(value string, root string) string {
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

func checkInvokeOracleEmitDiagnostic(lines *[]string, prefix string, diagnostic *ast.Diagnostic, root string) {
	checkInvokeOracleEmitBool(lines, prefix+".nil", diagnostic == nil)
	if diagnostic == nil {
		return
	}
	fileName := "-"
	if diagnostic.File() != nil {
		fileName = checkInvokeOracleNormalize(diagnostic.File().FileName().AsString(), root)
	}
	checkInvokeOracleEmitInt(lines, prefix+".code", int(diagnostic.Code()))
	checkInvokeOracleEmitInt(lines, prefix+".category", int(diagnostic.Category()))
	checkInvokeOracleEmitInt(lines, prefix+".pos", diagnostic.Pos())
	checkInvokeOracleEmitInt(lines, prefix+".end", diagnostic.End())
	checkInvokeOracleEmitInt(lines, prefix+".len", diagnostic.Len())
	checkInvokeOracleEmit(lines, prefix+".key", string(diagnostic.MessageKey()))
	checkInvokeOracleEmit(lines, prefix+".text", diagnostic.String())
	checkInvokeOracleEmit(lines, prefix+".file", fileName)
	checkInvokeOracleEmitBool(lines, prefix+".skipped", diagnostic.SkippedOnNoEmit())
	checkInvokeOracleEmitBool(lines, prefix+".unnecessary", diagnostic.ReportsUnnecessary())
	checkInvokeOracleEmitBool(lines, prefix+".deprecated", diagnostic.ReportsDeprecated())
	checkInvokeOracleEmitStrings(lines, prefix+".args", diagnostic.MessageArgs())
	chain := diagnostic.MessageChain()
	checkInvokeOracleEmitBool(lines, prefix+".chain.nil", chain == nil)
	if chain != nil {
		checkInvokeOracleEmitInt(lines, prefix+".chain.length", len(chain))
		for index, item := range chain {
			checkInvokeOracleEmitDiagnostic(lines, fmt.Sprintf("%s.chain.%d", prefix, index), item, root)
		}
	}
	related := diagnostic.RelatedInformation()
	checkInvokeOracleEmitBool(lines, prefix+".related.nil", related == nil)
	if related != nil {
		checkInvokeOracleEmitInt(lines, prefix+".related.length", len(related))
		for index, item := range related {
			checkInvokeOracleEmitDiagnostic(lines, fmt.Sprintf("%s.related.%d", prefix, index), item, root)
		}
	}
}

func checkInvokeOracleEmitDiagnostics(lines *[]string, prefix string, diagnostics []*ast.Diagnostic, root string) {
	checkInvokeOracleEmitBool(lines, prefix+".nil", diagnostics == nil)
	checkInvokeOracleEmitInt(lines, prefix+".count", len(diagnostics))
	for index, diagnostic := range diagnostics {
		checkInvokeOracleEmitDiagnostic(lines, fmt.Sprintf("%s.%d", prefix, index), diagnostic, root)
	}
}

func checkInvokeOracleFreshLiteral(t *Type) bool {
	return (t.Flags() & TypeFlagsFreshable) != 0 && t.AsLiteralType().FreshType() == t
}

func checkInvokeOracleDescribeType(t *Type) string {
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
		fresh := checkInvokeOracleBool(checkInvokeOracleFreshLiteral(t))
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
			shape = fmt.Sprintf("bigint:%s:%s:fresh=%s", checkInvokeOracleBool(value.Negative), value.Base10Value, fresh)
		case flags&TypeFlagsBooleanLiteral != 0:
			value, ok := literal.Value().(bool)
			if !ok {
				panic("boolean literal value has unexpected type")
			}
			shape = fmt.Sprintf("boolean:%s:fresh=%s", checkInvokeOracleBool(value), fresh)
		default:
			shape = "literal:unknown"
		}
	case flags&TypeFlagsUnion != 0:
		parts := make([]string, 0, len(t.Types()))
		for _, constituent := range t.Types() {
			parts = append(parts, checkInvokeOracleDescribeType(constituent))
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

func checkInvokeOracleCollectCalls(file *ast.SourceFile) []*ast.Node {
	var calls []*ast.Node
	var visit func(*ast.Node) bool
	visit = func(node *ast.Node) bool {
		if node.Kind == ast.KindCallExpression {
			calls = append(calls, node)
		}
		return node.ForEachChild(visit)
	}
	file.AsNode().ForEachChild(visit)
	return calls
}

// RunTSCSCheckInvokeOracle checks one parsed call through the real Program's
// checker, including symbol resolution, signature caching, return type, and
// the complete diagnostics collection.
func RunTSCSCheckInvokeOracle(program Program, c *Checker, occurrence int, normalizeRoot string) []string {
	var lines []string
	files := program.SourceFiles()
	if len(files) == 0 {
		return lines
	}
	file := files[0]
	calls := checkInvokeOracleCollectCalls(file)
	if occurrence < 0 || occurrence >= len(calls) {
		panic(fmt.Sprintf("call occurrence %d out of range for %d calls", occurrence, len(calls)))
	}
	target := calls[occurrence]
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
	checkInvokeOracleEmit(&lines, "type", checkInvokeOracleDescribeType(first))
	checkInvokeOracleEmitBool(&lines, "sameOnRepeat", first == second)
	checkInvokeOracleEmitBool(&lines, "sameReturnObject", first == c.getReturnTypeOfSignature(resolved))
	checkInvokeOracleEmit(&lines, "returnType", checkInvokeOracleDescribeType(c.getReturnTypeOfSignature(resolved)))
	checkInvokeOracleEmitInt(&lines, "signature.flags", int(uint32(resolved.flags)))
	checkInvokeOracleEmitInt(&lines, "signature.minArg", int(resolved.minArgumentCount))
	checkInvokeOracleEmitInt(&lines, "signature.paramCount", len(resolved.parameters))
	checkInvokeOracleEmitBool(&lines, "signature.sameOnRepeat", resolved == resolvedAgain)
	checkInvokeOracleEmitBool(&lines, "signature.cachedMatches", signatureCachedMatches)
	checkInvokeOracleEmitInt(&lines, "candidates.count", len(candidateOutput))
	checkInvokeOracleEmitInt(&lines, "candidates.resolvedIndex", candidateResolvedIndex)
	checkInvokeOracleEmitBool(&lines, "candidates.sameResolved", candidateResolved == resolved)
	checkInvokeOracleEmitBool(
		&lines,
		"candidates.cacheMatches",
		c.signatureLinks.Get(target).resolvedSignature == candidateResolved,
	)
	checkInvokeOracleEmitInt(&lines, "call.pos", target.Pos())
	checkInvokeOracleEmitInt(&lines, "call.end", target.End())
	checkInvokeOracleEmitDiagnostics(&lines, "diagnostics", c.diagnostics.GetDiagnosticsForFile(file), normalizeRoot)
	checkInvokeOracleEmitDiagnostics(&lines, "suggestions", c.suggestionDiagnostics.GetDiagnosticsForFile(file), normalizeRoot)
	return lines
}
