// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// .reference/TypeScript/tsc/internal/checker/checker.go (enum functions),
// types.go, evaluator/evaluator.go, parser/parser.go, and binder/binder.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: temporary checker-package overlay implementing the
// pinned Go oracle for CheckerEnumsVerifier.

package checker

import (
	"encoding/hex"
	"fmt"
	"math"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/binder"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/evaluator"
	"github.com/microsoft/TypeScript/tsc/internal/jsnum"
	"github.com/microsoft/TypeScript/tsc/internal/parser"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
)

type checkEnumOracleFixture struct {
	key            string
	sources        []string
	isolatedModules bool
}

var checkEnumOracleFixtures = []checkEnumOracleFixture{
	{"numeric-basic", []string{`enum E { A, B, C = 10, D, Neg = -2.5, AfterNeg, Exp = 1e3, Next, Dup = 1, Dup2 = 1 }`}, false},
	{"strings", []string{`enum S { A = "a", B = "b" + "c", C = ` + "`x${1}${'y'}z`" + `, D = "n" + 2 }`}, false},
	{"operators", []string{`enum Ops { Or = 5 | 2, And = 7 & 3, Xor = 6 ^ 3, Shl = 3 << 4, Sar = -8 >> 2, Shr = -1 >>> 30, Not = ~5, Add = 1 + 2 * 3, Sub = 10 - 3, Div = 7 / 2, Rem = 7 % 3, Pow = 2 ** 5, NegZero = -0, Paren = (1 + 2) * 3 }`}, false},
	{"member-refs", []string{`enum Ref { A = 2, B = A + 3, C = Ref.A * 2, D = Ref["B"] + C }`}, false},
	{"cross-enum", []string{`enum Base { X = 5 } enum Uses { Y = Base.X + 1, Z = Base["X"] + Y }`}, false},
	{"forward-and-self", []string{`enum First { A = Second.B + 1, B = 4 } enum Second { A = 1, B = A + 2 } enum Self { A = B, B = 3 }`}, false},
	{"const-vars", []string{`const Base = 4; const Label = "k"; enum E { A = Base * 3, B = Label + "!", C }`}, false},
	{"ambient", []string{`declare enum E { A, B = 2, C } declare const enum CE { A, B }`}, false},
	{"numeric-names", []string{`enum E { "1" = 1, [1] = 2, [foo] = 3, A = 4 }`}, false},
	{"const-enum-errors", []string{`declare const enum CE { A = 1 === 1, B = 0 / 0, C = 1 / 0, D = 2 }`}, false},
	{"computed-nonconst", []string{`enum E { A = 1 === 1, B = true }`}, false},
	{"isolated-cross", []string{`const N = 2; const S = "x";`, `enum E { A = N, B, C = S }`}, true},
	{"unicode-offset", []string{`/*中文😀*/ enum U { A = "é" + "x", B = A, "1" = 4 }`}, false},
	{"infinity-nan", []string{`enum I { P = Infinity, N = NaN, Neg = -Infinity, Auto = 5, After }`}, false},
	{"single-union", []string{`enum One { Only = 7 }`}, false},
	{"computed-only", []string{`enum Empty { [foo] = 1 }`}, false},
	{"numeric-edge", []string{`enum N { Big = 9007199254740993, NegPow = (-2) ** 3, Two53 = 2 ** 53 + 1, Inf = 1e400, Small = 1e-7 }`}, false},
	{"ambient-template", []string{"declare enum T { A = `x${missing}y`, B }"}, false},
}

type checkEnumSourceFixture struct {
	key               string
	sources           []string
	isolatedModules   bool
	erasableSyntaxOnly bool
	module            core.ModuleKind
}

var checkEnumSourceFixtures = []checkEnumSourceFixture{
	{key: "source-duplicates", sources: []string{`enum Duplicates { A = 1, B = 1, C = 1 + 0, D = "same", E = "sa" + "me", F = -1, G = -1 }`}, erasableSyntaxOnly: true},
	{key: "source-ambient", sources: []string{`declare const enum AmbientConst { A, B = 2 }`}, erasableSyntaxOnly: true},
	{key: "source-erasable", sources: []string{`enum Runtime { A = 1 } declare enum Ambient { A = 1 } const enum Const { A = 1 }`}, erasableSyntaxOnly: true},
	{key: "source-member-errors", sources: []string{`enum MemberErrors { A = missingName, B = 1 + 2, [computedName] = 4, "1" = 5 }`}, erasableSyntaxOnly: true},
	{key: "source-private-member", sources: []string{`enum PrivateMembers { #hidden = 1 }`}, erasableSyntaxOnly: true},
	{key: "source-merged-auto", sources: []string{`enum M { A, B = 2 }`, `enum M { C = 3 }`, `enum M { D, E = 5 }`}},
	{key: "source-merged-const", sources: []string{`const enum Mix { A = 1 }`, `enum Mix { B = 2 }`}},
	{key: "source-exports", sources: []string{`enum LocalOrExport { A = 1 } export enum LocalOrExport { B = 2 } export enum Both { X = 1 } export enum Both { Y = 2 }`}, module: core.ModuleKindESNext},
	{key: "source-cjs-collision", sources: []string{`export enum require { A = 1 } export enum Object { A = 2 }`}, module: core.ModuleKindCommonJS},
	{key: "source-refs", sources: []string{`enum Base { A = 2 } enum Uses { B = Base.A + 1, C = Base["A"] + B }`}, erasableSyntaxOnly: true},
	{key: "source-multi-refs", sources: []string{`const enum C { A = 1, B = A + 1 }`, `enum Shared { X = C.B + 1 }`, `enum Uses { Y = Shared.X + C["A"] }`}},
	{key: "source-export-refs", sources: []string{`export enum E { A = 1, B = A + 1 } export enum F { X = E.B + 1 }`}, module: core.ModuleKindESNext},
	{key: "source-merged-ref", sources: []string{`enum M { A = 1 }`, `enum M { B = M.A + 1 }`}},
}

// Embedding Program supplies the full method set while only the calls reached by
// this enum slice are implemented.
type checkEnumOracleProgram struct {
	Program
	moduleKind core.ModuleKind
}

func (p *checkEnumOracleProgram) GetEmitModuleFormatOfFile(ast.HasFileName) core.ModuleKind {
	if p.moduleKind == core.ModuleKindNone {
		return core.ModuleKindESNext
	}
	return p.moduleKind
}

func (p *checkEnumOracleProgram) Options() *core.CompilerOptions {
	return &core.CompilerOptions{}
}

func initializeCheckEnumOracle(c *Checker, isolatedModules bool, files []*ast.SourceFile) {
	c.compareSymbols = c.compareSymbolsWorker
	c.compareSymbolChains = c.compareSymbolChainsWorker
	c.strictNullChecks = true
	c.exactOptionalPropertyTypes = false
	c.noImplicitAny = false
	c.useUnknownInCatchVariables = false
	c.languageVersion = core.ScriptTargetESNext
	c.moduleKind = core.ModuleKindESNext
	c.program = &checkEnumOracleProgram{moduleKind: core.ModuleKindESNext}
	c.compilerOptions = &core.CompilerOptions{}
	if isolatedModules {
		c.compilerOptions.IsolatedModules = core.TSTrue
	}
	c.files = files
	c.fileIndexMap = createFileIndexMap(files)
	c.getGlobalESSymbolConstructorTypeSymbolOrNil = func() *ast.Symbol { return nil }

	c.stringLiteralTypes = make(map[string]*Type)
	c.numberLiteralTypes = make(map[jsnum.Number]*Type)
	c.bigintLiteralTypes = make(map[jsnum.PseudoBigInt]*Type)
	c.enumLiteralTypes = make(map[EnumLiteralKey]*Type)
	c.enumNaNLiteralTypes = make(map[*ast.Symbol]*Type)
	c.unionTypes = make(map[CacheHashKey]*Type)
	c.unionOfUnionTypes = make(map[UnionOfUnionKey]*Type)
	c.intersectionTypes = make(map[CacheHashKey]*Type)
	c.subtypeReductionCache = make(map[CacheHashKey][]*Type)
	c.cachedTypes = make(map[CachedTypeKey]*Type)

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
	c.templateLiteralTypes = make(map[CacheHashKey]*Type)
	c.templateConstraintType = c.getUnionType([]*Type{
		c.stringType,
		c.numberType,
		c.booleanType,
		c.bigintType,
		c.nullType,
		c.undefinedType,
	})

	c.globalStringType = c.anyType
	c.globalNumberType = c.anyType
	c.globalBooleanType = c.anyType
	c.getGlobalESSymbolType = func() *Type { return c.anyType }
	c.getGlobalBigIntType = func() *Type { return c.anyType }
	c.getGlobalPromiseType = func() *Type { return nil }
	c.getGlobalPromiseTypeChecked = func() *Type { return nil }
	c.getGlobalPromiseLikeType = func() *Type { return nil }
	c.getGlobalNonNullableTypeAliasOrNil = func() *ast.Symbol { return nil }
	c.evaluate = evaluator.NewEvaluator(c.evaluateEntity, ast.OEKParentheses)
	c.compareTypesAssignable = c.compareTypesAssignableWorker
	c.couldContainTypeVariables = c.couldContainTypeVariablesWorker
	c.isStringIndexSignatureOnlyType = c.isStringIndexSignatureOnlyTypeWorker
	c.markNodeAssignments = c.markNodeAssignmentsWorker
	c.isPrimitiveOrObjectOrEmptyType = func(t *Type) bool {
		return t.flags&(TypeFlagsPrimitive|TypeFlagsNonPrimitive) != 0 || c.IsEmptyAnonymousObjectType(t)
	}

	c.subtypeRelation = &Relation{}
	c.strictSubtypeRelation = &Relation{}
	c.assignableRelation = &Relation{}
	c.comparableRelation = &Relation{}
	c.identityRelation = &Relation{}
	c.enumRelation = make(map[EnumRelationKey]RelationComparisonResult)

	c.globals = ast.NewSymbolTable()
	for _, file := range files {
		for symbol := range file.Locals.Values() {
			c.mergeGlobalSymbol(symbol)
		}
	}
	for _, name := range []string{"Infinity", "NaN"} {
		symbol := c.newSymbol(ast.SymbolFlagsBlockScopedVariable, name)
		c.globals.Set(name, symbol)
	}
	c.resolveName = c.createNameResolver().Resolve
	c.resolveNameForSymbolSuggestion = c.createNameResolverForSuggestion().Resolve
}

func parseCheckEnumOracleFiles(fixture checkEnumOracleFixture) []*ast.SourceFile {
	files := make([]*ast.SourceFile, 0, len(fixture.sources))
	for index, source := range fixture.sources {
		path := fmt.Sprintf("/oracle/check-enum-%d.ts", index)
		file := parser.ParseSourceFile(ast.SourceFileParseOptions{
			FileName: tspath.RootedFilePath(path),
			PathKey:  tspath.PathKey(path),
		}, source, core.ScriptKindTS)
		binder.BindSourceFile(file)
		files = append(files, file)
	}
	return files
}

func RunTSCSCheckEnumOracle() ([]string, error) {
	lines := []string{}
	emit := func(key string, value any) {
		lines = append(lines, fmt.Sprintf("%s\t%v", key, value))
	}
	emitBool := func(key string, value bool) {
		if value {
			emit(key, "true")
		} else {
			emit(key, "false")
		}
	}
	emitValue := func(prefix string, value any) {
		switch v := value.(type) {
		case nil:
			emit(prefix+".kind", "nil")
		case jsnum.Number:
			emit(prefix+".kind", "number")
			emit(prefix+".bits", fmt.Sprintf("%016x", math.Float64bits(float64(v))))
			emit(prefix+".text", v.String())
		case string:
			emit(prefix+".kind", "string")
			emit(prefix+".hex", hex.EncodeToString([]byte(v)))
		default:
			panic(fmt.Sprintf("unexpected enum value type %T", value))
		}
	}
	var emitType func(string, *Type)
	emitType = func(prefix string, t *Type) {
		emit(prefix+".flags", uint32(t.flags))
		emit(prefix+".objectFlags", uint32(t.objectFlags))
		emit(prefix+".kind", uint8(t.kind))
		if t.symbol != nil {
			emit(prefix+".symbol", t.symbol.Name())
		} else {
			emit(prefix+".symbol", "-")
		}
		if t.alias != nil && t.alias.Symbol() != nil {
			emit(prefix+".aliasSymbol", t.alias.Symbol().Name())
		} else {
			emit(prefix+".aliasSymbol", "-")
		}
		switch t.kind {
		case typeKindLiteral:
			literal := t.AsLiteralType()
			emitValue(prefix+".value", literal.Value())
			emitBool(prefix+".freshNull", literal.FreshType() == nil)
			emitBool(prefix+".freshSelf", literal.FreshType() == literal.AsType())
			if literal.FreshType() != nil {
				emit(prefix+".freshFlags", uint32(literal.FreshType().Flags()))
			}
			emitBool(prefix+".regularNull", literal.RegularType() == nil)
			emitBool(prefix+".regularSelf", literal.RegularType() == literal.AsType())
			if literal.RegularType() != nil {
				emit(prefix+".regularFlags", uint32(literal.RegularType().Flags()))
			}
		case typeKindUnion:
			constituents := t.Types()
			emit(prefix+".length", len(constituents))
			for index, constituent := range constituents {
				cp := fmt.Sprintf("%s.%d", prefix, index)
				emit(cp+".flags", uint32(constituent.flags))
				if constituent.symbol != nil {
					emit(cp+".symbol", constituent.symbol.Name())
				} else {
					emit(cp+".symbol", "-")
				}
				if constituent.kind == typeKindLiteral {
					literal := constituent.AsLiteralType()
					emitValue(cp+".value", literal.Value())
					emitBool(cp+".freshNonNull", literal.FreshType() != nil)
					emitBool(cp+".freshSelf", literal.FreshType() == constituent)
				} else {
					emit(cp+".kind", uint8(constituent.kind))
				}
			}
		}
	}

	for _, fixture := range checkEnumOracleFixtures {
		emit("fixture", fixture.key)
		files := parseCheckEnumOracleFiles(fixture)
		c := &Checker{}
		initializeCheckEnumOracle(c, fixture.isolatedModules, files)
		enumIndex := 0
		for _, file := range files {
			for _, statement := range file.Statements.Nodes {
				if statement.Kind != ast.KindEnumDeclaration {
					continue
				}
				declaration := statement
				pre := fmt.Sprintf("enum.%d", enumIndex)
				emit(pre+".name", declaration.Name().Text())
				members := declaration.Members()
				emit(pre+".members", len(members))
				for memberIndex, member := range members {
					mp := fmt.Sprintf("%s.member.%d", pre, memberIndex)
					result := c.getEnumMemberValue(member)
					emit(mp+".pos", member.Pos())
					emit(mp+".end", member.End())
					emitValue(mp+".value", result.Value)
					emitBool(mp+".synString", result.IsSyntacticallyString)
					emitBool(mp+".otherFiles", result.ResolvedOtherFiles)
					emitBool(mp+".external", result.HasExternalReferences)
					countBefore := c.TypeCount
					repeat := c.getEnumMemberValue(member)
					emit(mp+".repeatTypeDelta", c.TypeCount-countBefore)
					emitBool(mp+".repeatSame", repeat == result)
					emitBool(mp+".computedFlag", c.nodeLinks.Get(declaration).flags&NodeCheckFlagsEnumValuesComputed != 0)
					emitBool(mp+".linkPresent", c.enumMemberLinks.TryGet(member) != nil)
					emitBool(mp+".linkSame", c.enumMemberLinks.TryGet(member) != nil && c.enumMemberLinks.Get(member).value == result)
				}

				enumSymbol := declaration.Symbol()
				emit(pre+".enumReferenceKinds", uint32(c.symbolReferenceLinks.Get(enumSymbol).referenceKinds))
				for memberIndex, member := range members {
					memberSymbol := c.getSymbolOfDeclaration(member)
					emit(fmt.Sprintf("%s.member.%d.referenceKinds", pre, memberIndex), uint32(c.symbolReferenceLinks.Get(memberSymbol).referenceKinds))
				}
				countBefore := c.TypeCount
				enumType := c.getDeclaredTypeOfEnum(enumSymbol)
				emit(pre+".declared.countDelta", c.TypeCount-countBefore)
				countBefore = c.TypeCount
				repeatEnumType := c.getDeclaredTypeOfEnum(enumSymbol)
				emit(pre+".declared.repeatCountDelta", c.TypeCount-countBefore)
				emitBool(pre+".declared.repeatSame", repeatEnumType == enumType)
				emitType(pre+".declared.type", enumType)

				for memberIndex, member := range members {
					mp := fmt.Sprintf("%s.memberType.%d", pre, memberIndex)
					memberSymbol := c.getSymbolOfDeclaration(member)
					countBefore = c.TypeCount
					memberType := c.getDeclaredTypeOfEnumMember(memberSymbol)
					emit(mp+".countDelta", c.TypeCount-countBefore)
					countBefore = c.TypeCount
					repeatMemberType := c.getDeclaredTypeOfEnumMember(memberSymbol)
					emit(mp+".repeatCountDelta", c.TypeCount-countBefore)
					emitBool(mp+".repeatSame", repeatMemberType == memberType)
					emitType(mp+".type", memberType)
				}
				enumIndex++
			}
		}

		diagnostics := c.diagnostics.GetDiagnostics()
		emit("diagnostics.count", len(diagnostics))
		for index, diagnostic := range diagnostics {
			dp := fmt.Sprintf("diagnostics.%d", index)
			emit(dp+".code", diagnostic.Code())
			emit(dp+".pos", diagnostic.Pos())
			emit(dp+".len", diagnostic.Len())
		}
		if fixture.key == "member-refs" {
			referenceResolver := binder.NewReferenceResolver(c.compilerOptions, binder.ReferenceResolverHooks{
				ResolveName:                            c.resolveName,
				GetResolvedSymbol:                      c.getResolvedSymbolOrNil,
				GetMergedSymbol:                        c.getMergedSymbol,
				GetParentOfSymbol:                      c.getParentOfSymbol,
				GetSymbolOfDeclaration:                 c.getSymbolOfDeclaration,
				GetTypeOnlyAliasDeclaration:            c.getTypeOnlyAliasDeclarationEx,
				GetExportSymbolOfValueSymbolIfExported: c.getExportSymbolOfValueSymbolIfExported,
				GetElementAccessExpressionName:         c.tryGetElementAccessExpressionName,
			})
			identifierIndex := 0
			var walkIdentifiers func(*ast.Node)
			walkIdentifiers = func(node *ast.Node) {
				if node.Kind == ast.KindIdentifier {
					prefix := fmt.Sprintf("resolver.identifier.%d", identifierIndex)
					emit(prefix+".text", node.Text())
					emit(prefix+".pos", node.Pos())
					emit(prefix+".end", node.End())
					for _, prefixLocals := range []bool{false, true} {
						container := referenceResolver.GetReferencedExportContainer(node, prefixLocals)
						lp := fmt.Sprintf("%s.prefixLocals.%v", prefix, prefixLocals)
						if container == nil {
							emit(lp, "-")
						} else {
							emit(lp, container.KindString()+":"+nodeOrAnonymousName(container))
						}
					}
					identifierIndex++
				}
				node.ForEachChild(func(child *ast.Node) bool {
					walkIdentifiers(child)
					return false
				})
			}
			for _, statement := range files[0].Statements.Nodes {
				if statement.Kind == ast.KindEnumDeclaration {
					walkIdentifiers(statement)
				}
			}
			emit("resolver.identifier.count", identifierIndex)
		}
	}
	for _, fixture := range checkEnumSourceFixtures {
		emit("source.fixture", fixture.key)
		files := parseCheckEnumOracleFiles(checkEnumOracleFixture{key: fixture.key, sources: fixture.sources})
		c := &Checker{}
		initializeCheckEnumOracle(c, fixture.isolatedModules, files)
		if fixture.erasableSyntaxOnly {
			c.compilerOptions.ErasableSyntaxOnly = core.TSTrue
		}
		if fixture.module != core.ModuleKindNone {
			c.compilerOptions.Module = fixture.module
			c.moduleKind = fixture.module
			c.program.(*checkEnumOracleProgram).moduleKind = fixture.module
		}

		declarationIndex := 0
		for _, file := range files {
			for _, statement := range file.Statements.Nodes {
				if statement.Kind != ast.KindEnumDeclaration {
					continue
				}
				declaration := statement
				c.checkEnumDeclaration(declaration)
				prefix := fmt.Sprintf("source.enum.%d", declarationIndex)
				emit(prefix+".name", declaration.Name().Text())
				enumSymbol := declaration.Symbol()
				if enumSymbol != nil {
					merged := c.getMergedSymbol(enumSymbol)
					emit(prefix+".declarations", len(merged.Declarations()))
					links := c.declaredTypeLinks.TryGet(merged)
					emitBool(prefix+".enumChecked", links != nil && links.enumChecked)
				}
				members := declaration.Members()
				emit(prefix+".members", len(members))
				for memberIndex, member := range members {
					mp := fmt.Sprintf("%s.member.%d", prefix, memberIndex)
					result := c.getEnumMemberValue(member)
					emit(mp+".pos", member.Pos())
					emit(mp+".end", member.End())
					emitValue(mp+".value", result.Value)
					emitBool(mp+".synString", result.IsSyntacticallyString)
					emitBool(mp+".otherFiles", result.ResolvedOtherFiles)
					emitBool(mp+".external", result.HasExternalReferences)
				}
				declarationIndex++
			}
		}

		c.produceDeferredDiagnostics()
		diagnostics := c.diagnostics.GetDiagnostics()
		emit("source.diagnostics.count", len(diagnostics))
		for index, diagnostic := range diagnostics {
			dp := fmt.Sprintf("source.diagnostics.%d", index)
			emit(dp+".code", diagnostic.Code())
			emit(dp+".pos", diagnostic.Pos())
			emit(dp+".len", diagnostic.Len())
		}
	}
	relationSource := `namespace N1 {
		export enum Target { A = 1, B = 2, S = "x" }
		export enum Different { A = 1, S = "x" }
		export enum Opaque {}
		export const enum ConstName { A = 1 }
	}
	namespace N2 {
		export enum Target { A = 1, B = 2, S = "x" }
		export const enum ConstName { A = 1 }
	}
	namespace N3 {
		export enum Target { A = 1, B = 3, S = "x" }
	}`
	emit("relation.fixture", "enum-relations")
	relationFiles := parseCheckEnumOracleFiles(checkEnumOracleFixture{sources: []string{relationSource}})
	c := &Checker{}
	initializeCheckEnumOracle(c, false, relationFiles)
	var relationEnums []*ast.Node
	var collectRelationEnums func(*ast.Node)
	collectRelationEnums = func(node *ast.Node) {
		if node.Kind == ast.KindEnumDeclaration {
			relationEnums = append(relationEnums, node)
		}
		node.ForEachChild(func(child *ast.Node) bool {
			collectRelationEnums(child)
			return false
		})
	}
	collectRelationEnums(relationFiles[0].AsNode())
	if len(relationEnums) != 7 {
		panic(fmt.Sprintf("expected 7 relation enums, found %d", len(relationEnums)))
	}
	enumType := func(enumIndex int) *Type {
		return c.getDeclaredTypeOfEnum(relationEnums[enumIndex].Symbol())
	}
	memberType := func(enumIndex, memberIndex int) *Type {
		member := relationEnums[enumIndex].Members()[memberIndex]
		return c.getDeclaredTypeOfEnumMember(c.getSymbolOfDeclaration(member))
	}
	pair0A := memberType(0, 0)
	pair0B := memberType(0, 1)
	pair0S := memberType(0, 2)
	pair0Union := enumType(0)
	pair1A := memberType(4, 0)
	pair1B := memberType(4, 1)
	pair1S := memberType(4, 2)
	pair1Union := enumType(4)
	pair2A := memberType(6, 0)
	pair2Union := enumType(6)
	differentA := memberType(1, 0)
	opaque := enumType(2)
	constNameConstA := memberType(3, 0)
	constNameRegularA := memberType(5, 0)
	numberType := c.numberType
	stringType := c.stringType
	number1 := c.getNumberLiteralType(1)
	number2 := c.getNumberLiteralType(2)
	stringX := c.getStringLiteralType("x")
	stringY := c.getStringLiteralType("y")
	relationPairs := []struct {
		name   string
		source *Type
		target *Type
	}{
		{"same-member", pair0A, pair0A},
		{"same-name-same-values", pair0A, pair1A},
		{"same-name-member-values-differ", pair0A, pair2A},
		{"same-value-different-enum", pair0A, differentA},
		{"enum-lit-to-number-lit-match", pair0A, number1},
		{"number-lit-to-enum-lit-match", number1, pair0A},
		{"enum-lit-to-number-lit-mismatch", pair0A, number2},
		{"enum-lit-to-number", pair0A, numberType},
		{"number-to-enum-lit", numberType, pair0A},
		{"number-to-computed-enum", numberType, opaque},
		{"computed-enum-to-number", opaque, numberType},
		{"computed-enum-to-member", opaque, pair0A},
		{"string-enum-to-string-lit", pair0S, stringX},
		{"string-lit-to-string-enum", stringX, pair0S},
		{"string-enum-to-string-mismatch", pair0S, stringY},
		{"string-enum-to-string", pair0S, stringType},
		{"enum-union-same-name-values", pair0Union, pair1Union},
		{"enum-union-same-name-differ", pair0Union, pair2Union},
		{"enum-union-to-member", pair0Union, pair0A},
		{"member-to-enum-union", pair0A, pair0Union},
		{"const-member-to-regular-member", constNameConstA, constNameRegularA},
		{"const-member-to-number-lit", constNameConstA, number1},
		{"computed-enum-self", opaque, opaque},
		{"member-b-self", pair0B, pair1B},
		{"string-member-self", pair0S, pair1S},
	}
	for _, pair := range relationPairs {
		prefix := "relation." + pair.name
		emitBool(prefix+".identity", c.isTypeIdenticalTo(pair.source, pair.target))
		emitBool(prefix+".subtype", c.isTypeSubtypeOf(pair.source, pair.target))
		emitBool(prefix+".strictSubtype", c.isTypeStrictSubtypeOf(pair.source, pair.target))
		emitBool(prefix+".assignable", c.isTypeAssignableTo(pair.source, pair.target))
		emitBool(prefix+".comparable", c.isTypeComparableTo(pair.source, pair.target))
	}
	return lines, nil
}

func nodeOrAnonymousName(node *ast.Node) string {
	name := node.Name()
	if name == nil {
		return "-"
	}
	return name.Text()
}
