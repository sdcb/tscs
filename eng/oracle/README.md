# TypeScript Go oracle and differential harness

This directory builds a reference oracle from a read-only Go compiler checkout.
Its portable default root is repository-root-relative
`.reference/TypeScript/tsc`, with the migrated internal source rooted at
`.reference/TypeScript/tsc/internal`. The lock is `microsoft/TypeScript` tag
`v7.1.2`, commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`. The upstream tree
is never modified. The lock scopes verification to the Go build inputs rather
than to whichever paths a local checkout happens to materialize: the four
module-root files, `cmd/**`, and `internal/**`, excluding `testdata` directories
and build directories or outputs. This selects exactly 5,389 files in both a
sparse checkout and a complete `tsc` checkout, including its `testdata` tree.
Every build verifies the selected file count, total byte length, scoped tree
SHA-256, and critical source hashes recorded in `lock/upstream-lock.json`. The
repository identity and Go directive agree with the root `upstream.lock.json`;
that lock inventories `.reference/TypeScript/tsc/internal`, while this lock
covers the module root, `cmd`, and `internal` build inputs without tests or
build artifacts.

The scanner and parser oracles compile directly against the locked upstream
`.reference/TypeScript/tsc/internal/scanner` and
`.reference/TypeScript/tsc/internal/parser` packages through a nested module
path. They observe real Go API calls without reimplementing scanner or parser
behavior. The CLI oracle is the locked upstream `cmd/tsc` binary itself.

## Toolchain

Go 1.27 or newer is required. The scripts set `GOTOOLCHAIN=local`,
`GOWORK=off`, `GOPROXY=off`, and `GOSUMDB=off`; they never download a toolchain or
module and refuse Go 1.26 and older. Discovery order is `-Go`, `ORACLE_GO`,
`go` on `PATH`, then cached Go toolchains under `$GOPATH/pkg/mod/golang.org`.
The build records the actual toolchain in ignored
`artifacts/bin/build-info.json`.

## Layout

- `cases/`: authored scanner, parser, and CLI case manifests.
- `artifacts/inputs/scanner/`, `artifacts/inputs/parser/`, and
  `artifacts/inputs/cli/`: generated input bytes.
- `artifacts/reference/go/`: generated Go reference outputs, committed for diffing.
- `artifacts/candidates/`: ignored candidate outputs.
- `artifacts/bin/`: ignored local binaries and build metadata.
- `artifacts/work/`: ignored transient working directories.
- `.scratch/`: ignored staging modfile and local probes.

All generated inputs and outputs stay under `artifacts`; no absolute source path
is embedded in a result. Inputs are regenerated from `cases/` on every normal
run. `.gitattributes` keeps generated inputs byte-exact, pins reference JSON to
LF, and suppresses a Git conflict-marker false positive for the intentional
scanner fixture.

## Scanner result format

`scanner-oracle` writes one JSON document per input. Offsets are internal UTF-8
byte offsets, matching the Go scanner's `string` slicing:

- `fullStart`, `pos`, `end`: byte offsets from `TokenFullStart`, `TokenStart`,
  and `TokenEnd`.
- `kind`: numeric `ast.Kind` (`int16` value as JSON integer); `kindName` has the
  `Kind` prefix removed to match the C# port convention.
- `flags`: numeric `ast.TokenFlags` (`int32` bits).
- `textHex`, `valueHex`: exact UTF-8 bytes of `TokenText()` and `TokenValue()`.
- `text`, `value`: readable JSON strings; invalid UTF-8 is lossily rendered as
  U+FFFD, so compare the hex fields for byte-exact checks.
- `diagnostics`: locale-independent `{code,pos,length}` callbacks raised during
  that `Scan()` call.

`value` intentionally records the scanner's retained `tokenValue` even for
tokens where Go does not clear it. All tokens up to and including the first
`EndOfFile` are emitted. `--include-trivia` sets `skipTrivia=false`; `--variant`
accepts `standard` or `jsx`; `--target` accepts the lowercase `ScriptTarget`
names from `none` through `latest-standard`.

## Parser result format

`parser-oracle` calls `parser.ParseSourceFile` directly with a logical,
host-independent file name `/oracle/input.ts` or `/oracle/input.tsx`. Its
`--script-kind` option accepts `ts` or `tsx`; the Go parser derives the language
variant from that script kind. Every offset is an internal UTF-8 byte offset.

- `sourceFile` is a recursive pre-order tree in `ast.Node.ForEachChild` order.
  Every node records numeric `kind`, prefix-free `kindName`, `pos`, `end`, and
  numeric `flags` (`ast.NodeFlags`), followed by its `children` array.
- Optional semantic fields appear only when present in Go: `modifierFlags`,
  `tokenFlags`, `templateFlags`, exact `text`/`textHex`, template
  `rawText`/`rawTextHex`, `operatorKind`/`operatorKindName` for prefix and
  postfix expressions, and `containsOnlyTriviaWhiteSpaces` for JSX text.
- Parser-synthesized missing identifiers and tokens are emitted with their
  ranges and flags, so recovery structure is compared along with valid nodes.
- `diagnostics` preserves Go order and records `code`, numeric `category`,
  `categoryName`, `pos`, `end`, and the default-English formatted `message`.

The tree includes syntactic children returned by `ForEachChild`; lazy JSDoc
nodes and the source file's separate JSDoc diagnostic arrays are not traversed.

## Build and regenerate reference results

From the repository root in PowerShell 7:

```powershell
pwsh ./eng/oracle/scripts/build-oracle.ps1 -Upstream .reference/TypeScript/tsc
pwsh ./eng/oracle/scripts/generate-inputs.ps1
pwsh ./eng/oracle/scripts/run-cases.ps1 `
  -ScannerExe ./eng/oracle/artifacts/bin/scanner-oracle.exe `
  -ParserExe ./eng/oracle/artifacts/bin/parser-oracle.exe `
  -TscExe ./eng/oracle/artifacts/bin/tsc.exe `
  -ResultsDir ./eng/oracle/artifacts/reference/go
```

`build-oracle.ps1` and `verify-upstream.ps1` accept `-Upstream`; passing an
explicit checkout path leaves the portable default and committed lock unchanged.
`build-oracle.ps1` also accepts `-Go`. It creates only a staging
`.scratch/oracle.mod` to redirect the nested module; the locked upstream
directory remains read-only. The committed `go.mod` replacement also uses only
the portable repository-root path `../../.reference/TypeScript/tsc`; before
building the probes, `build-oracle.ps1` resolves the module and both oracle
packages with `go list` through the staging modfile and rejects any result that
does not match the explicit `-Upstream` directory. On non-Windows hosts
executable names omit `.exe`.

## Differential run

Run any candidate tools that implement the scanner and parser JSON protocols
and the same `tsc` command line through the shared harness:

```powershell
pwsh ./eng/oracle/scripts/run-cases.ps1 `
  -ScannerExe <candidate-scanner-oracle> `
  -ParserExe <candidate-parser-oracle> `
  -TscExe <candidate-tsc> `
  -ResultsDir ./eng/oracle/artifacts/candidates/csharp
pwsh ./eng/oracle/scripts/compare-results.ps1 `
  -CandidateDir ./eng/oracle/artifacts/candidates/csharp
```

The comparator parses JSON semantically and reports field paths such as
`/tokens/12/flags`, `/sourceFile/children/0/pos`, `/diagnostics/0/code`, or
`/emitted/0/sha256`, followed by the expected and actual values. CLI results
capture exit code, raw stdout/stderr hashes and text, input hashes, and emitted
file bytes as base64 plus a readable text rendering.

## Included minimal cases

Scanner cases cover keyword classification, operators and numeric bases/flags,
escaped keywords, UTF-8 byte offsets with CRLF, string and JSDoc flags,
unterminated literals, trivia emission, conflict markers, JSX vs standard
`</` handling, and the non-text binary marker. The 16 parser cases cover binary
precedence and literal flags, prefix/postfix operators, optional chains, type
relations, generic arrows, tagged templates and object spread, tuple types,
nested TSX elements, fragments, spread attributes, TSX generic arrows, and four
TS plus two TSX error-recovery inputs. CLI cases cover `--version`, successful
`--noEmit`, ESNext JavaScript emission, and a type diagnostic with exit code 2.

This first slice deliberately drives raw `Scanner.Scan()` only. Contextual
rescans (`ReScanSlashToken`, template middles/tails, JSX text/identifier/attribute
entry points, and JSDoc token APIs) and parser-backed scanner sequences are not
yet exposed by the scanner oracle CLI. The parser oracle currently covers
`ParseSourceFile` only, not `ParseIsolatedEntityName`, incremental parsing, or
separate JSDoc diagnostics; those are recommended follow-up slices.

## Source and license note

The locked upstream compiler is Apache-2.0 licensed. The files added here are
an original oracle harness and carry Apache-2.0 modification notices in source
comments; they do not modify or vendor the upstream Go implementation.
