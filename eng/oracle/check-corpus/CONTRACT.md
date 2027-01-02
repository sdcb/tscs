# Check corpus differential contract

Apache-2.0 modifications of microsoft/TypeScript v7.1.2
(715a8bf8d11b6ffac48be74167ea8caefa09e7a7).

This contract defines the Go baseline and the observation shape a future C#
semantic probe must produce. The semantic baseline remains Go-only in this
slice. It does not claim that C# matches, and the Go baseline must never be
populated from a C# observation.
The separate `csharp-progress.json` document records initialization progress and
the per-file first unsupported branch distribution; it is not a C# semantic
observation and does not satisfy the differential observation contract below.

## Upstream observation sequence

Schema version 1 fixes the observation to one complete Program for each locked
project, labelled `vue` then `hono`, with `tsconfig.json` as the configuration.
Both Program builds use the upstream Go compiler, its real filesystem and
bundled-library wrapper, and single-threaded Program configuration.

The measured diagnostic set is:

1. semantic diagnostics from
   `(*compiler.Program).GetSemanticDiagnostics(ctx, nil)` for the whole Program;
2. global diagnostics from `(*compiler.Program).GetGlobalDiagnostics(ctx)`;
3. the upstream combined result of
   `compiler.SortAndDeduplicateDiagnostics(semantic + global)`.

The first phase already includes bind diagnostics, checker diagnostics, comment
directive filtering, and include-processor diagnostics for each eligible file.
Do not add a separate bind pass or deduplicate again after projecting fields.

The real `(*compiler.Program).SkipTypeChecking(file, false)` predicate defines
the checked-file set. For each Program source file, the probe records:

- Program total, checked, and skipped counts;
- checked declaration and non-declaration counts;
- checked library and non-library counts using `IsLibFile`;
- checked external-library and project counts using
  `IsSourceFileFromExternalLibrary`;
- skipped declaration, library, and external-library counts;
- checked counts grouped by numeric upstream `ScriptKind`;
- unique files carrying diagnostics, checked files with or without diagnostics,
  and locationless diagnostics.

The library and external-library flags are independent and may overlap; their
counts must not be added together. `checkedProjectFiles` means checked files
that are neither library files nor external-library files.

ScriptKind values are the upstream numeric values: 0 unknown, 1 JS, 2 JSX,
3 TS, 4 TSX, and 6 JSON. Category values are the upstream numeric values:
0 warning, 1 error, 2 suggestion, and 3 message. Diagnostic `code` is the
upstream `int32` value.

## Normalized diagnostic projection

The six-field projection used for canonical ordering, counts, and the digest
has these fields:

~~~json
{"file":"<ROOT>/src/example.ts","pos":120,"end":127,"code":2322,"category":1,"source":""}
~~~

- `file`: normalized identity described below, or `""` when the diagnostic has
  no source file.
- `pos` and `end`: zero-based, half-open range `[pos, end)` in internal UTF-8
  byte offsets, directly from upstream `Diagnostic.Pos()` and `Diagnostic.End()`.
  No line/column conversion and no UTF-16 index conversion are allowed. A C#
  implementation must report byte offsets into the same UTF-8 text identity as
  the Go compiler, even when its own strings are UTF-16.
- `code`: upstream diagnostic code as `int32`.
- `category`: upstream numeric category as `int32`.
- `source`: normalized diagnostic source text; normally empty.

The compact baseline contains only this projection. Upstream deduplication runs
before projection using the complete upstream diagnostic identity. Projection
must preserve multiplicity: two upstream diagnostics that project to identical
six-field records remain two records.

The full runtime report retains the same six fields plus additive detailed
fields so the current C# progress probe can compare real diagnostics without
inventing a second Go measurement: `len`, formatted `message`, `messageText`,
`messageKey`, `messageArgs`, recursive `messageChain` and `relatedInformation`,
`reportsUnnecessary`, `reportsDeprecated`, `skippedOnNoEmit`, and
`repopulateInfo`. Paths and arguments are normalized with the same rules as the
six-field projection, while formatted messages replace project-root text with
`<ROOT>`. These additive fields do not alter the digest or compact baseline.

### Path normalization

Normalization is deterministic and contains no host path:

1. replace every backslash with `/`;
2. keep `bundled:///...` virtual library names unchanged;
3. compare the file against the supplied project root without regard to ASCII
   case; an equal path becomes `<ROOT>`, and a descendant path replaces the root
   prefix with `<ROOT>` while retaining its leading slash;
4. map any other rooted path to `<EXTERNAL>/...` after removing its drive or
   leading slash run;
5. leave a locationless file empty.

The root comparison is boundary-aware: a sibling such as `work2` must not match
the root `work`. Error and source text use the same slash normalization and
replace every occurrence of the project root with `<ROOT>`.

### Canonical order

Records are sorted ascending by this exact tuple:

~~~text
file, pos, end, code, category, source
~~~

String comparison is lexicographic by UTF-8 bytes, matching Go string
comparison. Numeric fields compare as signed values. Sorting is stable. A C#
implementation must compare the UTF-8 byte representations rather than rely on
a culture comparison or UTF-16 ordinal comparison.

## Counts and histograms

The compact summary includes:

- `diagnosticCount`: length of the final combined diagnostic projection;
- `semanticDiagnosticCount`: length before combining with globals;
- `globalDiagnosticCount`: length of the global diagnostic slice;
- `categoryCounts`: array of `{category, count}`, sorted by ascending category,
  omitting zero-count categories;
- `codeCounts`: array of `{code, count}`, sorted by ascending code, omitting
  zero-count codes;
- `diagnosticDigest`: SHA-256 of the sorted projected records.

Counts are recomputed by the verifier from `diagnostics`; they are not trusted
from the probe's writer.

### Digest bytes

For each projected record in canonical order, construct and hash these bytes:

~~~text
<file-byte-length>:<file-bytes>|<pos>|<end>|<code>|<category>|<source-byte-length>:<source-bytes>\n
~~~

Lengths are unsigned decimal byte counts of the UTF-8 encoded strings. Numeric
fields are plain decimal without a leading plus sign. Each record ends with one
LF byte (`0x0A`). Hash the concatenation with SHA-256 and encode as 64
lowercase hexadecimal characters. The digest of an empty record list is
`e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855`.

## Full report and compact baseline

The full runtime report has schema version 1, kind
`tscs-check-corpus-go-report`, upstream `{version, commit}`, measurement metadata,
and exactly two corpora. Each corpus carries:

- `label`, `configSha256`, `ok`, `errorKind`, `error`;
- `configDiagnosticCount`, the stage counts above, `diagnosticCount`, and
  `diagnosticDigest`;
- `categoryCounts`, `codeCounts`, `fileStats`, `checkedFiles`,
  `checkedNonDeclarationFiles`, and `diagnostics`.

`checkedFiles` lists every Go-checked file in strictly sorted normalized path
order and matches `fileStats.checkedFiles`. `checkedNonDeclarationFiles` is the
strictly sorted subset corresponding to the C# progress probe's non-declaration
sweep and matches `fileStats.checkedNonDeclarationFiles`. The full Go report's
`diagnostics` retain the six-field ordering and digest projection plus the
additive detail fields described above.

The compact baseline has kind `tscs-check-corpus-go-baseline`. It repeats the
identity, measurement metadata, and per-corpus counts, histograms, statistics,
and digest, while omitting `ok`, error fields, and the `diagnostics` array. It is
valid only when both corpora succeeded.

Measurement metadata fixes:

- `language: "go"`;
- `comparedWithCsharp: false`;
- `runsPerProject: 1`;
- `fullProgram: true`;
- `singleThreaded: true`;
- `positionUnit: "utf8-byte-offset"`;
- `textRange: "half-open"`;
- `sortOrder: ["file", "pos", "end", "code", "category", "source"]`;
- `upstreamApis`: the exact seven API names embedded in the generated baseline.

## Failure behavior

Configuration, Program, context timeout, or panic failures produce `ok: false`
with a normalized error kind and message. A failed observation is never turned
into an empty successful report, and no compact baseline is emitted unless both
corpora succeed. An unsupported or missing future C# stage must likewise fail
explicitly; an empty placeholder observation is not an acceptable substitute.

## Future C# differential integration

A future C# probe must construct the real migrated full Program from the same
locked inputs and generate one observation per fixed corpus using the same
six-field projection, UTF-8 byte positions, canonical order, histograms,
statistics, and digest. It must report the same upstream identity and set its
measurement language to `"dotnet"` (or an explicitly labelled C# runtime). It
must not import, copy, or synthesize `baseline.json` as its result.

The future comparison should compare each corpus field by field:

1. `configSha256` and `configDiagnosticCount`;
2. `semanticDiagnosticCount`, `globalDiagnosticCount`, and `diagnosticCount`;
3. `diagnosticDigest`, `categoryCounts`, and `codeCounts`;
4. every `fileStats` field;
5. `diagnostics` element by element if the digest or counts differ, reporting
   the first differing index and the six projected fields.

A digest-only comparison identifies disagreement; it does not explain it.
Probes should therefore keep the normalized full report in ignored runtime
storage so the coordinator can locate the first differing record. Both probes
must still run each fixed project once, must not modify the upstream tree, and
must write their comparison outcome to a separate ignored report. The committed
Go baseline remains a Go measurement and is not rewritten by C# results.

## Current C# checked-file comparison extension

`run-csharp-diagnostic-compare.ps1` is a narrower current differential slice,
not the future full-Program six-field C# observation above. It reads the full
Go report produced once by `go-probe` and the full report produced once by
`CheckCorpusProgramProbe`, then compares every C# file recorded as `checked`
against the Go diagnostics for the same normalized file path from the combined
full-Program semantic and global diagnostic set.

For each fixed corpus, the comparison report exposes four explicit arrays and
matching counts:

- `checkedMatched`: the C# file was checked and every Go/C# diagnostic field
  matches in order, including both zero-diagnostic arrays;
- `checkedDifferent`: the C# file was checked, both diagnostic arrays are
  retained, and every differing field or count is listed with Go and C# values;
- `unsupported`: the C# probe reached an explicit unsupported boundary; the
  entry is never counted as checked or complete and retains the corresponding
  Go diagnostics and C# failure classification;
- `unexpected`: an unexpected C# exception, Go corpus failure, missing full
  report data, checked-file manifest disagreement, or Go diagnostic outside
  the compared per-file scope occurred; none is silently skipped.

Compared diagnostic fields are `file`, `pos`, `end`, `len`, `code`, `category`,
`source`, `message`, `messageText`, `messageKey`, `messageArgs`, `messageChain`,
`relatedInformation`, `reportsUnnecessary`, `reportsDeprecated`,
`skippedOnNoEmit`, and `repopulateInfo`. Arrays recurse through message chains
and related information without dropping nested differences.

Go-checked declaration files are outside the C# non-declaration sweep and are
reported separately by `goCheckedDeclarationFileCount` and
`goCheckedDeclarationDiagnosticCount` rather than treated as C# files. Go
locationless/global diagnostics are not tied to a checked file; when present
they are placed in `unexpected` with their full records so they cannot be
silently discarded.

`observationComplete` is true only when both fixed Go corpora succeeded, the C#
sweep checked every non-declaration candidate, and no unsupported or unexpected
entry exists. `matched` requires `observationComplete` plus zero
`checkedDifferent` entries. A valid comparison with incomplete or differing
results still writes the full report and explicitly sets these flags to false.
