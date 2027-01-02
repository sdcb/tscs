# Checker calls verification

Apache-2.0 modifications of `microsoft/TypeScript` v7.1.2 (commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`). This verifier references the real
`TypeScriptCS.Core` project and exercises `src/TypeScriptCS.Core/Checker/Calls`
with parsed and bound TypeScript declarations and call expressions.

The Go oracle is overlaid only into a temporary build of the read-only upstream
checker package from `.reference/TypeScript/tsc/internal`. The transcript
compares 273 observations covering signature collection from a callable object
type, candidate ordering across symbols and literal-specialized signatures,
type-argument-free overload selection, optional/rest/void/trailing-comma and
incomplete-call arity, subtype and assignable applicability, fixed-tuple rest
and trailing rest-array tuple positions, explicit `this`, fallback candidate selection, combined
overload-failure signatures, call-chain signature caching, and unknown
signature results. Receiver applicability also covers an unresolved receiver
identifier resolving through `CheckIdentifier` to the unknown/error `any` type
and matching the Go upstream applicability result.
Untyped and error call targets are tested positively through resolve-call entry
points, including real TS2304 diagnostics, argument traversal, cached any and
unknown signature identity, and candidate output counts.

Seven unsupported paths are also checked to fail explicitly: spread arguments,
generic candidates, explicit type arguments, optional calls, failed
diagnostic-reporting resolution, construct signatures, and `new` expressions.

Run from the repository root:

```powershell
pwsh eng/verify/run.ps1 -Name checkcalls -UpstreamRoot ../upstream/tsc/internal
```

The default documented upstream example is
`.reference/TypeScript/tsc/internal`. Go runs offline with `GOTOOLCHAIN=go1.27.4`,
`GOWORK=off`, and `GOPROXY=off`; no upstream file or repository source is
modified by the verifier.
