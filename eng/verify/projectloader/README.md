# Project loader verifier

Apache-2.0 modifications of microsoft/TypeScript v7.1.2
(`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`).

`ProjectLoaderVerifier` independently exercises the `TsOptions.Projects` entry
points over the production config parser and file-discovery implementation. It
builds temporary project trees, runs the C# loader and the real upstream Go
`tsoptions` package against equivalent trees, and compares normalized snapshots.

The differential covers config-file, source-file, raw-JSON, missing-file, and
inherited projects; literal and wildcard file ordering; compiler options after
inheritance; project references and resolved reference paths; inherited source
files; and diagnostic file identity, code, arguments, order, and UTF-8 byte
ranges. It also parses real command-line flags through both production parsers
and checks existing-option overrides of inherited values, explicit raw-null
resets, and raw-JSON API overlays. Direct checks cover cache reuse, reloads
against changed files, raw-API literal-file behavior, wildcard watch
directories, and reference-resolution helpers.

The verifier writes its Go module under the system temporary directory, executes
it offline with Go 1.27.4, and removes temporary inputs on completion. Run it
through the repository verification runner or directly:

```powershell
pwsh eng/verify/run.ps1 -Name projectloader -UpstreamRoot .reference/TypeScript/tsc/internal
```
