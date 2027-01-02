# Checker/SignatureChecking

Apache-2.0 modifications of `microsoft/TypeScript` v7.1.2 (commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`). This directory ports the
signature-declaration and parameter-checking core from
`.reference/TypeScript/tsc/internal/checker/checker.go`.

`Checker.SignatureChecking.cs` adds the partial-checker entry points
`CheckSignatureDeclarationForSignatureChecking`,
`CheckSignatureDeclarationAndGetDiagnostics`, and
`CheckSignatureParameterForSignatureChecking`. It also provides
`CheckTypeLiteralForSignatureCheckingAndGetDiagnostics` so the differential
verifier can exercise the `Checker/Declarations` type-literal entry directly.
The signature entry points preserve the upstream
grammar order, function-flag helper checks, type-parameter and constraint
checking, parameter traversal, return-type traversal, no-implicit-any signature
diagnostics, generator-void diagnostics, and unused-identifier registration.

The slice reuses the landed Grammar, Symbols, TypeNodes, Signatures, Relations,
Diagnostics, InterfaceChecking, and Declarations implementations. In particular,
it calls the existing `CheckTypeParameters`, `CheckTypeParameter`,
`CheckTypeParametersNotReferenced`, `CheckInterfaceTypeNode`,
`CheckTypeLiteralForVariable`, `CheckExportsOnMergedDeclarations`, and
`CheckCollisionsForDeclarationName` routines instead of defining duplicate
members. No aliases or substitute type/signature models are created.
Type-literal index signatures use these same signature-declaration and
parameter checks; the enclosing type literal then runs the shared index
constraint and duplicate-index-signature diagnostics in upstream order.

Supported parameters are identifier parameters with explicit type annotations,
including optional, initialized, rest, `this`, `new`, and parameter-property
forms. Unsupported branches fail with `NotSupportedException`: decorators,
binding patterns, computed names, missing parameter annotations, JSDoc parameter
checks, async return-type checking, and non-void generator return-type checking.

The independent verifier lives in `eng/verify/checksignature` and compares the
diagnostic code, category, UTF-8 byte range, message key, text, file, flags,
arguments, message chain, and related information against the pinned Go
`checkSignatureDeclaration` and `checkTypeLiteral` implementations over
identical temporary projects.
