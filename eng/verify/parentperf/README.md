# Parent visitor verification

This verifier covers the per-parser `Ast.Visitor` cache used by
`Parser.OverrideParentInImmediateChildren` and `Parser.SetParentFromContext`.
The implementation source is upstream
`.reference/TypeScript/tsc/internal/parser/parser.go` at TypeScript v7.1.2
commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`.

Run it through the repository verifier with the locked upstream internal path:

```powershell
pwsh eng/verify/run.ps1 -Name parentperf -UpstreamRoot ../upstream/tsc/internal
```

The check establishes that each parser instance creates one visitor delegate,
that the delegate targets only its owning parser, and that recreating parser
state does not replace it. It exercises immediate-child linking, grandchild
isolation, cross-parser `CurrentParent` isolation, the upstream single-slot
reentrant behavior, and parent links across real parsed fixtures. A read-only
Go overlay runs the upstream parser on the same fixtures and compares every
node's kind, UTF-8 offsets, parent index, and parent-link result.
