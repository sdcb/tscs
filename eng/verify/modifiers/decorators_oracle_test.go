// Derived from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: verification-only Go overlay oracle for decorator modifier lists.

package parser

import (
	"encoding/json"
	"fmt"
	"os"
	"strings"
	"testing"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/core"
)

type decoratorOracleInput struct {
	Name          string `json:"name"`
	Source        string `json:"source"`
	Flag1         bool   `json:"flag1"`
	Flag2         bool   `json:"flag2"`
	Flag3         bool   `json:"flag3"`
	ContextFlags  uint32 `json:"contextFlags"`
	HasParseError bool   `json:"hasParseError"`
}

type decoratorOracleResult struct {
	Name   string `json:"name"`
	Output string `json:"output"`
	Error  string `json:"error"`
}

func TestTSCSModifierDecoratorOracle(t *testing.T) {
	inputPath := os.Getenv("TSCS_MODIFIER_DECORATOR_ORACLE_INPUT")
	outputPath := os.Getenv("TSCS_MODIFIER_DECORATOR_ORACLE_OUTPUT")
	if inputPath == "" || outputPath == "" {
		t.Fatal("TSCS_MODIFIER_DECORATOR_ORACLE_INPUT and TSCS_MODIFIER_DECORATOR_ORACLE_OUTPUT are required")
	}

	inputBytes, err := os.ReadFile(inputPath)
	if err != nil {
		t.Fatalf("read input: %v", err)
	}
	var inputs []decoratorOracleInput
	if err := json.Unmarshal(inputBytes, &inputs); err != nil {
		t.Fatalf("decode input: %v", err)
	}

	results := make([]decoratorOracleResult, 0, len(inputs))
	for _, input := range inputs {
		results = append(results, runDecoratorOracleCase(input))
	}
	outputBytes, err := json.Marshal(results)
	if err != nil {
		t.Fatalf("encode output: %v", err)
	}
	if err := os.WriteFile(outputPath, outputBytes, 0o600); err != nil {
		t.Fatalf("write output: %v", err)
	}
}

func runDecoratorOracleCase(input decoratorOracleInput) (result decoratorOracleResult) {
	result.Name = input.Name
	defer func() {
		if recovered := recover(); recovered != nil {
			result.Error = fmt.Sprint(recovered)
		}
	}()

	p := newParser()
	p.initializeState(ast.SourceFileParseOptions{}, input.Source, core.ScriptKindTS)
	p.nextToken()
	p.contextFlags = ast.NodeFlags(input.ContextFlags)
	p.hasParseError = input.HasParseError
	list := p.parseModifiersEx(input.Flag1, input.Flag2, input.Flag3)
	result.Output = encodeDecoratorOutcome(input.Name, p, list)
	return result
}

func encodeDecoratorOutcome(name string, p *Parser, list *ast.ModifierList) string {
	return fmt.Sprintf(
		"%s|0|-|%s|%d|%d|%d",
		name,
		encodeModifierList(list),
		int(p.token),
		p.nodePos(),
		boolDigit(p.hasPrecedingLineBreak()),
	)
}

func encodeModifierList(list *ast.ModifierList) string {
	if list == nil {
		return "-"
	}
	parts := make([]string, len(list.Nodes))
	for index, node := range list.Nodes {
		parts[index] = fmt.Sprintf(
			"%d:%d:%d:%d",
			int(node.Kind),
			node.Pos(),
			node.End(),
			uint32(node.Flags),
		)
	}
	return fmt.Sprintf(
		"%d:%d:%d:%s",
		list.Pos(),
		list.End(),
		uint32(list.ModifierFlags),
		strings.Join(parts, ";"),
	)
}

func boolDigit(value bool) int {
	if value {
		return 1
	}
	return 0
}
