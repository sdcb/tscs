// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Exposes the real checker diagnostic collection through a temporary Go overlay.

package checker

import "github.com/microsoft/TypeScript/tsc/internal/ast"

// TSCSGetAugmentationDiagnostics returns every checker diagnostic in upstream order.
func TSCSGetAugmentationDiagnostics(c *Checker) []*ast.Diagnostic {
	return c.diagnostics.GetDiagnostics()
}
