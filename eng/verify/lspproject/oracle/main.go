// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/project/session.go, tsc/internal/ls/symbols.go,
// tsc/internal/ls/folding.go, tsc/internal/ls/selectionranges.go, tsc/internal/ls/diagnostics.go, and
// tsc/internal/ls/lsconv/converters.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: persistent per-corpus session oracle exposing raw
// Go protocol JSON for syntactic diagnostics, document symbols, folding
// ranges, and selection ranges over open/edit/recover/close lifecycles.

package main

import (
	"context"
	"encoding/json"
	"fmt"
	"os"

	"github.com/microsoft/TypeScript/tsc/internal/bundled"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	tsjson "github.com/microsoft/TypeScript/tsc/internal/json"
	"github.com/microsoft/TypeScript/tsc/internal/ls"
	"github.com/microsoft/TypeScript/tsc/internal/ls/lsconv"
	"github.com/microsoft/TypeScript/tsc/internal/ls/lsutil"
	"github.com/microsoft/TypeScript/tsc/internal/lsp/lsproto"
	"github.com/microsoft/TypeScript/tsc/internal/project"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
	"github.com/microsoft/TypeScript/tsc/internal/vfs/osvfs"
)

const (
	insertText    = "const __tscs_lspproject_probe = ;\n"
	insertEndLine = 1
)

type fileRequest struct {
	Index      int             `json:"index"`
	Root       string          `json:"root"`
	Path       string          `json:"path"`
	Uri        string          `json:"uri"`
	LanguageID string          `json:"languageId"`
	Positions  []positionInput `json:"positions"`
}

type positionInput struct {
	Line      uint32 `json:"line"`
	Character uint32 `json:"character"`
}

type oracleInput struct {
	Files []fileRequest `json:"files"`
}

type phaseResult struct {
	Phase           string          `json:"phase"`
	Diagnostics     json.RawMessage `json:"diagnostics"`
	DocumentSymbols json.RawMessage `json:"documentSymbols"`
	FoldingRanges   json.RawMessage `json:"foldingRanges"`
	SelectionRanges json.RawMessage `json:"selectionRanges"`
}

type fileResult struct {
	Index  int           `json:"index"`
	Error  string        `json:"error,omitempty"`
	Phases []phaseResult `json:"phases,omitempty"`
}

type sessionEntry struct {
	ctx     context.Context
	session *project.Session
}

func main() {
	if len(os.Args) != 2 {
		fmt.Fprintln(os.Stderr, "usage: oracle <requests.json>")
		os.Exit(2)
	}

	data, err := os.ReadFile(os.Args[1])
	if err != nil {
		fmt.Fprintln(os.Stderr, err)
		os.Exit(1)
	}

	var input oracleInput
	if err := json.Unmarshal(data, &input); err != nil {
		fmt.Fprintln(os.Stderr, err)
		os.Exit(1)
	}

	encoder := json.NewEncoder(os.Stdout)
	encoder.SetEscapeHTML(false)
	sessions := map[string]*sessionEntry{}
	defer func() {
		for _, entry := range sessions {
			entry.session.Close()
		}
	}()

	for _, request := range input.Files {
		entry, ok := sessions[request.Root]
		if !ok {
			entry = newSession(context.Background(), request.Root)
			sessions[request.Root] = entry
		}
		result := executeFile(entry, request)
		if err := encoder.Encode(result); err != nil {
			fmt.Fprintln(os.Stderr, err)
			os.Exit(1)
		}
		if result.Error != "" {
			fmt.Fprintf(os.Stderr, "file %d: %s\n", result.Index, result.Error)
		}
	}
}

func newSession(parent context.Context, root string) *sessionEntry {
	caps := &lsproto.ResolvedClientCapabilities{}
	caps.TextDocument.DocumentSymbol.HierarchicalDocumentSymbolSupport = true
	caps.TextDocument.FoldingRange.LineFoldingOnly = false
	caps.TextDocument.FoldingRange.FoldingRange.CollapsedText = true
	ctx := lsproto.WithClientCapabilities(parent, caps)
	rootDir := tspath.RootedDirectoryPathFromAbsolute(root)
	fs := bundled.WrapFS(osvfs.FS())
	session := project.NewSession(&project.SessionInit{
		BackgroundCtx: ctx,
		Options: &project.SessionOptions{
			CurrentDirectory:       rootDir,
			DefaultLibraryPath:     bundled.LibPath(),
			PositionEncoding:       lsproto.PositionEncodingKindUTF16,
			WatchEnabled:           false,
			LoggingEnabled:         false,
			TelemetryEnabled:       false,
			PushDiagnosticsEnabled: false,
			RunExternalCode:        false,
			InitialWorkspaceRoots:  []tspath.RootedDirectoryPath{rootDir},
			InitialWorkspaceFolders: []ls.WorkspaceFolder{{
				Path: rootDir,
				Name: rootDir.BaseName(),
			}},
			DebounceDelay: 0,
		},
		FS: fs,
	})
	prefs := lsutil.NewDefaultUserPreferences()
	prefs.IncludeCompletionsForModuleExports = core.TSFalse
	session.InitializeWithUserConfig(prefs)
	return &sessionEntry{ctx: ctx, session: session}
}

func executeFile(entry *sessionEntry, request fileRequest) (result fileResult) {
	result.Index = request.Index
	defer func() {
		if recovered := recover(); recovered != nil {
			result = fileResult{Index: request.Index, Error: fmt.Sprintf("panic: %v", recovered)}
		}
	}()

	ctx := entry.ctx
	session := entry.session
	uri := lsproto.DocumentUri(request.Uri)
	languageKind := lsproto.LanguageKind(request.LanguageID)
	path := tspath.RootedFilePathFromAbsolute(request.Path)
	contents, ok := entry.session.FS().ReadFile(path)
	if !ok {
		return fileResult{Index: request.Index, Error: "unable to read source file"}
	}

	session.DidOpenFile(ctx, uri, 1, contents, languageKind)
	baseline, err := capturePhases(ctx, session, uri, request.Positions)
	if err != nil {
		return fileResult{Index: request.Index, Error: "baseline: " + err.Error()}
	}

	start := lsproto.Position{Line: 0, Character: 0}
	session.DidChangeFile(ctx, uri, 2, []lsproto.TextDocumentContentChangePartialOrWholeDocument{{
		Partial: &lsproto.TextDocumentContentChangePartial{
			Range: lsproto.Range{Start: start, End: start},
			Text:  insertText,
		},
	}})
	edited, err := capturePhases(ctx, session, uri, request.Positions)
	if err != nil {
		return fileResult{Index: request.Index, Error: "edited: " + err.Error()}
	}

	session.DidChangeFile(ctx, uri, 3, []lsproto.TextDocumentContentChangePartialOrWholeDocument{{
		Partial: &lsproto.TextDocumentContentChangePartial{
			Range: lsproto.Range{
				Start: start,
				End:   lsproto.Position{Line: insertEndLine, Character: 0},
			},
			Text: "",
		},
	}})
	recovered, err := capturePhases(ctx, session, uri, request.Positions)
	if err != nil {
		return fileResult{Index: request.Index, Error: "recovered: " + err.Error()}
	}

	session.DidCloseFile(ctx, uri)
	closed, err := capturePhases(ctx, session, uri, request.Positions)
	if err != nil {
		return fileResult{Index: request.Index, Error: "closed: " + err.Error()}
	}

	session.WaitForBackgroundTasks()
	return fileResult{
		Index: request.Index,
		Phases: []phaseResult{
			newPhaseResult("baseline", baseline),
			newPhaseResult("edited", edited),
			newPhaseResult("recovered", recovered),
			newPhaseResult("closed", closed),
		},
	}
}

type capturedPhase struct {
	diagnostics     json.RawMessage
	documentSymbols json.RawMessage
	foldingRanges   json.RawMessage
	selectionRanges json.RawMessage
}

func newPhaseResult(name string, captured capturedPhase) phaseResult {
	return phaseResult{
		Phase:           name,
		Diagnostics:     captured.diagnostics,
		DocumentSymbols: captured.documentSymbols,
		FoldingRanges:   captured.foldingRanges,
		SelectionRanges: captured.selectionRanges,
	}
}

func capturePhases(
	ctx context.Context,
	session *project.Session,
	uri lsproto.DocumentUri,
	positions []positionInput,
) (capturedPhase, error) {
	service, err := session.GetLanguageService(ctx, uri)
	if err != nil {
		return capturedPhase{}, err
	}

	diagnostics, err := marshalSyntacticDiagnostics(ctx, session, service, uri)
	if err != nil {
		return capturedPhase{}, fmt.Errorf("diagnostics: %w", err)
	}
	symbols, err := service.ProvideDocumentSymbols(ctx, uri)
	if err != nil {
		return capturedPhase{}, fmt.Errorf("documentSymbol: %w", err)
	}
	encodedSymbols, err := tsjson.Marshal(&symbols)
	if err != nil {
		return capturedPhase{}, fmt.Errorf("documentSymbol marshal: %w", err)
	}
	folding, err := service.ProvideFoldingRange(ctx, uri)
	if err != nil {
		return capturedPhase{}, fmt.Errorf("foldingRange: %w", err)
	}
	encodedFolding, err := tsjson.Marshal(&folding)
	if err != nil {
		return capturedPhase{}, fmt.Errorf("foldingRange marshal: %w", err)
	}
	selectionPositions := make([]lsproto.Position, len(positions))
	for index, position := range positions {
		selectionPositions[index] = lsproto.Position{Line: position.Line, Character: position.Character}
	}
	selection, err := service.ProvideSelectionRanges(ctx, &lsproto.SelectionRangeParams{
		TextDocument: lsproto.TextDocumentIdentifier{Uri: uri},
		Positions:    selectionPositions,
	})
	if err != nil {
		return capturedPhase{}, fmt.Errorf("selectionRange: %w", err)
	}
	encodedSelection, err := tsjson.Marshal(&selection)
	if err != nil {
		return capturedPhase{}, fmt.Errorf("selectionRange marshal: %w", err)
	}
	return capturedPhase{
		diagnostics:     diagnostics,
		documentSymbols: encodedSymbols,
		foldingRanges:   encodedFolding,
		selectionRanges: encodedSelection,
	}, nil
}

func marshalSyntacticDiagnostics(
	ctx context.Context,
	session *project.Session,
	service *ls.LanguageService,
	uri lsproto.DocumentUri,
) (json.RawMessage, error) {
	program := service.GetProgram()
	file := program.GetSourceFile(uri.FileName())
	if file == nil {
		return nil, fmt.Errorf("source file not found in program")
	}
	astDiagnostics := program.GetSyntacticDiagnostics(ctx, file)
	items := make([]*lsproto.Diagnostic, 0, len(astDiagnostics))
	converters := session.Snapshot().Converters()
	for _, diagnostic := range astDiagnostics {
		items = append(items, lsconv.DiagnosticToLSPPull(ctx, converters, diagnostic, false))
	}
	report := &lsproto.RelatedFullDocumentDiagnosticReport{
		Kind:  lsproto.StringLiteralFull{},
		Items: items,
	}
	return tsjson.Marshal(report)
}
