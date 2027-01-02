# Checker/Functions

Apache-2.0 modifications of `microsoft/TypeScript` v7.1.2 (commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`), derived only from the pinned Go
implementation under `.reference/TypeScript/tsc/internal`.

This slice adds an independent `CheckFunctionDeclarations` /
`CheckFunctionDeclarationsAndGetDiagnostics` entry for ordinary top-level
function declarations. It reuses the real `Checker.Signatures`, `Declarations`,
`TypeNodes`, `Expressions`, `Relations`, `Flow`, `Diagnostics`,
`Grammar.CheckGrammarForGenerator`, and `Symbols.ReturnTypes`
(`GetReturnTypeOfSignature` / `GetReturnTypeFromAnnotation`) slices without
defining local return-type or generator-grammar duplicates, and uses the
shared `Calls.GetEffectiveCheckNode` implementation for return-expression
unwrapping. A
supported declaration has an identifier name, or no name for `export default`,
optional generic type parameters, identifier parameters, and an explicit or
body-inferred return type. Parameter and return annotations use the existing
supported primitive, literal, type-reference, union, intersection,
object-literal, function-type, array/tuple, parenthesized, optional, and
nullable type-node families. Fully typed signatures delegate directly to
`SignatureChecking.CheckSignatureDeclarationForSignatureChecking`; JSDoc and
untyped-parameter signatures reuse its `CheckTypeParameters`,
`CheckSignatureParameterForSignatureChecking`, and `CheckSignatureTypeNode`
routines. Explicit `export`, `default`, and `declare` function modifiers follow
the shared grammar checker and external-module export path.

Optional, default-initialized, rest, `this`/`new`, and parameter-property
identifier parameters are checked through the shared signature slice. Untyped
identifier parameters infer a type from a default initializer, or use `any` /
`any[]` with TS7006/TS7019 or suggestion diagnostics according to
`noImplicitAny`. Missing return annotations use
`ReturnInference.GetReturnTypeFromBodyForFunctions`, including multiple branch
returns, loop and switch traversal, empty and bare returns, contextual and
strict-null handling, ordinary calls, and bare self-call inference to `never`.
Functions and ReturnInference share one `CheckReturnExpressionForInference`
adapter instead of maintaining separate type-parameter and cache paths.

Function bodies delegate directly to the shared `SourceChecking.CheckSourceElement`
traversal and therefore support `let`/`const` variable statements, nested blocks,
primitive-condition `if`/`else` statements, empty statements, supported expression
statements, `return` statements, and nested function declarations. Variable
initializer failures use the shared diagnostics sink bridge. Return expression checking
preserves Go order: cache the complete expression type first, recheck
conditional-expression branches in source order, unwrap supported outer
expressions for elaboration, and report assignability through the shared
relation diagnostic path (including TS2322). Lazy signature return resolution,
parameter symbol types, reachability, and TS2355/TS2366/TS2534/TS7030 code-path
diagnostics follow the Go functions. Repeated calls return the same cached
diagnostics. Function symbols execute the upstream overload worker once per
symbol: duplicate implementations, missing implementations, modifier agreement,
optional-token agreement, and implementation compatibility with each overload
are checked in Go order.

Unsupported paths throw `NotSupportedException`: parse diagnostics, JavaScript
files, unused checking, generators, async functions, merged non-function
symbols, binding-pattern and decorated parameters, ambient or overload
signatures without return annotations, unannotated generic return inference,
unsupported type nodes such as `keyof`/indexed-access constraints, unsupported
expressions, and body statements outside the shared `SourceChecking` and
`StatementChecking` dispatch sets, such as `var` declarations.
The verifier in `eng/verify/checkfunc` compares diagnostics, signature state,
parameter/return types, and cached return-expression types against the pinned
Go checker, including branch and recursive return-inference cases, and checks
these boundaries directly in C#.
