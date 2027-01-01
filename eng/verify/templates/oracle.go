// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/parser/parser.go and internal/ast/ast_generated.go.
// Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: differential oracle for template parser verifier cases.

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

const probeName = "__template_probe"

type oracleRequest struct {
	ID         string `json:"id"`
	Source     string `json:"source"`
	Wrapper    string `json:"wrapper"`
	ScriptKind string `json:"scriptKind"`
}

type oracleDiagnostic struct {
	Code    int    `json:"code"`
	Pos     int    `json:"pos"`
	End     int    `json:"end"`
	Message string `json:"message"`
}

type oracleResponse struct {
	ID          string             `json:"id"`
	Root        *oracleNode        `json:"root"`
	Diagnostics []oracleDiagnostic `json:"diagnostics"`
}

type oracleNode struct {
	Kind          int          `json:"kind"`
	KindName      string       `json:"kindName"`
	Pos           int          `json:"pos"`
	End           int          `json:"end"`
	Flags         uint32       `json:"flags"`
	TokenFlags    int          `json:"tokenFlags"`
	TemplateFlags int          `json:"templateFlags"`
	Text          *string      `json:"text"`
	RawText       *string      `json:"rawText"`
	Parent        int          `json:"parent"`
	ListKind      string       `json:"listKind"`
	ListPos       int          `json:"listPos"`
	ListEnd       int          `json:"listEnd"`
	ListCount     int          `json:"listCount"`
	Children      []oracleNode `json:"children"`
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
	prefix, suffix, err := wrapperText(request.Wrapper)
	if err != nil {
		return oracleResponse{}, err
	}
	kind, extension, err := scriptKind(request.ScriptKind)
	if err != nil {
		return oracleResponse{}, err
	}

	text := prefix + request.Source + suffix
	fileName := tspath.RootedFilePathFromNormalized("/oracle/input" + extension)
	parseOptions := ast.SourceFileParseOptions{
		FileName: fileName,
		PathKey:  tspath.CaseSensitive.PathKey(fileName.AsPath()),
	}
	sourceFile := parser.ParseSourceFile(parseOptions, text, kind)
	root := findProbeRoot(sourceFile.AsNode(), request.Wrapper)
	if root == nil {
		return oracleResponse{}, fmt.Errorf("no root found for wrapper %q", request.Wrapper)
	}

	next := 0
	converted, err := convertNode(root, -1, &next)
	if err != nil {
		return oracleResponse{}, err
	}
	diagnostics := sourceFile.Diagnostics()
	convertedDiagnostics := make([]oracleDiagnostic, 0, len(diagnostics))
	for _, diagnostic := range diagnostics {
		convertedDiagnostics = append(convertedDiagnostics, oracleDiagnostic{
			Code:    int(diagnostic.Code()),
			Pos:     diagnostic.Pos(),
			End:     diagnostic.End(),
			Message: diagnostic.String(),
		})
	}

	return oracleResponse{
		ID:          request.ID,
		Root:        &converted,
		Diagnostics: convertedDiagnostics,
	}, nil
}

func wrapperText(wrapper string) (string, string, error) {
	switch wrapper {
	case "variable":
		return "const " + probeName + " =", ";", nil
	case "for-disallow-in":
		return "for (const " + probeName + " =", "; ; ) {}", nil
	case "type":
		return "type " + probeName + " =", ";", nil
	default:
		return "", "", fmt.Errorf("unknown wrapper %q", wrapper)
	}
}

func scriptKind(name string) (core.ScriptKind, string, error) {
	switch strings.ToLower(name) {
	case "", "ts":
		return core.ScriptKindTS, ".ts", nil
	case "tsx":
		return core.ScriptKindTSX, ".tsx", nil
	case "js":
		return core.ScriptKindJS, ".js", nil
	default:
		return 0, "", fmt.Errorf("unknown script kind %q", name)
	}
}

func findProbeRoot(node *ast.Node, wrapper string) *ast.Node {
	if wrapper == "type" {
		return findProbeType(node)
	}
	return findProbeInitializer(node)
}

func findProbeInitializer(node *ast.Node) *ast.Node {
	if node.Kind == ast.KindVariableDeclaration {
		var first *ast.Node
		var last *ast.Node
		node.ForEachChild(func(child *ast.Node) bool {
			if first == nil {
				first = child
			}
			last = child
			return false
		})
		if first != nil && first.Kind == ast.KindIdentifier && first.Text() == probeName && last != nil && last != first {
			return last
		}
	}

	var found *ast.Node
	node.ForEachChild(func(child *ast.Node) bool {
		candidate := findProbeInitializer(child)
		if candidate != nil {
			found = candidate
			return true
		}
		return false
	})
	return found
}

func findProbeType(node *ast.Node) *ast.Node {
	if node.Kind == ast.KindTypeAliasDeclaration {
		return node.AsTypeAliasDeclaration().Type
	}

	var found *ast.Node
	node.ForEachChild(func(child *ast.Node) bool {
		candidate := findProbeType(child)
		if candidate != nil {
			found = candidate
			return true
		}
		return false
	})
	return found
}

func convertNode(node *ast.Node, parent int, next *int) (oracleNode, error) {
	index := *next
	*next++
	result := oracleNode{
		Kind:      int(node.Kind),
		KindName:  strings.TrimPrefix(node.Kind.String(), "Kind"),
		Pos:       node.Pos(),
		End:       node.End(),
		Flags:     uint32(node.Flags),
		Parent:    parent,
		ListPos:   -1,
		ListEnd:   -1,
		Children:  []oracleNode{},
	}

	if literal := node.LiteralLikeData(); literal != nil {
		result.TokenFlags = int(literal.TokenFlags)
		text := literal.Text
		result.Text = &text
	}
	if template := node.TemplateLiteralLikeData(); template != nil {
		result.TemplateFlags = int(template.TemplateFlags)
		rawText := template.RawText
		result.RawText = &rawText
	}
	if result.Text == nil {
		if text, ok := nodeText(node); ok {
			result.Text = &text
		}
	}

	switch node.Kind {
	case ast.KindTemplateExpression:
		setListData(&result, "TemplateSpans", node.AsTemplateExpression().TemplateSpans)
	case ast.KindTemplateLiteralType:
		setListData(&result, "TemplateSpans", node.AsTemplateLiteralTypeNode().TemplateSpans)
	case ast.KindTaggedTemplateExpression:
		if typeArguments := node.AsTaggedTemplateExpression().TypeArguments; typeArguments != nil {
			setListData(&result, "TypeArguments", typeArguments)
		}
	}

	var childErr error
	node.ForEachChild(func(child *ast.Node) bool {
		converted, err := convertNode(child, index, next)
		if err != nil {
			childErr = err
			return true
		}
		result.Children = append(result.Children, converted)
		return false
	})
	if childErr != nil {
		return oracleNode{}, childErr
	}
	return result, nil
}

func setListData(result *oracleNode, kind string, list *ast.NodeList) {
	result.ListKind = kind
	result.ListPos = list.Pos()
	result.ListEnd = list.End()
	result.ListCount = len(list.Nodes)
}

func nodeText(node *ast.Node) (string, bool) {
	switch node.Kind {
	case ast.KindIdentifier, ast.KindPrivateIdentifier, ast.KindMetaProperty, ast.KindJsxNamespacedName:
		return node.Text(), true
	default:
		return "", false
	}
}
