// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Ordered project-corpus differential coordinator and field-level reporter.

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
	Path   string `json:"path"`
	Go     string `json:"go"`
	CSharp string `json:"csharp"`
}

type corpusSummary struct {
	Label           string       `json:"label"`
	Status          string       `json:"status"`
	FileCount       int          `json:"fileCount"`
	DifferenceCount int          `json:"differenceCount"`
	GoSnapshot      string       `json:"goSnapshot"`
	CSharpSnapshot  string       `json:"csharpSnapshot"`
	GoExitCode      int          `json:"goExitCode"`
	CSharpExitCode  int          `json:"csharpExitCode"`
	Differences     []difference `json:"differences"`
	Error           string       `json:"error,omitempty"`
}

type summary struct {
	SchemaVersion int             `json:"schemaVersion"`
	Pass          bool            `json:"pass"`
	Corpora       []corpusSummary `json:"corpora"`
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
	Label           string
	Root            string
	Config          string
	ExistingOptions bool
	CommandLine     []string
	RawNullOptions  []string
}

type caseManifest struct {
	SchemaVersion int            `json:"schemaVersion"`
	Cases         []manifestCase `json:"cases"`
}

type manifestCase struct {
	Label           string   `json:"label"`
	Root            string   `json:"root"`
	Config          string   `json:"config"`
	ExistingOptions bool     `json:"existingOptions"`
	CommandLine     []string `json:"commandLine"`
	RawNullOptions  []string `json:"rawNullOptions"`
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
		fmt.Fprintln(os.Stderr, "diff-project:", err)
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
			fmt.Printf("PROJECT_CORPUS_OK label=%s files=%d differences=0\n", item.Label, item.FileCount)
		case "diff":
			fmt.Printf("PROJECT_CORPUS_DIFF label=%s files=%d differences=%d\n", item.Label, item.FileCount, item.DifferenceCount)
			for _, diff := range item.Differences {
				fmt.Printf("DIFF label=%s path=%s go=%s csharp=%s\n", item.Label, diff.Path, diff.Go, diff.CSharp)
			}
		default:
			fmt.Printf("PROJECT_CORPUS_ERROR label=%s message=%s\n", item.Label, item.Error)
		}
	}

	encoded, err := json.MarshalIndent(result, "", "  ")
	if err != nil {
		return err
	}
	if err := os.WriteFile(filepath.Join(opts.reportDir, "summary.json"), append(encoded, '\n'), 0o644); err != nil {
		return err
	}
	fmt.Printf("PROJECT_CORPUS_RESULT pass=%t corpora=%d\n", result.Pass, len(result.Corpora))
	if !result.Pass {
		return fmt.Errorf("project corpus differential found differences or probe errors")
	}
	return nil
}

func parseOptions(args []string) (options, error) {
	result := options{maxDiffs: 20, timeout: 120 * time.Second}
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
			result.corpora = append(result.corpora, corpusArgument{
				Label:  label,
				Root:   root,
				Config: "tsconfig.json",
			})
		case "--case-manifest":
			if index+1 >= len(args) {
				return result, fmt.Errorf("missing value for --case-manifest")
			}
			index++
			manifestCorpora, err := loadCaseManifest(args[index])
			if err != nil {
				return result, err
			}
			result.corpora = append(result.corpora, manifestCorpora...)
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
	seenLabels := make(map[string]struct{}, len(result.corpora))
	for _, corpus := range result.corpora {
		if _, exists := seenLabels[corpus.Label]; exists {
			return result, fmt.Errorf("duplicate corpus label %q", corpus.Label)
		}
		seenLabels[corpus.Label] = struct{}{}
	}
	if result.reportDir == "" {
		result.reportDir = filepath.Join("artifacts", "reports")
	}
	return result, nil
}

func loadCaseManifest(path string) ([]corpusArgument, error) {
	data, err := os.ReadFile(path)
	if err != nil {
		return nil, fmt.Errorf("read case manifest: %w", err)
	}
	var manifest caseManifest
	if err := json.Unmarshal(data, &manifest); err != nil {
		return nil, fmt.Errorf("decode case manifest: %w", err)
	}
	if manifest.SchemaVersion != 1 {
		return nil, fmt.Errorf("unsupported case manifest schemaVersion %d", manifest.SchemaVersion)
	}
	manifestDir := filepath.Dir(path)
	result := make([]corpusArgument, 0, len(manifest.Cases))
	for _, item := range manifest.Cases {
		if !validLabel(item.Label) || item.Root == "" {
			return nil, fmt.Errorf("invalid manifest case label=%q root=%q", item.Label, item.Root)
		}
		root := item.Root
		if !filepath.IsAbs(root) {
			root = filepath.Join(manifestDir, root)
		}
		root, err = filepath.Abs(root)
		if err != nil {
			return nil, err
		}
		config := item.Config
		if config == "" {
			config = "tsconfig.json"
		}
		result = append(result, corpusArgument{
			Label:           item.Label,
			Root:            root,
			Config:          config,
			ExistingOptions: item.ExistingOptions,
			CommandLine:     item.CommandLine,
			RawNullOptions:  item.RawNullOptions,
		})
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
	config := corpus.Config
	if config == "" {
		config = "tsconfig.json"
	}
	probeArgs := []string{"--root", corpus.Root, "--config", config}
	if corpus.ExistingOptions || len(corpus.CommandLine) != 0 || len(corpus.RawNullOptions) != 0 {
		probeArgs = append(probeArgs, "--existing-options")
		for _, argument := range corpus.CommandLine {
			probeArgs = append(probeArgs, "--command-line", argument)
		}
		for _, option := range corpus.RawNullOptions {
			probeArgs = append(probeArgs, "--raw-null-option", option)
		}
	}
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
		result.Error = fmt.Sprintf("Go probe exited %d: %s", goExit, sanitize(csharpOrGoMessage(goStderr, goOutput), corpus.Root))
		return result
	}
	if csharpExit != 0 {
		result.Status = "error"
		result.Error = fmt.Sprintf("C# probe exited %d: %s", csharpExit, sanitize(csharpOrGoMessage(csharpStderr, csharpOutput), corpus.Root))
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
	result.DifferenceCount = differenceCount
	if differences != nil {
		result.Differences = differences
	}
	if differenceCount == 0 {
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

func csharpOrGoMessage(stderr string, stdout []byte) string {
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
			closing, err := decoder.Token()
			if err != nil || closing != json.Delim(']') {
				return orderedValue{}, fmt.Errorf("expected array close: %v", err)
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
					return orderedValue{}, fmt.Errorf("expected object key, got %v", keyToken)
				}
				item, err := readValue(decoder)
				if err != nil {
					return orderedValue{}, err
				}
				pairs = append(pairs, orderedPair{Key: key, Value: item})
			}
			closing, err := decoder.Token()
			if err != nil || closing != json.Delim('}') {
				return orderedValue{}, fmt.Errorf("expected object close: %v", err)
			}
			return orderedValue{Kind: objectKind, Object: pairs}, nil
		default:
			return orderedValue{}, fmt.Errorf("unexpected delimiter %q", value)
		}
	default:
		return orderedValue{}, fmt.Errorf("unexpected token %v", token)
	}
}

func compareValues(path string, expected orderedValue, actual orderedValue, maxDiffs int, differences *[]difference, count *int) {
	if expected.Kind != actual.Kind {
		addDifference(path, expected, actual, maxDiffs, differences, count)
		return
	}
	switch expected.Kind {
	case nullKind:
		return
	case boolKind:
		if expected.Bool != actual.Bool {
			addDifference(path, expected, actual, maxDiffs, differences, count)
		}
	case numberKind:
		if expected.Number.String() != actual.Number.String() {
			addDifference(path, expected, actual, maxDiffs, differences, count)
		}
	case stringKind:
		if expected.String != actual.String {
			addDifference(path, expected, actual, maxDiffs, differences, count)
		}
	case arrayKind:
		if len(expected.Array) != len(actual.Array) {
			addScalarDifference(path+"@length", fmt.Sprintf("%d", len(expected.Array)), fmt.Sprintf("%d", len(actual.Array)), maxDiffs, differences, count)
		}
		common := len(expected.Array)
		if len(actual.Array) < common {
			common = len(actual.Array)
		}
		for index := 0; index < common; index++ {
			compareValues(fmt.Sprintf("%s[%d]", path, index), expected.Array[index], actual.Array[index], maxDiffs, differences, count)
		}
	case objectKind:
		if len(expected.Object) != len(actual.Object) {
			addScalarDifference(path+"@propertyCount", fmt.Sprintf("%d", len(expected.Object)), fmt.Sprintf("%d", len(actual.Object)), maxDiffs, differences, count)
		}
		common := len(expected.Object)
		if len(actual.Object) < common {
			common = len(actual.Object)
		}
		for index := 0; index < common; index++ {
			if expected.Object[index].Key != actual.Object[index].Key {
				addScalarDifference(
					fmt.Sprintf("%s@key[%d]", path, index),
					strconvQuote(expected.Object[index].Key),
					strconvQuote(actual.Object[index].Key),
					maxDiffs,
					differences,
					count)
				continue
			}
			compareValues(
				appendKey(path, expected.Object[index].Key),
				expected.Object[index].Value,
				actual.Object[index].Value,
				maxDiffs,
				differences,
				count)
		}
	}
}

func addDifference(path string, expected orderedValue, actual orderedValue, maxDiffs int, differences *[]difference, count *int) {
	*count++
	if len(*differences) < maxDiffs {
		*differences = append(*differences, difference{
			Path:   path,
			Go:     truncate(renderValue(expected), 320),
			CSharp: truncate(renderValue(actual), 320),
		})
	}
}

func addScalarDifference(path string, expected string, actual string, maxDiffs int, differences *[]difference, count *int) {
	*count++
	if len(*differences) < maxDiffs {
		*differences = append(*differences, difference{
			Path:   path,
			Go:     truncate(expected, 320),
			CSharp: truncate(actual, 320),
		})
	}
}

func appendKey(path string, key string) string {
	simple := key != ""
	for _, character := range key {
		if (character >= 'a' && character <= 'z') ||
			(character >= 'A' && character <= 'Z') ||
			(character >= '0' && character <= '9') ||
			character == '_' || character == '-' {
			continue
		}
		simple = false
		break
	}
	if simple {
		return path + "." + key
	}
	return path + "[" + strconvQuote(key) + "]"
}

func strconvQuote(value string) string {
	encoded, _ := json.Marshal(value)
	return string(encoded)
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
		return strconvQuote(value.String)
	case arrayKind:
		var builder strings.Builder
		builder.WriteByte('[')
		for index, item := range value.Array {
			if index != 0 {
				builder.WriteByte(',')
			}
			builder.WriteString(renderValue(item))
		}
		builder.WriteByte(']')
		return builder.String()
	case objectKind:
		var builder strings.Builder
		builder.WriteByte('{')
		for index, pair := range value.Object {
			if index != 0 {
				builder.WriteByte(',')
			}
			builder.WriteString(strconvQuote(pair.Key))
			builder.WriteByte(':')
			builder.WriteString(renderValue(pair.Value))
		}
		builder.WriteByte('}')
		return builder.String()
	default:
		return "<unknown>"
	}
}

func truncate(value string, limit int) string {
	if len(value) <= limit {
		return value
	}
	return value[:limit] + "..."
}

func topLevelInt(value orderedValue, key string) int {
	if value.Kind != objectKind {
		return 0
	}
	for _, pair := range value.Object {
		if pair.Key == key && pair.Value.Kind == numberKind {
			var result int
			if _, err := fmt.Sscanf(pair.Value.Number.String(), "%d", &result); err == nil {
				return result
			}
		}
	}
	return 0
}
