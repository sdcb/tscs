// Derived from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: verification-only Go overlay oracle for Parser.Decorators.cs.

package parser_test

import (
	"encoding/json"
	"os"
	"testing"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/parser"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
)

type oracleCaseInput struct {
	Name       string `json:"name"`
	Source     string `json:"source"`
	ScriptKind string `json:"scriptKind"`
}

type oracleNodeRecord struct {
	Depth         int     `json:"depth"`
	ChildIndex    int     `json:"childIndex"`
	Kind          int     `json:"kind"`
	KindName      string  `json:"kindName"`
	Pos           int     `json:"pos"`
	End           int     `json:"end"`
	Flags         uint32  `json:"flags"`
	Text          *string `json:"text"`
	TokenFlags    *uint32 `json:"tokenFlags"`
	TemplateFlags *uint32 `json:"templateFlags"`
}

type oracleDiagnostic struct {
	Code       int    `json:"code"`
	Pos        int    `json:"pos"`
	End        int    `json:"end"`
	Category   int    `json:"category"`
	Source     string `json:"source"`
	MessageKey string `json:"messageKey"`
	Message    string `json:"message"`
}

type oracleCaseResult struct {
	Name             string               `json:"name"`
	OK               bool                 `json:"ok"`
	Error            string               `json:"error"`
	ScriptKind       int                  `json:"scriptKind"`
	LanguageVariant  int                  `json:"languageVariant"`
	SourceFlags      uint32               `json:"sourceFlags"`
	Nodes            []oracleNodeRecord   `json:"nodes"`
	Diagnostics      []oracleDiagnostic   `json:"diagnostics"`
	JSDiagnostics    []oracleDiagnostic   `json:"jsDiagnostics"`
	JSDocDiagnostics []oracleDiagnostic   `json:"jsdocDiagnostics"`
	IdentifierCount  int                  `json:"identifierCount"`
	NodeCount        int                  `json:"nodeCount"`
	TextCount        int                  `json:"textCount"`
	TreeCount        int                  `json:"treeCount"`
	ParentsValid     bool                 `json:"parentsValid"`
}

func TestTSCSDecoratorsOracle(t *testing.T) {
	inputPath := os.Getenv("TSCS_DECORATORS_ORACLE_INPUT")
	outputPath := os.Getenv("TSCS_DECORATORS_ORACLE_OUTPUT")
	if inputPath == "" || outputPath == "" {
		t.Fatal("TSCS_DECORATORS_ORACLE_INPUT and TSCS_DECORATORS_ORACLE_OUTPUT are required")
	}

	inputBytes, err := os.ReadFile(inputPath)
	if err != nil {
		t.Fatalf("read input: %v", err)
	}
	var inputs []oracleCaseInput
	if err := json.Unmarshal(inputBytes, &inputs); err != nil {
		t.Fatalf("decode input: %v", err)
	}

	results := make([]oracleCaseResult, 0, len(inputs))
	for _, input := range inputs {
		results = append(results, parseDecoratorCase(input))
	}
	outputBytes, err := json.Marshal(results)
	if err != nil {
		t.Fatalf("encode output: %v", err)
	}
	if err := os.WriteFile(outputPath, outputBytes, 0o600); err != nil {
		t.Fatalf("write output: %v", err)
	}
}

func parseDecoratorCase(input oracleCaseInput) (result oracleCaseResult) {
	result = oracleCaseResult{
		Name:             input.Name,
		Nodes:            make([]oracleNodeRecord, 0),
		Diagnostics:      make([]oracleDiagnostic, 0),
		JSDiagnostics:    make([]oracleDiagnostic, 0),
		JSDocDiagnostics: make([]oracleDiagnostic, 0),
	}
	defer func() {
		if recovered := recover(); recovered != nil {
			result.OK = false
			result.Error = recoveredMessage(recovered)
		}
	}()

	scriptKind, virtualFileName := scriptKindForCase(input.ScriptKind)
	rootedFileName := tspath.RootedFilePathFromNormalized(virtualFileName)
	options := ast.SourceFileParseOptions{
		FileName: rootedFileName,
		PathKey:  tspath.CaseSensitive.PathKey(rootedFileName.AsPath()),
	}
	sourceFile := parser.ParseSourceFile(options, input.Source, scriptKind)

	seen := make(map[*ast.Node]bool)
	treeCount, parentsValid := inspectTree(sourceFile.AsNode(), nil, seen)
	nodes := make([]oracleNodeRecord, 0, treeCount)
	collectNode(sourceFile.AsNode(), 0, 0, &nodes)
	result = oracleCaseResult{
		Name:             input.Name,
		OK:               true,
		ScriptKind:       int(sourceFile.ScriptKind),
		LanguageVariant:  int(sourceFile.LanguageVariant),
		SourceFlags:      uint32(sourceFile.Flags),
		Nodes:            nodes,
		Diagnostics:      collectDiagnostics(sourceFile.Diagnostics()),
		JSDiagnostics:    collectDiagnostics(sourceFile.JSDiagnostics()),
		JSDocDiagnostics: collectDiagnostics(sourceFile.JSDocDiagnostics()),
		IdentifierCount:  sourceFile.IdentifierCount,
		NodeCount:        sourceFile.NodeCount,
		TextCount:        sourceFile.TextCount,
		TreeCount:        treeCount,
		ParentsValid:     parentsValid,
	}
	return result
}

func recoveredMessage(recovered any) string {
	return "panic: " + jsonString(recovered)
}

func jsonString(value any) string {
	bytes, err := json.Marshal(value)
	if err != nil {
		return "unprintable panic"
	}
	return string(bytes)
}

func scriptKindForCase(name string) (core.ScriptKind, string) {
	switch name {
	case "JS":
		return core.ScriptKindJS, "/oracle/input.js"
	case "JSX":
		return core.ScriptKindJSX, "/oracle/input.jsx"
	case "TSX":
		return core.ScriptKindTSX, "/oracle/input.tsx"
	default:
		return core.ScriptKindTS, "/oracle/input.ts"
	}
}

func inspectTree(node *ast.Node, expectedParent *ast.Node, seen map[*ast.Node]bool) (int, bool) {
	if node == nil {
		return 0, false
	}
	valid := node.Parent == expectedParent && !seen[node]
	seen[node] = true
	count := 1
	node.ForEachChild(func(child *ast.Node) bool {
		childCount, childValid := inspectTree(child, node, seen)
		count += childCount
		valid = valid && childValid
		return false
	})
	return count, valid
}

func collectNode(node *ast.Node, depth int, childIndex int, nodes *[]oracleNodeRecord) {
	record := oracleNodeRecord{
		Depth:      depth,
		ChildIndex: childIndex,
		Kind:       int(node.Kind),
		KindName:   node.KindString(),
		Pos:        node.Pos(),
		End:        node.End(),
		Flags:      uint32(node.Flags),
	}
	switch node.Kind {
	case ast.KindIdentifier:
		record.Text = stringPointer(node.AsIdentifier().Text)
	case ast.KindPrivateIdentifier:
		record.Text = stringPointer(node.AsPrivateIdentifier().Text)
	case ast.KindStringLiteral:
		literal := node.AsStringLiteral()
		record.Text = stringPointer(literal.Text)
		record.TokenFlags = uint32Pointer(uint32(literal.TokenFlags))
	case ast.KindNumericLiteral:
		literal := node.AsNumericLiteral()
		record.Text = stringPointer(literal.Text)
		record.TokenFlags = uint32Pointer(uint32(literal.TokenFlags))
	case ast.KindBigIntLiteral:
		literal := node.AsBigIntLiteral()
		record.Text = stringPointer(literal.Text)
		record.TokenFlags = uint32Pointer(uint32(literal.TokenFlags))
	case ast.KindRegularExpressionLiteral:
		literal := node.AsRegularExpressionLiteral()
		record.Text = stringPointer(literal.Text)
		record.TokenFlags = uint32Pointer(uint32(literal.TokenFlags))
	case ast.KindNoSubstitutionTemplateLiteral:
		literal := node.AsNoSubstitutionTemplateLiteral()
		record.Text = stringPointer(literal.Text)
		record.TokenFlags = uint32Pointer(uint32(literal.TokenFlags))
		record.TemplateFlags = uint32Pointer(uint32(literal.TemplateFlags))
	}
	*nodes = append(*nodes, record)
	childOrdinal := 0
	node.ForEachChild(func(child *ast.Node) bool {
		collectNode(child, depth+1, childOrdinal, nodes)
		childOrdinal++
		return false
	})
}

func collectDiagnostics(items []*ast.Diagnostic) []oracleDiagnostic {
	result := make([]oracleDiagnostic, 0, len(items))
	for _, item := range items {
		if item == nil {
			continue
		}
		result = append(result, oracleDiagnostic{
			Code:       int(item.Code()),
			Pos:        item.Pos(),
			End:        item.End(),
			Category:   int(item.Category()),
			Source:     item.Source(),
			MessageKey: string(item.MessageKey()),
			Message:    item.String(),
		})
	}
	return result
}

func stringPointer(value string) *string {
	return &value
}

func uint32Pointer(value uint32) *uint32 {
	return &value
}
