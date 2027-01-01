# Checker/Declarations

Apache-2.0 modifications: this package ports the supported variable-declaration
checking path from the pinned TypeScript v7.1.2 Go checker. It preserves the
upstream `CheckVariableDeclaration` / `CheckVariableLikeDeclaration` order:
decorator boundary, type-node source checking, symbol resolution, annotation
type resolution, cached initializer expression checking, assignability relation,
and post-relation declaration checks.

Supported declarations use identifier names in a `VariableDeclarationList` with
an explicit primitive, literal, parenthesized, union, or intersection annotation.
`let` and `const` declarations may have literal, parenthesized, or signed literal
initializers. Valid definite-assignment assertions, ambient declarations, and
single exported declarations use the same path. Strict and non-strict null
checking use the existing checker relations. Union and intersection annotations
cache their resolved types before symbol resolution, and initializer expression
types use the shared node type-link store. As with the other checker slices,
callers initialize primitive types before checking; composite expression types
are initialized lazily by the existing expression entry point.

Assignability failures are real checker relation results. They are delivered to
`Checker.TypeAssignabilityFailureSink` as `TypeAssignabilityFailure` records so
the Checker/Diagnostics slice can attach TS2322 reporting next. This slice emits
no diagnostic objects or text.

Unported branches block explicitly with `NotSupportedException`: unannotated
inference, binding patterns/elements, `var` shadow checking, exported merged
declarations, code-generation collision identifiers, type references and type
operators, unsupported expressions, `using` disposable checks, merged declaration
comparison, and grammar-error diagnostics. The verifier in `eng/verify/checkdecl`
runs supported declarations against the pinned Go checker and checks these
boundaries directly in C#.
