# JSDoc bounded-view performance verification

Apache-2.0 modifications for TypeScriptCS. The implementation under test is derived
from Microsoft TypeScript v7.1.2 at commit
`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`, especially
`.reference/TypeScript/tsc/internal/parser/jsdoc.go`, `parser/parser.go`, and
`scanner/scanner.go`.

This verifier exercises the real `TypeScriptCS.Core` project through its unique
assembly identity `DocPerfVerifier`. `DocPerfVerifierFriend.targets` injects only
the build-scoped `InternalsVisibleTo("DocPerfVerifier")` grant on the project
reference; no production project file is changed and no reflection, dynamic
code, or unsafe code is used to reach production internals.

## Bounded source view

`Parser.ParseJSDocComment` reuses the scanner's original immutable UTF-8 backing
buffer. During one comment parse, `Scanner.SetTextEnd(end - 2)` restricts the
active scanner range to the same prefix that Go obtains with `sourceText[:end-2]`;
it does not copy, encode, decode, or replace the source string. All parser and
scanner offsets remain absolute UTF-8 byte offsets into the original source.
Restoration first expands the active range back to the saved source end and then
rewinds the saved scanner state.

JSDoc token scans, JSDoc at-sign lookahead, the binary-source fallback, and
comment-directive detection use the active `_end` bound instead of the backing
buffer length. The `@see` URL-prefix check and the opening `/**` check inspect
the bounded byte view directly. `Parser.Utf8ByteLength` uses the same UTF-8
replacement fallback as `ScannerUTF8.Encode` so JSDoc byte lengths need no
temporary encoded array; ASCII `SliceUtf8` calls return a direct substring,
while non-ASCII slices retain the exact encode/decode byte-slicing path.

## Verification coverage

- Thirteen whole-file JS/TS fixtures are sent to a Go oracle compiled from the
  pinned upstream files. The oracle and C# parse the complete source, resolve
  every node with JSDoc, and compare complete AST/JSDoc trees, list ranges, flags,
  text, UTF-8 positions, lazy/eager caches, and diagnostics.
- Fixtures cover a 64 KiB ASCII prefix, Unicode and CRLF/BOM offsets, comments
  adjacent to the `*/` boundary, `@see` URLs, inline links, malformed defaults,
  default expressions at EOF (including an unclosed comment), Unicode whitespace,
  48 mixed lazy/eager comments, and a long multiline comment.
- Direct scanner checks verify zero-copy bounds, original-byte lifetime,
  `end - 2` termination for JSDoc token and comment-text scans, rejection of
  invalid limits, and exact restoration of every scanner/parser state field,
  including managed reference identity.
- A raw-byte JSDoc case with invalid `0xFF` bytes before and inside the comment
  checks that tag positions and root spans stay in original UTF-8 byte offsets.
- `Parser.Utf8ByteLength` is compared with `ScannerUTF8.Encode(...).Length`
  for all 65,536 individual UTF-16 code units, including lone surrogates, plus
  mixed surrogate sequences and supplementary characters.
- Allocation gates require zero managed bytes for 2,048 bounded scanner-view
  iterations and fewer than 1,000,000 managed bytes for 32 `ParseJSDocComment`
  calls over a 1 MiB source. The current run allocates 0 and 27,392 bytes
  respectively (856 bytes per comment parse).

## Usage

Run through the standard offline verifier runner:

```powershell
pwsh eng/verify/run.ps1 -Name docperf -UpstreamRoot .reference/TypeScript/tsc/internal
```

Or directly:

```powershell
dotnet build eng/verify/docperf/DocPerfVerifier.csproj -c Release -m:1 -nr:false
dotnet eng/verify/docperf/bin/Release/net11.0/DocPerfVerifier.dll `
  --upstream .reference/TypeScript/tsc/internal `
  --oracle eng/verify/docperf/upstream-oracle/main.go
```

The existing paired verifiers remain authoritative for the production parser
and raw-byte surfaces:

```powershell
pwsh eng/verify/run.ps1 -Name jsdocparser,sourcebytes `
  -UpstreamRoot .reference/TypeScript/tsc/internal
```

## Hono graph allocation comparison

The real project benchmark was run on the locked 157-file Hono input with
`-Corpus hono -Warmup 1 -Batches 1` before the change and `-Batches 3` after the
change. Both runs verified exact Go/C# workload equivalence with digest
`13813a3b0e419804cbe1df7e05c2dac2fc8becb1a4a66bfa24dcc16cd6905b40`.

| Hono measurement | Before | Final median | Change |
| --- | ---: | ---: | ---: |
| C# graph load allocated bytes | 380,267,896 | 156,492,544 | -223,775,352 (-58.85%) |
| C# full-graph bind allocated bytes | 30,134,400 | 30,134,400 | unchanged |
| C# load + bind allocated bytes | 410,402,296 | 186,626,944 | -223,775,352 (-54.53%) |

The allocation delta removes 54.53% of total C# graph-load/bind allocation while
leaving the bound graph digest unchanged. Elapsed times depend on host load and
are not used as a gate; managed allocation counters and workload equality are.
