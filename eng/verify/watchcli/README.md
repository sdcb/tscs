# Watch CLI verifier

Apache-2.0 modifications of `microsoft/TypeScript` v7.1.2 (commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`). Sources:
`.reference/TypeScript/tsc/internal/execute/tsc.go`,
`.reference/TypeScript/tsc/internal/execute/watcher.go`, and
`.reference/TypeScript/tsc/internal/execute/tsc/emit.go`.

`WatchCliVerifier` verifies the restricted Windows-only
`tscs --watch --listFilesOnly -p tsconfig.json` preview as a real child process.
The CLI calls `ProjectWatcher.Watch`, which owns the production
`DiskWatchSession` and real Windows directory notifications. The verifier
compares every reported file list against a fresh upstream Go CLI built from
the read-only source and run with `--listFilesOnly -p tsconfig.json`.

Upstream Go rejects `--watch` combined with `--listFilesOnly` with diagnostic
TS6370. The local preview is a deliberately narrow extension that only reports
the source-loading file graph; it does not type-check files or emit JavaScript
or declarations. Unsupported combinations include full watch compilation,
`--build`/`-b`, source-file watch, implicit tsconfig search, `-w`, repeated
options, extra options or files, the legacy trailing `--watch` order, and
non-Windows hosts.

Standard output uses UTF-8 without a byte-order mark and LF line endings. Each
snapshot starts with a deterministic header and contains a complete file list:

```text
tscs-watch: event=initial
tscs-watch: files
<absolute path, in Go program order>
tscs-watch: end files=N
```

Later successful cycles emit
`tscs-watch: event=graph-changed config-reloaded=false recovered=false` (the
flags track configuration reloads and recovery). A corrupt configuration emits
`tscs-watch: event=config-error config-reloaded=true`, formatted diagnostics of
the same shape as `--listFilesOnly`, and the retained file list. File contents
are reported again after a modification so consumers can observe that a real
watch cycle completed even when the file set did not change.

The verifier checks help and fail-closed option validation, the upstream Go
TS6370 boundary, exact Go/C# file-list equality for initial and plain listings,
source modification, adding and deleting a file whose name contains a space,
configuration corruption with retained files, configuration recovery, clean
Ctrl+Break shutdown with exit code 130, and both `-p` and `--project` forms. An
idle interval checks both quiet output and bounded CPU time to catch busy
polling. On non-Windows hosts the verifier checks the portable fail-closed
platform boundary; native watch events require Windows because the production
disk backend is Windows-only.

Run it through the repository runner:

```powershell
pwsh eng/verify/run.ps1 -Name watchcli -UpstreamRoot .reference/TypeScript/tsc/internal
```

The verifier runs Go offline with `GOTOOLCHAIN=go1.27.4`, `GOWORK=off`, and
`GOPROXY=off`. It is marked AOT-compatible and uses `ArgumentList` rather than
shell command strings so arguments and paths remain reproducible across hosts.
