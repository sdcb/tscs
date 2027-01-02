# PublicwatchVerifier

Apache-2.0 modifications of `microsoft/TypeScript` v7.1.2 (commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`).

`PublicwatchVerifier` is the independent acceptance project for
`TypeScriptCS.Public.Watching`. Its unique assembly name matches the directory
and the precise `InternalsVisibleTo` grant in
`src/TypeScriptCS.Core/Public/Watching/AssemblyInfo.cs`.

The verifier references the real `TypeScriptCS.Core` project and exercises the
public API on a temporary Windows project through the real
`DiskWatchSession` and incremental graph driver. It verifies:

- initial graph exposure, single-consumer enforcement, read-only snapshots, and
  path spelling for real edits, additions, and deletions;
- changed-file and incremental affected-file sets across a local import;
- configuration parse failures that retain the previous graph and report
  detached diagnostics with UTF-8 byte positions, followed by explicit recovery;
- configuration-driven watch-directory reconciliation for a new include root;
- pending-wait cancellation that preserves the live session, lifetime
  cancellation, disposal while waiting, concurrent idempotent disposal, and
  zero armed native watches after cleanup;
- argument validation, missing project paths, invalid initial configuration,
  and the explicit Windows-only platform guard.

On non-Windows systems, the verifier checks that the public platform limitation
throws `PlatformNotSupportedException`; the real filesystem suite requires
Windows.

Run from the repository root:

```powershell
pwsh eng/verify/run.ps1 -Name publicwatch -UpstreamRoot .reference/TypeScript
```

The manifest pins the upstream Go sources used by the migrated slice and does
not invoke the Go toolchain. The verifier creates and removes its own temporary
projects and starts no background service.
