// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream paths: .reference/TypeScript/tsc/internal/compiler/program.go,
// .reference/TypeScript/tsc/internal/tsoptions/commandLineParser.go, and
// .reference/TypeScript/tsc/internal/binder/binder.go.
// Apache-2.0 modifications: original real-API Go project-graph loading and
// full-graph binding benchmark harness. English source documentation is part
// of the TypeScriptCS migration.
package main

import (
	"flag"
	"fmt"
	"os"
	"runtime"
	"strconv"
	"strings"
)

const (
	upstreamTag    = "v7.1.2"
	upstreamCommit = "715a8bf8d11b6ffac48be74167ea8caefa09e7a7"
	schemaVersion  = 1
	maxCores       = 2
)

func main() {
	if len(os.Args) < 2 {
		usage()
		os.Exit(2)
	}

	var err error
	switch os.Args[1] {
	case "verify":
		err = runVerifyCommand(os.Args[2:])
	case "measure":
		err = runMeasureCommand(os.Args[2:])
	case "profile":
		err = runProfileCommand(os.Args[2:])
	default:
		usage()
		os.Exit(2)
	}
	if err != nil {
		fmt.Fprintln(os.Stderr, "project-benchmark-go:", err)
		os.Exit(2)
	}
}

func usage() {
	fmt.Fprintln(os.Stderr, "usage: project-benchmark-go <verify|measure|profile> [options]")
	fmt.Fprintln(os.Stderr, "  verify  --corpus <vue|hono> --root <project-root> --output <json>")
	fmt.Fprintln(os.Stderr, "  measure --corpus <vue|hono> --root <project-root> --expected <workload.json> --warmup <n> --output <json>")
	fmt.Fprintln(os.Stderr, "  profile --corpus <vue|hono> --root <project-root> --expected <workload.json> --warmup <n> --iterations <n> --output <json> [--cpuprofile <pprof>] [--memprofile <pprof>]")
}

func runVerifyCommand(args []string) error {
	var corpus, root, output string
	fs := flag.NewFlagSet("verify", flag.ContinueOnError)
	fs.StringVar(&corpus, "corpus", "", "corpus label (vue or hono)")
	fs.StringVar(&root, "root", "", "root containing the locked project and its resolved inputs")
	fs.StringVar(&output, "output", "", "verification report JSON path")
	if err := fs.Parse(args); err != nil {
		return err
	}
	if fs.NArg() != 0 || corpus == "" || root == "" || output == "" {
		return fmt.Errorf("verify requires --corpus, --root, and --output")
	}
	return runVerify(corpus, root, output)
}

func runMeasureCommand(args []string) error {
	var corpus, root, expected, output string
	var warmup int
	fs := flag.NewFlagSet("measure", flag.ContinueOnError)
	fs.StringVar(&corpus, "corpus", "", "corpus label (vue or hono)")
	fs.StringVar(&root, "root", "", "root containing the locked project and its resolved inputs")
	fs.StringVar(&expected, "expected", "", "verified workload summary JSON path")
	fs.StringVar(&output, "output", "", "measurement sample JSON path")
	fs.IntVar(&warmup, "warmup", -1, "untimed complete warmup passes before the measured pass")
	if err := fs.Parse(args); err != nil {
		return err
	}
	if fs.NArg() != 0 || corpus == "" || root == "" || expected == "" || output == "" {
		return fmt.Errorf("measure requires --corpus, --root, --expected, --output, and --warmup")
	}
	if warmup < 1 {
		return fmt.Errorf("measure requires positive --warmup so equivalence is verified before timing")
	}
	return runMeasure(corpus, root, expected, output, warmup)
}

func runProfileCommand(args []string) error {
	var corpus, root, expected, output, cpuProfile, memProfile string
	var warmup, iterations, memProfileRate int
	fs := flag.NewFlagSet("profile", flag.ContinueOnError)
	fs.StringVar(&corpus, "corpus", "", "corpus label (vue or hono)")
	fs.StringVar(&root, "root", "", "root containing the locked project and its resolved inputs")
	fs.StringVar(&expected, "expected", "", "verified workload summary JSON path")
	fs.StringVar(&output, "output", "", "profiling report JSON path")
	fs.StringVar(&cpuProfile, "cpuprofile", "", "optional Go pprof CPU profile output path")
	fs.StringVar(&memProfile, "memprofile", "", "optional Go pprof allocation profile output path")
	fs.IntVar(&warmup, "warmup", -1, "untimed steady-state load-and-bind warmup passes")
	fs.IntVar(&iterations, "iterations", -1, "profiled load-and-bind passes")
	fs.IntVar(&memProfileRate, "memprofilerate", 65536, "allocation sampling interval in bytes (0 keeps the runtime default)")
	if err := fs.Parse(args); err != nil {
		return err
	}
	if fs.NArg() != 0 || corpus == "" || root == "" || expected == "" || output == "" {
		return fmt.Errorf("profile requires --corpus, --root, --expected, --output, --warmup, and --iterations")
	}
	if warmup < 1 || iterations < 1 || memProfileRate < 0 {
		return fmt.Errorf("profile requires positive --warmup, positive --iterations, and non-negative --memprofilerate")
	}
	return runProfile(corpus, root, expected, output, warmup, iterations, cpuProfile, memProfile, memProfileRate)
}

type resourceLimits struct {
	MaxCores            int  `json:"maxCores"`
	Enforced            bool `json:"enforced"`
	EffectiveProcessors int  `json:"effectiveProcessors"`
	GoMaxProcs          int  `json:"goMaxProcs"`
}

func applyResourceLimit() resourceLimits {
	effective := maxCores
	if raw := strings.TrimSpace(os.Getenv("TSCS_BENCH_EFFECTIVE_CORES")); raw != "" {
		if value, err := strconv.Atoi(raw); err == nil && value > 0 && value < effective {
			effective = value
		}
	}
	runtime.GOMAXPROCS(effective)
	return resourceLimits{
		MaxCores:            maxCores,
		Enforced:            true,
		EffectiveProcessors: effective,
		GoMaxProcs:          runtime.GOMAXPROCS(0),
	}
}
