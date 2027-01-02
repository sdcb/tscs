// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: offline oracle wrappers compiled only into a temporary
// overlay of the pinned upstream checker package for entity-name differential checks.

package checker

import "github.com/microsoft/TypeScript/tsc/internal/ast"

// TSCSResolveEntityName exposes the unexported entity-name resolver.
func TSCSResolveEntityName(c *Checker, name *ast.Node, meaning ast.SymbolFlags, ignoreErrors bool, dontResolveAlias bool, location *ast.Node) *ast.Symbol {
	return c.resolveEntityName(name, meaning, ignoreErrors, dontResolveAlias, location)
}

// TSCSResolveTypeReferenceName exposes the unexported type-reference wrapper.
func TSCSResolveTypeReferenceName(c *Checker, typeReference *ast.Node, meaning ast.SymbolFlags, ignoreErrors bool) *ast.Symbol {
	return c.resolveTypeReferenceName(typeReference, meaning, ignoreErrors)
}

// TSCSGetTypeFromTypeNode exposes the declared type-reference path.
func TSCSGetTypeFromTypeNode(c *Checker, node *ast.Node) *Type {
	return c.getTypeFromTypeNode(node)
}

// TSCSGetTypeOnlyAliasDeclaration exposes the type-only marker link.
func TSCSGetTypeOnlyAliasDeclaration(c *Checker, symbol *ast.Symbol) *ast.Node {
	return c.getTypeOnlyAliasDeclaration(symbol)
}

// TSCSResetDiagnostics clears the real checker diagnostic collection between probes.
func TSCSResetDiagnostics(c *Checker) {
	c.diagnostics = ast.DiagnosticsCollection{}
}

// TSCSGetDiagnostics returns the real checker diagnostics for one source file.
func TSCSGetDiagnostics(c *Checker, file *ast.SourceFile) []*ast.Diagnostic {
	return c.diagnostics.GetDiagnosticsForFile(file)
}

// TSCSGetTypeFlags exposes type flags for differential output.
func TSCSGetTypeFlags(t *Type) uint32 {
	if t == nil {
		return 0
	}
	return uint32(t.Flags())
}

// TSCSGetTypeObjectFlags exposes object flags for differential output.
func TSCSGetTypeObjectFlags(t *Type) uint32 {
	if t == nil {
		return 0
	}
	return uint32(t.ObjectFlags())
}

// TSCSGetTypeSymbol exposes the type symbol for differential output.
func TSCSGetTypeSymbol(t *Type) *ast.Symbol {
	if t == nil {
		return nil
	}
	return t.Symbol()
}

// TSCSGetTypeAliasSymbol exposes the type alias symbol for differential output.
func TSCSGetTypeAliasSymbol(t *Type) *ast.Symbol {
	if t == nil {
		return nil
	}
	alias := t.Alias()
	if alias == nil {
		return nil
	}
	return alias.Symbol()
}
