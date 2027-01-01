// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/binder/binder.go (bindTryStatement) and internal/ast/flow.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: Go oracle harness copied beside the read-only upstream
// binder package to invoke bindTryStatement and serialize the resulting flow graph.

package binder

import (
	"fmt"
	"strconv"
	"strings"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/parser"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
)

// TryScenario describes one isolated invocation of the upstream try binding path.
type TryScenario struct {
	Name    string `json:"name"`
	Source  string `json:"source"`
	Context string `json:"context"`
}

// RunTryScenario parses scenario.Source with the pinned upstream parser, invokes the
// real upstream Binder.bindTryStatement, and returns a deterministic transcript of
// binder state, AST flow slots, flow nodes, and ReduceLabel payloads.
func RunTryScenario(scenario TryScenario) (string, error) {
	fileName := tspath.RootedFilePath(tspath.RootedPathFromNormalized("/fixture.ts"))
	pathKey := tspath.CaseSensitive.PathKey(tspath.RootedPath(fileName))
	parseOptions := ast.SourceFileParseOptions{FileName: fileName, PathKey: pathKey}
	sourceFile := parser.ParseSourceFile(parseOptions, scenario.Source, core.ScriptKindTS)
	statements := sourceFile.Statements.Nodes
	if len(statements) != 1 || statements[0].Kind != ast.KindTryStatement {
		return "", fmt.Errorf("expected one try statement")
	}
	statement := statements[0]

	b := &Binder{}
	b.bindFunc = b.bind
	b.file = sourceFile
	b.unreachableFlow = b.newFlowNode(ast.FlowFlagsUnreachable)
	startFlow := b.newFlowNode(ast.FlowFlagsStart)
	b.currentFlow = startFlow
	b.container = sourceFile.AsNode()
	b.blockScopeContainer = sourceFile.AsNode()

	switch scenario.Context {
	case "top":
	case "return":
		b.currentReturnTarget = b.createBranchLabel()
	case "outer":
		b.currentExceptionTarget = b.createBranchLabel()
	case "outer-return":
		b.currentReturnTarget = b.createBranchLabel()
		b.currentExceptionTarget = b.createBranchLabel()
	case "loop-label":
		b.currentBreakTarget = b.createBranchLabel()
		b.currentContinueTarget = b.createLoopLabel()
		outerBreak := b.createBranchLabel()
		outerContinue := b.createLoopLabel()
		b.activeLabelList = &ActiveLabel{
			name:           "outer",
			breakTarget:    outerBreak,
			continueTarget: outerContinue,
		}
	default:
		return "", fmt.Errorf("unknown context %q", scenario.Context)
	}

	if flowData := statement.FlowNodeData(); flowData != nil {
		flowData.FlowNode = b.currentFlow
	}
	b.bindTryStatement(statement)
	return serializeTryScenario(scenario.Name, b, startFlow, statement), nil
}

func serializeTryScenario(name string, b *Binder, startFlow *ast.FlowNode, statement *ast.Node) string {
	nodes := collectNodes(statement)
	roots := []*ast.FlowNode{
		b.unreachableFlow,
		startFlow,
		b.currentFlow,
		b.currentReturnTarget,
		b.currentExceptionTarget,
		b.currentBreakTarget,
		b.currentContinueTarget,
	}
	for label := b.activeLabelList; label != nil; label = label.next {
		roots = append(roots, label.breakTarget, label.continueTarget)
	}
	for _, node := range nodes {
		if flowData := node.FlowNodeData(); flowData != nil {
			roots = append(roots, flowData.FlowNode)
		}
	}

	ids := make(map[*ast.FlowNode]int)
	flows := make([]*ast.FlowNode, 0)
	var visit func(*ast.FlowNode)
	visit = func(flow *ast.FlowNode) {
		if flow == nil {
			return
		}
		if _, exists := ids[flow]; exists {
			return
		}
		ids[flow] = len(flows)
		flows = append(flows, flow)
		visit(flow.Antecedent)
		for list := flow.Antecedents; list != nil; list = list.Next {
			visit(list.Flow)
		}
		if flow.Flags&ast.FlowFlagsReduceLabel != 0 && flow.Node != nil {
			data := flow.Node.AsFlowReduceLabelData()
			visit(data.Target)
			for list := data.Antecedents; list != nil; list = list.Next {
				visit(list.Flow)
			}
		}
	}
	for _, root := range roots {
		visit(root)
	}

	flowRef := func(flow *ast.FlowNode) string {
		if flow == nil {
			return "-"
		}
		id, exists := ids[flow]
		if !exists {
			panic("flow node missing from closure")
		}
		return "#" + strconv.Itoa(id)
	}
	flowList := func(list *ast.FlowList) string {
		var refs []string
		for ; list != nil; list = list.Next {
			refs = append(refs, flowRef(list.Flow))
		}
		if len(refs) == 0 {
			return "-"
		}
		return strings.Join(refs, ",")
	}
	rootRef := func(flow *ast.FlowNode) string {
		if flow == nil {
			return "-"
		}
		return flowRef(flow)
	}
	boolText := strconv.FormatBool

	var output strings.Builder
	writeLine := func(parts ...string) {
		output.WriteString(strings.Join(parts, "\t"))
		output.WriteByte('\n')
	}
	writeLine("scenario", name)
	writeLine(
		"state",
		"symbols="+strconv.Itoa(b.symbolCount),
		"hasFlowEffects="+boolText(b.hasFlowEffects),
		"hasExplicitReturn="+boolText(b.hasExplicitReturn),
	)
	writeLine(
		"roots",
		rootRef(b.unreachableFlow),
		rootRef(startFlow),
		rootRef(b.currentFlow),
		rootRef(b.currentReturnTarget),
		rootRef(b.currentExceptionTarget),
		rootRef(b.currentBreakTarget),
		rootRef(b.currentContinueTarget),
	)
	activeIndex := 0
	for label := b.activeLabelList; label != nil; label = label.next {
		writeLine(
			"active",
			strconv.Itoa(activeIndex),
			"name="+label.name,
			"referenced="+boolText(label.referenced),
			"break="+flowRef(label.breakTarget),
			"continue="+flowRef(label.continueTarget),
		)
		activeIndex++
	}
	for index, node := range nodes {
		flow := "-"
		if flowData := node.FlowNodeData(); flowData != nil && flowData.FlowNode != nil {
			flow = flowRef(flowData.FlowNode)
		}
		writeLine(
			"node",
			strconv.Itoa(index),
			"kind="+strconv.Itoa(int(node.Kind)),
			"flags="+strconv.FormatUint(uint64(uint32(node.Flags)), 10),
			"pos="+strconv.Itoa(node.Pos()),
			"end="+strconv.Itoa(node.End()),
			"flow="+flow,
		)
	}
	for index, flow := range flows {
		nodeKind := -1
		if flow.Node != nil {
			nodeKind = int(flow.Node.Kind)
		}
		writeLine(
			"flow",
			strconv.Itoa(index),
			"flags="+strconv.FormatUint(uint64(uint32(flow.Flags)), 10),
			"nodeKind="+strconv.Itoa(nodeKind),
			"antecedent="+flowRef(flow.Antecedent),
			"antecedents="+flowList(flow.Antecedents),
		)
		if flow.Flags&ast.FlowFlagsReduceLabel != 0 && flow.Node != nil {
			data := flow.Node.AsFlowReduceLabelData()
			writeLine(
				"reduce",
				strconv.Itoa(index),
				"flags="+strconv.FormatUint(uint64(uint32(data.Flags)), 10),
				"pos="+strconv.Itoa(data.Pos()),
				"end="+strconv.Itoa(data.End()),
				"target="+flowRef(data.Target),
				"antecedents="+flowList(data.Antecedents),
			)
		}
	}
	return output.String()
}

func collectNodes(root *ast.Node) []*ast.Node {
	var nodes []*ast.Node
	var visit func(*ast.Node)
	visit = func(node *ast.Node) {
		if node == nil {
			return
		}
		nodes = append(nodes, node)
		node.ForEachChild(func(child *ast.Node) bool {
			visit(child)
			return false
		})
	}
	visit(root)
	return nodes
}
