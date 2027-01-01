// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/compiler/program.go and
// .reference/TypeScript/tsc/internal/checker/checker.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: runs the real upstream Program and Checker against
// the verifier's shared multi-file fixture and emits deterministic alias facts.

package main

import (
	"context"
	"encoding/json"
	"fmt"
	"os"
	"path/filepath"
	"sort"
	"strconv"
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

type aliasProbe struct {
	ID   string `json:"Id"`
	File string `json:"File"`
	Kind int    `json:"Kind"`
	Name string `json:"Name"`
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
		panic("usage: CheckAliasVerifier --fixture-root <directory>")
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
	var probes []aliasProbe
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

	lines := make([]string, 0, len(probes))
	for _, probe := range probes {
		fileKey := normalize(rootDirectory.ResolveFile(probe.File).AsString(), rootText)
		file := files[fileKey]
		if file == nil {
			panic("source file not found: " + probe.File)
		}
		node := selectNode(file.AsNode(), probe.Kind, probe.Name)
		if node == nil {
			panic(fmt.Sprintf("probe node not found: %s %d %s", probe.File, probe.Kind, probe.Name))
		}
		symbol := node.Symbol()
		if symbol == nil {
			panic("probe node has no symbol: " + probe.ID)
		}

		immediate := "<not-alias>"
		resolved := "n/a"
		typeOnly := "<nil>"
		if symbol.Flags()&ast.SymbolFlagsAlias != 0 {
			immediate = describeSymbol(checker.TSCSGetImmediateAliasedSymbol(c, symbol), rootText)
			target, ok := c.ResolveAlias(symbol)
			resolved = strconv.FormatBool(ok)
			typeOnly = describeNode(checker.TSCSGetTypeOnlyAliasDeclaration(c, symbol), rootText)
			lines = append(lines, fmt.Sprintf(
				"%s\timmediate=%s\tresolved=%s\ttarget=%s\ttypeOnly=%s\tflags=%d",
				probe.ID,
				immediate,
				resolved,
				describeSymbol(target, rootText),
				typeOnly,
				uint32(checker.TSCSGetSymbolFlags(c, symbol))))
		} else {
			lines = append(lines, fmt.Sprintf(
				"%s\timmediate=%s\tresolved=%s\ttarget=%s\ttypeOnly=%s\tflags=%d",
				probe.ID,
				immediate,
				resolved,
				describeSymbol(symbol, rootText),
				typeOnly,
				uint32(checker.TSCSGetSymbolFlags(c, symbol))))
		}
	}
	sort.SliceStable(lines, func(i, j int) bool {
		return strings.SplitN(lines[i], "\t", 2)[0] < strings.SplitN(lines[j], "\t", 2)[0]
	})
	for _, line := range lines {
		fmt.Println(line)
	}
}

func selectNode(root *ast.Node, kind int, nameText string) *ast.Node {
	var found *ast.Node
	var visit func(*ast.Node) bool
	visit = func(node *ast.Node) bool {
		if int(node.Kind) == kind {
			if nameText == "" {
				found = node
				return true
			}
			if name := node.Name(); name != nil && name.Text() == nameText {
				found = node
				return true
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
		"name=%s;flags=%d;parent=%s;decls=[%s];value=%s",
		escape(normalize(symbol.Name(), root)),
		uint32(symbol.Flags()),
		parent,
		strings.Join(declarations, "|"),
		describeNode(symbol.ValueDeclaration(), root))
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
