// Derived from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Licensed under the Apache License, Version 2.0; modified for TypeScriptCS.
// Apache-2.0 modifications: object/array literal verifier that calls the locked upstream Go
// parser and emits node, list, multiline, modifier, parent, and ordered diagnostic metadata as JSON.
package main

import (
	"encoding/json"
	"fmt"
	"os"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/parser"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
)

type oracleRequest struct {
	Sources []string `json:"sources"`
}

type oracleResponse struct {
	Trees       [][]oracleNode       `json:"trees"`
	Diagnostics [][]oracleDiagnostic `json:"diagnostics"`
}

type oracleDiagnostic struct {
	Code int `json:"code"`
	Pos  int `json:"pos"`
	End  int `json:"end"`
}

type oracleNode struct {
	Kind                 int    `json:"kind"`
	Pos                  int    `json:"pos"`
	End                  int    `json:"end"`
	Flags                int    `json:"flags"`
	TokenFlags           int    `json:"tokenFlags"`
	TemplateFlags        int    `json:"templateFlags"`
	ParentKind           int    `json:"parentKind"`
	RawText              string `json:"rawText"`
	Text                 string `json:"text"`
	MultiLine            bool   `json:"multiLine"`
	HasList              bool   `json:"hasList"`
	ListNil              bool   `json:"listNil"`
	ListPos              int    `json:"listPos"`
	ListEnd              int    `json:"listEnd"`
	ListCount            int    `json:"listCount"`
	ListHasTrailingComma bool   `json:"listHasTrailingComma"`
	ModifierFlags        int    `json:"modifierFlags"`
}

func main() {
	var request oracleRequest
	if err := json.NewDecoder(os.Stdin).Decode(&request); err != nil {
		fatalf("decode request: %v", err)
	}

	fileName := tspath.RootedFilePathFromNormalized("/oracle/input.ts")
	opts := ast.SourceFileParseOptions{
		FileName: fileName,
		PathKey:  tspath.CaseSensitive.PathKey(fileName.AsPath()),
	}

	response := oracleResponse{
		Trees:       make([][]oracleNode, len(request.Sources)),
		Diagnostics: make([][]oracleDiagnostic, len(request.Sources)),
	}
	for index, sourceText := range request.Sources {
		source := parser.ParseSourceFile(opts, sourceText, core.ScriptKindTS)
		nodes := make([]oracleNode, 0, 64)
		walk(source.AsNode(), &nodes)
		response.Trees[index] = nodes
		diagnostics := make([]oracleDiagnostic, 0)
		for _, diagnostic := range source.Diagnostics() {
			diagnostics = append(diagnostics, oracleDiagnostic{
				Code: int(diagnostic.Code()),
				Pos:  diagnostic.Pos(),
				End:  diagnostic.End(),
			})
		}
		response.Diagnostics[index] = diagnostics
	}

	if err := json.NewEncoder(os.Stdout).Encode(response); err != nil {
		fatalf("encode response: %v", err)
	}
}

func walk(node *ast.Node, nodes *[]oracleNode) {
	result := oracleNode{
		Kind:       int(node.Kind),
		Pos:        node.Pos(),
		End:        node.End(),
		Flags:      int(node.Flags),
		ParentKind: -1,
		ListPos:    -1,
		ListEnd:    -1,
		ListCount:  -1,
	}
	if node.Parent != nil {
		result.ParentKind = int(node.Parent.Kind)
	}
	if literal := node.LiteralLikeData(); literal != nil {
		result.Text = literal.Text
		result.TokenFlags = int(literal.TokenFlags)
	}
	if template := node.TemplateLiteralLikeData(); template != nil {
		result.RawText = template.RawText
		result.TemplateFlags = int(template.TemplateFlags)
	}

	switch node.Kind {
	case ast.KindIdentifier, ast.KindPrivateIdentifier, ast.KindMetaProperty, ast.KindJsxNamespacedName,
		ast.KindJSDocText, ast.KindJSDocLink, ast.KindJSDocLinkCode, ast.KindJSDocLinkPlain:
		result.Text = node.Text()
	case ast.KindArrayLiteralExpression:
		data := node.AsArrayLiteralExpression()
		result.MultiLine = data.MultiLine
		fillList(&result, data.Elements)
	case ast.KindObjectLiteralExpression:
		data := node.AsObjectLiteralExpression()
		result.MultiLine = data.MultiLine
		fillList(&result, data.Properties)
	case ast.KindPropertyAssignment:
		result.ModifierFlags = int(node.ModifierFlags())
	case ast.KindShorthandPropertyAssignment:
		result.ModifierFlags = int(node.ModifierFlags())
	}

	*nodes = append(*nodes, result)
	node.ForEachChild(func(child *ast.Node) bool {
		walk(child, nodes)
		return false
	})
}

func fillList(result *oracleNode, list *ast.NodeList) {
	result.HasList = true
	if list == nil {
		result.ListNil = true
		result.ListCount = 0
		return
	}
	result.ListPos = list.Pos()
	result.ListEnd = list.End()
	result.ListNil = list.Nodes == nil
	result.ListCount = len(list.Nodes)
	result.ListHasTrailingComma = list.HasTrailingComma()
}

func fatalf(format string, args ...any) {
	fmt.Fprintf(os.Stderr, "objects-upstream-oracle: "+format+"\n", args...)
	os.Exit(2)
}
