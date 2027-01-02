// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Unit tests for grouping, detailed diagnostic comparison, and incomplete-input
// rejection. They never load either locked project.

package main

import (
	"encoding/json"
	"strings"
	"testing"
)

func TestZeroDiagnosticsAreMatchedAndPresent(t *testing.T) {
	goValue, csharpValue := baseReports()
	comparison, err := compareReports(goValue, csharpValue)
	if err != nil {
		t.Fatal(err)
	}
	if !comparison.ObservationComplete || !comparison.Matched || comparison.Outcome != "checkedMatched" {
		t.Fatalf("unexpected outcome: %+v", comparison)
	}
	if comparison.Totals != (groupCounts{CheckedMatched: 2}) {
		t.Fatalf("totals = %+v", comparison.Totals)
	}
	for _, corpus := range comparison.Corpora {
		if len(corpus.CheckedMatched) != 1 || corpus.CheckedMatched[0].File != "<ROOT>/src/index.ts" {
			t.Fatalf("%s checkedMatched = %+v", corpus.Label, corpus.CheckedMatched)
		}
		entry := corpus.CheckedMatched[0]
		if entry.GoDiagnosticCount != 0 || entry.CsharpDiagnosticCount != 0 ||
			entry.GoDiagnostics == nil || entry.CsharpDiagnostics == nil ||
			len(entry.GoDiagnostics) != 0 || len(entry.CsharpDiagnostics) != 0 {
			t.Fatalf("%s zero-diagnostic entry did not retain both arrays: %+v", corpus.Label, entry)
		}
	}
	encoded, err := json.Marshal(comparison.Corpora[0].CheckedMatched[0])
	if err != nil {
		t.Fatal(err)
	}
	if !strings.Contains(string(encoded), `"goDiagnostics":[]`) || !strings.Contains(string(encoded), `"csharpDiagnostics":[]`) {
		t.Fatalf("zero-diagnostic entry encoded without empty diagnostic arrays: %s", encoded)
	}
}

func TestDetailedDiagnosticMatchAndDifferences(t *testing.T) {
	goValue, csharpValue := baseReportsWithDiagnostic(fullDiagnostic(), fullDiagnostic())
	comparison, err := compareReports(goValue, csharpValue)
	if err != nil {
		t.Fatal(err)
	}
	if comparison.Outcome != "checkedMatched" || !comparison.Matched {
		t.Fatalf("identical diagnostics did not match: %+v", comparison)
	}

	_, csharpValue = baseReportsWithDiagnostic(fullDiagnostic(), fullDiagnostic())
	csharpValue.Corpora[0].SourceCheckSweep.Files[0].Diagnostics[0].Message = "different message"
	comparison, err = compareReports(goValue, csharpValue)
	if err != nil {
		t.Fatal(err)
	}
	if comparison.Outcome != "checkedDifferent" || comparison.Matched || !comparison.ObservationComplete {
		t.Fatalf("message difference was not reported as checkedDifferent: %+v", comparison)
	}
	entry := comparison.Corpora[0].CheckedDifferent[0]
	if entry.GoDiagnosticCount != 1 || entry.CsharpDiagnosticCount != 1 ||
		len(entry.GoDiagnostics) != 1 || len(entry.CsharpDiagnostics) != 1 {
		t.Fatalf("difference entry did not keep full diagnostics: %+v", entry)
	}
	if len(entry.Differences) != 1 || entry.Differences[0].Field != "message" {
		t.Fatalf("differences = %+v", entry.Differences)
	}
	if comparison.Corpora[0].Outcome != "checkedDifferent" || comparison.Corpora[1].Outcome != "checkedMatched" {
		t.Fatalf("corpus outcomes = %s, %s", comparison.Corpora[0].Outcome, comparison.Corpora[1].Outcome)
	}

	_, csharpValue = baseReportsWithDiagnostic(fullDiagnostic(), fullDiagnostic())
	csharpValue.Corpora[0].SourceCheckSweep.Files[0].Diagnostics[0].RelatedInformation[0].Pos = 4
	csharpValue.Corpora[0].SourceCheckSweep.Files[0].Diagnostics[0].RelatedInformation[0].Len = 5
	csharpValue.Corpora[0].SourceCheckSweep.Files[0].Diagnostics[0].MessageArgs = []string{"number", "boolean"}
	comparison, err = compareReports(goValue, csharpValue)
	if err != nil {
		t.Fatal(err)
	}
	entry = comparison.Corpora[0].CheckedDifferent[0]
	fields := map[string]bool{}
	for _, difference := range entry.Differences {
		fields[difference.Field] = true
	}
	if !fields["messageArgs"] || !fields["relatedInformation[0].pos"] {
		t.Fatalf("nested/argument differences missing: %+v", entry.Differences)
	}
}

func TestAllFourGroups(t *testing.T) {
	goValue, csharpValue := baseReports()
	goValue.Corpora[0].FileStats.CheckedFiles = 4
	goValue.Corpora[0].FileStats.CheckedNonDeclarationFiles = 4
	goValue.Corpora[0].CheckedFiles = []string{
		"<ROOT>/a.ts",
		"<ROOT>/b.ts",
		"<ROOT>/c.ts",
		"<ROOT>/d.ts",
	}
	goValue.Corpora[0].CheckedNonDeclarationFiles = []string{
		"<ROOT>/a.ts",
		"<ROOT>/b.ts",
		"<ROOT>/c.ts",
		"<ROOT>/d.ts",
	}
	differentGo := fullDiagnosticWithFile("<ROOT>/b.ts", "go message")
	goValue.Corpora[0].Diagnostics = []diagnosticObservation{differentGo}
	goValue.Corpora[0].DiagnosticCount = 1
	csharpValue.Corpora[0].SemanticComplete = false
	csharpValue.Corpora[0].Outcome = "unexpected_error"
	csharpValue.Corpora[0].SourceCheckSweep = &csharpSweep{
		Completed:                false,
		TotalNonDeclarationFiles: 4,
		AttemptedFiles:           4,
		CheckedFiles:             2,
		UnsupportedFiles:         1,
		UnexpectedFailureFiles:   1,
		TotalDiagnostics:         1,
		Files: []csharpFile{
			{File: "<ROOT>/a.ts", Status: "checked", Diagnostics: []diagnosticObservation{}},
			{
				File:            "<ROOT>/b.ts",
				Status:          "checked",
				DiagnosticCount: 1,
				Diagnostics:     []diagnosticObservation{fullDiagnosticWithFile("<ROOT>/b.ts", "different")},
			},
			{
				File:           "<ROOT>/c.ts",
				Status:         "unsupported",
				Classification: "unsupported_source_check",
				Branch:         "missing slice",
				Diagnostics:    []diagnosticObservation{},
			},
			{
				File:           "<ROOT>/d.ts",
				Status:         "unexpected_error",
				Classification: "unexpected_exception",
				Branch:         "boom",
				Diagnostics:    []diagnosticObservation{},
			},
		},
	}

	comparison, err := compareReports(goValue, csharpValue)
	if err != nil {
		t.Fatal(err)
	}
	vue := comparison.Corpora[0]
	if vue.Counts != (groupCounts{CheckedMatched: 1, CheckedDifferent: 1, Unsupported: 1, Unexpected: 1}) {
		t.Fatalf("counts = %+v", vue.Counts)
	}
	if vue.ObservationComplete || vue.Matched || vue.Outcome != "unexpected" {
		t.Fatalf("incomplete corpus reported complete: %+v", vue)
	}
	if vue.CheckedMatched[0].File != "<ROOT>/a.ts" || vue.CheckedDifferent[0].File != "<ROOT>/b.ts" ||
		vue.Unsupported[0].File != "<ROOT>/c.ts" || vue.Unexpected[0].File != "<ROOT>/d.ts" {
		t.Fatalf("group membership is wrong: %+v", vue)
	}
	if comparison.Outcome != "unexpected" || comparison.ObservationComplete || comparison.Matched {
		t.Fatalf("overall incomplete report misreported: %+v", comparison)
	}
}

func TestUnsupportedWithoutUnexpectedIsStillIncomplete(t *testing.T) {
	goValue, csharpValue := baseReports()
	csharpValue.Corpora[0].SemanticComplete = false
	csharpValue.Corpora[0].Outcome = "unsupported"
	csharpValue.Corpora[0].SourceCheckSweep.Completed = false
	csharpValue.Corpora[0].SourceCheckSweep.CheckedFiles = 0
	csharpValue.Corpora[0].SourceCheckSweep.UnsupportedFiles = 1
	csharpValue.Corpora[0].SourceCheckSweep.Files[0].Status = "unsupported"
	csharpValue.Corpora[0].SourceCheckSweep.Files[0].Classification = "unsupported_source_check"
	comparison, err := compareReports(goValue, csharpValue)
	if err != nil {
		t.Fatal(err)
	}
	if comparison.Corpora[0].Outcome != "unsupported" || comparison.Corpora[0].ObservationComplete || comparison.Matched {
		t.Fatalf("unsupported was reported complete: %+v", comparison.Corpora[0])
	}
	if comparison.Outcome != "unsupported" || comparison.ObservationComplete || comparison.Matched {
		t.Fatalf("overall unsupported was reported complete: %+v", comparison)
	}
	if comparison.Corpora[0].Unsupported[0].GoDiagnosticCount != 0 || comparison.Corpora[0].Unsupported[0].GoDiagnostics == nil {
		t.Fatalf("unsupported entry lost corresponding Go diagnostics: %+v", comparison.Corpora[0].Unsupported[0])
	}
}

func TestMissingFileAndGoFailureAreUnexpected(t *testing.T) {
	goValue, csharpValue := baseReports()
	goValue.Corpora[0].CheckedFiles = []string{"<ROOT>/a.ts", "<ROOT>/src/index.ts"}
	goValue.Corpora[0].FileStats.CheckedFiles = 2
	goValue.Corpora[0].CheckedNonDeclarationFiles = []string{"<ROOT>/a.ts", "<ROOT>/src/index.ts"}
	goValue.Corpora[0].FileStats.CheckedNonDeclarationFiles = 2
	comparison, err := compareReports(goValue, csharpValue)
	if err != nil {
		t.Fatal(err)
	}
	if comparison.Corpora[0].Counts.Unexpected != 1 || comparison.Corpora[0].Outcome != "unexpected" {
		t.Fatalf("missing Go checked file was skipped: %+v", comparison.Corpora[0])
	}
	missing := comparison.Corpora[0].Unexpected[0]
	if missing.File != "<ROOT>/a.ts" || missing.Reason != "go_checked_file_missing_from_csharp_files" {
		t.Fatalf("missing file entry = %+v", missing)
	}

	goValue, csharpValue = baseReports()
	goValue.Corpora[0].OK = false
	goValue.Corpora[0].ErrorKind = "go_timeout"
	goValue.Corpora[0].Error = "timed out"
	goValue.Corpora[0].CheckedFiles = []string{}
	goValue.Corpora[0].CheckedNonDeclarationFiles = []string{}
	goValue.Corpora[0].FileStats.CheckedFiles = 0
	goValue.Corpora[0].FileStats.CheckedNonDeclarationFiles = 0
	goValue.Corpora[0].Diagnostics = []diagnosticObservation{}
	goValue.Corpora[0].DiagnosticCount = 0
	comparison, err = compareReports(goValue, csharpValue)
	if err != nil {
		t.Fatal(err)
	}
	if comparison.Corpora[0].Outcome != "unexpected" || comparison.Corpora[0].ObservationComplete ||
		len(comparison.Corpora[0].Unexpected) != 1 {
		t.Fatalf("Go failure was not retained as unexpected: %+v", comparison.Corpora[0])
	}
}

func TestGoCheckedDeclarationFilesAreOutsideCsharpSweepScope(t *testing.T) {
	goValue, csharpValue := baseReports()
	goValue.Corpora[0].CheckedFiles = []string{"<ROOT>/lib.d.ts", "<ROOT>/src/index.ts"}
	goValue.Corpora[0].FileStats.CheckedFiles = 2
	declarationDiagnostic := fullDiagnosticWithFile("<ROOT>/lib.d.ts", "declaration diagnostic")
	goValue.Corpora[0].Diagnostics = []diagnosticObservation{declarationDiagnostic}
	goValue.Corpora[0].DiagnosticCount = 1
	comparison, err := compareReports(goValue, csharpValue)
	if err != nil {
		t.Fatal(err)
	}
	vue := comparison.Corpora[0]
	if !vue.Matched || vue.Outcome != "checkedMatched" || vue.Counts.Unexpected != 0 {
		t.Fatalf("declaration-only checked file polluted C# checked-file scope: %+v", vue)
	}
	if vue.GoCheckedDeclarationFileCount != 1 || vue.GoCheckedDeclarationDiagnosticCount != 1 {
		t.Fatalf("excluded declaration scope was not reported: %+v", vue)
	}
}

func TestSummaryReportCannotBeComparedAndBadDetailIsRejected(t *testing.T) {
	goValue, csharpValue := baseReports()
	csharpValue.Corpora[0].SourceCheckSweep.Files = nil
	if _, err := compareReports(goValue, csharpValue); err == nil {
		t.Fatal("missing full-report files array was accepted")
	}

	goValue, csharpValue = baseReports()
	csharpValue.Corpora[0].SourceCheckSweep.Files[0].Diagnostics = []diagnosticObservation{{File: "<ROOT>/src/index.ts", Len: 1}}
	csharpValue.Corpora[0].SourceCheckSweep.Files[0].DiagnosticCount = 1
	csharpValue.Corpora[0].SourceCheckSweep.TotalDiagnostics = 1
	if _, err := compareReports(goValue, csharpValue); err == nil {
		t.Fatal("malformed diagnostic detail arrays were accepted")
	}
}

func baseReports() (goReport, csharpReport) {
	labels := []string{"vue", "hono"}
	goValue := goReport{
		SchemaVersion: 1,
		Kind:          goReportKind,
		Upstream:      upstreamIdentity{Version: upstreamVersion, Commit: upstreamCommit},
		Measurement: goMeasurement{
			Language:       "go",
			RunsPerProject: 1,
			FullProgram:    true,
			SingleThreaded: true,
			PositionUnit:   "utf8-byte-offset",
			TextRange:      "half-open",
		},
	}
	csharpValue := csharpReport{
		SchemaVersion: 1,
		Kind:          csharpKind,
		Upstream:      upstreamIdentity{Version: upstreamVersion, Commit: upstreamCommit},
		Measurement: csharpMeasurement{
			Language:    "csharp",
			Runtime:     "net11.0",
			Mode:        "fixed-locked-projects",
			FullProgram: true,
		},
	}
	for _, label := range labels {
		goValue.Corpora = append(goValue.Corpora, goCorpus{
			Label:                      label,
			ConfigSha256:               "config-" + label,
			OK:                         true,
			FileStats:                  fileStats{CheckedFiles: 1, CheckedNonDeclarationFiles: 1},
			CheckedFiles:               []string{"<ROOT>/src/index.ts"},
			CheckedNonDeclarationFiles: []string{"<ROOT>/src/index.ts"},
			Diagnostics:                []diagnosticObservation{},
			DiagnosticCount:            0,
		})
		csharpValue.Corpora = append(csharpValue.Corpora, csharpCorpus{
			Label:            label,
			ConfigSha256:     "config-" + label,
			Outcome:          "checked",
			SemanticComplete: true,
			SourceCheckSweep: &csharpSweep{
				Completed:                true,
				TotalNonDeclarationFiles: 1,
				AttemptedFiles:           1,
				CheckedFiles:             1,
				Files: []csharpFile{{
					File:        "<ROOT>/src/index.ts",
					Status:      "checked",
					Diagnostics: []diagnosticObservation{},
				}},
			},
		})
	}
	return goValue, csharpValue
}

func baseReportsWithDiagnostic(goDiagnostic diagnosticObservation, csharpDiagnostic diagnosticObservation) (goReport, csharpReport) {
	goValue, csharpValue := baseReports()
	goValue.Corpora[0].Diagnostics = []diagnosticObservation{goDiagnostic}
	goValue.Corpora[0].DiagnosticCount = 1
	csharpValue.Corpora[0].SourceCheckSweep.Files[0].Diagnostics = []diagnosticObservation{csharpDiagnostic}
	csharpValue.Corpora[0].SourceCheckSweep.Files[0].DiagnosticCount = 1
	csharpValue.Corpora[0].SourceCheckSweep.TotalDiagnostics = 1
	return goValue, csharpValue
}

func fullDiagnostic() diagnosticObservation {
	return fullDiagnosticWithFile("<ROOT>/src/index.ts", "Type 'number' is not assignable to type 'string'.")
}

func fullDiagnosticWithFile(file string, message string) diagnosticObservation {
	return diagnosticObservation{
		File:         file,
		Pos:          10,
		End:          14,
		Len:          4,
		Code:         2322,
		Category:     1,
		Source:       "",
		Message:      message,
		MessageText:  "",
		MessageKey:   "Type_0_is_not_assignable_to_type_1",
		MessageArgs:  []string{"number", "string"},
		MessageChain: []diagnosticObservation{},
		RelatedInformation: []diagnosticObservation{{
			File:               file,
			Pos:                5,
			End:                9,
			Len:                4,
			Code:               2322,
			Category:           1,
			Source:             "",
			Message:            "declared here",
			MessageText:        "",
			MessageKey:         "declared_here",
			MessageArgs:        []string{},
			MessageChain:       []diagnosticObservation{},
			RelatedInformation: []diagnosticObservation{},
		}},
		ReportsUnnecessary: true,
		ReportsDeprecated:  false,
		SkippedOnNoEmit:    false,
		RepopulateInfo: &repopulateDiagnosticObservation{
			Kind:            1,
			ModuleReference: "<ROOT>/src/index.ts",
			Mode:            2,
			PackageName:     "pkg",
		},
	}
}
