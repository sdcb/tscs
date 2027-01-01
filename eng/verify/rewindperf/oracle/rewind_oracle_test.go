// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream path: .reference/TypeScript/tsc/internal/scanner/scanner.go.
// Apache-2.0 modifications: read-only overlay oracle for exact Scanner.Mark/Rewind state
// preservation and nested snapshot restoration.

package scanner

import (
	"encoding/base64"
	"fmt"
	"os"
	"strings"
	"testing"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/core"
)

type rewindPerfScenario struct {
	text       string
	variant    core.LanguageVariant
	skipTrivia bool
}

var rewindPerfScenarios = []rewindPerfScenario{
	{
		text:       "// @ts-ignore\r\n/** @deprecated @see x */\nconst α = \"😀\" + 0x1f;\nlet β = 1;\n",
		variant:    core.LanguageVariantStandard,
		skipTrivia: true,
	},
	{
		text:       "const el = <div data-x=\"😀\">{alpha}</div>;\n",
		variant:    core.LanguageVariantJSX,
		skipTrivia: true,
	},
	{
		text:       "  // @ts-expect-error\n\tconst x = 1;\r\n",
		variant:    core.LanguageVariantStandard,
		skipTrivia: false,
	},
	{
		text:       "/* @ts-expect-error */ const a = 1; // @ts-ignore\n/** @see */ let b = 2;",
		variant:    core.LanguageVariantStandard,
		skipTrivia: true,
	},
}

func TestRewindPerfOracle(t *testing.T) {
	var trace strings.Builder
	for _, scenario := range rewindPerfScenarios {
		appendRewindPerfScenario(&trace, scenario)
	}

	outputPath := os.Getenv("TSCS_REWINDPERF_ORACLE_OUT")
	if outputPath == "" {
		t.Fatal("TSCS_REWINDPERF_ORACLE_OUT is not set")
	}
	if err := os.WriteFile(outputPath, []byte(trace.String()), 0o644); err != nil {
		t.Fatalf("write rewind oracle trace: %v", err)
	}
}

func appendRewindPerfScenario(trace *strings.Builder, scenario rewindPerfScenario) {
	s := NewScanner()
	s.SetText(scenario.text)
	s.SetLanguageVariant(scenario.variant)
	s.SetSkipTrivia(scenario.skipTrivia)

	appendRewindPerfRecord(trace, "initial", s.Mark())
	outer := s.Mark()
	s.Scan()
	appendRewindPerfRecord(trace, "scan-1", s.Mark())
	inner := s.Mark()
	s.Scan()
	appendRewindPerfRecord(trace, "scan-2", s.Mark())
	s.SetSkipJSDocLeadingAsterisks(true)
	appendRewindPerfRecord(trace, "skip-true", s.Mark())
	deepest := s.Mark()
	s.Scan()
	appendRewindPerfRecord(trace, "scan-3", s.Mark())
	s.Rewind(inner)
	appendRewindPerfRecord(trace, "rewind-inner", s.Mark())
	s.Scan()
	appendRewindPerfRecord(trace, "rescan-after-inner", s.Mark())
	s.Rewind(outer)
	appendRewindPerfRecord(trace, "rewind-outer", s.Mark())
	s.Rewind(inner)
	appendRewindPerfRecord(trace, "rewind-inner-after-outer", s.Mark())
	s.Rewind(outer)
	appendRewindPerfRecord(trace, "rewind-outer-again", s.Mark())
	s.Scan()
	second := s.Mark()
	s.Scan()
	s.SetSkipJSDocLeadingAsterisks(false)
	appendRewindPerfRecord(trace, "skip-false", s.Mark())
	s.Rewind(second)
	appendRewindPerfRecord(trace, "rewind-second", s.Mark())
	s.Rewind(deepest)
	appendRewindPerfRecord(trace, "rewind-deepest", s.Mark())
	s.Rewind(outer)
	appendRewindPerfRecord(trace, "rewind-outer-final", s.Mark())

	for index := 0; index < 64; index++ {
		token := s.Scan()
		appendRewindPerfRecord(trace, fmt.Sprintf("stream-%d", index), s.Mark())
		if token == ast.KindEndOfFile {
			break
		}
	}
}

func appendRewindPerfRecord(trace *strings.Builder, label string, state ScannerState) {
	directiveCount := len(state.commentDirectives)
	if state.commentDirectives == nil {
		directiveCount = -1
	}
	fmt.Fprintf(
		trace,
		"%s|%d|%d|%d|%d|%d|%d|%s|%d",
		label,
		state.pos,
		state.fullStartPos,
		state.tokenStart,
		int32(state.token),
		int32(state.tokenFlags),
		state.skipJSDocLeadingAsterisks,
		base64.StdEncoding.EncodeToString([]byte(state.tokenValue)),
		directiveCount,
	)
	for _, directive := range state.commentDirectives {
		fmt.Fprintf(
			trace,
			"|%d,%d,%d",
			directive.Loc.Pos(),
			directive.Loc.End(),
			int32(directive.Kind),
		)
	}
	trace.WriteByte('\n')
}
