// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/binder/binder.go and tsc/internal/parser/parser.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: deterministic Go oracle transcript for switch, case,
// default, fallthrough, nested-break, and binding-diagnostic differential checks.
// This file is compiled only inside a temporary copy of the pinned upstream binder package.

package binder

import (
	"encoding/hex"
	"fmt"
	"io"
	"strings"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/parser"
)

type bindSwitchFixture struct {
	label string
	text  string
}

func bindSwitchFixtures() []bindSwitchFixture {
	return []bindSwitchFixture{
		{
			"switch-basic-no-default",
			"function basicNoDefault(x) {\n" +
				"  switch (x) {\n" +
				"    case 1:\n" +
				"      x = 1;\n" +
				"      break;\n" +
				"    case 2:\n" +
				"      x = 2;\n" +
				"  }\n" +
				"  return x;\n" +
				"}",
		},
		{
			"switch-fallthrough-default",
			"function fallthroughDefault(x) {\n" +
				"  switch (x) {\n" +
				"    case 1:\n" +
				"      x = 1;\n" +
				"    case 2:\n" +
				"      x = 2;\n" +
				"    default:\n" +
				"      x = 3;\n" +
				"  }\n" +
				"  return x;\n" +
				"}",
		},
		{
			"switch-empty-clauses",
			"function emptyClauses(x) {\n" +
				"  switch (x) {\n" +
				"    case 1:\n" +
				"    case 2:\n" +
				"      x = 2;\n" +
				"      break;\n" +
				"    case 3:\n" +
				"    default:\n" +
				"    case 4:\n" +
				"      x = 4;\n" +
				"  }\n" +
				"}",
		},
		{
			"switch-non-narrowing",
			"function nonNarrowing(x) {\n" +
				"  switch (\"value\") {\n" +
				"    case \"a\":\n" +
				"      x = 1;\n" +
				"      break;\n" +
				"    case \"b\":\n" +
				"      x = 2;\n" +
				"  }\n" +
				"  return x;\n" +
				"}",
		},
		{
			"switch-default-first",
			"function defaultFirst(x) {\n" +
				"  switch (x) {\n" +
				"    default:\n" +
				"      x = 1;\n" +
				"    case 2:\n" +
				"      x = 2;\n" +
				"      break;\n" +
				"    case 3:\n" +
				"  }\n" +
				"  return x;\n" +
				"}",
		},
		{
			"switch-true-literal",
			"function trueSwitch(flag) {\n" +
				"  switch (true) {\n" +
				"    case true:\n" +
				"      flag = 1;\n" +
				"      break;\n" +
				"    default:\n" +
				"      flag = 2;\n" +
				"  }\n" +
				"}",
		},
		{
			"switch-empty",
			"function emptySwitch(x) {\n" +
				"  switch (x) {}\n" +
				"  return x;\n" +
				"}",
		},
		{
			"switch-case-expression",
			"function caseExpressionFlow(x, y) {\n" +
				"  switch (x) {\n" +
				"    case y = 1:\n" +
				"      x = y;\n" +
				"      break;\n" +
				"    default:\n" +
				"      y = 2;\n" +
				"  }\n" +
				"  return y;\n" +
				"}",
		},
		{
			"switch-nested-labeled",
			"function nestedFlow(a, b) {\n" +
				"  outer: while (a) {\n" +
				"    switch (a) {\n" +
				"      case 0:\n" +
				"        continue outer;\n" +
				"      case 1:\n" +
				"        break outer;\n" +
				"      default:\n" +
				"        switch (b) {\n" +
				"          case true:\n" +
				"            return b;\n" +
				"          default:\n" +
				"            break;\n" +
				"        }\n" +
				"        break;\n" +
				"    }\n" +
				"    a = b;\n" +
				"  }\n" +
				"  return a;\n" +
				"}",
		},
		{
			"switch-duplicate-declarations",
			"function duplicateCases(x) {\n" +
				"  switch (x) {\n" +
				"    case 1:\n" +
				"      let y = 1;\n" +
				"      y = 2;\n" +
				"      break;\n" +
				"    default:\n" +
				"      let y = 3;\n" +
				"      y = 4;\n" +
				"      break;\n" +
				"  }\n" +
				"}",
		},
	}
}

func RunBindSwitchOracle(w io.Writer) {
	for _, fixture := range bindSwitchFixtures() {
		writeBindSwitchFixture(w, fixture.label, fixture.text)
	}
}

func writeBindSwitchFixture(w io.Writer, label, text string) {
	file := parser.ParseSourceFile(ast.SourceFileParseOptions{}, text, core.ScriptKindTS)
	BindSourceFile(file)
	boundAfterFirst := file.IsBound()
	symbolCountAfterFirst := file.SymbolCount
	bindDiagnosticCountAfterFirst := len(file.BindDiagnostics())
	BindSourceFile(file)
	repeatedStable := file.IsBound() && boundAfterFirst &&
		file.SymbolCount == symbolCountAfterFirst &&
		len(file.BindDiagnostics()) == bindDiagnosticCountAfterFirst
	fmt.Fprintf(
		w,
		"bound-file\t%s\tbound=%t\trepeated=%t\tsymbols=%d\tparseDiagnostics=%d\tbindDiagnostics=%d\n",
		label,
		file.IsBound(),
		repeatedStable,
		file.SymbolCount,
		len(file.Diagnostics()),
		len(file.BindDiagnostics()),
	)
	writeBindSwitchDiagnostics(w, "parse-diagnostic", label, file.Diagnostics())
	writeBindSwitchDiagnostics(w, "bind-diagnostic", label, file.BindDiagnostics())

	var switches []*ast.Node
	var collectSwitches func(*ast.Node)
	collectSwitches = func(node *ast.Node) {
		if node == nil {
			return
		}
		if node.Kind == ast.KindSwitchStatement {
			switches = append(switches, node)
		}
		node.ForEachChild(func(child *ast.Node) bool {
			collectSwitches(child)
			return false
		})
	}
	collectSwitches(file.AsNode())

	switchIDs := make(map[*ast.Node]int, len(switches))
	for index, node := range switches {
		switchIDs[node] = index
	}

	flowIDs := map[*ast.FlowNode]int{}
	var flows []*ast.FlowNode
	var addFlow func(*ast.FlowNode)
	addFlow = func(flow *ast.FlowNode) {
		if flow == nil {
			return
		}
		if _, exists := flowIDs[flow]; exists {
			return
		}
		flowIDs[flow] = len(flows)
		flows = append(flows, flow)
	}

	var collectRoots func(*ast.Node)
	collectRoots = func(node *ast.Node) {
		if node == nil {
			return
		}
		if data := node.FlowNodeData(); data != nil {
			addFlow(data.FlowNode)
		}
		if data := node.BodyData(); data != nil {
			addFlow(data.EndFlowNode)
		}
		if data := node.CaseOrDefaultClauseData(); data != nil {
			addFlow(data.FallthroughFlowNode)
		}
		switch node.Kind {
		case ast.KindConstructor:
			addFlow(node.AsConstructorDeclaration().ReturnFlowNode)
		case ast.KindFunctionDeclaration:
			addFlow(node.AsFunctionDeclaration().ReturnFlowNode)
		case ast.KindFunctionExpression:
			addFlow(node.AsFunctionExpression().ReturnFlowNode)
		case ast.KindClassStaticBlockDeclaration:
			addFlow(node.AsClassStaticBlockDeclaration().ReturnFlowNode)
		}
		node.ForEachChild(func(child *ast.Node) bool {
			collectRoots(child)
			return false
		})
	}
	collectRoots(file.AsNode())
	for index := 0; index < len(flows); index++ {
		flow := flows[index]
		addFlow(flow.Antecedent)
		for list := flow.Antecedents; list != nil; list = list.Next {
			addFlow(list.Flow)
		}
	}

	flowID := func(flow *ast.FlowNode) string {
		if flow == nil {
			return "-"
		}
		id, exists := flowIDs[flow]
		if !exists {
			return "-"
		}
		return fmt.Sprintf("%d", id)
	}

	for switchIndex, switchNode := range switches {
		statement := switchNode.AsSwitchStatement()
		caseBlock := statement.CaseBlock.AsCaseBlock()
		clauseCount := 0
		if caseBlock.Clauses != nil {
			clauseCount = len(caseBlock.Clauses.Nodes)
		}
		fmt.Fprintf(
			w,
			"switch\t%s\t%d\tflow=%s\texpressionKind=%d\tclauses=%d\n",
			label,
			switchIndex,
			flowID(statement.FlowNode),
			int(statement.Expression.Kind),
			clauseCount,
		)
		fmt.Fprintf(
			w,
			"case-locals\t%s\t%d\tlocals=%s\n",
			label,
			switchIndex,
			bindSwitchLocalsText(caseBlock.Locals),
		)
		if caseBlock.Clauses == nil {
			continue
		}
		for clauseIndex, clause := range caseBlock.Clauses.Nodes {
			data := clause.CaseOrDefaultClauseData()
			statements := bindSwitchClauseStatements(clause)
			expressionFlow := "-"
			if clause.Kind == ast.KindCaseClause {
				expression := clause.AsCaseClause().Expression
				if data := expression.FlowNodeData(); data != nil {
					expressionFlow = flowID(data.FlowNode)
				}
			}
			fallthroughID := "-"
			if data != nil {
				fallthroughID = flowID(data.FallthroughFlowNode)
			}
			fmt.Fprintf(
				w,
				"clause\t%s\t%d\t%d\tkind=%d\tstatements=%d\texprFlow=%s\tstmtFlows=%s\tfallthrough=%s\n",
				label,
				switchIndex,
				clauseIndex,
				int(clause.Kind),
				len(statements),
				expressionFlow,
				bindSwitchStatementFlows(statements, flowID),
				fallthroughID,
			)
		}
	}

	for flowIndex, flow := range flows {
		nodeKind := -1
		if flow.Node != nil {
			nodeKind = int(flow.Node.Kind)
		}
		antecedent := "-1"
		if flow.Antecedent != nil {
			if id, exists := flowIDs[flow.Antecedent]; exists {
				antecedent = fmt.Sprintf("%d", id)
			}
		}
		var listParts []string
		for list := flow.Antecedents; list != nil; list = list.Next {
			if list.Flow == nil {
				listParts = append(listParts, "nil")
			} else if id, exists := flowIDs[list.Flow]; exists {
				listParts = append(listParts, fmt.Sprintf("%d", id))
			} else {
				listParts = append(listParts, "?")
			}
		}
		listText := "-"
		if len(listParts) != 0 {
			listText = strings.Join(listParts, ",")
		}
		switchData := "-"
		if flow.Node != nil && flow.Flags&ast.FlowFlagsSwitchClause != 0 {
			data := flow.Node.AsFlowSwitchClauseData()
			targetSwitch := -1
			if id, exists := switchIDs[data.SwitchStatement]; exists {
				targetSwitch = id
			}
			switchData = fmt.Sprintf("switch=%d:%d:%d", targetSwitch, data.ClauseStart, data.ClauseEnd)
		}
		fmt.Fprintf(
			w,
			"flow\t%s\t%d\tflags=%d\tnode=%d\tante=%s\tlist=%s\tswitchData=%s\n",
			label,
			flowIndex,
			uint32(flow.Flags),
			nodeKind,
			antecedent,
			listText,
			switchData,
		)
	}
}

func bindSwitchClauseStatements(clause *ast.Node) []*ast.Node {
	data := clause.CaseOrDefaultClauseData()
	if data == nil || data.Statements == nil {
		return nil
	}
	return data.Statements.Nodes
}

func bindSwitchStatementFlows(statements []*ast.Node, flowID func(*ast.FlowNode) string) string {
	if len(statements) == 0 {
		return "-"
	}
	parts := make([]string, 0, len(statements))
	for _, statement := range statements {
		if data := statement.FlowNodeData(); data != nil {
			parts = append(parts, flowID(data.FlowNode))
		} else {
			parts = append(parts, "-")
		}
	}
	return strings.Join(parts, ",")
}

func bindSwitchLocalsText(table ast.SymbolTable) string {
	if table == nil {
		return "-"
	}
	var parts []string
	for key, symbol := range table.All() {
		if symbol == nil {
			continue
		}
		parts = append(parts, fmt.Sprintf(
			"%s:%d:%d",
			hex.EncodeToString([]byte(key)),
			uint32(symbol.Flags()),
			len(symbol.Declarations()),
		))
	}
	if len(parts) == 0 {
		return "-"
	}
	return strings.Join(parts, ";")
}

func writeBindSwitchDiagnostics(w io.Writer, kind, label string, diagnostics []*ast.Diagnostic) {
	for index, diagnostic := range diagnostics {
		arguments := "-"
		if args := diagnostic.MessageArgs(); len(args) != 0 {
			arguments = strings.Join(args, ",")
		}
		fmt.Fprintf(
			w,
			"%s\t%s\t%d\tcode=%d\tcategory=%d\tpos=%d\tend=%d\targs=%s\n",
			kind,
			label,
			index,
			diagnostic.Code(),
			int(diagnostic.Category()),
			diagnostic.Pos(),
			diagnostic.End(),
			arguments,
		)
	}
}
