# Checker/Declarations

Apache-2.0 modifications: this package ports the supported variable-declaration
checking path from the pinned TypeScript v7.1.2 Go checker. It preserves the
upstream `CheckVariableDeclaration` / `CheckVariableLikeDeclaration` order:
decorator boundary, type-node source checking, symbol resolution, annotation
type resolution, cached initializer expression checking, assignability relation,
and post-relation declaration checks.

Supported declarations use identifier names in a `VariableDeclarationList` with
an explicit type annotation, or with an omitted annotation and a supported
initializer. Binding-pattern `VariableDeclaration` names share the upstream
`CheckVariableLikeDeclaration` order by delegating to `Checker/VariableBindings`
after the grammar check, so object and array destructuring use the same symbol,
element, initializer, and assignability-failure path as identifier declarations.
Parameter binding patterns remain outside this entry.

Supported annotations include primitives/literals, parenthesized,
union, intersection, `readonly`, and `unique symbol` type-operator forms, local
interfaces, type aliases and type parameters, valid eager generic interface/alias
references with simple constraints, arrays, named/optional/rest tuples, simple
property-signature type literals, index-signature type literals, fully annotated
simple function/constructor types, `typeof` queries, `keyof` operators, concrete indexed-access types,
conditional types without inference-context evaluation, and mapped types.
Conditional types traverse their check, extends, true and false children in
upstream order and reuse `Checker/TypeNodes` and `Checker/ConditionalTypes` for
concrete resolution and generic-alias instantiation. Indexed access checks its
object and index children, resolves through `Checker/IndexedAccess`, and runs the
shared `CheckIndexedAccessIndexType` TS2536 validation. Mapped types run the
upstream `checkGrammarMappedType` TS7061 check, traverse the iteration type
parameter, key-remapping name type and template type, emit TS7039 for a missing
template under `noImplicitAny`, and validate the resulting name type or
iteration constraint against `string | number | symbol`. `infer` declarations
at an invalid position emit TS1338 through the shared diagnostics collection;
conditional types whose resolution requires the inference-context slice remain
an explicit `NotSupportedException` boundary.

Template literal type annotations run the upstream `checkTemplateLiteralType`
order: each span type is source-checked, resolved, and checked for assignability
to the shared template constraint type before the whole template node is
resolved. A failed placeholder check uses the declaration assignability-failure
sink at the span type node, while the resolved node type preserves the
text-segment and placeholder-type arrays or the upstream `string` normalization
when a placeholder is not a valid pattern constituent.

A `unique symbol` annotation on an identifier in a
`const` variable statement registers one cached unique-symbol type per canonical
declaration symbol using the upstream internal name and 64-bit symbol ID.
Parenthesized forms preserve that registration, while non-const or otherwise
invalid type-operator placements emit the upstream grammar diagnostic and
resolve to the shared `symbol` type. The real NameResolution, TypeNodes, Symbols,
Grammar, ObjectTypes and Signatures implementations own resolution, caching and
diagnostics, including TS2304, TS2315, TS2344 and tuple grammar errors.
Unannotated `let` initializers
widen fresh literal types to their primitive base types (including literal
unions), while `const` preserves the inferred fresh literal type. Initializer
checking reuses the expression slice. Inferred types are stored in
`ValueSymbolLinks` before `GetTypeOfSymbol` reads them, preserving the normal
symbol-type cache identity. Under `noImplicitAny`, ordinary initialized
`let`/`const` declarations use this same inference path; only the Go `AutoType`
and `AutoArrayType` branches remain explicit boundaries. Valid definite-assignment
assertions, ambient declarations, and single exported declarations use the same
path. As with the other checker slices, callers initialize primitive and shared
global type targets before checking; expression types initialize lazily through
the existing expression entry point.

Type-literal index signatures dispatch to the shared signature-declaration
checks in `Checker/SignatureChecking`, then resolve the enclosed object type and
run the existing index-constraint and duplicate-index-signature checks in upstream
order. Property declarations are checked against applicable string and number
index signatures, index signatures are checked against broader applicable index
signatures, and duplicate distributed key types report TS2374 at each declaration.
Complex type-literal members and duplicate property-member diagnostics remain
explicit unsupported boundaries.

Assignability failures are real checker relation results. They are delivered to
`Checker.TypeAssignabilityFailureSink` as `TypeAssignabilityFailure` records so
the Checker/Diagnostics slice can attach TS2322 reporting next. Initializer
failures retain their expression node; mapped key-constraint failures use the
constraint or key-remapping type node with a null expression. Other declaration
diagnostics produced here use the shared checker diagnostics collection, and
their codes, categories, UTF-8 byte ranges and messages are preserved.

Unported branches block explicitly with `NotSupportedException`: uninitialized
declarations without `NoImplicitAny`, the `NoImplicitAny` `AutoType` and
`AutoArrayType` branches, JavaScript literal widening diagnostics, enum-like
literal widening, parameter binding patterns, `var` shadow checking, exported
merged declarations, code-generation collision identifiers, type references and
operators that need unported resolution, conditional types that require
`infer` inference-context evaluation, deferred generic indexed accesses whose
key validation reaches the unsupported type-parameter relation flags,
import/predicate/this type nodes, complex type-literal members and
duplicate members, untyped/rest function-type parameters, structural
variadic-tuple array-like checks, unsupported expressions, `using`
disposable checks, merged declaration comparison, and grammar-error diagnostics.
The verifier in `eng/verify/checkdecl` runs supported declarations against the
pinned Go checker and checks these boundaries directly in C#.
