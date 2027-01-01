// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/{parser,printer}.
// Apache-2.0 modifications: offline Go oracle that emits real upstream ASTs for byte comparison.

package main

import (
	"bufio"
	"encoding/hex"
	"fmt"
	"os"
	"strconv"
	"strings"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/parser"
	upprinter "github.com/microsoft/TypeScript/tsc/internal/printer"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
)

func parseInt(value string) int {
	parsed, err := strconv.Atoi(value)
	if err != nil {
		panic(err)
	}
	return parsed
}

func decodeHex(value string) string {
	if value == "-" {
		return ""
	}
	decoded, err := hex.DecodeString(value)
	if err != nil {
		panic(err)
	}
	return string(decoded)
}

func parseSource(text string, scriptKind int) *ast.SourceFile {
	return parseSourceNamed(text, scriptKind, "/main.ts")
}

func parseSourceNamed(text string, scriptKind int, fileNameText string) *ast.SourceFile {
	fileName := tspath.RootedFilePathFromNormalized(fileNameText)
	return parser.ParseSourceFile(
		ast.SourceFileParseOptions{
			FileName: fileName,
			PathKey:  tspath.CaseSensitive.PathKey(tspath.RootedPath(fileName)),
		},
		text,
		core.ScriptKind(scriptKind),
	)
}

func collectKind(node *ast.Node, kind ast.Kind, result *[]*ast.Node) {
	if node.Kind == kind {
		*result = append(*result, node)
	}
	node.ForEachChild(func(child *ast.Node) bool {
		collectKind(child, kind, result)
		return false
	})
}

func findFirst(node *ast.Node, kind ast.Kind) *ast.Node {
	var nodes []*ast.Node
	collectKind(node, kind, &nodes)
	if len(nodes) == 0 {
		panic("node kind not found")
	}
	return nodes[0]
}

func emitSource(fileNameText, source string, scriptKind, newLine, target int, removeComments, omitSemicolon, neverAscii, preserveLines, terminateUnterminated, onlyJSDoc bool) string {
	options := upprinter.PrinterOptions{
		NewLine:                       core.NewLineKind(newLine),
		Target:                        core.ScriptTarget(target),
		RemoveComments:                removeComments,
		OmitTrailingSemicolon:         omitSemicolon,
		NeverAsciiEscape:              neverAscii,
		PreserveSourceNewlines:        preserveLines,
		TerminateUnterminatedLiterals: terminateUnterminated,
		OnlyPrintJSDocStyle:           onlyJSDoc,
	}
	printer := upprinter.NewPrinter(options, upprinter.PrintHandlers{}, nil)
	sourceFile := parseSourceNamed(source, scriptKind, fileNameText)
	return printer.Emit(sourceFile.AsNode(), sourceFile)
}

func main() {
	scanner := bufio.NewScanner(os.Stdin)
	scanner.Buffer(make([]byte, 64*1024), 16*1024*1024)
	out := bufio.NewWriter(os.Stdout)
	defer out.Flush()

	for scanner.Scan() {
		fields := strings.Fields(scanner.Text())
		switch fields[0] {
		case "emit":
			sourceBytes, err := hex.DecodeString(fields[10])
			if err != nil {
				panic(err)
			}
			fileNameBytes, err := hex.DecodeString(fields[11])
			if err != nil {
				panic(err)
			}
			emitted := emitSource(
				string(fileNameBytes),
				string(sourceBytes),
				parseInt(fields[1]),
				parseInt(fields[2]),
				parseInt(fields[3]),
				fields[4] == "1",
				fields[5] == "1",
				fields[6] == "1",
				fields[7] == "1",
				fields[8] == "1",
				fields[9] == "1",
			)
			fmt.Fprintln(out, hex.EncodeToString([]byte(emitted)))
		case "handlers":
			sourceBytes, err := hex.DecodeString(fields[1])
			if err != nil {
				panic(err)
			}
			var events []string
			handlers := upprinter.PrintHandlers{
				OnBeforeEmitNode: func(node *ast.Node) {
					events = append(events, "BN:"+node.Kind.String())
				},
				OnAfterEmitNode: func(node *ast.Node) {
					events = append(events, "AN:"+node.Kind.String())
				},
				OnBeforeEmitNodeList: func(nodes *ast.NodeList) {
					if nodes == nil {
						events = append(events, "BL:nil")
						return
					}
					events = append(events, fmt.Sprintf("BL:%d:%d", nodes.Pos(), nodes.End()))
				},
				OnAfterEmitNodeList: func(nodes *ast.NodeList) {
					if nodes == nil {
						events = append(events, "AL:nil")
						return
					}
					events = append(events, fmt.Sprintf("AL:%d:%d", nodes.Pos(), nodes.End()))
				},
				OnBeforeEmitToken: func(node *ast.Node) {
					events = append(events, "BT:"+node.Kind.String())
				},
				OnAfterEmitToken: func(node *ast.Node) {
					events = append(events, "AT:"+node.Kind.String())
				},
			}
			options := upprinter.PrinterOptions{
				NewLine:        core.NewLineKindLF,
				RemoveComments: true,
			}
			printer := upprinter.NewPrinter(options, handlers, nil)
			sourceFile := parseSource(string(sourceBytes), int(core.ScriptKindTS))
			emitted := printer.Emit(sourceFile.AsNode(), sourceFile)
			fmt.Fprintln(out, hex.EncodeToString([]byte(emitted))+"|"+strings.Join(events, ","))
		case "context":
			sourceBytes, err := hex.DecodeString(fields[2])
			if err != nil {
				panic(err)
			}
			sourceFile := parseSource(string(sourceBytes), int(core.ScriptKindTS))
			emitContext := upprinter.NewEmitContext()
			options := upprinter.PrinterOptions{
				NewLine:        core.NewLineKindLF,
				RemoveComments: fields[1] != "comments",
			}
			switch fields[1] {
			case "comments":
				node := findFirst(sourceFile.AsNode(), ast.KindStringLiteral)
				emitContext.AddSyntheticLeadingComment(node, ast.KindMultiLineCommentTrivia, " lead ", false)
				emitContext.AddSyntheticTrailingComment(node, ast.KindSingleLineCommentTrivia, " trail", false)
			case "noascii":
				node := findFirst(sourceFile.AsNode(), ast.KindStringLiteral)
				emitContext.AddEmitFlags(node, upprinter.EFNoAsciiEscaping)
			case "multiline":
				node := findFirst(sourceFile.AsNode(), ast.KindObjectLiteralExpression)
				emitContext.AddEmitFlags(node, upprinter.EFMultiLine)
			case "indirect":
				node := findFirst(sourceFile.AsNode(), ast.KindCallExpression)
				emitContext.AddEmitFlags(node, upprinter.EFIndirectCall)
			case "singleline":
				node := findFirst(sourceFile.AsNode(), ast.KindBlock)
				emitContext.AddEmitFlags(node, upprinter.EFSingleLine)
			case "startnewline":
				var nodes []*ast.Node
				collectKind(sourceFile.AsNode(), ast.KindIdentifier, &nodes)
				if len(nodes) < 2 {
					panic("startnewline requires two identifiers")
				}
				emitContext.AddEmitFlags(nodes[1], upprinter.EFStartOnNewLine)
			case "noindent":
				node := findFirst(sourceFile.AsNode(), ast.KindBinaryExpression)
				emitContext.AddEmitFlags(node, upprinter.EFNoIndentation)
			case "surrogate":
				node := findFirst(sourceFile.AsNode(), ast.KindStringLiteral)
				emitContext.AddSyntheticLeadingComment(node, ast.KindMultiLineCommentTrivia, string([]byte{0xED, 0xA0, 0x80}), false)
			case "partial":
				node := findFirst(sourceFile.AsNode(), ast.KindIdentifier)
				emitContext = upprinter.NewEmitContext()
				partial := emitContext.Factory.NewPartiallyEmittedExpression(node)
				printer := upprinter.NewPrinter(options, upprinter.PrintHandlers{}, emitContext)
				fmt.Fprintln(out, hex.EncodeToString([]byte(printer.Emit(partial, sourceFile))))
				continue
			default:
				panic("unknown context operation: " + fields[1])
			}
			printer := upprinter.NewPrinter(options, upprinter.PrintHandlers{}, emitContext)
			emitted := printer.Emit(sourceFile.AsNode(), sourceFile)
			fmt.Fprintln(out, hex.EncodeToString([]byte(emitted)))
		case "reuse":
			firstBytes, err := hex.DecodeString(fields[1])
			if err != nil {
				panic(err)
			}
			secondBytes, err := hex.DecodeString(fields[2])
			if err != nil {
				panic(err)
			}
			options := upprinter.PrinterOptions{NewLine: core.NewLineKindLF}
			printer := upprinter.NewPrinter(options, upprinter.PrintHandlers{}, nil)
			firstFile := parseSource(string(firstBytes), int(core.ScriptKindTS))
			secondFile := parseSource(string(secondBytes), int(core.ScriptKindTS))
			first := printer.Emit(firstFile.AsNode(), firstFile)
			second := printer.EmitSourceFile(secondFile)
			fmt.Fprintln(out, hex.EncodeToString([]byte(first))+"|"+hex.EncodeToString([]byte(second)))
		case "unique":
			sourceBytes, err := hex.DecodeString(fields[1])
			if err != nil {
				panic(err)
			}
			nameBytes, err := hex.DecodeString(fields[2])
			if err != nil {
				panic(err)
			}
			emitContext := upprinter.NewEmitContext()
			sourceFile := parseSource(string(sourceBytes), int(core.ScriptKindTS))
			if emitContext.IsFileLevelUniqueName(sourceFile, string(nameBytes), nil) {
				fmt.Fprintln(out, "1")
			} else {
				fmt.Fprintln(out, "0")
			}
		case "direct":
			sourceBytes, err := hex.DecodeString(fields[3])
			if err != nil {
				panic(err)
			}
			sourceFile := parseSource(string(sourceBytes), int(core.ScriptKindTS))
			var nodes []*ast.Node
			collectKind(sourceFile.AsNode(), ast.Kind(parseInt(fields[1])), &nodes)
			ordinal := parseInt(fields[2])
			if ordinal < 0 || ordinal >= len(nodes) {
				panic("direct node ordinal out of range")
			}
			options := upprinter.PrinterOptions{NewLine: core.NewLineKindLF}
			printer := upprinter.NewPrinter(options, upprinter.PrintHandlers{}, nil)
			emitted := printer.Emit(nodes[ordinal].AsNode(), sourceFile)
			fmt.Fprintln(out, hex.EncodeToString([]byte(emitted)))
		case "noasi":
			emitContext := upprinter.NewEmitContext()
			operand := emitContext.Factory.NewIdentifier("x")
			emitContext.SetSyntheticLeadingComments(operand, []upprinter.SynthesizedComment{
				{
					Kind:               ast.Kind(parseInt(fields[1])),
					Text:               decodeHex(fields[4]),
					HasLeadingNewLine:  fields[2] == "1",
					HasTrailingNewLine: fields[3] == "1",
				},
			})
			var statement *ast.Node
			if fields[5] == "throw" {
				statement = emitContext.Factory.NewThrowStatement(operand)
			} else {
				statement = emitContext.Factory.NewReturnStatement(operand)
			}
			options := upprinter.PrinterOptions{NewLine: core.NewLineKindLF}
			printer := upprinter.NewPrinter(options, upprinter.PrintHandlers{}, emitContext)
			fmt.Fprintln(out, hex.EncodeToString([]byte(printer.Emit(statement, nil))))
		case "commentrange":
			sourceBytes, err := hex.DecodeString(fields[2])
			if err != nil {
				panic(err)
			}
			sourceFile := parseSource(string(sourceBytes), int(core.ScriptKindTS))
			original := findFirst(sourceFile.AsNode(), ast.KindIdentifier)
			emitContext := upprinter.NewEmitContext()
			cloned := original.Clone(emitContext.Factory)
			cloned.Loc = core.NewTextRange(-1, -1)
			if fields[1] == "map" {
				emitContext.SetCommentRange(cloned, original.Loc)
			}
			options := upprinter.PrinterOptions{NewLine: core.NewLineKindLF}
			printer := upprinter.NewPrinter(options, upprinter.PrintHandlers{}, emitContext)
			fmt.Fprintln(out, hex.EncodeToString([]byte(printer.Emit(cloned, sourceFile))))
		case "triple":
			text := decodeHex(fields[1])
			comment := ast.CommentRange{
				Kind:      ast.Kind(parseInt(fields[2])),
				TextRange: core.NewTextRange(0, len(text)),
			}
			if upprinter.IsRecognizedTripleSlashComment(text, comment) {
				fmt.Fprintln(out, "1")
			} else {
				fmt.Fprintln(out, "0")
			}
		case "noasichain":
			sourceFile := parseSource(decodeHex(fields[1]), int(core.ScriptKindTS))
			emitContext := upprinter.NewEmitContext()
			node := findFirst(sourceFile.AsNode(), ast.KindIdentifier)
			emitContext.SetSyntheticLeadingComments(node, []upprinter.SynthesizedComment{
				{Kind: ast.KindSingleLineCommentTrivia, Text: " c"},
			})
			options := upprinter.PrinterOptions{NewLine: core.NewLineKindLF}
			printer := upprinter.NewPrinter(options, upprinter.PrintHandlers{}, emitContext)
			fmt.Fprintln(out, hex.EncodeToString([]byte(printer.Emit(sourceFile.AsNode(), sourceFile))))
		default:
			panic("unknown oracle command: " + fields[0])
		}
	}
	if err := scanner.Err(); err != nil {
		panic(err)
	}
}
