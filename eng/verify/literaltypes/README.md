# Literal-expression and primitive-check verification

Apache-2.0 modifications of `microsoft/TypeScript` v7.1.2
(commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`) for TypeScriptCS.

This verifier references the real `TypeScriptCS.Core` project and parses its expression
inputs through the production `Parser.ParseSourceFile` entry. The resulting AST nodes are
passed directly to `Checker/Expressions` to compare against the pinned Go checker through a
temporary overlay of the upstream package.

The expression matrix covers null, string, no-substitution template, numeric, bigint,
boolean, parenthesized, prefix/postfix update, conditional, `typeof`, non-null assertion, and
primitive binary expressions. Binary coverage includes arithmetic, exponentiation, bitwise and
shift operators, compound assignment result selection, relational and equality comparisons,
logical `&&`/`||`, nullish coalescing `??`, assignment, and comma expressions. It verifies type
flags, object flags, type identity and allocation order, intrinsic names, literal values
(including numeric bit patterns), fresh/regular links, signed zero, infinities, negative bigint
values, subtype-reduced conditional unions, non-nullable filtering, and unary results for
`+`, `-`, `~`, `!`, `++`, and `--` under strict and loose null checking.

Template coverage includes constant numeric/string evaluation, nested templates, freshness of
evaluated template literals, runtime `string` fallback, template literal type creation,
cross-product union expansion, flat placeholder normalization, const-assertion context,
element-access template context, and string literals matched by pattern placeholders. The
entity-backed matrix verifies that `CheckTemplateExpression` uses the shared `Checker.Evaluate`
path for constant variables, arithmetic combinations, parenthesized initializers, and preserved
non-evaluation of non-constant substitutions. Additional context fixtures cover parenthesized
element-access arguments, nested array, spread, property-assignment, and `as const` propagation,
string-literal contexts, and generated template-literal and union contextual types. The
context matrix parses real variable declarations with literal/union/string annotations and
checks direct versus contextual typing, branch and short-circuit propagation, assignment
context, `as const`, template freshness regularization, and template/string-literal union
reduction. Contextual freshness is preserved or stripped according to the upstream
`IsLiteralOfContextualType` rules.

Regular-expression coverage parses real regex literals and checks that `RegularExpressionLiteral`
dispatch returns the checker's `GlobalRegExpType` by identity across repeated checks without
re-running grammar diagnostics. The diagnostic matrix compares unknown, duplicate, target-gated,
and mutually exclusive flags; pattern syntax errors; unicode-property spelling suggestions with
related information; multiple errors at distinct starts; UTF-8 byte offsets after multibyte
prefixes; unterminated literals; and suppression when parser diagnostics already exist. Target
cases cover ES2017/ES2018, ES2021/ES2022, ES2023/ES2024, and pattern modifiers at ES2024/ES2025.

The diagnostic matrix compares checker diagnostics and suggestions by numeric code, UTF-8 byte
range, category, formatted message, related information, count, and sorted order for strict and
loose null checking. It also runs a `TypeOnly` pass to verify that equality-overlap diagnostics
are suppressed without suppressing the other expression diagnostics. Covered diagnostics include
unreachable truthiness, null/non-null errors, arithmetic operand errors, boolean bitwise
suggestions, equality overlap (`TS2367`), relational and boolean-addition compatibility
(`TS2365`), unused comma operands (`TS2695`), always-nullish and unreachable nullish-coalescing
operands (`TS2871`, `TS2869`), increment/decrement reference checks, and assignment left-hand-side
reference checks. The suggestion collection covers constant-shift simplification (`TS6807`),
including positive shift counts, remainder normalization, nested constant right operands, and
negative counts. Diagnostics and suggestions are stored in the real `Ast.DiagnosticsCollection`.

The boundary matrix constructs a real parsed template expression with five ten-member union
substitutions (cross-product size 100,000). It verifies that `Checker/Expressions` delegates to
the shared `TupleTypes.CheckCrossProductUnion(Type[])` implementation, returns the checker error
type, and reports upstream diagnostic 2590 at the template expression's exact UTF-8 range in
both strict and loose modes.

The primitive-check matrix independently compares `MaybeTypeOfKind`,
`IsTypeAssignableToKind`, `IsTypeAssignableTo`, `GetTypeFacts`, `GetUnaryResultType`,
`GetNonNullableType`, `GetNonNullableTypeIfNeeded`, `IsNullableType`, literal/comparison base
mapping, definitely-falsy/truthy filtering, and base-constraint kind queries over primitive singletons, literal types,
fresh/regular boolean literals, nullable unions, `typeof`'s eight-member union, and other
primitive unions.

The unknown-like matrix compares strict and loose `IsUnknownLikeUnionType` state and
assignability against Go's `isUnknownLikeUnionType` and `IsEmptyAnonymousObjectType`. It parses
a real TypeScript corpus containing `undefined | null | {}` annotations, canonical reordering,
duplicate reduction, extra string constituents, and non-matching unions. The object scene then
constructs mainline type-literal, anonymous, signature, and index-signature shapes to verify the
structured membership predicate: empty anonymous and type-literal objects match, unresolved lazy
anonymous objects do not, non-empty properties and call/index signatures do not, and upstream's
`anyFunctionType` exclusion is preserved. Raw unions verify the exact undefined-then-null
constituent order, every union path checks the lazy computed and unknown-like object flags,
member mutation checks cached results, and the strict assignability matrix checks the shared
`relater.go` shortcut for primitive, object, signature-bearing, and function sources plus
structured object-to-object relations. Because the minimal oracle parses without binder
symbols, non-empty bound type-literal shapes are constructed through the shared AST symbol and
checker type APIs in both C# and Go.

The main expression oracle uses literal conditions without callable/Promise truthiness checks
so the minimal checker harness does not require library-backed global object types. The
separate diagnostic matrix verifies the binary diagnostics implemented by this slice, including
formatted `TypeToString` overlap messages. Nullish mixing (`TS5076`) is verified through the full
Program oracle in `eng/verify/checkbinary`, because the minimal literal-oracle harness does not
initialize the signature machinery required by unparenthesized logical operands.

The Go oracle is compiled offline with Go 1.27.4 (`GOPROXY=off`, `GOWORK=off`) using a
temporary `-overlay` JSON file. The overlay adds the oracle hook to the upstream `checker`
package inside the Go build's virtual filesystem, so the read-only upstream tree is never
modified. The temporary module is removed when the verifier exits.

From the repository root:

```powershell
dotnet build src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -m:1 -nr:false --disable-build-servers
dotnet build eng/verify/literaltypes/LiteralTypesVerifier.csproj -c Release -m:1 -nr:false --disable-build-servers
dotnet eng/verify/literaltypes/bin/Release/net11.0/LiteralTypesVerifier.dll --upstream .reference/TypeScript/tsc/internal
```

`verify.json` supplies the offline upstream and Go manifest expected by
`eng/verify/run.ps1`.

Current explicit boundaries:

- Tagged templates, optional-chain context propagation, calls/arguments, array/object literals,
  decorators, JSX, binding-pattern contextual types, and unresolved identifier symbols are outside
  this expression slice.
- Template literal matching covers primitive and literal placeholders with the upstream inferred
  segment allocation; intersection placeholders, string-mapping intrinsics, generic index
  placeholders, and template-to-template inferred placeholder checks fail explicitly.
- Contextual type lookup covers annotations on variable-like initializers, conditional and
  supported binary operands, parentheses/non-null wrappers, and assertion/satisfies nodes.
- Diagnostic coverage is the matrix listed above plus the full-Program operator matrix in
  `eng/verify/checkbinary`. Assignment assignability for resolved references, callable/Promise
  and thenable known-truthy checks, enum type display, and destructuring assignments remain
  later-slice work.

## Checker/Diagnostics integration contract

Expression diagnostics route through the shared `Checker/Diagnostics` storage. The verifier uses
the dedicated `LiteralTypesVerifier` friend assembly to inspect these production surfaces:

- `Checker.Diagnostics` and `Checker.SuggestionDiagnostics`:
  `Ast.DiagnosticsCollection` storage.
- `Checker.CurrentNode`: active expression node used as the implicit diagnostic location.
- `Checker.AddDiagnostic`, `Checker.AddSuggestionDiagnostic`, and
  `Checker.AddErrorOrSuggestion`: collection routing while preserving canonical instances and
  suggestion category cloning.
- `Checker.NewDiagnosticForNode(Node, Message, params object?[])` and
  `Checker.Error(Node, Message, params object?[])`: node-to-UTF-8 range conversion through the
  shared AST/Binder range helpers.

Expression-specific diagnostic classifiers and operand/operator checks should remain in
`Checker/Expressions` and call the consolidated `Error`/collection surface. The verifier reads
diagnostics through `Checker.Diagnostics.GetDiagnostics()`, so that collection accessor and its
upstream sort order must remain available after integration.
