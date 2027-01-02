// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/ls/symbols.go and tsc/internal/ls/lsconv/converters.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: in-package Go oracle for document-symbol navigation.

package ls

import (
	"context"
	"encoding/json"
	"os"
	"runtime"
	"testing"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/collections"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/ls/lsconv"
	"github.com/microsoft/TypeScript/tsc/internal/lsp/lsproto"
	"github.com/microsoft/TypeScript/tsc/internal/parser"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
)

type positionInput struct {
	Line      uint32 `json:"line"`
	Character uint32 `json:"character"`
}

type rangeInput struct {
	Start positionInput `json:"start"`
	End   positionInput `json:"end"`
}

type scenarioInput struct {
	Name             string `json:"name"`
	PositionEncoding string `json:"positionEncoding"`
	LanguageKind     string `json:"languageKind"`
	Text             string `json:"text"`
	Hierarchical     bool   `json:"hierarchical"`
}

type oracleRequest struct {
	Scenarios []scenarioInput `json:"scenarios"`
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

type scenarioOutput struct {
	Name               string                    `json:"name"`
	DocumentSymbols    []documentSymbolOutput    `json:"documentSymbols"`
	SymbolInformations []symbolInformationOutput `json:"symbolInformations"`
}

type oracleEnvelope struct {
	GoVersion string           `json:"goVersion"`
	Results   []scenarioOutput `json:"results"`
}

func toRangeOutput(value lsproto.Range) rangeInput {
	return rangeInput{
		Start: positionInput{Line: value.Start.Line, Character: value.Start.Character},
		End:   positionInput{Line: value.End.Line, Character: value.End.Character},
	}
}

func toTagsOutput(tags *[]lsproto.SymbolTag) *[]uint32 {
	if tags == nil {
		return nil
	}
	values := make([]uint32, len(*tags))
	for i, tag := range *tags {
		values[i] = uint32(tag)
	}
	return &values
}

func toDocumentSymbolOutputs(symbols []*lsproto.DocumentSymbol) []documentSymbolOutput {
	if symbols == nil {
		return nil
	}
	result := make([]documentSymbolOutput, len(symbols))
	for i, symbol := range symbols {
		result[i] = documentSymbolOutput{
			Name:           symbol.Name,
			Detail:         symbol.Detail,
			Kind:           uint32(symbol.Kind),
			Tags:           toTagsOutput(symbol.Tags),
			Deprecated:     symbol.Deprecated,
			Range:          toRangeOutput(symbol.Range),
			SelectionRange: toRangeOutput(symbol.SelectionRange),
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

func runScenario(input scenarioInput) scenarioOutput {
	const fileName = "/src/navigation.ts"
	const documentURI = lsproto.DocumentUri("file:///src/navigation.ts")
	lineMap := lsconv.ComputeLSPLineStarts(input.Text)
	converters := lsconv.NewConverters(
		lsproto.PositionEncodingKind(input.PositionEncoding),
		func(tspath.RootedFilePath) *lsconv.LSPLineMap { return lineMap },
	)
	service := &LanguageService{converters: converters}
	scriptKind := core.ScriptKindTS
	if input.LanguageKind != "" {
		scriptKind = lsconv.LanguageKindToScriptKind(lsproto.LanguageKind(input.LanguageKind))
	}
	file := parser.ParseSourceFile(ast.SourceFileParseOptions{
		FileName: fileName,
		PathKey:  fileName,
	}, input.Text, scriptKind)

	var symbols []*lsproto.DocumentSymbol
	var seen collections.Set[struct {
		name string
		kind lsproto.SymbolKind
		rng  lsproto.Range
	}]
	for _, symbol := range service.getDocumentSymbolsForChildren(context.Background(), file.AsNode(), file) {
		key := struct {
			name string
			kind lsproto.SymbolKind
			rng  lsproto.Range
		}{symbol.Name, symbol.Kind, symbol.Range}
		if seen.AddIfAbsent(key) {
			symbols = append(symbols, symbol)
		}
	}

	output := scenarioOutput{Name: input.Name}
	if input.Hierarchical {
		output.DocumentSymbols = toDocumentSymbolOutputs(symbols)
		return output
	}
	flat := flattenDocumentSymbols(symbols, documentURI)
	infos := make([]symbolInformationOutput, len(flat))
	for i, info := range flat {
		infos[i] = symbolInformationOutput{
			Name:          info.Name,
			Kind:          uint32(info.Kind),
			Tags:          toTagsOutput(info.Tags),
			ContainerName: info.ContainerName,
			Deprecated:    info.Deprecated,
			Location: locationOutput{
				URI:   string(info.Location.Uri),
				Range: toRangeOutput(info.Location.Range),
			},
		}
	}
	output.SymbolInformations = infos
	return output
}

func TestLSPNavigationOracle(t *testing.T) {
	inputPath := os.Getenv("LSPNAVIGATION_ORACLE_INPUT")
	outputPath := os.Getenv("LSPNAVIGATION_ORACLE_OUTPUT")
	if inputPath == "" || outputPath == "" {
		t.Fatal("LSPNAVIGATION_ORACLE_INPUT and LSPNAVIGATION_ORACLE_OUTPUT are required")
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
