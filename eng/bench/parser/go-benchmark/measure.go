// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream path: .reference/TypeScript/tsc/internal/parser/parser.go.
// Apache-2.0 modifications: original in-memory microbenchmark harness that warms up,
// batches, times, and measures allocations and GC counts while keeping Go GC enabled.
package main

import (
	"bufio"
	"crypto/sha256"
	"encoding/json"
	"fmt"
	"os"
	"path/filepath"
	"runtime"
	"sort"
	"strings"
	"time"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/parser"
)

type coverageSummary struct {
	ManifestInputs      int    `json:"manifestInputs"`
	ComparedInputs      int    `json:"comparedInputs"`
	MatchedInputs       int    `json:"matchedInputs"`
	MismatchedInputs    int    `json:"mismatchedInputs"`
	ExcludedInputs      int    `json:"excludedInputs"`
	CoverageNumerator   int    `json:"coverageNumerator"`
	CoverageDenominator int    `json:"coverageDenominator"`
	Coverage            string `json:"coverage"`
	FullCoverage        bool   `json:"fullCoverage"`
	MeasurementScope    string `json:"measurementScope"`
}

type eligibleRecord struct {
	ID     int    `json:"id"`
	Corpus string `json:"corpus"`
	Path   string `json:"path"`
	SHA256 string `json:"sha256"`
}

type preparedInput struct {
	Options    ast.SourceFileParseOptions
	ScriptKind core.ScriptKind
	Source     string
	ByteLength int
}

type warmupReport struct {
	Passes            int     `json:"passes"`
	ElapsedNsByPass   []int64 `json:"elapsedNsByPass"`
	TotalElapsedNs    int64   `json:"totalElapsedNs"`
	AllocatedBytes    uint64  `json:"allocatedBytes"`
	GCCollections     uint32  `json:"gcCollections"`
	IncludedInMedians bool    `json:"includedInMedians"`
}

type batchReport struct {
	Batch                  int     `json:"batch"`
	ElapsedNs              int64   `json:"elapsedNs"`
	NsPerInput             float64 `json:"nsPerInput"`
	AllocatedBytes         uint64  `json:"allocatedBytes"`
	AllocatedBytesPerInput float64 `json:"allocatedBytesPerInput"`
	GCCollections          uint32  `json:"gcCollections"`
}

type medianReport struct {
	ElapsedNs              float64 `json:"elapsedNs"`
	NsPerInput             float64 `json:"nsPerInput"`
	AllocatedBytes         float64 `json:"allocatedBytes"`
	AllocatedBytesPerInput float64 `json:"allocatedBytesPerInput"`
	GCCollections          float64 `json:"gcCollections"`
}

type configReport struct {
	EligibleInputs     int    `json:"eligibleInputs"`
	InputBytes         int64  `json:"inputBytes"`
	WarmupPasses       int    `json:"warmupPasses"`
	Batches            int    `json:"batches"`
	IterationsPerBatch int    `json:"iterationsPerBatch"`
	ParsesPerBatch     int    `json:"parsesPerBatch"`
	Policy             string `json:"policy"`
}

type measureReport struct {
	SchemaVersion  int             `json:"schemaVersion"`
	Runtime        string          `json:"runtime"`
	RuntimeVersion string          `json:"runtimeVersion"`
	Architecture   string          `json:"architecture"`
	UpstreamTag    string          `json:"upstreamTag"`
	UpstreamCommit string          `json:"upstreamCommit"`
	Coverage       coverageSummary `json:"coverage"`
	Config         configReport    `json:"config"`
	Warmup         warmupReport    `json:"warmup"`
	Batches        []batchReport   `json:"batches"`
	Medians        *medianReport   `json:"medians"`
	WorkChecksum   string          `json:"workChecksum"`
}

func runMeasure(opts stringFlags) error {
	coverage, err := readCoverage(opts.coverage)
	if err != nil {
		return err
	}
	eligible, err := readEligible(opts.eligible, coverage)
	if err != nil {
		return err
	}
	prepared, inputBytes, err := loadEligibleInputs(eligible, opts.vueRoot, opts.honoRoot)
	if err != nil {
		return err
	}

	if len(prepared) == 0 {
		return writeMeasureReport(opts.output, coverage, len(prepared), inputBytes, opts, warmupReport{ElapsedNsByPass: []int64{}, IncludedInMedians: false}, []batchReport{}, nil, 0)
	}

	var checksum uint64 = 0xcbf29ce484222325
	warmupTimes := make([]int64, 0, opts.warmup)
	var warmupElapsed int64
	var warmupAlloc uint64
	var warmupGC uint32
	if opts.warmup > 0 {
		var before, after runtime.MemStats
		runtime.ReadMemStats(&before)
		for pass := 0; pass < opts.warmup; pass++ {
			start := time.Now()
			checksum = checksum*0x100000001b3 ^ runParsePass(prepared)
			elapsed := time.Since(start).Nanoseconds()
			warmupTimes = append(warmupTimes, elapsed)
			warmupElapsed += elapsed
		}
		runtime.ReadMemStats(&after)
		warmupAlloc = after.TotalAlloc - before.TotalAlloc
		warmupGC = after.NumGC - before.NumGC
	}
	warmup := warmupReport{
		Passes:            opts.warmup,
		ElapsedNsByPass:   warmupTimes,
		TotalElapsedNs:    warmupElapsed,
		AllocatedBytes:    warmupAlloc,
		GCCollections:     warmupGC,
		IncludedInMedians: false,
	}

	batches := make([]batchReport, 0, opts.batches)
	for batch := 1; batch <= opts.batches; batch++ {
		var before, after runtime.MemStats
		runtime.ReadMemStats(&before)
		start := time.Now()
		for iteration := 0; iteration < opts.iterations; iteration++ {
			checksum = checksum*0x100000001b3 ^ runParsePass(prepared)
		}
		elapsed := time.Since(start).Nanoseconds()
		runtime.ReadMemStats(&after)
		allocated := after.TotalAlloc - before.TotalAlloc
		gcCollections := after.NumGC - before.NumGC
		parses := len(prepared) * opts.iterations
		batches = append(batches, batchReport{
			Batch:                  batch,
			ElapsedNs:              elapsed,
			NsPerInput:             float64(elapsed) / float64(parses),
			AllocatedBytes:         allocated,
			AllocatedBytesPerInput: float64(allocated) / float64(parses),
			GCCollections:          gcCollections,
		})
	}

	medians := computeMedians(batches, len(prepared)*opts.iterations)
	return writeMeasureReport(opts.output, coverage, len(prepared), inputBytes, opts, warmup, batches, &medians, checksum)
}

func readCoverage(path string) (coverageSummary, error) {
	var result coverageSummary
	raw, err := os.ReadFile(path)
	if err != nil {
		return result, fmt.Errorf("read coverage report: %w", err)
	}
	if err := json.Unmarshal(raw, &result); err != nil {
		return result, fmt.Errorf("decode coverage report: %w", err)
	}
	if result.ManifestInputs != expectedAllInputs || result.ComparedInputs != expectedAllInputs {
		return result, fmt.Errorf("coverage denominator must cover all %d locked inputs", expectedAllInputs)
	}
	if result.MatchedInputs < 0 || result.MismatchedInputs < 0 || result.MatchedInputs+result.MismatchedInputs != result.ManifestInputs {
		return result, fmt.Errorf("coverage counts are inconsistent")
	}
	if result.ExcludedInputs != result.MismatchedInputs ||
		result.CoverageNumerator != result.MatchedInputs ||
		result.CoverageDenominator != result.ManifestInputs ||
		result.Coverage != fmt.Sprintf("%d/%d", result.MatchedInputs, result.ManifestInputs) ||
		result.FullCoverage != (result.MatchedInputs == result.ManifestInputs) {
		return result, fmt.Errorf("coverage full-coverage flag is inconsistent")
	}
	return result, nil
}

func readEligible(path string, coverage coverageSummary) ([]eligibleRecord, error) {
	file, err := os.Open(path)
	if err != nil {
		return nil, fmt.Errorf("open eligible list: %w", err)
	}
	defer file.Close()

	entries := make([]eligibleRecord, 0, coverage.MatchedInputs)
	seenIDs := make(map[int]struct{}, coverage.MatchedInputs)
	scanner := bufio.NewScanner(file)
	scanner.Buffer(make([]byte, 64*1024), 1024*1024)
	for scanner.Scan() {
		line := strings.TrimSuffix(scanner.Text(), "\r")
		if line == "" {
			return nil, fmt.Errorf("eligible list contains an empty line")
		}
		var entry eligibleRecord
		if err := json.Unmarshal([]byte(line), &entry); err != nil {
			return nil, fmt.Errorf("decode eligible entry: %w", err)
		}
		if entry.ID < 1 || entry.ID > expectedAllInputs || (entry.Corpus != "vue" && entry.Corpus != "hono") || !isSafeRelativePath(entry.Path) || !isLowerHex64(entry.SHA256) {
			return nil, fmt.Errorf("eligible entry %d is invalid", entry.ID)
		}
		if _, exists := seenIDs[entry.ID]; exists {
			return nil, fmt.Errorf("eligible entry %d is duplicated", entry.ID)
		}
		seenIDs[entry.ID] = struct{}{}
		entries = append(entries, entry)
	}
	if err := scanner.Err(); err != nil {
		return nil, fmt.Errorf("read eligible list: %w", err)
	}
	if len(entries) != coverage.MatchedInputs {
		return nil, fmt.Errorf("eligible list has %d inputs, coverage reports %d matched inputs", len(entries), coverage.MatchedInputs)
	}
	return entries, nil
}

func loadEligibleInputs(entries []eligibleRecord, vueRoot, honoRoot string) ([]preparedInput, int64, error) {
	vueAbs, err := filepathAbs(vueRoot)
	if err != nil {
		return nil, 0, err
	}
	honoAbs, err := filepathAbs(honoRoot)
	if err != nil {
		return nil, 0, err
	}
	prepared := make([]preparedInput, 0, len(entries))
	var inputBytes int64
	for _, entry := range entries {
		root := vueAbs
		if entry.Corpus == "hono" {
			root = honoAbs
		}
		fullPath, err := rootedFullPath(root, entry.Path)
		if err != nil {
			return nil, 0, err
		}
		bytes, err := os.ReadFile(fullPath)
		if err != nil {
			return nil, 0, fmt.Errorf("read eligible input %s/%s: %w", entry.Corpus, entry.Path, err)
		}
		actualHash := fmt.Sprintf("%x", sha256.Sum256(bytes))
		if actualHash != entry.SHA256 {
			return nil, 0, fmt.Errorf("eligible input digest mismatch for %s/%s", entry.Corpus, entry.Path)
		}
		parseOptions, scriptKind, _ := prepareParse(entry.Path)
		if scriptKind == 0 {
			return nil, 0, fmt.Errorf("unsupported script kind for %s/%s", entry.Corpus, entry.Path)
		}
		prepared = append(prepared, preparedInput{
			Options:    parseOptions,
			ScriptKind: scriptKind,
			Source:     string(bytes),
			ByteLength: len(bytes),
		})
		inputBytes += int64(len(bytes))
	}
	return prepared, inputBytes, nil
}

func runParsePass(inputs []preparedInput) uint64 {
	checksum := uint64(0xcbf29ce484222325)
	for i := range inputs {
		file := parser.ParseSourceFile(inputs[i].Options, inputs[i].Source, inputs[i].ScriptKind)
		statements := 0
		if file.Statements != nil {
			statements = len(file.Statements.Nodes)
		}
		value := uint64(uint32(file.NodeCount))*0x9e3779b185ebca87 ^
			uint64(uint32(file.TextCount))*0xc2b2ae3d27d4eb4f ^
			uint64(uint32(file.IdentifierCount)) ^
			uint64(uint32(file.End())) ^
			uint64(uint32(statements))
		checksum ^= value
		checksum *= 0x100000001b3
	}
	return checksum
}

func computeMedians(batches []batchReport, parsesPerBatch int) medianReport {
	elapsed := make([]float64, len(batches))
	allocated := make([]float64, len(batches))
	gc := make([]float64, len(batches))
	for i, batch := range batches {
		elapsed[i] = float64(batch.ElapsedNs)
		allocated[i] = float64(batch.AllocatedBytes)
		gc[i] = float64(batch.GCCollections)
	}
	medianElapsed := medianFloat(elapsed)
	medianAllocated := medianFloat(allocated)
	return medianReport{
		ElapsedNs:              medianElapsed,
		NsPerInput:             medianElapsed / float64(parsesPerBatch),
		AllocatedBytes:         medianAllocated,
		AllocatedBytesPerInput: medianAllocated / float64(parsesPerBatch),
		GCCollections:          medianFloat(gc),
	}
}

func medianFloat(values []float64) float64 {
	sorted := append([]float64(nil), values...)
	sort.Float64s(sorted)
	mid := len(sorted) / 2
	if len(sorted)%2 == 1 {
		return sorted[mid]
	}
	return (sorted[mid-1] + sorted[mid]) / 2
}

func writeMeasureReport(path string, coverage coverageSummary, eligibleCount int, inputBytes int64, opts stringFlags, warmup warmupReport, batches []batchReport, medians *medianReport, checksum uint64) error {
	report := measureReport{
		SchemaVersion:  1,
		Runtime:        "go",
		RuntimeVersion: runtime.Version(),
		Architecture:   runtime.GOOS + "/" + runtime.GOARCH,
		UpstreamTag:    upstreamTag,
		UpstreamCommit: upstreamCommit,
		Coverage:       coverage,
		Config: configReport{
			EligibleInputs:     eligibleCount,
			InputBytes:         inputBytes,
			WarmupPasses:       opts.warmup,
			Batches:            opts.batches,
			IterationsPerBatch: opts.iterations,
			ParsesPerBatch:     eligibleCount * opts.iterations,
			Policy:             "in-memory parse only; build and I/O excluded; GC enabled; warmup excluded from medians",
		},
		Warmup:       warmup,
		Batches:      batches,
		Medians:      medians,
		WorkChecksum: fmt.Sprintf("0x%016x", checksum),
	}
	encoded, err := json.MarshalIndent(report, "", "  ")
	if err != nil {
		return fmt.Errorf("encode measurement report: %w", err)
	}
	if err := os.WriteFile(path, append(encoded, '\n'), 0o644); err != nil {
		return fmt.Errorf("write measurement report: %w", err)
	}
	return nil
}

func filepathAbs(path string) (string, error) {
	return filepath.Abs(path)
}
