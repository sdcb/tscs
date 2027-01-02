// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/compiler/program.go (Program.Emit) and emitter.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: offline oracle that runs the real Go Program.Emit for
// target-selected expression downleveling and reports exact UTF-8 output bytes.

package main

import (
	"bufio"
	"context"
	"encoding/hex"
	"encoding/json"
	"fmt"
	"os"

	"github.com/microsoft/TypeScript/tsc/internal/compiler"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/tsoptions"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
	"github.com/microsoft/TypeScript/tsc/internal/vfs/vfstest"
)

type oracleRequest struct {
	FileName               string `json:"fileName"`
	Text                   string `json:"text"`
	Target                 int32  `json:"target"`
	UseDefineForClassFields int32  `json:"useDefineForClassFields"`
}

type oracleFile struct {
	Name    string `json:"name"`
	TextHex string `json:"textHex"`
}

type oracleDiagnostic struct {
	Code     int32  `json:"code"`
	Category int    `json:"category"`
	Message  string `json:"message"`
}

type oracleResult struct {
	Skipped     bool               `json:"skipped"`
	Files       []oracleFile       `json:"files"`
	Diagnostics []oracleDiagnostic `json:"diagnostics"`
	Error       string             `json:"error"`
}

func run(req oracleRequest) (oracleResult, error) {
	fileName := tspath.RootedFilePathFromNormalized(req.FileName)
	baseDirectory := tspath.RootedDirectoryPathFromNormalized("/")
	opts := &core.CompilerOptions{
		NoLib:                  core.TSTrue,
		Target:                 core.ScriptTarget(req.Target),
		Module:                 core.ModuleKindESNext,
		NewLine:                core.NewLineKindLF,
		RemoveComments:         core.TSTrue,
		VerbatimModuleSyntax:   core.TSTrue,
		UseDefineForClassFields: core.Tristate(req.UseDefineForClassFields),
	}

	files := map[string]string{req.FileName: req.Text}
	fs := vfstest.FromMap(files, tspath.CaseSensitive)
	host := compiler.NewCompilerHost(fs, baseDirectory, nil, nil, nil)
	config := tsoptions.NewParsedCommandLine(
		opts,
		[]tspath.RootedFilePath{fileName},
		nil,
		baseDirectory,
		tspath.CaseSensitive,
	)
	program, err := compiler.NewProgram(context.Background(), compiler.ProgramOptions{
		ProgramConfig: compiler.ProgramConfig{
			Config:               config,
			SingleThreaded:       core.TSTrue,
			SkipModuleResolution: true,
		},
		ProgramHosts: compiler.ProgramHosts{Host: host},
	})
	if err != nil {
		return oracleResult{}, err
	}

	outputs := make([]oracleFile, 0, 1)
	result := program.Emit(context.Background(), compiler.EmitOptions{
		WriteFile: func(outputName tspath.RootedFilePath, text string, _ *compiler.WriteFileData) error {
			outputs = append(outputs, oracleFile{
				Name:    outputName.AsString(),
				TextHex: hex.EncodeToString([]byte(text)),
			})
			return nil
		},
	})
	if result == nil {
		return oracleResult{}, fmt.Errorf("program emit returned nil without cancellation")
	}

	diagnostics := make([]oracleDiagnostic, 0, len(result.Diagnostics))
	for _, diagnostic := range result.Diagnostics {
		diagnostics = append(diagnostics, oracleDiagnostic{
			Code:     diagnostic.Code(),
			Category: int(diagnostic.Category()),
			Message:  diagnostic.String(),
		})
	}

	return oracleResult{
		Skipped:     result.EmitSkipped,
		Files:       outputs,
		Diagnostics: diagnostics,
	}, nil
}

func main() {
	scanner := bufio.NewScanner(os.Stdin)
	scanner.Buffer(make([]byte, 64*1024), 16*1024*1024)
	encoder := json.NewEncoder(os.Stdout)
	for scanner.Scan() {
		var req oracleRequest
		var result oracleResult
		if err := json.Unmarshal(scanner.Bytes(), &req); err != nil {
			result.Error = err.Error()
		} else {
			var err error
			result, err = run(req)
			if err != nil {
				result = oracleResult{Error: err.Error()}
			}
		}
		if result.Files == nil {
			result.Files = []oracleFile{}
		}
		if result.Diagnostics == nil {
			result.Diagnostics = []oracleDiagnostic{}
		}
		if err := encoder.Encode(result); err != nil {
			panic(err)
		}
	}
	if err := scanner.Err(); err != nil {
		panic(err)
	}
}
