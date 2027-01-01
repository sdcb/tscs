# JavaScript, JSX, and JSDoc sample differential

Apache-2.0 modifications: original differential driver and deterministic sample
extractor for the locked microsoft/TypeScript v7.1.2 Go parser. The extractor
follows the upstream fourslash marker grammar, and the harness reuses the
existing `eng/oracle/parse-corpus` probes and coordinator. The upstream checkout
is read-only and is never modified.

This harness compares the real Go `parser.ParseSourceFile` result with the real
mainline C# `TypeScriptCS.Parser.Parser.ParseSourceFile` result over real
JavaScript, JSX, and JSDoc samples embedded in the locked upstream Go tree. It
does not use an alternate parser, reflection, dynamic code, or automatic success
filtering.

## Upstream sample sources

The locked upstream `tsc/testdata` directory is empty in the current checkout,
and `internal` contains no standalone `.js`, `.jsx`, `.mjs`, or `.cjs` files.
The real samples therefore live inside upstream Go test sources:

- `internal/fourslash/tests/*_test.go`: embedded fourslash test files whose
  `@Filename` extension is `.js`, `.jsx`, `.mjs`, or `.cjs`. The extractor
  evaluates the Go string constants, splits the fourslash units with upstream
  directive semantics, and removes named, range, and object markers using the
  marker grammar from `internal/fourslash/test_parser.go`.
- `internal/parser/parser_test.go`: the three JavaScript JSDoc reparse tests
  (`TestJSDocTypeSourceSurvivesReparse`,
  `TestJSDocTypeSourcePropagatesToConstructedReparse`, and
  `TestJSDocImportTypeParentChain`), the ten `@extends` heritage cases in
  `TestJSDocAugmentsHeritage`, and the twenty JavaScript-family cases in
  `TestCommonJSModuleIndicator` (the `.ts` row is outside this JavaScript slice).
- `internal/parser/testdata/fuzz/FuzzParser`: the three fuzz corpus entries whose
  script extension is `.js`, exported as source files and parsed with the
  probe's default source-file parse options.
- `internal/api/encoder/decoder_test.go`: the JSX metadata sample from
  `TestDecodeSourceFile_Metadata` (`const x = <div />;`).

Every generated sample is placed in `.scratch/parse-js/samples/`, and its
portable provenance, byte count, and SHA-256 are written to
`.scratch/parse-js/samples-manifest.tsv`. No generated sample or machine path is
committed. The manifest rows are deterministic for the locked upstream tree;
`BASELINE.md` records the canonical manifest digest for this slice.
The upstream lock excludes `testdata` directories from its tree digest, so the
three fuzz samples are additionally pinned by the per-sample SHA-256 values in
the generated manifest.

## Reuse of parse-corpus and dedicated C# assembly

`eng/oracle/parse-corpus` already provides a persistent Go probe that accepts
`.js`, `.jsx`, `.mjs`, and `.cjs` script kinds, a persistent C# probe protocol,
and a coordinator that performs strict preorder node and diagnostic comparison.
This harness reuses all of that tooling directly:

- `run-parse-js.ps1` runs `parse-corpus/run-parse-corpus.ps1 -GoOnly` to build
  and run the existing Go probe and produces the Go baseline report.
- The same existing `bin/diff-parser` executable performs the C#/Go comparison.
- `ParseJsCorpusProbe/ParseJsCorpusProbe.csproj` has the unique assembly name
  `ParseJsCorpusProbe`, which matches its directory. It links the existing
  `parse-corpus/ParseCorpusProbe/Program.cs` probe implementation instead of
  duplicating the protocol code.
- `src/TypeScriptCS.Core/Parser/JsCorpusVerification.cs` grants the dedicated
  `InternalsVisibleTo("ParseJsCorpusProbe")` access required by that probe. The
  shared `ParseCorpusProbe` identity is not borrowed.

The only new C# code is the linked probe project and the dedicated IVT boundary.
The Go probe and coordinator remain owned by `eng/oracle/parse-corpus` and are
not modified by this directory.

## Run

From the repository root with PowerShell 7:

```powershell
pwsh ./eng/oracle/parse-js/run-parse-js.ps1 `
  -Upstream .reference/TypeScript/tsc/internal `
  -Report eng/oracle/parse-js/.scratch/reports/compare.jsonl `
  -JsonSummary eng/oracle/parse-js/.scratch/reports/compare-summary.json `
  -MaxFailures 20 -MaxFieldDiffs 20
```

`-Upstream` accepts either the `tsc` root or its `internal` directory. When it
is omitted, the script selects the sibling `../upstream/tsc` checkout if present
and otherwise falls back to `.reference/TypeScript/tsc`. The script resolves the
offline Go 1.27 toolchain, sets `GOWORK=off`, `GOPROXY=off`, `GOSUMDB=off`, and
uses `dotnet build -c Release -m:1 -nr:false --disable-build-servers` for the
probe project. It never installs tools or accesses the network.

Useful options:

- `-SkipBuild` reuses built `bin/` tools and `ParseJsCorpusProbe` outputs.
- `-SamplesDir <path>` writes extracted samples to an explicit directory and
  keeps its manifest beside that directory.
- `-DumpDir <path>` writes complete per-file probe responses for inspection.
- `-MaxFiles`, `-MaxFailures`, `-MaxFieldDiffs`, `-ProgressEvery`,
  `-TimeoutSeconds`, `-ShowPasses`, and `-FailFast` are forwarded to the shared
  coordinator.

Exit code `0` means every extracted sample matched strictly; `1` means at least
one mismatch or probe failure was recorded; `2` indicates invalid configuration,
startup failure, or report I/O failure.

## Compared fields and limits

For every sample the shared coordinator compares:

- `scriptKind`;
- the complete `Node.ForEachChild` preorder with depth, child index, numeric
  kind, prefix-free kind name, UTF-8 byte `pos` and `end`, and node flags;
- every parse diagnostic, JavaScript diagnostic, and JSDoc diagnostic in order,
  including code, UTF-8 range, category, source, message key, and localized
  message.

The `parse-corpus` protocol does not emit `CommonJSModuleIndicator`,
`ExternalModuleIndicator`, `ReparsedClones`, or JSDoc AST nodes directly. JSDoc
effects are observed through changes in the mainline source tree, node flags,
reparsed host nodes, and diagnostic arrays; dedicated JSDoc tree comparison
remains in `eng/verify/jsdocparser`. See `BASELINE.md` for the measured current
JavaScript support, remaining gaps, and recommended next slices.
