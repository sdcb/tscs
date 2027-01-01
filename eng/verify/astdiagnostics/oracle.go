// Apache-2.0 modifications
// Ported from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// internal/ast/diagnostic.go and internal/ast/diagnostic_test.go.
// Offline Go oracle that imports and executes the pinned upstream ast package.

package main

import (
	"encoding/base64"
	"encoding/json"
	"fmt"
	"os"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/diagnostics"
	"github.com/microsoft/TypeScript/tsc/internal/locale"
)

func b64(value string) string {
	return base64.StdEncoding.EncodeToString([]byte(value))
}

func snapshotStrings(values []string) any {
	if values == nil {
		return nil
	}
	result := make([]any, len(values))
	for i, value := range values {
		result[i] = b64(value)
	}
	return result
}

func snapshotDiagnostics(values []*ast.Diagnostic) any {
	if values == nil {
		return nil
	}
	result := make([]any, len(values))
	for i, value := range values {
		result[i] = snapshotDiagnostic(value)
	}
	return result
}

func diagnosticSlice(values []*ast.Diagnostic) []any {
	result := make([]any, len(values))
	for i, value := range values {
		result[i] = snapshotDiagnostic(value)
	}
	return result
}

func snapshotRepopulateInfo(info *ast.RepopulateDiagnosticInfo) any {
	if info == nil {
		return nil
	}
	return []any{
		int(info.Kind),
		b64(info.ModuleReference),
		int(info.Mode),
		b64(info.PackageName),
	}
}

func snapshotDiagnostic(diagnostic *ast.Diagnostic) []any {
	return []any{
		diagnostic.Pos(),
		diagnostic.End(),
		diagnostic.Len(),
		diagnostic.Code(),
		int(diagnostic.Category()),
		b64(diagnostic.Source()),
		b64(diagnostic.MessageText()),
		b64(string(diagnostic.MessageKey())),
		snapshotStrings(diagnostic.MessageArgs()),
		snapshotDiagnostics(diagnostic.MessageChain()),
		snapshotDiagnostics(diagnostic.RelatedInformation()),
		diagnostic.ReportsUnnecessary(),
		diagnostic.ReportsDeprecated(),
		diagnostic.SkippedOnNoEmit(),
		snapshotRepopulateInfo(diagnostic.RepopulateInfo()),
		b64(diagnostic.Localize(locale.Default)),
		b64(diagnostic.String()),
	}
}

func entry(loc core.TextRange, message *diagnostics.Message, args ...any) *ast.Diagnostic {
	return ast.NewDiagnostic(nil, loc, message, args...)
}

func buildCorpus() []*ast.Diagnostic {
	relatedA := ast.NewCompilerDiagnostic(diagnostics.Identifier_expected)
	relatedB := ast.NewCompilerDiagnostic(diagnostics.X_0_is_declared_here, "beta")
	chainInner := ast.NewCompilerDiagnostic(diagnostics.Cannot_find_name_0, "inner").
		AddRelatedInfo(relatedA)
	chainSameCodeOtherLoc := entry(core.NewTextRange(200, 201), diagnostics.Identifier_expected)
	chainArgA := ast.NewCompilerDiagnostic(diagnostics.X_0_expected, "a")
	chainArgB := ast.NewCompilerDiagnostic(diagnostics.X_0_expected, "b")
	chainNested := ast.NewCompilerDiagnostic(diagnostics.Cannot_find_name_0, "n").
		AddMessageChain(ast.NewCompilerDiagnostic(diagnostics.X_0_expected, "x"))
	baseChain := entry(core.NewTextRange(70, 80), diagnostics.Cannot_find_name_0, "base").
		SetRelatedInfo([]*ast.Diagnostic{relatedA})
	key1007 := diagnostics.The_parser_expected_to_find_a_1_to_match_the_0_token_here.Key()
	key1003 := diagnostics.Identifier_expected.Key()

	return []*ast.Diagnostic{
		entry(core.NewTextRange(5, 10), diagnostics.Cannot_find_name_0, "x", 42, true, false),
		ast.NewCompilerDiagnostic(diagnostics.Identifier_expected),
		entry(core.NewTextRange(20, 22), diagnostics.X_0_is_declared_but_its_value_is_never_read, "unused"),
		entry(core.NewTextRange(23, 27), diagnostics.X_0_is_deprecated, "old"),
		ast.NewDiagnosticFromText(nil, core.NewTextRange(30, 34), -1, diagnostics.CategoryError, "ad hoc α", nil, nil, false, false),
		ast.NewDiagnosticFromText(nil, core.NewTextRange(35, 39), 77, diagnostics.CategoryWarning, "custom text", []*ast.Diagnostic{}, []*ast.Diagnostic{}, true, true),
		ast.NewDiagnosticFromSerialized(nil, core.NewTextRange(40, 50), 1007, diagnostics.CategoryError, key1007, []string{"{", "}"}, []*ast.Diagnostic{chainInner}, []*ast.Diagnostic{relatedA, relatedB}, true, true, true),
		ast.NewDiagnosticFromSerialized(nil, core.NewTextRange(40, 50), 1007, diagnostics.CategoryError, key1007, []string{"{", "}"}, nil, nil, false, false, false),
		ast.NewDiagnosticFromSerialized(nil, core.NewTextRange(40, 50), 1007, diagnostics.CategoryError, key1007, []string{"{", "}"}, []*ast.Diagnostic{}, []*ast.Diagnostic{}, false, false, false),
		ast.NewExternalDiagnostic(nil, core.NewTextRange(60, 61), "vue", diagnostics.CategoryWarning, 1001, "mapper warning α"),
		ast.NewExternalDiagnostic(nil, core.NewTextRange(60, 61), "vue", diagnostics.CategoryWarning, 1001, "mapper warning β"),
		ast.NewExternalDiagnostic(nil, core.NewTextRange(60, 61), "svelte", diagnostics.CategoryWarning, 1001, "mapper warning α"),
		ast.NewExternalDiagnostic(nil, core.NewTextRange(60, 61), "vue", diagnostics.CategoryError, 1001, "mapper warning α"),
		ast.NewDiagnosticChain(baseChain, diagnostics.X_0_expected, "end"),
		ast.NewDiagnosticChain(nil, diagnostics.The_parser_expected_to_find_a_1_to_match_the_0_token_here, "{", "}"),
		ast.NewDiagnosticFromText(nil, core.NewTextRange(90, 92), -1, diagnostics.CategoryError, "A\uE000", nil, nil, false, false),
		ast.NewDiagnosticFromText(nil, core.NewTextRange(90, 92), -1, diagnostics.CategoryError, "A\U00010000", nil, nil, false, false),
		ast.NewDiagnosticFromSerialized(nil, core.NewTextRange(90, 95), 1003, diagnostics.CategoryError, key1003, []string{"a"}, nil, nil, false, false, false),
		ast.NewDiagnosticFromSerialized(nil, core.NewTextRange(90, 95), 1003, diagnostics.CategoryError, key1003, []string{"b"}, nil, nil, false, false, false),
		ast.NewDiagnosticFromSerialized(nil, core.NewTextRange(90, 95), 1003, diagnostics.CategoryError, key1003, []string{"a"}, nil, nil, false, false, false),
		ast.NewDiagnosticFromSerialized(nil, core.NewTextRange(90, 95), 1003, diagnostics.CategoryError, key1003, []string{"a"}, []*ast.Diagnostic{relatedA}, nil, false, false, false),
		ast.NewDiagnosticFromSerialized(nil, core.NewTextRange(90, 95), 1003, diagnostics.CategoryError, key1003, []string{"a"}, []*ast.Diagnostic{chainSameCodeOtherLoc}, nil, false, false, false),
		ast.NewDiagnosticFromSerialized(nil, core.NewTextRange(90, 95), 1003, diagnostics.CategoryError, key1003, []string{"a"}, []*ast.Diagnostic{chainArgA}, nil, false, false, false),
		ast.NewDiagnosticFromSerialized(nil, core.NewTextRange(90, 95), 1003, diagnostics.CategoryError, key1003, []string{"a"}, []*ast.Diagnostic{chainArgB}, nil, false, false, false),
		ast.NewDiagnosticFromSerialized(nil, core.NewTextRange(90, 95), 1003, diagnostics.CategoryError, key1003, []string{"a"}, nil, []*ast.Diagnostic{relatedA}, false, false, false),
		ast.NewDiagnosticFromSerialized(nil, core.NewTextRange(90, 95), 1003, diagnostics.CategoryError, key1003, []string{"a"}, nil, []*ast.Diagnostic{relatedB}, false, false, false),
		ast.NewDiagnosticFromSerialized(nil, core.NewTextRange(90, 95), 1003, diagnostics.CategoryError, key1003, []string{"a"}, []*ast.Diagnostic{chainNested}, nil, false, false, false),
		entry(core.NewTextRange(-2147483648, 2147483647), diagnostics.Identifier_expected),
		entry(core.NewTextRange(0, 0), diagnostics.Identifier_expected),
		ast.NewDiagnosticFromText(nil, core.NewTextRange(30, 34), -1, diagnostics.CategoryError, "ad hoc α", nil, nil, false, false),
	}
}

func sign(value int) int {
	if value < 0 {
		return -1
	}
	if value > 0 {
		return 1
	}
	return 0
}

func sameJSON(left any, right any) bool {
	leftJSON, leftErr := json.Marshal(left)
	rightJSON, rightErr := json.Marshal(right)
	if leftErr != nil || rightErr != nil {
		panic("failed to marshal snapshot")
	}
	return string(leftJSON) == string(rightJSON)
}

func addCheck(checks []any, name string, condition bool) []any {
	return append(checks, []any{name, condition})
}

func buildCollections(checks []any, relatedA *ast.Diagnostic, relatedB *ast.Diagnostic) ([]any, []any) {
	var emptyCollection ast.DiagnosticsCollection
	emptyGlobal := emptyCollection.GetGlobalDiagnostics()
	emptyAll := emptyCollection.GetDiagnostics()
	checks = addCheck(checks, "empty-global-nil", emptyGlobal == nil)
	checks = addCheck(checks, "empty-all-non-nil", emptyAll != nil && len(emptyAll) == 0)

	first := ast.NewCompilerDiagnostic(diagnostics.Cannot_find_name_0, "x").
		AddRelatedInfo(ast.NewCompilerDiagnostic(diagnostics.X_0_is_declared_here, "first"))
	second := ast.NewCompilerDiagnostic(diagnostics.Cannot_find_name_0, "x").
		AddRelatedInfo(ast.NewCompilerDiagnostic(diagnostics.X_0_is_declared_here, "first"))
	different := ast.NewCompilerDiagnostic(diagnostics.Cannot_find_name_0, "x").
		AddRelatedInfo(ast.NewCompilerDiagnostic(diagnostics.X_0_is_declared_here, "second"))
	var collectionA ast.DiagnosticsCollection
	returnedFirst := collectionA.Add(first)
	returnedSecond := collectionA.Add(second)
	returnedDifferent := collectionA.Add(different)
	checks = addCheck(checks, "collection-dedup-returns-first", returnedFirst == first && returnedSecond == first)
	checks = addCheck(checks, "collection-distinct-returned", returnedDifferent == different)
	returnedSecond.AddRelatedInfo(ast.NewCompilerDiagnostic(diagnostics.X_0_is_declared_here, "third"))
	globalA := collectionA.GetGlobalDiagnostics()
	checks = addCheck(checks, "collection-a-count", len(globalA) == 2)
	checks = addCheck(checks, "collection-a-canonical-mutated", len(first.RelatedInformation()) == 2)
	lookupCopy := ast.NewCompilerDiagnostic(diagnostics.Cannot_find_name_0, "x").
		AddRelatedInfo(ast.NewCompilerDiagnostic(diagnostics.X_0_is_declared_here, "first")).
		AddRelatedInfo(ast.NewCompilerDiagnostic(diagnostics.X_0_is_declared_here, "third"))
	found := collectionA.Lookup(lookupCopy)
	missing := collectionA.Lookup(ast.NewCompilerDiagnostic(diagnostics.Cannot_find_name_0, "x"))
	checks = addCheck(checks, "collection-lookup-canonical", found == first)
	checks = addCheck(checks, "collection-lookup-missing", missing == nil)
	testA := []any{
		diagnosticSlice(globalA),
		diagnosticSlice(collectionA.GetDiagnostics()),
	}

	adHocFirst := ast.NewCompilerDiagnostic(diagnostics.NewAdHocMessage("first"))
	adHocSecond := ast.NewCompilerDiagnostic(diagnostics.NewAdHocMessage("second"))
	adHocFirstCopy := ast.NewCompilerDiagnostic(diagnostics.NewAdHocMessage("first"))
	var collectionB ast.DiagnosticsCollection
	collectionB.Add(adHocFirst)
	collectionB.Add(adHocSecond)
	adHocCanonical := collectionB.Add(adHocFirstCopy)
	globalB := collectionB.GetGlobalDiagnostics()
	checks = addCheck(checks, "collection-adhoc-canonical", adHocCanonical == adHocFirst && len(globalB) == 2)
	testB := []any{diagnosticSlice(globalB)}

	d2 := ast.NewDiagnosticFromSerialized(nil, core.NewTextRange(100, 105), 1003, diagnostics.CategoryError, diagnostics.Identifier_expected.Key(), []string{"b"}, nil, nil, false, false, false)
	d1 := ast.NewDiagnosticFromSerialized(nil, core.NewTextRange(100, 105), 1003, diagnostics.CategoryError, diagnostics.Identifier_expected.Key(), []string{"a"}, nil, nil, false, false, false)
	d3 := ast.NewCompilerDiagnostic(diagnostics.Identifier_expected)
	d4 := ast.NewDiagnosticFromSerialized(nil, core.UndefinedTextRange(), 1003, diagnostics.CategoryError, diagnostics.Identifier_expected.Key(), nil, nil, nil, false, false, false)
	var collectionC ast.DiagnosticsCollection
	collectionC.Add(d2)
	collectionC.Add(d1)
	returnedD3 := collectionC.Add(d3)
	returnedD4 := collectionC.Add(d4)
	globalC := collectionC.GetGlobalDiagnostics()
	checks = addCheck(checks, "collection-collision-canonical", returnedD3 == d3 && returnedD4 == d3 && len(globalC) == 3)
	testC := []any{diagnosticSlice(globalC)}

	stable1 := ast.NewDiagnosticFromSerialized(nil, core.NewTextRange(200, 201), 1003, diagnostics.CategoryError, diagnostics.Identifier_expected.Key(), nil, nil, []*ast.Diagnostic{relatedA}, true, false, false)
	stable2 := ast.NewDiagnosticFromSerialized(nil, core.NewTextRange(200, 201), 1003, diagnostics.CategoryError, diagnostics.Identifier_expected.Key(), nil, nil, []*ast.Diagnostic{relatedB}, false, true, false)
	var collectionD ast.DiagnosticsCollection
	collectionD.Add(stable1)
	collectionD.Add(stable2)
	stable1.SetRelatedInfo(nil)
	stable2.SetRelatedInfo(nil)
	globalD := collectionD.GetGlobalDiagnostics()
	checks = addCheck(checks, "collection-stable-equal-pair", ast.EqualDiagnostics(stable1, stable2) && ast.CompareDiagnostics(stable1, stable2) == 0)
	checks = addCheck(checks, "collection-stable-insertion-order", len(globalD) == 2 && globalD[0] == stable1 && globalD[1] == stable2)
	testD := []any{diagnosticSlice(globalD)}

	collections := []any{
		[]any{emptyGlobal == nil, emptyAll != nil, len(emptyAll)},
		testA,
		testB,
		testC,
		testD,
	}
	return checks, collections
}

func buildResult() []any {
	corpus := buildCorpus()
	states := diagnosticSlice(corpus)
	pairs := make([]any, 0, len(corpus)*len(corpus))
	for i, left := range corpus {
		for j, right := range corpus {
			pairs = append(pairs, []any{
				i,
				j,
				ast.EqualDiagnostics(left, right),
				ast.EqualDiagnosticsNoRelatedInfo(left, right),
				sign(ast.CompareDiagnostics(left, right)),
			})
		}
	}

	checks := make([]any, 0)
	relatedA := ast.NewCompilerDiagnostic(diagnostics.Identifier_expected)
	relatedB := ast.NewCompilerDiagnostic(diagnostics.X_0_is_declared_here, "beta")
	extra := ast.NewCompilerDiagnostic(diagnostics.X_0_expected, "extra")

	mut := ast.NewDiagnostic(nil, core.NewTextRange(1, 3), diagnostics.Cannot_find_name_0, "a").
		SetExternalData("ext", "text")
	mut.SetLocation(core.NewTextRange(4, 8))
	mut.SetCategory(diagnostics.CategorySuggestion)
	mut.SetSkippedOnNoEmit()
	repopulate := &ast.RepopulateDiagnosticInfo{
		Kind:            ast.RepopulateModeMismatch,
		ModuleReference: "mod",
		Mode:            core.ResolutionModeESM,
		PackageName:     "pkg",
	}
	mut.SetRepopulateInfo(repopulate)
	checks = addCheck(checks, "mutation-setters",
		mut.Pos() == 4 &&
			mut.End() == 8 &&
			mut.Len() == 4 &&
			mut.Loc() == core.NewTextRange(4, 8) &&
			mut.Category() == diagnostics.CategorySuggestion &&
			mut.SkippedOnNoEmit() &&
			mut.Source() == "ext" &&
			mut.MessageText() == "text" &&
			mut.RepopulateInfo() == repopulate)

	mut.AddMessageChain(nil)
	mut.AddRelatedInfo(nil)
	checks = addCheck(checks, "null-add-preserves-nil", mut.MessageChain() == nil && mut.RelatedInformation() == nil)

	mut.AddMessageChain(relatedA)
	mut.AddRelatedInfo(relatedB)
	checks = addCheck(checks, "add-allocates-one",
		len(mut.MessageChain()) == 1 && mut.MessageChain()[0] == relatedA &&
			len(mut.RelatedInformation()) == 1 && mut.RelatedInformation()[0] == relatedB)

	clone := mut.Clone()
	checks = addCheck(checks, "clone-reference-distinct", clone != mut)
	checks = addCheck(checks, "clone-state-equal", sameJSON(snapshotDiagnostic(mut), snapshotDiagnostic(clone)))
	checks = addCheck(checks, "clone-message-args-shared", &mut.MessageArgs()[0] == &clone.MessageArgs()[0])
	checks = addCheck(checks, "clone-chain-shared", &mut.MessageChain()[0] == &clone.MessageChain()[0])
	checks = addCheck(checks, "clone-related-shared", &mut.RelatedInformation()[0] == &clone.RelatedInformation()[0])
	checks = addCheck(checks, "clone-repopulate-shared", mut.RepopulateInfo() == clone.RepopulateInfo())

	clone.AddMessageChain(extra)
	checks = addCheck(checks, "clone-append-independent-chain",
		len(mut.MessageChain()) == 1 && len(clone.MessageChain()) == 2 && clone.MessageChain()[1] == extra)
	clone.SetRelatedInfo([]*ast.Diagnostic{})
	checks = addCheck(checks, "clone-replace-independent-related",
		len(mut.RelatedInformation()) == 1 && clone.RelatedInformation() != nil && len(clone.RelatedInformation()) == 0)
	clone.RepopulateInfo().ModuleReference = "changed"
	checks = addCheck(checks, "clone-repopulate-pointer-mutation", mut.RepopulateInfo().ModuleReference == "changed")
	clone.SetCategory(diagnostics.CategoryMessage)
	clone.SetLocation(core.NewTextRange(9, 10))
	checks = addCheck(checks, "clone-scalar-mutation-independent",
		mut.Category() == diagnostics.CategorySuggestion && mut.Loc() == core.NewTextRange(4, 8))
	mut.MessageArgs()[0] = "changed-arg"
	checks = addCheck(checks, "clone-message-arg-mutation-shared", clone.MessageArgs()[0] == "changed-arg")

	nilChain := ast.NewCompilerDiagnostic(diagnostics.X_0_expected, "nil")
	emptyChain := ast.NewCompilerDiagnostic(diagnostics.X_0_expected, "nil").
		SetMessageChain([]*ast.Diagnostic{}).
		SetRelatedInfo([]*ast.Diagnostic{})
	checks = addCheck(checks, "nil-versus-empty-states",
		nilChain.MessageChain() == nil && nilChain.RelatedInformation() == nil &&
			emptyChain.MessageChain() != nil && len(emptyChain.MessageChain()) == 0 &&
			emptyChain.RelatedInformation() != nil && len(emptyChain.RelatedInformation()) == 0)
	checks = addCheck(checks, "nil-empty-sequences-equal", ast.EqualDiagnostics(nilChain, emptyChain))
	checks = addCheck(checks, "nil-empty-compare-zero", ast.CompareDiagnostics(nilChain, emptyChain) == 0)

	checks, collections := buildCollections(checks, relatedA, relatedB)
	values := []any{
		[]any{"repopulate", int(ast.RepopulateModeMismatch), int(ast.RepopulateModuleNotFound)},
		[]any{"resolution-mode", int(core.ResolutionModeNone), int(core.ResolutionModeCommonJS), int(core.ResolutionModeESM)},
		[]any{"category", int(diagnostics.CategoryWarning), int(diagnostics.CategoryError), int(diagnostics.CategorySuggestion), int(diagnostics.CategoryMessage)},
	}

	return []any{
		values,
		checks,
		states,
		pairs,
		[]any{
			snapshotDiagnostic(mut),
			snapshotDiagnostic(clone),
			snapshotDiagnostic(nilChain),
			snapshotDiagnostic(emptyChain),
		},
		collections,
	}
}

func main() {
	result := buildResult()
	encoder := json.NewEncoder(os.Stdout)
	encoder.SetEscapeHTML(false)
	if err := encoder.Encode(result); err != nil {
		fmt.Fprintln(os.Stderr, err)
		os.Exit(1)
	}
}
