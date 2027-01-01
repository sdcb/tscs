# Locked module-corpus differential

Apache-2.0 modifications of `microsoft/TypeScript` v7.1.2
(`715a8bf8d11b6ffac48be74167ea8caefa09e7a7`).

This harness compares real import and export statement resolution through the
mainline C# `ProjectLoader`, `Parser`, and `DefaultResolver` with the read-only
Go `internal/tsoptions`, `internal/parser`, and `internal/module` entry points.
It runs over the original locked Vue and Hono trees and their original
`tsconfig.json` files: 125 Vue source files plus 157 Hono source files, 282 in
total. Corpus inputs and installed packages are opened read-only. The harness
does not copy or rewrite project files, create packages, or omit unresolved
imports.

## Components

- `ModuleCorpusProbe/`: C# `net11.0` probe with the unique assembly name
  `ModuleCorpusProbe` and a `ProjectReference` to the real Core project. It loads
  the config with `ProjectLoader.GetParsedCommandLineOfConfigFile`, reads and
  parses each returned root with `Parser.ParseSourceFile`, and resolves each
  statement with `DefaultResolver.ResolveModuleName` over `OsVfs.FS()`.
- `go-probe/main.go`: upstream Go probe compiled against the explicit read-only
  checkout. It calls `tsoptions.GetParsedCommandLineOfConfigFile`,
  `parser.ParseSourceFile`, and `module.NewResolver(...).ResolveModuleName` in
  the same file order, using the real OS VFS and `package.json` cache.
- `diff-module/main.go`: ordered JSON coordinator and field-level comparator. It
  runs both probes, validates expected locked file counts, writes snapshots and
  `summary.json`, and compares every object key sequence, array element order,
  scalar, and length.
- `locked-corpus/module-lock.json`: pins the v7.1.2 upstream revision, the
  existing project lock digest, both existing parse-corpus manifest digests,
  both `tsconfig.json` hashes, file counts, and canonical source-tree hashes.
- `verify-locked-corpus.ps1`: standalone lock validator. It checks this module
  lock and delegates exact source and `tsconfig.json` validation to the existing
  project-corpus verifier, which in turn validates the 125/157 parse-corpus
  manifests.
- `run-module-corpus.ps1`: offline Release builder and runner using
  `dotnet -m:1 -nr:false`, Go 1.27+, and a generated read-only modfile under the
  ignored `.scratch/` directory.
- `BASELINE.md`: observed 282-file results, unresolved behavior, and explicit
  coverage limits.

The dedicated `[assembly: InternalsVisibleTo("ModuleCorpusProbe")]` declaration
is in `src/TypeScriptCS.Core/Module/ModuleCorpusVerification.cs`. No other
verifier identity or production API is used.

## Locked inputs

The source manifests and root `tsconfig.json` files are reused from
`eng/oracle/parse-corpus/locked-corpus` and
`eng/oracle/project-corpus/locked-corpus/project-lock.json`; none are copied or
edited. Corpus roots are supplied at runtime and are never stored in source,
documentation, or reports:

```powershell
$env:TSCS_PROJECT_CORPUS_VUE_ROOT = '<vue-root>'
$env:TSCS_PROJECT_CORPUS_HONO_ROOT = '<hono-root>'
```

The same roots can be passed with `-VueRoot` and `-HonoRoot`. The locked roots
include their existing `package.json`, `tsconfig.json`, `node_modules`, and
source trees. Resolution reads whatever is actually present there; it never
installs, synthesizes, or repairs a package.

Validate both locked inputs independently:

```powershell
pwsh ./eng/oracle/module-corpus/verify-locked-corpus.ps1 `
  -Corpus all -VueRoot '<vue-root>' -HonoRoot '<hono-root>'
```

## Build and run

The default upstream discovery prefers the sibling `../upstream/tsc` checkout
when present and otherwise uses `.reference/TypeScript/tsc`. Either the checkout
root or its `internal` directory is accepted. The example uses the portable
reference path:

```powershell
pwsh ./eng/oracle/module-corpus/run-module-corpus.ps1 `
  -VueRoot '<vue-root>' -HonoRoot '<hono-root>' `
  -Upstream .reference/TypeScript/tsc/internal `
  -ReportDir eng/oracle/module-corpus/.scratch/reports `
  -MaxDiffs 20 -TimeoutSeconds 120
```

Select one corpus with `-Corpus vue` or `-Corpus hono`. `-SkipBuild` reuses
already verified binaries; `-SkipManifestCheck` is only for exploratory runs.
The build verifies the upstream file lock, resolves the Go module and the
`internal/tsoptions`, `internal/parser`, and `internal/module` package
directories to the explicit upstream checkout, builds with `GOWORK=off`,
`GOPROXY=off`, `GOSUMDB=off`, and `GOTOOLCHAIN=local` under a validated Go 1.27+
executable, then builds `ModuleCorpusProbe` in Release with
`dotnet -m:1 -nr:false --disable-build-servers`.

## Compared snapshot

For each corpus, the probes emit the same ordered compact JSON shape:

- project metadata: `caseSensitivity`, `projectLoaded`, `entryErrorCount`, and
  the resolver-relevant effective `compilerOptions` projection (`target`,
  `module`, `moduleResolution`, tristates, conditions, suffixes, `rootDirs`,
  `typeRoots`, ordered `paths`, `baseUrl`, `pathsBasePath`, and config path);
- `fileCount`, total `importCount`, `resolvedCount`, and `unresolvedCount`;
- every `ProjectLoader` root in returned order, with relative POSIX `file`,
  `scriptKind`, per-file parse status/error fields, and ordered imports;
- every top-level `ImportDeclaration`, JS import declaration,
  `ExportDeclaration`, and external `ImportEqualsDeclaration` with a non-empty
  string module name, in source statement order;
- statement `kind`, UTF-8 byte `statementPos`/`statementEnd`, decoded
  `moduleName`, UTF-8 byte specifier `pos`/`end`, `isTypeOnly`, and the exact
  `resolutionMode` passed to the resolver;
- resolution status and error fields, whether the result is resolved, portable
  `resolvedFileName`, canonical `resolvedPath`, `originalPath`, `extension`,
  `resolvedUsingTsExtension`, `resolvedUsingExtraExtensions`,
  `isExternalLibraryImport`, and `isCustomResolution`;
- `packageId` name/submodule/version/peer dependencies/rendered text,
  `alternateResult`, `unclaimedContentMapperFile`, ordered
  `resolutionDiagnostics`, and `traceCount`.

Unresolved statements remain in the snapshot with `resolved: false` and empty
result fields. Parser and resolver exceptions are captured explicitly per file
or statement so a failure is compared instead of silently dropping a record.
All paths under the supplied corpus root are normalized to `<ROOT>/...`; paths
outside it use `<OUTSIDE>` so machine-specific paths never enter reports.

Resolution mode follows the upstream fileloader rules: type-only import/export
`resolution-mode` overrides are honored when attributes are present, external
`import = require(...)` uses CommonJS in syntax-sensitive modes, and ordinary
import/export declarations use the file emit format when syntax affects module
resolution. Package scope metadata is read through the real resolver cache.
For the two locked configs this produces ESNext mode for Vue and ES2020 mode for
Hono, matching Go exactly.

## Outcomes

The coordinator writes `<label>.go.json`, `<label>.csharp.json`, and
`summary.json` beneath the report directory. It exits `0` only when every
selected corpus matches in full and has the locked file count, `1` when a
difference or probe failure is recorded, and `2` for invalid arguments,
manifest/lock failures, or output errors. Diff lines use JSON paths such as
`$.files[3].imports[2].resolvedFileName` or
`$.files[12].imports[0].pos`.

## Explicit scope limits

- This slice resolves top-level import/export/import-equals statements only.
  Dynamic `import(...)`, `require(...)`, import-type nodes, and ambient-module
  nested references are not part of `SourceFile.Imports()` comparison here.
- Import attributes are parsed by upstream Go, but the current C# parser raises
  an explicit unsupported error for `with`/`assert`; no locked root contains
  them. The probe's override handling is therefore present but not exercised by
  these 282 files.
- Project-reference redirection, content mappers, non-empty typings locations,
  and non-zero resolution traces are not exercised by the locked configs.
- The corpus is intentionally fixed to the original 282 locked roots and their
  existing packages; missing files are never supplied by the harness.
