# File discovery verifier

Apache-2.0 modifications of microsoft/TypeScript v7.1.2
(`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`).

`FileDiscoveryVerifier` is the standalone verification assembly for
`TypeScriptCS.Core/TsOptions/FileDiscovery`. It runs the actual C# tsconfig
parser and file-discovery entry point against an in-memory rooted filesystem,
then compares file order and literal-file counts with the read-only upstream Go
implementation through `oracle/main.go`.

Coverage includes default hidden/package-folder behavior, explicit include and
exclude specs, extension-priority groups and legacy declaration/JS siblings,
JSON module and JSON-include rules, `.min.js` handling, case-sensitive and
case-insensitive deduplication, default output/declaration directory excludes,
Windows rooted paths, paths escaping the base directory, Unicode `?` matching,
and symlink following with cycle deduplication. Direct checks cover supported
extension group identity/order, extra extensions, unclaimed filtering, spec
diagnostics, matched-spec helpers, and excluded-directory checks.

The manifest supplies the read-only upstream internal directory and this
directory's `oracle/main.go`. The verifier writes its temporary Go module under
the system temp directory, forces offline Go 1.27.4 execution, and removes the
temporary directory when done:

```powershell
pwsh eng/verify/run.ps1 -Name filediscovery -UpstreamRoot .reference/TypeScript/tsc
```

For repository-local runs, pass `--upstream <path-to-tsc/internal>` directly to
the built verifier when invoking it outside `run.ps1`. No upstream files are
modified.
