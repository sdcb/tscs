// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Real upstream compiler.NewProgram probe for the locked graph corpus.
// English documentation is part of the TypeScriptCS port.

package main

import (
	"context"
	"encoding/json"
	"fmt"
	"os"
	"sort"
	"strings"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/bundled"
	"github.com/microsoft/TypeScript/tsc/internal/compiler"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/tsoptions"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
	"github.com/microsoft/TypeScript/tsc/internal/vfs/osvfs"
)

type probeRequest struct {
	Label  string
	Root   string
	Config string
}

type diagnosticRecord struct {
	Code       int    "json:\"code\""
	Pos        int    "json:\"pos\""
	End        int    "json:\"end\""
	Category   int    "json:\"category\""
	Source     string "json:\"source\""
	MessageKey string "json:\"messageKey\""
	Message    string "json:\"message\""
}

type fileRecord struct {
	FileName         string             "json:\"fileName\""
	PathKey          string             "json:\"pathKey\""
	ScriptKind       int                "json:\"scriptKind\""
	IsDeclaration    bool               "json:\"isDeclaration\""
	IsLib            bool               "json:\"isLib\""
	Diagnostics      []diagnosticRecord "json:\"diagnostics\""
	JSDiagnostics    []diagnosticRecord "json:\"jsDiagnostics\""
	JSDocDiagnostics []diagnosticRecord "json:\"jsdocDiagnostics\""
}

type moduleResolutionRecord struct {
	File         string "json:\"file\""
	Name         string "json:\"name\""
	Mode         int    "json:\"mode\""
	ResolvedFile string "json:\"resolvedFile\""
	ResolvedPath string "json:\"resolvedPath\""
	Extension    string "json:\"extension\""
	External     bool   "json:\"external\""
	PackageID    string "json:\"packageId\""
}

type typeResolutionRecord struct {
	File         string "json:\"file\""
	Name         string "json:\"name\""
	Mode         int    "json:\"mode\""
	ResolvedFile string "json:\"resolvedFile\""
	ResolvedPath string "json:\"resolvedPath\""
	OriginalPath string "json:\"originalPath\""
	PackageID    string "json:\"packageId\""
	External     bool   "json:\"external\""
	Primary      bool   "json:\"primary\""
}

type snapshot struct {
	Label             string                   "json:\"label\""
	OK                bool                     "json:\"ok\""
	ErrorKind         string                   "json:\"errorKind\""
	Error             string                   "json:\"error\""
	ConfigDiagnostics []diagnosticRecord       "json:\"configDiagnostics\""
	FileCount         int                      "json:\"fileCount\""
	Files             []fileRecord             "json:\"files\""
	ModuleResolutions []moduleResolutionRecord "json:\"moduleResolutions\""
	TypeResolutions   []typeResolutionRecord   "json:\"typeResolutions\""
}

func main() {
	request, err := parseArguments(os.Args[1:])
	if err != nil {
		fmt.Fprintln(os.Stderr, "graph-corpus-go-probe:", err)
		os.Exit(2)
	}

	result := runSafe(request)
	encoder := json.NewEncoder(os.Stdout)
	encoder.SetEscapeHTML(false)
	if err := encoder.Encode(result); err != nil {
		fmt.Fprintln(os.Stderr, "graph-corpus-go-probe:", err)
		os.Exit(2)
	}
}

func parseArguments(args []string) (probeRequest, error) {
	result := probeRequest{Config: "tsconfig.json"}
	for index := 0; index < len(args); index++ {
		switch args[index] {
		case "--label":
			if index+1 >= len(args) {
				return result, fmt.Errorf("missing value for --label")
			}
			index++
			result.Label = args[index]
		case "--root":
			if index+1 >= len(args) {
				return result, fmt.Errorf("missing value for --root")
			}
			index++
			result.Root = args[index]
		case "--config":
			if index+1 >= len(args) {
				return result, fmt.Errorf("missing value for --config")
			}
			index++
			result.Config = args[index]
		default:
			return result, fmt.Errorf("unknown argument %q", args[index])
		}
	}
	if result.Label == "" || result.Root == "" || result.Config == "" {
		return result, fmt.Errorf("non-empty --label, --root, and --config are required")
	}
	return result, nil
}

func runSafe(request probeRequest) (result snapshot) {
	result = failure(request.Label, "go_exception", "unknown graph probe failure")
	defer func() {
		if recovered := recover(); recovered != nil {
			result = failure(request.Label, "go_panic", fmt.Sprintf("%v", recovered))
		}
	}()
	return run(request)
}

func run(request probeRequest) snapshot {
	result := snapshot{
		Label:             request.Label,
		OK:                true,
		ConfigDiagnostics: []diagnosticRecord{},
		Files:             []fileRecord{},
		ModuleResolutions: []moduleResolutionRecord{},
		TypeResolutions:   []typeResolutionRecord{},
	}
	rootText := strings.TrimRight(tspath.NormalizeSlashes(request.Root), "/")
	rootDirectory := tspath.RootedDirectoryPathFromAbsolute(rootText)
	configFileName := rootDirectory.ResolveFile(request.Config)
	fs := bundled.WrapFS(osvfs.FS())
	parsed, readErrors := tsoptions.GetParsedCommandLineOfConfigFile(
		configFileName,
		nil,
		nil,
		tsoptions.NewDefaultParseConfigHost(fs),
		nil,
	)
	if parsed == nil {
		message := "configuration could not be read"
		if len(readErrors) != 0 {
			message = readErrors[0].String()
		}
		return failure(request.Label, "go_config", normalize(message, rootText))
	}
	result.ConfigDiagnostics = collectDiagnostics(parsed.GetConfigFileParsingDiagnostics(), rootText)

	host := compiler.NewCompilerHost(fs, bundled.LibPath(), nil, nil, nil)
	program, err := compiler.NewProgram(context.Background(), compiler.ProgramOptions{
		ProgramConfig: compiler.ProgramConfig{
			Config:         parsed,
			SingleThreaded: core.TSTrue,
		},
		ProgramHosts: compiler.ProgramHosts{Host: host},
	})
	if err != nil {
		return failure(request.Label, "go_program", normalize(err.Error(), rootText))
	}

	for _, file := range program.SourceFiles() {
		result.Files = append(result.Files, fileRecord{
			FileName:         normalize(file.FileName().AsString(), rootText),
			PathKey:          normalize(file.PathKey().AsString(), rootText),
			ScriptKind:       int(file.ScriptKind),
			IsDeclaration:    file.IsDeclarationFile,
			IsLib:            program.IsLibFile(file),
			Diagnostics:      collectDiagnostics(file.Diagnostics(), rootText),
			JSDiagnostics:    collectDiagnostics(file.JSDiagnostics(), rootText),
			JSDocDiagnostics: collectDiagnostics(file.JSDocDiagnostics(), rootText),
		})
	}
	result.FileCount = len(result.Files)
	result.ModuleResolutions = collectModuleResolutions(program, rootText)
	result.TypeResolutions = collectTypeResolutions(program, rootText)
	return result
}

func collectModuleResolutions(program *compiler.Program, root string) []moduleResolutionRecord {
	result := []moduleResolutionRecord{}
	resolvedModules := program.GetResolvedModules()
	containingKeys := make([]tspath.PathKey, 0, len(resolvedModules))
	for path := range resolvedModules {
		containingKeys = append(containingKeys, path)
	}
	sort.Slice(containingKeys, func(i, j int) bool {
		return containingKeys[i].AsString() < containingKeys[j].AsString()
	})

	type pendingResolution struct {
		name string
		mode int
		row  moduleResolutionRecord
	}
	for _, containingPath := range containingKeys {
		containingFile := normalize(containingPath.AsString(), root)
		pending := make([]pendingResolution, 0, len(resolvedModules[containingPath]))
		for cacheKey, resolved := range resolvedModules[containingPath] {
			row := moduleResolutionRecord{
				File: containingFile,
				Name: cacheKey.Name,
				Mode: int(cacheKey.Mode),
			}
			if resolved != nil {
				row.PackageID = resolved.PackageId.String()
				if resolved.IsResolved() {
					row.ResolvedFile = normalize(resolved.ResolvedFileName.AsString(), root)
					row.ResolvedPath = normalize(resolved.ResolvedPath.AsString(), root)
					row.Extension = resolved.Extension
					row.External = resolved.IsExternalLibraryImport
				}
			}
			pending = append(pending, pendingResolution{
				name: cacheKey.Name,
				mode: int(cacheKey.Mode),
				row:  row,
			})
		}
		sort.Slice(pending, func(i, j int) bool {
			if pending[i].name != pending[j].name {
				return pending[i].name < pending[j].name
			}
			return pending[i].mode < pending[j].mode
		})
		for _, entry := range pending {
			result = append(result, entry.row)
		}
	}
	return result
}

func collectTypeResolutions(program *compiler.Program, root string) []typeResolutionRecord {
	result := []typeResolutionRecord{}
	resolutions := program.GetResolvedTypeReferenceDirectives()
	containingKeys := make([]tspath.PathKey, 0, len(resolutions))
	for path := range resolutions {
		containingKeys = append(containingKeys, path)
	}
	sort.Slice(containingKeys, func(i, j int) bool {
		return containingKeys[i].AsString() < containingKeys[j].AsString()
	})

	type pendingResolution struct {
		name string
		mode int
		row  typeResolutionRecord
	}
	for _, containingPath := range containingKeys {
		containingFile := normalize(containingPath.AsString(), root)
		pending := make([]pendingResolution, 0, len(resolutions[containingPath]))
		for cacheKey, resolved := range resolutions[containingPath] {
			row := typeResolutionRecord{
				File: containingFile,
				Name: cacheKey.Name,
				Mode: int(cacheKey.Mode),
			}
			if resolved != nil {
				row.PackageID = resolved.PackageId.String()
				if resolved.IsResolved() {
					row.ResolvedFile = normalize(resolved.ResolvedFileName.AsString(), root)
					row.ResolvedPath = normalize(resolved.ResolvedPath.AsString(), root)
					row.OriginalPath = normalize(resolved.OriginalPath.AsString(), root)
					row.External = resolved.IsExternalLibraryImport
					row.Primary = resolved.Primary
				}
			}
			pending = append(pending, pendingResolution{
				name: cacheKey.Name,
				mode: int(cacheKey.Mode),
				row:  row,
			})
		}
		sort.Slice(pending, func(i, j int) bool {
			if pending[i].name != pending[j].name {
				return pending[i].name < pending[j].name
			}
			return pending[i].mode < pending[j].mode
		})
		for _, entry := range pending {
			result = append(result, entry.row)
		}
	}
	return result
}

func collectDiagnostics(items []*ast.Diagnostic, root string) []diagnosticRecord {
	result := make([]diagnosticRecord, 0, len(items))
	for _, item := range items {
		if item == nil {
			continue
		}
		result = append(result, diagnosticRecord{
			Code:       int(item.Code()),
			Pos:        item.Pos(),
			End:        item.End(),
			Category:   int(item.Category()),
			Source:     normalize(item.Source(), root),
			MessageKey: string(item.MessageKey()),
			Message:    normalize(item.String(), root),
		})
	}
	return result
}

func failure(label, kind, message string) snapshot {
	return snapshot{
		Label:             label,
		OK:                false,
		ErrorKind:         kind,
		Error:             message,
		ConfigDiagnostics: []diagnosticRecord{},
		Files:             []fileRecord{},
		ModuleResolutions: []moduleResolutionRecord{},
		TypeResolutions:   []typeResolutionRecord{},
	}
}

func normalize(value string, root string) string {
	value = strings.ReplaceAll(value, "\\", "/")
	normalizedRoot := strings.TrimRight(strings.ReplaceAll(root, "\\", "/"), "/")
	if normalizedRoot == "" {
		return value
	}
	for {
		lowerValue := strings.ToLower(value)
		lowerRoot := strings.ToLower(normalizedRoot)
		index := strings.Index(lowerValue, lowerRoot)
		if index < 0 {
			return value
		}
		value = value[:index] + "<ROOT>" + value[index+len(normalizedRoot):]
	}
}
