// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/lsp/lsproto, tsc/internal/ls/lsconv, tsc/internal/ls/format.go,
// and tsc/internal/fourslash/fourslash.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: offline oracle exposing real upstream conversion results for differential checks.

package main

import (
	"encoding/json"
	"fmt"
	"os"
	"runtime"

	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/ls/lsconv"
	"github.com/microsoft/TypeScript/tsc/internal/lsp/lsproto"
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

type textRangeInput struct {
	Pos int `json:"pos"`
	End int `json:"end"`
}

type changeInput struct {
	Pos     int    `json:"pos"`
	End     int    `json:"end"`
	NewText string `json:"newText"`
}

type editInput struct {
	Range   rangeInput `json:"range"`
	NewText string     `json:"newText"`
}

type segmentInput struct {
	VirtualStart  int `json:"virtualStart"`
	VirtualEnd    int `json:"virtualEnd"`
	OriginalStart int `json:"originalStart"`
	OriginalEnd   int `json:"originalEnd"`
	Kind          int `json:"kind"`
	Features      int `json:"features"`
}

type mappedInput struct {
	OriginalText string         `json:"originalText"`
	VirtualText  string         `json:"virtualText"`
	Segments     []segmentInput `json:"segments"`
}

type request struct {
	Name          string           `json:"name"`
	Text          string           `json:"text"`
	Encoding      string           `json:"encoding"`
	ByteOffsets   []int            `json:"byteOffsets"`
	LineOffsets   []int            `json:"lineOffsets"`
	Positions     []positionInput  `json:"positions"`
	ToRanges      []textRangeInput `json:"toRanges"`
	FromRanges    []rangeInput     `json:"fromRanges"`
	Changes       []changeInput    `json:"changes"`
	Edits         []editInput      `json:"edits"`
	Mapped        *mappedInput     `json:"mapped"`
}

type positionFidelity struct {
	Position positionInput `json:"position"`
	Fidelity int           `json:"fidelity"`
}

type mappedPosition struct {
	Position core.TextPos `json:"position"`
	Fidelity int          `json:"fidelity"`
}

type rangeFidelity struct {
	Range    rangeInput `json:"range"`
	Fidelity int        `json:"fidelity"`
}

type mappedRange struct {
	Span     textRangeInput `json:"span"`
	Fidelity int            `json:"fidelity"`
}

type textRangeOutput struct {
	Pos int `json:"pos"`
	End int `json:"end"`
}

type textEditOutput struct {
	Range   rangeInput `json:"range"`
	NewText string     `json:"newText"`
}

type changeOutput struct {
	Pos     int    `json:"pos"`
	End     int    `json:"end"`
	NewText string `json:"newText"`
}

type response struct {
	Name                    string             `json:"name"`
	Panicked                bool               `json:"panicked"`
	AsciiOnly               bool               `json:"asciiOnly"`
	LineStarts              []int              `json:"lineStarts"`
	LineIndexes             []int              `json:"lineIndexes"`
	ToPositions             []positionFidelity `json:"toPositions"`
	FromPositions           [][]mappedPosition `json:"fromPositions"`
	ToRanges                []rangeFidelity    `json:"toRanges"`
	FromRanges              [][]mappedRange    `json:"fromRanges"`
	FromRangesToOriginal    []textRangeOutput  `json:"fromRangesToOriginal"`
	TextEdits               []textEditOutput   `json:"textEdits"`
	ReverseEdits            []changeOutput     `json:"reverseEdits"`
}

type envelope struct {
	GoVersion string     `json:"goVersion"`
	Results   []response `json:"results"`
}

type testScript struct {
	name         string
	text         string
	originalText string
	spanMap      *spanmap.SpanMap
}

func (s *testScript) FileName() tspath.RootedFilePath {
	return tspath.ToRootedFilePath(s.name, "/")
}

func (s *testScript) OriginalFileName() tspath.RootedFilePath {
	return s.FileName()
}

func (s *testScript) Text() string         { return s.text }
func (s *testScript) OriginalText() string { return s.originalText }
func (s *testScript) SpanMap() *spanmap.SpanMap {
	return s.spanMap
}

func toPosition(value positionInput) lsproto.Position {
	return lsproto.Position{Line: value.Line, Character: value.Character}
}

func fromPosition(value lsproto.Position) positionInput {
	return positionInput{Line: value.Line, Character: value.Character}
}

func toRange(value rangeInput) lsproto.Range {
	return lsproto.Range{Start: toPosition(value.Start), End: toPosition(value.End)}
}

func fromRange(value lsproto.Range) rangeInput {
	return rangeInput{Start: fromPosition(value.Start), End: fromPosition(value.End)}
}

func toTextRange(value textRangeInput) core.TextRange {
	return core.NewTextRange(value.Pos, value.End)
}

func fromTextRange(value core.TextRange) textRangeInput {
	return textRangeInput{Pos: value.Pos(), End: value.End()}
}

func toLSProtoTextEdits(converters *lsconv.Converters, script *testScript, changes []core.TextChange) []textEditOutput {
	result := make([]textEditOutput, 0, len(changes))
	for _, change := range changes {
		lspRange, fidelity := converters.ToLSPRange(script, core.NewTextRange(change.Pos(), change.End()))
		if fidelity != spanmap.FidelityExact {
			return nil
		}
		result = append(result, textEditOutput{Range: fromRange(lspRange), NewText: change.NewText})
	}
	return result
}

func fromLSPRange(converters *lsconv.Converters, script *testScript, value lsproto.Range) core.TextRange {
	ranges := converters.FromLSPRange(script, value, spanmap.FeatureAll)
	if len(ranges) != 1 {
		return core.TextRange{}
	}
	return ranges[0].Span
}

func handle(req request) response {
	script := &testScript{name: "/oracle.ts"}
	if req.Mapped == nil {
		script.text = req.Text
		script.originalText = req.Text
	} else {
		script.text = req.Mapped.VirtualText
		script.originalText = req.Mapped.OriginalText
		segments := make([]spanmap.Segment, 0, len(req.Mapped.Segments))
		for _, segment := range req.Mapped.Segments {
			segments = append(segments, spanmap.Segment{
				VirtualStart:  core.TextPos(segment.VirtualStart),
				VirtualEnd:    core.TextPos(segment.VirtualEnd),
				OriginalStart: core.TextPos(segment.OriginalStart),
				OriginalEnd:   core.TextPos(segment.OriginalEnd),
				Kind:          spanmap.Kind(segment.Kind),
				Features:      spanmap.Feature(segment.Features),
			})
		}
		script.spanMap = spanmap.New(segments)
	}

	lineMap := lsconv.ComputeLSPLineStarts(script.originalText)
	converters := lsconv.NewConverters(
		lsproto.PositionEncodingKind(req.Encoding),
		func(tspath.RootedFilePath) *lsconv.LSPLineMap { return lineMap },
	)

	result := response{Name: req.Name, AsciiOnly: lineMap.AsciiOnly}
	result.LineStarts = make([]int, 0, len(lineMap.LineStarts))
	for _, lineStart := range lineMap.LineStarts {
		result.LineStarts = append(result.LineStarts, int(lineStart))
	}
	result.LineIndexes = make([]int, 0, len(req.LineOffsets))
	for _, offset := range req.LineOffsets {
		result.LineIndexes = append(result.LineIndexes, lineMap.ComputeIndexOfLineStart(core.TextPos(offset)))
	}

	result.ToPositions = make([]positionFidelity, 0, len(req.ByteOffsets))
	for _, offset := range req.ByteOffsets {
		position, fidelity := converters.ToLSPPosition(script, core.TextPos(offset))
		result.ToPositions = append(result.ToPositions, positionFidelity{Position: fromPosition(position), Fidelity: int(fidelity)})
	}

	result.FromPositions = make([][]mappedPosition, 0, len(req.Positions))
	for _, position := range req.Positions {
		mapped := converters.FromLSPPosition(script, toPosition(position), spanmap.FeatureAll)
		items := make([]mappedPosition, 0, len(mapped))
		for _, item := range mapped {
			items = append(items, mappedPosition{Position: item.Position, Fidelity: int(item.Fidelity)})
		}
		result.FromPositions = append(result.FromPositions, items)
	}

	result.ToRanges = make([]rangeFidelity, 0, len(req.ToRanges))
	for _, textRange := range req.ToRanges {
		converted, fidelity := converters.ToLSPRange(script, toTextRange(textRange))
		result.ToRanges = append(result.ToRanges, rangeFidelity{Range: fromRange(converted), Fidelity: int(fidelity)})
	}

	result.FromRanges = make([][]mappedRange, 0, len(req.FromRanges))
	result.FromRangesToOriginal = make([]textRangeOutput, 0, len(req.FromRanges))
	for _, lspRange := range req.FromRanges {
		mapped := converters.FromLSPRange(script, toRange(lspRange), spanmap.FeatureAll)
		items := make([]mappedRange, 0, len(mapped))
		for _, item := range mapped {
			items = append(items, mappedRange{Span: fromTextRange(item.Span), Fidelity: int(item.Fidelity)})
		}
		result.FromRanges = append(result.FromRanges, items)
		original := converters.FromLSPRangeToOriginal(script, toRange(lspRange))
		result.FromRangesToOriginal = append(result.FromRangesToOriginal, textRangeOutput{Pos: original.Pos(), End: original.End()})
	}

	changes := make([]core.TextChange, 0, len(req.Changes))
	for _, change := range req.Changes {
		changes = append(changes, core.TextChange{
			TextRange: core.NewTextRange(change.Pos, change.End),
			NewText:   change.NewText,
		})
	}
	result.TextEdits = toLSProtoTextEdits(converters, script, changes)

	result.ReverseEdits = make([]changeOutput, 0, len(req.Edits))
	for _, edit := range req.Edits {
		textRange := fromLSPRange(converters, script, toRange(edit.Range))
		result.ReverseEdits = append(result.ReverseEdits, changeOutput{
			Pos:     textRange.Pos(),
			End:     textRange.End(),
			NewText: edit.NewText,
		})
	}

	return result
}

func safeHandle(req request) (result response) {
	defer func() {
		if recover() != nil {
			result = response{Name: req.Name, Panicked: true}
		}
	}()
	return handle(req)
}

func main() {
	if len(os.Args) != 2 {
		fmt.Fprintln(os.Stderr, "usage: oracle <requests.json>")
		os.Exit(2)
	}
	data, err := os.ReadFile(os.Args[1])
	if err != nil {
		panic(err)
	}
	var requests []request
	if err := json.Unmarshal(data, &requests); err != nil {
		panic(err)
	}
	result := envelope{GoVersion: runtime.Version(), Results: make([]response, 0, len(requests))}
	for _, req := range requests {
		result.Results = append(result.Results, safeHandle(req))
	}
	data, err = json.Marshal(result)
	if err != nil {
		panic(err)
	}
	if _, err := os.Stdout.Write(data); err != nil {
		panic(err)
	}
}
