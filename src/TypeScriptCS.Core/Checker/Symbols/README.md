# Checker/Symbols

Apache-2.0 modifications: this package ports the symbol-to-type entry path from
the pinned TypeScript v7.1.2 Go checker. It preserves the upstream
`GetTypeOfSymbol` dispatch order, check-flag precedence, value-symbol link
caching, type-resolution cycle tracking, and variable-like declaration ordering.

The supported path binds real parsed declarations and resolves explicit type
annotations. `GetTypeFromTypeNode` dispatches named type references to the
single `GetTypeFromTypeReference` implementation here, which covers both local
type parameters and general symbols; `typeof` references use the same node
entry point. Optional parameters and
properties reuse the existing optionality and union builders. Catch-clause
annotations and unannotated catch variables follow the upstream `any`/`unknown`
selection rules.

Named resolution supports same-file lexical scopes, global script symbols,
external-module local symbols and exports, explicit non-generic type aliases,
forward alias chains, eager generic alias instantiations, nested generic alias
instantiation with upstream host/local alias selection and imported-alias
propagation, non-generic and eager generic class/interface references,
defaulted and omitted interface type arguments, upstream generic arity
diagnostics, JavaScript implicit-any arity suppression, deferred interface
references, and simple identifier `typeof` queries. It reuses
the existing type-node, value-symbol, and symbol-node link stores, and adds the
declared-type and type-alias instantiation caches from upstream. Program-owned
checkers receive the canonical `Globals` table from `Checker.NewChecker` and
`InitializeGlobals`; standalone verifiers seed that same table through the
shared `MergeGlobalSymbol` path rather than a separate initializer.

Function, method, enum, and module symbols follow
`getTypeOfFuncClassEnumModule`: value links cache an anonymous object type,
exported members are installed through the shared structured-type members, and
call signatures come from `GetSignaturesOfSymbol` and
`GetSignatureFromDeclaration`. Because anonymous member resolution is owned by
`Checker/ObjectTypes`, these types install their structured members during
creation while publishing the value link first, preserving upstream recursive
`typeof` identity. Enum values reuse `Checker/Enums` declared types and member
links plus the shared readonly numeric index info; modules reuse
`Checker/AliasResolution` module export tables, merged symbols from
`Checker/Program`, and ambient-module selection. Module export tables in merged
function/interface/namespace symbols use the same member/export link cache.
Numeric and string enum members return their fresh literal declared types, and
enum `typeof` indexing uses the upstream number-to-string index rule. Class
declared types always carry a `this` type parameter. Class value symbols
delegate to `Checker/ClassChecking` for base-constructor and mixin-type-variable
intersections, then install static exports, inherited static properties, the
prototype property type, index information, and explicit or default construct
signatures on the class value object. `typeof C` reuses the same cached class
value type; late-bound computed/assignment export names still fail explicitly.

Interface declaration-type construction ports `isThislessInterface`: extends
clauses are resolved through the shared entity-name pipeline, base interface
declared types are created and inspected for `this` type presence, and the
derived interface receives a `this` type only when a base is not provably
thisless. Class and interface declared types cache their outer type parameters
and recursively collected outer generic declarations in upstream order.

Interfaces are inspected through the existing ObjectTypes member resolver and
signature declaration path. Declared interface types expose ordered properties,
method member types, optional members, call signatures, and parameter types
without a parallel member implementation. `GetReturnTypeOfSignature` resolves
explicit return annotations, instantiates target and composite signatures,
applies call-chain optionality, reports circular return annotations, and
maintains resolution-stack cleanup. Composite union subtype reduction still
depends on `Checker/Types`; return-type body inference, constructors, accessors,
and JavaScript full signatures fail explicitly.

Diagnostics are accumulated through the shared `DiagnosticsCollection` and use
the upstream node error ranges and deduplication. Covered paths include missing
type names, circular type aliases, circular variable type annotations, and type
arguments on non-generic named types. Generic interface references report
TS2314/TS2707 for TypeScript arity errors, TS8026/TS8027 for missing JavaScript
JSDoc `@extends` arguments, inherit the shared type display with
`WriteArrayAsGenericType`, and return the cached error type only in the
non-JavaScript case exactly as upstream.

`Checker/TypeNodes` and this package share a single resolver. `ResolveEntityName`
and `ResolveTypeReferenceName` delegate to `Checker/NameResolution` through the
unified `ResolveName` pipeline; there is no local lexical walk, global table,
unknown symbol, or diagnostic collection here. Missing type names are interned
as transient unresolved `TypeAlias` symbols exactly as upstream, and declared
type/type-alias caches remain the only symbol-to-type state owned here.

`Checker.Symbols.Widening.cs` owns the shared `getWidenedType`,
`getWidenedTypeWithContext`, and object-literal widening pipeline used by both
variable declarations and `Checker/ObjectLiterals` member-return inference. It
preserves upstream root and child cache scope, property and index-info order,
optional sibling properties, and retained flags. Widening queries use
`GetTypeOfSymbolForObjectLiteral`, which delegates ordinary properties to
`GetTypeOfSymbol` and accessor symbols to the object-literal accessor resolver
until native accessor type resolution lands in this package.

Inference without an annotation, accessors, import/export aliases, mapped
symbols, interface heritage member resolution in `Checker/ObjectTypes`,
non-interface generic arity diagnostics, `typeof` alias resolution,
control-flow/narrowing, JSDoc, and specialized diagnostics remain in their
owning checker slices. Encountering one of those paths throws
`NotSupportedException` with the missing upstream feature name. Composite type
nodes such as unions continue to be owned by `Checker/TypeNodes`, and their
named child references delegate back to this shared TypeReference path. Bound
type-alias metadata and deferred alias references still fail explicitly there.
