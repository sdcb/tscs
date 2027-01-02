// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Apache-2.0 modifications: temporary compiler overlay obtaining the real
// Program checker for the Checker/Functions differential oracle.

package compiler

import (
	"context"

	"github.com/microsoft/TypeScript/tsc/internal/checker"
)

// RunTSCSCheckFuncOracle acquires the cached Program checker and delegates
// function-slice observations to the temporary checker overlay.
func RunTSCSCheckFuncOracle(program *Program, normalizeRoot string) []string {
	ctx := context.Background()
	c, release := program.GetTypeChecker(ctx)
	defer release()
	return checker.RunTSCSCheckFuncOracle(program, c, normalizeRoot)
}
