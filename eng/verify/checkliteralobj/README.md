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

Twenty-two real parser/binder fixtures run in strict and loose null modes. The Go
oracle emits 1,338 observations compared line-for-line with the C# transcript,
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
- const-context propagation from an enclosing array and assertion into object
  literals, including readonly nested literal properties;
- literal computed string/number names, late-bound symbol links, wide computed
  names, string index creation, component declarations, and subtype-reduced
  index value unions;
- spread folding, mixed left/right property order, right-hand overriding,
  `ContainsSpread`, override diagnostics TS2783/TS2785, and regular clones;
- contextual interface and `object` typing, literal-preserving versus widened
  property types, and contextual element lookup;
- duplicate-name grammar diagnostics (TS1117) checked at exact UTF-8 byte ranges;
- fresh excess-property detection, matching assignment, regular-clone assignment
  bypassing excess checks, string-index acceptance, and empty-object acceptance.

Regularization observations call the production
`GetRegularTypeOfObjectLiteral` relation entry point and assert that it returns
the same cached type as `GetRegularTypeOfObjectLiteralCore`.

TypeScriptCS stores the internal symbol-name sentinel as UTF-16 U+00FE, while
the Go compiler uses raw byte 0xFE. The verifier's transcript encoder normalizes
that one sentinel to its upstream byte so identity comparisons remain meaningful
without changing either production representation.

Direct C# assertions separately require the critical flag, type, property,
index, diagnostic, and relation outcomes. Five unsupported paths are checked for
explicit `NotSupportedException` failures: object-literal methods, accessors,
discriminated union contextual types, and dynamic computed-property contextual
lookup, plus non-const type assertions. The former shorthand identifier and
dynamic computed-name negative assertions were promoted to real Go differential
fixtures.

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
and assignability outcomes; object-literal methods/accessors, inference contexts,
dynamic computed contextual lookup, destructuring assignments, and
union-discriminant contextual selection remain upstream gaps until their owning
checker slices land. `Checker/Relations.GetRegularTypeOfObjectLiteral` delegates
to `GetRegularTypeOfObjectLiteralCore`; the existing `checkrelations` verifier
is also run as a regression check for this wiring.
