// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/printer/{textwriter.go,emittextwriter.go,
// singlelinestringwriter.go,semicolon_writer.go,utilities.go}.
// Apache-2.0 modifications: offline command oracle that drives the upstream Go writer implementations.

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

	"github.com/microsoft/TypeScript/tsc/internal/stringutil"
	"github.com/microsoft/TypeScript/tsc/textwriteroracle/printer"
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

func main() {
	scanner := bufio.NewScanner(os.Stdin)
	scanner.Buffer(make([]byte, 64*1024), 4*1024*1024)
	out := bufio.NewWriter(os.Stdout)
	defer out.Flush()

	var writer printer.EmitTextWriter
	var release func()
	for scanner.Scan() {
		fields := strings.Fields(scanner.Text())
		if len(fields) == 0 {
			fmt.Fprintln(out, "OK")
			continue
		}
		switch fields[0] {
		case "meta":
			fmt.Fprintf(out, "M|%d\n", printer.GetDefaultIndentSize())
		case "nw":
			writer = printer.NewTextWriter(decodeHex(fields[1]), parseInt(fields[2]))
			fmt.Fprintln(out, "OK")
		case "sl":
			writer, release = printer.GetSingleLineStringWriter()
			fmt.Fprintln(out, "OK")
		case "rel":
			release()
			release = nil
			fmt.Fprintln(out, "OK")
		case "wrap":
			writer = printer.OracleGetTrailingSemicolonDeferringWriter(writer)
			fmt.Fprintln(out, "OK")
		case "grow":
			didGrow := printer.OracleGrow(writer, parseInt(fields[1]))
			fmt.Fprintf(out, "G|%s\n", bit(didGrow))
		case "inc":
			writer.IncreaseIndent()
			fmt.Fprintln(out, "OK")
		case "dec":
			writer.DecreaseIndent()
			fmt.Fprintln(out, "OK")
		case "clear":
			writer.Clear()
			fmt.Fprintln(out, "OK")
		case "wr":
			writer.Write(decodeHex(fields[1]))
			fmt.Fprintln(out, "OK")
		case "raw":
			writer.RawWrite(decodeHex(fields[1]))
			fmt.Fprintln(out, "OK")
		case "wc":
			writer.WriteComment(decodeHex(fields[1]))
			fmt.Fprintln(out, "OK")
		case "wk":
			writer.WriteKeyword(decodeHex(fields[1]))
			fmt.Fprintln(out, "OK")
		case "wo":
			writer.WriteOperator(decodeHex(fields[1]))
			fmt.Fprintln(out, "OK")
		case "wp":
			writer.WritePunctuation(decodeHex(fields[1]))
			fmt.Fprintln(out, "OK")
		case "ws":
			writer.WriteSpace(decodeHex(fields[1]))
			fmt.Fprintln(out, "OK")
		case "wsl":
			writer.WriteStringLiteral(decodeHex(fields[1]))
			fmt.Fprintln(out, "OK")
		case "wpa":
			writer.WriteParameter(decodeHex(fields[1]))
			fmt.Fprintln(out, "OK")
		case "wpr":
			writer.WriteProperty(decodeHex(fields[1]))
			fmt.Fprintln(out, "OK")
		case "wsy":
			writer.WriteSymbol(decodeHex(fields[1]), nil)
			fmt.Fprintln(out, "OK")
		case "wts":
			writer.WriteTrailingSemicolon(decodeHex(fields[1]))
			fmt.Fprintln(out, "OK")
		case "wlit":
			writer.WriteLiteral(decodeHex(fields[1]))
			fmt.Fprintln(out, "OK")
		case "line":
			writer.WriteLine()
			fmt.Fprintln(out, "OK")
		case "force":
			writer.WriteLineForce(fields[1] == "1")
			fmt.Fprintln(out, "OK")
		case "snap":
			fmt.Fprintf(
				out,
				"S|%s|%d|%d|%d|%d|%s|%s|%s\n",
				encodeUTF16Hex(writer.String()),
				writer.GetTextPos(),
				writer.GetLine(),
				int(writer.GetColumn()),
				writer.GetIndent(),
				bit(writer.IsAtStartOfLine()),
				bit(writer.HasTrailingComment()),
				bit(writer.HasTrailingWhitespace()),
			)
		case "esc":
			input := decodeHex(fields[3])
			quoteChar := printer.QuoteChar(parseInt(fields[2]))
			var result string
			switch fields[1] {
			case "std":
				result = printer.EscapeString(input, quoteChar)
			case "nonascii":
				result = printer.OracleEscapeNonAsciiString(input, quoteChar)
			case "jsx":
				result = printer.OracleEscapeJsxAttributeString(input, quoteChar)
			default:
				panic("unknown escape mode: " + fields[1])
			}
			fmt.Fprintf(out, "E|%s\n", encodeUTF16Hex(result))
		default:
			panic("unknown oracle command: " + fields[0])
		}
	}
	if err := scanner.Err(); err != nil {
		panic(err)
	}
}
