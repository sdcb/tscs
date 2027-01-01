// Apache-2.0 modifications: original verification harness that calls the locked
// microsoft/TypeScript v7.1.2 Go parser at commit
// 715a8bf8d11b6ffac48be74167ea8caefa09e7a7 and emits real AST node metadata.
// The upstream implementation remains read-only under internal/parser.
package main

import (
	"encoding/json"
	"fmt"
	"io"
	"os"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/parser"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
)

type oracleNode struct {
	Depth         int    `json:"depth"`
	Kind          int    `json:"kind"`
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

func main() {
	data, err := io.ReadAll(os.Stdin)
	if err != nil {
		fatalf("read source: %v", err)
	}

	fileName := tspath.RootedFilePathFromNormalized("/oracle/input.ts")
	opts := ast.SourceFileParseOptions{
		FileName: fileName,
		PathKey:  tspath.CaseSensitive.PathKey(fileName.AsPath()),
	}
	source := parser.ParseSourceFile(opts, string(data), core.ScriptKindTS)

	nodes := make([]oracleNode, 0, 64)
	walk(source.AsNode(), 0, &nodes)
	encoded, err := json.Marshal(nodes)
	if err != nil {
		fatalf("encode nodes: %v", err)
	}
	if _, err := os.Stdout.Write(append(encoded, '\n')); err != nil {
		fatalf("write output: %v", err)
	}
}

func walk(node *ast.Node, depth int, nodes *[]oracleNode) {
	result := oracleNode{
		Depth: depth,
		Kind:  int(node.Kind),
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
		walk(child, depth+1, nodes)
		return false
	})
}

func fatalf(format string, args ...any) {
	fmt.Fprintf(os.Stderr, "upstream-parser-oracle: "+format+"\n", args...)
	os.Exit(2)
}
