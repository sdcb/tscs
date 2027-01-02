// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/checker/checker.go, types.go, exports.go,
// and ast/symbol.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: offline oracle hook compiled into a temporary overlay
// of the read-only upstream checker package. It observes real Program.Globals,
// global type identities, object members, resolver memoization, and diagnostics.

package checker

import (
	"fmt"
	"strings"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
)

// RunTSCSCheckGlobalsOracle emits deterministic observations for comparison with
// the C# Checker/Globals slice.
func RunTSCSCheckGlobalsOracle(c *Checker, program Program, normalizeRoot string) []string {
	var lines []string
	emit := func(key string, value any) {
		lines = append(lines, fmt.Sprintf("%s\t%v", key, value))
	}

	files := program.SourceFiles()
	hasLibDts := false
	hasLibEs5 := false
	for _, file := range files {
		name := strings.ToLower(strings.ReplaceAll(file.FileName().AsString(), "\\", "/"))
		if strings.HasSuffix(name, "/lib.d.ts") {
			hasLibDts = true
		}
		if strings.HasSuffix(name, "/lib.es5.d.ts") {
			hasLibEs5 = true
		}
	}
	emit("source.fileCount", len(files))
	emit("source.hasLibDts", hasLibDts)
	emit("source.hasLibEs5", hasLibEs5)

	coreNames := []string{
		"Object", "Array", "String", "Number", "Function", "IArguments", "RegExp",
		"Boolean", "CallableFunction", "NewableFunction", "ReadonlyArray", "ThisType",
		"Symbol", "BigInt", "Iterable", "NaN", "ArrayConstructor", "ProgramGlobal",
		"ExtraSecond", "HiddenGlobal",
	}
	for _, name := range coreNames {
		emit("globalTable."+name, oracleGlobalsSymbol(c.globals.Get(name)))
	}

	emit("resolver.type.array", oracleGlobalsType(c.globalArrayType))
	emit("resolver.params.array.count", oracleGlobalsTypeParameterCount(c.globalArrayType))
	emit("resolver.params.array.0", oracleGlobalsTypeParameter(c.globalArrayType, 0))
	emit("resolver.params.object.count", oracleGlobalsTypeParameterCount(c.globalObjectType))
	emit("resolver.params.object.0", oracleGlobalsTypeParameter(c.globalObjectType, 0))
	emit("resolver.type.object", oracleGlobalsType(c.globalObjectType))
	emit("resolver.type.function", oracleGlobalsType(c.globalFunctionType))
	emit("resolver.type.callableFunction", oracleGlobalsType(c.globalCallableFunctionType))
	emit("resolver.type.newableFunction", oracleGlobalsType(c.globalNewableFunctionType))
	emit("resolver.type.string", oracleGlobalsType(c.globalStringType))
	emit("resolver.type.number", oracleGlobalsType(c.globalNumberType))
	emit("resolver.type.boolean", oracleGlobalsType(c.globalBooleanType))
	emit("resolver.type.regExp", oracleGlobalsType(c.globalRegExpType))
	emit("resolver.type.readonlyArray", oracleGlobalsType(c.globalReadonlyArrayType))
	emit("resolver.type.thisType", oracleGlobalsType(c.globalThisType))
	emit("resolver.type.anyArray", oracleGlobalsType(c.anyArrayType))
	emit("resolver.type.autoArray", oracleGlobalsType(c.autoArrayType))
	emit("resolver.type.anyReadonlyArray", oracleGlobalsType(c.anyReadonlyArrayType))
	emit("resolver.type.emptyObject", oracleGlobalsType(c.emptyObjectType))
	emit("resolver.type.emptyGeneric", oracleGlobalsType(c.emptyGenericType))
	emit("resolver.type.argumentsResolved", oracleGlobalsType(c.valueSymbolLinks.Get(c.argumentsSymbol).resolvedType))
	emit("resolver.type.esSymbol", oracleGlobalsType(c.getGlobalESSymbolType()))
	emit("resolver.type.bigInt", oracleGlobalsType(c.getGlobalBigIntType()))
	emit("resolver.type.iterable", oracleGlobalsType(c.getGlobalIterableType()))

	arraySymbol := c.globalArrayType.Symbol()
	objectSymbol := c.globalObjectType.Symbol()
	stringSymbol := c.globalStringType.Symbol()
	numberSymbol := c.globalNumberType.Symbol()
	functionSymbol := c.globalFunctionType.Symbol()
	emit("identity.arraySymbol", arraySymbol != nil && arraySymbol == c.globals.Get("Array"))
	emit("identity.objectSymbol", objectSymbol != nil && objectSymbol == c.globals.Get("Object"))
	emit("identity.stringSymbol", stringSymbol != nil && stringSymbol == c.globals.Get("String"))
	emit("identity.numberSymbol", numberSymbol != nil && numberSymbol == c.globals.Get("Number"))
	emit("identity.functionSymbol", functionSymbol != nil && functionSymbol == c.globals.Get("Function"))
	emit("identity.callableFallback", c.globalCallableFunctionType == c.globalFunctionType)
	emit("identity.newableFallback", c.globalNewableFunctionType == c.globalFunctionType)
	emit("identity.readonlyFallback", c.globalReadonlyArrayType == c.globalArrayType)
	emit("identity.autoArrayDistinctEmpty", c.autoArrayType != c.emptyObjectType)
	emit("identity.autoArrayTarget", c.autoArrayType.Target() == c.globalArrayType)
	emit("identity.autoArrayArgument", oracleGlobalsTargetArgumentEquals(c.autoArrayType, 0, c.autoType))
	emit("identity.anyArrayTarget", c.anyArrayType.Target() == c.globalArrayType)
	emit("identity.anyArrayArgument", oracleGlobalsTargetArgumentEquals(c.anyArrayType, 0, c.anyType))
	emit("identity.anyReadonlyTarget", c.anyReadonlyArrayType.Target() == c.globalReadonlyArrayType)
	emit("identity.anyReadonlyArgument", oracleGlobalsTargetArgumentEquals(c.anyReadonlyArrayType, 0, c.anyType))
	emit("identity.argumentsResolvedSame", c.valueSymbolLinks.Get(c.argumentsSymbol).resolvedType == c.getGlobalType("IArguments", 0, false))
	emit("identity.getGlobalArraySame", c.GetGlobalSymbol("Array", ast.SymbolFlagsType, nil) == arraySymbol)
	emit("identity.getGlobalNaNSame", c.GetGlobalSymbol("NaN", ast.SymbolFlagsValue, nil) == c.globals.Get("NaN"))

	emit("properties.Object", oracleGlobalsPropertyNames(c.GetPropertiesOfType(c.globalObjectType)))
	emit("member.Object.toString", c.GetPropertyOfType(c.globalObjectType, "toString") != nil)
	if !hasLibDts {
		emit("properties.Function", oracleGlobalsPropertyNames(c.GetPropertiesOfType(c.globalFunctionType)))
		emit("properties.String", oracleGlobalsPropertyNames(c.GetPropertiesOfType(c.globalStringType)))
		emit("properties.Number", oracleGlobalsPropertyNames(c.GetPropertiesOfType(c.globalNumberType)))
		emit("properties.Array", oracleGlobalsPropertyNames(c.GetPropertiesOfType(c.globalArrayType)))
		emit("member.Function.apply", c.GetPropertyOfType(c.globalFunctionType, "apply") != nil)
		emit("member.String.length", c.GetPropertyOfType(c.globalStringType, "length") != nil)
		emit("member.Array.length", c.GetPropertyOfType(c.globalArrayType, "length") != nil)
	} else {
		emit("properties.Function", "skipped:computed-member-dependency")
		emit("properties.String", "skipped:computed-member-dependency")
		emit("properties.Number", "skipped:computed-member-dependency")
		emit("properties.Array", "skipped:computed-member-dependency")
		emit("member.Function.apply", "skipped:computed-member-dependency")
		emit("member.String.length", "skipped:computed-member-dependency")
		emit("member.Array.length", "skipped:computed-member-dependency")
	}

	programGlobal := c.getGlobalType("ProgramGlobal", 0, false)
	emit("properties.ProgramGlobal", oracleGlobalsPropertyNames(c.GetPropertiesOfType(programGlobal)))
	emit("properties.ExtraSecond", oracleGlobalsPropertyNames(c.GetPropertiesOfType(c.getGlobalType("ExtraSecond", 0, false))))

	aliasResolver := c.getGlobalTypeAliasResolver("LocalAlias", 1, false)
	aliasFirst := aliasResolver()
	aliasSecond := aliasResolver()
	emit("alias.resolver.same", aliasFirst != nil && aliasFirst == aliasSecond)
	emit("alias.resolver.symbol", oracleGlobalsSymbol(aliasFirst))
	if aliasFirst != nil {
		params := c.GetTypeAliasTypeParameters(aliasFirst)
		emit("alias.params.count", len(params))
		if len(params) > 0 {
			emit("alias.params.0", oracleGlobalsType(params[0]))
		}
	} else {
		emit("alias.params.count", -1)
		emit("alias.params.0", "-")
	}
	valueResolver := c.getGlobalValueSymbolResolver("NaN", false)
	valueFirst := valueResolver()
	valueSecond := valueResolver()
	emit("resolver.value.same", valueFirst != nil && valueFirst == valueSecond)
	emit("resolver.value.symbol", oracleGlobalsSymbol(valueFirst))
	typeSymbolResolver := c.getGlobalTypeSymbolResolver("ArrayConstructor", false)
	typeSymbolFirst := typeSymbolResolver()
	typeSymbolSecond := typeSymbolResolver()
	emit("resolver.typeSymbol.same", typeSymbolFirst != nil && typeSymbolFirst == typeSymbolSecond)
	emit("resolver.typeSymbol.symbol", oracleGlobalsSymbol(typeSymbolFirst))
	typesResolver := c.getGlobalTypesResolver([]string{"Object", "String"}, 0, false)
	typesFirst := typesResolver()
	typesSecond := typesResolver()
	emit("resolver.types.count", len(typesFirst))
	emit("resolver.types.sameBacking", len(typesFirst) > 0 && &typesFirst[0] == &typesSecond[0])
	if len(typesFirst) > 0 {
		emit("resolver.types.0", oracleGlobalsType(typesFirst[0]))
	}
	if len(typesFirst) > 1 {
		emit("resolver.types.1", oracleGlobalsType(typesFirst[1]))
	}

	wrongKind := c.getGlobalType("AliasOnly", 0, true)
	wrongArity := c.getGlobalType("WrongArity", 1, true)
	pairArity := c.getGlobalType("PairTypes", 0, true)
	missingType := c.getGlobalType("MissingGlobalType", 0, true)
	missingGeneric := c.getGlobalType("MissingGenericGlobal", 2, true)
	badAlias := c.getGlobalTypeAliasSymbol("LocalAlias", 2, true)
	missingValueResolver := c.getGlobalValueSymbolResolver("MissingGlobalValue", true)
	missingValue := missingValueResolver()
	_ = missingValueResolver()
	missingTypeResolver := c.getGlobalTypeSymbolResolver("MissingGlobalSymbol", true)
	missingTypeSymbol := missingTypeResolver()
	_ = missingTypeResolver()
	emit("fallback.wrongKind.emptyObject", wrongKind == c.emptyObjectType)
	emit("fallback.wrongArity.emptyGeneric", wrongArity == c.emptyGenericType)
	emit("fallback.pairArity.emptyObject", pairArity == c.emptyObjectType)
	emit("fallback.missingType.emptyObject", missingType == c.emptyObjectType)
	emit("fallback.missingGeneric.emptyGeneric", missingGeneric == c.emptyGenericType)
	emit("fallback.badAlias.nil", badAlias == nil)
	emit("fallback.missingValue.nil", missingValue == nil)
	emit("fallback.missingTypeSymbol.nil", missingTypeSymbol == nil)

	diagnosticIsolationFile := oracleGlobalsFindDiagnosticIsolationFile(files)
	globalDiagnostics := c.GetGlobalDiagnostics()
	fileDiagnostics := c.diagnostics.GetDiagnosticsForFile(diagnosticIsolationFile)
	emit("diagnostics.global.count", len(globalDiagnostics))
	emit("diagnostics.file.count", len(fileDiagnostics))

	diagnostics := c.diagnostics.GetDiagnostics()
	emit("diagnostics.count", len(diagnostics))
	for index, diagnostic := range diagnostics {
		emit(fmt.Sprintf("diagnostics.%d", index), oracleGlobalsDiagnostic(diagnostic, normalizeRoot))
	}

	return lines
}

func oracleGlobalsType(t *Type) string {
	if t == nil {
		return "null"
	}
	symbolName := "null"
	if symbol := t.Symbol(); symbol != nil {
		symbolName = ast.EscapeAllInternalSymbolNames(symbol.Name())
	}
	return fmt.Sprintf(
		"%d|%d|%d|%s",
		uint32(t.flags),
		uint32(t.objectFlags),
		uint8(t.kind),
		symbolName,
	)
}

func oracleGlobalsSymbol(symbol *ast.Symbol) string {
	if symbol == nil {
		return "null"
	}
	return fmt.Sprintf(
		"%s|%d|%d|%d",
		ast.EscapeAllInternalSymbolNames(symbol.Name()),
		uint32(symbol.Flags()),
		uint32(symbol.CheckFlags()),
		len(symbol.Declarations()),
	)
}

func oracleGlobalsTargetArgumentEquals(t *Type, index int, expected *Type) bool {
	if t == nil || t.kind != typeKindTypeReference {
		return false
	}
	arguments := t.AsTypeReference().resolvedTypeArguments
	return index >= 0 && index < len(arguments) && arguments[index] == expected
}

func oracleGlobalsFindDiagnosticIsolationFile(files []*ast.SourceFile) *ast.SourceFile {
	for _, file := range files {
		name := strings.ToLower(strings.ReplaceAll(file.FileName().AsString(), "\\", "/"))
		if strings.HasSuffix(name, "/src/left.ts") ||
			strings.HasSuffix(name, "/src/use.ts") ||
			strings.HasSuffix(name, "/src/empty.ts") {
			return file
		}
	}
	panic("fixture has no source file for diagnostic isolation observation")
}

func oracleGlobalsTypeParameterCount(t *Type) int {
	if t == nil {
		return -1
	}
	if t.kind != typeKindInterface {
		return 0
	}
	return len(t.AsInterfaceType().TypeParameters())
}

func oracleGlobalsTypeParameter(t *Type, index int) string {
	if t == nil {
		return "null"
	}
	if t.kind != typeKindInterface {
		return "-"
	}
	parameters := t.AsInterfaceType().TypeParameters()
	if index < 0 || index >= len(parameters) {
		return "-"
	}
	return oracleGlobalsType(parameters[index]) + ";" + oracleGlobalsSymbol(parameters[index].Symbol())
}

func oracleGlobalsPropertyNames(properties []*ast.Symbol) string {
	if properties == nil {
		return "null"
	}
	names := make([]string, len(properties))
	for index, property := range properties {
		if property == nil {
			names[index] = "null"
		} else {
			names[index] = ast.EscapeAllInternalSymbolNames(property.Name())
		}
	}
	return strings.Join(names, ",")
}

func oracleGlobalsDiagnostic(diagnostic *ast.Diagnostic, normalizeRoot string) string {
	fileName := "-"
	if diagnostic.File() != nil {
		fileName = oracleGlobalsNormalize(diagnostic.File().FileName().AsString(), normalizeRoot)
	}
	return fmt.Sprintf(
		"%s|%d|%d|%d|%d|%s",
		fileName,
		diagnostic.Pos(),
		diagnostic.Len(),
		diagnostic.Code(),
		int(diagnostic.Category()),
		string(diagnostic.MessageKey()),
	)
}

func oracleGlobalsNormalize(value string, normalizeRoot string) string {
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
