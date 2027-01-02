# CheckDiagVerifier

Apache-2.0 modifications: this verifier exercises the `Checker/Diagnostics` slice
against the pinned Microsoft TypeScript v7.1.2 Go implementation. It parses and
binds minimal TypeScript programs, resolves primitive/literal type annotations and
literal initializers, and compares TS2322/TS2820/TS2345/TS2678 diagnostics,
UTF-8 byte ranges, message chains, related information, checker-local storage,
diagnostic output capture, deterministic sorting, and resolved empty/property
anonymous-object to primitive TS2322 reporting. Eight expression-bodied arrow
fixtures also compare upstream return elaboration: matching assignments, contextual parameters,
primitive/literal/union targets, parenthesized returns, nested arrow returns,
and object-literal properties elaborated inside the arrow return expression.

The Go oracle is compiled through a temporary read-only overlay of the upstream
`checker` package. The verifier never modifies the upstream tree and runs Go
offline with `GOTOOLCHAIN=go1.27.4`, `GOWORK=off`, and `GOPROXY=off`.

Run from the repository root:

```powershell
pwsh eng/verify/run.ps1 -Name checkdiag -Upstream ../upstream/tsc/internal
```

The project assembly name is `CheckDiagVerifier`, matching its exact
`InternalsVisibleTo` grant in `src/TypeScriptCS.Core/Checker/Diagnostics/AssemblyInfo.cs`.

## Explicit slice boundaries

The production slice covers the checker-wide error/suggestion storage, deferred
and global diagnostics, node error ranges, assignment/comparability relation
diagnostics, relation error chains, spelling suggestions, and sorting through
`Ast.DiagnosticsCollection`. Diagnostic type names and serialization are
delegated to the shared `Checker/TypeDisplay` implementation; the same
`SerializationLevel` suppresses nested diagnostics during display. Resolved
empty anonymous objects and basic-property anonymous objects (including optional
properties) use the real TypeDisplay spelling when assigned to primitive targets.
Bare anonymous allocations without a type-literal symbol or resolved members are
rejected explicitly as unresolved objects.

`Checker.GetDiagnostics` and `Checker.GetSuggestionDiagnostics` are wired to
real source checking and are compared through `CheckSourceVerifier`; this
verifier no longer carries the old negative assertions for those entries. The
wired `Checker/SourceChecking` path invokes the unused-identifier phase when
the unused compiler options or suggestion collection activate it. Relation
diagnostics beyond basic empty and basic-property anonymous objects to primitive
targets remain explicit boundaries:
primitive-to-object targets, wrapper objects, outer callable-signature
compatibility chains, generics, mapped types, and JSX. Arrow elaboration covers
expression-bodied arrows with unannotated parameters, source-return resolution,
the union of target call-signature returns, recursive return-expression
elaboration, TS6502 return-type guidance, and the upstream global Promise/Awaited
lookup used by the TS1356 async suggestion. The standalone verifier mirrors the
no-Promise resolver state, so TS1356 emission with a real Promise global is not
differentially exercised here. Block-bodied arrows and arrows with annotated
parameters deliberately decline elaboration, matching upstream; any outer
signature-chain formatting for those declines remains in the existing
compatibility-pyramid boundary. Type aliases and symbol printing, enum
formatting, context-sensitive symbol display, and instantiable-type formatting
constraints are also outside this slice. Nested relation elaboration is reported
through the production delegation to `Checker/Relations`; object, array/tuple,
did-you-mean, excess/missing property, and related-diagnostic behavior is
compared against the real Go Program by `CheckRelationsVerifier`.
