// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Verification-only overlay test for internal/execute/watchmanager.

package watchmanager

import (
	"encoding/json"
	"io"
	"os"
	"path/filepath"
	"sort"
	"strings"
	"testing"

	"github.com/microsoft/TypeScript/tsc/internal/fswatch"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
)

type watchbaseBoolEntry struct {
	Path      string `json:"path"`
	Recursive bool   `json:"recursive"`
}

type watchbaseDirSetOp struct {
	Path      string `json:"path"`
	Recursive bool   `json:"recursive"`
}

type watchbaseDirSetCase struct {
	Name          string             `json:"name"`
	CaseSensitive bool               `json:"caseSensitive"`
	Ops           []watchbaseDirSetOp `json:"ops"`
	Queries       []string           `json:"queries"`
}

type watchbaseDirSetResult struct {
	Name    string              `json:"name"`
	Dirs    []watchbaseBoolEntry `json:"dirs"`
	Covered []bool              `json:"covered"`
}

type watchbaseDesiredCase struct {
	Name          string              `json:"name"`
	CaseSensitive bool                `json:"caseSensitive"`
	Existing      []string            `json:"existing"`
	FoldExisting  []string            `json:"foldExisting"`
	Desired       []watchbaseBoolEntry `json:"desired"`
}

type watchbaseDesiredResult struct {
	Name     string              `json:"name"`
	Resolved []watchbaseBoolEntry `json:"resolved"`
}

type watchbaseReconcileStep struct {
	Desired []watchbaseBoolEntry `json:"desired"`
}

type watchbaseReconcileCase struct {
	Name          string                  `json:"name"`
	CaseSensitive bool                    `json:"caseSensitive"`
	Steps         []watchbaseReconcileStep `json:"steps"`
	Queries       []string                `json:"queries"`
}

type watchbaseReconcileStepResult struct {
	CreateRequests []watchbaseBoolEntry `json:"createRequests"`
	Watched        []watchbaseBoolEntry `json:"watched"`
	UnderWatch     []bool               `json:"underWatch"`
}

type watchbaseReconcileResult struct {
	Name  string                         `json:"name"`
	Steps []watchbaseReconcileStepResult `json:"steps"`
}

type watchbaseAccumulateEvent struct {
	Path string `json:"path"`
	Kind string `json:"kind"`
}

type watchbaseAccumulateOp struct {
	Op     string                    `json:"op"`
	Events []watchbaseAccumulateEvent `json:"events"`
}

type watchbaseAccumulateCase struct {
	Name string                 `json:"name"`
	Ops  []watchbaseAccumulateOp `json:"ops"`
}

type watchbaseChangedEvent struct {
	Path string `json:"path"`
	Kind string `json:"kind"`
}

type watchbaseAccumulateOpResult struct {
	Changed  []watchbaseChangedEvent `json:"changed"`
	Overflow bool                    `json:"overflow"`
}

type watchbaseAccumulateResult struct {
	Name string                       `json:"name"`
	Ops  []watchbaseAccumulateOpResult `json:"ops"`
}

type watchbaseManagerInput struct {
	DirSetCases      []watchbaseDirSetCase    `json:"dirSetCases"`
	DesiredCases     []watchbaseDesiredCase   `json:"desiredCases"`
	ReconcileCases   []watchbaseReconcileCase `json:"reconcileCases"`
	AccumulatorCases []watchbaseAccumulateCase `json:"accumulatorCases"`
	IgnorePaths      []string                 `json:"ignorePaths"`
	CanWatchDirs     []string                 `json:"canWatchDirs"`
	RootComponents   [][]string               `json:"rootComponents"`
}

type watchbaseManagerOutput struct {
	DirSetCases      []watchbaseDirSetResult    `json:"dirSetCases"`
	DesiredCases     []watchbaseDesiredResult   `json:"desiredCases"`
	ReconcileCases   []watchbaseReconcileResult `json:"reconcileCases"`
	AccumulatorCases []watchbaseAccumulateResult `json:"accumulatorCases"`
	IgnoreResults    []bool                     `json:"ignoreResults"`
	CanWatchResults  []bool                     `json:"canWatchResults"`
	RootLengths      []int                      `json:"rootLengths"`
}

func watchbaseCaseSensitivity(sensitive bool) tspath.CaseSensitivity {
	if sensitive {
		return tspath.CaseSensitive
	}
	return tspath.CaseInsensitive
}

func watchbaseSortEntries(entries []watchbaseBoolEntry) {
	sort.Slice(entries, func(i, j int) bool { return entries[i].Path < entries[j].Path })
}

func watchbaseDesiredMap(entries []watchbaseBoolEntry) map[tspath.RootedDirectoryPath]bool {
	result := make(map[tspath.RootedDirectoryPath]bool, len(entries))
	for _, entry := range entries {
		result[tspath.RootedDirectoryPathFromNormalized(entry.Path)] = entry.Recursive
	}
	return result
}

type watchbaseRecordingBackend struct {
	requests []WatchDirectoryRequest
}

func (b *watchbaseRecordingBackend) WatchDirectories(requests []WatchDirectoryRequest) ([]io.Closer, error) {
	b.requests = append(b.requests, requests...)
	closers := make([]io.Closer, len(requests))
	for i := range closers {
		closers[i] = io.NopCloser(strings.NewReader(""))
	}
	return closers, nil
}

func TestTSCSWatchbaseOracle(t *testing.T) {
	inputBytes, err := os.ReadFile(os.Getenv("TSCS_WATCHBASE_ORACLE_INPUT"))
	if err != nil {
		t.Fatal(err)
	}
	var input watchbaseManagerInput
	if err := json.Unmarshal(inputBytes, &input); err != nil {
		t.Fatal(err)
	}
	output := watchbaseManagerOutput{
		DirSetCases:      make([]watchbaseDirSetResult, 0, len(input.DirSetCases)),
		DesiredCases:     make([]watchbaseDesiredResult, 0, len(input.DesiredCases)),
		ReconcileCases:   make([]watchbaseReconcileResult, 0, len(input.ReconcileCases)),
		AccumulatorCases: make([]watchbaseAccumulateResult, 0, len(input.AccumulatorCases)),
		IgnoreResults:    make([]bool, 0, len(input.IgnorePaths)),
		CanWatchResults:  make([]bool, 0, len(input.CanWatchDirs)),
		RootLengths:      make([]int, 0, len(input.RootComponents)),
	}

	for _, testCase := range input.DirSetCases {
		set := NewDirWatchSet(watchbaseCaseSensitivity(testCase.CaseSensitive))
		for _, op := range testCase.Ops {
			set.Set(tspath.RootedDirectoryPathFromNormalized(op.Path), op.Recursive)
		}
		dirs := make([]watchbaseBoolEntry, 0)
		for dir, recursive := range set.Dirs() {
			dirs = append(dirs, watchbaseBoolEntry{Path: dir.AsString(), Recursive: recursive})
		}
		watchbaseSortEntries(dirs)
		covered := make([]bool, len(testCase.Queries))
		for i, query := range testCase.Queries {
			covered[i] = set.Covered(tspath.RootedDirectoryPathFromNormalized(query))
		}
		output.DirSetCases = append(output.DirSetCases, watchbaseDirSetResult{Name: testCase.Name, Dirs: dirs, Covered: covered})
	}

	for _, testCase := range input.DesiredCases {
		cs := watchbaseCaseSensitivity(testCase.CaseSensitive)
		existing := make(map[string]bool, len(testCase.Existing))
		for _, path := range testCase.Existing {
			existing[path] = true
		}
		manager := NewWatchManager(io.Discard, func(dir tspath.RootedDirectoryPath) bool {
			if existing[dir.AsString()] {
				return true
			}
			for _, fold := range testCase.FoldExisting {
				if strings.EqualFold(dir.AsString(), fold) {
					return true
				}
			}
			return false
		}, cs)
		resolved := manager.ResolveDesiredDirs(watchbaseDesiredMap(testCase.Desired))
		entries := make([]watchbaseBoolEntry, 0, len(resolved))
		for dir, recursive := range resolved {
			entries = append(entries, watchbaseBoolEntry{Path: dir.AsString(), Recursive: recursive})
		}
		watchbaseSortEntries(entries)
		output.DesiredCases = append(output.DesiredCases, watchbaseDesiredResult{Name: testCase.Name, Resolved: entries})
	}

	for _, testCase := range input.ReconcileCases {
		cs := watchbaseCaseSensitivity(testCase.CaseSensitive)
		manager := NewWatchManager(io.Discard, func(tspath.RootedDirectoryPath) bool { return true }, cs)
		backend := &watchbaseRecordingBackend{}
		manager.SetBackend(backend)
		result := watchbaseReconcileResult{Name: testCase.Name, Steps: make([]watchbaseReconcileStepResult, 0, len(testCase.Steps))}
		for _, step := range testCase.Steps {
			before := len(backend.requests)
			if err := manager.ReconcileWatches(watchbaseDesiredMap(step.Desired)); err != nil {
				t.Fatal(err)
			}
			requests := make([]watchbaseBoolEntry, 0, len(backend.requests)-before)
			for _, request := range backend.requests[before:] {
				requests = append(requests, watchbaseBoolEntry{Path: request.Dir.AsString(), Recursive: request.Recursive})
			}
			watchbaseSortEntries(requests)
			watched := make([]watchbaseBoolEntry, 0, len(manager.watchedDirs))
			for _, watch := range manager.watchedDirs {
				watched = append(watched, watchbaseBoolEntry{Path: watch.dir.AsString(), Recursive: watch.recursive})
			}
			watchbaseSortEntries(watched)
			underWatch := make([]bool, len(testCase.Queries))
			for i, query := range testCase.Queries {
				underWatch[i] = manager.IsPathUnderWatch(tspath.RootedPathFromNormalized(query))
			}
			result.Steps = append(result.Steps, watchbaseReconcileStepResult{
				CreateRequests: requests, Watched: watched, UnderWatch: underWatch,
			})
		}
		output.ReconcileCases = append(output.ReconcileCases, result)
	}

	for _, testCase := range input.AccumulatorCases {
		manager := NewWatchManager(io.Discard, func(tspath.RootedDirectoryPath) bool { return true }, tspath.CaseSensitive)
		result := watchbaseAccumulateResult{Name: testCase.Name, Ops: make([]watchbaseAccumulateOpResult, 0, len(testCase.Ops))}
		for _, op := range testCase.Ops {
			switch op.Op {
			case "events":
				events := make([]WatchEvent, len(op.Events))
				for i, event := range op.Events {
					kind := fswatch.EventUpdate
					if event.Kind == "delete" {
						kind = fswatch.EventDelete
					}
					events[i] = WatchEvent{Path: tspath.RootedPathFromNormalized(event.Path), Kind: kind}
				}
				manager.onWatchEvents(events, nil)
			case "overflow":
				manager.onWatchEvents(nil, fswatch.ErrOverflow)
			case "forceOverflow":
				manager.ForceOverflow()
			default:
				t.Fatalf("unknown accumulator op %q", op.Op)
			}
			changed, overflow := manager.DrainEvents()
			entries := make([]watchbaseChangedEvent, 0, len(changed))
			for path, kind := range changed {
				entries = append(entries, watchbaseChangedEvent{Path: path.AsString(), Kind: kind.String()})
			}
			sort.Slice(entries, func(i, j int) bool { return entries[i].Path < entries[j].Path })
			result.Ops = append(result.Ops, watchbaseAccumulateOpResult{Changed: entries, Overflow: overflow})
		}
		output.AccumulatorCases = append(output.AccumulatorCases, result)
	}

	for _, path := range input.IgnorePaths {
		output.IgnoreResults = append(output.IgnoreResults, ShouldIgnoreWatchPath(tspath.RootedPathFromNormalized(path)))
	}
	for _, path := range input.CanWatchDirs {
		output.CanWatchResults = append(output.CanWatchResults, CanWatchDirectory(tspath.RootedDirectoryPathFromNormalized(path)))
	}
	for _, components := range input.RootComponents {
		output.RootLengths = append(output.RootLengths, PerceivedOsRootLengthForWatching(components))
	}

	data, err := json.Marshal(output)
	if err != nil {
		t.Fatal(err)
	}
	if err := os.WriteFile(filepath.Join(os.Getenv("TSCS_WATCHBASE_ORACLE_DIR"), "watchmanager.json"), data, 0o644); err != nil {
		t.Fatal(err)
	}
}
