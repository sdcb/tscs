# Per-binder traversal visitor verification

This verifier covers the per-instance traversal visitor used by
`TypeScriptCS.Binder.Binder.BindEachChild`. The implementation source is
microsoft/TypeScript v7.1.2 commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`, upstream path
`.reference/TypeScript/tsc/internal/binder/binder.go`, where each pooled
`Binder` retains its own `bindFunc` across resets.

Run it through the repository verifier with the pinned upstream internal path:

```powershell
pwsh eng/verify/run.ps1 -Name binderperf -UpstreamRoot .reference/TypeScript/tsc/internal
```

Run the framework build directly:

```powershell
dotnet build eng/verify/binderperf/BinderPerfVerifier.csproj -c Release -m:1 -nr:false
dotnet eng/verify/binderperf/bin/Release/net11.0/BinderPerfVerifier.dll `
  --upstream .reference/TypeScript/tsc/internal
```

The checks establish that a binder creates one `Visitor` delegate, that the
delegate targets only its owning binder, that two binders never share it, and
that `Reset` preserves it while clearing binding state. Nested traversal and a
reentrant pooled `BindSourceFile` call verify that the cached delegate remains
usable without sharing binder state. Repeated traversal of a probe node through
the real `Binder.Bind` path must pass the identical delegate and allocate no
managed memory on the binding thread. A collected weak reference to a source
file bound through the pool confirms that reset does not retain it. Real parser
and binder fixtures cover
TypeScript declarations and JavaScript CommonJS binding across repeated runs.
Parameter-index checks cover first-position, later-position, nested, missing,
and duplicate-identity cases for Go `slices.Index` semantics.

Full semantic equivalence remains enforced by the repository differentials:

```powershell
pwsh eng/oracle/graph-corpus/run-graph-corpus.ps1 -Bind `
  -VueRoot '<vue-root>' -HonoRoot '<hono-root>' -Upstream .reference/TypeScript/tsc/internal
pwsh eng/oracle/bind-js/run-bind-js.ps1 -Upstream .reference/TypeScript/tsc/internal
```

The project has the unique assembly name `BinderPerfVerifier` and references
the real Core project through `ProjectReference`. `BinderPerfFriend.targets`
supplies the exact build-scoped `InternalsVisibleTo` grant.
