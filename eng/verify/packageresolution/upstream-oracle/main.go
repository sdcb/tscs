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
	"github.com/microsoft/TypeScript/tsc/internal/packagejson"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
	"github.com/microsoft/TypeScript/tsc/internal/vfs"
)

type pathMapping struct {
	Key    string   "json:\"key\""
	Values []string "json:\"values\""
}

type request struct {
	Operation        string            "json:\"operation\""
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
	AutoTypes        []string          "json:\"autoTypes\""
	BaseDirectory    string            "json:\"baseDirectory\""
	TargetDirectory  string            "json:\"targetDirectory\""
	EnableDirectorySearch bool         "json:\"enableDirectorySearch\""
	RealPaths        map[string]string "json:\"realPaths\""
}

type memoryFS struct {
	files     map[string]string
	dirs      map[string]struct{}
	realPaths map[string]string
}

func newMemoryFS(req *request) *memoryFS {
	fs := &memoryFS{
		files:     make(map[string]string),
		dirs:      map[string]struct{}{"/": {}},
		realPaths: make(map[string]string),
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
	for filePath, realPath := range req.RealPaths {
		fs.realPaths[tspath.RootedPathFromAbsolute(filePath).AsString()] =
			tspath.RootedPathFromAbsolute(realPath).AsString()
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
	normalized := tspath.RootedPathFromAbsolute(path.AsString()).AsString()
	if realPath, ok := fs.realPaths[normalized]; ok {
		return tspath.RootedPathFromAbsolute(realPath)
	}
	return tspath.RootedPathFromAbsolute(normalized)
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
	if req.TypeRoots != nil {
		options.TypeRoots = make([]tspath.RootedDirectoryPath, len(req.TypeRoots))
		for i, root := range req.TypeRoots {
			options.TypeRoots[i] = tspath.RootedDirectoryPathFromAbsolute(root)
		}
	}
	if req.RootDirs != nil {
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
	mode := parseResolutionMode(req.ResolutionMode)
	switch req.Operation {
	case "typeReference":
		directive, traces := resolver.ResolveTypeReferenceDirective(
			req.ModuleName,
			containingFile,
			mode,
			nil,
		)
		return canonicalTypeReferenceSummary(directive, traces)
	case "packageDirectory":
		return canonicalModuleSummary(
			resolver.ResolvePackageDirectory(req.ModuleName, containingFile, mode, nil),
			nil,
		)
	case "resolveConfig":
		return canonicalModuleSummary(module.ResolveConfig(req.ModuleName, containingFile, fs), nil)
	case "automaticTypeDirectives":
		if req.AutoTypes != nil {
			options.Types = req.AutoTypes
		}
		baseDirectory := containingFile.Directory()
		if req.BaseDirectory != "" {
			baseDirectory = tspath.RootedDirectoryPathFromAbsolute(req.BaseDirectory)
		}
		names := module.GetAutomaticTypeDirectiveNames(options, baseDirectory, fs)
		return canonicalNamesSummary(names)
	case "packageScope":
		scope := resolver.GetPackageScopeForPath(
			tspath.RootedDirectoryPathFromAbsolute(req.TargetDirectory),
		)
		return canonicalScopeSummary(scope)
	case "entrypoints":
		scope := resolver.GetPackageScopeForPath(
			tspath.RootedDirectoryPathFromAbsolute(req.TargetDirectory),
		)
		if scope == nil {
			return "PANIC;"
		}
		entrypoints := resolver.GetEntrypointsFromPackageJsonInfo(
			scope,
			req.ModuleName,
			req.EnableDirectorySearch,
		)
		return canonicalEntrypointsSummary(entrypoints)
	default:
		result, traces, err := resolver.ResolveModuleName(
			req.ModuleName,
			containingFile,
			mode,
			nil,
		)
		if err != nil {
			return "E;"
		}
		return canonicalModuleSummary(result, traces)
	}
}

func canonicalModuleSummary(result *module.ResolvedModule, traces []module.DiagAndArgs) string {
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
	appendTraceSummary(&b, traces)
	return b.String()
}

func canonicalTypeReferenceSummary(
	result *module.ResolvedTypeReferenceDirective,
	traces []module.DiagAndArgs,
) string {
	var b strings.Builder
	if result == nil || !result.IsResolved() {
		b.WriteString("T|0")
	} else {
		b.WriteString("T|1|")
		writeB64(&b, result.ResolvedFileName.AsString())
		b.WriteByte('|')
		writeB64(&b, result.OriginalPath.AsString())
		b.WriteByte('|')
		writeB64(&b, result.ResolvedPath.AsString())
		b.WriteByte('|')
		writeBit(&b, result.Primary)
		writeBit(&b, result.IsExternalLibraryImport)
		b.WriteByte('|')
		writeB64(&b, result.PackageId.Name)
		b.WriteByte('|')
		writeB64(&b, result.PackageId.SubModuleName)
		b.WriteByte('|')
		writeB64(&b, result.PackageId.Version)
		b.WriteByte('|')
		writeB64(&b, result.PackageId.PeerDependencies)
	}
	appendTraceSummary(&b, traces)
	return b.String()
}

func canonicalNamesSummary(names []string) string {
	var b strings.Builder
	b.WriteString("A|")
	b.WriteString(strconv.Itoa(len(names)))
	for _, name := range names {
		b.WriteByte('|')
		writeB64(&b, name)
	}
	return b.String()
}

func canonicalScopeSummary(scope *packagejson.InfoCacheEntry) string {
	if scope == nil {
		return "S|0"
	}
	var b strings.Builder
	b.WriteString("S|1|")
	writeB64(&b, scope.PackageDirectory.String())
	b.WriteByte('|')
	writeBit(&b, scope.DirectoryExists)
	b.WriteByte('|')
	writeBit(&b, scope.Contents != nil && scope.Contents.Parseable)
	b.WriteByte('|')
	if scope.Contents != nil {
		writeB64(&b, scope.Contents.Name.Value)
	} else {
		writeB64(&b, "")
	}
	b.WriteByte('|')
	if scope.Contents != nil {
		writeB64(&b, scope.Contents.Types.Value)
	} else {
		writeB64(&b, "")
	}
	b.WriteByte('|')
	if scope.Contents != nil {
		writeB64(&b, scope.Contents.Main.Value)
	} else {
		writeB64(&b, "")
	}
	return b.String()
}

func canonicalEntrypointsSummary(entrypoints []*module.ResolvedEntrypoint) string {
	if len(entrypoints) == 0 {
		return "E|0"
	}
	var b strings.Builder
	b.WriteString("E|1|")
	b.WriteString(strconv.Itoa(len(entrypoints)))
	for _, entrypoint := range entrypoints {
		b.WriteByte('|')
		writeB64(&b, entrypoint.OriginalFileName.AsString())
		b.WriteByte('|')
		writeB64(&b, entrypoint.ResolvedFileName.AsString())
		b.WriteByte('|')
		writeB64(&b, entrypoint.ResolvedPath.AsString())
		b.WriteByte('|')
		writeB64(&b, entrypoint.ModuleSpecifier.AsString())
		b.WriteByte('|')
		b.WriteString(strconv.Itoa(int(entrypoint.Ending)))
		b.WriteByte('|')
		appendConditionSet(&b, entrypoint.IncludeConditions)
		b.WriteByte('|')
		appendConditionSet(&b, entrypoint.ExcludeConditions)
	}
	return b.String()
}

func appendConditionSet(b *strings.Builder, set *collections.Set[string]) {
	if set == nil {
		b.WriteByte('N')
		return
	}
	keys := set.Keys()
	names := make([]string, 0, len(keys))
	for name := range keys {
		names = append(names, name)
	}
	sort.Strings(names)
	b.WriteByte('S')
	b.WriteString(strconv.Itoa(len(names)))
	b.WriteByte(':')
	for _, name := range names {
		writeB64(b, name)
		b.WriteByte(',')
	}
}

func appendTraceSummary(b *strings.Builder, traces []module.DiagAndArgs) {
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
