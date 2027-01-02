// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream paths: .reference/TypeScript/tsc/internal/compiler/program.go,
// .reference/TypeScript/tsc/internal/compiler/fileloader.go,
// .reference/TypeScript/tsc/internal/compiler/host.go,
// .reference/TypeScript/tsc/internal/tsoptions/commandLineParser.go, and
// .reference/TypeScript/tsc/internal/binder/binder.go.
// Apache-2.0 modifications: original Go workload capture and canonical
// equivalence fingerprinting around the real upstream compiler and binder.
package main

import (
	"context"
	"crypto/sha256"
	"encoding/binary"
	"encoding/hex"
	"fmt"
	"hash"
	"io"
	"os"
	"path/filepath"
	"runtime"
	"sort"
	"strings"
	"time"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/bundled"
	"github.com/microsoft/TypeScript/tsc/internal/compiler"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/tsoptions"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
	"github.com/microsoft/TypeScript/tsc/internal/vfs/osvfs"
)

type workloadSummary struct {
	SchemaVersion     int    `json:"schemaVersion"`
	Corpus            string `json:"corpus"`
	Files             int    `json:"files"`
	PhysicalFiles     int    `json:"physicalFiles"`
	BundledFiles      int    `json:"bundledFiles"`
	LibFiles          int    `json:"libFiles"`
	ModuleResolutions int    `json:"moduleResolutions"`
	TypeResolutions   int    `json:"typeResolutions"`
	ConfigDiagnostics int    `json:"configDiagnostics"`
	ParseDiagnostics  int    `json:"parseDiagnostics"`
	NodeCount         int64  `json:"nodeCount"`
	TextCount         int64  `json:"textCount"`
	IdentifierCount   int64  `json:"identifierCount"`
	InputTextBytes    int64  `json:"inputTextBytes"`
	GraphDigest       string `json:"graphDigest"`
	BoundFiles        int    `json:"boundFiles"`
	SymbolCount       int64  `json:"symbolCount"`
	BindDiagnostics   int    `json:"bindDiagnostics"`
	BindDigest        string `json:"bindDigest"`
	WorkloadDigest    string `json:"workloadDigest"`
}

type loadedProject struct {
	Program  *compiler.Program
	RootText string
}

type loadMetric struct {
	ElapsedNs      int64  `json:"elapsedNs"`
	AllocatedBytes uint64 `json:"allocatedBytes"`
	FileCount      int    `json:"fileCount"`
}

type bindMetric struct {
	ElapsedNs      int64  `json:"elapsedNs"`
	AllocatedBytes uint64 `json:"allocatedBytes"`
	FileCount      int    `json:"fileCount"`
	BoundFileCount int    `json:"boundFileCount"`
}

type totalMetric struct {
	ElapsedNs      int64  `json:"elapsedNs"`
	AllocatedBytes uint64 `json:"allocatedBytes"`
	FileCount      int    `json:"fileCount"`
	BoundFileCount int    `json:"boundFileCount"`
}

type passResult struct {
	Load                   loadMetric
	Bind                   bindMetric
	Total                  totalMetric
	Summary                workloadSummary
	PhysicalFiles          []string
	ParserFactoryNodeCount int64
}

func runPass(corpus, root string) (passResult, error) {
	var beforeLoad, afterLoad, afterBind runtime.MemStats
	runtime.ReadMemStats(&beforeLoad)
	loadStart := time.Now()
	project, err := loadProject(root)
	if err != nil {
		return passResult{}, err
	}
	loadElapsed := time.Since(loadStart).Nanoseconds()
	runtime.ReadMemStats(&afterLoad)

	bindStart := time.Now()
	project.Program.BindSourceFiles()
	bindElapsed := time.Since(bindStart).Nanoseconds()
	runtime.ReadMemStats(&afterBind)

	files := project.Program.SourceFiles()
	summary, physicalFiles, parserFactoryNodeCount, err := summarizeProject(corpus, project, files)
	if err != nil {
		return passResult{}, err
	}
	loadAllocated := afterLoad.TotalAlloc - beforeLoad.TotalAlloc
	bindAllocated := afterBind.TotalAlloc - afterLoad.TotalAlloc
	return passResult{
		Load: loadMetric{
			ElapsedNs:      loadElapsed,
			AllocatedBytes: loadAllocated,
			FileCount:      summary.Files,
		},
		Bind: bindMetric{
			ElapsedNs:      bindElapsed,
			AllocatedBytes: bindAllocated,
			FileCount:      summary.Files,
			BoundFileCount: summary.BoundFiles,
		},
		Total: totalMetric{
			ElapsedNs:      loadElapsed + bindElapsed,
			AllocatedBytes: loadAllocated + bindAllocated,
			FileCount:      summary.Files,
			BoundFileCount: summary.BoundFiles,
		},
		Summary:                summary,
		PhysicalFiles:          physicalFiles,
		ParserFactoryNodeCount: parserFactoryNodeCount,
	}, nil
}

// validateWorkload performs a complete load and bind without reading timers or
// allocator counters. Measurement calls it before any warmup or measured pass.
func validateWorkload(corpus, root string, expected workloadSummary) error {
	project, err := loadProject(root)
	if err != nil {
		return err
	}
	project.Program.BindSourceFiles()
	summary, _, _, err := summarizeProject(corpus, project, project.Program.SourceFiles())
	if err != nil {
		return err
	}
	if summary != expected {
		return fmt.Errorf("expected %s, got %s", expected.WorkloadDigest, summary.WorkloadDigest)
	}
	return nil
}

func loadProject(root string) (*loadedProject, error) {
	rootText := strings.TrimRight(tspath.NormalizeSlashes(root), "/")
	rootDirectory := tspath.RootedDirectoryPathFromAbsolute(rootText)
	configFileName := rootDirectory.ResolveFile("tsconfig.json")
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
		return nil, fmt.Errorf("load project config: %s", message)
	}
	host := compiler.NewCompilerHost(fs, bundled.LibPath(), nil, nil, nil)
	program, err := compiler.NewProgram(context.Background(), compiler.ProgramOptions{
		ProgramConfig: compiler.ProgramConfig{
			Config:         parsed,
			SingleThreaded: core.TSTrue,
		},
		ProgramHosts: compiler.ProgramHosts{Host: host},
	})
	if err != nil {
		return nil, fmt.Errorf("compiler.NewProgram: %w", err)
	}
	return &loadedProject{Program: program, RootText: rootText}, nil
}

type moduleResolutionRow struct {
	File         string
	Name         string
	Mode         int
	PackageID    string
	ResolvedFile string
	ResolvedPath string
	Extension    string
	External     bool
}

type typeResolutionRow struct {
	File         string
	Name         string
	Mode         int
	PackageID    string
	ResolvedFile string
	ResolvedPath string
	OriginalPath string
	External     bool
	Primary      bool
}

func collectModuleRows(program *compiler.Program, root string) []moduleResolutionRow {
	resolvedModules := program.GetResolvedModules()
	containingKeys := make([]tspath.PathKey, 0, len(resolvedModules))
	for path := range resolvedModules {
		containingKeys = append(containingKeys, path)
	}
	sort.Slice(containingKeys, func(i, j int) bool {
		return containingKeys[i].AsString() < containingKeys[j].AsString()
	})

	var result []moduleResolutionRow
	for _, containing := range containingKeys {
		pending := make([]moduleResolutionRow, 0, len(resolvedModules[containing]))
		for cacheKey, resolved := range resolvedModules[containing] {
			row := moduleResolutionRow{
				File: normalizePath(containing.AsString(), root),
				Name: cacheKey.Name,
				Mode: int(cacheKey.Mode),
			}
			if resolved != nil {
				row.PackageID = resolved.PackageId.String()
				if resolved.IsResolved() {
					row.ResolvedFile = normalizePath(resolved.ResolvedFileName.AsString(), root)
					row.ResolvedPath = normalizePath(resolved.ResolvedPath.AsString(), root)
					row.Extension = resolved.Extension
					row.External = resolved.IsExternalLibraryImport
				}
			}
			pending = append(pending, row)
		}
		sort.Slice(pending, func(i, j int) bool {
			if pending[i].Name != pending[j].Name {
				return pending[i].Name < pending[j].Name
			}
			return pending[i].Mode < pending[j].Mode
		})
		result = append(result, pending...)
	}
	return result
}

func collectTypeRows(program *compiler.Program, root string) []typeResolutionRow {
	resolutions := program.GetResolvedTypeReferenceDirectives()
	containingKeys := make([]tspath.PathKey, 0, len(resolutions))
	for path := range resolutions {
		containingKeys = append(containingKeys, path)
	}
	sort.Slice(containingKeys, func(i, j int) bool {
		return containingKeys[i].AsString() < containingKeys[j].AsString()
	})

	var result []typeResolutionRow
	for _, containing := range containingKeys {
		pending := make([]typeResolutionRow, 0, len(resolutions[containing]))
		for cacheKey, resolved := range resolutions[containing] {
			row := typeResolutionRow{
				File: normalizePath(containing.AsString(), root),
				Name: cacheKey.Name,
				Mode: int(cacheKey.Mode),
			}
			if resolved != nil {
				row.PackageID = resolved.PackageId.String()
				if resolved.IsResolved() {
					row.ResolvedFile = normalizePath(resolved.ResolvedFileName.AsString(), root)
					row.ResolvedPath = normalizePath(resolved.ResolvedPath.AsString(), root)
					row.OriginalPath = normalizePath(resolved.OriginalPath.AsString(), root)
					row.External = resolved.IsExternalLibraryImport
					row.Primary = resolved.Primary
				}
			}
			pending = append(pending, row)
		}
		sort.Slice(pending, func(i, j int) bool {
			if pending[i].Name != pending[j].Name {
				return pending[i].Name < pending[j].Name
			}
			return pending[i].Mode < pending[j].Mode
		})
		result = append(result, pending...)
	}
	return result
}

func summarizeProject(corpus string, project *loadedProject, files []*ast.SourceFile) (workloadSummary, []string, int64, error) {
	program := project.Program
	root := project.RootText
	moduleRows := collectModuleRows(program, root)
	typeRows := collectTypeRows(program, root)
	graphHash := sha256.New()
	writeString(graphHash, "tscs-project-workload-graph-v1")
	configDiagnostics := writeDiagnosticList(graphHash, program.GetConfigFileParsingDiagnostics(), root)
	writeString(graphHash, corpus)
	writeInt32(graphHash, int32(len(files)))
	writeInt32(graphHash, int32(len(moduleRows)))
	writeInt32(graphHash, int32(len(typeRows)))

	physicalFiles := make([]string, 0, len(files))
	libFiles := 0
	physicalCount := 0
	bundledCount := 0
	parseDiagnostics := 0
	var nodeCount, textCount, identifierCount, inputTextBytes int64
	var parserFactoryNodeCount int64
	for _, file := range files {
		fileName := normalizePath(file.FileName().AsString(), root)
		pathKey := normalizePath(file.PathKey().AsString(), root)
		isLib := program.IsLibFile(file)
		if isLib {
			libFiles++
		}
		if strings.HasPrefix(fileName, "<ROOT>/") {
			physicalCount++
			physicalFiles = append(physicalFiles, fileName)
		} else {
			bundledCount++
		}
		text := file.Text()
		textDigest := sha256.Sum256([]byte(text))
		inputTextBytes += int64(len(text))
		astNodeCount := countASTNodes(file.AsNode())
		nodeCount += int64(astNodeCount)
		parserFactoryNodeCount += int64(file.NodeCount)
		textCount += int64(file.TextCount)
		identifierCount += int64(file.IdentifierCount)
		writeString(graphHash, fileName)
		writeString(graphHash, pathKey)
		writeInt32(graphHash, int32(file.ScriptKind))
		writeBool(graphHash, file.IsDeclarationFile)
		writeBool(graphHash, isLib)
		graphHash.Write(textDigest[:])
		writeInt32(graphHash, int32(astNodeCount))
		writeInt32(graphHash, int32(file.TextCount))
		writeInt32(graphHash, int32(file.IdentifierCount))
		parseDiagnostics += writeDiagnosticList(graphHash, file.Diagnostics(), root)
		parseDiagnostics += writeDiagnosticList(graphHash, file.JSDiagnostics(), root)
		parseDiagnostics += writeDiagnosticList(graphHash, file.JSDocDiagnostics(), root)
	}
	for _, row := range moduleRows {
		writeString(graphHash, row.File)
		writeString(graphHash, row.Name)
		writeInt32(graphHash, int32(row.Mode))
		writeString(graphHash, row.PackageID)
		writeString(graphHash, row.ResolvedFile)
		writeString(graphHash, row.ResolvedPath)
		writeString(graphHash, row.Extension)
		writeBool(graphHash, row.External)
	}
	for _, row := range typeRows {
		writeString(graphHash, row.File)
		writeString(graphHash, row.Name)
		writeInt32(graphHash, int32(row.Mode))
		writeString(graphHash, row.PackageID)
		writeString(graphHash, row.ResolvedFile)
		writeString(graphHash, row.ResolvedPath)
		writeString(graphHash, row.OriginalPath)
		writeBool(graphHash, row.External)
		writeBool(graphHash, row.Primary)
	}
	graphDigest := graphHash.Sum(nil)

	boundFiles := 0
	bindDiagnostics := 0
	var symbolCount int64
	for _, file := range files {
		if !file.IsBound() {
			return workloadSummary{}, nil, 0, fmt.Errorf("source file was not bound: %s", normalizePath(file.FileName().AsString(), root))
		}
		boundFiles++
		symbolCount += int64(file.SymbolCount)
		for _, item := range file.BindDiagnostics() {
			if item != nil {
				bindDiagnostics++
			}
		}
	}
	bindHash := sha256.New()
	writeString(bindHash, "tscs-project-workload-bind-v1")
	writeString(bindHash, corpus)
	writeInt32(bindHash, int32(len(files)))
	writeInt32(bindHash, int32(boundFiles))
	writeInt64(bindHash, symbolCount)
	writeInt32(bindHash, int32(bindDiagnostics))
	for _, file := range files {
		writeString(bindHash, normalizePath(file.FileName().AsString(), root))
		writeBool(bindHash, file.IsBound())
		writeInt32(bindHash, int32(file.SymbolCount))
		writeDiagnosticList(bindHash, file.BindDiagnostics(), root)
	}
	bindDigest := bindHash.Sum(nil)

	summary := workloadSummary{
		SchemaVersion:     schemaVersion,
		Corpus:            corpus,
		Files:             len(files),
		PhysicalFiles:     physicalCount,
		BundledFiles:      bundledCount,
		LibFiles:          libFiles,
		ModuleResolutions: len(moduleRows),
		TypeResolutions:   len(typeRows),
		ConfigDiagnostics: configDiagnostics,
		ParseDiagnostics:  parseDiagnostics,
		NodeCount:         nodeCount,
		TextCount:         textCount,
		IdentifierCount:   identifierCount,
		InputTextBytes:    inputTextBytes,
		GraphDigest:       hex.EncodeToString(graphDigest),
		BoundFiles:        boundFiles,
		SymbolCount:       symbolCount,
		BindDiagnostics:   bindDiagnostics,
		BindDigest:        hex.EncodeToString(bindDigest),
	}
	summaryHash := sha256.New()
	writeString(summaryHash, "tscs-project-workload-summary-v1")
	writeInt32(summaryHash, int32(summary.SchemaVersion))
	writeString(summaryHash, summary.Corpus)
	writeInt32(summaryHash, int32(summary.Files))
	writeInt32(summaryHash, int32(summary.PhysicalFiles))
	writeInt32(summaryHash, int32(summary.BundledFiles))
	writeInt32(summaryHash, int32(summary.LibFiles))
	writeInt32(summaryHash, int32(summary.ModuleResolutions))
	writeInt32(summaryHash, int32(summary.TypeResolutions))
	writeInt32(summaryHash, int32(summary.ConfigDiagnostics))
	writeInt32(summaryHash, int32(summary.ParseDiagnostics))
	writeInt64(summaryHash, summary.NodeCount)
	writeInt64(summaryHash, summary.TextCount)
	writeInt64(summaryHash, summary.IdentifierCount)
	writeInt64(summaryHash, summary.InputTextBytes)
	summaryHash.Write(graphDigest)
	writeInt32(summaryHash, int32(summary.BoundFiles))
	writeInt64(summaryHash, summary.SymbolCount)
	writeInt32(summaryHash, int32(summary.BindDiagnostics))
	summaryHash.Write(bindDigest)
	summary.WorkloadDigest = hex.EncodeToString(summaryHash.Sum(nil))
	return summary, physicalFiles, parserFactoryNodeCount, nil
}

func countASTNodes(node *ast.Node) int {
	count := 1
	node.ForEachChild(func(child *ast.Node) bool {
		count += countASTNodes(child)
		return false
	})
	return count
}

func writeDiagnosticList(h hash.Hash, items []*ast.Diagnostic, root string) int {
	count := 0
	for _, item := range items {
		if item != nil {
			count++
		}
	}
	writeInt32(h, int32(count))
	for _, item := range items {
		if item == nil {
			continue
		}
		writeInt32(h, int32(item.Code()))
		writeInt32(h, int32(item.Pos()))
		writeInt32(h, int32(item.End()))
		writeInt32(h, int32(item.Category()))
		writeString(h, normalizePath(item.Source(), root))
		writeString(h, string(item.MessageKey()))
		writeString(h, normalizePath(item.String(), root))
	}
	return count
}

func writeInt32(h hash.Hash, value int32) {
	var buffer [4]byte
	binary.LittleEndian.PutUint32(buffer[:], uint32(value))
	_, _ = h.Write(buffer[:])
}

func writeInt64(h hash.Hash, value int64) {
	var buffer [8]byte
	binary.LittleEndian.PutUint64(buffer[:], uint64(value))
	_, _ = h.Write(buffer[:])
}

func writeBool(h hash.Hash, value bool) {
	var buffer [1]byte
	if value {
		buffer[0] = 1
	}
	_, _ = h.Write(buffer[:])
}

func writeString(h hash.Hash, value string) {
	writeInt32(h, int32(len(value)))
	_, _ = io.WriteString(h, value)
}

func normalizePath(value, root string) string {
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

func ensureParentDirectory(path string) error {
	directory := filepath.Dir(path)
	if directory == "" || directory == "." {
		return nil
	}
	return os.MkdirAll(directory, 0o755)
}
