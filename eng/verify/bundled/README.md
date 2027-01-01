# Bundled resource verification

Source: microsoft/TypeScript v7.1.2 (`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`),
`tsc/internal/bundled/bundled_test.go`, `embed.go`, and `embed_generated.go`.

Apache-2.0 modifications: this verifier checks the real
`TypeScriptCS.Core` assembly instead of compiling a copy of the bundled
sources. It uses no reflection or dynamic code; the Core project grants internal
access to the `BundledVerifier` assembly for resource inspection.

`BundledVerifier` checks all 116 bundled declaration files one by one:

- the upstream file bytes, manifest byte length, manifest SHA-256, and embedded
  resource SHA-256 all match;
- embedded bytes equal upstream bytes exactly;
- the decoded `bundled:///` file-system read re-encodes to the same upstream
  bytes;
- the upstream and manifest inventories both contain the same 116 names;
- `CopyrightNotice.txt` matches upstream and `VerifyIntegrity` validates the
  embedded legal and metadata resources from `bundled.sha256`.

Run the complete repeatable check from the repository root:

```powershell
pwsh eng/verify/bundled/verify.ps1
```

The script performs an ordinary Release solution build, `dotnet pack` of
`TypeScriptCS.Core`, builds and runs `BundledVerifier`, publishes the CLI for
`win-x64` with NativeAOT and runs `tscs --version`, then publishes and runs the
verifier itself with NativeAOT so embedded resource reads are exercised in the
native image. Warnings, including `IL` and `AOT` diagnostics, fail the script.

Optional parameters are `-Configuration`, `-Upstream <tsc/internal/bundled>`,
and `-Artifacts <directory>`. The default upstream path is the sibling
`../upstream/tsc/internal/bundled` directory. Build and publish outputs are
written under the ignored `artifacts/verify/bundled` directory; no binaries or
caches are committed. On Windows the script narrows `PATH` inside its own
process to system directories plus dotnet, Git cmd, and PowerShell so
ILCompiler's `vcvarsall` `where` lookup is not disrupted by unrelated shell
entries.
