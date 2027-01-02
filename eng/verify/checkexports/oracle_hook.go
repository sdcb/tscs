// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go,
// grammarchecks.go, links.go, and types.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: offline oracle hook compiled only into a temporary
// overlay of the pinned upstream checker package for export-checking differentials.

package checker

import (
	"fmt"
	"sort"
	"strings"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
)

func exportHookEscape(value string) string {
	value = strings.ReplaceAll(value, `\`, `\\`)
	value = strings.ReplaceAll(value, "\r", `\r`)
	value = strings.ReplaceAll(value, "\n", `\n`)
	return strings.ReplaceAll(value, "\t", `\t`)
}

func exportHookNormalize(value string, root string) string {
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

func exportHookEmit(lines *[]string, key string, value string) {
	*lines = append(*lines, key+"\t"+exportHookEscape(value))
}

func exportHookNode(node *ast.Node, root string) string {
	if node == nil {
		return "-"
	}
	fileName := "<none>"
	if file := ast.GetSourceFileOfNode(node); file != nil {
		fileName = exportHookNormalize(file.FileName().AsString(), root)
	}
	return fmt.Sprintf("%s@%d:%d:%d", fileName, node.Pos(), node.End(), int(node.Kind))
}

func exportHookSymbol(symbol *ast.Symbol, root string) string {
	if symbol == nil {
		return "-"
	}
	declarations := make([]string, 0, len(symbol.Declarations()))
	for _, declaration := range symbol.Declarations() {
		declarations = append(declarations, exportHookNode(declaration, root))
	}
	return fmt.Sprintf(
		"%s|%d|%s|%s",
		ast.EscapeSymbolName(symbol.Name()),
		uint32(symbol.Flags()),
		strings.Join(declarations, ","),
		exportHookNode(symbol.ValueDeclaration(), root))
}

func exportHookDiagnostic(diagnostic *ast.Diagnostic, root string) string {
	if diagnostic == nil {
		return "-"
	}
	fileName := "-"
	if diagnostic.File() != nil {
		fileName = exportHookNormalize(diagnostic.File().FileName().AsString(), root)
	}
	related := diagnostic.RelatedInformation()
	relatedParts := make([]string, 0, len(related))
	for _, item := range related {
		relatedParts = append(relatedParts, exportHookDiagnosticBrief(item, root))
	}
	return fmt.Sprintf(
		"%s|%d|%d|%d|%d|%d|%s|%s|chain=%d|related=%s",
		fileName,
		diagnostic.Pos(),
		diagnostic.End(),
		diagnostic.Len(),
		diagnostic.Code(),
		int(diagnostic.Category()),
		string(diagnostic.MessageKey()),
		strings.Join(diagnostic.MessageArgs(), "\x1f"),
		len(diagnostic.MessageChain()),
		strings.Join(relatedParts, ";"))
}

func exportHookDiagnosticBrief(diagnostic *ast.Diagnostic, root string) string {
	if diagnostic == nil {
		return "-"
	}
	fileName := "-"
	if diagnostic.File() != nil {
		fileName = exportHookNormalize(diagnostic.File().FileName().AsString(), root)
	}
	return fmt.Sprintf(
		"%s:%d:%d:%d:%d:%d:%s:%s",
		fileName,
		diagnostic.Pos(),
		diagnostic.End(),
		diagnostic.Len(),
		diagnostic.Code(),
		int(diagnostic.Category()),
		string(diagnostic.MessageKey()),
		strings.Join(diagnostic.MessageArgs(), "\x1f"))
}

// RunTSCSCheckExportsOracle invokes the exact upstream export entry points on each
// file, then exposes diagnostics and link state shared by the C# slice verifier.
func RunTSCSCheckExportsOracle(c *Checker, program Program, normalizeRoot string) []string {
	// Isolate diagnostics produced by the export slice from eager global-type initialization
	// performed by the full upstream checker constructor.
	c.diagnostics = ast.DiagnosticsCollection{}
	var lines []string
	files := program.SourceFiles()
	for _, file := range files {
		var checkExports func(*ast.Node) bool
		checkExports = func(node *ast.Node) bool {
			switch node.Kind {
			case ast.KindExportDeclaration:
				c.checkExportDeclaration(node)
				return false
			case ast.KindExportAssignment:
				c.checkExportAssignment(node)
				return false
			}
			return node.ForEachChild(checkExports)
		}
		for _, statement := range file.Statements.Nodes {
			checkExports(statement)
		}
		if ast.IsExternalOrCommonJSModule(file) {
			c.checkExternalModuleExports(file.AsNode())
		}
	}

	diagnostics := c.diagnostics.GetDiagnostics()
	exportHookEmit(&lines, "diagnostic.count", fmt.Sprintf("%d", len(diagnostics)))
	for index, diagnostic := range diagnostics {
		exportHookEmit(
			&lines,
			fmt.Sprintf("diagnostic.%d", index),
			exportHookDiagnostic(diagnostic, normalizeRoot))
	}

	var linkLines []string
	for _, file := range files {
		var visit func(*ast.Node) bool
		visit = func(node *ast.Node) bool {
			if symbol := node.Symbol(); symbol != nil && symbol.Flags()&ast.SymbolFlagsAlias != 0 {
				links := c.aliasSymbolLinks.Get(symbol)
				key := fmt.Sprintf(
					"alias.%s@%d:%d",
					exportHookNormalize(file.FileName().AsString(), normalizeRoot),
					node.Pos(),
					int(node.Kind))
				value := fmt.Sprintf(
					"referenced=%t;flags=%d;target=%s;typeOnly=%s",
					links.referenced,
					uint32(symbol.Flags()),
					exportHookSymbol(links.aliasTarget, normalizeRoot),
					exportHookNode(links.typeOnlyDeclaration, normalizeRoot))
				exportHookEmit(&linkLines, key, value)
			}
			if node.Kind == ast.KindImportAttributes {
				links := c.typeNodeLinks.Get(node)
				typeDescription := "-"
				if links.resolvedType != nil {
					typeDescription = fmt.Sprintf(
						"%d|%d",
						uint32(links.resolvedType.flags),
						uint32(links.resolvedType.objectFlags))
				}
				key := fmt.Sprintf(
					"attributes.%s@%d:%d",
					exportHookNormalize(file.FileName().AsString(), normalizeRoot),
					node.Pos(),
					node.End())
				exportHookEmit(&linkLines, key, typeDescription)
			}
			return node.ForEachChild(visit)
		}
		for _, statement := range file.Statements.Nodes {
			visit(statement)
		}
		if ast.IsExternalOrCommonJSModule(file) && file.Symbol != nil {
			links := c.moduleSymbolLinks.Get(file.Symbol)
			exportHookEmit(
				&linkLines,
				"module."+exportHookNormalize(file.FileName().AsString(), normalizeRoot)+".exportsChecked",
				fmt.Sprintf("%t", links.exportsChecked))
		}
	}
	sort.Strings(linkLines)
	lines = append(lines, linkLines...)

	return lines
}
