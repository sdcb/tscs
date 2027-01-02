// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/compiler/program.go and compiler/checkerpool.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: offline compiler overlay hook that obtains the real
// Program checker and runs checker.GetDiagnostics for source-checking verification.

package compiler

import (
	"context"

	"github.com/microsoft/TypeScript/tsc/internal/checker"
)

// RunTSCSCheckSourceOracle acquires the real cached checker for the Program and
// delegates source checking to the checker-package overlay hook.
func RunTSCSCheckSourceOracle(program *Program, normalizeRoot string, includeSuggestions bool) []string {
	ctx := context.Background()
	c, release := program.GetTypeChecker(ctx)
	defer release()
	return checker.RunTSCSCheckSourceOracle(program, c, normalizeRoot, includeSuggestions)
}
