// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/compiler/program.go, tsc/internal/project/parsecache.go,
// tsc/internal/project/snapshotfs.go, and tsc/internal/ls/lsconv/converters.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: in-package Go oracle for snapshot-to-parser syntax diagnostics.

package project

import (
	"context"
	"encoding/json"
	"os"
	"runtime"
	"testing"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/compiler"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/ls/lsconv"
	"github.com/microsoft/TypeScript/tsc/internal/lsp/lsproto"
	"github.com/microsoft/TypeScript/tsc/internal/parser"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
	"github.com/microsoft/TypeScript/tsc/internal/vfs/vfstest"
)

type positionInput struct {
	Line      uint32 `json:"line"`
	Character uint32 `json:"character"`
}

type rangeInput struct {
	Start positionInput `json:"start"`
	End   positionInput `json:"end"`
}

type contentChangeInput struct {
	Kind        string     `json:"kind"`
	Range       rangeInput `json:"range"`
	RangeLength *uint32    `json:"rangeLength"`
	Text        string     `json:"text"`
	WholeText   string     `json:"wholeText"`
}

type fileChangeInput struct {
	Kind         int                  `json:"kind"`
	URI          string               `json:"uri"`
	Version      int32                `json:"version"`
	Content      string               `json:"content"`
	LanguageKind string               `json:"languageKind"`
	Changes      []contentChangeInput `json:"changes"`
}

type batchInput struct {
	Changes    []fileChangeInput `json:"changes"`
	DiskWrites map[string]string `json:"diskWrites"`
	Requests   []string          `json:"requests"`
}

type scenarioInput struct {
	Name             string            `json:"name"`
	PositionEncoding string            `json:"positionEncoding"`
	CaseSensitivity  string            `json:"caseSensitivity"`
	InitialDisk      map[string]string `json:"initialDisk"`
	Batches          []batchInput      `json:"batches"`
}

type oracleRequest struct {
	Scenarios []scenarioInput `json:"scenarios"`
}

type diagnosticRelatedOutput struct {
	URI     string     `json:"uri"`
	Range   rangeInput `json:"range"`
	Message string     `json:"message"`
}

type diagnosticOutput struct {
	Range              rangeInput                 `json:"range"`
	Severity           uint32                     `json:"severity"`
	Code               *int32                     `json:"code"`
	CodeString         *string                    `json:"codeString"`
	Source             string                     `json:"source"`
	Message            string                     `json:"message"`
	Tags               *[]uint32                  `json:"tags"`
	RelatedInformation *[]diagnosticRelatedOutput `json:"relatedInformation"`
}

type fileDiagnosticsOutput struct {
	URI         string             `json:"uri"`
	Exists      bool               `json:"exists"`
	FileName    string             `json:"fileName"`
	FileVersion int32              `json:"fileVersion"`
	IsOpen      bool               `json:"isOpen"`
	Content     string             `json:"content"`
	Diagnostics []diagnosticOutput `json:"diagnostics"`
}

type batchOutput struct {
	Panicked bool                    `json:"panicked"`
	Results  []fileDiagnosticsOutput `json:"results"`
}

type scenarioOutput struct {
	Name    string        `json:"name"`
	Batches []batchOutput `json:"batches"`
}

type oracleEnvelope struct {
	GoVersion string           `json:"goVersion"`
	Results   []scenarioOutput `json:"results"`
}

func toProtoPosition(value positionInput) lsproto.Position {
	return lsproto.Position{Line: value.Line, Character: value.Character}
}

func toProtoRange(value rangeInput) lsproto.Range {
	return lsproto.Range{Start: toProtoPosition(value.Start), End: toProtoPosition(value.End)}
}

func toContentChanges(inputs []contentChangeInput) []lsproto.TextDocumentContentChangePartialOrWholeDocument {
	if inputs == nil {
		return nil
	}
	result := make([]lsproto.TextDocumentContentChangePartialOrWholeDocument, 0, len(inputs))
	for _, input := range inputs {
		switch input.Kind {
		case "partial":
			result = append(result, lsproto.TextDocumentContentChangePartialOrWholeDocument{
				Partial: &lsproto.TextDocumentContentChangePartial{
					Range:       toProtoRange(input.Range),
					RangeLength: input.RangeLength,
					Text:        input.Text,
				},
			})
		case "whole":
			result = append(result, lsproto.TextDocumentContentChangePartialOrWholeDocument{
				WholeDocument: &lsproto.TextDocumentContentChangeWholeDocument{Text: input.WholeText},
			})
		default:
			result = append(result, lsproto.TextDocumentContentChangePartialOrWholeDocument{})
		}
	}
	return result
}

func toFileChanges(inputs []fileChangeInput) []FileChange {
	if inputs == nil {
		return nil
	}
	result := make([]FileChange, 0, len(inputs))
	for _, input := range inputs {
		result = append(result, FileChange{
			Kind:         FileChangeKind(input.Kind),
			URI:          lsproto.DocumentUri(input.URI),
			Version:      input.Version,
			Content:      input.Content,
			LanguageKind: lsproto.LanguageKind(input.LanguageKind),
			Changes:      toContentChanges(input.Changes),
		})
	}
	return result
}

func toRangeOutput(value lsproto.Range) rangeInput {
	return rangeInput{
		Start: positionInput{Line: value.Start.Line, Character: value.Start.Character},
		End:   positionInput{Line: value.End.Line, Character: value.End.Character},
	}
}

func toDiagnosticOutput(value *lsproto.Diagnostic) diagnosticOutput {
	output := diagnosticOutput{
		Range:   toRangeOutput(value.Range),
		Message: value.Message.AsString(),
	}
	if value.Severity != nil {
		output.Severity = uint32(*value.Severity)
	}
	if value.Code != nil {
		if value.Code.Integer != nil {
			code := *value.Code.Integer
			output.Code = &code
		}
		if value.Code.String != nil {
			codeString := *value.Code.String
			output.CodeString = &codeString
		}
	}
	if value.Source != nil {
		output.Source = *value.Source
	}
	if value.Tags != nil {
		tags := make([]uint32, len(*value.Tags))
		for i, tag := range *value.Tags {
			tags[i] = uint32(tag)
		}
		output.Tags = &tags
	}
	if value.RelatedInformation != nil {
		related := make([]diagnosticRelatedOutput, len(*value.RelatedInformation))
		for i, item := range *value.RelatedInformation {
			related[i] = diagnosticRelatedOutput{
				URI:     string(item.Location.Uri),
				Range:   toRangeOutput(item.Location.Range),
				Message: item.Message,
			}
		}
		output.RelatedInformation = &related
	}
	return output
}

func caseSensitivityFromString(value string) tspath.CaseSensitivity {
	if value == "sensitive" {
		return tspath.CaseSensitive
	}
	return tspath.CaseInsensitive
}

func syntaxSnapshotForBatch(
	fs *overlayFS,
	previous *SnapshotFS,
	positionEncoding string,
	summary FileChangeSummary,
	previousOverlays map[tspath.PathKey]*Overlay,
	newOverlays map[tspath.PathKey]*Overlay,
) (*SnapshotFS, FileChangeSummary) {
	previousOpenFiles := overlayFileHandles(previousOverlays)
	openFiles := overlayFileHandles(newOverlays)
	var previousCache map[tspath.PathKey]*cachedFile
	if previous != nil {
		previousCache = previous.cacheFiles
	}
	layeredFS := layerOverlayFileSystem(fs.host, newOverlays, lsproto.PositionEncodingKind(positionEncoding))
	builder := newSnapshotFSBuilderFromSource(layeredFS, previousCache, nil, nil)
	summary = builder.markDirtyFiles(summary)
	summary = builder.convertOpenAndCloseToChanges(summary, previousOpenFiles, openFiles)
	for path := range openFiles {
		if entry, ok := builder.cacheFiles.Load(path); ok {
			builder.deleteCacheEntry(entry)
		}
	}
	snapshot, _ := builder.Finalize()
	return snapshot, summary
}

func syntaxDiagnosticsForFile(
	snapshot *SnapshotFS,
	requestURI string,
	positionEncoding string,
) fileDiagnosticsOutput {
	uri := lsproto.DocumentUri(requestURI)
	output := fileDiagnosticsOutput{
		URI:         requestURI,
		Diagnostics: make([]diagnosticOutput, 0),
	}
	fh := snapshot.GetFile(uri.FileName())
	if fh == nil {
		return output
	}
	output.Exists = true
	output.FileName = fh.FileName().AsString()
	output.FileVersion = fh.Version()
	output.Content = fh.Content()
	_, output.IsOpen = snapshot.fs.Overlays()[snapshot.caseSensitivity.PathKey(fh.FileName().AsPath())]

	kind := fh.Kind()
	if kind == core.ScriptKindUnknown {
		kind = core.EnsureScriptKindFromFileName(fh.FileName())
	}
	options := ast.SourceFileParseOptions{
		FileName: fh.FileName(),
		PathKey:  snapshot.caseSensitivity.PathKey(fh.FileName().AsPath()),
	}
	file := parser.ParseSourceFile(options, fh.Content(), kind)
	diagnostics := compiler.SortAndDeduplicateDiagnostics(core.Concatenate(file.Diagnostics(), file.JSDiagnostics()))
	lineMap := fh.LSPLineMap()
	converters := lsconv.NewConverters(
		lsproto.PositionEncodingKind(positionEncoding),
		func(tspath.RootedFilePath) *lsconv.LSPLineMap { return lineMap },
	)
	for _, diagnostic := range diagnostics {
		converted := lsconv.DiagnosticToLSPPull(context.Background(), converters, diagnostic, false)
		output.Diagnostics = append(output.Diagnostics, toDiagnosticOutput(converted))
	}
	return output
}

func runSyntaxBatch(
	fs *overlayFS,
	previous *SnapshotFS,
	positionEncoding string,
	input batchInput,
) (output batchOutput, next *SnapshotFS) {
	defer func() {
		if recover() != nil {
			output = batchOutput{Panicked: true, Results: make([]fileDiagnosticsOutput, 0)}
			next = previous
		}
	}()

	for path, content := range input.DiskWrites {
		if err := fs.host.WriteFile(tspath.RootedFilePath(path), content); err != nil {
			panic(err)
		}
	}
	previousOverlays := fs.Overlays()
	summary, newOverlays := fs.processChanges(toFileChanges(input.Changes))
	snapshot, _ := syntaxSnapshotForBatch(fs, previous, positionEncoding, summary, previousOverlays, newOverlays)
	output = batchOutput{
		Panicked: false,
		Results:  make([]fileDiagnosticsOutput, 0, len(input.Requests)),
	}
	for _, request := range input.Requests {
		output.Results = append(output.Results, syntaxDiagnosticsForFile(snapshot, request, positionEncoding))
	}
	return output, snapshot
}

func TestLSPSyntaxOracle(t *testing.T) {
	inputPath := os.Getenv("LSPSYNTAX_ORACLE_INPUT")
	outputPath := os.Getenv("LSPSYNTAX_ORACLE_OUTPUT")
	if inputPath == "" || outputPath == "" {
		t.Fatal("LSPSYNTAX_ORACLE_INPUT and LSPSYNTAX_ORACLE_OUTPUT are required")
	}
	data, err := os.ReadFile(inputPath)
	if err != nil {
		t.Fatal(err)
	}
	var request oracleRequest
	if err := json.Unmarshal(data, &request); err != nil {
		t.Fatal(err)
	}

	response := oracleEnvelope{
		GoVersion: runtime.Version(),
		Results:   make([]scenarioOutput, 0, len(request.Scenarios)),
	}
	for _, scenario := range request.Scenarios {
		initialDisk := scenario.InitialDisk
		if initialDisk == nil {
			initialDisk = map[string]string{}
		}
		host := vfstest.FromMap(initialDisk, caseSensitivityFromString(scenario.CaseSensitivity))
		fs := newOverlayFS(host, make(map[tspath.PathKey]*Overlay), lsproto.PositionEncodingKind(scenario.PositionEncoding))
		result := scenarioOutput{
			Name:    scenario.Name,
			Batches: make([]batchOutput, 0, len(scenario.Batches)),
		}
		var previous *SnapshotFS
		for _, batch := range scenario.Batches {
			batchResult, next := runSyntaxBatch(fs, previous, scenario.PositionEncoding, batch)
			result.Batches = append(result.Batches, batchResult)
			if !batchResult.Panicked {
				previous = next
			}
		}
		response.Results = append(response.Results, result)
	}

	data, err = json.Marshal(response)
	if err != nil {
		t.Fatal(err)
	}
	if err := os.WriteFile(outputPath, data, 0o644); err != nil {
		t.Fatal(err)
	}
}
