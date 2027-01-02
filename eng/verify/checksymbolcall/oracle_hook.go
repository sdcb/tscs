// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: deterministic real-program oracle hook for checking
// global Symbol calls, unique-symbol freshness, attached identity, computed
// properties, and UTF-8 diagnostic ranges.

package checker

import (
	"fmt"
	"strings"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
)

func symbolCallOracleBool(value bool) string {
	if value {
		return "true"
	}
	return "false"
}

func symbolCallOracleEscape(value string) string {
	value = strings.ReplaceAll(value, "\\", "\\\\")
	value = strings.ReplaceAll(value, "\r", "\\r")
	value = strings.ReplaceAll(value, "\n", "\\n")
	return strings.ReplaceAll(value, "\t", "\\t")
}

func symbolCallOracleEmit(lines *[]string, key string, value string) {
	*lines = append(*lines, key+"\t"+symbolCallOracleEscape(value))
}

func symbolCallOracleEmitBool(lines *[]string, key string, value bool) {
	symbolCallOracleEmit(lines, key, symbolCallOracleBool(value))
}

func symbolCallOracleEmitInt(lines *[]string, key string, value int) {
	symbolCallOracleEmit(lines, key, fmt.Sprintf("%d", value))
}

func symbolCallOracleEmitUint(lines *[]string, key string, value uint32) {
	symbolCallOracleEmit(lines, key, fmt.Sprintf("%d", value))
}

func symbolCallOracleHex(value string) string {
	return fmt.Sprintf("%x", []byte(value))
}

func symbolCallOracleNormalizeName(name string) string {
	if len(name) >= 2 && name[0] == 0xFE && name[1] == '@' {
		payload := name[2:]
		separator := strings.LastIndexByte(payload, '@')
		if separator > 0 && separator+1 < len(payload) {
			numeric := true
			for index := separator + 1; index < len(payload); index++ {
				if payload[index] < '0' || payload[index] > '9' {
					numeric = false
					break
				}
			}
			if numeric {
				payload = payload[:separator]
			}
		}
		return "<unique:" + payload + ">"
	}
	return name
}

func symbolCallOracleCanonicalUniqueName(rawName string, symbolName string) bool {
	if len(rawName) < 4 || rawName[0] != 0xFE || rawName[1] != '@' {
		return false
	}
	separator := strings.LastIndexByte(rawName, '@')
	if separator < 2 || separator+1 >= len(rawName) || rawName[2:separator] != symbolName {
		return false
	}
	nonZero := false
	for index := separator + 1; index < len(rawName); index++ {
		if rawName[index] < '0' || rawName[index] > '9' {
			return false
		}
		if rawName[index] != '0' {
			nonZero = true
		}
	}
	return nonZero
}

func symbolCallOracleNormalize(value string, root string) string {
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

func symbolCallOracleDescribeType(lines *[]string, prefix string, t *Type) {
	if t == nil {
		symbolCallOracleEmitBool(lines, prefix+".nil", true)
		return
	}

	symbolCallOracleEmitBool(lines, prefix+".nil", false)
	symbolCallOracleEmitInt(lines, prefix+".kind", int(uint8(t.kind)))
	symbolCallOracleEmitUint(lines, prefix+".flags", uint32(t.flags))
	symbolCallOracleEmitUint(lines, prefix+".objectFlags", uint32(t.objectFlags))
	if t.flags&TypeFlagsIntrinsic != 0 {
		symbolCallOracleEmit(lines, prefix+".intrinsic", t.AsIntrinsicType().IntrinsicName())
	} else {
		symbolCallOracleEmit(lines, prefix+".intrinsic", "-")
	}

	symbol := t.Symbol()
	symbolCallOracleEmitBool(lines, prefix+".symbol.nil", symbol == nil)
	if symbol == nil {
		symbolCallOracleEmit(lines, prefix+".symbol.name", "-")
		symbolCallOracleEmitUint(lines, prefix+".symbol.flags", 0)
	} else {
		symbolCallOracleEmit(lines, prefix+".symbol.name", symbolCallOracleHex(symbolCallOracleNormalizeName(symbol.Name())))
		symbolCallOracleEmitUint(lines, prefix+".symbol.flags", uint32(symbol.Flags()))
	}

	isUnique := t.flags&TypeFlagsUniqueESSymbol != 0
	symbolCallOracleEmitBool(lines, prefix+".unique", isUnique)
	if !isUnique {
		symbolCallOracleEmit(lines, prefix+".unique.name", "-")
		symbolCallOracleEmitBool(lines, prefix+".unique.nameShape", false)
		symbolCallOracleEmitBool(lines, prefix+".unique.nameMatchesSymbol", false)
		return
	}

	rawName := t.AsUniqueESSymbolType().Name()
	symbolName := ""
	if symbol != nil {
		symbolName = symbol.Name()
	}
	symbolCallOracleEmit(lines, prefix+".unique.name", symbolCallOracleHex(symbolCallOracleNormalizeName(rawName)))
	symbolCallOracleEmitBool(lines, prefix+".unique.nameShape", symbolCallOracleCanonicalUniqueName(rawName, symbolName))
	symbolCallOracleEmitBool(lines, prefix+".unique.nameMatchesSymbol", symbol != nil && symbolCallOracleCanonicalUniqueName(rawName, symbolName))
}

func symbolCallOracleEmitStrings(lines *[]string, prefix string, values []string) {
	symbolCallOracleEmitBool(lines, prefix+".nil", values == nil)
	if values == nil {
		return
	}
	symbolCallOracleEmitInt(lines, prefix+".length", len(values))
	for index, value := range values {
		symbolCallOracleEmit(lines, fmt.Sprintf("%s.%d", prefix, index), value)
	}
}

func symbolCallOracleEmitDiagnostics(
	lines *[]string,
	prefix string,
	diagnostics []*ast.Diagnostic,
	root string,
) {
	symbolCallOracleEmitBool(lines, prefix+".nil", diagnostics == nil)
	symbolCallOracleEmitInt(lines, prefix+".count", len(diagnostics))
	for index, diagnostic := range diagnostics {
		item := fmt.Sprintf("%s.%d", prefix, index)
		if diagnostic == nil {
			symbolCallOracleEmitBool(lines, item+".nil", true)
			continue
		}

		symbolCallOracleEmitBool(lines, item+".nil", false)
		fileName := "-"
		if diagnostic.File() != nil {
			fileName = symbolCallOracleNormalize(diagnostic.File().FileName().AsString(), root)
		}
		symbolCallOracleEmit(lines, item+".file", fileName)
		symbolCallOracleEmitInt(lines, item+".code", int(diagnostic.Code()))
		symbolCallOracleEmitInt(lines, item+".category", int(diagnostic.Category()))
		symbolCallOracleEmitInt(lines, item+".pos", diagnostic.Pos())
		symbolCallOracleEmitInt(lines, item+".end", diagnostic.End())
		symbolCallOracleEmitInt(lines, item+".len", diagnostic.Len())
		symbolCallOracleEmit(lines, item+".key", string(diagnostic.MessageKey()))
		symbolCallOracleEmit(lines, item+".text", diagnostic.String())
		symbolCallOracleEmitStrings(lines, item+".args", diagnostic.MessageArgs())
	}
}

func symbolCallOracleCollectCalls(file *ast.SourceFile) []*ast.Node {
	var calls []*ast.Node
	var visit func(*ast.Node) bool
	visit = func(node *ast.Node) bool {
		if node.Kind == ast.KindCallExpression {
			calls = append(calls, node)
		}
		return node.ForEachChild(visit)
	}
	file.AsNode().ForEachChild(visit)
	return calls
}

func symbolCallOracleIsCandidate(node *ast.Node) bool {
	if node == nil || node.Kind != ast.KindCallExpression {
		return false
	}
	left := node.Expression()
	if left != nil && left.Kind == ast.KindPropertyAccessExpression {
		name := left.Name()
		if name != nil && name.Text() == "for" {
			left = left.Expression()
		}
	}
	return left != nil && left.Kind == ast.KindIdentifier && left.Text() == "Symbol"
}

func symbolCallOracleMemberNodes(container *ast.Node) []*ast.Node {
	switch container.Kind {
	case ast.KindInterfaceDeclaration, ast.KindTypeLiteral:
		return container.Members()
	case ast.KindObjectLiteralExpression:
		return container.Properties()
	}
	return nil
}

func symbolCallOracleEmitMember(
	c *Checker,
	lines *[]string,
	prefix string,
	key string,
	symbol *ast.Symbol,
) {
	symbolCallOracleEmit(lines, prefix+".key", symbolCallOracleHex(symbolCallOracleNormalizeName(key)))
	symbolCallOracleEmitBool(lines, prefix+".symbol.nil", symbol == nil)
	if symbol == nil {
		return
	}
	symbolCallOracleEmit(lines, prefix+".symbol.name", symbolCallOracleHex(symbolCallOracleNormalizeName(symbol.Name())))
	symbolCallOracleEmitUint(lines, prefix+".symbol.flags", uint32(symbol.Flags()))
	symbolCallOracleEmitUint(lines, prefix+".symbol.checkFlags", uint32(symbol.CheckFlags()))
	symbolCallOracleDescribeType(lines, prefix+".nameType", c.valueSymbolLinks.Get(symbol).getNameType())
	symbolCallOracleDescribeType(lines, prefix+".type", c.GetTypeOfSymbol(symbol))
}

func symbolCallOracleEmitProperties(c *Checker, file *ast.SourceFile, lines *[]string) {
	var containers []*ast.Node
	var visit func(*ast.Node) bool
	visit = func(node *ast.Node) bool {
		if node.Kind == ast.KindInterfaceDeclaration ||
			node.Kind == ast.KindTypeLiteral ||
			node.Kind == ast.KindObjectLiteralExpression {
			for _, member := range symbolCallOracleMemberNodes(node) {
				name := member.Name()
				if name != nil && name.Kind == ast.KindComputedPropertyName {
					containers = append(containers, node)
					break
				}
			}
		}
		return node.ForEachChild(visit)
	}
	file.AsNode().ForEachChild(visit)
	symbolCallOracleEmitInt(lines, "properties.containers", len(containers))
	for containerIndex, container := range containers {
		prefix := fmt.Sprintf("properties.%d", containerIndex)
		symbolCallOracleEmitInt(lines, prefix+".kind", int(container.Kind))
		if container.Kind == ast.KindObjectLiteralExpression {
			result := c.checkExpression(container)
			symbolCallOracleDescribeType(lines, prefix+".type", result)
			properties := c.getPropertiesOfType(result)
			symbolCallOracleEmitInt(lines, prefix+".count", len(properties))
			for index, property := range properties {
				item := fmt.Sprintf("%s.%d", prefix, index)
				symbolCallOracleEmit(lines, item+".key", "-")
				symbolCallOracleEmit(lines, item+".symbol.name", symbolCallOracleHex(symbolCallOracleNormalizeName(property.Name())))
				symbolCallOracleEmitUint(lines, item+".symbol.flags", uint32(property.Flags()))
				symbolCallOracleEmitUint(lines, item+".symbol.checkFlags", uint32(property.CheckFlags()))
				symbolCallOracleDescribeType(lines, item+".nameType", c.valueSymbolLinks.Get(property).getNameType())
				symbolCallOracleDescribeType(lines, item+".type", c.GetTypeOfSymbol(property))
			}
			continue
		}

		containerSymbol := container.Symbol()
		if containerSymbol == nil {
			panic("computed-property container has no bound symbol")
		}
		members := c.getMembersOfSymbol(containerSymbol)
		symbolCallOracleEmitBool(lines, prefix+".members.nil", members == nil)
		if members == nil {
			continue
		}
		symbolCallOracleEmitInt(lines, prefix+".members.count", members.Len())
		index := 0
		for key, member := range members.All() {
			symbolCallOracleEmitMember(c, lines, fmt.Sprintf("%s.%d", prefix, index), key, member)
			index++
		}
	}
}

// RunTSCSCheckSymbolCallOracle checks selected call expressions through the
// real Program checker and emits deterministic observations.
func RunTSCSCheckSymbolCallOracle(
	program Program,
	c *Checker,
	mainFile string,
	occurrence int,
	allCalls bool,
	includeDiagnostics bool,
	inspectProperties bool,
	normalizeRoot string,
) []string {
	lines := make([]string, 0, 128)
	var file *ast.SourceFile
	wantedSuffix := "/" + strings.TrimLeft(strings.ReplaceAll(mainFile, "\\", "/"), "/")
	for _, candidateFile := range program.SourceFiles() {
		name := strings.ReplaceAll(candidateFile.FileName().AsString(), "\\", "/")
		if strings.HasSuffix(strings.ToLower(name), strings.ToLower(wantedSuffix)) {
			file = candidateFile
			break
		}
	}
	if file == nil {
		panic(fmt.Sprintf("main file %q was not found in the Program", mainFile))
	}

	calls := symbolCallOracleCollectCalls(file)
	if !allCalls {
		filtered := make([]*ast.Node, 0, len(calls))
		for _, call := range calls {
			if symbolCallOracleIsCandidate(call) {
				filtered = append(filtered, call)
			}
		}
		calls = filtered
	}
	if occurrence < 0 || occurrence >= len(calls) {
		panic(fmt.Sprintf("call occurrence %d out of range for %d calls", occurrence, len(calls)))
	}
	target := calls[occurrence]

	first := c.checkExpression(target)
	second := c.checkExpression(target)
	resolved := c.getResolvedSignature(target, nil, CheckModeNormal)
	if resolved == nil {
		panic("resolved signature is nil")
	}
	returnType := c.getReturnTypeOfSignature(resolved)

	parent := ast.WalkUpParenthesizedExpressions(target.Parent)
	hasDeclaration := parent != nil && (parent.Kind == ast.KindVariableDeclaration || parent.Kind == ast.KindPropertyDeclaration)
	var declarationName *ast.Node
	var declarationSymbol *ast.Symbol
	var declarationType *Type
	if hasDeclaration {
		declarationName = parent.Name()
		declarationSymbol = parent.Symbol()
		if declarationSymbol != nil {
			declarationType = c.GetTypeOfSymbol(declarationSymbol)
		}
	}

	symbolCallOracleEmitInt(&lines, "call.kind", int(target.Kind))
	symbolCallOracleEmitInt(&lines, "call.sourceLength", len(file.Text()))
	symbolCallOracleEmitInt(&lines, "call.end", target.End())
	symbolCallOracleEmitInt(&lines, "call.pos", target.Pos())
	symbolCallOracleEmit(&lines, "call.text", symbolCallOracleHex(file.Text()[target.Pos():target.End()]))
	symbolCallOracleEmitInt(&lines, "call.parent.kind", int(target.Parent.Kind))
	symbolCallOracleEmitInt(&lines, "call.parent.pos", target.Parent.Pos())
	symbolCallOracleDescribeType(&lines, "type", first)
	symbolCallOracleEmitBool(&lines, "sameOnRepeat", first == second)
	symbolCallOracleEmitBool(&lines, "sameAsSignatureReturn", first == returnType)
	symbolCallOracleEmitUint(&lines, "signature.flags", uint32(resolved.flags))
	symbolCallOracleDescribeType(&lines, "signature.returnType", returnType)

	symbolCallOracleEmitBool(&lines, "declaration.present", hasDeclaration)
	if hasDeclaration {
		symbolCallOracleEmitInt(&lines, "declaration.kind", int(parent.Kind))
		if declarationName == nil {
			symbolCallOracleEmit(&lines, "declaration.name", "-")
		} else {
			symbolCallOracleEmit(&lines, "declaration.name", symbolCallOracleHex(symbolCallOracleNormalizeName(declarationName.Text())))
		}
		symbolCallOracleEmitBool(&lines, "declaration.symbol.nil", declarationSymbol == nil)
		if declarationSymbol != nil {
			symbolCallOracleEmit(&lines, "declaration.symbol.name", symbolCallOracleHex(symbolCallOracleNormalizeName(declarationSymbol.Name())))
			symbolCallOracleEmitUint(&lines, "declaration.symbol.flags", uint32(declarationSymbol.Flags()))
			symbolCallOracleEmitBool(&lines, "declaration.symbol.attachedToType", first.Symbol() == declarationSymbol)
			symbolCallOracleDescribeType(&lines, "declaration.type", declarationType)
			symbolCallOracleEmitBool(&lines, "declaration.type.sameAsCall", declarationType == first)
		}
	}

	if inspectProperties {
		symbolCallOracleEmitProperties(c, file, &lines)
	}
	if includeDiagnostics {
		symbolCallOracleEmitDiagnostics(&lines, "diagnostics", c.diagnostics.GetDiagnosticsForFile(file), normalizeRoot)
	}
	return lines
}
