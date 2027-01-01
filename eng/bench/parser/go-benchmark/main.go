// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream paths: .reference/TypeScript/tsc/internal/parser/parser.go,
// .reference/TypeScript/tsc/internal/ast/ast.go, and
// .reference/TypeScript/tsc/internal/core/scriptkind.go.
// Apache-2.0 modifications: original Go parser benchmark and verification harness
// for the locked corpus; it calls the read-only upstream parser directly.
package main

import (
	"flag"
	"fmt"
	"os"
)

const (
	upstreamTag    = "v7.1.2"
	upstreamCommit = "715a8bf8d11b6ffac48be74167ea8caefa09e7a7"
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
	default:
		usage()
		os.Exit(2)
	}
	if err != nil {
		fmt.Fprintln(os.Stderr, "parser-benchmark-go:", err)
		os.Exit(2)
	}
}

func usage() {
	fmt.Fprintln(os.Stderr, "usage: parser-benchmark-go <verify|measure> [options]")
	fmt.Fprintln(os.Stderr, "  verify  --manifest-dir <dir> --vue-root <dir> --hono-root <dir> --output <jsonl>")
	fmt.Fprintln(os.Stderr, "  measure --vue-root <dir> --hono-root <dir> --eligible <jsonl> --coverage <json> --warmup <n> --batches <n> --iterations <n> --output <json>")
}

type stringFlags struct {
	manifestDir string
	vueRoot     string
	honoRoot    string
	output      string
	eligible    string
	coverage    string
	warmup      int
	batches     int
	iterations  int
}

func runVerifyCommand(args []string) error {
	var opts stringFlags
	fs := flag.NewFlagSet("verify", flag.ContinueOnError)
	fs.StringVar(&opts.manifestDir, "manifest-dir", "", "directory containing vue.sha256 and hono.sha256")
	fs.StringVar(&opts.vueRoot, "vue-root", "", "root containing the locked Vue input tree")
	fs.StringVar(&opts.honoRoot, "hono-root", "", "root containing the locked Hono input tree")
	fs.StringVar(&opts.output, "output", "", "verification JSON Lines output path")
	if err := fs.Parse(args); err != nil {
		return err
	}
	if fs.NArg() != 0 || opts.manifestDir == "" || opts.vueRoot == "" || opts.honoRoot == "" || opts.output == "" {
		return fmt.Errorf("verify requires --manifest-dir, --vue-root, --hono-root, and --output")
	}
	return runVerify(opts)
}

func runMeasureCommand(args []string) error {
	var opts stringFlags
	fs := flag.NewFlagSet("measure", flag.ContinueOnError)
	fs.StringVar(&opts.vueRoot, "vue-root", "", "root containing the locked Vue input tree")
	fs.StringVar(&opts.honoRoot, "hono-root", "", "root containing the locked Hono input tree")
	fs.StringVar(&opts.eligible, "eligible", "", "tree-verified eligible JSON Lines path")
	fs.StringVar(&opts.coverage, "coverage", "", "tree-comparison coverage JSON path")
	fs.IntVar(&opts.warmup, "warmup", -1, "warmup passes excluded from medians")
	fs.IntVar(&opts.batches, "batches", -1, "measured batch count")
	fs.IntVar(&opts.iterations, "iterations", -1, "passes over eligible inputs in each batch")
	fs.StringVar(&opts.output, "output", "", "measurement report JSON path")
	if err := fs.Parse(args); err != nil {
		return err
	}
	if fs.NArg() != 0 || opts.vueRoot == "" || opts.honoRoot == "" || opts.eligible == "" || opts.coverage == "" || opts.output == "" {
		return fmt.Errorf("measure requires --vue-root, --hono-root, --eligible, --coverage, and --output")
	}
	if opts.warmup < 0 || opts.batches < 1 || opts.iterations < 1 {
		return fmt.Errorf("measure requires non-negative --warmup, positive --batches, and positive --iterations")
	}
	return runMeasure(opts)
}
