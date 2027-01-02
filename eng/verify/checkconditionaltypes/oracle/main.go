// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/checker/checker.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: entry point for the temporary conditional-types oracle package.

package main

import (
	"os"

	"github.com/microsoft/TypeScript/tsc/internal/checker"
)

func main() {
	if len(os.Args) != 3 {
		panic("usage: oracle <requests.json> <observations.txt>")
	}
	input, err := os.Open(os.Args[1])
	if err != nil {
		panic(err)
	}
	defer input.Close()
	output, err := os.Create(os.Args[2])
	if err != nil {
		panic(err)
	}
	defer output.Close()
	if err := checker.RunTSCSConditionalTypesOracle(input, output); err != nil {
		panic(err)
	}
}
