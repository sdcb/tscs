// Apache-2.0 modifications: verifies the C# import/export declaration slices against the locked
// microsoft/TypeScript v7.1.2 Go parser at commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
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

type request struct {
	Name       string `json:"name"`
	Source     string `json:"source"`
	ScriptKind string `json:"scriptKind"`
}

type listSnapshot struct {
	Pos       int  `json:"pos"`
	End       int  `json:"end"`
	Count     int  `json:"count"`
	NodesNull bool `json:"nodesNull"`
}

type snapshot struct {
	Kind          int           `json:"kind"`
	Pos           int           `json:"pos"`
	End           int           `json:"end"`
	Flags         int           `json:"flags"`
	Text          *string       `json:"text"`
	TokenFlags    int           `json:"tokenFlags"`
	PhaseModifier int           `json:"phaseModifier"`
	IsTypeOnly    bool          `json:"isTypeOnly"`
	ListLoc       *listSnapshot `json:"listLoc"`
	Children      []*snapshot   `json:"children"`
}

type diagnosticSnapshot struct {
	Code int `json:"code"`
	Pos  int `json:"pos"`
	End  int `json:"end"`
}

type response struct {
	Statement        *snapshot            `json:"statement"`
	StatementCount   int                  `json:"statementCount"`
	DiagnosticCodes  []int                `json:"diagnosticCodes"`
	Statements       []*snapshot          `json:"statements"`
	ParseDiagnostics []diagnosticSnapshot `json:"parseDiagnostics"`
	JSDiagnostics    []diagnosticSnapshot `json:"jsDiagnostics"`
	JsDocs           []*snapshot          `json:"jsDocs"`
	JSDocDiagnostics []diagnosticSnapshot `json:"jsDocDiagnostics"`
}

func main() {
	var requests []request
	if err := json.NewDecoder(os.Stdin).Decode(&requests); err != nil {
		fatalf("decode requests: %v", err)
	}

	responses := make([]response, 0, len(requests))
	for _, item := range requests {
		responses = append(responses, run(item))
	}

	encoded, err := json.Marshal(responses)
	if err != nil {
		fatalf("encode responses: %v", err)
	}
	if _, err := os.Stdout.Write(append(encoded, '\n')); err != nil {
		fatalf("write responses: %v", err)
	}
}

func run(item request) response {
	scriptKind := core.ScriptKindTS
	fileName := "/oracle/input.ts"
	if item.ScriptKind == "JS" {
		scriptKind = core.ScriptKindJS
		fileName = "/oracle/input.js"
	}
	rooted := tspath.RootedFilePathFromNormalized(fileName)
	opts := ast.SourceFileParseOptions{
		FileName: rooted,
		PathKey:  tspath.CaseSensitive.PathKey(rooted.AsPath()),
	}
	source := parser.ParseSourceFile(opts, item.Source, scriptKind)
	result := response{
		StatementCount:   len(source.Statements.Nodes),
		DiagnosticCodes:  make([]int, 0),
		Statements:       make([]*snapshot, 0, len(source.Statements.Nodes)),
		ParseDiagnostics: snapshotDiagnostics(source.Diagnostics()),
		JSDiagnostics:    snapshotDiagnostics(source.JSDiagnostics()),
		JSDocDiagnostics: snapshotDiagnostics(source.JSDocDiagnostics()),
	}
	for _, diagnostic := range source.Diagnostics() {
		result.DiagnosticCodes = append(result.DiagnosticCodes, int(diagnostic.Code()))
	}
	for _, statement := range source.Statements.Nodes {
		result.Statements = append(result.Statements, capture(statement))
	}
	if len(source.Statements.Nodes) != 0 {
		first := source.Statements.Nodes[0]
		result.Statement = capture(first)
		if jsdocs := first.EagerJSDoc(source); jsdocs != nil {
			result.JsDocs = make([]*snapshot, 0, len(jsdocs))
			for _, doc := range jsdocs {
				result.JsDocs = append(result.JsDocs, capture(doc))
			}
		}
	}
	return result
}

func snapshotDiagnostics(diagnostics []*ast.Diagnostic) []diagnosticSnapshot {
	if diagnostics == nil {
		return nil
	}
	result := make([]diagnosticSnapshot, 0, len(diagnostics))
	for _, diagnostic := range diagnostics {
		result = append(result, diagnosticSnapshot{
			Code: int(diagnostic.Code()),
			Pos:  diagnostic.Pos(),
			End:  diagnostic.End(),
		})
	}
	return result
}

func capture(node *ast.Node) *snapshot {
	result := &snapshot{
		Kind:     int(node.Kind),
		Pos:      node.Pos(),
		End:      node.End(),
		Flags:    int(node.Flags),
		Children: make([]*snapshot, 0, 4),
	}
	if literal := node.LiteralLikeData(); literal != nil {
		text := literal.Text
		result.Text = &text
		result.TokenFlags = int(literal.TokenFlags)
	}
	switch node.Kind {
	case ast.KindIdentifier, ast.KindJSDocText, ast.KindJSDocLink, ast.KindJSDocLinkCode, ast.KindJSDocLinkPlain:
		text := node.Text()
		result.Text = &text
	case ast.KindImportClause:
		result.PhaseModifier = int(node.AsImportClause().PhaseModifier)
	case ast.KindNamedImports:
		setListLoc(result, node.AsNamedImports().Elements)
	case ast.KindNamedExports:
		setListLoc(result, node.AsNamedExports().Elements)
	}
	result.IsTypeOnly = node.IsTypeOnly()
	node.ForEachChild(func(child *ast.Node) bool {
		result.Children = append(result.Children, capture(child))
		return false
	})
	return result
}

func setListLoc(result *snapshot, elements *ast.NodeList) {
	if elements != nil {
		result.ListLoc = &listSnapshot{
			Pos:       elements.Pos(),
			End:       elements.End(),
			Count:     len(elements.Nodes),
			NodesNull: elements.Nodes == nil,
		}
	}
}

func fatalf(format string, args ...any) {
	fmt.Fprintf(os.Stderr, "imports-oracle: "+format+"\n", args...)
	os.Exit(2)
}
