// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/binder/binder.go and internal/ast helpers used by its call sites.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: compact upstream oracle harness for TypeScriptCS binder checks.
// This file is compiled only inside a temporary copy of the pinned upstream Go binder package.

package binder

import (
	"encoding/hex"
	"fmt"
	"io"
	"strings"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/parser"
	"github.com/microsoft/TypeScript/tsc/internal/scanner"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
)

type oracleTrees struct {
	f *ast.NodeFactory
}

func (t oracleTrees) id(text string) *ast.Node { return t.f.NewIdentifier(text) }
func (t oracleTrees) str(text string) *ast.Node {
	return t.f.NewStringLiteral(text, 0)
}
func (t oracleTrees) num(text string) *ast.Node {
	return t.f.NewNumericLiteral(text, 0)
}
func (t oracleTrees) kw(kind ast.Kind) *ast.Node {
	return t.f.NewKeywordExpression(kind)
}
func (t oracleTrees) prop(expression, name *ast.Node, optional bool) *ast.Node {
	var questionPtr *ast.Node
	flags := ast.NodeFlagsNone
	if optional {
		questionPtr = t.f.NewToken(ast.KindQuestionDotToken)
		flags = ast.NodeFlagsOptionalChain
	}
	return t.f.NewPropertyAccessExpression(expression, questionPtr, name, flags)
}
func (t oracleTrees) elem(expression, argument *ast.Node, optional bool) *ast.Node {
	var questionPtr *ast.Node
	flags := ast.NodeFlagsNone
	if optional {
		questionPtr = t.f.NewToken(ast.KindQuestionDotToken)
		flags = ast.NodeFlagsOptionalChain
	}
	return t.f.NewElementAccessExpression(expression, questionPtr, argument, flags)
}
func (t oracleTrees) call(expression *ast.Node, arguments []*ast.Node, optional bool) *ast.Node {
	var questionPtr *ast.Node
	flags := ast.NodeFlagsNone
	if optional {
		questionPtr = t.f.NewToken(ast.KindQuestionDotToken)
		flags = ast.NodeFlagsOptionalChain
	}
	return t.f.NewCallExpression(expression, questionPtr, nil, t.f.NewNodeList(arguments), flags)
}
func (t oracleTrees) nonNull(expression *ast.Node, optional bool) *ast.Node {
	flags := ast.NodeFlagsNone
	if optional {
		flags = ast.NodeFlagsOptionalChain
	}
	return t.f.NewNonNullExpression(expression, flags)
}
func (t oracleTrees) paren(expression *ast.Node) *ast.Node {
	return t.f.NewParenthesizedExpression(expression)
}
func (t oracleTrees) typeofExpr(expression *ast.Node) *ast.Node {
	return t.f.NewTypeOfExpression(expression)
}
func (t oracleTrees) binary(left *ast.Node, operator ast.Kind, right *ast.Node) *ast.Node {
	return t.f.NewBinaryExpression(nil, left, nil, t.f.NewToken(operator), right)
}
func (t oracleTrees) prefix(operator ast.Kind, operand *ast.Node) *ast.Node {
	return t.f.NewPrefixUnaryExpression(operator, operand)
}
func (t oracleTrees) meta() *ast.Node {
	return t.f.NewMetaProperty(ast.KindNewKeyword, t.id("target"))
}

func newOracleBinder() *Binder {
	b := &Binder{}
	b.unreachableFlow = b.newFlowNode(ast.FlowFlagsUnreachable)
	return b
}

func flowNodeKind(flow *ast.FlowNode) int {
	if flow == nil || flow.Node == nil {
		return -1
	}
	return int(flow.Node.Kind)
}

func writeFlow(
	w io.Writer,
	name string,
	b *Binder,
	result *ast.FlowNode,
	antecedent *ast.FlowNode,
) {
	fmt.Fprintf(
		w,
		"flow\t%s\tflags=%d\tnode=%d\tsameAnte=%t\tsameUnreachable=%t\tanteFlags=%d\teffects=%t\n",
		name,
		uint32(result.Flags),
		flowNodeKind(result),
		result == antecedent,
		result == b.unreachableFlow,
		uint32(antecedent.Flags),
		b.hasFlowEffects,
	)
}

// RunOracle writes a deterministic transcript from the pinned upstream package.
func RunOracle(w io.Writer) {
	f := ast.NewNodeFactory(ast.NodeFactoryHooks{})
	trees := oracleTrees{f: f}

	writePrivateIdentifierName(w)
	writeContainerFlags(w, f)
	writeNarrowing(w, trees)
	writeFlowConstruction(w, f, trees)
	writeFlowLabelsAndLists(w)
	writeSymbolAllocation(w, f)
	writeValueDeclaration(w)
	writeSymbolHelpers(w, f)
	writeAdditionalHelpers(w, f, trees)
	writeDeclareSymbol(w, f, trees)
	writeScopeBinding(w, f)
	writeBoundFiles(w)
}

func writePrivateIdentifierName(w io.Writer) {
	symbol := ast.NewSymbol()
	name := GetSymbolNameForPrivateIdentifier(symbol, "slot")
	fmt.Fprintf(w, "private-name\t%x\t%s\n", []byte(name), name[1:])
}

func writeContainerFlags(w io.Writer, f *ast.NodeFactory) {
	for value := -32768; value <= 32767; value++ {
		kind := ast.Kind(value)
		var node *ast.Node
		switch kind {
		case ast.KindPropertyDeclaration:
			node = f.NewPropertyDeclaration(nil, nil, nil, nil, nil)
		case ast.KindBlock:
			node = &ast.Node{Kind: kind, Parent: &ast.Node{Kind: ast.KindSourceFile}}
		case ast.KindGetAccessor, ast.KindSetAccessor, ast.KindMethodDeclaration:
			node = &ast.Node{Kind: kind, Parent: &ast.Node{Kind: ast.KindSourceFile}}
		default:
			node = &ast.Node{Kind: kind}
		}
		fmt.Fprintf(w, "container\t%d\t%d\n", value, int32(GetContainerFlags(node)))
	}

	propertyNoInitializer := f.NewPropertyDeclaration(nil, nil, nil, nil, nil)
	propertyWithInitializer := f.NewPropertyDeclaration(nil, nil, nil, nil, trees(f).num("1"))
	fmt.Fprintf(w, "container-case\tproperty-no-initializer\t%d\n", int32(GetContainerFlags(propertyNoInitializer)))
	fmt.Fprintf(w, "container-case\tproperty-initializer\t%d\n", int32(GetContainerFlags(propertyWithInitializer)))

	for _, item := range []struct {
		name   string
		kind   ast.Kind
		parent ast.Kind
	}{
		{"method-object-literal", ast.KindMethodDeclaration, ast.KindObjectLiteralExpression},
		{"method-class-expression", ast.KindMethodDeclaration, ast.KindClassExpression},
		{"method-class-declaration", ast.KindMethodDeclaration, ast.KindClassDeclaration},
		{"get-object-literal", ast.KindGetAccessor, ast.KindObjectLiteralExpression},
		{"set-class-expression", ast.KindSetAccessor, ast.KindClassExpression},
	} {
		node := &ast.Node{Kind: item.kind, Parent: &ast.Node{Kind: item.parent}}
		fmt.Fprintf(w, "container-case\t%s\t%d\n", item.name, int32(GetContainerFlags(node)))
	}

	for _, item := range []struct {
		name   string
		parent ast.Kind
	}{
		{"block-function-declaration", ast.KindFunctionDeclaration},
		{"block-arrow", ast.KindArrowFunction},
		{"block-static-block", ast.KindClassStaticBlockDeclaration},
		{"block-identifier", ast.KindIdentifier},
	} {
		node := f.NewBlock(nil, false)
		node.Parent = &ast.Node{Kind: item.parent}
		fmt.Fprintf(w, "container-case\t%s\t%d\n", item.name, int32(GetContainerFlags(node)))
	}
}

func trees(f *ast.NodeFactory) oracleTrees { return oracleTrees{f: f} }

func writeNarrowing(w io.Writer, t oracleTrees) {
	cases := []struct {
		name   string
		expr   *ast.Node
		result bool
	}{
		{"identifier", t.id("a"), false},
		{"this", t.kw(ast.KindThisKeyword), false},
		{"super", t.kw(ast.KindSuperKeyword), false},
		{"meta", t.meta(), false},
		{"string", t.str("x"), false},
		{"numeric", t.num("1"), false},
		{"boolean", t.kw(ast.KindTrueKeyword), false},
		{"property", t.prop(t.id("a"), t.id("b"), false), false},
		{"property-of-call", t.prop(t.call(t.id("f"), nil, false), t.id("b"), false), false},
		{"element-string", t.elem(t.id("a"), t.str("x"), false), false},
		{"element-numeric", t.elem(t.id("a"), t.num("0"), false), false},
		{"element-identifier", t.elem(t.id("a"), t.id("b"), false), false},
		{"element-call", t.elem(t.id("a"), t.call(t.id("f"), nil, false), false), false},
		{"element-property-entity", t.elem(t.id("a"), t.prop(t.id("b"), t.id("c"), false), false), false},
		{"element-property-rooted-call", t.elem(t.id("a"), t.prop(t.call(t.id("f"), nil, false), t.id("c"), false), false), false},
		{"optional-property", t.prop(t.id("a"), t.id("b"), true), false},
		{"optional-property-from-optional-call", t.prop(t.call(t.id("f"), nil, true), t.id("b"), true), false},
		{"optional-property-from-plain-call", t.prop(t.call(t.id("f"), nil, false), t.id("b"), true), false},
		{"call-argument-identifier", t.call(t.id("f"), []*ast.Node{t.id("a")}, false), false},
		{"call-argument-property", t.call(t.id("f"), []*ast.Node{t.prop(t.id("a"), t.id("b"), false)}, false), false},
		{"call-argument-string", t.call(t.id("f"), []*ast.Node{t.str("x")}, false), false},
		{"call-property-receiver", t.call(t.prop(t.id("a"), t.id("b"), false), nil, false), false},
		{"call-property-receiver-call", t.call(t.prop(t.call(t.id("f"), nil, false), t.id("b"), false), nil, false), false},
		{"parenthesized-identifier", t.paren(t.id("a")), false},
		{"nonnull-identifier", t.nonNull(t.id("a"), false), false},
		{"typeof-identifier", t.typeofExpr(t.id("a")), false},
		{"typeof-call", t.typeofExpr(t.call(t.id("f"), nil, false)), false},
		{"prefix-not-identifier", t.prefix(ast.KindExclamationToken, t.id("a")), false},
		{"prefix-minus-identifier", t.prefix(ast.KindMinusToken, t.id("a")), false},
		{"prefix-not-call", t.prefix(ast.KindExclamationToken, t.call(t.id("f"), nil, false)), false},
		{"assign-left-identifier", t.binary(t.id("a"), ast.KindEqualsToken, t.id("b")), false},
		{"or-assign-left-identifier", t.binary(t.id("a"), ast.KindBarBarEqualsToken, t.id("b")), false},
		{"and-assign-left-identifier", t.binary(t.id("a"), ast.KindAmpersandAmpersandEqualsToken, t.id("b")), false},
		{"nullish-assign-left-identifier", t.binary(t.id("a"), ast.KindQuestionQuestionEqualsToken, t.id("b")), false},
		{"assign-left-string", t.binary(t.str("x"), ast.KindEqualsToken, t.id("b")), false},
		{"equals-identifiers", t.binary(t.id("a"), ast.KindEqualsEqualsEqualsToken, t.id("b")), false},
		{"not-equals-right-identifier", t.binary(t.call(t.id("f"), nil, false), ast.KindExclamationEqualsToken, t.id("b")), false},
		{"equals-call-identifier", t.binary(t.call(t.id("f"), nil, false), ast.KindEqualsEqualsEqualsToken, t.id("b")), false},
		{"equals-call-string", t.binary(t.call(t.id("f"), nil, false), ast.KindEqualsEqualsEqualsToken, t.str("x")), false},
		{"typeof-id-string", t.binary(t.typeofExpr(t.id("a")), ast.KindEqualsEqualsEqualsToken, t.str("string")), false},
		{"typeof-call-string", t.binary(t.typeofExpr(t.call(t.id("f"), nil, false)), ast.KindEqualsEqualsEqualsToken, t.str("string")), false},
		{"equals-id-boolean", t.binary(t.id("a"), ast.KindEqualsEqualsToken, t.kw(ast.KindTrueKeyword)), false},
		{"equals-call-boolean", t.binary(t.call(t.id("f"), nil, false), ast.KindEqualsEqualsToken, t.kw(ast.KindTrueKeyword)), false},
		{"instanceof-left-id", t.binary(t.id("a"), ast.KindInstanceOfKeyword, t.id("C")), false},
		{"instanceof-left-call", t.binary(t.call(t.id("f"), nil, false), ast.KindInstanceOfKeyword, t.id("C")), false},
		{"in-right-id", t.binary(t.str("x"), ast.KindInKeyword, t.id("a")), false},
		{"in-right-call", t.binary(t.str("x"), ast.KindInKeyword, t.call(t.id("f"), nil, false)), false},
		{"comma-right-id", t.binary(t.call(t.id("f"), nil, false), ast.KindCommaToken, t.id("a")), false},
		{"comma-left-id-right-call", t.binary(t.id("a"), ast.KindCommaToken, t.call(t.id("f"), nil, false)), false},
		{"logical-and-identifiers", t.binary(t.id("a"), ast.KindAmpersandAmpersandToken, t.id("b")), false},
		{"logical-or-identifiers", t.binary(t.id("a"), ast.KindBarBarToken, t.id("b")), false},
		{"nullish-identifiers", t.binary(t.id("a"), ast.KindQuestionQuestionToken, t.id("b")), false},
		{"parenthesized-equals-string", t.binary(t.paren(t.id("a")), ast.KindEqualsEqualsEqualsToken, t.str("x")), false},
		{"parenthesized-call-equals-string", t.binary(t.paren(t.call(t.id("f"), nil, false)), ast.KindEqualsEqualsEqualsToken, t.str("x")), false},
		{"comma-binary-as-left-of-assign", t.binary(t.binary(t.call(t.id("f"), nil, false), ast.KindCommaToken, t.id("a")), ast.KindEqualsToken, t.id("b")), false},
		{"conditional-condition-identifier", t.f.NewConditionalExpression(t.id("a"), t.f.NewToken(ast.KindQuestionToken), t.id("b"), t.f.NewToken(ast.KindColonToken), t.id("c")), false},
		{"array", t.f.NewArrayLiteralExpression(nil, false), false},
	}

	for _, item := range cases {
		actual := isNarrowingExpression(item.expr)
		fmt.Fprintf(w, "narrowing\t%s\t%t\n", item.name, actual)
		_ = item.result
	}
}

func writeFlowConstruction(w io.Writer, f *ast.NodeFactory, t oracleTrees) {
	b := newOracleBinder()
	loop := b.createLoopLabel()
	branch := b.createBranchLabel()
	expr := t.id("a")
	ex := b.newFlowNodeEx(ast.FlowFlagsStart, expr, branch)
	fmt.Fprintf(
		w,
		"flow-basic\tloop=%d\tbranch=%d\tex=%d\tnode=%d\tsameAnte=%t\n",
		uint32(loop.Flags),
		uint32(branch.Flags),
		uint32(ex.Flags),
		flowNodeKind(ex),
		ex.Antecedent == branch,
	)

	condition := func(name string, flags ast.FlowFlags, antecedentFlags ast.FlowFlags, expression *ast.Node) {
		cb := newOracleBinder()
		antecedent := cb.newFlowNode(antecedentFlags)
		if expression != nil && expression.Parent == nil {
			expression.Parent = f.NewExpressionStatement(expression)
		}
		result := cb.createFlowCondition(flags, antecedent, expression)
		writeFlow(w, "condition-"+name, cb, result, antecedent)
	}
	condition("nil-unreachable", ast.FlowFlagsTrueCondition, ast.FlowFlagsUnreachable|ast.FlowFlagsStart, nil)
	condition("nil-true", ast.FlowFlagsTrueCondition, ast.FlowFlagsStart, nil)
	condition("nil-false", ast.FlowFlagsFalseCondition, ast.FlowFlagsStart, nil)
	condition("true-keyword-true", ast.FlowFlagsTrueCondition, ast.FlowFlagsStart, t.kw(ast.KindTrueKeyword))
	condition("true-keyword-false", ast.FlowFlagsFalseCondition, ast.FlowFlagsStart, t.kw(ast.KindTrueKeyword))
	condition("false-keyword-true", ast.FlowFlagsTrueCondition, ast.FlowFlagsStart, t.kw(ast.KindFalseKeyword))
	condition("false-keyword-false", ast.FlowFlagsFalseCondition, ast.FlowFlagsStart, t.kw(ast.KindFalseKeyword))

	optionalRootChild := t.kw(ast.KindTrueKeyword)
	optionalRootParent := t.prop(optionalRootChild, t.id("b"), true)
	optionalRootChild.Parent = optionalRootParent
	condition("true-optional-root-false", ast.FlowFlagsFalseCondition, ast.FlowFlagsStart, optionalRootChild)
	falseOptionalChild := t.kw(ast.KindFalseKeyword)
	falseOptionalParent := t.prop(falseOptionalChild, t.id("b"), true)
	falseOptionalChild.Parent = falseOptionalParent
	condition("false-optional-root-true", ast.FlowFlagsTrueCondition, ast.FlowFlagsStart, falseOptionalChild)

	nullishChild := t.kw(ast.KindTrueKeyword)
	nullishParent := t.binary(nullishChild, ast.KindQuestionQuestionToken, t.id("b"))
	nullishChild.Parent = nullishParent
	condition("true-nullish-parent-false", ast.FlowFlagsFalseCondition, ast.FlowFlagsStart, nullishChild)
	falseNullishChild := t.kw(ast.KindFalseKeyword)
	falseNullishParent := t.binary(falseNullishChild, ast.KindQuestionQuestionToken, t.id("b"))
	falseNullishChild.Parent = falseNullishParent
	condition("false-nullish-parent-true", ast.FlowFlagsTrueCondition, ast.FlowFlagsStart, falseNullishChild)

	condition("identifier-true", ast.FlowFlagsTrueCondition, ast.FlowFlagsStart, t.id("a"))
	condition("identifier-false-referenced", ast.FlowFlagsFalseCondition, ast.FlowFlagsStart|ast.FlowFlagsReferenced, t.id("a"))
	condition("string-false", ast.FlowFlagsFalseCondition, ast.FlowFlagsStart, t.str("x"))
	condition("call-argument-true", ast.FlowFlagsTrueCondition, ast.FlowFlagsStart, t.call(t.id("f"), []*ast.Node{t.id("a")}, false))

	mutateNoException := newOracleBinder()
	antecedent := mutateNoException.newFlowNode(ast.FlowFlagsStart)
	mutated := mutateNoException.createFlowMutation(ast.FlowFlagsAssignment, antecedent, t.id("a"))
	writeFlow(w, "mutation-no-exception", mutateNoException, mutated, antecedent)

	mutateException := newOracleBinder()
	mutateException.currentExceptionTarget = mutateException.createBranchLabel()
	antecedent = mutateException.newFlowNode(ast.FlowFlagsStart)
	mutated = mutateException.createFlowMutation(ast.FlowFlagsArrayMutation, antecedent, t.id("a"))
	writeFlow(w, "mutation-exception", mutateException, mutated, antecedent)
	fmt.Fprintf(
		w,
		"mutation-exception-target\thead=%t\tcount=%d\n",
		mutateException.currentExceptionTarget.Antecedents != nil &&
			mutateException.currentExceptionTarget.Antecedents.Flow == mutated,
		flowListCount(mutateException.currentExceptionTarget.Antecedents),
	)

	mutateShared := newOracleBinder()
	antecedent = mutateShared.newFlowNode(ast.FlowFlagsStart | ast.FlowFlagsReferenced)
	mutated = mutateShared.createFlowMutation(ast.FlowFlagsAssignment, antecedent, t.id("a"))
	writeFlow(w, "mutation-referenced-input", mutateShared, mutated, antecedent)

	switchBinder := newOracleBinder()
	antecedent = switchBinder.newFlowNode(ast.FlowFlagsStart)
	switchStatement := f.NewSwitchStatement(nil, nil)
	switchFlow := switchBinder.createFlowSwitchClause(antecedent, switchStatement, -7, 2147483647)
	writeFlow(w, "switch-clause", switchBinder, switchFlow, antecedent)
	switchData := switchFlow.Node.AsFlowSwitchClauseData()
	fmt.Fprintf(
		w,
		"switch-data\tnode=%d\tstart=%d\tend=%d\tsameSwitch=%t\tempty=%t\n",
		int(switchFlow.Node.Kind),
		switchData.ClauseStart,
		switchData.ClauseEnd,
		switchData.SwitchStatement == switchStatement,
		switchData.IsEmpty(),
	)

	callBinder := newOracleBinder()
	antecedent = callBinder.newFlowNode(ast.FlowFlagsStart)
	callNode := t.call(t.id("f"), nil, false)
	callFlow := callBinder.createFlowCall(antecedent, callNode)
	writeFlow(w, "call", callBinder, callFlow, antecedent)

	reduceBinder := newOracleBinder()
	target := reduceBinder.createLoopLabel()
	listInput := reduceBinder.newFlowNode(ast.FlowFlagsStart)
	list := reduceBinder.newFlowList(listInput, nil)
	antecedent = reduceBinder.newFlowNode(ast.FlowFlagsStart)
	reduced := reduceBinder.createReduceLabel(target, list, antecedent)
	writeFlow(w, "reduce-label", reduceBinder, reduced, antecedent)
	reduceData := reduced.Node.AsFlowReduceLabelData()
	fmt.Fprintf(
		w,
		"reduce-data\tnode=%d\tsameTarget=%t\tsameList=%t\n",
		int(reduced.Node.Kind),
		reduceData.Target == target,
		reduceData.Antecedents == list,
	)
}

func flowListCount(list *ast.FlowList) int {
	count := 0
	for ; list != nil; list = list.Next {
		count++
	}
	return count
}

func flowRef(flow, first, second, third *ast.FlowNode) string {
	switch flow {
	case nil:
		return "-"
	case first:
		return "1"
	case second:
		return "2"
	case third:
		return "3"
	default:
		return "?"
	}
}

func chainString(list *ast.FlowList, first, second, third *ast.FlowNode) string {
	if list == nil {
		return "-"
	}
	result := ""
	for ; list != nil; list = list.Next {
		if result != "" {
			result += ","
		}
		result += flowRef(list.Flow, first, second, third)
	}
	return result
}

func writeFlowLabelsAndLists(w io.Writer) {
	b := newOracleBinder()
	f1 := b.newFlowNode(ast.FlowFlagsStart)
	f2 := b.newFlowNode(ast.FlowFlagsStart | ast.FlowFlagsReferenced)
	f3 := b.newFlowNode(ast.FlowFlagsStart)
	third := b.newFlowList(f3, nil)
	second := b.newFlowList(f2, third)
	first := b.newFlowList(f1, second)

	combined := b.combineFlowLists(first, nil)
	last := combined
	for last != nil && last.Next != nil {
		last = last.Next
	}
	fmt.Fprintf(
		w,
		"combine\torder=%s\tsameHead=%t\tsameTail=%t\toriginal=%s\tsecondSame=%t\n",
		chainString(combined, f1, f2, f3),
		combined == first,
		last == third,
		chainString(first, f1, f2, f3),
		first.Next == second,
	)
	fmt.Fprintf(w, "combine-null-left\tsameTail=%t\n", b.combineFlowLists(nil, third) == third)
	fmt.Fprintf(w, "combine-null-tail\torder=%s\n", chainString(b.combineFlowLists(first, nil), f1, f2, f3))

	singleHead := b.newFlowList(f1, nil)
	fmt.Fprintf(
		w,
		"flow-list\thead=%s\tnextSame=%t\n",
		flowRef(singleHead.Flow, f1, f2, f3),
		singleHead.Next == third,
	)
	nilHead := b.newFlowList(nil, third)
	fmt.Fprintf(w, "flow-list-nil-head\tflowNil=%t\tnextSame=%t\n", nilHead.Flow == nil, nilHead.Next == third)

	label := b.createBranchLabel()
	unreachable := b.newFlowNode(ast.FlowFlagsUnreachable)
	b.addAntecedent(label, unreachable)
	fmt.Fprintf(w, "antecedent-unreachable\tchain=%s\tunreachableFlags=%d\n", chainString(label.Antecedents, f1, f2, f3), uint32(unreachable.Flags))

	added1 := b.newFlowNode(ast.FlowFlagsStart)
	b.addAntecedent(label, added1)
	fmt.Fprintf(w, "antecedent-first\tchain=%s\tfirstFlags=%d\n", chainString(label.Antecedents, added1, f2, f3), uint32(added1.Flags))
	b.addAntecedent(label, added1)
	fmt.Fprintf(w, "antecedent-duplicate\tchain=%s\tfirstFlags=%d\n", chainString(label.Antecedents, added1, f2, f3), uint32(added1.Flags))
	b.addAntecedent(label, f2)
	fmt.Fprintf(w, "antecedent-second\tchain=%s\tsecondFlags=%d\n", chainString(label.Antecedents, added1, f2, f3), uint32(f2.Flags))
	b.addAntecedent(label, f3)
	fmt.Fprintf(w, "antecedent-third\tchain=%s\tthirdFlags=%d\n", chainString(label.Antecedents, added1, f2, f3), uint32(f3.Flags))

	empty := b.createBranchLabel()
	fmt.Fprintf(w, "finish-empty\tsameUnreachable=%t\n", b.finishFlowLabel(empty) == b.unreachableFlow)
	single := b.createBranchLabel()
	b.addAntecedent(single, added1)
	fmt.Fprintf(w, "finish-single\tsameFlow=%t\n", b.finishFlowLabel(single) == added1)
	multi := b.createBranchLabel()
	b.addAntecedent(multi, added1)
	b.addAntecedent(multi, f2)
	fmt.Fprintf(w, "finish-multi\tsameLabel=%t\n", b.finishFlowLabel(multi) == multi)

	referenced := b.newFlowNode(ast.FlowFlagsStart)
	before := referenced.Flags
	setFlowNodeReferenced(referenced)
	firstRef := referenced.Flags
	setFlowNodeReferenced(referenced)
	secondRef := referenced.Flags
	setFlowNodeReferenced(referenced)
	thirdRef := referenced.Flags
	fmt.Fprintf(w, "reference-flags\t%d,%d,%d,%d\n", uint32(before), uint32(firstRef), uint32(secondRef), uint32(thirdRef))

	breakFlow := b.createBranchLabel()
	continueFlow := b.createLoopLabel()
	active := &ActiveLabel{breakTarget: breakFlow, continueTarget: continueFlow, name: "loop", referenced: true}
	fmt.Fprintf(
		w,
		"active-label\tbreak=%t\tcontinue=%t\tname=%s\treferenced=%t\n",
		active.BreakTarget() == breakFlow,
		active.ContinueTarget() == continueFlow,
		active.name,
		active.referenced,
	)
}

func writeSymbolAllocation(w io.Writer, f *ast.NodeFactory) {
	b := &Binder{}
	first := b.newSymbol(ast.SymbolFlagsClass, "C")
	second := b.newSymbol(ast.SymbolFlagsFunction|ast.SymbolFlagsOptional, "f")
	declaration := f.NewIdentifier("C")
	single := b.newSingleDeclaration(declaration)
	fmt.Fprintf(
		w,
		"new-symbol\tcount=%d\tfirst=%d,%s,declNil=%t,valueNil=%t,membersNil=%t,exportsNil=%t,parentNil=%t,exportNil=%t\tsecond=%d,%s\tsingleLen=%d\tsingleSame=%t\n",
		b.symbolCount,
		uint32(first.Flags()),
		first.Name(),
		first.Declarations() == nil,
		first.ValueDeclaration() == nil,
		first.Members() == nil,
		first.Exports() == nil,
		first.Parent() == nil,
		first.ExportSymbol() == nil,
		uint32(second.Flags()),
		second.Name(),
		len(single),
		single[0] == declaration,
	)
}

func writeValueDeclaration(w io.Writer) {
	node := func(kind ast.Kind) *ast.Node { return &ast.Node{Kind: kind} }
	cases := []struct {
		name     string
		initial  ast.Kind
		next     ast.Kind
		expected ast.Kind
	}{
		{"initial-function", ast.KindUnknown, ast.KindFunctionDeclaration, ast.KindFunctionDeclaration},
		{"same-function", ast.KindFunctionDeclaration, ast.KindFunctionDeclaration, ast.KindFunctionDeclaration},
		{"assignment-to-function", ast.KindBinaryExpression, ast.KindFunctionDeclaration, ast.KindFunctionDeclaration},
		{"function-to-assignment", ast.KindFunctionDeclaration, ast.KindBinaryExpression, ast.KindFunctionDeclaration},
		{"module-to-identifier", ast.KindModuleDeclaration, ast.KindIdentifier, ast.KindIdentifier},
		{"identifier-to-function", ast.KindIdentifier, ast.KindFunctionDeclaration, ast.KindFunctionDeclaration},
		{"same-module", ast.KindModuleDeclaration, ast.KindModuleDeclaration, ast.KindModuleDeclaration},
		{"same-identifier", ast.KindIdentifier, ast.KindIdentifier, ast.KindIdentifier},
	}
	for _, item := range cases {
		symbol := ast.NewSymbol()
		if item.initial != ast.KindUnknown {
			SetValueDeclaration(symbol, node(item.initial))
		}
		next := node(item.next)
		SetValueDeclaration(symbol, next)
		fmt.Fprintf(w, "value-declaration\t%s\tkind=%d\tsame=%t\n", item.name, int(symbol.ValueDeclaration().Kind), symbol.ValueDeclaration() == next)
		_ = item.expected
	}
}

func writeSymbolHelpers(w io.Writer, f *ast.NodeFactory) {
	question := f.NewToken(ast.KindQuestionToken)
	fmt.Fprintf(
		w,
		"optional-flags\t%d,%d,%d,%d,%d,%d,%d\n",
		uint32(getOptionalSymbolFlagForNode(f.NewMethodDeclaration(nil, nil, nil, question, nil, nil, nil, nil, nil))),
		uint32(getOptionalSymbolFlagForNode(f.NewPropertyDeclaration(nil, nil, question, nil, nil))),
		uint32(getOptionalSymbolFlagForNode(f.NewMethodSignatureDeclaration(nil, nil, question, nil, nil, nil))),
		uint32(getOptionalSymbolFlagForNode(f.NewPropertySignatureDeclaration(nil, nil, question, nil, nil))),
		uint32(getOptionalSymbolFlagForNode(f.NewPropertyAssignment(nil, nil, question, nil, nil))),
		uint32(getOptionalSymbolFlagForNode(f.NewShorthandPropertyAssignment(nil, nil, question, nil, nil, nil))),
		uint32(getOptionalSymbolFlagForNode(f.NewIdentifier("x"))),
	)
	question2 := f.NewToken(ast.KindQuestionToken)
	fmt.Fprintf(
		w,
		"optional-flags-absent\t%d,%d,%d\n",
		uint32(getOptionalSymbolFlagForNode(f.NewMethodDeclaration(nil, nil, nil, nil, nil, nil, nil, nil, nil))),
		uint32(getOptionalSymbolFlagForNode(f.NewPropertyDeclaration(nil, nil, nil, nil, nil))),
		uint32(getOptionalSymbolFlagForNode(f.NewPropertySignatureDeclaration(nil, nil, nil, nil, nil))),
	)
	_ = question2

	functionDecl := f.NewFunctionDeclaration(nil, nil, nil, nil, nil, nil, nil, nil)
	varDeclarationNil := f.NewVariableDeclaration(nil, nil, nil, nil)
	varFunction := f.NewVariableDeclaration(nil, nil, nil, f.NewFunctionExpression(nil, nil, nil, nil, nil, nil, nil, nil))
	varArrow := f.NewVariableDeclaration(nil, nil, nil, f.NewArrowFunction(nil, nil, nil, nil, nil, nil, nil))
	varMethod := f.NewVariableDeclaration(nil, nil, nil, f.NewMethodDeclaration(nil, nil, nil, nil, nil, nil, nil, nil, nil))
	varNumber := f.NewVariableDeclaration(nil, nil, nil, f.NewNumericLiteral("1", 0))
	moduleDecl := &ast.Node{Kind: ast.KindModuleDeclaration}
	functionCases := []struct {
		name string
		node *ast.Node
	}{
		{"nil", nil},
		{"function-declaration", functionDecl},
		{"variable-no-initializer", varDeclarationNil},
		{"variable-function", varFunction},
		{"variable-arrow", varArrow},
		{"variable-method", varMethod},
		{"variable-number", varNumber},
		{"module", moduleDecl},
	}
	for _, item := range functionCases {
		symbol := ast.NewSymbol()
		symbol.SetValueDeclaration(item.node)
		fmt.Fprintf(w, "function-symbol\t%s\t%t\n", item.name, isFunctionSymbol(symbol))
	}

	signedCases := []struct {
		name string
		node *ast.Node
	}{
		{"plus-number", f.NewPrefixUnaryExpression(ast.KindPlusToken, f.NewNumericLiteral("1", 0))},
		{"minus-number", f.NewPrefixUnaryExpression(ast.KindMinusToken, f.NewNumericLiteral("1", 0))},
		{"plus-identifier", f.NewPrefixUnaryExpression(ast.KindPlusToken, f.NewIdentifier("x"))},
		{"tilde-number", f.NewPrefixUnaryExpression(ast.KindTildeToken, f.NewNumericLiteral("1", 0))},
		{"number", f.NewNumericLiteral("1", 0)},
	}
	for _, item := range signedCases {
		fmt.Fprintf(w, "signed-number\t%s\t%t\n", item.name, isSignedNumericLiteral(item.node))
	}

	id := func() *ast.Node { return f.NewIdentifier("x") }
	conditionParent := func(name string, parent, child *ast.Node, expected *ast.Node) {
		_ = expected
		child.Parent = parent
		fmt.Fprintf(w, "statement-condition\t%s\t%t\n", name, isStatementCondition(child))
	}
	ifExpr := f.NewIfStatement(id(), id(), nil)
	conditionParent("if-condition", ifExpr, ifExpr.AsIfStatement().Expression, nil)
	conditionParent("if-then", ifExpr, ifExpr.AsIfStatement().ThenStatement, nil)
	whileExpr := f.NewWhileStatement(id(), id())
	conditionParent("while-condition", whileExpr, whileExpr.AsWhileStatement().Expression, nil)
	conditionParent("while-body", whileExpr, whileExpr.AsWhileStatement().Statement, nil)
	doExpr := f.NewDoStatement(id(), id())
	conditionParent("do-expression", doExpr, doExpr.AsDoStatement().Expression, nil)
	forExpr := f.NewForStatement(id(), id(), nil, id())
	conditionParent("for-condition", forExpr, forExpr.AsForStatement().Condition, nil)
	conditionParent("for-initializer", forExpr, forExpr.AsForStatement().Initializer, nil)
	conditionalExpr := f.NewConditionalExpression(id(), f.NewToken(ast.KindQuestionToken), id(), f.NewToken(ast.KindColonToken), id())
	conditionParent("conditional-condition", conditionalExpr, conditionalExpr.AsConditionalExpression().Condition, nil)
	conditionParent("conditional-true", conditionalExpr, conditionalExpr.AsConditionalExpression().WhenTrue, nil)

	fmt.Fprintf(
		w,
		"top-level-logical\tplain=%t\tif-condition=%t\tparen=%t\tprefix-not=%t\tlogical-and=%t\toptional-expression=%t\toptional-name=%t\n",
		testTopLevel(f, func(child *ast.Node) *ast.Node { return f.NewExpressionStatement(child) }),
		testTopLevelIfCondition(f),
		testTopLevelParenthesized(f),
		testTopLevelPrefixNot(f),
		testTopLevelLogicalAnd(f),
		testTopLevelOptionalExpression(f),
		testTopLevelOptionalName(f),
	)
}

func linkChild(f *ast.NodeFactory, parent func(*ast.Node) *ast.Node) (*ast.Node, *ast.Node) {
	child := f.NewIdentifier("x")
	root := parent(child)
	child.Parent = root
	return child, root
}

func testTopLevel(f *ast.NodeFactory, parent func(*ast.Node) *ast.Node) bool {
	child, _ := linkChild(f, parent)
	return isTopLevelLogicalExpression(child)
}

func testTopLevelIfCondition(f *ast.NodeFactory) bool {
	child, root := linkChild(f, func(child *ast.Node) *ast.Node {
		return f.NewIfStatement(child, nil, nil)
	})
	_ = root
	return isTopLevelLogicalExpression(child)
}

func testTopLevelParenthesized(f *ast.NodeFactory) bool {
	child := f.NewIdentifier("x")
	parent := f.NewParenthesizedExpression(child)
	child.Parent = parent
	statement := f.NewExpressionStatement(parent)
	parent.Parent = statement
	return isTopLevelLogicalExpression(child)
}

func testTopLevelPrefixNot(f *ast.NodeFactory) bool {
	child := f.NewIdentifier("x")
	parent := f.NewPrefixUnaryExpression(ast.KindExclamationToken, child)
	child.Parent = parent
	statement := f.NewExpressionStatement(parent)
	parent.Parent = statement
	return isTopLevelLogicalExpression(child)
}

func testTopLevelLogicalAnd(f *ast.NodeFactory) bool {
	child := f.NewIdentifier("x")
	parent := f.NewBinaryExpression(nil, child, nil, f.NewToken(ast.KindAmpersandAmpersandToken), f.NewIdentifier("y"))
	child.Parent = parent
	return isTopLevelLogicalExpression(child)
}

func testTopLevelOptionalExpression(f *ast.NodeFactory) bool {
	child := f.NewIdentifier("x")
	parent := f.NewPropertyAccessExpression(child, f.NewToken(ast.KindQuestionDotToken), f.NewIdentifier("b"), ast.NodeFlagsOptionalChain)
	child.Parent = parent
	return isTopLevelLogicalExpression(child)
}

func testTopLevelOptionalName(f *ast.NodeFactory) bool {
	child := f.NewIdentifier("x")
	root := f.NewPropertyAccessExpression(
		f.NewIdentifier("a"),
		f.NewToken(ast.KindQuestionDotToken),
		child,
		ast.NodeFlagsOptionalChain,
	)
	child.Parent = root
	return isTopLevelLogicalExpression(child)
}

func writeAdditionalHelpers(w io.Writer, f *ast.NodeFactory, t oracleTrees) {
	lateBinder := newOracleBinder()
	lateTarget := lateBinder.newSymbol(ast.SymbolFlagsClass, "target")
	firstDeclaration := f.NewIdentifier("p")
	secondDeclaration := f.NewIdentifier("q")
	lateBinder.addLateBoundAssignmentDeclarationToSymbol(firstDeclaration, lateTarget)
	assignment := lateTarget.Exports().Get(ast.InternalSymbolNameAssignmentDeclaration)
	firstCount := lateBinder.symbolCount
	firstDeclarations := assignment.Declarations()
	lateBinder.addLateBoundAssignmentDeclarationToSymbol(secondDeclaration, lateTarget)
	assignmentAfter := lateTarget.Exports().Get(ast.InternalSymbolNameAssignmentDeclaration)
	secondDeclarations := assignmentAfter.Declarations()
	fmt.Fprintf(
		w,
		"late-bound\tcount=%d\tfirstCount=%d\texists=%t\tsame=%t\tname=%t\tflags=%d\tfirstLen=%d\tsecondLen=%d\tfirstSame=%t\tsecondSame=%t\n",
		lateBinder.symbolCount,
		firstCount,
		assignment != nil,
		assignment == assignmentAfter,
		assignment.Name() == ast.InternalSymbolNameAssignmentDeclaration,
		uint32(assignment.Flags()),
		len(firstDeclarations),
		len(secondDeclarations),
		len(firstDeclarations) == 1 && firstDeclarations[0] == firstDeclaration,
		len(secondDeclarations) == 2 && secondDeclarations[0] == firstDeclaration && secondDeclarations[1] == secondDeclaration,
	)

	commonJSBinder := newOracleBinder()
	moduleSymbol := commonJSBinder.newSymbol(ast.SymbolFlagsValueModule, "mod")
	moduleExports := ast.GetExports(moduleSymbol, &commonJSBinder.symbolExtraArena)
	exportEquals := commonJSBinder.newSymbol(ast.SymbolFlagsProperty, ast.InternalSymbolNameExportEquals)
	typeOnly := commonJSBinder.newSymbol(ast.SymbolFlagsInterface, "TypeOnly")
	classValue := commonJSBinder.newSymbol(ast.SymbolFlagsClass, "ClassValue")
	namespaceOnly := commonJSBinder.newSymbol(ast.SymbolFlagsNamespaceModule, "NsOnly")
	functionOnly := commonJSBinder.newSymbol(ast.SymbolFlagsFunction, "FunctionOnly")
	moduleExports.Set(exportEquals.Name(), exportEquals)
	moduleExports.Set("TypeOnly", typeOnly)
	moduleExports.Set("ClassValue", classValue)
	moduleExports.Set("NsOnly", namespaceOnly)
	moduleExports.Set("FunctionOnly", functionOnly)
	countBeforeCommonJS := commonJSBinder.symbolCount
	commonJSBinder.bindCommonJSTypeExports(moduleSymbol)
	promoted := exportEquals.Exports()
	var keys []string
	for key := range promoted.All() {
		keys = append(keys, key)
	}
	fmt.Fprintf(
		w,
		"commonjs-type-exports\tkeys=%s\tflags=%d\tcountSame=%t\ttype=%t\tclass=%t\tnamespace=%t\tfunctionAbsent=%t\tlen=%d\n",
		strings.Join(keys, ","),
		uint32(exportEquals.Flags()),
		commonJSBinder.symbolCount == countBeforeCommonJS,
		promoted.Get("TypeOnly") == typeOnly,
		promoted.Get("ClassValue") == classValue,
		promoted.Get("NsOnly") == namespaceOnly,
		promoted.Get("FunctionOnly") == nil,
		promoted.Len(),
	)
	noExportEqualsModule := commonJSBinder.newSymbol(ast.SymbolFlagsValueModule, "plain")
	ast.GetExports(noExportEqualsModule, &commonJSBinder.symbolExtraArena).Set("Kept", functionOnly)
	commonJSBinder.bindCommonJSTypeExports(noExportEqualsModule)
	fmt.Fprintf(w, "commonjs-no-export-equals\tkept=%t\n", noExportEqualsModule.Exports().Get("Kept") == functionOnly)

	expandoBinder := newOracleBinder()
	expandoContainer := f.NewIdentifier("container")
	expandoBlock := f.NewBlock(nil, false)
	expandoFirst := f.NewIdentifier("p")
	expandoSecond := f.NewIdentifier("q")
	expandoBinder.container = expandoContainer
	expandoBinder.blockScopeContainer = expandoBlock
	expandoBinder.bindExpandoPropertyAssignment(expandoFirst)
	expandoBinder.bindExpandoPropertyAssignment(expandoSecond)
	fmt.Fprintf(
		w,
		"expando-assignment\tlen=%d\tfirst=%t\tsecond=%t\tcontainers=%t\tblocks=%t\n",
		len(expandoBinder.expandoAssignments),
		expandoBinder.expandoAssignments[0].node == expandoFirst,
		expandoBinder.expandoAssignments[1].node == expandoSecond,
		expandoBinder.expandoAssignments[0].container == expandoContainer && expandoBinder.expandoAssignments[1].container == expandoContainer,
		expandoBinder.expandoAssignments[0].blockScopeContainer == expandoBlock && expandoBinder.expandoAssignments[1].blockScopeContainer == expandoBlock,
	)

	labelBinder := newOracleBinder()
	label1 := &ActiveLabel{name: "a"}
	label2 := &ActiveLabel{name: "b"}
	label3 := &ActiveLabel{name: "c"}
	label1.next = label2
	label2.next = label3
	labelBinder.activeLabelList = label1
	found := labelBinder.findActiveLabel("b")
	missing := labelBinder.findActiveLabel("missing")
	sentinel := labelBinder.createBranchLabel()
	target := labelBinder.createBranchLabel()
	label3.continueTarget = sentinel
	innerNode := f.NewIdentifier("x")
	labeled1 := f.NewLabeledStatement(f.NewIdentifier("a"), innerNode)
	innerNode.Parent = labeled1
	labeled2 := f.NewLabeledStatement(f.NewIdentifier("b"), labeled1)
	labeled1.Parent = labeled2
	labeled2.Parent = &ast.Node{Kind: ast.KindExpressionStatement}
	resultTarget := labelBinder.setContinueTarget(innerNode, target)
	fmt.Fprintf(
		w,
		"labels\tfound=%t\tmissingNil=%t\tresult=%t\tfirst=%t\tsecond=%t\tthirdPreserved=%t\n",
		found == label2,
		missing == nil,
		resultTarget == target,
		label1.continueTarget == target,
		label2.continueTarget == target,
		label3.continueTarget == sentinel,
	)

	breakBinder := newOracleBinder()
	startFlow := breakBinder.newFlowNode(ast.FlowFlagsStart)
	breakBinder.currentFlow = startFlow
	breakLabel := breakBinder.createBranchLabel()
	breakBinder.bindBreakOrContinueFlow(breakLabel)
	fmt.Fprintf(
		w,
		"break-flow\thead=%t\tunreachable=%t\teffects=%t\tanteFlags=%d\n",
		breakLabel.Antecedents != nil && breakLabel.Antecedents.Flow == startFlow,
		breakBinder.currentFlow == breakBinder.unreachableFlow,
		breakBinder.hasFlowEffects,
		uint32(startFlow.Flags),
	)
	nullBreakBinder := newOracleBinder()
	unchangedFlow := nullBreakBinder.newFlowNode(ast.FlowFlagsStart)
	nullBreakBinder.currentFlow = unchangedFlow
	nullBreakBinder.bindBreakOrContinueFlow(nil)
	fmt.Fprintf(
		w,
		"break-flow-nil\tunchanged=%t\teffects=%t\n",
		nullBreakBinder.currentFlow == unchangedFlow,
		nullBreakBinder.hasFlowEffects,
	)

	branchBinder := newOracleBinder()
	oldTrue := branchBinder.createBranchLabel()
	oldFalse := branchBinder.createBranchLabel()
	newTrue := branchBinder.createBranchLabel()
	newFalse := branchBinder.createBranchLabel()
	replacement := branchBinder.createBranchLabel()
	branchBinder.currentTrueTarget = oldTrue
	branchBinder.currentFalseTarget = oldFalse
	seenTrue := false
	seenFalse := false
	seenValue := false
	valueNode := f.NewIdentifier("value")
	branchBinder.doWithConditionalBranches(
		func(b *Binder, value *ast.Node) bool {
			seenTrue = b.currentTrueTarget == newTrue
			seenFalse = b.currentFalseTarget == newFalse
			seenValue = value == valueNode
			b.currentTrueTarget = replacement
			return true
		},
		valueNode,
		newTrue,
		newFalse,
	)
	fmt.Fprintf(
		w,
		"conditional-branches\tseenTrue=%t\tseenFalse=%t\tseenValue=%t\trestoredTrue=%t\trestoredFalse=%t\n",
		seenTrue,
		seenFalse,
		seenValue,
		branchBinder.currentTrueTarget == oldTrue,
		branchBinder.currentFalseTarget == oldFalse,
	)

	logicalCases := []struct {
		name string
		node *ast.Node
	}{
		{"and-assign", t.binary(t.id("a"), ast.KindAmpersandAmpersandEqualsToken, t.id("b"))},
		{"or-assign-parenthesized", t.paren(t.binary(t.id("a"), ast.KindBarBarEqualsToken, t.id("b")))},
		{"nullish-assign-nested", t.paren(t.paren(t.binary(t.id("a"), ast.KindQuestionQuestionEqualsToken, t.id("b"))))},
		{"assign", t.binary(t.id("a"), ast.KindEqualsToken, t.id("b"))},
		{"logical-and", t.binary(t.id("a"), ast.KindAmpersandAmpersandToken, t.id("b"))},
		{"parenthesized-identifier", t.paren(t.id("a"))},
	}
	for _, item := range logicalCases {
		fmt.Fprintf(w, "logical-assignment\t%s\t%t\n", item.name, isLogicalAssignmentExpression(item.node))
	}

	base := t.id("a")
	propertyLeft := t.prop(base, t.id("c"), false)
	binaryAssignment := t.binary(propertyLeft, ast.KindEqualsToken, t.id("d"))
	elementLeft := t.elem(base, t.id("c"), false)
	elementAssignment := t.binary(elementLeft, ast.KindEqualsToken, t.id("d"))
	firstArgument := t.id("arg")
	callHelper := t.call(t.id("helper"), []*ast.Node{firstArgument, t.id("other")}, false)
	fmt.Fprintf(
		w,
		"property-parent\tbinaryProperty=%t\tbinaryElement=%t\tcallArgument=%t\n",
		getParentOfPropertyAssignment(binaryAssignment) == base,
		getParentOfPropertyAssignment(elementAssignment) == base,
		getParentOfPropertyAssignment(callHelper) == firstArgument,
	)

	fmt.Fprintf(
		w,
		"generator-expression\tasterisk=%t\tplain=%t\tdeclaration=%t\tarrow=%t\n",
		isGeneratorFunctionExpression(f.NewFunctionExpression(nil, f.NewToken(ast.KindAsteriskToken), nil, nil, nil, nil, nil, nil)),
		isGeneratorFunctionExpression(f.NewFunctionExpression(nil, nil, nil, nil, nil, nil, nil, nil)),
		isGeneratorFunctionExpression(f.NewFunctionDeclaration(nil, f.NewToken(ast.KindAsteriskToken), nil, nil, nil, nil, nil, nil)),
		isGeneratorFunctionExpression(f.NewArrowFunction(nil, nil, nil, nil, nil, nil, nil)),
	)

	fmt.Fprintf(
		w,
		"eval-arguments\teval=%t\targuments=%t\tother=%t\tstring=%t\n",
		isEvalOrArgumentsIdentifier(f.NewIdentifier("eval")),
		isEvalOrArgumentsIdentifier(f.NewIdentifier("arguments")),
		isEvalOrArgumentsIdentifier(f.NewIdentifier("other")),
		isEvalOrArgumentsIdentifier(f.NewStringLiteral("eval", 0)),
	)

	const jsDocRangeText = "   @satisfies value satisfies T"
	jsDocRangeFile := f.NewSourceFile(
		ast.SourceFileParseOptions{},
		jsDocRangeText,
		nil,
		f.NewToken(ast.KindEndOfFile),
	).AsSourceFile()
	tagName := f.NewIdentifier("satisfies")
	tagName.Loc = core.NewTextRange(4, 13)
	targetType := f.NewKeywordTypeNode(ast.KindAnyKeyword)
	targetType.Flags |= ast.NodeFlagsReparsed
	targetType.Loc = core.NewTextRange(30, 31)
	tagType := f.NewKeywordTypeNode(ast.KindAnyKeyword)
	tagType.Loc = core.NewTextRange(30, 31)
	jsDocType := f.NewJSDocTypeExpression(tagType)
	satisfiesTag := f.NewJSDocSatisfiesTag(tagName, jsDocType, nil)
	jsDoc := f.NewJSDoc(nil, f.NewNodeList([]*ast.Node{satisfiesTag}))
	holder := f.NewVariableStatement(nil, nil)
	holder.Flags |= ast.NodeFlagsHasJSDoc
	rangeExpression := f.NewIdentifier("value")
	rangeSatisfies := f.NewSatisfiesExpression(rangeExpression, targetType)
	rangeExpression.Parent = rangeSatisfies
	targetType.Parent = rangeSatisfies
	rangeSatisfies.Parent = holder
	jsDocRangeFile.SetJSDocCache(map[*ast.Node][]*ast.Node{holder: {jsDoc}})
	jsDocRange := scanner.GetErrorRangeForNode(jsDocRangeFile, rangeSatisfies)

	plainType := f.NewKeywordTypeNode(ast.KindAnyKeyword)
	plainExpression := f.NewIdentifier("value")
	plainSatisfies := f.NewSatisfiesExpression(plainExpression, plainType)
	plainExpression.Loc = core.NewTextRange(20, 25)
	plainExpression.Parent = plainSatisfies
	plainType.Parent = plainSatisfies
	plainRange := scanner.GetErrorRangeForNode(jsDocRangeFile, plainSatisfies)
	fmt.Fprintf(
		w,
		"jsdoc-satisfies-range\tpos=%d\tend=%d\tplainPos=%d\tplainEnd=%d\n",
		jsDocRange.Pos(),
		jsDocRange.End(),
		plainRange.Pos(),
		plainRange.End(),
	)
}

func binderHex(text string) string {
	return hex.EncodeToString([]byte(text))
}

func writeDeclareSymbol(w io.Writer, f *ast.NodeFactory, t oracleTrees) {
	id := func(name string) *ast.Node { return f.NewIdentifier(name) }
	loc := func(node *ast.Node, pos, end int) {
		node.Loc = core.NewTextRange(pos, end)
	}
	mods := func(kind ast.Kind) *ast.ModifierList {
		return f.NewModifierList([]*ast.Node{f.NewToken(kind)})
	}
	newFile := func(text string) *ast.SourceFile {
		return f.NewSourceFile(ast.SourceFileParseOptions{}, text, nil, f.NewToken(ast.KindEndOfFile)).AsSourceFile()
	}
	declarationName := func(label string, node *ast.Node) {
		b := newOracleBinder()
		fmt.Fprintf(w, "declaration-name\t%s\t%s\n", label, binderHex(b.getDeclarationName(node)))
	}

	functionWithName := func(name string) *ast.Node {
		return f.NewFunctionDeclaration(nil, nil, id(name), nil, nil, nil, nil, nil)
	}
	declarationName("function", functionWithName("foo"))
	declarationName("export-equals", f.NewExportAssignment(nil, true, nil, id("x")))
	declarationName("export-default", f.NewExportAssignment(nil, false, nil, id("x")))
	declarationName("module-string", f.NewModuleDeclaration(nil, ast.KindModuleKeyword, t.str("pkg"), nil, nil))
	patternModule := f.NewModuleDeclaration(
		nil,
		ast.KindModuleKeyword,
		t.str("pkg/*"),
		f.NewTypeLiteralNode(nil),
		nil,
	)
	declarationName("module-pattern", patternModule)
	declarationName("module-global", f.NewModuleDeclaration(nil, ast.KindGlobalKeyword, id("global"), nil, nil))

	classNode := f.NewClassDeclaration(nil, id("C"), nil, nil, nil).AsClassDeclaration()
	classNode.Symbol = ast.NewSymbol()
	privateProperty := f.NewPropertyDeclaration(nil, f.NewPrivateIdentifier("slot"), nil, nil, nil)
	privateProperty.Parent = classNode.AsNode()
	declarationName("private", privateProperty)
	declarationName(
		"computed-string",
		f.NewPropertyDeclaration(nil, f.NewComputedPropertyName(t.str("abc")), nil, nil, nil),
	)
	declarationName(
		"computed-signed",
		f.NewPropertyDeclaration(
			nil,
			f.NewComputedPropertyName(f.NewPrefixUnaryExpression(ast.KindMinusToken, t.num("1"))),
			nil,
			nil,
			nil,
		),
	)
	declarationName(
		"jsx-namespaced",
		f.NewPropertyDeclaration(nil, f.NewJsxNamespacedName(id("ns"), id("tag")), nil, nil, nil),
	)
	declarationName("constructor", f.NewConstructorDeclaration(nil, nil, nil, nil, nil, nil))
	declarationName("function-type", f.NewFunctionTypeNode(nil, nil, nil))
	declarationName("constructor-type", f.NewConstructorTypeNode(nil, nil, nil, nil))
	declarationName("index-signature", f.NewIndexSignatureDeclaration(nil, nil, nil))
	declarationName("export-declaration", f.NewExportDeclaration(nil, false, nil, nil, nil))
	declarationName("source-file", newFile("").AsNode())
	declarationName("binary", f.NewBinaryExpression(nil, id("a"), nil, f.NewToken(ast.KindEqualsToken), id("b")))

	// New symbol and compatible merge.
	{
		b := newOracleBinder()
		file := newFile("function f() {}\nfunction f() {}")
		table := ast.NewSymbolTable()
		firstName := id("f")
		secondName := id("f")
		first := f.NewFunctionDeclaration(nil, nil, firstName, nil, nil, nil, nil, nil)
		second := f.NewFunctionDeclaration(nil, nil, secondName, nil, nil, nil, nil, nil)
		first.Parent = file.AsNode()
		second.Parent = file.AsNode()
		firstName.Parent = first
		secondName.Parent = second
		loc(firstName, 9, 10)
		loc(first, 0, 17)
		loc(secondName, 26, 27)
		loc(second, 18, 35)
		firstSymbol := b.declareSymbol(table, nil, first, ast.SymbolFlagsFunction, ast.SymbolFlagsFunctionExcludes)
		secondSymbol := b.declareSymbol(table, nil, second, ast.SymbolFlagsFunction, ast.SymbolFlagsFunctionExcludes)
		fmt.Fprintf(
			w,
			"declare-merge\tsame=%t\ttable=%t\tflags=%d\tname=%s\tcount=%d\tdecls=%d,%t,%t\tsymbols=%t,%t\tvalueFirst=%t\tlocalNil=%t\tdiags=%d\n",
			firstSymbol == secondSymbol,
			table.Get("f") == firstSymbol,
			uint32(firstSymbol.Flags()),
			firstSymbol.Name(),
			b.symbolCount,
			len(firstSymbol.Declarations()),
			firstSymbol.Declarations()[0] == first,
			firstSymbol.Declarations()[1] == second,
			first.Symbol() == firstSymbol,
			second.Symbol() == firstSymbol,
			firstSymbol.ValueDeclaration() == first,
			first.LocalSymbol() == nil,
			len(file.BindDiagnostics()),
		)
	}

	// Block-scoped conflict diagnostics and new conflicting symbol.
	{
		b := newOracleBinder()
		file := newFile("let x; class x {}")
		b.file = file
		table := ast.NewSymbolTable()
		firstName := id("x")
		secondName := id("x")
		first := f.NewVariableDeclaration(firstName, nil, nil, nil)
		second := f.NewClassDeclaration(nil, secondName, nil, nil, nil)
		first.Parent = file.AsNode()
		second.Parent = file.AsNode()
		firstName.Parent = first
		secondName.Parent = second
		loc(firstName, 4, 5)
		loc(first, 0, 6)
		loc(secondName, 13, 14)
		loc(second, 7, 16)
		oldSymbol := b.declareSymbol(table, nil, first, ast.SymbolFlagsBlockScopedVariable, ast.SymbolFlagsBlockScopedVariableExcludes)
		newSymbol := b.declareSymbol(table, nil, second, ast.SymbolFlagsClass, ast.SymbolFlagsClassExcludes)
		diags := file.BindDiagnostics()
		fmt.Fprintf(
			w,
			"declare-conflict-block\tsame=%t\ttableOld=%t\toldFlags=%d\tnewFlags=%d\tcount=%d\toldDecls=%d\tnewDecls=%d\tslots=%t,%t\tdiagCount=%d\tcodes=%d,%d\tranges=%d-%d,%d-%d\targs=%s,%s\trelated=%d,%d\n",
			oldSymbol == newSymbol,
			table.Get("x") == oldSymbol,
			uint32(oldSymbol.Flags()),
			uint32(newSymbol.Flags()),
			b.symbolCount,
			len(oldSymbol.Declarations()),
			len(newSymbol.Declarations()),
			first.Symbol() == oldSymbol,
			second.Symbol() == newSymbol,
			len(diags),
			diags[0].Code(),
			diags[1].Code(),
			diags[0].Pos(),
			diags[0].End(),
			diags[1].Pos(),
			diags[1].End(),
			diags[0].MessageArgs()[0],
			diags[1].MessageArgs()[0],
			len(diags[0].RelatedInformation()),
			len(diags[1].RelatedInformation()),
		)
	}

	// Duplicate identifier message selection.
	{
		b := newOracleBinder()
		file := newFile("var y; class y {}")
		b.file = file
		table := ast.NewSymbolTable()
		firstName := id("y")
		secondName := id("y")
		first := f.NewVariableDeclaration(firstName, nil, nil, nil)
		second := f.NewClassDeclaration(nil, secondName, nil, nil, nil)
		first.Parent = file.AsNode()
		second.Parent = file.AsNode()
		firstName.Parent = first
		secondName.Parent = second
		loc(firstName, 4, 5)
		loc(first, 0, 6)
		loc(secondName, 13, 14)
		loc(second, 7, 16)
		b.declareSymbol(table, nil, first, ast.SymbolFlagsFunctionScopedVariable, ast.SymbolFlagsFunctionScopedVariableExcludes)
		b.declareSymbol(table, nil, second, ast.SymbolFlagsClass, ast.SymbolFlagsClassExcludes)
		diags := file.BindDiagnostics()
		fmt.Fprintf(
			w,
			"declare-conflict-duplicate\tcodes=%d,%d\tranges=%d-%d,%d-%d\targs=%s,%s\n",
			diags[0].Code(),
			diags[1].Code(),
			diags[0].Pos(),
			diags[0].End(),
			diags[1].Pos(),
			diags[1].End(),
			diags[0].MessageArgs()[0],
			diags[1].MessageArgs()[0],
		)
	}

	// Replaceable-by-method rules.
	{
		b := newOracleBinder()
		file := newFile("m m m m m")
		b.file = file
		table := ast.NewSymbolTable()
		first := f.NewPropertyDeclaration(nil, id("m"), nil, nil, nil)
		second := f.NewMethodDeclaration(nil, nil, id("m"), nil, nil, nil, nil, nil, nil)
		oldSymbol := b.declareSymbolEx(table, nil, first, ast.SymbolFlagsProperty, 0, true, false)
		newSymbol := b.declareSymbolEx(table, nil, second, ast.SymbolFlagsMethod, ast.SymbolFlagsMethodExcludes, false, false)

		normalBinder := newOracleBinder()
		normalTable := ast.NewSymbolTable()
		normalNode := f.NewPropertyDeclaration(nil, id("m"), nil, nil, nil)
		replaceableNode := f.NewPropertyDeclaration(nil, id("m"), nil, nil, nil)
		normalSymbol := normalBinder.declareSymbol(normalTable, nil, normalNode, ast.SymbolFlagsProperty, 0)
		earlyResult := normalBinder.declareSymbolEx(normalTable, nil, replaceableNode, ast.SymbolFlagsProperty, 0, true, false)

		rBinder := newOracleBinder()
		rTable := ast.NewSymbolTable()
		r1 := f.NewPropertyDeclaration(nil, id("m"), nil, nil, nil)
		r2 := f.NewPropertyDeclaration(nil, id("m"), nil, nil, nil)
		rs1 := rBinder.declareSymbolEx(rTable, nil, r1, ast.SymbolFlagsProperty, 0, true, false)
		rs2 := rBinder.declareSymbolEx(rTable, nil, r2, ast.SymbolFlagsProperty, 0, true, false)
		fmt.Fprintf(
			w,
			"declare-replaceable\tdiscarded=%t\ttableNew=%t\toldFlags=%d\toldDecls=%d\tnewFlags=%d\tslots=%t,%t\tdiags=%d\tearlySame=%t\tearlyNodeNil=%t\tearlyDecls=%d\tearlyCount=%d\tbothSame=%t\tbothFlags=%d\tbothDecls=%d\n",
			oldSymbol != newSymbol,
			table.Get("m") == newSymbol,
			uint32(oldSymbol.Flags()),
			len(oldSymbol.Declarations()),
			uint32(newSymbol.Flags()),
			first.Symbol() == oldSymbol,
			second.Symbol() == newSymbol,
			len(file.BindDiagnostics()),
			earlyResult == normalSymbol,
			replaceableNode.Symbol() == nil,
			len(normalSymbol.Declarations()),
			normalBinder.symbolCount,
			rs1 == rs2,
			uint32(rs1.Flags()),
			len(rs1.Declarations()),
		)
	}

	// Assignment/variable merge exemption.
	{
		b := newOracleBinder()
		table := ast.NewSymbolTable()
		existing := b.newSymbol(ast.SymbolFlagsFunctionScopedVariable|ast.SymbolFlagsAssignment, "a")
		table.Set("a", existing)
		node := f.NewVariableDeclaration(id("a"), nil, nil, nil)
		result := b.declareSymbol(table, nil, node, ast.SymbolFlagsBlockScopedVariable, ast.SymbolFlagsBlockScopedVariableExcludes)
		fmt.Fprintf(
			w,
			"declare-assignment-merge\tsame=%t\tflags=%d\tdecls=%d\tslot=%t\tcount=%d\n",
			result == existing,
			uint32(result.Flags()),
			len(result.Declarations()),
			node.Symbol() == existing,
			b.symbolCount,
		)
	}

	// Multiple default export diagnostics and related information.
	{
		b := newOracleBinder()
		file := newFile("foo bar")
		b.file = file
		table := ast.NewSymbolTable()
		parent := b.newSymbol(ast.SymbolFlagsValueModule, "mod")
		firstName := id("foo")
		secondName := id("bar")
		first := f.NewFunctionDeclaration(mods(ast.KindDefaultKeyword), nil, firstName, nil, nil, nil, nil, nil)
		second := f.NewFunctionDeclaration(mods(ast.KindDefaultKeyword), nil, secondName, nil, nil, nil, nil, nil)
		first.Parent = file.AsNode()
		second.Parent = file.AsNode()
		firstName.Parent = first
		secondName.Parent = second
		loc(firstName, 0, 3)
		loc(first, 0, 3)
		loc(secondName, 4, 7)
		loc(second, 4, 7)
		oldSymbol := b.declareSymbol(table, parent, first, ast.SymbolFlagsFunction, ast.SymbolFlagsAll)
		newSymbol := b.declareSymbol(table, parent, second, ast.SymbolFlagsFunction, ast.SymbolFlagsAll)
		diags := file.BindDiagnostics()
		fmt.Fprintf(
			w,
			"declare-default-conflict\tsame=%t\ttableOld=%t\toldName=%s\tnewName=%s\tcount=%d\tcodes=%d,%d\tranges=%d-%d,%d-%d\trelated=%d:%d,%d:%d\n",
			oldSymbol == newSymbol,
			table.Get(ast.InternalSymbolNameDefault) == oldSymbol,
			binderHex(oldSymbol.Name()),
			binderHex(newSymbol.Name()),
			b.symbolCount,
			diags[0].Code(),
			diags[1].Code(),
			diags[0].Pos(),
			diags[0].End(),
			diags[1].Pos(),
			diags[1].End(),
			diags[0].RelatedInformation()[0].Code(),
			diags[0].RelatedInformation()[0].Pos(),
			diags[1].RelatedInformation()[0].Code(),
			diags[1].RelatedInformation()[0].Pos(),
		)
	}

	// Enum conflict diagnostic.
	{
		b := newOracleBinder()
		file := newFile("E E")
		b.file = file
		table := ast.NewSymbolTable()
		firstName := id("E")
		secondName := id("E")
		first := f.NewEnumDeclaration(nil, firstName, nil)
		second := f.NewClassDeclaration(nil, secondName, nil, nil, nil)
		first.Parent = file.AsNode()
		second.Parent = file.AsNode()
		firstName.Parent = first
		secondName.Parent = second
		loc(firstName, 0, 1)
		loc(first, 0, 1)
		loc(secondName, 2, 3)
		loc(second, 2, 3)
		b.declareSymbol(table, nil, first, ast.SymbolFlagsRegularEnum, ast.SymbolFlagsRegularEnumExcludes)
		b.declareSymbol(table, nil, second, ast.SymbolFlagsClass, ast.SymbolFlagsClassExcludes)
		diags := file.BindDiagnostics()
		fmt.Fprintf(
			w,
			"declare-enum-conflict\tcodes=%d,%d\tranges=%d-%d,%d-%d\targsNil=%t,%t\n",
			diags[0].Code(),
			diags[1].Code(),
			diags[0].Pos(),
			diags[0].End(),
			diags[1].Pos(),
			diags[1].End(),
			diags[0].MessageArgs() == nil,
			diags[1].MessageArgs() == nil,
		)
	}

	// Computed name and missing-name handling.
	{
		b := newOracleBinder()
		table := ast.NewSymbolTable()
		computedNode := f.NewVariableDeclaration(id("ignored"), nil, nil, nil)
		computedSymbol := b.declareSymbolEx(
			table,
			nil,
			computedNode,
			ast.SymbolFlagsProperty,
			ast.SymbolFlagsNone,
			false,
			true,
		)
		missingNode := f.NewVariableDeclaration(nil, nil, nil, nil)
		missingSymbol := b.declareSymbol(
			table,
			nil,
			missingNode,
			ast.SymbolFlagsProperty,
			ast.SymbolFlagsNone,
		)
		fmt.Fprintf(
			w,
			"declare-computed-missing\tcomputedName=%s\tcomputedTable=%t\tcomputedSlot=%t\tmissingName=%s\tmissingTable=%t\tmissingSlot=%t\tcount=%d\ttableLen=%d\n",
			binderHex(computedSymbol.Name()),
			table.Get(ast.InternalSymbolNameComputed) == computedSymbol,
			computedNode.Symbol() == computedSymbol,
			binderHex(missingSymbol.Name()),
			table.Get(ast.InternalSymbolNameMissing) == nil,
			missingNode.Symbol() == missingSymbol,
			b.symbolCount,
			table.Len(),
		)
	}
}

func writeScopeBinding(w io.Writer, f *ast.NodeFactory) {
	id := func(name string) *ast.Node { return f.NewIdentifier(name) }
	mods := func(kind ast.Kind) *ast.ModifierList {
		return f.NewModifierList([]*ast.Node{f.NewToken(kind)})
	}
	newFile := func(text string) *ast.SourceFile {
		return f.NewSourceFile(ast.SourceFileParseOptions{}, text, nil, f.NewToken(ast.KindEndOfFile)).AsSourceFile()
	}

	{
		block := f.NewBlock(nil, false)
		first := ast.GetLocals(block)
		second := ast.GetLocals(block)
		fmt.Fprintf(w, "locals\tsame=%t\tlen=%d\tnonNil=%t\n", first == second, first.Len(), first != nil)
	}

	{
		b := newOracleBinder()
		file := newFile("x")
		b.file = file
		node := f.NewVariableDeclaration(id("x"), nil, nil, nil)
		node.Parent = file.AsNode()
		symbol := b.declareSourceFileMember(node, ast.SymbolFlagsFunctionScopedVariable, ast.SymbolFlagsFunctionScopedVariableExcludes)
		fmt.Fprintf(
			w,
			"sourcefile-global\tlocals=%t\tparentNil=%t\tslot=%t\texportsNil=%t\tcount=%d\n",
			symbol == file.Locals.Get("x"),
			symbol.Parent() == nil,
			node.Symbol() == symbol,
			file.Symbol == nil || file.Symbol.Exports() == nil,
			b.symbolCount,
		)
	}

	{
		b := newOracleBinder()
		file := newFile("export function f() {}")
		b.file = file
		file.ExternalModuleIndicator = file.AsNode()
		file.Symbol = b.newSymbol(ast.SymbolFlagsValueModule, "\"mod\"")
		b.container = file.AsNode()
		node := f.NewFunctionDeclaration(
			mods(ast.KindExportKeyword),
			nil,
			id("f"),
			nil,
			nil,
			nil,
			nil,
			nil,
		)
		node.Parent = file.AsNode()
		local := b.declareSourceFileMember(node, ast.SymbolFlagsFunction, ast.SymbolFlagsFunctionExcludes)
		exported := local.ExportSymbol()
		fmt.Fprintf(
			w,
			"sourcefile-external\tlocalFlags=%d\tlocalParentNil=%t\texportFlags=%d\texportParent=%t\tnodeSymbolExport=%t\tnodeLocal=%t\tlocals=%t\texports=%t\tcount=%d\n",
			uint32(local.Flags()),
			local.Parent() == nil,
			uint32(exported.Flags()),
			exported.Parent() == file.Symbol,
			node.Symbol() == exported,
			node.LocalSymbol() == local,
			file.Locals.Get("f") == local,
			file.Symbol.Exports().Get("f") == exported,
			b.symbolCount,
		)
	}

	{
		b := newOracleBinder()
		classNode := f.NewClassDeclaration(nil, id("C"), nil, nil, nil).AsClassDeclaration()
		classNode.Symbol = b.newSymbol(ast.SymbolFlagsClass, "C")
		b.container = classNode.AsNode()
		staticMethod := f.NewMethodDeclaration(
			mods(ast.KindStaticKeyword),
			nil,
			id("s"),
			nil,
			nil,
			nil,
			nil,
			nil,
			nil,
		)
		instanceProperty := f.NewPropertyDeclaration(nil, id("p"), nil, nil, nil)
		staticSymbol := b.declareSymbolAndAddToSymbolTable(staticMethod, ast.SymbolFlagsMethod, ast.SymbolFlagsMethodExcludes)
		instanceSymbol := b.declareSymbolAndAddToSymbolTable(instanceProperty, ast.SymbolFlagsProperty, ast.SymbolFlagsPropertyExcludes)
		var exportKeys, memberKeys []string
		for key := range classNode.Symbol.Exports().All() {
			exportKeys = append(exportKeys, key)
		}
		for key := range classNode.Symbol.Members().All() {
			memberKeys = append(memberKeys, key)
		}
		fmt.Fprintf(
			w,
			"class-members\texports=%s\tmembers=%s\tstaticParent=%t\tinstanceParent=%t\tstaticSlot=%t\tinstanceSlot=%t\tcount=%d\n",
			strings.Join(exportKeys, ","),
			strings.Join(memberKeys, ","),
			staticSymbol.Parent() == classNode.Symbol,
			instanceSymbol.Parent() == classNode.Symbol,
			staticMethod.Symbol() == staticSymbol,
			instanceProperty.Symbol() == instanceSymbol,
			b.symbolCount,
		)
	}

	{
		b := newOracleBinder()
		moduleNode := f.NewModuleDeclaration(nil, ast.KindModuleKeyword, id("M"), nil, nil)
		moduleSymbol := b.newSymbol(ast.SymbolFlagsValueModule, "M")
		moduleNode.AsModuleDeclaration().Symbol = moduleSymbol
		b.container = moduleNode
		exportSpecifier := f.NewExportSpecifier(false, nil, id("x"))
		importEquals := f.NewImportEqualsDeclaration(nil, false, id("y"), nil)
		exportSpecifier.Parent = moduleNode
		importEquals.Parent = moduleNode
		exported := b.declareModuleMember(exportSpecifier, ast.SymbolFlagsAlias, ast.SymbolFlagsAliasExcludes)
		local := b.declareModuleMember(importEquals, ast.SymbolFlagsAlias, ast.SymbolFlagsAliasExcludes)
		fmt.Fprintf(
			w,
			"module-aliases\texports=%t\tlocals=%t\texportParent=%t\tlocalParentNil=%t\texportDeclLen=%d\tlocalDeclLen=%d\n",
			moduleSymbol.Exports().Get("x") == exported,
			moduleNode.AsModuleDeclaration().Locals.Get("y") == local,
			exported.Parent() == moduleSymbol,
			local.Parent() == nil,
			len(exported.Declarations()),
			len(local.Declarations()),
		)
	}

	{
		b := newOracleBinder()
		file := newFile("class x {} class y {} class z {}")
		b.file = file
		file.ExternalModuleIndicator = file.AsNode()
		file.Flags |= ast.NodeFlagsExportContext
		file.Symbol = b.newSymbol(ast.SymbolFlagsValueModule, "mod")
		b.container = file.AsNode()
		b.blockScopeContainer = file.AsNode()
		externalNode := f.NewClassDeclaration(nil, id("x"), nil, nil, nil)
		externalNode.Parent = file.AsNode()
		b.bindBlockScopedDeclaration(externalNode, ast.SymbolFlagsClass, ast.SymbolFlagsClassExcludes)
		externalExport := externalNode.Symbol()
		externalLocal := externalNode.LocalSymbol()

		b.seenCommonJSModuleIndicator = true
		commonJsNode := f.NewClassDeclaration(nil, id("y"), nil, nil, nil)
		commonJsNode.Parent = file.AsNode()
		b.bindBlockScopedDeclaration(commonJsNode, ast.SymbolFlagsClass, ast.SymbolFlagsClassExcludes)
		commonJsExport := commonJsNode.Symbol()

		blockBinder := newOracleBinder()
		block := f.NewBlock(nil, false)
		blockBinder.blockScopeContainer = block
		blockNode := f.NewClassDeclaration(nil, id("z"), nil, nil, nil)
		blockBinder.bindBlockScopedDeclaration(blockNode, ast.SymbolFlagsClass, ast.SymbolFlagsClassExcludes)
		blockSymbol := blockNode.Symbol()
		fmt.Fprintf(
			w,
			"block-scoped\texternalLocal=%t\texternalExport=%t\tcommonJsExport=%t\tblockLocals=%t\tdistinctBinders=%t\n",
			file.Locals.Get("x") == externalLocal,
			file.Symbol.Exports().Get("x") == externalExport,
			file.Symbol.Exports().Get("y") == commonJsExport,
			ast.GetLocals(block).Get("z") == blockSymbol,
			blockBinder != b,
		)
	}

	{
		b := newOracleBinder()
		block := f.NewBlock(nil, false)
		b.blockScopeContainer = block
		constEnum := f.NewEnumDeclaration(mods(ast.KindConstKeyword), id("C"), nil)
		regularEnum := f.NewEnumDeclaration(nil, id("E"), nil)
		b.bindEnumDeclaration(constEnum)
		b.bindEnumDeclaration(regularEnum)
		constSymbol := constEnum.Symbol()
		regularSymbol := regularEnum.Symbol()
		locals := ast.GetLocals(block)
		fmt.Fprintf(
			w,
			"enum-binding\tconstFlags=%d\tregularFlags=%d\tconstTable=%t\tregularTable=%t\tlen=%d\n",
			uint32(constSymbol.Flags()),
			uint32(regularSymbol.Flags()),
			locals.Get("C") == constSymbol,
			locals.Get("E") == regularSymbol,
			locals.Len(),
		)
	}

	{
		b := newOracleBinder()
		node := f.NewFunctionTypeNode(nil, nil, nil)
		b.bindFunctionOrConstructorType(node)
		typeLiteral := node.Symbol()
		signature := typeLiteral.Members().Get(ast.InternalSymbolNameCall)
		fmt.Fprintf(
			w,
			"function-type-symbol\tcount=%d\ttypeFlags=%d\tmember=%t\tsignatureFlags=%d\tsignatureName=%s\n",
			b.symbolCount,
			uint32(typeLiteral.Flags()),
			signature != nil && signature.Name() == ast.InternalSymbolNameCall,
			uint32(signature.Flags()),
			binderHex(signature.Name()),
		)
	}

	{
		callBinder := newOracleBinder()
		callContainer := f.NewCallSignatureDeclaration(nil, nil, nil)
		callBinder.container = callContainer
		ordinaryParam := f.NewTypeParameterDeclaration(nil, id("T"), nil, nil, nil)
		ordinaryParam.Parent = callContainer
		callBinder.bindTypeParameter(ordinaryParam)
		ordinarySymbol := ordinaryParam.Symbol()

		conditionalBinder := newOracleBinder()
		inferParam := f.NewTypeParameterDeclaration(nil, id("U"), nil, nil, nil)
		inferNode := f.NewInferTypeNode(inferParam)
		inferParam.Parent = inferNode
		conditional := f.NewConditionalTypeNode(nil, inferNode, nil, nil)
		inferNode.Parent = conditional
		conditional.AsConditionalTypeNode().ExtendsType = inferNode
		conditionalBinder.container = conditional
		conditionalBinder.bindTypeParameter(inferParam)
		inferSymbol := inferParam.Symbol()

		anonymousBinder := newOracleBinder()
		anonymousParam := f.NewTypeParameterDeclaration(nil, id("V"), nil, nil, nil)
		anonymousInfer := f.NewInferTypeNode(anonymousParam)
		anonymousParam.Parent = anonymousInfer
		anonymousBinder.bindTypeParameter(anonymousParam)
		anonymousSymbol := anonymousParam.Symbol()
		fmt.Fprintf(
			w,
			"type-parameter\tordinary=%t\tordinaryParentNil=%t\tinfer=%t\tinferParentNil=%t\tanonymousFlags=%d\tanonymousSlot=%t\n",
			ast.GetLocals(callContainer).Get("T") == ordinarySymbol,
			ordinarySymbol.Parent() == nil,
			ast.GetLocals(conditional).Get("U") == inferSymbol,
			inferSymbol.Parent() == nil,
			uint32(anonymousSymbol.Flags()),
			anonymousParam.Symbol() == anonymousSymbol,
		)
	}
}

func boundFlowText(flow *ast.FlowNode) string {
	if flow == nil {
		return "-"
	}
	return fmt.Sprintf("%d", uint32(flow.Flags))
}

func boundLocalsText(table ast.SymbolTable) string {
	if table == nil {
		return "-"
	}
	var parts []string
	for key, symbol := range table.All() {
		parts = append(parts, binderHex(key)+":"+fmt.Sprintf("%d", uint32(symbol.Flags())))
	}
	if len(parts) == 0 {
		return "-"
	}
	return strings.Join(parts, ";")
}

func boundSymbolText(symbol *ast.Symbol) string {
	if symbol == nil {
		return "-"
	}
	return fmt.Sprintf(
		"%d:%s:decl=%d:parent=%t:exports=%s:members=%s",
		uint32(symbol.Flags()),
		binderHex(symbol.Name()),
		len(symbol.Declarations()),
		symbol.Parent() != nil,
		boundLocalsText(symbol.Exports()),
		boundLocalsText(symbol.Members()),
	)
}

func boundDeclarationNameText(name *ast.Node) string {
	if name == nil {
		return "-"
	}
	if name.Kind == ast.KindComputedPropertyName {
		return "computed:" + boundDeclarationNameText(name.Expression())
	}
	if name.Kind == ast.KindElementAccessExpression {
		access := name.AsElementAccessExpression()
		return "element:" + boundDeclarationNameText(access.Expression) + ":" +
			boundDeclarationNameText(access.ArgumentExpression)
	}
	if name.Kind == ast.KindPropertyAccessExpression {
		access := name.AsPropertyAccessExpression()
		return "property:" + boundDeclarationNameText(access.Expression) + ":" +
			boundDeclarationNameText(access.Name())
	}
	return binderHex(name.Text())
}

func boundChainText(file *ast.SourceFile) string {
	var parts []string
	for current := file.AsNode(); current != nil; {
		label := fmt.Sprintf("%d", int(current.Kind))
		if name := current.Name(); name != nil && ast.IsIdentifier(name) {
			label += ":" + name.Text()
		}
		parts = append(parts, label)
		data := current.LocalsContainerData()
		if data == nil {
			break
		}
		current = data.NextContainer
	}
	return strings.Join(parts, ">")
}

func writeBoundFile(w io.Writer, label, text string) {
	writeBoundFileWithOptions(w, label, text, ast.SourceFileParseOptions{})
}

func writeBoundFileWithOptions(w io.Writer, label, text string, opts ast.SourceFileParseOptions) {
	writeBoundFileWithScriptKind(w, label, text, opts, core.ScriptKindTS)
}

func writeBoundTsxFile(w io.Writer, label, text string) {
	writeBoundFileWithScriptKind(w, label, text, ast.SourceFileParseOptions{}, core.ScriptKindTSX)
}

func writeBoundJsFile(w io.Writer, label, text string) {
	writeBoundFileWithScriptKind(w, label, text, ast.SourceFileParseOptions{}, core.ScriptKindJS)
}

func writeBoundFileWithScriptKind(
	w io.Writer,
	label, text string,
	opts ast.SourceFileParseOptions,
	scriptKind core.ScriptKind,
) {
	file := parser.ParseSourceFile(opts, text, scriptKind)
	BindSourceFile(file)
	symbolCountAfterFirstBind := file.SymbolCount
	diagnosticCountAfterFirstBind := len(file.BindDiagnostics())
	BindSourceFile(file)
	repeatedBindStable := file.SymbolCount == symbolCountAfterFirstBind &&
		len(file.BindDiagnostics()) == diagnosticCountAfterFirstBind
	fileNode := file.AsNode()
	fmt.Fprintf(
		w,
		"bound-file\t%s\tflags=%d\tbound=%t\trepeated=%t\tsymbolCount=%d\tlocals=%s\tchain=%s\tsymbol=%s\tglobal=%s\tdiags=%d\n",
		label,
		uint32(fileNode.Flags),
		file.IsBound(),
		repeatedBindStable,
		file.SymbolCount,
		boundLocalsText(fileNode.Locals()),
		boundChainText(file),
		boundSymbolText(file.Symbol),
		boundLocalsText(file.GlobalExports),
		len(file.BindDiagnostics()),
	)

	for statementIndex, statement := range file.Statements.Nodes {
		if statement.Kind == ast.KindVariableStatement && statement.AsVariableStatement().DeclarationList != nil {
			declarationList := statement.AsVariableStatement().DeclarationList.AsVariableDeclarationList()
			if declarationList.Declarations != nil {
				for declarationIndex, declaration := range declarationList.Declarations.Nodes {
					name := declaration.Name()
					if name == nil || !ast.IsIdentifier(name) {
						continue
					}
					initFlow := "-"
					if init := declaration.Initializer(); init != nil && ast.IsIdentifier(init) {
						initFlow = boundFlowText(init.AsIdentifier().FlowNode)
					}
					symbol := declaration.Symbol()
					fmt.Fprintf(
						w,
						"bound-var\t%s\t%d.%d\tname=%s\tsymbol=%s\ttable=%t\tlocal=%s\tstmtFlow=%s\tnameFlow=%s\tinitFlow=%s\n",
						label,
						statementIndex,
						declarationIndex,
						name.Text(),
						boundSymbolText(symbol),
						symbol != nil && fileNode.Locals().Get(name.Text()) == symbol,
						boundSymbolText(declaration.LocalSymbol()),
						boundFlowText(statement.AsVariableStatement().FlowNode),
						boundFlowText(name.AsIdentifier().FlowNode),
						initFlow,
					)
				}
			}
		} else if statement.Kind == ast.KindFunctionDeclaration {
			fn := statement.AsFunctionDeclaration()
			name := fn.Name()
			var paramParts []string
			for _, parameter := range fn.Parameters.Nodes {
				paramName := parameter.Name()
				if paramName != nil && ast.IsIdentifier(paramName) {
					paramParts = append(paramParts, fmt.Sprintf(
						"%s:%s:%s",
						paramName.Text(),
						boundSymbolText(parameter.AsNode().Symbol()),
						boundFlowText(paramName.AsIdentifier().FlowNode),
					))
				}
			}
			bodyData := fn.AsNode().BodyData()
			returnParts := []string{}
			if bodyData != nil && bodyData.Body != nil && bodyData.Body.Kind == ast.KindBlock {
				for _, bodyStatement := range bodyData.Body.AsBlock().Statements.Nodes {
					if bodyStatement.Kind == ast.KindReturnStatement {
						ret := bodyStatement.AsReturnStatement()
						exprFlow := "-"
						if ret.Expression != nil && ast.IsIdentifier(ret.Expression) {
							exprFlow = boundFlowText(ret.Expression.AsIdentifier().FlowNode)
						}
						returnParts = append(returnParts, fmt.Sprintf(
							"flow=%s:expr=%s",
							boundFlowText(ret.FlowNode),
							exprFlow,
						))
					}
				}
			}
			fmt.Fprintf(
				w,
				"bound-func\t%s\t%d\tname=%s\tflags=%d\tnameFlow=%s\tsymbol=%s\tlocal=%s\tlocals=%s\tendFlow=%s\tparams=%s\treturns=%s\n",
				label,
				statementIndex,
				name.Text(),
				uint32(statement.Flags),
				boundFlowText(name.AsIdentifier().FlowNode),
				boundSymbolText(statement.Symbol()),
				boundSymbolText(statement.LocalSymbol()),
				boundLocalsText(fn.AsNode().Locals()),
				boundFlowText(bodyData.EndFlowNode),
				strings.Join(paramParts, ","),
				strings.Join(returnParts, ","),
			)
		}
	}

	declarationIndex := 0
	var visitDeclarations func(*ast.Node)
	visitDeclarations = func(node *ast.Node) {
		if node == nil {
			return
		}
		if node.DeclarationData() != nil {
			nameText := boundDeclarationNameText(ast.GetNameOfDeclaration(node))
			flowText := "-"
			if flowData := node.FlowNodeData(); flowData != nil {
				flowText = boundFlowText(flowData.FlowNode)
			}
			fmt.Fprintf(
				w,
				"bound-decl\t%s\t%d\t%d\t%s\t%s\t%s\t%s\n",
				label,
				declarationIndex,
				int(node.Kind),
				nameText,
				flowText,
				boundSymbolText(node.Symbol()),
				boundSymbolText(node.LocalSymbol()),
			)
			declarationIndex++
		}
		node.ForEachChild(func(child *ast.Node) bool {
			visitDeclarations(child)
			return false
		})
	}
	visitDeclarations(fileNode)
	writeBoundFlowGraphs(w, label, fileNode)

	for _, diagnostic := range file.BindDiagnostics() {
		args := "-"
		if len(diagnostic.MessageArgs()) != 0 {
			args = strings.Join(diagnostic.MessageArgs(), ",")
		}
		fmt.Fprintf(
			w,
			"bound-diag\t%s\t%d\tpos=%d\tend=%d\targs=%s\n",
			label,
			diagnostic.Code(),
			diagnostic.Pos(),
			diagnostic.End(),
			args,
		)
	}
}

func writeBoundFlowGraphs(w io.Writer, label string, fileNode *ast.Node) {
	ids := map[*ast.FlowNode]int{}
	var roots []*ast.FlowNode
	var addRoot func(*ast.FlowNode)
	addRoot = func(flow *ast.FlowNode) {
		if flow == nil {
			return
		}
		if _, ok := ids[flow]; ok {
			return
		}
		ids[flow] = len(roots)
		roots = append(roots, flow)
	}
	var visitRoots func(*ast.Node)
	visitRoots = func(node *ast.Node) {
		if node == nil {
			return
		}
		if data := node.FlowNodeData(); data != nil {
			addRoot(data.FlowNode)
		}
		if body := node.BodyData(); body != nil {
			addRoot(body.EndFlowNode)
		}
		if clause := node.CaseOrDefaultClauseData(); clause != nil {
			addRoot(clause.FallthroughFlowNode)
		}
		switch node.Kind {
		case ast.KindConstructor:
			addRoot(node.AsConstructorDeclaration().ReturnFlowNode)
		case ast.KindFunctionDeclaration:
			addRoot(node.AsFunctionDeclaration().ReturnFlowNode)
		case ast.KindFunctionExpression:
			addRoot(node.AsFunctionExpression().ReturnFlowNode)
		case ast.KindClassStaticBlockDeclaration:
			addRoot(node.AsClassStaticBlockDeclaration().ReturnFlowNode)
		}
		node.ForEachChild(func(child *ast.Node) bool {
			visitRoots(child)
			return false
		})
	}
	visitRoots(fileNode)
	for index := 0; index < len(roots); index++ {
		flow := roots[index]
		addRoot(flow.Antecedent)
		for list := flow.Antecedents; list != nil; list = list.Next {
			addRoot(list.Flow)
		}
	}
	for id, flow := range roots {
		nodeKind := -1
		if flow.Node != nil {
			nodeKind = int(flow.Node.Kind)
		}
		antecedentID := -1
		if flow.Antecedent != nil {
			antecedentID = ids[flow.Antecedent]
		}
		var listParts []string
		for list := flow.Antecedents; list != nil; list = list.Next {
			if list.Flow == nil {
				listParts = append(listParts, "nil")
			} else {
				listParts = append(listParts, fmt.Sprintf("%d", ids[list.Flow]))
			}
		}
		listText := "-"
		if len(listParts) != 0 {
			listText = strings.Join(listParts, ",")
		}
		fmt.Fprintf(
			w,
			"bound-flow\t%s\t%d\tflags=%d\tnode=%d\tante=%d\tlist=%s\n",
			label,
			id,
			uint32(flow.Flags),
			nodeKind,
			antecedentID,
			listText,
		)
	}
}

func writeBoundFiles(w io.Writer) {
	writeBoundFile(
		w,
		"global-scopes",
		"var x = 1;\nlet y = x;\nfunction f() {}\nfunction f(a) { return a; }",
	)
	writeBoundFile(
		w,
		"external-exports",
		"export var x = 1;\nexport function f() {}",
	)
	writeBoundFile(w, "duplicate-var-let", "var x = 1;\nlet x = 2;")
	writeBoundFile(w, "duplicate-let-let", "let a = 1;\nlet a = 2;")
	writeBoundFile(w, "function-first-conflict", "let f = 1;\nfunction f() {}")
	writeBoundFile(
		w,
		"type-interface",
		"type T = any;\ninterface I {}\ninterface I {}\ntype T = string;",
	)
	writeBoundFile(
		w,
		"external-type-interface",
		"export type T = any;\nexport interface I {}",
	)
	writeBoundFile(
		w,
		"import-export-aliases",
		"import d, { a as b, c } from \"m\";\n"+
			"import * as ns from \"n\";\n"+
			"import eq = require(\"q\");\n"+
			"export import ex = require(\"r\");\n"+
			"export { b as e, c };\n"+
			"export * from \"star\";\n"+
			"export * as all from \"ns\";\n"+
			"export default d;\n"+
			"export = d;",
	)
	writeBoundFileWithOptions(
		w,
		"namespace-export",
		"export {};\nexport as namespace Foo;",
		ast.SourceFileParseOptions{FileName: tspath.ToRootedFilePath("/input.d.ts", "/")},
	)
	writeBoundFile(
		w,
		"if-else-flow",
		"function choose(flag) {\n"+
			"  var r = 0;\n"+
			"  if (flag) {\n"+
			"    r = 1;\n"+
			"  } else {\n"+
			"    r = 2;\n"+
			"  }\n"+
			"  return r;\n"+
			"}",
	)
	writeBoundFile(
		w,
		"loops-flow",
		"function control(limit) {\n"+
			"  var total = 0;\n"+
			"  if (limit > 0) {\n"+
			"    for (let i = 0; i < limit; i++) {\n"+
			"      total = total + i;\n"+
			"      if (i === 1) {\n"+
			"        continue;\n"+
			"      }\n"+
			"      if (total > 3) {\n"+
			"        break;\n"+
			"      }\n"+
			"    }\n"+
			"  } else {\n"+
			"    while (total < 2) {\n"+
			"      total++;\n"+
			"    }\n"+
			"  }\n"+
			"  do {\n"+
			"    total--;\n"+
			"  } while (total > 0);\n"+
			"  return total;\n"+
			"}",
	)
	writeBoundFile(
		w,
		"for-of-flow",
		"function iterate(items) {\n"+
			"  for (const item of items) {\n"+
			"    continue;\n"+
			"  }\n"+
			"  return items;\n"+
			"}",
	)
	writeBoundFile(
		w,
		"logical-labeled-flow",
		"function expressions(flag, other) {\n"+
			"  var value = flag ? 1 : 2;\n"+
			"  if (flag && other) {\n"+
			"    value = 3;\n"+
			"  }\n"+
			"  outer: while (value > 0) {\n"+
			"    value--;\n"+
			"    if (value === 1) {\n"+
			"      continue outer;\n"+
			"    }\n"+
			"    if (value === 2) {\n"+
			"      break outer;\n"+
			"    }\n"+
			"  }\n"+
			"  return value;\n"+
			"}",
	)
	writeBoundFile(
		w,
		"class-members-flow",
		"class Box {\n"+
			"  value = 0;\n"+
			"  #secret = 1;\n"+
			"  static count = 0;\n"+
			"  static #shared = 2;\n"+
			"  optional?;\n"+
			"  accessor auto = 3;\n"+
			"  constructor(public name: any) {\n"+
			"    this.value = 1;\n"+
			"  }\n"+
			"  get current() {\n"+
			"    return this.value;\n"+
			"  }\n"+
			"  set current(next) {\n"+
			"    this.value = next;\n"+
			"  }\n"+
			"  method(arg) {\n"+
			"    return arg;\n"+
			"  }\n"+
			"  #privateMethod() {\n"+
			"    return this.#secret;\n"+
			"  }\n"+
			"  static create() {\n"+
			"    return new Box();\n"+
			"  }\n"+
			"  static {\n"+
			"    var initialized = 1;\n"+
			"    initialized = initialized + 1;\n"+
			"    Box.count++;\n"+
			"    this.count++;\n"+
			"  }\n"+
			"}",
	)
	writeBoundFile(
		w,
		"class-expressions-flow",
		"const Anonymous = class {\n"+
			"  value = 1;\n"+
			"  method(arg) {\n"+
			"    return arg;\n"+
			"  }\n"+
			"};\n"+
			"const Named = class Inner {\n"+
			"  #secret = 2;\n"+
			"  constructor(public name: any) {}\n"+
			"  get current() {\n"+
			"    return this.#secret;\n"+
			"  }\n"+
			"  static #shared = 3;\n"+
			"  static create() {\n"+
			"    return new Inner();\n"+
			"  }\n"+
			"};",
	)
	writeBoundFile(
		w,
		"class-local-scope-flow",
		"function make() {\n"+
			"  class Local {\n"+
			"    value = 1;\n"+
			"    method(arg) {\n"+
			"      return arg;\n"+
			"    }\n"+
			"  }\n"+
			"  var instance = new Local();\n"+
			"  return instance;\n"+
			"}",
	)
	writeBoundFile(
		w,
		"class-conflicts",
		"class Conflict {\n"+
			"  static prototype = 1;\n"+
			"  #same = 1;\n"+
			"  #same = 2;\n"+
			"  get value() {\n"+
			"    return 1;\n"+
			"  }\n"+
			"  get value() {\n"+
			"    return 2;\n"+
			"  }\n"+
			"}",
	)
	writeBoundFile(
		w,
		"object-members-flow",
		"var shorthand = 0;\n"+
			"var key = 1;\n"+
			"const model = {\n"+
			"  count: 1,\n"+
			"  shorthand,\n"+
			"  [key]: 2,\n"+
			"  handler: function (value) {\n"+
			"    return value;\n"+
			"  },\n"+
			"  method(arg) {\n"+
			"    var local = arg;\n"+
			"    return local;\n"+
			"  },\n"+
			"  [key]() {\n"+
			"    return this.count;\n"+
			"  },\n"+
			"  get current() {\n"+
			"    return this.count;\n"+
			"  },\n"+
			"  set current(next) {\n"+
			"    this.count = next;\n"+
			"  }\n"+
			"};",
	)
	writeBoundFile(
		w,
		"function-expressions-flow",
		"const anonymous = function (value) {\n"+
			"  var local = value;\n"+
			"  return local;\n"+
			"};\n"+
			"const named = function inner(value) {\n"+
			"  return value;\n"+
			"};\n"+
			"const arrowBlock = (value) => {\n"+
			"  var local = value;\n"+
			"  return local;\n"+
			"};\n"+
			"const arrowExpr = value => value;",
	)
	writeBoundFile(
		w,
		"enum-members",
		"enum Color {\n"+
			"  Red,\n"+
			"  Green = 2,\n"+
			"  Blue = Green\n"+
			"}",
	)
	writeBoundFile(
		w,
		"type-members-and-types",
		"interface Shape {\n"+
			"  value: any;\n"+
			"  optional?: any;\n"+
			"  method?(): any;\n"+
			"  (arg: any): any;\n"+
			"  new (arg: any): any;\n"+
			"  [key: string]: any;\n"+
			"}\n"+
			"type Literal = {\n"+
			"  item: any;\n"+
			"  run(): any;\n"+
			"};\n"+
			"type Callable = (arg: any) => any;\n"+
			"type Constructable = new (arg: any) => any;\n"+
			"type Mapped = {\n"+
			"  [K in any]: any;\n"+
			"};",
	)
	writeBoundFile(
		w,
		"namespace-declarations",
		"namespace Types {\n"+
			"  interface Shape {\n"+
			"    value: any;\n"+
			"  }\n"+
			"  type Alias = any;\n"+
			"}\n"+
			"namespace Values {\n"+
			"  export var count = 1;\n"+
			"  export function compute(arg) {\n"+
			"    return arg;\n"+
			"  }\n"+
			"  var hidden = 2;\n"+
			"  namespace Inner {\n"+
			"    var nested = count;\n"+
			"  }\n"+
			"}",
	)
	writeBoundFile(
		w,
		"destructuring-assignment-flow",
		"function assign(source) {\n"+
			"  var a = 0;\n"+
			"  var b = 0;\n"+
			"  var result = { a, b } = source;\n"+
			"  [a, b] = source;\n"+
			"  return result;\n"+
			"}",
	)
	writeBoundFile(
		w,
		"optional-chain-flow",
		"function optionalChains(a, b, c) {\n"+
			"  var first = a?.b;\n"+
			"  var nested = a?.b.c;\n"+
			"  var element = a?.[b];\n"+
			"  var called = a?.b?.(c);\n"+
			"  var chainedCall = a?.b().c;\n"+
			"  var assigned = a?.[b = c];\n"+
			"  var optionalCall = a?.(b = c);\n"+
			"  var grouped = (a?.b).c;\n"+
			"  var fallback = a?.b ?? c;\n"+
			"  var conditional = a?.b ? c : b;\n"+
			"  if (a?.b) {\n"+
			"    first = c;\n"+
			"  }\n"+
			"  a?.b?.(c);\n"+
			"  return a?.b!;\n"+
			"}",
	)
	writeBoundFile(
		w,
		"logical-assignment-flow",
		"function logicalAssignments(a, b, c, target) {\n"+
			"  var value = a ?? b;\n"+
			"  value ||= c;\n"+
			"  value &&= a;\n"+
			"  value ??= b;\n"+
			"  target.value ??= c;\n"+
			"  if (a ?? b) {\n"+
			"    value = c;\n"+
			"  }\n"+
			"  var mixed = a && b || c;\n"+
			"  return value ?? mixed;\n"+
			"}",
	)
	writeBoundFile(
		w,
		"iife-flow",
		"function invoke(source) {\n"+
			"  var first = (function (value) {\n"+
			"    var local = value;\n"+
			"    return local;\n"+
			"  })(source = 1);\n"+
			"  var second = ((value) => value ? 1 : 2)(source);\n"+
			"  var third = (value => value + source)(source = 2);\n"+
			"  (function () {\n"+
			"    var inner = 1;\n"+
			"    return inner;\n"+
			"  })();\n"+
			"  return first + second;\n"+
			"}",
	)
	writeBoundTsxFile(
		w,
		"jsx-attributes-and-tree",
		"const value = 1;\n"+
			"const props = { title: value };\n"+
			"const more = props;\n"+
			"const view = <Panel title=\"Hi\" data-id={value} xml:lang=\"en\" {...props} {...more} flag><Child item={value} />{value}<></></Panel>;\n"+
			"const widget = <Widget />;\n"+
			"const member = <Ns.Panel enabled />;\n"+
			"const namespacedTag = <svg:path fill=\"none\" />;\n"+
			"const thisTag = <this.Panel enabled />;\n"+
			"const fragment = <><Child /></>;",
	)
	writeBoundTsxFile(
		w,
		"jsx-duplicate-attributes",
		"const duplicate = <Panel title=\"a\" title=\"b\" xml:lang=\"en\" xml:lang=\"fr\" flag flag />;",
	)
	writeBoundFile(
		w,
		"ts-expando-assignments",
		"function declared() {}\n"+
			"declared.manual = 1;\n"+
			"declared[\"named\"] = 2;\n"+
			"const key = \"dynamic\";\n"+
			"declared[key] = 3;\n"+
			"const arrow = () => 4;\n"+
			"arrow.marker = 5;\n"+
			"const object = {};\n"+
			"object.ignored = 6;\n"+
			"let mutable = function () {};\n"+
			"mutable.ignored = 7;",
	)
	writeBoundJsFile(
		w,
		"javascript-commonjs-expando",
		"exports.answer = 1;\n"+
			"module.exports = exports.answer;\n"+
			"function attach() {}\n"+
			"attach.meta = 2;\n"+
			"const helper = () => 3;\n"+
			"helper.extra = 4;\n"+
			"const obj = {};\n"+
			"obj.later = 5;\n"+
			"class Box {\n"+
			"  constructor() {\n"+
			"    this.value = 1;\n"+
			"  }\n"+
			"}\n"+
			"const requested = require(\"pkg\");",
	)
}
