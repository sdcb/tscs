// Derived from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Licensed under the Apache License, Version 2.0; modified for TypeScriptCS.
// Apache-2.0 modifications: read-only overlay oracle for Parser.TypeDeclarations verification.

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
	ScriptKind string `json:"scriptKind"`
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
	Kind            int           `json:"kind"`
	Pos             int           `json:"pos"`
	End             int           `json:"end"`
	Flags           int64         `json:"flags"`
	Text            *string       `json:"text,omitempty"`
	TokenFlags      *int64        `json:"tokenFlags,omitempty"`
	TemplateFlags   *int64        `json:"templateFlags,omitempty"`
	RawText         *string       `json:"rawText,omitempty"`
	Token           *int          `json:"token,omitempty"`
	Modifiers       *oracleList   `json:"modifiers,omitempty"`
	TypeParameters  *oracleList   `json:"typeParameters,omitempty"`
	HeritageClauses *oracleList   `json:"heritageClauses,omitempty"`
	Members         *oracleList   `json:"members,omitempty"`
	Left            *oracleNode   `json:"left,omitempty"`
	Right           *oracleNode   `json:"right,omitempty"`
	TypeName        *oracleNode   `json:"typeName,omitempty"`
	TypeArguments   *oracleList   `json:"typeArguments,omitempty"`
	Literal         *oracleNode   `json:"literal,omitempty"`
	ElementType     *oracleNode   `json:"elementType,omitempty"`
	ObjectType      *oracleNode   `json:"objectType,omitempty"`
	IndexType       *oracleNode   `json:"indexType,omitempty"`
	Types           *oracleList   `json:"types,omitempty"`
	Operator        *int          `json:"operator,omitempty"`
	Operand         *oracleNode   `json:"operand,omitempty"`
	CheckType       *oracleNode   `json:"checkType,omitempty"`
	ExtendsType     *oracleNode   `json:"extendsType,omitempty"`
	TrueType        *oracleNode   `json:"trueType,omitempty"`
	FalseType       *oracleNode   `json:"falseType,omitempty"`
	Type            *oracleNode   `json:"type,omitempty"`
	TypeParameter   *oracleNode   `json:"typeParameter,omitempty"`
	Name            *oracleNode   `json:"name,omitempty"`
	Constraint      *oracleNode   `json:"constraint,omitempty"`
	Expression      *oracleNode   `json:"expression,omitempty"`
	DefaultType     *oracleNode   `json:"defaultType,omitempty"`
	AssertsModifier *oracleNode   `json:"assertsModifier,omitempty"`
	ParameterName   *oracleNode   `json:"parameterName,omitempty"`
	ExprName        *oracleNode   `json:"exprName,omitempty"`
	Elements        *oracleList   `json:"elements,omitempty"`
	DotDotDotToken  *oracleNode   `json:"dotDotDotToken,omitempty"`
	QuestionToken   *oracleNode   `json:"questionToken,omitempty"`
	IsTypeOf        *bool         `json:"isTypeOf,omitempty"`
	Argument        *oracleNode   `json:"argument,omitempty"`
	Attributes      *oracleNode   `json:"attributes,omitempty"`
	Qualifier       *oracleNode   `json:"qualifier,omitempty"`
	Children        []*oracleNode `json:"children,omitempty"`
}

type oracleState struct {
	Token                       int   `json:"token"`
	ScannerTokenStart           int   `json:"scannerTokenStart"`
	ScannerTokenEnd             int   `json:"scannerTokenEnd"`
	ScannerTokenFullStart       int   `json:"scannerTokenFullStart"`
	TokenFlags                  int64 `json:"tokenFlags"`
	SourceFlags                 int64 `json:"sourceFlags"`
	ContextFlags                int64 `json:"contextFlags"`
	HasParseError               bool  `json:"hasParseError"`
	StatementHasAwaitIdentifier bool  `json:"statementHasAwaitIdentifier"`
	IdentifierCount             int   `json:"identifierCount"`
	NodeCount                   int   `json:"nodeCount"`
	TextCount                   int   `json:"textCount"`
	TreeCount                   int   `json:"treeCount"`
	ParentsValid                bool  `json:"parentsValid"`
}

type oracleCaseResult struct {
	Name             string             `json:"name"`
	Node             *oracleNode        `json:"node"`
	State            oracleState        `json:"state"`
	ParseDiagnostics []oracleDiagnostic `json:"parseDiagnostics"`
	JSDiagnostics    []oracleDiagnostic `json:"jsDiagnostics"`
}

func TestTSCSTypeDeclsOracle(t *testing.T) {
	inputPath := os.Getenv("TSCS_TYPEDECLS_ORACLE_INPUT")
	outputPath := os.Getenv("TSCS_TYPEDECLS_ORACLE_OUTPUT")
	if inputPath == "" || outputPath == "" {
		t.Fatal("TSCS_TYPEDECLS_ORACLE_INPUT and TSCS_TYPEDECLS_ORACLE_OUTPUT are required")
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
		scriptKind := core.ScriptKindTS
		if testCase.ScriptKind == "JS" {
			scriptKind = core.ScriptKindJS
		}
		p := newParser()
		p.initializeState(ast.SourceFileParseOptions{}, testCase.Source, scriptKind)
		p.nextToken()
		node := p.parseDeclaration()

		seen := make(map[*ast.Node]bool)
		treeCount, parentsValid := inspectTypeDeclsTree(node, nil, seen)
		parseDiagnostics := make([]oracleDiagnostic, 0, len(p.diagnostics))
		for _, diagnostic := range p.diagnostics {
			parseDiagnostics = append(parseDiagnostics, oracleDiagnostic{
				Code: int(diagnostic.Code()),
				Pos:  diagnostic.Pos(),
				End:  diagnostic.End(),
			})
		}
		jsDiagnostics := make([]oracleDiagnostic, 0, len(p.jsDiagnostics))
		for _, diagnostic := range p.jsDiagnostics {
			jsDiagnostics = append(jsDiagnostics, oracleDiagnostic{
				Code: int(diagnostic.Code()),
				Pos:  diagnostic.Pos(),
				End:  diagnostic.End(),
			})
		}

		results = append(results, oracleCaseResult{
			Name: testCase.Name,
			Node: snapTypeDeclsNode(node),
			State: oracleState{
				Token:                       int(p.token),
				ScannerTokenStart:           p.scanner.TokenStart(),
				ScannerTokenEnd:             p.scanner.TokenEnd(),
				ScannerTokenFullStart:       p.scanner.TokenFullStart(),
				TokenFlags:                  int64(p.scanner.TokenFlags()),
				SourceFlags:                 int64(p.sourceFlags),
				ContextFlags:                int64(p.contextFlags),
				HasParseError:               p.hasParseError,
				StatementHasAwaitIdentifier: p.statementHasAwaitIdentifier,
				IdentifierCount:             p.identifierCount,
				NodeCount:                   p.factory.NodeCount(),
				TextCount:                   p.factory.TextCount(),
				TreeCount:                   treeCount,
				ParentsValid:                parentsValid,
			},
			ParseDiagnostics: parseDiagnostics,
			JSDiagnostics:    jsDiagnostics,
		})
	}

	outputBytes, err := json.Marshal(results)
	if err != nil {
		t.Fatalf("encode output: %v", err)
	}
	if err := os.WriteFile(outputPath, outputBytes, 0o600); err != nil {
		t.Fatalf("write oracle output: %v", err)
	}
}

func inspectTypeDeclsTree(node *ast.Node, parent *ast.Node, seen map[*ast.Node]bool) (int, bool) {
	if node == nil {
		return 0, true
	}
	valid := node.Parent == parent && !seen[node]
	seen[node] = true
	count := 1
	node.ForEachChild(func(child *ast.Node) bool {
		childCount, childValid := inspectTypeDeclsTree(child, node, seen)
		count += childCount
		valid = valid && childValid
		return false
	})
	return count, valid
}

func snapTypeDeclsNodeList(list *ast.NodeList) *oracleList {
	if list == nil {
		return nil
	}
	var nodes []*oracleNode
	if list.Nodes != nil {
		nodes = make([]*oracleNode, len(list.Nodes))
		for index, node := range list.Nodes {
			nodes[index] = snapTypeDeclsNode(node)
		}
	}
	return &oracleList{Pos: list.Pos(), End: list.End(), Nodes: nodes}
}

func snapTypeDeclsModifierList(list *ast.ModifierList) *oracleList {
	if list == nil {
		return nil
	}
	return snapTypeDeclsNodeList(&list.NodeList)
}

func snapTypeDeclsNode(node *ast.Node) *oracleNode {
	if node == nil {
		return nil
	}
	result := &oracleNode{
		Kind:  int(node.Kind),
		Pos:   node.Pos(),
		End:   node.End(),
		Flags: int64(node.Flags),
	}
	if modifiers := node.Modifiers(); modifiers != nil {
		result.Modifiers = snapTypeDeclsModifierList(modifiers)
	}

	switch node.Kind {
	case ast.KindIdentifier, ast.KindPrivateIdentifier:
		result.Text = typeDeclsStringPointer(node.Text())
	case ast.KindStringLiteral:
		data := node.AsStringLiteral()
		result.Text = typeDeclsStringPointer(data.Text)
		result.TokenFlags = typeDeclsInt64Pointer(int64(data.TokenFlags))
	case ast.KindNumericLiteral:
		data := node.AsNumericLiteral()
		result.Text = typeDeclsStringPointer(data.Text)
		result.TokenFlags = typeDeclsInt64Pointer(int64(data.TokenFlags))
	case ast.KindBigIntLiteral:
		data := node.AsBigIntLiteral()
		result.Text = typeDeclsStringPointer(data.Text)
		result.TokenFlags = typeDeclsInt64Pointer(int64(data.TokenFlags))
	case ast.KindNoSubstitutionTemplateLiteral:
		data := node.AsNoSubstitutionTemplateLiteral()
		result.Text = typeDeclsStringPointer(data.Text)
		result.TokenFlags = typeDeclsInt64Pointer(int64(data.TokenFlags))
		result.TemplateFlags = typeDeclsInt64Pointer(int64(data.TemplateFlags))
		result.RawText = typeDeclsStringPointer(data.RawText)
	case ast.KindHeritageClause:
		data := node.AsHeritageClause()
		result.Token = typeDeclsIntPointer(int(data.Token))
		result.Types = snapTypeDeclsNodeList(data.Types)
	case ast.KindInterfaceDeclaration:
		data := node.AsInterfaceDeclaration()
		result.Name = snapTypeDeclsNode(data.Name())
		result.TypeParameters = snapTypeDeclsNodeList(data.TypeParameters)
		result.HeritageClauses = snapTypeDeclsNodeList(data.HeritageClauses)
		result.Members = snapTypeDeclsNodeList(data.Members)
	case ast.KindTypeAliasDeclaration, ast.KindJSTypeAliasDeclaration:
		data := node.AsTypeAliasDeclaration()
		result.Name = snapTypeDeclsNode(data.Name())
		result.TypeParameters = snapTypeDeclsNodeList(data.TypeParameters)
		result.Type = snapTypeDeclsNode(data.Type)
	case ast.KindQualifiedName:
		data := node.AsQualifiedName()
		result.Left = snapTypeDeclsNode(data.Left)
		result.Right = snapTypeDeclsNode(data.Right)
	case ast.KindTypeReference:
		data := node.AsTypeReferenceNode()
		result.TypeName = snapTypeDeclsNode(data.TypeName)
		result.TypeArguments = snapTypeDeclsNodeList(data.TypeArguments)
	case ast.KindLiteralType:
		data := node.AsLiteralTypeNode()
		result.Literal = snapTypeDeclsNode(data.Literal)
	case ast.KindPrefixUnaryExpression:
		data := node.AsPrefixUnaryExpression()
		result.Operator = typeDeclsIntPointer(int(data.Operator))
		result.Operand = snapTypeDeclsNode(data.Operand)
	case ast.KindArrayType:
		data := node.AsArrayTypeNode()
		result.ElementType = snapTypeDeclsNode(data.ElementType)
	case ast.KindIndexedAccessType:
		data := node.AsIndexedAccessTypeNode()
		result.ObjectType = snapTypeDeclsNode(data.ObjectType)
		result.IndexType = snapTypeDeclsNode(data.IndexType)
	case ast.KindUnionType:
		data := node.AsUnionTypeNode()
		result.Types = snapTypeDeclsNodeList(data.Types)
	case ast.KindIntersectionType:
		data := node.AsIntersectionTypeNode()
		result.Types = snapTypeDeclsNodeList(data.Types)
	case ast.KindConditionalType:
		data := node.AsConditionalTypeNode()
		result.CheckType = snapTypeDeclsNode(data.CheckType)
		result.ExtendsType = snapTypeDeclsNode(data.ExtendsType)
		result.TrueType = snapTypeDeclsNode(data.TrueType)
		result.FalseType = snapTypeDeclsNode(data.FalseType)
	case ast.KindTypeOperator:
		data := node.AsTypeOperatorNode()
		result.Operator = typeDeclsIntPointer(int(data.Operator))
		result.Type = snapTypeDeclsNode(data.Type)
	case ast.KindInferType:
		data := node.AsInferTypeNode()
		result.TypeParameter = snapTypeDeclsNode(data.TypeParameter)
	case ast.KindTypeParameter:
		data := node.AsTypeParameterDeclaration()
		result.Name = snapTypeDeclsNode(data.Name())
		result.Constraint = snapTypeDeclsNode(data.Constraint)
		result.Expression = snapTypeDeclsNode(data.Expression)
		result.DefaultType = snapTypeDeclsNode(data.DefaultType)
	case ast.KindTypePredicate:
		data := node.AsTypePredicateNode()
		result.AssertsModifier = snapTypeDeclsNode(data.AssertsModifier)
		result.ParameterName = snapTypeDeclsNode(data.ParameterName)
		result.Type = snapTypeDeclsNode(data.Type)
	case ast.KindTypeQuery:
		data := node.AsTypeQueryNode()
		result.ExprName = snapTypeDeclsNode(data.ExprName)
		result.TypeArguments = snapTypeDeclsNodeList(data.TypeArguments)
	case ast.KindTupleType:
		data := node.AsTupleTypeNode()
		result.Elements = snapTypeDeclsNodeList(data.Elements)
	case ast.KindNamedTupleMember:
		data := node.AsNamedTupleMember()
		result.DotDotDotToken = snapTypeDeclsNode(data.DotDotDotToken)
		result.Name = snapTypeDeclsNode(data.Name())
		result.QuestionToken = snapTypeDeclsNode(data.QuestionToken)
		result.Type = snapTypeDeclsNode(data.Type)
	case ast.KindOptionalType:
		data := node.AsOptionalTypeNode()
		result.Type = snapTypeDeclsNode(data.Type)
	case ast.KindRestType:
		data := node.AsRestTypeNode()
		result.Type = snapTypeDeclsNode(data.Type)
	case ast.KindParenthesizedType:
		data := node.AsParenthesizedTypeNode()
		result.Type = snapTypeDeclsNode(data.Type)
	case ast.KindJSDocNullableType:
		data := node.AsJSDocNullableType()
		result.Type = snapTypeDeclsNode(data.Type)
	case ast.KindJSDocNonNullableType:
		data := node.AsJSDocNonNullableType()
		result.Type = snapTypeDeclsNode(data.Type)
	case ast.KindImportType:
		data := node.AsImportTypeNode()
		result.IsTypeOf = typeDeclsBoolPointer(data.IsTypeOf)
		result.Argument = snapTypeDeclsNode(data.Argument)
		result.Attributes = snapTypeDeclsNode(data.Attributes)
		result.Qualifier = snapTypeDeclsNode(data.Qualifier)
		result.TypeArguments = snapTypeDeclsNodeList(data.TypeArguments)
	default:
		node.ForEachChild(func(child *ast.Node) bool {
			result.Children = append(result.Children, snapTypeDeclsNode(child))
			return false
		})
	}

	return result
}

func typeDeclsStringPointer(value string) *string { return &value }
func typeDeclsIntPointer(value int) *int          { return &value }
func typeDeclsInt64Pointer(value int64) *int64    { return &value }
func typeDeclsBoolPointer(value bool) *bool       { return &value }
