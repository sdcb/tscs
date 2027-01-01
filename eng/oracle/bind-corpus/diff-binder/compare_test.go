// Apache-2.0 modifications: focused regression tests for Binder snapshot
// difference classification, retention limits, and aggregate counters.
// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/binder/binder.go.
package main

import "testing"

func intPointer(value int) *int {
	return &value
}

func baseProbeResponse() *probeResponse {
	return &probeResponse{
		ID:            1,
		OK:            true,
		ScriptKind:    3,
		SymbolCount:   2,
		GlobalExports: intPointer(0),
		Nodes: []nodeRecord{
			{
				Ordinal:         0,
				Depth:           0,
				ChildIndex:      0,
				Kind:            308,
				KindName:        "SourceFile",
				Pos:             0,
				End:             12,
				Flags:           8,
				DeclarationSlot: true,
				Symbol:          intPointer(0),
				Locals:          intPointer(0),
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
				ID:           0,
				OwnerKind:    "global-exports",
				OwnerOrdinal: intPointer(0),
				OwnerSymbol:  nil,
				Entries: []tableEntryRecord{
					{Key: "value", Symbol: intPointer(1)},
				},
			},
			{
				ID:           1,
				OwnerKind:    "locals",
				OwnerOrdinal: nil,
				OwnerSymbol:  intPointer(0),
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
				Declarations: []*nodeDescriptor{{NodeOrdinal: intPointer(0), Kind: 308, KindName: "SourceFile", Pos: 0, End: 12}},
				Members:      intPointer(0),
				Exports:      intPointer(1),
			},
			{
				ID:               1,
				Flags:            4,
				Name:             "value",
				Declarations:     []*nodeDescriptor{{NodeOrdinal: intPointer(1), Kind: 263, KindName: "VariableDeclaration", Pos: 0, End: 6}},
				ValueDeclaration: &nodeDescriptor{NodeOrdinal: intPointer(1), Kind: 263, KindName: "VariableDeclaration", Pos: 0, End: 6},
				Parent:           intPointer(0),
				ExportSymbol:     intPointer(1),
			},
		},
		BindDiagnostics: []diagnosticRecord{
			{
				Code:        2300,
				Pos:         0,
				End:         5,
				Category:    1,
				Source:      "ts",
				MessageKey:  "ts_diag",
				Message:     "Duplicate identifier",
				MessageArgs: []string{"value"},
				MessageChain: []diagnosticRecord{
					{Code: 2300, Pos: 0, End: 5, Category: 1, Source: "ts", MessageKey: "ts_diag", Message: "Duplicate identifier", MessageArgs: []string{"value"}},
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
		{"diagnostic args", "diagnostic_args", func(got *probeResponse) { got.BindDiagnostics[0].MessageArgs[0] = "other" }},
		{"diagnostic chain", "diagnostic_chain_diagnostic_key", func(got *probeResponse) { got.BindDiagnostics[0].MessageChain[0].MessageKey = "other" }},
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
