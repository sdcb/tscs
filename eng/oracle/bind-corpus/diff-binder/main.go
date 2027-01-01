// Apache-2.0 modifications: file-oriented differential coordinator for the
// Go TypeScript v7.1.2 Binder and the TypeScriptCS Binder.BindSourceFile entry.
// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/binder/binder.go.
// Each file is isolated; probe errors, crashes, timeouts, and protocol failures
// are classified and the affected probe is restarted without stopping a batch.
package main

import (
	"encoding/json"
	"errors"
	"flag"
	"fmt"
	"os"
	"path/filepath"
	"strings"
	"time"
)

type multiFlag []string

func (m *multiFlag) String() string {
	return strings.Join(*m, ",")
}

func (m *multiFlag) Set(value string) error {
	*m = append(*m, value)
	return nil
}

type groupStats struct {
	Label                 string
	Kind                  string
	Entries               []manifestEntry
	Files                 int64
	Passed                int64
	Mismatched            int64
	ProbeFailures         int64
	Timeouts              int64
	Crashes               int64
	ProtocolFailures      int64
	ProbeErrors           int64
	GoSucceeded           int64
	CSharpSucceeded       int64
	SourceSymbols         int64
	Nodes                 int64
	Tables                int64
	SymbolRecords         int64
	Diagnostics           int64
	ExternalNodes         int64
	Flows                 int64
	FlowSlots             int64
	ModuleAugmentations   int64
	PatternAmbientModules int64
}

type jsonGroupSummary struct {
	Label                 string `json:"label"`
	Kind                  string `json:"kind"`
	Files                 int64  `json:"files"`
	Passed                int64  `json:"passed"`
	Mismatched            int64  `json:"mismatched"`
	ProbeFailures         int64  `json:"probeFailures"`
	Failed                int64  `json:"failed"`
	Timeouts              int64  `json:"timeouts"`
	Crashes               int64  `json:"crashes"`
	ProtocolFailures      int64  `json:"protocolFailures"`
	ProbeErrors           int64  `json:"probeErrors"`
	GoSucceeded           int64  `json:"goSucceeded"`
	CSharpSucceeded       int64  `json:"csharpSucceeded"`
	SourceSymbols         int64  `json:"sourceSymbols"`
	Nodes                 int64  `json:"nodes"`
	Tables                int64  `json:"tables"`
	SymbolRecords         int64  `json:"symbolRecords"`
	Diagnostics           int64  `json:"diagnostics"`
	ExternalNodes         int64  `json:"externalNodes"`
	Flows                 int64  `json:"flows"`
	FlowSlots             int64  `json:"flowSlots"`
	ModuleAugmentations   int64  `json:"moduleAugmentations"`
	PatternAmbientModules int64  `json:"patternAmbientModules"`
}

type jsonSummary struct {
	SchemaVersion         int                `json:"schemaVersion"`
	Mode                  string             `json:"mode"`
	TimeoutMillis         int64              `json:"timeoutMilliseconds"`
	Groups                []jsonGroupSummary `json:"groups"`
	Files                 int64              `json:"files"`
	Passed                int64              `json:"passed"`
	Mismatched            int64              `json:"mismatched"`
	ProbeFailures         int64              `json:"probeFailures"`
	Failed                int64              `json:"failed"`
	Timeouts              int64              `json:"timeouts"`
	Crashes               int64              `json:"crashes"`
	ProtocolFailures      int64              `json:"protocolFailures"`
	ProbeErrors           int64              `json:"probeErrors"`
	GoSucceeded           int64              `json:"goSucceeded"`
	CSharpSucceeded       int64              `json:"csharpSucceeded"`
	SourceSymbols         int64              `json:"sourceSymbols"`
	Nodes                 int64              `json:"nodes"`
	Tables                int64              `json:"tables"`
	SymbolRecords         int64              `json:"symbolRecords"`
	Diagnostics           int64              `json:"diagnostics"`
	ExternalNodes         int64              `json:"externalNodes"`
	Flows                 int64              `json:"flows"`
	FlowSlots             int64              `json:"flowSlots"`
	ModuleAugmentations   int64              `json:"moduleAugmentations"`
	PatternAmbientModules int64              `json:"patternAmbientModules"`
	DetailsPrinted        int                `json:"detailsPrinted"`
	Stopped               bool               `json:"stopped"`
	MismatchFields        map[string]int64   `json:"mismatchFields"`
	FailureClasses        map[string]int64   `json:"failureClasses"`
	ElapsedMillis         int64              `json:"elapsedMilliseconds"`
}

func main() {
	os.Exit(run())
}

func run() int {
	fs := flag.NewFlagSet("diff-binder", flag.ContinueOnError)
	fs.SetOutput(os.Stderr)
	var fileArgs multiFlag
	var manifestArgs multiFlag
	var rootArgs multiFlag
	var goProbeArgs multiFlag
	var csharpProbeArgs multiFlag
	goProbePath := fs.String("go-probe", "", "Go binder probe executable")
	csharpProbePath := fs.String("csharp-probe", "", "C# binder probe executable or dotnet host")
	fs.Var(&goProbeArgs, "go-probe-arg", "additional Go probe argument (repeatable)")
	fs.Var(&csharpProbeArgs, "csharp-probe-arg", "additional C# probe argument (repeatable)")
	fs.Var(&fileArgs, "file", "single source file to compare (repeatable)")
	fs.Var(&manifestArgs, "manifest", "locked manifest as label=path (repeatable)")
	fs.Var(&rootArgs, "root", "manifest corpus root as label=path (repeatable)")
	maxFiles := fs.Int64("max-files", 0, "maximum files to process; 0 is unlimited")
	maxFailures := fs.Int("max-failures", 20, "maximum failing files to print; 0 suppresses details; -1 prints all")
	maxFieldDiffs := fs.Int("max-field-diffs", 20, "maximum differences retained per file; 0 retains none; -1 retains all")
	progressEvery := fs.Int64("progress-every", 50, "progress interval in files; 0 disables progress")
	timeout := fs.Duration("timeout", 30*time.Second, "timeout for one complete probe response")
	reportPath := fs.String("report", "", "optional JSON Lines path for every per-file outcome")
	jsonSummaryPath := fs.String("json-summary", "", "optional path for aggregate JSON summary")
	dumpDir := fs.String("dump-dir", "", "optional directory for full per-file probe responses")
	verbose := fs.Bool("verbose", false, "print one line per passing file")
	failFast := fs.Bool("fail-fast", false, "stop after the first mismatch or probe failure")
	if err := fs.Parse(os.Args[1:]); err != nil {
		if errors.Is(err, flag.ErrHelp) {
			return 0
		}
		return 2
	}
	fileArgs = append(fileArgs, fs.Args()...)

	if len(fileArgs) == 0 && len(manifestArgs) == 0 {
		fmt.Fprintln(os.Stderr, "diff-binder: at least one --file or --manifest is required")
		return 2
	}
	if *goProbePath == "" || *csharpProbePath == "" {
		fmt.Fprintln(os.Stderr, "diff-binder: --go-probe and --csharp-probe are required")
		return 2
	}
	if *timeout <= 0 {
		fmt.Fprintln(os.Stderr, "diff-binder: --timeout must be positive")
		return 2
	}
	if *maxFiles < 0 || *maxFailures < -1 || *maxFieldDiffs < -1 || *progressEvery < 0 {
		fmt.Fprintln(os.Stderr, "diff-binder: invalid numeric limit")
		return 2
	}

	manifestSpecs, err := parseLabeledPaths(manifestArgs)
	if err != nil {
		fmt.Fprintln(os.Stderr, "diff-binder: --manifest:", err)
		return 2
	}
	rootSpecs, err := parseLabeledPaths(rootArgs)
	if err != nil {
		fmt.Fprintln(os.Stderr, "diff-binder: --root:", err)
		return 2
	}
	rootByLabel := make(map[string]string, len(rootSpecs))
	for _, root := range rootSpecs {
		rootByLabel[root.Label] = root.Path
	}
	usedRootLabels := make(map[string]bool, len(manifestSpecs))
	groups := make([]groupStats, 0, len(manifestSpecs)+1)
	if len(fileArgs) > 0 {
		groups = append(groups, groupStats{Label: "file", Kind: "file"})
	}
	for _, spec := range manifestSpecs {
		rootPath, ok := rootByLabel[spec.Label]
		if !ok {
			fmt.Fprintf(os.Stderr, "diff-binder: no --root provided for manifest label %q\n", spec.Label)
			return 2
		}
		usedRootLabels[spec.Label] = true
		entries, loadErr := loadManifest(spec.Label, spec.Path, rootPath)
		if loadErr != nil {
			fmt.Fprintln(os.Stderr, "diff-binder:", loadErr)
			return 2
		}
		groups = append(groups, groupStats{Label: spec.Label, Kind: "manifest", Entries: entries})
	}
	for label := range rootByLabel {
		if !usedRootLabels[label] {
			fmt.Fprintf(os.Stderr, "diff-binder: --root label %q has no matching --manifest\n", label)
			return 2
		}
	}

	goProbe := newProbeClient("go", *goProbePath, []string(goProbeArgs))
	csharpProbe := newProbeClient("csharp", *csharpProbePath, []string(csharpProbeArgs))
	if failure := goProbe.start(); failure != nil {
		fmt.Fprintf(os.Stderr, "diff-binder: %s: %s\n", failure.Class, failure.Detail)
		return 2
	}
	defer goProbe.reset(true)
	if failure := csharpProbe.start(); failure != nil {
		fmt.Fprintf(os.Stderr, "diff-binder: %s: %s\n", failure.Class, failure.Detail)
		return 2
	}
	defer csharpProbe.reset(true)
	if *dumpDir != "" {
		if err := os.MkdirAll(*dumpDir, 0o755); err != nil {
			fmt.Fprintln(os.Stderr, "diff-binder: create dump directory:", err)
			return 2
		}
	}
	var reportFile *os.File
	if *reportPath != "" {
		if err := os.MkdirAll(filepath.Dir(*reportPath), 0o755); err != nil {
			fmt.Fprintln(os.Stderr, "diff-binder: create report directory:", err)
			return 2
		}
		reportFile, err = os.Create(*reportPath)
		if err != nil {
			fmt.Fprintln(os.Stderr, "diff-binder: create report:", err)
			return 2
		}
		defer reportFile.Close()
	}

	cfg := &diffConfig{
		timeout:       timeout.Milliseconds(),
		maxFieldDiffs: *maxFieldDiffs,
		fieldCounts:   make(map[string]int64),
		classCounts:   make(map[string]int64),
	}
	started := time.Now()
	var nextID int64 = 1
	var totalFiles int64
	var totalPassed int64
	var totalMismatched int64
	var totalProbeFailures int64
	var totalTimeouts int64
	var totalCrashes int64
	var totalProtocolFailures int64
	var totalProbeErrors int64
	var totalGoSucceeded int64
	var totalCSharpSucceeded int64
	var totalSourceSymbols int64
	var totalNodes int64
	var totalTables int64
	var totalSymbolRecords int64
	var totalDiagnostics int64
	var totalExternalNodes int64
	var totalFlows int64
	var totalFlowSlots int64
	var totalModuleAugmentations int64
	var totalPatternAmbientModules int64
	failuresPrinted := 0
	stopped := false

	recordOutcome := func(groupIndex int, outcome fileOutcome) error {
		group := &groups[groupIndex]
		group.Files++
		totalFiles++
		if outcome.Go.Status == "ok" {
			group.GoSucceeded++
			totalGoSucceeded++
			group.SourceSymbols += int64(outcome.Go.SourceSymbolCount)
			totalSourceSymbols += int64(outcome.Go.SourceSymbolCount)
			group.Nodes += int64(outcome.Go.NodeCount)
			totalNodes += int64(outcome.Go.NodeCount)
			group.Tables += int64(outcome.Go.TableCount)
			totalTables += int64(outcome.Go.TableCount)
			group.SymbolRecords += int64(outcome.Go.SymbolRecordCount)
			totalSymbolRecords += int64(outcome.Go.SymbolRecordCount)
			group.Diagnostics += int64(outcome.Go.DiagnosticCount)
			totalDiagnostics += int64(outcome.Go.DiagnosticCount)
			group.ExternalNodes += int64(outcome.Go.ExternalNodeCount)
			totalExternalNodes += int64(outcome.Go.ExternalNodeCount)
			group.Flows += int64(outcome.Go.FlowCount)
			totalFlows += int64(outcome.Go.FlowCount)
			group.FlowSlots += int64(outcome.Go.FlowSlotCount)
			totalFlowSlots += int64(outcome.Go.FlowSlotCount)
			group.ModuleAugmentations += int64(outcome.Go.ModuleAugmentationCount)
			totalModuleAugmentations += int64(outcome.Go.ModuleAugmentationCount)
			group.PatternAmbientModules += int64(outcome.Go.PatternAmbientModuleCount)
			totalPatternAmbientModules += int64(outcome.Go.PatternAmbientModuleCount)
		}
		if outcome.CSharp != nil && outcome.CSharp.Status == "ok" {
			group.CSharpSucceeded++
			totalCSharpSucceeded++
		}
		switch outcome.Status {
		case "pass":
			group.Passed++
			totalPassed++
		case "mismatch":
			group.Mismatched++
			totalMismatched++
		case "probe_failure", "go_failure":
			group.ProbeFailures++
			totalProbeFailures++
			switch classifyTransport(outcome) {
			case "timeout":
				group.Timeouts++
				totalTimeouts++
			case "crash":
				group.Crashes++
				totalCrashes++
			case "protocol":
				group.ProtocolFailures++
				totalProtocolFailures++
			case "error":
				group.ProbeErrors++
				totalProbeErrors++
			}
		}
		if reportFile != nil {
			encoded, err := json.Marshal(outcome)
			if err != nil {
				return err
			}
			encoded = append(encoded, '\n')
			if _, err := reportFile.Write(encoded); err != nil {
				return err
			}
		}
		if outcome.failed() {
			if *maxFailures < 0 || failuresPrinted < *maxFailures {
				printOutcome(outcome)
				failuresPrinted++
			}
		} else if *verbose {
			fmt.Printf("PASS [%s] %s nodes=%d tables=%d symbols=%d diagnostics=%d elapsed=%dms\n",
				outcome.Group,
				outcome.Path,
				outcome.Go.NodeCount,
				outcome.Go.TableCount,
				outcome.Go.SymbolRecordCount,
				outcome.Go.DiagnosticCount,
				outcome.ElapsedMilliseconds,
			)
		}
		if *progressEvery > 0 && totalFiles%*progressEvery == 0 {
			fmt.Fprintf(os.Stderr, "progress: files=%d passed=%d mismatched=%d probeFailures=%d\n",
				totalFiles, totalPassed, totalMismatched, totalProbeFailures)
		}
		if *failFast && outcome.failed() {
			stopped = true
		}
		return nil
	}

	processPath := func(groupIndex int, displayPath, fullPath string) error {
		if *maxFiles > 0 && totalFiles >= *maxFiles {
			stopped = true
			return errors.New("stop")
		}
		id := nextID
		nextID++
		outcome, executeErr := executeFile(goProbe, csharpProbe, id, groups[groupIndex].Label, displayPath, fullPath, *dumpDir, cfg)
		if executeErr != nil {
			return executeErr
		}
		return recordOutcome(groupIndex, outcome)
	}

	groupOffset := 0
	if len(fileArgs) > 0 {
		groupOffset = 1
		for _, rawFile := range fileArgs {
			absolute, resolveErr := filepath.Abs(rawFile)
			if resolveErr != nil {
				fmt.Fprintln(os.Stderr, "diff-binder: resolve file:", resolveErr)
				return 2
			}
			if err := processPath(0, filepath.Base(absolute), filepath.Clean(absolute)); err != nil {
				if stopped {
					break
				}
				fmt.Fprintln(os.Stderr, "diff-binder:", err)
				return 2
			}
			if stopped {
				break
			}
		}
	}
	if !stopped {
		for manifestIndex := range manifestSpecs {
			groupIndex := groupOffset + manifestIndex
			for _, entry := range groups[groupIndex].Entries {
				if err := processPath(groupIndex, entry.Relative, entry.FullPath); err != nil {
					if stopped {
						break
					}
					fmt.Fprintln(os.Stderr, "diff-binder:", err)
					return 2
				}
				if stopped {
					break
				}
			}
			if stopped {
				break
			}
		}
	}

	totalFailed := totalMismatched + totalProbeFailures
	groupSummaries := make([]jsonGroupSummary, len(groups))
	for index, group := range groups {
		fmt.Printf("GROUP %s kind=%s files=%d passed=%d mismatched=%d probeFailures=%d failed=%d timeouts=%d crashes=%d protocolFailures=%d probeErrors=%d goOk=%d csharpOk=%d nodes=%d tables=%d symbols=%d diagnostics=%d externalNodes=%d flows=%d flowSlots=%d moduleAugmentations=%d patternAmbientModules=%d\n",
			group.Label,
			group.Kind,
			group.Files,
			group.Passed,
			group.Mismatched,
			group.ProbeFailures,
			group.Mismatched+group.ProbeFailures,
			group.Timeouts,
			group.Crashes,
			group.ProtocolFailures,
			group.ProbeErrors,
			group.GoSucceeded,
			group.CSharpSucceeded,
			group.Nodes,
			group.Tables,
			group.SymbolRecords,
			group.Diagnostics,
			group.ExternalNodes,
			group.Flows,
			group.FlowSlots,
			group.ModuleAugmentations,
			group.PatternAmbientModules,
		)
		groupSummaries[index] = jsonGroupSummary{
			Label:                 group.Label,
			Kind:                  group.Kind,
			Files:                 group.Files,
			Passed:                group.Passed,
			Mismatched:            group.Mismatched,
			ProbeFailures:         group.ProbeFailures,
			Failed:                group.Mismatched + group.ProbeFailures,
			Timeouts:              group.Timeouts,
			Crashes:               group.Crashes,
			ProtocolFailures:      group.ProtocolFailures,
			ProbeErrors:           group.ProbeErrors,
			GoSucceeded:           group.GoSucceeded,
			CSharpSucceeded:       group.CSharpSucceeded,
			SourceSymbols:         group.SourceSymbols,
			Nodes:                 group.Nodes,
			Tables:                group.Tables,
			SymbolRecords:         group.SymbolRecords,
			Diagnostics:           group.Diagnostics,
			ExternalNodes:         group.ExternalNodes,
			Flows:                 group.Flows,
			FlowSlots:             group.FlowSlots,
			ModuleAugmentations:   group.ModuleAugmentations,
			PatternAmbientModules: group.PatternAmbientModules,
		}
	}
	if len(cfg.fieldCounts) > 0 {
		fmt.Printf("MISMATCH_FIELDS %s\n", formatCounts(cfg.fieldCounts))
	}
	if len(cfg.classCounts) > 0 {
		fmt.Printf("FAILURE_CLASSES %s\n", formatCounts(cfg.classCounts))
	}
	stoppedSuffix := ""
	if stopped {
		stoppedSuffix = " stopped=true"
	}
	elapsed := time.Since(started)
	fmt.Printf("SUMMARY mode=compare files=%d passed=%d mismatched=%d probeFailures=%d failed=%d timeouts=%d crashes=%d protocolFailures=%d probeErrors=%d goOk=%d csharpOk=%d nodes=%d tables=%d symbols=%d diagnostics=%d externalNodes=%d flows=%d flowSlots=%d moduleAugmentations=%d patternAmbientModules=%d detailsPrinted=%d elapsed=%s%s\n",
		totalFiles,
		totalPassed,
		totalMismatched,
		totalProbeFailures,
		totalFailed,
		totalTimeouts,
		totalCrashes,
		totalProtocolFailures,
		totalProbeErrors,
		totalGoSucceeded,
		totalCSharpSucceeded,
		totalNodes,
		totalTables,
		totalSymbolRecords,
		totalDiagnostics,
		totalExternalNodes,
		totalFlows,
		totalFlowSlots,
		totalModuleAugmentations,
		totalPatternAmbientModules,
		failuresPrinted,
		elapsed.Round(time.Millisecond),
		stoppedSuffix,
	)
	if *jsonSummaryPath != "" {
		if err := os.MkdirAll(filepath.Dir(*jsonSummaryPath), 0o755); err != nil {
			fmt.Fprintln(os.Stderr, "diff-binder: create summary directory:", err)
			return 2
		}
		summary := jsonSummary{
			SchemaVersion:         1,
			Mode:                  "compare",
			TimeoutMillis:         timeout.Milliseconds(),
			Groups:                groupSummaries,
			Files:                 totalFiles,
			Passed:                totalPassed,
			Mismatched:            totalMismatched,
			ProbeFailures:         totalProbeFailures,
			Failed:                totalFailed,
			Timeouts:              totalTimeouts,
			Crashes:               totalCrashes,
			ProtocolFailures:      totalProtocolFailures,
			ProbeErrors:           totalProbeErrors,
			GoSucceeded:           totalGoSucceeded,
			CSharpSucceeded:       totalCSharpSucceeded,
			SourceSymbols:         totalSourceSymbols,
			Nodes:                 totalNodes,
			Tables:                totalTables,
			SymbolRecords:         totalSymbolRecords,
			Diagnostics:           totalDiagnostics,
			ExternalNodes:         totalExternalNodes,
			Flows:                 totalFlows,
			FlowSlots:             totalFlowSlots,
			ModuleAugmentations:   totalModuleAugmentations,
			PatternAmbientModules: totalPatternAmbientModules,
			DetailsPrinted:        failuresPrinted,
			Stopped:               stopped,
			MismatchFields:        cfg.fieldCounts,
			FailureClasses:        cfg.classCounts,
			ElapsedMillis:         elapsed.Milliseconds(),
		}
		encoded, err := json.MarshalIndent(summary, "", "  ")
		if err != nil {
			fmt.Fprintln(os.Stderr, "diff-binder: encode summary:", err)
			return 2
		}
		encoded = append(encoded, '\n')
		if err := os.WriteFile(*jsonSummaryPath, encoded, 0o644); err != nil {
			fmt.Fprintln(os.Stderr, "diff-binder: write summary:", err)
			return 2
		}
	}
	if totalFailed > 0 {
		return 1
	}
	return 0
}

func executeFile(
	goProbe *probeClient,
	csharpProbe *probeClient,
	id int64,
	group string,
	displayPath string,
	fullPath string,
	dumpDir string,
	cfg *diffConfig,
) (fileOutcome, error) {
	started := time.Now()
	outcome := fileOutcome{
		SchemaVersion:  1,
		ID:             id,
		Group:          group,
		Path:           displayPath,
		FailureClasses: make([]string, 0),
		Differences:    make([]fieldDiff, 0),
		classSet:       make(map[string]struct{}),
	}

	goSendFailure := goProbe.send(id, fullPath)
	csSendFailure := csharpProbe.send(id, fullPath)
	goReply := goProbe.complete(id, time.Duration(cfg.timeout)*time.Millisecond, goSendFailure)
	csReply := csharpProbe.complete(id, time.Duration(cfg.timeout)*time.Millisecond, csSendFailure)

	if dumpDir != "" {
		if err := writeProbeDump(dumpDir, id, "go", goReply); err != nil {
			return outcome, err
		}
		if err := writeProbeDump(dumpDir, id, "csharp", csReply); err != nil {
			return outcome, err
		}
	}

	outcome.Go = summarizeProbe(goReply, "go")
	csSummary := summarizeProbe(csReply, "csharp")
	outcome.CSharp = &csSummary
	outcome.ElapsedMilliseconds = time.Since(started).Milliseconds()
	if goReply.Failure != nil || csReply.Failure != nil {
		if goReply.Failure != nil {
			outcome.addClass(goReply.Failure.Class)
		}
		if csReply.Failure != nil {
			outcome.addClass(csReply.Failure.Class)
		}
		outcome.finalizeClasses()
		for _, class := range outcome.FailureClasses {
			cfg.classCounts[class]++
		}
		outcome.Status = "probe_failure"
		return outcome, nil
	}

	compareResponses(cfg, &outcome, goReply.Response, csReply.Response)
	outcome.finalizeClasses()
	if len(outcome.FailureClasses) == 0 {
		outcome.Status = "pass"
		outcome.Passed = true
	} else {
		outcome.Status = "mismatch"
	}
	outcome.ElapsedMilliseconds = time.Since(started).Milliseconds()
	return outcome, nil
}

func classifyTransport(outcome fileOutcome) string {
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

func writeProbeDump(directory string, id int64, name string, reply probeReply) error {
	var value any
	if reply.Response != nil {
		value = reply.Response
	} else if reply.Failure != nil {
		value = map[string]any{
			"id":        id,
			"ok":        false,
			"errorKind": reply.Failure.Class,
			"message":   reply.Failure.Detail,
		}
	} else {
		value = map[string]any{"id": id, "ok": false, "message": "probe returned no result"}
	}
	data, err := json.MarshalIndent(value, "", "  ")
	if err != nil {
		return err
	}
	data = append(data, '\n')
	path := filepath.Join(directory, fmt.Sprintf("%06d.%s.json", id, name))
	return os.WriteFile(path, data, 0o644)
}

func printOutcome(outcome fileOutcome) {
	if outcome.Status == "mismatch" {
		fmt.Printf("MISMATCH [%s] %s classes=%s differences=%d truncated=%t elapsed=%dms\n",
			outcome.Group,
			outcome.Path,
			strings.Join(outcome.FailureClasses, ","),
			len(outcome.Differences),
			outcome.DifferencesTruncated,
			outcome.ElapsedMilliseconds,
		)
		if outcome.FirstDifference != nil {
			diff := outcome.FirstDifference
			fmt.Printf("  first class=%s field=%s path=%s go=%q csharp=%q\n",
				diff.Class,
				diff.Field,
				diff.Path,
				truncateValue(diff.Go, 180),
				truncateValue(diff.CSharp, 180),
			)
		}
		return
	}
	fmt.Printf("PROBE_FAILURE [%s] %s classes=%s elapsed=%dms\n",
		outcome.Group,
		outcome.Path,
		strings.Join(outcome.FailureClasses, ","),
		outcome.ElapsedMilliseconds,
	)
	fmt.Printf("  go status=%s class=%s message=%q\n", outcome.Go.Status, outcome.Go.ErrorClass, truncateValue(outcome.Go.Message, 180))
	if outcome.CSharp != nil {
		fmt.Printf("  csharp status=%s class=%s message=%q\n", outcome.CSharp.Status, outcome.CSharp.ErrorClass, truncateValue(outcome.CSharp.Message, 180))
	}
}

func truncateValue(value string, limit int) string {
	if len(value) <= limit {
		return value
	}
	return value[:limit] + "..."
}
