# Locked graph-corpus baseline

Measured on 2027-01-02 against microsoft/TypeScript v7.1.2 commit
715a8bf8d11b6ffac48be74167ea8caefa09e7a7.

## Locked inputs

The project and parse manifests were validated before the graph run:

| Corpus | Source files | Source tree SHA256 | tsconfig SHA256 |
| --- | ---: | --- | --- |
| vue | 125 | ac5197f7ec0860ef4fd810a1106aea12c2acc1f6d6915a7e6c0bd8eb0977431e | c5a7fc52ed207d85555e614d6799ed62abf1d9a677fd2106bb6f72fd0c8c25b4 |
| hono | 157 | 377720eb9180b29f062f0c828c5ab118bce4bbb32bace3005b0a2b7c6b8dfc3c | 763e640bba81e83d1f3e4fd413e472f66d16f7e49e014f9c5691f76f24066bb5 |

## Initial real Go/C# differential

The first run used the real Go compiler.NewProgram and the production C# graph
loader. FileCount, ordered files including Bundled libs, file/path identity,
script kinds, lib classification, config diagnostics, and all per-file parse
diagnostic arrays already matched. The difference was confined to the module
resolution dependency table:

| Corpus | Go module resolutions | Initial C# module resolutions | Initial result |
| --- | ---: | ---: | --- |
| vue | 1288 | 1170 | diff, first 20 differences reported |
| hono | 886 | 775 | diff, first 20 differences reported |

The missing 118 Vue entries and 111 Hono entries came from literal type-space
imports such as typeof import("node:os") and typeof import("node:crypto") in
node_modules/@types/node declaration files. The loading slice also needed the
upstream rule that relative imports nested in ambient modules are ignored.

## Repair

ProgramGraphImports now rebuilds SourceFile.Imports before graph resolution,
following upstream collectExternalModuleReferences and the literal
import-type/dynamic-import/require traversal order. A small differential case in
the ProgramGraphVerifier locks both behaviors without relying only on the large
corpora.

## Verified result after repair

| Corpus | Total files | Lib files | Non-lib files | Module resolutions | Type resolutions | Parse diagnostics | Differences |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| vue | 307 | 48 | 259 | 1288 | 7 | 0 | 0 |
| hono | 331 | 65 | 266 | 886 | 7 | 0 | 0 |

Total files include the locked project sources, type/package declarations
selected by the real resolver, and Bundled libraries loaded through the real
default-library/reference chain. Non-lib files include node_modules/@types
declarations, so they exceed the 125/157 locked project source counts.

Both corpora complete with GRAPH_CORPUS_OK and zero differences. The coordinator
exits successfully only when every snapshot field, array element, path, mode,
diagnostic, dependency record, and object key order matches.

## Limits

This harness compares the source-loading Program stage. It does not compare
binding, checker diagnostics, emit, or incremental updates. Both probes run the
loader single-threaded to keep task collection deterministic while preserving
the upstream processedFiles order.
