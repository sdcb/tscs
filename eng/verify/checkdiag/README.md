# CheckDiagVerifier

Apache-2.0 modifications: this verifier exercises the `Checker/Diagnostics` slice
against the pinned Microsoft TypeScript v7.1.2 Go implementation. It parses and
binds minimal TypeScript programs, resolves primitive/literal type annotations and
literal initializers, and compares TS2322/TS2820/TS2345/TS2678 diagnostics,
UTF-8 byte ranges, message chains, related information, checker-local storage,
diagnostic output capture, deterministic sorting, and resolved empty/property
anonymous-object to primitive TS2322 reporting.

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

`Checker.GetDiagnostics` is now wired to real source checking and is compared
against the Go oracle by `CheckSourceVerifier`; this verifier no longer carries
the old negative assertion for that entry. `Checker.GetSuggestionDiagnostics`
also enters real source checking and explicitly reaches its `checkUnusedIdentifiers`
boundary on supported non-declaration files. Relation diagnostics beyond basic
empty and basic-property anonymous objects to primitive targets remain explicit boundaries:
primitive-to-object targets, structured members, wrapper objects, signatures,
generics, mapped types, and JSX. Type aliases and symbol printing, enum
formatting, context-sensitive symbol display, and instantiable-type formatting
constraints are also outside this slice. Nested relation elaboration is reported
through the production delegation to `Checker/Relations`; object, array/tuple,
did-you-mean, excess/missing property, and related-diagnostic behavior is
compared against the real Go Program by `CheckRelationsVerifier`.
