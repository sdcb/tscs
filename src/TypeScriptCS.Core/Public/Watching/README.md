# Public project watching

Apache-2.0 modifications of `microsoft/TypeScript` v7.1.2 (commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`). This facade follows the upstream
Go watch and incremental graph behavior under
`.reference/TypeScript/tsc/internal/execute`, `.reference/TypeScript/tsc/internal/fswatch`,
and `.reference/TypeScript/tsc/internal/diagnosticwriter`.

`TypeScriptCS.Public.Watching.ProjectWatcher.Watch` opens a cancellable,
single-consumer `ProjectWatchStream` backed by the real Windows directory watch
session, `ProgramGraphWatchDriver`, and incremental graph snapshot. It arms the
initial watches before returning and exposes the initial file graph through
`ProjectWatchStream.FileNames`. If the initial configuration already has parser
diagnostics, the first stream event is a `ConfigurationError` containing detached
diagnostic snapshots; a later valid reload reports recovery.

```csharp
await using ProjectWatchStream stream = ProjectWatcher.Watch(
    "app",
    new ProjectWatchOptions { CurrentDirectory = "." });

await foreach (ProjectWatchEvent change in stream)
{
    if (change.IsConfigurationError)
    {
        // The retained or initial loaded graph remains available in change.FileNames.
    }
    else
    {
        // Inspect change.ChangedFiles, change.DeletedFiles, and change.AffectedFiles.
    }
}
```

Each emitted event is an immutable snapshot. `GraphChanged` reports the current
graph in upstream program order, existing files added or edited in
`ChangedFiles`, removed graph files in `DeletedFiles`, and the incremental
downstream set in `AffectedFiles`. Paths preserve the graph's rooted, normalized
display spelling. Cycles that do not affect the graph or configuration are not
emitted.

When a configuration reload fails, the stream emits `ConfigurationError` with
detached English `ProjectDiagnostic` snapshots in loader order, retains the
current loaded graph, and keeps watching. The first successful rebuild after
that state emits `GraphChanged` with `RecoveredFromConfigurationError == true`
and clears `HasConfigurationError`. Diagnostic snapshots retain numeric codes,
categories, messages and chains, internal UTF-8 byte ranges, and the upstream
line and UTF-16 character columns.

Cancellation is explicit at two levels. The token passed to `Watch` controls the
stream lifetime and stops the native watches when cancelled. The token passed to
`GetAsyncEnumerator` or `await foreach` cancels a pending wait while leaving the
session running. Disposing the stream, disposing the enumerator, or leaving an
`await foreach` loop stops all native watches and waits for cleanup. Disposal is
idempotent and concurrent callers await the same cleanup task. A stream permits
only one enumerator.

Windows is required. On other operating systems, `Watch` throws
`PlatformNotSupportedException` before opening project files or watches. No
service or external process is started.

This API observes the source-loading graph and incremental bookkeeping stage.
It does not automatically type-check files or emit JavaScript or declaration
files, and it is not a claim that those compiler stages are complete. The
existing production watch driver retains its configured incremental build-info
persistence behavior.
