// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/ls/selectionranges.go, tsc/internal/ls/lsconv/converters.go, and
// tsc/internal/lsp/lsproto/lsp_generated.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: in-package Go oracle for smart selection ranges.

package ls

import (
	"encoding/json"
	"os"
	"runtime"
	"testing"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/ls/lsconv"
	"github.com/microsoft/TypeScript/tsc/internal/lsp/lsproto"
	"github.com/microsoft/TypeScript/tsc/internal/parser"
	"github.com/microsoft/TypeScript/tsc/internal/spanmap"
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
	Name             string          `json:"name"`
	PositionEncoding string          `json:"positionEncoding"`
	LanguageKind     string          `json:"languageKind"`
	Text             string          `json:"text"`
	Positions        []positionInput `json:"positions"`
}

type oracleRequest struct {
	Scenarios []scenarioInput `json:"scenarios"`
}

type selectionRangeOutput struct {
	Range  rangeInput            `json:"range"`
	Parent *selectionRangeOutput `json:"parent"`
}

type scenarioOutput struct {
	Name            string                  `json:"name"`
	SelectionRanges *[]selectionRangeOutput `json:"selectionRanges"`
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

func toSelectionRangeOutput(value *lsproto.SelectionRange) *selectionRangeOutput {
	if value == nil {
		return nil
	}
	return &selectionRangeOutput{
		Range:  toRangeOutput(value.Range),
		Parent: toSelectionRangeOutput(value.Parent),
	}
}

func runScenario(input scenarioInput) scenarioOutput {
	const fileName = "/src/selection.ts"
	lineMap := lsconv.ComputeLSPLineStarts(input.Text)
	converters := lsconv.NewConverters(
		lsproto.PositionEncodingKind(input.PositionEncoding),
		func(tspath.RootedFilePath) *lsconv.LSPLineMap { return lineMap },
	)
	service := &LanguageService{converters: converters}
	scriptKind := lsconv.LanguageKindToScriptKind(lsproto.LanguageKind(input.LanguageKind))
	file := parser.ParseSourceFile(ast.SourceFileParseOptions{
		FileName: fileName,
		PathKey:  fileName,
	}, input.Text, scriptKind)

	results := make([]*lsproto.SelectionRange, 0, len(input.Positions))
	valid := true
	for _, positionInput := range input.Positions {
		position := lsproto.Position{Line: positionInput.Line, Character: positionInput.Character}
		positions := converters.FromLSPPositionForSourceFile(file, position, spanmap.FeatureSelectionRanges)
		if len(positions) != 1 || !positions[0].Fidelity.IsSingleSegment() {
			valid = false
			break
		}
		selectionRange := getSmartSelectionRange(service, positions[0].Script, int(positions[0].Position))
		if selectionRange != nil {
			results = append(results, selectionRange)
		}
	}

	output := scenarioOutput{Name: input.Name}
	if !valid {
		return output
	}
	normalized := make([]selectionRangeOutput, len(results))
	for index, result := range results {
		normalized[index] = *toSelectionRangeOutput(result)
	}
	output.SelectionRanges = &normalized
	return output
}

func TestLSPSelectionOracle(t *testing.T) {
	inputPath := os.Getenv("LSPSELECTION_ORACLE_INPUT")
	outputPath := os.Getenv("LSPSELECTION_ORACLE_OUTPUT")
	if inputPath == "" || outputPath == "" {
		t.Fatal("LSPSELECTION_ORACLE_INPUT and LSPSELECTION_ORACLE_OUTPUT are required")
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
