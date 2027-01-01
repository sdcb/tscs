// Derived from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/parser/parser.go.
// Licensed under the Apache License, Version 2.0; modified for TypeScriptCS.
// Apache-2.0 modifications: verification-only overlay test that invokes the locked upstream
// checkJSSyntax implementation on real nodes and parses source fixtures for differential checks.

package parser

import (
	"encoding/json"
	"os"
	"strings"
	"testing"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
)

const oracleDirectSource = "xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx"

type oracleInput struct {
	Direct  []string           `json:"direct"`
	Sources []oracleSourceCase `json:"sources"`
}

type oracleSourceCase struct {
	Name       string `json:"name"`
	Source     string `json:"source"`
	ScriptKind string `json:"scriptKind"`
}

type oracleDiagnostic struct {
	Code     int                `json:"code"`
	Category int                `json:"category"`
	Pos      int                `json:"pos"`
	End      int                `json:"end"`
	Key      string             `json:"key"`
	Args     []string           `json:"args"`
	Message  string             `json:"message"`
	FileSet  bool               `json:"fileSet"`
	Related  []oracleDiagnostic `json:"related"`
}

type oracleResult struct {
	Name             string             `json:"name"`
	Diagnostics      []oracleDiagnostic `json:"diagnostics"`
	ParseDiagnostics []oracleDiagnostic `json:"parseDiagnostics"`
	Nodes            []oracleNode       `json:"nodes"`
}

type oracleNode struct {
	Kind  int    `json:"kind"`
	Pos   int    `json:"pos"`
	End   int    `json:"end"`
	Flags uint32 `json:"flags"`
}

type oracleOutput struct {
	Direct  []oracleResult `json:"direct"`
	Sources []oracleResult `json:"sources"`
}

type oracleModifier struct {
	Kind  ast.Kind
	Flags ast.NodeFlags
}

func TestTSCSJSSyntaxOracle(t *testing.T) {
	inputPath := os.Getenv("TSCS_JSSYNTAX_ORACLE_INPUT")
	outputPath := os.Getenv("TSCS_JSSYNTAX_ORACLE_OUTPUT")
	if inputPath == "" || outputPath == "" {
		t.Fatal("TSCS_JSSYNTAX_ORACLE_INPUT and TSCS_JSSYNTAX_ORACLE_OUTPUT are required")
	}

	inputBytes, err := os.ReadFile(inputPath)
	if err != nil {
		t.Fatalf("read input: %v", err)
	}
	var input oracleInput
	if err := json.Unmarshal(inputBytes, &input); err != nil {
		t.Fatalf("decode input: %v", err)
	}

	output := oracleOutput{
		Direct:  make([]oracleResult, 0, len(input.Direct)),
		Sources: make([]oracleResult, 0, len(input.Sources)),
	}
	for _, name := range input.Direct {
		output.Direct = append(output.Direct, runOracleDirectCase(t, name))
	}
	for _, item := range input.Sources {
		output.Sources = append(output.Sources, runOracleSourceCase(t, item))
	}

	outputBytes, err := json.Marshal(output)
	if err != nil {
		t.Fatalf("encode output: %v", err)
	}
	if err := os.WriteFile(outputPath, outputBytes, 0o600); err != nil {
		t.Fatalf("write output: %v", err)
	}
}

func runOracleDirectCase(t *testing.T, name string) oracleResult {
	source, scriptKind, nodes := buildOracleDirectCase(t, name)
	p := newParser()
	p.initializeState(ast.SourceFileParseOptions{}, source, scriptKind)
	p.nextToken()
	for _, node := range nodes {
		if result := p.checkJSSyntax(node); result != node {
			t.Fatalf("direct case %q: checkJSSyntax must return the same node identity", name)
		}
	}

	file := oracleSourceFile(p, source)
	if p.contextFlags&ast.NodeFlagsJavaScriptFile != 0 {
		file.SetJSDiagnostics(attachFileToDiagnostics(p.jsDiagnostics, file))
	}
	return oracleResult{Name: name, Diagnostics: snapshotOracleDiagnostics(file.JSDiagnostics())}
}

func runOracleSourceCase(t *testing.T, item oracleSourceCase) oracleResult {
	kind := core.ScriptKindJS
	ext := ".js"
	if item.ScriptKind == "TS" {
		kind = core.ScriptKindTS
		ext = ".ts"
	}
	fileName := tspath.RootedFilePathFromNormalized("/oracle/jssyntax" + ext)
	opts := ast.SourceFileParseOptions{
		FileName: fileName,
		PathKey:  tspath.CaseSensitive.PathKey(fileName.AsPath()),
	}
	source := ParseSourceFile(opts, item.Source, kind)
	return oracleResult{
		Name:             item.Name,
		Diagnostics:      snapshotOracleDiagnostics(source.JSDiagnostics()),
		ParseDiagnostics: snapshotOracleDiagnostics(source.Diagnostics()),
		Nodes:            snapshotOracleNodes(source.AsNode()),
	}
}

func snapshotOracleNodes(root *ast.Node) []oracleNode {
	nodes := make([]oracleNode, 0, 64)
	var visit func(*ast.Node)
	visit = func(node *ast.Node) {
		nodes = append(nodes, oracleNode{
			Kind:  int(node.Kind),
			Pos:   node.Pos(),
			End:   node.End(),
			Flags: uint32(node.Flags),
		})
		node.ForEachChild(func(child *ast.Node) bool {
			visit(child)
			return false
		})
	}
	visit(root)
	return nodes
}

func oracleSourceFile(p *Parser, source string) *ast.SourceFile {
	end := len(source)
	statements := p.newNodeList(core.NewTextRange(0, end), []*ast.Node{})
	eof := p.finishNodeWithEnd(p.factory.NewToken(ast.KindEndOfFile), end, end)
	node := p.finishNodeWithEnd(
		p.factory.NewSourceFile(ast.SourceFileParseOptions{}, source, statements, eof),
		0,
		end)
	return node.AsSourceFile()
}

func snapshotOracleDiagnostics(diagnostics []*ast.Diagnostic) []oracleDiagnostic {
	if diagnostics == nil {
		return nil
	}
	result := make([]oracleDiagnostic, 0, len(diagnostics))
	for _, diagnostic := range diagnostics {
		result = append(result, snapshotOracleDiagnostic(diagnostic))
	}
	return result
}

func snapshotOracleDiagnostic(diagnostic *ast.Diagnostic) oracleDiagnostic {
	result := oracleDiagnostic{
		Code:     int(diagnostic.Code()),
		Category: int(diagnostic.Category()),
		Pos:      diagnostic.Pos(),
		End:      diagnostic.End(),
		Key:      string(diagnostic.MessageKey()),
		Message:  diagnostic.String(),
		FileSet:  diagnostic.File() != nil,
	}
	if args := diagnostic.MessageArgs(); args != nil {
		result.Args = append([]string{}, args...)
	}
	if related := diagnostic.RelatedInformation(); related != nil {
		result.Related = make([]oracleDiagnostic, 0, len(related))
		for _, item := range related {
			result.Related = append(result.Related, snapshotOracleDiagnostic(item))
		}
	}
	return result
}

func oracleNewParser(source string, scriptKind core.ScriptKind) *Parser {
	p := newParser()
	p.initializeState(ast.SourceFileParseOptions{}, source, scriptKind)
	p.nextToken()
	return p
}

func oracleFinish(p *Parser, node *ast.Node, pos int, end int, flags ast.NodeFlags) *ast.Node {
	result := p.finishNodeWithEnd(node, pos, end)
	result.Flags |= flags
	return result
}

func oracleToken(p *Parser, kind ast.Kind, pos int, end int, flags ast.NodeFlags) *ast.Node {
	var node *ast.Node
	if kind == ast.KindDecorator {
		node = p.factory.NewDecorator(nil)
	} else {
		node = p.factory.NewToken(kind)
	}
	return oracleFinish(p, node, pos, end, flags)
}

func oracleIdentifier(p *Parser, text string, pos int, end int) *ast.Node {
	return oracleFinish(p, p.factory.NewIdentifier(text), pos, end, ast.NodeFlagsNone)
}

func oracleType(p *Parser, pos int, end int, flags ast.NodeFlags) *ast.Node {
	name := oracleIdentifier(p, "T", pos, end)
	return oracleFinish(p, p.factory.NewTypeReferenceNode(name, nil), pos, end, flags)
}

func oracleBlock(p *Parser, pos int, end int) *ast.Node {
	return oracleFinish(p, p.factory.NewBlock(p.newNodeList(core.NewTextRange(pos, end), []*ast.Node{}), true), pos, end, ast.NodeFlagsNone)
}

func oracleModifiers(p *Parser, start int, items ...oracleModifier) *ast.ModifierList {
	if len(items) == 0 {
		return nil
	}
	nodes := make([]*ast.Node, 0, len(items))
	for index, item := range items {
		pos := start + index*4
		nodes = append(nodes, oracleToken(p, item.Kind, pos, pos+1, item.Flags))
	}
	return p.newModifierList(core.NewTextRange(start, start+(len(items)-1)*4+1), nodes)
}

func oracleTypeParameters(p *Parser, pos int, end int, flags ...ast.NodeFlags) *ast.NodeList {
	nodes := make([]*ast.Node, 0, len(flags))
	for index, flag := range flags {
		itemPos := pos + index
		name := oracleIdentifier(p, "T", itemPos, itemPos+1)
		node := oracleFinish(
			p,
			p.factory.NewTypeParameterDeclaration(nil, name, nil, nil, nil),
			itemPos,
			itemPos+1,
			flag)
		nodes = append(nodes, node)
	}
	return p.newNodeList(core.NewTextRange(pos, end), nodes)
}

func oracleTypeArguments(p *Parser, pos int, end int, flags ...ast.NodeFlags) *ast.NodeList {
	nodes := make([]*ast.Node, 0, len(flags))
	for index, flag := range flags {
		itemPos := pos + index*2
		nodes = append(nodes, oracleType(p, itemPos, itemPos+1, flag))
	}
	return p.newNodeList(core.NewTextRange(pos, end), nodes)
}

func oracleNonJSModifiers() []oracleModifier {
	return []oracleModifier{
		{Kind: ast.KindPublicKeyword},
		{Kind: ast.KindPrivateKeyword},
		{Kind: ast.KindProtectedKeyword},
		{Kind: ast.KindReadonlyKeyword},
		{Kind: ast.KindAbstractKeyword},
		{Kind: ast.KindDeclareKeyword},
		{Kind: ast.KindConstKeyword},
		{Kind: ast.KindOverrideKeyword},
		{Kind: ast.KindInKeyword},
		{Kind: ast.KindOutKeyword},
	}
}

func buildOracleDirectCase(t *testing.T, name string) (string, core.ScriptKind, []*ast.Node) {
	if name == "utf8-trivia-interface" {
		source := "/*😀*/ \ninterface Café {}"
		p := oracleNewParser(source, core.ScriptKindJS)
		end := strings.Index(source, " {")
		nameNode := oracleIdentifier(p, "Café", 0, end)
		node := oracleFinish(p, p.factory.NewInterfaceDeclaration(nil, nameNode, nil, nil, nil), 0, len(source), ast.NodeFlagsNone)
		return source, core.ScriptKindJS, []*ast.Node{node}
	}
	if name == "utf8-trivia-class-decorators" {
		source := "/*é*/ @a export @b class C {}"
		p := oracleNewParser(source, core.ScriptKindJS)
		aEnd := strings.Index(source, " export")
		bPos := strings.Index(source, " @b")
		bEnd := bPos + len(" @b")
		modifiers := p.newModifierList(core.NewTextRange(0, bEnd), []*ast.Node{
			oracleToken(p, ast.KindDecorator, 0, aEnd, ast.NodeFlagsNone),
			oracleToken(p, ast.KindExportKeyword, aEnd, bPos, ast.NodeFlagsNone),
			oracleToken(p, ast.KindDecorator, bPos, bEnd, ast.NodeFlagsNone),
		})
		nameNode := oracleIdentifier(p, "C", bEnd+7, bEnd+8)
		node := oracleFinish(p, p.factory.NewClassDeclaration(modifiers, nameNode, nil, nil, nil), 0, len(source), ast.NodeFlagsNone)
		return source, core.ScriptKindJS, []*ast.Node{node}
	}

	scriptKind := core.ScriptKindJS
	if name == "guard-typescript-file" {
		scriptKind = core.ScriptKindTS
	}
	p := oracleNewParser(oracleDirectSource, scriptKind)
	switch name {
	case "guard-typescript-file", "guard-jsdoc", "guard-reparsed":
		nodeName := oracleIdentifier(p, "I", 3, 4)
		flags := ast.NodeFlagsNone
		if name == "guard-jsdoc" {
			flags = ast.NodeFlagsJSDoc
		} else if name == "guard-reparsed" {
			flags = ast.NodeFlagsReparsed
		}
		node := oracleFinish(p, p.factory.NewInterfaceDeclaration(nil, nodeName, nil, nil, nil), 0, 10, flags)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "parameter-question-type":
		nameNode := oracleIdentifier(p, "x", 0, 1)
		question := oracleToken(p, ast.KindQuestionToken, 1, 2, ast.NodeFlagsNone)
		typeNode := oracleType(p, 3, 8, ast.NodeFlagsNone)
		node := oracleFinish(p, p.factory.NewParameterDeclaration(nil, nil, nameNode, question, typeNode, nil), 0, 10, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "parameter-modifiers":
		modifiers := oracleModifiers(p, 2, oracleModifier{Kind: ast.KindPublicKeyword}, oracleModifier{Kind: ast.KindReadonlyKeyword}, oracleModifier{Kind: ast.KindDecorator})
		nameNode := oracleIdentifier(p, "x", 0, 1)
		node := oracleFinish(p, p.factory.NewParameterDeclaration(modifiers, nil, nameNode, nil, nil, nil), 0, 20, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "parameter-question-type-modifiers":
		modifiers := oracleModifiers(p, 12, oracleModifier{Kind: ast.KindPublicKeyword})
		nameNode := oracleIdentifier(p, "x", 0, 1)
		question := oracleToken(p, ast.KindQuestionToken, 1, 2, ast.NodeFlagsNone)
		typeNode := oracleType(p, 3, 8, ast.NodeFlagsNone)
		node := oracleFinish(p, p.factory.NewParameterDeclaration(modifiers, nil, nameNode, question, typeNode, nil), 0, 20, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "parameter-decorator-only":
		modifiers := oracleModifiers(p, 2, oracleModifier{Kind: ast.KindDecorator})
		nameNode := oracleIdentifier(p, "x", 0, 1)
		node := oracleFinish(p, p.factory.NewParameterDeclaration(modifiers, nil, nameNode, nil, nil, nil), 0, 20, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "parameter-reparsed-question-type":
		nameNode := oracleIdentifier(p, "x", 0, 1)
		question := oracleToken(p, ast.KindQuestionToken, 1, 2, ast.NodeFlagsReparsed)
		typeNode := oracleType(p, 3, 8, ast.NodeFlagsNone)
		node := oracleFinish(p, p.factory.NewParameterDeclaration(nil, nil, nameNode, question, typeNode, nil), 0, 10, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "parameter-reparsed-type":
		nameNode := oracleIdentifier(p, "x", 0, 1)
		question := oracleToken(p, ast.KindQuestionToken, 1, 2, ast.NodeFlagsNone)
		typeNode := oracleType(p, 3, 8, ast.NodeFlagsReparsed)
		node := oracleFinish(p, p.factory.NewParameterDeclaration(nil, nil, nameNode, question, typeNode, nil), 0, 10, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "property-question-type":
		nameNode := oracleIdentifier(p, "x", 0, 1)
		question := oracleToken(p, ast.KindQuestionToken, 1, 2, ast.NodeFlagsNone)
		typeNode := oracleType(p, 3, 8, ast.NodeFlagsNone)
		node := oracleFinish(p, p.factory.NewPropertyDeclaration(nil, nameNode, question, typeNode, nil), 0, 10, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "property-question-type-modifiers":
		modifiers := oracleModifiers(p, 12, oracleModifier{Kind: ast.KindReadonlyKeyword})
		nameNode := oracleIdentifier(p, "x", 0, 1)
		question := oracleToken(p, ast.KindQuestionToken, 1, 2, ast.NodeFlagsNone)
		typeNode := oracleType(p, 3, 8, ast.NodeFlagsNone)
		node := oracleFinish(p, p.factory.NewPropertyDeclaration(modifiers, nameNode, question, typeNode, nil), 0, 20, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "property-js-modifiers":
		modifiers := oracleModifiers(p, 0,
			oracleModifier{Kind: ast.KindExportKeyword},
			oracleModifier{Kind: ast.KindStaticKeyword},
			oracleModifier{Kind: ast.KindAccessorKeyword},
			oracleModifier{Kind: ast.KindAsyncKeyword},
			oracleModifier{Kind: ast.KindDefaultKeyword},
			oracleModifier{Kind: ast.KindDecorator})
		nameNode := oracleIdentifier(p, "x", 40, 41)
		node := oracleFinish(p, p.factory.NewPropertyDeclaration(modifiers, nameNode, nil, nil, nil), 0, 50, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "property-ts-modifiers":
		items := []oracleModifier{
			{Kind: ast.KindDecorator},
			{Kind: ast.KindExportKeyword},
			{Kind: ast.KindStaticKeyword},
			{Kind: ast.KindAccessorKeyword},
			{Kind: ast.KindAsyncKeyword},
			{Kind: ast.KindDefaultKeyword},
		}
		items = append(items, oracleNonJSModifiers()...)
		modifiers := oracleModifiers(p, 0, items...)
		nameNode := oracleIdentifier(p, "x", 100, 101)
		node := oracleFinish(p, p.factory.NewPropertyDeclaration(modifiers, nameNode, nil, nil, nil), 0, 110, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "property-reparsed-modifiers":
		modifiers := oracleModifiers(p, 0,
			oracleModifier{Kind: ast.KindPublicKeyword, Flags: ast.NodeFlagsReparsed},
			oracleModifier{Kind: ast.KindDeclareKeyword})
		nameNode := oracleIdentifier(p, "x", 20, 21)
		node := oracleFinish(p, p.factory.NewPropertyDeclaration(modifiers, nameNode, nil, nil, nil), 0, 30, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "property-reparsed-type":
		nameNode := oracleIdentifier(p, "x", 0, 1)
		typeNode := oracleType(p, 3, 8, ast.NodeFlagsReparsed)
		node := oracleFinish(p, p.factory.NewPropertyDeclaration(nil, nameNode, nil, typeNode, nil), 0, 10, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "method-question-type-body":
		modifiers := oracleModifiers(p, 0, oracleModifier{Kind: ast.KindDeclareKeyword})
		nameNode := oracleIdentifier(p, "m", 10, 11)
		question := oracleToken(p, ast.KindQuestionToken, 11, 12, ast.NodeFlagsNone)
		typeParameters := oracleTypeParameters(p, 14, 20, ast.NodeFlagsNone)
		typeNode := oracleType(p, 22, 25, ast.NodeFlagsNone)
		body := oracleBlock(p, 28, 30)
		node := oracleFinish(p, p.factory.NewMethodDeclaration(modifiers, nil, nameNode, question, typeParameters, nil, typeNode, nil, body), 0, 30, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "method-decorator":
		modifiers := oracleModifiers(p, 0, oracleModifier{Kind: ast.KindDecorator})
		nameNode := oracleIdentifier(p, "m", 10, 11)
		body := oracleBlock(p, 15, 17)
		node := oracleFinish(p, p.factory.NewMethodDeclaration(modifiers, nil, nameNode, nil, nil, nil, nil, nil, body), 0, 20, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "method-signature-only":
		modifiers := oracleModifiers(p, 0, oracleModifier{Kind: ast.KindDeclareKeyword})
		nameNode := oracleIdentifier(p, "m", 10, 11)
		question := oracleToken(p, ast.KindQuestionToken, 11, 12, ast.NodeFlagsNone)
		typeParameters := oracleTypeParameters(p, 14, 20, ast.NodeFlagsNone)
		typeNode := oracleType(p, 22, 25, ast.NodeFlagsNone)
		node := oracleFinish(p, p.factory.NewMethodSignatureDeclaration(modifiers, nameNode, question, typeParameters, nil, typeNode), 0, 30, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "constructor-signature":
		modifiers := oracleModifiers(p, 0, oracleModifier{Kind: ast.KindDecorator}, oracleModifier{Kind: ast.KindPublicKeyword})
		typeParameters := oracleTypeParameters(p, 12, 18, ast.NodeFlagsNone)
		typeNode := oracleType(p, 18, 20, ast.NodeFlagsNone)
		node := oracleFinish(p, p.factory.NewConstructorDeclaration(modifiers, typeParameters, nil, typeNode, nil, nil), 0, 24, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "constructor-body-type":
		modifiers := oracleModifiers(p, 0, oracleModifier{Kind: ast.KindPublicKeyword})
		typeParameters := oracleTypeParameters(p, 8, 14, ast.NodeFlagsNone)
		typeNode := oracleType(p, 14, 16, ast.NodeFlagsNone)
		body := oracleBlock(p, 20, 22)
		node := oracleFinish(p, p.factory.NewConstructorDeclaration(modifiers, typeParameters, nil, typeNode, nil, body), 0, 24, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "get-signature":
		modifiers := oracleModifiers(p, 0, oracleModifier{Kind: ast.KindDecorator}, oracleModifier{Kind: ast.KindPublicKeyword})
		nameNode := oracleIdentifier(p, "x", 12, 13)
		typeParameters := oracleTypeParameters(p, 15, 21, ast.NodeFlagsNone)
		typeNode := oracleType(p, 21, 23, ast.NodeFlagsNone)
		node := oracleFinish(p, p.factory.NewGetAccessorDeclaration(modifiers, nameNode, typeParameters, nil, typeNode, nil, nil), 0, 28, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "set-signature":
		modifiers := oracleModifiers(p, 0, oracleModifier{Kind: ast.KindDecorator}, oracleModifier{Kind: ast.KindPublicKeyword})
		nameNode := oracleIdentifier(p, "x", 12, 13)
		typeParameters := oracleTypeParameters(p, 15, 21, ast.NodeFlagsNone)
		typeNode := oracleType(p, 21, 23, ast.NodeFlagsNone)
		node := oracleFinish(p, p.factory.NewSetAccessorDeclaration(modifiers, nameNode, typeParameters, nil, typeNode, nil, nil), 0, 28, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "function-expression-signature":
		modifiers := oracleModifiers(p, 0, oracleModifier{Kind: ast.KindPublicKeyword})
		typeParameters := oracleTypeParameters(p, 8, 14, ast.NodeFlagsNone)
		typeNode := oracleType(p, 14, 16, ast.NodeFlagsNone)
		node := oracleFinish(p, p.factory.NewFunctionExpression(modifiers, nil, nil, typeParameters, nil, typeNode, nil, nil), 0, 20, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "function-expression-body-type":
		typeNode := oracleType(p, 2, 6, ast.NodeFlagsNone)
		body := oracleBlock(p, 8, 10)
		node := oracleFinish(p, p.factory.NewFunctionExpression(nil, nil, nil, nil, nil, typeNode, nil, body), 0, 12, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "function-declaration-illegal-decorator":
		modifiers := oracleModifiers(p, 0, oracleModifier{Kind: ast.KindDecorator}, oracleModifier{Kind: ast.KindDeclareKeyword})
		nameNode := oracleIdentifier(p, "f", 12, 13)
		typeParameters := oracleTypeParameters(p, 14, 20, ast.NodeFlagsNone)
		typeNode := oracleType(p, 20, 22, ast.NodeFlagsNone)
		node := oracleFinish(p, p.factory.NewFunctionDeclaration(modifiers, nil, nameNode, typeParameters, nil, typeNode, nil, nil), 0, 24, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "arrow-signature":
		modifiers := oracleModifiers(p, 0, oracleModifier{Kind: ast.KindPublicKeyword})
		typeParameters := oracleTypeParameters(p, 8, 14, ast.NodeFlagsNone)
		typeNode := oracleType(p, 14, 16, ast.NodeFlagsNone)
		node := oracleFinish(p, p.factory.NewArrowFunction(modifiers, typeParameters, nil, typeNode, nil, nil, nil), 0, 20, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "arrow-body-type":
		modifiers := oracleModifiers(p, 0, oracleModifier{Kind: ast.KindAsyncKeyword}, oracleModifier{Kind: ast.KindPublicKeyword})
		typeParameters := oracleTypeParameters(p, 12, 18, ast.NodeFlagsNone)
		typeNode := oracleType(p, 18, 20, ast.NodeFlagsNone)
		body := oracleBlock(p, 22, 24)
		node := oracleFinish(p, p.factory.NewArrowFunction(modifiers, typeParameters, nil, typeNode, nil, nil, body), 0, 26, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "variable-declaration-type":
		nameNode := oracleIdentifier(p, "x", 0, 1)
		typeNode := oracleType(p, 2, 6, ast.NodeFlagsNone)
		node := oracleFinish(p, p.factory.NewVariableDeclaration(nameNode, nil, typeNode, nil), 0, 8, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "index-signature":
		modifiers := oracleModifiers(p, 0, oracleModifier{Kind: ast.KindDecorator}, oracleModifier{Kind: ast.KindReadonlyKeyword})
		typeNode := oracleType(p, 10, 12, ast.NodeFlagsNone)
		node := oracleFinish(p, p.factory.NewIndexSignatureDeclaration(modifiers, nil, typeNode), 0, 16, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "import-declaration-type":
		modifiers := oracleModifiers(p, 0, oracleModifier{Kind: ast.KindDecorator})
		nameNode := oracleIdentifier(p, "A", 10, 11)
		clause := oracleFinish(p, p.factory.NewImportClause(ast.KindTypeKeyword, nameNode, nil), 8, 12, ast.NodeFlagsNone)
		node := oracleFinish(p, p.factory.NewImportDeclaration(modifiers, clause, nameNode, nil), 0, 30, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "export-declaration-type":
		modifiers := oracleModifiers(p, 0, oracleModifier{Kind: ast.KindDecorator})
		node := oracleFinish(p, p.factory.NewExportDeclaration(modifiers, true, nil, nil, nil), 0, 30, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "import-specifier-type":
		nameNode := oracleIdentifier(p, "A", 8, 9)
		node := oracleFinish(p, p.factory.NewImportSpecifier(true, nil, nameNode), 0, 10, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "export-specifier-type":
		nameNode := oracleIdentifier(p, "A", 8, 9)
		node := oracleFinish(p, p.factory.NewExportSpecifier(true, nil, nameNode), 0, 10, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "import-specifier-plain":
		nameNode := oracleIdentifier(p, "A", 8, 9)
		node := oracleFinish(p, p.factory.NewImportSpecifier(false, nil, nameNode), 0, 10, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "import-equals":
		modifiers := oracleModifiers(p, 0, oracleModifier{Kind: ast.KindDecorator})
		nameNode := oracleIdentifier(p, "A", 10, 11)
		reference := oracleIdentifier(p, "B", 16, 17)
		node := oracleFinish(p, p.factory.NewImportEqualsDeclaration(modifiers, false, nameNode, reference), 0, 20, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "export-assignment-equals":
		modifiers := oracleModifiers(p, 0, oracleModifier{Kind: ast.KindDecorator})
		expression := oracleIdentifier(p, "x", 12, 13)
		node := oracleFinish(p, p.factory.NewExportAssignment(modifiers, true, nil, expression), 0, 20, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "export-assignment-default":
		expression := oracleIdentifier(p, "x", 12, 13)
		node := oracleFinish(p, p.factory.NewExportAssignment(nil, false, nil, expression), 0, 20, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "heritage-implements":
		node := oracleFinish(p, p.factory.NewHeritageClause(ast.KindImplementsKeyword, nil), 0, 10, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "heritage-extends":
		node := oracleFinish(p, p.factory.NewHeritageClause(ast.KindExtendsKeyword, nil), 0, 10, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "interface-declaration":
		modifiers := oracleModifiers(p, 0, oracleModifier{Kind: ast.KindDecorator}, oracleModifier{Kind: ast.KindDeclareKeyword})
		nameNode := oracleIdentifier(p, "I", 12, 13)
		typeParameters := oracleTypeParameters(p, 14, 20, ast.NodeFlagsNone)
		node := oracleFinish(p, p.factory.NewInterfaceDeclaration(modifiers, nameNode, typeParameters, nil, nil), 0, 24, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "module-declaration-namespace":
		modifiers := oracleModifiers(p, 0, oracleModifier{Kind: ast.KindDecorator})
		nameNode := oracleIdentifier(p, "N", 12, 13)
		node := oracleFinish(p, p.factory.NewModuleDeclaration(modifiers, ast.KindNamespaceKeyword, nameNode, nil, nil), 0, 24, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "module-declaration-module":
		nameNode := oracleIdentifier(p, "N", 12, 13)
		node := oracleFinish(p, p.factory.NewModuleDeclaration(nil, ast.KindModuleKeyword, nameNode, nil, nil), 0, 24, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "module-declaration-global":
		nameNode := oracleIdentifier(p, "global", 12, 18)
		node := oracleFinish(p, p.factory.NewModuleDeclaration(nil, ast.KindGlobalKeyword, nameNode, nil, nil), 0, 24, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "type-alias-declaration":
		modifiers := oracleModifiers(p, 0, oracleModifier{Kind: ast.KindDecorator})
		nameNode := oracleIdentifier(p, "T", 12, 13)
		node := oracleFinish(p, p.factory.NewTypeAliasDeclaration(modifiers, nameNode, nil, nil), 0, 24, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "enum-declaration":
		modifiers := oracleModifiers(p, 0, oracleModifier{Kind: ast.KindDecorator})
		nameNode := oracleIdentifier(p, "E", 12, 13)
		node := oracleFinish(p, p.factory.NewEnumDeclaration(modifiers, nameNode, nil), 0, 24, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "non-null-expression":
		expression := oracleIdentifier(p, "x", 2, 3)
		node := oracleFinish(p, p.factory.NewNonNullExpression(expression, ast.NodeFlagsNone), 0, 5, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "as-expression":
		expression := oracleIdentifier(p, "x", 0, 4)
		typeNode := oracleType(p, 8, 12, ast.NodeFlagsNone)
		node := oracleFinish(p, p.factory.NewAsExpression(expression, typeNode), 0, 12, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "satisfies-expression":
		expression := oracleIdentifier(p, "x", 0, 4)
		typeNode := oracleType(p, 8, 12, ast.NodeFlagsNone)
		node := oracleFinish(p, p.factory.NewSatisfiesExpression(expression, typeNode), 0, 12, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "property-assignment-decorator":
		modifiers := oracleModifiers(p, 0, oracleModifier{Kind: ast.KindDecorator})
		nameNode := oracleIdentifier(p, "x", 8, 9)
		node := oracleFinish(p, p.factory.NewPropertyAssignment(modifiers, nameNode, nil, nil, nil), 0, 12, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "shorthand-property-decorator":
		modifiers := oracleModifiers(p, 0, oracleModifier{Kind: ast.KindDecorator})
		nameNode := oracleIdentifier(p, "x", 8, 9)
		node := oracleFinish(p, p.factory.NewShorthandPropertyAssignment(modifiers, nameNode, nil, nil, nil, nil), 0, 12, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "class-static-block-decorator":
		modifiers := oracleModifiers(p, 0, oracleModifier{Kind: ast.KindDecorator})
		body := oracleBlock(p, 8, 10)
		node := oracleFinish(p, p.factory.NewClassStaticBlockDeclaration(modifiers, body), 0, 12, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "missing-declaration-decorator":
		modifiers := oracleModifiers(p, 0, oracleModifier{Kind: ast.KindDecorator})
		node := oracleFinish(p, p.factory.NewMissingDeclaration(modifiers), 0, 10, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "variable-statement-decorator":
		modifiers := oracleModifiers(p, 0, oracleModifier{Kind: ast.KindDecorator}, oracleModifier{Kind: ast.KindDeclareKeyword})
		node := oracleFinish(p, p.factory.NewVariableStatement(modifiers, nil), 0, 20, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "js-import-declaration-decorator":
		modifiers := oracleModifiers(p, 0, oracleModifier{Kind: ast.KindDecorator})
		node := oracleFinish(p, p.factory.NewJSImportDeclaration(modifiers, nil, nil, nil), 0, 20, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "namespace-export-declaration-decorator":
		modifiers := oracleModifiers(p, 0, oracleModifier{Kind: ast.KindDecorator})
		nameNode := oracleIdentifier(p, "N", 8, 9)
		node := oracleFinish(p, p.factory.NewNamespaceExportDeclaration(modifiers, nameNode), 0, 12, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "class-declaration-decorator":
		modifiers := oracleModifiers(p, 0, oracleModifier{Kind: ast.KindDecorator})
		nameNode := oracleIdentifier(p, "C", 8, 9)
		typeParameters := oracleTypeParameters(p, 10, 16, ast.NodeFlagsNone)
		node := oracleFinish(p, p.factory.NewClassDeclaration(modifiers, nameNode, typeParameters, nil, nil), 0, 20, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "class-expression":
		modifiers := oracleModifiers(p, 0, oracleModifier{Kind: ast.KindDecorator})
		nameNode := oracleIdentifier(p, "C", 8, 9)
		typeParameters := oracleTypeParameters(p, 10, 16, ast.NodeFlagsNone)
		node := oracleFinish(p, p.factory.NewClassExpression(modifiers, nameNode, typeParameters, nil, nil), 0, 20, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "class-decorator-between-export-default":
		modifiers := oracleModifiers(p, 0, oracleModifier{Kind: ast.KindExportKeyword}, oracleModifier{Kind: ast.KindDecorator}, oracleModifier{Kind: ast.KindDefaultKeyword})
		nameNode := oracleIdentifier(p, "C", 16, 17)
		node := oracleFinish(p, p.factory.NewClassDeclaration(modifiers, nameNode, nil, nil, nil), 0, 24, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "class-decorator-after-export":
		modifiers := oracleModifiers(p, 0, oracleModifier{Kind: ast.KindExportKeyword}, oracleModifier{Kind: ast.KindDecorator})
		nameNode := oracleIdentifier(p, "C", 16, 17)
		node := oracleFinish(p, p.factory.NewClassDeclaration(modifiers, nameNode, nil, nil, nil), 0, 24, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "class-decorator-before-export":
		modifiers := oracleModifiers(p, 0, oracleModifier{Kind: ast.KindDecorator}, oracleModifier{Kind: ast.KindExportKeyword})
		nameNode := oracleIdentifier(p, "C", 16, 17)
		node := oracleFinish(p, p.factory.NewClassDeclaration(modifiers, nameNode, nil, nil, nil), 0, 24, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "class-decorator-before-export-after":
		modifiers := oracleModifiers(p, 0, oracleModifier{Kind: ast.KindDecorator}, oracleModifier{Kind: ast.KindExportKeyword}, oracleModifier{Kind: ast.KindDecorator})
		nameNode := oracleIdentifier(p, "C", 16, 17)
		node := oracleFinish(p, p.factory.NewClassDeclaration(modifiers, nameNode, nil, nil, nil), 0, 24, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "class-decorator-before-export-default-after":
		modifiers := oracleModifiers(p, 0,
			oracleModifier{Kind: ast.KindDecorator},
			oracleModifier{Kind: ast.KindExportKeyword},
			oracleModifier{Kind: ast.KindDefaultKeyword},
			oracleModifier{Kind: ast.KindDecorator})
		nameNode := oracleIdentifier(p, "C", 20, 21)
		node := oracleFinish(p, p.factory.NewClassDeclaration(modifiers, nameNode, nil, nil, nil), 0, 26, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "class-decorator-export-default-after":
		modifiers := oracleModifiers(p, 0, oracleModifier{Kind: ast.KindExportKeyword}, oracleModifier{Kind: ast.KindDefaultKeyword}, oracleModifier{Kind: ast.KindDecorator})
		nameNode := oracleIdentifier(p, "C", 20, 21)
		node := oracleFinish(p, p.factory.NewClassDeclaration(modifiers, nameNode, nil, nil, nil), 0, 26, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "class-decorator-multiple-leading-and-trailing":
		modifiers := oracleModifiers(p, 0,
			oracleModifier{Kind: ast.KindDecorator},
			oracleModifier{Kind: ast.KindDecorator},
			oracleModifier{Kind: ast.KindExportKeyword},
			oracleModifier{Kind: ast.KindDecorator},
			oracleModifier{Kind: ast.KindDecorator})
		nameNode := oracleIdentifier(p, "C", 24, 25)
		node := oracleFinish(p, p.factory.NewClassDeclaration(modifiers, nameNode, nil, nil, nil), 0, 30, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "class-reparsed-type-params":
		nameNode := oracleIdentifier(p, "C", 0, 1)
		typeParameters := oracleTypeParameters(p, 2, 8, ast.NodeFlagsReparsed)
		node := oracleFinish(p, p.factory.NewClassDeclaration(nil, nameNode, typeParameters, nil, nil), 0, 10, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "class-mixed-type-params":
		nameNode := oracleIdentifier(p, "C", 0, 1)
		typeParameters := oracleTypeParameters(p, 2, 8, ast.NodeFlagsReparsed, ast.NodeFlagsNone)
		node := oracleFinish(p, p.factory.NewClassDeclaration(nil, nameNode, typeParameters, nil, nil), 0, 10, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "class-reparsed-modifiers":
		modifiers := oracleModifiers(p, 0,
			oracleModifier{Kind: ast.KindPublicKeyword, Flags: ast.NodeFlagsReparsed},
			oracleModifier{Kind: ast.KindDeclareKeyword})
		nameNode := oracleIdentifier(p, "C", 12, 13)
		node := oracleFinish(p, p.factory.NewClassDeclaration(modifiers, nameNode, nil, nil, nil), 0, 16, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "call-expression-type-args":
		expression := oracleIdentifier(p, "f", 0, 1)
		typeArgs := oracleTypeArguments(p, 10, 16, ast.NodeFlagsNone)
		node := oracleFinish(p, p.factory.NewCallExpression(expression, nil, typeArgs, nil, ast.NodeFlagsNone), 0, 20, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "new-expression-type-args":
		expression := oracleIdentifier(p, "F", 0, 1)
		typeArgs := oracleTypeArguments(p, 10, 16, ast.NodeFlagsNone)
		node := oracleFinish(p, p.factory.NewNewExpression(expression, typeArgs, nil), 0, 20, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "expression-with-type-args":
		expression := oracleIdentifier(p, "F", 0, 1)
		typeArgs := oracleTypeArguments(p, 10, 16, ast.NodeFlagsNone)
		node := oracleFinish(p, p.factory.NewExpressionWithTypeArguments(expression, typeArgs), 0, 20, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "jsx-self-closing-type-args":
		tagName := oracleIdentifier(p, "C", 0, 1)
		typeArgs := oracleTypeArguments(p, 10, 16, ast.NodeFlagsNone)
		node := oracleFinish(p, p.factory.NewJsxSelfClosingElement(tagName, typeArgs, nil), 0, 20, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "jsx-opening-type-args":
		tagName := oracleIdentifier(p, "C", 0, 1)
		typeArgs := oracleTypeArguments(p, 10, 16, ast.NodeFlagsNone)
		node := oracleFinish(p, p.factory.NewJsxOpeningElement(tagName, typeArgs, nil), 0, 20, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "tagged-template-type-args":
		tag := oracleIdentifier(p, "tag", 0, 3)
		typeArgs := oracleTypeArguments(p, 10, 16, ast.NodeFlagsNone)
		template := oracleIdentifier(p, "tpl", 18, 21)
		node := oracleFinish(p, p.factory.NewTaggedTemplateExpression(tag, nil, typeArgs, template, ast.NodeFlagsNone), 0, 24, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "call-expression-reparsed-type-args":
		expression := oracleIdentifier(p, "f", 0, 1)
		typeArgs := oracleTypeArguments(p, 10, 16, ast.NodeFlagsReparsed)
		node := oracleFinish(p, p.factory.NewCallExpression(expression, nil, typeArgs, nil, ast.NodeFlagsNone), 0, 20, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "call-expression-mixed-type-args":
		expression := oracleIdentifier(p, "f", 0, 1)
		typeArgs := oracleTypeArguments(p, 10, 16, ast.NodeFlagsReparsed, ast.NodeFlagsNone)
		node := oracleFinish(p, p.factory.NewCallExpression(expression, nil, typeArgs, nil, ast.NodeFlagsNone), 0, 20, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "call-expression-empty-type-args":
		expression := oracleIdentifier(p, "f", 0, 1)
		typeArgs := oracleTypeArguments(p, 10, 16)
		node := oracleFinish(p, p.factory.NewCallExpression(expression, nil, typeArgs, nil, ast.NodeFlagsNone), 0, 20, ast.NodeFlagsNone)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	case "call-expression-reparsed-node":
		expression := oracleIdentifier(p, "f", 0, 1)
		typeArgs := oracleTypeArguments(p, 10, 16, ast.NodeFlagsNone)
		node := oracleFinish(p, p.factory.NewCallExpression(expression, nil, typeArgs, nil, ast.NodeFlagsNone), 0, 20, ast.NodeFlagsReparsed)
		return oracleDirectSource, scriptKind, []*ast.Node{node}

	default:
		t.Fatalf("unknown direct JavaScript syntax case %q", name)
		return "", core.ScriptKindUnknown, nil
	}
}
