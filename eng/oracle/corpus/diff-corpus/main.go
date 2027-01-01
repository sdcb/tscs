// Apache-2.0 modifications: original streaming differential coordinator for
// the Go and TypeScriptCS scanner corpus probes.
package main

import (
	"bufio"
	"encoding/base64"
	"encoding/json"
	"errors"
	"flag"
	"fmt"
	"io"
	iofs "io/fs"
	"os"
	"os/exec"
	"path/filepath"
	"slices"
	"strconv"
	"strings"
	"sync"
	"time"
)

var errStopWalk = errors.New("stop walk")

type multiFlag []string

func (m *multiFlag) String() string {
	return strings.Join(*m, ",")
}

func (m *multiFlag) Set(value string) error {
	*m = append(*m, value)
	return nil
}

type rootInfo struct {
	Path  string
	Label string
}

type limitedBuffer struct {
	mu        sync.Mutex
	data      []byte
	limit     int
	truncated bool
}

func newLimitedBuffer(limit int) *limitedBuffer {
	return &limitedBuffer{limit: limit}
}

func (b *limitedBuffer) Write(p []byte) (int, error) {
	b.mu.Lock()
	defer b.mu.Unlock()
	remaining := b.limit - len(b.data)
	if remaining > 0 {
		if len(p) <= remaining {
			b.data = append(b.data, p...)
		} else {
			b.data = append(b.data, p[:remaining]...)
			b.truncated = true
		}
	} else if len(p) > 0 {
		b.truncated = true
	}
	return len(p), nil
}

func (b *limitedBuffer) String() string {
	b.mu.Lock()
	defer b.mu.Unlock()
	text := strings.TrimSpace(string(b.data))
	if b.truncated {
		text += "..."
	}
	return text
}

type lineMessage struct {
	line string
	err  error
}

type probe struct {
	name     string
	cmd      *exec.Cmd
	stdin    io.WriteCloser
	lines    chan lineMessage
	closed   chan struct{}
	stderr   *limitedBuffer
	stopOnce sync.Once
}

func startProbe(name, executable string, args []string) (*probe, error) {
	cmd := exec.Command(executable, args...)
	stdin, err := cmd.StdinPipe()
	if err != nil {
		return nil, err
	}
	stdout, err := cmd.StdoutPipe()
	if err != nil {
		return nil, err
	}
	p := &probe{
		name:   name,
		cmd:    cmd,
		stdin:  stdin,
		lines:  make(chan lineMessage, 1),
		closed: make(chan struct{}),
		stderr: newLimitedBuffer(8 * 1024),
	}
	cmd.Stderr = p.stderr
	if err := cmd.Start(); err != nil {
		return nil, fmt.Errorf("start %s probe: %w", name, err)
	}
	go func() {
		reader := bufio.NewReaderSize(stdout, 256*1024)
		defer close(p.lines)
		for {
			line, readErr := reader.ReadString('\n')
			if len(line) > 0 {
				line = strings.TrimSuffix(strings.TrimSuffix(line, "\n"), "\r")
				select {
				case p.lines <- lineMessage{line: line}:
				case <-p.closed:
					return
				}
			}
			if readErr != nil {
				if readErr != io.EOF {
					select {
					case p.lines <- lineMessage{err: readErr}:
					case <-p.closed:
					}
				}
				return
			}
		}
	}()
	return p, nil
}

func (p *probe) stop() {
	p.stopOnce.Do(func() {
		close(p.closed)
		if p.stdin != nil {
			_ = p.stdin.Close()
		}
		waitDone := make(chan struct{})
		go func() {
			_ = p.cmd.Wait()
			close(waitDone)
		}()
		select {
		case <-waitDone:
		case <-time.After(2 * time.Second):
			if p.cmd.Process != nil {
				_ = p.cmd.Process.Kill()
			}
			<-waitDone
		}
	})
}

func (p *probe) stderrSuffix() string {
	text := p.stderr.String()
	if text == "" {
		return ""
	}
	return ": " + text
}

func (p *probe) send(id int64, path string) error {
	encoded := base64.StdEncoding.EncodeToString([]byte(path))
	_, err := fmt.Fprintf(p.stdin, "%d\t%s\n", id, encoded)
	if err != nil {
		return fmt.Errorf("write %s probe request: %w%s", p.name, err, p.stderrSuffix())
	}
	return nil
}

func (p *probe) readLine(timeout time.Duration) (string, error) {
	timer := time.NewTimer(timeout)
	defer timer.Stop()
	select {
	case message, ok := <-p.lines:
		if !ok {
			return "", fmt.Errorf("%s probe closed stdout%s", p.name, p.stderrSuffix())
		}
		if message.err != nil {
			return "", fmt.Errorf("read %s probe output: %w%s", p.name, message.err, p.stderrSuffix())
		}
		return message.line, nil
	case <-timer.C:
		return "", fmt.Errorf("%s probe timed out after %s%s", p.name, timeout, p.stderrSuffix())
	}
}

type tokenRecord struct {
	index       int
	fullStart   int
	start       int
	end         int
	kind        int
	flags       int
	textHex     string
	valueHex    string
	diagnostics string
}

type responseKind int

const (
	responseUnknown responseKind = iota
	responseToken
	responseError
	responseEnd
)

type response struct {
	kind       responseKind
	token      tokenRecord
	tokenCount int64
	diagCount  int64
	errMessage string
}

func parseResponse(line string, expectedID int64, probeName string) (response, error) {
	parts := strings.Split(line, "\t")
	if len(parts) == 0 {
		return response{}, fmt.Errorf("%s probe returned an empty line", probeName)
	}
	if len(parts) < 2 {
		return response{}, fmt.Errorf("%s probe returned malformed line", probeName)
	}
	id, err := strconv.ParseInt(parts[1], 10, 64)
	if err != nil || id != expectedID {
		return response{}, fmt.Errorf("%s probe response id mismatch: got %q, want %d", probeName, parts[1], expectedID)
	}

	switch parts[0] {
	case "TOKEN":
		if len(parts) != 11 {
			return response{}, fmt.Errorf("%s probe TOKEN field count %d, want 11", probeName, len(parts))
		}
		values := make([]int, 6)
		for i := range values {
			values[i], err = strconv.Atoi(parts[i+2])
			if err != nil {
				return response{}, fmt.Errorf("%s probe invalid TOKEN integer %q", probeName, parts[i+2])
			}
		}
		return response{
			kind: responseToken,
			token: tokenRecord{
				index:       values[0],
				fullStart:   values[1],
				start:       values[2],
				end:         values[3],
				kind:        values[4],
				flags:       values[5],
				textHex:     parts[8],
				valueHex:    parts[9],
				diagnostics: parts[10],
			},
		}, nil
	case "END":
		if len(parts) != 4 {
			return response{}, fmt.Errorf("%s probe END field count %d, want 4", probeName, len(parts))
		}
		tokenCount, err := strconv.ParseInt(parts[2], 10, 64)
		if err != nil {
			return response{}, fmt.Errorf("%s probe invalid END token count %q", probeName, parts[2])
		}
		diagCount, err := strconv.ParseInt(parts[3], 10, 64)
		if err != nil {
			return response{}, fmt.Errorf("%s probe invalid END diagnostic count %q", probeName, parts[3])
		}
		return response{kind: responseEnd, tokenCount: tokenCount, diagCount: diagCount}, nil
	case "ERROR":
		if len(parts) != 3 {
			return response{}, fmt.Errorf("%s probe ERROR field count %d, want 3", probeName, len(parts))
		}
		decoded, err := base64.StdEncoding.DecodeString(parts[2])
		if err != nil {
			return response{}, fmt.Errorf("%s probe invalid ERROR base64: %w", probeName, err)
		}
		return response{kind: responseError, errMessage: string(decoded)}, nil
	default:
		return response{}, fmt.Errorf("%s probe returned unknown record %q", probeName, parts[0])
	}
}

type fieldDiff struct {
	Path string
	Go   string
	CS   string
}

type fileOutcome struct {
	failed            bool
	fileErrors        []string
	details           []fieldDiff
	detailsSuppressed bool
	tokenCount        int64
	diagCount         int64
}

type diffConfig struct {
	timeout       time.Duration
	maxFieldDiffs int
	fieldCounts   map[string]int64
}

func (c *diffConfig) addMismatch(outcome *fileOutcome, field, path, want, got string) {
	outcome.failed = true
	c.fieldCounts[field]++
	if c.maxFieldDiffs < 0 || len(outcome.details) < c.maxFieldDiffs {
		outcome.details = append(outcome.details, fieldDiff{Path: path, Go: shortValue(want), CS: shortValue(got)})
	} else {
		outcome.detailsSuppressed = true
	}
}

func shortValue(value string) string {
	const limit = 120
	if len(value) <= limit {
		return value
	}
	return fmt.Sprintf("%s...(len=%d)", value[:limit], len(value))
}

func compareFile(goProbe, csProbe *probe, id int64, path string, cfg *diffConfig) (fileOutcome, error) {
	var outcome fileOutcome
	if err := goProbe.send(id, path); err != nil {
		return outcome, err
	}
	if err := csProbe.send(id, path); err != nil {
		return outcome, err
	}

	goEnded := false
	csEnded := false
	var goEnd, csEnd response
	for !goEnded || !csEnded {
		var goToken *tokenRecord
		var csToken *tokenRecord

		if !goEnded {
			line, err := goProbe.readLine(cfg.timeout)
			if err != nil {
				return outcome, err
			}
			response, err := parseResponse(line, id, "go")
			if err != nil {
				return outcome, err
			}
			switch response.kind {
			case responseToken:
				token := response.token
				goToken = &token
			case responseError:
				outcome.failed = true
				outcome.fileErrors = append(outcome.fileErrors, "go: "+response.errMessage)
			case responseEnd:
				goEnded = true
				goEnd = response
			default:
				return outcome, fmt.Errorf("go probe returned an unexpected response")
			}
		}

		if !csEnded {
			line, err := csProbe.readLine(cfg.timeout)
			if err != nil {
				return outcome, err
			}
			response, err := parseResponse(line, id, "csharp")
			if err != nil {
				return outcome, err
			}
			switch response.kind {
			case responseToken:
				token := response.token
				csToken = &token
			case responseError:
				outcome.failed = true
				outcome.fileErrors = append(outcome.fileErrors, "csharp: "+response.errMessage)
			case responseEnd:
				csEnded = true
				csEnd = response
			default:
				return outcome, fmt.Errorf("csharp probe returned an unexpected response")
			}
		}

		if goToken != nil && csToken != nil {
			compareToken(cfg, &outcome, *goToken, *csToken)
		}
	}

	if goEnd.tokenCount != csEnd.tokenCount {
		cfg.addMismatch(&outcome, "tokenCount", "/tokenCount", strconv.FormatInt(goEnd.tokenCount, 10), strconv.FormatInt(csEnd.tokenCount, 10))
	}
	if goEnd.diagCount != csEnd.diagCount {
		cfg.addMismatch(&outcome, "diagnosticCount", "/diagnosticCount", strconv.FormatInt(goEnd.diagCount, 10), strconv.FormatInt(csEnd.diagCount, 10))
	}
	outcome.tokenCount = goEnd.tokenCount
	outcome.diagCount = goEnd.diagCount
	return outcome, nil
}

func compareToken(cfg *diffConfig, outcome *fileOutcome, want, got tokenRecord) {
	prefix := fmt.Sprintf("/tokens/%d", want.index)
	compareInt := func(field, path string, wantValue, gotValue int) {
		if wantValue != gotValue {
			cfg.addMismatch(outcome, field, path, strconv.Itoa(wantValue), strconv.Itoa(gotValue))
		}
	}
	compareInt("index", "/tokens/index", want.index, got.index)
	compareInt("fullStart", prefix+"/fullStart", want.fullStart, got.fullStart)
	compareInt("start", prefix+"/start", want.start, got.start)
	compareInt("end", prefix+"/end", want.end, got.end)
	compareInt("kind", prefix+"/kind", want.kind, got.kind)
	compareInt("flags", prefix+"/flags", want.flags, got.flags)
	if want.textHex != got.textHex {
		cfg.addMismatch(outcome, "text", prefix+"/text", want.textHex, got.textHex)
	}
	if want.valueHex != got.valueHex {
		cfg.addMismatch(outcome, "value", prefix+"/value", want.valueHex, got.valueHex)
	}
	if want.diagnostics != got.diagnostics {
		cfg.addMismatch(outcome, "diagnostics", prefix+"/diagnostics", want.diagnostics, got.diagnostics)
	}
}

type groupStats struct {
	Root        rootInfo
	Files       int64
	Passed      int64
	Failed      int64
	Tokens      int64
	Diagnostics int64
}

type jsonRootSummary struct {
	Label       string `json:"label"`
	Files       int64  `json:"files"`
	Passed      int64  `json:"passed"`
	Failed      int64  `json:"failed"`
	Tokens      int64  `json:"tokens"`
	Diagnostics int64  `json:"diagnostics"`
}

type jsonSummary struct {
	SchemaVersion  int               `json:"schemaVersion"`
	RescanMode     string            `json:"rescanMode"`
	Roots          []jsonRootSummary `json:"roots"`
	Files          int64             `json:"files"`
	Passed         int64             `json:"passed"`
	Failed         int64             `json:"failed"`
	Tokens         int64             `json:"tokens"`
	Diagnostics    int64             `json:"diagnostics"`
	DetailsPrinted int               `json:"detailsPrinted"`
	Stopped        bool              `json:"stopped"`
	MismatchFields map[string]int64  `json:"mismatchFields"`
	ElapsedMillis  int64             `json:"elapsedMilliseconds"`
}

func writeJSONSummary(path string, summary jsonSummary) error {
	data, err := json.MarshalIndent(summary, "", "  ")
	if err != nil {
		return err
	}
	data = append(data, '\n')
	directory := filepath.Dir(path)
	if err := os.MkdirAll(directory, 0o755); err != nil {
		return err
	}
	return os.WriteFile(path, data, 0o644)
}

func canonicalRescanMode(value string) (string, error) {
	normalized := strings.ToLower(strings.TrimSpace(value))
	if normalized == "none" {
		return "none", nil
	}
	selected := make(map[string]bool)
	for _, part := range strings.Split(normalized, ",") {
		part = strings.TrimSpace(part)
		switch part {
		case "slash", "template", "greater":
			selected[part] = true
		case "all":
			selected["slash"] = true
			selected["template"] = true
			selected["greater"] = true
		default:
			return "", fmt.Errorf("invalid rescan mode %q", value)
		}
	}
	ordered := []string{"slash", "template", "greater"}
	result := make([]string, 0, len(ordered))
	for _, name := range ordered {
		if selected[name] {
			result = append(result, name)
		}
	}
	if len(result) == 0 {
		return "", fmt.Errorf("rescan mode %q selects no paths", value)
	}
	return strings.Join(result, ","), nil
}

func splitPathParts(path string) []string {
	volume := filepath.VolumeName(path)
	rest := strings.TrimPrefix(path, volume)
	parts := strings.FieldsFunc(rest, func(r rune) bool { return r == '/' || r == '\\' })
	if volume != "" {
		parts = append([]string{strings.TrimRight(volume, ":")}, parts...)
	}
	if len(parts) == 0 {
		return []string{"root"}
	}
	return parts
}

func buildRoots(args []string) ([]rootInfo, error) {
	paths := make([]string, len(args))
	parts := make([][]string, len(args))
	maxParts := 0
	for i, arg := range args {
		absolute, err := filepath.Abs(arg)
		if err != nil {
			return nil, fmt.Errorf("resolve root %q: %w", arg, err)
		}
		info, err := os.Stat(absolute)
		if err != nil {
			return nil, fmt.Errorf("stat root %q: %w", absolute, err)
		}
		if !info.IsDir() {
			return nil, fmt.Errorf("corpus root is not a directory: %s", absolute)
		}
		paths[i] = filepath.Clean(absolute)
		parts[i] = splitPathParts(paths[i])
		if len(parts[i]) > maxParts {
			maxParts = len(parts[i])
		}
	}

	labels := make([]string, len(paths))
	assigned := make([]bool, len(paths))
	for depth := 1; depth <= maxParts; depth++ {
		candidates := make(map[string][]int)
		for i := range paths {
			if assigned[i] {
				continue
			}
			start := len(parts[i]) - depth
			if start < 0 {
				start = 0
			}
			candidate := strings.Join(parts[i][start:], "/")
			candidates[candidate] = append(candidates[candidate], i)
		}
		for candidate, indexes := range candidates {
			if len(indexes) == 1 {
				labels[indexes[0]] = candidate
				assigned[indexes[0]] = true
			}
		}
	}
	seen := make(map[string]int)
	for i := range paths {
		if labels[i] == "" {
			labels[i] = filepath.ToSlash(paths[i])
		}
		seen[labels[i]]++
		if seen[labels[i]] > 1 {
			labels[i] = fmt.Sprintf("%s#%d", labels[i], seen[labels[i]])
		}
	}

	roots := make([]rootInfo, len(paths))
	for i := range paths {
		roots[i] = rootInfo{Path: paths[i], Label: labels[i]}
	}
	return roots, nil
}

func parseExtensions(value string) (map[string]bool, error) {
	result := make(map[string]bool)
	for _, part := range strings.Split(value, ",") {
		extension := strings.ToLower(strings.TrimSpace(part))
		if extension == "" {
			continue
		}
		if !strings.HasPrefix(extension, ".") {
			extension = "." + extension
		}
		result[extension] = true
	}
	if len(result) == 0 {
		return nil, errors.New("at least one source extension is required")
	}
	return result, nil
}

func run() int {
	var rootArgs multiFlag
	var extraExcludeDirs multiFlag
	var goProbeArgs multiFlag
	var csProbeArgs multiFlag
	fs := flag.NewFlagSet("diff-corpus", flag.ContinueOnError)
	fs.SetOutput(os.Stderr)
	fs.Var(&rootArgs, "root", "corpus root directory to walk (repeatable)")
	goProbePath := fs.String("go-probe", "", "persistent Go scanner probe executable")
	csProbePath := fs.String("csharp-probe", "", "persistent C# scanner probe executable")
	fs.Var(&goProbeArgs, "go-probe-arg", "argument passed to the Go probe (repeatable)")
	fs.Var(&csProbeArgs, "csharp-probe-arg", "argument passed to the C# probe (repeatable)")
	extensionsFlag := fs.String("extensions", "ts,tsx,mts,cts", "comma-separated source extensions")
	fs.Var(&extraExcludeDirs, "exclude-dir", "additional excluded directory name (repeatable; node_modules is always excluded)")
	maxFiles := fs.Int64("max-files", 0, "maximum files to process; 0 means unlimited")
	maxFailures := fs.Int("max-failures", 20, "maximum failing files to print; 0 suppresses details")
	maxFieldDiffs := fs.Int("max-field-diffs", 10, "maximum field differences printed per file; 0 suppresses details")
	progressEvery := fs.Int64("progress-every", 100, "progress interval in files; 0 disables progress")
	rescanFlag := fs.String("rescan", "none", "selected automatic rescan paths: none, slash, template, greater, all, or a comma-separated combination")
	jsonSummaryPath := fs.String("json-summary", "", "optional path for a small JSON summary")
	timeout := fs.Duration("timeout", 30*time.Second, "timeout waiting for one probe response line")
	verbose := fs.Bool("verbose", false, "print one PASS line per file")
	failFast := fs.Bool("fail-fast", false, "stop after the first failing file")
	if err := fs.Parse(os.Args[1:]); err != nil {
		return 2
	}
	rootArgs = append(rootArgs, fs.Args()...)
	if len(rootArgs) == 0 {
		fmt.Fprintln(os.Stderr, "diff-corpus: at least one --root or positional corpus root is required")
		return 2
	}
	if *goProbePath == "" || *csProbePath == "" {
		fmt.Fprintln(os.Stderr, "diff-corpus: --go-probe and --csharp-probe are required")
		return 2
	}
	if *timeout <= 0 {
		fmt.Fprintln(os.Stderr, "diff-corpus: --timeout must be positive")
		return 2
	}

	roots, err := buildRoots(rootArgs)
	if err != nil {
		fmt.Fprintln(os.Stderr, "diff-corpus:", err)
		return 2
	}
	extensionSet, err := parseExtensions(*extensionsFlag)
	if err != nil {
		fmt.Fprintln(os.Stderr, "diff-corpus:", err)
		return 2
	}
	rescanMode, err := canonicalRescanMode(*rescanFlag)
	if err != nil {
		fmt.Fprintln(os.Stderr, "diff-corpus:", err)
		return 2
	}
	excludeDirs := map[string]bool{"node_modules": true}
	for _, name := range extraExcludeDirs {
		name = strings.ToLower(strings.TrimSpace(name))
		if name != "" {
			excludeDirs[name] = true
		}
	}

	goArguments := append([]string(nil), []string(goProbeArgs)...)
	goArguments = append(goArguments, "--rescan", rescanMode)
	csArguments := append([]string(nil), []string(csProbeArgs)...)
	csArguments = append(csArguments, "--rescan", rescanMode)

	goProbe, err := startProbe("go", *goProbePath, goArguments)
	if err != nil {
		fmt.Fprintln(os.Stderr, "diff-corpus:", err)
		return 2
	}
	defer goProbe.stop()
	csProbe, err := startProbe("csharp", *csProbePath, csArguments)
	if err != nil {
		fmt.Fprintln(os.Stderr, "diff-corpus:", err)
		return 2
	}
	defer csProbe.stop()

	groups := make([]groupStats, len(roots))
	for i := range roots {
		groups[i].Root = roots[i]
	}
	cfg := &diffConfig{
		timeout:       *timeout,
		maxFieldDiffs: *maxFieldDiffs,
		fieldCounts:   make(map[string]int64),
	}
	started := time.Now()
	var nextID int64 = 1
	var totalFiles int64
	var totalPassed int64
	var totalFailed int64
	var totalTokens int64
	var totalDiagnostics int64
	var failuresPrinted int
	stopped := false

	for rootIndex := range roots {
		root := roots[rootIndex]
		group := &groups[rootIndex]
		walkErr := filepath.WalkDir(root.Path, func(path string, entry iofs.DirEntry, walkErr error) error {
			if walkErr != nil {
				return walkErr
			}
			if entry.IsDir() {
				if path != root.Path && excludeDirs[strings.ToLower(entry.Name())] {
					return filepath.SkipDir
				}
				return nil
			}
			if !extensionSet[strings.ToLower(filepath.Ext(path))] {
				return nil
			}
			if *maxFiles > 0 && totalFiles >= *maxFiles {
				stopped = true
				return errStopWalk
			}

			id := nextID
			nextID++
			outcome, err := compareFile(goProbe, csProbe, id, path, cfg)
			if err != nil {
				return fmt.Errorf("%s: %w", path, err)
			}
			totalFiles++
			group.Files++
			group.Tokens += outcome.tokenCount
			group.Diagnostics += outcome.diagCount
			totalTokens += outcome.tokenCount
			totalDiagnostics += outcome.diagCount
			relative, relErr := filepath.Rel(root.Path, path)
			if relErr != nil {
				relative = path
			}
			relative = filepath.ToSlash(relative)

			if outcome.failed {
				totalFailed++
				group.Failed++
				if failuresPrinted < *maxFailures {
					fmt.Printf("FAIL [%s] %s tokens=%d diagnostics=%d\n", root.Label, relative, outcome.tokenCount, outcome.diagCount)
					for _, fileErr := range outcome.fileErrors {
						fmt.Printf("  error: %s\n", fileErr)
					}
					for _, diff := range outcome.details {
						fmt.Printf("  %s: go=%s csharp=%s\n", diff.Path, diff.Go, diff.CS)
					}
					if outcome.detailsSuppressed {
						fmt.Printf("  ... additional field differences suppressed\n")
					}
					failuresPrinted++
				}
				if *failFast {
					stopped = true
					return errStopWalk
				}
			} else {
				totalPassed++
				group.Passed++
				if *verbose {
					fmt.Printf("PASS [%s] %s tokens=%d diagnostics=%d\n", root.Label, relative, outcome.tokenCount, outcome.diagCount)
				}
			}

			if *progressEvery > 0 && totalFiles%*progressEvery == 0 {
				fmt.Fprintf(os.Stderr, "progress: files=%d passed=%d failed=%d\n", totalFiles, totalPassed, totalFailed)
			}
			return nil
		})
		if walkErr != nil && !errors.Is(walkErr, errStopWalk) {
			fmt.Fprintln(os.Stderr, "diff-corpus:", walkErr)
			return 2
		}
		if stopped {
			break
		}
	}

	for _, group := range groups {
		fmt.Printf("GROUP %s files=%d passed=%d failed=%d tokens=%d diagnostics=%d\n",
			group.Root.Label, group.Files, group.Passed, group.Failed, group.Tokens, group.Diagnostics)
	}
	if len(cfg.fieldCounts) > 0 {
		type fieldCount struct {
			Name  string
			Count int64
		}
		counts := make([]fieldCount, 0, len(cfg.fieldCounts))
		for name, count := range cfg.fieldCounts {
			counts = append(counts, fieldCount{Name: name, Count: count})
		}
		slices.SortFunc(counts, func(a, b fieldCount) int {
			if a.Count != b.Count {
				if a.Count > b.Count {
					return -1
				}
				return 1
			}
			return strings.Compare(a.Name, b.Name)
		})
		parts := make([]string, len(counts))
		for i, count := range counts {
			parts[i] = fmt.Sprintf("%s=%d", count.Name, count.Count)
		}
		fmt.Printf("MISMATCH_FIELDS %s\n", strings.Join(parts, " "))
	}
	stoppedSuffix := ""
	if stopped {
		stoppedSuffix = " stopped=true"
	}
	elapsed := time.Since(started)
	fmt.Printf("SUMMARY files=%d passed=%d failed=%d tokens=%d diagnostics=%d detailsPrinted=%d elapsed=%s%s\n",
		totalFiles, totalPassed, totalFailed, totalTokens, totalDiagnostics, failuresPrinted,
		elapsed.Round(time.Millisecond), stoppedSuffix)
	if *jsonSummaryPath != "" {
		rootSummaries := make([]jsonRootSummary, len(groups))
		for i, group := range groups {
			rootSummaries[i] = jsonRootSummary{
				Label:       group.Root.Label,
				Files:       group.Files,
				Passed:      group.Passed,
				Failed:      group.Failed,
				Tokens:      group.Tokens,
				Diagnostics: group.Diagnostics,
			}
		}
		mismatchFields := make(map[string]int64, len(cfg.fieldCounts))
		for name, count := range cfg.fieldCounts {
			mismatchFields[name] = count
		}
		summary := jsonSummary{
			SchemaVersion:  1,
			RescanMode:     rescanMode,
			Roots:          rootSummaries,
			Files:          totalFiles,
			Passed:         totalPassed,
			Failed:         totalFailed,
			Tokens:         totalTokens,
			Diagnostics:    totalDiagnostics,
			DetailsPrinted: failuresPrinted,
			Stopped:        stopped,
			MismatchFields: mismatchFields,
			ElapsedMillis:  elapsed.Milliseconds(),
		}
		if err := writeJSONSummary(*jsonSummaryPath, summary); err != nil {
			fmt.Fprintln(os.Stderr, "diff-corpus: write JSON summary:", err)
			return 2
		}
	}
	if totalFailed > 0 {
		return 1
	}
	return 0
}

func main() {
	os.Exit(run())
}
