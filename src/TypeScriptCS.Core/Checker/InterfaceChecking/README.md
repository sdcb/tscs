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
Type literals, function types, and constructor types route through the shared
landed TypeNodes, ObjectTypes, Signatures, and JSDocChecking implementations.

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
type-parameter forms. Bound union and intersection aliases use the shared real
`TypeAlias` metadata, type-argument identity, and type-node cache so declared-type
resolution returns the same cached type. String, numeric, union, intersection,
and generic interface references use the existing type-node and symbol resolution
paths.

The checker explicitly throws `NotSupportedException` when a branch depends on an
unported subsystem: type displays for named/generic interfaces, structured relation
diagnostics, mapped/conditional/infer/template/indexed-access types, type
predicates, interface accessors, `this` types, rest-parameter assignability, and
late-bound computed names. No placeholder type or empty diagnostic result is
returned for those branches.
