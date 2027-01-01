// Apache-2.0 modifications: original semantic comparison tool for the tsc Go
// oracle differential artifacts. No upstream implementation is copied here.
package main

import (
	"encoding/json"
	"errors"
	"flag"
	"fmt"
	"io"
	"os"
	"path/filepath"
	"slices"
	"sort"
	"strings"

	"github.com/microsoft/TypeScript/tsc/oracle/internal/spec"
)

type manifest struct {
	ScannerCases []string `json:"scannerCases"`
	ParserCases  []string `json:"parserCases"`
	CLICases     []string `json:"cliCases"`
}

func main() {
	var reference, candidate, casesPath string
	flag.StringVar(&reference, "reference", "artifacts/reference/go", "reference result directory")
	flag.StringVar(&candidate, "candidate", "", "candidate result directory (required)")
	flag.StringVar(&casesPath, "manifest", "artifacts/reference/go/manifest.json", "result manifest")
	flag.Parse()
	if candidate == "" || flag.NArg() != 0 {
		fmt.Fprintln(os.Stderr, "oracle-diff: -candidate is required and positional arguments are not accepted")
		os.Exit(2)
	}
	if err := compareAll(reference, candidate, casesPath); err != nil {
		fmt.Fprintln(os.Stderr, "oracle-diff:", err)
		os.Exit(1)
	}
}

func compareAll(referenceDir, candidateDir, manifestPath string) error {
	data, err := os.ReadFile(manifestPath)
	if err != nil {
		return err
	}
	var m manifest
	if err := json.Unmarshal(data, &m); err != nil {
		return fmt.Errorf("parse manifest: %w", err)
	}
	failures := 0
	for _, c := range m.ScannerCases {
		name := filepath.Join("scanner", c+".json")
		if err := compareScanner(filepath.Join(referenceDir, name), filepath.Join(candidateDir, name)); err != nil {
			fmt.Printf("FAIL scanner %s\n%v\n", c, err)
			failures++
		} else {
			fmt.Printf("PASS scanner %s\n", c)
		}
	}
	for _, c := range m.ParserCases {
		name := filepath.Join("parser", c+".json")
		if err := compareParser(filepath.Join(referenceDir, name), filepath.Join(candidateDir, name)); err != nil {
			fmt.Printf("FAIL parser %s\n%v\n", c, err)
			failures++
		} else {
			fmt.Printf("PASS parser %s\n", c)
		}
	}
	for _, c := range m.CLICases {
		name := filepath.Join("cli", c+".json")
		if err := compareCLI(filepath.Join(referenceDir, name), filepath.Join(candidateDir, name)); err != nil {
			fmt.Printf("FAIL cli %s\n%v\n", c, err)
			failures++
		} else {
			fmt.Printf("PASS cli %s\n", c)
		}
	}
	total := len(m.ScannerCases) + len(m.ParserCases) + len(m.CLICases)
	if failures != 0 {
		return fmt.Errorf("%d of %d cases differ", failures, total)
	}
	fmt.Printf("OK: %d cases match\n", total)
	return nil
}

func compareScanner(refPath, candPath string) error {
	var ref, cand spec.ScannerDocument
	if err := decode(refPath, &ref); err != nil {
		return fmt.Errorf("reference: %w", err)
	}
	if err := decode(candPath, &cand); err != nil {
		return fmt.Errorf("candidate: %w", err)
	}
	var diffs []string
	compareComparable(&diffs, "/schemaVersion", ref.SchemaVersion, cand.SchemaVersion)
	compareComparable(&diffs, "/offsetUnit", ref.OffsetUnit, cand.OffsetUnit)
	compareComparable(&diffs, "/inputName", ref.InputName, cand.InputName)
	compareComparable(&diffs, "/inputSha256", ref.InputSha256, cand.InputSha256)
	compareComparable(&diffs, "/options", ref.Options, cand.Options)
	compareComparable(&diffs, "/tokens/count", len(ref.Tokens), len(cand.Tokens))
	limit := len(ref.Tokens)
	if len(cand.Tokens) < limit {
		limit = len(cand.Tokens)
	}
	for i := 0; i < limit && len(diffs) < 20; i++ {
		prefix := fmt.Sprintf("/tokens/%d", i)
		r, c := ref.Tokens[i], cand.Tokens[i]
		compareComparable(&diffs, prefix+"/fullStart", r.FullStart, c.FullStart)
		compareComparable(&diffs, prefix+"/pos", r.Pos, c.Pos)
		compareComparable(&diffs, prefix+"/end", r.End, c.End)
		compareComparable(&diffs, prefix+"/kind", r.Kind, c.Kind)
		compareComparable(&diffs, prefix+"/kindName", r.KindName, c.KindName)
		compareComparable(&diffs, prefix+"/flags", r.Flags, c.Flags)
		compareComparable(&diffs, prefix+"/textHex", r.TextHex, c.TextHex)
		compareComparable(&diffs, prefix+"/valueHex", r.ValueHex, c.ValueHex)
		compareComparable(&diffs, prefix+"/text", r.Text, c.Text)
		compareComparable(&diffs, prefix+"/value", r.Value, c.Value)
		compareSlice(&diffs, prefix+"/diagnostics", r.Diagnostics, c.Diagnostics)
	}
	return renderDiffs(diffs)
}

func compareCLI(refPath, candPath string) error {
	var ref, cand spec.CLIDocument
	if err := decode(refPath, &ref); err != nil {
		return fmt.Errorf("reference: %w", err)
	}
	if err := decode(candPath, &cand); err != nil {
		return fmt.Errorf("candidate: %w", err)
	}
	var diffs []string
	compareComparable(&diffs, "/schemaVersion", ref.SchemaVersion, cand.SchemaVersion)
	compareComparable(&diffs, "/case", ref.Case, cand.Case)
	compareSlice(&diffs, "/args", ref.Args, cand.Args)
	compareSlice(&diffs, "/inputs", ref.Inputs, cand.Inputs)
	compareComparable(&diffs, "/exitCode", ref.ExitCode, cand.ExitCode)
	compareComparable(&diffs, "/stdout", ref.Stdout, cand.Stdout)
	compareComparable(&diffs, "/stdoutSha256", ref.StdoutSha256, cand.StdoutSha256)
	compareComparable(&diffs, "/stderr", ref.Stderr, cand.Stderr)
	compareComparable(&diffs, "/stderrSha256", ref.StderrSha256, cand.StderrSha256)
	compareSlice(&diffs, "/emitted", ref.Emitted, cand.Emitted)
	return renderDiffs(diffs)
}

func compareParser(refPath, candPath string) error {
	var ref, cand spec.ParserDocument
	if err := decode(refPath, &ref); err != nil {
		return fmt.Errorf("reference: %w", err)
	}
	if err := decode(candPath, &cand); err != nil {
		return fmt.Errorf("candidate: %w", err)
	}
	var diffs []string
	compareComparable(&diffs, "/schemaVersion", ref.SchemaVersion, cand.SchemaVersion)
	compareComparable(&diffs, "/offsetUnit", ref.OffsetUnit, cand.OffsetUnit)
	compareComparable(&diffs, "/inputName", ref.InputName, cand.InputName)
	compareComparable(&diffs, "/inputSha256", ref.InputSha256, cand.InputSha256)
	compareComparable(&diffs, "/options", ref.Options, cand.Options)
	compareSlice(&diffs, "/diagnostics", ref.Diagnostics, cand.Diagnostics)
	compareParserNode(&diffs, "/sourceFile", ref.SourceFile, cand.SourceFile)
	return renderDiffs(diffs)
}

func compareParserNode(diffs *[]string, path string, want, got spec.ParserNode) {
	if len(*diffs) >= 30 {
		return
	}
	compareComparable(diffs, path+"/kind", want.Kind, got.Kind)
	compareComparable(diffs, path+"/kindName", want.KindName, got.KindName)
	compareComparable(diffs, path+"/pos", want.Pos, got.Pos)
	compareComparable(diffs, path+"/end", want.End, got.End)
	compareComparable(diffs, path+"/flags", want.Flags, got.Flags)
	compareComparable(diffs, path+"/modifierFlags", want.ModifierFlags, got.ModifierFlags)
	compareComparable(diffs, path+"/tokenFlags", want.TokenFlags, got.TokenFlags)
	compareComparable(diffs, path+"/templateFlags", want.TemplateFlags, got.TemplateFlags)
	compareOptionalString(diffs, path+"/text", want.Text, got.Text)
	compareOptionalString(diffs, path+"/textHex", want.TextHex, got.TextHex)
	compareOptionalString(diffs, path+"/rawText", want.RawText, got.RawText)
	compareOptionalString(diffs, path+"/rawTextHex", want.RawTextHex, got.RawTextHex)
	compareComparable(diffs, path+"/operatorKind", want.OperatorKind, got.OperatorKind)
	compareComparable(diffs, path+"/operatorKindName", want.OperatorKindName, got.OperatorKindName)
	compareOptionalBool(diffs, path+"/containsOnlyTriviaWhiteSpaces", want.ContainsOnlyTriviaWhiteSpaces, got.ContainsOnlyTriviaWhiteSpaces)
	compareComparable(diffs, path+"/children/count", len(want.Children), len(got.Children))
	limit := len(want.Children)
	if len(got.Children) < limit {
		limit = len(got.Children)
	}
	for i := 0; i < limit && len(*diffs) < 30; i++ {
		compareParserNode(diffs, fmt.Sprintf("%s/children/%d", path, i), want.Children[i], got.Children[i])
	}
}

func compareOptionalString(diffs *[]string, path string, want, got *string) {
	if want == nil || got == nil {
		if want == nil && got == nil {
			return
		}
		*diffs = append(*diffs, fmt.Sprintf("%s: want %s, got %s", path, format(want), format(got)))
		return
	}
	compareComparable(diffs, path, *want, *got)
}

func compareOptionalBool(diffs *[]string, path string, want, got *bool) {
	if want == nil || got == nil {
		if want == nil && got == nil {
			return
		}
		*diffs = append(*diffs, fmt.Sprintf("%s: want %s, got %s", path, format(want), format(got)))
		return
	}
	compareComparable(diffs, path, *want, *got)
}

func decode(path string, target any) error {
	data, err := os.ReadFile(path)
	if err != nil {
		return err
	}
	dec := json.NewDecoder(strings.NewReader(string(data)))
	dec.DisallowUnknownFields()
	if err := dec.Decode(target); err != nil {
		return fmt.Errorf("decode %s: %w", path, err)
	}
	var extra any
	if err := dec.Decode(&extra); err != io.EOF {
		if err == nil {
			return fmt.Errorf("decode %s: trailing JSON value", path)
		}
		return fmt.Errorf("decode %s: trailing data: %w", path, err)
	}
	return nil
}

func compareComparable[T comparable](diffs *[]string, path string, want, got T) {
	if want == got {
		return
	}
	*diffs = append(*diffs, fmt.Sprintf("%s: want %s, got %s", path, format(want), format(got)))
}

func compareSlice[T comparable](diffs *[]string, path string, want, got []T) {
	if slices.Equal(want, got) {
		return
	}
	*diffs = append(*diffs, fmt.Sprintf("%s: want %s, got %s", path, format(want), format(got)))
}

func format(value any) string {
	b, err := json.Marshal(value)
	if err != nil {
		return fmt.Sprint(value)
	}
	if len(b) > 240 {
		return string(b[:240]) + "..."
	}
	return string(b)
}

func renderDiffs(diffs []string) error {
	if len(diffs) == 0 {
		return nil
	}
	sort.Strings(diffs)
	return errors.New(strings.Join(diffs, "\n"))
}
