// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/compiler/program.go and
// .reference/TypeScript/tsc/internal/checker/checker.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: runs the real upstream Program, Checker, and
// checkImportDeclaration over shared multi-file fixtures and emits diagnostics.

package main

import (
	"context"
	"encoding/json"
	"fmt"
	"os"
	"path/filepath"
	"strings"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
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
		panic("usage: CheckImportsVerifier --fixture-root <directory>")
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
	diagnostics := checker.TSCSCheckImportDeclarations(c, program.SourceFiles())
	fmt.Printf("%s\tdiagnostic.count\t%d\n", request.ID, len(diagnostics))
	for index, diagnostic := range diagnostics {
		fmt.Printf("%s\tdiagnostic.%d\t%s\n", request.ID, index, describeDiagnostic(diagnostic, rootText))
	}
}

func describeDiagnostic(diagnostic *ast.Diagnostic, root string) string {
	fileName := "-"
	if diagnostic.File() != nil {
		fileName = normalize(diagnostic.File().FileName().AsString(), root)
	}
	args := "-"
	if len(diagnostic.MessageArgs()) != 0 {
		parts := make([]string, 0, len(diagnostic.MessageArgs()))
		for _, value := range diagnostic.MessageArgs() {
			parts = append(parts, escape(normalize(value, root)))
		}
		args = strings.Join(parts, ",")
	}
	related := "-"
	if len(diagnostic.RelatedInformation()) != 0 {
		parts := make([]string, 0, len(diagnostic.RelatedInformation()))
		for _, value := range diagnostic.RelatedInformation() {
			relatedFile := "-"
			if value.File() != nil {
				relatedFile = normalize(value.File().FileName().AsString(), root)
			}
			parts = append(parts, fmt.Sprintf("%s|%d|%d|%d", relatedFile, value.Pos(), value.Len(), value.Code()))
		}
		related = strings.Join(parts, ";")
	}
	return fmt.Sprintf(
		"%s|%d|%d|%d|%d|%s|%s|%s",
		fileName,
		diagnostic.Pos(),
		diagnostic.Len(),
		diagnostic.Code(),
		int(diagnostic.Category()),
		escape(string(diagnostic.MessageKey())),
		args,
		related,
	)
}

func escape(value string) string {
	value = strings.ReplaceAll(value, "\\", "\\\\")
	value = strings.ReplaceAll(value, "\t", "\\t")
	value = strings.ReplaceAll(value, "\n", "\\n")
	return strings.ReplaceAll(value, "\r", "\\r")
}

func normalize(value string, root string) string {
	value = strings.ReplaceAll(value, "\\", "/")
	root = strings.TrimRight(strings.ReplaceAll(root, "\\", "/"), "/")
	if root == "" {
		return value
	}
	for {
		index := strings.Index(strings.ToLower(value), strings.ToLower(root))
		if index < 0 {
			return value
		}
		value = value[:index] + "<ROOT>" + value[index+len(root):]
	}
}
