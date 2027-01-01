// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Apache-2.0 modifications: offline Go byte oracle for the ESNext module syntax transformer slice.

package main

import (
	"bufio"
	"encoding/hex"
	"fmt"
	"os"
	"strings"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/parser"
	"github.com/microsoft/TypeScript/tsc/internal/printer"
	"github.com/microsoft/TypeScript/tsc/internal/transformers"
	"github.com/microsoft/TypeScript/tsc/internal/transformers/moduletransforms"
	"github.com/microsoft/TypeScript/tsc/internal/transformers/tstransforms"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
)

func parseSource(text string, scriptKind core.ScriptKind) *ast.SourceFile {
	fileName := "/main.ts"
	switch scriptKind {
	case core.ScriptKindJS:
		fileName = "/main.js"
	case core.ScriptKindJSX:
		fileName = "/main.jsx"
	case core.ScriptKindTSX:
		fileName = "/main.tsx"
	}
	rootedFileName := tspath.RootedFilePathFromNormalized(fileName)
	return parser.ParseSourceFile(
		ast.SourceFileParseOptions{
			FileName: rootedFileName,
			PathKey:  tspath.CaseSensitive.PathKey(tspath.RootedPath(rootedFileName)),
		},
		text,
		scriptKind,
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
	*records = append(*records, fmt.Sprintf(
		"%s:%d:%d:%d:%d:%s",
		node.Kind.String(),
		node.Pos(),
		node.End(),
		uint32(node.Flags),
		same,
		originalKind,
	))
	node.ForEachChild(func(child *ast.Node) bool {
		appendTrace(child, emitContext, originals, records)
		return false
	})
}

func transform(source string, scriptKind core.ScriptKind, verbatim, isolated bool) string {
	file := parseSource(source, scriptKind)
	originals := make(map[*ast.Node]bool)
	collectOriginal(file.AsNode(), originals)

	compilerOptions := &core.CompilerOptions{Module: core.ModuleKindESNext}
	if verbatim {
		compilerOptions.VerbatimModuleSyntax = core.TSTrue
	}
	if isolated {
		compilerOptions.IsolatedModules = core.TSTrue
	}

	emitContext := printer.NewEmitContext()
	transformOptions := &transformers.TransformOptions{
		CompilerOptions: compilerOptions,
		Context:         emitContext,
		GetEmitModuleFormatOfFile: func(ast.HasFileName) core.ModuleKind {
			return core.ModuleKindESNext
		},
	}

	erased := tstransforms.NewTypeEraserTransformer(transformOptions).TransformSourceFile(file)
	transformed := moduletransforms.NewESModuleTransformer(transformOptions).TransformSourceFile(erased)
	records := make([]string, 0, 64)
	appendTrace(transformed.AsNode(), emitContext, originals, &records)

	outputPrinter := printer.NewPrinter(
		printer.PrinterOptions{
			NewLine:        core.NewLineKindLF,
			RemoveComments: true,
		},
		printer.PrintHandlers{},
		emitContext,
	)
	emitted := outputPrinter.Emit(transformed.AsNode(), transformed)
	return hex.EncodeToString([]byte(emitted)) + "|" + strings.Join(records, ";")
}

func parseBool(field string) bool {
	return field == "1"
}

func parseInt(field string) int {
	value := 0
	for _, ch := range field {
		value = value*10 + int(ch-'0')
	}
	return value
}

func main() {
	scanner := bufio.NewScanner(os.Stdin)
	scanner.Buffer(make([]byte, 64*1024), 16*1024*1024)
	out := bufio.NewWriter(os.Stdout)
	defer out.Flush()
	for scanner.Scan() {
		fields := strings.Fields(scanner.Text())
		if len(fields) != 5 || fields[0] != "emit" {
			panic("invalid transformbase oracle command")
		}
		sourceBytes, err := hex.DecodeString(fields[4])
		if err != nil {
			panic(err)
		}
		result := transform(
			string(sourceBytes),
			core.ScriptKind(parseInt(fields[1])),
			parseBool(fields[2]),
			parseBool(fields[3]),
		)
		fmt.Fprintln(out, result)
	}
	if err := scanner.Err(); err != nil {
		panic(err)
	}
}
