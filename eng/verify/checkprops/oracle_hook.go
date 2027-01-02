// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go, binder,
// parser, AST, and compiler options.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: offline oracle hook compiled only into a temporary
// overlay of the pinned upstream checker package for strict differential checks.
// Every fixture enters through checkExpression so the Go worker dispatch is covered.

package checker

import (
	"fmt"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/binder"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/module"
	"github.com/microsoft/TypeScript/tsc/internal/parser"
	"github.com/microsoft/TypeScript/tsc/internal/tsoptions"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
)

type propsOracleProgram struct {
	Host
	files   []*ast.SourceFile
	options *core.CompilerOptions
}

func (p *propsOracleProgram) Options() *core.CompilerOptions        { return p.options }
func (p *propsOracleProgram) SourceFiles() []*ast.SourceFile        { return p.files }
func (p *propsOracleProgram) BindSourceFiles()                      {}
func (p *propsOracleProgram) FileExists(tspath.RootedFilePath) bool { return false }
func (p *propsOracleProgram) GetSourceFileForResolvedModule(*module.ResolvedModule) *ast.SourceFile {
	return nil
}
func (p *propsOracleProgram) GetEmitModuleFormatOfFile(ast.HasFileName) core.ModuleKind {
	return core.ModuleKindNone
}
func (p *propsOracleProgram) GetEmitSyntaxForUsageLocation(ast.HasFileName, *ast.StringLiteralLike) core.ResolutionMode {
	return core.ModuleKindNone
}
func (p *propsOracleProgram) GetImpliedNodeFormatForEmit(ast.HasFileName) core.ModuleKind {
	return core.ModuleKindNone
}
func (p *propsOracleProgram) GetResolvedModule(ast.HasFileName, string, core.ResolutionMode) *module.ResolvedModule {
	return nil
}
func (p *propsOracleProgram) GetResolvedModules() map[tspath.PathKey]module.ModeAwareCache[*module.ResolvedModule] {
	return nil
}
func (p *propsOracleProgram) GetPackagesMap() map[string]bool { return nil }
func (p *propsOracleProgram) GetSourceFileMetaData(tspath.PathKey) ast.SourceFileMetaData {
	return ast.SourceFileMetaData{}
}
func (p *propsOracleProgram) GetJSXRuntimeImportSpecifier(tspath.PathKey) (string, *ast.Node) {
	return "", nil
}
func (p *propsOracleProgram) GetImportHelpersImportSpecifier(tspath.PathKey) *ast.Node { return nil }
func (p *propsOracleProgram) SourceFileMayBeEmitted(*ast.SourceFile, bool) bool        { return true }
func (p *propsOracleProgram) IsSourceFileDefaultLibrary(tspath.PathKey) bool           { return false }
func (p *propsOracleProgram) GetProjectReferenceFromOutputDts(tspath.PathKey) *tsoptions.SourceOutputAndProjectReference {
	return nil
}
func (p *propsOracleProgram) GetRedirectForResolution(ast.HasFileName) *tsoptions.ParsedCommandLine {
	return nil
}
func (p *propsOracleProgram) CommonSourceDirectory() tspath.RootedDirectoryPath { return "" }

type propsOracleConfig struct {
	strictNullChecks      bool
	noImplicitAny         bool
	exactOptional         bool
	noUncheckedIndexed    bool
	noPropertyAccessIndex bool
}

type propsOracleOp int

const (
	propsProperty propsOracleOp = iota
	propsPropertyOptional
	propsPropertyWrapper
	propsPropertyReference
	propsPropertyCall
	propsElement
	propsElementOptional
	propsElementWrapper
)

type propsOracleFixture struct {
	key    string
	source string
	config propsOracleConfig
	op     propsOracleOp
}

func propsCfg(strictNullChecks, noImplicitAny, exactOptional, noUncheckedIndexed, noPropertyAccessIndex bool) propsOracleConfig {
	return propsOracleConfig{strictNullChecks, noImplicitAny, exactOptional, noUncheckedIndexed, noPropertyAccessIndex}
}

var propsOracleFixtures = []propsOracleFixture{
	{"property.exists", `interface Point { x: number; } declare let value: Point; value.x;`, propsCfg(true, true, false, false, false), propsProperty},
	{"property.optional", `interface Options { name?: string; } declare let value: Options; value.name;`, propsCfg(true, true, false, false, false), propsProperty},
	{"property.missing2339", `interface Point { x: number; } declare let value: Point; value.absent;`, propsCfg(true, true, false, false, false), propsProperty},
	{"property.utf8Missing2339", "// 中文😀\ninterface 点 { 值: number; } declare let value: 点; value.缺失;", propsCfg(true, true, false, false, false), propsProperty},
	{"property.suggestion", `interface Point { xValue: number; } declare let value: Point; value.xValu;`, propsCfg(true, true, false, false, false), propsProperty},
	{"property.suggestionTie", `interface Point { abce: number; abcd: number; } declare let value: Point; value.abcf;`, propsCfg(true, true, false, false, false), propsProperty},
	{"property.readonlyWrite", `interface Point { readonly x: number; } declare let value: Point; value.x = 1;`, propsCfg(true, true, false, false, false), propsProperty},
	{"property.nullStrict", `interface Point { x: number; } declare let value: Point | null; value.x;`, propsCfg(true, true, false, false, false), propsProperty},
	{"property.nullUndefinedStrict", `interface Point { x: number; } declare let value: Point | null | undefined; value.x;`, propsCfg(true, true, false, false, false), propsProperty},
	{"property.optionalChain", `interface Point { x: number; } declare let value: Point | null; value?.x;`, propsCfg(true, true, false, false, false), propsPropertyOptional},
	{"property.any", `declare let value: any; value.x;`, propsCfg(true, true, false, false, false), propsProperty},
	{"property.indexSignature", `interface Dict { [key: string]: boolean; } declare let value: Dict; value.flag;`, propsCfg(true, true, false, false, false), propsProperty},
	{"property.noPropertyAccessFromIndexSignature", `interface Dict { [key: string]: boolean; } declare let value: Dict; value.flag;`, propsCfg(true, true, false, false, true), propsProperty},
	{"property.noUncheckedIndexedAccess", `interface Dict { [key: string]: boolean; } declare let value: Dict; value.flag;`, propsCfg(true, true, false, true, false), propsProperty},
	{"property.wrapperNull", `null.x;`, propsCfg(true, true, false, false, false), propsPropertyWrapper},
	{"property.wrapperOptionalNull", `null?.x;`, propsCfg(true, true, false, false, false), propsPropertyWrapper},
	{"class.thisInstanceConstruction", `class Point { x: number; constructor(x: number) { this.x = x; } }`, propsCfg(true, true, false, false, false), propsProperty},
	{"class.privateSelfAccess", `class Vault { private token: number = 1; read(): number { return this.token; } }`, propsCfg(true, true, false, false, false), propsPropertyReference},
	{"class.privateSelfMethodReference", `class Vault { private read(): number { return this.read(); } }`, propsCfg(true, true, false, false, false), propsPropertyCall},
	{"class.privateOutsideAccess", `class Secret { private token: number = 1; } declare let secret: Secret; secret.token;`, propsCfg(true, true, false, false, false), propsPropertyReference},
	{"class.privateSuggestionFiltered", `class Secret { private secretName: number = 1; } declare let secret: Secret; secret.secretNam;`, propsCfg(true, true, false, false, false), propsProperty},
	{"property.intersection", `interface A { a: number; } interface B { b: string; } declare let both: A & B; both.a;`, propsCfg(true, true, false, false, false), propsProperty},
	{"property.intersectionNullUnion", `interface A { a: number; } interface B { b: string; } declare let both: (A & B) | null; both.a;`, propsCfg(true, true, false, false, false), propsProperty},
	{"property.intersectionOptional", `interface A { a: number; } interface B { b: string; } declare let both: (A & B) | null; both?.a;`, propsCfg(true, true, false, false, false), propsPropertyOptional},
	{"property.instantiableThis", `class Box { value: number = 1; read(): number { return this.value; } }`, propsCfg(true, true, false, false, false), propsProperty},
	{"property.instantiableOptionalThis", `class Box { value: number = 1; read(): number { return this?.value; } }`, propsCfg(true, true, false, false, false), propsPropertyOptional},
	{"property.unknownOptionalChain", `declare let value: unknown; value?.x;`, propsCfg(true, true, false, false, false), propsPropertyOptional},
	{"element.named", `interface Bag { x: number; } declare let value: Bag; value["x"];`, propsCfg(true, true, false, false, false), propsElement},
	{"element.missing", `interface Bag { x: number; } declare let value: Bag; value["missing"];`, propsCfg(true, true, false, false, false), propsElement},
	{"element.stringIndex", `interface Dict { [key: string]: boolean; } declare let value: Dict; value["flag"];`, propsCfg(true, true, false, false, false), propsElement},
	{"element.numberIndex", `interface Dict { [key: string]: boolean; } declare let value: Dict; value[0];`, propsCfg(true, true, false, false, false), propsElement},
	{"element.readonlyWrite", `interface Dict { readonly [key: string]: boolean; } declare let value: Dict; value["flag"] = true;`, propsCfg(true, true, false, false, false), propsElement},
	{"element.namedReadonlyWrite", `interface Bag { readonly x: number; } declare let value: Bag; value["x"] = 1;`, propsCfg(true, true, false, false, false), propsElement},
	{"element.suggestion", `interface Bag { xValue: number; } declare let value: Bag; value["xValu"];`, propsCfg(true, true, false, false, false), propsElement},
	{"element.noUncheckedIndexedAccess", `interface Dict { [key: string]: boolean; } declare let value: Dict; value["flag"];`, propsCfg(true, true, false, true, false), propsElement},
	{"element.any", `declare let value: any; value["x"];`, propsCfg(true, true, false, false, false), propsElement},
	{"element.nullStrict", `interface Bag { x: number; } declare let value: Bag | null; value["x"];`, propsCfg(true, true, false, false, false), propsElement},
	{"element.optionalChain", `interface Bag { x: number; } declare let value: Bag | null; value?.["x"];`, propsCfg(true, true, false, false, false), propsElementOptional},
	{"element.badIndex", `interface Point { x: number; } declare let value: Point; value[true];`, propsCfg(true, true, false, false, false), propsElement},
	{"element.wrapperNull", `null["x"];`, propsCfg(true, true, false, false, false), propsElementWrapper},
	{"element.wrapperOptionalNull", `null?.["x"];`, propsCfg(true, true, false, false, false), propsElementWrapper},
}

func parsePropsOracleSource(source string) *ast.SourceFile {
	file := parser.ParseSourceFile(ast.SourceFileParseOptions{
		FileName: "/oracle/check-props.ts",
		PathKey:  "/oracle/check-props.ts",
	}, source, core.ScriptKindTS)
	binder.BindSourceFile(file)
	return file
}

func findPropsNode(root *ast.Node, kind ast.Kind) *ast.Node {
	var found *ast.Node
	var visit func(*ast.Node) bool
	visit = func(node *ast.Node) bool {
		if node.Kind == kind {
			found = node
			return true
		}
		return node.ForEachChild(visit)
	}
	root.ForEachChild(visit)
	if found == nil {
		panic("props oracle node not found: " + kind.String())
	}
	return found
}

func propsTypeName(t *Type, c *Checker) string {
	if t == nil {
		return "<nil>"
	}
	return c.TypeToString(t)
}

func emitPropsDiagnostic(lines *[]string, prefix string, d *ast.Diagnostic) {
	emit := func(suffix string, value any) {
		*lines = append(*lines, fmt.Sprintf("%s.%s\t%v", prefix, suffix, value))
	}
	emit("code", d.Code())
	emit("category", int(d.Category()))
	emit("pos", d.Pos())
	emit("end", d.End())
	emit("text", d.String())
	chain := d.MessageChain()
	emit("chain.count", len(chain))
	for i, item := range chain {
		itemPrefix := fmt.Sprintf("chain.%d", i)
		emit(itemPrefix+".code", item.Code())
		emit(itemPrefix+".pos", item.Pos())
		emit(itemPrefix+".end", item.End())
		emit(itemPrefix+".text", item.String())
	}
	related := d.RelatedInformation()
	emit("related.count", len(related))
	for i, item := range related {
		itemPrefix := fmt.Sprintf("related.%d", i)
		emit(itemPrefix+".code", item.Code())
		emit(itemPrefix+".pos", item.Pos())
		emit(itemPrefix+".end", item.End())
		emit(itemPrefix+".text", item.String())
	}
}

// RunTSCSCheckPropsOracle emits deterministic observations for comparison with
// the C# Checker/PropertyAccess slice.
func RunTSCSCheckPropsOracle() []string {
	var lines []string
	for _, fixture := range propsOracleFixtures {
		file := parsePropsOracleSource(fixture.source)
		options := &core.CompilerOptions{
			Target:                             core.ScriptTargetLatestStandard,
			StrictNullChecks:                   propsTristate(fixture.config.strictNullChecks),
			NoImplicitAny:                      propsTristate(fixture.config.noImplicitAny),
			ExactOptionalPropertyTypes:         propsTristate(fixture.config.exactOptional),
			NoUncheckedIndexedAccess:           propsTristate(fixture.config.noUncheckedIndexed),
			NoPropertyAccessFromIndexSignature: propsTristate(fixture.config.noPropertyAccessIndex),
			VerbatimModuleSyntax:               core.TSUnknown,
		}
		checker, _ := NewChecker(&propsOracleProgram{files: []*ast.SourceFile{file}, options: options}, nil)

		var result *Type
		var checkedAccess *ast.Node
		switch fixture.op {
		case propsProperty, propsPropertyOptional, propsPropertyWrapper, propsPropertyReference:
			access := findPropsNode(file.AsNode(), ast.KindPropertyAccessExpression)
			checkedAccess = access
			result = checker.checkExpression(access)
		case propsPropertyCall:
			call := findPropsNode(file.AsNode(), ast.KindCallExpression)
			access := call.Expression()
			if access == nil || access.Kind != ast.KindPropertyAccessExpression {
				panic("props oracle method call expression is not a property access")
			}
			checkedAccess = access
			result = checker.checkExpression(call)
		case propsElement, propsElementOptional, propsElementWrapper:
			access := findPropsNode(file.AsNode(), ast.KindElementAccessExpression)
			result = checker.checkExpression(access)
		}

		checker.produceDeferredDiagnostics()
		prefix := fixture.key
		lines = append(lines, fmt.Sprintf("%s.result.flags\t%d", prefix, uint32(result.flags)))
		lines = append(lines, fmt.Sprintf("%s.result.objectFlags\t%d", prefix, uint32(result.objectFlags)))
		lines = append(lines, fmt.Sprintf("%s.result.kind\t%d", prefix, uint8(result.kind)))
		lines = append(lines, fmt.Sprintf("%s.result.text\t%s", prefix, propsTypeName(result, checker)))
		diagnostics := checker.diagnostics.GetDiagnosticsForFile(file)
		lines = append(lines, fmt.Sprintf("%s.diag.count\t%d", prefix, len(diagnostics)))
		for i, diagnostic := range diagnostics {
			emitPropsDiagnostic(&lines, fmt.Sprintf("%s.diag.%d", prefix, i), diagnostic)
		}
		if fixture.op == propsPropertyReference || fixture.op == propsPropertyCall {
			symbolName := "<none>"
			var referenceKinds uint32
			if checkedAccess != nil {
				if nodeLinks := checker.symbolNodeLinks.TryGet(checkedAccess); nodeLinks != nil && nodeLinks.resolvedSymbol != nil {
					resolved := nodeLinks.resolvedSymbol
					symbolName = resolved.Name()
					if symbolLinks := checker.symbolReferenceLinks.TryGet(resolved); symbolLinks != nil {
						referenceKinds = uint32(symbolLinks.referenceKinds)
					}
				}
			}
			lines = append(lines, fmt.Sprintf("%s.reference.symbol\t%s", prefix, symbolName))
			lines = append(lines, fmt.Sprintf("%s.reference.kinds\t%d", prefix, referenceKinds))
		}
	}
	return lines
}

func propsTristate(value bool) core.Tristate {
	if value {
		return core.TSTrue
	}
	return core.TSFalse
}
