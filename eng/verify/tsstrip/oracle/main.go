// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/{parser,printer,transformers/tstransforms}.
// Apache-2.0 modifications: offline Go oracle that runs the real upstream type
// eraser and reports emitted bytes plus a transformed-node trace.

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
	upprinter "github.com/microsoft/TypeScript/tsc/internal/printer"
	"github.com/microsoft/TypeScript/tsc/internal/transformers"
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
	emitContext *upprinter.EmitContext,
	originals map[*ast.Node]bool,
	records *[]string,
) {
	originalKind := "-"
	if original := emitContext.Original(node); original != nil {
		originalKind = original.Kind.String()
	}
	typeNodeText := "-"
	if typeNode := emitContext.GetTypeNode(node); typeNode != nil {
		typeNodeText = fmt.Sprintf("%s:%d:%d", typeNode.Kind.String(), typeNode.Pos(), typeNode.End())
	}
	same := 0
	if originals[node] {
		same = 1
	}
	*records = append(*records, fmt.Sprintf(
		"%s:%d:%d:%d:%d:%s:%s",
		node.Kind.String(),
		node.Pos(),
		node.End(),
		uint32(node.Flags),
		same,
		originalKind,
		typeNodeText,
	))
	node.ForEachChild(func(child *ast.Node) bool {
		appendTrace(child, emitContext, originals, records)
		return false
	})
}

func strip(source string, scriptKind core.ScriptKind, verbatim, experimental, preserveConstEnums, removeComments, emitOutput bool) string {
	file := parseSource(source, scriptKind)
	originals := make(map[*ast.Node]bool)
	collectOriginal(file.AsNode(), originals)
	compilerOptions := &core.CompilerOptions{}
	if verbatim {
		compilerOptions.VerbatimModuleSyntax = core.TSTrue
	}
	if experimental {
		compilerOptions.ExperimentalDecorators = core.TSTrue
	}
	if preserveConstEnums {
		compilerOptions.PreserveConstEnums = core.TSTrue
	}
	emitContext := upprinter.NewEmitContext()
	tx := tstransforms.NewTypeEraserTransformer(&transformers.TransformOptions{
		CompilerOptions: compilerOptions,
		Context:         emitContext,
	})
	transformed := tx.TransformSourceFile(file)
	records := make([]string, 0, 64)
	appendTrace(transformed.AsNode(), emitContext, originals, &records)
	trace := strings.Join(records, ";")
	if !emitOutput {
		return trace
	}
	printer := upprinter.NewPrinter(
		upprinter.PrinterOptions{
			NewLine:        core.NewLineKindLF,
			RemoveComments: removeComments,
		},
		upprinter.PrintHandlers{},
		emitContext,
	)
	emitted := printer.Emit(transformed.AsNode(), transformed)
	return hex.EncodeToString([]byte(emitted)) + "|" + trace
}

func parseBool(field string) bool {
	return field == "1"
}

func main() {
	scanner := bufio.NewScanner(os.Stdin)
	scanner.Buffer(make([]byte, 64*1024), 16*1024*1024)
	out := bufio.NewWriter(os.Stdout)
	defer out.Flush()
	for scanner.Scan() {
		fields := strings.Fields(scanner.Text())
		if len(fields) != 7 || fields[0] != "strip" {
			if len(fields) != 7 || fields[0] != "trace" {
				panic("invalid tsstrip oracle command")
			}
		}
		sourceBytes, err := hex.DecodeString(fields[6])
		if err != nil {
			panic(err)
		}
		source := string(sourceBytes)
		trace := strip(
			source,
			core.ScriptKind(parseInt(fields[1])),
			parseBool(fields[2]),
			parseBool(fields[3]),
			parseBool(fields[4]),
			parseBool(fields[5]),
			fields[0] == "strip",
		)
		fmt.Fprintln(out, trace)
	}
	if err := scanner.Err(); err != nil {
		panic(err)
	}
}

func parseInt(field string) int {
	var value int
	for _, ch := range field {
		value = value*10 + int(ch-'0')
	}
	return value
}
