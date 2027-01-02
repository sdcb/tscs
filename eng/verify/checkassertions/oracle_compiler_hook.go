// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/compiler/program.go and checkerpool.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: offline compiler overlay obtaining the real cached
// Program checker for assertion-slice verification.

package compiler

import (
	"context"

	"github.com/microsoft/TypeScript/tsc/internal/checker"
)

// RunTSCSCheckAssertionsOracle acquires the real checker for the Program and
// delegates to the checker-package overlay hook.
func RunTSCSCheckAssertionsOracle(program *Program, occurrence int, normalizeRoot string) []string {
	ctx := context.Background()
	c, release := program.GetTypeChecker(ctx)
	defer release()
	return checker.RunTSCSCheckAssertionsOracle(program, c, occurrence, normalizeRoot)
}
