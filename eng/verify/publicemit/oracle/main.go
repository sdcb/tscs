// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/compiler/program.go and emitter.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: offline oracle that runs the real Go Program.Emit
// for single-file ESNext cases and reports UTF-8 output bytes and diagnostics.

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
	FileName             string `json:"fileName"`
	Text                 string `json:"text"`
	NewLine              int32  `json:"newLine"`
	RemoveComments       bool   `json:"removeComments"`
	EmitBOM              bool   `json:"emitBOM"`
	VerbatimModuleSyntax bool   `json:"verbatimModuleSyntax"`
	NoEmitOnError        bool   `json:"noEmitOnError"`
}

type oracleDiagnostic struct {
	Code     int32  `json:"code"`
	Category int    `json:"category"`
	Pos      int    `json:"pos"`
	End      int    `json:"end"`
	Message  string `json:"message"`
}

type oracleOutput struct {
	Name    string `json:"name"`
	TextHex string `json:"textHex"`
}

type oracleResult struct {
	Skipped      bool               `json:"skipped"`
	Diagnostics  []oracleDiagnostic `json:"diagnostics"`
	Files        []oracleOutput     `json:"files"`
	EmittedFiles []string           `json:"emittedFiles"`
}

func tristate(value bool) core.Tristate {
	if value {
		return core.TSTrue
	}
	return core.TSUnknown
}

func run(req oracleRequest) (oracleResult, error) {
	fileName := tspath.RootedFilePathFromNormalized(req.FileName)
	baseDirectory := tspath.RootedDirectoryPathFromNormalized("/")
	opts := &core.CompilerOptions{
		NoLib:                core.TSTrue,
		Target:               core.ScriptTargetESNext,
		Module:               core.ModuleKindESNext,
		NewLine:              core.NewLineKind(req.NewLine),
		RemoveComments:       tristate(req.RemoveComments),
		EmitBOM:              tristate(req.EmitBOM),
		VerbatimModuleSyntax: tristate(req.VerbatimModuleSyntax),
		NoEmitOnError:        tristate(req.NoEmitOnError),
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

	outputs := make([]oracleOutput, 0, 1)
	result := program.Emit(context.Background(), compiler.EmitOptions{
		WriteFile: func(outputName tspath.RootedFilePath, text string, _ *compiler.WriteFileData) error {
			outputs = append(outputs, oracleOutput{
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
			Pos:      diagnostic.Pos(),
			End:      diagnostic.End(),
			Message:  diagnostic.String(),
		})
	}
	emittedFiles := make([]string, 0, len(result.EmittedFiles))
	for _, emittedFile := range result.EmittedFiles {
		emittedFiles = append(emittedFiles, emittedFile.AsString())
	}

	return oracleResult{
		Skipped:      result.EmitSkipped,
		Diagnostics:  diagnostics,
		Files:        outputs,
		EmittedFiles: emittedFiles,
	}, nil
}

func main() {
	scanner := bufio.NewScanner(os.Stdin)
	scanner.Buffer(make([]byte, 64*1024), 4*1024*1024)
	encoder := json.NewEncoder(os.Stdout)
	for scanner.Scan() {
		var req oracleRequest
		if err := json.Unmarshal(scanner.Bytes(), &req); err != nil {
			panic(err)
		}
		result, err := run(req)
		if err != nil {
			panic(err)
		}
		if err := encoder.Encode(result); err != nil {
			panic(err)
		}
	}
	if err := scanner.Err(); err != nil {
		panic(err)
	}
}
