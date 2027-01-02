# Checker invocation verification

Apache-2.0 modifications of `microsoft/TypeScript` v7.1.2 (commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`). This verifier references the real
`TypeScriptCS.Core` project and exercises `src/TypeScriptCS.Core/Checker/Invocation`
through parsed, bound, and checked `CallExpression` nodes.

The Go oracle runs the pinned upstream compiler through temporary read-only
overlay hooks in `.reference/TypeScript/tsc/internal`. Both sides load a real
program from `tsconfig.json`, resolve the callee through symbol/type state,
check a selected call expression twice, resolve and read back its cached
signature, populate the signature-help candidate list, and emit the resulting
type, signature fields, full error diagnostic chain, and full suggestion
diagnostic chain. Cases cover fixed declarations and callable variable symbols, matching
and mismatching primitive, literal, union, `any`, and `unknown` arguments,
unresolved error calls with real TS2304/TS2552 diagnostics, `any`-typed untyped calls
and argument traversal, UTF-8 byte offsets, nested call return values,
property-access callees, fixed/optional/fixed-tuple/array-rest arity and
applicability, overload
selection and failure chains, inferred generic calls, constrained type
parameters, contextual generic return inference, explicit type arguments,
explicit `this`, nullable/unknown callees with TS2721/TS2722/TS2723/TS18046,
property-access calls, and void/union/literal return types.

Optional-chain cases cover check-smoke-style direct optional calls, nullable
parameter and receiver unions, Hono-style `options?.skip?.(path)` and nested
inner/outer chains, Vue-style optional property and element calls, generic
optional calls, overload and arity failures, untyped and unresolved callees, and
propagation of the optional result into an accepted union-typed outer parameter.
The invalid union-argument relation-elaboration chain remains a gap owned by
`Checker/Relations`.

Deprecated-call cases compare TS6387 and TS6385 suggestion text, category,
UTF-8 ranges, message arguments, related `@deprecated` tags, and sorting against
Go. They cover direct and namespace functions, Unicode names, Vue-style
deprecated function-valued exports, Hono-style factory methods and callback
parameters, property and element calls, generic instantiations, defaults, rest,
optional callbacks, explicit `this`, predicates, overload selection, and
optional calls to deprecated members.

Array-rest cases cover both the no-lib non-array rest path through
`getSpreadArgumentType` and real global `Array` references with element-type
mismatches. Explicit boundary checks confirm that generic non-array rest
inference, spread arguments, non-callable targets (including optional non-callable
targets), tuple-rest and binding-pattern deprecated signature display, and
deprecated signatures beyond the default truncation budget fail explicitly
rather than returning fabricated types or diagnostics.

Run from the repository root:

```powershell
pwsh eng/verify/run.ps1 -Name checkinvoke -UpstreamRoot ../upstream/tsc/internal
```

Go runs offline with `GOTOOLCHAIN=go1.27.4`, `GOWORK=off`, and `GOPROXY=off`;
no upstream file or repository source is modified by the verifier.
