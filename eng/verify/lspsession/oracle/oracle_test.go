// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/lsp/server.go, tsc/internal/project/session.go, and
// tsc/internal/ls/{diagnostics,symbols,folding}.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: in-package Go oracle for the typed language-session slice.

package lsp

import (
	"context"
	"encoding/json"
	"errors"
	"io"
	"os"
	"runtime"
	"testing"

	"github.com/microsoft/TypeScript/tsc/internal/bundled"
	"github.com/microsoft/TypeScript/tsc/internal/lsp/lsproto"
	"github.com/microsoft/TypeScript/tsc/internal/project"
	"github.com/microsoft/TypeScript/tsc/internal/project/logging"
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

type stepInput struct {
	Kind         string               `json:"kind"`
	URI          string               `json:"uri"`
	Version      int32                `json:"version"`
	LanguageKind string               `json:"languageKind"`
	Text         string               `json:"text"`
	Changes      []contentChangeInput `json:"changes"`
	Positions    []positionInput      `json:"positions"`
}

type scenarioInput struct {
	Name              string            `json:"name"`
	PositionEncodings []string          `json:"positionEncodings"`
	Hierarchical      bool              `json:"hierarchical"`
	LineFoldingOnly   bool              `json:"lineFoldingOnly"`
	CollapsedText     bool              `json:"collapsedText"`
	InitialDisk       map[string]string `json:"initialDisk"`
	Steps             []stepInput       `json:"steps"`
}

type oracleRequest struct {
	Scenarios []scenarioInput `json:"scenarios"`
}

type initializeOutput struct {
	PositionEncoding       string `json:"positionEncoding"`
	OpenClose              bool   `json:"openClose"`
	Change                 uint32 `json:"change"`
	Save                   bool   `json:"save"`
	DiagnosticIdentifier   string `json:"diagnosticIdentifier"`
	InterFileDependencies  bool   `json:"interFileDependencies"`
	WorkspaceDiagnostics   bool   `json:"workspaceDiagnostics"`
	DocumentSymbolProvider bool   `json:"documentSymbolProvider"`
	FoldingRangeProvider   bool   `json:"foldingRangeProvider"`
	SelectionRangeProvider bool   `json:"selectionRangeProvider"`
	ServerName             string `json:"serverName"`
	ServerVersion          string `json:"serverVersion"`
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

type documentSymbolOutput struct {
	Name           string                 `json:"name"`
	Detail         *string                `json:"detail"`
	Kind           uint32                 `json:"kind"`
	Tags           *[]uint32              `json:"tags"`
	Deprecated     *bool                  `json:"deprecated"`
	Range          rangeInput             `json:"range"`
	SelectionRange rangeInput             `json:"selectionRange"`
	Children       []documentSymbolOutput `json:"children"`
}

type locationOutput struct {
	URI   string     `json:"uri"`
	Range rangeInput `json:"range"`
}

type symbolInformationOutput struct {
	Name          string         `json:"name"`
	Kind          uint32         `json:"kind"`
	Tags          *[]uint32      `json:"tags"`
	ContainerName *string        `json:"containerName"`
	Deprecated    *bool          `json:"deprecated"`
	Location      locationOutput `json:"location"`
}

type foldingRangeOutput struct {
	StartLine      uint32  `json:"startLine"`
	StartCharacter *uint32 `json:"startCharacter"`
	EndLine        uint32  `json:"endLine"`
	EndCharacter   *uint32 `json:"endCharacter"`
	Kind           *string `json:"kind"`
	CollapsedText  *string `json:"collapsedText"`
}

type selectionRangeOutput struct {
	Range  rangeInput            `json:"range"`
	Parent *selectionRangeOutput `json:"parent"`
}

type stepOutput struct {
	Kind               string                    `json:"kind"`
	URI                string                    `json:"uri"`
	Accepted           bool                      `json:"accepted"`
	Diagnostics        []diagnosticOutput        `json:"diagnostics"`
	DocumentSymbols    []documentSymbolOutput    `json:"documentSymbols"`
	SymbolInformations []symbolInformationOutput `json:"symbolInformations"`
	FoldingRanges      []foldingRangeOutput      `json:"foldingRanges"`
	SelectionRanges    *[]selectionRangeOutput   `json:"selectionRanges"`
}

type scenarioOutput struct {
	Name             string           `json:"name"`
	Initialize       initializeOutput `json:"initialize"`
	ShutdownAccepted bool             `json:"shutdownAccepted"`
	ExitShouldStop   bool             `json:"exitShouldStop"`
	Steps            []stepOutput     `json:"steps"`
}

type oracleEnvelope struct {
	GoVersion string           `json:"goVersion"`
	Results   []scenarioOutput `json:"results"`
}

func toRangeInput(value lsproto.Range) rangeInput {
	return rangeInput{
		Start: positionInput{Line: value.Start.Line, Character: value.Start.Character},
		End:   positionInput{Line: value.End.Line, Character: value.End.Character},
	}
}

func toProtoRange(value rangeInput) lsproto.Range {
	return lsproto.Range{
		Start: lsproto.Position{Line: value.Start.Line, Character: value.Start.Character},
		End:   lsproto.Position{Line: value.End.Line, Character: value.End.Character},
	}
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

func toTagOutputs(tags *[]lsproto.SymbolTag) *[]uint32 {
	if tags == nil {
		return nil
	}
	result := make([]uint32, len(*tags))
	for i, tag := range *tags {
		result[i] = uint32(tag)
	}
	return &result
}

func toDiagnosticOutputs(items []*lsproto.Diagnostic) []diagnosticOutput {
	// Upstream tsjson uses encoding/json/v2, whose default encodes nil slices as [].
	// The response converters below preserve that encoding; runScenario still
	// checks union pointers to distinguish an absent response from an empty array.
	result := make([]diagnosticOutput, len(items))
	for i, value := range items {
		output := diagnosticOutput{
			Range:   toRangeInput(value.Range),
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
			for j, tag := range *value.Tags {
				tags[j] = uint32(tag)
			}
			output.Tags = &tags
		}
		if value.RelatedInformation != nil {
			related := make([]diagnosticRelatedOutput, len(*value.RelatedInformation))
			for j, item := range *value.RelatedInformation {
				related[j] = diagnosticRelatedOutput{
					URI:     string(item.Location.Uri),
					Range:   toRangeInput(item.Location.Range),
					Message: item.Message,
				}
			}
			output.RelatedInformation = &related
		}
		result[i] = output
	}
	return result
}

func toDocumentSymbolOutputs(symbols []*lsproto.DocumentSymbol) []documentSymbolOutput {
	result := make([]documentSymbolOutput, len(symbols))
	for i, symbol := range symbols {
		result[i] = documentSymbolOutput{
			Name:           symbol.Name,
			Detail:         symbol.Detail,
			Kind:           uint32(symbol.Kind),
			Tags:           toTagOutputs(symbol.Tags),
			Deprecated:     symbol.Deprecated,
			Range:          toRangeInput(symbol.Range),
			SelectionRange: toRangeInput(symbol.SelectionRange),
			Children:       toDocumentSymbolOutputsPtr(symbol.Children),
		}
	}
	return result
}

func toDocumentSymbolOutputsPtr(symbols *[]*lsproto.DocumentSymbol) []documentSymbolOutput {
	if symbols == nil {
		return nil
	}
	return toDocumentSymbolOutputs(*symbols)
}

func toSymbolInformationOutputs(infos []*lsproto.SymbolInformation) []symbolInformationOutput {
	result := make([]symbolInformationOutput, len(infos))
	for i, info := range infos {
		result[i] = symbolInformationOutput{
			Name:          info.Name,
			Kind:          uint32(info.Kind),
			Tags:          toTagOutputs(info.Tags),
			ContainerName: info.ContainerName,
			Deprecated:    info.Deprecated,
			Location: locationOutput{
				URI:   string(info.Location.Uri),
				Range: toRangeInput(info.Location.Range),
			},
		}
	}
	return result
}

func toFoldingRangeOutputs(ranges []*lsproto.FoldingRange) []foldingRangeOutput {
	result := make([]foldingRangeOutput, len(ranges))
	for i, foldingRange := range ranges {
		output := foldingRangeOutput{
			StartLine: foldingRange.StartLine,
			EndLine:   foldingRange.EndLine,
		}
		if foldingRange.StartCharacter != nil {
			value := *foldingRange.StartCharacter
			output.StartCharacter = &value
		}
		if foldingRange.EndCharacter != nil {
			value := *foldingRange.EndCharacter
			output.EndCharacter = &value
		}
		if foldingRange.Kind != nil {
			value := string(*foldingRange.Kind)
			output.Kind = &value
		}
		if foldingRange.CollapsedText != nil {
			value := *foldingRange.CollapsedText
			output.CollapsedText = &value
		}
		result[i] = output
	}
	return result
}

func toSelectionRangeOutput(value *lsproto.SelectionRange) *selectionRangeOutput {
	if value == nil {
		return nil
	}
	return &selectionRangeOutput{
		Range:  toRangeInput(value.Range),
		Parent: toSelectionRangeOutput(value.Parent),
	}
}

func runScenario(input scenarioInput) scenarioOutput {
	initialFiles := make(map[string]any, len(input.InitialDisk))
	for path, content := range input.InitialDisk {
		initialFiles[path] = content
	}
	fs := bundled.WrapFS(vfstest.FromMap(initialFiles, tspath.CaseInsensitive))
	srv := NewServer(&ServerOptions{
		Cwd:                "/src",
		FS:                 fs,
		DefaultLibraryPath: bundled.LibPath(),
		Err:                io.Discard,
	})
	srv.logger.SetVerbosity(lsproto.LogVerbosityOff)
	srv.backgroundCtx = context.Background()

	encodings := make([]lsproto.PositionEncodingKind, len(input.PositionEncodings))
	for i, encoding := range input.PositionEncodings {
		encodings[i] = lsproto.PositionEncodingKind(encoding)
	}
	hierarchical := input.Hierarchical
	lineFoldingOnly := input.LineFoldingOnly
	collapsedText := input.CollapsedText
	clientCapabilities := &lsproto.ClientCapabilities{
		General: &lsproto.GeneralClientCapabilities{PositionEncodings: &encodings},
		TextDocument: &lsproto.TextDocumentClientCapabilities{
			DocumentSymbol: &lsproto.DocumentSymbolClientCapabilities{
				HierarchicalDocumentSymbolSupport: &hierarchical,
			},
			FoldingRange: &lsproto.FoldingRangeClientCapabilities{
				LineFoldingOnly: &lineFoldingOnly,
				FoldingRange: &lsproto.ClientFoldingRangeOptions{
					CollapsedText: &collapsedText,
				},
			},
		},
	}
	initResult, err := srv.handleInitialize(
		context.Background(),
		&lsproto.InitializeParams{Capabilities: clientCapabilities},
		nil,
	)
	if err != nil {
		panic(err)
	}

	resultCaps := initResult.Capabilities
	syncOptions := resultCaps.TextDocumentSync.Options
	diagnosticOptions := resultCaps.DiagnosticProvider.Options
	initOutput := initializeOutput{
		PositionEncoding:       string(*resultCaps.PositionEncoding),
		OpenClose:              syncOptions.OpenClose != nil && *syncOptions.OpenClose,
		Change:                 uint32(*syncOptions.Change),
		Save:                   syncOptions.Save != nil && syncOptions.Save.Boolean != nil && *syncOptions.Save.Boolean,
		DiagnosticIdentifier:   "",
		InterFileDependencies:  diagnosticOptions.InterFileDependencies,
		WorkspaceDiagnostics:   diagnosticOptions.WorkspaceDiagnostics,
		DocumentSymbolProvider: resultCaps.DocumentSymbolProvider != nil && resultCaps.DocumentSymbolProvider.Boolean != nil && *resultCaps.DocumentSymbolProvider.Boolean,
		FoldingRangeProvider:   resultCaps.FoldingRangeProvider != nil && resultCaps.FoldingRangeProvider.Boolean != nil && *resultCaps.FoldingRangeProvider.Boolean,
		SelectionRangeProvider: resultCaps.SelectionRangeProvider != nil && resultCaps.SelectionRangeProvider.Boolean != nil && *resultCaps.SelectionRangeProvider.Boolean,
		ServerName:             initResult.ServerInfo.Name,
		ServerVersion:          "",
	}
	if diagnosticOptions.Identifier != nil {
		initOutput.DiagnosticIdentifier = *diagnosticOptions.Identifier
	}
	if initResult.ServerInfo.Version != nil {
		initOutput.ServerVersion = *initResult.ServerInfo.Version
	}

	ctx := lsproto.WithClientCapabilities(context.Background(), &srv.clientCapabilities)
	projectSession := project.NewSession(&project.SessionInit{
		BackgroundCtx: ctx,
		Options: &project.SessionOptions{
			CurrentDirectory:   "/src",
			DefaultLibraryPath: bundled.LibPath(),
			PositionEncoding:   srv.positionEncoding,
			WatchEnabled:       false,
			LoggingEnabled:     false,
		},
		FS:     fs,
		Logger: logging.NewNopLogger(),
	})
	srv.session = projectSession

	output := scenarioOutput{
		Name:       input.Name,
		Initialize: initOutput,
		Steps:      make([]stepOutput, 0, len(input.Steps)),
	}
	for _, step := range input.Steps {
		uri := lsproto.DocumentUri(step.URI)
		stepResult := stepOutput{Kind: step.Kind, URI: step.URI, Accepted: true}
		switch step.Kind {
		case "open":
			err = srv.handleDidOpen(ctx, &lsproto.DidOpenTextDocumentParams{
				TextDocument: &lsproto.TextDocumentItem{
					Uri:        uri,
					LanguageId: lsproto.LanguageKind(step.LanguageKind),
					Version:    step.Version,
					Text:       step.Text,
				},
			})
		case "change":
			err = srv.handleDidChange(ctx, &lsproto.DidChangeTextDocumentParams{
				TextDocument:   lsproto.VersionedTextDocumentIdentifier{Uri: uri, Version: step.Version},
				ContentChanges: toContentChanges(step.Changes),
			})
		case "save":
			err = srv.handleDidSave(ctx, &lsproto.DidSaveTextDocumentParams{
				TextDocument: lsproto.TextDocumentIdentifier{Uri: uri},
			})
		case "close":
			err = srv.handleDidClose(ctx, &lsproto.DidCloseTextDocumentParams{
				TextDocument: lsproto.TextDocumentIdentifier{Uri: uri},
			})
		case "diagnostics":
			ls, lsErr := projectSession.GetLanguageService(ctx, uri)
			if lsErr != nil {
				panic(lsErr)
			}
			response, diagErr := srv.handleDocumentDiagnostic(ctx, ls, &lsproto.DocumentDiagnosticParams{
				TextDocument: lsproto.TextDocumentIdentifier{Uri: uri},
			})
			if diagErr != nil {
				panic(diagErr)
			}
			stepResult.Diagnostics = toDiagnosticOutputs(response.FullDocumentDiagnosticReport.Items)
		case "symbols":
			ls, lsErr := projectSession.GetLanguageService(ctx, uri)
			if lsErr != nil {
				panic(lsErr)
			}
			response, symbolErr := srv.handleDocumentSymbol(ctx, ls, &lsproto.DocumentSymbolParams{
				TextDocument: lsproto.TextDocumentIdentifier{Uri: uri},
			})
			if symbolErr != nil {
				panic(symbolErr)
			}
			if response.DocumentSymbols != nil {
				stepResult.DocumentSymbols = toDocumentSymbolOutputs(*response.DocumentSymbols)
			}
			if response.SymbolInformations != nil {
				stepResult.SymbolInformations = toSymbolInformationOutputs(*response.SymbolInformations)
			}
		case "folding":
			ls, lsErr := projectSession.GetLanguageService(ctx, uri)
			if lsErr != nil {
				panic(lsErr)
			}
			response, foldingErr := srv.handleFoldingRange(ctx, ls, &lsproto.FoldingRangeParams{
				TextDocument: lsproto.TextDocumentIdentifier{Uri: uri},
			})
			if foldingErr != nil {
				panic(foldingErr)
			}
			if response.FoldingRanges != nil {
				stepResult.FoldingRanges = toFoldingRangeOutputs(*response.FoldingRanges)
			}
		case "selection":
			ls, lsErr := projectSession.GetLanguageService(ctx, uri)
			if lsErr != nil {
				panic(lsErr)
			}
			positions := make([]lsproto.Position, len(step.Positions))
			for index, position := range step.Positions {
				positions[index] = lsproto.Position{Line: position.Line, Character: position.Character}
			}
			response, selectionErr := srv.handleSelectionRange(ctx, ls, &lsproto.SelectionRangeParams{
				TextDocument: lsproto.TextDocumentIdentifier{Uri: uri},
				Positions:    positions,
			})
			if selectionErr != nil {
				panic(selectionErr)
			}
			if response.SelectionRanges != nil {
				values := make([]selectionRangeOutput, len(*response.SelectionRanges))
				for index, selectionRange := range *response.SelectionRanges {
					if selectionRange != nil {
						values[index] = *toSelectionRangeOutput(selectionRange)
					}
				}
				stepResult.SelectionRanges = &values
			}
		default:
			panic("unknown step kind: " + step.Kind)
		}
		if err != nil {
			panic(err)
		}
		projectSession.WaitForBackgroundTasks()
		output.Steps = append(output.Steps, stepResult)
	}

	projectSession.WaitForBackgroundTasks()
	if _, shutdownErr := srv.handleShutdown(ctx, lsproto.NoParams{}, nil); shutdownErr != nil {
		panic(shutdownErr)
	} else {
		output.ShutdownAccepted = true
	}
	exitErr := srv.handleExit(ctx, lsproto.NoParams{})
	output.ExitShouldStop = errors.Is(exitErr, io.EOF)
	return output
}

func TestLSPSessionOracle(t *testing.T) {
	inputPath := os.Getenv("LSPSESSION_ORACLE_INPUT")
	outputPath := os.Getenv("LSPSESSION_ORACLE_OUTPUT")
	if inputPath == "" || outputPath == "" {
		t.Fatal("LSPSESSION_ORACLE_INPUT and LSPSESSION_ORACLE_OUTPUT are required")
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
		response.Results = append(response.Results, runScenario(scenario))
	}

	data, err = json.Marshal(response)
	if err != nil {
		t.Fatal(err)
	}
	if err := os.WriteFile(outputPath, data, 0o644); err != nil {
		t.Fatal(err)
	}
}
