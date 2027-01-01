# Public lexical scanning API verification

This verifier calls `TypeScriptCS.Public.Scanning` from a separate `PublicScanVerifier` assembly through the real `TypeScriptCS.Core` project reference. It has no `InternalsVisibleTo` access and exercises only the four public types: `SourceScanner`, `ScanOptions`, `ScanToken`, and `ScanDiagnostic`.

Source basis: microsoft/TypeScript v7.1.2, commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`, `.reference/TypeScript/tsc/internal/scanner/scanner.go`. Apache-2.0 modifications: original public API verifier and lifecycle checks.

The verifier checks:

- All eight committed Go scanner snapshots for token kind, UTF-8 byte start and end offsets, decoded token text, diagnostic code, diagnostic UTF-8 byte range, and terminal `EndOfFile` behavior.
- UTF-8 copy safety: input bytes are overwritten immediately after construction while scanning still uses the original bytes and byte offsets.
- Raw byte offsets: the invalid `0xff` snapshot retains original byte offsets even though token text uses the U+FFFD replacement character.
- Diagnostics with formatted arguments, including message text and severity.
- Token lifetime: saved text, range, kind, and diagnostics remain readable after advancing, resetting, and disposing the scanner.
- Options: trivia inclusion, standard and ESNext option acceptance, and JSX-sensitive `</` tokenization.
- Lifecycle: reset after completion, idempotent disposal, null argument validation, and `ObjectDisposedException` after disposal.

Run directly from the repository root:

```powershell
dotnet build eng/verify/publicscan/PublicScanVerifier.csproj -c Release -m:1 -nr:false
dotnet eng/verify/publicscan/bin/Release/net11.0/PublicScanVerifier.dll
```

Run through the shared offline verifier harness, including NativeAOT:

```powershell
pwsh eng/verify/run.ps1 -Name publicscan -UpstreamRoot .reference/TypeScript
pwsh eng/verify/run.ps1 -Name publicscan -UpstreamRoot .reference/TypeScript -Aot
```

The manifest requires the read-only upstream scanner, AST kind/token flags, core language variant and script target, and diagnostics sources. This verifier validates lexical scanning only; it does not claim that parsing, type checking, or compilation is complete.
