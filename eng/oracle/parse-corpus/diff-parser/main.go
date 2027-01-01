// Apache-2.0 modifications: file-oriented differential coordinator for the
// Go TypeScript v7.1.2 parser and the TypeScriptCS Parser.ParseSourceFile entry.
// Each file is isolated; probe crashes, timeouts, and protocol failures are
// classified and the affected probe is restarted without stopping the batch.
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
	"sort"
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

type probeProcess struct {
	cmd      *exec.Cmd
	stdin    io.WriteCloser
	lines    chan lineMessage
	closed   chan struct{}
	stderr   *limitedBuffer
	stopOnce sync.Once
}

func startProbeProcess(name, executable string, args []string) (*probeProcess, error) {
	cmd := exec.Command(executable, args...)
	stdin, err := cmd.StdinPipe()
	if err != nil {
		return nil, err
	}
	stdout, err := cmd.StdoutPipe()
	if err != nil {
		return nil, err
	}
	p := &probeProcess{
		cmd:    cmd,
		stdin:  stdin,
		lines:  make(chan lineMessage, 1),
		closed: make(chan struct{}),
		stderr: newLimitedBuffer(16 * 1024),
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

func (p *probeProcess) stop(force bool) {
	p.stopOnce.Do(func() {
		close(p.closed)
		_ = p.stdin.Close()
		waitDone := make(chan struct{})
		go func() {
			_ = p.cmd.Wait()
			close(waitDone)
		}()
		if force && p.cmd.Process != nil {
			_ = p.cmd.Process.Kill()
		}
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

type probeReadFailure struct {
	Kind   string
	Detail string
}

func (p *probeProcess) readLine(timeout time.Duration) (string, *probeReadFailure) {
	timer := time.NewTimer(timeout)
	defer timer.Stop()
	select {
	case message, ok := <-p.lines:
		if !ok {
			return "", &probeReadFailure{Kind: "crash", Detail: "probe closed stdout"}
		}
		if message.err != nil {
			return "", &probeReadFailure{Kind: "crash", Detail: "read probe stdout: " + message.err.Error()}
		}
		return message.line, nil
	case <-timer.C:
		return "", &probeReadFailure{Kind: "timeout", Detail: "probe timed out after " + timeout.String()}
	}
}

type nodeRecord struct {
	Depth      int    `json:"depth"`
	ChildIndex int    `json:"childIndex"`
	Kind       int    `json:"kind"`
	KindName   string `json:"kindName"`
	Pos        int    `json:"pos"`
	End        int    `json:"end"`
	Flags      uint32 `json:"flags"`
}

type diagnosticRecord struct {
	Code       int    `json:"code"`
	Pos        int    `json:"pos"`
	End        int    `json:"end"`
	Category   int    `json:"category"`
	Source     string `json:"source"`
	MessageKey string `json:"messageKey"`
	Message    string `json:"message"`
}

type probeResponse struct {
	ID               int64              `json:"id"`
	OK               bool               `json:"ok"`
	ScriptKind       int                `json:"scriptKind"`
	Nodes            []nodeRecord       `json:"nodes"`
	Diagnostics      []diagnosticRecord `json:"diagnostics"`
	JSDiagnostics    []diagnosticRecord `json:"jsDiagnostics"`
	JSDocDiagnostics []diagnosticRecord `json:"jsdocDiagnostics"`
	ErrorKind        string             `json:"errorKind"`
	ErrorType        string             `json:"errorType"`
	Message          string             `json:"message"`
}

type probeFailure struct {
	Class  string `json:"class"`
	Detail string `json:"detail"`
}

type probeReply struct {
	Response *probeResponse
	Failure  *probeFailure
}

type probeClient struct {
	name       string
	executable string
	args       []string
	current    *probeProcess
}

func newProbeClient(name, executable string, args []string) *probeClient {
	return &probeClient{name: name, executable: executable, args: append([]string(nil), args...)}
}

func (p *probeClient) start() *probeFailure {
	if p.current != nil {
		return nil
	}
	process, err := startProbeProcess(p.name, p.executable, p.args)
	if err != nil {
		return &probeFailure{Class: p.name + "_start_failed", Detail: err.Error()}
	}
	p.current = process
	return nil
}

func (p *probeClient) reset(force bool) string {
	if p.current == nil {
		return ""
	}
	p.current.stop(force)
	stderr := p.current.stderr.String()
	p.current = nil
	return stderr
}

func withStderr(detail, stderr string) string {
	if stderr == "" {
		return detail
	}
	return detail + "; stderr: " + stderr
}

func (p *probeClient) send(id int64, path string) *probeFailure {
	if failure := p.start(); failure != nil {
		return failure
	}
	encoded := base64.StdEncoding.EncodeToString([]byte(path))
	_, err := fmt.Fprintf(p.current.stdin, "%d\t%s\n", id, encoded)
	if err != nil {
		stderr := p.reset(true)
		return &probeFailure{
			Class:  p.name + "_crash",
			Detail: withStderr("write probe request failed: "+err.Error(), stderr),
		}
	}
	return nil
}

func (p *probeClient) complete(id int64, timeout time.Duration, prior *probeFailure) probeReply {
	if prior != nil {
		return probeReply{Failure: prior}
	}
	if p.current == nil {
		return probeReply{Failure: &probeFailure{Class: p.name + "_start_failed", Detail: "probe is not running"}}
	}
	line, readFailure := p.current.readLine(timeout)
	if readFailure != nil {
		stderr := p.reset(true)
		return probeReply{Failure: &probeFailure{
			Class:  p.name + "_" + readFailure.Kind,
			Detail: withStderr(readFailure.Detail, stderr),
		}}
	}
	if strings.TrimSpace(line) == "" {
		stderr := p.reset(true)
		return probeReply{Failure: &probeFailure{
			Class:  p.name + "_protocol",
			Detail: withStderr("probe returned an empty response line", stderr),
		}}
	}
	var response probeResponse
	if err := json.Unmarshal([]byte(line), &response); err != nil {
		stderr := p.reset(true)
		return probeReply{Failure: &probeFailure{
			Class:  p.name + "_protocol",
			Detail: withStderr("invalid response JSON: "+err.Error(), stderr),
		}}
	}
	if response.ID != id {
		stderr := p.reset(true)
		return probeReply{Failure: &probeFailure{
			Class:  p.name + "_protocol",
			Detail: withStderr(fmt.Sprintf("response id mismatch: got %d, want %d", response.ID, id), stderr),
		}}
	}
	if response.OK {
		if response.Nodes == nil || response.Diagnostics == nil || response.JSDiagnostics == nil || response.JSDocDiagnostics == nil {
			stderr := p.reset(true)
			return probeReply{Failure: &probeFailure{
				Class:  p.name + "_protocol",
				Detail: withStderr("successful response omitted a required array", stderr),
			}}
		}
		return probeReply{Response: &response}
	}
	kind := strings.TrimSpace(response.ErrorKind)
	if kind == "" {
		stderr := p.reset(true)
		return probeReply{Failure: &probeFailure{
			Class:  p.name + "_protocol",
			Detail: withStderr("error response omitted errorKind", stderr),
		}}
	}
	class := p.name + "_" + sanitizeClassPart(kind)
	return probeReply{
		Response: &response,
		Failure:  &probeFailure{Class: class, Detail: formatProbeError(response)},
	}
}

func sanitizeClassPart(value string) string {
	var builder strings.Builder
	for _, r := range strings.ToLower(strings.TrimSpace(value)) {
		if r >= 'a' && r <= 'z' || r >= '0' && r <= '9' || r == '_' {
			builder.WriteRune(r)
		}
	}
	if builder.Len() == 0 {
		return "error"
	}
	return builder.String()
}

func formatProbeError(response probeResponse) string {
	if response.ErrorType != "" && response.Message != "" {
		return response.ErrorType + ": " + response.Message
	}
	if response.Message != "" {
		return response.Message
	}
	return response.ErrorType
}

type probeSummary struct {
	Status               string `json:"status"`
	ErrorClass           string `json:"errorClass,omitempty"`
	ErrorType            string `json:"errorType,omitempty"`
	Message              string `json:"message,omitempty"`
	ScriptKind           int    `json:"scriptKind"`
	NodeCount            int    `json:"nodeCount"`
	DiagnosticCount      int    `json:"diagnosticCount"`
	JSDiagnosticCount    int    `json:"jsDiagnosticCount"`
	JSDocDiagnosticCount int    `json:"jsdocDiagnosticCount"`
}

type fieldDiff struct {
	Class  string `json:"class"`
	Field  string `json:"field"`
	Path   string `json:"path"`
	Go     string `json:"go"`
	CSharp string `json:"csharp"`
}

type fileOutcome struct {
	SchemaVersion        int           `json:"schemaVersion"`
	ID                   int64         `json:"id"`
	Group                string        `json:"group"`
	Path                 string        `json:"path"`
	Status               string        `json:"status"`
	Passed               bool          `json:"passed"`
	FailureClasses       []string      `json:"failureClasses"`
	Go                   probeSummary  `json:"go"`
	CSharp               *probeSummary `json:"csharp,omitempty"`
	FirstDifference      *fieldDiff    `json:"firstDifference,omitempty"`
	Differences          []fieldDiff   `json:"differences"`
	DifferencesTruncated bool          `json:"differencesTruncated"`

	classSet map[string]struct{}
}

func (o *fileOutcome) addClass(class string) {
	if class == "" {
		return
	}
	if o.classSet == nil {
		o.classSet = make(map[string]struct{})
	}
	o.classSet[class] = struct{}{}
}

func (o *fileOutcome) finalizeClasses() {
	classes := make([]string, 0, len(o.classSet))
	for class := range o.classSet {
		classes = append(classes, class)
	}
	sort.Strings(classes)
	o.FailureClasses = classes
}

func (o fileOutcome) failed() bool {
	return o.Status == "mismatch" || o.Status == "probe_failure" || o.Status == "go_failure"
}

type diffConfig struct {
	timeout       time.Duration
	maxFieldDiffs int
	fieldCounts   map[string]int64
	classCounts   map[string]int64
}

func (c *diffConfig) addMismatch(outcome *fileOutcome, field, class, path, want, got string) {
	diff := fieldDiff{Class: class, Field: field, Path: path, Go: want, CSharp: got}
	if outcome.FirstDifference == nil {
		copy := diff
		outcome.FirstDifference = &copy
	}
	c.fieldCounts[field]++
	c.classCounts[class]++
	outcome.addClass(class)
	if c.maxFieldDiffs < 0 || len(outcome.Differences) < c.maxFieldDiffs {
		outcome.Differences = append(outcome.Differences, diff)
	} else {
		outcome.DifferencesTruncated = true
	}
}

func summarizeProbe(reply probeReply, name string) probeSummary {
	if reply.Response != nil && reply.Response.OK {
		return probeSummary{
			Status:               "ok",
			ScriptKind:           reply.Response.ScriptKind,
			NodeCount:            len(reply.Response.Nodes),
			DiagnosticCount:      len(reply.Response.Diagnostics),
			JSDiagnosticCount:    len(reply.Response.JSDiagnostics),
			JSDocDiagnosticCount: len(reply.Response.JSDocDiagnostics),
		}
	}
	if reply.Response != nil && reply.Failure != nil {
		return probeSummary{
			Status:     "error",
			ErrorClass: reply.Failure.Class,
			ErrorType:  reply.Response.ErrorType,
			Message:    reply.Response.Message,
		}
	}
	if reply.Failure != nil {
		status := "error"
		prefix := name + "_"
		suffix := strings.TrimPrefix(reply.Failure.Class, prefix)
		switch suffix {
		case "start_failed", "timeout", "crash", "protocol":
			status = suffix
		}
		return probeSummary{
			Status:     status,
			ErrorClass: reply.Failure.Class,
			Message:    reply.Failure.Detail,
		}
	}
	return probeSummary{Status: "error", Message: "probe returned no result"}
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
	var csSendFailure *probeFailure
	if csharpProbe != nil {
		csSendFailure = csharpProbe.send(id, fullPath)
	}
	goReply := goProbe.complete(id, cfg.timeout, goSendFailure)
	var csReply probeReply
	if csharpProbe != nil {
		csReply = csharpProbe.complete(id, cfg.timeout, csSendFailure)
	}

	if dumpDir != "" {
		if err := writeProbeDump(dumpDir, id, "go", goReply); err != nil {
			return outcome, err
		}
		if csharpProbe != nil {
			if err := writeProbeDump(dumpDir, id, "csharp", csReply); err != nil {
				return outcome, err
			}
		}
	}

	outcome.Go = summarizeProbe(goReply, "go")
	if csharpProbe != nil {
		summary := summarizeProbe(csReply, "csharp")
		outcome.CSharp = &summary
	}

	if goReply.Failure != nil || (csharpProbe != nil && csReply.Failure != nil) {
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
		if csharpProbe == nil {
			outcome.Status = "go_failure"
		} else {
			outcome.Status = "probe_failure"
		}
		return outcome, nil
	}

	if csharpProbe == nil {
		outcome.Status = "go_ok"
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
	return outcome, nil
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

func compareResponses(cfg *diffConfig, outcome *fileOutcome, want, got *probeResponse) {
	compareInt := func(field, class, path string, wantValue, gotValue int) {
		if wantValue != gotValue {
			cfg.addMismatch(outcome, field, class, path, strconv.Itoa(wantValue), strconv.Itoa(gotValue))
		}
	}
	compareString := func(field, class, path, wantValue, gotValue string) {
		if wantValue != gotValue {
			cfg.addMismatch(outcome, field, class, path, wantValue, gotValue)
		}
	}

	compareInt("scriptKind", "ast_script_kind", "/scriptKind", want.ScriptKind, got.ScriptKind)
	compareInt("nodeCount", "ast_structure", "/nodeCount", len(want.Nodes), len(got.Nodes))
	commonNodes := min(len(want.Nodes), len(got.Nodes))
	for index := 0; index < commonNodes; index++ {
		wantNode := want.Nodes[index]
		gotNode := got.Nodes[index]
		base := fmt.Sprintf("/nodes/%d", index)
		compareInt("nodeDepth", "ast_structure", base+"/depth", wantNode.Depth, gotNode.Depth)
		compareInt("nodeChildIndex", "ast_structure", base+"/childIndex", wantNode.ChildIndex, gotNode.ChildIndex)
		compareInt("nodeKind", "ast_kind", base+"/kind", wantNode.Kind, gotNode.Kind)
		compareString("nodeKindName", "ast_kind_name", base+"/kindName", wantNode.KindName, gotNode.KindName)
		compareInt("nodePos", "ast_range", base+"/pos", wantNode.Pos, gotNode.Pos)
		compareInt("nodeEnd", "ast_range", base+"/end", wantNode.End, gotNode.End)
		if wantNode.Flags != gotNode.Flags {
			cfg.addMismatch(outcome, "nodeFlags", "ast_flags", base+"/flags", strconv.FormatUint(uint64(wantNode.Flags), 10), strconv.FormatUint(uint64(gotNode.Flags), 10))
		}
	}

	compareDiagnostics(cfg, outcome, "diagnostics", want.Diagnostics, got.Diagnostics)
	compareDiagnostics(cfg, outcome, "jsDiagnostics", want.JSDiagnostics, got.JSDiagnostics)
	compareDiagnostics(cfg, outcome, "jsdocDiagnostics", want.JSDocDiagnostics, got.JSDocDiagnostics)
}

func compareDiagnostics(cfg *diffConfig, outcome *fileOutcome, property string, want, got []diagnosticRecord) {
	countField := property + "Count"
	if len(want) != len(got) {
		cfg.addMismatch(
			outcome,
			countField,
			"diagnostic_count",
			"/"+property+"/count",
			strconv.Itoa(len(want)),
			strconv.Itoa(len(got)),
		)
	}
	compareInt := func(field, class, path string, wantValue, gotValue int) {
		if wantValue != gotValue {
			cfg.addMismatch(outcome, field, class, path, strconv.Itoa(wantValue), strconv.Itoa(gotValue))
		}
	}
	compareString := func(field, class, path, wantValue, gotValue string) {
		if wantValue != gotValue {
			cfg.addMismatch(outcome, field, class, path, wantValue, gotValue)
		}
	}
	common := min(len(want), len(got))
	for index := 0; index < common; index++ {
		wantItem := want[index]
		gotItem := got[index]
		base := fmt.Sprintf("/%s/%d", property, index)
		compareInt("diagnosticCode", "diagnostic_code", base+"/code", wantItem.Code, gotItem.Code)
		compareInt("diagnosticPos", "diagnostic_range", base+"/pos", wantItem.Pos, gotItem.Pos)
		compareInt("diagnosticEnd", "diagnostic_range", base+"/end", wantItem.End, gotItem.End)
		compareInt("diagnosticCategory", "diagnostic_category", base+"/category", wantItem.Category, gotItem.Category)
		compareString("diagnosticSource", "diagnostic_source", base+"/source", wantItem.Source, gotItem.Source)
		compareString("diagnosticMessageKey", "diagnostic_key", base+"/messageKey", wantItem.MessageKey, gotItem.MessageKey)
		compareString("diagnosticMessage", "diagnostic_message", base+"/message", wantItem.Message, gotItem.Message)
	}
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

func buildRoots(specs []string) ([]rootInfo, error) {
	type pendingRoot struct {
		path          string
		explicitLabel string
	}
	pending := make([]pendingRoot, len(specs))
	usedLabels := make(map[string]bool)
	for index, spec := range specs {
		label := ""
		rawPath := spec
		if equals := strings.IndexByte(spec, '='); equals > 0 && !strings.ContainsAny(spec[:equals], `/\:`) {
			label = strings.TrimSpace(spec[:equals])
			rawPath = spec[equals+1:]
		}
		absolute, err := filepath.Abs(rawPath)
		if err != nil {
			return nil, fmt.Errorf("resolve root %q: %w", rawPath, err)
		}
		info, err := os.Stat(absolute)
		if err != nil {
			return nil, fmt.Errorf("stat root %q: %w", absolute, err)
		}
		if !info.IsDir() {
			return nil, fmt.Errorf("corpus root is not a directory: %s", absolute)
		}
		if label != "" {
			if usedLabels[label] {
				return nil, fmt.Errorf("duplicate root label %q", label)
			}
			usedLabels[label] = true
		}
		pending[index] = pendingRoot{path: filepath.Clean(absolute), explicitLabel: label}
	}

	parts := make([][]string, len(pending))
	maxParts := 0
	for index := range pending {
		parts[index] = splitPathParts(pending[index].path)
		maxParts = max(maxParts, len(parts[index]))
	}
	labels := make([]string, len(pending))
	assigned := make([]bool, len(pending))
	for index := range pending {
		if pending[index].explicitLabel != "" {
			labels[index] = pending[index].explicitLabel
			assigned[index] = true
		}
	}
	for depth := 1; depth <= maxParts; depth++ {
		candidates := make(map[string][]int)
		for index := range pending {
			if assigned[index] {
				continue
			}
			start := max(0, len(parts[index])-depth)
			candidate := strings.Join(parts[index][start:], "/")
			candidates[candidate] = append(candidates[candidate], index)
		}
		for candidate, indexes := range candidates {
			if len(indexes) == 1 && !usedLabels[candidate] {
				labels[indexes[0]] = candidate
				usedLabels[candidate] = true
				assigned[indexes[0]] = true
			}
		}
	}
	for index := range pending {
		if labels[index] != "" {
			continue
		}
		base := filepath.Base(pending[index].path)
		candidate := base
		for suffix := 2; usedLabels[candidate]; suffix++ {
			candidate = fmt.Sprintf("%s#%d", base, suffix)
		}
		labels[index] = candidate
		usedLabels[candidate] = true
	}

	result := make([]rootInfo, len(pending))
	for index := range pending {
		result[index] = rootInfo{Path: pending[index].path, Label: labels[index]}
	}
	return result, nil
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

type groupStats struct {
	Root            rootInfo
	Kind            string
	Files           int64
	Passed          int64
	Mismatched      int64
	ProbeFailures   int64
	GoSucceeded     int64
	CSharpSucceeded int64
	Nodes           int64
	Diagnostics     int64
}

type jsonGroupSummary struct {
	Label           string `json:"label"`
	Kind            string `json:"kind"`
	Files           int64  `json:"files"`
	Passed          int64  `json:"passed"`
	Mismatched      int64  `json:"mismatched"`
	ProbeFailures   int64  `json:"probeFailures"`
	Failed          int64  `json:"failed"`
	GoSucceeded     int64  `json:"goSucceeded"`
	CSharpSucceeded int64  `json:"csharpSucceeded"`
	Nodes           int64  `json:"nodes"`
	Diagnostics     int64  `json:"diagnostics"`
}

type jsonSummary struct {
	SchemaVersion   int                `json:"schemaVersion"`
	Mode            string             `json:"mode"`
	TimeoutMillis   int64              `json:"timeoutMilliseconds"`
	Groups          []jsonGroupSummary `json:"groups"`
	Files           int64              `json:"files"`
	Passed          int64              `json:"passed"`
	Mismatched      int64              `json:"mismatched"`
	ProbeFailures   int64              `json:"probeFailures"`
	Failed          int64              `json:"failed"`
	GoSucceeded     int64              `json:"goSucceeded"`
	CSharpSucceeded int64              `json:"csharpSucceeded"`
	Nodes           int64              `json:"nodes"`
	Diagnostics     int64              `json:"diagnostics"`
	DetailsPrinted  int                `json:"detailsPrinted"`
	Stopped         bool               `json:"stopped"`
	MismatchFields  map[string]int64   `json:"mismatchFields"`
	FailureClasses  map[string]int64   `json:"failureClasses"`
	ElapsedMillis   int64              `json:"elapsedMilliseconds"`
}

func writeJSONSummary(path string, summary jsonSummary) error {
	data, err := json.MarshalIndent(summary, "", "  ")
	if err != nil {
		return err
	}
	data = append(data, '\n')
	if err := os.MkdirAll(filepath.Dir(path), 0o755); err != nil {
		return err
	}
	return os.WriteFile(path, data, 0o644)
}

func sortedCounts(values map[string]int64) []struct {
	Name  string
	Count int64
} {
	counts := make([]struct {
		Name  string
		Count int64
	}, 0, len(values))
	for name, count := range values {
		counts = append(counts, struct {
			Name  string
			Count int64
		}{Name: name, Count: count})
	}
	slices.SortFunc(counts, func(left, right struct {
		Name  string
		Count int64
	}) int {
		if left.Count != right.Count {
			if left.Count > right.Count {
				return -1
			}
			return 1
		}
		return strings.Compare(left.Name, right.Name)
	})
	return counts
}

func formatCounts(values map[string]int64) string {
	if len(values) == 0 {
		return "-"
	}
	counts := sortedCounts(values)
	parts := make([]string, len(counts))
	for index, item := range counts {
		parts[index] = fmt.Sprintf("%s=%d", item.Name, item.Count)
	}
	return strings.Join(parts, ",")
}

func displayExplicitFile(path string) string {
	cwd, err := os.Getwd()
	if err == nil {
		if relative, relErr := filepath.Rel(cwd, path); relErr == nil && relative != ".." && !strings.HasPrefix(relative, ".."+string(filepath.Separator)) {
			return filepath.ToSlash(relative)
		}
	}
	return filepath.Base(path)
}

func shortValue(value string) string {
	replacer := strings.NewReplacer("\r", "\\r", "\n", "\\n", "\t", "\\t")
	text := replacer.Replace(value)
	runes := []rune(text)
	if len(runes) <= 180 {
		return text
	}
	return string(runes[:180]) + fmt.Sprintf("...(len=%d)", len(runes))
}

func probeStatusText(summary probeSummary) string {
	if summary.Status == "ok" {
		return fmt.Sprintf("ok(nodes=%d,diagnostics=%d)", summary.NodeCount, summary.DiagnosticCount)
	}
	text := summary.Status
	if summary.ErrorClass != "" {
		text += "(" + summary.ErrorClass + ")"
	}
	return text
}

func printOutcome(outcome fileOutcome) {
	classes := "-"
	if len(outcome.FailureClasses) > 0 {
		classes = strings.Join(outcome.FailureClasses, ",")
	}
	csharpText := "n/a"
	if outcome.CSharp != nil {
		csharpText = probeStatusText(*outcome.CSharp)
	}
	label := "FAIL"
	if outcome.Status == "mismatch" {
		label = "MISMATCH"
	}
	fmt.Printf("%s [%s] %s status=%s classes=%s go=%s csharp=%s\n",
		label,
		outcome.Group,
		outcome.Path,
		outcome.Status,
		classes,
		probeStatusText(outcome.Go),
		csharpText,
	)
	if outcome.Go.Status != "ok" {
		fmt.Printf("  go: %s\n", shortValue(outcome.Go.Message))
	}
	if outcome.CSharp != nil && outcome.CSharp.Status != "ok" {
		fmt.Printf("  csharp: %s\n", shortValue(outcome.CSharp.Message))
	}
	if outcome.FirstDifference != nil && len(outcome.Differences) == 0 {
		diff := outcome.FirstDifference
		fmt.Printf("  %s [%s]: go=%s csharp=%s\n", diff.Path, diff.Class, shortValue(diff.Go), shortValue(diff.CSharp))
	}
	for _, diff := range outcome.Differences {
		fmt.Printf("  %s [%s]: go=%s csharp=%s\n", diff.Path, diff.Class, shortValue(diff.Go), shortValue(diff.CSharp))
	}
	if outcome.DifferencesTruncated {
		fmt.Printf("  ... additional differences suppressed\n")
	}
}

func run() int {
	var rootArgs multiFlag
	var fileArgs multiFlag
	var extraExcludeDirs multiFlag
	var goProbeArgs multiFlag
	var csProbeArgs multiFlag
	fs := flag.NewFlagSet("diff-parser", flag.ContinueOnError)
	fs.SetOutput(os.Stderr)
	fs.Var(&rootArgs, "root", "corpus root directory, optionally label=path (repeatable)")
	fs.Var(&fileArgs, "file", "individual source file to process (repeatable; bypasses root extension filtering)")
	goProbePath := fs.String("go-probe", "", "persistent Go parser probe executable")
	csProbePath := fs.String("csharp-probe", "", "persistent C# parser probe executable; omit for Go-only baseline mode")
	fs.Var(&goProbeArgs, "go-probe-arg", "argument passed to the Go probe (repeatable)")
	fs.Var(&csProbeArgs, "csharp-probe-arg", "argument passed to the C# probe (repeatable)")
	extensionsFlag := fs.String("extensions", "ts,tsx,mts,cts", "comma-separated source extensions selected while walking roots")
	fs.Var(&extraExcludeDirs, "exclude-dir", "additional excluded directory name (repeatable; node_modules and .git are always excluded)")
	maxFiles := fs.Int64("max-files", 0, "maximum files to process; 0 means unlimited")
	maxFailures := fs.Int("max-failures", 20, "maximum failing files to print; 0 suppresses details; -1 prints all")
	maxFieldDiffs := fs.Int("max-field-diffs", 20, "maximum field differences retained per file; 0 retains none; -1 retains all")
	progressEvery := fs.Int64("progress-every", 100, "progress interval in files; 0 disables progress")
	timeout := fs.Duration("timeout", 30*time.Second, "timeout for one complete probe response")
	reportPath := fs.String("report", "", "optional JSON Lines path for every per-file outcome")
	jsonSummaryPath := fs.String("json-summary", "", "optional path for aggregate JSON summary")
	dumpDir := fs.String("dump-dir", "", "optional directory for full per-file probe responses")
	verbose := fs.Bool("verbose", false, "print one line per successful file")
	failFast := fs.Bool("fail-fast", false, "stop after the first mismatch or probe failure")
	if err := fs.Parse(os.Args[1:]); err != nil {
		return 2
	}
	rootArgs = append(rootArgs, fs.Args()...)
	if len(rootArgs) == 0 && len(fileArgs) == 0 {
		fmt.Fprintln(os.Stderr, "diff-parser: at least one --root or --file is required")
		return 2
	}
	if *goProbePath == "" {
		fmt.Fprintln(os.Stderr, "diff-parser: --go-probe is required")
		return 2
	}
	if *timeout <= 0 {
		fmt.Fprintln(os.Stderr, "diff-parser: --timeout must be positive")
		return 2
	}
	if *maxFieldDiffs < -1 {
		fmt.Fprintln(os.Stderr, "diff-parser: --max-field-diffs must be -1 or non-negative")
		return 2
	}
	if *maxFailures < -1 {
		fmt.Fprintln(os.Stderr, "diff-parser: --max-failures must be -1 or non-negative")
		return 2
	}

	roots, err := buildRoots(rootArgs)
	if err != nil {
		fmt.Fprintln(os.Stderr, "diff-parser:", err)
		return 2
	}
	extensionSet, err := parseExtensions(*extensionsFlag)
	if err != nil {
		fmt.Fprintln(os.Stderr, "diff-parser:", err)
		return 2
	}
	excludeDirs := map[string]bool{"node_modules": true, ".git": true}
	for _, name := range extraExcludeDirs {
		name = strings.ToLower(strings.TrimSpace(name))
		if name != "" {
			excludeDirs[name] = true
		}
	}

	goProbe := newProbeClient("go", *goProbePath, []string(goProbeArgs))
	var csharpProbe *probeClient
	mode := "go"
	if *csProbePath != "" {
		mode = "compare"
		csharpProbe = newProbeClient("csharp", *csProbePath, []string(csProbeArgs))
	}
	if failure := goProbe.start(); failure != nil {
		fmt.Fprintf(os.Stderr, "diff-parser: %s: %s\n", failure.Class, failure.Detail)
		return 2
	}
	defer goProbe.reset(true)
	if csharpProbe != nil {
		if failure := csharpProbe.start(); failure != nil {
			fmt.Fprintf(os.Stderr, "diff-parser: %s: %s\n", failure.Class, failure.Detail)
			return 2
		}
		defer csharpProbe.reset(true)
	}
	if *dumpDir != "" {
		if err := os.MkdirAll(*dumpDir, 0o755); err != nil {
			fmt.Fprintln(os.Stderr, "diff-parser: create dump directory:", err)
			return 2
		}
	}
	var reportFile *os.File
	if *reportPath != "" {
		if err := os.MkdirAll(filepath.Dir(*reportPath), 0o755); err != nil {
			fmt.Fprintln(os.Stderr, "diff-parser: create report directory:", err)
			return 2
		}
		reportFile, err = os.Create(*reportPath)
		if err != nil {
			fmt.Fprintln(os.Stderr, "diff-parser: create report:", err)
			return 2
		}
		defer reportFile.Close()
	}

	cfg := &diffConfig{
		timeout:       *timeout,
		maxFieldDiffs: *maxFieldDiffs,
		fieldCounts:   make(map[string]int64),
		classCounts:   make(map[string]int64),
	}
	groups := make([]groupStats, 0, len(roots)+1)
	fileGroupIndex := -1
	if len(fileArgs) > 0 {
		fileGroupIndex = len(groups)
		groups = append(groups, groupStats{Root: rootInfo{Label: "file"}, Kind: "file"})
	}
	for _, root := range roots {
		groups = append(groups, groupStats{Root: root, Kind: "root"})
	}

	started := time.Now()
	var nextID int64 = 1
	var totalFiles int64
	var totalPassed int64
	var totalMismatched int64
	var totalProbeFailures int64
	var totalGoSucceeded int64
	var totalCSharpSucceeded int64
	var totalNodes int64
	var totalDiagnostics int64
	failuresPrinted := 0
	stopped := false

	recordOutcome := func(groupIndex int, outcome fileOutcome) error {
		group := &groups[groupIndex]
		group.Files++
		totalFiles++
		if outcome.Go.Status == "ok" {
			group.GoSucceeded++
			totalGoSucceeded++
			group.Nodes += int64(outcome.Go.NodeCount)
			totalNodes += int64(outcome.Go.NodeCount)
			group.Diagnostics += int64(outcome.Go.DiagnosticCount)
			totalDiagnostics += int64(outcome.Go.DiagnosticCount)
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
			if outcome.Status == "go_ok" {
				fmt.Printf("GO [%s] %s nodes=%d diagnostics=%d jsDiagnostics=%d jsdocDiagnostics=%d\n",
					outcome.Group,
					outcome.Path,
					outcome.Go.NodeCount,
					outcome.Go.DiagnosticCount,
					outcome.Go.JSDiagnosticCount,
					outcome.Go.JSDocDiagnosticCount,
				)
			} else {
				fmt.Printf("PASS [%s] %s nodes=%d diagnostics=%d\n", outcome.Group, outcome.Path, outcome.Go.NodeCount, outcome.Go.DiagnosticCount)
			}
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
			return errStopWalk
		}
		id := nextID
		nextID++
		outcome, err := executeFile(goProbe, csharpProbe, id, groups[groupIndex].Root.Label, displayPath, fullPath, *dumpDir, cfg)
		if err != nil {
			return err
		}
		return recordOutcome(groupIndex, outcome)
	}

	if fileGroupIndex >= 0 {
		for _, rawFile := range fileArgs {
			absolute, err := filepath.Abs(rawFile)
			if err != nil {
				fmt.Fprintln(os.Stderr, "diff-parser: resolve file:", err)
				return 2
			}
			absolute = filepath.Clean(absolute)
			if err := processPath(fileGroupIndex, displayExplicitFile(absolute), absolute); err != nil {
				if errors.Is(err, errStopWalk) {
					break
				}
				fmt.Fprintln(os.Stderr, "diff-parser:", err)
				return 2
			}
			if stopped {
				break
			}
		}
	}

	if !stopped {
		rootOffset := len(groups) - len(roots)
		for rootIndex := range roots {
			root := roots[rootIndex]
			groupIndex := rootOffset + rootIndex
			walkErr := filepath.WalkDir(root.Path, func(path string, entry iofs.DirEntry, visitErr error) error {
				if visitErr != nil {
					return visitErr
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
				relative, relErr := filepath.Rel(root.Path, path)
				if relErr != nil {
					relative = filepath.Base(path)
				}
				return processPath(groupIndex, filepath.ToSlash(relative), path)
			})
			if walkErr != nil && !errors.Is(walkErr, errStopWalk) {
				fmt.Fprintln(os.Stderr, "diff-parser:", walkErr)
				return 2
			}
			if stopped {
				break
			}
		}
	}

	totalFailed := totalMismatched + totalProbeFailures
	groupSummaries := make([]jsonGroupSummary, len(groups))
	for index, group := range groups {
		fmt.Printf("GROUP %s kind=%s files=%d passed=%d mismatched=%d probeFailures=%d failed=%d goOk=%d csharpOk=%d nodes=%d diagnostics=%d\n",
			group.Root.Label,
			group.Kind,
			group.Files,
			group.Passed,
			group.Mismatched,
			group.ProbeFailures,
			group.Mismatched+group.ProbeFailures,
			group.GoSucceeded,
			group.CSharpSucceeded,
			group.Nodes,
			group.Diagnostics,
		)
		groupSummaries[index] = jsonGroupSummary{
			Label:           group.Root.Label,
			Kind:            group.Kind,
			Files:           group.Files,
			Passed:          group.Passed,
			Mismatched:      group.Mismatched,
			ProbeFailures:   group.ProbeFailures,
			Failed:          group.Mismatched + group.ProbeFailures,
			GoSucceeded:     group.GoSucceeded,
			CSharpSucceeded: group.CSharpSucceeded,
			Nodes:           group.Nodes,
			Diagnostics:     group.Diagnostics,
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
	fmt.Printf("SUMMARY mode=%s files=%d passed=%d mismatched=%d probeFailures=%d failed=%d goOk=%d csharpOk=%d nodes=%d diagnostics=%d detailsPrinted=%d elapsed=%s%s\n",
		mode,
		totalFiles,
		totalPassed,
		totalMismatched,
		totalProbeFailures,
		totalFailed,
		totalGoSucceeded,
		totalCSharpSucceeded,
		totalNodes,
		totalDiagnostics,
		failuresPrinted,
		elapsed.Round(time.Millisecond),
		stoppedSuffix,
	)
	if *jsonSummaryPath != "" {
		summary := jsonSummary{
			SchemaVersion:   1,
			Mode:            mode,
			TimeoutMillis:   timeout.Milliseconds(),
			Groups:          groupSummaries,
			Files:           totalFiles,
			Passed:          totalPassed,
			Mismatched:      totalMismatched,
			ProbeFailures:   totalProbeFailures,
			Failed:          totalFailed,
			GoSucceeded:     totalGoSucceeded,
			CSharpSucceeded: totalCSharpSucceeded,
			Nodes:           totalNodes,
			Diagnostics:     totalDiagnostics,
			DetailsPrinted:  failuresPrinted,
			Stopped:         stopped,
			MismatchFields:  cfg.fieldCounts,
			FailureClasses:  cfg.classCounts,
			ElapsedMillis:   elapsed.Milliseconds(),
		}
		if err := writeJSONSummary(*jsonSummaryPath, summary); err != nil {
			fmt.Fprintln(os.Stderr, "diff-parser: write JSON summary:", err)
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
