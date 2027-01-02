// Source: microsoft/TypeScript v7.1.2 (715a8bf8d11b6ffac48be74167ea8caefa09e7a7),
// tsc/internal/binder/nameresolver.go and the real AST, parser, binder, and symbol tables.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: offline oracle hook compiled only into a temporary overlay
// of the pinned upstream binder package for CheckNamesVerifier differential comparison.

package binder

import (
	"fmt"
	"strings"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/diagnostics"
	"github.com/microsoft/TypeScript/tsc/internal/parser"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
)

type checkNamesOracleConfig struct {
	scriptKind core.ScriptKind
	target     core.ScriptTarget
	isolated   bool
	verbatim   bool
	useDefine  core.Tristate
}

type checkNamesOracleQuery struct {
	targetText     string
	occurrence     int
	name           string
	meaning        ast.SymbolFlags
	isUse          bool
	excludeGlobals bool
	withMessage    bool
	viaResolved    bool
}

type checkNamesOracleFixture struct {
	key     string
	source  string
	config  checkNamesOracleConfig
	queries []checkNamesOracleQuery
}

func checkNamesOracleDefaultConfig(kind core.ScriptKind) checkNamesOracleConfig {
	return checkNamesOracleConfig{
		scriptKind: kind,
		target:     core.ScriptTargetLatestStandard,
		useDefine:  core.TSUnknown,
	}
}

func checkNamesOracleQueryOf(target string, occurrence int, name string, meaning ast.SymbolFlags, isUse bool, excludeGlobals bool, withMessage bool, viaResolved bool) checkNamesOracleQuery {
	return checkNamesOracleQuery{
		targetText:     target,
		occurrence:     occurrence,
		name:           name,
		meaning:        meaning,
		isUse:          isUse,
		excludeGlobals: excludeGlobals,
		withMessage:    withMessage,
		viaResolved:    viaResolved,
	}
}

func checkNamesOracleFixtures() []checkNamesOracleFixture {
	const valueMeaning = ast.SymbolFlagsValue | ast.SymbolFlagsExportValue
	const typeMeaning = ast.SymbolFlagsType
	const namespaceMeaning = ast.SymbolFlagsNamespace
	var fixtures []checkNamesOracleFixture
	add := func(key string, source string, cfg checkNamesOracleConfig, queries ...checkNamesOracleQuery) {
		fixtures = append(fixtures, checkNamesOracleFixture{key: key, source: source, config: cfg, queries: queries})
	}
	q := checkNamesOracleQueryOf
	ts := checkNamesOracleDefaultConfig(core.ScriptKindTS)
	js := checkNamesOracleDefaultConfig(core.ScriptKindJS)

	add("global.value", "globalValue;", ts, q("globalValue", 0, "globalValue", valueMeaning, true, false, true, false))
	add("global.excluded", "globalValue;", ts, q("globalValue", 0, "globalValue", valueMeaning, true, true, true, false))
	add("global.function", "globalFunction;", ts, q("globalFunction", 0, "globalFunction", valueMeaning, true, false, true, false))
	add("global.type", "let holder: GlobalType;", ts, q("GlobalType", 0, "GlobalType", typeMeaning, true, false, true, false))
	add("global.namespace", "GlobalNamespace;", ts, q("GlobalNamespace", 0, "GlobalNamespace", namespaceMeaning, true, false, true, false))

	shadow := "let x = 0; { let x = 1; x; } x;"
	add("scope.blockShadowInner", shadow, ts, q("x", 2, "x", valueMeaning, true, false, true, false))
	add("scope.blockShadowOuter", shadow, ts, q("x", 3, "x", valueMeaning, true, false, true, false))
	add("scope.varFunction", "function f() { var x = 1; { x; } }", ts, q("x", 1, "x", valueMeaning, true, false, true, false))
	add("scope.blockOutside", "{ let x = 1; } x;", ts, q("x", 1, "x", valueMeaning, true, false, true, false))
	add("scope.catch", "try {} catch (e) { e; }", ts, q("e", 1, "e", valueMeaning, true, false, true, false))
	add("scope.parameter", "let p = 0; function f(p: number) { return p; }", ts, q("p", 2, "p", valueMeaning, true, false, true, false))
	bodyScoped := "function outer() { let local = 0; function f(a = local): number { let local = 1; return local; } return f; }"
	add("scope.paramExcludesBodyLocal", bodyScoped, ts, q("local", 1, "local", valueMeaning, true, false, true, false))
	add("scope.bodyLocal", bodyScoped, ts, q("local", 3, "local", valueMeaning, true, false, true, false))
	optionalScope := "function outer() { var x = 1; function g(p = x?.y) { var x = 2; return p; } return g; }"
	cfg2019 := ts
	cfg2019.target = core.ScriptTargetES2019
	cfg2020 := ts
	cfg2020.target = core.ScriptTargetES2020
	add("scope.paramScopeChangeES2019", optionalScope, cfg2019, q("x", 1, "x", valueMeaning, true, false, true, false))
	add("scope.paramScopeChangeES2020", optionalScope, cfg2020, q("x", 1, "x", valueMeaning, true, false, true, false))
	staticScope := "function outer() { var x = 1; function g(p = (class { static x = x; })) { var x = 2; return p; } return g; }"
	cfgStaticDefineFalse := ts
	cfgStaticDefineFalse.target = core.ScriptTargetES2022
	cfgStaticDefineFalse.useDefine = core.TSFalse
	cfgStaticDefineTrue := ts
	cfgStaticDefineTrue.target = core.ScriptTargetES2022
	add("scope.paramScopeChangeStaticDefineFalse", staticScope, cfgStaticDefineFalse, q("x", 2, "x", valueMeaning, true, false, true, false))
	add("scope.paramScopeChangeStaticDefineTrue", staticScope, cfgStaticDefineTrue, q("x", 2, "x", valueMeaning, true, false, true, false))
	returnTypeLocal := "function f<T>(x: T): typeof local { var local = 1; return local; }"
	add("scope.typeQueryExcludesBodyVar", returnTypeLocal, ts, q("local", 0, "local", valueMeaning, true, false, true, false))
	add("scope.bodyFunctionVar", returnTypeLocal, ts, q("local", 2, "local", valueMeaning, true, false, true, false))
	typeParams := "function f<T>(x: T): T { let inner: T; return inner; }"
	add("scope.typeParamParameterType", typeParams, ts, q("T", 1, "T", typeMeaning, true, false, true, false))
	add("scope.typeParamReturnType", typeParams, ts, q("T", 2, "T", typeMeaning, true, false, true, false))
	add("scope.typeParamBodyType", typeParams, ts, q("T", 3, "T", typeMeaning, true, false, true, false))
	add("scope.argumentsFunction", "function f(a: number) { return arguments; }", ts, q("arguments", 0, "arguments", valueMeaning, true, false, true, false))
	add("scope.argumentsArrow", "const f = () => arguments;", ts, q("arguments", 0, "arguments", valueMeaning, true, false, true, false))
	add("scope.argumentsMethod", "class C { m() { return arguments; } }", ts, q("arguments", 0, "arguments", valueMeaning, true, false, true, false))
	add("scope.argumentsFunctionExpr", "const f = function named() { return arguments; };", ts, q("arguments", 0, "arguments", valueMeaning, true, false, true, false))
	add("scope.functionExprNameInside", "const f = function named() { return named; };", ts, q("named", 1, "named", valueMeaning, true, false, true, false))
	add("scope.functionExprNameOutside", "const f = function named() { return named; }; named;", ts, q("named", 2, "named", valueMeaning, true, false, true, false))
	destructure := "function f({ a = globalValue, b: local = a } = globalValue) { return a; }"
	add("scope.destructuringDefault", destructure, ts, q("globalValue", 0, "globalValue", valueMeaning, true, false, true, false))
	add("scope.destructuringReference", destructure, ts, q("a", 1, "a", valueMeaning, true, false, true, false))

	add("module.externalConst", "export const x = 1; x;", ts, q("x", 1, "x", valueMeaning, true, false, true, false))
	add("module.externalDefault", "export default function foo() {} foo;", ts, q("foo", 1, "foo", valueMeaning, true, false, true, false))
	add("module.namespaceMember", "namespace N { export const x = 1; x; }", ts, q("x", 1, "x", valueMeaning, true, false, true, false))
	add("module.namespaceShadow", "let x = 0; namespace N { export let x = 1; x; }", ts, q("x", 2, "x", valueMeaning, true, false, true, false))
	add("module.deepNamespace", "namespace A.B { export const x = 1; x; }", ts, q("x", 1, "x", valueMeaning, true, false, true, false))
	add("module.namespaceSelfRef", "namespace N { export const x = 1; N; }", ts, q("N", 1, "N", valueMeaning|namespaceMeaning, true, false, true, false))
	add("module.attributesSkipModuleLocals", "declare const attrName: string; declare module \"pkg\" with { name: typeof attrName } { export const attrName: number; }", ts, q("attrName", 1, "attrName", valueMeaning, true, false, true, false))
	add("module.exportSpecifierSkip", "const local = 1; export { local as alias }; alias;", ts, q("alias", 1, "alias", valueMeaning, true, false, true, false))
	add("module.commonJsValueNotInScope", "exports.foo = 1; foo;", js, q("foo", 1, "foo", valueMeaning, true, false, true, false))
	add("module.enumMember", "enum E { A = 1, B = A }", ts, q("A", 1, "A", valueMeaning, true, false, true, false))
	add("module.enumName", "enum E { A = 1 } E;", ts, q("E", 1, "E", valueMeaning, true, false, true, false))

	add("class.typeParam", "class C<T> { x: T; }", ts, q("T", 1, "T", typeMeaning, true, false, true, false))
	add("class.staticTypeParam", "class C<T> { static x = T; }", ts, q("T", 1, "T", typeMeaning|valueMeaning, true, false, true, false))
	add("class.baseTypeParam", "class C<T> extends T {}", ts, q("T", 1, "T", typeMeaning, true, false, true, false))
	add("class.computedTypeParam", "class C<T> { [T]() {} }", ts, q("T", 1, "T", typeMeaning, true, false, true, false))
	add("class.expressionName", "const C = class D { m() { return D; } };", ts, q("D", 1, "D", valueMeaning, true, false, true, false))
	add("class.propertyCtorLocal", "class C { field = ctorLocal; constructor(ctorLocal: number) {} }", ts, q("ctorLocal", 0, "ctorLocal", valueMeaning, true, false, true, false))

	infer := "type X<T> = T extends infer U ? U : T;"
	add("conditional.inferTrue", infer, ts, q("U", 1, "U", typeMeaning, true, false, true, false))
	add("conditional.inferFalseLookup", infer, ts, q("T", 2, "U", typeMeaning, true, false, true, false))
	add("conditional.inferConstraint", "type X<T> = T extends infer U extends U ? U : never;", ts, q("U", 1, "U", typeMeaning, true, false, true, false))

	add("decorator.parameter", "let y = 0; class C { method(@y x: number, y: number) {} }", ts, q("y", 1, "y", valueMeaning, true, false, true, false))
	add("decorator.classTypeParam", "type T = number; function dec(v: any) {} @dec(T) class C<T> {}", ts, q("T", 1, "T", typeMeaning, true, false, true, false))
	add("export.localSpecifier", "const x = 1; export { x as y };", ts, q("x", 1, "x", valueMeaning, true, false, true, false))
	add("export.reExportSkipped", "const x = 1; export { x as y } from \"./mod\";", ts, q("x", 1, "x", valueMeaning, true, false, true, false))

	add("misc.constAssertion", "const x = 1; x as const;", ts, q("const", 0, "const", valueMeaning, true, false, true, false))
	add("misc.constAssertionAngle", "const x = 1; <const>x;", ts, q("const", 0, "const", valueMeaning, true, false, true, false))
	add("misc.requireJS", "const x = require(\"pkg\");", js, q("require", 0, "require", valueMeaning, true, false, true, false))
	add("misc.requireTS", "const x = require(\"pkg\");", ts, q("require", 0, "require", valueMeaning, true, false, true, false))

	add("hooks.typeQueryDeferred", "type X = typeof globalValue;", ts, q("globalValue", 0, "globalValue", valueMeaning, true, false, true, false))
	add("hooks.functionBodyDeferred", "function f() { return globalValue; }", ts, q("globalValue", 0, "globalValue", valueMeaning, true, false, true, false))
	add("hooks.iifeNotDeferred", "(function () { return globalValue; })();", ts, q("globalValue", 0, "globalValue", valueMeaning, true, false, true, false))
	add("hooks.asyncIifeDeferred", "(async function () { return globalValue; })();", ts, q("globalValue", 0, "globalValue", valueMeaning, true, false, true, false))
	add("hooks.generatorIifeDeferred", "(function* () { return globalValue; })();", ts, q("globalValue", 0, "globalValue", valueMeaning, true, false, true, false))
	add("hooks.arrowIifeNotDeferred", "(() => globalValue)();", ts, q("globalValue", 0, "globalValue", valueMeaning, true, false, true, false))
	add("hooks.parameterAssociated", "function f(a = globalValue) {}", ts, q("globalValue", 0, "globalValue", valueMeaning, true, false, true, false))
	add("hooks.propertyDeferred", "class C { field = globalValue; }", ts, q("globalValue", 0, "globalValue", valueMeaning, true, false, true, false))
	add("hooks.staticPropertyNotDeferred", "class C { static field = globalValue; }", ts, q("globalValue", 0, "globalValue", valueMeaning, true, false, true, false))

	refs := "function outer() { let local = 1; { local; } }"
	add("refs.nonUse", refs, ts, q("local", 1, "local", valueMeaning, false, false, true, false))
	add("refs.read", refs, ts, q("local", 1, "local", valueMeaning, true, false, true, false))
	add("refs.writeOnlyViaResolved", "function outer() { let local = 0; local = 1; }", ts, q("local", 1, "local", valueMeaning, true, false, false, true))
	add("refs.compoundViaResolved", "function outer() { let local = 0; local += 1; }", ts, q("local", 1, "local", valueMeaning, true, false, false, true))
	add("refs.unresolvedViaResolved", "missing;", ts, q("missing", 0, "missing", valueMeaning, true, false, false, true))
	add("refs.selfFunction", "function outer() { function f() { return f; } }", ts, q("f", 1, "f", valueMeaning, true, false, true, false))
	add("refs.selfClass", "function outer() { class C { m() { return C; } } }", ts, q("C", 1, "C", valueMeaning, true, false, true, false))

	return fixtures
}

const checkNamesOracleGlobalsSource = "declare var globalValue: number; declare function globalFunction(): void; declare type GlobalType = string; declare namespace GlobalNamespace { export const member: number; }"

func checkNamesOracleBool(value bool) string {
	if value {
		return "true"
	}
	return "false"
}

func checkNamesOracleEncodeName(name string) string {
	var builder strings.Builder
	for i := 0; i < len(name); i++ {
		c := name[i]
		switch {
		case c == 0xFE:
			builder.WriteString("~FE~")
		case c >= 0x20 && c <= 0x7E && c != '~':
			builder.WriteByte(c)
		default:
			fmt.Fprintf(&builder, "~%02X", c)
		}
	}
	return builder.String()
}

func checkNamesOracleDescribeNode(node *ast.Node) string {
	if node == nil {
		return "null"
	}
	return fmt.Sprintf("%d:%d:%d", int16(node.Kind), node.Pos(), node.End())
}

func checkNamesOracleDescribeSymbol(symbol *ast.Symbol) string {
	if symbol == nil {
		return "null"
	}
	declarations := symbol.Declarations()
	firstDeclaration := "none"
	if len(declarations) > 0 {
		firstDeclaration = checkNamesOracleDescribeNode(declarations[0])
	}
	return fmt.Sprintf(
		"%s|%d|%s|%d|%s|%s",
		checkNamesOracleEncodeName(symbol.Name()),
		uint32(symbol.Flags()),
		checkNamesOracleBool(declarations == nil),
		len(declarations),
		firstDeclaration,
		checkNamesOracleDescribeNode(symbol.ValueDeclaration()),
	)
}

func checkNamesOracleNewSymbol(flags ast.SymbolFlags, name string) *ast.Symbol {
	symbol := ast.NewSymbol()
	symbol.SetFlags(flags)
	symbol.SetName(name)
	return symbol
}

func checkNamesOracleParseAndBind(fileName string, source string, kind core.ScriptKind) *ast.SourceFile {
	file := parser.ParseSourceFile(ast.SourceFileParseOptions{
		FileName: tspath.RootedFilePath(fileName),
		PathKey:  tspath.PathKey(fileName),
	}, source, kind)
	BindSourceFile(file)
	return file
}

func checkNamesOracleFindIdentifier(root *ast.Node, text string, occurrence int) *ast.Node {
	seen := 0
	var found *ast.Node
	var visit func(*ast.Node) bool
	visit = func(node *ast.Node) bool {
		if node.Kind == ast.KindIdentifier && node.Text() == text {
			if seen == occurrence {
				found = node
				return true
			}
			seen++
		}
		return node.ForEachChild(visit)
	}
	root.ForEachChild(visit)
	if found == nil {
		panic(fmt.Sprintf("oracle identifier not found: %s[%d]", text, occurrence))
	}
	return found
}

// RunTSCSCheckNamesOracle emits deterministic observations from the real Go binder
// NameResolver for differential comparison with the C# Checker/NameResolution slice.
func RunTSCSCheckNamesOracle() []string {
	var lines []string
	emit := func(key string, value any) {
		lines = append(lines, fmt.Sprintf("%s\t%v", key, value))
	}

	globalFile := checkNamesOracleParseAndBind("/oracle/globals.ts", checkNamesOracleGlobalsSource, core.ScriptKindTS)
	for _, fixture := range checkNamesOracleFixtures() {
		for queryIndex, query := range fixture.queries {
			prefix := fmt.Sprintf("%s.%d", fixture.key, queryIndex)
			extension := ".ts"
			if fixture.config.scriptKind == core.ScriptKindJS {
				extension = ".js"
			}
			fileName := "/oracle/fixture" + extension
			file := checkNamesOracleParseAndBind(fileName, fixture.source, fixture.config.scriptKind)
			target := checkNamesOracleFindIdentifier(file.AsNode(), query.targetText, query.occurrence)
			resolvedName := query.name
			if resolvedName == "" {
				resolvedName = query.targetText
			}

			globals := ast.NewSymbolTable()
			copyGlobals := func(sourceFile *ast.SourceFile) {
				locals := sourceFile.LocalsContainerData().Locals
				for i := 0; i < locals.Len(); i++ {
					globals.Set(locals.KeyAt(i), locals.SymbolAt(i))
				}
			}
			copyGlobals(globalFile)
			if ast.IsGlobalSourceFile(file.AsNode()) {
				copyGlobals(file)
			}

			options := &core.CompilerOptions{
				Target:                  fixture.config.target,
				UseDefineForClassFields: fixture.config.useDefine,
			}
			if fixture.config.isolated {
				options.IsolatedModules = core.TSTrue
			} else {
				options.IsolatedModules = core.TSFalse
			}
			if fixture.config.verbatim {
				options.VerbatimModuleSyntax = core.TSTrue
			} else {
				options.VerbatimModuleSyntax = core.TSFalse
			}

			refs := make(map[*ast.Symbol]ast.SymbolFlags)
			scopeCache := make(map[*ast.Node]core.Tristate)
			var events []string
			resolver := &NameResolver{
				CompilerOptions: options,
				GetSymbolOfDeclaration: func(node *ast.Node) *ast.Symbol {
					return node.Symbol()
				},
				Globals:         globals,
				ArgumentsSymbol: checkNamesOracleNewSymbol(ast.SymbolFlagsProperty, "arguments"),
				RequireSymbol:   checkNamesOracleNewSymbol(ast.SymbolFlagsProperty, "require"),
				Lookup: func(symbols ast.SymbolTable, name string, meaning ast.SymbolFlags) *ast.Symbol {
					if meaning&ast.SymbolFlagsAll != 0 {
						symbol := symbols.Get(name)
						if symbol != nil && symbol.Flags()&meaning != 0 {
							return symbol
						}
					}
					return nil
				},
				SymbolReferenced: func(symbol *ast.Symbol, meaning ast.SymbolFlags) {
					refs[symbol] |= meaning
				},
				GetRequiresScopeChangeCache: func(node *ast.Node) core.Tristate {
					return scopeCache[node]
				},
				SetRequiresScopeChangeCache: func(node *ast.Node, value core.Tristate) {
					events = append(events, fmt.Sprintf("scope:%s:%d", checkNamesOracleDescribeNode(node), byte(value)))
					scopeCache[node] = value
				},
			}
			resolver.Error = func(location *ast.Node, message *diagnostics.Message, args ...any) *ast.Diagnostic {
				formattedArgs := make([]string, len(args))
				for i, arg := range args {
					formattedArgs[i] = fmt.Sprintf("%v", arg)
				}
				events = append(events, fmt.Sprintf("error:%d:%s", message.Code(), strings.Join(formattedArgs, ",")))
				return nil
			}
			resolver.OnPropertyWithInvalidInitializer = func(location *ast.Node, name string, declaration *ast.Node, result *ast.Symbol) bool {
				events = append(events, fmt.Sprintf("property:%s:%s:%s", name, checkNamesOracleDescribeNode(declaration), checkNamesOracleDescribeSymbol(result)))
				return true
			}
			resolver.OnFailedToResolveSymbol = func(location *ast.Node, name string, meaning ast.SymbolFlags, message *diagnostics.Message) {
				events = append(events, fmt.Sprintf("failed:%s:%d", name, uint32(meaning)))
			}
			resolver.OnSuccessfullyResolvedSymbol = func(location *ast.Node, result *ast.Symbol, meaning ast.SymbolFlags, lastLocation *ast.Node, associated *ast.Node, withinDeferredContext bool) {
				events = append(events, fmt.Sprintf("success:%s:%s:%s", checkNamesOracleDescribeNode(lastLocation), checkNamesOracleDescribeNode(associated), checkNamesOracleBool(withinDeferredContext)))
			}

			unknownSymbol := checkNamesOracleNewSymbol(ast.SymbolFlagsProperty, "unknown")
			resolvedCache := make(map[*ast.Node]*ast.Symbol)
			var resolveNode func(*ast.Node) *ast.Symbol
			resolveNode = func(node *ast.Node) *ast.Symbol {
				if cached, ok := resolvedCache[node]; ok {
					return cached
				}
				var symbol *ast.Symbol
				if !ast.NodeIsMissing(node) {
					symbol = resolver.Resolve(node, node.Text(), ast.SymbolFlagsValue|ast.SymbolFlagsExportValue, nil, !ast.IsWriteOnlyAccess(node), false)
				}
				if symbol == nil {
					symbol = unknownSymbol
				}
				resolvedCache[node] = symbol
				return symbol
			}

			var result *ast.Symbol
			if query.viaResolved {
				first := resolveNode(target)
				second := resolveNode(target)
				emit(prefix+".cached.identity", first == second)
				emit(prefix+".cached.unknown", first == unknownSymbol)
				result = first
			} else {
				var message *diagnostics.Message
				if query.withMessage {
					message = diagnostics.Cannot_find_name_0
				}
				result = resolver.Resolve(target, resolvedName, query.meaning, message, query.isUse, query.excludeGlobals)
			}

			emit(prefix+".target", checkNamesOracleDescribeNode(target))
			emit(prefix+".result", checkNamesOracleDescribeSymbol(result))
			emit(prefix+".refs", uint32(refs[result]))
			emit(prefix+".events", len(events))
			for i, event := range events {
				emit(fmt.Sprintf("%s.event.%d", prefix, i), event)
			}
		}
	}
	return lines
}
