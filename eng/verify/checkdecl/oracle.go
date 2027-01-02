// Source: microsoft/TypeScript v7.1.2 (commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7).
// Upstream files: .reference/TypeScript/tsc/internal/checker/checker.go,
// grammarchecks.go, relater.go, parser/parser.go, and binder/binder.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: temporary checker-package overlay used by
// CheckDeclVerifier to invoke the locked Go variable-declaration checker on real
// parsed and bound source files.

package checker

import (
	"fmt"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/binder"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/evaluator"
	"github.com/microsoft/TypeScript/tsc/internal/jsnum"
	"github.com/microsoft/TypeScript/tsc/internal/parser"
)

type checkDeclOracleFixture struct {
	key    string
	source string
}

var checkDeclOracleFixtures = []checkDeclOracleFixture{
	{"annotation.string", "let x: string;"},
	{"annotation.number", "let x: number;"},
	{"annotation.boolean", "let x: boolean;"},
	{"annotation.any", "let x: any;"},
	{"annotation.unknown", "let x: unknown;"},
	{"annotation.never", "let x: never;"},
	{"annotation.void", "let x: void;"},
	{"annotation.null", "let x: null;"},
	{"annotation.undefined", "let x: undefined;"},
	{"annotation.bigint", "let x: bigint;"},
	{"annotation.symbol", "let x: symbol;"},
	{"annotation.object", "let x: object;"},
	{"annotation.literalString", `let x: "hello";`},
	{"annotation.literalNumber", "let x: 42;"},
	{"annotation.negativeNumber", "let x: -42;"},
	{"annotation.literalBoolean", "let x: true;"},
	{"annotation.union", "let x: string | number | false;"},
	{"annotation.intersection", `let x: string & "a";`},
	{"annotation.parenthesized", "let x: (string | number);"},
	{"annotation.ambient", "declare const x: string | number;"},
	{"annotation.definite", "let x!: string;"},
	{"initializer.string", `let x: string = "hello";`},
	{"initializer.identifier", "let x: string = undefined;"},
	{"initializer.stringLiteral", `let x: "hello" = "hello";`},
	{"initializer.stringLiteralMismatch", `let x: "hello" = "world";`},
	{"initializer.number", "let x: number = 1;"},
	{"initializer.decimal", "let x: number = 1.5;"},
	{"initializer.negativeNumber", "let x: number = -1;"},
	{"initializer.positiveNumber", "let x: number = +1;"},
	{"initializer.numericMismatch", `let x: number = "1";`},
	{"initializer.bigint", "let x: bigint = 1n;"},
	{"initializer.negativeBigintHex", "let x: bigint = -0x10n;"},
	{"initializer.bigintMismatch", "let x: bigint = 1;"},
	{"initializer.booleanTrue", "let x: boolean = true;"},
	{"initializer.booleanFalse", "let x: boolean = false;"},
	{"initializer.booleanMismatch", "let x: boolean = 1;"},
	{"initializer.unionNumber", "let x: string | number = 1;"},
	{"initializer.unionString", `let x: string | number = "a";`},
	{"initializer.unionMismatch", "let x: string | number = true;"},
	{"initializer.unknown", `let x: unknown = "x";`},
	{"initializer.any", "let x: any = 1;"},
	{"initializer.neverMismatch", "let x: never = 1;"},
	{"initializer.literalUnionMatch", `let x: "a" | "b" = "a";`},
	{"initializer.literalUnionMismatch", `let x: "a" | "b" = "c";`},
	{"initializer.mixedLiteralMismatch", `let x: 1 | "a" | true | null = false;`},
	{"initializer.nullToNumber", "let x: number = null;"},
	{"initializer.nullToNull", "let x: null = null;"},
	{"initializer.parenthesized", "let x: number = (1);"},
	{"initializer.templateLiteral", "let x: \"hi\" = `hi`;"},
	{"initializer.const", `const x: string = "value";`},
	{"initializer.exported", "export let x: number = 1;"},
	{"initializer.multi", `let x: string = "a", y: number = 2;`},
	{"initializer.intersectionMatch", `let x: string & "a" = "a";`},
	{"initializer.nullToSymbol", "let x: symbol = null;"},
	{"initializer.nullToObject", "let x: object = null;"},
	{"initializer.unicodeMismatch", "/*中文😀*/ let x: number = \"é\";"},
	{"initializer.unresolvedCall", "let x: string = make();"},
	{"bindingPattern", "let { x }: any = null;"},
	{"infer.let.string", `let x = "hello";`},
	{"infer.const.string", `const x = "hello";`},
	{"infer.let.stringEscapes", `let x = "a\n";`},
	{"infer.let.number", "let x = 1;"},
	{"infer.const.number", "const x = 1;"},
	{"infer.let.decimal", "let x = 1.5;"},
	{"infer.let.negativeNumber", "let x = -1;"},
	{"infer.const.negativeNumber", "const x = -1;"},
	{"infer.let.positiveNumber", "let x = +1;"},
	{"infer.let.bigint", "let x = 1n;"},
	{"infer.const.bigint", "const x = 1n;"},
	{"infer.let.negativeBigintHex", "let x = -0x10n;"},
	{"infer.const.negativeBigintHex", "const x = -0x10n;"},
	{"infer.let.booleanTrue", "let x = true;"},
	{"infer.const.booleanTrue", "const x = true;"},
	{"infer.let.booleanFalse", "let x = false;"},
	{"infer.const.booleanFalse", "const x = false;"},
	{"infer.let.parenthesized", "let x = (1);"},
	{"infer.const.parenthesized", "const x = (1);"},
	{"infer.let.templateNoSub", "let x = `hello`;"},
	{"infer.const.templateNoSub", "const x = `hello`;"},
	{"infer.let.templateExpression", "let x = `hello${1}`;"},
	{"infer.const.templateExpression", "const x = `hello${1}`;"},
	{"infer.let.conditionalUnion", `let x = true ? "a" : "b";`},
	{"infer.const.conditionalUnion", `const x = true ? "a" : "b";`},
	{"infer.let.numericConditionalUnion", "let x = true ? 1 : 2;"},
	{"infer.let.null", "let x = null;"},
	{"infer.const.null", "const x = null;"},
	{"infer.let.multiple", `let a = "x", b = 1;`},
	{"infer.exported.let", `export let x = "a";`},
	{"typeReference.missing", "let x: Missing;"},
	{"typeReference.interface", "interface Box { value: string; } let x: Box;"},
	{"typeReference.genericInterface", "interface Box<T> { value: T; } let x: Box<number>;"},
	{"typeReference.genericInterfaceMissing", "interface Box<T> { value: T; } let x: Box;"},
	{"typeReference.genericInterfaceTooMany", "interface Box<T> { value: T; } let x: Box<string, number>;"},
	{"typeReference.genericInterfaceRequiredMissing", "interface Pair<T, U> { first: T; second: U; } let x: Pair<string>;"},
	{"typeReference.genericInterfaceOptionalMissing", "interface Pair<T, U = T> { first: T; second: U; } let x: Pair;"},
	{"typeReference.genericInterfaceOptionalTooMany", "interface Pair<T, U = T> { first: T; second: U; } let x: Pair<string, number, boolean>;"},
	{"typeReference.genericInterfaceDefault", "interface Box<T = string> { value: T; } let x: Box;"},
	{"typeReference.genericInterfaceDefaultPartial", "interface Pair<T, U = T> { first: T; second: U; } let x: Pair<number>;"},
	{"typeReference.genericAlias", "type Id<T> = T; let x: Id<number>;"},
	{"typeReference.typeParameter", "function f<T>(p: T) { let y: T; }"},
	{"typeReference.nonGenericArgs", "interface Box { value: string; } let x: Box<number>;"},
	{"typeReference.constraintPass", `interface Box<T extends string> { value: T; } let x: Box<"a">;`},
	{"typeReference.constraintFail", "interface Box<T extends string> { value: T; } let x: Box<number>;"},
	{"typeReference.nestedMissing", "interface Box<T> { value: T; } let x: Box<Missing>;"},
	{"typeReference.class", "class Box {} let x: Box;"},
	{"typeReference.qualified", "namespace N { export interface Box {} } let x: N.Box;"},
	{"typeReference.deprecatedInterface", "/** @deprecated 旧接口 */ interface Old { value: string; } let x: Old;"},
	{"typeReference.deprecatedAlias", "/** @deprecated */ type Old = string; let x: Old;"},
	{"typeReference.deprecatedQualified", "namespace N { /** @deprecated */ export interface Old { value: string; } } let x: N.Old;"},
	{"typeReference.deprecatedWithArgs", "/** @deprecated */ interface Old<T> { value: T; } let x: Old<string>;"},
	{"typeReference.nonDeprecatedJsdoc", "/** docs */ interface Plain { value: string; } let x: Plain;"},
	{"array.string", "let x: string[];"},
	{"array.missing", "let x: Missing[];"},
	{"tuple.mixed", "let x: [string, number];"},
	{"tuple.missing", "let x: [string, Missing];"},
	{"tuple.ordering", "let x: [first?: string, second: number];"},
	{"tuple.readonly", "let x: readonly [string, number];"},
	{"namedTuple.simple", "let x: [first: string, second?: number];"},
	{"object.typeLiteral", "let x: { value: string };"},
	{"object.typeLiteralOptional", "let x: { value?: number };"},
	{"object.typeLiteralMissing", "let x: { value: Missing };"},
	{"function.simple", "let x: (value: string) => number;"},
	{"function.optionalParameter", "let x: (value?: string) => number;"},
	{"function.missingParameter", "let x: (value: Missing) => number;"},
	{"function.missingReturn", "let x: (value: string) => Missing;"},
	{"function.generic", "let x: <T>(value: T) => T;"},
	{"function.constructor", "interface Box { value: string; } let x: new (value: string) => Box;"},
	{"typeQuery.value", "const value = 1; let x: typeof value;"},
	{"typeQuery.missing", "let x: typeof missing;"},
	{"typeOperator.readonlyInvalid", "let x: readonly string;"},
	{"typeOperator.uniqueLet", "let x: unique symbol;"},
	{"typeOperator.uniqueDeclareConst", "declare const x: unique symbol;"},
	{"typeOperator.uniqueParenthesized", "declare const x: (unique symbol);"},
	{"typeOperator.uniqueMultiple", "declare const a: unique symbol; declare const b: unique symbol;"},
	{"typeOperator.uniqueInvalidOperand", "declare const x: unique string;"},
	{"indexedAccess.property", `interface Box { value: string; } let x: Box["value"];`},
	{"indexedAccess.typeLiteral", `let x: { value: string }["value"];`},
	{"indexedAccess.array", "let x: string[][number];"},
	{"indexedAccess.missingProperty", `let x: { value: string }["missing"];`},
	{"indexedAccess.missingObject", `let x: Missing["value"];`},
	{"indexedAccess.numberIndex", "interface Dict { [key: string]: number; } let x: Dict[1];"},
	{"indexedAccess.chained", `let x: { a: { b: number } }["a"]["b"];`},
	{"conditional.trueBranch", "let x: string extends string ? number : boolean;"},
	{"conditional.falseBranch", "let x: string extends number ? number : boolean;"},
	{"conditional.unionCheck", "let x: (string | number) extends string ? true : false;"},
	{"conditional.nested", `let x: true extends true ? (1 extends 1 ? "yes" : "no") : "no";`},
	{"conditional.missingExtends", "let x: string extends Missing ? true : false;"},
	{"conditional.genericAlias", `type IsString<T> = T extends string ? "yes" : "no"; let x: IsString<"a">;`},
	{"mapped.literalKey", `let x: { [K in "a"]: string };`},
	{"mapped.unionKey", `let x: { [K in "a" | "b"]: number };`},
	{"mapped.numberKey", "let x: { [K in number]: string };"},
	{"mapped.invalidKey", "let x: { [K in boolean]: string };"},
	{"mapped.readonlyOptional", `let x: { readonly [K in "a"]?: string };`},
	{"mapped.nameType", `let x: { [K in "a" as "b"]: string };`},
	{"mapped.invalidNameType", `let x: { [K in "a" as boolean]: string };`},
	{"mapped.keyofConstraint", "let x: { [K in keyof { a: string }]: number };"},
	{"mapped.grammarMember", `let x: { [K in "a"]: string; extra: string };`},
	{"valid-template-literal-type", "let x: `a${string}`;"},
	{"invalid-template-literal-type", "let x: `a${symbol}`;"},
	{"infer.invalidPosition", "let x: infer U;"},
}

var checkDeclOracleNoImplicitAnyFixtures = []checkDeclOracleFixture{
	{"noImplicitAny.let.number", "let x = 1;"},
	{"noImplicitAny.let.string", `let x = "hello";`},
	{"noImplicitAny.const.number", "const x = 1;"},
	{"noImplicitAny.const.string", `const x = "a";`},
	{"noImplicitAny.let.boolean", "let x = true;"},
	{"noImplicitAny.const.template", "const x = `v${1}`;"},
	{"noImplicitAny.let.conditional", `let x = true ? "a" : "b";`},
	{"noImplicitAny.const.null", "const x = null;"},
	{"noImplicitAny.let.multiple", `let x = 1, y = "a";`},
	{"noImplicitAny.annotated", `let x: string = "a";`},
	{"noImplicitAny.exported", `export let x = "a";`},
	{"noImplicitAny.mappedMissingType", `let x: { [K in "a"] };`},
}

// Embedding Program supplies the full method set while only the calls reached by
// this primitive declaration slice are implemented.
type checkDeclOracleProgram struct {
	Program
}

func (p *checkDeclOracleProgram) GetEmitModuleFormatOfFile(sourceFile ast.HasFileName) core.ModuleKind {
	return core.ModuleKindESNext
}

func (p *checkDeclOracleProgram) Options() *core.CompilerOptions {
	return &core.CompilerOptions{}
}

func initializeCheckDeclOracle(c *Checker, strictNullChecks bool, noImplicitAny bool) {
	c.strictNullChecks = strictNullChecks
	c.exactOptionalPropertyTypes = false
	c.noImplicitAny = noImplicitAny
	c.useUnknownInCatchVariables = false
	c.languageVersion = core.ScriptTargetESNext
	c.moduleKind = core.ModuleKindESNext
	c.program = &checkDeclOracleProgram{}
	c.compilerOptions = c.program.Options()
	// checkCollisionWithRequireExportsInGeneratedCode calls the program before
	// testing the identifier; ES-next format makes that branch a no-op.
	c.languageVersion = core.ScriptTargetESNext
	c.getGlobalESSymbolConstructorTypeSymbolOrNil = func() *ast.Symbol { return nil }
	c.globals = ast.NewSymbolTable()
	c.undefinedSymbol = c.newSymbol(ast.SymbolFlagsProperty, "undefined")
	c.argumentsSymbol = c.newSymbol(ast.SymbolFlagsProperty, "arguments")
	c.requireSymbol = c.newSymbol(ast.SymbolFlagsProperty, "require")
	c.unknownSymbol = c.newSymbol(ast.SymbolFlagsProperty, "unknown")
	c.resolveName = c.createNameResolver().Resolve

	c.stringLiteralTypes = make(map[string]*Type)
	c.numberLiteralTypes = make(map[jsnum.Number]*Type)
	c.bigintLiteralTypes = make(map[jsnum.PseudoBigInt]*Type)
	c.enumLiteralTypes = make(map[EnumLiteralKey]*Type)
	c.enumNaNLiteralTypes = make(map[*ast.Symbol]*Type)
	c.uniqueESSymbolTypes = make(map[*ast.Symbol]*Type)
	c.unionTypes = make(map[CacheHashKey]*Type)
	c.unionOfUnionTypes = make(map[UnionOfUnionKey]*Type)
	c.intersectionTypes = make(map[CacheHashKey]*Type)
	c.subtypeReductionCache = make(map[CacheHashKey][]*Type)
	c.cachedTypes = make(map[CachedTypeKey]*Type)
	c.propertiesTypes = make(map[PropertiesTypesKey]*Type)
	c.indexedAccessTypes = make(map[CacheHashKey]*Type)
	c.stringMappingTypes = make(map[StringMappingKey]*Type)
	c.substitutionTypes = make(map[SubstitutionTypeKey]*Type)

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
	c.stringNumberSymbolType = c.getUnionType([]*Type{c.stringType, c.numberType, c.esSymbolType})
	c.stringOrNumberType = c.getUnionType([]*Type{c.stringType, c.numberType})
	// The supported slice has no distinct constraint-marker types. Reuse existing
	// singletons so unconstrained type parameters preserve absence/cycle semantics
	// without shifting the checker type-ID sequence.
	c.noConstraintType = c.unknownType
	c.circularConstraintType = c.errorType
	c.resolvingDefaultType = c.intrinsicMarkerType

	// Match Checker.InitializeExpressionTypes allocation order.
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
	c.tupleTypes = make(map[CacheHashKey]*Type)
	c.errorTypes = make(map[CacheHashKey]*Type)
	c.emptyGenericType = c.newObjectType(ObjectFlagsAnonymous, nil)
	c.emptyObjectType = c.newAnonymousType(nil, nil, nil, nil, nil)
	c.globalArrayType = c.newObjectType(ObjectFlagsInterface, nil)
	initializeArrayTargetOracle(c, c.globalArrayType)
	c.globalReadonlyArrayType = c.newObjectType(ObjectFlagsInterface, nil)
	initializeArrayTargetOracle(c, c.globalReadonlyArrayType)
	c.anyArrayType = c.createTypeReference(c.globalArrayType, []*Type{c.anyType})
	c.anyReadonlyArrayType = c.createTypeReference(c.globalReadonlyArrayType, []*Type{c.anyType})
	c.globalObjectType = c.emptyObjectType
	c.globalFunctionType = c.emptyObjectType
	c.emptyTypeLiteralType = c.newAnonymousType(
		c.newSymbol(ast.SymbolFlagsTypeLiteral, ast.InternalSymbolNameType),
		nil,
		nil,
		nil,
		nil,
	)

	c.unresolvedSymbols = make(map[string]*ast.Symbol)
	c.globals.Set(c.undefinedSymbol.Name(), c.undefinedSymbol)
	c.valueSymbolLinks.Get(c.undefinedSymbol).resolvedType = c.undefinedWideningType
	c.valueSymbolLinks.Get(c.unknownSymbol).resolvedType = c.errorType
	c.compareSymbols = c.compareSymbolsWorker
	c.compareSymbolChains = c.compareSymbolChainsWorker
	c.resolveNameForSymbolSuggestion = c.createNameResolverForSuggestion().Resolve

	c.globalStringType = c.anyType
	c.globalNumberType = c.anyType
	c.globalBooleanType = c.anyType
	c.getGlobalESSymbolType = func() *Type { return c.anyType }
	c.getGlobalBigIntType = func() *Type { return c.anyType }
	c.getGlobalPromiseType = func() *Type { return nil }
	c.getGlobalPromiseTypeChecked = func() *Type { return nil }
	c.getGlobalPromiseLikeType = func() *Type { return nil }
	c.getGlobalIterableType = func() *Type { return nil }
	c.getGlobalIterableIteratorType = func() *Type { return nil }
	c.getGlobalAsyncIterableType = func() *Type { return nil }
	c.getGlobalAsyncIterableIteratorType = func() *Type { return nil }
	c.getGlobalNonNullableTypeAliasOrNil = func() *ast.Symbol { return nil }
	c.evaluate = evaluator.NewEvaluator(c.evaluateEntity, ast.OEKParentheses)
	c.compareTypesAssignable = c.compareTypesAssignableWorker
	c.couldContainTypeVariables = c.couldContainTypeVariablesWorker
	c.isPrimitiveOrObjectOrEmptyType = func(t *Type) bool {
		return t.flags&(TypeFlagsPrimitive|TypeFlagsNonPrimitive) != 0 || c.IsEmptyAnonymousObjectType(t)
	}
	c.isStringIndexSignatureOnlyType = c.isStringIndexSignatureOnlyTypeWorker

	c.subtypeRelation = &Relation{}
	c.strictSubtypeRelation = &Relation{}
	c.assignableRelation = &Relation{}
	c.comparableRelation = &Relation{}
	c.identityRelation = &Relation{}
	c.noTypePredicate = &TypePredicate{
		kind:           TypePredicateKindIdentifier,
		parameterIndex: 0,
		parameterName:  "<<unresolved>>",
		t:              c.anyType,
	}
	c.anySignature = c.newSignature(SignatureFlagsNone, nil, nil, nil, nil, c.anyType, nil, 0)
	c.unknownSignature = c.newSignature(SignatureFlagsNone, nil, nil, nil, nil, c.errorType, nil, 0)
	c.resolvingSignature = c.newSignature(SignatureFlagsNone, nil, nil, nil, nil, c.anyType, nil, 0)
	c.silentNeverSignature = c.newSignature(SignatureFlagsNone, nil, nil, nil, nil, c.silentNeverType, nil, 0)
}

func initializeArrayTargetOracle(c *Checker, target *Type) {
	arrayParameter := c.newTypeParameter(nil)
	arrayThis := c.newTypeParameter(nil)
	arrayThis.AsTypeParameter().isThisType = true
	arrayThis.AsTypeParameter().constraint = target
	data := target.AsInterfaceType()
	data.allTypeParameters = []*Type{arrayParameter, arrayThis}
	data.thisType = arrayThis
	data.instantiations = make(map[CacheHashKey]*Type)
	data.declaredMembersResolved = true
	data.declaredMembers = ast.NewSymbolTable()
	data.declaredIndexInfos = []*IndexInfo{NewIndexInfo(c.numberType, arrayParameter, false, nil)}
	data.baseTypesResolved = true
}

func parseCheckDeclOracleSource(source string) *ast.SourceFile {
	file := parser.ParseSourceFile(ast.SourceFileParseOptions{
		FileName: "/oracle/check-decl.ts",
		PathKey:  "/oracle/check-decl.ts",
	}, source, core.ScriptKindTS)
	binder.BindSourceFile(file)
	return file
}

func collectCheckDeclOracleDeclarations(file *ast.SourceFile) []*ast.Node {
	var declarations []*ast.Node
	var visit func(*ast.Node) bool
	visit = func(node *ast.Node) bool {
		if node.Kind == ast.KindVariableDeclaration {
			declarations = append(declarations, node)
		}
		return node.ForEachChild(visit)
	}
	file.AsNode().ForEachChild(visit)
	return declarations
}

func seedCheckDeclOracleGlobals(c *Checker, file *ast.SourceFile) {
	if file.Locals == nil {
		return
	}

	for name, symbol := range file.Locals.All() {
		if symbol != nil {
			c.globals.Set(name, symbol)
		}
	}
}

// RunTSCSCheckDeclOracle emits deterministic observations for comparison with
// the C# Checker/Declarations slice.
func RunTSCSCheckDeclOracle() ([]string, error) {
	var lines []string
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

	emitType := func(prefix string, t *Type) {
		emit(prefix+".id", uint32(t.id))
		emit(prefix+".flags", uint32(t.flags))
		emit(prefix+".objectFlags", uint32(t.objectFlags))
		emit(prefix+".kind", uint8(t.kind))
		switch t.kind {
		case typeKindIntrinsic:
			emit(prefix+".name", t.AsIntrinsicType().IntrinsicName())
		case typeKindLiteral:
			emit(prefix+".value", t.AsLiteralType().String())
		case typeKindUniqueESSymbol:
			symbol := t.Symbol()
			emitBool(prefix+".symbol.present", symbol != nil)
			symbolName := ""
			if symbol != nil {
				symbolName = symbol.Name()
			}
			emit(prefix+".symbol.name", symbolName)
			nameValid := false
			if symbol != nil {
				expectedName := fmt.Sprintf(
					"%s@%s@%d",
					ast.InternalSymbolNamePrefix,
					symbol.Name(),
					uint64(ast.GetSymbolId(symbol)),
				)
				nameValid = t.AsUniqueESSymbolType().Name() == expectedName
			}
			emitBool(prefix+".name.valid", nameValid)
		case typeKindTemplateLiteral:
			template := t.AsTemplateLiteralType()
			emit(prefix+".texts.length", len(template.texts))
			for index, text := range template.texts {
				emit(fmt.Sprintf("%s.text.%d", prefix, index), text)
			}
			emit(prefix+".types.length", len(template.types))
			for index, typ := range template.types {
				emit(fmt.Sprintf("%s.types.%d.id", prefix, index), uint32(typ.id))
				emit(fmt.Sprintf("%s.types.%d.flags", prefix, index), uint32(typ.flags))
			}
		case typeKindUnion, typeKindIntersection:
			emitBool(prefix+".aliasNull", t.alias == nil)
			constituents := t.Types()
			emit(prefix+".length", len(constituents))
			for index, constituent := range constituents {
				emit(fmt.Sprintf("%s.%d.id", prefix, index), uint32(constituent.id))
				emit(fmt.Sprintf("%s.%d.flags", prefix, index), uint32(constituent.flags))
			}
		}
	}

	runFixture := func(fixture checkDeclOracleFixture, modeName string, strict bool, noImplicitAny bool) {
		file := parseCheckDeclOracleSource(fixture.source)
		declarations := collectCheckDeclOracleDeclarations(file)
		prefix := fixture.key + "." + modeName
		c := &Checker{}
		initializeCheckDeclOracle(c, strict, noImplicitAny)
		seedCheckDeclOracleGlobals(c, file)
		emit(prefix+".baseCount", c.TypeCount)

		for _, declaration := range declarations {
			c.checkVariableDeclaration(declaration)
		}

		emit(prefix+".count", c.TypeCount)
		emit(prefix+".assignable.size", c.assignableRelation.size())
		emit(prefix+".reliability", uint32(c.reliabilityFlags))
		failures := 0
		var otherDiagnostics []*ast.Diagnostic
		for _, diagnostic := range c.diagnostics.GetDiagnostics() {
			if diagnostic.Code() == 2322 {
				failures++
			} else {
				otherDiagnostics = append(otherDiagnostics, diagnostic)
			}
		}
		emit(prefix+".failures", failures)
		emit(prefix+".otherDiagnostics", len(otherDiagnostics))
		for index, diagnostic := range otherDiagnostics {
			diagnosticPrefix := fmt.Sprintf("%s.diagnostic.%d", prefix, index)
			emit(diagnosticPrefix+".code", int(diagnostic.Code()))
			emit(diagnosticPrefix+".category", int(diagnostic.Category()))
			emit(diagnosticPrefix+".pos", diagnostic.Pos())
			emit(diagnosticPrefix+".end", diagnostic.End())
			emit(diagnosticPrefix+".message", diagnostic.String())
			related := diagnostic.RelatedInformation()
			emit(diagnosticPrefix+".related.count", len(related))
			for relatedIndex, item := range related {
				relatedPrefix := fmt.Sprintf("%s.related.%d", diagnosticPrefix, relatedIndex)
				emit(relatedPrefix+".code", int(item.Code()))
				emit(relatedPrefix+".category", int(item.Category()))
				emit(relatedPrefix+".pos", item.Pos())
				emit(relatedPrefix+".end", item.End())
				emit(relatedPrefix+".message", item.String())
			}
		}

		suggestions := c.suggestionDiagnostics.GetDiagnostics()
		emit(prefix+".suggestions", len(suggestions))
		for index, suggestion := range suggestions {
			suggestionPrefix := fmt.Sprintf("%s.suggestion.%d", prefix, index)
			emit(suggestionPrefix+".code", int(suggestion.Code()))
			emit(suggestionPrefix+".category", int(suggestion.Category()))
			emit(suggestionPrefix+".pos", suggestion.Pos())
			emit(suggestionPrefix+".end", suggestion.End())
			emit(suggestionPrefix+".message", suggestion.String())
			related := suggestion.RelatedInformation()
			emit(suggestionPrefix+".related.count", len(related))
			for relatedIndex, item := range related {
				relatedPrefix := fmt.Sprintf("%s.related.%d", suggestionPrefix, relatedIndex)
				emit(relatedPrefix+".code", int(item.Code()))
				emit(relatedPrefix+".category", int(item.Category()))
				emit(relatedPrefix+".pos", item.Pos())
				emit(relatedPrefix+".end", item.End())
				emit(relatedPrefix+".message", item.String())
			}
		}

		for index, declaration := range declarations {
			dp := fmt.Sprintf("%s.decl.%d", prefix, index)
			emit(dp+".pos", declaration.Pos())
			emit(dp+".end", declaration.End())

			symbol := declaration.Symbol()
			emitBool(dp+".symbol.present", symbol != nil)
			if symbol == nil {
				continue
			}

			countBeforeRead := c.TypeCount
			typ := c.GetTypeOfSymbol(symbol)
			emitType(dp+".type", typ)
			emit(dp+".symbol.readCountDelta", c.TypeCount-countBeforeRead)
			valueLinks := c.valueSymbolLinks.Get(symbol)
			emitBool(dp+".valueLink.identity", valueLinks.resolvedType == typ)
			countBeforeRepeat := c.TypeCount
			repeated := c.GetTypeOfSymbol(symbol)
			emitBool(dp+".symbol.repeat.identity", repeated == typ)
			emit(dp+".symbol.repeat.countDelta", c.TypeCount-countBeforeRepeat)

			typeNode := declaration.Type()
			emitBool(dp+".typeNode.present", typeNode != nil)
			var typeLinks *TypeNodeLinks
			if typeNode != nil {
				typeLinks = c.typeNodeLinks.TryGet(typeNode)
			}
			emitBool(dp+".typeNode.cached", typeLinks != nil && typeLinks.resolvedType != nil)
			emitBool(dp+".typeNode.identity", typeLinks != nil && typeLinks.resolvedType == typ)

			initializer := declaration.Initializer()
			emitBool(dp+".initializer.present", initializer != nil)
			if initializer != nil {
				emit(dp+".initializer.pos", initializer.Pos())
				emit(dp+".initializer.end", initializer.End())
			}

			var expressionLinks *TypeNodeLinks
			if initializer != nil {
				expressionLinks = c.typeNodeLinks.TryGet(initializer)
			}
			emitBool(dp+".initializer.cached", expressionLinks != nil && expressionLinks.resolvedType != nil)
			if expressionLinks != nil && expressionLinks.resolvedType != nil {
				emitType(dp+".initializer.type", expressionLinks.resolvedType)
			}
		}
	}

	for _, fixture := range checkDeclOracleFixtures {
		runFixture(fixture, "strict", true, false)
		runFixture(fixture, "loose", false, false)
	}
	for _, fixture := range checkDeclOracleNoImplicitAnyFixtures {
		runFixture(fixture, "strictNoImplicitAny", true, true)
	}

	return lines, nil
}
