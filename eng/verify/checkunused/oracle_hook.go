// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/checker/checker.go and internal/checker/utilities.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: temporary checker-package overlay used by the
// CheckUnusedVerifier to exercise the unexported Go unused-identifier pass.

package checker

import (
	"fmt"
	"strings"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/binder"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/parser"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
)

func oracleUnusedNormalizePath(value string, root string) string {
	value = strings.ReplaceAll(value, "\\", "/")
	root = strings.TrimRight(strings.ReplaceAll(root, "\\", "/"), "/")
	if root == "" {
		return value
	}
	lowerValue := strings.ToLower(value)
	lowerRoot := strings.ToLower(root)
	for {
		index := strings.Index(lowerValue, lowerRoot)
		if index < 0 {
			return value
		}
		value = value[:index] + "<ROOT>" + value[index+len(root):]
		lowerValue = strings.ToLower(value)
	}
}

func oracleUnusedEscape(value string) string {
	value = strings.ReplaceAll(value, `\`, `\\`)
	value = strings.ReplaceAll(value, "\r", `\r`)
	value = strings.ReplaceAll(value, "\n", `\n`)
	return strings.ReplaceAll(value, "\t", `\t`)
}

func oracleUnusedEmit(lines *[]string, key string, value string) {
	*lines = append(*lines, key+"\t"+oracleUnusedEscape(value))
}

func oracleUnusedEmitBool(lines *[]string, key string, value bool) {
	*lines = append(*lines, fmt.Sprintf("%s\t%t", key, value))
}

func oracleUnusedEmitInt(lines *[]string, key string, value int) {
	*lines = append(*lines, fmt.Sprintf("%s\t%d", key, value))
}

func oracleUnusedIsDiagnostic(diagnostic *ast.Diagnostic) bool {
	switch diagnostic.Code() {
	case 6133, 6138, 6192, 6196, 6198, 6199, 6205:
		return true
	default:
		return false
	}
}

func oracleUnusedFilterDiagnostics(diagnostics []*ast.Diagnostic) []*ast.Diagnostic {
	var filtered []*ast.Diagnostic
	for _, diagnostic := range diagnostics {
		if oracleUnusedIsDiagnostic(diagnostic) {
			filtered = append(filtered, diagnostic)
		}
	}
	return filtered
}

// EmitTSCSCheckUnusedSet emits a filtered, normalized diagnostic collection.
func EmitTSCSCheckUnusedSet(lines *[]string, prefix string, diagnostics []*ast.Diagnostic, normalizeRoot string) {
	filtered := oracleUnusedFilterDiagnostics(diagnostics)
	oracleUnusedEmitBool(lines, prefix+".nil", filtered == nil)
	oracleUnusedEmitInt(lines, prefix+".count", len(filtered))
	for index, diagnostic := range filtered {
		item := fmt.Sprintf("%s.%d", prefix, index)
		fileName := "-"
		if diagnostic.File() != nil {
			fileName = oracleUnusedNormalizePath(diagnostic.File().FileName().AsString(), normalizeRoot)
		}
		oracleUnusedEmitInt(lines, item+".code", int(diagnostic.Code()))
		oracleUnusedEmitInt(lines, item+".category", int(diagnostic.Category()))
		oracleUnusedEmitInt(lines, item+".pos", diagnostic.Pos())
		oracleUnusedEmitInt(lines, item+".end", diagnostic.End())
		oracleUnusedEmitInt(lines, item+".len", diagnostic.Len())
		oracleUnusedEmit(lines, item+".key", string(diagnostic.MessageKey()))
		oracleUnusedEmit(lines, item+".text", diagnostic.String())
		oracleUnusedEmit(lines, item+".file", fileName)
		oracleUnusedEmitBool(lines, item+".unnecessary", diagnostic.ReportsUnnecessary())
		oracleUnusedEmitBool(lines, item+".deprecated", diagnostic.ReportsDeprecated())
		oracleUnusedEmitBool(lines, item+".skipped", diagnostic.SkippedOnNoEmit())
		args := diagnostic.MessageArgs()
		oracleUnusedEmitBool(lines, item+".args.nil", args == nil)
		oracleUnusedEmitInt(lines, item+".args.length", len(args))
		for argIndex, arg := range args {
			oracleUnusedEmit(lines, fmt.Sprintf("%s.args.%d", item, argIndex), arg)
		}
	}
}

func oracleUnusedIsRootKind(kind ast.Kind) bool {
	switch kind {
	case ast.KindClassDeclaration, ast.KindClassExpression,
		ast.KindSourceFile, ast.KindModuleDeclaration, ast.KindBlock, ast.KindCaseBlock,
		ast.KindForStatement, ast.KindForInStatement, ast.KindForOfStatement,
		ast.KindClassStaticBlockDeclaration,
		ast.KindConstructor, ast.KindFunctionExpression, ast.KindFunctionDeclaration,
		ast.KindArrowFunction, ast.KindMethodDeclaration, ast.KindGetAccessor, ast.KindSetAccessor,
		ast.KindMethodSignature, ast.KindCallSignature, ast.KindConstructSignature,
		ast.KindFunctionType, ast.KindConstructorType, ast.KindTypeAliasDeclaration,
		ast.KindJSTypeAliasDeclaration, ast.KindInterfaceDeclaration, ast.KindInferType:
		return true
	default:
		return false
	}
}

func oracleUnusedCollectNodes(root *ast.Node) []*ast.Node {
	var nodes []*ast.Node
	var visit func(*ast.Node) bool
	visit = func(node *ast.Node) bool {
		if oracleUnusedIsRootKind(node.Kind) {
			nodes = append(nodes, node)
		}
		return node.ForEachChild(visit)
	}
	visit(root)
	return nodes
}

func oracleUnusedTri(value bool) core.Tristate {
	if value {
		return core.TSTrue
	}
	return core.TSFalse
}

// RunTSCSCheckUnusedBoundOracle parses and binds one source, then invokes only
// the real checkUnusedIdentifiers pass without depending on later checker slices.
func RunTSCSCheckUnusedBoundOracle(
	source string,
	noUnusedLocals bool,
	noUnusedParameters bool,
	referencedNames []string,
) []string {
	logicalFileName := "/oracle/unused.ts"
	fileName := tspath.RootedFilePathFromNormalized(logicalFileName)
	parseOptions := ast.SourceFileParseOptions{
		FileName: fileName,
		PathKey:  tspath.CaseSensitive.PathKey(fileName.AsPath()),
	}
	sourceFile := parser.ParseSourceFile(parseOptions, source, core.ScriptKindTS)
	binder.BindSourceFile(sourceFile)
	c := &Checker{compilerOptions: &core.CompilerOptions{
		NoUnusedLocals:     oracleUnusedTri(noUnusedLocals),
		NoUnusedParameters: oracleUnusedTri(noUnusedParameters),
	}}
	oracleUnusedMarkSyntheticReferences(c, sourceFile.AsNode(), referencedNames)
	c.checkUnusedIdentifiers(oracleUnusedCollectNodes(sourceFile.AsNode()))
	errors := c.diagnostics.GetDiagnosticsForFile(sourceFile)
	suggestions := c.suggestionDiagnostics.GetDiagnosticsForFile(sourceFile)
	lines := []string{"fileCount\t1"}
	oracleUnusedEmit(&lines, "file.0.path", logicalFileName)
	EmitTSCSCheckUnusedSet(&lines, "file.0.errorsFirst", errors, "")
	EmitTSCSCheckUnusedSet(&lines, "file.0.suggestionsFirst", suggestions, "")
	EmitTSCSCheckUnusedSet(&lines, "file.0.errorsSecond", errors, "")
	EmitTSCSCheckUnusedSet(&lines, "file.0.suggestionsSecond", suggestions, "")
	return lines
}

func oracleUnusedMarkSyntheticReferences(c *Checker, root *ast.Node, referencedNames []string) {
	if len(referencedNames) == 0 {
		return
	}
	names := make(map[string]struct{}, len(referencedNames))
	for _, name := range referencedNames {
		names[name] = struct{}{}
	}
	var visit func(*ast.Node) bool
	visit = func(node *ast.Node) bool {
		if symbol := node.Symbol(); symbol != nil {
			if name := node.Name(); name != nil && (name.Kind == ast.KindIdentifier || name.Kind == ast.KindPrivateIdentifier) {
				if _, ok := names[name.Text()]; ok {
					c.symbolReferenceLinks.Get(symbol).referenceKinds |= ast.SymbolFlagsAll
				}
			}
		}
		return node.ForEachChild(visit)
	}
	visit(root)
}
