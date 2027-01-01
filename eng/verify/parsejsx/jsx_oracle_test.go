// Apache-2.0 modifications: verification-only overlay test for the read-only
// microsoft/TypeScript v7.1.2 Go parser. It emits direct JSX/TSX AST, parser-state,
// and parser-diagnostic snapshots for production comparison.
package parser

import (
	"encoding/json"
	"os"
	"strings"
	"testing"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/core"
)

type oracleRequest struct {
	ID         string `json:"id"`
	Source     string `json:"source"`
	ScriptKind string `json:"scriptKind"`
}

type oracleDiagnostic struct {
	Code int `json:"code"`
	Pos  int `json:"pos"`
	End  int `json:"end"`
}

type oracleNode struct {
	Kind                         int          `json:"kind"`
	KindName                     string       `json:"kindName"`
	Pos                          int          `json:"pos"`
	End                          int          `json:"end"`
	Flags                        uint32       `json:"flags"`
	TokenFlags                   int          `json:"tokenFlags"`
	Text                         *string      `json:"text,omitempty"`
	ContainsOnlyTriviaWhiteSpaces *bool        `json:"containsOnlyTriviaWhiteSpaces,omitempty"`
	Children                     []oracleNode `json:"children"`
}

type oracleState struct {
	Token                       int   `json:"token"`
	ScannerTokenStart           int   `json:"scannerTokenStart"`
	ScannerTokenEnd             int   `json:"scannerTokenEnd"`
	ScannerTokenFullStart       int   `json:"scannerTokenFullStart"`
	TokenFlags                  int64 `json:"tokenFlags"`
	SourceFlags                 int64 `json:"sourceFlags"`
	ContextFlags                int64 `json:"contextFlags"`
	HasParseError               bool  `json:"hasParseError"`
	StatementHasAwaitIdentifier bool  `json:"statementHasAwaitIdentifier"`
	IdentifierCount             int   `json:"identifierCount"`
	NodeCount                   int   `json:"nodeCount"`
	TextCount                   int   `json:"textCount"`
	TreeCount                   int   `json:"treeCount"`
	ParentsValid                bool  `json:"parentsValid"`
}

type oracleResponse struct {
	ID          string             `json:"id"`
	Initializer *oracleNode        `json:"initializer"`
	State       oracleState        `json:"state"`
	Diagnostics []oracleDiagnostic `json:"diagnostics"`
}

func TestTSCSJsxOracle(t *testing.T) {
	inputPath := os.Getenv("TSCS_JSX_ORACLE_INPUT")
	outputPath := os.Getenv("TSCS_JSX_ORACLE_OUTPUT")
	if inputPath == "" || outputPath == "" {
		t.Fatal("TSCS_JSX_ORACLE_INPUT and TSCS_JSX_ORACLE_OUTPUT are required")
	}

	inputBytes, err := os.ReadFile(inputPath)
	if err != nil {
		t.Fatalf("read input: %v", err)
	}
	var requests []oracleRequest
	if err := json.Unmarshal(inputBytes, &requests); err != nil {
		t.Fatalf("decode input: %v", err)
	}

	responses := make([]oracleResponse, 0, len(requests))
	for _, request := range requests {
		kind, err := scriptKind(request.ScriptKind)
		if err != nil {
			t.Fatalf("request %q: %v", request.ID, err)
		}

		p := newParser()
		p.initializeState(ast.SourceFileParseOptions{}, request.Source, kind)
		p.nextToken()
		node := p.parseJsxElementOrSelfClosingElementOrFragment(true /*inExpressionContext*/, -1 /*topInvalidNodePosition*/, nil /*openingTag*/, false /*mustBeUnary*/)

		converted, err := convertNode(node)
		if err != nil {
			t.Fatalf("request %q: %v", request.ID, err)
		}
		seen := make(map[*ast.Node]bool)
		treeCount, parentsValid := inspectOracleTree(node, nil, seen)
		responses = append(responses, oracleResponse{
			ID:          request.ID,
			Initializer: &converted,
			State: oracleState{
				Token:                       int(p.token),
				ScannerTokenStart:           p.scanner.TokenStart(),
				ScannerTokenEnd:             p.scanner.TokenEnd(),
				ScannerTokenFullStart:       p.scanner.TokenFullStart(),
				TokenFlags:                  int64(p.scanner.TokenFlags()),
				SourceFlags:                 int64(p.sourceFlags),
				ContextFlags:                int64(p.contextFlags),
				HasParseError:               p.hasParseError,
				StatementHasAwaitIdentifier: p.statementHasAwaitIdentifier,
				IdentifierCount:             p.identifierCount,
				NodeCount:                   p.factory.NodeCount(),
				TextCount:                   p.factory.TextCount(),
				TreeCount:                   treeCount,
				ParentsValid:                parentsValid,
			},
			Diagnostics: snapDiagnostics(p.diagnostics),
		})
	}

	outputBytes, err := json.Marshal(responses)
	if err != nil {
		t.Fatalf("encode output: %v", err)
	}
	if err := os.WriteFile(outputPath, outputBytes, 0o600); err != nil {
		t.Fatalf("write output: %v", err)
	}
}

func scriptKind(name string) (core.ScriptKind, error) {
	switch strings.ToLower(name) {
	case "tsx":
		return core.ScriptKindTSX, nil
	case "jsx":
		return core.ScriptKindJSX, nil
	default:
		return 0, &unknownScriptKindError{name}
	}
}

type unknownScriptKindError struct {
	name string
}

func (e *unknownScriptKindError) Error() string {
	return "unknown script kind " + e.name
}

func snapDiagnostics(diagnostics []*ast.Diagnostic) []oracleDiagnostic {
	result := make([]oracleDiagnostic, 0, len(diagnostics))
	for _, diagnostic := range diagnostics {
		result = append(result, oracleDiagnostic{
			Code: int(diagnostic.Code()),
			Pos:  diagnostic.Pos(),
			End:  diagnostic.End(),
		})
	}
	return result
}

func inspectOracleTree(node *ast.Node, parent *ast.Node, seen map[*ast.Node]bool) (int, bool) {
	if node == nil {
		return 0, true
	}
	valid := node.Parent == parent && !seen[node]
	seen[node] = true
	count := 1
	node.ForEachChild(func(child *ast.Node) bool {
		childCount, childValid := inspectOracleTree(child, node, seen)
		count += childCount
		valid = valid && childValid
		return false
	})
	return count, valid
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

	if node.Kind == ast.KindJsxText {
		containsOnlyTriviaWhiteSpaces := node.AsJsxText().ContainsOnlyTriviaWhiteSpaces
		result.ContainsOnlyTriviaWhiteSpaces = &containsOnlyTriviaWhiteSpaces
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
