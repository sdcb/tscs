// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream paths: .reference/TypeScript/tsc/internal/compiler/program.go and
// .reference/TypeScript/tsc/internal/binder/binder.go.
// Apache-2.0 modifications: original Go steady-state profiling mode for the
// real project-graph load and full-graph bind path. This diagnostic mode never
// replaces the official workload-verified measurement entry point.
package main

import (
	"encoding/json"
	"fmt"
	"os"
	"runtime"
	"runtime/pprof"
	"time"
)

type verificationAudit struct {
	ElapsedNs      int64  `json:"elapsedNs"`
	AllocatedBytes uint64 `json:"allocatedBytes"`
	PhysicalFiles  int    `json:"physicalFiles"`
	AstNodes       int64  `json:"astNodeCount"`
	SymbolCount    int64  `json:"symbolCount"`
	WorkloadDigest string `json:"workloadDigest"`
}

type profileSample struct {
	Iteration   int         `json:"iteration"`
	Load        loadMetric  `json:"load"`
	Bind        bindMetric  `json:"bind"`
	Total       totalMetric `json:"total"`
	SymbolCount int64       `json:"symbolCount"`
}

type profileReport struct {
	SchemaVersion       int               `json:"schemaVersion"`
	Runtime             string            `json:"runtime"`
	RuntimeVersion      string            `json:"runtimeVersion"`
	Architecture        string            `json:"architecture"`
	ResourceLimits      resourceLimits    `json:"resourceLimits"`
	Corpus              string            `json:"corpus"`
	PreflightVerified   bool              `json:"preflightWorkloadVerified"`
	VerificationAudit   verificationAudit `json:"verificationAudit"`
	WarmupPasses        int               `json:"warmupPasses"`
	Iterations          int               `json:"iterations"`
	CpuProfileElapsedNs int64             `json:"cpuProfileElapsedNs"`
	GoMemProfileRate    int               `json:"goMemProfileRate"`
	ProfileScope        string            `json:"profileScope"`
	Samples             []profileSample   `json:"samples"`
	Workload            workloadSummary   `json:"workload"`
}

func runProfile(
	corpus, root, expectedPath, output string,
	warmupPasses, iterations int,
	cpuProfilePath, memProfilePath string,
	memProfileRate int,
) error {
	limits := applyResourceLimit()
	if memProfileRate > 0 {
		runtime.MemProfileRate = memProfileRate
	}

	raw, err := os.ReadFile(expectedPath)
	if err != nil {
		return fmt.Errorf("read expected workload: %w", err)
	}
	var expected workloadSummary
	if err := json.Unmarshal(raw, &expected); err != nil {
		return fmt.Errorf("decode expected workload: %w", err)
	}
	if expected.SchemaVersion != schemaVersion || expected.Corpus != corpus {
		return fmt.Errorf("expected workload does not describe %s schema %d", corpus, schemaVersion)
	}

	project, err := loadProject(root)
	if err != nil {
		return fmt.Errorf("preflight load: %w", err)
	}
	project.Program.BindSourceFiles()
	files := project.Program.SourceFiles()
	var beforeAudit, afterAudit runtime.MemStats
	runtime.ReadMemStats(&beforeAudit)
	auditStart := time.Now()
	summary, _, _, auditErr := summarizeProject(corpus, project, files)
	auditElapsed := time.Since(auditStart).Nanoseconds()
	runtime.ReadMemStats(&afterAudit)
	if auditErr != nil {
		return fmt.Errorf("preflight workload audit: %w", auditErr)
	}
	if summary != expected {
		return fmt.Errorf("preflight workload mismatch: expected %s, got %s", expected.WorkloadDigest, summary.WorkloadDigest)
	}
	audit := verificationAudit{
		ElapsedNs:      auditElapsed,
		AllocatedBytes: afterAudit.TotalAlloc - beforeAudit.TotalAlloc,
		PhysicalFiles:  summary.PhysicalFiles,
		AstNodes:       summary.NodeCount,
		SymbolCount:    summary.SymbolCount,
		WorkloadDigest: summary.WorkloadDigest,
	}

	for pass := 0; pass < warmupPasses; pass++ {
		if err := warmLoadBind(root); err != nil {
			return fmt.Errorf("warmup pass %d: %w", pass+1, err)
		}
	}

	var cpuFile *os.File
	var cpuStart time.Time
	if cpuProfilePath != "" {
		if err := ensureParentDirectory(cpuProfilePath); err != nil {
			return fmt.Errorf("create CPU profile directory: %w", err)
		}
		cpuFile, err = os.Create(cpuProfilePath)
		if err != nil {
			return fmt.Errorf("create CPU profile: %w", err)
		}
		if err := pprof.StartCPUProfile(cpuFile); err != nil {
			_ = cpuFile.Close()
			return fmt.Errorf("start CPU profile: %w", err)
		}
		cpuStart = time.Now()
	}

	samples := make([]profileSample, 0, iterations)
	for iteration := 1; iteration <= iterations; iteration++ {
		sample, err := runLoadBindPass(corpus, root)
		if err != nil {
			if cpuFile != nil {
				pprof.StopCPUProfile()
				_ = cpuFile.Close()
			}
			return fmt.Errorf("profile iteration %d: %w", iteration, err)
		}
		sample.Iteration = iteration
		samples = append(samples, sample)
	}

	var cpuElapsed int64
	if cpuFile != nil {
		cpuElapsed = time.Since(cpuStart).Nanoseconds()
		pprof.StopCPUProfile()
		if err := cpuFile.Close(); err != nil {
			return fmt.Errorf("close CPU profile: %w", err)
		}
	}
	if memProfilePath != "" {
		if err := ensureParentDirectory(memProfilePath); err != nil {
			return fmt.Errorf("create allocation profile directory: %w", err)
		}
		memFile, err := os.Create(memProfilePath)
		if err != nil {
			return fmt.Errorf("create allocation profile: %w", err)
		}
		if err := pprof.Lookup("allocs").WriteTo(memFile, 0); err != nil {
			_ = memFile.Close()
			return fmt.Errorf("write allocation profile: %w", err)
		}
		if err := memFile.Close(); err != nil {
			return fmt.Errorf("close allocation profile: %w", err)
		}
	}

	report := profileReport{
		SchemaVersion:       schemaVersion,
		Runtime:             "go",
		RuntimeVersion:      runtime.Version(),
		Architecture:        runtime.GOOS + "/" + runtime.GOARCH,
		ResourceLimits:      limits,
		Corpus:              corpus,
		PreflightVerified:   true,
		VerificationAudit:   audit,
		WarmupPasses:        warmupPasses,
		Iterations:          iterations,
		CpuProfileElapsedNs: cpuElapsed,
		GoMemProfileRate:    runtime.MemProfileRate,
		ProfileScope:        "Steady-state real project load plus full-graph bind only; the preflight workload audit runs once before warmup, and warmup/profile passes skip workload hashing and AST traversal",
		Samples:             samples,
		Workload:            expected,
	}
	return writeJSONReport(output, report)
}

func warmLoadBind(root string) error {
	project, err := loadProject(root)
	if err != nil {
		return err
	}
	project.Program.BindSourceFiles()
	for _, file := range project.Program.SourceFiles() {
		if !file.IsBound() {
			return fmt.Errorf("source file was not bound: %s", normalizePath(file.FileName().AsString(), project.RootText))
		}
	}
	return nil
}

func runLoadBindPass(corpus, root string) (profileSample, error) {
	var beforeLoad, afterLoad, afterBind runtime.MemStats
	runtime.ReadMemStats(&beforeLoad)
	loadStart := time.Now()
	project, err := loadProject(root)
	if err != nil {
		return profileSample{}, err
	}
	loadElapsed := time.Since(loadStart).Nanoseconds()
	runtime.ReadMemStats(&afterLoad)
	bindStart := time.Now()
	project.Program.BindSourceFiles()
	bindElapsed := time.Since(bindStart).Nanoseconds()
	runtime.ReadMemStats(&afterBind)

	files := project.Program.SourceFiles()
	boundFiles := 0
	var symbolCount int64
	for _, file := range files {
		if file.IsBound() {
			boundFiles++
		}
		symbolCount += int64(file.SymbolCount)
	}
	if boundFiles != len(files) {
		return profileSample{}, fmt.Errorf("bound %d of %d files for %s", boundFiles, len(files), corpus)
	}
	loadAllocated := afterLoad.TotalAlloc - beforeLoad.TotalAlloc
	bindAllocated := afterBind.TotalAlloc - afterLoad.TotalAlloc
	return profileSample{
		Load: loadMetric{
			ElapsedNs:      loadElapsed,
			AllocatedBytes: loadAllocated,
			FileCount:      len(files),
		},
		Bind: bindMetric{
			ElapsedNs:      bindElapsed,
			AllocatedBytes: bindAllocated,
			FileCount:      len(files),
			BoundFileCount: boundFiles,
		},
		Total: totalMetric{
			ElapsedNs:      loadElapsed + bindElapsed,
			AllocatedBytes: loadAllocated + bindAllocated,
			FileCount:      len(files),
			BoundFileCount: boundFiles,
		},
		SymbolCount: symbolCount,
	}, nil
}
