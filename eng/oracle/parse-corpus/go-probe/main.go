// Apache-2.0 modifications: persistent parse-corpus probe for the locked Go
// TypeScript v7.1.2 parser at commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream implementation remains under internal/parser and is never modified.
package main

import (
	"bufio"
	"encoding/base64"
	"encoding/json"
	"fmt"
	"io"
	"os"
	"path/filepath"
	"strconv"
	"strings"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/parser"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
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

type probeResponse struct {
	ID               int64              `json:"id"`
	OK               bool               `json:"ok"`
	ScriptKind       int                `json:"scriptKind"`
	Nodes            []nodeRecord       `json:"nodes"`
	Diagnostics      []diagnosticRecord `json:"diagnostics"`
	JSDiagnostics    []diagnosticRecord `json:"jsDiagnostics"`
	JSDocDiagnostics []diagnosticRecord `json:"jsdocDiagnostics"`
	ErrorKind        string             `json:"errorKind"`
	ErrorType        string             `json:"errorType"`
	Message          string             `json:"message"`
}

func main() {
	if err := run(); err != nil {
		fmt.Fprintln(os.Stderr, "parse-corpus-go-probe:", err)
		os.Exit(2)
	}
}

func run() error {
	reader := bufio.NewReaderSize(os.Stdin, 64*1024)
	writer := bufio.NewWriterSize(os.Stdout, 256*1024)
	for {
		line, readErr := reader.ReadString('\n')
		if readErr != nil && len(line) == 0 {
			if readErr == io.EOF {
				return nil
			}
			return readErr
		}
		line = strings.TrimSuffix(strings.TrimSuffix(line, "\n"), "\r")
		if line != "" {
			id, path, err := parseRequest(line)
			if err != nil {
				return err
			}
			response := parseFile(id, path)
			encoded, err := json.Marshal(response)
			if err != nil {
				return fmt.Errorf("encode response %d: %w", id, err)
			}
			if _, err := writer.Write(encoded); err != nil {
				return err
			}
			if err := writer.WriteByte('\n'); err != nil {
				return err
			}
			if err := writer.Flush(); err != nil {
				return err
			}
		}
		if readErr == io.EOF {
			return nil
		}
		if readErr != nil {
			return readErr
		}
	}
}

func parseRequest(line string) (int64, string, error) {
	tab := strings.IndexByte(line, '\t')
	if tab < 0 {
		return 0, "", fmt.Errorf("malformed request: %q", line)
	}
	id, err := strconv.ParseInt(line[:tab], 10, 64)
	if err != nil {
		return 0, "", fmt.Errorf("invalid request id: %w", err)
	}
	pathBytes, err := base64.StdEncoding.DecodeString(line[tab+1:])
	if err != nil {
		return 0, "", fmt.Errorf("invalid base64 path: %w", err)
	}
	return id, string(pathBytes), nil
}

func parseFile(id int64, path string) (result probeResponse) {
	result = errorResponse(id, "panic", "", "unknown parser panic")
	defer func() {
		if recovered := recover(); recovered != nil {
			result = errorResponse(id, "panic", fmt.Sprintf("%T", recovered), fmt.Sprint(recovered))
		}
	}()

	data, err := os.ReadFile(path)
	if err != nil {
		return errorResponse(id, "io", fmt.Sprintf("%T", err), err.Error())
	}

	baseName := filepath.Base(path)
	virtualFileName := "/parse-corpus/" + baseName
	fileName := tspath.RootedFilePathFromNormalized(virtualFileName)
	scriptKind := core.GetScriptKindFromFileName(fileName)
	if scriptKind == core.ScriptKindUnknown {
		return errorResponse(id, "unsupported_script_kind", "", "unsupported script extension for "+baseName)
	}

	opts := ast.SourceFileParseOptions{
		FileName: fileName,
		PathKey:  tspath.CaseSensitive.PathKey(fileName.AsPath()),
	}
	source := parser.ParseSourceFile(opts, string(data), scriptKind)

	nodes := make([]nodeRecord, 0, 64)
	collectNode(source.AsNode(), 0, 0, &nodes)
	return probeResponse{
		ID:               id,
		OK:               true,
		ScriptKind:       int(source.ScriptKind),
		Nodes:            nodes,
		Diagnostics:      collectDiagnostics(source.Diagnostics()),
		JSDiagnostics:    collectDiagnostics(source.JSDiagnostics()),
		JSDocDiagnostics: collectDiagnostics(source.JSDocDiagnostics()),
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

func errorResponse(id int64, kind, errorType, message string) probeResponse {
	return probeResponse{
		ID:        id,
		OK:        false,
		ErrorKind: kind,
		ErrorType: errorType,
		Message:   message,
	}
}
