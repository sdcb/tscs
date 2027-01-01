// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: verification-only overlay test that observes the locked Go
// parser's diagnostic entry points, deduplication, error-recovery state, and UTF-8 ranges.

package parser

import (
	"encoding/json"
	"os"
	"testing"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/diagnostics"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
)

type oracleInput struct {
	Cases []oracleCase `json:"cases"`
}

type oracleCase struct {
	Name   string `json:"name"`
	Source string `json:"source"`
}

type oracleDiagnostic struct {
	Code    int      `json:"code"`
	Pos     int      `json:"pos"`
	End     int      `json:"end"`
	Args    []string `json:"args"`
	HasFile bool     `json:"hasFile"`
}

type dedupProbe struct {
	InitialHasParseError   bool                `json:"initialHasParseError"`
	InitialDiagnosticCount int                 `json:"initialDiagnosticCount"`
	Results                []*oracleDiagnostic `json:"results"`
	DiagnosticCount        int                 `json:"diagnosticCount"`
	HasParseError          bool                `json:"hasParseError"`
	Diagnostics            []oracleDiagnostic  `json:"diagnostics"`
}

type entryPointsProbe struct {
	CurrentLet        *oracleDiagnostic  `json:"currentLet"`
	AdvancedToCafe    bool               `json:"advancedToCafe"`
	CurrentCafe       *oracleDiagnostic  `json:"currentCafe"`
	ExplicitUtf8      *oracleDiagnostic  `json:"explicitUtf8"`
	HasParseError     bool               `json:"hasParseError"`
	DiagnosticCount   int                `json:"diagnosticCount"`
	Diagnostics       []oracleDiagnostic `json:"diagnostics"`
	TokenIsIdentifier bool               `json:"tokenIsIdentifier"`
}

type nodeReference struct {
	Kind     int  `json:"kind"`
	Pos      int  `json:"pos"`
	End      int  `json:"end"`
	HasError bool `json:"hasError"`
}

type recoveryProbe struct {
	ExpectedFalse               bool               `json:"expectedFalse"`
	HasErrorAfterExpected       bool               `json:"hasErrorAfterExpected"`
	TokenUnchangedAfterExpected bool               `json:"tokenUnchangedAfterExpected"`
	FirstRecoveredToken         nodeReference      `json:"firstRecoveredToken"`
	HasErrorAfterFirstFinish    bool               `json:"hasErrorAfterFirstFinish"`
	SecondExpectedFalse         bool               `json:"secondExpectedFalse"`
	HasErrorAfterSecondExpected bool               `json:"hasErrorAfterSecondExpected"`
	SecondRecoveredToken        nodeReference      `json:"secondRecoveredToken"`
	HasErrorAfterSecondFinish   bool               `json:"hasErrorAfterSecondFinish"`
	ReachedEndOfFile            bool               `json:"reachedEndOfFile"`
	DiagnosticCount             int                `json:"diagnosticCount"`
	Diagnostics                 []oracleDiagnostic `json:"diagnostics"`
}

type sourceCaseResult struct {
	Name                string             `json:"name"`
	Diagnostics         []oracleDiagnostic `json:"diagnostics"`
	StatementCount      int                `json:"statementCount"`
	ErrorStatementCount int                `json:"errorStatementCount"`
	ErrorNodeCount      int                `json:"errorNodeCount"`
}

type oracleResponse struct {
	Dedup       dedupProbe         `json:"dedup"`
	EntryPoints entryPointsProbe   `json:"entryPoints"`
	Recovery    recoveryProbe      `json:"recovery"`
	Cases       []sourceCaseResult `json:"cases"`
}

func TestTSCSParseDiagnosticsOracle(t *testing.T) {
	inputPath := os.Getenv("TSCS_PARSEDIAG_INPUT")
	outputPath := os.Getenv("TSCS_PARSEDIAG_OUTPUT")
	if inputPath == "" || outputPath == "" {
		t.Fatal("TSCS_PARSEDIAG_INPUT and TSCS_PARSEDIAG_OUTPUT are required")
	}

	inputBytes, err := os.ReadFile(inputPath)
	if err != nil {
		t.Fatalf("read input: %v", err)
	}
	var input oracleInput
	if err := json.Unmarshal(inputBytes, &input); err != nil {
		t.Fatalf("decode input: %v", err)
	}

	response := oracleResponse{
		Dedup:       observeDedupProbe(),
		EntryPoints: observeEntryPointsProbe(),
		Recovery:    observeRecoveryProbe(),
		Cases:       make([]sourceCaseResult, 0, len(input.Cases)),
	}
	for _, testCase := range input.Cases {
		response.Cases = append(response.Cases, observeSourceCase(testCase))
	}

	outputBytes, err := json.Marshal(response)
	if err != nil {
		t.Fatalf("encode output: %v", err)
	}
	if err := os.WriteFile(outputPath, outputBytes, 0o600); err != nil {
		t.Fatalf("write output: %v", err)
	}
}

func observeDedupProbe() dedupProbe {
	p := newParser()
	p.initializeState(ast.SourceFileParseOptions{}, "", core.ScriptKindTS)
	initialHasParseError := p.hasParseError
	initialDiagnosticCount := len(p.diagnostics)

	results := []*oracleDiagnostic{
		snapshotDiagnosticPointer(p.parseErrorAtRange(core.NewTextRange(3, 7), diagnostics.Identifier_expected)),
		snapshotDiagnosticPointer(p.parseErrorAtRange(core.NewTextRange(3, 9), diagnostics.Expression_expected)),
		snapshotDiagnosticPointer(p.parseErrorAtRange(core.NewTextRange(4, 5), diagnostics.X_0_expected, ";")),
		snapshotDiagnosticPointer(p.parseErrorAtRange(core.NewTextRange(4, 9), diagnostics.Declaration_expected)),
		snapshotDiagnosticPointer(p.parseErrorAtRange(core.NewTextRange(3, 8), diagnostics.Statement_expected)),
	}
	return dedupProbe{
		InitialHasParseError:   initialHasParseError,
		InitialDiagnosticCount: initialDiagnosticCount,
		Results:                results,
		DiagnosticCount:        len(p.diagnostics),
		HasParseError:          p.hasParseError,
		Diagnostics:            snapshotDiagnostics(p.diagnostics),
	}
}

func observeEntryPointsProbe() entryPointsProbe {
	p := newParser()
	p.initializeState(ast.SourceFileParseOptions{}, "let café = 名;", core.ScriptKindTS)
	p.nextToken()
	currentLet := snapshotDiagnosticPointer(p.parseErrorAtCurrentToken(diagnostics.Expression_expected))
	p.nextToken()
	advancedToCafe := p.token == ast.KindIdentifier && p.scanner.TokenStart() == 4 && p.scanner.TokenEnd() == 9
	currentCafe := snapshotDiagnosticPointer(p.parseErrorAtCurrentToken(diagnostics.Declaration_expected))
	explicitUtf8 := snapshotDiagnosticPointer(p.parseErrorAt(12, 15, diagnostics.X_0_expected, "名"))
	p.scanError(diagnostics.X_0_expected, 15, 1, ";")
	return entryPointsProbe{
		CurrentLet:        currentLet,
		AdvancedToCafe:    advancedToCafe,
		CurrentCafe:       currentCafe,
		ExplicitUtf8:      explicitUtf8,
		HasParseError:     p.hasParseError,
		DiagnosticCount:   len(p.diagnostics),
		Diagnostics:       snapshotDiagnostics(p.diagnostics),
		TokenIsIdentifier: p.token == ast.KindIdentifier,
	}
}

func observeRecoveryProbe() recoveryProbe {
	p := newParser()
	p.initializeState(ast.SourceFileParseOptions{}, "a b", core.ScriptKindTS)
	p.nextToken()
	expected := p.parseExpected(ast.KindEqualsToken)
	hasErrorAfterExpected := p.hasParseError
	tokenUnchanged := p.token == ast.KindIdentifier && p.scanner.TokenStart() == 0 && p.scanner.TokenEnd() == 1
	firstToken := p.parseTokenNode()
	hasErrorAfterFirstFinish := p.hasParseError
	secondExpected := p.parseExpected(ast.KindSemicolonToken)
	hasErrorAfterSecondExpected := p.hasParseError
	secondToken := p.parseTokenNode()
	hasErrorAfterSecondFinish := p.hasParseError

	return recoveryProbe{
		ExpectedFalse:               expected,
		HasErrorAfterExpected:       hasErrorAfterExpected,
		TokenUnchangedAfterExpected: tokenUnchanged,
		FirstRecoveredToken:         snapshotNodeReference(firstToken),
		HasErrorAfterFirstFinish:    hasErrorAfterFirstFinish,
		SecondExpectedFalse:         secondExpected,
		HasErrorAfterSecondExpected: hasErrorAfterSecondExpected,
		SecondRecoveredToken:        snapshotNodeReference(secondToken),
		HasErrorAfterSecondFinish:   hasErrorAfterSecondFinish,
		ReachedEndOfFile:            p.token == ast.KindEndOfFile,
		DiagnosticCount:             len(p.diagnostics),
		Diagnostics:                 snapshotDiagnostics(p.diagnostics),
	}
}

func observeSourceCase(testCase oracleCase) sourceCaseResult {
	fileName := tspath.RootedFilePathFromNormalized("/oracle/input.ts")
	opts := ast.SourceFileParseOptions{
		FileName: fileName,
		PathKey:  tspath.CaseSensitive.PathKey(fileName.AsPath()),
	}
	sourceFile := ParseSourceFile(opts, testCase.Source, core.ScriptKindTS)
	result := sourceCaseResult{
		Name:           testCase.Name,
		Diagnostics:    snapshotDiagnostics(sourceFile.Diagnostics()),
		ErrorNodeCount: countErrorNodes(sourceFile.AsNode()),
	}
	if sourceFile.Statements != nil {
		result.StatementCount = len(sourceFile.Statements.Nodes)
		for _, statement := range sourceFile.Statements.Nodes {
			if statement != nil && statement.Flags&ast.NodeFlagsThisNodeHasError != 0 {
				result.ErrorStatementCount++
			}
		}
	}
	return result
}

func snapshotDiagnostics(diags []*ast.Diagnostic) []oracleDiagnostic {
	result := make([]oracleDiagnostic, 0, len(diags))
	for _, diagnostic := range diags {
		result = append(result, snapshotDiagnostic(diagnostic))
	}
	return result
}

func snapshotDiagnosticPointer(diagnostic *ast.Diagnostic) *oracleDiagnostic {
	if diagnostic == nil {
		return nil
	}
	result := snapshotDiagnostic(diagnostic)
	return &result
}

func snapshotDiagnostic(diagnostic *ast.Diagnostic) oracleDiagnostic {
	return oracleDiagnostic{
		Code:    int(diagnostic.Code()),
		Pos:     diagnostic.Pos(),
		End:     diagnostic.End(),
		Args:    diagnostic.MessageArgs(),
		HasFile: diagnostic.File() != nil,
	}
}

func snapshotNodeReference(node *ast.Node) nodeReference {
	return nodeReference{
		Kind:     int(node.Kind),
		Pos:      node.Pos(),
		End:      node.End(),
		HasError: node.Flags&ast.NodeFlagsThisNodeHasError != 0,
	}
}

func countErrorNodes(node *ast.Node) int {
	if node == nil {
		return 0
	}
	count := 0
	if node.Flags&ast.NodeFlagsThisNodeHasError != 0 {
		count++
	}
	node.ForEachChild(func(child *ast.Node) bool {
		count += countErrorNodes(child)
		return false
	})
	return count
}
