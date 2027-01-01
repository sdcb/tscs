// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/project/overlayfs.go, tsc/internal/project/filechange.go, and
// tsc/internal/project/overlayfs_test.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: in-package oracle compiled through go test -overlay
// to expose real upstream processChanges behavior without writing to the source tree.

package project

import (
	"encoding/json"
	"os"
	"runtime"
	"sort"
	"testing"

	"github.com/microsoft/TypeScript/tsc/internal/collections"
	"github.com/microsoft/TypeScript/tsc/internal/lsp/lsproto"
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
	FileName     string               `json:"fileName"`
	Version      int32                `json:"version"`
	Content      string               `json:"content"`
	LanguageKind string               `json:"languageKind"`
	Changes      []contentChangeInput `json:"changes"`
}

type batchInput struct {
	Changes    []fileChangeInput `json:"changes"`
	DiskWrites map[string]string `json:"diskWrites"`
	Inspect    []string          `json:"inspect"`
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

type summaryOutput struct {
	Opened                                string   `json:"opened"`
	Reopened                              string   `json:"reopened"`
	Closed                                []string `json:"closed"`
	Changed                               []string `json:"changed"`
	Created                               []string `json:"created"`
	Deleted                               []string `json:"deleted"`
	DiskChanged                           []string `json:"diskChanged"`
	IncludesWatchChangeOutsideNodeModules bool     `json:"includesWatchChangeOutsideNodeModules"`
	InvalidateAll                         bool     `json:"invalidateAll"`
	IsEmpty                               bool     `json:"isEmpty"`
}

type overlayOutput struct {
	FileName        string `json:"fileName"`
	Content         string `json:"content"`
	Version         int32  `json:"version"`
	Kind            int    `json:"kind"`
	MatchesDiskText bool   `json:"matchesDiskText"`
	IsOverlay       bool   `json:"isOverlay"`
	LineStarts      []int  `json:"lineStarts"`
}

type fileOutput struct {
	Exists          bool   `json:"exists"`
	FileName        string `json:"fileName"`
	Content         string `json:"content"`
	Version         int32  `json:"version"`
	Kind            int    `json:"kind"`
	MatchesDiskText bool   `json:"matchesDiskText"`
	IsOverlay       bool   `json:"isOverlay"`
	LineStarts      []int  `json:"lineStarts"`
}

type batchOutput struct {
	Panicked bool            `json:"panicked"`
	Summary  summaryOutput   `json:"summary"`
	Overlays []overlayOutput `json:"overlays"`
	Files    []fileOutput    `json:"files"`
}

type scenarioOutput struct {
	Name    string        `json:"name"`
	Batches []batchOutput `json:"batches"`
}

type oracleEnvelope struct {
	GoVersion string           `json:"goVersion"`
	Results   []scenarioOutput `json:"results"`
}

func pathToURI(value string) lsproto.DocumentUri {
	if value == "" {
		return ""
	}
	return lsproto.DocumentUri("file://" + value)
}

func uriToPath(uri lsproto.DocumentUri) string {
	if uri == "" {
		return ""
	}
	return uri.FileName().AsString()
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
		case "both":
			result = append(result, lsproto.TextDocumentContentChangePartialOrWholeDocument{
				Partial: &lsproto.TextDocumentContentChangePartial{
					Range:       toProtoRange(input.Range),
					RangeLength: input.RangeLength,
					Text:        input.Text,
				},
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
			URI:          pathToURI(input.FileName),
			Version:      input.Version,
			Content:      input.Content,
			LanguageKind: lsproto.LanguageKind(input.LanguageKind),
			Changes:      toContentChanges(input.Changes),
		})
	}
	return result
}

func sortedURIPaths(set *collections.Set[lsproto.DocumentUri]) []string {
	result := make([]string, 0, set.Len())
	for uri := range set.Keys() {
		result = append(result, uriToPath(uri))
	}
	sort.Strings(result)
	return result
}

func lineStartsOf(handle FileHandle) []int {
	starts := handle.LSPLineMap().LineStarts
	result := make([]int, 0, len(starts))
	for _, start := range starts {
		result = append(result, int(start))
	}
	return result
}

func snapshotBatch(fs *overlayFS, inspect []string, panicked bool, summary FileChangeSummary) batchOutput {
	output := batchOutput{
		Panicked: panicked,
		Summary: summaryOutput{
			Opened:                                uriToPath(summary.Opened),
			Reopened:                              uriToPath(summary.Reopened),
			Closed:                                sortedURIPaths(&summary.Closed),
			Changed:                               sortedURIPaths(&summary.Changed),
			Created:                               sortedURIPaths(&summary.Created),
			Deleted:                               sortedURIPaths(&summary.Deleted),
			DiskChanged:                           sortedURIPaths(&summary.DiskChanged),
			IncludesWatchChangeOutsideNodeModules: summary.IncludesWatchChangeOutsideNodeModules,
			InvalidateAll:                         summary.InvalidateAll,
			IsEmpty:                               summary.IsEmpty(),
		},
		Overlays: make([]overlayOutput, 0),
		Files:    make([]fileOutput, 0, len(inspect)),
	}

	fs.mu.RLock()
	overlays := make([]*Overlay, 0, len(fs.overlays))
	for _, overlay := range fs.overlays {
		overlays = append(overlays, overlay)
	}
	fs.mu.RUnlock()
	sort.Slice(overlays, func(i, j int) bool {
		return overlays[i].FileName().AsString() < overlays[j].FileName().AsString()
	})
	for _, overlay := range overlays {
		output.Overlays = append(output.Overlays, overlayOutput{
			FileName:        overlay.FileName().AsString(),
			Content:         overlay.Content(),
			Version:         overlay.Version(),
			Kind:            int(overlay.Kind()),
			MatchesDiskText: overlay.MatchesDiskText(),
			IsOverlay:       overlay.IsOverlay(),
			LineStarts:      lineStartsOf(overlay),
		})
	}

	for _, path := range inspect {
		handle := fs.GetFile(tspath.RootedFilePath(path))
		if handle == nil {
			output.Files = append(output.Files, fileOutput{
				Exists:     false,
				LineStarts: make([]int, 0),
			})
			continue
		}
		output.Files = append(output.Files, fileOutput{
			Exists:          true,
			FileName:        handle.FileName().AsString(),
			Content:         handle.Content(),
			Version:         handle.Version(),
			Kind:            int(handle.Kind()),
			MatchesDiskText: handle.MatchesDiskText(),
			IsOverlay:       handle.IsOverlay(),
			LineStarts:      lineStartsOf(handle),
		})
	}
	return output
}

func runBatch(fs *overlayFS, input batchInput) (output batchOutput) {
	defer func() {
		if recover() != nil {
			output = snapshotBatch(fs, input.Inspect, true, FileChangeSummary{})
		}
	}()

	for path, content := range input.DiskWrites {
		if err := fs.host.WriteFile(tspath.RootedFilePath(path), content); err != nil {
			panic(err)
		}
	}
	summary, _ := fs.processChanges(toFileChanges(input.Changes))
	return snapshotBatch(fs, input.Inspect, false, summary)
}

func TestLSPDocumentsOracle(t *testing.T) {
	inputPath := os.Getenv("LSPDOC_ORACLE_INPUT")
	outputPath := os.Getenv("LSPDOC_ORACLE_OUTPUT")
	if inputPath == "" || outputPath == "" {
		t.Fatal("LSPDOC_ORACLE_INPUT and LSPDOC_ORACLE_OUTPUT are required")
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
		caseSensitivity := tspath.CaseInsensitive
		if scenario.CaseSensitivity == "sensitive" {
			caseSensitivity = tspath.CaseSensitive
		}
		initialDisk := scenario.InitialDisk
		if initialDisk == nil {
			initialDisk = map[string]string{}
		}
		host := vfstest.FromMap(initialDisk, caseSensitivity)
		fs := newOverlayFS(
			host,
			make(map[tspath.PathKey]*Overlay),
			lsproto.PositionEncodingKind(scenario.PositionEncoding),
		)
		result := scenarioOutput{
			Name:    scenario.Name,
			Batches: make([]batchOutput, 0, len(scenario.Batches)),
		}
		for _, batch := range scenario.Batches {
			result.Batches = append(result.Batches, runBatch(fs, batch))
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
