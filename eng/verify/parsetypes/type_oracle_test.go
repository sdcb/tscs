// Apache-2.0 modifications: verification-only overlay test for the read-only
// microsoft/TypeScript v7.1.2 Go parser. It emits AST and parser-state snapshots
// for direct comparison with TypeScriptCS.Parser.Parser.ParseType.
package parser

import (
	"encoding/json"
	"os"
	"testing"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/core"
)

type oracleCaseInput struct {
	Name         string `json:"name"`
	Source       string `json:"source"`
	ContextFlags uint32 `json:"contextFlags"`
}

type oracleDiagnostic struct {
	Code               int                `json:"code"`
	Category           int                `json:"category"`
	Pos                int                `json:"pos"`
	End                int                `json:"end"`
	MessageKey         string             `json:"messageKey"`
	MessageText        string             `json:"messageText"`
	Args               []string           `json:"args"`
	MessageChain       []oracleDiagnostic `json:"messageChain"`
	RelatedInformation []oracleDiagnostic `json:"relatedInformation"`
}

type oracleList struct {
	Pos   int            `json:"pos"`
	End   int            `json:"end"`
	Nodes []*oracleNode  `json:"nodes"`
}

type oracleNode struct {
	Kind          int             `json:"kind"`
	Pos           int             `json:"pos"`
	End           int             `json:"end"`
	Flags         int64           `json:"flags"`
	Text          *string         `json:"text"`
	TokenFlags    *int64          `json:"tokenFlags"`
	TemplateFlags *int64          `json:"templateFlags"`
	RawText       *string         `json:"rawText"`
	Left          *oracleNode     `json:"left"`
	Right         *oracleNode     `json:"right"`
	TypeName      *oracleNode     `json:"typeName"`
	TypeArguments *oracleList     `json:"typeArguments"`
	TypeParameters *oracleList    `json:"typeParameters"`
	Parameters    *oracleList     `json:"parameters"`
	PropertyName  *oracleNode     `json:"propertyName"`
	Literal       *oracleNode     `json:"literal"`
	Initializer   *oracleNode     `json:"initializer"`
	ElementType   *oracleNode     `json:"elementType"`
	ObjectType    *oracleNode     `json:"objectType"`
	IndexType     *oracleNode     `json:"indexType"`
	Types         *oracleList     `json:"types"`
	CheckType     *oracleNode     `json:"checkType"`
	ExtendsType   *oracleNode     `json:"extendsType"`
	TrueType      *oracleNode     `json:"trueType"`
	FalseType     *oracleNode     `json:"falseType"`
	Operator      *int            `json:"operator"`
	Operand       *oracleNode     `json:"operand"`
	Type          *oracleNode     `json:"type"`
	TypeParameter *oracleNode     `json:"typeParameter"`
	Name          *oracleNode     `json:"name"`
	Constraint    *oracleNode     `json:"constraint"`
	Expression    *oracleNode     `json:"expression"`
	DefaultType   *oracleNode     `json:"defaultType"`
	Modifiers     *oracleList     `json:"modifiers"`
	Members       *oracleList     `json:"members"`
	ReadonlyToken *oracleNode     `json:"readonlyToken"`
	NameType      *oracleNode     `json:"nameType"`
	PostfixToken  *oracleNode     `json:"postfixToken"`
	FullSignature *oracleNode     `json:"fullSignature"`
	Body          *oracleNode     `json:"body"`
	AssertsModifier *oracleNode   `json:"assertsModifier"`
	ParameterName *oracleNode     `json:"parameterName"`
	ExprName      *oracleNode     `json:"exprName"`
	Elements      *oracleList     `json:"elements"`
	Head          *oracleNode     `json:"head"`
	TemplateSpans *oracleList     `json:"templateSpans"`
	DotDotDotToken *oracleNode    `json:"dotDotDotToken"`
	QuestionToken *oracleNode     `json:"questionToken"`
	IsTypeOf      *bool           `json:"isTypeOf"`
	Argument      *oracleNode     `json:"argument"`
	Attributes    *oracleNode     `json:"attributes"`
	AttributeNodes *oracleList    `json:"attributeNodes"`
	Qualifier     *oracleNode     `json:"qualifier"`
	SyntaxToken   *int            `json:"syntaxToken"`
	MultiLine     *bool           `json:"multiLine"`
	Children      []*oracleNode   `json:"children"`
}

type oracleState struct {
	Token                       int    `json:"token"`
	ScannerTokenStart           int    `json:"scannerTokenStart"`
	ScannerTokenEnd             int    `json:"scannerTokenEnd"`
	ScannerTokenFullStart       int    `json:"scannerTokenFullStart"`
	TokenFlags                  int64  `json:"tokenFlags"`
	SourceFlags                 int64  `json:"sourceFlags"`
	ContextFlags                int64  `json:"contextFlags"`
	HasParseError               bool   `json:"hasParseError"`
	StatementHasAwaitIdentifier bool   `json:"statementHasAwaitIdentifier"`
	IdentifierCount             int    `json:"identifierCount"`
	NodeCount                   int    `json:"nodeCount"`
	TextCount                   int    `json:"textCount"`
	TreeCount                   int    `json:"treeCount"`
	ParentsValid                bool   `json:"parentsValid"`
}

type oracleCaseResult struct {
	Name        string             `json:"name"`
	Node        *oracleNode        `json:"node"`
	State       oracleState        `json:"state"`
	Diagnostics []oracleDiagnostic `json:"diagnostics"`
}

func TestTSCSTypeOracle(t *testing.T) {
	inputPath := os.Getenv("TSCS_TYPE_ORACLE_INPUT")
	outputPath := os.Getenv("TSCS_TYPE_ORACLE_OUTPUT")
	if inputPath == "" || outputPath == "" {
		t.Fatal("TSCS_TYPE_ORACLE_INPUT and TSCS_TYPE_ORACLE_OUTPUT are required")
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
		p.contextFlags = ast.NodeFlags(testCase.ContextFlags)
		p.nextToken()
		node := p.parseType()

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
				HasParseError:               p.hasParseError,
				StatementHasAwaitIdentifier: p.statementHasAwaitIdentifier,
				IdentifierCount:             p.identifierCount,
				NodeCount:                   p.factory.NodeCount(),
				TextCount:                   p.factory.TextCount(),
				TreeCount:                   treeCount,
				ParentsValid:                parentsValid,
			},
			Diagnostics: snapDiagnosticsOrEmpty(p.diagnostics),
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

func snapDiagnosticsOrEmpty(diagnostics []*ast.Diagnostic) []oracleDiagnostic {
	if diagnostics == nil {
		return []oracleDiagnostic{}
	}
	return snapDiagnostics(diagnostics)
}

func snapDiagnostics(diagnostics []*ast.Diagnostic) []oracleDiagnostic {
	if diagnostics == nil {
		return nil
	}
	result := make([]oracleDiagnostic, len(diagnostics))
	for index, diagnostic := range diagnostics {
		result[index] = oracleDiagnostic{
			Code:               int(diagnostic.Code()),
			Category:           int(diagnostic.Category()),
			Pos:                diagnostic.Pos(),
			End:                diagnostic.End(),
			MessageKey:         string(diagnostic.MessageKey()),
			MessageText:        diagnostic.MessageText(),
			Args:               diagnostic.MessageArgs(),
			MessageChain:       snapDiagnostics(diagnostic.MessageChain()),
			RelatedInformation: snapDiagnostics(diagnostic.RelatedInformation()),
		}
	}
	return result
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
	case ast.KindNoSubstitutionTemplateLiteral:
		data := node.AsNoSubstitutionTemplateLiteral()
		result.Text = stringPointer(data.Text)
		result.TokenFlags = int64Pointer(int64(data.TokenFlags))
		result.TemplateFlags = int64Pointer(int64(data.TemplateFlags))
		result.RawText = stringPointer(data.RawText)
	case ast.KindTemplateHead:
		data := node.AsTemplateHead()
		result.Text = stringPointer(data.Text)
		result.TemplateFlags = int64Pointer(int64(data.TemplateFlags))
		result.RawText = stringPointer(data.RawText)
	case ast.KindTemplateMiddle:
		data := node.AsTemplateMiddle()
		result.Text = stringPointer(data.Text)
		result.TemplateFlags = int64Pointer(int64(data.TemplateFlags))
		result.RawText = stringPointer(data.RawText)
	case ast.KindTemplateTail:
		data := node.AsTemplateTail()
		result.Text = stringPointer(data.Text)
		result.TemplateFlags = int64Pointer(int64(data.TemplateFlags))
		result.RawText = stringPointer(data.RawText)
	case ast.KindTemplateLiteralType:
		data := node.AsTemplateLiteralTypeNode()
		result.Head = snapNode(data.Head)
		result.TemplateSpans = snapNodeList(data.TemplateSpans)
	case ast.KindTemplateLiteralTypeSpan:
		data := node.AsTemplateLiteralTypeSpan()
		result.Type = snapNode(data.Type)
		result.Literal = snapNode(data.Literal)
	case ast.KindComputedPropertyName:
		data := node.AsComputedPropertyName()
		result.Expression = snapNode(data.Expression)
	case ast.KindArrayBindingPattern, ast.KindObjectBindingPattern:
		data := node.AsBindingPattern()
		result.Elements = snapNodeList(data.Elements)
	case ast.KindBindingElement:
		data := node.AsBindingElement()
		result.DotDotDotToken = snapNode(data.DotDotDotToken)
		result.PropertyName = snapNode(data.PropertyName)
		result.Name = snapNode(data.Name())
		result.Initializer = snapNode(data.Initializer)
	case ast.KindQualifiedName:
		data := node.AsQualifiedName()
		result.Left = snapNode(data.Left)
		result.Right = snapNode(data.Right)
	case ast.KindTypeReference:
		data := node.AsTypeReferenceNode()
		result.TypeName = snapNode(data.TypeName)
		result.TypeArguments = snapNodeList(data.TypeArguments)
	case ast.KindLiteralType:
		data := node.AsLiteralTypeNode()
		result.Literal = snapNode(data.Literal)
	case ast.KindPrefixUnaryExpression:
		data := node.AsPrefixUnaryExpression()
		result.Operator = intPointer(int(data.Operator))
		result.Operand = snapNode(data.Operand)
	case ast.KindArrayType:
		data := node.AsArrayTypeNode()
		result.ElementType = snapNode(data.ElementType)
	case ast.KindIndexedAccessType:
		data := node.AsIndexedAccessTypeNode()
		result.ObjectType = snapNode(data.ObjectType)
		result.IndexType = snapNode(data.IndexType)
	case ast.KindUnionType:
		data := node.AsUnionTypeNode()
		result.Types = snapNodeList(data.Types)
	case ast.KindIntersectionType:
		data := node.AsIntersectionTypeNode()
		result.Types = snapNodeList(data.Types)
	case ast.KindConditionalType:
		data := node.AsConditionalTypeNode()
		result.CheckType = snapNode(data.CheckType)
		result.ExtendsType = snapNode(data.ExtendsType)
		result.TrueType = snapNode(data.TrueType)
		result.FalseType = snapNode(data.FalseType)
	case ast.KindTypeOperator:
		data := node.AsTypeOperatorNode()
		result.Operator = intPointer(int(data.Operator))
		result.Type = snapNode(data.Type)
	case ast.KindInferType:
		data := node.AsInferTypeNode()
		result.TypeParameter = snapNode(data.TypeParameter)
	case ast.KindTypeParameter:
		data := node.AsTypeParameterDeclaration()
		result.Name = snapNode(data.Name())
		result.Constraint = snapNode(data.Constraint)
		result.Expression = snapNode(data.Expression)
		result.DefaultType = snapNode(data.DefaultType)
		result.Modifiers = snapModifierList(data.Modifiers())
	case ast.KindParameter:
		data := node.AsParameterDeclaration()
		result.Modifiers = snapModifierList(data.Modifiers())
		result.DotDotDotToken = snapNode(data.DotDotDotToken)
		result.Name = snapNode(data.Name())
		result.QuestionToken = snapNode(data.QuestionToken)
		result.Type = snapNode(data.Type)
		result.Initializer = snapNode(data.Initializer)
	case ast.KindDecorator:
		data := node.AsDecorator()
		result.Expression = snapNode(data.Expression)
	case ast.KindFunctionType:
		data := node.AsFunctionTypeNode()
		result.Modifiers = snapModifierList(data.Modifiers())
		result.TypeParameters = snapNodeList(data.TypeParameters)
		result.Parameters = snapNodeList(data.Parameters)
		result.Type = snapNode(data.Type)
	case ast.KindConstructorType:
		data := node.AsConstructorTypeNode()
		result.Modifiers = snapModifierList(data.Modifiers())
		result.TypeParameters = snapNodeList(data.TypeParameters)
		result.Parameters = snapNodeList(data.Parameters)
		result.Type = snapNode(data.Type)
	case ast.KindTypeLiteral:
		data := node.AsTypeLiteralNode()
		result.Members = snapNodeList(data.Members)
	case ast.KindMappedType:
		data := node.AsMappedTypeNode()
		result.ReadonlyToken = snapNode(data.ReadonlyToken)
		result.TypeParameter = snapNode(data.TypeParameter)
		result.NameType = snapNode(data.NameType)
		result.QuestionToken = snapNode(data.QuestionToken)
		result.Type = snapNode(data.Type)
		result.Members = snapNodeList(data.Members)
	case ast.KindCallSignature:
		data := node.AsCallSignatureDeclaration()
		result.TypeParameters = snapNodeList(data.TypeParameters)
		result.Parameters = snapNodeList(data.Parameters)
		result.Type = snapNode(data.Type)
	case ast.KindConstructSignature:
		data := node.AsConstructSignatureDeclaration()
		result.TypeParameters = snapNodeList(data.TypeParameters)
		result.Parameters = snapNodeList(data.Parameters)
		result.Type = snapNode(data.Type)
	case ast.KindIndexSignature:
		data := node.AsIndexSignatureDeclaration()
		result.Modifiers = snapModifierList(data.Modifiers())
		result.Parameters = snapNodeList(data.Parameters)
		result.Type = snapNode(data.Type)
	case ast.KindMethodSignature:
		data := node.AsMethodSignatureDeclaration()
		result.Modifiers = snapModifierList(data.Modifiers())
		result.Name = snapNode(data.Name())
		result.PostfixToken = snapNode(data.PostfixToken)
		result.TypeParameters = snapNodeList(data.TypeParameters)
		result.Parameters = snapNodeList(data.Parameters)
		result.Type = snapNode(data.Type)
	case ast.KindPropertySignature:
		data := node.AsPropertySignatureDeclaration()
		result.Modifiers = snapModifierList(data.Modifiers())
		result.Name = snapNode(data.Name())
		result.PostfixToken = snapNode(data.PostfixToken)
		result.Type = snapNode(data.Type)
		result.Initializer = snapNode(data.Initializer)
	case ast.KindGetAccessor:
		data := node.AsGetAccessorDeclaration()
		result.Modifiers = snapModifierList(data.Modifiers())
		result.Name = snapNode(data.Name())
		result.TypeParameters = snapNodeList(data.TypeParameters)
		result.Parameters = snapNodeList(data.Parameters)
		result.Type = snapNode(data.Type)
		result.FullSignature = snapNode(data.FullSignature)
		result.Body = snapNode(data.Body)
	case ast.KindSetAccessor:
		data := node.AsSetAccessorDeclaration()
		result.Modifiers = snapModifierList(data.Modifiers())
		result.Name = snapNode(data.Name())
		result.TypeParameters = snapNodeList(data.TypeParameters)
		result.Parameters = snapNodeList(data.Parameters)
		result.Type = snapNode(data.Type)
		result.FullSignature = snapNode(data.FullSignature)
		result.Body = snapNode(data.Body)
	case ast.KindTypePredicate:
		data := node.AsTypePredicateNode()
		result.AssertsModifier = snapNode(data.AssertsModifier)
		result.ParameterName = snapNode(data.ParameterName)
		result.Type = snapNode(data.Type)
	case ast.KindTypeQuery:
		data := node.AsTypeQueryNode()
		result.ExprName = snapNode(data.ExprName)
		result.TypeArguments = snapNodeList(data.TypeArguments)
	case ast.KindTupleType:
		data := node.AsTupleTypeNode()
		result.Elements = snapNodeList(data.Elements)
	case ast.KindNamedTupleMember:
		data := node.AsNamedTupleMember()
		result.DotDotDotToken = snapNode(data.DotDotDotToken)
		result.Name = snapNode(data.Name())
		result.QuestionToken = snapNode(data.QuestionToken)
		result.Type = snapNode(data.Type)
	case ast.KindOptionalType:
		data := node.AsOptionalTypeNode()
		result.Type = snapNode(data.Type)
	case ast.KindRestType:
		data := node.AsRestTypeNode()
		result.Type = snapNode(data.Type)
	case ast.KindParenthesizedType:
		data := node.AsParenthesizedTypeNode()
		result.Type = snapNode(data.Type)
	case ast.KindJSDocNullableType:
		data := node.AsJSDocNullableType()
		result.Type = snapNode(data.Type)
	case ast.KindJSDocNonNullableType:
		data := node.AsJSDocNonNullableType()
		result.Type = snapNode(data.Type)
	case ast.KindImportType:
		data := node.AsImportTypeNode()
		result.IsTypeOf = boolPointer(data.IsTypeOf)
		result.Argument = snapNode(data.Argument)
		result.Attributes = snapNode(data.Attributes)
		result.Qualifier = snapNode(data.Qualifier)
		result.TypeArguments = snapNodeList(data.TypeArguments)
	case ast.KindImportAttribute:
		data := node.AsImportAttribute()
		result.Name = snapNode(data.Name())
		result.Initializer = snapNode(data.Value)
	case ast.KindImportAttributes:
		data := node.AsImportAttributes()
		syntaxToken := int(data.Token)
		result.SyntaxToken = &syntaxToken
		result.AttributeNodes = snapNodeList(data.Attributes)
		result.MultiLine = boolPointer(data.MultiLine)
	default:
		node.ForEachChild(func(child *ast.Node) bool {
			result.Children = append(result.Children, snapNode(child))
			return false
		})
	}

	return result
}

func stringPointer(value string) *string { return &value }
func intPointer(value int) *int { return &value }
func int64Pointer(value int64) *int64 { return &value }
func boolPointer(value bool) *bool { return &value }
