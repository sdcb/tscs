// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Compares isolated per-node Go and C# module-check observations. A matching
// node is not a complete program check; unsupported nodes and diagnostic
// mismatches remain explicit first-class outcomes.

package main

import (
	"encoding/json"
	"errors"
	"flag"
	"fmt"
	"os"
	"reflect"
	"slices"
	"sort"
	"strings"
)

const (
	schemaVersion    = 1
	comparisonKind   = "tscs-module-check-comparison"
	goReportKind     = "tscs-module-check-go-observation"
	csharpReportKind = "tscs-module-check-csharp-observation"
	upstreamVersion  = "7.1.2"
	upstreamCommit   = "715a8bf8d11b6ffac48be74167ea8caefa09e7a7"
)

var nodeKindNames = []string{
	"ImportDeclaration",
	"JSImportDeclaration",
	"ExportDeclaration",
	"ExportAssignment",
}

type upstreamIdentity struct {
	Version string `json:"version"`
	Commit  string `json:"commit"`
}

type measurementIdentity struct {
	Language                   string   `json:"language"`
	FullProgram                bool     `json:"fullProgram"`
	ProgramComplete            bool     `json:"programComplete"`
	PerNodeIsolatedDiagnostics bool     `json:"perNodeIsolatedDiagnostics"`
	Scope                      string   `json:"scope"`
	PositionUnit               string   `json:"positionUnit"`
	TextRange                  string   `json:"textRange"`
	NodeKinds                  []string `json:"nodeKinds"`
	EntryPoints                []string `json:"entryPoints"`
}

type observationReport struct {
	SchemaVersion int                 `json:"schemaVersion"`
	Kind          string              `json:"kind"`
	Upstream      upstreamIdentity    `json:"upstream"`
	Measurement   measurementIdentity `json:"measurement"`
	Corpora       []corpusObservation `json:"corpora"`
}

type corpusObservation struct {
	Label            string              `json:"label"`
	ConfigSha256     string              `json:"configSha256"`
	ProgramFileCount int                 `json:"programFileCount"`
	NodeCount        int                 `json:"nodeCount"`
	Nodes            []nodeObservation   `json:"nodes"`
	Failure          *failureObservation `json:"failure"`
}

type nodeObservation struct {
	Ordinal     int                     `json:"ordinal"`
	File        string                  `json:"file"`
	Pos         int                     `json:"pos"`
	End         int                     `json:"end"`
	Kind        int                     `json:"kind"`
	KindName    string                  `json:"kindName"`
	Method      string                  `json:"method"`
	Status      string                  `json:"status"`
	Diagnostics []diagnosticObservation `json:"diagnostics"`
	Failure     *failureObservation     `json:"failure"`
}

type diagnosticObservation struct {
	File               string                  `json:"file"`
	Pos                int                     `json:"pos"`
	End                int                     `json:"end"`
	Len                int                     `json:"len"`
	Code               int                     `json:"code"`
	Category           int                     `json:"category"`
	Source             string                  `json:"source"`
	MessageKey         string                  `json:"messageKey"`
	MessageArgs        []string                `json:"messageArgs"`
	MessageChain       []diagnosticObservation `json:"messageChain"`
	RelatedInformation []diagnosticObservation `json:"relatedInformation"`
	ReportsUnnecessary bool                    `json:"reportsUnnecessary"`
	ReportsDeprecated  bool                    `json:"reportsDeprecated"`
	SkippedOnNoEmit    bool                    `json:"skippedOnNoEmit"`
}

type failureObservation struct {
	Stage          string `json:"stage"`
	Classification string `json:"classification"`
	ExceptionType  string `json:"exceptionType"`
	Method         string `json:"method"`
	SourceFile     string `json:"sourceFile"`
	Line           *int   `json:"line"`
	Message        string `json:"message"`
}

type comparisonMeasurement struct {
	Scope                      string   `json:"scope"`
	FullProgram                bool     `json:"fullProgram"`
	ProgramComplete            bool     `json:"programComplete"`
	PerNodeIsolatedDiagnostics bool     `json:"perNodeIsolatedDiagnostics"`
	ComparisonPerformed        bool     `json:"comparisonPerformed"`
	PositionUnit               string   `json:"positionUnit"`
	TextRange                  string   `json:"textRange"`
	NodeKinds                  []string `json:"nodeKinds"`
	Outcomes                   []string `json:"outcomes"`
}

type comparisonReport struct {
	SchemaVersion int                   `json:"schemaVersion"`
	Kind          string                `json:"kind"`
	Upstream      upstreamIdentity      `json:"upstream"`
	Measurement   comparisonMeasurement `json:"measurement"`
	Corpora       []comparisonCorpus    `json:"corpora"`
}

type comparisonCorpus struct {
	Label            string           `json:"label"`
	ConfigSha256     string           `json:"configSha256"`
	ProgramFileCount int              `json:"programFileCount"`
	NodeCount        int              `json:"nodeCount"`
	Outcomes         outcomeCounts    `json:"outcomes"`
	ByKind           []kindOutcomes   `json:"byKind"`
	ByMethod         []methodOutcomes `json:"byMethod"`
	FirstBlocker     *blockerSummary  `json:"firstBlocker"`
	FirstUnsupported *blockerSummary  `json:"firstUnsupported"`
	FirstMismatch    *blockerSummary  `json:"firstMismatch"`
	Blockers         []blockerGroup   `json:"blockers"`
	Nodes            []nodeComparison `json:"nodes,omitempty"`
}

type outcomeCounts struct {
	Total           int `json:"total"`
	Matched         int `json:"matched"`
	Mismatch        int `json:"mismatch"`
	Unsupported     int `json:"unsupported"`
	UnexpectedError int `json:"unexpectedError"`
}

type kindOutcomes struct {
	Kind string `json:"kind"`
	outcomeCounts
}

type methodOutcomes struct {
	Method string `json:"method"`
	outcomeCounts
}

type nodeComparison struct {
	Ordinal               int                     `json:"ordinal"`
	File                  string                  `json:"file"`
	Pos                   int                     `json:"pos"`
	End                   int                     `json:"end"`
	Kind                  int                     `json:"kind"`
	KindName              string                  `json:"kindName"`
	EntryPoint            string                  `json:"entryPoint"`
	Outcome               string                  `json:"outcome"`
	CsharpDiagnosticCount int                     `json:"csharpDiagnosticCount"`
	GoDiagnosticCount     int                     `json:"goDiagnosticCount"`
	Difference            string                  `json:"difference,omitempty"`
	CsharpFailure         *failureObservation     `json:"csharpFailure,omitempty"`
	GoFailure             *failureObservation     `json:"goFailure,omitempty"`
	CsharpDiagnostics     []diagnosticObservation `json:"csharpDiagnostics"`
	GoDiagnostics         []diagnosticObservation `json:"goDiagnostics"`
}

type blockerSummary struct {
	Ordinal        int    `json:"ordinal"`
	File           string `json:"file"`
	Pos            int    `json:"pos"`
	End            int    `json:"end"`
	KindName       string `json:"kindName"`
	EntryPoint     string `json:"entryPoint"`
	Outcome        string `json:"outcome"`
	Classification string `json:"classification"`
	SourceMethod   string `json:"sourceMethod,omitempty"`
	SourceFile     string `json:"sourceFile,omitempty"`
	Line           *int   `json:"line,omitempty"`
	Message        string `json:"message,omitempty"`
	Difference     string `json:"difference,omitempty"`
}

type blockerGroup struct {
	Outcome        string `json:"outcome"`
	Classification string `json:"classification"`
	SourceMethod   string `json:"sourceMethod,omitempty"`
	SourceFile     string `json:"sourceFile,omitempty"`
	Line           *int   `json:"line,omitempty"`
	Message        string `json:"message,omitempty"`
	Difference     string `json:"difference,omitempty"`
	Count          int    `json:"count"`
	SampleOrdinal  int    `json:"sampleOrdinal"`
	SampleFile     string `json:"sampleFile"`
	SamplePos      int    `json:"samplePos"`
	SampleEnd      int    `json:"sampleEnd"`
}

type blockerKey struct {
	outcome        string
	classification string
	sourceMethod   string
	sourceFile     string
	line           int
	message        string
	difference     string
}

func main() {
	goReportPath := flag.String("go-report", "", "path to the Go observation report")
	csharpReportPath := flag.String("csharp-report", "", "path to the C# observation report")
	reportPath := flag.String("report", "", "path to write the full comparison report")
	summaryPath := flag.String("summary", "", "path to write the compact comparison summary")
	flag.Parse()
	if *goReportPath == "" || *csharpReportPath == "" || *reportPath == "" || *summaryPath == "" {
		fmt.Fprintln(os.Stderr, "diff-module-check: --go-report, --csharp-report, --report, and --summary are required")
		os.Exit(2)
	}

	if err := run(*goReportPath, *csharpReportPath, *reportPath, *summaryPath); err != nil {
		fmt.Fprintln(os.Stderr, "diff-module-check:", err)
		os.Exit(1)
	}
}

func run(goReportPath string, csharpReportPath string, reportPath string, summaryPath string) error {
	goReport, err := readObservation(goReportPath)
	if err != nil {
		return fmt.Errorf("read Go report: %w", err)
	}
	csharpReport, err := readObservation(csharpReportPath)
	if err != nil {
		return fmt.Errorf("read C# report: %w", err)
	}
	comparison, err := compareReports(goReport, csharpReport)
	if err != nil {
		return err
	}
	if err := writeJSON(reportPath, comparison, false); err != nil {
		return fmt.Errorf("write full comparison report: %w", err)
	}

	summary := comparison
	summary.Corpora = make([]comparisonCorpus, len(comparison.Corpora))
	for index, corpus := range comparison.Corpora {
		corpus.Nodes = nil
		summary.Corpora[index] = corpus
	}
	if err := writeJSON(summaryPath, summary, true); err != nil {
		return fmt.Errorf("write comparison summary: %w", err)
	}

	total := outcomeCounts{}
	for _, corpus := range comparison.Corpora {
		fmt.Printf(
			"MODULE_CHECK_CORPUS label=%s nodes=%d matched=%d mismatch=%d unsupported=%d unexpected=%d firstBlocker=%s\n",
			corpus.Label,
			corpus.NodeCount,
			corpus.Outcomes.Matched,
			corpus.Outcomes.Mismatch,
			corpus.Outcomes.Unsupported,
			corpus.Outcomes.UnexpectedError,
			describeBlocker(corpus.FirstBlocker))
		total.Total += corpus.Outcomes.Total
		total.Matched += corpus.Outcomes.Matched
		total.Mismatch += corpus.Outcomes.Mismatch
		total.Unsupported += corpus.Outcomes.Unsupported
		total.UnexpectedError += corpus.Outcomes.UnexpectedError
	}
	fmt.Printf(
		"MODULE_CHECK_COMPLETE corpora=2 nodes=%d matched=%d mismatch=%d unsupported=%d unexpected=%d programComplete=false\n",
		total.Total,
		total.Matched,
		total.Mismatch,
		total.Unsupported,
		total.UnexpectedError)
	return nil
}

func readObservation(path string) (observationReport, error) {
	var report observationReport
	file, err := os.Open(path)
	if err != nil {
		return report, err
	}
	defer file.Close()
	decoder := json.NewDecoder(file)
	if err := decoder.Decode(&report); err != nil {
		return report, err
	}
	return report, nil
}

func compareReports(goReport observationReport, csharpReport observationReport) (comparisonReport, error) {
	if err := validateObservation(goReport, true); err != nil {
		return comparisonReport{}, fmt.Errorf("Go observation: %w", err)
	}
	if err := validateObservation(csharpReport, false); err != nil {
		return comparisonReport{}, fmt.Errorf("C# observation: %w", err)
	}
	if goReport.Upstream != csharpReport.Upstream {
		return comparisonReport{}, errors.New("Go and C# reports identify different upstream revisions")
	}
	if len(goReport.Corpora) != 2 || len(csharpReport.Corpora) != 2 {
		return comparisonReport{}, errors.New("both observations must contain exactly vue and hono")
	}

	result := comparisonReport{
		SchemaVersion: schemaVersion,
		Kind:          comparisonKind,
		Upstream:      goReport.Upstream,
		Measurement: comparisonMeasurement{
			Scope:                      goReport.Measurement.Scope,
			FullProgram:                true,
			ProgramComplete:            false,
			PerNodeIsolatedDiagnostics: true,
			ComparisonPerformed:        true,
			PositionUnit:               "utf8-byte-offset",
			TextRange:                  "half-open",
			NodeKinds:                  slices.Clone(nodeKindNames),
			Outcomes:                   []string{"matched", "mismatch", "unsupported", "unexpected_error"},
		},
		Corpora: make([]comparisonCorpus, 2),
	}

	labels := []string{"vue", "hono"}
	for index, label := range labels {
		goCorpus := goReport.Corpora[index]
		csharpCorpus := csharpReport.Corpora[index]
		if goCorpus.Label != label || csharpCorpus.Label != label {
			return comparisonReport{}, fmt.Errorf("corpus order mismatch at %d: Go=%q C#=%q", index, goCorpus.Label, csharpCorpus.Label)
		}
		corpus, err := compareCorpus(goCorpus, csharpCorpus)
		if err != nil {
			return comparisonReport{}, fmt.Errorf("%s: %w", label, err)
		}
		result.Corpora[index] = corpus
	}
	return result, nil
}

func validateObservation(report observationReport, wantGo bool) error {
	if report.SchemaVersion != schemaVersion {
		return fmt.Errorf("schemaVersion = %d, want %d", report.SchemaVersion, schemaVersion)
	}
	wantKind := csharpReportKind
	wantLanguage := "csharp"
	if wantGo {
		wantKind = goReportKind
		wantLanguage = "go"
	}
	if report.Kind != wantKind {
		return fmt.Errorf("kind = %q, want %q", report.Kind, wantKind)
	}
	if report.Upstream.Version != upstreamVersion || report.Upstream.Commit != upstreamCommit {
		return fmt.Errorf("unexpected upstream identity %+v", report.Upstream)
	}
	m := report.Measurement
	if m.Language != wantLanguage {
		return fmt.Errorf("language = %q, want %q", m.Language, wantLanguage)
	}
	if !m.FullProgram || m.ProgramComplete || !m.PerNodeIsolatedDiagnostics {
		return errors.New("measurement flags must describe a full Program without claiming a complete check")
	}
	if m.Scope != "module-declaration-nodes-only" || m.PositionUnit != "utf8-byte-offset" || m.TextRange != "half-open" {
		return errors.New("unexpected scope or position conventions")
	}
	if !slices.Equal(m.NodeKinds, nodeKindNames) {
		return fmt.Errorf("nodeKinds = %v, want %v", m.NodeKinds, nodeKindNames)
	}
	wantEntryPoints := []string{"checkImportDeclaration", "checkExportDeclaration", "checkExportAssignment"}
	if !wantGo {
		wantEntryPoints = []string{"CheckImportDeclaration", "CheckExportDeclaration", "CheckExportAssignment"}
	}
	if !slices.Equal(m.EntryPoints, wantEntryPoints) {
		return fmt.Errorf("entryPoints = %v, want %v", m.EntryPoints, wantEntryPoints)
	}
	return nil
}

func compareCorpus(goCorpus corpusObservation, csharpCorpus corpusObservation) (comparisonCorpus, error) {
	if goCorpus.Failure != nil || csharpCorpus.Failure != nil {
		return comparisonCorpus{}, fmt.Errorf(
			"corpus setup failed: Go=%s C#=%s",
			describeSetupFailure(goCorpus.Failure),
			describeSetupFailure(csharpCorpus.Failure))
	}
	if goCorpus.ConfigSha256 == "" || goCorpus.ConfigSha256 != csharpCorpus.ConfigSha256 {
		return comparisonCorpus{}, fmt.Errorf(
			"config hashes differ: Go=%q C#=%q",
			goCorpus.ConfigSha256,
			csharpCorpus.ConfigSha256)
	}
	if goCorpus.ProgramFileCount != csharpCorpus.ProgramFileCount {
		return comparisonCorpus{}, fmt.Errorf(
			"Program file counts differ: Go=%d C#=%d",
			goCorpus.ProgramFileCount,
			csharpCorpus.ProgramFileCount)
	}
	if goCorpus.NodeCount != len(goCorpus.Nodes) || csharpCorpus.NodeCount != len(csharpCorpus.Nodes) {
		return comparisonCorpus{}, errors.New("nodeCount does not match the serialized node array length")
	}
	if len(goCorpus.Nodes) != len(csharpCorpus.Nodes) {
		return comparisonCorpus{}, fmt.Errorf(
			"module node counts differ: Go=%d C#=%d",
			len(goCorpus.Nodes),
			len(csharpCorpus.Nodes))
	}

	corpus := comparisonCorpus{
		Label:            goCorpus.Label,
		ConfigSha256:     goCorpus.ConfigSha256,
		ProgramFileCount: goCorpus.ProgramFileCount,
		NodeCount:        len(goCorpus.Nodes),
		Nodes:            make([]nodeComparison, 0, len(goCorpus.Nodes)),
	}
	kindCounts := make(map[string]*outcomeCounts, len(nodeKindNames))
	for _, kind := range nodeKindNames {
		kindCounts[kind] = &outcomeCounts{}
	}
	methodCounts := make(map[string]*outcomeCounts, 3)
	for _, method := range []string{"CheckImportDeclaration", "CheckExportDeclaration", "CheckExportAssignment"} {
		methodCounts[method] = &outcomeCounts{}
	}
	groups := map[blockerKey]*blockerGroup{}

	for index := range goCorpus.Nodes {
		goNode := goCorpus.Nodes[index]
		csharpNode := csharpCorpus.Nodes[index]
		if err := validateNodeIdentity(goNode, csharpNode, index); err != nil {
			return comparisonCorpus{}, err
		}

		comparison := compareNode(goNode, csharpNode)
		corpus.Nodes = append(corpus.Nodes, comparison)
		incrementOutcome(&corpus.Outcomes, comparison.Outcome)
		kindCounter := kindCounts[comparison.KindName]
		if kindCounter == nil {
			kindCounter = &outcomeCounts{}
			kindCounts[comparison.KindName] = kindCounter
		}
		incrementOutcome(kindCounter, comparison.Outcome)
		methodCounter := methodCounts[comparison.EntryPoint]
		if methodCounter == nil {
			methodCounter = &outcomeCounts{}
			methodCounts[comparison.EntryPoint] = methodCounter
		}
		incrementOutcome(methodCounter, comparison.Outcome)

		if comparison.Outcome != "matched" {
			summary := summarizeBlocker(comparison)
			if corpus.FirstBlocker == nil {
				corpus.FirstBlocker = &summary
			}
			if comparison.Outcome == "mismatch" && corpus.FirstMismatch == nil {
				corpus.FirstMismatch = &summary
			}
			if (comparison.Outcome == "unsupported" || comparison.Outcome == "unexpected_error") && corpus.FirstUnsupported == nil {
				corpus.FirstUnsupported = &summary
			}
			addBlockerGroup(groups, comparison)
		}
	}

	corpus.ByKind = make([]kindOutcomes, 0, len(kindCounts))
	kindOrder := append([]string{}, nodeKindNames...)
	for kind := range kindCounts {
		if !slices.Contains(kindOrder, kind) {
			kindOrder = append(kindOrder, kind)
		}
	}
	for _, kind := range kindOrder {
		counts := kindCounts[kind]
		if counts != nil {
			corpus.ByKind = append(corpus.ByKind, kindOutcomes{Kind: kind, outcomeCounts: *counts})
		}
	}
	corpus.ByMethod = make([]methodOutcomes, 0, len(methodCounts))
	methodOrder := []string{"CheckImportDeclaration", "CheckExportDeclaration", "CheckExportAssignment"}
	for method := range methodCounts {
		if !slices.Contains(methodOrder, method) {
			methodOrder = append(methodOrder, method)
		}
	}
	for _, method := range methodOrder {
		counts := methodCounts[method]
		if counts != nil {
			corpus.ByMethod = append(corpus.ByMethod, methodOutcomes{Method: method, outcomeCounts: *counts})
		}
	}
	corpus.Blockers = make([]blockerGroup, 0, len(groups))
	for _, group := range groups {
		corpus.Blockers = append(corpus.Blockers, *group)
	}
	sort.Slice(corpus.Blockers, func(left int, right int) bool {
		a := corpus.Blockers[left]
		b := corpus.Blockers[right]
		if a.Count != b.Count {
			return a.Count > b.Count
		}
		if a.Outcome != b.Outcome {
			return a.Outcome < b.Outcome
		}
		if a.Classification != b.Classification {
			return a.Classification < b.Classification
		}
		if a.SourceMethod != b.SourceMethod {
			return a.SourceMethod < b.SourceMethod
		}
		if a.SourceFile != b.SourceFile {
			return a.SourceFile < b.SourceFile
		}
		if lineValue(a.Line) != lineValue(b.Line) {
			return lineValue(a.Line) < lineValue(b.Line)
		}
		if a.Message != b.Message {
			return a.Message < b.Message
		}
		if a.Difference != b.Difference {
			return a.Difference < b.Difference
		}
		return a.SampleOrdinal < b.SampleOrdinal
	})
	if corpus.Outcomes.Total != corpus.NodeCount {
		return comparisonCorpus{}, errors.New("internal outcome accounting error")
	}
	return corpus, nil
}

func validateNodeIdentity(goNode nodeObservation, csharpNode nodeObservation, ordinal int) error {
	if goNode.Ordinal != ordinal || csharpNode.Ordinal != ordinal {
		return fmt.Errorf("ordinal mismatch at %d: Go=%d C#=%d", ordinal, goNode.Ordinal, csharpNode.Ordinal)
	}
	if goNode.File != csharpNode.File || goNode.Pos != csharpNode.Pos || goNode.End != csharpNode.End ||
		goNode.Kind != csharpNode.Kind || goNode.KindName != csharpNode.KindName {
		return fmt.Errorf(
			"node identity mismatch at ordinal %d: Go=%s@%d:%d:%d:%s C#=%s@%d:%d:%d:%s",
			ordinal,
			goNode.File, goNode.Pos, goNode.End, goNode.Kind, goNode.KindName,
			csharpNode.File, csharpNode.Pos, csharpNode.End, csharpNode.Kind, csharpNode.KindName)
	}
	wantGoMethod := expectedGoEntryPoint(goNode.KindName)
	wantCsharpMethod := expectedCsharpEntryPoint(goNode.KindName)
	if goNode.Method != wantGoMethod || csharpNode.Method != wantCsharpMethod {
		return fmt.Errorf(
			"entry point mismatch at ordinal %d: Go=%q C#=%q kind=%s",
			ordinal,
			goNode.Method,
			csharpNode.Method,
			goNode.KindName)
	}
	return nil
}

func expectedGoEntryPoint(kindName string) string {
	switch kindName {
	case "ImportDeclaration", "JSImportDeclaration":
		return "checkImportDeclaration"
	case "ExportDeclaration":
		return "checkExportDeclaration"
	case "ExportAssignment":
		return "checkExportAssignment"
	default:
		return ""
	}
}

func expectedCsharpEntryPoint(kindName string) string {
	switch kindName {
	case "ImportDeclaration", "JSImportDeclaration":
		return "CheckImportDeclaration"
	case "ExportDeclaration":
		return "CheckExportDeclaration"
	case "ExportAssignment":
		return "CheckExportAssignment"
	default:
		return ""
	}
}

func compareNode(goNode nodeObservation, csharpNode nodeObservation) nodeComparison {
	result := nodeComparison{
		Ordinal:               goNode.Ordinal,
		File:                  goNode.File,
		Pos:                   goNode.Pos,
		End:                   goNode.End,
		Kind:                  goNode.Kind,
		KindName:              goNode.KindName,
		EntryPoint:            csharpNode.Method,
		CsharpDiagnosticCount: len(csharpNode.Diagnostics),
		GoDiagnosticCount:     len(goNode.Diagnostics),
		CsharpFailure:         csharpNode.Failure,
		GoFailure:             goNode.Failure,
		CsharpDiagnostics:     csharpNode.Diagnostics,
		GoDiagnostics:         goNode.Diagnostics,
	}

	if csharpNode.Status != "checked" {
		if csharpNode.Status == "unsupported" {
			result.Outcome = "unsupported"
		} else {
			result.Outcome = "unexpected_error"
		}
		return result
	}
	if goNode.Status != "checked" {
		result.Outcome = "unexpected_error"
		result.Difference = "go_status=" + goNode.Status
		return result
	}
	if difference := firstDiagnosticDifference(goNode.Diagnostics, csharpNode.Diagnostics); difference != "" {
		result.Outcome = "mismatch"
		result.Difference = difference
		return result
	}
	result.Outcome = "matched"
	return result
}

func firstDiagnosticDifference(goDiagnostics []diagnosticObservation, csharpDiagnostics []diagnosticObservation) string {
	if len(goDiagnostics) != len(csharpDiagnostics) {
		return fmt.Sprintf(
			"diagnosticCount: go=%d csharp=%d; goCodes=%s; csharpCodes=%s",
			len(goDiagnostics),
			len(csharpDiagnostics),
			diagnosticCodeSignature(goDiagnostics),
			diagnosticCodeSignature(csharpDiagnostics))
	}
	for index := range goDiagnostics {
		left := goDiagnostics[index]
		right := csharpDiagnostics[index]
		prefix := fmt.Sprintf("diagnostics[%d].", index)
		switch {
		case left.File != right.File:
			return fmt.Sprintf("%sfile: go=%q csharp=%q", prefix, left.File, right.File)
		case left.Pos != right.Pos:
			return fmt.Sprintf("%spos: go=%d csharp=%d", prefix, left.Pos, right.Pos)
		case left.End != right.End:
			return fmt.Sprintf("%send: go=%d csharp=%d", prefix, left.End, right.End)
		case left.Len != right.Len:
			return fmt.Sprintf("%slen: go=%d csharp=%d", prefix, left.Len, right.Len)
		case left.Code != right.Code:
			return fmt.Sprintf("%scode: go=%d csharp=%d", prefix, left.Code, right.Code)
		case left.Category != right.Category:
			return fmt.Sprintf("%scategory: go=%d csharp=%d", prefix, left.Category, right.Category)
		case left.Source != right.Source:
			return fmt.Sprintf("%ssource: go=%q csharp=%q", prefix, left.Source, right.Source)
		case left.MessageKey != right.MessageKey:
			return fmt.Sprintf("%smessageKey: go=%q csharp=%q", prefix, left.MessageKey, right.MessageKey)
		case !slices.Equal(left.MessageArgs, right.MessageArgs):
			return fmt.Sprintf("%smessageArgs: go=%q csharp=%q", prefix, left.MessageArgs, right.MessageArgs)
		case !reflect.DeepEqual(left.MessageChain, right.MessageChain):
			return fmt.Sprintf("%smessageChain: go=%v csharp=%v", prefix, left.MessageChain, right.MessageChain)
		case !reflect.DeepEqual(left.RelatedInformation, right.RelatedInformation):
			return fmt.Sprintf("%srelatedInformation: go=%v csharp=%v", prefix, left.RelatedInformation, right.RelatedInformation)
		case left.ReportsUnnecessary != right.ReportsUnnecessary:
			return fmt.Sprintf("%sreportsUnnecessary: go=%t csharp=%t", prefix, left.ReportsUnnecessary, right.ReportsUnnecessary)
		case left.ReportsDeprecated != right.ReportsDeprecated:
			return fmt.Sprintf("%sreportsDeprecated: go=%t csharp=%t", prefix, left.ReportsDeprecated, right.ReportsDeprecated)
		case left.SkippedOnNoEmit != right.SkippedOnNoEmit:
			return fmt.Sprintf("%sskippedOnNoEmit: go=%t csharp=%t", prefix, left.SkippedOnNoEmit, right.SkippedOnNoEmit)
		}
	}
	return ""
}

func diagnosticCodeSignature(diagnostics []diagnosticObservation) string {
	if len(diagnostics) == 0 {
		return "[]"
	}
	limit := len(diagnostics)
	if limit > 8 {
		limit = 8
	}
	parts := make([]string, 0, limit+1)
	for index := 0; index < limit; index++ {
		parts = append(parts, fmt.Sprintf("%d", diagnostics[index].Code))
	}
	if len(diagnostics) > limit {
		parts = append(parts, fmt.Sprintf("+%d", len(diagnostics)-limit))
	}
	return "[" + strings.Join(parts, ",") + "]"
}

func incrementOutcome(counts *outcomeCounts, outcome string) {
	counts.Total++
	switch outcome {
	case "matched":
		counts.Matched++
	case "mismatch":
		counts.Mismatch++
	case "unsupported":
		counts.Unsupported++
	case "unexpected_error":
		counts.UnexpectedError++
	default:
		panic("unknown outcome " + outcome)
	}
}

func summarizeBlocker(node nodeComparison) blockerSummary {
	summary := blockerSummary{
		Ordinal:    node.Ordinal,
		File:       node.File,
		Pos:        node.Pos,
		End:        node.End,
		KindName:   node.KindName,
		EntryPoint: node.EntryPoint,
		Outcome:    node.Outcome,
		Difference: node.Difference,
	}
	if node.CsharpFailure != nil {
		summary.Classification = node.CsharpFailure.Classification
		summary.SourceMethod = node.CsharpFailure.Method
		summary.SourceFile = node.CsharpFailure.SourceFile
		summary.Line = node.CsharpFailure.Line
		summary.Message = node.CsharpFailure.Message
	} else if node.GoFailure != nil {
		summary.Classification = node.GoFailure.Classification
		summary.SourceMethod = node.GoFailure.Method
		summary.SourceFile = node.GoFailure.SourceFile
		summary.Line = node.GoFailure.Line
		summary.Message = node.GoFailure.Message
	} else if node.Outcome == "mismatch" {
		summary.Classification = "diagnostic_mismatch"
	}
	return summary
}

func addBlockerGroup(groups map[blockerKey]*blockerGroup, node nodeComparison) {
	summary := summarizeBlocker(node)
	key := blockerKey{
		outcome:        summary.Outcome,
		classification: summary.Classification,
		sourceMethod:   summary.SourceMethod,
		sourceFile:     summary.SourceFile,
		line:           lineValue(summary.Line),
		message:        summary.Message,
		difference:     summary.Difference,
	}
	group := groups[key]
	if group == nil {
		group = &blockerGroup{
			Outcome:        summary.Outcome,
			Classification: summary.Classification,
			SourceMethod:   summary.SourceMethod,
			SourceFile:     summary.SourceFile,
			Line:           summary.Line,
			Message:        summary.Message,
			Difference:     summary.Difference,
			SampleOrdinal:  node.Ordinal,
			SampleFile:     node.File,
			SamplePos:      node.Pos,
			SampleEnd:      node.End,
		}
		groups[key] = group
	}
	group.Count++
}

func lineValue(line *int) int {
	if line == nil {
		return 0
	}
	return *line
}

func describeBlocker(blocker *blockerSummary) string {
	if blocker == nil {
		return "none"
	}
	location := blocker.SourceMethod
	if blocker.Line != nil {
		location += fmt.Sprintf(":%d", *blocker.Line)
	}
	if location == "" {
		location = "unknown"
	}
	return fmt.Sprintf(
		"ordinal=%d;kind=%s;outcome=%s;classification=%s;location=%s",
		blocker.Ordinal,
		blocker.KindName,
		blocker.Outcome,
		blocker.Classification,
		location)
}

func describeSetupFailure(failure *failureObservation) string {
	if failure == nil {
		return "none"
	}
	return failure.Stage + ":" + failure.Classification + ":" + failure.Method
}

func writeJSON(path string, value any, indent bool) error {
	var (
		data []byte
		err  error
	)
	if indent {
		data, err = json.MarshalIndent(value, "", "  ")
	} else {
		data, err = json.Marshal(value)
	}
	if err != nil {
		return err
	}
	data = append(data, '\n')
	if directory := directoryOf(path); directory != "" {
		if err := os.MkdirAll(directory, 0o755); err != nil {
			return err
		}
	}
	return os.WriteFile(path, data, 0o644)
}

func directoryOf(path string) string {
	index := strings.LastIndexAny(path, `/\`)
	if index < 0 {
		return ""
	}
	return path[:index]
}
