// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/parser/jsdoc.go and parser/parser.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: differential oracle for bounded JSDoc source views,
// absolute UTF-8 offsets, lazy/eager JSDoc caches, and parser diagnostics.
package main

import (
	"encoding/json"
	"fmt"
	"os"
	"strings"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/parser"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
)

type request struct {
	ID         string `json:"id"`
	Source     string `json:"source"`
	ScriptKind string `json:"scriptKind"`
}

type listSnapshot struct {
	Name      string `json:"name"`
	Pos       int    `json:"pos"`
	End       int    `json:"end"`
	Count     int    `json:"count"`
	NodesNull bool   `json:"nodesNull"`
}

type nodeSnapshot struct {
	Kind     int            `json:"kind"`
	KindName string         `json:"kindName"`
	Pos      int            `json:"pos"`
	End      int            `json:"end"`
	Flags    uint32         `json:"flags"`
	Text     *string        `json:"text"`
	Lists    []listSnapshot `json:"lists"`
	Children []nodeSnapshot `json:"children"`
	Jsdocs   []nodeSnapshot `json:"jsdocs"`
}

type diagnosticSnapshot struct {
	Code int `json:"code"`
	Pos  int `json:"pos"`
	End  int `json:"end"`
}

type response struct {
	ID               string               `json:"id"`
	Root             nodeSnapshot         `json:"root"`
	ParseDiagnostics []diagnosticSnapshot `json:"parseDiagnostics"`
	JsdocDiagnostics []diagnosticSnapshot `json:"jsdocDiagnostics"`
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
	scriptKind := core.ScriptKindJS
	extension := ".js"
	if item.ScriptKind == "TS" {
		scriptKind = core.ScriptKindTS
		extension = ".ts"
	}
	fileName := "/docperf/" + item.ID + extension
	rooted := tspath.RootedFilePathFromNormalized(fileName)
	opts := ast.SourceFileParseOptions{
		FileName: rooted,
		PathKey:  tspath.CaseSensitive.PathKey(rooted.AsPath()),
	}
	source := parser.ParseSourceFile(opts, item.Source, scriptKind)
	return response{
		ID:               item.ID,
		Root:             captureNode(source, source.AsNode()),
		ParseDiagnostics: captureDiagnostics(source.Diagnostics()),
		JsdocDiagnostics: captureDiagnostics(source.JSDocDiagnostics()),
	}
}

func captureNode(source *ast.SourceFile, node *ast.Node) nodeSnapshot {
	result := nodeSnapshot{
		Kind:     int(node.Kind),
		KindName: strings.TrimPrefix(node.Kind.String(), "Kind"),
		Pos:      node.Pos(),
		End:      node.End(),
		Flags:    uint32(node.Flags),
		Text:     captureText(node),
		Lists:    make([]listSnapshot, 0),
		Children: make([]nodeSnapshot, 0),
	}
	if source != nil && node.Flags&ast.NodeFlagsHasJSDoc != 0 {
		if docs := node.JSDoc(source); docs != nil {
			result.Jsdocs = make([]nodeSnapshot, 0, len(docs))
			for _, doc := range docs {
				result.Jsdocs = append(result.Jsdocs, captureNode(nil, doc))
			}
		}
	}
	captureLists(node, &result)
	node.ForEachChild(func(child *ast.Node) bool {
		result.Children = append(result.Children, captureNode(source, child))
		return false
	})
	return result
}

func captureText(node *ast.Node) *string {
	if literal := node.LiteralLikeData(); literal != nil {
		text := literal.Text
		return &text
	}
	switch node.Kind {
	case ast.KindIdentifier:
		text := node.AsIdentifier().Text
		return &text
	case ast.KindPrivateIdentifier:
		text := node.AsPrivateIdentifier().Text
		return &text
	case ast.KindJSDocText, ast.KindJSDocLink, ast.KindJSDocLinkPlain, ast.KindJSDocLinkCode:
		text := node.Text()
		return &text
	default:
		return nil
	}
}

func captureLists(node *ast.Node, result *nodeSnapshot) {
	if node.Kind == ast.KindJSDoc || node.Kind >= ast.KindFirstJSDocTagNode && node.Kind <= ast.KindLastJSDocTagNode {
		appendList(result, "comment", node.CommentList())
	}
	switch node.Kind {
	case ast.KindSourceFile:
		appendList(result, "statements", node.AsSourceFile().Statements)
	case ast.KindVariableDeclarationList:
		appendList(result, "declarations", node.AsVariableDeclarationList().Declarations)
	case ast.KindJSDoc:
		appendList(result, "tags", node.AsJSDoc().Tags)
	case ast.KindJSDocTemplateTag:
		appendList(result, "typeParameters", node.AsJSDocTemplateTag().TypeParameters)
	case ast.KindJSDocSignature:
		data := node.AsJSDocSignature()
		appendList(result, "typeParameters", data.TypeParameters)
		appendList(result, "parameters", data.Parameters)
	case ast.KindTypeReference:
		appendList(result, "typeArguments", node.AsTypeReferenceNode().TypeArguments)
	case ast.KindTypeLiteral:
		appendList(result, "members", node.AsTypeLiteralNode().Members)
	case ast.KindFunctionType:
		data := node.AsFunctionTypeNode()
		appendList(result, "typeParameters", data.TypeParameters)
		appendList(result, "parameters", data.Parameters)
	case ast.KindConstructorType:
		data := node.AsConstructorTypeNode()
		appendList(result, "typeParameters", data.TypeParameters)
		appendList(result, "parameters", data.Parameters)
	case ast.KindUnionType:
		appendList(result, "types", node.AsUnionTypeNode().Types)
	case ast.KindIntersectionType:
		appendList(result, "types", node.AsIntersectionTypeNode().Types)
	case ast.KindTupleType:
		appendList(result, "elements", node.AsTupleTypeNode().Elements)
	case ast.KindNamedImports:
		appendList(result, "elements", node.AsNamedImports().Elements)
	case ast.KindNamedExports:
		appendList(result, "elements", node.AsNamedExports().Elements)
	}
}

func appendList(result *nodeSnapshot, name string, list *ast.NodeList) {
	if list == nil {
		return
	}
	result.Lists = append(result.Lists, listSnapshot{
		Name:      name,
		Pos:       list.Pos(),
		End:       list.End(),
		Count:     len(list.Nodes),
		NodesNull: list.Nodes == nil,
	})
}

func captureDiagnostics(diagnostics []*ast.Diagnostic) []diagnosticSnapshot {
	if len(diagnostics) == 0 {
		return nil
	}
	result := make([]diagnosticSnapshot, 0, len(diagnostics))
	for _, diagnostic := range diagnostics {
		result = append(result, diagnosticSnapshot{
			Code: int(diagnostic.Code()),
			Pos:  diagnostic.Pos(),
			End:  diagnostic.End(),
		})
	}
	return result
}

func fatalf(format string, args ...any) {
	fmt.Fprintf(os.Stderr, "docperf-oracle: "+format+"\n", args...)
	os.Exit(2)
}
