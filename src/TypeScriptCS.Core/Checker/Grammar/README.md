# Checker grammar slice

This directory ports independent syntax-checking functions from
`.reference/TypeScript/tsc/internal/checker/grammarchecks.go`, pinned to
microsoft/TypeScript v7.1.2 commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`. The translation follows the Go
implementation under the Apache License 2.0; modifications are documented in
each source file header.

`Checker.Grammar.cs` is a partial `TypeScriptCS.Checker.Checker` slice. It uses
the existing `Error`, `AddDiagnostic`, `AddErrorOrSuggestion`, and
`NewDiagnosticForNode` helpers from `Checker/Expressions/CheckerDiagnostics.cs`.
It does not define a second diagnostic model. Grammar diagnostics retain the
upstream message code and key, message arguments, category, skipped-on-no-emit
flag, related information, and UTF-8 byte offsets. Grammar errors are suppressed
when the source file has parse diagnostics, except for the upstream
`checkGrammarAwaitOrAwaitUsing` and `checkGrammarYieldExpression` paths that
intentionally report regardless of parse errors.

The implemented functions cover these independent groups:

- Grammar diagnostic entry points: `grammarErrorOnFirstToken`,
  `grammarErrorAtPos`, `grammarErrorOnNode`, and
  `grammarErrorOnNodeSkippedOnNoEmit`.
- Modifiers and decorators: `checkGrammarModifiers`, obvious illegal modifier
  and decorator reporting, modifier ordering and duplication, `async`,
  constructor and parameter-property checks, legacy accessor decorator
  pairing, and `NodeCanBeDecorated`.
- Functions and parameters: `checkGrammarForDisallowedTrailingComma`,
  `checkGrammarTypeParameterList`, `checkGrammarParameterList`,
  `checkGrammarForUseStrictSimpleParameterList`,
  `checkGrammarFunctionLikeDeclaration`, `checkGrammarArrowFunction`,
  `checkGrammarMethod`, `checkGrammarForGenerator`, and
  `checkGrammarYieldExpression`.
- Accessors and declarations: `checkGrammarAccessor`,
  `doesAccessorHaveCorrectParameterCount`, `getAccessorThisParameter`,
  `GetSetAccessorValueParameter`, `checkGrammarBindingElement`,
  `checkGrammarVariableDeclarationList`, `checkGrammarAwaitOrAwaitUsing`,
  `checkGrammarForDisallowedBlockScopedVariableStatement`,
  `checkGrammarForEsModuleMarkerInBindingName`,
  `checkGrammarNameInLetOrConstDeclarations`, constructor type-parameter and
  type-annotation checks, `checkGrammarProperty`,
  `checkAmbientInitializer`, `checkGrammarIndexSignatureParameters`,
  `checkGrammarIndexSignature`, `checkGrammarTypeOperatorNode`,
  `checkGrammarComputedPropertyName`, `checkGrammarMetaProperty`,
  `checkGrammarExportDeclaration`, `CheckGrammarTypeOnlyNamedImportsOrExports`,
  `checkGrammarImportAttributeValues`, `checkGrammarImportAttributesType`,
  `checkGrammarTypeArguments`, `checkGrammarForAtLeastOneTypeArgument`,
  `checkGrammarTaggedTemplateChain`, `checkGrammarNumericLiteral`, and
  `checkGrammarBigIntLiteral`.

The translation keeps short-circuit order. In particular, a rest parameter or
optional parameter error prevents later strict-mode errors, function-like
checks stop after the first failing phase, modifier checks return immediately
for the first illegal token, and index-signature type validation runs only after
all structural parameter checks succeed. The slice preserves nil-versus-empty
list behavior where observable and treats both Go nil and zero-length slices as
empty in length checks.

The grammar functions consume the shared `Checker` context initialized by
`Checker.NewChecker(Program)`: `CompilerOptions`, `LanguageVersion`, `ModuleKind`,
and `LegacyDecorators`. Diagnostic suppression calls the shared
`Checker.HasParseDiagnostics` helper. Accessor arity and index-key validation call
the existing `Signatures.GetAccessorThisParameter` and
`ObjectTypes.IsValidIndexKeyType` implementations instead of defining duplicate
members. Const-like variable detection, parameter-property detection, and
line-break scanning reuse the shared `Flow.IsVarConstLike`,
`Binder.IsParameterPropertyDeclaration`, and `StringUtil.ContainsLineBreak`
implementations. Optional emit-format and source-file-metadata providers preserve
exact
`Program.GetEmitModuleFormatOfFile` and `Program.GetSourceFileMetaData` behavior
for the standalone differential verifier; when absent, the grammar slice uses
the shared compiler options and `ProgramGraphModes` extension fallback. The
grammar slice has no constructor and does not allocate or infer types on its own.
Index-signature and computed-name decisions call the existing Checker
type/expression helpers; unsupported expression or type families continue to
fail through that slice's explicit boundaries instead of receiving synthetic
types or diagnostics.

The independent verifier is in `eng/verify/checkgrammar`. It compiles against the
real main project and the `CheckGrammarVerifier` friend assembly only. The
remaining functions in `grammarchecks.go` (regular-expression rescanning,
private-identifier binding, JSX checks, heritage/for-in-of/object-literal
families, import-call/module-format checks, ambient statement traversal,
top-level `.d.ts` declaration checks, and mapped-type member checks) are not yet
ported in this directory. They should be added as separate verified slices rather
than stubbed here.
