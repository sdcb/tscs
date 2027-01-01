// Derived from microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/stringutil/{compare.go,util_test.go,js_case_test.go}.
// Apache-2.0 modifications for TypeScriptCS: differential oracle and table
// generator against Go 1.27.4 and the read-only upstream package.

package main

import (
	"bufio"
	"encoding/binary"
	"fmt"
	"os"
	"runtime"
	"strings"
	"unicode"

	"github.com/microsoft/TypeScript/tsc/internal/stringutil"
)

type mapping struct {
	from rune
	to   rune
}

type oracleWriter struct {
	w   *bufio.Writer
	buf [4]byte
	err error
}

func (o *oracleWriter) bytes(value []byte) {
	if o.err == nil {
		_, o.err = o.w.Write(value)
	}
}

func (o *oracleWriter) u8(value byte) {
	if o.err == nil {
		o.err = o.w.WriteByte(value)
	}
}

func (o *oracleWriter) u32(value uint32) {
	binary.LittleEndian.PutUint32(o.buf[:], value)
	o.bytes(o.buf[:])
}

func (o *oracleWriter) i32(value int32) {
	o.u32(uint32(value))
}

func (o *oracleWriter) str(value string) {
	o.u32(uint32(len(value)))
	o.bytes([]byte(value))
}

func (o *oracleWriter) boolean(value bool) {
	if value {
		o.u8(1)
	} else {
		o.u8(0)
	}
}

type textTransformCase struct {
	input    string
	maxRunes int
}

type compareCase struct {
	left   string
	right  string
	prefix string
	suffix string
}

type runePair struct {
	high int
	low  int
}

func writeOracle() error {
	writer := bufio.NewWriterSize(os.Stdout, 1<<20)
	out := &oracleWriter{w: writer}

	out.bytes([]byte("STS1"))
	out.str(runtime.Version())
	out.str(unicode.Version)
	const scalarCount = 0x110000 - 0x800
	out.u32(scalarCount)

	for value := 0; value <= unicode.MaxRune; value++ {
		if value >= 0xD800 && value <= 0xDFFF {
			continue
		}
		r := rune(value)
		text := string(r)
		decoded, decodedSize := stringutil.DecodeJSStringRune(text)
		out.u32(uint32(r))
		out.u32(uint32(unicode.ToLower(r)))
		out.u32(uint32(unicode.ToUpper(r)))
		out.u32(uint32(unicode.SimpleFold(r)))
		out.boolean(stringutil.IsUnicodeIdentifierStart(r))
		out.boolean(stringutil.IsUnicodeIdentifierPart(r))
		out.str(stringutil.ToLowerJS(text))
		out.str(stringutil.ToUpperJS(text))
		out.u32(uint32(decoded))
		out.u32(uint32(decodedSize))
	}

	highSurrogate := stringutil.EncodeJSStringRune(0xD800)
	lowSurrogate := stringutil.EncodeJSStringRune(0xDC00)
	deseretUpper := string(rune(0x10400))
	deseretLower := string(rune(0x10428))
	jsCases := []string{
		"HELLO",
		"hello",
		"\u0130SPANYOL",
		"\u03A3",
		"\u039F\u03A3",
		"\u03A9",
		"\u00DFfoo",
		"\u03C9",
		"\uFB01oo",
		"\u0295\u03A3",
		"\u02B0\u03A3",
		"\u0345\u03A3",
		"\u00AA\u03A3",
		"\u00BA\u03A3",
		"\u2160\u03A3",
		"\u1C89\u03A3",
		"\uA7CB\u03A3",
		"\u03A3A",
		"\u03A3\u2160",
		"\u03A3\u0345A",
		"\u039F\u03A3\u03A3",
		"\u039F\u03A3\u0345",
		"\u039F\u03A3\u0345A",
		"\u0130",
		"stra\u00DFe",
		"\u0390",
		"\u4E2D\u6587",
		"\U0001F600a",
		"A" + highSurrogate + "B",
		highSurrogate + "\u03A3",
		lowSurrogate + "x",
		deseretUpper + deseretLower,
		deseretUpper + "\u03A3",
		"\u03A3" + deseretUpper,
		"a b",
		";/?:@&=+$,#",
		"\u2460\u216B\u3128\u3129 U1[abc]",
		"\U0001F600",
		highSurrogate,
		"%\r\n",
		"",
		"abc",
		"\U0001F600a",
		highSurrogate + "x" + lowSurrogate,
		highSurrogate + lowSurrogate,
		highSurrogate + lowSurrogate + highSurrogate + lowSurrogate,
	}
	out.u32(uint32(len(jsCases)))
	for _, input := range jsCases {
		// Go's separately concatenated WTF-8 surrogate sentinels are already
		// combined in .NET's UTF-16 representation. Canonicalize both sides
		// before comparing JS casing and encodeURI results.
		canonical := stringutil.CombineSurrogatePairs(input)
		out.str(input)
		out.str(stringutil.ToLowerJS(canonical))
		out.str(stringutil.ToUpperJS(canonical))
		out.str(stringutil.EncodeURI(canonical))
		out.str(canonical)
	}

	textCases := []textTransformCase{
		{"", 1},
		{"a", 1},
		{"ABC", 2},
		{"\u00C4BC", 2},
		{"\u0130X", 2},
		{"\u00DFA", 2},
		{"\U00010400A", 2},
		{"\U0001F600A", 2},
		{"''", 1},
		{"'a'", 2},
		{"\"abc\"", 3},
		{"\x60x\x60", 1},
		{"'", 0},
		{"'a\"", 2},
		{"'\U0001F600'", 1},
		{"\"a\\\"b\"", 5},
		{"\\a", 2},
		{"\\\n", 2},
		{"\\\\x", 2},
		{"\\\U0001F600", 2},
		{"\\\r\n", 2},
		{"\x60\x60\x60", 1},
		{"\uFEFFabc", 4},
		{"abc", 3},
		{"\u00FE\u00FF", 1},
		{"\uFEFF", 1},
		{"a\U0001F600b", 1},
		{"a\U0001F600b", 2},
		{"a\U0001F600b", 3},
		{"a\U0001F600b", 0},
		{"a\U0001F600b", -1},
		{"\u00E9\u4E2D\U0001F600", 2},
		{"\u00E9\u4E2D\U0001F600", 1},
	}
	out.u32(uint32(len(textCases)))
	for _, tc := range textCases {
		out.str(tc.input)
		out.str(stringutil.LowerFirstChar(tc.input))
		out.str(stringutil.StripQuotes(tc.input))
		out.str(stringutil.UnquoteString(tc.input))
		out.str(stringutil.RemoveByteOrderMark(tc.input))
		out.str(stringutil.AddUTF8ByteOrderMark(tc.input))
		out.i32(int32(tc.maxRunes))
		out.str(stringutil.TruncateByRunes(tc.input, tc.maxRunes))
	}

	splitCases := []string{
		"",
		"a",
		"a\n",
		"\n",
		"\n\n",
		"a\r\nb\rc\n",
		"a\r\r\nb",
		"a\u2028b",
		"  a\n    b",
		"\u00A0a\n\u3000b",
		" a\n\u00A0b",
		"a\n  b",
		"\n\tfoo",
		"\uFEFF\ta\r\n  b",
	}
	out.u32(uint32(len(splitCases)))
	for _, input := range splitCases {
		lines := stringutil.SplitLines(input)
		out.str(input)
		out.u32(uint32(len(lines)))
		for _, line := range lines {
			out.str(line)
		}
		out.i32(int32(stringutil.GuessIndentation(lines)))
	}

	runeCases := []int{
		-1, 0, 0x09, 0x0A, 0x0B, 0x0C, 0x0D, 0x20, 0x2F, 0x30, 0x37, 0x38,
		0x39, 0x3A, 0x40, 0x41, 0x46, 0x47, 0x5A, 0x5B, 0x60, 0x61, 0x66,
		0x67, 0x7A, 0x7F, 0x80, 0x85, 0xA0, 0x1680, 0x180E, 0x2000, 0x200B,
		0x200C, 0x2028, 0x2029, 0x202F, 0x205F, 0x3000, 0xD7FF, 0xD800,
		0xDBFF, 0xDC00, 0xDFFF, 0xE000, 0xFEFF, 0xFFFF, 0x10000,
		0x10FFFF, 0x110000,
	}
	out.u32(uint32(len(runeCases)))
	for _, value := range runeCases {
		r := rune(value)
		out.i32(int32(r))
		out.boolean(stringutil.IsWhiteSpaceLike(r))
		out.boolean(stringutil.IsWhiteSpaceSingleLine(r))
		out.boolean(stringutil.IsLineBreak(r))
		out.boolean(stringutil.IsDigit(r))
		out.boolean(stringutil.IsOctalDigit(r))
		out.boolean(stringutil.IsHexDigit(r))
		out.boolean(stringutil.IsASCIILetter(r))
		out.boolean(stringutil.IsHighSurrogate(r))
		out.boolean(stringutil.IsLowSurrogate(r))
		out.boolean(stringutil.IsSurrogate(r))
	}

	codePoints := []rune{-1, 0, 0x41, 0xD7FF, 0xD800, 0xDBFF, 0xDC00, 0xDFFF, 0xE000, 0xFFFF, 0x10000, 0x10400, 0x1F600, 0x10FFFF, 0x110000}
	out.u32(uint32(len(codePoints)))
	for _, r := range codePoints {
		high, low := stringutil.CodePointToSurrogatePair(r)
		out.i32(int32(r))
		out.i32(int32(high))
		out.i32(int32(low))
	}

	pairs := []runePair{
		{0xD83D, 0xDE00},
		{0xD800, 0xDC00},
		{0xDBFF, 0xDFFF},
		{0xD800, 0xD800},
		{0xDC00, 0xD800},
		{0x41, 0xDC00},
		{0xD800, 0x41},
		{0xD7FF, 0xDC00},
		{0xD800, 0xE000},
	}
	out.u32(uint32(len(pairs)))
	for _, pair := range pairs {
		out.i32(int32(pair.high))
		out.i32(int32(pair.low))
		out.u32(uint32(stringutil.SurrogatePairToCodePoint(rune(pair.high), rune(pair.low))))
	}

	compareCases := []compareCase{
		{"", "", "", ""},
		{"", "a", "", ""},
		{"a", "", "", ""},
		{"a", "A", "a", "A"},
		{"AbC", "aBc", "Ab", "bc"},
		{"Hello", "he", "He", "hello"},
		{"abcHello", "hello", "a", "Hello"},
		{"\u0130", "i", "\u0130", "i"},
		{"\u0131", "I", "\u0131", "I"},
		{"K", "\u212A", "K", "\u212A"},
		{"k", "\u212A", "k", "\u212A"},
		{"S", "\u017F", "S", "\u017F"},
		{"\u03C3", "\u03C2", "\u03C3", "\u03C2"},
		{"\u00B5", "\u03BC", "\u00B5", "\u03BC"},
		{"\u00DF", "\u1E9E", "\u00DF", "\u1E9E"},
		{"\u039F\u03A3", "\u03BF\u03C2", "\u039F\u03A3", "\u03BF\u03C2"},
		{"\u01C4", "\u01C5", "\u01C4", "\u01C5"},
		{"\u01C5", "\u01C6", "\u01C5", "\u01C6"},
		{"\u0398", "\u03D1", "\u0398", "\u03D1"},
		{"\u03D1", "\u03F4", "\u03D1", "\u03F4"},
		{"\u1C89", "\u1C8A", "\u1C89", "\u1C8A"},
		{"\uA7CB", "\u0264", "\uA7CB", "\u0264"},
		{"\uA7CC", "\uA7CD", "\uA7CC", "\uA7CD"},
		{"a", "aa", "a", "aa"},
		{"\uE000", "\U0001F600", "", ""},
		{"\U0001F600", "\uE000", "\U0001F600", ""},
		{"\uFFFF", "\U0001F600", "\uFFFF", ""},
		{"abc", "ab", "ab", "bc"},
		{"aba", "ab", "ab", "ba"},
		{"abc", "", "", "abc"},
		{"\U0001F600", "\U0001F600", "\U0001F600", ""},
		{"aXc", "A", "A", "C"},
		{"stra\u00DFe", "STRASSE", "stra\u00DFe", "STRASSE"},
		{"x", "X", "x", "X"},
		{"\u1C89", "\u1C89", "\u1C89", "\u1C89"},
		{"\u212A", "K", "K", "K"},
		{"K", "\u212A", "\u212A", "\u212A"},
		{"\u212A", "k", "k", "k"},
		{"\uA7CB", "\u0264", "\u0264", "\u0264"},
		{"\u1C89", "\u1C8A", "\u1C8A", "\u1C8A"},
		{"\U0001F600", "\u00E9", "\u00E9", "\u00E9"},
		{"\u1C89", "\u00E9", "\u00E9", "\u00E9"},
		{"abc", "abc", "abcd", "abcd"},
		{highSurrogate, lowSurrogate, highSurrogate, lowSurrogate},
		{highSurrogate, "\uFFFD", highSurrogate, "\uFFFD"},
		{highSurrogate, "\uFFFD\uFFFD\uFFFD", highSurrogate, "\uFFFD\uFFFD\uFFFD"},
		{highSurrogate, "\uFFFF", highSurrogate, "\uFFFF"},
		{highSurrogate + "A", "\uFFFDA", highSurrogate + "A", "\uFFFDA"},
		{highSurrogate, "A", "A", "A"},
	}
	out.u32(uint32(len(compareCases)))
	for _, tc := range compareCases {
		out.str(tc.left)
		out.str(tc.right)
		out.str(tc.prefix)
		out.str(tc.suffix)
		out.i32(int32(stringutil.CompareStringsCaseInsensitive(tc.left, tc.right)))
		out.i32(int32(stringutil.CompareStringsCaseSensitive(tc.left, tc.right)))
		out.boolean(stringutil.EquateStringCaseInsensitive(tc.left, tc.right))
		out.boolean(stringutil.EquateStringCaseSensitive(tc.left, tc.right))
		out.boolean(stringutil.HasPrefix(tc.left, tc.prefix, true))
		out.boolean(stringutil.HasPrefix(tc.left, tc.prefix, false))
		out.boolean(stringutil.HasSuffix(tc.left, tc.suffix, true))
		out.boolean(stringutil.HasSuffix(tc.left, tc.suffix, false))
		out.boolean(stringutil.HasPrefixAndSuffixWithoutOverlap(tc.left, tc.prefix, tc.suffix, true))
		out.boolean(stringutil.HasPrefixAndSuffixWithoutOverlap(tc.left, tc.prefix, tc.suffix, false))
		out.i32(int32(stringutil.CompareStringsCaseInsensitiveThenSensitive(tc.left, tc.right)))
		out.i32(int32(stringutil.CompareStringsCaseInsensitiveEslintCompatible(tc.left, tc.right)))
	}

	wtf8Cases := [][]byte{
		{},
		{0x41},
		{0xC3, 0xA9},
		{0xE4, 0xB8, 0xAD},
		{0xF0, 0x9F, 0x98, 0x80},
		{0xED, 0xA0, 0x80},
		{0xED, 0xB0, 0x80},
		{0xE2, 0x82},
		{0xC0, 0xAF},
		{0xED, 0xA0, 0x41},
	}
	out.u32(uint32(len(wtf8Cases)))
	for _, input := range wtf8Cases {
		decoded, size := stringutil.DecodeJSStringRune(string(input))
		out.u32(uint32(len(input)))
		out.bytes(input)
		out.i32(int32(decoded))
		out.u32(uint32(size))
	}

	encodeCases := []rune{-1, 0, 0x41, 0xD7FF, 0xD800, 0xDBFF, 0xDC00, 0xDFFF, 0xE000, 0xFFFF, 0x10000, 0x10400, 0x1F600, 0x10FFFF, 0x110000}
	out.u32(uint32(len(encodeCases)))
	for _, r := range encodeCases {
		out.i32(int32(r))
		out.str(stringutil.EncodeJSStringRune(r))
	}

	if out.err != nil {
		return out.err
	}
	if err := writer.Flush(); err != nil {
		return err
	}
	return out.err
}

func writeMappingTable(builder *strings.Builder, name string, mappings []mapping) {
	fmt.Fprintf(builder, "    private static readonly GoCaseMapping[] %s = new GoCaseMapping[]\n    {\n", name)
	for _, item := range mappings {
		fmt.Fprintf(builder, "        new GoCaseMapping(0x%04X, 0x%04X),\n", item.from, item.to)
	}
	builder.WriteString("    };\n")
}

func generateTables(outputPath string) error {
	var lower []mapping
	var upper []mapping
	var fold []mapping
	for value := 0; value <= unicode.MaxRune; value++ {
		if value >= 0xD800 && value <= 0xDFFF {
			continue
		}
		r := rune(value)
		if mapped := unicode.ToLower(r); mapped != r {
			lower = append(lower, mapping{r, mapped})
		}
		if mapped := unicode.ToUpper(r); mapped != r {
			upper = append(upper, mapping{r, mapped})
		}
		if mapped := unicode.SimpleFold(r); mapped != r {
			fold = append(fold, mapping{r, mapped})
		}
	}

	var builder strings.Builder
	builder.WriteString("// <auto-generated>\n")
	fmt.Fprintf(&builder, "// Generated by eng/verify/stringutil/oracle/main.go --generate-tables\n")
	fmt.Fprintf(&builder, "// with %s (Unicode %s).\n", runtime.Version(), unicode.Version)
	builder.WriteString("// Derived from Go's unicode.ToLower, unicode.ToUpper, and unicode.SimpleFold tables\n")
	builder.WriteString("// used by microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7)\n")
	builder.WriteString("// internal/stringutil/compare.go.\n")
	builder.WriteString("// Modifications for TypeScriptCS: sorted lookup tables and C# naming.\n")
	builder.WriteString("// Licensed under the Apache License, Version 2.0.\n")
	builder.WriteString("// </auto-generated>\n\n")
	builder.WriteString("namespace TypeScriptCS.StringUtil;\n\n")
	builder.WriteString("internal static partial class StringUtil\n{\n")
	builder.WriteString("    private readonly struct GoCaseMapping\n    {\n")
	builder.WriteString("        public readonly int From;\n")
	builder.WriteString("        public readonly int To;\n\n")
	builder.WriteString("        public GoCaseMapping(int from, int to)\n        {\n")
	builder.WriteString("            From = from;\n            To = to;\n        }\n    }\n\n")
	writeMappingTable(&builder, "GoLowerCaseMappings", lower)
	builder.WriteString("\n")
	writeMappingTable(&builder, "GoUpperCaseMappings", upper)
	builder.WriteString("\n")
	writeMappingTable(&builder, "GoSimpleFoldMappings", fold)
	builder.WriteString("}\n")
	return os.WriteFile(outputPath, []byte(builder.String()), 0o644)
}

func main() {
	if len(os.Args) == 3 && os.Args[1] == "--generate-tables" {
		if err := generateTables(os.Args[2]); err != nil {
			fmt.Fprintln(os.Stderr, err)
			os.Exit(1)
		}
		return
	}
	if len(os.Args) != 1 {
		fmt.Fprintln(os.Stderr, "usage: oracle [--generate-tables <output.cs>]")
		os.Exit(2)
	}
	if err := writeOracle(); err != nil {
		fmt.Fprintln(os.Stderr, err)
		os.Exit(1)
	}
}
