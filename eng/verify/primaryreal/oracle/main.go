// Derived from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: differential oracle for primary and assignment parser verification.
package main

import (
	"encoding/json"
	"fmt"
	"os"
	"path/filepath"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/parser"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
)

type oracleRequest struct {
	ID         int64  `json:"id"`
	Path       string `json:"path"`
	Source     string `json:"source"`
	ScriptKind int    `json:"scriptKind"`
}

type nodeRecord struct {
	Depth      int    `json:"depth"`
	ChildIndex int    `json:"childIndex"`
	Kind       int    `json:"kind"`
	KindName   string `json:"kindName"`
	Pos        int    `json:"pos"`
	End        int    `json:"end"`
	Flags      uint32 `json:"flags"`
}

type diagnosticRecord struct {
	Code       int    `json:"code"`
	Pos        int    `json:"pos"`
	End        int    `json:"end"`
	Category   int    `json:"category"`
	Source     string `json:"source"`
	MessageKey string `json:"messageKey"`
	Message    string `json:"message"`
}

type indicatorRecord struct {
	Kind     int    `json:"kind"`
	KindName string `json:"kindName"`
	Pos      int    `json:"pos"`
	End      int    `json:"end"`
	Flags    uint32 `json:"flags"`
}

type oracleResponse struct {
	ID                     int64              `json:"id"`
	OK                     bool               `json:"ok"`
	ScriptKind             int                `json:"scriptKind"`
	Nodes                  []nodeRecord       `json:"nodes"`
	Diagnostics            []diagnosticRecord `json:"diagnostics"`
	JSDiagnostics          []diagnosticRecord `json:"jsDiagnostics"`
	JSDocDiagnostics       []diagnosticRecord `json:"jsdocDiagnostics"`
	CommonJSModuleIndicator *indicatorRecord   `json:"commonJSModuleIndicator"`
	ErrorKind              string             `json:"errorKind"`
	ErrorType              string             `json:"errorType"`
	Message                string             `json:"message"`
}

func main() {
	var requests []oracleRequest
	if err := json.NewDecoder(os.Stdin).Decode(&requests); err != nil {
		fatal("decode requests: %v", err)
	}

	responses := make([]oracleResponse, 0, len(requests))
	for _, request := range requests {
		responses = append(responses, parseRequest(request))
	}

	encoder := json.NewEncoder(os.Stdout)
	encoder.SetEscapeHTML(false)
	if err := encoder.Encode(responses); err != nil {
		fatal("encode responses: %v", err)
	}
}

func parseRequest(request oracleRequest) (result oracleResponse) {
	result = errorResponse(request.ID, "panic", "", "unknown parser panic")
	defer func() {
		if recovered := recover(); recovered != nil {
			result = errorResponse(request.ID, "panic", fmt.Sprintf("%T", recovered), fmt.Sprint(recovered))
		}
	}()

	sourceText := request.Source
	var virtualFileName string
	var scriptKind core.ScriptKind
	if request.Path == "" {
		scriptKind = core.ScriptKind(request.ScriptKind)
		virtualFileName = "/oracle/input" + extensionForScriptKind(scriptKind)
	} else {
		data, err := os.ReadFile(request.Path)
		if err != nil {
			return errorResponse(request.ID, "io", fmt.Sprintf("%T", err), err.Error())
		}
		sourceText = string(data)
		baseName := filepath.Base(request.Path)
		virtualFileName = "/parse-corpus/" + baseName
		fileName := tspath.RootedFilePathFromNormalized(virtualFileName)
		scriptKind = core.GetScriptKindFromFileName(fileName)
		if scriptKind == core.ScriptKindUnknown {
			return errorResponse(request.ID, "unsupported_script_kind", "", "unsupported script extension for "+baseName)
		}
	}

	fileName := tspath.RootedFilePathFromNormalized(virtualFileName)
	opts := ast.SourceFileParseOptions{
		FileName: fileName,
		PathKey:  tspath.CaseSensitive.PathKey(fileName.AsPath()),
	}
	source := parser.ParseSourceFile(opts, sourceText, scriptKind)

	nodes := make([]nodeRecord, 0, 64)
	collectNode(source.AsNode(), 0, 0, &nodes)
	return oracleResponse{
		ID:               request.ID,
		OK:               true,
		ScriptKind:       int(source.ScriptKind),
		Nodes:            nodes,
		Diagnostics:      collectDiagnostics(source.Diagnostics()),
		JSDiagnostics:    collectDiagnostics(source.JSDiagnostics()),
		JSDocDiagnostics: collectDiagnostics(source.JSDocDiagnostics()),
		CommonJSModuleIndicator: collectIndicator(source.CommonJSModuleIndicator),
	}
}

func extensionForScriptKind(kind core.ScriptKind) string {
	switch kind {
	case core.ScriptKindJS:
		return ".js"
	case core.ScriptKindJSX:
		return ".jsx"
	case core.ScriptKindTS:
		return ".ts"
	case core.ScriptKindTSX:
		return ".tsx"
	case core.ScriptKindJSON:
		return ".json"
	default:
		return ".unknown"
	}
}

func collectNode(node *ast.Node, depth, childIndex int, nodes *[]nodeRecord) {
	*nodes = append(*nodes, nodeRecord{
		Depth:      depth,
		ChildIndex: childIndex,
		Kind:       int(node.Kind),
		KindName:   node.KindString(),
		Pos:        node.Pos(),
		End:        node.End(),
		Flags:      uint32(node.Flags),
	})
	childOrdinal := 0
	node.ForEachChild(func(child *ast.Node) bool {
		collectNode(child, depth+1, childOrdinal, nodes)
		childOrdinal++
		return false
	})
}

func collectDiagnostics(items []*ast.Diagnostic) []diagnosticRecord {
	result := make([]diagnosticRecord, 0, len(items))
	for _, item := range items {
		if item == nil {
			continue
		}
		result = append(result, diagnosticRecord{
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

func collectIndicator(node *ast.Node) *indicatorRecord {
	if node == nil {
		return nil
	}
	return &indicatorRecord{
		Kind:     int(node.Kind),
		KindName: node.KindString(),
		Pos:      node.Pos(),
		End:      node.End(),
		Flags:    uint32(node.Flags),
	}
}

func errorResponse(id int64, kind, errorType, message string) oracleResponse {
	return oracleResponse{
		ID:        id,
		OK:        false,
		ErrorKind: kind,
		ErrorType: errorType,
		Message:   message,
	}
}

func fatal(format string, args ...any) {
	fmt.Fprintf(os.Stderr, "primaryreal-oracle: "+format+"\n", args...)
	os.Exit(2)
}
