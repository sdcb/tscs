// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/checker/checker.go and internal/checker/flow.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: offline oracle hook compiled only into a temporary
// overlay of the pinned upstream checker package for identifier verification.

package checker

import (
	"context"
	"encoding/hex"
	"fmt"
	"math"
	"strings"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/jsnum"
)

func checkIdentifierOracleNormalize(value string, root string) string {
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

func checkIdentifierOracleEscape(value string) string {
	value = strings.ReplaceAll(value, "\\", "\\\\")
	value = strings.ReplaceAll(value, "\r", "\\r")
	value = strings.ReplaceAll(value, "\n", "\\n")
	return strings.ReplaceAll(value, "\t", "\\t")
}

func checkIdentifierOracleEmit(lines *[]string, key string, value string) {
	*lines = append(*lines, key+"\t"+checkIdentifierOracleEscape(value))
}

func checkIdentifierOracleEmitBool(lines *[]string, key string, value bool) {
	*lines = append(*lines, fmt.Sprintf("%s\t%t", key, value))
}

func checkIdentifierOracleEmitInt(lines *[]string, key string, value int) {
	*lines = append(*lines, fmt.Sprintf("%s\t%d", key, value))
}

func checkIdentifierOracleEmitStrings(lines *[]string, prefix string, values []string) {
	checkIdentifierOracleEmitBool(lines, prefix+".nil", values == nil)
	if values == nil {
		return
	}
	checkIdentifierOracleEmitInt(lines, prefix+".length", len(values))
	for index, value := range values {
		checkIdentifierOracleEmit(lines, fmt.Sprintf("%s.%d", prefix, index), value)
	}
}

func checkIdentifierOracleEmitDiagnostic(lines *[]string, prefix string, diagnostic *ast.Diagnostic, root string) {
	checkIdentifierOracleEmitBool(lines, prefix+".nil", diagnostic == nil)
	if diagnostic == nil {
		return
	}
	fileName := "-"
	if diagnostic.File() != nil {
		fileName = checkIdentifierOracleNormalize(diagnostic.File().FileName().AsString(), root)
	}
	checkIdentifierOracleEmitInt(lines, prefix+".code", int(diagnostic.Code()))
	checkIdentifierOracleEmitInt(lines, prefix+".category", int(diagnostic.Category()))
	checkIdentifierOracleEmitInt(lines, prefix+".pos", diagnostic.Pos())
	checkIdentifierOracleEmitInt(lines, prefix+".end", diagnostic.End())
	checkIdentifierOracleEmitInt(lines, prefix+".len", diagnostic.Len())
	checkIdentifierOracleEmit(lines, prefix+".key", string(diagnostic.MessageKey()))
	checkIdentifierOracleEmit(lines, prefix+".text", diagnostic.String())
	checkIdentifierOracleEmit(lines, prefix+".file", fileName)
	checkIdentifierOracleEmitBool(lines, prefix+".skipped", diagnostic.SkippedOnNoEmit())
	checkIdentifierOracleEmitBool(lines, prefix+".unnecessary", diagnostic.ReportsUnnecessary())
	checkIdentifierOracleEmitBool(lines, prefix+".deprecated", diagnostic.ReportsDeprecated())
	checkIdentifierOracleEmitStrings(lines, prefix+".args", diagnostic.MessageArgs())
	chain := diagnostic.MessageChain()
	checkIdentifierOracleEmitBool(lines, prefix+".chain.nil", chain == nil)
	if chain != nil {
		checkIdentifierOracleEmitInt(lines, prefix+".chain.length", len(chain))
		for index, item := range chain {
			checkIdentifierOracleEmitDiagnostic(lines, fmt.Sprintf("%s.chain.%d", prefix, index), item, root)
		}
	}
	related := diagnostic.RelatedInformation()
	checkIdentifierOracleEmitBool(lines, prefix+".related.nil", related == nil)
	if related != nil {
		checkIdentifierOracleEmitInt(lines, prefix+".related.length", len(related))
		for index, item := range related {
			checkIdentifierOracleEmitDiagnostic(lines, fmt.Sprintf("%s.related.%d", prefix, index), item, root)
		}
	}
}

func checkIdentifierOracleEmitDiagnostics(lines *[]string, prefix string, diagnostics []*ast.Diagnostic, root string) {
	checkIdentifierOracleEmitBool(lines, prefix+".nil", diagnostics == nil)
	checkIdentifierOracleEmitInt(lines, prefix+".count", len(diagnostics))
	for index, diagnostic := range diagnostics {
		checkIdentifierOracleEmitDiagnostic(lines, fmt.Sprintf("%s.%d", prefix, index), diagnostic, root)
	}
}

func checkIdentifierOracleFreshLiteral(t *Type) bool {
	return (t.Flags() & TypeFlagsFreshable) != 0 && t.AsLiteralType().FreshType() == t
}

func checkIdentifierOracleDescribeType(t *Type) string {
	if t == nil {
		return "nil"
	}
	flags := t.Flags()
	shape := "other"
	switch {
	case flags&TypeFlagsIntrinsic != 0:
		shape = "intrinsic:" + t.AsIntrinsicType().IntrinsicName()
	case flags&TypeFlagsLiteral != 0:
		literal := t.AsLiteralType()
		fresh := checkIdentifierOracleEmitBoolString(checkIdentifierOracleFreshLiteral(t))
		switch {
		case flags&TypeFlagsStringLiteral != 0:
			value, ok := literal.Value().(string)
			if !ok {
				panic("string literal value has unexpected type")
			}
			shape = fmt.Sprintf("string:%s:fresh=%s", hex.EncodeToString([]byte(value)), fresh)
		case flags&TypeFlagsNumberLiteral != 0:
			value, ok := literal.Value().(jsnum.Number)
			if !ok {
				panic("number literal value has unexpected type")
			}
			shape = fmt.Sprintf("number:%016X:fresh=%s", math.Float64bits(float64(value)), fresh)
		case flags&TypeFlagsBigIntLiteral != 0:
			value, ok := literal.Value().(jsnum.PseudoBigInt)
			if !ok {
				panic("bigint literal value has unexpected type")
			}
			shape = fmt.Sprintf("bigint:%s:%s:fresh=%s", checkIdentifierOracleEmitBoolString(value.Negative), value.Base10Value, fresh)
		case flags&TypeFlagsBooleanLiteral != 0:
			value, ok := literal.Value().(bool)
			if !ok {
				panic("boolean literal value has unexpected type")
			}
			shape = fmt.Sprintf("boolean:%s:fresh=%s", checkIdentifierOracleEmitBoolString(value), fresh)
		default:
			shape = "literal:unknown"
		}
	case flags&TypeFlagsUnion != 0:
		parts := make([]string, 0, len(t.Types()))
		for _, constituent := range t.Types() {
			parts = append(parts, checkIdentifierOracleDescribeType(constituent))
		}
		shape = "union:[" + strings.Join(parts, ",") + "]"
	case flags&TypeFlagsIntersection != 0:
		shape = "intersection"
	}
	symbol := "none"
	if value := t.Symbol(); value != nil {
		symbol = fmt.Sprintf("%s:%d", hex.EncodeToString([]byte(value.Name())), uint32(value.Flags()))
	}
	return fmt.Sprintf(
		"flags=%d;objectFlags=%d;symbol=%s;shape=%s",
		uint32(flags),
		uint32(t.ObjectFlags()),
		symbol,
		shape,
	)
}

func checkIdentifierOracleEmitBoolString(value bool) string {
	if value {
		return "true"
	}
	return "false"
}

func checkIdentifierOracleCollect(file *ast.SourceFile) ([]*ast.Node, []*ast.Node) {
	var declarations []*ast.Node
	var identifiers []*ast.Node
	var visit func(*ast.Node) bool
	visit = func(node *ast.Node) bool {
		if node.Kind == ast.KindVariableDeclaration {
			declarations = append(declarations, node)
		}
		if node.Kind == ast.KindIdentifier {
			identifiers = append(identifiers, node)
		}
		node.ForEachChild(visit)
		return false
	}
	file.ForEachChild(visit)
	return declarations, identifiers
}

// RunTSCSCheckIdentifierSourceOracle checks each Program source file twice using
// the real checker diagnostics entry point.
func RunTSCSCheckIdentifierSourceOracle(program Program, c *Checker, normalizeRoot string) []string {
	ctx := context.Background()
	var lines []string
	for index, file := range program.SourceFiles() {
		prefix := fmt.Sprintf("file.%d", index)
		first := c.GetDiagnostics(ctx, file)
		checkIdentifierOracleEmitDiagnostics(&lines, prefix+".first", first, normalizeRoot)
		second := c.GetDiagnostics(ctx, file)
		checkIdentifierOracleEmitDiagnostics(&lines, prefix+".second", second, normalizeRoot)
		checkIdentifierOracleEmitDiagnostics(&lines, prefix+".suggestions", c.suggestionDiagnostics.GetDiagnosticsForFile(file), normalizeRoot)
	}
	return lines
}

// RunTSCSCheckIdentifierExpressionOracle resolves expression-position symbols,
// checks all variable declarations in source order, then evaluates the selected
// identifier twice and reports its type and accumulated checker diagnostics.
func RunTSCSCheckIdentifierExpressionOracle(program Program, c *Checker, occurrence int, targetFile string, normalizeRoot string) []string {
	var lines []string
	files := program.SourceFiles()
	if len(files) == 0 {
		return lines
	}
	var file *ast.SourceFile
	for _, candidate := range files {
		normalized := strings.ReplaceAll(candidate.FileName().AsString(), "\\", "/")
		if strings.HasSuffix(normalized, "/"+targetFile) {
			file = candidate
			break
		}
	}
	if file == nil {
		panic("target source file not found: " + targetFile)
	}
	declarations, identifiers := checkIdentifierOracleCollect(file)
	if occurrence < 0 || occurrence >= len(identifiers) {
		panic(fmt.Sprintf("identifier occurrence %d out of range for %d identifiers", occurrence, len(identifiers)))
	}
	checkIdentifierOraclePrepareLinks(c, identifiers)
	for _, declaration := range declarations {
		// Checking a for-of loop target declaration itself belongs to statement and
		// declaration slices; this expression harness evaluates identifier flow only.
		if declaration.Parent != nil && declaration.Parent.Parent != nil && declaration.Parent.Parent.Kind == ast.KindForOfStatement {
			continue
		}
		c.checkVariableDeclaration(declaration)
	}
	target := identifiers[occurrence]
	first := c.checkExpression(target)
	second := c.checkExpression(target)
	checkIdentifierOracleEmit(&lines, "type", checkIdentifierOracleDescribeType(first))
	checkIdentifierOracleEmitBool(&lines, "sameOnRepeat", first == second)
	checkIdentifierOracleEmitInt(&lines, "identifier.pos", target.Pos())
	checkIdentifierOracleEmitInt(&lines, "identifier.end", target.End())
	resolvedSymbol := c.getResolvedSymbol(target)
	if resolvedSymbol.Flags()&ast.SymbolFlagsAlias != 0 {
		checkIdentifierOracleEmit(&lines, "alias.referenced", checkIdentifierOracleEmitBoolString(c.aliasSymbolLinks.Get(resolvedSymbol).referenced))
		checkIdentifierOracleEmit(&lines, "alias.name", resolvedSymbol.Name())
	} else {
		checkIdentifierOracleEmit(&lines, "alias.referenced", "none")
		checkIdentifierOracleEmit(&lines, "alias.name", "none")
	}
	checkIdentifierOracleEmitDiagnostics(&lines, "diagnostics", c.diagnostics.GetDiagnosticsForFile(file), normalizeRoot)
	checkIdentifierOracleEmitDiagnostics(&lines, "suggestions", c.suggestionDiagnostics.GetDiagnosticsForFile(file), normalizeRoot)
	return lines
}

func checkIdentifierOraclePrepareLinks(c *Checker, identifiers []*ast.Node) {
	for _, identifier := range identifiers {
		parent := identifier.Parent
		if parent != nil {
			if parent.Kind == ast.KindVariableDeclaration && parent.Name() == identifier {
				continue
			}
			if parent.Kind == ast.KindImportSpecifier || parent.Kind == ast.KindImportClause || parent.Kind == ast.KindNamespaceImport || parent.Kind == ast.KindImportEqualsDeclaration {
				continue
			}
		}
		c.getResolvedSymbol(identifier)
	}
}
