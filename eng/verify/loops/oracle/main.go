// Derived from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Licensed under the Apache License, Version 2.0; modified for TypeScriptCS loop-slice verification.
// Apache-2.0 modifications: serializes loop statements parsed by the locked Go parser as JSON.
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

type request struct {
	Name       string `json:"name"`
	Source     string `json:"source"`
	ScriptKind string `json:"scriptKind"`
}

type listSnapshot struct {
	Pos       int  `json:"pos"`
	End       int  `json:"end"`
	Count     int  `json:"count"`
	NodesNull bool `json:"nodesNull"`
}

type snapshot struct {
	Kind       int           `json:"kind"`
	Pos        int           `json:"pos"`
	End        int           `json:"end"`
	Flags      int           `json:"flags"`
	Text       *string       `json:"text"`
	TokenFlags int           `json:"tokenFlags"`
	ListLoc    *listSnapshot `json:"listLoc"`
	Children   []*snapshot   `json:"children"`
	JsDocs     []*snapshot   `json:"jsDocs"`
}

type response struct {
	Statements       []*snapshot         `json:"statements"`
	EofPos           int                 `json:"eofPos"`
	EofEnd           int                 `json:"eofEnd"`
	Diagnostics      []diagnosticSnapshot `json:"diagnostics"`
	JSDocDiagnostics []diagnosticSnapshot `json:"jsDocDiagnostics"`
}

type diagnosticSnapshot struct {
	Code    int    `json:"code"`
	Pos     int    `json:"pos"`
	End     int    `json:"end"`
	Message string `json:"message"`
}

func main() {
	var requests []request
	if err := json.NewDecoder(os.Stdin).Decode(&requests); err != nil {
		fatalf("decode requests: %v", err)
	}

	responses := make([]response, 0, len(requests))
	for _, item := range requests {
		responses = append(responses, run(item))
	}

	encoded, err := json.Marshal(responses)
	if err != nil {
		fatalf("encode responses: %v", err)
	}
	if _, err := os.Stdout.Write(append(encoded, '\n')); err != nil {
		fatalf("write responses: %v", err)
	}
}

func run(item request) response {
	scriptKind := core.ScriptKindTS
	fileName := "/oracle/input.ts"
	if item.ScriptKind == "JS" {
		scriptKind = core.ScriptKindJS
		fileName = "/oracle/input.js"
	}
	rooted := tspath.RootedFilePathFromNormalized(fileName)
	opts := ast.SourceFileParseOptions{
		FileName: rooted,
		PathKey:  tspath.CaseSensitive.PathKey(rooted.AsPath()),
	}
	source := parser.ParseSourceFile(opts, item.Source, scriptKind)
	statements := make([]*snapshot, 0, len(source.Statements.Nodes))
	for _, statement := range source.Statements.Nodes {
		statements = append(statements, captureWithJSDoc(statement, source))
	}
	diagnostics := make([]diagnosticSnapshot, 0)
	for _, diagnostic := range source.Diagnostics() {
		diagnostics = append(diagnostics, diagnosticSnapshot{
			Code:    int(diagnostic.Code()),
			Pos:     diagnostic.Pos(),
			End:     diagnostic.End(),
			Message: diagnostic.String(),
		})
	}
	jsdocDiagnostics := make([]diagnosticSnapshot, 0)
	for _, diagnostic := range source.JSDocDiagnostics() {
		jsdocDiagnostics = append(jsdocDiagnostics, diagnosticSnapshot{
			Code:    int(diagnostic.Code()),
			Pos:     diagnostic.Pos(),
			End:     diagnostic.End(),
			Message: diagnostic.String(),
		})
	}
	return response{
		Statements:       statements,
		EofPos:           source.EndOfFileToken.Pos(),
		EofEnd:           source.EndOfFileToken.End(),
		Diagnostics:      diagnostics,
		JSDocDiagnostics: jsdocDiagnostics,
	}
}

func captureWithJSDoc(node *ast.Node, source *ast.SourceFile) *snapshot {
	result := capture(node)
	if jsdocs := node.EagerJSDoc(source); jsdocs != nil {
		result.JsDocs = make([]*snapshot, 0, len(jsdocs))
		for _, doc := range jsdocs {
			result.JsDocs = append(result.JsDocs, capture(doc))
		}
	}
	return result
}

func capture(node *ast.Node) *snapshot {
	result := &snapshot{
		Kind:     int(node.Kind),
		Pos:      node.Pos(),
		End:      node.End(),
		Flags:    int(node.Flags),
		Children: make([]*snapshot, 0, 4),
	}
	if literal := node.LiteralLikeData(); literal != nil {
		text := literal.Text
		result.Text = &text
		result.TokenFlags = int(literal.TokenFlags)
	}
	switch node.Kind {
	case ast.KindIdentifier, ast.KindPrivateIdentifier,
		ast.KindJSDocText, ast.KindJSDocLink, ast.KindJSDocLinkCode, ast.KindJSDocLinkPlain:
		text := node.Text()
		result.Text = &text
	case ast.KindVariableDeclarationList:
		result.ListLoc = captureList(node.AsVariableDeclarationList().Declarations)
	case ast.KindBlock:
		result.ListLoc = captureList(node.AsBlock().Statements)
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

func fatalf(format string, args ...any) {
	fmt.Fprintf(os.Stderr, "loops-oracle: "+format+"\n", args...)
	os.Exit(2)
}
