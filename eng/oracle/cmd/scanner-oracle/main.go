// Apache-2.0 modifications: original oracle harness for the locked Go
// microsoft/TypeScript v7.1.2 scanner at commit
// 715a8bf8d11b6ffac48be74167ea8caefa09e7a7. The upstream source is Apache-2.0
// and remains read-only; this command only observes its public Scanner state.
package main

import (
	"crypto/sha256"
	"encoding/hex"
	"encoding/json"
	"errors"
	"flag"
	"fmt"
	"os"
	"path/filepath"
	"strings"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/diagnostics"
	"github.com/microsoft/TypeScript/tsc/internal/scanner"
	"github.com/microsoft/TypeScript/tsc/oracle/internal/spec"
)

type cliOptions struct {
	inputPath   string
	outputPath  string
	variant     string
	target      string
	includeTriv bool
}

func main() {
	if err := run(os.Args[1:]); err != nil {
		fmt.Fprintln(os.Stderr, "scanner-oracle:", err)
		os.Exit(2)
	}
}

func run(args []string) error {
	var opts cliOptions
	fs := flag.NewFlagSet("scanner-oracle", flag.ContinueOnError)
	fs.SetOutput(os.Stderr)
	fs.StringVar(&opts.inputPath, "input", "", "input file (required)")
	fs.StringVar(&opts.outputPath, "output", "", "output JSON file (default stdout)")
	fs.StringVar(&opts.variant, "variant", "standard", "language variant: standard or jsx")
	fs.StringVar(&opts.target, "target", "esnext", "script target name")
	fs.BoolVar(&opts.includeTriv, "include-trivia", false, "emit trivia tokens instead of skipping them")
	if err := fs.Parse(args); err != nil {
		return err
	}
	if fs.NArg() != 0 {
		return fmt.Errorf("unexpected positional arguments: %v", fs.Args())
	}
	if opts.inputPath == "" {
		return errors.New("-input is required")
	}

	variant, err := parseVariant(opts.variant)
	if err != nil {
		return err
	}
	target, targetName, err := parseTarget(opts.target)
	if err != nil {
		return err
	}
	variantName := strings.ToLower(opts.variant)
	data, err := os.ReadFile(opts.inputPath)
	if err != nil {
		return err
	}

	doc, err := scanDocument(data, filepath.Base(opts.inputPath), variant, variantName, target, targetName, !opts.includeTriv)
	if err != nil {
		return err
	}
	encoded, err := json.MarshalIndent(doc, "", "  ")
	if err != nil {
		return err
	}
	encoded = append(encoded, '\n')
	if opts.outputPath == "" || opts.outputPath == "-" {
		_, err = os.Stdout.Write(encoded)
		return err
	}
	return os.WriteFile(opts.outputPath, encoded, 0o644)
}

func scanDocument(data []byte, inputName string, variant core.LanguageVariant, variantName string, target core.ScriptTarget, targetName string, skipTrivia bool) (spec.ScannerDocument, error) {
	s := scanner.NewScanner()
	s.SetLanguageVariant(variant)
	s.SetScriptTarget(target)
	s.SetSkipTrivia(skipTrivia)

	var pending []spec.Diagnostic
	s.SetOnError(func(d *diagnostics.Message, start, length int, args ...any) {
		pending = append(pending, spec.Diagnostic{
			Code:   int(d.Code()),
			Pos:    start,
			Length: length,
		})
	})
	s.SetText(string(data))

	maxTokens := len(data) + 2
	if maxTokens < 16 {
		maxTokens = 16
	}
	tokens := make([]spec.Token, 0, 32)
	for {
		if len(tokens) >= maxTokens {
			return spec.ScannerDocument{}, fmt.Errorf("scanner exceeded %d tokens", maxTokens)
		}
		pending = nil
		kind := s.Scan()
		diagnostics := pending
		if diagnostics == nil {
			diagnostics = []spec.Diagnostic{}
		}
		text := s.TokenText()
		value := s.TokenValue()
		tokens = append(tokens, spec.Token{
			Index:       len(tokens),
			FullStart:   s.TokenFullStart(),
			Pos:         s.TokenStart(),
			End:         s.TokenEnd(),
			Kind:        int(kind),
			KindName:    kindName(kind),
			Flags:       int(s.TokenFlags()),
			Text:        text,
			TextHex:     hex.EncodeToString([]byte(text)),
			Value:       value,
			ValueHex:    hex.EncodeToString([]byte(value)),
			Diagnostics: diagnostics,
		})
		if kind == ast.KindEndOfFile {
			break
		}
	}

	digest := sha256.Sum256(data)
	return spec.ScannerDocument{
		SchemaVersion: spec.SchemaVersion,
		OffsetUnit:    spec.OffsetUnit,
		InputName:     inputName,
		InputSha256:   hex.EncodeToString(digest[:]),
		Options: spec.Options{
			Variant:    variantName,
			Target:     targetName,
			SkipTrivia: skipTrivia,
		},
		Tokens: tokens,
	}, nil
}

func kindName(kind ast.Kind) string {
	// The port uses short Ast.Kind names with the Kind prefix removed.
	return strings.TrimPrefix(kind.String(), "Kind")
}

func parseVariant(value string) (core.LanguageVariant, error) {
	switch strings.ToLower(value) {
	case "standard":
		return core.LanguageVariantStandard, nil
	case "jsx":
		return core.LanguageVariantJSX, nil
	default:
		return 0, fmt.Errorf("unknown language variant %q", value)
	}
}

func parseTarget(value string) (core.ScriptTarget, string, error) {
	name := strings.ToLower(value)
	targets := map[string]core.ScriptTarget{
		"none":            core.ScriptTargetNone,
		"es5":             core.ScriptTargetES5,
		"es2015":          core.ScriptTargetES2015,
		"es2016":          core.ScriptTargetES2016,
		"es2017":          core.ScriptTargetES2017,
		"es2018":          core.ScriptTargetES2018,
		"es2019":          core.ScriptTargetES2019,
		"es2020":          core.ScriptTargetES2020,
		"es2021":          core.ScriptTargetES2021,
		"es2022":          core.ScriptTargetES2022,
		"es2023":          core.ScriptTargetES2023,
		"es2024":          core.ScriptTargetES2024,
		"es2025":          core.ScriptTargetES2025,
		"es2026":          core.ScriptTargetES2026,
		"esnext":          core.ScriptTargetESNext,
		"json":            core.ScriptTargetJSON,
		"latest":          core.ScriptTargetLatest,
		"latest-standard": core.ScriptTargetLatestStandard,
	}
	target, ok := targets[name]
	if !ok {
		return 0, "", fmt.Errorf("unknown script target %q", value)
	}
	return target, name, nil
}
