// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Differential oracle over the real read-only upstream Go implementation.

package main

import (
	"context"
	"encoding/json"
	"fmt"
	"maps"
	"os"
	"strconv"
	"strings"

	"github.com/microsoft/TypeScript/tsc/internal/compiler"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/execute/incremental"
	tsjson "github.com/microsoft/TypeScript/tsc/internal/json"
	"github.com/microsoft/TypeScript/tsc/internal/outputpaths"
	"github.com/microsoft/TypeScript/tsc/internal/tsoptions"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
	"github.com/microsoft/TypeScript/tsc/internal/vfs/vfstest"
)

type oracleRequest struct {
	ID                 string          `json:"id"`
	Kind               string          `json:"kind"`
	Text               string          `json:"text"`
	HashWithText       bool            `json:"hashWithText"`
	Payload            string          `json:"payload"`
	BuildInfoDirectory string          `json:"buildInfoDirectory"`
	CaseSensitive      bool            `json:"caseSensitive"`
	Options            map[string]bool `json:"options"`
	QueryPaths         []string        `json:"queryPaths"`
	Scenario           string          `json:"scenario"`
	ConfigFilePath     string          `json:"configFilePath"`
	OutDir             string          `json:"outDir"`
	RootDir            string          `json:"rootDir"`
	TsBuildInfoFile    string          `json:"tsBuildInfoFile"`
}

type scenarioOutput struct {
	Cold        string `json:"cold"`
	WarmProgram string `json:"warmProgram"`
	WarmCollect string `json:"warmCollect"`
}

type oracleResponse struct {
	ID     string          `json:"id"`
	Output string          `json:"output,omitempty"`
	Data   json.RawMessage `json:"data,omitempty"`
}

type pathMappingSummary struct {
	Key    string   `json:"key"`
	Values []string `json:"values"`
}

type optionSummary struct {
	PathsKeys                      []string             `json:"pathsKeys"`
	PathValues                     []pathMappingSummary `json:"pathValues"`
	RootDirs                       []string             `json:"rootDirs"`
	TypeRoots                      []string             `json:"typeRoots"`
	PathsBasePath                  string               `json:"pathsBasePath"`
	Types                          []string             `json:"types"`
	CustomConditions               []string             `json:"customConditions"`
	ModuleSuffixes                 []string             `json:"moduleSuffixes"`
	Lib                            []string             `json:"lib"`
	Composite                      core.Tristate        `json:"composite"`
	Incremental                    core.Tristate        `json:"incremental"`
	Declaration                    core.Tristate        `json:"declaration"`
	DeclarationMap                 core.Tristate        `json:"declarationMap"`
	EmitDeclarationOnly            core.Tristate        `json:"emitDeclarationOnly"`
	NoEmit                         core.Tristate        `json:"noEmit"`
	SourceMap                      core.Tristate        `json:"sourceMap"`
	InlineSourceMap                core.Tristate        `json:"inlineSourceMap"`
	Strict                         core.Tristate        `json:"strict"`
	IsolatedModules                core.Tristate        `json:"isolatedModules"`
	Module                         int                  `json:"module"`
	Target                         int                  `json:"target"`
	Jsx                            int                  `json:"jsx"`
	ModuleResolution               int                  `json:"moduleResolution"`
	ModuleDetection                int                  `json:"moduleDetection"`
	NewLine                        int                  `json:"newLine"`
	OutDir                         string               `json:"outDir"`
	DeclarationDir                 string               `json:"declarationDir"`
	RootDir                        string               `json:"rootDir"`
	OutFile                        string               `json:"outFile"`
	TsBuildInfoFile                string               `json:"tsBuildInfoFile"`
}

type rootFileSummary struct {
	Path               string `json:"path"`
	RootFileName       string `json:"rootFileName"`
	HasInfo            bool   `json:"hasInfo"`
	Version            string `json:"version"`
	Signature          string `json:"signature"`
	AffectsGlobalScope bool   `json:"affectsGlobalScope"`
	ImpliedNodeFormat  int    `json:"impliedNodeFormat"`
}

type rootQuerySummary struct {
	Path               string `json:"path"`
	HasRoot            bool   `json:"hasRoot"`
	HasInfo            bool   `json:"hasInfo"`
	FileName           string `json:"fileName"`
	Version            string `json:"version"`
	Signature          string `json:"signature"`
	AffectsGlobalScope bool   `json:"affectsGlobalScope"`
	ImpliedNodeFormat  int    `json:"impliedNodeFormat"`
}

type rootInfoSummary struct {
	Roots   []rootFileSummary  `json:"roots"`
	Queries []rootQuerySummary `json:"queries"`
}

func main() {
	var requests []oracleRequest
	if err := json.NewDecoder(os.Stdin).Decode(&requests); err != nil {
		fatalf("decode requests: %v", err)
	}

	responses := make([]oracleResponse, 0, len(requests))
	for _, request := range requests {
		responses = append(responses, run(request))
	}

	encoder := json.NewEncoder(os.Stdout)
	encoder.SetEscapeHTML(false)
	if err := encoder.Encode(responses); err != nil {
		fatalf("encode responses: %v", err)
	}
}

func run(request oracleRequest) oracleResponse {
	response := oracleResponse{ID: request.ID}
	switch request.Kind {
	case "hash":
		response.Output = incremental.ComputeHash(request.Text, request.HashWithText)
	case "canonicalize":
		var buildInfo incremental.BuildInfo
		must(tsjson.Unmarshal([]byte(request.Payload), &buildInfo))
		data, err := tsjson.Marshal(&buildInfo)
		must(err)
		response.Output = string(data)
	case "options":
		buildInfo := decodeBuildInfo(request.Payload)
		directory := tspath.RootedDirectoryPathFromNormalized(request.BuildInfoDirectory)
		response.Data = mustJSON(summarizeOptions(buildInfo.GetCompilerOptions(directory)))
	case "emitKind":
		options := newOptions(request.Options)
		response.Output = strconv.FormatUint(uint64(incremental.GetFileEmitKind(options)), 10)
	case "isEmitPending":
		buildInfo := decodeBuildInfo(request.Payload)
		directory := tspath.RootedDirectoryPathFromNormalized(request.BuildInfoDirectory)
		resolved := tsoptions.NewParsedCommandLine(
			newOptions(request.Options),
			nil,
			nil,
			tspath.RootedDirectoryPathFromNormalized("/project"),
			tspath.CaseSensitive,
		)
		response.Output = strconv.FormatBool(buildInfo.IsEmitPending(resolved, directory))
	case "rootInfo":
		buildInfo := decodeBuildInfo(request.Payload)
		directory := tspath.RootedDirectoryPathFromNormalized(request.BuildInfoDirectory)
		caseSensitivity := tspath.CaseInsensitive
		if request.CaseSensitive {
			caseSensitivity = tspath.CaseSensitive
		}
		response.Data = mustJSON(summarizeRoots(buildInfo, directory, caseSensitivity, request.QueryPaths))
	case "version":
		response.Output = core.Version()
	case "scenario":
		response.Data = mustJSON(runScenario(request.Scenario))
	case "buildInfoName":
		options := &core.CompilerOptions{}
		if value, ok := request.Options["incremental"]; ok {
			options.Incremental = tristate(value)
		}
		if value, ok := request.Options["composite"]; ok {
			options.Composite = tristate(value)
		}
		if value, ok := request.Options["build"]; ok {
			options.Build = tristate(value)
		}
		if request.ConfigFilePath != "" {
			options.ConfigFilePath = tspath.RootedFilePathFromNormalized(request.ConfigFilePath)
		}
		if request.OutDir != "" {
			options.OutDir = tspath.RootedDirectoryPathFromNormalized(request.OutDir)
		}
		if request.RootDir != "" {
			options.RootDir = tspath.RootedDirectoryPathFromNormalized(request.RootDir)
		}
		if request.TsBuildInfoFile != "" {
			options.TsBuildInfoFile = tspath.RootedFilePathFromNormalized(request.TsBuildInfoFile)
		}
		response.Output = outputpaths.GetBuildInfoFileName(options, tspath.CaseSensitive).AsString()
	default:
		fatalf("unknown request kind %q", request.Kind)
	}
	return response
}

func tristate(value bool) core.Tristate {
	if value {
		return core.TSTrue
	}
	return core.TSFalse
}

func runScenario(name string) scenarioOutput {
	isolated := name == "isolated-change"
	assumeDirect := name == "assume-direct"
	packageJson := name == "package-json-change"
	optionChange := name == "option-change"
	typescriptProgram := name == "typescript-program-change" || optionChange
	tsconfig := `{"compilerOptions":{"incremental":true,"noEmit":true,"target":"es2015","declaration":true,"declarationMap":true`
	if isolated {
		tsconfig += `,"isolatedModules":true`
	}
	if assumeDirect {
		tsconfig += `,"assumeChangesOnlyAffectDirectDependencies":true`
	}
	if packageJson {
		tsconfig += `,"module":"node16","moduleResolution":"node16"`
	}
	if optionChange {
		tsconfig += `,"sourceMap":false`
	}
	include := "*.d.ts"
	if typescriptProgram {
		include = "*.ts"
	}
	tsconfig += `},"include":["` + include + `"]}`
	files := map[string]string{
		"/lib/lib.es6.d.ts":      "interface Array<T> {}\ninterface Boolean {}\ninterface CallableFunction {}\ninterface Function {}\ninterface IArguments {}\ninterface NewableFunction {}\ninterface Number {}\ninterface Object {}\ninterface RegExp {}\ninterface String {}\n",
		"/project/tsconfig.json": tsconfig,
	}
	if typescriptProgram {
		files["/project/a.ts"] = "export const enum Mode { A = 1 }\nexport interface A { x: string; }\nexport const a = 1;\n"
		files["/project/b.ts"] = "import { A, Mode, a } from \"./a\";\nexport interface B extends A { mode: Mode; }\nexport const b = a;\n"
		files["/project/c.ts"] = "import { B } from \"./b\";\nexport const c: B = { mode: 0, x: \"\" };\n"
	} else {
		files["/project/a.d.ts"] = "export const enum Mode { A = 1 }\nexport interface A { x: string; }\n"
		files["/project/b.d.ts"] = "import { A, Mode } from \"./a\";\nexport interface B extends A { mode: Mode; }\n"
		files["/project/c.d.ts"] = "import { B } from \"./b\";\nexport interface C extends B {}\n"
		files["/project/global.d.ts"] = "interface GlobalThing { value: string; }\n"
	}
	if packageJson {
		files["/project/package.json"] = `{"type":"module"}`
	}

	cold, err := buildScenarioProgram(files, nil, false)
	must(err)
	if diagnostics := scenarioDiagnostics(cold); len(diagnostics) != 0 {
		fatalf("scenario %s diagnostics: %v", name, diagnostics)
	}
	coldText := emitScenarioBuildInfo(cold)
	if coldText == "" {
		fatalf("cold scenario %s did not emit build info", name)
	}

	warmFiles := maps.Clone(files)
	switch name {
	case "dependency-change", "isolated-change", "assume-direct":
		warmFiles["/project/a.d.ts"] += "\n// dependency edit\n"
	case "global-change":
		warmFiles["/project/global.d.ts"] += "\n// global edit\n"
	case "delete-module":
		delete(warmFiles, "/project/c.d.ts")
	case "delete-global":
		delete(warmFiles, "/project/global.d.ts")
	case "package-json-change":
		warmFiles["/project/package.json"] = `{"type":"commonjs"}`
	case "typescript-program-change":
		warmFiles["/project/a.ts"] += "\n// dependency edit\n"
	case "option-change":
		warmFiles["/project/tsconfig.json"] = strings.Replace(
			warmFiles["/project/tsconfig.json"],
			`"sourceMap":false`,
			`"sourceMap":true`,
			1,
		)
	case "restart-unchanged":
	case "delete-add":
		delete(warmFiles, "/project/c.d.ts")
		warmFiles["/project/d.d.ts"] = "import { B } from \"./b\";\nexport interface D extends B {}\n"
	default:
		fatalf("unknown scenario %q", name)
	}
	warmFiles["/project/tsconfig.tsbuildinfo"] = coldText

	warmProgram, err := buildScenarioProgram(warmFiles, nil, true)
	must(err)
	warmProgramText := emitScenarioBuildInfo(warmProgram)

	warmCollectText := warmProgramText
	if !typescriptProgram && name != "restart-unchanged" {
		warmCollect, err := buildScenarioProgram(warmFiles, nil, true)
		must(err)
		_ = warmCollect.GetSemanticDiagnostics(context.Background(), nil)
		warmCollectText = emitScenarioBuildInfo(warmCollect)
	}
	return scenarioOutput{
		Cold:        coldText,
		WarmProgram: warmProgramText,
		WarmCollect: warmCollectText,
	}
}

func scenarioDiagnostics(program *incremental.Program) []string {
	p := program.GetProgram()
	var result []string
	if diagnostics := p.GetConfigFileParsingDiagnostics(); len(diagnostics) != 0 {
		result = append(result, fmt.Sprintf("config=%v", diagnostics))
	}
	if diagnostics := p.GetProgramDiagnostics(); len(diagnostics) != 0 {
		result = append(result, fmt.Sprintf("program=%v", diagnostics))
	}
	if diagnostics := p.GetGlobalDiagnostics(context.Background()); len(diagnostics) != 0 {
		result = append(result, fmt.Sprintf("global=%v", diagnostics))
	}
	for _, file := range p.GetSourceFiles() {
		if diagnostics := p.GetSyntacticDiagnostics(context.Background(), file); len(diagnostics) != 0 {
			result = append(result, fmt.Sprintf("syntax:%s=%v", file.FileName(), diagnostics))
		}
	}
	return result
}

func buildScenarioProgram(
	files map[string]string,
	old *incremental.Program,
	restore bool,
) (*incremental.Program, error) {
	fs := vfstest.FromMap(files, tspath.CaseSensitive)
	config, diagnostics := tsoptions.GetParsedCommandLineOfConfigFile(
		"/project/tsconfig.json",
		&core.CompilerOptions{},
		nil,
		tsoptions.NewDefaultParseConfigHost(fs),
		nil,
	)
	if len(diagnostics) != 0 {
		return nil, fmt.Errorf("config diagnostics: %v", diagnostics)
	}
	host := compiler.NewCompilerHost(
		fs,
		tspath.RootedDirectoryPathFromNormalized("/lib"),
		nil,
		nil,
		nil,
	)
	if restore {
		old = incremental.ReadBuildInfoProgram(config, incremental.NewBuildInfoReader(host), host)
		if old == nil {
			return nil, fmt.Errorf("restored incremental program was not created")
		}
	}
	program, err := compiler.NewProgram(context.Background(), compiler.ProgramOptions{
		Config: config,
		Host:   host,
	})
	if err != nil {
		return nil, err
	}
	return incremental.NewProgram(program, old, incremental.CreateHost(host), nil, false), nil
}

func emitScenarioBuildInfo(program *incremental.Program) string {
	var resultText string
	result := program.Emit(context.Background(), compiler.EmitOptions{
		WriteFile: func(fileName tspath.RootedFilePath, text string, _ *compiler.WriteFileData) error {
			if strings.HasSuffix(fileName.AsString(), ".tsbuildinfo") {
				resultText = text
			}
			return nil
		},
	})
	if result != nil && len(result.Diagnostics) != 0 {
		fatalf("incremental scenario emit diagnostics: %v", result.Diagnostics)
	}
	return resultText
}

func decodeBuildInfo(payload string) *incremental.BuildInfo {
	var buildInfo incremental.BuildInfo
	must(tsjson.Unmarshal([]byte(payload), &buildInfo))
	return &buildInfo
}

func newOptions(values map[string]bool) *core.CompilerOptions {
	options := &core.CompilerOptions{}
	for name, value := range values {
		tristate := core.TSFalse
		if value {
			tristate = core.TSTrue
		}
		switch name {
		case "sourceMap":
			options.SourceMap = tristate
		case "inlineSourceMap":
			options.InlineSourceMap = tristate
		case "declaration":
			options.Declaration = tristate
		case "declarationMap":
			options.DeclarationMap = tristate
		case "emitDeclarationOnly":
			options.EmitDeclarationOnly = tristate
		case "composite":
			options.Composite = tristate
		case "noEmit":
			options.NoEmit = tristate
		default:
			fatalf("unknown option override %q", name)
		}
	}
	return options
}

func summarizeOptions(options *core.CompilerOptions) optionSummary {
	summary := optionSummary{
		RootDirs:            cloneStrings(rootDirectoryStrings(options.RootDirs)),
		TypeRoots:           cloneStrings(rootDirectoryStrings(options.TypeRoots)),
		PathsBasePath:       options.PathsBasePath.AsString(),
		Types:               cloneStrings(options.Types),
		CustomConditions:    cloneStrings(options.CustomConditions),
		ModuleSuffixes:      cloneStrings(options.ModuleSuffixes),
		Lib:                 cloneStrings(options.Lib),
		Composite:           options.Composite,
		Incremental:         options.Incremental,
		Declaration:         options.Declaration,
		DeclarationMap:      options.DeclarationMap,
		EmitDeclarationOnly: options.EmitDeclarationOnly,
		NoEmit:              options.NoEmit,
		SourceMap:           options.SourceMap,
		InlineSourceMap:     options.InlineSourceMap,
		Strict:              options.Strict,
		IsolatedModules:     options.IsolatedModules,
		Module:              int(options.Module),
		Target:              int(options.Target),
		Jsx:                 int(options.Jsx),
		ModuleResolution:    int(options.ModuleResolution),
		ModuleDetection:     int(options.ModuleDetection),
		NewLine:             int(options.NewLine),
		OutDir:              options.OutDir.AsString(),
		DeclarationDir:      options.DeclarationDir.AsString(),
		RootDir:             options.RootDir.AsString(),
		OutFile:             options.OutFile.AsString(),
		TsBuildInfoFile:     options.TsBuildInfoFile.AsString(),
	}
	if options.Paths != nil {
		summary.PathsKeys = make([]string, 0)
		summary.PathValues = make([]pathMappingSummary, 0)
		for key := range options.Paths.Keys() {
			summary.PathsKeys = append(summary.PathsKeys, key)
			values := options.Paths.GetOrZero(key)
			summary.PathValues = append(summary.PathValues, pathMappingSummary{
				Key:    key,
				Values: cloneStrings(values),
			})
		}
	}
	return summary
}

func summarizeRoots(
	buildInfo *incremental.BuildInfo,
	directory tspath.RootedDirectoryPath,
	caseSensitivity tspath.CaseSensitivity,
	queryPaths []string,
) rootInfoSummary {
	reader := buildInfo.GetBuildInfoRootInfoReader(directory, caseSensitivity)
	summary := rootInfoSummary{
		Roots:   make([]rootFileSummary, 0),
		Queries: make([]rootQuerySummary, 0, len(queryPaths)),
	}
	for path := range reader.Roots() {
		info, _ := reader.GetBuildInfoFileInfo(path)
		entry := rootFileSummary{
			Path:         path.AsString(),
			RootFileName: reader.RootFileName(path).AsString(),
			HasInfo:      info != nil,
		}
		if info != nil {
			fileInfo := info.GetFileInfo()
			entry.Version = fileInfo.Version()
			entry.Signature = fileInfo.Signature()
			entry.AffectsGlobalScope = fileInfo.AffectsGlobalScope()
			entry.ImpliedNodeFormat = int(fileInfo.ImpliedNodeFormat())
		}
		summary.Roots = append(summary.Roots, entry)
	}
	for _, query := range queryPaths {
		path := caseSensitivity.PathKey(tspath.RootedPathFromNormalized(query))
		info, fileName := reader.GetBuildInfoFileInfo(path)
		entry := rootQuerySummary{
			Path:      path.AsString(),
			HasRoot:   reader.HasRoot(path),
			HasInfo:   info != nil,
			FileName:  fileName.AsString(),
		}
		if info != nil {
			fileInfo := info.GetFileInfo()
			entry.Version = fileInfo.Version()
			entry.Signature = fileInfo.Signature()
			entry.AffectsGlobalScope = fileInfo.AffectsGlobalScope()
			entry.ImpliedNodeFormat = int(fileInfo.ImpliedNodeFormat())
		}
		summary.Queries = append(summary.Queries, entry)
	}
	return summary
}

func rootDirectoryStrings(values []tspath.RootedDirectoryPath) []string {
	if values == nil {
		return nil
	}
	result := make([]string, len(values))
	for index, value := range values {
		result[index] = value.AsString()
	}
	return result
}

func cloneStrings(values []string) []string {
	if values == nil {
		return nil
	}
	result := make([]string, len(values))
	copy(result, values)
	return result
}

func mustJSON(value any) json.RawMessage {
	data, err := json.Marshal(value)
	must(err)
	return data
}

func must(err error) {
	if err != nil {
		fatalf("%v", err)
	}
}

func fatalf(format string, arguments ...any) {
	_, _ = fmt.Fprintf(os.Stderr, format+"\n", arguments...)
	os.Exit(1)
}
