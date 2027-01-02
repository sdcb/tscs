// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/checker/checker.go and internal/checker/relater.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: temporary checkfunc-package overlay used only by
// CheckFuncVerifier to observe the real Go diagnostics, signatures, parameter
// types, return types, and cached return-expression types.

package checker

import (
	"context"
	"fmt"
	"strings"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
)

func oracleCheckFuncNormalize(value string, root string) string {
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

func oracleCheckFuncEscape(value string) string {
	value = strings.ReplaceAll(value, `\`, `\\`)
	value = strings.ReplaceAll(value, "\r", `\r`)
	value = strings.ReplaceAll(value, "\n", `\n`)
	return strings.ReplaceAll(value, "\t", `\t`)
}

func oracleCheckFuncEmit(lines *[]string, key string, value string) {
	*lines = append(*lines, key+"\t"+oracleCheckFuncEscape(value))
}

func oracleCheckFuncEmitBool(lines *[]string, key string, value bool) {
	*lines = append(*lines, fmt.Sprintf("%s\t%t", key, value))
}

func oracleCheckFuncEmitInt(lines *[]string, key string, value int) {
	*lines = append(*lines, fmt.Sprintf("%s\t%d", key, value))
}

func oracleCheckFuncEmitStrings(lines *[]string, prefix string, values []string) {
	oracleCheckFuncEmitBool(lines, prefix+".nil", values == nil)
	if values == nil {
		return
	}
	oracleCheckFuncEmitInt(lines, prefix+".length", len(values))
	for index, value := range values {
		oracleCheckFuncEmit(lines, fmt.Sprintf("%s.%d", prefix, index), value)
	}
}

func oracleCheckFuncEmitDiagnostic(lines *[]string, prefix string, diagnostic *ast.Diagnostic, root string) {
	oracleCheckFuncEmitBool(lines, prefix+".nil", diagnostic == nil)
	if diagnostic == nil {
		return
	}
	fileName := "-"
	if diagnostic.File() != nil {
		fileName = oracleCheckFuncNormalize(diagnostic.File().FileName().AsString(), root)
	}
	oracleCheckFuncEmitInt(lines, prefix+".code", int(diagnostic.Code()))
	oracleCheckFuncEmitInt(lines, prefix+".category", int(diagnostic.Category()))
	oracleCheckFuncEmitInt(lines, prefix+".pos", diagnostic.Pos())
	oracleCheckFuncEmitInt(lines, prefix+".end", diagnostic.End())
	oracleCheckFuncEmitInt(lines, prefix+".len", diagnostic.Len())
	oracleCheckFuncEmit(lines, prefix+".key", string(diagnostic.MessageKey()))
	oracleCheckFuncEmit(lines, prefix+".text", diagnostic.String())
	oracleCheckFuncEmit(lines, prefix+".file", fileName)
	oracleCheckFuncEmitBool(lines, prefix+".skipped", diagnostic.SkippedOnNoEmit())
	oracleCheckFuncEmitBool(lines, prefix+".unnecessary", diagnostic.ReportsUnnecessary())
	oracleCheckFuncEmitBool(lines, prefix+".deprecated", diagnostic.ReportsDeprecated())
	oracleCheckFuncEmitStrings(lines, prefix+".args", diagnostic.MessageArgs())
	chain := diagnostic.MessageChain()
	oracleCheckFuncEmitBool(lines, prefix+".chain.nil", chain == nil)
	if chain != nil {
		oracleCheckFuncEmitInt(lines, prefix+".chain.length", len(chain))
		for index, item := range chain {
			oracleCheckFuncEmitDiagnostic(lines, fmt.Sprintf("%s.chain.%d", prefix, index), item, root)
		}
	}
	related := diagnostic.RelatedInformation()
	oracleCheckFuncEmitBool(lines, prefix+".related.nil", related == nil)
	if related != nil {
		oracleCheckFuncEmitInt(lines, prefix+".related.length", len(related))
		for index, item := range related {
			oracleCheckFuncEmitDiagnostic(lines, fmt.Sprintf("%s.related.%d", prefix, index), item, root)
		}
	}
}

func oracleCheckFuncEmitDiagnostics(lines *[]string, prefix string, diagnostics []*ast.Diagnostic, root string) {
	oracleCheckFuncEmitBool(lines, prefix+".nil", diagnostics == nil)
	oracleCheckFuncEmitInt(lines, prefix+".count", len(diagnostics))
	if diagnostics == nil {
		return
	}
	for index, diagnostic := range diagnostics {
		oracleCheckFuncEmitDiagnostic(lines, fmt.Sprintf("%s.%d", prefix, index), diagnostic, root)
	}
}

func oracleCheckFuncEmitType(lines *[]string, prefix string, c *Checker, type_ *Type) {
	oracleCheckFuncEmitBool(lines, prefix+".nil", type_ == nil)
	if type_ == nil {
		return
	}
	oracleCheckFuncEmit(lines, prefix+".text", c.TypeToString(type_))
	oracleCheckFuncEmitInt(lines, prefix+".flags", int(uint32(type_.flags)))
	oracleCheckFuncEmitInt(lines, prefix+".objectFlags", int(uint32(type_.objectFlags)))
	oracleCheckFuncEmitInt(lines, prefix+".kind", int(uint8(type_.kind)))
}

func oracleCheckFuncCollectReturns(block *ast.Node, result *[]*ast.Node) {
	for _, statement := range block.Statements() {
		switch statement.Kind {
		case ast.KindReturnStatement:
			*result = append(*result, statement)
		case ast.KindBlock:
			oracleCheckFuncCollectReturns(statement, result)
		}
	}
}

func oracleCheckFuncEmitFunction(
	lines *[]string,
	prefix string,
	c *Checker,
	function *ast.Node,
) {
	oracleCheckFuncEmitInt(lines, prefix+".pos", function.Pos())
	oracleCheckFuncEmitInt(lines, prefix+".end", function.End())
	signature := c.getSignatureFromDeclaration(function)
	oracleCheckFuncEmitInt(lines, prefix+".signature.flags", int(uint32(signature.Flags())))
	oracleCheckFuncEmitInt(lines, prefix+".signature.minArguments", signature.MinArgumentCount())
	parameters := signature.Parameters()
	oracleCheckFuncEmitInt(lines, prefix+".signature.parameterCount", len(parameters))
	for index, symbol := range parameters {
		oracleCheckFuncEmitType(
			lines,
			fmt.Sprintf("%s.parameter.%d.type", prefix, index),
			c,
			c.getTypeOfSymbol(symbol),
		)
	}
	oracleCheckFuncEmitType(
		lines,
		prefix+".returnType",
		c,
		c.getReturnTypeOfSignature(signature),
	)

	var returns []*ast.Node
	if function.Body() != nil {
		oracleCheckFuncCollectReturns(function.Body(), &returns)
	}
	oracleCheckFuncEmitInt(lines, prefix+".returnStatements.count", len(returns))
	for index, statement := range returns {
		itemPrefix := fmt.Sprintf("%s.returnStatement.%d", prefix, index)
		expression := statement.Expression()
		oracleCheckFuncEmitBool(lines, itemPrefix+".expression.nil", expression == nil)
		if expression == nil {
			continue
		}
		links := c.typeNodeLinks.Get(expression)
		oracleCheckFuncEmitBool(lines, itemPrefix+".cached.nil", links.resolvedType == nil)
		oracleCheckFuncEmitType(lines, itemPrefix+".cached", c, links.resolvedType)
	}
}

// RunTSCSCheckFuncOracle obtains real Go checker diagnostics and signature
// observations for the independent C# Checker/Functions entry.
func RunTSCSCheckFuncOracle(program Program, c *Checker, normalizeRoot string) []string {
	ctx := context.Background()
	lines := []string{}
	files := program.SourceFiles()
	oracleCheckFuncEmitInt(&lines, "fileCount", len(files))
	checkedFileIndex := 0
	for _, file := range files {
		normalizedPath := oracleCheckFuncNormalize(file.FileName().AsString(), normalizeRoot)
		if !oracleCheckFuncIsPrimaryFile(normalizedPath) {
			continue
		}
		prefix := fmt.Sprintf("file.%d", checkedFileIndex)
		oracleCheckFuncEmit(
			&lines,
			prefix+".path",
			normalizedPath,
		)
		first := c.GetDiagnostics(ctx, file)
		oracleCheckFuncEmitDiagnostics(&lines, prefix+".first", first, normalizeRoot)
		second := c.GetDiagnostics(ctx, file)
		oracleCheckFuncEmitDiagnostics(&lines, prefix+".second", second, normalizeRoot)

		functionIndex := 0
		for _, statement := range file.Statements.Nodes {
			if statement.Kind != ast.KindFunctionDeclaration {
				continue
			}
			oracleCheckFuncEmitFunction(
				&lines,
				fmt.Sprintf("%s.function.%d", prefix, functionIndex),
				c,
				statement,
			)
			functionIndex++
		}
		oracleCheckFuncEmitInt(&lines, prefix+".functionCount", functionIndex)
		checkedFileIndex++
	}
	return lines
}

func oracleCheckFuncIsPrimaryFile(normalizedPath string) bool {
	return strings.HasSuffix(strings.ToLower(normalizedPath), "/src/main.ts")
}
