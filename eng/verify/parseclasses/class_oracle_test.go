// Derived from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: verification-only Go overlay oracle for Parser.Classes.cs.
package parser

import (
	"encoding/json"
	"os"
	"testing"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/core"
)

type oracleCaseInput struct {
	Name       string `json:"name"`
	Source     string `json:"source"`
	Expression bool   `json:"expression"`
}

type oracleDiagnostic struct {
	Code int `json:"code"`
	Pos  int `json:"pos"`
	End  int `json:"end"`
}

type oracleList struct {
	Pos   int           `json:"pos"`
	End   int           `json:"end"`
	Nodes []*oracleNode `json:"nodes"`
}

type oracleNode struct {
	Kind             int         `json:"kind"`
	Pos              int         `json:"pos"`
	End              int         `json:"end"`
	Flags            int64       `json:"flags"`
	Text             *string     `json:"text"`
	TokenFlags       *int64      `json:"tokenFlags"`
	Left             *oracleNode `json:"left"`
	Right            *oracleNode `json:"right"`
	Modifiers        *oracleList `json:"modifiers"`
	Name             *oracleNode `json:"name"`
	TypeParameters   *oracleList `json:"typeParameters"`
	HeritageClauses  *oracleList `json:"heritageClauses"`
	Members          *oracleList `json:"members"`
	Token            *int        `json:"token"`
	Types            *oracleList `json:"types"`
	Expression       *oracleNode `json:"expression"`
	TypeArguments    *oracleList `json:"typeArguments"`
	QuestionDotToken *oracleNode `json:"questionDotToken"`
	PostfixToken     *oracleNode `json:"postfixToken"`
	AsteriskToken    *oracleNode `json:"asteriskToken"`
	Parameters       *oracleList `json:"parameters"`
	Type             *oracleNode `json:"type"`
	Initializer      *oracleNode `json:"initializer"`
	Body             *oracleNode `json:"body"`
	TypeName         *oracleNode `json:"typeName"`
	ElementType      *oracleNode `json:"elementType"`
	Statements       *oracleList `json:"statements"`
	MultiLine        *bool       `json:"multiLine"`
}

type oracleState struct {
	Token                       int   `json:"token"`
	ScannerTokenStart           int   `json:"scannerTokenStart"`
	ScannerTokenEnd             int   `json:"scannerTokenEnd"`
	ScannerTokenFullStart       int   `json:"scannerTokenFullStart"`
	TokenFlags                  int64 `json:"tokenFlags"`
	SourceFlags                 int64 `json:"sourceFlags"`
	ContextFlags                int64 `json:"contextFlags"`
	ParsingContexts             int64 `json:"parsingContexts"`
	HasParseError               bool  `json:"hasParseError"`
	StatementHasAwaitIdentifier bool  `json:"statementHasAwaitIdentifier"`
	IdentifierCount             int   `json:"identifierCount"`
	NodeCount                   int   `json:"nodeCount"`
	TextCount                   int   `json:"textCount"`
	TreeCount                   int   `json:"treeCount"`
	ParentsValid                bool  `json:"parentsValid"`
}

type oracleCaseResult struct {
	Name        string             `json:"name"`
	Node        *oracleNode        `json:"node"`
	State       oracleState        `json:"state"`
	Diagnostics []oracleDiagnostic `json:"diagnostics"`
}

func TestTSCSClassOracle(t *testing.T) {
	inputPath := os.Getenv("TSCS_CLASS_ORACLE_INPUT")
	outputPath := os.Getenv("TSCS_CLASS_ORACLE_OUTPUT")
	if inputPath == "" || outputPath == "" {
		t.Fatal("TSCS_CLASS_ORACLE_INPUT and TSCS_CLASS_ORACLE_OUTPUT are required")
	}

	inputBytes, err := os.ReadFile(inputPath)
	if err != nil {
		t.Fatalf("read input: %v", err)
	}
	var cases []oracleCaseInput
	if err := json.Unmarshal(inputBytes, &cases); err != nil {
		t.Fatalf("decode input: %v", err)
	}

	results := make([]oracleCaseResult, 0, len(cases))
	for _, testCase := range cases {
		p := newParser()
		p.initializeState(ast.SourceFileParseOptions{}, testCase.Source, core.ScriptKindTS)
		p.parsingContexts = 1 << PCSourceElements
		p.nextToken()

		var node *ast.Node
		if testCase.Expression {
			node = p.parseClassExpression()
		} else {
			pos := p.nodePos()
			jsdoc := p.jsdocScannerInfo()
			modifiers := p.parseModifiers()
			node = p.parseClassDeclaration(pos, jsdoc, modifiers)
		}

		seen := make(map[*ast.Node]bool)
		treeCount, parentsValid := inspectOracleTree(node, nil, seen)
		result := oracleCaseResult{
			Name: testCase.Name,
			Node: snapNode(node),
			State: oracleState{
				Token:                       int(p.token),
				ScannerTokenStart:           p.scanner.TokenStart(),
				ScannerTokenEnd:             p.scanner.TokenEnd(),
				ScannerTokenFullStart:       p.scanner.TokenFullStart(),
				TokenFlags:                  int64(p.scanner.TokenFlags()),
				SourceFlags:                 int64(p.sourceFlags),
				ContextFlags:                int64(p.contextFlags),
				ParsingContexts:             int64(p.parsingContexts),
				HasParseError:               p.hasParseError,
				StatementHasAwaitIdentifier: p.statementHasAwaitIdentifier,
				IdentifierCount:             p.identifierCount,
				NodeCount:                   p.factory.NodeCount(),
				TextCount:                   p.factory.TextCount(),
				TreeCount:                   treeCount,
				ParentsValid:                parentsValid,
			},
			Diagnostics: make([]oracleDiagnostic, 0, len(p.diagnostics)),
		}
		for _, diagnostic := range p.diagnostics {
			result.Diagnostics = append(result.Diagnostics, oracleDiagnostic{
				Code: int(diagnostic.Code()),
				Pos:  diagnostic.Pos(),
				End:  diagnostic.End(),
			})
		}
		results = append(results, result)
	}

	outputBytes, err := json.Marshal(results)
	if err != nil {
		t.Fatalf("encode output: %v", err)
	}
	if err := os.WriteFile(outputPath, outputBytes, 0o600); err != nil {
		t.Fatalf("write output: %v", err)
	}
}

func inspectOracleTree(node *ast.Node, parent *ast.Node, seen map[*ast.Node]bool) (int, bool) {
	if node == nil {
		return 0, true
	}
	valid := node.Parent == parent && !seen[node]
	seen[node] = true
	count := 1
	node.ForEachChild(func(child *ast.Node) bool {
		childCount, childValid := inspectOracleTree(child, node, seen)
		count += childCount
		valid = valid && childValid
		return false
	})
	return count, valid
}

func snapNodeList(list *ast.NodeList) *oracleList {
	if list == nil {
		return nil
	}
	var nodes []*oracleNode
	if list.Nodes != nil {
		nodes = make([]*oracleNode, len(list.Nodes))
		for index, node := range list.Nodes {
			nodes[index] = snapNode(node)
		}
	}
	return &oracleList{Pos: list.Pos(), End: list.End(), Nodes: nodes}
}

func snapModifierList(list *ast.ModifierList) *oracleList {
	if list == nil {
		return nil
	}
	return snapNodeList(&list.NodeList)
}

func snapNode(node *ast.Node) *oracleNode {
	if node == nil {
		return nil
	}
	result := &oracleNode{
		Kind:  int(node.Kind),
		Pos:   node.Pos(),
		End:   node.End(),
		Flags: int64(node.Flags),
	}

	switch node.Kind {
	case ast.KindIdentifier, ast.KindPrivateIdentifier:
		result.Text = stringPointer(node.Text())
	case ast.KindStringLiteral:
		data := node.AsStringLiteral()
		result.Text = stringPointer(data.Text)
		result.TokenFlags = int64Pointer(int64(data.TokenFlags))
	case ast.KindNumericLiteral:
		data := node.AsNumericLiteral()
		result.Text = stringPointer(data.Text)
		result.TokenFlags = int64Pointer(int64(data.TokenFlags))
	case ast.KindBigIntLiteral:
		data := node.AsBigIntLiteral()
		result.Text = stringPointer(data.Text)
		result.TokenFlags = int64Pointer(int64(data.TokenFlags))
	case ast.KindQualifiedName:
		data := node.AsQualifiedName()
		result.Left = snapNode(data.Left)
		result.Right = snapNode(data.Right)
	case ast.KindComputedPropertyName:
		data := node.AsComputedPropertyName()
		result.Expression = snapNode(data.Expression)
	case ast.KindTypeReference:
		data := node.AsTypeReferenceNode()
		result.TypeName = snapNode(data.TypeName)
		result.TypeArguments = snapNodeList(data.TypeArguments)
	case ast.KindArrayType:
		data := node.AsArrayTypeNode()
		result.ElementType = snapNode(data.ElementType)
	case ast.KindUnionType:
		data := node.AsUnionTypeNode()
		result.Types = snapNodeList(data.Types)
	case ast.KindExpressionWithTypeArguments:
		data := node.AsExpressionWithTypeArguments()
		result.Expression = snapNode(data.Expression)
		result.TypeArguments = snapNodeList(data.TypeArguments)
	case ast.KindPropertyAccessExpression:
		data := node.AsPropertyAccessExpression()
		result.Expression = snapNode(data.Expression)
		result.QuestionDotToken = snapNode(data.QuestionDotToken)
		result.Name = snapNode(node.Name())
	case ast.KindClassDeclaration:
		data := node.AsClassDeclaration()
		result.Modifiers = snapModifierList(node.Modifiers())
		result.Name = snapNode(node.Name())
		result.TypeParameters = snapNodeList(data.TypeParameters)
		result.HeritageClauses = snapNodeList(data.HeritageClauses)
		result.Members = snapNodeList(data.Members)
	case ast.KindClassExpression:
		data := node.AsClassExpression()
		result.Modifiers = snapModifierList(node.Modifiers())
		result.Name = snapNode(node.Name())
		result.TypeParameters = snapNodeList(data.TypeParameters)
		result.HeritageClauses = snapNodeList(data.HeritageClauses)
		result.Members = snapNodeList(data.Members)
	case ast.KindHeritageClause:
		data := node.AsHeritageClause()
		token := int(data.Token)
		result.Token = &token
		result.Types = snapNodeList(data.Types)
	case ast.KindClassStaticBlockDeclaration:
		data := node.AsClassStaticBlockDeclaration()
		result.Modifiers = snapModifierList(node.Modifiers())
		result.Body = snapNode(data.Body)
	case ast.KindConstructor:
		data := node.AsConstructorDeclaration()
		result.Modifiers = snapModifierList(node.Modifiers())
		result.TypeParameters = snapNodeList(data.TypeParameters)
		result.Parameters = snapNodeList(data.Parameters)
		result.Type = snapNode(data.Type)
		result.Body = snapNode(data.Body)
	case ast.KindGetAccessor:
		data := node.AsGetAccessorDeclaration()
		result.Modifiers = snapModifierList(node.Modifiers())
		result.Name = snapNode(node.Name())
		result.TypeParameters = snapNodeList(data.TypeParameters)
		result.Parameters = snapNodeList(data.Parameters)
		result.Type = snapNode(data.Type)
		result.Body = snapNode(data.Body)
	case ast.KindSetAccessor:
		data := node.AsSetAccessorDeclaration()
		result.Modifiers = snapModifierList(node.Modifiers())
		result.Name = snapNode(node.Name())
		result.TypeParameters = snapNodeList(data.TypeParameters)
		result.Parameters = snapNodeList(data.Parameters)
		result.Type = snapNode(data.Type)
		result.Body = snapNode(data.Body)
	case ast.KindMethodDeclaration:
		data := node.AsMethodDeclaration()
		result.Modifiers = snapModifierList(node.Modifiers())
		result.AsteriskToken = snapNode(data.AsteriskToken)
		result.Name = snapNode(node.Name())
		result.PostfixToken = snapNode(data.PostfixToken)
		result.TypeParameters = snapNodeList(data.TypeParameters)
		result.Parameters = snapNodeList(data.Parameters)
		result.Type = snapNode(data.Type)
		result.Body = snapNode(data.Body)
	case ast.KindPropertyDeclaration:
		data := node.AsPropertyDeclaration()
		result.Modifiers = snapModifierList(node.Modifiers())
		result.Name = snapNode(node.Name())
		result.PostfixToken = snapNode(data.PostfixToken)
		result.Type = snapNode(data.Type)
		result.Initializer = snapNode(data.Initializer)
	case ast.KindBlock:
		data := node.AsBlock()
		result.Statements = snapNodeList(data.Statements)
		multiLine := data.MultiLine
		result.MultiLine = &multiLine
	case ast.KindDecorator:
		data := node.AsDecorator()
		result.Expression = snapNode(data.Expression)
	case ast.KindReturnStatement:
		data := node.AsReturnStatement()
		result.Expression = snapNode(data.Expression)
	case ast.KindSemicolonClassElement:
		// No fields beyond the common node header.
	}

	return result
}

func stringPointer(value string) *string { return &value }

func int64Pointer(value int64) *int64 { return &value }
