// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Compares the C# progress probe's real per-file diagnostics with the matching
// files from the full-project Go semantic diagnostic observation.

package main

import (
	"encoding/json"
	"flag"
	"fmt"
	"io"
	"os"
	"slices"
	"strings"
)

const (
	schemaVersion   = 1
	upstreamVersion = "7.1.2"
	upstreamCommit  = "715a8bf8d11b6ffac48be74167ea8caefa09e7a7"
	goReportKind    = "tscs-check-corpus-go-report"
	csharpKind      = "tscs-check-corpus-csharp-progress"
	reportKind      = "tscs-check-corpus-csharp-diagnostic-comparison"
	summaryKind     = "tscs-check-corpus-csharp-diagnostic-comparison-summary"
)

var comparedFields = []string{
	"file",
	"pos",
	"end",
	"len",
	"code",
	"category",
	"source",
	"message",
	"messageText",
	"messageKey",
	"messageArgs",
	"messageChain",
	"relatedInformation",
	"reportsUnnecessary",
	"reportsDeprecated",
	"skippedOnNoEmit",
	"repopulateInfo",
}

type upstreamIdentity struct {
	Version string `json:"version"`
	Commit  string `json:"commit"`
}

type repopulateDiagnosticObservation struct {
	Kind            int    `json:"kind"`
	ModuleReference string `json:"moduleReference"`
	Mode            int    `json:"mode"`
	PackageName     string `json:"packageName"`
}

type diagnosticObservation struct {
	File               string                           `json:"file"`
	Pos                int                              `json:"pos"`
	End                int                              `json:"end"`
	Len                int                              `json:"len"`
	Code               int32                            `json:"code"`
	Category           int32                            `json:"category"`
	Source             string                           `json:"source"`
	Message            string                           `json:"message"`
	MessageText        string                           `json:"messageText"`
	MessageKey         string                           `json:"messageKey"`
	MessageArgs        []string                         `json:"messageArgs"`
	MessageChain       []diagnosticObservation          `json:"messageChain"`
	RelatedInformation []diagnosticObservation          `json:"relatedInformation"`
	ReportsUnnecessary bool                             `json:"reportsUnnecessary"`
	ReportsDeprecated  bool                             `json:"reportsDeprecated"`
	SkippedOnNoEmit    bool                             `json:"skippedOnNoEmit"`
	RepopulateInfo     *repopulateDiagnosticObservation `json:"repopulateInfo"`
}

type goMeasurement struct {
	Language           string `json:"language"`
	ComparedWithCsharp bool   `json:"comparedWithCsharp"`
	RunsPerProject     int    `json:"runsPerProject"`
	FullProgram        bool   `json:"fullProgram"`
	SingleThreaded     bool   `json:"singleThreaded"`
	PositionUnit       string `json:"positionUnit"`
	TextRange          string `json:"textRange"`
}

type fileStats struct {
	CheckedFiles               int `json:"checkedFiles"`
	CheckedNonDeclarationFiles int `json:"checkedNonDeclarationFiles"`
}

type goCorpus struct {
	Label                      string                  `json:"label"`
	ConfigSha256               string                  `json:"configSha256"`
	OK                         bool                    `json:"ok"`
	ErrorKind                  string                  `json:"errorKind"`
	Error                      string                  `json:"error"`
	ConfigDiagnosticCount      int                     `json:"configDiagnosticCount"`
	SemanticDiagnosticCount    int                     `json:"semanticDiagnosticCount"`
	GlobalDiagnosticCount      int                     `json:"globalDiagnosticCount"`
	DiagnosticCount            int                     `json:"diagnosticCount"`
	FileStats                  fileStats               `json:"fileStats"`
	CheckedFiles               []string                `json:"checkedFiles"`
	CheckedNonDeclarationFiles []string                `json:"checkedNonDeclarationFiles"`
	Diagnostics                []diagnosticObservation `json:"diagnostics"`
}

type goReport struct {
	SchemaVersion int              `json:"schemaVersion"`
	Kind          string           `json:"kind"`
	Upstream      upstreamIdentity `json:"upstream"`
	Measurement   goMeasurement    `json:"measurement"`
	Corpora       []goCorpus       `json:"corpora"`
}

type csharpMeasurement struct {
	Language                   string `json:"language"`
	Runtime                    string `json:"runtime"`
	Mode                       string `json:"mode"`
	FullProgram                bool   `json:"fullProgram"`
	GoSemanticBaselineRepeated bool   `json:"goSemanticBaselineRepeated"`
	GoComparisonPerformed      bool   `json:"goComparisonPerformed"`
}

type failureObservation struct {
	Stage          string `json:"stage"`
	Classification string `json:"classification"`
	ExceptionType  string `json:"exceptionType"`
	Method         string `json:"method"`
	SourceFile     string `json:"sourceFile"`
	Line           *int   `json:"line"`
	Branch         string `json:"branch"`
	Message        string `json:"message"`
}

type csharpFile struct {
	File            string                  `json:"file"`
	Status          string                  `json:"status"`
	Classification  string                  `json:"classification"`
	Branch          string                  `json:"branch"`
	Method          string                  `json:"method"`
	SourceFile      string                  `json:"sourceFile"`
	Line            *int                    `json:"line"`
	DiagnosticCount int                     `json:"diagnosticCount"`
	Diagnostics     []diagnosticObservation `json:"diagnostics"`
}

type csharpSweep struct {
	Completed                bool         `json:"completed"`
	TotalNonDeclarationFiles int          `json:"totalNonDeclarationFiles"`
	AttemptedFiles           int          `json:"attemptedFiles"`
	CheckedFiles             int          `json:"checkedFiles"`
	UnsupportedFiles         int          `json:"unsupportedFiles"`
	UnexpectedFailureFiles   int          `json:"unexpectedFailureFiles"`
	TotalDiagnostics         int          `json:"totalDiagnostics"`
	Files                    []csharpFile `json:"files"`
}

type csharpCorpus struct {
	Label            string              `json:"label"`
	ConfigSha256     string              `json:"configSha256"`
	Outcome          string              `json:"outcome"`
	SemanticComplete bool                `json:"semanticComplete"`
	SourceCheckSweep *csharpSweep        `json:"sourceCheckSweep"`
	Failure          *failureObservation `json:"failure"`
}

type csharpReport struct {
	SchemaVersion int               `json:"schemaVersion"`
	Kind          string            `json:"kind"`
	Upstream      upstreamIdentity  `json:"upstream"`
	Measurement   csharpMeasurement `json:"measurement"`
	Corpora       []csharpCorpus    `json:"corpora"`
}

type groupCounts struct {
	CheckedMatched   int `json:"checkedMatched"`
	CheckedDifferent int `json:"checkedDifferent"`
	Unsupported      int `json:"unsupported"`
	Unexpected       int `json:"unexpected"`
}

type comparisonMeasurement struct {
	Language       string   `json:"language"`
	RunsPerProject int      `json:"runsPerProject"`
	GoFullProgram  bool     `json:"goFullProgram"`
	PositionUnit   string   `json:"positionUnit"`
	TextRange      string   `json:"textRange"`
	Scope          string   `json:"scope"`
	ComparedFields []string `json:"comparedFields"`
}

type diagnosticDifference struct {
	DiagnosticIndex int    `json:"diagnosticIndex"`
	Field           string `json:"field"`
	Go              any    `json:"go"`
	Csharp          any    `json:"csharp"`
}

type fileFailure struct {
	Classification string `json:"classification"`
	Branch         string `json:"branch"`
	Method         string `json:"method"`
	SourceFile     string `json:"sourceFile"`
	Line           *int   `json:"line"`
}

type fileComparison struct {
	File                  string                  `json:"file"`
	CsharpStatus          string                  `json:"csharpStatus"`
	Reason                string                  `json:"reason"`
	GoDiagnosticCount     int                     `json:"goDiagnosticCount"`
	CsharpDiagnosticCount int                     `json:"csharpDiagnosticCount"`
	GoDiagnostics         []diagnosticObservation `json:"goDiagnostics"`
	CsharpDiagnostics     []diagnosticObservation `json:"csharpDiagnostics"`
	Differences           []diagnosticDifference  `json:"differences"`
	Failure               *fileFailure            `json:"failure"`
}

type corpusComparison struct {
	Label                               string           `json:"label"`
	ConfigSha256                        string           `json:"configSha256"`
	GoOK                                bool             `json:"goOk"`
	GoErrorKind                         string           `json:"goErrorKind"`
	GoError                             string           `json:"goError"`
	GoConfigDiagnostics                 int              `json:"goConfigDiagnosticCount"`
	GoCheckedFileCount                  int              `json:"goCheckedFileCount"`
	GoCheckedDeclarationFileCount       int              `json:"goCheckedDeclarationFileCount"`
	GoCheckedDeclarationDiagnosticCount int              `json:"goCheckedDeclarationDiagnosticCount"`
	GoDiagnosticCount                   int              `json:"goDiagnosticCount"`
	CsharpOutcome                       string           `json:"csharpOutcome"`
	CsharpSemanticComplete              bool             `json:"csharpSemanticComplete"`
	CsharpAttemptedFiles                int              `json:"csharpAttemptedFiles"`
	CsharpCheckedFiles                  int              `json:"csharpCheckedFiles"`
	ObservationComplete                 bool             `json:"observationComplete"`
	Matched                             bool             `json:"matched"`
	Outcome                             string           `json:"outcome"`
	Counts                              groupCounts      `json:"counts"`
	CheckedMatched                      []fileComparison `json:"checkedMatched"`
	CheckedDifferent                    []fileComparison `json:"checkedDifferent"`
	Unsupported                         []fileComparison `json:"unsupported"`
	Unexpected                          []fileComparison `json:"unexpected"`
}

type comparisonReport struct {
	SchemaVersion       int                   `json:"schemaVersion"`
	Kind                string                `json:"kind"`
	Upstream            upstreamIdentity      `json:"upstream"`
	Measurement         comparisonMeasurement `json:"measurement"`
	Totals              groupCounts           `json:"totals"`
	ObservationComplete bool                  `json:"observationComplete"`
	Matched             bool                  `json:"matched"`
	Outcome             string                `json:"outcome"`
	Corpora             []corpusComparison    `json:"corpora"`
}

type summaryCorpus struct {
	Label               string      `json:"label"`
	ConfigSha256        string      `json:"configSha256"`
	Outcome             string      `json:"outcome"`
	ObservationComplete bool        `json:"observationComplete"`
	Matched             bool        `json:"matched"`
	Counts              groupCounts `json:"counts"`
	CheckedMatched      []string    `json:"checkedMatched"`
	CheckedDifferent    []string    `json:"checkedDifferent"`
	Unsupported         []string    `json:"unsupported"`
	Unexpected          []string    `json:"unexpected"`
}

type comparisonSummary struct {
	SchemaVersion       int                   `json:"schemaVersion"`
	Kind                string                `json:"kind"`
	Upstream            upstreamIdentity      `json:"upstream"`
	Measurement         comparisonMeasurement `json:"measurement"`
	Totals              groupCounts           `json:"totals"`
	ObservationComplete bool                  `json:"observationComplete"`
	Matched             bool                  `json:"matched"`
	Outcome             string                `json:"outcome"`
	Corpora             []summaryCorpus       `json:"corpora"`
}

func main() {
	goReportPath := flag.String("go-report", "", "path to the full Go check-corpus report")
	csharpReportPath := flag.String("csharp-report", "", "path to the full C# progress report")
	reportPath := flag.String("report", "", "path for the full comparison report")
	summaryPath := flag.String("summary", "", "optional path for the compact comparison summary")
	flag.Parse()
	if *goReportPath == "" || *csharpReportPath == "" || *reportPath == "" {
		fmt.Fprintln(os.Stderr, "compare-csharp-diagnostics: --go-report, --csharp-report, and --report are required")
		os.Exit(2)
	}

	var goValue goReport
	if err := decodeJSON(*goReportPath, &goValue); err != nil {
		fmt.Fprintln(os.Stderr, "compare-csharp-diagnostics:", err)
		os.Exit(1)
	}
	var csharpValue csharpReport
	if err := decodeJSON(*csharpReportPath, &csharpValue); err != nil {
		fmt.Fprintln(os.Stderr, "compare-csharp-diagnostics:", err)
		os.Exit(1)
	}
	comparison, err := compareReports(goValue, csharpValue)
	if err != nil {
		fmt.Fprintln(os.Stderr, "compare-csharp-diagnostics:", err)
		os.Exit(1)
	}
	if err := writeJSON(*reportPath, comparison, true); err != nil {
		fmt.Fprintln(os.Stderr, "compare-csharp-diagnostics: write report:", err)
		os.Exit(1)
	}
	if *summaryPath != "" {
		if err := writeJSON(*summaryPath, summarize(comparison), true); err != nil {
			fmt.Fprintln(os.Stderr, "compare-csharp-diagnostics: write summary:", err)
			os.Exit(1)
		}
	}
}

func compareReports(goValue goReport, csharpValue csharpReport) (comparisonReport, error) {
	upstream := upstreamIdentity{Version: upstreamVersion, Commit: upstreamCommit}
	if err := validateReports(goValue, csharpValue); err != nil {
		return comparisonReport{}, err
	}

	result := comparisonReport{
		SchemaVersion: schemaVersion,
		Kind:          reportKind,
		Upstream:      upstream,
		Measurement: comparisonMeasurement{
			Language:       "go-csharp",
			RunsPerProject: 1,
			GoFullProgram:  true,
			PositionUnit:   "utf8-byte-offset",
			TextRange:      "half-open",
			Scope:          "csharp-checked-files-against-go-full-program",
			ComparedFields: slices.Clone(comparedFields),
		},
		Corpora: make([]corpusComparison, 0, 2),
	}
	for index := range goValue.Corpora {
		corpus, err := compareCorpus(goValue.Corpora[index], csharpValue.Corpora[index])
		if err != nil {
			return comparisonReport{}, fmt.Errorf("%s: %w", goValue.Corpora[index].Label, err)
		}
		result.Corpora = append(result.Corpora, corpus)
		addCounts(&result.Totals, corpus.Counts)
	}
	result.ObservationComplete = len(result.Corpora) == 2 &&
		result.Corpora[0].ObservationComplete && result.Corpora[1].ObservationComplete
	result.Matched = result.ObservationComplete && result.Totals.CheckedDifferent == 0
	result.Outcome = aggregateOutcome(result.Corpora, result.Matched)
	return result, nil
}

func validateReports(goValue goReport, csharpValue csharpReport) error {
	if goValue.SchemaVersion != schemaVersion || goValue.Kind != goReportKind {
		return fmt.Errorf("unexpected Go report schema %d / kind %q", goValue.SchemaVersion, goValue.Kind)
	}
	if csharpValue.SchemaVersion != schemaVersion || csharpValue.Kind != csharpKind {
		return fmt.Errorf("unexpected C# report schema %d / kind %q", csharpValue.SchemaVersion, csharpValue.Kind)
	}
	expected := upstreamIdentity{Version: upstreamVersion, Commit: upstreamCommit}
	if goValue.Upstream != expected || csharpValue.Upstream != expected {
		return fmt.Errorf("upstream identity mismatch: go=%+v csharp=%+v", goValue.Upstream, csharpValue.Upstream)
	}
	measurement := goValue.Measurement
	if measurement.Language != "go" || measurement.ComparedWithCsharp || measurement.RunsPerProject != 1 ||
		!measurement.FullProgram || !measurement.SingleThreaded || measurement.PositionUnit != "utf8-byte-offset" ||
		measurement.TextRange != "half-open" {
		return errorsf("Go report does not describe one single-threaded full-program UTF-8 byte-offset observation")
	}
	csharpMeasure := csharpValue.Measurement
	if csharpMeasure.Language != "csharp" || csharpMeasure.Runtime != "net11.0" ||
		csharpMeasure.Mode != "fixed-locked-projects" || !csharpMeasure.FullProgram ||
		csharpMeasure.GoSemanticBaselineRepeated || csharpMeasure.GoComparisonPerformed {
		return errorsf("C# report does not describe the fixed-project per-file progress observation")
	}
	if len(goValue.Corpora) != 2 || len(csharpValue.Corpora) != 2 {
		return errorsf("both reports must contain exactly vue and hono")
	}
	for index, label := range []string{"vue", "hono"} {
		goCorpus := goValue.Corpora[index]
		csharpCorpus := csharpValue.Corpora[index]
		if goCorpus.Label != label || csharpCorpus.Label != label {
			return fmt.Errorf("corpus[%d] label: go=%q csharp=%q want=%q", index, goCorpus.Label, csharpCorpus.Label, label)
		}
		if goCorpus.ConfigSha256 == "" || goCorpus.ConfigSha256 != csharpCorpus.ConfigSha256 {
			return fmt.Errorf("%s: config hash mismatch or missing: go=%q csharp=%q", label, goCorpus.ConfigSha256, csharpCorpus.ConfigSha256)
		}
		if goCorpus.OK {
			if goCorpus.CheckedFiles == nil || goCorpus.CheckedNonDeclarationFiles == nil {
				return fmt.Errorf("%s: Go checkedFiles and checkedNonDeclarationFiles must be present", label)
			}
			if len(goCorpus.CheckedFiles) != goCorpus.FileStats.CheckedFiles {
				return fmt.Errorf("%s: Go checkedFiles length %d != checkedFiles %d", label, len(goCorpus.CheckedFiles), goCorpus.FileStats.CheckedFiles)
			}
			for fileIndex, file := range goCorpus.CheckedFiles {
				if file == "" {
					return fmt.Errorf("%s: Go checkedFiles[%d] is empty", label, fileIndex)
				}
				if fileIndex > 0 && strings.Compare(goCorpus.CheckedFiles[fileIndex-1], file) >= 0 {
					return fmt.Errorf("%s: Go checkedFiles are not strictly sorted at %d", label, fileIndex)
				}
			}
			if len(goCorpus.CheckedNonDeclarationFiles) != goCorpus.FileStats.CheckedNonDeclarationFiles {
				return fmt.Errorf("%s: Go checkedNonDeclarationFiles length %d != checkedNonDeclarationFiles %d", label, len(goCorpus.CheckedNonDeclarationFiles), goCorpus.FileStats.CheckedNonDeclarationFiles)
			}
			checkedSet := make(map[string]struct{}, len(goCorpus.CheckedFiles))
			for _, file := range goCorpus.CheckedFiles {
				checkedSet[file] = struct{}{}
			}
			for fileIndex, file := range goCorpus.CheckedNonDeclarationFiles {
				if file == "" {
					return fmt.Errorf("%s: Go checkedNonDeclarationFiles[%d] is empty", label, fileIndex)
				}
				if fileIndex > 0 && strings.Compare(goCorpus.CheckedNonDeclarationFiles[fileIndex-1], file) >= 0 {
					return fmt.Errorf("%s: Go checkedNonDeclarationFiles are not strictly sorted at %d", label, fileIndex)
				}
				if _, found := checkedSet[file]; !found {
					return fmt.Errorf("%s: Go checkedNonDeclarationFiles[%d] %q is not in checkedFiles", label, fileIndex, file)
				}
			}
			if len(goCorpus.Diagnostics) != goCorpus.DiagnosticCount {
				return fmt.Errorf("%s: Go diagnosticCount %d != diagnostics length %d", label, goCorpus.DiagnosticCount, len(goCorpus.Diagnostics))
			}
			for diagnosticIndex, diagnostic := range goCorpus.Diagnostics {
				if err := validateObservation(diagnostic, fmt.Sprintf("Go diagnostics[%d]", diagnosticIndex)); err != nil {
					return fmt.Errorf("%s: %w", label, err)
				}
			}
		}
	}
	return nil
}

func compareCorpus(goCorpus goCorpus, csharpCorpus csharpCorpus) (corpusComparison, error) {
	result := corpusComparison{
		Label:                         goCorpus.Label,
		ConfigSha256:                  goCorpus.ConfigSha256,
		GoOK:                          goCorpus.OK,
		GoErrorKind:                   goCorpus.ErrorKind,
		GoError:                       goCorpus.Error,
		GoConfigDiagnostics:           goCorpus.ConfigDiagnosticCount,
		GoCheckedFileCount:            len(goCorpus.CheckedFiles),
		GoCheckedDeclarationFileCount: len(goCorpus.CheckedFiles) - len(goCorpus.CheckedNonDeclarationFiles),
		GoDiagnosticCount:             len(goCorpus.Diagnostics),
		CsharpOutcome:                 csharpCorpus.Outcome,
		CsharpSemanticComplete:        csharpCorpus.SemanticComplete,
		CheckedMatched:                []fileComparison{},
		CheckedDifferent:              []fileComparison{},
		Unsupported:                   []fileComparison{},
		Unexpected:                    []fileComparison{},
	}
	if !goCorpus.OK {
		if csharpCorpus.SourceCheckSweep != nil && csharpCorpus.SourceCheckSweep.Files != nil {
			for _, file := range csharpCorpus.SourceCheckSweep.Files {
				entry := newFileComparison(file.File, file.Status, file.Diagnostics)
				entry.Reason = "go_corpus_failed:" + goCorpus.ErrorKind
				entry.Failure = failureFromCsharpFile(file)
				result.Unexpected = append(result.Unexpected, entry)
			}
		}
		if len(result.Unexpected) == 0 {
			entry := newFileComparison("", "unavailable", []diagnosticObservation{})
			entry.Reason = "go_corpus_failed:" + goCorpus.ErrorKind
			result.Unexpected = append(result.Unexpected, entry)
		}
		finalizeCorpus(&result)
		return result, nil
	}
	if csharpCorpus.SourceCheckSweep == nil {
		entry := newFileComparison("", "unavailable", []diagnosticObservation{})
		entry.Reason = "csharp_source_check_sweep_missing"
		entry.Failure = failureFromCorpus(csharpCorpus.Failure)
		result.Unexpected = append(result.Unexpected, entry)
		finalizeCorpus(&result)
		return result, nil
	}

	sweep := csharpCorpus.SourceCheckSweep
	if sweep.Files == nil {
		return corpusComparison{}, errorsf("C# sourceCheckSweep.files is missing; pass the full report, not the compact summary")
	}
	if err := validateCsharpSweep(goCorpus.Label, csharpCorpus, sweep); err != nil {
		return corpusComparison{}, err
	}
	result.CsharpAttemptedFiles = sweep.AttemptedFiles
	result.CsharpCheckedFiles = sweep.CheckedFiles

	goChecked := make(map[string]struct{}, len(goCorpus.CheckedFiles))
	for _, file := range goCorpus.CheckedFiles {
		goChecked[file] = struct{}{}
	}
	goNonDeclarationChecked := make(map[string]struct{}, len(goCorpus.CheckedNonDeclarationFiles))
	for _, file := range goCorpus.CheckedNonDeclarationFiles {
		goNonDeclarationChecked[file] = struct{}{}
	}
	goByFile := make(map[string][]diagnosticObservation)
	var unlocated []diagnosticObservation
	for _, diagnostic := range goCorpus.Diagnostics {
		if diagnostic.File == "" {
			unlocated = append(unlocated, diagnostic)
			continue
		}
		goByFile[diagnostic.File] = append(goByFile[diagnostic.File], diagnostic)
	}

	seenGoFiles := make(map[string]struct{}, len(sweep.Files))
	for _, file := range sweep.Files {
		goDiagnostics := nonNilDiagnostics(goByFile[file.File])
		csharpDiagnostics := file.Diagnostics
		entry := newFileComparison(file.File, file.Status, csharpDiagnostics)
		entry.GoDiagnostics = goDiagnostics
		entry.GoDiagnosticCount = len(goDiagnostics)
		entry.CsharpDiagnosticCount = len(csharpDiagnostics)
		entry.Failure = failureFromCsharpFile(file)
		if _, inGoChecked := goNonDeclarationChecked[file.File]; !inGoChecked {
			entry.Reason = "csharp_file_not_in_go_checked_files"
			difference := diagnosticDifference{
				DiagnosticIndex: -1,
				Field:           "checkedFileMembership",
				Go:              false,
				Csharp:          true,
			}
			entry.Differences = []diagnosticDifference{difference}
			result.Unexpected = append(result.Unexpected, entry)
			continue
		}
		seenGoFiles[file.File] = struct{}{}

		switch file.Status {
		case "checked":
			entry.Differences = compareDiagnosticLists(goDiagnostics, csharpDiagnostics)
			if len(entry.Differences) == 0 {
				result.CheckedMatched = append(result.CheckedMatched, entry)
			} else {
				result.CheckedDifferent = append(result.CheckedDifferent, entry)
			}
		case "unsupported":
			entry.Reason = fileFailureReason(file.Classification, file.Branch)
			result.Unsupported = append(result.Unsupported, entry)
		case "unexpected_error":
			entry.Reason = fileFailureReason(file.Classification, file.Branch)
			result.Unexpected = append(result.Unexpected, entry)
		default:
			return corpusComparison{}, fmt.Errorf("unsupported C# file status %q for %q", file.Status, file.File)
		}
	}

	for _, goFile := range goCorpus.CheckedNonDeclarationFiles {
		if _, seen := seenGoFiles[goFile]; seen {
			continue
		}
		goDiagnostics := nonNilDiagnostics(goByFile[goFile])
		entry := newFileComparison(goFile, "missing", []diagnosticObservation{})
		entry.Reason = "go_checked_file_missing_from_csharp_files"
		entry.GoDiagnostics = goDiagnostics
		entry.GoDiagnosticCount = len(goDiagnostics)
		entry.Differences = []diagnosticDifference{{
			DiagnosticIndex: -1,
			Field:           "checkedFileMembership",
			Go:              true,
			Csharp:          false,
		}}
		result.Unexpected = append(result.Unexpected, entry)
	}

	goDiagnosticFiles := make([]string, 0, len(goByFile))
	for goFile := range goByFile {
		goDiagnosticFiles = append(goDiagnosticFiles, goFile)
	}
	slices.Sort(goDiagnosticFiles)
	for _, goFile := range goDiagnosticFiles {
		goDiagnostics := goByFile[goFile]
		if _, checked := goNonDeclarationChecked[goFile]; checked {
			continue
		}
		if _, checkedDeclaration := goChecked[goFile]; checkedDeclaration {
			result.GoCheckedDeclarationDiagnosticCount += len(goDiagnostics)
			continue
		}
		entry := newFileComparison(goFile, "not_applicable", []diagnosticObservation{})
		entry.Reason = "go_diagnostic_file_not_in_go_checked_files"
		entry.GoDiagnostics = nonNilDiagnostics(goDiagnostics)
		entry.GoDiagnosticCount = len(goDiagnostics)
		entry.Differences = []diagnosticDifference{{
			DiagnosticIndex: -1,
			Field:           "checkedFileMembership",
			Go:              true,
			Csharp:          false,
		}}
		result.Unexpected = append(result.Unexpected, entry)
	}
	if len(unlocated) != 0 {
		entry := newFileComparison("", "not_applicable", []diagnosticObservation{})
		entry.Reason = "go_unlocated_diagnostics_outside_checked_file_scope"
		entry.GoDiagnostics = nonNilDiagnostics(unlocated)
		entry.GoDiagnosticCount = len(unlocated)
		entry.Differences = []diagnosticDifference{{
			DiagnosticIndex: -1,
			Field:           "checkedFileMembership",
			Go:              "unlocated",
			Csharp:          "not-compared",
		}}
		result.Unexpected = append(result.Unexpected, entry)
	}

	finalizeCorpus(&result)
	return result, nil
}

func validateCsharpSweep(label string, corpus csharpCorpus, sweep *csharpSweep) error {
	if corpus.SemanticComplete != sweep.Completed {
		return fmt.Errorf("%s: semanticComplete %t != sourceCheckSweep.completed %t", label, corpus.SemanticComplete, sweep.Completed)
	}
	expectedCompleted := sweep.TotalNonDeclarationFiles > 0 && sweep.UnsupportedFiles == 0 && sweep.UnexpectedFailureFiles == 0
	if sweep.Completed != expectedCompleted {
		return fmt.Errorf("%s: sourceCheckSweep.completed is inconsistent with failure counts", label)
	}
	if sweep.AttemptedFiles != len(sweep.Files) {
		return fmt.Errorf("%s: attemptedFiles %d != files length %d", label, sweep.AttemptedFiles, len(sweep.Files))
	}
	if sweep.Completed && (sweep.CheckedFiles != sweep.TotalNonDeclarationFiles || sweep.AttemptedFiles != sweep.TotalNonDeclarationFiles) {
		return fmt.Errorf("%s: completed sweep did not check every non-declaration file", label)
	}
	seen := make(map[string]struct{}, len(sweep.Files))
	var checked, unsupported, unexpected, diagnostics int
	for _, file := range sweep.Files {
		if file.File == "" {
			return fmt.Errorf("%s: C# file entry has an empty path", label)
		}
		if _, exists := seen[file.File]; exists {
			return fmt.Errorf("%s: duplicate C# file entry %q", label, file.File)
		}
		seen[file.File] = struct{}{}
		if file.Diagnostics == nil {
			return fmt.Errorf("%s: %s diagnostics must be an array", label, file.File)
		}
		if file.DiagnosticCount != len(file.Diagnostics) {
			return fmt.Errorf("%s: %s diagnosticCount %d != diagnostics length %d", label, file.File, file.DiagnosticCount, len(file.Diagnostics))
		}
		for diagnosticIndex, diagnostic := range file.Diagnostics {
			if err := validateObservation(diagnostic, fmt.Sprintf("%s %s diagnostics[%d]", label, file.File, diagnosticIndex)); err != nil {
				return err
			}
		}
		diagnostics += len(file.Diagnostics)
		switch file.Status {
		case "checked":
			checked++
		case "unsupported":
			if len(file.Diagnostics) != 0 {
				return fmt.Errorf("%s: unsupported file %s carries diagnostics", label, file.File)
			}
			unsupported++
		case "unexpected_error":
			if len(file.Diagnostics) != 0 {
				return fmt.Errorf("%s: unexpected_error file %s carries diagnostics", label, file.File)
			}
			unexpected++
		default:
			return fmt.Errorf("%s: invalid C# file status %q for %s", label, file.Status, file.File)
		}
	}
	if checked != sweep.CheckedFiles || unsupported != sweep.UnsupportedFiles || unexpected != sweep.UnexpectedFailureFiles {
		return fmt.Errorf("%s: C# sweep file status counts do not match totals", label)
	}
	if checked+unsupported+unexpected != sweep.AttemptedFiles || diagnostics != sweep.TotalDiagnostics {
		return fmt.Errorf("%s: C# sweep totals are inconsistent", label)
	}
	if corpus.SemanticComplete && corpus.Outcome != "checked" {
		return fmt.Errorf("%s: C# semanticComplete=true with outcome %q", label, corpus.Outcome)
	}
	if !corpus.SemanticComplete && corpus.Outcome == "checked" {
		return fmt.Errorf("%s: C# outcome=checked with semanticComplete=false", label)
	}
	return nil
}

func validateObservation(value diagnosticObservation, location string) error {
	if value.Len != value.End-value.Pos {
		return fmt.Errorf("%s: len %d != end-pos %d", location, value.Len, value.End-value.Pos)
	}
	if value.MessageArgs == nil || value.MessageChain == nil || value.RelatedInformation == nil {
		return fmt.Errorf("%s: detail arrays must be present", location)
	}
	for index, item := range value.MessageChain {
		if err := validateObservation(item, fmt.Sprintf("%s messageChain[%d]", location, index)); err != nil {
			return err
		}
	}
	for index, item := range value.RelatedInformation {
		if err := validateObservation(item, fmt.Sprintf("%s relatedInformation[%d]", location, index)); err != nil {
			return err
		}
	}
	return nil
}

func compareDiagnosticLists(goDiagnostics []diagnosticObservation, csharpDiagnostics []diagnosticObservation) []diagnosticDifference {
	differences := make([]diagnosticDifference, 0)
	if len(goDiagnostics) != len(csharpDiagnostics) {
		differences = append(differences, diagnosticDifference{
			DiagnosticIndex: -1,
			Field:           "diagnosticCount",
			Go:              len(goDiagnostics),
			Csharp:          len(csharpDiagnostics),
		})
	}
	limit := min(len(goDiagnostics), len(csharpDiagnostics))
	for index := 0; index < limit; index++ {
		compareObservation(goDiagnostics[index], csharpDiagnostics[index], index, "", &differences)
	}
	return differences
}

func compareObservation(goDiagnostic diagnosticObservation, csharpDiagnostic diagnosticObservation, index int, prefix string, differences *[]diagnosticDifference) {
	addStringDifference := func(field string, goValue string, csharpValue string) {
		if goValue != csharpValue {
			appendDifference(differences, index, prefix+field, goValue, csharpValue)
		}
	}
	addIntDifference := func(field string, goValue int, csharpValue int) {
		if goValue != csharpValue {
			appendDifference(differences, index, prefix+field, goValue, csharpValue)
		}
	}
	addBoolDifference := func(field string, goValue bool, csharpValue bool) {
		if goValue != csharpValue {
			appendDifference(differences, index, prefix+field, goValue, csharpValue)
		}
	}
	addStringDifference("file", goDiagnostic.File, csharpDiagnostic.File)
	addIntDifference("pos", goDiagnostic.Pos, csharpDiagnostic.Pos)
	addIntDifference("end", goDiagnostic.End, csharpDiagnostic.End)
	addIntDifference("len", goDiagnostic.Len, csharpDiagnostic.Len)
	if goDiagnostic.Code != csharpDiagnostic.Code {
		appendDifference(differences, index, prefix+"code", goDiagnostic.Code, csharpDiagnostic.Code)
	}
	if goDiagnostic.Category != csharpDiagnostic.Category {
		appendDifference(differences, index, prefix+"category", goDiagnostic.Category, csharpDiagnostic.Category)
	}
	addStringDifference("source", goDiagnostic.Source, csharpDiagnostic.Source)
	addStringDifference("message", goDiagnostic.Message, csharpDiagnostic.Message)
	addStringDifference("messageText", goDiagnostic.MessageText, csharpDiagnostic.MessageText)
	addStringDifference("messageKey", goDiagnostic.MessageKey, csharpDiagnostic.MessageKey)
	if !slices.Equal(goDiagnostic.MessageArgs, csharpDiagnostic.MessageArgs) {
		appendDifference(differences, index, prefix+"messageArgs", goDiagnostic.MessageArgs, csharpDiagnostic.MessageArgs)
	}
	compareObservationList(goDiagnostic.MessageChain, csharpDiagnostic.MessageChain, index, prefix+"messageChain", differences)
	compareObservationList(goDiagnostic.RelatedInformation, csharpDiagnostic.RelatedInformation, index, prefix+"relatedInformation", differences)
	addBoolDifference("reportsUnnecessary", goDiagnostic.ReportsUnnecessary, csharpDiagnostic.ReportsUnnecessary)
	addBoolDifference("reportsDeprecated", goDiagnostic.ReportsDeprecated, csharpDiagnostic.ReportsDeprecated)
	addBoolDifference("skippedOnNoEmit", goDiagnostic.SkippedOnNoEmit, csharpDiagnostic.SkippedOnNoEmit)
	compareRepopulateInfo(goDiagnostic.RepopulateInfo, csharpDiagnostic.RepopulateInfo, index, prefix+"repopulateInfo", differences)
}

func compareObservationList(goValues []diagnosticObservation, csharpValues []diagnosticObservation, index int, prefix string, differences *[]diagnosticDifference) {
	if len(goValues) != len(csharpValues) {
		appendDifference(differences, index, prefix+".length", len(goValues), len(csharpValues))
	}
	limit := min(len(goValues), len(csharpValues))
	for nestedIndex := 0; nestedIndex < limit; nestedIndex++ {
		compareObservation(goValues[nestedIndex], csharpValues[nestedIndex], index, fmt.Sprintf("%s[%d].", prefix, nestedIndex), differences)
	}
}

func compareRepopulateInfo(goValue *repopulateDiagnosticObservation, csharpValue *repopulateDiagnosticObservation, index int, prefix string, differences *[]diagnosticDifference) {
	if goValue == nil && csharpValue == nil {
		return
	}
	if goValue == nil || csharpValue == nil {
		appendDifference(differences, index, prefix, goValue, csharpValue)
		return
	}
	if goValue.Kind != csharpValue.Kind {
		appendDifference(differences, index, prefix+".kind", goValue.Kind, csharpValue.Kind)
	}
	if goValue.ModuleReference != csharpValue.ModuleReference {
		appendDifference(differences, index, prefix+".moduleReference", goValue.ModuleReference, csharpValue.ModuleReference)
	}
	if goValue.Mode != csharpValue.Mode {
		appendDifference(differences, index, prefix+".mode", goValue.Mode, csharpValue.Mode)
	}
	if goValue.PackageName != csharpValue.PackageName {
		appendDifference(differences, index, prefix+".packageName", goValue.PackageName, csharpValue.PackageName)
	}
}

func appendDifference(differences *[]diagnosticDifference, index int, field string, goValue any, csharpValue any) {
	*differences = append(*differences, diagnosticDifference{
		DiagnosticIndex: index,
		Field:           field,
		Go:              goValue,
		Csharp:          csharpValue,
	})
}

func newFileComparison(file string, csharpStatus string, csharpDiagnostics []diagnosticObservation) fileComparison {
	return fileComparison{
		File:                  file,
		CsharpStatus:          csharpStatus,
		CsharpDiagnostics:     nonNilDiagnostics(csharpDiagnostics),
		CsharpDiagnosticCount: len(csharpDiagnostics),
		GoDiagnostics:         []diagnosticObservation{},
		Differences:           []diagnosticDifference{},
	}
}

func nonNilDiagnostics(values []diagnosticObservation) []diagnosticObservation {
	if values == nil {
		return []diagnosticObservation{}
	}
	return values
}

func failureFromCsharpFile(file csharpFile) *fileFailure {
	if file.Classification == "" && file.Branch == "" && file.Method == "" {
		return nil
	}
	return &fileFailure{
		Classification: file.Classification,
		Branch:         file.Branch,
		Method:         file.Method,
		SourceFile:     file.SourceFile,
		Line:           file.Line,
	}
}

func failureFromCorpus(failure *failureObservation) *fileFailure {
	if failure == nil {
		return nil
	}
	return &fileFailure{
		Classification: failure.Classification,
		Branch:         failure.Branch,
		Method:         failure.Method,
		SourceFile:     failure.SourceFile,
		Line:           failure.Line,
	}
}

func fileFailureReason(classification string, branch string) string {
	if classification == "" {
		return branch
	}
	if branch == "" {
		return classification
	}
	return classification + ":" + branch
}

func finalizeCorpus(result *corpusComparison) {
	result.Counts = groupCounts{
		CheckedMatched:   len(result.CheckedMatched),
		CheckedDifferent: len(result.CheckedDifferent),
		Unsupported:      len(result.Unsupported),
		Unexpected:       len(result.Unexpected),
	}
	result.ObservationComplete = result.GoOK && result.CsharpSemanticComplete &&
		result.Counts.Unsupported == 0 && result.Counts.Unexpected == 0 &&
		result.Counts.CheckedMatched+result.Counts.CheckedDifferent == result.CsharpCheckedFiles &&
		result.CsharpCheckedFiles > 0
	result.Matched = result.ObservationComplete && result.Counts.CheckedDifferent == 0
	switch {
	case !result.GoOK || result.Counts.Unexpected > 0:
		result.Outcome = "unexpected"
	case result.Counts.Unsupported > 0:
		result.Outcome = "unsupported"
	case !result.ObservationComplete:
		result.Outcome = "incomplete"
	case result.Counts.CheckedDifferent > 0:
		result.Outcome = "checkedDifferent"
	default:
		result.Outcome = "checkedMatched"
	}
}

func aggregateOutcome(corpora []corpusComparison, matched bool) string {
	for _, corpus := range corpora {
		if corpus.Outcome == "unexpected" {
			return "unexpected"
		}
	}
	for _, corpus := range corpora {
		if corpus.Outcome == "unsupported" {
			return "unsupported"
		}
	}
	for _, corpus := range corpora {
		if corpus.Outcome == "incomplete" {
			return "incomplete"
		}
	}
	if matched {
		return "checkedMatched"
	}
	return "checkedDifferent"
}

func addCounts(total *groupCounts, value groupCounts) {
	total.CheckedMatched += value.CheckedMatched
	total.CheckedDifferent += value.CheckedDifferent
	total.Unsupported += value.Unsupported
	total.Unexpected += value.Unexpected
}

func summarize(report comparisonReport) comparisonSummary {
	result := comparisonSummary{
		SchemaVersion:       report.SchemaVersion,
		Kind:                summaryKind,
		Upstream:            report.Upstream,
		Measurement:         report.Measurement,
		Totals:              report.Totals,
		ObservationComplete: report.ObservationComplete,
		Matched:             report.Matched,
		Outcome:             report.Outcome,
		Corpora:             make([]summaryCorpus, 0, len(report.Corpora)),
	}
	for _, corpus := range report.Corpora {
		result.Corpora = append(result.Corpora, summaryCorpus{
			Label:               corpus.Label,
			ConfigSha256:        corpus.ConfigSha256,
			Outcome:             corpus.Outcome,
			ObservationComplete: corpus.ObservationComplete,
			Matched:             corpus.Matched,
			Counts:              corpus.Counts,
			CheckedMatched:      fileNames(corpus.CheckedMatched),
			CheckedDifferent:    fileNames(corpus.CheckedDifferent),
			Unsupported:         fileNames(corpus.Unsupported),
			Unexpected:          fileNames(corpus.Unexpected),
		})
	}
	return result
}

func fileNames(entries []fileComparison) []string {
	names := make([]string, 0, len(entries))
	for _, entry := range entries {
		names = append(names, entry.File)
	}
	return names
}

func decodeJSON(path string, destination any) error {
	file, err := os.Open(path)
	if err != nil {
		return err
	}
	defer file.Close()
	decoder := json.NewDecoder(file)
	if err := decoder.Decode(destination); err != nil {
		return err
	}
	var trailing any
	if err := decoder.Decode(&trailing); err != io.EOF {
		if err == nil {
			return fmt.Errorf("%s: unexpected trailing JSON value", path)
		}
		return err
	}
	return nil
}

func writeJSON(path string, value any, indent bool) error {
	var data []byte
	var err error
	if indent {
		data, err = json.MarshalIndent(value, "", "  ")
	} else {
		data, err = json.Marshal(value)
	}
	if err != nil {
		return err
	}
	data = append(data, '\n')
	return os.WriteFile(path, data, 0o644)
}

type comparisonError string

func (e comparisonError) Error() string { return string(e) }

func errorsf(format string, args ...any) error {
	return comparisonError(fmt.Sprintf(format, args...))
}
