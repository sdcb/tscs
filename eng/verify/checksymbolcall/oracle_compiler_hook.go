// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/compiler/program.go and compiler/checkerpool.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: offline compiler overlay hook obtaining the real
// cached Program checker for global Symbol call verification.

package compiler

import (
	"context"

	"github.com/microsoft/TypeScript/tsc/internal/checker"
)

// RunTSCSCheckSymbolCallOracle acquires the real checker for the Program and
// delegates to the checker-package overlay hook.
func RunTSCSCheckSymbolCallOracle(
	program *Program,
	mainFile string,
	occurrence int,
	allCalls bool,
	includeDiagnostics bool,
	inspectProperties bool,
	normalizeRoot string,
) []string {
	ctx := context.Background()
	c, release := program.GetTypeChecker(ctx)
	defer release()
	return checker.RunTSCSCheckSymbolCallOracle(
		program,
		c,
		mainFile,
		occurrence,
		allCalls,
		includeDiagnostics,
		inspectProperties,
		normalizeRoot,
	)
}
