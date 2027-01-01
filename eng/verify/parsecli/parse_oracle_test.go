// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Upstream file: internal/parser/parser.go.
// Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: verification-only Go overlay oracle emitting production source-file trees as NDJSON for ParseCliVerifier.

package parser

import (
	"encoding/json"
	"os"
	"strings"
	"testing"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
)

type cliOracleCaseInput struct {
	Name       string `json:"name"`
	Source     string `json:"source"`
	ScriptKind string `json:"scriptKind"`
}

type cliOracleCaseOutput struct {
	Name   string `json:"name"`
	Ndjson string `json:"ndjson"`
}

type cliOracleNodeRecord struct {
	Record     string `json:"record"`
	Depth      int    `json:"depth"`
	Kind       string `json:"kind"`
	Flags      uint32 `json:"flags"`
	Pos        int    `json:"pos"`
	End        int    `json:"end"`
	ScriptKind string `json:"scriptKind,omitempty"`
}

type cliOracleDiagnosticRecord struct {
	Record   string `json:"record"`
	Code     int32  `json:"code"`
	Category string `json:"category"`
	Message  string `json:"message"`
	Pos      int    `json:"pos"`
	End      int    `json:"end"`
}

func TestTSCSCliOracle(t *testing.T) {
	inputPath := os.Getenv("TSCS_CLI_ORACLE_INPUT")
	outputPath := os.Getenv("TSCS_CLI_ORACLE_OUTPUT")
	if inputPath == "" || outputPath == "" {
		t.Fatal("TSCS_CLI_ORACLE_INPUT and TSCS_CLI_ORACLE_OUTPUT are required")
	}

	inputBytes, err := os.ReadFile(inputPath)
	if err != nil {
		t.Fatalf("read input: %v", err)
	}
	var cases []cliOracleCaseInput
	if err := json.Unmarshal(inputBytes, &cases); err != nil {
		t.Fatalf("decode input: %v", err)
	}

	results := make([]cliOracleCaseOutput, 0, len(cases))
	for _, testCase := range cases {
		kind, ok := parseCliScriptKind(testCase.ScriptKind)
		if !ok {
			t.Fatalf("case %q: unsupported script kind %q", testCase.Name, testCase.ScriptKind)
		}
		results = append(results, cliOracleCaseOutput{
			Name:   testCase.Name,
			Ndjson: runCliOracleCase(t, testCase.Source, kind),
		})
	}

	outputBytes, err := json.Marshal(results)
	if err != nil {
		t.Fatalf("encode output: %v", err)
	}
	if err := os.WriteFile(outputPath, outputBytes, 0o600); err != nil {
		t.Fatalf("write output: %v", err)
	}
}

func runCliOracleCase(t *testing.T, source string, kind core.ScriptKind) string {
	t.Helper()
	fileName := tspath.RootedFilePathFromNormalized(cliOracleFileName(kind))
	options := ast.SourceFileParseOptions{
		FileName: fileName,
		PathKey:  tspath.CaseSensitive.PathKey(fileName.AsPath()),
	}
	sourceFile := ParseSourceFile(options, source, kind)

	var builder strings.Builder
	writeRecord := func(value any) {
		encoded, err := json.Marshal(value)
		if err != nil {
			t.Fatalf("encode record: %v", err)
		}
		builder.Write(encoded)
		builder.WriteByte('\n')
	}

	var walk func(node *ast.Node, depth int)
	walk = func(node *ast.Node, depth int) {
		record := cliOracleNodeRecord{
			Record: "node",
			Depth:  depth,
			Kind:   strings.TrimPrefix(node.Kind.String(), "Kind"),
			Flags:  uint32(node.Flags),
			Pos:    node.Pos(),
			End:    node.End(),
		}
		if depth == 0 {
			record.ScriptKind = strings.TrimPrefix(kind.String(), "ScriptKind")
		}
		writeRecord(record)
		node.ForEachChild(func(child *ast.Node) bool {
			walk(child, depth+1)
			return false
		})
	}
	walk(sourceFile.AsNode(), 0)

	for _, diagnostic := range sourceFile.Diagnostics() {
		writeRecord(cliOracleDiagnosticRecord{
			Record:   "diagnostic",
			Code:     diagnostic.Code(),
			Category: strings.TrimPrefix(diagnostic.Category().String(), "Category"),
			Message:  diagnostic.String(),
			Pos:      diagnostic.Pos(),
			End:      diagnostic.End(),
		})
	}
	return builder.String()
}

func parseCliScriptKind(name string) (core.ScriptKind, bool) {
	switch strings.ToUpper(name) {
	case "JS":
		return core.ScriptKindJS, true
	case "JSX":
		return core.ScriptKindJSX, true
	case "TS":
		return core.ScriptKindTS, true
	case "TSX":
		return core.ScriptKindTSX, true
	case "JSON":
		return core.ScriptKindJSON, true
	default:
		return core.ScriptKindUnknown, false
	}
}

func cliOracleFileName(kind core.ScriptKind) string {
	switch kind {
	case core.ScriptKindJS:
		return "/oracle/input.js"
	case core.ScriptKindJSX:
		return "/oracle/input.jsx"
	case core.ScriptKindTSX:
		return "/oracle/input.tsx"
	case core.ScriptKindJSON:
		return "/oracle/input.json"
	default:
		return "/oracle/input.ts"
	}
}
