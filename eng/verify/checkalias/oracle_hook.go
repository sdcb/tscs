// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: offline oracle wrappers compiled only into a temporary
// overlay of the pinned upstream checker package for alias differential checks.

package checker

import "github.com/microsoft/TypeScript/tsc/internal/ast"

// TSCSGetImmediateAliasedSymbol exposes the unexported immediate alias target.
func TSCSGetImmediateAliasedSymbol(c *Checker, symbol *ast.Symbol) *ast.Symbol {
	return c.getImmediateAliasedSymbol(symbol)
}

// TSCSGetTypeOnlyAliasDeclaration exposes the type-only alias marker.
func TSCSGetTypeOnlyAliasDeclaration(c *Checker, symbol *ast.Symbol) *ast.Node {
	return c.getTypeOnlyAliasDeclaration(symbol)
}

// TSCSGetSymbolFlags exposes combined alias target flags used by name lookup.
func TSCSGetSymbolFlags(c *Checker, symbol *ast.Symbol) ast.SymbolFlags {
	return c.getSymbolFlags(symbol)
}
