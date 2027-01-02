// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/compiler/program.go, checker/checker.go, and ast/diagnostic.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: independent in-memory real-Program oracle used only by
// CheckNamesVerifier to compare missing-name diagnostics against the read-only Go source.

package main

import (
	"context"
	"encoding/json"
	"fmt"
	"os"
	"strconv"
	"time"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/compiler"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/tsoptions"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
	"github.com/microsoft/TypeScript/tsc/internal/vfs/vfstest"
)

const (
	diagnosticSourceFileName = "/__checknames__/src/main.ts"
	diagnosticConfigFileName = "/__checknames__/src/main.ts.tscsconfig.json"
	diagnosticTimeout        = 30 * time.Second
	diagnosticConfigText     = "{\n" +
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

type diagnosticFixture struct {
	ID     string `json:"id"`
	Source string `json:"source"`
}

func runTSDiagnosticOracle(path string) []string {
	data, err := os.ReadFile(path)
	if err != nil {
		panic(fmt.Sprintf("read diagnostic fixtures: %v", err))
	}
	var fixtures []diagnosticFixture
	if err := json.Unmarshal(data, &fixtures); err != nil {
		panic(fmt.Sprintf("decode diagnostic fixtures: %v", err))
	}

	lines := make([]string, 0, len(fixtures)*8)
	for _, fixture := range fixtures {
		lines = append(lines, runDiagnosticFixture(fixture)...)
	}
	return lines
}

func runDiagnosticFixture(fixture diagnosticFixture) (lines []string) {
	prefix := "diag." + fixture.ID
	lines = append(lines, prefix+".status\tunsupported")
	lines = append(lines, prefix+".count\t0")
	defer func() {
		if recovered := recover(); recovered != nil {
			lines = []string{
				prefix + ".status\tunsupported",
				prefix + ".count\t0",
				prefix + ".error\t" + encodeDiagnosticText(fmt.Sprintf("panic: %v", recovered)),
			}
		}
	}()

	fs := vfstest.FromMap(map[string]any{
		diagnosticConfigFileName: diagnosticConfigText,
		diagnosticSourceFileName: fixture.Source,
	}, tspath.CaseSensitive)
	parsed, readErrors := tsoptions.GetParsedCommandLineOfConfigFile(
		tspath.RootedFilePath(diagnosticConfigFileName),
		nil,
		nil,
		tsoptions.NewDefaultParseConfigHost(fs),
		nil,
	)
	if parsed == nil || len(readErrors) != 0 {
		return diagnosticErrorLines(prefix, fmt.Sprintf("configuration: %v", readErrors))
	}
	if configDiagnostics := parsed.GetConfigFileParsingDiagnostics(); len(configDiagnostics) != 0 {
		return diagnosticErrorLines(prefix, "configuration diagnostics: "+configDiagnostics[0].String())
	}

	ctx, cancel := context.WithTimeout(context.Background(), diagnosticTimeout)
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
		return diagnosticErrorLines(prefix, "program: "+err.Error())
	}

	file := program.GetSourceFile(tspath.RootedFilePath(diagnosticSourceFileName))
	if file == nil {
		return diagnosticErrorLines(prefix, "program did not load the in-memory source file")
	}
	syntax := program.GetSyntacticDiagnostics(ctx, file)
	if err := ctx.Err(); err != nil {
		return diagnosticErrorLines(prefix, "syntactic diagnostics: "+err.Error())
	}
	if len(syntax) != 0 {
		return diagnosticLines(prefix, "syntax", syntax)
	}
	semantic := program.GetSemanticDiagnostics(ctx, file)
	if err := ctx.Err(); err != nil {
		return diagnosticErrorLines(prefix, "semantic diagnostics: "+err.Error())
	}
	if len(semantic) != 0 {
		return diagnosticLines(prefix, "semantic", semantic)
	}
	return []string{prefix + ".status\tsuccess", prefix + ".count\t0"}
}

func diagnosticErrorLines(prefix string, message string) []string {
	return []string{
		prefix + ".status\tunsupported",
		prefix + ".count\t0",
		prefix + ".error\t" + encodeDiagnosticText(message),
	}
}

func diagnosticLines(prefix string, status string, diagnostics []*ast.Diagnostic) []string {
	converted := make([]*ast.Diagnostic, 0, len(diagnostics))
	for _, diagnostic := range diagnostics {
		if diagnostic != nil {
			converted = append(converted, diagnostic)
		}
	}
	lines := []string{
		prefix + ".status\t" + status,
		prefix + ".count\t" + strconv.Itoa(len(converted)),
	}
	for index, diagnostic := range converted {
		itemPrefix := prefix + "." + strconv.Itoa(index)
		lines = append(lines, diagnosticFieldLines(itemPrefix, diagnostic)...)
		related := diagnostic.RelatedInformation()
		relatedCount := 0
		for _, item := range related {
			if item != nil {
				relatedCount++
			}
		}
		lines = append(lines, itemPrefix+".related.count\t"+strconv.Itoa(relatedCount))
		relatedIndex := 0
		for _, item := range related {
			if item == nil {
				continue
			}
			lines = append(lines,
				diagnosticFieldLines(itemPrefix+".related."+strconv.Itoa(relatedIndex), item)...)
			relatedIndex++
		}
	}
	return lines
}

func diagnosticFieldLines(prefix string, diagnostic *ast.Diagnostic) []string {
	return []string{
		prefix + ".code\t" + strconv.Itoa(int(diagnostic.Code())),
		prefix + ".category\t" + strconv.Itoa(int(diagnostic.Category())),
		prefix + ".pos\t" + strconv.Itoa(diagnostic.Pos()),
		prefix + ".end\t" + strconv.Itoa(diagnostic.End()),
		prefix + ".message\t" + encodeDiagnosticText(diagnostic.String()),
	}
}

func encodeDiagnosticText(value string) string {
	result := make([]byte, 0, len(value))
	const hex = "0123456789ABCDEF"
	for index := 0; index < len(value); index++ {
		item := value[index]
		if item >= 0x20 && item <= 0x7E && item != '~' {
			result = append(result, item)
		} else {
			result = append(result, '~', hex[item>>4], hex[item&0x0F])
		}
	}
	return string(result)
}
