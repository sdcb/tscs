// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/compiler/{program.go,emitter.go}.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: persistent single-file Program.Emit oracle accepting
// in-memory UTF-8 source bytes and returning exact emitted output bytes.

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
	ID           int    `json:"id"`
	LogicalPath  string `json:"logicalPath"`
	SourceBase64 string `json:"sourceBase64"`
}

type diagnosticRecord struct {
	Code     int32  `json:"code"`
	Category int    `json:"category"`
	Pos      int    `json:"pos"`
	End      int    `json:"end"`
	Message  string `json:"message"`
}

type response struct {
	ID                int                `json:"id"`
	OK                bool               `json:"ok"`
	Error             string             `json:"error,omitempty"`
	Skipped           bool               `json:"skipped"`
	OutputCount       int                `json:"outputCount"`
	OutputBase64      string             `json:"outputBase64,omitempty"`
	ByteLength        int                `json:"byteLength"`
	Diagnostics       []diagnosticRecord `json:"diagnostics"`
	SyntaxDiagnostics []diagnosticRecord `json:"syntaxDiagnostics"`
}

func run(req request) (resp response) {
	resp = response{
		ID:                req.ID,
		Diagnostics:       make([]diagnosticRecord, 0),
		SyntaxDiagnostics: make([]diagnosticRecord, 0),
	}
	defer func() {
		if recovered := recover(); recovered != nil {
			resp.OK = false
			resp.Error = fmt.Sprint(recovered)
			resp.OutputBase64 = ""
		}
	}()

	sourceBytes, err := base64.StdEncoding.DecodeString(req.SourceBase64)
	if err != nil {
		resp.Error = "source: " + err.Error()
		return resp
	}
	fileName, ok := tspath.TryRootedFilePathFromNormalized(req.LogicalPath)
	if !ok {
		resp.Error = "logical path is not rooted and normalized: " + req.LogicalPath
		return resp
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
		resp.Error = "program: " + err.Error()
		return resp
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
		WriteFile: func(_ tspath.RootedFilePath, text string, _ *compiler.WriteFileData) error {
			bytes := []byte(text)
			resp.OutputCount++
			if resp.OutputCount == 1 {
				resp.OutputBase64 = base64.StdEncoding.EncodeToString(bytes)
				resp.ByteLength = len(bytes)
			}
			return nil
		},
	})
	if result == nil {
		resp.Error = "Program.Emit returned nil without cancellation"
		return resp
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
	resp.OK = true
	return resp
}

func main() {
	scanner := bufio.NewScanner(os.Stdin)
	scanner.Buffer(make([]byte, 64*1024), 16*1024*1024)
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
