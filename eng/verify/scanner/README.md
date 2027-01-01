# Scanner differential verification

This verifier runs the real `TypeScriptCS.Scanner.Scanner` from `src/TypeScriptCS.Core` against the committed Go scanner snapshots in `eng/oracle/artifacts/reference/go/scanner` and their raw inputs in `eng/oracle/artifacts/inputs/scanner`.

Source basis: microsoft/TypeScript v7.1.2, commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`, `.reference/TypeScript/tsc/internal/scanner/scanner.go`, `.reference/TypeScript/tsc/internal/ast/kind_generated.go`, and the committed Go oracle snapshots. Apache-2.0 modifications: original differential verifier harness.

For each reference document the verifier checks:

- `schemaVersion`, `offsetUnit` (`utf8-byte`), `inputName`, `inputSha256`, and the options (`variant`, `target`, `skipTrivia`).
- Token count, `index`, full-start/start/end UTF-8 byte offsets, numeric `kind`, prefix-free `kindName`, `flags`, UTF-8 `textHex` and `valueHex`, and per-scan diagnostics (`code`, `pos`, `length`) in order.
- `EndOfFile` is the single final token on both sides, and scanning stops there.

The default run uses the eight committed scanner cases, and with no arguments it requires all eight committed case names to remain present. Use `--inputs <dir>` and `--reference <dir>` to point at another pair of directories, or `--artifacts <dir>` to select an alternate oracle artifacts root containing `inputs/scanner` and `reference/go/scanner`. Every `*.json` snapshot in the reference directory is processed in ordinal file-name order, and the tool exits non-zero if any case fails. Up to 20 differences per case are printed.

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

## Raw-byte fidelity

The verifier passes the original input bytes directly through `SetTextBytes(ReadOnlySpan<byte>)` and reads token source bytes through `TokenTextBytes()`, copying them before the next scan. This avoids any UTF-16 string round trip that could replace invalid UTF-8 bytes. All eight committed cases match, including the raw `0xff` byte and byte offsets in `binary-marker`, and the command exits with status 0.

## Regression checks

Run the built-in self-test to verify raw-byte fidelity and failure detection without modifying product code or oracle snapshots:

```powershell
dotnet eng/verify/scanner/bin/Release/net11.0/ScannerVerifier.dll --self-test
```

The self-test scans a lone raw `0xff` byte through the real scanner and checks the expected `NonTextFileMarkerTrivia` bytes and UTF-8 offsets. It then substitutes the old UTF-8 string round-trip bytes (`efbfbd`) and confirms that the comparator reports the byte replacement, the shifted token and EOF offsets, and the input hash difference. It also checks the failure exit-code mapping. The default run additionally rejects a committed snapshot directory that has lost any of the eight original scanner cases.

This verifier reads the committed oracle artifacts and the real Core project. It does not modify the product, the upstream Go source, or the oracle snapshots; build outputs are ignored and disposable.
