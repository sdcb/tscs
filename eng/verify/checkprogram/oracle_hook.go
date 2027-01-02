// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Upstream files: .reference/TypeScript/tsc/internal/compiler/program.go,
// checker/checker.go, checker/types.go, and ast/symbol.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: offline oracle hook compiled into a temporary
// overlay of the read-only upstream checker package. It observes real Program
// binding state and Checker initialization, global merging, diagnostics, and
// cache/identity behavior without changing upstream files.

package checker

import (
	"fmt"
	"strings"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
)

// RunTSCSCheckProgramOracle emits deterministic observations for comparison
// with the C# Checker/Program initialization slice.
func RunTSCSCheckProgramOracle(
	program Program,
	c1 *Checker,
	c1Again *Checker,
	c2 *Checker,
	initialBound []bool,
	lookupPath []bool,
	lookupName []bool,
	bindDiagnostics []*ast.Diagnostic,
	normalizeRoot string,
) []string {
	var lines []string
	emit := func(key string, value any) {
		lines = append(lines, fmt.Sprintf("%s\t%v", key, value))
	}

	files := program.SourceFiles()
	emit("program.fileCount", len(files))
	for index, file := range files {
		emit(fmt.Sprintf("program.file.%d", index), fmt.Sprintf(
			"%s|%d|%t|%t|%t",
			oracleCheckProgramNormalize(file.FileName().AsString(), normalizeRoot),
			int(file.ScriptKind),
			file.IsDeclarationFile,
			ast.IsExternalOrCommonJSModule(file),
			initialBound[index],
		))
	}
	for index := range files {
		emit(fmt.Sprintf("program.lookupPath.%d", index), lookupPath[index])
		emit(fmt.Sprintf("program.lookupName.%d", index), lookupName[index])
	}

	emit("checker.programCache.same", c1 == c1Again)
	emit("checker.id", c1.id)
	emit("checker.program.same", c1.program == program)
	emit("checker.options.same", c1.compilerOptions == program.Options())
	emit("checker.fileCount", len(c1.files))
	for index, file := range c1.files {
		mapIndex, ok := c1.fileIndexMap[file]
		emit(fmt.Sprintf("checker.file.%d", index), fmt.Sprintf(
			"%t|%t|%d|%t",
			existsSourceFile(files, file),
			file.IsBound(),
			mapIndex,
			ok,
		))
	}

	emit("options.languageVersion", int(c1.languageVersion))
	emit("options.moduleKind", int(c1.moduleKind))
	emit("options.moduleResolutionKind", int(c1.moduleResolutionKind))
	emit("options.legacyDecorators", c1.legacyDecorators)
	emit("options.emitStandardClassFields", c1.emitStandardClassFields)
	emit("options.strictNullChecks", c1.strictNullChecks)
	emit("options.strictFunctionTypes", c1.strictFunctionTypes)
	emit("options.strictBindCallApply", c1.strictBindCallApply)
	emit("options.strictPropertyInitialization", c1.strictPropertyInitialization)
	emit("options.strictBuiltinIteratorReturn", c1.strictBuiltinIteratorReturn)
	emit("options.noImplicitAny", c1.noImplicitAny)
	emit("options.noImplicitThis", c1.noImplicitThis)
	emit("options.useUnknownInCatchVariables", c1.useUnknownInCatchVariables)
	emit("options.exactOptionalPropertyTypes", c1.exactOptionalPropertyTypes)
	emit("options.canCollectSymbolAliasAccessibilityData", c1.canCollectSymbolAliasAccessibilityData)
	emit("options.arrayVariances", len(c1.arrayVariances))
	if len(c1.arrayVariances) != 0 {
		emit("options.arrayVariance0", uint32(c1.arrayVariances[0]))
	}

	emit("globals.globalThisExportsSelf", c1.globalThisSymbol.Exports().Get("globalThis") == c1.globalThisSymbol)
	emit("globals.undefinedResolvedWidening", c1.valueSymbolLinks.Get(c1.undefinedSymbol).resolvedType == c1.undefinedWideningType)
	emit("globals.unknownResolvedError", c1.valueSymbolLinks.Get(c1.unknownSymbol).resolvedType == c1.errorType)
	globalThisResolved := c1.valueSymbolLinks.Get(c1.globalThisSymbol).resolvedType
	emit("globals.globalThisResolvedNotNull", globalThisResolved != nil)
	emit("globals.globalThisResolvedSymbol", globalThisResolved != nil && globalThisResolved.Symbol() == c1.globalThisSymbol)

	emit("primitive.any", oracleCheckProgramType(c1.anyType))
	emit("primitive.auto", oracleCheckProgramType(c1.autoType))
	emit("primitive.wildcard", oracleCheckProgramType(c1.wildcardType))
	emit("primitive.blockedString", oracleCheckProgramType(c1.blockedStringType))
	emit("primitive.error", oracleCheckProgramType(c1.errorType))
	emit("primitive.unresolved", oracleCheckProgramType(c1.unresolvedType))
	emit("primitive.nonInferrableAny", oracleCheckProgramType(c1.nonInferrableAnyType))
	emit("primitive.intrinsicMarker", oracleCheckProgramType(c1.intrinsicMarkerType))
	emit("primitive.unknown", oracleCheckProgramType(c1.unknownType))
	emit("primitive.undefined", oracleCheckProgramType(c1.undefinedType))
	emit("primitive.undefinedWidening", oracleCheckProgramType(c1.undefinedWideningType))
	emit("primitive.missing", oracleCheckProgramType(c1.missingType))
	emit("primitive.undefinedOrMissing", oracleCheckProgramType(c1.undefinedOrMissingType))
	emit("primitive.optional", oracleCheckProgramType(c1.optionalType))
	emit("primitive.null", oracleCheckProgramType(c1.nullType))
	emit("primitive.nullWidening", oracleCheckProgramType(c1.nullWideningType))
	emit("primitive.string", oracleCheckProgramType(c1.stringType))
	emit("primitive.number", oracleCheckProgramType(c1.numberType))
	emit("primitive.bigint", oracleCheckProgramType(c1.bigintType))
	emit("primitive.regularFalse", oracleCheckProgramType(c1.regularFalseType))
	emit("primitive.false", oracleCheckProgramType(c1.falseType))
	emit("primitive.regularTrue", oracleCheckProgramType(c1.regularTrueType))
	emit("primitive.true", oracleCheckProgramType(c1.trueType))
	emit("primitive.boolean", oracleCheckProgramType(c1.booleanType))
	emit("primitive.esSymbol", oracleCheckProgramType(c1.esSymbolType))
	emit("primitive.void", oracleCheckProgramType(c1.voidType))
	emit("primitive.never", oracleCheckProgramType(c1.neverType))
	emit("primitive.silentNever", oracleCheckProgramType(c1.silentNeverType))
	emit("primitive.implicitNever", oracleCheckProgramType(c1.implicitNeverType))
	emit("primitive.unreachableNever", oracleCheckProgramType(c1.unreachableNeverType))
	emit("primitive.nonPrimitive", oracleCheckProgramType(c1.nonPrimitiveType))
	// InitializePrimitiveTypes is the existing Core primitive-prefix slice. The
	// upstream constructor allocates composite string/number/template types before
	// these four singletons; compare their shape until that later slice is ported.
	emit("primitive.uniqueLiteral", oracleCheckProgramTypeShape(c1.uniqueLiteralType))
	emit("primitive.emptyString", oracleCheckProgramTypeShape(c1.emptyStringType))
	emit("primitive.zero", oracleCheckProgramTypeShape(c1.zeroType))
	emit("primitive.zeroBigInt", oracleCheckProgramTypeShape(c1.zeroBigIntType))

	emit("globals.count", c1.globals.Len())
	globalIndex := 0
	for name, symbol := range c1.globals.All() {
		prefix := fmt.Sprintf("global.%d", globalIndex)
		emit(prefix+".name", ast.EscapeAllInternalSymbolNames(name))
		emit(prefix+".symbol", oracleCheckProgramSymbol(symbol, normalizeRoot))
		globalIndex++
	}

	for fileIndex, file := range files {
		if file.Locals == nil {
			continue
		}
		localIndex := 0
		for name, symbol := range file.Locals.All() {
			if ast.IsExternalOrCommonJSModule(file) {
				global := c1.globals.Get(name)
				emit(
					fmt.Sprintf("external.%d.%d.%s", fileIndex, localIndex, ast.EscapeAllInternalSymbolNames(name)),
					fmt.Sprintf("globalIsLocal=%t;globalExists=%t;local=%s", global == symbol, global != nil, oracleCheckProgramSymbol(symbol, normalizeRoot)),
				)
			} else {
				merged := c1.getMergedSymbol(symbol)
				global := c1.globals.Get(name)
				emit(
					fmt.Sprintf("merge.%d.%d.%s", fileIndex, localIndex, ast.EscapeAllInternalSymbolNames(name)),
					fmt.Sprintf(
						"mergedIsGlobal=%t;mergedIsSelf=%t;mergedFlags=%d;mergedDecls=%d",
						merged == global,
						merged == symbol,
						uint32(merged.Flags()),
						len(merged.Declarations()),
					),
				)
			}
			localIndex++
		}
	}

	chainFile := findCheckProgramChainFile(files)
	emit("chain.present", chainFile != nil)
	if chainFile != nil {
		aliasVar := requireCheckProgramVariable(chainFile, "declared")
		aliasVarSymbol := aliasVar.Symbol()
		aliasType := c1.GetTypeOfSymbol(aliasVarSymbol)
		emit("chain.alias.type", oracleCheckProgramResolutionType(aliasType))
		aliasTypeNode := aliasVar.Type()
		aliasResolved := c1.symbolNodeLinks.Get(aliasTypeNode).resolvedSymbol
		emit("chain.alias.resolved", oracleCheckProgramResolutionSymbol(aliasResolved))
		aliasDirect := c1.resolveName(
			aliasTypeNode.AsTypeReferenceNode().TypeName,
			"TextAlias",
			ast.SymbolFlagsType,
			nil,
			true,
			false,
		)
		emit("chain.alias.resolveIdentity", aliasResolved == aliasDirect)
		emit("chain.alias.valueLink", c1.valueSymbolLinks.Get(aliasVarSymbol).resolvedType == aliasType)

		interfaceVar := requireCheckProgramVariable(chainFile, "modeled")
		interfaceVarSymbol := interfaceVar.Symbol()
		interfaceType := c1.GetTypeOfSymbol(interfaceVarSymbol)
		emit("chain.interface.type", oracleCheckProgramResolutionType(interfaceType))
		interfaceTypeNode := interfaceVar.Type()
		interfaceResolved := c1.symbolNodeLinks.Get(interfaceTypeNode).resolvedSymbol
		emit("chain.interface.resolved", oracleCheckProgramResolutionSymbol(interfaceResolved))
		interfaceDirect := c1.resolveName(
			interfaceTypeNode.AsTypeReferenceNode().TypeName,
			"Model",
			ast.SymbolFlagsType,
			nil,
			true,
			false,
		)
		emit("chain.interface.resolveIdentity", interfaceResolved == interfaceDirect)
		emit("chain.interface.valueLink", c1.valueSymbolLinks.Get(interfaceVarSymbol).resolvedType == interfaceType)

		sourceVar := requireCheckProgramVariable(chainFile, "source")
		sourceSymbol := sourceVar.Symbol()
		sourceType := c1.GetTypeOfSymbol(sourceSymbol)
		emit("chain.source.type", oracleCheckProgramResolutionType(sourceType))
		typeOfVar := requireCheckProgramVariable(chainFile, "fromTypeof")
		typeOfSymbol := typeOfVar.Symbol()
		typeOfType := c1.GetTypeOfSymbol(typeOfSymbol)
		emit("chain.typeof.type", oracleCheckProgramResolutionType(typeOfType))
		queryName := typeOfVar.Type().AsTypeQueryNode().ExprName
		queryResolved := c1.symbolNodeLinks.Get(queryName).resolvedSymbol
		emit("chain.typeof.resolved", oracleCheckProgramResolutionSymbol(queryResolved))
		queryDirect := c1.resolveName(
			queryName,
			"source",
			ast.SymbolFlagsValue|ast.SymbolFlagsExportValue,
			nil,
			true,
			false,
		)
		emit("chain.typeof.resolveIdentity", queryResolved == queryDirect)
		emit("chain.typeof.valueLink", c1.valueSymbolLinks.Get(typeOfSymbol).resolvedType == typeOfType)

		chainDiagnostics := c1.diagnostics.GetDiagnosticsForFile(chainFile)
		emit("chain.diag.count", len(chainDiagnostics))
		for index, diagnostic := range chainDiagnostics {
			emit(fmt.Sprintf("chain.diag.%d.code", index), diagnostic.Code())
		}
	}

	diagnosticIndex := 0
	for _, diagnostic := range c1.diagnostics.GetDiagnostics() {
		if diagnostic.File() == nil {
			continue
		}
		emit(fmt.Sprintf("checkerDiag.%d", diagnosticIndex), oracleCheckProgramDiagnostic(diagnostic, normalizeRoot))
		diagnosticIndex++
	}

	bindDiagnosticIndex := 0
	for _, diagnostic := range bindDiagnostics {
		emit(fmt.Sprintf("bindDiag.%d", bindDiagnosticIndex), oracleCheckProgramDiagnostic(diagnostic, normalizeRoot))
		bindDiagnosticIndex++
	}

	emit("secondary.id", c2.id)
	emit("secondary.distinct", c1 != c2)
	emit("secondary.program.same", c2.program == program)
	emit("secondary.files.same", len(c2.files) == len(c1.files) && allSameFiles(c1.files, c2.files))
	emit("secondary.fileIndexMap.same", sameFileIndexMaps(c1.fileIndexMap, c2.fileIndexMap, len(files)))
	emit("secondary.globalsDistinct", c1.globals != c2.globals)
	emit("secondary.globalThisDistinct", c1.globalThisSymbol != c2.globalThisSymbol)
	emit("secondary.anyTypeDistinct", c1.anyType != c2.anyType)
	emit("secondary.anyTypeId", uint32(c2.anyType.id))
	for name, symbol := range c1.globals.All() {
		emit("secondary.globalIdentity."+ast.EscapeAllInternalSymbolNames(name), symbol != c2.globals.Get(name))
	}

	return lines
}

func oracleCheckProgramType(t *Type) string {
	return fmt.Sprintf("%d|%d|%d|%d", uint32(t.id), uint32(t.flags), uint32(t.objectFlags), uint8(t.kind))
}

func findCheckProgramChainFile(files []*ast.SourceFile) *ast.SourceFile {
	for _, file := range files {
		fileName := strings.ReplaceAll(file.FileName().AsString(), "\\", "/")
		if strings.HasSuffix(strings.ToLower(fileName), "/src/chain.ts") {
			return file
		}
	}
	return nil
}

func requireCheckProgramVariable(file *ast.SourceFile, name string) *ast.Node {
	var found *ast.Node
	var visit func(*ast.Node) bool
	visit = func(node *ast.Node) bool {
		if node.Kind == ast.KindVariableDeclaration && node.Name() != nil && node.Name().Text() == name {
			found = node
			return true
		}
		return node.ForEachChild(visit)
	}
	file.AsNode().ForEachChild(visit)
	if found == nil {
		panic("chain fixture variable not found: " + name)
	}
	return found
}

func oracleCheckProgramResolutionType(t *Type) string {
	typeArguments := "none"
	if t.kind == typeKindTypeReference {
		arguments := t.AsTypeReference().resolvedTypeArguments
		if len(arguments) == 0 {
			typeArguments = "empty"
		} else {
			parts := make([]string, len(arguments))
			for index, argument := range arguments {
				parts[index] = fmt.Sprintf("%d", uint32(argument.flags))
			}
			typeArguments = strings.Join(parts, ",")
		}
	}
	symbolName := "null"
	if symbol := t.Symbol(); symbol != nil {
		symbolName = symbol.Name()
	}
	return fmt.Sprintf(
		"%d|%d|%d|%s|%s",
		uint32(t.flags),
		uint32(t.objectFlags),
		uint8(t.kind),
		symbolName,
		typeArguments,
	)
}

func oracleCheckProgramResolutionSymbol(symbol *ast.Symbol) string {
	if symbol == nil {
		return "null"
	}
	return fmt.Sprintf(
		"%s|%d|%d",
		symbol.Name(),
		uint32(symbol.Flags()),
		uint32(symbol.CheckFlags()),
	)
}

func oracleCheckProgramTypeShape(t *Type) string {
	return fmt.Sprintf("%d|%d|%d", uint32(t.flags), uint32(t.objectFlags), uint8(t.kind))
}

func oracleCheckProgramSymbol(symbol *ast.Symbol, normalizeRoot string) string {
	if symbol == nil {
		return "nil"
	}
	declarations := symbol.Declarations()
	declarationLocations := make([]string, 0, len(declarations))
	for _, declaration := range declarations {
		declarationLocations = append(declarationLocations, oracleCheckProgramNodeLocation(declaration, normalizeRoot))
	}
	valueDeclaration := "-"
	if declaration := symbol.ValueDeclaration(); declaration != nil {
		valueDeclaration = oracleCheckProgramNodeLocation(declaration, normalizeRoot)
	}
	parent := "-"
	if symbol.Parent() != nil {
		parent = ast.EscapeAllInternalSymbolNames(symbol.Parent().Name())
	}
	return fmt.Sprintf(
		"%d|%d|%d|%s|%s|%s|%s|%s",
		uint32(symbol.Flags()),
		uint32(symbol.CheckFlags()),
		len(declarations),
		strings.Join(declarationLocations, ","),
		valueDeclaration,
		parent,
		oracleCheckProgramTableSummary(symbol.Members()),
		oracleCheckProgramTableSummary(symbol.Exports()),
	)
}

func oracleCheckProgramTableSummary(table ast.SymbolTable) string {
	if table == nil {
		return "nil"
	}
	parts := make([]string, 0, table.Len())
	for name, symbol := range table.All() {
		if symbol == nil {
			parts = append(parts, ast.EscapeAllInternalSymbolNames(name)+":nil")
			continue
		}
		parts = append(parts, fmt.Sprintf(
			"%s:%d:%d",
			ast.EscapeAllInternalSymbolNames(name),
			uint32(symbol.Flags()),
			len(symbol.Declarations()),
		))
	}
	return fmt.Sprintf("%d[%s]", len(parts), strings.Join(parts, ","))
}

func oracleCheckProgramNodeLocation(node *ast.Node, normalizeRoot string) string {
	if node == nil {
		return "-"
	}
	file := ast.GetSourceFileOfNode(node)
	fileName := "-"
	if file != nil {
		fileName = oracleCheckProgramNormalize(file.FileName().AsString(), normalizeRoot)
	}
	return fmt.Sprintf("%s:%d:%d:%d", fileName, int(node.Kind), node.Pos(), node.End())
}

func oracleCheckProgramDiagnostic(diagnostic *ast.Diagnostic, normalizeRoot string) string {
	fileName := "-"
	if diagnostic.File() != nil {
		fileName = oracleCheckProgramNormalize(diagnostic.File().FileName().AsString(), normalizeRoot)
	}
	args := "-"
	if values := diagnostic.MessageArgs(); len(values) != 0 {
		normalized := make([]string, len(values))
		for index, value := range values {
			normalized[index] = oracleCheckProgramNormalize(value, normalizeRoot)
		}
		args = strings.Join(normalized, ",")
	}
	related := "-"
	if values := diagnostic.RelatedInformation(); len(values) != 0 {
		parts := make([]string, 0, len(values))
		for _, value := range values {
			relatedFile := "-"
			if value.File() != nil {
				relatedFile = oracleCheckProgramNormalize(value.File().FileName().AsString(), normalizeRoot)
			}
			parts = append(parts, fmt.Sprintf("%s|%d|%d|%d", relatedFile, value.Pos(), value.Len(), value.Code()))
		}
		related = strings.Join(parts, ";")
	}
	return fmt.Sprintf(
		"%s|%d|%d|%d|%d|%s|%s",
		fileName,
		diagnostic.Pos(),
		diagnostic.Len(),
		diagnostic.Code(),
		int(diagnostic.Category()),
		args,
		related,
	)
}

func oracleCheckProgramNormalize(value string, normalizeRoot string) string {
	value = strings.ReplaceAll(value, "\\", "/")
	root := strings.TrimRight(strings.ReplaceAll(normalizeRoot, "\\", "/"), "/")
	if root == "" {
		return value
	}
	for {
		lowerValue := strings.ToLower(value)
		lowerRoot := strings.ToLower(root)
		index := strings.Index(lowerValue, lowerRoot)
		if index < 0 {
			return value
		}
		value = value[:index] + "<ROOT>" + value[index+len(root):]
	}
}

func existsSourceFile(files []*ast.SourceFile, target *ast.SourceFile) bool {
	for _, file := range files {
		if file == target {
			return true
		}
	}
	return false
}

func allSameFiles(left []*ast.SourceFile, right []*ast.SourceFile) bool {
	if len(left) != len(right) {
		return false
	}
	for index := range left {
		if left[index] != right[index] {
			return false
		}
	}
	return true
}

func sameFileIndexMaps(
	left map[*ast.SourceFile]int,
	right map[*ast.SourceFile]int,
	count int,
) bool {
	if len(left) != count || len(right) != count {
		return false
	}
	for file, index := range left {
		if right[file] != index {
			return false
		}
	}
	return true
}
