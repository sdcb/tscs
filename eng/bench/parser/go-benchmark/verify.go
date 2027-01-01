// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream paths: .reference/TypeScript/tsc/internal/parser/parser.go,
// .reference/TypeScript/tsc/internal/ast/ast.go, and
// .reference/TypeScript/tsc/internal/ast/diagnostic.go.
// Apache-2.0 modifications: original real-parser AST and diagnostic capture for
// corpus gating before the Go benchmark admits any input to timing.
package main

import (
	"bufio"
	"encoding/json"
	"fmt"
	"os"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/parser"
)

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

type verifyRecord struct {
	ID               int                `json:"id"`
	Corpus           string             `json:"corpus"`
	Path             string             `json:"path"`
	SHA256           string             `json:"sha256"`
	OK               bool               `json:"ok"`
	ErrorKind        string             `json:"errorKind,omitempty"`
	ErrorType        string             `json:"errorType,omitempty"`
	Message          string             `json:"message,omitempty"`
	ScriptKind       int                `json:"scriptKind"`
	Nodes            []nodeRecord       `json:"nodes"`
	Diagnostics      []diagnosticRecord `json:"diagnostics"`
	JSDiagnostics    []diagnosticRecord `json:"jsDiagnostics"`
	JSDocDiagnostics []diagnosticRecord `json:"jsdocDiagnostics"`
}

func runVerify(opts stringFlags) error {
	entries, err := loadLockedInputs(opts.manifestDir, opts.vueRoot, opts.honoRoot)
	if err != nil {
		return err
	}
	file, err := os.Create(opts.output)
	if err != nil {
		return fmt.Errorf("create verification output: %w", err)
	}
	defer file.Close()

	writer := bufio.NewWriterSize(file, 256*1024)
	for _, entry := range entries {
		record := verifyEntry(entry)
		encoded, err := json.Marshal(record)
		if err != nil {
			return fmt.Errorf("encode verification record %d: %w", entry.ID, err)
		}
		if _, err := writer.Write(encoded); err != nil {
			return fmt.Errorf("write verification record %d: %w", entry.ID, err)
		}
		if err := writer.WriteByte('\n'); err != nil {
			return fmt.Errorf("write verification record %d newline: %w", entry.ID, err)
		}
	}
	if err := writer.Flush(); err != nil {
		return fmt.Errorf("flush verification output: %w", err)
	}
	if err := file.Close(); err != nil {
		return fmt.Errorf("close verification output: %w", err)
	}
	return nil
}

func verifyEntry(entry manifestEntry) (result verifyRecord) {
	result = verifyRecord{
		ID:               entry.ID,
		Corpus:           entry.Corpus,
		Path:             entry.Path,
		SHA256:           entry.SHA256,
		Nodes:            make([]nodeRecord, 0),
		Diagnostics:      make([]diagnosticRecord, 0),
		JSDiagnostics:    make([]diagnosticRecord, 0),
		JSDocDiagnostics: make([]diagnosticRecord, 0),
	}
	defer func() {
		if recovered := recover(); recovered != nil {
			result.OK = false
			result.ErrorKind = "panic"
			result.ErrorType = fmt.Sprintf("%T", recovered)
			result.Message = fmt.Sprint(recovered)
			result.ScriptKind = 0
			result.Nodes = nil
			result.Diagnostics = nil
			result.JSDiagnostics = nil
			result.JSDocDiagnostics = nil
		}
	}()

	ops, scriptKind, _ := prepareParse(entry.Path)
	if scriptKind == 0 {
		result.ErrorKind = "unsupported_script_kind"
		result.Message = "unsupported script extension for " + entry.Path
		return result
	}

	source := parser.ParseSourceFile(ops, string(entry.Bytes), scriptKind)
	nodes := make([]nodeRecord, 0, 64)
	collectNode(source.AsNode(), 0, 0, &nodes)
	result.OK = true
	result.ScriptKind = int(source.ScriptKind)
	result.Nodes = nodes
	result.Diagnostics = collectDiagnostics(source.Diagnostics())
	result.JSDiagnostics = collectDiagnostics(source.JSDiagnostics())
	result.JSDocDiagnostics = collectDiagnostics(source.JSDocDiagnostics())
	return result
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
