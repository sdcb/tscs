// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/compiler/program.go, internal/checker/checker.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: offline real-Program oracle for this/super diagnostics
// and direct expression observations through a temporary checker overlay.

package main

import (
	"context"
	"encoding/base64"
	"encoding/json"
	"fmt"
	"os"
	"strconv"
	"strings"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/checker"
	"github.com/microsoft/TypeScript/tsc/internal/compiler"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/tsoptions"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
	"github.com/microsoft/TypeScript/tsc/internal/vfs/osvfs"
)

type oracleCase struct {
	ID                string `json:"id"`
	Root              string `json:"root"`
	Mode              string `json:"mode"`
	TargetKind        int    `json:"targetKind"`
	NodeIndex         int    `json:"nodeIndex"`
	IncludeGlobalThis bool   `json:"includeGlobalThis"`
}

type oracleResponse struct {
	ID    string   `json:"id"`
	Error string   `json:"error"`
	Lines []string `json:"lines"`
}

func main() {
	var requests []oracleCase
	if err := json.NewDecoder(os.Stdin).Decode(&requests); err != nil {
		fatal("decode requests: %v", err)
	}

	responses := make([]oracleResponse, 0, len(requests))
	for _, request := range requests {
		responses = append(responses, run(request))
	}

	encoder := json.NewEncoder(os.Stdout)
	encoder.SetEscapeHTML(false)
	if err := encoder.Encode(responses); err != nil {
		fatal("encode responses: %v", err)
	}
}

func run(request oracleCase) (result oracleResponse) {
	result.ID = request.ID
	result.Lines = []string{}
	defer func() {
		if recovered := recover(); recovered != nil {
			result.Error = fmt.Sprintf("panic: %v", recovered)
		}
	}()

	rootText := strings.TrimRight(strings.ReplaceAll(request.Root, "\\", "/"), "/")
	root := tspath.RootedDirectoryPathFromAbsolute(rootText)
	sourceFileName := root.ResolveFile("src/main.ts")
	configFileName := root.ResolveFile("tsconfig.json")
	fs := osvfs.FS()
	parsed, _ := tsoptions.GetParsedCommandLineOfConfigFile(
		configFileName,
		nil,
		nil,
		tsoptions.NewDefaultParseConfigHost(fs),
		nil,
	)
	if parsed == nil {
		result.Error = "config"
		return result
	}

	host := compiler.NewCompilerHost(fs, root, nil, nil, nil)
	program, err := compiler.NewProgram(context.Background(), compiler.ProgramOptions{
		ProgramConfig: compiler.ProgramConfig{
			Config:         parsed,
			SingleThreaded: core.TSTrue,
		},
		ProgramHosts: compiler.ProgramHosts{Host: host},
	})
	if err != nil {
		result.Error = "program: " + err.Error()
		return result
	}
	file := program.GetSourceFile(sourceFileName)
	if file == nil {
		result.Error = "source file not found"
		return result
	}

	if request.Mode == "source" {
		result.Lines = runSource(program, file)
		return result
	}

	ctx := context.Background()
	c, release := program.GetTypeChecker(ctx)
	defer release()
	result.Lines = checker.RunTSCSCheckThisExpressionOracle(
		c,
		file,
		request.TargetKind,
		request.NodeIndex,
		request.IncludeGlobalThis,
	)
	return result
}

func runSource(program *compiler.Program, file *ast.SourceFile) []string {
	lines := []string{}
	ctx := context.Background()
	syntax := program.GetSyntacticDiagnostics(ctx, file)
	if len(syntax) != 0 {
		lines = append(lines, "status\tsyntax")
		emitSourceDiagnostics(&lines, syntax)
		return lines
	}
	semantic := program.GetSemanticDiagnostics(ctx, file)
	if len(semantic) != 0 {
		lines = append(lines, "status\tsemantic")
		emitSourceDiagnostics(&lines, semantic)
		return lines
	}
	lines = append(lines, "status\tsuccess")
	return lines
}

func sourceB64(value string) string {
	return base64.StdEncoding.EncodeToString([]byte(value))
}

func emitSourceDiagnostic(lines *[]string, prefix string, diagnostic *ast.Diagnostic, related bool) {
	relatedCount := strconv.Itoa(len(diagnostic.RelatedInformation()))
	if related {
		relatedCount = "-"
	}
	*lines = append(*lines, strings.Join([]string{
		prefix,
		strconv.FormatInt(int64(diagnostic.Code()), 10),
		strconv.Itoa(int(diagnostic.Category())),
		strconv.Itoa(diagnostic.Pos()),
		strconv.Itoa(diagnostic.End()),
		sourceB64(diagnostic.String()),
		relatedCount,
	}, "\t"))
}

func emitSourceDiagnostics(lines *[]string, diagnostics []*ast.Diagnostic) {
	for index, diagnostic := range diagnostics {
		emitSourceDiagnostic(lines, fmt.Sprintf("diag.%d", index), diagnostic, false)
		for relatedIndex, related := range diagnostic.RelatedInformation() {
			emitSourceDiagnostic(
				lines,
				fmt.Sprintf("diag.related.%d.%d", index, relatedIndex),
				related,
				true,
			)
		}
	}
}

func fatal(format string, args ...any) {
	fmt.Fprintf(os.Stderr, format+"\n", args...)
	os.Exit(2)
}
