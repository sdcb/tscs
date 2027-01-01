# Scanner differential verification

This verifier runs the real `TypeScriptCS.Scanner.Scanner` from `src/TypeScriptCS.Core` against the committed Go scanner snapshots in `eng/oracle/artifacts/reference/go/scanner` and their raw inputs in `eng/oracle/artifacts/inputs/scanner`.

Source basis: microsoft/TypeScript v7.1.2, commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`, `.reference/TypeScript/tsc/internal/scanner/scanner.go`, `.reference/TypeScript/tsc/internal/ast/kind_generated.go`, and the committed Go oracle snapshots. Apache-2.0 modifications: original differential verifier harness.

For each reference document the verifier checks:

- `schemaVersion`, `offsetUnit` (`utf8-byte`), `inputName`, `inputSha256`, and the options (`variant`, `target`, `skipTrivia`).
- Token count, `index`, full-start/start/end UTF-8 byte offsets, numeric `kind`, prefix-free `kindName`, `flags`, UTF-8 `textHex` and `valueHex`, and per-scan diagnostics (`code`, `pos`, `length`) in order.
- `EndOfFile` is the single final token on both sides, and scanning stops there.

The default run uses the eight committed scanner cases. Use `--inputs <dir>` and `--reference <dir>` to point at another pair of directories, or `--artifacts <dir>` to select an alternate oracle artifacts root containing `inputs/scanner` and `reference/go/scanner`. Every `*.json` snapshot in the reference directory is processed in ordinal file-name order, and the tool exits non-zero if any case fails. Up to 20 differences per case are printed.

From the repository root:

```powershell
dotnet build eng/verify/scanner/ScannerVerifier.csproj -c Release -m:1 -nr:false
dotnet eng/verify/scanner/bin/Release/net11.0/ScannerVerifier.dll
```

Alternative batch directories:

```powershell
dotnet eng/verify/scanner/bin/Release/net11.0/ScannerVerifier.dll --inputs .scratch/scanner-batch/inputs --reference .scratch/scanner-batch/reference
dotnet eng/verify/scanner/bin/Release/net11.0/ScannerVerifier.dll --artifacts eng/oracle/artifacts
```

## Current raw-byte gap

The verifier drives the scanner through the existing `SetText(string)`, `TokenText()`, and `TokenValue()` API. That API decodes input bytes to a .NET string and re-encodes token text as UTF-8, so invalid UTF-8 bytes cannot be preserved. Seven of the eight committed cases match; `binary-marker` intentionally fails because raw `0xff` becomes `U+FFFD` (`efbfbd`) and the UTF-8 offsets after it shift. The verifier reports this as a failure and exits with status 1 rather than skipping or normalizing it.

When `Scanner` exposes `SetTextBytes(ReadOnlySpan<byte>)` and `TokenTextBytes()`, switch `SetInputText` to `SetTextBytes` and `ReadTokenTextBytes` to `TokenTextBytes`. The expected result after that switch is 8 of 8 cases passing without changing any reference snapshot.

This verifier reads the committed oracle artifacts and the real Core project. It does not modify the product, the upstream Go source, or the oracle snapshots; build outputs are ignored and disposable.
