// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/compiler/program.go,
// .reference/TypeScript/tsc/internal/checker/checker.go, and
// .reference/TypeScript/tsc/internal/scanner/scanner.go.
// Apache-2.0 modifications: offline oracle that runs real Go Program syntax
// and semantic diagnostics for strict noLib single-file checker fixtures.

package main

import (
	"context"
	"encoding/json"
	"fmt"
	"os"
	"strings"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/bundled"
	"github.com/microsoft/TypeScript/tsc/internal/compiler"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/scanner"
	"github.com/microsoft/TypeScript/tsc/internal/tsoptions"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
	"github.com/microsoft/TypeScript/tsc/internal/vfs/osvfs"
)

type oracleRequest struct {
	ID       string `json:"id"`
	Root     string `json:"root"`
	FileName string `json:"fileName"`
}

type oracleRelated struct {
	Code      int    `json:"code"`
	Category  string `json:"category"`
	Pos       int    `json:"pos"`
	End       int    `json:"end"`
	Line      int    `json:"line"`
	Character int    `json:"character"`
	Message   string `json:"message"`
}

type oracleDiagnostic struct {
	Code      int             `json:"code"`
	Category  string          `json:"category"`
	Pos       int             `json:"pos"`
	End       int             `json:"end"`
	Line      int             `json:"line"`
	Character int             `json:"character"`
	Message   string          `json:"message"`
	Related   []oracleRelated `json:"related"`
}

type oracleResponse struct {
	ID          string             `json:"id"`
	Status      string             `json:"status"`
	Error       string             `json:"error"`
	Diagnostics []oracleDiagnostic `json:"diagnostics"`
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
	result.Diagnostics = []oracleDiagnostic{}
	defer func() {
		if recovered := recover(); recovered != nil {
			result.Error = fmt.Sprintf("panic: %v", recovered)
		}
	}()

	rootText := strings.TrimRight(strings.ReplaceAll(request.Root, "\\", "/"), "/")
	rootDirectory := tspath.RootedDirectoryPathFromAbsolute(rootText)
	configFileName := rootDirectory.ResolveFile("tsconfig.json")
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

	file := program.GetSourceFile(rootDirectory.ResolveFile(request.FileName))
	if file == nil {
		result.Error = "missing source file"
		return result
	}

	ctx := context.Background()
	syntax := program.GetSyntacticDiagnostics(ctx, file)
	if len(syntax) > 0 {
		result.Status = "syntax"
		result.Diagnostics = convertDiagnostics(file, syntax)
		return result
	}

	semantic := program.GetSemanticDiagnostics(ctx, file)
	if len(semantic) > 0 {
		result.Status = "semantic"
		result.Diagnostics = convertDiagnostics(file, semantic)
		return result
	}

	result.Status = "success"
	return result
}

func convertDiagnostics(file *ast.SourceFile, diagnostics []*ast.Diagnostic) []oracleDiagnostic {
	result := make([]oracleDiagnostic, 0, len(diagnostics))
	for _, diagnostic := range diagnostics {
		line, character := scanner.GetECMALineAndUTF16CharacterOfPosition(file, diagnostic.Pos())
		related := make([]oracleRelated, 0, len(diagnostic.RelatedInformation()))
		for _, item := range diagnostic.RelatedInformation() {
			itemFile := item.File()
			if itemFile == nil {
				itemFile = file
			}
			relLine, relCharacter := scanner.GetECMALineAndUTF16CharacterOfPosition(itemFile, item.Pos())
			related = append(related, oracleRelated{
				Code:      int(item.Code()),
				Category:  item.Category().Name(),
				Pos:       item.Pos(),
				End:       item.End(),
				Line:      relLine,
				Character: int(relCharacter),
				Message:   item.String(),
			})
		}
		result = append(result, oracleDiagnostic{
			Code:      int(diagnostic.Code()),
			Category:  diagnostic.Category().Name(),
			Pos:       diagnostic.Pos(),
			End:       diagnostic.End(),
			Line:      line,
			Character: int(character),
			Message:   diagnostic.String(),
			Related:   related,
		})
	}
	return result
}

func fatal(format string, args ...any) {
	fmt.Fprintf(os.Stderr, format+"\n", args...)
	os.Exit(2)
}
