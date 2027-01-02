# Checker structured object relations verification

Apache-2.0 modifications: standalone verification documentation for the
TypeScriptCS class, interface, and generic-object relation slice.

This project references the real `TypeScriptCS.Core` project and exercises
`Checker/Relations` for class and interface structure, generic-reference
variance, type-parameter constraints, recursive member checks, private and
readonly properties, optionality, and generic relation cache keys. It uses the
dedicated internal access grant `CheckStructRelVerifier`.

The verifier builds matching synthetic class, interface, and generic type graphs
in C# and in the pinned Go `checker` package through a temporary read-only Go
overlay. For every source/target pair it compares assignability, subtyping,
strict subtyping, identity, and comparability, and records relation cache sizes
after each pair. Explicit, implicit, independent, constrained, nested, and class
generic-object shapes are included, together with deferred-reference resolution,
single-base normalization, cyclic generic type-argument graphs, and constrained
generic relation cache keys. The cyclic regression requires the support preflight
to terminate by checker type identity and the real identity relation to resolve
through the Go-derived recursive relation cache.

Run from the repository root:

```powershell
pwsh eng/verify/run.ps1 -Name checkstructrel -UpstreamRoot ../upstream/tsc/internal
```

The manifest declares pinned inputs relative to
`.reference/TypeScript/tsc/internal`. Go runs offline with
`GOTOOLCHAIN=go1.27.4`, `GOWORK=off`, and `GOPROXY=off`. The upstream tree is
never modified.
