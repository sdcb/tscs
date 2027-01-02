// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/compiler/program.go and
// .reference/TypeScript/tsc/internal/checker/checker.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: runs the real upstream Program and Checker against
// the shared multi-file fixture and emits deterministic entity-name facts.

package main

import (
	"context"
	"encoding/json"
	"fmt"
	"os"
	"path/filepath"
	"strconv"
	"strings"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/bundled"
	"github.com/microsoft/TypeScript/tsc/internal/checker"
	"github.com/microsoft/TypeScript/tsc/internal/compiler"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/scanner"
	"github.com/microsoft/TypeScript/tsc/internal/tsoptions"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
	"github.com/microsoft/TypeScript/tsc/internal/vfs/osvfs"
)

type entityProbe struct {
	ID               string
	File             string
	Kind             int
	Text             string
	Occurrence       int
	Mode             string
	Meaning          uint32
	IgnoreErrors     bool
	DontResolveAlias bool
	CheckDiagnostics bool
}

func main() {
	root := ""
	args := os.Args[1:]
	for index := 0; index < len(args); index++ {
		if args[index] == "--fixture-root" && index+1 < len(args) {
			root = args[index+1]
			index++
			continue
		}
		panic("usage: CheckEntityAliasVerifier --fixture-root <directory>")
	}
	if root == "" {
		panic("missing --fixture-root")
	}
	absRoot, err := filepath.Abs(root)
	if err != nil {
		panic(err)
	}
	data, err := os.ReadFile(filepath.Join(absRoot, "probes.json"))
	if err != nil {
		panic(err)
	}
	var probes []entityProbe
	if err := json.Unmarshal(data, &probes); err != nil {
		panic(err)
	}

	rootText := strings.TrimRight(tspath.NormalizeSlashes(absRoot), "/")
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

	files := make(map[string]*ast.SourceFile)
	for _, file := range program.SourceFiles() {
		files[normalize(file.FileName().AsString(), rootText)] = file
	}

	lines := make([]string, 0, len(probes)*8)
	emit := func(key string, value any) {
		lines = append(lines, fmt.Sprintf("%s\t%v", key, value))
	}
	for _, probe := range probes {
		fileKey := normalize(rootDirectory.ResolveFile(probe.File).AsString(), rootText)
		file := files[fileKey]
		if file == nil {
			panic("source file not found: " + probe.File)
		}
		node := selectProbeNode(file.AsNode(), probe)
		if node == nil {
			panic(fmt.Sprintf("probe node not found: %s %d %s[%d]", probe.ID, probe.Kind, probe.Text, probe.Occurrence))
		}

		checker.TSCSResetDiagnostics(c)
		var symbol *ast.Symbol
		var typ *checker.Type
		switch probe.Mode {
		case "entity":
			symbol = checker.TSCSResolveEntityName(c, node, ast.SymbolFlags(probe.Meaning), probe.IgnoreErrors, probe.DontResolveAlias, nil)
		case "typeref":
			symbol = checker.TSCSResolveTypeReferenceName(c, node, ast.SymbolFlags(probe.Meaning), probe.IgnoreErrors)
		case "type":
			typ = checker.TSCSGetTypeFromTypeNode(c, node)
		case "symboltype":
			symbol = checker.TSCSResolveEntityName(c, node, ast.SymbolFlags(probe.Meaning), probe.IgnoreErrors, probe.DontResolveAlias, nil)
			if symbol != nil {
				typ = c.GetTypeOfSymbol(symbol)
			}
		default:
			panic("unknown probe mode: " + probe.Mode)
		}

		var diagnostics []*ast.Diagnostic
		if probe.CheckDiagnostics {
			diagnostics = checker.TSCSGetDiagnostics(c, file)
		}
		var typeOnly *ast.Node
		if symbol != nil {
			typeOnly = checker.TSCSGetTypeOnlyAliasDeclaration(c, symbol)
		}

		prefix := probe.ID
		if probe.Mode == "type" {
			emit(prefix+".result", "<type>")
		} else {
			emit(prefix+".result", describeSymbol(symbol, rootText))
		}
		emit(prefix+".typeOnly", describeNode(typeOnly, rootText))
		emit(prefix+".diagnostics", len(diagnostics))
		for index, diagnostic := range diagnostics {
			emit(fmt.Sprintf("%s.diag.%d", prefix, index), fmt.Sprintf(
				"%d@%d:%d|%s",
				diagnostic.Code(),
				diagnostic.Pos(),
				diagnostic.End(),
				normalize(diagnostic.String(), rootText)))
		}
		if probe.Mode == "type" {
			emit(prefix+".type.flags", checker.TSCSGetTypeFlags(typ))
			emit(prefix+".type.objectFlags", checker.TSCSGetTypeObjectFlags(typ))
			emit(prefix+".type.symbol", describeSymbol(checker.TSCSGetTypeSymbol(typ), rootText))
			emit(prefix+".type.aliasSymbol", describeSymbol(checker.TSCSGetTypeAliasSymbol(typ), rootText))
		}
	}

	for _, line := range lines {
		fmt.Println(line)
	}
}

func selectProbeNode(root *ast.Node, probe entityProbe) *ast.Node {
	seen := 0
	var found *ast.Node
	var visit func(*ast.Node) bool
	visit = func(node *ast.Node) bool {
		if int(node.Kind) == probe.Kind {
			var text string
			switch node.Kind {
			case ast.KindTypeReference:
				name := node.AsTypeReferenceNode().TypeName
				if name != nil {
					text = scanner.GetTextOfNode(name)
				}
			case ast.KindIdentifier:
				text = node.Text()
			default:
				text = scanner.GetTextOfNode(node)
			}
			if text == probe.Text {
				if seen == probe.Occurrence {
					found = node
					return true
				}
				seen++
			}
		}
		return node.ForEachChild(visit)
	}
	root.ForEachChild(visit)
	return found
}

func describeSymbol(symbol *ast.Symbol, root string) string {
	if symbol == nil {
		return "<nil>"
	}
	parent := "<nil>"
	if symbol.Parent() != nil {
		parent = escape(normalize(symbol.Parent().Name(), root)) + ":" + strconv.FormatUint(uint64(uint32(symbol.Parent().Flags())), 10)
	}
	var declarations []string
	if symbol.Declarations() != nil {
		for _, declaration := range symbol.Declarations() {
			declarations = append(declarations, describeNode(declaration, root))
		}
	}
	return fmt.Sprintf(
		"name=%s;flags=%d;checkFlags=%d;path=%s;parent=%s;decls=[%s];value=%s",
		escape(normalize(symbol.Name(), root)),
		uint32(symbol.Flags()),
		uint32(symbol.CheckFlags()),
		escape(normalize(symbolPath(symbol), root)),
		parent,
		strings.Join(declarations, "|"),
		describeNode(symbol.ValueDeclaration(), root))
}

func symbolPath(symbol *ast.Symbol) string {
	if symbol.Parent() != nil {
		return symbolPath(symbol.Parent()) + "." + symbol.Name()
	}
	return symbol.Name()
}

func describeNode(node *ast.Node, root string) string {
	if node == nil {
		return "<nil>"
	}
	file := ast.GetSourceFileOfNode(node)
	path := "<none>"
	if file != nil {
		path = normalize(file.FileName().AsString(), root)
	}
	return fmt.Sprintf("%s@%d:%d:%d", escape(path), node.Pos(), node.End(), int(node.Kind))
}

func escape(value string) string {
	value = strings.ReplaceAll(value, "\\", "\\\\")
	value = strings.ReplaceAll(value, "\t", "\\t")
	value = strings.ReplaceAll(value, "\n", "\\n")
	return strings.ReplaceAll(value, "\r", "\\r")
}

func normalize(value string, root string) string {
	value = strings.ReplaceAll(value, "\\", "/")
	root = strings.TrimRight(root, "/")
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
