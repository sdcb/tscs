// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/checker/checker.go, internal/checker/flow.go,
// internal/checker/types.go, and internal/compiler/program.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: temporary read-only overlay exposing this/super source
// diagnostics and direct expression types for strict differential verification.

package checker

import (
	"encoding/base64"
	"encoding/hex"
	"fmt"
	"strconv"
	"strings"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
)

func checkThisB64(value string) string {
	return base64.StdEncoding.EncodeToString([]byte(value))
}

func checkThisBool(value bool) string {
	if value {
		return "1"
	}
	return "0"
}

func checkThisEmitDiagnostic(lines *[]string, prefix string, d *ast.Diagnostic, parent *ast.Diagnostic) {
	args := ""
	if values := d.MessageArgs(); len(values) > 0 {
		args = strings.Join(values, "\x1f")
	}
	file := "0"
	if d.File() != nil {
		file = "1"
	}
	related := "-"
	if parent == nil {
		related = strconv.Itoa(len(d.RelatedInformation()))
	}
	*lines = append(*lines, strings.Join([]string{
		prefix,
		file,
		strconv.Itoa(d.Pos()),
		strconv.Itoa(d.End()),
		strconv.FormatInt(int64(d.Code()), 10),
		strconv.Itoa(int(d.Category())),
		checkThisB64(string(d.MessageKey())),
		checkThisB64(args),
		checkThisBool(d.SkippedOnNoEmit()),
		checkThisBool(d.ReportsUnnecessary()),
		checkThisBool(d.ReportsDeprecated()),
		related,
	}, "\t"))
}

func checkThisEmitCheckerDiagnostics(lines *[]string, diagnostics []*ast.Diagnostic) {
	for index, d := range diagnostics {
		prefix := fmt.Sprintf("diag.%d", index)
		checkThisEmitDiagnostic(lines, prefix, d, nil)
		for relatedIndex, related := range d.RelatedInformation() {
			checkThisEmitDiagnostic(lines, fmt.Sprintf("diag.related.%d.%d", index, relatedIndex), related, d)
		}
	}
}

func checkThisDescribeSymbol(symbol *ast.Symbol) string {
	if symbol == nil {
		return "none"
	}
	name := symbol.Name()
	encoded := "name:" + hex.EncodeToString([]byte(name))
	if strings.HasPrefix(name, ast.InternalSymbolNamePrefix) {
		encoded = "internal:" + hex.EncodeToString([]byte(name[len(ast.InternalSymbolNamePrefix):]))
	}
	return encoded + ":" + strconv.FormatUint(uint64(uint32(symbol.Flags())), 10)
}

func checkThisDescribeType(t *Type, depth int) string {
	if t == nil {
		return "nil"
	}
	if depth >= 4 {
		return "<deep>"
	}
	flags := t.Flags()
	shape := "other"
	switch {
	case flags&TypeFlagsTypeParameter != 0:
		if t.AsTypeParameter().IsThisType() {
			shape = "thisParameter"
		} else {
			shape = "typeParameter"
		}
	case flags&TypeFlagsUnion != 0:
		parts := make([]string, 0, len(t.Types()))
		for _, part := range t.Types() {
			parts = append(parts, checkThisDescribeType(part, depth+1))
		}
		shape = "union(" + strings.Join(parts, ",") + ")"
	case flags&TypeFlagsIntersection != 0:
		parts := make([]string, 0, len(t.Types()))
		for _, part := range t.Types() {
			parts = append(parts, checkThisDescribeType(part, depth+1))
		}
		shape = "intersection(" + strings.Join(parts, ",") + ")"
	case flags&TypeFlagsIntrinsic != 0:
		shape = "intrinsic(" + t.AsIntrinsicType().IntrinsicName() + ")"
	case flags&TypeFlagsObject != 0:
		if t.ObjectFlags()&ObjectFlagsReference != 0 {
			targetSymbol := (*ast.Symbol)(nil)
			if target := t.Target(); target != nil {
				targetSymbol = target.Symbol()
			}
			shape = "reference(" + checkThisDescribeSymbol(targetSymbol) + ")"
		} else {
			shape = "object"
		}
	}
	return fmt.Sprintf(
		"flags=%d;objectFlags=%d;symbol=%s;shape=%s",
		uint32(flags),
		uint32(t.ObjectFlags()&^ObjectFlagsMembersResolved),
		checkThisDescribeSymbol(t.Symbol()),
		shape,
	)
}

func checkThisFindNode(node *ast.Node, kind ast.Kind, wanted int) (*ast.Node, error) {
	var found *ast.Node
	seen := 0
	var visit func(*ast.Node) bool
	visit = func(current *ast.Node) bool {
		if current.Kind == kind && seen == wanted {
			found = current
			return true
		}
		if current.Kind == kind {
			seen++
		}
		return current.ForEachChild(visit)
	}
	node.ForEachChild(visit)
	if found == nil {
		return nil, fmt.Errorf("no node of kind %s at index %d", kind.String(), wanted)
	}
	return found, nil
}

// RunTSCSCheckThisExpressionOracle runs direct this/super expression checks and
// returns stable type descriptors, identity facts, and accumulated diagnostics.
func RunTSCSCheckThisExpressionOracle(c *Checker, file *ast.SourceFile, targetKind int, nodeIndex int, includeGlobalThis bool) []string {
	lines := []string{}
	target, err := checkThisFindNode(file.AsNode(), ast.Kind(targetKind), nodeIndex)
	if err != nil {
		panic(err)
	}
	lines = append(lines, "target.kind\t"+strconv.Itoa(int(target.Kind)))
	lines = append(lines, "target.pos\t"+strconv.Itoa(target.Pos()))
	lines = append(lines, "target.end\t"+strconv.Itoa(target.End()))
	thisAt := c.TryGetThisTypeAtEx(target, includeGlobalThis, nil)
	lines = append(lines, "thisAt\t"+checkThisDescribeType(thisAt, 0))
	first := c.checkExpression(target)
	second := c.checkExpression(target)
	lines = append(lines, "type.first\t"+checkThisDescribeType(first, 0))
	lines = append(lines, "type.second\t"+checkThisDescribeType(second, 0))
	lines = append(lines, "type.same\t"+checkThisBool(first == second))
	lines = append(lines, "type.sameAsThisAt\t"+checkThisBool(thisAt != nil && first == thisAt))
	diagnostics := c.diagnostics.GetDiagnosticsForFile(file)
	lines = append(lines, "diag.count\t"+strconv.Itoa(len(diagnostics)))
	checkThisEmitCheckerDiagnostics(&lines, diagnostics)
	return lines
}
