// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go, binder,
// parser, AST, and compiler options.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: offline oracle hook compiled only into a temporary
// overlay of the pinned upstream checker package for unified indexed-access checks.
// Element fixtures enter through checkExpression so the Go worker dispatch is covered.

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

type propsArrayProgram struct {
	Host
	files   []*ast.SourceFile
	options *core.CompilerOptions
}

func (p *propsArrayProgram) Options() *core.CompilerOptions        { return p.options }
func (p *propsArrayProgram) SourceFiles() []*ast.SourceFile        { return p.files }
func (p *propsArrayProgram) BindSourceFiles()                      {}
func (p *propsArrayProgram) FileExists(tspath.RootedFilePath) bool { return false }
func (p *propsArrayProgram) GetSourceFileForResolvedModule(*module.ResolvedModule) *ast.SourceFile {
	return nil
}
func (p *propsArrayProgram) GetEmitModuleFormatOfFile(ast.HasFileName) core.ModuleKind {
	return core.ModuleKindNone
}
func (p *propsArrayProgram) GetEmitSyntaxForUsageLocation(ast.HasFileName, *ast.StringLiteralLike) core.ResolutionMode {
	return core.ModuleKindNone
}
func (p *propsArrayProgram) GetImpliedNodeFormatForEmit(ast.HasFileName) core.ModuleKind {
	return core.ModuleKindNone
}
func (p *propsArrayProgram) GetResolvedModule(ast.HasFileName, string, core.ResolutionMode) *module.ResolvedModule {
	return nil
}
func (p *propsArrayProgram) GetResolvedModules() map[tspath.PathKey]module.ModeAwareCache[*module.ResolvedModule] {
	return nil
}
func (p *propsArrayProgram) GetPackagesMap() map[string]bool { return nil }
func (p *propsArrayProgram) GetSourceFileMetaData(tspath.PathKey) ast.SourceFileMetaData {
	return ast.SourceFileMetaData{}
}
func (p *propsArrayProgram) GetJSXRuntimeImportSpecifier(tspath.PathKey) (string, *ast.Node) {
	return "", nil
}
func (p *propsArrayProgram) GetImportHelpersImportSpecifier(tspath.PathKey) *ast.Node { return nil }
func (p *propsArrayProgram) SourceFileMayBeEmitted(*ast.SourceFile, bool) bool        { return true }
func (p *propsArrayProgram) IsSourceFileDefaultLibrary(tspath.PathKey) bool           { return false }
func (p *propsArrayProgram) GetProjectReferenceFromOutputDts(tspath.PathKey) *tsoptions.SourceOutputAndProjectReference {
	return nil
}
func (p *propsArrayProgram) GetRedirectForResolution(ast.HasFileName) *tsoptions.ParsedCommandLine {
	return nil
}
func (p *propsArrayProgram) CommonSourceDirectory() tspath.RootedDirectoryPath { return "" }

type propsArrayFixture struct {
	key    string
	source string
	query  bool
}

var propsArrayFixtures = []propsArrayFixture{
	{"tuple.literal0", `declare let value: [number, string]; value[0];`, false},
	{"tuple.literal1", `declare let value: [number, string]; value[1];`, false},
	{"tuple.string0", `declare let value: [number, string]; value["0"];`, false},
	{"tuple.length", `declare let value: [number, string]; value["length"];`, false},
	{"tuple.outOfRange", `declare let value: [number, string]; value[2];`, false},
	{"tuple.negative", `declare let value: [number, string]; value[-1];`, false},
	{"tuple.unionIndex", `declare let value: [number, string]; declare let key: 0 | 1; value[key];`, false},
	{"tuple.optionalChain", `declare let value: [number, string] | null; value?.[0];`, false},
	{"tuple.variadic", `declare let value: [number, ...string[]]; value[1];`, false},
	{"tuple.invalidBoolean", `declare let value: [number, string]; value[true];`, false},
	{"tuple.readonlyWrite", `declare let value: readonly [number, string]; value[0] = 1;`, false},
	{"query.tuple0", `declare let value: [number, string]; value[0];`, true},
	{"query.tupleUnion", `declare let value: [number, string]; declare let key: 0 | 1; value[key];`, true},
	{"query.tupleOutOfRange", `declare let value: [number, string]; value[2];`, true},
	{"query.tupleLength", `declare let value: [number, string]; value["length"];`, true},
	{"query.tupleString1", `declare let value: [number, string]; value["1"];`, true},
	{"query.interfaceIndex", `interface Dict { [key: string]: boolean; } declare let value: Dict; value["flag"];`, true},
	{"query.primitiveUnionNumber", `declare let value: 1 | "s"; declare let index: number; value[index];`, true},
}

func parsePropsArraySource(source string) *ast.SourceFile {
	file := parser.ParseSourceFile(ast.SourceFileParseOptions{
		FileName: "/oracle/check-props-checkarray.ts",
		PathKey:  "/oracle/check-props-checkarray.ts",
	}, source, core.ScriptKindTS)
	binder.BindSourceFile(file)
	return file
}

func findPropsArrayNode(root *ast.Node, kind ast.Kind) *ast.Node {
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
		panic("props array oracle node not found: " + kind.String())
	}
	return found
}

func findPropsArrayVariable(root *ast.Node, name string) *ast.Node {
	var found *ast.Node
	var visit func(*ast.Node) bool
	visit = func(node *ast.Node) bool {
		if node.Kind == ast.KindVariableDeclaration {
			declName := ast.GetNameOfDeclaration(node)
			if declName != nil && declName.Text() == name {
				found = node
				return true
			}
		}
		return node.ForEachChild(visit)
	}
	root.ForEachChild(visit)
	if found == nil {
		panic("props array oracle variable not found: " + name)
	}
	return found
}

func emitPropsArrayDiagnostic(lines *[]string, prefix string, d *ast.Diagnostic) {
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

// RunTSCSCheckPropsCheckArrayOracle emits deterministic observations for the
// unified indexed-access implementation shared by ArrayLiterals and PropertyAccess.
func RunTSCSCheckPropsCheckArrayOracle() []string {
	var lines []string
	for _, fixture := range propsArrayFixtures {
		file := parsePropsArraySource(fixture.source)
		options := &core.CompilerOptions{
			Target:                             core.ScriptTargetLatestStandard,
			StrictNullChecks:                   core.TSTrue,
			NoImplicitAny:                      core.TSTrue,
			ExactOptionalPropertyTypes:         core.TSFalse,
			NoUncheckedIndexedAccess:           core.TSFalse,
			NoPropertyAccessFromIndexSignature: core.TSFalse,
			VerbatimModuleSyntax:               core.TSUnknown,
		}
		checker, _ := NewChecker(&propsArrayProgram{files: []*ast.SourceFile{file}, options: options}, nil)
		access := findPropsArrayNode(file.AsNode(), ast.KindElementAccessExpression)
		var result *Type
		var arrayLike *bool
		if !fixture.query {
			result = checker.checkExpression(access)
		} else {
			indexNode := access.AsElementAccessExpression().ArgumentExpression
			variable := findPropsArrayVariable(file.AsNode(), "value")
			objectType := checker.getTypeOfSymbol(variable.Symbol())
			if isTupleType(objectType) {
				value := checker.isArrayLikeType(objectType)
				arrayLike = &value
			}
			indexType := checker.checkExpression(indexNode)
			result = checker.getIndexedAccessTypeOrUndefined(objectType, indexType, AccessFlagsNone, nil, nil)
		}

		checker.produceDeferredDiagnostics()
		prefix := fixture.key
		lines = append(lines, fmt.Sprintf("%s.result.nil\t%t", prefix, result == nil))
		if arrayLike != nil {
			lines = append(lines, fmt.Sprintf("%s.result.arrayLike\t%t", prefix, *arrayLike))
		}
		if result != nil {
			lines = append(lines, fmt.Sprintf("%s.result.flags\t%d", prefix, uint32(result.flags)))
			lines = append(lines, fmt.Sprintf("%s.result.objectFlags\t%d", prefix, uint32(result.objectFlags)))
			lines = append(lines, fmt.Sprintf("%s.result.kind\t%d", prefix, uint8(result.kind)))
			lines = append(lines, fmt.Sprintf("%s.result.text\t%s", prefix, checker.TypeToString(result)))
		}
		diagnostics := checker.diagnostics.GetDiagnosticsForFile(file)
		lines = append(lines, fmt.Sprintf("%s.diag.count\t%d", prefix, len(diagnostics)))
		for i, diagnostic := range diagnostics {
			emitPropsArrayDiagnostic(&lines, fmt.Sprintf("%s.diag.%d", prefix, i), diagnostic)
		}
	}
	return lines
}
