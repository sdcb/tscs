# Checker inference verification

Apache-2.0 modifications: standalone verification documentation for the
TypeScriptCS checker inference slice.

This verifier references the real `TypeScriptCS.Core` project and exercises the
production `Checker/Inference` slice together with the shared `Types`,
`Signatures`, `Relations`, `Expressions`, and `Calls` implementations. A narrow
`InternalsVisibleTo("CheckInferVerifier")` declaration in the inference module
grants access to internal inference contracts.

The C# transcript and an overlaid synthetic Go oracle use the same parsed and
bound source declarations. Both exercise real type parameters from function
declarations, identity and multi-parameter calls, candidate ordering and
priority replacement, contravariant collection, array references, literal
regularization and freshness, constraints and defaults on real declared type
parameters, common supertype or subtype selection, inference defaults, context
cloning and merging, fixing mapper behavior, contextual return inference,
parameter/return candidate priority, and instantiated signature types. Direct
checks cover `GetSignatureInstantiation` (including inferred return type
parameters), `InstantiateSignatureInContextOf`, isolated signature object types,
canonical signatures, and unique type-parameter renaming. Every transcript line
is compared exactly.

A separate C# negative check verifies that non-array rest inference, explicit
type-argument nodes, and implicit structural variance fail with
`NotSupportedException` until their upstream paths are ported. The temporary Go
overlay directory is removed after execution; the pinned upstream tree is never
modified.

Run from the repository root:

```powershell
pwsh eng/verify/run.ps1 -Name checkinfer -UpstreamRoot ../upstream/tsc/internal
```

The manifest declares the pinned inputs under
`.reference/TypeScript/tsc/internal`. Go runs offline with
`GOTOOLCHAIN=go1.27.4`, `GOWORK=off`, and `GOPROXY=off`.
