// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Full-program Go semantic diagnostic probe for the locked Vue and Hono inputs.

package main

import (
	"context"
	"crypto/sha256"
	"encoding/hex"
	"encoding/json"
	"fmt"
	"os"
	"path/filepath"
	"slices"
	"sort"
	"strconv"
	"strings"
	"time"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/bundled"
	"github.com/microsoft/TypeScript/tsc/internal/compiler"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/tsoptions"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
	"github.com/microsoft/TypeScript/tsc/internal/vfs/osvfs"
)

const (
	schemaVersion         = 1
	upstreamVersion       = "7.1.2"
	upstreamCommit        = "715a8bf8d11b6ffac48be74167ea8caefa09e7a7"
	defaultConfigFileName = "tsconfig.json"
	reportKind            = "tscs-check-corpus-go-report"
	baselineKind          = "tscs-check-corpus-go-baseline"
	defaultTimeoutSeconds = 600
)

var canonicalSortOrder = []string{"file", "pos", "end", "code", "category", "source"}

var measuredUpstreamAPIs = []string{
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

type probeRequest struct {
	VueRoot        string
	HonoRoot       string
	SummaryPath    string
	TimeoutSeconds int
}

func main() {
	request, err := parseArguments(os.Args[1:])
	if err != nil {
		fmt.Fprintln(os.Stderr, "check-corpus-go-probe:", err)
		os.Exit(2)
	}

	report := runFixedCorpora(request)
	encoder := json.NewEncoder(os.Stdout)
	encoder.SetEscapeHTML(false)
	if err := encoder.Encode(report); err != nil {
		fmt.Fprintln(os.Stderr, "check-corpus-go-probe:", err)
		os.Exit(2)
	}

	if !allCorporaOK(report) {
		os.Exit(1)
	}
	if request.SummaryPath != "" {
		summary := summarizeReport(report)
		if err := writeIndentedJSON(request.SummaryPath, summary); err != nil {
			fmt.Fprintln(os.Stderr, "check-corpus-go-probe: write summary:", err)
			os.Exit(2)
		}
	}
}

func parseArguments(args []string) (probeRequest, error) {
	result := probeRequest{TimeoutSeconds: defaultTimeoutSeconds}
	seen := map[string]bool{}
	for index := 0; index < len(args); index++ {
		name := args[index]
		if seen[name] {
			return result, fmt.Errorf("argument %q was supplied more than once", name)
		}
		seen[name] = true
		if index+1 >= len(args) {
			return result, fmt.Errorf("missing value for %s", name)
		}
		index++
		value := args[index]
		switch name {
		case "--vue-root":
			result.VueRoot = value
		case "--hono-root":
			result.HonoRoot = value
		case "--summary":
			result.SummaryPath = value
		case "--timeout-seconds":
			parsed, err := strconv.Atoi(value)
			if err != nil || parsed <= 0 {
				return result, fmt.Errorf("--timeout-seconds requires a positive integer")
			}
			result.TimeoutSeconds = parsed
		default:
			return result, fmt.Errorf("unknown argument %q", name)
		}
	}
	if strings.TrimSpace(result.VueRoot) == "" || strings.TrimSpace(result.HonoRoot) == "" {
		return result, fmt.Errorf("both --vue-root and --hono-root are required")
	}
	return result, nil
}

func runFixedCorpora(request probeRequest) reportEnvelope {
	return reportEnvelope{
		SchemaVersion: schemaVersion,
		Kind:          reportKind,
		Upstream:      upstreamIdentity{Version: upstreamVersion, Commit: upstreamCommit},
		Measurement:   newMeasurementIdentity(),
		Corpora: []corpusReport{
			runCorpusSafe("vue", request.VueRoot, request.TimeoutSeconds),
			runCorpusSafe("hono", request.HonoRoot, request.TimeoutSeconds),
		},
	}
}

func newMeasurementIdentity() measurementIdentity {
	return measurementIdentity{
		Language:           "go",
		ComparedWithCsharp: false,
		RunsPerProject:     1,
		FullProgram:        true,
		SingleThreaded:     true,
		PositionUnit:       "utf8-byte-offset",
		TextRange:          "half-open",
		SortOrder:          slices.Clone(canonicalSortOrder),
		UpstreamAPIs:       slices.Clone(measuredUpstreamAPIs),
	}
}

func allCorporaOK(report reportEnvelope) bool {
	if len(report.Corpora) != 2 {
		return false
	}
	for _, corpus := range report.Corpora {
		if !corpus.OK {
			return false
		}
	}
	return true
}

func runCorpusSafe(label string, root string, timeoutSeconds int) (result corpusReport) {
	result = failureReport(label, "go_exception", "unknown check probe failure", root)
	defer func() {
		if recovered := recover(); recovered != nil {
			result = failureReport(label, "go_panic", fmt.Sprintf("%v", recovered), root)
		}
	}()
	return runCorpus(label, root, timeoutSeconds)
}

func runCorpus(label string, root string, timeoutSeconds int) corpusReport {
	rootText := strings.TrimRight(strings.ReplaceAll(root, "\\", "/"), "/")
	configDiskPath := filepath.Join(filepath.FromSlash(rootText), defaultConfigFileName)
	configBytes, err := os.ReadFile(configDiskPath)
	if err != nil {
		return failureReport(label, "go_config", normalizeText(err.Error(), rootText), rootText)
	}
	configSum := sha256.Sum256(configBytes)
	configSha256 := hex.EncodeToString(configSum[:])

	rootDirectory := tspath.RootedDirectoryPathFromAbsolute(rootText)
	configFileName := rootDirectory.ResolveFile(defaultConfigFileName)
	fs := bundled.WrapFS(osvfs.FS())
	parsed, readErrors := tsoptions.GetParsedCommandLineOfConfigFile(
		configFileName,
		nil,
		nil,
		tsoptions.NewDefaultParseConfigHost(fs),
		nil,
	)
	if parsed == nil {
		message := "configuration could not be read"
		if len(readErrors) != 0 {
			message = readErrors[0].String()
		}
		return failureReport(label, "go_config", normalizeText(message, rootText), rootText)
	}

	ctx, cancel := context.WithTimeout(context.Background(), time.Duration(timeoutSeconds)*time.Second)
	defer cancel()
	host := compiler.NewCompilerHost(fs, bundled.LibPath(), nil, nil, nil)
	program, err := compiler.NewProgram(ctx, compiler.ProgramOptions{
		ProgramConfig: compiler.ProgramConfig{
			Config:         parsed,
			SingleThreaded: core.TSTrue,
		},
		ProgramHosts: compiler.ProgramHosts{Host: host},
	})
	if err != nil {
		kind := "go_program"
		if ctx.Err() != nil {
			kind = "go_timeout"
		}
		return failureReport(label, kind, normalizeText(err.Error(), rootText), rootText)
	}

	stats, checkedSet := collectFileStats(program)
	checkedFiles := make([]string, 0, stats.CheckedFiles)
	checkedNonDeclarationFiles := make([]string, 0, stats.CheckedNonDeclarationFiles)
	for _, file := range program.SourceFiles() {
		if checkedSet[file] {
			normalizedFile := normalizePath(file.FileName().AsString(), rootText)
			checkedFiles = append(checkedFiles, normalizedFile)
			if !file.IsDeclarationFile {
				checkedNonDeclarationFiles = append(checkedNonDeclarationFiles, normalizedFile)
			}
		}
	}
	slices.Sort(checkedFiles)
	slices.Sort(checkedNonDeclarationFiles)
	semantic := program.GetSemanticDiagnostics(ctx, nil)
	if ctx.Err() != nil {
		return failureReport(label, "go_timeout", ctx.Err().Error(), rootText)
	}
	global := program.GetGlobalDiagnostics(ctx)
	if ctx.Err() != nil {
		return failureReport(label, "go_timeout", ctx.Err().Error(), rootText)
	}
	combinedInput := append(slices.Clone(semantic), global...)
	combined := compiler.SortAndDeduplicateDiagnostics(combinedInput)
	populateDiagnosticFileStats(&stats, checkedSet, combined)

	records := make([]diagnosticRecord, 0, len(combined))
	for _, diagnostic := range combined {
		if diagnostic == nil {
			continue
		}
		records = append(records, describeDiagnostic(diagnostic, rootText))
	}
	finalizeDiagnosticRecords(records)

	return corpusReport{
		Label:                      label,
		ConfigSha256:               configSha256,
		OK:                         true,
		ConfigDiagnosticCount:      len(parsed.GetConfigFileParsingDiagnostics()),
		SemanticDiagnosticCount:    len(semantic),
		GlobalDiagnosticCount:      len(global),
		DiagnosticCount:            len(records),
		DiagnosticDigest:           diagnosticDigest(records),
		CategoryCounts:             countDiagnosticCategories(records),
		CodeCounts:                 countDiagnosticCodes(records),
		FileStats:                  stats,
		CheckedFiles:               checkedFiles,
		CheckedNonDeclarationFiles: checkedNonDeclarationFiles,
		Diagnostics:                records,
	}
}

func failureReport(label string, kind string, message string, root string) corpusReport {
	return corpusReport{
		Label:                      label,
		OK:                         false,
		ErrorKind:                  kind,
		Error:                      normalizeText(message, root),
		CategoryCounts:             []categoryCount{},
		CodeCounts:                 []codeCount{},
		FileStats:                  emptyFileStats(),
		CheckedFiles:               []string{},
		CheckedNonDeclarationFiles: []string{},
		Diagnostics:                []diagnosticRecord{},
	}
}

func emptyFileStats() fileStats {
	return fileStats{CheckedByScriptKind: []scriptKindCount{}}
}

func collectFileStats(program *compiler.Program) (fileStats, map[*ast.SourceFile]bool) {
	files := program.SourceFiles()
	stats := emptyFileStats()
	stats.TotalProgramFiles = len(files)
	checkedSet := make(map[*ast.SourceFile]bool, len(files))
	scriptKinds := map[int]int{}

	for _, file := range files {
		isDeclaration := file.IsDeclarationFile
		isLibrary := program.IsLibFile(file)
		isExternal := program.IsSourceFileFromExternalLibrary(file)
		if program.SkipTypeChecking(file, false) {
			stats.SkippedFiles++
			if isDeclaration {
				stats.SkippedDeclarationFiles++
			}
			if isLibrary {
				stats.SkippedLibraryFiles++
			}
			if isExternal {
				stats.SkippedExternalLibraryFiles++
			}
			continue
		}

		checkedSet[file] = true
		stats.CheckedFiles++
		scriptKinds[int(file.ScriptKind)]++
		if isDeclaration {
			stats.CheckedDeclarationFiles++
		} else {
			stats.CheckedNonDeclarationFiles++
		}
		if isLibrary {
			stats.CheckedLibraryFiles++
		} else {
			stats.CheckedNonLibraryFiles++
		}
		if isExternal {
			stats.CheckedExternalLibraryFiles++
		}
		if !isLibrary && !isExternal {
			stats.CheckedProjectFiles++
		}
	}

	kindKeys := make([]int, 0, len(scriptKinds))
	for kind := range scriptKinds {
		kindKeys = append(kindKeys, kind)
	}
	sort.Ints(kindKeys)
	stats.CheckedByScriptKind = make([]scriptKindCount, 0, len(kindKeys))
	for _, kind := range kindKeys {
		stats.CheckedByScriptKind = append(stats.CheckedByScriptKind, scriptKindCount{
			ScriptKind: kind,
			Count:      scriptKinds[kind],
		})
	}
	return stats, checkedSet
}

func populateDiagnosticFileStats(stats *fileStats, checkedSet map[*ast.SourceFile]bool, diagnostics []*ast.Diagnostic) {
	allFiles := map[*ast.SourceFile]struct{}{}
	checkedFiles := map[*ast.SourceFile]struct{}{}
	for _, diagnostic := range diagnostics {
		if diagnostic == nil {
			continue
		}
		file := diagnostic.File()
		if file == nil {
			stats.UnlocatedDiagnostics++
			continue
		}
		allFiles[file] = struct{}{}
		if checkedSet[file] {
			checkedFiles[file] = struct{}{}
		}
	}
	stats.DiagnosticFiles = len(allFiles)
	stats.CheckedFilesWithDiagnostics = len(checkedFiles)
	stats.CheckedFilesWithoutDiagnostics = stats.CheckedFiles - len(checkedFiles)
}

func finalizeDiagnosticRecords(records []diagnosticRecord) {
	slices.SortStableFunc(records, compareDiagnosticRecords)
}

func describeDiagnostics(values []*ast.Diagnostic, root string) []diagnosticRecord {
	result := make([]diagnosticRecord, 0, len(values))
	for _, value := range values {
		if value != nil {
			result = append(result, describeDiagnostic(value, root))
		}
	}
	return result
}

func describeDiagnostic(value *ast.Diagnostic, root string) diagnosticRecord {
	fileName := ""
	if file := value.File(); file != nil {
		fileName = normalizePath(file.FileName().AsString(), root)
	}
	args := make([]string, 0, len(value.MessageArgs()))
	for _, arg := range value.MessageArgs() {
		args = append(args, normalizeArgument(arg, root))
	}
	var repopulateInfo *repopulateDiagnosticRecord
	if info := value.RepopulateInfo(); info != nil {
		repopulateInfo = &repopulateDiagnosticRecord{
			Kind:            int(info.Kind),
			ModuleReference: normalizeArgument(info.ModuleReference, root),
			Mode:            int(info.Mode),
			PackageName:     normalizeText(info.PackageName, root),
		}
	}
	return diagnosticRecord{
		File:               fileName,
		Pos:                value.Pos(),
		End:                value.End(),
		Len:                value.Len(),
		Code:               value.Code(),
		Category:           int32(value.Category()),
		Source:             normalizeText(value.Source(), root),
		Message:            normalizeText(value.String(), root),
		MessageText:        normalizeText(value.MessageText(), root),
		MessageKey:         string(value.MessageKey()),
		MessageArgs:        args,
		MessageChain:       describeDiagnostics(value.MessageChain(), root),
		RelatedInformation: describeDiagnostics(value.RelatedInformation(), root),
		ReportsUnnecessary: value.ReportsUnnecessary(),
		ReportsDeprecated:  value.ReportsDeprecated(),
		SkippedOnNoEmit:    value.SkippedOnNoEmit(),
		RepopulateInfo:     repopulateInfo,
	}
}

func compareDiagnosticRecords(left diagnosticRecord, right diagnosticRecord) int {
	if result := strings.Compare(left.File, right.File); result != 0 {
		return result
	}
	if result := compareInt(left.Pos, right.Pos); result != 0 {
		return result
	}
	if result := compareInt(left.End, right.End); result != 0 {
		return result
	}
	if left.Code < right.Code {
		return -1
	}
	if left.Code > right.Code {
		return 1
	}
	if left.Category < right.Category {
		return -1
	}
	if left.Category > right.Category {
		return 1
	}
	return strings.Compare(left.Source, right.Source)
}

func compareInt(left int, right int) int {
	if left < right {
		return -1
	}
	if left > right {
		return 1
	}
	return 0
}

func countDiagnosticCodes(records []diagnosticRecord) []codeCount {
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

func countDiagnosticCategories(records []diagnosticRecord) []categoryCount {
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

func normalizePath(value string, root string) string {
	value = strings.ReplaceAll(value, "\\", "/")
	if value == "" {
		return ""
	}
	if strings.HasPrefix(value, "bundled:///") {
		return value
	}
	normalizedRoot := strings.TrimRight(strings.ReplaceAll(root, "\\", "/"), "/")
	if normalizedRoot != "" {
		lowerValue := strings.ToLower(value)
		lowerRoot := strings.ToLower(normalizedRoot)
		if lowerValue == lowerRoot {
			return "<ROOT>"
		}
		if strings.HasPrefix(lowerValue, lowerRoot+"/") {
			return "<ROOT>" + value[len(normalizedRoot):]
		}
	}
	if isRootedPath(value) {
		if len(value) >= 2 && value[1] == ':' {
			value = value[2:]
		}
		value = strings.TrimLeft(value, "/")
		if value == "" {
			return "<EXTERNAL>"
		}
		return "<EXTERNAL>/" + value
	}
	return value
}

func isRootedPath(value string) bool {
	if strings.HasPrefix(value, "/") {
		return true
	}
	return len(value) >= 2 && value[1] == ':'
}

func normalizeArgument(value string, root string) string {
	if isRootedPath(value) {
		return normalizePath(value, root)
	}
	return normalizeText(value, root)
}

func normalizeText(value string, root string) string {
	value = strings.ReplaceAll(value, "\\", "/")
	normalizedRoot := strings.TrimRight(strings.ReplaceAll(root, "\\", "/"), "/")
	if normalizedRoot == "" {
		return value
	}
	for {
		lowerValue := strings.ToLower(value)
		lowerRoot := strings.ToLower(normalizedRoot)
		index := strings.Index(lowerValue, lowerRoot)
		if index < 0 {
			return value
		}
		value = value[:index] + "<ROOT>" + value[index+len(normalizedRoot):]
	}
}

func summarizeReport(report reportEnvelope) baselineSummary {
	corpora := make([]corpusSummary, 0, len(report.Corpora))
	for _, corpus := range report.Corpora {
		corpora = append(corpora, corpusSummary{
			Label:                   corpus.Label,
			ConfigSha256:            corpus.ConfigSha256,
			ConfigDiagnosticCount:   corpus.ConfigDiagnosticCount,
			SemanticDiagnosticCount: corpus.SemanticDiagnosticCount,
			GlobalDiagnosticCount:   corpus.GlobalDiagnosticCount,
			DiagnosticCount:         corpus.DiagnosticCount,
			DiagnosticDigest:        corpus.DiagnosticDigest,
			CategoryCounts:          slices.Clone(corpus.CategoryCounts),
			CodeCounts:              slices.Clone(corpus.CodeCounts),
			FileStats:               cloneFileStats(corpus.FileStats),
		})
	}
	return baselineSummary{
		SchemaVersion: schemaVersion,
		Kind:          baselineKind,
		Upstream:      report.Upstream,
		Measurement:   cloneMeasurement(report.Measurement),
		Corpora:       corpora,
	}
}

func cloneFileStats(stats fileStats) fileStats {
	stats.CheckedByScriptKind = slices.Clone(stats.CheckedByScriptKind)
	return stats
}

func cloneMeasurement(measurement measurementIdentity) measurementIdentity {
	measurement.SortOrder = slices.Clone(measurement.SortOrder)
	measurement.UpstreamAPIs = slices.Clone(measurement.UpstreamAPIs)
	return measurement
}

func writeIndentedJSON(path string, value any) error {
	data, err := json.MarshalIndent(value, "", "  ")
	if err != nil {
		return err
	}
	data = append(data, '\n')
	return os.WriteFile(path, data, 0o644)
}
