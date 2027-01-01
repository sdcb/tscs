// Derived from microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7), internal/module.
// Apache-2.0 modifications: offline Go oracle for package-resolution
// differential verification over an in-memory VFS.

package main

import (
	"bufio"
	"encoding/base64"
	"encoding/json"
	"fmt"
	"os"
	"runtime"
	"sort"
	"strconv"
	"strings"
	"time"

	"github.com/microsoft/TypeScript/tsc/internal/collections"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/module"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
	"github.com/microsoft/TypeScript/tsc/internal/vfs"
)

type pathMapping struct {
	Key    string   "json:\"key\""
	Values []string "json:\"values\""
}

type request struct {
	ModuleName       string            "json:\"moduleName\""
	ContainingFile   string            "json:\"containingFile\""
	ResolutionMode   string            "json:\"resolutionMode\""
	ModuleResolution string            "json:\"moduleResolution\""
	Trace            bool              "json:\"trace\""
	Files            map[string]string "json:\"files\""
	Directories      []string          "json:\"directories\""
	TypeRoots        []string          "json:\"typeRoots\""
	RootDirs         []string          "json:\"rootDirs\""
	Paths            []pathMapping     "json:\"paths\""
	PathsBasePath    string            "json:\"pathsBasePath\""
	ConfigFilePath   string            "json:\"configFilePath\""
	TypingsLocation  string            "json:\"typingsLocation\""
	ProjectName      string            "json:\"projectName\""
}

type memoryFS struct {
	files map[string]string
	dirs  map[string]struct{}
}

func newMemoryFS(req *request) *memoryFS {
	fs := &memoryFS{
		files: make(map[string]string),
		dirs:  map[string]struct{}{"/": {}},
	}
	for filePath, contents := range req.Files {
		normalized := tspath.RootedFilePathFromAbsolute(filePath).AsString()
		fs.files[normalized] = contents
		fs.addParents(normalized)
	}
	for _, directory := range req.Directories {
		normalized := tspath.RootedDirectoryPathFromAbsolute(directory).AsString()
		fs.addParents(normalized)
		fs.dirs[normalized] = struct{}{}
	}
	return fs
}

func (fs *memoryFS) addParents(normalizedPath string) {
	current := tspath.GetDirectoryPath(normalizedPath)
	for current != "" {
		normalized := tspath.RootedDirectoryPathFromAbsolute(current).AsString()
		if _, exists := fs.dirs[normalized]; exists {
			break
		}
		fs.dirs[normalized] = struct{}{}
		if normalized == "/" {
			break
		}
		next := tspath.GetDirectoryPath(normalized)
		if next == normalized {
			break
		}
		current = next
	}
}

func (fs *memoryFS) CaseSensitivity() tspath.CaseSensitivity {
	return tspath.CaseSensitive
}

func (fs *memoryFS) FileExists(filePath tspath.RootedFilePath) bool {
	_, ok := fs.files[tspath.RootedFilePathFromAbsolute(filePath.AsString()).AsString()]
	return ok
}

func (fs *memoryFS) ReadFile(filePath tspath.RootedFilePath) (string, bool) {
	contents, ok := fs.files[tspath.RootedFilePathFromAbsolute(filePath.AsString()).AsString()]
	return contents, ok
}

func (fs *memoryFS) WriteFile(filePath tspath.RootedFilePath, data string) error {
	normalized := tspath.RootedFilePathFromAbsolute(filePath.AsString()).AsString()
	fs.files[normalized] = data
	fs.addParents(normalized)
	return nil
}

func (fs *memoryFS) AppendFile(filePath tspath.RootedFilePath, data string) error {
	normalized := tspath.RootedFilePathFromAbsolute(filePath.AsString()).AsString()
	fs.files[normalized] += data
	fs.addParents(normalized)
	return nil
}

func (fs *memoryFS) Remove(path tspath.RootedPath) error {
	normalized := tspath.RootedPathFromAbsolute(path.AsString()).AsString()
	delete(fs.files, normalized)
	delete(fs.dirs, normalized)
	return nil
}

func (fs *memoryFS) Chtimes(path tspath.RootedPath, aTime time.Time, mTime time.Time) error {
	return nil
}

func (fs *memoryFS) DirectoryExists(path tspath.RootedDirectoryPath) bool {
	_, ok := fs.dirs[tspath.RootedDirectoryPathFromAbsolute(path.AsString()).AsString()]
	return ok
}

func (fs *memoryFS) GetAccessibleEntries(path tspath.RootedDirectoryPath) vfs.Entries {
	directory := tspath.RootedDirectoryPathFromAbsolute(path.AsString()).AsString()
	prefix := directory + "/"
	if directory == "/" {
		prefix = "/"
	}
	fileNames := make(map[string]struct{})
	dirNames := make(map[string]struct{})
	addEntry := func(key string, target map[string]struct{}) {
		if !strings.HasPrefix(key, prefix) {
			return
		}
		rest := key[len(prefix):]
		if rest == "" {
			return
		}
		if slash := strings.IndexByte(rest, '/'); slash >= 0 {
			rest = rest[:slash]
		}
		target[rest] = struct{}{}
	}
	for filePath := range fs.files {
		addEntry(filePath, fileNames)
	}
	for child := range fs.dirs {
		if child != directory {
			addEntry(child, dirNames)
		}
	}
	files := make([]string, 0, len(fileNames))
	for name := range fileNames {
		files = append(files, name)
	}
	directories := make([]string, 0, len(dirNames))
	for name := range dirNames {
		directories = append(directories, name)
	}
	sort.Strings(files)
	sort.Strings(directories)
	return vfs.Entries{Files: files, Directories: directories}
}

func (fs *memoryFS) Stat(path tspath.RootedPath) vfs.FileInfo {
	return nil
}

func (fs *memoryFS) Realpath(path tspath.RootedPath) tspath.RootedPath {
	return tspath.RootedPathFromAbsolute(path.AsString())
}

type memoryHost struct {
	fs  *memoryFS
	cwd tspath.RootedDirectoryPath
}

func (host *memoryHost) FS() vfs.FS {
	return host.fs
}

func (host *memoryHost) GetCurrentDirectory() tspath.RootedDirectoryPath {
	return host.cwd
}

func parseModuleResolution(value string) core.ModuleResolutionKind {
	switch value {
	case "Node16":
		return core.ModuleResolutionKindNode16
	case "NodeNext":
		return core.ModuleResolutionKindNodeNext
	case "Bundler":
		return core.ModuleResolutionKindBundler
	default:
		panic("unknown module resolution: " + value)
	}
}

func parseResolutionMode(value string) core.ModuleKind {
	switch value {
	case "ESNext":
		return core.ModuleKindESNext
	case "CommonJS":
		return core.ModuleKindCommonJS
	case "None":
		return core.ModuleKindNone
	default:
		panic("unknown resolution mode: " + value)
	}
}

func main() {
	in := bufio.NewScanner(os.Stdin)
	in.Buffer(make([]byte, 4096), 16<<20)
	out := bufio.NewWriter(os.Stdout)
	defer out.Flush()

	fmt.Fprintf(out, "PR1\t%s\n", runtime.Version())
	if err := out.Flush(); err != nil {
		fmt.Fprintln(os.Stderr, err)
		os.Exit(1)
	}

	for in.Scan() {
		payload, err := base64.StdEncoding.DecodeString(in.Text())
		if err != nil {
			fmt.Fprintln(os.Stderr, "invalid request:", err)
			os.Exit(1)
		}
		var req request
		if err := json.Unmarshal(payload, &req); err != nil {
			fmt.Fprintln(os.Stderr, "invalid request JSON:", err)
			os.Exit(1)
		}
		summary := summarize(&req)
		fmt.Fprintln(out, base64.StdEncoding.EncodeToString([]byte(summary)))
		if err := out.Flush(); err != nil {
			fmt.Fprintln(os.Stderr, err)
			os.Exit(1)
		}
	}
	if err := in.Err(); err != nil {
		fmt.Fprintln(os.Stderr, err)
		os.Exit(1)
	}
}

func summarize(req *request) (summary string) {
	defer func() {
		if recover() != nil {
			summary = "PANIC;"
		}
	}()

	fs := newMemoryFS(req)
	options := &core.CompilerOptions{
		ModuleResolution: parseModuleResolution(req.ModuleResolution),
		TraceResolution:  core.TSTrue,
	}
	if !req.Trace {
		options.TraceResolution = core.TSUnknown
	}
	if req.ConfigFilePath != "" {
		options.ConfigFilePath = tspath.RootedFilePathFromAbsolute(req.ConfigFilePath)
	}
	if req.PathsBasePath != "" {
		options.PathsBasePath = tspath.RootedDirectoryPathFromAbsolute(req.PathsBasePath)
	}
	if len(req.TypeRoots) > 0 {
		options.TypeRoots = make([]tspath.RootedDirectoryPath, len(req.TypeRoots))
		for i, root := range req.TypeRoots {
			options.TypeRoots[i] = tspath.RootedDirectoryPathFromAbsolute(root)
		}
	}
	if len(req.RootDirs) > 0 {
		options.RootDirs = make([]tspath.RootedDirectoryPath, len(req.RootDirs))
		for i, root := range req.RootDirs {
			options.RootDirs[i] = tspath.RootedDirectoryPathFromAbsolute(root)
		}
	}
	if len(req.Paths) > 0 {
		paths := collections.NewOrderedMapWithSizeHint[string, []string](len(req.Paths))
		for _, mapping := range req.Paths {
			paths.Set(mapping.Key, mapping.Values)
		}
		options.Paths = paths
	}

	containingFile := tspath.RootedFilePathFromAbsolute(req.ContainingFile)
	opts := module.ResolverOptions{
		Host:            &memoryHost{fs: fs, cwd: containingFile.Directory()},
		CompilerOptions: options,
		ProjectName:     req.ProjectName,
	}
	if req.TypingsLocation != "" {
		opts.TypingsLocation = tspath.RootedDirectoryPathFromAbsolute(req.TypingsLocation)
	}
	resolver := module.NewResolver(opts)
	result, traces, err := resolver.ResolveModuleName(
		req.ModuleName,
		containingFile,
		parseResolutionMode(req.ResolutionMode),
		nil,
	)
	if err != nil {
		return "E;"
	}

	var b strings.Builder
	if result == nil || !result.IsResolved() {
		b.WriteString("U")
	} else {
		b.WriteString("R|")
		writeB64(&b, result.ResolvedFileName.AsString())
		b.WriteByte('|')
		writeB64(&b, result.OriginalPath.AsString())
		b.WriteByte('|')
		writeB64(&b, result.ResolvedPath.AsString())
		b.WriteByte('|')
		writeB64(&b, result.Extension)
		b.WriteByte('|')
		writeBit(&b, result.ResolvedUsingTsExtension)
		writeBit(&b, result.ResolvedUsingExtraExtensions)
		writeBit(&b, result.IsExternalLibraryImport)
		b.WriteByte('|')
		writeB64(&b, result.PackageId.Name)
		b.WriteByte('|')
		writeB64(&b, result.PackageId.SubModuleName)
		b.WriteByte('|')
		writeB64(&b, result.PackageId.Version)
		b.WriteByte('|')
		writeB64(&b, result.PackageId.PeerDependencies)
		b.WriteByte('|')
		writeB64(&b, result.AlternateResult.AsString())
	}
	b.WriteString("|T|")
	b.WriteString(strconv.Itoa(len(traces)))
	b.WriteByte(':')
	for _, trace := range traces {
		if trace.Message != nil {
			b.WriteString(strconv.Itoa(int(trace.Message.Code())))
		} else {
			b.WriteString("0")
		}
		b.WriteByte(':')
		b.WriteString(strconv.Itoa(len(trace.Args)))
		b.WriteByte(';')
	}
	return b.String()
}

func writeB64(b *strings.Builder, value string) {
	b.WriteString(base64.StdEncoding.EncodeToString([]byte(value)))
}

func writeBit(b *strings.Builder, value bool) {
	if value {
		b.WriteByte('1')
	} else {
		b.WriteByte('0')
	}
}
