# Check literal object verification

Apache-2.0 modifications: standalone differential verification for the
`Checker/ObjectLiterals` slice ported from Microsoft TypeScript v7.1.2
(`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`). The pinned upstream input is
`.reference/TypeScript/tsc/internal`.

The verifier uses the unique assembly name `CheckLiteralObjVerifier`, references
the real `TypeScriptCS.Core` project, and is the sole target of the exact
`InternalsVisibleTo("CheckLiteralObjVerifier")` declaration in
`src/TypeScriptCS.Core/Checker/ObjectLiterals/AssemblyInfo.cs`. It uses no
reflection or dynamic code.

Forty-one real parser/binder fixtures (80 fixture runs; two omitted-optional-discriminant
fixtures run under strict null checks only) compare with the Go oracle. The Go
oracle emits 2,356 observations compared line-for-line with the C# transcript,
including type IDs and allocation counts relative to a shared deterministic
checker initialization. Coverage includes:

- plain and nested object literals, fresh flags, regular cache identity, and
  recursive removal of freshness from nested property types;
- property initializers evaluated through the real expression pipeline:
  numeric, string, bigint, boolean, null, unary, binary, conditional, and
  template expressions, plus UTF-8 text;
- shorthand identifier properties and identifier-derived computed names through
  the merged identifier-expression slice, including nullable and literal-union
  flow narrowing;
- `as const` readonly properties and preserved regular literal property types;
- non-const type assertions inside object-literal property initializers, including
  asserted property type identity and fresh object-literal flags;
- const-context propagation from an enclosing array and assertion into object
  literals, including readonly nested literal properties;
- literal computed string/number names, late-bound symbol links, wide computed
  names, string index creation, component declarations, and subtype-reduced
  index value unions;
- spread folding, mixed left/right property order, right-hand overriding,
  `ContainsSpread`, override diagnostics TS2783/TS2785, and regular clones;
- contextual interface and `object` typing, literal-preserving versus widened
  property types, and contextual element lookup;
- direct, shorthand, and omitted-optional-member discriminated object-literal
  contextual types with exact discriminated-context selection, token-order
  caching, and literal-valued member contextual typing in strict and loose modes;
- dynamic computed-property contextual lookup through constituent index-signature
  mapping;
- duplicate-name grammar diagnostics (TS1117) checked at exact UTF-8 byte ranges;
- fresh excess-property detection, matching assignment, regular-clone assignment
  bypassing excess checks, string-index acceptance, and empty-object acceptance.
- object-literal methods with explicit signatures, inferred returns, contextual
  untyped parameters, computed literal names, deferred body checking, signature
  ids, minimum argument counts, parameter types, return types, `if` return
  traversal, widened object-literal return types, and generic type-parameter
  return narrowing through the original `identity<T>(input: T): T` sample in
  both strict and loose Go comparisons;
- getter and setter declarations, inferred getter return types, merged accessor
  symbols, `void` for a getter missing a return, TS2378/TS2322 diagnostics, and
  exact accessor flags/check flags, including a getter returning an object
  literal that widens through the anonymous-object path;
- real `SourceChecker` Program scenes for valid and invalid object-method calls,
  inferred method returns, getter declarations, getter return errors, accessor
  pairs, valid/invalid omitted-optional-discriminant method contexts under a
  union type assertion, and the remaining property-read boundary.

Regularization observations call the production
`GetRegularTypeOfObjectLiteral` relation entry point and assert that it returns
the same cached type as `GetRegularTypeOfObjectLiteralCore`.

TypeScriptCS stores the internal symbol-name sentinel as UTF-16 U+00FE, while
the Go compiler uses raw byte 0xFE. The verifier's transcript encoder normalizes
that one sentinel to its upstream byte so identity comparisons remain meaningful
without changing either production representation.

Direct C# assertions separately require the critical flag, type, property,
signature, parameter, return, index, diagnostic, and relation outcomes. One
unsupported path is checked for an explicit `NotSupportedException` failure:
return statements nested in non-block/if control flow inside object-literal
member bodies. Generic type-parameter return narrowing is verified positively
through the complete Go differential transcript and direct type-parameter
identity assertions.

Both checker initializers materialize the three type-parameter constraint
sentinels in the same phase. This keeps allocation ids and circular-default
diagnostics aligned without omitting any transcript field.

The Go oracle runs offline with `GOTOOLCHAIN=go1.27.4`, `GOWORK=off`, and
`GOPROXY=off`. `oracle_hook.go` is added to a temporary module through Go's
`-overlay` facility; the upstream directory is never modified.

Run from the repository root with serialized MSBuild and no node reuse:

```powershell
dotnet build src/TypeScriptCS.Core/TypeScriptCS.Core.csproj -c Release -m:1 -nr:false --disable-build-servers
dotnet build eng/verify/checkliteralobj/CheckLiteralObjVerifier.csproj -c Release -m:1 -nr:false --disable-build-servers
dotnet exec eng/verify/checkliteralobj/bin/Release/net11.0/CheckLiteralObjVerifier.dll --upstream .reference/TypeScript/tsc/internal
```

Current explicit boundaries: rich TS2353/TS2561 relation diagnostics are not yet
reported by the relation slice, so the excess-property matrix verifies detection
and assignability outcomes. General property reads of object-literal accessors
still reach the `Checker/Symbols.getTypeOfAccessors` stub; accessor checking and
all object-literal-internal queries resolve through the dedicated accessor entry.
Return-bearing member bodies outside block/`if` traversal,
destructuring assignments, and inferential method inference remain explicit gaps
until their owning checker slices land. Full `SourceChecker` declaration
assignment of a fresh object literal to a union target still reaches the
separate `Relations.FindExcessPropertyForRelation` union-target boundary, so the
Program optional-discriminant scenes exercise the contextual entry through type
assertions while direct fixtures verify declaration contextual typing. Omitting
an optional discriminant narrows under `strictNullChecks`; in loose mode Go's
relation treats `undefined` as assignable to every literal constituent, leaving
the union unfiltered. Function-valued union members also expose the pre-existing
`Checker/Symbols` eager signature allocation difference (Go resolves signatures
lazily), so differential discrimination fixtures use literal-valued members and
Program scenes cover the contextual method signatures. `Checker/Relations.GetRegularTypeOfObjectLiteral` delegates
to `GetRegularTypeOfObjectLiteralCore`; the existing `checkrelations` verifier
is also run as a regression check for this wiring.

The Go oracle embeds a minimal `Program` adapter implementing only the emission
format query reached by method/accessor parameter collision checks; it replaces
no binder, checker, relation, or type algorithm. Deferred checks run through the
real upstream `checkDeferredNodes` queue only for fixtures marked deferred, so
the deferred fixture transcripts preserve upstream queue order. The oracle
initializer also seeds the upstream `contextFreeTypes` and
`discriminatedContextualTypes` maps used by discriminant selection.

Object-literal return and Program variable-initializer widening calls the shared
`Checker/Symbols/Checker.Symbols.Widening.cs` implementation. The companion
`checkwiden` verifier remains the full standalone widening regression suite.
