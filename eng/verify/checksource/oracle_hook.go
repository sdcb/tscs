// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/checker/checker.go and internal/checker/relater.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: offline oracle hook compiled only into a temporary
// overlay of the pinned upstream checker package for source-checking diagnostics.

package checker

import (
	"context"
	"fmt"
	"strings"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
)

func oracleCheckSourceNormalize(value string, root string) string {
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

func oracleCheckSourceEscape(value string) string {
	value = strings.ReplaceAll(value, `\`, `\\`)
	value = strings.ReplaceAll(value, "\r", `\r`)
	value = strings.ReplaceAll(value, "\n", `\n`)
	return strings.ReplaceAll(value, "\t", `\t`)
}

func oracleCheckSourceEmit(lines *[]string, key string, value string) {
	*lines = append(*lines, key+"\t"+oracleCheckSourceEscape(value))
}

func oracleCheckSourceEmitBool(lines *[]string, key string, value bool) {
	*lines = append(*lines, fmt.Sprintf("%s\t%t", key, value))
}

func oracleCheckSourceEmitInt(lines *[]string, key string, value int) {
	*lines = append(*lines, fmt.Sprintf("%s\t%d", key, value))
}

func oracleCheckSourceEmitStrings(lines *[]string, prefix string, values []string) {
	oracleCheckSourceEmitBool(lines, prefix+".nil", values == nil)
	if values == nil {
		return
	}
	oracleCheckSourceEmitInt(lines, prefix+".length", len(values))
	for index, value := range values {
		oracleCheckSourceEmit(lines, fmt.Sprintf("%s.%d", prefix, index), value)
	}
}

func oracleCheckSourceEmitDiagnostics(lines *[]string, prefix string, diagnostics []*ast.Diagnostic, root string) {
	oracleCheckSourceEmitBool(lines, prefix+".nil", diagnostics == nil)
	oracleCheckSourceEmitInt(lines, prefix+".count", len(diagnostics))
	for index, diagnostic := range diagnostics {
		oracleCheckSourceEmitDiagnostic(lines, fmt.Sprintf("%s.%d", prefix, index), diagnostic, root)
	}
}

func oracleCheckSourceEmitDiagnostic(lines *[]string, prefix string, diagnostic *ast.Diagnostic, root string) {
	oracleCheckSourceEmitBool(lines, prefix+".nil", diagnostic == nil)
	if diagnostic == nil {
		return
	}
	fileName := "-"
	if diagnostic.File() != nil {
		fileName = oracleCheckSourceNormalize(diagnostic.File().FileName().AsString(), root)
	}
	oracleCheckSourceEmitInt(lines, prefix+".code", int(diagnostic.Code()))
	oracleCheckSourceEmitInt(lines, prefix+".category", int(diagnostic.Category()))
	oracleCheckSourceEmitInt(lines, prefix+".pos", diagnostic.Pos())
	oracleCheckSourceEmitInt(lines, prefix+".end", diagnostic.End())
	oracleCheckSourceEmitInt(lines, prefix+".len", diagnostic.Len())
	oracleCheckSourceEmit(lines, prefix+".key", string(diagnostic.MessageKey()))
	oracleCheckSourceEmit(lines, prefix+".text", diagnostic.String())
	oracleCheckSourceEmit(lines, prefix+".file", fileName)
	oracleCheckSourceEmitBool(lines, prefix+".skipped", diagnostic.SkippedOnNoEmit())
	oracleCheckSourceEmitBool(lines, prefix+".unnecessary", diagnostic.ReportsUnnecessary())
	oracleCheckSourceEmitBool(lines, prefix+".deprecated", diagnostic.ReportsDeprecated())
	oracleCheckSourceEmitStrings(lines, prefix+".args", diagnostic.MessageArgs())
	chain := diagnostic.MessageChain()
	oracleCheckSourceEmitBool(lines, prefix+".chain.nil", chain == nil)
	if chain != nil {
		oracleCheckSourceEmitInt(lines, prefix+".chain.length", len(chain))
		for index, item := range chain {
			oracleCheckSourceEmitDiagnostic(lines, fmt.Sprintf("%s.chain.%d", prefix, index), item, root)
		}
	}
	related := diagnostic.RelatedInformation()
	oracleCheckSourceEmitBool(lines, prefix+".related.nil", related == nil)
	if related != nil {
		oracleCheckSourceEmitInt(lines, prefix+".related.length", len(related))
		for index, item := range related {
			oracleCheckSourceEmitDiagnostic(lines, fmt.Sprintf("%s.related.%d", prefix, index), item, root)
		}
	}
}

func oracleCheckSourceCollectInferredVariables(root *ast.Node) []*ast.Node {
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

func oracleCheckSourceEmitInferredTypes(lines *[]string, prefix string, c *Checker, file *ast.SourceFile) {
	declarations := oracleCheckSourceCollectInferredVariables(file.AsNode())
	oracleCheckSourceEmitInt(lines, prefix+".inferred.count", len(declarations))
	for index, declaration := range declarations {
		item := fmt.Sprintf("%s.inferred.%d", prefix, index)
		oracleCheckSourceEmitInt(lines, item+".pos", declaration.Pos())
		oracleCheckSourceEmitInt(lines, item+".end", declaration.End())
		symbol := declaration.Symbol()
		if symbol == nil {
			panic("unannotated variable declaration has no symbol")
		}
		type_ := c.getTypeOfSymbol(symbol)
		oracleCheckSourceEmit(lines, item+".type", c.TypeToString(type_))
		oracleCheckSourceEmitInt(lines, item+".flags", int(uint32(type_.flags)))
		oracleCheckSourceEmitInt(lines, item+".objectFlags", int(uint32(type_.objectFlags)))
		oracleCheckSourceEmitInt(lines, item+".kind", int(uint8(type_.kind)))
	}
}

// RunTSCSCheckSourceOracle obtains real checker diagnostics twice per Program
// source file, preserving upstream Program ordering and per-file check state.
func RunTSCSCheckSourceOracle(
	program Program,
	c *Checker,
	normalizeRoot string,
	includeSuggestions bool,
) []string {
	ctx := context.Background()
	var lines []string
	files := program.SourceFiles()
	oracleCheckSourceEmitInt(&lines, "fileCount", len(files))
	for index, file := range files {
		prefix := fmt.Sprintf("file.%d", index)
		oracleCheckSourceEmit(
			&lines,
			prefix+".path",
			oracleCheckSourceNormalize(file.FileName().AsString(), normalizeRoot),
		)
		first := c.GetDiagnostics(ctx, file)
		oracleCheckSourceEmitDiagnostics(&lines, prefix+".first", first, normalizeRoot)
		second := c.GetDiagnostics(ctx, file)
		oracleCheckSourceEmitDiagnostics(&lines, prefix+".second", second, normalizeRoot)
		if includeSuggestions {
			suggestionFirst := c.GetSuggestionDiagnostics(ctx, file)
			oracleCheckSourceEmitDiagnostics(&lines, prefix+".suggestionsFirst", suggestionFirst, normalizeRoot)
			suggestionSecond := c.GetSuggestionDiagnostics(ctx, file)
			oracleCheckSourceEmitDiagnostics(&lines, prefix+".suggestionsSecond", suggestionSecond, normalizeRoot)
			errorsAfterSuggestions := c.GetDiagnostics(ctx, file)
			oracleCheckSourceEmitDiagnostics(&lines, prefix+".errorsAfterSuggestions", errorsAfterSuggestions, normalizeRoot)
		}
		oracleCheckSourceEmitInferredTypes(&lines, prefix, c, file)
	}
	return lines
}
