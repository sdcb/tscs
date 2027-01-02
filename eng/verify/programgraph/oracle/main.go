// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Upstream oracle for real compiler.NewProgram source loading, file order,
// module resolutions, lib classification, and path identity.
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

type oracleRequest struct {
	ID                          string "json:\"id\""
	Config                      string "json:\"config\""
	Root                        string "json:\"root\""
	NormalizeRoot               string "json:\"normalizeRoot\""
	UseSourceOfProjectReference bool   "json:\"useSourceOfProjectReference\""
}

type oracleDiagnostic struct {
	File string   "json:\"file\""
	Code int      "json:\"code\""
	Pos  int      "json:\"pos\""
	Len  int      "json:\"len\""
	Args []string "json:\"args\""
}

type oracleFile struct {
	File          string "json:\"file\""
	Path          string "json:\"path\""
	ScriptKind    int    "json:\"scriptKind\""
	IsDeclaration bool   "json:\"isDeclaration\""
	IsLib         bool   "json:\"isLib\""
}

type oracleResolution struct {
	File         string "json:\"file\""
	Name         string "json:\"name\""
	Mode         int    "json:\"mode\""
	ResolvedFile string "json:\"resolvedFile\""
	ResolvedPath string "json:\"resolvedPath\""
	Extension    string "json:\"extension\""
	External     bool   "json:\"external\""
	PackageID    string "json:\"packageId\""
}

type oracleProjectReference struct {
	Config  string "json:\"config\""
	Present bool   "json:\"present\""
}

type oracleProjectReferenceTraversal struct {
	Path    string "json:\"path\""
	Config  string "json:\"config\""
	Present bool   "json:\"present\""
	Parent  string "json:\"parent\""
	Index   int    "json:\"index\""
}

type oracleSnapshot struct {
	ID                        string                            "json:\"id\""
	Error                     string                            "json:\"error\""
	ConfigDiagnostics         []oracleDiagnostic                "json:\"configDiagnostics\""
	Files                     []oracleFile                      "json:\"files\""
	Resolutions               []oracleResolution                "json:\"resolutions\""
	ProgramDiagnostics        []oracleDiagnostic                "json:\"programDiagnostics\""
	ResolvedProjectReferences []oracleProjectReference          "json:\"resolvedProjectReferences\""
	ProjectReferenceTraversal []oracleProjectReferenceTraversal "json:\"projectReferenceTraversal\""
}

func main() {
	var requests []oracleRequest
	if err := json.NewDecoder(os.Stdin).Decode(&requests); err != nil {
		fatal("decode requests: %v", err)
	}

	responses := make([]oracleSnapshot, 0, len(requests))
	for _, request := range requests {
		responses = append(responses, run(request))
	}

	encoder := json.NewEncoder(os.Stdout)
	encoder.SetEscapeHTML(false)
	if err := encoder.Encode(responses); err != nil {
		fatal("encode responses: %v", err)
	}
}

func run(request oracleRequest) oracleSnapshot {
	normalizeRoot := strings.TrimRight(tspath.NormalizeSlashes(request.NormalizeRoot), "/")
	result := oracleSnapshot{
		ID:                        request.ID,
		ConfigDiagnostics:         []oracleDiagnostic{},
		Files:                     []oracleFile{},
		Resolutions:               []oracleResolution{},
		ProgramDiagnostics:        []oracleDiagnostic{},
		ResolvedProjectReferences: []oracleProjectReference{},
		ProjectReferenceTraversal: []oracleProjectReferenceTraversal{},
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
		result.Error = "config"
		result.ConfigDiagnostics = diagnostics(readErrors, normalizeRoot)
		return result
	}
	result.ConfigDiagnostics = diagnostics(parsed.GetConfigFileParsingDiagnostics(), normalizeRoot)

	host := compiler.NewCompilerHost(fs, bundled.LibPath(), nil, nil, nil)
	program, err := compiler.NewProgram(context.Background(), compiler.ProgramOptions{
		ProgramConfig: compiler.ProgramConfig{
			Config:                      parsed,
			SingleThreaded:              core.TSTrue,
			UseSourceOfProjectReference: request.UseSourceOfProjectReference,
		},
		ProgramHosts: compiler.ProgramHosts{Host: host},
	})
	if err != nil {
		result.Error = "program"
		return result
	}

	for _, file := range program.SourceFiles() {
		result.Files = append(result.Files, oracleFile{
			File:          normalize(file.FileName().AsString(), normalizeRoot),
			Path:          normalize(file.PathKey().AsString(), normalizeRoot),
			ScriptKind:    int(file.ScriptKind),
			IsDeclaration: file.IsDeclarationFile,
			IsLib:         program.IsLibFile(file),
		})
	}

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
		row  oracleResolution
	}
	for _, containingPath := range containingKeys {
		containingFile := normalize(containingPath.AsString(), normalizeRoot)
		pending := make([]pendingResolution, 0, len(resolvedModules[containingPath]))
		for cacheKey, resolved := range resolvedModules[containingPath] {
			row := oracleResolution{
				File: containingFile,
				Name: cacheKey.Name,
				Mode: int(cacheKey.Mode),
			}
			if resolved != nil {
				row.PackageID = resolved.PackageId.String()
				if resolved.IsResolved() {
					row.ResolvedFile = normalize(resolved.ResolvedFileName.AsString(), normalizeRoot)
					row.ResolvedPath = normalize(resolved.ResolvedPath.AsString(), normalizeRoot)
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
			result.Resolutions = append(result.Resolutions, entry.row)
		}
	}

	result.ProgramDiagnostics = diagnostics(
		projectReferenceDiagnostics(program.GetProgramDiagnostics()),
		normalizeRoot,
	)
	for _, reference := range program.GetResolvedProjectReferences() {
		if reference == nil {
			result.ResolvedProjectReferences = append(result.ResolvedProjectReferences, oracleProjectReference{})
			continue
		}
		result.ResolvedProjectReferences = append(result.ResolvedProjectReferences, oracleProjectReference{
			Config:  normalize(reference.ConfigName().AsString(), normalizeRoot),
			Present: true,
		})
	}
	program.RangeResolvedProjectReference(func(
		path tspath.PathKey,
		config *tsoptions.ParsedCommandLine,
		parent *tsoptions.ParsedCommandLine,
		index int,
	) bool {
		entry := oracleProjectReferenceTraversal{
			Path:   normalize(path.AsString(), normalizeRoot),
			Index:  index,
			Parent: normalize(parent.ConfigName().AsString(), normalizeRoot),
		}
		if config != nil {
			entry.Config = normalize(config.ConfigName().AsString(), normalizeRoot)
			entry.Present = true
		}
		result.ProjectReferenceTraversal = append(result.ProjectReferenceTraversal, entry)
		return true
	})

	return result
}

func diagnostics(values []*ast.Diagnostic, normalizeRoot string) []oracleDiagnostic {
	result := make([]oracleDiagnostic, 0, len(values))
	for _, value := range values {
		file := ""
		if value.File() != nil {
			file = normalize(value.File().FileName().AsString(), normalizeRoot)
		}
		var args []string
		if value.MessageArgs() != nil {
			args = make([]string, len(value.MessageArgs()))
			for index, arg := range value.MessageArgs() {
				args[index] = normalize(arg, normalizeRoot)
			}
		}
		result = append(result, oracleDiagnostic{
			File: file,
			Code: int(value.Code()),
			Pos:  value.Pos(),
			Len:  value.Len(),
			Args: args,
		})
	}
	return result
}

func projectReferenceDiagnostics(values []*ast.Diagnostic) []*ast.Diagnostic {
	result := make([]*ast.Diagnostic, 0)
	for _, value := range values {
		switch value.Code() {
		case 6053, 6306, 6310, 6377:
			result = append(result, value)
		}
	}
	return result
}

func normalize(value string, normalizeRoot string) string {
	value = strings.ReplaceAll(value, "\\", "/")
	root := strings.TrimRight(normalizeRoot, "/")
	if root == "" {
		return value
	}
	for {
		lowerValue := strings.ToLower(value)
		lowerRoot := strings.ToLower(root)
		index := strings.Index(lowerValue, lowerRoot)
		if index < 0 {
			return value
		}
		value = value[:index] + "<ROOT>" + value[index+len(root):]
	}
}

func fatal(format string, args ...any) {
	fmt.Fprintf(os.Stderr, format+"\n", args...)
	os.Exit(1)
}
