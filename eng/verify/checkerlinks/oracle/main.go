// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/checker/links.go and clearablemap.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: entry point for the temporary checker-links oracle package.

package main

import (
	"os"

	"github.com/microsoft/TypeScript/tsc/internal/checker"
)

func main() {
	checker.RunCheckerLinksOracle(os.Stdout)
}
