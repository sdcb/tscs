# Scanner rescan differential verification

Apache-2.0 modifications. Ported from Microsoft TypeScript v7.1.2
(commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`), `internal/scanner/scanner.go`,
`internal/scanner/scanner_test.go`, and `internal/scanner/regexp.go`.

This verifier compares the real `src/TypeScriptCS.Core/Scanner` implementation with the
pinned upstream Go scanner. It builds both probes at run time under `artifacts/rescan/`:

- The Go probe is a generated `main` package with a generated module and `-overlay`
  bridge file. It imports the real upstream `internal/scanner`, `internal/ast`, and
  `internal/core` packages without modifying the read-only upstream tree.
- The C# probe is a generated `net11.0` project that references the current repository's
  real `src/TypeScriptCS.Core/TypeScriptCS.Core.csproj` project and calls the actual scanner
  methods, including internal escape and identifier entry points. Internal access is granted
  only to the `TypeScriptCS.Rescan.Probe` assembly by
  `src/TypeScriptCS.Core/Scanner/RescanVerification.cs`. The project reference carries the
  complete Core assembly and its embedded bundled resources once, so the probe compiles the
  real project instead of linking a partial source tree.

Both probes consume the same `cases.json` and emit normalized JSON results. Text is
represented as UTF-16 code units so Go WTF-8 lone-surrogate sentinels and C# lone UTF-16
surrogates compare without JSON replacement. Token kind, flags, full start, token start,
token end, value, source text, diagnostics, and diagnostic arguments are preserved.

Build and run from the repository root:

```powershell
dotnet build eng/verify/rescan/TypeScriptCS.Rescan.Verify.csproj -c Release -m:1 -nr:false
dotnet eng/verify/rescan/bin/Release/net11.0/TypeScriptCS.Rescan.Verify.dll --upstream .reference/TypeScript/tsc/internal
```

The verifier sets `GOTOOLCHAIN=go1.27.4`, `GOWORK=off`, `GOPROXY=off`, and builds the
C# probe with `-m:1 -nr:false`. It adds no packages or third-party tools. The generated
Go module uses the upstream module's `go.sum` and the already-cached dependencies required
by the real scanner packages, so verification runs offline.

## Coverage

The deterministic corpus currently contains 1,932 cases:

- Output-sensitive rescans: `ReScanLessThanToken`, `ReScanGreaterThanToken`,
  `ReScanTemplateToken`, `ReScanAsteriskEqualsToken`, `ReScanHashToken`, and
  `ReScanQuestionToken`, including invalid-precondition crash parity.
- JSX scanners and rescans: `ScanJsxTokenEx`/`ScanJsxToken`, `ReScanJsxToken`,
  `ScanJsxIdentifier`, `ScanJsxAttributeValue`, and `ReScanJsxAttributeValue`, with
  multiline policy, whitespace, conflict markers, Unicode, and raw attribute strings.
- JSDoc: `ScanJSDocToken`, `ScanJSDocCommentTextToken` with and without backticks, and
  `CanFollowJSDocAt`.
- Literal offsets: `GetStringLiteralSourceOffset` across raw and template contents,
  every byte offset boundary, CR/LF/CRLF template normalization, Unicode, octal/hex,
  extended Unicode escapes, surrogate pairs, lone surrogates, invalid escapes, and EOF.
- Escape scanning: string and template escapes through public scans and direct internal
  `ScanEscapeSequence` calls with string, regular-expression, Annex B, Unicode-mode, and
  atom-escape flag combinations. This covers the currently implemented regular-expression
  escape branches and `RegExpGroupName` identifier escape behavior without calling the
  unimplemented `ReScanSlashToken` entry point.
- Template sequences: heads, middles, tails, tagged-template error suppression, invalid
  escapes, line normalization, and multi-interpolation scanning.
- Deterministic mixed-token samples across regular scans, JSX, and JSDoc.

## Artifacts and mismatch reports

Each run creates `artifacts/rescan/<timestamp>-<pid>/` containing the generated Go and
C# probes, `cases.json`, both result files, and `report.txt`. When a difference is found,
the tool exits with code 1 and minimizes each reported repro with batch delta debugging:
text runes are removed in chunks while preserving the mismatch, then prescan counts and
literal value offsets are reduced. `report.txt` includes the minimized configuration,
JSON-escaped source text, UTF-8 byte length, and Go/C# outcomes; minimized cases and all
original mismatches are also written as JSON. The default minimizes up to 12 mismatches;
use `--max-repros <n>` to change the limit.

No product source is changed by this tool.
