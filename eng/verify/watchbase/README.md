# Watchbase verifier

Apache-2.0 modifications of microsoft/TypeScript v7.1.2 (commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`). This verifier covers the portable
watch slice in `TypeScriptCS.Core.Watch` against the read-only Go implementation
under `.reference/TypeScript/tsc/internal`.

The Go oracle uses `go test -overlay` to add verification-only tests to the
upstream packages while replacing their existing test files in the temporary
overlay view. The upstream tree is never modified. Differential cases cover:

- `fswatch/event.go`: per-path coalescing, delete/create transitions, monotonic
  sequence cutoffs, watch-root flags, first-error latching, and atomic drains.
- `fswatch/watcher.go`: directory containment, direct-child checks, path
  rebasing, and suffix joining.
- `execute/watchmanager`: ignore filtering, directory coverage, recursive-level
  upgrades, ancestor fallback, case-insensitive canonical deduplication,
  reconciliation requests, and accumulated event overflow.
- `project/watch.go` and watch URI conversion: resolution-lookup glob mapping,
  typings globs, external path aggregation, network path omission, recursive
  relative-pattern configuration, and watcher reference counts.

Run only this verifier from the repository root:

```powershell
pwsh eng/verify/run.ps1 -Name watchbase -UpstreamRoot .reference/TypeScript/tsc/internal
```

The verifier is framework-only (`supportsAot: false`). It also performs direct
checks for concurrent event aggregation, watcher ID stability, and desired-dir
resolution through the mainline `OsVfs.FS()` implementation on a temporary real
directory.
