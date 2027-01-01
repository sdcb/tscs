// Derived from microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7), internal/tspath and
// internal/stringutil.
// Apache-2.0 modifications for TypeScriptCS: streaming differential oracle
// against Go 1.27.4 and the read-only upstream packages.

package main

import (
	"bufio"
	"encoding/json"
	"os"
	"runtime"
	"unicode"

	"github.com/microsoft/TypeScript/tsc/internal/tspath"
)

var panicValue = map[string]bool{"$panic": true}

type sectionWriter struct {
	enc   *json.Encoder
	count int
}

func (s *sectionWriter) Emit(op string, args []any, call func() any) {
	result := any(nil)
	func() {
		defer func() {
			if recover() != nil {
				result = panicValue
			}
		}()
		result = call()
	}()
	if args == nil {
		args = []any{}
	}
	record := map[string]any{
		"op":     op,
		"args":   args,
		"result": result,
	}
	if err := s.enc.Encode(record); err != nil {
		panic(err)
	}
	s.count++
}

func emitSection(enc *json.Encoder, name string, body func(*sectionWriter)) error {
	if err := enc.Encode(map[string]any{"section": name}); err != nil {
		return err
	}
	writer := &sectionWriter{enc: enc}
	body(writer)
	return enc.Encode(map[string]any{"sectionEnd": name, "count": writer.count})
}

func anyStrings(values ...string) []any {
	result := make([]any, len(values))
	for i, value := range values {
		result[i] = value
	}
	return result
}

func caseSensitivity(name string) tspath.CaseSensitivity {
	if name == "sensitive" {
		return tspath.CaseSensitive
	}
	return tspath.CaseInsensitive
}

func rewriteArgs(rewrites []tspath.ExtensionRewrite) []any {
	result := make([]any, len(rewrites))
	for i, rewrite := range rewrites {
		result[i] = map[string]any{
			"source":  rewrite.Source,
			"target":  rewrite.Target,
			"runtime": rewrite.Runtime,
		}
	}
	return result
}

func pairString(value string, ok bool) []any {
	return []any{value, ok}
}

func pairInt(value int, ok bool) []any {
	return []any{value, ok}
}

func nonNilStrings(values []string) []string {
	if values == nil {
		return []string{}
	}
	return values
}

func main() {
	buffered := bufio.NewWriterSize(os.Stdout, 1<<20)
	enc := json.NewEncoder(buffered)
	enc.SetEscapeHTML(false)

	header := map[string]any{
		"header": map[string]any{
			"magic":          "PTS1",
			"goVersion":      runtime.Version(),
			"unicodeVersion": unicode.Version,
		},
	}
	if err := enc.Encode(header); err != nil {
		panic(err)
	}

	sections := []struct {
		name string
		body func(*sectionWriter)
	}{
		{"static-boundaries", emitStaticCases},
		{"deterministic-random", emitRandomCases},
		{"leading-dot-matrix", emitLeadingDotCases},
	}
	for _, item := range sections {
		if err := emitSection(enc, item.name, item.body); err != nil {
			panic(err)
		}
	}
	if err := buffered.Flush(); err != nil {
		panic(err)
	}
}
