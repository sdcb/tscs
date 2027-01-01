// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Verification-only overlay test for internal/fswatch/event.go.

package fswatch

import (
	"encoding/json"
	"os"
	"path/filepath"
	"sort"
	"testing"
)

type watchbaseEventOp struct {
	Op      string `json:"op"`
	Path    string `json:"path"`
	Seq     uint64 `json:"seq"`
	Message string `json:"message"`
}

type watchbaseEventCase struct {
	Name     string            `json:"name"`
	Ops      []watchbaseEventOp `json:"ops"`
	DrainFor []uint64          `json:"drainFor"`
}

type watchbaseEventSnapshot struct {
	Path              string `json:"path"`
	Kind              string `json:"kind"`
	IncludedWatchRoot bool   `json:"includedWatchRoot"`
}

type watchbaseEventCaseResult struct {
	Name            string                    `json:"name"`
	Size            int                       `json:"size"`
	Sequence        uint64                    `json:"sequence"`
	HasError        bool                      `json:"hasError"`
	Error           string                    `json:"error"`
	Events          []watchbaseEventSnapshot  `json:"events"`
	DrainedEvents   []watchbaseEventSnapshot  `json:"drainedEvents"`
	DrainedError    string                    `json:"drainedError"`
	Sequences       [][]watchbaseEventSnapshot `json:"sequences"`
	AfterSize       int                       `json:"afterSize"`
	AfterHasError   bool                      `json:"afterHasError"`
	AfterError      string                    `json:"afterError"`
	AfterEvents     []watchbaseEventSnapshot  `json:"afterEvents"`
}

type watchbaseEventInput struct {
	EventCases    []watchbaseEventCase    `json:"eventCases"`
	PathRuleCases []watchbasePathRuleCase `json:"pathRuleCases"`
}

type watchbaseEventOutput struct {
	EventCases      []watchbaseEventCaseResult `json:"eventCases"`
	PathRuleResults []watchbasePathRuleResult `json:"pathRuleResults"`
}

type watchbasePathRuleCase struct {
	Name   string `json:"name"`
	Dir    string `json:"dir"`
	Path   string `json:"path"`
	From   string `json:"from"`
	To     string `json:"to"`
	Root   string `json:"root"`
	Suffix string `json:"suffix"`
}

type watchbasePathRuleResult struct {
	Name               string `json:"name"`
	InDirectoryOrSelf  bool   `json:"inDirectoryOrSelf"`
	DirectChild        bool   `json:"directChild"`
	Rebased            string `json:"rebased"`
	Joined             string `json:"joined"`
}

func watchbaseSnapshotEvents(events []Event) []watchbaseEventSnapshot {
	result := make([]watchbaseEventSnapshot, 0, len(events))
	for _, event := range events {
		result = append(result, watchbaseEventSnapshot{
			Path:              event.Path,
			Kind:              event.Kind.String(),
			IncludedWatchRoot: event.includedWatchRoot,
		})
	}
	sort.Slice(result, func(i, j int) bool {
		if result[i].Path != result[j].Path {
			return result[i].Path < result[j].Path
		}
		if result[i].Kind != result[j].Kind {
			return result[i].Kind < result[j].Kind
		}
		return !result[i].IncludedWatchRoot && result[j].IncludedWatchRoot
	})
	return result
}

func watchbaseErrorString(err error) string {
	if err == nil {
		return ""
	}
	return err.Error()
}

func TestTSCSWatchbaseOracle(t *testing.T) {
	inputPath := os.Getenv("TSCS_WATCHBASE_ORACLE_INPUT")
	outputDir := os.Getenv("TSCS_WATCHBASE_ORACLE_DIR")
	inputBytes, err := os.ReadFile(inputPath)
	if err != nil {
		t.Fatal(err)
	}
	var input watchbaseEventInput
	if err := json.Unmarshal(inputBytes, &input); err != nil {
		t.Fatal(err)
	}
	output := watchbaseEventOutput{EventCases: make([]watchbaseEventCaseResult, 0, len(input.EventCases))}
	for _, testCase := range input.EventCases {
		var events eventList
		for _, op := range testCase.Ops {
			switch op.Op {
			case "create":
				events.create(op.Path)
			case "createAt":
				events.createAt(op.Path, op.Seq)
			case "update":
				events.update(op.Path)
			case "updateAt":
				events.updateAt(op.Path, op.Seq)
			case "updateWatchRootAt":
				events.updateWatchRootAt(op.Path, op.Seq)
			case "remove":
				events.remove(op.Path)
			case "removeAt":
				events.removeAt(op.Path, op.Seq)
			case "removeWatchRootAt":
				events.removeWatchRootAt(op.Path, op.Seq)
			case "setError":
				events.setError(&watchbaseTestError{message: op.Message})
			default:
				t.Fatalf("unknown event op %q", op.Op)
			}
		}

		result := watchbaseEventCaseResult{
			Name:          testCase.Name,
			Size:          events.size(),
			Sequence:      events.sequence(),
			HasError:      events.hasError(),
			Error:         watchbaseErrorString(events.getError()),
			Events:        watchbaseSnapshotEvents(events.getEvents()),
			DrainedEvents: []watchbaseEventSnapshot{},
			Sequences:     [][]watchbaseEventSnapshot{},
		}
		if len(testCase.DrainFor) > 0 {
			drained, drainErr := events.drainForSequences(testCase.DrainFor)
			result.DrainedError = watchbaseErrorString(drainErr)
			result.Sequences = make([][]watchbaseEventSnapshot, len(drained))
			for i, group := range drained {
				result.Sequences[i] = watchbaseSnapshotEvents(group)
			}
		} else {
			drained, drainErr := events.drain()
			result.DrainedError = watchbaseErrorString(drainErr)
			result.DrainedEvents = watchbaseSnapshotEvents(drained)
		}
		result.AfterSize = events.size()
		result.AfterHasError = events.hasError()
		result.AfterError = watchbaseErrorString(events.getError())
		result.AfterEvents = watchbaseSnapshotEvents(events.getEvents())
		output.EventCases = append(output.EventCases, result)
	}
	output.PathRuleResults = make([]watchbasePathRuleResult, 0, len(input.PathRuleCases))
	for _, testCase := range input.PathRuleCases {
		output.PathRuleResults = append(output.PathRuleResults, watchbasePathRuleResult{
			Name:              testCase.Name,
			InDirectoryOrSelf: isInDirectoryOrSelf(testCase.Dir, testCase.Path),
			DirectChild:       isDirectChild(testCase.Dir, testCase.Path),
			Rebased:           rebasePath(testCase.Path, testCase.From, testCase.To),
			Joined:            joinPathSuffix(testCase.Root, testCase.Suffix),
		})
	}
	data, err := json.Marshal(output)
	if err != nil {
		t.Fatal(err)
	}
	if err := os.WriteFile(filepath.Join(outputDir, "fswatch.json"), data, 0o644); err != nil {
		t.Fatal(err)
	}
}

type watchbaseTestError struct {
	message string
}

func (e *watchbaseTestError) Error() string { return e.message }
