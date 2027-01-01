// Apache-2.0 modifications: differential oracle for the TypeScriptCS JSDoc parser slice.
// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7,
// .reference/TypeScript/tsc/internal/parser/jsdoc.go and related AST accessors.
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
	Mode       string `json:"mode"`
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
	Kind          int            `json:"kind"`
	KindName      string         `json:"kindName"`
	Pos           int            `json:"pos"`
	End           int            `json:"end"`
	Flags         uint32         `json:"flags"`
	ModifierFlags uint32         `json:"modifierFlags"`
	Text          *string        `json:"text"`
	IsBracketed   *bool          `json:"isBracketed"`
	IsNameFirst   *bool          `json:"isNameFirst"`
	IsArrayType   *bool          `json:"isArrayType"`
	PhaseModifier *int           `json:"phaseModifier"`
	Lists         []listSnapshot `json:"lists"`
	Children      []nodeSnapshot `json:"children"`
	Parent        int            `json:"parent"`
	ActualParentKind int         `json:"actualParentKind"`
}

type diagnosticSnapshot struct {
	Code int `json:"code"`
	Pos  int `json:"pos"`
	End  int `json:"end"`
}

type jsdocEntrySnapshot struct {
	Target string         `json:"target"`
	Jsdocs []nodeSnapshot `json:"jsdocs"`
}

type wholeFileSnapshot struct {
	Node              nodeSnapshot        `json:"node"`
	ScriptKind        int                 `json:"scriptKind"`
	LanguageVariant   int                 `json:"languageVariant"`
	IsDeclarationFile bool                `json:"isDeclarationFile"`
	NodeCount         int                 `json:"nodeCount"`
	TextCount         int                 `json:"textCount"`
	IdentifierCount   int                 `json:"identifierCount"`
	ReparsedCloneCount int                `json:"reparsedCloneCount"`
	ReparsedClones    []nodeSnapshot      `json:"reparsedClones"`
	JsdocEntries      []jsdocEntrySnapshot `json:"jsdocEntries"`
	ParseDiagnostics  []diagnosticSnapshot `json:"parseDiagnostics"`
	JsdocDiagnostics  []diagnosticSnapshot `json:"jsdocDiagnostics"`
}

type response struct {
	ID                 string               `json:"id"`
	Jsdocs             []nodeSnapshot        `json:"jsdocs"`
	ParseDiagnostics   []diagnosticSnapshot `json:"parseDiagnostics"`
	JsdocDiagnostics   []diagnosticSnapshot `json:"jsdocDiagnostics"`
	WholeFile          *wholeFileSnapshot   `json:"wholeFile"`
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
	fileName := "/oracle/input.js"
	if item.ScriptKind == "TS" {
		scriptKind = core.ScriptKindTS
		fileName = "/oracle/input.ts"
	}
	rooted := tspath.RootedFilePathFromNormalized(fileName)
	opts := ast.SourceFileParseOptions{
		FileName: rooted,
		PathKey:  tspath.CaseSensitive.PathKey(rooted.AsPath()),
	}
	source := parser.ParseSourceFile(opts, item.Source, scriptKind)
	if item.Mode == "wholeFile" {
		wholeFile := captureWholeFile(source)
		return response{ID: item.ID, WholeFile: &wholeFile}
	}
	if len(source.Statements.Nodes) == 0 {
		fatalf("request %q produced no statements", item.ID)
	}
	var target *ast.Node
	for _, statement := range source.Statements.Nodes {
		if statement.Kind == ast.KindVariableStatement {
			target = statement
			break
		}
	}
	if target == nil {
		fatalf("request %q produced no VariableStatement", item.ID)
	}

	jsdocs := target.JSDoc(source)
	result := response{
		ID:               item.ID,
		ParseDiagnostics: captureDiagnostics(source.Diagnostics()),
		JsdocDiagnostics: captureDiagnostics(source.JSDocDiagnostics()),
	}
	if jsdocs != nil {
		result.Jsdocs = make([]nodeSnapshot, 0, len(jsdocs))
		for _, jsdoc := range jsdocs {
			result.Jsdocs = append(result.Jsdocs, captureNode(jsdoc, -1, nil))
		}
	}
	return result
}

func captureWholeFile(source *ast.SourceFile) wholeFileSnapshot {
	result := wholeFileSnapshot{
		Node:               captureNode(source.AsNode(), -1, nil),
		ScriptKind:         int(source.ScriptKind),
		LanguageVariant:    int(source.LanguageVariant),
		IsDeclarationFile:  source.IsDeclarationFile,
		NodeCount:          source.NodeCount,
		TextCount:          source.TextCount,
		IdentifierCount:    source.IdentifierCount,
		ReparsedCloneCount: len(source.ReparsedClones),
		JsdocEntries:       make([]jsdocEntrySnapshot, 0),
		ParseDiagnostics:   captureWholeFileDiagnostics(source.Diagnostics()),
		JsdocDiagnostics:   captureWholeFileDiagnostics(source.JSDocDiagnostics()),
	}
	if source.ReparsedClones != nil {
		result.ReparsedClones = make([]nodeSnapshot, 0, len(source.ReparsedClones))
		for _, clone := range source.ReparsedClones {
			result.ReparsedClones = append(result.ReparsedClones, captureNode(clone, -1, nil))
		}
	}
	collectJSDocEntries(source, source.AsNode(), "root", &result)
	return result
}

func collectJSDocEntries(source *ast.SourceFile, node *ast.Node, path string, result *wholeFileSnapshot) {
	if node.Flags&ast.NodeFlagsHasJSDoc != 0 {
		if jsdocs := node.JSDoc(source); jsdocs != nil {
			result.JsdocEntries = append(result.JsdocEntries, captureJSDocEntry(path, jsdocs))
		}
	}
	childIndex := 0
	node.ForEachChild(func(child *ast.Node) bool {
		childPath := fmt.Sprintf("%d", childIndex)
		if path != "root" {
			childPath = path + "." + childPath
		}
		collectJSDocEntries(source, child, childPath, result)
		childIndex++
		return false
	})
}

func captureWholeFileDiagnostics(diagnostics []*ast.Diagnostic) []diagnosticSnapshot {
	if len(diagnostics) == 0 {
		return nil
	}
	return captureDiagnostics(diagnostics)
}

func captureJSDocEntry(target string, jsdocs []*ast.Node) jsdocEntrySnapshot {
	result := jsdocEntrySnapshot{
		Target: target,
		Jsdocs: make([]nodeSnapshot, 0, len(jsdocs)),
	}
	for _, jsdoc := range jsdocs {
		result.Jsdocs = append(result.Jsdocs, captureNode(jsdoc, -1, nil))
	}
	return result
}

func captureDiagnostics(diagnostics []*ast.Diagnostic) []diagnosticSnapshot {
	if diagnostics == nil {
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

func captureNode(node *ast.Node, parent int, indexes *map[*ast.Node]int) nodeSnapshot {
	if indexes == nil {
		indexes = &map[*ast.Node]int{}
	}
	index := len(*indexes)
	(*indexes)[node] = index
	result := nodeSnapshot{
		Kind:          int(node.Kind),
		KindName:      strings.TrimPrefix(node.Kind.String(), "Kind"),
		Pos:           node.Pos(),
		End:           node.End(),
		Flags:         uint32(node.Flags),
		ModifierFlags: uint32(node.ModifierFlags()),
		Lists:         make([]listSnapshot, 0),
		Children:      make([]nodeSnapshot, 0),
		Parent:        parent,
	}
	if node.Parent != nil {
		result.ActualParentKind = int(node.Parent.Kind)
	} else {
		result.ActualParentKind = -1
	}
	result.Text = captureText(node)
	captureSpecific(node, &result)
	captureLists(node, &result)
	node.ForEachChild(func(child *ast.Node) bool {
		result.Children = append(result.Children, captureNode(child, index, indexes))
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

func captureSpecific(node *ast.Node, result *nodeSnapshot) {
	switch node.Kind {
	case ast.KindJSDocParameterTag, ast.KindJSDocPropertyTag:
		data := node.AsJSDocParameterOrPropertyTag()
		isBracketed := data.IsBracketed
		isNameFirst := data.IsNameFirst
		result.IsBracketed = &isBracketed
		result.IsNameFirst = &isNameFirst
	case ast.KindJSDocTypeLiteral:
		isArrayType := node.AsJSDocTypeLiteral().IsArrayType
		result.IsArrayType = &isArrayType
	case ast.KindImportClause:
		phaseModifier := int(node.AsImportClause().PhaseModifier)
		result.PhaseModifier = &phaseModifier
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

func fatalf(format string, args ...any) {
	fmt.Fprintf(os.Stderr, "jsdoc-oracle: "+format+"\n", args...)
	os.Exit(2)
}
