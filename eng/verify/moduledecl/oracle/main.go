// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/parser/parser.go and internal/ast/ast_generated.go. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: differential oracle for enum and module declaration ASTs, ordered
// production diagnostics, UTF-8 byte ranges, and recovery in TypeScriptCS.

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
	Name       string `json:"name"`
	Source     string `json:"source"`
	ScriptKind string `json:"scriptKind"`
}

type oracleDiagnostic struct {
	Code int `json:"code"`
	Pos  int `json:"pos"`
	End  int `json:"end"`
}

type listSnapshot struct {
	Pos       int  `json:"pos"`
	End       int  `json:"end"`
	Count     int  `json:"count"`
	NodesNull bool `json:"nodesNull"`
}

type modifierListSnapshot struct {
	Pos           int  `json:"pos"`
	End           int  `json:"end"`
	Count         int  `json:"count"`
	NodesNull     bool `json:"nodesNull"`
	ModifierFlags int  `json:"modifierFlags"`
}

type oracleNode struct {
	Kind       int                   `json:"kind"`
	Pos        int                   `json:"pos"`
	End        int                   `json:"end"`
	Flags      uint32                `json:"flags"`
	Text       *string               `json:"text"`
	TokenFlags int                   `json:"tokenFlags"`
	Keyword    int                   `json:"keyword"`
	Modifiers  *modifierListSnapshot `json:"modifiers"`
	Members    *listSnapshot         `json:"members"`
	Statements *listSnapshot         `json:"statements"`
	Children   []oracleNode          `json:"children"`
}

type oracleResponse struct {
	Name           string             `json:"name"`
	Statement      *oracleNode        `json:"statement"`
	StatementCount int                `json:"statementCount"`
	Diagnostics    []oracleDiagnostic `json:"diagnostics"`
	JSDiagnostics  []oracleDiagnostic `json:"jsDiagnostics"`
}

func main() {
	var requests []oracleRequest
	if err := json.NewDecoder(os.Stdin).Decode(&requests); err != nil {
		fmt.Fprintln(os.Stderr, "decode requests:", err)
		os.Exit(2)
	}

	responses := make([]oracleResponse, 0, len(requests))
	for _, request := range requests {
		responses = append(responses, run(request))
	}

	encoder := json.NewEncoder(os.Stdout)
	encoder.SetEscapeHTML(false)
	if err := encoder.Encode(responses); err != nil {
		fmt.Fprintln(os.Stderr, "encode responses:", err)
		os.Exit(2)
	}
}

func run(request oracleRequest) oracleResponse {
	scriptKind := core.ScriptKindTS
	fileName := "/oracle/input.ts"
	if request.ScriptKind == "JS" {
		scriptKind = core.ScriptKindJS
		fileName = "/oracle/input.js"
	}
	rootedFileName := tspath.RootedFilePathFromNormalized(fileName)
	options := ast.SourceFileParseOptions{
		FileName: rootedFileName,
		PathKey:  tspath.CaseSensitive.PathKey(rootedFileName.AsPath()),
	}
	sourceFile := parser.ParseSourceFile(options, request.Source, scriptKind)
	result := oracleResponse{
		Name:           request.Name,
		StatementCount: len(sourceFile.Statements.Nodes),
		Diagnostics:    make([]oracleDiagnostic, 0),
		JSDiagnostics:  make([]oracleDiagnostic, 0),
	}
	result.Diagnostics = appendDiagnostics(result.Diagnostics, sourceFile.Diagnostics())
	result.JSDiagnostics = appendDiagnostics(result.JSDiagnostics, sourceFile.JSDiagnostics())
	if len(sourceFile.Statements.Nodes) != 0 {
		captured := capture(sourceFile.Statements.Nodes[0])
		result.Statement = &captured
	}
	return result
}

func appendDiagnostics(result []oracleDiagnostic, diagnostics []*ast.Diagnostic) []oracleDiagnostic {
	for _, diagnostic := range diagnostics {
		result = append(result, oracleDiagnostic{
			Code: int(diagnostic.Code()),
			Pos:  diagnostic.Pos(),
			End:  diagnostic.End(),
		})
	}
	return result
}

func capture(node *ast.Node) oracleNode {
	result := oracleNode{
		Kind:     int(node.Kind),
		Pos:      node.Pos(),
		End:      node.End(),
		Flags:    uint32(node.Flags),
		Children: make([]oracleNode, 0, 4),
	}
	if literal := node.LiteralLikeData(); literal != nil {
		text := literal.Text
		result.Text = &text
		result.TokenFlags = int(literal.TokenFlags)
	}
	if node.Kind == ast.KindIdentifier {
		text := node.Text()
		result.Text = &text
	}
	if modifiers := node.Modifiers(); modifiers != nil {
		result.Modifiers = &modifierListSnapshot{
			Pos:           modifiers.Pos(),
			End:           modifiers.End(),
			Count:         len(modifiers.Nodes),
			NodesNull:     modifiers.Nodes == nil,
			ModifierFlags: int(modifiers.ModifierFlags),
		}
	}
	switch node.Kind {
	case ast.KindEnumDeclaration:
		result.Members = captureList(node.AsEnumDeclaration().Members)
	case ast.KindModuleDeclaration:
		result.Keyword = int(node.AsModuleDeclaration().Keyword)
	case ast.KindModuleBlock:
		result.Statements = captureList(node.AsModuleBlock().Statements)
	}
	node.ForEachChild(func(child *ast.Node) bool {
		result.Children = append(result.Children, capture(child))
		return false
	})
	return result
}

func captureList(list *ast.NodeList) *listSnapshot {
	if list == nil {
		return nil
	}
	return &listSnapshot{
		Pos:       list.Pos(),
		End:       list.End(),
		Count:     len(list.Nodes),
		NodesNull: list.Nodes == nil,
	}
}
