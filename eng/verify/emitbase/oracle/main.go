// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/compiler/{program.go,emitter.go,emitHost.go}.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: offline Go oracle that runs the real upstream
// compiler Program.Emit against virtual files and returns emitted UTF-8 bytes.

package main

import (
	"bufio"
	"context"
	"encoding/hex"
	"encoding/json"
	"errors"
	"fmt"
	"os"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/compiler"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/tsoptions"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
	"github.com/microsoft/TypeScript/tsc/internal/vfs/vfstest"
)

type oracleOptions struct {
	Target               int32  `json:"target"`
	Module               int32  `json:"module"`
	NewLine              int32  `json:"newLine"`
	RemoveComments       bool   `json:"removeComments"`
	OutDir               string `json:"outDir"`
	RootDir              string `json:"rootDir"`
	NoEmit               bool   `json:"noEmit"`
	NoEmitForJsFiles     bool   `json:"noEmitForJsFiles"`
	EmitBOM              bool   `json:"emitBom"`
	NoEmitHelpers        bool   `json:"noEmitHelpers"`
	VerbatimModuleSyntax bool   `json:"verbatimModuleSyntax"`
	IsolatedModules      bool   `json:"isolatedModules"`
	ModuleDetectionForce bool   `json:"moduleDetectionForce"`
}

type oracleFile struct {
	Name string `json:"name"`
	Text string `json:"text"`
}

type oracleRequest struct {
	Options       oracleOptions `json:"options"`
	BaseDirectory string        `json:"baseDirectory"`
	Files         []oracleFile  `json:"files"`
	TargetFiles   []string      `json:"targetFiles"`
	EmitOnly      int           `json:"emitOnly"`
	ForceEmit     bool          `json:"forceEmit"`
	FailWrite     bool          `json:"failWrite"`
}

type oracleOutput struct {
	Name    string `json:"name"`
	TextHex string `json:"textHex"`
}

type oracleResult struct {
	Skipped      bool           `json:"skipped"`
	Diagnostics  []int          `json:"diagnostics"`
	Files        []oracleOutput `json:"files"`
	EmittedFiles []string       `json:"emittedFiles"`
}

func tristate(value bool) core.Tristate {
	if value {
		return core.TSTrue
	}
	return core.TSUnknown
}

func run(req oracleRequest) (oracleResult, error) {
	baseDirectory := req.BaseDirectory
	if baseDirectory == "" {
		baseDirectory = "/"
	}

	opts := &core.CompilerOptions{
		NoLib:                core.TSTrue,
		Target:               core.ScriptTarget(req.Options.Target),
		Module:               core.ModuleKind(req.Options.Module),
		NewLine:              core.NewLineKind(req.Options.NewLine),
		RemoveComments:       tristate(req.Options.RemoveComments),
		NoEmit:               tristate(req.Options.NoEmit),
		NoEmitForJsFiles:     tristate(req.Options.NoEmitForJsFiles),
		EmitBOM:              tristate(req.Options.EmitBOM),
		NoEmitHelpers:        tristate(req.Options.NoEmitHelpers),
		VerbatimModuleSyntax: tristate(req.Options.VerbatimModuleSyntax),
		IsolatedModules:      tristate(req.Options.IsolatedModules),
	}
	if req.Options.OutDir != "" {
		opts.OutDir = tspath.RootedDirectoryPathFromNormalized(req.Options.OutDir)
	}
	if req.Options.RootDir != "" {
		opts.RootDir = tspath.RootedDirectoryPathFromNormalized(req.Options.RootDir)
	}
	if req.Options.ModuleDetectionForce {
		opts.ModuleDetection = core.ModuleDetectionKindForce
	}

	files := make(map[string]string, len(req.Files))
	fileNames := make([]tspath.RootedFilePath, 0, len(req.Files))
	for _, file := range req.Files {
		files[file.Name] = file.Text
		fileNames = append(fileNames, tspath.RootedFilePathFromNormalized(file.Name))
	}

	fs := vfstest.FromMap(files, tspath.CaseSensitive)
	host := compiler.NewCompilerHost(
		fs,
		tspath.RootedDirectoryPathFromNormalized("/"),
		nil,
		nil,
		nil,
	)
	config := tsoptions.NewParsedCommandLine(
		opts,
		fileNames,
		nil,
		tspath.RootedDirectoryPathFromNormalized(baseDirectory),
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

	var targetFiles []*ast.SourceFile
	if req.TargetFiles != nil {
		targetFiles = make([]*ast.SourceFile, 0, len(req.TargetFiles))
		for _, name := range req.TargetFiles {
			file := program.GetSourceFile(tspath.RootedFilePathFromNormalized(name))
			if file == nil {
				return oracleResult{}, fmt.Errorf("target source file not found: %s", name)
			}
			targetFiles = append(targetFiles, file)
		}
	}

	outputs := make([]oracleOutput, 0, len(req.Files))
	writeFile := func(fileName tspath.RootedFilePath, text string, data *compiler.WriteFileData) error {
		_ = data
		if req.FailWrite {
			return errors.New("write failed")
		}
		outputs = append(outputs, oracleOutput{
			Name:    fileName.AsString(),
			TextHex: hex.EncodeToString([]byte(text)),
		})
		return nil
	}

	result := program.Emit(context.Background(), compiler.EmitOptions{
		TargetSourceFiles: targetFiles,
		EmitOnly:          compiler.EmitOnly(req.EmitOnly),
		ForceEmit:         req.ForceEmit,
		WriteFile:         writeFile,
	})
	if result == nil {
		return oracleResult{}, errors.New("program emit returned nil without cancellation")
	}

	diagnostics := make([]int, 0, len(result.Diagnostics))
	for _, diagnostic := range result.Diagnostics {
		diagnostics = append(diagnostics, int(diagnostic.Code()))
	}
	emittedFiles := make([]string, 0, len(result.EmittedFiles))
	for _, file := range result.EmittedFiles {
		emittedFiles = append(emittedFiles, file.AsString())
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
	scanner.Buffer(make([]byte, 64*1024), 32*1024*1024)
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
