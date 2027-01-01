// Apache-2.0 modifications: verification-only overlay test for the read-only
// microsoft/TypeScript v7.1.2 Go parser. It emits left-hand-side AST, parser-state,
// parser-diagnostic, and JavaScript-diagnostic snapshots for production comparison.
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
	ScriptKind   string `json:"scriptKind"`
	ContextFlags uint32 `json:"contextFlags"`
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
	Kind               int           `json:"kind"`
	Pos                int           `json:"pos"`
	End                int           `json:"end"`
	Flags              int64         `json:"flags"`
	Text               *string       `json:"text"`
	TokenFlags         *int64        `json:"tokenFlags"`
	TemplateFlags      *int64        `json:"templateFlags"`
	RawText            *string       `json:"rawText"`
	Expression         *oracleNode   `json:"expression"`
	QuestionDotToken   *oracleNode   `json:"questionDotToken"`
	QuestionToken      *oracleNode   `json:"questionToken"`
	Name               *oracleNode   `json:"name"`
	ArgumentExpression *oracleNode   `json:"argumentExpression"`
	Tag                *oracleNode   `json:"tag"`
	Template           *oracleNode   `json:"template"`
	Head               *oracleNode   `json:"head"`
	TypeArguments      *oracleList   `json:"typeArguments"`
	Arguments          *oracleList   `json:"arguments"`
	TemplateSpans      *oracleList   `json:"templateSpans"`
	Left               *oracleNode   `json:"left"`
	OperatorToken      *oracleNode   `json:"operatorToken"`
	Right              *oracleNode   `json:"right"`
	Condition          *oracleNode   `json:"condition"`
	WhenTrue           *oracleNode   `json:"whenTrue"`
	ColonToken         *oracleNode   `json:"colonToken"`
	WhenFalse          *oracleNode   `json:"whenFalse"`
	Literal            *oracleNode   `json:"literal"`
	Children           []*oracleNode `json:"children"`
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
	Name          string             `json:"name"`
	Node          *oracleNode        `json:"node"`
	State         oracleState        `json:"state"`
	Diagnostics   []oracleDiagnostic `json:"diagnostics"`
	JsDiagnostics []oracleDiagnostic `json:"jsDiagnostics"`
}

func TestTSCSMemberOracle(t *testing.T) {
	inputPath := os.Getenv("TSCS_MEMBER_ORACLE_INPUT")
	outputPath := os.Getenv("TSCS_MEMBER_ORACLE_OUTPUT")
	if inputPath == "" || outputPath == "" {
		t.Fatal("TSCS_MEMBER_ORACLE_INPUT and TSCS_MEMBER_ORACLE_OUTPUT are required")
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
		if testCase.ScriptKind == "js" {
			scriptKind = core.ScriptKindJS
		}

		p := newParser()
		p.initializeState(ast.SourceFileParseOptions{}, testCase.Source, scriptKind)
		p.contextFlags |= ast.NodeFlags(testCase.ContextFlags)
		p.nextToken()
		node := p.parseLeftHandSideExpressionOrHigher()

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
			Diagnostics:   snapDiagnostics(p.diagnostics),
			JsDiagnostics: snapDiagnostics(p.jsDiagnostics),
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

func snapDiagnostics(diagnostics []*ast.Diagnostic) []oracleDiagnostic {
	result := make([]oracleDiagnostic, 0, len(diagnostics))
	for _, diagnostic := range diagnostics {
		result = append(result, oracleDiagnostic{
			Code: int(diagnostic.Code()),
			Pos:  diagnostic.Pos(),
			End:  diagnostic.End(),
		})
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
		result.TokenFlags = int64Pointer(int64(data.TokenFlags))
		result.TemplateFlags = int64Pointer(int64(data.TemplateFlags))
		result.RawText = stringPointer(data.RawText)
	case ast.KindTemplateMiddle:
		data := node.AsTemplateMiddle()
		result.Text = stringPointer(data.Text)
		result.TokenFlags = int64Pointer(int64(data.TokenFlags))
		result.TemplateFlags = int64Pointer(int64(data.TemplateFlags))
		result.RawText = stringPointer(data.RawText)
	case ast.KindTemplateTail:
		data := node.AsTemplateTail()
		result.Text = stringPointer(data.Text)
		result.TokenFlags = int64Pointer(int64(data.TokenFlags))
		result.TemplateFlags = int64Pointer(int64(data.TemplateFlags))
		result.RawText = stringPointer(data.RawText)
	case ast.KindPropertyAccessExpression:
		data := node.AsPropertyAccessExpression()
		result.Expression = snapNode(data.Expression)
		result.QuestionDotToken = snapNode(data.QuestionDotToken)
		result.Name = snapNode(data.Name())
	case ast.KindElementAccessExpression:
		data := node.AsElementAccessExpression()
		result.Expression = snapNode(data.Expression)
		result.QuestionDotToken = snapNode(data.QuestionDotToken)
		result.ArgumentExpression = snapNode(data.ArgumentExpression)
	case ast.KindCallExpression:
		data := node.AsCallExpression()
		result.Expression = snapNode(data.Expression)
		result.QuestionDotToken = snapNode(data.QuestionDotToken)
		result.TypeArguments = snapNodeList(data.TypeArguments)
		result.Arguments = snapNodeList(data.Arguments)
	case ast.KindExpressionWithTypeArguments:
		data := node.AsExpressionWithTypeArguments()
		result.Expression = snapNode(data.Expression)
		result.TypeArguments = snapNodeList(data.TypeArguments)
	case ast.KindNonNullExpression:
		result.Expression = snapNode(node.AsNonNullExpression().Expression)
	case ast.KindSpreadElement:
		result.Expression = snapNode(node.AsSpreadElement().Expression)
	case ast.KindNewExpression:
		data := node.AsNewExpression()
		result.Expression = snapNode(data.Expression)
		result.TypeArguments = snapNodeList(data.TypeArguments)
		result.Arguments = snapNodeList(data.Arguments)
	case ast.KindTaggedTemplateExpression:
		data := node.AsTaggedTemplateExpression()
		result.Tag = snapNode(data.Tag)
		result.QuestionDotToken = snapNode(data.QuestionDotToken)
		result.TypeArguments = snapNodeList(data.TypeArguments)
		result.Template = snapNode(data.Template)
	case ast.KindTemplateExpression:
		data := node.AsTemplateExpression()
		result.Head = snapNode(data.Head)
		result.TemplateSpans = snapNodeList(data.TemplateSpans)
	case ast.KindTemplateSpan:
		data := node.AsTemplateSpan()
		result.Expression = snapNode(data.Expression)
		result.Literal = snapNode(data.Literal)
	case ast.KindBinaryExpression:
		data := node.AsBinaryExpression()
		result.Left = snapNode(data.Left)
		result.OperatorToken = snapNode(data.OperatorToken)
		result.Right = snapNode(data.Right)
	case ast.KindConditionalExpression:
		data := node.AsConditionalExpression()
		result.Condition = snapNode(data.Condition)
		result.QuestionToken = snapNode(data.QuestionToken)
		result.WhenTrue = snapNode(data.WhenTrue)
		result.ColonToken = snapNode(data.ColonToken)
		result.WhenFalse = snapNode(data.WhenFalse)
	default:
		node.ForEachChild(func(child *ast.Node) bool {
			result.Children = append(result.Children, snapNode(child))
			return false
		})
	}

	return result
}

func stringPointer(value string) *string { return &value }
func int64Pointer(value int64) *int64    { return &value }
