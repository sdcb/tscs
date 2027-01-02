// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/compiler/program.go and
// .reference/TypeScript/tsc/internal/compiler/checkerpool.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: temporary compiler-package oracle hook that acquires the real
// Program checker and delegates assignment verification to the checker overlay hook.

package compiler

import (
	"context"

	"github.com/microsoft/TypeScript/tsc/internal/checker"
)

// RunTSCSCheckAssignmentOracle acquires the real cached Program checker.
func RunTSCSCheckAssignmentOracle(program *Program, mode string, normalizeRoot string) []string {
	ctx := context.Background()
	c, release := program.GetTypeChecker(ctx)
	defer release()
	return checker.RunTSCSCheckAssignmentOracle(program, c, mode, normalizeRoot)
}
