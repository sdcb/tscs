# Checker signature relations verification

Apache-2.0 modifications: standalone verification documentation for the
TypeScriptCS related-signature comparison slice.

This project references the real `TypeScriptCS.Core` project and exercises the
production sources under `src/TypeScriptCS.Core/Checker/Relations/` for call and
construct signature relations, including the existing signature comparison
helpers and relation caches. It uses the dedicated internal access grant
`CheckSignRelVerifier`.

The verifier constructs matching synthetic callable-type graphs in C# and in the
pinned Go `checker` package through a temporary Go overlay. For each pair it
compares assignability, subtyping, strict subtyping, identity, and comparability,
plus relation cache counts after each pair and at the end. Scenarios run in both
`strictFunctionTypes: false` and `strictFunctionTypes: true` modes and cover:

- parameter direction in both directions, return covariance and `void` targets;
- callback parameters, explicit `this` parameters, and method-declaration
  bivariance;
- rest parameters, optional parameters, and strict-arity differences;
- top signatures and the `anyFunctionType` wildcard;
- source and target overload matrices;
- empty signature lists and pairwise comparison for instantiated types sharing
  a symbol;
- abstract constructors and public/protected/private constructor visibilities;
- generic contextual instantiation, constraint/default matching, type-parameter
  counts, and signature identity.

Run from the repository root:

```powershell
pwsh eng/verify/run.ps1 -Name checksignrel -UpstreamRoot ../upstream/tsc/internal
```

The manifest declares the pinned inputs under
`.reference/TypeScript/tsc/internal`. Go runs offline with `GOTOOLCHAIN=go1.27.4`,
`GOWORK=off`, and `GOPROXY=off`.
