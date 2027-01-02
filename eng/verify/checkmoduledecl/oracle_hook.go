// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: offline oracle wrapper compiled only into a temporary
// overlay of the pinned upstream checker package for module declaration differentials.

package checker

import (
	"fmt"
	"strings"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
)

func moduleHookEscape(value string) string {
	value = strings.ReplaceAll(value, `\`, `\\`)
	value = strings.ReplaceAll(value, "\r", `\r`)
	value = strings.ReplaceAll(value, "\n", `\n`)
	return strings.ReplaceAll(value, "\t", `\t`)
}

func moduleHookNormalize(value string, root string) string {
	value = strings.ReplaceAll(value, `\`, "/")
	root = strings.TrimRight(strings.ReplaceAll(root, `\`, "/"), "/")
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

func moduleHookEmit(lines *[]string, key string, value string) {
	*lines = append(*lines, key+"\t"+moduleHookEscape(value))
}

func moduleHookDescribeDiagnostic(diagnostic *ast.Diagnostic, root string) string {
	fileName := "-"
	if diagnostic.File() != nil {
		fileName = moduleHookNormalize(diagnostic.File().FileName().AsString(), root)
	}
	args := "-"
	if len(diagnostic.MessageArgs()) != 0 {
		parts := make([]string, 0, len(diagnostic.MessageArgs()))
		for _, value := range diagnostic.MessageArgs() {
			parts = append(parts, moduleHookEscape(moduleHookNormalize(value, root)))
		}
		args = strings.Join(parts, ",")
	}
	related := "-"
	if len(diagnostic.RelatedInformation()) != 0 {
		parts := make([]string, 0, len(diagnostic.RelatedInformation()))
		for _, value := range diagnostic.RelatedInformation() {
			relatedFile := "-"
			if value.File() != nil {
				relatedFile = moduleHookNormalize(value.File().FileName().AsString(), root)
			}
			parts = append(parts, fmt.Sprintf("%s|%d|%d|%d", relatedFile, value.Pos(), value.Len(), value.Code()))
		}
		related = strings.Join(parts, ";")
	}
	return fmt.Sprintf(
		"%s|%d|%d|%d|%d|%s|%s|%s",
		fileName,
		diagnostic.Pos(),
		diagnostic.Len(),
		diagnostic.Code(),
		int(diagnostic.Category()),
		moduleHookEscape(string(diagnostic.MessageKey())),
		args,
		related,
	)
}

// TSCSCheckModuleDeclarationsSnapshot invokes the real upstream
// checkModuleDeclaration on each outermost module declaration and exposes the
// resulting diagnostics and module/import-attributes state shared with C#.
func TSCSCheckModuleDeclarationsSnapshot(c *Checker, files []*ast.SourceFile, normalizeRoot string) []string {
	// Isolate diagnostics produced by this slice from checker-construction
	// diagnostics for unavailable lib globals.
	c.diagnostics = ast.DiagnosticsCollection{}
	baseline := len(c.diagnostics.GetDiagnostics())
	modules := []*ast.Node{}

	for _, file := range files {
		var visit func(*ast.Node)
		visit = func(node *ast.Node) {
			if node.Kind == ast.KindModuleDeclaration {
				c.checkModuleDeclaration(node)
				modules = append(modules, node)
				return
			}
			node.ForEachChild(func(child *ast.Node) bool {
				visit(child)
				return false
			})
		}
		for _, statement := range file.Statements.Nodes {
			visit(statement)
		}
	}

	diagnostics := c.diagnostics.GetDiagnostics()
	if baseline > len(diagnostics) {
		baseline = len(diagnostics)
	}
	var lines []string
	moduleHookEmit(&lines, "diagnostic.count", fmt.Sprintf("%d", len(diagnostics)-baseline))
	for index := baseline; index < len(diagnostics); index++ {
		moduleHookEmit(
			&lines,
			fmt.Sprintf("diagnostic.%d", index-baseline),
			moduleHookDescribeDiagnostic(diagnostics[index], normalizeRoot),
		)
	}

	moduleHookEmit(&lines, "module.count", fmt.Sprintf("%d", len(modules)))
	for index, node := range modules {
		prefix := fmt.Sprintf("module.%d", index)
		fileName := "<none>"
		if file := ast.GetSourceFileOfNode(node); file != nil {
			fileName = moduleHookNormalize(file.FileName().AsString(), normalizeRoot)
		}
		moduleHookEmit(
			&lines,
			prefix+".node",
			fmt.Sprintf(
				"%s@%d:%d:%d:%s",
				fileName,
				node.Pos(),
				node.End(),
				int(node.Kind),
				moduleHookEscape(node.Name().Text()),
			),
		)
		symbol := node.Symbol()
		if symbol == nil {
			moduleHookEmit(&lines, prefix+".symbol", "-")
			continue
		}
		moduleHookEmit(&lines, prefix+".symbol.flags", fmt.Sprintf("%d", uint32(symbol.Flags())))
		moduleHookEmit(&lines, prefix+".declarations", fmt.Sprintf("%d", len(symbol.Declarations())))
		moduleHookEmit(&lines, prefix+".state", fmt.Sprintf("%d", int(ast.GetModuleInstanceState(node))))
		attributesType := c.getTypeOfModuleImportAttributes(symbol)
		cachedAttributesType := c.getTypeOfModuleImportAttributes(symbol)
		attributesSymbol := "-"
		if attributesType.symbol != nil {
			attributesSymbol = ast.EscapeSymbolName(attributesType.symbol.Name())
		}
		moduleHookEmit(
			&lines,
			prefix+".attributes.type",
			fmt.Sprintf(
				"%d|%d|%s",
				uint32(attributesType.flags),
				uint32(attributesType.objectFlags),
				moduleHookEscape(attributesSymbol),
			),
		)
		moduleHookEmit(&lines, prefix+".attributes.cached", fmt.Sprintf("%t", attributesType == cachedAttributesType))
		moduleHookEmit(&lines, prefix+".attributes.empty", fmt.Sprintf("%t", attributesType == c.emptyObjectType))
	}
	return lines
}
