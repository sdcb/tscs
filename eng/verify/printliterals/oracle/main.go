// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/printer/{utilities.go,printer.go,emitcontext.go}.
// Apache-2.0 modifications: offline oracle driving real upstream parser, AST, and printer literal paths.

package main

import (
	"bufio"
	"encoding/binary"
	"encoding/hex"
	"fmt"
	"os"
	"strconv"
	"strings"
	"unicode/utf16"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/parser"
	upprinter "github.com/microsoft/TypeScript/tsc/internal/printer"
	"github.com/microsoft/TypeScript/tsc/internal/stringutil"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
	localprinter "github.com/microsoft/TypeScript/tsc/printliteralsoracle/printer"
)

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

func encodeUTF16Hex(value string) string {
	var units []uint16
	for index := 0; index < len(value); {
		r, size := stringutil.DecodeJSStringRune(value[index:])
		index += size
		if r <= 0xFFFF {
			units = append(units, uint16(r))
		} else {
			high, low := utf16.EncodeRune(r)
			units = append(units, uint16(high), uint16(low))
		}
	}
	result := make([]byte, len(units)*2)
	for index, unit := range units {
		binary.BigEndian.PutUint16(result[index*2:], unit)
	}
	return hex.EncodeToString(result)
}

func bit(value bool) string {
	if value {
		return "1"
	}
	return "0"
}

func parseInt(value string) int {
	parsed, err := strconv.Atoi(value)
	if err != nil {
		panic(err)
	}
	return parsed
}

func parseUint32(value string) uint32 {
	parsed, err := strconv.ParseUint(value, 10, 32)
	if err != nil {
		panic(err)
	}
	return uint32(parsed)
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

func collectKind(node *ast.Node, kind ast.Kind, result *[]*ast.Node) {
	if node.Kind == kind {
		*result = append(*result, node)
	}
	node.ForEachChild(func(child *ast.Node) bool {
		collectKind(child, kind, result)
		return false
	})
}

func selectParsedNode(sourceFile *ast.SourceFile, kind int, ordinal int, mutation int) *ast.Node {
	var nodes []*ast.Node
	collectKind(sourceFile.AsNode(), ast.Kind(kind), &nodes)
	if ordinal < 0 || ordinal >= len(nodes) {
		panic(fmt.Sprintf("literal ordinal %d out of range for kind %d", ordinal, kind))
	}
	node := nodes[ordinal]
	switch mutation {
	case 0:
	case 1:
		node.Loc = core.NewTextRange(-1, -1)
	case 2:
		node.Parent = nil
	case 3:
		node.Flags |= ast.NodeFlagsSynthesized
	case 4:
		node.Flags |= ast.NodeFlagsReparserTransformedLiteral
	case 5:
		node.Loc = core.NewTextRange(0, 0)
	case 6:
		node.Loc = core.NewTextRange(node.Pos(), -1)
	default:
		panic(fmt.Sprintf("unknown mutation %d", mutation))
	}
	return node
}

func makeSynthetic(
	kind int,
	text string,
	rawText string,
	tokenFlags int,
	templateFlags int,
	nodeFlags uint32,
	locPos int,
	locEnd int,
	sourceMode int,
	sourceFile *ast.SourceFile,
) *ast.Node {
	factory := ast.NewNodeFactory(ast.NodeFactoryHooks{})
	var node *ast.Node
	switch ast.Kind(kind) {
	case ast.KindIdentifier:
		node = factory.NewIdentifier(text)
	case ast.KindStringLiteral:
		node = factory.NewStringLiteral(text, ast.TokenFlags(tokenFlags))
	case ast.KindNumericLiteral:
		node = factory.NewNumericLiteral(text, ast.TokenFlags(tokenFlags))
	case ast.KindBigIntLiteral:
		node = factory.NewBigIntLiteral(text, ast.TokenFlags(tokenFlags))
	case ast.KindRegularExpressionLiteral:
		node = factory.NewRegularExpressionLiteral(text, ast.TokenFlags(tokenFlags))
	case ast.KindNoSubstitutionTemplateLiteral:
		node = factory.NewNoSubstitutionTemplateLiteral(text, ast.TokenFlags(templateFlags))
		node.TemplateLiteralLikeData().RawText = rawText
	case ast.KindTemplateHead:
		node = factory.NewTemplateHead(text, rawText, ast.TokenFlags(templateFlags))
	case ast.KindTemplateMiddle:
		node = factory.NewTemplateMiddle(text, rawText, ast.TokenFlags(templateFlags))
	case ast.KindTemplateTail:
		node = factory.NewTemplateTail(text, rawText, ast.TokenFlags(templateFlags))
	default:
		panic(fmt.Sprintf("unsupported synthetic kind %d", kind))
	}
	node.Flags = ast.NodeFlags(nodeFlags)
	node.Loc = core.NewTextRange(locPos, locEnd)
	if sourceMode == 1 {
		node.Parent = sourceFile.AsNode()
	} else if sourceMode == 3 {
		var typeNodes []*ast.Node
		collectKind(sourceFile.AsNode(), ast.KindLiteralType, &typeNodes)
		if len(typeNodes) == 0 {
			panic("sourceMode 3 requires a LiteralType node")
		}
		node.Parent = typeNodes[0]
	}
	return node
}

func emitWithOptions(
	node *ast.Node,
	sourceFile *ast.SourceFile,
	target int,
	neverAsciiEscape bool,
	terminateUnterminatedLiterals bool,
	noAsciiEscaping bool,
) string {
	options := upprinter.PrinterOptions{
		NewLine:                       core.NewLineKindLF,
		Target:                        core.ScriptTarget(target),
		RemoveComments:                true,
		NeverAsciiEscape:              neverAsciiEscape,
		TerminateUnterminatedLiterals: terminateUnterminatedLiterals,
	}
	var emitContext *upprinter.EmitContext
	if noAsciiEscaping {
		emitContext = upprinter.NewEmitContext()
		emitContext.AddEmitFlags(node, upprinter.EFNoAsciiEscaping)
	}
	printer := upprinter.NewPrinter(options, upprinter.PrintHandlers{}, emitContext)
	return printer.Emit(node, sourceFile)
}

func runCatching(operation func() string) (result string) {
	defer func() {
		if recover() != nil {
			result = "ERR"
		}
	}()
	return operation()
}

func main() {
	scanner := bufio.NewScanner(os.Stdin)
	scanner.Buffer(make([]byte, 64*1024), 16*1024*1024)
	out := bufio.NewWriter(os.Stdout)
	defer out.Flush()

	for scanner.Scan() {
		fields := strings.Fields(scanner.Text())
		switch fields[0] {
		case "can":
			flags := parseInt(fields[1])
			sourceFile := parseSource(decodeHex(fields[2]))
			node := selectParsedNode(sourceFile, parseInt(fields[3]), parseInt(fields[4]), parseInt(fields[5]))
			result := runCatching(func() string {
				return "B|" + bit(localprinter.OracleCanUseOriginalText(node, flags))
			})
			fmt.Fprintln(out, result)
		case "text":
			flags := parseInt(fields[1])
			sourceFile := parseSource(decodeHex(fields[2]))
			node := selectParsedNode(sourceFile, parseInt(fields[3]), parseInt(fields[4]), parseInt(fields[5]))
			sourceMode := parseInt(fields[6])
			result := runCatching(func() string {
				var file *ast.SourceFile
				if sourceMode == 0 {
					file = sourceFile
				}
				return "T|" + encodeUTF16Hex(localprinter.OracleGetLiteralText(node, file, flags))
			})
			fmt.Fprintln(out, result)
		case "node":
			flags := parseInt(fields[1])
			if flags != 0 {
				panic("node command requires flags 0")
			}
			target := parseInt(fields[2])
			noAsciiEscaping := fields[3] == "1"
			sourceFile := parseSource(decodeHex(fields[4]))
			node := selectParsedNode(sourceFile, parseInt(fields[5]), parseInt(fields[6]), parseInt(fields[7]))
			sourceMode := parseInt(fields[8])
			result := runCatching(func() string {
				var file *ast.SourceFile
				if sourceMode == 0 {
					file = sourceFile
				}
				return "P|" + encodeUTF16Hex(emitWithOptions(node, file, target, false, false, noAsciiEscaping))
			})
			fmt.Fprintln(out, result)
		case "emit":
			target := parseInt(fields[1])
			neverAsciiEscape := fields[2] == "1"
			terminateUnterminatedLiterals := fields[3] == "1"
			noAsciiEscaping := fields[4] == "1"
			sourceFile := parseSource(decodeHex(fields[5]))
			node := selectParsedNode(sourceFile, parseInt(fields[6]), parseInt(fields[7]), parseInt(fields[8]))
			sourceMode := parseInt(fields[9])
			result := runCatching(func() string {
				var file *ast.SourceFile
				if sourceMode == 0 {
					file = sourceFile
				}
				return "P|" + encodeUTF16Hex(emitWithOptions(
					node,
					file,
					target,
					neverAsciiEscape,
					terminateUnterminatedLiterals,
					noAsciiEscaping,
				))
			})
			fmt.Fprintln(out, result)
		case "synth", "stext", "snode", "semit":
			operation := fields[0]
			flags := parseInt(fields[1])
			target := parseInt(fields[2])
			neverAsciiEscape := fields[3] == "1"
			terminateUnterminatedLiterals := fields[4] == "1"
			noAsciiEscaping := fields[5] == "1"
			sourceFile := parseSource(decodeHex(fields[15]))
			node := makeSynthetic(
				parseInt(fields[6]),
				decodeHex(fields[7]),
				decodeHex(fields[8]),
				parseInt(fields[9]),
				parseInt(fields[10]),
				parseUint32(fields[11]),
				parseInt(fields[12]),
				parseInt(fields[13]),
				parseInt(fields[14]),
				sourceFile,
			)
			result := runCatching(func() string {
				switch operation {
				case "synth":
					return "B|" + bit(localprinter.OracleCanUseOriginalText(node, flags))
				case "snode":
					if flags != 0 {
						panic("snode requires flags 0")
					}
					var file *ast.SourceFile
					if parseInt(fields[14]) != 0 {
						file = sourceFile
					}
					return "P|" + encodeUTF16Hex(emitWithOptions(node, file, target, false, false, noAsciiEscaping))
				case "semit":
					var file *ast.SourceFile
					if parseInt(fields[14]) != 0 {
						file = sourceFile
					}
					return "P|" + encodeUTF16Hex(emitWithOptions(
						node,
						file,
						target,
						neverAsciiEscape,
						terminateUnterminatedLiterals,
						noAsciiEscaping,
					))
				default:
					var file *ast.SourceFile
					if parseInt(fields[14]) != 0 {
						file = sourceFile
					}
					return "T|" + encodeUTF16Hex(localprinter.OracleGetLiteralText(node, file, flags))
				}
			})
			fmt.Fprintln(out, result)
		default:
			panic("unknown oracle command: " + fields[0])
		}
	}
	if err := scanner.Err(); err != nil {
		panic(err)
	}
}
