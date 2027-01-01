// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Upstream sources: internal/compiler/fileInclude.go, includeprocessor.go,
// fileloader.go, and program.go. Differential oracle over the read-only Go program.

package main

import (
	"bytes"
	"context"
	"encoding/json"
	"fmt"
	"os"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/compiler"
	"github.com/microsoft/TypeScript/tsc/internal/locale"
	"github.com/microsoft/TypeScript/tsc/internal/tsoptions"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
	"github.com/microsoft/TypeScript/tsc/internal/vfs/vfstest"
)

const fixtureRoot = "/项目/src"

type oracleDiagnostic struct {
	Code         int                `json:"code"`
	Pos          int                `json:"pos"`
	End          int                `json:"end"`
	FileName     string             `json:"fileName"`
	MessageArgs  []string           `json:"messageArgs"`
	Text         string             `json:"text"`
	MessageChain []oracleDiagnostic `json:"messageChain"`
	Related      []oracleDiagnostic `json:"related"`
}

type oracleResult struct {
	BaseExplain              string             `json:"baseExplain"`
	PackageExplain           string             `json:"packageExplain"`
	TypeReferenceDiagnostics []oracleDiagnostic `json:"typeReferenceDiagnostics"`
}

func main() {
	baseExplain := explain(baseFiles(), fixtureRoot+"/index.ts")
	packageExplain := explain(packageFiles(), fixtureRoot+"/index.ts")
	typeReferenceDiagnostics := includeProcessorDiagnostics(missingTypeReferenceFiles(), fixtureRoot+"/index.ts")
	result := oracleResult{
		BaseExplain:              baseExplain,
		PackageExplain:           packageExplain,
		TypeReferenceDiagnostics: typeReferenceDiagnostics,
	}
	encoder := json.NewEncoder(os.Stdout)
	encoder.SetEscapeHTML(false)
	if err := encoder.Encode(result); err != nil {
		fatalf("encode oracle result: %v", err)
	}
}

func baseFiles() map[string]any {
	return map[string]any{
		fixtureRoot + "/tsconfig.json": `{"compilerOptions":{"noLib":true,"module":"commonjs"},"files":["index.ts"]}`,
		fixtureRoot + "/index.ts": "// 中文注释\r\n" +
			"/// <reference path=\"./ref.d.ts\" />\r\n" +
			"import { value } from   \"./dep\";\r\n" +
			"export const result = value;\r\n",
		fixtureRoot + "/dep.ts": "export const value = 1;\r\n",
		fixtureRoot + "/ref.d.ts": "declare const refValue: number;\r\n",
	}
}

func packageFiles() map[string]any {
	return map[string]any{
		fixtureRoot + "/tsconfig.json": `{"compilerOptions":{"noLib":true,"module":"commonjs"},"files":["index.ts"]}`,
		fixtureRoot + "/index.ts": "import { pkg } from \"pkg\";\r\nexport const result = pkg;\r\n",
		fixtureRoot + "/node_modules/pkg/package.json": `{"name":"pkg","version":"1.2.3","types":"index.d.ts"}`,
		fixtureRoot + "/node_modules/pkg/index.d.ts": "export declare const pkg: number;\r\n",
	}
}

func missingTypeReferenceFiles() map[string]any {
	return map[string]any{
		fixtureRoot + "/tsconfig.json": `{"compilerOptions":{"noLib":true,"module":"commonjs"},"files":["index.ts"]}`,
		fixtureRoot + "/index.ts": "// 中文注释\r\n" +
			"/// <reference types=\"missing\" />\r\n" +
			"export {};\r\n",
	}
}

func newProgram(files map[string]any) *compiler.Program {
	fs := vfstest.FromMap(files, tspath.CaseSensitive)
	host := compiler.NewCompilerHost(fs, "/", nil, nil, nil)
	config, diagnostics := tsoptions.GetParsedCommandLineOfConfigFile(fixtureRoot+"/tsconfig.json", nil, nil, tsoptions.NewDefaultParseConfigHost(fs), nil)
	if len(diagnostics) != 0 {
		fatalf("config parse returned %d diagnostics: %s", len(diagnostics), diagnostics[0].Localize(locale.Default))
	}
	program, err := compiler.NewProgram(context.Background(), compiler.ProgramOptions{Config: config, Host: host})
	if err != nil {
		fatalf("create program: %v", err)
	}
	return program
}

func explain(files map[string]any, fileName string) string {
	program := newProgram(files)
	if program.GetSourceFile(tspath.RootedFilePathFromNormalized(fileName)) == nil {
		fatalf("missing source file %s", fileName)
	}
	var output bytes.Buffer
	program.ExplainFiles(
		context.Background(),
		&output,
		locale.Default,
		tspath.RootedDirectoryPathFromNormalized(fixtureRoot),
	)
	return output.String()
}

func includeProcessorDiagnostics(files map[string]any, fileName string) []oracleDiagnostic {
	program := newProgram(files)
	sourceFile := program.GetSourceFile(tspath.RootedFilePathFromNormalized(fileName))
	if sourceFile == nil {
		fatalf("missing source file %s", fileName)
	}
	diagnostics := program.GetIncludeProcessorDiagnostics(sourceFile)
	result := make([]oracleDiagnostic, 0, len(diagnostics))
	for _, diagnostic := range diagnostics {
		result = append(result, snapshotDiagnostic(diagnostic))
	}
	return result
}

func snapshotDiagnostic(diagnostic *ast.Diagnostic) oracleDiagnostic {
	if diagnostic == nil {
		return oracleDiagnostic{}
	}
	fileName := ""
	if file := diagnostic.File(); file != nil {
		fileName = file.FileName().AsString()
	}
	return oracleDiagnostic{
		Code:         int(diagnostic.Code()),
		Pos:          diagnostic.Pos(),
		End:          diagnostic.End(),
		FileName:     fileName,
		MessageArgs:  diagnostic.MessageArgs(),
		Text:         diagnostic.Localize(locale.Default),
		MessageChain: snapshotDiagnostics(diagnostic.MessageChain()),
		Related:      snapshotDiagnostics(diagnostic.RelatedInformation()),
	}
}

func snapshotDiagnostics(diagnostics []*ast.Diagnostic) []oracleDiagnostic {
	if diagnostics == nil {
		return nil
	}
	result := make([]oracleDiagnostic, 0, len(diagnostics))
	for _, diagnostic := range diagnostics {
		result = append(result, snapshotDiagnostic(diagnostic))
	}
	return result
}

func fatalf(format string, arguments ...any) {
	_, _ = fmt.Fprintf(os.Stderr, format+"\n", arguments...)
	os.Exit(1)
}
