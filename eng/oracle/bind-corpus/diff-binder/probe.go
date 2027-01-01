// Apache-2.0 modifications: persistent real-file Binder differential probe
// client, response schema, and transport failure classification.
// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/binder/binder.go and tsc/internal/ast/ast.go.
package main

import (
	"bufio"
	"encoding/base64"
	"encoding/json"
	"fmt"
	"io"
	"os/exec"
	"strings"
	"sync"
	"time"
)

const probeSchemaVersion = 3

type nodeRecord struct {
	Ordinal                 int             `json:"ordinal"`
	Depth                   int             `json:"depth"`
	ChildIndex              int             `json:"childIndex"`
	Kind                    int             `json:"kind"`
	KindName                string          `json:"kindName"`
	Pos                     int             `json:"pos"`
	End                     int             `json:"end"`
	Flags                   uint32          `json:"flags"`
	DeclarationSlot         bool            `json:"declarationSlot"`
	ExportableSlot          bool            `json:"exportableSlot"`
	LocalsSlot              bool            `json:"localsSlot"`
	Symbol                  *int            `json:"symbol"`
	LocalSymbol             *int            `json:"localSymbol"`
	Locals                  *int            `json:"locals"`
	NextContainer           *int            `json:"nextContainer"`
	NextContainerNode       *nodeDescriptor `json:"nextContainerNode"`
	FlowNodeSlot            bool            `json:"flowNodeSlot"`
	FlowNode                *int            `json:"flowNode"`
	EndFlowNodeSlot         bool            `json:"endFlowNodeSlot"`
	EndFlowNode             *int            `json:"endFlowNode"`
	ReturnFlowNodeSlot      bool            `json:"returnFlowNodeSlot"`
	ReturnFlowNode          *int            `json:"returnFlowNode"`
	FallthroughFlowNodeSlot bool            `json:"fallthroughFlowNodeSlot"`
	FallthroughFlowNode     *int            `json:"fallthroughFlowNode"`
}

type tableEntryRecord struct {
	Key    string `json:"key"`
	Symbol *int   `json:"symbol"`
}

type tableRecord struct {
	ID            int                `json:"id"`
	OwnerKind     string             `json:"ownerKind"`
	OwnerOrdinal  *int               `json:"ownerOrdinal"`
	OwnerSymbol   *int               `json:"ownerSymbol"`
	GlobalExports bool               `json:"globalExports"`
	NodeOwners    []int              `json:"nodeOwners"`
	MemberOwners  []int              `json:"memberOwners"`
	ExportOwners  []int              `json:"exportOwners"`
	Entries       []tableEntryRecord `json:"entries"`
}

type nodeDescriptor struct {
	NodeID      int    `json:"nodeId"`
	NodeOrdinal *int   `json:"nodeOrdinal"`
	Kind        int    `json:"kind"`
	KindName    string `json:"kindName"`
	Pos         int    `json:"pos"`
	End         int    `json:"end"`
}

type externalNodeRecord struct {
	ID       int    `json:"id"`
	Kind     int    `json:"kind"`
	KindName string `json:"kindName"`
	Pos      int    `json:"pos"`
	End      int    `json:"end"`
}

type moduleAugmentationRecord struct {
	Node *nodeDescriptor `json:"node"`
	Text string          `json:"text"`
}

type patternAmbientModuleRecord struct {
	PatternText string `json:"patternText"`
	StarIndex   int    `json:"starIndex"`
	Symbol      *int   `json:"symbol"`
}

type repopulateDiagnosticRecord struct {
	Kind            int    `json:"kind"`
	ModuleReference string `json:"moduleReference"`
	Mode            int    `json:"mode"`
	PackageName     string `json:"packageName"`
}

type flowRecord struct {
	ID                int             `json:"id"`
	Flags             uint32          `json:"flags"`
	Node              *nodeDescriptor `json:"node"`
	Antecedent        *int            `json:"antecedent"`
	Antecedents       []*int          `json:"antecedents"`
	SwitchStatement   *nodeDescriptor `json:"switchStatement"`
	ClauseStart       *int            `json:"clauseStart"`
	ClauseEnd         *int            `json:"clauseEnd"`
	ReduceTarget      *int            `json:"reduceTarget"`
	ReduceAntecedents []*int          `json:"reduceAntecedents"`
}

type symbolRecord struct {
	ID               int               `json:"id"`
	Flags            uint32            `json:"flags"`
	CheckFlags       uint32            `json:"checkFlags"`
	Name             string            `json:"name"`
	Declarations     []*nodeDescriptor `json:"declarations"`
	ValueDeclaration *nodeDescriptor   `json:"valueDeclaration"`
	Parent           *int              `json:"parent"`
	Members          *int              `json:"members"`
	Exports          *int              `json:"exports"`
	ExportSymbol     *int              `json:"exportSymbol"`
}

type diagnosticRecord struct {
	Code               int                         `json:"code"`
	Pos                int                         `json:"pos"`
	End                int                         `json:"end"`
	Category           int                         `json:"category"`
	Source             string                      `json:"source"`
	MessageKey         string                      `json:"messageKey"`
	Message            string                      `json:"message"`
	MessageText        string                      `json:"messageText"`
	File               *nodeDescriptor             `json:"file"`
	ReportsUnnecessary bool                        `json:"reportsUnnecessary"`
	ReportsDeprecated  bool                        `json:"reportsDeprecated"`
	SkippedOnNoEmit    bool                        `json:"skippedOnNoEmit"`
	RepopulateInfo     *repopulateDiagnosticRecord `json:"repopulateInfo"`
	MessageArgs        []string                    `json:"messageArgs"`
	MessageChain       []diagnosticRecord          `json:"messageChain"`
	RelatedInformation []diagnosticRecord          `json:"relatedInformation"`
}

type probeResponse struct {
	SchemaVersion           int                          `json:"schemaVersion"`
	ID                      int64                        `json:"id"`
	OK                      bool                         `json:"ok"`
	Stage                   string                       `json:"stage"`
	ErrorKind               string                       `json:"errorKind"`
	ErrorType               string                       `json:"errorType"`
	Message                 string                       `json:"message"`
	IsBound                 bool                         `json:"isBound"`
	ScriptKind              int                          `json:"scriptKind"`
	SymbolCount             int                          `json:"symbolCount"`
	GlobalExports           *int                         `json:"globalExports"`
	SourceSymbol            *int                         `json:"sourceSymbol"`
	SourceLocals            *int                         `json:"sourceLocals"`
	ExternalModuleIndicator *nodeDescriptor              `json:"externalModuleIndicator"`
	CommonJSModuleIndicator *nodeDescriptor              `json:"commonJSModuleIndicator"`
	ModuleAugmentations     []moduleAugmentationRecord   `json:"moduleAugmentations"`
	PatternAmbientModules   []patternAmbientModuleRecord `json:"patternAmbientModules"`
	ExternalNodes           []externalNodeRecord         `json:"externalNodes"`
	Flows                   []flowRecord                 `json:"flows"`
	Nodes                   []nodeRecord                 `json:"nodes"`
	Tables                  []tableRecord                `json:"tables"`
	Symbols                 []symbolRecord               `json:"symbols"`
	BindDiagnostics         []diagnosticRecord           `json:"bindDiagnostics"`
}

type probeFailure struct {
	Class  string `json:"class"`
	Detail string `json:"detail"`
}

type probeReply struct {
	Response *probeResponse
	Failure  *probeFailure
}

type probeSummary struct {
	Status                    string `json:"status"`
	ErrorClass                string `json:"errorClass,omitempty"`
	ErrorStage                string `json:"errorStage,omitempty"`
	ErrorType                 string `json:"errorType,omitempty"`
	Message                   string `json:"message,omitempty"`
	ScriptKind                int    `json:"scriptKind"`
	SourceSymbolCount         int    `json:"sourceSymbolCount"`
	NodeCount                 int    `json:"nodeCount"`
	TableCount                int    `json:"tableCount"`
	SymbolRecordCount         int    `json:"symbolRecordCount"`
	DiagnosticCount           int    `json:"diagnosticCount"`
	ExternalNodeCount         int    `json:"externalNodeCount"`
	ModuleAugmentationCount   int    `json:"moduleAugmentationCount"`
	PatternAmbientModuleCount int    `json:"patternAmbientModuleCount"`
	FlowCount                 int    `json:"flowCount"`
	FlowSlotCount             int    `json:"flowSlotCount"`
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

func startProbeProcess(executable string, args []string) (*probeProcess, error) {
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
		return nil, err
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

func (p *probeProcess) readLine(timeout time.Duration) (string, *probeFailure) {
	timer := time.NewTimer(timeout)
	defer timer.Stop()
	select {
	case message, ok := <-p.lines:
		if !ok {
			return "", &probeFailure{Class: "crash", Detail: "probe closed stdout"}
		}
		if message.err != nil {
			return "", &probeFailure{Class: "crash", Detail: "read probe stdout: " + message.err.Error()}
		}
		return message.line, nil
	case <-timer.C:
		return "", &probeFailure{Class: "timeout", Detail: "probe timed out after " + timeout.String()}
	}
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
	process, err := startProbeProcess(p.executable, p.args)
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
			Class:  p.name + "_" + readFailure.Class,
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
	decoder := json.NewDecoder(strings.NewReader(line))
	decoder.DisallowUnknownFields()
	if err := decoder.Decode(&response); err != nil {
		stderr := p.reset(true)
		return probeReply{Failure: &probeFailure{
			Class:  p.name + "_protocol",
			Detail: withStderr("invalid response JSON: "+err.Error(), stderr),
		}}
	}
	var trailing any
	if err := decoder.Decode(&trailing); err != io.EOF {
		stderr := p.reset(true)
		return probeReply{Failure: &probeFailure{
			Class:  p.name + "_protocol",
			Detail: withStderr("probe response contained trailing JSON data", stderr),
		}}
	}
	if response.ID != id {
		stderr := p.reset(true)
		return probeReply{Failure: &probeFailure{
			Class:  p.name + "_protocol",
			Detail: withStderr(fmt.Sprintf("response id mismatch: got %d, want %d", response.ID, id), stderr),
		}}
	}
	if response.SchemaVersion != probeSchemaVersion {
		stderr := p.reset(true)
		return probeReply{Failure: &probeFailure{
			Class:  p.name + "_protocol",
			Detail: withStderr(fmt.Sprintf("response schema version mismatch: got %d, want %d", response.SchemaVersion, probeSchemaVersion), stderr),
		}}
	}
	if response.OK {
		if response.Nodes == nil || response.Tables == nil || response.Symbols == nil ||
			response.BindDiagnostics == nil || response.ExternalNodes == nil || response.Flows == nil {
			stderr := p.reset(true)
			return probeReply{Failure: &probeFailure{
				Class:  p.name + "_protocol",
				Detail: withStderr("successful response omitted a required array", stderr),
			}}
		}
		if !response.IsBound {
			stderr := p.reset(true)
			return probeReply{Failure: &probeFailure{
				Class:  p.name + "_protocol",
				Detail: withStderr("successful response is not marked bound", stderr),
			}}
		}
		if err := validateSnapshot(&response); err != nil {
			stderr := p.reset(true)
			return probeReply{Failure: &probeFailure{
				Class:  p.name + "_protocol",
				Detail: withStderr("invalid snapshot graph: "+err.Error(), stderr),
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
	return probeReply{
		Response: &response,
		Failure:  &probeFailure{Class: p.name + "_" + sanitizeClassPart(kind), Detail: formatProbeError(response)},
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

func summarizeProbe(reply probeReply, name string) probeSummary {
	if reply.Response != nil && reply.Response.OK {
		flowSlots := 0
		for index := range reply.Response.Nodes {
			node := reply.Response.Nodes[index]
			if node.FlowNodeSlot {
				flowSlots++
			}
			if node.EndFlowNodeSlot {
				flowSlots++
			}
			if node.ReturnFlowNodeSlot {
				flowSlots++
			}
			if node.FallthroughFlowNodeSlot {
				flowSlots++
			}
		}
		return probeSummary{
			Status:                    "ok",
			ScriptKind:                reply.Response.ScriptKind,
			SourceSymbolCount:         reply.Response.SymbolCount,
			NodeCount:                 len(reply.Response.Nodes),
			TableCount:                len(reply.Response.Tables),
			SymbolRecordCount:         len(reply.Response.Symbols),
			DiagnosticCount:           len(reply.Response.BindDiagnostics),
			ExternalNodeCount:         len(reply.Response.ExternalNodes),
			ModuleAugmentationCount:   len(reply.Response.ModuleAugmentations),
			PatternAmbientModuleCount: len(reply.Response.PatternAmbientModules),
			FlowCount:                 len(reply.Response.Flows),
			FlowSlotCount:             flowSlots,
		}
	}
	if reply.Response != nil && reply.Failure != nil {
		return probeSummary{
			Status:     "error",
			ErrorClass: reply.Failure.Class,
			ErrorStage: reply.Response.Stage,
			ErrorType:  reply.Response.ErrorType,
			Message:    reply.Response.Message,
		}
	}
	if reply.Failure != nil {
		status := "error"
		suffix := strings.TrimPrefix(reply.Failure.Class, name+"_")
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
