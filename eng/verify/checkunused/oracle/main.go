// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/compiler/program.go and internal/checker/checker.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: offline Go oracle entry for unused-identifier diagnostics.

package main

import (
	"context"
	"encoding/json"
	"fmt"
	"os"
	"sort"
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

type oracleRequest struct {
	ID                 string   `json:"id"`
	Mode               string   `json:"mode"`
	Root               string   `json:"root"`
	Config             string   `json:"config"`
	Source             string   `json:"source"`
	NoUnusedLocals     bool     `json:"noUnusedLocals"`
	NoUnusedParameters bool     `json:"noUnusedParameters"`
	SuggestionsFirst   bool     `json:"suggestionsFirst"`
	ReferencedNames    []string `json:"referencedNames"`
}

type oracleResponse struct {
	ID    string   `json:"id"`
	Error string   `json:"error"`
	Lines []string `json:"lines"`
}

func main() {
	var requests []oracleRequest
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

func run(request oracleRequest) (result oracleResponse) {
	result.ID = request.ID
	result.Lines = []string{}
	defer func() {
		if recovered := recover(); recovered != nil {
			result.Error = fmt.Sprintf("panic: %v", recovered)
		}
	}()
	if request.Mode == "bound" {
		result.Lines = checker.RunTSCSCheckUnusedBoundOracle(
			request.Source,
			request.NoUnusedLocals,
			request.NoUnusedParameters,
			request.ReferencedNames,
		)
		return result
	}

	rootText := strings.TrimRight(strings.ReplaceAll(request.Root, "\\", "/"), "/")
	rootDirectory := tspath.RootedDirectoryPathFromAbsolute(rootText)
	configFileName := rootDirectory.ResolveFile(request.Config)
	fs := bundled.WrapFS(osvfs.FS())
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
	host := compiler.NewCompilerHost(fs, bundled.LibPath(), nil, nil, nil)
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
	ctx := context.Background()
	c, release := program.GetTypeChecker(ctx)
	defer release()
	files := selectFiles(program.SourceFiles(), rootText)
	result.Lines = runFull(c, files, rootText, request.SuggestionsFirst)
	return result
}

func runFull(c *checker.Checker, files []*ast.SourceFile, rootText string, suggestionsFirst bool) []string {
	lines := []string{fmt.Sprintf("fileCount\t%d", len(files))}
	ctx := context.Background()
	for index, file := range files {
		prefix := fmt.Sprintf("file.%d", index)
		lines = append(lines, prefix+".path\t"+normalizePath(file.FileName().AsString(), rootText))
		var errorsFirst, suggestionsFirstDiagnostics, errorsSecond, suggestionsSecond []*ast.Diagnostic
		if suggestionsFirst {
			suggestionsFirstDiagnostics = c.GetSuggestionDiagnostics(ctx, file)
			errorsFirst = c.GetDiagnostics(ctx, file)
			suggestionsSecond = c.GetSuggestionDiagnostics(ctx, file)
			errorsSecond = c.GetDiagnostics(ctx, file)
		} else {
			errorsFirst = c.GetDiagnostics(ctx, file)
			suggestionsFirstDiagnostics = c.GetSuggestionDiagnostics(ctx, file)
			errorsSecond = c.GetDiagnostics(ctx, file)
			suggestionsSecond = c.GetSuggestionDiagnostics(ctx, file)
		}
		checker.EmitTSCSCheckUnusedSet(&lines, prefix+".errorsFirst", errorsFirst, rootText)
		checker.EmitTSCSCheckUnusedSet(&lines, prefix+".suggestionsFirst", suggestionsFirstDiagnostics, rootText)
		checker.EmitTSCSCheckUnusedSet(&lines, prefix+".errorsSecond", errorsSecond, rootText)
		checker.EmitTSCSCheckUnusedSet(&lines, prefix+".suggestionsSecond", suggestionsSecond, rootText)
	}
	return lines
}

func selectFiles(files []*ast.SourceFile, rootText string) []*ast.SourceFile {
	type entry struct {
		path string
		file *ast.SourceFile
	}
	var selected []entry
	for _, file := range files {
		path := normalizePath(file.FileName().AsString(), rootText)
		if strings.HasPrefix(path, "<ROOT>/src/") {
			selected = append(selected, entry{path: path, file: file})
		}
	}
	sort.SliceStable(selected, func(i int, j int) bool {
		return selected[i].path < selected[j].path
	})
	result := make([]*ast.SourceFile, len(selected))
	for index, item := range selected {
		result[index] = item.file
	}
	return result
}

func normalizePath(value string, root string) string {
	value = strings.ReplaceAll(value, "\\", "/")
	root = strings.TrimRight(strings.ReplaceAll(root, "\\", "/"), "/")
	if root == "" {
		return value
	}
	lowerValue := strings.ToLower(value)
	lowerRoot := strings.ToLower(root)
	for {
		index := strings.Index(lowerValue, lowerRoot)
		if index < 0 {
			return value
		}
		value = value[:index] + "<ROOT>" + value[index+len(root):]
		lowerValue = strings.ToLower(value)
	}
}

func fatal(format string, args ...any) {
	fmt.Fprintf(os.Stderr, format+"\n", args...)
	os.Exit(2)
}
