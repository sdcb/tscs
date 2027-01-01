// Apache-2.0 modifications: focused regression tests for Binder snapshot
// difference classification, retention limits, and aggregate counters.
// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/binder/binder.go.
package main

import "testing"

func intPointer(value int) *int {
	return &value
}

func collectedNodeDescriptor(ordinal, kind int, kindName string, pos, end int) *nodeDescriptor {
	return &nodeDescriptor{
		NodeID:      ordinal,
		NodeOrdinal: intPointer(ordinal),
		Kind:        kind,
		KindName:    kindName,
		Pos:         pos,
		End:         end,
	}
}

func externalNodeDescriptor(id, kind int, kindName string, pos, end int) *nodeDescriptor {
	return &nodeDescriptor{
		NodeID:   id,
		Kind:     kind,
		KindName: kindName,
		Pos:      pos,
		End:      end,
	}
}

func baseProbeResponse() *probeResponse {
	return &probeResponse{
		SchemaVersion:           probeSchemaVersion,
		ID:                      1,
		OK:                      true,
		IsBound:                 true,
		ScriptKind:              3,
		SymbolCount:             2,
		GlobalExports:           intPointer(0),
		SourceSymbol:            intPointer(0),
		SourceLocals:            intPointer(1),
		ExternalModuleIndicator: collectedNodeDescriptor(1, 263, "VariableDeclaration", 0, 6),
		CommonJSModuleIndicator: nil,
		ModuleAugmentations: []moduleAugmentationRecord{
			{Node: collectedNodeDescriptor(1, 263, "VariableDeclaration", 0, 6), Text: "pkg"},
		},
		PatternAmbientModules: []patternAmbientModuleRecord{
			{PatternText: "pkg/*", StarIndex: 4, Symbol: intPointer(1)},
		},
		ExternalNodes: []externalNodeRecord{
			{ID: 2, Kind: 352, KindName: "FlowSwitchClauseData", Pos: 0, End: 0},
			{ID: 3, Kind: 353, KindName: "FlowReduceLabelData", Pos: 0, End: 0},
		},
		Flows: []flowRecord{
			{
				ID:    0,
				Flags: 2,
			},
			{
				ID:              1,
				Flags:           128,
				Node:            externalNodeDescriptor(2, 352, "FlowSwitchClauseData", 0, 0),
				Antecedent:      intPointer(0),
				SwitchStatement: collectedNodeDescriptor(1, 263, "VariableDeclaration", 0, 6),
				ClauseStart:     intPointer(0),
				ClauseEnd:       intPointer(1),
			},
			{
				ID:                2,
				Flags:             1024,
				Node:              externalNodeDescriptor(3, 353, "FlowReduceLabelData", 0, 0),
				ReduceTarget:      intPointer(0),
				ReduceAntecedents: []*int{intPointer(0)},
			},
		},
		Nodes: []nodeRecord{
			{
				Ordinal:           0,
				Depth:             0,
				ChildIndex:        0,
				Kind:              308,
				KindName:          "SourceFile",
				Pos:               0,
				End:               12,
				Flags:             8,
				DeclarationSlot:   true,
				LocalsSlot:        true,
				Symbol:            intPointer(0),
				Locals:            intPointer(1),
				NextContainer:     intPointer(1),
				NextContainerNode: collectedNodeDescriptor(1, 263, "VariableDeclaration", 0, 6),
				FlowNodeSlot:      true,
				FlowNode:          intPointer(0),
			},
			{
				Ordinal:         1,
				Depth:           1,
				ChildIndex:      0,
				Kind:            263,
				KindName:        "VariableDeclaration",
				Pos:             0,
				End:             6,
				Flags:           4,
				DeclarationSlot: true,
				ExportableSlot:  true,
				Symbol:          intPointer(1),
				LocalSymbol:     intPointer(1),
				Locals:          nil,
				NextContainer:   nil,
			},
		},
		Tables: []tableRecord{
			{
				ID:            0,
				OwnerKind:     "global-exports",
				OwnerOrdinal:  intPointer(0),
				OwnerSymbol:   nil,
				GlobalExports: true,
				NodeOwners:    []int{},
				MemberOwners:  []int{0},
				ExportOwners:  []int{},
				Entries: []tableEntryRecord{
					{Key: "value", Symbol: intPointer(1)},
				},
			},
			{
				ID:            1,
				OwnerKind:     "locals",
				OwnerOrdinal:  intPointer(0),
				OwnerSymbol:   nil,
				GlobalExports: false,
				NodeOwners:    []int{0},
				MemberOwners:  []int{},
				ExportOwners:  []int{0},
				Entries: []tableEntryRecord{
					{Key: "v", Symbol: intPointer(1)},
				},
			},
		},
		Symbols: []symbolRecord{
			{
				ID:           0,
				Flags:        512,
				Name:         "__global",
				Declarations: []*nodeDescriptor{collectedNodeDescriptor(0, 308, "SourceFile", 0, 12)},
				Members:      intPointer(0),
				Exports:      intPointer(1),
			},
			{
				ID:               1,
				Flags:            4,
				Name:             "value",
				Declarations:     []*nodeDescriptor{collectedNodeDescriptor(1, 263, "VariableDeclaration", 0, 6)},
				ValueDeclaration: collectedNodeDescriptor(1, 263, "VariableDeclaration", 0, 6),
				Parent:           intPointer(0),
				ExportSymbol:     intPointer(1),
			},
		},
		BindDiagnostics: []diagnosticRecord{
			{
				Code:               2300,
				Pos:                0,
				End:                5,
				Category:           1,
				Source:             "ts",
				MessageKey:         "ts_diag",
				Message:            "Duplicate identifier",
				MessageText:        "Duplicate identifier",
				File:               collectedNodeDescriptor(0, 308, "SourceFile", 0, 12),
				ReportsUnnecessary: true,
				ReportsDeprecated:  false,
				SkippedOnNoEmit:    true,
				RepopulateInfo: &repopulateDiagnosticRecord{
					Kind:            2,
					ModuleReference: "./dep",
					Mode:            1,
					PackageName:     "dep",
				},
				MessageArgs: []string{"value"},
				MessageChain: []diagnosticRecord{
					{Code: 2300, Pos: 0, End: 5, Category: 1, Source: "ts", MessageKey: "ts_diag", Message: "Duplicate identifier", MessageText: "Duplicate identifier", File: collectedNodeDescriptor(0, 308, "SourceFile", 0, 12), MessageArgs: []string{"value"}, MessageChain: []diagnosticRecord{}, RelatedInformation: []diagnosticRecord{}},
				},
				RelatedInformation: []diagnosticRecord{},
			},
		},
	}
}

func compareFixture(want, got *probeResponse, maxFieldDiffs int) (fileOutcome, *diffConfig) {
	cfg := &diffConfig{
		maxFieldDiffs: maxFieldDiffs,
		fieldCounts:   make(map[string]int64),
		classCounts:   make(map[string]int64),
	}
	outcome := fileOutcome{Differences: make([]fieldDiff, 0)}
	compareResponses(cfg, &outcome, want, got)
	outcome.finalizeClasses()
	return outcome, cfg
}

func requireFailureClass(t *testing.T, outcome fileOutcome, expected string) {
	t.Helper()
	for _, class := range outcome.FailureClasses {
		if class == expected {
			return
		}
	}
	t.Fatalf("missing failure class %q in %v", expected, outcome.FailureClasses)
}

func TestCompareResponsesClassifiesBinderMutations(t *testing.T) {
	tests := []struct {
		name   string
		mutate func(*probeResponse)
	}{
		{
			name:   "node symbol link",
			mutate: func(got *probeResponse) { got.Nodes[1].Symbol = intPointer(0) },
		},
		{
			name:   "table entry symbol",
			mutate: func(got *probeResponse) { got.Tables[0].Entries[0].Symbol = intPointer(0) },
		},
		{
			name:   "symbol name",
			mutate: func(got *probeResponse) { got.Symbols[1].Name = "other" },
		},
		{
			name:   "symbol declaration range",
			mutate: func(got *probeResponse) { got.Symbols[1].Declarations[0].Pos = 1 },
		},
		{
			name:   "value declaration kind",
			mutate: func(got *probeResponse) { got.Symbols[1].ValueDeclaration.KindName = "Other" },
		},
		{
			name:   "symbol table link",
			mutate: func(got *probeResponse) { got.Symbols[0].Exports = nil },
		},
		{
			name:   "diagnostic code",
			mutate: func(got *probeResponse) { got.BindDiagnostics[0].Code = 2301 },
		},
		{
			name:   "diagnostic message chain",
			mutate: func(got *probeResponse) { got.BindDiagnostics[0].MessageChain[0].Message = "Other" },
		},
	}
	for _, test := range tests {
		t.Run(test.name, func(t *testing.T) {
			want := baseProbeResponse()
			got := baseProbeResponse()
			test.mutate(got)
			outcome, _ := compareFixture(want, got, 20)
			if outcome.FirstDifference == nil {
				t.Fatal("expected a recorded first difference")
			}
			if len(outcome.FailureClasses) == 0 {
				t.Fatal("expected at least one failure class")
			}
			if outcome.FirstDifference.Field == "" || outcome.FirstDifference.Path == "" {
				t.Fatal("first difference omitted field or path")
			}
		})
	}
}

func TestCompareResponsesReportsExactBinderClasses(t *testing.T) {
	tests := []struct {
		name          string
		expectedClass string
		mutate        func(*probeResponse)
	}{
		{"node symbol", "node_symbol_link", func(got *probeResponse) { got.Nodes[1].Symbol = intPointer(0) }},
		{"table entry", "table_entry", func(got *probeResponse) { got.Tables[0].Entries[0].Key = "other" }},
		{"symbol name", "symbol_name", func(got *probeResponse) { got.Symbols[1].Name = "other" }},
		{"declaration range", "declaration_range", func(got *probeResponse) { got.Symbols[1].Declarations[0].End = 7 }},
		{"value declaration", "value_declaration_kind", func(got *probeResponse) { got.Symbols[1].ValueDeclaration.Kind = 264 }},
		{"diagnostic code", "diagnostic_code", func(got *probeResponse) { got.BindDiagnostics[0].Code = 2301 }},
		{"diagnostic range", "diagnostic_range", func(got *probeResponse) { got.BindDiagnostics[0].End = 6 }},
		{"diagnostic message", "diagnostic_message", func(got *probeResponse) { got.BindDiagnostics[0].Message = "Other" }},
		{"diagnostic message text", "diagnostic_message_text", func(got *probeResponse) { got.BindDiagnostics[0].MessageText = "Other" }},
		{"diagnostic file", "diagnostic_file_range", func(got *probeResponse) { got.BindDiagnostics[0].File.Pos = 1 }},
		{"diagnostic flag", "diagnostic_flags", func(got *probeResponse) { got.BindDiagnostics[0].ReportsUnnecessary = false }},
		{"diagnostic repopulate info", "diagnostic_repopulate_info", func(got *probeResponse) { got.BindDiagnostics[0].RepopulateInfo.ModuleReference = "./other" }},
		{"diagnostic args", "diagnostic_args", func(got *probeResponse) { got.BindDiagnostics[0].MessageArgs[0] = "other" }},
		{"diagnostic chain", "diagnostic_chain_diagnostic_key", func(got *probeResponse) { got.BindDiagnostics[0].MessageChain[0].MessageKey = "other" }},
		{"bound flag", "snapshot_bound", func(got *probeResponse) { got.IsBound = false }},
		{"source symbol link", "source_symbol_link", func(got *probeResponse) { got.SourceSymbol = intPointer(1) }},
		{"external module indicator", "module_external_indicator_range", func(got *probeResponse) { got.ExternalModuleIndicator.Pos = 1 }},
		{"module augmentation", "module_augmentation", func(got *probeResponse) { got.ModuleAugmentations[0].Text = "other" }},
		{"pattern ambient module", "pattern_ambient_module", func(got *probeResponse) { got.PatternAmbientModules[0].StarIndex = 5 }},
		{"table global export flag", "table_owner", func(got *probeResponse) { got.Tables[0].GlobalExports = false }},
		{"table node owners", "table_owner_nodes", func(got *probeResponse) { got.Tables[1].NodeOwners = []int{} }},
		{"table member owners", "table_owner_symbols", func(got *probeResponse) { got.Tables[0].MemberOwners = []int{1} }},
		{"node local symbol", "node_symbol_link", func(got *probeResponse) { got.Nodes[1].LocalSymbol = intPointer(0) }},
		{"node locals table", "node_locals_link", func(got *probeResponse) { got.Nodes[1].Locals = intPointer(1) }},
		{"next container descriptor", "node_container_kind", func(got *probeResponse) { got.Nodes[0].NextContainerNode.KindName = "Other" }},
		{"node flow link", "node_flow_link", func(got *probeResponse) { got.Nodes[0].FlowNode = intPointer(1) }},
		{"flow flags", "flow_flags", func(got *probeResponse) { got.Flows[0].Flags = 4 }},
		{"flow antecedent", "flow_link", func(got *probeResponse) { got.Flows[1].Antecedent = intPointer(1) }},
		{"flow switch clause", "flow_switch", func(got *probeResponse) { got.Flows[1].ClauseEnd = intPointer(2) }},
		{"flow switch statement", "flow_switch_range", func(got *probeResponse) { got.Flows[1].SwitchStatement.Pos = 1 }},
		{"flow reduce target", "flow_reduce", func(got *probeResponse) { got.Flows[2].ReduceTarget = intPointer(1) }},
		{"flow reduce antecedents", "flow_reduce", func(got *probeResponse) { got.Flows[2].ReduceAntecedents = []*int{intPointer(1)} }},
	}
	for _, test := range tests {
		t.Run(test.name, func(t *testing.T) {
			want := baseProbeResponse()
			got := baseProbeResponse()
			test.mutate(got)
			outcome, _ := compareFixture(want, got, 20)
			requireFailureClass(t, outcome, test.expectedClass)
			if outcome.FirstDifference == nil || outcome.FirstDifference.Class != test.expectedClass {
				t.Fatalf("first difference = %#v, want class %q", outcome.FirstDifference, test.expectedClass)
			}
		})
	}
}

func TestValidateSnapshotAcceptsFixture(t *testing.T) {
	if err := validateSnapshot(baseProbeResponse()); err != nil {
		t.Fatalf("base fixture must be a valid snapshot graph: %v", err)
	}
}

func TestValidateSnapshotRejectsBrokenRelations(t *testing.T) {
	tests := []struct {
		name   string
		mutate func(*probeResponse)
	}{
		{"source locals mismatch", func(got *probeResponse) { got.SourceLocals = intPointer(0) }},
		{"dangling node symbol", func(got *probeResponse) { got.Nodes[1].Symbol = intPointer(9) }},
		{"node symbol omitted from declarations", func(got *probeResponse) { got.Symbols[1].Declarations = []*nodeDescriptor{} }},
		{"local symbol export mismatch", func(got *probeResponse) { got.Symbols[1].ExportSymbol = nil }},
		{"noncanonical table owners", func(got *probeResponse) { got.Tables[1].NodeOwners = []int{} }},
		{"dangling symbol parent", func(got *probeResponse) { got.Symbols[1].Parent = intPointer(9) }},
		{"descriptor mismatch", func(got *probeResponse) { got.Nodes[0].NextContainerNode.Kind = 264 }},
		{"external node mismatch", func(got *probeResponse) { got.ExternalNodes[0].KindName = "Other" }},
		{"dangling flow antecedent", func(got *probeResponse) { got.Flows[1].Antecedent = intPointer(99) }},
		{"dangling flow slot", func(got *probeResponse) { got.Nodes[0].FlowNode = intPointer(99) }},
		{"flow slot without marker", func(got *probeResponse) { got.Nodes[0].FlowNodeSlot = false }},
		{"diagnostic file mismatch", func(got *probeResponse) { got.BindDiagnostics[0].File.Pos = 1 }},
	}
	for _, test := range tests {
		t.Run(test.name, func(t *testing.T) {
			got := baseProbeResponse()
			test.mutate(got)
			if err := validateSnapshot(got); err == nil {
				t.Fatal("expected invalid snapshot graph to be rejected")
			}
		})
	}
}

func TestCompareResponsesRetainsBoundedDiffButCountsAll(t *testing.T) {
	want := baseProbeResponse()
	got := baseProbeResponse()
	got.Nodes[0].Flags = 16
	got.Nodes[1].Pos = 2
	got.Tables[0].Entries[0].Key = "changed"
	got.Symbols[1].Name = "renamed"
	got.BindDiagnostics[0].Code = 2301
	cutoff := 2
	outcome, cfg := compareFixture(want, got, cutoff)
	if len(outcome.Differences) != cutoff {
		t.Fatalf("retained %d differences, want %d", len(outcome.Differences), cutoff)
	}
	if !outcome.DifferencesTruncated {
		t.Fatal("expected truncation flag")
	}
	if cfg.fieldCounts["nodeFlags"] != 1 || cfg.fieldCounts["nodePos"] != 1 ||
		cfg.fieldCounts["tableEntryKey"] != 1 || cfg.fieldCounts["symbolName"] != 1 ||
		cfg.fieldCounts["bindDiagnosticCode"] != 1 {
		t.Fatalf("unexpected field counts: %v", cfg.fieldCounts)
	}
	if len(cfg.classCounts) != 5 {
		t.Fatalf("expected five classified fields, got %v", cfg.classCounts)
	}
	if outcome.FirstDifference == nil || outcome.FirstDifference.Class != "node_flags" {
		t.Fatalf("unexpected first difference: %#v", outcome.FirstDifference)
	}
}
