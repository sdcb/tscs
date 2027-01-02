// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: offline oracle wrapper compiled only into a temporary
// overlay of the pinned upstream checker package for import differential checks.

package checker

import "github.com/microsoft/TypeScript/tsc/internal/ast"

// TSCSCheckImportDeclarations runs the real upstream import declaration checks
// over every static import in the supplied source files and returns all checker
// diagnostics in upstream order.
func TSCSCheckImportDeclarations(c *Checker, files []*ast.SourceFile) []*ast.Diagnostic {
	baseline := len(c.diagnostics.GetDiagnostics())
	for _, file := range files {
		var visit func(*ast.Node) bool
		visit = func(node *ast.Node) bool {
			if node.Kind == ast.KindImportDeclaration || node.Kind == ast.KindJSImportDeclaration {
				c.checkImportDeclaration(node)
			}
			node.ForEachChild(visit)
			return false
		}
		file.AsNode().ForEachChild(visit)
	}
	diagnostics := c.diagnostics.GetDiagnostics()
	if baseline > len(diagnostics) {
		baseline = len(diagnostics)
	}
	return diagnostics[baseline:]
}
