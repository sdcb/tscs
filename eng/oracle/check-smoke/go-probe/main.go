// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/compiler/program.go and
// .reference/TypeScript/tsc/internal/checker/checker.go.
// Apache-2.0 modifications: independent in-memory real-Program oracle for the
// check-smoke single-file semantic diagnostic comparison.

package main

import (
	"context"
	"encoding/json"
	"fmt"
	"os"
	"time"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/compiler"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/tsoptions"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
	"github.com/microsoft/TypeScript/tsc/internal/vfs/vfstest"
)

const (
	sourceFileName = "/__checksmoke__/src/main.ts"
	configFileName = "/__checksmoke__/src/main.ts.tscsconfig.json"
	requestTimeout = 30 * time.Second
	configText     = "{\n" +
		"  \"compilerOptions\": {\n" +
		"    \"noLib\": true,\n" +
		"    \"strict\": true,\n" +
		"    \"target\": \"es2022\",\n" +
		"    \"module\": \"esnext\",\n" +
		"    \"moduleResolution\": \"bundler\",\n" +
		"    \"types\": []\n" +
		"  },\n" +
		"  \"files\": [\"main.ts\"]\n" +
		"}\n"
)

type oracleRequest struct {
	ID     string `json:"id"`
	Source string `json:"source"`
}

type oracleRelatedDiagnostic struct {
	Code     int32  `json:"code"`
	Category int32  `json:"category"`
	Pos      int    `json:"pos"`
	End      int    `json:"end"`
	Message  string `json:"message"`
}

type oracleDiagnostic struct {
	Code     int32                     `json:"code"`
	Category int32                     `json:"category"`
	Pos      int                       `json:"pos"`
	End      int                       `json:"end"`
	Message  string                    `json:"message"`
	Related  []oracleRelatedDiagnostic `json:"related"`
}

type oracleResponse struct {
	ID          string             `json:"id"`
	Status      string             `json:"status"`
	Diagnostics []oracleDiagnostic `json:"diagnostics"`
	Error       string             `json:"error"`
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
	result = oracleResponse{
		ID:          request.ID,
		Status:      "error",
		Diagnostics: []oracleDiagnostic{},
	}
	defer func() {
		if recovered := recover(); recovered != nil {
			result = oracleResponse{
				ID:          request.ID,
				Status:      "error",
				Diagnostics: []oracleDiagnostic{},
				Error:       fmt.Sprintf("panic: %v", recovered),
			}
		}
	}()

	if request.ID == "" {
		result.Error = "missing request id"
		return result
	}

	fs := vfstest.FromMap(map[string]any{
		configFileName: configText,
		sourceFileName: request.Source,
	}, tspath.CaseSensitive)
	parsed, readErrors := tsoptions.GetParsedCommandLineOfConfigFile(
		tspath.RootedFilePath(configFileName),
		nil,
		nil,
		tsoptions.NewDefaultParseConfigHost(fs),
		nil,
	)
	if parsed == nil {
		result.Error = "configuration could not be read"
		if len(readErrors) != 0 && readErrors[0] != nil {
			result.Error += ": " + readErrors[0].String()
		}
		return result
	}
	if len(readErrors) != 0 {
		result.Error = "configuration parsing failed: " + readErrors[0].String()
		return result
	}
	if configDiagnostics := parsed.GetConfigFileParsingDiagnostics(); len(configDiagnostics) != 0 {
		result.Error = "configuration diagnostics: " + configDiagnostics[0].String()
		return result
	}

	ctx, cancel := context.WithTimeout(context.Background(), requestTimeout)
	defer cancel()
	host := compiler.NewCompilerHost(fs, "/", nil, nil, nil)
	program, err := compiler.NewProgram(ctx, compiler.ProgramOptions{
		ProgramConfig: compiler.ProgramConfig{
			Config:         parsed,
			SingleThreaded: core.TSTrue,
		},
		ProgramHosts: compiler.ProgramHosts{
			Host: host,
		},
	})
	if err != nil {
		result.Error = "program: " + err.Error()
		return result
	}

	file := program.GetSourceFile(tspath.RootedFilePath(sourceFileName))
	if file == nil {
		result.Error = "program did not load the in-memory source file"
		return result
	}

	syntax := program.GetSyntacticDiagnostics(ctx, file)
	if err := ctx.Err(); err != nil {
		result.Error = "syntactic diagnostics: " + err.Error()
		return result
	}
	if len(syntax) != 0 {
		result.Status = "syntax"
		result.Diagnostics = convertDiagnostics(syntax)
		return result
	}

	semantic := program.GetSemanticDiagnostics(ctx, file)
	if err := ctx.Err(); err != nil {
		result.Error = "semantic diagnostics: " + err.Error()
		return result
	}
	if len(semantic) != 0 {
		result.Status = "semantic"
		result.Diagnostics = convertDiagnostics(semantic)
		return result
	}

	result.Status = "success"
	return result
}

func convertDiagnostics(diagnostics []*ast.Diagnostic) []oracleDiagnostic {
	converted := make([]oracleDiagnostic, 0, len(diagnostics))
	for _, diagnostic := range diagnostics {
		if diagnostic == nil {
			continue
		}
		related := diagnostic.RelatedInformation()
		convertedRelated := make([]oracleRelatedDiagnostic, 0, len(related))
		for _, item := range related {
			if item == nil {
				continue
			}
			convertedRelated = append(convertedRelated, oracleRelatedDiagnostic{
				Code:     item.Code(),
				Category: int32(item.Category()),
				Pos:      item.Pos(),
				End:      item.End(),
				Message:  item.String(),
			})
		}
		converted = append(converted, oracleDiagnostic{
			Code:     diagnostic.Code(),
			Category: int32(diagnostic.Category()),
			Pos:      diagnostic.Pos(),
			End:      diagnostic.End(),
			Message:  diagnostic.String(),
			Related:  convertedRelated,
		})
	}
	return converted
}

func fatal(format string, args ...any) {
	fmt.Fprintf(os.Stderr, "check-smoke-go-probe: "+format+"\n", args...)
	os.Exit(2)
}
