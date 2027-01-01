// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Verification-only overlay test for internal/project/watch.go and watch URI
// conversion used by relative watch patterns.

package project

import (
	"encoding/json"
	"os"
	"path/filepath"
	"sort"
	"testing"

	"github.com/microsoft/TypeScript/tsc/internal/collections"
	"github.com/microsoft/TypeScript/tsc/internal/ls/lsconv"
	"github.com/microsoft/TypeScript/tsc/internal/lsp/lsproto"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
)

type watchbaseMapperCase struct {
	Name          string   `json:"name"`
	CaseSensitive bool     `json:"caseSensitive"`
	Workspace     string   `json:"workspace"`
	Lib           string   `json:"lib"`
	Project       string   `json:"project"`
	Files         []string `json:"files"`
}

type watchbasePatternsResult struct {
	Name              string   `json:"name"`
	Patterns          []string `json:"patterns"`
	DirectoriesOutside []string `json:"directoriesOutside"`
	Ignored           []string `json:"ignored"`
}

type watchbaseTypingsCase struct {
	Name            string   `json:"name"`
	CaseSensitive   bool     `json:"caseSensitive"`
	TypingsLocation string   `json:"typingsLocation"`
	Workspace       string   `json:"workspace"`
	Files           []string `json:"files"`
}

type watchbaseWatchedFilesCase struct {
	Name              string   `json:"name"`
	CaseSensitive     bool     `json:"caseSensitive"`
	RelativeCapability bool    `json:"relativeCapability"`
	Kind              uint32   `json:"kind"`
	Workspace         string   `json:"workspace"`
	Files             []string `json:"files"`
}

type watchbaseWatchedFilesResult struct {
	Name              string   `json:"name"`
	WorkspaceWatchers []string `json:"workspaceWatchers"`
	OutsideWatchers   []string `json:"outsideWatchers"`
	Ignored           []string `json:"ignored"`
}

type watchbaseRecursiveWatcherCase struct {
	Name      string `json:"name"`
	Directory string `json:"directory"`
	Relative  bool   `json:"relative"`
	Kind      uint32 `json:"kind"`
}

type watchbaseRecursiveWatcherResult struct {
	Name     string `json:"name"`
	Pattern  string `json:"pattern"`
	BaseURI  string `json:"baseUri"`
	Relative bool   `json:"relative"`
	Kind     uint32 `json:"kind"`
}

type watchbaseWatcherSpec struct {
	Pattern         string `json:"pattern"`
	Relative        bool   `json:"relative"`
	RelativeBase    string `json:"relativeBase"`
	RelativePattern string `json:"relativePattern"`
	Kind            uint32 `json:"kind"`
	KindSet         bool   `json:"kindSet"`
}

type watchbaseRegistryOp struct {
	Op        string `json:"op"`
	Index     int    `json:"index"`
	WatcherID string `json:"watcherId"`
}

type watchbaseRegistryResult struct {
	Op      string `json:"op"`
	Bool    bool   `json:"bool"`
	ID      string `json:"id"`
	Removed bool   `json:"removed"`
}

type watchbaseUriResult struct {
	Path string `json:"path"`
	URI  string `json:"uri"`
}

type watchbaseProjectInput struct {
	MapperCases           []watchbaseMapperCase           `json:"mapperCases"`
	TypingsCases          []watchbaseTypingsCase          `json:"typingsCases"`
	WatchedFilesCases     []watchbaseWatchedFilesCase     `json:"watchedFilesCases"`
	RecursiveWatcherCases []watchbaseRecursiveWatcherCase `json:"recursiveWatcherCases"`
	RegistryWatchers      []watchbaseWatcherSpec          `json:"registryWatchers"`
	RegistryOps           []watchbaseRegistryOp           `json:"registryOps"`
	UriPaths              []string                        `json:"uriPaths"`
}

type watchbaseProjectOutput struct {
	MapperCases           []watchbasePatternsResult       `json:"mapperCases"`
	TypingsCases          []watchbasePatternsResult       `json:"typingsCases"`
	WatchedFilesCases     []watchbaseWatchedFilesResult   `json:"watchedFilesCases"`
	RecursiveWatcherCases []watchbaseRecursiveWatcherResult `json:"recursiveWatcherCases"`
	RegistryResults       []watchbaseRegistryResult      `json:"registryResults"`
	UriResults            []watchbaseUriResult           `json:"uriResults"`
}

func watchbaseCS(sensitive bool) tspath.CaseSensitivity {
	if sensitive {
		return tspath.CaseSensitive
	}
	return tspath.CaseInsensitive
}

func watchbaseSortedStrings(values []string) []string {
	result := append([]string(nil), values...)
	sort.Strings(result)
	return result
}

func watchbaseSortedRooted(values []tspath.RootedDirectoryPath) []string {
	result := make([]string, len(values))
	for i, value := range values {
		result[i] = value.AsString()
	}
	sort.Strings(result)
	return result
}

func watchbaseIgnoredKeys(values map[tspath.RootedDirectoryPath]struct{}) []string {
	result := make([]string, 0, len(values))
	for value := range values {
		result = append(result, value.AsString())
	}
	sort.Strings(result)
	return result
}

func watchbaseMakePatternsResult(name string, value PatternsAndIgnored) watchbasePatternsResult {
	return watchbasePatternsResult{
		Name:               name,
		Patterns:           watchbaseSortedStrings(value.patternsInsideWorkspace),
		DirectoriesOutside: watchbaseSortedRooted(value.directoriesOutsideWorkspace),
		Ignored:            watchbaseIgnoredKeys(value.ignored),
	}
}

func TestTSCSWatchbaseOracle(t *testing.T) {
	inputBytes, err := os.ReadFile(os.Getenv("TSCS_WATCHBASE_ORACLE_INPUT"))
	if err != nil {
		t.Fatal(err)
	}
	var input watchbaseProjectInput
	if err := json.Unmarshal(inputBytes, &input); err != nil {
		t.Fatal(err)
	}
	output := watchbaseProjectOutput{
		MapperCases:           make([]watchbasePatternsResult, 0, len(input.MapperCases)),
		TypingsCases:          make([]watchbasePatternsResult, 0, len(input.TypingsCases)),
		WatchedFilesCases:     make([]watchbaseWatchedFilesResult, 0, len(input.WatchedFilesCases)),
		RecursiveWatcherCases: make([]watchbaseRecursiveWatcherResult, 0, len(input.RecursiveWatcherCases)),
		RegistryResults:       make([]watchbaseRegistryResult, 0, len(input.RegistryOps)),
		UriResults:            make([]watchbaseUriResult, 0, len(input.UriPaths)),
	}

	for _, testCase := range input.MapperCases {
		cs := watchbaseCS(testCase.CaseSensitive)
		var files collections.SyncMap[tspath.PathKey, tspath.RootedFilePath]
		for _, file := range testCase.Files {
			rooted := tspath.RootedFilePathFromNormalized(file)
			files.Store(cs.PathKey(tspath.RootedPath(rooted)), rooted)
		}
		mapper := createResolutionLookupGlobMapper(
			tspath.RootedDirectoryPathFromNormalized(testCase.Workspace),
			tspath.RootedDirectoryPathFromNormalized(testCase.Lib),
			tspath.RootedDirectoryPathFromNormalized(testCase.Project),
			cs,
		)
		output.MapperCases = append(output.MapperCases, watchbaseMakePatternsResult(testCase.Name, mapper(&files)))
	}

	for _, testCase := range input.TypingsCases {
		files := make([]tspath.RootedPath, len(testCase.Files))
		for i, file := range testCase.Files {
			files[i] = tspath.RootedPathFromNormalized(file)
		}
		result := getTypingsLocationsGlobs(
			files,
			tspath.RootedDirectoryPathFromNormalized(testCase.TypingsLocation),
			tspath.RootedDirectoryPathFromNormalized(testCase.Workspace),
			watchbaseCS(testCase.CaseSensitive),
		)
		output.TypingsCases = append(output.TypingsCases, watchbaseMakePatternsResult(testCase.Name, result))
	}

	for _, testCase := range input.WatchedFilesCases {
		files := make([]tspath.RootedFilePath, len(testCase.Files))
		for i, file := range testCase.Files {
			files[i] = tspath.RootedFilePathFromNormalized(file)
		}
		watched := NewWatchedFilesForPaths(
			testCase.Name,
			lsproto.WatchKind(testCase.Kind),
			testCase.RelativeCapability,
			tspath.RootedDirectoryPathFromNormalized(testCase.Workspace),
			watchbaseCS(testCase.CaseSensitive),
		).Clone(files)
		watchers := watched.Watchers()
		workspace := make([]string, len(watchers.WorkspaceWatchers))
		for i, watcher := range watchers.WorkspaceWatchers {
			workspace[i] = fileSystemWatcherGlobString(watcher)
		}
		outside := make([]string, len(watchers.OutsideWorkspaceWatchers))
		for i, watcher := range watchers.OutsideWorkspaceWatchers {
			outside[i] = fileSystemWatcherGlobString(watcher)
		}
		ignored := make([]string, 0, len(watchers.IgnoredPaths))
		for ignoredPath := range watchers.IgnoredPaths {
			ignored = append(ignored, ignoredPath.AsString())
		}
		sort.Strings(ignored)
		output.WatchedFilesCases = append(output.WatchedFilesCases, watchbaseWatchedFilesResult{
			Name: testCase.Name, WorkspaceWatchers: workspace, OutsideWatchers: outside, Ignored: ignored,
		})
	}

	for _, testCase := range input.RecursiveWatcherCases {
		watcher := newRecursiveDirectoryWatcher(
			tspath.RootedDirectoryPathFromNormalized(testCase.Directory),
			lsproto.WatchKind(testCase.Kind),
			testCase.Relative,
		)
		result := watchbaseRecursiveWatcherResult{
			Name: testCase.Name, Pattern: fileSystemWatcherGlobString(watcher), Relative: testCase.Relative, Kind: testCase.Kind,
		}
		if watcher.GlobPattern.RelativePattern != nil && watcher.GlobPattern.RelativePattern.BaseUri.URI != nil {
			result.BaseURI = string(*watcher.GlobPattern.RelativePattern.BaseUri.URI)
		}
		output.RecursiveWatcherCases = append(output.RecursiveWatcherCases, result)
	}

	watchers := make([]*lsproto.FileSystemWatcher, len(input.RegistryWatchers))
	for i, spec := range input.RegistryWatchers {
		watcher := &lsproto.FileSystemWatcher{}
		if spec.Relative {
			base := lsproto.URI(spec.RelativeBase)
			watcher.GlobPattern.RelativePattern = &lsproto.RelativePattern{
				BaseUri: lsproto.WorkspaceFolderOrURI{URI: &base},
				Pattern: spec.RelativePattern,
			}
		} else {
			pattern := spec.Pattern
			watcher.GlobPattern.Pattern = &pattern
		}
		if spec.KindSet {
			kind := lsproto.WatchKind(spec.Kind)
			watcher.Kind = &kind
		}
		watchers[i] = watcher
	}
	registry := newWatchRegistry()
	for _, op := range input.RegistryOps {
		entry := watchbaseRegistryResult{Op: op.Op}
		switch op.Op {
		case "acquire":
			entry.Bool = registry.Acquire(watchers[op.Index], WatcherID(op.WatcherID))
		case "release":
			var releasedID WatcherID
			releasedID, entry.Removed = registry.Release(watchers[op.Index])
			entry.ID = string(releasedID)
		case "markPending":
			registry.MarkPending(WatcherID(op.WatcherID))
		case "clearPending":
			registry.ClearPending(WatcherID(op.WatcherID))
		case "isPending":
			entry.Bool = registry.IsPending(WatcherID(op.WatcherID))
		default:
			t.Fatalf("unknown registry op %q", op.Op)
		}
		output.RegistryResults = append(output.RegistryResults, entry)
	}

	for _, path := range input.UriPaths {
		fileName := tspath.RootedFilePathFromNormalized(path)
		output.UriResults = append(output.UriResults, watchbaseUriResult{Path: path, URI: string(lsconv.FileNameToDocumentURI(fileName))})
	}

	data, err := json.Marshal(output)
	if err != nil {
		t.Fatal(err)
	}
	if err := os.WriteFile(filepath.Join(os.Getenv("TSCS_WATCHBASE_ORACLE_DIR"), "project.json"), data, 0o644); err != nil {
		t.Fatal(err)
	}
}
