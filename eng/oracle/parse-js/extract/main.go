// Apache-2.0 modifications: deterministic extractor for real JavaScript, JSX,
// and JSDoc samples embedded in the locked microsoft/TypeScript v7.1.2 Go tree.
// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7:
// .reference/TypeScript/tsc/internal/fourslash/test_parser.go,
// .reference/TypeScript/tsc/internal/testrunner/test_case_parser.go,
// .reference/TypeScript/tsc/internal/parser/parser_test.go,
// .reference/TypeScript/tsc/internal/parser/testdata/fuzz/FuzzParser, and
// .reference/TypeScript/tsc/internal/api/encoder/decoder_test.go.
// The upstream tree is only read; generated samples stay in the supplied scratch directory.

package main

import (
	"crypto/sha256"
	"encoding/hex"
	"encoding/json"
	"flag"
	"fmt"
	"go/ast"
	"go/parser"
	"go/token"
	"os"
	stdpath "path"
	"path/filepath"
	"regexp"
	"sort"
	"strconv"
	"strings"
	"unicode/utf8"
)

type sample struct {
	Category     string
	ScriptKind   string
	Source       string
	OriginalName string
	Content      string
}

type manifestRecord struct {
	File         string
	Category     string
	ScriptKind   string
	Source       string
	OriginalName string
	Bytes        int
	Sha256       string
}

var supportedExtensions = map[string]bool{
	".js":  true,
	".jsx": true,
	".mjs": true,
	".cjs": true,
}

var (
	optionPattern     = regexp.MustCompile(`^//\s*@(\w+)\s*:\s*([^\r\n]*)`)
	lineDelimiter     = regexp.MustCompile(`\r?\n`)
	filenamePattern   = regexp.MustCompile(`(?im)^//\s*@filename\s*:`)
	disallowedPattern = regexp.MustCompile(`[^A-Za-z0-9._-]+`)
)

func main() {
	upstream := flag.String("upstream", "", "path to the read-only upstream tsc/internal directory")
	out := flag.String("out", "", "directory for generated samples")
	manifest := flag.String("manifest", "", "path for the generated TSV manifest")
	clean := flag.Bool("clean", false, "remove stale generated sample files in the output directory")
	flag.Parse()
	if *upstream == "" || *out == "" {
		fmt.Fprintln(os.Stderr, "usage: parse-js-extract -upstream <tsc/internal> -out <dir> [-manifest <path>]")
		os.Exit(2)
	}
	if err := run(*upstream, *out, *manifest, *clean); err != nil {
		fmt.Fprintln(os.Stderr, "parse-js-extract:", err)
		os.Exit(1)
	}
}

func run(upstream, out, manifestPath string, clean bool) error {
	upstreamAbs, err := filepath.Abs(upstream)
	if err != nil {
		return err
	}
	if info, err := os.Stat(filepath.Join(upstreamAbs, "parser", "parser.go")); err != nil || info.IsDir() {
		return fmt.Errorf("upstream internal parser not found under %s", upstreamAbs)
	}
	outAbs, err := filepath.Abs(out)
	if err != nil {
		return err
	}
	if err := os.MkdirAll(outAbs, 0o755); err != nil {
		return err
	}
	if clean {
		if err := removeStaleSamples(outAbs); err != nil {
			return err
		}
	}

	var samples []sample
	steps := []struct {
		name string
		fn   func(string) ([]sample, error)
	}{
		{"fourslash", extractFourslash},
		{"parser", extractParserTests},
		{"fuzz", extractFuzzCorpus},
		{"api", extractAPIDecoderJSX},
	}
	for _, step := range steps {
		extracted, err := step.fn(upstreamAbs)
		if err != nil {
			return fmt.Errorf("extract %s: %w", step.name, err)
		}
		samples = append(samples, extracted...)
	}

	records := make([]manifestRecord, 0, len(samples))
	categoryCounts := make(map[string]int)
	kindCounts := make(map[string]int)
	for index, item := range samples {
		ext := strings.ToLower(filepath.Ext(item.OriginalName))
		if !supportedExtensions[ext] {
			ext = "." + strings.ToLower(item.ScriptKind)
		}
		if !supportedExtensions[ext] {
			return fmt.Errorf("unsupported sample extension %q for %s", ext, item.OriginalName)
		}
		name := sampleFileName(index+1, item, ext)
		data := []byte(item.Content)
		if err := os.WriteFile(filepath.Join(outAbs, name), data, 0o644); err != nil {
			return err
		}
		digest := sha256.Sum256(data)
		records = append(records, manifestRecord{
			File:         name,
			Category:     item.Category,
			ScriptKind:   item.ScriptKind,
			Source:       item.Source,
			OriginalName: item.OriginalName,
			Bytes:        len(data),
			Sha256:       hex.EncodeToString(digest[:]),
		})
		categoryCounts[item.Category]++
		kindCounts[item.ScriptKind]++
	}

	if manifestPath != "" {
		manifestAbs, err := filepath.Abs(manifestPath)
		if err != nil {
			return err
		}
		if err := os.MkdirAll(filepath.Dir(manifestAbs), 0o755); err != nil {
			return err
		}
		if err := writeManifest(manifestAbs, records); err != nil {
			return err
		}
	}

	categories := make([]string, 0, len(categoryCounts))
	for category := range categoryCounts {
		categories = append(categories, category)
	}
	sort.Strings(categories)
	kinds := make([]string, 0, len(kindCounts))
	for kind := range kindCounts {
		kinds = append(kinds, kind)
	}
	sort.Strings(kinds)
	var categorySummary, kindSummary []string
	for _, category := range categories {
		categorySummary = append(categorySummary, fmt.Sprintf("%s=%d", category, categoryCounts[category]))
	}
	for _, kind := range kinds {
		kindSummary = append(kindSummary, fmt.Sprintf("%s=%d", kind, kindCounts[kind]))
	}
	fmt.Printf("samples=%d ext[%s] category[%s]\n", len(samples), strings.Join(kindSummary, ","), strings.Join(categorySummary, ","))
	return nil
}

func removeStaleSamples(directory string) error {
	entries, err := os.ReadDir(directory)
	if err != nil {
		return err
	}
	for _, entry := range entries {
		if entry.IsDir() {
			continue
		}
		if supportedExtensions[strings.ToLower(filepath.Ext(entry.Name()))] {
			if err := os.Remove(filepath.Join(directory, entry.Name())); err != nil {
				return err
			}
		}
	}
	return nil
}

func sampleFileName(index int, item sample, ext string) string {
	name := strings.ReplaceAll(item.OriginalName, "\\", "/")
	base := stdpath.Base(name)
	base = strings.TrimSuffix(base, filepath.Ext(base))
	base = disallowedPattern.ReplaceAllString(base, "_")
	base = strings.Trim(base, "_.")
	if len(base) > 48 {
		base = base[:48]
	}
	if base == "" {
		base = "sample"
	}
	category := disallowedPattern.ReplaceAllString(item.Category, "_")
	return fmt.Sprintf("%04d-%s-%s%s", index, category, base, ext)
}

func writeManifest(path string, records []manifestRecord) error {
	var builder strings.Builder
	builder.WriteString("file\tcategory\tscriptKind\tsource\toriginalName\tbytes\tsha256\n")
	for _, record := range records {
		fmt.Fprintf(
			&builder,
			"%s\t%s\t%s\t%s\t%s\t%d\t%s\n",
			record.File,
			record.Category,
			record.ScriptKind,
			record.Source,
			record.OriginalName,
			record.Bytes,
			record.Sha256,
		)
	}
	return os.WriteFile(path, []byte(builder.String()), 0o644)
}

func parseGoFile(path string) (*ast.File, error) {
	fset := token.NewFileSet()
	file, err := parser.ParseFile(fset, path, nil, 0)
	if err != nil {
		return nil, fmt.Errorf("parse %s: %w", path, err)
	}
	return file, nil
}

func evalString(expr ast.Expr, env map[string]string, depth int) (string, bool) {
	if expr == nil || depth > 32 {
		return "", false
	}
	switch value := expr.(type) {
	case *ast.BasicLit:
		if value.Kind != token.STRING {
			return "", false
		}
		decoded, err := strconv.Unquote(value.Value)
		if err != nil {
			return "", false
		}
		return decoded, true
	case *ast.BinaryExpr:
		if value.Op != token.ADD {
			return "", false
		}
		left, ok := evalString(value.X, env, depth+1)
		if !ok {
			return "", false
		}
		right, ok := evalString(value.Y, env, depth+1)
		if !ok {
			return "", false
		}
		return left + right, true
	case *ast.ParenExpr:
		return evalString(value.X, env, depth+1)
	case *ast.Ident:
		resolved, ok := env[value.Name]
		return resolved, ok
	}
	return "", false
}

func recordStringAssignments(node ast.Node, env map[string]string, found func(string)) {
	ast.Inspect(node, func(current ast.Node) bool {
		switch statement := current.(type) {
		case *ast.GenDecl:
			if statement.Tok != token.CONST {
				return true
			}
			for _, spec := range statement.Specs {
				valueSpec, ok := spec.(*ast.ValueSpec)
				if !ok {
					continue
				}
				for index, name := range valueSpec.Names {
					if index >= len(valueSpec.Values) {
						continue
					}
					if value, ok := evalString(valueSpec.Values[index], env, 0); ok {
						env[name.Name] = value
						if filenamePattern.MatchString(value) {
							found(value)
						}
					}
				}
			}
		case *ast.AssignStmt:
			for index, rhs := range statement.Rhs {
				value, ok := evalString(rhs, env, 0)
				if !ok {
					continue
				}
				if index < len(statement.Lhs) {
					if identifier, ok := statement.Lhs[index].(*ast.Ident); ok {
						env[identifier.Name] = value
					}
				}
				if filenamePattern.MatchString(value) {
					found(value)
				}
			}
		}
		return true
	})
}

func extractFourslash(upstream string) ([]sample, error) {
	testsDir := filepath.Join(upstream, "fourslash", "tests")
	entries, err := os.ReadDir(testsDir)
	if err != nil {
		return nil, err
	}
	var names []string
	for _, entry := range entries {
		if !entry.IsDir() && strings.HasSuffix(entry.Name(), "_test.go") {
			names = append(names, entry.Name())
		}
	}
	sort.Strings(names)

	var samples []sample
	for _, name := range names {
		file, err := parseGoFile(filepath.Join(testsDir, name))
		if err != nil {
			return nil, err
		}
		var contents []string
		recordStringAssignments(file, map[string]string{}, func(value string) {
			contents = append(contents, value)
		})
		for _, content := range contents {
			for _, unit := range splitFourslashContent(content) {
				ext := strings.ToLower(filepath.Ext(unit.Name))
				if !supportedExtensions[ext] {
					continue
				}
				stripped, err := stripFourslashMarkers(unit.Content)
				if err != nil {
					return nil, fmt.Errorf("%s %s: %w", name, unit.Name, err)
				}
				samples = append(samples, sample{
					Category:     "fourslash",
					ScriptKind:   strings.TrimPrefix(ext, "."),
					Source:       "internal/fourslash/tests/" + name,
					OriginalName: unit.Name,
					Content:      stripped,
				})
			}
		}
	}
	return samples, nil
}

type fourslashUnit struct {
	Name    string
	Content string
}

// splitFourslashContent mirrors testrunner.ParseTestFilesAndSymlinksWithOptions
// for the AllowImplicitFirstFile mode used by fourslash tests, with the implicit
// default file kept as implicit.ts so only explicit JS/JSX units are exported.
func splitFourslashContent(content string) []fourslashUnit {
	lines := lineDelimiter.Split(content, -1)
	var units []fourslashUnit
	var builder strings.Builder
	currentName := "implicit.ts"
	hasContentLine := false
	hasExplicit := false
	flush := func(saveImplicit bool) {
		if currentName == "implicit.ts" && !hasExplicit && !saveImplicit {
			builder.Reset()
			hasContentLine = false
			return
		}
		if currentName != "" {
			units = append(units, fourslashUnit{Name: currentName, Content: builder.String()})
		}
		builder.Reset()
		hasContentLine = false
	}
	for _, line := range lines {
		if match := optionPattern.FindStringSubmatch(line); match != nil {
			optionName := strings.ToLower(match[1])
			if optionName == "filename" {
				flush(builder.Len() != 0)
				currentName = strings.TrimSpace(match[2])
				hasExplicit = true
				continue
			}
			continue
		}
		if hasContentLine {
			builder.WriteByte('\n')
		}
		builder.WriteString(line)
		hasContentLine = true
	}
	flush(true)
	return units
}

func chompLeadingSpace(content string) string {
	lines := strings.Split(content, "\n")
	for _, line := range lines {
		if len(line) > 0 && line[0] != ' ' {
			return content
		}
	}
	result := make([]string, len(lines))
	for index, line := range lines {
		if len(line) > 0 {
			result[index] = line[1:]
		}
	}
	return strings.Join(result, "\n")
}

// stripFourslashMarkers follows the marker grammar in upstream
// internal/fourslash/test_parser.go: range markers [|...|], object markers
// {|...|}, and named /*marker*/ comments are removed while ordinary block
// comments remain in the extracted source text.
func stripFourslashMarkers(content string) (string, error) {
	content = chompLeadingSpace(content)
	const (
		stateNone = iota
		stateInSlashStarMarker
		stateInObjectMarker
	)
	var output strings.Builder
	lastNormalCharPosition := 0
	flush := func(lastSafeCharIndex int) {
		if lastSafeCharIndex != -1 {
			output.WriteString(content[lastNormalCharPosition:lastSafeCharIndex])
		} else {
			output.WriteString(content[lastNormalCharPosition:])
		}
	}
	openRanges := 0
	difference := 0
	state := stateNone
	openMarkerSourcePosition := 0
	previousCharacter, index := utf8.DecodeRuneInString(content)
	var size int
	var currentCharacter rune
	for ; index < len(content); index += size {
		currentCharacter, size = utf8.DecodeRuneInString(content[index:])
		switch state {
		case stateNone:
			if previousCharacter == '[' && currentCharacter == '|' {
				openRanges++
				flush(index - 1)
				lastNormalCharPosition = index + 1
				difference += 2
			} else if previousCharacter == '|' && currentCharacter == ']' {
				if openRanges == 0 {
					return "", fmt.Errorf("found range end with no matching start")
				}
				openRanges--
				flush(index - 1)
				lastNormalCharPosition = index + 1
				difference += 2
			} else if previousCharacter == '/' && currentCharacter == '*' && (index+1 >= len(content) || content[index+1] != '/') {
				state = stateInSlashStarMarker
				openMarkerSourcePosition = index - 1
			} else if previousCharacter == '{' && currentCharacter == '|' {
				state = stateInObjectMarker
				openMarkerSourcePosition = index - 1
				flush(index - 1)
			}
		case stateInObjectMarker:
			if previousCharacter == '|' && currentCharacter == '}' {
				objectMarkerData := strings.TrimSpace(content[openMarkerSourcePosition+2 : index-1])
				var value any
				if err := json.Unmarshal([]byte("{ "+objectMarkerData+" }"), &value); err != nil {
					return "", fmt.Errorf("invalid object marker: %w", err)
				}
				if mapped, ok := value.(map[string]any); !ok || len(mapped) == 0 {
					return "", fmt.Errorf("invalid object marker")
				}
				lastNormalCharPosition = index + 1
				difference += index + 1 - openMarkerSourcePosition
				state = stateNone
			}
		case stateInSlashStarMarker:
			if previousCharacter == '*' && currentCharacter == '/' {
				flush(openMarkerSourcePosition)
				lastNormalCharPosition = index + 1
				difference += index + 1 - openMarkerSourcePosition
				state = stateNone
			} else if !(currentCharacter >= '0' && currentCharacter <= '9' ||
				currentCharacter >= 'A' && currentCharacter <= 'Z' ||
				currentCharacter >= 'a' && currentCharacter <= 'z' ||
				currentCharacter == '$' || currentCharacter == '_') {
				if currentCharacter == '*' && index < len(content)-1 && content[index+1] == '/' {
					// Closing delimiter of the marker.
				} else {
					flush(index)
					lastNormalCharPosition = index
					state = stateNone
				}
			}
		}
		if currentCharacter == '\n' && previousCharacter == '\r' {
			continue
		} else if currentCharacter == '\n' || currentCharacter == '\r' {
			continue
		}
		if index >= lastNormalCharPosition {
			previousCharacter = currentCharacter
		} else {
			previousCharacter = utf8.RuneError
		}
	}
	_ = difference
	flush(-1)
	if openRanges > 0 {
		return "", fmt.Errorf("unterminated range marker")
	}
	if state != stateNone {
		return "", fmt.Errorf("unterminated marker")
	}
	return output.String(), nil
}

func extractParserTests(upstream string) ([]sample, error) {
	file, err := parseGoFile(filepath.Join(upstream, "parser", "parser_test.go"))
	if err != nil {
		return nil, err
	}
	var samples []sample
	for _, declaration := range file.Decls {
		function, ok := declaration.(*ast.FuncDecl)
		if !ok || function.Body == nil {
			continue
		}
		name := function.Name.Name
		switch name {
		case "TestJSDocTypeSourceSurvivesReparse", "TestJSDocTypeSourcePropagatesToConstructedReparse", "TestJSDocImportTypeParentChain":
			var source string
			var found bool
			ast.Inspect(function.Body, func(node ast.Node) bool {
				if found {
					return false
				}
				assign, ok := node.(*ast.AssignStmt)
				if !ok {
					return true
				}
				for index, lhs := range assign.Lhs {
					identifier, ok := lhs.(*ast.Ident)
					if !ok || identifier.Name != "sourceText" || index >= len(assign.Rhs) {
						continue
					}
					if value, ok := evalString(assign.Rhs[index], map[string]string{}, 0); ok {
						source = value
						found = true
						return false
					}
				}
				return true
			})
			if !found {
				return nil, fmt.Errorf("sourceText not found in %s", name)
			}
			samples = append(samples, sample{
				Category:     "parser-jsdoc",
				ScriptKind:   "js",
				Source:       "internal/parser/parser_test.go#" + name,
				OriginalName: name + ".js",
				Content:      source,
			})
		case "TestJSDocAugmentsHeritage":
			ast.Inspect(function.Body, func(node ast.Node) bool {
				literal, ok := node.(*ast.CompositeLit)
				if !ok || len(literal.Elts) != 4 {
					return true
				}
				title, ok1 := evalString(literal.Elts[0], map[string]string{}, 0)
				expression, ok2 := evalString(literal.Elts[1], map[string]string{}, 0)
				tagName, ok3 := evalString(literal.Elts[2], map[string]string{}, 0)
				if !ok1 || !ok2 || !ok3 {
					return true
				}
				source := "/** @extends {" + tagName + "<string>} */\nclass B extends " + expression + " {}"
				samples = append(samples, sample{
					Category:     "parser-jsdoc-augments",
					ScriptKind:   "js",
					Source:       "internal/parser/parser_test.go#TestJSDocAugmentsHeritage",
					OriginalName: title + ".js",
					Content:      source,
				})
				return true
			})
		case "TestCommonJSModuleIndicator":
			ast.Inspect(function.Body, func(node ast.Node) bool {
				literal, ok := node.(*ast.CompositeLit)
				if !ok || len(literal.Elts) != 3 {
					return true
				}
				fileName, ok1 := evalString(literal.Elts[0], map[string]string{}, 0)
				source, ok2 := evalString(literal.Elts[1], map[string]string{}, 0)
				if !ok1 || !ok2 {
					return true
				}
				ext := strings.ToLower(filepath.Ext(fileName))
				if !supportedExtensions[ext] {
					return true
				}
				samples = append(samples, sample{
					Category:     "parser-commonjs",
					ScriptKind:   strings.TrimPrefix(ext, "."),
					Source:       "internal/parser/parser_test.go#TestCommonJSModuleIndicator",
					OriginalName: fileName,
					Content:      source,
				})
				return true
			})
		}
	}
	return samples, nil
}

func extractFuzzCorpus(upstream string) ([]sample, error) {
	directory := filepath.Join(upstream, "parser", "testdata", "fuzz", "FuzzParser")
	entries, err := os.ReadDir(directory)
	if err != nil {
		if os.IsNotExist(err) {
			return nil, nil
		}
		return nil, err
	}
	var names []string
	for _, entry := range entries {
		if !entry.IsDir() {
			names = append(names, entry.Name())
		}
	}
	sort.Strings(names)
	var samples []sample
	for _, name := range names {
		data, err := os.ReadFile(filepath.Join(directory, name))
		if err != nil {
			return nil, err
		}
		var fields []string
		for _, line := range strings.Split(strings.ReplaceAll(string(data), "\r\n", "\n"), "\n") {
			line = strings.TrimSpace(line)
			if strings.HasPrefix(line, "string(") && strings.HasSuffix(line, ")") {
				value, err := strconv.Unquote(line[len("string(") : len(line)-1])
				if err != nil {
					return nil, fmt.Errorf("%s: %w", name, err)
				}
				fields = append(fields, value)
			}
		}
		if len(fields) < 2 {
			continue
		}
		ext := strings.ToLower(strings.TrimSpace(fields[0]))
		if !supportedExtensions[ext] {
			continue
		}
		samples = append(samples, sample{
			Category:     "fuzz",
			ScriptKind:   strings.TrimPrefix(ext, "."),
			Source:       "internal/parser/testdata/fuzz/FuzzParser/" + name,
			OriginalName: "fuzz-" + name + ext,
			Content:      fields[1],
		})
	}
	return samples, nil
}

func extractAPIDecoderJSX(upstream string) ([]sample, error) {
	file, err := parseGoFile(filepath.Join(upstream, "api", "encoder", "decoder_test.go"))
	if err != nil {
		return nil, err
	}
	var samples []sample
	ast.Inspect(file, func(node ast.Node) bool {
		literal, ok := node.(*ast.CompositeLit)
		if !ok || len(literal.Elts) != 4 {
			return true
		}
		if tailName(literal.Elts[2]) != "ScriptKindJSX" {
			return true
		}
		code, ok := evalString(literal.Elts[3], map[string]string{}, 0)
		if !ok {
			return true
		}
		fileName := "/test.jsx"
		ast.Inspect(literal.Elts[1], func(inner ast.Node) bool {
			call, ok := inner.(*ast.CallExpr)
			if !ok {
				return true
			}
			for _, argument := range call.Args {
				if value, ok := evalString(argument, map[string]string{}, 0); ok && strings.HasSuffix(strings.ToLower(value), ".jsx") {
					fileName = value
					return false
				}
			}
			return true
		})
		samples = append(samples, sample{
			Category:     "api-decoder-jsx",
			ScriptKind:   "jsx",
			Source:       "internal/api/encoder/decoder_test.go#TestDecodeSourceFile_Metadata",
			OriginalName: fileName,
			Content:      code,
		})
		return true
	})
	return samples, nil
}

func tailName(expr ast.Expr) string {
	switch value := expr.(type) {
	case *ast.SelectorExpr:
		return value.Sel.Name
	case *ast.Ident:
		return value.Name
	}
	return ""
}
