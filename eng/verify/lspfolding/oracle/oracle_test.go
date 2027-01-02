// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/ls/folding.go and tsc/internal/ls/lsconv/converters.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: in-package Go oracle for folding-range navigation.

package ls

import (
	"cmp"
	"context"
	"encoding/json"
	"os"
	"runtime"
	"slices"
	"testing"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/collections"
	tsjson "github.com/microsoft/TypeScript/tsc/internal/json"
	"github.com/microsoft/TypeScript/tsc/internal/ls/lsconv"
	"github.com/microsoft/TypeScript/tsc/internal/lsp/lsproto"
	"github.com/microsoft/TypeScript/tsc/internal/parser"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
)

type scenarioInput struct {
	Name             string `json:"name"`
	PositionEncoding string `json:"positionEncoding"`
	LanguageKind     string `json:"languageKind"`
	Text             string `json:"text"`
	LineFoldingOnly  bool   `json:"lineFoldingOnly"`
	CollapsedText    bool   `json:"collapsedText"`
}

type oracleRequest struct {
	Scenarios []scenarioInput `json:"scenarios"`
}

type foldingRangeOutput struct {
	StartLine      uint32  `json:"startLine"`
	StartCharacter *uint32 `json:"startCharacter"`
	EndLine        uint32  `json:"endLine"`
	EndCharacter   *uint32 `json:"endCharacter"`
	Kind           *string `json:"kind"`
	CollapsedText  *string `json:"collapsedText"`
}

type scenarioOutput struct {
	Name          string                `json:"name"`
	FoldingRanges *[]foldingRangeOutput `json:"foldingRanges"`
}

type oracleEnvelope struct {
	GoVersion string           `json:"goVersion"`
	Results   []scenarioOutput `json:"results"`
}

func encodeFoldingRangeResponse(ranges []*lsproto.FoldingRange) (*[]foldingRangeOutput, error) {
	response := lsproto.FoldingRangesOrNull{FoldingRanges: &ranges}
	data, err := tsjson.Marshal(&response)
	if err != nil {
		return nil, err
	}
	var outputs *[]foldingRangeOutput
	if err := json.Unmarshal(data, &outputs); err != nil {
		return nil, err
	}
	if outputs == nil {
		return nil, nil
	}
	result := make([]foldingRangeOutput, len(*outputs))
	copy(result, *outputs)
	return &result, nil
}

func runScenario(input scenarioInput) (scenarioOutput, error) {
	const fileName = "/src/navigation.ts"
	caps := &lsproto.ResolvedClientCapabilities{
		TextDocument: lsproto.ResolvedTextDocumentClientCapabilities{
			FoldingRange: lsproto.ResolvedFoldingRangeClientCapabilities{
				LineFoldingOnly: input.LineFoldingOnly,
				FoldingRange: lsproto.ResolvedClientFoldingRangeOptions{
					CollapsedText: input.CollapsedText,
				},
			},
		},
	}
	ctx := lsproto.WithClientCapabilities(context.Background(), caps)
	lineMap := lsconv.ComputeLSPLineStarts(input.Text)
	converters := lsconv.NewConverters(
		lsproto.PositionEncodingKind(input.PositionEncoding),
		func(tspath.RootedFilePath) *lsconv.LSPLineMap { return lineMap },
	)
	service := &LanguageService{converters: converters}
	file := parser.ParseSourceFile(ast.SourceFileParseOptions{
		FileName: fileName,
		PathKey:  fileName,
	}, input.Text, lsconv.LanguageKindToScriptKind(lsproto.LanguageKind(input.LanguageKind)))
	var res []*lsproto.FoldingRange
	ranges := service.addNodeOutliningSpans(ctx, file)
	ranges = append(ranges, service.addRegionOutliningSpans(ctx, file)...)
	if caps.TextDocument.FoldingRange.LineFoldingOnly {
		ranges = service.adjustFoldingEnd(ranges, file)
	}
	res = append(res, ranges...)
	slices.SortStableFunc(res, func(a, b *lsproto.FoldingRange) int {
		if c := cmp.Compare(a.StartLine, b.StartLine); c != 0 {
			return c
		}
		if c := cmp.Compare(*a.StartCharacter, *b.StartCharacter); c != 0 {
			return c
		}
		if c := cmp.Compare(a.EndLine, b.EndLine); c != 0 {
			return c
		}
		return cmp.Compare(*a.EndCharacter, *b.EndCharacter)
	})
	seen := collections.Set[foldingRangeKey]{}
	res = slices.DeleteFunc(res, func(foldingRange *lsproto.FoldingRange) bool {
		return !seen.AddIfAbsent(keyForFoldingRange(foldingRange))
	})
	outputs, err := encodeFoldingRangeResponse(res)
	if err != nil {
		return scenarioOutput{}, err
	}
	return scenarioOutput{
		Name:          input.Name,
		FoldingRanges: outputs,
	}, nil
}

func TestLSPFoldingOracle(t *testing.T) {
	inputPath := os.Getenv("LSPFOLDING_ORACLE_INPUT")
	outputPath := os.Getenv("LSPFOLDING_ORACLE_OUTPUT")
	if inputPath == "" || outputPath == "" {
		t.Fatal("LSPFOLDING_ORACLE_INPUT and LSPFOLDING_ORACLE_OUTPUT are required")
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
		result, err := runScenario(scenario)
		if err != nil {
			t.Fatal(err)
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
