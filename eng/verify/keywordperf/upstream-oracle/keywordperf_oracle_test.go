// Derived from microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Licensed under the Apache License, Version 2.0; modified for TypeScriptCS.
// Apache-2.0 modifications: read-only overlay oracle for keyword lookup,
// keyword hash values, and UTF-16/raw-byte inputs.

package scanner

import (
	"encoding/hex"
	"fmt"
	"os"
	"sort"
	"strconv"
	"strings"
	"testing"
	"unicode/utf16"
)

func TestKeywordPerfOracle(t *testing.T) {
	inputPath := os.Getenv("TSCS_KEYWORDPERF_INPUT")
	outputPath := os.Getenv("TSCS_KEYWORDPERF_OUTPUT")
	if inputPath == "" || outputPath == "" {
		t.Fatal("TSCS_KEYWORDPERF_INPUT and TSCS_KEYWORDPERF_OUTPUT are required")
	}

	var output strings.Builder
	fmt.Fprintf(
		&output,
		"CONST\t%d\t%d\t0x%08x\n",
		minKeywordLength,
		maxKeywordLength,
		uint32(keywordHashMultiplier),
	)

	keywords := make([]string, 0, len(textToKeyword))
	for text := range textToKeyword {
		keywords = append(keywords, text)
	}
	sort.Strings(keywords)
	for _, text := range keywords {
		fmt.Fprintf(
			&output,
			"KEYWORD\t%x\t%d\t%d\t%d\n",
			[]byte(text),
			int(lookupKeyword(text)),
			int(GetIdentifierToken(text)),
			int(keywordHash(text, keywordHashMultiplier)),
		)
	}
	output.WriteString("RESULTS\n")

	inputBytes, err := os.ReadFile(inputPath)
	if err != nil {
		t.Fatalf("read oracle input: %v", err)
	}
	for lineNumber, line := range strings.Split(string(inputBytes), "\n") {
		if line == "" {
			continue
		}
		parts := strings.Split(line, "\t")
		if len(parts) != 2 {
			t.Fatalf("malformed oracle input at line %d: %q", lineNumber+1, line)
		}
		data, err := hex.DecodeString(parts[1])
		if err != nil {
			t.Fatalf("decode oracle input at line %d: %v", lineNumber+1, err)
		}

		var text string
		switch parts[0] {
		case "U":
			if len(data)%2 != 0 {
				t.Fatalf("odd UTF-16 byte count at line %d", lineNumber+1)
			}
			units := make([]uint16, len(data)/2)
			for index := range units {
				units[index] = uint16(data[index*2])<<8 | uint16(data[index*2+1])
			}
			text = string(utf16.Decode(units))
		case "B":
			text = string(data)
		default:
			t.Fatalf("unknown oracle input kind %q at line %d", parts[0], lineNumber+1)
		}

		output.WriteString(strconv.Itoa(int(lookupKeyword(text))))
		output.WriteByte('\t')
		output.WriteString(strconv.Itoa(int(GetIdentifierToken(text))))
		if parts[0] == "B" && len(data) >= 2 {
			output.WriteByte('\t')
			output.WriteString(strconv.Itoa(int(keywordHash(text, keywordHashMultiplier))))
		}
		output.WriteByte('\n')
	}

	if err := os.WriteFile(outputPath, []byte(output.String()), 0o600); err != nil {
		t.Fatalf("write oracle output: %v", err)
	}
}
