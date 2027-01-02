// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Independent schema, ordering, normalization, count, digest, and summary checker
// for check-corpus reports. It does not load or re-run either TypeScript project.

package main

import (
	"crypto/sha256"
	"encoding/hex"
	"encoding/json"
	"errors"
	"flag"
	"fmt"
	"io"
	"os"
	"reflect"
	"slices"
	"strings"
)

const (
	schemaVersion   = 1
	upstreamVersion = "7.1.2"
	upstreamCommit  = "715a8bf8d11b6ffac48be74167ea8caefa09e7a7"
	reportKind      = "tscs-check-corpus-go-report"
	baselineKind    = "tscs-check-corpus-go-baseline"
)

var expectedConfigHashes = map[string]string{
	"vue":  "c5a7fc52ed207d85555e614d6799ed62abf1d9a677fd2106bb6f72fd0c8c25b4",
	"hono": "763e640bba81e83d1f3e4fd413e472f66d16f7e49e014f9c5691f76f24066bb5",
}

var expectedProgramFiles = map[string]int{"vue": 307, "hono": 331}

var expectedSortOrder = []string{"file", "pos", "end", "code", "category", "source"}

var expectedUpstreamAPIs = []string{
	"tsoptions.GetParsedCommandLineOfConfigFile",
	"compiler.NewProgram",
	"(*compiler.Program).SourceFiles",
	"(*compiler.Program).SkipTypeChecking(file, false)",
	"(*compiler.Program).GetSemanticDiagnostics(ctx, nil)",
	"(*compiler.Program).GetGlobalDiagnostics(ctx)",
	"compiler.SortAndDeduplicateDiagnostics",
}

type upstreamIdentity struct {
	Version string "json:\"version\""
	Commit  string "json:\"commit\""
}

type measurementIdentity struct {
	Language           string   "json:\"language\""
	ComparedWithCsharp bool     "json:\"comparedWithCsharp\""
	RunsPerProject     int      "json:\"runsPerProject\""
	FullProgram        bool     "json:\"fullProgram\""
	SingleThreaded     bool     "json:\"singleThreaded\""
	PositionUnit       string   "json:\"positionUnit\""
	TextRange          string   "json:\"textRange\""
	SortOrder          []string "json:\"sortOrder\""
	UpstreamAPIs       []string "json:\"upstreamApis\""
}

type diagnosticRecord struct {
	File               string                      "json:\"file\""
	Pos                int                         "json:\"pos\""
	End                int                         "json:\"end\""
	Len                int                         "json:\"len\""
	Code               int32                       "json:\"code\""
	Category           int32                       "json:\"category\""
	Source             string                      "json:\"source\""
	Message            string                      "json:\"message\""
	MessageText        string                      "json:\"messageText\""
	MessageKey         string                      "json:\"messageKey\""
	MessageArgs        []string                    "json:\"messageArgs\""
	MessageChain       []diagnosticRecord          "json:\"messageChain\""
	RelatedInformation []diagnosticRecord          "json:\"relatedInformation\""
	ReportsUnnecessary bool                        "json:\"reportsUnnecessary\""
	ReportsDeprecated  bool                        "json:\"reportsDeprecated\""
	SkippedOnNoEmit    bool                        "json:\"skippedOnNoEmit\""
	RepopulateInfo     *repopulateDiagnosticRecord "json:\"repopulateInfo\""
}

type repopulateDiagnosticRecord struct {
	Kind            int    "json:\"kind\""
	ModuleReference string "json:\"moduleReference\""
	Mode            int    "json:\"mode\""
	PackageName     string "json:\"packageName\""
}

type codeCount struct {
	Code  int32 "json:\"code\""
	Count int   "json:\"count\""
}

type categoryCount struct {
	Category int32 "json:\"category\""
	Count    int   "json:\"count\""
}

type scriptKindCount struct {
	ScriptKind int "json:\"scriptKind\""
	Count      int "json:\"count\""
}

type fileStats struct {
	TotalProgramFiles              int               "json:\"totalProgramFiles\""
	CheckedFiles                   int               "json:\"checkedFiles\""
	SkippedFiles                   int               "json:\"skippedFiles\""
	CheckedDeclarationFiles        int               "json:\"checkedDeclarationFiles\""
	CheckedNonDeclarationFiles     int               "json:\"checkedNonDeclarationFiles\""
	CheckedLibraryFiles            int               "json:\"checkedLibraryFiles\""
	CheckedNonLibraryFiles         int               "json:\"checkedNonLibraryFiles\""
	CheckedExternalLibraryFiles    int               "json:\"checkedExternalLibraryFiles\""
	CheckedProjectFiles            int               "json:\"checkedProjectFiles\""
	SkippedDeclarationFiles        int               "json:\"skippedDeclarationFiles\""
	SkippedLibraryFiles            int               "json:\"skippedLibraryFiles\""
	SkippedExternalLibraryFiles    int               "json:\"skippedExternalLibraryFiles\""
	CheckedByScriptKind            []scriptKindCount "json:\"checkedByScriptKind\""
	DiagnosticFiles                int               "json:\"diagnosticFiles\""
	CheckedFilesWithDiagnostics    int               "json:\"checkedFilesWithDiagnostics\""
	CheckedFilesWithoutDiagnostics int               "json:\"checkedFilesWithoutDiagnostics\""
	UnlocatedDiagnostics           int               "json:\"unlocatedDiagnostics\""
}

type corpusReport struct {
	Label                      string             "json:\"label\""
	ConfigSha256               string             "json:\"configSha256\""
	OK                         bool               "json:\"ok\""
	ErrorKind                  string             "json:\"errorKind\""
	Error                      string             "json:\"error\""
	ConfigDiagnosticCount      int                "json:\"configDiagnosticCount\""
	SemanticDiagnosticCount    int                "json:\"semanticDiagnosticCount\""
	GlobalDiagnosticCount      int                "json:\"globalDiagnosticCount\""
	DiagnosticCount            int                "json:\"diagnosticCount\""
	DiagnosticDigest           string             "json:\"diagnosticDigest\""
	CategoryCounts             []categoryCount    "json:\"categoryCounts\""
	CodeCounts                 []codeCount        "json:\"codeCounts\""
	FileStats                  fileStats          "json:\"fileStats\""
	CheckedFiles               []string           "json:\"checkedFiles\""
	CheckedNonDeclarationFiles []string           "json:\"checkedNonDeclarationFiles\""
	Diagnostics                []diagnosticRecord "json:\"diagnostics\""
}

type reportEnvelope struct {
	SchemaVersion int                 "json:\"schemaVersion\""
	Kind          string              "json:\"kind\""
	Upstream      upstreamIdentity    "json:\"upstream\""
	Measurement   measurementIdentity "json:\"measurement\""
	Corpora       []corpusReport      "json:\"corpora\""
}

type corpusSummary struct {
	Label                   string          "json:\"label\""
	ConfigSha256            string          "json:\"configSha256\""
	ConfigDiagnosticCount   int             "json:\"configDiagnosticCount\""
	SemanticDiagnosticCount int             "json:\"semanticDiagnosticCount\""
	GlobalDiagnosticCount   int             "json:\"globalDiagnosticCount\""
	DiagnosticCount         int             "json:\"diagnosticCount\""
	DiagnosticDigest        string          "json:\"diagnosticDigest\""
	CategoryCounts          []categoryCount "json:\"categoryCounts\""
	CodeCounts              []codeCount     "json:\"codeCounts\""
	FileStats               fileStats       "json:\"fileStats\""
}

type baselineSummary struct {
	SchemaVersion int                 "json:\"schemaVersion\""
	Kind          string              "json:\"kind\""
	Upstream      upstreamIdentity    "json:\"upstream\""
	Measurement   measurementIdentity "json:\"measurement\""
	Corpora       []corpusSummary     "json:\"corpora\""
}

func main() {
	reportPath := flag.String("report", "", "path to the full Go report JSON")
	baselinePath := flag.String("baseline", "", "path to the compact baseline/summary JSON")
	flag.Parse()
	if *reportPath == "" || *baselinePath == "" {
		fmt.Fprintln(os.Stderr, "verify-check-baseline: --report and --baseline are required")
		os.Exit(2)
	}
	if err := verify(*reportPath, *baselinePath); err != nil {
		fmt.Fprintln(os.Stderr, "verify-check-baseline:", err)
		os.Exit(1)
	}
}

func verify(reportPath string, baselinePath string) error {
	var report reportEnvelope
	if err := decodeStrict(reportPath, &report); err != nil {
		return fmt.Errorf("decode full report: %w", err)
	}
	var baseline baselineSummary
	if err := decodeStrict(baselinePath, &baseline); err != nil {
		return fmt.Errorf("decode baseline summary: %w", err)
	}
	if err := validateIdentity(report.SchemaVersion, report.Kind, reportKind, report.Upstream, report.Measurement); err != nil {
		return fmt.Errorf("full report: %w", err)
	}
	if err := validateIdentity(baseline.SchemaVersion, baseline.Kind, baselineKind, baseline.Upstream, baseline.Measurement); err != nil {
		return fmt.Errorf("baseline summary: %w", err)
	}
	if len(report.Corpora) != 2 || len(baseline.Corpora) != 2 {
		return errors.New("both report and baseline must contain exactly vue and hono")
	}
	labels := []string{"vue", "hono"}
	projected := make([]corpusSummary, 0, 2)
	totalDiagnostics := 0
	totalChecked := 0
	for index, label := range labels {
		corpus := report.Corpora[index]
		if err := validateCorpus(label, corpus); err != nil {
			return fmt.Errorf("%s: %w", label, err)
		}
		projected = append(projected, corpusSummary{
			Label:                   corpus.Label,
			ConfigSha256:            corpus.ConfigSha256,
			ConfigDiagnosticCount:   corpus.ConfigDiagnosticCount,
			SemanticDiagnosticCount: corpus.SemanticDiagnosticCount,
			GlobalDiagnosticCount:   corpus.GlobalDiagnosticCount,
			DiagnosticCount:         corpus.DiagnosticCount,
			DiagnosticDigest:        corpus.DiagnosticDigest,
			CategoryCounts:          slices.Clone(corpus.CategoryCounts),
			CodeCounts:              slices.Clone(corpus.CodeCounts),
			FileStats:               cloneStats(corpus.FileStats),
		})
		totalDiagnostics += corpus.DiagnosticCount
		totalChecked += corpus.FileStats.CheckedFiles
	}
	if !reflect.DeepEqual(projected, baseline.Corpora) {
		return errors.New("baseline summary does not exactly match the full report projection")
	}
	fmt.Printf("CHECK_CORPUS_BASELINE_OK corpora=2 diagnostics=%d checkedFiles=%d\n", totalDiagnostics, totalChecked)
	return nil
}

func validateIdentity(schema int, kind string, expectedKind string, upstream upstreamIdentity, measurement measurementIdentity) error {
	if schema != schemaVersion {
		return fmt.Errorf("schemaVersion = %d, want %d", schema, schemaVersion)
	}
	if kind != expectedKind {
		return fmt.Errorf("kind = %q, want %q", kind, expectedKind)
	}
	if upstream.Version != upstreamVersion || upstream.Commit != upstreamCommit {
		return fmt.Errorf("upstream identity = %+v, want %s at %s", upstream, upstreamVersion, upstreamCommit)
	}
	if measurement.Language != "go" || measurement.ComparedWithCsharp {
		return errors.New("measurement must be Go-only with comparedWithCsharp=false")
	}
	if measurement.RunsPerProject != 1 || !measurement.FullProgram || !measurement.SingleThreaded {
		return errors.New("measurement must be one single-threaded full-Program run per project")
	}
	if measurement.PositionUnit != "utf8-byte-offset" || measurement.TextRange != "half-open" {
		return errors.New("measurement must use half-open UTF-8 byte offsets")
	}
	if !slices.Equal(measurement.SortOrder, expectedSortOrder) {
		return fmt.Errorf("sortOrder = %v, want %v", measurement.SortOrder, expectedSortOrder)
	}
	if !slices.Equal(measurement.UpstreamAPIs, expectedUpstreamAPIs) {
		return fmt.Errorf("upstreamApis = %v, want %v", measurement.UpstreamAPIs, expectedUpstreamAPIs)
	}
	return nil
}

func validateCorpus(label string, corpus corpusReport) error {
	if corpus.Label != label {
		return fmt.Errorf("label = %q, want %q", corpus.Label, label)
	}
	if !corpus.OK || corpus.ErrorKind != "" || corpus.Error != "" {
		return errors.New("corpus measurement is not successful")
	}
	if corpus.ConfigSha256 != expectedConfigHashes[label] {
		return fmt.Errorf("configSha256 = %q, want %q", corpus.ConfigSha256, expectedConfigHashes[label])
	}
	if corpus.ConfigDiagnosticCount != 0 {
		return fmt.Errorf("configDiagnosticCount = %d, want 0", corpus.ConfigDiagnosticCount)
	}
	if corpus.SemanticDiagnosticCount < 0 || corpus.GlobalDiagnosticCount < 0 || corpus.DiagnosticCount < 0 {
		return errors.New("diagnostic counts must not be negative")
	}
	if corpus.DiagnosticCount > corpus.SemanticDiagnosticCount+corpus.GlobalDiagnosticCount {
		return errors.New("merged diagnostic count exceeds source counts")
	}
	if corpus.DiagnosticCount != len(corpus.Diagnostics) || corpus.Diagnostics == nil {
		return fmt.Errorf("diagnosticCount = %d but diagnostics length = %d", corpus.DiagnosticCount, len(corpus.Diagnostics))
	}
	if corpus.CategoryCounts == nil || corpus.CodeCounts == nil || corpus.FileStats.CheckedByScriptKind == nil ||
		corpus.CheckedFiles == nil || corpus.CheckedNonDeclarationFiles == nil {
		return errors.New("array fields must be JSON arrays")
	}
	if len(corpus.CheckedFiles) != corpus.FileStats.CheckedFiles {
		return fmt.Errorf("checkedFiles length = %d but checkedFiles count = %d", len(corpus.CheckedFiles), corpus.FileStats.CheckedFiles)
	}
	for index, checkedFile := range corpus.CheckedFiles {
		if checkedFile == "" || !validNormalizedFile(checkedFile) {
			return fmt.Errorf("checkedFiles[%d] %q is not normalized", index, checkedFile)
		}
		if index > 0 && strings.Compare(corpus.CheckedFiles[index-1], checkedFile) >= 0 {
			return fmt.Errorf("checkedFiles are not strictly sorted at index %d", index)
		}
	}
	if len(corpus.CheckedNonDeclarationFiles) != corpus.FileStats.CheckedNonDeclarationFiles {
		return fmt.Errorf("checkedNonDeclarationFiles length = %d but checkedNonDeclarationFiles count = %d", len(corpus.CheckedNonDeclarationFiles), corpus.FileStats.CheckedNonDeclarationFiles)
	}
	checkedFileSet := make(map[string]struct{}, len(corpus.CheckedFiles))
	for _, checkedFile := range corpus.CheckedFiles {
		checkedFileSet[checkedFile] = struct{}{}
	}
	for index, checkedFile := range corpus.CheckedNonDeclarationFiles {
		if checkedFile == "" || !validNormalizedFile(checkedFile) {
			return fmt.Errorf("checkedNonDeclarationFiles[%d] %q is not normalized", index, checkedFile)
		}
		if index > 0 && strings.Compare(corpus.CheckedNonDeclarationFiles[index-1], checkedFile) >= 0 {
			return fmt.Errorf("checkedNonDeclarationFiles are not strictly sorted at index %d", index)
		}
		if _, found := checkedFileSet[checkedFile]; !found {
			return fmt.Errorf("checkedNonDeclarationFiles[%d] %q is not in checkedFiles", index, checkedFile)
		}
	}

	for index, record := range corpus.Diagnostics {
		if err := validateDiagnostic(record); err != nil {
			return fmt.Errorf("diagnostic[%d]: %w", index, err)
		}
		if index > 0 {
			previous := corpus.Diagnostics[index-1]
			if compareDiagnostics(previous, record) > 0 {
				return fmt.Errorf("diagnostics are not sorted at index %d", index)
			}
		}
	}
	if got := countCodes(corpus.Diagnostics); !reflect.DeepEqual(got, corpus.CodeCounts) {
		return errors.New("codeCounts do not match the ordered diagnostics")
	}
	if got := countCategories(corpus.Diagnostics); !reflect.DeepEqual(got, corpus.CategoryCounts) {
		return errors.New("categoryCounts do not match the ordered diagnostics")
	}
	if got := diagnosticDigest(corpus.Diagnostics); got != corpus.DiagnosticDigest {
		return fmt.Errorf("diagnosticDigest = %q but recomputed value is %q", corpus.DiagnosticDigest, got)
	}
	if err := validateFileStats(label, corpus.FileStats); err != nil {
		return err
	}
	return nil
}

func validateDiagnostic(record diagnosticRecord) error {
	if !validNormalizedFile(record.File) {
		return fmt.Errorf("file %q is not root-normalized", record.File)
	}
	if record.Pos < 0 || record.End < record.Pos {
		return fmt.Errorf("invalid half-open range [%d,%d)", record.Pos, record.End)
	}
	if record.Len != record.End-record.Pos {
		return fmt.Errorf("len = %d does not match range [%d,%d)", record.Len, record.Pos, record.End)
	}
	if record.Code <= 0 {
		return fmt.Errorf("code %d must be positive", record.Code)
	}
	if record.Category < 0 || record.Category > 3 {
		return fmt.Errorf("category %d is outside 0..3", record.Category)
	}
	if strings.Contains(record.File, "\\") || strings.Contains(record.Source, "\\") {
		return errors.New("normalized strings must use POSIX separators")
	}
	if record.MessageArgs == nil || record.MessageChain == nil || record.RelatedInformation == nil {
		return errors.New("diagnostic detail arrays must be JSON arrays")
	}
	for index, item := range record.MessageChain {
		if err := validateDiagnostic(item); err != nil {
			return fmt.Errorf("messageChain[%d]: %w", index, err)
		}
	}
	for index, item := range record.RelatedInformation {
		if err := validateDiagnostic(item); err != nil {
			return fmt.Errorf("relatedInformation[%d]: %w", index, err)
		}
	}
	if record.RepopulateInfo != nil {
		if strings.Contains(record.RepopulateInfo.ModuleReference, "\\") ||
			strings.Contains(record.RepopulateInfo.PackageName, "\\") {
			return errors.New("repopulateInfo strings must use POSIX separators")
		}
	}
	return nil
}

func validNormalizedFile(value string) bool {
	if value == "" {
		return true
	}
	if strings.HasPrefix(value, "bundled:///libs/") {
		return !strings.Contains(value, "..") && !strings.Contains(value, "\\")
	}
	if !strings.HasPrefix(value, "<ROOT>/") {
		return false
	}
	relative := strings.TrimPrefix(value, "<ROOT>/")
	if relative == "" {
		return false
	}
	for _, segment := range strings.Split(relative, "/") {
		if segment == "" || segment == "." || segment == ".." {
			return false
		}
	}
	return true
}

func validateFileStats(label string, stats fileStats) error {
	values := []int{
		stats.TotalProgramFiles, stats.CheckedFiles, stats.SkippedFiles,
		stats.CheckedDeclarationFiles, stats.CheckedNonDeclarationFiles,
		stats.CheckedLibraryFiles, stats.CheckedNonLibraryFiles,
		stats.CheckedExternalLibraryFiles, stats.CheckedProjectFiles,
		stats.SkippedDeclarationFiles, stats.SkippedLibraryFiles,
		stats.SkippedExternalLibraryFiles, stats.DiagnosticFiles,
		stats.CheckedFilesWithDiagnostics, stats.CheckedFilesWithoutDiagnostics,
		stats.UnlocatedDiagnostics,
	}
	for _, value := range values {
		if value < 0 {
			return errors.New("file statistics must not be negative")
		}
	}
	if stats.TotalProgramFiles != expectedProgramFiles[label] {
		return fmt.Errorf("totalProgramFiles = %d, want %d", stats.TotalProgramFiles, expectedProgramFiles[label])
	}
	if stats.CheckedFiles+stats.SkippedFiles != stats.TotalProgramFiles {
		return errors.New("checkedFiles + skippedFiles does not equal totalProgramFiles")
	}
	if stats.CheckedDeclarationFiles+stats.CheckedNonDeclarationFiles != stats.CheckedFiles {
		return errors.New("checked declaration partition does not equal checkedFiles")
	}
	if stats.CheckedLibraryFiles+stats.CheckedNonLibraryFiles != stats.CheckedFiles {
		return errors.New("checked library partition does not equal checkedFiles")
	}
	if stats.CheckedFilesWithDiagnostics+stats.CheckedFilesWithoutDiagnostics != stats.CheckedFiles {
		return errors.New("checked diagnostic partition does not equal checkedFiles")
	}
	if stats.CheckedFilesWithDiagnostics > stats.DiagnosticFiles || stats.DiagnosticFiles > stats.CheckedFiles {
		return errors.New("diagnostic file counts exceed checked files")
	}
	if stats.CheckedProjectFiles > stats.CheckedNonLibraryFiles || stats.CheckedProjectFiles > stats.CheckedFiles-stats.CheckedExternalLibraryFiles {
		return errors.New("checkedProjectFiles exceeds its exclusions")
	}
	sum := 0
	previousKind := -1
	for _, entry := range stats.CheckedByScriptKind {
		if entry.ScriptKind <= previousKind || entry.Count <= 0 {
			return errors.New("checkedByScriptKind must be strictly sorted with positive counts")
		}
		previousKind = entry.ScriptKind
		sum += entry.Count
	}
	if sum != stats.CheckedFiles {
		return errors.New("checkedByScriptKind does not sum to checkedFiles")
	}
	return nil
}

func compareDiagnostics(left diagnosticRecord, right diagnosticRecord) int {
	if result := strings.Compare(left.File, right.File); result != 0 {
		return result
	}
	if left.Pos != right.Pos {
		if left.Pos < right.Pos {
			return -1
		}
		return 1
	}
	if left.End != right.End {
		if left.End < right.End {
			return -1
		}
		return 1
	}
	if left.Code != right.Code {
		if left.Code < right.Code {
			return -1
		}
		return 1
	}
	if left.Category != right.Category {
		if left.Category < right.Category {
			return -1
		}
		return 1
	}
	return strings.Compare(left.Source, right.Source)
}

func countCodes(records []diagnosticRecord) []codeCount {
	counts := map[int32]int{}
	for _, record := range records {
		counts[record.Code]++
	}
	codes := make([]int32, 0, len(counts))
	for code := range counts {
		codes = append(codes, code)
	}
	slices.Sort(codes)
	result := make([]codeCount, 0, len(codes))
	for _, code := range codes {
		result = append(result, codeCount{Code: code, Count: counts[code]})
	}
	return result
}

func countCategories(records []diagnosticRecord) []categoryCount {
	counts := map[int32]int{}
	for _, record := range records {
		counts[record.Category]++
	}
	categories := make([]int32, 0, len(counts))
	for category := range counts {
		categories = append(categories, category)
	}
	slices.Sort(categories)
	result := make([]categoryCount, 0, len(categories))
	for _, category := range categories {
		result = append(result, categoryCount{Category: category, Count: counts[category]})
	}
	return result
}

func diagnosticDigest(records []diagnosticRecord) string {
	hasher := sha256.New()
	for _, record := range records {
		fmt.Fprintf(hasher, "%d:", len(record.File))
		_, _ = hasher.Write([]byte(record.File))
		fmt.Fprintf(hasher, "|%d|%d|%d|%d|%d:", record.Pos, record.End, record.Code, record.Category, len(record.Source))
		_, _ = hasher.Write([]byte(record.Source))
		_, _ = hasher.Write([]byte{'\n'})
	}
	return hex.EncodeToString(hasher.Sum(nil))
}

func cloneStats(stats fileStats) fileStats {
	stats.CheckedByScriptKind = slices.Clone(stats.CheckedByScriptKind)
	return stats
}

func decodeStrict(path string, destination any) error {
	file, err := os.Open(path)
	if err != nil {
		return err
	}
	defer file.Close()
	decoder := json.NewDecoder(file)
	decoder.DisallowUnknownFields()
	if err := decoder.Decode(destination); err != nil {
		return err
	}
	var trailing any
	if err := decoder.Decode(&trailing); err != io.EOF {
		if err == nil {
			return errors.New("unexpected trailing JSON value")
		}
		return err
	}
	return nil
}
