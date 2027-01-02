// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/compiler/program.go,
// checker/checker.go, and checker/exports.go.
// Apache-2.0 modifications: offline temporary-overlay oracle process for the
// object-literal widening differential verifier.

package main

import (
	"bufio"
	"context"
	"encoding/json"
	"fmt"
	"os"
	"time"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/checker"
	"github.com/microsoft/TypeScript/tsc/internal/compiler"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/tsoptions"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
	"github.com/microsoft/TypeScript/tsc/internal/vfs/vfstest"
)

const (
	sourceFileName = "/__checkwiden__/src/main.ts"
	configFileName = "/__checkwiden__/src/main.ts.tscsconfig.json"
	requestTimeout = 30 * time.Second
)

type widenRequest struct {
	Key      string `json:"Key"`
	Source   string `json:"Source"`
	Selector string `json:"Selector"`
	Index    int    `json:"Index"`
	Strict   bool   `json:"Strict"`
	Exact    bool   `json:"Exact"`
	Mode     string `json:"Mode"`
	Indices  []int  `json:"Indices"`
}

func main() {
	requestPath := os.Getenv("TSCS_WIDEN_REQUESTS")
	data, err := os.ReadFile(requestPath)
	if err != nil {
		panic(err)
	}

	var requests []widenRequest
	if err := json.Unmarshal(data, &requests); err != nil {
		panic(err)
	}

	writer := bufio.NewWriter(os.Stdout)
	for _, request := range requests {
		for _, line := range run(request) {
			if _, err := fmt.Fprintln(writer, line); err != nil {
				panic(err)
			}
		}
	}
	if err := writer.Flush(); err != nil {
		panic(err)
	}
}

func run(request widenRequest) []string {
	configText := fmt.Sprintf(
		"{\n"+
			"  \"compilerOptions\": {\n"+
			"    \"noLib\": true,\n"+
			"    \"strictNullChecks\": %t,\n"+
			"    \"exactOptionalPropertyTypes\": %t,\n"+
			"    \"noImplicitAny\": false,\n"+
			"    \"target\": \"es2022\",\n"+
			"    \"module\": \"esnext\",\n"+
			"    \"moduleResolution\": \"bundler\",\n"+
			"    \"types\": []\n"+
			"  },\n"+
			"  \"files\": [\"main.ts\"]\n"+
			"}",
		request.Strict,
		request.Exact,
	)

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
		panic("configuration could not be read")
	}
	if len(readErrors) != 0 {
		panic(fmt.Sprintf("configuration parsing failed: %v", readErrors[0]))
	}
	if diagnostics := parsed.GetConfigFileParsingDiagnostics(); len(diagnostics) != 0 {
		panic(fmt.Sprintf("configuration diagnostics: %v", diagnostics[0]))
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
		panic(err)
	}

	file := program.GetSourceFile(tspath.RootedFilePath(sourceFileName))
	if file == nil {
		panic("program did not load the in-memory source file")
	}
	if diagnostics := program.GetSyntacticDiagnostics(ctx, file); len(diagnostics) != 0 {
		panic(fmt.Sprintf("fixture has syntactic diagnostics: %v", diagnostics[0]))
	}

	nodes := findNodes(file.AsNode(), request)
	checkerInstance, release := program.GetTypeCheckerForFile(ctx, file)
	defer release()
	return checker.RunTSCWidenOracle(checkerInstance, nodes, request.Key, request.Mode)
}

func findNodes(root *ast.Node, request widenRequest) []*ast.Node {
	if len(request.Indices) != 0 {
		byIndex := make(map[int]*ast.Node)
		seen := 0
		var collect func(*ast.Node) bool
		collect = func(node *ast.Node) bool {
			if node.Kind == ast.KindObjectLiteralExpression {
				byIndex[seen] = node
				seen++
			}
			return node.ForEachChild(collect)
		}
		collect(root)
		result := make([]*ast.Node, len(request.Indices))
		for position, index := range request.Indices {
			node := byIndex[index]
			if node == nil {
				panic(fmt.Sprintf("object selector index %d did not find a node", index))
			}
			result[position] = node
		}
		return result
	}

	var kind ast.Kind
	switch request.Selector {
	case "object":
		kind = ast.KindObjectLiteralExpression
	case "conditional":
		kind = ast.KindConditionalExpression
	default:
		panic("unknown node selector: " + request.Selector)
	}

	seen := 0
	var found *ast.Node
	var visit func(*ast.Node) bool
	visit = func(node *ast.Node) bool {
		if node.Kind == kind {
			if seen == request.Index {
				found = node
				return true
			}
			seen++
		}
		return node.ForEachChild(visit)
	}
	visit(root)
	if found == nil {
		panic(fmt.Sprintf(
			"selector %q index %d did not find a node",
			request.Selector,
			request.Index,
		))
	}
	return []*ast.Node{found}
}
