// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/project/overlayfs.go, tsc/internal/project/snapshotfs.go,
// tsc/internal/lsp/lsproto/lsp.go, and tsc/internal/ls/lsconv/converters.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: in-package oracle compiled through go test -overlay
// for document overlays, file snapshots, and URI conversion without writing upstream.

package project

import (
	"encoding/json"
	"os"
	"runtime"
	"sort"
	"strconv"
	"testing"

	"github.com/microsoft/TypeScript/tsc/internal/collections"
	tsjson "github.com/microsoft/TypeScript/tsc/internal/json"
	"github.com/microsoft/TypeScript/tsc/internal/ls/lsconv"
	"github.com/microsoft/TypeScript/tsc/internal/lsp/lsproto"
	"github.com/microsoft/TypeScript/tsc/internal/project/dirty"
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
	Inspect    []string          `json:"inspect"`
}

type scenarioInput struct {
	Name             string            `json:"name"`
	PositionEncoding string            `json:"positionEncoding"`
	CaseSensitivity  string            `json:"caseSensitivity"`
	InitialDisk      map[string]string `json:"initialDisk"`
	Batches          []batchInput      `json:"batches"`
}

type uriCaseInput struct {
	Name            string `json:"name"`
	Operation       string `json:"operation"`
	Value           string `json:"value"`
	CaseSensitivity string `json:"caseSensitivity"`
}

type snapshotBatchInput struct {
	Changes    []fileChangeInput `json:"changes"`
	DiskWrites map[string]string `json:"diskWrites"`
	Inspect    []string          `json:"inspect"`
}

type snapshotScenarioInput struct {
	Name             string               `json:"name"`
	PositionEncoding string               `json:"positionEncoding"`
	CaseSensitivity  string               `json:"caseSensitivity"`
	InitialDisk      map[string]string    `json:"initialDisk"`
	Batches          []snapshotBatchInput `json:"batches"`
}

type oracleRequest struct {
	Scenarios         []scenarioInput         `json:"scenarios"`
	UriCases          []uriCaseInput          `json:"uriCases"`
	SnapshotScenarios []snapshotScenarioInput `json:"snapshotScenarios"`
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

type uriCaseOutput struct {
	Name          string `json:"name"`
	Normalized    string `json:"normalized"`
	Error         bool   `json:"error"`
	Path          string `json:"path"`
	FileName      string `json:"fileName"`
	PathKey       string `json:"pathKey"`
	RoundTrip     string `json:"roundTrip"`
	FileNameToURI string `json:"fileNameToUri"`
	PathToURI     string `json:"pathToUri"`
	DynamicURI    string `json:"dynamicUri"`
	DynamicOK     bool   `json:"dynamicOk"`
}

type snapshotFileOutput struct {
	Path            string `json:"path"`
	FileName        string `json:"fileName"`
	Content         string `json:"content"`
	Version         int32  `json:"version"`
	Kind            int    `json:"kind"`
	MatchesDiskText bool   `json:"matchesDiskText"`
	IsOverlay       bool   `json:"isOverlay"`
	Token           int    `json:"token"`
	LineStarts      []int  `json:"lineStarts"`
}

type snapshotInspectOutput struct {
	Path            string `json:"path"`
	Exists          bool   `json:"exists"`
	IsOpen          bool   `json:"isOpen"`
	FileName        string `json:"fileName"`
	Content         string `json:"content"`
	Version         int32  `json:"version"`
	Kind            int    `json:"kind"`
	MatchesDiskText bool   `json:"matchesDiskText"`
	IsOverlay       bool   `json:"isOverlay"`
	Token           int    `json:"token"`
	LineStarts      []int  `json:"lineStarts"`
}

type snapshotBatchOutput struct {
	Panicked        bool                    `json:"panicked"`
	Summary         summaryOutput           `json:"summary"`
	SnapshotChanged bool                    `json:"snapshotChanged"`
	CacheFiles      []snapshotFileOutput    `json:"cacheFiles"`
	Overlays        []snapshotFileOutput    `json:"overlays"`
	Files           []snapshotInspectOutput `json:"files"`
}

type snapshotScenarioOutput struct {
	Name    string                `json:"name"`
	Batches []snapshotBatchOutput `json:"batches"`
}

type oracleEnvelope struct {
	GoVersion       string                   `json:"goVersion"`
	Results         []scenarioOutput         `json:"results"`
	URIResults      []uriCaseOutput          `json:"uriResults"`
	SnapshotResults []snapshotScenarioOutput `json:"snapshotResults"`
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
			URI:          lsproto.DocumentUri(input.URI),
			Version:      input.Version,
			Content:      input.Content,
			LanguageKind: lsproto.LanguageKind(input.LanguageKind),
			Changes:      toContentChanges(input.Changes),
		})
	}
	return result
}

func sortedURIs(set *collections.Set[lsproto.DocumentUri]) []string {
	result := make([]string, 0, set.Len())
	for uri := range set.Keys() {
		result = append(result, string(uri))
	}
	sort.Strings(result)
	return result
}

func makeSummaryOutput(summary FileChangeSummary) summaryOutput {
	return summaryOutput{
		Opened:                                string(summary.Opened),
		Reopened:                              string(summary.Reopened),
		Closed:                                sortedURIs(&summary.Closed),
		Changed:                               sortedURIs(&summary.Changed),
		Created:                               sortedURIs(&summary.Created),
		Deleted:                               sortedURIs(&summary.Deleted),
		DiskChanged:                           sortedURIs(&summary.DiskChanged),
		IncludesWatchChangeOutsideNodeModules: summary.IncludesWatchChangeOutsideNodeModules,
		InvalidateAll:                         summary.InvalidateAll,
		IsEmpty:                               summary.IsEmpty(),
	}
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
		Summary:  makeSummaryOutput(summary),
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

func handleToken(registry map[FileHandle]int, handle FileHandle) int {
	if handle == nil {
		return 0
	}
	if token, ok := registry[handle]; ok {
		return token
	}
	token := len(registry) + 1
	registry[handle] = token
	return token
}

func snapshotFileEntry(path tspath.PathKey, handle FileHandle, registry map[FileHandle]int) snapshotFileOutput {
	return snapshotFileOutput{
		Path:            path.AsString(),
		FileName:        handle.FileName().AsString(),
		Content:         handle.Content(),
		Version:         handle.Version(),
		Kind:            int(handle.Kind()),
		MatchesDiskText: handle.MatchesDiskText(),
		IsOverlay:       handle.IsOverlay(),
		Token:           handleToken(registry, handle),
		LineStarts:      lineStartsOf(handle),
	}
}

func snapshotOutput(
	snapshot *SnapshotFS,
	summary FileChangeSummary,
	changed bool,
	panicked bool,
	inspect []string,
	registry map[FileHandle]int,
) snapshotBatchOutput {
	output := snapshotBatchOutput{
		Panicked:        panicked,
		Summary:         makeSummaryOutput(summary),
		SnapshotChanged: changed,
		CacheFiles:      make([]snapshotFileOutput, 0, len(snapshot.cacheFiles)),
		Overlays:        make([]snapshotFileOutput, 0),
		Files:           make([]snapshotInspectOutput, 0, len(inspect)),
	}

	cachePaths := make([]tspath.PathKey, 0, len(snapshot.cacheFiles))
	for path := range snapshot.cacheFiles {
		cachePaths = append(cachePaths, path)
	}
	sort.Slice(cachePaths, func(i, j int) bool { return cachePaths[i] < cachePaths[j] })
	for _, path := range cachePaths {
		file := snapshot.cacheFiles[path]
		if file == nil {
			continue
		}
		output.CacheFiles = append(output.CacheFiles, snapshotFileEntry(path, file, registry))
	}

	overlays := snapshot.fs.Overlays()
	overlayPaths := make([]tspath.PathKey, 0, len(overlays))
	for path := range overlays {
		overlayPaths = append(overlayPaths, path)
	}
	sort.Slice(overlayPaths, func(i, j int) bool { return overlayPaths[i] < overlayPaths[j] })
	for _, path := range overlayPaths {
		output.Overlays = append(output.Overlays, snapshotFileEntry(path, overlays[path], registry))
	}

	for _, path := range inspect {
		fileName := tspath.RootedFilePath(path)
		handle := snapshot.GetFile(fileName)
		_, isOpen := snapshot.fs.Overlays()[snapshot.caseSensitivity.PathKey(fileName.AsPath())]
		entry := snapshotInspectOutput{
			Path:       path,
			IsOpen:     isOpen,
			LineStarts: make([]int, 0),
		}
		if handle != nil {
			entry.Exists = true
			entry.FileName = handle.FileName().AsString()
			entry.Content = handle.Content()
			entry.Version = handle.Version()
			entry.Kind = int(handle.Kind())
			entry.MatchesDiskText = handle.MatchesDiskText()
			entry.IsOverlay = handle.IsOverlay()
			entry.Token = handleToken(registry, handle)
			entry.LineStarts = lineStartsOf(handle)
		}
		output.Files = append(output.Files, entry)
	}
	return output
}

func caseSensitivityFromString(value string) tspath.CaseSensitivity {
	if value == "sensitive" {
		return tspath.CaseSensitive
	}
	return tspath.CaseInsensitive
}

func runSnapshotBatch(
	fs *overlayFS,
	previous *SnapshotFS,
	positionEncoding string,
	input snapshotBatchInput,
	registry map[FileHandle]int,
) (output snapshotBatchOutput, next *SnapshotFS) {
	defer func() {
		if recover() != nil {
			next = previous
			snapshot := previous
			if snapshot == nil {
				snapshot = &SnapshotFS{
					caseSensitivity:  fs.caseSensitivity,
					fs:               fs,
					cacheFiles:       make(map[tspath.PathKey]*cachedFile),
					cacheDirectories: make(map[tspath.PathKey]dirty.CloneableMap[tspath.PathKey, string]),
				}
			}
			output = snapshotOutput(snapshot, FileChangeSummary{}, false, true, input.Inspect, registry)
		}
	}()

	for path, content := range input.DiskWrites {
		if err := fs.host.WriteFile(tspath.RootedFilePath(path), content); err != nil {
			panic(err)
		}
	}

	previousOverlays := fs.Overlays()
	summary, newOverlays := fs.processChanges(toFileChanges(input.Changes))
	previousOpenFiles := overlayFileHandles(previousOverlays)
	openFiles := overlayFileHandles(newOverlays)

	var previousCache map[tspath.PathKey]*cachedFile
	var previousDirectories map[tspath.PathKey]dirty.CloneableMap[tspath.PathKey, string]
	var previousAliases map[tspath.PathKey]*realpathAliasSet
	if previous != nil {
		previousCache = previous.cacheFiles
		previousDirectories = previous.cacheDirectories
		previousAliases = previous.nodeModulesRealpathAliases
	}
	layeredFS := layerOverlayFileSystem(fs.host, newOverlays, lsproto.PositionEncodingKind(positionEncoding))
	builder := newSnapshotFSBuilderFromSource(layeredFS, previousCache, previousDirectories, previousAliases)

	if summary.HasExcessiveWatchEvents() {
		if summary.InvalidateAll {
			builder.invalidateCache()
		} else if !builder.watchChangesOverlapCache(summary, previousOpenFiles, openFiles) {
			summary.Changed = collections.Set[lsproto.DocumentUri]{}
			summary.Deleted = collections.Set[lsproto.DocumentUri]{}
		} else if summary.IncludesWatchChangeOutsideNodeModules {
			builder.invalidateCache()
		} else {
			builder.invalidateNodeModulesCache()
		}
	} else {
		summary = builder.markDirtyFiles(summary)
		summary = builder.convertOpenAndCloseToChanges(summary, previousOpenFiles, openFiles)
	}
	for path := range openFiles {
		if entry, ok := builder.cacheFiles.Load(path); ok {
			builder.deleteCacheEntry(entry)
		}
	}

	snapshot, changed := builder.Finalize()
	return snapshotOutput(snapshot, summary, changed, false, input.Inspect, registry), snapshot
}

func runURICase(input uriCaseInput) (output uriCaseOutput) {
	output.Name = input.Name
	defer func() {
		if recover() != nil {
			output.Error = true
		}
	}()

	switch input.Operation {
	case "normalize":
		var documentURI lsproto.DocumentUri
		if err := tsjson.Unmarshal([]byte(strconv.Quote(input.Value)), &documentURI); err != nil {
			output.Error = true
			return output
		}
		var plainURI lsproto.URI
		if err := tsjson.Unmarshal([]byte(strconv.Quote(input.Value)), &plainURI); err != nil {
			output.Error = true
			return output
		}
		output.Normalized = string(documentURI)
		if string(plainURI) != output.Normalized {
			output.Error = true
		}
	case "uri_to_file":
		uri := lsproto.DocumentUri(input.Value)
		path := uri.Path()
		fileName := uri.FileName()
		output.Path = path.AsString()
		output.FileName = fileName.AsString()
		output.PathKey = uri.PathKey(caseSensitivityFromString(input.CaseSensitivity)).AsString()
		output.RoundTrip = string(lsconv.FileNameToDocumentURI(fileName))
		output.FileNameToURI = output.RoundTrip
		output.PathToURI = string(lsconv.PathToDocumentURI(path))
	case "path_to_uri":
		fileName := tspath.RootedFilePath(input.Value)
		path := fileName.AsPath()
		output.FileNameToURI = string(lsconv.FileNameToDocumentURI(fileName))
		output.PathToURI = string(lsconv.PathToDocumentURI(path))
		output.RoundTrip = string(lsconv.FileNameToDocumentURI(fileName))
	case "dynamic_try":
		uri, ok := lsproto.TryDynamicFileNameToDocumentUri(tspath.RootedPath(input.Value))
		output.DynamicOK = ok
		output.DynamicURI = string(uri)
		if ok {
			output.RoundTrip = string(lsconv.PathToDocumentURI(tspath.RootedPath(input.Value)))
			output.FileName = uri.FileName().AsString()
		}
	}
	return output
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
		GoVersion:       runtime.Version(),
		Results:         make([]scenarioOutput, 0, len(request.Scenarios)),
		URIResults:      make([]uriCaseOutput, 0, len(request.UriCases)),
		SnapshotResults: make([]snapshotScenarioOutput, 0, len(request.SnapshotScenarios)),
	}
	for _, scenario := range request.Scenarios {
		caseSensitivity := caseSensitivityFromString(scenario.CaseSensitivity)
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

	for _, uriCase := range request.UriCases {
		response.URIResults = append(response.URIResults, runURICase(uriCase))
	}

	for _, scenario := range request.SnapshotScenarios {
		caseSensitivity := caseSensitivityFromString(scenario.CaseSensitivity)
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
		result := snapshotScenarioOutput{
			Name:    scenario.Name,
			Batches: make([]snapshotBatchOutput, 0, len(scenario.Batches)),
		}
		var previous *SnapshotFS
		registry := make(map[FileHandle]int)
		for _, batch := range scenario.Batches {
			batchResult, next := runSnapshotBatch(fs, previous, scenario.PositionEncoding, batch, registry)
			result.Batches = append(result.Batches, batchResult)
			if !batchResult.Panicked {
				previous = next
			}
		}
		response.SnapshotResults = append(response.SnapshotResults, result)
	}

	data, err = json.Marshal(response)
	if err != nil {
		t.Fatal(err)
	}
	if err := os.WriteFile(outputPath, data, 0o644); err != nil {
		t.Fatal(err)
	}
}
