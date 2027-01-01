// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/printer/utilities.go.
// Apache-2.0 modifications: exposes unexported upstream literal helpers to the offline oracle harness.

package printer

import "github.com/microsoft/TypeScript/tsc/internal/ast"

// OracleCanUseOriginalText exposes canUseOriginalText.
func OracleCanUseOriginalText(node *ast.Node, flags int) bool {
	return canUseOriginalText(node, getLiteralTextFlags(flags))
}

// OracleGetLiteralText exposes getLiteralText.
func OracleGetLiteralText(node *ast.Node, sourceFile *ast.SourceFile, flags int) string {
	return getLiteralText(node, sourceFile, getLiteralTextFlags(flags))
}
