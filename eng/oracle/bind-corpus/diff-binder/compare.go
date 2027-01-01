// Apache-2.0 modifications: structural Binder snapshot comparison for node
// bindings, local/module symbol tables, declarations, and diagnostics.
// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/binder/binder.go.
package main

import (
	"fmt"
	"sort"
	"strconv"
	"strings"
)

type fieldDiff struct {
	Class  string `json:"class"`
	Field  string `json:"field"`
	Path   string `json:"path"`
	Go     string `json:"go"`
	CSharp string `json:"csharp"`
}

type fileOutcome struct {
	SchemaVersion        int           `json:"schemaVersion"`
	ID                   int64         `json:"id"`
	Group                string        `json:"group"`
	Path                 string        `json:"path"`
	Status               string        `json:"status"`
	Passed               bool          `json:"passed"`
	FailureClasses       []string      `json:"failureClasses"`
	Go                   probeSummary  `json:"go"`
	CSharp               *probeSummary `json:"csharp,omitempty"`
	FirstDifference      *fieldDiff    `json:"firstDifference,omitempty"`
	Differences          []fieldDiff   `json:"differences"`
	DifferencesTruncated bool          `json:"differencesTruncated"`
	ElapsedMilliseconds  int64         `json:"elapsedMilliseconds"`

	classSet map[string]struct{}
}

func (o *fileOutcome) addClass(class string) {
	if class == "" {
		return
	}
	if o.classSet == nil {
		o.classSet = make(map[string]struct{})
	}
	o.classSet[class] = struct{}{}
}

func (o *fileOutcome) finalizeClasses() {
	classes := make([]string, 0, len(o.classSet))
	for class := range o.classSet {
		classes = append(classes, class)
	}
	sort.Strings(classes)
	o.FailureClasses = classes
}

func (o fileOutcome) failed() bool {
	return !o.Passed
}

type diffConfig struct {
	timeout       int64
	maxFieldDiffs int
	fieldCounts   map[string]int64
	classCounts   map[string]int64
}

func (c *diffConfig) addMismatch(outcome *fileOutcome, field, class, path, want, got string) {
	diff := fieldDiff{Class: class, Field: field, Path: path, Go: want, CSharp: got}
	if outcome.FirstDifference == nil {
		copy := diff
		outcome.FirstDifference = &copy
	}
	c.fieldCounts[field]++
	c.classCounts[class]++
	outcome.addClass(class)
	if c.maxFieldDiffs < 0 || len(outcome.Differences) < c.maxFieldDiffs {
		outcome.Differences = append(outcome.Differences, diff)
	} else {
		outcome.DifferencesTruncated = true
	}
}

func compareResponses(cfg *diffConfig, outcome *fileOutcome, want, got *probeResponse) {
	compareInt := func(field, class, path string, wantValue, gotValue int) {
		if wantValue != gotValue {
			cfg.addMismatch(outcome, field, class, path, strconv.Itoa(wantValue), strconv.Itoa(gotValue))
		}
	}
	compareUint := func(field, class, path string, wantValue, gotValue uint32) {
		if wantValue != gotValue {
			cfg.addMismatch(outcome, field, class, path,
				strconv.FormatUint(uint64(wantValue), 10),
				strconv.FormatUint(uint64(gotValue), 10))
		}
	}
	compareString := func(field, class, path, wantValue, gotValue string) {
		if wantValue != gotValue {
			cfg.addMismatch(outcome, field, class, path, wantValue, gotValue)
		}
	}
	compareBool := func(field, class, path string, wantValue, gotValue bool) {
		if wantValue != gotValue {
			cfg.addMismatch(outcome, field, class, path, strconv.FormatBool(wantValue), strconv.FormatBool(gotValue))
		}
	}
	compareNullableInt := func(field, class, path string, wantValue, gotValue *int) {
		if formatNullableInt(wantValue) != formatNullableInt(gotValue) {
			cfg.addMismatch(outcome, field, class, path, formatNullableInt(wantValue), formatNullableInt(gotValue))
		}
	}

	compareBool("isBound", "snapshot_bound", "/isBound", want.IsBound, got.IsBound)
	compareInt("scriptKind", "script_kind", "/scriptKind", want.ScriptKind, got.ScriptKind)
	compareInt("sourceSymbolCount", "snapshot_symbol_count", "/symbolCount", want.SymbolCount, got.SymbolCount)
	compareNullableInt("globalExports", "table_global_exports", "/globalExports", want.GlobalExports, got.GlobalExports)
	compareNullableInt("sourceSymbol", "source_symbol_link", "/sourceSymbol", want.SourceSymbol, got.SourceSymbol)
	compareNullableInt("sourceLocals", "source_locals_link", "/sourceLocals", want.SourceLocals, got.SourceLocals)
	compareNodeDescriptor(cfg, outcome, "/externalModuleIndicator", "externalModuleIndicator", "module_external_indicator", want.ExternalModuleIndicator, got.ExternalModuleIndicator)
	compareNodeDescriptor(cfg, outcome, "/commonJSModuleIndicator", "commonJSModuleIndicator", "module_commonjs_indicator", want.CommonJSModuleIndicator, got.CommonJSModuleIndicator)
	compareModuleAugmentations(cfg, outcome, want.ModuleAugmentations, got.ModuleAugmentations)
	comparePatternAmbientModules(cfg, outcome, want.PatternAmbientModules, got.PatternAmbientModules)
	compareExternalNodes(cfg, outcome, want, got, len(want.Nodes), len(got.Nodes))
	compareFlows(cfg, outcome, want.Flows, got.Flows)

	if len(want.Nodes) != len(got.Nodes) {
		compareInt("nodeCount", "node_count", "/nodes/count", len(want.Nodes), len(got.Nodes))
	}
	commonNodes := min(len(want.Nodes), len(got.Nodes))
	for index := 0; index < commonNodes; index++ {
		wantNode := want.Nodes[index]
		gotNode := got.Nodes[index]
		base := fmt.Sprintf("/nodes/%d", index)
		compareInt("nodeOrdinal", "node_structure", base+"/ordinal", wantNode.Ordinal, gotNode.Ordinal)
		compareInt("nodeDepth", "node_structure", base+"/depth", wantNode.Depth, gotNode.Depth)
		compareInt("nodeChildIndex", "node_structure", base+"/childIndex", wantNode.ChildIndex, gotNode.ChildIndex)
		compareInt("nodeKind", "node_kind", base+"/kind", wantNode.Kind, gotNode.Kind)
		compareString("nodeKindName", "node_kind", base+"/kindName", wantNode.KindName, gotNode.KindName)
		compareInt("nodePos", "node_range", base+"/pos", wantNode.Pos, gotNode.Pos)
		compareInt("nodeEnd", "node_range", base+"/end", wantNode.End, gotNode.End)
		compareUint("nodeFlags", "node_flags", base+"/flags", wantNode.Flags, gotNode.Flags)
		compareBool("nodeDeclarationSlot", "node_slot", base+"/declarationSlot", wantNode.DeclarationSlot, gotNode.DeclarationSlot)
		compareBool("nodeExportableSlot", "node_slot", base+"/exportableSlot", wantNode.ExportableSlot, gotNode.ExportableSlot)
		compareBool("nodeLocalsSlot", "node_slot", base+"/localsSlot", wantNode.LocalsSlot, gotNode.LocalsSlot)
		compareNullableInt("nodeSymbol", "node_symbol_link", base+"/symbol", wantNode.Symbol, gotNode.Symbol)
		compareNullableInt("nodeLocalSymbol", "node_symbol_link", base+"/localSymbol", wantNode.LocalSymbol, gotNode.LocalSymbol)
		compareNullableInt("nodeLocals", "node_locals_link", base+"/locals", wantNode.Locals, gotNode.Locals)
		compareNullableInt("nodeNextContainer", "node_container_link", base+"/nextContainer", wantNode.NextContainer, gotNode.NextContainer)
		compareNodeDescriptor(cfg, outcome, base+"/nextContainerNode", "nextContainerNode", "node_container", wantNode.NextContainerNode, gotNode.NextContainerNode)
		compareBool("nodeFlowNodeSlot", "node_flow_slot", base+"/flowNodeSlot", wantNode.FlowNodeSlot, gotNode.FlowNodeSlot)
		compareNullableInt("nodeFlowNode", "node_flow_link", base+"/flowNode", wantNode.FlowNode, gotNode.FlowNode)
		compareBool("nodeEndFlowNodeSlot", "node_flow_slot", base+"/endFlowNodeSlot", wantNode.EndFlowNodeSlot, gotNode.EndFlowNodeSlot)
		compareNullableInt("nodeEndFlowNode", "node_flow_link", base+"/endFlowNode", wantNode.EndFlowNode, gotNode.EndFlowNode)
		compareBool("nodeReturnFlowNodeSlot", "node_flow_slot", base+"/returnFlowNodeSlot", wantNode.ReturnFlowNodeSlot, gotNode.ReturnFlowNodeSlot)
		compareNullableInt("nodeReturnFlowNode", "node_flow_link", base+"/returnFlowNode", wantNode.ReturnFlowNode, gotNode.ReturnFlowNode)
		compareBool("nodeFallthroughFlowNodeSlot", "node_flow_slot", base+"/fallthroughFlowNodeSlot", wantNode.FallthroughFlowNodeSlot, gotNode.FallthroughFlowNodeSlot)
		compareNullableInt("nodeFallthroughFlowNode", "node_flow_link", base+"/fallthroughFlowNode", wantNode.FallthroughFlowNode, gotNode.FallthroughFlowNode)
	}

	if len(want.Tables) != len(got.Tables) {
		compareInt("tableCount", "table_count", "/tables/count", len(want.Tables), len(got.Tables))
	}
	commonTables := min(len(want.Tables), len(got.Tables))
	for index := 0; index < commonTables; index++ {
		wantTable := want.Tables[index]
		gotTable := got.Tables[index]
		base := fmt.Sprintf("/tables/%d", index)
		compareInt("tableId", "table_identity", base+"/id", wantTable.ID, gotTable.ID)
		compareString("tableOwnerKind", "table_owner", base+"/ownerKind", wantTable.OwnerKind, gotTable.OwnerKind)
		compareNullableInt("tableOwnerOrdinal", "table_owner", base+"/ownerOrdinal", wantTable.OwnerOrdinal, gotTable.OwnerOrdinal)
		compareNullableInt("tableOwnerSymbol", "table_owner", base+"/ownerSymbol", wantTable.OwnerSymbol, gotTable.OwnerSymbol)
		compareBool("tableGlobalExports", "table_owner", base+"/globalExports", wantTable.GlobalExports, gotTable.GlobalExports)
		compareIntList(cfg, outcome, base+"/nodeOwners", "tableNodeOwners", "table_owner_nodes", wantTable.NodeOwners, gotTable.NodeOwners)
		compareIntList(cfg, outcome, base+"/memberOwners", "tableMemberOwners", "table_owner_symbols", wantTable.MemberOwners, gotTable.MemberOwners)
		compareIntList(cfg, outcome, base+"/exportOwners", "tableExportOwners", "table_owner_symbols", wantTable.ExportOwners, gotTable.ExportOwners)
		if len(wantTable.Entries) != len(gotTable.Entries) {
			compareInt("tableEntryCount", "table_entry_count", base+"/entries/count", len(wantTable.Entries), len(gotTable.Entries))
		}
		commonEntries := min(len(wantTable.Entries), len(gotTable.Entries))
		for entryIndex := 0; entryIndex < commonEntries; entryIndex++ {
			wantEntry := wantTable.Entries[entryIndex]
			gotEntry := gotTable.Entries[entryIndex]
			entryPath := fmt.Sprintf("%s/entries/%d", base, entryIndex)
			compareString("tableEntryKey", "table_entry", entryPath+"/key", wantEntry.Key, gotEntry.Key)
			compareNullableInt("tableEntrySymbol", "table_entry", entryPath+"/symbol", wantEntry.Symbol, gotEntry.Symbol)
		}
	}

	if len(want.Symbols) != len(got.Symbols) {
		compareInt("symbolRecordCount", "symbol_count", "/symbols/count", len(want.Symbols), len(got.Symbols))
	}
	commonSymbols := min(len(want.Symbols), len(got.Symbols))
	for index := 0; index < commonSymbols; index++ {
		wantSymbol := want.Symbols[index]
		gotSymbol := got.Symbols[index]
		base := fmt.Sprintf("/symbols/%d", index)
		compareInt("symbolId", "symbol_identity", base+"/id", wantSymbol.ID, gotSymbol.ID)
		compareUint("symbolFlags", "symbol_flags", base+"/flags", wantSymbol.Flags, gotSymbol.Flags)
		compareUint("symbolCheckFlags", "symbol_flags", base+"/checkFlags", wantSymbol.CheckFlags, gotSymbol.CheckFlags)
		compareString("symbolName", "symbol_name", base+"/name", wantSymbol.Name, gotSymbol.Name)
		compareDeclarationList(cfg, outcome, base+"/declarations", wantSymbol.Declarations, gotSymbol.Declarations)
		compareNodeDescriptor(cfg, outcome, base+"/valueDeclaration", "valueDeclaration", "value_declaration", wantSymbol.ValueDeclaration, gotSymbol.ValueDeclaration)
		compareNullableInt("symbolParent", "symbol_parent", base+"/parent", wantSymbol.Parent, gotSymbol.Parent)
		compareNullableInt("symbolMembers", "symbol_table_link", base+"/members", wantSymbol.Members, gotSymbol.Members)
		compareNullableInt("symbolExports", "symbol_table_link", base+"/exports", wantSymbol.Exports, gotSymbol.Exports)
		compareNullableInt("symbolExportSymbol", "symbol_export_link", base+"/exportSymbol", wantSymbol.ExportSymbol, gotSymbol.ExportSymbol)
	}

	compareDiagnosticList(cfg, outcome, "/bindDiagnostics", "bindDiagnostic", "", want.BindDiagnostics, got.BindDiagnostics)
}

func compareIntList(cfg *diffConfig, outcome *fileOutcome, path, field, class string, want, got []int) {
	if len(want) != len(got) {
		cfg.addMismatch(outcome, field+"Count", class, path+"/count", strconv.Itoa(len(want)), strconv.Itoa(len(got)))
	}
	common := min(len(want), len(got))
	for index := 0; index < common; index++ {
		if want[index] != got[index] {
			cfg.addMismatch(outcome, field, class, fmt.Sprintf("%s/%d", path, index), strconv.Itoa(want[index]), strconv.Itoa(got[index]))
		}
	}
}

func compareModuleAugmentations(cfg *diffConfig, outcome *fileOutcome, want, got []moduleAugmentationRecord) {
	if (want == nil) != (got == nil) {
		cfg.addMismatch(outcome, "moduleAugmentationPresence", "module_augmentation_presence", "/moduleAugmentations", formatNullableSlice(want), formatNullableSlice(got))
		return
	}
	if want == nil {
		return
	}
	if len(want) != len(got) {
		cfg.addMismatch(outcome, "moduleAugmentationCount", "module_augmentation_count", "/moduleAugmentations/count", strconv.Itoa(len(want)), strconv.Itoa(len(got)))
	}
	common := min(len(want), len(got))
	for index := 0; index < common; index++ {
		base := fmt.Sprintf("/moduleAugmentations/%d", index)
		compareNodeDescriptor(cfg, outcome, base+"/node", "moduleAugmentationNode", "module_augmentation", want[index].Node, got[index].Node)
		if want[index].Text != got[index].Text {
			cfg.addMismatch(outcome, "moduleAugmentationText", "module_augmentation", base+"/text", want[index].Text, got[index].Text)
		}
	}
}

func comparePatternAmbientModules(cfg *diffConfig, outcome *fileOutcome, want, got []patternAmbientModuleRecord) {
	if (want == nil) != (got == nil) {
		cfg.addMismatch(outcome, "patternAmbientModulePresence", "pattern_ambient_module_presence", "/patternAmbientModules", formatNullableSlice(want), formatNullableSlice(got))
		return
	}
	if want == nil {
		return
	}
	if len(want) != len(got) {
		cfg.addMismatch(outcome, "patternAmbientModuleCount", "pattern_ambient_module_count", "/patternAmbientModules/count", strconv.Itoa(len(want)), strconv.Itoa(len(got)))
	}
	common := min(len(want), len(got))
	for index := 0; index < common; index++ {
		base := fmt.Sprintf("/patternAmbientModules/%d", index)
		if want[index].PatternText != got[index].PatternText {
			cfg.addMismatch(outcome, "patternAmbientModuleText", "pattern_ambient_module", base+"/patternText", want[index].PatternText, got[index].PatternText)
		}
		if want[index].StarIndex != got[index].StarIndex {
			cfg.addMismatch(outcome, "patternAmbientModuleStarIndex", "pattern_ambient_module", base+"/starIndex", strconv.Itoa(want[index].StarIndex), strconv.Itoa(got[index].StarIndex))
		}
		if formatNullableInt(want[index].Symbol) != formatNullableInt(got[index].Symbol) {
			cfg.addMismatch(outcome, "patternAmbientModuleSymbol", "pattern_ambient_module", base+"/symbol", formatNullableInt(want[index].Symbol), formatNullableInt(got[index].Symbol))
		}
	}
}

func compareExternalNodes(cfg *diffConfig, outcome *fileOutcome, want, got *probeResponse, wantNodeCount, gotNodeCount int) {
	if len(want.ExternalNodes) != len(got.ExternalNodes) {
		cfg.addMismatch(outcome, "externalNodeCount", "external_node_count", "/externalNodes/count", strconv.Itoa(len(want.ExternalNodes)), strconv.Itoa(len(got.ExternalNodes)))
	}
	common := min(len(want.ExternalNodes), len(got.ExternalNodes))
	for index := 0; index < common; index++ {
		wantNode := want.ExternalNodes[index]
		gotNode := got.ExternalNodes[index]
		base := fmt.Sprintf("/externalNodes/%d", index)
		if wantNode.ID != gotNode.ID {
			cfg.addMismatch(outcome, "externalNodeId", "external_node", base+"/id", strconv.Itoa(wantNode.ID), strconv.Itoa(gotNode.ID))
		}
		if wantNode.ID != wantNodeCount+index || gotNode.ID != gotNodeCount+index {
			cfg.addMismatch(outcome, "externalNodeIdConsistency", "external_node_identity", base+"/id", strconv.Itoa(wantNodeCount+index), strconv.Itoa(gotNodeCount+index))
		}
		if wantNode.Kind != gotNode.Kind {
			cfg.addMismatch(outcome, "externalNodeKind", "external_node", base+"/kind", strconv.Itoa(wantNode.Kind), strconv.Itoa(gotNode.Kind))
		}
		if wantNode.KindName != gotNode.KindName {
			cfg.addMismatch(outcome, "externalNodeKindName", "external_node", base+"/kindName", wantNode.KindName, gotNode.KindName)
		}
		if wantNode.Pos != gotNode.Pos {
			cfg.addMismatch(outcome, "externalNodePos", "external_node", base+"/pos", strconv.Itoa(wantNode.Pos), strconv.Itoa(gotNode.Pos))
		}
		if wantNode.End != gotNode.End {
			cfg.addMismatch(outcome, "externalNodeEnd", "external_node", base+"/end", strconv.Itoa(wantNode.End), strconv.Itoa(gotNode.End))
		}
	}
}

func compareFlows(cfg *diffConfig, outcome *fileOutcome, want, got []flowRecord) {
	if len(want) != len(got) {
		cfg.addMismatch(outcome, "flowCount", "flow_count", "/flows/count", strconv.Itoa(len(want)), strconv.Itoa(len(got)))
	}
	common := min(len(want), len(got))
	for index := 0; index < common; index++ {
		wantFlow := want[index]
		gotFlow := got[index]
		base := fmt.Sprintf("/flows/%d", index)
		if wantFlow.ID != gotFlow.ID {
			cfg.addMismatch(outcome, "flowId", "flow_identity", base+"/id", strconv.Itoa(wantFlow.ID), strconv.Itoa(gotFlow.ID))
		}
		if wantFlow.Flags != gotFlow.Flags {
			cfg.addMismatch(outcome, "flowFlags", "flow_flags", base+"/flags",
				strconv.FormatUint(uint64(wantFlow.Flags), 10),
				strconv.FormatUint(uint64(gotFlow.Flags), 10))
		}
		compareNodeDescriptor(cfg, outcome, base+"/node", "flowNode", "flow_node", wantFlow.Node, gotFlow.Node)
		if formatNullableInt(wantFlow.Antecedent) != formatNullableInt(gotFlow.Antecedent) {
			cfg.addMismatch(outcome, "flowAntecedent", "flow_link", base+"/antecedent", formatNullableInt(wantFlow.Antecedent), formatNullableInt(gotFlow.Antecedent))
		}
		compareNullableIntList(cfg, outcome, base+"/antecedents", "flowAntecedentList", "flow_link", wantFlow.Antecedents, gotFlow.Antecedents)
		compareNodeDescriptor(cfg, outcome, base+"/switchStatement", "flowSwitchStatement", "flow_switch", wantFlow.SwitchStatement, gotFlow.SwitchStatement)
		if formatNullableInt(wantFlow.ClauseStart) != formatNullableInt(gotFlow.ClauseStart) {
			cfg.addMismatch(outcome, "flowClauseStart", "flow_switch", base+"/clauseStart", formatNullableInt(wantFlow.ClauseStart), formatNullableInt(gotFlow.ClauseStart))
		}
		if formatNullableInt(wantFlow.ClauseEnd) != formatNullableInt(gotFlow.ClauseEnd) {
			cfg.addMismatch(outcome, "flowClauseEnd", "flow_switch", base+"/clauseEnd", formatNullableInt(wantFlow.ClauseEnd), formatNullableInt(gotFlow.ClauseEnd))
		}
		if formatNullableInt(wantFlow.ReduceTarget) != formatNullableInt(gotFlow.ReduceTarget) {
			cfg.addMismatch(outcome, "flowReduceTarget", "flow_reduce", base+"/reduceTarget", formatNullableInt(wantFlow.ReduceTarget), formatNullableInt(gotFlow.ReduceTarget))
		}
		compareNullableIntList(cfg, outcome, base+"/reduceAntecedents", "flowReduceAntecedentList", "flow_reduce", wantFlow.ReduceAntecedents, gotFlow.ReduceAntecedents)
	}
}

func compareNullableIntList(cfg *diffConfig, outcome *fileOutcome, path, field, class string, want, got []*int) {
	if (want == nil) != (got == nil) {
		cfg.addMismatch(outcome, field+"Presence", class, path, formatNullableSlice(want), formatNullableSlice(got))
		return
	}
	if want == nil {
		return
	}
	if len(want) != len(got) {
		cfg.addMismatch(outcome, field+"Count", class, path+"/count", strconv.Itoa(len(want)), strconv.Itoa(len(got)))
	}
	common := min(len(want), len(got))
	for index := 0; index < common; index++ {
		if formatNullableInt(want[index]) != formatNullableInt(got[index]) {
			cfg.addMismatch(outcome, field, class, fmt.Sprintf("%s/%d", path, index), formatNullableInt(want[index]), formatNullableInt(got[index]))
		}
	}
}

func compareDeclarationList(cfg *diffConfig, outcome *fileOutcome, path string, want, got []*nodeDescriptor) {
	if (want == nil) != (got == nil) {
		cfg.addMismatch(outcome, "declarationPresence", "declaration_presence", path, formatNullableSlice(want), formatNullableSlice(got))
		return
	}
	if want == nil {
		return
	}
	if len(want) != len(got) {
		cfg.addMismatch(outcome, "declarationCount", "declaration_count", path+"/count", strconv.Itoa(len(want)), strconv.Itoa(len(got)))
	}
	common := min(len(want), len(got))
	for index := 0; index < common; index++ {
		compareNodeDescriptor(
			cfg,
			outcome,
			fmt.Sprintf("%s/%d", path, index),
			"declaration",
			"declaration",
			want[index],
			got[index],
		)
	}
}

func compareNodeDescriptor(cfg *diffConfig, outcome *fileOutcome, path, fieldPrefix, classPrefix string, want, got *nodeDescriptor) {
	if (want == nil) != (got == nil) {
		cfg.addMismatch(outcome, fieldPrefix+"Presence", classPrefix+"_presence", path, formatDescriptorPresence(want), formatDescriptorPresence(got))
		return
	}
	if want == nil {
		return
	}
	if want.NodeID != got.NodeID {
		cfg.addMismatch(outcome, fieldPrefix+"NodeId", classPrefix+"_identity", path+"/nodeId", strconv.Itoa(want.NodeID), strconv.Itoa(got.NodeID))
	}
	if formatNullableInt(want.NodeOrdinal) != formatNullableInt(got.NodeOrdinal) {
		cfg.addMismatch(outcome, fieldPrefix+"NodeOrdinal", classPrefix+"_node", path+"/nodeOrdinal", formatNullableInt(want.NodeOrdinal), formatNullableInt(got.NodeOrdinal))
	}
	if want.Kind != got.Kind {
		cfg.addMismatch(outcome, fieldPrefix+"Kind", classPrefix+"_kind", path+"/kind", strconv.Itoa(want.Kind), strconv.Itoa(got.Kind))
	}
	if want.KindName != got.KindName {
		cfg.addMismatch(outcome, fieldPrefix+"KindName", classPrefix+"_kind", path+"/kindName", want.KindName, got.KindName)
	}
	if want.Pos != got.Pos {
		cfg.addMismatch(outcome, fieldPrefix+"Pos", classPrefix+"_range", path+"/pos", strconv.Itoa(want.Pos), strconv.Itoa(got.Pos))
	}
	if want.End != got.End {
		cfg.addMismatch(outcome, fieldPrefix+"End", classPrefix+"_range", path+"/end", strconv.Itoa(want.End), strconv.Itoa(got.End))
	}
}

func compareDiagnosticList(cfg *diffConfig, outcome *fileOutcome, path, fieldPrefix, classPrefix string, want, got []diagnosticRecord) {
	if (want == nil) != (got == nil) {
		cfg.addMismatch(outcome, fieldPrefix+"Presence", classPrefix+"diagnostic_presence", path, formatNullableSlice(want), formatNullableSlice(got))
		return
	}
	if want == nil {
		return
	}
	if len(want) != len(got) {
		cfg.addMismatch(outcome, fieldPrefix+"Count", classPrefix+"diagnostic_count", path+"/count", strconv.Itoa(len(want)), strconv.Itoa(len(got)))
	}
	common := min(len(want), len(got))
	for index := 0; index < common; index++ {
		compareDiagnostic(cfg, outcome, fmt.Sprintf("%s/%d", path, index), fieldPrefix, classPrefix, want[index], got[index])
	}
}

func compareDiagnostic(cfg *diffConfig, outcome *fileOutcome, path, fieldPrefix, classPrefix string, want, got diagnosticRecord) {
	compareInt := func(field, class, suffix string, wantValue, gotValue int) {
		if wantValue != gotValue {
			cfg.addMismatch(outcome, fieldPrefix+field, classPrefix+class, path+suffix, strconv.Itoa(wantValue), strconv.Itoa(gotValue))
		}
	}
	compareString := func(field, class, suffix, wantValue, gotValue string) {
		if wantValue != gotValue {
			cfg.addMismatch(outcome, fieldPrefix+field, classPrefix+class, path+suffix, wantValue, gotValue)
		}
	}
	compareInt("Code", "diagnostic_code", "/code", want.Code, got.Code)
	compareInt("Pos", "diagnostic_range", "/pos", want.Pos, got.Pos)
	compareInt("End", "diagnostic_range", "/end", want.End, got.End)
	compareInt("Category", "diagnostic_category", "/category", want.Category, got.Category)
	compareString("Source", "diagnostic_source", "/source", want.Source, got.Source)
	compareString("MessageKey", "diagnostic_key", "/messageKey", want.MessageKey, got.MessageKey)
	compareString("Message", "diagnostic_message", "/message", want.Message, got.Message)
	compareString("MessageText", "diagnostic_message_text", "/messageText", want.MessageText, got.MessageText)
	compareNodeDescriptor(cfg, outcome, path+"/file", fieldPrefix+"File", classPrefix+"diagnostic_file", want.File, got.File)
	if want.ReportsUnnecessary != got.ReportsUnnecessary {
		cfg.addMismatch(outcome, fieldPrefix+"ReportsUnnecessary", classPrefix+"diagnostic_flags", path+"/reportsUnnecessary", strconv.FormatBool(want.ReportsUnnecessary), strconv.FormatBool(got.ReportsUnnecessary))
	}
	if want.ReportsDeprecated != got.ReportsDeprecated {
		cfg.addMismatch(outcome, fieldPrefix+"ReportsDeprecated", classPrefix+"diagnostic_flags", path+"/reportsDeprecated", strconv.FormatBool(want.ReportsDeprecated), strconv.FormatBool(got.ReportsDeprecated))
	}
	if want.SkippedOnNoEmit != got.SkippedOnNoEmit {
		cfg.addMismatch(outcome, fieldPrefix+"SkippedOnNoEmit", classPrefix+"diagnostic_flags", path+"/skippedOnNoEmit", strconv.FormatBool(want.SkippedOnNoEmit), strconv.FormatBool(got.SkippedOnNoEmit))
	}
	if (want.RepopulateInfo == nil) != (got.RepopulateInfo == nil) {
		cfg.addMismatch(outcome, fieldPrefix+"RepopulateInfoPresence", classPrefix+"diagnostic_repopulate_info", path+"/repopulateInfo", formatRepopulatePresence(want.RepopulateInfo), formatRepopulatePresence(got.RepopulateInfo))
	} else if want.RepopulateInfo != nil {
		if want.RepopulateInfo.Kind != got.RepopulateInfo.Kind {
			cfg.addMismatch(outcome, fieldPrefix+"RepopulateKind", classPrefix+"diagnostic_repopulate_info", path+"/repopulateInfo/kind", strconv.Itoa(want.RepopulateInfo.Kind), strconv.Itoa(got.RepopulateInfo.Kind))
		}
		compareString("RepopulateModuleReference", "diagnostic_repopulate_info", "/repopulateInfo/moduleReference", want.RepopulateInfo.ModuleReference, got.RepopulateInfo.ModuleReference)
		if want.RepopulateInfo.Mode != got.RepopulateInfo.Mode {
			cfg.addMismatch(outcome, fieldPrefix+"RepopulateMode", classPrefix+"diagnostic_repopulate_info", path+"/repopulateInfo/mode", strconv.Itoa(want.RepopulateInfo.Mode), strconv.Itoa(got.RepopulateInfo.Mode))
		}
		compareString("RepopulatePackageName", "diagnostic_repopulate_info", "/repopulateInfo/packageName", want.RepopulateInfo.PackageName, got.RepopulateInfo.PackageName)
	}
	if (want.MessageArgs == nil) != (got.MessageArgs == nil) {
		cfg.addMismatch(outcome, fieldPrefix+"MessageArgsPresence", classPrefix+"diagnostic_args", path+"/messageArgs", formatNullableSlice(want.MessageArgs), formatNullableSlice(got.MessageArgs))
	} else if want.MessageArgs != nil {
		if len(want.MessageArgs) != len(got.MessageArgs) {
			cfg.addMismatch(outcome, fieldPrefix+"MessageArgCount", classPrefix+"diagnostic_args", path+"/messageArgs/count", strconv.Itoa(len(want.MessageArgs)), strconv.Itoa(len(got.MessageArgs)))
		}
		commonArgs := min(len(want.MessageArgs), len(got.MessageArgs))
		for index := 0; index < commonArgs; index++ {
			compareString("MessageArg", "diagnostic_args", fmt.Sprintf("/messageArgs/%d", index), want.MessageArgs[index], got.MessageArgs[index])
		}
	}
	compareDiagnosticList(cfg, outcome, path+"/messageChain", fieldPrefix+"Chain", classPrefix+"diagnostic_chain_", want.MessageChain, got.MessageChain)
	compareDiagnosticList(cfg, outcome, path+"/relatedInformation", fieldPrefix+"Related", classPrefix+"diagnostic_related_", want.RelatedInformation, got.RelatedInformation)
}

func formatNullableInt(value *int) string {
	if value == nil {
		return "null"
	}
	return strconv.Itoa(*value)
}

func formatNullableSlice[T any](value []T) string {
	if value == nil {
		return "null"
	}
	return fmt.Sprintf("array[%d]", len(value))
}

func formatDescriptorPresence(value *nodeDescriptor) string {
	if value == nil {
		return "null"
	}
	return fmt.Sprintf("kind=%d range=%d..%d", value.Kind, value.Pos, value.End)
}

func formatRepopulatePresence(value *repopulateDiagnosticRecord) string {
	if value == nil {
		return "null"
	}
	return fmt.Sprintf("kind=%d mode=%d", value.Kind, value.Mode)
}

func formatCounts(counts map[string]int64) string {
	keys := make([]string, 0, len(counts))
	for key := range counts {
		keys = append(keys, key)
	}
	sort.Strings(keys)
	parts := make([]string, 0, len(keys))
	for _, key := range keys {
		parts = append(parts, fmt.Sprintf("%s=%d", key, counts[key]))
	}
	return strings.Join(parts, ",")
}
