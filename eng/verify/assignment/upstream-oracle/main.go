// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream paths: internal/parser/parser.go, internal/ast/ast.go, internal/ast/ast_generated.go.
// Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: serializes expression subtrees and ordered production diagnostics
// from the locked Go parser for assignment-slice verification.

package main

import (
	"encoding/json"
	"fmt"
	"os"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/parser"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
)

type oracleCase struct {
	Name             string `json:"name"`
	Source           string `json:"source"`
	ScriptKind       string `json:"scriptKind"`
	GeneratorWrapper bool   `json:"generatorWrapper"`
}

type oracleRequest struct {
	Cases []oracleCase `json:"cases"`
}

type oracleResult struct {
	Name        string             `json:"name"`
	Expression  map[string]any     `json:"expression,omitempty"`
	Diagnostics []oracleDiagnostic `json:"diagnostics"`
}

type oracleDiagnostic struct {
	Code int `json:"code"`
	Pos  int `json:"pos"`
	End  int `json:"end"`
}

func main() {
	var request oracleRequest
	if err := json.NewDecoder(os.Stdin).Decode(&request); err != nil {
		fatalf("decode request: %v", err)
	}

	results := make([]oracleResult, 0, len(request.Cases))
	for _, testCase := range request.Cases {
		result, err := runCase(testCase)
		if err != nil {
			fatalf("%s: %v", testCase.Name, err)
		}
		results = append(results, result)
	}

	if err := json.NewEncoder(os.Stdout).Encode(results); err != nil {
		fatalf("encode results: %v", err)
	}
}

func runCase(testCase oracleCase) (oracleResult, error) {
	source := testCase.Source
	baseOffset := 0
	if testCase.GeneratorWrapper {
		const prefix = "function* g(){"
		baseOffset = len(prefix)
		source = prefix + source + "}"
	}

	fileName := tspath.RootedFilePathFromNormalized("/oracle/assignment.ts")
	opts := ast.SourceFileParseOptions{
		FileName: fileName,
		PathKey:  tspath.CaseSensitive.PathKey(fileName.AsPath()),
	}
	scriptKind := core.ScriptKindTS
	if testCase.ScriptKind == "tsx" {
		scriptKind = core.ScriptKindTSX
	}
	sourceFile := parser.ParseSourceFile(opts, source, scriptKind)
	statement := findFirstKind(sourceFile.AsNode(), ast.KindExpressionStatement)
	if statement == nil {
		return oracleResult{}, fmt.Errorf("no expression statement in parsed source")
	}
	expression := statement.AsExpressionStatement().Expression
	if expression == nil {
		return oracleResult{}, fmt.Errorf("expression statement has no expression")
	}

	expressionEnd := expression.End()
	diagnostics := make([]oracleDiagnostic, 0)
	for _, diagnostic := range sourceFile.Diagnostics() {
		diagnosticPos := diagnostic.Pos()
		diagnosticEnd := diagnostic.End()
		// The C# verifier calls the expression entry directly. Ignore statement-level
		// diagnostics for a trailing token that the expression entry does not consume.
		if diagnosticPos > expressionEnd || (diagnosticPos == expressionEnd && diagnosticEnd != diagnosticPos) {
			continue
		}
		diagnostics = append(diagnostics, oracleDiagnostic{
			Code: int(diagnostic.Code()),
			Pos:  diagnosticPos - baseOffset,
			End:  diagnosticEnd - baseOffset,
		})
	}

	return oracleResult{
		Name:        testCase.Name,
		Expression:  snapshotNode(expression, baseOffset).(map[string]any),
		Diagnostics: diagnostics,
	}, nil
}

func findFirstKind(node *ast.Node, kind ast.Kind) *ast.Node {
	if node.Kind == kind {
		return node
	}
	var found *ast.Node
	node.ForEachChild(func(child *ast.Node) bool {
		found = findFirstKind(child, kind)
		return found != nil
	})
	return found
}

func snapshotNode(node *ast.Node, baseOffset int) any {
	if node == nil {
		return nil
	}

	result := map[string]any{
		"kind":  int(node.Kind),
		"pos":   node.Pos() - baseOffset,
		"end":   node.End() - baseOffset,
		"flags": int(node.Flags),
	}

	switch node.Kind {
	case ast.KindIdentifier:
		result["text"] = node.AsIdentifier().Text
	case ast.KindPrivateIdentifier:
		result["text"] = node.AsPrivateIdentifier().Text
	case ast.KindStringLiteral, ast.KindNumericLiteral, ast.KindBigIntLiteral,
		ast.KindRegularExpressionLiteral, ast.KindNoSubstitutionTemplateLiteral:
		literal := node.LiteralLikeData()
		result["text"] = literal.Text
		result["tokenFlags"] = int(literal.TokenFlags)
	case ast.KindBinaryExpression:
		binary := node.AsBinaryExpression()
		result["left"] = snapshotNode(binary.Left, baseOffset)
		result["operatorToken"] = snapshotNode(binary.OperatorToken, baseOffset)
		result["right"] = snapshotNode(binary.Right, baseOffset)
	case ast.KindConditionalExpression:
		conditional := node.AsConditionalExpression()
		result["condition"] = snapshotNode(conditional.Condition, baseOffset)
		result["questionToken"] = snapshotNode(conditional.QuestionToken, baseOffset)
		result["whenTrue"] = snapshotNode(conditional.WhenTrue, baseOffset)
		result["colonToken"] = snapshotNode(conditional.ColonToken, baseOffset)
		result["whenFalse"] = snapshotNode(conditional.WhenFalse, baseOffset)
	case ast.KindYieldExpression:
		yieldExpression := node.AsYieldExpression()
		result["asteriskToken"] = snapshotNode(yieldExpression.AsteriskToken, baseOffset)
		result["expression"] = snapshotNode(yieldExpression.Expression, baseOffset)
	case ast.KindBlock:
		block := node.AsBlock()
		result["statements"] = snapshotNodeList(block.Statements, baseOffset)
		result["multiLine"] = block.MultiLine
	case ast.KindArrowFunction:
		arrow := node.AsArrowFunction()
		addFunctionLikeSnapshot(result, node, baseOffset)
		result["equalsGreaterThanToken"] = snapshotNode(arrow.EqualsGreaterThanToken, baseOffset)
		result["body"] = snapshotNode(node.Body(), baseOffset)
	case ast.KindParameter:
		parameter := node.AsParameterDeclaration()
		addModifiersSnapshot(result, node, baseOffset)
		result["dotDotDotToken"] = snapshotNode(parameter.DotDotDotToken, baseOffset)
		result["name"] = snapshotNode(parameter.Name(), baseOffset)
		result["questionToken"] = snapshotNode(parameter.QuestionToken, baseOffset)
		result["type"] = snapshotNode(parameter.Type, baseOffset)
		result["initializer"] = snapshotNode(parameter.Initializer, baseOffset)
	case ast.KindParenthesizedExpression:
		result["expression"] = snapshotNode(node.AsParenthesizedExpression().Expression, baseOffset)
	case ast.KindParenthesizedType:
		result["type"] = snapshotNode(node.AsParenthesizedTypeNode().Type, baseOffset)
	case ast.KindTypeReference:
		typeReference := node.AsTypeReferenceNode()
		result["typeName"] = snapshotNode(typeReference.TypeName, baseOffset)
		if typeReference.TypeArguments != nil {
			result["typeArguments"] = snapshotNodeList(typeReference.TypeArguments, baseOffset)
		}
	case ast.KindFunctionType, ast.KindConstructorType:
		addFunctionLikeSnapshot(result, node, baseOffset)
	}

	return result
}

func addFunctionLikeSnapshot(result map[string]any, node *ast.Node, baseOffset int) {
	addModifiersSnapshot(result, node, baseOffset)
	functionLike := node.FunctionLikeData()
	if functionLike.TypeParameters != nil {
		result["typeParameters"] = snapshotNodeList(functionLike.TypeParameters, baseOffset)
	}
	if functionLike.Parameters != nil {
		result["parameters"] = snapshotNodeList(functionLike.Parameters, baseOffset)
	}
	result["type"] = snapshotNode(functionLike.Type, baseOffset)
	result["fullSignature"] = snapshotNode(functionLike.FullSignature, baseOffset)
}

func addModifiersSnapshot(result map[string]any, node *ast.Node, baseOffset int) {
	modifiers := node.Modifiers()
	if modifiers == nil {
		return
	}
	result["modifiers"] = map[string]any{
		"pos":           modifiers.Loc.Pos() - baseOffset,
		"end":           modifiers.Loc.End() - baseOffset,
		"modifierFlags": int(modifiers.ModifierFlags),
		"nodes":         snapshotNodes(modifiers.Nodes, baseOffset),
	}
}

func snapshotNodeList(list *ast.NodeList, baseOffset int) any {
	if list == nil {
		return nil
	}
	return map[string]any{
		"pos":   list.Loc.Pos() - baseOffset,
		"end":   list.Loc.End() - baseOffset,
		"nodes": snapshotNodes(list.Nodes, baseOffset),
	}
}

func snapshotNodes(nodes []*ast.Node, baseOffset int) any {
	if nodes == nil {
		return nil
	}
	result := make([]any, len(nodes))
	for index, node := range nodes {
		result[index] = snapshotNode(node, baseOffset)
	}
	return result
}

func fatalf(format string, args ...any) {
	fmt.Fprintf(os.Stderr, "assignment-oracle: "+format+"\n", args...)
	os.Exit(2)
}
