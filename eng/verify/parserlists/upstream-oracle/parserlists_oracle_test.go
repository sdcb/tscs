// Derived from microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Licensed under the Apache License, Version 2.0; modified for TypeScriptCS.
// Apache-2.0 modifications: read-only overlay oracle for Parser.Lists.cs verification.

package parser

import (
	"encoding/base64"
	"encoding/hex"
	"fmt"
	"os"
	"strconv"
	"strings"
	"testing"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
)

const oracleKindCount = 65536
const oracleKindOffset = 32768

type oracleStateCase struct {
	source string
	skip   int
}

type oracleListCase struct {
	label  string
	source string
}

func TestParserListsOracle(t *testing.T) {
	outputPath := os.Getenv("TSCS_PARSERLISTS_ORACLE_OUT")
	if outputPath == "" {
		t.Fatal("TSCS_PARSERLISTS_ORACLE_OUT is required")
	}

	var output strings.Builder
	emitElementMasks(&output)
	emitTerminatorMasks(&output)
	emitStateCases(&output)
	emitDiagnosticCases(t, &output)
	emitRecoveryCases(&output)
	emitListCases(t, &output)

	if err := os.WriteFile(outputPath, []byte(output.String()), 0o600); err != nil {
		t.Fatalf("write oracle output: %v", err)
	}
}

func oracleOptions() ast.SourceFileParseOptions {
	fileName := tspath.RootedFilePathFromNormalized("/parserlists/input.ts")
	return ast.SourceFileParseOptions{
		FileName: fileName,
		PathKey:  tspath.CaseSensitive.PathKey(fileName.AsPath()),
	}
}

func oracleNewParser(source string, skip int) *Parser {
	p := newParser()
	p.initializeState(oracleOptions(), source, core.ScriptKindTS)
	p.nextToken()
	for i := 0; i < skip; i++ {
		p.nextToken()
	}
	return p
}

func oracleBit(value bool) int {
	if value {
		return 1
	}
	return 0
}

func oracleKindFromOffset(offset int) ast.Kind {
	return ast.Kind(int16(offset - oracleKindOffset))
}

func emitElementMasks(output *strings.Builder) {
	for context := ParsingContext(0); context < PCCount; context++ {
		for _, inErrorRecovery := range []bool{false, true} {
			p := oracleNewParser("", 0)
			bits := make([]byte, oracleKindCount/8)
			for offset := 0; offset < oracleKindCount; offset++ {
				p.token = oracleKindFromOffset(offset)
				if p.isListElement(context, inErrorRecovery) {
					bits[offset>>3] |= byte(1 << uint(offset&7))
				}
			}
			fmt.Fprintf(output, "E\t%d\t%d\t%s\n", int(context), oracleBit(inErrorRecovery), hex.EncodeToString(bits))
		}
	}
}

func emitTerminatorMasks(output *strings.Builder) {
	for context := ParsingContext(0); context < PCCount; context++ {
		p := oracleNewParser("", 0)
		bits := make([]byte, oracleKindCount/8)
		for offset := 0; offset < oracleKindCount; offset++ {
			p.token = oracleKindFromOffset(offset)
			if p.isListTerminator(context) {
				bits[offset>>3] |= byte(1 << uint(offset&7))
			}
		}
		fmt.Fprintf(output, "T\t%d\t%s\n", int(context), hex.EncodeToString(bits))
	}
}

func emitStateCases(output *strings.Builder) {
	cases := []oracleStateCase{
		{"", 0},
		{"a", 0},
		{";", 0},
		{"var a", 0},
		{"let x", 0},
		{"const x = 1", 0},
		{"using x", 0},
		{"using {x}", 0},
		{"using = x", 0},
		{"using\nx", 0},
		{"await using x", 0},
		{"await using {x}", 0},
		{"await using = x", 0},
		{"await x", 0},
		{"async function f() {}", 0},
		{"declare type T = number", 0},
		{"declare\nx", 0},
		{"abstract class C {}", 0},
		{"abstract\nx", 0},
		{"import x from 'm'", 0},
		{"import 'm'", 0},
		{"import('m')", 0},
		{"import.meta", 0},
		{"import = x", 0},
		{"export default x", 0},
		{"export type { x } from 'm'", 0},
		{"export\nx", 0},
		{"global {}", 0},
		{"global export", 0},
		{"+x", 0},
		{"/x/", 0},
		{"public x", 0},
		{"public\nx", 0},
		{"class C { public x; }", 3},
		{"class C { public @dec x; }", 3},
		{"class C { public\nx; }", 3},
		{"class C { static x; }", 3},
		{"class C { export x; }", 3},
		{"class C { get x() {} }", 3},
		{"class C { *m() {} }", 3},
		{"class C { @dec x; }", 3},
		{"interface I { readonly x: number; }", 3},
		{"interface I { get x(): number; }", 3},
		{"interface I { (x: number): void; }", 3},
		{"interface I { <T>(x: T): T; }", 3},
		{"interface I { abstract x(): void; }", 3},
		{"from 'm'", 0},
		{"from x", 0},
		{"extends x", 0},
		{"extends { }", 0},
		{"extends {} {", 0},
		{"extends {} implements I", 0},
		{"type T = -1", 3},
		{"type T = (x: number) => void", 3},
		{"type T = (1)", 3},
		{"export = x", 0},
		{"export * from 'm'", 0},
		{"export as x", 0},
		{"export type x", 0},
		{"export type\nx", 0},
		{"static x", 0},
		{"static\nx", 0},
		{"import defer * as x from 'm'", 0},
		{"await using\nx", 0},
		{"using of x", 0},
	}

	for index, testCase := range cases {
		p := oracleNewParser(testCase.source, testCase.skip)
		var flags uint32
		if p.isStartOfStatement() {
			flags |= 1 << 0
		}
		if p.isStartOfExpression() {
			flags |= 1 << 1
		}
		if p.isStartOfDeclaration() {
			flags |= 1 << 2
		}
		if p.canParseSemicolon() {
			flags |= 1 << 3
		}
		if p.isStartOfLeftHandSideExpression() {
			flags |= 1 << 4
		}
		if p.isStartOfType(false) {
			flags |= 1 << 5
		}
		if p.isBinaryOperator() {
			flags |= 1 << 6
		}
		if p.isUsingDeclaration() {
			flags |= 1 << 7
		}
		if p.isAwaitUsingDeclaration() {
			flags |= 1 << 8
		}
		if p.lookAhead(func(current *Parser) bool { return current.scanTypeMemberStart() }) {
			flags |= 1 << 9
		}
		if p.lookAhead(func(current *Parser) bool { return current.scanClassMemberStart() }) {
			flags |= 1 << 10
		}

		var elements bool
		var recoveryElements uint32
		var terminators uint32
		for context := ParsingContext(0); context < PCCount; context++ {
			if p.isListElement(context, false) {
				elements = true
			}
			if p.isListElement(context, true) {
				recoveryElements |= 1 << uint(context)
			}
			if p.isListTerminator(context) {
				terminators |= 1 << uint(context)
			}
		}
		binaryElements := uint32(0)
		if elements {
			binaryElements = 1
		}

		encodedSource := base64.StdEncoding.EncodeToString([]byte(testCase.source))
		fmt.Fprintf(
			output,
			"C\t%d\t%s\t%d\t%d\t%x\t%x\t%x\t%x\n",
			index,
			encodedSource,
			testCase.skip,
			int(p.token),
			flags,
			binaryElements,
			recoveryElements,
			terminators,
		)
	}
}

func emitDiagnosticCases(t *testing.T, output *strings.Builder) {
	index := 0
	emit := func(context ParsingContext, token ast.Kind) {
		p := oracleNewParser("x", 0)
		p.token = token
		p.diagnostics = nil
		p.hasParseError = false
		p.parsingContextErrors(context)
		if len(p.diagnostics) != 1 {
			t.Fatalf("context %d produced %d diagnostics", int(context), len(p.diagnostics))
		}
		diagnostic := p.diagnostics[0]
		message := base64.StdEncoding.EncodeToString([]byte(diagnostic.String()))
		fmt.Fprintf(
			output,
			"D\t%d\t%d\t%d\t%d\t%d\t%d\t%s\n",
			index,
			int(context),
			int(token),
			int(diagnostic.Code()),
			diagnostic.Pos(),
			diagnostic.End(),
			message,
		)
		index++
	}

	for context := ParsingContext(0); context < PCCount; context++ {
		emit(context, ast.KindIdentifier)
	}
	emit(PCSourceElements, ast.KindDefaultKeyword)
	emit(PCVariableDeclarations, ast.KindVarKeyword)
	emit(PCParameters, ast.KindClassKeyword)
	emit(PCImportOrExportSpecifiers, ast.KindFromKeyword)
}

func emitRecoveryCases(output *strings.Builder) {
	missingOpen := oracleNewParser("a]", 0)
	missingList := missingOpen.parseBracketedList(
		PCArgumentExpressions,
		func(p *Parser) *ast.Node { return p.parseIdentifier() },
		ast.KindOpenBracketToken,
		ast.KindCloseBracketToken,
	)
	fmt.Fprintf(
		output,
		"M\t%d\t%d\t%d\t%s\n",
		int(missingOpen.token),
		oracleBit(missingList != nil && missingList.Nodes != nil),
		len(missingList.Nodes),
		oracleDiagnosticFacts(missingOpen.diagnostics),
	)

	abort := oracleNewParser(")", 0)
	abort.parsingContexts |= 1 << PCArgumentExpressions
	aborted := abort.abortParsingListOrMoveToNextToken(PCArgumentExpressions)
	fmt.Fprintf(
		output,
		"B\t%d\t%d\t%d\t%d\t%s\n",
		int(abort.token),
		oracleBit(aborted),
		int(abort.parsingContexts),
		len(abort.diagnostics),
		oracleDiagnosticFacts(abort.diagnostics),
	)
}

func oracleDiagnosticFacts(diagnostics []*ast.Diagnostic) string {
	if len(diagnostics) == 0 {
		return "-"
	}

	parts := make([]string, 0, len(diagnostics))
	for _, diagnostic := range diagnostics {
		message := base64.StdEncoding.EncodeToString([]byte(diagnostic.String()))
		parts = append(parts, fmt.Sprintf("%d:%d:%d:%s", diagnostic.Code(), diagnostic.Pos(), diagnostic.End(), message))
	}
	return strings.Join(parts, ",")
}

func emitListCases(t *testing.T, output *strings.Builder) {
	cases := []oracleListCase{
		{"root", "a; b;\n c"},
		{"root", "a\nb; c"},
		{"root", "/*😀*/a; /*é*/b;"},
		{"root", ""},
		{"root", "α; β;"},
		{"var", "var a, b, c;"},
		{"var", "var a, b, c,;"},
		{"var", "var /*😀*/a = 1, /*é*/b = 'x', c,;"},
		{"var", "const a = 1, b = 2;"},
		{"var", "var a\nvar b"},
		{"args", "f()"},
		{"args", "f(a)"},
		{"args", "f(a, b, c)"},
		{"args", "f(a, b, c,)"},
		{"args", "f(a , b )"},
		{"args", "f(/*😀*/a, /*é*/b,)"},
		{"args", "f(true, null, 'x', 123, 4n)"},
		{"args", "f(α, β,)"},
		{"args", "f(a b)"},
		{"array", "[]"},
		{"array", "[a]"},
		{"array", "[a, b, c]"},
		{"array", "[a, b, c,]"},
		{"array", "[a, , b,]"},
		{"array", "[,a]"},
		{"array", "[, ,]"},
		{"array", "[/*😀*/a , /*é*/b ]"},
		{"array", "[true, null, 'x', 123, 4n]"},
		{"array", "[a b c"},
		{"var", "var a b;"},
	}

	for index, testCase := range cases {
		sourceFile := ParseSourceFile(oracleOptions(), testCase.source, core.ScriptKindTS)
		list := oracleExtractList(t, sourceFile, testCase.label)
		fact := oracleListFact(list)
		encodedSource := base64.StdEncoding.EncodeToString([]byte(testCase.source))
		fmt.Fprintf(
			output,
			"L\t%d\t%s\t%s\t%s\t%s\n",
			index,
			testCase.label,
			encodedSource,
			fact,
			oracleDiagnosticFacts(sourceFile.Diagnostics()),
		)
	}
}

func oracleExtractList(t *testing.T, sourceFile *ast.SourceFile, label string) *ast.NodeList {
	root := sourceFile.Statements
	if label == "root" {
		return root
	}
	if root == nil || len(root.Nodes) == 0 {
		t.Fatalf("label %s has no root statements", label)
	}
	statement := root.Nodes[0]
	if label == "var" {
		return statement.AsVariableStatement().DeclarationList.AsVariableDeclarationList().Declarations
	}
	expression := statement.AsExpressionStatement().Expression
	if label == "args" {
		return expression.AsCallExpression().Arguments
	}
	if label == "array" {
		return expression.AsArrayLiteralExpression().Elements
	}
	t.Fatalf("unknown list label %s", label)
	return nil
}

func oracleListFact(list *ast.NodeList) string {
	if list == nil {
		return "nil"
	}
	parts := []string{
		strconv.Itoa(list.Pos()),
		strconv.Itoa(list.End()),
		strconv.Itoa(oracleBit(list.HasTrailingComma())),
		strconv.Itoa(oracleBit(list.Nodes != nil)),
		strconv.Itoa(len(list.Nodes)),
	}
	for _, node := range list.Nodes {
		parts = append(
			parts,
			strconv.Itoa(int(node.Kind)),
			strconv.Itoa(node.Pos()),
			strconv.Itoa(node.End()),
			strconv.Itoa(int(node.Flags)),
		)
	}
	return strings.Join(parts, ",")
}
