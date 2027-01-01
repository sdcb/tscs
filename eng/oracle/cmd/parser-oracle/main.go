// Apache-2.0 modifications: original oracle harness for the locked Go
// microsoft/TypeScript v7.1.2 parser at commit
// 715a8bf8d11b6ffac48be74167ea8caefa09e7a7. The upstream source is Apache-2.0
// and remains read-only; this command directly invokes parser.ParseSourceFile.
package main

import (
	"crypto/sha256"
	"encoding/hex"
	"encoding/json"
	"errors"
	"flag"
	"fmt"
	"os"
	"path/filepath"
	"strings"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/locale"
	"github.com/microsoft/TypeScript/tsc/internal/parser"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
	"github.com/microsoft/TypeScript/tsc/oracle/internal/spec"
)

const maxTreeNodes = 100000

type cliOptions struct {
	inputPath  string
	outputPath string
	scriptKind string
}

func main() {
	if err := run(os.Args[1:]); err != nil {
		fmt.Fprintln(os.Stderr, "parser-oracle:", err)
		os.Exit(2)
	}
}

func run(args []string) error {
	var opts cliOptions
	fs := flag.NewFlagSet("parser-oracle", flag.ContinueOnError)
	fs.SetOutput(os.Stderr)
	fs.StringVar(&opts.inputPath, "input", "", "input file (required)")
	fs.StringVar(&opts.outputPath, "output", "", "output JSON file (default stdout)")
	fs.StringVar(&opts.scriptKind, "script-kind", "ts", "script kind: ts or tsx")
	if err := fs.Parse(args); err != nil {
		return err
	}
	if fs.NArg() != 0 {
		return fmt.Errorf("unexpected positional arguments: %v", fs.Args())
	}
	if opts.inputPath == "" {
		return errors.New("-input is required")
	}

	kind, kindName, extension, variantName, err := parseScriptKind(opts.scriptKind)
	if err != nil {
		return err
	}
	data, err := os.ReadFile(opts.inputPath)
	if err != nil {
		return err
	}
	document, err := parseDocument(data, filepath.Base(opts.inputPath), kind, kindName, extension, variantName)
	if err != nil {
		return err
	}
	encoded, err := json.MarshalIndent(document, "", "  ")
	if err != nil {
		return err
	}
	encoded = append(encoded, '\n')
	if opts.outputPath == "" || opts.outputPath == "-" {
		_, err = os.Stdout.Write(encoded)
		return err
	}
	return os.WriteFile(opts.outputPath, encoded, 0o644)
}

func parseDocument(data []byte, inputName string, kind core.ScriptKind, kindName string, extension string, variantName string) (spec.ParserDocument, error) {
	logicalFileName := "/oracle/input" + extension
	fileName := tspath.RootedFilePathFromNormalized(logicalFileName)
	parseOptions := ast.SourceFileParseOptions{
		FileName: fileName,
		PathKey:  tspath.CaseSensitive.PathKey(fileName.AsPath()),
	}
	source := parser.ParseSourceFile(parseOptions, string(data), kind)
	nodeCount := 0
	sourceNode, err := buildNode(source.AsNode(), &nodeCount)
	if err != nil {
		return spec.ParserDocument{}, err
	}

	diagnostics := source.Diagnostics()
	convertedDiagnostics := make([]spec.ParserDiagnostic, 0, len(diagnostics))
	for _, diagnostic := range diagnostics {
		convertedDiagnostics = append(convertedDiagnostics, spec.ParserDiagnostic{
			Code:         int(diagnostic.Code()),
			Category:     int(diagnostic.Category()),
			CategoryName: diagnostic.Category().Name(),
			Pos:          diagnostic.Pos(),
			End:          diagnostic.End(),
			Message:      diagnostic.Localize(locale.Default),
		})
	}

	digest := sha256.Sum256(data)
	return spec.ParserDocument{
		SchemaVersion: spec.SchemaVersion,
		OffsetUnit:    spec.OffsetUnit,
		InputName:     inputName,
		InputSha256:   hex.EncodeToString(digest[:]),
		Options: spec.ParserOptions{
			ScriptKind:      kindName,
			LanguageVariant: variantName,
			FileName:        logicalFileName,
		},
		SourceFile:  sourceNode,
		Diagnostics: convertedDiagnostics,
	}, nil
}

func buildNode(node *ast.Node, nodeCount *int) (spec.ParserNode, error) {
	*nodeCount = *nodeCount + 1
	if *nodeCount > maxTreeNodes {
		return spec.ParserNode{}, fmt.Errorf("AST exceeded %d nodes", maxTreeNodes)
	}
	result := spec.ParserNode{
		Kind:     int(node.Kind),
		KindName: kindName(node.Kind),
		Pos:      node.Pos(),
		End:      node.End(),
		Flags:    int(node.Flags),
		Children: []spec.ParserNode{},
	}
	if modifiers := node.Modifiers(); modifiers != nil {
		result.ModifierFlags = int(modifiers.ModifierFlags)
	}
	if literal := node.LiteralLikeData(); literal != nil {
		result.TokenFlags = int(literal.TokenFlags)
		setText(&result, literal.Text)
	} else if text, ok := nodeText(node); ok {
		setText(&result, text)
	}
	if template := node.TemplateLiteralLikeData(); template != nil {
		result.TemplateFlags = int(template.TemplateFlags)
		rawText := template.RawText
		rawTextHex := hex.EncodeToString([]byte(rawText))
		result.RawText = &rawText
		result.RawTextHex = &rawTextHex
	}
	switch node.Kind {
	case ast.KindPrefixUnaryExpression:
		operator := node.AsPrefixUnaryExpression().Operator
		result.OperatorKind = int(operator)
		result.OperatorKindName = kindName(operator)
	case ast.KindPostfixUnaryExpression:
		operator := node.AsPostfixUnaryExpression().Operator
		result.OperatorKind = int(operator)
		result.OperatorKindName = kindName(operator)
	case ast.KindJsxText:
		containsOnlyTriviaWhiteSpaces := node.AsJsxText().ContainsOnlyTriviaWhiteSpaces
		result.ContainsOnlyTriviaWhiteSpaces = &containsOnlyTriviaWhiteSpaces
	}

	var childErr error
	node.ForEachChild(func(child *ast.Node) bool {
		converted, err := buildNode(child, nodeCount)
		if err != nil {
			childErr = err
			return true
		}
		result.Children = append(result.Children, converted)
		return false
	})
	if childErr != nil {
		return spec.ParserNode{}, childErr
	}
	return result, nil
}

func setText(node *spec.ParserNode, text string) {
	textHex := hex.EncodeToString([]byte(text))
	node.Text = &text
	node.TextHex = &textHex
}

func nodeText(node *ast.Node) (string, bool) {
	switch node.Kind {
	case ast.KindIdentifier, ast.KindPrivateIdentifier, ast.KindMetaProperty, ast.KindJsxNamespacedName,
		ast.KindJSDocText, ast.KindJSDocLink, ast.KindJSDocLinkCode, ast.KindJSDocLinkPlain:
		return node.Text(), true
	default:
		return "", false
	}
}

func kindName(kind ast.Kind) string {
	return strings.TrimPrefix(kind.String(), "Kind")
}

func parseScriptKind(value string) (core.ScriptKind, string, string, string, error) {
	switch strings.ToLower(value) {
	case "ts":
		return core.ScriptKindTS, "ts", ".ts", "standard", nil
	case "tsx":
		return core.ScriptKindTSX, "tsx", ".tsx", "jsx", nil
	default:
		return 0, "", "", "", fmt.Errorf("unknown script kind %q (expected ts or tsx)", value)
	}
}
