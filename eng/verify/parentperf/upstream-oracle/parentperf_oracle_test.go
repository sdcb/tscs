// Derived from microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Licensed under the Apache License, Version 2.0; modified for TypeScriptCS.
// Apache-2.0 modifications: read-only overlay oracle comparing parent links from
// .reference/TypeScript/tsc/internal/parser/parser.go.

package parser

import (
	"encoding/json"
	"os"
	"testing"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
)

type parentPerfInput struct {
	Name       string `json:"name"`
	Text       string `json:"text"`
	ScriptKind int    `json:"scriptKind"`
	FileName   string `json:"fileName"`
	Force      bool   `json:"force"`
	JSX        bool   `json:"jsx"`
}

type parentPerfNode struct {
	Kind        int  `json:"kind"`
	Pos         int  `json:"pos"`
	End         int  `json:"end"`
	Parent      int  `json:"parent"`
	LinkCorrect bool `json:"linkCorrect"`
}

type parentPerfFixture struct {
	Name  string           `json:"name"`
	Nodes []parentPerfNode `json:"nodes"`
}

func TestParentPerfOracle(t *testing.T) {
	inputPath := os.Getenv("TSCS_PARENTPERF_INPUT")
	outputPath := os.Getenv("TSCS_PARENTPERF_OUT")
	if inputPath == "" || outputPath == "" {
		t.Fatal("TSCS_PARENTPERF_INPUT and TSCS_PARENTPERF_OUT are required")
	}

	inputBytes, err := os.ReadFile(inputPath)
	if err != nil {
		t.Fatalf("read oracle input: %v", err)
	}
	var inputs []parentPerfInput
	if err := json.Unmarshal(inputBytes, &inputs); err != nil {
		t.Fatalf("decode oracle input: %v", err)
	}

	outputs := make([]parentPerfFixture, 0, len(inputs))
	for _, input := range inputs {
		fileName := tspath.RootedFilePathFromNormalized(input.FileName)
		opts := ast.SourceFileParseOptions{
			FileName: fileName,
			PathKey:  tspath.CaseSensitive.PathKey(fileName.AsPath()),
			ExternalModuleIndicatorOptions: ast.ExternalModuleIndicatorOptions{
				Force: input.Force,
				JSX:   input.JSX,
			},
		}
		source := ParseSourceFile(opts, input.Text, core.ScriptKind(input.ScriptKind))
		outputs = append(outputs, buildParentPerfFixture(input.Name, source))
	}

	encoded, err := json.Marshal(outputs)
	if err != nil {
		t.Fatalf("encode oracle output: %v", err)
	}
	if err := os.WriteFile(outputPath, encoded, 0o600); err != nil {
		t.Fatalf("write oracle output: %v", err)
	}
}

func buildParentPerfFixture(name string, source *ast.SourceFile) parentPerfFixture {
	indexes := make(map[*ast.Node]int)
	nodes := make([]parentPerfNode, 0, 32)
	var visit func(node *ast.Node, expectedParent *ast.Node)
	visit = func(node *ast.Node, expectedParent *ast.Node) {
		index := len(nodes)
		indexes[node] = index
		parentIndex := -1
		if node.Parent != nil {
			if parent, ok := indexes[node.Parent]; ok {
				parentIndex = parent
			}
		}
		nodes = append(nodes, parentPerfNode{
			Kind:        int(node.Kind),
			Pos:         node.Pos(),
			End:         node.End(),
			Parent:      parentIndex,
			LinkCorrect: node.Parent == expectedParent,
		})
		node.ForEachChild(func(child *ast.Node) bool {
			visit(child, node)
			return false
		})
	}
	visit(source.AsNode(), nil)
	return parentPerfFixture{Name: name, Nodes: nodes}
}
