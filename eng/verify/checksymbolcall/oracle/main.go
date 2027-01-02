// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/compiler/program.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: offline real-program oracle entry for global Symbol
// call and unique-symbol freshness verification.

package main

import (
	"context"
	"encoding/json"
	"fmt"
	"os"
	"strings"

	"github.com/microsoft/TypeScript/tsc/internal/bundled"
	"github.com/microsoft/TypeScript/tsc/internal/compiler"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/tsoptions"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
	"github.com/microsoft/TypeScript/tsc/internal/vfs/osvfs"
)

type oracleRequest struct {
	ID                 string `json:"id"`
	Root               string `json:"root"`
	MainFile           string `json:"mainFile"`
	Occurrence         int    `json:"occurrence"`
	AllCalls           bool   `json:"allCalls"`
	IncludeDiagnostics bool   `json:"includeDiagnostics"`
	InspectProperties  bool   `json:"inspectProperties"`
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

	rootText := strings.TrimRight(strings.ReplaceAll(request.Root, "\\", "/"), "/")
	rootDirectory := tspath.RootedDirectoryPathFromAbsolute(rootText)
	configFileName := rootDirectory.ResolveFile("tsconfig.json")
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

	result.Lines = compiler.RunTSCSCheckSymbolCallOracle(
		program,
		request.MainFile,
		request.Occurrence,
		request.AllCalls,
		request.IncludeDiagnostics,
		request.InspectProperties,
		rootText,
	)
	return result
}

func fatal(format string, args ...any) {
	fmt.Fprintf(os.Stderr, format+"\n", args...)
	os.Exit(2)
}
