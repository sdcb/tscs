// Apache-2.0 modifications: strict coverage, gap aggregation, and failure
// reporting for the JavaScript-family Binder differential.
// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/binder/binder.go.
package main

import (
	"bufio"
	"bytes"
	"crypto/sha256"
	"encoding/hex"
	"encoding/json"
	"errors"
	"flag"
	"fmt"
	"os"
	"path/filepath"
	"regexp"
	"sort"
	"strconv"
	"strings"
)

const manifestHeader = "file\tcategory\tscriptKind\tsource\toriginalName\tbytes\tsha256"

var (
	requireCallPattern  = regexp.MustCompile(`\brequire\s*\(`)
	esModuleLinePattern = regexp.MustCompile(`(?m)^[\t ]*(?:import|export)\b`)
	jsdocCommentPattern = regexp.MustCompile(`/\*\*`)
	jsdocTagPattern     = regexp.MustCompile(`@(?:param|returns?|type|typedef|property|template|extends|import|callback|overload|satisfies|see|override)\b`)
)

type options struct {
	manifestPath       string
	reportPath         string
	coordinatorSummary string
	lockPath           string
	samplesDirectory   string
	outputPath         string
	failuresPath       string
	expectedCount      int
	allowPartial       bool
}

type manifestSample struct {
	File         string
	Category     string
	ScriptKind   string
	Source       string
	OriginalName string
	Bytes        int64
	SHA256       string
}

type manifestData struct {
	Samples              []manifestSample
	ByFile               map[string]manifestSample
	TotalBytes           int64
	CanonicalSHA256      string
	CategoryCounts       map[string]int64
	ScriptKindCounts     map[string]int64
	CanonicalSortedLines []string
}

type lockSource struct {
	Repository string `json:"repository"`
	Tag        string `json:"tag"`
	Commit     string `json:"commit"`
	Upstream   string `json:"upstream"`
	Harness    string `json:"harness"`
}

type lockDocument struct {
	SchemaVersion           int              `json:"schemaVersion"`
	Source                  lockSource       `json:"source"`
	SampleCount             int64            `json:"sampleCount"`
	TotalBytes              int64            `json:"totalBytes"`
	CanonicalManifestSHA256 string           `json:"canonicalManifestSha256"`
	CategoryCounts          map[string]int64 `json:"categoryCounts"`
	ScriptKindCounts        map[string]int64 `json:"scriptKindCounts"`
}

type lockReport struct {
	Repository     string `json:"repository"`
	Tag            string `json:"tag"`
	Commit         string `json:"commit"`
	Upstream       string `json:"upstream"`
	Harness        string `json:"harness"`
	SampleCount    int64  `json:"sampleCount"`
	TotalBytes     int64  `json:"totalBytes"`
	ManifestSHA256 string `json:"manifestSha256"`
}

type probeSummary struct {
	Status                    string `json:"status"`
	ErrorClass                string `json:"errorClass,omitempty"`
	ErrorStage                string `json:"errorStage,omitempty"`
	ErrorType                 string `json:"errorType,omitempty"`
	Message                   string `json:"message,omitempty"`
	ScriptKind                int    `json:"scriptKind"`
	SourceSymbolCount         int64  `json:"sourceSymbolCount"`
	NodeCount                 int64  `json:"nodeCount"`
	TableCount                int64  `json:"tableCount"`
	SymbolRecordCount         int64  `json:"symbolRecordCount"`
	DiagnosticCount           int64  `json:"diagnosticCount"`
	ExternalNodeCount         int64  `json:"externalNodeCount"`
	ModuleAugmentationCount   int64  `json:"moduleAugmentationCount"`
	PatternAmbientModuleCount int64  `json:"patternAmbientModuleCount"`
	FlowCount                 int64  `json:"flowCount"`
	FlowSlotCount             int64  `json:"flowSlotCount"`
}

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
	rawLine              []byte
}

type coordinatorSummary struct {
	SchemaVersion         int              `json:"schemaVersion"`
	Mode                  string           `json:"mode"`
	Files                 int64            `json:"files"`
	Passed                int64            `json:"passed"`
	Mismatched            int64            `json:"mismatched"`
	ProbeFailures         int64            `json:"probeFailures"`
	Failed                int64            `json:"failed"`
	Timeouts              int64            `json:"timeouts"`
	Crashes               int64            `json:"crashes"`
	ProtocolFailures      int64            `json:"protocolFailures"`
	ProbeErrors           int64            `json:"probeErrors"`
	GoSucceeded           int64            `json:"goSucceeded"`
	CSharpSucceeded       int64            `json:"csharpSucceeded"`
	SourceSymbols         int64            `json:"sourceSymbols"`
	Nodes                 int64            `json:"nodes"`
	Tables                int64            `json:"tables"`
	SymbolRecords         int64            `json:"symbolRecords"`
	Diagnostics           int64            `json:"diagnostics"`
	ExternalNodes         int64            `json:"externalNodes"`
	Flows                 int64            `json:"flows"`
	FlowSlots             int64            `json:"flowSlots"`
	ModuleAugmentations   int64            `json:"moduleAugmentations"`
	PatternAmbientModules int64            `json:"patternAmbientModules"`
	Stopped               bool             `json:"stopped"`
	MismatchFields        map[string]int64 `json:"mismatchFields"`
	FailureClasses        map[string]int64 `json:"failureClasses"`
}

type counts struct {
	Files                 int64 `json:"files"`
	Passed                int64 `json:"passed"`
	Mismatched            int64 `json:"mismatched"`
	ProbeFailures         int64 `json:"probeFailures"`
	Failed                int64 `json:"failed"`
	Timeouts              int64 `json:"timeouts"`
	Crashes               int64 `json:"crashes"`
	ProtocolFailures      int64 `json:"protocolFailures"`
	ProbeErrors           int64 `json:"probeErrors"`
	GoSucceeded           int64 `json:"goSucceeded"`
	CSharpSucceeded       int64 `json:"csharpSucceeded"`
	SourceSymbols         int64 `json:"sourceSymbols"`
	Nodes                 int64 `json:"nodes"`
	Tables                int64 `json:"tables"`
	SymbolRecords         int64 `json:"symbolRecords"`
	Diagnostics           int64 `json:"diagnostics"`
	ExternalNodes         int64 `json:"externalNodes"`
	Flows                 int64 `json:"flows"`
	FlowSlots             int64 `json:"flowSlots"`
	ModuleAugmentations   int64 `json:"moduleAugmentations"`
	PatternAmbientModules int64 `json:"patternAmbientModules"`
}

type groupReport struct {
	Name string `json:"name"`
	counts
}

type coverageReport struct {
	ExpectedSamples int  `json:"expectedSamples"`
	ManifestSamples int  `json:"manifestSamples"`
	ReportRecords   int  `json:"reportRecords"`
	MatchedSamples  int  `json:"matchedSamples"`
	MissingSamples  int  `json:"missingSamples"`
	Complete        bool `json:"complete"`
	AllowPartial    bool `json:"allowPartial"`
}

type probeGapSummary struct {
	Status     string `json:"status"`
	ErrorClass string `json:"errorClass,omitempty"`
	ErrorStage string `json:"errorStage,omitempty"`
	ErrorType  string `json:"errorType,omitempty"`
	Message    string `json:"message,omitempty"`
}

type gapItem struct {
	Path                 string           `json:"path"`
	Category             string           `json:"category"`
	ScriptKind           string           `json:"scriptKind"`
	Extension            string           `json:"extension"`
	OriginalName         string           `json:"originalName"`
	Source               string           `json:"source"`
	Status               string           `json:"status"`
	FailureClasses       []string         `json:"failureClasses"`
	Go                   probeGapSummary  `json:"go"`
	CSharp               *probeGapSummary `json:"csharp,omitempty"`
	FirstDifference      *fieldDiff       `json:"firstDifference,omitempty"`
	DifferencesRetained  int              `json:"differencesRetained"`
	DifferencesTruncated bool             `json:"differencesTruncated"`
}

type featureCoverage struct {
	SamplesWithRequireCall   int64 `json:"samplesWithRequireCall"`
	RequireCallOccurrences   int64 `json:"requireCallOccurrences"`
	SamplesWithModuleExports int64 `json:"samplesWithModuleExports"`
	ModuleExportsOccurrences int64 `json:"moduleExportsOccurrences"`
	SamplesWithExportsDot    int64 `json:"samplesWithExportsDot"`
	ExportsDotOccurrences    int64 `json:"exportsDotOccurrences"`
	SamplesWithEsModuleLine  int64 `json:"samplesWithEsModuleLine"`
	EsModuleLineOccurrences  int64 `json:"esModuleLineOccurrences"`
	SamplesWithJSDocComment  int64 `json:"samplesWithJSDocComment"`
	JSDocCommentOccurrences  int64 `json:"jsdocCommentOccurrences"`
	SamplesWithJSDocTag      int64 `json:"samplesWithJSDocTag"`
	JSDocTagOccurrences      int64 `json:"jsdocTagOccurrences"`
}

type gapReport struct {
	SchemaVersion            int              `json:"schemaVersion"`
	Lock                     *lockReport      `json:"lock,omitempty"`
	Coverage                 coverageReport   `json:"coverage"`
	Totals                   counts           `json:"totals"`
	ByCategory               []groupReport    `json:"byCategory"`
	ByExtension              []groupReport    `json:"byExtension"`
	ByScriptKind             []groupReport    `json:"byScriptKind"`
	FailureClasses           map[string]int64 `json:"failureClasses"`
	MismatchFields           map[string]int64 `json:"mismatchFields"`
	ObservedDifferenceFields map[string]int64 `json:"observedDifferenceFields"`
	FirstDifferenceClasses   map[string]int64 `json:"firstDifferenceClasses"`
	FirstDifferenceFields    map[string]int64 `json:"firstDifferenceFields"`
	ProbeErrorClasses        map[string]int64 `json:"probeErrorClasses"`
	ProbeErrorStages         map[string]int64 `json:"probeErrorStages"`
	TruncatedDifferenceFiles int64            `json:"filesWithTruncatedDifferences"`
	FeatureCoverage          *featureCoverage `json:"featureCoverage,omitempty"`
	Gaps                     []gapItem        `json:"gaps"`
}

func main() {
	os.Exit(run(os.Args[1:]))
}

func run(args []string) int {
	fs := flag.NewFlagSet("bind-js-summary", flag.ContinueOnError)
	fs.SetOutput(os.Stderr)
	opts := options{}
	fs.StringVar(&opts.manifestPath, "manifest", "", "parse-js TSV sample manifest")
	fs.StringVar(&opts.reportPath, "report", "", "Binder coordinator JSON Lines report")
	fs.StringVar(&opts.coordinatorSummary, "coordinator-summary", "", "optional coordinator JSON summary")
	fs.StringVar(&opts.lockPath, "lock", "", "optional parse-js lock JSON")
	fs.StringVar(&opts.samplesDirectory, "samples", "", "optional extracted sample directory for feature counts")
	fs.StringVar(&opts.outputPath, "output", "", "aggregate gap summary JSON output")
	fs.StringVar(&opts.failuresPath, "failures", "", "optional JSON Lines output containing only failed records")
	fs.IntVar(&opts.expectedCount, "expected-count", 0, "expected complete manifest count; 0 uses manifest count")
	fs.BoolVar(&opts.allowPartial, "allow-partial", false, "allow a report covering only a prefix of the manifest")
	if err := fs.Parse(args); err != nil {
		if errors.Is(err, flag.ErrHelp) {
			return 0
		}
		return 2
	}
	if opts.manifestPath == "" || opts.reportPath == "" || opts.outputPath == "" {
		fmt.Fprintln(os.Stderr, "bind-js-summary: --manifest, --report, and --output are required")
		return 2
	}
	if err := execute(opts); err != nil {
		fmt.Fprintln(os.Stderr, "bind-js-summary:", err)
		return 2
	}
	return 0
}

func execute(opts options) error {
	manifest, err := readManifest(opts.manifestPath)
	if err != nil {
		return err
	}
	if opts.expectedCount > 0 && opts.expectedCount != len(manifest.Samples) {
		return fmt.Errorf("manifest count %d does not match expected count %d", len(manifest.Samples), opts.expectedCount)
	}
	outcomes, err := readOutcomes(opts.reportPath)
	if err != nil {
		return err
	}
	report, failures, err := buildReport(manifest, outcomes, opts.allowPartial)
	if err != nil {
		return err
	}
	if opts.lockPath != "" {
		lock, err := readLock(opts.lockPath)
		if err != nil {
			return err
		}
		lockSummary, err := validateLock(lock, manifest)
		if err != nil {
			return err
		}
		report.Lock = lockSummary
	}
	if opts.samplesDirectory != "" {
		features, err := collectFeatureCoverage(opts.samplesDirectory, manifest)
		if err != nil {
			return err
		}
		report.FeatureCoverage = features
	}
	if opts.coordinatorSummary != "" {
		summary, err := readCoordinatorSummary(opts.coordinatorSummary)
		if err != nil {
			return err
		}
		if err := validateCoordinatorSummary(report, summary); err != nil {
			return err
		}
		report.MismatchFields = cloneCounts(summary.MismatchFields)
	}
	if err := writeReport(opts, report, failures); err != nil {
		return err
	}
	printSummary(report)
	return nil
}

func readManifest(path string) (manifestData, error) {
	data, err := os.ReadFile(path)
	if err != nil {
		return manifestData{}, fmt.Errorf("read manifest: %w", err)
	}
	text := strings.ReplaceAll(string(data), "\r\n", "\n")
	text = strings.TrimSuffix(text, "\n")
	lines := strings.Split(text, "\n")
	if len(lines) == 0 || lines[0] != manifestHeader {
		return manifestData{}, errors.New("manifest header mismatch")
	}
	result := manifestData{
		ByFile:           make(map[string]manifestSample),
		CategoryCounts:   make(map[string]int64),
		ScriptKindCounts: make(map[string]int64),
	}
	for index := 1; index < len(lines); index++ {
		line := lines[index]
		if line == "" {
			return manifestData{}, fmt.Errorf("manifest has a blank row at line %d", index+1)
		}
		fields := strings.Split(line, "\t")
		if len(fields) != 7 {
			return manifestData{}, fmt.Errorf("manifest row %d has %d fields, want 7", index+1, len(fields))
		}
		name := fields[0]
		if name == "" || filepath.Base(name) != name || strings.ContainsAny(name, "/\\") {
			return manifestData{}, fmt.Errorf("manifest row %d has an unsafe file name", index+1)
		}
		if _, exists := result.ByFile[name]; exists {
			return manifestData{}, fmt.Errorf("manifest duplicates %q", name)
		}
		byteCount, parseErr := strconv.ParseInt(fields[5], 10, 64)
		if parseErr != nil || byteCount < 0 {
			return manifestData{}, fmt.Errorf("manifest row %d has invalid byte count", index+1)
		}
		if !isLowerHexSHA256(fields[6]) {
			return manifestData{}, fmt.Errorf("manifest row %d has invalid SHA-256", index+1)
		}
		if fields[1] == "" || fields[2] == "" || fields[3] == "" || fields[4] == "" {
			return manifestData{}, fmt.Errorf("manifest row %d omits required provenance", index+1)
		}
		sample := manifestSample{
			File:         name,
			Category:     fields[1],
			ScriptKind:   fields[2],
			Source:       fields[3],
			OriginalName: fields[4],
			Bytes:        byteCount,
			SHA256:       fields[6],
		}
		result.Samples = append(result.Samples, sample)
		result.ByFile[name] = sample
		result.CanonicalSortedLines = append(result.CanonicalSortedLines, line)
		result.TotalBytes += byteCount
		result.CategoryCounts[sample.Category]++
		result.ScriptKindCounts[sample.ScriptKind]++
	}
	if len(result.Samples) == 0 {
		return manifestData{}, errors.New("manifest has no samples")
	}
	sort.Strings(result.CanonicalSortedLines)
	canonical := strings.Join(result.CanonicalSortedLines, "\n") + "\n"
	digest := sha256.Sum256([]byte(canonical))
	result.CanonicalSHA256 = hex.EncodeToString(digest[:])
	return result, nil
}

func readOutcomes(path string) ([]fileOutcome, error) {
	data, err := os.ReadFile(path)
	if err != nil {
		return nil, fmt.Errorf("read report: %w", err)
	}
	reader := bufio.NewReaderSize(bytes.NewReader(data), 256*1024)
	outcomes := make([]fileOutcome, 0)
	for {
		line, readErr := reader.ReadBytes('\n')
		line = bytes.TrimSuffix(line, []byte("\n"))
		line = bytes.TrimSuffix(line, []byte("\r"))
		if len(line) == 0 {
			if readErr != nil {
				break
			}
			continue
		}
		var outcome fileOutcome
		if err := json.Unmarshal(line, &outcome); err != nil {
			return nil, fmt.Errorf("decode report record %d: %w", len(outcomes)+1, err)
		}
		outcome.rawLine = append([]byte(nil), line...)
		outcomes = append(outcomes, outcome)
		if readErr != nil {
			break
		}
	}
	if len(outcomes) == 0 {
		return nil, errors.New("report has no records")
	}
	return outcomes, nil
}

func readLock(path string) (lockDocument, error) {
	data, err := os.ReadFile(path)
	if err != nil {
		return lockDocument{}, fmt.Errorf("read lock: %w", err)
	}
	var lock lockDocument
	if err := json.Unmarshal(data, &lock); err != nil {
		return lockDocument{}, fmt.Errorf("decode lock: %w", err)
	}
	if lock.SchemaVersion != 1 {
		return lockDocument{}, fmt.Errorf("unsupported lock schema version %d", lock.SchemaVersion)
	}
	if lock.SampleCount <= 0 || lock.TotalBytes <= 0 || !isLowerHexSHA256(lock.CanonicalManifestSHA256) {
		return lockDocument{}, errors.New("lock is missing required sample fields")
	}
	if lock.Source.Repository == "" || lock.Source.Tag == "" || lock.Source.Commit == "" {
		return lockDocument{}, errors.New("lock is missing source provenance")
	}
	return lock, nil
}

func validateLock(lock lockDocument, manifest manifestData) (*lockReport, error) {
	if int64(len(manifest.Samples)) != lock.SampleCount {
		return nil, fmt.Errorf("locked sample count %d does not match manifest %d", lock.SampleCount, len(manifest.Samples))
	}
	if manifest.TotalBytes != lock.TotalBytes {
		return nil, fmt.Errorf("locked byte count %d does not match manifest %d", lock.TotalBytes, manifest.TotalBytes)
	}
	if manifest.CanonicalSHA256 != lock.CanonicalManifestSHA256 {
		return nil, fmt.Errorf("locked manifest SHA-256 %s does not match %s", lock.CanonicalManifestSHA256, manifest.CanonicalSHA256)
	}
	if err := compareCountMaps("category", lock.CategoryCounts, manifest.CategoryCounts); err != nil {
		return nil, err
	}
	if err := compareCountMaps("script kind", lock.ScriptKindCounts, manifest.ScriptKindCounts); err != nil {
		return nil, err
	}
	return &lockReport{
		Repository:     lock.Source.Repository,
		Tag:            lock.Source.Tag,
		Commit:         lock.Source.Commit,
		Upstream:       lock.Source.Upstream,
		Harness:        lock.Source.Harness,
		SampleCount:    lock.SampleCount,
		TotalBytes:     lock.TotalBytes,
		ManifestSHA256: lock.CanonicalManifestSHA256,
	}, nil
}

func compareCountMaps(label string, expected, actual map[string]int64) error {
	if len(expected) != len(actual) {
		return fmt.Errorf("%s count map has %d entries, want %d", label, len(actual), len(expected))
	}
	for key, want := range expected {
		if got, ok := actual[key]; !ok || got != want {
			return fmt.Errorf("%s count for %q is %d, want %d", label, key, got, want)
		}
	}
	return nil
}

func buildReport(manifest manifestData, outcomes []fileOutcome, allowPartial bool) (*gapReport, [][]byte, error) {
	report := &gapReport{
		SchemaVersion:            1,
		Coverage:                 coverageReport{ExpectedSamples: len(manifest.Samples), ManifestSamples: len(manifest.Samples), ReportRecords: len(outcomes), AllowPartial: allowPartial},
		FailureClasses:           make(map[string]int64),
		MismatchFields:           make(map[string]int64),
		ObservedDifferenceFields: make(map[string]int64),
		FirstDifferenceClasses:   make(map[string]int64),
		FirstDifferenceFields:    make(map[string]int64),
		ProbeErrorClasses:        make(map[string]int64),
		ProbeErrorStages:         make(map[string]int64),
		Gaps:                     make([]gapItem, 0),
	}
	categoryCounts := make(map[string]*counts)
	extensionCounts := make(map[string]*counts)
	scriptKindCounts := make(map[string]*counts)
	seenPaths := make(map[string]bool, len(outcomes))
	seenIDs := make(map[int64]bool, len(outcomes))
	failures := make([][]byte, 0)

	for index := range outcomes {
		outcome := &outcomes[index]
		if outcome.SchemaVersion != 1 {
			return nil, nil, fmt.Errorf("record %d has unsupported schema version %d", index+1, outcome.SchemaVersion)
		}
		if outcome.ID != int64(index+1) {
			return nil, nil, fmt.Errorf("record %d has id %d, want %d", index+1, outcome.ID, index+1)
		}
		if seenIDs[outcome.ID] {
			return nil, nil, fmt.Errorf("record %d duplicates id %d", index+1, outcome.ID)
		}
		seenIDs[outcome.ID] = true
		sample, ok := manifest.ByFile[outcome.Path]
		if !ok {
			return nil, nil, fmt.Errorf("record %d names a file outside the manifest: %q", index+1, outcome.Path)
		}
		if seenPaths[outcome.Path] {
			return nil, nil, fmt.Errorf("record %d duplicates manifest file %q", index+1, outcome.Path)
		}
		seenPaths[outcome.Path] = true
		if err := validateOutcome(outcome); err != nil {
			return nil, nil, fmt.Errorf("%s: %w", outcome.Path, err)
		}
		if outcome.Go.Status == "ok" {
			wantScriptKind := 1
			if sample.ScriptKind == "jsx" {
				wantScriptKind = 2
			}
			if outcome.Go.ScriptKind != wantScriptKind {
				return nil, nil, fmt.Errorf("%s: Go script kind %d does not match manifest kind %q", outcome.Path, outcome.Go.ScriptKind, sample.ScriptKind)
			}
		}

		addOutcome(&report.Totals, outcome)
		category := categoryCounts[sample.Category]
		if category == nil {
			category = &counts{}
			categoryCounts[sample.Category] = category
		}
		extension := strings.ToLower(filepath.Ext(sample.File))
		extensionGroup := extensionCounts[extension]
		if extensionGroup == nil {
			extensionGroup = &counts{}
			extensionCounts[extension] = extensionGroup
		}
		scriptKindGroup := scriptKindCounts[sample.ScriptKind]
		if scriptKindGroup == nil {
			scriptKindGroup = &counts{}
			scriptKindCounts[sample.ScriptKind] = scriptKindGroup
		}
		addOutcome(category, outcome)
		addOutcome(extensionGroup, outcome)
		addOutcome(scriptKindGroup, outcome)

		classes := make(map[string]bool)
		for _, class := range outcome.FailureClasses {
			if class == "" || classes[class] {
				continue
			}
			classes[class] = true
			report.FailureClasses[class]++
		}
		for _, diff := range outcome.Differences {
			report.ObservedDifferenceFields[diff.Field]++
		}
		if outcome.FirstDifference != nil {
			report.FirstDifferenceClasses[outcome.FirstDifference.Class]++
			report.FirstDifferenceFields[outcome.FirstDifference.Field]++
		}
		if outcome.DifferencesTruncated {
			report.TruncatedDifferenceFiles++
		}
		collectProbeErrors(report, &outcome.Go)
		if outcome.CSharp != nil {
			collectProbeErrors(report, outcome.CSharp)
		}

		if outcome.Status != "pass" {
			failures = append(failures, append([]byte(nil), outcome.rawLine...))
			item := gapItem{
				Path:                 outcome.Path,
				Category:             sample.Category,
				ScriptKind:           sample.ScriptKind,
				Extension:            extension,
				OriginalName:         sample.OriginalName,
				Source:               sample.Source,
				Status:               outcome.Status,
				FailureClasses:       append([]string(nil), outcome.FailureClasses...),
				Go:                   summarizeProbeForGap(outcome.Go),
				FirstDifference:      cloneDiff(outcome.FirstDifference),
				DifferencesRetained:  len(outcome.Differences),
				DifferencesTruncated: outcome.DifferencesTruncated,
			}
			if outcome.CSharp != nil {
				cs := summarizeProbeForGap(*outcome.CSharp)
				item.CSharp = &cs
			}
			report.Gaps = append(report.Gaps, item)
		}
	}

	report.Coverage.MatchedSamples = len(seenPaths)
	report.Coverage.MissingSamples = len(manifest.Samples) - len(seenPaths)
	report.Coverage.Complete = report.Coverage.MissingSamples == 0
	if !allowPartial && !report.Coverage.Complete {
		return nil, nil, fmt.Errorf("report covers %d of %d locked samples", len(seenPaths), len(manifest.Samples))
	}
	if len(seenPaths) > len(manifest.Samples) {
		return nil, nil, errors.New("report covers more samples than the manifest")
	}
	report.ByCategory = finalizeGroups(categoryCounts)
	report.ByExtension = finalizeGroups(extensionCounts)
	report.ByScriptKind = finalizeGroups(scriptKindCounts)
	for field, value := range report.ObservedDifferenceFields {
		report.MismatchFields[field] = value
	}
	return report, failures, nil
}

func validateOutcome(outcome *fileOutcome) error {
	if outcome.Path == "" || outcome.Group == "" {
		return errors.New("outcome omits path or group")
	}
	if outcome.Go.Status == "" {
		return errors.New("outcome omits Go probe status")
	}
	switch outcome.Status {
	case "pass":
		if outcome.Go.Status != "ok" || outcome.CSharp == nil || outcome.CSharp.Status != "ok" {
			return errors.New("pass record requires successful Go and C# probes")
		}
		if !outcome.Passed || len(outcome.FailureClasses) != 0 || outcome.FirstDifference != nil || len(outcome.Differences) != 0 {
			return errors.New("pass record carries failure data or is not marked passed")
		}
	case "mismatch":
		if outcome.Go.Status != "ok" || outcome.CSharp == nil || outcome.CSharp.Status != "ok" {
			return errors.New("mismatch record requires successful Go and C# probes")
		}
		if outcome.Passed || len(outcome.FailureClasses) == 0 || outcome.FirstDifference == nil {
			return errors.New("mismatch record lacks failure classes or first difference")
		}
	case "probe_failure":
		if outcome.Passed || len(outcome.FailureClasses) == 0 {
			return errors.New("probe failure record lacks failure classes or is marked passed")
		}
		if outcome.Go.Status == "ok" && (outcome.CSharp == nil || outcome.CSharp.Status == "ok") {
			return errors.New("probe failure record reports both probes as successful")
		}
	default:
		return fmt.Errorf("unknown outcome status %q", outcome.Status)
	}
	return nil
}

func addOutcome(target *counts, outcome *fileOutcome) {
	target.Files++
	if outcome.Go.Status == "ok" {
		target.GoSucceeded++
		target.SourceSymbols += outcome.Go.SourceSymbolCount
		target.Nodes += outcome.Go.NodeCount
		target.Tables += outcome.Go.TableCount
		target.SymbolRecords += outcome.Go.SymbolRecordCount
		target.Diagnostics += outcome.Go.DiagnosticCount
		target.ExternalNodes += outcome.Go.ExternalNodeCount
		target.Flows += outcome.Go.FlowCount
		target.FlowSlots += outcome.Go.FlowSlotCount
		target.ModuleAugmentations += outcome.Go.ModuleAugmentationCount
		target.PatternAmbientModules += outcome.Go.PatternAmbientModuleCount
	}
	if outcome.CSharp != nil && outcome.CSharp.Status == "ok" {
		target.CSharpSucceeded++
	}
	switch outcome.Status {
	case "pass":
		target.Passed++
	case "mismatch":
		target.Mismatched++
		target.Failed++
	case "probe_failure":
		target.ProbeFailures++
		target.Failed++
		switch classifyTransport(outcome) {
		case "timeout":
			target.Timeouts++
		case "crash":
			target.Crashes++
		case "protocol":
			target.ProtocolFailures++
		case "error":
			target.ProbeErrors++
		}
	}
}

func classifyTransport(outcome *fileOutcome) string {
	summaries := []probeSummary{outcome.Go}
	if outcome.CSharp != nil {
		summaries = append(summaries, *outcome.CSharp)
	}
	priority := []string{"timeout", "crash", "protocol", "start_failed", "error"}
	for _, wanted := range priority {
		for _, summary := range summaries {
			if summary.Status == wanted {
				if wanted == "start_failed" {
					return "protocol"
				}
				return wanted
			}
		}
	}
	return ""
}

func collectProbeErrors(report *gapReport, summary *probeSummary) {
	if summary.Status == "ok" {
		return
	}
	if summary.ErrorClass != "" {
		report.ProbeErrorClasses[summary.ErrorClass]++
	}
	if summary.ErrorStage != "" {
		report.ProbeErrorStages[summary.ErrorStage]++
	}
}

func finalizeGroups(groups map[string]*counts) []groupReport {
	keys := make([]string, 0, len(groups))
	for key := range groups {
		keys = append(keys, key)
	}
	sort.Strings(keys)
	result := make([]groupReport, 0, len(keys))
	for _, key := range keys {
		result = append(result, groupReport{Name: key, counts: *groups[key]})
	}
	return result
}

func summarizeProbeForGap(summary probeSummary) probeGapSummary {
	return probeGapSummary{
		Status:     summary.Status,
		ErrorClass: summary.ErrorClass,
		ErrorStage: summary.ErrorStage,
		ErrorType:  summary.ErrorType,
		Message:    summary.Message,
	}
}

func cloneDiff(diff *fieldDiff) *fieldDiff {
	if diff == nil {
		return nil
	}
	copy := *diff
	return &copy
}

func readCoordinatorSummary(path string) (coordinatorSummary, error) {
	data, err := os.ReadFile(path)
	if err != nil {
		return coordinatorSummary{}, fmt.Errorf("read coordinator summary: %w", err)
	}
	var summary coordinatorSummary
	if err := json.Unmarshal(data, &summary); err != nil {
		return coordinatorSummary{}, fmt.Errorf("decode coordinator summary: %w", err)
	}
	if summary.SchemaVersion != 1 || summary.Mode != "compare" {
		return coordinatorSummary{}, errors.New("coordinator summary has an unexpected schema or mode")
	}
	return summary, nil
}

func validateCoordinatorSummary(report *gapReport, summary coordinatorSummary) error {
	checks := []struct {
		name string
		want int64
		got  int64
	}{
		{"files", report.Totals.Files, summary.Files},
		{"passed", report.Totals.Passed, summary.Passed},
		{"mismatched", report.Totals.Mismatched, summary.Mismatched},
		{"probeFailures", report.Totals.ProbeFailures, summary.ProbeFailures},
		{"failed", report.Totals.Failed, summary.Failed},
		{"timeouts", report.Totals.Timeouts, summary.Timeouts},
		{"crashes", report.Totals.Crashes, summary.Crashes},
		{"protocolFailures", report.Totals.ProtocolFailures, summary.ProtocolFailures},
		{"probeErrors", report.Totals.ProbeErrors, summary.ProbeErrors},
		{"goSucceeded", report.Totals.GoSucceeded, summary.GoSucceeded},
		{"csharpSucceeded", report.Totals.CSharpSucceeded, summary.CSharpSucceeded},
		{"sourceSymbols", report.Totals.SourceSymbols, summary.SourceSymbols},
		{"nodes", report.Totals.Nodes, summary.Nodes},
		{"tables", report.Totals.Tables, summary.Tables},
		{"symbolRecords", report.Totals.SymbolRecords, summary.SymbolRecords},
		{"diagnostics", report.Totals.Diagnostics, summary.Diagnostics},
		{"externalNodes", report.Totals.ExternalNodes, summary.ExternalNodes},
		{"flows", report.Totals.Flows, summary.Flows},
		{"flowSlots", report.Totals.FlowSlots, summary.FlowSlots},
		{"moduleAugmentations", report.Totals.ModuleAugmentations, summary.ModuleAugmentations},
		{"patternAmbientModules", report.Totals.PatternAmbientModules, summary.PatternAmbientModules},
	}
	for _, check := range checks {
		if check.want != check.got {
			return fmt.Errorf("report %s=%d disagrees with coordinator summary %d", check.name, check.want, check.got)
		}
	}
	if err := compareCountMaps("coordinator failure class", summary.FailureClasses, report.FailureClasses); err != nil {
		return err
	}
	return nil
}

func collectFeatureCoverage(directory string, manifest manifestData) (*featureCoverage, error) {
	features := &featureCoverage{}
	for _, sample := range manifest.Samples {
		data, err := os.ReadFile(filepath.Join(directory, filepath.FromSlash(sample.File)))
		if err != nil {
			return nil, fmt.Errorf("read sample %s: %w", sample.File, err)
		}
		digest := sha256.Sum256(data)
		if int64(len(data)) != sample.Bytes || hex.EncodeToString(digest[:]) != sample.SHA256 {
			return nil, fmt.Errorf("sample %s does not match the manifest digest", sample.File)
		}
		content := string(data)
		requireCount := int64(len(requireCallPattern.FindAllStringIndex(content, -1)))
		if requireCount > 0 {
			features.SamplesWithRequireCall++
			features.RequireCallOccurrences += requireCount
		}
		moduleExportsCount := int64(strings.Count(content, "module.exports"))
		if moduleExportsCount > 0 {
			features.SamplesWithModuleExports++
			features.ModuleExportsOccurrences += moduleExportsCount
		}
		exportsDotCount := int64(strings.Count(content, "exports."))
		if exportsDotCount > 0 {
			features.SamplesWithExportsDot++
			features.ExportsDotOccurrences += exportsDotCount
		}
		esModuleCount := int64(len(esModuleLinePattern.FindAllStringIndex(content, -1)))
		if esModuleCount > 0 {
			features.SamplesWithEsModuleLine++
			features.EsModuleLineOccurrences += esModuleCount
		}
		jsdocCommentCount := int64(len(jsdocCommentPattern.FindAllStringIndex(content, -1)))
		if jsdocCommentCount > 0 {
			features.SamplesWithJSDocComment++
			features.JSDocCommentOccurrences += jsdocCommentCount
		}
		jsdocTagCount := int64(len(jsdocTagPattern.FindAllStringIndex(content, -1)))
		if jsdocTagCount > 0 {
			features.SamplesWithJSDocTag++
			features.JSDocTagOccurrences += jsdocTagCount
		}
	}
	return features, nil
}

func cloneCounts(source map[string]int64) map[string]int64 {
	result := make(map[string]int64, len(source))
	for key, value := range source {
		result[key] = value
	}
	return result
}

func writeReport(opts options, report *gapReport, failures [][]byte) error {
	if dir := filepath.Dir(opts.outputPath); dir != "." {
		if err := os.MkdirAll(dir, 0o755); err != nil {
			return fmt.Errorf("create gap summary directory: %w", err)
		}
	}
	encoded, err := json.MarshalIndent(report, "", "  ")
	if err != nil {
		return fmt.Errorf("encode gap summary: %w", err)
	}
	encoded = append(encoded, '\n')
	if err := os.WriteFile(opts.outputPath, encoded, 0o644); err != nil {
		return fmt.Errorf("write gap summary: %w", err)
	}
	if opts.failuresPath != "" {
		if dir := filepath.Dir(opts.failuresPath); dir != "." {
			if err := os.MkdirAll(dir, 0o755); err != nil {
				return fmt.Errorf("create failures directory: %w", err)
			}
		}
		var builder bytes.Buffer
		for _, line := range failures {
			builder.Write(line)
			builder.WriteByte('\n')
		}
		if err := os.WriteFile(opts.failuresPath, builder.Bytes(), 0o644); err != nil {
			return fmt.Errorf("write failures report: %w", err)
		}
	}
	return nil
}

func printSummary(report *gapReport) {
	fmt.Printf("GAP_SUMMARY files=%d passed=%d mismatched=%d probeFailures=%d failed=%d coverageComplete=%t\n",
		report.Totals.Files, report.Totals.Passed, report.Totals.Mismatched, report.Totals.ProbeFailures, report.Totals.Failed, report.Coverage.Complete)
	for _, group := range report.ByCategory {
		fmt.Printf("CATEGORY %s files=%d passed=%d failed=%d nodes=%d symbols=%d tables=%d diagnostics=%d flows=%d\n",
			group.Name, group.Files, group.Passed, group.Failed, group.Nodes, group.SourceSymbols, group.Tables, group.Diagnostics, group.Flows)
	}
	for _, group := range report.ByExtension {
		fmt.Printf("EXTENSION %s files=%d passed=%d failed=%d\n", group.Name, group.Files, group.Passed, group.Failed)
	}
	fmt.Printf("FAILURE_CLASSES unique=%d mismatchFields=%d firstDifferenceClasses=%d probeErrorClasses=%d\n",
		len(report.FailureClasses), len(report.MismatchFields), len(report.FirstDifferenceClasses), len(report.ProbeErrorClasses))
	if report.FeatureCoverage != nil {
		features := report.FeatureCoverage
		fmt.Printf("FEATURES requireCalls=%d moduleExports=%d exportsDot=%d esModuleLines=%d jsdocComments=%d jsdocTags=%d\n",
			features.RequireCallOccurrences, features.ModuleExportsOccurrences, features.ExportsDotOccurrences,
			features.EsModuleLineOccurrences, features.JSDocCommentOccurrences, features.JSDocTagOccurrences)
	}
}

func isLowerHexSHA256(value string) bool {
	if len(value) != 64 {
		return false
	}
	for _, r := range value {
		if !(r >= '0' && r <= '9' || r >= 'a' && r <= 'f') {
			return false
		}
	}
	return true
}
