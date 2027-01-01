// Apache-2.0 modifications: statement-slice verifier that calls the locked
// microsoft/TypeScript v7.1.2 Go parser at commit
// 715a8bf8d11b6ffac48be74167ea8caefa09e7a7 and emits real AST metadata and diagnostics.
// The upstream implementation remains read-only under internal/parser.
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
	Trees            [][]oracleNode       `json:"trees"`
	Diagnostics      [][]oracleDiagnostic `json:"diagnostics"`
	JsDocs           [][]oracleNode       `json:"jsDocs"`
	JsDocDiagnostics [][]oracleDiagnostic `json:"jsDocDiagnostics"`
}

type oracleNode struct {
	Kind          int    `json:"kind"`
	Pos           int    `json:"pos"`
	End           int    `json:"end"`
	Flags         int    `json:"flags"`
	TokenFlags    int    `json:"tokenFlags"`
	TemplateFlags int    `json:"templateFlags"`
	ParentKind    int    `json:"parentKind"`
	RawText       string `json:"rawText"`
	Text          string `json:"text"`
	MultiLine     bool   `json:"multiLine"`
}

type oracleDiagnostic struct {
	Pos     int    `json:"pos"`
	End     int    `json:"end"`
	Code    int    `json:"code"`
	Message string `json:"message"`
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
		Trees:            make([][]oracleNode, len(request.Sources)),
		Diagnostics:      make([][]oracleDiagnostic, len(request.Sources)),
		JsDocs:           make([][]oracleNode, len(request.Sources)),
		JsDocDiagnostics: make([][]oracleDiagnostic, len(request.Sources)),
	}
	for index, sourceText := range request.Sources {
		source := parser.ParseSourceFile(opts, sourceText, core.ScriptKindTS)
		nodes := make([]oracleNode, 0, 32)
		walk(source.AsNode(), &nodes)
		response.Trees[index] = nodes

		diagnostics := source.Diagnostics()
		items := make([]oracleDiagnostic, 0, len(diagnostics))
		for _, diagnostic := range diagnostics {
			items = append(items, oracleDiagnostic{
				Pos:     diagnostic.Pos(),
				End:     diagnostic.End(),
				Code:    int(diagnostic.Code()),
				Message: diagnostic.String(),
			})
		}
		response.Diagnostics[index] = items

		jsdocs := make([]oracleNode, 0)
		if len(source.Statements.Nodes) > 0 {
			for _, doc := range source.Statements.Nodes[0].EagerJSDoc(source) {
				walk(doc, &jsdocs)
			}
		}
		response.JsDocs[index] = jsdocs

		jsdocItems := make([]oracleDiagnostic, 0)
		for _, diagnostic := range source.JSDocDiagnostics() {
			jsdocItems = append(jsdocItems, oracleDiagnostic{
				Pos:     diagnostic.Pos(),
				End:     diagnostic.End(),
				Code:    int(diagnostic.Code()),
				Message: diagnostic.String(),
			})
		}
		response.JsDocDiagnostics[index] = jsdocItems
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
	case ast.KindBlock:
		result.MultiLine = node.AsBlock().MultiLine
	}

	*nodes = append(*nodes, result)
	node.ForEachChild(func(child *ast.Node) bool {
		walk(child, nodes)
		return false
	})
}

func fatalf(format string, args ...any) {
	fmt.Fprintf(os.Stderr, "statements-upstream-oracle: "+format+"\n", args...)
	os.Exit(2)
}
