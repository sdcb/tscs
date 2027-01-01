// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: original differential oracle for CommonJS module-indicator
// metadata and collected literal import nodes from the locked Go parser.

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

type oracleRequest struct {
	ID         string `json:"id"`
	FileName   string `json:"fileName"`
	ScriptKind string `json:"scriptKind"`
	Source     string `json:"source"`
	Force      bool   `json:"force"`
}

type nodeSnapshot struct {
	Kind     int     `json:"kind"`
	KindName string  `json:"kindName"`
	Pos      int     `json:"pos"`
	End      int     `json:"end"`
	Flags    uint32  `json:"flags"`
	Text     *string `json:"text"`
}

type diagnosticSnapshot struct {
	Code int `json:"code"`
	Pos  int `json:"pos"`
	End  int `json:"end"`
}

type oracleResponse struct {
	ID                          string               `json:"id"`
	CommonJSModuleIndicator     *nodeSnapshot        `json:"commonJSModuleIndicator"`
	ExternalModuleIndicator     *nodeSnapshot        `json:"externalModuleIndicator"`
	Imports                     []nodeSnapshot       `json:"imports"`
	Flags                       uint32               `json:"flags"`
	ScriptKind                  int                  `json:"scriptKind"`
	UsesUriStyleNodeCoreModules int               `json:"usesUriStyleNodeCoreModules"`
	Diagnostics                 []diagnosticSnapshot `json:"diagnostics"`
	JSDiagnostics               []diagnosticSnapshot `json:"jsDiagnostics"`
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
	kind, err := scriptKind(request.ScriptKind)
	if err != nil {
		return oracleResponse{}, err
	}
	fileName := tspath.RootedFilePathFromNormalized(request.FileName)
	parseOptions := ast.SourceFileParseOptions{
		FileName: fileName,
		PathKey:  tspath.CaseSensitive.PathKey(fileName.AsPath()),
	}
	parseOptions.ExternalModuleIndicatorOptions.Force = request.Force
	sourceFile := parser.ParseSourceFile(parseOptions, request.Source, kind)

	result := oracleResponse{
		ID:                          request.ID,
		Flags:                       uint32(sourceFile.Flags),
		ScriptKind:                  int(kind),
		UsesUriStyleNodeCoreModules: int(sourceFile.UsesUriStyleNodeCoreModules),
	}
	if sourceFile.CommonJSModuleIndicator != nil {
		converted := convertNode(sourceFile.CommonJSModuleIndicator)
		result.CommonJSModuleIndicator = &converted
	}
	if sourceFile.ExternalModuleIndicator != nil {
		converted := convertNode(sourceFile.ExternalModuleIndicator)
		result.ExternalModuleIndicator = &converted
	}
	if imports := sourceFile.Imports(); imports != nil {
		converted := make([]nodeSnapshot, 0, len(imports))
		for _, node := range imports {
			converted = append(converted, convertNode(node))
		}
		result.Imports = converted
	}
	diagnostics := sourceFile.Diagnostics()
	convertedDiagnostics := make([]diagnosticSnapshot, 0, len(diagnostics))
	for _, diagnostic := range diagnostics {
		convertedDiagnostics = append(convertedDiagnostics, diagnosticSnapshot{
			Code: int(diagnostic.Code()),
			Pos:  diagnostic.Pos(),
			End:  diagnostic.End(),
		})
	}
	result.Diagnostics = convertedDiagnostics
	jsDiagnostics := sourceFile.JSDiagnostics()
	convertedJSDiagnostics := make([]diagnosticSnapshot, 0, len(jsDiagnostics))
	for _, diagnostic := range jsDiagnostics {
		convertedJSDiagnostics = append(convertedJSDiagnostics, diagnosticSnapshot{
			Code: int(diagnostic.Code()),
			Pos:  diagnostic.Pos(),
			End:  diagnostic.End(),
		})
	}
	result.JSDiagnostics = convertedJSDiagnostics
	return result, nil
}

func scriptKind(name string) (core.ScriptKind, error) {
	switch strings.ToLower(name) {
	case "js":
		return core.ScriptKindJS, nil
	case "jsx":
		return core.ScriptKindJSX, nil
	case "ts":
		return core.ScriptKindTS, nil
	default:
		return 0, fmt.Errorf("unknown script kind %q", name)
	}
}

func convertNode(node *ast.Node) nodeSnapshot {
	return nodeSnapshot{
		Kind:     int(node.Kind),
		KindName: strings.TrimPrefix(node.Kind.String(), "Kind"),
		Pos:      node.Pos(),
		End:      node.End(),
		Flags:    uint32(node.Flags),
		Text:     optionalNodeText(node),
	}
}

func optionalNodeText(node *ast.Node) *string {
	switch node.Kind {
	case ast.KindIdentifier, ast.KindPrivateIdentifier, ast.KindStringLiteral, ast.KindNumericLiteral,
		ast.KindBigIntLiteral, ast.KindMetaProperty, ast.KindNoSubstitutionTemplateLiteral,
		ast.KindTemplateHead, ast.KindTemplateMiddle, ast.KindTemplateTail, ast.KindJsxNamespacedName,
		ast.KindRegularExpressionLiteral:
		text := node.Text()
		return &text
	default:
		return nil
	}
}
