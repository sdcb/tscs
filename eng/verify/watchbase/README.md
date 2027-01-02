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
- `ProgramGraphWatchDriver`: real-VFS watch events routed through the ignore
  filter and event accumulator, configuration mtime/event checks, relevant-file
  filtering, full `ProgramGraph` reconstruction, incremental snapshot transition,
  affected-file collection, build-info restore, and `tsbuildinfo` persistence.
  Real temporary files exercise sequential and
  batched edits, non-source and ignored events, new included files, new imports,
  deleted dependencies, overflow rediscovery, include and compiler-option changes,
  invalid-config retention/recovery, and global-scope expansion. Every rebuilt
  graph is compared with an independent full `ProgramGraphLoader` build.
- `DiskWatchSession`: the Windows `ReadDirectoryChangesW` overlapped-I/O backend,
  per-directory `EventList` queues, the upstream 50 ms minimum / 500 ms maximum
  resettable-latch debounce, directory-watch reconciliation, watch-root
  termination/overflow rescan, and cancellation cleanup. Integration checks use
  real temporary directories and native file notifications for edits, creation,
  deletion, configuration changes, directory removal/recreation, and cold restart
  from persisted build info. A controlled clock verifies debounce coalescing,
  minimum delay completion, and maximum-wait firing without timing sleeps.

Go map iteration makes the retained original spelling non-unique only for the
`case-insensitive-ancestor-dedup` desired-directory case. That case requires Go
and C# to each match one of two literal singleton outcomes
(`/home/Repo/Project/Src` or `/home/repo/project/src`). Every other Go
differential sample remains exact JSON equality.

Run only this verifier from the repository root:

```powershell
pwsh eng/verify/run.ps1 -Name watchbase -UpstreamRoot .reference/TypeScript/tsc/internal
```

The verifier is framework-only (`supportsAot: false`). It also performs direct
checks for concurrent event aggregation, watcher ID stability, and desired-dir
resolution through the mainline `OsVfs.FS()` implementation on a temporary real
directory.

## Current watch-driver limits

`DiskWatchSession` currently implements the Windows `ReadDirectoryChangesW`
backend. The Linux inotify/fanotify, macOS FSEvents, and BSD kqueue backends are
not yet migrated; starting a disk session on a non-Windows host throws the
upstream unavailable-watcher error. Relevant events currently use the full
graph-build branch because the graph stage has no single-file
`ReuseProgram`/`UpdateProgram` fast path.

The graph stage also has no declaration emitter. Without a caller-supplied
`computeDtsSignature` provider, the driver selects the upstream version fallback
and adds a conservative reverse-reference closure over the incremental handler
result, so dependency cycles and reference-only changes cannot miss consumers.
This can include more transitive dependents than a checker-backed declaration
signature build. Supplying a signature provider selects the exact
`AffectedFilesHandler` shape-pruned behavior. Content mappers, project
references, checker-dependent const-enum alias invalidation, and JavaScript /
declaration emit are not yet wired into this driver. Build-info restore and
`tsbuildinfo` persistence are wired through `GraphIncrementalBuilder`.
