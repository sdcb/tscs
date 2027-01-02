// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/checker/checker.go and internal/ast/utilities.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: temporary checker-package overlay used only by
// CheckSignatureVerifier. It parses and binds real projects through the pinned
// Go compiler, invokes the production checkSignatureDeclaration or checkTypeLiteral
// on the same nodes and in the same order as the C# slice, and emits diagnostics
// plus source-order node ranges for exact differential comparison.

package checker

import (
	"fmt"
	"strings"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
)

func oracleCheckSignatureNormalize(value string, root string) string {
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

func oracleCheckSignatureEscape(value string) string {
	value = strings.ReplaceAll(value, `\`, `\\`)
	value = strings.ReplaceAll(value, "\r", `\r`)
	value = strings.ReplaceAll(value, "\n", `\n`)
	return strings.ReplaceAll(value, "\t", `\t`)
}

func oracleCheckSignatureEmit(lines *[]string, key string, value string) {
	*lines = append(*lines, key+"\t"+oracleCheckSignatureEscape(value))
}

func oracleCheckSignatureEmitBool(lines *[]string, key string, value bool) {
	*lines = append(*lines, fmt.Sprintf("%s\t%t", key, value))
}

func oracleCheckSignatureEmitInt(lines *[]string, key string, value int) {
	*lines = append(*lines, fmt.Sprintf("%s\t%d", key, value))
}

func oracleCheckSignatureEmitStrings(lines *[]string, prefix string, values []string) {
	oracleCheckSignatureEmitBool(lines, prefix+".nil", values == nil)
	if values == nil {
		return
	}
	oracleCheckSignatureEmitInt(lines, prefix+".length", len(values))
	for index, value := range values {
		oracleCheckSignatureEmit(lines, fmt.Sprintf("%s.%d", prefix, index), value)
	}
}

func oracleCheckSignatureEmitDiagnostic(lines *[]string, prefix string, diagnostic *ast.Diagnostic, root string) {
	oracleCheckSignatureEmitBool(lines, prefix+".nil", diagnostic == nil)
	if diagnostic == nil {
		return
	}
	fileName := "-"
	if diagnostic.File() != nil {
		fileName = oracleCheckSignatureNormalize(diagnostic.File().FileName().AsString(), root)
	}
	oracleCheckSignatureEmitInt(lines, prefix+".code", int(diagnostic.Code()))
	oracleCheckSignatureEmitInt(lines, prefix+".category", int(diagnostic.Category()))
	oracleCheckSignatureEmitInt(lines, prefix+".pos", diagnostic.Pos())
	oracleCheckSignatureEmitInt(lines, prefix+".end", diagnostic.End())
	oracleCheckSignatureEmitInt(lines, prefix+".len", diagnostic.Len())
	oracleCheckSignatureEmit(lines, prefix+".key", string(diagnostic.MessageKey()))
	oracleCheckSignatureEmit(lines, prefix+".text", diagnostic.String())
	oracleCheckSignatureEmit(lines, prefix+".file", fileName)
	oracleCheckSignatureEmitBool(lines, prefix+".skipped", diagnostic.SkippedOnNoEmit())
	oracleCheckSignatureEmitBool(lines, prefix+".unnecessary", diagnostic.ReportsUnnecessary())
	oracleCheckSignatureEmitBool(lines, prefix+".deprecated", diagnostic.ReportsDeprecated())
	oracleCheckSignatureEmitStrings(lines, prefix+".args", diagnostic.MessageArgs())
	chain := diagnostic.MessageChain()
	oracleCheckSignatureEmitBool(lines, prefix+".chain.nil", chain == nil)
	if chain != nil {
		oracleCheckSignatureEmitInt(lines, prefix+".chain.length", len(chain))
		for index, item := range chain {
			oracleCheckSignatureEmitDiagnostic(lines, fmt.Sprintf("%s.chain.%d", prefix, index), item, root)
		}
	}
	related := diagnostic.RelatedInformation()
	oracleCheckSignatureEmitBool(lines, prefix+".related.nil", related == nil)
	if related != nil {
		oracleCheckSignatureEmitInt(lines, prefix+".related.length", len(related))
		for index, item := range related {
			oracleCheckSignatureEmitDiagnostic(lines, fmt.Sprintf("%s.related.%d", prefix, index), item, root)
		}
	}
}

func oracleCheckSignatureEmitDiagnostics(lines *[]string, prefix string, diagnostics []*ast.Diagnostic, root string) {
	oracleCheckSignatureEmitBool(lines, prefix+".nil", diagnostics == nil)
	oracleCheckSignatureEmitInt(lines, prefix+".count", len(diagnostics))
	if diagnostics == nil {
		return
	}
	for index, diagnostic := range diagnostics {
		oracleCheckSignatureEmitDiagnostic(lines, fmt.Sprintf("%s.%d", prefix, index), diagnostic, root)
	}
}

func oracleCollectSignatureNodes(node *ast.Node, result *[]*ast.Node) bool {
	if ast.IsFunctionLike(node) {
		*result = append(*result, node)
		return false
	}
	return node.ForEachChild(func(child *ast.Node) bool {
		return oracleCollectSignatureNodes(child, result)
	})
}

func oracleCollectTypeLiteralNodes(node *ast.Node, result *[]*ast.Node) bool {
	if node.Kind == ast.KindTypeLiteral {
		*result = append(*result, node)
		return false
	}
	return node.ForEachChild(func(child *ast.Node) bool {
		return oracleCollectTypeLiteralNodes(child, result)
	})
}

// RunTSCSCheckSignatureOracle emits real Go diagnostics and node ranges for
// comparison with the independent C# Checker/SignatureChecking slice.
func RunTSCSCheckSignatureOracle(program Program, c *Checker, normalizeRoot string) []string {
	lines := []string{}
	files := program.SourceFiles()
	oracleCheckSignatureEmitInt(&lines, "fileCount", len(files))
	for fileIndex, file := range files {
		prefix := fmt.Sprintf("file.%d", fileIndex)
		oracleCheckSignatureEmit(
			&lines,
			prefix+".path",
			oracleCheckSignatureNormalize(file.FileName().AsString(), normalizeRoot),
		)

		signatureNodes := []*ast.Node{}
		for _, statement := range file.Statements.Nodes {
			oracleCollectSignatureNodes(statement, &signatureNodes)
		}
		oracleCheckSignatureEmitInt(&lines, prefix+".signatureCount", len(signatureNodes))
		for index, node := range signatureNodes {
			item := fmt.Sprintf("%s.signature.%d", prefix, index)
			oracleCheckSignatureEmitInt(&lines, item+".pos", node.Pos())
			oracleCheckSignatureEmitInt(&lines, item+".end", node.End())
			oracleCheckSignatureEmit(&lines, item+".kind", node.Kind.String())
			c.checkSignatureDeclaration(node)
		}

		diagnostics := c.diagnostics.GetDiagnosticsForFile(file)
		oracleCheckSignatureEmitDiagnostics(&lines, prefix+".diagnostics", diagnostics, normalizeRoot)
	}
	return lines
}

// RunTSCSCheckTypeLiteralOracle emits real Go diagnostics and node ranges for
// type-literal member checking, including index-signature constraints and
// duplicate index signatures.
func RunTSCSCheckTypeLiteralOracle(program Program, c *Checker, normalizeRoot string) []string {
	lines := []string{}
	files := program.SourceFiles()
	oracleCheckSignatureEmitInt(&lines, "fileCount", len(files))
	for fileIndex, file := range files {
		prefix := fmt.Sprintf("file.%d", fileIndex)
		oracleCheckSignatureEmit(
			&lines,
			prefix+".path",
			oracleCheckSignatureNormalize(file.FileName().AsString(), normalizeRoot),
		)

		typeLiteralNodes := []*ast.Node{}
		for _, statement := range file.Statements.Nodes {
			oracleCollectTypeLiteralNodes(statement, &typeLiteralNodes)
		}
		oracleCheckSignatureEmitInt(&lines, prefix+".typeLiteralCount", len(typeLiteralNodes))
		for index, node := range typeLiteralNodes {
			item := fmt.Sprintf("%s.typeLiteral.%d", prefix, index)
			oracleCheckSignatureEmitInt(&lines, item+".pos", node.Pos())
			oracleCheckSignatureEmitInt(&lines, item+".end", node.End())
			oracleCheckSignatureEmit(&lines, item+".kind", node.Kind.String())
			c.checkTypeLiteral(node)
		}

		diagnostics := c.diagnostics.GetDiagnosticsForFile(file)
		oracleCheckSignatureEmitDiagnostics(&lines, prefix+".diagnostics", diagnostics, normalizeRoot)
	}
	return lines
}
