// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Real upstream Go differential oracle for tsconfig raw parsing, option conversion,
// configDir substitution, and extends inheritance. English documentation belongs
// to the TypeScriptCS port.

package main

import (
	"encoding/json"
	"fmt"
	"os"
	"strings"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/collections"
	"github.com/microsoft/TypeScript/tsc/internal/tsoptions"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
	"github.com/microsoft/TypeScript/tsc/internal/vfs/vfstest"
)

type oracleRequest struct {
	ID        string            `json:"id"`
	Mode      string            `json:"mode"`
	FileName  string            `json:"fileName"`
	BasePath  string            `json:"basePath"`
	Text      string            `json:"text"`
	RawConfig string            `json:"rawConfig"`
	Files     map[string]string `json:"files"`
}

type oracleDiagnostic struct {
	File string   `json:"file"`
	Code int      `json:"code"`
	Pos  int      `json:"pos"`
	Len  int      `json:"len"`
	Args []string `json:"args"`
}

type oracleTypeAcquisition struct {
	Enable                              int      `json:"enable"`
	Include                             []string `json:"include"`
	Exclude                             []string `json:"exclude"`
	DisableFilenameBasedTypeAcquisition int      `json:"disableFilenameBasedTypeAcquisition"`
}

type oracleSnapshot struct {
	ID                   string                `json:"id"`
	Mode                 string                `json:"mode"`
	RawJSON              string                `json:"rawJson"`
	Errors               []oracleDiagnostic    `json:"errors"`
	ParseDiagnostics     []oracleDiagnostic    `json:"parseDiagnostics"`
	Strict               int                   `json:"strict"`
	Target               int                   `json:"target"`
	Module               int                   `json:"module"`
	ModuleResolution     int                   `json:"moduleResolution"`
	Jsx                  int                   `json:"jsx"`
	OutDir               string                `json:"outDir"`
	RootDirs             []string              `json:"rootDirs"`
	PathsJSON            string                `json:"pathsJson"`
	PathsBasePath        string                `json:"pathsBasePath"`
	Lib                  []string              `json:"lib"`
	Plugins              []string              `json:"plugins"`
	AllowJs              int                   `json:"allowJs"`
	NoEmit               int                   `json:"noEmit"`
	SkipLibCheck         int                   `json:"skipLibCheck"`
	MaxNodeModuleJsDepth *int                  `json:"maxNodeModuleJsDepth"`
	ConfigFilePath       string                `json:"configFilePath"`
	CompileOnSave        bool                  `json:"compileOnSave"`
	TypeAcquisition      oracleTypeAcquisition `json:"typeAcquisition"`
	ExtendedSourceFiles  []string              `json:"extendedSourceFiles"`
}

func main() {
	var requests []oracleRequest
	if err := json.NewDecoder(os.Stdin).Decode(&requests); err != nil {
		fatalf("decode requests: %v", err)
	}

	responses := make([]oracleSnapshot, 0, len(requests))
	for _, request := range requests {
		switch request.Mode {
		case "text":
			responses = append(responses, runText(request))
		case "source":
			responses = append(responses, runSource(request))
		case "raw":
			responses = append(responses, runRaw(request))
		default:
			fatalf("request %q has unsupported mode %q", request.ID, request.Mode)
		}
	}

	encoder := json.NewEncoder(os.Stdout)
	encoder.SetEscapeHTML(false)
	if err := encoder.Encode(responses); err != nil {
		fatalf("encode responses: %v", err)
	}
}

func runText(request oracleRequest) oracleSnapshot {
	fileName := tspath.RootedFilePathFromNormalized(request.FileName)
	path := tspath.CaseSensitive.PathKey(fileName.AsPath())
	config, errs := tsoptions.ParseConfigFileTextToJson(fileName, path, request.Text)
	result := emptySnapshot(request.ID, "text")
	result.RawJSON = canonicalJSON(config)
	result.Errors = diagnosticRows(errs)
	return result
}

func runSource(request oracleRequest) oracleSnapshot {
	fileName := tspath.RootedFilePathFromNormalized(request.FileName)
	path := tspath.CaseSensitive.PathKey(fileName.AsPath())
	sourceFile := tsoptions.NewTsconfigSourceFileFromFilePath(fileName, path, request.Text)
	fs := vfstest.FromMap(request.Files, tspath.CaseSensitive)
	parsed := tsoptions.ParseJsonSourceFileConfigFileContent(
		sourceFile,
		tsoptions.NewDefaultParseConfigHost(fs),
		tspath.RootedDirectoryPath(request.BasePath),
		nil,
		nil,
		nil,
		nil,
	)
	result := snapshotParsed(request.ID, "source", parsed)
	if parsed.ConfigFile != nil && parsed.ConfigFile.SourceFile != nil {
		result.ParseDiagnostics = diagnosticRows(parsed.ConfigFile.SourceFile.Diagnostics())
	}
	return result
}

func runRaw(request oracleRequest) oracleSnapshot {
	var decoded any
	if err := json.Unmarshal([]byte(request.RawConfig), &decoded); err != nil {
		fatalf("decode raw config for %q: %v", request.ID, err)
	}
	fileName := tspath.RootedFilePathFromNormalized(request.FileName)
	fs := vfstest.FromMap(request.Files, tspath.CaseSensitive)
	parsed := tsoptions.ParseJsonConfigFileContent(
		decoded,
		tsoptions.NewDefaultParseConfigHost(fs),
		tspath.RootedDirectoryPath(request.BasePath),
		nil,
		fileName,
		nil,
		nil,
	)
	return snapshotParsed(request.ID, "raw", parsed)
}

func emptySnapshot(id string, mode string) oracleSnapshot {
	return oracleSnapshot{
		ID:                  id,
		Mode:                mode,
		RawJSON:             "null",
		Errors:              []oracleDiagnostic{},
		ParseDiagnostics:    []oracleDiagnostic{},
		RootDirs:            []string{},
		PathsJSON:           "null",
		Lib:                 []string{},
		Plugins:             []string{},
		TypeAcquisition:     oracleTypeAcquisition{Include: []string{}, Exclude: []string{}},
		ExtendedSourceFiles: []string{},
	}
}

func snapshotParsed(id string, mode string, parsed *tsoptions.ParsedCommandLine) oracleSnapshot {
	result := emptySnapshot(id, mode)
	result.RawJSON = canonicalJSON(parsed.Raw)
	result.Errors = diagnosticRows(parsed.Errors)
	result.CompileOnSave = parsed.CompileOnSave != nil && *parsed.CompileOnSave
	result.ExtendedSourceFiles = rootedFileStrings(parsed.ExtendedSourceFiles())
	if parsed.TypeAcquisition() != nil {
		acquisition := parsed.TypeAcquisition()
		result.TypeAcquisition = oracleTypeAcquisition{
			Enable:                              int(acquisition.Enable),
			Include:                             stringsOrEmpty(acquisition.Include),
			Exclude:                             stringsOrEmpty(acquisition.Exclude),
			DisableFilenameBasedTypeAcquisition: int(acquisition.DisableFilenameBasedTypeAcquisition),
		}
	}
	options := parsed.CompilerOptions()
	if options == nil {
		return result
	}
	result.Strict = int(options.Strict)
	result.Target = int(options.Target)
	result.Module = int(options.Module)
	result.ModuleResolution = int(options.ModuleResolution)
	result.Jsx = int(options.Jsx)
	result.OutDir = options.OutDir.AsString()
	result.RootDirs = rootedDirectoryStrings(options.RootDirs)
	if options.Paths != nil {
		result.PathsJSON = canonicalJSON(options.Paths)
	}
	result.PathsBasePath = options.PathsBasePath.AsString()
	result.Lib = stringsOrEmpty(options.Lib)
	for _, plugin := range options.Plugins {
		result.Plugins = append(result.Plugins, plugin.Name)
	}
	result.AllowJs = int(options.AllowJs)
	result.NoEmit = int(options.NoEmit)
	result.SkipLibCheck = int(options.SkipLibCheck)
	if options.MaxNodeModuleJsDepth != nil {
		value := *options.MaxNodeModuleJsDepth
		result.MaxNodeModuleJsDepth = &value
	}
	result.ConfigFilePath = options.ConfigFilePath.AsString()
	return result
}

func diagnosticRows(diagnostics []*ast.Diagnostic) []oracleDiagnostic {
	result := make([]oracleDiagnostic, 0, len(diagnostics))
	for _, diagnostic := range diagnostics {
		args := diagnostic.MessageArgs()
		copiedArgs := make([]string, len(args))
		copy(copiedArgs, args)
		file := ""
		if diagnostic.File() != nil {
			file = diagnostic.File().FileName().AsString()
		}
		result = append(result, oracleDiagnostic{
			File: file,
			Code: int(diagnostic.Code()),
			Pos:  diagnostic.Pos(),
			Len:  diagnostic.Len(),
			Args: copiedArgs,
		})
	}
	return result
}

func stringsOrEmpty(values []string) []string {
	result := make([]string, 0, len(values))
	result = append(result, values...)
	return result
}

func rootedDirectoryStrings(values []tspath.RootedDirectoryPath) []string {
	result := make([]string, 0, len(values))
	for _, value := range values {
		result = append(result, value.AsString())
	}
	return result
}

func rootedFileStrings(values []tspath.RootedFilePath) []string {
	result := make([]string, 0, len(values))
	for _, value := range values {
		result = append(result, value.AsString())
	}
	return result
}

func canonicalJSON(value any) string {
	var builder strings.Builder
	writeCanonicalJSON(&builder, value)
	return builder.String()
}

func writeCanonicalJSON(builder *strings.Builder, value any) {
	switch typed := value.(type) {
	case nil:
		builder.WriteString("null")
	case string:
		writeJSONScalar(builder, typed)
	case bool:
		writeJSONScalar(builder, typed)
	case float64:
		writeJSONScalar(builder, typed)
	case int:
		writeJSONScalar(builder, typed)
	case *collections.OrderedMap[string, any]:
		builder.WriteByte('{')
		first := true
		for key, child := range typed.Entries() {
			if !first {
				builder.WriteByte(',')
			}
			first = false
			writeJSONScalar(builder, key)
			builder.WriteByte(':')
			writeCanonicalJSON(builder, child)
		}
		builder.WriteByte('}')
	case *collections.OrderedMap[string, []string]:
		builder.WriteByte('{')
		first := true
		for key, child := range typed.Entries() {
			if !first {
				builder.WriteByte(',')
			}
			first = false
			writeJSONScalar(builder, key)
			builder.WriteByte(':')
			writeCanonicalJSON(builder, child)
		}
		builder.WriteByte('}')
	case []any:
		builder.WriteByte('[')
		for index, child := range typed {
			if index != 0 {
				builder.WriteByte(',')
			}
			writeCanonicalJSON(builder, child)
		}
		builder.WriteByte(']')
	case []string:
		builder.WriteByte('[')
		for index, child := range typed {
			if index != 0 {
				builder.WriteByte(',')
			}
			writeJSONScalar(builder, child)
		}
		builder.WriteByte(']')
	default:
		data, err := json.Marshal(value)
		if err != nil {
			panic(fmt.Sprintf("canonical JSON marshal: %v", err))
		}
		builder.Write(data)
	}
}

func writeJSONScalar(builder *strings.Builder, value any) {
	data, err := json.Marshal(value)
	if err != nil {
		panic(fmt.Sprintf("canonical JSON scalar: %v", err))
	}
	builder.Write(data)
}

func fatalf(format string, args ...any) {
	fmt.Fprintf(os.Stderr, "tsconfig-oracle: "+format+"\n", args...)
	os.Exit(2)
}
