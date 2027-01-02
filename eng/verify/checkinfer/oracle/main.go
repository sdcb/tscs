// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: .reference/TypeScript/tsc/internal/checker/inference.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: entry point for the temporary checker inference oracle package.

package main

import (
	"bufio"
	"fmt"
	"os"

	"github.com/microsoft/TypeScript/tsc/internal/checker"
)

func main() {
	w := bufio.NewWriter(os.Stdout)
	for _, line := range checker.RunTSCSInferOracle() {
		if _, err := fmt.Fprintln(w, line); err != nil {
			panic(err)
		}
	}
	if err := w.Flush(); err != nil {
		panic(err)
	}
}
