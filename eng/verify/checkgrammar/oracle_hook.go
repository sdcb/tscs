// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7.
// Upstream file: .reference/TypeScript/tsc/internal/checker/grammarchecks.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: read-only-upstream Go overlay oracle for the independent
// Checker/Grammar slice. It invokes the real upstream grammar functions on parsed and
// bound sources and emits deterministic diagnostic observations for C# comparison.

package checker

import (
	"bufio"
	"encoding/base64"
	"encoding/json"
	"fmt"
	"io"
	"strconv"
	"strings"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/binder"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/jsnum"
	"github.com/microsoft/TypeScript/tsc/internal/parser"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
)

type grammarOracleCase struct {
	Name                 string `json:"name"`
	Source               string `json:"source"`
	Operation            string `json:"operation"`
	TargetKind           int    `json:"targetKind"`
	NodeIndex            int    `json:"nodeIndex"`
	Target               int    `json:"target"`
	Module               int    `json:"module"`
	Format               int    `json:"format"`
	ImpliedFormat        int    `json:"impliedFormat"`
	FileName             string `json:"fileName"`
	LegacyDecorators     bool   `json:"legacyDecorators"`
	VerbatimModuleSyntax bool   `json:"verbatimModuleSyntax"`
}

type grammarOracleProgram struct {
	Program
	options  *core.CompilerOptions
	format   core.ModuleKind
	metadata ast.SourceFileMetaData
}

func (p *grammarOracleProgram) GetEmitModuleFormatOfFile(ast.HasFileName) core.ModuleKind {
	return p.format
}

func (p *grammarOracleProgram) GetSourceFileMetaData(tspath.PathKey) ast.SourceFileMetaData {
	return p.metadata
}

func (p *grammarOracleProgram) Options() *core.CompilerOptions {
	return p.options
}

func grammarOracleB64(value string) string {
	return base64.StdEncoding.EncodeToString([]byte(value))
}

func grammarOracleBool(value bool) string {
	if value {
		return "1"
	}
	return "0"
}

func grammarOracleFormatDiagnostic(prefix, index string, d *ast.Diagnostic, parent *ast.Diagnostic) string {
	args := ""
	if values := d.MessageArgs(); len(values) > 0 {
		args = strings.Join(values, "\x1f")
	}
	file := "0"
	if d.File() != nil {
		file = "1"
	}
	related := "-"
	if parent == nil {
		related = strconv.Itoa(len(d.RelatedInformation()))
	}
	return strings.Join([]string{
		prefix,
		index,
		file,
		strconv.Itoa(d.Pos()),
		strconv.Itoa(d.End()),
		strconv.FormatInt(int64(d.Code()), 10),
		strconv.Itoa(int(d.Category())),
		grammarOracleB64(string(d.MessageKey())),
		grammarOracleB64(args),
		grammarOracleBool(d.SkippedOnNoEmit()),
		grammarOracleBool(d.ReportsUnnecessary()),
		grammarOracleBool(d.ReportsDeprecated()),
		related,
	}, "\t")
}

func grammarOracleAppendDiagnostics(lines *[]string, prefix string, diagnostics []*ast.Diagnostic) {
	for index, d := range diagnostics {
		indexText := strconv.Itoa(index)
		*lines = append(*lines, grammarOracleFormatDiagnostic(prefix, indexText, d, nil))
		for relatedIndex, related := range d.RelatedInformation() {
			*lines = append(*lines, grammarOracleFormatDiagnostic(
				prefix+".related",
				indexText+"."+strconv.Itoa(relatedIndex),
				related,
				d,
			))
		}
	}
}

func grammarOracleInitialize(c *Checker, req grammarOracleCase) {
	options := &core.CompilerOptions{
		Target: core.ScriptTarget(req.Target),
		Module: core.ModuleKind(req.Module),
	}
	if req.VerbatimModuleSyntax {
		options.VerbatimModuleSyntax = core.TSTrue
	}
	c.languageVersion = core.ScriptTarget(req.Target)
	c.moduleKind = core.ModuleKind(req.Module)
	c.legacyDecorators = req.LegacyDecorators
	c.compilerOptions = options
	c.program = &grammarOracleProgram{
		options:  options,
		format:   core.ModuleKind(req.Format),
		metadata: ast.SourceFileMetaData{ImpliedNodeFormat: core.ModuleKind(req.ImpliedFormat)},
	}
	c.strictNullChecks = false
	c.exactOptionalPropertyTypes = false
	c.noImplicitAny = false
	c.useUnknownInCatchVariables = false

	c.stringLiteralTypes = make(map[string]*Type)
	c.numberLiteralTypes = make(map[jsnum.Number]*Type)
	c.bigintLiteralTypes = make(map[jsnum.PseudoBigInt]*Type)
	c.enumLiteralTypes = make(map[EnumLiteralKey]*Type)
	c.enumNaNLiteralTypes = make(map[*ast.Symbol]*Type)
	c.unionTypes = make(map[CacheHashKey]*Type)
	c.unionOfUnionTypes = make(map[UnionOfUnionKey]*Type)
	c.intersectionTypes = make(map[CacheHashKey]*Type)

	c.anyType = c.newIntrinsicType(TypeFlagsAny, "any")
	c.autoType = c.newIntrinsicTypeEx(TypeFlagsAny, "any", ObjectFlagsNonInferrableType)
	c.wildcardType = c.newIntrinsicType(TypeFlagsAny, "any")
	c.blockedStringType = c.newIntrinsicType(TypeFlagsAny, "any")
	c.errorType = c.newIntrinsicType(TypeFlagsAny, "error")
	c.unresolvedType = c.newIntrinsicType(TypeFlagsAny, "unresolved")
	c.nonInferrableAnyType = c.newIntrinsicTypeEx(TypeFlagsAny, "any", ObjectFlagsContainsWideningType)
	c.intrinsicMarkerType = c.newIntrinsicType(TypeFlagsAny, "intrinsic")
	c.unknownType = c.newIntrinsicType(TypeFlagsUnknown, "unknown")
	c.undefinedType = c.newIntrinsicType(TypeFlagsUndefined, "undefined")
	c.undefinedWideningType = c.createWideningType(c.undefinedType)
	c.missingType = c.newIntrinsicType(TypeFlagsUndefined, "undefined")
	c.undefinedOrMissingType = c.undefinedType
	c.optionalType = c.newIntrinsicType(TypeFlagsUndefined, "undefined")
	c.nullType = c.newIntrinsicType(TypeFlagsNull, "null")
	c.nullWideningType = c.createWideningType(c.nullType)
	c.stringType = c.newIntrinsicType(TypeFlagsString, "string")
	c.numberType = c.newIntrinsicType(TypeFlagsNumber, "number")
	c.bigintType = c.newIntrinsicType(TypeFlagsBigInt, "bigint")
	c.regularFalseType = c.newLiteralType(TypeFlagsBooleanLiteral, false, nil)
	c.falseType = c.newLiteralType(TypeFlagsBooleanLiteral, false, c.regularFalseType)
	c.regularFalseType.AsLiteralType().freshType = c.falseType
	c.falseType.AsLiteralType().freshType = c.falseType
	c.regularTrueType = c.newLiteralType(TypeFlagsBooleanLiteral, true, nil)
	c.trueType = c.newLiteralType(TypeFlagsBooleanLiteral, true, c.regularTrueType)
	c.regularTrueType.AsLiteralType().freshType = c.trueType
	c.trueType.AsLiteralType().freshType = c.trueType
	c.booleanType = c.getUnionType([]*Type{c.regularFalseType, c.regularTrueType})
	c.esSymbolType = c.newIntrinsicType(TypeFlagsESSymbol, "symbol")
	c.voidType = c.newIntrinsicType(TypeFlagsVoid, "void")
	c.neverType = c.newIntrinsicType(TypeFlagsNever, "never")
	c.silentNeverType = c.newIntrinsicTypeEx(TypeFlagsNever, "never", ObjectFlagsNonInferrableType)
	c.implicitNeverType = c.newIntrinsicType(TypeFlagsNever, "never")
	c.unreachableNeverType = c.newIntrinsicType(TypeFlagsNever, "never")
	c.nonPrimitiveType = c.newIntrinsicType(TypeFlagsNonPrimitive, "object")
	c.uniqueLiteralType = c.newIntrinsicType(TypeFlagsNever, "never")
	c.emptyStringType = c.getStringLiteralType("")
	c.zeroType = c.getNumberLiteralType(0)
	c.zeroBigIntType = c.getBigIntLiteralType(jsnum.PseudoBigInt{})
	c.numberOrBigIntType = c.getUnionType([]*Type{c.numberType, c.bigintType})
	c.typeofType = c.getUnionType([]*Type{
		c.getStringLiteralType("bigint"),
		c.getStringLiteralType("boolean"),
		c.getStringLiteralType("function"),
		c.getStringLiteralType("number"),
		c.getStringLiteralType("object"),
		c.getStringLiteralType("string"),
		c.getStringLiteralType("symbol"),
		c.getStringLiteralType("undefined"),
	})
	c.globalStringType = c.anyType
	c.globalNumberType = c.anyType
	c.globalBooleanType = c.anyType
	c.getGlobalESSymbolType = func() *Type { return c.anyType }
	c.getGlobalBigIntType = func() *Type { return c.anyType }
	c.subtypeRelation = &Relation{}
	c.strictSubtypeRelation = &Relation{}
	c.assignableRelation = &Relation{}
	c.comparableRelation = &Relation{}
	c.identityRelation = &Relation{}
}

func grammarOracleFindNode(file *ast.SourceFile, kind ast.Kind, wanted int) (*ast.Node, error) {
	if kind == ast.KindSourceFile {
		if wanted != 0 {
			return nil, fmt.Errorf("only one SourceFile root exists")
		}
		return file.AsNode(), nil
	}
	var found *ast.Node
	seen := 0
	var visit func(*ast.Node) bool
	visit = func(node *ast.Node) bool {
		if node.Kind == kind && seen == wanted {
			found = node
			return true
		}
		if node.Kind == kind {
			seen++
		}
		return node.ForEachChild(visit)
	}
	file.ForEachChild(visit)
	if found == nil {
		return nil, fmt.Errorf("no node of kind %s at index %d", kind.String(), wanted)
	}
	return found, nil
}

func grammarOracleExecute(c *Checker, node *ast.Node, operation string) (bool, bool, error) {
	switch operation {
	case "modifiers":
		return c.checkGrammarModifiers(node), true, nil
	case "parameters":
		return c.checkGrammarParameterList(node.FunctionLikeData().Parameters), true, nil
	case "typeParameters":
		return c.checkGrammarTypeParameterList(node.TypeParameterList(), ast.GetSourceFileOfNode(node)), true, nil
	case "useStrict":
		return c.checkGrammarForUseStrictSimpleParameterList(node), true, nil
	case "functionLike":
		return c.checkGrammarFunctionLikeDeclaration(node), true, nil
	case "arrow":
		return c.checkGrammarArrowFunction(node, ast.GetSourceFileOfNode(node)), true, nil
	case "accessor":
		return c.checkGrammarAccessor(node), true, nil
	case "binding":
		return c.checkGrammarBindingElement(node.AsBindingElement()), true, nil
	case "esModuleMarker":
		return c.checkGrammarForEsModuleMarkerInBindingName(node.Name()), true, nil
	case "letName":
		return c.checkGrammarNameInLetOrConstDeclarations(node.Name()), true, nil
	case "variableList":
		return c.checkGrammarVariableDeclarationList(node.AsVariableDeclarationList()), true, nil
	case "await":
		return c.checkGrammarAwaitOrAwaitUsing(node), true, nil
	case "constructorTypeParams":
		return c.checkGrammarConstructorTypeParameters(node.AsConstructorDeclaration()), true, nil
	case "constructorTypeAnnotation":
		return c.checkGrammarConstructorTypeAnnotation(node.AsConstructorDeclaration()), true, nil
	case "property":
		return c.checkGrammarProperty(node), true, nil
	case "ambientInitializer":
		return c.checkAmbientInitializer(node), true, nil
	case "indexSignature":
		return c.checkGrammarIndexSignature(node.AsIndexSignatureDeclaration()), true, nil
	case "indexSignatureParams":
		return c.checkGrammarIndexSignatureParameters(node.AsIndexSignatureDeclaration()), true, nil
	case "typeOperator":
		return c.checkGrammarTypeOperatorNode(node.AsTypeOperatorNode()), true, nil
	case "metaProperty":
		return c.checkGrammarMetaProperty(node.AsMetaProperty()), true, nil
	case "numeric":
		c.checkGrammarNumericLiteral(node.AsNumericLiteral())
		return false, false, nil
	case "bigInt":
		return c.checkGrammarBigIntLiteral(node.AsBigIntLiteral()), true, nil
	case "importAttributes":
		return c.checkGrammarImportAttributeValues(node.AsImportAttributes()), true, nil
	case "importAttributesType":
		return c.checkGrammarImportAttributesType(node.AsTypeLiteralNode()), true, nil
	case "exportDeclaration":
		return c.checkGrammarExportDeclaration(node.AsExportDeclaration()), true, nil
	case "typeOnlyBindings":
		return c.checkGrammarTypeOnlyNamedImportsOrExports(node), true, nil
	case "typeArguments":
		return c.checkGrammarTypeArguments(node, node.TypeArgumentList()), true, nil
	case "taggedTemplate":
		return c.checkGrammarTaggedTemplateChain(node.AsTaggedTemplateExpression()), true, nil
	case "computedPropertyName":
		return c.checkGrammarComputedPropertyName(node), true, nil
	case "method":
		return c.checkGrammarMethod(node), true, nil
	case "yield":
		return c.checkGrammarYieldExpression(node), true, nil
	default:
		return false, false, fmt.Errorf("unknown operation: %s", operation)
	}
}

// RunTSCSCheckGrammarOracle executes the independent grammar checks against sources
// supplied by the C# verifier and writes the shared observation format.
func RunTSCSCheckGrammarOracle(input io.Reader, output io.Writer) error {
	var cases []grammarOracleCase
	if err := json.NewDecoder(input).Decode(&cases); err != nil {
		return fmt.Errorf("decode requests: %w", err)
	}
	writer := bufio.NewWriter(output)
	lines := make([]string, 0, len(cases)*8)
	for _, req := range cases {
		lines = append(lines, "case\t"+req.Name)
		file := parser.ParseSourceFile(ast.SourceFileParseOptions{
			FileName: tspath.RootedFilePathFromNormalized(req.FileName),
			PathKey:  tspath.PathKeyFromCanonical(req.FileName),
		}, req.Source, core.ScriptKindTS)
		binder.BindSourceFile(file)
		node, err := grammarOracleFindNode(file, ast.Kind(req.TargetKind), req.NodeIndex)
		if err != nil {
			return fmt.Errorf("%s: %w", req.Name, err)
		}
		c := &Checker{}
		grammarOracleInitialize(c, req)
		result, hasResult, err := grammarOracleExecute(c, node, req.Operation)
		if err != nil {
			return fmt.Errorf("%s: %w", req.Name, err)
		}
		if hasResult {
			lines = append(lines, "return\t"+map[bool]string{true: "true", false: "false"}[result])
		} else {
			lines = append(lines, "return\tvoid")
		}
		grammarOracleAppendDiagnostics(&lines, "diag", c.diagnostics.GetDiagnostics())
		grammarOracleAppendDiagnostics(&lines, "suggestion", c.suggestionDiagnostics.GetDiagnostics())
	}
	for _, line := range lines {
		if _, err := fmt.Fprintln(writer, line); err != nil {
			return err
		}
	}
	return writer.Flush()
}
