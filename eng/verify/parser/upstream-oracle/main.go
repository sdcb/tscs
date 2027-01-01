// Apache-2.0 modifications: original verification harness that calls the locked
// microsoft/TypeScript v7.1.2 Go parser at commit
// 715a8bf8d11b6ffac48be74167ea8caefa09e7a7 and emits real AST node and
// diagnostic metadata for single or batched requests.
// The upstream implementation remains read-only under internal/parser.
package main

import (
	"encoding/json"
	"fmt"
	"io"
	"os"
	"strings"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/parser"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
)

type oracleNode struct {
	Kind          int    `json:"kind"`
	Depth         int    `json:"depth"`
	Pos           int    `json:"pos"`
	End           int    `json:"end"`
	Flags         int    `json:"flags"`
	OperatorKind  int    `json:"operatorKind"`
	KeywordToken  int    `json:"keywordToken"`
	TokenFlags    int    `json:"tokenFlags"`
	TemplateFlags int    `json:"templateFlags"`
	RawText       string `json:"rawText"`
	Text          string `json:"text"`
}

type oracleDiagnostic struct {
	Code     int      `json:"code"`
	Pos      int      `json:"pos"`
	End      int      `json:"end"`
	Category int      `json:"category"`
	Args     []string `json:"args"`
}

type oracleResult struct {
	Nodes         []oracleNode       `json:"nodes"`
	Diagnostics   []oracleDiagnostic `json:"diagnostics"`
	JSDiagnostics []oracleDiagnostic `json:"jsDiagnostics"`
}

type oracleRequest struct {
	Source     string `json:"source"`
	ScriptKind string `json:"scriptKind"`
}

func main() {
	data, err := io.ReadAll(os.Stdin)
	if err != nil {
		fatalf("read source: %v", err)
	}

	if len(os.Args) > 1 {
		if len(os.Args) != 2 || os.Args[1] != "--batch" {
			fatalf("usage: oracle [--batch]")
		}
		var requests []oracleRequest
		if err := json.Unmarshal(data, &requests); err != nil {
			fatalf("decode batch: %v", err)
		}
		results := make([]oracleResult, 0, len(requests))
		for index, request := range requests {
			kind, ok := parseScriptKind(request.ScriptKind)
			if !ok {
				fatalf("request %d: unsupported script kind %q", index, request.ScriptKind)
			}
			results = append(results, parse(request.Source, kind))
		}
		writeJSON(results)
		return
	}

	writeJSON(parse(string(data), core.ScriptKindTS))
}

func parse(sourceText string, scriptKind core.ScriptKind) oracleResult {
	fileName := tspath.RootedFilePathFromNormalized("/oracle/input.ts")
	opts := ast.SourceFileParseOptions{
		FileName: fileName,
		PathKey:  tspath.CaseSensitive.PathKey(fileName.AsPath()),
	}
	source := parser.ParseSourceFile(opts, sourceText, scriptKind)

	nodes := make([]oracleNode, 0, 64)
	walk(source.AsNode(), &nodes, 0)
	diagnostics := make([]oracleDiagnostic, 0, len(source.Diagnostics()))
	for _, diagnostic := range source.Diagnostics() {
		diagnostics = append(diagnostics, oracleDiagnostic{
			Code:     int(diagnostic.Code()),
			Pos:      diagnostic.Pos(),
			End:      diagnostic.End(),
			Category: int(diagnostic.Category()),
			Args:     diagnostic.MessageArgs(),
		})
	}
	jsDiagnostics := make([]oracleDiagnostic, 0, len(source.JSDiagnostics()))
	for _, diagnostic := range source.JSDiagnostics() {
		jsDiagnostics = append(jsDiagnostics, oracleDiagnostic{
			Code:     int(diagnostic.Code()),
			Pos:      diagnostic.Pos(),
			End:      diagnostic.End(),
			Category: int(diagnostic.Category()),
			Args:     diagnostic.MessageArgs(),
		})
	}
	return oracleResult{Nodes: nodes, Diagnostics: diagnostics, JSDiagnostics: jsDiagnostics}
}

func writeJSON(value any) {
	encoded, err := json.Marshal(value)
	if err != nil {
		fatalf("encode result: %v", err)
	}
	if _, err := os.Stdout.Write(append(encoded, '\n')); err != nil {
		fatalf("write output: %v", err)
	}
}

func parseScriptKind(name string) (core.ScriptKind, bool) {
	switch strings.ToUpper(name) {
	case "JS":
		return core.ScriptKindJS, true
	case "JSX":
		return core.ScriptKindJSX, true
	case "TS":
		return core.ScriptKindTS, true
	case "TSX":
		return core.ScriptKindTSX, true
	case "JSON":
		return core.ScriptKindJSON, true
	default:
		return core.ScriptKindUnknown, false
	}
}

func walk(node *ast.Node, nodes *[]oracleNode, depth int) {
	result := oracleNode{
		Kind:  int(node.Kind),
		Depth: depth,
		Pos:   node.Pos(),
		End:   node.End(),
		Flags: int(node.Flags),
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
	case ast.KindIdentifier, ast.KindPrivateIdentifier, ast.KindJsxNamespacedName,
		ast.KindJSDocText, ast.KindJSDocLink, ast.KindJSDocLinkCode, ast.KindJSDocLinkPlain:
		result.Text = node.Text()
	case ast.KindPrefixUnaryExpression:
		result.OperatorKind = int(node.AsPrefixUnaryExpression().Operator)
	case ast.KindPostfixUnaryExpression:
		result.OperatorKind = int(node.AsPostfixUnaryExpression().Operator)
	case ast.KindMetaProperty:
		result.Text = node.Text()
		result.KeywordToken = int(node.AsMetaProperty().KeywordToken)
	}

	*nodes = append(*nodes, result)
	node.ForEachChild(func(child *ast.Node) bool {
		walk(child, nodes, depth+1)
		return false
	})
}

func fatalf(format string, args ...any) {
	fmt.Fprintf(os.Stderr, "upstream-parser-oracle: "+format+"\n", args...)
	os.Exit(2)
}
