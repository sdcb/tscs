# Module corpus baseline

Measured on 2027-01-02 against:

- Go upstream: microsoft/TypeScript v7.1.2 commit
  `715a8bf8d11b6ffac48be74167ea8caefa09e7a7`.
- C# baseline: commit `b80b3f7` plus this harness-only change. No production
  parser, project-loader, or module-resolver source was modified.
- Original locked Vue and Hono roots: 125 and 157 source files, with the
  existing `tsconfig.json`, `package.json`, and `node_modules` trees unchanged.

## Reproduce

Configure portable root placeholders and run the independent lock check plus
the Release differential:

```powershell
$env:TSCS_PROJECT_CORPUS_VUE_ROOT = '<vue-root>'
$env:TSCS_PROJECT_CORPUS_HONO_ROOT = '<hono-root>'

pwsh ./eng/oracle/module-corpus/verify-locked-corpus.ps1 -Corpus all

pwsh ./eng/oracle/module-corpus/run-module-corpus.ps1 `
  -Upstream .reference/TypeScript/tsc/internal `
  -ReportDir eng/oracle/module-corpus/.scratch/reports `
  -MaxDiffs 20 -TimeoutSeconds 120
```

The run validates both pinned `tsconfig.json` hashes, both source manifests,
and the scoped upstream lock before building Go 1.27.4 tools and the C# probe.

## Complete locked run

| Group | Files | Import declarations | Export declarations | Statements | Type-only | Resolved | Unresolved | Differences |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| `vue` | 125 | 748 | 116 | 864 | 192 | 864 | 0 | 0 |
| `hono` | 157 | 477 | 59 | 536 | 259 | 535 | 1 | 0 |
| Total | 282 | 1,225 | 175 | 1,400 | 451 | 1,399 | 1 | 0 |

Both probes loaded every locked root through their real project loader, parsed
all 282 files successfully, executed all 1,400 statement resolutions without a
resolver error, and produced identical snapshots in full. The comparison covers
all keys and order, including UTF-8 byte ranges, statement kinds,
`resolutionMode`, result paths, extensions, package identifiers, diagnostics,
and unresolved results.

The observed option-driven modes were uniform per corpus and matched Go:

- Vue (`module: ESNext`, `moduleResolution: Bundler`): all 864 statements used
  `resolutionMode = 99` (`ESNext`).
- Hono (`module: ES2020`, `moduleResolution: Bundler`): all 536 statements used
  `resolutionMode = 6` (`ES2020`).

Resolution shapes exercised by the run:

| Group | Resolved `.ts` | Resolved `.d.ts` | Resolved `.js` | Relative names | Package-name resolutions |
| --- | ---: | ---: | ---: | ---: | ---: |
| `vue` | 852 | 11 | 1 | 735 | 129 (12 external package IDs plus mapped `@vue/*` paths) |
| `hono` | 535 | 0 | 0 | 535 | 0 |
| Total | 1,387 | 11 | 1 | 1,270 | 129 |

The Vue external package resolutions include `@babel/parser`, `@babel/types`,
`entities`, `estree-walker`, and `source-map-js`, with the resolved package
IDs, original symlink paths, declarations, and the one JavaScript target
compared against Go. The 117 mapped Vue package imports exercise `paths`
resolution, while the 735 relative imports exercise extension substitution,
directory/index resolution, and unresolved probing across real source trees.

## Unresolved parity

Hono has one real unresolved statement:

| Field | Value |
| --- | --- |
| File | `src/middleware/context-storage/index.ts` |
| Statement | `import { AsyncLocalStorage } from 'node:async_hooks'` |
| Statement kind / range | `ImportDeclaration` (273), UTF-8 `0..117` |
| Specifier range | UTF-8 `98..117` |
| Resolution mode | `6` (`ES2020`) |
| Result | `resolved: false`, no target path, no extension, no package ID |

Both Go and C# return the unresolved result without throwing, and the complete
record matches field for field. The harness never filters unresolved statements
or substitutes a package.

## Remaining coverage gaps

- Only top-level import/export/import-equals statements are compared. Dynamic
  `import(...)`, `require(...)`, import-type nodes, and nested ambient-module
  references remain outside this slice.
- Import attributes and `resolution-mode` overrides are not present in the
  locked roots; moreover, the current C# parser explicitly rejects
  `with`/`assert` syntax before resolution. A future parser/attribute slice
  should add real cases for that branch.
- Both locked projects resolve as standalone configs with empty typings
  locations, no redirected project references, no content mappers, and no
  resolution tracing. Those resolver-state branches are not measured here.

## Next integration step

Keep this 282-file command as the regression gate for changes to
`ProjectLoader`, source-file metadata, module-resolution mode selection, and
`DefaultResolver`. Extend with a separate authored protocol fixture for dynamic
imports, `require`, import-type nodes, ambient-module references, import
attributes, Node16/NodeNext redirects, and non-empty resolution traces after the
corresponding parser and resolver surfaces land.
