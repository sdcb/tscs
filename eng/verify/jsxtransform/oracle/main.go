// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/{parser,printer,transformers/jsxtransforms}.
// Apache-2.0 modifications: offline Go oracle that runs the real upstream JSX
// transformer and reports emitted UTF-8 bytes plus a transformed-node trace.

package main

import (
	"encoding/hex"
	"encoding/json"
	"fmt"
	"os"
	"strconv"
	"strings"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/parser"
	upprinter "github.com/microsoft/TypeScript/tsc/internal/printer"
	"github.com/microsoft/TypeScript/tsc/internal/transformers"
	"github.com/microsoft/TypeScript/tsc/internal/transformers/jsxtransforms"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
)

type request struct {
	Name                string `json:"name"`
	Source              string `json:"source"`
	ScriptKind          int    `json:"scriptKind"`
	Target              int    `json:"target"`
	Jsx                 int    `json:"jsx"`
	ReactNamespace      string `json:"reactNamespace"`
	JsxFactory          string `json:"jsxFactory"`
	JsxFragmentFactory  string `json:"jsxFragmentFactory"`
	JsxImportSource     string `json:"jsxImportSource"`
	FileName            string `json:"fileName"`
	CustomPrologueCount int    `json:"customPrologueCount"`
}

type response struct {
	Name  string `json:"name"`
	Hex   string `json:"hex"`
	Trace string `json:"trace"`
}

// verificationResolver embeds the full upstream interface and overrides only
// the JSX-related methods used by the transform. It models the checker's option
// and pragma selection without depending on type checking.
type verificationResolver struct {
	upprinter.EmitResolver
	emitContext     *upprinter.EmitContext
	compilerOptions *core.CompilerOptions
}

func (r *verificationResolver) EmitContext() *upprinter.EmitContext {
	return r.emitContext
}

func (r *verificationResolver) GetReferencedExportContainer(node *ast.IdentifierNode, prefixLocals bool) *ast.Node {
	return nil
}

func (r *verificationResolver) SetReferencedImportDeclaration(node *ast.IdentifierNode, ref *ast.Declaration) {
}

func (r *verificationResolver) GetJsxFactoryEntity(location *ast.Node) *ast.Node {
	if location != nil {
		file := ast.GetSourceFileOfNode(location)
		if pragma := ast.GetPragmaFromSourceFile(file, "jsx"); pragma != nil {
			if entity := parseEntityName(pragma.Args["factory"].Value); entity != nil {
				return entity
			}
		}
	}
	if r.compilerOptions.JsxFactory != "" {
		return parseEntityName(r.compilerOptions.JsxFactory)
	}
	return nil
}

func (r *verificationResolver) GetJsxFragmentFactoryEntity(location *ast.Node) *ast.Node {
	if location != nil {
		file := ast.GetSourceFileOfNode(location)
		if pragma := ast.GetPragmaFromSourceFile(file, "jsxfrag"); pragma != nil {
			return parseEntityName(pragma.Args["factory"].Value)
		}
	}
	if r.compilerOptions.JsxFragmentFactory != "" {
		return parseEntityName(r.compilerOptions.JsxFragmentFactory)
	}
	return nil
}

func parseEntityName(text string) *ast.Node {
	if text == "" {
		return nil
	}
	entity := parser.ParseIsolatedEntityName(text)
	if entity == nil {
		return nil
	}
	markAsSynthetic(entity.AsNode())
	return entity.AsNode()
}

func markAsSynthetic(node *ast.Node) bool {
	node.Loc = core.NewTextRange(-1, -1)
	node.ForEachChild(markAsSynthetic)
	return false
}

func parseSource(item request, compilerOptions *core.CompilerOptions) *ast.SourceFile {
	fileName := item.FileName
	if fileName == "" {
		switch core.ScriptKind(item.ScriptKind) {
		case core.ScriptKindJS:
			fileName = "/main.js"
		case core.ScriptKindJSX:
			fileName = "/main.jsx"
		case core.ScriptKindTSX:
			fileName = "/main.tsx"
		default:
			fileName = "/main.ts"
		}
	}
	rooted := tspath.RootedFilePathFromNormalized(fileName)
	return parser.ParseSourceFile(
		ast.SourceFileParseOptions{
			FileName:                       rooted,
			PathKey:                        tspath.CaseSensitive.PathKey(tspath.RootedPath(rooted)),
			ExternalModuleIndicatorOptions: ast.GetExternalModuleIndicatorOptions(rooted, compilerOptions, ast.SourceFileMetaData{}),
		},
		item.Source,
		core.ScriptKind(item.ScriptKind),
	)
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
	emitContext *upprinter.EmitContext,
	originals map[*ast.Node]bool,
	records *[]string,
) {
	originalKind := -1
	if original := emitContext.Original(node); original != nil {
		originalKind = int(original.Kind)
	}
	same := 0
	if originals[node] {
		same = 1
	}
	*records = append(*records, strings.Join([]string{
		strconv.Itoa(int(node.Kind)),
		strconv.Itoa(node.Pos()),
		strconv.Itoa(node.End()),
		strconv.FormatUint(uint64(node.Flags), 10),
		strconv.Itoa(same),
		strconv.Itoa(originalKind),
		strconv.FormatUint(uint64(emitContext.EmitFlags(node)), 10),
	}, ","))
	node.ForEachChild(func(child *ast.Node) bool {
		appendTrace(child, emitContext, originals, records)
		return false
	})
}

func run(item request) response {
	compilerOptions := &core.CompilerOptions{
		Target:             core.ScriptTarget(item.Target),
		Jsx:                core.JsxEmit(item.Jsx),
		ReactNamespace:     item.ReactNamespace,
		JsxFactory:         item.JsxFactory,
		JsxFragmentFactory: item.JsxFragmentFactory,
		JsxImportSource:    item.JsxImportSource,
	}
	file := parseSource(item, compilerOptions)
	originals := make(map[*ast.Node]bool)
	collectOriginal(file.AsNode(), originals)

	emitContext := upprinter.NewEmitContext()
	if item.CustomPrologueCount > 0 && file.Statements != nil {
		limit := min(item.CustomPrologueCount, len(file.Statements.Nodes))
		for i := 0; i < limit; i++ {
			emitContext.AddEmitFlags(file.Statements.Nodes[i], upprinter.EFCustomPrologue)
		}
	}
	resolver := &verificationResolver{
		emitContext:     emitContext,
		compilerOptions: compilerOptions,
	}
	tx := jsxtransforms.NewJSXTransformer(&transformers.TransformOptions{
		CompilerOptions: compilerOptions,
		Context:         emitContext,
		EmitResolver:    resolver,
	})
	transformed := tx.TransformSourceFile(file)

	records := make([]string, 0, 64)
	appendTrace(transformed.AsNode(), emitContext, originals, &records)
	printer := upprinter.NewPrinter(
		upprinter.PrinterOptions{
			NewLine:        core.NewLineKindLF,
			RemoveComments: true,
		},
		upprinter.PrintHandlers{},
		emitContext,
	)
	emitted := printer.Emit(transformed.AsNode(), transformed)
	return response{
		Name:  item.Name,
		Hex:   hex.EncodeToString([]byte(emitted)),
		Trace: strings.Join(records, ";"),
	}
}

func main() {
	var requests []request
	if err := json.NewDecoder(os.Stdin).Decode(&requests); err != nil {
		fatal("decode requests: %v", err)
	}
	responses := make([]response, 0, len(requests))
	for _, item := range requests {
		responses = append(responses, run(item))
	}
	encoder := json.NewEncoder(os.Stdout)
	encoder.SetEscapeHTML(false)
	if err := encoder.Encode(responses); err != nil {
		fatal("encode responses: %v", err)
	}
}

func fatal(format string, args ...any) {
	fmt.Fprintf(os.Stderr, "jsxtransform-oracle: "+format+"\n", args...)
	os.Exit(2)
}
