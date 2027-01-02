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
	"strings"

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
	SourceMap            bool   `json:"sourceMap"`
	InlineSourceMap      bool   `json:"inlineSourceMap"`
	InlineSources        bool   `json:"inlineSources"`
	SourceRoot           string `json:"sourceRoot"`
	MapRoot              string `json:"mapRoot"`
	Jsx                  int32  `json:"jsx"`
	JsxFactory           string `json:"jsxFactory"`
	JsxFragmentFactory   string `json:"jsxFragmentFactory"`
	JsxImportSource      string `json:"jsxImportSource"`
	ReactNamespace       string `json:"reactNamespace"`
}

type oracleFile struct {
	Name string `json:"name"`
	Text string `json:"text"`
}

type oracleRequest struct {
	Options           oracleOptions `json:"options"`
	BaseDirectory     string        `json:"baseDirectory"`
	Files             []oracleFile  `json:"files"`
	TargetFiles       []string      `json:"targetFiles"`
	EmitOnly          int           `json:"emitOnly"`
	ForceEmit         bool          `json:"forceEmit"`
	FailWrite         bool          `json:"failWrite"`
	FailWriteContains string      `json:"failWriteContains"`
	FailWriteExact    string      `json:"failWriteExact"`
}

type oracleOutput struct {
	Name            string `json:"name"`
	TextHex         string `json:"textHex"`
	SourceMapUrlPos int    `json:"sourceMapUrlPos"`
	DataSourceFile  string `json:"dataSourceFile"`
	DataDiagnostics []int  `json:"dataDiagnostics"`
}

type oracleRawSourceMap struct {
	Version        int       `json:"version"`
	File           string    `json:"file"`
	SourceRoot     string    `json:"sourceRoot"`
	Sources        []string  `json:"sources"`
	Names          []string  `json:"names"`
	Mappings       string    `json:"mappings"`
	SourcesContent []*string `json:"sourcesContent"`
}

type oracleSourceMapResult struct {
	InputSourceFileNames []string           `json:"inputSourceFileNames"`
	SourceMap            oracleRawSourceMap `json:"sourceMap"`
	GeneratedFile        string             `json:"generatedFile"`
}

type oracleResult struct {
	Skipped      bool           `json:"skipped"`
	Diagnostics  []int          `json:"diagnostics"`
	Files        []oracleOutput `json:"files"`
	EmittedFiles []string       `json:"emittedFiles"`
	SourceMaps   []oracleSourceMapResult `json:"sourceMaps"`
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
		Jsx:                  core.JsxEmit(req.Options.Jsx),
		JsxFactory:           req.Options.JsxFactory,
		JsxFragmentFactory:   req.Options.JsxFragmentFactory,
		JsxImportSource:      req.Options.JsxImportSource,
		ReactNamespace:       req.Options.ReactNamespace,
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
	if req.Options.SourceMap {
		opts.SourceMap = core.TSTrue
	}
	if req.Options.InlineSourceMap {
		opts.InlineSourceMap = core.TSTrue
	}
	if req.Options.InlineSources {
		opts.InlineSources = core.TSTrue
	}
	if req.Options.SourceRoot != "" {
		opts.SourceRoot = tspath.ToSourceMapLocation(req.Options.SourceRoot)
	}
	if req.Options.MapRoot != "" {
		opts.MapRoot = tspath.ToSourceMapLocation(req.Options.MapRoot)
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
		if req.FailWrite ||
			req.FailWriteContains != "" && strings.Contains(fileName.AsString(), req.FailWriteContains) ||
			req.FailWriteExact != "" && fileName.AsString() == req.FailWriteExact {
			return errors.New("write failed")
		}
		diagnostics := make([]int, 0, len(data.Diagnostics))
		for _, diagnostic := range data.Diagnostics {
			diagnostics = append(diagnostics, int(diagnostic.Code()))
		}
		sourceFile := ""
		if data.SourceFile != nil {
			sourceFile = data.SourceFile.FileName().AsString()
		}
		outputs = append(outputs, oracleOutput{
			Name:            fileName.AsString(),
			TextHex:         hex.EncodeToString([]byte(text)),
			SourceMapUrlPos: data.SourceMapUrlPos,
			DataSourceFile:  sourceFile,
			DataDiagnostics: diagnostics,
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
	sourceMaps := make([]oracleSourceMapResult, 0, len(result.SourceMaps))
	for _, sourceMapResult := range result.SourceMaps {
		raw := sourceMapResult.SourceMap
		var rawCopy oracleRawSourceMap
		if raw != nil {
			rawCopy = oracleRawSourceMap{
				Version:        raw.Version,
				File:           raw.File,
				SourceRoot:     raw.SourceRoot,
				Sources:        raw.Sources,
				Names:          raw.Names,
				Mappings:       raw.Mappings,
				SourcesContent: raw.SourcesContent,
			}
		}
		sourceMaps = append(sourceMaps, oracleSourceMapResult{
			InputSourceFileNames: sourceMapResult.InputSourceFileNames,
			SourceMap:            rawCopy,
			GeneratedFile:        sourceMapResult.GeneratedFile,
		})
	}
	return oracleResult{
		Skipped:      result.EmitSkipped,
		Diagnostics:  diagnostics,
		Files:        outputs,
		EmittedFiles: emittedFiles,
		SourceMaps:   sourceMaps,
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
