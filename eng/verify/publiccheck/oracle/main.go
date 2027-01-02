// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/compiler/program.go and
// .reference/TypeScript/tsc/internal/checker/checker.go.
// Apache-2.0 modifications: offline differential oracle that creates the real upstream Program
// over fixture sources and emits the results of GetSyntacticDiagnostics and GetSemanticDiagnostics.

package main

import (
	"context"
	"encoding/json"
	"fmt"
	"os"
	"strconv"
	"strings"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/bundled"
	"github.com/microsoft/TypeScript/tsc/internal/compiler"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/tsoptions"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
	"github.com/microsoft/TypeScript/tsc/internal/vfs/osvfs"
)

type oracleRequest struct {
	ID     string `json:"id"`
	Root   string `json:"root"`
	Config string `json:"config"`
}

type oracleResponse struct {
	ID    string   `json:"id"`
	Error string   `json:"error"`
	Lines []string `json:"lines"`
}

func main() {
	var requests []oracleRequest
	if err := json.NewDecoder(os.Stdin).Decode(&requests); err != nil {
		fatal("decode requests: %v", err)
	}

	responses := make([]oracleResponse, 0, len(requests))
	for _, request := range requests {
		responses = append(responses, run(request))
	}

	encoder := json.NewEncoder(os.Stdout)
	encoder.SetEscapeHTML(false)
	if err := encoder.Encode(responses); err != nil {
		fatal("encode responses: %v", err)
	}
}

func run(request oracleRequest) (result oracleResponse) {
	result.ID = request.ID
	result.Lines = []string{}
	defer func() {
		if recovered := recover(); recovered != nil {
			result.Error = fmt.Sprintf("panic: %v", recovered)
		}
	}()

	rootText := strings.TrimRight(strings.ReplaceAll(request.Root, "\\", "/"), "/")
	rootDirectory := tspath.RootedDirectoryPathFromAbsolute(rootText)
	configFileName := rootDirectory.ResolveFile(request.Config)
	fs := bundled.WrapFS(osvfs.FS())
	parsed, _ := tsoptions.GetParsedCommandLineOfConfigFile(
		configFileName,
		nil,
		nil,
		tsoptions.NewDefaultParseConfigHost(fs),
		nil,
	)
	if parsed == nil {
		result.Error = "config"
		return result
	}

	host := compiler.NewCompilerHost(fs, bundled.LibPath(), nil, nil, nil)
	program, err := compiler.NewProgram(context.Background(), compiler.ProgramOptions{
		ProgramConfig: compiler.ProgramConfig{
			Config:         parsed,
			SingleThreaded: core.TSTrue,
		},
		ProgramHosts: compiler.ProgramHosts{Host: host},
	})
	if err != nil {
		result.Error = "program: " + err.Error()
		return result
	}

	file := program.GetSourceFile(rootDirectory.ResolveFile("src/main.ts"))
	if file == nil {
		result.Error = "missing source file"
		return result
	}

	ctx := context.Background()
	syntax := program.GetSyntacticDiagnostics(ctx, file)
	if len(syntax) > 0 {
		emit(&result.Lines, "status", "syntax")
		emitDiagnostics(&result.Lines, syntax)
		return result
	}

	semantic := program.GetSemanticDiagnostics(ctx, file)
	if len(semantic) > 0 {
		emit(&result.Lines, "status", "semantic")
		emitDiagnostics(&result.Lines, semantic)
		return result
	}

	emit(&result.Lines, "status", "success")
	emitDiagnostics(&result.Lines, semantic)
	return result
}

func emitDiagnostics(lines *[]string, diagnostics []*ast.Diagnostic) {
	emitInt(lines, "diagnostics.count", len(diagnostics))
	for index, diagnostic := range diagnostics {
		prefix := "diagnostic." + strconv.Itoa(index)
		emitInt(lines, prefix+".code", int(diagnostic.Code()))
		emitInt(lines, prefix+".category", int(diagnostic.Category()))
		emitInt(lines, prefix+".pos", diagnostic.Pos())
		emitInt(lines, prefix+".end", diagnostic.End())
		emit(lines, prefix+".message", diagnostic.String())
		related := diagnostic.RelatedInformation()
		emitInt(lines, prefix+".related.count", len(related))
		for relatedIndex, item := range related {
			relatedPrefix := prefix + ".related." + strconv.Itoa(relatedIndex)
			emitInt(lines, relatedPrefix+".code", int(item.Code()))
			emitInt(lines, relatedPrefix+".category", int(item.Category()))
			emitInt(lines, relatedPrefix+".pos", item.Pos())
			emitInt(lines, relatedPrefix+".end", item.End())
			emit(lines, relatedPrefix+".message", item.String())
		}
	}
}

func escape(value string) string {
	value = strings.ReplaceAll(value, "\\", "\\\\")
	value = strings.ReplaceAll(value, "\r", `\r`)
	value = strings.ReplaceAll(value, "\n", `\n`)
	return strings.ReplaceAll(value, "\t", `\t`)
}

func emit(lines *[]string, key string, value string) {
	*lines = append(*lines, key+"\t"+escape(value))
}

func emitInt(lines *[]string, key string, value int) {
	*lines = append(*lines, key+"\t"+strconv.Itoa(value))
}

func fatal(format string, args ...any) {
	fmt.Fprintf(os.Stderr, format+"\n", args...)
	os.Exit(2)
}
