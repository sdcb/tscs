# Parser corpus baseline

Observed on 2027-01-02 against the locked Go TypeScript v7.1.2 checkout at
commit `715a8bf8d11b6ffac48be74167ea8caefa09e7a7` and the current mainline C#
`Parser.ParseSourceFile` entry.

## Reproduce

The locked Vue and Hono roots are selected by default from
`locked-roots.json`. The following commands write ignored artifacts under the
harness `.scratch/reports/` directory:

```powershell
pwsh ./eng/oracle/parse-corpus/run-parse-corpus.ps1 `
  -SkipBuild -GoOnly `
  -Report eng/oracle/parse-corpus/.scratch/reports/go-vue-hono.jsonl `
  -JsonSummary eng/oracle/parse-corpus/.scratch/reports/go-vue-hono-summary.json

pwsh ./eng/oracle/parse-corpus/run-parse-corpus.ps1 `
  -SkipBuild `
  -Report eng/oracle/parse-corpus/.scratch/reports/compare-vue-hono.jsonl `
  -JsonSummary eng/oracle/parse-corpus/.scratch/reports/compare-vue-hono-summary.json `
  -MaxFailures 3 -MaxFieldDiffs 10 -ProgressEvery 200
```

For a clean checkout, omit `-SkipBuild` and pass the upstream checkout with
`-Upstream .reference/TypeScript/tsc`. The wrapper's default upstream resolves
the sibling read-only checkout when `-Upstream` is omitted.

## Real Go baseline

The Go probe parsed every discovered TypeScript source file successfully:

| Root | Files | Go succeeded | Go failures | Nodes | Parse diagnostics |
| --- | ---: | ---: | ---: | ---: | ---: |
| `vue` | 493 | 493 | 0 | 681,365 | 0 |
| `hono` | 427 | 427 | 0 | 502,983 | 0 |
| Total | 920 | 920 | 0 | 1,184,348 | 0 |

The ignored Go JSON Lines report contains one full-node-count record per file,
and the aggregate summary records `mode=go`, `failed=0`, and the totals above.

## Observed C# gap

The current mainline C# entry does not yet reach the list and statement parser
slices by default. In the full comparison over the same 920 real files:

- `passed=0`, `mismatched=0`, `probeFailures=920`, `failed=920`;
- every file is classified as `csharp_not_supported`;
- the Go side succeeds for all 920 files and contributes all 1,184,348 nodes;
- the structured C# error is `System.NotSupportedException` from
  `SourceFileParserDependencies.Default` stating that source-element list
  parsing is not integrated in `Parser.Source` and that
  `SourceFileParserDependencies.ParseListIndex` must be supplied from the
  list-parser slice.

The same entry also explicitly reports `csharp_not_supported` for non-empty JSON
because the JSON expression parser slice is not integrated yet. A synthetic
empty JSON input reaches both parsers, matches with `KindSourceFile` plus
`KindEndOfFile`, and exercises the successful comparison path.

Coordinator isolation was also exercised with an ignored scratch probe: a
crashed C# probe produced `csharp_crash`, a hung C# probe produced
`csharp_timeout`, the coordinator restarted the probe after each failure, and a
following valid file in the same batch passed. A separate scratch mismatch
produced explicit `ast_kind`, `ast_range`, and `diagnostic_count` differences.
The scratch probe is not part of the repository.

## Next integration step

Wire the real mainline list, statement, and expression slices into
`SourceFileParserDependencies`, then attach the mainline parse diagnostics to
`SourceFile`. After that change, rerun the comparison command above: files that
reach both parsers will automatically be compared node by node and diagnostic
by diagnostic, and any remaining mismatch will be reported with its exact
preorder path instead of `csharp_not_supported`.
