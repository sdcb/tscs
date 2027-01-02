// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Real upstream Go checker oracle for external module augmentation facts.

package main

import (
	"context"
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
	"github.com/microsoft/TypeScript/tsc/internal/tsoptions"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
	"github.com/microsoft/TypeScript/tsc/internal/vfs/osvfs"
)

type observation struct {
	ID         string
	Kind       string
	File       string
	Name       string
	Occurrence int
}

type caseRequest struct {
	ID           string
	Root         string
	Observations []observation
}

func main() {
	fixtureRoot := ""
	args := os.Args[1:]
	for index := 0; index < len(args); index++ {
		if args[index] == "--fixture-root" && index+1 < len(args) {
			fixtureRoot = args[index+1]
			index++
			continue
		}
		panic("usage: augmentation oracle --fixture-root <directory>")
	}
	if fixtureRoot == "" {
		panic("missing --fixture-root")
	}
	absFixtureRoot, err := filepath.Abs(fixtureRoot)
	if err != nil {
		panic(err)
	}
	data, err := os.ReadFile(filepath.Join(absFixtureRoot, "oracle-cases.json"))
	if err != nil {
		panic(err)
	}
	var cases []caseRequest
	if err := json.Unmarshal(data, &cases); err != nil {
		panic(err)
	}

	for _, request := range cases {
		runCase(absFixtureRoot, request)
	}
}

func runCase(fixtureRoot string, request caseRequest) {
	root := filepath.Join(fixtureRoot, filepath.FromSlash(request.Root))
	defer func() {
		if recovered := recover(); recovered != nil {
			emit(request.ID, "ERROR", fmt.Sprintf("%T: %s", recovered, normalize(fmt.Sprintf("%v", recovered), root)))
		}
	}()

	rootText := strings.TrimRight(tspath.NormalizeSlashes(root), "/")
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
		panic(fmt.Sprintf("config parse failed: %v", readErrors))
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
		panic(err)
	}
	c, _ := checker.NewChecker(program, nil)
	emit(request.ID, "checker.created", "true")

	diagnostics := checker.TSCSGetAugmentationDiagnostics(c)
	emit(request.ID, "diagnostic.count", fmt.Sprintf("%d", len(diagnostics)))
	for index, diagnostic := range diagnostics {
		emit(request.ID, fmt.Sprintf("diagnostic.%d", index), describeDiagnostic(diagnostic, rootText))
	}

	for _, item := range request.Observations {
		symbol := resolveObservedSymbol(program, rootDirectory, item)
		emitSymbol(c, request.ID, "observation."+item.ID, symbol, rootText)
	}
}

func resolveObservedSymbol(
	program *compiler.Program,
	rootDirectory tspath.RootedDirectoryPath,
	item observation,
) *ast.Symbol {
	file := program.GetSourceFile(rootDirectory.ResolveFile(item.File))
	if file == nil {
		panic("observed source file was not loaded: " + item.File)
	}
	if item.Kind == "sourceFile" {
		return file.Symbol
	}
	if item.Kind != "moduleDeclaration" {
		panic("unknown observation kind: " + item.Kind)
	}
	var found *ast.Node
	occurrence := 0
	var visit func(*ast.Node) bool
	visit = func(node *ast.Node) bool {
		if node.Kind == ast.KindModuleDeclaration && node.Name() != nil && node.Name().Text() == item.Name {
			if occurrence == item.Occurrence {
				found = node
				return true
			}
			occurrence++
		}
		return node.ForEachChild(visit)
	}
	file.AsNode().ForEachChild(visit)
	if found == nil {
		panic("module declaration observation was not found: " + item.File + " " + item.Name)
	}
	return found.Symbol()
}

func emitSymbol(c *checker.Checker, caseID string, key string, symbol *ast.Symbol, root string) {
	merged := c.GetMergedSymbol(symbol)
	emit(caseID, key+".symbol", describeSymbol(merged, root))
	if merged == nil {
		emit(caseID, key+".export.count", "0")
		return
	}
	exports := c.GetExportsOfModule(merged)
	emit(caseID, key+".export.count", fmt.Sprintf("%d", len(exports)))
	for index, exportSymbol := range exports {
		emit(caseID, fmt.Sprintf("%s.export.%d", key, index), describeSymbol(c.GetMergedSymbol(exportSymbol), root))
	}
}

func describeSymbol(symbol *ast.Symbol, root string) string {
	if symbol == nil {
		return "nil"
	}
	parent := "-"
	if symbol.Parent() != nil {
		parent = fmt.Sprintf("%s:%d", escape(normalize(ast.EscapeAllInternalSymbolNames(symbol.Parent().Name()), root)), uint32(symbol.Parent().Flags()))
	}
	declarations := make([]string, 0, len(symbol.Declarations()))
	for _, node := range symbol.Declarations() {
		declarations = append(declarations, describeNode(node, root))
	}
	return fmt.Sprintf(
		"%s|%d|%d|%s|%s|%s",
		escape(normalize(ast.EscapeAllInternalSymbolNames(symbol.Name()), root)),
		uint32(symbol.Flags()),
		uint32(symbol.CheckFlags()),
		parent,
		strings.Join(declarations, "|"),
		describeNode(symbol.ValueDeclaration(), root),
	)
}

func describeNode(node *ast.Node, root string) string {
	if node == nil {
		return "-"
	}
	fileName := "<none>"
	if file := ast.GetSourceFileOfNode(node); file != nil {
		fileName = normalize(file.FileName().AsString(), root)
	}
	return fmt.Sprintf("%s:%d:%d:%d", fileName, int(node.Kind), node.Pos(), node.End())
}

func describeDiagnostic(diagnostic *ast.Diagnostic, root string) string {
	fileName := "-"
	if diagnostic.File() != nil {
		fileName = normalize(diagnostic.File().FileName().AsString(), root)
	}
	args := "-"
	if len(diagnostic.MessageArgs()) != 0 {
		parts := make([]string, 0, len(diagnostic.MessageArgs()))
		for _, value := range diagnostic.MessageArgs() {
			parts = append(parts, escape(normalize(value, root)))
		}
		args = strings.Join(parts, ",")
	}
	related := "-"
	if len(diagnostic.RelatedInformation()) != 0 {
		parts := make([]string, 0, len(diagnostic.RelatedInformation()))
		for _, value := range diagnostic.RelatedInformation() {
			relatedFile := "-"
			if value.File() != nil {
				relatedFile = normalize(value.File().FileName().AsString(), root)
			}
			parts = append(parts, fmt.Sprintf("%s|%d|%d|%d", relatedFile, value.Pos(), value.Len(), value.Code()))
		}
		related = strings.Join(parts, ";")
	}
	return fmt.Sprintf(
		"%s|%d|%d|%d|%d|%s|%s|%s",
		fileName,
		diagnostic.Pos(),
		diagnostic.Len(),
		diagnostic.Code(),
		int(diagnostic.Category()),
		escape(string(diagnostic.MessageKey())),
		args,
		related,
	)
}

func emit(caseID, key, value string) {
	fmt.Printf("%s\t%s\t%s\n", caseID, key, value)
}

func escape(value string) string {
	value = strings.ReplaceAll(value, "\\", "\\\\")
	value = strings.ReplaceAll(value, "\t", "\\t")
	value = strings.ReplaceAll(value, "\n", "\\n")
	return strings.ReplaceAll(value, "\r", "\\r")
}

func normalize(value string, root string) string {
	value = strings.ReplaceAll(value, "\\", "/")
	root = strings.TrimRight(strings.ReplaceAll(root, "\\", "/"), "/")
	if root == "" {
		return value
	}
	for {
		index := strings.Index(strings.ToLower(value), strings.ToLower(root))
		if index < 0 {
			return value
		}
		value = value[:index] + "<ROOT>" + value[index+len(root):]
	}
}
