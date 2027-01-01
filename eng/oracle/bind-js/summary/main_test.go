// Apache-2.0 modifications: focused tests for strict coverage, gap
// aggregation, and coordinator cross-checking in the JavaScript Binder oracle.
package main

import (
	"os"
	"path/filepath"
	"strings"
	"testing"
)

func testManifest() manifestData {
	samples := []manifestSample{
		{File: "0001-fourslash-a.js", Category: "fourslash", ScriptKind: "js", Source: "internal/fourslash/tests/a_test.go", OriginalName: "a.js", Bytes: 1, SHA256: strings.Repeat("a", 64)},
		{File: "0002-parser-commonjs-b.cjs", Category: "parser-commonjs", ScriptKind: "cjs", Source: "internal/parser/parser_test.go#TestCommonJSModuleIndicator", OriginalName: "b.cjs", Bytes: 2, SHA256: strings.Repeat("b", 64)},
		{File: "0003-parser-jsdoc-c.js", Category: "parser-jsdoc", ScriptKind: "js", Source: "internal/parser/parser_test.go#TestJSDoc", OriginalName: "c.js", Bytes: 3, SHA256: strings.Repeat("c", 64)},
	}
	manifest := manifestData{
		Samples:          samples,
		ByFile:           make(map[string]manifestSample, len(samples)),
		CategoryCounts:   make(map[string]int64),
		ScriptKindCounts: make(map[string]int64),
	}
	for _, sample := range samples {
		manifest.ByFile[sample.File] = sample
		manifest.TotalBytes += sample.Bytes
		manifest.CategoryCounts[sample.Category]++
		manifest.ScriptKindCounts[sample.ScriptKind]++
	}
	return manifest
}

func testOutcomes() []fileOutcome {
	csOK := probeSummary{Status: "ok", ScriptKind: 1, SourceSymbolCount: 1, NodeCount: 3, TableCount: 1, FlowCount: 1, FlowSlotCount: 2}
	csMismatch := probeSummary{Status: "ok", ScriptKind: 1, SourceSymbolCount: 2, NodeCount: 5, TableCount: 2, FlowCount: 2, FlowSlotCount: 3}
	csError := probeSummary{Status: "error", ErrorClass: "csharp_not_supported", ErrorStage: "parse", ErrorType: "System.NotSupportedException", Message: "unsupported slice"}
	first := fieldDiff{Class: "node_kind", Field: "nodeKind", Path: "/nodes/0/kind", Go: "10", CSharp: "9"}
	return []fileOutcome{
		{
			SchemaVersion: 1, ID: 1, Group: "parse-js", Path: "0001-fourslash-a.js", Status: "pass", Passed: true,
			FailureClasses: []string{}, Differences: []fieldDiff{},
			Go:     probeSummary{Status: "ok", ScriptKind: 1, SourceSymbolCount: 1, NodeCount: 3, TableCount: 1, FlowCount: 1, FlowSlotCount: 2},
			CSharp: &csOK, rawLine: []byte("{\"id\":1,\"status\":\"pass\"}"),
		},
		{
			SchemaVersion: 1, ID: 2, Group: "parse-js", Path: "0002-parser-commonjs-b.cjs", Status: "mismatch", Passed: false,
			FailureClasses: []string{"node_kind", "node_flags"}, FirstDifference: &first,
			Differences: []fieldDiff{first, {Class: "node_flags", Field: "nodeFlags", Path: "/nodes/0/flags", Go: "2", CSharp: "0"}},
			Go:          probeSummary{Status: "ok", ScriptKind: 1, SourceSymbolCount: 2, NodeCount: 5, TableCount: 2, FlowCount: 2, FlowSlotCount: 3},
			CSharp:      &csMismatch, rawLine: []byte("{\"id\":2,\"status\":\"mismatch\"}"),
		},
		{
			SchemaVersion: 1, ID: 3, Group: "parse-js", Path: "0003-parser-jsdoc-c.js", Status: "probe_failure", Passed: false,
			FailureClasses: []string{"csharp_not_supported"}, Differences: []fieldDiff{},
			Go:     probeSummary{Status: "ok", ScriptKind: 1, SourceSymbolCount: 1, NodeCount: 2, TableCount: 1, FlowCount: 1, FlowSlotCount: 1},
			CSharp: &csError, rawLine: []byte("{\"id\":3,\"status\":\"probe_failure\"}"),
		},
	}
}

func TestBuildReportAggregatesStrictGaps(t *testing.T) {
	report, failures, err := buildReport(testManifest(), testOutcomes(), false)
	if err != nil {
		t.Fatalf("buildReport returned error: %v", err)
	}
	if report.Totals.Files != 3 || report.Totals.Passed != 1 || report.Totals.Mismatched != 1 || report.Totals.ProbeFailures != 1 || report.Totals.Failed != 2 {
		t.Fatalf("unexpected totals: %+v", report.Totals)
	}
	if report.Totals.SourceSymbols != 4 || report.Totals.Nodes != 10 || report.Totals.Tables != 4 {
		t.Fatalf("unexpected metric totals: %+v", report.Totals)
	}
	if report.Totals.GoSucceeded != 3 || report.Totals.CSharpSucceeded != 2 || report.Totals.ProbeErrors != 1 {
		t.Fatalf("unexpected completion totals: %+v", report.Totals)
	}
	if !report.Coverage.Complete || report.Coverage.MatchedSamples != 3 || report.Coverage.MissingSamples != 0 {
		t.Fatalf("unexpected coverage: %+v", report.Coverage)
	}
	if report.FailureClasses["node_kind"] != 1 || report.FailureClasses["node_flags"] != 1 || report.FailureClasses["csharp_not_supported"] != 1 {
		t.Fatalf("unexpected failure classes: %+v", report.FailureClasses)
	}
	if report.FirstDifferenceFields["nodeKind"] != 1 || report.FirstDifferenceClasses["node_kind"] != 1 {
		t.Fatalf("unexpected first difference counts: %+v %+v", report.FirstDifferenceFields, report.FirstDifferenceClasses)
	}
	if report.ProbeErrorClasses["csharp_not_supported"] != 1 || report.ProbeErrorStages["parse"] != 1 {
		t.Fatalf("unexpected probe error counts: %+v %+v", report.ProbeErrorClasses, report.ProbeErrorStages)
	}
	if len(report.Gaps) != 2 || report.Gaps[0].Path != "0002-parser-commonjs-b.cjs" || report.Gaps[1].Status != "probe_failure" {
		t.Fatalf("unexpected gap items: %+v", report.Gaps)
	}
	if len(failures) != 2 || string(failures[0]) != "{\"id\":2,\"status\":\"mismatch\"}" || string(failures[1]) != "{\"id\":3,\"status\":\"probe_failure\"}" {
		t.Fatalf("unexpected failures JSONL: %q", failures)
	}
	if len(report.ByCategory) != 3 || report.ByCategory[0].Name != "fourslash" || report.ByCategory[1].Name != "parser-commonjs" || report.ByCategory[2].Name != "parser-jsdoc" {
		t.Fatalf("unexpected category ordering: %+v", report.ByCategory)
	}
	if report.ByCategory[1].Failed != 1 || report.ByCategory[2].ProbeFailures != 1 {
		t.Fatalf("unexpected category totals: %+v", report.ByCategory)
	}
}

func TestBuildReportRequiresCompleteCoverageByDefault(t *testing.T) {
	outcomes := testOutcomes()[:1]
	if _, _, err := buildReport(testManifest(), outcomes, false); err == nil {
		t.Fatal("expected missing samples to fail strict coverage")
	}
	report, _, err := buildReport(testManifest(), outcomes, true)
	if err != nil {
		t.Fatalf("partial report should be allowed explicitly: %v", err)
	}
	if report.Coverage.Complete || report.Coverage.MissingSamples != 2 {
		t.Fatalf("unexpected partial coverage: %+v", report.Coverage)
	}
}

func TestBuildReportRejectsDuplicateUnknownAndInconsistentRecords(t *testing.T) {
	manifest := testManifest()
	outcomes := testOutcomes()
	outcomes[1].Path = outcomes[0].Path
	if _, _, err := buildReport(manifest, outcomes, false); err == nil || !strings.Contains(err.Error(), "duplicates manifest file") {
		t.Fatalf("expected duplicate path rejection, got %v", err)
	}
	outcomes = testOutcomes()
	outcomes[1].Path = "unknown.js"
	if _, _, err := buildReport(manifest, outcomes, false); err == nil || !strings.Contains(err.Error(), "outside the manifest") {
		t.Fatalf("expected unknown path rejection, got %v", err)
	}
	outcomes = testOutcomes()
	outcomes[0].FailureClasses = []string{"node_kind"}
	if _, _, err := buildReport(manifest, outcomes, false); err == nil || !strings.Contains(err.Error(), "pass record") {
		t.Fatalf("expected false pass rejection, got %v", err)
	}
}

func TestValidateCoordinatorSummaryDetectsMismatch(t *testing.T) {
	report, _, err := buildReport(testManifest(), testOutcomes(), false)
	if err != nil {
		t.Fatal(err)
	}
	summary := coordinatorSummary{
		SchemaVersion: 1, Mode: "compare", Files: 3, Passed: 1, Mismatched: 1, ProbeFailures: 1, Failed: 2,
		ProbeErrors: 1, GoSucceeded: 3, CSharpSucceeded: 2, SourceSymbols: 4, Nodes: 10, Tables: 4,
		Flows: 4, FlowSlots: 6,
		FailureClasses: map[string]int64{"node_kind": 1, "node_flags": 1, "csharp_not_supported": 1},
	}
	if err := validateCoordinatorSummary(report, summary); err != nil {
		t.Fatalf("matching coordinator summary rejected: %v", err)
	}
	summary.Nodes = 11
	if err := validateCoordinatorSummary(report, summary); err == nil || !strings.Contains(err.Error(), "nodes") {
		t.Fatalf("expected node count mismatch, got %v", err)
	}
}

func TestReadManifestCanonicalizesOrderAndRejectsMalformedRows(t *testing.T) {
	directory := t.TempDir()
	rowA := "0001-a.js\tfourslash\tjs\tinternal/fourslash/tests/a_test.go\ta.js\t1\t" + strings.Repeat("a", 64)
	rowB := "0002-b.jsx\tfourslash\tjsx\tinternal/fourslash/tests/b_test.go\tb.jsx\t2\t" + strings.Repeat("b", 64)
	firstPath := filepath.Join(directory, "first.tsv")
	secondPath := filepath.Join(directory, "second.tsv")
	if err := os.WriteFile(firstPath, []byte(manifestHeader+"\n"+rowA+"\n"+rowB+"\n"), 0o644); err != nil {
		t.Fatal(err)
	}
	if err := os.WriteFile(secondPath, []byte(manifestHeader+"\n"+rowB+"\n"+rowA+"\n"), 0o644); err != nil {
		t.Fatal(err)
	}
	first, err := readManifest(firstPath)
	if err != nil {
		t.Fatal(err)
	}
	second, err := readManifest(secondPath)
	if err != nil {
		t.Fatal(err)
	}
	if first.CanonicalSHA256 != second.CanonicalSHA256 || first.TotalBytes != 3 || len(first.Samples) != 2 {
		t.Fatalf("canonical manifest mismatch: %+v %+v", first, second)
	}
	badPath := filepath.Join(directory, "bad.tsv")
	if err := os.WriteFile(badPath, []byte(manifestHeader+"\n"+rowA+"\textra\n"), 0o644); err != nil {
		t.Fatal(err)
	}
	if _, err := readManifest(badPath); err == nil {
		t.Fatal("expected malformed manifest row to fail")
	}
	lock := lockDocument{
		SchemaVersion: 1, SampleCount: 2, TotalBytes: 3, CanonicalManifestSHA256: first.CanonicalSHA256,
		Source:         lockSource{Repository: "microsoft/TypeScript", Tag: "v7.1.2", Commit: "commit"},
		CategoryCounts: map[string]int64{"fourslash": 2}, ScriptKindCounts: map[string]int64{"js": 1, "jsx": 1},
	}
	if _, err := validateLock(lock, first); err != nil {
		t.Fatalf("valid lock rejected: %v", err)
	}
	lock.SampleCount = 3
	if _, err := validateLock(lock, first); err == nil {
		t.Fatal("expected altered lock count to fail")
	}
}
