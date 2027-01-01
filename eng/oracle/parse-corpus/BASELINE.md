# Parser corpus baseline

Measured on 2027-01-02 against:

- Go upstream: microsoft/TypeScript v7.1.2 commit
  `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`.
- C# baseline commit: `ba56d88b0369eeffead5c469533d2dbc73bf4158`
  (`Merge branch 'main' into port/parsecompare`). Changes confined to
  `eng/oracle/parse-corpus/` after this commit do not alter the C# parser.
- Locked corpus manifests: `vue` with 125 source files and canonical
  `treeSha256=ac5197f7ec0860ef4fd810a1106aea12c2acc1f6d6915a7e6c0bd8eb0977431e`;
  `hono` with 157 source files and canonical
  `treeSha256=377720eb9180b29f062f0c828c5ab118bce4bbb32bace3005b0a2b7c6b8dfc3c`.

## Reproduce

Set the two corpus roots in the environment so no machine-specific path is
stored in the repository:

```powershell
$env:TSCS_PARSE_CORPUS_VUE_ROOT = '<vue-root>'
$env:TSCS_PARSE_CORPUS_HONO_ROOT = '<hono-root>'

pwsh ./eng/oracle/parse-corpus/verify-locked-corpus.ps1 -Corpus all

pwsh ./eng/oracle/parse-corpus/run-parse-corpus.ps1 `
  -SkipBuild -GoOnly `
  -Upstream .reference/TypeScript/tsc/internal `
  -Report eng/oracle/parse-corpus/.scratch/reports/go-282.jsonl `
  -JsonSummary eng/oracle/parse-corpus/.scratch/reports/go-282-summary.json

pwsh ./eng/oracle/parse-corpus/run-parse-corpus.ps1 `
  -SkipBuild `
  -Upstream .reference/TypeScript/tsc/internal `
  -Report eng/oracle/parse-corpus/.scratch/reports/compare-282.jsonl `
  -JsonSummary eng/oracle/parse-corpus/.scratch/reports/compare-282-summary.json `
  -MaxFailures 3 -MaxFieldDiffs 10 -ProgressEvery 50
```

For a clean checkout, omit `-SkipBuild`; the wrapper validates both manifests,
builds the Go tools against the explicit upstream checkout, and builds the
`ParseCorpusProbe` Release project against the real Core project.

## Real Go baseline

The Go probe parsed every manifest-locked source file successfully:

| Root | Files | Go succeeded | Go failures | Nodes | Parse diagnostics |
| --- | ---: | ---: | ---: | ---: | ---: |
| `vue` | 125 | 125 | 0 | 138,726 | 0 |
| `hono` | 157 | 157 | 0 | 116,608 | 0 |
| Total | 282 | 282 | 0 | 255,334 | 0 |

The ignored Go JSON Lines report contains one record per manifest file, and
the aggregate summary records `mode=go`, `failed=0`, and the totals above.

## Observed C# comparison

The C# probe was built in Release with zero warnings and zero errors at C#
commit `ba56d88b0369eeffead5c469533d2dbc73bf4158`.

| Root | Files | Passed | Mismatched | Probe failures | C# succeeded |
| --- | ---: | ---: | ---: | ---: | ---: |
| `vue` | 125 | 5 | 0 | 120 | 5 |
| `hono` | 157 | 18 | 0 | 139 | 18 |
| Total | 282 | 23 | 0 | 259 | 23 |

Every parsed file matched Go for script kind, complete node preorder
structure, every node kind/pos/end/flags field, and every diagnostic list.
The remaining 259 files all fail before returning a C# tree with class
`csharp_not_supported`. The explicit mainline gaps are:

| Unsupported mainline surface | Files |
| --- | ---: |
| `ParseStatement` branch for `TypeKeyword` | 94 |
| `ParseFunctionBlock` | 42 |
| `ParseStatement` branch for `FunctionKeyword` | 37 |
| `ParseStatement` branch for `InterfaceKeyword` | 35 |
| `ParseStatement` branch for `EnumKeyword` | 12 |
| Object literal parsing | 10 |
| `ParseStatement` branch for `ClassKeyword` | 9 |
| `ParseStatement` branch for `ModuleKeyword` | 8 |
| Destructuring parameters in `Parser.Types` | 6 |
| Eager JSDoc parsing | 2 |
| `ParseBlock` | 2 |
| Export assignments in `Parser.Exports` | 1 |
| `ParseStatement` branch for `NamespaceKeyword` | 1 |
| Total | 259 |

No automatic filtering is applied: all 282 files are dispatched and recorded,
including the 259 explicit failures. The ignored comparison report contains
one structured record per file with its failure class and C# error message.

## Manifest and isolation validation

The standalone manifest validator reports `LOCKED_CORPUS_OK` for both roots
with the exact 125/157 counts and canonical tree digests above. It validates
every listed SHA256 digest and rejects missing, extra, or changed source files
before a normal run reaches either parser.

The coordinator isolation behavior remains covered by the ignored scratch
probe checks: crashes produce `csharp_crash`, hangs produce `csharp_timeout`,
the affected probe restarts, later files in the batch still run, and injected
tree/diagnostic changes produce explicit `ast_kind`, `ast_range`, and
`diagnostic_count` mismatch classes.

## Next integration step

Implement the missing mainline surfaces in descending corpus impact, beginning
with `ParseStatement` branches, `ParseFunctionBlock`, and object literals. After
each slice, rerun the comparison command above; every newly parsed file will
immediately enter the strict full-node and diagnostic comparison, and the
remaining `csharp_not_supported` count should fall below 259.
