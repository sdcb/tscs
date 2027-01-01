// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/parser/parser.go and internal/ast/ast_generated.go. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: differential oracle for function-declaration parser verification in TypeScriptCS.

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
	ID           string `json:"id"`
	Source       string `json:"source"`
	Target       string `json:"target"`
	ScriptKind   string `json:"scriptKind"`
	IncludeJSDoc bool   `json:"includeJSDoc"`
}

type oracleDiagnostic struct {
	Code int `json:"code"`
	Pos  int `json:"pos"`
	End  int `json:"end"`
}

type oracleNode struct {
	Kind       int          `json:"kind"`
	Pos        int          `json:"pos"`
	End        int          `json:"end"`
	Flags      uint32       `json:"flags"`
	TokenFlags int          `json:"tokenFlags"`
	ParentKind int          `json:"parentKind"`
	Text       *string      `json:"text"`
	Children   []oracleNode `json:"children"`
}

type oracleResponse struct {
	ID            string             `json:"id"`
	Node          *oracleNode        `json:"node"`
	Diagnostics   []oracleDiagnostic `json:"diagnostics"`
	JSDiagnostics []oracleDiagnostic `json:"jsDiagnostics"`
	JSDocs        []oracleNode       `json:"jsdocs"`
}

func main() {
	var requests []oracleRequest
	if err := json.NewDecoder(os.Stdin).Decode(&requests); err != nil {
		fmt.Fprintln(os.Stderr, "decode requests:", err)
		os.Exit(2)
	}

	responses := make([]oracleResponse, 0, len(requests))
	for _, request := range requests {
		response, err := runRequest(request)
		if err != nil {
			fmt.Fprintf(os.Stderr, "request %q: %v\n", request.ID, err)
			os.Exit(2)
		}
		responses = append(responses, response)
	}

	encoder := json.NewEncoder(os.Stdout)
	encoder.SetEscapeHTML(false)
	if err := encoder.Encode(responses); err != nil {
		fmt.Fprintln(os.Stderr, "encode responses:", err)
		os.Exit(2)
	}
}

func runRequest(request oracleRequest) (oracleResponse, error) {
	scriptKind := core.ScriptKindTS
	fileNameText := "/oracle/input.ts"
	switch request.ScriptKind {
	case "", "TS":
	case "JS":
		scriptKind = core.ScriptKindJS
		fileNameText = "/oracle/input.js"
	default:
		return oracleResponse{}, fmt.Errorf("unknown script kind %q", request.ScriptKind)
	}

	fileName := tspath.RootedFilePathFromNormalized(fileNameText)
	options := ast.SourceFileParseOptions{
		FileName: fileName,
		PathKey:  tspath.CaseSensitive.PathKey(fileName.AsPath()),
	}
	sourceFile := parser.ParseSourceFile(options, request.Source, scriptKind)
	target, err := findTarget(sourceFile.AsNode(), request.Target)
	if err != nil {
		return oracleResponse{}, err
	}

	converted := convertNode(target)
	convertedJSDocs := make([]oracleNode, 0)
	if request.IncludeJSDoc {
		for _, jsdoc := range target.JSDoc(sourceFile) {
			convertedJSDocs = append(convertedJSDocs, convertNode(jsdoc))
		}
	}

	return oracleResponse{
		ID:            request.ID,
		Node:          &converted,
		Diagnostics:   convertDiagnostics(sourceFile.Diagnostics()),
		JSDiagnostics: convertDiagnostics(sourceFile.JSDiagnostics()),
		JSDocs:        convertedJSDocs,
	}, nil
}

func convertDiagnostics(diagnostics []*ast.Diagnostic) []oracleDiagnostic {
	converted := make([]oracleDiagnostic, 0, len(diagnostics))
	for _, diagnostic := range diagnostics {
		converted = append(converted, oracleDiagnostic{
			Code: int(diagnostic.Code()),
			Pos:  diagnostic.Pos(),
			End:  diagnostic.End(),
		})
	}
	return converted
}

func findTarget(sourceFile *ast.Node, target string) (*ast.Node, error) {
	switch target {
	case "statement":
		statements := sourceFile.Statements()
		if len(statements) == 0 {
			return nil, fmt.Errorf("source has no statements")
		}
		return statements[0], nil
	case "class-member":
		statements := sourceFile.Statements()
		if len(statements) == 0 || statements[0].Kind != ast.KindClassDeclaration {
			return nil, fmt.Errorf("source does not begin with a class declaration")
		}
		members := statements[0].Members()
		if len(members) == 0 {
			return nil, fmt.Errorf("class has no members")
		}
		return members[0], nil
	default:
		return nil, fmt.Errorf("unknown target %q", target)
	}
}

func convertNode(node *ast.Node) oracleNode {
	parentKind := -1
	if node.Parent != nil {
		parentKind = int(node.Parent.Kind)
	}
	result := oracleNode{
		Kind:       int(node.Kind),
		Pos:        node.Pos(),
		End:        node.End(),
		Flags:      uint32(node.Flags),
		ParentKind: parentKind,
		Children:   []oracleNode{},
	}
	if literal := node.LiteralLikeData(); literal != nil {
		text := literal.Text
		result.Text = &text
		result.TokenFlags = int(literal.TokenFlags)
	} else {
		switch node.Kind {
		case ast.KindIdentifier, ast.KindPrivateIdentifier:
			text := node.Text()
			result.Text = &text
		}
	}

	node.ForEachChild(func(child *ast.Node) bool {
		result.Children = append(result.Children, convertNode(child))
		return false
	})
	return result
}
