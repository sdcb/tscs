// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream paths: .reference/TypeScript/tsc/internal/compiler/program.go,
// .reference/TypeScript/tsc/internal/binder/binder.go, and
// .reference/TypeScript/tsc/internal/tsoptions/commandLineParser.go.
// Apache-2.0 modifications: original Go verification/measurement report writer
// for the real load-and-full-bind benchmark. GC remains enabled and is never forced.
package main

import (
	"encoding/json"
	"fmt"
	"os"
	"runtime"
)

type verifyReport struct {
	SchemaVersion          int             `json:"schemaVersion"`
	Runtime                string          `json:"runtime"`
	RuntimeVersion         string          `json:"runtimeVersion"`
	Architecture           string          `json:"architecture"`
	ResourceLimits         resourceLimits  `json:"resourceLimits"`
	OK                     bool            `json:"ok"`
	Corpus                 string          `json:"corpus"`
	Workload               workloadSummary `json:"workload"`
	ParserFactoryNodeCount int64           `json:"parserFactoryNodeCount"`
	PhysicalFiles          []string        `json:"physicalFiles"`
}

type warmupReport struct {
	Passes         int         `json:"passes"`
	Load           loadMetric  `json:"load"`
	Bind           bindMetric  `json:"bind"`
	Total          totalMetric `json:"total"`
	WorkloadDigest string      `json:"workloadDigest"`
}

type measureReport struct {
	SchemaVersion            int             `json:"schemaVersion"`
	Runtime                  string          `json:"runtime"`
	RuntimeVersion           string          `json:"runtimeVersion"`
	Architecture             string          `json:"architecture"`
	ResourceLimits           resourceLimits  `json:"resourceLimits"`
	Corpus                   string          `json:"corpus"`
	ExpectedWorkloadVerified bool            `json:"expectedWorkloadVerified"`
	Warmup                   warmupReport    `json:"warmup"`
	Load                     loadMetric      `json:"load"`
	Bind                     bindMetric      `json:"bind"`
	Total                    totalMetric     `json:"total"`
	Workload                 workloadSummary `json:"workload"`
	ParserFactoryNodeCount   int64           `json:"parserFactoryNodeCount"`
}

func runVerify(corpus, root, output string) error {
	limits := applyResourceLimit()
	result, err := runPass(corpus, root)
	if err != nil {
		return err
	}
	report := verifyReport{
		SchemaVersion:          schemaVersion,
		Runtime:                "go",
		RuntimeVersion:         runtime.Version(),
		Architecture:           runtime.GOOS + "/" + runtime.GOARCH,
		ResourceLimits:         limits,
		OK:                     true,
		Corpus:                 corpus,
		Workload:               result.Summary,
		ParserFactoryNodeCount: result.ParserFactoryNodeCount,
		PhysicalFiles:          result.PhysicalFiles,
	}
	return writeJSONReport(output, report)
}

func runMeasure(corpus, root, expectedPath, output string, warmupPasses int) error {
	limits := applyResourceLimit()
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
	if err := validateWorkload(corpus, root, expected); err != nil {
		return fmt.Errorf("preflight workload verification failed before timing: %w", err)
	}

	warmup := warmupReport{Passes: warmupPasses, WorkloadDigest: expected.WorkloadDigest}
	for passIndex := 0; passIndex < warmupPasses; passIndex++ {
		result, err := runPass(corpus, root)
		if err != nil {
			return fmt.Errorf("warmup pass %d: %w", passIndex+1, err)
		}
		if result.Summary != expected {
			return fmt.Errorf("warmup workload mismatch: expected %s, got %s", expected.WorkloadDigest, result.Summary.WorkloadDigest)
		}
		warmup.Load.ElapsedNs += result.Load.ElapsedNs
		warmup.Load.AllocatedBytes += result.Load.AllocatedBytes
		warmup.Load.FileCount = result.Load.FileCount
		warmup.Bind.ElapsedNs += result.Bind.ElapsedNs
		warmup.Bind.AllocatedBytes += result.Bind.AllocatedBytes
		warmup.Bind.FileCount = result.Bind.FileCount
		warmup.Bind.BoundFileCount = result.Bind.BoundFileCount
		warmup.Total.ElapsedNs += result.Total.ElapsedNs
		warmup.Total.AllocatedBytes += result.Total.AllocatedBytes
		warmup.Total.FileCount = result.Total.FileCount
		warmup.Total.BoundFileCount = result.Total.BoundFileCount
	}

	measured, err := runPass(corpus, root)
	if err != nil {
		return fmt.Errorf("measured pass: %w", err)
	}
	if measured.Summary != expected {
		return fmt.Errorf("measured workload mismatch: expected %s, got %s", expected.WorkloadDigest, measured.Summary.WorkloadDigest)
	}
	report := measureReport{
		SchemaVersion:            schemaVersion,
		Runtime:                  "go",
		RuntimeVersion:           runtime.Version(),
		Architecture:             runtime.GOOS + "/" + runtime.GOARCH,
		ResourceLimits:           limits,
		Corpus:                   corpus,
		ExpectedWorkloadVerified: true,
		Warmup:                   warmup,
		Load:                     measured.Load,
		Bind:                     measured.Bind,
		Total:                    measured.Total,
		Workload:                 measured.Summary,
		ParserFactoryNodeCount:   measured.ParserFactoryNodeCount,
	}
	return writeJSONReport(output, report)
}

func writeJSONReport(path string, value any) error {
	if err := ensureParentDirectory(path); err != nil {
		return fmt.Errorf("create report directory: %w", err)
	}
	encoded, err := json.MarshalIndent(value, "", "  ")
	if err != nil {
		return fmt.Errorf("encode report: %w", err)
	}
	if err := os.WriteFile(path, append(encoded, '\n'), 0o644); err != nil {
		return fmt.Errorf("write report: %w", err)
	}
	return nil
}
