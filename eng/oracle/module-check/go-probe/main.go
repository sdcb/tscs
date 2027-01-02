// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/compiler/program.go,
// .reference/TypeScript/tsc/internal/checker/checker.go, and
// .reference/TypeScript/tsc/internal/ast/diagnostic.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: measures the real upstream Go Program and Checker
// and invokes each declaration-specific module-check entry point independently
// on every import/export declaration node in the locked Vue and Hono Programs.

package main

import (
	"context"
	"crypto/sha256"
	"encoding/hex"
	"encoding/json"
	"fmt"
	"os"
	"path/filepath"
	"strings"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/bundled"
	"github.com/microsoft/TypeScript/tsc/internal/checker"
	"github.com/microsoft/TypeScript/tsc/internal/compiler"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/diagnostics"
	"github.com/microsoft/TypeScript/tsc/internal/tsoptions"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
	"github.com/microsoft/TypeScript/tsc/internal/vfs/osvfs"
)

const (
	schemaVersion   = 1
	reportKind      = "tscs-module-check-go-observation"
	upstreamVersion = "7.1.2"
	upstreamCommit  = "715a8bf8d11b6ffac48be74167ea8caefa09e7a7"
	scope           = "module-declaration-nodes-only"
)

var nodeKindNames = []string{
	"ImportDeclaration",
	"JSImportDeclaration",
	"ExportDeclaration",
	"ExportAssignment",
}

var entryPointNames = []string{
	"checkImportDeclaration",
	"checkExportDeclaration",
	"checkExportAssignment",
}

type probeRequest struct {
	VueRoot  string
	HonoRoot string
	Output   string
}

type upstreamIdentity struct {
	Version string `json:"version"`
	Commit  string `json:"commit"`
}

type measurementIdentity struct {
	Language                   string   `json:"language"`
	FullProgram                bool     `json:"fullProgram"`
	ProgramComplete            bool     `json:"programComplete"`
	PerNodeIsolatedDiagnostics bool     `json:"perNodeIsolatedDiagnostics"`
	Scope                      string   `json:"scope"`
	PositionUnit               string   `json:"positionUnit"`
	TextRange                  string   `json:"textRange"`
	NodeKinds                  []string `json:"nodeKinds"`
	EntryPoints                []string `json:"entryPoints"`
}

type observationReport struct {
	SchemaVersion int                 `json:"schemaVersion"`
	Kind          string              `json:"kind"`
	Upstream      upstreamIdentity    `json:"upstream"`
	Measurement   measurementIdentity `json:"measurement"`
	Corpora       []corpusObservation `json:"corpora"`
}

type corpusObservation struct {
	Label            string              `json:"label"`
	ConfigSha256     string              `json:"configSha256"`
	ProgramFileCount int                 `json:"programFileCount"`
	NodeCount        int                 `json:"nodeCount"`
	Nodes            []nodeObservation   `json:"nodes"`
	Failure          *failureObservation `json:"failure"`
}

type nodeObservation struct {
	Ordinal     int                     `json:"ordinal"`
	File        string                  `json:"file"`
	Pos         int                     `json:"pos"`
	End         int                     `json:"end"`
	Kind        int                     `json:"kind"`
	KindName    string                  `json:"kindName"`
	Method      string                  `json:"method"`
	Status      string                  `json:"status"`
	Diagnostics []diagnosticObservation `json:"diagnostics"`
	Failure     *failureObservation     `json:"failure"`
}

type diagnosticObservation struct {
	File               string                  `json:"file"`
	Pos                int                     `json:"pos"`
	End                int                     `json:"end"`
	Len                int                     `json:"len"`
	Code               int                     `json:"code"`
	Category           int                     `json:"category"`
	Source             string                  `json:"source"`
	MessageKey         string                  `json:"messageKey"`
	MessageArgs        []string                `json:"messageArgs"`
	MessageChain       []diagnosticObservation `json:"messageChain"`
	RelatedInformation []diagnosticObservation `json:"relatedInformation"`
	ReportsUnnecessary bool                    `json:"reportsUnnecessary"`
	ReportsDeprecated  bool                    `json:"reportsDeprecated"`
	SkippedOnNoEmit    bool                    `json:"skippedOnNoEmit"`
}

type failureObservation struct {
	Stage          string `json:"stage"`
	Classification string `json:"classification"`
	ExceptionType  string `json:"exceptionType"`
	Method         string `json:"method"`
	SourceFile     string `json:"sourceFile"`
	Line           *int   `json:"line"`
	Message        string `json:"message"`
}

type targetNode struct {
	node   *ast.Node
	method string
}

func main() {
	request, ok := parseArguments(os.Args[1:])
	if !ok {
		os.Exit(2)
	}

	report := observationReport{
		SchemaVersion: schemaVersion,
		Kind:          reportKind,
		Upstream: upstreamIdentity{
			Version: upstreamVersion,
			Commit:  upstreamCommit,
		},
		Measurement: measurementIdentity{
			Language:                   "go",
			FullProgram:                true,
			ProgramComplete:            false,
			PerNodeIsolatedDiagnostics: true,
			Scope:                      scope,
			PositionUnit:               "utf8-byte-offset",
			TextRange:                  "half-open",
			NodeKinds:                  nodeKindNames,
			EntryPoints:                entryPointNames,
		},
		Corpora: []corpusObservation{
			runCorpusSafe("vue", request.VueRoot),
			runCorpusSafe("hono", request.HonoRoot),
		},
	}

	if err := os.MkdirAll(filepath.Dir(request.Output), 0o755); err != nil {
		fatal("create output directory: %v", err)
	}
	file, err := os.Create(request.Output)
	if err != nil {
		fatal("create output: %v", err)
	}
	encoder := json.NewEncoder(file)
	encoder.SetEscapeHTML(false)
	if err := encoder.Encode(report); err != nil {
		_ = file.Close()
		fatal("encode output: %v", err)
	}
	if err := file.Close(); err != nil {
		fatal("close output: %v", err)
	}

	totalNodes := 0
	for _, corpus := range report.Corpora {
		totalNodes += corpus.NodeCount
	}
	fmt.Printf("MODULE_CHECK_GO_MEASURED corpora=2 nodes=%d\n", totalNodes)
}

func parseArguments(args []string) (probeRequest, bool) {
	var request probeRequest
	for index := 0; index < len(args); index++ {
		if index+1 >= len(args) {
			return request, usage("missing value for " + args[index])
		}
		name := args[index]
		value := args[index+1]
		index++
		switch name {
		case "--vue-root":
			request.VueRoot = value
		case "--hono-root":
			request.HonoRoot = value
		case "--output":
			request.Output = value
		default:
			return request, usage("unknown argument " + name)
		}
	}
	if strings.TrimSpace(request.VueRoot) == "" ||
		strings.TrimSpace(request.HonoRoot) == "" ||
		strings.TrimSpace(request.Output) == "" {
		return request, usage("--vue-root, --hono-root, and --output are required")
	}
	return request, true
}

func usage(message string) bool {
	fmt.Fprintln(os.Stderr, message)
	fmt.Fprintln(os.Stderr, "Usage: module-check-go-probe --vue-root <root> --hono-root <root> --output <report.json>")
	return false
}

func runCorpusSafe(label string, root string) (result corpusObservation) {
	result = corpusObservation{Label: label, Nodes: []nodeObservation{}}
	defer func() {
		if recovered := recover(); recovered != nil {
			result.Nodes = []nodeObservation{}
			result.NodeCount = 0
			result.Failure = &failureObservation{
				Stage:          "programSetup",
				Classification: "go_panic",
				ExceptionType:  "panic",
				Method:         "module-check-go-probe",
				Message:        normalizeText(fmt.Sprint(recovered), root),
			}
		}
	}()
	return runCorpus(label, root)
}

func runCorpus(label string, root string) corpusObservation {
	rootText := strings.TrimRight(strings.ReplaceAll(root, `\`, "/"), "/")
	configDiskPath := filepath.Join(filepath.FromSlash(rootText), "tsconfig.json")
	configBytes, err := os.ReadFile(configDiskPath)
	if err != nil {
		panic(fmt.Sprintf("read tsconfig: %v", err))
	}
	configSum := sha256.Sum256(configBytes)
	configSha256 := hex.EncodeToString(configSum[:])

	rootDirectory := tspath.RootedDirectoryPathFromAbsolute(rootText)
	fs := bundled.WrapFS(osvfs.FS())
	parsed, readErrors := tsoptions.GetParsedCommandLineOfConfigFile(
		rootDirectory.ResolveFile("tsconfig.json"),
		nil,
		nil,
		tsoptions.NewDefaultParseConfigHost(fs),
		nil,
	)
	if parsed == nil {
		panic(fmt.Sprintf("parse tsconfig: %v", readErrors))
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
		panic(fmt.Sprintf("create program: %v", err))
	}
	c, _ := checker.NewChecker(program, nil)
	files := program.SourceFiles()

	var targets []targetNode
	var visit func(*ast.Node) bool
	visit = func(node *ast.Node) bool {
		if method := entryPointForKind(node.Kind); method != "" {
			targets = append(targets, targetNode{node: node, method: method})
		}
		return node.ForEachChild(visit)
	}
	for _, file := range files {
		if file.Statements == nil {
			continue
		}
		for _, statement := range file.Statements.Nodes {
			visit(statement)
		}
	}

	nodes := make([]nodeObservation, len(targets))
	for index, target := range targets {
		node := target.node
		diagnosticValues, failure := evaluateNode(c, node, rootText)
		status := "checked"
		if failure != nil {
			status = "unexpected_error"
		}
		fileName := ""
		if file := ast.GetSourceFileOfNode(node); file != nil {
			fileName = normalizePath(file.FileName().AsString(), rootText)
		}
		nodes[index] = nodeObservation{
			Ordinal:     index,
			File:        fileName,
			Pos:         node.Pos(),
			End:         node.End(),
			Kind:        int(node.Kind),
			KindName:    canonicalKindName(node.Kind),
			Method:      target.method,
			Status:      status,
			Diagnostics: diagnosticValues,
			Failure:     failure,
		}
	}

	return corpusObservation{
		Label:            label,
		ConfigSha256:     configSha256,
		ProgramFileCount: len(files),
		NodeCount:        len(nodes),
		Nodes:            nodes,
	}
}

func evaluateNode(c *checker.Checker, node *ast.Node, root string) (values []diagnosticObservation, failure *failureObservation) {
	values = []diagnosticObservation{}
	defer func() {
		if recovered := recover(); recovered != nil {
			values = []diagnosticObservation{}
			failure = &failureObservation{
				Stage:          "nodeCheck",
				Classification: "go_panic",
				ExceptionType:  "panic",
				Method:         "checker.TSCSCheckModuleNode",
				Message:        normalizeText(fmt.Sprint(recovered), root),
			}
		}
	}()
	raw := checker.TSCSCheckModuleNode(c, node)
	return describeDiagnostics(raw, root), nil
}

func entryPointForKind(kind ast.Kind) string {
	switch kind {
	case ast.KindImportDeclaration, ast.KindJSImportDeclaration:
		return "checkImportDeclaration"
	case ast.KindExportDeclaration:
		return "checkExportDeclaration"
	case ast.KindExportAssignment:
		return "checkExportAssignment"
	default:
		return ""
	}
}

func canonicalKindName(kind ast.Kind) string {
	switch kind {
	case ast.KindImportDeclaration:
		return "ImportDeclaration"
	case ast.KindJSImportDeclaration:
		return "JSImportDeclaration"
	case ast.KindExportDeclaration:
		return "ExportDeclaration"
	case ast.KindExportAssignment:
		return "ExportAssignment"
	default:
		return kind.String()
	}
}

func describeDiagnostics(values []*ast.Diagnostic, root string) []diagnosticObservation {
	result := make([]diagnosticObservation, 0, len(values))
	for _, value := range values {
		if value != nil {
			result = append(result, describeDiagnostic(value, root))
		}
	}
	return result
}

func describeDiagnostic(value *ast.Diagnostic, root string) diagnosticObservation {
	fileName := ""
	if file := value.File(); file != nil {
		fileName = normalizePath(file.FileName().AsString(), root)
	}
	args := make([]string, 0, len(value.MessageArgs()))
	for _, arg := range value.MessageArgs() {
		args = append(args, normalizeArgument(arg, root))
	}
	return diagnosticObservation{
		File:               fileName,
		Pos:                value.Pos(),
		End:                value.End(),
		Len:                value.Len(),
		Code:               int(value.Code()),
		Category:           int(value.Category()),
		Source:             normalizeText(value.Source(), root),
		MessageKey:         string(diagnostics.Key(value.MessageKey())),
		MessageArgs:        args,
		MessageChain:       describeDiagnostics(value.MessageChain(), root),
		RelatedInformation: describeDiagnostics(value.RelatedInformation(), root),
		ReportsUnnecessary: value.ReportsUnnecessary(),
		ReportsDeprecated:  value.ReportsDeprecated(),
		SkippedOnNoEmit:    value.SkippedOnNoEmit(),
	}
}

func normalizeArgument(value string, root string) string {
	if isRootedPath(value) {
		return normalizePath(value, root)
	}
	return normalizeText(value, root)
}

func isRootedPath(value string) bool {
	return strings.HasPrefix(value, "/") || (len(value) >= 2 && value[1] == ':')
}

func normalizePath(value string, root string) string {
	value = strings.ReplaceAll(value, `\`, "/")
	if value == "" || strings.HasPrefix(value, "bundled:///") {
		return value
	}
	normalizedRoot := strings.TrimRight(strings.ReplaceAll(root, `\`, "/"), "/")
	if normalizedRoot != "" {
		if strings.EqualFold(value, normalizedRoot) {
			return "<ROOT>"
		}
		if len(value) > len(normalizedRoot) && strings.EqualFold(value[:len(normalizedRoot)], normalizedRoot) && value[len(normalizedRoot)] == '/' {
			return "<ROOT>" + value[len(normalizedRoot):]
		}
	}
	if !isRootedPath(value) {
		return value
	}
	sum := sha256.Sum256([]byte(strings.ToLower(value)))
	digest := hex.EncodeToString(sum[:])[:16]
	basename := value
	if slash := strings.LastIndex(basename, "/"); slash >= 0 {
		basename = basename[slash+1:]
	}
	if basename == "" {
		return "<EXTERNAL#" + digest + ">"
	}
	return "<EXTERNAL#" + digest + ">/" + basename
}

func normalizeText(value string, root string) string {
	value = strings.ReplaceAll(value, `\`, "/")
	normalizedRoot := strings.TrimRight(strings.ReplaceAll(root, `\`, "/"), "/")
	if normalizedRoot == "" {
		return value
	}
	for {
		index := strings.Index(strings.ToLower(value), strings.ToLower(normalizedRoot))
		if index < 0 {
			return value
		}
		value = value[:index] + "<ROOT>" + value[index+len(normalizedRoot):]
	}
}

func fatal(format string, args ...any) {
	fmt.Fprintf(os.Stderr, format+"\n", args...)
	os.Exit(2)
}
