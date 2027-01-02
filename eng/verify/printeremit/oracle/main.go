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
	"github.com/microsoft/TypeScript/tsc/internal/sourcemap"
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

func findFirstNamed(node *ast.Node, kind ast.Kind, name string) *ast.Node {
	var nodes []*ast.Node
	collectKind(node, kind, &nodes)
	for _, candidate := range nodes {
		if candidate.Text() == name {
			return candidate
		}
	}
	panic("named node not found")
}

type mappedSource struct {
	fileName tspath.RootedFilePath
	text     string
	lineMap  []core.TextPos
}

func (s *mappedSource) Text() string                 { return s.text }
func (s *mappedSource) FileName() tspath.RootedFilePath { return s.fileName }
func (s *mappedSource) ECMALineMap() []core.TextPos  { return s.lineMap }

func hexString(value string) string {
	if value == "" {
		return "-"
	}
	return hex.EncodeToString([]byte(value))
}

func hexStrings(values []string) string {
	if len(values) == 0 {
		return "-"
	}
	encoded := make([]string, len(values))
	for index, value := range values {
		encoded[index] = hexString(value)
	}
	return strings.Join(encoded, ",")
}

func encodeSourceContents(values []*string) string {
	if values == nil {
		return "nil"
	}
	encoded := make([]string, len(values))
	for index, value := range values {
		if value == nil {
			encoded[index] = "null"
		} else {
			encoded[index] = hexString(*value)
		}
	}
	return strings.Join(encoded, ",")
}

func encodeRawSourceMap(value *sourcemap.RawSourceMap) string {
	return strings.Join([]string{
	    strconv.Itoa(value.Version),
	    hexString(value.File),
	    hexString(value.SourceRoot),
	    hexStrings(value.Sources),
	    hexStrings(value.Names),
	    hexString(value.Mappings),
	    encodeSourceContents(value.SourcesContent),
	}, "|")
}

func encodeSourceMapResult(text string, sourceMap *sourcemap.RawSourceMap) string {
	output := hexString(text)
	if text == "" {
		output = ""
	}
	return output + "|" + encodeRawSourceMap(sourceMap)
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
		case "directjsx":
			sourceBytes, err := hex.DecodeString(fields[3])
			if err != nil {
				panic(err)
			}
			sourceFile := parseSourceNamed(string(sourceBytes), int(core.ScriptKindTSX), "/main.tsx")
			var nodes []*ast.Node
			collectKind(sourceFile.AsNode(), ast.Kind(parseInt(fields[1])), &nodes)
			ordinal := parseInt(fields[2])
			if ordinal < 0 || ordinal >= len(nodes) {
				panic("directjsx node ordinal out of range")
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
		case "sourcemap":
			newLine := core.NewLineKind(parseInt(fields[2]))
			sourceFile := parseSourceNamed(
				decodeHex(fields[10]),
				parseInt(fields[1]),
				decodeHex(fields[9]),
			)
			generator := sourcemap.NewGenerator(
				decodeHex(fields[6]),
				decodeHex(fields[7]),
				tspath.RootedDirectoryPathFromNormalized(decodeHex(fields[8])),
				tspath.CaseSensitive,
			)
			writer := upprinter.NewTextWriter(newLine.GetNewLineCharacter(), 0)
			options := upprinter.PrinterOptions{
				NewLine:                     newLine,
				RemoveComments:              fields[3] == "1",
				InlineSources:               fields[4] == "1",
				OmitBraceSourceMapPositions: fields[5] == "1",
				PreserveSourceNewlines:      fields[11] == "1",
				OmitTrailingSemicolon:       fields[12] == "1",
			}
			printer := upprinter.NewPrinter(options, upprinter.PrintHandlers{}, nil)
			printer.Write(sourceFile.AsNode(), sourceFile, writer, generator)
			fmt.Fprintln(out, encodeSourceMapResult(writer.String(), generator.RawSourceMap()))
		case "sourcemapctx":
			mode := fields[1]
			source := decodeHex(fields[2])
			scriptKind := core.ScriptKindTS
			fileName := "/project/src/main.ts"
			if mode == "mapped" {
				fileName = "/project/src/input.ts"
			} else if mode == "json" {
				scriptKind = core.ScriptKindJSON
				fileName = "/project/src/data.json"
			}
			sourceFile := parseSourceNamed(source, int(scriptKind), fileName)
			emitContext := upprinter.NewEmitContext()
			handlers := upprinter.PrintHandlers{}
			options := upprinter.PrinterOptions{NewLine: core.NewLineKindLF}
			node := sourceFile.AsNode()
			switch mode {
			case "ranges":
				variableStatement := findFirst(sourceFile.AsNode(), ast.KindVariableStatement)
				binary := findFirst(sourceFile.AsNode(), ast.KindBinaryExpression)
				functionDeclaration := findFirst(sourceFile.AsNode(), ast.KindFunctionDeclaration)
				returnStatement := findFirst(sourceFile.AsNode(), ast.KindReturnStatement)
				var blocks []*ast.Node
				collectKind(sourceFile.AsNode(), ast.KindBlock, &blocks)
				emitContext.AssignSourceMapRange(binary, variableStatement)
				emitContext.SetSourceMapRange(
					variableStatement,
					core.NewTextRange(binary.Pos(), variableStatement.End()),
				)
				emitContext.AddEmitFlags(
					functionDeclaration,
					upprinter.EFNoLeadingSourceMap|upprinter.EFNoTrailingSourceMap,
				)
				for _, block := range blocks {
					emitContext.SetTokenSourceMapRange(
						block,
						ast.KindOpenBraceToken,
						core.NewTextRange(returnStatement.Pos(), returnStatement.Pos()),
					)
					emitContext.SetTokenSourceMapRange(
						block,
						ast.KindCloseBraceToken,
						core.NewTextRange(returnStatement.End(), returnStatement.End()),
					)
				}
			case "nested":
				block := findFirst(sourceFile.AsNode(), ast.KindBlock)
				emitContext.AddEmitFlags(block, upprinter.EFNoNestedSourceMaps)
			case "tokenflags":
				var blocks []*ast.Node
				collectKind(sourceFile.AsNode(), ast.KindBlock, &blocks)
				for _, block := range blocks {
					emitContext.AddEmitFlags(
						block,
						upprinter.EFNoTokenLeadingSourceMaps|upprinter.EFNoTokenTrailingSourceMaps,
					)
				}
			case "mapped":
				prefix := "// original header é😀\n"
				mappedText := prefix + source
				mapped := &mappedSource{
					fileName: tspath.RootedFilePathFromNormalized("/project/orig/original.ts"),
					text:     mappedText,
					lineMap:  []core.TextPos(core.ComputeECMALineStarts(mappedText)),
				}
				beta := findFirstNamed(sourceFile.AsNode(), ast.KindIdentifier, "beta")
				prefixLength := len(prefix)
				handlers.MapSourcePosition = func(
					source sourcemap.Source,
					pos int,
				) (sourcemap.Source, int, bool) {
					if source.FileName() != sourceFile.FileName() {
						return source, pos, true
					}
					if pos >= beta.Pos() && pos < beta.End() {
						return nil, 0, false
					}
					return mapped, pos + prefixLength, true
				}
			case "assigned":
				original := findFirst(sourceFile.AsNode(), ast.KindIdentifier)
				cloned := original.Clone(emitContext.Factory)
				cloned.Loc = core.NewTextRange(-1, -1)
				emitContext.AssignCommentAndSourceMapRanges(cloned, original)
				node = cloned
			case "tokenclone":
				block := findFirst(sourceFile.AsNode(), ast.KindBlock)
				returnStatement := findFirst(sourceFile.AsNode(), ast.KindReturnStatement)
				emitContext.SetTokenSourceMapRange(
					block,
					ast.KindCloseBraceToken,
					core.NewTextRange(returnStatement.End(), returnStatement.End()),
				)
				cloned := block.Clone(emitContext.Factory)
				cloned.Loc = core.NewTextRange(-1, -1)
				emitContext.AssignSourceMapRange(cloned, block)
				node = cloned
			case "adjustedsame":
				handlers.MapSourcePosition = func(
					source sourcemap.Source,
					pos int,
				) (sourcemap.Source, int, bool) {
					return source, pos + 1, true
				}
			case "alternating":
				prefix := "mapped:"
				mappedText := prefix + source
				mapped := &mappedSource{
					fileName: tspath.RootedFilePathFromNormalized("/project/orig/alternate.ts"),
					text:     mappedText,
					lineMap:  []core.TextPos(core.ComputeECMALineStarts(mappedText)),
				}
				prefixLength := len(prefix)
				handlers.MapSourcePosition = func(
					source sourcemap.Source,
					pos int,
				) (sourcemap.Source, int, bool) {
					if source.FileName() != sourceFile.FileName() {
						return source, pos, true
					}
					if pos%2 == 0 {
						return mapped, pos + prefixLength, true
					}
					return source, pos, true
				}
			case "direct":
				node = findFirst(sourceFile.AsNode(), ast.KindVariableStatement)
			case "json":
			default:
				panic("unknown sourcemapctx mode: " + mode)
			}
			generator := sourcemap.NewGenerator(
				"/out.js",
				"",
				tspath.RootedDirectoryPathFromNormalized("/project"),
				tspath.CaseSensitive,
			)
			writer := upprinter.NewTextWriter(options.NewLine.GetNewLineCharacter(), 0)
			printer := upprinter.NewPrinter(options, handlers, emitContext)
			printer.Write(node, sourceFile, writer, generator)
			fmt.Fprintln(out, encodeSourceMapResult(writer.String(), generator.RawSourceMap()))
		default:
			panic("unknown oracle command: " + fields[0])
		}
	}
	if err := scanner.Err(); err != nil {
		panic(err)
	}
}
