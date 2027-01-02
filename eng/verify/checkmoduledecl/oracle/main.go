// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/compiler/program.go and
// .reference/TypeScript/tsc/internal/checker/checker.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: runs the real upstream Program and Checker over
// module/namespace fixtures and emits deterministic diagnostics and module state.

package main

import (
	"context"
	"encoding/json"
	"fmt"
	"os"
	"path/filepath"
	"strings"

	"github.com/microsoft/TypeScript/tsc/internal/bundled"
	"github.com/microsoft/TypeScript/tsc/internal/checker"
	"github.com/microsoft/TypeScript/tsc/internal/compiler"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/tsoptions"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
	"github.com/microsoft/TypeScript/tsc/internal/vfs/osvfs"
)

type caseRequest struct {
	ID   string `json:"Id"`
	Root string `json:"Root"`
}

func main() {
	fixtureRoot := ""
	args := os.Args[1:]
	for index := 0; index < len(args); index++ {
		if args[index] == "--fixture-root" && index+1 < len(args) {
			fixtureRoot = args[index+1]
			index++
			continue
		}
		panic("usage: CheckModuleDeclVerifier --fixture-root <directory>")
	}
	if fixtureRoot == "" {
		panic("missing --fixture-root")
	}
	absFixtureRoot, err := filepath.Abs(fixtureRoot)
	if err != nil {
		panic(err)
	}
	data, err := os.ReadFile(filepath.Join(absFixtureRoot, "cases.json"))
	if err != nil {
		panic(err)
	}
	var cases []caseRequest
	if err := json.Unmarshal(data, &cases); err != nil {
		panic(err)
	}

	for _, request := range cases {
		runCase(absFixtureRoot, request)
	}
}

func runCase(fixtureRoot string, request caseRequest) {
	root := filepath.Join(fixtureRoot, filepath.FromSlash(request.Root))
	rootText := strings.TrimRight(tspath.NormalizeSlashes(root), "/")
	rootDirectory := tspath.RootedDirectoryPathFromAbsolute(rootText)
	fs := bundled.WrapFS(osvfs.FS())
	parsed, readErrors := tsoptions.GetParsedCommandLineOfConfigFile(
		rootDirectory.ResolveFile("tsconfig.json"),
		nil,
		nil,
		tsoptions.NewDefaultParseConfigHost(fs),
		nil,
	)
	if parsed == nil {
		panic(fmt.Sprintf("config parse failed: %v", readErrors))
	}
	host := compiler.NewCompilerHost(fs, bundled.LibPath(), nil, nil, nil)
	program, err := compiler.NewProgram(context.Background(), compiler.ProgramOptions{
		ProgramConfig: compiler.ProgramConfig{
			Config:         parsed,
			SingleThreaded: core.TSTrue,
		},
		ProgramHosts: compiler.ProgramHosts{Host: host},
	})
	if err != nil {
		panic(err)
	}
	c, _ := checker.NewChecker(program, nil)
	lines := checker.TSCSCheckModuleDeclarationsSnapshot(c, program.SourceFiles(), rootText)
	for _, line := range lines {
		fmt.Printf("%s\t%s\n", request.ID, line)
	}
}
