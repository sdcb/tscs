// Apache-2.0 modifications: referential-integrity validation for the Binder
// snapshot graph so missing or dangling identities cannot compare as equal.
// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/binder/binder.go and tsc/internal/ast/symbol.go.
package main

import (
	"fmt"
	"slices"
)

func validateSnapshot(response *probeResponse) error {
	nodeCount := len(response.Nodes)
	if nodeCount == 0 {
		return fmt.Errorf("snapshot has no source file node")
	}
	for index := range response.Nodes {
		node := response.Nodes[index]
		if node.Ordinal != index {
			return fmt.Errorf("node ordinal mismatch at %d: got %d", index, node.Ordinal)
		}
		if err := checkOptionalSymbol("node symbol", node.Symbol, len(response.Symbols)); err != nil {
			return fmt.Errorf("/nodes/%d: %w", index, err)
		}
		if err := checkOptionalSymbol("node localSymbol", node.LocalSymbol, len(response.Symbols)); err != nil {
			return fmt.Errorf("/nodes/%d: %w", index, err)
		}
		if err := checkOptionalTable("node locals", node.Locals, len(response.Tables)); err != nil {
			return fmt.Errorf("/nodes/%d: %w", index, err)
		}
		if err := checkFlowSlot("node flowNode", node.FlowNodeSlot, node.FlowNode, len(response.Flows)); err != nil {
			return fmt.Errorf("/nodes/%d: %w", index, err)
		}
		if err := checkFlowSlot("node endFlowNode", node.EndFlowNodeSlot, node.EndFlowNode, len(response.Flows)); err != nil {
			return fmt.Errorf("/nodes/%d: %w", index, err)
		}
		if err := checkFlowSlot("node returnFlowNode", node.ReturnFlowNodeSlot, node.ReturnFlowNode, len(response.Flows)); err != nil {
			return fmt.Errorf("/nodes/%d: %w", index, err)
		}
		if err := checkFlowSlot("node fallthroughFlowNode", node.FallthroughFlowNodeSlot, node.FallthroughFlowNode, len(response.Flows)); err != nil {
			return fmt.Errorf("/nodes/%d: %w", index, err)
		}
		if node.NextContainer == nil {
			if node.NextContainerNode != nil {
				return fmt.Errorf("/nodes/%d has nextContainerNode without nextContainer", index)
			}
			continue
		}
		if node.NextContainerNode == nil {
			return fmt.Errorf("/nodes/%d is missing nextContainerNode", index)
		}
		if err := validateNodeDescriptor(response, node.NextContainerNode, nodeCount); err != nil {
			return fmt.Errorf("/nodes/%d/nextContainerNode: %w", index, err)
		}
		if *node.NextContainer == -1 {
			if node.NextContainerNode.NodeOrdinal != nil {
				return fmt.Errorf("/nodes/%d external nextContainer unexpectedly has ordinal", index)
			}
		} else {
			if *node.NextContainer < 0 || *node.NextContainer >= nodeCount {
				return fmt.Errorf("/nodes/%d nextContainer ordinal %d out of range", index, *node.NextContainer)
			}
			if node.NextContainerNode.NodeOrdinal == nil || *node.NextContainerNode.NodeOrdinal != *node.NextContainer {
				return fmt.Errorf("/nodes/%d nextContainer ordinal disagrees with descriptor", index)
			}
		}
	}

	if !equalOptionalInt(response.SourceSymbol, response.Nodes[0].Symbol) {
		return fmt.Errorf("sourceSymbol does not match source node symbol")
	}
	if !equalOptionalInt(response.SourceLocals, response.Nodes[0].Locals) {
		return fmt.Errorf("sourceLocals does not match source node locals")
	}
	if err := validateNodeDescriptor(response, response.ExternalModuleIndicator, nodeCount); err != nil {
		return fmt.Errorf("externalModuleIndicator: %w", err)
	}
	if err := validateNodeDescriptor(response, response.CommonJSModuleIndicator, nodeCount); err != nil {
		return fmt.Errorf("commonJSModuleIndicator: %w", err)
	}
	for index, augmentation := range response.ModuleAugmentations {
		if err := validateNodeDescriptor(response, augmentation.Node, nodeCount); err != nil {
			return fmt.Errorf("moduleAugmentations/%d: %w", index, err)
		}
	}
	for index, module := range response.PatternAmbientModules {
		if err := checkOptionalSymbol("pattern module symbol", module.Symbol, len(response.Symbols)); err != nil {
			return fmt.Errorf("patternAmbientModules/%d: %w", index, err)
		}
	}

	if response.GlobalExports != nil {
		if err := checkTableID("globalExports", *response.GlobalExports, len(response.Tables)); err != nil {
			return err
		}
	}
	expectedNodeOwners := make([][]int, len(response.Tables))
	for index := range response.Nodes {
		if table := response.Nodes[index].Locals; table != nil {
			expectedNodeOwners[*table] = append(expectedNodeOwners[*table], index)
		}
	}
	expectedMemberOwners := make([][]int, len(response.Tables))
	expectedExportOwners := make([][]int, len(response.Tables))
	for index := range response.Symbols {
		symbol := response.Symbols[index]
		if symbol.ID != index {
			return fmt.Errorf("symbol id mismatch at %d: got %d", index, symbol.ID)
		}
		if err := checkOptionalSymbol("symbol parent", symbol.Parent, len(response.Symbols)); err != nil {
			return fmt.Errorf("/symbols/%d: %w", index, err)
		}
		if err := checkOptionalSymbol("symbol exportSymbol", symbol.ExportSymbol, len(response.Symbols)); err != nil {
			return fmt.Errorf("/symbols/%d: %w", index, err)
		}
		if err := checkOptionalTable("symbol members", symbol.Members, len(response.Tables)); err != nil {
			return fmt.Errorf("/symbols/%d: %w", index, err)
		}
		if err := checkOptionalTable("symbol exports", symbol.Exports, len(response.Tables)); err != nil {
			return fmt.Errorf("/symbols/%d: %w", index, err)
		}
		if symbol.Members != nil {
			expectedMemberOwners[*symbol.Members] = append(expectedMemberOwners[*symbol.Members], index)
		}
		if symbol.Exports != nil {
			expectedExportOwners[*symbol.Exports] = append(expectedExportOwners[*symbol.Exports], index)
		}
		for declarationIndex, declaration := range symbol.Declarations {
			if err := validateNodeDescriptor(response, declaration, nodeCount); err != nil {
				return fmt.Errorf("/symbols/%d/declarations/%d: %w", index, declarationIndex, err)
			}
		}
		if err := validateNodeDescriptor(response, symbol.ValueDeclaration, nodeCount); err != nil {
			return fmt.Errorf("/symbols/%d/valueDeclaration: %w", index, err)
		}
	}
	declaredBySymbol := make([]map[int]struct{}, len(response.Symbols))
	for index := range response.Symbols {
		symbol := response.Symbols[index]
		declared := make(map[int]struct{}, len(symbol.Declarations))
		for _, declaration := range symbol.Declarations {
			if declaration != nil {
				declared[declaration.NodeID] = struct{}{}
			}
		}
		if symbol.ValueDeclaration != nil {
			if _, ok := declared[symbol.ValueDeclaration.NodeID]; !ok {
				return fmt.Errorf("/symbols/%d valueDeclaration is not in declarations", index)
			}
		}
		declaredBySymbol[index] = declared
	}
	for index := range response.Nodes {
		node := response.Nodes[index]
		if node.Symbol != nil {
			if _, ok := declaredBySymbol[*node.Symbol][index]; !ok {
				return fmt.Errorf("/nodes/%d symbol %d does not declare the node", index, *node.Symbol)
			}
		}
		if node.LocalSymbol != nil {
			local := response.Symbols[*node.LocalSymbol]
			if local.ExportSymbol == nil {
				return fmt.Errorf("/nodes/%d localSymbol %d has no export symbol", index, *node.LocalSymbol)
			}
			if node.Symbol == nil || *local.ExportSymbol != *node.Symbol {
				return fmt.Errorf("/nodes/%d localSymbol export does not match node symbol", index)
			}
			if _, ok := declaredBySymbol[*node.LocalSymbol][index]; !ok {
				return fmt.Errorf("/nodes/%d localSymbol %d does not declare the node", index, *node.LocalSymbol)
			}
		}
	}

	for index := range response.Tables {
		table := response.Tables[index]
		if table.ID != index {
			return fmt.Errorf("table id mismatch at %d: got %d", index, table.ID)
		}
		if table.OwnerOrdinal != nil {
			if *table.OwnerOrdinal < 0 || *table.OwnerOrdinal >= nodeCount {
				return fmt.Errorf("/tables/%d ownerOrdinal %d out of range", index, *table.OwnerOrdinal)
			}
			if table.OwnerKind == "global-exports" {
				if *table.OwnerOrdinal != 0 {
					return fmt.Errorf("/tables/%d global-exports ownerOrdinal is %d, want 0", index, *table.OwnerOrdinal)
				}
			} else if nodeLocals := response.Nodes[*table.OwnerOrdinal].Locals; nodeLocals == nil || *nodeLocals != index {
				return fmt.Errorf("/tables/%d ownerOrdinal does not reference table", index)
			}
		}
		if table.OwnerSymbol != nil {
			if err := checkSymbolID("table ownerSymbol", *table.OwnerSymbol, len(response.Symbols)); err != nil {
				return fmt.Errorf("/tables/%d: %w", index, err)
			}
			symbol := response.Symbols[*table.OwnerSymbol]
			switch table.OwnerKind {
			case "members":
				if symbol.Members == nil || *symbol.Members != index {
					return fmt.Errorf("/tables/%d ownerSymbol is not a members owner", index)
				}
			case "exports":
				if symbol.Exports == nil || *symbol.Exports != index {
					return fmt.Errorf("/tables/%d ownerSymbol is not an exports owner", index)
				}
			default:
				return fmt.Errorf("/tables/%d has ownerSymbol for ownerKind %q", index, table.OwnerKind)
			}
		}
		switch table.OwnerKind {
		case "locals":
			if table.OwnerOrdinal == nil || table.OwnerSymbol != nil {
				return fmt.Errorf("/tables/%d has invalid locals owner", index)
			}
		case "members", "exports":
			if table.OwnerSymbol == nil {
				return fmt.Errorf("/tables/%d has invalid %s owner", index, table.OwnerKind)
			}
		case "global-exports":
			if table.OwnerOrdinal == nil || table.OwnerSymbol != nil {
				return fmt.Errorf("/tables/%d has invalid global-exports owner", index)
			}
		default:
			return fmt.Errorf("/tables/%d has unknown ownerKind %q", index, table.OwnerKind)
		}
		if response.GlobalExports != nil && *response.GlobalExports == index {
			if !table.GlobalExports {
				return fmt.Errorf("/tables/%d is global exports but flag is false", index)
			}
		} else if table.GlobalExports {
			return fmt.Errorf("/tables/%d has globalExports flag but is not referenced by source", index)
		}
		if !slices.Equal(table.NodeOwners, expectedNodeOwners[index]) {
			return fmt.Errorf("/tables/%d nodeOwners are not the canonical referencing nodes", index)
		}
		if !slices.Equal(table.MemberOwners, expectedMemberOwners[index]) {
			return fmt.Errorf("/tables/%d memberOwners are not canonical", index)
		}
		if !slices.Equal(table.ExportOwners, expectedExportOwners[index]) {
			return fmt.Errorf("/tables/%d exportOwners are not canonical", index)
		}
		if len(table.NodeOwners) == 0 && len(table.MemberOwners) == 0 && len(table.ExportOwners) == 0 && !table.GlobalExports {
			return fmt.Errorf("/tables/%d is unreferenced", index)
		}
		for entryIndex, entry := range table.Entries {
			if err := checkOptionalSymbol("table entry symbol", entry.Symbol, len(response.Symbols)); err != nil {
				return fmt.Errorf("/tables/%d/entries/%d: %w", index, entryIndex, err)
			}
		}
	}

	for index := range response.ExternalNodes {
		externalNode := response.ExternalNodes[index]
		expectedID := nodeCount + index
		if externalNode.ID != expectedID {
			return fmt.Errorf("external node id mismatch at %d: got %d, want %d", index, externalNode.ID, expectedID)
		}
	}
	for index := range response.Flows {
		flow := response.Flows[index]
		if flow.ID != index {
			return fmt.Errorf("flow id mismatch at %d: got %d", index, flow.ID)
		}
		if err := checkOptionalFlow("flow antecedent", flow.Antecedent, len(response.Flows)); err != nil {
			return fmt.Errorf("/flows/%d: %w", index, err)
		}
		for antecedentIndex, antecedent := range flow.Antecedents {
			if err := checkOptionalFlow("flow antecedents entry", antecedent, len(response.Flows)); err != nil {
				return fmt.Errorf("/flows/%d/antecedents/%d: %w", index, antecedentIndex, err)
			}
		}
		if err := validateNodeDescriptor(response, flow.Node, nodeCount); err != nil {
			return fmt.Errorf("/flows/%d/node: %w", index, err)
		}
		if err := validateNodeDescriptor(response, flow.SwitchStatement, nodeCount); err != nil {
			return fmt.Errorf("/flows/%d/switchStatement: %w", index, err)
		}
		if (flow.ClauseStart == nil) != (flow.ClauseEnd == nil) {
			return fmt.Errorf("/flows/%d has only one switch clause boundary", index)
		}
		if flow.ClauseStart != nil && flow.Node == nil {
			return fmt.Errorf("/flows/%d has switch clause data without a synthetic node", index)
		}
		if err := checkOptionalFlow("flow reduceTarget", flow.ReduceTarget, len(response.Flows)); err != nil {
			return fmt.Errorf("/flows/%d: %w", index, err)
		}
		for antecedentIndex, antecedent := range flow.ReduceAntecedents {
			if err := checkOptionalFlow("flow reduceAntecedents entry", antecedent, len(response.Flows)); err != nil {
				return fmt.Errorf("/flows/%d/reduceAntecedents/%d: %w", index, antecedentIndex, err)
			}
		}
		if (flow.ReduceTarget != nil || flow.ReduceAntecedents != nil) && flow.Node == nil {
			return fmt.Errorf("/flows/%d has reduce-label data without a synthetic node", index)
		}
	}
	for index := range response.BindDiagnostics {
		if err := validateDiagnostic(response, &response.BindDiagnostics[index]); err != nil {
			return fmt.Errorf("/bindDiagnostics/%d: %w", index, err)
		}
	}
	return nil
}

func validateDiagnostic(response *probeResponse, diagnostic *diagnosticRecord) error {
	nodeCount := len(response.Nodes)
	if err := validateNodeDescriptor(response, diagnostic.File, nodeCount); err != nil {
		return fmt.Errorf("file: %w", err)
	}
	for index := range diagnostic.MessageChain {
		if err := validateDiagnostic(response, &diagnostic.MessageChain[index]); err != nil {
			return fmt.Errorf("messageChain/%d: %w", index, err)
		}
	}
	for index := range diagnostic.RelatedInformation {
		if err := validateDiagnostic(response, &diagnostic.RelatedInformation[index]); err != nil {
			return fmt.Errorf("relatedInformation/%d: %w", index, err)
		}
	}
	return nil
}

func validateNodeDescriptor(response *probeResponse, descriptor *nodeDescriptor, nodeCount int) error {
	if descriptor == nil {
		return nil
	}
	if descriptor.NodeOrdinal != nil {
		ordinal := *descriptor.NodeOrdinal
		if ordinal < 0 || ordinal >= nodeCount {
			return fmt.Errorf("node ordinal %d out of range", ordinal)
		}
		if descriptor.NodeID != ordinal {
			return fmt.Errorf("nodeId %d does not match ordinal %d", descriptor.NodeID, ordinal)
		}
		node := response.Nodes[ordinal]
		if descriptor.Kind != node.Kind || descriptor.KindName != node.KindName ||
			descriptor.Pos != node.Pos || descriptor.End != node.End {
			return fmt.Errorf("descriptor does not match collected node %d", ordinal)
		}
		return nil
	}
	if descriptor.NodeID < nodeCount {
		return fmt.Errorf("external descriptor nodeId %d falls inside collected range", descriptor.NodeID)
	}
	externalIndex := descriptor.NodeID - nodeCount
	if externalIndex < 0 || externalIndex >= len(response.ExternalNodes) {
		return fmt.Errorf("external nodeId %d out of range", descriptor.NodeID)
	}
	externalNode := response.ExternalNodes[externalIndex]
	if externalNode.ID != descriptor.NodeID || externalNode.Kind != descriptor.Kind ||
		externalNode.KindName != descriptor.KindName || externalNode.Pos != descriptor.Pos || externalNode.End != descriptor.End {
		return fmt.Errorf("descriptor does not match external node %d", descriptor.NodeID)
	}
	return nil
}

func checkOptionalSymbol(label string, value *int, count int) error {
	if value == nil {
		return nil
	}
	return checkSymbolID(label, *value, count)
}

func checkSymbolID(label string, value, count int) error {
	if value < 0 || value >= count {
		return fmt.Errorf("%s %d out of range [0,%d)", label, value, count)
	}
	return nil
}

func checkOptionalTable(label string, value *int, count int) error {
	if value == nil {
		return nil
	}
	return checkTableID(label, *value, count)
}

func checkTableID(label string, value, count int) error {
	if value < 0 || value >= count {
		return fmt.Errorf("%s %d out of range [0,%d)", label, value, count)
	}
	return nil
}

func checkFlowSlot(label string, present bool, value *int, count int) error {
	if !present && value != nil {
		return fmt.Errorf("%s is present without a flow slot", label)
	}
	if value == nil {
		return nil
	}
	return checkOptionalFlow(label, value, count)
}

func checkOptionalFlow(label string, value *int, count int) error {
	if value == nil {
		return nil
	}
	if *value < 0 || *value >= count {
		return fmt.Errorf("%s %d out of range [0,%d)", label, *value, count)
	}
	return nil
}

func equalOptionalInt(left, right *int) bool {
	if left == nil || right == nil {
		return left == nil && right == nil
	}
	return *left == *right
}
