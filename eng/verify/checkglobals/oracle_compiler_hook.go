// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/compiler/program.go and checkerpool.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: offline compiler overlay hook that acquires the real
// cached Checker for Checker/Globals differential observation.

package compiler

import (
	"context"

	"github.com/microsoft/TypeScript/tsc/internal/checker"
)

// RunTSCSCheckGlobalsOracle observes the real Program and its initialized Checker.
func RunTSCSCheckGlobalsOracle(program *Program, normalizeRoot string) []string {
	ctx := context.Background()
	checkerInstance, release := program.GetTypeChecker(ctx)
	lines := checker.RunTSCSCheckGlobalsOracle(checkerInstance, program, normalizeRoot)
	release()
	return lines
}
