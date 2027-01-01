// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Real upstream Go oracle for project loading, file lists, inheritance, references,
// and located diagnostics. English documentation belongs to the TypeScriptCS port.

package main

import (
	"encoding/json"
	"fmt"
	"os"
	"strings"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/collections"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/tsoptions"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
	"github.com/microsoft/TypeScript/tsc/internal/vfs/osvfs"
)

type oracleRequest struct {
	ID              string   `json:"id"`
	Mode            string   `json:"mode"`
	Config          string   `json:"config"`
	RawConfig       string   `json:"rawConfig"`
	ExistingOptions bool     `json:"existingOptions"`
	CommandLine     []string `json:"commandLine"`
	RawNullOptions  []string `json:"rawNullOptions"`
	Root            string   `json:"root"`
	NormalizeRoot   string   `json:"normalizeRoot"`
}

type oracleDiagnostic struct {
	File string   `json:"file"`
	Code int      `json:"code"`
	Pos  int      `json:"pos"`
	Len  int      `json:"len"`
	Args []string `json:"args"`
}

type oracleReference struct {
	Path         string `json:"path"`
	OriginalPath string `json:"originalPath"`
	Circular     bool   `json:"circular"`
}

type oracleSnapshot struct {
	ID                            string             `json:"id"`
	CommandLinePresent            bool               `json:"commandLinePresent"`
	Errors                        []oracleDiagnostic `json:"errors"`
	ConfigFileParsingDiagnostics  []oracleDiagnostic `json:"configFileParsingDiagnostics"`
	Files                         []string           `json:"files"`
	LiteralFiles                  []string           `json:"literalFiles"`
	ProjectReferences             []oracleReference  `json:"projectReferences"`
	ResolvedProjectReferencePaths []string           `json:"resolvedProjectReferencePaths"`
	ExtendedSourceFiles           []string           `json:"extendedSourceFiles"`
	BaseDirectory                 string             `json:"baseDirectory"`
	ConfigName                    string             `json:"configName"`
	ConfigFileName                string             `json:"configFileName"`
	Strict                        int                `json:"strict"`
	AllowJs                       int                `json:"allowJs"`
	Target                        int                `json:"target"`
	Module                        int                `json:"module"`
	ModuleResolution              int                `json:"moduleResolution"`
	Jsx                           int                `json:"jsx"`
	StrictNullChecks              int                `json:"strictNullChecks"`
	NoEmit                        int                `json:"noEmit"`
	SourceMap                     int                `json:"sourceMap"`
	OutDir                        string             `json:"outDir"`
	DeclarationDir                string             `json:"declarationDir"`
	RootDirs                      []string           `json:"rootDirs"`
	Lib                           []string           `json:"lib"`
	Types                         []string           `json:"types"`
	TsBuildInfoFile               string             `json:"tsBuildInfoFile"`
	PathsBasePath                 string             `json:"pathsBasePath"`
	ConfigFilePath                string             `json:"configFilePath"`
	CompileOnSave                 bool               `json:"compileOnSave"`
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
	rootText := strings.TrimRight(tspath.NormalizeSlashes(request.Root), "/")
	rootDir := tspath.RootedDirectoryPathFromAbsolute(rootText)
	configFileName := rootDir.ResolveFile(request.Config)
	fs := osvfs.FS()
	host := tsoptions.NewDefaultParseConfigHost(fs)
	path := fs.CaseSensitivity().PathKey(tspath.RootedPath(configFileName))
	var existingOptions *core.CompilerOptions
	var existingOptionsRaw *collections.OrderedMap[string, any]
	if request.ExistingOptions {
		commandLine := tsoptions.ParseCommandLine(request.CommandLine, fs, rootDir)
		existingOptions = commandLine.CompilerOptions()
		raw, ok := commandLine.Raw.(*collections.OrderedMap[string, any])
		if !ok || raw == nil {
			raw = collections.NewOrderedMapWithSizeHint[string, any](0)
		}
		for _, key := range request.RawNullOptions {
			raw.Set(key, nil)
		}
		existingOptionsRaw = collections.NewOrderedMapWithSizeHint[string, any](1)
		existingOptionsRaw.Set("compilerOptions", raw)
	}
	var parsed *tsoptions.ParsedCommandLine
	var errors []*ast.Diagnostic
	switch request.Mode {
	case "file", "missing":
		parsed, errors = tsoptions.GetParsedCommandLineOfConfigFilePath(configFileName, path, existingOptions, existingOptionsRaw, host, nil)
	case "source":
		text, ok := fs.ReadFile(configFileName)
		if !ok {
			fatal("read source fixture: %s", configFileName.AsString())
		}
		source := tsoptions.NewTsconfigSourceFileFromFilePath(configFileName, path, text)
		parsed = tsoptions.ParseJsonSourceFileConfigFileContent(source, host, configFileName.Directory(), existingOptions, existingOptionsRaw, nil, nil)
	case "raw":
		raw, parseErrors := tsoptions.ParseConfigFileTextToJson(configFileName, path, request.RawConfig)
		if len(parseErrors) != 0 {
			fatal("parse raw fixture: %v", parseErrors[0])
		}
		parsed = tsoptions.ParseJsonConfigFileContent(raw, host, configFileName.Directory(), existingOptions, configFileName, nil, nil)
	default:
		fatal("unsupported mode %q", request.Mode)
	}
	normalizeRoot := strings.TrimRight(tspath.NormalizeSlashes(request.NormalizeRoot), "/")
	return snapshot(request.ID, parsed, errors, normalizeRoot)
}

func snapshot(id string, parsed *tsoptions.ParsedCommandLine, errors []*ast.Diagnostic, root string) oracleSnapshot {
	result := oracleSnapshot{
		ID:     id,
		Errors: nonNilDiagnostics(errors, root),
	}
	if parsed == nil {
		return result
	}
	result.CommandLinePresent = true
	result.ConfigFileParsingDiagnostics = nonNilDiagnostics(parsed.GetConfigFileParsingDiagnostics(), root)
	result.Files = paths(parsed.FileNames(), root)
	result.LiteralFiles = paths(parsed.LiteralFileNames(), root)
	if refs := parsed.ProjectReferences(); refs != nil {
		result.ProjectReferences = make([]oracleReference, 0, len(refs))
		for _, ref := range refs {
			result.ProjectReferences = append(result.ProjectReferences, oracleReference{
				Path:         normalize(ref.Path.AsString(), root),
				OriginalPath: normalize(ref.OriginalPath, root),
				Circular:     ref.Circular,
			})
		}
	}
	result.ResolvedProjectReferencePaths = paths(parsed.ResolvedProjectReferencePaths(), root)
	result.ExtendedSourceFiles = paths(parsed.ExtendedSourceFiles(), root)
	result.BaseDirectory = normalize(parsed.BaseDirectory().AsString(), root)
	result.ConfigName = normalize(parsed.ConfigName().AsString(), root)
	result.ConfigFileName = normalize(parsed.ConfigFileName().AsString(), root)
	options := parsed.CompilerOptions()
	result.Strict = int(options.Strict)
	result.AllowJs = int(options.AllowJs)
	result.Target = int(options.Target)
	result.Module = int(options.Module)
	result.ModuleResolution = int(options.ModuleResolution)
	result.Jsx = int(options.Jsx)
	result.StrictNullChecks = int(options.StrictNullChecks)
	result.NoEmit = int(options.NoEmit)
	result.SourceMap = int(options.SourceMap)
	result.OutDir = normalize(options.OutDir.AsString(), root)
	result.DeclarationDir = normalize(options.DeclarationDir.AsString(), root)
	result.RootDirs = rootedDirectoryPaths(options.RootDirs, root)
	result.Lib = options.Lib
	result.Types = options.Types
	result.TsBuildInfoFile = normalize(options.TsBuildInfoFile.AsString(), root)
	result.PathsBasePath = normalize(options.PathsBasePath.AsString(), root)
	result.ConfigFilePath = normalize(options.ConfigFilePath.AsString(), root)
	result.CompileOnSave = parsed.CompileOnSave != nil && *parsed.CompileOnSave
	return result
}

func diagnostics(values []*ast.Diagnostic, root string) []oracleDiagnostic {
	if values == nil {
		return nil
	}
	result := make([]oracleDiagnostic, 0, len(values))
	for _, value := range values {
		file := ""
		if value.File() != nil {
			file = normalize(value.File().FileName().AsString(), root)
		}
		var args []string
		if value.MessageArgs() != nil {
			args = make([]string, len(value.MessageArgs()))
			for index, arg := range value.MessageArgs() {
				args[index] = normalize(arg, root)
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

func nonNilDiagnostics(values []*ast.Diagnostic, root string) []oracleDiagnostic {
	result := diagnostics(values, root)
	if result == nil {
		return []oracleDiagnostic{}
	}
	return result
}

func paths(values []tspath.RootedFilePath, root string) []string {
	if values == nil {
		return nil
	}
	result := make([]string, 0, len(values))
	for _, value := range values {
		result = append(result, normalize(value.AsString(), root))
	}
	return result
}

func rootedDirectoryPaths(values []tspath.RootedDirectoryPath, root string) []string {
	if values == nil {
		return nil
	}
	result := make([]string, 0, len(values))
	for _, value := range values {
		result = append(result, normalize(value.AsString(), root))
	}
	return result
}

func normalize(value string, root string) string {
	value = strings.ReplaceAll(value, "\\", "/")
	root = strings.TrimRight(root, "/")
	if root == "" {
		return value
	}
	lowerRoot := strings.ToLower(root)
	for {
		index := strings.Index(strings.ToLower(value), lowerRoot)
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
