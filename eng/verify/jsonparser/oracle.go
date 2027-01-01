// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: JSON source-file differential oracle over the real Go parser.

package main

import (
	"encoding/json"
	"fmt"
	"os"
	"strings"
	"unicode/utf8"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/parser"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
)

type oracleRequest struct {
	ID       string `json:"id"`
	Source   string `json:"source"`
	FileName string `json:"fileName"`
}

type oracleNode struct {
	Kind       int     `json:"kind"`
	KindName   string  `json:"kindName"`
	Pos        int     `json:"pos"`
	End        int     `json:"end"`
	Flags      uint32  `json:"flags"`
	TokenFlags int     `json:"tokenFlags"`
	Text       *string `json:"text"`
	Depth      int     `json:"depth"`
}

type oracleDiagnostic struct {
	Code       int                `json:"code"`
	Pos        int                `json:"pos"`
	End        int                `json:"end"`
	MessageKey string             `json:"messageKey"`
	Related    []oracleDiagnostic `json:"related"`
}

type oracleResponse struct {
	ID                          string             `json:"id"`
	Kind                        int                `json:"kind"`
	KindName                    string             `json:"kindName"`
	Pos                         int                `json:"pos"`
	End                         int                `json:"end"`
	Flags                       uint32             `json:"flags"`
	NodeCount                   int                `json:"nodeCount"`
	TextCount                   int                `json:"textCount"`
	IdentifierCount             int                `json:"identifierCount"`
	IsDeclarationFile           bool               `json:"isDeclarationFile"`
	ScriptKind                  int                `json:"scriptKind"`
	LanguageVariant             int                `json:"languageVariant"`
	StatementsPos               int                `json:"statementsPos"`
	StatementsEnd               int                `json:"statementsEnd"`
	StatementCount              int                `json:"statementCount"`
	ExternalModuleIndicatorKind int                `json:"externalModuleIndicatorKind"`
	CommonJSModuleIndicatorKind int                `json:"commonJSModuleIndicatorKind"`
	Nodes                       []oracleNode       `json:"nodes"`
	Diagnostics                 []oracleDiagnostic `json:"diagnostics"`
}

func main() {
	var requests []oracleRequest
	if err := json.NewDecoder(os.Stdin).Decode(&requests); err != nil {
		fatalf("decode requests: %v", err)
	}

	responses := make([]oracleResponse, 0, len(requests))
	for _, request := range requests {
		if !utf8.ValidString(request.Source) {
			fatalf("request %q contains invalid UTF-8", request.ID)
		}
		responses = append(responses, runRequest(request))
	}

	encoder := json.NewEncoder(os.Stdout)
	encoder.SetEscapeHTML(false)
	if err := encoder.Encode(responses); err != nil {
		fatalf("encode responses: %v", err)
	}
}

func runRequest(request oracleRequest) oracleResponse {
	fileName := tspath.RootedFilePathFromNormalized(request.FileName)
	parseOptions := ast.SourceFileParseOptions{
		FileName: fileName,
		PathKey:  tspath.CaseSensitive.PathKey(fileName.AsPath()),
	}
	sourceFile := parser.ParseSourceFile(parseOptions, request.Source, core.ScriptKindJSON)
	result := oracleResponse{
		ID:                          request.ID,
		Kind:                        int(sourceFile.Kind),
		KindName:                    strings.TrimPrefix(sourceFile.Kind.String(), "Kind"),
		Pos:                         sourceFile.Pos(),
		End:                         sourceFile.End(),
		Flags:                       uint32(sourceFile.Flags),
		NodeCount:                   sourceFile.NodeCount,
		TextCount:                   sourceFile.TextCount,
		IdentifierCount:             sourceFile.IdentifierCount,
		IsDeclarationFile:           sourceFile.IsDeclarationFile,
		ScriptKind:                  int(sourceFile.ScriptKind),
		LanguageVariant:             int(sourceFile.LanguageVariant),
		StatementsPos:               -1,
		StatementsEnd:               -1,
		ExternalModuleIndicatorKind: -1,
		CommonJSModuleIndicatorKind: -1,
		Nodes:                       []oracleNode{},
		Diagnostics:                 []oracleDiagnostic{},
	}
	if sourceFile.Statements != nil {
		result.StatementsPos = sourceFile.Statements.Pos()
		result.StatementsEnd = sourceFile.Statements.End()
		result.StatementCount = len(sourceFile.Statements.Nodes)
	}
	if sourceFile.ExternalModuleIndicator != nil {
		result.ExternalModuleIndicatorKind = int(sourceFile.ExternalModuleIndicator.Kind)
	}
	if sourceFile.CommonJSModuleIndicator != nil {
		result.CommonJSModuleIndicatorKind = int(sourceFile.CommonJSModuleIndicator.Kind)
	}
	walk(sourceFile.AsNode(), 0, &result.Nodes)
	for _, diagnostic := range sourceFile.Diagnostics() {
		result.Diagnostics = append(result.Diagnostics, convertDiagnostic(diagnostic))
	}
	return result
}

func walk(node *ast.Node, depth int, nodes *[]oracleNode) {
	result := oracleNode{
		Kind:     int(node.Kind),
		KindName: strings.TrimPrefix(node.Kind.String(), "Kind"),
		Pos:      node.Pos(),
		End:      node.End(),
		Flags:    uint32(node.Flags),
		Depth:    depth,
	}
	if literal := node.LiteralLikeData(); literal != nil {
		result.TokenFlags = int(literal.TokenFlags)
		text := literal.Text
		result.Text = &text
	} else if text, ok := nodeText(node); ok {
		result.Text = &text
	}
	*nodes = append(*nodes, result)
	node.ForEachChild(func(child *ast.Node) bool {
		walk(child, depth+1, nodes)
		return false
	})
}

func nodeText(node *ast.Node) (string, bool) {
	switch node.Kind {
	case ast.KindIdentifier, ast.KindPrivateIdentifier, ast.KindMetaProperty, ast.KindJsxNamespacedName:
		return node.Text(), true
	default:
		return "", false
	}
}

func convertDiagnostic(diagnostic *ast.Diagnostic) oracleDiagnostic {
	result := oracleDiagnostic{
		Code:       int(diagnostic.Code()),
		Pos:        diagnostic.Pos(),
		End:        diagnostic.End(),
		MessageKey: string(diagnostic.MessageKey()),
		Related:    []oracleDiagnostic{},
	}
	for _, related := range diagnostic.RelatedInformation() {
		result.Related = append(result.Related, convertDiagnostic(related))
	}
	return result
}

func fatalf(format string, args ...any) {
	fmt.Fprintf(os.Stderr, "jsonparser-oracle: "+format+"\n", args...)
	os.Exit(2)
}
