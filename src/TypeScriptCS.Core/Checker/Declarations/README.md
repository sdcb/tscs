# Checker/Declarations

Apache-2.0 modifications: this package ports the supported variable-declaration
checking path from the pinned TypeScript v7.1.2 Go checker. It preserves the
upstream `CheckVariableDeclaration` / `CheckVariableLikeDeclaration` order:
decorator boundary, type-node source checking, symbol resolution, annotation
type resolution, cached initializer expression checking, assignability relation,
and post-relation declaration checks.

Supported declarations use identifier names in a `VariableDeclarationList` with
an explicit primitive, literal, parenthesized, union, or intersection annotation,
or with an omitted annotation and a supported initializer. Unannotated `let`
initializers widen fresh literal types to their primitive base types (including
literal unions), while `const` preserves the inferred fresh literal type.
Initializer checking reuses the expression slice, including parenthesized,
signed-literal, conditional, and template expressions. The inferred result is
stored in `ValueSymbolLinks` before `GetTypeOfSymbol` reads it, preserving the
normal symbol-type cache identity. Under `noImplicitAny`, ordinary initialized
`let`/`const` declarations use this same inference path; only the Go
`AutoType` and `AutoArrayType` branches remain explicit boundaries. Valid
definite-assignment assertions, ambient declarations, and single exported
declarations use the same path. Strict and non-strict null checking use the
existing checker relations. Union and intersection annotations cache their
resolved types before symbol resolution, and initializer expression types use
the shared node type-link store. As with the other checker slices, callers
initialize primitive types before checking; expression types initialize lazily
through the existing expression entry point. The verifier initializes both
explicitly to mirror the full Go checker baseline.

Assignability failures are real checker relation results. They are delivered to
`Checker.TypeAssignabilityFailureSink` as `TypeAssignabilityFailure` records so
the Checker/Diagnostics slice can attach TS2322 reporting next. This slice emits
no diagnostic objects or text.

Unported branches block explicitly with `NotSupportedException`: uninitialized
declarations without `NoImplicitAny`, the `NoImplicitAny` `AutoType` and
`AutoArrayType` branches, JavaScript literal widening diagnostics, enum-like
literal widening, binding patterns/elements, `var` shadow checking, exported
merged declarations, code-generation collision identifiers, type references and
type operators, unsupported expressions, `using` disposable checks, merged
declaration comparison, and grammar-error diagnostics. The verifier in
`eng/verify/checkdecl` runs supported declarations against the pinned Go checker
and checks these boundaries directly in C#.
