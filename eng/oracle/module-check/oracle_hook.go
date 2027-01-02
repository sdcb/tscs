// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: offline oracle wrapper compiled only into a temporary
// overlay of the pinned upstream checker package for corpus module-check differentials.

package checker

import (
	"fmt"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
)

// TSCSCheckModuleNode clears accumulated checker diagnostics, invokes the exact
// upstream declaration-specific check method for node, and returns only the
// diagnostics produced by that invocation.
func TSCSCheckModuleNode(c *Checker, node *ast.Node) []*ast.Diagnostic {
	if c == nil {
		panic("nil checker")
	}
	if node == nil {
		panic("nil module-check node")
	}

	c.diagnostics = ast.DiagnosticsCollection{}
	switch node.Kind {
	case ast.KindImportDeclaration, ast.KindJSImportDeclaration:
		c.checkImportDeclaration(node)
	case ast.KindExportDeclaration:
		c.checkExportDeclaration(node)
	case ast.KindExportAssignment:
		c.checkExportAssignment(node)
	default:
		panic(fmt.Sprintf("unsupported module-check node kind %d", int(node.Kind)))
	}

	diagnostics := c.diagnostics.GetDiagnostics()
	if diagnostics == nil {
		return []*ast.Diagnostic{}
	}
	return diagnostics
}
