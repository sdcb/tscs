// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/{parser,binder,checker,printer,transformers}.
// Apache-2.0 modifications: offline oracle using the real Go checker, type eraser,
// runtime-syntax transformer, and printer for enum verification.

package main

import (
	"bufio"
	"encoding/base64"
	"encoding/hex"
	"encoding/json"
	"fmt"
	"math"
	"os"
	"strconv"
	"strings"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/binder"
	"github.com/microsoft/TypeScript/tsc/internal/checker"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/jsnum"
	"github.com/microsoft/TypeScript/tsc/internal/module"
	"github.com/microsoft/TypeScript/tsc/internal/packagejson"
	"github.com/microsoft/TypeScript/tsc/internal/parser"
	"github.com/microsoft/TypeScript/tsc/internal/printer"
	"github.com/microsoft/TypeScript/tsc/internal/symlinks"
	"github.com/microsoft/TypeScript/tsc/internal/transformers"
	"github.com/microsoft/TypeScript/tsc/internal/transformers/tstransforms"
	"github.com/microsoft/TypeScript/tsc/internal/tsoptions"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
)

type fakeProgram struct {
	compilerOptions *core.CompilerOptions
	files           []*ast.SourceFile
	file            *ast.SourceFile
}

func (p *fakeProgram) GetRedirectForResolution(ast.HasFileName) *tsoptions.ParsedCommandLine { return nil }
func (p *fakeProgram) SourceFileMayBeEmitted(*ast.SourceFile, bool) bool                     { return true }
func (p *fakeProgram) GetEmitSyntaxForUsageLocation(ast.HasFileName, *ast.StringLiteralLike) core.ResolutionMode {
	return core.ResolutionModeNone
}
func (p *fakeProgram) CommonSourceDirectory() tspath.RootedDirectoryPath {
	return tspath.RootedDirectoryPathFromNormalized("/")
}
func (p *fakeProgram) ContentMapperExtensionForFileName(tspath.RootedFilePath) string { return "" }
func (p *fakeProgram) ContentMapperExtensionRewrites() []tspath.ExtensionRewrite       { return nil }
func (p *fakeProgram) GetResolvedModuleFromModuleSpecifier(ast.HasFileName, *ast.StringLiteralLike) *module.ResolvedModule {
	return nil
}
func (p *fakeProgram) FileExists(tspath.RootedFilePath) bool { return false }
func (p *fakeProgram) BaseDirectory() tspath.RootedDirectoryPath {
	return tspath.RootedDirectoryPathFromNormalized("/")
}
func (p *fakeProgram) GetGlobalTypingsCacheLocation() tspath.RootedDirectoryPath { return "" }
func (p *fakeProgram) GetNearestAncestorDirectoryWithPackageJson(tspath.RootedDirectoryPath) tspath.RootedDirectoryPath {
	return ""
}
func (p *fakeProgram) GetSymlinkCache() *symlinks.KnownSymlinks { return nil }
func (p *fakeProgram) ResolveModuleName(string, tspath.RootedFilePath, core.ResolutionMode) *module.ResolvedModule {
	return nil
}
func (p *fakeProgram) GetPackageJsonInfo(tspath.RootedFilePath) *packagejson.InfoCacheEntry { return nil }
func (p *fakeProgram) GetRedirectTargets(tspath.PathKey) []tspath.RootedFilePath            { return nil }
func (p *fakeProgram) GetSourceOfProjectReferenceIfOutputIncluded(ast.HasFileName) tspath.RootedFilePath {
	return ""
}
func (p *fakeProgram) GetProjectReferenceFromSource(tspath.PathKey) *tsoptions.SourceOutputAndProjectReference {
	return nil
}
func (p *fakeProgram) IsSourceFromProjectReference(tspath.PathKey) bool { return false }
func (p *fakeProgram) GetPackagesMap() map[string]bool                  { return nil }
func (p *fakeProgram) GetProjectReferenceFromOutputDts(tspath.PathKey) *tsoptions.SourceOutputAndProjectReference {
	return nil
}
func (p *fakeProgram) CaseSensitivity() tspath.CaseSensitivity { return tspath.CaseSensitive }
func (p *fakeProgram) Options() *core.CompilerOptions          { return p.compilerOptions }
func (p *fakeProgram) SourceFiles() []*ast.SourceFile          { return p.files }
func (p *fakeProgram) BindSourceFiles() {
	for _, file := range p.files {
		if !file.IsBound() {
			binder.BindSourceFile(file)
		}
	}
}
func (p *fakeProgram) GetEmitModuleFormatOfFile(ast.HasFileName) core.ModuleKind {
	return p.compilerOptions.GetEmitModuleKind()
}
func (p *fakeProgram) GetImpliedNodeFormatForEmit(ast.HasFileName) core.ModuleKind {
	return p.compilerOptions.GetEmitModuleKind()
}
func (p *fakeProgram) GetDefaultResolutionModeForFile(ast.HasFileName) core.ResolutionMode {
	return core.ResolutionModeNone
}
func (p *fakeProgram) GetModeForUsageLocation(ast.HasFileName, *ast.Node) core.ResolutionMode {
	return core.ResolutionModeNone
}
func (p *fakeProgram) GetResolvedModule(ast.HasFileName, string, core.ResolutionMode) *module.ResolvedModule {
	return nil
}
func (p *fakeProgram) GetSourceFile(fileName tspath.RootedFilePath) *ast.SourceFile {
	if fileName.AsString() == p.file.FileName().AsString() {
		return p.file
	}
	return nil
}
func (p *fakeProgram) GetSourceFileForResolvedModule(*module.ResolvedModule) *ast.SourceFile { return nil }
func (p *fakeProgram) GetSourceFileMetaData(tspath.PathKey) ast.SourceFileMetaData            { return ast.SourceFileMetaData{} }
func (p *fakeProgram) GetImportHelpersImportSpecifier(tspath.PathKey) *ast.Node              { return nil }
func (p *fakeProgram) GetJSXRuntimeImportSpecifier(tspath.PathKey) (string, *ast.Node) {
	return "", nil
}
func (p *fakeProgram) GetResolvedModules() map[tspath.PathKey]module.ModeAwareCache[*module.ResolvedModule] {
	return nil
}
func (p *fakeProgram) IsSourceFileDefaultLibrary(tspath.PathKey) bool { return false }

type memberValueData struct {
	Pos                   int    "json:\"pos\""
	End                   int    "json:\"end\""
	Kind                  string "json:\"kind\""
	NumberBits            string "json:\"numberBits,omitempty\""
	Text                  string "json:\"text,omitempty\""
	IsSyntacticallyString bool   "json:\"isSyntacticallyString\""
}

type containerData struct {
	Pos           int    "json:\"pos\""
	End           int    "json:\"end\""
	ContainerPos  int    "json:\"containerPos\""
	ContainerEnd  int    "json:\"containerEnd\""
	ContainerKind string "json:\"containerKind\""
	ContainerName string "json:\"containerName\""
}

type checkerData struct {
	Members    []memberValueData "json:\"members\""
	Containers []containerData   "json:\"containers\""
}

func parseSource(text string) *ast.SourceFile {
	fileName := tspath.RootedFilePathFromNormalized("/main.ts")
	return parser.ParseSourceFile(
		ast.SourceFileParseOptions{
			FileName: fileName,
			PathKey:  tspath.CaseSensitive.PathKey(tspath.RootedPath(fileName)),
		},
		text,
		core.ScriptKindTS,
	)
}

func collectIdentifiers(
	node *ast.Node,
	parent *ast.Node,
	resolver *checker.EmitResolver,
	containers *[]containerData,
) {
	if node.Kind == ast.KindIdentifier && parent != nil && transformers.IsIdentifierReference(node, parent) {
		container := resolver.GetReferencedExportContainer(node, false)
		if container != nil && (ast.IsEnumDeclaration(container) || ast.IsModuleDeclaration(container)) {
			name := ""
			if container.Name() != nil {
				name = container.Name().Text()
			}
			*containers = append(*containers, containerData{
				Pos:           node.Pos(),
				End:           node.End(),
				ContainerPos:  container.Pos(),
				ContainerEnd:  container.End(),
				ContainerKind: container.Kind.String(),
				ContainerName: name,
			})
		}
	}
	node.ForEachChild(func(child *ast.Node) bool {
		collectIdentifiers(child, node, resolver, containers)
		return false
	})
}

func walkCheckerData(node *ast.Node, resolver *checker.EmitResolver, data *checkerData) {
	if node.Kind == ast.KindEnumDeclaration {
		enum := node.AsEnumDeclaration()
		for _, member := range enum.Members.Nodes {
			result := resolver.GetEnumMemberValue(member)
			entry := memberValueData{
				Pos:                   member.Pos(),
				End:                   member.End(),
				Kind:                  "other",
				IsSyntacticallyString: result.IsSyntacticallyString,
			}
			switch value := result.Value.(type) {
			case jsnum.Number:
				entry.Kind = "number"
				entry.NumberBits = fmt.Sprintf("%016x", math.Float64bits(float64(value)))
			case string:
				entry.Kind = "string"
				entry.Text = value
			}
			data.Members = append(data.Members, entry)
			if member.AsEnumMember().Initializer != nil {
				collectIdentifiers(member.AsEnumMember().Initializer, member, resolver, &data.Containers)
			}
		}
	}
	node.ForEachChild(func(child *ast.Node) bool {
		walkCheckerData(child, resolver, data)
		return false
	})
}

func collectCheckerData(file *ast.SourceFile, resolver *checker.EmitResolver) checkerData {
	data := checkerData{
		Members:    []memberValueData{},
		Containers: []containerData{},
	}
	walkCheckerData(file.AsNode(), resolver, &data)
	return data
}

func collectOriginal(node *ast.Node, originals map[*ast.Node]bool) {
	originals[node] = true
	node.ForEachChild(func(child *ast.Node) bool {
		collectOriginal(child, originals)
		return false
	})
}

func appendTrace(
	node *ast.Node,
	emitContext *printer.EmitContext,
	originals map[*ast.Node]bool,
	records *[]string,
) {
	originalKind := "-"
	if original := emitContext.Original(node); original != nil {
		originalKind = original.Kind.String()
	}
	same := 0
	if originals[node] {
		same = 1
	}
	comment := emitContext.CommentRange(node)
	sourceMap := emitContext.SourceMapRange(node)
	*records = append(*records, fmt.Sprintf(
		"%s:%d:%d:%d:%d:%s:%d:%d:%d:%d:%d",
		node.Kind.String(),
		node.Pos(),
		node.End(),
		uint32(node.Flags),
		same,
		originalKind,
		comment.Pos(),
		comment.End(),
		sourceMap.Pos(),
		sourceMap.End(),
		uint32(emitContext.EmitFlags(node)),
	))
	node.ForEachChild(func(child *ast.Node) bool {
		appendTrace(child, emitContext, originals, records)
		return false
	})
}

func boolTristate(value bool) core.Tristate {
	if value {
		return core.TSTrue
	}
	return core.TSUnknown
}

func runCase(source string, preserve, isolated bool, moduleKind int, removeComments bool) string {
	file := parseSource(source)
	compilerOptions := &core.CompilerOptions{
		PreserveConstEnums: boolTristate(preserve),
		IsolatedModules:    boolTristate(isolated),
		Module:             core.ModuleKind(moduleKind),
	}
	program := &fakeProgram{compilerOptions: compilerOptions, files: []*ast.SourceFile{file}, file: file}
	c, _ := checker.NewChecker(program, nil)
	emitContext := printer.NewEmitContext()
	emitResolver := c.NewEmitResolver(emitContext)
	data := collectCheckerData(file, emitResolver)

	originals := make(map[*ast.Node]bool)
	collectOriginal(file.AsNode(), originals)
	opts := &transformers.TransformOptions{
		CompilerOptions: compilerOptions,
		Context:         emitContext,
		Resolver:        emitResolver,
		EmitResolver:    emitResolver,
	}
	file = tstransforms.NewTypeEraserTransformer(opts).TransformSourceFile(file)
	file = tstransforms.NewRuntimeSyntaxTransformer(opts).TransformSourceFile(file)

	p := printer.NewPrinter(
		printer.PrinterOptions{
			NewLine:        core.NewLineKindLF,
			RemoveComments: removeComments,
		},
		printer.PrintHandlers{},
		emitContext,
	)
	emitted := p.Emit(file.AsNode(), file)
	records := make([]string, 0, 128)
	appendTrace(file.AsNode(), emitContext, originals, &records)
	serialized, err := json.Marshal(data)
	if err != nil {
		panic(err)
	}
	return base64.StdEncoding.EncodeToString(serialized) +
		"|" + hex.EncodeToString([]byte(emitted)) +
		"|" + strings.Join(records, ";")
}

func parseBool(field string) bool { return field == "1" }

func main() {
	scanner := bufio.NewScanner(os.Stdin)
	scanner.Buffer(make([]byte, 64*1024), 16*1024*1024)
	out := bufio.NewWriter(os.Stdout)
	defer out.Flush()
	for scanner.Scan() {
		fields := strings.Fields(scanner.Text())
		if len(fields) != 6 || fields[0] != "enums" {
			panic("invalid tsruntime oracle command")
		}
		moduleKind, err := strconv.Atoi(fields[3])
		if err != nil {
			panic(err)
		}
		sourceBytes, err := hex.DecodeString(fields[5])
		if err != nil {
			panic(err)
		}
		fmt.Fprintln(out, runCase(
			string(sourceBytes),
			parseBool(fields[1]),
			parseBool(fields[2]),
			moduleKind,
			parseBool(fields[4]),
		))
	}
	if err := scanner.Err(); err != nil {
		panic(err)
	}
}
