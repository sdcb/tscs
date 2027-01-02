// Apache-2.0 modifications of microsoft/TypeScript v7.1.2
// (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Unit tests for deterministic projection helpers only; the locked projects are
// never opened or executed by these tests.

package main

import (
	"crypto/sha256"
	"encoding/hex"
	"reflect"
	"testing"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/diagnostics"
)

func TestNormalizePath(t *testing.T) {
	root := "X:\\locked\\vue"
	tests := []struct {
		name  string
		input string
		want  string
	}{
		{name: "root replacement", input: "X:\\locked\\vue\\src\\index.ts", want: "<ROOT>/src/index.ts"},
		{name: "case insensitive replacement", input: "x:/LOCKED/VUE/src/index.ts", want: "<ROOT>/src/index.ts"},
		{name: "root boundary", input: "X:/locked/vue2/src/index.ts", want: "<EXTERNAL>/locked/vue2/src/index.ts"},
		{name: "root itself", input: "X:/locked/vue", want: "<ROOT>"},
		{name: "bundled identity", input: "bundled:///libs/lib.es2016.d.ts", want: "bundled:///libs/lib.es2016.d.ts"},
		{name: "other absolute path", input: "D:\\cache\\generated.d.ts", want: "<EXTERNAL>/cache/generated.d.ts"},
		{name: "empty path", input: "", want: ""},
	}
	for _, test := range tests {
		t.Run(test.name, func(t *testing.T) {
			if got := normalizePath(test.input, root); got != test.want {
				t.Fatalf("normalizePath() = %q, want %q", got, test.want)
			}
		})
	}
}

func TestFinalizeAndCountDiagnostics(t *testing.T) {
	records := []diagnosticRecord{
		{File: "<ROOT>/b.ts", Pos: 2, End: 4, Code: 2322, Category: 1},
		{File: "<ROOT>/a.ts", Pos: 10, End: 12, Code: 2322, Category: 1},
		{File: "<ROOT>/a.ts", Pos: 3, End: 4, Code: 2304, Category: 1, Source: "map"},
		{File: "<ROOT>/a.ts", Pos: 3, End: 4, Code: 2304, Category: 1, Source: "map"},
	}
	finalizeDiagnosticRecords(records)
	want := []diagnosticRecord{
		{File: "<ROOT>/a.ts", Pos: 3, End: 4, Code: 2304, Category: 1, Source: "map"},
		{File: "<ROOT>/a.ts", Pos: 3, End: 4, Code: 2304, Category: 1, Source: "map"},
		{File: "<ROOT>/a.ts", Pos: 10, End: 12, Code: 2322, Category: 1},
		{File: "<ROOT>/b.ts", Pos: 2, End: 4, Code: 2322, Category: 1},
	}
	if !reflect.DeepEqual(records, want) {
		t.Fatalf("sorted records = %#v, want %#v", records, want)
	}
	wantCodes := []codeCount{{Code: 2304, Count: 2}, {Code: 2322, Count: 2}}
	if got := countDiagnosticCodes(records); !reflect.DeepEqual(got, wantCodes) {
		t.Fatalf("countDiagnosticCodes() = %#v, want %#v", got, wantCodes)
	}
	wantCategories := []categoryCount{{Category: 1, Count: 4}}
	if got := countDiagnosticCategories(records); !reflect.DeepEqual(got, wantCategories) {
		t.Fatalf("countDiagnosticCategories() = %#v, want %#v", got, wantCategories)
	}
}

func TestDiagnosticDigestContract(t *testing.T) {
	records := []diagnosticRecord{
		{File: "<ROOT>/a.ts", Pos: 3, End: 4, Code: 2304, Category: 1, Source: ""},
		{File: "<ROOT>/a.ts", Pos: 3, End: 4, Code: 2304, Category: 1, Source: ""},
	}
	canonical := "11:<ROOT>/a.ts|3|4|2304|1|0:\n11:<ROOT>/a.ts|3|4|2304|1|0:\n"
	sum := sha256.Sum256([]byte(canonical))
	want := hex.EncodeToString(sum[:])
	if got := diagnosticDigest(records); got != want {
		t.Fatalf("diagnosticDigest() = %s, want %s", got, want)
	}
	if got := diagnosticDigest(records[:1]); got == want {
		t.Fatal("digest did not preserve duplicate multiplicity")
	}
}

func TestDescribeDiagnosticDetails(t *testing.T) {
	root := `X:\locked\vue`
	chain := ast.NewDiagnosticFromText(
		nil,
		core.NewTextRange(4, 6),
		2322,
		diagnostics.CategoryError,
		"nested chain",
		nil,
		nil,
		false,
		true,
	)
	related := ast.NewDiagnosticFromText(
		nil,
		core.NewTextRange(1, 2),
		2322,
		diagnostics.CategoryError,
		"declared here",
		nil,
		nil,
		true,
		false,
	)
	diagnostic := ast.NewDiagnostic(
		nil,
		core.NewTextRange(3, 7),
		diagnostics.Type_0_is_not_assignable_to_type_1,
		"number",
		root+`\types.ts`,
	).SetMessageChain([]*ast.Diagnostic{chain}).SetRelatedInfo([]*ast.Diagnostic{related})

	record := describeDiagnostic(diagnostic, root)
	if record.File != "" || record.Pos != 3 || record.End != 7 || record.Len != 4 ||
		record.Code != 2322 || record.Category != int32(diagnostics.CategoryError) ||
		record.Source != "" {
		t.Fatalf("identity projection = %+v", record)
	}
	if record.Message != "Type 'number' is not assignable to type '<ROOT>/types.ts'." ||
		record.MessageText != "" ||
		record.MessageKey != "Type_0_is_not_assignable_to_type_1_2322" {
		t.Fatalf("message projection = %+v", record)
	}
	wantArgs := []string{"number", "<ROOT>/types.ts"}
	if !reflect.DeepEqual(record.MessageArgs, wantArgs) {
		t.Fatalf("messageArgs = %q, want %q", record.MessageArgs, wantArgs)
	}
	if len(record.MessageChain) != 1 || record.MessageChain[0].Message != "nested chain" ||
		!record.MessageChain[0].ReportsDeprecated || record.MessageChain[0].MessageArgs == nil ||
		record.MessageChain[0].MessageChain == nil {
		t.Fatalf("messageChain = %+v", record.MessageChain)
	}
	if len(record.RelatedInformation) != 1 || record.RelatedInformation[0].Message != "declared here" ||
		!record.RelatedInformation[0].ReportsUnnecessary || record.RelatedInformation[0].MessageArgs == nil ||
		record.RelatedInformation[0].RelatedInformation == nil {
		t.Fatalf("relatedInformation = %+v", record.RelatedInformation)
	}
	if record.RepopulateInfo != nil || record.ReportsUnnecessary || record.ReportsDeprecated || record.SkippedOnNoEmit {
		t.Fatalf("unexpected optional diagnostic state: %+v", record)
	}
}
