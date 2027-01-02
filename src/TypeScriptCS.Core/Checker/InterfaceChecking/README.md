# Checker/InterfaceChecking

Apache-2.0 modifications: this package ports the interface-declaration and
type-alias declaration checks from the pinned TypeScript v7.1.2 Go checker.

`Checker.InterfaceChecking.cs` ports `checkInterfaceDeclaration`, the interface
heritage grammar checks, interface base-type resolution, inherited-property
identity checks, duplicate member diagnostics, duplicate index-signature
diagnostics, and interface index constraints. `Checker.InterfaceChecking.Declarations.cs`
ports `checkTypeAliasDeclaration`, reserved-name checks, merged-declaration export
checks, type-parameter list checks, constraint/default checks, deferred-node
registration, and unused-identifier registration. `Checker.InterfaceChecking.SourceElements.cs`
ports the supported member and type-node traversal used by both declaration paths.
Type literals, function types, constructor types, conditional/infer nodes,
`keyof`, indexed access, mapped types, and unique-symbol operators route through the shared
landed TypeNodes, ObjectTypes, Signatures, ConditionalTypes, IndexedAccess,
PropertyAccess, and JSDocChecking implementations.
Rest parameters use the shared relation pipeline to check assignability to
`ReadonlyArray<any>`, preserving the upstream `A rest parameter must be of an
array type` diagnostic. Generic type-reference constraints obtain effective
arguments through the shared TypeArguments and Symbols default-resolution
logic, including omitted trailing arguments and defaults that instantiate
earlier explicit arguments.

The implementation reuses the existing Grammar, JSDocChecking, Symbols, TypeNodes,
Types, ObjectTypes, Signatures, NameResolution, Relations, and Diagnostics slices.
Interface symbols, declared types, base types, type parameters, property symbols,
type-node results, and deferred/unused registrations remain in the shared checker
stores so identity and cache behavior match the surrounding checker. The
declaration-type entry also ensures the shared `InterfaceType.ThisTypeData` points
to the created `this` type parameter before the upstream-ordered
`getTypeWithThisArgument` calls run.

The migrated slice supports interface properties, optional properties, method and
signatures, call/construct/index signatures, generic parameters with supported
constraints and defaults, compatible single/multiple inheritance, merged
interfaces, duplicate declaration checks, exported/local merge diagnostics,
reserved names, no-implicit-any signature diagnostics, type literals with common
method/call/construct/index/property members, function and constructor types, and
type aliases whose RHS uses supported primitive, literal, reference, array-shell,
parenthesized, union, intersection, type-literal, function, constructor, or local
type-parameter forms. Conditional type children, infer declarations with supported
type-reference inferred constraints, `keyof` operators, indexed-access validation,
and valid or invalid `unique symbol` declarations, and nested type-alias instantiations
with enclosing alias metadata are checked in upstream order.
Rest parameters accept array, readonly-array, and tuple types, while invalid rest
parameter annotations report the upstream diagnostic. Partially supplied generic
type arguments with defaults, omitted defaulted arguments, and constraint checks
against instantiated defaults are resolved through the shared TypeArguments and
Symbols slices.
Mapped-type annotations run the upstream `checkMappedType` order through the
existing MappedTypes implementation: grammar for declared members, iteration
type-parameter checking, optional name-remapping and template checking,
no-implicit-any diagnostics for a missing template, key/name assignability to
`string | number | symbol`, and `any` constraints normalized to that key union.
Deferred `keyof T` constraints use their base constraint for the key check, and
`T[K]` templates whose index parameter is constrained to `keyof T` take the same
successful index-check branch as upstream.
Bound union and intersection aliases use the shared real
`TypeAlias` metadata, type-argument identity, and type-node cache so declared-type
resolution returns the same cached type. String, numeric, union, intersection,
and generic interface references use the existing type-node and symbol resolution
paths.

The checker explicitly throws `NotSupportedException` when a branch depends on an
unported subsystem: structured relation diagnostics, template types, type
predicates, interface accessors, `this` types, late-bound computed names,
relation over `TypeFlags.Index`, inference-context evaluation/remaining inferred
constraint branches, and generic indexed-access identity constraints. No
placeholder type or empty diagnostic result is returned for those branches.
