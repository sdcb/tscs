// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Real project, parser, and default-resolver probe over the read-only upstream
// packages. Import and export statements are resolved in source order.

package main

import (
	"encoding/json"
	"fmt"
	"os"
	"strings"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/collections"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/module"
	"github.com/microsoft/TypeScript/tsc/internal/parser"
	"github.com/microsoft/TypeScript/tsc/internal/tsoptions"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
	"github.com/microsoft/TypeScript/tsc/internal/vfs"
	"github.com/microsoft/TypeScript/tsc/internal/vfs/osvfs"
)

type diagnosticRecord struct {
	Code       int    `json:"code"`
	Pos        int    `json:"pos"`
	End        int    `json:"end"`
	Category   int    `json:"category"`
	Source     string `json:"source"`
	MessageKey string `json:"messageKey"`
	Message    string `json:"message"`
}

type packageIdRecord struct {
	Name             string `json:"name"`
	SubModuleName    string `json:"subModuleName"`
	Version          string `json:"version"`
	PeerDependencies string `json:"peerDependencies"`
	Text             string `json:"text"`
}

type importRecord struct {
	Index                      int                `json:"index"`
	StatementKind              int                `json:"statementKind"`
	StatementPos               int                `json:"statementPos"`
	StatementEnd               int                `json:"statementEnd"`
	ModuleName                 string             `json:"moduleName"`
	Pos                        int                `json:"pos"`
	End                        int                `json:"end"`
	IsTypeOnly                 bool               `json:"isTypeOnly"`
	ResolutionMode             int                `json:"resolutionMode"`
	ResolutionOK               bool               `json:"resolutionOk"`
	ResolutionErrorKind        string             `json:"resolutionErrorKind"`
	ResolutionErrorType        string             `json:"resolutionErrorType"`
	ResolutionErrorMessage     string             `json:"resolutionErrorMessage"`
	Resolved                   bool               `json:"resolved"`
	ResolvedFileName           string             `json:"resolvedFileName"`
	ResolvedPath               string             `json:"resolvedPath"`
	OriginalPath               string             `json:"originalPath"`
	Extension                  string             `json:"extension"`
	ResolvedUsingTsExtension   bool               `json:"resolvedUsingTsExtension"`
	ResolvedUsingExtraExts     bool               `json:"resolvedUsingExtraExtensions"`
	IsExternalLibraryImport    bool               `json:"isExternalLibraryImport"`
	IsCustomResolution         bool               `json:"isCustomResolution"`
	PackageID                  packageIdRecord    `json:"packageId"`
	AlternateResult            string             `json:"alternateResult"`
	UnclaimedContentMapperFile string             `json:"unclaimedContentMapperFile"`
	ResolutionDiagnostics      []diagnosticRecord `json:"resolutionDiagnostics"`
	TraceCount                 int                `json:"traceCount"`
}

type fileRecord struct {
	File         string         `json:"file"`
	ScriptKind   int            `json:"scriptKind"`
	OK           bool           `json:"ok"`
	ErrorKind    string         `json:"errorKind"`
	ErrorType    string         `json:"errorType"`
	ErrorMessage string         `json:"errorMessage"`
	Imports      []importRecord `json:"imports"`
}

type pathMappingRecord struct {
	Pattern string    `json:"pattern"`
	Targets *[]string `json:"targets"`
}

type compilerOptionsRecord struct {
	Target                     int                  `json:"target"`
	Module                     int                  `json:"module"`
	ModuleResolution           int                  `json:"moduleResolution"`
	AllowJS                    int                  `json:"allowJs"`
	CheckJS                    int                  `json:"checkJs"`
	ResolveJSONModule          int                  `json:"resolveJsonModule"`
	ModuleDetection            int                  `json:"moduleDetection"`
	JSX                        int                  `json:"jsx"`
	AllowImportingTSExtensions int                  `json:"allowImportingTsExtensions"`
	RewriteRelativeImportExts  int                  `json:"rewriteRelativeImportExtensions"`
	PreserveSymlinks           int                  `json:"preserveSymlinks"`
	NoDTSResolution            int                  `json:"noDtsResolution"`
	ResolvePackageJSONExports  int                  `json:"resolvePackageJsonExports"`
	ResolvePackageJSONImports  int                  `json:"resolvePackageJsonImports"`
	VerbatimModuleSyntax       int                  `json:"verbatimModuleSyntax"`
	TraceResolution            int                  `json:"traceResolution"`
	CustomConditions           *[]string            `json:"customConditions"`
	ModuleSuffixes             *[]string            `json:"moduleSuffixes"`
	RootDirs                   *[]string            `json:"rootDirs"`
	TypeRoots                  *[]string            `json:"typeRoots"`
	Paths                      *[]pathMappingRecord `json:"paths"`
	BaseURL                    string               `json:"baseUrl"`
	PathsBasePath              string               `json:"pathsBasePath"`
	ConfigFilePath             string               `json:"configFilePath"`
}

type snapshot struct {
	SchemaVersion   int                    `json:"schemaVersion"`
	CaseSensitivity string                 `json:"caseSensitivity"`
	ProjectLoaded   bool                   `json:"projectLoaded"`
	EntryErrorCount int                    `json:"entryErrorCount"`
	CompilerOptions *compilerOptionsRecord `json:"compilerOptions"`
	FileCount       int                    `json:"fileCount"`
	ImportCount     int                    `json:"importCount"`
	ResolvedCount   int                    `json:"resolvedCount"`
	UnresolvedCount int                    `json:"unresolvedCount"`
	Files           []fileRecord           `json:"files"`
}

type corpusResolutionHost struct {
	currentDirectory tspath.RootedDirectoryPath
}

func (h *corpusResolutionHost) FS() vfs.FS {
	return osvfs.FS()
}

func (h *corpusResolutionHost) GetCurrentDirectory() tspath.RootedDirectoryPath {
	return h.currentDirectory
}

type collectionsOrderedMapStringSlice = collections.OrderedMap[string, []string]

func main() {
	if err := run(); err != nil {
		fmt.Fprintln(os.Stderr, "module-corpus-go-probe:", err)
		os.Exit(2)
	}
}

func run() error {
	rootArg, configArg, err := parseArguments(os.Args[1:])
	if err != nil {
		return err
	}
	rootText := strings.TrimRight(tspath.NormalizeSlashes(rootArg), "/")
	rootDir := tspath.RootedDirectoryPathFromAbsolute(rootText)
	configFileName := rootDir.ResolveFile(configArg)
	root := strings.TrimRight(rootDir.AsString(), "/")
	fs := osvfs.FS()
	caseSensitive := fs.CaseSensitivity().IsCaseSensitive()
	caseText := "case-insensitive"
	if caseSensitive {
		caseText = "case-sensitive"
	}

	host := tsoptions.NewDefaultParseConfigHost(fs)
	parsed, entryErrors := tsoptions.GetParsedCommandLineOfConfigFile(configFileName, nil, nil, host, nil)
	result := snapshot{
		SchemaVersion:   1,
		CaseSensitivity: caseText,
		ProjectLoaded:   parsed != nil,
		EntryErrorCount: len(entryErrors),
		Files:           []fileRecord{},
	}
	if parsed != nil {
		options := parsed.CompilerOptions()
		result.CompilerOptions = collectCompilerOptions(options, root)
		files := parsed.FileNames()
		result.FileCount = len(files)
		resolutionHost := &corpusResolutionHost{currentDirectory: parsed.BaseDirectory()}
		resolver := module.NewResolver(module.ResolverOptions{
			Host:            resolutionHost,
			CompilerOptions: options,
		})
		result.Files = make([]fileRecord, 0, len(files))
		for _, fileName := range files {
			record := buildFileRecord(fileName, options, root, resolutionHost, resolver)
			result.Files = append(result.Files, record)
			for _, imp := range record.Imports {
				result.ImportCount++
				if imp.Resolved {
					result.ResolvedCount++
				} else {
					result.UnresolvedCount++
				}
			}
		}
	}

	encoder := json.NewEncoder(os.Stdout)
	encoder.SetEscapeHTML(false)
	if err := encoder.Encode(result); err != nil {
		return fmt.Errorf("encode snapshot: %w", err)
	}
	return nil
}

func parseArguments(args []string) (string, string, error) {
	var root, config string
	for index := 0; index < len(args); index++ {
		switch args[index] {
		case "--root":
			if index+1 >= len(args) || root != "" {
				return "", "", fmt.Errorf("missing or duplicate --root")
			}
			index++
			root = args[index]
		case "--config":
			if index+1 >= len(args) || config != "" {
				return "", "", fmt.Errorf("missing or duplicate --config")
			}
			index++
			config = args[index]
		default:
			return "", "", fmt.Errorf("unknown argument %q", args[index])
		}
	}
	if root == "" || config == "" {
		return "", "", fmt.Errorf("usage: module-corpus-go-probe --root <directory> --config <project-relative-config>")
	}
	return root, config, nil
}

func buildFileRecord(
	fileName tspath.RootedFilePath,
	options *core.CompilerOptions,
	root string,
	host *corpusResolutionHost,
	resolver *module.DefaultResolver,
) (record fileRecord) {
	record = fileRecord{
		File:    relativeRooted(fileName.AsString(), root),
		OK:      true,
		Imports: []importRecord{},
	}
	defer func() {
		if recovered := recover(); recovered != nil {
			record.OK = false
			record.ErrorKind = "panic"
			record.ErrorType = fmt.Sprintf("%T", recovered)
			record.ErrorMessage = sanitizeMessage(fmt.Sprint(recovered), root)
			record.Imports = []importRecord{}
		}
	}()

	data, err := os.ReadFile(fileName.AsString())
	if err != nil {
		record.OK = false
		record.ErrorKind = "io"
		record.ErrorType = fmt.Sprintf("%T", err)
		record.ErrorMessage = sanitizeMessage(err.Error(), root)
		return record
	}
	fs := host.FS()
	scriptKind := core.GetScriptKindFromFileName(fileName)
	record.ScriptKind = int(scriptKind)
	if scriptKind == core.ScriptKindUnknown {
		record.OK = false
		record.ErrorKind = "unsupported_script_kind"
		record.ErrorMessage = "unsupported script extension for " + fileName.BaseName()
		return record
	}

	metadata := loadSourceFileMetaData(fileName, options, host, resolver)
	parseOptions := ast.SourceFileParseOptions{
		FileName:                       fileName,
		PathKey:                        fs.CaseSensitivity().PathKey(fileName.AsPath()),
		ExternalModuleIndicatorOptions: ast.GetExternalModuleIndicatorOptions(fileName, options, metadata),
	}
	source := parser.ParseSourceFile(parseOptions, string(data), scriptKind)
	record.Imports = collectImports(source, fileName, options, metadata, root, resolver)
	return record
}

func loadSourceFileMetaData(
	fileName tspath.RootedFilePath,
	options *core.CompilerOptions,
	host *corpusResolutionHost,
	resolver *module.DefaultResolver,
) ast.SourceFileMetaData {
	packageScope := resolver.GetResolutionData().NewResolver(host).GetPackageScopeForPath(fileName.Directory())
	moduleResolution := options.GetModuleResolutionKind()
	packageJSONType := ""
	packageJSONDirectory := tspath.RootedDirectoryPath("")
	if packageScope.Exists() {
		packageJSONDirectory = packageScope.PackageDirectory.AsDirectoryPath()
		if value, ok := packageScope.Contents.Type.GetValue(); ok {
			if !fileName.ExtensionIsOneOf([]string{
				tspath.ExtensionMts,
				tspath.ExtensionCts,
				tspath.ExtensionMjs,
				tspath.ExtensionCjs,
			}) && core.ModuleResolutionKindNode16 <= moduleResolution && moduleResolution <= core.ModuleResolutionKindNodeNext ||
				fileName.ContainsLowercaseDirectorySequence("/node_modules/") {
				packageJSONType = value
			}
		}
	}
	return ast.SourceFileMetaData{
		PackageJsonType:      packageJSONType,
		PackageJsonDirectory: packageJSONDirectory,
		ImpliedNodeFormat:    ast.GetImpliedNodeFormatForFile(fileName, packageJSONType),
	}
}

func collectImports(
	source *ast.SourceFile,
	fileName tspath.RootedFilePath,
	options *core.CompilerOptions,
	metadata ast.SourceFileMetaData,
	root string,
	resolver *module.DefaultResolver,
) []importRecord {
	records := []importRecord{}
	if source.Statements == nil {
		return records
	}
	for _, statement := range source.Statements.Nodes {
		if statement == nil {
			continue
		}
		var specifier *ast.Node
		var isTypeOnly bool
		var importEquals bool
		var overrideMode core.ResolutionMode
		var overrideOK bool
		switch statement.Kind {
		case ast.KindImportDeclaration, ast.KindJSImportDeclaration:
			declaration := statement.AsImportDeclaration()
			specifier = declaration.ModuleSpecifier
			if declaration.ImportClause != nil {
				isTypeOnly = declaration.ImportClause.AsImportClause().PhaseModifier == ast.KindTypeKeyword
			}
			overrideMode, overrideOK = resolutionModeOverride(declaration.Attributes)
		case ast.KindExportDeclaration:
			declaration := statement.AsExportDeclaration()
			specifier = declaration.ModuleSpecifier
			isTypeOnly = declaration.IsTypeOnly
			overrideMode, overrideOK = resolutionModeOverride(declaration.Attributes)
		case ast.KindImportEqualsDeclaration:
			declaration := statement.AsImportEqualsDeclaration()
			isTypeOnly = declaration.IsTypeOnly
			importEquals = true
			if declaration.ModuleReference != nil && declaration.ModuleReference.Kind == ast.KindExternalModuleReference {
				specifier = declaration.ModuleReference.AsExternalModuleReference().Expression
			}
		default:
			continue
		}
		if specifier == nil || specifier.Kind != ast.KindStringLiteral {
			continue
		}
		moduleName := specifier.Text()
		if moduleName == "" {
			continue
		}

		affectsResolution := importSyntaxAffectsModuleResolution(options)
		resolutionMode := core.ResolutionModeNone
		if importEquals {
			if affectsResolution {
				resolutionMode = core.ResolutionModeCommonJS
			}
		} else if isTypeOnly && overrideOK {
			resolutionMode = overrideMode
		} else if affectsResolution {
			resolutionMode = ast.GetEmitModuleFormatOfFileWorker(fileName, options, metadata)
		}

		resolved, traceCount, resolutionErr, errorKind, errorType, errorMessage := callResolver(
			resolver, moduleName, fileName, resolutionMode, root)
		record := importRecord{
			Index:                  len(records),
			StatementKind:          int(statement.Kind),
			StatementPos:           statement.Pos(),
			StatementEnd:           statement.End(),
			ModuleName:             moduleName,
			Pos:                    specifier.Pos(),
			End:                    specifier.End(),
			IsTypeOnly:             isTypeOnly,
			ResolutionMode:         int(resolutionMode),
			ResolutionOK:           resolutionErr == nil && errorKind == "",
			ResolutionErrorKind:    errorKind,
			ResolutionErrorType:    errorType,
			ResolutionErrorMessage: errorMessage,
			ResolutionDiagnostics:  []diagnosticRecord{},
			TraceCount:             traceCount,
		}
		var packageID module.PackageId
		if resolved != nil {
			record.Resolved = resolved.IsResolved()
			record.ResolvedFileName = portableRooted(resolved.ResolvedFileName.AsString(), root)
			record.ResolvedPath = portableRooted(resolved.ResolvedPath.AsString(), root)
			record.OriginalPath = portableRooted(resolved.OriginalPath.AsString(), root)
			record.Extension = resolved.Extension
			record.ResolvedUsingTsExtension = resolved.ResolvedUsingTsExtension
			record.ResolvedUsingExtraExts = resolved.ResolvedUsingExtraExtensions
			record.IsExternalLibraryImport = resolved.IsExternalLibraryImport
			record.IsCustomResolution = resolved.IsCustomResolution
			packageID = resolved.PackageId
			record.AlternateResult = portableRooted(resolved.AlternateResult.AsString(), root)
			record.UnclaimedContentMapperFile = portableRooted(resolved.UnclaimedContentMapperFile.AsString(), root)
			record.ResolutionDiagnostics = collectDiagnostics(resolved.ResolutionDiagnostics)
		}
		record.PackageID = packageIdRecord{
			Name:             packageID.Name,
			SubModuleName:    packageID.SubModuleName,
			Version:          packageID.Version,
			PeerDependencies: packageID.PeerDependencies,
			Text:             packageID.String(),
		}
		records = append(records, record)
	}
	return records
}

func callResolver(
	resolver *module.DefaultResolver,
	moduleName string,
	fileName tspath.RootedFilePath,
	resolutionMode core.ResolutionMode,
	root string,
) (
	result *module.ResolvedModule,
	traceCount int,
	err error,
	errorKind string,
	errorType string,
	errorMessage string,
) {
	defer func() {
		if recovered := recover(); recovered != nil {
			result = nil
			traceCount = 0
			err = nil
			errorKind = "panic"
			errorType = fmt.Sprintf("%T", recovered)
			errorMessage = sanitizeMessage(fmt.Sprint(recovered), root)
		}
	}()
	var trace []module.DiagAndArgs
	result, trace, err = resolver.ResolveModuleName(moduleName, fileName, resolutionMode, nil)
	traceCount = len(trace)
	if err != nil {
		errorKind = "error"
		errorType = fmt.Sprintf("%T", err)
		errorMessage = sanitizeMessage(err.Error(), root)
	}
	return
}

func resolutionModeOverride(attributes *ast.ImportAttributesNode) (core.ResolutionMode, bool) {
	if attributes == nil {
		return core.ResolutionModeNone, false
	}
	return attributes.GetResolutionModeOverride(nil)
}

func importSyntaxAffectsModuleResolution(options *core.CompilerOptions) bool {
	moduleResolution := options.GetModuleResolutionKind()
	return core.ModuleResolutionKindNode16 <= moduleResolution && moduleResolution <= core.ModuleResolutionKindNodeNext ||
		options.GetResolvePackageJsonExports() || options.GetResolvePackageJsonImports()
}

func collectDiagnostics(items []*ast.Diagnostic) []diagnosticRecord {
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
			Source:     item.Source(),
			MessageKey: string(item.MessageKey()),
			Message:    item.String(),
		})
	}
	return result
}

func collectCompilerOptions(options *core.CompilerOptions, root string) *compilerOptionsRecord {
	if options == nil {
		return nil
	}
	return &compilerOptionsRecord{
		Target:                     int(options.Target),
		Module:                     int(options.Module),
		ModuleResolution:           int(options.ModuleResolution),
		AllowJS:                    int(options.AllowJs),
		CheckJS:                    int(options.CheckJs),
		ResolveJSONModule:          int(options.ResolveJsonModule),
		ModuleDetection:            int(options.ModuleDetection),
		JSX:                        int(options.Jsx),
		AllowImportingTSExtensions: int(options.AllowImportingTsExtensions),
		RewriteRelativeImportExts:  int(options.RewriteRelativeImportExtensions),
		PreserveSymlinks:           int(options.PreserveSymlinks),
		NoDTSResolution:            int(options.NoDtsResolution),
		ResolvePackageJSONExports:  int(options.ResolvePackageJsonExports),
		ResolvePackageJSONImports:  int(options.ResolvePackageJsonImports),
		VerbatimModuleSyntax:       int(options.VerbatimModuleSyntax),
		TraceResolution:            int(options.TraceResolution),
		CustomConditions:           cloneStrings(options.CustomConditions),
		ModuleSuffixes:             cloneStrings(options.ModuleSuffixes),
		RootDirs:                   rootedDirectories(options.RootDirs, root),
		TypeRoots:                  rootedDirectories(options.TypeRoots, root),
		Paths:                      collectPaths(options.Paths),
		BaseURL:                    portableRooted(options.BaseUrl.AsString(), root),
		PathsBasePath:              portableRooted(options.PathsBasePath.AsString(), root),
		ConfigFilePath:             portableRooted(options.ConfigFilePath.AsString(), root),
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

func cloneStrings(values []string) *[]string {
	if values == nil {
		return nil
	}
	result := make([]string, len(values))
	copy(result, values)
	return &result
}

func rootedDirectories(values []tspath.RootedDirectoryPath, root string) *[]string {
	if values == nil {
		return nil
	}
	result := make([]string, len(values))
	for index, value := range values {
		result[index] = portableRooted(value.AsString(), root)
	}
	return &result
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

func sanitizeMessage(message string, root string) string {
	normalizedRoot := strings.TrimRight(strings.ReplaceAll(root, "\\", "/"), "/")
	message = strings.ReplaceAll(message, root, "<ROOT>")
	message = strings.ReplaceAll(message, strings.ReplaceAll(root, "\\", "/"), "<ROOT>")
	message = strings.ReplaceAll(message, normalizedRoot, "<ROOT>")
	return message
}
