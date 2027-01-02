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
supported declaration has an identifier name, no modifiers or type parameters,
a block body, simple identifier parameters with explicit annotations, and an
explicit return annotation. Parameter and return annotations use the existing
supported primitive, literal, union, intersection, parenthesized, optional,
and nullable type-node families.

Function bodies may contain nested blocks, empty statements, supported
expression statements, and `return` statements. Return expression checking
preserves Go order: cache the complete expression type first, recheck
conditional-expression branches in source order, unwrap supported outer
expressions for elaboration, and report assignability through the shared
relation diagnostic path (including TS2322). Lazy signature return resolution,
parameter symbol types, reachability, and TS2355/TS2366/TS2534/TS7030 code-path
diagnostics follow the Go functions. Repeated calls return the same cached
diagnostics.

Unsupported paths throw `NotSupportedException`: parse diagnostics, JavaScript
files, external modules, unused checking, function modifiers/decorators,
generators, async functions, generics, missing bodies, overloads and merged
symbols, typed-inference paths, rest/optional/default/destructured/`this`
parameters, unannotated parameters or returns, unsupported type nodes,
unsupported expressions, and body statements other than the supported set.
The verifier in `eng/verify/checkfunc` compares diagnostics, signature state,
parameter/return types, and cached return-expression types against the pinned
Go checker and checks these boundaries directly in C#.
