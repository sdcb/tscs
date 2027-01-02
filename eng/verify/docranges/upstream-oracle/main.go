// Derived from microsoft/TypeScript v7.1.2 at commit
// 715a8bf8d11b6ffac48be74167ea8caefa09e7a7, specifically
// .reference/TypeScript/tsc/internal/parser/utilities.go.
// Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: read-only JSON oracle around the real upstream
// parser.GetJSDocCommentRanges for byte-exact differential verification.
package main

import (
	"encoding/base64"
	"encoding/json"
	"fmt"
	"os"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/parser"
)

type rangeInput struct {
	Kind               int16 `json:"kind"`
	Pos                int   `json:"pos"`
	End                int   `json:"end"`
	HasTrailingNewLine bool  `json:"hasTrailingNewLine"`
}

type oracleCase struct {
	ID            string       `json:"id"`
	TextIndex     int          `json:"textIndex"`
	NodeKind      int16        `json:"nodeKind"`
	NodePos       int          `json:"nodePos"`
	NodeEnd       int          `json:"nodeEnd"`
	CommentRanges []rangeInput `json:"commentRanges"`
}

type oracleRequest struct {
	Texts []string     `json:"texts"`
	Cases []oracleCase `json:"cases"`
}

type oracleResponse struct {
	ID     string       `json:"id"`
	Ranges []rangeInput `json:"ranges"`
}

func main() {
	var request oracleRequest
	if err := json.NewDecoder(os.Stdin).Decode(&request); err != nil {
		fatalf("decode request: %v", err)
	}

	texts := make([]string, len(request.Texts))
	for index, encoded := range request.Texts {
		raw, err := base64.StdEncoding.DecodeString(encoded)
		if err != nil {
			fatalf("decode text %d: %v", index, err)
		}
		texts[index] = string(raw)
	}

	factory := ast.NewNodeFactory(ast.NodeFactoryHooks{})
	responses := make([]oracleResponse, 0, len(request.Cases))
	for _, item := range request.Cases {
		if item.TextIndex < 0 || item.TextIndex >= len(texts) {
			fatalf("case %q has invalid text index %d", item.ID, item.TextIndex)
		}
		node := &ast.Node{Kind: ast.Kind(item.NodeKind)}
		node.Loc = core.NewTextRange(item.NodePos, item.NodeEnd)

		var existing []ast.CommentRange
		if item.CommentRanges != nil {
			existing = make([]ast.CommentRange, 0, len(item.CommentRanges))
			for _, comment := range item.CommentRanges {
				existing = append(existing, factory.NewCommentRange(
					ast.Kind(comment.Kind),
					comment.Pos,
					comment.End,
					comment.HasTrailingNewLine,
				))
			}
		}

		ranges := parser.GetJSDocCommentRanges(factory, existing, node, texts[item.TextIndex])
		result := make([]rangeInput, 0, len(ranges))
		for _, comment := range ranges {
			result = append(result, rangeInput{
				Kind:               int16(comment.Kind),
				Pos:                comment.Pos(),
				End:                comment.End(),
				HasTrailingNewLine: comment.HasTrailingNewLine,
			})
		}
		responses = append(responses, oracleResponse{ID: item.ID, Ranges: result})
	}

	if err := json.NewEncoder(os.Stdout).Encode(responses); err != nil {
		fatalf("encode response: %v", err)
	}
}

func fatalf(format string, args ...any) {
	fmt.Fprintf(os.Stderr, "docranges-oracle: "+format+"\n", args...)
	os.Exit(2)
}
