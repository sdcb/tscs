// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Apache-2.0 modifications: offline Go oracle for TypeScriptCS transformer visitor verification.

package main

import (
	"encoding/json"
	"fmt"
	"os"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/parser"
	"github.com/microsoft/TypeScript/tsc/internal/printer"
	"github.com/microsoft/TypeScript/tsc/internal/transformers"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
)

type rangeJSON struct {
	Pos int `json:"pos"`
	End int `json:"end"`
}

type snapshot struct {
	Kind     int        `json:"kind"`
	Pos      int        `json:"pos"`
	End      int        `json:"end"`
	Flags    uint64     `json:"flags"`
	Text     string     `json:"text"`
	Children []snapshot `json:"children"`
}

type basicTransformResult struct {
	Tree                  snapshot  `json:"tree"`
	OriginalLinks         int       `json:"originalLinks"`
	OriginalStatements    rangeJSON `json:"originalStatements"`
	TransformedStatements rangeJSON `json:"transformedStatements"`
}

type listLiftResult struct {
	Tree          snapshot  `json:"tree"`
	StatementsLoc rangeJSON `json:"statementsLoc"`
}

type modifierSnapshot struct {
	Kinds []int  `json:"kinds"`
	Pos   int    `json:"pos"`
	End   int    `json:"end"`
	Flags uint64 `json:"flags"`
}

type environmentResult struct {
	Statements         []snapshot `json:"statements"`
	StatementEmitFlags []uint64   `json:"statementEmitFlags"`
	VarDeclEmitFlags   []uint64   `json:"varDeclEmitFlags"`
}

type mergeResult struct {
	Statements    []snapshot `json:"statements"`
	UnchangedSame bool       `json:"unchangedSame"`
	ListLoc       rangeJSON  `json:"listLoc"`
	ListFirstKind int        `json:"listFirstKind"`
}

type embeddedResult struct {
	Kind               int  `json:"kind"`
	Pos                int  `json:"pos"`
	End                int  `json:"end"`
	OriginalSet        bool `json:"originalSet"`
	OriginalKind       int  `json:"originalKind"`
	OriginalPos        int  `json:"originalPos"`
	OriginalEnd        int  `json:"originalEnd"`
	CommentPos         int  `json:"commentPos"`
	CommentEnd         int  `json:"commentEnd"`
	UpdatedIfKind      int  `json:"updatedIfKind"`
	UpdatedIfPos       int  `json:"updatedIfPos"`
	UpdatedIfEnd       int  `json:"updatedIfEnd"`
	UpdatedOriginalSet bool `json:"updatedOriginalSet"`
}

type hookResults struct {
	FunctionExpression snapshot       `json:"functionExpression"`
	FunctionBlock      snapshot       `json:"functionBlock"`
	Iteration          snapshot       `json:"iteration"`
	TopLevel           snapshot       `json:"topLevel"`
	ParameterHoist     snapshot       `json:"parameterHoist"`
	Embedded           embeddedResult `json:"embedded"`
}

type identifierReferenceResult struct {
	Text       string `json:"text"`
	ParentKind int    `json:"parentKind"`
	Result     bool   `json:"result"`
}

type identifierFlagsResult struct {
	Helper bool `json:"helper"`
	Local  bool `json:"local"`
	Export bool `json:"export"`
}

type expressionFlagsResult struct {
	Copiable   bool `json:"copiable"`
	Inlineable bool `json:"inlineable"`
}

type singleLineResult struct {
	SingleLine bool `json:"singleLine"`
	MultiLine  bool `json:"multiLine"`
	Synthetic  bool `json:"synthetic"`
	NilNode    bool `json:"nilNode"`
}

type chainResult struct {
	Tree            snapshot `json:"tree"`
	Log             []string `json:"log"`
	AllNil          bool     `json:"allNil"`
	SingleSame      bool     `json:"singleSame"`
	DefaultContext  bool     `json:"defaultContext"`
	ZeroPanic       string   `json:"zeroPanic"`
	DoubleInitPanic string   `json:"doubleInitPanic"`
}

type oracleResult struct {
	BasicTransform    basicTransformResult        `json:"basicTransform"`
	ListLift          listLiftResult              `json:"listLift"`
	ExtractModifiers  []modifierSnapshot          `json:"extractModifiers"`
	Environment       environmentResult           `json:"environment"`
	Merge             mergeResult                 `json:"merge"`
	Hooks             hookResults                 `json:"hooks"`
	IdentifierRefs    []identifierReferenceResult `json:"identifierRefs"`
	IdentifierFlags   []identifierFlagsResult     `json:"identifierFlags"`
	SingleOrManyKinds []int                       `json:"singleOrManyKinds"`
	ExpressionFlags   []expressionFlagsResult     `json:"expressionFlags"`
	SingleLine        singleLineResult            `json:"singleLine"`
	SuperPaths        [][]int                     `json:"superPaths"`
	SuperCallFound    []bool                      `json:"superCallFound"`
	Ranges            []rangeJSON                 `json:"ranges"`
	Operators         []int                       `json:"operators"`
	Chain             chainResult                 `json:"chain"`
}

func main() {
	result := oracleResult{
		BasicTransform:    runBasicTransform(),
		ListLift:          runListLift(),
		ExtractModifiers:  runExtractModifiers(),
		Environment:       runEnvironment(),
		Merge:             runMerge(),
		Hooks:             runHooks(),
		IdentifierRefs:    runIdentifierReferences(),
		IdentifierFlags:   runIdentifierFlags(),
		SingleOrManyKinds: runSingleOrMany(),
		ExpressionFlags:   runExpressionFlags(),
		SingleLine:        runSingleLine(),
		SuperPaths:        runSuperPaths(),
		SuperCallFound:    runSuperCallFound(),
		Ranges:            runRanges(),
		Operators:         runOperators(),
		Chain:             runChain(),
	}
	encoder := json.NewEncoder(os.Stdout)
	encoder.SetEscapeHTML(false)
	if err := encoder.Encode(result); err != nil {
		fmt.Fprintln(os.Stderr, err)
		os.Exit(1)
	}
}

func parse(fileName, source string, kind core.ScriptKind) *ast.SourceFile {
	return parser.ParseSourceFile(ast.SourceFileParseOptions{
		FileName: tspath.RootedFilePathFromNormalized(fileName),
		PathKey:  tspath.PathKeyFromCanonical(fileName),
	}, source, kind)
}

func snapshotNode(node *ast.Node) snapshot {
	if node == nil {
		return snapshot{Kind: -1, Pos: -1, End: -1, Children: make([]snapshot, 0)}
	}
	children := make([]snapshot, 0)
	node.ForEachChild(func(child *ast.Node) bool {
		children = append(children, snapshotNode(child))
		return false
	})
	text := ""
	switch node.Kind {
	case ast.KindIdentifier,
		ast.KindPrivateIdentifier,
		ast.KindStringLiteral,
		ast.KindNumericLiteral,
		ast.KindBigIntLiteral,
		ast.KindMetaProperty,
		ast.KindNoSubstitutionTemplateLiteral,
		ast.KindTemplateHead,
		ast.KindTemplateMiddle,
		ast.KindTemplateTail,
		ast.KindJsxNamespacedName,
		ast.KindRegularExpressionLiteral,
		ast.KindJSDocText,
		ast.KindJSDocLink,
		ast.KindJSDocLinkCode,
		ast.KindJSDocLinkPlain:
		text = node.Text()
	}
	return snapshot{
		Kind:     int(node.Kind),
		Pos:      node.Pos(),
		End:      node.End(),
		Flags:    uint64(node.Flags),
		Text:     text,
		Children: children,
	}
}

func snapshotNodes(nodes []*ast.Node) []snapshot {
	result := make([]snapshot, 0, len(nodes))
	for _, node := range nodes {
		result = append(result, snapshotNode(node))
	}
	return result
}

func walk(node *ast.Node, visit func(*ast.Node)) {
	visit(node)
	node.ForEachChild(func(child *ast.Node) bool {
		walk(child, visit)
		return false
	})
}

func runBasicTransform() basicTransformResult {
	file := parse("/main.ts", "const x = 1; debugger; export { x };", core.ScriptKindTS)
	econtext := printer.NewEmitContext()
	var tx *transformers.Transformer
	visit := func(node *ast.Node) *ast.Node {
		switch node.Kind {
		case ast.KindIdentifier:
			return econtext.Factory.NewIdentifier("renamed")
		case ast.KindDebuggerStatement:
			return nil
		default:
			return tx.Visitor().VisitEachChild(node)
		}
	}
	tx = &transformers.Transformer{}
	tx.NewTransformer(visit, econtext)
	originalStatements := file.Statements.Loc
	updated := tx.TransformSourceFile(file)
	links := 0
	walk(updated.AsNode(), func(node *ast.Node) {
		if econtext.Original(node) != nil {
			links++
		}
	})
	return basicTransformResult{
		Tree:                  snapshotNode(updated.AsNode()),
		OriginalLinks:         links,
		OriginalStatements:    rangeJSON{Pos: originalStatements.Pos(), End: originalStatements.End()},
		TransformedStatements: rangeJSON{Pos: updated.Statements.Loc.Pos(), End: updated.Statements.Loc.End()},
	}
}

func runListLift() listLiftResult {
	file := parse("/main.ts", "a; b;", core.ScriptKindTS)
	econtext := printer.NewEmitContext()
	factory := econtext.Factory
	var tx *transformers.Transformer
	replaced := false
	visit := func(node *ast.Node) *ast.Node {
		if !replaced && node.Kind == ast.KindExpressionStatement {
			replaced = true
			return factory.NewSyntaxList([]*ast.Node{
				factory.NewExpressionStatement(factory.NewIdentifier("p")),
				factory.NewExpressionStatement(factory.NewIdentifier("q")),
				factory.NewExpressionStatement(factory.NewIdentifier("r")),
			})
		}
		return tx.Visitor().VisitEachChild(node)
	}
	tx = &transformers.Transformer{}
	tx.NewTransformer(visit, econtext)
	updated := tx.TransformSourceFile(file)
	return listLiftResult{
		Tree:          snapshotNode(updated.AsNode()),
		StatementsLoc: rangeJSON{Pos: updated.Statements.Loc.Pos(), End: updated.Statements.Loc.End()},
	}
}

func modifierSnapshotOf(list *ast.ModifierList) modifierSnapshot {
	if list == nil {
		return modifierSnapshot{Kinds: make([]int, 0)}
	}
	kinds := make([]int, 0, len(list.Nodes))
	for _, node := range list.Nodes {
		kinds = append(kinds, int(node.Kind))
	}
	return modifierSnapshot{
		Kinds: kinds,
		Pos:   list.Loc.Pos(),
		End:   list.Loc.End(),
		Flags: uint64(list.ModifierFlags),
	}
}

func runExtractModifiers() []modifierSnapshot {
	file := parse("/main.ts", "export abstract class C { public static readonly x: number; }", core.ScriptKindTS)
	econtext := printer.NewEmitContext()
	classDecl := file.Statements.Nodes[0].AsClassDeclaration()
	property := classDecl.Members.Nodes[0].AsPropertyDeclaration()
	classModifiers := transformers.ExtractModifiers(econtext, classDecl.Modifiers(), ast.ModifierFlagsExport)
	memberModifiers := transformers.ExtractModifiers(
		econtext,
		property.Modifiers(),
		ast.ModifierFlagsPublic|ast.ModifierFlagsStatic,
	)
	return []modifierSnapshot{modifierSnapshotOf(classModifiers), modifierSnapshotOf(memberModifiers)}
}

func runEnvironment() environmentResult {
	econtext := printer.NewEmitContext()
	factory := econtext.Factory
	econtext.StartVariableEnvironment()
	econtext.AddVariableDeclaration(factory.NewIdentifier("a"))
	econtext.AddVariableDeclaration(factory.NewIdentifier("b"))
	econtext.AddHoistedFunctionDeclaration(factory.NewFunctionDeclaration(
		nil, nil, factory.NewIdentifier("f"), nil, nil, nil, nil, nil,
	))
	econtext.AddInitializationStatement(factory.NewExpressionStatement(factory.NewIdentifier("init")))
	econtext.StartLexicalEnvironment()
	econtext.AddLexicalDeclaration(factory.NewIdentifier("inner"))
	_ = econtext.EndLexicalEnvironment()
	econtext.AddLexicalDeclaration(factory.NewIdentifier("outer"))
	statements := econtext.EndVariableEnvironment()
	statementFlags := make([]uint64, 0, len(statements))
	varDeclFlags := make([]uint64, 0)
	for _, statement := range statements {
		statementFlags = append(statementFlags, uint64(econtext.EmitFlags(statement)))
		if ast.IsVariableStatement(statement) {
			decl := statement.AsVariableStatement().DeclarationList.AsVariableDeclarationList()
			for _, declaration := range decl.Declarations.Nodes {
				varDeclFlags = append(varDeclFlags, uint64(econtext.EmitFlags(declaration)))
			}
		}
	}
	return environmentResult{
		Statements:         snapshotNodes(statements),
		StatementEmitFlags: statementFlags,
		VarDeclEmitFlags:   varDeclFlags,
	}
}

func runMerge() mergeResult {
	econtext := printer.NewEmitContext()
	factory := econtext.Factory
	stringStatement := func(text string) *ast.Node {
		return factory.NewExpressionStatement(factory.NewStringLiteral(text, ast.TokenFlagsNone))
	}
	callStatement := func(name string) *ast.Node {
		return factory.NewExpressionStatement(factory.NewIdentifier(name))
	}
	setCustom := func(node *ast.Node) *ast.Node {
		econtext.SetEmitFlags(node, printer.EFCustomPrologue)
		return node
	}
	variableStatement := func(name string) *ast.Node {
		declaration := factory.NewVariableDeclaration(factory.NewIdentifier(name), nil, nil, nil)
		list := factory.NewVariableDeclarationList(factory.NewNodeList([]*ast.Node{declaration}), ast.NodeFlagsNone)
		return factory.NewVariableStatement(nil, list)
	}
	functionStatement := func(name string) *ast.Node {
		return factory.NewFunctionDeclaration(nil, nil, factory.NewIdentifier(name), nil, nil, nil, nil, nil)
	}

	left := []*ast.Node{
		stringStatement("use strict"),
		setCustom(functionStatement("lf")),
		setCustom(variableStatement("lv")),
		setCustom(callStatement("leftInit")),
		callStatement("normal"),
	}
	declarations := []*ast.Node{
		stringStatement("use strict"),
		stringStatement("use client"),
		setCustom(functionStatement("rf")),
		setCustom(variableStatement("rv")),
		setCustom(callStatement("rightInit")),
	}
	merged := econtext.MergeEnvironment(left, declarations)
	unchanged := econtext.MergeEnvironment(left, nil)
	unchangedSame := len(unchanged) == len(left) && len(left) > 0 && &unchanged[0] == &left[0]

	econtext.StartLexicalEnvironment()
	econtext.AddLexicalDeclaration(factory.NewIdentifier("lexTemp"))
	leftList := factory.NewNodeList([]*ast.Node{
		stringStatement("use asm"),
		callStatement("tail"),
	})
	leftList.Loc = core.NewTextRange(10, 40)
	mergedList := econtext.EndAndMergeLexicalEnvironmentList(leftList)
	return mergeResult{
		Statements:    snapshotNodes(merged),
		UnchangedSame: unchangedSame,
		ListLoc:       rangeJSON{Pos: mergedList.Loc.Pos(), End: mergedList.Loc.End()},
		ListFirstKind: int(mergedList.Nodes[0].Kind),
	}
}

func runFunctionBody(source string) snapshot {
	file := parse("/main.ts", source, core.ScriptKindTS)
	econtext := printer.NewEmitContext()
	var tx *transformers.Transformer
	var capturedBody *ast.Node
	visit := func(node *ast.Node) *ast.Node {
		if node.Kind == ast.KindArrowFunction {
			capturedBody = node.Body()
			result := tx.Visitor().VisitEachChild(node)
			capturedBody = nil
			return result
		}
		if capturedBody != nil && node == capturedBody {
			capturedBody = nil
			econtext.AddVariableDeclaration(econtext.Factory.NewIdentifier("temp"))
			return tx.Visitor().VisitEachChild(node)
		}
		return tx.Visitor().VisitEachChild(node)
	}
	tx = &transformers.Transformer{}
	tx.NewTransformer(visit, econtext)
	return snapshotNode(tx.TransformSourceFile(file).AsNode())
}

func runIteration() snapshot {
	file := parse("/main.ts", "while (x) step();", core.ScriptKindTS)
	econtext := printer.NewEmitContext()
	var tx *transformers.Transformer
	var capturedBody *ast.Node
	visit := func(node *ast.Node) *ast.Node {
		if node.Kind == ast.KindWhileStatement {
			capturedBody = node.AsWhileStatement().Statement
			result := tx.Visitor().VisitEachChild(node)
			capturedBody = nil
			return result
		}
		if capturedBody != nil && node == capturedBody {
			capturedBody = nil
			econtext.AddLexicalDeclaration(econtext.Factory.NewIdentifier("iterTemp"))
			return tx.Visitor().VisitEachChild(node)
		}
		return tx.Visitor().VisitEachChild(node)
	}
	tx = &transformers.Transformer{}
	tx.NewTransformer(visit, econtext)
	return snapshotNode(tx.TransformSourceFile(file).AsNode())
}

func runTopLevel() snapshot {
	file := parse("/main.ts", "first(); second();", core.ScriptKindTS)
	econtext := printer.NewEmitContext()
	var tx *transformers.Transformer
	added := false
	visit := func(node *ast.Node) *ast.Node {
		if !added && ast.IsExpressionStatement(node) {
			added = true
			econtext.AddVariableDeclaration(econtext.Factory.NewIdentifier("topTemp"))
		}
		return tx.Visitor().VisitEachChild(node)
	}
	tx = &transformers.Transformer{}
	tx.NewTransformer(visit, econtext)
	return snapshotNode(tx.TransformSourceFile(file).AsNode())
}

func runParameterHoist() snapshot {
	file := parse("/main.ts", "function f(a) { return a; }", core.ScriptKindTS)
	econtext := printer.NewEmitContext()
	var tx *transformers.Transformer
	visit := func(node *ast.Node) *ast.Node {
		if node.Kind == ast.KindParameter {
			econtext.AddVariableDeclaration(econtext.Factory.NewIdentifier("hoisted"))
		}
		return tx.Visitor().VisitEachChild(node)
	}
	tx = &transformers.Transformer{}
	tx.NewTransformer(visit, econtext)
	return snapshotNode(tx.TransformSourceFile(file).AsNode())
}

func runEmbedded() embeddedResult {
	file := parse("/main.ts", "if (x) y();", core.ScriptKindTS)
	econtext := printer.NewEmitContext()
	var visitor *ast.NodeVisitor
	visit := func(node *ast.Node) *ast.Node {
		if ast.IsExpressionStatement(node) {
			return nil
		}
		return visitor.VisitEachChild(node)
	}
	visitor = econtext.NewNodeVisitor(visit)
	updated := visitor.VisitEachChild(file.AsNode()).AsSourceFile()
	ifStatement := updated.Statements.Nodes[0].AsIfStatement()
	empty := ifStatement.ThenStatement
	original := econtext.Original(empty)
	commentRange := econtext.CommentRange(empty)
	return embeddedResult{
		Kind:               int(empty.Kind),
		Pos:                empty.Pos(),
		End:                empty.End(),
		OriginalSet:        original != nil,
		OriginalKind:       int(original.Kind),
		OriginalPos:        original.Pos(),
		OriginalEnd:        original.End(),
		CommentPos:         commentRange.Pos(),
		CommentEnd:         commentRange.End(),
		UpdatedIfKind:      int(updated.Statements.Nodes[0].Kind),
		UpdatedIfPos:       updated.Statements.Nodes[0].Pos(),
		UpdatedIfEnd:       updated.Statements.Nodes[0].End(),
		UpdatedOriginalSet: econtext.Original(updated.Statements.Nodes[0]) != nil,
	}
}

func runHooks() hookResults {
	return hookResults{
		FunctionExpression: runFunctionBody("const arrow = (x) => x;"),
		FunctionBlock:      runFunctionBody("const arrow = (x) => { return x; };"),
		Iteration:          runIteration(),
		TopLevel:           runTopLevel(),
		ParameterHoist:     runParameterHoist(),
		Embedded:           runEmbedded(),
	}
}

func collectIdentifierReferences(file *ast.SourceFile, target *[]identifierReferenceResult) {
	walk(file.AsNode(), func(node *ast.Node) {
		if node.Kind != ast.KindIdentifier {
			return
		}
		parent := node.Parent
		if parent == nil {
			return
		}
		*target = append(*target, identifierReferenceResult{
			Text:       node.Text(),
			ParentKind: int(parent.Kind),
			Result:     transformers.IsIdentifierReference(node, parent),
		})
	})
}

func runIdentifierReferences() []identifierReferenceResult {
	result := make([]identifierReferenceResult, 0)
	source := "a + b;\n" +
		"f(x, y);\n" +
		"[a];\n" +
		"({ p: v, v, y: w });\n" +
		"let q = t;\n" +
		"for (i = 0; j; k++) { l; }\n" +
		"const fn = (a) => b;\n" +
		"new C(d);\n" +
		"tag`v${w}`;\n" +
		"<x attr={y} />;\n" +
		"import r = s.t;"
	collectIdentifierReferences(parse("/main.tsx", source, core.ScriptKindTSX), &result)
	extra := "a.b;\n" +
		"a[b];\n" +
		"({ ...s, [c]: d });\n" +
		"if (cond) throw err; else while (wc) wb();\n" +
		"do db(); while (dc);\n" +
		"with (wo) wi;\n" +
		"switch (sw) { case cs: throw err2; default: break; }\n" +
		"async function af() { await av; }\n" +
		"function* gen() { yield yv; }\n" +
		"const choice = cc ? tt : ff;\n" +
		"delete del; typeof ty; void vo;\n" +
		"[...sa];\n" +
		"const asserted = value as T;\n" +
		"const checked = value satisfies U;\n" +
		"@dec class DC {}\n" +
		"export default exported;"
	collectIdentifierReferences(parse("/main.ts", extra, core.ScriptKindTS), &result)
	return result
}

func runIdentifierFlags() []identifierFlagsResult {
	econtext := printer.NewEmitContext()
	none := econtext.Factory.NewIdentifier("none")
	helper := econtext.Factory.NewIdentifier("helper")
	econtext.SetEmitFlags(helper, printer.EFHelperName)
	local := econtext.Factory.NewIdentifier("local")
	econtext.SetEmitFlags(local, printer.EFLocalName)
	exportName := econtext.Factory.NewIdentifier("export")
	econtext.SetEmitFlags(exportName, printer.EFExportName)
	all := econtext.Factory.NewIdentifier("all")
	econtext.SetEmitFlags(all, printer.EFHelperName|printer.EFLocalName|printer.EFExportName)
	result := make([]identifierFlagsResult, 0, 5)
	for _, name := range []*ast.Node{none, helper, local, exportName, all} {
		result = append(result, identifierFlagsResult{
			Helper: transformers.IsHelperName(econtext, name),
			Local:  transformers.IsLocalName(econtext, name),
			Export: transformers.IsExportName(econtext, name),
		})
	}
	return result
}

func runSingleOrMany() []int {
	factory := printer.NewEmitContext().Factory
	nilNode := transformers.SingleOrMany(nil, factory)
	emptyNode := transformers.SingleOrMany([]*ast.Node{}, factory)
	oneNode := transformers.SingleOrMany([]*ast.Node{factory.NewIdentifier("one")}, factory)
	threeNode := transformers.SingleOrMany([]*ast.Node{
		factory.NewIdentifier("a"),
		factory.NewIdentifier("b"),
		factory.NewIdentifier("c"),
	}, factory)
	kind := func(node *ast.Node) int {
		if node == nil {
			return -1
		}
		return int(node.Kind)
	}
	return []int{kind(nilNode), kind(emptyNode), kind(oneNode), kind(threeNode)}
}

func runExpressionFlags() []expressionFlagsResult {
	file := parse("/main.ts", "x; \"s\"; 1; true; [a];", core.ScriptKindTS)
	result := make([]expressionFlagsResult, 0, len(file.Statements.Nodes))
	for _, statement := range file.Statements.Nodes {
		if ast.IsExpressionStatement(statement) {
			expression := statement.Expression()
			result = append(result, expressionFlagsResult{
				Copiable:   transformers.IsSimpleCopiableExpression(expression),
				Inlineable: transformers.IsSimpleInlineableExpression(expression),
			})
		}
	}
	return result
}

func runSingleLine() singleLineResult {
	file := parse("/main.ts", "a + b;\na +\n b;", core.ScriptKindTS)
	econtext := printer.NewEmitContext()
	firstBinary := file.Statements.Nodes[0].Expression().AsBinaryExpression()
	secondBinary := file.Statements.Nodes[1].Expression().AsBinaryExpression()
	firstClone := firstBinary.Clone(econtext.Factory)
	secondClone := secondBinary.Clone(econtext.Factory)
	synthetic := econtext.Factory.NewIdentifier("synthetic")
	return singleLineResult{
		SingleLine: transformers.IsOriginalNodeSingleLine(econtext, firstClone),
		MultiLine:  transformers.IsOriginalNodeSingleLine(econtext, secondClone),
		Synthetic:  transformers.IsOriginalNodeSingleLine(econtext, synthetic),
		NilNode:    transformers.IsOriginalNodeSingleLine(econtext, nil),
	}
}

func constructors(file *ast.SourceFile) []*ast.Node {
	result := make([]*ast.Node, 0)
	for _, statement := range file.Statements.Nodes {
		if !ast.IsClassDeclaration(statement) {
			continue
		}
		for _, member := range statement.AsClassDeclaration().Members.Nodes {
			if member.Kind == ast.KindConstructor {
				result = append(result, member)
			}
		}
	}
	return result
}

func runSuperPaths() [][]int {
	source := "class A extends B { constructor(){ super(); } }\n" +
		"class C extends B { constructor(){ try { try { ((super())); } catch {} } finally {} } }\n" +
		"class D extends B { constructor(){ super.x(); } }"
	file := parse("/main.ts", source, core.ScriptKindTS)
	ctors := constructors(file)
	result := make([][]int, 0, len(ctors))
	for _, constructor := range ctors {
		body := constructor.AsConstructorDeclaration().Body.AsBlock()
		result = append(result, transformers.FindSuperStatementIndexPath(body.Statements.Nodes, 0))
	}
	return result
}

func runSuperCallFound() []bool {
	file := parse("/main.ts", "((super())); super.x(); x();", core.ScriptKindTS)
	result := make([]bool, 0, len(file.Statements.Nodes))
	for _, statement := range file.Statements.Nodes {
		result = append(result, transformers.GetSuperCallFromStatement(statement) != nil)
	}
	return result
}

func runRanges() []rangeJSON {
	file := parse(
		"/main.ts",
		"@dec export class D { @m static x = 1; }\nexport class C { static m() {} public p = 1; }",
		core.ScriptKindTS,
	)
	firstClass := file.Statements.Nodes[0].AsClassDeclaration()
	firstProperty := firstClass.Members.Nodes[0].AsPropertyDeclaration()
	secondClass := file.Statements.Nodes[1].AsClassDeclaration()
	method := secondClass.Members.Nodes[0].AsMethodDeclaration()
	property := secondClass.Members.Nodes[1].AsPropertyDeclaration()
	toJSON := func(loc core.TextRange) rangeJSON {
		return rangeJSON{Pos: loc.Pos(), End: loc.End()}
	}
	return []rangeJSON{
		toJSON(transformers.MoveRangePastModifiers(firstClass.AsNode())),
		toJSON(transformers.MoveRangePastDecorators(firstClass.AsNode())),
		toJSON(transformers.MoveRangePastModifiers(firstProperty.AsNode())),
		toJSON(transformers.MoveRangePastModifiers(method.AsNode())),
		toJSON(transformers.MoveRangePastModifiers(property.AsNode())),
		toJSON(transformers.MoveRangePastDecorators(secondClass.AsNode())),
	}
}

func runOperators() []int {
	kinds := []ast.Kind{
		ast.KindPlusEqualsToken,
		ast.KindMinusEqualsToken,
		ast.KindAsteriskEqualsToken,
		ast.KindAsteriskAsteriskEqualsToken,
		ast.KindSlashEqualsToken,
		ast.KindPercentEqualsToken,
		ast.KindLessThanLessThanEqualsToken,
		ast.KindGreaterThanGreaterThanEqualsToken,
		ast.KindGreaterThanGreaterThanGreaterThanEqualsToken,
		ast.KindAmpersandEqualsToken,
		ast.KindBarEqualsToken,
		ast.KindCaretEqualsToken,
		ast.KindBarBarEqualsToken,
		ast.KindAmpersandAmpersandEqualsToken,
		ast.KindQuestionQuestionEqualsToken,
		ast.KindEqualsToken,
	}
	result := make([]int, 0, len(kinds))
	for _, kind := range kinds {
		result = append(result, int(transformers.GetNonAssignmentOperatorForCompoundAssignment(kind)))
	}
	return result
}

func capturePanic(action func()) (message string) {
	defer func() {
		if recovered := recover(); recovered != nil {
			message = fmt.Sprint(recovered)
		}
	}()
	action()
	return ""
}

func runChain() chainResult {
	econtext := printer.NewEmitContext()
	log := make([]string, 0, 2)
	first := func(options *transformers.TransformOptions) *transformers.Transformer {
		tx := &transformers.Transformer{}
		var visit func(*ast.Node) *ast.Node
		visit = func(node *ast.Node) *ast.Node {
			if ast.IsIdentifier(node) && node.Text() == "x" {
				log = append(log, "first")
				return options.Context.Factory.NewIdentifier("a")
			}
			return tx.Visitor().VisitEachChild(node)
		}
		return tx.NewTransformer(visit, options.Context)
	}
	second := func(options *transformers.TransformOptions) *transformers.Transformer {
		tx := &transformers.Transformer{}
		var visit func(*ast.Node) *ast.Node
		visit = func(node *ast.Node) *ast.Node {
			if ast.IsIdentifier(node) && node.Text() == "a" {
				log = append(log, "second")
				return options.Context.Factory.NewIdentifier("b")
			}
			return tx.Visitor().VisitEachChild(node)
		}
		return tx.NewTransformer(visit, options.Context)
	}
	nilFactory := func(*transformers.TransformOptions) *transformers.Transformer { return nil }
	options := &transformers.TransformOptions{Context: econtext}
	chained := transformers.Chain(first, nilFactory, second)(options)
	updated := chained.TransformSourceFile(parse("/main.ts", "x;", core.ScriptKindTS))

	allNil := transformers.Chain(nilFactory, nilFactory)(&transformers.TransformOptions{}) == nil
	expected := &transformers.Transformer{}
	single := transformers.Chain(func(*transformers.TransformOptions) *transformers.Transformer {
		return expected
	})(&transformers.TransformOptions{})

	defaultTransformer := &transformers.Transformer{}
	defaultTransformer.NewTransformer(func(node *ast.Node) *ast.Node { return node }, nil)
	defaultContext := defaultTransformer.EmitContext() != nil &&
		defaultTransformer.Factory() != nil &&
		defaultTransformer.Visitor() != nil

	zeroPanic := capturePanic(func() {
		transformers.Chain()
	})
	double := &transformers.Transformer{}
	double.NewTransformer(func(node *ast.Node) *ast.Node { return node }, printer.NewEmitContext())
	doublePanic := capturePanic(func() {
		double.NewTransformer(func(node *ast.Node) *ast.Node { return node }, printer.NewEmitContext())
	})
	return chainResult{
		Tree:            snapshotNode(updated.AsNode()),
		Log:             log,
		AllNil:          allNil,
		SingleSame:      single == expected,
		DefaultContext:  defaultContext,
		ZeroPanic:       zeroPanic,
		DoubleInitPanic: doublePanic,
	}
}
