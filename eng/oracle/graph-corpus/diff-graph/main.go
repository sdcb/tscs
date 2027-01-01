// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Ordered differential coordinator for locked Go Program and C# ProgramGraph snapshots.
// English documentation is part of the TypeScriptCS port.

package main

import (
	"bytes"
	"context"
	"encoding/json"
	"fmt"
	"io"
	"os"
	"os/exec"
	"path/filepath"
	"strings"
	"time"
)

type difference struct {
	Path   string "json:\"path\""
	Go     string "json:\"go\""
	CSharp string "json:\"csharp\""
}

type corpusSummary struct {
	Label           string       "json:\"label\""
	Status          string       "json:\"status\""
	FileCount       int          "json:\"fileCount\""
	DifferenceCount int          "json:\"differenceCount\""
	GoSnapshot      string       "json:\"goSnapshot\""
	CSharpSnapshot  string       "json:\"csharpSnapshot\""
	GoExitCode      int          "json:\"goExitCode\""
	CSharpExitCode  int          "json:\"csharpExitCode\""
	Differences     []difference "json:\"differences\""
	Error           string       "json:\"error,omitempty\""
}

type summary struct {
	SchemaVersion int             "json:\"schemaVersion\""
	Pass          bool            "json:\"pass\""
	Corpora       []corpusSummary "json:\"corpora\""
}

type valueKind uint8

const (
	nullKind valueKind = iota
	boolKind
	numberKind
	stringKind
	arrayKind
	objectKind
)

type orderedPair struct {
	Key   string
	Value orderedValue
}

type orderedValue struct {
	Kind   valueKind
	Bool   bool
	Number json.Number
	String string
	Array  []orderedValue
	Object []orderedPair
}

type corpusArgument struct {
	Label string
	Root  string
}

type options struct {
	goProbe     string
	csharpProbe string
	csharpArgs  []string
	corpora     []corpusArgument
	reportDir   string
	maxDiffs    int
	timeout     time.Duration
}

func main() {
	if err := run(); err != nil {
		fmt.Fprintln(os.Stderr, "diff-graph:", err)
		os.Exit(2)
	}
}

func run() error {
	opts, err := parseOptions(os.Args[1:])
	if err != nil {
		return err
	}
	if err := os.MkdirAll(opts.reportDir, 0o755); err != nil {
		return fmt.Errorf("create report directory: %w", err)
	}

	result := summary{SchemaVersion: 1, Pass: true}
	for _, corpus := range opts.corpora {
		item := compareCorpus(opts, corpus)
		result.Corpora = append(result.Corpora, item)
		if item.Status != "match" {
			result.Pass = false
		}
		switch item.Status {
		case "match":
			fmt.Printf("GRAPH_CORPUS_OK label=%s files=%d differences=0\n", item.Label, item.FileCount)
		case "diff":
			fmt.Printf("GRAPH_CORPUS_DIFF label=%s files=%d differences=%d\n", item.Label, item.FileCount, item.DifferenceCount)
			for _, diff := range item.Differences {
				fmt.Printf("DIFF label=%s path=%s go=%s csharp=%s\n", item.Label, diff.Path, diff.Go, diff.CSharp)
			}
		case "probe_failure":
			fmt.Printf("GRAPH_CORPUS_PROBE_FAILURE label=%s files=%d differences=%d message=%s\n", item.Label, item.FileCount, item.DifferenceCount, item.Error)
			for _, diff := range item.Differences {
				fmt.Printf("DIFF label=%s path=%s go=%s csharp=%s\n", item.Label, diff.Path, diff.Go, diff.CSharp)
			}
		default:
			fmt.Printf("GRAPH_CORPUS_ERROR label=%s message=%s\n", item.Label, item.Error)
		}
	}

	encoded, err := json.MarshalIndent(result, "", "  ")
	if err != nil {
		return err
	}
	if err := os.WriteFile(filepath.Join(opts.reportDir, "summary.json"), append(encoded, '\n'), 0o644); err != nil {
		return err
	}
	fmt.Printf("GRAPH_CORPUS_RESULT pass=%t corpora=%d\n", result.Pass, len(result.Corpora))
	if !result.Pass {
		return fmt.Errorf("graph corpus differential found differences or probe failures")
	}
	return nil
}

func parseOptions(args []string) (options, error) {
	result := options{maxDiffs: 20, timeout: 180 * time.Second}
	for index := 0; index < len(args); index++ {
		switch args[index] {
		case "--go-probe":
			if index+1 >= len(args) {
				return result, fmt.Errorf("missing value for --go-probe")
			}
			index++
			result.goProbe = args[index]
		case "--csharp-probe":
			if index+1 >= len(args) {
				return result, fmt.Errorf("missing value for --csharp-probe")
			}
			index++
			result.csharpProbe = args[index]
		case "--csharp-probe-arg":
			if index+1 >= len(args) {
				return result, fmt.Errorf("missing value for --csharp-probe-arg")
			}
			index++
			result.csharpArgs = append(result.csharpArgs, args[index])
		case "--corpus":
			if index+1 >= len(args) {
				return result, fmt.Errorf("missing value for --corpus")
			}
			index++
			label, root, ok := strings.Cut(args[index], "=")
			if !ok || !validLabel(label) || root == "" {
				return result, fmt.Errorf("invalid --corpus value %q; expected label=root", args[index])
			}
			result.corpora = append(result.corpora, corpusArgument{Label: label, Root: root})
		case "--report-dir":
			if index+1 >= len(args) {
				return result, fmt.Errorf("missing value for --report-dir")
			}
			index++
			result.reportDir = args[index]
		case "--max-diffs":
			if index+1 >= len(args) {
				return result, fmt.Errorf("missing value for --max-diffs")
			}
			index++
			if _, err := fmt.Sscanf(args[index], "%d", &result.maxDiffs); err != nil || result.maxDiffs < 1 {
				return result, fmt.Errorf("invalid --max-diffs %q", args[index])
			}
		case "--timeout-seconds":
			if index+1 >= len(args) {
				return result, fmt.Errorf("missing value for --timeout-seconds")
			}
			index++
			var seconds int
			if _, err := fmt.Sscanf(args[index], "%d", &seconds); err != nil || seconds < 1 {
				return result, fmt.Errorf("invalid --timeout-seconds %q", args[index])
			}
			result.timeout = time.Duration(seconds) * time.Second
		default:
			return result, fmt.Errorf("unknown argument %q", args[index])
		}
	}
	if result.goProbe == "" || result.csharpProbe == "" {
		return result, fmt.Errorf("both --go-probe and --csharp-probe are required")
	}
	if len(result.corpora) == 0 {
		return result, fmt.Errorf("at least one --corpus label=root is required")
	}
	if result.reportDir == "" {
		result.reportDir = filepath.Join("artifacts", "reports")
	}
	return result, nil
}

func validLabel(label string) bool {
	if label == "" || label == "." || label == ".." {
		return false
	}
	for _, character := range label {
		if (character >= 'a' && character <= 'z') ||
			(character >= 'A' && character <= 'Z') ||
			(character >= '0' && character <= '9') ||
			character == '-' || character == '_' || character == '.' {
			continue
		}
		return false
	}
	return true
}

func compareCorpus(opts options, corpus corpusArgument) corpusSummary {
	result := corpusSummary{
		Label:          corpus.Label,
		GoSnapshot:     corpus.Label + ".go.json",
		CSharpSnapshot: corpus.Label + ".csharp.json",
		Differences:    []difference{},
	}
	probeArgs := []string{"--label", corpus.Label, "--root", corpus.Root, "--config", "tsconfig.json"}
	goOutput, goStderr, goExit := runProbe(opts.goProbe, nil, probeArgs, opts.timeout)
	csharpArgs := append(append([]string{}, opts.csharpArgs...), probeArgs...)
	csharpOutput, csharpStderr, csharpExit := runProbe(opts.csharpProbe, csharpArgs, nil, opts.timeout)
	result.GoExitCode = goExit
	result.CSharpExitCode = csharpExit
	if err := os.WriteFile(filepath.Join(opts.reportDir, result.GoSnapshot), goOutput, 0o644); err != nil {
		result.Status = "error"
		result.Error = "write Go snapshot: " + err.Error()
		return result
	}
	if err := os.WriteFile(filepath.Join(opts.reportDir, result.CSharpSnapshot), csharpOutput, 0o644); err != nil {
		result.Status = "error"
		result.Error = "write C# snapshot: " + err.Error()
		return result
	}
	if goExit != 0 {
		result.Status = "error"
		result.Error = fmt.Sprintf("Go probe exited %d: %s", goExit, sanitize(probeMessage(goStderr, goOutput), corpus.Root))
		return result
	}
	if csharpExit != 0 {
		result.Status = "error"
		result.Error = fmt.Sprintf("C# probe exited %d: %s", csharpExit, sanitize(probeMessage(csharpStderr, csharpOutput), corpus.Root))
		return result
	}
	goValue, err := parseOrdered(goOutput)
	if err != nil {
		result.Status = "error"
		result.Error = "parse Go snapshot: " + err.Error()
		return result
	}
	csharpValue, err := parseOrdered(csharpOutput)
	if err != nil {
		result.Status = "error"
		result.Error = "parse C# snapshot: " + err.Error()
		return result
	}
	result.FileCount = topLevelInt(goValue, "fileCount")
	differenceCount := 0
	var differences []difference
	compareValues("$", goValue, csharpValue, opts.maxDiffs, &differences, &differenceCount)
	for index := range differences {
		differences[index].Go = sanitize(differences[index].Go, corpus.Root)
		differences[index].CSharp = sanitize(differences[index].CSharp, corpus.Root)
	}
	result.DifferenceCount = differenceCount
	if differences != nil {
		result.Differences = differences
	}

	goOK := topLevelBool(goValue, "ok")
	csharpOK := topLevelBool(csharpValue, "ok")
	if !goOK || !csharpOK {
		result.Status = "probe_failure"
		if !csharpOK {
			result.Error = sanitize(topLevelString(csharpValue, "errorKind")+": "+topLevelString(csharpValue, "error"), corpus.Root)
		} else {
			result.Error = sanitize("Go probe failure: "+topLevelString(goValue, "errorKind")+": "+topLevelString(goValue, "error"), corpus.Root)
		}
	} else if differenceCount == 0 {
		result.Status = "match"
	} else {
		result.Status = "diff"
	}
	return result
}

func runProbe(executable string, leadingArgs []string, probeArgs []string, timeout time.Duration) ([]byte, string, int) {
	ctx, cancel := context.WithTimeout(context.Background(), timeout)
	defer cancel()
	args := append(append([]string{}, leadingArgs...), probeArgs...)
	command := exec.CommandContext(ctx, executable, args...)
	var stdout bytes.Buffer
	var stderr bytes.Buffer
	command.Stdout = &stdout
	command.Stderr = &stderr
	err := command.Run()
	exitCode := 0
	if err != nil {
		exitCode = 1
		if exitError, ok := err.(*exec.ExitError); ok {
			exitCode = exitError.ExitCode()
		} else if ctx.Err() != nil {
			stderr.WriteString("probe timed out: " + ctx.Err().Error())
		} else {
			stderr.WriteString(err.Error())
		}
	}
	return stdout.Bytes(), stderr.String(), exitCode
}

func probeMessage(stderr string, stdout []byte) string {
	if strings.TrimSpace(stderr) != "" {
		return strings.TrimSpace(stderr)
	}
	return strings.TrimSpace(string(stdout))
}

func sanitize(value string, root string) string {
	normalizedRoot := strings.TrimRight(strings.ReplaceAll(root, "\\", "/"), "/")
	for _, candidate := range []string{root, normalizedRoot, strings.ReplaceAll(root, "/", "\\")} {
		if candidate != "" {
			value = strings.ReplaceAll(value, candidate, "<ROOT>")
		}
	}
	return value
}

func parseOrdered(data []byte) (orderedValue, error) {
	decoder := json.NewDecoder(bytes.NewReader(data))
	decoder.UseNumber()
	value, err := readValue(decoder)
	if err != nil {
		return orderedValue{}, err
	}
	if token, err := decoder.Token(); err != io.EOF {
		if err != nil {
			return orderedValue{}, err
		}
		return orderedValue{}, fmt.Errorf("unexpected trailing token %v", token)
	}
	return value, nil
}

func readValue(decoder *json.Decoder) (orderedValue, error) {
	token, err := decoder.Token()
	if err != nil {
		return orderedValue{}, err
	}
	switch value := token.(type) {
	case nil:
		return orderedValue{Kind: nullKind}, nil
	case bool:
		return orderedValue{Kind: boolKind, Bool: value}, nil
	case string:
		return orderedValue{Kind: stringKind, String: value}, nil
	case json.Number:
		return orderedValue{Kind: numberKind, Number: value}, nil
	case json.Delim:
		switch value {
		case '[':
			var values []orderedValue
			for decoder.More() {
				item, err := readValue(decoder)
				if err != nil {
					return orderedValue{}, err
				}
				values = append(values, item)
			}
			if _, err := decoder.Token(); err != nil {
				return orderedValue{}, err
			}
			return orderedValue{Kind: arrayKind, Array: values}, nil
		case '{':
			var pairs []orderedPair
			for decoder.More() {
				keyToken, err := decoder.Token()
				if err != nil {
					return orderedValue{}, err
				}
				key, ok := keyToken.(string)
				if !ok {
					return orderedValue{}, fmt.Errorf("object key is not a string")
				}
				item, err := readValue(decoder)
				if err != nil {
					return orderedValue{}, err
				}
				pairs = append(pairs, orderedPair{Key: key, Value: item})
			}
			if _, err := decoder.Token(); err != nil {
				return orderedValue{}, err
			}
			return orderedValue{Kind: objectKind, Object: pairs}, nil
		default:
			return orderedValue{}, fmt.Errorf("unexpected delimiter %q", value)
		}
	default:
		return orderedValue{}, fmt.Errorf("unexpected token %v", token)
	}
}

func compareValues(path string, goValue, csharpValue orderedValue, maxDiffs int, differences *[]difference, count *int) {
	if *count >= maxDiffs {
		return
	}
	if goValue.Kind != csharpValue.Kind {
		addDifference(path, renderValue(goValue), renderValue(csharpValue), maxDiffs, differences, count)
		return
	}
	switch goValue.Kind {
	case nullKind:
		return
	case boolKind:
		if goValue.Bool != csharpValue.Bool {
			addDifference(path, renderValue(goValue), renderValue(csharpValue), maxDiffs, differences, count)
		}
	case numberKind:
		if goValue.Number.String() != csharpValue.Number.String() {
			addDifference(path, renderValue(goValue), renderValue(csharpValue), maxDiffs, differences, count)
		}
	case stringKind:
		if goValue.String != csharpValue.String {
			addDifference(path, renderValue(goValue), renderValue(csharpValue), maxDiffs, differences, count)
		}
	case arrayKind:
		if len(goValue.Array) != len(csharpValue.Array) {
			addDifference(path+".length", fmt.Sprint(len(goValue.Array)), fmt.Sprint(len(csharpValue.Array)), maxDiffs, differences, count)
		}
		limit := len(goValue.Array)
		if len(csharpValue.Array) < limit {
			limit = len(csharpValue.Array)
		}
		for index := 0; index < limit && *count < maxDiffs; index++ {
			compareValues(fmt.Sprintf("%s[%d]", path, index), goValue.Array[index], csharpValue.Array[index], maxDiffs, differences, count)
		}
	case objectKind:
		maxKeys := len(goValue.Object)
		if len(csharpValue.Object) > maxKeys {
			maxKeys = len(csharpValue.Object)
		}
		for index := 0; index < maxKeys && *count < maxDiffs; index++ {
			if index >= len(goValue.Object) {
				addDifference(fmt.Sprintf("%s.key[%d]", path, index), "<missing>", csharpValue.Object[index].Key, maxDiffs, differences, count)
				continue
			}
			if index >= len(csharpValue.Object) {
				addDifference(fmt.Sprintf("%s.key[%d]", path, index), goValue.Object[index].Key, "<missing>", maxDiffs, differences, count)
				continue
			}
			if goValue.Object[index].Key != csharpValue.Object[index].Key {
				addDifference(fmt.Sprintf("%s.key[%d]", path, index), goValue.Object[index].Key, csharpValue.Object[index].Key, maxDiffs, differences, count)
				continue
			}
			compareValues(path+"."+goValue.Object[index].Key, goValue.Object[index].Value, csharpValue.Object[index].Value, maxDiffs, differences, count)
		}
	}
}

func addDifference(path, goText, csharpText string, maxDiffs int, differences *[]difference, count *int) {
	if *count >= maxDiffs {
		return
	}
	*differences = append(*differences, difference{Path: path, Go: goText, CSharp: csharpText})
	*count++
}

func renderValue(value orderedValue) string {
	switch value.Kind {
	case nullKind:
		return "null"
	case boolKind:
		if value.Bool {
			return "true"
		}
		return "false"
	case numberKind:
		return value.Number.String()
	case stringKind:
		encoded, _ := json.Marshal(value.String)
		return string(encoded)
	case arrayKind:
		return fmt.Sprintf("<array length=%d>", len(value.Array))
	case objectKind:
		return fmt.Sprintf("<object keys=%d>", len(value.Object))
	default:
		return "<unknown>"
	}
}

func topLevelValue(value orderedValue, key string) (orderedValue, bool) {
	if value.Kind != objectKind {
		return orderedValue{}, false
	}
	for _, pair := range value.Object {
		if pair.Key == key {
			return pair.Value, true
		}
	}
	return orderedValue{}, false
}

func topLevelInt(value orderedValue, key string) int {
	item, ok := topLevelValue(value, key)
	if !ok || item.Kind != numberKind {
		return 0
	}
	result := 0
	_, _ = fmt.Sscanf(item.Number.String(), "%d", &result)
	return result
}

func topLevelBool(value orderedValue, key string) bool {
	item, ok := topLevelValue(value, key)
	return ok && item.Kind == boolKind && item.Bool
}

func topLevelString(value orderedValue, key string) string {
	item, ok := topLevelValue(value, key)
	if ok && item.Kind == stringKind {
		return item.String
	}
	return ""
}
