// Source: microsoft/TypeScript v7.1.2, commit 715a8bf8d11b6ffac48be74167ea8caefa09e7a7,
// .reference/TypeScript/tsc/internal/checker/checker.go, grammarchecks.go,
// types.go, and parser/parser.go.
// Copyright (c) Microsoft Corporation. Licensed under the Apache License, Version 2.0.
// Apache-2.0 modifications: offline oracle hook compiled only into a temporary
// overlay of the pinned upstream checker package. It binds real parsed files and
// invokes the production interface and type-alias declaration checks for C#
// differential comparison.

package checker

import (
	"fmt"

	"github.com/microsoft/TypeScript/tsc/internal/ast"
	"github.com/microsoft/TypeScript/tsc/internal/binder"
	"github.com/microsoft/TypeScript/tsc/internal/core"
	"github.com/microsoft/TypeScript/tsc/internal/diagnostics"
	"github.com/microsoft/TypeScript/tsc/internal/jsnum"
	"github.com/microsoft/TypeScript/tsc/internal/parser"
	"github.com/microsoft/TypeScript/tsc/internal/tspath"
)

type interfaceOracleFixture struct {
	key           string
	source        string
	noImplicitAny bool
}

var interfaceOracleFixtures = []interfaceOracleFixture{
	{"interface.empty", "interface I {}", false},
	{"interface.property", "interface I { x: string; }", false},
	{"interface.optionalProperty", "interface I { x?: string; }", false},
	{"interface.literalUnion", `interface I { x: "a" | 1; }`, false},
	{"interface.unionIntersection", `interface I { a: string | number; b: string & "x"; }`, false},
	{"interface.method", "interface I { m(x: number): string; }", false},
	{"interface.functionAndLiteralMembers", "interface I { f: (x: string) => number; obj: { a: boolean; }; }", false},
	{"interface.signatures", "interface I { (x: string): number; new (x: string): I; [key: string]: number; x: number; }", false},
	{"interface.generic", "interface Box<T> { value: T; }", false},
	{"interface.genericConstraint", "interface Box<T extends string> { value: T; }", false},
	{"interface.genericDefault", "interface Box<T = string> { value: T; }", false},
	{"interface.restArray", "interface I { f(...args: number[]): void; }", false},
	{"interface.restReadonlyArray", "interface I { f(...args: readonly number[]): void; }", false},
	{"interface.restTuple", "interface I { f(...args: [number, string]): void; }", false},
	{"interface.restInvalidPrimitive", "interface I { f(...args: number): void; }", false},
	{"interface.partialDefaultValid", `interface Box<T extends string = "x", U extends T = T> { first: T; second: U; } type B = Box<"y">;`, false},
	{"interface.partialDefaultConstraintFailure", `interface Box<T extends string = "x", U extends T = T> { first: T; second: U; } type B = Box<1>;`, false},
	{"interface.defaultDependentValid", `interface Pair<T extends string = "x", U extends T = T> { first: T; second: U; } type P = Pair;`, false},
	{"interface.extendsSingle", "interface A { x: string; } interface B extends A { y: number; }", false},
	{"interface.extendsMultiple", "interface A { x: string; } interface B { y: number; } interface C extends A, B {}", false},
	{"interface.inheritedIdentical", "interface A { x: string; } interface B { x: string; } interface C extends A, B {}", false},
	{"interface.extendsConflictingProperties", "interface A { x: string; } interface B { x: number; } interface C extends A, B {}", false},
	{"interface.overrideSame", "interface A { x: string; } interface B extends A { x: string; y: number; }", false},
	{"interface.merge", "interface I { x: string; } interface I { y: number; }", false},
	{"interface.mergeIdenticalGeneric", "interface I<T> { x: T; } interface I<T> { y: T; }", false},
	{"interface.mergeGenericMismatch", "interface I<T> {} interface I<U> {}", false},
	{"interface.mergeExportedLocal", "export interface I { x: string; } interface I { y: number; }", false},
	{"interface.mergeDefaultExportedLocal", "export default interface I { x: string; } interface I { y: number; }", false},
	{"interface.reservedName", "interface string {}", false},
	{"interface.duplicateProperty", "interface I { x: string; x: number; }", false},
	{"interface.duplicateIndex", "interface I { [key: string]: number; [key: string]: string; }", false},
	{"interface.indexMismatch", "interface I { [key: string]: number; x: string; }", false},
	{"interface.grammarImplements", "interface I implements A {}", false},
	{"interface.grammarDuplicateExtends", "interface I extends A {} extends B {}", false},
	{"interface.noImplicitAny", "interface I { (); new (); }", true},
	{"alias.primitives", "type A = string; type B = number; type C = boolean;", false},
	{"alias.literal", `type A = "x"; type B = 42; type C = true;`, false},
	{"alias.parenthesized", "type A = (string);", false},
	{"alias.unionIntersection", `type A = string | number; type B = string & "x";`, false},
	{"alias.genericUnion", "type Maybe<T> = T | string;", false},
	{"alias.typeLiteralProperties", "type T = { x: string; y?: number; readonly z: boolean; };", false},
	{"alias.typeLiteralJSDoc", "type T = { /** docs */ x: string; };", false},
	{"alias.typeLiteralSignatures", "type T = { run(x: number): string; (x: string): number; new (x: boolean): { ok: boolean }; };", false},
	{"alias.typeLiteralIndex", "type T = { [key: string]: number; count: number; };", false},
	{"alias.typeLiteralIndexMismatch", "type T = { [key: string]: number; name: string; };", false},
	{"alias.functionType", "type Fn = (x: number, y?: string) => boolean;", false},
	{"alias.functionRestInvalid", "type F = (...args: string) => void;", false},
	{"alias.genericFunctionType", "type Fn<T extends string> = (x: T) => T;", false},
	{"alias.constructorType", "type Ctor = new (x: string) => { ok: boolean };", false},
	{"alias.conditionalConcrete", "type C = string extends string ? number : boolean;", false},
	{"alias.conditionalGeneric", "type IsString<T> = T extends string ? true : false;", false},
	{"alias.conditionalEmptyTypeLiteral", "type ResolveProps<E> = {} extends E ? {} : { value: E };", false},
	{"alias.nestedInstantiation", `type IsString<T> = T extends string ? true : false; type R = IsString<"x" | number>;`, false},
	{"alias.inferInvalid", "type Bad = infer T;", false},
	{"alias.inferInConditional", "type Element<T> = T extends { value: infer U } ? U : never;", false},
	{"alias.inferConstrainedArgument", "interface Box<T extends string> { value: T; } type Read<T> = T extends Box<infer U> ? U : never;", false},
	{"alias.keyOfInterface", "interface I { x: string; y: number; } type K = keyof I;", false},
	{"alias.keyOfTypeLiteral", "type K = keyof { x: string; y: number; };", false},
	{"alias.indexedAccessValid", `interface I { x: string; y: number; } type V = I["x"];`, false},
	{"alias.indexedAccessInvalid", `interface I { x: string; y: number; } type V = I["missing"];`, false},
	{"alias.uniqueSymbolProperty", "type T = { readonly id: unique symbol; };", false},
	{"alias.uniqueSymbolInvalid", "type U = unique symbol;", false},
	{"interface.uniqueSymbolProperty", "interface I { readonly id: unique symbol; }", false},
	{"interface.uniqueSymbolMissingReadonly", "interface I { id: unique symbol; }", false},
	{"alias.named", "interface I { x: string; } type A = I;", false},
	{"alias.generic", "type Id<T> = T;", false},
	{"alias.genericConstraintDefault", `type Id<T extends string = "x"> = T;`, false},
	{"alias.genericConstraintDefaultMismatch", "type Id<T extends string = number> = T;", false},
	{"alias.partialGenericDefault", `interface Box<T extends string = "x", U extends T = T> { value: U; } type A<U extends string = "y"> = Box<U>; type B = A;`, false},
	{"alias.nestedGenericInstantiation", `type IsString<T> = T extends string ? true : false; type R = IsString<"x" | number>;`, false},
	{"alias.requiredAfterOptional", "type A<T = string, U> = T;", false},
	{"alias.defaultForwardReference", "type A<T = U, U = string> = T;", false},
	{"alias.duplicateTypeParam", "type A<T, T> = T;", false},
	{"alias.reservedName", "type string = number;", false},
	{"alias.intrinsicAllowedMapping", "type Uppercase<S extends string> = intrinsic;", false},
	{"alias.intrinsicAllowedBuiltin", "type BuiltinIteratorReturn = intrinsic;", false},
	{"alias.intrinsicInvalid", "type NotIntrinsic = intrinsic;", false},
	{"alias.mergeExportedLocal", "type A = string; export type A = number;", false},
	{"alias.circular", "type A = A;", false},
	{"alias.forward", "type A = B; type B = string;", false},
	{"alias.arrayNoEagerResolution", "type A = string[];", false},
	// Positive computed-name controls: literal and late-bound methods on a type
	// literal resolve to matching property symbols in Go and C#.
	{"alias.typeLiteralComputedLiteralMethod", "type T = { [\"x\"](): string; };", false},
	{"alias.typeLiteralComputedLateBoundMethod", `declare const key: "x"; type T = { [key](): string; };`, false},
	{"valid-mapped-property", `interface Mapped { value: { [K in "a" | "b"]: K }; }`, false},
	{"invalid-mapped-property", "interface Mapped { value: { [K in boolean]: string }; }", false},
	{"mapped.any-property", "interface Mapped { value: { [K in any]: string }; }", false},
	{"mapped.keyof-property", "interface Mapped<T> { value: { [K in keyof T]: string }; }", false},
	{"mapped.keyof-union-property", `interface Mapped<T> { value: { [K in keyof T | "fixed"]: string }; }`, false},
	{"mapped.indexed-template-property", "interface Mapped<T> { value: { [K in keyof T]: T[K] }; }", false},
	{"mapped.constrained-generic-property", "interface Mapped<T extends string> { value: { [K in T]: number }; }", false},
	{"mapped.remapped-property", `interface Mapped { value: { [K in "a" as "b" | "c"]?: K }; }`, false},
	{"mapped.invalid-remapped-property", `interface Mapped { value: { [K in "a" as boolean]: string }; }`, false},
	{"mapped.grammar-member-property", `interface Mapped { value: { [K in "a"]: string; extra: number }; }`, false},
	{"mapped.missing-template-property", `interface Mapped { value: { [K in "a"] }; }`, true},
	{"alias.mapped-property", `type Mapped = { readonly [K in "a" | "b"]?: K };`, false},
	{"alias.mapped-generic-property", "type Mapped<T> = { [K in keyof T]: T[K] };", false},
	{"alias.mapped-remapped-property", `type Renamed = { [K in "a" | "b" as "renamed"]: K };`, false},
}

// interfaceOracleProgram embeds Program so the full method set is available
// while only the module-format and option queries reached by this slice are
// implemented.
type interfaceOracleProgram struct {
	Program
	options *core.CompilerOptions
}

func (p *interfaceOracleProgram) GetEmitModuleFormatOfFile(ast.HasFileName) core.ModuleKind {
	return core.ModuleKindESNext
}

func (p *interfaceOracleProgram) GetSourceFileMetaData(tspath.PathKey) ast.SourceFileMetaData {
	return ast.SourceFileMetaData{}
}

func (p *interfaceOracleProgram) Options() *core.CompilerOptions {
	return p.options
}

func initializeInterfaceOraclePrimitives(c *Checker) {
	c.stringLiteralTypes = make(map[string]*Type)
	c.numberLiteralTypes = make(map[jsnum.Number]*Type)
	c.bigintLiteralTypes = make(map[jsnum.PseudoBigInt]*Type)
	c.enumLiteralTypes = make(map[EnumLiteralKey]*Type)
	c.enumNaNLiteralTypes = make(map[*ast.Symbol]*Type)
	c.unionTypes = make(map[CacheHashKey]*Type)
	c.unionOfUnionTypes = make(map[UnionOfUnionKey]*Type)
	c.intersectionTypes = make(map[CacheHashKey]*Type)
	c.tupleTypes = make(map[CacheHashKey]*Type)
	c.indexedAccessTypes = make(map[CacheHashKey]*Type)
	c.templateLiteralTypes = make(map[CacheHashKey]*Type)
	c.stringMappingTypes = make(map[StringMappingKey]*Type)
	c.uniqueESSymbolTypes = make(map[*ast.Symbol]*Type)
	c.subtypeReductionCache = make(map[CacheHashKey][]*Type)
	c.propertiesTypes = make(map[PropertiesTypesKey]*Type)
	c.cachedSignatures = make(map[CachedSignatureKey]*Signature)
	c.cachedTypes = make(map[CachedTypeKey]*Type)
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
	c.stringOrNumberType = c.getUnionType([]*Type{c.stringType, c.numberType})
	c.stringNumberSymbolType = c.getUnionType([]*Type{c.stringType, c.numberType, c.esSymbolType})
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
}

func interfaceOracleMakeProperty(c *Checker, name string, t *Type, flags ast.SymbolFlags, checkFlags ast.CheckFlags) *ast.Symbol {
	symbol := c.newSymbolEx(flags, name, checkFlags)
	c.valueSymbolLinks.Get(symbol).resolvedType = t
	return symbol
}

func interfaceOracleNewResolvedObject(c *Checker, properties ...*ast.Symbol) *Type {
	t := c.newObjectType(ObjectFlagsAnonymous, nil)
	var members ast.SymbolTable
	if len(properties) != 0 {
		members = ast.NewSymbolTableWithCapacity(len(properties))
		for _, symbol := range properties {
			members.Set(symbol.Name(), symbol)
		}
	}
	c.setStructuredTypeMembers(t, members, nil, nil, nil)
	return t
}

func newInterfaceOracleChecker(fixture interfaceOracleFixture, file *ast.SourceFile) *Checker {
	options := &core.CompilerOptions{}
	c := &Checker{
		strictNullChecks:           true,
		exactOptionalPropertyTypes: false,
		noImplicitAny:              fixture.noImplicitAny,
		useUnknownInCatchVariables: false,
		languageVersion:            core.ScriptTargetESNext,
		moduleKind:                 core.ModuleKindESNext,
		program:                    &interfaceOracleProgram{options: options},
		compilerOptions:            options,
	}
	c.getGlobalESSymbolConstructorTypeSymbolOrNil = func() *ast.Symbol { return nil }
	initializeInterfaceOraclePrimitives(c)
	c.globals = ast.NewSymbolTable()
	c.errorTypes = make(map[CacheHashKey]*Type)
	c.unresolvedSymbols = make(map[string]*ast.Symbol)
	c.unknownSymbol = c.newSymbol(ast.SymbolFlagsProperty, "unknown")
	c.valueSymbolLinks.Get(c.unknownSymbol).resolvedType = c.errorType
	c.initializeClosures()
	c.compareSymbols = c.compareSymbolsWorker
	c.subtypeRelation = &Relation{}
	c.strictSubtypeRelation = &Relation{}
	c.assignableRelation = &Relation{}
	c.comparableRelation = &Relation{}
	c.identityRelation = &Relation{}
	c.enumRelation = make(map[EnumRelationKey]RelationComparisonResult)
	c.memberLayoutCache = make(map[CacheHashKey]*MemberLayout)

	empty := c.newObjectType(ObjectFlagsAnonymous, nil)
	c.setStructuredTypeMembers(empty, nil, nil, nil, nil)
	c.emptyObjectType = empty
	c.emptyTypeLiteralType = c.newAnonymousType(c.newSymbol(ast.SymbolFlagsTypeLiteral, ast.InternalSymbolNameType), nil, nil, nil, nil)
	c.globalObjectType = interfaceOracleNewResolvedObject(c,
		interfaceOracleMakeProperty(c, "toString", c.stringType, ast.SymbolFlagsProperty, ast.CheckFlagsNone))
	c.globalFunctionType = interfaceOracleNewResolvedObject(c,
		interfaceOracleMakeProperty(c, "apply", c.stringType, ast.SymbolFlagsProperty, ast.CheckFlagsNone))
	c.globalCallableFunctionType = interfaceOracleNewResolvedObject(c,
		interfaceOracleMakeProperty(c, "call", c.stringType, ast.SymbolFlagsProperty, ast.CheckFlagsNone))
	c.globalNewableFunctionType = interfaceOracleNewResolvedObject(c,
		interfaceOracleMakeProperty(c, "construct", c.stringType, ast.SymbolFlagsProperty, ast.CheckFlagsNone))
	c.globalStringType = interfaceOracleNewResolvedObject(c)
	c.globalNumberType = interfaceOracleNewResolvedObject(c)
	c.globalBooleanType = interfaceOracleNewResolvedObject(c)
	globalBigIntType := interfaceOracleNewResolvedObject(c)
	globalESSymbolType := interfaceOracleNewResolvedObject(c)
	c.getGlobalBigIntType = func() *Type { return globalBigIntType }
	c.getGlobalESSymbolType = func() *Type { return globalESSymbolType }
	c.globalArrayType = c.newObjectType(ObjectFlagsInterface, c.newSymbol(ast.SymbolFlagsInterface, "Array"))
	interfaceOracleInitializeArrayTarget(c, c.globalArrayType)
	c.globalReadonlyArrayType = c.newObjectType(ObjectFlagsInterface, c.newSymbol(ast.SymbolFlagsInterface, "ReadonlyArray"))
	interfaceOracleInitializeArrayTarget(c, c.globalReadonlyArrayType)
	c.anyArrayType = c.createTypeReference(c.globalArrayType, []*Type{c.anyType})
	c.anyReadonlyArrayType = c.createTypeReference(c.globalReadonlyArrayType, []*Type{c.anyType})
	c.anyBaseTypeIndexInfo = NewIndexInfo(c.unknownType, c.anyType, false, nil)

	resolver := c.createNameResolver()
	resolver.OnFailedToResolveSymbol = func(location *ast.Node, name string, meaning ast.SymbolFlags, message *diagnostics.Message) {
		_ = meaning
		if location != nil && message != nil {
			c.error(location, message, name)
		}
	}
	resolver.OnSuccessfullyResolvedSymbol = nil
	c.resolveName = resolver.Resolve
	if file != nil && !ast.IsExternalOrCommonJSModule(file) && file.Locals != nil {
		for _, symbol := range file.Locals.All() {
			c.mergeGlobalSymbol(symbol)
		}
	}
	return c
}

func interfaceOracleInitializeArrayTarget(c *Checker, target *Type) {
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

func parseAndBindInterfaceOracleSource(source string) *ast.SourceFile {
	file := parser.ParseSourceFile(ast.SourceFileParseOptions{
		FileName: "/oracle/check-interface.ts",
		PathKey:  "/oracle/check-interface.ts",
	}, source, core.ScriptKindTS)
	binder.BindSourceFile(file)
	return file
}

func emitInterfaceOracleTypeShape(
	emit func(string, any),
	c *Checker,
	prefix string,
	t *Type,
	declarationSymbol *ast.Symbol,
) {
	emit(prefix+".flags", uint32(t.flags))
	emit(prefix+".objectFlags", uint32(t.objectFlags))
	emit(prefix+".kind", uint8(t.kind))
	alias := t.Alias()
	emit(prefix+".aliasNull", alias == nil)
	if alias != nil {
		aliasSymbol := alias.Symbol()
		emit(prefix+".aliasSymbolNull", aliasSymbol == nil)
		if aliasSymbol != nil {
			emit(prefix+".aliasSymbolSameDeclaration", aliasSymbol == declarationSymbol)
			emit(prefix+".aliasSymbolName", aliasSymbol.Name())
			emit(prefix+".aliasSymbolFlags", uint32(aliasSymbol.Flags()))
		}
		typeArguments := alias.TypeArguments()
		emit(prefix+".aliasTypeArgsNull", typeArguments == nil)
		emit(prefix+".aliasTypeArgCount", len(typeArguments))
		for index, argument := range typeArguments {
			item := fmt.Sprintf("%s.aliasTypeArg.%d", prefix, index)
			emit(item+".flags", uint32(argument.flags))
			emit(item+".kind", uint8(argument.kind))
		}
	}
	if t.flags&(TypeFlagsUnion|TypeFlagsIntersection) != 0 {
		constituents := t.Types()
		emit(prefix+".constituentCount", len(constituents))
		for index, constituent := range constituents {
			item := fmt.Sprintf("%s.constituent.%d", prefix, index)
			emit(item+".flags", uint32(constituent.flags))
			emit(item+".kind", uint8(constituent.kind))
		}
	}
	if t.flags&TypeFlagsObject != 0 {
		properties := c.getPropertiesOfObjectType(t)
		emit(prefix+".propertyCount", len(properties))
		for index, property := range properties {
			item := fmt.Sprintf("%s.property.%d", prefix, index)
			emit(item+".name", property.Name())
			emit(item+".flags", uint32(property.Flags()))
			emit(item+".checkFlags", uint32(property.CheckFlags()))
			var propertyType *Type
			if t.objectFlags&ObjectFlagsMapped != 0 {
				propertyType = c.getTypeOfMappedSymbol(property)
			} else {
				propertyType = c.GetTypeOfSymbol(property)
			}
			emit(item+".typeFlags", uint32(propertyType.flags))
			emit(item+".typeKind", uint8(propertyType.kind))
		}

		emitInterfaceOracleSignatureList(emit, c, prefix+".call", c.getSignaturesOfType(t, SignatureKindCall))
		emitInterfaceOracleSignatureList(emit, c, prefix+".construct", c.getSignaturesOfType(t, SignatureKindConstruct))

		indexInfos := c.getIndexInfosOfType(t)
		emit(prefix+".indexCount", len(indexInfos))
		for index, info := range indexInfos {
			item := fmt.Sprintf("%s.index.%d", prefix, index)
			emit(item+".keyFlags", uint32(info.keyType.flags))
			emit(item+".keyKind", uint8(info.keyType.kind))
			emit(item+".valueFlags", uint32(info.valueType.flags))
			emit(item+".valueKind", uint8(info.valueType.kind))
			emit(item+".readonly", info.isReadonly)
		}
	}
	if t.flags&TypeFlagsConditional != 0 {
		conditional := t.AsConditionalType()
		checkType := conditional.CheckType()
		if checkType == nil {
			panic("ConditionalType has no check type")
		}
		extendsType := conditional.ExtendsType()
		if extendsType == nil {
			panic("ConditionalType has no extends type")
		}
		emit(prefix+".conditionalCheckFlags", uint32(checkType.flags))
		emit(prefix+".conditionalCheckKind", uint8(checkType.kind))
		emit(prefix+".conditionalExtendsFlags", uint32(extendsType.flags))
		emit(prefix+".conditionalExtendsKind", uint8(extendsType.kind))
		trueType := c.getTrueTypeFromConditionalType(t)
		falseType := c.getFalseTypeFromConditionalType(t)
		emit(prefix+".conditionalTrueFlags", uint32(trueType.flags))
		emit(prefix+".conditionalTrueKind", uint8(trueType.kind))
		emit(prefix+".conditionalFalseFlags", uint32(falseType.flags))
		emit(prefix+".conditionalFalseKind", uint8(falseType.kind))
	}
	if t.flags&TypeFlagsIndexedAccess != 0 {
		indexed := t.AsIndexedAccessType()
		objectType := indexed.ObjectType()
		indexType := indexed.IndexType()
		if objectType == nil || indexType == nil {
			panic("IndexedAccessType is missing object or index type")
		}
		emit(prefix+".indexedObjectFlags", uint32(objectType.flags))
		emit(prefix+".indexedObjectKind", uint8(objectType.kind))
		emit(prefix+".indexedIndexFlags", uint32(indexType.flags))
		emit(prefix+".indexedIndexKind", uint8(indexType.kind))
	}
}

func emitInterfaceOracleSignatureList(
	emit func(string, any),
	c *Checker,
	prefix string,
	signatures []*Signature,
) {
	emit(prefix+".count", len(signatures))
	for index, signature := range signatures {
		item := fmt.Sprintf("%s.%d", prefix, index)
		emit(item+".flags", uint32(signature.Flags()))
		emit(item+".minArgs", signature.MinArgumentCount())
		typeParameters := signature.TypeParameters()
		emit(item+".typeParamCount", len(typeParameters))
		for parameterIndex, typeParameter := range typeParameters {
			parameterItem := fmt.Sprintf("%s.typeParam.%d", item, parameterIndex)
			emit(parameterItem+".flags", uint32(typeParameter.flags))
			emit(parameterItem+".kind", uint8(typeParameter.kind))
		}
		parameters := signature.Parameters()
		emit(item+".parameterCount", len(parameters))
		for parameterIndex, parameter := range parameters {
			parameterType := c.getTypeOfParameter(parameter)
			parameterItem := fmt.Sprintf("%s.parameter.%d", item, parameterIndex)
			emit(parameterItem+".name", parameter.Name())
			emit(parameterItem+".flags", uint32(parameter.Flags()))
			emit(parameterItem+".typeFlags", uint32(parameterType.flags))
			emit(parameterItem+".typeKind", uint8(parameterType.kind))
		}
		returnType := c.getReturnTypeOfSignature(signature)
		emit(item+".returnFlags", uint32(returnType.flags))
		emit(item+".returnKind", uint8(returnType.kind))
	}
}

func containsInterfaceOracleInferType(node *ast.Node) bool {
	found := false
	var visit func(*ast.Node) bool
	visit = func(current *ast.Node) bool {
		if current.Kind == ast.KindInferType {
			found = true
			return true
		}
		return current.ForEachChild(visit)
	}
	node.ForEachChild(visit)
	return found
}

func shouldProbeInterfaceOracleAliasTypeNode(node *ast.Node) bool {
	if node == nil {
		return false
	}
	supported := false
	switch node.Kind {
	case ast.KindUnionType, ast.KindIntersectionType, ast.KindTypeLiteral,
		ast.KindFunctionType, ast.KindConstructorType, ast.KindConditionalType,
		ast.KindInferType, ast.KindIndexedAccessType, ast.KindTypeOperator, ast.KindMappedType:
		supported = true
	}
	if !supported {
		return false
	}
	if node.Kind == ast.KindConditionalType && containsInterfaceOracleInferType(node) {
		return false
	}
	return true
}

func findFirstInterfaceOracleNode(root *ast.Node, kind ast.Kind) *ast.Node {
	var found *ast.Node
	var visit func(*ast.Node) bool
	visit = func(current *ast.Node) bool {
		if current.Kind == kind {
			found = current
			return true
		}
		return current.ForEachChild(visit)
	}
	root.ForEachChild(visit)
	return found
}

// RunTSCSCheckInterfaceOracle emits deterministic observations for comparison
// with the C# Checker/InterfaceChecking slice.
func RunTSCSCheckInterfaceOracle() []string {
	var lines []string
	emit := func(key string, value any) {
		lines = append(lines, fmt.Sprintf("%s\t%v", key, value))
	}

	for _, fixture := range interfaceOracleFixtures {
		file := parseAndBindInterfaceOracleSource(fixture.source)
		c := newInterfaceOracleChecker(fixture, file)
		for _, declaration := range file.Statements.Nodes {
			switch declaration.Kind {
			case ast.KindInterfaceDeclaration:
				c.checkInterfaceDeclaration(declaration)
			case ast.KindTypeAliasDeclaration, ast.KindJSTypeAliasDeclaration:
				c.checkTypeAliasDeclaration(declaration)
			}
		}

		diagnostics := c.diagnostics.GetDiagnosticsForFile(file)
		emit(fixture.key+".count", len(diagnostics))
		for index, diagnostic := range diagnostics {
			item := fmt.Sprintf("%s.%d", fixture.key, index)
			emit(item+".code", int32(diagnostic.Code()))
			emit(item+".category", int(diagnostic.Category()))
			emit(item+".pos", diagnostic.Pos())
			emit(item+".end", diagnostic.End())
			emit(item+".key", diagnostic.MessageKey())
			emit(item+".text", diagnostic.String())
			chain := diagnostic.MessageChain()
			emit(item+".chain.count", len(chain))
			for chainIndex, entry := range chain {
				chainPrefix := fmt.Sprintf("%s.chain.%d", item, chainIndex)
				emit(chainPrefix+".code", int32(entry.Code()))
				emit(chainPrefix+".category", int(entry.Category()))
				emit(chainPrefix+".pos", entry.Pos())
				emit(chainPrefix+".end", entry.End())
				emit(chainPrefix+".key", entry.MessageKey())
				emit(chainPrefix+".text", entry.String())
			}
			related := diagnostic.RelatedInformation()
			emit(item+".related.count", len(related))
			for relatedIndex, entry := range related {
				relatedPrefix := fmt.Sprintf("%s.related.%d", item, relatedIndex)
				emit(relatedPrefix+".code", int32(entry.Code()))
				emit(relatedPrefix+".category", int(entry.Category()))
				emit(relatedPrefix+".pos", entry.Pos())
				emit(relatedPrefix+".end", entry.End())
				emit(relatedPrefix+".key", entry.MessageKey())
				emit(relatedPrefix+".text", entry.String())
			}
		}

		for index, declaration := range file.Statements.Nodes {
			if declaration.Kind != ast.KindInterfaceDeclaration &&
				declaration.Kind != ast.KindTypeAliasDeclaration &&
				declaration.Kind != ast.KindJSTypeAliasDeclaration {
				continue
			}
			prefix := fmt.Sprintf("%s.decl.%d", fixture.key, index)
			symbol := declaration.Symbol()
			emit(prefix+".symbolNull", symbol == nil)
			if symbol == nil {
				continue
			}
			if declaration.Kind == ast.KindInterfaceDeclaration {
				links := c.declaredTypeLinks.Get(symbol)
				emit(prefix+".interfaceChecked", links.interfaceChecked)
				emit(prefix+".indexSignaturesChecked", links.indexSignaturesChecked)
				emit(prefix+".typeParametersChecked", links.typeParametersChecked)
				emit(prefix+".declaredNull", links.declaredType == nil)
				if links.declaredType != nil {
					interfaceType := links.declaredType.AsInterfaceType()
					emit(prefix+".declaredFlags", uint32(links.declaredType.flags))
					emit(prefix+".objectFlags", uint32(links.declaredType.objectFlags))
					emit(prefix+".baseCount", len(interfaceType.resolvedBaseTypes))
					emit(prefix+".localTypeParamCount", len(interfaceType.LocalTypeParameters()))
					emit(prefix+".thisNull", interfaceType.thisType == nil)
				}
			} else {
				typeNode := declaration.Type()
				if shouldProbeInterfaceOracleAliasTypeNode(typeNode) {
					var nodeType *Type
					if links := c.typeNodeLinks.TryGet(typeNode); links != nil {
						nodeType = links.resolvedType
					}
					emit(prefix+".aliasNodeResolvedNull", nodeType == nil)
					if nodeType != nil {
						emitInterfaceOracleTypeShape(emit, c, prefix+".aliasNode", nodeType, symbol)
					}
					declared := c.GetDeclaredTypeOfSymbol(symbol)
					emit(prefix+".aliasDeclaredSameAsNode", nodeType != nil && declared == nodeType)
					emitInterfaceOracleTypeShape(emit, c, prefix+".aliasDeclared", declared, symbol)
					aliasLinks := c.typeAliasLinks.Get(symbol)
					emit(prefix+".aliasLinksDeclaredSame", aliasLinks.declaredType == declared)
					emit(prefix+".aliasTypeParamCount", len(aliasLinks.typeParameters))
					emit(prefix+".aliasInstCount", len(aliasLinks.instantiations))
				} else if typeNode != nil && typeNode.Kind == ast.KindConditionalType {
					var typeParameterSymbol *ast.Symbol
					if inferNode := findFirstInterfaceOracleNode(typeNode, ast.KindInferType); inferNode != nil {
						if typeParameterNode := inferNode.AsInferTypeNode().TypeParameter; typeParameterNode != nil {
							typeParameterSymbol = typeParameterNode.Symbol()
						}
					}
					if typeParameterSymbol != nil {
						typeParameter := c.getDeclaredTypeOfTypeParameter(typeParameterSymbol)
						var constraint *Type
						if typeParameter.AsTypeParameter().constraint != nil {
							constraint = c.getConstraintOfTypeParameter(typeParameter)
						}
						emit(prefix+".aliasInferConstraintNull", constraint == nil)
						if constraint != nil {
							emit(prefix+".aliasInferConstraintFlags", uint32(constraint.flags))
							emit(prefix+".aliasInferConstraintKind", uint8(constraint.kind))
						}
					}
				}
			}
		}
	}

	return lines
}
