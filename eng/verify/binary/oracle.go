// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: original differential-test oracle that invokes the locked Go parser.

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

const probeName = "__binary_probe"

type oracleRequest struct {
	ID         string `json:"id"`
	Source     string `json:"source"`
	Wrapper    string `json:"wrapper"`
	ScriptKind string `json:"scriptKind"`
}

type oracleDiagnostic struct {
	Code int `json:"code"`
	Pos  int `json:"pos"`
	End  int `json:"end"`
}

type oracleResponse struct {
	ID          string             `json:"id"`
	Initializer *oracleNode        `json:"initializer"`
	Diagnostics []oracleDiagnostic `json:"diagnostics"`
}

type oracleNode struct {
	Kind         int          `json:"kind"`
	KindName     string       `json:"kindName"`
	Pos          int          `json:"pos"`
	End          int          `json:"end"`
	Flags        uint32       `json:"flags"`
	TokenFlags   int          `json:"tokenFlags,omitempty"`
	Text         *string      `json:"text,omitempty"`
	OperatorKind int          `json:"operatorKind,omitempty"`
	Children     []oracleNode `json:"children"`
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
	logicalFileName := "/oracle/input" + extension
	fileName := tspath.RootedFilePathFromNormalized(logicalFileName)
	parseOptions := ast.SourceFileParseOptions{
		FileName: fileName,
		PathKey:  tspath.CaseSensitive.PathKey(fileName.AsPath()),
	}
	sourceFile := parser.ParseSourceFile(parseOptions, text, kind)
	initializer := findProbeInitializer(sourceFile.AsNode())
	if initializer == nil {
		return oracleResponse{}, fmt.Errorf("no initializer found for wrapper %q", request.Wrapper)
	}

	converted, err := convertNode(initializer)
	if err != nil {
		return oracleResponse{}, err
	}
	diagnostics := sourceFile.Diagnostics()
	convertedDiagnostics := make([]oracleDiagnostic, 0, len(diagnostics))
	for _, diagnostic := range diagnostics {
		convertedDiagnostics = append(convertedDiagnostics, oracleDiagnostic{
			Code: int(diagnostic.Code()),
			Pos:  diagnostic.Pos(),
			End:  diagnostic.End(),
		})
	}

	return oracleResponse{
		ID:          request.ID,
		Initializer: &converted,
		Diagnostics: convertedDiagnostics,
	}, nil
}

func wrapperText(wrapper string) (string, string, error) {
	switch wrapper {
	case "variable":
		return "const " + probeName + " =", ";", nil
	case "for-disallow-in":
		return "for (const " + probeName + " =", "; ; ) {}", nil
	case "async-function-variable":
		return "async function __binary_wrap(){ const " + probeName + " =", "; }", nil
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

func convertNode(node *ast.Node) (oracleNode, error) {
	result := oracleNode{
		Kind:     int(node.Kind),
		KindName: strings.TrimPrefix(node.Kind.String(), "Kind"),
		Pos:      node.Pos(),
		End:      node.End(),
		Flags:    uint32(node.Flags),
		Children: []oracleNode{},
	}

	if literal := node.LiteralLikeData(); literal != nil {
		result.TokenFlags = int(literal.TokenFlags)
		text := literal.Text
		result.Text = &text
	} else if text, ok := nodeText(node); ok {
		result.Text = &text
	}

	switch node.Kind {
	case ast.KindPrefixUnaryExpression:
		result.OperatorKind = int(node.AsPrefixUnaryExpression().Operator)
	case ast.KindPostfixUnaryExpression:
		result.OperatorKind = int(node.AsPostfixUnaryExpression().Operator)
	}

	var childErr error
	node.ForEachChild(func(child *ast.Node) bool {
		converted, err := convertNode(child)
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

func nodeText(node *ast.Node) (string, bool) {
	switch node.Kind {
	case ast.KindIdentifier, ast.KindPrivateIdentifier, ast.KindMetaProperty, ast.KindJsxNamespacedName:
		return node.Text(), true
	default:
		return "", false
	}
}
