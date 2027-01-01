// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Real project-entry probe calling upstream tsoptions.GetParsedCommandLineOfConfigFile
// over the OS VFS. English documentation belongs to the TypeScriptCS port.

package main

import (
	"fmt"
	"os"
	"sort"
	"strings"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/collections"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	tsjson "github.com/microsoft/TypeScript/tsc/internal/json"
	"github.com/microsoft/TypeScript/tsc/internal/tsoptions"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
	"github.com/microsoft/TypeScript/tsc/internal/vfs/osvfs"
)

type diagnosticRecord struct {
	File       *string   `json:"file"`
	Code       int       `json:"code"`
	Pos        int       `json:"pos"`
	Len        int       `json:"len"`
	Category   int       `json:"category"`
	MessageKey string    `json:"messageKey"`
	Args       *[]string `json:"args"`
}

type projectReferenceRecord struct {
	Path         string `json:"path"`
	OriginalPath string `json:"originalPath"`
	Circular     bool   `json:"circular"`
}

type wildcardDirectoryRecord struct {
	Directory string `json:"directory"`
	Recursive bool   `json:"recursive"`
}

type pathMappingRecord struct {
	Pattern string    `json:"pattern"`
	Targets *[]string `json:"targets"`
}

type compilerOptionsRecord struct {
	Target                           int                  `json:"target"`
	Module                           int                  `json:"module"`
	ModuleResolution                 int                  `json:"moduleResolution"`
	Jsx                              int                  `json:"jsx"`
	NewLine                          int                  `json:"newLine"`
	ModuleDetection                  int                  `json:"moduleDetection"`
	Strict                           int                  `json:"strict"`
	NoUnusedLocals                   int                  `json:"noUnusedLocals"`
	NoUnusedParameters               int                  `json:"noUnusedParameters"`
	UseDefineForClassFields          int                  `json:"useDefineForClassFields"`
	IsolatedModules                  int                  `json:"isolatedModules"`
	ESModuleInterop                  int                  `json:"esModuleInterop"`
	SkipLibCheck                     int                  `json:"skipLibCheck"`
	NoEmit                           int                  `json:"noEmit"`
	ForceConsistentCasingInFileNames int                  `json:"forceConsistentCasingInFileNames"`
	AllowJs                          int                  `json:"allowJs"`
	CheckJs                          int                  `json:"checkJs"`
	ResolveJsonModule                int                  `json:"resolveJsonModule"`
	Composite                        int                  `json:"composite"`
	Declaration                      int                  `json:"declaration"`
	DeclarationMap                   int                  `json:"declarationMap"`
	SourceMap                        int                  `json:"sourceMap"`
	Incremental                      int                  `json:"incremental"`
	EmitDeclarationOnly              int                  `json:"emitDeclarationOnly"`
	Lib                              *[]string            `json:"lib"`
	Types                            *[]string            `json:"types"`
	CustomConditions                 *[]string            `json:"customConditions"`
	ModuleSuffixes                   *[]string            `json:"moduleSuffixes"`
	RootDirs                         *[]string            `json:"rootDirs"`
	TypeRoots                        *[]string            `json:"typeRoots"`
	Paths                            *[]pathMappingRecord `json:"paths"`
	Plugins                          *[]string            `json:"plugins"`
	PathsBasePath                    string               `json:"pathsBasePath"`
	ConfigFilePath                   string               `json:"configFilePath"`
	OutDir                           string               `json:"outDir"`
	DeclarationDir                   string               `json:"declarationDir"`
	RootDir                          string               `json:"rootDir"`
	BaseUrl                          string               `json:"baseUrl"`
	TsBuildInfoFile                  string               `json:"tsBuildInfoFile"`
	OutFile                          string               `json:"outFile"`
	SourceRoot                       string               `json:"sourceRoot"`
	MapRoot                          string               `json:"mapRoot"`
	Project                          string               `json:"project"`
	Locale                           string               `json:"locale"`
	JsxFactory                       string               `json:"jsxFactory"`
	JsxFragmentFactory               string               `json:"jsxFragmentFactory"`
	JsxImportSource                  string               `json:"jsxImportSource"`
	ReactNamespace                   string               `json:"reactNamespace"`
	IgnoreDeprecations               string               `json:"ignoreDeprecations"`
	MaxNodeModuleJsDepth             *int                 `json:"maxNodeModuleJsDepth"`
}

type typeAcquisitionRecord struct {
	Enable                              int       `json:"enable"`
	Include                             *[]string `json:"include"`
	Exclude                             *[]string `json:"exclude"`
	DisableFilenameBasedTypeAcquisition int       `json:"disableFilenameBasedTypeAcquisition"`
}

type projectSnapshot struct {
	SchemaVersion                 int                        `json:"schemaVersion"`
	Config                        string                     `json:"config"`
	CommandLinePresent            bool                       `json:"commandLinePresent"`
	CaseSensitivity               *string                    `json:"caseSensitivity"`
	ConfigName                    *string                    `json:"configName"`
	ConfigFileName                *string                    `json:"configFileName"`
	BaseDirectory                 *string                    `json:"baseDirectory"`
	FileCount                     int                        `json:"fileCount"`
	FileNames                     *[]string                  `json:"fileNames"`
	LiteralFileNames              *[]string                  `json:"literalFileNames"`
	LiteralFileNamesLength        int                        `json:"literalFileNamesLength"`
	ExtendedSourceFiles           *[]string                  `json:"extendedSourceFiles"`
	CompileOnSave                 bool                       `json:"compileOnSave"`
	ProjectReferences             *[]projectReferenceRecord  `json:"projectReferences"`
	ResolvedProjectReferencePaths *[]string                  `json:"resolvedProjectReferencePaths"`
	WildcardDirectories           *[]wildcardDirectoryRecord `json:"wildcardDirectories"`
	CompilerOptions               *compilerOptionsRecord     `json:"compilerOptions"`
	TypeAcquisition               *typeAcquisitionRecord     `json:"typeAcquisition"`
	Errors                        []diagnosticRecord         `json:"errors"`
	ConfigFileParsingDiagnostics  *[]diagnosticRecord        `json:"configFileParsingDiagnostics"`
	Raw                           any                        `json:"raw"`
}

type probeArguments struct {
	Root            string
	Config          string
	ExistingOptions bool
	CommandLine     []string
	RawNullOptions  []string
}

func main() {
	if err := run(); err != nil {
		fmt.Fprintln(os.Stderr, "project-corpus-go-probe:", err)
		os.Exit(2)
	}
}

func run() error {
	args, err := parseArguments(os.Args[1:])
	if err != nil {
		return err
	}
	rootText := strings.TrimRight(tspath.NormalizeSlashes(args.Root), "/")
	rootDir := tspath.RootedDirectoryPathFromAbsolute(rootText)
	configFileName := rootDir.ResolveFile(args.Config)
	root := strings.TrimRight(rootDir.AsString(), "/")
	fs := osvfs.FS()
	host := tsoptions.NewDefaultParseConfigHost(fs)
	var existingOptions *core.CompilerOptions
	var existingOptionsRaw *collections.OrderedMap[string, any]
	if args.ExistingOptions {
		commandLine := tsoptions.ParseCommandLine(args.CommandLine, fs, rootDir)
		existingOptions = commandLine.CompilerOptions()
		raw, ok := commandLine.Raw.(*collections.OrderedMap[string, any])
		if !ok || raw == nil {
			raw = collections.NewOrderedMapWithSizeHint[string, any](0)
		}
		for _, key := range args.RawNullOptions {
			raw.Set(key, nil)
		}
		existingOptionsRaw = collections.NewOrderedMapWithSizeHint[string, any](1)
		existingOptionsRaw.Set("compilerOptions", raw)
	}
	parsed, entryErrors := tsoptions.GetParsedCommandLineOfConfigFile(configFileName, existingOptions, existingOptionsRaw, host, nil)

	result := projectSnapshot{
		SchemaVersion:          1,
		Config:                 portableRooted(configFileName.AsString(), root),
		CommandLinePresent:     parsed != nil,
		FileCount:              0,
		LiteralFileNamesLength: 0,
		Errors:                 collectDiagnostics(entryErrors, root),
	}
	caseSensitivity := fs.CaseSensitivity().IsCaseSensitive()
	caseSensitivityText := "case-insensitive"
	if caseSensitivity {
		caseSensitivityText = "case-sensitive"
	}
	result.CaseSensitivity = &caseSensitivityText
	if parsed != nil {
		configName := portableRooted(parsed.ConfigName().AsString(), root)
		configFile := portableRooted(parsed.ConfigFileName().AsString(), root)
		baseDirectory := portableRooted(parsed.BaseDirectory().AsString(), root)
		result.ConfigName = &configName
		result.ConfigFileName = &configFile
		result.BaseDirectory = &baseDirectory
		fileNames := parsed.FileNames()
		result.FileCount = len(fileNames)
		var relativeFileNames []string
		if fileNames != nil {
			relativeFileNames = make([]string, 0, len(fileNames))
			for _, fileName := range fileNames {
				relativeFileNames = append(relativeFileNames, relativeRooted(fileName.AsString(), root))
			}
		}
		result.FileNames = nullableSlice(relativeFileNames)
		literalNames := parsed.LiteralFileNames()
		if literalNames != nil {
			relativeLiteralNames := make([]string, 0, len(literalNames))
			for _, fileName := range literalNames {
				relativeLiteralNames = append(relativeLiteralNames, relativeRooted(fileName.AsString(), root))
			}
			result.LiteralFileNames = nullableSlice(relativeLiteralNames)
			result.LiteralFileNamesLength = len(literalNames)
		}
		result.ExtendedSourceFiles = rootedPaths(parsed.ExtendedSourceFiles(), root, false)
		result.CompileOnSave = parsed.CompileOnSave != nil && *parsed.CompileOnSave
		if references := parsed.ProjectReferences(); references != nil {
			records := make([]projectReferenceRecord, 0, len(references))
			for _, reference := range references {
				records = append(records, projectReferenceRecord{
					Path:         portableRooted(reference.Path.AsString(), root),
					OriginalPath: portableMaybeRooted(reference.OriginalPath, root),
					Circular:     reference.Circular,
				})
			}
			result.ProjectReferences = nullableSlice(records)
		}
		result.ResolvedProjectReferencePaths = rootedPaths(parsed.ResolvedProjectReferencePaths(), root, false)
		result.WildcardDirectories = collectWildcardDirectories(parsed, root)
		result.CompilerOptions = collectCompilerOptions(parsed.CompilerOptions(), root)
		result.TypeAcquisition = collectTypeAcquisition(parsed.TypeAcquisition())
		result.ConfigFileParsingDiagnostics = nullableSlice(collectDiagnostics(parsed.GetConfigFileParsingDiagnostics(), root))
		result.Raw = parsed.Raw
	}

	encoded, err := tsjson.Marshal(result)
	if err != nil {
		return fmt.Errorf("encode snapshot: %w", err)
	}
	if _, err := os.Stdout.Write(append(encoded, '\n')); err != nil {
		return err
	}
	return nil
}

func parseArguments(args []string) (probeArguments, error) {
	result := probeArguments{}
	for index := 0; index < len(args); index++ {
		switch args[index] {
		case "--root":
			if index+1 >= len(args) || result.Root != "" {
				return probeArguments{}, fmt.Errorf("missing or duplicate --root")
			}
			index++
			result.Root = args[index]
		case "--config":
			if index+1 >= len(args) || result.Config != "" {
				return probeArguments{}, fmt.Errorf("missing or duplicate --config")
			}
			index++
			result.Config = args[index]
		case "--existing-options":
			result.ExistingOptions = true
		case "--command-line":
			if index+1 >= len(args) {
				return probeArguments{}, fmt.Errorf("missing value for --command-line")
			}
			index++
			result.CommandLine = append(result.CommandLine, args[index])
		case "--raw-null-option":
			if index+1 >= len(args) {
				return probeArguments{}, fmt.Errorf("missing value for --raw-null-option")
			}
			index++
			result.RawNullOptions = append(result.RawNullOptions, args[index])
		default:
			return probeArguments{}, fmt.Errorf("unknown argument %q", args[index])
		}
	}
	if result.Root == "" || result.Config == "" {
		return probeArguments{}, fmt.Errorf("usage: go-probe --root <directory> --config <project-relative-config> [--existing-options] [--command-line <arg>]... [--raw-null-option <name>]...")
	}
	return result, nil
}

func collectCompilerOptions(options *core.CompilerOptions, root string) *compilerOptionsRecord {
	if options == nil {
		return nil
	}
	result := &compilerOptionsRecord{
		Target:                           int(options.Target),
		Module:                           int(options.Module),
		ModuleResolution:                 int(options.ModuleResolution),
		Jsx:                              int(options.Jsx),
		NewLine:                          int(options.NewLine),
		ModuleDetection:                  int(options.ModuleDetection),
		Strict:                           int(options.Strict),
		NoUnusedLocals:                   int(options.NoUnusedLocals),
		NoUnusedParameters:               int(options.NoUnusedParameters),
		UseDefineForClassFields:          int(options.UseDefineForClassFields),
		IsolatedModules:                  int(options.IsolatedModules),
		ESModuleInterop:                  int(options.ESModuleInterop),
		SkipLibCheck:                     int(options.SkipLibCheck),
		NoEmit:                           int(options.NoEmit),
		ForceConsistentCasingInFileNames: int(options.ForceConsistentCasingInFileNames),
		AllowJs:                          int(options.AllowJs),
		CheckJs:                          int(options.CheckJs),
		ResolveJsonModule:                int(options.ResolveJsonModule),
		Composite:                        int(options.Composite),
		Declaration:                      int(options.Declaration),
		DeclarationMap:                   int(options.DeclarationMap),
		SourceMap:                        int(options.SourceMap),
		Incremental:                      int(options.Incremental),
		EmitDeclarationOnly:              int(options.EmitDeclarationOnly),
		Lib:                              cloneStrings(options.Lib),
		Types:                            cloneStrings(options.Types),
		CustomConditions:                 cloneStrings(options.CustomConditions),
		ModuleSuffixes:                   cloneStrings(options.ModuleSuffixes),
		RootDirs:                         rootedDirectoryPaths(options.RootDirs, root),
		TypeRoots:                        rootedDirectoryPaths(options.TypeRoots, root),
		Paths:                            collectPaths(options.Paths),
		Plugins:                          collectPlugins(options.Plugins),
		PathsBasePath:                    portableRooted(options.PathsBasePath.AsString(), root),
		ConfigFilePath:                   portableRooted(options.ConfigFilePath.AsString(), root),
		OutDir:                           portableRooted(options.OutDir.AsString(), root),
		DeclarationDir:                   portableRooted(options.DeclarationDir.AsString(), root),
		RootDir:                          portableRooted(options.RootDir.AsString(), root),
		BaseUrl:                          portableRooted(options.BaseUrl.AsString(), root),
		TsBuildInfoFile:                  portableRooted(options.TsBuildInfoFile.AsString(), root),
		OutFile:                          portableRooted(options.OutFile.AsString(), root),
		SourceRoot:                       portableMaybeRooted(options.SourceRoot.AsString(), root),
		MapRoot:                          portableMaybeRooted(options.MapRoot.AsString(), root),
		Project:                          portableRooted(options.Project.AsString(), root),
		Locale:                           options.Locale,
		JsxFactory:                       options.JsxFactory,
		JsxFragmentFactory:               options.JsxFragmentFactory,
		JsxImportSource:                  options.JsxImportSource,
		ReactNamespace:                   options.ReactNamespace,
		IgnoreDeprecations:               options.IgnoreDeprecations,
		MaxNodeModuleJsDepth:             options.MaxNodeModuleJsDepth,
	}
	return result
}

func collectTypeAcquisition(options *core.TypeAcquisition) *typeAcquisitionRecord {
	if options == nil {
		return nil
	}
	return &typeAcquisitionRecord{
		Enable:                              int(options.Enable),
		Include:                             cloneStrings(options.Include),
		Exclude:                             cloneStrings(options.Exclude),
		DisableFilenameBasedTypeAcquisition: int(options.DisableFilenameBasedTypeAcquisition),
	}
}

func collectPaths(paths *collectionsOrderedMapStringSlice) *[]pathMappingRecord {
	if paths == nil {
		return nil
	}
	result := make([]pathMappingRecord, 0)
	for pattern, targets := range paths.Entries() {
		result = append(result, pathMappingRecord{
			Pattern: pattern,
			Targets: cloneStrings(targets),
		})
	}
	return &result
}

// Alias keeps the imported generic ordered map type readable in helper signatures.
type collectionsOrderedMapStringSlice = collections.OrderedMap[string, []string]

func collectPlugins(plugins []core.PluginImport) *[]string {
	if plugins == nil {
		return nil
	}
	result := make([]string, 0, len(plugins))
	for _, plugin := range plugins {
		result = append(result, plugin.Name)
	}
	return &result
}

func cloneStrings(values []string) *[]string {
	if values == nil {
		return nil
	}
	result := append([]string{}, values...)
	return &result
}

func rootedDirectoryPaths(values []tspath.RootedDirectoryPath, root string) *[]string {
	if values == nil {
		return nil
	}
	result := make([]string, 0, len(values))
	for _, value := range values {
		result = append(result, portableRooted(value.AsString(), root))
	}
	return &result
}

func rootedPaths(values []tspath.RootedFilePath, root string, relative bool) *[]string {
	if values == nil {
		return nil
	}
	result := make([]string, 0, len(values))
	for _, value := range values {
		if relative {
			result = append(result, relativeRooted(value.AsString(), root))
		} else {
			result = append(result, portableRooted(value.AsString(), root))
		}
	}
	return &result
}

func collectWildcardDirectories(parsed *tsoptions.ParsedCommandLine, root string) *[]wildcardDirectoryRecord {
	directories := parsed.WildcardDirectories()
	if directories == nil {
		return nil
	}
	result := make([]wildcardDirectoryRecord, 0, len(directories))
	for directory, recursive := range directories {
		result = append(result, wildcardDirectoryRecord{
			Directory: portableRooted(directory.AsString(), root),
			Recursive: recursive,
		})
	}
	sort.Slice(result, func(i, j int) bool {
		return result[i].Directory < result[j].Directory
	})
	return &result
}

func nullableSlice[T any](values []T) *[]T {
	if values == nil {
		return nil
	}
	result := append([]T{}, values...)
	return &result
}

func collectDiagnostics(values []*ast.Diagnostic, root string) []diagnosticRecord {
	result := make([]diagnosticRecord, 0, len(values))
	for _, value := range values {
		var file *string
		if value.File() != nil {
			normalized := portableRooted(value.File().FileName().AsString(), root)
			file = &normalized
		}
		var args *[]string
		if value.MessageArgs() != nil {
			items := make([]string, 0, len(value.MessageArgs()))
			for _, arg := range value.MessageArgs() {
				items = append(items, portableMaybeRooted(arg, root))
			}
			args = nullableSlice(items)
		}
		result = append(result, diagnosticRecord{
			File:       file,
			Code:       int(value.Code()),
			Pos:        value.Pos(),
			Len:        value.Len(),
			Category:   int(value.Category()),
			MessageKey: string(value.MessageKey()),
			Args:       args,
		})
	}
	return result
}

func portableRooted(value string, root string) string {
	if value == "" {
		return ""
	}
	normalized := strings.ReplaceAll(value, "\\", "/")
	normalizedRoot := strings.TrimRight(strings.ReplaceAll(root, "\\", "/"), "/")
	if strings.EqualFold(normalized, normalizedRoot) {
		return "<ROOT>"
	}
	prefix := normalizedRoot + "/"
	if len(normalized) >= len(prefix) && strings.EqualFold(normalized[:len(prefix)], prefix) {
		return "<ROOT>" + normalized[len(normalizedRoot):]
	}
	return "<OUTSIDE>"
}

func portableMaybeRooted(value string, root string) string {
	if value == "" {
		return ""
	}
	normalized := strings.ReplaceAll(value, "\\", "/")
	if tspath.GetRootLength(normalized) > 0 {
		return portableRooted(normalized, root)
	}
	normalizedRoot := strings.TrimRight(strings.ReplaceAll(root, "\\", "/"), "/")
	if normalizedRoot == "" {
		return normalized
	}
	lowerValue := strings.ToLower(normalized)
	lowerRoot := strings.ToLower(normalizedRoot)
	for {
		index := strings.Index(lowerValue, lowerRoot)
		if index < 0 {
			return normalized
		}
		normalized = normalized[:index] + "<ROOT>" + normalized[index+len(normalizedRoot):]
		lowerValue = strings.ToLower(normalized)
	}
}

func relativeRooted(value string, root string) string {
	normalized := strings.ReplaceAll(value, "\\", "/")
	normalizedRoot := strings.TrimRight(strings.ReplaceAll(root, "\\", "/"), "/")
	if strings.EqualFold(normalized, normalizedRoot) {
		return "."
	}
	prefix := normalizedRoot + "/"
	if len(normalized) >= len(prefix) && strings.EqualFold(normalized[:len(prefix)], prefix) {
		return normalized[len(prefix):]
	}
	return "<OUTSIDE>"
}
