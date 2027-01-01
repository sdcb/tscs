// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Upstream files: .reference/TypeScript/tsc/internal/compiler/program.go and checkerpool.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: offline compiler overlay hook that acquires real
// Program diagnostics and cached Checker instances for oracle observation.

package compiler

import (
	"context"

	"github.com/microsoft/TypeScript/tsc/internal/checker"
)

// RunTSCSCheckProgramOracle observes the real compiler Program and its cached
// Checker through the checker-package overlay hook.
func RunTSCSCheckProgramOracle(program *Program, normalizeRoot string) []string {
	files := program.SourceFiles()
	initialBound := make([]bool, len(files))
	lookupPath := make([]bool, len(files))
	lookupName := make([]bool, len(files))
	for index, file := range files {
		initialBound[index] = file.IsBound()
		lookupPath[index] = program.GetSourceFileByPath(file.PathKey()) == file
		lookupName[index] = program.GetSourceFile(file.FileName()) == file
	}

	ctx := context.Background()
	first, releaseFirst := program.GetTypeChecker(ctx)
	releaseFirst()
	second, releaseSecond := program.GetTypeChecker(ctx)
	releaseSecond()
	bindDiagnostics := program.GetBindDiagnostics(ctx, nil)
	independent, _ := checker.NewChecker(program, nil)
	return checker.RunTSCSCheckProgramOracle(
		program,
		first,
		second,
		independent,
		initialBound,
		lookupPath,
		lookupName,
		bindDiagnostics,
		normalizeRoot,
	)
}
