// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: internal/checker/checker.go and internal/checker/utilities.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: read-only-upstream Go overlay oracle that calls the
// real upstream expression worker for array and const-assertion expressions and
// emits structural type observations.

package checker

import (
	"fmt"
	"strconv"
	"strings"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
)

func checkArrayOracleEscape(value string) string {
	value = strings.ReplaceAll(value, `\`, `\\`)
	value = strings.ReplaceAll(value, "\r", `\r`)
	value = strings.ReplaceAll(value, "\n", `\n`)
	return strings.ReplaceAll(value, "\t", `\t`)
}

func checkArrayOracleEmit(lines *[]string, key string, value any) {
	text := fmt.Sprint(value)
	if boolean, ok := value.(bool); ok {
		if boolean {
			text = "true"
		} else {
			text = "false"
		}
	}
	*lines = append(*lines, key+"\t"+checkArrayOracleEscape(text))
}

func checkArrayOracleEmitType(lines *[]string, prefix string, c *Checker, t *Type, depth int) {
	checkArrayOracleEmit(lines, prefix+".flags", uint32(t.flags))
	checkArrayOracleEmit(lines, prefix+".objectFlags", uint32(t.objectFlags))
	checkArrayOracleEmit(lines, prefix+".kind", uint8(t.kind))

	isUnion := t.flags&TypeFlagsUnion != 0
	checkArrayOracleEmit(lines, prefix+".isUnion", isUnion)
	if isUnion {
		types := t.Types()
		checkArrayOracleEmit(lines, prefix+".union.count", len(types))
		if depth < 3 {
			for index, constituent := range types {
				checkArrayOracleEmitType(lines, prefix+".union."+strconv.Itoa(index), c, constituent, depth+1)
			}
		}
	}

	isReference := t.objectFlags&ObjectFlagsReference != 0
	checkArrayOracleEmit(lines, prefix+".isReference", isReference)
	checkArrayOracleEmit(lines, prefix+".arrayLiteral", t.objectFlags&ObjectFlagsArrayLiteral != 0)
	if !isReference {
		if t.flags&TypeFlagsLiteral != 0 {
			checkArrayOracleEmit(lines, prefix+".literal", c.valueToString(t.AsLiteralType().value))
		}
		checkArrayOracleEmit(lines, prefix+".text", c.TypeToString(t))
		return
	}

	isTuple := isTupleType(t)
	isArray := c.isArrayType(t)
	isReadonlyArray := c.isReadonlyArrayType(t)
	checkArrayOracleEmit(lines, prefix+".isTuple", isTuple)
	checkArrayOracleEmit(lines, prefix+".isArray", isArray)
	checkArrayOracleEmit(lines, prefix+".isReadonlyArray", isReadonlyArray)
	symbolName := ""
	if target := t.Target(); target != nil && target.Symbol() != nil {
		symbolName = target.Symbol().Name()
	}
	checkArrayOracleEmit(lines, prefix+".targetSymbol", symbolName)
	checkArrayOracleEmit(lines, prefix+".arity", c.getTypeReferenceArity(t))

	if isTuple {
		tuple := t.TargetTupleType()
		checkArrayOracleEmit(lines, prefix+".tuple.readonly", tuple.readonly)
		checkArrayOracleEmit(lines, prefix+".tuple.minLength", tuple.minLength)
		checkArrayOracleEmit(lines, prefix+".tuple.fixedLength", tuple.fixedLength)
		checkArrayOracleEmit(lines, prefix+".tuple.combinedFlags", uint32(tuple.combinedFlags))
		checkArrayOracleEmit(lines, prefix+".tuple.infoCount", len(tuple.elementInfos))
		for index, info := range tuple.elementInfos {
			checkArrayOracleEmit(lines, prefix+".tuple.info."+strconv.Itoa(index), uint32(info.flags))
		}
	}

	typeArguments := c.getTypeArguments(t)
	checkArrayOracleEmit(lines, prefix+".args.count", len(typeArguments))
	if depth < 3 {
		for index, argument := range typeArguments {
			checkArrayOracleEmitType(lines, prefix+".args."+strconv.Itoa(index), c, argument, depth+1)
		}
	}
	checkArrayOracleEmit(lines, prefix+".text", c.TypeToString(t))
}

func checkArrayOracleFindLiteral(root *ast.Node) *ast.Node {
	var found *ast.Node
	var visit func(*ast.Node) bool
	visit = func(node *ast.Node) bool {
		if node.Kind == ast.KindArrayLiteralExpression {
			found = node
			return true
		}
		return node.ForEachChild(visit)
	}
	root.ForEachChild(visit)
	return found
}

// RunTSCSCheckArrayOracle checks the first array literal in the requested source
// file with the real upstream implementation and emits deterministic observations.
func RunTSCSCheckArrayOracle(program Program, c *Checker, fileNameSuffix string, mode int) []string {
	var target *ast.SourceFile
	for _, file := range program.SourceFiles() {
		if strings.HasSuffix(strings.ReplaceAll(file.FileName().AsString(), `\`, "/"), fileNameSuffix) {
			target = file
			break
		}
	}
	if target == nil {
		return []string{"oracle.error\tmissing source file"}
	}
	literal := checkArrayOracleFindLiteral(target.AsNode())
	if literal == nil {
		return []string{"oracle.error\tmissing array literal"}
	}

	checked := literal
	for checked.Parent != nil && ast.IsConstAssertion(checked.Parent) {
		checked = checked.Parent
	}
	checkMode := CheckMode(mode)
	first := c.checkExpressionEx(checked, checkMode)
	second := c.checkExpressionEx(checked, checkMode)
	lines := []string{"case\t" + strings.TrimSuffix(fileNameSuffix, "/main.ts")}
	checkArrayOracleEmitType(&lines, "type", c, first, 0)
	checkArrayOracleEmit(&lines, "repeat.identity", first == second)
	return lines
}
