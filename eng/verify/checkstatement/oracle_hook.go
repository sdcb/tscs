// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: offline oracle hook for statement-checking diagnostics.

package checker

import (
	"context"
	"fmt"
	"strings"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
)

func oracleCheckStatementNormalize(value string, root string) string {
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

func oracleCheckStatementEscape(value string) string {
	value = strings.ReplaceAll(value, `\`, `\\`)
	value = strings.ReplaceAll(value, "\r", `\r`)
	value = strings.ReplaceAll(value, "\n", `\n`)
	return strings.ReplaceAll(value, "\t", `\t`)
}

func oracleCheckStatementEmit(lines *[]string, key string, value string) {
	*lines = append(*lines, key+"\t"+oracleCheckStatementEscape(value))
}

func oracleCheckStatementEmitBool(lines *[]string, key string, value bool) {
	*lines = append(*lines, fmt.Sprintf("%s\t%t", key, value))
}

func oracleCheckStatementEmitInt(lines *[]string, key string, value int) {
	*lines = append(*lines, fmt.Sprintf("%s\t%d", key, value))
}

func oracleCheckStatementEmitStrings(lines *[]string, prefix string, values []string) {
	oracleCheckStatementEmitBool(lines, prefix+".nil", values == nil)
	if values == nil {
		return
	}
	oracleCheckStatementEmitInt(lines, prefix+".length", len(values))
	for index, value := range values {
		oracleCheckStatementEmit(lines, fmt.Sprintf("%s.%d", prefix, index), value)
	}
}

func oracleCheckStatementEmitDiagnostics(lines *[]string, prefix string, diagnostics []*ast.Diagnostic, root string) {
	oracleCheckStatementEmitBool(lines, prefix+".nil", diagnostics == nil)
	oracleCheckStatementEmitInt(lines, prefix+".count", len(diagnostics))
	for index, diagnostic := range diagnostics {
		oracleCheckStatementEmitDiagnostic(lines, fmt.Sprintf("%s.%d", prefix, index), diagnostic, root)
	}
}

func oracleCheckStatementEmitDiagnostic(lines *[]string, prefix string, diagnostic *ast.Diagnostic, root string) {
	oracleCheckStatementEmitBool(lines, prefix+".nil", diagnostic == nil)
	if diagnostic == nil {
		return
	}
	fileName := "-"
	if diagnostic.File() != nil {
		fileName = oracleCheckStatementNormalize(diagnostic.File().FileName().AsString(), root)
	}
	oracleCheckStatementEmitInt(lines, prefix+".code", int(diagnostic.Code()))
	oracleCheckStatementEmitInt(lines, prefix+".category", int(diagnostic.Category()))
	oracleCheckStatementEmitInt(lines, prefix+".pos", diagnostic.Pos())
	oracleCheckStatementEmitInt(lines, prefix+".end", diagnostic.End())
	oracleCheckStatementEmitInt(lines, prefix+".len", diagnostic.Len())
	oracleCheckStatementEmit(lines, prefix+".key", string(diagnostic.MessageKey()))
	oracleCheckStatementEmit(lines, prefix+".text", diagnostic.String())
	oracleCheckStatementEmit(lines, prefix+".file", fileName)
	oracleCheckStatementEmitBool(lines, prefix+".skipped", diagnostic.SkippedOnNoEmit())
	oracleCheckStatementEmitBool(lines, prefix+".unnecessary", diagnostic.ReportsUnnecessary())
	oracleCheckStatementEmitBool(lines, prefix+".deprecated", diagnostic.ReportsDeprecated())
	oracleCheckStatementEmitStrings(lines, prefix+".args", diagnostic.MessageArgs())
	related := diagnostic.RelatedInformation()
	oracleCheckStatementEmitBool(lines, prefix+".related.nil", related == nil)
	if related != nil {
		oracleCheckStatementEmitInt(lines, prefix+".related.length", len(related))
		for index, item := range related {
			oracleCheckStatementEmitDiagnostic(lines, fmt.Sprintf("%s.related.%d", prefix, index), item, root)
		}
	}
}

func oracleCheckStatementCollectInferredVariables(root *ast.Node) []*ast.Node {
	var declarations []*ast.Node
	var visit func(*ast.Node) bool
	visit = func(node *ast.Node) bool {
		if node.Kind == ast.KindVariableDeclaration && node.Type() == nil {
			declarations = append(declarations, node)
		}
		return node.ForEachChild(visit)
	}
	root.ForEachChild(visit)
	return declarations
}

func oracleCheckStatementEmitInferredTypes(lines *[]string, prefix string, c *Checker, file *ast.SourceFile) {
	declarations := oracleCheckStatementCollectInferredVariables(file.AsNode())
	oracleCheckStatementEmitInt(lines, prefix+".inferred.count", len(declarations))
	for index, declaration := range declarations {
		item := fmt.Sprintf("%s.inferred.%d", prefix, index)
		oracleCheckStatementEmitInt(lines, item+".pos", declaration.Pos())
		oracleCheckStatementEmitInt(lines, item+".end", declaration.End())
		symbol := declaration.Symbol()
		if symbol == nil {
			panic("unannotated variable declaration has no symbol")
		}
		type_ := c.getTypeOfSymbol(symbol)
		oracleCheckStatementEmit(lines, item+".type", c.TypeToString(type_))
		oracleCheckStatementEmitInt(lines, item+".flags", int(uint32(type_.flags)))
		oracleCheckStatementEmitInt(lines, item+".objectFlags", int(uint32(type_.objectFlags)))
		oracleCheckStatementEmitInt(lines, item+".kind", int(uint8(type_.kind)))
	}
}

// RunTSCSCheckStatementOracle obtains real checker diagnostics and inferred
// unannotated types for each Program source file.
func RunTSCSCheckStatementOracle(program Program, c *Checker, normalizeRoot string) []string {
	ctx := context.Background()
	var lines []string
	files := program.SourceFiles()
	oracleCheckStatementEmitInt(&lines, "fileCount", len(files))
	for index, file := range files {
		prefix := fmt.Sprintf("file.%d", index)
		oracleCheckStatementEmit(&lines, prefix+".path", oracleCheckStatementNormalize(file.FileName().AsString(), normalizeRoot))
		first := c.GetDiagnostics(ctx, file)
		oracleCheckStatementEmitDiagnostics(&lines, prefix+".first", first, normalizeRoot)
		second := c.GetDiagnostics(ctx, file)
		oracleCheckStatementEmitDiagnostics(&lines, prefix+".second", second, normalizeRoot)
		oracleCheckStatementEmitInferredTypes(&lines, prefix, c, file)
	}
	return lines
}
