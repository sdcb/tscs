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

func parseSource(text string, scriptKind int) *ast.SourceFile {
	fileName := tspath.RootedFilePathFromNormalized("/main.ts")
	return parser.ParseSourceFile(
		ast.SourceFileParseOptions{
			FileName: fileName,
			PathKey:  tspath.CaseSensitive.PathKey(tspath.RootedPath(fileName)),
		},
		text,
		core.ScriptKind(scriptKind),
	)
}

func emitSource(source string, scriptKind, newLine, target int, removeComments, omitSemicolon, neverAscii, preserveLines, terminateUnterminated bool) string {
	options := upprinter.PrinterOptions{
		NewLine:                       core.NewLineKind(newLine),
		Target:                        core.ScriptTarget(target),
		RemoveComments:                removeComments,
		OmitTrailingSemicolon:         omitSemicolon,
		NeverAsciiEscape:              neverAscii,
		PreserveSourceNewlines:        preserveLines,
		TerminateUnterminatedLiterals: terminateUnterminated,
	}
	printer := upprinter.NewPrinter(options, upprinter.PrintHandlers{}, nil)
	sourceFile := parseSource(source, scriptKind)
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
			sourceBytes, err := hex.DecodeString(fields[9])
			if err != nil {
				panic(err)
			}
			emitted := emitSource(
				string(sourceBytes),
				parseInt(fields[1]),
				parseInt(fields[2]),
				parseInt(fields[3]),
				fields[4] == "1",
				fields[5] == "1",
				fields[6] == "1",
				fields[7] == "1",
				fields[8] == "1",
			)
			fmt.Fprintln(out, hex.EncodeToString([]byte(emitted)))
		default:
			panic("unknown oracle command: " + fields[0])
		}
	}
	if err := scanner.Err(); err != nil {
		panic(err)
	}
}
