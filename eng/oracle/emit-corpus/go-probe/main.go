// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/compiler/program.go and emitter.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: persistent single-file Program.Emit oracle for the
// locked emit corpus, returning exact UTF-8 output bytes and emit diagnostics.

package main

import (
	"bufio"
	"context"
	"encoding/base64"
	"encoding/json"
	"fmt"
	"os"

	"github.com/microsoft/TypeScript/tsc/internal/compiler"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/tsoptions"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
	"github.com/microsoft/TypeScript/tsc/internal/vfs/vfstest"
)

type request struct {
	ID          int    `json:"id"`
	FilePath    string `json:"filePath"`
	LogicalPath string `json:"logicalPath"`
}

type diagnosticRecord struct {
	Code     int32  `json:"code"`
	Category int    `json:"category"`
	Pos      int    `json:"pos"`
	End      int    `json:"end"`
	Message  string `json:"message"`
}

type outputRecord struct {
	Name       string `json:"name"`
	TextBase64 string `json:"textBase64"`
	ByteLength int    `json:"byteLength"`
}

type response struct {
	ID                int                `json:"id"`
	OK                bool               `json:"ok"`
	ErrorType         string             `json:"errorType"`
	ErrorMessage      string             `json:"errorMessage"`
	Skipped           bool               `json:"skipped"`
	Outputs           []outputRecord     `json:"outputs"`
	EmittedFiles      []string           `json:"emittedFiles"`
	Diagnostics       []diagnosticRecord `json:"diagnostics"`
	SyntaxDiagnostics []diagnosticRecord `json:"syntaxDiagnostics"`
}

func fail(resp *response, errorType string, err error) response {
	resp.OK = false
	resp.ErrorType = errorType
	resp.ErrorMessage = err.Error()
	return *resp
}

func run(req request) (resp response) {
	resp = response{
		ID:                req.ID,
		Outputs:           make([]outputRecord, 0, 1),
		EmittedFiles:      make([]string, 0, 1),
		Diagnostics:       make([]diagnosticRecord, 0),
		SyntaxDiagnostics: make([]diagnosticRecord, 0),
	}
	defer func() {
		if recovered := recover(); recovered != nil {
			resp.OK = false
			resp.ErrorType = "panic"
			resp.ErrorMessage = fmt.Sprint(recovered)
			resp.Outputs = make([]outputRecord, 0)
			resp.EmittedFiles = make([]string, 0)
		}
	}()

	sourceBytes, err := os.ReadFile(req.FilePath)
	if err != nil {
		return fail(&resp, "io", err)
	}
	fileName, ok := tspath.TryRootedFilePathFromNormalized(req.LogicalPath)
	if !ok {
		return fail(&resp, "path", fmt.Errorf("logical path is not rooted and normalized: %s", req.LogicalPath))
	}
	baseDirectory := tspath.RootedDirectoryPathFromNormalized("/")
	opts := &core.CompilerOptions{
		NoLib:                core.TSTrue,
		Target:               core.ScriptTargetESNext,
		Module:               core.ModuleKindESNext,
		NewLine:              core.NewLineKindLF,
		VerbatimModuleSyntax: core.TSTrue,
	}
	files := map[string]string{req.LogicalPath: string(sourceBytes)}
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
		return fail(&resp, "program", err)
	}

	if sourceFile := program.GetSourceFile(fileName); sourceFile != nil {
		for _, diagnostic := range program.GetSyntacticDiagnostics(context.Background(), sourceFile) {
			resp.SyntaxDiagnostics = append(resp.SyntaxDiagnostics, diagnosticRecord{
				Code:     diagnostic.Code(),
				Category: int(diagnostic.Category()),
				Pos:      diagnostic.Pos(),
				End:      diagnostic.End(),
				Message:  diagnostic.String(),
			})
		}
	}

	result := program.Emit(context.Background(), compiler.EmitOptions{
		WriteFile: func(outputName tspath.RootedFilePath, text string, _ *compiler.WriteFileData) error {
			bytes := []byte(text)
			resp.Outputs = append(resp.Outputs, outputRecord{
				Name:       outputName.AsString(),
				TextBase64: base64.StdEncoding.EncodeToString(bytes),
				ByteLength: len(bytes),
			})
			return nil
		},
	})
	if result == nil {
		return fail(&resp, "nil_result", fmt.Errorf("Program.Emit returned nil without cancellation"))
	}
	resp.Skipped = result.EmitSkipped
	for _, diagnostic := range result.Diagnostics {
		resp.Diagnostics = append(resp.Diagnostics, diagnosticRecord{
			Code:     diagnostic.Code(),
			Category: int(diagnostic.Category()),
			Pos:      diagnostic.Pos(),
			End:      diagnostic.End(),
			Message:  diagnostic.String(),
		})
	}
	for _, emittedFile := range result.EmittedFiles {
		resp.EmittedFiles = append(resp.EmittedFiles, emittedFile.AsString())
	}
	resp.OK = true
	return resp
}

func main() {
	scanner := bufio.NewScanner(os.Stdin)
	scanner.Buffer(make([]byte, 64*1024), 4*1024*1024)
	encoder := json.NewEncoder(os.Stdout)
	for scanner.Scan() {
		var req request
		if err := json.Unmarshal(scanner.Bytes(), &req); err != nil {
			panic(err)
		}
		if err := encoder.Encode(run(req)); err != nil {
			panic(err)
		}
	}
	if err := scanner.Err(); err != nil {
		panic(err)
	}
}
